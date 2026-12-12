"""Autopruebas de infra/tests/check_compiled.py, con plantillas ARM sintéticas en las dos formas que emite Bicep."""
import importlib.util
import json
import sys
import unittest
from pathlib import Path

sys.dont_write_bytecode = True
_spec = importlib.util.spec_from_file_location("check_compiled", Path(__file__).with_name("check_compiled.py"))
check = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(check)

POLICY_TYPE = "Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies"
POLICY = {
    "type": POLICY_TYPE,
    "apiVersion": "2025-01-01",
    "name": "[format('{0}/{1}/{2}/{3}', variables('accountName'), 'default', 'anchors', 'default')]",
    "properties": {"immutabilityPeriodSinceCreationInDays": "[parameters('retentionDays')]", "allowProtectedAppendWrites": False},
}
LOCK = {"type": "Microsoft.Authorization/locks", "properties": {"level": "CanNotDelete"}}
WORKER = "[reference('workerIdentity').principalId]"
API = "[reference('apiIdentity').principalId]"
WORKER_BY_NAME = (
    "[reference(extensionResourceId(format('/subscriptions/{0}/resourceGroups/{1}', subscription().subscriptionId, "
    "parameters('environmentResourceGroupName')), 'Microsoft.ManagedIdentity/userAssignedIdentities', "
    "format('id-jornada-worker-{0}', parameters('environmentName'))), '2023-01-31').principalId]"
)


def identity(name):
    return {"type": "Microsoft.ManagedIdentity/userAssignedIdentities", "existing": True, "name": f"[format('{name}-{{0}}', parameters('environmentName'))]"}


def role(principal, name):
    return {"principalId": principal, "principalType": "ServicePrincipal", "roleDefinitionIdOrName": name}


def account(*roles, nested=True):
    containers = [{"name": "anchors", "publicAccess": "None", "roleAssignments": list(roles)}]
    properties = {"parameters": {"containers": {"value": containers}}}
    if nested:
        properties["template"] = {"resources": [dict(POLICY)]}
    return {"type": "Microsoft.Resources/deployments", "properties": properties}


ACCOUNT = account(role(WORKER, "Storage Blob Data Contributor"), role(API, "Storage Blob Data Reader"))


def template(*resources, symbolic=True):
    if not symbolic:
        return {"resources": list(resources)}
    named = {"workerIdentity": identity("id-jornada-worker"), "apiIdentity": identity("id-jornada-api")}
    named.update({f"r{index}": resource for index, resource in enumerate(resources)})
    return {"resources": named}


class AnchorTemplateTests(unittest.TestCase):
    def test_the_native_policy_and_the_lock_pass(self):
        for symbolic in (True, False):
            with self.subTest(symbolic=symbolic):
                # Sin nombres simbólicos, el principalId de la identidad del Worker se lee por su nombre.
                module = ACCOUNT if symbolic else account(role(WORKER_BY_NAME, "Storage Blob Data Contributor"))
                check.check_anchor_template(template(module, POLICY, LOCK, symbolic=symbolic))

    def test_only_the_worker_identity_writes_in_anchors(self):
        cases = {
            "the worker by name, without symbolic names": (account(role(WORKER_BY_NAME, "Storage Blob Data Contributor")), False, True),
            "no writer": (account(role(API, "Storage Blob Data Reader")), True, False),
            "the api writes": (account(role(API, "Storage Blob Data Contributor")), True, False),
            "a second writer": (account(role(WORKER, "Storage Blob Data Contributor"), role(API, "Storage Blob Data Contributor")), True, False),
            "the worker as owner": (account(role(WORKER, "Storage Blob Data Owner")), True, False),
            "a role by id": (account(role(WORKER, "ba92f5b4-2d11-453d-a403-e96b0029c9fe")), True, False),
            "another identity by name": (account(role(WORKER_BY_NAME.replace("worker", "api"), "Storage Blob Data Contributor")), False, False),
            "a parameter": (account(role("[parameters('writerPrincipalId')]", "Storage Blob Data Contributor")), True, False),
            "roles that are not a list": ({"type": "Microsoft.Resources/deployments", "properties": {"parameters": {"containers": {"value": [{"name": "anchors", "roleAssignments": "[variables('roles')]"}]}}}}, True, False),
        }
        for name, (module, symbolic, passes) in cases.items():
            with self.subTest(name=name):
                document = template(module, POLICY, LOCK, symbolic=symbolic)
                if passes:
                    check.check_anchor_template(document)
                else:
                    with self.assertRaises(AssertionError):
                        check.check_anchor_template(document)

    def test_a_symbolic_reference_must_name_the_existing_worker_identity(self):
        document = template(ACCOUNT, POLICY, LOCK)
        document["resources"]["workerIdentity"] = identity("id-jornada-api")
        with self.assertRaises(AssertionError):
            check.check_anchor_template(document)
        document["resources"]["workerIdentity"] = {**identity("id-jornada-worker"), "existing": False}
        with self.assertRaises(AssertionError):
            check.check_anchor_template(document)

    def test_without_the_anchors_container_it_fails(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(POLICY, LOCK))

    def test_a_policy_only_inside_a_module_does_not_count(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(ACCOUNT, LOCK))

    def test_a_policy_of_another_container_a_fixed_period_or_a_condition_fails(self):
        cases = {
            "another container": {**POLICY, "name": "[format('{0}/{1}/{2}/{3}', variables('accountName'), 'default', 'other', 'default')]"},
            "fixed period": {**POLICY, "properties": {"immutabilityPeriodSinceCreationInDays": 1}},
            "another condition": {**POLICY, "condition": "[not(empty(parameters('retentionDays')))]"},
        }
        for name, policy in cases.items():
            with self.subTest(name=name):
                document = template(ACCOUNT, policy, LOCK)
                # Con el parámetro bien declarado, solo la regla que se prueba puede rechazarla.
                document["parameters"] = {"immutabilityPolicyLocked": {"type": "bool", "defaultValue": False}}
                with self.assertRaises(AssertionError):
                    check.check_anchor_template(document)

    def test_the_locked_condition_passes_only_with_a_false_default(self):
        locked = {**POLICY, "condition": "[not(parameters('immutabilityPolicyLocked'))]"}
        for default, passes in ((False, True), (True, False), (None, False)):
            with self.subTest(default=default):
                document = template(ACCOUNT, locked, LOCK)
                document["parameters"] = {} if default is None else {"immutabilityPolicyLocked": {"type": "bool", "defaultValue": default}}
                if passes:
                    check.check_anchor_template(document)
                else:
                    with self.assertRaises(AssertionError):
                        check.check_anchor_template(document)

    def test_two_policies_fail(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(ACCOUNT, POLICY, dict(POLICY), LOCK))

    def test_without_the_lock_it_fails(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(ACCOUNT, POLICY))
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(ACCOUNT, POLICY, {"type": "Microsoft.Authorization/locks", "properties": {"level": "ReadOnly"}}))


class AnchorProdParamsTests(unittest.TestCase):
    def test_ten_calendar_years_pass_and_less_fails(self):
        def compiled(days):
            return {"parametersJson": json.dumps({"parameters": {"retentionDays": {"value": days}}})}

        check.check_anchor_prod_params(compiled(3653))
        check.check_anchor_prod_params(compiled(4000))
        for days in (3650, 1):
            with self.subTest(days=days):
                with self.assertRaises(AssertionError):
                    check.check_anchor_prod_params(compiled(days))

    def test_the_file_never_marks_the_policy_as_locked(self):
        def compiled(locked):
            return {"parametersJson": json.dumps({"parameters": {"retentionDays": {"value": 3653}, "immutabilityPolicyLocked": {"value": locked}}})}

        check.check_anchor_prod_params(compiled(False))
        with self.assertRaises(AssertionError):
            check.check_anchor_prod_params(compiled(True))


SCRUBBING = {
    "state": "Enabled",
    "scrubbingRules": [
        {"matchVariable": variable, "selectorMatchOperator": "EqualsAny", "state": "Enabled"}
        for variable in ("RequestArgNames", "RequestPostArgNames", "RequestJSONArgNames", "RequestCookieNames")
    ]
    + [{"matchVariable": "RequestHeaderNames", "selectorMatchOperator": "Equals", "selector": "Authorization", "state": "Enabled"}],
}
SETTINGS = {"state": "Enabled", "mode": "Prevention", "maxRequestBodySizeInKb": 2048, "logScrubbing": SCRUBBING}
MANAGED = {
    "managedRuleSets": [
        {
            "ruleSetType": "Microsoft_DefaultRuleSet",
            "ruleSetVersion": "2.1",
            "ruleGroupOverrides": [{"ruleGroupName": "PROTOCOL-ENFORCEMENT", "rules": [{"ruleId": "920420", "state": "Disabled"}]}],
        }
    ]
}


def environment(settings=SETTINGS, managed=MANAGED):
    """La plantilla del entorno: main.bicep → módulo del gateway → módulo de la política del WAF, en dos niveles."""
    waf = {"type": "Microsoft.Resources/deployments", "properties": {"parameters": {"policySettings": {"value": settings}, "managedRules": {"value": managed}}}}
    gateway = {"type": "Microsoft.Resources/deployments", "properties": {"parameters": {}, "template": {"resources": {"wafPolicy": waf}}}}
    return {"resources": {"gateway": gateway}}


class GatewayWafTests(unittest.TestCase):
    def test_the_policy_of_the_contract_passes(self):
        check.check_gateway_waf(environment())

    def test_each_weakening_fails(self):
        def without_scrubbing_of(variable):
            rules = [rule for rule in SCRUBBING["scrubbingRules"] if rule["matchVariable"] != variable]
            return {**SETTINGS, "logScrubbing": {**SCRUBBING, "scrubbingRules": rules}}

        cases = {
            "detection": environment({**SETTINGS, "mode": "Detection"}),
            "disabled": environment({**SETTINGS, "state": "Disabled"}),
            "the old limit of 128 KB": environment({**SETTINGS, "maxRequestBodySizeInKb": 128}),
            "no limit": environment({key: value for key, value in SETTINGS.items() if key != "maxRequestBodySizeInKb"}),
            "no scrubbing": environment({**SETTINGS, "logScrubbing": {"state": "Disabled", "scrubbingRules": SCRUBBING["scrubbingRules"]}}),
            "the body kept": environment(without_scrubbing_of("RequestJSONArgNames")),
            "the token kept": environment(without_scrubbing_of("RequestHeaderNames")),
            "a rule turned off": environment({**SETTINGS, "logScrubbing": {**SCRUBBING, "scrubbingRules": [{**SCRUBBING["scrubbingRules"][0], "state": "Disabled"}] + SCRUBBING["scrubbingRules"][1:]}}),
            "920420 blocks the selfie": environment(managed={"managedRuleSets": [{"ruleSetType": "Microsoft_DefaultRuleSet", "ruleSetVersion": "2.1"}]}),
            "no policy": {"resources": {}},
        }
        for name, document in cases.items():
            with self.subTest(name=name):
                with self.assertRaises(AssertionError):
                    check.check_gateway_waf(document)


MAPPED_RULES = {
    "copy": [
        {
            "name": "value",
            "count": "[length(parameters('deleteAfterRules'))]",
            "input": "[createObject('enabled', true(), 'name', parameters('deleteAfterRules')[copyIndex('value')].name, 'type', 'Lifecycle', 'definition', "
            "createObject('filters', createObject('blobTypes', createArray('blockBlob'), 'prefixMatch', createArray(format('{0}/', "
            "parameters('deleteAfterRules')[copyIndex('value')].container))), 'actions', createObject('baseBlob', createObject('delete', "
            "createObject('daysAfterCreationGreaterThan', parameters('deleteAfterRules')[copyIndex('value')].deleteAfterDays)))))]",
        }
    ]
}


def storage(rules, mapped=MAPPED_RULES):
    """La plantilla del entorno: main.bicep → módulo de la cuenta (con las reglas) → módulo de AVM (con managementPolicyRules)."""
    avm = {"type": "Microsoft.Resources/deployments", "properties": {"parameters": {"managementPolicyRules": mapped}}}
    module = {
        "type": "Microsoft.Resources/deployments",
        "properties": {"parameters": {"deleteAfterRules": {"value": rules}}, "template": {"resources": {"account": avm}}},
    }
    return {"resources": {"storage": module}}


EXPORTS_RULE = {"name": "exports-8-days", "container": "exports", "deleteAfterDays": 8}


class ExportsLifecycleTests(unittest.TestCase):
    def test_the_rule_of_the_day_after_the_expiry_passes(self):
        check.check_exports_lifecycle(storage([EXPORTS_RULE]))

    def test_each_weakening_fails(self):
        cases = {
            "deleted on the day it expires": storage([{**EXPORTS_RULE, "deleteAfterDays": 7}]),
            "deleted before it expires": storage([{**EXPORTS_RULE, "deleteAfterDays": 1}]),
            "kept a month": storage([{**EXPORTS_RULE, "deleteAfterDays": 30}]),
            "days as text": storage([{**EXPORTS_RULE, "deleteAfterDays": "8"}]),
            "no rule for exports": storage([{**EXPORTS_RULE, "container": "imports"}]),
            "two rules for exports": storage([EXPORTS_RULE, {**EXPORTS_RULE, "name": "otra"}]),
            "the module drops the rules": storage([EXPORTS_RULE], mapped={"value": []}),
            "no rules at all": {"resources": {}},
        }
        for name, document in cases.items():
            with self.subTest(name=name):
                with self.assertRaises(AssertionError):
                    check.check_exports_lifecycle(document)


if __name__ == "__main__":
    unittest.main()

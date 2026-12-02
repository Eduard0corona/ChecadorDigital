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
ACCOUNT = {"type": "Microsoft.Resources/deployments", "properties": {"template": {"resources": [dict(POLICY)]}}}


def template(*resources, symbolic=True):
    return {"resources": {f"r{index}": resource for index, resource in enumerate(resources)}} if symbolic else {"resources": list(resources)}


class AnchorTemplateTests(unittest.TestCase):
    def test_the_native_policy_and_the_lock_pass(self):
        for symbolic in (True, False):
            with self.subTest(symbolic=symbolic):
                check.check_anchor_template(template(ACCOUNT, POLICY, LOCK, symbolic=symbolic))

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
                document = template(policy, LOCK)
                # Con el parámetro bien declarado, solo la regla que se prueba puede rechazarla.
                document["parameters"] = {"immutabilityPolicyLocked": {"type": "bool", "defaultValue": False}}
                with self.assertRaises(AssertionError):
                    check.check_anchor_template(document)

    def test_the_locked_condition_passes_only_with_a_false_default(self):
        locked = {**POLICY, "condition": "[not(parameters('immutabilityPolicyLocked'))]"}
        for default, passes in ((False, True), (True, False), (None, False)):
            with self.subTest(default=default):
                document = template(locked, LOCK)
                document["parameters"] = {} if default is None else {"immutabilityPolicyLocked": {"type": "bool", "defaultValue": default}}
                if passes:
                    check.check_anchor_template(document)
                else:
                    with self.assertRaises(AssertionError):
                        check.check_anchor_template(document)

    def test_two_policies_fail(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(POLICY, dict(POLICY), LOCK))

    def test_without_the_lock_it_fails(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(POLICY))
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(POLICY, {"type": "Microsoft.Authorization/locks", "properties": {"level": "ReadOnly"}}))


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


if __name__ == "__main__":
    unittest.main()

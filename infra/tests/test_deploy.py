"""Autopruebas de infra/scripts/deploy.py, con un `az` simulado: ninguna toca Azure ni la red."""
import importlib.util
import io
import json
import sys
import unittest
from pathlib import Path

sys.dont_write_bytecode = True
_path = Path(__file__).resolve().parents[1] / "scripts" / "deploy.py"
_spec = importlib.util.spec_from_file_location("deploy", _path)
deploy = importlib.util.module_from_spec(_spec)
sys.modules["deploy"] = deploy  # las dataclasses resuelven su módulo por nombre
_spec.loader.exec_module(deploy)

SETTINGS = {
    "JORNADA_SQL_ADMIN_GROUP_OBJECT_ID": "00000000-0000-0000-0000-000000000000",
    "JORNADA_BUDGET_START_DATE": "2027-01-01",
    "JORNADA_BUDGET_CONTACT_EMAIL": "presupuesto@example.invalid",
}


class FakeAz:
    """Responde por prefijo de argumentos y guarda cada llamada con su entorno extra."""

    def __init__(self, groups=(), sites=(), accounts=(), image="DOCKER|acrjornadadev.azurecr.io/jornada-api:abc123",
                 policy=None, fail=(), slots=("app-jornada-api-dev/staging",), containers=("anchors",),
                 staging_image="DOCKER|acrjornadadev.azurecr.io/jornada-api:old999"):
        self.groups = set(groups)
        self.sites = list(sites)
        self.accounts = list(accounts)
        self.image = image
        self.policy = policy
        self.fail = fail
        self.slots = list(slots)
        self.containers = list(containers)
        self.staging_image = staging_image
        self.calls = []

    def __call__(self, args, env=None):
        args = list(args)
        self.calls.append((args, dict(env or {})))
        for prefix in self.fail:
            if args[: len(prefix)] == list(prefix):
                return deploy.Result(1, "", "boom")
        if args[:2] == ["group", "exists"]:
            return deploy.Result(0, "true" if args[3] in self.groups else "false", "")
        if args[:2] == ["resource", "list"]:
            names = self.sites if "Microsoft.Web/sites" in args else self.accounts
            return deploy.Result(0, json.dumps(names), "")
        if args[:3] == ["storage", "container-rm", "list"]:
            return deploy.Result(0, json.dumps(self.containers), "")
        if args[:4] == ["webapp", "deployment", "slot", "list"]:
            return deploy.Result(0, json.dumps(self.slots), "")
        if args[:3] == ["webapp", "config", "show"]:
            return deploy.Result(0, (self.staging_image if "--slot" in args else self.image) + "\n", "")
        if args[:4] == ["storage", "container", "immutability-policy", "show"]:
            return deploy.Result(0, json.dumps(self.policy) if self.policy is not None else "", "")
        if args[:3] == ["deployment", "group", "what-if"] or args[:3] == ["deployment", "mg", "what-if"]:
            return deploy.Result(0, "Resource changes: 0 to create.", "")
        return deploy.Result(0, "", "")

    def commands(self, *prefix):
        return [(args, env) for args, env in self.calls if args[: len(prefix)] == list(prefix)]


def azure(**kwargs):
    fake = FakeAz(**kwargs)
    return deploy.Azure(fake), fake


BOOTSTRAP = {"JORNADA_IMAGE_TAG": "bootstrap", "JORNADA_STAGING_IMAGE_TAG": "bootstrap"}


class ImageTagTests(unittest.TestCase):
    def test_each_slot_keeps_its_deployed_tag(self):
        # Después de un swap, staging guarda la versión anterior: es el rollback (05 §18.4).
        az, fake = azure(groups={"rg-jornada-dev-mxc"}, sites=["app-jornada-api-dev"])
        self.assertEqual(deploy.deployed_image_tags(az, "dev"), {"JORNADA_IMAGE_TAG": "abc123", "JORNADA_STAGING_IMAGE_TAG": "old999"})
        staging, = [args for args, _ in fake.commands("webapp", "config", "show") if "--slot" in args]
        self.assertEqual(staging[staging.index("--slot") + 1], "staging")

    def test_a_slot_listed_by_its_short_name_counts(self):
        az, _ = azure(groups={"rg-jornada-dev-mxc"}, sites=["app-jornada-api-dev"], slots=["staging"])
        self.assertEqual(deploy.deployed_image_tags(az, "dev")["JORNADA_STAGING_IMAGE_TAG"], "old999")

    def test_without_the_staging_slot_it_is_bootstrap(self):
        az, fake = azure(groups={"rg-jornada-dev-mxc"}, sites=["app-jornada-api-dev"], slots=[])
        self.assertEqual(deploy.deployed_image_tags(az, "dev"), {"JORNADA_IMAGE_TAG": "abc123", "JORNADA_STAGING_IMAGE_TAG": "bootstrap"})
        self.assertFalse(any("--slot" in args for args, _ in fake.commands("webapp", "config", "show")))

    def test_without_the_group_or_the_app_it_is_bootstrap(self):
        for groups, sites in ((set(), []), ({"rg-jornada-dev-mxc"}, []), ({"rg-jornada-dev-mxc"}, ["app-jornada-id-dev"])):
            with self.subTest(groups=groups, sites=sites):
                az, fake = azure(groups=groups, sites=sites)
                self.assertEqual(deploy.deployed_image_tags(az, "dev"), BOOTSTRAP)
                self.assertEqual(fake.commands("webapp"), [])

    def test_a_value_that_is_not_an_image_reference_of_the_environment_stops(self):
        valid = "DOCKER|acrjornadadev.azurecr.io/jornada-api:ok"
        for image in ("", "DOTNETCORE|10.0", "DOCKER|acrjornadadev.azurecr.io/jornada-api",
                      "DOCKER|acrjornadadev.azurecr.io/jornada-api:bad tag", "DOCKER|acrjornadadev.azurecr.io/jornada-api:-x",
                      "DOCKER|acrjornadadev.azurecr.io:5000/jornada-api",
                      "DOCKER|acrjornadadev.azurecr.io/jornada-api@sha256:" + "a" * 64,
                      "DOCKER|acrjornadastaging.azurecr.io/jornada-api:ok", "DOCKER|acrjornadadev.azurecr.io/jornada-worker:ok",
                      "DOCKER|evil.example/jornada-api:ok"):
            with self.subTest(image=image):
                for production, staging in ((image, valid), (valid, image)):
                    az, _ = azure(groups={"rg-jornada-dev-mxc"}, sites=["app-jornada-api-dev"], image=production, staging_image=staging)
                    with self.assertRaises(deploy.DeployError):
                        deploy.deployed_image_tags(az, "dev")


class DeployTests(unittest.TestCase):
    def test_both_stacks_are_deployed_with_the_deployed_tag_and_the_lock_state(self):
        az, fake = azure(groups={"rg-jornada-dev-mxc", "rg-jornada-anchor-dev-mxc"}, sites=["app-jornada-api-dev"],
                         accounts=["stjornadaanchordev"], policy={"state": "Unlocked", "immutabilityPeriodSinceCreationInDays": 1})
        done = deploy.deploy(az, "dev", "", False, SETTINGS)
        stacks = fake.commands("stack", "group", "create")
        self.assertEqual([args[args.index("--name") + 1] for args, _ in stacks], ["stack-jornada-dev", "stack-jornada-anchor-dev"])
        environment, anchor = stacks
        self.assertEqual(environment[1], {"JORNADA_IMAGE_TAG": "abc123", "JORNADA_STAGING_IMAGE_TAG": "old999"})
        self.assertEqual(anchor[1], {"JORNADA_WORM_POLICY_LOCKED": "false"})
        self.assertEqual(environment[0][environment[0].index("--deny-settings-mode") + 1], "denyDelete")
        self.assertEqual(anchor[0][anchor[0].index("--deny-settings-mode") + 1], "denyWriteAndDelete")
        for args, _ in stacks:
            self.assertEqual(args[args.index("--action-on-unmanage") + 1], "detachAll")
        self.assertEqual(len(done), 2)
        self.assertEqual(fake.commands("storage", "container", "immutability-policy", "lock"), [])

    def test_a_locked_policy_is_passed_as_locked(self):
        az, fake = azure(groups={"rg-jornada-anchor-prod-mxc"}, accounts=["stjornadaanchorprod"],
                         policy={"state": "Locked", "immutabilityPeriodSinceCreationInDays": 3653, "etag": "e"})
        deploy.deploy(az, "prod", "", False, SETTINGS)
        anchor = fake.commands("stack", "group", "create")[1]
        self.assertEqual(anchor[1], {"JORNADA_WORM_POLICY_LOCKED": "true"})

    def test_missing_settings_stop_before_touching_azure(self):
        for name in deploy.REQUIRED_SETTINGS:
            with self.subTest(name=name):
                az, fake = azure()
                with self.assertRaises(deploy.DeployError):
                    deploy.deploy(az, "dev", "", False, {**SETTINGS, name: " "})
                self.assertEqual(fake.calls, [])

    def test_the_lock_is_only_for_prod(self):
        az, fake = azure()
        with self.assertRaises(deploy.DeployError):
            deploy.deploy(az, "staging", "", True, SETTINGS)
        self.assertEqual(fake.calls, [])

    def test_a_failed_stack_stops_the_rest(self):
        az, fake = azure(fail=[("stack", "group", "create")])
        with self.assertRaises(deploy.DeployError):
            deploy.deploy(az, "dev", "", False, SETTINGS)
        self.assertEqual(len(fake.commands("stack", "group", "create")), 1)


class WormPolicyTests(unittest.TestCase):
    def test_an_account_without_the_anchors_container_has_no_policy(self):
        # Un primer stack que creó la cuenta y falló antes del contenedor: el siguiente lo repara, sin atorarse en un 404.
        az, fake = azure(groups={"rg-jornada-anchor-dev-mxc"}, accounts=["stjornadaanchordev"], containers=[],
                         policy={"state": "Locked"})
        self.assertIsNone(deploy.worm_policy(az, "dev", ""))
        self.assertEqual(fake.commands("storage", "container", "immutability-policy"), [])

    def test_with_the_container_the_policy_is_read(self):
        az, _ = azure(groups={"rg-jornada-anchor-dev-mxc"}, accounts=["stjornadaanchordev"],
                      policy={"state": "Unlocked", "immutabilityPeriodSinceCreationInDays": 1})
        self.assertEqual(deploy.worm_policy(az, "dev", "")["state"], "Unlocked")


class LockTests(unittest.TestCase):
    def lock(self, policy, accounts=("stjornadaanchorprod",)):
        az, fake = azure(groups={"rg-jornada-anchor-prod-mxc"}, accounts=list(accounts), policy=policy)
        return deploy.lock_worm_policy(az, "prod", ""), fake

    def test_ten_calendar_years_unlocked_are_locked_with_the_etag(self):
        message, fake = self.lock({"state": "Unlocked", "immutabilityPeriodSinceCreationInDays": 3653, "etag": '"0x8D"'})
        (args, _), = fake.commands("storage", "container", "immutability-policy", "lock")
        self.assertEqual(args[args.index("--if-match") + 1], '"0x8D"')
        self.assertIn("3653", message)

    def test_an_already_locked_policy_is_left_alone(self):
        _, fake = self.lock({"state": "Locked", "immutabilityPeriodSinceCreationInDays": 3653, "etag": "e"})
        self.assertEqual(fake.commands("storage", "container", "immutability-policy", "lock"), [])

    def test_less_than_ten_years_no_etag_or_no_account_stop(self):
        cases = {
            "3650 days": {"state": "Unlocked", "immutabilityPeriodSinceCreationInDays": 3650, "etag": "e"},
            "no period": {"state": "Unlocked", "etag": "e"},
            "no etag": {"state": "Unlocked", "immutabilityPeriodSinceCreationInDays": 3653},
        }
        for name, policy in cases.items():
            with self.subTest(name=name):
                with self.assertRaises(deploy.DeployError):
                    self.lock(policy)
        with self.assertRaises(deploy.DeployError):
            self.lock({"state": "Unlocked"}, accounts=())


class WhatIfAndPolicyTests(unittest.TestCase):
    def test_what_if_reports_both_groups_and_a_missing_one(self):
        az, fake = azure(groups={"rg-jornada-dev-mxc"}, sites=[])
        text = deploy.what_if(az, "dev", "", SETTINGS)
        self.assertIn("rg-jornada-dev-mxc", text)
        self.assertIn("Resource changes", text)
        self.assertIn("El grupo todavía no existe", text)
        (args, env), = fake.commands("deployment", "group", "what-if")
        self.assertEqual(env, BOOTSTRAP)
        self.assertEqual(fake.commands("stack"), [])

    def test_policy_preview_and_deploy_target_the_management_group(self):
        for preview, action in ((True, "what-if"), (False, "create")):
            with self.subTest(preview=preview):
                az, fake = azure()
                deploy.policy(az, preview)
                (args, _), = fake.commands("deployment", "mg", action)
                self.assertEqual(args[args.index("--management-group-id") + 1], "mg-jornada")
                self.assertEqual(args[args.index("--location") + 1], "mexicocentral")


class LoginTests(unittest.TestCase):
    class Response(io.BytesIO):
        def __enter__(self):
            return self

        def __exit__(self, *exc):
            return False

    def opener(self, value):
        requests = []

        def open_(request, timeout):
            requests.append(request)
            return self.Response(json.dumps({"value": value}).encode())

        return open_, requests

    def test_the_oidc_token_goes_to_az_login_and_is_never_returned(self):
        environ = {"AZURE_CLIENT_ID": "c", "AZURE_TENANT_ID": "t", "AZURE_SUBSCRIPTION_ID": "s",
                   "ACTIONS_ID_TOKEN_REQUEST_URL": "https://token.actions.example/x?a=1", "ACTIONS_ID_TOKEN_REQUEST_TOKEN": "r"}
        opener, requests = self.opener("oidc-token")
        az, fake = azure()
        message = deploy.login(az, environ, opener)
        self.assertNotIn("oidc-token", message)
        self.assertTrue(requests[0].full_url.endswith("&audience=api://AzureADTokenExchange"))
        (args, _), = fake.commands("login")
        self.assertEqual(args[args.index("--federated-token") + 1], "oidc-token")
        self.assertEqual(len(fake.commands("account", "set")), 1)

    def test_without_the_ids_or_the_id_token_permission_it_stops(self):
        base = {"AZURE_CLIENT_ID": "c", "AZURE_TENANT_ID": "t",
                "ACTIONS_ID_TOKEN_REQUEST_URL": "https://token.actions.example/x?a=1", "ACTIONS_ID_TOKEN_REQUEST_TOKEN": "r"}
        cases = {
            "no client": {**base, "AZURE_CLIENT_ID": ""},
            "no tenant": {**base, "AZURE_TENANT_ID": ""},
            "no id-token permission": {key: value for key, value in base.items() if not key.startswith("ACTIONS_")},
            "plain http": {**base, "ACTIONS_ID_TOKEN_REQUEST_URL": "http://token.actions.example/x?a=1"},
        }
        for name, environ in cases.items():
            with self.subTest(name=name):
                opener, _ = self.opener("oidc-token")
                az, fake = azure()
                with self.assertRaises(deploy.DeployError):
                    deploy.login(az, environ, opener)
                self.assertEqual(fake.commands("login"), [])

    def test_an_empty_token_stops(self):
        environ = {"AZURE_CLIENT_ID": "c", "AZURE_TENANT_ID": "t",
                   "ACTIONS_ID_TOKEN_REQUEST_URL": "https://token.actions.example/x?a=1", "ACTIONS_ID_TOKEN_REQUEST_TOKEN": "r"}
        opener, _ = self.opener("")
        az, _ = azure()
        with self.assertRaises(deploy.DeployError):
            deploy.login(az, environ, opener)


class MainTests(unittest.TestCase):
    def test_an_error_is_reported_and_exits_with_1(self):
        az, _ = azure()
        stderr = io.StringIO()
        original = sys.stderr
        sys.stderr = stderr
        try:
            code = deploy.main(["deploy", "--environment", "dev"], az, {})
        finally:
            sys.stderr = original
        self.assertEqual(code, 1)
        self.assertIn("::error::", stderr.getvalue())


if __name__ == "__main__":
    unittest.main()

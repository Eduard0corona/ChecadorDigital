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

CONTAINERS = [
    {
        "name": "anchors",
        "publicAccess": "None",
        "immutabilityPolicy": {"immutabilityPeriodSinceCreationInDays": "[parameters('retentionDays')]", "allowProtectedAppendWrites": False},
    }
]
LOCK = {"type": "Microsoft.Authorization/locks", "properties": {"level": "CanNotDelete"}}


def template(containers, lock=LOCK, symbolic=True):
    deployment = {"type": "Microsoft.Resources/deployments", "properties": {"parameters": {"containers": {"value": containers}}}}
    resources = [deployment] + ([lock] if lock else [])
    return {"resources": {f"r{index}": resource for index, resource in enumerate(resources)}} if symbolic else {"resources": resources}


class AnchorTemplateTests(unittest.TestCase):
    def test_a_container_with_its_policy_and_the_lock_pass(self):
        for symbolic in (True, False):
            with self.subTest(symbolic=symbolic):
                check.check_anchor_template(template(CONTAINERS, symbolic=symbolic))

    def test_the_policy_inside_an_arm_expression_passes(self):
        expression = "[createArray(createObject('name', 'anchors', 'immutabilityPolicy', createObject('immutabilityPeriodSinceCreationInDays', parameters('retentionDays'))))]"
        check.check_anchor_template(template(expression))

    def test_a_misspelled_or_missing_policy_fails(self):
        for containers in (
            [{"name": "anchors", "immutabilityPolicyProperties": {"immutabilityPeriodSinceCreationInDays": "[parameters('retentionDays')]"}}],
            [{"name": "anchors"}],
            [{"name": "anchors", "immutabilityPolicy": {"immutabilityPeriodSinceCreationInDays": 1}}],
        ):
            with self.subTest(containers=json.dumps(containers)):
                with self.assertRaises(AssertionError):
                    check.check_anchor_template(template(containers))

    def test_without_the_lock_it_fails(self):
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(CONTAINERS, lock=None))
        with self.assertRaises(AssertionError):
            check.check_anchor_template(template(CONTAINERS, lock={"type": "Microsoft.Authorization/locks", "properties": {"level": "ReadOnly"}}))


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


if __name__ == "__main__":
    unittest.main()

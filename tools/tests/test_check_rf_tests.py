"""Autopruebas de tools/check_rf_tests.py (gate TST-090)."""
import re
import unittest

from _support import REPO_ROOT, TempRepoTestCase, load_tool, make_docs, run_tool, set_registry, write

tool = load_tool("check_rf_tests.py")

CS_TEST = """
using Xunit;
public class IdempotencyTests
{
    [Fact]
    public async Task RF_MAR_005_CA1_DuplicateReturnsOriginal() { }

    [Fact]
    public async Task RF_MAR_005_CA2_RapidSecondPunchIsRejected() { }
}
"""

TS_TEST = """
import { test } from '@playwright/test';
test('RF_MAR_006_CA1_offline punch is stored locally', async ({ page }) => {});
"""


class RequirementsParserTests(unittest.TestCase):
    def test_parses_the_real_document(self):
        path = REPO_ROOT / "docs/normative/v0.4/specs/02-vision-y-requisitos.md"
        if not path.is_file():
            self.skipTest("el paquete normativo no está en este árbol")
        text = path.read_text(encoding="utf-8")
        requirements = tool.parse_requirements(text, "02")
        self.assertGreater(len(requirements), 100)
        self.assertTrue(all(re.fullmatch(r"RF-[A-Z]{3}-\d{3}", rf_id) for rf_id in requirements))
        # No se pierde ningún CA: cada línea '- **CAn...:**' del documento está en algún RF.
        listed = len(re.findall(r"^\s*[-*]\s+\*\*CA\d+(?:\s*\([^)]*\))?:\*\*", text, re.MULTILINE))
        parsed = sum(len(r.criteria) for r in requirements.values())
        self.assertEqual(parsed, listed)
        self.assertTrue(all(r.criteria for r in requirements.values()), "todo RF de 02 tiene al menos un CA")
        # Un CA marcado '(Fase 2)' se difiere.
        ver008 = requirements["RF-VER-008"]
        self.assertTrue(ver008.criteria[3].deferred)
        self.assertFalse(ver008.criteria[1].deferred)

    def test_extracts_status_criteria_and_deferred(self):
        from _support import REQUIREMENTS_DOC
        requirements = tool.parse_requirements(REQUIREMENTS_DOC, "02")
        self.assertEqual(sorted(requirements), ["RF-MAR-005", "RF-MAR-006", "RF-VER-099"])
        self.assertTrue(requirements["RF-MAR-006"].is_mvp)
        self.assertFalse(requirements["RF-VER-099"].is_mvp)
        self.assertEqual([c.number for c in requirements["RF-MAR-005"].required()], [1, 2])
        self.assertEqual([c.number for c in requirements["RF-MAR-006"].required()], [1])
        self.assertIn("Dado un marcaje enviado dos veces", requirements["RF-MAR-005"].criteria[1].text)

    def test_fails_clearly_when_the_heading_format_changes(self):
        with self.assertRaises(tool.ToolError) as ctx:
            tool.parse_requirements("### RF-MAR-005 · Idempotencia\n- **CA1:** algo\n", "02")
        self.assertIn("formato no reconocido", str(ctx.exception))

    def test_fails_clearly_when_the_criterion_format_changes(self):
        with self.assertRaises(tool.ToolError) as ctx:
            tool.parse_requirements("#### RF-MAR-005 · Idempotencia\n`MVP`\n- **CA 1.** algo\n", "02")
        self.assertIn("formato no reconocido", str(ctx.exception))

    def test_fails_when_no_requirement_is_found(self):
        with self.assertRaises(tool.ToolError) as ctx:
            tool.parse_requirements("# Documento sin requisitos\n", "02")
        self.assertIn("no se encontró ningún encabezado", str(ctx.exception))

    def test_fails_when_no_criteria_are_found(self):
        with self.assertRaises(tool.ToolError):
            tool.parse_requirements("#### RF-MAR-005 · Algo\n`MVP`\nTexto.\n", "02")

    def test_fails_on_duplicate_criterion_numbers(self):
        with self.assertRaises(tool.ToolError):
            tool.parse_requirements("#### RF-MAR-005 · Algo\n`MVP`\n- **CA1:** a\n- **CA1:** b\n", "02")

    def test_out_of_order_criteria_are_tolerated(self):
        requirements = tool.parse_requirements("#### RF-HEX-006 · Algo\n`MVP`\n- **CA2:** b\n- **CA1:** a\n", "02")
        self.assertEqual([c.number for c in requirements["RF-HEX-006"].required()], [1, 2])


class RfGateCliTests(TempRepoTestCase):
    def setUp(self) -> None:
        super().setUp()
        make_docs(self.root)

    def gate(self, *extra: str):
        return run_tool("check_rf_tests.py", "--root", str(self.root), *extra)

    def test_empty_registry_passes_with_explicit_notice(self):
        set_registry(self.root, "rf")
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("AVISO", proc.stdout)
        self.assertIn("no se ejerce", proc.stdout)

    def test_registered_rf_without_tests_fails(self):
        set_registry(self.root, "rf", "RF-MAR-005 BLK-F1-006")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("RF-MAR-005 CA1", proc.stdout)
        self.assertIn("RF-MAR-005 CA2", proc.stdout)
        self.assertIn("RF_MAR_005_CA1_", proc.stdout)
        self.assertIn("Dado un marcaje enviado dos veces", proc.stdout)

    def test_registered_rf_with_complete_tests_passes(self):
        set_registry(self.root, "rf", "RF-MAR-005 BLK-F1-006", "RF-MAR-006")
        write(self.root, "tests/Jornada.IntegrationTests/Idempotency.cs", CS_TEST)
        write(self.root, "apps/mobile/e2e/offline.spec.ts", TS_TEST)
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("RF-MAR-005: 2/2", proc.stdout)
        self.assertIn("RF-MAR-006: 1/1", proc.stdout)

    def test_deferred_criterion_is_not_required_but_is_mentioned(self):
        set_registry(self.root, "rf", "RF-MAR-006")
        write(self.root, "packages/offline-queue/src/offline.test.ts", TS_TEST)
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("CA2", proc.stdout)
        self.assertIn("Fase 2", proc.stdout)

    def test_partial_coverage_reports_only_the_missing_ca(self):
        set_registry(self.root, "rf", "RF-MAR-005")
        write(self.root, "tests/A/Partial.cs", "public class P { [Fact] public void RF_MAR_005_CA1_Only() { } }\n")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("RF-MAR-005 CA2", proc.stdout)
        self.assertNotIn("RF-MAR-005 CA1:", proc.stdout)

    def test_skipped_tests_do_not_count(self):
        set_registry(self.root, "rf", "RF-MAR-005")
        write(self.root, "tests/A/Skipped.cs", """
            public class P {
                [Fact(Skip = "luego")] public void RF_MAR_005_CA1_X() { }
                [Fact] public void RF_MAR_005_CA2_Y() { }
            }
        """)
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("RF-MAR-005 CA1", proc.stdout)
        self.assertIn("omitidas", proc.stdout)

    def test_commented_out_tests_do_not_count(self):
        set_registry(self.root, "rf", "RF-MAR-006")
        write(self.root, "apps/mobile/e2e/offline.spec.ts", "// " + TS_TEST.strip().splitlines()[-1] + "\n")
        self.assertExit(self.gate(), 1)

    def test_prefix_collision_ca1_vs_ca10(self):
        set_registry(self.root, "rf", "RF-MAR-006")
        write(self.root, "apps/mobile/e2e/offline.spec.ts", "test('RF_MAR_006_CA10_otro', () => {});\n")
        self.assertExit(self.gate(), 1)

    def test_tests_outside_search_directories_or_in_node_modules_do_not_count(self):
        set_registry(self.root, "rf", "RF-MAR-006")
        write(self.root, "src/Modules/X/Wrong.cs", "public class P { [Fact] public void RF_MAR_006_CA1_Wrong() { } }\n")
        write(self.root, "apps/mobile/node_modules/pkg/x.test.ts", TS_TEST)
        write(self.root, "tests/Y/obj/Generated.cs", "public class P { [Fact] public void RF_MAR_006_CA1_Gen() { } }\n")
        self.assertExit(self.gate(), 1)

    def test_unknown_rf_in_registry_fails(self):
        set_registry(self.root, "rf", "RF-ZZZ-999")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("no existe en 02", proc.stdout)

    def test_invalid_registry_fails_with_line_numbers(self):
        set_registry(self.root, "rf", "RF-MAR-005", "RF-MAR-005", "SEC-001")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("implemented-rf.txt:3:", proc.stdout)
        self.assertIn("duplicado", proc.stdout)
        self.assertIn("SEC-001", proc.stdout)

    def test_missing_registry_fails_closed(self):
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("No existe el registro", proc.stdout)

    def test_unparseable_requirements_document_fails_closed(self):
        set_registry(self.root, "rf")
        write(self.root, "docs/normative/v0.4/specs/02-vision-y-requisitos.md", "### RF-MAR-005 · Formato nuevo\n")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("formato", proc.stdout)

    def test_report_mode_never_fails_for_gaps(self):
        set_registry(self.root, "rf", "RF-MAR-005")
        write(self.root, "tests/A/Partial.cs", "public class P { [Fact] public void RF_MAR_005_CA1_Only() { } }\n")
        proc = self.gate("--report")
        self.assertExit(proc, 0)
        self.assertIn("CA exigibles en RF MVP: 3", proc.stdout)
        self.assertIn("1 de 3", proc.stdout)
        self.assertIn("RF-MAR-005", proc.stdout)
        self.assertIn("CA1=ok CA2=falta", proc.stdout)

    def test_real_repository_passes_with_the_committed_registry(self):
        if not (REPO_ROOT / "docs/normative/v0.4/specs/02-vision-y-requisitos.md").is_file():
            self.skipTest("el paquete normativo no está en este árbol")
        proc = run_tool("check_rf_tests.py", "--root", str(REPO_ROOT))
        self.assertExit(proc, 0)


if __name__ == "__main__":
    unittest.main()

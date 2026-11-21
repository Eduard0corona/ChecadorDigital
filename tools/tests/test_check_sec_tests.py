"""Autopruebas de tools/check_sec_tests.py (gate TST-093)."""
import unittest

from _support import REPO_ROOT, TempRepoTestCase, load_tool, make_docs, run_tool, set_registry, write

tool = load_tool("check_sec_tests.py")

CS_SEC = """
public class SecretsTests
{
    [Fact]
    public void SEC_037_ConnectionStringIsBlockedByPushProtection() { }
}
"""


class CatalogParserTests(unittest.TestCase):
    def test_parses_the_real_catalog(self):
        path = REPO_ROOT / "docs/normative/v0.4/specs/08-privacidad-y-seguridad.md"
        if not path.is_file():
            self.skipTest("el paquete normativo no está en este árbol")
        text = path.read_text(encoding="utf-8")
        controls = tool.parse_catalog(text, "08")
        rows = sum(1 for line in text.splitlines() if line.startswith(("| SEC-", "| PRV-")))
        self.assertEqual(len(controls), rows)
        self.assertGreater(len(controls), 90)
        self.assertTrue(controls["SEC-037"].criterion.startswith("D:"))
        self.assertTrue(controls["SEC-037"].is_mvp)
        self.assertFalse(controls["SEC-008"].is_mvp)

    def test_fails_clearly_when_the_table_format_changes(self):
        with self.assertRaises(tool.ToolError) as ctx:
            tool.parse_catalog("| SEC-001 | Título | Solo tres columnas |\n", "08")
        self.assertIn("columnas", str(ctx.exception))
        with self.assertRaises(tool.ToolError):
            tool.parse_catalog("| SEC-001 | T | D | F | sin criterio | MVP |\n", "08")
        with self.assertRaises(tool.ToolError):
            tool.parse_catalog("# sin tablas\n", "08")


class SecGateCliTests(TempRepoTestCase):
    def setUp(self) -> None:
        super().setUp()
        make_docs(self.root)

    def gate(self, *extra: str):
        return run_tool("check_sec_tests.py", "--root", str(self.root), *extra)

    def test_empty_registry_passes_with_explicit_notice(self):
        set_registry(self.root, "sec")
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("AVISO", proc.stdout)
        self.assertIn("no se ejerce", proc.stdout)

    def test_registered_requirement_without_proof_fails_and_shows_the_criterion(self):
        set_registry(self.root, "sec", "SEC-037 BLK-F0-001")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("SEC-037", proc.stdout)
        self.assertIn("SEC_037_", proc.stdout)
        self.assertIn("docs/security/evidence", proc.stdout)
        self.assertIn("D: commit con una cadena de conexión", proc.stdout)

    def test_named_test_satisfies_the_gate(self):
        set_registry(self.root, "sec", "SEC-037")
        write(self.root, "tests/Jornada.IntegrationTests/Secrets.cs", CS_SEC)
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("SEC_037_ConnectionStringIsBlockedByPushProtection", proc.stdout)

    def test_typescript_prv_test_satisfies_the_gate(self):
        set_registry(self.root, "sec", "PRV-001")
        write(self.root, "apps/web/e2e/dpa.spec.ts", "test('PRV_001_DpaNotAccepted returns 409', async () => {});\n")
        self.assertExit(self.gate(), 0)

    def test_skipped_or_commented_test_does_not_count(self):
        set_registry(self.root, "sec", "SEC-037")
        write(self.root, "tests/A/Skip.cs", "public class P { [Fact(Skip = \"x\")] public void SEC_037_Skipped() { } }\n")
        write(self.root, "tests/A/Comment.cs", "// [Fact] public void SEC_037_Commented() { }\n")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("omitidas", proc.stdout)

    def test_dated_evidence_satisfies_the_gate(self):
        set_registry(self.root, "sec", "SEC-001")
        write(self.root, "docs/security/evidence/SEC-001_2026-12-01_modelo-de-amenazas.md", "# Revisión del modelo de amenazas\n")
        proc = self.gate()
        self.assertExit(proc, 0)
        self.assertIn("evidencia docs/security/evidence/SEC-001_2026-12-01", proc.stdout)

    def test_evidence_in_a_dated_folder_satisfies_the_gate(self):
        set_registry(self.root, "sec", "SEC-001")
        write(self.root, "docs/security/evidence/2026-12-01/SEC_001_revision.md", "contenido\n")
        self.assertExit(self.gate(), 0)

    def test_evidence_without_date_with_invalid_date_or_empty_does_not_count(self):
        set_registry(self.root, "sec", "SEC-001")
        write(self.root, "docs/security/evidence/SEC-001_modelo.md", "sin fecha\n")
        write(self.root, "docs/security/evidence/SEC-001_2026-13-45_modelo.md", "fecha inválida\n")
        write(self.root, "docs/security/evidence/SEC-001_2026-12-01_vacia.md", "")
        self.assertExit(self.gate(), 1)

    def test_evidence_for_another_id_does_not_count(self):
        set_registry(self.root, "sec", "SEC-001")
        write(self.root, "docs/security/evidence/SEC-0011_2026-12-01_otro.md", "x\n")
        write(self.root, "docs/security/evidence/SEC-037_2026-12-01_otro.md", "x\n")
        self.assertExit(self.gate(), 1)

    def test_unknown_id_in_registry_fails(self):
        set_registry(self.root, "sec", "SEC-999")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("no existe en 08", proc.stdout)

    def test_non_mvp_requirement_is_enforced_with_a_notice(self):
        set_registry(self.root, "sec", "SEC-008")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("no es MVP puro", proc.stdout)

    def test_invalid_registry_fails(self):
        set_registry(self.root, "sec", "SEC-37", "RF-MAR-005")
        proc = self.gate()
        self.assertExit(proc, 1)
        self.assertIn("implemented-sec.txt:2:", proc.stdout)
        self.assertIn("implemented-sec.txt:3:", proc.stdout)

    def test_missing_registry_fails_closed(self):
        self.assertExit(self.gate(), 1)

    def test_report_mode_never_fails_for_gaps(self):
        set_registry(self.root, "sec", "SEC-037", "SEC-001")
        write(self.root, "tests/A/Secrets.cs", CS_SEC)
        proc = self.gate("--report")
        self.assertExit(proc, 0)
        self.assertIn("MVP con prueba o evidencia: 1 de 3", proc.stdout)
        self.assertIn("SEC-001 (registrado): falta", proc.stdout)
        self.assertIn("SEC-037 (registrado): prueba", proc.stdout)

    def test_real_repository_passes_with_the_committed_registry(self):
        if not (REPO_ROOT / "docs/normative/v0.4/specs/08-privacidad-y-seguridad.md").is_file():
            self.skipTest("el paquete normativo no está en este árbol")
        self.assertExit(run_tool("check_sec_tests.py", "--root", str(REPO_ROOT)), 0)


if __name__ == "__main__":
    unittest.main()

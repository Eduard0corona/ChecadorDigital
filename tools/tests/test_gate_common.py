"""Autopruebas de tools/_gate_common.py: lectura de registros y detección de pruebas nombradas."""
import re
import time
import unittest

from _support import TempRepoTestCase, load_tool, write

common = load_tool("_gate_common.py")
RF_NAME = re.compile(r"(?<![A-Za-z0-9_])RF_[A-Z]{3}_\d{3}_CA\d+_[A-Za-z0-9_]+")


def declared(text: str, suffix: str) -> list[tuple[str, bool]]:
    return [(name, skipped) for name, _line, skipped in common.find_test_declarations(text, suffix, RF_NAME)]


class StripCommentsTests(unittest.TestCase):
    def test_preserves_length_and_line_numbers(self):
        text = "a // x\nb /* y\nz */ c\n"
        stripped = common.strip_comments(text, csharp=True)
        self.assertEqual(len(stripped), len(text))
        self.assertEqual(stripped.count("\n"), text.count("\n"))
        self.assertNotIn("x", stripped.replace("a", ""))

    def test_comment_markers_inside_strings_are_kept(self):
        text = 'var url = "http://example.invalid/RF_MAR_005_CA1_x"; // comentario RF_MAR_005_CA2_y\n'
        stripped = common.strip_comments(text, csharp=True)
        self.assertIn("RF_MAR_005_CA1_x", stripped)
        self.assertNotIn("RF_MAR_005_CA2_y", stripped)

    def test_csharp_verbatim_and_raw_strings(self):
        text = 'var a = @"C:\\dir\\""// no es comentario"; var b = """\n  // tampoco\n  """; // sí\n'
        stripped = common.strip_comments(text, csharp=True)
        self.assertIn("// no es comentario", stripped)
        self.assertIn("// tampoco", stripped)
        self.assertNotIn("sí", stripped)

    def test_typescript_template_literal(self):
        text = "const s = `// dentro ${x}`; // fuera\n"
        stripped = common.strip_comments(text, csharp=False)
        self.assertIn("// dentro", stripped)
        self.assertNotIn("fuera", stripped)


class CSharpDeclarationTests(unittest.TestCase):
    def test_fact_theory_and_async(self):
        text = """
        public class T {
            [Fact]
            public void RF_MAR_005_CA1_One() { }

            [Theory]
            [InlineData(new[] { 1, 2 })]
            public async Task RF_MAR_005_CA2_Two(int[] x) { }
        }
        """
        self.assertEqual(declared(text, ".cs"), [("RF_MAR_005_CA1_One", False), ("RF_MAR_005_CA2_Two", False)])

    def test_helper_without_test_attribute_is_not_a_test(self):
        text = """
        public class T {
            private static void RF_MAR_005_CA1_Helper() { }
        }
        """
        self.assertEqual(declared(text, ".cs"), [])

    def test_skipped_and_explicit_tests_are_marked(self):
        text = """
        [Fact(Skip = "pendiente")]
        public void RF_MAR_005_CA1_Skipped() { }
        [Fact(Explicit = true)]
        public void RF_MAR_005_CA2_Explicit() { }
        [Fact(SkipUnless = nameof(Cond))]
        public void RF_MAR_005_CA3_Conditional() { }
        """
        self.assertEqual(declared(text, ".cs"), [
            ("RF_MAR_005_CA1_Skipped", True), ("RF_MAR_005_CA2_Explicit", True), ("RF_MAR_005_CA3_Conditional", False)])

    def test_commented_out_test_is_ignored(self):
        text = """
        // [Fact]
        // public void RF_MAR_005_CA1_Commented() { }
        /* [Fact] public void RF_MAR_005_CA2_Block() { } */
        """
        self.assertEqual(declared(text, ".cs"), [])

    def test_display_name(self):
        text = '[Fact(DisplayName = "RF_MAR_005_CA1_via_display_name")]\npublic void Anything() { }\n'
        self.assertEqual(declared(text, ".cs"), [("RF_MAR_005_CA1_via_display_name", False)])

    def test_custom_fact_attribute_and_combined_attribute_list(self):
        text = """
        [IntegrationFact]
        public Task RF_MAR_005_CA1_Custom() => Task.CompletedTask;
        [Trait("a", "b"), Fact]
        public void RF_MAR_005_CA2_Combined() { }
        """
        self.assertEqual(declared(text, ".cs"), [("RF_MAR_005_CA1_Custom", False), ("RF_MAR_005_CA2_Combined", False)])


class TypeScriptDeclarationTests(unittest.TestCase):
    def test_it_and_test(self):
        text = """
        describe('suite', () => {
          it('RF_MAR_005_CA1_returns the original', () => {});
          test("RF_MAR_005_CA2_blocks duplicates", async () => {});
        });
        """
        self.assertEqual(declared(text, ".ts"), [("RF_MAR_005_CA1_returns", False), ("RF_MAR_005_CA2_blocks", False)])

    def test_skip_todo_fixme_and_x_prefix(self):
        text = """
        it.skip('RF_MAR_005_CA1_a', () => {});
        it.todo('RF_MAR_005_CA2_b');
        test.fixme('RF_MAR_005_CA3_c', () => {});
        xit('RF_MAR_005_CA4_d', () => {});
        it.only('RF_MAR_005_CA5_e', () => {});
        """
        self.assertEqual(declared(text, ".tsx"), [
            ("RF_MAR_005_CA1_a", True), ("RF_MAR_005_CA2_b", True), ("RF_MAR_005_CA3_c", True),
            ("RF_MAR_005_CA4_d", True), ("RF_MAR_005_CA5_e", False)])

    def test_commented_out_and_describe_only_are_ignored(self):
        text = """
        // it('RF_MAR_005_CA1_commented', () => {});
        /* test('RF_MAR_005_CA2_block', () => {}); */
        describe('RF_MAR_005_CA3_only_describe', () => {});
        test.describe('RF_MAR_005_CA4_playwright_describe', () => {});
        test.describe.serial('RF_MAR_005_CA5_serial', () => {});
        test.step('RF_MAR_005_CA6_step', async () => {});
        test.beforeEach('RF_MAR_005_CA7_hook', async () => {});
        """
        self.assertEqual(declared(text, ".ts"), [])

    def test_options_object_that_skips_counts_as_skipped(self):
        text = """
        test('RF_MAR_005_CA1_a', { skip: true }, () => {});
        it("RF_MAR_005_CA2_b", { todo: true }, () => {});
        test('RF_MAR_005_CA3_c', { fails: true }, () => {});
        test('RF_MAR_005_CA4_d', { skip }, () => {});
        test('RF_MAR_005_CA5_e', { timeout: 1000, skip: process.env.CI }, () => {});
        test('RF_MAR_005_CA6_f', { skip: false, timeout: 1000 }, () => {});
        test('RF_MAR_005_CA7_g', { timeout: 1000 }, () => {});
        test('RF_MAR_005_CA8_h', { annotation: { type: 'skip', description: 'x' } }, async () => {});
        test('RF_MAR_005_CA9_i', { skipDb: true }, () => {});
        """
        self.assertEqual(declared(text, ".ts"), [
            ("RF_MAR_005_CA1_a", True), ("RF_MAR_005_CA2_b", True), ("RF_MAR_005_CA3_c", True),
            ("RF_MAR_005_CA4_d", True), ("RF_MAR_005_CA5_e", True), ("RF_MAR_005_CA6_f", False),
            ("RF_MAR_005_CA7_g", False), ("RF_MAR_005_CA8_h", False), ("RF_MAR_005_CA9_i", False)])

    def test_options_that_cannot_be_verified_count_as_skipped(self):
        long_comment = "// reactivar cuando el servicio de hora esté disponible en el runner de CI (ver ticket del CI)"
        text = (
            "test('RF_MAR_005_CA1_a', skipEnCi, () => {});\n"
            "test('RF_MAR_005_CA2_b', { ...skipEnCi }, () => {});\n"
            "test('RF_MAR_005_CA3_c', opciones(), () => {});\n"
            f"test('RF_MAR_005_CA4_d', {long_comment}\n  {{ skip: true }}, () => {{}});\n"
            "test('RF_MAR_005_CA5_e');\n"
            "test('RF_MAR_005_CA6_f', () => {});\n"
            "test('RF_MAR_005_CA7_g', async ({ page }) => {});\n"
            "test('RF_MAR_005_CA8_h', function () {});\n"
            "test('RF_MAR_005_CA9_i', ctx => {});\n"
            f"test('RF_MAR_005_CA10_j', {long_comment}\n  () => {{}});\n"
            "test('RF_MAR_005_CA11_k' + ' regresa el original', { skip: true }, () => {});\n"
            "test('RF_MAR_005_CA12_l' as string, () => {});\n"
            "test('RF_MAR_005_CA13_m', (skipEnCi), () => {});\n"
            "test('RF_MAR_005_CA14_n', (cond ? { skip: true } : {}), () => {});\n"
            "test('RF_MAR_005_CA15_o', (done) => {});\n"
            "test('RF_MAR_005_CA16_p', ({ page }) => {});\n"
            "test('RF_MAR_005_CA17_q', { ['skip']: true }, () => {});\n"
            "test('RF_MAR_005_CA18_r', { [`todo`]: true }, () => {});\n"
            "test('RF_MAR_005_CA19_s', { get skip() { return true; } }, () => {});\n"
            "test('RF_MAR_005_CA20_t', (): void => {});\n"
            "test('RF_MAR_005_CA21_u', async ({ page }): Promise<void> => {});\n"
            "test('RF_MAR_005_CA22_v', ({ page }): Promise<void> => {});\n"
            "test('RF_MAR_005_CA23_w', <T,>(x: T): void => {});\n"
            "test('RF_MAR_005_CA24_x', { tags: ['@fast', '@smoke'], timeout: 5 }, () => {});\n"
            "test('RF_MAR_005_CA25_y', (opts): ReturnType, () => {});\n"
            "test('RF_MAR_005_CA26_z', { skip() { return true; } }, () => {});\n"
            "test('RF_MAR_005_CA27_aa', { async skip() {} }, () => {});\n"
            "test('RF_MAR_005_CA28_ab', { timeout: calcular(5) }, () => {});\n"
        )
        self.assertEqual(declared(text, ".ts"), [
            ("RF_MAR_005_CA1_a", True), ("RF_MAR_005_CA2_b", True), ("RF_MAR_005_CA3_c", True),
            ("RF_MAR_005_CA4_d", True), ("RF_MAR_005_CA5_e", True), ("RF_MAR_005_CA6_f", False),
            ("RF_MAR_005_CA7_g", False), ("RF_MAR_005_CA8_h", False), ("RF_MAR_005_CA9_i", False),
            ("RF_MAR_005_CA10_j", False), ("RF_MAR_005_CA11_k", True), ("RF_MAR_005_CA12_l", True),
            ("RF_MAR_005_CA13_m", True), ("RF_MAR_005_CA14_n", True), ("RF_MAR_005_CA15_o", False),
            ("RF_MAR_005_CA16_p", False), ("RF_MAR_005_CA17_q", True), ("RF_MAR_005_CA18_r", True),
            ("RF_MAR_005_CA19_s", True), ("RF_MAR_005_CA20_t", False), ("RF_MAR_005_CA21_u", False),
            ("RF_MAR_005_CA22_v", False), ("RF_MAR_005_CA23_w", False), ("RF_MAR_005_CA24_x", False),
            ("RF_MAR_005_CA25_y", True), ("RF_MAR_005_CA26_z", True), ("RF_MAR_005_CA27_aa", True),
            ("RF_MAR_005_CA28_ab", False)])

    def test_unclosed_title_counts_as_skipped(self):
        text = "test('RF_MAR_005_CA1_a" + " x" * (common.MAX_TS_TITLE) + "', { skip: true }, () => {});\n"
        self.assertEqual(declared(text, ".ts"), [("RF_MAR_005_CA1_a", True)])

    def test_unclosed_options_object_fails_closed(self):
        text = "test('RF_MAR_005_CA1_a', { timeout: 1" + " " * (common.MAX_TS_OPTIONS + 10) + "\n"
        self.assertEqual(declared(text, ".ts"), [("RF_MAR_005_CA1_a", True)])

    def test_each(self):
        text = "it.each([[1, 2], [3, 4]])('RF_MAR_005_CA1_sums %i', (a, b) => {});\n"
        self.assertEqual(declared(text, ".ts"), [("RF_MAR_005_CA1_sums", False)])

    def test_conditional_modifiers_with_arguments(self):
        text = """
        it.skipIf(process.env.CI)('RF_MAR_005_CA1_conditional skip', () => {});
        test.runIf(isLinux)('RF_MAR_005_CA2_conditional run', () => {});
        test.describe('suite', () => {
          test('RF_MAR_005_CA3_regex ok', () => { expect('a/b').toMatch(/["']\\//); });
          test('RF_MAR_005_CA4_after the regex', () => {});
        });
        """
        # skipIf/runIf pueden omitir la prueba en el CI: cuentan como omitidas (falla cerrado), no como evidencia.
        self.assertEqual(declared(text, ".ts"), [
            ("RF_MAR_005_CA1_conditional", True), ("RF_MAR_005_CA2_conditional", True),
            ("RF_MAR_005_CA3_regex", False), ("RF_MAR_005_CA4_after", False)])

    def test_generic_and_template_title(self):
        text = "test<Fixture>(`RF_MAR_005_CA1_template title`, async () => {});\n"
        self.assertEqual(declared(text, ".ts"), [("RF_MAR_005_CA1_template", False)])


class RegistryTests(TempRepoTestCase):
    def read(self, content: str):
        path = write(self.root, "registry.txt", content)
        return common.read_registry(path, self.root, re.compile(r"RF-[A-Z]{3}-\d{3}"), "RF implementados")

    def test_valid_entries_comments_and_blank_lines(self):
        entries, problems = self.read("# cabecera\n\nRF-MAR-005\nRF-MAR-006 BLK-F1-006   # comentario\n")
        self.assertEqual(problems, [])
        self.assertEqual([(e.id, e.block, e.line) for e in entries], [("RF-MAR-005", None, 3), ("RF-MAR-006", "BLK-F1-006", 4)])

    def test_invalid_lines_are_reported_with_line_numbers(self):
        entries, problems = self.read("rf-mar-005\nRF-MAR-005 BLK-9-9\nRF-MAR-005 BLK-F1-006 extra\nRF-MAR-005\nRF-MAR-005\n")
        self.assertEqual([e.id for e in entries], ["RF-MAR-005"])
        self.assertEqual(len(problems), 4)
        self.assertTrue(problems[0].startswith("registry.txt:1:"))
        self.assertIn("duplicado", problems[-1])

    def test_missing_registry_is_an_error_not_an_empty_registry(self):
        with self.assertRaises(common.ToolError):
            common.read_registry(self.root / "no-existe.txt", self.root, re.compile(r"RF-[A-Z]{3}-\d{3}"), "RF")


class BoundedCostTests(TempRepoTestCase):
    """Regresión de la revisión de seguridad: archivos adversarios no deben costar tiempo cuadrático."""

    LIMIT_SECONDS = 8.0
    PREFIX = "RF_MAR_005_CA1_x\n"

    def elapsed(self, text: str, suffix: str) -> float:
        started = time.monotonic()
        common.find_test_declarations(text, suffix, RF_NAME)
        return time.monotonic() - started

    def test_unclosed_attribute_parentheses_are_linear(self):
        self.assertLess(self.elapsed(self.PREFIX + "[Fact(" * 20000, ".cs"), self.LIMIT_SECONDS)

    def test_unclosed_each_calls_are_linear(self):
        self.assertLess(self.elapsed(self.PREFIX + "it.each(" * 20000, ".ts"), self.LIMIT_SECONDS)

    def test_whitespace_after_it_is_bounded(self):
        self.assertLess(self.elapsed(self.PREFIX + "it" + " " * 1_000_000, ".ts"), self.LIMIT_SECONDS)
        self.assertLess(self.elapsed(self.PREFIX + "it(" + " " * 1_000_000, ".ts"), self.LIMIT_SECONDS)

    def test_oversized_attribute_arguments_count_as_skipped_not_as_active(self):
        padding = "x" * (common.MAX_ATTRIBUTE_ARGS * 2)
        text = f'[Fact(DisplayName = "{padding}")]\npublic void RF_MAR_005_CA1_long() {{ }}\n'
        self.assertEqual(declared(text, ".cs"), [("RF_MAR_005_CA1_long", True)])

    def test_normal_attribute_arguments_still_count_as_active(self):
        text = '[Fact(DisplayName = "caso")]\npublic void RF_MAR_005_CA1_ok() { }\n'
        self.assertEqual(declared(text, ".cs"), [("RF_MAR_005_CA1_ok", False)])

    def test_oversized_test_file_with_rf_names_fails_closed(self):
        write(self.root, "tests/Big.cs", self.PREFIX + "// " + "x" * (common.MAX_TEST_FILE_BYTES + 10) + "\n")
        with self.assertRaises(common.ToolError):
            common.scan_tests(self.root, RF_NAME)

    def test_oversized_file_without_rf_names_is_not_a_problem(self):
        write(self.root, "tests/Big.cs", "// " + "x" * (common.MAX_TEST_FILE_BYTES + 10) + "\n")
        self.assertEqual(common.scan_tests(self.root, RF_NAME), [])


class WalkTests(TempRepoTestCase):
    def test_skips_ignored_directories_and_prefixes(self):
        for relative in ("a/x.cs", "node_modules/y.cs", "a/bin/z.cs", "docs/normative/n.cs", "docs/otro/o.cs", ".git/g.cs"):
            write(self.root, relative, "x")
        found = [p.relative_to(self.root).as_posix() for p in common.walk_files(
            self.root, skip_rel_prefixes=("docs/normative",), suffixes=(".cs",))]
        self.assertEqual(found, ["a/x.cs", "docs/otro/o.cs"])


if __name__ == "__main__":
    unittest.main()

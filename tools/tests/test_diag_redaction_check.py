"""Autopruebas de tools/ci/diag-redaction-check.sh, el canario de redacción del diagnóstico de SQL Server del CI Backend.

Hallazgo 5114920007 y recomendación 8274240016 de #607: el marcador ASCII y el UTF-16LE, en un archivo largo (más de 64 KB) con la
coincidencia al principio y solo caracteres permitidos, se detectan; y la prueba comprueba que nada se publicaría (las carpetas y la salida
capturada ya no existen y el resumen no trae el marcador), no solo el código de salida.
"""
import shutil
import subprocess
import tempfile
import unittest
import uuid
from pathlib import Path

from _support import TOOLS_DIR

SCRIPT = TOOLS_DIR / "ci" / "diag-redaction-check.sh"
FILLER = ("abcdefghijklmnopqrstuvwxyz0123456789_ " * 60 + "\n") * 100  # unos 230 KB de caracteres permitidos
SUITE = "  failed Jornada.IntegrationTests.SomeTests.Some_test (1s 20ms)\n    at Jornada.IntegrationTests.SomeTests.Some_test() in /src/SomeTests.cs:line 12\n  total: 3\n  failed: 1\n"


class RedactionCheckTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.root, True)
        self.output = self.root / "test-output.txt"
        self.certified = self.root / "sql-diagnostico"
        self.legacy = self.root / "sql-errorlog-no-certificado"
        self.certified.mkdir()
        self.legacy.mkdir()
        self.output.write_text(SUITE + FILLER, encoding="utf-8")
        (self.certified / "xevents.txt").write_text("capture\tactive\n" + FILLER, encoding="utf-8")
        (self.legacy / "errorlog").write_bytes(("\ufeff" + FILLER).encode("utf-16-le"))
        self.marker = "DIAG-SECRET-" + uuid.uuid4().hex

    def run_check(self):
        return subprocess.run(["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy)],
                              capture_output=True, text=True, check=False)

    def assert_nothing_published(self, result):
        self.assertEqual(result.returncode, 3, result.stdout + result.stderr)
        self.assertFalse(self.certified.exists() or self.legacy.exists() or self.output.exists(), "algo quedaría para publicar")
        self.assertNotIn(self.marker, result.stdout + result.stderr)
        self.assertNotIn(self.marker.replace("-", ""), result.stdout + result.stderr)

    def test_a_clean_run_keeps_everything_and_prints_only_the_safe_summary(self):
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertTrue((self.certified / "xevents.txt").exists() and (self.legacy / "errorlog").exists())
        self.assertIn("failed Jornada.IntegrationTests.SomeTests.Some_test (1s 20ms)", result.stdout)
        self.assertIn("in /src/SomeTests.cs:line 12", result.stdout)
        self.assertIn("total: 3", result.stdout)
        self.assertNotIn("abcdefghij", result.stdout)

    def test_an_ascii_marker_at_the_start_of_a_long_file_is_found_in_the_output_and_in_the_certified_folder(self):
        for where, identifier in (("output", False), ("certified", False), ("certified", True)):
            with self.subTest(where=where, identifier=identifier):
                self.setUp()
                marker = self.marker.replace("-", "") if identifier else self.marker
                target = self.output if where == "output" else self.certified / "wait-stats.txt"
                target.write_text(marker + "\n" + FILLER, encoding="utf-8")
                self.assert_nothing_published(self.run_check())

    def test_a_utf16_marker_at_the_start_of_a_long_file_is_found_in_the_uncertified_errorlog_and_in_the_certified_folder(self):
        for folder in ("legacy", "certified"):
            with self.subTest(folder=folder):
                self.setUp()
                target = (self.legacy / "errorlog.1") if folder == "legacy" else (self.certified / "ring-buffers.txt")
                target.write_bytes(("\ufeff" + self.marker + "\n" + FILLER).encode("utf-16-le"))
                self.assert_nothing_published(self.run_check())

    def test_a_marker_in_a_summary_line_of_the_output_is_not_printed(self):
        self.output.write_text(f"  failed Jornada.{self.marker.replace('-', '')}.Test (1s)\n" + SUITE, encoding="utf-8")
        self.assert_nothing_published(self.run_check())

    def test_a_failed_theory_row_shows_the_method_without_its_arguments(self):
        self.output.write_text(
            f'  failed Jornada.Tests.WorkdayTests.Calcula(kind: "Nocturna", note: "{self.marker}") (12ms)\n'
            '  failed Jornada.Tests.WorkdayTests.Sin_duracion(x: 1)\n' + SUITE, encoding="utf-8")
        result = self.run_check()
        self.assertEqual(result.returncode, 3)
        self.assertIn("failed Jornada.Tests.WorkdayTests.Calcula(…) (12ms)", result.stdout)
        self.assertIn("failed Jornada.Tests.WorkdayTests.Sin_duracion(…)", result.stdout)
        self.assertNotIn("Nocturna", result.stdout)
        self.assertNotIn(self.marker, result.stdout + result.stderr)

    def test_a_clean_theory_row_is_printed_without_its_arguments(self):
        self.output.write_text('  failed Jornada.Tests.WorkdayTests.Calcula(kind: "Nocturna") (12ms)\n' + SUITE, encoding="utf-8")
        result = self.run_check()
        self.assertEqual(result.returncode, 0)
        self.assertIn("failed Jornada.Tests.WorkdayTests.Calcula(…) (12ms)", result.stdout)
        self.assertNotIn("Nocturna", result.stdout)

    def test_colored_result_lines_and_totals_are_shown_without_their_ansi_codes(self):
        # The CI of #607 on f9deb51f: dotnet test colors the failed lines and the totals, and the summary lost them.
        red, green, reset = "\x1b[31;1m", "\x1b[32;1m", "\x1b[m"
        self.output.write_text(
            f"  {red}failed{reset} Jornada.IntegrationTests.SomeTests.Other_test {red}(2s){reset}\r\n"
            f"  {red}failed{reset} Jornada.Tests.WorkdayTests.Calcula(kind: \"Nocturna\") (12ms)\n"
            f"Test run summary: {red}Failed!{reset}\n  {red}error: 1{reset}\n  total: 9\n  {red}failed: 2{reset}\n  {green}succeeded: 7{reset}\n"
            + FILLER, encoding="utf-8")
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        for line in ("failed Jornada.IntegrationTests.SomeTests.Other_test (2s)", "failed Jornada.Tests.WorkdayTests.Calcula(…) (12ms)",
                     "error: 1", "total: 9", "failed: 2", "succeeded: 7"):
            self.assertIn(line, result.stdout)
        self.assertNotIn("\x1b", result.stdout)
        self.assertNotIn("Nocturna", result.stdout)
        self.assertNotIn("failed lines not shown", result.stdout)

    def test_a_failed_line_the_allowlist_cannot_show_is_counted_not_printed(self):
        self.output.write_text("  failed Jornada.Tests.Some test with spaces and data 123 (1s)\n" + SUITE, encoding="utf-8")
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("failed lines not shown: 1", result.stdout)
        self.assertNotIn("with spaces and data", result.stdout)

    def test_a_marker_split_by_an_ansi_code_is_found(self):
        head, tail = self.marker[:8], self.marker[8:]
        self.output.write_text(f"{head}\x1b[0m{tail}\n" + SUITE, encoding="utf-8")
        self.assert_nothing_published(self.run_check())

    def test_an_uncertified_file_that_does_not_decode_is_excluded_not_taken_as_clean(self):
        (self.legacy / "errorlog.2").write_bytes(b"\x00\xd8\x41")  # un sustituto UTF-16 sin pareja y un byte suelto
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertFalse((self.legacy / "errorlog.2").exists())
        self.assertTrue((self.legacy / "errorlog").exists())
        self.assertIn("errorlog.2 no se pudo leer o decodificar", result.stdout)


if __name__ == "__main__":
    unittest.main()

"""Autopruebas de tools/ci/diag-redaction-check.sh, el canario de redacción del diagnóstico de SQL Server del CI Backend.

Hallazgo 5114920007 y recomendación 8274240016 de #607: el marcador ASCII y el UTF-16LE, en un archivo largo (más de 64 KB) con la
coincidencia al principio y solo caracteres permitidos, se detectan; y la prueba comprueba que nada se publicaría (las carpetas y la salida
capturada ya no existen y el resumen no trae el marcador), no solo el código de salida. Recomendación técnica del asistente autorizado por
Eduardo, comentario 8276268078: se sube un snapshot cerrado; inventario de la carpeta certificada; una inspección fallida falla cerrado.
"""
import os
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
        self.snapshot = self.root / "snapshot"

    def run_check(self, tests_code=0, path=None):
        env = {k: v for k, v in os.environ.items() if k != "TESTS_CODE"}
        if tests_code is not None:
            env["TESTS_CODE"] = str(tests_code)
        if path:
            env["PATH"] = f"{path}:{env['PATH']}"
        return subprocess.run(["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy), str(self.snapshot)],
                              capture_output=True, text=True, check=False, env=env)

    def published(self, folder="sql-diagnostico"):
        return sorted(p.name for p in (self.snapshot / folder).iterdir()) if (self.snapshot / folder).exists() else []

    def assert_nothing_published(self, result, code=3):
        self.assertEqual(result.returncode, code, result.stdout + result.stderr)
        self.assertFalse(self.snapshot.exists() or self.output.exists(), "algo quedaría para publicar")
        self.assertNotIn(self.marker, result.stdout + result.stderr)
        self.assertNotIn(self.marker.replace("-", ""), result.stdout + result.stderr)

    def test_a_clean_run_keeps_everything_and_prints_only_the_safe_summary(self):
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.published(), ["xevents.txt"])
        self.assertEqual(self.published("sql-errorlog-no-certificado"), ["errorlog"])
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

    def test_a_utf16_marker_at_an_odd_byte_is_found_in_the_certified_folder_and_excludes_the_uncertified_errorlog(self):
        # The second alignment (hallazgo 5115492732 de la revisión de #610): one stray byte before the UTF-16LE text.
        odd = b"x" + (self.marker + "\n" + FILLER).encode("utf-16-le")
        (self.certified / "ring-buffers.txt").write_bytes(odd)
        self.assert_nothing_published(self.run_check())

        # In the uncertified folder the strict decoding of a whole errorlog already fails on the odd length: it is excluded, never published.
        self.setUp()
        (self.legacy / "errorlog.1").write_bytes(odd)
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("No certificado: 1 errorlog excluido(s)", result.stdout)
        self.assertFalse((self.snapshot / "sql-errorlog-no-certificado" / "errorlog.1").exists())
        self.assertNotIn(self.marker, result.stdout + result.stderr)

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
        self.assertEqual(self.published("sql-errorlog-no-certificado"), ["errorlog"])
        self.assertIn("No certificado: 1 errorlog excluido(s)", result.stdout)
        self.assertNotIn("errorlog.2", result.stdout)

    def test_an_unreadable_file_a_failed_conversion_or_a_failed_copy_fails_closed(self):
        fake = self.root / "bin"
        fake.mkdir()
        (fake / "iconv").write_text("#!/bin/sh\nexit 2\n")
        (fake / "iconv").chmod(0o755)
        failing_cp = self.root / "bin-cp"
        failing_cp.mkdir()
        (failing_cp / "cp").write_text("#!/bin/sh\nexit 1\n")
        (failing_cp / "cp").chmod(0o755)
        for case in ("directory", "iconv", "copy"):
            with self.subTest(case=case):
                self.setUp()
                if case == "directory":  # como root, chmod 000 no impide leer: un directorio con un nombre permitido
                    (self.certified / "sec006.txt").mkdir()
                path = {"iconv": fake, "copy": failing_cp}.get(case)  # una copia que falla no deja nada que publicar
                result = self.run_check(tests_code=1, path=path)
                self.assert_nothing_published(result, code=4)
                self.assertIn("Inspección fallida", result.stdout)

    def test_a_file_outside_the_inventory_fails_closed_and_an_errorlog_is_never_certified(self):
        (self.certified / "errorlog").write_bytes(("\ufeff" + FILLER).encode("utf-16-le"))
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.published(), ["xevents.txt"])
        (self.certified / "notas.txt").write_text("x", encoding="utf-8")
        result = self.run_check()
        self.assert_nothing_published(result, code=4)
        self.assertIn("inventario:1", result.stdout)
        self.assertNotIn("notas.txt", result.stdout)

    def test_a_late_write_to_the_folders_does_not_reach_the_snapshot_that_is_uploaded(self):
        result = self.run_check()
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        with open(self.certified / "xevents.txt", "a", encoding="utf-8") as late:
            late.write(self.marker)
        self.assertNotIn(self.marker, (self.snapshot / "sql-diagnostico" / "xevents.txt").read_text(encoding="utf-8"))

    def test_a_cancelled_run_is_partial_and_not_certified(self):
        self.output.write_text("  total: 3\n  failed: 0\n", encoding="utf-8")
        for code, missing in ((124, False), (137, False), (7, False), (143, False), (3, False), (98, True)):
            with self.subTest(code=code):
                if missing:
                    self.output.unlink()
                result = self.run_check(tests_code=code)
                self.assertEqual(result.returncode, 5, result.stdout + result.stderr)
                self.assertNotIn("Canario de redacción: sin marcador.", result.stdout)
                self.assertIn("Cancelación sin ninguna prueba fallida", result.stdout) if not missing else None
                self.assertIn("PARCIAL-NO-CERTIFICADO.txt", self.published())

    def test_only_a_complete_run_0_or_2_is_certified(self):
        for code in (0, 2):
            with self.subTest(code=code):
                self.setUp()
                result = self.run_check(tests_code=code)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn("Canario de redacción: sin marcador.", result.stdout)
                self.assertNotIn("PARCIAL-NO-CERTIFICADO.txt", self.published())

    def test_a_missing_tests_code_is_partial_never_certified(self):
        result = self.run_check(tests_code=None)
        self.assertEqual(result.returncode, 5, result.stdout + result.stderr)
        self.assertNotIn("Canario de redacción: sin marcador.", result.stdout)
        self.assertIn("PARCIAL-NO-CERTIFICADO.txt", self.published())

    # Entradas que no son archivos regulares (recomendación técnica del asistente autorizado por Eduardo, comentario 8276803523 de #610).
    def test_a_link_a_broken_link_or_a_fifo_with_an_allowed_name_is_never_followed_nor_read(self):
        outside = self.root / "fuera.txt"
        outside.write_text(self.marker + "\n", encoding="utf-8")
        for case in ("link", "broken", "fifo"):
            with self.subTest(case=case):
                self.setUp()
                outside = self.root / "fuera.txt"
                outside.write_text(self.marker + "\n", encoding="utf-8")
                entry = self.certified / "sec006.txt"
                if case == "link":
                    entry.symlink_to(outside)
                elif case == "broken":
                    entry.symlink_to(self.root / "no-existe")
                else:
                    os.mkfifo(entry)  # sin escritor: leerlo bloquearía
                result = subprocess.run(["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy), str(self.snapshot)],
                                        capture_output=True, text=True, check=False, timeout=30, env={**os.environ, "TESTS_CODE": "2"})
                self.assert_nothing_published(result, code=4)
                self.assertIn("no-regular:1", result.stdout)
                self.assertNotIn(self.marker, result.stdout + result.stderr)

    def test_an_uncertified_link_or_fifo_is_excluded_without_reading_it(self):
        outside = self.root / "fuera.txt"
        outside.write_bytes((self.marker + "\n").encode("utf-16-le"))
        (self.legacy / "errorlog.1").symlink_to(outside)
        os.mkfifo(self.legacy / "errorlog.2")
        result = subprocess.run(["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy), str(self.snapshot)],
                                capture_output=True, text=True, check=False, timeout=30, env={**os.environ, "TESTS_CODE": "2"})
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(self.published("sql-errorlog-no-certificado"), ["errorlog"])
        self.assertIn("No certificado: 2 errorlog excluido(s)", result.stdout)

    def test_a_file_name_with_the_marker_is_never_printed(self):
        (self.certified / f"notas-{self.marker}.txt").write_text("x", encoding="utf-8")
        (self.legacy / f"errorlog.{self.marker}").write_bytes(b"\x00\xd8\x41")
        result = self.run_check()
        self.assert_nothing_published(result, code=4)
        self.assertNotIn(self.marker, result.stdout + result.stderr)
        self.assertNotIn(self.marker.replace("-", ""), result.stdout + result.stderr)

    def test_a_file_over_the_byte_limit_is_not_copied(self):
        big = ("x" * 2048 + "\n").encode("utf-8")
        (self.certified / "sec006.txt").write_bytes(big)
        result = subprocess.run(["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy), str(self.snapshot)],
                                capture_output=True, text=True, check=False, timeout=30,
                                env={**os.environ, "TESTS_CODE": "2", "DIAG_MAX_BYTES": "1024"})
        self.assert_nothing_published(result, code=4)
        self.assertIn("no-regular:", result.stdout)

    def test_the_output_has_its_own_byte_limit(self):
        # f9deb51f: the output of the whole suite is bigger than a file of the diagnosis; with one limit for both the canary could not read it.
        env = {**os.environ, "TESTS_CODE": "2", "DIAG_MAX_BYTES": str(len(FILLER) * 3)}
        self.output.write_text(SUITE + FILLER * 4, encoding="utf-8")
        args = ["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy), str(self.snapshot)]
        result = subprocess.run(args, capture_output=True, text=True, check=False, timeout=30, env=env)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        result = subprocess.run(args, capture_output=True, text=True, check=False, timeout=30, env={**env, "DIAG_MAX_OUTPUT_BYTES": "1024"})
        self.assert_nothing_published(result, code=4)
        self.assertIn("salida:tamaño", result.stdout)

    def test_a_failure_shows_the_exception_type_and_the_frames_of_mtp_without_the_message(self):
        # The format of Microsoft.Testing.Platform (checked locally): frames end in ":5", not ":line 5"; the type comes before its message.
        self.output.write_text(
            "failed Jornada.Tests.SomeTests.Some_test (139ms)\n"
            f"  Shouldly.ShouldAssertException : public void Some_test {self.marker.replace('-', '')} secret message\n"
            "    at Jornada.Tests.SomeTests.Some_test() in /home/u/tests/SomeTests.cs:5\n"
            "  total: 1\n  failed: 1\n", encoding="utf-8")
        result = self.run_check(tests_code=2)
        self.assertIn("Shouldly.ShouldAssertException", result.stdout)
        self.assertIn("at Jornada.Tests.SomeTests.Some_test() in /home/u/tests/SomeTests.cs:5", result.stdout)
        self.assertNotIn("secret message", result.stdout)
        self.assert_nothing_published(result)  # the marker is in the output: code 3

    def _late_link_cp(self, name):
        # A late write between regular and cp -P: the copy of `name` leaves a broken link in the snapshot; the rest are real copies
        # (hallazgo 5115813317 de la revisión de #610).
        bin_dir = self.root / "bin"
        bin_dir.mkdir()
        fake = bin_dir / "cp"
        fake.write_text('#!/usr/bin/env bash\nsrc="${@: -2:1}" dst="${@: -1}"\n'
                        f'if [ "$(basename -- "$src")" = "{name}" ]; then exec ln -s /nonexistent/late "$dst/{name}"; fi\n'
                        'exec /bin/cp "$@"\n', encoding="utf-8")
        fake.chmod(0o755)
        return bin_dir

    def test_a_broken_link_left_in_the_uncertified_snapshot_is_excluded_and_removed(self):
        (self.legacy / "errorlog.9").write_bytes("ok".encode("utf-16-le"))
        result = self.run_check(path=self._late_link_cp("errorlog.9"))
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("excluido(s)", result.stdout)
        uncertified = self.snapshot / "sql-errorlog-no-certificado"
        self.assertNotIn("errorlog.9", [p.name for p in uncertified.iterdir()], "el enlace roto quedaría en el artefacto")

    def test_a_broken_link_left_in_the_certified_snapshot_fails_closed(self):
        (self.certified / "sec006.txt").write_text("ok\n", encoding="utf-8")
        result = self.run_check(path=self._late_link_cp("sec006.txt"))
        self.assert_nothing_published(result, code=4)

    def _failing_cp(self, name):
        # A copy that fails for `name` only, as a source the runner cannot read (as root, chmod 000 still reads): hallazgo 5115828794 de #610.
        bin_dir = self.root / "bin-fail"
        bin_dir.mkdir()
        fake = bin_dir / "cp"
        fake.write_text('#!/usr/bin/env bash\nsrc="${@: -2:1}" dst="${@: -1}"\n'
                        f'if [ "$(basename -- "$src")" = "{name}" ]; then : > "$dst/{name}"; exit 1; fi\n'
                        'exec /bin/cp "$@"\n', encoding="utf-8")
        fake.chmod(0o755)
        return bin_dir

    def test_an_errorlog_that_cannot_be_copied_is_excluded_and_the_rest_is_published(self):
        (self.legacy / "errorlog.9").write_bytes("ok".encode("utf-16-le"))
        result = self.run_check(path=self._failing_cp("errorlog.9"))
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("excluido(s)", result.stdout)
        uncertified = self.snapshot / "sql-errorlog-no-certificado"
        self.assertNotIn("errorlog.9", [p.name for p in uncertified.iterdir()], "lo copiado a medias quedaría en el artefacto")
        self.assertTrue((self.snapshot / "sql-diagnostico").exists())

    def test_a_certified_file_that_cannot_be_copied_fails_closed(self):
        (self.certified / "sec006.txt").write_text("ok\n", encoding="utf-8")
        result = self.run_check(path=self._failing_cp("sec006.txt"))
        self.assert_nothing_published(result, code=4)

    def test_a_non_shouldly_failure_shows_its_type_and_a_probe_line_but_never_a_message(self):
        # The format of Microsoft.Testing.Platform for an exception that is not of Shouldly (checked locally), and a probe line of the test.
        self.output.write_text(
            "failed Jornada.Tests.SomeTests.Some_test (14ms)\n"
            "  Xunit.MicrosoftTestingPlatform.XunitException: Microsoft.Data.SqlClient.SqlException : secret message\n"
            "    at Jornada.Tests.SomeTests.Some_test() in /src/SomeTests.cs:8\n"
            "  Standard output\n"
            "    diagnosis-probe: stage=create-database; type=Microsoft.Data.SqlClient.SqlException; numbers=262:14,5701:0\n"
            "    diagnosis-probe: stage=x; note=secret message (with parentheses)\n"
            "    diagnosis-probe: stage=waiter; type=Microsoft.Data.SqlClient.SqlException; numbers=-2:11\n"
            "    diagnosis-probe: stage=assert; type=Shouldly.ShouldAssertException; numbers=; counts=ev:12,err:3,err50000:1,errdb:2,all:40,allsince:0,allerr:7\n"
            "    diagnosis-probe: stage=assert; type=Shouldly.ShouldAssertException; numbers=; counts=text:1\n"
            "    diagnosis-probe: stage=assert; type=Shouldly.ShouldAssertException; numbers=; counts=ev:abc\n"
            "    diagnosis-probe: stage=prepare; type=System.Exception; numbers=notanumber\n"
            "    diagnosis-probe: stage=unknown; type=System.Exception; numbers=\n"
            "    diagnosis-probe: stage=prepare; type=System.Exception; numbers=; extra=alphanumeric\n"
            "  total: 1\n  failed: 1\n", encoding="utf-8")
        result = self.run_check(tests_code=2)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("  Microsoft.Data.SqlClient.SqlException\n", result.stdout)
        self.assertIn("diagnosis-probe: stage=create-database; type=Microsoft.Data.SqlClient.SqlException; numbers=262:14,5701:0\n", result.stdout)
        self.assertNotIn("secret message", result.stdout)
        # A client error has a negative number (the timeout is -2, class 11): its line is published (hallazgo 5116322288 de la revisión de #607).
        self.assertIn("diagnosis-probe: stage=waiter; type=Microsoft.Data.SqlClient.SqlException; numbers=-2:11\n", result.stdout)
        # Counters with keys of the closed list and numbers only are published; any other key or value is not.
        self.assertIn("counts=ev:12,err:3,err50000:1,errdb:2,all:40,allsince:0,allerr:7\n", result.stdout)
        self.assertNotIn("counts=text", result.stdout)
        self.assertNotIn("ev:abc", result.stdout)
        # A line of another shape is never published, even with harmless alphanumeric text (recomendación 8279766873).
        for wrong in ("notanumber", "stage=unknown", "extra=alphanumeric", "stage=x"):
            self.assertNotIn(wrong, result.stdout)

    def _slowest(self, body, tests_code=2, env=None):
        self.output.write_text(body, encoding="utf-8")
        extra = {k: v for k, v in os.environ.items() if k != "TESTS_CODE"}
        extra["TESTS_CODE"] = str(tests_code)
        extra.update(env or {})
        result = subprocess.run(["bash", str(SCRIPT), str(self.output), str(self.certified), str(self.legacy), str(self.snapshot)],
                                capture_output=True, text=True, check=False, env=extra)
        lines = [line.strip() for line in result.stdout.splitlines() if line.strip().startswith("slowest ")]
        header = [line for line in result.stdout.splitlines() if line.startswith("Pruebas más lentas")]
        return result, lines, header

    def test_the_slowest_tests_are_listed_by_name_and_milliseconds_only(self):
        # Recomendación técnica del asistente autorizado por Eduardo, comentario 8285320681: the arguments of a row are dropped before anything
        # else (a tab or a fake duration in them changes nothing), the units are read token by token, with or without spaces.
        result, lines, header = self._slowest(
            "passed Jornada.Tests.A.Fast (56ms)\n"
            "passed Jornada.Tests.A.Slow(value: \"secret\targument\") (1m 41s 100ms)\n"
            "passed Jornada.Tests.A.Fake(value: \") (9h)\") (2s)\n"
            "failed Jornada.Tests.A.Middle (2s 10ms)\n"
            "passed Jornada.Tests.A.Contiguous (1m41s100ms)\n"
            "passed Jornada.Tests.A.Long (1h 2m 3s 4ms)\n"
            "passed Jornada.Tests.A.Unknown (about a minute)\n"
            "passed Jornada.Tests.A.Empty ()\n"
            "  total: 8\n  failed: 1\n")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(lines, [
            "slowest 3723004 Jornada.Tests.A.Long",
            "slowest 101100 Jornada.Tests.A.Contiguous",
            "slowest 101100 Jornada.Tests.A.Slow(…)",
            "slowest 2010 Jornada.Tests.A.Middle",
            "slowest 2000 Jornada.Tests.A.Fake(…)",
            "slowest 56 Jornada.Tests.A.Fast",
        ])
        self.assertEqual(header, ["Pruebas más lentas (ms; orientativo, no es tiempo de pared): filas leídas 6, omitidas 2."])
        self.assertNotIn("secret", result.stdout)
        self.assertNotIn("argument", result.stdout)

    def test_the_ranking_is_bounded_and_says_when_it_is_partial(self):
        body = "".join(f"passed Jornada.Tests.B.T{n:03d} ({n}ms)\n" for n in range(1, 131)) + "  total: 130\n"
        _, lines, _ = self._slowest(body, tests_code=0)
        self.assertEqual(len(lines), 25)
        self.assertEqual(lines[0], "slowest 130 Jornada.Tests.B.T130")
        for top, expected in (("0", 25), ("-3", 25), ("abc", 25), ("007", 25), ("3", 3), ("500", 100)):
            _, lines, _ = self._slowest(body, tests_code=0, env={"DIAG_SLOWEST": top})
            self.assertEqual(len(lines), expected, top)
        result, _, header = self._slowest(body, tests_code=124)
        self.assertEqual(result.returncode, 5, result.stdout + result.stderr)
        self.assertIn("ranking parcial (las pruebas no terminaron)", header[0])

    def test_the_wall_time_of_each_assembly_is_listed_by_name_only(self):
        # The line MTP prints when an assembly ends; only its name and milliseconds, never its path (recomendación 8285320681).
        result, _, _ = self._slowest(
            "passed Jornada.Tests.A.Fast (56ms)\n"
            "/home/runner/work/x/tests/Jornada.IntegrationTests/bin/Release/net10.0/Jornada.IntegrationTests.dll (net10.0|x64) passed (1h 14m 2s 5ms)\n"
            "/home/runner/work/x/tests/Jornada.Repo.Tests/bin/Release/net10.0/Jornada.Repo.Tests.dll (net10.0|x64) failed with 1 error(s) (11m 3s)\n"
            "/secret/path/Jornada.Other.Tests.dll (net10.0|x64) passed (about an hour)\n"
            "  total: 1\n")
        lines = [line.strip() for line in result.stdout.splitlines() if line.strip().startswith("assembly ")]
        self.assertEqual(lines, ["assembly 4442005 Jornada.IntegrationTests passed", "assembly 663000 Jornada.Repo.Tests failed"])
        self.assertNotIn("/home/runner", result.stdout)
        self.assertNotIn("secret", result.stdout)

    def test_an_assembly_that_did_not_close_is_named_and_the_ranking_is_partial(self):
        # Recomendación técnica del asistente autorizado por Eduardo, comentario 8287120925: code 124 with one assembly closed and one not.
        result, _, _ = self._slowest(
            "Running tests from /r/tests/Jornada.IntegrationTests/bin/Release/net10.0/Jornada.IntegrationTests.dll (net10.0|x64)\n"
            "Running tests from /r/tests/Jornada.Repo.Tests/bin/Release/net10.0/Jornada.Repo.Tests.dll (net10.0|x64)\n"
            "Running tests from /r/tests/Jornada.Other.Tests/bin/Release/net10.0/Jornada.Other.Tests.dll (net10.0|x64)\n"
            "/r/tests/Jornada.Repo.Tests/bin/Release/net10.0/Jornada.Repo.Tests.dll (net10.0|x64) passed (11m 3s)\n"
            "/r/tests/Jornada.Other.Tests/bin/Release/net10.0/Jornada.Other.Tests.dll (net10.0|x64) passed (about an hour)\n",
            tests_code=124)
        self.assertEqual(result.returncode, 5, result.stdout + result.stderr)
        self.assertIn("cierres leídos 1, omitidos 1; parcial: solo los que cerraron.", result.stdout)
        self.assertIn("assembly 663000 Jornada.Repo.Tests passed", result.stdout)
        self.assertIn("assembly-unfinished Jornada.IntegrationTests", result.stdout)
        # Jornada.Other.Tests closed with a duration that cannot be read: omitted, but not unfinished (revisión 5118051142).
        self.assertNotIn("assembly-unfinished Jornada.Other.Tests", result.stdout)
        self.assertNotIn("/r/tests", result.stdout)

    def test_the_assembly_list_is_bounded_and_never_names_a_path_or_a_marker(self):
        # The marker goes in the assembly name (which the projection keeps) with the longest duration, closed and started but not closed.
        closings = "".join(f"/p/Jornada.T{n:02d}.Tests.dll (net10.0|x64) passed ({n}s)\n" for n in range(1, 61))
        secret = self.marker.replace("-", "")
        result, _, _ = self._slowest(
            f"Running tests from /p/Jornada.{secret}.Open.Tests.dll (net10.0|x64)\n"
            f"Running tests from /p/Jornada.T01.Tests.dll (net10.0|x64)\n"
            + closings + f"/p/Jornada.{secret}.Tests.dll (net10.0|x64) passed (2h)\n", tests_code=0)
        self.assertNotIn(secret, result.stdout)
        self.assertNotIn("assembly-unfinished", result.stdout)
        lines = [line for line in result.stdout.splitlines() if line.strip().startswith("assembly ")]
        self.assertEqual(len(lines), 50)
        self.assertIn("se muestran 50", result.stdout)
        self.assertIn("cierres leídos 60, omitidos 1, se muestran 50", result.stdout)  # the row with the marker is dropped and counted
        self.assertNotIn("/p/", result.stdout)

    def test_the_time_of_each_class_is_the_sum_of_its_tests_by_name_only(self):
        # Decisión del dueño: medir por clase antes de repartir las pruebas de integración (recomendación 8285320681).
        secret = self.marker.replace("-", "")
        result, _, _ = self._slowest(
            "passed Jornada.IntegrationTests.StructureEndpointsTests.RF_ADM_007_a (2m 4s)\n"
            "passed Jornada.IntegrationTests.StructureEndpointsTests.RF_ADM_015(day: \"secret\\t1h\") (30s 500ms)\n"
            "failed Jornada.IntegrationTests.LedgerTests.Chains (1m)\n"
            "passed Jornada.Repo.Tests.Outer+Inner.Case (5s)\n"
            f"passed Jornada.{secret}Tests.Case (3h)\n"
            "passed Jornada.IntegrationTests.LedgerTests.Unknown (about an hour)\n"
            "passed NoNamespace (1s)\n", tests_code=2)
        lines = [line.strip() for line in result.stdout.splitlines() if line.strip().startswith("class ")]
        self.assertEqual(lines, [
            "class 154500 Jornada.IntegrationTests.StructureEndpointsTests 2",
            "class 60000 Jornada.IntegrationTests.LedgerTests 1",
            "class 5000 Jornada.Repo.Tests.Outer+Inner 1"])
        # Reconciliation (8292816744): 5 rows in the ranking (the marked one and the unknown duration never reach it); NoNamespace has no class.
        self.assertIn("filas leídas 5, omitidas 2", result.stdout)
        self.assertIn("filas agrupadas 4, no agrupables 1; 3 clases.", result.stdout)
        self.assertNotIn("day:", result.stdout)  # the arguments of a Theory row never reach the class
        self.assertNotIn(secret, result.stdout)

    def test_the_class_list_is_bounded_and_says_when_it_is_partial(self):
        rows = "".join(f"passed Jornada.T.C{n:02d}.M (1s)\n" for n in range(1, 46))
        result, _, _ = self._slowest(rows, tests_code=124)
        lines = [line for line in result.stdout.splitlines() if line.strip().startswith("class ")]
        self.assertEqual(len(lines), 40)
        self.assertIn("filas agrupadas 45, no agrupables 0; 45 clases, se muestran 40; parcial: solo las pruebas que terminaron.", result.stdout)

    def test_without_rows_that_have_a_class_the_coverage_is_unknown(self):
        result, _, _ = self._slowest("passed NoNamespace (1s)\npassed Other (2s)\n", tests_code=0)
        self.assertIn("Clases: cobertura desconocida (ninguna fila del ranking tiene clase; no agrupables 2).", result.stdout)
        self.assertNotIn("  class ", result.stdout)


if __name__ == "__main__":
    unittest.main()

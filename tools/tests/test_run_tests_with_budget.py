"""Autopruebas de tools/ci/run-tests-with-budget.sh: el límite de las pruebas con lo que queda del job (recomendación técnica del asistente
autorizado por Eduardo, comentario 8276268078, de #607). Comandos sintéticos y presupuestos de segundos: ninguna espera minutos."""
import shutil
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

from _support import TOOLS_DIR

SCRIPT = TOOLS_DIR / "ci" / "run-tests-with-budget.sh"


class BudgetTests(unittest.TestCase):
    def setUp(self):
        self.root = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.root, True)
        self.output = self.root / "test-output.txt"
        self.ran = self.root / "ran"

    def run_budget(self, seconds_left, *command, reserve=0, grace=1):
        deadline = int(time.time()) + seconds_left
        started = time.monotonic()
        result = subprocess.run(["bash", str(SCRIPT), str(deadline), str(reserve), str(grace), str(self.output), *command],
                                capture_output=True, text=True, check=False, timeout=30)
        return result, time.monotonic() - started

    def test_a_budget_of_zero_or_less_never_runs_the_tests_and_fails(self):
        for left, reserve, grace in ((1, 0, 1), (-100, 0, 1), (10, 5, 5)):
            with self.subTest(left=left, reserve=reserve, grace=grace):
                result, _ = self.run_budget(left, "touch", str(self.ran), reserve=reserve, grace=grace)
                self.assertEqual(result.returncode, 98, result.stdout)
                self.assertIn("Presupuesto agotado antes de las pruebas", result.stdout)
                self.assertFalse(self.ran.exists() or self.output.exists())

    def test_invalid_parameters_or_a_grace_of_zero_never_run_the_tests(self):
        deadline = str(int(time.time()) + 60)
        for reserve, grace in (("0", "0"), ("0", ""), ("x", "1"), ("0", "-1"), ("0", "1.5")):
            with self.subTest(reserve=reserve, grace=grace):
                result = subprocess.run(["bash", str(SCRIPT), deadline, reserve, grace, str(self.output), "touch", str(self.ran)],
                                        capture_output=True, text=True, check=False, timeout=30)
                self.assertEqual(result.returncode, 98, result.stdout + result.stderr)
                self.assertIn("Parámetros inválidos del presupuesto", result.stdout)
                self.assertFalse(self.ran.exists() or self.output.exists())

    def test_the_real_code_and_the_output_of_the_tests_are_kept(self):
        result, _ = self.run_budget(30, "bash", "-c", "echo total: 3; exit 7")
        self.assertEqual(result.returncode, 7, result.stdout)
        self.assertEqual(self.output.read_text(encoding="utf-8"), "total: 3\n")
        self.assertIn("Duración de las pruebas:", result.stdout)

    def test_tests_that_attend_term_stop_at_the_limit_with_124(self):
        result, elapsed = self.run_budget(3, "sleep", "20", grace=1)
        self.assertEqual(result.returncode, 124, result.stdout)
        self.assertIn("se detuvieron con TERM", result.stdout)
        self.assertLess(elapsed, 10)

    def test_tests_that_ignore_term_are_killed_after_the_grace_with_137(self):
        result, elapsed = self.run_budget(3, "bash", "-c", "trap '' TERM; exec sleep 20", grace=1)
        self.assertEqual(result.returncode, 137, result.stdout)
        self.assertIn("se mataron con KILL", result.stdout)
        self.assertLess(elapsed, 10)


if __name__ == "__main__":
    unittest.main()

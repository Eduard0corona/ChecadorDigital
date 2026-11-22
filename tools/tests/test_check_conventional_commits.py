"""Autopruebas de tools/check_conventional_commits.py (commits y título de PR)."""
import os
import subprocess
import unittest

from _support import TempRepoTestCase, load_tool, run_tool

tool = load_tool("check_conventional_commits.py")

GIT_ENV = {
    **os.environ,
    "GIT_AUTHOR_NAME": "Test", "GIT_AUTHOR_EMAIL": "test@example.invalid",
    "GIT_COMMITTER_NAME": "Test", "GIT_COMMITTER_EMAIL": "test@example.invalid",
    "GIT_CONFIG_GLOBAL": os.devnull, "GIT_CONFIG_SYSTEM": os.devnull, "GIT_CONFIG_NOSYSTEM": "1",
}


class SubjectTests(unittest.TestCase):
    VALID = [
        "feat(BLK-F0-001): add root build props",
        "fix(BLK-F1-013): handle duplicate punch ids",
        "docs(BLK-F0-001): document conventions",
        "test(BLK-F4-099): add golden vectors",
        "refactor(BLK-F2-010): extract reader",
        "perf(BLK-F3-001): speed up sync",
        "build(BLK-F0-001): pin sdk",
        "ci(BLK-F0-001): add workflows",
        "chore(BLK-F0-001): cleanup",
        "revert(BLK-F1-006): revert punch endpoint",
        "feat(BLK-F1-006)!: change punch contract",
        "docs: clarify the README",
        "chore: update gitignore",
        # Trabajo que no es de un bloque y que `main` ya usa: documentación, CI y mantenimiento (ámbito libre o ninguno).
        "docs(D52): record the license review decision",
        "docs(ADR-016): add the CI/CD workflows",
        "docs(readme): algo",
        "ci: make claude-review fail on drafts",
        "ci(license-watch): add the weekly job",
        "chore(tools): bump the gates",
        "fix(ci): pin the action to a commit",
        # Reverts que generan git y el botón de GitHub: valen si el asunto revertido es válido.
        'Revert "feat(BLK-F0-001): add root build props"',
        'Revert "Revert "fix(BLK-F1-013): handle duplicate punch ids""',
        'Revert "docs: clarify the README"',
        # Revert de un PR fusionado por squash: el commit revertido es el título del PR más " (#N)" (rollback, AGENTS.md 8).
        'Revert "[BLK-F0-001] Monorepo y CI (#1)"',
        'Revert "Revert "[BLK-F0-001] Monorepo y CI (#1)" (#2)"',
        'Revert "docs(D52): record the license review decision (#15)"',
        "build(deps): bump xunit.v3 from 3.0.0 to 3.1.0",
        "build(deps-dev): bump typescript from 5.9.2 to 5.9.3",
        "ci(deps): bump actions/checkout from 4 to 5",
    ]
    INVALID = [
        ("Add root build props", "no sigue el formato"),
        ("feat: add root build props", "falta el ámbito de bloque"),
        ("fix: algo", "falta el ámbito de bloque"),
        ("feat(): algo", "vacío"),
        ("feat(core): algo", "no es un ID de bloque"),
        ("feat(BLK-F5-001): algo", "BLK-F[0-4]-###"),
        ("feat(blk-f0-001): algo", "mayúsculas"),
        ("feat(BLK-F0-01): algo", "BLK-F[0-4]-###"),
        ("Feat(BLK-F0-001): algo", "tipo 'Feat'"),
        ("update(BLK-F0-001): algo", "tipo 'update'"),
        ("feat(BLK-F0-001):algo", "no sigue el formato"),
        ("feat(BLK-F0-001): ", "descripción está vacía"),
        ("feat(deps): bump", "solo se admite con los tipos"),
        # El ámbito libre solo vale con docs/ci/chore; y un ID de bloque mal escrito nunca pasa como ámbito libre.
        ("feat(readme): algo", "no es un ID de bloque"),
        ("fix(tools): algo", "no es un ID de bloque"),
        ("docs(BLK-F0-01): algo", "BLK-F[0-4]-###"),
        ("ci(blk-f0-001): algo", "mayúsculas"),
        ("ci(): algo", "vacío"),
        ("ci(core)!: ", "descripción está vacía"),
        ("fixup! feat(BLK-F0-001): algo", "no sigue el formato"),
        # El revert no legitima un asunto inválido.
        ('Revert "Add root build props"', "no sigue el formato"),
        ('Revert "feat: add root build props"', "falta el ámbito de bloque"),
        ('Revert ""', "no sigue el formato"),
        ('Revert "[BLK-F5-001] Algo (#1)"', "no sigue el formato"),
        ('Revert "Monorepo y CI (#1)"', "no sigue el formato"),
    ]

    def test_valid_subjects(self):
        for subject in self.VALID:
            self.assertIsNone(tool.validate_subject(subject), msg=subject)

    def test_invalid_subjects(self):
        for subject, expected in self.INVALID:
            reason = tool.validate_subject(subject)
            self.assertIsNotNone(reason, msg=subject)
            self.assertIn(expected, reason, msg=subject)

    def test_pr_titles(self):
        for title in ("[BLK-F0-001] Monorepo, convenciones para agentes y CI de PR", "[BLK-F4-120] Algo",
                      "docs: actualizar el paquete normativo", "build(deps): bump x from 1 to 2",
                      "docs(D52): diseño de la revisión semanal por IA", "ci: make claude-review fail on drafts",
                      "fix(ci): pin the action",
                      'Revert "[BLK-F0-001] Monorepo, convenciones para agentes y CI de PR"',
                      'Revert "[BLK-F0-001] Monorepo y CI (#1)"',
                      'Revert "Revert "[BLK-F0-001] Monorepo y CI (#1)" (#2)"'):
            self.assertIsNone(tool.validate_pr_title(title), msg=title)
        for title in ("BLK-F0-001 Monorepo", "[BLK-F0-001]Monorepo", "[BLK-F0-001] ", "[blk-f0-001] Algo",
                      "[BLK-F5-001] Algo", "[BLK-F0-1] Algo", "Monorepo y CI",
                      # Un commit válido con bloque no es un título de PR válido: el PR lleva [BLK-F#-###].
                      "feat(BLK-F0-001): algo como título de PR", 'Revert "Monorepo y CI"'):
            self.assertIsNotNone(tool.validate_pr_title(title), msg=title)

    def test_ref_validation_rejects_options_and_ranges(self):
        for bad in ("--output=/tmp/x", "-n", "a..b", "a b", "a;b", "a$(b)", ""):
            with self.assertRaises(tool.ToolError, msg=bad):
                tool.check_ref("--base", bad)
        self.assertEqual(tool.check_ref("--base", "0123abcd"), "0123abcd")
        self.assertEqual(tool.check_ref("--base", "origin/main"), "origin/main")


class GitCliTests(TempRepoTestCase):
    def git(self, *args: str) -> str:
        completed = subprocess.run(["git", "-C", str(self.root), *args], capture_output=True, text=True,
                                   env=GIT_ENV, check=True)
        return completed.stdout.strip()

    def commit(self, subject: str) -> str:
        self.git("commit", "--allow-empty", "-q", "-m", subject)
        return self.git("rev-parse", "HEAD")

    def setUp(self) -> None:
        super().setUp()
        self.git("init", "-q", "-b", "main")
        self.base = self.commit("docs: initial commit")

    def gate(self, head: str, *extra: str):
        return run_tool("check_conventional_commits.py", "--repo", str(self.root), "--base", self.base, "--head", head, *extra)

    def test_valid_commits_pass(self):
        self.commit("feat(BLK-F0-001): add root build props")
        head = self.commit("ci(BLK-F0-001): add backend workflow")
        proc = self.gate(head, "--pr-title", "[BLK-F0-001] Monorepo y CI")
        self.assertExit(proc, 0)
        self.assertIn("Commits revisados: 2", proc.stdout)

    def test_malformed_commit_fails_with_a_helpful_example(self):
        self.commit("feat(BLK-F0-001): add root build props")
        bad = self.commit("Update stuff")
        head = self.commit("fix(BLK-F0-001): repair")
        proc = self.gate(head)
        self.assertExit(proc, 1)
        self.assertIn(bad[:7], proc.stdout)
        self.assertIn("Update stuff", proc.stdout)
        self.assertIn("Ejemplo de commit correcto: feat(BLK-F0-001)", proc.stdout)
        self.assertIn("inválidos: 1", proc.stdout)

    def test_malformed_pr_title_fails(self):
        head = self.commit("feat(BLK-F0-001): add root build props")
        proc = self.gate(head, "--pr-title", "Monorepo y CI")
        self.assertExit(proc, 1)
        self.assertIn("Título del PR", proc.stdout)
        self.assertIn("[BLK-F0-001]", proc.stdout)

    def test_merge_commits_are_ignored(self):
        self.git("checkout", "-q", "-b", "feature")
        self.commit("feat(BLK-F0-001): feature work")
        self.git("checkout", "-q", "main")
        self.commit("fix(BLK-F0-001): main work")
        self.git("merge", "--no-ff", "-q", "-m", "Merge branch 'feature' into main", "feature")
        head = self.git("rev-parse", "HEAD")
        proc = self.gate(head)
        self.assertExit(proc, 0)
        self.assertIn("Commits revisados: 2", proc.stdout)
        self.assertNotIn("Merge branch", proc.stdout)

    def test_unreachable_base_fails_with_fetch_depth_hint(self):
        head = self.commit("feat(BLK-F0-001): x")
        proc = run_tool("check_conventional_commits.py", "--repo", str(self.root), "--base", "deadbeefdeadbeef", "--head", head)
        self.assertExit(proc, 1)
        self.assertIn("fetch-depth: 0", proc.stdout)

    def test_option_like_ref_is_rejected_without_running_git(self):
        head = self.commit("feat(BLK-F0-001): x")
        proc = run_tool("check_conventional_commits.py", "--repo", str(self.root), "--base=--output=/tmp/pwned", "--head", head)
        self.assertNotEqual(proc.returncode, 0)

    def test_empty_range_passes(self):
        proc = self.gate(self.base)
        self.assertExit(proc, 0)
        self.assertIn("Commits revisados: 0", proc.stdout)

    def test_requires_something_to_check(self):
        proc = run_tool("check_conventional_commits.py")
        self.assertExit(proc, 2)
        proc = run_tool("check_conventional_commits.py", "--base", "abc1234")
        self.assertExit(proc, 2)

    def test_title_only_mode(self):
        self.assertExit(run_tool("check_conventional_commits.py", "--pr-title", "[BLK-F0-001] Título"), 0)
        self.assertExit(run_tool("check_conventional_commits.py", "--pr-title", "Título"), 1)


if __name__ == "__main__":
    unittest.main()

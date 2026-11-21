#!/usr/bin/env python3
"""Gate de Conventional Commits con ID de bloque (AGENTS.md regla 8; 10 §4.1).

Convención de los commits:    tipo(BLK-F#-###): descripción        p. ej.  feat(BLK-F0-001): add root build props
  - Tipos: feat, fix, docs, test, refactor, perf, build, ci, chore, revert.
  - El ámbito BLK-F[0-4]-### es obligatorio, salvo el trabajo que no es de un bloque (SUPUESTO: lo que ya usa `main`):
      * docs, ci y chore van sin ámbito o con cualquier ámbito que no sea un ID de bloque mal escrito:
        docs: clarify the README · docs(D52): record the decision · ci: make claude-review fail on drafts · ci(license-watch): add job
      * el ámbito ci con cualquier tipo, para correcciones de CI sin bloque:  fix(ci): pin the action
      * los ámbitos deps y deps-dev de Dependabot (build(deps), build(deps-dev), ci(deps)).
  - Se admite '!' antes de los dos puntos para cambios incompatibles:  feat(BLK-F1-006)!: change punch contract
  - Los commits de fusión (merge) se ignoran (git log --no-merges).
  - Un revert generado por git o por el botón "Revert" de GitHub, `Revert "<asunto válido>"`, es válido si el asunto
    que revierte lo es (también para el título del PR: `Revert "[BLK-F#-###] Título"`).
Convención del título del PR:  [BLK-F#-###] Título               p. ej.  [BLK-F0-001] Monorepo, convenciones y CI de PR
  (también se aceptan, sin bloque, los títulos de PR de docs/ci/chore, de `fix(ci)` y de Dependabot con la forma de un commit
  válido; un título con la forma `tipo(BLK-F#-###): ...` no vale: el PR de un bloque lleva [BLK-F#-###]).

Uso:
  python3 tools/check_conventional_commits.py --base <sha> --head <sha> --pr-title "<título>" [--repo DIR]
  Se puede pasar solo --pr-title, o solo --base y --head. Con commits, requiere que ambos existan en el clon
  (en GitHub Actions: actions/checkout con fetch-depth: 0).
Salida: 0 = todo válido; 1 = hay commits o título inválidos (o el rango no se pudo leer).
"""
from __future__ import annotations

import argparse
import re
import subprocess
import sys
from dataclasses import dataclass
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import EXIT_FINDINGS, EXIT_OK, ToolError, setup_stdio  # noqa: E402

TYPES = ("feat", "fix", "docs", "test", "refactor", "perf", "build", "ci", "chore", "revert")
# Tipos que no necesitan ID de bloque: documentación, CI y mantenimiento (pueden ir sin ámbito o con uno libre).
TYPES_WITHOUT_BLOCK = ("docs", "ci", "chore")
# Ámbitos sin bloque que valen con cualquier tipo (p. ej. fix(ci): ...).
NON_BLOCK_SCOPES = ("ci",)
FREE_SCOPE_RE = re.compile(r"[A-Za-z][A-Za-z0-9._/-]*")
TYPES_WITH_DEPS_SCOPE = ("build", "ci", "chore")
DEPS_SCOPES = ("deps", "deps-dev")

BLOCK_SCOPE_RE = re.compile(r"BLK-F[0-4]-\d{3}")
HEADER_RE = re.compile(r"^(?P<type>[A-Za-z]+)(?:\((?P<scope>[^()]*)\))?(?P<bang>!)?: (?P<desc>.*)$")
PR_TITLE_RE = re.compile(r"^\[(?P<block>BLK-F[0-4]-\d{3})\] (?P<title>\S.*)$")
REVERT_RE = re.compile(r'^Revert "(?P<inner>.+)"$')
# Sufijo que agrega GitHub al asunto del commit de un PR fusionado por squash: "[BLK-F0-001] Título (#1)".
SQUASH_SUFFIX_RE = re.compile(r" \(#\d+\)$")
REF_RE = re.compile(r"^[0-9A-Za-z][0-9A-Za-z._/@^~-]{0,199}$")

EXAMPLE_COMMIT = "feat(BLK-F0-001): add root build props"
EXAMPLE_TITLE = "[BLK-F0-001] Monorepo, convenciones para agentes y CI de PR"
FORMAT_HINT = (
    "Formato: tipo(BLK-F#-###): descripción. Tipos: " + ", ".join(TYPES) + ". "
    "El ámbito BLK-F[0-4]-### es obligatorio salvo en docs/ci/chore (sin ámbito o con uno libre), en fix(ci) y en los ámbitos deps/deps-dev de Dependabot."
)


def validate_subject(subject: str) -> str | None:
    """Devuelve el motivo del rechazo, o None si el asunto del commit es válido."""
    revert = REVERT_RE.match(subject)
    if revert:  # asunto que generan `git revert` y el botón de GitHub: vale si lo revertido es válido
        inner = revert.group("inner")
        # Con squash, el commit revertido de un bloque es el título del PR más " (#N)": "[BLK-F0-001] Título (#1)"
        # (rollback documentado en la plantilla del PR y en AGENTS.md regla 8).
        if validate_subject(inner) is None or validate_pr_title(SQUASH_SUFFIX_RE.sub("", inner)) is None:
            return None
        return validate_subject(inner)
    match = HEADER_RE.match(subject)
    if not match:
        return "no sigue el formato 'tipo(BLK-F#-###): descripción' (falta el tipo, los dos puntos o el espacio posterior)"
    kind = match.group("type")
    scope = match.group("scope")
    description = match.group("desc")
    if kind not in TYPES:
        return f"el tipo '{kind}' no está permitido (use minúsculas y uno de: {', '.join(TYPES)})"
    if not description.strip():
        return "la descripción está vacía"
    if scope is None:
        if kind in TYPES_WITHOUT_BLOCK:
            return None
        return f"falta el ámbito de bloque: los commits de tipo '{kind}' deben llevar (BLK-F#-###)"
    if scope == "":
        return "el ámbito está vacío '()'; use un ID de bloque BLK-F#-###"
    if BLOCK_SCOPE_RE.fullmatch(scope):
        return None
    if scope in DEPS_SCOPES:
        if kind in TYPES_WITH_DEPS_SCOPE:
            return None
        return f"el ámbito '{scope}' solo se admite con los tipos {', '.join(TYPES_WITH_DEPS_SCOPE)} (commits de Dependabot)"
    if re.fullmatch(r"BLK-F\d+-\d+", scope, re.IGNORECASE):
        return f"el ámbito '{scope}' no es un ID de bloque válido: debe ser BLK-F[0-4]-### en mayúsculas, con tres dígitos"
    if scope in NON_BLOCK_SCOPES or (kind in TYPES_WITHOUT_BLOCK and FREE_SCOPE_RE.fullmatch(scope)):
        return None
    return f"el ámbito '{scope}' no es un ID de bloque (BLK-F[0-4]-###) ni deps/deps-dev"


def validate_pr_title(title: str) -> str | None:
    """Devuelve el motivo del rechazo, o None si el título del PR es válido."""
    revert = REVERT_RE.match(title)
    if revert:  # título que propone GitHub al revertir un PR: Revert "[BLK-F#-###] Título (#N)"
        return validate_pr_title(SQUASH_SUFFIX_RE.sub("", revert.group("inner")))
    if PR_TITLE_RE.match(title):
        return None
    if validate_subject(title) is None:
        header = HEADER_RE.match(title)
        scope = header.group("scope") if header else None
        if scope is None or not BLOCK_SCOPE_RE.fullmatch(scope):
            return None  # PR sin bloque (docs/ci/chore, fix(ci) o Dependabot); un asunto con ID de bloque no es título de PR
    return "el título no sigue '[BLK-F#-###] Título' (el ID de bloque va entre corchetes, en mayúsculas, y después un espacio y el título)"


def check_ref(name: str, value: str) -> str:
    if not REF_RE.match(value) or ".." in value:
        raise ToolError(f"Valor inválido para {name}: '{value}'. Use un SHA o un nombre de referencia sin espacios ni opciones.")
    return value


@dataclass(frozen=True)
class CommitInfo:
    sha: str
    subject: str


def read_commits(repo: Path, base: str, head: str) -> list[CommitInfo]:
    """Commits de base..head sin fusiones (git log --no-merges). Sin shell; referencias validadas."""
    base = check_ref("--base", base)
    head = check_ref("--head", head)
    command = ["git", "-C", str(repo), "log", "--no-merges", "--format=%H%x1f%s%x1e", f"{base}..{head}"]
    try:
        completed = subprocess.run(command, capture_output=True, text=True, encoding="utf-8", timeout=120, check=False)
    except FileNotFoundError as exc:
        raise ToolError("No se encontró `git` en el PATH.") from exc
    except subprocess.TimeoutExpired as exc:
        raise ToolError("`git log` excedió 120 s.") from exc
    if completed.returncode != 0:
        detail = completed.stderr.strip().splitlines()
        raise ToolError(
            f"No se pudo leer el rango {base}..{head}: {detail[0] if detail else 'git falló sin detalle'}. "
            "En GitHub Actions usa actions/checkout con fetch-depth: 0 para que existan ambos commits."
        )
    commits: list[CommitInfo] = []
    for record in completed.stdout.split("\x1e"):
        record = record.strip("\n")
        if not record.strip():
            continue
        sha, _, subject = record.partition("\x1f")
        commits.append(CommitInfo(sha.strip(), subject.strip()))
    return commits


def main(argv: list[str] | None = None) -> int:
    setup_stdio()
    parser = argparse.ArgumentParser(description="Valida Conventional Commits con ID de bloque y el título del PR.")
    parser.add_argument("--base", help="SHA base del PR (el rango revisado es base..head)")
    parser.add_argument("--head", help="SHA de la punta del PR")
    parser.add_argument("--pr-title", dest="pr_title", help="título del PR, p. ej. \"[BLK-F0-001] Título\"")
    parser.add_argument("--repo", default=".", help="directorio del repositorio git (por defecto, el actual)")
    args = parser.parse_args(argv)
    if bool(args.base) != bool(args.head):
        parser.error("--base y --head se indican juntos")
    if not args.base and args.pr_title is None:
        parser.error("indica --pr-title o --base y --head")
    problems = 0
    try:
        if args.base:
            commits = read_commits(Path(args.repo), args.base, args.head)
            for commit in commits:
                reason = validate_subject(commit.subject)
                if reason:
                    problems += 1
                    print(f"commit {commit.sha[:7]} «{commit.subject}»: {reason}.")
            print(f"Commits revisados: {len(commits)} (sin fusiones); inválidos: {problems}.")
        if args.pr_title is not None:
            title = args.pr_title.strip()
            reason = validate_pr_title(title)
            if reason:
                problems += 1
                print(f"Título del PR «{title}»: {reason}.")
            else:
                print(f"Título del PR válido: «{title}».")
    except ToolError as exc:
        print(f"ERROR: {exc}")
        return EXIT_FINDINGS
    if problems:
        print(FORMAT_HINT)
        print(f"Ejemplo de commit correcto: {EXAMPLE_COMMIT}")
        print(f"Ejemplo de título de PR correcto: {EXAMPLE_TITLE}")
        return EXIT_FINDINGS
    print("OK: convención de commits y título del PR cumplidas.")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())

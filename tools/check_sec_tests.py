#!/usr/bin/env python3
"""Gate TST-093: cada requisito SEC/PRV declarado implementado tiene prueba nombrada o evidencia fechada.

Origen: 11-estrategia-de-pruebas.md (TST-093, §5.2.1) y 08-privacidad-y-seguridad.md §5 (criterio D/C/E de cada
requisito). El gate NO se ejerce sobre todos los requisitos del catálogo (los bloques que los implementan aún no
existen), sino solo sobre los IDs declarados IMPLEMENTADOS en el registro versionado tools/gates/implemented-sec.txt.
Con el registro vacío pasa con un aviso explícito.

Para cada ID registrado (SEC-### o PRV-###) exige al menos UNA de estas dos cosas:
  1. Una prueba automatizada activa (no omitida ni comentada) nombrada SEC_###_<descripción> o PRV_###_<descripción>
     (p. ej. SEC_037_SecretScanningEnabled) en tests/**, apps/** o packages/** (.cs, .ts, .tsx).
  2. Evidencia fechada bajo docs/security/evidence/: un archivo no vacío cuya ruta (nombre o carpeta) contiene el ID
     (SEC-001 o SEC_001) y una fecha AAAA-MM-DD válida, p. ej. SEC-001_2026-12-01_modelo-de-amenazas.md.

Uso:
  python3 tools/check_sec_tests.py [--root DIR] [--registry ARCHIVO] [--catalog ARCHIVO] [--evidence-dir DIR]
  python3 tools/check_sec_tests.py --report      (cobertura global informativa; no falla por faltantes)
Salida: 0 = gate cumplido (o registro vacío); 1 = faltan pruebas o evidencias, el registro es inválido o 08 no se pudo analizar.
"""
from __future__ import annotations

import argparse
import datetime
import re
import sys
from collections import defaultdict
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import (  # noqa: E402
    COMMON_SKIP_DIRS, EXIT_FINDINGS, EXIT_OK, TestDecl, ToolError, read_registry, read_text, rel, resolve_root,
    scan_tests, setup_stdio, walk_files,
)

SEC_ID_RE = re.compile(r"(?:SEC|PRV)-\d{3}")
SEC_TEST_NAME_RE = re.compile(r"(?<![A-Za-z0-9_])(?P<kind>SEC|PRV)_(?P<num>\d{3})_[A-Za-z0-9_]+")
ROW_RE = re.compile(r"^\|\s*(?P<id>(?:SEC|PRV)-\d+)\s*\|")
EVIDENCE_ID_RE = re.compile(r"(?<![A-Za-z0-9])(?P<kind>SEC|PRV)[-_](?P<num>\d{3})(?!\d)", re.IGNORECASE)
EVIDENCE_DATE_RE = re.compile(r"(?<!\d)(\d{4})-(\d{2})-(\d{2})(?!\d)")

REGISTRY_REL = "tools/gates/implemented-sec.txt"
CATALOG_GLOB = "docs/normative/v*/specs/08-privacidad-y-seguridad.md"
EVIDENCE_REL = "docs/security/evidence"


@dataclass
class Control:
    id: str
    title: str
    criterion: str
    priority: str
    line: int

    @property
    def is_mvp(self) -> bool:
        return self.priority.lower().startswith("mvp")


def parse_catalog(text: str, source: str) -> dict[str, Control]:
    """Extrae los requisitos SEC/PRV de las tablas de 08 §5.

    Formato esperado (6 columnas): | ID | Título | Descripción | Fundamento | D: ... · C: ... · E: ... | Prioridad |
    """
    controls: dict[str, Control] = {}
    for number, line in enumerate(text.splitlines(), 1):
        match = ROW_RE.match(line)
        if not match:
            continue
        cells = [c.strip() for c in re.split(r"(?<!\\)\|", line.strip().strip("|"))]
        if not SEC_ID_RE.fullmatch(match.group("id")):
            raise ToolError(f"{source}:{number}: ID '{match.group('id')}' con formato inesperado (se espera SEC-### o PRV-###).")
        if len(cells) != 6:
            raise ToolError(
                f"{source}:{number}: la fila de {match.group('id')} tiene {len(cells)} columnas y se esperaban 6 "
                "(ID | Título | Descripción | Fundamento | Criterio D/C/E | Prioridad). ¿Cambió el formato de 08? "
                "Actualiza el parser en tools/check_sec_tests.py."
            )
        if not re.match(r"^D:.*C:.*E:", cells[4], re.DOTALL):
            raise ToolError(f"{source}:{number}: el criterio de {match.group('id')} no tiene el formato 'D: ... · C: ... · E: ...'. ¿Cambió el formato de 08?")
        if match.group("id") in controls:
            raise ToolError(f"{source}:{number}: {match.group('id')} está duplicado (primero en la línea {controls[match.group('id')].line}).")
        controls[match.group("id")] = Control(match.group("id"), cells[1], cells[4], cells[5], number)
    if not controls:
        raise ToolError(f"{source}: no se encontró ninguna fila '| SEC-### | ...' ni '| PRV-### | ...'. ¿Cambió el formato de 08 o la ruta es incorrecta?")
    return controls


def locate_catalog(root: Path, explicit: str | None) -> Path:
    if explicit:
        path = Path(explicit)
        if not path.is_file():
            raise ToolError(f"No existe el catálogo indicado: {path}")
        return path
    candidates = sorted(root.glob(CATALOG_GLOB), key=lambda p: [int(x) if x.isdigit() else x for x in re.split(r"(\d+)", p.parts[-3])])
    if not candidates:
        raise ToolError(f"No se encontró {CATALOG_GLOB} bajo {root}. ¿Es la raíz correcta del repositorio?")
    return candidates[-1]


# --------------------------------------------------------------------------------------------
# Pruebas y evidencia
# --------------------------------------------------------------------------------------------

def index_tests(decls: list[TestDecl]) -> dict[str, list[TestDecl]]:
    index: dict[str, list[TestDecl]] = defaultdict(list)
    for decl in decls:
        m = SEC_TEST_NAME_RE.fullmatch(decl.name)
        if m:
            index[f"{m.group('kind')}-{m.group('num')}"].append(decl)
    return index


def valid_date_in(text: str) -> str | None:
    for m in EVIDENCE_DATE_RE.finditer(text):
        try:
            datetime.date(int(m.group(1)), int(m.group(2)), int(m.group(3)))
        except ValueError:
            continue
        return m.group(0)
    return None


def index_evidence(evidence_dir: Path, root: Path) -> dict[str, list[str]]:
    """ID → archivos de evidencia fechada (ruta relativa a la raíz del repositorio)."""
    index: dict[str, list[str]] = defaultdict(list)
    if not evidence_dir.is_dir():
        return index
    for path in walk_files(evidence_dir, skip_dirs=COMMON_SKIP_DIRS):
        try:
            if path.stat().st_size == 0:
                continue
        except OSError:
            continue
        relative = path.relative_to(evidence_dir).as_posix()
        if not valid_date_in(relative):
            continue
        for m in EVIDENCE_ID_RE.finditer(relative):
            index[f"{m.group('kind').upper()}-{m.group('num')}"].append(rel(path, root))
    return index


@dataclass
class GateResult:
    findings: list[str] = field(default_factory=list)
    notices: list[str] = field(default_factory=list)
    ok_lines: list[str] = field(default_factory=list)
    complete: int = 0


def evaluate(controls: dict[str, Control], registry: list, tests: dict[str, list[TestDecl]],
             evidence: dict[str, list[str]]) -> GateResult:
    result = GateResult()
    for entry in registry:
        control = controls.get(entry.id)
        if control is None:
            result.findings.append(f"{entry.id}: declarado en el registro (línea {entry.line}) pero no existe en 08-privacidad-y-seguridad.md.")
            continue
        if not control.is_mvp:
            result.notices.append(f"AVISO: {control.id} tiene prioridad '{control.priority}' en 08 (no es MVP puro); se exige igualmente por estar declarado.")
        hits = tests.get(control.id, [])
        active = [h for h in hits if not h.skipped]
        proofs = evidence.get(control.id, [])
        if active or proofs:
            result.complete += 1
            how = f"prueba {active[0].name} ({active[0].path}:{active[0].line})" if active else f"evidencia {proofs[0]}"
            result.ok_lines.append(f"{control.id}: {how}.")
            continue
        skipped = [h for h in hits if h.skipped]
        extra = f" Solo hay pruebas omitidas: {', '.join(f'{h.path}:{h.line}' for h in skipped)}." if skipped else ""
        prefix = control.id.replace("-", "_")
        result.findings.append(
            f"{control.id} ({control.title}): falta una prueba activa nombrada {prefix}_<descripción> o evidencia fechada "
            f"en {EVIDENCE_REL}/ con nombre que incluya {control.id} y una fecha AAAA-MM-DD.{extra} "
            f"Criterio (08:{control.line}): {control.criterion}"
        )
    return result


def print_report(controls: dict[str, Control], registry: list, tests: dict[str, list[TestDecl]],
                 evidence: dict[str, list[str]], problems: list[str]) -> None:
    registered = {e.id for e in registry}
    mvp = [c for c in controls.values() if c.is_mvp]
    with_test = [c.id for c in mvp if any(not h.skipped for h in tests.get(c.id, []))]
    with_evidence = [c.id for c in mvp if evidence.get(c.id)]
    covered = sorted(set(with_test) | set(with_evidence))
    complete = evaluate(controls, registry, tests, evidence).complete
    print("Cobertura implementada de requisitos SEC/PRV (informe; TST-093; no falla por faltantes)")
    sec = sum(1 for c in controls.values() if c.id.startswith("SEC"))
    print(f"  Requisitos en 08: {len(controls)} (SEC: {sec}, PRV: {len(controls) - sec}); de prioridad MVP: {len(mvp)}")
    pct = (100.0 * len(covered) / len(mvp)) if mvp else 0.0
    print(f"  MVP con prueba o evidencia: {len(covered)} de {len(mvp)} ({pct:.1f} %) (con prueba: {len(with_test)}, con evidencia: {len(with_evidence)})")
    print(f"  Declarados implementados en {REGISTRY_REL}: {len(registered)} (completos: {complete}, con faltantes: {len(registered) - complete})")
    for problem in problems:
        print(f"AVISO: {problem}")
    if covered or registered:
        print("  Detalle (declarados o con prueba/evidencia):")
        for cid in sorted(registered | set(covered)):
            state = "prueba" if cid in with_test else ("evidencia" if cid in with_evidence else "falta")
            flag = "registrado" if cid in registered else "sin registrar"
            print(f"    {cid} ({flag}): {state}")


def main(argv: list[str] | None = None) -> int:
    setup_stdio()
    parser = argparse.ArgumentParser(description="Gate TST-093: prueba SEC_###_/PRV_###_ o evidencia fechada por cada requisito declarado implementado.")
    parser.add_argument("--root", default=None, help="raíz del repositorio (por defecto, la carpeta que contiene tools/)")
    parser.add_argument("--registry", default=None, help=f"registro de requisitos implementados (por defecto {REGISTRY_REL} bajo la raíz)")
    parser.add_argument("--catalog", default=None, help="08-privacidad-y-seguridad.md (por defecto, el del paquete normativo vigente)")
    parser.add_argument("--evidence-dir", default=None, help=f"carpeta de evidencia (por defecto {EVIDENCE_REL} bajo la raíz)")
    parser.add_argument("--report", action="store_true", help="informe de cobertura global; no falla por faltantes")
    args = parser.parse_args(argv)
    try:
        root = resolve_root(args.root)
        catalog_path = locate_catalog(root, args.catalog)
        controls = parse_catalog(read_text(catalog_path), rel(catalog_path, root))
        registry_path = Path(args.registry) if args.registry else root / REGISTRY_REL
        registry, problems = read_registry(registry_path, root, SEC_ID_RE, "requisitos SEC/PRV implementados")
        tests = index_tests(scan_tests(root, SEC_TEST_NAME_RE))
        evidence = index_evidence(Path(args.evidence_dir) if args.evidence_dir else root / EVIDENCE_REL, root)
    except ToolError as exc:
        print(f"ERROR: {exc}")
        return EXIT_FINDINGS
    if args.report:
        print_report(controls, registry, tests, evidence, problems)
        return EXIT_OK
    for problem in problems:
        print(problem)
    if problems:
        print(f"Registro inválido: {len(problems)} problema(s) en {rel(registry_path, root)}.")
        return EXIT_FINDINGS
    if not registry:
        print(f"AVISO: {rel(registry_path, root)} no declara ningún requisito SEC/PRV implementado; el gate TST-093 no se ejerce "
              f"todavía (los bloques que los implementan aún no existen). Al cerrar un bloque, agrega sus IDs al registro. "
              f"08 analizado: {len(controls)} requisitos.")
        return EXIT_OK
    result = evaluate(controls, registry, tests, evidence)
    for line in result.notices:
        print(line)
    for line in result.ok_lines:
        print(line)
    for line in result.findings:
        print(line)
    if result.findings:
        print(f"TST-093: {len(result.findings)} hallazgo(s) en {len(registry)} requisito(s) declarado(s). "
              "Agrega la prueba SEC_###_/PRV_###_ o la evidencia fechada (11, TST-093), o corrige el registro.")
        return EXIT_FINDINGS
    print(f"OK: TST-093 cumplido para {len(registry)} requisito(s) declarado(s).")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())

#!/usr/bin/env python3
"""Gate TST-090: cada CA de un RF declarado implementado tiene una prueba nombrada RF_XXX_NNN_CAn_...

Origen: 11-estrategia-de-pruebas.md (TST-090, §5.2.1) y 10 §4.2 sección 8. El gate NO se ejerce sobre todos los RF
del documento 02 (los bloques que los implementan aún no existen), sino solo sobre los IDs declarados IMPLEMENTADOS
en el registro versionado tools/gates/implemented-rf.txt. Con el registro vacío pasa con un aviso explícito.

Para cada RF registrado exige, por cada CA exigible de 02-vision-y-requisitos.md (se extraen con un parser tolerante;
los CA marcados "(Fase 2)" o "(Futuro)" se difieren y no se exigen), una prueba automatizada activa (no omitida ni
comentada) nombrada RF_<ÁREA>_<NNN>_CA<n>_<descripción>, por ejemplo RF_MAR_005_CA1_DuplicateReturnsOriginal:
  - C# (xUnit v3): método con [Fact]/[Theory] con ese nombre (o DisplayName).
  - TypeScript (Vitest/Playwright): it()/test() cuyo título contiene ese nombre.
Se busca en tests/**, apps/** y packages/** (.cs, .ts, .tsx). Una prueba con Skip/skip/todo/fixme no cuenta.

Uso:
  python3 tools/check_rf_tests.py [--root DIR] [--registry ARCHIVO] [--requirements ARCHIVO]
  python3 tools/check_rf_tests.py --report      (cobertura global informativa; no falla por faltantes)
Salida: 0 = gate cumplido (o registro vacío); 1 = faltan pruebas, el registro es inválido o 02 no se pudo analizar.
"""
from __future__ import annotations

import argparse
import re
import sys
from collections import defaultdict
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import (  # noqa: E402
    EXIT_FINDINGS, EXIT_OK, TestDecl, ToolError, read_registry, read_text, rel, resolve_root, scan_tests,
    setup_stdio,
)

RF_ID_RE = re.compile(r"RF-[A-Z]{3}-\d{3}")
RF_TEST_NAME_RE = re.compile(r"(?<![A-Za-z0-9_])RF_(?P<area>[A-Z]{3})_(?P<num>\d{3})_CA(?P<ca>\d+)_[A-Za-z0-9_]+")
HEADING_RE = re.compile(r"^#### (?P<id>RF-[A-Z]{3}-\d{3}) · (?P<title>\S.*?)\s*$")
LOOSE_HEADING_RE = re.compile(r"^#{1,6}\s+RF-[A-Z]{3}-\d{3}\b")
CA_RE = re.compile(r"^\s*[-*]\s+\*\*CA(?P<n>\d+)(?:\s*\((?P<note>[^)]*)\))?:\*\*\s*(?P<text>.*)$")
CA_LOOSE_RE = re.compile(r"^\s*[-*]\s+\*\*\s*CA\s*\d")
ANY_HEADING_RE = re.compile(r"^#{1,6}\s")
STATUS_RE = re.compile(r"^`(?P<status>[^`]+)`")
DEFERRED_NOTE_RE = re.compile(r"fase\s*[2-9]|futuro", re.IGNORECASE)

REGISTRY_REL = "tools/gates/implemented-rf.txt"
REQUIREMENTS_GLOB = "docs/normative/v*/specs/02-vision-y-requisitos.md"


# --------------------------------------------------------------------------------------------
# Parser de 02-vision-y-requisitos.md
# --------------------------------------------------------------------------------------------

@dataclass
class Criterion:
    number: int
    text: str
    note: str
    deferred: bool
    line: int


@dataclass
class Requirement:
    id: str
    title: str
    status: str
    line: int
    criteria: dict[int, Criterion] = field(default_factory=dict)

    @property
    def is_mvp(self) -> bool:
        return self.status.lower().startswith("mvp")

    def required(self) -> list[Criterion]:
        return [c for _, c in sorted(self.criteria.items()) if not c.deferred]


def parse_requirements(text: str, source: str) -> dict[str, Requirement]:
    """Extrae RF y CA de 02. Falla con un mensaje claro si cambia el formato esperado.

    Formato esperado:
        #### RF-XXX-NNN · Título
        `MVP` · Traza: ...                     (la primera línea tras el encabezado; estado entre acentos graves)
        - **CA1:** Dado ... entonces ...       (también "- **CA3 (Fase 2):** ..." para un CA diferido)
    """
    lines = text.splitlines()
    requirements: dict[str, Requirement] = {}
    current: Requirement | None = None
    for index, line in enumerate(lines):
        number = index + 1
        heading = HEADING_RE.match(line)
        if heading:
            rf_id = heading.group("id")
            if rf_id in requirements:
                raise ToolError(f"{source}:{number}: el encabezado de {rf_id} está duplicado (primero en la línea {requirements[rf_id].line}).")
            status = "?"
            for follow in lines[index + 1:index + 4]:
                if follow.strip():
                    found = STATUS_RE.match(follow.strip())
                    if found:
                        status = found.group("status")
                    break
            current = Requirement(rf_id, heading.group("title"), status, number)
            requirements[rf_id] = current
            continue
        if LOOSE_HEADING_RE.match(line):
            raise ToolError(
                f"{source}:{number}: encabezado de RF con un formato no reconocido: '{line.strip()[:80]}'. "
                "Se esperaba '#### RF-XXX-NNN · Título'. ¿Cambió el formato de 02? Actualiza el parser en tools/check_rf_tests.py."
            )
        if ANY_HEADING_RE.match(line):
            current = None
            continue
        if current is None:
            continue
        strict = CA_RE.match(line)
        if strict:
            n = int(strict.group("n"))
            if n in current.criteria:
                raise ToolError(f"{source}:{number}: {current.id} repite CA{n} (primero en la línea {current.criteria[n].line}).")
            note = (strict.group("note") or "").strip()
            current.criteria[n] = Criterion(n, strict.group("text").replace("**", "").strip(), note,
                                            bool(note and DEFERRED_NOTE_RE.search(note)), number)
        elif CA_LOOSE_RE.match(line):
            raise ToolError(
                f"{source}:{number}: CA con un formato no reconocido en {current.id}: '{line.strip()[:80]}'. "
                "Se esperaba '- **CAn:** ...' o '- **CAn (Fase 2):** ...'. ¿Cambió el formato de 02? Actualiza el parser en tools/check_rf_tests.py."
            )
    if not requirements:
        raise ToolError(f"{source}: no se encontró ningún encabezado '#### RF-XXX-NNN · Título'. ¿Cambió el formato de 02 o la ruta es incorrecta?")
    if not any(r.criteria for r in requirements.values()):
        raise ToolError(f"{source}: se encontraron {len(requirements)} RF pero ningún CA con el formato '- **CAn:** ...'. ¿Cambió el formato de 02?")
    return requirements


def locate_requirements(root: Path, explicit: str | None) -> Path:
    if explicit:
        path = Path(explicit)
        if not path.is_file():
            raise ToolError(f"No existe el archivo de requisitos indicado: {path}")
        return path
    candidates = sorted(root.glob(REQUIREMENTS_GLOB), key=lambda p: [int(x) if x.isdigit() else x for x in re.split(r"(\d+)", p.parts[-3])])
    if not candidates:
        raise ToolError(f"No se encontró {REQUIREMENTS_GLOB} bajo {root}. ¿Es la raíz correcta del repositorio?")
    return candidates[-1]


# --------------------------------------------------------------------------------------------
# Evaluación
# --------------------------------------------------------------------------------------------

def test_prefix(rf_id: str, ca: int) -> str:
    return f"{rf_id.replace('-', '_')}_CA{ca}_"


def index_tests(decls: list[TestDecl]) -> dict[tuple[str, int], list[TestDecl]]:
    index: dict[tuple[str, int], list[TestDecl]] = defaultdict(list)
    for decl in decls:
        m = RF_TEST_NAME_RE.fullmatch(decl.name)
        if m:
            index[(f"RF-{m.group('area')}-{m.group('num')}", int(m.group("ca")))].append(decl)
    return index


@dataclass
class GateResult:
    findings: list[str] = field(default_factory=list)
    notices: list[str] = field(default_factory=list)
    ok_lines: list[str] = field(default_factory=list)
    complete: int = 0


def evaluate(requirements: dict[str, Requirement], registry: list, decls: list[TestDecl]) -> GateResult:
    result = GateResult()
    index = index_tests(decls)
    for entry in registry:
        rf = requirements.get(entry.id)
        if rf is None:
            result.findings.append(f"{entry.id}: declarado en el registro (línea {entry.line}) pero no existe en 02-vision-y-requisitos.md.")
            continue
        required = rf.required()
        if not required:
            result.findings.append(f"{rf.id}: no tiene CA exigibles en 02; no hay nada que probar. Retíralo del registro o revisa 02.")
            continue
        missing = 0
        for ca in required:
            hits = index.get((rf.id, ca.number), [])
            active = [h for h in hits if not h.skipped]
            if active:
                continue
            missing += 1
            skipped = [h for h in hits if h.skipped]
            extra = f" Solo hay pruebas omitidas: {', '.join(f'{h.path}:{h.line}' for h in skipped)}." if skipped else ""
            snippet = ca.text if len(ca.text) <= 140 else ca.text[:137] + "..."
            result.findings.append(
                f"{rf.id} CA{ca.number}: falta una prueba activa nombrada {test_prefix(rf.id, ca.number)}<descripción> "
                f"(02:{ca.line}: «{snippet}»).{extra}"
            )
        for ca in sorted(rf.criteria.values(), key=lambda c: c.number):
            if ca.deferred:
                result.notices.append(f"AVISO: {rf.id} CA{ca.number} está marcado ({ca.note}) en 02: se difiere y no se exige.")
        known = set(rf.criteria)
        for (rf_id, ca_number), hits in index.items():
            if rf_id == rf.id and ca_number not in known:
                for h in hits:
                    result.notices.append(f"AVISO: {h.path}:{h.line}: {h.name} nombra CA{ca_number}, que no existe en {rf.id} de 02 (¿errata?).")
        if missing == 0:
            result.complete += 1
            result.ok_lines.append(f"{rf.id}: {len(required)}/{len(required)} CA con prueba nombrada.")
    return result


def print_report(requirements: dict[str, Requirement], registry: list, decls: list[TestDecl], registry_problems: list[str]) -> None:
    index = index_tests(decls)
    statuses: dict[str, int] = defaultdict(int)
    for rf in requirements.values():
        statuses[status_label(rf.status)] += 1
    mvp = [r for r in requirements.values() if r.is_mvp]
    exigible = sum(len(r.required()) for r in mvp)
    deferred = sum(len(r.criteria) - len(r.required()) for r in mvp)
    covered = sum(1 for r in mvp for ca in r.required() if any(not h.skipped for h in index.get((r.id, ca.number), [])))
    skipped_only = sum(
        1 for r in mvp for ca in r.required()
        if index.get((r.id, ca.number)) and all(h.skipped for h in index[(r.id, ca.number)])
    )
    registered = {e.id for e in registry}
    evaluation = evaluate(requirements, registry, decls)
    print("Cobertura implementada de CA por RF (informe; TST-090; no falla por faltantes)")
    print(f"  RF en 02: {len(requirements)} ({', '.join(f'{k}: {v}' for k, v in sorted(statuses.items()))})")
    print(f"  CA exigibles en RF MVP: {exigible} (se difieren {deferred} marcados Fase 2/Futuro)")
    pct = (100.0 * covered / exigible) if exigible else 0.0
    print(f"  CA MVP con prueba nombrada activa: {covered} de {exigible} ({pct:.1f} %); solo con pruebas omitidas: {skipped_only}")
    print(f"  RF declarados implementados en {REGISTRY_REL}: {len(registered)} (completos: {evaluation.complete}, "
          f"con faltantes: {len(registered) - evaluation.complete})")
    orphan_names = sorted({d.name for d in decls if _rf_of(d.name) not in requirements})
    if orphan_names:
        print(f"  Pruebas con nombre RF_* que no corresponden a ningún RF de 02: {len(orphan_names)} (p. ej. {orphan_names[0]})")
    for problem in registry_problems:
        print(f"AVISO: {problem}")
    shown = [r for r in requirements.values() if r.id in registered or any((r.id, n) in index for n in r.criteria)]
    if shown:
        print("  Detalle (RF declarados o con alguna prueba nombrada):")
        for rf in sorted(shown, key=lambda r: r.id):
            marks = []
            for ca in sorted(rf.criteria.values(), key=lambda c: c.number):
                hits = index.get((rf.id, ca.number), [])
                state = "ok" if any(not h.skipped for h in hits) else ("omitida" if hits else ("diferido" if ca.deferred else "falta"))
                marks.append(f"CA{ca.number}={state}")
            flag = "registrado" if rf.id in registered else "sin registrar"
            print(f"    {rf.id} [{rf.status}] ({flag}): {' '.join(marks)}")


def status_label(status: str) -> str:
    found = re.match(r"^(MVP|Fase \d|Futuro)", status, re.IGNORECASE)
    return found.group(1) if found else "?"


def _rf_of(name: str) -> str:
    m = RF_TEST_NAME_RE.fullmatch(name)
    return f"RF-{m.group('area')}-{m.group('num')}" if m else ""


# --------------------------------------------------------------------------------------------
# Principal
# --------------------------------------------------------------------------------------------

def main(argv: list[str] | None = None) -> int:
    setup_stdio()
    parser = argparse.ArgumentParser(description="Gate TST-090: una prueba nombrada RF_XXX_NNN_CAn_... por cada CA de cada RF declarado implementado.")
    parser.add_argument("--root", default=None, help="raíz del repositorio (por defecto, la carpeta que contiene tools/)")
    parser.add_argument("--registry", default=None, help=f"registro de RF implementados (por defecto {REGISTRY_REL} bajo la raíz)")
    parser.add_argument("--requirements", default=None, help="02-vision-y-requisitos.md (por defecto, el del paquete normativo vigente)")
    parser.add_argument("--report", action="store_true", help="informe de cobertura global; no falla por faltantes")
    args = parser.parse_args(argv)
    try:
        root = resolve_root(args.root)
        requirements_path = locate_requirements(root, args.requirements)
        requirements = parse_requirements(read_text(requirements_path), rel(requirements_path, root))
        registry_path = Path(args.registry) if args.registry else root / REGISTRY_REL
        registry, problems = read_registry(registry_path, root, RF_ID_RE, "RF implementados")
        decls = scan_tests(root, RF_TEST_NAME_RE)
    except ToolError as exc:
        print(f"ERROR: {exc}")
        return EXIT_FINDINGS
    if args.report:
        print_report(requirements, registry, decls, problems)
        return EXIT_OK
    for problem in problems:
        print(problem)
    if problems:
        print(f"Registro inválido: {len(problems)} problema(s) en {rel(registry_path, root)}.")
        return EXIT_FINDINGS
    if not registry:
        print(f"AVISO: {rel(registry_path, root)} no declara ningún RF implementado; el gate TST-090 no se ejerce todavía "
              f"(los bloques que implementan los RF aún no existen). Al cerrar un bloque, agrega sus RF al registro. "
              f"02 analizado: {len(requirements)} RF.")
        return EXIT_OK
    result = evaluate(requirements, registry, decls)
    for line in result.notices:
        print(line)
    for line in result.ok_lines:
        print(line)
    for line in result.findings:
        print(line)
    if result.findings:
        print(f"TST-090: {len(result.findings)} hallazgo(s) en {len(registry)} RF declarado(s). "
              "Nombra las pruebas RF_XXX_NNN_CAn_... (10 §4.2, sección 8) o corrige el registro.")
        return EXIT_FINDINGS
    print(f"OK: TST-090 cumplido para {len(registry)} RF declarado(s).")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())

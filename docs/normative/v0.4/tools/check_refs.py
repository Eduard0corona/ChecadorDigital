#!/usr/bin/env python3
"""Verificador de IDs trazables de la documentación de Control de Jornada.

Uso:
    python3 docs/normative/v0.4/tools/check_refs.py [--docs RAÍZ_DEL_PAQUETE] [--json SALIDA.json] [--quiet]

Extrae los IDs definidos (NRM, PRV, SEC, RF-*, RNF, RN, MET, REP, ADR, ENT-*,
API-*, UX, BLK-*, TST, CP) en sus documentos dueños y detecta:
  1. IDs duplicados en su documento dueño (dos encabezados que definen el mismo ID,
     o dos filas de la misma tabla con el mismo ID en la primera celda).
  2. Referencias a IDs inexistentes en cualquier documento.

Reglas de extracción:
  * Definición por encabezado: encabezado Markdown (##..######) cuyo texto
    (sin numeración de sección ni ★) empieza con un ID del tipo del documento
    dueño; todos los IDs de ese tipo en el mismo encabezado se consideran
    definidos (p. ej. "ENT-Geofence · … y ENT-GeofenceVersion · …").
  * Definición por tabla: fila cuya primera celda es exactamente un ID del
    tipo del documento dueño (se ignoran **, `, ★).
  * ADR: un archivo docs/adr/ADR-###-*.md del paquete define ADR-###.
  * Referencias: toda aparición de un patrón de ID en cualquier documento.
    Rangos "X-001..005", "X-001–005", "X-001…040", "X-001 a 005": se verifican
    solo los extremos (los huecos de numeración son intencionales).
    Listas "X-006/007/008" y "X-020, 021": se expanden.
  * En 09 se aceptan referencias abreviadas a RF en tablas ("ADM-008",
    "MAR-001..005") y se verifican como RF-<MOD>-###.
También exporta (--json) el grafo de secciones: para cada ID definido, los IDs
mencionados en su sección; lo usa tools/build_matrix.py.
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from collections import defaultdict
from pathlib import Path

# Raíz del paquete normativo (docs/normative/vX.Y/): este archivo vive en <raíz>/tools/.
DEFAULT_DOCS = Path(__file__).resolve().parent.parent

# tipo -> (regex del ID completo, documento dueño (prefijo de archivo))
KINDS = {
    "NRM": (r"NRM-\d{3}", "01-"),
    "PRV": (r"PRV-\d{3}", "08-"),
    "SEC": (r"SEC-\d{3}", "08-"),
    "RF": (r"RF-[A-Z]{3}-\d{3}", "02-"),
    "RNF": (r"RNF-\d{3}", "02-"),
    "RN": (r"RN-\d{3}", "03-"),
    "CP": (r"CP-\d{2}", "03-"),
    "MET": (r"MET-\d{3}", "04-"),
    "REP": (r"REP-\d{3}", "04-"),
    "ADR": (r"ADR-\d{3}", "adr/"),
    "ENT": (r"ENT-[A-Z][A-Za-z0-9]*", "06-"),
    "API": (r"API-[A-Za-z][A-Za-z0-9]*(?:-[A-Z][A-Za-z0-9]*)*", "07-"),
    "UX": (r"UX-\d{3}", "09-"),
    "BLK": (r"BLK-F\d-\d{3}", "10-"),
    "TST": (r"TST-\d{3}", "11-"),
}
LB = r"(?<![\w-])"  # evita REP-001 dentro de RF-REP-001, etc.
ID_RE = {k: re.compile(LB + "(" + rx + r")(?![\w])") for k, (rx, _) in KINDS.items()}
ANY_ID_RE = re.compile(LB + "(" + "|".join(rx for rx, _ in KINDS.values()) + r")(?![\w])")
NUMERIC_KIND_RE = re.compile(r"^(?P<prefix>.*-)(?P<num>\d+)$")
RANGE_TAIL_RE = re.compile(r"^\s*(?:\.\.|…|–|—|\s+a\s+)\s*(?:(?P<p>[A-Z]{2,3}(?:-[A-Z]{3}|-F\d)?-))?(?P<n>\d{2,3})(?![\d\w])")
LIST_TAIL_RE = re.compile(r"^(?:\s*(?:/|,)\s*(?P<n>\d{2,3})(?![\d\w:.]|\s*(?:h|min|%|días|MB|KB)\b))")
RF_ABBR_RE = re.compile(r"(?<![\w-])(MAR|VER|MOD|TUR|INC|VAC|AUS|HEX|COR|NOT|ADM|AUT|INT|PLT)-(\d{3})(?:\s*(?:\.\.|…|–)\s*(\d{3}))?")
HEADING_RE = re.compile(r"^(#{2,6})\s+(.*)$")
# placeholders que no son IDs reales
IGNORE = {"API-REST"}


def kind_of(id_: str) -> str | None:
    for k, rx in ID_RE.items():
        if rx.fullmatch(id_):
            return k
    return None


def owner_matches(kind: str, relpath: str) -> bool:
    owner = KINDS[kind][1]
    return relpath.startswith(owner)


def logical_name(f: Path, docs: Path) -> str:
    """Nombre lógico estable de un documento, independiente de la carpeta del paquete.

    Estructura del paquete (docs/normative/vX.Y/): README y archivos de control en la raíz,
    01–12 en specs/, contracts/, database/ y tests/, y los ADR en docs/adr/. Las reglas de
    dueño (prefijos "01-", "adr/", ...) usan el nombre lógico: el archivo para 01–12 y
    "adr/<archivo>" para los ADR.
    """
    rel = f.relative_to(docs)
    if rel.parts[:2] == ("docs", "adr") or rel.parts[:1] == ("adr",):
        return "adr/" + f.name
    return f.name


def load_docs(docs: Path) -> dict[str, list[str]]:
    files = sorted(p for p in docs.rglob("*.md") if "tools" not in p.relative_to(docs).parts)
    out: dict[str, list[str]] = {}
    for f in files:
        key = logical_name(f, docs)
        if key in out:
            raise SystemExit(f"Nombre lógico duplicado en el paquete: {key}")
        out[key] = f.read_text(encoding="utf-8").splitlines()
    return out


def clean_cell(cell: str) -> str:
    return re.sub(r"[*`★]", "", cell).strip()


def strip_heading_text(text: str) -> str:
    text = re.sub(r"^[\d.]+\s+", "", text)  # numeración "3.1 "
    return re.sub(r"^[★\s]+", "", text)


def find_refs(line: str, relpath: str):
    """Devuelve lista de (id, es_extremo_de_rango_o_lista) referenciados en la línea."""
    out = []
    for m in ANY_ID_RE.finditer(line):
        id_ = m.group(1)
        if id_ in IGNORE:
            continue
        out.append(id_)
        nm = NUMERIC_KIND_RE.match(id_)
        if not nm:
            continue
        prefix, num = nm.group("prefix"), nm.group("num")
        tail = line[m.end():]
        rm = RANGE_TAIL_RE.match(tail)
        if rm and "reservados" in line:
            continue  # descripción de bloques de numeración reservados (03 §0)
        if rm:
            p = rm.group("p") or prefix
            if p == prefix or rm.group("p"):
                out.append(p + rm.group("n").zfill(len(num)))
            continue
        pos = 0
        while True:
            lm = LIST_TAIL_RE.match(tail[pos:])
            if not lm:
                break
            n = lm.group("n")
            if len(n) != len(num):
                break
            out.append(prefix + n)
            pos += lm.end()
    if relpath.startswith("09-") and line.lstrip().startswith("|"):
        for m in RF_ABBR_RE.finditer(line):
            out.append(f"RF-{m.group(1)}-{m.group(2)}")
            if m.group(3):
                out.append(f"RF-{m.group(1)}-{m.group(3)}")
    return out


def analyze(docs_dir: Path):
    docs = load_docs(docs_dir)
    definitions: dict[str, list[tuple[str, int, str]]] = defaultdict(list)  # id -> [(file, line, how)]
    sections: dict[str, set[str]] = defaultdict(set)  # id -> ids mencionados en su sección
    section_text: dict[str, list[str]] = defaultdict(list)
    table_dups = []
    for rel, lines in docs.items():
        # ADR por archivo
        if rel.startswith("adr/"):
            m = re.match(r"adr/(ADR-\d{3})-", rel)
            if m:
                definitions[m.group(1)].append((rel, 1, "file"))
                for ln in lines:
                    sections[m.group(1)].update(find_refs(ln, rel))
                section_text[m.group(1)] = lines
            continue
        # encabezados
        heads = []  # (line_idx, level, ids)
        for i, ln in enumerate(lines):
            hm = HEADING_RE.match(ln)
            if not hm:
                continue
            level, text = len(hm.group(1)), strip_heading_text(hm.group(2))
            ids = []
            first = ANY_ID_RE.match(text)
            if first:
                k = kind_of(first.group(1))
                if k and owner_matches(k, rel):
                    ids = [x for x in ID_RE[k].findall(text)]
            heads.append((i, level, ids))
        in_code = False
        code_flags = []
        for ln in lines:
            if ln.strip().startswith("```"):
                in_code = not in_code
            code_flags.append(in_code)
        for idx, (i, level, ids) in enumerate(heads):
            if not ids or code_flags[i]:
                continue
            end = len(lines)
            for j, lvl, _ in heads[idx + 1:]:
                if lvl <= level and not code_flags[j]:
                    end = j
                    break
            for id_ in ids:
                definitions[id_].append((rel, i + 1, "heading"))
                for ln in lines[i:end]:
                    sections[id_].update(find_refs(ln, rel))
                section_text[id_].extend(lines[i:end])
        # viñetas "- **ENT-X** · …" (06 §3.8, §3.9, §3.12)
        for i, ln in enumerate(lines):
            bm = re.match(r"^\s*[-*]\s+\*\*(" + ANY_ID_RE.pattern + r")\*\*", ln)
            if not bm or code_flags[i]:
                continue
            id_ = bm.group(1)
            k = kind_of(id_)
            if k and owner_matches(k, rel):
                definitions[id_].append((rel, i + 1, "bullet"))
                sections[id_].update(find_refs(ln, rel))
                section_text[id_].append(ln)
        # ADR reservados en el índice de 05 §24 ("ADR-021 *(reservado)*")
        if rel.startswith("05-"):
            for i, ln in enumerate(lines):
                rm = re.match(r"^\|\s*(ADR-\d{3})\s*\*\(reservado\)\*", ln)
                if rm:
                    definitions[rm.group(1)].append((rel, i + 1, "reserved"))
        # tablas
        table_no = 0
        prev_table = False
        seen_in_table: dict[str, int] = {}
        for i, ln in enumerate(lines):
            is_row = ln.lstrip().startswith("|") and not code_flags[i]
            if is_row and not prev_table:
                table_no += 1
                seen_in_table = {}
            prev_table = is_row
            if not is_row:
                continue
            cells = ln.strip().strip("|").split("|")
            if not cells:
                continue
            first = clean_cell(cells[0])
            k = kind_of(first)
            if not k or not owner_matches(k, rel):
                continue
            if first in seen_in_table:
                table_dups.append((first, rel, seen_in_table[first], i + 1))
            seen_in_table[first] = i + 1
            definitions[first].append((rel, i + 1, f"table{table_no}"))
            refs = find_refs(ln, rel)
            # 03 §15: la última celda de los CP lista RN como números sueltos
            if k == "CP" and len(cells) >= 2:
                for n in re.findall(r"(?<![\d.:])(\d{3})(?![\d:])", cells[-1]):
                    refs.append("RN-" + n)
            sections[first].update(refs)
            section_text[first].append(ln)
    defined = set(definitions)
    # duplicados por encabezado
    dups = []
    for id_, defs in definitions.items():
        hs = [d for d in defs if d[2] == "heading"]
        fs = [d for d in defs if d[2] == "file"]
        if len(hs) > 1:
            dups.append((id_, "encabezado", [f"{f}:{l}" for f, l, _ in hs]))
        if len(fs) > 1:
            dups.append((id_, "archivo", [f for f, _, _ in fs]))
    for id_, rel, l1, l2 in table_dups:
        dups.append((id_, "tabla", [f"{rel}:{l1}", f"{rel}:{l2}"]))
    # referencias rotas
    broken = defaultdict(list)  # file -> [(line, id)]
    for rel, lines in docs.items():
        for i, ln in enumerate(lines):
            for id_ in find_refs(ln, rel):
                if id_ not in defined:
                    broken[rel].append((i + 1, id_))
    for k in sections:
        sections[k].discard(k)
    return docs, definitions, sections, section_text, dups, broken


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--docs", type=Path, default=DEFAULT_DOCS)
    ap.add_argument("--json", type=Path)
    ap.add_argument("--quiet", action="store_true", help="solo resumen")
    args = ap.parse_args()
    docs, definitions, sections, _, dups, broken = analyze(args.docs)
    by_kind = defaultdict(int)
    for id_ in definitions:
        by_kind[kind_of(id_)] += 1
    total_broken = sum(len(v) for v in broken.values())
    distinct_broken = len({i for v in broken.values() for _, i in v})
    print(f"IDs definidos: {len(definitions)}  " + " ".join(f"{k}={by_kind[k]}" for k in KINDS))
    print(f"Duplicados en documento dueño: {len(dups)}")
    for id_, how, where in sorted(dups):
        print(f"  DUP {id_} ({how}): {', '.join(where)}")
    print(f"Referencias rotas: {total_broken} apariciones, {distinct_broken} IDs distintos")
    if not args.quiet:
        for rel in sorted(broken):
            agg = defaultdict(list)
            for ln, id_ in broken[rel]:
                agg[id_].append(ln)
            print(f"  [{rel}] " + "; ".join(f"{i} (l. {','.join(map(str, sorted(set(l))[:6]))})" for i, l in sorted(agg.items())))
    if args.json:
        args.json.write_text(json.dumps({
            "definitions": {k: v for k, v in definitions.items()},
            "sections": {k: sorted(v) for k, v in sections.items()},
            "broken": {k: v for k, v in broken.items()},
            "duplicates": dups,
        }, ensure_ascii=False, indent=1), encoding="utf-8")
    return 1 if (dups or total_broken) else 0


if __name__ == "__main__":
    sys.exit(main())

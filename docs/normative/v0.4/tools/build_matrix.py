#!/usr/bin/env python3
"""Genera las tablas de trazabilidad de specs/12-matriz-de-trazabilidad.md (rutas relativas a la raíz del paquete).

Uso:
    python3 tools/build_matrix.py --blk-table      # tabla BLK -> ENT/API para 10 §3.7
    python3 tools/build_matrix.py --matrix         # cuerpo de 12 (tablas y cobertura)
    python3 tools/build_matrix.py --coverage       # solo listas de cobertura (resumen)

Se apoya en tools/check_refs.py (definiciones y secciones por ID) y agrega:
  * expansión completa de rangos y listas para la trazabilidad
    ("RF-MAR-001…005, 012 (base), 017" -> 001..005, 012, 017; solo IDs existentes);
  * vínculos bidireccionales: A está ligado a B si la sección que define A menciona B
    o la sección que define B menciona A;
  * nombres de entidad del glosario en los bloques de 10 (`Punch`, `org.TeamMembership`)
    -> ENT-*, y rutas de 07 (`/api/v1/sync/punches`) -> API-*;
  * grupos API cuyos renglones en 07 trazan un RF que el bloque implementa, salvo los
    renglones que declaran su bloque dueño ("dueño: BLK-F1-028"): esos asignan su grupo
    solo a ese bloque, y sus RF siguen trazados (vínculos de 12) sin asignar el grupo a
    los demás bloques que los implementan, que consumen el dato o cumplen el RF de forma
    transversal (07 §3).
"""
from __future__ import annotations

import argparse
import re
import sys
from collections import defaultdict
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import check_refs as cr  # noqa: E402

DOCS = cr.DEFAULT_DOCS
# renglón de 07 que declara el bloque dueño de su ruta ("dueño: BLK-F1-028"; admite varios, separados por coma o "y")
OWNER_RE = re.compile(r"\bdueño:\s*(BLK-F\d-\d{3}(?:\s*(?:,|y)\s*BLK-F\d-\d{3})*)", re.IGNORECASE)
NUM_ID = re.compile(r"(?<![\w-])((?:NRM|PRV|SEC|RNF|RN|MET|REP|UX|TST)-|RF-[A-Z]{3}-|BLK-F\d-|CP-)(\d{2,3})(?![\w])")
TAIL = re.compile(r"^\s*(\([^)]*\)\s*)?(?P<op>\.\.|…|–|—|,|/|\by\b)\s*(?:(?P<p>(?:NRM|PRV|SEC|RNF|RN|MET|REP|UX|TST)-|RF-[A-Z]{3}-|BLK-F\d-|CP-))?(?P<n>\d{2,3})(?![\d\w:])")


def expand(text: str, defined: set[str]) -> set[str]:
    out: set[str] = set()
    for m in cr.ANY_ID_RE.finditer(text):
        if m.group(1) in defined:
            out.add(m.group(1))
    for m in NUM_ID.finditer(text):
        prefix, num = m.group(1), m.group(2)
        width = len(num)
        cur = int(num)
        pos = m.end()
        while True:
            t = TAIL.match(text[pos:])
            if not t:
                break
            p2 = t.group("p")
            if p2 and p2 != prefix:
                break
            n2 = t.group("n")
            if len(n2) != width:
                break
            v = int(n2)
            if t.group("op") in ("..", "…", "–", "—") and v >= cur and v - cur <= 60:
                for k in range(cur, v + 1):
                    out.add(f"{prefix}{str(k).zfill(width)}")
            else:
                out.add(f"{prefix}{n2}")
            cur = v
            pos += t.end()
    return {i for i in out if i in defined}


def load():
    docs, definitions, _sections, section_text, _d, _b = cr.analyze(DOCS)
    defined = set(definitions)
    refs: dict[str, set[str]] = {}
    for id_, lines in section_text.items():
        text = "\n".join(lines)
        r = expand(text, defined)
        if id_.startswith("CP-"):
            for ln in lines:
                cells = ln.strip().strip("|").split("|")
                for n in re.findall(r"(?<![\d.:])(\d{3})(?![\d:])", cells[-1]):
                    if f"RN-{n}" in defined:
                        r.add(f"RN-{n}")
        r.discard(id_)
        refs[id_] = r
    # nombres de entidad -> ENT
    ent_by_name: dict[str, str] = {}
    for id_ in defined:
        if id_.startswith("ENT-"):
            ent_by_name[id_[4:]] = id_
    for id_, lines in section_text.items():
        if not id_.startswith("ENT-") or not lines:
            continue
        head = lines[0]
        for full in re.findall(r"`([a-z]+)\.([A-Z][A-Za-z]+)`", head):
            ent_by_name.setdefault(full[1], id_)
    # rutas de 07 -> API
    route_to_api: dict[str, str] = {}
    api_rf: dict[str, set[str]] = defaultdict(set)
    api_owner: dict[str, set[str]] = defaultdict(set)  # BLK -> grupos de las rutas de las que se declara dueño
    secondary = set()  # segundo ID de encabezados compartidos ("API-Reports y API-Metrics")
    for id_, defs in definitions.items():
        if id_.startswith("API-"):
            for rel, line_no, how in defs:
                if how == "heading":
                    head = docs[rel][line_no - 1]
                    ids = cr.ID_RE["API"].findall(head)
                    if ids and ids[0] != id_:
                        secondary.add(id_)
    for id_, lines in section_text.items():
        if not id_.startswith("API-") or id_ in secondary:
            continue
        for ln in lines:
            if not ln.startswith("|"):
                continue
            for path in re.findall(r"`(/[a-z0-9{}/._-]+)", ln):
                route_to_api.setdefault(path.rstrip("/"), id_)
            owner = OWNER_RE.search(ln)
            if owner:
                # la ruta es de ese bloque: sus RF no asignan el grupo a otros bloques
                for b in re.findall(r"BLK-F\d-\d{3}", owner.group(1)):
                    if b in defined:
                        api_owner[b].add(id_)
                continue
            api_rf[id_] |= {x for x in expand(ln, defined) if x.startswith("RF-")}
    # puentes BLK -> ENT/API desde el texto de 10
    blk_ent: dict[str, set[str]] = defaultdict(set)
    blk_api: dict[str, set[str]] = defaultdict(set)
    for id_, lines in section_text.items():
        if not id_.startswith("BLK-"):
            continue
        # excluye la propia tabla de 10 §3.7 y lo que el bloque declara fuera de alcance
        lines = [ln for ln in lines if not ln.startswith("| BLK-") and not ln.startswith("- **No incluye:**")
                 and not ln.startswith("- **Depende de:**")]
        text = "\n".join(lines)
        for name in re.findall(r"`(?:[a-z]+\.)?([A-Z][A-Za-z]+)`", text):
            if name in ent_by_name:
                blk_ent[id_].add(ent_by_name[name])
        for path in re.findall(r"(?:GET|POST|PUT|PATCH|DELETE)?\s*`?(/api/v1(/[a-z0-9{}/._-]+))", text):
            p = path[1].rstrip("/")
            while p and p not in route_to_api:
                p = p.rsplit("/", 1)[0]
            if p:
                blk_api[id_].add(route_to_api[p])
        own = expand(text, defined)
        rf = {x for x in own if x.startswith("RF-")}
        for api, rfs in api_rf.items():
            if rf & rfs:
                blk_api[id_].add(api)
        blk_ent[id_] |= {x for x in own if x.startswith("ENT-")}
        blk_api[id_] |= {x for x in own if x.startswith("API-")}
        blk_api[id_] |= api_owner.get(id_, set())
    back: dict[str, set[str]] = defaultdict(set)
    for a, rs in refs.items():
        for b in rs:
            back[b].add(a)
    return docs, definitions, section_text, refs, back, blk_ent, blk_api


def linked(x, refs, back):
    return refs.get(x, set()) | back.get(x, set())


def priority_rows(docs, prefix_re: str, owner: str) -> dict[str, str]:
    """Prioridad desde la última celda de las filas del documento dueño."""
    out = {}
    for ln in docs[owner]:
        m = re.match(r"^\|\s*\**(" + prefix_re + r")\**\s*\|", ln)
        if m:
            cells = [c.strip() for c in ln.strip().strip("|").split("|")]
            out[m.group(1)] = cells[-1]
    return out


def rf_priority(docs) -> dict[str, str]:
    out = {}
    lines = docs["02-vision-y-requisitos.md"]
    for i, ln in enumerate(lines):
        m = re.match(r"^####\s+(RF-[A-Z]{3}-\d{3})\b", ln)
        if m and i + 1 < len(lines):
            pm = re.match(r"^`([^`]+)`", lines[i + 1].strip())
            out[m.group(1)] = pm.group(1) if pm else "?"
    return out


def is_mvp(p: str) -> bool:
    return p.strip().upper().startswith("MVP")


def fmt(ids, cap=8):
    ids = sorted(ids, key=sort_key)
    if not ids:
        return "—"
    shown = ids[:cap]
    s = ", ".join(shown)
    if len(ids) > cap:
        s += f" (+{len(ids) - cap})"
    return s


def sort_key(i: str):
    m = re.match(r"^(.*?)(\d+)$", i)
    return (m.group(1), int(m.group(2))) if m else (i, 0)


def compute(docs, definitions, section_text, refs, back, blk_ent, blk_api):
    defined = set(definitions)
    nrm_prio = priority_rows(docs, r"NRM-\d{3}", "01-marco-normativo.md")
    sp_prio = priority_rows(docs, r"(?:SEC|PRV)-\d{3}", "08-privacidad-y-seguridad.md")
    rfp = rf_priority(docs)

    def L(x, kind):
        return {y for y in linked(x, refs, back) if y.startswith(kind)}

    rows = []
    for n in sorted((i for i in defined if i.startswith("NRM-")), key=sort_key):
        rf = L(n, "RF-")
        rn = L(n, "RN-")
        base = {n} | rf | rn
        ent, api, blk, tst, cp = set(), set(), set(), set(), set()
        for b in base:
            ent |= L(b, "ENT-")
            api |= L(b, "API-")
            blk |= L(b, "BLK-")
            tst |= L(b, "TST-")
            cp |= L(b, "CP-")
        for c in cp:
            tst |= L(c, "TST-")
        rows.append((n, nrm_prio.get(n, "?"), rf, rn, ent, api, blk, tst))

    # cobertura
    rf_mvp = [r for r, p in rfp.items() if is_mvp(p)]
    rf_no_blk = [r for r in rf_mvp if not L(r, "BLK-")]
    rf_no_tst, rf_ca_only = [], []
    for r in rf_mvp:
        t = L(r, "TST-")
        for rn in L(r, "RN-"):
            t |= L(rn, "TST-")
            for c in L(rn, "CP-"):
                t |= L(c, "TST-")
        if t:
            continue
        ca = any(re.search(re.escape(r) + r"[^\n]*CA", "\n".join(section_text.get(b, []))) or
                 re.search(re.escape(r) + r"\b", "\n".join(ln for ln in section_text.get(b, []) if "Terminado cuando" in ln))
                 for b in L(r, "BLK-"))
        (rf_ca_only if ca else rf_no_tst).append(r)
    nrm_mvp = [n for n, p in nrm_prio.items() if is_mvp(p)]
    nrm_no_rf = [n for n in nrm_mvp if not L(n, "RF-")]
    # 05 §17
    mech: dict[str, str] = {}
    in17 = False
    for ln in docs["05-arquitectura.md"]:
        if ln.startswith("## 17."):
            in17 = True
            continue
        if in17 and ln.startswith("## "):
            break
        if in17 and ln.startswith("| ") and not ln.startswith("| ID") and not ln.startswith("|---"):
            cells = [c.strip() for c in ln.strip().strip("|").split("|")]
            for i in expand(cells[0], defined):
                mech[i] = (cells[1], cells[2] if len(cells) > 2 else "")
    sp_mvp = [i for i, p in sp_prio.items() if is_mvp(p)]
    sp_no_mech = [i for i in sp_mvp if i not in mech]
    sp_rows = []
    for i in sorted(sp_mvp, key=sort_key):
        sp_rows.append((i, mech.get(i), L(i, "BLK-"), L(i, "TST-")))
    return dict(rows=rows, rf_mvp=rf_mvp, rf_no_blk=rf_no_blk, rf_no_tst=rf_no_tst, rf_ca_only=rf_ca_only,
                nrm_mvp=nrm_mvp, nrm_no_rf=nrm_no_rf, sp_mvp=sp_mvp, sp_no_mech=sp_no_mech, sp_rows=sp_rows)


def short(text: str, n=110) -> str:
    t = re.sub(r"\s+", " ", text).replace("\\|", "/").replace("|", "/")
    if len(t) > n:
        t = t[: n - 1].rstrip() + "…"
    if t.count("`") % 2:
        t = t.replace("`", "")
    return t


def render_doc(c, definitions) -> str:
    import datetime as _dt
    import subprocess
    ts = _dt.datetime.now(_dt.timezone.utc).strftime("%Y-%m-%d %H:%M UTC")
    _, _, _, _, dups, broken = cr.analyze(DOCS)
    nbroken = sum(len(v) for v in broken.values())
    by_kind = defaultdict(int)
    for i in definitions:
        by_kind[cr.kind_of(i)] += 1
    sp_no_blk = [i for i, m, b, t in c["sp_rows"] if not b]
    out = []
    w = out.append
    w("# 12 — Matriz de trazabilidad")
    w("")
    w("> **Generada** con `python3 tools/build_matrix.py --write specs/12-matriz-de-trazabilidad.md` (desde la raíz del paquete) el **" + ts + "** y revisada a mano (§5).")
    w("> **Fuente:** las referencias reales escritas en 01–11 y `docs/adr/` (no se infiere nada que no esté escrito). Verificación de IDs: `python3 tools/check_refs.py` → "
      f"{len(definitions)} IDs definidos, {len(dups)} duplicados, {nbroken} referencias rotas.")
    w("> **Vinculante:** README D1–D63. Este documento no define IDs nuevos: si una celda está mal, se corrige el documento dueño y se regenera.")
    w("")
    w("## 1. Cómo leerla")
    w("")
    w("> **Cobertura documental, no implementada (auditoría A-11).** Esta matriz solo comprueba que los documentos se citan entre sí: que cada requisito tiene un bloque y una prueba **asignados**. No demuestra que el código exista, que las pruebas estén automatizadas ni que pasen, ni acredita cumplimiento legal. La cobertura implementada (pruebas verdes por gate, `check_rf_tests.py`, `check_sec_tests.py`, cobertura de código y puntaje de mutación) se reporta aparte desde CI (11 §5.2.1).")
    w("")
    w("- **Vínculo:** dos IDs están ligados si la sección que define a uno (encabezado, fila de tabla o viñeta en su documento dueño) menciona al otro, en cualquier dirección. Los rangos (`RF-MAR-001…005`) y listas (`RN-023, 024`) se expanden; solo cuentan IDs que existen.")
    w("- **Tabla §2 (por NRM):** `RF` y `RN` ligados directamente al NRM; `ENT / API`, `BLK` y `TST` ligados al NRM **o** a cualquiera de sus RF y RN (los `TST` también a través de los `CP` de 03 §15). Entre paréntesis, cuántos más hay (`(+3)`): la lista completa se obtiene con el script.")
    w("- **Tabla §3 (por SEC/PRV del MVP):** mecanismo y sección de 05 §17, bloques de 10 y pruebas de 11 que citan el requisito.")
    w("- **§4 Cobertura:** listas que deben estar vacías o justificadas; **§5** notas de la revisión manual. Se regenera al cambiar cualquier documento (sugerido: paso de CI de documentación).")
    w("- Prioridad (`Prior.`) tomada de 01; `MVP` incluye las filas \"MVP / Fase 2\".")
    w("")
    w("## 2. NRM → RF → RN → ENT/API → BLK → TST")
    w("")
    w("| NRM | Prior. | RF | RN | ENT / API | BLK | TST |")
    w("|---|---|---|---|---|---|---|")
    for n, p, rf, rn, ent, api, blk, tst in c["rows"]:
        pr = "MVP / Fase 2" if ("MVP" in p and "Fase 2" in p) else short(p, 14)
        ea = (fmt(ent, 5) + " · " + fmt(api, 3)) if (ent or api) else "—"
        w(f"| {n} | {pr} | {fmt(rf, 6)} | {fmt(rn, 6)} | {ea} | {fmt(blk, 6)} | {fmt(tst, 6)} |")
    w("")
    w("## 3. SEC/PRV del MVP → mecanismo en 05 → BLK → TST")
    w("")
    w("| ID | Mecanismo en 05 (§) | BLK | TST |")
    w("|---|---|---|---|")
    for i, m, blk, tst in c["sp_rows"]:
        mm = f"{short(m[0])} (§{m[1]})" if m else "**sin mecanismo**"
        w(f"| {i} | {mm} | {fmt(blk, 5)} | {fmt(tst, 5)} |")
    w("")
    w("## 4. Cobertura")
    w("")
    def lst(x):
        return ", ".join(sorted(x, key=sort_key)) if x else "**vacía**"
    w(f"| Lista | Resultado | Justificación |")
    w("|---|---|---|")
    w(f"| RF MVP sin bloque asignado ({len(c['rf_mvp'])} RF MVP) | {lst(c['rf_no_blk'])} | " + ("—" if not c['rf_no_blk'] else "Pendiente de 10") + " |")
    w(f"| RF MVP sin prueba | {lst(c['rf_no_tst'] + c['rf_ca_only'])} | " + ("Los RF sin caso específico se verifican con TST-090 (aceptación por CA, gate en CI); los de reportes con TST-091" if not (c['rf_no_tst'] or c['rf_ca_only']) else "Pendiente de 11") + " |")
    j_nrm = {"NRM-031": "Tiene regla (RN-089), bloque (BLK-F2-011) y prueba (TST-092), pero ningún RF de 02 la traza: **pendiente del revisor de 02** (sugerido: agregar NRM-031 a la traza de RF-HEX-001 o crear un CA de prolongación por siniestro)."}
    just = "; ".join(f"{k}: {v}" for k, v in j_nrm.items() if k in c["nrm_no_rf"]) or "—"
    w(f"| NRM MVP sin RF ({len(c['nrm_mvp'])} NRM MVP) | {lst(c['nrm_no_rf'])} | {just} |")
    w(f"| SEC/PRV MVP sin mecanismo en 05 ({len(c['sp_mvp'])} SEC/PRV MVP) | {lst(c['sp_no_mech'])} | — |")
    jsb = "SEC-058 es un control de personal (contratación, capacitación, baja de accesos) fuera del software: 05 §17 lo declara así; su evidencia es documental (TST-093)." if sp_no_blk == ["SEC-058"] else "Revisar"
    w(f"| SEC/PRV MVP sin bloque (adicional) | {lst(sp_no_blk)} | {jsb if sp_no_blk else '—'} |")
    w("")
    w(MANUAL_NOTES)
    return "\n".join(out) + "\n"


MANUAL_NOTES = """## 5. Revisión manual (13-nov-2026)

- **Generación por reglas:** la columna `ENT / API` incluye entidades y grupos ligados a cualquier RN o RF del NRM; por eso aparecen vínculos indirectos legítimos pero amplios (p. ej. `ENT-PayrollExportLayout` en NRM-001 por la regla de redondeo RN-029). Se dejaron así para no ocultar dependencias; la lista completa por bloque está en 10 §3.7.
- **NRM sin RN** (NRM-008, 009, 011, 012, 055, 056, 060): son requisitos de integridad, conservación o acceso sin cálculo de jornada; los cubren mecanismos de 05 (§5, §8, §9.2), entidades de 06 y pruebas de integridad/privacidad (TST-041…047, 071…074). No es un hueco.
- **NRM de Fase 2/Futuro** (NRM-013, 017, 052, 054, 059) pueden no tener RF, RN o TST: su bloque está en F4 o en el backlog de 10 §3.5.
- **Pruebas genéricas:** TST-090 (aceptación por CA de RF), TST-093 (D/C/E de SEC/PRV) y TST-091 (métricas contra datos dorados) cierran la cobertura de RF y SEC/PRV sin caso específico; son *gates* verificables en CI (`tools/check_rf_tests.py`, `tools/check_sec_tests.py`, a crear en BLK-F0-001), no comodines: un RF o SEC/PRV listado ahí sin prueba nombrada rompe el gate.
- **Trazas que dependen de otros documentos:** las celdas `RF` dependen de la columna "Traza" de 02 y las `RN` de 03 §14; si cambian, se regenera este archivo.
"""


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--blk-table", action="store_true")
    ap.add_argument("--matrix", action="store_true")
    ap.add_argument("--coverage", action="store_true")
    ap.add_argument("--write", type=Path, help="escribe el documento 12 completo en esta ruta")
    a = ap.parse_args()
    docs, definitions, section_text, refs, back, blk_ent, blk_api = load()
    if a.blk_table:
        print("| Bloque | Entidades (06) | Grupos de endpoints (07) |")
        print("|---|---|---|")
        for b in sorted((i for i in definitions if i.startswith("BLK-")), key=sort_key):
            print(f"| {b} | {fmt(blk_ent.get(b, set()), 40)} | {fmt(blk_api.get(b, set()), 20)} |")
        return
    c = compute(docs, definitions, section_text, refs, back, blk_ent, blk_api)
    if a.write:
        a.write.write_text(render_doc(c, definitions), encoding="utf-8")
        print(f"escrito {a.write}")
        return
    if a.coverage or not a.matrix:
        print(f"RF MVP: {len(c['rf_mvp'])}; sin bloque: {len(c['rf_no_blk'])} {sorted(c['rf_no_blk'], key=sort_key)}")
        print(f"RF MVP sin TST: {len(c['rf_no_tst'])} {sorted(c['rf_no_tst'], key=sort_key)}")
        print(f"RF MVP solo con CA en el bloque: {len(c['rf_ca_only'])} {sorted(c['rf_ca_only'], key=sort_key)}")
        print(f"NRM MVP: {len(c['nrm_mvp'])}; sin RF: {len(c['nrm_no_rf'])} {sorted(c['nrm_no_rf'], key=sort_key)}")
        print(f"SEC/PRV MVP: {len(c['sp_mvp'])}; sin mecanismo en 05 §17: {len(c['sp_no_mech'])} {sorted(c['sp_no_mech'], key=sort_key)}")
        if not a.matrix:
            return
    print("### NRM")
    print("| NRM | Prior. | RF | RN | ENT / API | BLK | TST |")
    print("|---|---|---|---|---|---|---|")
    for n, p, rf, rn, ent, api, blk, tst in c["rows"]:
        ea = fmt(ent, 5) + " · " + fmt(api, 3) if (ent or api) else "—"
        print(f"| {n} | {p} | {fmt(rf, 6)} | {fmt(rn, 6)} | {ea} | {fmt(blk, 6)} | {fmt(tst, 6)} |")
    print("\n### SEC/PRV")
    print("| ID | Mecanismo en 05 (§) | BLK | TST |")
    print("|---|---|---|---|")
    for i, m, blk, tst in c["sp_rows"]:
        mm = f"{short(m[0])} (§{m[1]})" if m else "**sin mecanismo**"
        print(f"| {i} | {mm} | {fmt(blk, 5)} | {fmt(tst, 5)} |")
    print("\n### COBERTURA")
    for k in ("rf_no_blk", "rf_no_tst", "rf_ca_only", "nrm_no_rf", "sp_no_mech"):
        print(k, sorted(c[k], key=sort_key))


if __name__ == "__main__":
    main()

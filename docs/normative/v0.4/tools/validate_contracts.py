#!/usr/bin/env python3
"""Validación completa del paquete normativo (docs/normative/vX.Y/).

Uso (desde la raíz del paquete):
    python3 tools/validate_contracts.py                    # verifica todo → VALIDATION_OK
    python3 tools/validate_contracts.py --update-manifest  # valida, escribe VALIDATION_RESULTS.txt,
                                                           # MANIFEST.json y CHECKSUMS_SHA256.txt

Comprobaciones:
  1. MANIFEST.json y CHECKSUMS_SHA256.txt coinciden con los archivos (sin faltantes ni sobrantes).
  2. IDs trazables: sin duplicados ni referencias rotas (check_refs.py).
  3. Cobertura documental: RF/NRM/SEC/PRV del MVP sin huecos (build_matrix.py --coverage).
  4. La matriz 12 está al día (se regenera y se compara sin la marca de tiempo).
  5. Versión editorial y etiquetas de documentación (check_doc_version.py).
  6. Tablas Markdown con el mismo número de columnas en todas sus filas.
  7. El fragmento OpenAPI de contracts/07-api.md §7 carga como YAML y, si está instalado
     openapi-spec-validator, valida como OpenAPI 3.1.

Requiere Python 3.10+ y PyYAML. Código de salida 1 ante cualquier FAIL.
"""
from __future__ import annotations

import argparse
import hashlib
import io
import json
import re
import subprocess
import sys
from contextlib import redirect_stdout
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
TOOLS = ROOT / "tools"
MANIFEST = ROOT / "MANIFEST.json"
CHECKSUMS = ROOT / "CHECKSUMS_SHA256.txt"
RESULTS = ROOT / "VALIDATION_RESULTS.txt"
SELF_GENERATED = {MANIFEST.name, CHECKSUMS.name}
VERSION = ROOT.name.lstrip("v")

sys.path.insert(0, str(TOOLS))


def bundle_files() -> list[Path]:
    out = []
    for p in sorted(ROOT.rglob("*")):
        rel = p.relative_to(ROOT)
        if not p.is_file() or "__pycache__" in rel.parts or rel.as_posix() in SELF_GENERATED:
            continue
        out.append(p)
    return out


def sha256(p: Path) -> str:
    return hashlib.sha256(p.read_bytes()).hexdigest()


def check_manifest() -> tuple[bool, str]:
    if not MANIFEST.exists() or not CHECKSUMS.exists():
        return False, "faltan MANIFEST.json o CHECKSUMS_SHA256.txt (corre con --update-manifest)"
    data = json.loads(MANIFEST.read_text(encoding="utf-8"))
    listed = {f["path"]: f for f in data.get("files", [])}
    actual = {p.relative_to(ROOT).as_posix(): p for p in bundle_files()}
    problems = []
    for path in sorted(set(listed) - set(actual)):
        problems.append(f"en el manifiesto pero no existe: {path}")
    for path in sorted(set(actual) - set(listed)):
        problems.append(f"existe pero no está en el manifiesto: {path}")
    for path in sorted(set(listed) & set(actual)):
        p = actual[path]
        if listed[path]["sha256"] != sha256(p) or listed[path]["bytes"] != p.stat().st_size:
            problems.append(f"hash o tamaño distinto: {path}")
    sums = {}
    for line in CHECKSUMS.read_text(encoding="utf-8").splitlines():
        if line.strip():
            h, path = line.split(None, 1)
            sums[path.strip()] = h
    if sums != {k: v["sha256"] for k, v in listed.items()}:
        problems.append("CHECKSUMS_SHA256.txt no coincide con MANIFEST.json")
    if problems:
        return False, "; ".join(problems[:10]) + (f" (+{len(problems) - 10})" if len(problems) > 10 else "")
    return True, f"{len(listed)} archivos con hash verificado"


def check_refs() -> tuple[bool, str]:
    import check_refs as cr
    _docs, definitions, _s, _t, dups, broken = cr.analyze(ROOT)
    nb = sum(len(v) for v in broken.values())
    ok = not dups and nb == 0
    return ok, f"{len(definitions)} IDs definidos, {len(dups)} duplicados, {nb} referencias rotas"


def run_tool(*args: str) -> tuple[int, str]:
    r = subprocess.run([sys.executable, "-I", str(TOOLS / args[0]), *args[1:]],
                       cwd=ROOT, capture_output=True, text=True)
    return r.returncode, (r.stdout + r.stderr)


def check_coverage() -> tuple[bool, str]:
    code, out = run_tool("build_matrix.py", "--coverage")
    counts = [int(x) for x in re.findall(r":\s*(\d+)\s*\[", out)]
    ok = code == 0 and counts and all(c == 0 for c in counts)
    summary = " · ".join(line.strip() for line in out.splitlines() if "[" in line)
    return bool(ok), re.sub(r"\s*\[\]", "", summary) or out.strip()[:300]


def check_matrix_fresh() -> tuple[bool, str]:
    target = ROOT / "specs" / "12-matriz-de-trazabilidad.md"
    tmp = ROOT / "tools" / ".matrix_check.md"
    try:
        code, out = run_tool("build_matrix.py", "--write", str(tmp))
        if code != 0:
            return False, out.strip()[:300]
        norm = lambda s: re.sub(r"el \*\*\d{4}-\d{2}-\d{2} \d{2}:\d{2} UTC\*\*", "el **<ts>**", s)
        same = norm(tmp.read_text(encoding="utf-8")) == norm(target.read_text(encoding="utf-8"))
        return same, "coincide (sin la marca de tiempo)" if same else "desactualizada: regenera con build_matrix.py --write specs/12-matriz-de-trazabilidad.md"
    finally:
        tmp.unlink(missing_ok=True)


def check_doc_version() -> tuple[bool, str]:
    code, out = run_tool("check_doc_version.py")
    last = [l for l in out.splitlines() if l.strip()]
    return code == 0, " · ".join(last[:1] + last[-1:])


def table_cells(line: str) -> int:
    line = re.sub(r"`[^`]*`", "X", line).replace("\\|", "X")
    return line.strip().strip("|").count("|") + 1


def check_tables() -> tuple[bool, str]:
    bad = []
    n_tables = 0
    for f in sorted(ROOT.rglob("*.md")):
        lines = f.read_text(encoding="utf-8").split("\n")
        i, in_code = 0, False
        while i < len(lines):
            if lines[i].startswith("```"):
                in_code = not in_code
            if (not in_code and lines[i].startswith("|") and i + 1 < len(lines)
                    and re.match(r"^\|[\s:|-]+\|\s*$", lines[i + 1])):
                n_tables += 1
                n = table_cells(lines[i])
                j = i + 2
                while j < len(lines) and lines[j].startswith("|"):
                    if table_cells(lines[j]) != n:
                        bad.append(f"{f.relative_to(ROOT)}:{j + 1}")
                    j += 1
                i = j
                continue
            i += 1
    return not bad, f"{n_tables} tablas, {len(bad)} filas con columnas distintas" + (f": {', '.join(bad[:5])}" if bad else "")


def check_openapi() -> tuple[bool, str]:
    try:
        import yaml
    except ImportError:
        return False, "falta PyYAML (pip install pyyaml)"
    text = (ROOT / "contracts" / "07-api.md").read_text(encoding="utf-8")
    m = re.search(r"## 7\. Fragmento OpenAPI.*?```yaml\n(.*?)```", text, re.S)
    if not m:
        return False, "no se encontró el fragmento OpenAPI en contracts/07-api.md §7"
    spec = yaml.safe_load(m.group(1))
    schemas = spec.get("components", {}).get("schemas", {})
    refs = set(re.findall(r"#/components/schemas/([A-Za-z0-9]+)", m.group(1)))
    missing = sorted(r for r in refs if r not in schemas)
    if missing:
        return False, f"$ref sin esquema: {', '.join(missing)}"
    detail = f"OpenAPI {spec.get('openapi')}: {len(spec.get('paths', {}))} rutas, {len(schemas)} esquemas, refs resueltas"
    try:
        from openapi_spec_validator import validate
        validate(spec)
        detail += ", openapi-spec-validator OK"
    except ImportError:
        detail += " (openapi-spec-validator no instalado: solo se verificó YAML y $ref)"
    except Exception as exc:  # noqa: BLE001
        return False, f"openapi-spec-validator: {str(exc).splitlines()[0][:200]}"
    return True, detail


def write_manifest() -> int:
    files = bundle_files()
    entries = [{"path": p.relative_to(ROOT).as_posix(), "bytes": p.stat().st_size, "sha256": sha256(p)} for p in files]
    MANIFEST.write_text(json.dumps({
        "project": "Checador Digital — paquete normativo",
        "version": VERSION,
        "bundle_revision": f"v{VERSION}",
        "date": date.today().isoformat(),
        "status": "F0_READY_NOT_FROZEN",
        "file_count": len(entries),
        "files": entries,
    }, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    CHECKSUMS.write_text("".join(f"{e['sha256']}  {e['path']}\n" for e in entries), encoding="utf-8")
    return len(entries)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--update-manifest", action="store_true")
    args = ap.parse_args()
    checks = [
        ("IDs trazables", check_refs),
        ("Cobertura documental", check_coverage),
        ("Matriz 12 al día", check_matrix_fresh),
        ("Versión editorial", check_doc_version),
        ("Tablas Markdown", check_tables),
        ("Fragmento OpenAPI", check_openapi),
    ]
    if not args.update_manifest:
        checks.insert(0, ("Manifiesto y checksums", check_manifest))
    buf = io.StringIO()
    failed = False
    with redirect_stdout(buf):
        print("$ python3 tools/validate_contracts.py" + (" --update-manifest" if args.update_manifest else ""))
        for name, fn in checks:
            try:
                ok, detail = fn()
            except Exception as exc:  # noqa: BLE001
                ok, detail = False, f"error: {exc}"
            failed |= not ok
            print(f"{'PASS' if ok else 'FAIL'}: {name}: {detail}")
        print("VALIDATION_FAILED" if failed else "VALIDATION_OK")
    report = buf.getvalue()
    print(report, end="")
    if args.update_manifest:
        if failed:
            print("No se actualizó el manifiesto porque hay FAIL.")
            return 1
        RESULTS.write_text(report, encoding="utf-8")
        n = write_manifest()
        print(f"Escritos VALIDATION_RESULTS.txt, MANIFEST.json y CHECKSUMS_SHA256.txt ({n} archivos).")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

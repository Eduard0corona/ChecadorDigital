#!/usr/bin/env python3
"""Detecta referencias a versiones de documentación obsoletas (auditoría V3-07).

Reglas:
  1. La versión editorial vigente es la del encabezado de docs/README.md ("**Estado:** **vX.Y**").
  2. Los encabezados "**Estado editorial:** vX.Y" de 01–11 deben coincidir con esa versión.
  3. Ningún documento usa etiquetas de documentación escritas a mano ("docs-vX.Y") fuera de
     contexto histórico: los prompts y fixtures usan la variable {{DOCS_TAG}}.
     Se ignoran README.md y registro-de-aprobaciones.md (historial) y las líneas tachadas (~~),
     marcadas como RESUELTO o como historial.
  4. No quedan encabezados "borrador v0.N".

Uso: python3 docs/normative/v0.4/tools/check_doc_version.py [--docs RAÍZ]   (código de salida 1 si hay hallazgos)
"""
import argparse, re, sys
from pathlib import Path

def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--docs", default=Path(__file__).resolve().parent.parent, type=Path,
                    help="raíz del paquete normativo (por defecto, la carpeta que contiene tools/)")
    a = ap.parse_args()
    readme = (a.docs / "README.md").read_text(encoding="utf-8")
    m = re.search(r"\*\*Estado:\*\*\s*\*\*v(\d+\.\d+)\*\*", readme)
    if not m:
        print("No se encontró la versión editorial en el encabezado de README.md"); return 1
    current = m.group(1)
    problems = []
    for f in sorted(a.docs.rglob("*.md")):
        if "tools" in f.relative_to(a.docs).parts or f.name in ("README.md", "registro-de-aprobaciones.md", "CHANGELOG.md", "decision-log.md", "CANONICAL_SOURCE_OF_TRUTH.md"):
            continue
        for i, line in enumerate(f.read_text(encoding="utf-8").splitlines(), 1):
            hist = "~~" in line or "RESUELTO" in line or "historial" in line.lower()
            for tag in re.findall(r"docs-v\d+\.\d+", line):
                if not hist:
                    problems.append(f"{f.relative_to(a.docs)}:{i}: etiqueta escrita a mano '{tag}' (usar {{{{DOCS_TAG}}}})")
            em = re.search(r"\*\*Estado editorial:\*\*\s*v(\d+\.\d+)", line)
            if em and em.group(1) != current:
                problems.append(f"{f.relative_to(a.docs)}:{i}: estado editorial v{em.group(1)} ≠ README v{current}")
            if i <= 10 and re.search(r"borrador v0\.\d", line):
                problems.append(f"{f.relative_to(a.docs)}:{i}: encabezado 'borrador v0.N' obsoleto")
    print(f"Versión editorial vigente: v{current}")
    for p in problems:
        print(p)
    print(f"Hallazgos: {len(problems)}")
    return 1 if problems else 0

if __name__ == "__main__":
    sys.exit(main())

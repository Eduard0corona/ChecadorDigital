#!/usr/bin/env python3
"""Falla si el repositorio referencia paquetes prohibidos (05 §3.4, regla 4; AGENTS.md regla 4; AI-01 §3).

Prohibidos sin ADR: MediatR, MassTransit, AutoMapper, FluentAssertions (licencias comerciales desde 2025) y Polly
referenciado directamente (solo se admite transitivo vía Microsoft.Extensions.Http.Resilience).

Dos modos:
  python3 tools/check_banned_packages.py            # fuentes: *.csproj/*.props/*.targets/packages.config
  python3 tools/check_banned_packages.py --assets   # tras `dotnet restore`: obj/project.assets.json (con transitivos)

En modo --assets los paquetes Polly.* transitivos se aceptan; los demás prohibidos no (un paquete prohibido que
llega por una dependencia también viola la regla). Código de salida 1 ante cualquier hallazgo.
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
# Prefijo o nombre exacto, sin distinguir mayúsculas.
BANNED = ("MediatR", "MassTransit", "AutoMapper", "FluentAssertions")
# Solo prohibido cuando se referencia directamente.
BANNED_DIRECT = ("Polly",)
SKIP_DIRS = {".git", "node_modules", "bin", "obj", "docs"}

SOURCE_GLOBS = ("*.csproj", "*.fsproj", "*.vbproj", "*.props", "*.targets", "packages.config")
REFERENCE = re.compile(r'<(?:PackageReference|PackageVersion|GlobalPackageReference|package)\b[^>]*?\b(?:Include|Update|id)\s*=\s*"([^"]+)"',
                       re.IGNORECASE)


def is_banned(name: str, direct: bool) -> bool:
    lowered = name.lower()
    for banned in BANNED + (BANNED_DIRECT if direct else ()):
        b = banned.lower()
        if lowered == b or lowered.startswith(b + "."):
            return True
    return False


def source_files(root: pathlib.Path):
    for pattern in SOURCE_GLOBS:
        for path in root.rglob(pattern):
            if not SKIP_DIRS.intersection(path.relative_to(root).parts):
                yield path


def source_problems(root: pathlib.Path):
    for path in sorted(source_files(root)):
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        for number, line in enumerate(text.splitlines(), 1):
            for name in REFERENCE.findall(line):
                if is_banned(name, direct=True):
                    yield f"{path.relative_to(root)}:{number}: el paquete {name} está prohibido sin ADR (05 §3.4 regla 4)"


def asset_problems(root: pathlib.Path):
    for path in sorted(root.rglob("project.assets.json")):
        if path.parent.name != "obj" or "node_modules" in path.parts:
            continue
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        for library in data.get("libraries", {}):
            name = library.split("/", 1)[0]
            if is_banned(name, direct=False):
                yield f"{path.relative_to(root)}: {name} llega como dependencia (directa o transitiva) y está prohibido sin ADR (05 §3.4 regla 4)"


def main(argv: list[str]) -> int:
    assets = "--assets" in argv
    paths = [a for a in argv if not a.startswith("--")]
    root = pathlib.Path(paths[0]).resolve() if paths else ROOT
    found = list(asset_problems(root) if assets else source_problems(root))
    for problem in found:
        print(problem)
    if found:
        print("::error::Paquetes prohibidos sin ADR: MediatR, MassTransit, AutoMapper, FluentAssertions y Polly directo (05 §3.4 regla 4).")
    else:
        print("Sin paquetes prohibidos.")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

#!/usr/bin/env python3
"""Falla si el repositorio referencia paquetes prohibidos (05 §3.4, regla 4; AGENTS.md regla 4; AI-01 §3).

Prohibidos sin ADR: MediatR, MassTransit, AutoMapper, FluentAssertions (licencias comerciales desde 2025) y Polly
referenciado directamente (solo se admite transitivo vía Microsoft.Extensions.Http.Resilience).

Dos modos:
  python3 tools/check_banned_packages.py            # fuentes: *.csproj/*.props/*.targets/packages.config
  python3 tools/check_banned_packages.py --assets   # tras `dotnet restore`: obj/project.assets.json (con transitivos)

En modo --assets Polly solo se acepta como transitivo vía Microsoft.Extensions.Http.Resilience (que trae Microsoft.Extensions.Resilience); un Polly directo
o que llega por otro paquete falla, igual que cualquier otro prohibido que llegue por una dependencia. Sin ningún
project.assets.json el modo falla (no puede dar un verde sin haber revisado nada). Código de salida 1 ante cualquier hallazgo.
"""
from __future__ import annotations

import json
import pathlib
import re
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parents[1]
# Prefijo o nombre exacto, sin distinguir mayúsculas.
BANNED = ("MediatR", "MassTransit", "AutoMapper", "FluentAssertions")
# Solo prohibido cuando se referencia directamente.
BANNED_DIRECT = ("Polly",)
SKIP_DIRS = {".git", "node_modules", "bin", "obj", "docs"}

SOURCE_GLOBS = ("*.csproj", "*.fsproj", "*.vbproj", "*.props", "*.targets", "packages.config")
REFERENCE_TAGS = {"packagereference", "packageversion", "globalpackagereference", "package"}
REFERENCE_ATTRS = ("include", "update", "id")
# Respaldo cuando el archivo no es XML válido: la etiqueta completa, aunque cruce líneas, con comillas simples o dobles.
FALLBACK = re.compile(r"<(?:PackageReference|PackageVersion|GlobalPackageReference|package)\b[^>]*?\b(?:Include|Update|id)\s*=\s*[\"']([^\"']+)[\"']",
                      re.IGNORECASE | re.DOTALL)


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


def referenced_names(text: str):
    """Nombres de paquete referenciados: (nombre, línea). XML real primero; si no parsea, regex sobre el texto completo."""
    try:
        root = ET.fromstring(text.encode("utf-8"), parser=ET.XMLParser())
    except ET.ParseError:
        for match in FALLBACK.finditer(text):
            line = text.count("\n", 0, match.start()) + 1
            for part in match.group(1).split(";"):
                yield part, line
        return
    for element in root.iter():
        # Sin espacio de nombres: packages.config y los proyectos antiguos de MSBuild los traen.
        tag = element.tag.rsplit("}", 1)[-1].lower()
        if tag not in REFERENCE_TAGS:
            continue
        for attr, value in element.attrib.items():
            if attr.rsplit("}", 1)[-1].lower() in REFERENCE_ATTRS:
                # MSBuild separa Include/Update por ";" y crea un ítem por cada parte.
                for part in value.split(";"):
                    yield part, 0


def source_problems(root: pathlib.Path):
    for path in sorted(source_files(root)):
        text = path.read_text(encoding="utf-8-sig", errors="replace")
        for name, number in referenced_names(text):
            if is_banned(name.strip(), direct=True):
                where = f"{path.relative_to(root)}:{number}" if number else str(path.relative_to(root))
                yield f"{where}: el paquete {name} está prohibido sin ADR (05 §3.4 regla 4)"


# Única vía por la que Polly puede llegar como dependencia transitiva (05 §3.4 regla 4). La cadena real es
# Http.Resilience -> Microsoft.Extensions.Resilience -> Polly.Extensions -> Polly.Core: Microsoft.Extensions.Resilience
# es un padre válido solo mientras él mismo llegue por Http.Resilience y no se referencie directamente.
HTTP_RESILIENCE = "microsoft.extensions.http.resilience"
RESILIENCE = "microsoft.extensions.resilience"


def asset_files(root: pathlib.Path):
    # Sin filtrar por el nombre del directorio padre: con UseArtifactsOutput o BaseIntermediateOutputPath el archivo
    # queda en artifacts/obj/<Proyecto>/project.assets.json.
    for path in sorted(root.rglob("project.assets.json")):
        if "node_modules" not in path.parts and ".git" not in path.parts:
            yield path


def is_polly(name: str) -> bool:
    lowered = name.lower()
    return lowered == "polly" or lowered.startswith("polly.")


def valid_polly_parent(parent: str, parents: dict[str, set[str]], direct: set[str]) -> bool:
    lowered = parent.lower()
    if is_polly(parent) or lowered == HTTP_RESILIENCE:
        return True  # los Polly.* se revisan por su cuenta; Http.Resilience es la vía permitida
    if lowered == RESILIENCE:
        return lowered not in direct and all(g.lower() == HTTP_RESILIENCE for g in parents.get(lowered, ()))
    return False


def polly_problems(data: dict, where: str):
    """Polly solo es válido como transitivo vía Microsoft.Extensions.(Http.)Resilience: ni directo ni por otro paquete."""
    direct = [d.split(" ", 1)[0] for group in data.get("projectFileDependencyGroups", {}).values() for d in group]
    for name in sorted({d for d in direct if is_polly(d)}):
        yield f"{where}: Polly referenciado directamente ({name}); solo se admite transitivo vía Microsoft.Extensions.Http.Resilience (05 §3.4 regla 4)"
    direct_lower = {d.lower() for d in direct}
    parents: dict[str, set[str]] = {}
    for packages in data.get("targets", {}).values():
        for library, info in packages.items():
            parent = library.split("/", 1)[0]
            for dependency in (info or {}).get("dependencies", {}):
                parents.setdefault(dependency.lower(), set()).add(parent)
    for library in data.get("libraries", {}):
        name = library.split("/", 1)[0]
        if not is_polly(name):
            continue
        outsiders = sorted(p for p in parents.get(name.lower(), ()) if not valid_polly_parent(p, parents, direct_lower))
        if outsiders:
            yield f"{where}: {name} llega por {', '.join(outsiders)} y no por Microsoft.Extensions.Http.Resilience (05 §3.4 regla 4)"


def asset_problems(root: pathlib.Path):
    for path in asset_files(root):
        where = str(path.relative_to(root))
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        for library in data.get("libraries", {}):
            name = library.split("/", 1)[0]
            if is_banned(name, direct=False):
                yield f"{where}: {name} llega como dependencia (directa o transitiva) y está prohibido sin ADR (05 §3.4 regla 4)"
        yield from polly_problems(data, where)


def main(argv: list[str]) -> int:
    assets = "--assets" in argv
    paths = [a for a in argv if not a.startswith("--")]
    root = pathlib.Path(paths[0]).resolve() if paths else ROOT
    found = list(asset_problems(root) if assets else source_problems(root))
    # --assets corre después de un restore exitoso: si no hay ningún project.assets.json, el gate no vio nada y no puede
    # dar un verde (fallaría abierto).
    if assets and not any(True for _ in asset_files(root)):
        found.append("no se encontró ningún project.assets.json: ¿corrió `dotnet restore` antes?")
    for problem in found:
        print(problem)
    if found:
        print("::error::Paquetes prohibidos sin ADR: MediatR, MassTransit, AutoMapper, FluentAssertions y Polly directo (05 §3.4 regla 4).")
    else:
        print("Sin paquetes prohibidos.")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

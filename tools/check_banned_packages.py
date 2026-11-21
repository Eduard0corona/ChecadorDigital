#!/usr/bin/env python3
"""Gate de paquetes prohibidos (05 §3.4 regla 4; AGENTS.md regla 4).

Busca en el repositorio referencias a paquetes prohibidos:
  - MediatR (y MediatR.*), MassTransit (y MassTransit.*), AutoMapper (y AutoMapper.*),
    FluentAssertions (y FluentAssertions.*): prohibidos en cualquier forma (referencia directa o transitiva);
    cambiaron a licencias comerciales en 2025.
  - Polly (y Polly.*, y Microsoft.Extensions.Http.Polly): prohibidos como referencia directa; como transitivo SOLO
    se admite si llega por Microsoft.Extensions.Http.Resilience (directo, o a través de Microsoft.Extensions.Resilience
    sin referencia directa). Polly que llega por cualquier otro paquete es un hallazgo (05 §3.4 regla 4).

Fuentes revisadas (la comparación no distingue mayúsculas de minúsculas):
  - *.csproj, *.fsproj, *.vbproj, *.props, *.targets, *.proj: PackageReference, PackageVersion,
    GlobalPackageReference, PackageDownload, DotNetCliToolReference y Reference (incluye Directory.Packages.props).
  - packages.config y packages.lock.json (en el lock, Polly solo si es "Direct").
  - .config/dotnet-tools.json.
  - Todo project.assets.json del repositorio (obj/ o artifacts/obj/, UseArtifactsOutput): paquetes resueltos, incluidos
    los transitivos. Con --require-assets (tras `dotnet restore`) cada proyecto debe tener el suyo; si no, falla
    cerrado (un verde sin haber revisado lo resuelto no es una garantía).
  - Directivas "#:package" de aplicaciones .NET de un solo archivo (*.cs).
El recorrido ignora node_modules, bin, obj y .git, pero no es una barrera: además se revisa todo proyecto listado en un
.slnx/.sln o alcanzable por <ProjectReference>, aunque viva en una carpeta ignorada, y los Directory.Build.props/targets y
Directory.Packages.props de sus carpetas ancestro. Una referencia con propiedad MSBuild sin resolver (Include="$(X)") no se
puede verificar y se reporta como hallazgo (falla cerrado).

Uso:    python3 tools/check_banned_packages.py [--root DIR] [--require-assets]
Salida: 0 = sin hallazgos; 1 = hay paquetes prohibidos (cada uno como archivo:línea, paquete y regla).
"""
from __future__ import annotations

import argparse
import json
import re
import sys
from dataclasses import dataclass
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import (  # noqa: E402
    COMMON_SKIP_DIRS, EXIT_FINDINGS, EXIT_OK, ToolError, directory_files_for, discover_dotnet_projects, line_of, read_text,
    rel, resolve_root, setup_stdio, walk_files,
)

RULE_REF = "05 §3.4 regla 4"
MSBUILD_SUFFIXES = (".csproj", ".fsproj", ".vbproj", ".props", ".targets", ".proj")
PROJECT_SUFFIXES = (".csproj", ".fsproj", ".vbproj")


@dataclass(frozen=True)
class Rule:
    label: str
    reason: str
    direct_only: bool
    exact: tuple[str, ...]
    prefixes: tuple[str, ...]

    def matches(self, name: str) -> bool:
        lowered = name.strip().lower()
        return lowered in self.exact or any(lowered.startswith(p) for p in self.prefixes)


BANNED_RULES: tuple[Rule, ...] = (
    Rule("MediatR", "cambió a licencia comercial en 2025; usar el despachador propio de Jornada.Application (05 §3.5)",
         False, ("mediatr",), ("mediatr.",)),
    Rule("MassTransit", "cambió a licencia comercial en 2025; sin broker en el MVP (outbox SQL, ADR-011)",
         False, ("masstransit",), ("masstransit.",)),
    Rule("AutoMapper", "cambió a licencia comercial en 2025; usar proyecciones explícitas",
         False, ("automapper",), ("automapper.",)),
    Rule("FluentAssertions", "cambió a licencia comercial en 2025; usar Shouldly",
         False, ("fluentassertions",), ("fluentassertions.",)),
    Rule("Polly", "solo se permite como dependencia transitiva de Microsoft.Extensions.Http.Resilience; "
                  "no referenciar Polly de forma directa",
         True, ("polly", "microsoft.extensions.http.polly"), ("polly.",)),
)

ITEM_TAGS = ("PackageReference", "PackageVersion", "GlobalPackageReference", "PackageDownload",
             "DotNetCliToolReference", "Reference")
ITEM_CANONICAL = {tag.lower(): tag for tag in ITEM_TAGS}
# Los nombres de ítem y de atributo de MSBuild no distinguen mayúsculas de minúsculas (<packagereference include="...">).
_ITEM_RE = re.compile(
    r"<(?P<tag>" + "|".join(ITEM_TAGS) + r")\b(?P<attrs>(?:\"[^\"]*\"|'[^']*'|[^>\"'])*)>", re.IGNORECASE
)
_ATTR_RE = re.compile(r"\b(?P<attr>Include|Update)\s*=\s*(?P<q>[\"'])(?P<val>.*?)(?P=q)", re.DOTALL | re.IGNORECASE)
_XML_COMMENT_RE = re.compile(r"<!--.*?-->", re.DOTALL)
_PACKAGES_CONFIG_RE = re.compile(r"<package\b[^>]*?\bid\s*=\s*[\"'](?P<id>[^\"']+)[\"']", re.DOTALL)
_FILE_APP_RE = re.compile(r"^\s*#:package\s+(?P<name>[^\s@]+)", re.MULTILINE)


@dataclass(frozen=True)
class Finding:
    path: str
    line: int
    package: str
    rule: Rule
    how: str

    def render(self) -> str:
        where = f"{self.path}:{self.line}" if self.line else self.path
        return (f"{where}: paquete prohibido '{self.package}' ({self.how}). "
                f"Regla {RULE_REF} [{self.rule.label}]: {self.rule.reason}.")


@dataclass(frozen=True)
class Notice:
    path: str
    line: int
    text: str

    def render(self) -> str:
        where = f"{self.path}:{self.line}" if self.line else self.path
        return f"AVISO {where}: {self.text}"


class Scanner:
    def __init__(self, root: Path, *, require_assets: bool = False) -> None:
        self.root = root
        self.require_assets = require_assets
        self.findings: set[Finding] = set()
        self.warnings: set[Notice] = set()
        self.unverifiable: set[Notice] = set()
        self.files_scanned = 0

    # -- utilidades ---------------------------------------------------------------------------
    def _check(self, path: Path, line: int, package: str, *, direct: bool, how: str) -> None:
        for rule in BANNED_RULES:
            if not rule.matches(package):
                continue
            if rule.direct_only and not direct:
                continue
            self.findings.add(Finding(rel(path, self.root), line, package.strip(), rule, how))

    # -- MSBuild (csproj, props, targets) ---------------------------------------------------
    def scan_msbuild(self, path: Path) -> None:
        text = read_text(path)
        # Un comentario XML no es una referencia: se blanquea conservando los saltos de línea.
        clean = _XML_COMMENT_RE.sub(lambda m: re.sub(r"[^\n]", " ", m.group(0)), text)
        for item in _ITEM_RE.finditer(clean):
            tag = ITEM_CANONICAL[item.group("tag").lower()]
            for attr in _ATTR_RE.finditer(item.group("attrs")):
                line = line_of(clean, item.start("attrs") + attr.start("val"))
                for raw in attr.group("val").split(";"):
                    name = raw.strip()
                    if tag == "Reference":
                        name = name.split(",")[0].strip()
                    if not name:
                        continue
                    if "$(" in name:
                        # Una propiedad sin resolver puede esconder cualquier paquete. En <Reference> (ensamblados) es
                        # habitual y se ignora; en las referencias de paquetes se falla cerrado.
                        if tag != "Reference":
                            self.unverifiable.add(Notice(
                                rel(path, self.root), line,
                                f"<{tag}> con la propiedad MSBuild sin resolver '{name}': no se puede verificar que no sea "
                                "un paquete prohibido. Escribe el nombre del paquete de forma literal."))
                        continue
                    if tag == "PackageVersion" or attr.group("attr").lower() == "update":
                        # Fijar o ajustar una versión no es referenciar: para Polly solo avisa (puede ser una
                        # fijación de una dependencia transitiva).
                        self._check_version_pin(path, line, name, tag)
                        continue
                    self._check(path, line, name, direct=True, how=f"referencia directa en <{tag}>")

    def _check_version_pin(self, path: Path, line: int, name: str, tag: str) -> None:
        for rule in BANNED_RULES:
            if not rule.matches(name):
                continue
            if rule.direct_only:
                self.warnings.add(Notice(
                    rel(path, self.root), line,
                    f"<{tag}> de '{name}': fija la versión pero no es una referencia directa; "
                    "verifica que ningún proyecto la referencie con PackageReference."))
            else:
                self._check(path, line, name, direct=True, how=f"versión central o ajuste en <{tag}>")

    def scan_packages_config(self, path: Path) -> None:
        text = read_text(path)
        clean = _XML_COMMENT_RE.sub(lambda m: re.sub(r"[^\n]", " ", m.group(0)), text)
        for m in _PACKAGES_CONFIG_RE.finditer(clean):
            self._check(path, line_of(clean, m.start("id")), m.group("id"), direct=True, how="referencia en packages.config")

    # -- packages.lock.json ---------------------------------------------------------------
    def scan_lock(self, path: Path) -> None:
        text = read_text(path)
        try:
            data = json.loads(text)
        except json.JSONDecodeError as exc:
            raise ToolError(f"{rel(path, self.root)}: JSON inválido ({exc}); no se puede verificar.") from exc
        deps = data.get("dependencies", {}) if isinstance(data, dict) else {}
        for _tfm, packages in deps.items():
            if not isinstance(packages, dict):
                continue
            for name, info in packages.items():
                kind = info.get("type", "") if isinstance(info, dict) else ""
                if kind == "Project":
                    continue
                idx = text.find(f'"{name}"')
                line = line_of(text, idx) if idx >= 0 else 0
                self._check(path, line, name, direct=(kind == "Direct"), how=f"packages.lock.json, tipo {kind or 'desconocido'}")

    # -- dotnet-tools.json ------------------------------------------------------------------
    def scan_tools_manifest(self, path: Path) -> None:
        text = read_text(path)
        try:
            data = json.loads(text)
        except json.JSONDecodeError as exc:
            raise ToolError(f"{rel(path, self.root)}: JSON inválido ({exc}); no se puede verificar.") from exc
        tools = data.get("tools", {}) if isinstance(data, dict) else {}
        for name in tools:
            idx = text.find(f'"{name}"')
            self._check(path, line_of(text, idx) if idx >= 0 else 0, name, direct=True, how="herramienta dotnet local")

    # -- obj/project.assets.json -------------------------------------------------------------
    def scan_assets(self, path: Path) -> None:
        text = read_text(path)
        try:
            data = json.loads(text)
        except json.JSONDecodeError as exc:
            raise ToolError(f"{rel(path, self.root)}: JSON inválido ({exc}); no se puede verificar.") from exc
        libraries = data.get("libraries", {}) if isinstance(data, dict) else {}
        parents = _reverse_dependencies(data)
        parent_names = _parent_names(data)
        direct_names: set[str] = set()
        for group in (data.get("projectFileDependencyGroups") or {}).values():
            for entry in group:
                token = str(entry).split()[0] if str(entry).strip() else ""
                if token:
                    direct_names.add(token.lower())
        for key, info in libraries.items():
            if not isinstance(info, dict) or info.get("type") != "package":
                continue
            name, _, version = key.partition("/")
            is_direct = name.lower() in direct_names
            idx = text.find(f'"{key}"')
            line = line_of(text, idx) if idx >= 0 else 0
            if is_direct:
                how = f"{name} {version}, dependencia directa del proyecto"
            else:
                who = ", ".join(sorted(parents.get(name.lower(), ())))[:200]
                how = f"{name} {version}, transitivo" + (f" requerido por: {who}" if who else "")
            self._check(path, line, name, direct=is_direct, how=how)
            if not is_direct:
                outsiders = _polly_outsiders(name, parent_names, direct_names)
                for rule in BANNED_RULES:
                    if rule.direct_only and rule.matches(name) and outsiders:
                        self.findings.add(Finding(
                            rel(path, self.root), line, name, rule,
                            f"{name} {version}, transitivo que llega por {', '.join(outsiders)} y no por "
                            "Microsoft.Extensions.Http.Resilience"))

    # -- directivas #:package de aplicaciones de un archivo -----------------------------------
    def scan_file_based_app(self, path: Path) -> None:
        with path.open("r", encoding="utf-8-sig", errors="replace") as handle:
            head = handle.read(8192)
        for m in _FILE_APP_RE.finditer(head):
            self._check(path, line_of(head, m.start("name")), m.group("name"), direct=True, how="directiva #:package")

    # -- orquestación -----------------------------------------------------------------------
    def run(self) -> None:
        skip = COMMON_SKIP_DIRS
        project_files: list[Path] = []
        seen: set[str] = set()
        discovered = discover_dotnet_projects(self.root)
        extra_msbuild = list(discovered) + directory_files_for(discovered, self.root)

        def handle(path: Path) -> None:
            key = str(path.resolve())
            if key in seen:
                return
            seen.add(key)
            name = path.name
            suffix = path.suffix.lower()
            if suffix in MSBUILD_SUFFIXES:
                self.files_scanned += 1
                self.scan_msbuild(path)
                if suffix in PROJECT_SUFFIXES:
                    project_files.append(path)
            elif name == "packages.config":
                self.files_scanned += 1
                self.scan_packages_config(path)
            elif name == "packages.lock.json":
                self.files_scanned += 1
                self.scan_lock(path)
            elif name == "dotnet-tools.json" and path.parent.name == ".config":
                self.files_scanned += 1
                self.scan_tools_manifest(path)
            elif suffix == ".cs":
                self.scan_file_based_app(path)

        for path in walk_files(self.root, skip_dirs=skip, suffixes=MSBUILD_SUFFIXES + (".cs",),
                               names=("packages.config", "packages.lock.json", "dotnet-tools.json")):
            handle(path)
        for path in extra_msbuild:
            handle(path)
        # project.assets.json en cualquier ruta (obj/ o artifacts/obj/ con UseArtifactsOutput/BaseIntermediateOutputPath).
        covered: set[str] = set()
        for assets in walk_files(self.root, skip_dirs=("node_modules", ".git"), names=("project.assets.json",)):
            self.files_scanned += 1
            self.scan_assets(assets)
            covered.update(_assets_projects(assets))
        if self.require_assets:
            for project in sorted(set(project_files)):
                if str(project.resolve()) not in covered and not (project.parent / "obj" / "project.assets.json").is_file():
                    self.unverifiable.add(Notice(
                        rel(project, self.root), 0,
                        "no hay project.assets.json de este proyecto: ¿corrió `dotnet restore` antes? "
                        "Sin él no se pueden revisar los paquetes transitivos"))


def _assets_projects(path: Path) -> set[str]:
    """Rutas (resueltas) de los proyectos a los que pertenece un project.assets.json."""
    try:
        data = json.loads(read_text(path))
        restore = (data.get("project") or {}).get("restore") or {}
        project_path = restore.get("projectPath")
    except (ValueError, AttributeError):
        return set()
    return {str(Path(project_path).resolve())} if project_path else set()


HTTP_RESILIENCE = "microsoft.extensions.http.resilience"
RESILIENCE = "microsoft.extensions.resilience"


def _parent_names(data: dict) -> dict[str, set[str]]:
    """Mapa nombre en minúsculas → nombres (en minúsculas, sin versión) de los paquetes que lo requieren."""
    return {name: {p.split(" ", 1)[0].lower() for p in parents} for name, parents in _reverse_dependencies(data).items()}


def _polly_outsiders(name: str, parents: dict[str, set[str]], direct: set[str]) -> list[str]:
    """Padres de un Polly transitivo que NO son la vía permitida (Http.Resilience → Resilience → Polly.*)."""

    def is_polly_family(candidate: str) -> bool:
        lowered = candidate.lower()
        return lowered == "polly" or lowered.startswith("polly.") or lowered == "microsoft.extensions.http.polly"

    def valid(parent: str) -> bool:
        if is_polly_family(parent) or parent == HTTP_RESILIENCE:
            return True  # los Polly.* se revisan por su cuenta; Http.Resilience es la vía permitida
        if parent == RESILIENCE:
            return parent not in direct and all(g == HTTP_RESILIENCE for g in parents.get(parent, ()))
        return False

    return sorted(p for p in parents.get(name.lower(), ()) if not valid(p))


def _reverse_dependencies(data: dict) -> dict[str, set[str]]:
    """Mapa nombre en minúsculas → paquetes que lo requieren (primer marco de destino del archivo de activos)."""
    result: dict[str, set[str]] = {}
    targets = data.get("targets") or {}
    for _tfm, packages in targets.items():
        if not isinstance(packages, dict):
            continue
        for key, info in packages.items():
            if not isinstance(info, dict):
                continue
            for dep in (info.get("dependencies") or {}):
                result.setdefault(dep.lower(), set()).add(key.replace("/", " "))
        break
    return result


def scan(root: Path, *, require_assets: bool = False) -> Scanner:
    scanner = Scanner(root, require_assets=require_assets)
    scanner.run()
    return scanner


def main(argv: list[str] | None = None) -> int:
    setup_stdio()
    parser = argparse.ArgumentParser(
        description="Falla si el repositorio referencia paquetes prohibidos por 05 §3.4 regla 4 "
                    "(MediatR, MassTransit, AutoMapper, FluentAssertions; Polly como referencia directa).")
    parser.add_argument("--root", default=None, help="raíz del repositorio (por defecto, la carpeta que contiene tools/)")
    parser.add_argument("--require-assets", action="store_true",
                        help="tras `dotnet restore`: exige el project.assets.json de cada proyecto (falla cerrado si falta)")
    args = parser.parse_args(argv)
    try:
        root = resolve_root(args.root)
        scanner = scan(root, require_assets=args.require_assets)
    except ToolError as exc:
        print(f"ERROR: {exc}")
        return EXIT_FINDINGS
    for warning in sorted(scanner.warnings, key=lambda w: (w.path, w.line, w.text)):
        print(warning.render())
    findings = sorted(scanner.findings, key=lambda f: (f.path, f.line, f.package.lower(), f.how))
    for finding in findings:
        print(finding.render())
    unverifiable = sorted(scanner.unverifiable, key=lambda w: (w.path, w.line, w.text))
    for notice in unverifiable:
        print(notice.render().replace("AVISO ", "NO VERIFICABLE ", 1))
    if findings or unverifiable:
        print(f"Paquetes prohibidos: {len(findings)} hallazgo(s) y {len(unverifiable)} referencia(s) no verificable(s) en "
              f"{scanner.files_scanned} archivo(s) revisado(s). Retira la referencia o propón un ADR (AGENTS.md regla 4).")
        return EXIT_FINDINGS
    print(f"OK: sin paquetes prohibidos ({scanner.files_scanned} archivo(s) de dependencias revisado(s)).")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())

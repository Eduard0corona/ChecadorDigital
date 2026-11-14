#!/usr/bin/env python3
"""Gate de licencias de dependencias (05 §3.4 regla 4; SEC-050).

Verifica que todas las dependencias resueltas tengan una licencia permisiva según tools/licenses/policy.json
(MIT, Apache-2.0, BSD-*, ISC y similares) o una excepción registrada (paquete + versión exacta + justificación + fecha).
Una licencia desconocida o no determinable es un hallazgo: nunca pasa en silencio.

  --ecosystem nuget  Lee obj/project.assets.json de cada proyecto .NET (paquetes resueltos, incluidos los transitivos)
                     y la licencia del .nuspec en la caché de NuGet (license type="expression"; type="file" o licenseUrl
                     con un mapeo conocido). Requiere `dotnet restore` previo.
  --ecosystem npm    Ejecuta `pnpm licenses list --json` en la raíz (o lee --pnpm-json). Requiere `pnpm install` previo.

Falla cerrado: si hay proyectos pero falta el restore/install, termina con código 1 y un mensaje claro.
Si el repositorio no tiene proyectos .NET (o workspace pnpm), avisa y termina con 0: no hay nada que verificar.

Uso:    python3 tools/check_licenses.py --ecosystem nuget|npm [--root DIR] [--policy FILE]
Salida: 0 = todo permitido; 1 = hallazgos o no se pudo verificar.
"""
from __future__ import annotations

import argparse
import datetime
import json
import re
import subprocess
import sys
import urllib.parse
import xml.etree.ElementTree as ET
from collections import Counter
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import (  # noqa: E402
    EXIT_FINDINGS, EXIT_OK, TOOLS_DIR, ToolError, discover_dotnet_projects, read_text, rel, resolve_root, setup_stdio,
)

DEFAULT_POLICY = TOOLS_DIR / "licenses" / "policy.json"
ECOSYSTEMS = ("nuget", "npm")


# --------------------------------------------------------------------------------------------
# Política
# --------------------------------------------------------------------------------------------

@dataclass(frozen=True)
class LicenseException:
    ecosystem: str
    package: str
    version: str
    justification: str
    date: str


@dataclass
class Policy:
    allowed: dict[str, str]          # minúsculas → identificador SPDX canónico
    aliases: dict[str, str]          # texto en minúsculas → identificador SPDX canónico
    exceptions: list[LicenseException]
    source: str = ""

    def find_exception(self, ecosystem: str, package: str, version: str) -> LicenseException | None:
        """Excepción exacta por paquete y versión; el nombre admite un solo '*' final para familias por plataforma."""
        name = package.lower()
        for exc in self.exceptions:
            if exc.ecosystem != ecosystem or exc.version != version:
                continue
            pattern = exc.package.lower()
            if pattern == name or (pattern.endswith("*") and name.startswith(pattern[:-1])):
                return exc
        return None


def load_policy(path: Path) -> Policy:
    if not path.is_file():
        raise ToolError(f"No existe la política de licencias: {path}")
    try:
        data = json.loads(read_text(path))
    except json.JSONDecodeError as exc:
        raise ToolError(f"{path.name}: JSON inválido ({exc}).") from exc
    if not isinstance(data, dict):
        raise ToolError(f"{path.name}: se esperaba un objeto JSON en la raíz.")
    allowed_raw = data.get("allowed")
    if not isinstance(allowed_raw, list) or not allowed_raw or not all(isinstance(x, str) and x.strip() for x in allowed_raw):
        raise ToolError(f"{path.name}: 'allowed' debe ser una lista no vacía de identificadores SPDX.")
    allowed = {x.strip().lower(): x.strip() for x in allowed_raw}
    aliases_raw = data.get("aliases", {})
    if not isinstance(aliases_raw, dict):
        raise ToolError(f"{path.name}: 'aliases' debe ser un objeto.")
    aliases: dict[str, str] = {}
    for key, value in aliases_raw.items():
        if not isinstance(value, str) or value.strip().lower() not in allowed:
            raise ToolError(f"{path.name}: el alias '{key}' apunta a '{value}', que no está en 'allowed'.")
        aliases[key.strip().lower()] = allowed[value.strip().lower()]
    exceptions: list[LicenseException] = []
    exceptions_raw = data.get("exceptions", [])
    if not isinstance(exceptions_raw, list):
        raise ToolError(f"{path.name}: 'exceptions' debe ser una lista.")
    for index, item in enumerate(exceptions_raw, 1):
        where = f"{path.name}: excepción #{index}"
        if not isinstance(item, dict):
            raise ToolError(f"{where}: se esperaba un objeto.")
        for field_name in ("ecosystem", "package", "version", "justification", "date"):
            value = item.get(field_name)
            if not isinstance(value, str) or not value.strip():
                raise ToolError(f"{where}: falta '{field_name}' (se exige paquete, versión, justificación y fecha).")
        if item["ecosystem"] not in ECOSYSTEMS:
            raise ToolError(f"{where}: 'ecosystem' debe ser uno de {', '.join(ECOSYSTEMS)}.")
        if "*" in item["version"]:
            raise ToolError(f"{where}: la versión debe ser exacta, sin comodines.")
        package_name = item["package"].strip()
        if "*" in package_name and not (package_name.endswith("*") and package_name.count("*") == 1 and len(package_name) >= 4):
            raise ToolError(f"{where}: en 'package' solo se admite un '*' final detrás de un prefijo de al menos 3 caracteres "
                            "(p. ej. 'lightningcss-*' para las variantes por plataforma de un mismo paquete).")
        try:
            if not re.fullmatch(r"\d{4}-\d{2}-\d{2}", item["date"]):
                raise ValueError(item["date"])
            datetime.date.fromisoformat(item["date"])
        except ValueError as exc:
            raise ToolError(f"{where}: 'date' debe ser una fecha AAAA-MM-DD válida.") from exc
        exceptions.append(LicenseException(item["ecosystem"], item["package"].strip(), item["version"].strip(),
                                           item["justification"].strip(), item["date"]))
    return Policy(allowed, aliases, exceptions, str(path))


# --------------------------------------------------------------------------------------------
# Evaluación de expresiones SPDX
# --------------------------------------------------------------------------------------------

_TOKEN_RE = re.compile(r"\(|\)|[^\s()]+")


@dataclass
class Verdict:
    ok: bool
    culprits: list[str] = field(default_factory=list)   # identificadores no permitidos o no reconocidos


class _ExpressionError(Exception):
    pass


def evaluate_license(expression: str, policy: Policy) -> Verdict:
    """Evalúa una expresión SPDX (AND, OR, WITH, paréntesis) contra la política.

    OR: basta una alternativa permitida. AND: todas deben serlo. WITH: cuenta la licencia base (la excepción solo relaja).
    Un texto que no es una expresión SPDX válida ni un alias conocido no es permitido.
    """
    text = (expression or "").strip()
    if not text:
        return Verdict(False, ["(vacía)"])
    alias = policy.aliases.get(text.lower())
    if alias:
        return Verdict(True)
    tokens = _TOKEN_RE.findall(text)
    try:
        verdict, position = _parse_or(tokens, 0, policy)
        if position != len(tokens):
            raise _ExpressionError(tokens[position])
    except _ExpressionError:
        return Verdict(False, [text])
    return verdict


def _parse_or(tokens: list[str], pos: int, policy: Policy) -> tuple[Verdict, int]:
    left, pos = _parse_and(tokens, pos, policy)
    results = [left]
    while pos < len(tokens) and tokens[pos].upper() == "OR":
        right, pos = _parse_and(tokens, pos + 1, policy)
        results.append(right)
    if any(r.ok for r in results):
        return Verdict(True), pos
    return Verdict(False, [c for r in results for c in r.culprits]), pos


def _parse_and(tokens: list[str], pos: int, policy: Policy) -> tuple[Verdict, int]:
    left, pos = _parse_factor(tokens, pos, policy)
    results = [left]
    while pos < len(tokens) and tokens[pos].upper() == "AND":
        right, pos = _parse_factor(tokens, pos + 1, policy)
        results.append(right)
    failing = [r for r in results if not r.ok]
    if failing:
        return Verdict(False, [c for r in failing for c in r.culprits]), pos
    return Verdict(True), pos


def _parse_factor(tokens: list[str], pos: int, policy: Policy) -> tuple[Verdict, int]:
    if pos >= len(tokens):
        raise _ExpressionError("fin inesperado")
    token = tokens[pos]
    if token == "(":
        inner, pos = _parse_or(tokens, pos + 1, policy)
        if pos >= len(tokens) or tokens[pos] != ")":
            raise _ExpressionError("paréntesis sin cerrar")
        return inner, pos + 1
    if token == ")" or token.upper() in ("AND", "OR", "WITH"):
        raise _ExpressionError(token)
    pos += 1
    if pos < len(tokens) and tokens[pos].upper() == "WITH":
        if pos + 1 >= len(tokens):
            raise _ExpressionError("WITH sin excepción")
        pos += 2
    return _leaf(token, policy), pos


def _leaf(identifier: str, policy: Policy) -> Verdict:
    name = identifier.rstrip("+") if identifier.endswith("+") and len(identifier) > 1 else identifier
    key = name.lower()
    if key in policy.aliases:
        return Verdict(True)
    if key in policy.allowed:
        return Verdict(True)
    return Verdict(False, [identifier])


# --------------------------------------------------------------------------------------------
# Resultado común
# --------------------------------------------------------------------------------------------

@dataclass(frozen=True)
class PackageLicense:
    ecosystem: str
    name: str
    version: str
    license: str          # expresión o texto de la licencia tal como se determinó ("" si es desconocida)
    origin: str           # de dónde sale (nuspec, licenseUrl, pnpm, ...)
    problem: str = ""     # si no se pudo determinar o no existe el paquete


@dataclass
class Result:
    findings: list[str] = field(default_factory=list)
    warnings: list[str] = field(default_factory=list)
    counts: Counter = field(default_factory=Counter)
    reviewed: int = 0
    excepted: int = 0


def judge(packages: list[PackageLicense], policy: Policy, ecosystem: str) -> Result:
    result = Result()
    used: set[int] = set()
    for pkg in sorted(packages, key=lambda p: (p.name.lower(), p.version)):
        result.reviewed += 1
        exception = policy.find_exception(ecosystem, pkg.name, pkg.version)
        label = f"[{ecosystem}] {pkg.name}@{pkg.version}"
        if pkg.problem:
            if exception:
                used.add(id(exception))
                result.excepted += 1
                result.counts["(excepción)"] += 1
                continue
            result.findings.append(f"{label}: {pkg.problem}")
            result.counts["(no determinada)"] += 1
            continue
        verdict = evaluate_license(pkg.license, policy)
        if verdict.ok:
            result.counts[pkg.license] += 1
            continue
        if exception:
            used.add(id(exception))
            result.excepted += 1
            result.counts[f"{pkg.license} (excepción)"] += 1
            continue
        result.counts[pkg.license or "(desconocida)"] += 1
        bad = ", ".join(verdict.culprits) if verdict.culprits else pkg.license
        result.findings.append(
            f"{label}: licencia '{pkg.license or 'desconocida'}' no permitida o no reconocida ({bad}; origen: {pkg.origin}). "
            "Sustituye el paquete o registra una excepción con justificación y fecha en tools/licenses/policy.json."
        )
    for exc in policy.exceptions:
        if exc.ecosystem == ecosystem and id(exc) not in used:
            result.warnings.append(
                f"AVISO: la excepción de {exc.package}@{exc.version} ({ecosystem}) no se usó en esta revisión; "
                "puede retirarse de la política."
            )
    return result


# --------------------------------------------------------------------------------------------
# NuGet
# --------------------------------------------------------------------------------------------

# Textos que descartan el reconocimiento por huella: copyleft y licencias con restricciones de uso. Un MIT con "Commons
# Clause" o "solo uso no comercial" no es permisivo aunque contenga la frase de la licencia MIT.
_COPYLEFT_HINTS = ("gnu general public", "gnu lesser", "gnu affero", "mozilla public license", "eclipse public license",
                   "common development and distribution", "server side public license", "creative commons",
                   "commons clause", "business source license", "non-commercial", "noncommercial", "non commercial",
                   "not for commercial", "no commercial use", "commercial use requires", "polyform", "source available")


def classify_license_text(text: str) -> str | None:
    """Reconoce por huellas textuales licencias permisivas conocidas; None si no es concluyente o hay copyleft."""
    t = re.sub(r"\s+", " ", text.lower())
    if any(hint in t for hint in _COPYLEFT_HINTS) or "all advertising materials" in t:  # copyleft o BSD de 4 cláusulas
        return None
    found: list[str] = []
    if "permission is hereby granted, free of charge, to any person obtaining a copy" in t:
        found.append("MIT")
    if "apache license" in t and "version 2.0" in t:
        found.append("Apache-2.0")
    if "redistribution and use in source and binary forms" in t:
        found.append("BSD-3-Clause" if ("neither the name" in t or "may not be used to endorse" in t) else "BSD-2-Clause")
    if "permission to use, copy, modify, and/or distribute this software for any purpose with or without fee" in t:
        found.append("ISC")
    if not found:
        return None
    return " AND ".join(dict.fromkeys(found))


_URL_PATTERNS: tuple[tuple[re.Pattern[str], str], ...] = (
    (re.compile(r"^opensource\.org/licen[sc]es?/mit/?$"), "MIT"),
    (re.compile(r"^opensource\.org/licen[sc]es?/apache-2\.0/?$"), "Apache-2.0"),
    (re.compile(r"^opensource\.org/licen[sc]es?/bsd-3-clause/?$"), "BSD-3-Clause"),
    (re.compile(r"^opensource\.org/licen[sc]es?/bsd-2-clause/?$"), "BSD-2-Clause"),
    (re.compile(r"^opensource\.org/licen[sc]es?/isc/?$"), "ISC"),
    (re.compile(r"^(?:www\.)?apache\.org/licenses/license-2\.0(?:\.html|\.txt)?$"), "Apache-2.0"),
    (re.compile(r"^unlicense\.org/?$"), "Unlicense"),
)


def license_from_url(url: str) -> str | None:
    """Mapea un licenseUrl (obsoleto en NuGet) a un identificador SPDX si el mapeo es conocido y seguro."""
    cleaned = re.sub(r"^https?://", "", url.strip(), flags=re.IGNORECASE)
    if cleaned.lower().startswith("licenses.nuget.org/"):
        expression = urllib.parse.unquote(cleaned[len("licenses.nuget.org/"):]).strip()
        return expression or None
    lowered = cleaned.lower().split("#", 1)[0].split("?", 1)[0]
    for pattern, spdx in _URL_PATTERNS:
        if pattern.match(lowered):
            return spdx
    return None


def read_nuspec_license(nuspec: Path, package_dir: Path) -> tuple[str, str, str]:
    """Devuelve (licencia, origen, problema). Si `licencia` está vacía, `problema` explica por qué."""
    try:
        tree = ET.parse(nuspec)
    except (ET.ParseError, OSError) as exc:
        return "", "nuspec", f"no se pudo leer {nuspec.name}: {exc}"
    expr_node = None
    url_node = None
    for element in tree.getroot().iter():
        local = element.tag.rsplit("}", 1)[-1]
        if local == "license" and expr_node is None:
            expr_node = element
        elif local == "licenseUrl" and url_node is None:
            url_node = element
    if expr_node is not None:
        kind = (expr_node.get("type") or "").lower()
        text = (expr_node.text or "").strip()
        if kind == "expression" and text:
            return text, "nuspec <license type=\"expression\">", ""
        if kind == "file" and text:
            target = (package_dir / text.replace("\\", "/")).resolve()
            try:
                target.relative_to(package_dir.resolve())
            except ValueError:
                return "", "nuspec", f"la licencia por archivo '{text}' apunta fuera del paquete"
            if not target.is_file():
                return "", "nuspec", f"el archivo de licencia '{text}' no existe en el paquete"
            classified = classify_license_text(read_text(target))
            if classified:
                return classified, f"archivo de licencia '{text}' (reconocido por contenido)", ""
            return "", "nuspec", f"el archivo de licencia '{text}' no corresponde a una licencia permisiva conocida (licencia desconocida)"
    if url_node is not None and (url_node.text or "").strip():
        url = (url_node.text or "").strip()
        mapped = license_from_url(url)
        if mapped:
            return mapped, f"licenseUrl {url}", ""
        return "", "nuspec", f"licencia desconocida: solo declara licenseUrl '{url}', sin expresión SPDX"
    return "", "nuspec", "licencia desconocida: el .nuspec no declara licencia"


def find_dotnet_projects(root: Path) -> list[Path]:
    """Todos los proyectos que el CI puede compilar (recorrido + .slnx/.sln + ProjectReference; ver _gate_common)."""
    return discover_dotnet_projects(root)


def collect_nuget(root: Path, cache_override: Path | None) -> tuple[list[PackageLicense], list[str]]:
    projects = find_dotnet_projects(root)
    notices: list[str] = []
    if not projects:
        return [], ["AVISO: el repositorio no tiene proyectos .NET (*.csproj); no hay paquetes NuGet que verificar."]
    missing = [rel(p, root) for p in projects if not (p.parent / "obj" / "project.assets.json").is_file()]
    if missing:
        raise ToolError(
            "Falta el restore de NuGet: no existe obj/project.assets.json para " + ", ".join(missing[:10])
            + (" y otros" if len(missing) > 10 else "")
            + ". Ejecuta `dotnet restore Jornada.slnx` antes de este gate (la herramienta falla cerrado)."
        )
    seen: dict[tuple[str, str], PackageLicense] = {}
    for project in projects:
        assets_path = project.parent / "obj" / "project.assets.json"
        try:
            assets = json.loads(read_text(assets_path))
        except json.JSONDecodeError as exc:
            raise ToolError(f"{rel(assets_path, root)}: JSON inválido ({exc}); repite `dotnet restore`.") from exc
        folders = [Path(k) for k in (assets.get("packageFolders") or {})]
        if cache_override is not None:
            folders = [cache_override]
        if not folders:
            raise ToolError(f"{rel(assets_path, root)}: no declara packageFolders; repite `dotnet restore`.")
        for key, info in (assets.get("libraries") or {}).items():
            if not isinstance(info, dict) or info.get("type") != "package":
                continue
            name, _, version = key.partition("/")
            ident = (name.lower(), version)
            if ident in seen:
                continue
            seen[ident] = _nuget_package(name, version, info, folders)
    return list(seen.values()), notices


def _nuget_package(name: str, version: str, info: dict, folders: list[Path]) -> PackageLicense:
    sub = info.get("path") or f"{name.lower()}/{version.lower()}"
    for folder in folders:
        package_dir = folder / sub
        if not package_dir.is_dir():
            continue
        nuspecs = sorted(package_dir.glob("*.nuspec"))
        if not nuspecs:
            return PackageLicense("nuget", name, version, "", "caché", f"el paquete está en la caché pero sin .nuspec ({package_dir})")
        license_text, origin, problem = read_nuspec_license(nuspecs[0], package_dir)
        return PackageLicense("nuget", name, version, license_text, origin, problem)
    return PackageLicense("nuget", name, version, "", "caché",
                          "el paquete no está en la caché de NuGet; repite `dotnet restore`")


# --------------------------------------------------------------------------------------------
# npm (pnpm)
# --------------------------------------------------------------------------------------------

def run_pnpm_licenses(root: Path) -> str:
    try:
        completed = subprocess.run(
            ["pnpm", "licenses", "list", "--json"], cwd=root, capture_output=True, text=True,
            encoding="utf-8", timeout=300, check=False,
        )
    except FileNotFoundError as exc:
        raise ToolError("No se encontró `pnpm` en el PATH; instala pnpm 10 (corepack enable) antes de este gate.") from exc
    except subprocess.TimeoutExpired as exc:
        raise ToolError("`pnpm licenses list --json` excedió 300 s.") from exc
    if completed.returncode != 0:
        detail = (completed.stderr or completed.stdout).strip().splitlines()
        raise ToolError("`pnpm licenses list --json` falló (código "
                        f"{completed.returncode}): {' | '.join(detail[:3]) or 'sin detalle'}. ¿Ejecutaste `pnpm install --frozen-lockfile`?")
    return completed.stdout


def collect_npm(root: Path, pnpm_json: Path | None) -> tuple[list[PackageLicense], list[str]]:
    if pnpm_json is not None:
        if not pnpm_json.is_file():
            raise ToolError(f"No existe el archivo indicado en --pnpm-json: {pnpm_json}")
        raw = read_text(pnpm_json)
    else:
        if not (root / "package.json").is_file() and not (root / "pnpm-workspace.yaml").is_file():
            return [], ["AVISO: el repositorio no tiene workspace pnpm (package.json / pnpm-workspace.yaml); no hay paquetes npm que verificar."]
        if not (root / "node_modules").is_dir():
            raise ToolError("Falta la instalación de npm: no existe node_modules. Ejecuta `pnpm install --frozen-lockfile` "
                            "antes de este gate (la herramienta falla cerrado).")
        raw = run_pnpm_licenses(root)
    try:
        data = json.loads(raw) if raw.strip() else {}
    except json.JSONDecodeError as exc:
        raise ToolError(f"La salida de `pnpm licenses list --json` no es JSON válido ({exc}).") from exc
    if not isinstance(data, dict):
        raise ToolError("La salida de pnpm licenses tiene un formato inesperado (se esperaba un objeto licencia → paquetes).")
    packages: list[PackageLicense] = []
    for license_name, entries in data.items():
        if not isinstance(entries, list):
            raise ToolError(f"Formato inesperado en la salida de pnpm para la licencia '{license_name}'.")
        for entry in entries:
            if not isinstance(entry, dict) or "name" not in entry:
                raise ToolError(f"Formato inesperado en la salida de pnpm para la licencia '{license_name}'.")
            versions = entry.get("versions") or ["(sin versión)"]
            declared = entry.get("license") if isinstance(entry.get("license"), str) else license_name
            for version in versions:
                packages.append(PackageLicense("npm", str(entry["name"]), str(version), str(declared or license_name), "pnpm licenses"))
    return packages, []


# --------------------------------------------------------------------------------------------
# Principal
# --------------------------------------------------------------------------------------------

def main(argv: list[str] | None = None) -> int:
    setup_stdio()
    parser = argparse.ArgumentParser(description="Verifica que las licencias de las dependencias resueltas sean permisivas.")
    parser.add_argument("--ecosystem", required=True, choices=ECOSYSTEMS, help="ecosistema a revisar")
    parser.add_argument("--root", default=None, help="raíz del repositorio (por defecto, la carpeta que contiene tools/)")
    parser.add_argument("--policy", default=None, help=f"política de licencias (por defecto {DEFAULT_POLICY.name} en tools/licenses/)")
    parser.add_argument("--pnpm-json", default=None, help="(npm) usar una salida ya generada de `pnpm licenses list --json`")
    parser.add_argument("--nuget-cache", default=None, help="(nuget) carpeta de paquetes en lugar de la de project.assets.json")
    args = parser.parse_args(argv)
    try:
        root = resolve_root(args.root)
        policy = load_policy(Path(args.policy) if args.policy else DEFAULT_POLICY)
        if args.ecosystem == "nuget":
            packages, notices = collect_nuget(root, Path(args.nuget_cache) if args.nuget_cache else None)
        else:
            packages, notices = collect_npm(root, Path(args.pnpm_json) if args.pnpm_json else None)
    except ToolError as exc:
        print(f"ERROR: {exc}")
        return EXIT_FINDINGS
    result = judge(packages, policy, args.ecosystem)
    for line in notices + result.warnings:
        print(line)
    for line in result.findings:
        print(line)
    summary = ", ".join(f"{name} x{count}" for name, count in sorted(result.counts.items(), key=lambda kv: (-kv[1], kv[0])))
    if result.findings:
        print(f"Licencias ({args.ecosystem}): {len(result.findings)} hallazgo(s) en {result.reviewed} paquete(s) revisado(s). "
              f"Distribución: {summary or 'n/d'}.")
        return EXIT_FINDINGS
    print(f"OK: {result.reviewed} paquete(s) {args.ecosystem} con licencia permitida"
          f"{f' ({result.excepted} por excepción)' if result.excepted else ''}."
          f"{f' Distribución: {summary}.' if summary else ''}")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())

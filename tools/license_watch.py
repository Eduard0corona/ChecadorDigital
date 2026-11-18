#!/usr/bin/env python3
"""Vigila los cambios de licencia de las dependencias directas (05 §3.4.1, D52).

El workflow semanal `license-watch.yml` usa tres pasos, en este orden:

  scan    Lee las dependencias directas (proyectos .NET y package.json) y consulta el registro público (NuGet, npm):
          compara la licencia de la versión en uso con la de la última publicada. Marca (1) un cambio de licencia,
          (2) una licencia de la última versión que la lista de 05 §3.4.1 prohíbe o no contempla y (3) lo que no puede
          determinar (falla hacia el lado seguro). Escribe findings.json.
  verify  Confirma contra el registro la licencia de cada alternativa que propuso el agente de IA: el agente propone
          nombres, nunca afirma licencias.
  render  Convierte hallazgos y alternativas verificadas en el cuerpo de un issue por hallazgo, sin repetir los que ya
          tienen un issue (abierto o cerrado: cerrarlo es la decisión del dueño).

Solo usa la biblioteca estándar. El agente de IA no interviene aquí: este script es determinista.
Alcance: dependencias directas de lo que se despliega o se distribuye (05 §3.4.1). No revisa transitivas ni lo que no es
un paquete (fuentes, íconos, datos).
"""
from __future__ import annotations

import argparse
import hashlib
import io
import json
import os
import pathlib
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

SKIP_DIRS = {".git", "node_modules", "bin", "obj", "docs"}
USER_AGENT = "license-watch"
TIMEOUT = 30

# Lista de 05 §3.4.1, en minúsculas. Prefijo = familia completa (agpl-3.0-only, gpl-2.0-with-..., etc.).
PERMITTED = {"mit", "apache-2.0", "bsd-2-clause", "bsd-3-clause", "isc", "0bsd", "zlib", "unlicense", "cc0-1.0"}
CONDITIONED = {"mpl-2.0", "cc-by-4.0", "lgpl-3.0", "lgpl-3.0-only", "lgpl-3.0-or-later", "odbl-1.0", "ofl-1.1"}
PROHIBITED_PREFIXES = ("agpl", "gpl", "sspl", "osl", "eupl", "rpl", "cpal", "busl", "elastic-2.0", "cc-by-nc",
                       "polyform-noncommercial")
PACKAGE_NAME = re.compile(r"@?[A-Za-z0-9._/-]{1,214}")
# Excepciones SPDX que no restringen el uso (amplían la licencia: enlazado, compilación, llamadas al sistema).
SAFE_EXCEPTIONS = {"llvm-exception", "classpath-exception-2.0", "gcc-exception-2.0", "gcc-exception-3.1",
                   "autoconf-exception-2.0", "autoconf-exception-3.0", "bison-exception-2.2", "font-exception-2.0",
                   "linux-syscall-note", "swift-exception", "openssl-exception", "universal-foss-exception-1.0"}
RANK = {"permitted": 0, "conditioned": 1, "unlisted": 2, "unknown": 3, "prohibited": 4}


# --- Clasificación de licencias ------------------------------------------------------------------------------------

def classify_id(token: str) -> str:
    parts = re.split(r"\s+WITH\s+", token.strip(), maxsplit=1, flags=re.IGNORECASE)
    ident = parts[0].strip().rstrip("+").lower()
    if not ident:
        return "unknown"
    if ident in PERMITTED:
        category = "permitted"
    elif ident in CONDITIONED:
        category = "conditioned"
    elif ident.startswith(PROHIBITED_PREFIXES):
        category = "prohibited"
    else:
        category = "unlisted"
    # Una excepción puede quitarle libertades a la licencia (`Apache-2.0 WITH Commons-Clause` prohíbe vender): solo se
    # acepta una lista cerrada de excepciones que no restringen el uso; cualquier otra deja la licencia en "no listada".
    if len(parts) == 2 and parts[1].strip().lower() not in SAFE_EXCEPTIONS:
        category = max(category, "unlisted", key=RANK.__getitem__)
    return category


def classify(expression: str | None) -> str:
    """Categoría de una expresión SPDX: OR elige la mejor opción, AND exige la peor de sus miembros."""
    text = (expression or "").strip()
    if not text:
        return "unknown"
    if "(" in text or ")" in text:
        text = text.replace("(", " ").replace(")", " ")
        # Precedencia mezclada con paréntesis: no se interpreta, se pide revisión.
        if re.search(r"\sOR\s", text, re.IGNORECASE) and re.search(r"\sAND\s", text, re.IGNORECASE):
            return "unknown"
    best = None
    for option in re.split(r"\s+OR\s+", text.strip(), flags=re.IGNORECASE):
        worst = max((classify_id(member) for member in re.split(r"\s+AND\s+", option.strip(), flags=re.IGNORECASE)),
                    key=RANK.__getitem__)
        best = worst if best is None else min(best, worst, key=RANK.__getitem__)
    return best or "unknown"


def clean_license(text) -> str:
    """Licencia tal como la publica el registro (la controla quien publica el paquete): una sola línea, sin `<`, `>`, `|`
    ni comillas invertidas (no puede formar un comentario HTML ni romper una tabla) y sin menciones."""
    text = re.sub(r"[\x00-\x1f\x7f]+", " ", str(text or ""))
    text = re.sub(r"[<>|`]", "", text).replace("@", "@\u200b")
    return re.sub(r"\s+", " ", text).strip()[:200]


def normalize(expression: str | None) -> str:
    return re.sub(r"\s+", " ", (expression or "").strip()).lower()


# --- Dependencias directas -----------------------------------------------------------------------------------------

def _files(root: pathlib.Path, pattern: str):
    for path in sorted(root.rglob(pattern)):
        if not SKIP_DIRS.intersection(path.relative_to(root).parts):
            yield path


def _nuget_version(value: str | None) -> str | None:
    """Versión exacta o None: propiedades (`$(X)`), comodines y rangos no se resuelven aquí."""
    if value and re.fullmatch(r"\d+(\.\d+){1,3}(-[0-9A-Za-z.-]+)?", value.strip()):
        return value.strip()
    return None


def collect_nuget(root: pathlib.Path) -> dict[str, str | None]:
    # Los ids de NuGet no distinguen mayúsculas: se indexa en minúsculas y se conserva el primer nombre visto.
    central: dict[str, str | None] = {}
    direct: dict[str, str | None] = {}
    display: dict[str, str] = {}
    for pattern in ("*.props", "*.csproj", "*.fsproj", "*.vbproj", "*.targets"):
        for path in _files(root, pattern):
            try:
                tree = ET.parse(path)
            except ET.ParseError:
                continue
            for element in tree.iter():
                tag = element.tag.split("}")[-1].lower()
                if tag not in ("packagereference", "packageversion", "globalpackagereference"):
                    continue
                attrs = {key.lower(): value for key, value in element.attrib.items()}
                name = attrs.get("include") or attrs.get("update")
                if not name:
                    continue
                display.setdefault(name.lower(), name)
                name = name.lower()
                child = next((c.text for c in element if c.tag.split("}")[-1].lower() == "version"), None)
                version = _nuget_version(attrs.get("version") or attrs.get("versionoverride") or child)
                if tag == "packageversion":
                    central[name] = version
                elif direct.get(name) is None:
                    direct[name] = version
    names = {**{name: None for name in central}, **direct}
    return {display[name]: (direct.get(name) or central.get(name)) for name in names}


def collect_npm(root: pathlib.Path) -> dict[str, str | None]:
    found: dict[str, str | None] = {}
    for path in _files(root, "package.json"):
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
        except (OSError, ValueError):
            continue
        if not isinstance(data, dict):
            continue
        for section in ("dependencies", "devDependencies", "optionalDependencies"):
            for name, spec in (data.get(section) or {}).items():
                spec = str(spec)
                # Alias de npm (`"charts": "npm:some-lib@^3.0.0"`): se descarga `some-lib` del registro público, que es el
                # paquete cuya licencia importa.
                alias = re.fullmatch(r"npm:((?:@[^/@]+/)?[^@/]+)(?:@(.*))?", spec)
                if alias:
                    name, spec = alias.group(1), alias.group(2) or ""
                # Paquetes del propio workspace, de disco o de git: no vienen de un registro.
                elif (re.match(r"^(workspace|link|file|portal|git|github|https?):", spec)
                        or spec.startswith((".", "/")) or re.match(r"^[\w.-]+/[\w.-]+$", spec)):
                    continue
                match = re.search(r"\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?", spec)
                found.setdefault(name, match.group(0) if match else None)
    return found


def collect(root: pathlib.Path) -> list[dict]:
    deps = [{"ecosystem": "nuget", "name": n, "version": v} for n, v in sorted(collect_nuget(root).items())]
    deps += [{"ecosystem": "npm", "name": n, "version": v} for n, v in sorted(collect_npm(root).items())]
    return deps


# --- Registros -----------------------------------------------------------------------------------------------------

MAX_PACKAGE_BYTES = 200 * 1024 * 1024


def _get(url: str, limit: int | None = None) -> bytes:
    last: Exception | None = None
    for attempt in range(3):
        request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
        try:
            with urllib.request.urlopen(request, timeout=TIMEOUT) as response:
                data = response.read(limit + 1) if limit else response.read()
                if limit and len(data) > limit:
                    raise ValueError(f"respuesta de más de {limit} bytes: {url}")
                return data
        except urllib.error.HTTPError as error:
            if error.code == 404:
                raise LookupError(url) from error
            last = error
        except (urllib.error.URLError, TimeoutError) as error:
            last = error
        time.sleep(2 * (attempt + 1))
    raise OSError(f"registro inaccesible: {url}: {last}")


def version_key(version: str):
    return [int(part) if part.isdigit() else 0 for part in re.split(r"[.]", version)]


def latest_stable(versions: list[str]) -> str:
    stable = [v for v in versions if "-" not in v]
    if not stable:
        raise LookupError("sin versión estable")
    return max(stable, key=version_key)


def nuspec_license(nuspec: str) -> str:
    root = ET.fromstring(nuspec)
    for element in root.iter():
        tag = element.tag.split("}")[-1]
        if tag == "license" and element.attrib.get("type", "").lower() == "expression" and (element.text or "").strip():
            return element.text.strip()
        if tag == "license" and element.attrib.get("type", "").lower() == "file":
            return f"file:{(element.text or '').strip()}"
    for element in root.iter():
        if element.tag.split("}")[-1] == "licenseUrl" and (element.text or "").strip():
            url = element.text.strip()
            prefix = "https://licenses.nuget.org/"
            return urllib.parse.unquote(url[len(prefix):]) if url.startswith(prefix) else f"url:{url}"
    return ""


def npm_license(document: dict) -> str:
    value = document.get("license")
    if isinstance(value, dict):
        value = value.get("type")
    if not value and isinstance(document.get("licenses"), list):
        value = " OR ".join(str(item.get("type", "")) for item in document["licenses"] if isinstance(item, dict))
    return str(value or "").strip()


def nuget_version(version: str) -> str:
    """Versión normalizada como la sirve NuGet: minúsculas, sin metadatos de compilación, 3 partes mínimo y sin el `.0`
    de una cuarta parte (13.0 -> 13.0.0, 1.2.3.0 -> 1.2.3)."""
    core, _, pre = version.strip().lower().split("+")[0].partition("-")
    parts = core.split(".")
    parts += ["0"] * (3 - len(parts))
    if len(parts) == 4 and parts[3] in ("0", ""):
        parts = parts[:3]
    return ".".join(str(int(p)) if p.isdigit() else p for p in parts) + (f"-{pre}" if pre else "")


def license_file_digest(nupkg: bytes, filename: str) -> str:
    """Huella (SHA-256, 16 hex) del archivo de licencia dentro de un .nupkg, sin distinguir fin de línea ni espacios
    finales. Un archivo ausente o un paquete ilegible es una respuesta inválida (ValueError)."""
    wanted = urllib.parse.unquote(filename).replace("\\", "/").lstrip("./").lower()
    try:
        with zipfile.ZipFile(io.BytesIO(nupkg)) as package:
            for entry in package.namelist():
                if urllib.parse.unquote(entry).replace("\\", "/").lstrip("./").lower() == wanted:
                    text = package.read(entry).decode("utf-8", errors="replace").lstrip("\ufeff")
                    break
            else:
                raise ValueError(f"el paquete no contiene el archivo de licencia {filename}")
    except zipfile.BadZipFile as error:
        raise ValueError("el paquete no es un .nupkg válido") from error
    normalized = "\n".join(line.rstrip() for line in text.replace("\r\n", "\n").replace("\r", "\n").split("\n")).strip()
    return hashlib.sha256(normalized.encode("utf-8")).hexdigest()[:16]


class Registry:
    """Consulta NuGet y npm. Los tests lo reemplazan por un doble con la misma interfaz."""

    def latest(self, ecosystem: str, name: str) -> str:
        if ecosystem == "nuget":
            data = json.loads(_get(f"https://api.nuget.org/v3-flatcontainer/{name.lower()}/index.json"))
            return latest_stable(list(data.get("versions", [])))
        data = json.loads(_get(f"https://registry.npmjs.org/{urllib.parse.quote(name, safe='@')}/latest"))
        return str(data["version"])

    def license_of(self, ecosystem: str, name: str, version: str) -> str:
        if ecosystem == "nuget":
            lowered = name.lower()
            url = f"https://api.nuget.org/v3-flatcontainer/{lowered}/{nuget_version(version)}/{lowered}.nuspec"
            license_ = nuspec_license(_get(url).decode("utf-8-sig"))
            if license_.startswith("file:") and license_[5:]:
                # Una licencia `file:` solo dice el nombre del archivo: sus términos pueden cambiar dentro del mismo
                # nombre. La huella del contenido entra en la comparación, en la clave y en la licencia aceptada.
                nupkg = f"https://api.nuget.org/v3-flatcontainer/{lowered}/{nuget_version(version)}/{lowered}.{nuget_version(version)}.nupkg"
                license_ = f"{license_}#sha256:{license_file_digest(_get(nupkg, MAX_PACKAGE_BYTES), license_[5:])}"
            return license_
        data = json.loads(_get(f"https://registry.npmjs.org/{urllib.parse.quote(name, safe='@')}/{version}"))
        return npm_license(data)


# --- Hallazgos -----------------------------------------------------------------------------------------------------

def safe_key(text: str) -> str:
    return re.sub(r"-{2,}", "-_", re.sub(r"[^A-Za-z0-9._@/:+ -]", "_", text)).strip()


def evaluate(deps: list[dict], registry, accepted: list[dict] | None = None) -> tuple[list[dict], list[dict]]:
    """Devuelve (hallazgos, dependencias que no se pudieron consultar por un fallo del registro o de la red).

    Un fallo pasajero no es un hallazgo: abrir un issue por cada paquete de una caída del registro inunda al dueño, y
    cerrarlos silenciaría para siempre el aviso de ese paquete. Solo es hallazgo lo que el registro responde y es
    permanente: el paquete no existe o no tiene versión estable (LookupError), o la respuesta no se puede leer."""
    accepted_by = {(a["ecosystem"], a["name"].lower()): normalize(a["license"]) for a in (accepted or [])}
    findings: list[dict] = []
    unreachable: list[dict] = []
    for dep in deps:
        eco, name, used = dep["ecosystem"], dep["name"], dep.get("version")
        base = {"ecosystem": eco, "name": name, "used_version": used, "latest_version": None, "used_license": None,
                "latest_license": None, "used_category": None, "latest_category": None}
        try:
            latest = registry.latest(eco, name)
            latest_license = clean_license(registry.license_of(eco, name, latest))
        except OSError:
            unreachable.append(dep)
            continue
        except (LookupError, ValueError, KeyError, ET.ParseError) as error:
            cause, reason = (("no-existe", "el paquete no existe en el registro o no tiene versión estable")
                             if isinstance(error, LookupError) else
                             ("respuesta-invalida", "la respuesta del registro no se pudo leer"))
            findings.append({**base, "kind": "indeterminate", "reason": reason, "key": safe_key(f"{eco}/{name}:{cause}")})
            continue
        used_license = None
        if used:
            try:
                used_license = clean_license(registry.license_of(eco, name, used))
            except OSError:
                # Sin la licencia en uso no se puede comparar: se avisa y cuenta para el umbral de caída. Sigue la
                # revisión de la última versión.
                unreachable.append(dep)
            except (LookupError, ValueError, KeyError, ET.ParseError) as error:
                cause = "no existe en el registro" if isinstance(error, LookupError) else "la respuesta no se pudo leer"
                findings.append({**base, "latest_version": clean_license(latest), "latest_license": latest_license,
                                 "latest_category": classify(latest_license), "kind": "indeterminate",
                                 "reason": f"no se pudo obtener la licencia de la versión en uso ({cause}): no se puede comparar con la última",
                                 "key": safe_key(f"{eco}/{name}:version-en-uso")})
        info = {**base, "latest_version": clean_license(latest), "latest_license": latest_license, "used_license": used_license,
                "latest_category": classify(latest_license),
                "used_category": classify(used_license) if used_license is not None else None}
        if accepted_by.get((eco, name.lower())) == normalize(latest_license) and normalize(latest_license):
            continue  # el dueño ya decidió esta licencia (.github/license-watch.accepted.json)
        category = info["latest_category"]
        if used_license is not None and normalize(used_license) != normalize(latest_license):
            kind, reason = "changed", "la licencia de la última versión es distinta de la de la versión en uso"
        elif category == "prohibited":
            kind, reason = "prohibited", "la licencia de la última versión está prohibida sin ADR (05 §3.4.1)"
        elif category == "unlisted":
            kind, reason = "unlisted", "la licencia de la última versión no está en la lista de 05 §3.4.1"
        elif category == "unknown":
            kind, reason = "indeterminate", "no se pudo determinar la licencia de la última versión"
        else:
            continue
        findings.append({**info, "kind": kind, "reason": reason,
                         "key": safe_key(f"{eco}/{name}:{normalize(latest_license) or 'sin-licencia'}")})
    return findings, unreachable


def load_accepted(path: pathlib.Path) -> list[dict]:
    if not path.exists():
        return []
    data = json.loads(path.read_text(encoding="utf-8"))
    return [item for item in data.get("accepted", []) if item.get("ecosystem") and item.get("name") and item.get("license")]


# --- Alternativas y cuerpo del issue --------------------------------------------------------------------------------

def clean(text, limit: int = 1500, inline: bool = False) -> str:
    """Texto del modelo: sin comentarios HTML ocultos ni menciones que notifiquen a alguien.

    No busca secuencias (`<!--`, `-->`): al quitar una puede volver a armarse otra anidada. Escapa `<` y `>`, así que
    ningún texto puede formar un comentario HTML. Con `inline` queda en una línea y sin `|`, para una celda de tabla."""
    text = str(text or "")[:limit]
    if inline:
        text = re.sub(r"\s+", " ", text).replace("|", "/")
    # `::` al inicio de una línea es un comando de workflow si el cuerpo se imprime en el log (dry_run).
    return text.replace("<", "&lt;").replace(">", "&gt;").replace("@", "@\u200b").replace("::", ":\u200b:").strip()


def verify_alternatives(proposals: dict, registry) -> dict:
    out = {}
    for item in (proposals or {}).get("items", []) if isinstance(proposals, dict) else []:
        verified = []
        for alt in (item.get("alternatives") or [])[:5]:
            eco, name = str(alt.get("ecosystem", "")).lower(), str(alt.get("name", "")).strip()
            # El nombre sale del modelo y acaba entre comillas invertidas en un issue: solo se acepta la forma de un
            # nombre de paquete. Una alternativa que no la cumple se descarta, no se limpia.
            if eco not in ("nuget", "npm") or not PACKAGE_NAME.fullmatch(name):
                continue
            entry = {"ecosystem": eco, "name": name, "reason": clean(alt.get("reason"), 300, inline=True)}
            try:
                version = registry.latest(eco, name)
                license_ = clean_license(registry.license_of(eco, name, version))
                entry.update(version=clean_license(version), license=license_ or "(sin licencia declarada)", category=classify(license_))
            except OSError:
                # Una caída del registro no es un dato: no se afirma que la alternativa no existe.
                entry.update(version=None, license=None, category="no se pudo consultar el registro")
            except (LookupError, ValueError, KeyError, ET.ParseError):
                entry.update(version=None, license=None, category="no existe en el registro")
            verified.append(entry)
        out[str(item.get("key", ""))] = {
            "impact": clean(item.get("impact")), "migration_cost": clean(item.get("migration_cost")),
            "recommendation": clean(item.get("recommendation")), "alternatives": verified}
    return out


def marker(key: str) -> str:
    return f"<!-- license-watch:{key} -->"


def render_issue(finding: dict, analysis: dict | None) -> tuple[str, str]:
    # Defensa en profundidad: ningún campo de texto llega a un issue sin pasar por una limpieza (el único `<!--` del
    # cuerpo es el marcador de arriba).
    def text(value):
        return clean_license(value) if value is not None else None

    name, used, latest = text(finding["name"]), text(finding.get("used_license")), text(finding.get("latest_license"))
    title = f"Licencia: {name} ({used or '?'} → {latest or '?'})"[:120]
    lines = [marker(finding["key"]), "",
             f"**Dependencia:** `{text(finding['ecosystem'])}` · `{name}`", f"**Motivo:** {text(finding['reason'])}", "",
             "| | Versión | Licencia | Categoría (05 §3.4.1) |", "|---|---|---|---|",
             f"| En uso | {text(finding.get('used_version')) or '—'} | {used if used is not None else '—'} | {text(finding.get('used_category')) or '—'} |",
             f"| Última publicada | {text(finding.get('latest_version')) or '—'} | {latest if latest is not None else '—'} | {text(finding.get('latest_category')) or '—'} |",
             "", "_Los datos de la tabla salen del registro público, no del agente de IA._", "", "### Análisis (IA)", ""]
    if analysis:
        lines += [f"**Impacto.** {clean(analysis['impact']) or '—'}", "",
                  f"**Costo aproximado de migrar.** {clean(analysis['migration_cost']) or '—'}", "",
                  f"**Recomendación.** {clean(analysis['recommendation']) or '—'}", ""]
        if analysis["alternatives"]:
            lines += ["**Alternativas** (la licencia la confirmó el script contra el registro):", "",
                      "| Paquete | Versión | Licencia | Categoría | Por qué |", "|---|---|---|---|---|"]
            for alt in analysis["alternatives"]:
                lines.append(f"| `{text(alt['ecosystem'])}` · `{text(alt['name'])}` | {text(alt.get('version')) or '—'} | {text(alt.get('license')) or '—'} | {text(alt['category'])} | {clean(alt['reason'], 300, inline=True) or '—'} |")
            lines.append("")
    else:
        lines += ["No hubo análisis de IA en esta ejecución (el agente falló o no devolvió resultado).", ""]
    lines += ["### Decisión del dueño", "",
              "- **Aceptar** la licencia nueva: ADR, y agregar la entrada a `.github/license-watch.accepted.json` (si no, se vuelve a marcar).",
              "- **Migrar**: abrir el PR de la alternativa elegida (el PR declara licencia SPDX y justificación, 05 §3.4.1).",
              "- Cerrar este issue sin más no vuelve a avisar de esta misma licencia.", "",
              "---", "_Generado por `license-watch.yml` (D52)._"]
    return title, "\n".join(lines)


def render(findings: list[dict], verified: dict, existing_bodies: list[str], outdir: pathlib.Path) -> list[dict]:
    outdir.mkdir(parents=True, exist_ok=True)
    index = []
    for number, finding in enumerate(findings, 1):
        if any(marker(finding["key"]) in (body or "") for body in existing_bodies):
            continue
        title, body = render_issue(finding, verified.get(finding["key"]))
        path = outdir / f"{number}.md"
        path.write_text(body, encoding="utf-8")
        index.append({"key": finding["key"], "title": title, "file": str(path)})
    (outdir / "index.json").write_text(json.dumps(index, ensure_ascii=False, indent=2), encoding="utf-8")
    return index


# --- CLI -----------------------------------------------------------------------------------------------------------

def main(argv: list[str] | None = None, registry=None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    sub = parser.add_subparsers(dest="command", required=True)
    scan = sub.add_parser("scan")
    scan.add_argument("--root", default=".")
    scan.add_argument("--accepted", default=".github/license-watch.accepted.json")
    scan.add_argument("--out", default="findings.json")
    check = sub.add_parser("verify")
    check.add_argument("--proposals", required=True)
    check.add_argument("--out", required=True)
    rend = sub.add_parser("render")
    rend.add_argument("--findings", required=True)
    rend.add_argument("--verified", required=True)
    rend.add_argument("--existing", required=True)
    rend.add_argument("--outdir", required=True)
    args = parser.parse_args(argv)
    registry = registry or Registry()

    if args.command == "scan":
        deps = collect(pathlib.Path(args.root))
        findings, unreachable = evaluate(deps, registry, load_accepted(pathlib.Path(args.accepted)))
        # Caída de un registro (la mitad o más de las dependencias de un ecosistema): el job falla y no crea nada; la
        # siguiente ejecución reintenta. Si fallan pocas, se avisa y se siguen revisando las demás.
        for eco in sorted({d["ecosystem"] for d in deps}):
            total = sum(1 for d in deps if d["ecosystem"] == eco)
            failed = sum(1 for d in unreachable if d["ecosystem"] == eco)
            if failed and failed * 2 >= total:
                print(f"::error::El registro de {eco} no respondió para {failed} de {total} dependencias: no se crean issues con datos que no se obtuvieron.")
                return 1
        for d in unreachable:
            print(f"::warning::No se pudo consultar {d['ecosystem']}/{re.sub(r'[^A-Za-z0-9._@/-]', '_', d['name'])}; se reintenta en la próxima ejecución.")
        pathlib.Path(args.out).write_text(json.dumps(findings, ensure_ascii=False, indent=2), encoding="utf-8")
        print(f"{len(deps)} dependencias directas revisadas, {len(findings)} hallazgos.")
        for finding in findings:
            print(f"- {finding['ecosystem']}/{finding['name']}: {finding['kind']} ({finding['used_license']} -> {finding['latest_license']})")
        if os.environ.get("GITHUB_OUTPUT"):
            with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as handle:
                handle.write(f"count={len(findings)}\n")
        return 0

    if args.command == "verify":
        try:
            proposals = json.loads(pathlib.Path(args.proposals).read_text(encoding="utf-8") or "{}")
        except (OSError, ValueError):
            proposals = {}
        pathlib.Path(args.out).write_text(json.dumps(verify_alternatives(proposals, registry), ensure_ascii=False, indent=2), encoding="utf-8")
        return 0

    findings = json.loads(pathlib.Path(args.findings).read_text(encoding="utf-8"))
    verified = json.loads(pathlib.Path(args.verified).read_text(encoding="utf-8") or "{}")
    existing = [item.get("body", "") for item in json.loads(pathlib.Path(args.existing).read_text(encoding="utf-8") or "[]")]
    index = render(findings, verified, existing, pathlib.Path(args.outdir))
    print(f"{len(index)} issues por crear ({len(findings) - len(index)} ya tenían uno).")
    return 0


if __name__ == "__main__":
    sys.exit(main())

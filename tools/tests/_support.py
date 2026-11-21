"""Ayudas comunes de las autopruebas de tools/ (solo biblioteca estándar).

Cada prueba trabaja en un directorio temporal propio; ninguna escribe en el repositorio ni usa la red.
"""
from __future__ import annotations

import importlib.machinery
import importlib.util
import json
import os
import subprocess
import sys
import tempfile
import textwrap
import unittest
from pathlib import Path

sys.dont_write_bytecode = True

TESTS_DIR = Path(__file__).resolve().parent
TOOLS_DIR = TESTS_DIR.parent
REPO_ROOT = TOOLS_DIR.parent

if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))


def load_tool(filename: str):
    """Importa una herramienta de tools/ (también la que no tiene extensión) como módulo."""
    path = TOOLS_DIR / filename
    module_name = "tool_" + filename.replace("-", "_").replace(".", "_")
    loader = importlib.machinery.SourceFileLoader(module_name, str(path))
    spec = importlib.util.spec_from_loader(module_name, loader)
    module = importlib.util.module_from_spec(spec)
    sys.modules[module_name] = module
    loader.exec_module(module)
    return module


def run_tool(filename: str, *args: str, cwd: Path | None = None) -> subprocess.CompletedProcess:
    """Ejecuta una herramienta como lo hace el CI: `python3 tools/<archivo> ...`."""
    env = {**os.environ, "PYTHONDONTWRITEBYTECODE": "1", "PYTHONIOENCODING": "utf-8"}
    return subprocess.run(
        [sys.executable, str(TOOLS_DIR / filename), *args],
        capture_output=True, text=True, encoding="utf-8", cwd=str(cwd) if cwd else None, env=env, timeout=120,
    )


def write(root: Path, relative: str, content: str = "") -> Path:
    path = root / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(textwrap.dedent(content).lstrip("\n"), encoding="utf-8")
    return path


class TempRepoTestCase(unittest.TestCase):
    """Base: cada prueba recibe un repositorio temporal vacío en self.root."""

    def setUp(self) -> None:
        self._tmp = tempfile.TemporaryDirectory(prefix="jornada-tools-")
        self.addCleanup(self._tmp.cleanup)
        self.root = Path(self._tmp.name).resolve()

    def out(self, proc: subprocess.CompletedProcess) -> str:
        return proc.stdout + proc.stderr

    def assertExit(self, proc: subprocess.CompletedProcess, code: int) -> None:
        self.assertEqual(proc.returncode, code, msg=f"salida inesperada:\n{proc.stdout}\n{proc.stderr}")


# --------------------------------------------------------------------------------------------
# Fixtures de documentos normativos (formato mínimo equivalente al de 02 y 08)
# --------------------------------------------------------------------------------------------

REQUIREMENTS_DOC = """
# 02 — Visión y requisitos

## 8. Requisitos funcionales

### 8.1 MAR — Marcaje

#### RF-MAR-005 · Idempotencia y prevención de duplicados
`MVP` · Traza: NRM-001
- **Historia:** Como trabajador quiero no duplicar marcajes.
- **Descripción:** Texto libre que menciona CA1 y CA2 sin ser un criterio.
- **CA1:** **Dado** un marcaje enviado dos veces, **entonces** se responde con el original.
- **CA2:** **Dado** una entrada hace 20 s, **entonces** no se crea marcaje.

#### RF-MAR-006 · Marcaje sin conexión
`MVP` (alternativa: `Fase 2`) · Traza: NRM-002
- **CA1:** **Dado** un trabajador sin conexión, **entonces** se guarda localmente.
- **CA2 (Fase 2):** **Dado** una firma de dispositivo, **entonces** se verifica.

### 8.2 VER — Verificación

#### RF-VER-099 · Verificación futura
`Fase 2` · Traza: -
- **CA1:** **Dado** algo, **entonces** pasa algo.
"""

CATALOG_DOC = """
# 08 — Privacidad y seguridad

### 5.1 Catálogo `PRV-###`

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prioridad |
|---|---|---|---|---|---|
| PRV-001 | Contrato de encargo previo | Ningún tenant captura datos sin DPA | Reg. 50 | D: tenant nuevo · C: invita trabajadores · E: 409 DpaNotAccepted | MVP |

### 5.2 Catálogo `SEC-###`

| ID | Título | Descripción | Fundamento | Criterio de aceptación | Prioridad |
|---|---|---|---|---|---|
| SEC-001 | Modelo de amenazas vivo | STRIDE revisado cada release | ASVS V1 | D: release mayor · C: checklist de salida · E: existe la revisión fechada | MVP |
| SEC-037 | Cero secretos | Secret scanning y push protection | ASVS V13 | D: commit con una cadena de conexión · C: push · E: lo bloquea el secret scanning | MVP |
| SEC-008 | Sello RFC 3161 | Sellado de la raíz diaria | RFC 3161 | D: tenant con NOM-151 · C: se ancla · E: se guarda la constancia | Fase 2 (interfaz en MVP) |
"""


def make_docs(root: Path) -> None:
    """Crea 02 y 08 mínimos bajo docs/normative/v0.4/specs/."""
    write(root, "docs/normative/v0.4/specs/02-vision-y-requisitos.md", REQUIREMENTS_DOC)
    write(root, "docs/normative/v0.4/specs/08-privacidad-y-seguridad.md", CATALOG_DOC)


REGISTRY_HEADER = "# registro de prueba\n"


def set_registry(root: Path, kind: str, *entries: str) -> None:
    name = "implemented-rf.txt" if kind == "rf" else "implemented-sec.txt"
    write(root, f"tools/gates/{name}", REGISTRY_HEADER + "".join(f"{e}\n" for e in entries))


# --------------------------------------------------------------------------------------------
# Fixtures de .NET (project.assets.json y caché de NuGet)
# --------------------------------------------------------------------------------------------

def write_assets(project_dir: Path, cache: Path, libraries: dict[str, str | None], *, direct: list[str] | None = None,
                 dependencies: dict[str, list[str]] | None = None, extra_project_libs: list[str] | None = None,
                 assets_dir: Path | None = None, project_path: Path | None = None,
                 extra_tfm_dependencies: dict[str, list[str]] | None = None) -> None:
    """Escribe obj/project.assets.json (o en assets_dir, p. ej. artifacts/obj/<Proyecto> con UseArtifactsOutput).
    libraries: 'Nombre/Versión' → ruta relativa (o None = minúsculas)."""
    libs: dict[str, dict] = {}
    for key, path in libraries.items():
        name, _, version = key.partition("/")
        libs[key] = {"type": "package", "path": path or f"{name.lower()}/{version.lower()}"}
    for key in extra_project_libs or []:
        libs[key] = {"type": "project", "path": "../x/x.csproj"}
    targets = {"net10.0": {
        key: {"type": "package", "dependencies": {d: "[1.0.0, )" for d in (dependencies or {}).get(key, [])}}
        for key in libraries
    }}
    if extra_tfm_dependencies is not None:  # segundo marco de destino (proyecto multi-target) con su propio grafo
        targets["net9.0"] = {
            key: {"type": "package", "dependencies": {d: "[1.0.0, )" for d in extra_tfm_dependencies.get(key, [])}}
            for key in libraries
        }
    data = {
        "version": 3,
        "targets": targets,
        "libraries": libs,
        "projectFileDependencyGroups": {"net10.0": [f"{d} >= 1.0.0" for d in (direct or [])]},
        "packageFolders": {str(cache) + os.sep: {}},
    }
    if project_path is not None:
        data["project"] = {"restore": {"projectPath": str(project_path)}}
    obj = assets_dir if assets_dir is not None else project_dir / "obj"
    obj.mkdir(parents=True, exist_ok=True)
    (obj / "project.assets.json").write_text(json.dumps(data, indent=2), encoding="utf-8")


def write_nuspec(cache: Path, name: str, version: str, *, license_xml: str = "", url: str | None = None,
                 files: dict[str, str] | None = None) -> None:
    package_dir = cache / name.lower() / version.lower()
    package_dir.mkdir(parents=True, exist_ok=True)
    url_xml = f"<licenseUrl>{url}</licenseUrl>" if url else ""
    (package_dir / f"{name.lower()}.nuspec").write_text(
        '<?xml version="1.0" encoding="utf-8"?>\n'
        '<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd"><metadata>'
        f"<id>{name}</id><version>{version}</version>{license_xml}{url_xml}</metadata></package>",
        encoding="utf-8",
    )
    for rel_path, content in (files or {}).items():
        (package_dir / rel_path).write_text(content, encoding="utf-8")


MIT_TEXT = (
    "MIT License\n\nPermission is hereby granted, free of charge, to any person obtaining a copy of this software\n"
    'and associated documentation files (the "Software"), to deal in the Software without restriction.\n'
    'THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.\n'
)
GPL_TEXT = "GNU GENERAL PUBLIC LICENSE\nVersion 3, 29 June 2007\n"

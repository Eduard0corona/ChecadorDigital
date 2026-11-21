"""Utilidades compartidas por las herramientas y gates de CI de Checador Digital.

Solo biblioteca estándar de Python (3.10 o superior). No es una herramienta que se ejecute sola:
la importan check_rf_tests.py, check_sec_tests.py, check_banned_packages.py.

Contenido:
  - ToolError: error que impide verificar. Las herramientas fallan cerradas (código de salida 1).
  - Recorrido de archivos con directorios ignorados (node_modules, bin, obj, .git, ...).
  - Lectura de los registros de IDs implementados (tools/gates/implemented-*.txt).
  - Detección de pruebas nombradas (xUnit en .cs; Vitest/Playwright en .ts/.tsx) sin contar
    pruebas comentadas ni omitidas (Skip, skip, todo, fixme).
"""
from __future__ import annotations

import os
import re
import sys
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Iterator, Sequence

EXIT_OK = 0
EXIT_FINDINGS = 1

TOOLS_DIR = Path(__file__).resolve().parent
DEFAULT_ROOT = TOOLS_DIR.parent

BLOCK_ID_RE = re.compile(r"BLK-F[0-4]-\d{3}")

# Directorios que nunca contienen fuentes propias del repositorio.
COMMON_SKIP_DIRS = frozenset({
    "node_modules", "bin", "obj", ".git", ".vs", ".pnpm-store", "__pycache__",
})
# Además, para la búsqueda de pruebas: salidas de compilación y de cobertura.
TEST_SCAN_SKIP_DIRS = COMMON_SKIP_DIRS | frozenset({"dist", "build", ".expo", "coverage", "TestResults"})


class ToolError(Exception):
    """Error que impide verificar. La herramienta falla cerrada: mensaje en español y salida 1."""


def setup_stdio() -> None:
    """Fuerza UTF-8 en la salida estándar para que los mensajes en español no dependan de la configuración regional."""
    for stream in (sys.stdout, sys.stderr):
        reconfigure = getattr(stream, "reconfigure", None)
        if reconfigure is not None:
            try:
                reconfigure(encoding="utf-8", errors="replace")
            except (ValueError, OSError):
                pass


def resolve_root(value: str | None) -> Path:
    """Devuelve la raíz del repositorio: --root o, por defecto, la carpeta que contiene tools/."""
    root = Path(value).resolve() if value else DEFAULT_ROOT
    if not root.is_dir():
        raise ToolError(f"La raíz indicada no existe o no es un directorio: {root}")
    return root


def rel(path: Path, root: Path) -> str:
    """Ruta relativa en formato POSIX para los mensajes (o la ruta completa si queda fuera de la raíz)."""
    try:
        return path.resolve().relative_to(root.resolve()).as_posix()
    except ValueError:
        return path.as_posix()


def read_text(path: Path) -> str:
    """Lee texto UTF-8 (con o sin BOM). Los bytes inválidos se sustituyen; nunca falla por codificación."""
    return path.read_text(encoding="utf-8-sig", errors="replace")


def line_of(text: str, index: int) -> int:
    """Número de línea (base 1) de la posición `index` dentro de `text`."""
    return text.count("\n", 0, index) + 1


def walk_files(
    root: Path,
    *,
    skip_dirs: Iterable[str] = COMMON_SKIP_DIRS,
    skip_rel_prefixes: Sequence[str] = (),
    suffixes: Iterable[str] | None = None,
    names: Iterable[str] | None = None,
) -> Iterator[Path]:
    """Recorre `root` en orden determinista sin seguir enlaces simbólicos.

    skip_dirs: nombres de directorio que se podan en cualquier nivel.
    skip_rel_prefixes: prefijos de ruta relativa (POSIX) que se podan, p. ej. "docs/normative".
    suffixes / names: si se indican, solo se devuelven los archivos con esa extensión o ese nombre exacto.
    """
    skip = set(skip_dirs)
    suffix_set = {s.lower() for s in suffixes} if suffixes is not None else None
    name_set = set(names) if names is not None else None
    prefixes = tuple(p.strip("/") for p in skip_rel_prefixes)
    root = root.resolve()
    for current, dirs, files in os.walk(root, followlinks=False):
        current_path = Path(current)
        rel_dir = current_path.relative_to(root).as_posix()
        rel_dir = "" if rel_dir == "." else rel_dir
        kept = []
        for d in sorted(dirs):
            if d in skip:
                continue
            rel_child = f"{rel_dir}/{d}" if rel_dir else d
            if any(rel_child == p or rel_child.startswith(p + "/") for p in prefixes):
                continue
            kept.append(d)
        dirs[:] = kept
        for f in sorted(files):
            if name_set is not None or suffix_set is not None:
                wanted = (name_set is not None and f in name_set) or (
                    suffix_set is not None and Path(f).suffix.lower() in suffix_set
                )
                if not wanted:
                    continue
            full = current_path / f
            if full.is_symlink():
                continue
            yield full


# --------------------------------------------------------------------------------------------
# Proyectos .NET del repositorio
# --------------------------------------------------------------------------------------------

DOTNET_PROJECT_SUFFIXES = (".csproj", ".fsproj", ".vbproj")
SOLUTION_SUFFIXES = (".slnx", ".sln")
DIRECTORY_FILES = ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props")

_SLN_PROJECT_RE = re.compile(r'^\s*Project\("\{[^}]*\}"\)\s*=\s*"[^"]*"\s*,\s*"(?P<path>[^"]+)"', re.MULTILINE)
_PROJECT_REFERENCE_RE = re.compile(
    r"<ProjectReference\b(?:\"[^\"]*\"|'[^']*'|[^>\"'])*?\bInclude\s*=\s*(?P<q>[\"'])(?P<path>.*?)(?P=q)",
    re.IGNORECASE | re.DOTALL,
)


def _inside(path: Path, root: Path) -> bool:
    try:
        path.resolve().relative_to(root.resolve())
    except ValueError:
        return False
    return True


def _solution_projects(solution: Path, root: Path) -> list[Path]:
    """Proyectos listados en un .slnx (XML) o .sln (texto). Una ruta que no existe o sale del repo es un error."""
    text = read_text(solution)
    raw_paths: list[str] = []
    if solution.suffix.lower() == ".slnx":
        try:
            tree = ET.fromstring(text)
        except ET.ParseError as exc:
            raise ToolError(f"{rel(solution, root)}: XML inválido ({exc}); no se pueden enumerar sus proyectos.") from exc
        for element in tree.iter():
            if element.tag.rsplit("}", 1)[-1] == "Project" and element.get("Path"):
                raw_paths.append(element.get("Path", ""))
    else:
        raw_paths = [m.group("path") for m in _SLN_PROJECT_RE.finditer(text)]
    projects: list[Path] = []
    for raw in raw_paths:
        if raw.strip().lower().endswith(DOTNET_PROJECT_SUFFIXES):
            candidate = (solution.parent / raw.strip().replace("\\", "/")).resolve()
            if not _inside(candidate, root):
                raise ToolError(f"{rel(solution, root)}: el proyecto '{raw}' queda fuera del repositorio.")
            if not candidate.is_file():
                raise ToolError(f"{rel(solution, root)}: el proyecto '{raw}' no existe; `dotnet restore` fallaría.")
            projects.append(candidate)
    return projects


def discover_dotnet_projects(root: Path) -> list[Path]:
    """Proyectos .NET que el CI puede compilar, sin dejar puntos ciegos.

    Une (1) los *.csproj/*.fsproj/*.vbproj encontrados al recorrer el repositorio (sin node_modules, bin, obj ni .git),
    (2) todo proyecto listado en un .slnx/.sln, aunque viva en una carpeta ignorada (p. ej. docs/normative), y
    (3) los proyectos alcanzables por <ProjectReference Include="..."> desde los anteriores. Un proyecto de la
    solución escondido en una carpeta ignorada se revisa igual: el recorrido por nombre de carpeta no es una barrera.
    """
    root = root.resolve()
    found: dict[str, Path] = {}

    def add(path: Path) -> bool:
        key = str(path.resolve())
        if key in found:
            return False
        found[key] = path.resolve()
        return True

    for path in walk_files(root, suffixes=DOTNET_PROJECT_SUFFIXES):
        add(path)
    for solution in walk_files(root, suffixes=SOLUTION_SUFFIXES):
        for project in _solution_projects(solution, root):
            add(project)
    pending = list(found.values())
    while pending:
        project = pending.pop()
        clean = re.sub(r"<!--.*?-->", " ", read_text(project), flags=re.DOTALL)
        for match in _PROJECT_REFERENCE_RE.finditer(clean):
            raw = match.group("path").strip()
            if not raw or "$(" in raw or not raw.lower().endswith(DOTNET_PROJECT_SUFFIXES):
                continue
            target = (project.parent / raw.replace("\\", "/")).resolve()
            if _inside(target, root) and target.is_file() and add(target):
                pending.append(target)
    return sorted(found.values(), key=lambda p: p.as_posix())


def directory_files_for(projects: Iterable[Path], root: Path) -> list[Path]:
    """Directory.Build.props/targets y Directory.Packages.props de las carpetas ancestro de cada proyecto (hasta la raíz)."""
    root = root.resolve()
    result: dict[str, Path] = {}
    for project in projects:
        folder = project.resolve().parent
        while _inside(folder, root):
            for name in DIRECTORY_FILES:
                candidate = folder / name
                if candidate.is_file():
                    result[str(candidate)] = candidate
            if folder == root:
                break
            folder = folder.parent
    return sorted(result.values(), key=lambda p: p.as_posix())


# --------------------------------------------------------------------------------------------
# Registros de IDs implementados (tools/gates/implemented-rf.txt e implemented-sec.txt)
# --------------------------------------------------------------------------------------------

@dataclass(frozen=True)
class RegistryEntry:
    id: str
    block: str | None
    line: int


def read_registry(path: Path, root: Path, id_re: re.Pattern[str], what: str) -> tuple[list[RegistryEntry], list[str]]:
    """Lee un registro: una entrada por línea `ID [BLK-F#-###]`; `#` inicia un comentario.

    Devuelve (entradas válidas, problemas). Los problemas incluyen archivo:línea. Si el archivo no existe
    lanza ToolError: el registro está versionado en el repositorio y su ausencia es un error, no un registro vacío.
    """
    if not path.is_file():
        raise ToolError(
            f"No existe el registro de {what}: {rel(path, root)}. "
            "Debe estar versionado en el repositorio (ver tools/README.md); créalo con solo el encabezado si aún no hay entradas."
        )
    entries: list[RegistryEntry] = []
    problems: list[str] = []
    seen: dict[str, int] = {}
    for number, raw in enumerate(read_text(path).splitlines(), 1):
        content = raw.split("#", 1)[0].strip()
        if not content:
            continue
        parts = content.split()
        where = f"{rel(path, root)}:{number}"
        if not id_re.fullmatch(parts[0]):
            problems.append(f"{where}: ID '{parts[0]}' con formato inválido para {what} (se espera {id_re.pattern}).")
            continue
        block = None
        if len(parts) > 2 or (len(parts) == 2 and not BLOCK_ID_RE.fullmatch(parts[1])):
            problems.append(
                f"{where}: formato inválido '{content}'. Se espera 'ID' o 'ID BLK-F#-###' "
                "(por ejemplo 'RF-MAR-005 BLK-F1-006'); los comentarios van después de '#'."
            )
            continue
        if len(parts) == 2:
            block = parts[1]
        if parts[0] in seen:
            problems.append(f"{where}: {parts[0]} duplicado (ya declarado en la línea {seen[parts[0]]}).")
            continue
        seen[parts[0]] = number
        entries.append(RegistryEntry(parts[0], block, number))
    return entries, problems


# --------------------------------------------------------------------------------------------
# Detección de pruebas nombradas
# --------------------------------------------------------------------------------------------

def strip_comments(text: str, *, csharp: bool) -> str:
    """Sustituye los comentarios por espacios (conserva saltos de línea y posiciones).

    Respeta cadenas y caracteres: C# ("..." , @"...", \"\"\"...\"\"\", '.'), TypeScript ('...', "...", `...`).
    Una cadena corriente no cruza el salto de línea (recuperación de errores ante expresiones regulares).
    """
    out: list[str] = []
    i = 0
    n = len(text)
    while i < n:
        c = text[i]
        nxt = text[i + 1] if i + 1 < n else ""
        if c == "/" and nxt == "/":
            j = text.find("\n", i)
            j = n if j < 0 else j
            out.append(" " * (j - i))
            i = j
        elif c == "/" and nxt == "*":
            j = text.find("*/", i + 2)
            j = n if j < 0 else j + 2
            out.append(re.sub(r"[^\n]", " ", text[i:j]))
            i = j
        elif c == '"':
            j = _skip_double_quoted(text, i, csharp=csharp)
            out.append(text[i:j])
            i = j
        elif c == "'":
            j = _skip_single_quoted(text, i)
            out.append(text[i:j])
            i = j
        elif c == "`" and not csharp:
            j = i + 1
            while j < n and text[j] != "`":
                j += 2 if text[j] == "\\" else 1
            j = min(j + 1, n)
            out.append(text[i:j])
            i = j
        else:
            out.append(c)
            i += 1
    return "".join(out)


def _skip_double_quoted(text: str, i: int, *, csharp: bool) -> int:
    n = len(text)
    if csharp and text.startswith('"""', i):  # cadena sin procesar de C# 11
        run = 3
        while i + run < n and text[i + run] == '"':
            run += 1
        end = text.find('"' * run, i + run)
        return n if end < 0 else end + run
    verbatim = csharp and i > 0 and text[i - 1] == "@"
    j = i + 1
    while j < n:
        ch = text[j]
        if verbatim:
            if ch == '"':
                if j + 1 < n and text[j + 1] == '"':
                    j += 2
                    continue
                return j + 1
        else:
            if ch == "\\":
                j += 2
                continue
            if ch == '"':
                return j + 1
            if ch == "\n":
                return j
        j += 1
    return n


def _skip_single_quoted(text: str, i: int) -> int:
    n = len(text)
    j = i + 1
    while j < n:
        ch = text[j]
        if ch == "\\":
            j += 2
            continue
        if ch == "'":
            return j + 1
        if ch == "\n":
            return j
        j += 1
    return n


@dataclass(frozen=True)
class TestDecl:
    """Una prueba nombrada encontrada en el código."""
    name: str
    path: str
    line: int
    skipped: bool


_CS_TEST_ATTR = re.compile(r"[\[,]\s*(?:[\w:]+\.)*[A-Za-z_]*(?:Fact|Theory)(?:Attribute)?\b")
_CS_METHOD_AFTER = re.compile(r"(?:Task|ValueTask|void)(?:<[^>\n]*>)?\s+(?P<m>[A-Za-z_]\w*)\s*\(")
_CS_SKIP_ARG = re.compile(r"\bSkip\s*=|\bExplicit\s*=\s*true\b")

# skipIf/runIf son condicionales: pueden omitir la prueba en el CI (p. ej. `skipIf(process.env.CI)`), que no falla si se
# omite; por eso cuentan como omitidas (falla cerrado) y no como evidencia de un CA.
_TS_MODIFIERS_SKIP = frozenset({"skip", "todo", "fixme", "fails", "failing", "skipIf", "runIf"})
# Llamadas con forma `test.<x>(...)` que NO son una prueba: grupos, pasos y ganchos de Playwright/Vitest (un título
# `RF_..._CAn` en ellos no ejecuta nada por sí solo, igual que `describe(...)`).
_TS_NOT_A_TEST = frozenset({"describe", "step", "extend", "use", "beforeEach", "afterEach", "beforeAll", "afterAll"})
# Los espacios entre tokens se acotan ({0,64}): sin cota, `\\s*(?:<...>)?\\s*\\(` hace backtracking cuadrático con un
# archivo adversario (un `it` seguido de ~1 MB de espacios).
_TS_CALL = re.compile(
    r"(?<![\w.$])(?P<callee>(?:it|test|xit|xtest|fit|ftest)(?:\s{0,64}\.\s{0,64}[A-Za-z]+){0,8})"
    r"\s{0,64}(?:<[^>()]{0,200}>)?\s{0,64}\(\s{0,64}(?P<q>['\"`])"
)
_TS_EACH = re.compile(
    r"(?<![\w.$])(?P<callee>(?:it|test)(?:\s{0,64}\.\s{0,64}[A-Za-z]+){0,8}?\s{0,64}\.\s{0,64}(?:each|skipIf|runIf))\s{0,64}(?=[(`])"
)
_TS_EACH_TAIL = re.compile(r"\s{0,64}\(\s{0,64}(?P<q>['\"`])")

# Ventanas máximas de análisis. Un atributo con argumentos más largos cuenta como prueba omitida (falla cerrado) y un archivo con nombres de
# prueba y más de MAX_TEST_FILE_BYTES se rechaza con ToolError: el gate falla cerrado y su costo sigue siendo lineal.
MAX_ATTRIBUTE_ARGS = 16384
MAX_UNCLOSED_ATTRIBUTE = 1024
MAX_TS_TITLE = 4096
# Objeto de opciones tras el título (Vitest: test('título', { skip: true }, fn)). Ventana acotada: sin cierre dentro de
# ella, la prueba cuenta como omitida (falla cerrado), igual que un atributo de C# demasiado largo.
MAX_TS_OPTIONS = 4096
# Clave calculada (`{ ['skip']: true }`), accesor (`{ get skip() { … } }`) o método abreviado en el objeto de opciones:
# no verificable.
_TS_OPTIONS_UNVERIFIABLE_KEY = re.compile(
    r"[{,]\s*\[|[{,]\s*(?:get|set)\s+[\w$'\"\[]"
    # Método abreviado (`{ skip() { … } }`, `{ async skip() {} }`): una función es un valor verdadero, Vitest la omite.
    r"|[{,]\s*(?:async\s+)?\*?\s*['\"]?(?:skip|todo|fails)['\"]?\s*\("
)
# Inicio de la función de la prueba como segundo argumento: `async ...`, `function ...` o `ctx =>`. Un `(` solo cuenta
# si su `)` correspondiente va seguido de `=>` (ver _is_arrow_with_params): `(opciones)` no es una función.
_TS_TEST_FUNCTION = re.compile(r"(?:async\b|function\b|[A-Za-z_$][\w$]*\s*=>)")
# Clave skip/todo/fails del objeto (no un valor: `type: 'skip'` no cuenta). Cualquier valor salvo `false` literal, o la
# forma abreviada `{ skip }`, la omite.
_TS_OPTIONS_SKIP_KEY = re.compile(
    r"(?:^|[{,])\s*['\"]?(?:skip|todo|fails)['\"]?\s*(?::\s*(?P<value>[^,}]*?))?\s*(?=[,}]|$)"
)
MAX_TEST_FILE_BYTES = 1_048_576


def _paren_matches(text: str, *, csharp: bool) -> dict[int, int]:
    """Posición de cada '(' → índice posterior a su ')' (una sola pasada, O(n)).

    Ignora el contenido de cadenas ("...", '...' y, en TypeScript, `...`). Un '(' sin cierre no figura en el mapa.
    """
    matches: dict[int, int] = {}
    stack: list[int] = []
    i = 0
    n = len(text)
    while i < n:
        c = text[i]
        if c == '"':
            i = _skip_double_quoted(text, i, csharp=csharp)
            continue
        if c == "'":
            i = _skip_single_quoted(text, i)
            continue
        if c == "`" and not csharp:
            j = i + 1
            while j < n and text[j] != "`":
                j += 2 if text[j] == "\\" else 1
            i = min(j + 1, n)
            continue
        if c == "(":
            stack.append(i)
        elif c == ")" and stack:
            matches[stack.pop()] = i + 1
        i += 1
    return matches


def _csharp_decls(text: str, name_re: re.Pattern[str], parens: dict[int, int]) -> list[tuple[str, int, bool]]:
    """Pruebas xUnit: método con [Fact]/[Theory] cuyo nombre (o DisplayName) coincide con `name_re`."""
    found: list[tuple[str, int, bool]] = []
    for attr in _CS_TEST_ATTR.finditer(text):
        end = attr.end()
        args = ""
        k = end
        while k < len(text) and text[k] in " \t":
            k += 1
        oversized = False
        if k < len(text) and text[k] == "(":
            close = parens.get(k)
            end = close if close is not None else min(len(text), k + MAX_UNCLOSED_ATTRIBUTE)
            # Sin cierre o con argumentos demasiado largos no se confía en el análisis: la prueba se trata como omitida
            # (falla cerrado) y la búsqueda se acota para que el costo siga siendo lineal.
            oversized = close is None or close - k > MAX_ATTRIBUTE_ARGS
            args = text[k:min(end, k + MAX_ATTRIBUTE_ARGS)]  # sin cierre: solo MAX_UNCLOSED_ATTRIBUTE caracteres
        skipped = oversized or bool(_CS_SKIP_ARG.search(args))
        for m in name_re.finditer(args):  # DisplayName = "RF_..._CA1_..."
            found.append((m.group(0), line_of(text, k + m.start()), skipped))
        window = text[end:end + 800]
        method = _CS_METHOD_AFTER.search(window)
        if method:
            name_match = name_re.fullmatch(method.group("m"))
            if name_match:
                found.append((method.group("m"), line_of(text, end + method.start("m")), skipped))
    return found


def _ts_decls(text: str, name_re: re.Pattern[str], parens: dict[int, int]) -> list[tuple[str, int, bool]]:
    """Pruebas Vitest/Playwright: it()/test() con un título que contiene un nombre de `name_re`."""
    found: list[tuple[str, int, bool]] = []
    spans: list[tuple[str, int]] = []  # (callee, índice de la comilla de apertura del título)
    for m in _TS_CALL.finditer(text):
        spans.append((m.group("callee"), m.start("q")))
    for m in _TS_EACH.finditer(text):
        i = m.end()
        if i >= len(text):
            continue
        if text[i] == "`":
            j = text.find("`", i + 1)
            i = len(text) if j < 0 else j + 1
        else:
            i = parens.get(i, len(text))
        tail = _TS_EACH_TAIL.match(text, i)
        if tail:
            spans.append((m.group("callee"), tail.start("q")))
    for callee, qpos in spans:
        quote = text[qpos]
        j = qpos + 1
        limit = min(len(text), qpos + 1 + MAX_TS_TITLE)
        while j < limit and text[j] != quote:
            j += 2 if text[j] == "\\" else 1
        title = text[qpos + 1:min(j, limit)]
        words = [w.strip() for w in re.split(r"\.", re.sub(r"\s+", "", callee))]
        if any(w in _TS_NOT_A_TEST for w in words[1:]):
            continue
        skipped = (words[0].startswith("x") or any(w in _TS_MODIFIERS_SKIP for w in words[1:])
                   or j >= limit or _ts_options_skip(text, j + 1))
        for nm in name_re.finditer(title):
            found.append((nm.group(0), line_of(text, qpos + 1 + nm.start()), skipped))
    return found


def _skip_spaces(text: str, i: int) -> int:
    """Salta espacios sin cota (los comentarios ya llegan convertidos en espacios); lineal y anclado en `i`."""
    while i < len(text) and text[i].isspace():
        i += 1
    return i


def _is_arrow_with_params(text: str, i: int) -> bool:
    """True si el `(` en `i` abre los parámetros de una flecha: su `)` correspondiente va seguido de `=>`."""
    limit = min(len(text), i + MAX_TS_OPTIONS)
    depth = 0
    quote = ""
    while i < limit:
        char = text[i]
        if quote:
            if char == "\\":
                i += 2
                continue
            if char == quote:
                quote = ""
        elif char in "'\"`":
            quote = char
        elif char == "(":
            depth += 1
        elif char == ")":
            depth -= 1
            if depth == 0:
                after = _skip_spaces(text, i + 1)
                if text.startswith("=>", after):
                    return True
                # Tipo de retorno de TypeScript: `(): void =>`, `({ page }): Promise<void> =>`.
                return after < len(text) and text[after] == ":" and _return_type_then_arrow(text, after + 1, limit)
        i += 1
    return False


def _return_type_then_arrow(text: str, i: int, limit: int) -> bool:
    """True si desde `i` hay una anotación de tipo seguida de `=>` en profundidad 0 (antes de una `,` o `)` sueltas)."""
    depth = 0
    quote = ""
    while i < limit:
        char = text[i]
        if quote:
            if char == "\\":
                i += 2
                continue
            if char == quote:
                quote = ""
        elif char in "'\"`":
            quote = char
        elif char in "([{":
            depth += 1
        elif char in ")]}":
            if depth == 0:
                return False
            depth -= 1
        elif depth == 0 and text.startswith("=>", i):
            return True
        elif depth == 0 and char == ",":
            return False
        i += 1
    return False


def _skip_generic_params(text: str, i: int) -> int:
    """Índice tras los parámetros genéricos `<…>` que empiezan en `i` (o -1 si no cierran en la ventana)."""
    limit = min(len(text), i + MAX_TS_OPTIONS)
    depth = 0
    while i < limit:
        if text[i] == "<":
            depth += 1
        elif text[i] == ">":
            depth -= 1
            if depth == 0:
                return i + 1
        i += 1
    return -1


def _ts_options_skip(text: str, after_title: int) -> bool:
    """True si lo que sigue al título omite la prueba o no se puede verificar (falla cerrado).

    - `test('t')` sin función: Vitest la trata como pendiente (todo).
    - Un título que sigue tras la comilla (`'RF_…' + x`, `'RF_…' as string`): no verificable, omitida.
    - `test('t', fn)`: activa.
    - `test('t', { ... }, fn)`: omitida si el objeto tiene skip/todo/fails distinto de `false`, si usa spread
      (`{ ...opts }`) o si no cierra dentro de la ventana.
    - Cualquier otro segundo argumento (una variable `opts`, una llamada `opciones()`): omitida, porque puede llevar
      skip/todo/fails que este análisis textual no ve.
    """
    i = _skip_spaces(text, after_title)
    if i >= len(text) or text[i] == ")":
        return True  # sin función: pendiente (o sin cierre)
    if text[i] != ",":
        return True  # el título sigue (`'RF_…' + x`, `'RF_…' as string`): no se puede verificar, falla cerrado
    i = _skip_spaces(text, i + 1)
    if i >= len(text):
        return True
    if text[i] == "<":  # flecha genérica: <T>(x: T) =>
        after_generics = _skip_generic_params(text, i)
        i = _skip_spaces(text, after_generics) if after_generics >= 0 else len(text)
        return not (i < len(text) and text[i] == "(" and _is_arrow_with_params(text, i))
    if text[i] == "(":
        return not _is_arrow_with_params(text, i)
    if text[i] != "{":
        return _TS_TEST_FUNCTION.match(text, i) is None
    start = i
    limit = min(len(text), start + MAX_TS_OPTIONS)
    depth = 0
    quote = ""
    while i < limit:
        char = text[i]
        if quote:
            if char == "\\":
                i += 2
                continue
            if char == quote:
                quote = ""
        elif char in "'\"`":
            quote = char
        elif char == "{":
            depth += 1
        elif char == "}":
            depth -= 1
            if depth == 0:
                body = text[start:i + 1]
                if "..." in body or _TS_OPTIONS_UNVERIFIABLE_KEY.search(body):
                    return True  # spread, clave calculada o accesor: las opciones reales no están escritas aquí
                return any((m.group("value") or "").strip() != "false" for m in _TS_OPTIONS_SKIP_KEY.finditer(body))
        i += 1
    return True  # sin cierre dentro de la ventana: falla cerrado


def find_test_declarations(text: str, suffix: str, name_re: re.Pattern[str]) -> list[tuple[str, int, bool]]:
    """Devuelve (nombre, línea, omitida) de las pruebas cuyo nombre coincide con `name_re`.

    Los comentarios se descartan antes de buscar; una prueba comentada no existe.
    """
    csharp = suffix.lower() == ".cs"
    clean = strip_comments(text, csharp=csharp)
    parens = _paren_matches(clean, csharp=csharp)
    raw = _csharp_decls(clean, name_re, parens) if csharp else _ts_decls(clean, name_re, parens)
    unique: dict[tuple[str, int], tuple[str, int, bool]] = {}
    for name, line, skipped in raw:
        unique[(name, line)] = (name, line, skipped)
    return sorted(unique.values(), key=lambda t: (t[1], t[0]))


def scan_tests(
    root: Path,
    name_re: re.Pattern[str],
    *,
    search_dirs: Sequence[str] = ("tests", "apps", "packages"),
    suffixes: Sequence[str] = (".cs", ".ts", ".tsx"),
) -> list[TestDecl]:
    """Busca pruebas nombradas bajo tests/**, apps/** y packages/** (por defecto) en archivos .cs, .ts y .tsx."""
    decls: list[TestDecl] = []
    for sub in search_dirs:
        base = root / sub
        if not base.is_dir():
            continue
        for path in walk_files(base, skip_dirs=TEST_SCAN_SKIP_DIRS, suffixes=suffixes):
            text = read_text(path)
            if not name_re.search(text):
                continue
            if len(text.encode("utf-8", errors="replace")) > MAX_TEST_FILE_BYTES:
                raise ToolError(
                    f"{rel(path, root)}: archivo de pruebas de más de {MAX_TEST_FILE_BYTES // 1024} KiB que menciona IDs de RF/SEC; "
                    "no se puede analizar de forma acotada. Divídelo en archivos más pequeños."
                )
            for name, line, skipped in find_test_declarations(text, path.suffix, name_re):
                decls.append(TestDecl(name, rel(path, root), line, skipped))
    return decls

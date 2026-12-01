#!/usr/bin/env python3
"""Gate expand/contract de las migraciones de EF Core (BLK-F0-009; ADR-016 punto 5; 06 §9.1; 11 §5.5 punto 3).

Las migraciones corren antes del *swap* (05 §18.4): mientras se aplican y hasta el *swap*, el código N-1 sigue en línea
contra el esquema N. Por eso toda migración nueva es aditiva, y los borrados van en una versión posterior. Este gate
revisa el método Up() de cada migración que el PR agrega (nunca Down(), que deshace) y marca:
  - DropColumn, DropTable, DropSchema y DropSequence: el código N-1 todavía lee o escribe lo borrado;
  - RenameColumn, RenameTable y RenameSequence: el código N-1 usa el nombre anterior;
  - AlterColumn que cambia el tipo (CLR, tipo de columna, longitud, precisión, escala, unicode, longitud fija o
    rowversion). Solo pasa ensanchar varchar, nvarchar o varbinary (nvarchar(100) → nvarchar(200) o (max)), porque lo que
    escribe el código N-1 sigue cabiendo;
  - AlterColumn que vuelve NOT NULL una columna que admitía nulos, con o sin valor por defecto: EF escribe todas las
    columnas que mapea, así que el código N-1 manda NULL explícito y el valor por defecto no aplica;
  - AddColumn NOT NULL sin valor por defecto (defaultValue, defaultValueSql, computedColumnSql, rowVersion o identidad):
    el INSERT del código N-1 no conoce la columna y falla;
  - Sql(...) con DDL destructivo (DROP de tabla, columna, esquema, secuencia, vista, función, procedimiento, tipo o
    sinónimo; ALTER COLUMN; sp_rename). Para redefinir una vista o una función se usa CREATE OR ALTER. Un Sql(...) cuyo
    argumento no es un literal no se puede revisar y también se marca.
Además, una migración que ya está en la base no se edita, no se borra y no se renombra: el esquema se corrige hacia
adelante (06 §9.1, sin *rollback* de esquema). Esto aplica a su `.cs` y a su `.Designer.cs`; el *snapshot* del modelo
cambia con cada migración y no se revisa.

PR "contract" (11 §5.5): un borrado legítimo va en un PR separado y posterior al que dejó de usar lo que se borra. La
migración lo declara con una línea de comentario:
    // expand-contract: contract after <MigrationId>: <motivo>
<MigrationId> (p. ej. 20261201171012_InitialRoleAssignment) es una migración de la misma carpeta Migrations que ya está
en la base y es anterior a la que declara el contract. Por lo general es la migración en la que la columna o la tabla
dejaron de usarse. El motivo es obligatorio. Las operaciones de una migración contract válida se informan como AVISO y
no fallan. Una declaración inválida sí falla.

Uso:
  python3 tools/check_expand_contract.py --base <sha> --head <sha> [--root DIR]
  Revisa lo que cambió entre la base común de ambos y --head (git diff base...head). Requiere los dos commits en el clon
  (en GitHub Actions: actions/checkout con fetch-depth: 0).
Salida: 0 = sin hallazgos; 1 = hay hallazgos o no se pudo verificar; 2 = uso incorrecto.
"""
from __future__ import annotations

import argparse
import re
import subprocess
import sys
from dataclasses import dataclass, field
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import EXIT_FINDINGS, EXIT_OK, ToolError, line_of, resolve_root, setup_stdio  # noqa: E402

# Una migración de EF Core: <carpeta>/Migrations/<14 dígitos>_<Nombre>.cs (y su .Designer.cs).
MIGRATION_PATH_RE = re.compile(r"^(?P<dir>(?:.+/)?Migrations)/(?P<id>\d{14}_[A-Za-z0-9_]+)(?P<designer>\.Designer)?\.cs$")
MIGRATION_ID_RE = re.compile(r"^\d{14}_[A-Za-z0-9_]+$")
CONTRACT_RE = re.compile(r"^//\s*expand-contract:\s*contract\s+after\s+(?P<id>[^\s:]+)\s*:\s*(?P<reason>.*?)\s*$")
CONTRACT_PREFIX_RE = re.compile(r"^//\s*expand-contract\b")
REF_RE = re.compile(r"^[0-9A-Za-z][0-9A-Za-z._/@^~-]{0,199}$")
MIN_REASON_CHARS = 10

DROPS = ("DropColumn", "DropTable", "DropSchema", "DropSequence")
RENAMES = ("RenameColumn", "RenameTable", "RenameSequence")
CHECKED_CALLS = frozenset(DROPS + RENAMES + ("AlterColumn", "AddColumn", "Sql"))

# Los pares (nuevo, anterior) de AlterColumn que definen el tipo de la columna. La intercalación y el comentario no.
TYPE_PAIRS = (
    ("type", "oldType"),
    ("maxLength", "oldMaxLength"),
    ("precision", "oldPrecision"),
    ("scale", "oldScale"),
    ("unicode", "oldUnicode"),
    ("fixedLength", "oldFixedLength"),
    ("rowVersion", "oldRowVersion"),
)
WIDENABLE_TYPE_RE = re.compile(r"^(?P<base>n?varchar|varbinary)\((?P<length>\d+|max)\)$", re.IGNORECASE)

DESTRUCTIVE_SQL = (
    (re.compile(r"\bDROP\s+(?:TABLE|COLUMN|SCHEMA|SEQUENCE|VIEW|FUNCTION|PROCEDURE|PROC|TYPE|SYNONYM)\b", re.IGNORECASE), "DROP"),
    (re.compile(r"\bALTER\s+COLUMN\b", re.IGNORECASE), "ALTER COLUMN"),
    (re.compile(r"\bsp_rename\b", re.IGNORECASE), "sp_rename"),
)

CLR_ALIASES = {
    "String": "string", "Int32": "int", "Int64": "long", "Int16": "short", "Byte": "byte", "Boolean": "bool",
    "Decimal": "decimal", "Double": "double", "Single": "float", "Object": "object", "Char": "char",
    "SByte": "sbyte", "UInt16": "ushort", "UInt32": "uint", "UInt64": "ulong",
}

HINT = (
    "Expand/contract (ADR-016 punto 5, 06 §9.1, 11 §5.5): las migraciones corren antes del swap y el código N-1 sigue "
    "en línea contra el esquema nuevo, así que cada migración es aditiva. Un borrado, un renombre, un cambio de tipo o un "
    "NOT NULL va en un PR contract separado y posterior, cuya migración lleva la línea "
    "`// expand-contract: contract after <MigrationId>: <motivo>`, con <MigrationId> una migración anterior de la misma "
    "carpeta que ya está en main (ver tools/README.md)."
)


# --------------------------------------------------------------------------------------------
# Lectura del C# de una migración
# --------------------------------------------------------------------------------------------

@dataclass(frozen=True)
class Token:
    kind: str  # "id", "str", "num" o "punct"
    text: str  # el texto en el fuente
    value: str  # el contenido de un literal de cadena; en otro caso, el texto
    pos: int  # posición en el fuente


def _string_end(source: str, start: int) -> tuple[int, str] | None:
    """Si en `start` empieza un literal de cadena de C#, devuelve (fin, contenido). Si no, None."""
    i = start
    while i < len(source) and source[i] in "$@":
        i += 1
    prefix = source[start:i]
    if i >= len(source) or source[i] != '"' or len(prefix) > 2 or (prefix.count("@") > 1):
        return None
    # Literal crudo (C# 11): tres o más comillas, sin escapes.
    quotes = 0
    while i + quotes < len(source) and source[i + quotes] == '"':
        quotes += 1
    if quotes >= 3 and "@" not in prefix:
        close = source.find('"' * quotes, i + quotes)
        if close < 0:
            return len(source), source[i + quotes:]
        return close + quotes, source[i + quotes:close]
    i += 1
    content: list[str] = []
    if "@" in prefix:
        # Literal literal (verbatim): "" es una comilla; sin escapes con barra.
        while i < len(source):
            if source[i] == '"':
                if i + 1 < len(source) and source[i + 1] == '"':
                    content.append('"')
                    i += 2
                    continue
                return i + 1, "".join(content)
            content.append(source[i])
            i += 1
        return len(source), "".join(content)
    while i < len(source):
        char = source[i]
        if char == "\\" and i + 1 < len(source):
            content.append(source[i:i + 2])
            i += 2
            continue
        if char == '"':
            return i + 1, "".join(content)
        if char == "\n":
            break
        content.append(char)
        i += 1
    return i, "".join(content)


def lex(source: str) -> tuple[list[Token], list[tuple[int, str]]]:
    """Separa el C# en tokens, sin comentarios. Devuelve los tokens y los comentarios de línea (posición, texto)."""
    tokens: list[Token] = []
    comments: list[tuple[int, str]] = []
    i = 0
    length = len(source)
    while i < length:
        char = source[i]
        if char.isspace():
            i += 1
            continue
        if source.startswith("//", i):
            end = source.find("\n", i)
            end = length if end < 0 else end
            comments.append((i, source[i:end].strip()))
            i = end
            continue
        if source.startswith("/*", i):
            end = source.find("*/", i + 2)
            i = length if end < 0 else end + 2
            continue
        if char in '$@"':
            literal = _string_end(source, i)
            if literal is not None:
                end, content = literal
                tokens.append(Token("str", source[i:end], content, i))
                i = end
                continue
        if char == "'":
            j = i + 1
            while j < length and source[j] != "'" and source[j] != "\n":
                j += 2 if source[j] == "\\" else 1
            tokens.append(Token("str", source[i:j + 1], source[i + 1:j], i))
            i = j + 1
            continue
        if char.isalpha() or char == "_" or (char == "@" and i + 1 < length and (source[i + 1].isalpha() or source[i + 1] == "_")):
            j = i + 1
            while j < length and (source[j].isalnum() or source[j] == "_"):
                j += 1
            text = source[i:j]
            tokens.append(Token("id", text, text.lstrip("@"), i))
            i = j
            continue
        if char.isdigit():
            j = i + 1
            while j < length and (source[j].isalnum() or source[j] in "._"):
                j += 1
            tokens.append(Token("num", source[i:j], source[i:j], i))
            i = j
            continue
        tokens.append(Token("punct", char, char, i))
        i += 1
    return tokens, comments


OPENERS = {"(": ")", "[": "]", "{": "}"}
CLOSERS = {")", "]", "}"}


def _matching(tokens: list[Token], start: int) -> int:
    """Índice del cierre que corresponde a la apertura en `start` (paréntesis, corchete o llave)."""
    depth = 0
    for index in range(start, len(tokens)):
        text = tokens[index].text if tokens[index].kind == "punct" else ""
        if text in OPENERS:
            depth += 1
        elif text in CLOSERS:
            depth -= 1
            if depth == 0:
                return index
    raise ToolError("paréntesis o llaves sin cerrar")


def _generic_end(tokens: list[Token], start: int) -> int:
    """Índice del `>` que cierra el genérico que abre en `start` (`<`)."""
    depth = 0
    for index in range(start, len(tokens)):
        text = tokens[index].text if tokens[index].kind == "punct" else ""
        if text == "<":
            depth += 1
        elif text == ">":
            depth -= 1
            if depth == 0:
                return index
        elif text in ("(", ")", "{", "}", ";"):
            break
    raise ToolError("argumento genérico sin cerrar")


@dataclass
class Call:
    method: str
    generic: str | None
    positional: list[list[Token]] = field(default_factory=list)
    named: dict[str, list[Token]] = field(default_factory=dict)
    pos: int = 0
    after: list[Token] = field(default_factory=list)  # los tokens que siguen al cierre (p. ej. .Annotation(...))


def _split_args(tokens: list[Token]) -> list[list[Token]]:
    args: list[list[Token]] = []
    current: list[Token] = []
    depth = 0
    for token in tokens:
        text = token.text if token.kind == "punct" else ""
        if text in OPENERS:
            depth += 1
        elif text in CLOSERS:
            depth -= 1
        if text == "," and depth == 0:
            args.append(current)
            current = []
            continue
        current.append(token)
    if current:
        args.append(current)
    return args


def find_up(tokens: list[Token]) -> tuple[str, list[Token]] | None:
    """El nombre del parámetro y el cuerpo de `void Up(MigrationBuilder <nombre>) { ... }`, o None."""
    for index in range(1, len(tokens) - 2):
        if (tokens[index].text == "Up" and tokens[index].kind == "id" and tokens[index - 1].text == "void"
                and tokens[index + 1].text == "("):
            close = _matching(tokens, index + 1)
            params = [token for token in tokens[index + 2:close] if token.kind == "id"]
            if len(params) != 2 or params[0].value != "MigrationBuilder":
                continue
            if close + 1 >= len(tokens) or tokens[close + 1].text != "{":
                return None
            end = _matching(tokens, close + 1)
            return params[1].value, tokens[close + 2:end]
    return None


def calls_in(body: list[Token], receiver: str) -> list[Call]:
    """Las llamadas `<receiver>.<Método>[<T>](...)` del cuerpo que revisa el gate."""
    calls: list[Call] = []
    index = 0
    while index < len(body) - 3:
        token = body[index]
        if not (token.kind == "id" and token.value == receiver and body[index + 1].text == "."
                and body[index + 2].kind == "id" and body[index + 2].value in CHECKED_CALLS):
            index += 1
            continue
        method = body[index + 2].value
        cursor = index + 3
        generic: str | None = None
        if cursor < len(body) and body[cursor].text == "<":
            end = _generic_end(body, cursor)
            generic = "".join(t.text for t in body[cursor + 1:end])
            cursor = end + 1
        if cursor >= len(body) or body[cursor].text != "(":
            index += 1
            continue
        close = _matching(body, cursor)
        call = Call(method, generic, pos=token.pos, after=body[close + 1:close + 6])
        for arg in _split_args(body[cursor + 1:close]):
            if len(arg) >= 2 and arg[0].kind == "id" and arg[1].text == ":":
                call.named[arg[0].value] = arg[2:]
            else:
                call.positional.append(arg)
        calls.append(call)
        index = close + 1
    return calls


def _text(tokens: list[Token] | None) -> str | None:
    if tokens is None:
        return None
    return "".join(token.text for token in tokens)


def _string(tokens: list[Token] | None) -> str | None:
    """El valor de un argumento que es un literal de cadena, o la concatenación de varios con `+`. Si no, None."""
    if not tokens:
        return None
    parts: list[str] = []
    expect_string = True
    for token in tokens:
        if expect_string and token.kind == "str":
            parts.append(token.value)
        elif not expect_string and token.text == "+":
            pass
        else:
            return None
        expect_string = not expect_string
    return "".join(parts) if not expect_string else None


def _bool(tokens: list[Token] | None, default: bool) -> bool:
    text = _text(tokens)
    return default if text is None else text == "true"


def _clr(text: str | None) -> str | None:
    if text is None:
        return None
    match = re.fullmatch(r"typeof\((?P<name>.+)\)", text)
    name = match.group("name") if match else text
    name = name.rstrip("?")
    if name.startswith("System."):
        name = name[len("System."):]
    return CLR_ALIASES.get(name, name)


def _length(text: str | None) -> float | None:
    if text is None:
        return None
    if text.lower() == "max":
        return float("inf")
    try:
        return float(int(text))
    except ValueError:
        return None


def _widens(new_type: str | None, old_type: str | None) -> bool:
    new = WIDENABLE_TYPE_RE.match(new_type or "")
    old = WIDENABLE_TYPE_RE.match(old_type or "")
    if not new or not old or new.group("base").lower() != old.group("base").lower():
        return False
    return (_length(new.group("length")) or 0) >= (_length(old.group("length")) or 0)


@dataclass(frozen=True)
class Operation:
    line: int
    what: str  # la operación, p. ej. "DropColumn" o "AlterColumn (cambio de tipo)"
    why: str  # por qué rompe el código N-1


def _shown(value: str | None) -> str:
    return "(sin definir)" if value is None else value


def _alter_column(call: Call) -> list[str]:
    reasons: list[str] = []
    changed: list[str] = []
    if _clr(call.generic) != _clr(_text(call.named.get("oldClrType"))):
        changed.append(f"tipo CLR {_shown(_clr(_text(call.named.get('oldClrType'))))} → {_shown(_clr(call.generic))}")
    widening = True
    for new_name, old_name in TYPE_PAIRS:
        new, old = _text(call.named.get(new_name)), _text(call.named.get(old_name))
        if new_name == "type":
            new, old = _string(call.named.get(new_name)), _string(call.named.get(old_name))
        if new == old:
            continue
        changed.append(f"{new_name} {_shown(old)} → {_shown(new)}")
        if new_name == "type":
            widening = widening and _widens(new, old)
        elif new_name == "maxLength":
            new_length, old_length = _length(new) or float("inf"), _length(old)
            widening = widening and old_length is not None and new_length >= old_length
        else:
            widening = False
    if changed and not (widening and not any(item.startswith("tipo CLR") for item in changed)):
        reasons.append("cambio de tipo (" + "; ".join(changed) + ")")
    if _bool(call.named.get("oldNullable"), False) and not _bool(call.named.get("nullable"), False):
        reasons.append("vuelve NOT NULL una columna que admitía nulos")
    return reasons


def _has_identity(call: Call) -> bool:
    texts = [token.value for token in call.after]
    return len(texts) >= 4 and texts[0] == "." and texts[1] == "Annotation" and texts[2] == "(" and "Identity" in texts[3]


def operations(source: str) -> tuple[list[Operation], str | None]:
    """Las operaciones de Up() que rompen el código N-1 y, si existe, el comentario `// expand-contract: ...`."""
    tokens, comments = lex(source)
    marker = next((text for _, text in comments if CONTRACT_PREFIX_RE.match(text)), None)
    up = find_up(tokens)
    if up is None:
        return [Operation(1, "Up(MigrationBuilder)", "NO VERIFICABLE: no se encontró el método Up con un cuerpo entre llaves")], marker
    receiver, body = up
    found: list[Operation] = []
    for call in calls_in(body, receiver):
        line = line_of(source, call.pos)
        if call.method in DROPS:
            found.append(Operation(line, call.method, "el código N-1 todavía usa lo que se borra"))
        elif call.method in RENAMES:
            found.append(Operation(line, call.method, "el código N-1 usa el nombre anterior"))
        elif call.method == "AlterColumn":
            for reason in _alter_column(call):
                found.append(Operation(line, f"AlterColumn ({reason})", "el código N-1 escribe con el esquema anterior"))
        elif call.method == "AddColumn":
            nullable = _bool(call.named.get("nullable"), False)
            default = call.named.get("defaultValue")
            has_default = (
                (default is not None and _text(default) != "null")
                or call.named.get("defaultValueSql") is not None
                or call.named.get("computedColumnSql") is not None
                or _bool(call.named.get("rowVersion"), False)
                or _has_identity(call)
            )
            if not nullable and not has_default:
                found.append(Operation(line, "AddColumn NOT NULL sin valor por defecto", "el INSERT del código N-1 no conoce la columna"))
        elif call.method == "Sql":
            argument = call.named.get("sql") or (call.positional[0] if call.positional else None)
            sql = _string(argument)
            if sql is None:
                found.append(Operation(line, "Sql(...)", "NO VERIFICABLE: el SQL no es un literal de cadena; escríbelo en línea"))
                continue
            for pattern, label in DESTRUCTIVE_SQL:
                if pattern.search(sql):
                    found.append(Operation(line, f"Sql(...) con {label}", "DDL destructivo; para redefinir una vista o una función usa CREATE OR ALTER"))
    return found, marker


# --------------------------------------------------------------------------------------------
# Git
# --------------------------------------------------------------------------------------------

def check_ref(name: str, value: str) -> str:
    if not REF_RE.match(value) or ".." in value:
        raise ToolError(f"Valor inválido para {name}: '{value}'. Use un SHA o un nombre de referencia sin espacios ni opciones.")
    return value


def git(root: Path, *args: str, check: bool = True) -> subprocess.CompletedProcess:
    command = ["git", "-C", str(root), *args]
    try:
        completed = subprocess.run(command, capture_output=True, timeout=120, check=False)
    except FileNotFoundError as exc:
        raise ToolError("No se encontró `git` en el PATH.") from exc
    except subprocess.TimeoutExpired as exc:
        raise ToolError(f"`git {args[0]}` excedió 120 s.") from exc
    if check and completed.returncode != 0:
        detail = completed.stderr.decode("utf-8", errors="replace").strip().splitlines()
        raise ToolError(
            f"`git {args[0]}` falló: {detail[0] if detail else 'sin detalle'}. "
            "En GitHub Actions usa actions/checkout con fetch-depth: 0 para que existan ambos commits."
        )
    return completed


def changed_paths(root: Path, base: str, head: str) -> list[tuple[str, str]]:
    """(estado, ruta) de lo que cambió entre la base común y head, sin detección de renombres (un renombre es D + A)."""
    out = git(root, "diff", "--name-status", "--no-renames", "-z", f"{base}...{head}").stdout.decode("utf-8", errors="replace")
    fields = out.split("\0")
    changes: list[tuple[str, str]] = []
    for index in range(0, len(fields) - 1, 2):
        if fields[index]:
            changes.append((fields[index][0], fields[index + 1]))
    return changes


def show(root: Path, ref: str, path: str) -> str:
    return git(root, "show", f"{ref}:{path}").stdout.decode("utf-8-sig", errors="replace")


def exists(root: Path, ref: str, path: str) -> bool:
    return git(root, "cat-file", "-e", f"{ref}:{path}", check=False).returncode == 0


# --------------------------------------------------------------------------------------------
# Gate
# --------------------------------------------------------------------------------------------

def contract_problem(marker: str, directory: str, migration_id: str, root: Path, base: str) -> str | None:
    """Por qué la declaración de contract no vale, o None si vale."""
    match = CONTRACT_RE.match(marker)
    if not match:
        return "la declaración debe ser `// expand-contract: contract after <MigrationId>: <motivo>`"
    reference, reason = match.group("id"), match.group("reason")
    if len(reason) < MIN_REASON_CHARS:
        return f"falta el motivo del contract (al menos {MIN_REASON_CHARS} caracteres)"
    if not MIGRATION_ID_RE.match(reference):
        return f"«{reference}» no es el identificador de una migración (<14 dígitos>_<Nombre>)"
    if reference[:14] >= migration_id[:14]:
        return f"{reference} no es anterior a esta migración: el contract va después de lo que expande"
    if not exists(root, base, f"{directory}/{reference}.cs"):
        return f"{reference} no está en {directory} de la base: el contract va en un PR posterior al que dejó de usarlo"
    return None


def main(argv: list[str] | None = None) -> int:
    setup_stdio()
    parser = argparse.ArgumentParser(description="Gate expand/contract de las migraciones de EF Core (11 §5.5).")
    parser.add_argument("--base", required=True, help="SHA base del PR")
    parser.add_argument("--head", required=True, help="SHA de la punta del PR")
    parser.add_argument("--root", help="directorio del repositorio git (por defecto, el que contiene tools/)")
    args = parser.parse_args(argv)
    problems = 0
    notices = 0
    reviewed = 0
    try:
        root = resolve_root(args.root)
        base = check_ref("--base", args.base)
        head = check_ref("--head", args.head)
        for status, path in changed_paths(root, base, head):
            match = MIGRATION_PATH_RE.match(path)
            if not match:
                continue
            if status != "A":
                verb = {"M": "se editó", "D": "se borró", "T": "cambió de tipo"}.get(status, f"cambió ({status})")
                problems += 1
                print(f"{path}: la migración ya está en la base y {verb}: el esquema se corrige hacia adelante con una migración nueva (06 §9.1).")
                continue
            if match.group("designer"):
                continue
            reviewed += 1
            source = show(root, head, path)
            try:
                found, marker = operations(source)
            except ToolError as exc:
                problems += 1
                print(f"{path}: NO VERIFICABLE: {exc}.")
                continue
            if marker is not None:
                reason = contract_problem(marker, match.group("dir"), match.group("id"), root, base)
                if reason:
                    problems += 1
                    print(f"{path}: contract inválido: {reason}.")
                    continue
                for operation in found:
                    if operation.why.startswith("NO VERIFICABLE"):
                        problems += 1
                        print(f"{path}:{operation.line}: {operation.what} en Up(): {operation.why}.")
                    else:
                        notices += 1
                        print(f"AVISO: {path}:{operation.line}: {operation.what} en Up(), declarado como contract.")
                continue
            for operation in found:
                problems += 1
                print(f"{path}:{operation.line}: {operation.what} en Up(): {operation.why}.")
    except ToolError as exc:
        print(f"ERROR: {exc}")
        return EXIT_FINDINGS
    print(f"Migraciones nuevas revisadas: {reviewed}; hallazgos: {problems}; avisos de contract: {notices}.")
    if problems:
        print(HINT)
        return EXIT_FINDINGS
    print("OK: las migraciones nuevas son compatibles con el código N-1 (expand/contract).")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())

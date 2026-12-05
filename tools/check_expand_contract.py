#!/usr/bin/env python3
"""Gate expand/contract de las migraciones de EF Core (BLK-F0-009; ADR-016 punto 5; 06 §9.1; 11 §5.5 punto 3).

Las migraciones corren antes del *swap* (05 §18.4): mientras se aplican y hasta el *swap*, el código N-1 sigue en línea
contra el esquema N. Por eso toda migración nueva es aditiva, y los borrados van en una versión posterior. Este gate
revisa cada método con un MigrationBuilder de cada migración que el PR agrega (Up, otro Up o un auxiliar; nunca Down(), que
deshace) y marca:
  - DropColumn, DropTable, DropSchema y DropSequence: el código N-1 todavía lee o escribe lo borrado;
  - RenameColumn, RenameTable y RenameSequence: el código N-1 usa el nombre anterior;
  - AlterColumn que cambia el tipo (CLR, tipo de columna, longitud, precisión, escala, unicode, longitud fija,
    rowversion, o volverla calculada o al revés). Solo pasa ensanchar varchar, nvarchar o varbinary (nvarchar(100) →
    nvarchar(200) o (max)), porque lo que escribe el código N-1 sigue cabiendo; un tipo o una longitud que no es un
    literal (una constante) nunca cuenta como ensanchar;
  - AlterColumn que vuelve NOT NULL una columna que admitía nulos, con o sin valor por defecto: EF escribe todas las
    columnas que mapea, así que el código N-1 manda NULL explícito y el valor por defecto no aplica;
  - AddColumn NOT NULL sin valor por defecto (defaultValue, defaultValueSql, computedColumnSql, rowVersion o identidad):
    el INSERT del código N-1 no conoce la columna y falla;
  - una llamada sobre el MigrationBuilder que no es una de sus operaciones (un método de extensión esconde lo que hace)
    no se puede verificar; un método de la migración con `this MigrationBuilder` se revisa como los demás;
  - Sql(...) con DDL destructivo (DROP de tabla, columna, esquema, secuencia, vista, función, procedimiento, tipo o
    sinónimo; ALTER TABLE … DROP … COLUMN; ALTER COLUMN; sp_rename; ALTER SCHEMA … TRANSFER). Para redefinir una vista o una función se usa CREATE OR ALTER. Un Sql(...) cuyo
    argumento no es un literal (o es una cadena interpolada con huecos `{...}`) no se puede revisar y también se marca.
EF descubre las migraciones por su atributo [Migration], no por el nombre del archivo: un .cs dentro de una carpeta
Migrations (a cualquier profundidad) que no tiene esa forma ni es el ModelSnapshot, un .cs nuevo o editado en otra
parte que declara una migración, o uno que se llama como un ModelSnapshot pero declara una migración o trae su código,
no se puede verificar y se marca.
Un uso del MigrationBuilder que no sea `migrationBuilder.Método(...)` (un alias, `?.` o pasarlo como argumento) esconde
las operaciones, así que no se puede verificar y se marca.
Además, una migración que ya está en la base no se edita, no se borra y no se renombra: el esquema se corrige hacia
adelante (06 §9.1, sin *rollback* de esquema). Esto aplica a su `.cs` y a su `.Designer.cs`; el *snapshot* del modelo
cambia con cada migración y no se revisa. Un `.Designer.cs` nuevo con código de migración (un `Up()` o una clase que
hereda de `Migration`) se revisa como la migración; el que genera EF (solo `[Migration]` y `BuildTargetModel`), no.

PR "contract" (11 §5.5): un borrado legítimo va en un PR separado y posterior al que dejó de usar lo que se borra. La
migración lo declara con una línea de comentario:
    // expand-contract: contract after <MigrationId>: <motivo>
<MigrationId> (p. ej. 20261201171012_StopUsingLegacy) es la migración de la misma carpeta Migrations, ya en la base y
anterior, en la que la columna o la tabla dejaron de usarse. El motivo es obligatorio. La declaración sola no basta: el
gate lee el ModelSnapshot de esa carpeta en la base (lo que mapea el código N-1, que sigue en línea hasta el swap:
Property, PrimitiveCollection, ToJson, tipos owned y complejos; una tabla configurada con cualquier otra llamada no se
puede comprobar) y cada operación debe estar fuera de él:
  - un borrado o un renombre de columna o de tabla: el modelo de la base ya no la mapea;
  - un esquema o una secuencia: el modelo de la base ya no la nombra;
  - un cambio de tipo: el modelo de la base ya mapea la columna con el tipo nuevo (o ya no la mapea);
  - un NOT NULL: el modelo de la base ya la mapea como obligatoria (o ya no la mapea);
  - un AddColumn NOT NULL sin valor por defecto: el modelo de la base no mapea esa tabla;
  - un Sql(...) destructivo nunca: el contract usa la operación de EF equivalente, que sí se puede comprobar.
Además, el SQL escrito a mano de la base no debe nombrarlo: los literales de cadena del C# de src/ fuera de las
migraciones (las clases *Reader, 05 §3.4 regla 5) y los scripts .sql de db/; y la definición vigente de cada vista que
mapea un ModelSnapshot de la base (`ToView`): todos los literales del método (Up o un auxiliar, nunca Down()) con el
último `CREATE [OR ALTER] VIEW` de esa vista en las migraciones de la base, porque el código N-1 lee la vista y la vista
lee esas columnas; los literales unidos por `+` cuentan juntos. Una vista mapeada cuya definición no está así (en una
constante, con el nombre interpolado o fuera de las migraciones), no se lee completa (una cadena interpolada con huecos,
o un `+` junto a algo que no es un literal) o tiene después otra migración que la nombra fuera de Down() (la redefine de
una forma que el gate no lee) deja todo contract NO VERIFICABLE. Para una columna, cuenta el archivo que nombra la columna y su tabla. Y una operación cuyo nombre, tabla o esquema no es un literal no se puede comprobar.
Así, el PR que quita la propiedad del modelo y el que borra la columna no pueden ser el mismo. Lo que el contract
cubre sale como AVISO; lo que no, falla. Una declaración inválida también falla.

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
from typing import Callable

sys.path.insert(0, str(Path(__file__).resolve().parent))

from _gate_common import EXIT_FINDINGS, EXIT_OK, ToolError, line_of, resolve_root, setup_stdio  # noqa: E402

# Una migración de EF Core: <carpeta>/Migrations/<14 dígitos>_<Nombre>.cs (y su .Designer.cs).
MIGRATION_PATH_RE = re.compile(r"^(?P<dir>(?:.+/)?Migrations)/(?P<id>\d{14}_[A-Za-z0-9_]+)(?P<designer>\.Designer)?\.cs$")
MIGRATION_ID_RE = re.compile(r"^\d{14}_[A-Za-z0-9_]+$")
CONTRACT_RE = re.compile(r"^//\s*expand-contract:\s*contract\s+after\s+(?P<id>[^\s:]+)\s*:\s*(?P<reason>.*?)\s*$")
CONTRACT_PREFIX_RE = re.compile(r"^//\s*expand-contract\b")
REF_RE = re.compile(r"^[0-9A-Za-z][0-9A-Za-z._/@^~-]{0,199}$")
MIN_REASON_CHARS = 10

# Las operaciones de MigrationBuilder (EF Core 10) y la consulta del proveedor. Cualquier otra llamada sobre el receptor
# (un método de extensión, por ejemplo) esconde lo que hace: no se puede verificar.
BUILDER_METHODS = frozenset({
    "AddCheckConstraint", "AddColumn", "AddForeignKey", "AddPrimaryKey", "AddUniqueConstraint", "AlterColumn", "AlterDatabase",
    "AlterSequence", "AlterTable", "CreateIndex", "CreateSequence", "CreateTable", "DeleteData", "DropCheckConstraint",
    "DropColumn", "DropForeignKey", "DropIndex", "DropPrimaryKey", "DropSchema", "DropSequence", "DropTable",
    "DropUniqueConstraint", "EnsureSchema", "InsertData", "RenameColumn", "RenameIndex", "RenameSequence", "RenameTable",
    "RestartSequence", "Sql", "UpdateData", "IsSqlServer",
})

DROPS = ("DropColumn", "DropTable", "DropSchema", "DropSequence")
RENAMES = ("RenameColumn", "RenameTable", "RenameSequence")
CHECKED_CALLS = frozenset(DROPS + RENAMES + ("AlterColumn", "AddColumn", "Sql"))

# La posición de name, table y schema en la firma de cada operación de MigrationBuilder (EF Core 10), para los argumentos
# que se pasan sin nombre. Las que no tienen tabla no la llevan.
TARGET_POSITIONS = {
    "DropColumn": {"name": 0, "table": 1, "schema": 2},
    "RenameColumn": {"name": 0, "table": 1, "schema": 3},
    "AlterColumn": {"name": 0, "table": 1, "schema": 6},
    "AddColumn": {"name": 0, "table": 1, "schema": 6},
    "DropTable": {"name": 0, "schema": 1},
    "RenameTable": {"name": 0, "schema": 1},
    "DropSchema": {"name": 0},
    "DropSequence": {"name": 0, "schema": 1},
    "RenameSequence": {"name": 0, "schema": 1},
}

# Los pares (nuevo, anterior) de AlterColumn que definen el tipo de la columna. La intercalación y el comentario no.
TYPE_PAIRS = (
    ("type", "oldType"),
    ("maxLength", "oldMaxLength"),
    ("precision", "oldPrecision"),
    ("scale", "oldScale"),
    ("unicode", "oldUnicode"),
    ("fixedLength", "oldFixedLength"),
    ("rowVersion", "oldRowVersion"),
    # Volver calculada una columna, o al revés, EF lo hace con DROP COLUMN + ADD: el código N-1 ya no puede escribirla.
    ("computedColumnSql", "oldComputedColumnSql"),
    ("stored", "oldStored"),
)
WIDENABLE_TYPE_RE = re.compile(r"^(?P<base>n?varchar|varbinary)\((?P<length>\d+|max)\)$", re.IGNORECASE)

DESTRUCTIVE_SQL = (
    (re.compile(r"\bDROP\s+(?:TABLE|COLUMN|SCHEMA|SEQUENCE|VIEW|FUNCTION|PROCEDURE|PROC|TYPE|SYNONYM)\b", re.IGNORECASE), "DROP"),
    (re.compile(r"\bALTER\s+COLUMN\b", re.IGNORECASE), "ALTER COLUMN"),
    (re.compile(r"\bsp_rename\b", re.IGNORECASE), "sp_rename"),
    # `ALTER TABLE t DROP CONSTRAINT ck, COLUMN c`: varias cosas en un solo DROP.
    (re.compile(r"\bALTER\s+TABLE\b[^;]*?\bDROP\b[^;]*?\bCOLUMN\b", re.IGNORECASE), "ALTER TABLE … DROP … COLUMN"),
    (re.compile(r"\bALTER\s+SCHEMA\b[^;]*?\bTRANSFER\b", re.IGNORECASE), "ALTER SCHEMA … TRANSFER"),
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


def builder_methods(tokens: list[Token]) -> list[tuple[str, str, list[Token]]]:
    """Cada método `void Nombre(MigrationBuilder <receptor>)` del archivo: su nombre, su receptor y su cuerpo (entre llaves
    o después de `=>`). Todos menos `Down` hacen cambios al desplegar: `Up`, un segundo `Up` o un auxiliar."""
    methods: list[tuple[str, str, list[Token]]] = []
    for index in range(1, len(tokens) - 2):
        if not (tokens[index].kind == "id" and tokens[index - 1].text == "void" and tokens[index + 1].text == "("):
            continue
        close = _matching(tokens, index + 1)
        # Un solo parámetro `MigrationBuilder nombre`, también `this MigrationBuilder nombre` (método de extensión) o con el
        # nombre completo del tipo. Con más parámetros, su llamada pasa el receptor como argumento o es una extensión que
        # BUILDER_METHODS no conoce, y eso ya sale NO VERIFICABLE donde se llama.
        inside = tokens[index + 2:close]
        params = [token for token in inside if token.kind == "id"]
        if any(token.text == "," for token in inside) or len(params) < 2 or params[-2].value != "MigrationBuilder":
            continue
        if close + 1 < len(tokens) and tokens[close + 1].text == "{":
            body = tokens[close + 2:_matching(tokens, close + 1)]
        elif close + 2 < len(tokens) and tokens[close + 1].text == "=" and tokens[close + 2].text == ">":
            end = close + 3
            depth = 0
            while end < len(tokens) and not (depth == 0 and tokens[end].text == ";"):
                text = tokens[end].text if tokens[end].kind == "punct" else ""
                depth += 1 if text in OPENERS else -1 if text in CLOSERS else 0
                end += 1
            body = tokens[close + 3:end]
        else:
            continue
        methods.append((tokens[index].value, params[-1].value, body))
    return methods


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
        if expect_string and token.kind == "str" and not _has_holes(token):
            parts.append(token.value)
        elif not expect_string and token.text == "+":
            pass
        else:
            return None
        expect_string = not expect_string
    return "".join(parts) if not expect_string else None


def _has_holes(token: Token) -> bool:
    """Si una cadena interpolada (`$"..."`) tiene huecos `{...}`: lo que va dentro no se puede leer. `{{` es una llave literal."""
    prefix = token.text[: len(token.text) - len(token.text.lstrip("$@"))]
    if "$" not in prefix:
        return False
    if prefix.count("$") > 1:
        return "{" in token.value
    return "{" in token.value.replace("{{", "")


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
    kind: str = "unverifiable"  # lo que el contract comprueba contra el modelo de la base (ver contract_gap)
    schema: str | None = None
    table: str | None = None
    name: str | None = None  # la columna, la tabla, el esquema o la secuencia
    new_type: str | None = None
    unreadable: bool = False  # el nombre, la tabla o el esquema se pasó, pero no como literal (constante, nameof, variable)


def _shown(value: str | None) -> str:
    return "(sin definir)" if value is None else value


def _alter_column(call: Call) -> list[tuple[str, str]]:
    reasons: list[tuple[str, str]] = []
    changed: list[str] = []
    if _clr(call.generic) != _clr(_text(call.named.get("oldClrType"))):
        changed.append(f"tipo CLR {_shown(_clr(_text(call.named.get('oldClrType'))))} → {_shown(_clr(call.generic))}")
    widening = True
    for new_name, old_name in TYPE_PAIRS:
        new, old = _text(call.named.get(new_name)), _text(call.named.get(old_name))
        if new == old:
            continue
        if new_name == "type":
            # Un tipo que no es un literal (una constante) no se puede leer: nunca cuenta como ensanchar.
            new_type, old_type = _string(call.named.get(new_name)), _string(call.named.get(old_name))
            changed.append(f"{new_name} {_shown(old_type if old is None or old_type else old)} → {_shown(new_type if new is None or new_type else new)}")
            widening = widening and _widens(new_type, old_type)
            continue
        changed.append(f"{new_name} {_shown(old)} → {_shown(new)}")
        if new_name == "maxLength":
            # Sin maxLength es (max); uno que no es un literal entero (una constante) no se puede leer y no ensancha.
            new_length, old_length = (float("inf") if new is None else _length(new)), _length(old)
            widening = widening and new_length is not None and old_length is not None and new_length >= old_length
        else:
            widening = False
    if changed and not (widening and not any(item.startswith("tipo CLR") for item in changed)):
        reasons.append(("alter_type", "cambio de tipo (" + "; ".join(changed) + ")"))
    if _bool(call.named.get("oldNullable"), False) and not _bool(call.named.get("nullable"), False):
        reasons.append(("alter_not_null", "vuelve NOT NULL una columna que admitía nulos"))
    return reasons


def _has_identity(call: Call) -> bool:
    texts = [token.value for token in call.after]
    return len(texts) >= 4 and texts[0] == "." and texts[1] == "Annotation" and texts[2] == "(" and "Identity" in texts[3]


def operations(source: str) -> tuple[list[Operation], str | None]:
    """Las operaciones de Up() que rompen el código N-1 y, si existe, el comentario `// expand-contract: ...`."""
    tokens, comments = lex(source)
    marker = next((text for _, text in comments if CONTRACT_PREFIX_RE.match(text)), None)
    methods = [(name, receiver, body) for name, receiver, body in builder_methods(tokens) if name != "Down"]
    if not any(name == "Up" for name, _, _ in methods):
        return [Operation(1, "Up(MigrationBuilder)", "NO VERIFICABLE: no se encontró el método Up(MigrationBuilder)")], marker
    found: list[Operation] = []
    for _, receiver, body in methods:
        _scan(source, receiver, body, found)
    return found, marker


def _scan(source: str, receiver: str, body: list[Token], found: list[Operation]) -> None:
    """Las operaciones de un método con `MigrationBuilder` que rompen el código N-1."""
    for position, token in enumerate(body):
        if token.kind != "id" or token.value != receiver:
            continue
        if not _is_call_on(body, position):
            found.append(Operation(
                line_of(source, token.pos), f"{receiver} fuera de una llamada",
                "NO VERIFICABLE: el MigrationBuilder se usa de una forma que el gate no sigue (un alias, `?.` o como argumento); "
                "llama a sus métodos directamente",
            ))
        elif body[position + 2].value not in BUILDER_METHODS:
            found.append(Operation(
                line_of(source, token.pos), f"{receiver}.{body[position + 2].value}(...)",
                "NO VERIFICABLE: no es una operación de MigrationBuilder (un método de extensión esconde lo que hace); "
                "escribe sus operaciones en la migración",
            ))
    for call in calls_in(body, receiver):
        line = line_of(source, call.pos)
        positions = TARGET_POSITIONS.get(call.method, {})
        arguments = {key: _arg(call, key, positions.get(key)) for key in ("schema", "table", "name")}
        target: dict = {key: _string(value) for key, value in arguments.items()}
        target["unreadable"] = any(value is not None and target[key] is None for key, value in arguments.items())
        if call.method in DROPS:
            kind = {"DropColumn": "column", "DropTable": "table", "DropSchema": "schema", "DropSequence": "sequence"}[call.method]
            found.append(Operation(line, call.method, "el código N-1 todavía usa lo que se borra", kind, **target))
        elif call.method in RENAMES:
            kind = {"RenameColumn": "column", "RenameTable": "table", "RenameSequence": "sequence"}[call.method]
            found.append(Operation(line, call.method, "el código N-1 usa el nombre anterior", kind, **target))
        elif call.method == "AlterColumn":
            for kind, reason in _alter_column(call):
                found.append(Operation(
                    line, f"AlterColumn ({reason})", "el código N-1 escribe con el esquema anterior", kind,
                    new_type=_string(call.named.get("type")), **target,
                ))
        elif call.method == "AddColumn":
            nullable = _bool(call.named.get("nullable"), False)
            has_default = (
                _given(call, "defaultValue")
                or _given(call, "defaultValueSql")
                or _given(call, "computedColumnSql")
                or _bool(call.named.get("rowVersion"), False)
                or _has_identity(call)
            )
            if not nullable and not has_default:
                found.append(Operation(
                    line, "AddColumn NOT NULL sin valor por defecto", "el INSERT del código N-1 no conoce la columna", "add_not_null", **target,
                ))
        elif call.method == "Sql":
            argument = call.named.get("sql") or (call.positional[0] if call.positional else None)
            sql = _string(argument)
            if sql is None:
                found.append(Operation(line, "Sql(...)", "NO VERIFICABLE: el SQL no es un literal de cadena; escríbelo en línea"))
                continue
            for pattern, label in DESTRUCTIVE_SQL:
                if pattern.search(sql):
                    found.append(Operation(
                        line, f"Sql(...) con {label}", "DDL destructivo; para redefinir una vista o una función usa CREATE OR ALTER", "sql",
                    ))
                    break


def _given(call: Call, name: str) -> bool:
    """Si el argumento se pasó con un valor (un `null` explícito es como no pasarlo)."""
    return call.named.get(name) is not None and _text(call.named.get(name)) != "null"


def _is_call_on(tokens: list[Token], index: int) -> bool:
    """Si el receptor en `index` abre una llamada `receptor.Método(` o `receptor.Método<T>(`."""
    if index + 2 >= len(tokens) or tokens[index + 1].text != "." or tokens[index + 2].kind != "id":
        return False
    cursor = index + 3
    if cursor < len(tokens) and tokens[cursor].text == "<":
        try:
            cursor = _generic_end(tokens, cursor) + 1
        except ToolError:
            return False
    return cursor < len(tokens) and tokens[cursor].text == "("


def _arg(call: Call, name: str, position: int | None) -> list[Token] | None:
    """Un argumento por su nombre o, si se pasó sin nombre, por su posición en la firma de EF (None: no tiene)."""
    if name in call.named:
        return call.named[name]
    return call.positional[position] if position is not None and len(call.positional) > position else None


# --------------------------------------------------------------------------------------------
# Modelo de EF de la base (el *snapshot*): lo que el código N-1 mapea
# --------------------------------------------------------------------------------------------

NULLABLE_CLR = frozenset({"string", "byte[]", "object"})


@dataclass(frozen=True)
class MappedColumn:
    clr: str
    column_type: str | None
    required: bool


@dataclass
class Model:
    """Las tablas y columnas que mapea un `ModelSnapshot` de EF Core, con claves en minúsculas (SQL Server no distingue)."""
    default_schema: str = "dbo"
    tables: dict[tuple[str, str], dict[str, MappedColumn]] = field(default_factory=dict)
    # Columnas de una entidad cuya tabla no se pudo resolver: pueden estar en cualquier tabla.
    loose: dict[str, MappedColumn] = field(default_factory=dict)
    literals: set[str] = field(default_factory=set)
    # Las tablas que el snapshot configura con llamadas que el gate no lee (o "*" si no se sabe cuál), con esas llamadas.
    unread: dict[tuple[str, str] | str, set[str]] = field(default_factory=dict)
    # Las vistas que mapea (`ToView`): el código N-1 las lee, y ellas leen columnas que su definición nombra (view_definitions).
    views: set[tuple[str, str]] = field(default_factory=set)

    def merge(self, other: "Model") -> None:
        for key, columns in other.tables.items():
            self.tables.setdefault(key, {}).update(columns)
        for key, calls in other.unread.items():
            self.unread.setdefault(key, set()).update(calls)
        self.loose.update(other.loose)
        self.literals |= other.literals
        self.views |= other.views

    def has_table(self, schema: str | None, table: str) -> bool:
        return (self._schema(schema), table.lower()) in self.tables or bool(self.loose)

    def column(self, schema: str | None, table: str, column: str) -> MappedColumn | None:
        """La columna mapeada, o None. Un nombre `Nav_Prop` (tipo *owned* en la misma tabla) cuenta como `Prop`."""
        wanted = column.lower()
        for columns in (self.tables.get((self._schema(schema), table.lower()), {}), self.loose):
            if wanted in columns:
                return columns[wanted]
            if "_" in wanted and wanted.rsplit("_", 1)[1] in columns:
                return columns[wanted.rsplit("_", 1)[1]]
        return None

    def unread_calls(self, schema: str | None, table: str) -> set[str]:
        """Las llamadas que el gate no lee con las que el snapshot configura esa tabla (o una tabla sin resolver)."""
        return self.unread.get((self._schema(schema), table.lower()), set()) | self.unread.get("*", set())

    def _schema(self, schema: str | None) -> str:
        return (schema or self.default_schema).lower()


def _call_strings(tokens: list[Token], open_index: int) -> list[str | None]:
    """Los argumentos de la llamada cuyo paréntesis abre en `open_index`, como cadenas (None si un argumento no lo es)."""
    close = _matching(tokens, open_index)
    return [_string(arg) for arg in _split_args(tokens[open_index + 1:close])]


def _columns(tokens: list[Token], receiver: str) -> dict[str, MappedColumn]:
    """Las columnas de `<receiver>.Property<T>("Nombre")` y su cadena (`HasColumnName`, `HasColumnType`, `IsRequired`)."""
    columns: dict[str, MappedColumn] = {}
    index = 2
    while index < len(tokens) - 3:
        if not (tokens[index].kind == "id" and tokens[index].value in ("Property", "PrimitiveCollection")
                and tokens[index - 1].text == "." and tokens[index - 2].value == receiver and tokens[index + 1].text == "<"):
            index += 1
            continue
        end = _generic_end(tokens, index + 1)
        clr = "".join(token.text for token in tokens[index + 2:end])
        if end + 1 >= len(tokens) or tokens[end + 1].text != "(":
            index += 1
            continue
        names = _call_strings(tokens, end + 1)
        cursor = _matching(tokens, end + 1) + 1
        column_name, column_type, required = (names[0] if names else None), None, None
        depth = 0
        while cursor < len(tokens):
            text = tokens[cursor].text if tokens[cursor].kind == "punct" else ""
            if text in OPENERS:
                depth += 1
            elif text in CLOSERS:
                depth -= 1
                if depth < 0:
                    break
            elif text == ";" and depth == 0:
                break
            token = tokens[cursor]
            if depth == 0 and token.kind == "id" and cursor + 1 < len(tokens) and tokens[cursor + 1].text == "(":
                if token.value == "HasColumnName":
                    column_name = (_call_strings(tokens, cursor + 1) or [None])[0] or column_name
                elif token.value == "HasColumnType":
                    column_type = (_call_strings(tokens, cursor + 1) or [None])[0]
                elif token.value == "IsRequired":
                    required = _text(tokens[cursor + 2:_matching(tokens, cursor + 1)]) != "false"
            cursor += 1
        if column_name:
            if required is None:
                required = not clr.endswith("?") and _clr(clr) not in NULLABLE_CLR
            columns.setdefault(column_name.lower(), MappedColumn(clr, column_type, required))
        index = end + 1
    return columns


@dataclass
class _Block:
    """Un bloque de configuración de una entidad (o de un tipo *owned* anidado): su propio `ToTable` (o su `ToView`), su base
    y sus columnas."""
    table: tuple[str, str] | None
    base_type: str | None
    columns: dict[str, MappedColumn]
    owned: list["_Block"]
    unread: set[str] = field(default_factory=set)
    view: tuple[str, str] | None = None  # el `ToView` de una entidad sin tabla


# Las llamadas sobre el receptor de un bloque del snapshot que el gate entiende. Cualquier otra (SplitToTable, ToFunction,
# HasData…) puede mapear columnas que el gate no ve: los contracts sobre esa tabla salen NO VERIFICABLE.
SNAPSHOT_CALLS = frozenset({
    "Property", "PrimitiveCollection", "ComplexProperty", "ComplexCollection", "OwnsOne", "OwnsMany", "ToTable", "ToJson",
    "HasBaseType", "HasKey", "HasIndex", "HasAlternateKey", "HasNoKey", "HasOne", "HasMany", "WithOwner", "Navigation",
    "HasDiscriminator", "HasAnnotation", "HasComment", "UseTphMappingStrategy", "UseTptMappingStrategy", "UseTpcMappingStrategy",
    "ToView",
})


def _lambda(tokens: list[Token]) -> tuple[str, list[Token]] | None:
    """El parámetro y el cuerpo de la primera lambda de nivel superior (`b => { ... }`) de una lista de argumentos."""
    depth = 0
    for index, token in enumerate(tokens):
        text = token.text if token.kind == "punct" else ""
        if text in OPENERS:
            depth += 1
        elif text in CLOSERS:
            depth -= 1
        elif (depth == 0 and text == "=" and index + 1 < len(tokens) and tokens[index + 1].text == ">" and index > 0
              and tokens[index - 1].kind == "id"):
            return tokens[index - 1].value, tokens[index + 2:]
    return None


def _block(tokens: list[Token], receiver: str, default_schema: str, names: tuple[str, ...] = ()) -> _Block:
    """Lee las llamadas sobre `receiver`. Un `OwnsOne`/`OwnsMany`/`ComplexProperty`/`ComplexCollection` es un bloque
    anidado con su propio receptor; `names` son las cadenas de esa llamada (el tipo y la navegación), que pueden nombrar
    una columna (la de JSON de un `ToJson()` sin nombre, o el prefijo de las columnas de un tipo complejo)."""
    block = _Block(None, None, _columns(tokens, receiver), [])
    for index in range(2, len(tokens) - 1):
        token = tokens[index]
        if not (token.kind == "id" and tokens[index - 1].text == "." and tokens[index - 2].value == receiver):
            continue
        # `receptor.Método(` o `receptor.Método<T>(`: la llamada abre en `opening`.
        opening = index + 1
        if tokens[opening].text == "<":
            opening = _generic_end(tokens, opening) + 1
        if opening >= len(tokens) or tokens[opening].text != "(":
            block.unread.add(token.value)
            continue
        if token.value == "ToTable" and block.table is None:
            strings = _call_strings(tokens, opening)
            if strings and strings[0]:
                schema = strings[1] if len(strings) > 1 and strings[1] else default_schema
                block.table = (schema.lower(), strings[0].lower())
        elif token.value == "ToView" and block.view is None:
            # Una entidad sobre una vista (`ToTable((string)null)` y `ToView("Vista", "esquema")`): sus columnas son las de la
            # vista, que el gate guarda con el nombre de la vista como si fuera una tabla; así un contract que la nombre sigue
            # cubierto. Las columnas de las tablas que la vista lee no salen de aquí: las nombra su definición, que vive en
            # una migración (view_definitions), y un contract las comprueba contra ella.
            strings = _call_strings(tokens, opening)
            if strings and strings[0]:
                schema = strings[1] if len(strings) > 1 and strings[1] else default_schema
                block.view = (schema.lower(), strings[0].lower())
        elif token.value == "HasBaseType" and block.base_type is None:
            block.base_type = (_call_strings(tokens, opening) or [None])[0]
        elif token.value == "ToJson":
            # Un tipo owned o complejo guardado como JSON en una columna de la tabla: la nombra o, sin nombre, su navegación.
            for name in [name for name in _call_strings(tokens, opening) if name] or [name for name in names if name]:
                block.columns.setdefault(name.lower(), MappedColumn("json", None, False))
        elif token.value in ("OwnsOne", "OwnsMany", "ComplexProperty", "ComplexCollection"):
            arguments = tokens[opening + 1:_matching(tokens, opening)]
            inner = _lambda(arguments)
            strings = tuple(name for name in (_string(arg) for arg in _split_args(arguments)) if name)
            if token.value.startswith("Complex"):
                # Sus columnas están en la tabla del dueño, con el prefijo de la propiedad: la propiedad cuenta como columna.
                for name in strings:
                    block.columns.setdefault(name.lower(), MappedColumn("complex", None, False))
            if inner is None:
                block.unread.add(token.value)
            else:
                block.owned.append(_block(inner[1], inner[0], default_schema, strings))
        elif token.value not in SNAPSHOT_CALLS:
            block.unread.add(token.value)
    return block


def read_model(source: str) -> Model:
    """El modelo de un `ModelSnapshot`: cada `modelBuilder.Entity("...", b => ...)` con su propio `ToTable` (o el de su
    `HasBaseType`, o el del primer bloque de la misma entidad que lo tenga), y cada tipo *owned* con el suyo o el de su dueño."""
    tokens, _ = lex(source)
    model = Model(literals={token.value.lower() for token in tokens if token.kind == "str"})
    for index in range(len(tokens) - 2):
        if tokens[index].kind == "id" and tokens[index].value == "HasDefaultSchema" and tokens[index + 1].text == "(":
            model.default_schema = (_call_strings(tokens, index + 1) or ["dbo"])[0] or "dbo"
            break
    blocks: list[tuple[str | None, _Block]] = []
    index = 0
    while index < len(tokens) - 2:
        if not (tokens[index].kind == "id" and tokens[index].value == "Entity" and tokens[index - 1].text == "."
                and tokens[index + 1].text == "("):
            index += 1
            continue
        close = _matching(tokens, index + 1)
        args = tokens[index + 2:close]
        entity = args[0].value if args and args[0].kind == "str" else None
        inner = _lambda(args)
        blocks.append((entity, _block(inner[1], inner[0], model.default_schema) if inner else _Block(None, None, {}, [])))
        index = close + 1
    tables: dict[str, tuple[str, str]] = {}
    for entity, block in blocks:
        if entity and block.table:
            tables.setdefault(entity, block.table)
    bases = {entity: block.base_type for entity, block in blocks if entity and block.base_type}
    changed = True
    while changed:
        changed = False
        for entity, base in bases.items():
            if entity not in tables and base in tables:
                tables[entity] = tables[base]
                changed = True

    def place(block: _Block, owner_table: tuple[str, str] | None) -> None:
        table = block.table or owner_table
        if table is None:
            model.loose.update(block.columns)
        else:
            model.tables.setdefault(table, {}).update(block.columns)
        if block.unread:
            model.unread.setdefault(table or "*", set()).update(block.unread)
        for owned in block.owned:
            place(owned, table)

    for entity, block in blocks:
        place(block, block.table or (tables.get(entity) if entity else None) or block.view)
        if block.view:
            model.views.add(block.view)
    return model


HandWrittenUses = Callable[[str, "str | None"], list[str]]


def contract_gap(operation: Operation, model: Model | None, uses: HandWrittenUses = lambda name, table: []) -> str | None:
    """Por qué el contract no cubre la operación (el código N-1 todavía mapea o nombra lo que toca), o None si la cubre.
    `uses(nombre, tabla)` son los archivos de la base con SQL escrito a mano que lo nombran (ver hand_written_uses)."""
    gap = _model_gap(operation, model)
    if gap is not None:
        return gap
    if operation.kind in ("table", "schema", "sequence"):
        found = uses(operation.name or "", None)
    elif operation.kind == "add_not_null":
        found = uses(operation.table or "", None)
    else:
        found = uses(operation.name or "", operation.table)
    if found:
        return f"el SQL escrito a mano de la base todavía nombra «{operation.name}» ({', '.join(found[:3])}): el código N-1 lo usa"
    return None


def _model_gap(operation: Operation, model: Model | None) -> str | None:
    if operation.kind == "sql":
        return "un contract no puede comprobar SQL en bruto: usa la operación de EF equivalente (DropColumn, DropTable…)"
    if operation.kind == "unverifiable":
        return operation.why
    if model is None:
        return "no hay un ModelSnapshot en esta carpeta de la base para comprobar qué mapea el código N-1"
    needs_table = operation.kind in ("column", "alter_type", "alter_not_null", "add_not_null")
    if operation.unreadable or operation.name is None or (needs_table and operation.table is None):
        return "NO VERIFICABLE: el nombre, la tabla o el esquema no es un literal de cadena; escríbelo en línea"
    name = operation.name
    where = f"{operation.schema or model.default_schema}.{operation.table}.{name}"
    table_of_operation = name if operation.kind == "table" else operation.table
    if table_of_operation and operation.kind not in ("schema", "sequence"):
        unread = model.unread_calls(operation.schema, table_of_operation)
        if unread:
            return (
                f"NO VERIFICABLE: el snapshot de la base configura {operation.schema or model.default_schema}.{table_of_operation} "
                f"con llamadas que el gate no lee ({', '.join(sorted(unread))})"
            )
    if operation.kind in ("table", "add_not_null"):
        table = name if operation.kind == "table" else operation.table or ""
        if model.has_table(operation.schema, table):
            return f"el modelo de la base todavía mapea la tabla {operation.schema or model.default_schema}.{table}: el código N-1 la usa"
        return None
    if operation.kind in ("schema", "sequence"):
        if name.lower() in model.literals or (operation.kind == "schema" and name.lower() == model.default_schema.lower()):
            return f"el modelo de la base todavía nombra «{name}»: el código N-1 lo usa"
        return None
    column = model.column(operation.schema, operation.table or "", name)
    if column is None:
        return None
    if operation.kind == "column":
        return f"el modelo de la base todavía mapea la columna {where}: el código N-1 la usa"
    if operation.kind == "alter_type" and (column.column_type or "").lower() != (operation.new_type or "").lower():
        return f"el modelo de la base mapea {where} como {_shown(column.column_type)}, no como {_shown(operation.new_type)}"
    if operation.kind == "alter_not_null" and not column.required:
        return f"el modelo de la base todavía admite nulos en {where}"
    return None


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


def _word(name: str) -> re.Pattern[str]:
    return re.compile(rf"(?<![\w@$#]){re.escape(name)}(?![\w])", re.IGNORECASE)


def hand_written_uses(root: Path, ref: str, name: str, table: str | None) -> list[str]:
    """Los archivos de la base con SQL escrito a mano que nombran `name` (y, para una columna, también su tabla): los
    literales de cadena del C# de src/ fuera de las migraciones (las clases *Reader, 05 §3.4 regla 5, y FromSql) y los
    scripts .sql de db/ (corren en cada despliegue, después de las migraciones). Una palabra entera, sin distinguir
    mayúsculas: `[LastError]`, `LastError =` y `outbox.OutboxMessage` cuentan."""
    if not name:
        return []
    listed = git(
        root, "grep", "-l", "-i", "-w", "-F", "-e", name, ref, "--", "src", "db", ":(exclude,glob)**/Migrations/**",
        check=False,
    )
    if listed.returncode not in (0, 1):
        raise ToolError(f"`git grep` falló al buscar «{name}» en la base")
    found: list[str] = []
    for path in _grep_paths(listed, ref):
        if not path.endswith((".cs", ".sql")):
            continue
        text = show(root, ref, path)
        texts = [token.value for token in lex(text)[0] if token.kind == "str"] if path.endswith(".cs") else [text]
        if any(_word(name).search(item) for item in texts) and (
            table is None or any(_word(table).search(item) for item in texts)
        ):
            found.append(path)
    return found


def _grep_paths(listed: subprocess.CompletedProcess, ref: str) -> list[str]:
    """Las rutas de la salida de `git grep -l <ref>`, que las escribe como `<ref>:<ruta>`."""
    return [
        line.split(":", 1)[1] if line.startswith(f"{ref}:") else line
        for line in listed.stdout.decode("utf-8", errors="replace").splitlines()
    ]


# `CREATE VIEW` o `CREATE OR ALTER VIEW` y el nombre de la vista: `[esquema].[Vista]`, `esquema.Vista`, `"esquema"."Vista"` o
# sin esquema.
VIEW_WORD_RE = re.compile(r"\bVIEW\b", re.IGNORECASE)
CREATE_VIEW_RE = re.compile(
    r'\bCREATE\s+(?:OR\s+ALTER\s+)?VIEW\s+(?:(?P<schema>\[[^\]]+\]|"[^"]+"|\w+)\s*\.\s*)?(?P<name>\[[^\]]+\]|"[^"]+"|\w+)',
    re.IGNORECASE,
)


def _sql_name(text: str) -> str:
    return text[1:-1] if text[:1] in ("[", '"') else text


def mapped_views(root: Path, ref: str) -> set[tuple[str, str]]:
    """Las vistas que mapea algún `ModelSnapshot` de la base (`ToView`): el código N-1 las lee."""
    listed = git(root, "grep", "-l", "-F", "-e", "ToView", ref, "--", ":(glob)**/*ModelSnapshot.cs", check=False)
    if listed.returncode not in (0, 1):
        raise ToolError("`git grep` falló al buscar las vistas que mapea la base")
    views: set[tuple[str, str]] = set()
    for path in _grep_paths(listed, ref):
        views |= read_model(show(root, ref, path)).views
    return views


def view_definitions(
    root: Path, ref: str, views: set[tuple[str, str]]
) -> tuple[dict[tuple[str, str], tuple[str, str]], list[str]]:
    """La definición vigente en la base de cada vista de `views`, con la ruta de su migración: todos los literales del método
    con el último `CREATE [OR ALTER] VIEW` que la crea en las migraciones (la de mayor identificador y, dentro de ella, el
    último), fuera de `Down()`, que deshace. Todos los literales, porque el SQL puede venir partido (`"…" + "…"`), y los
    unidos por `+` sin separador (`_method_text`). hand_written_uses no lee las migraciones, y el snapshot no ata a la vista
    las columnas que lee de otras tablas.
    Devuelve también las vistas de `views` sin una definición así (en una constante, con el nombre interpolado o fuera de
    las migraciones), cuyo método no se lee completo (una cadena interpolada con huecos, o un `+` junto a algo que no es un
    literal) o que una migración posterior a la de esa definición vuelve a nombrar fuera de `Down()` (la redefine de una
    forma que el gate no lee, y la definición leída ya no es la vigente), que el gate no puede comprobar."""
    if not views:
        return {}, []
    names = sorted({name for _, name in views})
    patterns = [arg for name in ["VIEW", *names] for arg in ("-e", name)]
    listed = git(root, "grep", "-l", "-i", "-w", "-F", *patterns, ref, "--", ":(glob)**/Migrations/**", check=False)
    if listed.returncode not in (0, 1):
        raise ToolError("`git grep` falló al buscar la definición de las vistas en la base")
    # vista → (identificador de la migración, ruta, SQL, si su método se leyó completo)
    found: dict[tuple[str, str], tuple[str, str, str, bool]] = {}
    named: dict[tuple[str, str], str] = {}  # vista → la última migración que la nombra fuera de Down()
    for path in _grep_paths(listed, ref):
        match = MIGRATION_PATH_RE.match(path)
        if not match or match.group("designer"):
            continue
        tokens = lex(show(root, ref, path))[0]
        methods = builder_methods(tokens)
        undone = {token.pos for method, _, body in methods if method == "Down" for token in body}
        for view in views:
            word = re.compile(rf"(?<!\w){re.escape(view[1])}(?!\w)", re.IGNORECASE)
            if any(token.kind in ("str", "id") and token.pos not in undone and word.search(token.value) for token in tokens):
                named[view] = max(named.get(view, ""), match.group("id"))
        for method, receiver, body in methods:
            if method == "Down":
                continue
            pieces, complete = _method_text(body, receiver)
            for piece in pieces:
                for create in CREATE_VIEW_RE.finditer(piece):
                    schema = _sql_name(create.group("schema")) if create.group("schema") else "dbo"
                    view = (schema.lower(), _sql_name(create.group("name")).lower())
                    if view in views and (view not in found or match.group("id") >= found[view][0]):
                        found[view] = (match.group("id"), path, "\n".join(pieces), complete)
    unread = (views - found.keys()) | {
        view for view, (migration, _, _, complete) in found.items() if not complete or named.get(view, "") > migration
    }
    missing = sorted(f"{schema}.{name}" for schema, name in unread)
    return {view: (path, text) for view, (_, path, text, _) in found.items() if view not in unread}, missing


def _method_text(body: list[Token], receiver: str) -> tuple[list[str], bool]:
    """Los literales de cadena de un método, con los unidos por `+` juntos y sin separador, como `_string` (`"SELECT Leg" +
    "acyCode"` es `LegacyCode`), y si el método se leyó completo: cada `<receiver>.Sql(...)` recibe un literal o varios unidos
    por `+` (`_string`: sin huecos interpolados ni un `+` junto a algo que no es un literal), y ningún literal con `VIEW`
    queda fuera de esos argumentos. Así no cuenta como leído el SQL que arma otra cosa: `"… " + Columns + " …"`,
    `$"… {Columns} …"`, `string.Concat(…)`, `string.Format(…)`, `"…".Replace(…)`, una variable o un `StringBuilder`."""
    pieces: list[str] = []
    for index, token in enumerate(body):
        if token.kind != "str":
            continue
        joined = index > 1 and body[index - 1].text == "+" and body[index - 2].kind == "str"
        if joined and pieces:
            pieces[-1] += token.value
        else:
            pieces.append(token.value)
    complete = True
    read: set[int] = set()  # las posiciones de los literales de los Sql(...) que se leyeron completos
    for call in calls_in(body, receiver):
        if call.method != "Sql":
            continue
        argument = call.named.get("sql") or (call.positional[0] if call.positional else None)
        if _string(argument) is None:
            complete = False
        else:
            read |= {token.pos for token in argument or []}
    if any(token.kind == "str" and token.pos not in read and VIEW_WORD_RE.search(token.value) for token in body):
        complete = False
    return pieces, complete


def view_uses(definitions: dict[tuple[str, str], tuple[str, str]], name: str, table: str | None) -> list[str]:
    """Las migraciones con la definición vigente de una vista que nombra `name` (y, para una columna, también su tabla),
    como hand_written_uses."""
    if not name:
        return []
    return [
        f"{path}, vista {schema}.{view}"
        for (schema, view), (path, text) in sorted(definitions.items())
        if _word(name).search(text) and (table is None or _word(table).search(text))
    ]


def base_model(root: Path, ref: str, directory: str) -> Model | None:
    """El modelo que mapea el código N-1: el (o los) `*ModelSnapshot.cs` de la carpeta en la base, o None si no hay."""
    listed = git(root, "ls-tree", "--name-only", "-z", ref, f"{directory}/").stdout.decode("utf-8", errors="replace")
    snapshots = [path for path in listed.split("\0") if path.endswith("ModelSnapshot.cs")]
    if not snapshots:
        return None
    model = Model()
    for index, path in enumerate(snapshots):
        read = read_model(show(root, ref, path))
        if index == 0:
            model.default_schema = read.default_schema
        model.merge(read)
    return model


# --------------------------------------------------------------------------------------------
# Gate
# --------------------------------------------------------------------------------------------

MIGRATIONS_SEGMENT_RE = re.compile(r"(?:^|/)Migrations/")


def _migration_declarations(source: str) -> tuple[bool, bool]:
    """Si el C# lleva el atributo `[Migration("...")]` y si declara una clase que hereda de `Migration` (también con el
    nombre completo). EF descubre las migraciones por el atributo, no por el nombre del archivo."""
    tokens, _ = lex(source)
    attribute = inherits = False
    for index in range(1, len(tokens) - 1):
        token = tokens[index]
        if token.kind != "id" or token.value != "Migration":
            continue
        if tokens[index - 1].text == "[" and tokens[index + 1].text in ("(", "]"):
            attribute = True
        # `class X : Migration` o `: Microsoft.EntityFrameworkCore.Migrations.Migration`.
        cursor = index - 1
        while cursor >= 1 and tokens[cursor].text == "." and tokens[cursor - 1].kind == "id":
            cursor -= 2
        if tokens[cursor].text == ":" and tokens[index + 1].text in ("{", ",", "where"):
            inherits = True
    return attribute, inherits


def declares_migration(source: str) -> bool:
    """Si el C# declara una migración de EF: `[Migration("...")]` o una clase que hereda de `Migration`."""
    return any(_migration_declarations(source))


def has_migration_code(source: str) -> bool:
    """Si el C# trae código de migración: un método con `MigrationBuilder` (salvo `Down`) o una clase que hereda de
    `Migration`. El `.Designer.cs` que genera EF solo lleva `[Migration]` y `BuildTargetModel`, y el *snapshot*, `BuildModel`."""
    return any(name != "Down" for name, _, _ in builder_methods(lex(source)[0])) or _migration_declarations(source)[1]


def misplaced_migration(root: Path, head: str, status: str, path: str) -> str | None:
    """Por qué un archivo que no tiene la forma de una migración podría serlo: un .cs dentro de una carpeta Migrations
    (a cualquier profundidad) que no es el ModelSnapshot, o un .cs nuevo o editado en otra parte que declara una."""
    if not path.endswith(".cs"):
        return None
    if path.endswith("ModelSnapshot.cs"):
        # El nombre solo exime al snapshot de verdad: uno que declara una migración o trae su código se marca.
        if status in ("A", "M") and (declares_migration(source := show(root, head, path)) or has_migration_code(source)):
            return "el archivo se llama como un ModelSnapshot pero declara una migración o trae su código"
        return None
    if MIGRATIONS_SEGMENT_RE.search(path):
        return "un archivo de C# en una carpeta Migrations que no tiene la forma de una migración ni es el ModelSnapshot"
    if status in ("A", "M") and declares_migration(show(root, head, path)):
        return "el archivo declara una migración de EF ([Migration] o una clase que hereda de Migration) fuera de su lugar"
    return None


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
        views: tuple[dict[tuple[str, str], tuple[str, str]], list[str]] | None = None

        def read_views() -> tuple[dict[tuple[str, str], tuple[str, str]], list[str]]:
            # Las vistas de la base se leen una vez, y solo si un contract llega a comprobarlas.
            nonlocal views
            if views is None:
                views = view_definitions(root, base, mapped_views(root, base))
            return views

        def uses(name: str, table: str | None) -> list[str]:
            return hand_written_uses(root, base, name, table) + view_uses(read_views()[0], name, table)

        def unread_views() -> str | None:
            missing = read_views()[1]
            if not missing:
                return None
            return (
                f"NO VERIFICABLE: el código N-1 lee la vista {', '.join(missing)}, y el gate no pudo leer completa su definición vigente en "
                "las migraciones de la base (un CREATE VIEW en literales de cadena dentro de Up o de un auxiliar, sin huecos interpolados "
                "ni un `+` junto a algo que no es un literal, y sin una migración posterior que vuelva a nombrar la vista), así que no "
                "sabe qué columnas lee"
            )

        for status, path in changed_paths(root, base, head):
            match = MIGRATION_PATH_RE.match(path)
            if not match:
                shape = misplaced_migration(root, head, status, path)
                if shape:
                    problems += 1
                    print(f"{path}: NO VERIFICABLE: {shape}; una migración va en <carpeta>/Migrations/<14 dígitos>_<Nombre>.cs.")
                continue
            if status != "A":
                verb = {"M": "se editó", "D": "se borró", "T": "cambió de tipo"}.get(status, f"cambió ({status})")
                problems += 1
                print(f"{path}: la migración ya está en la base y {verb}: el esquema se corrige hacia adelante con una migración nueva (06 §9.1).")
                continue
            source = show(root, head, path)
            if match.group("designer") and not has_migration_code(source):
                continue
            reviewed += 1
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
                model = base_model(root, base, match.group("dir")) if found else None
                for operation in found:
                    gap = contract_gap(operation, model, uses) or unread_views()
                    if gap:
                        problems += 1
                        print(f"{path}:{operation.line}: {operation.what} en Up(): el contract no lo cubre: {gap}.")
                    else:
                        notices += 1
                        print(f"AVISO: {path}:{operation.line}: {operation.what} en Up(), declarado como contract y el código N-1 ya no lo usa.")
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

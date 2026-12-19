#!/usr/bin/env python3
"""Verificacion cruzada independiente del JCS de los vectores de sobre (BLK-F0-002).

Recalcula, con la biblioteca estandar de Python, la forma canonica de cada sobre de cada archivo *.json de esta carpeta
y la compara con el campo ``jcs`` que escribio la implementacion de referencia en C#. La spec (05 §5.3) dice que, en el
dominio restringido, JCS coincide con::

    json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)

asi que Python sirve de segundo implementador: si C# y Python coinciden en los ~125 sobres de cada archivo, el
canonicalizador no depende de un detalle de .NET. Tambien comprueba ``jcsSha256`` (SHA-256 de UTF-8(jcs)).

Lo que NO hace: no verifica firmas (la biblioteca estandar no trae ECDSA; eso lo hace el proyecto de pruebas .NET).

Contrato de salida (igual que tools/): 0 = todo coincide; 1 = hay diferencias o no se pudo verificar. Falla cerrado:
sin archivos, con un formato inesperado o ante cualquier error inesperado sale con 1, nunca con 0.

Uso:  python3 -I tests/vectors/envelope-v1/check_jcs_with_python.py [DIRECTORIO]
Solo biblioteca estandar de Python (3.10 o superior). Lo corre el CI en .github/workflows/ci-backend.yml (CI Backend).
"""

from __future__ import annotations

import hashlib
import json
import sys
from pathlib import Path

FORMATO = "jornada-envelope-signature-vectors/v1"
MAX_ENTERO_SEGURO = 2**53 - 1

# Tipos de negativos cuyo sobre, por construccion, esta FUERA del dominio restringido: el verificador independiente
# tambien debe detectarlos (si no, el dominio de C# y el de Python difieren).
NEGATIVOS_FUERA_DE_DOMINIO = {
    "envelope-contains-float": "flotante",
    "envelope-integer-out-of-safe-range": "entero fuera de rango",
    "envelope-non-ascii-key": "clave no ASCII",
}


class _Flotante:
    """Marca un numero con parte fraccionaria o exponente (fuera del dominio)."""

    def __init__(self, texto: str) -> None:
        self.texto = texto


class _CeroNegativo:
    """Marca el literal -0 (fuera del dominio)."""


class _ObjetoDuplicado(dict):
    """Un objeto JSON con claves repetidas (fuera del dominio)."""


def _entero(texto: str) -> object:
    return _CeroNegativo() if texto == "-0" else int(texto)


def _objeto(pares: list[tuple[str, object]]) -> dict:
    claves = [clave for clave, _ in pares]
    resultado = _ObjetoDuplicado(pares) if len(set(claves)) != len(claves) else dict(pares)
    return resultado


def _constante(texto: str) -> object:
    raise ValueError(f"constante JSON no permitida: {texto}")


def cargar(texto: str) -> object:
    """Parsea JSON marcando, en lugar de redondear, todo lo que cae fuera del dominio restringido."""
    return json.loads(
        texto,
        object_pairs_hook=_objeto,
        parse_float=_Flotante,
        parse_int=_entero,
        parse_constant=_constante,
    )


def violaciones_de_dominio(valor: object, ruta: str = "$") -> list[str]:
    """Lista, en espanol, cada razon por la que ``valor`` no esta en el dominio restringido de 05 §5.3."""
    problemas: list[str] = []
    if isinstance(valor, _Flotante):
        problemas.append(f"{ruta}: flotante {valor.texto!r} (los flotantes no existen en el dominio)")
    elif isinstance(valor, _CeroNegativo):
        problemas.append(f"{ruta}: el literal -0")
    elif isinstance(valor, bool) or valor is None:
        pass
    elif isinstance(valor, int):
        if abs(valor) > MAX_ENTERO_SEGURO:
            problemas.append(f"{ruta}: entero {valor} fuera de +/-(2^53-1)")
    elif isinstance(valor, str):
        try:
            valor.encode("utf-8")
        except UnicodeEncodeError:
            problemas.append(f"{ruta}: cadena con sustituto UTF-16 suelto")
    elif isinstance(valor, list):
        for indice, elemento in enumerate(valor):
            problemas.extend(violaciones_de_dominio(elemento, f"{ruta}[{indice}]"))
    elif isinstance(valor, dict):
        if isinstance(valor, _ObjetoDuplicado):
            problemas.append(f"{ruta}: objeto con claves duplicadas")
        for clave, elemento in valor.items():
            if not clave.isascii():
                problemas.append(f"{ruta}: clave no ASCII {clave!r}")
            problemas.extend(violaciones_de_dominio(elemento, f"{ruta}.{clave}"))
    else:
        problemas.append(f"{ruta}: tipo inesperado {type(valor).__name__}")
    return problemas


def canonico(valor: object) -> str:
    """JCS restringido de la spec, calculado como lo hace Python."""
    return json.dumps(valor, sort_keys=True, separators=(",", ":"), ensure_ascii=False)


def revisar_archivo(ruta: Path) -> tuple[list[str], int, int]:
    """Devuelve (errores, vectores positivos revisados, negativos revisados) de un archivo."""
    errores: list[str] = []
    try:
        raiz = cargar(ruta.read_text(encoding="utf-8"))
    except (OSError, ValueError) as error:
        return [f"{ruta.name}: no se pudo leer como JSON: {error}"], 0, 0

    if not isinstance(raiz, dict) or raiz.get("format") != FORMATO:
        return [f"{ruta.name}: 'format' debe ser {FORMATO!r}"], 0, 0
    vectores = raiz.get("vectors")
    negativos = raiz.get("negative")
    if not isinstance(vectores, list) or not vectores:
        return [f"{ruta.name}: 'vectors' debe ser una lista no vacia"], 0, 0
    if not isinstance(negativos, list):
        return [f"{ruta.name}: 'negative' debe ser una lista (puede estar vacia)"], 0, 0

    for indice, vector in enumerate(vectores):
        etiqueta = f"{ruta.name} vectors[{indice}]"
        if not isinstance(vector, dict):
            errores.append(f"{etiqueta}: debe ser un objeto")
            continue
        etiqueta = f"{ruta.name} {vector.get('id', f'vectors[{indice}]')}"
        sobre, jcs, huella = vector.get("envelope"), vector.get("jcs"), vector.get("jcsSha256")
        if not isinstance(sobre, dict) or not isinstance(jcs, str) or not isinstance(huella, str):
            errores.append(f"{etiqueta}: faltan 'envelope' (objeto), 'jcs' o 'jcsSha256' (cadenas)")
            continue

        fuera = violaciones_de_dominio(sobre)
        if fuera:
            errores.append(f"{etiqueta}: el sobre esta fuera del dominio restringido: " + "; ".join(fuera))
            continue

        esperado = canonico(sobre)
        if esperado != jcs:
            errores.append(f"{etiqueta}: el JCS de Python difiere del archivo\n    python:  {esperado}\n    archivo: {jcs}")
        else:
            # El JCS escrito debe ser un punto fijo: reinterpretarlo y recanonizarlo no lo cambia.
            try:
                es_punto_fijo = canonico(cargar(jcs)) == jcs
            except ValueError as error:
                errores.append(f"{etiqueta}: el 'jcs' del archivo no es JSON valido: {error}")
            else:
                if not es_punto_fijo:
                    errores.append(f"{etiqueta}: el 'jcs' del archivo no es un punto fijo de la canonicalizacion")

        calculada = hashlib.sha256(jcs.encode("utf-8")).hexdigest()
        if calculada != huella:
            errores.append(f"{etiqueta}: jcsSha256 {huella} no es el SHA-256 de UTF-8(jcs) ({calculada})")

    for indice, negativo in enumerate(negativos):
        if not isinstance(negativo, dict):
            errores.append(f"{ruta.name} negative[{indice}]: debe ser un objeto")
            continue
        tipo = negativo.get("kind")
        if tipo in NEGATIVOS_FUERA_DE_DOMINIO and not violaciones_de_dominio(negativo.get("envelope")):
            errores.append(
                f"{ruta.name} {negativo.get('id', f'negative[{indice}]')}: Python NO detecta "
                f"{NEGATIVOS_FUERA_DE_DOMINIO[tipo]} en un sobre que debia estar fuera del dominio"
            )

    return errores, len(vectores), len(negativos)


def main(argv: list[str]) -> int:
    carpeta = Path(argv[1]).resolve() if len(argv) > 1 else Path(__file__).resolve().parent
    archivos = sorted(carpeta.glob("*.json"))
    if not archivos:
        print(f"ERROR: no hay archivos *.json en {carpeta}; no se puede verificar nada.", file=sys.stderr)
        return 1

    hubo_errores = False
    total_positivos = 0
    for archivo in archivos:
        errores, positivos, negativos = revisar_archivo(archivo)
        total_positivos += positivos
        if errores:
            hubo_errores = True
            for error in errores:
                print(f"ERROR: {error}", file=sys.stderr)
        else:
            print(f"OK: {archivo.name}: {positivos} vectores positivos y {negativos} negativos coinciden con Python.")

    if hubo_errores:
        print("FALLO: hay diferencias entre el JCS de Python y el de los archivos.", file=sys.stderr)
        return 1
    print(f"Listo: {len(archivos)} archivo(s), {total_positivos} sobres con JCS y SHA-256 coincidentes.")
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv))
    except Exception as error:  # noqa: BLE001 - fallar cerrado ante cualquier error inesperado
        print(f"ERROR inesperado, no se pudo verificar: {type(error).__name__}: {error}", file=sys.stderr)
        sys.exit(1)

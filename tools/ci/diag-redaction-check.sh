#!/usr/bin/env bash
# Canario de redacción del diagnóstico de SQL Server del CI Backend (#606; hallazgo 5114920007 y recomendación 8274240016 de #607).
#
# Uso: diag-redaction-check.sh <salida-capturada> <carpeta-certificada> <carpeta-no-certificada>
#
# Corre después de `dotnet test`, con su salida capturada en un archivo que todavía no se publicó, y antes de subir las carpetas:
# - busca el marcador sintético de SqlDiagnosticsTests en la salida y en cada archivo de las dos carpetas, como texto ASCII/UTF-8 y como
#   UTF-16LE (en las dos alineaciones), leyendo archivos completos (sin `grep -q` al final de una tubería: nada de SIGPIPE);
# - la carpeta no certificada (los errorlog* crudos de #541, que SQL Server escribe en UTF-16LE) debe decodificarse entera: el archivo que
#   no se puede leer o decodificar se excluye (se borra), nunca se da por bueno;
# - si encuentra el marcador, borra las dos carpetas y la salida capturada (no se publica nada) y sale con 3;
# - en todos los casos imprime solo un resumen seguro de la salida (líneas de resultado, marcos de pila y totales), nunca la salida cruda.
set -uo pipefail

output=$1 certified=$2 legacy=$3
marker='DIAG-?SECRET-?[0-9a-f]{32}'
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# 0 si el archivo contiene el marcador en ASCII/UTF-8 o en UTF-16LE.
has_marker() {
  grep -qaE "$marker" "$1" && return 0
  iconv -c -f UTF-16LE -t UTF-8 "$1" > "$work/even" 2>/dev/null
  tail -c +2 "$1" > "$work/shifted" && iconv -c -f UTF-16LE -t UTF-8 "$work/shifted" > "$work/odd" 2>/dev/null
  grep -qaE "$marker" "$work/even" "$work/odd"
}

# La salida sin secuencias ANSI (colores de `dotnet test`: las líneas `failed` y los totales no casaban con la lista blanca y el resumen del
# CI de #607 en f9deb51f no decía qué prueba había fallado) ni retornos de carro: el resumen se arma sobre esta copia, y el marcador también
# se busca en ella, por si una secuencia lo partía.
plain="$work/plain"
if [ -f "$output" ]; then
  sed -E -e $'s/\x1B\[[0-9;?]*[ -/]*[@-~]//g' -e $'s/\x1B\][^\x07]*(\x07|\x1B\\\\)//g' -e $'s/\r$//' "$output" > "$plain"
fi

found=()
if [ -f "$plain" ] && grep -qaE "$marker" "$plain"; then found+=("salida sin ANSI"); fi
for file in "$output" "$certified"/* "$legacy"/*; do
  [ -f "$file" ] || continue
  if [ "$(dirname "$file")" = "${legacy%/}" ] && ! iconv -f UTF-16LE -t UTF-8 "$file" > "$work/strict" 2>/dev/null; then
    echo "No certificado: $(basename "$file") no se pudo leer o decodificar como UTF-16LE; se excluye."
    rm -f "$file"
    continue
  fi
  if has_marker "$file"; then found+=("$(basename "$file")"); fi
done

# Resumen seguro: solo líneas que casan con la lista blanca, y nunca una con el marcador.
# shellcheck disable=SC2016 # las comillas invertidas de los patrones son literales (nombres genéricos de .NET)
summary() {
  [ -f "$plain" ] || return 0
  grep -aE \
    -e '^[[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*( \([0-9a-z .]+\))?$' \
    -e '^[[:space:]]+at [A-Za-z_][A-Za-z0-9_.+<>`,]*\([A-Za-z0-9_.,<>` ]*\)( in [A-Za-z0-9_./-]+:line [0-9]+)?$' \
    -e '^[[:space:]]*(error|total|failed|succeeded|skipped): [0-9]+$' \
    -e '^[[:space:]]*duration: [0-9a-z ]+$' \
    "$plain" > "$work/summary"
  # Filas de una [Theory]: el nombre del método sí, los argumentos nunca (podrían traer datos); se reemplazan por (…).
  grep -aE '^[[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*\(.*\)( \([0-9a-z .]+\))?$' "$plain" \
    | sed -E -e 's/^([[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*)\(.*\)( \([0-9a-z .]+\))$/\1(…)\3/' \
             -e 't' -e 's/^([[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*)\(.*\)$/\1(…)/' >> "$work/summary" || true
  grep -avE "$marker" "$work/summary"
  # Cuántas líneas de resultado `failed` no pudo mostrar la lista blanca (un formato nuevo): solo el número, nunca la línea.
  local all shown
  all=$(grep -acE '^[[:space:]]*failed [^:]' "$plain" || true)
  shown=$(grep -acE '^[[:space:]]*failed [^:]' "$work/summary" || true)
  if [ "$all" -gt "$shown" ]; then echo "failed lines not shown: $((all - shown))"; fi
  return 0
}

echo "Resumen de las pruebas (solo líneas de la lista blanca; la salida completa no se publica):"
summary
if [ "${#found[@]}" -gt 0 ]; then
  rm -rf "$certified" "$legacy" "$output"
  echo "::error::El marcador sintético del diagnóstico llegó a: ${found[*]}. No se publica la salida ni el artefacto."
  exit 3
fi
echo "Canario de redacción: sin marcador."

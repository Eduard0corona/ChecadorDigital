#!/usr/bin/env bash
# Canario de redacción del diagnóstico de SQL Server del CI Backend (#606; hallazgo 5114920007, recomendación 8274240016 y recomendación
# técnica del asistente autorizado por Eduardo, comentario 8276268078, de #607).
#
# Uso: TESTS_CODE=<código de las pruebas> diag-redaction-check.sh <salida-capturada> <carpeta-certificada> <carpeta-no-certificada> <snapshot>
#
# Corre cuando las pruebas y el muestreador ya se detuvieron, antes de publicar nada:
# - copia las carpetas a un snapshot cerrado (<snapshot>/sql-diagnostico y <snapshot>/sql-errorlog-no-certificado), lo revisa y es lo único
#   que se sube: una escritura tardía en las carpetas de origen no llega al artefacto;
# - la certificada solo admite su inventario; un errorlog* va a la no certificada, y cualquier otro archivo hace fallar cerrado;
# - cada inspección da encontrado, ausente o fallida: busca el marcador en ASCII/UTF-8 y en UTF-16LE (dos alineaciones), en archivos
#   completos y en la salida sin ANSI. Un errorlog* que no se lee o no se decodifica se excluye; una inspección fallida en la certificada o
#   en la salida falla cerrado;
# - imprime solo un resumen seguro de la salida, nunca la salida cruda.
# Sale con 0 (certificado), 5 (limpio pero parcial: las pruebas no terminaron; no certificado), 3 (marcador) o 4 (inspección fallida).
# Con 3 y 4 borra el snapshot y la salida: no queda nada que publicar.
set -uo pipefail

output=$1 certified=$2 legacy=$3 snapshot=$4
marker='DIAG-?SECRET-?[0-9a-f]{32}'
allowed=' xevents.txt ring-buffers.txt sql-errors.txt wait-stats.txt server.txt sql-image.txt sec006.txt runner-load.txt '
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
found=() failures=() partial=0 why=""

# 0 encontrado, 1 ausente, 2 inspección fallida (con el paso y su código en $why, nunca el contenido).
inspect() {
  local rc
  why="lectura"
  [ -f "$1" ] && [ -r "$1" ] || return 2
  grep -qaE "$marker" "$1"; rc=$?
  [ "$rc" -eq 1 ] || { why="grep:$rc"; return $((rc == 0 ? 0 : 2)); }
  iconv -c -f UTF-16LE -t UTF-8 "$1" > "$work/even" 2> /dev/null; rc=$?
  [ "$rc" -le 1 ] || { why="iconv:$rc"; return 2; }
  tail -c +2 "$1" > "$work/shifted"; rc=$?
  [ "$rc" -eq 0 ] || { why="tail:$rc"; return 2; }
  iconv -c -f UTF-16LE -t UTF-8 "$work/shifted" > "$work/odd" 2> /dev/null; rc=$?
  [ "$rc" -le 1 ] || { why="iconv:$rc"; return 2; }
  grep -qaE "$marker" "$work/even" "$work/odd"; rc=$?
  [ "$rc" -le 1 ] || { why="grep:$rc"; return 2; }
  return "$rc"
}

# El snapshot cerrado.
snap_c="$snapshot/sql-diagnostico" snap_l="$snapshot/sql-errorlog-no-certificado"
{ rm -rf "$snapshot" && mkdir -p "$snap_c" "$snap_l"; } || failures+=("snapshot")
for file in "$certified"/* "$legacy"/*; do
  [ -e "$file" ] || continue
  name=$(basename "$file")
  case "$name" in
    errorlog*) target=$snap_l ;;
    *) if [ "$(dirname "$file")" != "${certified%/}" ] || [[ "$allowed" != *" $name "* ]]; then
         failures+=("inventario:$(printf '%s' "$name" | tr -c 'A-Za-z0-9._-' '_')")
         continue
       fi
       target=$snap_c ;;
  esac
  cp "$file" "$target/" 2> /dev/null || failures+=("copia:$?")
done

# La salida sin secuencias ANSI ni retornos de carro: el resumen se arma sobre ella y el marcador se busca también ahí.
plain="$work/plain"
# Lista blanca de corridas completas (hallazgos 5115471663 y 5115482242 de la revisión de #610): con Microsoft.Testing.Platform, 0 es éxito y
# 2 es que alguna prueba falló; cualquier otro código (TESTS_CODE ausente, 98 sin presupuesto, 124/137 del límite, 143 por cancelación,
# 3/7/8/13 de MTP, 125-127 de timeout) dice que las pruebas no terminaron, y la evidencia queda como parcial, nunca certificada.
case "${TESTS_CODE:-ausente}" in 0 | 2) ;; *) partial=1 ;; esac
if [ -f "$output" ]; then
  sed -E -e $'s/\x1B\[[0-9;?]*[ -/]*[@-~]//g' -e $'s/\x1B\][^\x07]*(\x07|\x1B\\\\)//g' -e $'s/\r$//' "$output" > "$plain" || failures+=("sed:$?")
  for file in "$output" "$plain"; do
    inspect "$file"
    case $? in 0) found+=("salida") ;; 2) failures+=("salida:$why") ;; esac
  done
else
  partial=1
fi
for file in "$snap_l"/*; do
  [ -e "$file" ] || continue
  if ! iconv -f UTF-16LE -t UTF-8 "$file" > /dev/null 2>&1; then
    echo "No certificado: $(basename "$file") no se pudo leer o decodificar como UTF-16LE; se excluye."
    rm -rf "$file"
    continue
  fi
  inspect "$file"
  case $? in 0) found+=("$(basename "$file")") ;; 2) echo "No certificado: $(basename "$file") excluido ($why)." && rm -rf "$file" ;; esac
done
for file in "$snap_c"/*; do
  [ -e "$file" ] || continue
  inspect "$file"
  case $? in 0) found+=("$(basename "$file")") ;; 2) failures+=("$(basename "$file"):$why") ;; esac
done

# Resumen seguro: solo líneas que casan con la lista blanca, y nunca una con el marcador.
# shellcheck disable=SC2016 # las comillas invertidas de los patrones son literales (nombres genéricos de .NET)
summary() {
  [ -s "$plain" ] || return 0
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
  if [ "$partial" = 1 ] && [ "$all" -eq 0 ]; then echo "Cancelación sin ninguna prueba fallida en la salida parcial."; fi
  return 0
}

echo "Resumen de las pruebas (solo líneas de la lista blanca; la salida completa no se publica):"
summary
if [ "${#found[@]}" -gt 0 ]; then
  rm -rf "$snapshot" "$output"
  echo "::error::El marcador sintético del diagnóstico llegó a: ${found[*]}. No se publica la salida ni el artefacto."
  exit 3
fi
if [ "${#failures[@]}" -gt 0 ]; then
  rm -rf "$snapshot" "$output"
  echo "::error::Inspección fallida (${failures[*]}): no se publica el diagnóstico."
  exit 4
fi
if [ "$partial" = 1 ]; then
  echo "parcial: las pruebas no terminaron (código ${TESTS_CODE:-ausente}); evidencia no certificada." > "$snap_c/PARCIAL-NO-CERTIFICADO.txt"
  echo "Canario: sin marcador en una evidencia parcial (las pruebas no terminaron); no certificada."
  exit 5
fi
echo "Canario de redacción: sin marcador."

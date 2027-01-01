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
# - solo copia archivos regulares de las dos carpetas (recomendación técnica del asistente autorizado por Eduardo, comentario 8276803523 de
#   #610): un enlace simbólico (también roto), un FIFO, un dispositivo o un subdirectorio no se sigue ni se lee; la copia y la inspección
#   están acotadas en bytes (DIAG_MAX_BYTES, 64 MiB) y tiempo, y los diagnósticos dicen categorías y cuentas, nunca un nombre de archivo;
# - no afirma que no haya secretos: solo que el marcador sintético no apareció en lo revisado.
# Sale con 0 (certificado), 5 (limpio pero parcial: las pruebas no terminaron; no certificado), 3 (marcador) o 4 (inspección fallida).
# Con 3 y 4 borra el snapshot y la salida: no queda nada que publicar.
set -uo pipefail

output=$1 certified=$2 legacy=$3 snapshot=$4
marker='DIAG-?SECRET-?[0-9a-f]{32}'
allowed=' xevents.txt ring-buffers.txt sql-errors.txt wait-stats.txt server.txt sql-image.txt sec006.txt runner-load.txt '
max_bytes=${DIAG_MAX_BYTES:-67108864}
# La salida de dotnet test de toda la suite es más grande que un archivo del diagnóstico: su propio tope (en f9deb51f, con 64 MiB, el canario
# no pudo leerla y no publicó nada).
max_output_bytes=${DIAG_MAX_OUTPUT_BYTES:-1073741824}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
found=() failures=() partial=0 why="" excluded=0

# Las carpetas de origen y el snapshot: directorios reales (no enlaces), acreditados por el workflow.
for dir in "$certified" "$legacy"; do
  if [ -L "$dir" ] || ! [ -d "$dir" ]; then failures+=("carpeta-no-valida"); fi
done
if [ -L "$snapshot" ]; then failures+=("snapshot-enlace"); fi

# Un archivo regular (no enlace), dentro del tope de bytes.
# Con un segundo argumento, ese tope en vez de max_bytes. Deja en $why si falló por tamaño.
regular() {
  local limit=${2:-$max_bytes} size
  [ ! -L "$1" ] && [ -f "$1" ] || { why="no-regular"; return 1; }
  size=$(stat -c %s -- "$1" 2> /dev/null) || { why="stat"; return 1; }
  [ "$size" -le "$limit" ] || { why="tamaño"; return 1; }
}

# 0 encontrado, 1 ausente, 2 inspección fallida (con el paso y su código en $why, nunca el contenido).
inspect() {
  local rc
  regular "$1" "${2:-}" || return 2
  why="lectura"
  [ -r "$1" ] || return 2
  timeout 60s grep -qaE "$marker" "$1"; rc=$?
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
inventory=0 irregular=0 copies=0
for file in "$certified"/* "$legacy"/*; do
  [ -e "$file" ] || [ -L "$file" ] || continue
  name=$(basename -- "$file")
  case "$name" in
    errorlog*) target=$snap_l ;;
    *) if [ "$(dirname -- "$file")" != "${certified%/}" ] || [[ "$allowed" != *" $name "* ]]; then
         inventory=$((inventory + 1))
         continue
       fi
       target=$snap_c ;;
  esac
  if ! regular "$file"; then
    # En la no certificada se excluye; en la certificada falla cerrado. Nunca se sigue ni se lee.
    if [ "$target" = "$snap_l" ]; then excluded=$((excluded + 1)); else irregular=$((irregular + 1)); fi
    continue
  fi
  if ! timeout 60s cp -P -- "$file" "$target/" 2> /dev/null; then
    # Un errorlog* que no se puede copiar (p. ej. ilegible para el runner) se excluye, como promete el encabezado; uno certificado falla
    # cerrado (hallazgo 5115828794 de la revisión de #610). Lo que la copia fallida dejara a medias no se publica.
    if [ "$target" = "$snap_l" ]; then
      excluded=$((excluded + 1))
      rm -rf -- "${target:?}/$name"
    else
      copies=$((copies + 1))
    fi
  fi
done
[ "$inventory" -eq 0 ] || failures+=("inventario:$inventory")
[ "$irregular" -eq 0 ] || failures+=("no-regular:$irregular")
[ "$copies" -eq 0 ] || failures+=("copia:$copies")

# La salida sin secuencias ANSI ni retornos de carro: el resumen se arma sobre ella y el marcador se busca también ahí.
plain="$work/plain"
# Lista blanca de corridas completas (hallazgos 5115471663 y 5115482242 de la revisión de #610): con Microsoft.Testing.Platform, 0 es éxito y
# 2 es que alguna prueba falló; cualquier otro código (TESTS_CODE ausente, 98 sin presupuesto, 124/137 del límite, 143 por cancelación,
# 3/7/8/13 de MTP, 125-127 de timeout) dice que las pruebas no terminaron, y la evidencia queda como parcial, nunca certificada.
case "${TESTS_CODE:-ausente}" in 0 | 2) ;; *) partial=1 ;; esac
if [ -L "$output" ]; then
  failures+=("salida-enlace")
elif [ -f "$output" ]; then
  sed -E -e $'s/\x1B\[[0-9;?]*[ -/]*[@-~]//g' -e $'s/\x1B\][^\x07]*(\x07|\x1B\\\\)//g' -e $'s/\r$//' "$output" > "$plain" || failures+=("sed:$?")
  for file in "$output" "$plain"; do
    inspect "$file" "$max_output_bytes"
    case $? in 0) found+=("salida") ;; 2) failures+=("salida:$why") ;; esac
  done
else
  partial=1
fi
# Como en la copia (hallazgo 5115813317 de la revisión de #610): un enlace roto que dejara una escritura tardía entre regular y cp -P no se salta;
# regular (dentro de inspect) lo rechaza: en la no certificada se excluye y se borra, en la certificada falla cerrado.
for file in "$snap_l"/*; do
  [ -e "$file" ] || [ -L "$file" ] || continue
  if [ -L "$file" ] || ! timeout 60s iconv -f UTF-16LE -t UTF-8 "$file" > /dev/null 2>&1; then
    excluded=$((excluded + 1))
    rm -rf "$file"
    continue
  fi
  inspect "$file"
  case $? in 0) found+=("no-certificada") ;; 2) excluded=$((excluded + 1)) && rm -rf "$file" ;; esac
done
[ "$excluded" -eq 0 ] || echo "No certificado: ${excluded} errorlog excluido(s) (no regular, demasiado grande, ilegible o no decodificable); nunca se publican."
for file in "$snap_c"/*; do
  [ -e "$file" ] || [ -L "$file" ] || continue
  # Solo nombres del inventario llegan aquí, así que el nombre se puede decir.
  inspect "$file"
  case $? in 0) found+=("certificada:$(basename -- "$file")") ;; 2) failures+=("$(basename -- "$file"):$why") ;; esac
done

# Resumen seguro: solo líneas que casan con la lista blanca, y nunca una con el marcador.
# shellcheck disable=SC2016 # las comillas invertidas de los patrones son literales (nombres genéricos de .NET)
summary() {
  [ -s "$plain" ] || return 0
  grep -aE \
    -e '^[[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*( \([0-9a-z .]+\))?$' \
    -e '^[[:space:]]+at [A-Za-z_][A-Za-z0-9_.+<>`,]*\([A-Za-z0-9_.,<>` ]*\)( in [A-Za-z0-9_./-]+:(line )?[0-9]+)?$' \
    -e '^[[:space:]]*(error|total|failed|succeeded|skipped): [0-9]+$' \
    -e '^[[:space:]]*duration: [0-9a-z ]+$' \
    "$plain" > "$work/summary"
  # Filas de una [Theory]: el nombre del método sí, los argumentos nunca (podrían traer datos); se reemplazan por (…).
  grep -aE '^[[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*\(.*\)( \([0-9a-z .]+\))?$' "$plain" \
    | sed -E -e 's/^([[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*)\(.*\)( \([0-9a-z .]+\))$/\1(…)\3/' \
             -e 't' -e 's/^([[:space:]]*(failed|skipped) [A-Za-z_][A-Za-z0-9_.+`]*)\(.*\)$/\1(…)/' >> "$work/summary" || true
  # El tipo de la excepción de una prueba que falló: solo el tipo, nunca el mensaje. Microsoft.Testing.Platform imprime «Tipo : mensaje» para las
  # de Shouldly y «Xunit.MicrosoftTestingPlatform.XunitException: Tipo : mensaje» para las demás (verificado en local; en 9c273745 faltó el tipo).
  grep -aE '^[[:space:]]*(Xunit\.MicrosoftTestingPlatform\.XunitException: )?[A-Za-z_][A-Za-z0-9_.]*(Exception|Error) :' "$plain" \
    | sed -E 's/^([[:space:]]*)(Xunit\.MicrosoftTestingPlatform\.XunitException: )?([A-Za-z_][A-Za-z0-9_.]*(Exception|Error)) :.*$/\1\3/' >> "$work/summary" || true
  # Las líneas de etapa que una prueba escribe a propósito, solo con su forma exacta: una etapa de la lista, un identificador de tipo y pares
  # número:clase, con número negativo para los del cliente como el timeout -2 (recomendación técnica del asistente autorizado por Eduardo, comentario 8279766873). Una línea de otra forma no se publica.
  local stages='fixture-active|create-database|prepare|error|block|wait-events|rollback|assert|waiter|drop-database'
  # Contadores opcionales, solo números con claves de una lista cerrada: cuántos eventos pasan cada filtro de la prueba (nunca su texto).
  local keys='ev|err|err50000|errdb|errspid|errsince|blk|blkdb|blkspids|all|allsince|allerr'
  grep -aE "^[[:space:]]*diagnosis-probe: stage=($stages); type=[A-Za-z_][A-Za-z0-9_.]{0,199}; numbers=(-?[0-9]{1,6}:[0-9]{1,2}(,-?[0-9]{1,6}:[0-9]{1,2}){0,15})?(; counts=($keys):[0-9]{1,7}(,($keys):[0-9]{1,7}){0,15})?\$" \
    "$plain" >> "$work/summary" || true
  grep -avE "$marker" "$work/summary"
  # Cuántas líneas de resultado `failed` no pudo mostrar la lista blanca (un formato nuevo): solo el número, nunca la línea.
  local all shown
  all=$(grep -acE '^[[:space:]]*failed [^:]' "$plain" || true)
  shown=$(grep -acE '^[[:space:]]*failed [^:]' "$work/summary" || true)
  if [ "$all" -gt "$shown" ]; then echo "failed lines not shown: $((all - shown))"; fi
  if [ "$partial" = 1 ] && [ "$all" -eq 0 ]; then echo "Cancelación sin ninguna prueba fallida en la salida parcial."; fi
  slowest
  classes
  assemblies
  return 0
}

# La suma por clase de prueba, sobre las mismas filas ya proyectadas por slowest() (nombre y ms; nunca los argumentos): la clase es el nombre
# sin el último segmento. En xUnit cada clase es su propia colección por omisión y sus pruebas corren en serie, así que la suma aproxima lo que
# tarda la clase, sin su fixture ni la espera por hilos; no es tiempo de pared del job (recomendación técnica del asistente autorizado por
# Eduardo, comentario 8285320681; decisión del dueño: medir por clase antes de repartir).
classes() {
  [ -s "$work/slowest" ] || return 0
  # Cada fila agrupada se marca en la primera columna para reconciliar el conteo: agrupadas + no agrupables = filas del ranking (8292816744).
  awk -F '\t' '{
      n = $2; sub(/\(…\)$/, "", n)
      if (!match(n, /\.[^.]+$/)) { skipped++; next }
      c = substr(n, 1, RSTART - 1); ms[c] += $1; count[c]++; grouped++
    } END {
      printf "#\t%d\t%d\n", grouped, skipped
      for (c in ms) printf "%d\t%s\t%d\n", ms[c], c, count[c]
    }' "$work/slowest" > "$work/classes.raw" || true
  local grouped skipped total
  grouped=$(awk -F '\t' '$1 == "#" { print $2 + 0 }' "$work/classes.raw")
  skipped=$(awk -F '\t' '$1 == "#" { print $3 + 0 }' "$work/classes.raw")
  awk -F '\t' '$1 != "#"' "$work/classes.raw" | grep -avE "$marker" | sort -t "$(printf '\t')" -k1,1nr -k2,2 > "$work/classes" || true
  total=$(wc -l < "$work/classes" | tr -d ' ')
  if [ "$total" -eq 0 ]; then
    echo "Clases: cobertura desconocida (ninguna fila del ranking tiene clase; no agrupables ${skipped:-0})."
    return 0
  fi
  echo "Clases (duraciones observadas, sumadas por el prefijo del nombre; ms; en serie dentro de la clase, sin fixture; no es tiempo de pared ni un inventario completo): filas agrupadas ${grouped:-0}, no agrupables ${skipped:-0}; $total clases$([ "$total" -gt 40 ] && echo ', se muestran 40')$([ "$partial" = 1 ] && echo '; parcial: solo las pruebas que terminaron')."
  head -n 40 "$work/classes" | awk -F '\t' '{ printf "  class %d %s %d\n", $1, $2, $3 }'
}

# El tiempo de pared de cada ensamblado de pruebas, como lo imprime Microsoft.Testing.Platform al cerrarlo («<ruta>/<Nombre>.dll (<tfm>|<arq>)
# passed|failed … (<duración>)»): solo el nombre del ensamblado y los milisegundos, nunca la ruta ni otra cosa de la línea. Los ensamblados
# corren en paralelo, así que el tiempo del job lo marca el más largo (recomendación técnica del asistente autorizado por Eduardo, comentario
# 8285320681: medir por proyecto antes de optimizar).
assemblies() {
  local duration='(([0-9]+(h|ms|m|s)) ?){1,4}'
  grep -aE "^[^[:space:]].*/[A-Za-z_][A-Za-z0-9_.]*\.dll \([A-Za-z0-9.|]+\) (passed|failed)( with [0-9]+ error\(s\))? \($duration\)\$" "$plain" \
    | sed -E "s#^.*/([A-Za-z_][A-Za-z0-9_.]*)\.dll \([A-Za-z0-9.|]+\) (passed|failed)( with [0-9]+ error\(s\))? \(($duration)\)\$#\1\t\2\t\4#" \
    | awk -F '\t' 'NF == 3 {
        d = $3; gsub(/ /, "", d); ms = 0
        while (d != "") {
          if (match(d, /^[0-9]+ms/)) { ms += substr(d, 1, RLENGTH - 2) + 0 }
          else if (match(d, /^[0-9]+h/)) { ms += substr(d, 1, RLENGTH - 1) * 3600000 }
          else if (match(d, /^[0-9]+m/)) { ms += substr(d, 1, RLENGTH - 1) * 60000 }
          else if (match(d, /^[0-9]+s/)) { ms += substr(d, 1, RLENGTH - 1) * 1000 }
          else { ms = -1; break }
          d = substr(d, RLENGTH + 1)
        }
        if (ms >= 0) printf "%d\t%s\t%s\n", ms, $1, $2
      }' \
    | grep -avE "$marker" | sort -t "$(printf '\t')" -k1,1nr -k2,2 > "$work/assemblies" || true
  # Inventario de la misma salida: los ensamblados que arrancaron («Running tests from <ruta>/<Nombre>.dll …»). Los que arrancaron y no cerraron
  # se dicen por nombre, sin ruta y sin inferir su resultado (recomendación técnica del asistente autorizado por Eduardo, comentario 8287120925).
  grep -aE '^Running tests from [^[:space:]]*/[A-Za-z_][A-Za-z0-9_.]*\.dll( |$)' "$plain" \
    | sed -E 's#^Running tests from [^[:space:]]*/([A-Za-z_][A-Za-z0-9_.]*)\.dll( .*)?$#\1#' | grep -avE "$marker" | sort -u > "$work/started" || true
  # Cerrado es cualquier línea de cierre leída, aunque su duración no se pueda proyectar: un cierre omitido no convierte al ensamblado en no
  # finalizado (revisión 5118051142).
  grep -aE '^[^[:space:]].*/[A-Za-z_][A-Za-z0-9_.]*\.dll \([^)]*\) (passed|failed)' "$plain" \
    | sed -E 's#^[^[:space:]].*/([A-Za-z_][A-Za-z0-9_.]*)\.dll \([^)]*\) (passed|failed).*$#\1#' | grep -avE "$marker" | sort -u > "$work/finished" || true
  local closing parsed started unfinished
  closing=$(grep -acE '^[^[:space:]].*\.dll \([^)]*\) (passed|failed)' "$plain" || true)
  parsed=$(wc -l < "$work/assemblies" | tr -d ' ')
  started=$(wc -l < "$work/started" | tr -d ' ')
  unfinished=$(comm -23 "$work/started" "$work/finished")
  [ "$closing" -gt 0 ] || [ "$started" -gt 0 ] || return 0
  echo "Ensamblados (tiempo de pared, ms; corren en paralelo y el más largo es solo una cota inferior del tramo de pruebas): cierres leídos $parsed, omitidos $((closing - parsed))$([ "$parsed" -gt 50 ] && echo ', se muestran 50')$([ "$partial" = 1 ] && echo '; parcial: solo los que cerraron')."
  head -n 50 "$work/assemblies" | awk -F '\t' '{ printf "  assembly %d %s %s\n", $1, $2, $3 }'
  if [ "$started" -eq 0 ]; then
    echo "  inventario de ensamblados: desconocido (la salida no dice cuáles arrancaron)."
  elif [ -n "$unfinished" ]; then
    printf '%s\n' "$unfinished" | awk '{ printf "  assembly-unfinished %s\n", $1 }'
  fi
}

# Las pruebas más lentas (dotnet test con --output Detailed imprime cada una con su duración). Se proyecta antes de cualquier otro paso: solo el
# nombre (identificador de .NET), una marca T si era una fila de [Theory] y la duración final; los argumentos nunca se copian, ni a un
# archivo intermedio. Las unidades se leen token por token (h, m, s, ms, con o sin espacios); una línea de resultado que no casa se cuenta como
# omitida, nunca se imprime (recomendación técnica del asistente autorizado por Eduardo, comentario 8285320681). El top es orientativo: con
# pruebas en paralelo la suma de duraciones no es el tiempo de pared.
slowest() {
  local top=${DIAG_SLOWEST:-25} name='[A-Za-z_][A-Za-z0-9_.+`]*' duration='(([0-9]+(h|ms|m|s)) ?){1,4}'
  case "$top" in '' | *[!0-9]* | 0*) top=25 ;; esac
  [ "$top" -le 100 ] || top=100
  grep -aE "^[[:space:]]*(passed|failed) $name(\\(.*\\))? \\($duration\\)\$" "$plain" \
    | sed -E -e "s/^[[:space:]]*(passed|failed) ($name)\\(.*\\) \\(($duration)\\)\$/\\2\tT\t\\3/" -e 't' \
             -e "s/^[[:space:]]*(passed|failed) ($name) \\(($duration)\\)\$/\\2\t\t\\3/" \
    | awk -F '\t' 'NF == 3 && $1 != "" && $3 != "" {
        d = $3; gsub(/ /, "", d); ms = 0
        while (d != "") {
          if (match(d, /^[0-9]+ms/)) { ms += substr(d, 1, RLENGTH - 2) + 0 }
          else if (match(d, /^[0-9]+h/)) { ms += substr(d, 1, RLENGTH - 1) * 3600000 }
          else if (match(d, /^[0-9]+m/)) { ms += substr(d, 1, RLENGTH - 1) * 60000 }
          else if (match(d, /^[0-9]+s/)) { ms += substr(d, 1, RLENGTH - 1) * 1000 }
          else { ms = -1; break }
          d = substr(d, RLENGTH + 1)
        }
        if (ms >= 0) printf "%d\t%s%s\n", ms, $1, ($2 == "T" ? "(…)" : "")
      }' \
    | grep -avE "$marker" | sort -t "$(printf '\t')" -k1,1nr -k2,2 > "$work/slowest" || true
  local results parsed
  results=$(grep -acE '^[[:space:]]*(passed|failed) [^:]' "$plain" || true)
  parsed=$(wc -l < "$work/slowest" | tr -d ' ')
  [ "$results" -gt 0 ] || return 0
  echo "Pruebas más lentas (ms; orientativo, no es tiempo de pared): filas leídas $parsed, omitidas $((results - parsed))$([ "$partial" = 1 ] && echo '; ranking parcial (las pruebas no terminaron)')."
  head -n "$top" "$work/slowest" | awk -F '\t' '{ printf "  slowest %d %s\n", $1, $2 }'
}

[ -f "$plain" ] && echo "Salida capturada: $(stat -c %s -- "$output" 2> /dev/null || echo 0) bytes."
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

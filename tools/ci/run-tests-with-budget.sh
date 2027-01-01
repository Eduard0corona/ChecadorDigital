#!/usr/bin/env bash
# Corre las pruebas con el límite que le queda al job, sin subir el suyo (recomendación técnica del asistente autorizado por Eduardo,
# comentario 8276268078, sobre #607): presupuesto = fin del job - ahora - reserva (canario, subida y pasos posteriores) - gracia de
# --kill-after. Si no es mayor que 0 no corre el comando: `timeout 0s` lo dejaría sin límite y un negativo falla.
#
# Uso: run-tests-with-budget.sh <fin-del-job-epoch> <reserva-s> <gracia-s> <salida> <comando...>
# Sale con el código real del comando; 124 si el límite lo paró con TERM, 137 si hubo que matarlo con KILL, 98 si el presupuesto ya estaba
# agotado (la salida no se crea: el canario marca la evidencia como parcial).
set -uo pipefail

deadline=$1 reserve=$2 grace=$3 output=$4
shift 4
start=$(date +%s)
budget=$((deadline - start - reserve - grace))
if [ "$budget" -le 0 ]; then
  echo "::error::Presupuesto agotado antes de las pruebas (${budget} s): no se corren."
  exit 98
fi

timeout --signal=TERM --kill-after="${grace}s" "${budget}s" "$@" > "$output" 2>&1
code=$?
echo "Duración de las pruebas: $(($(date +%s) - start)) s de un límite de ${budget} s; código ${code}."
case $code in
  124) echo "::error::Las pruebas alcanzaron su límite de ${budget} s y se detuvieron con TERM." ;;
  137) echo "::error::Las pruebas no terminaron con TERM y se mataron con KILL tras ${grace} s de gracia." ;;
esac
exit "$code"

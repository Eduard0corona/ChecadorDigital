# tzdb de prueba (BLK-F1-004, parte 4f-2b)

| Archivo | Origen | SHA-256 |
|---|---|---|
| `tzdb2022a.nzd` | `https://nodatime.org/tzdb/tzdb2022a.nzd`, descargado el 4-dic-2026 | `8229649d46e4d2cd6e730c70242a23c052c6c023eed9d45843931fd4a1c58d7c` |

Es la tzdb 2022a de IANA compilada por NodaTime. Los datos de la tzdb son de dominio público y el formato `.nzd` es de NodaTime (Apache-2.0). Solo la leen las pruebas: no se despliega ni se distribuye.

Sirve porque es **anterior a la Ley de los Husos Horarios** (DOF 28-oct-2022). En ella la Ciudad de México todavía tiene horario de verano y no existe `America/Ciudad_Juarez`, así que:

- su versión y sus desplazamientos difieren de los de la tzdb embebida en NodaTime. `JornadaTzdbTests` comprueba con ella que las zonas salen de la tzdb elegida y no de la embebida;
- la suite de TST-116 la rechaza con razones reales. `TzdbUpdateTests` comprueba que el job no la publica y que una instancia no la carga.

No se reemplaza por una versión más nueva: las pruebas dependen de que sea anterior a 2022.

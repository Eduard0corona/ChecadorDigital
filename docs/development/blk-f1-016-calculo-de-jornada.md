# BLK-F1-016 — Cálculo de jornada diaria: motor puro (Attendance)

> **Estado (6-dic-2026):** en curso. La parte 16a es este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-010. Los bloques de F1 se integran en serie. BLK-F1-011 a BLK-F1-015 se saltan por ahora: BLK-F1-011 necesita credenciales de Play Integrity y atestación nativa, y BLK-F1-015 una cuenta WORM real en *staging*. BLK-F1-016 solo depende de BLK-F1-004 y BLK-F1-006, ya en `main`.
>
> El bloque (10 BLK-F1-016) entrega `WorkdayCalculator.Calculate(inputs, ruleSet) → WorkdayResult`, puro (sin E/S, sin reloj, sin base de datos), en partes, cada una en su PR:
>
> 1. **16a** (§1): el emparejamiento. El proyecto de pruebas `Jornada.Modules.Attendance.Tests`, el conjunto vigente (RN-020), el orden y desempate (RN-021), la máquina de estados que convierte marcajes en tramos, pausas y anomalías (RN-022) y `Gross_d` (RN-027). Propiedades INV-02 y la parte de INV-01 que le toca al emparejamiento.
> 2. **16b**: pausas y horas efectivas. RN-026 (si una pausa computa, la pausa programada sin marcar, `BreakNotRecorded`, `BreakOverrun`), RN-027 (`NonComp_d`, `EarlyExcl_d`, `W_d`, `ProvisionalMinutes`, `DisputedMinutes`) y RN-029 (el piso a minutos una sola vez por concepto, INV-06). Hace falta conocer las pausas programadas con su tipo, ventana, minutos esperados, `punchRequired` y si computan: hoy `ScheduledHours` (Scheduling.Contracts) solo publica las partes descontadas. La 16b propone agregar las pausas a ese contrato.
> 3. **16c**: fecha de jornada y agrupación. RN-004 (turnos candidatos de d−1, d y d+1, ventana de asociación), RN-005 (turno partido, hueco, `DoubleShift` y `Ordinal`, vencimiento de la jornada abierta, `ClockOut` tardío), RN-002/RN-003 (la zona queda fija desde el primer `ClockIn`) y RN-024 (reinsertar y recalcular d−1..d+1).
> 4. **16d**: clasificación, límite, banderas y la fachada. RN-045 (`WorkdayType` del horario y `ActualWorkdayType` real, con `WorkdayClassifier` de Scheduling.Contracts), RN-046 (`L_d` con el catálogo vigente y menores de 16), RN-044 (sin horario), RN-030 y RN-031 (banderas `Open`, `Incomplete`, `Provisional`, `Corrected`, `Disputed`, `NoAgreement`, `Exempt`), RN-140 y RN-241 como entradas, y `WorkdayCalculator.Calculate`. Propiedades INV-04 e INV-07.
> 5. **16e**: casos legales y cierre. *Fixtures* YAML `tests/fixtures/legal/CP-01.yaml`…`CP-03.yaml` con su *runner* (formato de 11 §3.2), TST-001 y TST-003 (parte `W_d`/clasificación), TST-002, TST-078 completo (las 12 zonas, la propiedad y el viajero Tijuana → CDMX), y la cobertura y la mutación del motor medidas.
>
> Fuera del bloque (10 BLK-F1-016): retardos (BLK-F2-005), extra (BLK-F2-011), ausencias y faltas (BLK-F2-010), alertas RN-028/RN-032 (BLK-F2-011). La persistencia de `att.WorkdayRecord`, la cola de recálculo y la detección de faltantes son de BLK-F1-017.

## 1. Emparejamiento (parte 16a)

| Qué | Dónde | Cómo |
|---|---|---|
| Marcaje como lo lee el motor (RN-020, RN-162) | `Attendance/Domain/Workdays/WorkdayPunch.cs` | Id, tipo, hora vigente, `ServerReceivedAt`, estado vigente y las marcas `Corrected` y `Disputed`. `Provisional` es `UnderReview` (RN-030). El motor no lee marcajes ni correcciones: recibe el valor vigente ya resuelto. |
| Orden y desempate (RN-021) | `PunchOrder.cs` | Por hora vigente, luego por el rango del tipo (`ClockIn` 0, `BreakEnd` 1, `BreakStart` 2, `ClockOut` 3), luego por `ServerReceivedAt`, luego por `PunchId`. Un tipo desconocido se rechaza. |
| Emparejamiento (RN-022) | `PunchPairing.cs`, `Pairing`, `WorkSegment`, `TakenBreak`, `PairingAnomaly` (`MissingPunch`, `OutOfSequence`) | Quita los invalidados (RN-020), ordena (RN-021) y recorre la máquina de estados `Off`/`Working`/`OnBreak` tal como la escribe RN-022. Un `ClockOut` en pausa cierra la pausa con `ClosedByClockOut` y el tramo. Un `ClockOut` sin tramo abierto es `MissingPunch(ClockIn)` y no se empareja, salvo que llegue a no más de `duplicate_window_seconds` del `ClockOut` anterior: entonces es un doble toque y queda `OutOfSequence` (RN-023). Cualquier otro caso es `OutOfSequence` y no se empareja. Al final, un tramo abierto da `MissingPunch(ClockOut)`; una pausa abierta da además `MissingPunch(BreakEnd)`. Dos marcajes con el mismo id se rechazan. |
| `Gross_d` (RN-027) | `Pairing.Gross`, `WorkSegment.Gross` | La suma de `End − Start` (instantes UTC, RN-003) de los tramos cerrados. Un tramo abierto suma cero (P-2). |
| Referencias | `Jornada.Modules.Attendance.csproj` | `TimeTracking.Contracts`, por `PunchTypeCode` y `PunchStatusCode` (05 §3.4 permite que Attendance consuma ese contrato; `ContractWhitelist` ya lo tenía). `InternalsVisibleTo` para las pruebas. |
| Pruebas | `tests/Jornada.Modules.Attendance.Tests` (proyecto nuevo, en `Jornada.slnx`) | 32 pruebas unitarias, 3 de ellas propiedades de 2,000 casos cada una. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El motor recibe el conjunto vigente ya resuelto.** RN-020 y RN-162 piden el valor vigente de cada marcaje (el original con las correcciones `Accepted` y `EmployerResolved`, en su orden de resolución) y excluir los `Invalidated`. Quien arma el conjunto (BLK-F1-017, con las correcciones de BLK-F1-019) aplica las correcciones. El motor recibe la hora, el tipo y el estado vigentes, más las marcas `Corrected` y `Disputed`. Aun así, descarta por su cuenta los `Invalidated`: así un invalidado que se cuele no cuenta.
- `SUPUESTO:` **El último desempate compara los ids como `Guid.CompareTo`.** Eso es el orden de sus bytes en la forma de texto, que para los UUIDv7 de los marcajes es el orden de creación. RN-021 solo pide que sea determinista e idéntico en servidor y en recálculo. Como solo ordena el motor, no importa que SQL Server ordene `uniqueidentifier` de otra forma.
- `SUPUESTO:` **Un tramo o una pausa sin cierre se conservan abiertos en la salida y suman cero.** RN-022 dice que un tramo sin inicio o sin fin no suma minutos (P-2), pero no dice si aparece en `SegmentsJson`. Se conserva, con su inicio y sin fin, para que la jornada muestre "abierta" o "incompleta" con lo que sí se marcó.
- `SUPUESTO:` **Cada `MissingPunch` lleva el marcaje por el que se detectó.** Es el `ClockOut` que quedó sin emparejar (`ClockIn` faltante), el `ClockIn` del tramo abierto (`ClockOut` faltante) o el `BreakStart` de la pausa abierta (`BreakEnd` faltante). RN-025 pide notificar con acceso a "Solicitar corrección", y BLK-F1-017 necesita saber a qué marcaje se refiere.
- `SUPUESTO:` **Un tramo es provisional o está en disputa por sus propios marcajes.** Esos marcajes son su `ClockIn`, los de sus pausas y su `ClockOut` (RN-027: "aportados por tramos con algún marcaje `UnderReview`"). Un marcaje `OutOfSequence` que cae dentro del lapso del tramo no forma parte de él y no lo vuelve provisional. Sí vuelve provisional a la jornada: RN-022 lo pasa a `UnderReview`, y la bandera `Provisional` de RN-031 llega con la 16d.
- `SUPUESTO:` **El motor reporta `OutOfSequence` y no cambia el estado del marcaje.** RN-022 dice "p → `UnderReview`". El motor es puro: devuelve la anomalía, y quien persiste la jornada (BLK-F1-017) registra el cambio de estado con `PunchStatusChange` (06, ya en `main` desde BLK-F1-006).
- `SUPUESTO:` **Una segunda salida dentro de `duplicate_window_seconds` es `OutOfSequence`, no `MissingPunch(ClockIn)`.** RN-023 dice que de dos marcajes del mismo tipo a ≤ 60 s el segundo queda `OutOfSequence` por RN-022. Para `ClockIn`, `BreakStart` y `BreakEnd` la tabla de RN-022 ya lo hace; para un segundo `ClockOut` diría `MissingPunch(ClockIn)`, la jornada quedaría `Incomplete` (RN-025) y al trabajador le pediríamos una entrada que sí marcó. Por eso un `ClockOut` sin tramo abierto que llega a no más de la ventana después del `ClockOut` anterior (emparejado o no, aunque haya otro marcaje entre ambos) es `OutOfSequence`. La ventana llega como entrada (`P.Attendance.duplicate_window_seconds`, 0 a 60), no como constante. Es la misma lectura que `PunchSequence` ya hace al marcar (BLK-F1-006: un marcaje con `NearDuplicate` queda fuera de secuencia). El motor no lee la señal guardada: la recalcula con la ventana, así que si una corrección invalida la primera salida, la segunda cierra el tramo (como el borde de RN-022 con dos `ClockIn`).
- `SUPUESTO:` **Las propiedades usan generadores con semilla fija, sin CsCheck.** 11 §1.5 nombra CsCheck. Se sigue lo que hizo BLK-F1-004 con FsCheck: un paquete nuevo exige declarar su licencia (D52), y una semilla fija basta para que el resultado sea reproducible. Cada propiedad corre 2,000 conjuntos de hasta 14 marcajes sobre una cuadrícula de 15 minutos. La cuadrícula hace que muchos marcajes compartan instante, y algunos también la recepción, así que el rango y el id deciden. Uno de cada diez sale invalidado y uno de cada cinco en revisión.

### Evidencia de mutación

Cada cambio se hizo a propósito en el código, con las pruebas sin tocar, y se revirtió:

| Mutación | Pruebas que fallan |
|---|---|
| Rango de `BreakEnd` y `BreakStart` intercambiado | `RN_021_orders_by_time_then_by_the_rank_of_the_type_then_by_receipt_then_by_id` |
| Sin el desempate por id | La de RN-021 y `INV_02_the_result_does_not_depend_on_the_order_of_arrival_only_on_the_time_and_the_tie_break` |
| Los invalidados cuentan | `RN_022_edge_two_entries_in_a_row_…` y `P_4_every_punch_that_counts_ends_once_…` |
| `ClosedByClockOut` sin fin | `RN_022_an_exit_during_a_break_closes_the_break_with_its_mark_and_the_segment` e `INV_01_the_segments_go_in_order_…` |
| RN-023 con `<` en lugar de `≤` | `RN_023_a_second_exit_within_the_window_…` (casos de 60 s y de 0 s) |
| RN-023 sin la salida doble (nunca `OutOfSequence`) | `RN_023_a_second_exit_within_the_window_…` (3 casos) y `RN_023_the_window_counts_from_the_previous_exit_…` |
| RN-023 solo contra la salida que cerró el tramo | `RN_023_the_window_counts_from_the_previous_exit_…` |

### Trazabilidad

| Regla | Código | Pruebas |
|---|---|---|
| RN-020 (conjunto vigente: sin invalidados; en revisión, provisional) | `PunchPairing.Pair`, `WorkdayPunch.Provisional` | `RN_022_edge_two_entries_in_a_row_the_first_opens_and_if_a_correction_invalidates_it_the_second_does`, `RN_020_and_RN_030_a_punch_under_review_counts_…`, `P_4_…` |
| RN-021 (orden y desempate) | `PunchOrder` | `RN_021_orders_by_time_then_by_the_rank_of_the_type_then_by_receipt_then_by_id`, `RN_021_the_rank_of_an_unknown_type_is_refused`, `An_entry_and_an_exit_at_the_same_instant_make_a_segment_of_zero` |
| RN-022 (emparejamiento, `ClosedByClockOut`, anomalías y bordes) | `PunchPairing`, `WorkSegment`, `TakenBreak`, `MissingPunch`, `OutOfSequence` | `RN_022_*` (8, una de ellas con 7 casos) |
| RN-023 (dos marcajes del mismo tipo a ≤ `duplicate_window_seconds`: ambos se guardan, el segundo `OutOfSequence`; también dos salidas) | `PunchPairing` | `RN_023_two_entries_less_than_a_minute_apart_are_both_kept_and_the_second_is_out_of_sequence`, `RN_023_a_second_exit_within_the_window_after_the_first_is_out_of_sequence_and_not_an_exit_without_its_entry` (5 casos), `RN_023_the_window_counts_from_the_previous_exit_even_with_another_punch_between_them_or_without_an_entry`, `RN_023_the_window_of_the_policy_is_not_negative` |
| RN-024 (ejemplo; CP-31 b, parte de emparejamiento) | `PunchOrder`, `PunchPairing` | `RN_024_example_an_offline_entry_that_arrives_after_an_online_one_opens_the_segment_and_the_online_one_is_out_of_sequence` |
| RN-005 (ejemplo de turno partido: 2 tramos, 9:08) | `Pairing.Gross` | `RN_005_example_a_split_schedule_punched_four_times_makes_two_segments_of_nine_hours_and_eight_minutes` |
| RN-027 (`Gross_d`; de qué tramos salen `ProvisionalMinutes` y `DisputedMinutes`) | `Pairing.Gross`, `WorkSegment.Provisional`, `WorkSegment.Disputed` | `RN_022_an_entry_a_break_and_an_exit_make_one_segment_with_its_break` (548 brutos del ejemplo de RN-027), `RN_027_provisional_and_disputed_also_come_from_the_punches_of_a_break` |
| INV-02 (no depende del orden de llegada) | `PunchOrder`, `PunchPairing` | `INV_02_the_result_does_not_depend_on_the_order_of_arrival_only_on_the_time_and_the_tie_break` |
| INV-01 (parte del emparejamiento: `0 ≤ Gross ≤` el lapso de los marcajes) | `Pairing.Gross` | `INV_01_the_segments_go_in_order_inside_the_punches_with_their_breaks_inside_and_the_gross_time_never_exceeds_the_span` |
| P-2, P-4 (no se inventa ni se pierde un marcaje) | `PunchPairing` | `P_4_every_punch_that_counts_ends_once_in_a_segment_in_a_break_or_in_an_anomaly_and_an_invalidated_one_never` |

### Cambios a docs propuestos

- **11 §1.5:** decir que las propiedades pueden usar generadores con semilla fija y un oráculo independiente, sin CsCheck, mientras no se apruebe el paquete (D52). Ya se hizo así en BLK-F1-004.
- **03 RN-022:** decir que un tramo o una pausa sin cierre aparecen en la salida, abiertos y con cero minutos, y que cada `MissingPunch` lleva el marcaje por el que se detectó.
- **03 RN-022 y RN-023:** agregar a la tabla de RN-022 que `(Off, ClockOut)` a no más de `duplicate_window_seconds` del `ClockOut` anterior es `OutOfSequence` y no `MissingPunch(ClockIn)`, para que las dos reglas no choquen.

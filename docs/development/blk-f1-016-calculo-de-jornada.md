# BLK-F1-016 — Cálculo de jornada diaria: motor puro (Attendance)

> **Estado (6-dic-2026):** terminado. Las cinco partes están en `main`: 16a ([Eduard0corona/ChecadorDigital#226](https://github.com/Eduard0corona/ChecadorDigital/pull/226)), 16b ([Eduard0corona/ChecadorDigital#227](https://github.com/Eduard0corona/ChecadorDigital/pull/227)), 16c ([Eduard0corona/ChecadorDigital#228](https://github.com/Eduard0corona/ChecadorDigital/pull/228)), 16d ([Eduard0corona/ChecadorDigital#229](https://github.com/Eduard0corona/ChecadorDigital/pull/229)) y 16e ([Eduard0corona/ChecadorDigital#230](https://github.com/Eduard0corona/ChecadorDigital/pull/230)). Este PR atiende el MINOR de la 16e: el `S_d` de CP-01 y CP-03 se prueba también con el cálculo de Scheduling (§5).
>
> **Alineación con RN-026 «Pausa sin clasificar» (28-dic-2026):** el dueño decidió que un `BreakStart` sin tipo ni se descuenta ni se acredita (PR de documentación #563, sin fusionar). El cálculo de pausas sin tipo de la 16b (§2) se reemplaza en dos partes nuevas: la parte 16a de la alineación, el motor y su persistencia sin migración (§6), y la parte 16b, la columna, los contratos, la API, la exportación y la web (§7). La parte 16c de la alineación solo agrega pruebas de las tres causas de `Provisional` de RN-031 (#572): un marcaje en revisión, una anomalía `OutOfSequence` y una pausa sin clasificar (§8). La parte 16d cambia solo la web: la jornada provisional dice «Cálculo provisional» y, en su día, las causas que sus datos prueban (§9).
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-010. Los bloques de F1 se integran en serie. BLK-F1-011 a BLK-F1-015 se saltan por ahora: BLK-F1-011 necesita credenciales de Play Integrity y atestación nativa, y BLK-F1-015 una cuenta WORM real en *staging*. BLK-F1-016 solo depende de BLK-F1-004 y BLK-F1-006, ya en `main`.
>
> El bloque (10 BLK-F1-016) entrega `WorkdayCalculator.Calculate(inputs, ruleSet) → WorkdayResult`, puro (sin E/S, sin reloj, sin base de datos), en partes, cada una en su PR:
>
> 1. **16a** (§1): el emparejamiento. El proyecto de pruebas `Jornada.Modules.Attendance.Tests`, el conjunto vigente (RN-020), el orden y desempate (RN-021), la máquina de estados que convierte marcajes en tramos, pausas y anomalías (RN-022) y `Gross_d` (RN-027). Propiedades INV-02 y la parte de INV-01 que le toca al emparejamiento.
> 2. **16b** (§2): pausas y horas efectivas. RN-026 (si una pausa computa, la pausa programada sin marcar, `BreakNotRecorded`, `BreakOverrun`), RN-027 (`NonComp_d`, `EarlyExcl_d`, `W_d`, `ProvisionalMinutes`, `DisputedMinutes`) y RN-029 (el piso a minutos una sola vez por concepto, INV-06).
> 3. **16c** (§3): fecha de jornada y agrupación. RN-004 (turnos candidatos de d−1, d y d+1, ventana de asociación), RN-005 (turno partido, hueco, `DoubleShift` y `Ordinal`, vencimiento de la jornada abierta, `ClockOut` tardío), RN-002/RN-003 (la zona queda fija desde el primer `ClockIn`) y RN-024 (reinsertar y recalcular d−1..d+1).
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
- `SUPUESTO:` **Una segunda salida dentro de `duplicate_window_seconds` es `OutOfSequence`, no `MissingPunch(ClockIn)`.** RN-023 dice que de dos marcajes del mismo tipo a ≤ 60 s el segundo queda `OutOfSequence` por RN-022. Para `ClockIn`, `BreakStart` y `BreakEnd` la tabla de RN-022 ya lo hace; para un segundo `ClockOut` diría `MissingPunch(ClockIn)`, la jornada quedaría `Incomplete` (RN-025) y al trabajador le pediríamos una entrada que sí marcó. Por eso un `ClockOut` sin tramo abierto que llega a no más de la ventana después del `ClockOut` anterior (emparejado o no, aunque haya otro marcaje entre ambos) es `OutOfSequence`. La ventana llega como entrada (`P.Attendance.duplicate_window_seconds`, 0 a 60), no como constante. Al marcar, `SyncDetectors.NearDuplicate` (BLK-F1-006) solo compara con el último marcaje del trabajador y solo si es del mismo tipo; el motor coincide con esa lectura cuando las dos salidas son consecutivas. Con otro marcaje entre ambas (salida, `BreakStart` y salida en menos de la ventana) el motor va más allá: la segunda salida queda `OutOfSequence` aunque al marcar no haya llevado `NearDuplicate`. Esa ampliación es un `SUPUESTO:` propio, propuesto a 03 abajo, y no se apoya en BLK-F1-006. El motor no lee la señal guardada: la recalcula con la ventana, así que si una corrección invalida la primera salida, la segunda cierra el tramo (como el borde de RN-022 con dos `ClockIn`).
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
- **03 RN-022 y RN-023:** agregar a la tabla de RN-022 que `(Off, ClockOut)` a no más de `duplicate_window_seconds` del `ClockOut` anterior es `OutOfSequence` y no `MissingPunch(ClockIn)`, para que las dos reglas no choquen, y decidir si cuenta la salida anterior aunque haya otro marcaje entre ambas (lo que hace el motor) o solo el marcaje inmediato anterior (lo que hace `SyncDetectors.NearDuplicate` al marcar).

## 2. Pausas y horas efectivas (parte 16b)

| Qué | Dónde | Cómo |
|---|---|---|
| Tipo de pausa del marcaje | `BreakKind.cs`, `WorkdayPunch.BreakType` | Los cinco tipos de RN-026. Solo un `BreakStart` lleva uno, y puede no llevarlo: así lo guarda `CK_Punch_BreakType` en la tabla (BLK-F1-006) y así lo acepta `POST /punches`. `PunchPairing` rechaza un tipo en otro marcaje o un tipo desconocido, nunca un marcaje real sin tipo. |
| Pausa programada (RN-026) | `PlannedBreak.cs` | Tipo, ventana en instantes UTC, minutos esperados, `PunchRequired` y `Computable`, como ya los resuelve el horario. Si computa: lo que diga el horario, o siempre en lactancia (art. 170 fr. IV). |
| Lo que planeó el día y las políticas | `WorkedTime.cs` (`WorkedTimePlan`, `WorkedTimeRules`) | Las pausas, `ExpectedStart` y la extra preautorizada (vacía hasta BLK-F2-011). `WorkedTimePlan.Unscheduled` es el día sin horario (RN-044). `break_overrun_grace_minutes` y `early_arrival_counts` con sus valores por defecto de 03 §12.3. |
| Horas efectivas (RN-026, RN-027) | `WorkedTimeCalculator.Compute` | Ver el algoritmo abajo. |
| Salida | `WorkedTime`, `DeductedBreak`, `BreakAlert` (`BreakNotRecorded`, `BreakOverrun`) | Las duraciones exactas de `Gross`, `ComputableBreaks`, `NonComputableBreaks`, `EarlyArrivalExcluded`, `Effective` (`W_d`), `Provisional` y `Disputed`, con sus minutos (las columnas de 06 ENT-WorkdayRecord). También los intervalos que cuentan (los que clasificará RN-045 en la 16d), las pausas descontadas con los instantes que toman y las alertas. |
| Minutos (03 §0.1, RN-029) | `WorkdayMinutes.Of` | `floor(segundos / 60)` una sola vez sobre el total de cada concepto. Sin redondeo: el de nómina (RN-029) queda fuera del motor. |
| Conjuntos de instantes | `IntervalSet.cs` | Intervalos `[inicio, fin)` en orden, sin traslapes ni vacíos. Unión, intersección, diferencia y "los primeros N minutos". |
| Pruebas | `WorkedTimeCalculatorTests`, `WorkedTimePropertyTests` y la nueva de `PunchPairingTests` | 81 pruebas en el proyecto al terminar la 16b. |

**Algoritmo de `Compute`:**

1. Solo cuentan los tramos cerrados (P-2).
2. Cada pausa marcada se liga a lo más a una pausa programada, y cada pausa programada a lo más a una marcada. Una pausa con tipo puede ligarse a una programada de su tipo, a cualquier distancia; una sin tipo, solo a una programada de cualquier tipo cuya ventana traslapa (o, si aún no tiene fin, que contiene su inicio). De todos los pares posibles se toman primero los mejores, sin importar el orden de las pausas: con tipo antes que sin tipo, luego el que más traslapa, el inicio más cercano, la ventana más temprana y la pausa más temprana. Una pausa marcada y cerrada que dura más que lo esperado más la gracia es `BreakOverrun`. **La parte de la pausa sin tipo se sustituyó en §6 (28-dic-2026):** ya no se liga; solo deja pendientes las pausas programadas que toca.
3. Una pausa marcada computa si su tipo computa en el horario o si es lactancia; una sin tipo, si computa la pausa programada con la que se ligó (sin liga, no computa). Si computa, suma a `ComputableBreaks`; si no, va a `NonComp_d`. **La parte de la pausa sin tipo se sustituyó en §6:** ni computa ni se descuenta.
4. Las pausas programadas que nadie ligó se revisan en orden de ventana:
   - con `PunchRequired`: no se descuentan y dan `BreakNotRecorded` si alguien trabajó dentro de la ventana;
   - si computan: nada;
   - si no: se descuenta `min(ExpectedMinutes, |tramos ∩ Window|)`, tomado desde el inicio de la ventana sobre el tiempo trabajado que ninguna pausa marcada ni otra descontada ya ocupa.
5. `EarlyExcl_d` (solo con `early_arrival_counts = false`): el tiempo que ya cuenta entre el primer `ClockIn` y `ExpectedStart`, sin la parte que cubre la extra preautorizada.
6. `W_d` es lo que queda. `ProvisionalMinutes` y `DisputedMinutes` son lo que aporta a `W_d` cada tramo provisional o en disputa (§1).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las pausas programadas entran al motor ya puestas en instantes.** `ScheduledHours` (Scheduling.Contracts) hoy publica solo las partes descontadas, no cada pausa con su tipo, ventana, minutos, `punchRequired` y `computable`. Colocar la ventana en la zona de referencia es trabajo de Scheduling (RN-003, la ventana "que traslapa la jornada" de la 4a). Por eso BLK-F1-017, al leer `GetDayContext`, agregará las pausas a `ScheduledHours` en Scheduling.Contracts. Ahí está la colocación de la ventana; el motor no la repite.
- `SUPUESTO:` **Si una pausa computa se decide por su tipo.** RN-026 escribe `tipo.IsComputableByPolicy`: es del tipo, no de cada pausa. Una pausa marcada computa si alguna pausa programada de su tipo computa, o si es lactancia. Si dos pausas del mismo tipo no coinciden en el horario, gana la que computa (lo más favorable al trabajador). Una pausa de un tipo que el horario no prevé no computa, salvo lactancia. Sin horario (RN-044) solo computa la lactancia.
- `SUPUESTO:` **Una pausa marcada se liga a la pausa programada de su tipo.** RN-026 compara "real − `ExpectedMinutes`" y distingue la pausa programada "no marcada", pero no dice cómo se ligan. Se toman primero los mejores pares de todo el día (la que más traslapa, luego la que empieza más cerca y luego la más temprana), no la primera pausa que llega: una pausa corta de las 11:00 no le quita la comida a la que de verdad la traslapa, ni su `BreakOverrun`. Cada pausa programada se liga con una sola marcada; una segunda comida no es exceso de la primera. Una comida con su tipo tomada fuera de su ventana sigue siendo la comida del horario: no se descuenta otra vez, y su exceso se mide contra lo esperado.
- `SUPUESTO:` **Un `BreakStart` sin tipo es la pausa programada con la que se liga.** 06 pide el tipo en todo `BreakStart`, pero la tabla real (`CK_Punch_BreakType`, BLK-F1-006: `[BreakType] IS NULL OR …`) y `POST /punches` lo aceptan sin tipo. Un marcaje real nunca deja sin calcular la jornada (D18, P-4). La pausa sin tipo se liga solo a una pausa programada de cualquier tipo cuya ventana traslapa (sin fin todavía, si la ventana contiene su inicio), y después de las pausas con tipo: computa si esa computa, mide su exceso contra ella, y esa pausa programada ya no se descuenta otra vez. Sin liga no computa: no se inventa un tipo, ni siquiera lactancia. Por eso una pausa sin tipo lejos de la ventana no se lleva la comida: la comida sin marcar se descuenta, o, si debía marcarse, da `BreakNotRecorded` (lo conservador frente a RN-026). **Sustituido en §6 por la decisión del dueño del 28-dic-2026 (03 RN-026 «Pausa sin clasificar»).**
- `SUPUESTO:` **Una pausa programada sin marcar nunca descuenta tiempo ya descontado.** Toma el tiempo trabajado de su ventana que no ocupa ninguna pausa marcada (computable o no) ni otra pausa programada ya descontada, desde el inicio de la ventana. Así dos pausas con la misma ventana toman partes seguidas, igual que en el horario (4a). Una pausa que no computa marcada dentro de la ventana de la comida no se resta dos veces: CP-01, CP-25 y el ejemplo de RN-027 dan lo mismo con o sin esta regla.
- `SUPUESTO:` **`BreakNotRecorded` solo si alguien trabajó dentro de la ventana.** RN-026 no lo acota, pero si la persona se fue antes de la ventana, la pausa no se pudo marcar. El exceso (`BreakOverrun`) aplica también a una pausa que computa: es una incidencia, no cambia `W_d`.
- `SUPUESTO:` **`EarlyExcl_d` se toma de lo que ya cuenta.** RN-027 escribe `|tramos ∩ [primer ClockIn, ExpectedStart)|`. Se calcula sobre los tramos menos las pausas que no computan, para no restar dos veces una pausa que cae antes de la hora de entrada. Sin horario no hay `ExpectedStart` y `EarlyExcl_d` es cero.
- `SUPUESTO:` **La identidad de RN-027 se cumple sobre las duraciones, no sobre los minutos.** `Gross = W_d + NonComp_d + EarlyExcl_d` es exacta en segundos. Cada concepto toma su piso una vez (03 §0.1, INV-06), así que los minutos de las partes pueden sumar uno menos que el bruto.
- **Lo que no hace la 16b:** el tope de `open_workday_max_hours` de INV-01 llega con la agrupación (16c); la clasificación de los intervalos que cuentan, con la 16d.

### Evidencia de mutación

| Mutación | Pruebas que fallan |
|---|---|
| La lactancia no computa | `RN_026_a_break_to_nurse_counts_even_if_the_schedule_does_not_plan_it_…` |
| La pausa sin marcar descuenta sobre una pausa marcada | `RN_026_a_break_not_punched_never_deducts_the_time_of_a_break_taken_twice` |
| Se ignora la extra preautorizada | `RN_027_overtime_authorized_beforehand_keeps_its_part_of_the_early_time` |
| Se ignora la gracia del exceso | `RN_026_the_overrun_subtracts_the_grace_and_exists_only_above_zero` (3 casos) |
| La liga no mira el traslape | `RN_026_the_overlap_decides_before_the_nearest_start` |
| La liga no mira la cercanía | `RN_026_without_overlap_a_break_taken_is_matched_with_the_window_that_starts_nearest` |
| `BreakNotRecorded` aunque nadie trabajara en la ventana | `RN_026_a_break_that_must_be_punched_raises_no_alert_if_nobody_worked_during_its_window` |
| `EarlyExcl_d` sobre los tramos y no sobre lo que cuenta | `INV_01_the_hours_worked_stay_between_zero_and_the_gross_time_and_add_up_exactly` |
| Un `BreakStart` sin tipo se rechaza | `D18_a_start_of_break_without_its_type_is_a_real_punch_…` y 10 más (las propiedades lo generan) |
| Se acepta un tipo en otro marcaje | `Another_punch_with_a_type_of_break_or_an_unknown_type_is_refused` |
| Una pausa sin tipo no se liga | `RN_026_a_break_without_its_type_is_the_break_of_the_schedule_it_matches_…` (2 casos) y `RN_026_a_break_without_its_type_takes_a_break_of_the_schedule_of_any_type_…` |
| Una pausa sin tipo siempre computa | 3 pruebas de la pausa sin tipo |
| Una pausa sin tipo y sin liga computa | `RN_026_a_break_without_its_type_and_without_a_break_of_the_schedule_does_not_count` |
| Una pausa sin tipo nunca computa | `RN_026_a_break_without_its_type_is_the_break_of_the_schedule_it_matches_…` (el caso que computa) |
| Una pausa sin tipo se liga sin traslapar la ventana | `RN_026_a_break_without_its_type_that_does_not_overlap_the_window_…` (2 casos) y el caso 15:30 de `…_without_its_end_takes_the_window_that_contains_its_start` |
| Una pausa sin tipo y sin fin no se liga | `RN_026_a_break_without_its_type_and_without_its_end_takes_the_window_that_contains_its_start` (caso 14:45) |
| La pausa sin tipo no cede ante la que trae tipo | `RN_026_a_break_with_its_type_takes_the_break_of_the_schedule_before_one_without_its_type_…` |
| Liga voraz en orden de tiempo | `RN_026_the_break_that_overlaps_the_window_takes_the_meal_even_if_another_break_came_first_…` (2 casos) |
| Una pausa programada se liga con dos marcadas | `RN_026_a_break_of_the_schedule_matches_one_break_taken_the_one_that_overlaps_it_most` |
| La lactancia programada no computa (`PlannedBreak.IsComputable`) | `RN_026_a_break_to_nurse_of_the_schedule_always_counts_unpunched_or_taken_without_its_type` |

Un mutante equivalente (`Latest` en `IntervalSet.Except`, redundante con conjuntos normalizados) se quitó del código.

### Trazabilidad

| Regla | Código | Pruebas |
|---|---|---|
| RN-026 (computable por tipo y lactancia; descuento de la pausa sin marcar; `BreakNotRecorded`; `BreakOverrun` con gracia; pausa sin tipo) | `WorkedTimeCalculator`, `PlannedBreak.IsComputable` | `RN_026_*` (22, cinco con varios casos), `CP_38_b_two_breaks_to_nurse_count_sixty_minutes_and_do_not_overrun` |
| RN-027 (`Gross_d`, `NonComp_d`, `EarlyExcl_d`, `W_d`, `ProvisionalMinutes`, `DisputedMinutes`) | `WorkedTimeCalculator`, `WorkedTime` | `RN_026_and_RN_027_examples_…` (548, 70, 478), `RN_027_example_…` (488), `RN_027_the_time_before_the_expected_start_…`, `RN_027_overtime_authorized_beforehand_…`, `RN_027_the_provisional_minutes_…`, `CP_26_…` (480 en disputa) |
| RN-044 (sin horario: nada que descontar ni excluir) | `WorkedTimePlan.Unscheduled` | `RN_044_without_a_schedule_no_break_is_deducted_and_no_early_time_is_excluded` |
| RN-029 y 03 §0.1 (sin redondeo; piso una vez) | `WorkdayMinutes` | `INV_06_the_floor_to_minutes_is_taken_once_on_the_total` y su propiedad |
| TST-001 (CP-01, parte de `W_d`: 445; con salida libre 415) | `WorkedTimeCalculator` | `CP_01_a_night_shift_with_a_meal_the_worker_cannot_leave_counts_it_and_with_free_exit_does_not` |
| CP-14, CP-25, CP-26 y CP-38 b (parte de `W_d`) | `WorkedTimeCalculator` | `CP_14_…` (750), `CP_25_…` (487), `CP_26_…` (480), `CP_38_b_…` (60 computables) |
| P-2 (un tramo abierto no suma, ni sus pausas) | `WorkedTimeCalculator` | `P_2_an_open_segment_adds_nothing_and_neither_do_its_breaks` |
| `CK_Punch_BreakType` (como lo guarda la tabla) y D18 | `PunchPairing.Pair` | `Another_punch_with_a_type_of_break_or_an_unknown_type_is_refused`, `D18_a_start_of_break_without_its_type_is_a_real_punch_and_opens_its_break` |
| INV-01 (`0 ≤ W_d ≤ Gross_d ≤` lapso; la identidad exacta) | `WorkedTimeCalculator` | `INV_01_the_hours_worked_stay_between_zero_and_the_gross_time_and_add_up_exactly` (2,000 casos) |
| INV-02 (`W_d` no depende del orden de llegada) | `WorkedTimeCalculator` | `INV_02_the_hours_worked_do_not_depend_on_the_order_of_arrival` (2,000 casos) |
| INV-06 | `WorkdayMinutes`, `WorkedTime.EffectiveMinutes` | `INV_06_the_floors_of_the_parts_never_add_more_than_the_floor_of_the_total_and_the_engine_uses_the_total` (2,000 casos) |
| Conjuntos de instantes | `IntervalSet` | `The_operations_on_sets_of_instants_give_what_counting_minute_by_minute_gives` (2,000 casos contra un oráculo minuto a minuto) |

### Cambios a docs propuestos

- **03 RN-026:** decir que si una pausa computa se decide por su tipo, cómo se liga una pausa marcada con la programada (los mejores pares del día, cada pausa una vez, con tipo antes que sin tipo, y una pausa sin tipo solo si traslapa la ventana), que una pausa sin marcar no toma tiempo ya ocupado por otra pausa, y que `BreakNotRecorded` exige trabajo dentro de la ventana.
- **03 RN-027:** decir que `EarlyExcl_d` se mide sobre los tramos menos las pausas que no computan, y que la identidad vale en segundos y no en minutos.
- **06 ENT-Punch `CK_Punch_BreakType` / 07 `POST /punches`:** decidir si un `BreakStart` exige su tipo. 06 lo exige; la tabla y la API de BLK-F1-006 lo aceptan sin él. El motor calcula en los dos casos; si se decide exigirlo, el cambio es de TimeTracking (validación y CK), no del motor.
- **06 ENT-WorkdayRecord / Scheduling.Contracts:** las pausas programadas con su ventana en instantes, para que el cálculo no repita la colocación de la ventana (se hará en BLK-F1-017).

## 3. Fecha de jornada y agrupación (parte 16c)

| Qué | Dónde | Cómo |
|---|---|---|
| Calendario del trabajador | `WorkdayCalendar.cs` (`CalendarDay`, `WorkdayCalendar`) | Días consecutivos, cada uno con su zona de referencia (RN-002, ya resuelta por Scheduling: viaje, lugar de teletrabajo o centro) y sus horas programadas en instantes UTC (`ScheduledHours` de `Scheduling.Contracts`, convertidas con RN-003). `DayOf` da la fecha local `d` de un instante: el día cuyo 00:00–24:00 en su propia zona lo contiene. Exige el día anterior y el siguiente a la fecha local de cada marcaje (RN-004 los mira). |
| Valores de RN-004, RN-005 y RN-023 | `WorkdayGroupingRules` | `workday_association_window_minutes`, `segment_merge_gap_hours`, `missing_clockout_grace_hours`, `open_workday_max_hours` y `duplicate_window_seconds`, como entradas (políticas de `Attendance`), nunca constantes. Se rechazan negativos y un máximo que no sea positivo. |
| Fecha de jornada (RN-004) | `WorkdayGrouping.Associate` | Turnos de d−1, d y d+1. Primero el inicio más cercano dentro de la ventana (en empate, el más temprano); si no hay, el turno que contiene la entrada (retardo grande); si no, sin turno y la fecha local. |
| Agrupación y jornada abierta (RN-005) | `WorkdayGrouping.Group`, `WorkdayGroup` | Recorre el conjunto vigente (RN-020) en el orden de RN-021. Un marcaje del mismo tipo que el último de la jornada, a no más de `duplicate_window_seconds` de él, se queda en ella (RN-023); si pasa de `ClockIn + máximo`, entra como tardío. Tras un `ClockOut` (también uno sin su entrada), una entrada continúa la jornada si (a) es del mismo turno partido o (b) el hueco es menor que `segment_merge_gap_hours` y RN-004 no la da a otro turno; si no, abre otra jornada. Con la jornada abierta, una entrada antes de su vencimiento (`Builder.Deadline`: `min(fin programado + gracia, ClockIn + máximo)`, salvo el tramo abierto en `fin + gracia` o después, ver su `SUPUESTO:`) que RN-004 no da a otro turno queda en ella (`OutOfSequence` por RN-022); si no, abre otra. Un marcaje que no es entrada se une hasta `ClockIn + máximo` (con la jornada cerrada, solo si RN-025 (c) no lo da a otro turno). Después, solo la salida tardía entra con `OutOfSequence` (RN-005, `Late`): el primer `ClockOut` que no sea de otro turno; cualquier otro marcaje abre su jornada, salvo los casi duplicados de RN-023. "Otro turno" es el de otra fecha y, para una entrada, también el de su propia fecha que ninguna jornada tomó. `Ordinal` cuenta las jornadas de cada fecha; arriba de 1, `DoubleShift`. `OpenUntil` es el vencimiento de la jornada sin salida. |
| Zona (RN-002, RN-003) | `WorkdayGroup.ReferenceZone` | La de la fecha local del primer marcaje de la jornada; no cambia aunque los marcajes siguientes ocurran en otra zona. Las duraciones siguen siendo diferencias de instantes UTC. |
| Validación compartida | `PunchPairing.InForce` | La validación del conjunto, el filtro de invalidados y el orden de RN-021, extraídos de `Pair` para que el emparejamiento y la agrupación partan de lo mismo. |
| Referencias | `Jornada.Modules.Attendance.csproj` | `Scheduling.Contracts`, por `ScheduledHours` (05 §3.4 lo permite y `ContractWhitelist` ya lo tenía). |
| Pruebas | `WorkdayGroupingTests`, `WorkdayGroupingPropertyTests` | 157 pruebas en el proyecto al terminar la 16c, 4 de ellas propiedades nuevas de 2,000 casos. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El calendario trae la zona de cada día ya resuelta.** RN-002 decide la zona con el viaje, la modalidad del día y el centro; eso es de Scheduling (`DayContext.ReferenceZone`) y, con viajes, de BLK-F2-006. El motor solo recibe un `DateTimeZone` por día. La fecha local `d` de un instante es el día cuyo 00:00–24:00, en su propia zona, lo contiene. Si un cambio de zona hace que dos días se traslapen, gana el más temprano; si deja un hueco entre ellos, el anterior.
- `SUPUESTO:` **La zona de la jornada es la de la fecha local de su primer marcaje, no la de su `WorkdayDate`.** RN-002 se evalúa "en el instante del primer `ClockIn`" y RN-149 dice que cada jornada toma la zona vigente en su propio `ClockIn`. En un retardo grande de un turno nocturno las dos fechas pueden diferir; casi siempre tienen la misma zona.
- `SUPUESTO:` **Un marcaje que no es entrada y abre una jornada busca el turno que lo contiene hasta `fin + missing_clockout_grace_hours`.** RN-004 está escrita para el `ClockIn`. Una salida sin entrada a las 06:10 de un turno de 22:00 a 06:00 pertenece a ese turno y no a la fecha local del martes. La ventana de asociación no se usa para salidas.
- `SUPUESTO:` **Solo una jornada de cada fecha toma su turno: la primera a la que RN-004 se lo da.** Las siguientes de esa fecha son `DoubleShift` y no tienen horario. Una jornada cuya fecha salió de la fecha local (fuera de turno) no toma el turno, aunque su fecha lo tenga. Así una entrada a las 01:00, seis horas antes del turno, no le quita el horario a la jornada que sí lo cumple.
- `SUPUESTO:` **"Otro turno" en RN-005 (b) es el turno de otra fecha que la de la jornada; para una entrada, también el turno de su propia fecha que ninguna jornada tomó todavía.** El turno de la fecha de la propia jornada no es otro: si otra jornada de esa fecha ya lo tomó (la jornada es una `DoubleShift`), la entrada sigue las reglas de (a) y (b) como sin horario. Si nadie lo tomó (la jornada abrió fuera de la ventana de RN-004, por ejemplo a las 04:30 de un turno de 09:00), la entrada a la que RN-004 se lo da abre la jornada que lo toma; así una entrada seis horas antes del turno no se queda con el turno ni con su entrada real. Si RN-004 no da ningún turno (tiempo después del horario, sin horario), la entrada continúa la jornada cuando el hueco es menor. Va como `PREGUNTA ABIERTA` en el PR: la revisión propuso que solo cuente el turno de otra fecha.
- `SUPUESTO:` **La prueba de "otro turno" vale para todo marcaje que se uniría a una jornada ya empezada, no solo para la entrada tras un `ClockOut`.** Con la jornada abierta, una entrada antes de su vencimiento; con la jornada cerrada, cualquier marcaje dentro de su alcance; y la salida tardía. Si RN-004 (para una entrada) o RN-025 (c) (para los demás marcajes: el turno que lo contiene hasta `fin + gracia`) lo da a otro turno, abre la jornada de ese turno. Un marcaje que no es entrada no abre ningún turno por sí mismo (RN-004 es para la entrada), así que para él solo es otro turno el de otra fecha. Así una jornada sin turno propio (una `DoubleShift`, o una que abrió fuera de la ventana) no se queda con la entrada del turno siguiente, y la salida sin entrada del turno siguiente da `MissingPunch(ClockIn)` en su propia jornada y no deja ese día como "programado sin marcajes" (RN-025 d).
- `SUPUESTO:` **Con la jornada abierta, todo marcaje que no es entrada hasta `ClockIn + máximo` se une a ella aunque RN-025 (c) lo diera a otro turno.** Es RN-005 tal como está escrita para el `ClockOut` ("se une a ella si su instante ≤ `ClockIn + open_workday_max_hours`"); las pausas de ese lapso son del tramo abierto.
- `SUPUESTO:` **`ClockIn + open_workday_max_hours` se cuenta desde la primera entrada de la jornada, y ningún marcaje emparejado pasa de ahí.** Así `W_d ≤ open_workday_max_hours` (INV-01) vale por construcción. Para no perder la salida real de un tramo largo, una entrada no continúa la jornada si los marcajes del tramo que abre pasarían de ese límite: abre una jornada nueva. Sin esto, una jornada de 20:00 a 04:00 sin horario absorbería una entrada a las 09:00 y su salida de las 18:00 quedaría fuera de secuencia. Del tramo son los marcajes que se unirían a la jornada abierta por esa entrada, leídos como los lee la agrupación. Un casi duplicado (RN-023) y una segunda entrada antes del vencimiento que RN-004 no da a otro turno (`OutOfSequence` por RN-022) siguen en él. Lo cierran su salida dentro del límite, una entrada que abriría otra jornada o el primer marcaje que RN-025 (c) da al turno de otra fecha (que abre su propia jornada). Cualquier otro marcaje después del límite le quitaría la salida. Un casi duplicado después del límite entra como tardío y no se la quita. Así, ni un doble toque ni un marcaje que no es del tramo cambian a qué jornada va.
- `SUPUESTO:` **Un tramo abierto en `fin programado + gracia` o después solo vence en `ClockIn + máximo`.** RN-005 dice `min(fin programado + gracia, ClockIn + máximo)`. Si la jornada continúa con tiempo después del horario (RN-005 b) y ese tramo abre en `fin + gracia` o después, el mínimo ya habría vencido antes de empezar, y la jornada se declararía incompleta mientras el trabajador sigue trabajando. Un tramo que abre antes de `fin + gracia` (por ejemplo, entre el fin programado y la gracia) sigue la regla tal como está escrita y vence en el mínimo. Es la única desviación de la fórmula de RN-005 y va como `PREGUNTA ABIERTA` en el PR.
- `SUPUESTO:` **La salida tardía de RN-005 es una sola: el primer `ClockOut` después de `ClockIn + máximo` que RN-025 (c) no da a otro turno.** Entra en la jornada abierta con `OutOfSequence` y no se empareja. Cualquier otro marcaje después de ese instante (una pausa, una segunda salida fuera de `duplicate_window_seconds` o una salida del turno siguiente) abre una jornada propia; una salida sin entrada da ahí `MissingPunch(ClockIn)` (RN-025 c). Así una jornada abierta no absorbe los marcajes de los días siguientes. Ninguna fecha acota la salida tardía: la fecha local depende de la zona, y sin horarios la agrupación no debe depender de ella (INV-04: con otra zona solo cambian la fecha y la clasificación). Sin horario, nada distingue una salida tardía de una salida sin entrada de otro día, y se aplica RN-005 tal como está escrita. Un marcaje que no es entrada después de una jornada cerrada y fuera de su alcance también abre una jornada propia.
- `SUPUESTO:` **Un casi duplicado de RN-023 se queda en la jornada del marcaje anterior, sin mirar turnos ni huecos.** RN-023 dice que de dos marcajes del mismo tipo a no más de `duplicate_window_seconds` ambos se guardan y RN-022 deja el segundo `OutOfSequence`: en la misma jornada. Por eso un marcaje del mismo tipo que el último de la jornada, dentro de la ventana, no abre jornada aunque RN-004 lo diera a otro turno (por ejemplo, una entrada 30 s fuera de la ventana y su doble toque ya dentro). Se compara con el último marcaje de la jornada, como `SyncDetectors.NearDuplicate` al marcar. Si el casi duplicado pasa de `ClockIn + máximo`, entra en `Late` como la salida tardía (ningún marcaje emparejado pasa de ahí, INV-01). El emparejamiento de la jornada lo deja `OutOfSequence` (RN-022 y la salida doble de la 16a).
- `SUPUESTO:` **"Tras un `ClockOut`" en RN-005 incluye una salida sin su entrada.** RN-005 no pide que el `ClockOut` tenga entrada. Una jornada que empieza con una salida sin entrada (RN-025 c) se continúa con (a) o (b) igual que tras cualquier salida: un turno partido con la entrada de las 09:00 olvidada es una sola jornada con `MissingPunch(ClockIn)`, no dos con un `DoubleShift` que no existe. Como esa jornada no tiene entrada, su `ClockIn + máximo` se cuenta desde la entrada que la continúa.
- `SUPUESTO:` **El motor no decide si la jornada sigue abierta; entrega `OpenUntil`.** Quien calcula con un instante de referencia (la 16d, con el reloj de BLK-F1-017) suprime `MissingPunch(ClockOut)` mientras ese instante sea anterior a `OpenUntil` y marca `Open`; desde ese instante, `Incomplete`. La agrupación no depende del reloj.
- `SUPUESTO:` **Quien llama entrega una ventana que no empieza con una jornada abierta.** El primer marcaje no continúa nada anterior. BLK-F1-017 arma la ventana con el día anterior completo, como pide RN-024 (d−1..d+1).

### Evidencia de mutación

Cada cambio se hizo a propósito en el código, con las pruebas sin tocar, y se revirtió:

| Mutación | Pruebas que fallan |
|---|---|
| Ventana de RN-004 con `<` | `RN_004_the_window_includes_its_edge` |
| En empate gana el turno más tardío | `RN_004_on_a_tie_the_earliest_shift_wins` |
| Una salida sin entrada no usa la gracia | `RN_025_an_exit_without_its_entry_belongs_to_the_shift_…` y la de su borde |
| Una entrada usa la gracia | `RN_004_an_entry_after_the_end_of_a_shift_is_outside_it_…` |
| (a) sin exigir turno partido | `RN_005_only_the_first_workday_that_RN_004_gives_a_shift_takes_it` |
| Sin (a): el turno partido solo se junta por (b) | 2 pruebas, entre ellas `RN_005_after_an_exit_without_its_entry_a_new_entry_continues_the_workday_…` (el turno partido con hueco de 6 h) |
| (b) con hueco `≤` | `RN_005_b_without_a_shift_a_gap_shorter_than_the_merge_gap_…` |
| (b) sin mirar si RN-004 da otro turno | `RN_005_b_an_entry_that_RN_004_gives_to_another_shift_…` |
| Sin mirar el tramo que abre la entrada | `RN_005_a_segment_that_would_pass_the_maximum_…` |
| Un marcaje del turno de otra fecha después del alcance cuenta en el tramo | `RN_005_b_a_punch_of_the_shift_of_another_date_after_the_reach_…` |
| Un casi duplicado cuenta en el tramo | `RN_023_a_double_tap_on_the_entry_across_the_reach_…` |
| Toda entrada termina el tramo | 2 pruebas, entre ellas `RN_005_a_second_entry_before_the_deadline_stays_in_the_segment_…` |
| Una entrada después del vencimiento sigue en el tramo | `RN_005_an_entry_from_the_deadline_on_ends_the_segment_…` (2 casos) |
| Una entrada en el vencimiento sigue en el tramo (`>`) | `RN_005_an_entry_from_the_deadline_on_ends_the_segment_…` (caso de 18:00) |
| Una entrada que RN-004 da a otro turno sigue en el tramo | `RN_005_b_an_entry_that_RN_004_gives_to_another_shift_ends_the_segment_…` |
| El vencimiento del tramo sale del tramo anterior y no de la entrada | `RN_005_the_deadline_of_the_segment_counts_from_the_entry_that_would_open_it` |
| La salida dentro del alcance no cierra el tramo | `RN_005_b_the_exit_of_the_segment_within_the_reach_closes_it_…` |
| Sin revisar que la entrada misma esté dentro del alcance | La propiedad INV-01 |
| Alcance del tramo con `<` | 2 pruebas, entre ellas `RN_023_a_near_duplicate_after_the_reach_…` |
| El vencimiento usa el fin programado aunque el tramo abrió en `fin + gracia` o después | `RN_005_b_more_time_after_the_schedule_…` |
| Un tramo que abre entre el fin programado y `fin + gracia` deja de vencer en `fin + gracia` | `RN_005_b_a_segment_that_opens_before_the_scheduled_end_plus_the_grace_…` |
| El vencimiento sin la gracia | 3 pruebas de la jornada abierta |
| Entrada con la jornada abierta hasta `≤` el vencimiento | `RN_005_an_entry_while_the_workday_is_open_…` |
| Alcance con `<` | 3 pruebas (la salida tardía en el borde, entre ellas) |
| Todas las jornadas de una fecha toman el turno | 4 pruebas, entre ellas la propiedad de RN-004 y RN-005 |
| La zona es la de `WorkdayDate` | La propiedad de RN-004 y RN-005 |
| La zona es la del día del último marcaje | `RN_002_and_RN_003_each_workday_takes_the_zone_…` (CP-29) y la propiedad de RN-004 y RN-005 |
| Traslape de zonas: gana el día más tardío | `A_change_of_zone_between_two_days_…` |
| Hueco entre zonas: gana el día siguiente | `A_change_of_zone_between_two_days_…` |
| Una salida sin entrada no cuenta como el `ClockOut` de RN-005 | `RN_005_after_an_exit_without_its_entry_a_new_entry_continues_the_workday_…` y la del máximo |
| Tras una salida sin entrada, el alcance se cuenta desde esa salida | `RN_005_after_an_exit_without_its_entry_the_maximum_of_the_workday_counts_from_the_entry_…` |
| El alcance se cuenta desde la última entrada | 3 pruebas, entre ellas la propiedad INV-01 |
| Entrada con la jornada abierta sin mirar si RN-004 da otro turno | `RN_004_an_entry_while_a_workday_without_a_shift_is_open_…` |
| Con la jornada abierta, un marcaje dentro del alcance mira RN-025 (c) | 2 pruebas, entre ellas `RN_005_with_the_workday_open_an_exit_up_to_its_entry_plus_the_maximum_…` |
| Con la jornada cerrada, un marcaje dentro del alcance sin mirar RN-025 (c) | `RN_025_an_exit_of_the_next_shift_within_the_reach_of_a_closed_workday_…` |
| Cualquier tipo de marcaje es tardío | `RN_005_only_the_first_exit_after_the_maximum_is_the_late_exit_…` |
| Más de una salida tardía | `RN_005_only_the_first_exit_after_the_maximum_is_the_late_exit_…` |
| Salida tardía sin mirar RN-025 (c) | `RN_025_the_punches_of_the_next_shift_without_its_entry_open_its_workday_…` |
| Cualquier marcaje tardío cuenta como la salida tardía | `RN_023_a_near_duplicate_after_the_maximum_…` (tras una pausa tardía, la salida tardía sigue entrando) |
| Sin la regla del casi duplicado | 3 pruebas, entre ellas `RN_023_the_window_of_the_near_duplicate_includes_its_edge` |
| Casi duplicado de cualquier tipo | `RN_023_only_a_punch_of_the_same_type_as_the_last_one_is_a_near_duplicate` |
| Ventana del casi duplicado con `<` | `RN_023_the_window_of_the_near_duplicate_includes_its_edge` y la de los valores de las reglas |
| Casi duplicado tardío desde el alcance (`≥`) | `RN_023_a_near_duplicate_after_the_maximum_…` |
| Casi duplicado nunca tardío | 3 pruebas, entre ellas las propiedades INV-01 y P-4 |
| El casi duplicado se compara con el último marcaje que no es tardío | `RN_023_a_near_duplicate_after_the_maximum_…` |
| Otro turno sin la parte de la entrada | 4 pruebas, entre ellas `RN_004_an_entry_while_a_workday_without_a_shift_is_open_…` |
| Otro turno sin mirar si el turno de su fecha ya se tomó | 3 pruebas, entre ellas `RN_005_b_an_entry_in_the_shift_of_its_date_that_another_workday_took_…` |
| Otro turno de su propia fecha también para los que no son entrada | `RN_025_a_punch_that_is_not_an_entry_leaves_the_workday_only_for_the_shift_of_another_date` |

### Trazabilidad

| Regla | Código | Pruebas |
|---|---|---|
| RN-004 (ejemplos, ventana con su borde, el más cercano, empate, retardo grande, fuera de turno, entrada con una jornada sin turno abierta) | `WorkdayGrouping.Associate`, `BelongsToAnotherShift`, `WorkdayCalendar.DayOf` | `RN_004_*` (9, una con 2 casos) |
| RN-005 (ejemplo de turno partido, (a), (b) con su borde, otro turno, el mismo turno, el turno de su fecha ya tomado, tras una salida sin entrada, tiempo después del horario, `DoubleShift` y `Ordinal`) | `WorkdayGrouping.Group`, `MayContinue`, `IsAnotherShift`, `Builder.LastClockOut`, `Builder.ReachWith`, `WorkdayGroup.Ordinal` | `RN_005_*` (26) y `The_workdays_of_a_date_are_numbered_in_order` |
| RN-005 (jornada abierta, su vencimiento, entrada con la jornada abierta, `ClockOut` tardío con su borde) | `Builder.Deadline`, `Builder.Reach`, `WorkdayGroup.OpenUntil`, `WorkdayGroup.Late` | `RN_005_an_open_workday_stays_open_…`, `RN_005_b_a_segment_that_opens_before_the_scheduled_end_plus_the_grace_…` (3 casos), `RN_005_an_entry_while_the_workday_is_open_…`, `RN_005_a_late_exit_joins_the_open_workday_…` (3 casos), `RN_005_after_a_late_exit_the_next_entry_opens_a_new_workday`, `RN_005_without_a_schedule_the_first_exit_after_the_maximum_is_the_late_exit_…`, `RN_005_only_the_first_exit_after_the_maximum_is_the_late_exit_…`, `RN_005_with_the_workday_open_an_exit_up_to_its_entry_plus_the_maximum_…` |
| RN-025 (c) (salida sin entrada: a qué jornada pertenece, también después del primer marcaje de una jornada; solo el turno de otra fecha la saca) | `WorkdayGrouping.Associate`, `BelongsToAnotherShift`, `IsAnotherShift`, `IsLateExit` | `RN_025_an_exit_without_its_entry_belongs_to_the_shift_…`, `RN_025_the_containment_of_an_exit_without_its_entry_ends_at_the_grace`, `RN_025_an_exit_of_the_next_shift_within_the_reach_of_a_closed_workday_…`, `RN_025_the_punches_of_the_next_shift_without_its_entry_open_its_workday_…`, `RN_025_a_punch_that_is_not_an_entry_leaves_the_workday_only_for_the_shift_of_another_date` |
| RN-002, RN-003 (zona por día, fija desde el primer marcaje aunque la salida caiga en un día de otra zona; CP-29) | `CalendarDay`, `WorkdayCalendar.DayOf`, `WorkdayGroup.ReferenceZone` | `RN_002_and_RN_003_each_workday_takes_the_zone_…`, `A_change_of_zone_between_two_days_…`, la propiedad de RN-004 y RN-005 |
| RN-024 (sincronización tardía; CP-31 b) | `WorkdayGrouping.Group` (recalcula sobre el conjunto completo) | `RN_024_an_entry_that_syncs_late_joins_the_exit_…`, `RN_024_example_an_offline_entry_before_an_online_one_…`, `INV_02_the_workdays_do_not_depend_on_the_order_of_arrival` |
| RN-020 y RN-023 en la agrupación (el casi duplicado se queda en su jornada, con su borde, solo del mismo tipo, tardío después del máximo, sin quitarle la salida al tramo) | `PunchPairing.InForce`, `Builder.IsNearDuplicate`, `WorkdayGroupingRules.DuplicateWindow` | `RN_020_an_invalidated_punch_does_not_open_or_join_a_workday`, `RN_023_*` (8, una con 2 casos) |
| INV-01 (`W_d ≤ open_workday_max_hours`) | `Builder.Reach`, `Builder.ReachWith`, `MayContinue`, `KeepsItsExit` | `INV_01_the_punches_paired_in_a_workday_stay_within_…` (2,000 casos) |
| INV-02 | `WorkdayGrouping.Group` | `INV_02_the_workdays_do_not_depend_on_the_order_of_arrival` (2,000 casos × 4 permutaciones) |
| P-4 (cada marcaje que cuenta en exactamente una jornada) | `WorkdayGrouping.Group` | `P_4_every_punch_that_counts_is_in_exactly_one_workday_…` (2,000 casos) |
| Validación del calendario y de las reglas; los valores llegan de las reglas (invariante 7 de AI-01) | `WorkdayCalendar.Of`, `WorkdayGrouping.Group`, `WorkdayGroupingRules` | `The_calendar_has_consecutive_days_…`, `The_values_of_the_rules_are_not_negative_…` (5 casos), `The_values_of_RN_004_RN_005_and_RN_023_come_from_the_rules_…` |

### Cambios a docs propuestos

- **03 RN-004:** decir a qué jornada pertenece un marcaje que no es entrada y la abre (el turno que lo contiene hasta `fin + missing_clockout_grace_hours`), y que con zonas distintas por día la fecha local es la del día cuyo 00:00–24:00 contiene el instante.
- **03 RN-005:** decir que `ClockIn + open_workday_max_hours` se cuenta desde la primera entrada de la jornada, que una entrada no continúa la jornada si su tramo pasaría de ese límite, que un tramo abierto en `fin + gracia` o después solo vence en ese límite, que solo una jornada de cada fecha toma el turno, que la salida tardía es una sola (el primer `ClockOut` después de ese límite que no sea de otro turno) y cualquier otro marcaje posterior abre su jornada, que "otro turno" (RN-004 para una entrada, RN-025 (c) para los demás marcajes) se revisa para todo marcaje que se une a una jornada ya empezada, salvo los de la jornada abierta hasta `ClockIn + open_workday_max_hours`, y que es el turno de otra fecha o, para una entrada, el de su fecha que ninguna jornada tomó; y que "tras un `ClockOut`" incluye una salida sin su entrada, con el límite contado desde la entrada que continúa la jornada.
- **03 RN-023:** decir que el casi duplicado se queda en la jornada del marcaje anterior aunque RN-004 o RN-025 (c) lo dieran a otro turno, y que después de `ClockIn + open_workday_max_hours` entra como la salida tardía, sin emparejarse.
- **03 RN-002 / RN-149:** decir que la zona de la jornada es la de la fecha local de su primer marcaje cuando difiere de la de su `WorkdayDate`.

## 4. Clasificación, límite, banderas y la fachada (parte 16d)

| Qué | Dónde | Cómo |
|---|---|---|
| Entradas | `WorkdayInputs`, `WorkdayDay`, `WorkdayRuleSet` (`WorkdayCalculator.cs`) | Los marcajes con su valor vigente, los días consecutivos con lo que el motor necesita de cada uno (zona, horas programadas, pausas del horario, tipo de día, festivo y designado, versión de la plantilla, modalidad de RN-140, menor de 16, exención total de RN-241, convenio de RN-168, extra preautorizada) y el instante del cálculo (`AsOf`). Los valores (`WorkdayRuleSet`) traen las políticas de 16b y 16c, la ventana nocturna, el umbral de la mixta, los tres máximos diarios, el de menores de 16 y el valor menor de la empresa, todos del conjunto legal y las políticas vigentes, nunca constantes. |
| Fachada | `WorkdayCalculator.Calculate` | Agrupa (16c), empareja (16a) y calcula las horas (16b) de cada jornada, y le agrega su clasificación, su límite y sus banderas. Devuelve una `WorkdayResult` por jornada, en orden. |
| Clasificación (RN-045) | `WorkdayCalculator.Result` con `WorkdayClassifier` de `Scheduling.Contracts` | `Actual`: los intervalos efectivos de la jornada (`WorkedTime.EffectiveIntervals`) en la zona de la jornada (`ActualWorkdayType`, con sus minutos nocturnos). `WorkdayType`: la de `ScheduledHours.Effective` (tramos menos pausas programadas que no computan) en la zona de la jornada si la jornada tomó el turno; si no, la real (RN-044). |
| Límite diario (RN-046) | `WorkdayCalculator.DailyLimit` | `L_d` según `WorkdayType`; con menos de 16 años en la fecha, a lo más el de menores; a lo más el valor de la empresa. |
| Jornada abierta (RN-005) | `WorkdayCalculator.Result`, `Suppressed` | `Open` si `AsOf` es anterior a `OpenUntil` (16c). Mientras tanto no faltan ni la salida ni el fin de la pausa abierta; desde `OpenUntil`, `MissingPunch(ClockOut)` e `Incomplete`. |
| Banderas (RN-030, RN-031, RN-241, RN-168) | `WorkdayFlags` | `Open`, `Incomplete` (queda algún `MissingPunch`), `Provisional` (un marcaje en revisión o uno fuera de secuencia), `Corrected`, `Disputed` (también por la corrección que invalidó un marcaje de la jornada), `NoAgreement`, `Exempt`. `PostClose` existe y el motor nunca la pone. |
| Marcajes invalidados (RN-020, RN-162) | `WorkdayCalculator.Invalidated`, `WorkdayResult.Invalidated` | Un marcaje `Invalidated` no cuenta, pero se queda con la jornada en la que cae para que su corrección la marque (`Corrected`, y `Disputed` si es `EmployerResolved`): la que lo contiene entre su primer y su último marcaje o, si ninguna, la más cercana hasta `open_workday_max_hours` (en empate, la anterior). Más lejos no es de ninguna. |
| Columnas de ENT-WorkdayRecord | `WorkdayResult` | `WorkdayDate`, `Ordinal`/`DoubleShift`, `ReferenceTimeZone`, `WorkMode`, `DayKind`, `IsHoliday`, `IsDesignatedToWork`, `WorkdayType`, `ActualWorkdayType`, `ScheduleVersionId`, `ExpectedStartUtc`, `ExpectedEndOrdinaryUtc`, `FirstClockInUtc`, `LastClockOutUtc`, `ScheduledMinutes`, los minutos de 16b, `L_d`, las banderas, los tramos y los marcajes de la jornada. Lo que depende de retardos, faltas o extra queda para F2. |
| Pruebas | `WorkdayCalculatorTests`, `WorkdayCalculatorPropertyTests` | 224 pruebas en el proyecto al terminar la 16d, 3 de ellas propiedades nuevas de 2,000 casos. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`Calculate` devuelve una lista, una `WorkdayResult` por jornada.** 10 BLK-F1-016 escribe `→ WorkdayResult`, pero los marcajes de una ventana (RN-024, d−1..d+1) dan varias jornadas y BLK-F1-017 guarda cada una.
- `SUPUESTO:` **El motor recibe los hechos de cada día ya resueltos.** La zona, las horas y pausas programadas, el tipo de día, el festivo, la modalidad (RN-140), la edad, la exención (RN-241), el convenio (RN-168) y la extra preautorizada vienen de Scheduling, Organización y Compliance; los arma BLK-F1-017. El motor no lee `DayContext` ni el catálogo, y el instante del cálculo (`AsOf`) también se lo dan: no tiene reloj.
- `SUPUESTO:` **Los hechos de la jornada son los del día de su `WorkdayDate`, no los del día de su primer marcaje.** Una entrada a las 22:00 del lunes que toma el turno de las 00:00 del martes es una jornada del martes: su festivo, su convenio, su edad y su exención son los del martes.
- `SUPUESTO:` **La clasificación del horario se recalcula en la zona de la jornada.** RN-149 dice que la clasificación se evalúa en la zona de la jornada. Scheduling guarda `ScheduledWorkdayType` de la versión con la zona del día; las dos solo difieren si la zona cambia entre la fecha local del primer marcaje y la `WorkdayDate`.
- `SUPUESTO:` **Solo la jornada que tomó el turno tiene horario.** Sus pausas programadas, su inicio esperado, su extra preautorizada, su `ScheduleVersionId` y su `S_d`. Las demás jornadas de esa fecha (`DoubleShift`) y las que quedaron fuera de turno se calculan sin horario (RN-044) y las gobierna su clasificación real.
- `SUPUESTO:` **Con la jornada abierta solo se suprimen `MissingPunch(ClockOut)` y `MissingPunch(BreakEnd)`.** La falta de entrada de una salida sin entrada ya es un hecho aunque la jornada siga abierta, así que la jornada es `Open` e `Incomplete` a la vez. La jornada vence en `OpenUntil` exactamente (RN-005: "al vencer").
- `SUPUESTO:` **Un marcaje fuera de secuencia ya hace `Provisional` la jornada.** D18 lo manda a "en revisión", pero quien guarda ese cambio de estado es BLK-F1-017; mientras tanto el motor no presenta la jornada como definitiva.
- `SUPUESTO:` **La exención total (RN-241) quita todo `MissingPunch` y deja la bandera `Exempt`; las horas se calculan igual.** Si el trabajador exento marcó, sus marcajes cuentan.
- `SUPUESTO:` **Un marcaje invalidado marca la jornada en la que cae.** La tabla de estados de 03 pide, para `InvalidatePunch` → `Accepted` / `EmployerResolved`, "recálculo; `Disputed` si `EmployerResolved`", y RN-031 marca `Corrected` la jornada con algún valor corregido; pero el marcaje invalidado ya no cuenta (RN-020) y por eso no queda en ninguna jornada por la agrupación. Se queda con la que lo contiene entre su primer y su último marcaje; si ninguna lo contiene (una entrada duplicada antes de la primera, una salida errónea después de la última), con la más cercana hasta `open_workday_max_hours`, y en empate con la anterior. Más lejos no hay jornada que marcar: la corrección queda en su propio registro (RN-165). No se usa RN-004 porque el calendario solo tiene que cubrir los marcajes que cuentan.
- `SUPUESTO:` **El valor menor de la empresa (RN-046, nivel M) es un solo límite diario para los tres tipos.** Si la empresa fijara uno por tipo, cambia la entrada, no el motor.
- `SUPUESTO:` **`PostClose` es de quien guarda la jornada.** Pide comparar con el periodo cerrado, que el motor no ve (BLK-F1-017).

### Evidencia de mutación

Cada cambio se hizo a propósito en `WorkdayCalculator.cs`, con las pruebas sin tocar, y se revirtió:

| Mutación | Pruebas que fallan |
|---|---|
| El horario no gobierna (siempre la clasificación real) | 5 pruebas, entre ellas `RN_045_the_schedule_governs_…` y la propiedad INV-07 |
| El horario se clasifica por sus tramos, sin quitar sus pausas | `RN_045_the_schedule_is_classified_by_its_segments_minus_…` y la propiedad INV-07 |
| El horario se clasifica en la zona del día | `RN_149_…` y la propiedad INV-07 |
| El tiempo real se clasifica en la zona del día | `RN_149_…` y la propiedad INV-07 |
| Toda jornada de la fecha usa el plan del horario | `RN_026_and_RN_027_only_the_workday_that_took_the_shift_…` |
| Sin las pausas del horario | `RN_026_and_RN_027_only_the_workday_that_took_the_shift_…` |
| Sin la extra preautorizada | `RN_026_and_RN_027_only_the_workday_that_took_the_shift_…` |
| Sigue abierta en `OpenUntil` (`≤`) | `RN_005_at_its_deadline_…` (2 casos) |
| Abierta sin mirar `AsOf` | 8 pruebas, entre ellas la propiedad RN-031 |
| Con la jornada abierta se suprime toda falta | `RN_025_an_exit_without_its_entry_is_missing_its_entry_even_while_…` |
| La exención no suprime las faltas | `RN_241_…` y la propiedad RN-031 |
| Con la jornada abierta falta el fin de la pausa | `RN_005_while_open_…` y la propiedad RN-031 |
| `Provisional` sin los fuera de secuencia | `RN_022_and_D18_…` y la propiedad RN-031 |
| `Provisional` sin los marcajes en revisión | `RN_030_…` y la propiedad RN-031 |
| `Corrected` se toma de `Disputed` | `RN_162_…` (2 casos) y la propiedad RN-031 |
| `Corrected` sin los marcajes invalidados | 5 pruebas, entre ellas `RN_162_an_invalidated_punch_does_not_count_but_…` y la propiedad RN-031 |
| `Disputed` sin los marcajes invalidados | 5 pruebas, entre ellas `RN_162_an_invalidated_punch_between_two_workdays_…` y la propiedad RN-031 |
| Un marcaje invalidado va con la jornada más lejana (`MaxBy`) | `RN_162_an_invalidated_punch_between_two_workdays_…` (2 casos) y la propiedad RN-031 |
| Hasta `open_workday_max_hours` con `<` | `RN_162_an_invalidated_punch_outside_every_workday_…` (caso de 02:00) y la propiedad RN-031 |
| La distancia después de la jornada se mide desde su primer marcaje | 3 pruebas, entre ellas la propiedad RN-031 |
| Los marcajes que cuentan pasan como invalidados | 10 pruebas, entre ellas la propiedad RN-031 |
| Los invalidados sin el orden de RN-021 | `RN_162_an_invalidated_punch_does_not_count_but_…` (3 casos) |
| Sin la guarda de "ninguna jornada" | 4 pruebas, entre ellas `RN_162_without_any_workday_…` |
| Sin `NoAgreement` | 3 pruebas, entre ellas la propiedad RN-031 |
| Sin la bandera `Exempt` | `RN_241_…` y la propiedad RN-031 |
| `Incomplete` con las faltas antes de suprimirlas | 6 pruebas, entre ellas la propiedad RN-031 |
| Sin el tope de menores de 16 | 6 pruebas, entre ellas la propiedad INV-07 |
| Sin el valor de la empresa | 3 pruebas, entre ellas la propiedad INV-07 |
| Límites de nocturna y mixta cruzados | 9 pruebas, entre ellas los ejemplos de RN-045 |
| `ScheduleVersionId` también en la jornada sin horario | `RN_045_and_RN_005_a_second_workday_of_the_date_…` |
| `LastClockOut` es la salida del último tramo aunque esté abierto | `the_expected_times_come_from_the_shift_…` |
| Sin validar el umbral de la mixta | `the_daily_limits_and_the_threshold_…` (sin marcajes; con marcajes lo rechaza `WorkdayClassifier`) |
| Sin validar el valor de la empresa | `the_daily_limits_and_the_threshold_…` |
| Los hechos son los del día anterior a la `WorkdayDate` | 5 pruebas, entre ellas `RN_004_the_facts_of_the_day_…` |
| El tope de menores se aplica a los mayores | 25 pruebas |

### Trazabilidad

| Regla | Código | Pruebas |
|---|---|---|
| RN-045 (los 5 ejemplos, con y sin horario) | `WorkdayCalculator.Result`, `WorkdayClassifier` | `RN_045_and_RN_046_examples_…` (10 casos) |
| RN-045 (el horario gobierna, de día y de noche; se clasifican sus tramos menos sus pausas que no computan) | `WorkdayCalculator.Result` | `RN_045_the_schedule_governs_…`, `RN_045_a_night_schedule_governs_…`, `RN_045_the_schedule_is_classified_by_its_segments_minus_…` |
| RN-044, RN-045 y RN-005 (la segunda jornada de la fecha no tiene horario) | `WorkdayCalculator.Result` | `RN_045_and_RN_005_a_second_workday_of_the_date_has_no_schedule_…` |
| RN-149 (clasificación en la zona de la jornada; CP-29) | `WorkdayCalculator.Result` | `RN_149_the_schedule_and_the_real_time_are_classified_in_the_zone_of_the_workday_…` |
| RN-046 (tipos, menores de 16, valor de la empresa) | `WorkdayCalculator.DailyLimit` | `RN_046_the_daily_limit_…` (10 casos) |
| RN-005 (jornada abierta y su vencimiento, con y sin horario, pausa abierta) | `WorkdayCalculator.Result`, `Suppressed` | `RN_005_before_its_deadline_…`, `RN_005_at_its_deadline_…` (5 casos), `RN_005_while_open_neither_the_exit_nor_the_end_of_its_break_…` |
| RN-025 (la falta de entrada no se suprime) | `Suppressed` | `RN_025_an_exit_without_its_entry_is_missing_its_entry_even_while_…` |
| RN-241 (y las horas se calculan igual) | `Suppressed`, `WorkdayFlags.Exempt` | `RN_241_a_total_exemption_…` (2 casos) |
| RN-030, RN-022 y D18 (`Provisional`) | `WorkdayCalculator.Result` | `RN_030_a_punch_under_review_…`, `RN_022_and_D18_a_punch_out_of_sequence_…` |
| RN-162 (`Corrected`, `Disputed`) | `WorkdayCalculator.Result` | `RN_162_a_corrected_value_and_a_value_resolved_by_the_employer_…` (4 casos) |
| RN-162, RN-020 y la tabla de estados de 03 (`InvalidatePunch`: el marcaje invalidado no cuenta y su corrección marca la jornada en la que cae) | `WorkdayCalculator.Invalidated`, `WorkdayResult.Invalidated` | `RN_162_an_invalidated_punch_does_not_count_but_…` (3 casos), `RN_162_an_invalidated_punch_outside_every_workday_…` (3 casos), `RN_162_an_invalidated_punch_between_two_workdays_…` (3 casos), `RN_162_without_any_workday_…` y la propiedad RN-031 |
| RN-168 (`NoAgreement`) | `WorkdayCalculator.Result` | `RN_168_without_an_agreement_of_register_…` |
| RN-004 (los hechos del día de la `WorkdayDate`) | `WorkdayCalculator.Calculate` | `RN_004_the_facts_of_the_day_come_from_the_date_of_the_workday_…` |
| RN-026 y RN-027 (solo la jornada con turno usa el plan del horario) | `WorkdayCalculator.Result` | `RN_026_and_RN_027_only_the_workday_that_took_the_shift_…` |
| Columnas de ENT-WorkdayRecord | `WorkdayResult` | `the_expected_times_come_from_the_shift_and_the_real_ones_from_the_segments` y las anteriores |
| INV-04 | `WorkdayCalculator.Calculate` | `INV_04_without_schedules_the_zone_changes_only_the_dates_and_the_classification_…` (2,000 casos, en pares de zonas) |
| INV-07 (y RN-046 con su oráculo) | `WorkdayCalculator.Result`, `DailyLimit` | `INV_07_the_classification_counts_the_minutes_between_20_and_6_local_…` (2,000 casos) |
| RN-031 | `WorkdayFlags` | `RN_031_the_flags_follow_the_anomalies_the_punches_and_the_facts_…` (2,000 casos) |
| Validación de los valores | `WorkdayCalculator.Calculate` | `each_day_appears_once`, `the_daily_limits_and_the_threshold_of_a_mixed_workday_are_positive` (7 casos, con y sin marcajes) |

### Cambios a docs propuestos

- **10 BLK-F1-016:** escribir la salida como una lista (`IReadOnlyList<WorkdayResult>`, una por jornada) y agregar el instante del cálculo (`AsOf`) a las entradas.
- **03 RN-045 / RN-149:** decir que la clasificación del horario se calcula en la zona de la jornada aunque difiera del `ScheduledWorkdayType` de la versión.
- **03 RN-031:** decir que `Provisional` también cubre un marcaje fuera de secuencia que todavía no pasa a revisión, y que con la jornada abierta solo se suprimen la falta de salida y la del fin de la pausa abierta.
- **03 RN-241:** decir que con la exención total las horas de los marcajes que haya se calculan igual.
- **03 RN-031 / tabla de estados:** decir a qué jornada marca la corrección que invalida un marcaje: la que lo contiene entre su primer y su último marcaje o la más cercana hasta `open_workday_max_hours` (en empate, la anterior).

## 5. Casos legales, zonas y cierre (parte 16e)

| Qué | Dónde | Cómo |
|---|---|---|
| *Fixtures* de 03 §15 | `tests/fixtures/legal/CP-01.yaml`, `CP-02.yaml`, `CP-03.yaml` | El formato de 11 §3.2. El título, las reglas y los valores esperados se copian de la tabla y los casos de 03 §15; `docs` es la variable `{{DOCS_TAG}}`. CP-01 trae su variante "comida con salida libre"; CP-02, los cuatro horarios del caso (15:00–22:30, 17:00–00:30, 05:00–13:00 y 22:00–05:00); CP-03, la noche del 6 al 7 de noviembre y el sábado 13 de marzo marcado exacto. |
| Lector | `LegalCases/LegalFixture.cs` (YamlDotNet 18.1.2, MIT, solo en el proyecto de pruebas; subió de 18.1.0 por la vulnerabilidad alta GHSA-r5w3-c3gf-w53h) | Estricto: una llave desconocida o que falta, un valor que no es del tipo esperado, un enum escrito por número, una zona que no está en la tzdb, una pausa fuera de su turno, un `patch` que no apunta a algo que ya existe en `context`, `schedule` o `punches`, o una hora local que el cambio de horario repite u omite, son error. Así un *fixture* no pasa por algo que el lector ignoró. |
| Entradas que arma | `LegalFixture.Scenario` | Los turnos en la zona del caso (un fin a la misma hora o antes del inicio es del día siguiente; una pausa antes del inicio del turno, también) y su `S_d` con `ScheduledHours` (su propia lectura de RN-003; ver el `SUPUESTO:` de `S_d`); los días desde el anterior a la primera fecha hasta el posterior a la última, con turno los que lo tienen y los demás según la semana de 03 §15 (sábado no laborable, domingo descanso); los valores del catálogo de 2027 con las políticas del caso, y el instante del cálculo siete días después del último marcaje, así que la jornada ya cerró. |
| *Runner* | `LegalCases/LegalCaseTests.cs` | Cada caso y cada variante pasa por `WorkdayCalculator.Calculate` y da exactamente una jornada. Revisa `workdayDate`, `classification`, `nightMinutes`, `dailyLimitMinutes`, `scheduledMinutes`, `computableBreakMinutes` y `workedMinutes`. Lo que calcula otro bloque (`lateArrivalMinutes`, `shortfallMinutes`, `excessMinutes`, `ordinaryCapMinutes`, `overtime`) está en `pending` con su bloque y se reporta en la salida de la prueba. |
| Regla 3 de 11 §3.2 | `A_key_of_what_is_expected_is_checked_or_pending_on_another_block_that_has_not_merged` | Una llave que el *runner* no revisa y no está pendiente hace fallar; una llave pendiente que el *runner* ya revisa, también, y una pendiente de BLK-F1-016. Cuando BLK-F2-005 o BLK-F2-011 agreguen su llave al *runner*, el *fixture* que todavía la tenga pendiente falla hasta quitarla. |
| TST-078 en el motor | `Workdays/MexicanZonesTests.cs` | Las 12 zonas de la tabla son exactamente `MexicoTimeZones.All`. Una jornada nocturna que cruza medianoche en cada zona. Las noches de cambio de horario en la frontera (7, 9 y 8 horas reales, nueve casos). Una hora repetida (de la primera a la segunda 01:30 es una hora) y una omitida. El viajero Tijuana → CDMX: cada jornada toma la zona de su entrada y sus tiempos son los de un calendario todo en CDMX. La propiedad de 2,000 casos con la zona de cada día al azar entre las 12: cambian las fechas y la clasificación, nunca los tiempos. |
| Una línea del motor | `WorkdayGrouping.Associate` | `if (day.Scheduled is not { } shift)` pasa a `var shift = day.Scheduled; if (shift is null)`, sin cambio de comportamiento. Con el patrón, el mutante que lo niega no compila y Stryker descarta todos los mutantes de la función, así que RN-004 quedaba sin medir. |
| Pruebas | `LegalCaseTests`, `LegalFixtureTests`, `MexicanZonesTests`, `IntervalSetTests` y una nueva en cada una de `WorkdayCalculatorTests`, `WorkedTimeCalculatorTests` y `WorkdayGroupingTests` | 285 pruebas en el proyecto al terminar la 16e. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El *runner* solo revisa lo que calcula el motor.** El ejemplo de 11 §3.2 deja `lateArrivalMinutes: 0` sin pendiente, pero el retardo es de BLK-F2-005 (10 BLK-F1-016, "No incluye"), así que en CP-01 está pendiente de BLK-F2-005. `shortfallMinutes` de CP-03 también; `excessMinutes`, `ordinaryCapMinutes` y `overtime`, de BLK-F2-011.
- `SUPUESTO:` **Un bloque "tiene merge" cuando el *runner* revisa sus llaves.** El *runner* no puede ver qué bloques ya están en `main`; la regla 3 de 11 §3.2 se cumple porque el bloque que calcula una llave la agrega a `Checks` en su PR, y ese PR falla mientras algún *fixture* la tenga pendiente.
- `SUPUESTO:` **Las llaves de `expect` que no están en el ejemplo de 11 §3.2 vienen de 03 §15.** `nightMinutes` (la N de CP-02), `computableBreakMinutes` (la "comida computable" de CP-01, 30 min), `excessMinutes` (`Excess_d` de CP-01), `ordinaryCapMinutes` (`C_d` de CP-03) y `shortfallMinutes` (el "sin faltante" de CP-03). El nombre en inglés y en minutos sigue al del ejemplo.
- `SUPUESTO:` **Las políticas de otro bloque se aceptan sin efecto y una desconocida es error.** `Attendance.grace_in_minutes` y `Attendance.grace_out_minutes` son del retardo (BLK-F2-005); `Attendance.break_overrun_grace_minutes` y `Attendance.early_arrival_counts` cambian las reglas del motor. `distributionAgreement` (CP-03) tiene que ser `true` o `false` y no cambia nada aquí: solo mueve `C_d` (RN-080, BLK-F2-011).
- `SUPUESTO:` **En el *runner*, `S_d` es una entrada del motor, no algo que se verifique contra Scheduling.** El motor devuelve el `ScheduledHours` que recibe; en producción lo arma BLK-F1-017 desde Scheduling y aquí lo arma `LegalFixture` con su propia lectura de RN-003. Por eso `scheduledMinutes` del *runner* solo comprueba que el *fixture* coincide con 03 §15 y que el motor no lo cambia. El cálculo de producción de esos `S_d` (CP-01: 420 y 390 con salida libre; CP-03: 480 el 6-nov y 360 el 13-mar en Ciudad Juárez) se prueba en `Jornada.Modules.Scheduling.Tests` (`ScheduledDayTests`, `CP_01_…` y `CP_03_…`).
- `SUPUESTO:` **Una hora local repetida u omitida en un marcaje es error del *fixture*.** Un marcaje es un instante y `local` no dice cuál de las dos 01:30 es; los casos de horas repetidas y omitidas de TST-078 se escriben en `MexicanZonesTests` con instantes.
- `SUPUESTO:` **`docs` se queda en `{{DOCS_TAG}}` hasta que el dueño cree el tag.** 10 §1 y `docs/development/ajustes-del-repositorio.md` §8 lo dejan pendiente; el PR que cree el tag cambia la prueba y los *fixtures* juntos (regla 2 de 11 §3.2).
- `SUPUESTO:` **Este bloque exige el *fixture* de CP-01, CP-02 y CP-03; el de los demás CP llega con su bloque.** El job `traceability` de 11 §2, que exige un *fixture* por cada CP, todavía no existe y no es de este bloque.
- **TST-001 y TST-003 quedan en su parte de `W_d` y clasificación** (11 §2.2, la columna de bloques): la extra no autorizada de CP-01 y los 63 minutos de CP-03 son de BLK-F2-011. **TST-078** queda en su parte del motor; la exportación ISO 8601 con desplazamiento y nombre IANA es de BLK-F2-006.

### Cobertura y mutación

Medidas sobre el motor (`Domain/Workdays` de `Jornada.Modules.Attendance`), con las 285 pruebas del proyecto, en local; el umbral es el de 10 BLK-F1-016 y 11 §5.2.

| Medida | Herramienta | Resultado | Umbral |
|---|---|---|---|
| Líneas | coverlet.console 10.1.1 | 100 % (596 de 596) | ≥ 90 % |
| Ramas | coverlet.console 10.1.1 | 99.77 % (440 de 441) | ≥ 85 % |
| Mutación | Stryker.NET 5.1.0 (`mtp`, `Domain/Workdays/**`) | 87.83 % (505 de 575 mutantes probados: 499 muertos, 6 por tiempo, 70 vivos) | ≥ 70 % |

La rama que falta está en el `foreach` de las pausas programadas sin marcar de `WorkedTimeCalculator.Compute`. Por archivo, la mutación queda entre 80 % y 100 % en los que tienen lógica (`WorkdayGrouping` 97.2 %, `WorkedTimeCalculator` 87.2 %, `PunchPairing` 82.9 %, `IntervalSet` 81.8 %, `WorkdayCalculator` 81.8 %, `WorkdayCalendar` 80.0 %). Stryker no probó 89 mutantes que no compilan (por ejemplo `Count()` por `Sum()`, o quitar el cuerpo de un método que devuelve un valor) ni 110 que descarta por filtro.

Los 70 vivos, por qué no son una prueba que falte:

- **Mensajes de las excepciones (16) y validaciones de nulo (22).** Las pruebas exigen el tipo de la excepción, no su texto. Los nulos los descarta el compilador (*nullable* activado y `TreatWarningsAsErrors`), y sin la validación el siguiente acceso lanza igual.
- **`|=` por `^=` en las banderas (7).** Cada bandera se pone una sola vez sobre `None`, así que las dos operaciones dan lo mismo.
- **Bordes entre instantes iguales (19).** `Earliest`, `Latest`, `Overlap`, `Distance`, las uniones y diferencias de `IntervalSet`, la distancia y la contención de RN-004 y la distancia de un marcaje invalidado a una jornada (`Gap`; dentro de la jornada, cambiar el cero por la distancia a su último marcaje da un valor negativo que sigue siendo el menor): con los dos lados iguales, `<` y `≤` (o `>` y `≥`) dan el mismo resultado o el caso lo decide otra regla antes. La excepción es la contención de RN-004: solo cambia con una salida sin entrada marcada en el instante exacto del inicio de su turno, que no tiene prueba.
- **Validaciones que otra validación cubre (3).** Quitar el `throw` de "cada día una vez" en `Calculate` (lo rechaza después `WorkdayCalendar.Of`), el `break` de `TakeFromStart` (con lo que queda en cero ya no toma nada) y la validación de una cantidad negativa en `TakeFromStart` (el motor nunca la pide).
- **Desempates (1).** El `ThenBy` de `Match` por la ventana más temprana solo decide entre dos pares con el mismo traslape y la misma distancia.
- **El orden del descuento de las pausas sin marcar (1).** Solo importa si dos pausas programadas sin marcar traslapan sus ventanas; ningún caso de 03 lo tiene y no tiene prueba.
- **Otros (1).** `checked` en `WorkdayMinutes.Of`: un desbordamiento pide más de 4,000 años de jornada.

Antes de medir, Stryker descartaba los 130 mutantes de `Associate` (RN-004) porque uno no compilaba (`is not { } shift` negado deja `shift` sin asignar); con la línea cambiada se miden todos. La primera corrida, sin esa función, dio 84.26 %. Dos vivos eran pruebas que faltaban y ya están: una pausa con tipo que computa aunque el horario tenga otras que no (`Any` por `All`), y las ventanas en cero (`<` por `≤` en la validación).

El CI no corre Stryker: 11 §5.2 lo pide nocturno y el job se propone abajo, a la espera de la decisión del dueño sobre el presupuesto de CI.

### Trazabilidad

| Regla o prueba | Código | Pruebas |
|---|---|---|
| TST-001 (CP-01, `W_d` y clasificación; con su variante) | `LegalCases/LegalCaseTests.cs`, `tests/fixtures/legal/CP-01.yaml` | `The_workday_of_a_legal_case_has_what_03_expects_except_what_is_pending` (CP-01, 2 casos) |
| TST-001 (CP-01, `S_d` con el cálculo de Scheduling: 420 y 390) | `DayDefinition.Resolve` (Scheduling, RN-003) | `ScheduledDayTests.CP_01_the_night_of_22_to_05_counts_its_meal_…` (2 casos) |
| TST-002 (CP-02, los cuatro horarios) | `tests/fixtures/legal/CP-02.yaml` | La misma teoría (CP-02, 4 casos) y, de las propiedades, INV-07 (16d) |
| TST-003 (CP-03, `W_d` y clasificación; con su variante) | `tests/fixtures/legal/CP-03.yaml` | La misma teoría (CP-03, 2 casos) |
| TST-003 (CP-03, `S_d` con el cálculo de Scheduling: 480 y 360) | `DayDefinition.Resolve` (Scheduling, RN-003) | `ScheduledDayTests.CP_03_in_Ciudad_Juarez_the_night_of_22_to_05_…` (2 casos) |
| 11 §3.2 (formato, reglas 1 a 3) | `LegalFixture`, `LegalCaseTests`, `LegalFixtures` | `The_cases_of_this_block_have_their_fixture`, `A_fixture_is_a_case_of_03_with_its_title_and_its_rules_and_comes_from_the_frozen_docs`, `A_key_of_what_is_expected_is_checked_or_pending_on_another_block_that_has_not_merged`, `The_policies_that_only_other_blocks_read_are_of_blocks_that_have_not_merged` y `LegalFixtureTests` (20 casos) |
| TST-078 (las 12 zonas, medianoche, cambio de horario, horas repetidas u omitidas, viajero, propiedad) | `WorkdayGrouping`, `WorkedTimeCalculator`, `WorkdayCalculator` | `MexicanZonesTests` (25 casos, uno de ellos la propiedad de 2,000 casos) |
| RN-001…RN-005 y RN-149 en las 12 zonas | `WorkdayGrouping.Associate`, `WorkdayCalculator.Result` | `A_night_workday_that_crosses_midnight_…` (12 casos), `On_the_nights_the_border_changes_its_offset_…` (9 casos), `A_traveller_from_Tijuana_to_Mexico_City_…` |
| RN-025 (una jornada de solo una salida) | `WorkdayResult.FirstClockIn`, `LastClockOut` | `RN_025_a_workday_of_only_an_exit_has_neither_its_first_entry_nor_its_last_exit` |
| `IntervalSet` (un intervalo abierto no se cuenta) | `IntervalSet.Of` | `An_interval_open_at_one_end_is_not_time_the_engine_can_count` |
| RN-026 (una pausa con tipo computa si la de su tipo computa, aunque el horario tenga otras que no) | `WorkedTimeCalculator.Counts` | `RN_026_a_break_with_its_type_counts_if_the_break_of_its_type_counts_even_with_others_in_the_schedule_that_do_not` |
| RN-004, RN-005 y RN-023 (las ventanas pueden ser cero) | `WorkdayGrouping.Group` | `The_windows_of_the_rules_may_be_zero` |

### Cambios a docs propuestos

- **11 §3.2:** decir qué llaves de `expect` existen (las de esta parte y las que agreguen BLK-F2-005 y BLK-F2-011), que una hora local repetida u omitida en `local` es error del *fixture*, cómo se resuelve un turno o una pausa que cruza medianoche, qué días arma el *runner* alrededor del caso y con qué tipo, y que `lateArrivalMinutes` del ejemplo es de BLK-F2-005, así que va en `pending` mientras no tenga merge.
- **11 §3.2, regla 3:** escribirla como la cumple el *runner*: el bloque que calcula una llave la agrega al *runner* y en ese PR ningún *fixture* puede tenerla pendiente.
- **11 §5.2 y 10 BLK-F1-016:** la mutación es "nocturna", pero el CI no tiene un job nocturno de Stryker. Se propone uno para el motor, la proyección, `Integrity` y `TimeTracking.Domain`; agregarlo espera la decisión del dueño sobre el presupuesto de CI (pregunta abierta en [Eduard0corona/ChecadorDigital#210](https://github.com/Eduard0corona/ChecadorDigital/pull/210)).

## 6. Pausa sin clasificar: ni se descuenta ni se acredita (alineación con RN-026, parte 16a)

> Rama `blk/f1-016-pausa-sin-clasificar`, desde `main` en `9377bc61`. **Decisión del dueño del 28-dic-2026**, al preparar el PR de documentación [Eduard0corona/ChecadorDigital#563](https://github.com/Eduard0corona/ChecadorDigital/pull/563) (03 RN-026 «Pausa sin clasificar»; sin fusionar): un `BreakStart` marcado sin tipo no se rechaza ni recibe un tipo inventado; hasta que RR. HH. la clasifique, su duración no se descuenta de `W_d` ni se acredita como pausa de un tipo, y se muestra aparte como provisional. El diseño técnico sigue la recomendación del asistente autorizado por Eduardo en el [comentario 8135317791 del PR #563](https://github.com/Eduard0corona/ChecadorDigital/pull/563#issuecomment-8135317791) (recomendación técnica, no ratificación jurídica). 10 BLK-F1-013 (en #563) pide esta alineación antes de exponer 13e.
>
> La alineación va en dos partes: **16a** (esta), el motor puro y lo mínimo para que compile y quede coherente, sin migración y sin tocar la API; **16b**, la columna `UnclassifiedBreakMinutes` de 06, los contratos (`AttendanceDay`, `WorkdayForExport`), la API, `openapi/v1.json` y la web.
>
> **Revisión del PR [#565](https://github.com/Eduard0corona/ChecadorDigital/pull/565) (28-dic-2026):** el [comentario 8137119295](https://github.com/Eduard0corona/ChecadorDigital/pull/565#issuecomment-8137119295) (recomendación técnica del asistente autorizado por Eduardo; no aprueba el contrato, no es interpretación laboral definitiva ni autoriza el despliegue) respondió las cinco preguntas abiertas de esta parte. Las respuestas 1 (bandera) y 3 (vínculo explícito) ya están en 16a; las demás quedan abajo, en «Respuestas de la revisión», con el lugar donde aterrizan, y el *gate* en «*Gate* de fusión y activación».

| Qué | Dónde | Cómo |
|---|---|---|
| Pausa sin clasificar | `WorkedTime.cs` (`UnclassifiedBreak`, `WorkedTime.Unclassified`, `UnclassifiedBreaks`, `UnclassifiedBreakMinutes`), `WorkedTimeCalculator.Compute` | Una pausa cerrada de un tramo cerrado con `BreakType` nulo conserva su intervalo y su tipo nulo. No suma a `ComputableBreaks`, a `NonComputableBreaks` ni a las pausas descontadas (`deductedBreaks`, de donde sale `ImputedBreakMinutes`). `W_d` conserva su tiempo, salvo otra exclusión válida: la llegada anticipada excluye lo que cae antes de `ExpectedStart`. Sale aparte: cada pausa con su `BreakStart` y su intervalo, su duración real y sus minutos con el piso una sola vez (03 §0.1, INV-06). La identidad `Gross = W_d + NonComp_d + EarlyExcl_d` sigue exacta en duraciones. |
| Provisional | `WorkedTimeCalculator.Compute` | `Provisional` es lo que queda en `W_d` de la unión de los tramos con algún marcaje `UnderReview` y las pausas sin clasificar: la unión de los instantes, nunca la suma de contadores, con un piso por total. Por eso una pausa sin clasificar dentro de un tramo en revisión no cuenta dos veces. `Disputed` se calcula igual, sin las pausas. |
| Liga y reserva | `WorkedTimeCalculator.Match`, `Reserve`, `WorkedTime.PendingBreaks` (`PendingBreak`) | Primero se ligan las pausas **con tipo**, igual que antes: la liga ya ordenaba los pares con tipo antes que los sin tipo, así que para ellas el resultado no cambia. Después, cada pausa programada que ninguna con tipo tomó y cuya ventana traslapa una pausa sin tipo (o, mientras esa pausa no tiene fin, contiene su inicio) queda **pendiente de clasificación**. No se descuenta ni un minuto de su ventana ni se imputa en otro tramo, y no da `BreakOverrun` ni `BreakNotRecorded`. Con varias candidatas, todas quedan pendientes, sin elegir tipo por desempate y sin descontar dos veces. Una pausa programada que ya tomó una con tipo nunca se reserva. Las que ninguna pausa sin tipo toca siguen la regla vigente (pausa imputada, H-001), sin cambio. Cada pendiente es un `PendingBreak` con la pausa programada, su **ordinal** (su lugar en `plan.Breaks`) y los `BreakStart` sin tipo que la reservan (`ReservedBy`, por su instante y luego por su id). El vínculo es muchos a muchos y explícito: una pausa sin tipo puede reservar varias ventanas y una ventana puede quedar reservada por varias pausas, y nunca se reconstruye con los instantes. `PendingBreaks` va en el orden de las ventanas y, a igual inicio, en el de su ordinal. |
| Ordinal estable | `WorkdayInputsReader.Day`, Scheduling (`ScheduledHours.Breaks`) | `plan.Breaks` es `ScheduledHours.Breaks` de `GetDayContext`, «en el orden de la plantilla»: el arreglo de pausas del `DefinitionJson` de la versión de horario (`ScheduleDefinitionJson` → `DayDefinition.Breaks` → `ScheduledDay.Breaks`; en un horario flexible, `FlexibleSchedule.Breaks`), puesto en instantes para la fecha. Así, la misma versión (`ScheduleVersionId`, que la fila ya guarda) y la misma fecha dan el mismo ordinal en cada recálculo; solo la jornada que tomó el turno tiene plan. |
| Bandera `Provisional` (RN-031) | `WorkdayCalculator` (`WorkdayFlags.Provisional`), `WorkdayStates.Provisional` (comentario) | Se enciende también cuando la jornada tiene **cualquier** `BreakStart` sin tipo emparejado, pendiente de clasificación: abierto, de menos de un minuto o excluido entero por llegada anticipada. La condición no es `ProvisionalMinutes > 0`. Las causas de antes (marcaje en revisión, `OutOfSequence`) y `Open`/`Incomplete` se conservan. No cambia el `PunchStatus`, no crea señal y no vuelve sospechoso un marcaje válido. `DailyFactProjection` (Reporting) solo copia la bandera (`IsProvisional`, con un OR sobre las jornadas de la fecha), así que REP-010 ya no muestra minutos provisionales con cero jornadas provisionales por esta causa. |
| Pausa sin tipo abierta | `Reserve`, `Compute` | No inventa duración ni cierre (P-2): no entra a `Unclassified`. Sí deja pendiente la ventana que contiene su inicio, así que tampoco provoca un descuento. |
| `Counts` | `WorkedTimeCalculator.Counts` | Solo recibe pausas con tipo (`BreakKind`, no anulable). |
| Persistencia sin migración | `WorkdayRecords.SegmentsJson` | Junto a `deductedBreaks`: `unclassifiedBreaks` (`breakStartPunchId`, `start`, `end`, instantes completos), `unclassifiedBreakMinutes` (el piso del total, una vez) y `pendingBreaks` (tipo, ventana y minutos esperados, como `deductedBreaks`, más `ordinal` y `reservedBy`, la lista de ids de los `BreakStart` que la reservan). |
| Lectura | `WorkdayViews.UnclassifiedOf`, `WorkdayUnclassifiedView`, `WorkdayPendingBreakView` | Interna: `WorkdayView`, la API y `openapi/v1.json` no cambian en 16a (la prueba de deriva de OpenAPI de `Jornada.Api.Tests` sigue en verde), y los ids de marcajes no salen a ninguna vista pública. Una fila escrita antes, sin los arreglos, da `null`: desconocido, no cero. Una pendiente guardada sin `ordinal` ni `reservedBy` los lee como `null` (desconocidos): nunca inventa ids ni los recalcula con el horario vigente. |
| `CalculationVersion` (RN-222) | `WorkdayRecords.CalculationVersion` | De 3 a 4 (ver el `SUPUESTO:` abajo). |
| *Fixture* CP-01 | `tests/fixtures/legal/CP-01.yaml` | El `BreakStart` de 01:00 lleva `breakType: Meal` (ver el `SUPUESTO:` abajo). Los valores esperados no cambian. |
| Pruebas | `WorkedTimeCalculatorTests`, `WorkedTimePropertyTests`, `WorkdayCalculatorTests`, `WorkdayCalculatorPropertyTests`, `WorkdayRecordsTests`, `WorkdayViewsTests` | 680 en el proyecto (antes 656; 670 en el primer *push* de #565). |

**Pruebas que cambiaron, y por qué.** Las ocho primeras codificaban la regla anterior de la pausa sin tipo; las dos de `WorkdayRecordsTests`, la versión 3. Fuera de ellas, solo el *fixture* CP-01 dependía de la regla anterior (arriba).

| Prueba | Antes | Ahora |
|---|---|---|
| `RN_026_a_break_without_its_type_is_the_break_of_the_schedule_it_matches_…` → `…_over_a_break_of_the_schedule_is_neither_deducted_nor_credited_as_it_and_leaves_it_pending` | Ligada a la comida: no computable 45 / computable 45 | Ninguna de las dos: 45 sin clasificar, `W_d` 540 en los dos casos, comida pendiente |
| `RN_026_a_break_without_its_type_takes_a_break_of_the_schedule_of_any_type_and_its_overrun` → `…_leaves_pending_only_the_break_of_the_schedule_it_overlaps_and_never_overruns_it` | `BreakOverrun` de 10 contra la comida; no computable 85 | Sin `BreakOverrun`; comida pendiente; el descanso que no toca se descuenta como antes (15) |
| `RN_026_a_break_without_its_type_that_does_not_overlap_the_window_…` | No computable 65 y 5 | 60 y 0: los 5 min sin tipo ya no se descuentan |
| `RN_026_the_break_that_overlaps_the_window_takes_the_meal_even_if_another_break_came_first_…` | 85 / 455 en los dos casos | Con tipo, igual; sin tipo, 80 / 460 |
| `RN_026_a_break_with_its_type_takes_the_break_of_the_schedule_before_one_without_its_type_…` | No computable 120 | 70, con 50 sin clasificar y nada pendiente |
| `RN_026_a_break_without_its_type_and_without_its_end_takes_the_window_…` → `…_reserves_the_window_that_contains_its_start_and_invents_no_time` | Mismo `W_d` (330 y 300) | Mismo `W_d`; además, pendiente y sin tiempo inventado |
| `RN_026_a_break_to_nurse_of_the_schedule_always_counts_unpunched_or_taken_without_its_type` → `…_and_one_taken_without_its_type_is_not_credited_as_it_nor_deducted` | 30 computables | 0 computables, 30 sin clasificar, `W_d` 540 |
| `RN_026_a_break_without_its_type_and_without_a_break_of_the_schedule_does_not_count` | No computable 30 | Se quitó: la cubre `RN_026_without_a_schedule_a_break_without_its_type_is_neither_deducted_nor_credited_and_is_provisional` |
| `WorkdayRecordsTests`: `RN_168_…` y `RN_162_the_segments_keep_the_marks_…` | `CalculationVersion` 3 | 4 |
| `WorkdayCalculatorPropertyTests.…` (el oráculo de la bandera `Provisional`, 2,000 casos) | Marcaje en revisión u `OutOfSequence` | También una pausa sin tipo emparejada (respuesta 1 de la revisión) |

Con la revisión cambiaron además pruebas que este mismo PR había agregado: `RN_026_the_segments_keep_the_breaks_without_their_type_…` (`IsProvisional` pasa a verdadero y se revisan `ordinal` y `reservedBy`); la lectura de `WorkdayViewsTests` (una fila sin los arreglos da `null` y no una vista vacía; una pendiente sin vínculos da `null`, y la vista dice `Provisional`); las aserciones de `PendingBreaks` de `WorkedTimeCalculatorTests` (comparan `pending.Break`, porque ahora es un `PendingBreak`), y la propiedad de la reserva, que ahora exige el ordinal y exactamente las pausas que tocan cada ventana.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La regla es la decisión del dueño del 28-dic-2026, todavía sin fusionar.** El texto de 03 RN-026 «Pausa sin clasificar» está en #563. Hasta que se fusione, 03 vigente no dice nada de una pausa sin tipo, y el código cita la regla como `SUPUESTO` (`UnclassifiedBreak`, `Reserve`, `WorkdayRecords.CalculationVersion`). El `SUPUESTO` de §2 «Un `BreakStart` sin tipo es la pausa programada con la que se liga» queda sustituido.
- `SUPUESTO:` **Reservar no es ligar.** Una pausa sin tipo deja pendientes las pausas programadas que toca con la misma condición que usaba la liga anterior: traslape mayor que cero, o, si aún no tiene fin, una ventana que contiene su inicio. Reservar no aprueba un tipo ni prueba que se tomó la pausa programada. Una coincidencia exacta de 30 min no la convierte en `Meal`, y 10 min dentro de una comida de 30 no autorizan a descontar los otros 20 ni a imputar 30 en otro tramo.
- `SUPUESTO:` **Solo cuenta dentro de tramos cerrados (P-2)**, como cualquier pausa. Una pausa sin tipo de un tramo abierto no suma a `Unclassified`; si está abierta, tampoco se le inventa un fin.
- `SUPUESTO:` **La llegada anticipada se aplica a la pausa sin clasificar** como a cualquier tiempo que cuenta. `UnclassifiedBreaks` conserva la duración real; su parte provisional es la que queda en `W_d`. No hay doble exclusión: `EarlyExcl_d` se toma de lo que ya cuenta (§2).
- `SUPUESTO:` **Enciende la bandera `Provisional` y nada más** (respuesta 1 de la revisión, hasta que 03 formalice RN-031). Una pausa sin clasificar es una incidencia de cálculo pendiente: no es `RiskSignal` ni fraude y no cambia el `PunchStatus` del marcaje. Sí vuelve provisional la jornada, aunque no deje minutos en `W_d`: aunque solo 10 min de pausa real entren en `ProvisionalMinutes`, el resto de una ventana reservada no se afirma acreditado. La causa específica (nombre propuesto `UnclassifiedBreakPending`) necesita la columna y el contrato de 16b, así que en 16a no hay esquema nuevo: la causa se deduce de `unclassifiedBreaks` y `pendingBreaks` de `SegmentsJson` y de los marcajes, y 16b la guarda.
- `SUPUESTO:` **El ordinal es el lugar en el plan de la versión de horario**, no un id de pausa programada: Scheduling no tiene ids de pausa, y el ordinal con el `ScheduleVersionId` de la fila la identifica sin recalcular. `reservedBy` no afirma una asociación confirmada: solo dice qué marcajes la dejaron pendiente.
- `SUPUESTO:` **`CalculationVersion` sube a 4 y eso no recalcula la historia.** Se buscó antes de subirla. Ningún *job* ni consumidor compara `CalculationVersion` para encolar recálculos: `RecalculateWorkdaysJob` solo toma lo que hay en `att.RecalcQueue`; `MissingPunchDetectionJob` solo encola jornadas abiertas vencidas; `DailyFactReconciliationJob` compara el hecho diario con la jornada, no versiones; `DailyFactProjection` solo copia la versión. Cada fila de una versión anterior se corrige con el siguiente recálculo de su fecha (`SUPUESTO` 104 de BLK-F2-003), y el cálculo anterior queda versionado, como pide 10 BLK-F1-013 en #563. Igual que en las subidas anteriores, el primer recálculo de una fila de versión 3 por otro motivo escribe una revisión nueva con su evento aunque nada más cambie.
- `SUPUESTO:` **Sin columna ni API en 16a.** Lo nuevo va en `SegmentsJson` (sin migración) y la lectura es interna. Así 16b decide los nombres de 06 y 07 sin un contrato público adelantado.
- `SUPUESTO:` **Cada pausa sin clasificar lleva el id de su `BreakStart`**, para que la clasificación de RR. HH. (un hecho nuevo, fuera de 16a) apunte al marcaje sin tocarlo.
- `SUPUESTO:` **CP-01 marca su comida como `Meal`.** 03 §15 no escribe el tipo del `BreakStart` de 01:00, pero espera «comida computable» (30 min) y, con salida libre, `W_d` 415. Con la regla nueva solo una comida marcada con su tipo da esos valores; sin tipo no se acredita ni se descuenta (`W_d` 445 en las dos variantes). El *fixture* conserva los valores de 03 y hace explícito el tipo. Se propone el cambio a 03 abajo.

### Respuestas de la revisión (comentario 8137119295)

Recomendaciones técnicas, no ratificación del dueño ni dictamen; cada una con el lugar donde aterriza:

1. **Bandera.** `Provisional` existente como bandera paraguas, más una causa de cálculo específica (nombre propuesto `UnclassifiedBreakPending`); no una señal nueva ni `PunchStatus = UnderReview`. Se conservan las otras causas, `Open` e `Incomplete`. **Aplicada en 16a** (la bandera); la causa guardada, en 16b.
2. **Clasificación.** Un tipo de corrección nuevo, `ClassifyBreak` (nombre propuesto), en RN-160, por el flujo existente de D14/RN-161/RN-162/RN-164, sin flujo paralelo de RR. HH. y sin reutilizar `ChangeType` (que cambia `PunchType`, no `BreakType`). Lleva el `targetPunchId` del `BreakStart`, un tipo propuesto cerrado, motivo y evidencia, la versión esperada y la simulación del emparejamiento; el trabajador acepta, rechaza u objeta. Se aplica como hecho nuevo versionado, sin tocar el `Punch` ni su JCS. Recalcula la jornada, la semana, la extra y los resúmenes por RN-223 y RN-169, y RN-224 conserva el periodo cerrado; nunca historia en masa. **Futuro:** requiere un PR normativo antes de implementarse.
3. **Vínculo explícito muchos a muchos.** Cada pendiente con una identidad estable (versión de horario más ordinal) y los `BreakStart` que la reservan, en orden determinista, sin afirmar asociación confirmada. Una fila sin vínculos es desconocida, sin inventar ids ni recalcular con el horario vigente. **Aplicada en 16a.**
4. **16b.** `UnclassifiedBreakMinutes` (la duración real dentro de tramos cerrados; distinta de su aporte provisional a `W_d` si hay llegada anticipada), `unclassifiedBreaks`, `pendingBreaks` con sus vínculos y la causa de provisionalidad; si hace falta, `UnclassifiedProvisionalMinutes` como intersección efectiva. Columna anulable aditiva y campos compatibles y anulables en 07, `AttendanceDay` y `WorkdayForExport`: `null` es desconocido para resultados v3, y 0 solo cuando la versión 4 lo acredita. En un doble turno el total es desconocido si alguna jornada lo es. Las mismas fuentes en el detalle, el resumen semanal (RN-169), las exportaciones, ARCO y nómina, rotulado «pausa sin clasificar, cálculo provisional», distinto de la pausa imputada. En la exportación de nómina, RN-225 (`close_with_pending = export_as_pending`) y RN-169 (no bloquea la nómina): el concepto pendiente se exporta explícito, con evidencia y marca provisional; no se omite, no se sustituye por cero y no se certifica como pago o descuento definitivo. **Parte 16b.**
5. **MET-018.** Un total `HT_prov` como unión de los intervalos efectivos pendientes (no la suma `UnderReview + Unclassified`) y un desglose por causa (marcajes en revisión, pausa sin clasificar y su intersección). La duración real es otra medida, que no se suma a HT. Se distingue no disponible de 0, sin inferir de los totales v3 y sin contaminar las métricas de riesgo (`PunchUnderReviewCount`). **Futuro:** Reporting, con versionado de la métrica y del contrato.

### *Gate* de fusión y activación

16a cambia el cálculo que leen los consumidores actuales aunque OpenAPI no cambie. **No se fusiona ni se activa la versión 4 como resultado definitivo** hasta que se fusione #563, se formalicen RN-027 y RN-031 y se coordine 16b; alternativamente, la ruta nueva queda aislada sin emitir resultados. `CalculationVersion` 4 y la compatibilidad de lectura de las filas anteriores quedan documentadas arriba, y no hay recálculo masivo.

### Evidencia de mutación

Cada mutación se aplicó sola sobre una copia de respaldo del archivo, se compiló con `-warnaserror`, se corrieron las 680 pruebas del proyecto y se restauró el archivo desde el respaldo (nunca con `git checkout`). Con la revisión se volvieron a correr las 18 del primer *push* sobre el código final (M03, M06, M07 y M11 se reescribieron para la reserva por ordinal) y se agregaron 13 de la bandera y los vínculos (N01–N13). Las 31 murieron; la cifra es de casos que fallan:

| # | Mutación | Casos que fallan |
|---|---|---|
| M01 | La pausa sin tipo se acredita como computable | 24, entre ellas `RN_026_without_a_schedule_…`, `RN_026_a_break_without_its_type_that_covers_a_window_exactly_…` y `RN_026_a_break_to_nurse_of_the_schedule_…` |
| M02 | La pausa sin tipo se descuenta de `W_d` | 26, entre ellas las anteriores y la propiedad INV-01 |
| M03 | `Reserve` no reserva nada | 17, entre ellas `RN_026_ten_minutes_without_a_type_inside_a_meal_of_thirty_…` (2 casos), `…_longer_than_the_window_is_no_overrun` y la propiedad de la reserva |
| M04 | La reserva toma una pausa programada que ya ligó una con tipo | 3: `RN_026_a_break_without_its_type_never_reserves_a_break_of_the_schedule_a_break_with_its_type_took_…`, `RN_026_a_break_with_its_type_takes_the_break_of_the_schedule_before_one_without_its_type_…` y la propiedad de la reserva |
| M05 | La pausa sin tipo abierta no reserva la ventana que contiene su inicio | 2: `…_without_its_end_reserves_the_window_that_contains_its_start_…` (caso 14:45) y la propiedad de la reserva |
| M06 | Una pausa sin tipo reserva solo su primera candidata (un desempate) | 5, entre ellas `RN_026_one_break_without_its_type_that_reserves_two_windows_…` y `RN_026_every_break_of_the_schedule_…` |
| M07 | La pausa pendiente se descuenta o se alerta | 10, entre ellas `RN_026_ten_minutes_without_a_type_inside_a_meal_of_thirty_…` (2 casos) y la propiedad de la reserva |
| M08 | Provisional como suma de contadores y no como unión | 2: `RN_026_and_RN_027_a_break_without_its_type_inside_a_segment_under_review_is_provisional_once` y la propiedad INV-01 |
| M09 | Provisional sin la pausa sin tipo | 14, entre ellas `RN_026_without_a_schedule_…` y la propiedad INV-01 |
| M10 | Provisional con la duración real de la pausa y no con lo que queda en `W_d` | 3, entre ellas `RN_027_the_early_time_excluded_from_a_break_without_its_type_is_excluded_once_…` y la propiedad INV-01 |
| M11 | Las pendientes en el orden en que se reservaron y no en el de su ventana | 5, entre ellas `RN_026_every_break_of_the_schedule_…` y la propiedad de la reserva |
| M12 | La reserva solo mira las pausas de tramos cerrados | 2: `…_without_its_end_reserves_the_window_that_contains_its_start_…` (caso 14:45) y la propiedad de la reserva |
| M13 | La duración sin clasificar es solo la de la primera pausa | 2, entre ellas la propiedad INV-01 |
| M14 | La liga vuelve a tomar pausas por traslape, sin mirar el tipo | 2: `RN_026_a_break_not_punched_never_deducts_the_time_of_a_break_taken_twice` y la propiedad de la reserva |
| M15 | `SegmentsJson` sin las pausas pendientes | 3, entre ellas `RN_026_the_segments_keep_the_breaks_without_their_type_…` y la lectura de `WorkdayViewsTests` |
| M16 | `SegmentsJson` con los minutos sin clasificar en cero | 2: las mismas dos |
| M17 | La lectura no tolera una fila escrita antes (sin los arreglos) | 1: la lectura de `WorkdayViewsTests` |
| M18 | `CalculationVersion` sin subir | 2: `RN_168_…` y `RN_162_the_segments_keep_the_marks_…` |
| N01 | La bandera `Provisional` no mira la pausa sin tipo | 8: las cuatro pruebas de RN-031 con una pausa sin tipo (5 casos), el oráculo de `WorkdayCalculatorPropertyTests`, `RN_026_the_segments_keep_…` y la lectura de `WorkdayViewsTests` |
| N02 | La bandera solo con una pausa sin tipo cerrada | 3: `RN_031_an_open_break_without_its_type_…` (2 casos) y el oráculo de la propiedad |
| N03 | La bandera como `ProvisionalMinutes > 0` | 4: la pausa abierta (2 casos), la excluida por llegada anticipada y el oráculo de la propiedad |
| N04 | La bandera solo mira los tramos cerrados | 3: la pausa abierta (2 casos) y el oráculo de la propiedad |
| N05 | Cada pendiente guarda solo la primera pausa que la reserva | 1: `RN_026_two_breaks_without_their_type_that_reserve_the_same_window_…` |
| N06 | Las pausas que reservan, por id y no por instante | 1: la misma |
| N07 | El ordinal es el lugar entre las pendientes y no en el plan | 4: `RN_026_the_ordinal_of_a_pending_break_is_its_place_in_the_plan_…`, `RN_026_one_break_without_its_type_that_reserves_two_windows_…`, la lectura de `WorkdayViewsTests` y la propiedad de la reserva |
| N08 | Las pendientes en el orden de su ordinal y no de su ventana | 5, entre ellas `RN_026_every_break_of_the_schedule_…` y la propiedad de la reserva |
| N09 | `SegmentsJson` con el ordinal en cero | 2: `RN_026_the_ordinal_of_a_pending_break_…` y la lectura de `WorkdayViewsTests` |
| N10 | `SegmentsJson` sin las pausas que reservan | 2: `RN_026_the_segments_keep_…` y la lectura de `WorkdayViewsTests` |
| N11 | La lectura inventa el ordinal (0) de una pendiente sin vínculos | 1: la lectura de `WorkdayViewsTests` |
| N12 | La lectura inventa una lista vacía de pausas que reservan | 1: la misma |
| N13 | Una fila de versión 3 se lee como cero (vista vacía) y no como desconocida | 1: la misma |

### Trazabilidad

| Regla | Código | Pruebas |
|---|---|---|
| RN-026 «Pausa sin clasificar» (#563, `SUPUESTO`): ni se descuenta ni se acredita; sin horario | `WorkedTimeCalculator.Compute`, `UnclassifiedBreak` | `RN_026_without_a_schedule_a_break_without_its_type_is_neither_deducted_nor_credited_and_is_provisional`, `RN_026_a_break_without_its_type_that_covers_a_window_exactly_is_not_that_break_and_its_type_is_not_invented` (2 casos), `RN_026_a_break_to_nurse_of_the_schedule_always_counts_unpunched_and_one_taken_without_its_type_is_not_credited_as_it_nor_deducted` |
| RN-026: reserva de pausas programadas, sin descuento ni alerta, sin desempate | `Reserve`, `WorkedTime.PendingBreaks` | `RN_026_ten_minutes_without_a_type_inside_a_meal_of_thirty_leave_it_pending_and_deduct_nothing_of_its_window` (2 casos, con y sin `PunchRequired`), `RN_026_every_break_of_the_schedule_a_break_without_its_type_overlaps_is_pending_in_the_order_of_its_window_and_none_is_deducted`, `RN_026_a_break_without_its_type_longer_than_the_window_is_no_overrun`, `RN_026_a_break_without_its_type_leaves_pending_only_the_break_of_the_schedule_it_overlaps_and_never_overruns_it`, `RN_026_a_break_without_its_type_over_a_break_of_the_schedule_…` (2 casos) y la propiedad `RN_026_a_break_without_its_type_only_reserves_the_breaks_of_the_schedule_it_touches_…` (2,000 casos) |
| RN-026: una pausa con tipo se liga como antes y la que ya tomó no se reserva | `Match`, `Reserve` | `RN_026_a_break_with_its_type_that_matches_without_doubt_is_deducted_as_before` (`W_d` 450), `RN_026_a_break_without_its_type_never_reserves_a_break_of_the_schedule_a_break_with_its_type_took_nor_joins_its_overrun`, `RN_026_a_break_with_its_type_takes_the_break_of_the_schedule_before_one_without_its_type_…` |
| RN-026 (H-001): la pausa programada que ninguna pausa sin tipo toca sigue la regla vigente | `Compute` | `RN_026_a_break_of_the_schedule_no_break_without_its_type_touches_is_deducted_as_before`, `RN_026_a_break_without_its_type_that_does_not_overlap_the_window_…` (2 casos) |
| P-2: la pausa sin tipo abierta no inventa duración ni descuento | `Reserve`, `Compute` | `RN_026_a_break_without_its_type_and_without_its_end_reserves_the_window_that_contains_its_start_and_invents_no_time` (2 casos) |
| RN-031 (`SUPUESTO`, respuesta 1): la bandera `Provisional` por una pausa sin tipo pendiente, también abierta, de menos de un minuto o excluida por llegada anticipada; sin cambiar el estado del marcaje ni las otras causas | `WorkdayCalculator.Result`, `WorkdayFlags.Provisional` | `RN_031_a_break_without_its_type_makes_the_workday_provisional_without_changing_the_status_of_its_punch`, `RN_031_an_open_break_without_its_type_makes_the_workday_provisional_and_keeps_open_or_incomplete` (2 casos), `RN_031_a_break_without_its_type_excluded_whole_as_early_arrival_still_makes_the_workday_provisional`, `RN_031_a_break_without_its_type_shorter_than_a_minute_makes_the_workday_provisional`, `RN_031_a_workday_whose_breaks_have_their_type_keeps_its_flag_as_before` (2 casos), el oráculo de `WorkdayCalculatorPropertyTests` (2,000 casos) y `ReportingDailyFactTests` (la proyección copia la bandera) |
| RN-026 (respuesta 3): vínculo explícito muchos a muchos con ordinal estable | `Reserve`, `PendingBreak`, `WorkdayRecords.SegmentsJson`, `WorkdayViews.UnclassifiedOf` | `RN_026_one_break_without_its_type_that_reserves_two_windows_is_listed_by_both_with_their_ordinals_in_the_plan`, `RN_026_two_breaks_without_their_type_that_reserve_the_same_window_are_both_kept_by_their_instant_and_not_by_their_id`, `RN_026_the_ordinal_of_a_pending_break_is_its_place_in_the_plan_and_stays_when_the_date_is_recalculated`, la lectura de `WorkdayViewsTests` (fila sin vínculos: desconocidos) y la propiedad de la reserva |
| RN-027 `ProvisionalMinutes`: unión, no suma | `Compute` | `RN_026_and_RN_027_a_break_without_its_type_inside_a_segment_under_review_is_provisional_once` y la propiedad INV-01 (2,000 casos, contra la unión calculada aparte) |
| RN-027 `EarlyExcl_d` y la identidad | `Compute` | `RN_027_the_early_time_excluded_from_a_break_without_its_type_is_excluded_once_and_the_identity_holds` y la propiedad INV-01 |
| INV-02 (no depende del orden de llegada) | `Compute` | `INV_02_the_hours_worked_do_not_depend_on_the_order_of_arrival` (ahora también provisional, pausas sin clasificar y pendientes) |
| 06 ENT-WorkdayRecord `SegmentsJson` (sin migración) y RN-222 `CalculationVersion` | `WorkdayRecords` | `RN_026_the_segments_keep_the_breaks_without_their_type_their_minutes_and_the_breaks_of_the_schedule_pending_them`, `RN_168_…`, `RN_162_the_segments_keep_the_marks_…` |
| Lectura tolerante, sin cambio de API | `WorkdayViews.UnclassifiedOf` | `RN_026_the_breaks_without_their_type_and_the_breaks_pending_them_are_read_back_apart_from_the_view_and_a_row_written_before_has_none`, `OpenApiDocumentTests` (`Jornada.Api.Tests`) |
| TST-001 (CP-01, con la comida marcada como `Meal`) | `tests/fixtures/legal/CP-01.yaml` | `The_workday_of_a_legal_case_has_what_03_expects_except_what_is_pending` (CP-01, 2 casos) |

### Verificación

En local, con .NET SDK 10.0.404, el 28-dic-2026:

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | 0 advertencias, 0 errores |
| `dotnet test tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 680 de 680 (entre ellas `LegalCaseTests`, 12 de 12) |
| `dotnet test tests/Jornada.Modules.Reporting.Tests -c Release --no-build` | 606 de 606 |
| `dotnet test tests/Jornada.ArchitectureTests -c Release --no-build` | 241 de 241 |
| `dotnet test tests/Jornada.Api.Tests -c Release --no-build` | 320 de 320; `OpenApiDocumentTests` 11 de 11 y `openapi/v1.json` sin cambio |
| `dotnet test tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.<Clase>"` (Testcontainers, SQL Server 2022), una clase por corrida | Con la revisión: `WorkdayEndToEndTests` 22, `RecalculateWorkdayTests` 9, `WorkdayReadEndpointsTests` 10 y `ReportingDailyFactTests` 9 (la que cubre `DailyFactProjection`), todas en verde. En el primer *push*, además `RecalcQueueTests` 9, `MissingPunchDetectionTests` 7 y `AttendanceSchemaTests` 5 |
| `dotnet format Jornada.slnx --verify-no-changes --include <los .cs cambiados>` | Sin cambios |
| `python3 tools/check_banned_packages.py`, `check_rf_tests.py`, `check_sec_tests.py` | OK los tres |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-016] Pausa sin clasificar: sin descuento ni acreditación (16a)"` | OK |

### Rollback

Revertir el PR (`git revert` del *squash*). No hay migración. Las filas escritas con la versión 4 conservan en `SegmentsJson` los arreglos `unclassifiedBreaks`, `unclassifiedBreakMinutes` y `pendingBreaks`. El código anterior no los lee (lee cada propiedad por nombre, y `ordinal` y `reservedBy` tampoco) y escribe otra vez la versión 3 en el siguiente recálculo de su fecha; hasta entonces, una fila de versión 4 con una pausa sin tipo conserva `IsProvisional`. No se pierde ni se reescribe ningún marcaje.

### Cambios a docs propuestos

- **03 RN-026 y RN-027 (al fusionar #563 o después):** escribir en RN-027 que `ProvisionalMinutes` incluye la parte de `W_d` de las pausas sin clasificar, como unión con los tramos en revisión, y que `NonComp_d` no las incluye. En RN-026, describir la reserva de pausas programadas pendientes de clasificación (sin descuento, sin `BreakOverrun` ni `BreakNotRecorded`, todas las candidatas, nunca una ya ligada a una pausa con tipo).
- **03 §15 CP-01:** escribir el marcaje de las 01:00 como `BreakStart` con tipo `Meal`, porque el caso espera «comida computable».
- **06 ENT-WorkdayRecord:** `SegmentsJson` con `unclassifiedBreaks`, `unclassifiedBreakMinutes` y `pendingBreaks`; `CalculationVersion` 4; la columna `UnclassifiedBreakMinutes` (16b).
- **03 RN-031:** la bandera `Provisional` también por una pausa sin clasificar pendiente (abierta, de menos de un minuto o excluida por llegada anticipada), con su causa `UnclassifiedBreakPending` (respuesta 1).
- **06 ENT-WorkdayRecord `SegmentsJson`:** cada entrada de `pendingBreaks` con `ordinal` (su lugar en el plan de la versión de horario) y `reservedBy` (los `BreakStart` que la reservan); sin ellos, desconocidos (respuesta 3).
- **03 RN-160:** el tipo de corrección `ClassifyBreak` (respuesta 2), antes de implementarlo.

## 7. Pausa sin clasificar: columna, contratos, API, exportación y web (alineación con RN-026, parte 16b)

> Rama `blk/f1-016-pausa-sin-clasificar-api`, apilada sobre la 16a (PR [#565](https://github.com/Eduard0corona/ChecadorDigital/pull/565), `f38e60bf`). Lleva al esquema, a los contratos, a la API, a la exportación y a la web lo que la 16a calcula (§6). Sigue la respuesta 4 del [comentario 8137119295](https://github.com/Eduard0corona/ChecadorDigital/pull/565#issuecomment-8137119295) y, para la causa guardada, la respuesta 1: recomendaciones técnicas del asistente autorizado por Eduardo, no aprobación del contrato. La revisión del PR [#568](https://github.com/Eduard0corona/ChecadorDigital/pull/568) ([comentario 8143322724](https://github.com/Eduard0corona/ChecadorDigital/pull/568#issuecomment-8143322724)) respondió las tres preguntas de esta parte y pidió dos precisiones, ya aplicadas (abajo, «Respuestas de la revisión de #568»).
>
> ***Gate*:** los PR apilados #565 (16a) y #568 (16b) no se fusionan por separado, y el cálculo no se activa como definitivo, antes de que se fusione #563, se formalicen RN-026, RN-027 y RN-031 y la entrega de 16a y 16b sea coherente (contrato, documentación y datos).

| Qué | Dónde | Cómo |
|---|---|---|
| Causa guardada de `Provisional` | `WorkdayFlags.UnclassifiedBreakPending` (motor), `WorkdayStates.UnclassifiedBreakPending` (contrato y evento `WorkdayRecalculatedV1`), columna `IsUnclassifiedBreakPending` | Un bit nuevo, 256, en los dos enums, con el mismo nombre y valor, como los demás. El motor lo pone junto con `Provisional` cuando la jornada tiene una pausa sin tipo emparejada (§6), y nunca en lugar de las otras causas. Las banderas se guardan como columnas `bit` (una por bandera), así que la causa es una columna más, `bit NOT NULL DEFAULT 0`. El evento lleva las banderas como número (la serialización de los eventos no usa nombres), así que un consumidor N-1 lo lee sin error y no mira el bit. |
| `UnclassifiedBreakMinutes` | `WorkdayRecord`, `AttendanceDbContext`, migración `20261228035833_UnclassifiedBreaks` | `int NULL`: la duración real, cerrada, dentro de tramos cerrados (`WorkedTime.UnclassifiedBreakMinutes`, con el piso una vez). No es la parte provisional de `W_d`: con llegada anticipada pueden diferir. `null` es desconocido; 0 solo cuando la versión 5 lo dice. |
| `CalculationVersion` 5 y lectura por versión | `WorkdayRecords.CalculationVersion` (5), `UnclassifiedBreaksSince` (5), `UnclassifiedBreakMinutesOf`, `StatusOf` | La 16b cambia lo que el cálculo guarda (la causa en las banderas y la columna), así que la versión sube a 5. Una fila de versión menor que 5 da minutos desconocidos (`null`) y nunca lleva `UnclassifiedBreakPending`, **lo que sea que guarden las columnas**. Así se cubren las filas anteriores y también la que reescribe el código N-1 durante el despliegue o tras un *rollback*: ese código (la 16a con versión 4, o el de antes con versión 3) no conoce las columnas, las deja como estaban y escribe su propia versión. Como en las subidas anteriores, nada compara la versión para encolar recálculos: no hay recálculo masivo. |
| Contratos | `CalculatedWorkday` (dentro de `AttendanceDay`), `WorkdayForExport`, `AttendanceQueries` | `int? UnclassifiedBreakMinutes` después de `DisputedMinutes`, leído con `UnclassifiedBreakMinutesOf`. `AttendanceDay.UnclassifiedBreakMinutes` es la suma de la fecha solo si todas sus jornadas la conocen (un doble turno con una jornada anterior a la versión 5 da `null`, no la suma de la otra), y `UnclassifiedBreakCoverage` dice cuántas la conocen. Una fecha sin jornadas da 0. |
| API (lista y detalle) | `WorkdayView`, `WorkdayTotalsView`, `WorkdayEndpoints` (descripción), `openapi/v1.json`, cliente generado | `totals.unclassifiedBreakMinutes` (`int?`); `unclassifiedBreaks` (inicio y fin, en UTC al milisegundo) y `pendingBreaks` (tipo, ventana y minutos esperados), ambos `null` en una jornada calculada antes de conocerlos (sin los arreglos de §6 en `SegmentsJson`) y `[]` en una que los conoce y no tiene; `flags` agrega `UnclassifiedBreakPending` al final. La descripción los rotula «pausa sin clasificar, cálculo provisional», aparte de las pausas descontadas (imputadas), las computables y las no computables. Sin ids de marcajes ni datos de otra persona: el alcance es el de la lista y el detalle (D63). |
| Exportación | `ExportVocabulary` (`workday.unclassifiedBreakMinutes`, `workday.unclassifiedBreakPending`), `WorkdayExportRow` | El vocabulario crece (antes de `workday.entryHashes`, que sigue al final). Una jornada anterior a la versión 5 los deja vacíos (desconocido), nunca en 0. `workday.unclassifiedBreakMinutes` es la duración real cerrada; el aporte provisional a `W_d` no tiene campo y queda pendiente (MET-018), nunca sustituido por la duración. La columna `workday.flags` («Señales» de `JORNADA-PROPIA` v1) ya escribe todas las banderas, así que lleva `Provisional` y `UnclassifiedBreakPending`: el concepto pendiente aparece con su marca provisional sin cambiar la plantilla publicada. Los minutos no entran a v1 (ver la `PREGUNTA ABIERTA` 1). |
| ARCO | `AttendanceAccess.Record` | Cada columna dos veces, con nombre aparte: `unclassifiedBreakMinutesAsStored` e `isUnclassifiedBreakPendingAsStored` (el valor guardado, que en una fila de versión menor que 5 puede ser el residuo de un cálculo más nuevo) y `unclassifiedBreakMinutesInForce` e `isUnclassifiedBreakPendingInForce` (el valor vigente según `calculationVersion`: `null`, desconocido, antes de la versión 5). El valor guardado nunca se presenta como una pausa sin clasificar vigente. |
| Web | `WorkdayDay.tsx` (`UnclassifiedBreaks`, el *chip* de la bandera, el total), `workdays.ts` (`flagText`), `@jornada/i18n` | En el resumen del día: el total «Duración real de pausas sin clasificar» si tiene minutos (la duración real, nunca su aporte provisional, que va en «De lo trabajado, en revisión»), y una sección titulada «Pausas sin clasificar · cálculo provisional», una explicación y una lista (`aria-labelledby`) de cada pausa sin clasificar con su hora y de cada pausa del horario pendiente. El *chip* «Pausa sin clasificar» lleva ícono y palabras, nunca solo color. Una jornada calculada antes (`null`) no muestra nada, nunca «0 min». |

**Migración (*expand*):** `20261228035833_UnclassifiedBreaks`, generada con `dotnet ef migrations add UnclassifiedBreaks --project src/Modules/Attendance/Jornada.Modules.Attendance --startup-project tests/Jornada.IntegrationTests --context AttendanceDbContext --output-dir Persistence/Migrations --configuration Release` y hecha `internal`. Agrega `IsUnclassifiedBreakPending bit NOT NULL DEFAULT 0`, `UnclassifiedBreakMinutes int NULL` y `CK_WorkdayRecord_UnclassifiedBreakMinutes` (`IS NULL OR >= 0`). No toca `CK_WorkdayRecord_Minutes` ni las demás restricciones. No hay *backfill* ni recálculo: cada fila conserva `null` y `0` hasta su siguiente recálculo normal. `check_expand_contract.py` la acepta; `MigrationsModelTests` confirma que el modelo y las migraciones coinciden. `att.WorkdayRecord` sigue clasificada como `Projection` (`db/security/table-classes.json`), sin cambio.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La causa es un bit más, `UnclassifiedBreakPending`, y una columna `bit`.** Es lo más pequeño y aditivo con la forma actual: cada bandera ya es una columna y un bit del mismo valor en el motor y en el contrato (la prueba `RN_031_the_flags_of_a_row_are_those_of_the_event` lo exige). El nombre es el propuesto por la revisión; 03 RN-031 todavía no lo tiene.
- `SUPUESTO:` **Ningún `CHECK` liga las columnas nuevas con las demás** (por ejemplo, la causa con `IsProvisional`, o los minutos con `GrossMinutes`). El código N-1 reescribe esas otras columnas sin conocer las nuevas, igual que con `OpenUntilUtc` (BLK-F1-017): un `CHECK` así haría fallar su recálculo. La coherencia la da la lectura por versión.
- `SUPUESTO:` **La versión decide, no la columna.** Una fila de versión menor que 5 se lee como desconocida aunque sus columnas tengan valor (escrita por la 16b y reescrita por el código N-1). Por lo mismo, nunca lleva la causa. Una fila de versión 4 (la 16a sola) tiene sus pausas sin clasificar en `SegmentsJson`, que sí se muestran, pero sus minutos de la columna quedan desconocidos hasta su siguiente recálculo, porque la columna puede venir de otra versión.
- `SUPUESTO:` **No se guarda `UnclassifiedProvisionalMinutes`.** Ningún consumidor de 16b lo necesita: la API ya da `provisionalMinutes` y la duración real. Lo pediría el desglose de MET-018 (respuesta 5), que es una parte posterior.
- `SUPUESTO:` **Las pausas sin clasificar y las pendientes van en `WorkdayView`**, así que salen en la lista y en el detalle, como `deductedBreaks`: el detalle responde sus jornadas «como las listas». Van sin ids: la pausa sin clasificar coincide en hora con su pausa de `segments`, que ya trae su marcaje, y `reservedBy` se queda interno.
- `SUPUESTO:` **`UnclassifiedBreakPending` va al final del orden de `flags`**, para no mover la posición de las banderas que ya leen los clientes. La web la muestra como *chip*; una web que no la conoce la omite, como a cualquier bandera nueva.
- `SUPUESTO:` **La exportación no cambia ninguna plantilla publicada.** `JORNADA-PROPIA` v1 es inmutable (la semilla falla si cambia); el concepto pendiente sale en su columna de banderas, y los minutos quedan en el vocabulario para la versión que los nombre. Nada lo escribe como 0 ni como pago o descuento definitivo.
- `SUPUESTO:` **La forma 1 del resumen semanal no recibe la causa** (revisión de #568, opción conservadora). El contenido del resumen toma las banderas de cada jornada con `WorkdayViews.Flags`, así que la 16b llevaba `UnclassifiedBreakPending` a la forma 1 (`TimesheetCanonical.FormVersion` 1). Eso agregaba un valor nuevo a un miembro de una forma firmada y emitida. `TimesheetSources` lo quita: la forma 1 conserva sus valores, y una jornada con una pausa sin clasificar sigue diciendo `Provisional`, un valor que la forma 1 ya tenía. La causa, los minutos reales, los intervalos y las ventanas van en la forma 2 (respuesta 2, abajo).
- `SUPUESTO:` **ARCO entrega lo guardado y lo vigente por separado** (precisión (a) de la revisión de #568). El acceso ARCO entrega cada columna como está guardada, pero durante un *downgrade* una fila de versión 4 puede conservar el residuo físico de la versión 5 (*expand/contract*). Por eso cada columna sale con el sufijo `AsStored` (el valor guardado, histórico o residual) y con el sufijo `InForce` (el valor vigente según `calculationVersion`: desconocido, `null`, antes de la 5).
- `SUPUESTO:` **La duración real nunca sustituye al aporte provisional** (precisión (b)). `UnclassifiedProvisionalMinutes` queda para MET-018, así que la API, la exportación, el resumen y ARCO describen `UnclassifiedBreakMinutes` como la duración real cerrada de las pausas sin clasificar. Donde se esperaría su aporte provisional a `W_d`, ese aporte ya está dentro de `ProvisionalMinutes` (la unión) y su desglose queda explícitamente pendiente: no hay campo, y la descripción lo dice.
- `SUPUESTO:` **«Señales» de `JORNADA-PROPIA` v1 es la lista extensible de banderas de la jornada** (respuesta 6 de la revisión del PR de documentación #571, comentario 8145515470). No es el catálogo D35 de `RiskSignal`. Una exportación **nueva** de v1 sobre una jornada conocida de versión 5 dice `Provisional` y `UnclassifiedBreakPending` en esa columna, que ya existía, también con 0 minutos (una pausa abierta). Una fila de versión 3 o 4 nunca dice la causa, aunque sus columnas guarden el residuo de una versión 5. La plantilla v1, su forma, su manifiesto y su firma no cambian, y lo ya emitido no se toca.
- **Consumidores de las banderas de v1 (revisados):** ninguno trata el conjunto de valores como cerrado.
  - Los verificadores (C# `Jornada.Verifier` y la referencia en Python) revisan los archivos de `datos/` por su hash y su número de filas, nunca los valores de una columna.
  - La página web de verificación (UX-132) solo lee el ZIP.
  - La web de jornadas (`flagText`, `WorkdayFlags`, `dayMarkOf`) omite una bandera que no conoce.
  - Reporting (`DailyFactProjection`) mira bits concretos con `HasFlag`.
  - `TimesheetContent` acepta cualquier bandera no vacía y sin repetir, y la forma 1 del resumen ya quita la nueva.
  - La app móvil no lee banderas.
  - Ningún analizador del repositorio lee «Señales».
  - Ninguno necesita una versión de contrato.
- `SUPUESTO:` **Los paquetes dorados de `verify-v1` son paquetes de prueba del escritor, no un formato publicado.** Su plantilla es `STPS-JORNADAS` v1, una plantilla de prueba (`ExportSources.EveryField`, con todo el vocabulario y cada encabezado igual a su llave), no `JORNADA-PROPIA` ni una de la STPS. El formato del paquete (`jornada-manifest/v1`) lleva su propia plantilla en `plantilla/` y el manifiesto la nombra con su código y versión, así que las columnas de `datos/jornadas.csv` las fija la plantilla incluida, no el formato. Por eso los paquetes nuevos sustituyen a los de `packages/` y los anteriores se congelan en `packages-before-16b/` con su `packages-before-16b.json`, sin regenerarse. El verificador en C# (`PackageCaseGoldenVectorTests`, una teoría por conjunto) y el de referencia en Python (`check-vectors`, que lee cada `packages*.json`) verifican los dos.
- `SUPUESTO:` **El total de una fecha es desconocido si una jornada lo es.** `AttendanceDay.UnclassifiedBreakMinutes` y `UnclassifiedBreakCoverage` se dejan en el contrato. Hoy nadie los proyecta, porque el hecho diario de Reporting y MET-018 son una parte posterior.

### Preguntas abiertas

- `PREGUNTA ABIERTA:` (1) ¿Se publica `JORNADA-PROPIA` v2 con «Minutos de pausa sin clasificar (cálculo provisional)» (`workday.unclassifiedBreakMinutes`) y su marca (`workday.unclassifiedBreakPending`)? Publicar una versión es decisión del dueño (RN-242); hasta entonces v1 lleva el concepto en «Señales» y no los minutos. Lo mismo vale para una plantilla de la STPS.
- `PREGUNTA ABIERTA:` (2) El resumen semanal (RN-169) no lleva la pausa sin clasificar en su forma 1, salvo `Provisional`. La respuesta 2 de la revisión de #568 la lleva a una forma 2 (abajo).
- `PREGUNTA ABIERTA:` (3) La exportación de nómina con `close_with_pending = export_as_pending` (RN-225) todavía no existe en el código: hoy la única exportación que lee `WorkdayForExport` es la de la autoridad y del paquete probatorio. Cuando exista, ¿cómo representa el concepto pendiente?

### Respuestas de la revisión de #568 (comentario 8143322724)

Recomendaciones técnicas, no ratificación del dueño. Se registran aquí y no se implementan en 16b:

1. **Plantillas de autoridad (RN-242, RF-AUT-006).** `JORNADA-PROPIA` v1 queda exacta, y no se tocan las exportaciones ya generadas ni su manifiesto o huella. Una v2 va en un PR aparte y se publica por el proceso vigente de catálogo y aprobación. Lleva la duración real anulable, un estado explícito de clasificación («pendiente», «sin pendiente», «desconocido») y el rótulo «pausa sin clasificar, cálculo provisional», nunca 0 ni `false` en un cálculo viejo. No se publica ni se vuelve la plantilla por defecto sin la ratificación correspondiente. No hay plantilla de la STPS mientras no exista un instrumento o formato verificado. Sus pruebas: exportaciones v1 y v2 explícitas, el `templateId` y la versión fijados al inicio, los casos 0, `null` y pendiente, el manifiesto, la firma y los verificadores viejos y nuevos, y reintentos sin reescribir lo emitido.
2. **Resumen semanal (RN-169, RN-188, D37).** Una forma 2 en `TimesheetCanonical` (`FormVersion` 2, aparte del número de versión de la semana y de `CalculationVersion`). Por jornada y ordinal lleva `unclassifiedBreakMinutes` real, el estado o la causa anulable según la cobertura, y los intervalos cerrados y las ventanas candidatas, sin ids innecesarios. Las ventanas son propuestas pendientes, nunca un tipo acreditado ni minutos imputados. Si se desglosa el aporte, `UnclassifiedProvisionalMinutes` va aparte de `ProvisionalMinutes`, nunca sumado.
   - La forma 1 queda congelada: no se reserializa ni se le piden campos nuevos.
   - Se emite una versión nueva solo por un cambio real de contenido o de forma en las semanas que se generan o recalculan normalmente, sin reemisión masiva; el mismo contenido de forma 2 es idempotente.
   - El consentimiento o la objeción de una versión de forma 1 no migra a la forma 2: conserva su respuesta y sus vínculos, con plazo completo desde la entrega y sin aceptación tácita.
   - 03, 06 y 07 se alinean antes de emitir la forma 2 como definitiva.
3. **Nómina futura (RN-225 `export_as_pending`, RN-169).** Un concepto de dominio versionado, nombre propuesto `UNCLASSIFIED_BREAK_PENDING` (no un código del SAT ni un tipo de pausa). Lleva trabajador, razón social, fecha efectiva, ordinal y una identidad idempotente con su revisión y su cálculo de origen. Su estado es `PendingClassification`/`Provisional`, con los minutos observados como dato informativo, el aporte provisional aparte (`null` si no se conoce), la cobertura y `amount = null`, sin instrucción de descuento, pago, falta ni penalización. Si el receptor solo acepta líneas liquidables, se envía aparte un conjunto explícito de pendientes, nunca se omite ni se convierte `null` en 0. El cierre congela su *snapshot*; después de `ClassifyBreak` sale un ajuste trazable e idempotente en el periodo siguiente (RN-224, RN-225), sin modificar la exportación cerrada. H-001 sigue siendo el *gate* jurídico para la operación real.

### Partes posteriores (fuera de 16b)

- MET-018 y Reporting: `HT_prov` como unión y el desglose por causa (respuesta 5), con `UnclassifiedProvisionalMinutes` si hace falta y la proyección de `AttendanceDay.UnclassifiedBreakMinutes` al hecho diario.
- La corrección `ClassifyBreak` en RN-160 por el flujo de D14 (respuesta 2 de #565), antes con su PR normativo.
- `JORNADA-PROPIA` v2, la forma 2 del resumen semanal y el concepto de nómina `UNCLASSIFIED_BREAK_PENDING` (respuestas 1 a 3 de #568).
- El PR de documentación: 03 RN-026, RN-027 y RN-031 (la causa), 06 ENT-WorkdayRecord (las dos columnas, `SegmentsJson` y `CalculationVersion` 4), 07 (los campos de `WorkdayView`) y 04 §2.2 si el hecho diario los toma.
- La web con E2E de Playwright y axe sobre una jornada con pausa sin clasificar, que necesita la siembra de una jornada así.

### Pruebas

**Nuevas con la revisión de #571 (respuesta 6):** `OwnFormatSeedTests.Version_1_stays_exact_and_its_flags_column_is_the_extensible_list_of_the_flags_of_a_workday` (Platform, 482 → 483: el SHA-256 del texto de la definición, sus 27 columnas de jornadas con «Señales» y sin los dos campos nuevos) y `RecalculateWorkdayTests.RF_AUT_002_a_new_export_of_JORNADA_PROPIA_v1_says_UnclassifiedBreakPending_in_its_flags_only_for_a_workday_of_version_5`. Esta última lee filas reales de las versiones 3, 4 y 5 por `AttendanceQueries`, la v3 y la v4 con el residuo de una v5, y escribe el CSV con la plantilla v1 tal como está sembrada: la misma cabecera de 27 columnas, y «Señales» `Provisional`, `Provisional`, `Provisional|UnclassifiedBreakPending` (30 minutos) y `Provisional|UnclassifiedBreakPending` (0 minutos).

**Nuevas con la revisión de #568:** `AttendanceAccessTests.PRV_018_a_row_written_by_version_5_and_then_by_version_4_delivers_what_is_stored_apart_from_what_is_in_force` y `TimesheetSourcesTests.RN_169_form_1_keeps_its_flags_so_a_break_without_its_type_says_Provisional_and_not_its_new_cause` (Attendance, 680 → 682); las dos teorías de `PackageCaseGoldenVectorTests` corren sobre los dos conjuntos de paquetes dorados (Verifier, 122 → 124); `ArcoAccessExportTests` pasa a 60 campos; el total de la web se rotula «Duración real de pausas sin clasificar».

**Nuevas:** `AuthorityExportRowsTests.RN_026_a_break_without_its_type_is_exported_as_a_pending_concept_…` y `DailyFactProjectionTests.RN_026_the_minutes_without_a_type_of_a_date_…` (Reporting, 606 → 608); `ExportVocabularyTests.A_break_without_its_type_has_its_minutes_…` (Platform, 481 → 482); dos de `Workdays.test.tsx` (web). En Attendance (680, sin cambio de cuenta) las pruebas de la 16a crecieron con las aserciones de las columnas, la causa, la puerta de la versión y la vista de la API; en integración, `AttendanceSchemaTests`, `RecalculateWorkdayTests` y `ArcoAccessExportTests` (58 campos). Los paquetes dorados de `vectors/verify-v1/packages` y su `packages.json` se regeneraron con `JORNADA_WRITE_VECTORS=1` (como en BLK-F1-030 30f): su plantilla de prueba nombra todo el vocabulario, así que `datos/jornadas.csv` gana las dos columnas (y cambia el `manifest` que las firma); el verificador en C# y el de referencia en Python los aceptan.

**Pruebas que cambiaron:**

| Prueba | Por qué |
|---|---|
| `WorkdayCalculatorTests.RN_031_*` de la 16a (4 pruebas, 5 casos) | Ahora esperan `Provisional | UnclassifiedBreakPending` |
| El oráculo de banderas de `WorkdayCalculatorPropertyTests` | También exige `UnclassifiedBreakPending` exactamente cuando hay una pausa sin tipo |
| `WorkdayViewsTests`: los totales de `RN_031_a_closed_workday_…`, la lectura de la 16a y el orden de `RN_031_the_flags_are_named_…` | Los campos nuevos de la vista, la bandera al final del orden y los tipos internos renombrados (`StoredUnclassifiedBreaks`, `StoredUnclassifiedBreak`, `StoredPendingBreak`) |
| `AttendanceAccessTests.PRV_018_a_calculated_workday_…` | Las dos columnas en el acceso ARCO |
| `ReportingDailyFactTests`, `DailyFactProjectionTests`, `ExportSources` (Reporting) | El parámetro nuevo de `CalculatedWorkday` y `WorkdayForExport` |
| `WorkdayRecordsTests.RN_168_…` y `RN_162_the_segments_keep_the_marks_…` | `CalculationVersion` 4 → 5 |
| `RecalculateWorkdayTests.RF_AUT_002_…` y `AttendanceSchemaTests.RN_031_…` (integración) | El mapeo a `WorkdayForExport` (0 en versión 5; `null` y sin causa en una fila de versión 1 aunque sus columnas tengan valor) y el `CHECK` nuevo |
| `Workdays.test.tsx` y el *fixture* `test/workdays.ts` (web) | Los campos nuevos de la vista |

### Evidencia de mutación

Cada mutación se aplicó sola sobre una copia de respaldo del archivo, se compiló con `-warnaserror` y se corrió la suite que la cubre (Attendance, Reporting, Platform, la clase de integración `RecalculateWorkdayTests` o las pruebas de `src/pages/workdays` de la web); después se restauró el archivo desde el respaldo, nunca con `git checkout`. Las 20 murieron; la cifra es de casos que fallan:

| # | Mutación | Suite | Casos que fallan |
|---|---|---|---|
| B01 | El motor nunca pone `UnclassifiedBreakPending` | Attendance | 8: las cuatro `RN_031_*` de la pausa sin tipo (5 casos), el oráculo de la propiedad, `RN_026_the_segments_keep_…` y la lectura de `WorkdayViewsTests` |
| B02 | La causa se pone con cualquier `Provisional` (un marcaje en revisión, `OutOfSequence`) | Attendance | 5, entre ellas `RN_030_a_punch_under_review_…`, `RN_022_and_D18_…`, `RN_031_a_workday_whose_breaks_have_their_type_…` y `TimesheetSourcesTests.RN_169_the_content_shows_…` |
| B03 | La fila no guarda los minutos sin clasificar | Attendance | 4, entre ellas `RN_031_a_row_keeps_the_values_…` y `RN_031_a_closed_workday_shows_…` |
| B04 | La fila no guarda la causa | Attendance | 2: `RN_026_the_segments_keep_…` y la lectura de `WorkdayViewsTests` |
| B05 | `StatusOf` sin la puerta de la versión | Attendance | 2: `RN_031_the_flags_of_a_row_are_those_of_the_event` y la lectura de `WorkdayViewsTests` |
| B06 | `UnclassifiedBreakMinutesOf` sin la puerta de la versión | Attendance | 2: las mismas |
| B07 | La puerta en la versión 4 (la de la 16a) | Attendance | 2: las mismas |
| B08 | La exportación lee la columna sin la puerta | Integración | 1: `RecalculateWorkdayTests.RF_AUT_002_…` (la fila de versión 1 con la columna en 9) |
| B09 | El total de la fecha suma solo los conocidos | Reporting | 1: `DailyFactProjectionTests.RN_026_the_minutes_without_a_type_of_a_date_…` |
| B10 | La cobertura cuenta todas las jornadas | Reporting | 1: la misma |
| B11 | La vista lee la columna sin la puerta | Attendance | 1: la lectura de `WorkdayViewsTests` |
| B12 | La vista da una lista vacía, y no `null`, para lo desconocido | Attendance | 1: la misma |
| B13 | La vista omite la bandera nueva | Attendance | 2: la lectura de `WorkdayViewsTests` y `RN_031_the_flags_are_named_in_their_order_…` |
| B14 | La exportación escribe 0 por lo desconocido | Reporting | 1: `AuthorityExportRowsTests.RN_026_a_break_without_its_type_is_exported_as_a_pending_concept_…` |
| B15 | La marca pendiente se escribe aunque se desconozca | Reporting | 1: la misma |
| B16 | El vocabulario sin la marca pendiente | Platform | 1: `ExportVocabularyTests.A_break_without_its_type_has_its_minutes_…` |
| B17 | El acceso ARCO sin la causa | Attendance | 1: `AttendanceAccessTests.PRV_018_a_calculated_workday_…` |
| W01 | La web muestra el total aunque sea desconocido («0 min») | Web | 1: «says nothing of breaks without a type for a workday calculated before …» |
| W02 | La web no lista las pausas del horario pendientes | Web | 1: «shows a break punched without a type apart …» |
| W03 | La web sin el *chip* de la causa | Web | 1: la misma |

Con la revisión de #568, siete más, por el mismo procedimiento (la P01 cambia un bit del ZIP congelado y lo restaura desde su copia de respaldo). Murieron las siete:

| # | Mutación | Suite | Casos que fallan |
|---|---|---|---|
| C01 | ARCO: el valor vigente de los minutos sin la puerta de la versión | Attendance | 1: `PRV_018_a_row_written_by_version_5_and_then_by_version_4_…` |
| C02 | ARCO: el valor vigente de la causa sin la puerta de la versión | Attendance | 2: la misma y `PRV_018_a_calculated_workday_…` |
| C03 | ARCO: el valor guardado de los minutos es el vigente | Attendance | 1: `PRV_018_a_row_written_by_version_5_and_then_by_version_4_…` |
| C04 | La forma 1 del resumen recibe la causa | Attendance | 1: `TimesheetSourcesTests.RN_169_form_1_keeps_its_flags_…` |
| C05 | La forma 1 del resumen pierde también `Provisional` | Attendance | 2: la misma y `RN_169_the_content_shows_each_date_…` |
| C06 | La web rotula la duración real como el cálculo provisional | Web | 1: «shows a break punched without a type apart …» |
| P01 | Un bit de `packages-before-16b/tramos.zip` cambiado | Verifier (C#) y `check-vectors` (Python) | C#: las dos teorías con `packages-before-16b.json`; Python: 12 vectores que no coinciden |

Con la revisión de #571 (respuesta 6), cuatro más sobre la exportación v1. Murieron las cuatro:

| # | Mutación | Suite | Casos que fallan |
|---|---|---|---|
| E1 | La exportación deja fuera de «Señales» la causa nueva | Integración (`RecalculateWorkdayTests`) | 1: `RF_AUT_002_a_new_export_of_JORNADA_PROPIA_v1_…` |
| E2 | `JORNADA-PROPIA` v1 gana una columna en su semilla | Platform | 1: `OwnFormatSeedTests.Version_1_stays_exact_…` |
| E3 | La puerta en la versión 4: el residuo de una fila v4 sale en «Señales» | Integración (`RecalculateWorkdayTests`) | 1: `RF_AUT_002_a_new_export_of_JORNADA_PROPIA_v1_…` (la fila v4) |
| E4 | La causa sale en «Señales» solo con minutos (no con 0) | Integración (`RecalculateWorkdayTests`) | 1: `RF_AUT_002_a_new_export_of_JORNADA_PROPIA_v1_…` (la jornada v5 con 0 minutos) |

### Trazabilidad

| Regla | Código | Pruebas |
|---|---|---|
| RN-031 (`SUPUESTO`): la causa `UnclassifiedBreakPending`, junto con `Provisional` y nunca en lugar de las otras causas | `WorkdayCalculator`, `WorkdayFlags`, `WorkdayStates`, `WorkdayRecords.StatusOf` | Las cuatro `RN_031_*` de la pausa sin tipo en `WorkdayCalculatorTests`, el oráculo de `WorkdayCalculatorPropertyTests`, `RN_031_the_flags_of_a_row_are_those_of_the_event`, `RN_026_the_segments_keep_the_breaks_without_their_type_…` |
| RN-026, RN-222: `UnclassifiedBreakMinutes` desconocido antes de la versión 5 y 0 solo en ella | `WorkdayRecords.UnclassifiedBreakMinutesOf`, `AttendanceQueries` | `RN_031_the_flags_of_a_row_are_those_of_the_event`, `RN_031_a_row_keeps_the_values_…`, `RecalculateWorkdayTests.RF_AUT_002_…` |
| 06 ENT-WorkdayRecord (*expand*): columnas aditivas y su `CHECK` | migración `UnclassifiedBreaks`, `AttendanceDbContext` | `AttendanceSchemaTests.RN_031_…`, `MigrationsModelTests`, `check_expand_contract.py` |
| Doble turno: el total de la fecha y su cobertura | `AttendanceDay.UnclassifiedBreakMinutes`, `UnclassifiedBreakCoverage` | `DailyFactProjectionTests.RN_026_the_minutes_without_a_type_of_a_date_are_known_only_when_every_workday_knows_them_…` |
| 07: la lista y el detalle de jornadas (RF-MAR-013, UX-021, UX-055) | `WorkdayViews.Of`, `WorkdayEndpoints` | `WorkdayViewsTests` (la lectura de la 16a y la jornada cerrada), `OpenApiDocumentTests`, `WorkdayReadEndpointsTests` |
| RF-AUT-002, RN-225 (`export_as_pending`): el concepto pendiente con su marca, nunca 0 | `ExportVocabulary`, `WorkdayExportRow` | `AuthorityExportRowsTests.RN_026_a_break_without_its_type_is_exported_as_a_pending_concept_…`, `ExportVocabularyTests.A_break_without_its_type_has_its_minutes_…`, `ExportGenerationTests`, `EvidencePackageTests` |
| PRV-018 (acceso ARCO): lo guardado y lo vigente por separado | `AttendanceAccess.Record` | `AttendanceAccessTests.PRV_018_a_calculated_workday_…`, `AttendanceAccessTests.PRV_018_a_row_written_by_version_5_and_then_by_version_4_…`, `ArcoAccessExportTests` |
| RN-169: la forma 1 del resumen no recibe la causa | `TimesheetSources.Workday` | `TimesheetSourcesTests.RN_169_form_1_keeps_its_flags_…`, `TimesheetIssuingTests`, `TimesheetReadTests`, `TimesheetHrReadTests` |
| RF-AUT-002, RN-242: una exportación nueva de `JORNADA-PROPIA` v1 con la causa en «Señales» solo para la versión 5, y v1 exacta | `WorkdayExportRow.Flags`, `WorkdayRecords.StatusOf`, `AttendanceQueries`, `db/seed/plat/020_authority_export_templates.sql` | `RecalculateWorkdayTests.RF_AUT_002_a_new_export_of_JORNADA_PROPIA_v1_…`, `OwnFormatSeedTests.Version_1_stays_exact_…` |
| TST-045: los paquetes dorados de antes y de ahora | `vectors/verify-v1/packages`, `packages-before-16b`, `PackageCaseGoldenVectorTests`, `check-vectors` | Las dos teorías de `PackageCaseGoldenVectorTests` (2 conjuntos), `check-vectors tests/Jornada.Verifier.Tests/vectors/verify-v1`, `EvidencePackageTests` |
| UX-021 (la web del día) | `WorkdayDay.tsx`, `workdays.ts`, `@jornada/i18n` | `Workdays.test.tsx`: «shows a break punched without a type apart …» y «says nothing of breaks without a type for a workday calculated before …» |

### Verificación

En local, con .NET SDK 10.0.404 y Node 22.23 (el CI usa Node 24, `.nvmrc`), el 28-dic-2026:

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | 0 advertencias, 0 errores; regenera `openapi/v1.json` |
| `dotnet test` de `Jornada.Modules.Attendance.Tests` / `Reporting.Tests` / `Platform.Tests` / `ArchitectureTests` / `Api.Tests` / `Verifier.Tests` | 682 / 608 / 483 / 241 / 320 / 124, todas en verde; `OpenApiDocumentTests` 11 de 11 con el `openapi/v1.json` regenerado |
| `dotnet test tests/Jornada.IntegrationTests -- --filter-class "*.<Clase>"` (Testcontainers, SQL Server 2022) | `AttendanceSchemaTests` 5, `MigrationsModelTests` 14, `RecalculateWorkdayTests` 9, `WorkdayReadEndpointsTests` 10, `ReportingDailyFactTests` 9 y `WorkdayEndToEndTests` 22; con la revisión de #568, otra vez `ArcoAccessExportTests` 38, `EvidencePackageTests` 29 y `ExportGenerationTests` 20, y `TimesheetIssuingTests` 16, `TimesheetReadTests` 5 y `TimesheetHrReadTests` 6; con la respuesta 6 de #571, `RecalculateWorkdayTests` 10, `ExportGenerationTests` 20 y `EvidencePackageTests` 29: todas en verde |
| `pnpm --filter @jornada/api-client generate` | Regenerado; una segunda corrida no deja diferencias |
| `pnpm --filter @jornada/web typecheck` y `lint`; `pnpm --filter @jornada/i18n test`; `pnpm --filter @jornada/api-client typecheck` y `test`; `pnpm run format:check` | En verde |
| `pnpm --filter @jornada/web test` | 2,041 de 2,042: falla `src/pages/verify/zip.test.ts` («Deflate with bytes after its end»), que no toca esta parte y falla igual en la rama base con Node 22; las pruebas de `src/pages/workdays` pasan (76) |
| `python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/verify-v1` | `OK` con los dos conjuntos: los paquetes de ahora (`packages.json`) y los congelados (`packages-before-16b.json`), 21 casos cada uno |
| `dotnet format Jornada.slnx --verify-no-changes --include <los .cs cambiados>` | Sin hallazgos en lo cambiado; solo marca las líneas 66 a 68 de `DailyFactProjectionTests`, que esta parte no toca (el CI no corre `dotnet format`) |
| `python3 tools/check_banned_packages.py`, `check_rf_tests.py`, `check_sec_tests.py` | OK los tres |
| `python3 tools/check_expand_contract.py --base origin/blk/f1-016-pausa-sin-clasificar --head HEAD` | OK: la migración es aditiva |
| `python3 tools/check_conventional_commits.py --base origin/blk/f1-016-pausa-sin-clasificar --head HEAD --pr-title "[BLK-F1-016] Pausa sin clasificar: columna, contratos, API y exportación (16b)"` | OK |

### Rollback

Revertir el PR (*squash*). El esquema se corrige hacia adelante (06 §9.1): las dos columnas y el `CHECK` se quedan, y el código anterior no las mapea. Ese código (la 16a) escribe la versión 4 y deja las columnas como estaban, así que la regla «la versión decide» las lee como desconocidas, también si después vuelve la 16b: no hace falta ningún recálculo especial, y cada fecha se corrige en su siguiente recálculo normal. No se pierde ni se reescribe ningún marcaje.

### Cambios a docs propuestos

- **03 RN-031:** la causa `UnclassifiedBreakPending` de `Provisional`, con la regla de que una jornada de una versión anterior no la lleva.
- **06 ENT-WorkdayRecord:** `UnclassifiedBreakMinutes int NULL` (`null` desconocido) e `IsUnclassifiedBreakPending bit NOT NULL DEFAULT 0`, con `CK_WorkdayRecord_UnclassifiedBreakMinutes`, y `CalculationVersion` 5.
- **07 §1.5 (jornadas):** `totals.unclassifiedBreakMinutes`, `unclassifiedBreaks`, `pendingBreaks` y la bandera `UnclassifiedBreakPending` de `GET /me/workdays` y `GET /employees/{employeeId}/workdays` (y sus detalles), con el rótulo «pausa sin clasificar, cálculo provisional».
- **RN-242 / vocabulario de exportación:** los campos `workday.unclassifiedBreakMinutes` y `workday.unclassifiedBreakPending`, y la decisión de la `PREGUNTA ABIERTA` 1.

## 8. Las tres causas de una jornada provisional: pruebas (alineación con RN-031, parte 16c)

> Rama `blk/f1-016-pruebas-provisional`, apilada sobre la 16b (PR [#568](https://github.com/Eduard0corona/ChecadorDigital/pull/568), `ac05d53a`). **Solo pruebas:** no cambia el cálculo, el esquema, los contratos, la API ni la web. Cubre los huecos a–e del §6 del PR documental [#572](https://github.com/Eduard0corona/ChecadorDigital/pull/572) (RN-031: `Provisional` también por una anomalía `OutOfSequence`) con la respuesta 3 de su revisión ([comentario 8146260887](https://github.com/Eduard0corona/ChecadorDigital/pull/572#issuecomment-8146260887)): conservar `Provisional` mientras `OutOfSequence` siga en las anomalías; cuando una corrección o un dato legítimo restablezca el orden, retirar solo esa causa y conservar la de revisión o la de pausa sin clasificar; no retirar la señal histórica; medir el aporte provisional por tramos y no por la duración real de la pausa; la forma 1 y lo ya emitido intactos; la exportación nueva y `n_prov` desde el cálculo real. Es una recomendación técnica del asistente autorizado por Eduardo, no una ratificación del dueño; #572 sigue en borrador y el *gate* de §7 no cambia.
>
> **Resultado:** el código se comporta como dice RN-031 en #572 en todos los casos probados. Ninguna prueba encontró una discrepancia, así que no se tocó código de producción.

### Pruebas

Unitarias donde basta el motor y de integración (SQL Server, Testcontainers) donde entran la fila, la exportación, el resumen o el hecho diario. Ninguna fija una bandera a mano: todas parten de marcajes calculados.

| Hueco de #572 | Prueba | Qué afirma | Reglas |
|---|---|---|---|
| a | `WorkdayCalculatorTests.RN_031_a_punch_out_of_sequence_alone_makes_the_workday_provisional_with_no_provisional_minute_and_the_same_W_d` (6 casos) | Un `BreakEnd` suelto, una segunda entrada y una segunda salida dentro de `duplicate_window_seconds`, cada uno `Valid` y `UnderReview`: `Flags` es exactamente `Provisional` (nunca `UnclassifiedBreakPending`), la anomalía con su id, el marcaje conservado con su estado, los mismos tramos, `Gross` y `W_d` (480) que sin él, y `ProvisionalMinutes` 0 | RN-022, RN-023, RN-030, RN-031 |
| a, d | `RecalculateWorkdayTests.RN_031_a_punch_out_of_sequence_keeps_the_stored_workday_provisional_with_no_minute_of_its_own_until_the_order_is_restored_and_its_signal_stays` (integración) | La fila guardada: `IsProvisional` 1, `IsUnclassifiedBreakPending` 0, `ProvisionalMinutes` 0, `UnclassifiedBreakMinutes` 0 y `EffectiveMinutes` 480 (la comida descontada como sin el marcaje), con la anomalía y su `punchId` en `SegmentsJson`. Sigue igual con el marcaje en revisión y después validado, mientras el orden sigue roto. Al llegar el inicio de la pausa, sin tipo, se va la anomalía y queda solo la causa de la pausa (60 provisionales). Al darle tipo, no queda ninguna (`Corrected`). Se envía `AddRiskSignalV1(OutOfSequence, Medium)` en cada recálculo con la anomalía (3) y ninguna después, y el *outbox* no tiene otro comando: la señal no se retira | RN-022, RN-026, RN-031, RN-223, D18, D35 |
| a, d | `WorkdayEndToEndTests.RN_022_an_exit_17_h_after_its_entry_…` (aserciones nuevas; seguimiento d de #572) | La salida tardía: la fila es `IsProvisional` sin minutos con el marcaje aún `Valid`, y lo sigue siendo después de validarlo, con la anomalía; el hecho diario es `IsProvisional` con 0 minutos provisionales | RN-005, RN-022, RN-031, RN-180 |
| b, c | `WorkdayCalculatorTests.RN_031_each_cause_of_a_provisional_workday_alone_or_with_the_others_counts_only_what_its_segments_keep_in_W_d_and_never_twice` (8 casos: las combinaciones de las tres causas) | Turno 09–17 con `early_arrival_counts = false` y `W_d` 420 en todos los casos. Revisión sola: 180, lo que su tramo deja en `W_d` (no sus 240 brutos ni toda la jornada). Pausa sola: 30, su parte en `W_d` (no sus 60 reales, que da `UnclassifiedBreakMinutes`). Secuencia sola: 0. Juntas, la unión (180 y no 210). `UnclassifiedBreakPending` solo con la pausa, y los marcajes tal como llegaron | RN-026, RN-027, RN-030, RN-031 |
| c, d | `WorkdayCalculatorTests.RN_031_correcting_the_sequence_takes_away_only_its_cause_and_the_review_stays_until_its_punch_is_validated` | Dos entradas seguidas y la segunda en revisión: `Provisional` con 0. Validada sin corregir, sigue `Provisional` con la anomalía. Una corrección invalida la primera: sin anomalía, `Provisional | Corrected` con los 480 de su tramo. Validada después, solo `Corrected` | RN-022 (bordes), RN-030, RN-031, RN-162 |
| d | `WorkdayCalculatorTests.RN_031_a_late_punch_that_restores_the_order_takes_away_the_cause_of_sequence_and_the_other_causes_stay` (2 casos) | Un `BreakEnd` llega antes que su `BreakStart`, que llega tarde y sin tipo. Antes: `Provisional` con 0. Después: sin anomalía, `Provisional | UnclassifiedBreakPending` con 30 (fin válido) o 480 (fin en revisión: su tramo, que incluye la pausa) | RN-022, RN-024, RN-026, RN-031 |
| e | `RecalculateWorkdayTests.RN_031_…` (la misma) | Una exportación nueva de `JORNADA-PROPIA` v1, con la semilla publicada (27 columnas), desde la fila calculada: «Señales» `Provisional`, «Minutos efectivos» 480 y «Sin convenio aceptado» No. `ExportV1Async` la comparte con la prueba de la 16b, que se reescribió sin cambiar sus aserciones | RF-AUT-002, RN-031 |
| e | `TimesheetSourcesTests.RN_031_form_1_of_a_workday_whose_only_cause_is_its_sequence_says_Provisional_with_its_incident_no_provisional_minute_and_no_new_member` | La fila sale del motor. Forma 1 (`v` 1): `flags` `["Provisional"]`, `incidents` `["OutOfSequence"]`, los minutos de la misma jornada sin el marcaje (540 efectivos, 0 provisionales), el marcaje con su estado y los mismos diez miembros | RN-169, RN-031 |
| e | `TimesheetIssuingTests.RN_031_a_punch_out_of_sequence_after_version_1_gives_a_version_2_of_form_1_that_says_Provisional_with_its_incident_and_version_1_stays_as_issued` (integración) | La versión 1, emitida con el miércoles limpio, conserva sus bytes y su hash. La versión 2 (forma 1) dice `Provisional` con su incidencia, con los mismos miembros, 480 efectivos y 0 provisionales | RN-169, RN-188, RN-031 |
| e | `ReportingDailyFactTests.RN_031_a_workday_whose_only_cause_is_its_sequence_reaches_the_daily_fact_provisional_counts_in_n_prov_and_keeps_its_minutes` (integración) | El hecho diario es `IsProvisional` con los minutos de la misma fecha sin el marcaje y 0 provisionales. `MetricSets.IsProvisional` y `CountOf` lo cuentan en `n_prov`, y MET-018 da `HT` 480 con un día provisional y `HT_prov` 0 | 04 §1.3, RN-030, RN-031 |

Cuentas: Attendance 682 → 700 (17 casos del motor y 1 de la forma 1); integración `RecalculateWorkdayTests` 10 → 11, `ReportingDailyFactTests` 9 → 10 y `TimesheetIssuingTests` 16 → 17; `WorkdayEndToEndTests` sigue en 22.

### Decisiones y `SUPUESTO:`

- **«Lo ya emitido».** Se prueba con la versión 1 del resumen semanal: sus bytes y su hash no cambian cuando la jornada se vuelve provisional, y el cambio sale como versión 2. Un paquete de exportación ya generado no vuelve a leer las jornadas: se guarda en el contenedor con el SHA-256 que dice su fila (BLK-F1-029, BLK-F1-030). Por eso no se agregó una prueba con Azurite; la exportación se prueba nueva, desde el cálculo real.
- **La señal de D35 no se retira.** Attendance no tiene un comando para quitar una señal, así que la prueba lo fija en el *outbox*: después de restablecerse el orden no hay un `AddRiskSignalV1` nuevo para ese marcaje, los anteriores siguen y no aparece ningún otro tipo de mensaje.
- **El caso de las tres causas** está en la teoría de las combinaciones (revisión, pausa y secuencia a la vez: 180, la unión).

### Evidencia de mutación

Mismo procedimiento que en §7: cada mutación, sola, sobre una copia de respaldo; compilación con `-warnaserror`; la suite que la cubre; restauración desde el respaldo. Las 16 murieron, todas con al menos una prueba nueva. S11, S14 y S15 solo las detectan las pruebas nuevas. La cifra es de casos que fallan:

| # | Mutación | Suite | Casos que fallan (de ellos, de pruebas nuevas) |
|---|---|---|---|
| S01 | La bandera ignora la anomalía de secuencia | Attendance | 9 (7): los tres casos `Valid` de un marcaje solo, la secuencia sola de las combinaciones, la validación sin corregir, el fin válido antes del marcaje tardío y la forma 1; además `RN_022_and_D18_…` y el oráculo de la propiedad |
| S02 | Validar el marcaje quita la causa de secuencia (solo cuenta mientras está en revisión) | Attendance | 9 (7): los mismos |
| S03 | La secuencia enciende `UnclassifiedBreakPending` | Attendance | 14 (12): los seis de un marcaje solo, dos combinaciones, la corrección, los dos del marcaje tardío y la forma 1 |
| S04 | La anomalía vuelve provisional todo `W_d` | Attendance | 15 (14): los de un marcaje solo, las combinaciones con secuencia, la corrección, el marcaje tardío y la forma 1 |
| S05 | Un marcaje en revisión fuera de secuencia vuelve provisional el tramo que lo rodea | Attendance | 5 (4): dos de un marcaje solo, la corrección y el fin en revisión del marcaje tardío |
| S06 | Suma en vez de unión | Attendance | 5 (3): las dos combinaciones con revisión y pausa, y el fin en revisión del marcaje tardío (210 y 510 en vez de 180 y 480) |
| S07 | La revisión vuelve provisional toda la jornada y no su tramo | Attendance | 7 (4): las cuatro combinaciones con revisión (420 en vez de 180) |
| S08 | Lo provisional se mide por la duración real y no por lo que queda en `W_d` | Attendance | 10 (6): las combinaciones con revisión (240) o con la pausa sola (60) |
| S09 | La anomalía descuenta una hora de `W_d` | Attendance | 25 (14): entre ellas, las del motor con secuencia y la forma 1 |
| S10 | El marcaje fuera de secuencia sale de la jornada (P-4) | Attendance | 15 (11): los de un marcaje solo, las combinaciones con secuencia y la forma 1 |
| S11 | La fila conserva `IsProvisional` aunque se restablezca el orden | Attendance e integración | 1 (1): `RecalculateWorkdayTests.RN_031_…`; en Attendance, ninguno |
| S12 | La forma 1 quita `Provisional` cuando no hay minutos provisionales | Attendance e integración | 3 (2): la forma 1 y `TimesheetIssuingTests.RN_031_…`; además `RN_169_the_content_shows_…` |
| S13 | La forma 1 gana un miembro para la causa de secuencia | Attendance | 2 (1): la forma 1; además `TimesheetCanonicalTests.The_form_of_a_day_…` |
| S14 | El hecho diario infiere la causa por los minutos (`IsProvisional` solo con `ProvisionalMinutes > 0`) | Reporting e integración | 1 (1): `ReportingDailyFactTests.RN_031_…`; en Reporting, ninguno |
| S15 | `n_prov` exige minutos provisionales | Reporting e integración | 1 (1): la misma; en Reporting, ninguno |
| S16 | La exportación nueva quita `Provisional` cuando no hay minutos provisionales | Integración | 2 (1): `RecalculateWorkdayTests.RN_031_…`; además la de v1 de la 16b |

### Trazabilidad

| Regla | Código (sin cambio) | Pruebas |
|---|---|---|
| RN-031: `Provisional` por `UnderReview`, por `OutOfSequence` o por una pausa sin clasificar, cada una por separado; solo la pausa enciende `UnclassifiedBreakPending` | `WorkdayCalculator.Result` | Las cuatro `RN_031_*` nuevas de `WorkdayCalculatorTests`, `RecalculateWorkdayTests.RN_031_…`, `WorkdayEndToEndTests.RN_022_an_exit_17_h_…` |
| RN-022, RN-023: el marcaje fuera de secuencia se conserva, no se empareja y no suma; validarlo no restablece el orden | `PunchPairing.Pair`, `WorkdayCalculator.Result` | `RN_031_a_punch_out_of_sequence_alone_…`, `RN_031_correcting_the_sequence_…`, `WorkdayEndToEndTests.RN_022_an_exit_17_h_…` |
| RN-027, RN-030: `ProvisionalMinutes` es lo que queda en `W_d` de la unión de los tramos en revisión y las pausas sin clasificar | `WorkedTimeCalculator.Compute`, `WorkSegment.Provisional` | `RN_031_each_cause_…`, `RN_031_a_late_punch_…`, `RN_031_correcting_the_sequence_…` |
| RN-223, D35: el recálculo retira solo la causa que ya no está y no retira la señal | `RecalculateWorkday`, `OutOfSequenceSignals`, `WorkdayRecords.Fill` | `RecalculateWorkdayTests.RN_031_…` |
| RN-169, RN-188: la forma 1 con `Provisional` y su incidencia, sin miembro nuevo; la versión emitida intacta | `TimesheetSources.Workday`, `TimesheetCanonical` | `TimesheetSourcesTests.RN_031_form_1_…`, `TimesheetIssuingTests.RN_031_…` |
| RF-AUT-002: «Señales» de una exportación nueva de v1 | `AttendanceQueries`, `WorkdayExportRow.Flags` | `RecalculateWorkdayTests.RN_031_…` |
| 04 §1.3 (`n_prov`), MET-018 | `DailyFactProjection`, `MetricSets.IsProvisional`, `WorkedTimeMetrics` | `ReportingDailyFactTests.RN_031_…`, `WorkdayEndToEndTests.RN_022_an_exit_17_h_…` |

### Verificación

En local, con .NET SDK 10.0.404, el 28-dic-2026:

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | 0 advertencias, 0 errores |
| `dotnet test` de `Jornada.Modules.Attendance.Tests` / `Reporting.Tests` / `Platform.Tests` / `ArchitectureTests` | 700 / 608 / 483 / 241, todas en verde |
| `dotnet test tests/Jornada.IntegrationTests -- --filter-class "*.<Clase>"` (Testcontainers, SQL Server 2022) | `RecalculateWorkdayTests` 11, `ReportingDailyFactTests` 10, `TimesheetIssuingTests` 17 y `WorkdayEndToEndTests` 22, todas en verde |
| `dotnet format Jornada.slnx --verify-no-changes --include <los .cs cambiados>` | Sin hallazgos |
| `python3 tools/check_banned_packages.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_expand_contract.py` | OK los cuatro (no hay migración) |
| `python3 tools/check_conventional_commits.py --base origin/blk/f1-016-pausa-sin-clasificar-api --head HEAD --pr-title "[BLK-F1-016] Pruebas de las causas de una jornada provisional (16c)"` | OK |

### Rollback

Revertir el PR (*squash*). Solo agrega pruebas y esta sección: no hay código, esquema ni datos que corregir.

### Cambios a docs propuestos

Ninguno nuevo. Lo que estas pruebas confirman es lo que #572 ya propone para 03 RN-022, RN-030 y RN-031, 04 §1 y 06 ENT-WorkdayRecord; su tabla del §2.3 («Qué falta») puede apuntar a estas pruebas cuando se consolide.

## 9. Rótulos de una jornada provisional por causa en la web (alineación con RN-031, parte 16d)

> Rama `blk/f1-016-rotulos-provisional`, apilada sobre la 16c (PR [#573](https://github.com/Eduard0corona/ChecadorDigital/pull/573), `839a5673`). **Solo la web y `@jornada/i18n`:** no cambia el cálculo, la API, el cliente generado ni `docs/normative/**`. Sigue la respuesta 2 de la revisión de #572 ([comentario 8146260887](https://github.com/Eduard0corona/ChecadorDigital/pull/572#issuecomment-8146260887)). Esa respuesta recomienda una insignia general «Cálculo provisional» con las causas demostradas debajo, sin cambiar la insignia del estado de un marcaje y sin inferir una causa de un dato histórico o nulo. Es una recomendación técnica del asistente autorizado por Eduardo, no una ratificación del dueño.
>
> Antes, la web decía «En revisión» (la palabra del estado de un marcaje) en toda jornada `Provisional`. Eso era falso con el marcaje ya validado y la secuencia todavía rota, y cuando la única causa era una pausa sin clasificar.
>
> **Revisión del PR [#579](https://github.com/Eduard0corona/ChecadorDigital/pull/579)** ([comentario 8158246211](https://github.com/Eduard0corona/ChecadorDigital/pull/579#issuecomment-8158246211), recomendación técnica del asistente autorizado por Eduardo). Confirmó la distinción de esta parte y pidió también renombrar los rótulos de horas y de días del resumen, y la leyenda de la matriz, que se aplican aquí como texto. Sus tres respuestas y dónde aterriza cada una están abajo, en «Respuestas de la revisión de #579».

### Textos

| Dónde | Texto | Clave |
|---|---|---|
| Insignia de la jornada `Provisional` (detalle, lista y calendario) | «Cálculo provisional» | `workday.flag.provisional`; `page.workdays.history.calendar.marks.provisional` en la leyenda |
| Causa: un marcaje de la jornada está en revisión | «Marcaje en revisión» | `page.workdays.summary.causes.UnderReview` |
| Causa: la secuencia sigue rota | «Secuencia por corregir» | `page.workdays.summary.causes.OutOfSequence` |
| Causa: una pausa sin clasificar | «Pausa sin clasificar» (el texto y el ícono del *chip* de la 16b) | `page.workdays.summary.flags.UnclassifiedBreakPending` |
| Minutos del día (`ProvisionalMinutes`) | «Tiempo trabajado provisional» (antes «De lo trabajado, en revisión») | `page.workdays.summary.provisional` |
| Horas del resumen del periodo (MET-018 `HT_prov`) | «De lo trabajado, {{duration}} está provisional: puede cambiar.» (antes «… está en revisión: …») | `page.workdays.history.summary.provisional` |
| Contador de días del resumen del periodo (`underReviewDays`) | «Días con cálculo provisional o marcajes en revisión» (antes «Días en revisión»), con la ayuda «Cada día cuenta una vez, sea por un cálculo provisional, por un marcaje en revisión o por ambos.» | `page.workdays.history.summary.underReview` y `…underReviewHelp` |
| Estado `UnderReview` de la matriz de REP-004 (celda, conteo y leyenda) | «Cálculo provisional o marcaje en revisión» (antes «En revisión»); la abreviatura «?» no cambia | `page.reports.matrix.statuses.UnderReview` |
| Nombre accesible de la insignia con sus causas | «Cálculo provisional: marcaje en revisión, secuencia por corregir y pausa sin clasificar» (las que haya, unidas con `Intl.ListFormat` `es-MX`) | `page.workdays.summary.causes.name` y `…causes.spoken.*` |

### Lugares

| Lugar | Antes | Ahora |
|---|---|---|
| El día de una jornada (`WorkdayDay.tsx`: `WorkdaySummary`, `WorkdayFlags`, `ProvisionalBadge`), del trabajador (UX-021) y de RR. HH. o del jefe (UX-055) | `StatusBadge` «En revisión» y, aparte, el *chip* «Pausa sin clasificar» | La insignia «Cálculo provisional» (el aspecto del estado *review* de 09 §2.2 con su propio texto). Si el día prueba alguna causa, la insignia y los *chips* de las causas forman un `role="group"` con el nombre accesible de arriba; la pausa sin clasificar es una de las causas y ya no un *chip* aparte |
| Las listas del mes y de la semana (`WorkdayDaysTable`) | «En revisión» | «Cálculo provisional» solo, sin causas. El *chip* «Pausa sin clasificar» sigue saliendo por la bandera, como en la 16b |
| El calendario del mes (`MonthCalendar`, `dayMarkOf`, `dayStateText`, `flagText`) | La marca `review` y «En revisión» en el nombre del día y en la leyenda | La marca `provisional` (mismo ícono y color) y «Cálculo provisional» |
| El resumen del día (`WorkdaySummary`): el total de `ProvisionalMinutes` | «De lo trabajado, en revisión» | «Tiempo trabajado provisional». Es un término de la lista de totales y no lleva la duración, así que va como nombre |
| El resumen del periodo (`HistorySummary`): la frase de `HT_prov` | «De lo trabajado, {{duration}} está en revisión: puede cambiar.» | «De lo trabajado, {{duration}} está provisional: puede cambiar.» Es una frase con la duración, así que va como oración |
| El resumen del periodo (`HistorySummary`): el contador `underReviewDays` | «Días en revisión» | «Días con cálculo provisional o marcajes en revisión», con su ayuda en una segunda descripción (`dd`) debajo de su valor, en el estilo de las ayudas de la web (`text-note`, atenuado) |
| La matriz de REP-004 (`ReportResults.tsx`: la celda, el conteo por persona y la leyenda) | «En revisión» | «Cálculo provisional o marcaje en revisión», porque el estado de 07 todavía junta los dos hechos |

**Encontrados y sin cambio** (fuera de esta parte):

- La insignia del estado de un marcaje (`PunchStatusBadge` en `WorkdayTimeline`, el recibo y las revisiones): sigue diciendo «En revisión».
- El contrato y los cálculos de Reporting: `MySummary.cs:155` (`underReviewDays`, la unión), `AttendanceMatrix.cs:113` (`UnderReview` = `IsProvisional ∨ marcaje en revisión`), el CSV (`ReportCsv.cs:145`, «En revisión») y el XLSX no cambian. Separarlos es un corte posterior (respuestas 1 y 2, abajo).
- «Hoy en el equipo» (`TeamTodayPage`, `team.ts`) y el tablero de RR. HH.: «En revisión» cuenta personas con un marcaje en revisión (MET-005), otro concepto. Sin cambio.
- La app móvil no tiene vistas de jornadas (solo la sesión, la activación y el inicio), así que no hay nada que cambiar. No hay PDF de jornadas: el PDF de reportes responde 422 hasta 29h-2. La web no tiene vista del resumen semanal.
- Las pruebas e2e (`tests/e2e/specs/web-jornada.spec.ts`) no esperan el rótulo de una jornada provisional: no hubo que cambiarlas.

### Respuestas de la revisión de #579 (comentario 8158246211)

| # | Respuesta | Dónde aterriza |
|---|---|---|
| 1 | Separar conceptos en el resumen: los dos rótulos de horas como tiempo trabajado provisional, con MET-018 y la unión sin cambio, y el contador `underReview` con su nombre explícito y una ayuda breve, nunca «Días provisionales» | **Aplicada aquí** (texto de la web, arriba). Exponer los dos contadores por separado es un corte posterior de Reporting: semántica y metadatos versionados, días sin duplicar, `MetricSets` canónico, R y disponibilidad (un hecho antiguo sin conteo no es cero), sin desglose por causa con agregados insuficientes |
| 2 | La matriz de REP-004: separar `UnderReview` en un corte de Reporting y del contrato, no aquí | **Corte posterior de Reporting y contrato.** Una versión nueva de la matriz con «En revisión» solo para un marcaje en revisión demostrado y `Provisional` como bandera independiente (también con Asistió, Remoto o Incompleta). Se conservan la prioridad de los estados y los totales ATT/MET-004, y un dato legado dudoso queda desconocido, nunca ausencia. Se alinean 04 REP-004, 07/OpenAPI, el enum y sus consumidores, la web, el CSV y el XLSX con sus pruebas, en el mismo corte, sin reemitir ni alterar exportaciones históricas. Mientras el enum siga combinado, la web dice «Cálculo provisional o marcaje en revisión» (aplicado aquí, solo la palabra de la web) |
| 3 | 09: formalizar la insignia general, las causas del detalle y la lista y el calendario solo con la general | **PR documental de 09**, después de #571 y #572 y en su orden de integración (§2.5, UX-020, UX-021 y UX-055; MET-005 aparte), con las pruebas que pide |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las causas solo se muestran en el día de la jornada**, que tiene los marcajes de la fecha con su estado de ahora (`WorkdayDetail.punches`). La lista y el calendario juntan las jornadas de una fecha y solo usan sus banderas, así que dicen «Cálculo provisional» sin adivinar una causa.
- `SUPUESTO:` **«Marcaje en revisión» sale del estado de los marcajes de esa jornada ahora**, el mismo que muestra la línea del tiempo. Los marcajes de la jornada son los de sus tramos y pausas más los de sus incidencias, porque un marcaje fuera de secuencia no está en ningún tramo (RN-022). No se usa el estado guardado en los tramos: un marcaje validado cuyo recálculo está pendiente no es una causa. Un marcaje en revisión de la otra jornada de un doble turno tampoco lo es.
- `SUPUESTO:` **«Secuencia por corregir» sale de la incidencia `OutOfSequence` del cálculo vigente.** Se queda aunque el marcaje esté validado, mientras el orden siga roto (respuesta 3 de #572).
- `SUPUESTO:` **«Pausa sin clasificar» sale solo de la bandera `UnclassifiedBreakPending`.** La API ya la da solo para una jornada de la versión 5 (16b).
- `SUPUESTO:` **Sin causa probada, solo la insignia.** Una jornada `Provisional` de un cálculo anterior, o una cuyo marcaje se validó después, dice solo «Cálculo provisional». Nunca se infiere una causa de `provisionalMinutes`, de un dato nulo ni de la sola bandera.
- `SUPUESTO:` **Mismos componentes que ya existen.** La insignia es un `StatusBadge` con el aspecto *review* y su propia etiqueta. Las causas son *chips* como los de las banderas (fondo neutro, ícono y texto): «Marcaje en revisión» con el ícono del estado *review*, «Secuencia por corregir» con `ListOrdered` y «Pausa sin clasificar» con `CircleHelp`. Ningún significado depende solo del color.
- `SUPUESTO:` **El nombre accesible es el del grupo** (`role="group"` y `aria-label`), y une las causas con `Intl.ListFormat` (`y`), como otras páginas de la web.
- `SUPUESTO:` La marca interna del calendario cambia de `review` a `provisional` (`data-mark`). Su aspecto no cambia.
- `SUPUESTO:` **La ayuda del contador es una segunda descripción del término** (`dd`), debajo de su valor y en el estilo de las otras ayudas de la web. Así se lee después del nombre y el valor, sin depender de un *tooltip*.
- `SUPUESTO:` **La palabra del estado de la matriz cambia solo en la web.** El CSV y el XLSX siguen diciendo «En revisión» hasta el corte de Reporting, y el comentario de `es-MX.ts` lo dice.

### Pruebas

| Prueba | Qué afirma |
|---|---|
| `Workdays.test.tsx` › «RN-031 «Cálculo provisional» by cause…» (9) | Cada causa sola: el marcaje en revisión; la secuencia con su marcaje en revisión, que da las dos; la pausa sola. Cada una con su grupo, su nombre accesible y ningún «En revisión» en el resumen. Las tres juntas, cada una una vez, con la pausa como causa y no como *chip* aparte. La secuencia con el marcaje validado: «Secuencia por corregir» y nunca «Marcaje en revisión», y en la línea del tiempo no hay «En revisión». La insignia «En revisión» del marcaje sigue en la línea del tiempo. Una jornada anterior, con la causa nula y minutos provisionales: solo la insignia, sin grupo. Una jornada no provisional, aunque tenga un marcaje en revisión: sin insignia. La lista del mes: solo «Cálculo provisional» |
| `workdays.test.ts` › «the causes of «Cálculo provisional»…» (2) | `provisionalCausesOf`: cada causa de su dato y en su orden. El marcaje fuera de secuencia es de la jornada por su incidencia. Ninguna causa sale de un estado guardado viejo, de un marcaje de otra jornada, de los minutos ni de una jornada que no es provisional |
| `workdays.test.ts`, `MyHistory.test.tsx` (actualizadas) | La marca `provisional` y «Cálculo provisional» en el nombre del día y en la leyenda |
| `i18n.test.ts` (actualizada) | `workday.flag.provisional` es «Cálculo provisional» |
| `Workdays.test.tsx` (la teoría de cada causa, ampliada con la revisión de #579) | «Tiempo trabajado provisional» con los minutos de la causa (9 h 18 min y 10 min), nada con la secuencia sola (no aporta minutos) y nunca «De lo trabajado, en revisión» |
| `MyHistory.test.tsx` › «UX-020: the summary of the period» (actualizadas) | «Días con cálculo provisional o marcajes en revisión» con su valor (1, y «Sin dato» sin fuente), su ayuda en la descripción siguiente, nada de «Días provisionales» ni «Días en revisión», y «De lo trabajado, 1 h 00 min está provisional: puede cambiar.» |
| `Reports.test.tsx` › «names the status UnderReview of REP-004 by both facts…» (nueva) y la leyenda de la matriz (actualizada) | La celda («Cálculo provisional o marcaje en revisión, Provisional», con `?*`), el conteo («Asistió: 9, Cálculo provisional o marcaje en revisión: 1», con `A 9 · ? 1`) y la leyenda, sin «En revisión» suelto |

Cuentas: `src/pages/workdays`, 76 → 87; `src/pages/reports`, 79 → 80; la web completa, 2,042 → 2,054.

### Evidencia de mutación

Cada mutación se aplicó sola sobre una copia de respaldo y se corrieron las pruebas de `src/pages/workdays` (y las de `@jornada/i18n` en M13). Después se restauró el archivo desde el respaldo. Las 13 murieron:

| # | Mutación | Casos que fallan |
|---|---|---|
| M01 | La insignia de la jornada vuelve a decir «En revisión» | 5 |
| M02 | El nombre del día en el calendario vuelve a «En revisión» | 2 |
| M03 | Toda jornada provisional se da por un marcaje en revisión | 5 |
| M04 | La revisión se lee del estado guardado en los tramos | 3 |
| M05 | Los marcajes de la jornada sin los de sus incidencias | 2 |
| M06 | Cualquier marcaje de la fecha cuenta para la jornada | 1 |
| M07 | Una secuencia rota se da por un marcaje en revisión | 2 |
| M08 | La causa de secuencia no se muestra | 4 |
| M09 | La pausa sin clasificar sale dos veces (causa y *chip*) | 2 |
| M10 | Causas para una jornada que no es provisional | 1 |
| M11 | El grupo sin nombre accesible | 5 |
| M12 | La leyenda del calendario vuelve a «En revisión» | 1 |
| M13 | El texto de la insignia es el de un marcaje | 8 (1 de i18n y 7 de la web) |

Con la revisión de #579, seis más por el mismo procedimiento, sobre `src/pages/workdays` (N01 a N05) y `src/pages/reports` (N06). Murieron las seis:

| # | Mutación | Casos que fallan |
|---|---|---|
| N01 | El total del día vuelve a «De lo trabajado, en revisión» | 2 |
| N02 | La frase del resumen del periodo vuelve a «está en revisión» | 1 |
| N03 | El contador se llama «Días provisionales» | 2 |
| N04 | El contador sin su ayuda | 1 |
| N05 | La ayuda dentro del valor y no en su propia descripción | 2 |
| N06 | La matriz vuelve a «En revisión» | 2 |

### Verificación

En local, con Node 22.23 (el CI usa Node 24, `.nvmrc`) y pnpm 10.28, el 28-dic-2026:

| Comando | Resultado |
|---|---|
| `pnpm --filter @jornada/web typecheck` y `lint` | En verde |
| `pnpm --filter @jornada/web exec vitest run src/pages/workdays` y `src/pages/reports` | 87 de 87 y 80 de 80 |
| `pnpm --filter @jornada/web test` | 2,053 de 2,054. Solo falla `src/pages/verify/zip.test.ts` («Deflate with bytes after its end»), que no toca esta parte y falla igual en la rama base con Node 22 |
| `pnpm --filter @jornada/i18n test`, `typecheck` y `lint` | 12 de 12, en verde |
| `pnpm --filter @jornada/api-client generate` | Sin diferencias: el cliente generado no cambia |
| `pnpm run format:check` | En verde |
| `python3 tools/check_conventional_commits.py --base origin/blk/f1-016-pruebas-provisional --head HEAD --pr-title "[BLK-F1-016] Rótulos de una jornada provisional por causa en la web (16d)"` | OK |

### Rollback

Revertir el PR (*squash*). Solo cambia textos y componentes de la web: no hay datos, esquema ni contrato que corregir.

### Cambios a docs propuestos

- **09 §2.5 (vocabulario) y UX-020, UX-021 y UX-055:** «Cálculo provisional» para una jornada `Provisional`, distinto de «En revisión» de un marcaje; las causas «Marcaje en revisión», «Secuencia por corregir» y «Pausa sin clasificar», cada una con su fuente; y en la lista y el calendario, solo la insignia general.
- **Seguimiento (respuestas 1 y 2 de #579):** el corte de Reporting que expone por separado los días con cálculo provisional y los días con marcajes en revisión, y la versión nueva de la matriz de REP-004 (04, 07/OpenAPI, enum, CSV y XLSX) con «En revisión» solo para un marcaje en revisión demostrado y `Provisional` como bandera independiente.
- **09 (respuesta 3 de #579):** también los rótulos de horas («Tiempo trabajado provisional») y del contador del resumen de esta parte.

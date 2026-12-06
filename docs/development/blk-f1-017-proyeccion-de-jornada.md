# BLK-F1-017 — Proyección de jornada, recálculo y faltantes (Attendance)

> **Estado (6-dic-2026):** en curso. Parte 17a-1 en `main` ([Eduard0corona/ChecadorDigital#232](https://github.com/Eduard0corona/ChecadorDigital/pull/232)); 17a-2 en revisión.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que los bloques anteriores de F1, que se integran en serie. BLK-F1-011 a BLK-F1-015 siguen saltados: BLK-F1-011 necesita credenciales de Play Integrity y atestación nativa, y BLK-F1-015 una cuenta WORM real en *staging*. BLK-F1-017 depende solo de BLK-F1-016 y BLK-F0-005, que ya están en `main`.
>
> El bloque (10 BLK-F1-017) mantiene `att.WorkdayRecord` al día ante marcajes tardíos y correcciones y detecta faltantes sin inventar horas. El motor puro de BLK-F1-016 ya existe. Faltan sus entradas reales, la persistencia, la cola, los jobs y el hecho diario. Se entrega en partes, cada una en su PR:
>
> 1. **17a — entradas del motor desde los otros módulos**, solo por sus contratos (05 §3.4):
>    - **17a-1** (§1): las pausas programadas de cada día con su ventana en instantes, en `ScheduledHours` de Scheduling.Contracts (la colocación de la ventana es de Scheduling, 16 §2 `SUPUESTO`).
>    - **17a-2**: los marcajes vigentes de un trabajador en un intervalo, en un contrato de consulta nuevo de TimeTracking (`ITimeTrackingQueries`), con su estado vigente y su tipo de pausa.
>    - **17a-3**: las políticas `Attendance.*` del trabajador en una fecha y el tope diario de la empresa (Organization.Contracts), y el ensamblado en Attendance de `WorkdayInputs` y `WorkdayRuleSet` con el catálogo vigente (`ILegalParameters`).
> 2. **17b — esquema `att`**: `AttendanceDbContext`, `att.WorkdayRecord`, `att.RecalcQueue` y `att.MissingPunch` (06 §3.7), migraciones, RLS y permisos (`db/security`), y su registro en `Jornada.DbMigrator`.
> 3. **17c — recálculo**: el consumidor de `WorkdayInputsChangedV1` encola en `att.RecalcQueue` (coalescida por trabajador y día) y encola un `RecalculateWorkdaysJob` por tenant con deduplicación (06 ENT-RecalcQueue). El job toma lotes, arma las entradas (17a), calcula, guarda `WorkdayRecord` versionado (`Revision`, `CalculationVersion`, `RuleSetVersion`, `LastRecalcReason`) y publica `WorkdayRecalculatedV1`. Idempotente (RN-223).
> 4. **17d — faltantes (RN-025, RF-MAR-010)**: `att.MissingPunch` desde las anomalías del motor, `MissingPunchDetectionJob` cada 5 min por tenant (05 §9.3), `MissingPunchDetectedV1`, la resolución por marcaje tardío y la marca de escalamiento tras `P.Attendance.missing_punch_escalation_days`.
> 5. **17e — fuera de secuencia (RN-022, D18)**: el marcaje que el motor reporta `OutOfSequence` pasa a "en revisión" con un `PunchStatusChange` que registra TimeTracking. Es la parte de Attendance de TST-031 (b).
> 6. **17f — hecho diario (04 §2.2, §2.7)**: `rep.DailyEmployeeFact` con las medidas del núcleo, el consumidor de `WorkdayRecalculatedV1` en Reporting (`FactVersion + 1`) y el barrido nocturno `d−7..d` que reconcilia y completa las filas densas.
>
> Fuera del bloque (10 BLK-F1-017 y BLK-F1-016): retardos (BLK-F2-005), extra y semana (BLK-F2-011), ausencias y faltas (BLK-F2-010), correcciones (BLK-F1-019, aquí solo se lee su efecto cuando exista), cierre de periodo y ajustes extemporáneos (RN-224), y las columnas completas del hecho (BLK-F3-003). La sincronización offline es de BLK-F1-013, saltado con BLK-F1-011; por eso la parte offline de RF-MAR-008 CA1 se probará con marcajes que llegan tarde a la cola, no con el endpoint `/sync/punches`.

## 1. Pausas programadas en instantes (parte 17a-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Tipo de pausa en el contrato | `Scheduling.Contracts/Workdays/BreakTypeCode.cs` | Los cinco tipos de RN-026 (`Meal`, `Rest`, `Personal`, `Lactation`, `UncountedTravel`) con número fijo, porque es formato de contrato. `BreakTypes.ToCode` traduce el `BreakType` interno de Scheduling. |
| Pausa de un día | `Scheduling.Contracts/DayContext.cs`, `ScheduledBreakOfDay` | Tipo, ventana como instantes UTC, minutos esperados, `PunchRequired` y `Computable`, tal como los guarda la plantilla. |
| Pausas en las horas programadas | `ScheduledHours.Breaks` (propiedad `init`, vacía por omisión) | La publica `SchedulingQueries.GetDayContextAsync`. Las construcciones posicionales existentes de `ScheduledHours` (las pruebas del motor) no cambian. |
| Colocación de la ventana | `Domain/DayDefinition.Resolve`, `Domain/ScheduledDay.Breaks` | Cada minuto de pared de la ventana se convierte con `ReferenceTime` en la zona del día, igual que los tramos (RN-003). Una ventana después de medianoche cae en la fecha siguiente, y en la noche del cambio de horario cada extremo toma el desfase de su propio minuto. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las pausas se publican en el orden de la plantilla, no por hora.** Scheduling descuenta las pausas no computables en ese orden al calcular `S_d` (4a, "lo que dejaron las anteriores"), y el emparejamiento del motor prueba las candidatas en el orden en que llegan (16b). Publicar el mismo orden evita que el motor y Scheduling elijan distinto cuando dos ventanas se traslapan.
- `SUPUESTO:` **La ventana se publica completa, sin recortarla a los tramos.** La plantilla ya exige que la ventana traslape los tramos (4b). Lo que cae fuera no se descuenta (`min(expectedMinutes, |tramos ∩ ventana|)`, RN-026), y el motor hace la misma intersección con lo trabajado.
- **`Computable` se publica como lo guarda la plantilla.** Una pausa de lactancia siempre es computable: la plantilla rechaza `computable:false` en ella (4b) y el motor la trata como computable de todos modos (`PlannedBreak.IsComputable`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-026 (cada pausa con su tipo, ventana, minutos, `punchRequired` y `computable`, en el orden de la plantilla) | `ScheduledDayTests.RN_026_each_break_comes_in_the_order_of_the_template_…`, `RN_026_each_of_the_five_types_of_break_keeps_its_type` (5 casos) |
| RN-026 (la ventana se publica completa aunque rebase el tramo, y solo se descuenta lo que cae dentro; MINOR de [Eduard0corona/ChecadorDigital#232](https://github.com/Eduard0corona/ChecadorDigital/pull/232), en 17a-2) | `ScheduledDayTests.RN_026_a_window_that_goes_past_the_segment_comes_whole_…` |
| RN-003 (la ventana en la zona del día; después de medianoche; un día sin pausas) | `ScheduledDayTests.RN_003_the_window_of_a_break_after_midnight_belongs_to_the_next_date_…` |
| TST-003 (la ventana en Ciudad Juárez la noche del cambio de horario) | `ScheduledDayTests.RN_003_in_Ciudad_Juarez_the_window_of_a_break_takes_the_offset_of_its_own_wall_clock_minutes_…` |
| `GetDayContextAsync` publica las pausas (contrato) | `DayContextTests.The_context_of_a_day_has_its_mode_the_zone_that_mode_gives_and_the_schedule_converted_in_that_zone` (integración, en CI) |

### Pruebas

- `Jornada.Modules.Scheduling.Tests`: 309 (8 nuevas).
- `Jornada.IntegrationTests`: una aserción nueva en `DayContextTests`; corre en CI (Docker no está disponible en local).

### Cambios a docs propuestos

- **06 ENT-WorkScheduleVersion / 07 (contratos entre módulos):** mencionar que `GetDayContext` publica cada pausa con su ventana en instantes, en el orden de la plantilla.

### Rollback

Revertir el PR. Nadie consume `ScheduledHours.Breaks` todavía (Attendance lo leerá en 17a-3); no hay migraciones ni datos.

## 2. Marcajes vigentes de un trabajador (parte 17a-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Contrato de consulta | `TimeTracking.Contracts/ITimeTrackingQueries.cs` | `GetPunchesInForceAsync(employee, interval)`: los marcajes cuya hora vigente cae en el intervalo, el inicio incluido y el fin no. Solo lectura, en el tenant del ámbito, con identificadores (05 §3.4). |
| Marcaje vigente | `PunchInForce` | Id, tipo vigente, hora vigente, `ReceivedAt` (tercera llave de RN-021), estado vigente (RN-180), `Corrected`, `Disputed` y tipo de pausa (`PunchBreakTypeCode`, con número fijo). Es lo que el motor lee como `WorkdayPunch`. |
| Implementación | `TimeTrackingQueries.cs`, registrada en `AddTimeTrackingModule` | Une `time.PunchView` (valores vigentes, 06 ENT-PunchView) con `time.Punch` (lo que nunca cambia: recepción y tipo de pausa), filtra por trabajador y hora vigente y ordena por hora, recepción e id. EF con el filtro de tenant y la RLS. |
| Vocabulario | `PunchCodes.BreakCodeOf` | Traduce la columna `BreakType` al código del contrato; un valor fuera del vocabulario es una excepción. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La consulta devuelve también los invalidados.** RN-020 los saca de las horas, pero el motor los necesita para marcar la jornada en la que caen (`Corrected`, `Disputed`; 16d, "Marcajes invalidados"). El motor ya los filtra.
- `SUPUESTO:` **El intervalo se filtra por la hora vigente, no por la original.** El cálculo agrupa por la hora vigente (RN-162). Hasta BLK-F1-019 las dos son iguales. El índice agrupado de `PunchView` empieza por `(TenantId, EmployeeId)`, así que la búsqueda queda acotada al trabajador aunque el rango de horas no use el índice.
- **El tipo de pausa es el original.** Una corrección de BLK-F1-019 que cambie el tipo de pausa tendrá que llegar a `PunchView`; hoy esa vista no tiene la columna (06 ENT-PunchView tampoco).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-020, RN-021, RN-162, RN-180 (valores y estado vigentes, invalidados incluidos, orden, recepción, tipo de pausa) | `TimeTrackingQueriesTests.The_punches_of_a_worker_come_with_their_values_in_force_…` (integración, en CI) |
| SEC-002 (la consulta queda en el tenant del ámbito) | ídem, la lectura desde el tenant B |
| Vocabulario del tipo de pausa | `PunchCodesTests.Each_type_of_break_of_the_column_maps_to_the_type_of_the_same_name_in_the_queries_of_other_modules` |

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: 268 (1 nueva).
- `Jornada.Modules.Scheduling.Tests`: 310 (1 nueva, el MINOR de [Eduard0corona/ChecadorDigital#232](https://github.com/Eduard0corona/ChecadorDigital/pull/232) sobre la ventana completa, §1).
- `Jornada.IntegrationTests`: `TimeTrackingQueriesTests` (1 nueva); corre en CI.

### Cambios a docs propuestos

- **07 (contratos entre módulos) / 05 §3.4:** listar `ITimeTrackingQueries.GetPunchesInForce` como la consulta síncrona con la que Attendance lee los marcajes vigentes.

### Rollback

Revertir el PR. Nadie consume la consulta todavía (Attendance la leerá en 17a-3); no hay migraciones ni datos.

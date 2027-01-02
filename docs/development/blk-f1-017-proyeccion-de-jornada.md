# BLK-F1-017 — Proyección de jornada, recálculo y faltantes (Attendance)

> **Estado (17-dic-2026):** cerrado con pendientes (§16). Partes 17a-1, 17a-2, 17a-3, 17b, 17c-1, 17c-2, 17d-1, 17d-2, 17d-4, 17f-1, 17f-2 y 17f-3 en `main` ([Eduard0corona/ChecadorDigital#232](https://github.com/Eduard0corona/ChecadorDigital/pull/232), [Eduard0corona/ChecadorDigital#233](https://github.com/Eduard0corona/ChecadorDigital/pull/233), [Eduard0corona/ChecadorDigital#234](https://github.com/Eduard0corona/ChecadorDigital/pull/234), [Eduard0corona/ChecadorDigital#235](https://github.com/Eduard0corona/ChecadorDigital/pull/235), [Eduard0corona/ChecadorDigital#236](https://github.com/Eduard0corona/ChecadorDigital/pull/236), [Eduard0corona/ChecadorDigital#237](https://github.com/Eduard0corona/ChecadorDigital/pull/237), [Eduard0corona/ChecadorDigital#238](https://github.com/Eduard0corona/ChecadorDigital/pull/238), [Eduard0corona/ChecadorDigital#239](https://github.com/Eduard0corona/ChecadorDigital/pull/239), [Eduard0corona/ChecadorDigital#240](https://github.com/Eduard0corona/ChecadorDigital/pull/240), [Eduard0corona/ChecadorDigital#241](https://github.com/Eduard0corona/ChecadorDigital/pull/241), [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242) y [Eduard0corona/ChecadorDigital#243](https://github.com/Eduard0corona/ChecadorDigital/pull/243)); 17d-3a (la ocurrencia de un faltante, §13), 17d-3c (las consultas de conciliación, §15) y 17d-3b (el escalamiento de un faltante, §14) en `main` ([Eduard0corona/ChecadorDigital#439](https://github.com/Eduard0corona/ChecadorDigital/pull/439), [Eduard0corona/ChecadorDigital#440](https://github.com/Eduard0corona/ChecadorDigital/pull/440) y [Eduard0corona/ChecadorDigital#441](https://github.com/Eduard0corona/ChecadorDigital/pull/441)). 17e se movió a BLK-F1-018 como parte 18e, en `main` ([Eduard0corona/ChecadorDigital#251](https://github.com/Eduard0corona/ChecadorDigital/pull/251)). D59 ([Eduard0corona/ChecadorDigital#335](https://github.com/Eduard0corona/ChecadorDigital/pull/335)) desbloqueó 17d-3. Parte 17g (el cierre, §16) en este PR: la prueba de RF-MAR-010 CA2 con los módulos reales y la revisión de la trazabilidad. Quedan pendientes, en otros bloques: la parte offline de RF-MAR-008 CA1 y TST-031 (b), que esperan `/sync/punches` (BLK-F1-013, saltado con BLK-F1-011), y del aviso de RF-MAR-010 CA1 el botón "Solicitar corrección" (UX-022, BLK-F1-022) y la push (BLK-F1-021 parte 21h). RF-MAR-008, RF-MAR-009 y RF-MAR-010 no se registran en `tools/gates/implemented-rf.txt`.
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
> 3. **17c — recálculo**, en dos partes:
>    - **17c-1** (§5): el comando que recalcula un trabajador y una fecha. Arma las entradas (17a), calcula, guarda `WorkdayRecord` versionado (`Revision`, `CalculationVersion`, `RuleSetVersion`, `LastRecalcReason`) y publica `WorkdayRecalculatedV1`. Idempotente (RN-223).
>    - **17c-2** (§6): el consumidor de `WorkdayInputsChangedV1` encola en `att.RecalcQueue` (coalescida por trabajador y día) y encola un `RecalculateWorkdaysJob` por tenant con deduplicación (06 ENT-RecalcQueue). El job toma lotes y envía el comando de 17c-1 por cada fila.
> 4. **17d — faltantes (RN-025, RF-MAR-010)**, en cuatro partes:
>    - **17d-1** (§7): `att.MissingPunch` desde las anomalías del motor en cada recálculo, `MissingPunchDetectedV1` y la resolución por marcaje tardío.
>    - **17d-2** (§8): `MissingPunchDetectionJob` cada 5 min por tenant (05 §9.2). Encola el recálculo de las jornadas abiertas cuyo límite ya pasó y sirve de red de seguridad de la cola (§6).
>    - **17d-3**: el escalamiento al jefe tras `P.Attendance.missing_punch_escalation_days` (RN-025). Estaba bloqueada porque 07 §5.2 no tenía un evento de escalamiento (§8). D59 ([Eduard0corona/ChecadorDigital#335](https://github.com/Eduard0corona/ChecadorDigital/pull/335)) la desbloquea: aprueba `MissingPunchEscalatedV1` y fija en RN-025 y 06 ENT-MissingPunch el plazo, la ocurrencia y la conciliación. Va en tres partes:
>      - **17d-3a** (§13): `OccurrenceId` en `att.MissingPunch`, con la migración *expand*, el *backfill* repetible y los índices de 06. El alta, el traslado y la reapertura lo escriben. Todavía nada escala.
>      - **17d-3b** (§14): el escalamiento en `MissingPunchDetectionJob` a `missing_punch_escalation_days` × 24 h de `DetectedAtUtc`, con la política en el contrato `WorkdayPolicies`, la revalidación, `EscalatedAtUtc` y `MissingPunchEscalatedV1` por outbox. El destinatario (`Manager` o `Hr`, D63) lo decide Organization con `IOrganizationQueries.GetEscalationRecipientAsync`, que también usará la conciliación de Notifications. Llega detrás de su interruptor de plataforma `Attendance:MissingPunchEscalation:Enabled`, apagado mientras conviven las versiones (06), con la prueba del despliegue con versiones mezcladas.
>      - **17d-3c** (§15): el contrato de `IAttendanceQueries` con el que la conciliación de Notifications (05 §9.2 `MissingPunchNoticeReconciliationJob`, BLK-F1-021) lee las ocurrencias abiertas y escaladas sin leer `att.MissingPunch`: sus páginas por `(EscalatedAtUtc, OccurrenceId)` dentro de una ventana y el estado de una ocurrencia cuando revalida su aviso. Lee el índice filtrado de 17d-3a, sin tablas ni migraciones.
>    - **17d-4** (§9): la prueba con los módulos reales, de `RecordPunch` a la jornada y al faltante (RF-MAR-008 CA1, RF-MAR-010 CA1).
> 5. **17e — fuera de secuencia (RN-022, D18)**: el marcaje que el motor reporta `OutOfSequence` pasa a "en revisión" con un `PunchStatusChange` que registra TimeTracking. Es la parte de Attendance de TST-031 (b). **Se propone moverla a BLK-F1-018** (`PREGUNTA ABIERTA` en el PR de 17f-1): el paso a "en revisión" por una señal (`AsyncSignalEscalation`, RN-180) necesita `time.RiskSignal`, la entrada `PunchSignalAdded` de la cadena y el comando `AddRiskSignalV1` de Attendance a TimeTracking (07 §5.2), que son de BLK-F1-018 junto con la bandeja de revisión (RF-VER-014). Mientras tanto el motor ya deja provisional la jornada con un marcaje fuera de secuencia (RN-030), así que sus horas no se presentan como firmes. **Movida a BLK-F1-018 parte 18e** (§7 de [su nota](blk-f1-018-senales-de-riesgo-y-revision.md)), con la aprobación del dueño de avanzar 18a–18e (7-dic-2026).
> 6. **17f — hecho diario (04 §2.2, §2.7)**, en tres partes:
>    - **17f-1** (§10): el esquema `rep` con `rep.DailyEmployeeFact` y las medidas del núcleo.
>    - **17f-2** (§11): el día de asistencia de cada fecha en un contrato de consulta de Attendance (la estructura, el calendario y las jornadas de la fecha, también cuando no tiene jornadas, porque Reporting no consume los contratos de Scheduling, 05 §3.4) y el consumidor de `WorkdayRecalculatedV1` en Reporting, que reescribe la fila con `FactVersion + 1` o la borra si la fecha ya no tiene relación laboral vigente.
>    - **17f-3** (§12): el barrido nocturno por tenant (02:00 hora del tenant) que reconcilia `d−7..d` y crea las filas densas de los días sin jornadas, con la métrica de discrepancias (04 §2.7 paso 6).
> 7. **17g — cierre** (§16): la prueba de RF-MAR-010 CA2 con los módulos reales, de los marcajes al reporte de horas (REP-010) y a la matriz (REP-004), la revisión de la trazabilidad del bloque y lo que queda pendiente.
>
> Fuera del bloque (10 BLK-F1-017 y BLK-F1-016): retardos (BLK-F2-005), extra y semana (BLK-F2-011), ausencias y faltas (BLK-F2-010), correcciones (BLK-F1-019, aquí solo se lee su efecto cuando exista), cierre de periodo y ajustes extemporáneos (RN-224), y las columnas completas del hecho (BLK-F3-003). La sincronización offline es de BLK-F1-013, saltado con BLK-F1-011; por eso la parte offline de RF-MAR-008 CA1 se prueba solo en Attendance, con marcajes que llegan tarde al recálculo, y no con el endpoint `/sync/punches`: el extremo a extremo queda pendiente (§16).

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
- **El tipo de pausa es el original, y solo se publica si el tipo vigente es `BreakStart`.** Una corrección de BLK-F1-019 que cambie un `BreakStart` a otro tipo deja el marcaje sin tipo de pausa, así que el motor nunca lo toma como pausa (RN-026; MINOR de [Eduard0corona/ChecadorDigital#233](https://github.com/Eduard0corona/ChecadorDigital/pull/233), en 17a-3). Una corrección que cambie el tipo de pausa tendrá que llegar a `PunchView`; hoy esa vista no tiene la columna (06 ENT-PunchView tampoco).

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

## 3. Entradas del motor desde los otros módulos (parte 17a-3)

| Qué | Dónde | Cómo |
|---|---|---|
| Políticas de la jornada | `Organization.Contracts/WorkdayPolicies.cs`, `IOrganizationQueries.GetWorkdayPoliciesAsync` | Las siete claves `Attendance.*` que lee el motor (RN-004, RN-005, RN-023, RN-026, RN-027). Cada una se resuelve por RN-220 en los niveles donde está el trabajador en la fecha de la jornada (`PolicyPlacements.LoadAsync`) o toma el valor por omisión de 03 §12.3 (`WorkdayPolicyValues`). Es nula si el trabajador no está colocado ese día, la misma condición con la que `GetDayContext` no da contexto. |
| Tope diario de menores | `LegalParameterKeys.MinorsUnder16DailyMaxHours` | Nombre de la clave `minors_u16_daily_max_hours` que ya siembra `LFT-2026-05`; el valor sale del catálogo. |
| Lectura de las entradas | `Attendance/Workdays/WorkdayInputsReader.cs`, registrada en `AddAttendanceModule` | Para (trabajador, `d`): las políticas de `d`, los contextos de `d−2..d+2` (Scheduling, con las pausas de 17a-1), los marcajes vigentes de `d−1..d+1` (TimeTracking, 17a-2) y los valores legales de `d` (`ILegalParameters`). Arma `WorkdayInputs` y `WorkdayRuleSet`. Devuelve nulo si no hay políticas o contexto de `d` o, desde 17c-1, si el trabajador no tiene relación laboral y adscripción en `d`. Solo lee: el recálculo (17c) calcula y guarda. |
| Referencias | `Jornada.Modules.Attendance.csproj` | Organization.Contracts y Platform.Contracts, que 05 §3.4 ya permite a Attendance (`ContractWhitelist`). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Se leen los marcajes de `d−1..d+1` (la ventana de RN-024), cada extremo en la zona de su día.** (Desde BLK-F1-019 parte 19e-3 se leen los de `d−2..d+2` con el calendario de `d−3..d+3`, para ver entera la jornada que una corrección movió de fecha; ver `blk-f1-019-correcciones.md` §8.) Si un cambio de zona hace que dos días se traslapen, el intervalo se recorta para que todo marcaje leído caiga en `d−1..d+1` y para que el calendario `d−2..d+2` cubra el día anterior y el siguiente de cada uno (RN-004). El recálculo (17c) guarda solo las jornadas con `WorkdayDate = d`.
- `SUPUESTO:` **Todo el cálculo usa los valores de la fecha `d` (RN-222)**, aunque haya marcajes de `d−1` o `d+1` que formen otras jornadas. Esas jornadas se calculan con sus propios valores cuando les toca su turno en la cola.
- `SUPUESTO:` **Un día en que el trabajador no está colocado (antes del alta o después de la baja) solo bordea.** Toma la zona del día más cercano a `d`, sin horario y como `NonWorkingDay`. Nunca se guarda una jornada de ese día.
- `SUPUESTO:` **Hasta que existan sus bloques:**
  - nadie es menor de 16 (BLK-F2-003);
  - nadie está exento (RN-241: sujeto por omisión; las exenciones del tenant aún no se guardan);
  - nadie tiene convenio aceptado (BLK-F1-020), así que toda jornada lleva `NoAgreement` (RN-168). Desde BLK-F1-020 parte 20h, la jornada lee las aceptaciones de Compliance (`blk-f1-020-convenio-y-aviso.md` §10);
  - no hay tiempo extra preautorizado (BLK-F2-011).
- `SUPUESTO:` **Sin tope diario de la empresa (`CompanyDailyMax` nulo).** 03 §12.3 no tiene una clave para el valor menor de nivel M de RN-046.
- **Cinco consultas de contexto por fecha.** Cada `GetDayContext` vuelve a leer la colocación del trabajador. Basta para un trabajador y un día; si la cola de 17c lo necesita, un contrato por rango de fechas lo agrupará.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-220, RN-222 (cada política del nivel más específico en la fecha, o la de omisión; nada si el trabajador no está colocado o es de otro tenant) | `WorkdayPolicyValuesTests` (4); `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_come_from_the_most_specific_level_on_its_date_…` (integración, en CI) |
| RN-222 (valores legales de la fecha de la jornada) | `WorkdayInputsReaderTests.RN_222_the_values_are_the_policies_of_the_worker_and_the_legal_values_in_force_on_the_date` |
| RN-024, RN-004 (días `d−2..d+2`, marcajes `d−1..d+1`, cambio de zona) | `RN_024_the_days_go_from_d_minus_2_to_d_plus_2_…`, `A_change_of_zone_between_two_days_narrows_the_punches_read_…` |
| RN-026 (tipos de pausa del horario y del marcaje) | `RN_026_each_type_of_break_of_the_schedule_and_of_a_punch_is_the_kind_of_the_same_name_in_the_engine` (5 casos) |
| Días sin colocación y trabajador no colocado en `d` | `A_day_on_which_the_worker_is_not_placed_only_borders_the_others_…`, `A_worker_who_is_not_placed_on_the_date_has_no_workday_to_calculate` |
| Catálogo sin un valor de la fecha | `A_legal_value_missing_on_the_date_stops_the_reading` |
| RN-026 (el tipo de pausa solo con un `BreakStart` vigente; MINOR de [Eduard0corona/ChecadorDigital#233](https://github.com/Eduard0corona/ChecadorDigital/pull/233)) | `TimeTrackingQueriesTests.The_punches_of_a_worker_come_with_their_values_in_force_…` (integración, en CI) |
| RF-MAR-008 (el motor calcula la jornada con lo leído) | `RF_MAR_008_the_engine_calculates_the_workday_of_the_first_day_of_a_worker_with_what_was_read` |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 297 (12 nuevas).
- `Jornada.Modules.Organization.Tests`: 529 (4 nuevas).
- `Jornada.Modules.TimeTracking.Tests`: 268 (los *fakes* de `IOrganizationQueries` suman el método nuevo).
- `Jornada.IntegrationTests`: `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_…` (1 nueva) y una aserción nueva en `TimeTrackingQueriesTests`; corren en CI.

### Cambios a docs propuestos

- **07 (contratos entre módulos) / 05 §3.4:** listar `IOrganizationQueries.GetWorkdayPolicies` como la consulta síncrona con la que Attendance lee las políticas de la jornada.
- **03 §12.3:** si la empresa puede fijar un tope diario menor que el legal (RN-046, nivel M), agregar su clave.
- **10 BLK-F1-017:** mencionar que el recálculo de `d` lee los marcajes de `d−1..d+1` y el calendario de `d−2..d+2`.

### Rollback

Revertir el PR. Nadie llama todavía al lector (lo usará el recálculo de 17c); no hay migraciones ni datos.

## 4. Esquema `att` (parte 17b)

| Qué | Dónde | Cómo |
|---|---|---|
| Contexto del esquema | `Attendance/Persistence/AttendanceDbContext.cs`, registrado en `AddAttendanceModule` con `AddTenantDbContext` | El filtro de tenant y la RLS de `TenantDbContext`, como los demás módulos. `AttendanceModule.MigrateAsync` aplica sus migraciones con el historial en `att.__EFMigrationsHistory`. |
| `att.WorkdayRecord` | `Persistence/WorkdayRecord.cs` | Todas las columnas de 06 ENT-WorkdayRecord. PK agrupada `(TenantId, EmployeeId, WorkdayDate, Ordinal)` e índice `(TenantId, WorkdayDate) INCLUDE (EmployeeId, WorkSiteId, IsOpen, IsIncomplete, LateMinutes)` del tablero del día. Los valores de texto se comprueban contra los enumerados de los contratos (`DayKind`, `DayMode`, `WorkdayType`) con intercalación binaria. |
| `att.RecalcQueue` | `Persistence/RecalcQueueEntry.cs` | PK agrupada `(TenantId, EmployeeId, WorkdayDate)`: los cambios de un trabajador y una fecha se juntan en una fila (05 §11.2). Índice `(TenantId, EnqueuedAtUtc) INCLUDE (LockedUntilUtc)` para tomar lotes por tenant. |
| `att.MissingPunch` | `Persistence/MissingPunchRecord.cs` | Id determinista (lo calcula 17d), bloque `[C]`, `MissingType` con los tipos de `PunchTypeCode` y `Status` vc(20) `Open`/`ResolvedByPunch`/`ResolvedByCorrection` (`Open` por omisión). Índice filtrado `(TenantId, Status, DetectedAtUtc) WHERE Status = 'Open'`. |
| Clases y permisos | `db/security/table-classes.json` | Las tres tablas son `Projection` (06 §5.1, "`att.*` restantes"): DML completo para `jornada_app_role`. La RLS las cubre sola por su columna `TenantId` (`010_rls.sql`). |
| Migrador | `Jornada.DbMigrator/AttendanceSchemaMigration.cs` (orden 70) | Después de `time` y antes de `integ`, como pide 06 §9.1. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La tabla tiene desde ahora todas las columnas de 06, aunque el motor de BLK-F1-016 no calcula todas.** Los minutos de retardo, salida anticipada y permisos (BLK-F2-005), de ausencia (BLK-F2-010) y los ordinarios, excedentes, de emergencia, de descanso y de festivo (BLK-F2-011) valen 0 por omisión hasta que llegue su bloque. Así esos bloques no necesitan otra migración para la misma tabla.
- `SUPUESTO:` **Además de lo que lista 06, la tabla comprueba invariantes del motor.** Ningún minuto es negativo. `EffectiveMinutes ≤ GrossMinutes` (RN-026). Los minutos provisionales y disputados son parte de `W_d` (RN-030, RN-162). Una jornada abierta tiene entrada (RN-005). Solo un festivo tiene a alguien designado para trabajarlo (art. 75, RN-041). Los JSON son válidos. `Ordinal`, `CalculationVersion` y `Revision` empiezan en 1. El motor ya cumple todo esto: `W_d` sale de los tramos y cada parte provisional o disputada es su intersección con `W_d`.
- `SUPUESTO:` **`att.MissingPunch.Status` es vc(20), no vc(16) como dice 06.** 06 lista `ResolvedByCorrection` entre sus valores, y ese valor tiene 20 caracteres: con vc(16) no cabe. La columna toma la longitud del valor más largo.
- **`att.RecalcQueue` lleva solo las columnas que lista 06**, sin `RowVersion`. Para no borrar una fecha que se volvió a encolar mientras se procesaba, el recálculo (17c) comparará `EnqueuedAtUtc` al borrar.
- **Sin llaves foráneas a otros esquemas** (al trabajador, la razón social, el centro o el horario), igual que `sched` y `time`. Cada módulo es dueño de su esquema (05 §3.4).
- **Sin índice por trabajador y fecha en `att.MissingPunch`.** 06 no lo pide; si la resolución de faltantes (17d) lo necesita, lo agrega en su migración.
- **El API no aplica todavía la migración de `att` en las pruebas** (`ApiServer`): ningún endpoint ni consumidor lo usa. 17c la agrega con el consumidor.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 06 ENT-WorkdayRecord, RN-031, RN-026, RN-030, RN-162, RN-005 (valores, banderas y minutos de una jornada) | `AttendanceSchemaTests.RN_031_a_workday_keeps_the_values_of_its_domain_its_flags_and_its_minutes` (integración, en CI) |
| 06 ENT-RecalcQueue, ENT-MissingPunch, RN-223, RN-025 (una fila por trabajador y fecha; tipo y estado del faltante) | `RN_223_the_queue_coalesces_a_worker_and_a_date_and_a_missing_punch_keeps_its_type_and_its_status` (integración, en CI) |
| SEC-002, 06 §4.1 (aislamiento por tenant de las tres tablas) | `SEC_002_the_workdays_the_queue_and_the_missing_punches_of_a_tenant_are_invisible_and_closed_to_another` (integración, en CI) |
| SEC-005, 06 §5.1, TST-046 (proyecciones con DML completo) | `SEC_005_the_application_rebuilds_the_projections_of_att_with_full_DML` (integración, en CI) |
| 06 §9.1 (orden del migrador) | `OidcClientRegistrationTests.The_migrator_registers_the_clients_right_after_the_identity_schema` |
| Modelo igual a su migración | `MigrationsModelTests` (cubre `AttendanceDesignTimeFactory`) |

### Pruebas

- `Jornada.IntegrationTests`: `AttendanceSchemaTests` (4 nuevas). Además se actualizan `MigrationsModelTests` y el orden del migrador. Corren en CI.
- `dotnet ef migrations has-pending-model-changes` para `AttendanceDbContext`: sin cambios pendientes.
- `Jornada.ArchitectureTests` 221 y `Jornada.Modules.Attendance.Tests` 297 sin cambios.

### Cambios a docs propuestos

- **06 §3.7 ENT-WorkdayRecord:** listar las comprobaciones que agrega esta parte, o decir que son del motor.
- **06 §3.7 ENT-MissingPunch:** `Status` vc(20) (o un nombre de valor más corto que `ResolvedByCorrection`), porque vc(16) no cabe con ese valor.
- **06 §3.7 ENT-RecalcQueue:** aclarar si lleva `RowVersion`. El encabezado de §3.7 dice que toda tabla de `att` que no es AO lo tiene, pero la lista de columnas de la cola no lo incluye.

### Rollback

Revertir el PR. Las tablas nuevas están vacías y nadie las escribe todavía (17c es el primero); por expand/contract (06 §9.1) la migración no se deshace, y una versión anterior del código simplemente las ignora.

## 5. Recálculo de una fecha (parte 17c-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Comando del recálculo | `Attendance/Workdays/RecalculateWorkday.cs` (`RecalculateWorkdayCommand`, interno) | Para (trabajador, `d`, razón): lee las filas guardadas de `d`, arma las entradas (17a-3), calcula con el motor y conserva solo las jornadas con `WorkdayDate = d`, fila por fila de `Ordinal`. Una fila cuyos valores no cambian no se escribe, una nueva se agrega y una que la fecha ya no tiene se borra. Si algo cambió, toda fila de la fecha toma la siguiente revisión, la razón y el instante, y `WorkdayRecalculatedV1` sale con el commit (outbox). Si nada cambió, no escribe ni publica (RN-223). Corre en la tubería de comandos (transacción, auditoría a log y métricas); la cola de 17c-2 lo enviará. |
| Llenado de la fila | `Workdays/WorkdayRecords.cs` | Las columnas que calcula el motor: dimensiones, zona de referencia, modalidad, tipo de día y de jornada, instantes esperados y reales, `ScheduledMinutes` y los siete minutos del motor, las banderas de RN-031 salvo `IsPostClose`, `SegmentsJson` (tramos, pausas tomadas y deducidas, alertas, anomalías y marcajes), `CalendarSplitJson`, `PolicyVersionsJson`, `RuleSetVersion` y `CalculationVersion` = 1. No toca la llave, la revisión ni las columnas de los bloques que vienen. |
| Dimensiones | `Organization.Contracts/EmployeePlacements.cs`, `WorkdayInputsReader` | La razón social de la relación laboral, y el centro y el departamento de la adscripción, vigentes en `d`. `AdscriptionPeriod.DepartmentId` es nuevo (opcional). |
| Evento | `Attendance.Contracts/IntegrationEvents/WorkdayRecalculatedV1.cs` | `employeeId`, `workdayDate`, `revision` y `flags` (07 §5.2). `flags` es el OR de las banderas de las jornadas de la fecha (`WorkdayStates`, con los valores de `WorkdayFlags` del motor). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La revisión es una para toda la fecha** (06 la guarda en cada fila). Crece con cada cambio mientras la fecha tiene jornadas y vuelve a 1 cuando una fecha que quedó sin jornadas las tiene otra vez, porque ninguna fila guarda la última. El evento lleva 0 cuando la fecha quedó sin jornadas. Quien consume el evento vuelve a leer la fecha, así que ni el número ni el orden de los eventos deciden nada; tampoco se guarda historial por recálculo (06 `SUPUESTO S-06`).
- `SUPUESTO:` **`CalendarSplitJson` se calcula ya**: los minutos efectivos por fecha local de la zona de referencia, partidos en cada medianoche (RN-049). Las columnas de domingo, descanso y festivo de RN-049 (`IsSundayWork`, `RestDayWorkMinutes`, `HolidayWorkMinutes`) son de un bloque posterior y quedan en 0.
- `SUPUESTO:` **`PolicyVersionsJson` guarda los valores usados, no solo sus versiones.** Lleva las siete políticas `Attendance.*` con su clave completa y, por cada valor legal, su clave, su `ParameterId`, su conjunto y su valor. `RuleSetVersion` son los primeros 32 caracteres hexadecimales del SHA-256 de ese JSON, así que dos cálculos con los mismos valores tienen la misma versión.
- `SUPUESTO:` **`PayPeriodId`, `AgreementVersionId` y `LateArrivalNoticeId` quedan nulos e `IsPostClose` en falso hasta sus bloques**: periodos y cierre (RN-224), convenios (BLK-F1-020) y avisos de retardo (BLK-F2-005).
- `SUPUESTO:` **La razón (`LastRecalcReason`) es un código de 1 a 48 letras o dígitos ASCII.** 17c-2 usará el nombre del cambio que encoló la fecha (`WorkdayInputsChange`).
- **Un cambio se detecta con el seguimiento de EF después de llenar la fila:** si ningún valor cambió, la fila queda `Unchanged` y no se escribe. Por eso los instantes se truncan al milisegundo, como `datetime2(3)`, y los JSON son deterministas (orden fijo, `Utf8JsonWriter`).
- **Dos recálculos de la misma fecha a la vez chocan** en la llave o en `RowVersion`. El que pierde lanza y quien lo envió lo reintenta (Hangfire en 17c-2).
- **La prueba de integración usa dobles de los cuatro contratos** (Scheduling, TimeTracking, Organization y el catálogo). La prueba con los módulos reales, de un marcaje hasta su jornada, queda para 17d (§6).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-223, 05 §11.2 (idempotente, siguiente revisión, fecha sin jornadas, evento con el commit) | `RecalculateWorkdayTests.RN_223_a_date_is_written_and_published_only_when_its_workdays_change` (integración, en CI) |
| SEC-002 (cada tenant recalcula solo sus filas) | `RecalculateWorkdayTests.SEC_002_the_recalculation_of_a_tenant_neither_sees_nor_touches_the_workdays_of_another` (integración, en CI) |
| Razón del recálculo | `RecalculateWorkdayTests.A_reason_that_is_not_a_code_of_its_column_is_rejected_and_nothing_is_written` (4 casos, integración, en CI) |
| RN-031, 06 ENT-WorkdayRecord (valores de la fila y banderas del evento) | `WorkdayRecordsTests.RN_031_a_row_keeps_the_values_the_engine_calculated_and_the_structure_of_the_worker`, `RN_031_the_flags_of_a_row_are_those_of_the_event`, `An_instant_is_kept_to_the_millisecond` |
| RN-025, RN-026 (anomalías, pausas deducidas y alertas en `SegmentsJson`) | `WorkdayRecordsTests.RN_025_RN_026_the_segments_keep_the_anomalies_the_breaks_deducted_and_their_alerts` |
| RN-049 (reparto por fecha local, con cambio de horario) | `WorkdayRecordsTests.RN_049_the_effective_time_is_split_by_local_date_of_the_reference_zone` |
| RN-222 (valores usados y su versión) | `WorkdayRecordsTests.RN_222_the_row_keeps_the_values_it_used_and_their_version`, `WorkdayInputsReaderTests.RN_222_the_values_are_the_policies_of_the_worker_and_the_legal_values_in_force_on_the_date` |
| RN-223 (llenar no toca la llave, la revisión ni las columnas futuras) | `WorkdayRecordsTests.RN_223_filling_a_row_leaves_its_key_its_revision_and_the_columns_of_the_blocks_to_come` |
| Dimensiones vigentes en la fecha | `WorkdayInputsReaderTests.The_dimensions_of_the_workday_are_the_employer_the_work_site_and_the_department_in_force_on_the_date`, `A_worker_who_is_not_placed_on_the_date_has_no_workday_to_calculate` |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 305 (8 nuevas). `Jornada.Modules.Organization.Tests` 529, `Jornada.Modules.TimeTracking.Tests` 268 y `Jornada.ArchitectureTests` 221 sin cambios.
- `Jornada.IntegrationTests`: `RecalculateWorkdayTests` (3 pruebas, 6 casos). Corren en CI y también pasaron en local.
- MINOR de la revisión de [Eduard0corona/ChecadorDigital#235](https://github.com/Eduard0corona/ChecadorDigital/pull/235): `AttendanceSchemaTests.SEC_002_…` prueba ahora, para cada tabla de `att`, que un `UPDATE` o `DELETE` desde el tenant B afecta 0 filas de A y que mover una fila de A a B da 33504 (bloqueo después de actualizar), como `TenantIsolationTests` con `time.PunchView` y `time.EmployeePunchState`.
- `dotnet ef migrations has-pending-model-changes` para `AttendanceDbContext`: sin cambios pendientes.

### Cambios a docs propuestos

- **07 §5.2 `WorkdayRecalculatedV1`:** decir qué `revision` lleva una fecha que quedó sin jornadas (aquí 0) y que `flags` junta las banderas de todas las jornadas de la fecha.
- **06 §3.7 ENT-WorkdayRecord:** fijar el formato de `PolicyVersionsJson` y cómo se obtiene `RuleSetVersion` (aquí, del hash de ese JSON), y decir si `Revision` es por fecha o por fila.

### Rollback

Revertir el PR. Nadie envía todavía el comando (lo hará la cola de 17c-2) y no hay migraciones. `AdscriptionPeriod.DepartmentId` es un parámetro opcional nuevo del contrato.

## 6. Cola de recálculo (parte 17c-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Consumidor | `Attendance/Workdays/WorkdayInputsChangedConsumer.cs` | Por cada `WorkdayInputsChangedV1` deja una fila de `att.RecalcQueue` por fecha de `From` a `To` (ambas incluidas, a lo más 366), más un día de cada lado desde BLK-F1-019 parte 19e-3 (`RecalcQueuePolicy.Queued`). Una fecha que ya estaba se vuelve a encolar: toma la razón, un `EnqueuedAtUtc` siempre posterior al que tenía (un milisegundo más si cae en el mismo) y sus intentos en 0. Si entró una fecha nueva, o volvió una que había agotado sus intentos, encola un `RecalculateWorkdaysJob` del tenant **después del commit** de la entrega (`TryDeferToOuterTransaction`), así el job nunca corre antes que sus filas. Si no, no encola nada. |
| Job | `Workdays/RecalculateWorkdaysJob.cs` | Cola `recalc`, con su tenant como argumento (`TenantJobFilter`). Toma lotes de 50 fechas, las más viejas primero, que nadie tiene (`UPDLOCK, READPAST`): cada una queda arrendada 2 min y cuenta un intento. Cada fecha se recalcula con el comando de 17c-1 en su propio scope y transacción. Si terminó, se borra, salvo que la hayan vuelto a encolar mientras tanto (cambió su `EnqueuedAtUtc`): entonces se libera y el mismo job la vuelve a tomar. Termina cuando ya no encuentra fechas que tomar. |
| Espera de una fecha que falla | `Workdays/RecalcQueuePolicy.cs` | Una fecha que falla (excepción o comando rechazado) espera 1 min, luego el doble cada vez, hasta 1 h. El job programa otro del tenant para la espera más próxima. A los 10 intentos se libera y queda esperando un cambio de sus entradas, que le devuelve los intentos y encola un job. |
| Corte | `RecalculateWorkdaysJob` | Si el job se corta (el worker se detiene o falla SQL), libera las fechas del lote que no terminó y programa las esperas que ya calculó, así la siguiente corrida las toma sin esperar el arriendo. Sus reintentos de Hangfire son los globales (10, ninguno sin tenant), pero el primero espera 3 min, más que el arriendo. |
| Registro | `AttendanceModule.AddAttendanceWorker`, `Jornada.Worker/WorkerHost.cs` | Solo el worker: el consumidor, el job y su cliente de Hangfire. La API no tiene acceso al esquema `hangfire` (SEC-004). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La deduplicación de 06 ENT-RecalcQueue es la de la fila**: el job se encola solo cuando entra una fecha, no con cada cambio. El cambio de una fecha que ya está en la cola lo toma el job que se encoló con ella, el que la tiene (porque ve que cambió) o el que se programó para su espera.
- `SUPUESTO:` **Si encolar falla después del commit** (Hangfire no responde), las filas esperan a la siguiente fecha del tenant que entre a la cola, cuyo job toma todas. Lanzar la excepción no serviría: la entrega ya quedó marcada en el inbox y su reintento se saltaría. Lo mismo vale para una fecha cuya espera no se pudo programar.
- **Propuesta para 17d:** `MissingPunchDetectionJob` corre cada 5 min por tenant (05 §9.2). Si la cola del tenant tiene fechas que se pueden tomar, puede encolar también un `RecalculateWorkdaysJob`. Sería la red de seguridad de los dos casos anteriores.
- `SUPUESTO:` **Arriendo de 2 min, lotes de 50, 10 intentos y espera de 1 min a 1 h** (`RecalcQueuePolicy`). 05 §11.2 no fija valores.
- `SUPUESTO:` **Un cambio de más de 366 fechas o con el rango al revés es un evento malformado**: el consumidor lanza y la entrega se reintenta hasta quedar como veneno (05 §9.1), en lugar de encolar un rango sin tope.
- **Las fechas de un lote se recalculan en serie.** Varios jobs del mismo tenant se reparten la cola sin tomar la misma fecha.
- **La prueba con los módulos reales** (un marcaje de `RecordPunch` que termina en su jornada) queda para 17d: necesita sembrar organización, horario y trabajador en cuatro esquemas, igual que el job de faltantes. Aquí los cuatro contratos son dobles (`WorkdayWorld`, que ahora también da el `TimeProvider` con que el outbox reclama sus mensajes).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 05 §11.2, 06 ENT-RecalcQueue (una fila por trabajador y fecha, encolar tras el commit, deduplicación) | `RecalcQueueTests.RN_223_a_change_queues_each_of_its_dates_once_and_enqueues_a_job_of_its_tenant_after_its_commit_only_when_a_date_enters` (integración) |
| RN-223 (el job recalcula todas las fechas y vacía la cola) | `RecalcQueueTests.RN_223_the_job_recalculates_every_queued_date_of_its_tenant_and_empties_its_queue` |
| Fecha reencolada mientras se recalcula | `RecalcQueueTests.A_date_queued_again_while_it_is_recalculated_is_kept_and_taken_again` |
| Espera, agotamiento y regreso con un cambio | `RecalcQueueTests.A_date_that_fails_waits_longer_each_time_and_after_its_last_attempt_waits_for_a_change_of_its_inputs`, `A_date_whose_recalculation_is_rejected_waits_like_one_that_fails`; `RecalcQueuePolicyTests` (unitarias) |
| Corte del job | `RecalcQueueTests.A_run_cut_off_frees_the_dates_it_did_not_finish_so_the_next_run_takes_them_at_once`; `RecalcQueuePolicyTests.A_job_that_failed_is_retried_only_once_the_dates_its_batch_held_are_free` |
| SEC-002 (la cola de un tenant no la ve ni la toma el job de otro) | `RecalcQueueTests.SEC_002_the_queue_of_a_tenant_is_neither_seen_nor_taken_by_the_job_of_another` |
| 05 §9.2, TST-051 (cola `recalc`, tenant del argumento, en el worker) | `RecalcQueueTests.The_worker_runs_the_job_on_hangfire_in_the_queue_recalc_inside_the_tenant_of_its_argument` |
| SEC-047 (sin datos personales en los logs) | `RealSolutionTests.SEC_047_R8_…`: los cuatro parámetros nuevos (tipo de excepción y código de error) quedan en `ReviewedLogParameters` |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 312 (7 nuevas). `Jornada.ArchitectureTests`: 221.
- `Jornada.IntegrationTests`: `RecalcQueueTests` (8 nuevas) y `RecalculateWorkdayTests`, en local con SQL Server 2022 y en CI.
- Sin migraciones: la tabla es de 17b.

### Cambios a docs propuestos

- **06 §3.7 ENT-RecalcQueue:** decir qué significa "con deduplicación" (aquí, se encola un job solo cuando entra una fecha), qué pasa con una fecha que agota `Attempts` y si `LockedUntilUtc` también sirve de espera entre intentos.
- **05 §9.2:** valores del arriendo, del lote, de los intentos y de la espera de `RecalculateWorkdaysJob`, y si sus reintentos de Hangfire deben esperar más que el arriendo.

### Rollback

Revertir el PR. Sin migraciones. Las filas que hayan quedado en `att.RecalcQueue` no las toma nadie y se pueden borrar: son una proyección, y otro recálculo las vuelve a generar.

## 7. Faltantes desde el recálculo (parte 17d-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Faltantes de una fecha | `Attendance/Workdays/MissingPunches.cs` | Cada recálculo (17c-1) pone `att.MissingPunch` de la fecha de acuerdo con las anomalías `MissingPunch` de sus jornadas. El motor ya deja fuera la salida (y el fin de pausa) de una jornada que sigue abierta (RN-005) y todo faltante de una exenta (RN-241), así que cada anomalía que queda está en pie. |
| Alta y reapertura | `MissingPunches.Reconcile` | Un faltante sin fila abre una (`Open`, detectado en el instante del recálculo) y publica `MissingPunchDetectedV1`. Uno cuya fila estaba resuelta la vuelve a abrir (detectado ahora, sin escalamiento) y publica el evento otra vez: el marcaje que lo cubría ya no cuenta. Una fila abierta que sigue en pie no se escribe ni se publica de nuevo. |
| Resolución | `MissingPunches.Filled` | Una fila abierta cuyo faltante ya no está en pie queda `ResolvedByPunch` solo si un marcaje lo llenó de verdad: la entrada de la que habla empieza un tramo que ya tiene su salida, el inicio de pausa empieza una pausa que ya tiene su fin (su `BreakEnd` o la salida que la cerró, RN-022 `ClosedByClockOut`), o la salida sin entrada cierra un tramo. Lo llenó un marcaje tardío que se sincronizó, o uno de corrección. Una fila resuelta se queda como está. |
| Traslado | `MissingPunches.MovedTo` | Si no se llenó, pero un marcaje anterior que llegó tarde tomó el lugar del suyo (RN-022 deja el suyo fuera de secuencia) y esa jornada sigue sin el mismo tipo de marcaje, ahora sobre el otro, la fila pasa a él. Es el mismo faltante: la fila nueva conserva cuándo se detectó y escaló, y el evento no sale otra vez. Pasa con una entrada en línea sin salida cuando se sincroniza una entrada *offline* anterior, y con una salida sin entrada cuando llega otra salida anterior dentro de `duplicate_window_seconds`. |
| Borrado | `MissingPunches.Reconcile` | Cualquier otra fila abierta que ya no está en pie se borra: su marcaje salió de la fecha (otra fecha lo tomó o ya no cuenta), su jornada volvió a estar abierta, o la fecha pasó a ser exenta (RN-241). No falta nada ni se resolvió nada. |
| Identificador | `Workdays/MissingPunchIds.cs` | UUIDv5 (RFC 9562 §5.5) de `TenantId\|EmployeeId\|WorkdayDate\|MissingType\|RelatedPunchId`, la misma forma que 06 da a `att.Incident`. La fila no guarda su marcaje: para saber si sigue en la fecha se calcula el identificador con cada marcaje de las jornadas cerradas. |
| Evento | `Attendance.Contracts/IntegrationEvents/MissingPunchDetectedV1.cs` | `employeeId`, `workdayDate`, `id` y `kind` (07 §5.2). `kind` es `MissingPunchKind`, con los números de los tipos de marcaje. Lo consumirá Notifications ("No registraste tu salida de hoy" con el botón de corrección); hoy nadie lo consume. |
| Filas fuera de línea | `RecalculateWorkdayHandler` | Si las jornadas no cambiaron pero sus faltantes no estaban al día (jornadas calculadas antes de esta parte, o filas borradas a mano), se guardan solo los faltantes: sin otra revisión ni `WorkdayRecalculatedV1`. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El identificador toma el marcaje del que habla la anomalía** (la entrada del tramo abierto, el inicio de la pausa abierta, la salida sin entrada) y no el `Ordinal` de la jornada, como hace 06 con `att.Incident`. Una jornada puede tener más de una salida sin entrada, y un marcaje que llega tarde puede mover los ordinales de una fecha sin que cambie el faltante.
- `SUPUESTO:` **Hasta BLK-F1-019 toda resolución es `ResolvedByPunch`.** Ese bloque distingue el marcaje de una corrección (canal `Correction`) y deja `ResolvedByCorrection`. También decide qué deja una invalidación que vacía un faltante (hoy la fila se borra). **Resuelto en BLK-F1-019 (parte 19j, §15 de su nota):** el faltante que llena un marcaje corregido queda `ResolvedByCorrection`, y el que una corrección vacía sigue sin fila, con su propio `SUPUESTO:`.
- `SUPUESTO:` **Una fila abierta cuyo faltante desaparece sin que un marcaje lo llene se borra**, en lugar de quedar con un estado que 06 no tiene. Pasa cuando su marcaje sale de la fecha, cuando su jornada vuelve a estar abierta y cuando la fecha pasa a ser exenta (RN-241). Si el faltante vuelve, es otra detección: otro instante y otro evento.
- `SUPUESTO:` **Un faltante cuyo marcaje desplaza un marcaje anterior que llegó tarde se traslada**, en lugar de resolverse o borrarse. El identificador nombra el marcaje (supuesto anterior), y un marcaje tardío anterior sí lo cambia: la entrada *offline* de las 08:00 que se sincroniza después de que faltó la salida de la entrada en línea de las 08:05. La salida sigue faltando: la fila nueva conserva la detección y el escalamiento, y `MissingPunchDetectedV1` no vuelve a salir. Solo se traslada a un faltante del mismo tipo en la misma jornada, y solo a uno que no tenía fila.
- **El instante de la detección es el del recálculo.** Con el job de 17d-2 (cada 5 min) la salida que falta se detecta a lo más unos minutos después del límite. Un recálculo de una fecha vieja (un marcaje que se sincroniza días después) la detecta en ese momento, y el plazo de escalamiento empieza ahí.
- **La regla (d) de RN-025** (día programado sin marcajes) no es un `MissingPunch`: es candidato a falta (RN-124, BLK-F2-010).
- `MissingPunchKind` incluye `BreakStart` porque la columna acepta los cuatro tipos, aunque el emparejamiento de BLK-F1-016 nunca lo reporta: un fin de pausa suelto queda fuera de secuencia (RN-022).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-025 a (salida faltante desde el límite de RN-005), RF-MAR-010 CA1 (la parte de Attendance) | `MissingPunchTests.RN_025_a_workday_lacks_its_exit_from_its_deadline_a_late_exit_resolves_it_and_an_exit_that_no_longer_counts_opens_it_again` (integración); `MissingPunchesTests.RN_025_a_workday_still_open_lacks_nothing_…` (unitaria) |
| RN-025 b y c (fin de pausa, entrada) | `MissingPunchTests.RN_025_b_and_c_…`; `MissingPunchesTests.RN_025_c_an_exit_without_its_entry_lacks_its_entry_at_once_and_an_exempt_workday_lacks_nothing` |
| RN-025 "se resuelve solo por corrección `AddPunch` aceptada o por marcaje tardío sincronizado" | `MissingPunchesTests.RN_025_a_missing_exit_is_filled_only_when_its_entry_starts_a_segment_that_has_its_exit` (también la entrada anterior que llega tarde y la fecha exenta), `RN_025_b_a_missing_end_of_break_is_filled_by_its_end_or_by_the_exit_that_closed_it`, `RN_025_an_exit_without_its_entry_is_filled_by_an_entry_that_synced_late`; `MissingPunchTests.RN_025_an_open_row_whose_punch_left_the_date_…` |
| RN-022, RN-024 (un marcaje anterior que llega tarde toma el lugar del suyo: el faltante se traslada sin otro evento) | `MissingPunchesTests.RN_022_a_missing_punch_moves_to_the_earlier_punch_that_synced_late_and_took_the_place_of_its_own` (entrada y doble salida); `MissingPunchTests.RN_022_an_earlier_entry_that_syncs_late_takes_the_place_of_the_entry_and_the_missing_exit_moves_to_it_without_another_event` (integración) |
| RN-223 (idempotente; faltantes al día sin otra revisión) | `MissingPunchTests.RN_223_the_missing_punches_of_workdays_that_did_not_change_are_brought_in_line_without_another_revision` |
| 06 ENT-MissingPunch (Id determinista) | `MissingPunchesTests.The_identifier_is_the_uuid_version_5_of_rfc_9562`, `The_identifier_of_a_missing_punch_is_fixed_by_…` |
| 07 §5.2 `MissingPunchDetectedV1` | `MissingPunchTests` (el evento en el outbox, una vez por detección) |
| SEC-002 | `MissingPunchTests.SEC_002_the_missing_punches_of_a_tenant_are_neither_seen_nor_touched_by_the_recalculation_of_another` |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 320 (8 nuevas). `Jornada.ArchitectureTests`: 221.
- `Jornada.IntegrationTests`: `MissingPunchTests` (6 nuevas), con `RecalculateWorkdayTests`, `RecalcQueueTests` y `AttendanceSchemaTests`, en local con SQL Server 2022 y en CI.
- Sin migraciones: la tabla es de 17b.

### Cambios a docs propuestos

- **06 §3.7 ENT-MissingPunch:** la fórmula del identificador determinista (aquí, la de `att.Incident` con el marcaje en lugar del `Ordinal`), cuándo un marcaje llenó un faltante, qué pasa con una fila abierta cuyo faltante desaparece sin un marcaje que lo llene, el traslado cuando un marcaje anterior tardío toma el lugar del suyo, y si una fila resuelta puede volver a `Open`.
- **07 §5.2:** los valores de `kind` de `MissingPunchDetectedV1` (los cuatro tipos de marcaje) y que el evento vuelve a salir cuando un faltante resuelto se reabre.

### Rollback

Revertir el PR. Sin migraciones. Las filas de `att.MissingPunch` son una proyección: se pueden borrar, y el siguiente recálculo de cada fecha las vuelve a generar. Los `MissingPunchDetectedV1` que hayan salido no tenían consumidor entonces. (Actualizado en 17g: desde 21e-2, [Eduard0corona/ChecadorDigital#414](https://github.com/Eduard0corona/ChecadorDigital/pull/414), Notifications los consume para el aviso N-14 con el tipo del contrato, así que revertir esta parte exige revertir antes ese consumidor.)

## 8. Detección de jornadas vencidas (parte 17d-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Límite de la jornada abierta | `Domain/Workdays/WorkdayCalculator.cs` (`WorkdayResult.OpenUntil`), `Persistence/WorkdayRecord.cs` (`OpenUntilUtc`) | Mientras una jornada está abierta, el motor da su límite (RN-005: `min(fin programado + missing_clockout_grace_hours, entrada + open_workday_max_hours)`). El recálculo lo guarda al milisegundo en una columna nueva de `att.WorkdayRecord`, nula cuando la jornada no está abierta. Índice filtrado `(TenantId, OpenUntilUtc) WHERE IsOpen = 1`. |
| Job por tenant | `Workdays/MissingPunchDetectionJob.cs` | Cada 5 min, en la cola `default` y dentro del tenant de su argumento (`TenantJobFilter`). Encola en `att.RecalcQueue` cada jornada abierta con `OpenUntilUtc <= ahora` o sin límite que no esté ya en la cola, con la razón `OpenWorkdayExpired`, libre y sin intentos. Lo hace en lotes de 500 hasta que no quede ninguna. El recálculo cierra la jornada: la salida falta (17d-1) y el límite queda nulo, así que el job ya no la encuentra. Nunca crea un marcaje ni estima horas. |
| Fechas ya en la cola | `MissingPunchDetectionJob` | Se dejan como están: conservan sus intentos y su espera. Una fecha que falló no se reintenta antes, y una que agotó sus intentos sigue esperando un cambio de sus entradas (§6). |
| Red de seguridad de la cola | `MissingPunchDetectionJob` | Encola un `RecalculateWorkdaysJob` del tenant si entró alguna fecha o si la cola tiene una que un job pueda tomar ya (el mismo predicado de los lotes). Cubre el job que no se pudo encolar o programar después de su commit (§6, `SUPUESTO` de 17c-2). |
| Reparto por tenant | `Workdays/MissingPunchDetectionFanOut.cs`, `Platform.Contracts/Tenants/ITenantDirectory.cs`, `Platform/Tenants/TenantDirectory.cs` | El job recurrente no tiene tenant (`[PlatformJob]`). Lee de `plat.Tenant` los tenants en operación, solo sus identificadores, y encola un job de detección por cada uno con su `TenantId` como argumento (05 §9.2: "todos los jobs reciben `TenantId` explícito"). |
| Registro | `Workdays/MissingPunchDetectionSchedule.cs`, `AddAttendanceWorker` | Un servicio hospedado del worker registra el recurrente `missing-punch-detection` (`*/5 * * * *`, `Etc/UTC`, cola `default`). Si SQL no responde, el worker arranca igual y lo registra en su siguiente arranque. |
| Reintentos | `[AutomaticRetry(Attempts = 0, OnAttemptsExceeded = Delete)]` | Ni el reparto ni la detección se reintentan: la siguiente corrida, 5 min después, hace lo mismo. Una corrida fallida no se guarda en Hangfire, que la registra en su log. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`OpenUntilUtc` es una columna nueva de `att.WorkdayRecord`** que 06 §3.7 no tiene. Sin ella el job tendría que recalcular cada jornada abierta en cada corrida, o calcular el límite por su cuenta con el horario y las políticas, y duplicar RN-005. La migración solo expande: columna nula sin CHECK, porque el código N−1 la deja nula mientras se despliega.
- `SUPUESTO:` **Los tenants en operación son `Trial`, `Active` y `Grace`.** Uno `Suspended` no se recorre, ni los que se están cerrando (`Cancelled`, `Offboarding`, `Purged`). Cuando un tenant suspendido vuelve a operar, la siguiente corrida encuentra sus jornadas vencidas. PA-12 sigue pendiente (propuesta en 02: los marcajes nuevos se bloquean después de la gracia), y aun resuelta así no dice que se deje de cerrar lo que ya estaba abierto. Caso para el dueño: un trabajador entra a las 08:00 y el tenant pasa a `Suspended` a las 10:00; su jornada sigue "abierta" sin `MissingPunch(ClockOut)` mientras dure la suspensión, aunque `TenantSuspended` permite leer y exportar, así que la exportación la muestra abierta cuando ya es incompleta (RN-005, RN-025 a).
- **Una jornada abierta sin límite también se encola** (hallazgo MAJOR de la revisión): la escriben así el código N−1 mientras conviven las dos versiones y las jornadas abiertas antes de la migración. Ningún cambio de entradas las volvería a calcular; su recálculo con el código nuevo escribe el límite o las cierra, así que se encolan una sola vez. El índice filtrado pasa de `[OpenUntilUtc] IS NOT NULL` a `[IsOpen] = 1` y sirve a las dos búsquedas. Prueba: `MissingPunchDetectionTests.RN_025_a_an_open_workday_without_its_deadline_is_queued_so_that_its_recalculation_writes_it`.
- `SUPUESTO:` **Lotes de 500 y ningún reintento de Hangfire.** 05 §9.2 no fija valores.
- **Una fecha que choca con un cambio concurrente** (llave duplicada) deja el resto de su lote para la siguiente corrida. La cola ya tiene esa fecha, así que el job del tenant se encola igual.
- **El escalamiento pasa a 17d-3.** RN-025 pide avisar al jefe si el faltante sigue abierto después de `P.Attendance.missing_punch_escalation_days` (2). La política está en el catálogo de Organization pero no en el contrato `WorkdayPolicies`, y 07 §5.2 no tiene un evento de escalamiento. 17d-3 propondrá un `MissingPunchEscalatedV1`, que queda como pregunta abierta en el PR.
- **Los candidatos a falta**, que 05 §9.2 también pone en este job, son RN-124 y llegan con BLK-F2-010 (§7).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-025 a, RN-005 (la salida falta desde el límite, sin que nadie marque) | `MissingPunchDetectionTests.RN_025_a_an_open_workday_is_queued_once_its_deadline_passes_and_its_recalculation_turns_its_missing_exit_into_a_missing_punch` (integración); `WorkdayCalculatorTests.RN_005_*` (`OpenUntil`), `WorkdayRecordsTests.RN_005_the_row_of_an_open_workday_keeps_its_deadline_to_the_millisecond` (unitarias) |
| 06 ENT-RecalcQueue (la fila que ya estaba no se toca), red de seguridad de §6 | `MissingPunchDetectionTests.A_date_already_queued_keeps_its_attempts_and_its_wait_and_a_job_is_enqueued_only_while_the_queue_has_a_date_to_take` |
| Lotes hasta vaciar | `MissingPunchDetectionTests.The_expired_workdays_are_queued_in_batches_until_none_is_left_and_one_job_is_enqueued` |
| SEC-002 | `MissingPunchDetectionTests.SEC_002_the_job_of_a_tenant_neither_sees_nor_queues_the_open_workdays_of_another` |
| 05 §9.2 (por tenant, cola `default`, `TenantId` explícito) | `MissingPunchDetectionTests.The_recurring_job_enqueues_one_detection_per_tenant_in_operation_in_the_queue_default_each_with_its_tenant_as_argument` (con `TenantDirectory` sobre SQL) |
| 05 §9.2, TST-051 (cada 5 min, en Hangfire, dentro del tenant) | `MissingPunchDetectionTests.The_worker_registers_the_recurring_job_every_5_minutes_and_on_hangfire_it_runs_the_detection_of_each_tenant_inside_its_tenant` (servidor de Hangfire real) |
| 06 §9 (expand/contract) | migración `WorkdayOpenUntil`; `MigrationsModelTests`; gate `tools/check_expand_contract.py` |
| SEC-047 | `RealSolutionTests.SEC_047_R8_…` (`ReviewedLogParameters`) |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 319 (1 nueva y el límite en 3 casos del motor). `Jornada.Modules.Platform.Tests`: 261. `Jornada.ArchitectureTests`: 221. `Jornada.Api.Tests` (`HostsSmokeTests`, el worker se compone con el job): 7.
- `Jornada.IntegrationTests`: `MissingPunchDetectionTests` (6 nuevas), con `RecalcQueueTests`, `MissingPunchTests`, `AttendanceSchemaTests` y `MigrationsModelTests`, en local con SQL Server 2022 y en CI. Las composiciones del worker que manejan sus jobs a mano registran un Hangfire que no se usa (`Support/UnusedHangfire.cs`) y un directorio de tenants fijo (`Support/FixedTenantDirectory.cs`).
- Migración `20261206171646_WorkdayOpenUntil`: agrega `att.WorkdayRecord.OpenUntilUtc datetime2(3) NULL` y su índice filtrado.

### Cambios a docs propuestos

- **06 §3.7 ENT-WorkdayRecord:** la columna `OpenUntilUtc` (el límite de RN-005 mientras la jornada está abierta) y su índice filtrado.
- **05 §9.2:** que `MissingPunchDetectionJob` se reparte desde un recurrente de plataforma, qué estados de tenant recorre, que también es la red de seguridad de la cola de recálculo y que no se reintenta.
- **07 §5.2:** un evento de escalamiento de faltantes para Notifications (17d-3).

### Rollback

Revertir el squash. La migración solo agrega una columna nula y un índice: el código anterior no los usa y se pueden quitar después con una migración propia. El recurrente `missing-punch-detection` queda en el almacén de Hangfire con un tipo que ya no existe; se quita con `RemoveIfExists` en el siguiente despliegue o borrando su registro del esquema `hangfire`. Las filas que haya dejado en `att.RecalcQueue` las toma el `RecalculateWorkdaysJob` como cualquier otra.

## 9. Prueba con los módulos reales (parte 17d-4)

| Qué | Dónde | Cómo |
|---|---|---|
| De punta a punta | `tests/Jornada.IntegrationTests/WorkdayEndToEndTests.cs` | Los marcajes entran por la API (`POST /api/v1/punches`, `RecordPunch`), con la plantilla y la asignación de horario que un administrador crea por la API. El worker, compuesto sobre la misma base con los módulos reales (Platform, Organization, Compliance, Scheduling, TimeTracking, Attendance e Integrity), entrega el `WorkdayInputsChangedV1` al consumidor de Attendance, que encola las fechas. `RecalculateWorkdaysJob` las recalcula con el contexto del día de Scheduling, los marcajes vigentes de TimeTracking, las políticas de Organization y el catálogo legal de Platform. `MissingPunchDetectionJob` encola la jornada abierta cuando vence. |
| Composición del worker | `WorkdayEndToEndTests.WorkerAsync` | Como `WorkerHost`, sin servidor de Hangfire: la prueba corre los jobs cuando quiere y registra los que el consumidor y la detección piden. Usa el login del dueño de la base, porque el login de la API (`jornada_app_role`) no puede reclamar el outbox. Migra antes el esquema `att`, que la API no tiene. El reloj de la prueba es a la vez el `IClock` de la API y del worker, y el `TimeProvider` con el que el outbox reclama sus mensajes. |
| Plantilla que excede el art. 61 | `DayContextTests.TemplateAsync(…, acceptWarnings)` | El turno de 22:00 a 06:00 de RF-MAR-008 CA1 programa 8 h y el máximo nocturno es de 7 h, así que la API pide aceptar las advertencias de RN-047. La prueba las acepta como lo haría el administrador. |

### Decisiones

- **Sin `SUPUESTO:` nuevos.** La parte solo prueba lo que ya está en `main` y en 17d-1 y 17d-2.
- **Q12 de BLK-F1-006 seguía abierta al cerrar este bloque; se resolvió el 8-dic-2026 con ADR-IMP-008.** Entonces `PunchRecordedV1` y `ScheduleAssignmentChangedV1` no tenían consumidor: el worker no conocía su tipo, los dejaba en el outbox y los reintentaba hasta volverlos *poison* con su alerta, y `MissingPunchDetectedV1` (17d-1) quedaba igual. La prueba solo exige que se entregue cada `WorkdayInputsChangedV1`. Hoy `PunchRecordedV1` tiene consumidor (`ImpossibleTravelDetector`) y `MissingPunchDetectedV1` también (Notifications, desde 21e-2, [Eduard0corona/ChecadorDigital#414](https://github.com/Eduard0corona/ChecadorDigital/pull/414); actualizado en 17g). `ScheduleAssignmentChangedV1` sigue declarado sin consumidor: el *worker* lo marca como procesado al primer despacho, sin reintentos ni alerta, y lo publicado antes de su primer consumidor no se le vuelve a entregar.
- **La parte offline de RF-MAR-008 CA1** sigue fuera: es de BLK-F1-013, saltado con BLK-F1-011 (encabezado de esta nota).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-MAR-010 CA1, RN-025 a, RN-005, P-2 (con horario hasta las 18:00 y umbral de 4 h, a las 22:00 sin salida hay `MissingPunch(ClockOut)` y la jornada queda incompleta sin horas estimadas; el sistema no crea la salida) | `WorkdayEndToEndTests.RF_MAR_010_CA1_an_entry_with_a_schedule_until_18_00_lacks_its_exit_at_22_00_and_its_workday_is_incomplete_without_estimated_hours` |
| RF-MAR-008 CA1, RN-004, RN-005 (turno de 22:00 a 06:00, entrada a las 21:55 y salida a las 06:03: una sola jornada con fecha del lunes, 8 h 08 min brutas, nocturna; a las 00:30 la detección no encola la fecha y un recálculo la deja abierta hasta las 10:00 sin faltantes) | `WorkdayEndToEndTests.RF_MAR_008_CA1_a_shift_from_22_00_to_06_00_punched_at_21_55_and_06_03_is_one_night_workday_of_the_date_of_its_start_with_8_h_08_min_gross` |

### Pruebas

- `Jornada.IntegrationTests`: `WorkdayEndToEndTests` (2 nuevas), en local con SQL Server 2022 y en CI. `DayContextTests` comparte sus ayudas (`AdminAsync`, `TemplateAsync`, `PostIdAsync`), que pasan a `internal`.
- Sin cambios de producción ni migraciones.

### Cambios a docs propuestos

- Ninguno nuevo. La respuesta a Q12 de BLK-F1-006 decide qué hace el worker con los eventos sin consumidor.

### Rollback

Revertir el squash. Solo agrega pruebas.

## 10. Esquema `rep` y hecho diario (parte 17f-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Contexto del esquema | `Reporting/Persistence/ReportingDbContext.cs` | `TenantDbContext` del esquema `rep`, con el filtro de tenant de EF y RLS. Lo registra `AddReportingModule`; el migrador aplica sus migraciones con `ReportingSchemaMigration`, después de `integ` (06 §9.1). |
| Hecho diario | `Persistence/DailyEmployeeFact.cs` | Una fila por trabajador y fecha con relación vigente, también sin jornadas (04 S-01). Las medidas del núcleo, por grupo de 04 §2.2: clave y versiones (`FactVersion`, `CalculationVersion`, `RuleSetVersion`, `UpdatedAtUtc`); estructura vigente (`EmployerId`, `WorkSiteId`, `DepartmentId`); calendario (`DayKind`, `IsHoliday`, `DesignatedToWork`, `WorkdayType`, `ActualWorkdayType`, `ReferenceTimeZone`); modalidad (`EffectiveWorkMode`); `ScheduledMinutes` (`S_d`); minutos trabajados (`GrossMinutes`, pausas computables y no computables, `EarlyArrivalExcludedMinutes`, `EffectiveMinutes` = `W_d`, `ProvisionalMinutes`, `DisputedMinutes`); banderas de jornada (`IsOpen`, `IsIncomplete`, `IsProvisional`, `IsCorrected`, `IsDisputed`, `IsPostClose`, `WorkdayCount`, `MissingPunchOpenCount`). |
| Comprobaciones | `ReportingDbContext.ConfigureDailyEmployeeFact` | Los valores de `DayKind`, `EffectiveWorkMode` y las dos clasificaciones, con intercalación binaria. Ningún minuto negativo; `W_d` no excede lo trabajado y lo provisional y lo disputado son parte de `W_d` (RN-026, RN-030, RN-162, como en `att.WorkdayRecord`). Un día designado para trabajar es festivo. `FactVersion` desde 1. Una fecha con jornadas dice qué las calculó y cómo se clasifican; una fecha sin jornadas no tiene nada de eso, ni tiempo trabajado, ni jornada abierta, provisional o incompleta, ni faltantes. |
| Llaves | ídem | Agrupada `(TenantId, WorkdayDate, EmployeeId)`, porque los reportes leen un periodo del tenant, y única `(TenantId, EmployeeId, WorkdayDate)` para el *upsert* de cada fecha (06 ENT-DailyEmployeeFact). |
| Seguridad | `db/security/table-classes.json` | Clase `Projection` (06 §5.1): la aplicación reescribe y borra filas, siempre dentro de su tenant. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **las medidas del núcleo son las que el cálculo ya produce.** 10 BLK-F1-017 pide el hecho "con las medidas del núcleo (las define 04)", pero 04 no dice cuáles son. Esta parte toma los grupos que BLK-F1-016 y BLK-F1-017 ya calculan, sin `ManagerEmployeeId`, `ScheduleKind`, `ScheduleTemplateId`, `ShiftStartLocalMinute`, `ContinuousShift` ni `NoAgreement`. Las demás columnas de 04 §2.2 llegan como columnas nulas con sus bloques (06 §3.11), la mayoría en BLK-F3-003: `WeekStart`, `PayPeriodId`, sujeción, `X_d`, reparto calendario, extra, primas, puntualidad, incidencias, ausencia, cumplimiento, calidad del registro, verificación, desconexión y viaje.
- **Ninguna columna "en 0 hasta su bloque".** A diferencia de `att.WorkdayRecord`, un reporte suma el hecho tal cual: un cero pendiente se leería como un cero real.
- **Sin jornadas, la clasificación queda nula.** RN-045 clasifica una jornada, no un día. `IsCorrected`, `IsDisputed` e `IsPostClose` quedan libres sin jornadas, porque una corrección puede dejar una fecha sin ellas (RN-162, RN-224).
- `SUPUESTO:` **`FactVersion` es el token de concurrencia.** 06 no pone `RowVersion` en el hecho. Así, dos reescrituras al mismo tiempo de la misma fila (el consumidor de 17f-2 y el barrido de 17f-3) chocan en lugar de perder una.
- **Sin índice columnstore todavía.** 10 BLK-F3-003 lo trae con las demás columnas. Con las del núcleo y el volumen del MVP basta el índice agrupado por fecha.
- **Reporting no consume los contratos de Scheduling** (05 §3.4, `ContractWhitelist`). Por eso `ReportingVocabulary` escribe los valores de `DayKind`, `DayMode` y `WorkdayType`, y una prueba de integración los compara con los enumerados de Scheduling.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 04 §2.2 y S-01, 06 ENT-DailyEmployeeFact, RN-026, RN-030, RN-162, RN-041, RN-045, RN-140, RN-005 (valores con y sin jornadas, jornada doble, cada comprobación y las llaves) | `ReportingSchemaTests.RN_031_a_daily_fact_keeps_the_values_of_its_domain_its_minutes_and_its_flags_with_or_without_workdays` |
| SEC-002 (invisible y cerrado a otro tenant, también al actualizar y borrar) | `ReportingSchemaTests.SEC_002_the_daily_facts_of_a_tenant_are_invisible_and_closed_to_another` |
| SEC-005, TST-046 (la aplicación reescribe y borra la proyección) | `ReportingSchemaTests.SEC_005_the_application_rebuilds_the_daily_fact_with_full_DML` |
| 06 §9.1 (`rep` después de `integ`) | `OidcClientRegistrationTests.The_migrator_registers_the_clients_right_after_the_identity_schema` |

### Pruebas

- `Jornada.IntegrationTests`: `ReportingSchemaTests` (3 nuevas) en local con SQL Server 2022 y en CI; el orden del migrador incluye `rep`.
- `Jornada.ArchitectureTests`: 221, sin cambios (el contexto mapea solo `rep`, regla 3).

### Cambios a docs propuestos

- **10 BLK-F1-017 / 04 §2.2:** decir cuáles son las medidas del núcleo del hecho diario (las de esta sección) y que las demás llegan con sus bloques.
- **06 ENT-DailyEmployeeFact:** `FactVersion` como token de concurrencia de las reescrituras.

### Rollback

Revertir el squash. La tabla es nueva y nada la lee todavía; se puede quitar después con una migración propia (06 §9.1, expand/contract).

## 11. Hecho diario desde el recálculo (parte 17f-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Día de asistencia | `Attendance.Contracts/AttendanceDay.cs`, `IAttendanceQueries.cs` | `GetAttendanceDaysAsync(employee, dates)` da un `AttendanceDay` por cada fecha del rango en que el trabajador tiene relación laboral y adscripción vigentes. Lleva la estructura (`EmployerId`, `WorkSiteId`, `DepartmentId`), el calendario (`DayKind`, festivo, designado para trabajar), la modalidad, la zona de referencia, `S_d`, las jornadas calculadas de la fecha (`CalculatedWorkday`: versiones, clasificación, minutos y banderas `WorkdayStates`) y cuántos faltantes siguen abiertos. Los valores de Scheduling van como texto, porque Reporting no consume sus contratos (05 §3.4). |
| Consulta | `Attendance/AttendanceQueries.cs` | Lee las ubicaciones del trabajador una vez, las jornadas y los faltantes abiertos del rango en dos consultas, y el contexto del día de Scheduling por fecha. Todo dentro del tenant del llamador (filtro de EF y RLS). La registra `AddAttendanceModule`. |
| Proyección | `Reporting/DailyFacts/DailyFactProjection.cs` | Función pura que reescribe las medidas del núcleo (§10) desde el día de asistencia, sin tocar la llave ni las versiones de la fila. Los minutos son la suma de las jornadas de la fecha y cada bandera de RN-031 se enciende si alguna jornada la tiene. La clasificación y las versiones del cálculo son las de la primera jornada (`Ordinal` 1), la que toma el turno de la fecha (RN-004); sin jornadas quedan nulas. |
| Consumidor | `Reporting/DailyFacts/WorkdayRecalculatedConsumer.cs` | Recibe `WorkdayRecalculatedV1` (07 §5.2 lo lista para Reporting) y vuelve a leer la asistencia de la fecha, porque el evento es delgado y la entrega es al menos una vez y sin orden global (05 §9.1). Si la fecha tiene día de asistencia, escribe su fila: una nueva con `FactVersion` 1, o la existente con la siguiente versión y el instante solo cuando cambia alguna medida. Si la fecha ya no tiene relación ni adscripción vigentes, borra la fila. |
| Worker | `ReportingModule.AddReportingWorker`, `WorkerHost` | Registra el consumidor después de `AddAttendanceWorker`. |

### Decisiones y `SUPUESTO:`

- **El hecho lo escribe Reporting al consumir `WorkdayRecalculatedV1`, no el job de Attendance.** 05 §11.2 y 04 §2.7 paso 2 dicen que `RecalculateWorkdaysJob` "hace *upsert* del hecho diario", pero cada módulo escribe solo su esquema (05 §3.4 regla 3) y 07 §5.2 ya pone a Reporting como consumidor del evento. El hecho queda al día en cuanto el worker entrega el evento, después del commit del recálculo.
- `SUPUESTO:` **la estructura y el calendario de cada fecha salen de Organization y Scheduling**, también en una fecha con jornadas, y no de la copia que guarda `att.WorkdayRecord`. Una fecha sin jornadas no tiene de dónde copiarlos, y una sola fuente para todas las fechas mantiene coherente el hecho denso (04 S-01). `S_d` es el de la fecha (RN-040), no la suma de sus jornadas: solo una jornada de la fecha toma su turno (RN-004).
- `SUPUESTO:` **`FactVersion` crece solo cuando cambia alguna medida.** 04 §2.7 dice que crece con cada reescritura; una entrega que no cambia nada no reescribe la fila, así que no la cuenta. El consumidor aplica la proyección y deja que el seguimiento de cambios de EF decida si la fila cambió.
- **Concurrencia.** Dos entregas de la misma fecha al mismo tiempo chocan en la llave (dos altas) o en `FactVersion`, que es el token de concurrencia (§10). La que pierde se revierte con su entrega y se vuelve a entregar; entonces lee la fila que escribió la otra. El consumidor lee la fila **antes** que la asistencia: si leyera primero la asistencia, una entrega atrasada podría leer la fila que ya escribió un recálculo más nuevo y escribir encima su asistencia vieja sin chocar, y ningún evento posterior la corregiría. **Corregido en 17f-3 (§12, MINOR de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242)):** leer la fila primero no basta cuando la entrega más nueva no escribe nada (la secuencia A0→A1→A0); desde entonces la fila se lee con `UPDLOCK, HOLDLOCK` dentro de la transacción de la entrega.
- **Sin evento de salida.** Reporting no publica nada todavía; los agregados (`rep.AggDirty`, 04 §2.7 paso 4) son de BLK-F3-003.
- **Lo que este evento no cubre, sin `SUPUESTO`** (lo reconcilia el barrido de 17f-3, 04 §2.7 paso 6):
  - Una fecha que nunca tuvo jornadas (un descanso, un día sin marcajes) no recibe ningún `WorkdayRecalculatedV1`, así que todavía no tiene fila densa.
  - Un cambio de la estructura, del calendario o de los faltantes que no cambia las jornadas de la fecha (un traslado, un festivo nuevo, un faltante que solo cambia de tipo) no publica el evento. Los cambios de horario tampoco lo publican: `ScheduleAssignmentChangedV1` no tiene consumidor (está declarado sin consumidor, ADR-IMP-008).
- **Sin datos personales nuevos.** El día de asistencia y el hecho llevan solo identificadores, minutos y banderas (04 §2.2).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 04 §2.2, §2.7 y S-01, 05 §11.1, RN-031, RN-025, RN-026 (alta con versión 1, entrega repetida sin escritura, siguiente versión al cambiar, jornada incompleta con su faltante, fecha sin jornadas con su fila densa y borrado sin relación vigente) | `ReportingDailyFactTests.RN_031_the_daily_fact_of_a_date_is_rebuilt_from_its_attendance_and_takes_a_new_version_only_when_it_changes` |
| RN-040, RN-041, RN-140, RN-031 (el día de asistencia de un rango, con y sin jornadas, y sin días cuando no hay relación) | `ReportingDailyFactTests.RN_031_the_attendance_of_a_range_has_one_day_per_date_of_a_placed_worker_with_its_workdays_and_its_missing_punches` |
| RN-005, RN-004 (jornada doble en una fila, con la clasificación y las versiones de la primera) | `ReportingDailyFactTests.RN_005_a_double_shift_adds_its_two_workdays_in_one_row_with_the_classification_and_the_versions_of_the_first` |
| 05 §9.1, RN-031 (una segunda entrega de la fecha espera a la que tiene su fila y después escribe la asistencia de su momento, también en la secuencia A0→A1→A0; vuelta a entregar, no escribe nada; reescrita en 17f-3, §12) | `ReportingDailyFactTests.RN_031_a_delivery_of_a_date_waits_for_the_one_that_holds_its_row_and_then_writes_the_attendance_of_its_moment` |
| SEC-002 (el consumidor de un tenant no ve ni toca el hecho ni las jornadas de otro) | `ReportingDailyFactTests.SEC_002_the_daily_fact_of_a_tenant_is_rebuilt_without_seeing_or_touching_the_one_of_another` |
| 05 §9.1 (el worker registra el consumidor) | `ReportingDailyFactTests.The_worker_registers_the_consumer_of_the_recalculated_workdays` |
| RF-MAR-010 CA1 con los módulos reales hasta el hecho diario | `WorkdayEndToEndTests.RF_MAR_010_CA1_an_entry_with_a_schedule_until_18_00_lacks_its_exit_at_22_00_and_its_workday_is_incomplete_without_estimated_hours` (extendida) |

### Pruebas

- `Jornada.IntegrationTests`: `ReportingDailyFactTests` (6 nuevas) en local con SQL Server 2022 y en CI. `WorkdayEndToEndTests` migra también `rep`, compone el worker con Reporting y comprueba el hecho abierto y el incompleto.
- MINOR de la revisión de [Eduard0corona/ChecadorDigital#241](https://github.com/Eduard0corona/ChecadorDigital/pull/241): cada caso negativo de `ReportingSchemaTests.RN_031_…` afirma ahora, además del error 547, que SQL Server nombra la restricción de su etiqueta. `WorkdayCount = -1` acepta `CK_DailyEmployeeFact_Counts` o `CK_DailyEmployeeFact_Workdays`, porque ninguna rama de la segunda admite menos de 0 jornadas; `MissingPunchOpenCount = -1` aísla la primera.
- `Jornada.ArchitectureTests`: 221, sin cambios. Reporting consume el contrato de Attendance, permitido por la regla 6.
- `Jornada.Api.Tests`: `HostsSmokeTests` con el worker que registra el consumidor.

### Cambios a docs propuestos

- **05 §11.2 y 04 §2.7 paso 2:** decir que el *upsert* del hecho diario lo hace Reporting al consumir `WorkdayRecalculatedV1`, no `RecalculateWorkdaysJob`.
- **04 §2.7:** `FactVersion` crece solo cuando la reescritura cambia alguna medida.
- **05 §3.5 (consultas entre módulos) y §11.1:** agregar `IAttendanceQueries.GetAttendanceDaysAsync`, la consulta de Attendance con la que Reporting arma el hecho diario.

### Rollback

Revertir el squash. No hay migraciones. Las filas que el consumidor escribió en `rep.DailyEmployeeFact` se quedan, pero ya nadie las escribe: un recálculo posterior (una salida tardía, por ejemplo) las deja con la jornada abierta y los minutos viejos hasta que el barrido de 17f-3 esté en `main`, o hasta que se vacíen a mano o con una migración. Nada las lee todavía (BLK-F3-003). También se puede quitar `AddReportingWorker` del worker sin tocar lo demás. (Corregido en 17f-3, MINOR de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242).)

## 12. Barrido nocturno del hecho diario (parte 17f-3)

| Qué | Dónde | Cómo |
|---|---|---|
| Trabajadores vigentes | `Organization.Contracts/IOrganizationQueries.cs`, `Organization/Employees/OrganizationQueries.cs` | `ListEmployeesInForceAsync(dates)` da, una vez cada uno, los trabajadores con alguna fila de `org.Employment` cuyo periodo toca el rango, con la fecha de alta y la de baja incluidas (como `EmploymentPeriod.Covers`). Lee dentro del tenant del llamador (filtro de EF y RLS). |
| Zona de cada tenant | `Platform.Contracts/Tenants/ITenantDirectory.cs`, `OperatingTenant.cs`, `Platform/Tenants/TenantDirectory.cs` | `ListOperatingWithZonesAsync` da los tenants en operación de `ListOperatingAsync`, en el mismo orden, cada uno con su `DefaultTimeZone` (06 §10.1). Solo identificadores y zonas. |
| Escritura de una fila | `Reporting/DailyFacts/DailyFactWriter.cs` | Lo que hacía el consumidor (§11), ahora compartido con el barrido: alta con versión 1, reescritura con la siguiente versión solo si cambia alguna medida y borrado si la fecha ya no tiene día de asistencia. Devuelve lo que hizo (`DailyFactChange`). `ReadForUpdateAsync` lee las filas de un trabajador en un rango con `UPDLOCK, HOLDLOCK` y se niega a leer fuera de una transacción, porque los bloqueos terminarían con la lectura. |
| Barrido | `Reporting/DailyFacts/DailyFactReconciliationJob.cs` | `RunAsync(tenant, zona)` toma como `d` la fecha de ahora en la zona del tenant y reconcilia `d−7..d`. Visita a los trabajadores vigentes en el rango y a los que tienen filas en él. Por cada uno, en su propia transacción (`IUnitOfWork`), lee sus filas con `UPDLOCK, HOLDLOCK`, después su asistencia (§11), escribe cada fecha y confirma. |
| Métricas | el mismo job | `daily_fact.discrepancies` con la etiqueta `status`: `missing` (faltaba la fila de una fecha con jornadas), `stale` (la fila no decía lo que dice su asistencia) y `orphan` (fila de una fecha sin relación ni adscripción vigentes, borrada). Se espera 0. Las filas densas que crea van aparte, en `daily_fact.dense_rows`. |
| Fan-out | `DailyFactReconciliationFanOut.cs` | `[PlatformJob]` cada hora: encola en la cola `recalc` un `DailyFactReconciliationJob` por tenant en operación cuyas 02:00 de hoy, en su zona, cayeron en la última hora, con su tenant y su zona como argumentos. |
| Consumidor | `WorkdayRecalculatedConsumer.cs` (MINOR de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242)) | Lee la fila de la fecha con `ReadForUpdateAsync` dentro de la transacción de la entrega (la del inbox). |
| Programación | `DailyFactReconciliationSchedule.cs`, `ReportingModule.AddReportingWorker` | Job recurrente `daily-fact-reconciliation`, `0 * * * *` en `Etc/UTC`, cola `recalc`. Cada arranque del worker lo vuelve a registrar; si el almacenamiento de Hangfire no responde, el worker arranca igual y lo registra el arranque siguiente (log 1709). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **la "hora del tenant" (04 §2.7 paso 6) es la de su zona por defecto** (`plat.Tenant.DefaultTimeZone`, 06 §10.1), no la de cada centro de trabajo. Un tenant con centros en varias zonas corre una sola vez, y el rango de ocho fechas cubre la diferencia entre las zonas del país. Una zona que la base de zonas no conoce se lee como `America/Mexico_City`, el valor por defecto de la columna.
- **Fan-out cada hora en lugar de un job a las 02:00 en una sola zona.** Las zonas de México tienen offsets de horas completas, así que una corrida en punto encuentra a cada tenant una vez al día. Cuando un cambio de horario se salta las 02:00 (las zonas de la frontera con horario de verano), toma su lugar la hora siguiente al salto, igual que Hangfire con un job recurrente en una zona. Si una corrida se pierde (el worker estaba caído), ese tenant se queda sin barrido esa noche y el de la noche siguiente cubre el rango.
- `SUPUESTO:` **las filas densas no cuentan como discrepancias.** Ningún evento las escribe (§11), así que crearlas es el trabajo normal del barrido; se cuentan aparte en `daily_fact.dense_rows`. Una fila de una fecha con jornadas que no existía sí es discrepancia (`missing`): su `WorkdayRecalculatedV1` no llegó.
- **Las filas se leen con `UPDLOCK, HOLDLOCK` antes que la asistencia, en el consumidor y en el barrido** (MINOR de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242)). En §11 bastaba con leer la fila primero y chocar en `FactVersion`, pero el choque solo ocurre si la entrega más nueva escribe. En la secuencia A0→A1→A0, la entrega de A0 no cambia nada, la versión no se mueve y la entrega atrasada de A1 la pisaba. Con el bloqueo, un segundo escritor de la fecha (otra entrega o el barrido) espera a que el primero confirme y después lee la fila y la asistencia de ese momento. En una fecha sin fila, el bloqueo de rango hace esperar también a la segunda alta. `FactVersion` sigue como segunda defensa.
- **Sin interbloqueos entre el consumidor y el barrido:** cada uno toma primero los bloqueos de sus filas de `rep` y después solo lee `att`, que el recálculo escribe sin tocar `rep`. Si aun así chocan (en la llave, en la versión o como víctima de un interbloqueo, error 1205), el barrido deja al trabajador como lo escribió la entrega, lo cuenta en `Raced`, escribe el log 1708 (Information, sin parámetros) y la noche siguiente lo revisa otra vez; la entrega se revierte y se vuelve a entregar.
- **Una transacción por trabajador.** Mantiene sus bloqueos solo mientras lee y escribe sus ocho fechas; un choque deja para la noche siguiente solo a ese trabajador, y los demás quedan escritos.
- **Trabajadores visitados:** los vigentes según Organization, aunque no tengan filas, porque les faltan las densas, y los que tienen filas en el rango, aunque ya no estén vigentes, para borrar las que sobran. Un trabajador vigente sin adscripción no tiene día de asistencia (§11), así que no tiene fila.
- **Reintentos:** el job del tenant y el fan-out reintentan 3 veces y después se borran. Repetirlos solo vuelve a reconciliar.
- **Lo que repara además de lo que faltaba:** dentro de `d−7..d`, los cambios que no publican `WorkdayRecalculatedV1` (§11): un traslado, un festivo nuevo o un cambio de horario sin consumidor (`ScheduleAssignmentChangedV1`, declarado sin consumidor por ADR-IMP-008).
- **Sin datos personales.** Las métricas solo llevan la etiqueta `status`. Los logs no tienen parámetros (1708) o solo el tipo de la excepción (1709), y los argumentos del job son el tenant y la zona.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 04 §2.7 paso 6 y S-01, RN-031 (la fila que faltaba, las densas, segunda corrida sin cambios, la fila que difiere con la siguiente versión, la fila sin relación y todas sin relación) | `DailyFactReconciliationTests.RN_031_the_nightly_reconciliation_writes_what_the_events_missed_rewrites_what_differs_and_deletes_what_has_no_relation` |
| 05 §9.1, RN-031 (una entrega durante el barrido espera a que el trabajador confirme y después escribe la asistencia de su momento, en la secuencia A0→A1→A0) | `DailyFactReconciliationTests.RN_031_a_delivery_during_a_run_waits_for_the_worker_and_then_writes_the_attendance_of_its_moment` |
| 05 §9.1, RN-031 (una segunda entrega de la fecha espera a la que tiene su fila, en la secuencia A0→A1→A0; MINOR de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242)) | `ReportingDailyFactTests.RN_031_a_delivery_of_a_date_waits_for_the_one_that_holds_its_row_and_then_writes_the_attendance_of_its_moment` |
| 04 §2.2, ENT-DailyEmployeeFact, RN-031 (festivo designado y no designado, del día de asistencia a la fila, sin cruzar las dos banderas; MINOR de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242)) | `ReportingDailyFactTests.RN_031_a_holiday_reaches_the_daily_fact_as_its_calendar_says_whether_designated_to_work_or_not`, `ReportingDailyFactTests.RN_005_a_double_shift_…` (festivo no designado en la proyección) |
| 04 §2.7 paso 6 (`d` en la zona del tenant, zona desconocida y métricas) | `DailyFactReconciliationTests.RN_031_a_run_reconciles_the_eight_dates_up_to_the_date_of_now_in_the_zone_of_the_tenant_and_counts_what_it_repaired` |
| 04 §2.7 paso 6 (las 02:00 de la zona, con el salto y la repetición del horario de verano) | `DailyFactReconciliationTests.The_reconciliation_of_a_tenant_is_due_in_the_hour_from_02_00_of_its_zone_or_from_the_end_of_the_gap_that_skips_it` |
| SEC-002 (el barrido de un tenant no ve ni toca las filas ni las jornadas de otro) | `DailyFactReconciliationTests.SEC_002_the_reconciliation_of_a_tenant_neither_sees_nor_touches_the_rows_or_the_workdays_of_another` |
| 05 §9.2 (un job por tenant en operación, en la cola `recalc`, con su tenant y su zona) | `DailyFactReconciliationTests.The_recurring_job_enqueues_in_the_queue_recalc_the_reconciliation_of_each_tenant_in_operation_whose_02_00_just_passed` |
| 05 §9.2 (el worker registra el job recurrente) | `DailyFactReconciliationTests.The_worker_registers_the_recurring_job_every_hour_on_the_hour_in_utc_in_the_queue_recalc` |
| 04 §2.2, SEC-002 (los trabajadores vigentes de un rango, una vez cada uno y solo del tenant) | `DailyFactReconciliationTests.RN_031_the_workers_in_force_on_some_dates_are_those_whose_labour_relation_touches_them_each_once_and_only_of_the_tenant` |

### Pruebas

- `Jornada.IntegrationTests`: `DailyFactReconciliationTests` (8, una de ellas con 12 casos) en local con SQL Server 2022 y en CI. `ReportingDailyFactTests` compone el worker con Hangfire sin uso y un directorio de tenants, porque `AddReportingWorker` ahora registra el barrido.
- MINOR de la revisión de [Eduard0corona/ChecadorDigital#242](https://github.com/Eduard0corona/ChecadorDigital/pull/242):
  - **Bloqueo de la fila:** `ReportingDailyFactTests` entrega ahora dentro de la transacción de una entrega (`Support/DailyFactDelivery`), como el worker. Su prueba de carrera y la del barrido pasan a la secuencia A0→A1→A0 y comprueban que el segundo escritor sigue esperando un segundo después. Sin el `UPDLOCK, HOLDLOCK`, las dos fallan.
  - **Festivo y designación:** `WorkdayWorld.Calendar` fija el tipo de día. La prueba nueva lleva un festivo designado y uno no designado hasta la fila, y la de la proyección usa un festivo no designado. Si se cruzan las dos banderas, fallan.
  - **Rollback:** el de §11 y el de esta sección dicen qué filas quedan sin actualizar.
- `Jornada.ArchitectureTests`: 221. Reporting consume los contratos de Organization y Platform, permitidos por la regla 6; el log 1709 está en `ReviewedLogParameters` (R8).
- `Jornada.Api.Tests`: `HostsSmokeTests` con el worker que registra el barrido.

### Cambios a docs propuestos

- **04 §2.7 paso 6:** la hora del tenant es la de `plat.Tenant.DefaultTimeZone`; el barrido se dispara cada hora y corre para cada tenant a las 02:00 de su zona (o en la hora siguiente al salto de horario de verano); las filas densas no cuentan como discrepancias y van en su propia métrica.
- **05 §9.2:** agregar `DailyFactReconciliationJob` (por tenant, cola `recalc`, 02:00 hora del tenant) y su fan-out horario.
- **05 §3.5 (consultas entre módulos):** agregar `IOrganizationQueries.ListEmployeesInForceAsync` e `ITenantDirectory.ListOperatingWithZonesAsync`.

### Rollback

Revertir el squash. No hay migraciones. El job recurrente `daily-fact-reconciliation` queda en el almacenamiento de Hangfire sin clase que lo ejecute: se borra con `IRecurringJobManager.RemoveIfExists("daily-fact-reconciliation")`. Las filas que el barrido ya escribió en `rep.DailyEmployeeFact` se quedan. Las densas y lo que solo el barrido repara (un traslado, un festivo nuevo) quedan sin actualizar hasta volver a desplegarlo, o se vacían a mano o con una migración; nada las lee todavía (BLK-F3-003). El consumidor vuelve a leer la fila sin bloqueo (§11).

## 13. La ocurrencia de un faltante (parte 17d-3a)

| Qué | Dónde | Cómo |
|---|---|---|
| Columna | `Persistence/MissingPunchRecord.cs` (`OccurrenceId`), `AttendanceDbContext.ConfigureMissingPunch` | `att.MissingPunch.OccurrenceId uniqueidentifier NULL` (06 ENT-MissingPunch) identifica la ocurrencia del faltante. Será la clave del aviso de `MissingPunchEscalatedV1` (RN-025, D59). Queda nula solo en las filas escritas antes de la columna y en las que escribe el código anterior mientras conviven las versiones. |
| Índices | `AttendanceDbContext.ConfigureMissingPunch` | `IX_MissingPunch_Open (TenantId, Status, DetectedAtUtc) WHERE Status = 'Open'` ya existía desde 17b y no cambia. Nuevo: `IX_MissingPunch_Escalated (TenantId, EscalatedAtUtc, OccurrenceId) WHERE Status = 'Open' AND EscalatedAtUtc IS NOT NULL`, para las páginas de la conciliación de RN-025. Transitorio: `IX_MissingPunch_WithoutOccurrence (TenantId) WHERE OccurrenceId IS NULL`, para el *backfill* (`SUPUESTO`). |
| Migración | `Persistence/Migrations/20261217014613_MissingPunchOccurrence.cs` | Solo expande: la columna nula y los dos índices nuevos. No pone `NOT NULL` ni usa `Sql()`, y no hace el *backfill* (`SUPUESTO`). |
| Alta | `Workdays/MissingPunches.Reconcile` | Una fila nueva es una ocurrencia nueva. `MissingPunches.NewOccurrence(now)` da un UUIDv7 del instante del recálculo (`Guid.CreateVersion7`, como el resto de los identificadores del repositorio). Lo mismo vale para la fila que vuelve con el mismo `Id` después de borrarse: toma una ocurrencia nueva y nunca su `Id`. |
| Reapertura | `MissingPunches.Reconcile` | Una fila resuelta que vuelve a `Open` es otra ocurrencia: toma un `OccurrenceId` nuevo, `DetectedAtUtc` = ahora y `EscalatedAtUtc` = `NULL`, así que puede escalar otra vez. |
| Traslado | `MissingPunches.Reconcile` (`MovedTo`, §7) | La fila nueva copia de la anterior `OccurrenceId`, `DetectedAtUtc` y `EscalatedAtUtc`: es la misma ocurrencia. Si la anterior no tenía ocurrencia (la escribió el código anterior), toma su `Id`, que es el valor que le daría el *backfill*. |
| Mismos hechos o reintento | `MissingPunches.Reconcile` | Una fila abierta que sigue en pie no se escribe, así que conserva su ocurrencia y su `RowVersion`. `MissingPunchDetectedV1` y los estados no cambian. |
| *Backfill* | `Persistence/MissingPunchOccurrenceBackfill.cs`, `AttendanceModule.BackfillMissingPunchOccurrencesAsync` | Pone `OccurrenceId = Id` en las filas donde es `NULL`. Va tenant por tenant con `TenantScope`: el tenant queda en la sesión de la conexión (el interceptor de los hosts) y en el filtro de EF. Cada sentencia `ExecuteUpdate` toma hasta 1 000 filas sin ocurrencia, ordenadas por `Id`, y se repite hasta que no queda ninguna. Es determinista (cada fila toma su `Id`) e idempotente: solo toca filas sin ocurrencia, así que la segunda corrida no cambia nada y una fila que ya tiene ocurrencia la conserva. |
| Paso del migrador | `Jornada.DbMigrator/MissingPunchOccurrencesMigration.cs` (orden 71), `TenantIdsReader.cs`, `MigratorHost` | Corre en cada corrida del migrador, después de las migraciones de `att` (orden 70) y antes de `db/security`. Recorre todos los tenants de `plat.Tenant`, en cualquier estado. Escribe el log 3 (Information) con dos enteros: las filas que llenó y los tenants que recorrió. Es un paso de datos como el registro de los clientes OpenID Connect (orden 21). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **el *backfill* es un paso del migrador y no una sentencia de la migración de EF.** Hay dos razones:
  - El predicado de RLS no exceptúa a ningún principal (`db/security/010_rls.sql`). En una base que ya tiene la versión anterior, su política cubre `att.MissingPunch` mientras corren las migraciones, porque `db/security` la regenera después. Un `UPDATE` dentro de la migración no vería filas de ningún tenant: cambiaría 0 filas sin error en producción y pasaría en una base nueva, que todavía no tiene política. La prueba del *backfill* lo comprueba como control: un `UPDATE` del dueño sin tenant cambia 0 filas.
  - Una migración corre una sola vez, y 06 pide repetir el *backfill* después de retirar el código anterior.

  Como paso del migrador, corre en el mismo despliegue que la migración, con el tenant de cada fila, y se repite en cada corrida. `PREGUNTA ABIERTA`: 06 ENT-MissingPunch dice "**Migración** (*expand*) … con un *backfill* determinista e idempotente". ¿Cumple un paso del migrador del mismo despliegue, o el dueño quiere otra forma, por ejemplo una excepción de RLS para el migrador, que hoy no existe?
- **Cómo repetir el *backfill*:** se vuelve a correr `Jornada.DbMigrator` del mismo despliegue contra la misma base, sin una migración nueva. Las migraciones ya aplicadas no hacen nada, y el paso de orden 71 llena las filas que sigan en `NULL`. Según 06, se repite cuando ya no corre ninguna instancia del código anterior y antes de encender el escalamiento (17d-3b). La evidencia es el log 3: una corrida sin filas pendientes escribe 0 filas. Un conteo a mano necesita fijar el tenant en `SESSION_CONTEXT`, porque RLS también filtra al dueño.
- `SUPUESTO:` **índice transitorio `IX_MissingPunch_WithoutOccurrence`.** 06 no lo tiene. Sin él, cada corrida del migrador, que siempre corre el paso, recorrería la tabla completa de cada tenant buscando filas `NULL`. Con él, una corrida sin filas pendientes es una búsqueda vacía. Se quita junto con el `NOT NULL` del *contract*. `PREGUNTA ABIERTA`: ¿se acepta este índice fuera de 06 mientras dura la transición?
- `SUPUESTO:` **el paso recorre todos los tenants de `plat.Tenant`, en cualquier estado.** `MissingPunchDetectionJob` (§8), en cambio, solo recorre los que están en operación. Un tenant suspendido o que se está cerrando conserva sus filas, y un tenant purgado ya no tiene filas, así que su corrida llena 0. Se supone que toda fila de `att` tiene su tenant en `plat.Tenant`, porque el tenant se provisiona ahí primero y su fila se queda después de la purga.
- `SUPUESTO:` **la ocurrencia nueva es un UUIDv7 del instante del recálculo**, la convención de identificadores del repositorio. Nunca es igual a un `Id`, que es UUIDv5 (el nibble de versión es distinto), ni al valor del *backfill*. Por eso una fila que vuelve con el mismo `Id` nunca toma su `Id` ni la ocurrencia que tenía. Un recálculo que se reintenta después de un commit fallido genera otro valor, pero solo existe el que se confirma.
- **Traslado de una fila sin ocurrencia:** la fila nueva toma `previous.OccurrenceId ?? previous.Id`. Así el valor es el mismo corra antes o después el *backfill*. Un traslado del código anterior deja `NULL` en la fila nueva, y el *backfill* la convierte en otra ocurrencia (su propio `Id`). 06 lo acepta porque nada escala mientras conviven las versiones.
- **Lotes de 1 000 filas:** quedan muy por debajo de las 5 000 cerraduras con las que SQL Server escala a la tabla completa, así que los recálculos pueden seguir escribiendo mientras corre el *backfill*. 05 y 06 no fijan un valor.
- **Despliegue con versiones mezcladas (06 ENT-MissingPunch):** esta parte escribe `OccurrenceId` en todos los caminos (alta, traslado y reapertura), pero nada escala ni avisa todavía. No hay escalamiento, no hay evento nuevo y `MissingPunchDetectionJob` no cambia.
  - El migrador corre antes del *swap*, así que la columna existe antes de que corra el código nuevo.
  - Mientras dura el despliegue, el código anterior no conoce la columna. En el alta y el traslado la deja en `NULL`, y en la reapertura conserva el valor anterior. Lo primero lo llena la siguiente corrida del migrador. Lo segundo no importa mientras no exista ningún aviso.
  - El interruptor de plataforma que 06 pide para el escalamiento y su conciliación, apagado mientras conviven las versiones, llega con el escalamiento en 17d-3b. Hasta entonces no hay nada que encender.
- **Sin datos personales:** el log 3 solo lleva dos enteros, sin identificadores de tenant ni de trabajador.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-025, 06 ENT-MissingPunch (una fila nueva es una ocurrencia nueva; un recálculo con los mismos hechos o un reintento la conserva) | `MissingPunchOccurrencesTests.RN_025_a_new_missing_punch_is_a_new_occurrence_of_its_instant_and_a_recalculation_with_the_same_facts_or_a_retry_keeps_it` (unitaria); `MissingPunchTests.RN_025_each_occurrence_has_its_own_key_a_recalculation_or_a_move_keeps_it_and_a_reopening_or_a_return_with_the_same_id_takes_another` (integración) |
| RN-025, 06 (un traslado conserva `OccurrenceId`, `DetectedAtUtc` y `EscalatedAtUtc`, también desde una fila del código anterior) | `MissingPunchOccurrencesTests.RN_025_a_missing_punch_that_moves_to_another_punch_keeps_its_occurrence_its_detection_and_its_escalation`; `MissingPunchTests.RN_025_each_occurrence_…` |
| RN-025, 06 (una reapertura es otra ocurrencia, detectada ahora y sin escalar) | `MissingPunchOccurrencesTests.RN_025_a_missing_punch_that_opens_again_is_a_new_occurrence_detected_then_and_not_escalated`; `MissingPunchTests.RN_025_each_occurrence_…` |
| RN-025, 06 (la fila que vuelve con el mismo `Id` es otra ocurrencia, distinta de la anterior y de su `Id`) | `MissingPunchOccurrencesTests.RN_025_a_missing_punch_deleted_and_brought_back_with_the_same_id_is_a_new_occurrence_and_never_takes_its_id`; `MissingPunchTests.RN_025_each_occurrence_…` |
| 10 BLK-F1-017 (dos faltantes del mismo tipo y día) | `MissingPunchOccurrencesTests.RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences`; `MissingPunchTests.RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences` |
| 06 (*backfill* determinista e idempotente: solo las filas `NULL`, en cada tenant y en lotes; la segunda corrida no cambia nada; RLS sigue aislando) | `MissingPunchOccurrenceBackfillTests.RN_025_the_backfill_gives_each_row_without_an_occurrence_its_id_in_every_tenant_keeps_the_others_and_a_second_run_changes_nothing` |
| 06, 10 BLK-F1-017 (la parte de Attendance del despliegue con versiones mezcladas: filas de la versión anterior y otra corrida del migrador) | `MissingPunchOccurrenceBackfillTests.RN_025_the_deployment_adds_the_occurrence_to_the_rows_of_the_previous_version_and_running_the_migrator_again_fills_what_it_left` |
| 06 ENT-MissingPunch (columna nula e índices), 06 §9 (*expand/contract*) | `AttendanceSchemaTests.RN_025_the_occurrence_of_a_missing_punch_stays_nullable_until_its_contract_and_the_open_and_escalated_rows_have_their_indexes`; `MigrationsModelTests`; gate `tools/check_expand_contract.py` |
| SEC-002 | `MissingPunchTests.SEC_002_the_missing_punches_of_a_tenant_are_neither_seen_nor_touched_by_the_recalculation_of_another` (sin cambios); la sesión del tenant B en la prueba del *backfill* |
| Orden del migrador | `OidcClientRegistrationTests.The_migrator_registers_the_clients_of_the_deployment_and_updates_them_on_the_next_one` (el paso de orden 71 en la lista) |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 409, de ellas 5 nuevas en `Workdays/MissingPunchOccurrencesTests.cs`. Corren `MissingPunches.Reconcile` con un `AttendanceDbContext` que nunca se conecta y leen del `ChangeTracker` las filas borradas y agregadas.
- `Jornada.IntegrationTests`, en local con SQL Server 2022 (Testcontainers):
  - Nuevas: 2 en `MissingPunchTests`, 2 en `MissingPunchOccurrenceBackfillTests` y 1 en `AttendanceSchemaTests`. `OidcClientRegistrationTests` tiene el paso de orden 71 en la lista del migrador.
  - La prueba del *backfill* llena 1 502 filas en el tenant A, más de un lote, y 1 en el tenant B, que está `Offboarding`. Conserva una fila que ya tenía ocurrencia y escalamiento. La segunda corrida devuelve 0, y el paso del migrador después no cambia el `RowVersion` de ninguna fila. La sesión de B no ve ni toca las filas de A.
  - La prueba del despliegue migra `att` a `20261206171646_WorkdayOpenUntil` con su política de RLS y escribe filas como la versión anterior. Después despliega y escribe una fila `NULL` tardía. Al desplegar otra vez, esa fila se llena y las demás no cambian.
  - Clases de Attendance, del migrador y de RLS: `AttendanceSchemaTests`, `MissingPunchDetectionTests`, `MissingPunchOccurrenceBackfillTests`, `MissingPunchTests`, `OidcClientRegistrationTests`, `RecalculateWorkdayTests`, `RecalcQueueTests`, `WorkdayEndToEndTests`, `DailyFactReconciliationTests`, `ReportingDailyFactTests`, `ReportingSchemaTests`, `RlsCoverageTests`, `AppendOnlyTests`, `DatabasePermissionsTests`, `MigrationsModelTests`, `TenantIsolationTests` y `TimeTrackingQueriesTests`. Pasaron 136 de 136 antes de agregar la prueba de esquema; después, `AttendanceSchemaTests` pasó 5 de 5.
  - La suite completa pasó 1 177 de 1 177 (36 min 38 s).
- `Jornada.ArchitectureTests`: 233. `Jornada.Api.Tests`: 311, con `HostsSmokeTests` y `PersonalDataInventoryGateTests`, que componen el migrador.
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias y 0 errores.
- Mutaciones hechas a mano, una a la vez y revertidas. "Unitarias" son las 409 de Attendance; "integración" son las 18 de `MissingPunchTests`, `MissingPunchOccurrenceBackfillTests` y `MissingPunchDetectionTests`.

  | Mutación | Fallan |
  |---|---|
  | (a) La reapertura conserva la ocurrencia anterior (sin `row.OccurrenceId = NewOccurrence(now)`) | Unitarias: 1 (`…_that_opens_again_…`). Integración: 1 (`RN_025_each_occurrence_…`) |
  | (b) El alta, y con ella la fila recreada, toma `OccurrenceId = Id` | Unitarias: 3 (`…_a_new_missing_punch_…`, `…_deleted_and_brought_back_…`, `…_two_missing_punches_…`). Integración: 2 (`RN_025_each_occurrence_…`, `RN_025_two_missing_punches_…`) |
  | (c) El traslado no copia la ocurrencia (queda `NULL`) | Unitarias: 1 (`…_that_moves_…`). Integración: 1 (`RN_025_each_occurrence_…`) |
  | (c2) El traslado toma una ocurrencia nueva | Unitarias: 1 (`…_that_moves_…`). Integración: 1 (`RN_025_each_occurrence_…`) |
  | (d) El *backfill* hace un solo lote | Integración: 1 (`RN_025_the_backfill_gives_…`) |
  | (e) El *backfill* sin `TenantScope` | Integración: las 2 del *backfill*. Sin tenant, el `UPDATE` cambia 0 filas sin error, y las pruebas lo detectan por el conteo |
  | (f) El *backfill* sin el filtro `OccurrenceId == null` | Ninguna aserción falla: el ciclo nunca termina, porque cada sentencia vuelve a tocar 1 000 filas, y la corrida se queda colgada hasta que la detuve. Se detecta por el cuelgue, no por una aserción |

- Comandos:

  ```text
  dotnet restore Jornada.slnx
  dotnet build Jornada.slnx -c Release -warnaserror
  dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build
  dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
  dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.<Clase> …
  python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-017] La ocurrencia de un faltante (17d-3a)"
  python3 tools/check_rf_tests.py
  python3 tools/check_sec_tests.py
  python3 tools/check_expand_contract.py --base origin/main --head HEAD
  python3 tools/check_banned_packages.py
  ```

  La migración se generó con `dotnet ef migrations add MissingPunchOccurrence --project src/Modules/Attendance/Jornada.Modules.Attendance --startup-project tests/Jornada.IntegrationTests --context AttendanceDbContext --output-dir Persistence/Migrations`. Después se hizo `internal`, como las demás.

### Cambios a docs propuestos

- **06 §3.7 ENT-MissingPunch:**
  - El *backfill* corre tenant por tenant en un paso de `Jornada.DbMigrator`, después de las migraciones y en cada corrida, porque RLS no exceptúa al migrador.
  - Se repite volviendo a correr el migrador.
  - El índice transitorio `IX_MissingPunch_WithoutOccurrence`, que se quita con el `NOT NULL`.
  - La ocurrencia nueva es un UUIDv7, y el traslado de una fila sin ocurrencia toma su `Id`.
- **06 §9.1 y 05 §18.4 (orden de `Jornada.DbMigrator`, ADR-016):** entre los esquemas hay pasos de datos idempotentes que corren en cada corrida antes de `db/security`. Hoy son el registro de los clientes OIDC, después de `identity`, y este *backfill*, después de `att`.

### Rollback

Revertir el squash. La migración solo agrega una columna nula y dos índices filtrados, y el código anterior no los usa. Se quitan después con una migración propia, o se dejan hasta el *contract*. El paso del migrador desaparece con el código. Los valores que ya escribieron el código y el *backfill* se quedan en las filas; nada los lee todavía, porque el escalamiento es de 17d-3b. Si después se vuelve a desplegar esta parte, sus filas conservan su ocurrencia. Las que el código anterior escribió entretanto quedan en `NULL` hasta la siguiente corrida del migrador, como en el despliegue con versiones mezcladas.

## 14. El escalamiento de un faltante (parte 17d-3b)

| Qué | Dónde | Cómo |
|---|---|---|
| Plazo en el contrato | `Organization.Contracts/WorkdayPolicies.cs` (`MissingPunchEscalation`), `Organization/Policies/WorkdayPolicyValues.cs` | `P.Attendance.missing_punch_escalation_days` (RN-025, 03 §12.3: 2 por defecto, de 0 a 366) se resuelve como las demás políticas de la jornada: la del nivel más específico del trabajador en la fecha de la jornada (RN-220, RN-222) o el valor por defecto, nunca una constante. Llega como `Duration.FromDays(n)`: `n` periodos de exactamente 24 h. `WorkdayRecords.PolicyVersionsJson` no la incluye, así que el `RuleSetVersion` de las jornadas no cambia y ninguna jornada sube de revisión por esta parte. |
| Interruptor de plataforma | `Attendance/Workdays/MissingPunchEscalationOptions.cs`, `AttendanceModule.AddAttendanceWorker` | `Attendance:MissingPunchEscalation:Enabled` (`bool`, **apagado por defecto** en todos los entornos). Es configuración de la plataforma, no política del tenant (06 ENT-MissingPunch). Apagado, el escalamiento no lee nada, no escala y no publica, en ningún tenant. Solo lo lee el worker, que es donde corre el job. |
| Escaneo | `Attendance/Workdays/MissingPunchEscalator.cs` (`ReadPageAsync`) | Al final de cada corrida de `MissingPunchDetectionJob` (cada 5 min, dentro de su tenant, §8). Lee las filas `Open` con `EscalatedAtUtc IS NULL` y `DetectedAtUtc <= ahora` por el índice filtrado `IX_MissingPunch_Open (TenantId, Status, DetectedAtUtc)`, en páginas de 200 por *keyset* `(DetectedAtUtc, Id)`. Para cada una lee el plazo de su trabajador y su fecha (una vez por trabajador y fecha en la corrida) y se queda con las vencidas: `DetectedAtUtc + días × 24 h <= ahora`, sobre instantes UTC. |
| Revalidación | `MissingPunchEscalator.EscalateAsync` | Antes de escalar, recalcula la fecha con los hechos de ahora (`RecalculateWorkdayCommand`, motivo `MissingPunchEscalationDue`, una vez por trabajador y fecha en la corrida), en su propia transacción y su propio *scope*, como la cola (§6). Así un marcaje tardío o una corrección que todavía no se había recalculado resuelve la fila, que se cierra sin aviso (RN-025), y una fila cuyo marcaje salió de la fecha se borra. Si el recálculo cambia la fila de marcaje (traslado), la ocurrencia y la detección siguen iguales. |
| Escalamiento | `Attendance/Workdays/EscalateMissingPunch.cs` (`EscalateMissingPunchHandler`) | Un comando con su transacción (`TransactionBehavior`). Busca la fila `Open` que lleva esa ocurrencia y esa detección (tras un traslado es otra `Id`). Luego hace un *compare-and-set*: un solo `UPDATE … SET EscalatedAtUtc = ahora, UpdatedAtUtc = ahora WHERE Id = … AND Status = 'Open' AND OccurrenceId = … AND DetectedAtUtc = … AND EscalatedAtUtc IS NULL`. Solo si cambió una fila pide el destinatario y agrega `MissingPunchEscalatedV1` al outbox, que se escribe en la misma transacción. `EscalatedAtUtc` es el instante de la corrida, no el vencimiento. |
| Destinatario | `Organization.Contracts/IOrganizationQueries.GetEscalationRecipientAsync`, `Organization.Contracts/EscalationRecipient.cs`, `Organization/Employees/EscalationRecipients.cs`, `OrganizationQueries` | `ValueTask<EscalationRecipient> GetEscalationRecipientAsync(EmployeeId employee, LocalDate workdayDate, Instant instant, CancellationToken cancellationToken)`. Devuelve `Manager` (0) si el trabajador tiene un jefe directo vigente en el instante (como lo lee `GetDirectManagerAsync`) y ese jefe también era su jefe directo en la fecha de la jornada; `Hr` (1) en cualquier otro caso: sin jefe ahora (una baja termina las asignaciones del trabajador, D38), sin jefe en la fecha, o un jefe que llegó después de la fecha (D63). Hace dos lecturas como máximo. Attendance lo traduce a `MissingPunchRecipient` con los mismos valores. La conciliación de Notifications (21g-2) debe llamar la misma consulta para el aviso que recupere, así que el evento y la conciliación deciden igual. |
| Evento | `Attendance.Contracts/IntegrationEvents/MissingPunchEscalatedV1.cs` | Exactamente los campos de 07 §5.2: `missingPunchId`, `occurrenceId`, `employeeId`, `workdayDate`, `kind` (`MissingPunchKind`, el número de `MissingPunchDetectedV1`), `detectedAt` y `recipient` (`MissingPunchRecipient`: `Manager` = 0, `Hr` = 1). Solo identificadores, una fecha, un tipo, un instante y una categoría: ningún dato personal. En esta parte no tenía consumidor: se declaraba con `AddIntegrationEventWithoutConsumer` (ADR-IMP-008), así que el worker marcaba sus mensajes procesados. (Actualizado en 17g: Notifications lo consume desde 21g-1, [Eduard0corona/ChecadorDigital#442](https://github.com/Eduard0corona/ChecadorDigital/pull/442), que quitó esa línea; su conciliación, 21g-2, recuperará lo que no se entregó.) |
| Fallas | `MissingPunchEscalator` | Una fecha cuya revalidación o escalamiento falla o se rechaza queda para la corrida siguiente; las demás siguen. Los logs 1711 a 1714 llevan solo conteos, el código de error del catálogo o el nombre del tipo de la excepción (revisados en `ReviewedLogParameters`), nunca el trabajador, la fecha ni la ocurrencia. |

### Cómo se enciende

El interruptor sigue la regla de 06 ENT-MissingPunch para el despliegue con versiones mezcladas:

1. Se despliega esta versión con el interruptor apagado. Mientras corra alguna instancia de la versión anterior (que no conoce `OccurrenceId`), se deja apagado.
2. Cuando ya no corre ninguna instancia anterior, se vuelve a correr `Jornada.DbMigrator` del mismo despliegue contra la misma base (§13). Su paso de orden 71 repite el *backfill* y llena las filas que la versión anterior dejó en `NULL`. La evidencia es el log 3 del migrador; en una corrida posterior debe decir 0 filas.
3. Se enciende en las App Settings del worker: `Attendance__MissingPunchEscalation__Enabled=true`, y se reinicia el worker. No es un secreto, así que no va en Key Vault.
4. En la primera corrida de cada tenant, cada fila abierta y vencida escala una vez con el `OccurrenceId` que tiene en ese momento (06). Las que todavía no vencen escalan en la corrida que sigue a su vencimiento.

Para apagarlo se quita la variable (o se pone `false`) y se reinicia el worker: deja de escalar y de publicar, y lo ya escalado conserva su `EscalatedAtUtc`, así que al encenderlo otra vez no se repite.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **0 días significa que el plazo vence en la detección misma.** El catálogo de políticas (`SUPUESTO` de `PolicyCatalog`) define la llave con `Days(0)` (de 0 a 366); 03 §12.3 solo da el valor por defecto (2) y la regla RN-025. Ese mismo `SUPUESTO` usa límite inferior 1 cuando 0 apagaría una regla. Aquí 0 no apaga nada: el faltante escala en la primera corrida después de su detección, revalidado como cualquier otro. `PREGUNTA ABIERTA`: ¿0 debe escalar de inmediato, o el dueño quiere que 0 desactive el escalamiento del tenant (y entonces el límite inferior sería 1 o 0 tendría ese significado explícito en 03 §12.3)?
- `SUPUESTO:` **el interruptor es configuración del entorno (App Settings, 05 §18.5), no una bandera de `plat.FeatureFlag` (05 §18.1), que todavía no existe.** Es el mismo patrón que el correo de las notificaciones (`Notifications:Email`, D58). La conciliación de Notifications (BLK-F1-021) trae su propio interruptor. `PREGUNTA ABIERTA`: ¿se acepta App Settings, o el dueño prefiere esperar a `plat.FeatureFlag`?
- `SUPUESTO:` **el alcance del jefe sobre una fecha pasada (D63) es el que leen los reportes** (D54 DD-1 con las reglas de D63, `ReportReach` de Reporting): el trabajador está hoy en su equipo y ese jefe era el jefe de la fecha. Un jefe que fue el jefe de la fecha, dejó de serlo y hoy lo es otra vez (M → X → M) cuenta como jefe de la fecha, igual que en los reportes. `PREGUNTA ABIERTA`: ¿D63 quiere eso, o el regreso del jefe no debe devolverle el alcance sobre los días que no fueron suyos sin interrupción?
- **El destinatario se decide al escalar**, con los hechos de ese instante (la baja o el traslado que ya ocurrieron), no al detectar. Es una categoría de enrutamiento, nunca una autorización: Notifications revalida el destinatario al entregar (RN-025).
- **La regla del destinatario vive en Organization.** Así la usan Attendance al escalar y la conciliación de Notifications (21g-2) al recuperar un aviso cuyo evento se perdió, sin duplicar la lógica y sin que Attendance guarde la categoría.
- **El único guardián contra el doble evento es el *compare-and-set*.** No hay una lectura previa de `EscalatedAtUtc` en el comando: el `UPDATE` elige su fila con bloqueos de actualización también con `READ_COMMITTED_SNAPSHOT`, así que de dos corridas sobre la misma ocurrencia la segunda espera a la primera y luego no encuentra la fila sin escalar. La prueba de la carrera falla si se quita la condición `EscalatedAtUtc IS NULL` (mutación (a)).
- `SUPUESTO:` **una fila sin `OccurrenceId` no escala.** La escribió la versión anterior y 06 enciende el escalamiento solo después de repetir el *backfill*. Si aun así aparece una (por ejemplo, si se encendió antes de tiempo), espera a la siguiente corrida del migrador, que le da su ocurrencia, y entonces escala una vez. Se cuenta en el log 1712 (Warning) sin nombrarla. Coincide con 17d-3c (§15): las consultas de la conciliación tampoco devuelven filas sin ocurrencia.
- `SUPUESTO:` **una fila abierta cuyo trabajador no tiene políticas en su fecha no escala.** Es un trabajador que ya no está colocado en esa fecha, por ejemplo por una baja retroactiva anterior a la fecha de la jornada. El siguiente recálculo de esa fecha borra la fila (§7). Se cuenta en el log 1711. `PREGUNTA ABIERTA`: RN-025 dice que una baja no excluye el faltante y que se escala a RH. Eso se cumple con una baja cuyo último día es la fecha de la jornada o posterior (prueba con los módulos reales). Con una baja retroactiva anterior a la fecha, la jornada ya no pertenece a ninguna relación y el recálculo borra el faltante. ¿Debe escalar a RH de todos modos?
- **La revalidación es el recálculo de la fecha**, no una consulta aparte: es el mismo camino que resuelve, traslada o borra la fila en cualquier otro momento (§7, §13), así que la decisión de "sigue abierto" no tiene otra versión. Se hace una vez por trabajador y fecha en cada corrida; dos ocurrencias de la misma fecha la comparten.
- **Costo del escaneo:** cada corrida lee todas las filas abiertas sin escalar, también las que aún no vencen, porque el plazo depende de la política de cada trabajador y fecha (0 es válido, así que no hay un límite inferior común). El índice de 06 no incluye `EscalatedAtUtc`, así que las filas abiertas ya escaladas se descartan con una búsqueda por clave. La política se lee una vez por trabajador y fecha en la corrida. `PREGUNTA ABIERTA`: si el volumen de faltantes abiertos lo pide, ¿se acepta incluir `EscalatedAtUtc` en el índice o filtrar el índice por `EscalatedAtUtc IS NULL` (cambio a 06)?
- **Log 1711 a 1714:** 1710 queda libre; 1707 es `MissingPunchDetectionSchedule` y 1708 y 1709 son de Reporting.
- **Sin migración:** las columnas y los índices ya existen desde 17b y 17d-3a.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-025, D59 (plazo de 48 h por defecto desde `DetectedAtUtc`: no a las 47:59, sí a las 48:00, una sola vez) | `MissingPunchEscalationTests.RN_025_with_the_default_of_2_days_a_missing_punch_is_due_48_h_after_its_detection_and_not_a_minute_before` (unitaria, 3 casos); `MissingPunchEscalationTests.RN_025_with_the_default_of_2_days_a_missing_punch_escalates_at_48_h_from_its_detection_not_at_47_59_and_only_once` (integración) |
| RN-025 (valor 3 del tenant: no a las 48 h, sí a las 72 h) | `…RN_025_with_3_days_of_the_tenant_it_is_not_due_at_48_h_and_is_at_72_h` (unitaria); `…RN_025_with_3_days_of_the_tenant_a_missing_punch_does_not_escalate_at_48_h_and_does_at_72_h` (integración); `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_come_from_the_most_specific_level_on_its_date_and_a_worker_not_placed_on_it_has_none` (valor 3 por empresa); `WorkdayPolicyValuesTests` |
| RN-025 (24 h exactas sobre UTC, no días de calendario; 0 días) | `…RN_025_the_deadline_counts_periods_of_24_h_over_UTC_instants_never_days_of_the_calendar_of_the_worker` (Tijuana, cambio de horario); `…RN_025_zero_days_make_the_detection_itself_the_deadline`; `WorkdayPolicyValuesTests.RN_025_an_escalation_of_zero_days_is_a_deadline_equal_to_the_detection` |
| RN-025 (corrida a las 48 h + 4 min: base `DetectedAtUtc`, `EscalatedAtUtc` = instante de la corrida) | `MissingPunchEscalationTests.RN_025_a_run_4_minutes_after_the_deadline_counts_it_from_the_detection_and_records_the_instant_of_the_run` |
| 06 ENT-MissingPunch (interruptor de plataforma apagado: nada escala ni se publica) | `MissingPunchEscalationTests.RN_025_while_the_switch_of_the_platform_is_off_nothing_escalates_and_nothing_is_published`; `…RN_025_the_switch_of_the_platform_is_off_without_configuration_and_on_only_when_the_configuration_turns_it_on` (unitaria) |
| RN-025 (revalidación: resuelto antes de la corrida → se cierra sin aviso) | `MissingPunchEscalationTests.RN_025_a_missing_punch_whose_exit_arrived_before_the_run_is_resolved_by_the_revalidation_and_closes_without_a_notice` |
| D59 (una vez por ocurrencia: dos corridas, una sola publicación) | `MissingPunchEscalationTests.RN_025_two_runs_that_read_the_same_occurrence_publish_it_once` (determinista); `…RN_025_concurrent_runs_of_the_detection_publish_each_occurrence_once` (4 corridas a la vez con `READ_COMMITTED_SNAPSHOT`) |
| 06 (un traslado conserva la detección como base y el escalamiento de su ocurrencia; el evento lleva la fila que la tiene al escalar) | `MissingPunchEscalationTests.RN_025_a_move_keeps_the_detection_as_the_base_of_the_deadline_and_the_moved_row_keeps_the_escalation_of_its_occurrence` |
| 10 BLK-F1-017 (dos faltantes del mismo tipo y día: dos ocurrencias, dos eventos) | `MissingPunchEscalationTests.RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences_and_escalate_twice` |
| RN-025, 06 (una reapertura es otra ocurrencia y escala otra vez desde su nueva detección) | `MissingPunchEscalationTests.RN_025_a_missing_punch_that_opens_again_is_another_occurrence_and_escalates_again_from_its_new_detection` |
| 06 (versiones mezcladas: una fila `NULL` no escala; tras el *backfill*, exactamente un evento) | `MissingPunchEscalationTests.RN_025_a_row_the_previous_version_left_without_an_occurrence_waits_for_the_backfill_and_then_escalates_once` |
| D63, RN-025 (jefe con alcance → `Manager`; jefe que llegó después de la fecha, baja o sin jefe → `Hr`) | `EscalationRecipientsTests` (unitarias de Organization); `MissingPunchEscalationTests.D63_the_escalation_goes_to_the_direct_manager_whose_scope_covers_the_date_of_the_workday_and_otherwise_to_HR` (4 casos); `StructureEndpointsEscalationRecipientTests.D63_an_escalation_goes_to_the_manager_of_now_only_for_a_date_in_their_scope_and_to_HR_after_a_termination_or_without_one` (consulta real con asignaciones, cambio de jefe y baja por la API); `…D63_the_category_of_the_event_is_the_one_Organization_decides_with_the_same_values` (unitaria) |
| RN-025 (una baja escala a RH, no se omite), con los módulos reales | `WorkdayEndToEndTests.RN_025_a_missing_exit_escalates_48_h_after_its_detection_to_the_manager_of_its_date_and_the_one_of_a_terminated_worker_to_HR` |
| SEC-002 | `MissingPunchEscalationTests.SEC_002_each_tenant_escalates_only_its_own_missing_punches`; el caso del tenant B en `StructureEndpointsEscalationRecipientTests.D63_…` |
| 07 §5.2, 08 (evento sin datos personales) | `…RN_025_the_escalation_carries_identifiers_a_date_a_kind_an_instant_and_a_category_and_no_personal_data` (unitaria); cada prueba de integración comprueba que el *payload* tiene exactamente los siete campos; `ArchitectureRules` R7 |
| ADR-IMP-008 (evento sin consumidor hasta 21g-1) | `WorkerIntegrationEventsTests` (`Jornada.Api.Tests`); la prueba con los módulos reales ve los mensajes procesados sin error |

No se acredita ningún CA: los nombres de las pruebas no llevan ids `RF_…`, y `tools/gates/implemented-*.txt` no cambia.

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 428 sobre `main` con 17d-3c (419 antes), de ellas 10 casos nuevos en `Workdays/MissingPunchEscalationTests.cs` (el plazo, el cambio de horario, 0 días, el instante leído de SQL, la categoría de Organization, los campos del evento y el interruptor). Tres archivos solo agregan el plazo a sus `WorkdayPolicies`.
- `Jornada.Modules.Organization.Tests`: 684, de ellas 3 nuevas: 2 en `Employees/EscalationRecipientsTests.cs` y 1 en `WorkdayPolicyValuesTests` (0 días). La prueba de las llaves ahora espera diez.
- `Jornada.Modules.TimeTracking.Tests` (475) y `Jornada.Modules.Reporting.Tests` (558): sus dobles de `IOrganizationQueries` agregan la consulta nueva, que no usan.
- `Jornada.ArchitectureTests`: 233, con los dos parámetros de log nuevos en `ReviewedLogParameters`. `Jornada.Api.Tests`: 311, con `WorkerIntegrationEventsTests` (el evento declarado sin consumidor).
- `Jornada.IntegrationTests`, en local con SQL Server 2022 (Testcontainers):
  - Nuevas: 16 en `MissingPunchEscalationTests` (12 métodos; el de D63 tiene 4 casos), 1 en `WorkdayEndToEndTests` (con los módulos reales: jefe asignado y baja por la API) y 1 en `StructureEndpointsTests` (la consulta de Organization con asignaciones, cambio de jefe, baja y otro tenant). `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_…` lee además el valor 3 de la empresa. `WorkdayWorld` lee el plazo de `EscalationDays` y responde el jefe directo de `Managers`.
  - Las de `MissingPunchEscalationTests` leen el *outbox* y comprueban que cada `MissingPunchEscalatedV1` tiene exactamente los siete campos.
  - Clases de Attendance, del outbox y de RLS: `MissingPunchEscalationTests`, `MissingPunchTests`, `MissingPunchDetectionTests`, `MissingPunchOccurrenceBackfillTests`, `OutboxTests`, `OutboxPermissionsTests`, `RlsCoverageTests`, `AttendanceSchemaTests`, `WorkdayEndToEndTests`, `RecalcQueueTests` y `RecalculateWorkdayTests`: 113 de 113. Después de mover la regla del destinatario a Organization: `MissingPunchEscalationTests`, la prueba con los módulos reales, la de D63 y la de las políticas, 19 de 19.
  - La suite completa, sobre `main` con 17d-3c: 1203 de 1203 (38 min 49 s).
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias y 0 errores.
- Mutaciones hechas a mano, una a la vez y revertidas. "Unitarias" son las 419 de Attendance antes de rebasar sobre 17d-3c (o las 684 de Organization en (f)); "integración" son las 16 de `MissingPunchEscalationTests` (más la de D63 de `StructureEndpointsTests` y la de los módulos reales en (f)). De (a) a (e) se hicieron antes de mover la regla del destinatario a Organization; ese cambio no toca el código que mutan.

  | Mutación | Fallan |
  |---|---|
  | (a) El *compare-and-set* sin `EscalatedAtUtc IS NULL` | Integración: 2 (`RN_025_two_runs_that_read_the_same_occurrence_publish_it_once`, `RN_025_concurrent_runs_of_the_detection_publish_each_occurrence_once`). Las demás pasan porque el escaneo ya descarta las filas escaladas: el guardián del doble evento es solo el *compare-and-set*, y solo las carreras lo prueban |
  | (b) Días de calendario: el plazo cuenta desde el inicio del día UTC de la detección | Unitarias: 4 (el caso de 47:59, 3 días, 0 días, Tijuana). Integración: 4 (2 días, 3 días, la reapertura, SEC-002) |
  | (c1) `EscalatedAtUtc` toma el vencimiento y no el instante de la corrida | Integración: 1 (`RN_025_a_run_4_minutes_after_the_deadline_…`) |
  | (c2) El evento lleva el instante de la corrida como `detectedAt` | Integración: 6 (2 días, 3 días, 48 h + 4 min, el traslado, la reapertura, la fila de la versión anterior) |
  | (d) Sin la revalidación | Integración: 2 (`RN_025_a_missing_punch_whose_exit_arrived_before_the_run_…`, `RN_025_a_move_keeps_…`, que espera el traslado hecho por la revalidación) |
  | (e) Sin el interruptor | Integración: 1 (`RN_025_while_the_switch_of_the_platform_is_off_…`) |
  | (f) Organization devuelve `Manager` siempre que hay un jefe ahora | Unitarias: 1 (`EscalationRecipientsTests.D63_…`). Integración: 2 (el caso "arrived after the date" de `MissingPunchEscalationTests.D63_…` y `StructureEndpointsEscalationRecipientTests.D63_…`); la de los módulos reales pasa, porque sus dos casos no distinguen la mutación |

- Comandos:

  ```text
  dotnet build Jornada.slnx -c Release -warnaserror
  dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build
  dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build
  dotnet test --project tests/Jornada.Modules.TimeTracking.Tests -c Release --no-build
  dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build
  dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
  dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.<Clase> …
  python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-017] El escalamiento de un faltante (17d-3b)"
  python3 tools/check_rf_tests.py
  python3 tools/check_sec_tests.py
  python3 tools/check_expand_contract.py --base origin/main --head HEAD
  python3 tools/check_banned_packages.py
  ```

### Cambios a docs propuestos

- **03 §12.3 (`Attendance.missing_punch_escalation_days`):** qué significa 0 (aquí: el plazo vence en la detección).
- **05 §18.5 y 06 ENT-MissingPunch (despliegue con versiones mezcladas):** el nombre del interruptor, `Attendance:MissingPunchEscalation:Enabled`, que vive en las App Settings del worker, y el procedimiento para encenderlo (volver a correr el migrador y después encenderlo).
- **05 §3.4 (`IOrganizationQueries`):** la consulta `GetEscalationRecipientAsync` (empleado, fecha de la jornada, instante → `Manager` o `Hr`), que comparten Attendance y la conciliación de Notifications.
- **D63 o RN-025:** cómo cuenta el alcance de un jefe que regresa (M → X → M) y si una baja retroactiva anterior a la fecha de la jornada debe escalar a RH aunque el recálculo borre el faltante.

### Rollback

Revertir el squash. No hay migración: las columnas y los índices son de 17b y 17d-3a. Antes de revertir conviene apagar el interruptor (quitar la variable y reiniciar el worker), así que no se escriben eventos nuevos. Las filas ya escaladas conservan `EscalatedAtUtc`; solo las leen las consultas de 17d-3c (§15). Los mensajes `MissingPunchEscalatedV1` que el worker ya marcó procesados se quedan en el outbox como historia; uno pendiente se queda sin procesar como un tipo que el worker no conoce, hasta que se vuelva a desplegar. (Actualizado en 17g: desde 21g-1, [Eduard0corona/ChecadorDigital#442](https://github.com/Eduard0corona/ChecadorDigital/pull/442), Notifications consume el evento y llama `GetEscalatedOccurrenceAsync` al entregar un aviso, así que revertir esta parte exige revertir antes 21g-1; las páginas las leerá la conciliación de 21g-2.) Si el interruptor nunca se encendió, no queda nada atrás.

## 15. Las consultas de conciliación (parte 17d-3c)

La conciliación de RN-025 es de Notifications (BLK-F1-021, 05 §9.2 `MissingPunchNoticeReconciliationJob`) y pide los datos a Attendance por un contrato de `IAttendanceQueries`, sin leer `att.MissingPunch` ni reproducir el outbox (D59). Esta parte agrega ese contrato. No escala, no publica y no agrega tablas ni migraciones: el escalamiento, `MissingPunchEscalatedV1`, la política y el interruptor de plataforma son de 17d-3b.

| Qué | Dónde | Cómo |
|---|---|---|
| Contrato | `Attendance.Contracts/IAttendanceQueries.cs`, `Attendance.Contracts/EscalatedOccurrences.cs` | Dos métodos nuevos. `ListEscalatedOccurrencesAsync(Interval escalated, EscalatedOccurrenceCursor? after, int limit, CancellationToken)` da una página (`EscalatedOccurrencePage`: las ocurrencias y `Next`). `GetEscalatedOccurrenceAsync(Guid occurrence, CancellationToken)` da el estado de una ocurrencia (`EscalatedOccurrenceState`: `Open` con la ocurrencia, o `Closed`). |
| Ocurrencia | `EscalatedOccurrence` | `MissingPunchId`, `OccurrenceId`, `EmployeeId`, `WorkdayDate`, `Kind` (`MissingPunchKind`), `DetectedAt` y `EscalatedAt`: los campos de `MissingPunchEscalatedV1` (07 §5.2) menos `recipient`, más el instante del escalamiento. Solo identificadores, la fecha, el tipo y dos instantes. `Position` es su lugar en el orden de las páginas. |
| Cursor | `EscalatedOccurrenceCursor(EscalatedAt, OccurrenceId)` | El punto de control de 06 ENT-MissingPunchReconciliation (`EscalatedAtUtc` y `OccurrenceId`). Una página empieza estrictamente después de él. Las ocurrencias se comparan como SQL Server ordena `uniqueidentifier` (primero sus últimos seis bytes), así que solo las compara la consulta. |
| Página | `AttendanceQueries`, `EscalatedOccurrenceQueries.ListAsync` | Filas con `Status = 'Open'`, `EscalatedAtUtc IS NOT NULL` y `OccurrenceId IS NOT NULL`, con `EscalatedAtUtc` dentro de la ventana (inicio incluido y fin excluido; un `Interval` sin inicio o sin fin no tiene límite de ese lado), después del cursor y en el orden `(EscalatedAtUtc, OccurrenceId)`. Toma `limit + 1` filas para saber si sigue otra página: `Next` es la posición de la última cuando la hay, y `null` cuando la página llegó al final de la ventana. `limit` va de 1 a `EscalatedOccurrencePage.MaxLimit` (200, la página más grande de 07 §1.5). |
| Estado de una ocurrencia | `EscalatedOccurrenceQueries.GetAsync` | `Open` si una fila del tenant la lleva abierta y escalada, también si la fila se trasladó (el traslado conserva la ocurrencia y cambia `MissingPunchId`). `Closed` si se resolvió, si se reabrió como otra ocurrencia, si su fila se borró porque el faltante dejó de aplicar o si el tenant no la conoce. |
| Uso por la conciliación | — (BLK-F1-021) | La inicial pide `[, corte)`, la periódica `[corte − margen, ahora − margen)` y el recorrido de respaldo no pone límites. Cada una avanza desde su propio punto de control, que es la `Position` de la última ocurrencia que procesó. |
| Inyección | `AttendanceQueries` | Recibe `ITenantContext` para fallar sin tenant (ver abajo). `AttendanceModule` no cambia. |

### Forma de las consultas e índice

Las dos leen `IX_MissingPunch_Escalated (TenantId, EscalatedAtUtc, OccurrenceId) WHERE Status = 'Open' AND EscalatedAtUtc IS NOT NULL` (06 ENT-MissingPunch, 17d-3a):

- El predicado repite el filtro del índice con literales. `AttendanceVocabulary.Open` es una constante, así que EF escribe `[m].[Status] = 'Open'`. Con un parámetro en su lugar, SQL Server no podría usar el índice filtrado.
- **Página:** `SELECT TOP(@p) … WHERE <tenant> AND [Status] = 'Open' AND [EscalatedAtUtc] IS NOT NULL AND [OccurrenceId] IS NOT NULL AND [EscalatedAtUtc] >= @from AND [EscalatedAtUtc] < @to AND [EscalatedAtUtc] >= @at AND ([EscalatedAtUtc] > @at OR [OccurrenceId] > @occurrence) ORDER BY [EscalatedAtUtc], [OccurrenceId]`. El cursor también se escribe como rango (`>= @at`), así que la página es un *seek* desde el cursor. El `ORDER BY` coincide con las llaves del índice, así que no hay *sort*.
- **Estado:** `SELECT TOP(1) … WHERE <tenant> AND [Status] = 'Open' AND [EscalatedAtUtc] IS NOT NULL AND [OccurrenceId] IS NOT NULL AND [OccurrenceId] = @occurrence ORDER BY [EscalatedAtUtc], [Id]`. Es un *seek* del tenant en el mismo índice, y la ocurrencia se compara como predicado residual (ver el `SUPUESTO`).
- **Evidencia:** el plan que SQL Server ejecuta (`SET STATISTICS XML ON`) para el comando que escribe EF, con 40 000 filas de un tenant (800 abiertas y escaladas). La página con ventana, la del recorrido de respaldo y la consulta del estado son un `Index Seek` de `IX_MissingPunch_Escalated`, sin `Clustered Index Scan` y sin `Sort`. El prefijo del *seek* es el `TenantId` de la sesión (el predicado de RLS).
- Con pocas filas (5 000 en total y páginas de 200), el optimizador prefiere recorrer la tabla y ordenar: es una decisión de costo, no de forma. La prueba usa un volumen con historia, que es el caso real.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **una fila sin ocurrencia (`OccurrenceId IS NULL`) queda fuera de las páginas y del estado.** Son las filas escritas antes de la columna o por el código anterior mientras conviven las versiones. No pueden estar escaladas: 06 mantiene el escalamiento apagado hasta que el *backfill* les da su ocurrencia. Después del *backfill* (`OccurrenceId = Id`) se leen como cualquier otra. Leerlas como `?? Id` pondría en las páginas una llave que ningún evento lleva y que el *backfill* todavía podría cambiar. **Dependencia de 17d-3b:** el escalamiento publica la ocurrencia de la fila, así que solo escala filas que la tienen.
- `SUPUESTO:` **la ocurrencia no lleva `recipient`.** 06 ENT-MissingPunch no guarda la categoría de enrutamiento: 17d-3b la calcula al escalar y la publica en el evento. RN-025 y D63 piden que Notifications revalide el destinatario y su alcance al entregar con los contratos de Organization. La conciliación construye el aviso con lo mismo que revalida. Ver la `PREGUNTA ABIERTA` sobre `RecipientCategory`.
- `SUPUESTO:` **el estado de una ocurrencia se lee en el mismo índice filtrado.** Su llave no empieza con `OccurrenceId`, así que la consulta hace un *seek* de las filas del tenant y compara la ocurrencia de cada una. Recorre solo las abiertas y escaladas del tenant, nunca las resueltas ni las recientes, y lee la fila completa solo de la que coincide. 06 no lista un índice por ocurrencia. Agregar uno sería una migración *expand* propia y tocaría el *snapshot* del modelo que 17d-3b también podría tocar. Ver la `PREGUNTA ABIERTA` sobre el volumen.
- `SUPUESTO:` **una ocurrencia abierta que todavía no se escala se lee `Closed`.** El estado responde por ocurrencias escaladas, que son las únicas que Notifications conoce, por el evento o por las páginas. Una ocurrencia escalada no vuelve a quedar abierta sin escalar: la reapertura es otra ocurrencia, y el traslado copia `EscalatedAtUtc` junto con `OccurrenceId` (17d-3a). Por eso, una vez cerrada, nunca vuelve a leerse `Open`.
- `SUPUESTO:` **sin tenant en el *scope*, las dos consultas lanzan `InvalidOperationException`.** El filtro de EF y RLS no devolverían filas, y eso se leería como que todas las ocurrencias están cerradas: Notifications cerraría avisos que siguen en pie. Es lo que hacen los demás lectores de un tenant (`RecipientQueries`, `ListLegalHolds`).
- **Los límites de la ventana y el instante del cursor se redondean hacia arriba al milisegundo.** La columna es `datetime2(3)` (06 §1). Con el instante tal cual, EF manda el parámetro con escala 3 y SqlClient lo recorta, así que un límite entre dos milisegundos se movería y la ventana tomaría o dejaría una fila de más. La mutación (d) lo muestra. Comparar con el primer milisegundo igual o posterior al instante da el mismo resultado que comparar con el instante. Un cursor entre dos milisegundos queda después de toda fila escalada en o antes de él, cualquiera que sea su ocurrencia.
- **Filas confirmadas entre páginas (RN-025).** Una página lee lo confirmado cuando corre. Una fila confirmada delante del cursor sale en una página posterior. Una confirmada detrás (su `EscalatedAtUtc` se toma antes de su *commit*) no sale en esta vuelta, pero la siguiente, que empieza desde el principio, sí la lee. Una fila resuelta entre páginas ya no sale. Una trasladada conserva su lugar, porque conserva la ocurrencia y el escalamiento.
- **Si dos filas llevan la misma ocurrencia** (el código anterior puede dejar eso, 06), las páginas dan las dos y la llave del aviso las une. El estado lee la que se escaló primero y, si empatan, la de menor `Id`.
- **Sin datos personales.** Las consultas no escriben logs. El contrato solo lleva identificadores, la fecha, el tipo y dos instantes.

### `PREGUNTA ABIERTA`

1. **`RecipientCategory` de un aviso que crea la conciliación.** 06 ENT-MissingPunchEscalationNotice exige `RecipientCategory` (`Manager` o `Hr`), pero `att.MissingPunch` no guarda la categoría del evento. Se supone que Notifications la calcula al entregar, con los contratos de Organization y la misma regla de 17d-3b (`Manager` si hay un jefe directo vigente con alcance sobre la fecha y `Hr` si no lo hay). ¿Lo confirma el dueño, o Attendance debe exponerla, persistiéndola en una columna nueva o recalculándola en la consulta?
2. **Índice por ocurrencia.** El estado de una ocurrencia recorre las filas abiertas y escaladas del tenant en `IX_MissingPunch_Escalated`. Un faltante que nadie corrige sigue abierto, así que con los años ese conjunto puede crecer a decenas de miles de filas por tenant. ¿Se agrega entonces `(TenantId, OccurrenceId) WHERE Status = 'Open' AND EscalatedAtUtc IS NOT NULL` como migración *expand*, o se fija un umbral de volumen para decidirlo?

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-025 Conciliación (páginas por `(EscalatedAtUtc, OccurrenceId)`, con empates en `EscalatedAtUtc` y el orden de SQL Server) | `EscalatedOccurrencesTests.RN_025_the_pages_hold_only_the_open_and_escalated_occurrences_by_their_escalation_and_then_their_occurrence_as_sql_server_sorts_it`; `EscalatedOccurrenceQueriesTests.RN_025_a_page_repeats_the_filter_of_the_index_with_literals_and_goes_in_the_order_of_its_keys` (unitaria) |
| RN-025 (solo ocurrencias abiertas y escaladas: no resueltas, no sin escalar, no de otro tenant) | `EscalatedOccurrencesTests.RN_025_the_pages_hold_only_…` |
| RN-025 (páginas sin huecos ni duplicados, filas escritas entre páginas, la vuelta siguiente lee lo que quedó detrás, `Next` en la última página) | `EscalatedOccurrencesTests.RN_025_the_pages_read_every_occurrence_once_across_ties_and_with_rows_written_between_them` |
| RN-025 (ventana `[inicio, fin)` de la inicial, la periódica y el recorrido de respaldo, entre milisegundos) | `EscalatedOccurrencesTests.RN_025_the_window_takes_its_start_and_leaves_out_its_end_also_between_two_milliseconds_and_either_can_be_open`; `EscalatedOccurrenceQueriesTests.RN_025_an_instant_is_compared_at_the_first_millisecond_at_or_after_it_as_the_column_keeps_it`, `…_a_cursor_between_two_milliseconds_…`, `…_the_backup_pass_from_the_beginning_…` (unitarias) |
| RN-025 Entrega ("revalida que la ocurrencia siga abierta"): abierta, trasladada, resuelta, reabierta (la anterior cerrada y la nueva abierta al escalar) | `EscalatedOccurrencesTests.RN_025_an_occurrence_reads_open_while_a_row_carries_it_open_and_escalated_also_after_a_move_and_closed_once_resolved_or_opened_again` (con el recálculo real) |
| RN-025, 06 (fila borrada porque el faltante dejó de aplicar) | `EscalatedOccurrencesTests.RN_025_an_occurrence_whose_row_was_deleted_because_its_missing_punch_no_longer_stands_reads_closed` |
| 06 ENT-MissingPunch (filas sin ocurrencia hasta el *backfill*, `SUPUESTO`) | `EscalatedOccurrencesTests.RN_025_a_row_without_an_occurrence_is_left_out_until_the_backfill_gives_it_its_id` |
| 06 ENT-MissingPunch (índice filtrado de la conciliación) | `EscalatedOccurrencesTests.RN_025_the_pages_and_the_lookup_of_an_occurrence_read_the_filtered_index_of_the_reconciliation`; `EscalatedOccurrenceQueriesTests.RN_025_the_lookup_of_an_occurrence_reads_the_same_filter_by_its_occurrence` (unitaria) |
| SEC-002 (aislamiento: otro tenant no pagina ni consulta las ocurrencias; RLS sin el filtro de EF; sin tenant falla) | `EscalatedOccurrencesTests.SEC_002_a_tenant_neither_pages_nor_looks_up_the_occurrences_of_another`; `EscalatedOccurrenceQueriesTests.SEC_002_without_a_tenant_in_the_scope_it_fails_instead_of_reading_every_occurrence_as_closed` (unitaria); `RlsCoverageTests` (sin cambios) |
| Página acotada | `EscalatedOccurrenceQueriesTests.RN_025_a_page_is_bounded` (0, −1 y 201) |

Las pruebas no acreditan RF ni CA. La entrega del aviso y la conciliación misma son de BLK-F1-021.

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 418, de ellas 9 nuevas en `Attendance/EscalatedOccurrenceQueriesTests.cs`. Revisan el SQL que escribe EF para SQL Server sin conectarse (`ToQueryString`), el redondeo al milisegundo y los argumentos que rechaza.
- `Jornada.IntegrationTests`, en local con SQL Server 2022 (Testcontainers) y RLS activo: 8 nuevas en `EscalatedOccurrencesTests`.
  - Las filas de las páginas se siembran con SQL en la sesión de cada tenant. Las ocurrencias están hechas para que el orden de SQL Server (el último grupo) no sea el de .NET (el primer grupo), y las filas de cada empate están en la tabla en el orden contrario (su `Id` es la llave agrupada).
  - El orden y las páginas se comprueban dos veces: por el contrato, y con el mismo comando de EF forzando la tabla por su índice agrupado (`OPTION (TABLE HINT([m], INDEX([PK_MissingPunch])))`). Así el orden sale solo de la consulta y no de las llaves del índice filtrado.
  - El estado de una ocurrencia se prueba con el recálculo real (`WorkdayWorld`, como `MissingPunchTests`): detección, escalamiento (un `UPDATE` de `EscalatedAtUtc`, como lo dejará 17d-3b), traslado, resolución, reapertura y borrado.
  - Con `--filter-class`, 13 clases: 135 de 135 en 5 min 20 s. Son `EscalatedOccurrencesTests`, `RlsCoverageTests`, `TenantIsolationTests`, `MissingPunchTests`, `MissingPunchOccurrenceBackfillTests`, `MissingPunchDetectionTests`, `AttendanceSchemaTests`, `RecalculateWorkdayTests`, `WorkdayEndToEndTests`, `ReportingDailyFactTests`, `DailyFactReconciliationTests`, `MigrationsModelTests` y `ExportGenerationTests`. No se corrió la suite completa.
- `Jornada.Modules.Reporting.Tests`: 558, sin cambios (su doble de `IAttendanceQueries` lanza `NotSupportedException` en los métodos nuevos). `Jornada.ArchitectureTests`: 233. `Jornada.Api.Tests`: 311 (componen los hosts; `ITenantContext` es el `AmbientTenantContext` que registra la persistencia de cada host).
- `dotnet build Jornada.slnx -c Release -warnaserror` (también con `--no-incremental`): 0 advertencias y 0 errores.
- Mutaciones hechas a mano, una a la vez y revertidas, en `EscalatedOccurrenceQueries.cs`. "Unitarias" son las 9 de `EscalatedOccurrenceQueriesTests` e "integración" las 8 de `EscalatedOccurrencesTests`.

  | Mutación | Fallan |
  |---|---|
  | (a) Ordenar solo por `EscalatedAtUtc` (sin `ThenBy(OccurrenceId)`) | Unitarias: 1 (`…_a_page_repeats_the_filter_…`). Integración: 2 (`…_by_their_escalation_and_then_their_occurrence_…`, `…_read_every_occurrence_once_…`), por la lectura forzada por el índice agrupado. Sin ella, el plan lee `IX_MissingPunch_Escalated`, cuyas llaves ya desempatan por `OccurrenceId`, y la integración no lo notaba: el `ORDER BY` es lo que garantiza el orden con cualquier plan. |
  | (b) Quitar el filtro `Status = 'Open'` | Unitarias: 3 (las tres que leen el SQL). Integración: 4 (`…_only_the_open_and_escalated_…`, `…_read_every_occurrence_once_…`, `…_reads_open_while_a_row_carries_it_…` y `…_read_the_filtered_index_…`, porque sin el filtro SQL Server ya no puede usar el índice filtrado) |
  | (c) El cursor con `>=` en lugar de `>` en la ocurrencia | Unitarias: 1 (`…_a_page_repeats_the_filter_…`). Integración: 2 (`…_read_every_occurrence_once_…`, que repite la última ocurrencia de cada página, y `…_the_window_takes_its_start_…`) |
  | (d) Sin redondear al milisegundo (`instant.ToDateTimeUtc()`) | Unitarias: 2 (`…_compared_at_the_first_millisecond_…`, `…_a_cursor_between_two_milliseconds_…`). Integración: 1 (`…_the_window_takes_its_start_…`, con los límites entre dos milisegundos) |
  | (e) Quitar `OccurrenceId IS NOT NULL` | Unitarias: 3. Integración: 1 (`…_a_row_without_an_occurrence_…`) |

- Comandos:

  ```text
  dotnet build Jornada.slnx -c Release -warnaserror
  dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build
  dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build
  dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
  dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.EscalatedOccurrencesTests --filter-class Jornada.IntegrationTests.RlsCoverageTests …
  python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-017] Las consultas de conciliación de un faltante escalado (17d-3c)"
  python3 tools/check_rf_tests.py
  python3 tools/check_sec_tests.py
  python3 tools/check_expand_contract.py --base origin/main --head HEAD
  python3 tools/check_banned_packages.py
  ```

### Cambios a docs propuestos

- **06 ENT-MissingPunch:** precisar que la conciliación y la revalidación del aviso leen solo filas con `OccurrenceId`, y que las que siguen en `NULL` entran después del *backfill*. Si se responde la pregunta 2, agregar el índice por ocurrencia.
- **06 ENT-MissingPunchEscalationNotice:** decir de dónde sale `RecipientCategory` cuando el aviso lo crea la conciliación (pregunta 1).

### Rollback

Revertir el squash. No hay migración ni cambio de datos: el contrato solo lee. Cuando se fusionó nada lo consumía, porque la conciliación es de BLK-F1-021. (Actualizado en 17g: desde 21g-1, [Eduard0corona/ChecadorDigital#442](https://github.com/Eduard0corona/ChecadorDigital/pull/442), `EscalationNoticeDelivery` de Notifications llama `GetEscalatedOccurrenceAsync`, así que revertir esta parte exige revertir antes 21g-1.) Los dobles de prueba de `IAttendanceQueries` pierden los dos métodos junto con la interfaz.

## 16. Cierre del bloque (parte 17g)

Cierra el bloque con pendientes, como 15g, 20k y 29l. Agrega la prueba que faltaba de RF-MAR-010 CA2, contrasta "Terminado cuando" e "Implementa" de 10 BLK-F1-017 con `main` y con las tablas de §1 a §15, y deja dicho qué queda fuera y en qué bloque. Sin cambios de producción, migraciones ni registros de los *gates*.

| Qué | Dónde | Cómo |
|---|---|---|
| RF-MAR-010 CA2 con los módulos reales | `tests/Jornada.IntegrationTests/WorkdayEndToEndTests.IncompleteReport.cs` | El arnés de §9: los marcajes entran por la API y el worker, con los módulos reales, recalcula, detecta y escribe el hecho diario (Reporting, 17f-2). Martes 9 y miércoles 10 de marzo de 2027, horario de 09:00 a 18:00 con la comida de 14:00 a 15:00 no computable. El martes, de 09:00 a 18:00. El miércoles, de 09:00 a 13:00 y de regreso a las 14:00 sin salida: a las 22:00 la detección cierra la jornada como incompleta con `MissingPunch(ClockOut)`, y el tramo de las 14:00 queda en `SegmentsJson` sin fin. El jueves, RH del centro de trabajo genera REP-010 por trabajador y día y la matriz REP-004 del periodo por `GET /api/v1/reports/{code}` (BLK-F1-032). |
| El reporte de horas | REP-010 "Horas trabajadas vs. programadas" (`worked-vs-scheduled`) | El CA2 lo pide RH sobre un periodo, y el reporte de horas de 04 que cuenta las jornadas incompletas es REP-010 (MET-020; columna "Jornadas incompletas" del CSV). REP-001 de 04 es la tarjeta de jornada de cada trabajador; su vista para el propio trabajador es `GET /me/summary` (BLK-F1-027 parte 27b-2). |
| Nota | Este archivo | La línea de Estado, la parte 17g en el plan, la frase del encabezado sobre la parte offline de RF-MAR-008 CA1, las menciones atrasadas de §7, §9, §14 y §15 (los consumidores de 21e-2 y 21g-1, y la conciliación, que es 21g-2) y esta sección. |

### Lo que comprueba la prueba de RF-MAR-010 CA2

| Fecha | Jornada y hecho diario | REP-010 (por trabajador y día) | REP-004 |
|---|---|---|---|
| Martes, completa | 540 min brutos y 480 efectivos; sin faltantes | 8 h programadas, 8 h trabajadas, diferencia 0, 0 jornadas incompletas | "Remoto" (Rm), con tiempo trabajado |
| Miércoles, incompleta | `IsIncomplete`; 240 min, solo los del tramo cerrado de 09:00 a 13:00; el tramo de las 14:00 sin fin y sin minutos; `MissingPunchOpenCount = 1` | 8 h programadas, 4 h trabajadas, diferencia −4 h, 1 jornada incompleta | "Incompleta" (I), con tiempo trabajado |
| Periodo | — | 16 h programadas, 12 h trabajadas, diferencia −4 h, 1 jornada incompleta | — |

- Al miércoles no se le imputan horas estimadas: ni las 4 h que le faltaban del horario ni las 8 h hasta las 22:00 (P-2, 04 MET-018 y MET-020: "incompletas aportan solo tramos cerrados", "minutos del tramo abierto = 0").
- El sistema no crea la salida: los cinco marcajes son los del trabajador.
- El trabajador del arnés marca desde el navegador en trabajo remoto (`PunchPipelineTests.WorkerAsync`), así que el martes se lee "Remoto" y no "Asistió". En la matriz, "Incompleta" va antes que la modalidad (`AttendanceMatrix`).

### Revisión de "Terminado cuando" (10 BLK-F1-017)

| Criterio | Estado | Partes | Prueba(s) |
|---|---|---|---|
| RF-MAR-010 CA1 | Cumplido en Attendance; el aviso, en parte | 17d-1, 17d-2, 17d-4 | `WorkdayEndToEndTests.RF_MAR_010_CA1_an_entry_with_a_schedule_until_18_00_lacks_its_exit_at_22_00_and_its_workday_is_incomplete_without_estimated_hours`: a las 22:00, `MissingPunch(ClockOut)` y la jornada incompleta sin horas; el sistema no crea la salida; `MissingPunchDetectedV1` sale una vez. Notifications escribe el aviso N-14 in-app desde 21e-2 ([Eduard0corona/ChecadorDigital#414](https://github.com/Eduard0corona/ChecadorDigital/pull/414)), con la fecha en lugar de "de hoy" (`PA-021-6`). Faltan el botón "Solicitar corrección" (UX-022, BLK-F1-022) y la push (BLK-F1-021 parte 21h). |
| RF-MAR-010 CA2 | Cumplido | 17f-2, 17g (con BLK-F1-032) | `WorkdayEndToEndTests.RF_MAR_010_CA2_the_report_of_hours_of_a_period_shows_the_incomplete_workday_flagged_with_no_hours_for_its_open_segment_and_the_complete_one_with_its_hours` |
| Un `ClockOut` offline tardío se une a su jornada (RF-MAR-008 CA1 extremo a extremo) | Pendiente: BLK-F1-013 | 17c-1, 17c-2, 17d-1, 17d-4 | En línea, con los módulos reales: `WorkdayEndToEndTests.RF_MAR_008_CA1_a_shift_from_22_00_to_06_00_punched_at_21_55_and_06_03_is_one_night_workday_of_the_date_of_its_start_with_8_h_08_min_gross`. En Attendance, una salida que llega después de la detección se une a su jornada y resuelve el faltante: `MissingPunchTests.RN_025_a_workday_lacks_its_exit_from_its_deadline_a_late_exit_resolves_it_and_an_exit_that_no_longer_counts_opens_it_again` (`WorkdayWorld`), y el cambio encola su fecha y las vecinas: `RecalcQueueTests.RN_223_a_change_queues_each_of_its_dates_and_one_more_on_each_side_…`. Falta el marcaje offline que entra por `/sync/punches`. |
| Recálculo idempotente (RN-223) | Cumplido | 17c-1, 17c-2, 17d-1 | `RecalculateWorkdayTests.RN_223_a_date_is_written_and_published_only_when_its_workdays_change`, `MissingPunchTests.RN_223_the_missing_punches_of_workdays_that_did_not_change_are_brought_in_line_without_another_revision`, `RecalcQueueTests.RN_223_…` (2), `AttendanceSchemaTests.RN_223_the_queue_coalesces_…`; unitarias: `RecalcQueuePolicyTests.RN_223_…`, `WorkdayRecordsTests.RN_223_…` |
| TST-031 (b, sin el retardo) | Pendiente: BLK-F1-013 | 17d-1, 18e (BLK-F1-018) | La entrada offline de las 08:55 sincronizada a las 12:00 necesita `/sync/punches`. La parte de Attendance ya está: `OutOfSequenceSignalsTests.RN_022_a_second_entry_in_a_row_is_sent_to_review` (unitaria); `WorkdayEndToEndTests.RN_022_an_exit_17_h_after_its_entry_is_valid_when_recorded_and_the_recalculation_sends_it_to_review_with_OutOfSequence_and_a_validation_stays` (18e: `OutOfSequence` → `UnderReview` con los módulos reales); `MissingPunchTests.RN_022_an_earlier_entry_that_syncs_late_takes_the_place_of_the_entry_and_the_missing_exit_moves_to_it_without_another_event` (la entrada anterior que llega tarde abre el tramo). |
| Escalamiento de RN-025: 48 h exactas en UTC con el valor por defecto | Cumplido | 17d-3b | `MissingPunchEscalationTests.RN_025_with_the_default_of_2_days_a_missing_punch_escalates_at_48_h_from_its_detection_not_at_47_59_and_only_once`; `…RN_025_the_deadline_counts_periods_of_24_h_over_UTC_instants_never_days_of_the_calendar_of_the_worker` (unitaria) |
| Con 3 días del tenant: no a las 48 h, sí a las 72 h | Cumplido | 17d-3b | `MissingPunchEscalationTests.RN_025_with_3_days_of_the_tenant_a_missing_punch_does_not_escalate_at_48_h_and_does_at_72_h` |
| El vencimiento distinto de la corrida posterior | Cumplido | 17d-3b | `MissingPunchEscalationTests.RN_025_a_run_4_minutes_after_the_deadline_counts_it_from_the_detection_and_records_the_instant_of_the_run` |
| Carreras (dos corridas sobre la misma ocurrencia) | Cumplido | 17d-3b | `MissingPunchEscalationTests.RN_025_two_runs_that_read_the_same_occurrence_publish_it_once`, `…RN_025_concurrent_runs_of_the_detection_publish_each_occurrence_once` |
| Traslado de fila | Cumplido | 17d-3a, 17d-3b | `MissingPunchEscalationTests.RN_025_a_move_keeps_the_detection_as_the_base_of_the_deadline_and_the_moved_row_keeps_the_escalation_of_its_occurrence` |
| Dos faltantes del mismo tipo y día | Cumplido | 17d-3a, 17d-3b | `MissingPunchEscalationTests.RN_025_two_missing_punches_of_the_same_type_and_day_are_two_occurrences_and_escalate_twice` |
| Reinicios y reaperturas | Cumplido (ver el `SUPUESTO`) | 17d-3a, 17d-3b | Corridas posteriores: `…RN_025_with_the_default_of_2_days_…_and_only_once` (a los 5 min y a los 3 días). Reapertura: `MissingPunchEscalationTests.RN_025_a_missing_punch_that_opens_again_is_another_occurrence_and_escalates_again_from_its_new_detection` |
| Despliegue con versiones mezcladas | Cumplido | 17d-3a, 17d-3b | `MissingPunchEscalationTests.RN_025_a_row_the_previous_version_left_without_an_occurrence_waits_for_the_backfill_and_then_escalates_once`; `MissingPunchOccurrenceBackfillTests.RN_025_the_deployment_adds_the_occurrence_to_the_rows_of_the_previous_version_and_running_the_migrator_again_fills_what_it_left` |
| Un solo `MissingPunchEscalatedV1` por ocurrencia | Cumplido | 17d-3b | Las dos de las carreras y la de 48 h; cada prueba de integración comprueba los siete campos del evento |
| Una baja deriva a RH sin omitir el escalamiento | Cumplido | 17d-3b | `WorkdayEndToEndTests.RN_025_a_missing_exit_escalates_48_h_after_its_detection_to_the_manager_of_its_date_and_the_one_of_a_terminated_worker_to_HR`; `MissingPunchEscalationTests.D63_…` (caso "terminated") |

### Trazabilidad de "Implementa"

| Requisito | Partes | Estado |
|---|---|---|
| RF-MAR-008 | Motor (BLK-F1-016), 17a-3, 17c-1, 17d-4 | CA1 en línea con los módulos reales (`RF_MAR_008_CA1_…`); la parte offline del CA1, pendiente (BLK-F1-013). CA2 (sin turno, del 31-dic a las 23:30 al 1-ene a las 07:30) se prueba en Attendance sin id de CA: la jornada es del 31-dic y las horas del festivo se separan por fecha local en `CalendarSplitJson` (`WorkdayRecordsTests.RN_049_the_effective_time_is_split_by_local_date_of_the_reference_zone`, 30 y 450 min; `PremiumFlagsTests.RN_049_example_a_workday_of_31_December_that_ends_on_the_holiday_of_1_January_has_no_HolidayWorkMinutes`). No se registra. |
| RF-MAR-009 | Motor (BLK-F1-016), 17c-1 | CA1 (horario partido marcado cuatro veces) y CA2 (otra jornada en la misma fecha pasado el umbral) se prueban en el motor sin id de CA: `PunchPairingTests.RN_005_example_a_split_schedule_punched_four_times_makes_two_segments_of_nine_hours_and_eight_minutes`, `WorkdayGroupingTests.RN_005_example_a_split_schedule_punched_four_times_is_one_workday_of_two_segments` y `WorkdayGroupingTests.RN_005_b_without_a_shift_a_gap_shorter_than_the_merge_gap_continues_the_workday_and_a_longer_one_opens_a_double_shift`. 17c-1 guarda cada jornada de la fecha con su `Ordinal` (`DoubleShift` si es mayor que 1). No se registra. |
| RF-MAR-010 | 17d-1, 17d-2, 17d-4, 17f-2, 17g | CA1 en Attendance y CA2 completo (arriba). Falta el aviso del CA1. No se registra. |
| RN-025 | 17d-1, 17d-2, 17d-3a, 17d-3b, 17d-3c, 17d-4 | Detección (a), (b) y (c), resolución por marcaje o por corrección, traslado, reapertura y ocurrencia (§7, §8, §13); escalamiento (§14); consultas de la conciliación (§15). La regla (d) es candidato a falta (RN-124, BLK-F2-010). El aviso, su entrega y la conciliación son de BLK-F1-021 (21e-2, 21g-1 y 21g-2). |
| RN-223 | 17c-1, 17c-2, 17d-1 | Cumplido (arriba). |
| ADR-014 (base) | 17b, 17c-1, 17c-2, 17f-1, 17f-2, 17f-3 | Los puntos 1 y 3: el hecho diario denso (`rep.DailyEmployeeFact`, con la fila de cada día con relación vigente) y el recálculo incremental (cola coalescida, `RecalculateWorkdaysJob`, `WorkdayRecord` versionado y el hecho al día por `WorkdayRecalculatedV1`). El columnstore, `rep.PeriodUnitFact` y los *snapshots* de periodo cerrado son de BLK-F3-003 y de RN-224. |
| D23 (sin réplica de lectura) | Todo el bloque | El recálculo, la detección, el hecho y sus lecturas usan la base primaria; nada pide `ApplicationIntent=ReadOnly` ni depende de Hyperscale. |
| ENT-WorkdayRecord, ENT-RecalcQueue, ENT-MissingPunch, ENT-DailyEmployeeFact | 17b, 17d-3a, 17f-1 | Con RLS y los filtros de EF de su `TenantDbContext` (§4, §10); `OccurrenceId` y los índices de 06 en 17d-3a (§13). |
| `RecalculateWorkdaysJob`, `MissingPunchDetectionJob`, `DailyFactReconciliationJob` | 17c-2, 17d-2, 17d-3b, 17f-3 | Cada uno corre por tenant y lo registra el worker (§6, §8, §12). |
| `WorkdayInputsChangedV1` (consume), `WorkdayRecalculatedV1`, `MissingPunchDetectedV1`, `MissingPunchEscalatedV1` | 17c-1, 17c-2, 17d-1, 17d-3b | Por outbox. Los consumen Reporting (17f-2) y Notifications (21e-2 y 21g-1). |
| INV-03 (11: recalcular con las mismas entradas da el mismo resultado) | 17c-1 | Las pruebas de RN-223: la misma entrada no reescribe la fila, no sube `Revision` y no publica. 06 no define un *hash* del resultado en `att.WorkdayRecord`, así que la igualdad se comprueba sobre la fila. |

### Registros de los *gates*

`tools/gates/implemented-rf.txt` e `implemented-sec.txt` no cambian. `check_rf_tests.py` exige una prueba `RF_…_CAn_…` por cada CA solo de los RF registrados, así que la prueba nueva no registra nada por sí sola. No se registran:

- **RF-MAR-010:** CA2 queda completo, pero el CA1 pide además que el trabajador reciba "No registraste tu salida de hoy" con el botón de corrección. Hoy el aviso es solo in-app, sin el botón (UX-022, BLK-F1-022, sin empezar) y sin la push (BLK-F1-021 parte 21h), y su texto lleva la fecha en lugar de "de hoy" (`PA-021-6`). Como con RF-ADM-013 en 20k, se registra cuando no falte nada, en el bloque que cierre el último pedazo.
- **RF-MAR-008:** falta la parte offline del CA1 (BLK-F1-013), y el CA2 no tiene prueba con su id.
- **RF-MAR-009:** sus dos CA se prueban en el motor, pero las pruebas no llevan el id del CA (BLK-F1-016). Nombrarlas o agregar `RF_MAR_009_CA1_…` y `RF_MAR_009_CA2_…` y registrarlo es un PR aparte, si el dueño lo quiere.

### Fuera del bloque, y adónde va

| Qué | Adónde |
|---|---|
| La parte offline de RF-MAR-008 CA1 de punta a punta (`ClockOut` tardío por `/sync/punches`) y TST-031 (b) | BLK-F1-013 (saltado con BLK-F1-011) |
| El retardo recalculado de TST-031 (b) | BLK-F2-005 |
| TST-025 (CP-25: la falta preliminar anulada por la sincronización tardía) | BLK-F1-013 y BLK-F2-010 |
| El botón "Solicitar corrección" del aviso N-14 (RF-MAR-010 CA1) | BLK-F1-022 (UX-022) |
| La push del faltante (RF-MAR-010 CA1) | BLK-F1-021 parte 21h (necesita la app, BLK-F1-011) |
| La conciliación de los avisos escalados (`MissingPunchNoticeReconciliationJob`, con las páginas de §15) | BLK-F1-021 parte 21g-2 |
| El candidato a falta (RN-025 d, RN-124) | BLK-F2-010 |
| El columnstore, `rep.PeriodUnitFact`, los *snapshots* y las columnas completas del hecho | BLK-F3-003 |
| El cierre de periodo y los ajustes extemporáneos | RN-224 (su bloque) |

### Decisiones y `SUPUESTO:`

Cada `SUPUESTO` se lleva también como `PREGUNTA ABIERTA` en el PR.

- `SUPUESTO:` **El indicador "incompleta" del reporte de horas es la cifra "Jornadas incompletas" de REP-010 (MET-020) en la fila de cada día, junto con el estado "Incompleta" (I) de la matriz REP-004.** REP-010 no tiene una marca por jornada: por trabajador y día, la fila lleva 1 jornada incompleta, y con `granularity=day` y `groupBy=employee` esa fila es la fecha de la jornada. ¿Basta, o el dueño quiere en REP-010 una columna de estado por día (cambio a 04)?
- `SUPUESTO:` **"Sin horas estimadas" es lo que 04 dice de MET-018 y MET-020:** una jornada incompleta aporta solo sus tramos cerrados y el tramo abierto suma 0. La prueba lo comprueba con un tramo cerrado y uno abierto; la entrada sola sin salida (0 min) ya está en la prueba de RF-MAR-010 CA1.
- `SUPUESTO:` **Los "reinicios" del "Terminado cuando" son corridas posteriores del job.** El estado del escalamiento vive en `att.MissingPunch` (`EscalatedAtUtc` y el *compare-and-set*), así que una corrida después de reiniciar el worker es una corrida más. Lo prueban las corridas a los 5 min y a los 3 días de `RN_025_with_the_default_of_2_days_…_and_only_once` y las dos corridas de `RN_025_two_runs_that_read_the_same_occurrence_publish_it_once`. Ninguna prueba reinicia un proceso.
- **Sin `SUPUESTO` de producción:** la parte solo agrega una prueba y corrige la nota.

### Preguntas abiertas del bloque

Las de §13 a §15 que siguen vivas; el detalle y las razones están en su sección.

1. **El *backfill* de la ocurrencia** (§13): ¿cumple un paso del migrador del mismo despliegue lo que 06 ENT-MissingPunch llama "Migración (*expand*) … con un *backfill* determinista e idempotente"? ¿Se acepta el índice transitorio `IX_MissingPunch_WithoutOccurrence`, que 06 no tiene, mientras dura la transición?
2. **El plazo de 0 días** (§14): ¿escala de inmediato, como hoy, o 0 desactiva el escalamiento del tenant?
3. **El interruptor** (§14): ¿se acepta `Attendance:MissingPunchEscalation:Enabled` en App Settings, o se espera a `plat.FeatureFlag`?
4. **El jefe que regresa (M → X → M)** (§14): ¿recupera el alcance sobre los días que no fueron suyos sin interrupción (D63)?
5. **La baja retroactiva anterior a la fecha de la jornada** (§14): el recálculo borra el faltante; ¿debe escalar a RH de todos modos (RN-025)?
6. **El volumen del escaneo y de la consulta por ocurrencia** (§14 y §15): ¿se incluye `EscalatedAtUtc` en el índice de 06 o se filtra por `EscalatedAtUtc IS NULL`? ¿Se agrega `(TenantId, OccurrenceId) WHERE Status = 'Open' AND EscalatedAtUtc IS NOT NULL`, o se fija un umbral de volumen para decidirlo?
7. **`RecipientCategory` de un aviso que crea la conciliación** (§15): ¿la calcula Notifications al entregar con la regla de 17d-3b, o Attendance debe exponerla?
8. **El cierre** (§16): los tres `SUPUESTO` de arriba.

### Pruebas

- `Jornada.IntegrationTests`, en local con SQL Server 2022 (Testcontainers): 1 nueva en `WorkdayEndToEndTests`. La clase completa, tres veces seguidas: 22 de 22 en cada corrida (4 min 41 s, 5 min 0 s y 5 min 21 s).
- `Jornada.Modules.Attendance.Tests`: 428. `Jornada.Modules.Reporting.Tests`: 558. Sin cambios.
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias y 0 errores.
- Sin cambios de producción ni migraciones.
- Comandos:

  ```text
  dotnet build Jornada.slnx -c Release -warnaserror
  dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.WorkdayEndToEndTests
  dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build
  dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build
  python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-017] Cierre del bloque (17g)"
  python3 tools/check_rf_tests.py
  python3 tools/check_sec_tests.py
  python3 tools/check_expand_contract.py --base origin/main --head HEAD
  python3 tools/check_banned_packages.py
  ```

### Cambios a docs propuestos (PR de documentación aparte)

- **10 BLK-F1-017 ("Terminado cuando"):** mover la parte offline de RF-MAR-008 CA1 y TST-031 (b) a BLK-F1-013, que trae `/sync/punches`, y decir que el aviso de RF-MAR-010 CA1 se completa con BLK-F1-021 (push, 21h) y BLK-F1-022 (el botón de corrección). Con eso, el bloque queda cerrado sin pendientes propios.
- **02 RF-MAR-010 CA2:** nombrar el reporte de horas (REP-010, MET-020 "Jornadas incompletas") y el estado "Incompleta" de la matriz REP-004, para que la prueba no dependa de interpretar "un reporte de horas". Si el dueño quiere una marca por jornada en REP-010, agregarla a 04.
- **02 RF-MAR-010 CA1 y 09 N-14:** "de hoy" por la fecha con su día (`PA-021-6`, ya propuesto en la nota de BLK-F1-021).
- **11 INV-03:** decir que el "mismo *hash* del resultado" se comprueba sobre la fila (sin reescritura ni `Revision` nueva), porque 06 ENT-WorkdayRecord no tiene un *hash* del resultado; o agregar la columna a 06.
- **10 BLK-F1-017 ("Terminado cuando", "reinicios"):** precisar si basta con corridas posteriores del job o se pide reiniciar el proceso.
- Las propuestas de §13 a §15 siguen en pie.

### Rollback

Revertir el squash. Solo agrega una prueba y cambia esta nota: sin producción, migraciones, datos ni registros de los *gates*.

# BLK-F1-017 — Proyección de jornada, recálculo y faltantes (Attendance)

> **Estado (6-dic-2026):** en curso. Parte 17a-1 en revisión.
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

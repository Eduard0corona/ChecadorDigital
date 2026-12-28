# 04 — Reportes y métricas `MET` · `REP`

> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026 · **Depende de:** `README.md` (D1–D63, vinculantes; en especial D14, D18, D21, D23, D25, D28, D29, D37, D39, D40, D41; si este documento lo contradice, prevalece el README), `03-reglas-de-negocio.md` (RN: única fuente de cálculo), `02-vision-y-requisitos.md` (RF-REP, RF-AUT, RF-INT; glosario §7; RNF-011/012), `01-marco-normativo.md` (§3.10–3.11, §4.K, §5), `05-arquitectura.md` §5.7 y §11, `09-ux-flujos-y-pantallas.md` §5.6 y §6, `08-privacidad-y-seguridad.md` (PRV-022, 024, 028, 032, 035, 038).
> **Alcance:** define **qué** se mide y reporta y **cómo** se calcula a partir de los resultados de 03. No define reglas de cálculo nuevas: toda medida apunta a una RN. Nombres de entidades y tablas: glosario de 02 y esquemas de 05 (`rep.*`, `att.*`, `time.*`); los nombres físicos finales los fija 06.

---

## 0. Resumen

- **59 métricas** (`MET-001`…`MET-059`; MET-058/059 agregadas por la auditoría A-07) en 9 familias y **33 reportes** (`REP-001`…`REP-033`), incluidos tarjeta de jornada, prenómina con layout genérico CSV y **paquete para la autoridad**.
- Modelo de lectura: hecho diario por trabajador (`rep.DailyEmployeeFact`, ADR-014) + hecho semanal (`rep.WeeklyEmployeeFact`, para extra y tope del art. 59) + hechos de casos (solicitudes, correcciones), saldos de vacaciones y agregados materializados por unidad y periodo (`rep.PeriodUnitFact`), obligatorios desde el MVP por D23 (sin réplicas de lectura).
- Reproducibilidad: periodos cerrados en modo "como se cerró" (snapshot de RN-224) o "vigente" (con ajustes `PostClose`).

## 1. Principios

1. **Una definición por métrica** (`MET-###`, versionada `met/v1`), construida solo sobre resultados de 03 persistidos en los hechos; ningún reporte reimplementa reglas (fuente única `WorkdayCalculator`, 05 §11.2).
2. **Tasas = cociente de sumas** del periodo, nunca promedio de tasas diarias; variaciones de tasas en puntos porcentuales y de conteos en % (09 §6.1).
3. **En revisión cuenta, señalizado** (D18, RN-030): todo valor expone `n_prov`; la UI dice "incluye N provisionales". También son provisionales: faltas `Preliminary`, incapacidades `PendingValidation`, avisos sin clasificar, pausas sin clasificar (RN-026, RN-031), jornadas con un marcaje fuera de secuencia (RN-022, RN-031; cuentan en `n_prov`, sin minutos provisionales propios) y extra de una semana no terminada.
4. **En disputa cuenta con el valor vigente** (RN-162, D14) y se señaliza con `n_disp` y la bandera `Disputed`; correcciones pendientes no alteran nada (RN-020); una objeción al resumen (D29) no cambia cálculos hasta resolverse por corrección.
5. **Día = `WorkdayDate`** en la `ReferenceTimeZone` del trabajador (RN-002…004); la zona del usuario solo cambia la presentación de horas (Z7). "Por día natural" existe solo en métricas de horas (reparto calendario de RN-049).
6. **Periodos:** día; semana `[WeekStart, WeekStart+6]` con `L.week_start_day` del tenant (RN-006, lunes por defecto); mes y año calendario; año por aniversario solo en vacaciones (RN-100); periodo de nómina (`PayPeriod`) como grano adicional.
7. **Medidas semanales** (clasificación de extra, tope art. 59, resumen semanal) se atribuyen a mes/año por `WeekAnchor = WeekStart + 3 días` (regla ISO generalizada); las horas extra ya asignadas a días por RN-084 suman por día.
8. **Periodo en curso:** solo días con evaluación cerrada (`ExpectedEndOrdinary + P.Attendance.absence_detection_delay_hours`, RN-124); el comparativo usa el mismo tramo transcurrido.
9. **Reproducible:** cada fila guarda `CalculationVersion`, `RuleSetVersion`, `FactVersion`; al cerrar un `PayPeriod` se congela su snapshot (RN-190, RN-224). Periodos cerrados se reportan "como se cerró" (idéntico siempre) o "vigente" (con Δ `PostClose`); el encabezado declara modo, versiones y hora de datos.
10. **Sin consecuencias automáticas:** semáforos y alertas informan; nunca sancionan, descuentan ni califican (LFT 107, RN-070, PRV-022).
11. **Minimización:** alcance aplicado en servidor (RF-REP-011); categorías sensibles enmascaradas; sin coordenadas ni fotos fuera de REP-023 y REP-028 (§8).

---

## 2. Modelo dimensional

### 2.1 Hechos

| Hecho | Grano | Tipo | Se alimenta de | Frescura objetivo | Volumen (año 3) |
|---|---|---|---|---|---|
| `rep.DailyEmployeeFact` | (tenant, trabajador, `WorkdayDate`), **denso**: una fila por cada fecha con `Employment` vigente | Instantánea diaria recalculable | `att.WorkdayRecord` (RN-020…032, 040…071, 080…090, 120…131, 140…150) | p95 ≤ 2 min tras el cambio de entradas (§7) | ~110 M filas/año |
| `rep.WeeklyEmployeeFact` | (tenant, trabajador, `WeekStart`) | Instantánea semanal recalculable | Resultado semanal de RN-006, 081…088; `TimesheetAcknowledgement` (RN-169/188) | p95 ≤ 2 min | ~16 M/año |
| `rep.DailySignalFact` | (tenant, trabajador, `WorkdayDate`, `RiskSignalType`) disperso | Transaccional agregado | `time.RiskSignal` (RN-143) | p95 ≤ 2 min | < 20 M/año |
| `rep.RequestFact` | Una fila por caso: solicitud (`Request` y subtipos), `PunchCorrection` de origen trabajador, `PunchReview`, caso de objeción de resumen (D29) | Instantánea acumulativa (hitos) | Eventos de RN-181…190, 200…206 | evento | ~5 M/año |
| `rep.CorrectionFact` | Una fila por `PunchCorrection` (incl. cadenas y lotes) | Instantánea acumulativa | `time.PunchCorrectionEvent` (RN-160…167, 187) | evento | ~3 M/año |
| `rep.VacationPeriodFact` | (tenant, trabajador, `VacationEntitlementPeriod` k) | Instantánea periódica (estado actual) + corte mensual `rep.VacationBalanceMonthly` | RN-100…111 | evento + diario 01:00 local | ~0.4 M filas vivas |
| `rep.AlertFact` | Una fila por alerta emitida (tipo, severidad, sujeto, apertura, cierre) | Transaccional | Motor de alertas (§6) | evento | ~10 M/año |
| `rep.PeriodUnitFact` | (tenant, `UnitType`, `UnitId`, `Grain` ∈ {W, M, Y, P}, `PeriodKey`, `WorkModeSlice` ∈ {ALL, OnSite, Remote, Field}) | Agregado materializado | Hechos anteriores | ≤ 15 min (§7) | ~30 M filas vivas |
| `rep.DailyEmployeeFactSnapshot`, `rep.WeeklyEmployeeFactSnapshot` | Igual que el diario / semanal + `SnapshotId` | Snapshot inmutable al cierre | Copia en `PayPeriodClose` | al cerrar | ≈ días y semanas de periodos cerrados |

`SUPUESTO:` el hecho diario es **denso** (incluye descansos, festivos y días sin registro de trabajadores vigentes): es la única forma de tener denominadores correctos de asistencia y ausentismo sin consultar el calendario al vuelo; coincide con la estimación de 05 §20 (300,000 × 365).

### 2.2 Columnas de `rep.DailyEmployeeFact` (contrato para 06)

Todas las duraciones en **minutos enteros** (`floor(segundos/60)` aplicado una vez al total del concepto, 03 §0.1). Una jornada doble (`DoubleShift`, RN-005) suma sus `WorkdayRecord` en la misma fila y lleva `WorkdayCount = 2`.

| Grupo | Columnas | Definición / regla |
|---|---|---|
| Clave y versión | `TenantId`, `EmployeeId`, `WorkdayDate`, `WeekStart`, `PayPeriodId`, `FactVersion`, `CalculationVersion`, `RuleSetVersion`, `UpdatedAtUtc` | `WeekStart` por RN-006 con el `week_start_day` vigente; versiones de RN-222/223 |
| Estructura vigente en la fecha | `EmployerId`, `WorkSiteId`, `DepartmentId`, `ManagerEmployeeId` | RF-REP-011 (estructura histórica). Equipos y grupos van por puente (§2.5) |
| Sujeción | `EmploymentActive`, `SubjectToRegistration`, `IsExempt`, `IsMinor`, `IsMinorU16` (derivados para `d` de las fechas en que cumple 18 y 16 años; no se guarda la fecha de nacimiento, D36), `AgreementStatus` (`Accepted`/`PendingReacceptance`/`WithoutAgreement`/`Declined`), `AgreementVersion` | RN-241, RN-051, RN-168; D36 |
| Calendario | `DayKind` (`Workday`/`NonWorkingDay`/`RestDay`/`Holiday`), `IsHoliday`, `DesignatedToWork`, `ScheduleKind` (`Fixed`/`Rotating`/`Flexible`/`None`), `ScheduleTemplateId`, `ShiftStartLocalMinute`, `ContinuousShift`, `WorkdayType`, `ActualWorkdayType`, `ReferenceTimeZone` | RN-040…046 |
| Modalidad | `BaseWorkMode` (`OnSite`/`Remote`/`Hybrid`/`Field`), `EffectiveWorkMode` (`OnSite`/`Remote`/`Field`), `OnBusinessTrip`, `TripUsesLocalTime` | RN-140, RN-130, RN-002 |
| Minutos de horario | `ScheduledMinutes` (`S_d`), `ExpectedMinutes` (`X_d`) | `S_d` de RN-040 (0 si el día no es programado); `X_d = S_d −` minutos cubiertos por ausencias, permisos, lactancia en modo reducción y licencias aprobadas (RN-060, RN-120, RN-129) |
| Minutos trabajados | `GrossMinutes`, `ComputableBreakMinutes`, `NonComputableBreakMinutes`, `ImputedBreakMinutes`, `EarlyArrivalExcludedMinutes`, `EffectiveMinutes` (`W_d`), `ProvisionalMinutes`, `DisputedMinutes`, `EmergencyMinutes` | RN-026, RN-027, RN-071, RN-089. `ImputedBreakMinutes` es la parte de `NonComputableBreakMinutes` que viene de pausas imputadas (no se resta dos veces) y queda nula si no se pudo derivar, nunca 0 (06 `ENT-WorkdayRecord`). Con varias jornadas en la fila (`DoubleShift`) es nula si alguna `WorkdayRecord` del día la tiene nula, y vale 0 solo si no hay jornada o todas valen 0: nunca una suma que ignore los nulos. Una métrica que la agregue excluye y cuenta aparte los días con valor nulo |
| Reparto calendario | `MinutesPrevCalendarDate`, `MinutesSameCalendarDate`, `MinutesNextCalendarDate` | RN-049 (una jornada abarca a lo más 2 fechas: `open_workday_max_hours` = 16) |
| Ordinario y extra | `OrdinaryMinutes` (tras reclasificar el desborde semanal asignado al día), `ExcessOverAgreedMinutes`, `ExcessOverLegalMinutes`, `OtDoubleHours`, `OtTripleHours`, `OtIllegalHours`, `OtMinorHours`, `OtPreAuthorizedMinutes`, `OtRatifiedMinutes`, `OtNotRatifiedMinutes`, `OtPendingMinutes` | RN-080…087; las horas por banda son las asignadas al día por RN-084 |
| Primas (banderas) | `SundayWork`, `RestDayWorkMinutes`, `HolidayWorkMinutes`, `WorkedWithoutWeeklyRest`, `HolidayWorkWithoutDesignation` | RN-049, RN-050 |
| Puntualidad | `FirstClockInLocalMinute`, `ExpectedStartLocalMinute`, `ArrivalDiffMinutes` (`ClockIn − ExpectedStart`, con signo), `LateArrival`, `LateMinutes`, `LateIsMajor`, `LateIsExcessive`, `LateNoticeTag` (`None`/`Notified`/`NotifiedInAdvance`), `EtaDeltaMinutes`, `LateJustified`, `LateAnnulledByPermission`, `LatePermissionMinutes` | RN-060…066, RN-068 |
| Otras incidencias | `EarlyDepartureMinutes`, `EarlyDepartureNotified`, `BreakOverrunMinutes`, `LateReturnMinutes`, `HoursShortfallMinutes`, `PermissionPaidMinutes`, `PermissionUnpaidMinutes` | RN-026, RN-043, RN-063, RN-064, RN-067 |
| Ausencia del día | `AbsenceTypeCode` (clasificación principal, RN-131), `AbsenceCategory` (§3.0), `AbsenceFullDay`, `AbsenceMinutes`, `AbsenceProvisional`, `UnjustifiedState` (`None`/`Preliminary`/`Confirmed`/`Annulled`/`Reclassified`), `AbsenceNoticeId`, `VacationDayDeducted` (0/1 o 0.5) | RN-104, RN-120…131 |
| Banderas de jornada | `IsOpen`, `IsIncomplete`, `IsProvisional`, `IsCorrected`, `IsDisputed`, `IsPostClose`, `NoAgreement`, `WorkdayCount`, `MissingPunchOpenCount` | RN-025, RN-031 |
| Cumplimiento diario | `MinBreakNotTaken`, `BreakNotRecorded`, `ShortRestBeforeMinutes` (hueco con la jornada anterior si < umbral; si no, null), `TotalDailyLimitExceededMinutes`, `DailyOvertimeLimitExceededMinutes`, `DailyLegalLimitExceededByAgreement`, `SeventhConsecutiveDay`, `MinorViolation` | RN-028, RN-032, RN-047, RN-050, RN-051, RN-080, RN-085 |
| Calidad del registro | `PunchCount`, `PunchValidCount`, `PunchUnderReviewCount`, `PunchInitialUnderReviewCount`, `PunchInvalidatedCount`, `PunchByCorrectionCount`, `PunchOfflineCount`, `PunchOfflineDelayExceededCount`, `SyncDelayB0..B7` (histograma, §3.6 MET-047), `MaxSyncDelaySeconds`, `PunchAttemptRejectedCount`, `MaxRiskSeverity`, `RiskScoreMax` | RN-007, RN-008, RN-143, RN-144, RN-180 |
| Verificación | `PunchesGeofenceInside`, `PunchesGeofenceOutside`, `PunchesGeofenceIndeterminate`, `PunchesQrPass`, `PunchesQrFail`, `PunchesWebIpPass`, `PunchesWebIpFail`, `PunchesFreeLocation`, `PunchesSelfieEvidence`, `PunchesKioskShared`, `PunchesForeignSite` | RN-141, RN-142, RN-151 (conteos por método evaluado; un marcaje puede contar en varios métodos) |
| Desconexión | `OutsideScheduleWorkMinutes`, `OutsideSchedulePunchCount`, `OutOfHoursContactCount`, `NotificationsDeferredCount` | RN-150 |
| Viaje | `OffTripDestinationCount`, `ImpossibleTravelCount`, `TzInferredCount` | RN-147, RN-001 |

Prohibido en el hecho: coordenadas, municipio de captura, IP, fotos, texto libre, diagnóstico, folio de incapacidad (están en sus tablas de origen con su propio control de acceso, §8).

### 2.3 Columnas de `rep.WeeklyEmployeeFact`

| Grupo | Columnas | Regla |
|---|---|---|
| Clave | `TenantId`, `EmployeeId`, `WeekStart`, `WeekAnchorDate`, `EmployerIdAtAnchor`, `IsFinal` (semana terminada + `summary_delay_hours`), `IsPartialEmployment` | §1.7; RN-169 |
| Topes | `LegalCapMinutes` (RN-006 resuelto), `WeekCrossingRuleUsed`, `AgreedCapMinutes` (`Cap_w` de RN-081), `DoubleCapMinutes`, `TripleCapMinutes` | RN-006, RN-081, RN-084 |
| Ordinario | `ScheduledMinutesWeek`, `EffectiveMinutesWeek`, `OrdinaryMinutesWeek` (`O_w`), `OverflowMinutes` (`Overflow_w`, base pactada), `LegalOverflowMinutes` (`Overflow_w` con base legal, RN-082) | RN-081, RN-082 |
| Extra | `OtMinutesAgreed` (`OTmin_w`), `OtMinutesLegal` (`ExcessOverLegal` semanal), `PayableHours`, `RemainderMinutes`, `DoubleHours`, `TripleHours`, `IllegalHours`, `MinorHours`, `DaysWithDouble`, `DaysWithTriple`, `DaysWithAnyExcess`, `OtPreAuthorizedMinutes`, `OtRatifiedMinutes`, `OtNotRatifiedMinutes`, `OtPendingMinutes`, `EmergencyMinutes` | RN-082…090 |
| Alertas semanales | `WeeklyOrdinaryLimitExceeded`, `OvertimeDaysLimitExceeded`, `IllegalOvertime`, `AboveArt784Threshold`, `NoRestDayInWeek` (los 7 días con `W_d > 0`) | RN-041, RN-050, RN-085 |
| Resumen semanal | `AckStatus` (`NotApplicable`/`Pending`/`Acknowledged`/`Objected`/`NoResponse`), `AckVersion`, `AckGeneratedAtUtc`, `AckRespondedAtUtc`, `ObjectedDays` | RN-169, RN-188, D21, D29 |

### 2.4 Otros hechos (medidas principales)

- **`rep.RequestFact`:** `CaseKind` (`LateArrivalPermission`, `EarlyDeparture`, `HourlyLeave`, `Vacation`, `Leave`, `Overtime`, `OvertimeRatification`, `Justification`, `WorkModeException`, `BusinessTrip`, `EmployeeCorrection`, `PunchReview`, `SummaryObjectionCase`), `CreatedAtUtc`, `DueAtUtc` (plazo de escalamiento, RN-203), `FirstActionAtUtc`, `ResolvedAtUtc`, `FinalStatus`, `EscalationCount`, `ResolvedByRole`, `ResolvedByDelegation`, `ApprovalLevels`, `ResponseMinutesNatural`, `ResponseMinutesBusiness` (horario del aprobador, RN-203), `IsBulkAction`, `AffectedWorkdayDate(s)`. Dimensiones: solicitante (con estructura en `CreatedAt`), aprobador.
- **`rep.CorrectionFact`:** `Kind` (RN-160), `Origin` (`Employee`/`Manager`/`Hr`), `BatchId`, `ProposedAtUtc`, `DeliveredAtUtc`, `RespondedAtUtc`, `ResolvedAtUtc`, `FinalStatus` (`CorrectionStatus`), `IsCounterProposal`, `IsExtemporaneous`, `FromSummaryObjection`, `MinutesDeltaOnWorkday` (Δ de `W_d` que produjo al aplicarse).
- **`rep.VacationPeriodFact`:** `k`, `AnniversaryDate`, `EntitledDays` (`E_k`), `Generated`, `Adjustments`, `Taken`, `Scheduled`, `Pending`, `Available`, `GrantDeadline`, `PrescriptionDate`, `PeriodState` (`Active`/`PorPrescribir`/`PrescriptionReached`/`MarkedExpired`), `TakenByGrantDeadline`, `ScheduledByGrantDeadline` (aprobados con fechas ≤ `GrantDeadline` aún no disfrutados), `ApprovedByGrantDeadline` (días con aprobación emitida antes de `GrantDeadline`, cualquier fecha de disfrute), `LongestBlockDays`, `ContinuousBlockMet`, `StatementStatus` (`NotGenerated`/`Generated`/`Delivered`/`Acknowledged`).

### 2.5 Dimensiones

| Dimensión | Atributos | Notas |
|---|---|---|
| Tiempo `DimDate` | fecha, día de semana, mes, trimestre, año, `IsoWeek`, festivo nacional | La semana del tenant se lee de `WeekStart` en el hecho (depende de su configuración) |
| Trabajador `rep.EmployeeDim` | número, nombre para listas, fecha de antigüedad, alta/baja, `IsBlocked` (PRV-024) | Tipo 1 (nombre vigente); se suprime con el trabajador (05 §11.1) |
| Estructura | `Tenant` → `Employer` (RFC, registro patronal) · `WorkSite` (zona IANA) · `Department` (árbol: `rep.DepartmentClosure`) · `Team` y `PolicyGroup` (multivaluados: `rep.EmployeeTeamBridge`, `rep.EmployeePolicyGroupBridge` con vigencia) · Jefe (`ManagerEmployeeId` + `rep.ManagerClosure` con vigencia para "cadena completa") | Estructura vigente en la fecha del dato (RF-REP-011). Con puentes, el total de varios equipos **no** es la suma de los equipos (un trabajador en dos equipos cuenta en ambos) |
| Modalidad | `BaseWorkMode`, `EffectiveWorkMode`, `OnBusinessTrip` | RN-140 |
| Calendario y horario | `DayKind`, `WorkdayType`, `ScheduleKind`, plantilla/turno (`ScheduleTemplateId`, banda de inicio) | Vista por turno de planta (RF-REP-001) |
| Tipo de ausencia | código (RN-120), `AbsenceCategory` (§3.0), `IsPaid`, `VisibilityClass` (`Open`/`Masked`), código de nómina | §8 |
| Verificación | método (`Geofence`, `RotatingQr`, `WebIp`, `FreeLocation`, `SelfieEvidence`, `KioskCredential`), canal (`App`, `Kiosk`, `Web`, `Correction`) | RN-141/142 |
| Señal de riesgo | nombre canónico, severidad | RN-143 |
| Solicitud | `CaseKind`, estado, nivel | §2.4 |
| Versión | `RuleSetVersion`, `CalculationVersion`, `MetricDefinitionVersion` | Degeneradas; aparecen en encabezados |

### 2.6 Granularidades y derivación

| Grano | Clave | Derivación |
|---|---|---|
| Tiempo real (RT) | ahora | Desde `att.WorkdayRecord` + `time.PunchView` del día (05 §11.2), no desde hechos |
| Día (D) | `WorkdayDate` | Fila del hecho diario |
| Semana (S) | `WeekStart` | Σ de días con ese `WeekStart` + hecho semanal para medidas solo semanales |
| Mes (M) | `yyyy-MM` de `WorkdayDate` | Σ de días del mes; medidas semanales por `WeekAnchorDate` |
| Año (A) | `yyyy` | Σ de días (o de meses); medidas semanales por `WeekAnchorDate` |
| Periodo de nómina (P) | `PayPeriodId` | Σ de días del periodo (RN-225: la extra de la semana parcial es provisional) |
| Año por aniversario (AA) | `VacationEntitlementPeriod` k | Solo vacaciones |

Reglas de agregación:
- **Aditivas** (minutos, días, conteos de eventos, horas por banda): suma directa en cualquier grano y en cualquier corte de estructura no multivaluado.
- **Semiaditivas** (saldos de vacaciones, plantilla, estado de convenio): en el tiempo se toma el valor al **cierre** del periodo (o el promedio diario si la métrica lo dice); entre unidades se suman.
- **No aditivas** (conteos distintos de trabajadores, percentiles, tasas): se recalculan en cada grano desde el hecho; `rep.PeriodUnitFact` guarda los distintos de cada grano por separado. Percentiles desde histogramas (MET-047). Los distintos de un subárbol de departamentos se calculan desde el hecho (un trabajador que cambió de área en el mes contaría dos veces si se sumaran las hojas).
- **Comparativos** (09 §6.1): periodo anterior = mismo grano desplazado; mismo periodo del año anterior = día `d − 364`, semana `WeekStart − 364` (conserva día de semana), mes y año calendario equivalentes. Periodo en curso: contra el mismo número de días transcurridos.

### 2.7 Recálculo incremental (alineado con 05 §11.2 y RN-223)

1. Cualquier cambio de entradas (marcaje nuevo o tardío, cambio de `PunchStatus`, corrección `Accepted`/`EmployerResolved`, solicitud aprobada/cancelada, horario, modalidad, festivo, política, estructura con fecha efectiva) emite `WorkdayInputsChangedV1(tenant, employee, date | rango)`.
2. `RecalculateWorkdaysJob` (cola `recalc`, coalescida por trabajador-día) recalcula `att.WorkdayRecord` y hace *upsert* de la fila diaria con `FactVersion + 1`.
3. Si cambió alguna medida que entra en la semana (`W_d`, `S_d`, `Ordinary_d`, `Excess_d`, autorización, `DayKind`), se recalcula **la semana completa** (RN-083/084 asignan bandas en orden cronológico; un día tardío puede mover horas dobles a triples en otros días) y se reescriben las columnas de extra de los 7 días.
4. Se marcan sucias en `rep.AggDirty(tenant, unitType, unitId, grain, periodKey)` todas las combinaciones afectadas, **incluidas las de la estructura anterior** si cambió con fecha efectiva retroactiva. `AggregateRefreshJob` (cada 5 min) recalcula completas esas filas de `rep.PeriodUnitFact` desde los hechos (idempotente; sin deltas, ADR-014).
5. Periodos cerrados (RN-224): la fila diaria se actualiza con `IsPostClose = true`; el snapshot no cambia; el Δ por concepto queda en `att.ExtemporaneousAdjustment` (REP-027).
6. Cambios masivos (política nueva, RN-223): recálculo por lotes solo en periodos abiertos; los agregados se refrescan al terminar cada lote. Barrido nocturno (02:00 hora del tenant) que reconcilia `WorkdayRecord` ↔ hecho para `d−7..d` y repara diferencias (con métrica operativa de discrepancias = 0 esperado).

### 2.8 Reproducibilidad

- **Snapshot de cierre:** `PayPeriodClose → Closed` copia a `rep.DailyEmployeeFactSnapshot` y `rep.WeeklyEmployeeFactSnapshot` las filas del periodo con `SnapshotId` (la versión de reapertura y recierre crea `SnapshotId` nuevo; RN-190). Los archivos exportados guardan su SHA-256 en `rep.ExportJob`.
- **Modo de reporte** (selector en todo reporte con periodos cerrados): **"Como se cerró"** usa, por cada día, el último snapshot del periodo de nómina al que pertenece; **"Vigente"** usa el hecho actual y agrega columna "Ajuste posterior al cierre". Para un mes calendario cubierto por varios periodos el modo "como se cerró" solo está disponible si todos están cerrados.
- **Versionado de definiciones:** cambiar la fórmula de una métrica crea `met/v2`; el reporte declara la versión; un reporte solicitado con `met/v1` sobre un snapshot devuelve siempre el mismo resultado (prueba de regresión con datos dorados en 11).
- `SUPUESTO:` no se usan tablas temporales del sistema para el hecho (RLS + columnstore + historial complican 06); si 06 las prefiere, sustituyen al snapshot con `FOR SYSTEM_TIME AS OF` la hora de cierre.

---

## 3. Catálogo de métricas `MET`

### 3.0 Notación, conjuntos base y convenciones

**Variables por trabajador-día** (columnas de §2.2): `S_d` = `ScheduledMinutes`, `X_d` = `ExpectedMinutes`, `W_d` = `EffectiveMinutes`, `AbsMin_c` = `AbsenceMinutes` de la categoría `c`, `vig(e,d)` = `PunchValidCount + PunchUnderReviewCount > 0` (hay marcaje vigente, RN-020/030). `p` = periodo; `U(d)` = trabajadores del alcance y filtros con la estructura vigente en `d`.

**Tres conceptos distintos (auditoría A-07):** (1) **evidencia de marcaje** = `vig(e,d)`: hay al menos un marcaje vigente, aunque no forme un tramo; (2) **presencia reportada** = `ATT`: día programado con evidencia de marcaje; un marcaje **huérfano** (p. ej. solo `ClockOut`, RN-022) cuenta **provisionalmente** mientras su caso `MissingPunch` está abierto; si una corrección aceptada lo anula, deja de contar; si el día cierra sin resolverse, cuenta como jornada incompleta (RN-030) y queda señalado; (3) **jornada con trabajo** = `TRAB`: `W_d > 0` (al menos un tramo trabajado). Toda vista que muestre MET-004 muestra junto MET-059 cuando es mayor que cero, para que un marcaje anómalo no infle la asistencia sin que se vea.

**Conjuntos base** (una sola definición, reutilizada por todas las métricas):

| Conjunto | Definición |
|---|---|
| `E(p)` | `{(e,d) : d ∈ p, e ∈ U(d), EmploymentActive}` |
| `R(p)` | `{(e,d) ∈ E(p) : SubjectToRegistration ∧ ¬IsExempt}` (RN-241) |
| `PROG(p)` — días programados | `{(e,d) ∈ R(p) : ScheduleKind ≠ None ∧ (DayKind = Workday ∨ (DayKind = Holiday ∧ DesignatedToWork))}` (RN-040, 041, 044) |
| `AUT(p)` — ausencia autorizada de día completo | `{(e,d) ∈ PROG(p) : AbsenceFullDay ∧ AbsenceCategory ∈ {VAC, LIC, ILL, WRK, JUS, SEP}}` |
| `EXP(p)` — días esperados de presencia | `PROG(p) \ AUT(p)` |
| `ATT(p)` — días con presencia reportada | `{(e,d) ∈ PROG(p) : vig(e,d)}` (incluye huérfanos provisionalmente; ver arriba) |
| `ORPH(p)` — presencia sin tramo trabajado | `{(e,d) ∈ ATT(p) : W_d = 0}` (solo marcajes huérfanos o tramos de duración cero) |
| `UNJ(p)` | `{(e,d) ∈ PROG(p) : UnjustifiedState ∈ {Preliminary, Confirmed}}` (RN-124) |
| `PND(p)` | `{(e,d) ∈ PROG(p) : AbsenceCategory = PND}` (RN-125, RN-130) |
| `TRAB(p)` — días trabajados | `{(e,d) ∈ R(p) : W_d > 0}` (cualquier `DayKind`, con o sin horario) |
| `SEM(p)` — trabajador-semanas | `{(e,w) : WeekAnchorDate(w) ∈ p, e ∈ U(WeekAnchorDate), ∃d ∈ w : (e,d) ∈ R}` |
| `CERR` | días con evaluación cerrada (§1.8); en periodos terminados, todos |

**Categorías de ausencia** (`AbsenceCategory`; concretan la columna "Métrica" de RN-120):

| Código | Nombre en reportes | Tipos RN-120 | ¿Entra en el numerador de MET-007 (total / no justificado)? | Etiqueta para jefe (§8) |
|---|---|---|---|---|
| `UNJ` | Falta injustificada | `UnjustifiedAbsence` | Sí / Sí | Falta |
| `PND` | Pendiente de clasificar | `AbsenceNotice` sin clasificar; día de viaje sin marcaje con `P.Travel.trip_day_without_punch = pending_classification` | Sí / Sí (provisional) | Avisó inasistencia |
| `ILL` | Incapacidad por enfermedad | `MedicalLeave.GeneralIllness` | Sí / No | Ausente (justificada) |
| `WRK` | Incapacidad por riesgo de trabajo | `MedicalLeave.WorkRisk` | Sí / No | Ausente (justificada) |
| `JUS` | Ausencia justificada | `CivicDuty`, `Commission`, `LeaveRequest` con y sin goce, `JustifiedAbsenceUnpaid`, `HourlyLeaveRequest` | Sí / No | Permiso |
| `LIC` | Licencia legal | `MedicalLeave.Maternity`, `StatutoryLeave.Paternity`, `.Adoption`, `.Oncology` | No: sale del denominador | Licencia |
| `SEP` | Suspensión | `DisciplinarySuspension`, `RelationshipSuspension` | No: sale del denominador | Ausente |
| `VAC` | Vacaciones | `Vacation` | No: sale del denominador | Vacaciones |
| — | No es ausencia | `StatutoryLeave.Lactation`, `BusinessTrip` | — | — (lactancia: "Ajuste de jornada") |

**Reglas generales de casos borde** (aplican salvo que la ficha diga otra cosa):
- **G1 Sin horario** (`ScheduleKind = None`, RN-044): fuera de `PROG`; no hay faltas, retardos ni salidas anticipadas; sí entra en horas trabajadas, extra, cumplimiento legal y calidad del registro.
- **G2 Viajeros:** se evalúan en la zona de referencia del destino (RN-002, RN-149) con los mismos conjuntos; el viaje no es ausencia (RN-130).
- **G3 Ausencias parciales y medio día:** no sacan el día de `EXP`; restan su lapso de `X_d` (RN-129) y suman en `AbsMin_c`; día-equivalente = `AbsMin_c / S_d`. Medio día de vacaciones solo si `P.Vacation.allow_half_days` (RN-104).
- **G4 Festivos:** no programados salvo `DesignatedToWork` (RN-041); el trabajo en festivo se mide en MET-027.
- **G5 Incapacidades y licencias** en días naturales (RN-121): solo las fechas de `PROG` cuentan como tiempo perdido; descansos dentro del rango no.
- **G6 Exentos y exigibilidad:** exentos fuera de `R` (RN-241); antes de `MandatoryFrom` o en gracia (RN-240, RN-243) se calcula igual con leyenda "no exigible aún / periodo de gracia" y semáforo neutro.
- **G7 Altas, bajas y transferencias:** solo días con relación vigente; una transferencia de razón social reparte los días entre patrones (O-1).
- **G8 Medianoche:** toda la jornada en su `WorkdayDate` (RN-004); "por día natural" solo en MET-018.
- **G9 Jornada doble** el mismo día (RN-005): una fila diaria con las sumas; cuenta como un día.
- **G10 Provisional/disputa:** cada valor publica `n_prov` y `n_disp` (§1.3–1.4).

**Formato de ficha:** **Def.** · **Fórmula** · **Unidad · Gran.** (D día, S semana, M mes, A año, P periodo de nómina, AA año por aniversario, RT tiempo real) · **Cortes** (`ORG` = razón social, centro, departamento, equipo, grupo, jefe; `MOD` = modalidad efectiva y viaje; `TJ` = tipo de jornada; `TUR` = horario o turno; `TA` = categoría o tipo de ausencia; `TRAB` = por trabajador) · **Bordes** (adicionales a G1–G10) · **RN** · **Para** (T trabajador, J jefe, RH, Dir dirección, Nom nómina, Aud auditor) · **Semáforo** (valores por defecto, configurables por tenant, `SUPUESTO`) · **Ej.**

Ejemplo de referencia usado en varias fichas (salvo indicación): centro León, marzo 2027, 85 trabajadores L–V 09:00–18:00 con comida no computable (`S_d` = 480), festivo lun 15-mar, tolerancia 10 min.

### 3.1 Plantilla y bases

#### MET-001 · Plantilla sujeta a registro
- **Def.:** personas con relación vigente y sujetas a registro, promedio, al cierre y distintas en el periodo; exentos y sin convenio se informan aparte.
- **Fórmula:** `HC_prom = |R(p)| / díasNaturales(p)`; `HC_cierre = |{e : (e, fin(p)) ∈ R}|`; `HC_dist = |{e : ∃d, (e,d) ∈ R(p)}|`; `Exentos = |{e : (e, fin(p)) ∈ E ∧ IsExempt}|`.
- **Unidad · Gran.:** personas · D S M A P · **Cortes:** `ORG`, modalidad base.
- **Bordes:** semiaditiva (promedio o cierre, nunca suma de días).
- **RN:** RN-240, RN-241 · **Para:** RH, Dir, Nom · **Semáforo:** n/a.
- **Ej.:** 85 vigentes todo marzo + 1 alta el 16-mar → `HC_prom = (85×31 + 16)/31 = 85.52`; `HC_cierre = 86`.

#### MET-002 · Días programados
- **Def.:** trabajador-días en que el horario espera trabajo.
- **Fórmula:** `DP = |PROG(p)|`.
- **Unidad · Gran.:** días · D S M A P · **Cortes:** `ORG`, `MOD`, `TUR`, `TRAB`.
- **Bordes:** rotativos según `pos(d)` (RN-042); flexibles: días laborables de la banda (RN-043); el descanso trabajado no es programado.
- **RN:** RN-040…044 · **Para:** RH, Dir (base de tasas) · **Semáforo:** n/a.
- **Ej.:** 23 días hábiles − 1 festivo = 22 → `DP = 85 × 22 = 1,870`.

#### MET-003 · Días esperados de presencia
- **Def.:** días programados sin ausencia autorizada de día completo.
- **Fórmula:** `DE = |EXP(p)| = |PROG(p)| − |AUT(p)|`.
- **Unidad · Gran.:** días · D S M A P · **Cortes:** `ORG`, `MOD`, `TRAB`.
- **Bordes:** `MedicalLeave` en `PendingValidation` resta como provisional (RN-122); vacaciones colectivas restan (RN-111).
- **RN:** RN-120, RN-131 · **Para:** RH · **Semáforo:** n/a.
- **Ej.:** 1,870 − 40 VAC − 12 ILL − 5 LIC − 3 JUS = **1,810**.

### 3.2 Asistencia y ausentismo

#### MET-004 · Tasa de asistencia
- **Def.:** proporción de días esperados en los que hubo al menos un marcaje vigente.
- **Fórmula:** `TA = |ATT ∩ EXP ∩ CERR| / |EXP ∩ CERR|`. **Identidad de control** (prueba en 11): en días cerrados `|EXP| = |ATT ∩ EXP| + |UNJ| + |PND|`.
- **Unidad · Gran.:** % · D S M A P · **Cortes:** `ORG`, `MOD`, `TUR`, `TRAB`.
- **Bordes:** mide **presencia reportada** (evidencia de marcaje), no tiempo trabajado: para eso, MET-058. Jornada incompleta o solo con marcajes en revisión = asistió (RN-030, RN-124); un día con **solo un marcaje huérfano** cuenta provisionalmente y entra a `ORPH` (MET-059); trabajar en vacaciones (RN-128) no entra (el día no está en `EXP`); día de viaje sin marcaje → `UNJ` o `PND` según `P.Travel.trip_day_without_punch`.
- **RN:** RN-030, 124, 125, 130, 131 · **Para:** J, RH, Dir · **Semáforo:** ≥ 98 % verde · 95–98 % ámbar · < 95 % rojo.
- **Ej.:** 1,792 / 1,810 = **99.0 %**; 11 `UNJ` + 7 `PND` = 18 cierra la identidad.

#### MET-005 · Presencia del día (tiempo real)
- **Def.:** contadores del tablero del día por fecha de jornada y turno.
- **Fórmula:** sobre `PROG_hoy` (programados de hoy con `ExpectedStart ≤ ahora`, o el turno elegido): `Presentes` = estado `Working`/`OnBreak` (RN-022); `ConRetardo` (avisado / sin aviso); `AvisoPendiente` = `LateArrivalNotice` `Sent` sin `ClockIn`; `SinRegistrar` = sin `ClockIn`, sin ausencia, permiso ni aviso y `ahora > ExpectedStart + (grace_in_minutes ?? reminder_in_minutes)`; `AusentesJustificados`, `DeViaje`, `Remotos`, `EnRevisión` (marcajes del día `UnderReview`), `Alertas` (RN-088 activas). `TasaPresencia = Presentes / |PROG_hoy \ AusentesJustificados|`.
- **Unidad · Gran.:** personas, % · RT · **Cortes:** `ORG`, turno, `MOD`.
- **Bordes:** turno nocturno se evalúa en su `WorkdayDate` (turno de las 22:00 de hoy); personal sin horario aparece en `Presentes` pero fuera del denominador; no usa hechos (05 §11.2).
- **RN:** RN-022, 060, 061, 065, 069, 088 · **Para:** J, RH · **Semáforo:** `SinRegistrar > 0` resaltado (icono + texto).
- **Ej.:** RF-REP-001 CA1: turno 22:00 con 40 programados, a las 22:15 → 35 presentes, 2 con aviso pendiente, 3 sin registrar; `TasaPresencia` = 87.5 %.

#### MET-006 · Faltas injustificadas y cobertura de avisos
- **Def.:** días programados sin marcaje ni causa (preliminares y confirmados) y proporción de inasistencias que fueron avisadas.
- **Fórmula:** `FI = |UNJ ∩ CERR|` = `FI_conf + FI_prel`; `TasaFI = FI / |EXP ∩ CERR|`; `CoberturaAviso = (|{(e,d) ∈ UNJ : AbsenceNoticeId ≠ null ∨ aviso de retardo NoArrival}| + |PND|) / (|UNJ| + |PND|)`.
- **Unidad · Gran.:** días, % · D S M A P · **Cortes:** `ORG`, `MOD`, `TRAB`.
- **Bordes:** `Annulled` y `Reclassified` no cuentan (aparecen en el historial de REP-009); un marcaje en revisión impide la falta (RN-030); `FI_prel` es provisional.
- **RN:** RN-065, 124, 125, 185 · **Para:** J, RH · **Semáforo:** `TasaFI` ≤ 0.5 % verde · 0.5–1.5 % ámbar · > 1.5 % rojo.
- **Ej.:** 11 faltas (8 confirmadas, 3 preliminares) / 1,810 = **0.61 %**; 4 de ellas con aviso + 7 `PND` → cobertura = 11/18 = 61 %.

#### MET-007 · Tasas de ausentismo (total y no justificado, D41)
- **Def.:** se reportan **dos métricas**, siempre juntas en el tablero (D41): **ausentismo total** = proporción del tiempo disponible perdido por ausencias no planificadas, **incluidos permisos justificados e incapacidades**; **ausentismo no justificado** = solo faltas injustificadas y avisos aún sin clasificar. Vacaciones, licencias legales y suspensiones se excluyen del numerador y del denominador de ambas.
- **Fórmula (minutos):** denominador común `Den = Σ_{PROG} (S_d − AbsMin[VAC, LIC, SEP])`. `TAus` (total) `= Σ_{PROG} AbsMin[UNJ, PND, ILL, WRK, JUS] / Den`. `TAusNJ` (no justificado) `= Σ_{PROG} AbsMin[UNJ, PND] / Den`, con la parte `PND` marcada como provisional (`n_prov`) porque puede reclasificarse a justificada. Sub-tasa por categoría = mismo denominador (suman `TAus`). Variante en días: igual con día-equivalentes.
- **Unidad · Gran.:** % · D S M A P · **Cortes:** `ORG`, `MOD`, `TUR`, `TA` (jefe: etiquetas de §8), `TRAB` (solo RH).
- **Bordes:** G3, G5; `UnjustifiedAbsence` conserva `X_d` (RN-120) y aporta `S_d` completo; lactancia no es ausencia.
- **RN:** RN-120…122, 129, 131 · **Para:** RH, Dir; J ve ambas tasas (total y no justificada) · **Semáforo:** `TAus` ≤ 3 % verde · 3–5 % ámbar · > 5 % rojo; `TAusNJ` ≤ 1 % verde · 1–2 % ámbar · > 2 % rojo (`SUPUESTO`).
- **Ej.:** numerador total = 5,760 ILL + 5,280 UNJ + 3,360 PND + 2,640 JUS (3 días + 10 permisos de 2 h) = 17,040 min; denominador = 1,870 × 480 − 19,200 VAC − 2,400 LIC = 876,000 → **ausentismo total 1.95 %**; no justificado = (5,280 UNJ + 3,360 PND) / 876,000 = **0.99 %** (0.38 pp provisionales por PND).

#### MET-008 · Ausencia por categoría y tipo
- **Def.:** composición de todas las ausencias (incluidas VAC, LIC y SEP).
- **Fórmula:** `DíasEq_c = Σ_{PROG} AbsMin_c / S_d`; `Mezcla_c = DíasEq_c / Σ_c' DíasEq_c'`; para incapacidades y licencias además `DíasNaturales_c = |{(e,d) ∈ E(p) : AbsenceCategory = c}|` (RN-121, insumo de nómina).
- **Unidad · Gran.:** días-equivalentes, días naturales, % · D S M A P · **Cortes:** `ORG`, `TA`, `MOD`.
- **Bordes:** precedencia de RN-131 (un día = una categoría principal; parciales concurrentes suman en su categoría); en vistas de jefe y dirección se aplican §8.2 y §8.3.
- **RN:** RN-120, 121, 131 · **Para:** RH (detalle), Dir (agregado), J (enmascarado) · **Semáforo:** n/a.
- **Ej.:** VAC 40 (49.7 %), ILL 12 (14.9 %), UNJ 11 (13.7 %), PND 7 (8.7 %), JUS 5.5 (6.8 %), LIC 5 (6.2 %) = 80.5 días-eq.

#### MET-009 · Episodios de ausencia (con índice de Bradford opcional)
- **Def.:** episodio = secuencia máxima de días de `PROG` consecutivos (los días no programados intermedios no la rompen) con la misma categoría ∈ {UNJ, ILL, WRK, JUS de día completo}.
- **Fórmula:** `Episodios_c`; `DuraciónMedia_c = DíasEq_c / Episodios_c`; `Frecuencia = Episodios / HC_prom`. **Bradford** (desactivado por defecto; `P.Reports.bradford_enabled` *(nuevo)*): por trabajador, ventana móvil de 52 semanas, solo `UNJ` `Confirmed`: `B = S² × D` (S = episodios, D = días).
- **Unidad · Gran.:** episodios, días · M A (Bradford: ventana móvil) · **Cortes:** `ORG`, `TA`, `TRAB` (solo RH).
- **Bordes:** el episodio que cruza el corte se atribuye al periodo de su inicio; incapacidades subsecuentes ligadas (RN-122) = un episodio; Bradford **nunca** usa ILL, WRK ni LIC (datos de salud y ausencias legalmente justificadas), no se muestra a jefes y no dispara alertas ni acciones (RN-070, PRV-022). Se justifica solo como lectura de patrón (faltas cortas y frecuentes tienen más impacto operativo que una larga).
- **RN:** RN-122, 124, 126, 131 · **Para:** RH · **Semáforo:** ninguno para Bradford.
- **Ej.:** A con 3 faltas sueltas en 52 semanas → `B = 3² × 3 = 27`; B con 1 episodio de 3 días → `B = 3`.

#### MET-010 · Faltas en ventana móvil de 30 días (art. 47 fr. X)
- **Def.:** por trabajador y fecha `t`, faltas confirmadas en los 30 días naturales que terminan en `t`.
- **Fórmula:** `F30(e,t) = |{d ∈ [t−29, t] : UnjustifiedState(e,d) = Confirmed}|`; población: `Trab≥4 = |{e : max_{t∈p} F30(e,t) ≥ 4}|`, `Trab=3` (prealerta); `Consecutivas(e)` = racha máxima de faltas en días programados consecutivos.
- **Unidad · Gran.:** faltas, personas · D (al día), M A (máximo del periodo) · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** solo `Confirmed`; reclasificadas salen; ventana natural, no laborable.
- **RN:** RN-126; NRM-046; `L.unjustified_absence_rescission_threshold` · **Para:** RH, J (informativo) · **Semáforo:** 3 ámbar · ≥ 4 rojo (alerta AL-06); jamás acción automática.
- **Ej.:** CP-24: confirmadas 3, 10, 17 y 24-feb-2027 → `F30` = 3 el 17-feb (prealerta) y 4 el 24-feb (alerta).

### 3.3 Puntualidad

#### MET-011 · Tasa de puntualidad
- **Def.:** proporción de entradas evaluables sin retardo.
- **Fórmula:** `EVAL = {(e,d) ∈ PROG : ScheduleKind ∈ {Fixed, Rotating} ∨ (Flexible ∧ LateRef definido); ∃ primer ClockIn vigente; P.Attendance.grace_in_minutes ≠ null}`; `LATE = {LateArrival ∧ ¬LateAnnulledByPermission}`; `TP = |EVAL \ LATE| / |EVAL|`. Un retardo justificado sigue siendo retardo (RN-068).
- **Unidad · Gran.:** % · D S M A P · **Cortes:** `ORG`, `MOD`, `TUR`, `TRAB`.
- **Bordes:** sin política (`grace_in_minutes = null`, NRM-047) no se calcula y se muestra MET-016; permiso aprobado → se evalúa contra `AuthorizedArrival` (RN-066); permiso por horas que cubre el inicio desplaza `ExpectedStart` (RN-060).
- **RN:** RN-060, 061, 066, 068 · **Para:** T (propia), J, RH, Dir · **Semáforo:** ≥ 95 % verde · 90–95 % ámbar · < 90 % rojo.
- **Ej.:** 400 entradas evaluables y 22 retardos → 378/400 = **94.5 %** (ámbar).

#### MET-012 · Retardos y minutos de retardo
- **Def.:** número y magnitud de los retardos.
- **Fórmula:** `NR = |LATE|`; `MinR = Σ_{LATE} LateMinutes`; `MinR_prom = MinR / NR`; `Mayores = |LATE ∧ LateIsMajor|`; `Excesivos = |LATE ∧ LateIsExcessive|`; `RetardosPorPersona = NR / HC_dist`. Sin política: `DifEntrada = Σ_{PROG con ClockIn} max(0, ArrivalDiffMinutes)` y `DíasConDiferencia` (NRM-047).
- **Unidad · Gran.:** conteo, minutos · D S M A P · **Cortes:** `ORG`, `MOD`, `TRAB`.
- **Bordes:** `LateMinutes` según `late_minutes_basis` y topado en `S_d` (RN-061); el regreso tardío de pausa no es retardo (MET-015); umbrales de mayor y excesivo nulos por defecto → esas columnas se ocultan.
- **RN:** RN-061, 062 · **Para:** T, J, RH · **Semáforo:** `MinR_prom` ≤ 10 verde · 10–20 ámbar · > 20 rojo.
- **Ej.:** 22 retardos, 418 min → 19 min promedio; 3 mayores (umbral 30 min).

#### MET-013 · Retardos avisados y justificados
- **Def.:** qué parte de los retardos fue comunicada y cuál justificada.
- **Fórmula:** `%Avisados = |LATE ∧ LateNoticeTag ≠ None| / NR`; `%Anticipados = |LATE ∧ LateNoticeTag = NotifiedInAdvance| / NR`; `%Justificados = |LATE ∧ LateJustified| / NR`; `PrecisiónETA = mediana(EtaDeltaMinutes)` sobre retardos avisados; `AvisoSinRetardo` = avisos `Linked` cuyo `ClockIn ≤ ExpectedStart + grace_in_minutes`.
- **Unidad · Gran.:** %, minutos · S M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** el aviso creado offline vale por su hora confiable de creación (RN-065); `NoArrival` se mide en MET-006; con `late_notice_justifies = true` el reporte indica que avisado ⇒ justificado.
- **RN:** RN-065, 068, 181 · **Para:** J, RH · **Semáforo:** `%Avisados` ≥ 60 % verde · 30–60 % ámbar · < 30 % rojo (lectura de comunicación, no de disciplina).
- **Ej.:** de 22 retardos, 9 avisados (40.9 %), 6 con anticipación (27.3 %), 4 justificados (18.2 %); mediana +7 min sobre la hora estimada.

#### MET-014 · Permisos para llegar tarde
- **Def.:** uso y resolución de `LateArrivalPermissionRequest` con fecha de efecto en el periodo.
- **Fórmula:** `Dec = Approved ∪ Rejected ∪ Expired` (sin `Cancelled`); `%Aprobados = |Approved| / |Dec|`; `%Expirados = |Expired| / |Dec|`; `MinCubiertos = Σ LatePermissionMinutes` (solo minutos no trabajados, RN-066); `RetardosEvitados = |{LateAnnulledByPermission}|`; `%Extemporáneos` = solicitados con menos anticipación que `late_permission_min_notice`.
- **Unidad · Gran.:** conteo, %, minutos · S M A · **Cortes:** `ORG`, `TRAB`, con o sin goce.
- **Bordes:** aprobado después del marcaje anula el retardo con historial (CP-07) y cuenta en `RetardosEvitados`; en series cada fecha cuenta aparte; aprobado con otra hora usa `AuthorizedArrival`.
- **RN:** RN-066, 182, 203 · **Para:** J, RH · **Semáforo:** `%Expirados` ≤ 5 % verde · 5–15 % ámbar · > 15 % rojo (mide la respuesta del aprobador).
- **Ej.:** 30 solicitudes, 2 canceladas → 24 aprobadas (85.7 %), 1 rechazada, 3 expiradas (10.7 %); 2,450 min cubiertos.

#### MET-015 · Salidas anticipadas, pausas excedidas y regresos tardíos
- **Fórmula:** `NSA = |{EarlyDepartureMinutes > 0}|`, `MinSA = Σ EarlyDepartureMinutes`, `%SA_avisadas = |{EarlyDepartureNotified}| / NSA`; `NPE`, `MinPE` sobre `BreakOverrunMinutes`; `NRT`, `MinRT` sobre `LateReturnMinutes`; horario flexible: `MinFaltante = Σ HoursShortfallMinutes`.
- **Unidad · Gran.:** conteo, minutos · D S M A P · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** sin `ClockOut` no hay salida anticipada (RN-063); lactancia en modo reducción no la genera (NRM-045); `grace_out_minutes = null` → no se calcula `NSA`.
- **RN:** RN-026, 043, 063, 064, 067 · **Para:** J, RH · **Semáforo:** n/a.
- **Ej.:** 7 salidas anticipadas (310 min, 2 avisadas), 15 pausas excedidas (190 min), 1 regreso tardío (30 min).

#### MET-016 · Hora de entrada respecto al inicio programado
- **Def.:** distribución de `ArrivalDiffMinutes` (con signo) en intervalos de 5 min.
- **Fórmula:** `Hist[k] = |{(e,d) ∈ PROG : ArrivalDiffMinutes ∈ [5k, 5k+5)}|`, k ∈ [−12, 11] con colas abiertas; `Mediana` y `P90` interpolados del histograma.
- **Unidad · Gran.:** conteo por intervalo, minutos · S M A · **Cortes:** `ORG`, `TUR`.
- **Bordes:** existe aun sin política de tolerancia (es la vista de NRM-047); la entrada anticipada excluida del cómputo (RN-071) se grafica con su hora real.
- **RN:** RN-060, 061, 071 · **Para:** J, RH · **Semáforo:** n/a.
- **Ej.:** turno 09:00, 400 entradas: mediana +2 min, P90 +9 min; pico en [+5, +10) con 96 entradas (09 §6.4).

### 3.4 Jornada y límites legales

#### MET-017 · Horas programadas y esperadas
- **Fórmula:** `HP = Σ_{PROG} S_d / 60`; `HE = Σ_{PROG} X_d / 60`.
- **Unidad · Gran.:** horas · D S M A P · **Cortes:** `ORG`, `MOD`, `TJ`, `TUR`, `TRAB`.
- **Bordes:** flexible con objetivo semanal (RN-043): solo en S/M/A con `T_w` (en D se muestra "—"); faltas y avisos sin clasificar no restan de `X_d`.
- **RN:** RN-040, 043, 060, 120, 129 · **Para:** T, J, RH · **Semáforo:** n/a.
- **Ej.:** 1,870 días × 8 h = 14,960 h programadas; 60 días autorizados completos (480 h) y 10 permisos de 2 h (20 h) → `HE` = 14,460 h.

#### MET-018 · Horas trabajadas efectivas
- **Fórmula:** `HT = Σ_{R} W_d / 60` (todas las fechas, con o sin horario); `HT_prov = Σ ProvisionalMinutes / 60`; `HT_disp = Σ DisputedMinutes / 60`; `HT_porDía = HT / |TRAB|`. **Por día natural:** se reasignan `MinutesPrev/Same/NextCalendarDate` a su fecha calendario (RN-049).
- **Unidad · Gran.:** horas · D S M A P · **Cortes:** `ORG`, `MOD`, `TJ` (`WorkdayType`), tipo de día, `TRAB`.
- **Bordes:** incompletas aportan solo tramos cerrados (RN-025); `EmergencyMinutes` incluidos y desglosados; exentos solo en la vista "toda la plantilla". `ProvisionalMinutes` incluye la parte de `W_d` de las pausas sin clasificar como unión con los tramos en revisión (RN-027), y así `HT_prov`; su desglose por causa es una parte posterior (10 BLK-F1-016) y la duración real de esas pausas no se suma a `HT`.
- **RN:** RN-027, 045, 049, 089 · **Para:** T, J, RH, Dir, Nom · **Semáforo:** n/a.
- **Ej.:** 14,212 h (61 h provisionales, 8 h en disputa); 7.93 h por día trabajado.

#### MET-019 · Cumplimiento de jornada
- **Def.:** cuánto de lo esperado se trabajó en días esperados, sin compensar faltantes con extra.
- **Fórmula:** `CJ = Σ_{EXP} min(W_d, X_d) / Σ_{EXP} X_d`; `Diferencia = Σ_{EXP} (W_d − X_d)` (con signo); `DíasSubjornada = |{(e,d) ∈ EXP ∩ ATT : W_d < X_d − P.Reports.shortfall_threshold_minutes}|` (*nuevo* parámetro de reporte, defecto 15).
- **Unidad · Gran.:** %, horas, días · S M A P (D solo para la lista) · **Cortes:** `ORG`, `MOD`, `TJ`, `TRAB`.
- **Bordes:** faltas aportan `W_d = 0`; incompletas aparecen como subjornada con su bandera (sin imputar el tramo abierto); flexible semanal se evalúa por semana contra `T_w`.
- **RN:** RN-025, 027, 043, 060 · **Para:** J, RH · **Semáforo:** ≥ 98 % verde · 95–98 % ámbar · < 95 % rojo.
- **Ej.:** RF-REP-006 CA1: semana con 46 h esperadas y 47.5 h trabajadas sin días por debajo → `CJ` = 100 %, `Diferencia` = +1.5 h (su autorización en MET-030).

#### MET-020 · Jornadas incompletas
- **Fórmula:** `JI = |{IsIncomplete}|`; `DM = |{(e,d) ∈ R : vig(e,d)}|`; `%JI = JI / DM`; `JI_vencidas = |{IsIncomplete ∧ MissingPunch abierto > P.Attendance.missing_punch_escalation_days}|`.
- **Unidad · Gran.:** conteo, % · D S M A P · **Cortes:** `ORG`, `MOD`, `TRAB`.
- **Bordes:** estado actual (una incompleta corregida deja de contar y aparece en MET-043); minutos del tramo abierto = 0 (RN-025).
- **RN:** RN-005, 022, 025 · **Para:** T, J, RH · **Semáforo:** ≤ 1 % verde · 1–3 % ámbar · > 3 % rojo.
- **Ej.:** 1,830 días con marcajes, 14 incompletas (0.77 %), 3 vencidas.

#### MET-021 · Semanas sobre el máximo legal semanal (art. 59)
- **Def.:** trabajador-semanas cuyo tiempo ordinario, medido con base legal, desborda el máximo semanal vigente (48/46/44/42/40 h según año).
- **Fórmula:** `LegalOverflow_w` = `Overflow_w` de RN-081 calculado con la base legal de RN-082 (columna `LegalOverflowMinutes` del hecho semanal); `SSM = |{(e,w) ∈ SEM : LegalOverflow_w > 0}|`; `%SSM = SSM / |{(e,w) ∈ SEM : EffectiveMinutesWeek > 0}|`; `HorasExceso = Σ LegalOverflow_w / 60`.
- **Unidad · Gran.:** trabajador-semanas, %, horas · S M A (por `WeekAnchorDate`) · **Cortes:** `ORG`, `MOD`, `TJ`, `TRAB`.
- **Bordes:** semanas que cruzan un cambio de año usan `L.week_crossing_rule` y el reporte la muestra (NRM-025); semanas parciales sin prorrateo; `EmergencyMinutes` excluidos (RN-089).
- **RN:** RN-006, 081, 082, 085 · **Para:** RH, Dir · **Semáforo:** 0 verde · > 0 rojo.
- **Ej.:** CP-16: horario 6×8 en la semana del 4-ene-2027 → 2,880 > 2,760 → 120 min de exceso; RF-REP-009 CA1: 3 trabajadores sobre 46 h → `SSM` = 3.

#### MET-022 · Horarios programados sobre el máximo semanal
- **Def.:** trabajadores cuyo horario asignado programa en una semana más que el tope legal de esa semana, hoy y en los próximos 60 días (anticipa 2028–2030).
- **Fórmula:** `HSM(w) = |{e : Σ_{d∈w} S_d > LegalCapMinutes_w}|` para `w` del periodo; prospectiva desde las asignaciones vigentes (servicio de horarios, no del hecho).
- **Unidad · Gran.:** personas · S (y prospectiva) · **Cortes:** `ORG`, `TUR`.
- **Bordes:** una distribución acordada no permite superar el tope semanal; rotativos por la semana real del ciclo.
- **RN:** RN-006, 047; RF-TUR-012 · **Para:** RH · **Semáforo:** 0 verde · > 0 rojo.
- **Ej.:** UX-070: "34 horarios exceden 46 h" en enero de 2027.

#### MET-023 · Jornadas de más de 12 horas (art. 68)
- **Fórmula:** `J12 = |{TotalDailyLimitExceededMinutes > 0}|`; `MinSobre12 = Σ TotalDailyLimitExceededMinutes`.
- **Unidad · Gran.:** conteo, minutos · D S M A · **Cortes:** `ORG`, `TJ`, `TRAB`.
- **Bordes:** se evalúa por jornada (`W_d − EmergencyMinutes`, RN-085) y la fila diaria suma los excesos de sus jornadas; las triples cuentan.
- **RN:** RN-085; NRM-023 · **Para:** J, RH, Dir · **Semáforo:** 0 verde · > 0 rojo.
- **Ej.:** CP-14: 07:00–20:00 con 30 min de comida → `W_d` 750 → `J12` = 1 con +30 min.

#### MET-024 · Jornada ordinaria sobre el máximo diario (art. 61)
- **Def.:** días programados con jornada ordinaria mayor que `L_d` (8/7/7.5 h), con o sin acuerdo de distribución documentado, y días con excedente sobre el límite legal.
- **Fórmula:** `DLD_acuerdo = |{(e,d) ∈ PROG : S_d > L_d ∧ DailyLegalLimitExceededByAgreement}|`; `DLD_sin = |{(e,d) ∈ PROG : S_d > L_d ∧ ¬DailyLegalLimitExceededByAgreement}|`; `DExcLegal = |{ExcessOverLegalMinutes > 0}|`, `MinExcLegal = Σ ExcessOverLegalMinutes`.
- **Unidad · Gran.:** días, minutos · D S M A · **Cortes:** `ORG`, `TJ`, `TUR`, `TRAB`.
- **Bordes:** `L_d` de menores de 16 = 360 (RN-046); el excedente legal es extra legítima si respeta MET-032: es indicador, no infracción.
- **RN:** RN-046, 047, 080, 082; ZG-06 · **Para:** RH · **Semáforo:** `DLD_sin` > 0 rojo · `DLD_acuerdo` > 0 ámbar (riesgo jurídico).
- **Ej.:** CP-17: distribución documentada 5 × 552 min (diurna) → 5 días por semana en `DLD_acuerdo`.

#### MET-025 · Descansos intrajornada y entre jornadas
- **Fórmula:** (a) `%SinPausaMín = |{MinBreakNotTaken}| / |{(e,d) ∈ TRAB : ContinuousShift}|`; (b) `PausaNoRegistrada = |{BreakNotRecorded}|`; (c) `DescansoCorto = |{ShortRestBeforeMinutes ≠ null}|`, `MínimoObservado = min(ShortRestBeforeMinutes)`.
- **Unidad · Gran.:** conteo, %, minutos · D S M A · **Cortes:** `ORG`, `TJ`, `TRAB`.
- **Bordes:** (a) solo jornadas continuas (sin horario = no partida, RN-028); pausas computables cuentan como pausa; (c) es informativa (umbral `SUPUESTO` de 8 h, RN-032); jornada doble dispara (c). Si la STPS incluye pausas en `registration_min_fields`, (b) sube de severidad (RN-242).
- **RN:** RN-026, 028, 032, 242; NRM-022 · **Para:** RH, J · **Semáforo:** (a) ≤ 2 % verde · 2–10 % ámbar · > 10 % rojo.
- **Ej.:** 1,600 jornadas continuas, 48 sin 30 min de pausa → 3.0 %; 6 descansos entre jornadas < 8 h (mínimo 6 h 40 min).

#### MET-026 · Séptimo día consecutivo (art. 69)
- **Fórmula:** `D7 = |{SeventhConsecutiveDay}|`; `TrabConD7 = |{e : ∃d, SeventhConsecutiveDay}|`; `SemanasTodoTrabajado = |{(e,w) : NoRestDayInWeek}|` (`NoRestDayInWeek` = los 7 días de la semana con `W_d > 0`).
- **Unidad · Gran.:** conteo · D S M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** cualquier `DayKind` cuenta (RN-050); viajes cuentan.
- **RN:** RN-041, 050; NRM-033 · **Para:** RH, J · **Semáforo:** 0 verde · > 0 rojo.
- **Ej.:** CP-19 (c): trabaja lun 6 a dom 12-sep → `D7` = 1 (domingo `RestDay`, que además suma 480 min en MET-027).

#### MET-027 · Trabajo en descanso, festivo y domingo
- **Fórmula:** `MinDescanso = Σ RestDayWorkMinutes` y sus días; `MinFestivo = Σ HolidayWorkMinutes` y sus días; `FestivoSinDesignación = |{HolidayWorkWithoutDesignation}|`; `Domingos = |{SundayWork}|`; `SinDescansoSemanal = |{WorkedWithoutWeeklyRest}|`.
- **Unidad · Gran.:** minutos, días · D S M A P · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** atribución por `WorkdayDate` (S-05 de 03) con reparto calendario disponible; lo que excede `L_d` va a extra (RN-080); menores → alerta alta (RN-051).
- **RN:** RN-041, 049, 050, 051 · **Para:** RH, Nom, J · **Semáforo:** `FestivoSinDesignación` > 0 ámbar.
- **Ej.:** CP-19 (a): 16-sep-2027 con designación, 8 h → `MinFestivo` 480; sin designación → +1 `FestivoSinDesignación`.

### 3.5 Horas extra

#### MET-028 · Minutos excedentes y horas extra pagables
- **Fórmula (semana):** `OTmin_w` (base de `P.Overtime.overtime_basis`), `PayableHours_w = floor(OTmin_w / 60)`, `Remainder_w = OTmin_w mod 60` (RN-083). **Periodo:** `HEX = Σ` horas asignadas a días del periodo (RN-084); `Remanente = Σ Remainder_w` por `WeekAnchorDate`; `MinEmergencia = Σ EmergencyMinutes` (aparte: no es extra, RN-089); comparativo `OTmin_w^legal` (RN-082).
- **Unidad · Gran.:** minutos, horas · D (horas asignadas) S M A P · **Cortes:** `ORG`, `MOD`, `TJ`, `TRAB`.
- **Bordes:** semana en curso = provisional "semana a la fecha" (RN-225); los minutos bajo el umbral de detección acumulan (RN-087); con `remainder_handling = pay_fraction` las fracciones se clasifican y `Remanente` = 0.
- **RN:** RN-082, 083, 087, 089, 225 · **Para:** J, RH, Nom · **Semáforo:** n/a (ver MET-031/032).
- **Ej.:** CP-13 (a): 5 × 25 min = 125 → 2 h pagables + 5 min de remanente.

#### MET-029 · Horas dobles, triples y exceso ilegal
- **Fórmula:** `HD = Σ OtDoubleHours`; `HTr = Σ OtTripleHours`; `HIleg = Σ OtIllegalHours` (se exportan como triples); `HMen = Σ OtMinorHours`; por semana, `Dias` por banda (`DaysWithDouble`, `DaysWithTriple`, RN-090).
- **Unidad · Gran.:** horas, días · D S M A P · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** clasificación independiente de la autorización (RN-084); topes por año (dobles 9/9/10/11/12; triples 4) y regla de cruce (RN-006).
- **RN:** RN-084, 090 · **Para:** Nom, RH, J · **Semáforo:** `HIleg` > 0 rojo · `HMen` > 0 rojo.
- **Ej.:** CP-11: 660 min → 9 dobles (lun 3, mar 2, mié 2, jue 2) y 2 triples (vie); CP-12: 900 min → 9 D, 4 T y 2 ilegales.

#### MET-030 · Autorización de la extra
- **Fórmula:** `OTmin_p = Σ (OtPreAuthorized + OtRatified + OtNotRatified + OtPending)`; `%Autorizada = (PreAuthorized + Ratified) / OTmin_p`; `%NoRatificada = NotRatified / OTmin_p`; `%Pendiente = Pending / OTmin_p`; `AntigüedadPendiente` = días desde la jornada (mediana y máximo).
- **Unidad · Gran.:** %, minutos, días · D S M A P · **Cortes:** `ORG`, `TRAB`, aprobador.
- **Bordes:** lo no ratificado sigue registrado y clasificado (P-3); tras el cierre solo ratifica RH (RN-086); `WeeklyAccumulated` cuenta como pendiente hasta ratificarse (RN-087).
- **RN:** RN-086, 087, 186 · **Para:** J, RH, Nom, Dir · **Semáforo:** `%Autorizada` ≥ 90 % verde · 70–90 % ámbar · < 70 % rojo; `%Pendiente` > 0 al cierre ámbar.
- **Ej.:** 120 min preautorizados + 80 no autorizados de los que el jefe ratifica 60 (RF-HEX-003 CA1) → `%Autorizada` = 180/200 = 90 %; `%NoRatificada` = 10 %.

#### MET-031 · Utilización del tope semanal de dobles
- **Fórmula:** `U_w(e) = OTmin_w / DoubleCapMinutes_w`; `U_máx = max_e U_w`; `Trab≥α = |{e : U_w ≥ P.Overtime.alert_pct_of_double_cap / 100}|`; `Trab>100 = |{e : OTmin_w > DoubleCapMinutes_w}|`.
- **Unidad · Gran.:** %, personas · S (M A: semanas por `WeekAnchorDate`) · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** menores: cualquier extra es violación (MET-032); en el tablero la semana en curso usa trabajado + proyección (RN-088).
- **RN:** RN-084, 088 · **Para:** J, RH · **Semáforo:** < 80 % verde · 80–100 % ámbar · > 100 % rojo.
- **Ej.:** tope 9 h y 7:30 acumuladas el jueves → `U` = 450/540 = 83 % (alerta AL-01).

#### MET-032 · Excesos de límites de extra y extra de menores
- **Fórmula:** `DíasMás4h = |{DailyOvertimeLimitExceededMinutes > 0}|`; `SemMás4Días = |{OvertimeDaysLimitExceeded}|`; `SemIlegal = |{IllegalOvertime}|`; `SemSobre784 = |{AboveArt784Threshold}|`; `MenoresConExtra = |{e : IsMinor ∧ (OtMinorHours > 0 ∨ MinorViolation)}|`; `RestringidosConExtra` = personas con `OvertimeRestricted` (art. 166) y minutos excedentes > 0.
- **Unidad · Gran.:** conteo · D S M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** `triples_count_toward_days_limit` (S-04 de 01) cambia `SemMás4Días` y se declara; emergencia excluida.
- **RN:** RN-051, 085, 086; NRM-029, 030 · **Para:** RH, Dir, J · **Semáforo:** > 0 rojo, salvo `SemSobre784` (ámbar, carga de la prueba art. 784).
- **Ej.:** CP-13: 5 días con minutos en banda doble → `SemMás4Días` = 1; CP-15: menor con 1 h → `MenoresConExtra` = 1.

#### MET-033 · Tasa de horas extra
- **Fórmula:** `THE = Σ OTmin / Σ OrdinaryMinutes`; `%TrabConExtra = |{e : Σ_p OTmin(e) > 0}| / HC_dist`; `ExtraPorPersona = HEX / HC_prom`.
- **Unidad · Gran.:** %, horas · S M A P · **Cortes:** `ORG`, `MOD`, `TJ`.
- **Bordes:** declara la base (pactada o legal, RN-082).
- **RN:** RN-080…083 · **Para:** RH, Dir · **Semáforo:** ≤ 5 % verde · 5–10 % ámbar · > 10 % rojo.
- **Ej.:** planta de 500 personas: 62,000 min extra / 690,000 min ordinarios = 9.0 % (ámbar); 41 % de la plantilla con extra.

### 3.6 Vacaciones

Fuente: `rep.VacationPeriodFact` (estado por periodo `k`) y la columna diaria `VacationDayDeducted`. `Derecho_k = Generated_k + Adjustments_k` (RN-101, RN-105).

#### MET-034 · Saldo de vacaciones
- **Fórmula:** por periodo `Available_k = Generated_k + Adjustments_k − Taken_k − Scheduled_k − Pending_k` (RN-105); `Saldo(e,t) = Σ_k Available_k` (puede ser negativo por adelanto); `DíasAdeudados = Σ_e Σ_k (Derecho_k − Taken_k)` (pasivo en días, sin montos); `SaldoMedio = DíasAdeudados / HC_cierre`.
- **Unidad · Gran.:** días · al corte (semiaditiva) D M A AA · **Cortes:** `ORG`, `TRAB`, antigüedad.
- **Bordes:** periodos `MarkedExpired` salen del saldo y se listan aparte; `PrescriptionReached` sin marcar sigue en el saldo con leyenda (RN-103); bajas → REP-016.
- **RN:** RN-101, 103, 105 · **Para:** T (propio), J (equipo, sin ajustes), RH, Dir (agregado) · **Semáforo:** `Saldo` > `E_k` vigente ámbar · > 2 × `E_k` rojo (RF-VAC-011 "saldo acumulado").
- **Ej.:** CP-20: 2026 con 2 y 2027 con 22 → solicita 4 días → 2026 = 0 y 2027 = 20; `Saldo` = 20.

#### MET-035 · Vacaciones tomadas y tasa de uso
- **Fórmula:** `DíasTomados(p) = Σ_{E(p)} VacationDayDeducted` (fechas disfrutadas en `p`); `TasaUso_k = Taken_k / Derecho_k` al terminar el año de servicio (AA); `TomadosPorPersona = DíasTomados / HC_prom`.
- **Unidad · Gran.:** días, % · D S M A AA · **Cortes:** `ORG`, `TRAB`, origen (individual/colectiva).
- **Bordes:** reintegros (RN-107/108) restan; medio día = 0.5.
- **RN:** RN-104, 105, 107, 108, 111 · **Para:** T, J, RH, Dir · **Semáforo:** `TasaUso_k` < 50 % al cierre del año de servicio ámbar.
- **Ej.:** marzo: 40 días / 85.52 = 0.47 días por persona.

#### MET-036 · Días por vencer en la ventana de 6 meses
- **Def.:** días de periodos cuya fecha límite (`GrantDeadline_k`, RN-102) cae en el horizonte `h` y no están tomados ni aprobados con fechas dentro de la ventana.
- **Fórmula:** `PorVencer(e,t,h) = Σ_{k : t ≤ GrantDeadline_k ≤ t+h} max(0, Derecho_k − TakenByGrantDeadline_k − ScheduledByGrantDeadline_k)`; `TrabPorVencer = |{e : PorVencer > 0}|`; `h` ∈ {30, 60, 90} días (RF-REP-008 CA1).
- **Unidad · Gran.:** días, personas · D (al corte) · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** solicitudes `Pending` no cuentan como programadas; adelantos no afectan el periodo origen.
- **RN:** RN-102, 105 · **Para:** T, J, RH · **Semáforo:** días por vencer con ≤ 30 días al límite rojo · 31–60 ámbar.
- **Ej.:** aniversario 10-mar-2027 (`E` = 16), 4 tomados y 5 aprobados para julio → el 11-ago-2027 `PorVencer` = 7 (alerta AL-08).

#### MET-037 · Concesión y disfrute dentro de 6 meses (art. 81)
- **Def.:** periodos cuya ventana venció en `p` y cuyos días se concedieron (aprobados antes del límite) o se disfrutaron dentro de ella.
- **Fórmula:** `V(p) = {(e,k) : GrantDeadline_k ∈ p ∧ sin baja antes del límite}`; `%Concedido = |{(e,k) ∈ V : ApprovedByGrantDeadline_k ≥ Derecho_k}| / |V|`; `%Disfrutado = |{(e,k) ∈ V : TakenByGrantDeadline_k ≥ Derecho_k}| / |V|`; `DíasNoConcedidos = Σ_V max(0, Derecho_k − ApprovedByGrantDeadline_k)`.
- **Unidad · Gran.:** %, días · M A (por `GrantDeadline`) · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** bajas antes del límite → proporcionales (RN-109); días reintegrados por incapacidad (RN-107) cuentan como no disfrutados; licencia larga dentro de la ventana → bandera "licencia en ventana" (no ajusta la fórmula).
- **RN:** RN-101, 102, 105, 107, 109; NRM-040 · **Para:** RH, Dir · **Semáforo:** `%Concedido` ≥ 95 % verde · 80–95 % ámbar · < 80 % rojo.
- **Ej.:** 120 aniversarios en marzo 2027 → ventanas vencen en septiembre: 110 concedidos (91.7 %, ámbar) y 84 disfrutados (70 %).

#### MET-038 · Bloque continuo (art. 78)
- **Fórmula:** `Required_k = min(L.vacation_min_continuous_days, E_k)`; el periodo cumple si `LongestBlockDays_k ≥ Required_k` (bloque según RN-106: tomados + aprobados); `%Bloque = |{(e,k) ∈ V(p) : cumple}| / |V(p)|`; `EnRiesgo` = periodos activos con `ContinuousBlockAtRisk`.
- **Unidad · Gran.:** %, conteo · M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** descansos y festivos intermedios no rompen el bloque; el trabajador que confirmó distribuir de otra forma (`continuous_block_enforcement = warn`) se marca "confirmado por el trabajador" (art. 78 le da esa potestad).
- **RN:** RN-106; NRM-039 · **Para:** RH · **Semáforo:** < 90 % ámbar (informativo).
- **Ej.:** `E_k` = 14 → `Required` = 12; tomó 5 + 5 + 4 → bloque máximo 5 → no cumple (confirmado por el trabajador).

#### MET-039 · Periodos por prescribir y prescritos
- **Fórmula:** `PorPrescribir = |{(e,k) : PeriodState = PorPrescribir}|` y `Σ Available_k`; `Prescritos = |{PrescriptionReached}|` y sus días; `MarcadosVencidos = |{MarkedExpired}|`.
- **Unidad · Gran.:** conteo, días · D (al corte) M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** nunca se descuentan solos (RN-103).
- **RN:** RN-103; RF-VAC-011 · **Para:** RH · **Semáforo:** por prescribir > 0 ámbar · prescritos > 0 rojo.
- **Ej.:** aniversario 10-mar-2027 con 3 días sin tomar → por prescribir desde 12-jul-2028; prescritos el 10-sep-2028.

#### MET-040 · Constancias anuales (art. 81)
- **Fórmula:** `A(p) = {(e,k) : AnniversaryDate_k ∈ p}`; `%Generadas = |{StatementStatus ≠ NotGenerated}| / |A|`; `%Entregadas`; `%Acusadas = |{Acknowledged}| / |A|`; `SinAcuseVencidas` = generadas hace > 5 días sin acuse (RN-110).
- **Unidad · Gran.:** %, conteo · M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** con versiones por cambio de fechas cuenta la última.
- **RN:** RN-110; NRM-041 · **Para:** RH, Aud · **Semáforo:** `%Generadas` 100 % verde, si no rojo · `%Acusadas` ≥ 90 % verde.
- **Ej.:** RF-VAC-010 CA1: 120 aniversarios → 120 generadas (100 %), 112 acusadas (93.3 %).

### 3.7 Cumplimiento y calidad del registro

#### MET-041 · Marcajes por estado
- **Fórmula:** `NM = Σ PunchCount` (incluye agregados por corrección); `%Válidos = Σ PunchValidCount / NM`; `%EnRevisión = Σ PunchUnderReviewCount / NM` (estado actual); `%IngresoRevisión = Σ PunchInitialUnderReviewCount / NM` (estado inicial, RN-144); `%Invalidados = Σ PunchInvalidatedCount / NM`; `%PorCorrección = Σ PunchByCorrectionCount / NM`; `IntentosRechazados = Σ PunchAttemptRejectedCount` (no son marcajes).
- **Unidad · Gran.:** %, conteo · D S M A · **Cortes:** `ORG`, `MOD`, método, `TRAB`.
- **Bordes:** `%IngresoRevisión` mide la configuración de verificación; `%EnRevisión` mide el rezago.
- **RN:** RN-144, 170, 180 · **Para:** RH, Dir, Aud · **Semáforo:** `%EnRevisión` (periodo terminado) ≤ 0.5 % verde · ≤ 2 % ámbar · > 2 % rojo; `%IngresoRevisión` ≤ 3 % verde · 3–8 % ámbar · > 8 % rojo.
- **Ej.:** 10,000 marcajes: 420 ingresaron a revisión (4.2 %, ámbar), quedan 35 (0.35 %), 12 invalidados, 58 agregados por corrección.

#### MET-042 · Revisión de marcajes: pendientes, antigüedad y resolución
- **Fórmula** (`rep.RequestFact`, `CaseKind = PunchReview`): `Pendientes(t)`; `Antigüedad = t − TrustedTimestamp` (mediana, P90, máx.); `TResolución = ResolvedAt − CreatedAt` (mediana, P90); `%EnSLA = |{TResolución ≤ P.Reports.review_sla_hours}| / resueltos` (*nuevo*, defecto 48 h laborables); `%AutoRevalidados` (RN-145); `%ValidaciónMasiva`.
- **Unidad · Gran.:** conteo, horas, % · D S M A · **Cortes:** `ORG`, señal/motivo, revisor.
- **Bordes:** invalidar es una corrección (RN-170): el caso termina cuando esa corrección se resuelve; una reapertura (`Valid → UnderReview`) es caso nuevo.
- **RN:** RN-145, 170, 180, 206 · **Para:** RH, J revisor · **Semáforo:** P90 de antigüedad ≤ 48 h verde · ≤ 120 h ámbar · > 120 h rojo.
- **Ej.:** 420 casos: mediana 6 h, P90 41 h, 88 % en SLA, 31 % auto-revalidados.

#### MET-043 · Correcciones por estado y jornadas corregidas
- **Fórmula** (`rep.CorrectionFact`, `ProposedAt ∈ p`): conteos por `FinalStatus`, `Origin`, `Kind`; `TasaAceptación_emp = Accepted / (Accepted + Rejected + NoResponse)` para origen empleador; `TasaRespuesta_trab = (Accepted + Rejected) / (Accepted + Rejected + NoResponse)`; `%JornadasCorregidas = |{IsCorrected}| / DM` (DM de MET-020); `TRespuesta = mediana(RespondedAt − DeliveredAt)`; `%Extemporáneas`; `%DeObjeción`; avance de lote = `Accepted / tamaño`.
- **Unidad · Gran.:** conteo, %, días · S M A · **Cortes:** `ORG`, origen, tipo, motivo de catálogo, lote.
- **Bordes:** una contrapropuesta (`IsCounterProposal`) se cuenta aparte para no duplicar la solicitud original `Withdrawn`; en cadenas cuenta cada eslabón.
- **RN:** RN-160…167, 187 · **Para:** RH, Aud, Dir (agregado) · **Semáforo:** `%JornadasCorregidas` ≤ 2 % verde · 2–5 % ámbar · > 5 % rojo; `TasaRespuesta_trab` ≥ 90 % verde.
- **Ej.:** 90 propuestas del empleador: 78 aceptadas, 4 rechazadas, 6 sin respuesta, 2 pendientes → aceptación 78/88 = 88.6 %; respuesta 82/88 = 93.2 %.

#### MET-044 · Disputas y correcciones sin consentimiento
- **Fórmula:** `JD = |{IsDisputed}|`, `%JD = JD / DM`; `SinConsentimiento = |{FinalStatus = EmployerResolved}|` (indicador `CorrectionWithoutConsent`, RN-164); `MinEnDisputa = Σ DisputedMinutes`; desenlace de desacuerdos: sobre `D = {propuestas del empleador Rejected o NoResponse}`, `%Impuestas = |D → EmployerResolved| / |D|`, `%Retiradas`, `%NuevaPropuestaAceptada`; `CasosObjeción` abiertos (D29).
- **Unidad · Gran.:** conteo, %, minutos · S M A · **Cortes:** `ORG`, `TRAB`, rol que resolvió.
- **Bordes:** estado actual: si una corrección aceptada posterior sustituye el valor, `IsDisputed` desaparece (RN-162) pero la corrección sigue contando en `SinConsentimiento` de su periodo.
- **RN:** RN-162, 164, 187; D14, D29 · **Para:** RH, Dir, Aud · **Semáforo:** `%JD` ≤ 0.1 % verde · 0.1–0.5 % ámbar · > 0.5 % rojo.
- **Ej.:** CP-26: 1 corrección resuelta por el empleador → `JD` = 1 de 1,830 (0.05 %), 90 min en disputa (18:00 vigente vs. 19:30 alegado).

#### MET-045 · Trabajadores con convenio aceptado
- **Fórmula:** al corte `t`: `%Convenio = |{e ∈ R(t) : AgreementStatus = Accepted}| / |R(t)|`; `PendReaceptación = |{PendingReacceptance}|`; `SinConvenio = |{WithoutAgreement ∨ Declined}|`; en el periodo `%JornadasSinConvenio = |{(e,d) ∈ TRAB : NoAgreement}| / |TRAB|`.
- **Unidad · Gran.:** %, personas · D (al corte) M A · **Cortes:** `ORG`, canal de aceptación (app, papel, CCT, RIT), versión.
- **Bordes:** `PendingReacceptance` sigue ligado a la versión anterior (RN-168): no cuenta como "sin convenio" pero se muestra; antes de `MandatoryFrom` semáforo neutro (G6).
- **RN:** RN-168, 189; D15; NRM-014 · **Para:** RH, Dir, Aud · **Semáforo:** 100 % verde · 95–< 100 % ámbar · < 95 % rojo.
- **Ej.:** 1,240 trabajadores y 52 sin convenio → 95.8 % (ámbar); RF-REP-010 CA1: centro con 12 % sin convenio → rojo y lista.

#### MET-046 · Resúmenes semanales confirmados, objetados y sin respuesta
- **Fórmula** (hecho semanal por `WeekAnchorDate`): `G = |{(e,w) : AckStatus ≠ NotApplicable ∧ plazo vencido o respondido}|`; `%Confirmados = |{Acknowledged}| / |G|`; `%Objetados`; `%SinRespuesta`; variante de defendibilidad `%ConfirmadoAlguna` = semanas con alguna versión `Acknowledged`; `DíasObjetados = Σ ObjectedDays`; `CasosObjeción` (uno por resumen objetado, D29) abiertos y su tiempo de resolución.
- **Unidad · Gran.:** %, conteo · S M A · **Cortes:** `ORG`, `TRAB`.
- **Bordes:** cuenta el estado de la **última versión** (RN-169: un cambio posterior emite versión nueva; la respuesta anterior queda como evidencia); exentos y semanas sin relación no generan; desconexión extiende plazos (RN-150); `weekly_summary_enabled = false` → n/a.
- **RN:** RN-169, 188; D21, D29; NRM-016 · **Para:** RH, Dir, Aud; T los propios · **Semáforo:** `%Confirmados` ≥ 90 % verde · 75–90 % ámbar · < 75 % rojo.
- **Ej.:** 4 semanas × 85 = 340: 290 confirmados (85.3 %), 12 objetados (3.5 %), 38 sin respuesta (11.2 %).

#### MET-047 · Latencia de sincronización offline
- **Def.:** tiempo entre la hora confiable de un marcaje capturado sin conexión y su recepción (`SyncDelaySeconds`, RN-001).
- **Fórmula:** histograma diario `SyncDelayB0..B7` con límites ≤ 1 min, ≤ 15 min, ≤ 1 h, ≤ 6 h, ≤ 24 h, ≤ 72 h, ≤ 168 h, > 168 h (solo `CapturedOffline`); `%Offline = Σ PunchOfflineCount / NM`; `P50`, `P95` = límite superior del primer intervalo cuyo acumulado alcanza 50 % / 95 % (exacto en el detalle desde `time.PunchView`); `%FueraVentana = Σ PunchOfflineDelayExceededCount / Σ PunchOfflineCount` (`OfflineDelayExceeded`, 72 h por defecto, D25).
- **Unidad · Gran.:** %, horas · D S M A · **Cortes:** `ORG`, `MOD`, canal (app o kiosco), `TRAB`.
- **Bordes:** se agrupa por `WorkdayDate` del marcaje, no por fecha de recepción.
- **RN:** RN-001, 007, 008; D25 · **Para:** RH, Dir, DeviceAdmin · **Semáforo:** P95 ≤ 6 h verde · ≤ 24 h ámbar · > 24 h rojo; `%FueraVentana` 0 verde · ≤ 0.5 % ámbar · > 0.5 % rojo.
- **Ej.:** 1,200 marcajes offline (12 %): P50 ≤ 15 min, P95 ≤ 6 h, 4 fuera de ventana (0.33 %).

#### MET-048 · Cobertura del registro
- **Def.:** trabajadores con días esperados en el periodo y ningún marcaje vigente (no registran o no activaron su cuenta).
- **Fórmula:** `SinRegistro(p) = {e : |EXP(p)|_e > 0 ∧ Σ_{d∈p} vig(e,d) = 0}`; `%Cobertura = 1 − |SinRegistro| / |{e : |EXP(p)|_e > 0}|`; desglose "cuenta sin activar" (RF-ADM-008).
- **Unidad · Gran.:** %, personas · S M · **Cortes:** `ORG`, `MOD`.
- **Bordes:** quien estuvo todo el periodo en ausencia autorizada no entra (EXP vacío); sin horario no entra (G1).
- **RN:** RN-124, 241; NRM-001 · **Para:** RH, Dir · **Semáforo:** 100 % verde · ≥ 98 % ámbar · < 98 % rojo.
- **Ej.:** semana: 1,240 con días esperados, 9 sin ningún marcaje (7 sin activar) → 99.3 %.

#### MET-049 · Índice de defendibilidad del registro (IDR) e integridad
- **Def.:** índice 0–100 que resume qué tan defendible es el registro de un ámbito (RF-REP-010), siempre con sus componentes visibles; no tiene valor legal por sí mismo.
- **Fórmula:** `IDR = 100 × Σ_i w_i·c_i` con `c1 = %Convenio` (MET-045), `c2 = %Confirmados` (MET-046), `c3 = 1 − %JI` (MET-020), `c4 = 1 − %EnRevisión` (MET-041), `c5 = 1 − min(1, 10 × %JD)` (MET-044), `c6 = %Cobertura` (MET-048); pesos por defecto `w = (0.25, 0.20, 0.15, 0.10, 0.20, 0.10)` (`SUPUESTO`, configurables por tenant); componentes no aplicables se retiran y los pesos se renormalizan. **Integridad:** `%DíasÍntegros` = días del periodo con `VerifyIntegrityJob` sin discrepancias y anclaje WORM presente para la razón social (05 §5.7); cualquier discrepancia anula el IDR (se muestra "Integridad: falla, ver incidente").
- **Unidad · Gran.:** índice, % · S M A · **Cortes:** razón social, centro.
- **Bordes:** antes de `MandatoryFrom`, semáforo neutro (G6).
- **RN:** RN-025, 144, 164, 168, 169; NRM-012, 014, 016; RNF-026 · **Para:** Dir, RH, Aud · **Semáforo:** ≥ 95 verde · 85–95 ámbar · < 85 rojo.
- **Ej.:** `c` = (0.958, 0.853, 0.992, 0.996, 0.995, 0.993) → 100 × (0.2395 + 0.1706 + 0.1488 + 0.0996 + 0.1990 + 0.0993) = **95.7**, con 31/31 días íntegros.

### 3.8 Modalidades, verificación y viajes

#### MET-050 · Distribución por modalidad efectiva
- **Fórmula:** para `m ∈ {OnSite, Remote, Field}`: `Días_m = |{(e,d) ∈ TRAB : EffectiveWorkMode = m}|`, `Horas_m = Σ W_d / 60`, `%Días_m`, `%Horas_m`; `DíasEnViaje = |{TRAB ∧ OnBusinessTrip}|`; cruce con modalidad base (incluye `Hybrid`).
- **Unidad · Gran.:** días, horas, % · D S M A · **Cortes:** `ORG`, modalidad base, `TRAB`.
- **Bordes:** precedencia RN-140; día en viaje → `EffectiveWorkMode = Field` con `OnBusinessTrip = true` (`SUPUESTO` de valor para 06).
- **RN:** RN-140 · **Para:** RH, Dir, J · **Semáforo:** n/a.
- **Ej.:** 1,792 días trabajados: 1,320 presenciales (73.7 %), 410 remotos (22.9 %), 62 de campo (3.5 %), 40 de ellos en viaje.

#### MET-051 · Porcentaje remoto y umbral del 40 %
- **Fórmula:** por trabajador y mes calendario (y ventana móvil de 28 días): `RemotePctDays = |{d : (e,d) ∈ TRAB ∧ EffectiveWorkMode = Remote}| / |{d : (e,d) ∈ TRAB}| × 100`; `RemotePctHours` igual con `W_d`; `TrabSobreUmbral = |{e : max(RemotePctDays, RemotePctHours) > L.telework_threshold_pct ∧ BaseWorkMode ≠ Remote ∧ sin acuerdo de teletrabajo vigente}|`.
- **Unidad · Gran.:** %, personas · M (y móvil) · **Cortes:** `ORG`, modalidad base.
- **Bordes:** días no trabajados fuera del denominador (RN-146); umbral estricto (> 40).
- **RN:** RN-146; NRM-049 · **Para:** RH, J · **Semáforo:** > 40 % sin acuerdo rojo · 35–40 % ámbar.
- **Ej.:** CP-34: 9 de 20 jornadas remotas = 45 % sin acuerdo → alerta AL-11.

#### MET-052 · Verificación por método
- **Fórmula:** `Uso_m = Evaluados_m / NM` (un marcaje puede evaluarse con varios métodos); `TasaÉxito_m = Pass_m / Evaluados_m` (geocerca: `Inside / (Inside + Outside + Indeterminate)`; QR; web+IP; foto de evidencia: con foto / requeridas); `%Indeterminados` de geocerca; `%OtroCentro = PunchesForeignSite / marcajes de kiosco`.
- **Unidad · Gran.:** %, conteo · D S M A · **Cortes:** `ORG` (centro), `MOD`, método, canal.
- **Bordes:** canal `Correction` no se evalúa; en grupos OR solo cuentan los métodos intentados (RN-141).
- **RN:** RN-141, 142, 151 · **Para:** RH, DeviceAdmin, Dir · **Semáforo:** éxito de geocerca ≥ 97 % verde · 90–97 % ámbar · < 90 % rojo (geocerca mal dimensionada).
- **Ej.:** 6,200 evaluaciones de geocerca: 5,980 dentro (96.5 %, ámbar), 150 fuera, 70 indeterminadas.

#### MET-053 · Señales de riesgo
- **Fórmula:** `Tasa_s = Σ count(s) / NM × 100` (por 100 marcajes, desde `rep.DailySignalFact`), por señal y severidad; `%ConAlta = |{MaxRiskSeverity = High}| / NM`; `Top5`; `Precisión ≥ Medium = invalidados con señal ≥ Medium / marcajes con señal ≥ Medium`.
- **Unidad · Gran.:** por 100 marcajes, % · S M A · **Cortes:** `ORG`, señal, severidad, método; `TRAB` solo RH.
- **Bordes:** las señales nunca producen consecuencias (PRV-022); el trabajador ve la categoría del motivo, no la heurística (RN-143).
- **RN:** RN-143, 144 · **Para:** RH, Dir (agregado) · **Semáforo:** `High` ≤ 0.1 por 100 verde · 0.1–0.5 ámbar · > 0.5 rojo.
- **Ej.:** 10,000 marcajes: `LowLocationAccuracy` 3.1, `OfflineDelayExceeded` 0.04, `MockLocationDetected` 0.06 por 100; de 120 con señal ≥ Medium, 9 terminaron invalidados (7.5 %).

#### MET-054 · Viajes y marcajes fuera de base
- **Fórmula:** `DíasViaje = |{(e,d) ∈ R : OnBusinessTrip}|`; `%ViajesRetroactivos = viajes registrados después de su primer día / viajes` (`rep.RequestFact`, `CaseKind = BusinessTrip`); `ImpossibleTravel = Σ ImpossibleTravelCount`; `FueraDeDestino = Σ OffTripDestinationCount`; `DíasViajeSinMarcaje` (→ `UNJ`/`PND`); `ZonaInferida = Σ TzInferredCount`.
- **Unidad · Gran.:** días, conteo, % · S M A · **Cortes:** `ORG`, `TRAB`, estado de destino declarado.
- **Bordes:** destino al nivel declarado (estado o ciudad), nunca coordenadas; el traslado ordenado computa en horas (RN-148).
- **RN:** RN-002, 130, 145, 147, 148 · **Para:** J de campo, RH · **Semáforo:** `%ViajesRetroactivos` > 30 % ámbar.
- **Ej.:** Ramiro, marzo: 3 viajes, 15 días en viaje, 1 registrado retroactivo (33 %); tras registrarlo, 0 `ImpossibleTravel` (CP-29).

### 3.9 Aprobaciones y desconexión

#### MET-055 · Tiempo de respuesta de aprobaciones
- **Fórmula** (`rep.RequestFact`, casos resueltos en `p`, sin `Cancelled` por el solicitante): `TR_nat` = mediana y P90 de `ResolvedAt − CreatedAt`; `TR_lab` = lo mismo en horas laborables del aprobador (RN-203); `%EnPlazo = |{ResolvedAt ≤ DueAt}| / resueltos` (`DueAt` = plazo de escalamiento de RN-203); `Backlog(t)` con antigüedad, por aprobador.
- **Unidad · Gran.:** horas, %, conteo · S M A · **Cortes:** `ORG` del solicitante, aprobador, `CaseKind`.
- **Bordes:** cadenas: total y por nivel; delegación: se atribuye a quien resolvió, con marca; acciones masivas cuentan una por una (`IsBulkAction`); `Expired` va a MET-056.
- **RN:** RN-200…206 · **Para:** J (propio), RH, Dir · **Semáforo:** `%EnPlazo` ≥ 90 % verde · 75–90 % ámbar · < 75 % rojo.
- **Ej.:** 120 solicitudes: mediana 1.6 h laborables, P90 9.5 h, 104 en plazo (86.7 %).

#### MET-056 · Escalamiento y expiración de solicitudes
- **Fórmula:** `%Escaladas = |{EscalationCount ≥ 1}| / creadas`; `%DobleEscalamiento = |{EscalationCount = 2}| / creadas`; `%Expiradas = |{Expired}| / decididas`; `%ResueltasPorDestino` (resolvió el destino del escalamiento); `%PorDelegación`; `%ReasignadasRH` (A-4).
- **Unidad · Gran.:** %, conteo · S M A · **Cortes:** `ORG`, aprobador, `CaseKind`.
- **Bordes:** si el aprobador original resuelve tras escalar (RN-203), cuenta como escalada resuelta por el original.
- **RN:** RN-202, 203, 205 · **Para:** RH, Dir, J · **Semáforo:** `%Escaladas` ≤ 5 % verde · 5–15 % ámbar · > 15 % rojo.
- **Ej.:** 120 solicitudes: 9 escaladas (7.5 %), 1 dos veces; 3 permisos expirados.

#### MET-057 · Trabajo y contacto fuera de la ventana laboral (desconexión)
- **Fórmula:** `MinFueraVentana = Σ OutsideScheduleWorkMinutes` (minutos de `W_d` fuera de `[ExpectedStart, ExpectedEndForReminders + disconnection_margin_minutes]` en días programados, o todo `W_d` en días no programados); `MarcajesFueraVentana = Σ OutsideSchedulePunchCount`; `ContactosFuerzaMayor = Σ OutOfHoursContactCount`; `NotifDiferidas = Σ NotificationsDeferredCount`; `ContactosPorTeletrabajador = ContactosFuerzaMayor / HC_prom(Remote)`; `%DíasRemotosSobreL_d = |{Remote ∧ W_d > L_d}| / |{Remote ∧ W_d > 0}|`.
- **Unidad · Gran.:** minutos, conteo, % · S M A · **Cortes:** `ORG`, `MOD` (remoto por defecto), `TRAB` (solo RH).
- **Bordes:** sin horario no hay ventana (solo contactos); marcar fuera de horario nunca se bloquea y entra a extra (RN-150, MET-028).
- **RN:** RN-150; NRM-050 · **Para:** RH, Dir; J ve su equipo agregado y los contactos que originó · **Semáforo:** `ContactosPorTeletrabajador` > 2/mes ámbar · > 4 rojo.
- **Ej.:** CP-33: Diego marca 21:30 (1 marcaje fuera de ventana), 1 contacto de fuerza mayor y 1 notificación diferida al jueves 09:00.

#### MET-058 · Tasa de jornada con trabajo
- **Def.:** proporción de días esperados en los que hubo al menos un tramo trabajado (auditoría A-07).
- **Fórmula:** `TJT = |TRAB ∩ EXP ∩ CERR| / |EXP ∩ CERR|`. Siempre `TJT ≤ TA` (MET-004); la diferencia es `|ORPH ∩ EXP ∩ CERR| / |EXP ∩ CERR|`.
- **Unidad · Gran.:** % · D S M A P · **Cortes:** `ORG`, `MOD`, `TUR`, `TRAB`.
- **Bordes:** tramos en revisión cuentan (RN-030); un día con solo `ClockOut` no cuenta; trabajar en día no programado no entra (no está en `EXP`).
- **RN:** RN-020, 022, 030 · **Para:** RH, Dir · **Semáforo:** diferencia `TA − TJT` > 0.5 pp ámbar · > 2 pp rojo.
- **Ej.:** 1,810 días esperados y cerrados; 1,792 con evidencia (TA 99.0 %); al corte, 7 siguen con solo `ClockOut` (`ORPH`) → `TJT` = 1,785 / 1,810 = **98.6 %**; diferencia `TA − TJT` = 0.4 pp (verde).

#### MET-059 · Días con presencia sin tramo trabajado (marcajes huérfanos)
- **Def.:** días programados con evidencia de marcaje pero sin tramo trabajado (auditoría A-07).
- **Fórmula (población actual, al corte del reporte):** `Huérfanos = |ORPH ∩ EXP ∩ CERR|`; `%Huérfanos = |ORPH ∩ EXP ∩ CERR| / |ATT ∩ EXP ∩ CERR|`, con el **mismo filtro `CERR` que MET-004 y MET-058**, para que los tres sean comparables. Desglose del contador actual (suma exacta): **abiertos** (`MissingPunch` pendiente) + **cerrados sin resolver**.
- **Indicador aparte (histórico, no forma parte de `ORPH`):** `HuérfanosResueltos(p)` = casos de marcaje huérfano del periodo que se resolvieron (con marcaje agregado → el día pasó a `TRAB`, o con anulación aceptada → el día salió de `ATT`). Se reporta junto, nunca sumado al contador actual.
- **Vista operativa (seguimiento diario):** igual que la fórmula actual pero sin el filtro `CERR` (incluye días aún no cerrados); no se compara con MET-004.
- **Unidad · Gran.:** conteo, % · D S M A · **Cortes:** `ORG`, `MOD`, canal de marcaje, `TRAB` (RH).
- **Bordes:** al resolverse con un marcaje agregado, el día pasa a `TRAB`; si una corrección aceptada anula el marcaje, sale de `ATT`; se muestra junto a MET-004 cuando es mayor que cero.
- **RN:** RN-022, 030, 124 · **Para:** J, RH · **Semáforo:** > 0.5 % ámbar · > 2 % rojo.
- **Ej.:** en el periodo hubo 9 casos de solo `ClockOut`. Al corte: **7 huérfanos actuales** (6 abiertos + 1 cerrado sin resolver) de 1,792 días con evidencia = **0.4 %** (verde); `HuérfanosResueltos` = **2** (se agregó el `ClockIn` y esos días ya cuentan en MET-058). Invariante: `huérfanos actuales + resueltos con marcaje agregado + resueltos con anulación = casos del periodo` (7 + 2 + 0 = 9).

---

## 4. Catálogo de reportes `REP`

### 4.0 Convenciones comunes

- **Filtros comunes** (RF-REP-011, 09 §6.2): razón social, centro, departamento (con subárbol), equipo, grupo, jefe (directo/cadena), modalidad, trabajador, periodo (D/S/M/A/P con `PeriodPicker`), "incluir dados de baja", zona de visualización (referencia del trabajador por defecto / la del usuario), modo de periodo cerrado ("como se cerró" / "vigente", §2.8). El servidor aplica el alcance aunque la UI lo omita.
- **Encabezado obligatorio** en pantalla, PDF y primera hoja de XLSX: empresa, filtros, periodo, modo, hora de datos ("datos al 13/11/2026 08:45"), `MetricDefinitionVersion`, usuario y fecha de emisión; leyenda de provisionales (`n_prov`) y disputas (`n_disp`).
- **Formatos** (RF-REP-012): pantalla; XLSX con tipos reales (minutos como número, fechas como fecha); CSV UTF-8 con BOM y separador configurable; PDF. Hasta 10,000 filas → síncrono (≤ 10 s); más → asíncrono con notificación; el archivo se conserva 7 días en UX-113 y **cada enlace de descarga caduca en ≤ 24 h**, regenerable bajo demanda mientras el archivo exista (D39, SEC-054). Toda exportación se registra con filtros y SHA-256 (REP-029).
- **Programable:** reportes marcados "sí" admiten programación diaria/semanal/mensual en **Fase 2** (RF-REP-013); el correo lleva solo enlace y conteos (D22, D26, ADR-013).
- **Perfiles de acceso:** T = solo lo propio · J = su equipo (directo o cadena, con delegación vigente), etiquetas enmascaradas (§8.2), sin coordenadas ni fotos, sin trabajadores bloqueados (PRV-024) · RH = su alcance (razón social, centro, departamento) · Nom = su razón social, conceptos de nómina con folio de incapacidad, sin adjuntos · Aud = lectura en su alcance y vigencia, sin detalle de salud salvo permiso explícito · Dir = rol `ExecutiveViewer` (D40, 02 §5.2; §8.3): solo agregados con mínimo de 5 personas por celda (10 si involucra salud), sin lista de personas.

### 4.1 Registro de jornada y asistencia

#### REP-001 · Tarjeta de jornada (registro diario por trabajador)
- **Propósito:** ver, día por día, lo registrado de una persona con sus correcciones; es la unidad de evidencia de todos los recorridos (09 §6.3, nivel 4).
- **Audiencia/permisos:** T (propia) · J (equipo; sin coordenadas, fotos ni tipo de ausencia sensible) · RH · Aud.
- **Filtros:** trabajador(es), rango (pantalla ≤ 31 días; archivo ≤ 12 meses), zona de visualización, "incluir historial de eventos".
- **Contenido:** encabezado (razón social, RFC, registro patronal, centro, número y nombre, horario vigente por tramo de vigencia, convenio "Aceptado v3 el 05/01/2027 (app)" o "Sin convenio aceptado"); por jornada: fecha de jornada, tipo de día, modalidad efectiva, horario programado, marcajes (tipo, hora local de captura y de referencia con desplazamiento e IANA, canal, método, resultado de verificación legible —"Dentro de la zona, 40 m"—, estado, folio), pausas (tipo, computable), totales (bruto, pausas computables y no computables, `W_d`, ordinario, extra por banda), incidencias (retardo con etiqueta de aviso, salida anticipada, permisos), ausencia, banderas (Incompleta, Provisional, Corregida, En disputa, Sin convenio, Exento, Ajuste posterior al cierre); correcciones "Original 18:00 → Vigente 19:00 · aceptada por el trabajador el 14/11" o "aplicada sin acuerdo · en disputa" con la justificación de RH; totales del periodo (MET-017, 018, 012, 028, 006).
- **Granularidad:** D (fila) con totales S y M · **Formato:** pantalla (UX-021, UX-055), PDF, XLSX, CSV · **Programable:** no.
- **RF:** RF-MAR-013, RF-COR-001 CA1, RF-COR-007, RF-REP-003 (detalle); NRM-008; PRV-017.

#### REP-002 · Constancia verificable del registro de jornada
- **Propósito:** documento PDF con valor de verificación para el trabajador o un extrabajador (vía RH).
- **Audiencia/permisos:** T (propia, ≤ 12 meses por solicitud) · RH (de cualquier trabajador de su alcance, incluidos bajas) · Aud.
- **Contenido:** REP-001 del rango + folio, código de verificación (RF-AUT-004), cabeza de la cadena del trabajador al corte (`seq`, 8 caracteres de `entryHash`), fecha de generación; CSV opcional con los mismos datos (PRV-017).
- **Granularidad:** D · **Formato:** PDF (+ CSV) asíncrono, objetivo ≤ 30 s para 12 meses (RNF-012) · **Programable:** no.
- **RF:** RF-MAR-014, RF-AUT-004; PRV-017; NRM-008.

#### REP-003 · Presencia del día
- **Propósito:** reaccionar en tiempo real a quién está, quién llegará tarde y quién falta.
- **Audiencia/permisos:** J (equipo, por turno) · RH.
- **Filtros:** turno, alcance (directo/cadena), estado (contadores de MET-005 como filtros).
- **Contenido:** MET-005 + lista ordenada por urgencia (sin registrar → aviso pendiente → retardo → resto): persona, estado con icono, hora de entrada, modalidad del día, línea de aviso; incapacidades como "Ausente".
- **Granularidad:** RT (refresco ≤ 60 s) · **Formato:** pantalla (UX-050, UX-070), CSV de la lista · **Programable:** no.
- **RF:** RF-REP-001, RF-INC-004, RF-HEX-005.

#### REP-004 · Matriz de asistencia
- **Propósito:** ver quién asistió, faltó o estuvo ausente con causa en cada día de una quincena o mes.
- **Audiencia/permisos:** J (equipo, etiquetas enmascaradas) · RH · Aud.
- **Filtros:** comunes + estado.
- **Contenido:** filas = trabajadores, columnas = fechas de jornada; celda con icono + abreviatura (nunca solo color, RNF-014): Asistió (A), Retardo (R), Incompleta (I), En revisión (?), Falta preliminar (Fp), Falta (F), Avisó inasistencia (Av), Vacaciones (V), Incapacidad (Inc; jefe: "Aus"), Permiso (P), Licencia (L), Suspensión (S; jefe: "Aus"), Descanso (D), Festivo (Fe), Viaje (Vj), Remoto (Rm), Sin horario (SH), Exento (Ex), No vigente (—); totales por fila: MET-002, MET-003, asistidos, retardos, faltas, días por categoría; totales por columna: presentes y ausentes.
- **Granularidad:** D (celdas), P o M (periodo) · **Formato:** pantalla (UX-111), XLSX, PDF horizontal imprimible, CSV (formato largo trabajador–fecha–estado) · **Programable:** sí (F2).
- **RF:** RF-REP-003 (LFT art. 804 fr. III).

#### REP-005 · Resumen de asistencia por periodo
- **Propósito:** indicadores de asistencia por semana, mes o año con comparativos y desglose por estructura.
- **Audiencia/permisos:** J (equipo) · RH · Dir (agregado).
- **Filtros:** comunes + dimensión de desglose (razón social, centro, departamento, equipo, modalidad) + comparativo.
- **Contenido:** por unidad y, para J/RH, por trabajador: MET-001, 002, 003, 004, 006, 007, 011, 012, 019, 020 con variación (pts o %); línea de tendencia de 12 periodos; tabla "Ver como tabla".
- **Granularidad:** S M A · **Formato:** pantalla (UX-110), XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-REP-002, RF-REP-003.

#### REP-006 · Puntualidad y retardos
- **Propósito:** gestionar la puntualidad distinguiendo aviso, permiso y justificación.
- **Audiencia/permisos:** T (propio) · J · RH.
- **Contenido:** por trabajador y equipo: entradas evaluables, retardos, minutos (total y promedio), mayores, avisados (con y sin anticipación), justificados, cubiertos por permiso (MET-011…014); histograma de entradas (MET-016); tendencia; si no hay política de tolerancia, solo "diferencia de entrada" (NRM-047).
- **Granularidad:** D (detalle) S M A · **Formato:** pantalla, XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-REP-004; RF-INC-002…007.

#### REP-007 · Avisos y permisos de horario
- **Propósito:** seguimiento de avisos de retardo e inasistencia, permisos para llegar tarde, salidas anticipadas y permisos por horas.
- **Audiencia/permisos:** J · RH.
- **Contenido:** lista con tipo, fecha de efecto, creado (hora confiable), ETA o lapso, estado (`Sent`/`Linked`/`NoArrival`/`Pending`/`Approved`/`Rejected`/`Expired`/`Cancelled`), aprobador, tiempo de respuesta, llegada real y efecto aplicado (retardo anulado, minutos de permiso con o sin goce); resumen MET-013, 014, 015.
- **Granularidad:** D S M · **Formato:** pantalla, XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-INC-003…009, RF-INC-011, RF-INC-012.

#### REP-008 · Ausentismo
- **Propósito:** entender causas y peso del ausentismo.
- **Audiencia/permisos:** RH (detalle por tipo y trabajador) · J (total y justificada/injustificada de su equipo) · Dir (agregado con mínimo de celda, §8.3).
- **Contenido:** MET-007 mensual, **ambas tasas** (total y no justificado, D41), con sub-tasas por categoría; MET-008 (barras apiladas al 100 %, 09 §6.4); MET-009 episodios y duración (Bradford solo RH y solo si está activado); desglose por centro.
- **Granularidad:** S M A · **Formato:** pantalla, XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-REP-005.

#### REP-009 · Faltas injustificadas y evidencia (art. 47 fr. X)
- **Propósito:** expediente por trabajador de las faltas confirmadas con la evidencia que exige RN-126, sin acción automática.
- **Audiencia/permisos:** RH · Aud; J ve la lista sin la evidencia de notificaciones.
- **Contenido:** por falta: fecha, horario programado, ausencia de marcajes vigentes, intentos de marcaje (`PunchAttempt`), aviso de retardo o inasistencia (y su resolución), justificación (estado y comentario), notificaciones enviadas y su entrega, estado (`Preliminary`/`Confirmed`/`Annulled`/`Reclassified`) con historial; `F30` y rachas (MET-010); leyenda "El sistema no rescinde ni sanciona".
- **Granularidad:** D (ventanas de 30 días) · **Formato:** pantalla, PDF, XLSX · **Programable:** no.
- **RF:** RF-AUS-006, RF-AUS-010; NRM-046.

### 4.2 Jornada, horas extra y cumplimiento legal

#### REP-010 · Horas trabajadas vs. programadas
- **Propósito:** detectar subjornada y sobrejornada.
- **Audiencia/permisos:** J · RH · Nom.
- **Contenido:** por trabajador y periodo: programadas, esperadas, trabajadas efectivas, pausas (computables y no), diferencia, días de subjornada, jornadas incompletas, extra registrada (con su parte autorizada), desglose por tipo de jornada y modalidad efectiva; interruptor "por día natural" (MET-017…020).
- **Granularidad:** D S M A P · **Formato:** pantalla, XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-REP-006 (CA1 y CA2).

#### REP-011 · Horas extra con topes
- **Propósito:** validar la extra antes de pagar y vigilar la cercanía a los topes legales.
- **Audiencia/permisos:** J (equipo, con acción de ratificar en UX-054) · RH · Nom · Dir (agregado).
- **Contenido:** por trabajador-semana: `OTmin_w`, horas pagables, remanente, dobles/triples/exceso ilegal y `Dias` por banda (MET-028, 029), estado de autorización (MET-030), utilización del tope de dobles (MET-031) con línea del límite del año, alertas (MET-032), minutos de emergencia; detalle diario con la asignación de horas por día (RN-084); fila de control "cuadra con la exportación de nómina del periodo" (RF-REP-007 CA1, misma fuente que REP-026).
- **Granularidad:** D S P M A · **Formato:** pantalla, XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-REP-007; RF-HEX-002…006, RF-HEX-008.

#### REP-012 · Trabajo en descanso, festivo y domingo
- **Propósito:** insumo de primas y pagos adicionales (arts. 71, 73, 75) separado de la extra.
- **Audiencia/permisos:** RH · Nom · J (equipo).
- **Contenido:** por jornada: fecha de jornada y reparto calendario, tipo de día, minutos en descanso o festivo, domingo, designación o acuerdo (referencia) o alerta de falta de designación, séptimo día (MET-026, 027).
- **Granularidad:** D P M · **Formato:** pantalla, XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-HEX-007; NRM-034, NRM-036.

#### REP-013 · Cumplimiento de jornada máxima y descansos
- **Propósito:** prevenir multas (art. 994) y demandas mostrando excesos con severidad y tendencia.
- **Audiencia/permisos:** RH · Dir (agregado) · Aud.
- **Contenido:** secciones con conteo, personas y centro: semanas sobre el máximo semanal del año (MET-021, con el tope y la regla de cruce usados), horarios que lo exceden hoy y en 60 días (MET-022), jornadas > 12 h (MET-023), jornada ordinaria sobre el máximo diario (MET-024), pausas y descansos (MET-025), séptimo día (MET-026), límites de extra y menores (MET-032, severidad alta), festivo sin designación; severidad (alta/media/informativa) y tendencia de 12 semanas.
- **Granularidad:** S M A · **Formato:** pantalla, XLSX, PDF · **Programable:** sí (F2).
- **RF:** RF-REP-009 (CA1, CA2); RF-TUR-012; NRM-020…025, NRM-029.

### 4.3 Vacaciones

#### REP-014 · Vacaciones: saldos, vencimientos y prescripción
- **Propósito:** planear y cumplir plazos de los arts. 76, 78 y 81.
- **Audiencia/permisos:** T (propio) · J (equipo: saldo, programado, por vencer) · RH · Dir (agregado).
- **Filtros:** comunes + "por vencer en N días" (30/60/90) + "por prescribir / prescritos".
- **Contenido:** por trabajador y periodo `k`: aniversario, derecho, generados, ajustes (motivo solo RH), tomados, programados, pendientes, disponibles (MET-034), fecha límite y días por vencer (MET-036), concesión/disfrute en plazo (MET-037), bloque continuo (MET-038), estado de prescripción (MET-039), constancia (MET-040); próximo aniversario con días que generará.
- **Granularidad:** al corte, AA, M A · **Formato:** pantalla (UX-080), XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-REP-008; RF-VAC-003, RF-VAC-011.

#### REP-015 · Constancia anual de vacaciones (art. 81) y estado de entrega
- **Propósito:** emitir y dar seguimiento a la constancia anual.
- **Audiencia/permisos:** RH (emite, lote) · T (propia, acuse) · Aud.
- **Contenido:** PDF `VacationStatement` por trabajador (antigüedad `k`, días `E_k`, fechas programadas o "dentro de los 6 meses: hasta `GrantDeadline_k`", versión) con folio y código de verificación; lista de estado (generada, entregada, acusada, versión, días sin acuse) (MET-040).
- **Granularidad:** por aniversario; lista M · **Formato:** PDF, pantalla, XLSX · **Programable:** generación automática en cada aniversario (RN-110).
- **RF:** RF-VAC-010; NRM-041.

#### REP-016 · Vacaciones proporcionales a la baja
- **Propósito:** días para el finiquito, sin montos.
- **Audiencia/permisos:** RH · Nom.
- **Contenido:** por baja: `SeniorityDate`, fecha de baja, `k`, `E_next`, días de servicio, días del año, proporcionales (2 decimales, RN-109), saldo de periodos anteriores, prescritos listados aparte, adelantos (saldo negativo), marca de prima ≥ 25 %.
- **Granularidad:** por evento de baja; lista M · **Formato:** pantalla, PDF, XLSX, CSV · **Programable:** no.
- **RF:** RF-VAC-009; NRM-042.

### 4.4 Correcciones, revisión y defendibilidad

#### REP-017 · Correcciones y disputas
- **Propósito:** rastro completo de cada cambio al registro y de cada desacuerdo.
- **Audiencia/permisos:** RH · Aud · J (correcciones de su equipo que propuso o aprobó) · T (las propias, en UX-021).
- **Contenido:** por corrección: folio del marcaje, jornada, tipo, origen, motivo (catálogo + texto), valor original → propuesto → vigente, autor y rol, fechas (propuesta, entrega, respuesta, resolución), estado, contrapropuesta, evidencia (nombre y hash del adjunto), justificación de `EmployerResolved`, extemporánea, lote, si nació de una objeción de resumen; pestañas como UX-072; resumen MET-043, 044.
- **Granularidad:** evento; S M A · **Formato:** pantalla, XLSX, PDF, CSV · **Programable:** sí (F2).
- **RF:** RF-COR-001…008, RF-REP-010.

#### REP-018 · Marcajes en revisión y señales de riesgo
- **Propósito:** lista de trabajo de la bandeja de revisión y lectura agregada del riesgo.
- **Audiencia/permisos:** RH · J con permiso de revisor (su alcance) · Aud (lectura).
- **Contenido:** lista: trabajador, fecha y hora, tipo, método, motivo en lenguaje claro, severidad, antigüedad, estado, revisor; **sin coordenadas ni fotos** (la evidencia se ve en UX-071 con bitácora); en exportación, resultado de geocerca con distancia redondeada a 100 m (D34); agregados MET-041, 042, 052, 053.
- **Granularidad:** evento; D S M · **Formato:** pantalla, XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-VER-011, RF-VER-012, RF-VER-014; PRV-022.

#### REP-019 · Cumplimiento del registro electrónico (defendibilidad)
- **Propósito:** saber qué tan defendible es el registro de cada razón social y centro (art. 132 fr. XXXIV) y qué alertas siguen abiertas.
- **Audiencia/permisos:** RH · Dir (agregado) · Aud.
- **Contenido:** por centro: IDR y componentes (MET-049), convenio (MET-045), resúmenes (MET-046), incompletas (MET-020), estados de marcaje (MET-041), disputas (MET-044), cobertura (MET-048), latencia offline (MET-047), días íntegros; exigibilidad por razón social (`MandatoryFrom`, gracia, RN-240/243); tablero de alertas abiertas (límites, faltantes, correcciones pendientes, convenios faltantes) (NRM-059); los centros por debajo de umbral destacados con su lista (RF-REP-010 CA1).
- **Granularidad:** S M A · **Formato:** pantalla (UX-070 fila "Defendibilidad"), XLSX, PDF · **Programable:** sí (F2).
- **RF:** RF-REP-010; NRM-014, NRM-016, NRM-059.

#### REP-020 · Convenio y resúmenes semanales por trabajador
- **Propósito:** lista de acción para cerrar huecos del "registro acordado".
- **Audiencia/permisos:** RH · Aud.
- **Contenido:** por trabajador: estado del convenio (versión aceptada, fecha, canal, versión pendiente), últimas N semanas con estado del resumen (versión, respuesta, días objetados, caso de objeción y su resolución); acciones "reenviar recordatorio" y "registrar aceptación en papel/CCT".
- **Granularidad:** al corte; S · **Formato:** pantalla, XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-ADM-013, RF-COR-009; NRM-014, NRM-016.

### 4.5 Modalidades, viajes y aprobaciones

#### REP-021 · Modalidades y teletrabajo
- **Propósito:** composición por modalidad, umbral del 40 % (art. 330-A) y desconexión (art. 330-E fr. VI).
- **Audiencia/permisos:** RH · J (equipo) · Dir (agregado).
- **Contenido:** MET-050; por trabajador híbrido o presencial: % remoto mensual y móvil, acuerdo de teletrabajo vigente, alerta (MET-051); desconexión (MET-057). Domicilios de teletrabajo nunca aparecen.
- **Granularidad:** M (y móvil 4 semanas) · **Formato:** pantalla (UX-111 "Teletrabajo > 40 %"), XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-MOD-007, RF-MOD-008; NRM-049, NRM-050.

#### REP-022 · Viajes y personal de campo
- **Propósito:** validar jornadas de viajeros sin rastreo.
- **Audiencia/permisos:** J de campo · RH.
- **Contenido:** viajes (fechas, destinos declarados, zona horaria, hora local sí/no, registrado antes o después), días en viaje con `W_d`, retardos evaluados en zona de destino, señales `ImpossibleTravel`/`OffTripDestination`, días de viaje sin marcaje (MET-054); municipio del marcaje solo para roles con permiso de ubicación.
- **Granularidad:** D S M · **Formato:** pantalla, XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-MOD-004, RF-MOD-005, RF-MOD-009.

#### REP-023 · Mapa de marcajes
- **Propósito:** ver puntos de marcaje (no trayectos) de personal de campo.
- **Audiencia/permisos:** J de campo y RH **con permiso de ubicación**; cada consulta en bitácora (PRV-032); solo web (D31).
- **Contenido:** puntos numerados por orden del día, forma y color por estado, geocercas superpuestas, lista equivalente accesible; teletrabajo: solo "dentro/fuera del domicilio declarado".
- **Granularidad:** D · **Formato:** pantalla (UX-112); la exportación es la lista **sin coordenadas** (lugar legible: centro o municipio) · **Programable:** no.
- **RF:** RF-REP-014; PRV-014, PRV-015.

#### REP-024 · Aprobaciones y tiempos de respuesta
- **Propósito:** medir la respuesta de jefes y la carga de escalamientos.
- **Audiencia/permisos:** J (las propias) · RH · Dir (agregado por unidad).
- **Contenido:** por aprobador y tipo: recibidas, resueltas, mediana y P90 de respuesta (natural y laborable), % en plazo, escaladas, expiradas, por delegación, pendientes con antigüedad (MET-055, 056).
- **Granularidad:** S M A · **Formato:** pantalla, XLSX, CSV · **Programable:** sí (F2).
- **RF:** RF-INC-012, RF-NOT-006, RF-ADM-010.

### 4.6 Nómina

#### REP-025 · Prenómina (revisión previa al cierre)
- **Propósito:** que nómina y RH validen el periodo antes de cerrarlo (RN-225) sin recapturar.
- **Audiencia/permisos:** Nom · RH (de la razón social).
- **Contenido:** (1) **lista previa** con conteos y enlaces: solicitudes pendientes, marcajes `UnderReview`, faltas preliminares, jornadas incompletas, avisos sin clasificar, extra sin ratificar, correcciones abiertas, resúmenes `Objected` (RF-INT-001 CA1); (2) **totales por trabajador y concepto** del periodo con el catálogo de REP-026 (minutos ordinarios, extra por banda y semana con `Dias`, primas, faltas, incapacidades con días naturales, permisos con y sin goce, vacaciones, suspensiones, tiempo no laborado), cada valor con marcas `provisional` / `pendiente` / `disputa` y la semana parcial "a la fecha" (RN-225); (3) ajustes extemporáneos que entrarán al periodo (REP-027); (4) validación del layout elegido (conceptos sin clave, RF-INT-002 CA2).
- **Granularidad:** P (con detalle D y S) · **Formato:** pantalla (UX-074 paso 1), XLSX · **Programable:** no.
- **RF:** RF-INT-001; RF-COR-008.

#### REP-026 · Exportación a nómina (layout configurable y layout genérico)
- **Propósito:** entregar incidencias y horas del periodo en el formato del sistema de nómina (CONTPAQi, NOI, genérico) sin montos.
- **Audiencia/permisos:** Nom · RH; motivo no obligatorio; bitácora con hash (REP-029).
- **Motor:** `PayrollExportLayout` (CSV, TXT de ancho fijo, XLSX; columnas, orden, mapeo concepto → clave, agregación por día/semana/periodo, unidades horas decimales / hh:mm / días) (05 §11.4). Vista previa de 50 filas y validación antes de generar.
- **Fuente:** snapshot del cierre (§2.8) + `att.ExtemporaneousAdjustment` pendientes; nunca el hecho vivo, para que el archivo sea reproducible.
- **Catálogo de conceptos** (`concept_code`; códigos de nómina de RN-120):

| `concept_code` | Agregación | Unidad | Origen |
|---|---|---|---|
| `ORD_MIN` | DAY / PERIOD | MIN | `OrdinaryMinutes` (redondeo solo si el layout lo pide, RN-029; nunca hacia abajo) |
| `HE_DOBLE`, `HE_TRIPLE` | WEEK | HOURS + `overtime_days` (`Dias`) | RN-084, RN-090 (por estado de autorización) |
| `HE_TRIPLE_EXC`, `HE_MENOR` | WEEK | HOURS | `IllegalExcess` y `MinorOvertime`: se pagan como triples y llevan marca de alerta |
| `HE_REMANENTE_MIN` | WEEK | MIN | RN-083 (`report`) |
| `EMERG_MIN` | DAY | MIN | RN-089 (multiplicador 1.0) |
| `PRIMA_DOM` | DAY | FLAG (+ MIN por fecha calendario) | RN-049 |
| `DESC_LAB_MIN`, `FEST_LAB_MIN`, `SEPT_DIA` | DAY | MIN / FLAG | RN-049, RN-050 |
| `FALTA`, `FALTA_PEND` | DAY | DAYS | RN-124 (preliminar = provisional), RN-125 |
| `INC_EG`, `INC_RT`, `INC_MAT`, `LIC_PAT`, `LIC_ADOP`, `LIC_140B`, `LACT` | DAY / PERIOD | DAYS (naturales) / FLAG | RN-120…123; folio solo en `INC_*` |
| `PER_CG`, `PER_SG`, `FJ_SG`, `PER_CIV`, `COM` | DAY | DAYS o MIN | RN-120, RN-129 |
| `SUSP`, `SUSP42` | DAY | DAYS | RN-127 |
| `VAC`, `PRIMA_VAC` | DAY | DAYS / FLAG | RN-104, RN-109 |
| `TNL_RETARDO_MIN`, `TNL_SALIDA_MIN` | DAY | MIN | Tiempo no laborado real (RN-070); solo si el layout lo mapea; nunca múltiplos ni multas |

- **Layout genérico CSV `payroll-generic/v1`** (formato largo: una fila por trabajador × concepto × agregación; UTF-8 con BOM, separador configurable, punto decimal):

| # | Columna | Ejemplo / regla |
|---|---|---|
| 1 | `layout_version` | `payroll-generic/v1` |
| 2 | `export_id` | UUID del `rep.ExportJob` |
| 3–5 | `pay_period_id`, `period_start`, `period_end` | `2027-Q03`, `2027-02-01`, `2027-02-15` |
| 6–7 | `employer_rfc`, `employer_registration` | RFC y registro patronal |
| 8–10 | `employee_number`, `employee_curp` (opcional por layout), `employee_name` | — |
| 11 | `work_site_code` | centro de adscripción en la fecha |
| 12–13 | `concept_code`, `payroll_concept_key` | `HE_DOBLE`, `"HE2"` (vacío = sin mapear → advertencia) |
| 14 | `aggregation` | `DAY` / `WEEK` / `PERIOD` |
| 15–16 | `date`, `week_start` | según agregación |
| 17–18 | `quantity`, `unit` | `9`, `HOURS` (decimal con punto; minutos enteros) |
| 19–21 | `overtime_type`, `overtime_days`, `sat_tipo_horas` | `Dobles`, `4`, mapeo configurable al catálogo SAT (no verificado, RN-090) |
| 22 | `authorization_state` | `PreAuthorized` / `Ratified` / `NotRatified` / `Pending` / vacío |
| 23–24 | `is_provisional`, `is_disputed` | `S`/`N` |
| 25–27 | `is_adjustment`, `adjustment_origin_date`, `adjustment_ref` | ajuste extemporáneo con fecha original (RN-224) |
| 28 | `absence_folio` | solo `INC_*` |
| 29 | `source_ref` | IDs de jornada/semana para trazabilidad |

- **Ejemplo** (CP-11, semana 11–17-ene-2027, trabajador 1042): `HE_DOBLE;WEEK;2027-01-11;9;HOURS;Dobles;4;PreAuthorized;N;N;N` y `HE_TRIPLE;WEEK;2027-01-11;2;HOURS;Triples;1;PreAuthorized;N;N;N`.
- **Validaciones:** conceptos sin clave → advertencia con trabajadores afectados (RF-INT-002 CA2); Σ horas extra = REP-011 del periodo (RF-REP-007 CA1); hash del archivo e historial de exportaciones.
- **Granularidad:** P (con D y S) · **Formato:** CSV, TXT ancho fijo, XLSX; asíncrono si > 10,000 filas; objetivo 5,000 trabajadores × quincena ≤ 2 min (RNF-012) · **Programable:** no (se genera desde el cierre).
- **RF:** RF-INT-002, RF-INT-003, RF-HEX-006; NRM-032.

#### REP-027 · Ajustes extemporáneos
- **Propósito:** diferencias de periodos cerrados que se pagan en el siguiente (RN-224).
- **Audiencia/permisos:** Nom · RH.
- **Contenido:** por ajuste: trabajador, fecha original, periodo original y destino, causa (marcaje tardío, corrección, justificación, ratificación, reproceso), concepto, valor en snapshot, valor vigente, Δ, provisional (semana parcial, RN-225).
- **Granularidad:** evento; P · **Formato:** pantalla, XLSX, CSV · **Programable:** no.
- **RF:** RF-COR-008, RF-INT-001 CA2.

### 4.7 Autoridad y auditoría

#### REP-028 · Paquete para la autoridad
- **Propósito:** entregar a la autoridad laboral (inspección, art. 541 fr. IV; juicio, arts. 784/804) el registro de jornada con evidencia de integridad verificable por terceros, "cuando lo requiera" (art. 132 fr. XXXIV).
- **Audiencia/permisos:** RH, `TenantAdmin` y Auditor con permiso de exportación de autoridad; descarga con MFA reciente (UX-075); **motivo** (inspección, juicio, auditoría interna, solicitud del trabajador, otro) y **referencia** (orden o expediente) obligatorios (RF-AUT-005).
- **Alcance:** razón social (obligatoria), centro(s), trabajador(es) opcionales, periodo dentro de la retención (D17). Población = todo trabajador con al menos un día de `E(p)` adscrito a esos centros bajo esa razón social, **incluidos bajas y transferidos** (solo sus días bajo ese patrón) (RF-AUT-001 CA1). Plantilla de formato vigente o anterior (RN-242, RF-AUT-006).
- **Corte de consistencia:** al iniciar se fija, por trabajador, el `seq` de su cadena; la lectura se hace en el primario con aislamiento de instantánea (sin réplica, D23) y el manifiesto declara los cortes. El paquete refleja el **registro vigente con historial completo** (originales + correcciones + estados); no usa snapshots de nómina.
- **Contenido del ZIP** (amplía 05 §5.7):

| Ruta | Contenido |
|---|---|
| `LEEME.txt` | Qué es, alcance, motivo y referencia, cómo verificar, y una **nota de alcance probatorio**: las horas de marcajes capturados sin conexión son **estimaciones**, no tiempos certificados ni prueba independiente de cuándo ocurrió el marcaje; la ventana que acompaña a cada una (última sincronización verificada, cuando existe, y recepción) solo sirve para evaluar su plausibilidad (RN-007) |
| `manifest.json` + `manifest.jws` | SHA-256 y filas de cada archivo; tenant, razón social, filtros, cortes `seq` por trabajador, versión del sistema y de la plantilla, `RuleSetVersion` usados, fecha y usuario generador; firma JWS ES256 con llave de Key Vault (RF-AUT-003) |
| `integridad.pdf` | **Constancia de integridad:** cadenas incluidas, cortes, anclajes diarios del periodo, días con verificación diaria correcta (MET-049), resultado de la autoverificación ejecutada al generar el paquete, folio, código de verificación y huella del paquete |
| `reporte.pdf` (y `pdf/{numero}.pdf` si > 200 trabajadores) | **PDF legible:** portada (patrón, RFC, registro patronal, centro, periodo, folio, código de verificación, motivo, referencia); por trabajador: datos mínimos, convenio aceptado (versión, fecha, canal) o "sin convenio", horario y distribución vigentes, tabla de jornadas con formato REP-001 (inicio y fin en hora local y de referencia con desplazamiento), pausas, totales, modalidad, extra clasificada, ausencias (categoría genérica), resúmenes semanales y su respuesta, correcciones con la sección **"correcciones no aceptadas"** destacada; anexo "Cómo verificar este paquete" |
| `datos/trabajadores.csv` | Número, nombre, CURP (si la plantilla lo exige), centro, fechas de relación, exención y su fundamento (RN-241) |
| `datos/jornadas.csv` | Una fila por jornada: fecha, zona de referencia, tipo de día, tipo de jornada, modalidad, horario, inicio y fin (ISO 8601 con desplazamiento + IANA, captura y referencia, Z8), minutos (bruto, pausas, efectivos, ordinarios, extra por banda), banderas (RN-031), `entryHash` de los marcajes que la componen |
| `datos/marcajes.csv` | Folio, tipo, `TrustedTimestamp` (UTC), **fuente de la hora** (`TrustedTimeSource`), **estado de evidencia** (`TimeEvidenceStatus`) y bandera **`hora_estimada`**, **ventana de evaluación** (`no_antes_de` vacío si no hay ancla verificada; `no_despues_de` = recepción), **bloque de tiempo reclamado** en JCS y su hash (D50), hora local y de referencia, hora del dispositivo (captura local con desplazamiento), offline y demora, **ancla de sincronización** (`lastSync.serverInstant` y si su `timeToken` verificó), hora de recepción, **amplitud de la cota** en segundos, **razón de incertidumbre**, último **veredicto de atestación** del dispositivo, **clasificación de riesgo**, canal, métodos y resultado (geocerca con distancia redondeada a 100 m; **sin coordenadas**), estado vigente, señales, `entryHash` (auditoría A-05) |
| `datos/correcciones.csv` | Toda corrección con sección (`aceptada`, `no_aceptada_resuelta_por_empleador`, `rechazada`, `sin_respuesta`, `pendiente`, `retirada`), original, propuesto, vigente, origen, motivo, autor y rol, fechas, justificación, hash de evidencia, `entryHash` de cada evento (bitácora de correcciones, RF-COR-007) |
| `datos/resumenes.csv` | Resúmenes semanales: versión, hash canónico, estado, fecha de respuesta, días objetados |
| `datos/convenios.csv` + `convenios/{id}-v{n}.pdf` | Aceptaciones (versión, hash del documento, fecha, canal, `entryHash`) y el texto de cada versión |
| `datos/ausencias.csv`, `datos/incidencias.csv` | Categoría genérica, fechas, estado; folio y ramo de incapacidad **solo** si se activa con justificación |
| `datos/politicas.json`, `plantilla/{id}.json` | Parámetros legales y de empresa vigentes en el periodo (tolerancias, inicio de semana, base de extra, topes) y plantilla de formato usada |
| `ledger/{employeeId}.jsonl`, `anclajes/{fecha}.json`, `pruebas/{fecha}/{employeeId}.json` | Cadena canónica `jornada-ledger/v1`, anclajes diarios y pruebas de inclusión (05 §5.6) |

- **Verificación:** con la CLI `jornada-verify` (05 §5.7: hashes de archivos, firma del manifiesto, recálculo de cadenas, pruebas de inclusión, cadena de anclajes, consistencia CSV ↔ `entryHash`; modo `--online` contra `verify.jornada.mx`), con la página pública `/verify` (folio, código o huella calculada en el navegador, UX-132) o con el verificador Python de referencia.
- **Minimización** (PRV-035): por defecto sin coordenadas, fotos, IP ni comentarios libres; incluirlos exige justificación registrada (RF-AUT-002 CA2). Retención por litigio vigente (D28) se indica en el manifiesto.
- **Tiempos de generación** (cola prioritaria `exports-authority`, por encima de otras exportaciones): 1 trabajador × 12 meses ≤ 30 s; 5,000 trabajadores × 1 mes ≤ 15 min (RNF-012); 500 trabajadores × 12 meses (NRM-057) ≤ 20 min (`SUPUESTO`, por escala de RNF-012); datos archivados ≤ 60 s por trabajador-año (RNF-031). Disponible 7 días en UX-113; cada enlace de descarga firmado caduca en ≤ 24 h (concilia RF-AUT-005 con SEC-054).
- **Granularidad:** evento y D · **Formato:** ZIP (PDF + CSV + JSON/JSONL + manifiesto firmado), siempre asíncrono · **Programable:** no en MVP; `SUPUESTO`/opción F2: pregeneración mensual por centro para inspecciones extraordinarias (01 §3.11 "en el momento").
- **RF:** RF-AUT-001…006 (007 y 008 en F2/D28); NRM-055…058; RF-COR-005 CA2; PRV-035; SEC-054.

#### REP-029 · Bitácora de exportaciones y consultas sensibles
- **Propósito:** saber quién exportó o consultó qué, cuándo y por qué.
- **Audiencia/permisos:** `TenantAdmin` · Aud.
- **Contenido:** exportaciones (tipo de reporte o paquete, filtros, filas, motivo y referencia, SHA-256, usuario, IP, descargas); consultas sensibles (fotos, coordenadas, adjuntos de salud, mapa) (PRV-032); accesos asistidos de soporte marcados.
- **Granularidad:** evento · **Formato:** pantalla (UX-076), CSV · **Programable:** no.
- **RF:** RF-AUT-005, RF-ADM-017; PRV-032; RNF-023.

#### REP-030 · Conciliación de horas extra registradas vs. exportadas (Fase 2)
- **Propósito:** detectar diferencias entre la extra registrada y la entregada a nómina, como lo cruzaría una auditoría remota contra el timbrado (01 §3.11).
- **Audiencia/permisos:** Nom · RH · Aud.
- **Contenido:** por trabajador-semana: horas dobles y triples registradas (hecho semanal vigente) vs. exportadas (archivos de REP-026 y ajustes), Δ y causa probable (ajuste pendiente, no ratificada no exportada por política, reapertura).
- **Granularidad:** S P M · **Formato:** pantalla, XLSX · **Programable:** sí.
- **RF:** NRM-059.

### 4.8 Operación diaria

#### REP-031 · Resumen diario para jefes y RH
- **Propósito:** consolidado diario sin revisar cada notificación.
- **Audiencia/permisos:** J (su equipo) · RH (su alcance).
- **Contenido:** **en el correo o push solo conteos y enlace** (D22, D26, ADR-013): pendientes por aprobar, retardos y faltas del día anterior, marcajes en revisión, extra no autorizada, alertas abiertas; el detalle se abre en la app.
- **Granularidad:** D · **Formato:** correo, push, in-app · **Programable:** sí (MVP, hora configurable).
- **RF:** RF-NOT-008.

#### REP-032 · Calendario del equipo
- **Propósito:** planear cobertura y ver traslapes y modalidad del día.
- **Audiencia/permisos:** J · RH.
- **Contenido:** personas × días con "Vac", "Perm", "Ausente", "Viaje", "Casa", "Desc", "Fest"; totales diarios y límite de ausencias del equipo; incapacidades y licencias como "Ausente" para el jefe (RF-VAC-007 CA2).
- **Granularidad:** D (semana o mes) · **Formato:** pantalla (UX-053), PDF · **Programable:** no.
- **RF:** RF-VAC-007, RF-MOD-002.

#### REP-033 · Listado de teletrabajadores NOM-037 (Fase 2)
- **Propósito:** padrón de personas teletrabajadoras con los campos disponibles.
- **Audiencia/permisos:** RH.
- **Contenido:** trabajador, % pactado y real (MET-051), lugar acordado (sin domicilio en reportes generales; el listado oficial lo incluye solo para RH), centro, vigencia del acuerdo.
- **Granularidad:** al corte · **Formato:** XLSX, CSV · **Programable:** no.
- **RF:** NRM-052.

---

## 5. Tableros por rol

Reglas: el tablero usa los hechos (salvo el bloque "Hoy", que es tiempo real); cada mosaico abre el reporte de detalle con los mismos filtros (RF-REP-002 CA2); el periodo en curso compara contra el mismo tramo transcurrido; "subir es malo" se dice en texto (09 §6.1).

| Rol | Pantalla | Métricas (mosaicos) | Granularidad por defecto | Comparativos |
|---|---|---|---|---|
| **Trabajador** | UX-020 Historial (resumen) | Trabajado vs. programado (MET-017/018), retardos y avisados (MET-012/013), extra registrada y su estado (MET-028/030), faltas y días en revisión (MET-006/041), saldo y días por vencer (MET-034/036), resumen semanal pendiente (MET-046) | Semana en curso; mes | Ninguno contra otras personas; solo su periodo anterior |
| **Jefe** | UX-050 Mi equipo hoy + UX-110 (alcance equipo) | Hoy: MET-005. Periodo: asistencia (MET-004), puntualidad (MET-011), avisos (MET-013), ausentismo total y no justificado (D41) (MET-007), cumplimiento de jornada (MET-019), incompletas (MET-020), extra y utilización del tope (MET-028/031), extra sin ratificar (MET-030), vacaciones por vencer del equipo (MET-036), aprobaciones propias (MET-055), % remoto del equipo (MET-051) | Hoy; semana | Semana anterior; misma semana del año anterior |
| **RH** | UX-070 + UX-110 | Hoy: MET-005 + kioscos. Defendibilidad: MET-045, 046, 044, 020, 049. Pendientes: MET-042, 043, faltas preliminares y avisos sin clasificar (MET-006), MET-051 > 40 %, MET-010. Periodo: MET-004, 007, 008, 011, 019, 021, 023, 028–032, 034–040, 047, 053, 055 | Hoy; mes | Mes anterior; mismo mes del año anterior |
| **Dirección** (`ExecutiveViewer`, D40) | UX-110 sin lista de personas | MET-001, 004, 007 (ambas tasas, D41), 011, 019, 021, 030, 033, 037, 045, 046, 049; ranking de centros por IDR y ausentismo; tendencia 12 meses | Mes; año | Mes anterior; año anterior (acumulado al mes) |
| **Nómina** | UX-074 | Pendientes de cierre (REP-025), extra por banda y estado (MET-029/030), faltas e incapacidades (MET-006/008), ajustes (REP-027) | Periodo de nómina | Periodo anterior |
| **Auditor** | UX-110 + REP-019 | MET-041, 043, 044, 045, 046, 049 y exportaciones (REP-029) | Mes | Mes anterior |

---

## 6. Alertas basadas en métricas

**Reglas comunes:** cada alerta crea una fila en `rep.AlertFact` y una notificación según el catálogo de eventos (RF-NOT-003/004) con texto **genérico** en push y correo (D26); respeta la desconexión del destinatario salvo las marcadas "crítica" (RN-150, RF-NOT-007); se deduplica por (tipo, sujeto, periodo, umbral); se **cierra sola** cuando un recálculo deja de cumplir la condición (con historial); antes de `MandatoryFrom` o en gracia baja a `Info` (RN-240, RN-243); ninguna produce consecuencias (PRV-022). IDs `AL-##` locales a este documento.

| ID | Condición (fórmula) | Destinatarios | Evaluación | RN / MET |
|---|---|---|---|---|
| AL-01 | `OTmin_w ≥ alert_pct_of_double_cap % × DoubleCapMinutes` **o** `DoubleCapMinutes − OTmin_w ≤ P.Overtime.alert_headroom_minutes` *(nuevo, 120)* — "a 2 h del tope de dobles" | J, RH | Cada recálculo; una vez por trabajador-semana y disparador | RN-088; MET-031 |
| AL-02 | Jornada abierta cuyo `W_d` proyectado alcanzará `L_d` o 12 h en < `alert_minutes_before_daily_max` | J/supervisor (crítica) | Tiempo real (job de 5 min) | RN-088; MET-023 |
| AL-03 | `O_w` proyectado (trabajado + programado restante) > `Cap_w` o > tope legal semanal | J, RH | Diaria 07:00 y al aprobar extra | RN-088; MET-021 |
| AL-04 | Exceso registrado: `J12 > 0`, `DíasMás4h > 0`, `SemMás4Días`, `IllegalOvertime`, `LegalOverflow_w > 0` | RH (+J) | Al cerrar jornada o semana | RN-085; MET-021, 023, 032 |
| AL-05 | Menor con extra, domingo o festivo, o jornada > límite de menores | RH (crítica, alta) | Inmediata | RN-051; MET-032 |
| AL-06 | `F30 = 3` (prealerta) · `F30 ≥ 4` (alerta con evidencia) · faltas consecutivas ≥ `consecutive_unjustified_alert_days` — p. ej. "3 faltas injustificadas en 30 días" | RH, J | Al confirmar una falta | RN-126; MET-010 |
| AL-07 | Falta preliminar creada | T (para justificar), J | Al detectarse | RN-124; MET-006 |
| AL-08 | `PorVencer > 0` a ≤ `alert_days_before_window_end` del `GrantDeadline` | T, J, RH | Diaria 01:00 local | RN-102; MET-036 |
| AL-09 | Periodo entra en `PorPrescribir` | RH | Diaria | RN-103; MET-039 |
| AL-10 | Constancia anual sin acuse > 5 días | T (recordatorio), RH | Diaria | RN-110; MET-040 |
| AL-11 | `max(RemotePctDays, RemotePctHours) > 40` sin acuerdo de teletrabajo | RH | Mensual y móvil de 28 días; una por mes | RN-146; MET-051 |
| AL-12 | Centro con `%EnRevisión` (7 días) > 2 % **o** `%IngresoRevisión` > 8 % — "centro con más de X % en revisión" | RH, DeviceAdmin | Diaria | RN-144; MET-041 |
| AL-13 | Marcajes en revisión con antigüedad > `review_sla_hours` | RH, J revisor | Diaria | RN-170; MET-042 |
| AL-14 | Jornada incompleta abierta > `missing_punch_escalation_days` | J | Diaria | RN-025; MET-020 |
| AL-15 | Centro con `%Convenio` < 95 % o trabajador sin convenio > 7 días desde su alta | RH | Semanal (lunes) | RN-168; MET-045 |
| AL-16 | Centro con `%SinRespuesta` de resúmenes > 15 % en la semana | RH | Semanal | RN-169; MET-046 |
| AL-17 | Corrección `EmployerResolved` (`CorrectionWithoutConsent`) | RH responsable de cumplimiento, `TenantAdmin` | Por evento | RN-164; MET-044 |
| AL-18 | Marcaje recibido fuera de la ventana offline, o kiosco/centro con P95 de latencia > 24 h | RH, DeviceAdmin | Por evento / diaria | RN-008; MET-047 |
| AL-19 | Trabajador con días esperados en la semana y ningún marcaje | RH | Semanal (lunes) | MET-048 |
| AL-20 | Solicitudes que vencen hoy (J); aprobador con `%EnPlazo` < 75 % en el mes (RH) | J, RH | Diaria / mensual | RN-203; MET-055 |
| AL-21 | Teletrabajador con > 4 contactos de fuerza mayor en el mes | RH | Mensual | RN-150; MET-057 |
| AL-22 | `VerifyIntegrityJob` con discrepancia | Plataforma (P1), `TenantAdmin` | Diaria 01:00 UTC | RNF-026; MET-049 |
| AL-23 | Séptimo día consecutivo trabajado | RH, J | Al cerrar la jornada | RN-050; MET-026 |
| AL-24 | Horarios que excederán el tope semanal en los próximos 60 días | RH | Semanal | RN-047; MET-022 |

---

## 7. Rendimiento y frescura

### 7.1 Qué se precalcula y cada cuánto (alineado con 05 §11 y D23)

| Objeto | Disparador / frecuencia | Frescura objetivo | Sirve a |
|---|---|---|---|
| `att.WorkdayRecord` → `rep.DailyEmployeeFact` | Por evento, coalescido (§2.7); barrido nocturno `d−7..d` | p95 ≤ 2 min, p99 ≤ 10 min | Todos los reportes D–A |
| `rep.WeeklyEmployeeFact` | Tras cambiar cualquier día de la semana | p95 ≤ 2 min | Extra, art. 59, resúmenes |
| `rep.DailySignalFact`, `rep.RequestFact`, `rep.CorrectionFact`, `rep.AlertFact` | Por evento (outbox) | ≤ 1 min | Calidad, aprobaciones, alertas |
| `rep.VacationPeriodFact` | Por evento + diario 01:00 hora del centro (estados que cambian con la fecha) | ≤ 1 min / diario | Vacaciones |
| `rep.PeriodUnitFact` | `AggregateRefreshJob` cada 5 min sobre claves sucias; reconstrucción nocturna de semana en curso y anterior, mes y año en curso | ≤ 15 min (se muestra "calculado hh:mm") | Tableros de periodo, dirección |
| Bloque "Defendibilidad" de UX-070 | Cada 15 min desde `PeriodUnitFact` + conteos de pendientes | ≤ 15 min | RH |
| Tablero del día | Sin precálculo: `att.WorkdayRecord` + `time.PunchView` con caché 30 s por (tenant, alcance) | ≤ 60 s (RF-REP-001) | J, RH |
| Snapshot de cierre | Al cerrar o recerrar un `PayPeriod` | inmediato | Nómina, reproducibilidad |

**D23 (sin réplica de lectura):** las consultas de reportes leen del primario solo hechos y agregados con índice columnstore (nunca `time.Punch` masivo), con aislamiento de instantánea (RCSI) para no bloquear marcajes, `CommandTimeout` 30 s, `MAXDOP` acotado por sugerencia de consulta y límites de concurrencia en la aplicación (por tenant y global). Las exportaciones asíncronas leen en lotes por (trabajador, fecha) con *streaming*; en las ventanas pico de marcaje (06:30–09:30 y 21:30–22:30 hora del Centro, 05 §20) las exportaciones grandes no urgentes bajan a 1 concurrente por tenant; el paquete para la autoridad conserva prioridad.

### 7.2 Latencias y tamaños objetivo

| Operación | Objetivo |
|---|---|
| Tablero del día | p95 ≤ 2 s con ≤ 2,000 trabajadores en alcance; ≤ 5 s con 25,000 (RNF-011) |
| Tablero de periodo (combinaciones materializadas) | p95 ≤ 2 s; no materializadas ≤ 5 s con 25,000 trabajadores |
| Reporte en pantalla (5,000 trabajadores × mes) | ≤ 10 s, paginado en servidor; si no, asíncrono (RNF-011) |
| Detalle de un trabajador-año | ≤ 1 s (RNF-006) |
| Exportación síncrona | ≤ 10,000 filas y ≤ 10 s; PDF ≤ 50 páginas |
| Exportación asíncrona | > 10,000 filas, PDF > 50 páginas, constancias y todo paquete de autoridad; XLSX ≤ 1,000,000 filas por hoja (más → CSV o partición); PDF ≤ 2,000 páginas por archivo (más → un PDF por trabajador); máximo 2 exportaciones simultáneas por tenant (la de autoridad no cuenta) |
| Nómina 5,000 × quincena | ≤ 2 min (RNF-012) |
| Autoridad | 1 × 12 meses ≤ 30 s; 5,000 × 1 mes ≤ 15 min (RNF-012); 500 × 12 meses ≤ 20 min |

Pruebas: el escenario `dashboards` y `exports` de 05 §20 se ejecutan con los volúmenes del año 3 y con el tier General Purpose del piloto (D23).

---

## 8. Privacidad en reportes

### 8.1 Reglas
1. **Alcance en servidor** para todo reporte, exportación, programación y API (RF-REP-011 CA1); una programación re-evalúa los permisos del destinatario en cada ejecución.
2. **Mínimo necesario:** los hechos no contienen coordenadas, IP, fotos, texto libre, diagnóstico ni folio (§2.2).
3. **Ubicación:** ningún reporte general muestra coordenadas; se muestra el resultado de la geocerca ("Dentro", "Fuera, 300 m" redondeado a 100 m, D34) o el centro. Coordenadas solo en REP-023 (puntos, permiso de ubicación, bitácora) y en REP-028 con justificación (PRV-035). Domicilio de teletrabajo nunca (solo "dentro/fuera del domicilio declarado"). Municipio de captura solo para viajeros y roles con permiso de ubicación.
4. **Fotos de evidencia:** nunca en reportes ni exportaciones generales (D27, PRV-035).
5. **Bitácora:** cada exportación y cada consulta de dato sensible (PRV-032) queda en REP-029.
6. **Canales:** correos y push sin datos personales de terceros ni adjuntos; se descarga con sesión (D22, ADR-013). En CSV/XLSX se neutralizan celdas que empiezan con `=`, `+`, `-`, `@` (inyección de fórmulas).
7. **Transparencia:** el trabajador descarga todo lo suyo (REP-001/002, CSV de 12 meses en < 10 s, PRV-017) y nunca ve datos de compañeros ni comparativos contra personas.

### 8.2 Enmascaramiento por rol

| Dato | RH | Nómina | Jefe | Dirección |
|---|---|---|---|---|
| Incapacidad (`ILL`, `WRK`) | Tipo, ramo, folio, días; adjunto con bitácora | Código `INC_*`, folio, días; sin adjunto | "Ausente (justificada)", sin tipo ni folio (RF-VAC-007 CA2, PRV-028) | Solo agregado (§8.3) |
| Licencias (`LIC`) y lactancia | Tipo y fechas | Código y días | "Licencia" / "Ajuste de jornada" | Agregado |
| Suspensión (`SEP`) | Tipo, acta, días | Código | "Ausente" | Agregado |
| Restricción de extra (art. 166) y menor de edad | Motivo y vigencia | — | "Sin horas extra (restricción)" | No |
| Señales de riesgo | Nombre, severidad, heurística | — | Nombre en lenguaje claro (si es revisor) | Tasas agregadas |
| Notas del trabajador sobre un marcaje (D30) | En el detalle de jornada | — | En el detalle de jornada | No |
| Índice de Bradford | Sí (si está activado) | No | No | No |

### 8.3 Agregación mínima para dirección (`ExecutiveViewer`, D40)
- Ve solo agregados (sin lista ni recorrido a personas, salvo que también tenga rol RH).
- Toda celda con menos de `k` personas distintas se suprime ("< k"); `k = 5` por defecto, configurable solo **hacia arriba** (5–10; D40 fija el mínimo en 5); para categorías de salud (incapacidades), licencias y suspensiones `k = 10`. **Supresión complementaria:** si una fila o columna queda con una sola celda suprimida, se suprime también la siguiente más pequeña.
- Rankings por centro permitidos (son unidades, no personas). La analítica entre tenants de la plataforma usa `k ≥ 10` (PRV-038).

### 8.4 Bajas y bloqueados
Trabajadores con datos en estado `Blocked` (PRV-024) desaparecen de vistas de jefe y reportes generales; RH y Auditor los consultan con motivo registrado. El paquete para la autoridad los incluye si están en el alcance (obligación legal, art. 804), con el motivo de la exportación en bitácora.

---

## 9. Matriz RF → MET / REP

| RF | MET | REP |
|---|---|---|
| RF-REP-001 Tablero del día | MET-005 | REP-003 |
| RF-REP-002 Tablero de periodo | MET-001…057 (según rol, §5) | REP-005; §5 |
| RF-REP-003 Asistencia | MET-002…006 | REP-004, REP-005, REP-001 |
| RF-REP-004 Puntualidad y retardos | MET-011…016 | REP-006, REP-007 |
| RF-REP-005 Ausentismo | MET-007…009 | REP-008 |
| RF-REP-006 Trabajadas vs. programadas | MET-017…020 | REP-010 |
| RF-REP-007 Horas extra | MET-028…033 | REP-011 |
| RF-REP-008 Vacaciones | MET-034…040 | REP-014, REP-015 |
| RF-REP-009 Jornada máxima y descansos | MET-021…027, MET-032 | REP-013, REP-012 |
| RF-REP-010 Calidad y defendibilidad | MET-020, MET-041…049 | REP-019, REP-017, REP-018, REP-020 |
| RF-REP-011 Filtros y alcance | — | §4.0, §8 (todos) |
| RF-REP-012 Excel, CSV, PDF | — | §4.0, §7.2 (todos) |
| RF-REP-013 Programados (F2) | — | Reportes "programable: sí" |
| RF-REP-014 Mapa | — | REP-023 |
| RF-AUT-001 Exportación para inspección | MET-049 | REP-028 |
| RF-AUT-002 Contenido mínimo | — | REP-028 (contenido del ZIP) |
| RF-AUT-003 Evidencia de integridad | MET-049 | REP-028 (`manifest.jws`, `integridad.pdf`) |
| RF-AUT-004 Verificación | — | REP-002, REP-015, REP-028 |
| RF-AUT-005 Bitácora y motivo | — | REP-028, REP-029 |
| RF-AUT-006 Formato parametrizable | — | REP-028 (plantilla, RN-242) |
| RF-AUT-007 Acceso de inspector (F2) | — | Lectura de REP-001, REP-004, REP-019 con alcance temporal |
| RF-AUT-008 Retención por litigio (D28: MVP) | — | REP-028 (marca en manifiesto) |
| RF-INT-001 Cierre de periodo | MET-030, MET-042 (pendientes) | REP-025, REP-027 |
| RF-INT-002 Layout configurable | MET-028, MET-029 | REP-026 |
| RF-INT-003 Layouts predefinidos | — | REP-026 (`payroll-generic/v1` + CONTPAQi/NOI) |
| RF-INT-004 API pública (F2) | Mismas definiciones `met/v1` | Lectura de hechos (07) |
| RF-INT-005 Webhooks (F2) | — | Evento `period.closed` con referencia a REP-026 |
| RF-INT-006/007 SSO, HRIS | — | n/a |
| RF-INT-008 Relojes de terceros (futuro) | MET-052 (canal `ThirdPartyDevice`) | REP-018 |
| Otros: RF-MAR-013/014, RF-COR-007/009, RF-VAC-007/009/010, RF-MOD-008, RF-HEX-005/007, RF-AUS-010, RF-NOT-008, NRM-052/059 | MET-046, 051, 031, 027, 010 | REP-001, 002, 017, 020, 032, 016, 015, 021, 011, 012, 009, 031, 033, 030; AL-01…03, AL-06 |

---

## 10. Supuestos, inconsistencias y preguntas abiertas

### 10.1 Supuestos
- **SUPUESTO S-01:** hecho diario **denso** (una fila por fecha con relación vigente) para tener denominadores sin consultar calendarios al vuelo (§2.1).
- **SUPUESTO S-02:** **Resuelto por D41:** dos tasas de ausentismo (MET-007): total = UNJ + PND + ILL + WRK + JUS y no justificado = UNJ + PND, ambas sobre tiempo programado menos VAC, LIC y SEP; asistencia (MET-004) excluye toda ausencia autorizada de día completo. Ambas cierran con la identidad de MET-004.
- **SUPUESTO S-03:** medidas semanales se atribuyen a mes y año por `WeekAnchor = WeekStart + 3` (ISO generalizado).
- **SUPUESTO S-04:** reproducibilidad por snapshot al cerrar `PayPeriod`; "como se cerró" de un mes solo si todos sus periodos están cerrados (§2.8).
- **SUPUESTO S-05:** semáforos y pesos del IDR (MET-049) son valores iniciales configurables, sin efecto legal.
- **SUPUESTO S-06:** Bradford desactivado por defecto, solo faltas injustificadas confirmadas y solo RH (MET-009).
- **SUPUESTO S-07:** mínimo de celda `k = 5` (10 en salud, licencias y suspensiones) para dirección (§8.3).
- **SUPUESTO S-08:** parámetros nuevos de reporte para 06: `P.Reports.shortfall_threshold_minutes` (15), `P.Reports.review_sla_hours` (48 laborables), `P.Reports.bradford_enabled` (false), `P.Reports.min_cell_size` (5), `P.Overtime.alert_headroom_minutes` (120).
- **SUPUESTO S-09:** `rep.PeriodUnitFact` se materializa desde el MVP (D23 elimina la réplica en la que se apoyaban 05 §11.3 y ADR-014).
- **SUPUESTO S-10:** percentiles de latencia offline por histograma en el hecho diario; exactos solo en el detalle.
- **SUPUESTO S-11:** día en viaje → `EffectiveWorkMode = Field` con `OnBusinessTrip = true`.
- **SUPUESTO S-12:** layout genérico de nómina en formato largo; CONTPAQi y NOI como plantillas sobre el mismo catálogo de conceptos.
- **SUPUESTO S-13:** el paquete para la autoridad usa el registro vigente con historial completo (no snapshots de nómina); 500 × 12 meses ≤ 20 min.
- **SUPUESTO S-14:** **Resuelto por D40:** rol `ExecutiveViewer` para dirección, definido en 02 §5.2.

### 10.2 Inconsistencias detectadas (para el coordinador)

> **Historial — no reabrir.** Todas las filas de esta tabla están resueltas al 13-nov-2026; el estado consolidado está en el registro global de discrepancias (README §5).

| # | Documentos | Inconsistencia | Qué asume 04 |
|---|---|---|---|
| I-01 | 05 §11.3, §11.4; ADR-014 decisión 5 y 2 vs. D23 | Reportes y paquete de autoridad "desde la réplica de lectura de Hyperscale"; agregados "solo tras medir" | Primario + hechos y agregados precalculados con columnstore, RCSI y límites de concurrencia (§7); `PeriodUnitFact` desde el MVP **RESUELTO (13-nov-2026):** 05 §11.3/§11.4 y ADR-014 corregidos por la revisión técnica. |
| I-02 | 05 §11.1 (`TeamId` único) vs. 02 §5.1 (`Team(s)`) | El equipo es multivaluado | Puentes `EmployeeTeamBridge`/`EmployeePolicyGroupBridge` con vigencia (§2.5) **RESUELTO (13-nov-2026):** 05 y 06 con membresía múltiple (D38). |
| I-03 | D29 vs. 03 RN-169, 02 RF-COR-009 CA2, 09 PREGUNTA-UX-04 | D29: un solo caso para RH por objeción; los otros: una solicitud de corrección por día | **Resuelta por D29:** se miden casos y días objetados (MET-046); 02, 03 y 09 corregidos |
| I-04 | 03 RN-085 | `WeeklyOrdinaryLimitExceeded` = "`ExcessOverLegal` semanal > 0" mezcla excedente diario (art. 61) y desborde semanal (art. 59) | **Resuelta:** RN-085 corregido (solo desborde semanal, art. 59); art. 61 aparte (MET-024) |
| I-05 | 05 §9.2 (`IssueTimesheetsJob` por `PayPeriod`); 09 SUPUESTO-UX-07 (al inicio de la siguiente jornada, 7 días) vs. D21/RN-169 (semanal, 24 h, 5 días) | Calendario y plazos del resumen | **Resuelta por D37** (09 corregido) **RESUELTO (13-nov-2026):** 05 §9.2 corregido. |
| I-06 | D27 (fotos 90 días) vs. 05 §5.8, 08 PRV-023/037, 09 UX-043 (60 días) | Retención de fotos | **Resuelta por D27** (08 y 09 corregidos) **RESUELTO (13-nov-2026):** 05 corregido. |
| I-07 | RF-AUT-005, 05 §11.4 (descarga 7 días) vs. 08 SEC-054 (enlace ≤ 24 h) | Caducidad | **Resuelta por D39:** archivo 7 días; cada enlace firmado ≤ 24 h, regenerable (02 corregido) |
| I-08 | 02 §5.2 vs. RF-REP-002 (historia de "director de RH") | No existe rol de dirección | **Resuelta por D40:** rol `ExecutiveViewer` (02 §5.2; §8.3) |
| I-09 | D28 (legal hold en MVP) vs. 02 RF-AUT-008 y 09 D-04 (Fase 2) | Prioridad | **Resuelta por D28:** MVP (02 y 09 corregidos); marca en el manifiesto de REP-028 |
| I-10 | 03 RN-120 (columna "Métrica (04)") | Nombres de categoría no definidos | `AbsenceCategory` de §3.0; 06 debe persistirla **RESUELTO (13-nov-2026):** 06 persiste `AbsenceCategory`. |

### 10.3 Preguntas abiertas
- **PREGUNTA ABIERTA P-01:** ~~¿Se confirma la definición de ausentismo de S-02?~~ **Resuelta por D41:** se reportan ambas (total, que incluye permisos justificados e incapacidades, y no justificado).
- **PREGUNTA ABIERTA P-02:** ~~¿Se crea el perfil `ExecutiveViewer`?~~ **Resuelta por D40.**
- **PREGUNTA ABIERTA P-03:** ¿Se ofrece el índice de Bradford (opcional, solo RH, solo faltas injustificadas) o se omite por riesgo de uso disciplinario?
- **PREGUNTA ABIERTA P-04:** ¿Puede un tenant cambiar `week_start_day` con historial? Propuesta: solo con vigencia futura en un límite de semana y recálculo únicamente de periodos abiertos (la clasificación semanal de extra de periodos cerrados no se reprocesa).
- **PREGUNTA ABIERTA P-05:** ¿Se pregenera cada mes el paquete para la autoridad por centro (costo de almacenamiento y cómputo) para responder al instante a inspecciones extraordinarias?
- **PREGUNTA ABIERTA P-06:** ¿El "tiempo no laborado" por retardo y salida anticipada se incluye por defecto en los layouts predefinidos de nómina o solo si el cliente lo mapea (RN-070)?


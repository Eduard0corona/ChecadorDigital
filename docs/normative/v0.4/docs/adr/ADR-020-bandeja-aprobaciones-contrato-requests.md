# ADR-020 — Bandeja unificada de aprobaciones como puerto de `Requests` y grafo de dependencias entre módulos

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: no aplica · `mechanism`: **propuesto** (bandeja de aprobaciones como puerto de `Requests`) · `approvedScope`: Ninguno · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- RF-INC-012 y UX-051 piden **una sola bandeja** para el jefe y RH: permisos, vacaciones, ausencias, extra por solicitar, **correcciones pedidas por el trabajador** (`time`), **ratificación de extra detectada** y **justificaciones** (`att`), **excepciones de modalidad** y **viajes** (`sched`). 06 modeló `req.ApprovalStep` como fuente única (06 §3.8) y 07 expone `API-Approvals`.
- El diagrama original de 05 §3.4 solo permitía `Requests → Attendance`: `TimeTracking` y `Scheduling` no podían consumir contratos de `Requests`, y `Requests` ya consume `Scheduling` (días laborables para vacaciones) y `Organization` (jefe directo). Agregar flechas ingenuas `REQ → TT` y `REQ → SCH` crea ciclos `SCH ↔ REQ` y obliga a que `Requests` conozca los sujetos de otros módulos.
- 06 I-3/I-4 y 07 I-3 dejaron la solución pendiente de un ADR; 06 ubicó los avisos de retardo, salida anticipada e inasistencia en `att` para no crear el ciclo `ATT ↔ REQ`.
- D24: un solo desarrollador con agentes de IA necesita reglas de frontera **verificables por prueba**, no convenciones.

## Decisión

1. **El motor de aprobaciones es un puerto publicado por `Requests`**: el espacio de nombres `Jornada.Modules.Requests.Contracts.Approvals` contiene solo
   - el comando por mensaje `OpenApprovalV1 {subjectModule, subjectType, subjectId, subjectEmployeeId, subjectKind, requesterUserId, effectiveFrom?, effectiveTo?}` y `CancelApprovalV1 {subjectType, subjectId, reason}` (outbox, *at-least-once*, idempotentes por `(subjectType, subjectId, ronda)`);
   - el evento `ApprovalDecidedV1 {stepId, subjectType, subjectId, decision, final, decisionPayload}` (solo IDs, enumeraciones y el `changes` tipado de 07 §3 API-Approvals);
   - las interfaces que **implementan los módulos sujeto** y que `Requests` resuelve por DI: `IApprovalSubjectProvider` (resumen para la tarjeta y contexto de decisión, p. ej. "3 retardos en 90 días", "acumulado de extra de la semana") y `IApprovalSubjectValidator` (revalida el sujeto antes de aplicar la decisión).
2. **Dirección de las dependencias** ("A → B" = B consume el contrato de A, 05 §3.4):
   - consultas síncronas: `Platform → todos`; `Organization → Compliance, Scheduling, TimeTracking, Requests, Attendance, Reporting`; `Scheduling → TimeTracking, Requests, Attendance`; `TimeTracking → Attendance, Reporting`; `Requests → Attendance, Reporting`; `Compliance → Attendance`; `Attendance → Reporting`. **Este grafo es acíclico** y una prueba lo verifica.
   - puerto de aprobaciones: `TimeTracking`, `Attendance` y `Scheduling` **solo** pueden referenciar `Requests.Contracts.Approvals`; `Requests` implementa el motor y **nunca** referencia `TimeTracking.Contracts`, `Attendance.Contracts` ni el resto de `Scheduling.Contracts` para aprobar (la información del sujeto llega por los proveedores del punto 1).
   - **calendario del aprobador** (precisión del 19-dic-2026, resolución del dueño, PA-F2-004-4; antes de introducir la dependencia): para aprobar, lo único que el motor consulta de `Scheduling.Contracts` es el calendario del **aprobador** (su horario en su zona IANA y los festivos que le aplican), que necesita el reloj laborable de RN-203. Va por un contrato acotado que recibe al aprobador y un intervalo y no devuelve datos del sujeto; el motor nunca consulta en `Scheduling` datos del sujeto para aprobar, que siguen llegando por el puerto (punto 1). Si el contrato existente de `Scheduling.Contracts` expone más de lo requerido (hoy `ISchedulingQueries.GetDayContextAsync` da la modalidad, la zona y el horario de cualquier trabajador), la operación se aísla en una interfaz específica. La dependencia `Scheduling → Requests` ya está en el grafo de consultas síncronas, así que no agrega una arista ni un ciclo; la prueba (e) del punto 6 lo verifica.
   - transversales (puertos que no cuentan para el grafo acíclico): `IIntegrityLedger` (`Integrity`), `INotificationRequests` (`Notifications`), `Reporting.Contracts.Exports` (`RequestExportV1`, para ARCO y constancias) y la parte de retención de `Compliance.Contracts` (legal hold y plazos), como detalla 05 §3.4.
3. **Flujo:** el módulo dueño crea el sujeto en su estado pendiente (`PunchCorrection.PendingApproval`, `OvertimeRecord.Unauthorized`, `Justification.Pending`, `WorkModeException.Pending`, `BusinessTrip.Pending`) y en la **misma transacción** escribe `OpenApprovalV1` al outbox. `Requests` congela la ruta (RN-200; para un sujeto sin `req.Request`, en `ApprovalRouteSnapshot`, 06, con el id y la versión de la ruta), crea los `ApprovalStep` y emite `ApprovalStepOpenedV1`. Al decidir, `Requests` publica `ApprovalDecidedV1`; el módulo dueño aplica el resultado a su agregado (idempotente por `stepId`) y, si corresponde, emite sus propios eventos (`CorrectionRespondedV1`, `WorkdayInputsChangedV1`…). `Requests` ya **no** consume `CorrectionProposedV1` ni `OvertimeDetectedV1`.
4. **Avisos en `att`:** `LateArrivalNotice`, `EarlyDepartureNotice` y `AbsenceNotice` pertenecen a `Attendance` (son informativos y se ligan al marcaje y a la jornada calculada). La clasificación de un aviso de inasistencia en permiso o incapacidad usa el contrato de `Requests` (`CreateRequestFromNoticeV1`, dirección `Requests → Attendance` ya permitida); `Requests` no lee `att`.
5. **Señales que dependen de ausencias** (`PunchDuringAbsence`): las detecta `Attendance` (que ya consume `Requests` y `TimeTracking`) y las agrega con el comando `AddRiskSignalV1` de `TimeTracking.Contracts`; `TimeTracking` no consulta `Requests`.
6. **Pruebas de arquitectura nuevas** (`Jornada.ArchitectureTests`, se suman a las reglas 1–5 de 05 §3.4): (a) el grafo de referencias entre módulos a `*.Contracts` coincide con el punto 2 y no tiene ciclos; (b) desde `TimeTracking`, `Attendance` y `Scheduling` solo se usan tipos de `Requests.Contracts.Approvals`; (c) `Requests` no referencia `TimeTracking.Contracts` ni `Attendance.Contracts`; (d) todo `subjectType` de `ApprovalStep` tiene un `IApprovalSubjectProvider` registrado (prueba de arranque); (e) la referencia `Requests → Scheduling.Contracts` está en `ContractWhitelist` sin crear ciclos y, desde el motor de aprobaciones, solo usa el contrato acotado del calendario del aprobador (TST-089).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Una bandeja por módulo y una vista que las une en la API | Cinco motores de rutas, escalamiento y delegación (RN-200…206) con reglas que divergen; la "unión" en lectura no resuelve la primera resolución gana (RN-203) ni la delegación |
| Módulo `Approvals` independiente (esquema propio) | Correcto en teoría, pero agrega un módulo y un esquema más para un equipo de una persona; el puerto dentro de `Requests` da el mismo aislamiento verificable. Se puede extraer después sin cambiar los mensajes |
| `Requests` consume eventos de los sujetos (`CorrectionProposedV1`, `OvertimeDetectedV1`) | Crea dependencias `TT → REQ` y `ATT → REQ` que cierran ciclos con las existentes y obliga a `Requests` a conocer las reglas de cada sujeto |
| Avisos de retardo en `req` | Crea el ciclo `ATT ↔ REQ` (el aviso se liga al `ClockIn` y a la jornada calculada) |

## Consecuencias

- **Positivas:** una sola implementación de rutas, escalamiento, delegación y bandeja; fronteras verificadas por prueba; los sujetos conservan sus reglas y su estado; los mensajes solo llevan IDs y enumeraciones (PRV-002).
- **Negativas:** la bandeja es *eventualmente consistente* respecto del sujeto (segundos, por el outbox); se mitiga con `IApprovalSubjectValidator` antes de aplicar y con `RequestAlreadyResolved`/`InvalidStateTransition` (07 §1.3). Cada sujeto nuevo exige implementar el proveedor y su prueba.

## Estado

Propuesto — 13-nov-2026 · v0.2 · adoptado por la revisión técnica de la ola 3; pendiente de aceptación del dueño del producto (D46). Resuelve 06 I-3/I-4 y 07 I-3. Precisado el 19-dic-2026 en §2 y §6 (calendario del aprobador) por resolución del dueño en BLK-F2-004 (PA-F2-004-4), sin cambiar su estado: sigue Propuesto.

## Trazabilidad

D24, D29, D31; RF-INC-012, RF-COR-001…004, RF-HEX-002, RF-INC-010, RF-AUS-007, RF-MOD-003, RF-MOD-004, RF-ADM-009, RF-ADM-010; RN-200…206; PRV-002; 05 §3.2, §3.4, §3.5; 06 §3.7, §3.8 (`ENT-ApprovalStep`); 07 API-Approvals, §5.2; 10 BLK-F2-004.

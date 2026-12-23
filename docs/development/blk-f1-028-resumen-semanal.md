# BLK-F1-028 — Resumen semanal y conformidad (Attendance)

> **Estado (22-dic-2026):** en curso. Las partes **28a** (esta nota con el plan de partes y el núcleo puro del resumen semanal, §1, #468), **28b** (el esquema `att` del resumen semanal, §2, #491), **28c** (los handlers ARCO de las tres tablas, §3, #499), **28d-1** (`IssueTimesheetsJob` emite cada hora las versiones de `att.Timesheet` y `TimesheetIssuedV1`, §4, #500), **28d-2** (`TimesheetDeadlineJob` deja `NoResponse` cada versión vencida, §5, #501), **28e-1** (el trabajador responde con `POST /me/timesheets/{id}/acknowledge` y `/object`, §6, #508), **28e-2** (el trabajador lee sus versiones y el detalle de una, §7, #510) y **28f-1a** (RH y el jefe leen el avance de la semana y RH lee los casos de objeción, con el alcance cruzado con las fechas de la semana de D63, §8, #511) están fusionadas en `main`. En este PR: la parte **28f-1b-1** (§9): las tablas `att.AttendanceEvent` (append-only) y `att.AttendanceNote` (suprimible), vacías, con su migración, su clase de tabla, su línea en el inventario de D56 y sus handlers ARCO. Asignar y cerrar casos con `/assign` y `/resolve` (28f-1b-2), el vínculo con las correcciones (28f-2), la web y las notificaciones siguen pendientes.
>
> **Qué es** (10 BLK-F1-028): el refuerzo semanal del "registro acordado", activo por defecto (D21). `IssueTimesheetsJob` genera el resumen de cada trabajador dentro de las **24 h** posteriores al cierre de su semana laboral (D37); el trabajador tiene **5 días naturales** desde la entrega para decir "Estoy de acuerdo" u "Objetar", y al vencer sin respuesta queda `NoResponse`, **nunca** aceptado (D14); el resumen lleva el hash canónico de su contenido ligado a la cabeza de la cadena; una objeción abre **un solo caso para RH** con los días objetados, que se resuelve con correcciones (D29); un cambio posterior emite una versión nueva y la respuesta anterior queda como evidencia; la respuesta entra a la cadena como `TimesheetAcknowledged`; no se genera para exentos ni para semanas sin relación laboral. Implementa RF-COR-009, RF-REP-010 (parcial: el porcentaje de resúmenes confirmados, objetados y sin respuesta, D54 DD-4), NRM-016, RN-169, RN-188, D21, D29, D37, UX-024, `ENT-Timesheet`, `ENT-TimesheetAcknowledgement`, `ENT-TimesheetObjectionCase` y API-Timesheets completa, con `GET /timesheets` (D63). Terminado cuando: TST-070, TST-084, RF-COR-009 CA1 y CA2 (adaptado a D29) y TST-091 en la parte de MET-046. Depende de BLK-F1-019 (completo) y BLK-F1-021 (su núcleo web ya está en `main`).
>
> **Ya existen y este bloque los usa:** las tres claves de la empresa en el catálogo de políticas de Organization (`P.Correction.weekly_summary_enabled` = true, `summary_delay_hours` = 24 acotada de 0 a 24 y `summary_response_days` = 5 con mínimo 5, 03 §12.3, D37), que el contrato `CorrectionPolicies` excluye a propósito ("de su propio bloque"); los permisos `Timesheet.View`, `Timesheet.RespondOwn` y `Timesheet.Manage` en la matriz; el tipo de entrada `TimesheetAcknowledged` en el contrato del ledger y en el `CHECK` de `integ.LedgerEntry`; `IIntegrityLedger.GetChainHeadsAsync`; el origen `Objection` y la columna `ObjectionCaseId` de `time.PunchCorrection` con su `CHECK` (BLK-F1-019); `IRegistrationRules.GetSubjectionAsync` de Platform (RN-240 a RN-243); y la línea del inventario de datos personales `Future(TimeRecord, "BLK-F1-028", "att.Timesheet", "att.TimesheetAcknowledgement", "att.TimesheetObjectionCase")` (BLK-F1-033 33c-2b), que este bloque cierra creando los almacenes con sus handlers (28b la deja en `HandlerPending`, §2).
>
> **Plan de partes.** Cada parte en su PR, fusionable sola y de ≤ ~1 500 líneas. Marcas: **[docs]** espera un PR de documentación (cambios a `docs/normative/v0.4/**`, que nunca van en un PR de código); **[dueño]** espera una decisión del dueño; **[espera X]** espera otro bloque o parte; **[#48]** la ejecución en staging espera el mecanismo de supresión del PR #48, como los demás almacenes de BLK-F1-033.
>
> 1. **28a — nota y núcleo puro** (§1, #468, fusionada): la semana y su cierre en la zona IANA del trabajador; cuándo se emite (D37) y para quién (exentos, sin relación, apagado); el plazo de 5 días naturales hasta `NoResponse` (D14, D21); el documento canónico con su hash (JCS + SHA-256) ligado a la versión y a la cabeza de la cadena; las versiones; la máquina de respuestas de RN-188; el caso de objeción con sus días (D29); los conteos de MET-046. Todo `internal` en `Domain/Timesheets`, sin I/O ni reloj. **Sin bloqueo.**
> 2. **28b — esquema `att`** (§2, #491): `att.Timesheet` (`[C]`, `ContentJson` con `COMPRESS`, `ContentSha256` b32, `ChainHeadsJson`, `Status` con `CHECK` desde `TimesheetStatus`, UQ `(TenantId, EmployeeId, WeekStart, Version)` e IX filtrado `WHERE Status = 'Pending'` para `TimesheetDeadlineJob`); `att.TimesheetAcknowledgement` (append-only, `[E]`, `DENY UPDATE, DELETE` como las demás AO de 06 §5.1, `Response` con `CHECK` desde `TimesheetResponse`, `LedgerSeq`); `att.TimesheetObjectionCase` (`[C]`, `Status` y `ResolutionCode` con `CHECK` desde los tipos de 28a). RLS por `SESSION_CONTEXT`, filtros de EF, clases de tabla, migración _expand_ y cobertura de la prueba del catálogo de tablas. El inventario pasa de `Future` a `HandlerPending` (`BLK-F1-028`), que 28c cierra. **Sin bloqueo.**
> 3. **28c — ARCO de los tres almacenes** (§3, #499, fusionada): un `IPersonalDataHandler` por tabla con su acceso, como 33i-1d-1 hizo con los de Attendance, todos `TimeRecord`. La rectificación es por evento de corrección, como dice 08 §4.10 (se corrige el registro y sale una versión nueva; el plan decía "no aplica", `PA-028-17`). La supresión no aplica (obligación legal, 5 años después de la baja). La disociación no aplica a la versión ni a la respuesta (están en la cadena) y conserva la fila seudónima del caso. Nada se borra, así que no se pregunta `IsHeld()` (D28) y la marca **[#48]** no aplica. El inventario queda `Handled`.
> 4. **28d — generación y vencimiento**, en dos PR por tamaño:
>    - **28d-1 — `IssueTimesheetsJob` y versiones** (§4, #500, fusionada)**:** por tenant y en la zona de referencia de cada trabajador; las tres claves por un contrato nuevo de Organization (`TimesheetPolicies`, como `CorrectionPolicies`); la exención total de cada fecha por `IRegistrationRules` (hoy el cálculo de la jornada escribe `Exempt: false`); el contenido desde `att.WorkdayRecord` y las correcciones de TimeTracking; la cabeza por `GetChainHeadsAsync`; la versión nueva cuando cambia el contenido de la semana (`TimesheetVersions`), con `SupersededById`; el evento `TimesheetIssuedV1` (07 §5.2) por el _outbox_. Sin datos personales en logs ni eventos. **Implementada en §4:** un barrido cada hora por tenant sobre la semana actual y las 6 anteriores, un comando por trabajador y semana con su transacción, la carrera contada sin tumbar el tenant, ninguna entrada en la cadena y `ICanonicalJson.Canonicalize` para los bytes que se guardan. 1 755 líneas agregadas (732 de código, 891 de pruebas y 132 de esta nota), sin migración.
>    - **28d-2 — `TimesheetDeadlineJob`** (§5, #501, fusionada)**:** `NoResponse` al vencer, con su fila de `att.TimesheetAcknowledgement` y su entrada `TimesheetAcknowledged` (`body.response = NoResponse`), idempotente; el recordatorio queda en 28h. **[espera BLK-F2-007]** solo para extender el plazo que vence en una desconexión (RN-150). **Implementada en §5:** un barrido cada hora por tenant sobre las versiones `Pending` vencidas (el IX filtrado de 06) y un comando por versión con el candado de la semana. El comando escribe `NoResponse`, su respuesta del sistema, su entrada en la cadena y `TimesheetRespondedV1` en una sola transacción. La parte cierra también los dos MINOR diferidos de #500 (§4). 1 223 líneas agregadas (450 de código, 648 de pruebas y 125 de esta nota), sin migración.
> 5. **28e — API del trabajador:** `GET /me/timesheets`, `GET /me/timesheets/{id}`, `POST …/acknowledge` y `POST …/object` (con `Idempotency-Key`, `409 TimesheetContentMismatch`, `422 InvalidStateTransition` fuera de plazo), la fila de la respuesta y su entrada `TimesheetAcknowledged` en la misma transacción, el caso de objeción y los eventos `TimesheetRespondedV1` y `TimesheetObjectionCaseOpenedV1`; OpenAPI con `x-rf` y `x-roles`, suite de aislamiento entre tenants y cliente de API regenerado. **[docs]** el catálogo de `reasonCode` de una objeción (pregunta 5). No cabe en un PR, así que va en dos:
   - **28e-1 — las respuestas** (§6, #508, fusionada): los dos comandos y los dos `POST`, el caso, los dos eventos, OpenAPI, el cliente regenerado, la suite de aislamiento (TST-050) y los dos MINOR de la revisión de #501. La objeción guarda solo las fechas mientras `PA-028-5` siga abierta. 1 149 líneas escritas a mano (sin contar el OpenAPI y el cliente generados).
   - **28e-2 — las lecturas** (§7, #510, fusionada): `GET /me/timesheets` (las versiones propias, de la semana más reciente a la más antigua, con cursor y los filtros `status` y `from`) y `GET /me/timesheets/{id}` (el documento mostrado, leído de `ContentJson` y comprobado contra su hash, el `contentSha256` que toman las respuestas, el plazo, la respuesta y el caso), con su OpenAPI, cliente, _fixtures_ de TST-050 y el MINOR de la revisión de #508. 924 líneas escritas a mano (sin contar el OpenAPI y el cliente generados), sin migración.
> 6. **28f — API de RH:** `GET /timesheets?weekStart=&status=&workSiteId=` (avance de conformidad con los conteos de 28a; jefe con su alcance vigente, D63), `GET /timesheet-objection-cases` y su detalle, `/assign` y `/resolve` (`NoChangeNeeded` con explicación). **[dueño]** el enlace de las correcciones con el caso: `POST /corrections` con `objectionCaseId` vive en TimeTracking, que no puede leer Attendance (pregunta 10). No cabe en un PR, así que va en tres:
   - **28f-1a — las lecturas de RH** (§8): `GET /timesheets` (avance de la semana con los conteos de MET-046, en el alcance vigente de quien llama cruzado con el de las fechas de la semana, D63), `GET /timesheet-objection-cases` y su detalle con el mismo cruce, con OpenAPI, cliente, _fixtures_ de TST-050 y el MINOR de la revisión de #510. 1 414 líneas escritas a mano (sin contar el OpenAPI y el cliente generados), sin migración.
   - **28f-1b — `/assign` y `/resolve`:** las dos transiciones con `Idempotency-Key`, `RowVersion` del caso y la carrera probada, y `NoChangeNeeded` con su explicación. Cada transición escribe `att.AttendanceEvent` y la explicación va a `att.AttendanceNote` (06 §3.7, `PA-028-15` opción a; 03 §10: "toda transición es un evento append-only con actor, hora confiable y motivo", `PA-028-40`). Esas dos tablas aún no existen: la parte las crea con su migración _expand_, RLS, clases de tabla, handlers ARCO y líneas del inventario (D56; la nota solo para el cierre `NoChangeNeeded`, `PA-028-19` sigue abierta), y por eso no cabía junto con las lecturas. Tampoco cabe en un PR, así que va en dos:
     - **28f-1b-1 — las dos tablas** (§9): `att.AttendanceEvent` (`AppendOnly`) y `att.AttendanceNote` (`Suppressible`) con su migración _expand_, RLS, `CHECK` desde el núcleo de 28a, clases de tabla, sus dos handlers ARCO y su línea del inventario, el MINOR de la revisión de #511 y la descripción de `POST /corrections` que pidió el dueño en #496. Unas 1 270 líneas escritas a mano (480 de código y 790 de pruebas) más esta nota, sin contar la migración ni lo generado.
     - **28f-1b-2 — `/assign` y `/resolve`** (§10): los dos comandos y endpoints que escriben el evento de cada transición y, con `NoChangeNeeded`, la nota, más la entrada de la bitácora, con `Idempotency-Key`, el candado de la semana y `RowVersion`, las carreras, OpenAPI, cliente, TST-050 y el MINOR de la revisión de #512. `CorrectionsResolved` da `409` hasta 28f-2 (`PA-028-55`). 1 025 líneas escritas a mano (362 de código y 663 de pruebas) más esta nota, sin contar el OpenAPI y el cliente generados, sin migración. No se divide.
   - **28f-2 — el enlace de las correcciones con el caso** (`POST /timesheet-objection-cases/{caseId}/corrections`, ADR-IMP-014) y las referencias automáticas al abrir el caso de una versión nueva (`LinkObjectionCaseReferencesJob`, ADR-IMP-014 punto 7), cuando se fusione el PR de documentación #496. `SUPUESTO` de la revisión de #496 (ADR-IMP-014 pasos 6.2 a 6.5): TimeTracking guarda el resultado de cada `OperationId`, también el rechazo, en `time.PunchCorrectionOperationOutcome` (tabla `AppendOnly` nueva, con su migración, RLS y su línea en `db/security/table-classes.json`), y toda reconciliación devuelve ese resultado; la confirmación de Attendance es idempotente y nunca cambia un estado final; `/resolve` no reconcilia una operación `Pending` más reciente que `Attendance:ObjectionOperationLeaseSeconds` (configuración de plataforma, 120 s por defecto) y responde `409`. Por la revisión de #496, confirmada por el dueño el 22-dic-2026 (`PA-028-41`, resuelta): la parte también propaga a los casos posteriores abiertos de la semana una corrección `Origin` que se confirma después (`TimesheetObjectionCaseOriginConfirmedV1`, la columna `ReferencePropagatedAtUtc` de la operación y `Provenance = AutoOnOriginConfirmed`, punto 7.8), hace que `/resolve` espere las altas `Pending`, `Uncertain` o sin propagar de los casos anteriores de la semana, con una consulta por cada uno de los dos índices filtrados de 06 (punto 7.7) e incluye un recorrido de recuperación único e idempotente, `BackfillObjectionCaseReferenceScansJob` (05 §9.2, punto 8): `main` publica `TimesheetObjectionCaseOpenedV1` (`AnswerTimesheet.cs`) y lo registra sin consumidor (`AttendanceModule.cs`, `AddIntegrationEventWithoutConsumer`), así que los casos abiertos antes del despliegue nunca se recorrerían; el job los recorre por tenant, con su contexto fijado, cuando ya no corre el código anterior, y repetirlo no cambia nada. Por las revisiones `5026076384` y `5026115083`, confirmadas por la cuarta resolución del dueño del 23-dic-2026 (comentario `7974140560`): con un recálculo pendiente de la jornada de una corrección (`att.RecalcQueue`), el recorrido y la propagación esperan, sin vínculo ni revisión para ella y sin fijar su columna de fin, y se conserva RN-223; `ReferenceReview` solo registra `WorkdayChanged` y `ReassignmentSplit`. `SUPUESTO` de la forma: la espera no depende de `WorkdayRecalculatedV1` (`RecalculateWorkday.cs` lo publica solo si algo cambió, y `RecalculateWorkdaysJob` borra la fila después de la transacción del comando): el job se reprograma con espera exponencial (`Attendance:ReferenceScanRetryInitialSeconds`, 30 s; `Attendance:ReferenceScanRetryMaxSeconds`, 900 s), el evento solo acelera, y la conciliación recurrente `SweepObjectionCaseReferenceScansJob` (`Attendance:ReferenceScanSweepIntervalMinutes`, 60 min; `Attendance:ReferenceScanSweepMinAgeMinutes`, 60 min) recupera los recorridos y las propagaciones sin terminar (las propagaciones de toda operación `Confirmed` sin `ReferencePropagatedAtUtc`, también si su caso ya está `Resolved`, revisión `5026332282`); las cuatro claves son configuración de plataforma en *App Settings* (05 §18.5), y ni 05 ni 06 tienen un catálogo de claves. `PA-028-46`, resuelta por la misma resolución: una revisión se atiende por RN-188 con la explicación en todo cierre de un caso con revisiones (la parte cambia `CK_AttendanceEvent_Note` de 28f-1b-1 para admitir la nota también en `CorrectionsResolved`), o el caso sigue `InProgress` y se escala reasignándolo con `/assign`; la admisión responde `409 CorrectionAlreadyOpen`, sin llamar al puerto, a una corrección sobre un marcaje con una corrección abierta de otro caso de la semana o con una operación de otro caso `Pending`, `Uncertain` o `Confirmed` sin propagar sobre él, buscados por el criterio del punto 7.1 (tenant, trabajador y semana) y no por los vínculos, que pueden faltar (revisión `5026207719`); para eso la admisión toma primero el bloqueo de la semana del trabajador de `TimesheetLocks` (ya en `main`) y después el del caso; `/assign` y `/resolve` ya toman el de semana en `main` (`ObjectionCaseTransitions.cs`, #513), y la parte agrega el del caso después, en el mismo orden, mientras la confirmación, la reconciliación y los jobs toman solo el del caso (revisión `5027516003`: el orden caso → semana se bloquearía con la admisión). Esas comprobaciones son solo respuestas tempranas (revisión `5026246595`): la garantía es el puerto de TimeTracking, que la parte cambia en `ProposeCorrection.cs` para el origen `Objection`: en su transacción, con `PunchLocks.Worker`, si una de las correcciones que reemplazaría (`PendingEmployee`, `PendingApproval` y, del empleador, `Rejected` o `NoResponse`) tiene `ObjectionCaseId` de otro caso, rechaza con `CorrectionAlreadyOpen` en vez de retirarla y guarda ese rechazo en `time.PunchCorrectionOperationOutcome`; el reemplazo general sigue para el mismo caso o sin caso; para una `AddPunch` (sin `TargetPunchId`, fuera de `UQ_PunchCorrection_OpenPerPunch`, y `AcceptCorrection.cs` no vuelve a simular) compara por tenant, trabajador, `WorkdayDate` efectiva y `ProposedPunchType` con las de otro caso abiertas (por su clave propuesta) o aplicadas y vigentes (por el valor vigente, RN-162, del marcaje de su `CreatedPunchId`: no `Invalidated`, mismo tipo y misma jornada efectiva vigentes; revisión `5028896044`), y lo mismo hacen (c.1) y (c.2) en Attendance; la parte cambia también `AcceptCorrection.cs` (y la resolución de RN-164) para comprobar al aplicar, bajo `PunchLocks.Worker`, solo si otro caso tiene una `AddPunch` aplicada y vigente con la misma clave (`409 CorrectionAlreadyOpen`; la primera aceptación gana; una abierta no bloquea al aplicar, porque dos abiertas, que pueden quedar así si la jornada efectiva cambia por RN-005, se bloquearían para siempre; revisiones `5028812349` y `5028861055`: resolución del dueño de `PA-028-49`, comentario `7983007337`, con el turno partido: otro intervalo legítimo demostrado por la secuencia vigente no bloquea y, sin evidencia, la propuesta se admite en revisión explícita de RH; el cálculo de la evidencia y la forma de la revisión son `SUPUESTO` de forma) (revisión `5026399234`; quinta resolución del dueño, `PA-028-48`). Pruebas: unitarias del puerto (otro caso → rechazo guardado, mismo caso o sin caso → reemplazo) y de integración del intercalado de TST-070. `SUPUESTO` de la revisión de #496: el fin del recorrido es la columna nula `ReferenceScanCompletedAtUtc` de `att.TimesheetObjectionCase` (migración _expand_ de esta parte, de nulo a un valor una sola vez). Como el generador no sabe imponer eso, la parte extiende `db/security/table-classes.json`, `TableRule` (`src/Hosts/Jornada.DbMigrator/TableClassification.cs`) y `PermissionScriptBuilder` con `setOnceColumns` por tabla: la columna conserva su `GRANT UPDATE` y el *trigger* de `ContentImmutable` une `deleted` e `inserted` por la llave y lanza `THROW` si `d.Col IS NOT NULL` y el valor cambia, también a nulo; el comando además solo la fija si es nula. Pruebas del generador y del *trigger* junto a las de esquema de `tests/Jornada.IntegrationTests` (no hay proyecto de pruebas de DbMigrator). `SUPUESTO` de la revisión `5026367912`: el motivo de la operación (`ReasonNoteId`) sigue en `att.AttendanceNote`, porque la reconciliación de un pedido que nunca llegó a TimeTracking reenvía el texto antes de que exista la nota `CorrectionReason` de la corrección; la parte agrega el `Kind` `OperationReason` y amplía `CK_AttendanceNote_Kind` (`AttendanceVocabulary.AttendanceNoteKinds`, hoy solo `CaseResolution`), junto con los cambios de `CK_AttendanceEvent_Note` y `setOnceColumns`, y `AttendanceAccess.Record` entrega su texto al titular como `TimeTrackingAccess` entrega `CorrectionReason`, también con la operación `Pending` o `Rejected`, y solo lo retiene (`textWithheld`) una restricción justificada con motivo auditable (quinta resolución del dueño, `PA-028-47`), con pruebas del `CHECK`, de la supresión y del acceso. La columna que llenan el recorrido y el de recuperación; no es un `att.AttendanceEvent`, cuyos `CHECK` de 28f-1b-1 exigen `ActorKind = 'User'`, `ActorUserId` y una transición del caso, así que la regla de que solo RH actúa (D14) no cambia. El job escribe también, de forma idempotente y antes de recorrer, un vínculo `PriorCase` por cada caso de una versión anterior del mismo trabajador y la misma semana, porque 28e abre el caso sin ellos; ese es el único criterio de las candidatas, la propagación y `/resolve` (punto 7.1).
> 7. **28g — web** (D60, D63: sin la app), en dos PR: **28g-1** UX-024 del trabajador en `/mi/semana/{id}` y su lista (días, versión, plazo, "Estoy de acuerdo", "Objetar" con al menos un día, el aviso de una versión nueva, "Sin registro" en un día sin marcajes), con axe a 360 y 1280 px; **28g-2** la vista de RH y jefes: el avance de conformidad y la bandeja de casos de objeción.
> 8. **28h — notificaciones con BLK-F1-021:** N-24 (resumen listo y recordatorio antes de vencer) y N-35 (caso de objeción a RH del alcance) como consumidores de los eventos de 28d y 28e, sin datos personales en push ni correo (D26). **[docs]** el recordatorio no tiene evento en 07 §5.2 ni clave de cuándo se envía (pregunta 6).
> 9. **28i — el porcentaje de RF-REP-010 con BLK-F1-032:** las columnas `AckStatus`, `AckVersion`, `AckGeneratedAtUtc`, `AckRespondedAtUtc` y `ObjectedDays` de `rep.WeeklyEmployeeFact` y MET-046 (`%Confirmados`, `%Objetados`, `%SinRespuesta`, `%ConfirmadoAlguna`, `DíasObjetados`) con las mismas reglas que `TimesheetConformity`. **[espera BLK-F1-032]** (`rep.WeeklyEmployeeFact` aún no existe).
> 10. **28j — cierre:** TST-070 y TST-084 de integración, RF-COR-009 CA1 y CA2 (adaptado a D29) de punta a punta, TST-091 en la parte de MET-046, registro en `tools/gates/implemented-rf.txt` solo de lo cubierto por completo y los cambios a docs consolidados.
>
> **Fuera del bloque:** la variante móvil de UX-024, que va en paralelo con la app (BLK-F1-011, D60) y no la espera nadie; las preferencias y la desconexión (BLK-F2-007); horas extra, ausencias, retardos y salidas anticipadas en el contenido (BLK-F2-004, BLK-F2-005 y BLK-F2-010, que lo agregan con una forma nueva, §1).

## 1. Núcleo puro (parte 28a)

Todo es código puro dentro del módulo Attendance, `internal` y en `Domain/Timesheets`: sin EF, sin ASP.NET, sin reloj ni logs. Cada número sale de un argumento (la clave de la empresa o el parámetro legal que el llamador lee), nunca de una constante. Nada lo usa todavía; 28b, 28d, 28e y 28f lo conectan.

**Tamaño:** cerca de 2 500 líneas (unas 610 de código, 580 de comentarios de documentación, 1 190 de pruebas y 150 de esta nota), por encima de la guía de ~1 500 por parte: el encargo de la parte pone el núcleo completo en un PR para que 28b a 28f partan de reglas ya probadas. Si la revisión lo prefiere, se separa con cambios mínimos en **28a-1** (semana, emisión, plazo, máquina y conteos) y **28a-2** (contenido, forma canónica, versiones y caso de objeción, que lee las decisiones de la máquina).

| Qué | Dónde | Cómo |
|---|---|---|
| Semana laboral y su cierre | `TimesheetWeek.cs` | RN-006: `WeekStart(d) = d − ((weekday(d) − week_start_day) mod 7)`, con `L.week_start_day` como argumento (lunes por defecto en 01); siete fechas, `Contains`. `Close(zone)` es el inicio del día siguiente a la última fecha en la zona de referencia del trabajador: el "domingo 23:59" de TST-084 es el último minuto dentro de la semana. Una semana de Tijuana que cruza el cambio de horario dura 167 o 169 horas y cierra igual a medianoche. |
| Cuándo se emite y para quién | `TimesheetIssuing.cs` | `TimesheetSettings` con las tres claves (rechaza una espera negativa o un plazo sin días). `IssueAt` = cierre + `summary_delay_hours` (horas transcurridas). `Decide` en este orden: `Disabled` (D21), `NoEmployment` (ninguna fecha con relación laboral), `Exempt` (toda fecha con relación tiene exención total, RN-241), `NotYet` y `Issue`; recibe las siete fechas exactas, porque una fecha omitida se leería como sin relación. `GeneratedInTime` dice si un resumen se generó dentro de la ventana de D37 tras el cierre, con la ventana como argumento (pregunta 1). Uno tardío se emite igual. |
| Plazo para responder | `TimesheetDeadline.cs` | `ResponseDue` = fin del último de los `summary_response_days` días naturales contados desde la fecha local de la entrega, menos 1 ms (`datetime2(3)`), como `CorrectionDeadline` de BLK-F1-019 para las mismas palabras de RN-163; `ExpiresAt` = el milisegundo siguiente; `IsOpen` hasta `ResponseDue` incluido. |
| Contenido de la semana | `TimesheetContent.cs` | Lo que el trabajador ve por día (RF-COR-009): jornadas con su ordinal, tipo de día, festivo, marcajes vigentes (id, tipo, instante, estado y si la hora es estimada), minutos programados, efectivos, provisionales y en disputa, banderas e incidencias; correcciones con su estado (`CorrectionStatusCode` de `TimeTracking.Contracts`). Valida siete fechas una vez, ordinales distintos desde 1, minutos no negativos, códigos no vacíos, banderas sin repetir, cada marcaje y cada corrección una vez en la semana y estados de corrección de RN-187. |
| Documento canónico y hash | `TimesheetCanonical.cs` | `Week` (la semana sola: `v`, `employeeId`, `weekStart`, `days`) y `Document` (la semana más `version` y `chainHead` = `{seq, entryHash}` o `null`); `WeekOf` recupera la semana de un `ContentJson` guardado; `Sha256` con `ICanonicalJson` de Integrity (la JCS de `jornada-verify`, la forma de `jornada-ledger/v1`, que no se toca). Ids en UUID, fechas `2027-01-11`, instantes `2027-01-11T15:00:00.000Z` y hashes en base64url sin relleno, como las correcciones. Marcajes ordenados por instante e id, correcciones por id, banderas e incidencias en orden ordinal: el mismo contenido siempre da el mismo hash. |
| Versiones | `TimesheetVersions.cs` | `Plan(latest, weekSha256)`: sin versión → `First` (1); el mismo contenido de la semana → `Unchanged` aunque la cabeza de la cadena se haya movido; otro contenido → `Next` (número siguiente) y la última queda `Superseded`, tenga la respuesta que tenga. Rechaza una última versión ya reemplazada o mal formada. |
| Máquina de RN-188 | `TimesheetMachine.cs` | Estados `Pending`, `Acknowledged`, `Objected`, `NoResponse` y `Superseded`; las filas de RN-188 como datos (`Transitions`). `Acknowledge` y `Object` solo para el trabajador del resumen, una vez por versión, dentro del plazo y sobre el hash que vio: otro actor → `Forbidden`; versión reemplazada u otro hash → `ContentMismatch` (07 `409`); ya respondida o fuera de plazo → `InvalidStateTransition` (07 `422`). `Object` deja cada fecha una vez y en orden, rechaza la objeción sin fechas o con una fecha de otra semana. `Expire` deja `NoResponse` desde `ExpiresAt` y nunca `Acknowledged`; `Supersede` desde cualquier estado salvo el propio. |
| Caso de objeción | `TimesheetObjectionCases.cs` | `Open` desde una objeción permitida (`Open` con sus fechas); `Assign` y `Resolve` solo para RH que no sea el trabajador (`Forbidden`, `ConflictOfInterest`); `Open` → `InProgress` → `Resolved`. Cierra con `CorrectionsResolved` si todas las correcciones ligadas son finales (`Accepted`, `EmployerResolved` o `Withdrawn`) y al menos una cambió el registro, o con `NoChangeNeeded` y explicación si ninguna lo cambió. |
| Conteos de MET-046 | `TimesheetConformity.cs` | Por la última versión de cada trabajador y semana: emitidos, pendientes, confirmados, objetados, sin respuesta (un `Pending` vencido cuenta como sin respuesta aunque el job no haya corrido), `%ConfirmadoAlguna` y `DíasObjetados`; `Closed` es el denominador `G`. Sin redondeos: los porcentajes los calcula quien muestra. |
| Referencia nueva | `Jornada.Modules.Attendance.csproj` | `Integrity.Contracts`, del que Attendance solo usa el espacio `Ledger` (`ICanonicalJson`, `ChainCut`): la tabla de 05 §3.4 ya le da ese puerto (`ContractWhitelist`: `Port("Attendance", "Integrity", Ledger)`), y 28d y 28e lo necesitan para `IIntegrityLedger`. Cambian, mecánicamente, los _lockfiles_ de los proyectos que referencian Attendance. Sin paquetes nuevos. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La semana cierra en la zona de referencia del trabajador (RN-002) de la última fecha de la semana**, que el llamador da: la del centro de trabajo mientras no haya viajes. El día en que empieza la semana es el parámetro legal `L.week_start_day`.
- `SUPUESTO:` **Las tres claves son las vigentes para el trabajador en la última fecha de la semana.** Un cambio posterior no alcanza esa semana, y sus versiones posteriores se emiten aunque el resumen se haya apagado después (RN-169: "cualquier cambio posterior … emite una versión nueva").
- `SUPUESTO:` **Una semana con al menos una fecha de relación laboral sin exención total tiene resumen, con sus siete fechas** (alta, baja o exención a media semana; 04 §2.3 `IsPartialEmployment`). Una exención parcial no lo impide.
- `SUPUESTO:` **El resumen se emite al cumplirse `summary_delay_hours` después del cierre y nunca se salta uno tardío**: el trabajador conserva el plazo completo desde la entrega. Que se generó a tiempo lo dice `GeneratedInTime` con la ventana de D37 como argumento (pregunta 1).
- `SUPUESTO:` **"5 días naturales desde la entrega" corre hasta el fin del último de esos días en la zona del trabajador**, como las correcciones (RN-163, `CorrectionDeadline`) y como 09 lo muestra (N-24 y UX-024: entregado el lunes 9, "Tienes hasta el sáb 14/11"). Hasta que exista la desconexión de BLK-F2-007, la entrega es el instante de la generación y el plazo no se extiende (pregunta 9).
- `SUPUESTO:` **El hash liga el contenido a su versión y a la cabeza de la cadena del trabajador al generar** (05 §5.5: una cadena por trabajador, así que una cabeza; `"chainHead": null` si aún no tiene cadena). La entrada `TimesheetAcknowledged` con ese hash liga la respuesta a ambos (NRM-016).
- `SUPUESTO:` **Lo que decide una versión nueva es el contenido de la semana solo** (`TimesheetCanonical.Week`): la cabeza se mueve con cualquier hecho del trabajador, de esta semana o de otra.
- `SUPUESTO:` **La forma del documento (`v` = 1) queda fija cuando se emita el primer resumen** (28d). Lo que aún no se calcula (horas extra clasificadas, ausencias, retardos y salidas anticipadas, bloques de F2) no aparece, en lugar de escribirse como cero: un cero diría "sin horas extra" cuando nadie las midió. El bloque que las calcule agrega una forma nueva, y cada versión emitida conserva la suya.
- `SUPUESTO:` **Nadie responde por el trabajador**: RN-188 da las respuestas al "Trabajador" y el vencimiento al "Sistema"; el resumen no tiene canal en papel como el convenio (RN-189).
- `SUPUESTO:` **Una respuesta después del plazo es `InvalidStateTransition` aunque `TimesheetDeadlineJob` no haya escrito el `NoResponse`**: decide el plazo, no la hora del job. Una respuesta a una versión reemplazada es `ContentMismatch`, tenga lo que tenga.
- `SUPUESTO:` **La versión nueva se entrega con su plazo completo**, aunque la anterior estuviera respondida o vencida; la respuesta anterior queda como evidencia y el caso abierto de una versión reemplazada sigue abierto hasta que RH lo resuelva.
- `SUPUESTO:` **Un caso por versión objetada** (04 MET-046 "uno por resumen objetado"; 09 N-35 "un caso por resumen"): las fechas de una objeción se acumulan en su caso, cada una una vez y en orden, y un caso no gana fechas después de abrirse (pregunta 4).
- `SUPUESTO:` **RH toma el caso antes de cerrarlo** (`Open` → `InProgress` → `Resolved`, RN-188) y puede tomarlo otra vez para reasignarlo. Una corrección ligada `Rejected` o `NoResponse` todavía espera a RH (RN-164: resolver, retirar o volver a proponer) y el caso no se cierra sobre ella (pregunta 7).
- `SUPUESTO:` **MET-046 cuenta un `Pending` vencido como sin respuesta**, nunca como confirmado ni pendiente; `DíasObjetados` suma solo las últimas versiones objetadas.
- **Las pruebas usan su propio `FakeClock`** (NodaTime no trae `NodaTime.Testing` en el repositorio y no se agrega un paquete) y la JCS de `jornada-verify` como `ICanonicalJson`, la misma implementación que Integrity registra.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-006, D37 (cierre en la zona del trabajador; TST-084 con Tijuana y Cancún) | `TimesheetWeek` | `TimesheetWeekTests` (14), con los cambios de horario de Tijuana de marzo y noviembre de 2027 |
| RN-169, D21, D37 (emisión tras el cierre; apagado; sin relación); RN-241 (exentos) | `TimesheetIssuing` | `TimesheetIssuingTests` (19) |
| RN-169, D37 (5 días naturales desde la entrega); 09 N-24 | `TimesheetDeadline` | `TimesheetDeadlineTests` (12) |
| RN-169, NRM-016 (hash canónico ligado a la cabeza de la cadena) | `TimesheetContent`, `TimesheetCanonical` | `TimesheetCanonicalTests` (10) |
| RN-169, RN-188 (versión nueva ante un cambio; la respuesta anterior queda) | `TimesheetVersions` | `TimesheetVersionsTests` (9) |
| RN-188, D14 (sin aceptación tácita), 07 `409` y `422` | `TimesheetMachine` | `TimesheetMachineTests` (18) |
| D29, RN-188 (un caso con los días objetados; se resuelve con correcciones) | `TimesheetObjectionCases` | `TimesheetObjectionCasesTests` (27) |
| 04 MET-046 (con su ejemplo: 340 = 290 / 12 / 38) | `TimesheetConformity` | `TimesheetConformityTests` (5) |

Ninguna prueba lleva el nombre de un CA ni un `[Trait("TST", …)]`: RF-COR-009, NRM-016, RN-169, RN-188, TST-070, TST-084 y TST-091 se acreditan al probarlos de punta a punta (28j), y esta parte no agrega nada a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`. La línea `Future` del inventario sigue igual hasta 28b.

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 8 clases nuevas en `Timesheets/` con 114 casos, todos verdes (`TimesheetWeekTests` 14, `TimesheetIssuingTests` 19, `TimesheetDeadlineTests` 12, `TimesheetCanonicalTests` 10, `TimesheetVersionsTests` 9, `TimesheetMachineTests` 18, `TimesheetObjectionCasesTests` 27, `TimesheetConformityTests` 5); el proyecto completo, 600 (486 antes).
- Bordes: zonas de Ciudad de México, Tijuana y Cancún; semanas de Tijuana de 167 y 169 horas; una semana que empieza en domingo y cuya espera cruza el fin del horario de verano; semanas que cruzan mes y año; la emisión en el último milisegundo antes y en el instante de las 24 h; la entrega de madrugada en UTC que localmente es el día anterior; el vencimiento en el último milisegundo y en el siguiente; plazos que cruzan los dos cambios de horario; una versión nueva tras una respuesta con su propio plazo; objeciones con fechas repetidas y fuera de la semana; exentos totales y parciales; la forma JCS completa de una semana vacía.
- `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42, verdes (cambian el `.csproj` de Attendance y ocho _lockfiles_).

### Mutaciones manuales

Doce, cada una aplicada sola, compilada, probada contra las 113 de `Timesheets/` y revertida:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | El vencimiento deja `Acknowledged` (aceptación tácita) | fila `Expire` de `TimesheetMachine.Transitions` | 3 |
| 2 | Se emite una hora después de las 24 h (`delayHours + 1`) | `TimesheetIssuing.IssueAt` | 7 |
| 3 | Plazo de 4 días naturales en vez de 5 | `TimesheetDeadline.ResponseDue` | 13 |
| 4 | Las fechas repetidas de una objeción no se dejan una vez (sin `Distinct`) | `TimesheetMachine.Object` | 2 |
| 5 | Una exención parcial deja sin resumen (`All` → `Any`) | `TimesheetIssuing.Decide` | 1 |
| 6 | Sin versión nueva tras una respuesta | `TimesheetVersions.Plan` | 4 |
| 7 | Un `Pending` vencido cuenta como pendiente | `TimesheetConformity.Of` | 1 |
| 8 | Se admite una respuesta fuera de plazo | `TimesheetMachine` (rechazo de respuestas) | 2 |
| 9 | El hash no se liga a la cabeza de la cadena | `TimesheetCanonical.Document` | 2 |
| 10 | La semana cierra un día antes | `TimesheetWeek.Close` | 16 |
| 11 | El caso se cierra con correcciones abiertas | `TimesheetObjectionCases.Resolve` | 5 |
| 12 | El sistema responde por el trabajador | `TimesheetMachine` (rechazo de respuestas) | 2 |

Tras la revisión de #468 (MINOR: la prueba de "cada hecho cambia el hash" no variaba los minutos programados y provisionales, el tipo de fecha, el ordinal ni el tipo del marcaje, y no había vector dorado de una jornada con marcajes), `Each_fact_of_the_week_changes_the_hash_of_the_content` varía también esos cinco miembros y `The_form_of_a_day_with_a_workday_and_its_punches_is_fixed_member_by_member` fija la JCS de un día con una jornada, dos marcajes (uno estimado y en revisión), sus códigos y una corrección. Seis mutaciones más de `TimesheetCanonical.WorkdayNode`, cada una sola contra `TimesheetCanonicalTests` (10) y revertida:

| # | Mutación | Fallan |
|---|---|---|
| 13 | Sin `provisionalMinutes` | 2 |
| 14 | Sin el `type` del marcaje | 2 |
| 15 | `DisputedMinutes` escrito en `provisionalMinutes` | 2 |
| 16 | Sin `scheduledMinutes` | 2 |
| 17 | Sin `dayKind` | 2 |
| 18 | Sin `ordinal` | 2 |

Tras la segunda revisión de #468 (MINOR: ninguna prueba cubría el desempate por `punchId` de dos marcajes con el mismo `OccurredAt`), la prueba de "mismo contenido en otro orden" lleva dos `BreakEnd` del mismo instante en orden invertido, y el vector dorado un `BreakStart` a la misma hora que el `ClockIn`, con su orden por `punchId` fijado:

| # | Mutación | Fallan |
|---|---|---|
| 19 | Sin el desempate por `punchId` (`ThenBy`) en `TimesheetCanonical.WorkdayNode` | 2 |

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode` y `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 600, 241 y 42 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 18 archivos `.cs` nuevos: sin cambios.
- `openapi/v1.json`: sin cambios (la parte no tiene endpoints).
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py` y `check_conventional_commits.py`: ver el cuerpo del PR.
- Sin pruebas de integración: la parte no toca SQL.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **03 §12.3 y RN-169 / 05 §9.2:** separar la espera (`summary_delay_hours`) de la ventana de D37, o bajar la espera por defecto para que el job tenga margen dentro de las 24 h (pregunta 1); alinear el ejemplo de N-24 en 09 con el valor que se elija.
- **06 ENT-Timesheet:** `ResponseDueAtUtc` = fin del último día natural en la zona del trabajador (como RN-163), no `DeliveredAtUtc` + 120 h; `ChainHeadsJson` guarda una cabeza (`{seq, entryHash}` o `null`) (preguntas 8 y 11).
- **06 ENT-TimesheetObjectionCase:** enumerar `ResolutionCode` (`CorrectionsResolved`, `NoChangeNeeded`) y decir que una corrección `Rejected` o `NoResponse` impide cerrar (pregunta 7).
- **07 API-Timesheets:** el catálogo de `reasonCode` de una objeción (pregunta 5); **07 §5.2:** el evento del recordatorio de N-24 (pregunta 6).
- **04 MET-046:** un `Pending` vencido cuenta como sin respuesta aunque el job no haya corrido.
- **05 §3.4:** cómo se ligan las correcciones al caso sin que TimeTracking lea Attendance (pregunta 10).

### Rollback

Revertir el PR. Es código puro sin esquema, endpoints, jobs ni paquetes nuevos, y nada lo usa todavía; la referencia a `Integrity.Contracts` y los _lockfiles_ se revierten con él.

## 2. Esquema (parte 28b)

Las tres tablas de 06 en `att`, con sus `CHECK` escritos desde los tipos y las filas del núcleo de 28a, sus clases de tabla, RLS, el filtro de EF y la migración _expand_. Quedan vacías: nada las escribe hasta 28d-1 (la versión), 28d-2 (el `NoResponse`) y 28e (la respuesta y el caso). No hay jobs, endpoints, handlers ARCO (28c), eventos ni permisos nuevos.

**Tamaño:** contra `main` (`66bed52d`), 1 404 líneas agregadas sin la migración generada: 497 de código C#, 23 de `db/security/table-classes.json`, 742 de pruebas y 142 de esta nota (12 borradas: 4 de código y 8 de esta nota). Aparte, 1 263 generadas por `dotnet ef` (la migración, con su resumen escrito a mano, 181; su _Designer_, 764; y el _snapshot_, 318).

| Qué | Dónde | Cómo |
|---|---|---|
| Vocabularios | `Persistence/AttendanceVocabulary.cs` | Los nombres exactos de `TimesheetStatus`, `TimesheetResponse`, `TimesheetObjectionCaseStatus` y `TimesheetCaseResolution` de 28a (`Enum.GetNames`), los dos `ActorKind` (`User`, `System`) y las longitudes de 06 (vc(16) y vc(32)). |
| Sus `CHECK` | `Persistence/TimesheetChecks.cs` | Escritos desde 28a: `AnswerRows` son las filas de `TimesheetMachine.Transitions` con respuesta, por tipo de actor (el trabajador `Acknowledged` y `Objected`, el sistema solo `NoResponse`); `Superseded` y `Objection` salen de las filas de `Supersede` y `Object`. Como `RequestChecks`, cada `CHECK` de una regla deja pasar lo que está fuera de su vocabulario, y así lo rechaza el del vocabulario: cada uno rechaza justo lo que rompe su propia regla. |
| `att.Timesheet` | `Persistence/TimesheetRecord.cs`, `AttendanceDbContext.ConfigureTimesheet`, migración `TimesheetsAndAnswers` | Las columnas de 06 con `[C]` y `RowVersion`; `Status` `varchar` con colación binaria. PK `Id` no agrupada; `UQ_Timesheet_TenantId_EmployeeId_WeekStart_Version` (la de 06) agrupada, el tenant primero (06 §1.4); `UQ_Timesheet_TenantId_Id`, la llave a la que apuntan la respuesta y el caso con su tenant; `IX_Timesheet_TenantId_ResponseDueAtUtc` `INCLUDE (EmployeeId)` filtrado a `[Status] = 'Pending'`, el de 06 para `TimesheetDeadlineJob`. `CHECK`: `_Status`; `_Version` (desde 1, `TimesheetVersions`); `_ContentJson` (`ISNULL(DATALENGTH(DECOMPRESS(ContentJson)), 0) > 0` y `HASHBYTES('SHA2_256', DECOMPRESS(ContentJson)) = ContentSha256`: lo que se guarda es lo que se hasheó); `_ChainHeadsJson` (`ISJSON(…, OBJECT)`: un objeto, `{}` sin cadena, `PA-028-14`); `_Times` (entrega no antes de la generación y plazo después de la entrega, `TimesheetDeadline`); `_Superseded` (`Superseded` si y solo si nombra otra versión, nunca a sí misma). EF declara `TR_Timesheet_ContentImmutable`. |
| `att.TimesheetAcknowledgement` | `TimesheetAcknowledgementRecord.cs`, `ConfigureTimesheetAcknowledgement` | Las columnas de 06 con el bloque `[E]`, sin valor por defecto en `RecordedAtUtc`. PK no agrupada; `UQ_TimesheetAcknowledgement_TenantId_TimesheetId` agrupada y única: una respuesta por versión (RN-188). `FK_TimesheetAcknowledgement_Timesheet` de `(TenantId, TimesheetId)` a `UQ_Timesheet_TenantId_Id` (`NO ACTION`). `CHECK`: `_Response`, `_ActorKind`; `_Actor` (el sistema solo `NoResponse`, sin usuario; el trabajador `Acknowledged` u `Objected` con su usuario; nunca "en nombre de", D14); `_Objection` (solo una objeción trae fechas, y siempre las trae); `_ObjectedDatesJson` (un arreglo JSON con al menos un elemento); `_LedgerSeq` (desde 1). EF declara `TR_TimesheetAcknowledgement_AppendOnly`. |
| `att.TimesheetObjectionCase` | `TimesheetObjectionCaseRecord.cs`, `ConfigureTimesheetObjectionCase` | Las columnas de 06 con `[C]` y `RowVersion`. `UQ_TimesheetObjectionCase_TenantId_TimesheetId` agrupada y única: un caso por versión objetada (06 `\|\|--o\|`, D29). `FK_TimesheetObjectionCase_Timesheet` como la de la respuesta. `CHECK`: `_Status`; `_ResolutionCode` (nulo o un valor de `TimesheetCaseResolution`); `_Resolution` (`Resolved` si y solo si tiene `ResolvedAtUtc` y `ResolutionCode`); `_Assigned` (`Open` sin nadie, `InProgress` y `Resolved` con quien lo tomó: `TimesheetObjectionCases` solo cierra desde `InProgress`); `_ObjectedDatesJson` (como el de la respuesta). EF declara `TR_TimesheetObjectionCase_ContentImmutable`. |
| Clases de tabla | `db/security/table-classes.json`, `TestDatabase.Classification` | `att.TimesheetAcknowledgement` `AppendOnly` (06 §5.1): `SELECT, INSERT`, `DENY UPDATE, DELETE` y el trigger `INSTEAD OF`. `att.Timesheet` y `att.TimesheetObjectionCase` `ContentImmutable` (`SUPUESTO` abajo): `SELECT, INSERT`, `UPDATE` solo de `Status`, `SupersededById` (la versión) o de `Status`, `AssignedToUserId`, `ResolvedAtUtc`, `ResolutionCode` (el caso), más `UpdatedAtUtc` y `UpdatedByUserId`, sin `DELETE`, y el trigger `AFTER UPDATE` que detiene incluso al dueño. |
| RLS y EF | `TenantDbContext`, `db/security/010_rls.sql` | Las tres tienen `TenantId`: entran por introspección en `Security.TenantIsolation` (filtro y los tres predicados de bloqueo con `SESSION_CONTEXT`), y el gate del migrador falla si una queda fuera. Los tres registros son `ITenantOwned`, así que llevan el filtro de EF. Nada usa `IgnoreQueryFilters`. |
| Inventario (D56) | `Compliance/Retention/PersonalDataInventory.cs` | La línea `Future` (`StorePending`) pasa a `HandlerPending` con `pendingIn = BLK-F1-028` (`SUPUESTO` abajo): el gate de D56 no admite `StorePending` de una tabla que ya existe. |
| Migración | `Persistence/Migrations/20261219025423_TimesheetsAndAnswers.cs` | Generada con `dotnet ef migrations add TimesheetsAndAnswers --project src/Modules/Attendance/Jornada.Modules.Attendance --startup-project tests/Jornada.IntegrationTests --context AttendanceDbContext --output-dir Persistence/Migrations` y hecha `internal`, como las demás. Solo `CreateTable` y `CreateIndex` (_expand_): el código N-1 no conoce las tablas. |

**Contra 06 y 28a.** Las columnas, los valores de `Status`, `Response` y `ResolutionCode`, la UQ y el índice filtrado son los de 06. Las diferencias:

- La clase de `att.Timesheet` y `att.TimesheetObjectionCase`: 06 §5.1 deja "att.* restantes" en `Projection`; aquí son `ContentImmutable` (`SUPUESTO` abajo, `PA-028-13`).
- Una respuesta por versión: el diagrama de 06 §2.4 pone `Timesheet ||--o{ TimesheetAcknowledgement` (cero o más), y 28a responde una sola vez por versión (RN-188). La UQ cabe en "cero o más", pero es más estricta (`PA-028-16`).
- 06 no da columna para la explicación de un caso cerrado como `NoChangeNeeded`, que 28a exige (`Resolve(…, explained)`) (`PA-028-15`).
- `ChainHeadsJson` es `json` sin `?` en 06 y `ISJSON` no acepta un `null` suelto, mientras el documento de 28a lleva `"chainHead": null` para quien aún no tiene cadena (`PA-028-14`, resuelta por el dueño el 19-dic-2026: un objeto, o `{}` sin cadena).
- 06 no dice los valores de `ActorKind` del bloque `[E]` para esta tabla: aquí solo `User` y `System` (el `SUPUESTO` de 28a: nadie responde por el trabajador).

Ninguna es una contradicción que bloquee: o 06 está incompleto o la regla de 28a ya revisada es más estricta. No se cambió 06; las propuestas están abajo.

**Revisión de #491.** Los dos MINOR se corrigieron en este PR, antes de fusionar, porque después la migración ya no se edita: cambiar un `CHECK` sería otra migración.

- **Un gzip de nada pasaba `CK_Timesheet_ContentJson`.** El `CHECK` medía los bytes guardados, y un gzip de nada con su encabezado mide 20 bytes, se descomprime a `0x` y su hash es el de nada. Ahora mide lo que devuelve `DECOMPRESS`.
  - El revisor propuso probar con `COMPRESS(0x)`, pero en SQL Server 2022 eso da `0x`, igual que un `GZipStream` de .NET, y el `CHECK` anterior ya lo rechazaba.
  - La prueba usa los 20 bytes literales; con el `CHECK` anterior queda en rojo (mutación 33).
- **Una objeción con `[]` pasaba los dos `_ObjectedDatesJson`.** Ahora los dos exigen un arreglo JSON con al menos un elemento. Las filas `[]` y un objeto en lugar de un arreglo se rechazan con 547 en la respuesta y en el caso (mutaciones 35 y 36).
  - La prueba del trigger del caso cambia a otra fecha: `[]` ya lo rechaza el `CHECK` antes que el trigger.

**Resolución del dueño del 19-dic-2026** (comentario en #491, para 28b y las partes siguientes). Lo que cambia en este PR:

- **`ChainHeadsJson` es un objeto** (`PA-028-8` y `PA-028-14`): una cabeza por trabajador, `{"seq":…,"entryHash":"…"}`, o `{}` sin cadena. `CK_Timesheet_ChainHeadsJson` pasa de `ISJSON` a `ISJSON(…, OBJECT)`, que SQL Server 2022 ya tiene (el mismo que usa `_ObjectedDatesJson` con `ARRAY`). La prueba inserta `{}` y ya no un arreglo, y rechaza con 547 un arreglo vacío, una cabeza dentro de un arreglo y un número (mutación 37). La forma y los tipos de la cabeza los validan el escritor y el lector de 28d-1, que rechazan un estado inválido sin convertirlo en "sin cadena".
- **Clases confirmadas** (`PA-028-13` y `PA-028-16`): `ContentImmutable` para la versión y el caso, con su lista explícita de columnas mutables, y `AppendOnly` para la respuesta; cero o una respuesta definitiva por versión, `NoResponse` incluida, con la UQ por tenant y versión. No cambia código.

Lo demás (`PA-028-1`, `-4`, `-10` y `-15`) es de 28d-1 a 28f y queda en las preguntas abiertas, con la resolución. La alineación de 06 (§2.4, §5.1, ENT-Timesheet) y de RN-169 va en un PR normativo aparte, no en este PR de código.

### Decisiones y `SUPUESTO:` de la parte

- **`att.Timesheet` y `att.TimesheetObjectionCase` son `ContentImmutable`** (confirmado por el dueño el 19-dic-2026, `PA-028-13`), la clase más estricta que les cabe, aunque 06 §5.1 deja "att.* restantes" en `Projection`. Una versión es evidencia de lo que el trabajador vio (RN-169: un cambio emite otra versión, nunca la edita), y un caso no gana fechas después de abrirse (`SUPUESTO` de §1). Una `Projection` se reconstruye y se borra; estas no. Es el mismo criterio de `rep.ExportJob` (BLK-F1-029) e `integ.ChainHead`. Lo que cambia: el estado, `SupersededById` y las columnas de la actualización; en el caso, también quién lo tomó, cuándo y cómo cerró.
- `SUPUESTO:` **`ContentJson` es el `COMPRESS` de los bytes exactos que se hashearon** (UTF-8 de la JCS de `TimesheetCanonical.Document`), y `CK_Timesheet_ContentJson` lo comprueba al insertar. Así 28d-1 no puede guardar un contenido distinto del que firma, y `WeekOf` lee lo mismo que se hasheó. Unos bytes que no son un `COMPRESS` fallan en `DECOMPRESS` (9826). Un contenido vacío lo rechaza el `CHECK` por el largo de lo que devuelve `DECOMPRESS`, no por el de lo guardado: `COMPRESS(0x)` y un `GZipStream` de nada dan `0x`, pero un gzip de nada con su encabezado (20 bytes, como lo escriben otros) mide más que 0, se descomprime a `0x` y su hash es el de nada. El `ISNULL` evita que un nulo deje pasar la fila como desconocida. La prueba de EF comprime con `GZipStream` de .NET y SQL Server lo descomprime, así que 28d-1 puede hacerlo de cualquiera de los dos lados. El costo del `CHECK` es solo al insertar: el contenido no se actualiza nunca.
- `SUPUESTO:` **La base no exige una sola versión vigente por semana ni que la respuesta y el caso repitan el trabajador, la semana y el hash de su versión.** Lo hace quien escribe (28d-1 con `TimesheetVersions`, 28e con `TimesheetMachine`, que rechaza otro hash con `ContentMismatch`). La llave foránea sí lleva el tenant.
- `SUPUESTO:` **`SupersededById` no tiene llave foránea.** 06 no la marca, y una llave de la tabla consigo misma obligaría a 28c a suprimir las versiones en orden. El `CHECK` exige que nombre otra versión.
- `SUPUESTO:` **`DeliveredAtUtc` y `ResponseDueAtUtc` no se pueden actualizar.** Hoy la entrega es la generación (`PA-028-9`). Si BLK-F2-007 extiende el plazo por una desconexión (RN-150), agrega la columna a `mutableColumns` en su propio PR.
- **`ChainHeadsJson` es un objeto JSON** (resolución del dueño del 19-dic-2026, `PA-028-8` y `PA-028-14`): una cabeza por trabajador o `{}`. El `CHECK` solo rechaza lo que no es un objeto; la forma `{seq, entryHash}` y sus tipos los valida 28d-1 al escribir y al leer.
- `SUPUESTO:` **`ObjectedDatesJson` es un arreglo JSON con al menos un elemento** (UX-024: se objeta al menos un día), en la respuesta y en el caso. El `CASE` solo busca `$[0]` en un arreglo, así que un texto que no lo es lo rechaza el `CHECK`, nunca un error de `JSON_PATH_EXISTS`, y su `ELSE 0` evita que pase como desconocido. La forma de cada elemento la fija 28e con el cuerpo de 07 (`days[{date, reasonCode, comment, punchId}]`, `PA-028-5`). Un comentario es texto libre, que en una tabla append-only no va en claro (06 §0, ADR-004): va por `NoteId` a la tabla suprimible de notas de `att`, que aún no existe.
- `SUPUESTO:` **El inventario dice `HandlerPending` `BLK-F1-028`, no `28c`.** Un `pendingIn` nombra un bloque o una parte de BLK-F1-033 (`33x`), así que la parte que lo cierra (28c) va en el comentario. 28c tiene que llegar antes que 28d-1 o 28e, las primeras que escriben datos reales (D56).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 06 ENT-Timesheet; RN-169, NRM-016 (lo guardado es lo hasheado); `TimesheetVersions`, `TimesheetDeadline` | `TimesheetChecks`, `ConfigureTimesheet` | `TimesheetSchemaTests.RN_169_…`, `TimesheetChecksTests` |
| 06 ENT-TimesheetAcknowledgement; RN-188, D14 (el sistema solo `NoResponse`; una respuesta por versión) | `TimesheetChecks.AnswerRows`, `ConfigureTimesheetAcknowledgement` | `TimesheetSchemaTests.D14_…`, `TimesheetChecksTests.D14_…` |
| 06 ENT-TimesheetObjectionCase; D29 (un caso; RH lo toma y lo cierra con su código) | `TimesheetChecks`, `ConfigureTimesheetObjectionCase` | `TimesheetSchemaTests.D29_…`, `TimesheetChecksTests.D29_…` |
| 06 §5.1 (clases), SEC-005 | `table-classes.json` | `TimesheetSchemaTests.SEC_005_…` |
| 06 §4 (RLS), SEC-002; 05 §4.3 (filtro de EF) | `010_rls.sql`, `TenantDbContext` | `TimesheetSchemaTests.SEC_002_…` y `EF_Core_…`, `RlsCoverageTests` |
| D56 (inventario) | `PersonalDataInventory` | `PersonalDataInventoryTests`, gate de D56 en `Jornada.Api.Tests` |

Ninguna prueba lleva el nombre de un CA ni un `[Trait("TST", …)]`, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`: esta parte no acredita ningún RF.

### Pruebas

- `tests/Jornada.Modules.Attendance.Tests/Timesheets/TimesheetChecksTests.cs` (6, sin SQL): cada valor cabe en su columna; los vocabularios son los tipos de 28a y cada `CHECK` de vocabulario los lista todos; `D14_…` (el sistema solo `NoResponse`, el trabajador con su usuario y nadie "en nombre de"); `RN_188_…` (`Superseded` nombra a otra versión, solo la objeción trae fechas, y al menos una); `D29_…` (el caso abre sin nadie y no cierra sin que RH lo tome, contra `TimesheetObjectionCases`); y que cada `CHECK` de una regla deja pasar lo que está fuera de su vocabulario. `Jornada.Modules.Attendance.Tests` pasa de 600 a 606.
- `tests/Jornada.IntegrationTests/TimesheetSchemaTests.cs` (6, SQL Server en Testcontainers):
  - `RN_169_…`: `att.Timesheet` acepta una versión en cada estado (`Superseded` con su sucesora), una cabeza `{}` sin cadena y la entrega a la hora de la generación. Rechaza con 547 otros 17 casos: vocabulario, otra caja, versión 0, otro hash, otro contenido, contenido vacío (`0x`, y un gzip de nada con su encabezado), cabezas que no son JSON, un `null` suelto, un arreglo vacío, una cabeza dentro de un arreglo y un número, entrega antes de la generación, plazo igual a la entrega, `Superseded` sin sucesora, `Pending` con sucesora y reemplazada por sí misma. Los bytes sin `COMPRESS` dan 9826 y la misma versión dos veces 2601. `DECOMPRESS` devuelve los bytes hasheados. También fija los nombres de los `CHECK`, los índices (agrupado, únicos y el filtro `([Status]='Pending')`), el trigger, que es el que EF declara, y la clase con sus columnas mutables, igual en el producto y en las pruebas.
  - `D14_…`: `att.TimesheetAcknowledgement` acepta cada fila de `AnswerRows` y una respuesta con nota, dispositivo y compromiso de red. Rechaza con 547 otros 17 casos: el sistema que confirma u objeta, el trabajador que escribe `NoResponse`, el sistema con usuario, el trabajador sin usuario, "en nombre de", `Kiosk`, otra caja, otra respuesta, objeción sin fechas, confirmación con fechas, fechas que no son JSON, objeción con un arreglo vacío o con fechas fuera de un arreglo, `seq` 0, una versión que no existe y una de otro tenant (la llave foránea lleva el tenant). Una segunda respuesta a la misma versión da 2601. Fija `CHECK`, llave foránea, índices, trigger y clase.
  - `D29_…`: `att.TimesheetObjectionCase` acepta el caso abierto, tomado y resuelto con cada código. Rechaza con 547 otros 14 casos: vocabulario, otra caja, abierto con alguien, en curso sin nadie, resuelto sin código, sin cuándo o sin nadie, código antes de resolver, código fuera de 06, fechas que no son JSON, un arreglo vacío o fechas fuera de un arreglo, y versiones que no existen o de otro tenant. Un segundo caso de la misma versión da 2601. Fija `CHECK`, llave foránea, índices, trigger y clase.
  - `SEC_005_…`: `jornada_app_role` y `jornada_worker_role` insertan la versión, la respuesta y el caso; registran la respuesta en la versión, la reemplazan, toman el caso y lo resuelven. Reciben 230 al actualizar cualquier otra columna de la versión (13) o del caso (8), y 229 al borrar una versión o un caso y al actualizar o borrar una respuesta. El dueño de la base recibe 51001 al cambiar el contenido de la versión o las fechas del caso, y 51000 al cambiar o borrar una respuesta.
  - `SEC_002_…`: escribir una versión, una respuesta o un caso de otro tenant da 33504, aun sobre una versión de B. B no ve ni cambia lo de A, y no le escribe una respuesta ni un caso. Sin `SESSION_CONTEXT` no se ve nada.
  - `EF_Core_…`: el filtro de tenant está en las tres consultas. EF escribe una versión comprimida en .NET, su respuesta y su caso, y cambia el estado a través del trigger. Una segunda copia con la versión vieja recibe `DbUpdateConcurrencyException`. Lo leído descomprime a los bytes del hash, y B no lee nada.
- `PersonalDataInventoryTests`: las tres líneas son `TimeRecord … HandlerPending BLK-F1-028`.
- En verde y sin cambios: `AttendanceSchemaTests` (5), `RlsCoverageTests` (9), `AppendOnlyTests` (8), `DatabasePermissionsTests` (2), `MigrationsModelTests` (14), `TenantIsolationTests` (4), `ArcoAccessExportTests` (33) y `RetentionSchemaTests` (8); `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (313, con el gate de D56), `Jornada.ArchitectureTests` (241) y `Jornada.Repo.Tests` (42). `TenantIsolationTests` no crea el esquema `att` (tampoco las tablas de 17b), así que la cobertura de RLS de las tres la dan el gate del migrador, `RlsCoverageTests` y `SEC_002_…`.

### Mutaciones manuales

Continúan la numeración de §1. Cada una aplicada sola, compilada, con su prueba en rojo y revertida:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 20 | Sin `CK_TimesheetAcknowledgement_Actor`: el sistema puede confirmar | migración | 1 (`D14_…`) |
| 21 | Sin `CK_Timesheet_ContentJson`: un contenido que no es el del hash | migración | 1 (`RN_169_…`) |
| 22 | `CK_Timesheet_Superseded` sin `[SupersededById] <> [Id]` | `TimesheetChecks` | 1 de `TimesheetChecksTests` y 1 de `MigrationsModelTests` (el modelo ya no es el de la migración) |
| 23 | `att.TimesheetAcknowledgement` como `Mutable` (sin `DENY` ni trigger) | `TestDatabase.Classification` | 2 (`SEC_005_…`, `D14_…`) |
| 24 | `GRANT UPDATE, DELETE` en vez del `DENY` de las tablas `AppendOnly` (con el trigger) | `PermissionScriptBuilder` | 1 (`SEC_005_…`: 51000 en vez de 229) |
| 25 | Las tres tablas fuera de la política de RLS | `010_rls.sql` | 6: el gate del migrador no crea la base |
| 26 | Lo mismo, y el gate sin mirarlas | `010_rls.sql` y `RlsCoverageReader` | 1 (`SEC_002_…`: A escribe una fila de B) |
| 27 | Sin el filtro de EF de los registros `Timesheet*` | `TenantDbContext` | 1 (`EF_Core_…`) |
| 28 | `UQ_TimesheetAcknowledgement_TenantId_TimesheetId` no única | migración | 1 (`D14_…`) |
| 29 | `UQ_Timesheet_…` sin `Version` | migración | 5 (no caben dos versiones de una semana) |
| 30 | `UQ_TimesheetObjectionCase_TenantId_TimesheetId` no única | migración | 1 (`D29_…`) |
| 31 | `IX_Timesheet_TenantId_ResponseDueAtUtc` sin el filtro | migración | 1 (`RN_169_…`) |
| 32 | La línea del inventario vuelve a `Future` (`StorePending`) | `PersonalDataInventory` | 2 del gate de D56 en `Jornada.Api.Tests` |
| 33 | `CK_Timesheet_ContentJson` mide lo guardado (`DATALENGTH([ContentJson]) > 0`), no lo descomprimido | migración | 1 (`RN_169_…`: el gzip de nada con su encabezado) |
| 34 | `CK_Timesheet_ContentJson` sin `ISNULL` | migración | 1 (`RN_169_…`) |
| 35 | Los dos `_ObjectedDatesJson` solo con `ISJSON`, sin exigir un arreglo con un elemento | migración | 2 (`D14_…`, `D29_…`) |
| 36 | Lo mismo sin el `ELSE 0`: lo que no es un arreglo pasa como desconocido | migración | 2 (`D14_…`, `D29_…`) |
| 37 | `CK_Timesheet_ChainHeadsJson` solo con `ISJSON`, sin `OBJECT` | `TimesheetChecks` y migración | 1 (`RN_169_…`: el arreglo vacío pasa) |

Ninguna mutación sobrevivió.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (606), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (313), `Jornada.ArchitectureTests` (241) y `Jornada.Repo.Tests` (42): todas correctas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"` para `TimesheetSchemaTests` (6), `AttendanceSchemaTests` (5), `RlsCoverageTests` (9), `AppendOnlyTests` (8), `DatabasePermissionsTests` (2), `MigrationsModelTests` (14), `TenantIsolationTests` (4), `ArcoAccessExportTests` (33) y `RetentionSchemaTests` (8): todas correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 14 archivos `.cs` tocados: sin cambios.
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py` y `check_banned_packages.py`: OK. `check_expand_contract.py --base origin/main --head HEAD`: 1 migración revisada, 0 hallazgos. `check_conventional_commits.py` con el título `[BLK-F1-028] Esquema del resumen semanal (28b)`: OK.
- `openapi/v1.json`: sin cambios (la parte no tiene endpoints).

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR. El dueño pidió (19-dic-2026) llevarlas a un PR normativo aparte.

- **06 §5.1:** nombrar `att.Timesheet` y `att.TimesheetObjectionCase` como `ContentImmutable`, con sus columnas mutables, y `att.TimesheetAcknowledgement` como ya está (`PA-028-13`).
- **06 §2.4 (diagrama):** `Timesheet ||--o| TimesheetAcknowledgement`, una respuesta por versión (`PA-028-16`).
- **06 ENT-Timesheet:** `ChainHeadsJson` como objeto `{seq, entryHash}`, o `{}` sin cadena, como resolvió el dueño (`PA-028-14`, con `PA-028-8`); `ContentJson` es el `COMPRESS` de los bytes exactos del hash.
- **06 ENT-TimesheetAcknowledgement:** `ActorKind` `User` o `System`, el sistema solo `NoResponse`, y la forma de `ObjectedDatesJson` con el comentario por `NoteId` (`PA-028-5`).
- **06 ENT-TimesheetObjectionCase:** dónde vive la explicación de `NoChangeNeeded` (`PA-028-15`).

### Rollback

Las tres tablas están vacías y nada en tiempo de ejecución las usa. Si la migración no se aplicó en ningún ambiente, revertir el PR. Si ya se aplicó, no se revierte. El código N-1 no conoce las tablas (_expand_), y quitar la migración, las tres líneas de `db/security/table-classes.json` o la línea `HandlerPending` del inventario hace fallar el gate del migrador (una tabla sin clase) o el de D56 (una línea `Future` de una tabla que existe). Quitarlas de verdad es una migración nueva con `DropTable` (primero `att.TimesheetAcknowledgement` y `att.TimesheetObjectionCase`, por sus llaves foráneas) y la marca `// expand-contract: contract after …`, y después las líneas de clase y de inventario.

## 3. ARCO (parte 28c)

Un `IPersonalDataHandler` por cada tabla de 28b, registrado por Attendance como los de 33i-1d-1, y las tres líneas del inventario en `Handled` (D56). Las tablas siguen vacías: nada las escribe hasta 28d-1 y 28e. No hay migración, jobs, endpoints, eventos ni permisos nuevos.

**Tamaño:** contra `main` con 28b (`97f46c71`), 1 010 líneas agregadas, sin migración: 270 de código, 615 de pruebas y 125 de esta nota (48 borradas: 28 de código, 16 de pruebas y 4 de esta nota, una de ellas la corrección de la fila de `_ContentJson` de §2 que pidió la revisión de #491).

| Qué | Dónde | Cómo |
|---|---|---|
| Base de los almacenes de `att` | `Retention/AttendanceStoreHandler.cs` | Agrega `Dissociation`, un gancho virtual que por defecto devuelve `Of([])`, como hasta ahora. `ExpireAsync` lo usa en la disociación. Los dos handlers de 33i-1d-1 no cambian. |
| Las versiones | `Retention/TimesheetHandlers.cs` (`TimesheetHandler`) | `TimeRecord` `Sql:att.Timesheet`. Lee las versiones del titular por `EmployeeId`, con `AsNoTracking`, por semana y número. La disociación no aplica (`SecurityAndIntegrity`). |
| Las respuestas | `TimesheetAcknowledgementHandler` | `TimeRecord` `Sql:att.TimesheetAcknowledgement`. Lee las respuestas del titular en el orden de su cadena (`LedgerSeq`). La disociación no aplica (`SecurityAndIntegrity`). |
| Los casos | `TimesheetObjectionCaseHandler` | `TimeRecord` `Sql:att.TimesheetObjectionCase`. Lee los casos del titular por semana. La disociación conserva la fila seudónima y no toca nada (`Of([])`). |
| Lo que entrega el acceso | `Retention/AttendanceAccess.cs` | Una versión: 12 campos, con `content`, el texto canónico mostrado completo, y `contentSha256` en hexadecimal. Una respuesta: 10 campos, con el hash respondido, la evidencia del acto (`deviceId`, `ipCommitment`) y `actorKind`. Un caso: 9 campos, con `assigneeWithheld`. Nunca entrega usuarios, el tenant, el titular, ni `RowVersion`. |
| Registro | `AttendanceModule.cs` | `AddScoped<IPersonalDataHandler, …>` de los tres, junto a los dos de 33i-1d-1. |
| Inventario (D56) | `Compliance/Retention/PersonalDataInventory.cs` | La línea `HandlerPending` `BLK-F1-028` pasa a `Handled(DataCategory.TimeRecord, …)` con las tres tablas. |

**Lo que hace cada handler** (los tres igual, salvo la disociación):

| Operación | Resultado | Fundamento |
|---|---|---|
| Acceso y entrega | Los registros del titular, bajo su tenant (`TenantScope`) y RLS | 08 §4.10: "Procede" |
| Rectificación | `ByCorrectionEvent` | 08 §4.10: "solo mediante un evento de corrección"; PRV-019 (`PA-028-17`) |
| Bloqueo de una resolución | `Of([])`: solo registra la resolución | El estado `Blocked` llega con BLK-F2-001 (`SUPUESTO` 11 de BLK-F1-033) |
| Supresión | No aplica (`LegalObligation`) | 08 §4.10: improcedente mientras corra la obligación de conservar (LFT art. 804; LFPDPPP art. 25) |
| Disociación por plazo | Versión y respuesta: no aplica (`SecurityAndIntegrity`). Caso: `Of([])` | 08 §4.4 y 06 §8 (R-LAB) |
| Bloqueo por plazo | Falla cerrado: "BLK-F2-001" | Lo hace el job de retención de BLK-F2-001 |
| Borrado por plazo | Falla cerrado: "never deletes" | R-LAB disocia, nunca borra |

Ningún handler borra ni cambia una fila, así que ninguno pregunta `IsHeld()`. La marca **[#48]** del plan no aplica: no hay supresión que ejecutar en staging.

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **Las tres tablas son `TimeRecord` y su titular es el trabajador** (`EmployeeId`). 08 §4.10 pone "resúmenes semanales y objeciones" en la fila del registro de jornada, y 06 §8 (R-LAB) nombra `Timesheet*`. Un sujeto con solo usuario no tiene nada aquí y no se lee nada.
- `SUPUESTO:` **La rectificación es `ByCorrectionEvent`, no "no aplica".** El plan decía "no aplica" con fundamento. Pero 08 §4.10, que es normativo, dice para esa fila: "Solo mediante un evento de corrección que el trabajador acepta o rechaza; el original no se toca (PRV-019)". Es justo lo que pasa con un resumen: se corrige el registro y 28d-1 emite una versión nueva; la anterior no cambia. Es lo mismo que en los derivados de 33i-1d-1 y en `compl.AgreementAcceptance` (`PA-028-17`).
- `SUPUESTO:` **La supresión no aplica, con `LegalObligation`.** Es la misma regla del registro de jornada: se conserva 5 años después de la baja (LFT art. 804). El bloqueo de una resolución solo queda registrado, sin tocar filas, porque el estado `Blocked` llega con BLK-F2-001.
- `SUPUESTO:` **La disociación de una versión y de una respuesta no aplica, con `SecurityAndIntegrity`.** El hash de la versión es lo que el trabajador responde, y entra a su cadena con la respuesta (`TimesheetAcknowledged`, `body.contentSha256`; NRM-016). La respuesta es una fila de la cadena (`LedgerSeq`). Así se trató la cadena y las correcciones de `time` (33i-1b-1 y 33i-1b-2). 08 §4.4 dice: "se conserva el encabezado seudónimo con su hash (cadena verificable)". El fundamento es el de la pregunta abierta 51 de BLK-F1-033.
- `SUPUESTO:` **La disociación de un caso conserva su fila seudónima** y no toca nada. Un caso no está en la cadena y solo guarda ids, fechas y códigos, sin texto libre. Es como las proyecciones de `att` (06 §8, R-LAB: "las filas seudónimas quedan").
- `SUPUESTO:` **El contenido de una versión se entrega completo**, como el texto UTF-8 canónico que se hasheó. Así el titular puede volver a calcular el SHA-256 y compararlo con `contentSha256`, con su respuesta y con su cadena. Incluye su propio `employeeId`, como el documento que vio, y los ids de sus marcajes y correcciones. No incluye nada de otra persona. Se entregan también las versiones reemplazadas: cada una es evidencia de lo que se mostró (`PA-028-18`).
- `SUPUESTO:` **El acceso falla cerrado si el contenido no es el de su hash.** Se descomprime con `GZipStream` (el gzip de `COMPRESS`), se compara su SHA-256 con `ContentSha256` y se lee como UTF-8 estricto. Si algo falla, lanza `InvalidOperationException` y el paquete no se genera. El mensaje nombra el almacén y el `CHECK`, nunca la fila ni el contenido. `CK_Timesheet_ContentJson` ya lo impide al insertar; esto cubre lo que no se ve desde la base.
- `SUPUESTO:` **Los hashes y el compromiso de red van en hexadecimal en minúsculas.** El contrato de 33 no tiene un tipo de bytes. `ChainHeadsJson` y las fechas objetadas van como el texto JSON guardado.
- `SUPUESTO:` **La evidencia del acto de una respuesta es del titular**: `deviceId` e `ipCommitment`. Solo el trabajador responde (D14; `CK_TimesheetAcknowledgement_Actor`), como en la aceptación de una corrección (33i-1b-2). Su usuario (`ActorUserId`) no se entrega: `actorKind` dice quién actuó (`User` o `System`). `OnBehalfOfUserId` siempre es nulo y no se entrega.
- `SUPUESTO:` **El comentario de una objeción va solo por su `noteId`.** Su texto vivirá en el almacén de notas de `att`, que aún no existe (06 §3.7; `PA-028-15`, `PA-028-19`).
- `SUPUESTO:` **Quién de RH tomó un caso se retiene**, con la marca `assigneeWithheld` (verdadera solo si alguien lo tomó), como `req` en 33i-1e-2b. Es otra persona (`Audit`, §2 de la nota de BLK-F1-033). Tampoco se entregan `CreatedByUserId` ni `UpdatedByUserId` de ninguna tabla.
- `SUPUESTO:` **Las pruebas guardan `ChainHeadsJson` siempre como objeto**: `{"seq":…,"entryHash":"…"}` o `{}`, nunca un arreglo. El dueño resolvió `PA-028-8` y `PA-028-14` el 19-dic: una cabeza por trabajador, y 28b exige un objeto (`ISJSON(…, OBJECT)`).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| D56 (cada almacén con su handler antes de datos reales) | `PersonalDataInventory`, `AttendanceModule` | `PersonalDataInventoryTests.D56_…`, gate de D56 en `Jornada.Api.Tests`, `AttendanceHandlersTests.D56_…` |
| 08 §4.10 (acceso "Procede"); PRV-018 | `TimesheetHandlers`, `AttendanceAccess` | `AttendanceAccessTests.PRV_018_…` (4 nuevas), `ArcoAccessExportTests.PRV_018_…` (2 nuevas) |
| 08 §4.10 (rectificación por evento de corrección); PRV-019 | `AttendanceStoreHandler.Rectification` | `AttendanceHandlersTests.D56_…` |
| 08 §4.10 (cancelación improcedente); PRV-020; D28 | `AttendanceStoreHandler.SuppressAsync` | `AttendanceHandlersTests.PRV_020_…`, `ArcoAccessExportTests.D28_…` |
| 08 §4.4, 06 §8 (R-LAB) | `Dissociation`, `ExpireAsync` | `AttendanceHandlersTests.SUPUESTO_…`, `ArcoAccessExportTests.D28_…` |
| 06 §4 (RLS), SEC-002 | `TenantScope` en la base | `AttendanceHandlersTests.PRV_018_a_worker_is_read_…`, `ArcoAccessExportTests` (nada de B) |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.

### Pruebas

- `tests/Jornada.Modules.Attendance.Tests/Retention/AttendanceHandlersTests.cs` (sin SQL; el contexto se detiene donde abriría la conexión):
  - `D56_…`: ahora son cinco pares, todos `TimeRecord` y `ByCorrectionEvent`.
  - Las tres teorías por par (bloqueo, sujeto sin trabajador, lectura bajo el tenant de la solicitud) corren también para las tres tablas nuevas.
  - `PRV_020_…`: la supresión no aplica (`LegalObligation`) y no pregunta ningún hold.
  - `SUPUESTO_the_dissociation_…`: la versión y la respuesta dan `SecurityAndIntegrity`; el caso y los demás conservan la fila. El bloqueo por plazo y el borrado fallan cerrado, y nada pregunta un hold.
- `tests/Jornada.Modules.Attendance.Tests/Retention/AttendanceAccessTests.cs` (4 nuevas):
  - Una versión: sus 12 campos, el texto canónico real de 28a (`TimesheetCanonical.Document` + JCS), que vuelve a dar `contentSha256`. El titular solo aparece dentro de `content`; nunca el tenant ni quien escribió la fila.
  - Un contenido que no es el de su hash: otro documento, bytes sin comprimir, un gzip de nada, bytes que no son UTF-8 y un gzip cortado. Los cinco fallan y el mensaje no trae la fila, el titular, el tenant ni el contenido.
  - Una respuesta: sus 10 campos, la evidencia del acto y `actorKind`, sin el usuario. El `NoResponse` del sistema sin dispositivo ni compromiso.
  - Un caso: sus 9 campos y `assigneeWithheld`, sin la persona de RH ni quien escribió la fila; un caso abierto da `false`.
  - `Jornada.Modules.Attendance.Tests` pasa de 606 a 619.
- `tests/Jornada.IntegrationTests/ArcoAccessExportTests.Timesheets.cs` (3 nuevas, SQL Server en Testcontainers; el contenido de cada versión es el documento real de 28a con `COMPRESS`):
  - `PRV_018_the_access_delivers_the_weekly_summaries_…`: el paquete `jornada-arco-access/v1` de Ana entrega los tres almacenes `Delivered` (3 versiones, 2 respuestas, 1 caso), con el digest de sus ids. El texto de la versión objetada vuelve a dar su hash, que es el de su respuesta. No trae nada de Bruno, nada de las filas de B con el id de Ana, ni a la persona de RH. `compl.ArcoCommandRun` cuenta 20. Los logs no traen su id, sus versiones, su contenido, sus respuestas ni su caso.
  - `PRV_018_a_worker_without_a_weekly_summary_…`: Carlos recibe los tres almacenes vacíos, con el digest de ningún elemento.
  - `D28_…`: con un legal hold sobre Ana, cada handler, llamado como lo llama el pipeline con el filtro real, no suprime, no bloquea y no borra nada, ni para Ana ni para Bruno. El filtro no se pregunta ninguna vez. El acceso sí entrega. Las tres tablas quedan igual en A y en B, y `compl.PurgeLogEntry` queda vacía.
- `ArcoAccessExportTests.Organization.cs`: los tres almacenes del resumen se esperan `Delivered` (ya no son `HandlerPending`).
- `PersonalDataInventoryTests`: las tres líneas son `TimeRecord … Handled`.
- En verde: `ArcoAccessExportTests` (36), `TimesheetSchemaTests` (6), `RetentionSchemaTests` (8) y `MigrationsModelTests` (14); `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (313, con el gate de D56) y `Jornada.ArchitectureTests` (241).

### Mutaciones manuales

Continúan la numeración de §2. Cada una aplicada sola, compilada, con su prueba en rojo y revertida:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 38 | `TimesheetHandler` sin registrar | `AttendanceModule` | 1 del gate de D56 en `Jornada.Api.Tests` |
| 39 | La línea del inventario vuelve a `HandlerPending` `BLK-F1-028` | `PersonalDataInventory` | 1 de `PersonalDataInventoryTests` y 1 del gate de D56 |
| 40 | `att.TimesheetObjectionCase` en `Audit`, la categoría equivocada | `PersonalDataInventory` | 1 de `PersonalDataInventoryTests` y 1 del gate de D56 |
| 41 | `TimesheetHandler` sin el filtro del titular | `TimesheetHandlers` | 3 de `ArcoAccessExportTests` (entra la versión de Bruno) |
| 42 | La disociación de la versión conserva la fila (`Of([])`) | `TimesheetHandlers` | 1 (`SUPUESTO_the_dissociation_…`) |
| 43 | El caso entrega a la persona de RH (`assignedToUserId`) | `AttendanceAccess` | 1 (`PRV_018_a_case_…`) |
| 44 | El contenido no se compara con su hash | `AttendanceAccess` | 1 (`PRV_018_a_version_whose_content_…`) |
| 45 | La supresión borra sin preguntar `IsHeld()` | `AttendanceStoreHandler` | 1 (`PRV_020_…`) |
| 46 | La respuesta entrega el usuario del acto (`actorUserId`) | `AttendanceAccess` | 1 (`PRV_018_an_answer_…`) |

Ninguna mutación sobrevivió.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (619), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (313) y `Jornada.ArchitectureTests` (241): todas correctas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"` para `ArcoAccessExportTests` (36), `TimesheetSchemaTests` (6), `RetentionSchemaTests` (8) y `MigrationsModelTests` (14): 64 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 10 archivos `.cs` tocados: sin cambios.
- `python3 tools/check_rf_tests.py` (25 RF), `check_sec_tests.py` (24 requisitos) y `check_banned_packages.py`: OK. `check_expand_contract.py --base origin/main --head HEAD`: 1 migración revisada (la de 28b), 0 hallazgos; 28c no agrega ninguna. `check_conventional_commits.py` con el título `[BLK-F1-028] ARCO de las tablas del resumen semanal (28c)`: OK.
- `openapi/v1.json`: sin cambios (la parte no tiene endpoints).

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **08 §4.10:** decir qué entrega el acceso de un resumen (cada versión con su contenido canónico completo y su hash) y que la rectificación de un resumen es una versión nueva tras corregir el registro (`PA-028-17`, `PA-028-18`).
- **08 §4.4 y 06 §8 (R-LAB):** separar, dentro de `Timesheet*`, lo que está en la cadena (la versión y la respuesta: no se disocian) de lo que no (el caso: conserva su fila seudónima).
- **06 §3.7:** el almacén de notas de `att` y su categoría, antes de que 28e escriba un `NoteId` (`PA-028-19`).

### Rollback

Revertir el PR. No hay migración ni datos: las tablas están vacías. Al revertir, el inventario vuelve a `HandlerPending` y los handlers se van juntos, así que el gate de D56 queda en verde. Si 28d-1 o 28e ya escriben datos reales, no se revierte solo: D56 exige el handler antes del dato.

## 4. Emisión y versiones (parte 28d-1)

`IssueTimesheetsJob` escribe en `att.Timesheet`. Para cada trabajador vigente emite la versión 1 de una semana cerrada cuando pasa la espera, y una versión nueva solo cuando cambia el contenido de la semana. La versión, el reemplazo de la anterior y `TimesheetIssuedV1` entran en una sola transacción, con el _outbox_. Emitir no escribe en la cadena. No hay migración, endpoints, permisos ni tablas nuevas, así que no hace falta otro handler ARCO (28c ya cubre `att.Timesheet`).

**Tamaño:** contra `main` con 28c (`29f45fe5`), 1 755 líneas agregadas, sin migración: 732 de código, 891 de pruebas y 132 de esta nota (13 borradas: 2 de código, 8 de pruebas y 3 de esta nota). Rebasa un poco la guía de ~1 500. Si la revisión prefiere partirla, el corte natural es **28d-1a** (el contrato `TimesheetPolicies`, `ICanonicalJson.Canonicalize` y `TimesheetSources`, con sus pruebas unitarias y la de Organization) y **28d-1b** (el comando, el job, el evento y `TimesheetIssuingTests`).

| Qué | Dónde | Cómo |
|---|---|---|
| Las tres claves | `Organization.Contracts/TimesheetPolicies.cs`, `IOrganizationQueries.GetTimesheetPoliciesAsync`, `Policies/TimesheetPolicyValues.cs` | Se resuelven como `CorrectionPolicies`, por RN-220 en la fecha pedida (RN-222) o con el valor por defecto de 03 §12.3. Si el trabajador no tiene relación laboral ese día, devuelve `null`. `GenerationWindowHours` es la cota superior de `summary_delay_hours` en el catálogo (24, D37): nunca una constante (pregunta 1). |
| Bytes canónicos | `Integrity.Contracts/Ledger/ICanonicalJson.Canonicalize` | Los bytes UTF-8 de la JCS que se hashean: lo que guarda `ContentJson` (`CK_Timesheet_ContentJson`). Es un miembro nuevo del puerto, sin cambiar `Sha256` ni `jornada-ledger/v1`. |
| Lo que se lee de otros módulos | `Timesheets/TimesheetSources.cs` | Varias funciones puras. `LastPlacedDate` da la última fecha de la semana con relación laboral y adscripción. `ZoneOn` da su zona IANA. `Profile` arma el perfil de RN-241 de cada fecha. `WeekStartDay` lee el parámetro legal `week_start_day` y rechaza lo que no sea el nombre de un día. `Content` arma la semana: los marcajes que la jornada calculó, con sus valores vigentes y sin los invalidados; si la hora es estimada, según la evidencia (D50); las banderas de RN-031; las incidencias (`anomalies` y `alerts`); y las correcciones de cada fecha. `ChainHeadsJson` guarda la cabeza (`{seq, entryHash}` o `{}`) y la valida al escribir (`PA-028-14`). `Compress` y `Decompress` usan gzip. |
| El comando | `Timesheets/IssueTimesheet.cs` (`IssueTimesheetCommand`) | Lee, en este orden, la semana (RN-006), el trabajador, su zona y sus claves, y la última versión de la semana. Sin versión: lo barato primero (apagado, todavía no), luego la exención de cada fecha (`IRegistrationRules.GetSubjectionAsync`) y `TimesheetIssuing.Decide`. Después arma el contenido y aplica `TimesheetVersions.Plan`. `Unchanged` no escribe nada. `Next` comprueba `TimesheetMachine.Supersede` y deja la anterior `Superseded` con `SupersededById`. Al insertar: `Pending`, entrega igual a la generación (`PA-028-9`), plazo según `TimesheetDeadline` en la zona del trabajador y la cabeza de `GetChainHeadsAsync`. Devuelve si la versión salió dentro de la ventana de D37 (`GeneratedInTime`, TST-084). |
| El job | `IssueTimesheetsJob`, `IssueTimesheetsFanOut`, `IssueTimesheetsSchedule` | Cada hora (`0 * * * *`, `Etc/UTC`) el _fan-out_ encola un job por tenant en operación en la cola `default`. El job corre dentro de su tenant (`TenantJobFilter`) y manda un comando por trabajador vigente y semana (la actual y las 6 anteriores, de la más vieja a la más nueva), cada uno en su propio _scope_ y su propia transacción. Dos corridas sobre la misma semana se turnan con un `sp_getapplock` exclusivo de la transacción, tomado antes de leer la última versión. Si aun así chocan en la UQ de la versión o en la `RowVersion`, el job lo cuenta como `raced`. Cualquier otra falla se cuenta y la corrida sigue. Los logs 2801 a 2803 llevan conteos y el tipo de la falla. Sin reintentos de Hangfire: la siguiente hora repite. |
| Evento | `Attendance.Contracts/IntegrationEvents/TimesheetIssuedV1.cs` | `(TimesheetId, EmployeeId, WeekStart)`, solo ids y una fecha (07 §5.2). Se emite en cada versión. Se declara sin consumidor (ADR-IMP-008): N-24 (28h) y Reporting (28i) lo consumirán. |
| Registro | `AttendanceModule.cs` | El evento en `AddAttendanceModule`; el job, el _fan-out_ y el `IHostedService` del horario en `AddAttendanceWorker`. |
| Soporte de pruebas | `WorkdayReadServices.AddUnusedTimesheetIssuingServices`, `WorkdayWorld` | Las composiciones de Attendance sin Platform ni Integrity reciben negativas para `IRegistrationRules`, `IIntegrityLedger` e `ICanonicalJson`: el contenedor se valida al construirse. Si ya hay un servicio registrado, se conserva. El mundo de las jornadas suma las claves, la zona, la relación laboral y las correcciones de cada fecha. |

**Emitir no escribe en la cadena.** Solo una respuesta entra a la cadena, como `TimesheetAcknowledged` (RN-188, 03 §11, 06 §5.3; partes 28d-2 y 28e). El hash de la versión ya liga su contenido a la cabeza de la cadena del momento de su generación (§1). Las pruebas lo comprueban con un ledger que falla y cuenta cualquier `AppendAsync`: el conteo queda en cero.

**MINOR de la revisión de #500, cerrados en 28d-2 (§5):**

- `4987373520`: el barrido arma cada semana con el `week_start_day` vigente en su propia fecha, y el comando responde `NotAWeekStart` (contado como `skipped` en el log 2801) en lugar de lanzar cuando la fecha ya no es un primer día.
- `4987433461`: una falla al confirmar, después de `SaveChangesAsync` y del _outbox_, deja la versión 1 `Pending` sin `SupersededById`, ninguna versión 2 y un solo `TimesheetIssuedV1`.

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **Un barrido cada hora, no una corrida semanal** (`PA-028-23`). El cierre es la medianoche en la zona de cada trabajador y la espera es un número de horas de cada empresa: una corrida semanal emitiría tarde casi todos los resúmenes. El job mira la semana actual y las 6 anteriores, así que nunca salta un resumen que vence dentro de ellas, y un cambio dentro de ellas sale como versión nueva en menos de una hora.
- `SUPUESTO:` **La zona y las claves de la semana son las de la última fecha de la semana en la que el trabajador está adscrito** (`PA-028-2`, `PA-028-20`). La zona sale de su adscripción (Organization), no de la zona de referencia del día de Scheduling, que también considera el teletrabajo.
- `SUPUESTO:` **El perfil de RN-241 va sin SCIAN ni puesto, y sin exenciones del tenant** (`PA-028-21`). Organization no los expone todavía y `org.RegistrationExemption` no existe. Así, solo las exenciones del instrumento por empleador, centro o grupo cambian el resultado. Es lo mismo que el cálculo de la jornada, que hoy escribe `Exempt: false`.
- `SUPUESTO:` **Una corrección aparece en la fecha de su jornada** (`WorkdayDate`) y una sola vez (`PA-028-22`). Una que reasigna la fecha de un marcaje aparece en su fecha original. El marcaje movido aparece en la fecha de la jornada que lo tiene ahora.
- `SUPUESTO:` **Una semana que ya tiene versión recibe una versión nueva por cada cambio, aunque la empresa haya apagado el resumen después** (`SUPUESTO` de §1, RN-169: "cualquier cambio posterior"). La exención y la relación laboral solo deciden la primera versión.
- `SUPUESTO:` **`TimesheetIssuedV1` se emite en cada versión, no solo en la primera.** N-24 avisa de un resumen listo, y una versión nueva es un resumen nuevo que hay que responder.
- **Solo la versión 1 se mide contra la ventana de D37** (TST-084, log 2801): una versión posterior sigue a un cambio, no al cierre, y nunca cuenta como tardía (revisión de #500).
- **Con la espera por defecto de 24 h, casi todos los resúmenes salen unos segundos tarde** (`PA-028-1`, `PA-028-24`). La corrida de la hora en punto llega un poco después de cierre + 24 h, así que `GeneratedInTime` es falso y el log lo cuenta como tardío. No se salta ninguno. Esto se resuelve con el PR normativo de la respuesta del dueño (6 h por defecto), sin tocar este código.
- `SUPUESTO:` **Dos corridas sobre la misma semana se turnan; no compiten en la UQ.** El comando toma `sp_getapplock` exclusivo, de la transacción y con 10 s de espera, antes de leer la última versión. La segunda corrida encuentra la versión de la primera y decide `Unchanged`. Así `UQ_Timesheet_TenantId_EmployeeId_WeekStart_Version` no se viola: EF registraría esa violación en `Error` con los valores de la llave (tenant, trabajador, semana), un dato personal en los logs (AI-01 §4 inv. 9). El recurso es `att.Timesheet/` más el SHA-256 de tenant, trabajador y semana, así que no nombra al trabajador. Es más estricto que los precedentes (`PunchLocks`, `PolicyValues`), que llevan el id en claro. La captura de 2601, 2627 y `DbUpdateConcurrencyException` queda como último recurso y se cuenta como `raced` sin tumbar el tenant. Si se agota la espera del candado, el comando falla con `TimesheetIssuingBusy`, sin escribir nada, y la siguiente hora repite.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-169 (emisión, contenido, versión nueva con `SupersededById`), 06 ENT-Timesheet | `IssueTimesheetHandler`, `TimesheetSources.Content` | `TimesheetIssuingTests.RN_169_…` (2), `TimesheetSourcesTests.RN_169_…` |
| D37, TST-084 (cierre + espera, ventana, tardíos) | `TimesheetIssuing.IssueAt` y `GeneratedInTime`, log 2801 | `TimesheetIssuingTests.RN_169_D37_…` y `PA_028_1_…` (`[Trait("TST","TST-084")]`) |
| D21 (resumen apagado) | `IssueTimesheetHandler` | `TimesheetIssuingTests.D21_…` |
| RN-241 (exención total por fecha), 04 §2.3 | `SubjectDaysAsync`, `TimesheetSources.Profile` | `TimesheetIssuingTests.RN_241_…`, `TimesheetSourcesTests.RN_241_…` |
| RN-006, RN-002 (semana y zona del trabajador), RN-163 (plazo) | `TimesheetSources.WeekStartDay`, `LastPlacedDate`, `ZoneOn` | `TimesheetIssuingTests.RN_006_D37_…` (Tijuana), `TimesheetSourcesTests.RN_006_…` y `PA_028_2_…` |
| 03 §12.3, RN-220, RN-222 (las tres claves) | `TimesheetPolicyValues`, `OrganizationQueries` | `TimesheetPolicyValuesTests` (3), `StructureEndpointsTests.D21_D37_the_timesheet_policies_…` |
| 07 §5.2 (`TimesheetIssuedV1`), ADR-IMP-008 | `AttendanceModule` | `TimesheetIssuingTests` (eventos del _outbox_), `WorkerIntegrationEventsTests` (Api.Tests) |
| 05 §9.2 (`IssueTimesheetsJob` por tenant) | `IssueTimesheetsFanOut`, `IssueTimesheetsSchedule` | `TimesheetIssuingTests.The_recurring_job_…` |
| 06 §4 (RLS), SEC-002 | `TenantJobFilter`, filtro de EF | `TimesheetIssuingTests.SEC_002_…` |
| RN-188, 03 §11 (emitir no escribe en la cadena) | `IssueTimesheetHandler` | `Ledger.Appended == 0` en `RN_169_…` |
| AI-01 §4 inv. 9 (sin datos personales en logs y eventos) | logs 2801 a 2803, `ReviewedLogParameters` | `TimesheetIssuingTests` (`NamesNothing`, logs exactos), `ArchitectureTests` |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt` (TST-084 se cierra en 28j).

### Pruebas

- `tests/Jornada.Modules.Attendance.Tests/Timesheets/TimesheetSourcesTests.cs` (10, sin SQL): el contenido de un miércoles calculado de verdad (marcaje invalidado fuera, hora corregida estimada, banderas, incidencia, correcciones por fecha, falla si falta una fecha); la última fecha con adscripción y su zona; el perfil de RN-241; la cabeza como objeto o `{}`; gzip ida y vuelta; los bytes que se hashean; `week_start_day` válido e inválido.
- `tests/Jornada.Modules.Organization.Tests/Policies/TimesheetPolicyValuesTests.cs` (3): los valores por defecto `(true, 24, 5, 24)`, el nivel más específico y las tres claves.
- `tests/Jornada.IntegrationTests/TimesheetIssuingTests.cs` (13, SQL Server en Testcontainers):
  - Una semana cerrada: nada una hora antes; al vencer la espera, la versión 1 con su contenido canónico (JCS), su hash, `{}`, su plazo, `Pending` y un evento del tenant. Una corrida posterior no escribe nada. Ninguna entrada en la cadena. Los logs no nombran nada.
  - Una corrida tardía emite igual y se cuenta como tardía.
  - Un comando que falla no escribe versión ni evento, el log 2802 lleva solo el tipo de la excepción (nunca su mensaje), la corrida lo cuenta en `failed` y la siguiente emite la semana (revisión de #500).
  - El límite del barrido: una semana debida cinco semanas antes de la actual (la más vieja de las siete) se emite; seis semanas antes ya no (revisión de #500).
  - Cada clave mueve su propio paso: con espera de 6 h, 7 días de plazo y ventana de 24 h, nada a cierre + 5 h y la v1 a cierre + 20 h, a tiempo y con plazo al fin del séptimo día (revisión de #500).
  - Una corrección da la versión 2: la 1 queda `Superseded` con `SupersededById` y la cabeza `{seq: 7, …}`.
  - Apagado: nada. Una semana ya emitida recibe versiones aunque se apague después.
  - Exenta en todas sus fechas, exenta en todas las fechas de su relación, o sin relación: nada. Exenta en parte: sus siete fechas.
  - Tijuana: cierra a las 08:00Z y el plazo termina con el cambio de horario.
  - Cada tenant tiene sus versiones, sus eventos y su comparación.
  - Dos corridas a la vez (cada lectura de una fecha espera 50 ms, así que se cruzan): se turnan, una versión, un evento, un solo log del job y ninguna línea `Warning` o `Error` en ningún log capturado (tampoco la de EF por la UQ).
  - El _fan-out_ por tenant y el registro del trabajo recurrente.
- `StructureEndpointsTests.TimesheetPolicies.cs` (1): las claves por el contrato, con los valores guardados por la API, `null` antes del alta y en otro tenant.
- Las clases de integración que componen Attendance siguen en verde con las negativas nuevas (§4, soporte de pruebas).

### Mutaciones manuales

Continúan la numeración de §3. Cada una aplicada sola, compilada, con su prueba en rojo y revertida:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 47 | No se compara el contenido: una semana sin cambios vuelve a emitirse | `IssueTimesheetHandler` | 1 (`RN_169_D37_…`: la corrida posterior choca con la UQ y se cuenta como carrera) |
| 48 | Se olvida `SupersededById` al reemplazar | `IssueTimesheetHandler` | 2 (`RN_169_a_change_…`, `D21_…`: `CK_Timesheet_Superseded` rechaza la fila) |
| 49 | Se ignora `weekly_summary_enabled` (`TimesheetSettings(true, …)`) | `IssueTimesheetHandler` | 1 (`D21_…`) |
| 50 | La zona de la semana es UTC, no la del trabajador | `IssueTimesheetHandler` | 3 (`RN_006_D37_…`, `RN_169_D37_…` y `Two_runs_at_once_…`) |
| 51 | Se ignora la exención de cada fecha | `SubjectDaysAsync` | 1 (`RN_241_…`) |
| 52 | El evento sale dos veces | `IssueTimesheetHandler` | 4 (las que cuentan eventos) |
| 53 | Una versión 1 tardía no se emite | `IssueTimesheetHandler` | 3 (`PA_028_1_…`, `D21_…`, `RN_241_…`) |
| 54 | El _fan-out_ corre solo el primer tenant | `IssueTimesheetsFanOut` | 1 (`The_recurring_job_…`) |
| 55 | Se ignora la cabeza de la cadena (`null`) | `IssueTimesheetHandler` | 1 (`RN_169_a_change_…`: `ChainHeadsJson` y `chainHead`) |
| 56 | El job mira solo la semana actual (`LookbackWeeks = 0`) | `IssueTimesheetsJob` | 8 (la semana cerrada ya no es la actual) |
| 57 | Una carrera perdida cuenta como falla | `IssueTimesheetsJob` | 0 desde el candado (ver abajo) |
| 58 | El contenido conserva los marcajes invalidados | `TimesheetSources.Content` | 1 (`TimesheetSourcesTests.RN_169_…`) |
| 59 | El plazo se cuenta en UTC | `IssueTimesheetHandler` | 2 (`RN_006_D37_…`, `RN_169_D37_…`) |
| 60 | Sin el `sp_getapplock` de la semana | `IssueTimesheetHandler` | 1 (`Two_runs_at_once_…`: las dos leen "sin versión", una choca con la UQ y EF registra el error) |
| 61 | Una versión 2 o posterior también se mide contra la ventana de D37 | `IssueTimesheetHandler` | 1 (`RN_169_a_change_…`: el log 2801 cuenta la versión 2 como tardía; revisión de #500) |
| 62 | La espera es la ventana de D37 (`GenerationWindowHours` en lugar de `summary_delay_hours`) | `IssueTimesheetHandler` | 1 (`RN_222_D37_…`: a cierre + 20 h no hay versión; revisión de #500) |
| 63 | La puntualidad se mide con la espera, no con la ventana de D37 | `IssueTimesheetHandler` | 1 (`RN_222_D37_…`: el log 2801 cuenta la v1 como tardía) |
| 64 | El plazo usa 5 días fijos, no `summary_response_days` | `IssueTimesheetHandler` | 1 (`RN_222_D37_…`: `ResponseDueAtUtc`) |
| 65 | El barrido mira 5 semanas atrás, no 6 | `IssueTimesheetsJob` | 1 (`PA_028_23_…(5, true)`: la semana debida hace cinco semanas no se emite; revisión de #500) |
| 66 | El barrido mira 7 semanas atrás, no 6 | `IssueTimesheetsJob` | 1 (`PA_028_23_…(6, false)`: el límite de la ventana se corre) |
| 67 | Sin la captura general del job: una excepción de un comando corta la corrida del tenant | `IssueTimesheetsJob` | 1 (`A_command_that_fails_…`; revisión de #500) |
| 68 | El log 2802 lleva el mensaje de la excepción, no su tipo | `IssueTimesheetsJob` | 1 (`A_command_that_fails_…`: el log nombra al trabajador y la fecha) |

La 57 sobrevive desde que existe el candado, y es esperado: ya ninguna prueba hace chocar dos corridas en la UQ, porque el candado lo evita (eso prueba la 60). La captura queda como último recurso para un escritor que no tome el candado, sin prueba que la alcance. Las demás no sobrevivieron. Una primera versión de la 49, que quitaba solo la salida temprana `!settings.Enabled`, no cambió nada: `TimesheetIssuing.Decide` también devuelve `Disabled` primero, así que esa salida solo evita leer las exenciones. Es un mutante equivalente y se reemplazó por el de la tabla. La primera versión de la 55 (otro trabajador en vez de `null`) fallaba por la razón equivocada y también se reemplazó.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores. Tras el candado se volvieron a correr `Jornada.Modules.Attendance.Tests`, `Jornada.ArchitectureTests`, `Jornada.Api.Tests`, `TimesheetIssuingTests`, las compuertas y las mutaciones 50, 52, 57 y 60.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (629), `Jornada.Modules.Organization.Tests` (750), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Modules.TimeTracking.Tests` (529), `Jornada.Modules.Reporting.Tests` (606), `Jornada.Api.Tests` (313, con `WorkerIntegrationEventsTests` y la validación del contenedor) y `Jornada.ArchitectureTests` (241): todas correctas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"`: `TimesheetIssuingTests` (13, vuelta a correr completa tras agregar `RN_222_D37_…`, `PA_028_23_…` y `A_command_that_fails_…`), `TimesheetSchemaTests` (6), `ArcoAccessExportTests` (36), `AttendanceSchemaTests` (5), `RecalculateWorkdayTests` (9), `RecalcQueueTests` (9), `MissingPunchTests` (9), `MissingPunchDetectionTests` (7), `MissingPunchEscalationTests` (16), `EscalatedOccurrencesTests` (8), `DailyFactReconciliationTests` (20), `ReportingDailyFactTests` (9), `CorrectionNotificationsTests` (4) y `WorkdayEndToEndTests` (22): todas correctas. De `StructureEndpointsTests`, por método, las dos de las claves (la nueva y la de las correcciones).
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 28 archivos `.cs` tocados: sin cambios.
- `python3 tools/check_rf_tests.py` (25 RF), `check_sec_tests.py` (24 requisitos) y `check_banned_packages.py`: OK. `check_expand_contract.py --base origin/main --head HEAD`: 0 migraciones nuevas, 0 hallazgos. `check_conventional_commits.py` con el título `[BLK-F1-028] Emisión y versiones del resumen semanal (28d-1)`: OK.
- `openapi/v1.json` y los _lockfiles_: sin cambios (sin endpoints ni referencias nuevas).

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **05 §9.2:** `IssueTimesheetsJob` como barrido cada hora con una ventana de semanas hacia atrás, y el disparo por cambio que la reemplace (`PA-028-23`).
- **05 §3.4:** agregar `IOrganizationQueries.GetTimesheetPoliciesAsync` e `ICanonicalJson.Canonicalize` a la tabla de contratos.
- **07 §5.2:** decir que `TimesheetIssuedV1` sale en cada versión, no solo en la primera.
- **RN-241 / 01 §5.3:** de dónde salen el SCIAN, el puesto y las exenciones del tenant para el perfil de una fecha (`PA-028-21`).
- **RN-002 / RN-169:** qué zona cierra la semana de quien teletrabaja o cambia de adscripción (`PA-028-20`).

### Rollback

Revertir el PR. No hay migración. Las versiones que ya se escribieron se quedan: `att.Timesheet` es `ContentImmutable`, son evidencia de lo mostrado, y 28d-2 o 28e las leerán. Antes de revertir, dejar que el _dispatcher_ procese los `TimesheetIssuedV1` pendientes (no tienen consumidor, así que se marcan al momento). Uno que quede pendiente al revertir es un tipo desconocido: se reintenta hasta volverse _poison_ y dispara la alerta, que se atiende sin perder datos. Para pausar sin revertir: apagar `weekly_summary_enabled`, que detiene las versiones 1 nuevas, o quitar el trabajo recurrente `issue-timesheets` de Hangfire, que lo pausa solo hasta el siguiente arranque del _worker_ (`IssueTimesheetsSchedule.StartAsync` lo vuelve a registrar). Una pausa durable necesita un despliegue que no registre el horario en `AddAttendanceWorker` (revisión de #501, MINOR `4987832267`, cerrado en §6).

## 5. Vencimiento (parte 28d-2)

`TimesheetDeadlineJob` escribe `NoResponse`. Cada hora, por tenant, busca las versiones `Pending` cuyo `ResponseDueAtUtc` ya pasó y manda un comando por versión. El comando escribe en una sola transacción la entrada `TimesheetAcknowledged` en la cadena del trabajador, la respuesta del sistema en `att.TimesheetAcknowledgement` con su `LedgerSeq`, el estado `NoResponse` de la versión y `TimesheetRespondedV1` por el _outbox_. Nunca deja `Acknowledged` (D14). No hay migración, endpoints, permisos ni tablas nuevas: 28c ya cubre `att.TimesheetAcknowledgement` (su handler ya describe el `NoResponse` del sistema), así que no hace falta otro handler ARCO. Esta parte también cierra los dos MINOR diferidos de #500 (§4).

**Tamaño:** contra `main` con 28d-1 (`a453ee19`), 1 223 líneas agregadas, sin migración: 450 de código, 648 de pruebas y 125 de esta nota (48 borradas: 35 de código, 10 de pruebas y 3 de esta nota). Si la revisión prefiere partirla, el corte natural es **28d-2a** (los dos MINOR: el barrido por el `week_start_day` de cada fecha, `NotAWeekStart`, `TimesheetLocks` y sus tres pruebas) y **28d-2b** (el comando, el job, el cuerpo, el evento y `TimesheetDeadlineTests`).

| Qué | Dónde | Cómo |
|---|---|---|
| El comando | `Timesheets/ExpireTimesheet.cs` (`ExpireTimesheetCommand`) | Lee la semana de la versión y toma el candado de esa semana (`TimesheetLocks.Week`, el mismo que toma la emisión). Después relee la versión con seguimiento y decide con `TimesheetMachine.Expire` según el plazo de la versión, no según la hora de la corrida: hasta `ResponseDueAtUtc` incluido el resultado es `NotDue`. Una versión que ya no está `Pending` (respondida o reemplazada) da `Closed`. Si procede, encadena `TimesheetAcknowledged`, agrega la respuesta (`ActorKind = System`, sin usuario, dispositivo, IP ni nota, con el `ContentSha256` de la versión), deja la versión `NoResponse` con `UpdatedAtUtc` y publica `TimesheetRespondedV1`. |
| El cuerpo | `Timesheets/TimesheetLedger.cs` | `AcknowledgedBody` arma exactamente los campos de 06 §5.3: `timesheetId`, `weekStart` (`2027-03-08`), `version`, `response`, `contentSha256` (base64url sin relleno), `objectedDates` (solo en una objeción) y `deviceId`. Rechaza una objeción sin fechas o fechas en otra respuesta. El tipo ya estaba en `LedgerEntryTypes.V1`, en el `CHECK` de `integ.LedgerEntry` y en `jornada-verify`, y el verificador no lee el cuerpo por tipo: `jornada-ledger/v1` no cambia. 28e lo reutiliza para las respuestas del trabajador. |
| El job | `Timesheets/TimesheetDeadlineJob.cs` (`TimesheetDeadlineJob`, `TimesheetDeadlineFanOut`, `TimesheetDeadlineSchedule`) | Igual que la emisión: cada hora (`0 * * * *`, `Etc/UTC`, id `timesheet-deadline`) el _fan-out_ encola un job por tenant en operación en la cola `default`, y el job corre dentro de su tenant (`TenantJobFilter`). Lee los ids `Status = 'Pending' AND ResponseDueAtUtc < ahora` (el IX filtrado de 06), del plazo más viejo al más nuevo, y manda cada comando en su propio _scope_ y su propia transacción. `Closed`, la `RowVersion` o la UQ de la respuesta cuentan como `raced`. Cualquier otra falla se cuenta y la corrida sigue. Logs 2804 (conteos), 2805 (tipo de la excepción o código del error) y 2806 (horario no registrado). Sin reintentos de Hangfire. |
| Evento | `Attendance.Contracts/IntegrationEvents/TimesheetRespondedV1.cs` | `(TimesheetId, EmployeeId, WeekStart, Response)`, con `TimesheetResponseCode` (`Acknowledged`, `Objected`, `NoResponse`): solo ids, una fecha y la respuesta (07 §5.2). Se declara sin consumidor (ADR-IMP-008). |
| El MINOR `4987373520` | `IssueTimesheetsJob`, `IssueTimesheetHandler` | El barrido arma cada una de sus siete semanas desde una fecha (hoy y una semana atrás cada vez) con el `week_start_day` vigente en esa fecha (RN-006). El comando responde `NotAWeekStart` cuando la fecha pedida no es un primer día según el valor vigente en ella, y el log 2801 lo cuenta en `skipped`. Ya no lanza cada hora. |
| Registro y soporte | `AttendanceModule.cs`, `ReviewedLogParameters`, `WorkdayWorld` | El evento en `AddAttendanceModule`; el job, el _fan-out_ y el horario en `AddAttendanceWorker`. Los parámetros nuevos de R8 (`failure`, `exceptionType`) están revisados. El mundo de las jornadas suma `WeekStartDayOn` (el valor del catálogo por fecha) y `WhilePlacing` (un gancho al leer la adscripción). |

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **Un barrido cada hora sobre el IX filtrado, no un job diferido por resumen** (`PA-028-27`). 05 §9.2 dice "diferido por resumen", pero 06 creó el índice filtrado `WHERE Status = 'Pending'` precisamente para este job. Un barrido no pierde un vencimiento si un job programado se cae, y es idempotente por construcción: una versión `NoResponse` ya no es `Pending`. Un plazo termina en el último milisegundo de un día en una zona de México, que es una hora entera en UTC, así que la corrida de la hora siguiente lo encuentra.
- `SUPUESTO:` **El candado de la semana es el mismo de la emisión.** Así, una versión nueva de la semana y el vencimiento de la anterior se turnan: una versión reemplazada antes de vencer nunca queda `NoResponse`. 28e debe tomarlo también antes de escribir una respuesta. La `RowVersion` de la versión y la UQ de la respuesta (`PA-028-16`) quedan como último recurso para un escritor que no lo tome: uno de los dos se revierte completo, con su entrada en la cadena. La prueba `PA_028_16_…` lo comprueba.
- `SUPUESTO:` **La respuesta y la entrada del sistema llevan el hash de la versión y nada más**: sin usuario, dispositivo, IP ni nota, porque ninguna persona actuó (como `CorrectionDeadlineJob`). `CK_TimesheetAcknowledgement_Actor` ya exige que el sistema escriba solo `NoResponse` y sin usuario.
- `SUPUESTO:` **El empleador de la entrada es el de la relación laboral vigente en la última fecha de la semana con adscripción** (`PA-028-26`), la misma fecha que dio la zona y las claves al emitir. Si ya no queda ninguna fecha así, porque RH registró después una baja con último día anterior a la semana (RF-ADM-015 acepta un día pasado), se toma la última relación con `HireDate` hasta el fin de la semana: la que la cubría cuando se emitió la versión, aunque luego terminara. Así el plazo vence igual (RN-188, D14) y no queda una versión `Pending` para siempre con una falla cada hora (revisión de #501). Solo si el trabajador no tenía ninguna relación contratada al fin de la semana, algo que no debería pasar porque la versión se emitió, el comando falla, se cuenta y la siguiente hora lo intenta de nuevo. Nunca se descarta en silencio.
- `SUPUESTO:` **`TimesheetRespondedV1` también sale con `NoResponse`** (`PA-028-28`). 07 §5.2 lo lista con su campo `response`, que en 06 incluye `NoResponse`, y Reporting lo necesita para el porcentaje sin respuesta de RF-REP-010 (28i). Es lo mismo que hace `CorrectionRespondedV1` con el `NoResponse` de una corrección.
- `SUPUESTO:` **Sin entrada en `IAuditTrail`** (`PA-028-29`). La respuesta del sistema (`[E]`, append-only) y su entrada en la cadena ya son la evidencia del vencimiento. Attendance todavía no escribe en la bitácora, y una entrada `TimesheetNoResponse` como `CorrectionNoResponse` se puede agregar sin tocar lo demás.
- `SUPUESTO:` **Una fecha del barrido que ya no es primer día se cuenta y se salta** (`PA-028-25`). Cuando `week_start_day` cambia de vigencia, la semana que cruza el cambio puede no tener inicio válido con ninguno de los dos valores, y entonces no se emite. Las semanas anteriores y posteriores sí. Nunca se lanza.
- **El recordatorio antes de vencer queda en 28h** (`PA-028-6`), y la extensión del plazo que vence en una desconexión espera a BLK-F2-007 (`PA-028-9`).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-188 "Vencen los 5 días naturales → `NoResponse`", D14, D37, TST-070 (parte del vencimiento) | `ExpireTimesheetHandler`, `TimesheetMachine.Expire` | `TimesheetDeadlineTests.RN_188_D14_…` (`[Trait("TST","TST-070")]`: nada en el último milisegundo, `NoResponse` en el siguiente) |
| RN-188 "cualquiera → `Superseded`" (una versión reemplazada no vence) | `TimesheetLocks.Week`, consulta por `Pending` | `TimesheetDeadlineTests.RN_188_a_version_superseded_…` |
| RN-188 (una respuesta por versión), `PA-028-16` | `RowVersion`, UQ de la respuesta, candado | `RN_188_a_version_the_worker_already_answered_…` (2), `PA_028_16_…`, `Two_runs_at_once_…`, `The_end_of_a_term_waits_for_the_lock_…` |
| 06 ENT-TimesheetAcknowledgement, 06 §5.3 (`TimesheetAcknowledged`), 05 §5.5, NRM-016 | `TimesheetLedger.AcknowledgedBody`, `IIntegrityLedger.AppendAsync` | `TimesheetLedgerTests` (5), `RN_188_D14_…` (cuerpo exacto y `ChainVerifier`) |
| RN-188, D14 tras una baja retroactiva (RF-ADM-015), `PA-028-26` | `ExpireTimesheetHandler.EmployerAsync` | `TimesheetDeadlineTests.PA_028_26_…` |
| AI-01 §4 inv. 2 (evidencia append-only, todo o nada) | `ExpireTimesheetHandler` | `A_failure_after_the_status_and_the_answer_are_saved_…`, `A_command_that_fails_…` |
| 07 §5.2 (`TimesheetRespondedV1`), ADR-IMP-008 | `AttendanceModule` | `RN_188_D14_…`, `SEC_002_…` (eventos del _outbox_), `WorkerIntegrationEventsTests` (Api.Tests) |
| 05 §9.2 (`TimesheetDeadlineJob` por tenant) | `TimesheetDeadlineFanOut`, `TimesheetDeadlineSchedule` | `TimesheetDeadlineTests.The_recurring_job_…` |
| 06 §4 (RLS), SEC-002 | `TenantJobFilter`, filtro de EF | `TimesheetDeadlineTests.SEC_002_…` |
| RN-006 (MINOR `4987373520`) | `IssueTimesheetsJob`, `TimesheetIssueResult.NotAWeekStart` | `TimesheetIssuingTests.RN_006_each_week_of_the_sweep_…`, `RN_006_a_date_that_is_not_the_first_day_…` |
| Atomicidad de la emisión (MINOR `4987433461`) | `IssueTimesheetHandler` | `TimesheetIssuingTests.A_failure_after_the_new_version_is_saved_…` |
| AI-01 §4 inv. 9 (sin datos personales en logs y eventos) | logs 2804 a 2806, `ReviewedLogParameters` | `TimesheetDeadlineTests` (`NamesNothing`, logs exactos), `ArchitectureTests` |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt` (TST-070 se cierra en 28j).

### Pruebas

- `tests/Jornada.Modules.Attendance.Tests/Timesheets/TimesheetLedgerTests.cs` (5, sin SQL): el cuerpo exacto de un `NoResponse`; una objeción con sus fechas y su dispositivo; una objeción sin fechas o fechas en otra respuesta se rechazan.
- `tests/Jornada.IntegrationTests/TimesheetDeadlineTests.cs` (12, SQL Server en Testcontainers con Integrity real; la versión 1 sale de `IssueTimesheetsJob`):
  - En el último milisegundo del plazo no pasa nada. En el siguiente: `NoResponse`, una respuesta del sistema con el hash de la versión y sin usuario ni dispositivo, una entrada `TimesheetAcknowledged` con el cuerpo exacto, su fuente (la respuesta), el empleador de la semana, `ChainVerifier` válido y un evento del tenant. Una corrida posterior no escribe nada. Los logs no nombran nada.
  - Una versión reemplazada antes de vencer queda `Superseded`, y vence su sucesora.
  - Una versión ya `Acknowledged` u `Objected` no se toca.
  - Una baja registrada después, con último día anterior a la semana: la versión de esa semana vence igual, encadenada con el empleador de la relación que la cubría, sin falla y con la cadena válida (revisión de #501).
  - Un escritor que cambia el estado entre la lectura y el guardado gana completo: el job cuenta `raced` y no deja respuesta ni entrada.
  - Dos corridas a la vez: una respuesta, una entrada, un evento y ninguna línea `Warning` o `Error`.
  - Con el candado de la semana tomado por otro, la corrida no escribe y cuenta la falla con su código. La siguiente vence la versión.
  - Cada tenant vence solo sus versiones.
  - Un comando que falla y una falla al confirmar (después de `SaveChangesAsync` y del _outbox_) no dejan estado, respuesta, entrada ni evento. El log 2805 lleva solo el tipo, y la siguiente corrida vence la versión.
  - El _fan-out_ por tenant y el registro del trabajo recurrente.
- `TimesheetIssuingTests` (+3, ahora 16): el barrido que cruza un cambio de `week_start_day` emite cada semana con su propio valor y cuenta como `skipped` la fecha que ya no es primer día; el comando responde `NotAWeekStart` sin lanzar; una falla al confirmar la versión 2 deja la 1 `Pending`, sin `SupersededById`, sin versión 2 y con un solo `TimesheetIssuedV1`.

### Mutaciones manuales

Continúan la numeración de §4. Cada una se aplicó sola sobre lo ya confirmado, se compiló, se corrió la clase indicada y se revirtió con `git checkout`:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 69 | Vence por la hora de la corrida, no por el plazo (toda versión `Pending`, plazo = ahora) | `TimesheetDeadlineJob`, `ExpireTimesheetHandler` | 1 (`RN_188_D14_…`: vence en el último milisegundo) |
| 70 | El barrido llega 1 ms tarde (`ResponseDueAtUtc < ahora − 1 ms`) | `TimesheetDeadlineJob` | 7 (todas las que vencen exactamente al milisegundo siguiente) |
| 71 | Vence 1 ms antes (`<=` en el barrido y plazo − 1 ms) | `TimesheetDeadlineJob`, `ExpireTimesheetHandler` | 1 (`RN_188_D14_…`) |
| 72 | El barrido también toma las versiones `Superseded` | `TimesheetDeadlineJob` | 1 (`RN_188_a_version_superseded_…`: la cuenta como `raced`) |
| 73 | Vencen también las reemplazadas y las respondidas (el estado se lee como `Pending`) | `TimesheetDeadlineJob`, `ExpireTimesheetHandler` | 4 (`RN_188_D14_…`, `…superseded_…`, `…already_answered_…`, `Two_runs_…`) |
| 74 | Sin la fila de la respuesta | `ExpireTimesheetHandler` | 4 |
| 75 | Sin la entrada en la cadena (un recibo inventado) | `ExpireTimesheetHandler` | 3 (`RN_188_D14_…`, `Two_runs_…` y la de la falla al confirmar) |
| 76 | `body.response = Acknowledged` | `ExpireTimesheetHandler` | 1 (`RN_188_D14_…`: el cuerpo) |
| 77 | Se escribe un dispositivo en la fila y en el cuerpo | `ExpireTimesheetHandler` | 1 (`RN_188_D14_…`) |
| 78 | La entrada en la cadena en su propia transacción, fuera de la del comando | `ExpireTimesheetHandler` | 1 (`PA_028_16_…`: la entrada queda aunque el estado se revierte) |
| 79 | El barrido vuelve a usar el `week_start_day` de hoy | `IssueTimesheetsJob` | 1 (`RN_006_each_week_…`) |
| 80 | El comando lanza en lugar de responder `NotAWeekStart` | `IssueTimesheetHandler` | 2 (`RN_006_a_date_…`, `RN_006_each_week_…`) |
| 81 | `NotAWeekStart` no se cuenta como `skipped` | `IssueTimesheetsJob` | 1 (`RN_006_each_week_…`) |
| 82 | El log 2805 lleva el mensaje de la excepción, no su tipo | `TimesheetDeadlineJob` | 1 (`A_command_that_fails_…`) |
| 83 | Una carrera perdida cuenta como falla | `TimesheetDeadlineJob` | 1 (`PA_028_16_…`) |
| 84 | Sin el candado de la semana en el vencimiento | `ExpireTimesheetHandler` | 1 (`The_end_of_a_term_waits_for_the_lock_…`) |
| 85 | Sin `TimesheetRespondedV1` | `ExpireTimesheetHandler` | 3 |
| 86 | El _fan-out_ encola solo el primer tenant | `TimesheetDeadlineFanOut` | 1 (`The_recurring_job_…`) |
| 87 | Sin la relación de respaldo: tras una baja retroactiva no hay empleador (revisión de #501) | `ExpireTimesheetHandler` | 1 (`PA_028_26_…`) |

La 84 sobrevivió en la primera corrida. Sin el candado, la `RowVersion` sola mantiene el resultado correcto: la segunda corrida choca y se cuenta como `raced`, igual que si hubiera esperado el candado. Se agregó `The_end_of_a_term_waits_for_the_lock_…`, que sostiene el candado de la semana desde otra conexión, y con ella la 84 falla. Las 72, 73, 75, 78 y 85 no compilaban en su primera forma (una variable o un parámetro sin leer es error con `-warnaserror`) y se reescribieron hasta compilar. En la 78, la prueba de la falla al confirmar no la detecta, porque la falla también revierte la transacción propia de la entrada; la detecta `PA_028_16_…`. Las demás no sobrevivieron.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (634), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (313, con `WorkerIntegrationEventsTests` y la validación del contenedor), `Jornada.ArchitectureTests` (241, con R8), `Jornada.Verifier.Tests` (122) y `Jornada.Verifier.Cli.Tests` (180, 178 correctas y 2 omitidas por diseño): sin fallas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"`: `TimesheetDeadlineTests` (12) y `TimesheetIssuingTests` (16), y en una sola corrida de 212 pruebas `LedgerTests`, `TimesheetSchemaTests`, `ArcoAccessExportTests`, `AttendanceSchemaTests`, `RecalculateWorkdayTests`, `RecalcQueueTests`, `MissingPunchTests`, `MissingPunchDetectionTests`, `MissingPunchEscalationTests`, `EscalatedOccurrencesTests`, `DailyFactReconciliationTests`, `ReportingDailyFactTests`, `CorrectionNotificationsTests`, `WorkdayEndToEndTests` e `IdempotencyStoreTests`: todas correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 13 archivos `.cs` tocados: sin cambios.
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py --base origin/main --head HEAD` (0 migraciones nuevas) y `check_conventional_commits.py` con el título `[BLK-F1-028] Vencimiento del resumen semanal (28d-2)`: OK.
- `openapi/v1.json` y los _lockfiles_: sin cambios (sin endpoints ni dependencias nuevas).

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **05 §9.2:** `TimesheetDeadlineJob` como barrido cada hora por tenant sobre el IX filtrado de 06, no "diferido por resumen" (`PA-028-27`). El recordatorio queda en su propia parte (28h).
- **07 §5.2:** decir que `TimesheetRespondedV1` sale también con `response = NoResponse`, escrito por el sistema (`PA-028-28`).
- **06 §5.3 / 05 §5.4:** con qué empleador se encadena la respuesta a un resumen cuando el trabajador cambia de relación laboral dentro de la semana (`PA-028-26`).
- **RN-006 / 01 §5.1:** qué semana se arma cuando `week_start_day` cambia de vigencia, y si la semana que cruza el cambio lleva resumen (`PA-028-25`).
- **06 ENT-AuditEntry:** si el vencimiento de un resumen escribe una acción de bitácora, como `CorrectionNoResponse` (`PA-028-29`).

### Rollback

Revertir el PR. No hay migración. Las respuestas `NoResponse` ya escritas se quedan: `att.TimesheetAcknowledgement` es append-only y sus entradas están en la cadena, que no se reescribe. Las versiones quedan `NoResponse`, que es el estado correcto tras el plazo. Antes de revertir, dejar que el _dispatcher_ procese los `TimesheetRespondedV1` pendientes (no tienen consumidor, así que se marcan al momento). Uno que quede pendiente al revertir es un tipo desconocido: se reintenta hasta volverse _poison_ y dispara la alerta, que se atiende sin perder datos. Para pausar sin revertir: quitar el trabajo recurrente `timesheet-deadline` de Hangfire, que lo pausa solo hasta el siguiente arranque del _worker_ (`TimesheetDeadlineSchedule.StartAsync` lo vuelve a registrar). Una pausa durable necesita un despliegue que no registre el horario en `AddAttendanceWorker` (MINOR `4987832267`, cerrado en §6). Las versiones vencidas mientras tanto quedan `Pending` hasta la siguiente corrida, y la máquina ya rechaza las respuestas fuera de plazo (`SUPUESTO` de §1), así que nadie puede responderlas tarde. Revertir solo el MINOR del barrido devuelve la falla horaria cuando `week_start_day` cambie de vigencia.

## 6. API del trabajador (parte 28e-1)

El trabajador responde su resumen. `POST /api/v1/me/timesheets/{timesheetId}/acknowledge` ("Estoy de acuerdo") y `POST …/object` ("Objetar", con al menos un día) responden una versión una sola vez, dentro de su plazo y sobre el hash que el trabajador vio. Cada respuesta escribe en una sola transacción el estado de la versión, la fila de `att.TimesheetAcknowledgement` (el usuario del trabajador, sin dispositivo en la web, con el compromiso de su IP), su entrada `TimesheetAcknowledged` en la cadena, el caso de objeción para RH cuando objeta (D29), `TimesheetRespondedV1` y, al objetar, `TimesheetObjectionCaseOpenedV1` por el _outbox_, y la entrada de la bitácora. Nunca deja una aceptación tácita (D14): solo el trabajador escribe `Acknowledged`. Los dos `GET` van en **28e-2** (ver el tamaño). No hay migración, tablas nuevas ni handlers ARCO nuevos: 28c ya cubre las tres tablas. Esta parte también cierra los dos MINOR de la revisión de #501 (§4 y §5).

**Tamaño:** contra `main` con 28d-2 (`eca18290`), 1 149 líneas agregadas a mano, sin migración: 498 de código, 538 de pruebas y 113 de esta nota (39 borradas). Aparte, 760 líneas generadas (420 de `openapi/v1.json` y 340 del cliente). El plan pedía las cuatro rutas en una parte, pero no cabían en ~1 500 líneas, así que se parte como decía el encargo: **28e-1** (este PR) los dos comandos, los dos `POST`, el caso, los eventos, OpenAPI, el cliente, la suite de aislamiento y los dos MINOR; **28e-2** los dos `GET` (`/me/timesheets` y `/me/timesheets/{id}`, con el contenido de la versión vigente y la evidencia de las anteriores).

| Qué | Dónde | Cómo |
|---|---|---|
| Los comandos | `Timesheets/AnswerTimesheet.cs` (`AcknowledgeTimesheetCommand`, `ObjectTimesheetCommand`, sus validadores y `TimesheetAnswers`) | El trabajador es el registro de empleado de la persona autenticada, nunca un parámetro. Lee la semana de la versión entre las suyas (la de otro trabajador o una que no existe es `404`, sin decir que existe), toma el candado de la semana (`TimesheetLocks.Week`, el mismo de la emisión y del vencimiento), relee la versión con seguimiento y decide con `TimesheetMachine.Acknowledge` u `Object` y el reloj confiable. Al objetar, las fechas salen de `TimesheetObjectionCases.Open`: ordenadas y sin repetir. Encadena `TimesheetAcknowledged` con el cuerpo de 06 §5.3 (`TimesheetLedger.AcknowledgedBody`, `deviceId` nulo) y el empleador de la semana, deja la versión con su estado, `UpdatedAtUtc` y `UpdatedByUserId`, agrega la respuesta (`ActorKind = User`, `ActorUserId`, `IpCommitment`, `LedgerSeq`) y, al objetar, el caso `Open` con sus fechas. Publica los eventos y escribe al final la bitácora (`TimesheetAcknowledged` o `TimesheetObjected`, `Status` de `Pending` al nuevo, con la sal del compromiso de la IP). |
| Las respuestas de error | `TimesheetAnswers.Refused` | Versión reemplazada u otro hash → `409 TimesheetContentMismatch`. Ya respondida o plazo vencido → `422 InvalidStateTransition`, aunque `TimesheetDeadlineJob` aún no escriba su `NoResponse`. Candado de la semana sin llegar en 10 s → `409 TimesheetBusy`, sin escribir nada. Cuerpo fuera de forma → `400 ValidationFailed` por campo (`contentSha256` de 43 caracteres base64url = 32 bytes; `days` de 1 a 7, cada uno `uuuu-MM-dd` dentro de la semana). |
| Los endpoints | `Timesheets/TimesheetEndpoints.cs` | `Timesheets_Acknowledge` y `Timesheets_Object`, etiqueta `API-Timesheets`, permiso `Timesheet.RespondOwn` (en la matriz solo `EMP`), `RequireIdempotencyKey` (misma llave y cuerpo → la misma respuesta; misma llave y otro cuerpo → `422 IdempotencyKeyReused`; sin llave → `428`), `x-rf` = `RF-COR-009`, `x-sec` = `SEC-002`, `SEC-003`, `SEC-028`, `SEC-029` y `x-roles` desde la matriz. |
| El empleador | `Timesheets/TimesheetLedger.cs` (`EmployerAsync`) | La regla de §5 (`PA-028-26`) pasa del comando del vencimiento a un helper compartido, que usan el vencimiento y las respuestas. |
| Evento | `Attendance.Contracts/IntegrationEvents/TimesheetObjectionCaseOpenedV1.cs` | `(ObjectionCaseId, TimesheetId, EmployeeId, WeekStart)`: solo ids y una fecha (07 §5.2). Se declara sin consumidor (ADR-IMP-008), igual que `TimesheetRespondedV1`, que ya existía y ahora sale también con `Acknowledged` y `Objected`. |
| OpenAPI y cliente | `openapi/v1.json`, `packages/api-client/src/generated/**` | Las dos operaciones con sus esquemas; el cliente se regeneró con `pnpm --filter @jornada/api-client generate`. |
| Registro y soporte | `AttendanceModule.cs`, `WorkdayEndpoints.Person` (ahora `internal`), `TestDatabase.AddTimesheetAsync`, `WorkdayReadServices`, `WorkdayWorld.OtherEmployments`, TST-050 | El servicio y el evento en `AddAttendanceModule` y las rutas en `MapAttendanceEndpoints`. Las composiciones de prueba solo de Attendance rechazan `IAuditTrail` e `IAuditActorAccessor` como los demás puertos que no usan. Las dos operaciones entran a los _fixtures_ de TST-050 (matriz de permisos y aislamiento entre tenants, `CallerIsAWorker`) y a la lista de SEC-003 de `Tst050Tests`. |
| El MINOR `4987832267` | §4 y §5 (Rollback) | Quitar el trabajo recurrente de Hangfire lo pausa solo hasta el siguiente arranque del _worker_, porque `StartAsync` lo vuelve a registrar. Una pausa durable necesita un despliegue que no registre el horario en `AddAttendanceWorker`. |
| El MINOR `4987836418` | `TimesheetDeadlineTests.PA_028_26_…`, `WorkdayWorld` | La prueba ahora tiene la relación que cubría la semana (terminada después con último día anterior), una relación anterior con otro empleador y una recontratación con un tercero desde el 20 de marzo de 2027. Comprueba que las dos entradas llevan el empleador de la que cubría la semana. Con dos relaciones, `FirstOrDefault` no se distinguía de `LastOrDefault`, así que se agregó la anterior. |

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **Ya respondida y plazo vencido dan `422 InvalidStateTransition`** (`PA-028-30`). 07 API-Timesheets da 422 fuera de plazo y la máquina da el mismo veredicto en los dos casos. El catálogo de 07 §1.3 da 409 a ese código, y hay que conciliarlo.
- `SUPUESTO:` **La objeción guarda solo las fechas** (`PA-028-5` y `PA-028-19` siguen abiertas). Sin catálogo de `reasonCode` ni almacén de notas (`att.AttendanceNote`), el cuerpo acepta solo `contentSha256` y `days[].date`. `reasonCode`, `comment` y `punchId` dan `400`, como `Corrections_Create` con `objectionCaseId`. No se inventa catálogo ni se guarda texto libre. Agregarlos después amplía el cuerpo sin romper a nadie.
- `SUPUESTO:` **La evidencia es la de la aceptación de una corrección (RN-161):** el usuario del trabajador, el hash visto, la hora confiable y `IpCommitment = HMAC-SHA256(sal, IP canónica)` (ADR-004) con la sal de la entrada de la bitácora, que conserva la IP un año. Por eso la respuesta escribe en `IAuditTrail` las acciones `TimesheetAcknowledged` y `TimesheetObjected` (`PA-028-31`). La web no lleva dispositivo, así que `DeviceId` es nulo en la fila y en el cuerpo. La app mandará el suyo cuando responda resúmenes (D60).
- `SUPUESTO:` **El candado de la semana sin llegar es `409 TimesheetBusy`** (`PA-028-32`), un código que no está en 07 §1.3. No escribe nada y la misma petición con la misma llave responde después. Así la respuesta y el vencimiento se turnan: lo que llega segundo lee lo que escribió el primero (`PA-028-16`).
- `SUPUESTO:` **Un hash distinto del de la versión vigente también es `409 TimesheetContentMismatch`**, no solo una versión reemplazada (07 lo describe para `Superseded`), porque el trabajador no vio lo que se guarda.
- `SUPUESTO:` **Una objeción no crea correcciones** (D29): solo abre el caso. RH las crea al resolverlo (28f, `PA-028-10`).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-COR-009, RN-188 (una respuesta por versión, sobre el hash visto, dentro de plazo), D14 | `TimesheetAnswers`, `TimesheetMachine` | `TimesheetAnswerTests.RN_188_the_worker_agrees_once_…`, `RN_188_a_superseded_version_or_another_hash_is_409_…` |
| D29 (un caso por versión objetada con sus días), `PA-028-4` | `TimesheetObjectionCases.Open`, `TimesheetObjectionCaseRecord` | `TimesheetAnswerTests.D29_an_objection_opens_one_case_…` |
| 06 ENT-TimesheetAcknowledgement, 06 §5.3, NRM-016, ADR-004 | `TimesheetLedger.AcknowledgedBody`, `IIntegrityLedger.AppendAsync`, `IpCommitment` | `RN_188_the_worker_agrees_once_…` (fila, cuerpo exacto, `ChainVerifier`, compromiso de la IP), `D29_…` |
| 07 API-Timesheets, `Idempotency-Key` | `TimesheetEndpoints`, `RequireIdempotencyKey` | `RN_188_the_worker_agrees_once_…` (repetición e `IdempotencyKeyReused`), `SEC_003_…` (`428`) |
| `PA-028-16` (respuesta contra vencimiento) | `TimesheetLocks.Week` | `PA_028_16_an_answer_waits_for_the_lock_…`, `PA_028_16_an_answer_that_waited_for_the_lock_decides_with_what_the_holder_wrote_…`, `TimesheetDeadlineTests.PA_028_16_…` |
| AI-01 §4 inv. 2 (todo o nada) | `TimesheetAnswers` | `An_answer_whose_commit_fails_…` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | permiso `Timesheet.RespondOwn`, filtro por el empleado de la persona, RLS | `SEC_003_a_summary_of_another_worker_…`, `Tst050Tests` (matriz de permisos, aislamiento y SEC-003 con las dos operaciones) |
| 07 §5.2 (`TimesheetRespondedV1`, `TimesheetObjectionCaseOpenedV1`), ADR-IMP-008 | `AttendanceModule` | `RN_188_…`, `D29_…`, `WorkerIntegrationEventsTests` (Api.Tests) |
| AI-01 §4 inv. 9 (sin datos personales en logs) | sin logs nuevos | `TimesheetAnswerTests` (`NamesNothing`: ni el empleado ni las fechas en los logs) |
| `PA-028-26` (MINOR `4987836418`) | `TimesheetLedger.EmployerAsync` | `TimesheetDeadlineTests.PA_028_26_…` |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.

### Pruebas

- `tests/Jornada.IntegrationTests/TimesheetAnswerTests.cs` (7 pruebas, 8 casos, SQL Server en Testcontainers con la API, Identity e Integrity reales, reloj fijo y `X-Forwarded-For` tras el _gateway_):
  - De acuerdo: `200 Acknowledged`; la misma llave repite la respuesta y con otro cuerpo da `IdempotencyKeyReused`; la versión, la fila (usuario, sin dispositivo, `LedgerSeq`, hash), la bitácora con su cambio y el compromiso de la IP con su sal, la entrada con el cuerpo exacto y el empleador, `ChainVerifier` válido y un `TimesheetRespondedV1`. Una segunda respuesta da 422 y no escribe. Los logs no nombran nada.
  - Objeción: `Objected`, el caso `Open` con las fechas ordenadas y sin repetir, los dos eventos, la bitácora y ninguna corrección.
  - Versión reemplazada u otro hash → 409; plazo vencido → 422; el último milisegundo del plazo responde.
  - Versión de otro trabajador del mismo tenant o inexistente → 404; cuerpos fuera de forma (sin hash, hash con relleno, sin días, ocho días, fecha mal escrita o fuera de la semana, `reasonCode`, `comment`) → 400; sin llave → 428. Nada escrito.
  - Con el candado de la semana tomado por otra conexión: `409 TimesheetBusy`, nada escrito; al soltarlo, la misma petición responde.
  - La respuesta que espera el candado mientras quien lo tiene cierra la versión (`NoResponse` como el vencimiento, o `Superseded` como una versión nueva) decide con lo que este escribió: `422 InvalidStateTransition` o `409 TimesheetContentMismatch`, sin fila, entrada, caso ni evento (MINOR `5020957107` de la revisión de este PR).
  - Una falla al confirmar después de guardar todo: 500, sin estado, respuesta, entrada, caso, evento ni bitácora; el reintento responde.
- `TimesheetDeadlineTests.PA_028_26_…` (MINOR `4987836418`): tres relaciones, ver arriba.
- `Tst050Tests`: las dos operaciones nuevas en la matriz de permisos (solo `EMP`), en el aislamiento entre tenants (`404` con el id de otro tenant) y en SEC-003.

### Mutaciones manuales

Continúan la numeración de §5. Cada una se aplicó sola, se compiló, se corrió la clase indicada y se revirtió:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 88 | Sin el candado de la semana en la respuesta | `TimesheetAnswers` | 1 (`PA_028_16_an_answer_waits_for_the_lock_…`) |
| 89 | Un acuerdo deja la versión `Objected` | `TimesheetAnswers` | 1 (`RN_188_the_worker_agrees_once_…`) |
| 90 | Una objeción no abre el caso | `TimesheetAnswers` | 3 (`D29_…`, `PA_028_16_…`, `An_answer_whose_commit_fails_…`) |
| 91 | Sin `TimesheetObjectionCaseOpenedV1` | `TimesheetAnswers` | 1 (`D29_…`) |
| 92 | `TimesheetContentMismatch` como `422` | `TimesheetAnswers.Refused` | 1 (`RN_188_a_superseded_version_or_another_hash_…`) |
| 93 | Sin el filtro por el empleado de la persona (responde el resumen de otro trabajador) | `TimesheetAnswers` | 1 (`SEC_003_…`) |
| 94 | Sin plazo (vence en `Instant.MaxValue`) | `TimesheetAnswers` | 1 (`RN_188_a_superseded_version_or_another_hash_…`: responde fuera de plazo) |
| 95 | La bitácora sin la sal del compromiso de la respuesta | `TimesheetAnswers` | 1 (`RN_188_the_worker_agrees_once_…`) |
| 96 | Sin `TimesheetRespondedV1` | `TimesheetAnswers` | 5 |
| 97 | El caso y la entrada con las fechas tal como llegan (sin ordenar ni quitar repetidas) | `TimesheetAnswers` | 1 (`D29_…`) |
| 98 | Sin el filtro `HireDate <= week.End` en la relación de respaldo (MINOR `4987836418`) | `TimesheetLedger.EmployerAsync` | 1 (`TimesheetDeadlineTests.PA_028_26_…`) |
| 99 | `FirstOrDefault` en lugar de `LastOrDefault` | `TimesheetLedger.EmployerAsync` | 1 (`PA_028_26_…`) |
| 100 | La relación vigente hoy (la abierta) en lugar de la que cubría la semana | `TimesheetLedger.EmployerAsync` | 1 (`PA_028_26_…`) |
| 101 | La versión se lee antes de tomar el candado y se decide con esa lectura | `TimesheetAnswers` | 2 (los dos casos de `PA_028_16_an_answer_that_waited_for_the_lock_…`) |

Ninguna sobrevivió. Las 88 a 97 y la 101 corren `TimesheetAnswerTests` y las 98 a 100 `TimesheetDeadlineTests`.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (634), `Jornada.Api.Tests` (313, con `WorkerIntegrationEventsTests` y la validación del contenedor), `Jornada.ArchitectureTests` (241, con R8) y `Jornada.Modules.Compliance.Tests` (503): sin fallas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"`, en una sola corrida de 231 pruebas: `TimesheetAnswerTests`, `TimesheetDeadlineTests`, `TimesheetIssuingTests`, `TimesheetSchemaTests`, `Tst050Tests`, `CorrectionAcceptanceTests`, `WorkdayEndToEndTests`, `ArcoAccessExportTests`, `AttendanceSchemaTests`, `RecalculateWorkdayTests`, `RecalcQueueTests`, las seis clases `MissingPunch*`, `EscalatedOccurrencesTests`, `DailyFactReconciliationTests` y `ReportingDailyFactTests`: todas correctas.
- `dotnet format whitespace --verify-no-changes --include` sobre los `.cs` tocados: sin cambios.
- Web: `pnpm -r typecheck`, `pnpm -r lint`, `pnpm run format:check` y la regeneración del cliente sin diferencias. `pnpm -r test`: todo correcto salvo `apps/web/src/pages/verify/zip.test.ts` ("Deflate with bytes after its end"), que falla con Node 22 (el entorno no tiene Node 24, que pide `engines`) y no toca nada de este PR.
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py --base origin/main --head HEAD` (0 migraciones nuevas) y `check_conventional_commits.py` con el título `[BLK-F1-028] API del trabajador del resumen semanal (28e-1)`: OK. `openapi/v1.json` y el cliente regenerado: sin diferencias tras compilar y volver a generar.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **07 §1.3:** conciliar `InvalidStateTransition` (409 en el catálogo, 422 en API-Timesheets fuera de plazo y para una versión ya respondida) (`PA-028-30`), y agregar `TimesheetBusy` (409) o decir qué código da una respuesta que no consigue el candado de la semana (`PA-028-32`).
- **07 API-Timesheets:** que `409 TimesheetContentMismatch` cubre también un hash distinto del de la versión vigente; el cuerpo de la objeción mientras no haya catálogo de `reasonCode` (`PA-028-5`) ni notas (`PA-028-19`).
- **06 ENT-AuditEntry:** las acciones `TimesheetAcknowledged` y `TimesheetObjected`, y que la respuesta del trabajador guarda `IpCommitment` con la sal de esa entrada (`PA-028-31`).
- **07 §5.2:** los campos de `TimesheetObjectionCaseOpenedV1` (`objectionCaseId`, `timesheetId`, `employeeId`, `weekStart`).

### Rollback

Revertir el PR. No hay migración. Las respuestas ya escritas se quedan: `att.TimesheetAcknowledgement` es append-only y sus entradas están en la cadena, que no se reescribe. Las versiones quedan `Acknowledged` u `Objected` y los casos `Open`, que 28f atenderá. Antes de revertir, dejar que el _dispatcher_ procese los `TimesheetRespondedV1` y `TimesheetObjectionCaseOpenedV1` pendientes (no tienen consumidor, así que se marcan al momento). Uno que quede pendiente al revertir es un tipo desconocido: se reintenta hasta volverse _poison_ y dispara la alerta, que se atiende sin perder datos. Sin las rutas, las versiones `Pending` vencen como `NoResponse` con §5. El cliente regenerado pierde las dos operaciones, que nadie usa todavía (28g).

## 7. Lecturas del trabajador (parte 28e-2)

El trabajador lee su resumen. `GET /api/v1/me/timesheets?status=&from=` lista las versiones de su expediente y `GET /api/v1/me/timesheets/{timesheetId}` trae una con el documento que se le mostró y el `contentSha256` que mandan las respuestas de §6. Son lecturas sin seguimiento (`AsNoTracking`) por el id de su expediente y nada más: el tenant lo acotan el filtro de EF y RLS. No hay migración, tablas, permisos ni handlers ARCO nuevos. La parte también cierra el MINOR `5021702515` de la revisión de #508 (§6).

**Tamaño:** contra `main` con 28e-1 (`55955145`), 924 líneas agregadas a mano, sin migración: 436 de código, 394 de pruebas y 94 de esta nota (10 borradas). Aparte, 1 389 líneas generadas: 799 de `openapi/v1.json` (102 borradas, casi todas por cómo `git diff` acomoda las rutas nuevas) y 590 del cliente.

| Qué | Dónde | Cómo |
|---|---|---|
| La lista | `Timesheets/ReadTimesheets.cs` (`ListMyTimesheetsQuery`, su validador, `TimesheetReadHandler`) | Todas las versiones del expediente de la persona, también las reemplazadas, por semana descendente y, en cada semana, por número descendente: la vigente va antes que las que reemplazó. `status` repetible (los cinco estados de RN-188); `from` (`aaaa-mm-dd`, de 2000 a 2099) deja las semanas que terminan ese día o después. Páginas de 1 a 200 (50 por omisión) con `NameCursor`, cuya llave es la semana y el número de la última versión, ligada a los filtros: un cursor de otra lista da `400`. Cada elemento: id, semana, número, estado, entrega, plazo y la versión que la reemplazó. Sin expediente, la lista viene vacía. |
| El detalle | `TimesheetReadHandler`, `TimesheetReads.Shown` | La versión de otro trabajador, de otro tenant o que no existe da el mismo `404`. `content` es el documento de la forma 1 (`TimesheetCanonical.Document`) leído miembro por miembro: `ContentJson` se descomprime, se compara con `ContentSha256` y se lee sin miembros desconocidos ni faltantes. Lo que no cuadre da 500 y nunca se muestra como lo que vio el trabajador. `contentSha256` va en base64url sin relleno, la forma que piden los `POST`. Además: semana, número, estado, generación, entrega, `responseDueAt`, `supersededById`, `answer` (respuesta, hora y fechas objetadas) y `objectionCase` (id y estado). |
| Los endpoints | `Timesheets/TimesheetEndpoints.cs` | `Timesheets_ListMine` y `Timesheets_GetMine`, etiqueta `API-Timesheets`, permiso `Timesheet.View`, cuota `read` (`RateLimitPolicies.Read`), `no-store`, `x-rf` = `RF-COR-009` y `x-sec` = `SEC-002`, `SEC-003`, `SEC-028`, `SEC-029`. |
| OpenAPI y cliente | `openapi/v1.json`, `packages/api-client/src/generated/**` | Las dos operaciones con sus esquemas (`TimesheetPage`, `TimesheetDetail` y las vistas del documento); el cliente se regeneró con `pnpm --filter @jornada/api-client generate`. |
| Soporte de pruebas | `TestDatabase.AddTimesheetAsync`, TST-050 | El ayudante acepta los bytes canónicos del documento (`content`). Las dos operaciones entran a los _fixtures_ de TST-050 (la lista sin ids; el detalle con una versión del que llama, `CallerIsAWorker`) y el detalle a la lista de SEC-003 de `Tst050Tests`. |
| El MINOR `5021702515` | §6 | La viñeta de `TimesheetAnswerTests.cs` dice "7 pruebas, 8 casos" y el resumen de las mutaciones incluye la 101 con `TimesheetAnswerTests`. |
| El MINOR `5022833044` de la revisión de #510 (cerrado en 28f-1a, §8) | `TimesheetReadTests` | Una prueba guarda el documento que arma el generador real (`TimesheetCanonical.Document(content, version, new ChainCut(…))`, con la cabeza de la cadena no nula) en lugar del escrito a mano, y comprueba que el JCS de `content` que devuelve `GET /me/timesheets/{id}` da su `contentSha256` y que el documento lleva exactamente los miembros de la forma 1. La mutación 130 (un miembro más en el documento canónico) la pone en rojo. |

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **Las lecturas del trabajador toman `Timesheet.View`** (`PA-028-33`). 07 se las da a "EMP" y la matriz no tiene un permiso propio para ellas. `Timesheet.View` es la que la matriz da al trabajador sobre lo suyo (S), igual que `GET /me/corrections` toma `Correction.View`. Por eso `x-roles` incluye a los demás roles que la tienen, pero cada quien lee aquí solo los resúmenes de su propio expediente. Los de otros llegan con `GET /timesheets` (28f).
- `SUPUESTO:` **La lista trae todas las versiones, también las reemplazadas, de la semana más reciente a la más antigua y de la versión más nueva a la más vieja; `from` deja las semanas que terminan ese día o después** (`PA-028-34`). 07 no da orden ni dice qué filtra `from`. La versión reemplazada es la evidencia de lo mostrado (RN-169) y el trabajador puede ver su historia. La semana que contiene `from` se lista.
- `SUPUESTO:` **El detalle trae también `answer`, `objectionCase` y `supersededById`, aunque 07 solo nombra el contenido, el hash, la versión y el plazo** (`PA-028-35`). UX-024 muestra "Objeción en revisión por RH", "Sin respuesta" y el aviso de una versión nueva. Son datos del propio trabajador, sin nadie más: ni quién de RH tomó el caso ni el compromiso de la IP. La respuesta no lleva comentario ni `reasonCode` mientras sigan abiertas `PA-028-5` y `PA-028-19`.
- `SUPUESTO:` **`content` es el documento tal como se hasheó, con sus miembros tipados**, y no un texto. Así el cliente generado lo describe, y su JCS da el `contentSha256`, como lo comprueba la prueba con el verificador de referencia. Un documento de otra forma (`v` ≠ 1) da 500 hasta que exista su lector, en lugar de mostrar una parte (§1: una forma nueva lleva su propio lector).
- `SUPUESTO:` **Una versión reemplazada, respondida o vencida se lee igual que una pendiente.** Su estado dice que ya no admite respuesta (RN-188).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-COR-009, RN-169 (el contenido por día y su hash), RN-188 (la respuesta sobre el hash visto) | `TimesheetReadHandler`, `TimesheetReads.Shown` | `TimesheetReadTests.RN_169_the_worker_reads_the_version_as_it_was_hashed_…` (JCS del verificador de referencia, y lectura → acuerdo con ese hash → 200) |
| RN-169 (versiones como evidencia), RN-188, D14, D29 | `TimesheetDetail` (`answer`, `objectionCase`, `supersededById`) | `RN_188_an_objected_a_superseded_and_an_expired_version_stay_readable_…` |
| 07 API-Timesheets, 07 §1.5 (cursor) | `ListMyTimesheetsQuery`, `TimesheetReads` | `RN_169_the_list_holds_only_the_own_versions_…` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | `Timesheet.View`, filtro por el expediente de la persona, RLS | `SEC_003_a_version_of_another_worker_…`, `Tst050Tests` (matriz, aislamiento entre tenants, SEC-003 y el UUID vacío) |
| 07 §1.7 y §1.10 (cuota `read`, `no-store`) | `TimesheetEndpoints` | `OpenApiDocumentTests.The_reads_of_the_weekly_summary_of_the_worker_…`, `TimesheetReadTests` (`Cache-Control`) |
| AI-01 §4 inv. 9 (sin datos personales en logs) | sin logs nuevos | `TimesheetReadTests` (`NamesNothing`) |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt` (RF-COR-009 se cierra en 28j).

### Pruebas

- `tests/Jornada.IntegrationTests/TimesheetReadTests.cs` (4 pruebas, SQL Server en Testcontainers con la API e Identity reales y reloj fijo). Las versiones se guardan con un documento de la forma 1 en bytes canónicos de `Jornada.Verifier.Jcs`, una implementación distinta de la del servidor:
  - Detalle completo; el JCS de `content` da su `contentSha256`; con ese hash, el acuerdo responde 200 y el detalle muestra después `Acknowledged` y su respuesta. `Cache-Control: no-store`. Los logs no nombran nada.
  - Una versión objetada trae su respuesta con las fechas ordenadas y su caso `Open`. Una reemplazada se lee con la versión que la reemplazó y su documento, y una vencida como `NoResponse`.
  - Lista: solo las versiones propias (no la de otro trabajador del tenant), en orden; dos páginas con cursor; `status` simple y repetido; `from` en el último día de una semana y en el primero de la siguiente; `400 ValidationFailed` con un cursor de otros filtros, un cursor inválido, un estado inexistente, una fecha mal escrita o fuera de 2000–2099 y `limit` 0 o 201.
  - La versión de otro trabajador o inexistente da 404; quien no tiene expediente tiene la lista vacía y no lee la de otro.
- `OpenApiDocumentTests.The_reads_of_the_weekly_summary_of_the_worker_…`: permiso, `x-rf`, `x-sec`, cuota `read` y `no-store` de las dos operaciones.
- `Tst050Tests`: las dos operaciones en la matriz de permisos y el detalle en el aislamiento entre tenants (404 con el id de otro tenant), en SEC-003 y con el UUID vacío.

### Mutaciones manuales

Continúan la numeración de §6. Cada una se aplicó sola, se compiló sin errores, se corrió la clase indicada y se revirtió:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 102 | Sin el filtro por el expediente en el detalle (lee la versión de otro trabajador) | `TimesheetReadHandler` | 1 (`SEC_003_…`) |
| 103 | Sin el filtro por el expediente en la lista | `TimesheetReadHandler` | 2 (`RN_169_the_list_…`, `SEC_003_…`) |
| 104 | Otro hash en `contentSha256` (el de los bytes comprimidos) | `TimesheetReadHandler` | 1 (`RN_169_the_worker_reads_…`) |
| 105 | Las versiones de una semana de la más vieja a la más nueva | `TimesheetReadHandler` | 1 (`RN_169_the_list_…`) |
| 106 | El cursor repite la última versión de la página (`<=`) | `TimesheetReadHandler` | 1 (`RN_169_the_list_…`) |
| 107 | `from` deja fuera la semana que lo contiene | `TimesheetReadHandler` | 1 (`RN_169_the_list_…`) |
| 108 | El detalle sin la cuota `read` | `TimesheetEndpoints` | 1 (`OpenApiDocumentTests.The_reads_of_the_weekly_summary_…`) |
| 109 | La lista sin `no-store` | `TimesheetEndpoints` | 1 (`RN_169_the_list_…`) |
| 110 | El detalle lee la respuesta de otra versión | `TimesheetReadHandler` | 2 (`RN_169_the_worker_reads_…`, `RN_188_…`) |
| 111 | El cursor sin el filtro `status` | `TimesheetReads.Filters` | 1 (`RN_169_the_list_…`) |
| 112 | La lista sin las versiones reemplazadas | `TimesheetReadHandler` | 1 (`RN_169_the_list_…`) |
| 113 | El detalle lee el caso de otra versión | `TimesheetReadHandler` | 1 (`RN_188_…`) |

Ninguna sobrevivió. La 108 corre `Jornada.Api.Tests`; las demás, `TimesheetReadTests`.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (634), `Jornada.Api.Tests` (314), `Jornada.ArchitectureTests` (241) y `Jornada.Modules.Compliance.Tests` (503): sin fallas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"`, en una sola corrida de 50 pruebas: `TimesheetReadTests`, `TimesheetAnswerTests`, `TimesheetDeadlineTests`, `TimesheetIssuingTests`, `TimesheetSchemaTests` y `Tst050Tests`: todas correctas.
- `dotnet format whitespace --verify-no-changes --include` sobre los `.cs` tocados: sin cambios.
- Web: `pnpm -r typecheck`, `pnpm -r lint`, `pnpm run format:check` y la regeneración del cliente sin diferencias. `pnpm -r test`: todo correcto salvo `apps/web/src/pages/verify/zip.test.ts` ("Deflate with bytes after its end"), que falla con Node 22 (el entorno no tiene Node 24, que pide `engines`) y no toca nada de este PR. En una corrida, `packages/ui-web` (`ConfirmWithReasonDialog`) falló bajo carga y pasó al repetirla, sola y con todo el _workspace_.
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py --base origin/main --head HEAD` (0 migraciones nuevas) y `check_conventional_commits.py` con el título `[BLK-F1-028] Lecturas del trabajador del resumen semanal (28e-2)`: OK. `openapi/v1.json` y el cliente regenerado: sin diferencias tras compilar y volver a generar.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **07 API-Timesheets:** el permiso de las lecturas del trabajador (`Timesheet.View` sobre lo propio, `PA-028-33`); el orden de `GET /me/timesheets`, si incluye las versiones reemplazadas, qué filtra `from` y su paginación por cursor (`PA-028-34`); y los campos del detalle además de los que nombra (`content` con su forma, `answer`, `objectionCase`, `supersededById`, `generatedAt` y `deliveredAt`, `PA-028-35`).

### Rollback

Revertir el PR. No hay migración ni datos escritos: las dos rutas solo leen. El cliente regenerado pierde las dos operaciones, que nadie usa todavía (28g). Las respuestas de §6 siguen funcionando con el hash que el trabajador obtenga por otro medio. En la práctica, hasta 28g solo lo obtienen las pruebas.

## 8. Lecturas de RH (parte 28f-1a)

RH y los jefes leen el avance de una semana, y RH los casos de objeción. `GET /api/v1/timesheets?weekStart=&status=&workSiteId=` da los conteos de MET-046 (los de `TimesheetConformity`, 28a) sobre la última versión de cada trabajador que quien llama alcanza hoy con `Timesheet.View`, y esas versiones por páginas. `GET /api/v1/timesheet-objection-cases?status=` y `GET /api/v1/timesheet-objection-cases/{caseId}` dan los casos de los trabajadores que alcanza con `Timesheet.Manage`. Son lecturas sin seguimiento (`AsNoTracking`); el tenant lo acotan el filtro de EF y RLS, y el alcance, `IScopeResolver` con `IEmployeeScopeFilter`, como `GET /corrections`. No hay migración, tablas, permisos, eventos, entradas en la cadena ni handlers ARCO nuevos. `/assign` y `/resolve` quedan en 28f-1b y el enlace de las correcciones en 28f-2 (plan, punto 6). La parte también cierra el MINOR `5022833044` de la revisión de #510 (§7).

**Tamaño:** contra `main` (`0d772da2`), 1 414 líneas agregadas a mano, sin migración: 687 de código, 607 de pruebas y 120 de esta nota (14 borradas). Aparte, las líneas generadas de `openapi/v1.json` y del cliente (ver "Comandos y evidencia").

| Qué | Dónde | Cómo |
|---|---|---|
| El avance | `Timesheets/ReadTimesheetProgress.cs` (`ListTimesheetProgressQuery`, su validador, `TimesheetProgressHandler`) | `weekStart` obligatorio (`aaaa-mm-dd`, de 2000 a 2099), igual al `WeekStart` de las versiones. Los trabajadores son los que alcanza hoy el ámbito de quien llama (`EmployeesAsync`: todo el tenant, su equipo vigente o su centro) y que, además, ese ámbito alcanza en alguna fecha de la semana (`TimesheetWeekReach`, D63 DD-1): fuera de eso no cuentan ni se listan. Con `workSiteId`, solo los adscritos hoy a ese centro (`EmployeeScope.Within`); un centro que el tenant no tiene, o el UUID vacío, da `404`. De cada trabajador se toma la última versión de la semana. Su estado efectivo es el de MET-046: una `Pending` con el plazo vencido cuenta y se muestra `NoResponse` aunque `TimesheetDeadlineJob` no la haya escrito todavía (D14). "Alguna versión confirmada" se lee de las respuestas, porque una versión reemplazada guarda `Superseded`. Los días objetados son los de la respuesta de la última versión objetada. `counts` = `issued`, `pending`, `acknowledged`, `objected`, `noResponse`, `closed` (el denominador `G`), `acknowledgedAnyVersion` y `objectedDates`; los porcentajes los calcula quien los muestra y nada se redondea. `status` (repetible: `Pending`, `Acknowledged`, `Objected`, `NoResponse`) filtra los elementos, nunca los conteos. Páginas de 1 a 200 (50 por omisión) con `NameCursor` por id del trabajador, ligado a los filtros. Cada elemento: versión, trabajador con su nombre, número, estado efectivo, entrega, plazo y el caso que abrió su objeción. |
| Los casos | `Timesheets/ReadObjectionCases.cs` (`ListObjectionCasesQuery`, `GetObjectionCaseQuery`, `ObjectionCaseReadHandler`) | Los casos de los trabajadores en el alcance de hoy cuya semana también alcanza (`TimesheetWeekReach`; la lista los descarta mientras lee por tramos, así que cada página sigue con su tamaño), del abierto más reciente al más antiguo (`CreatedAtUtc` y el id, con un cursor de esas dos llaves ligado a los filtros); `status` repetible (`Open`, `InProgress`, `Resolved`). Cada caso: id, versión, trabajador con su nombre, semana, fechas objetadas, estado, quién de RH lo tomó (id y nombre de su membresía, o `null` si ya no es miembro), apertura, cierre y código de resolución. El detalle agrega la versión objetada tal como está ahora (número, estado, `contentSha256` y la que la reemplazó). Un caso de un trabajador fuera del alcance, de otro tenant o que no existe da el mismo `404`. |
| El cruce con la semana (D63 DD-1) | `Timesheets/TimesheetWeekReach.cs`, `Workdays/WorkdayReach.cs` (`ReachesOn`, `ForScopeAsync`) | Las mismas reglas que las jornadas de `GET /employees/{id}/workdays`: el jefe del día (equipo), el empleador, el centro, el departamento (con su subárbol) y los equipos de la fecha, leídos de `IOrganizationQueries.GetEmployeePlacementsAsync` porque el resumen no guarda estructura propia. `WorkdayReach` se factorizó: lee una vez la cadena del jefe y los subárboles de departamentos (`ForScopeAsync`) y cada trabajador agrega sus asignaciones; `ReachesOn(date)` toma la estructura de la fecha. Para todo el tenant no se lee nada. Una lectura de asignaciones por trabajador, guardada mientras dura la petición. |
| Los endpoints | `Timesheets/TimesheetEndpoints.cs` | `Timesheets_Progress` (`Timesheet.View`, `x-rf` = `RF-COR-009`, `RF-REP-010`), `TimesheetObjectionCases_List` y `TimesheetObjectionCases_Get` (`Timesheet.Manage`, `x-rf` = `RF-COR-009`). Las tres con etiqueta `API-Timesheets`, cuota `read`, `no-store` y `x-sec` = `SEC-002`, `SEC-003`, `SEC-028`, `SEC-029`. `x-roles` sale de la matriz. |
| Ayudantes de lectura | `Timesheets/ReadTimesheets.cs` (`TimesheetReads.CheckPage`, `TimesheetReads.Employee`) | El tamaño de página y el cursor de las dos listas de RH, y el trabajador con su nombre de Organization (uno sin nombre es un dato inconsistente del tenant y da 500, nunca un nombre vacío). |
| OpenAPI y cliente | `openapi/v1.json`, `packages/api-client/src/generated/**` | Las tres operaciones con sus esquemas (`TimesheetProgress`, `ObjectionCasePage`, `ObjectionCaseDetail` y sus vistas); el cliente se regeneró con `pnpm --filter @jornada/api-client generate`. |
| Soporte de pruebas | `TestDatabase.AddTimesheetAnswerAsync`, TST-050 | El ayudante escribe la respuesta de una versión y, con una objeción, su caso en el estado que se pida. Las tres operaciones entran a los _fixtures_ de TST-050: el avance con la semana y el centro de un trabajador sembrado, la lista sin ids y el detalle con un caso sembrado. El avance y el detalle entran a la lista de SEC-003 de `Tst050Tests`. |
| El MINOR `5022833044` | `TimesheetReadTests`, §7 | La prueba con el documento del generador real y la cabeza de la cadena, y su fila en §7. |

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **La parte 28f-1 se divide en 28f-1a (lecturas) y 28f-1b (`/assign` y `/resolve`)** (plan, punto 6). Las dos escrituras necesitan `att.AttendanceEvent` y `att.AttendanceNote` (06 §3.7, `PA-028-15` opción a, `PA-028-40`), que no existen. Crearlas con su migración, RLS, clases de tabla, handlers ARCO e inventario no cabe junto con las lecturas en ~1 500 líneas.
- `SUPUESTO:` **El avance toma `Timesheet.View` y cada quien lo lee en su alcance** (`PA-028-36`). La fila de 07 da el avance a MGR, HR, ADM, PAY y AUD. La matriz da `Timesheet.View` además al trabajador (S) y a soporte, así que `x-roles` los incluye. El trabajador alcanza solo su expediente y lee el avance de su propia semana, igual que `GET /corrections`.
- `SUPUESTO:` **D63 (vinculante): el alcance de hoy cruzado con el de la semana; una semana se ve si la intersección con alguna de sus siete fechas no es vacía** (`PA-028-37`, resuelta por D63). "El jefe anterior pierde el acceso tras el traslado; el jefe nuevo ve desde la fecha efectiva y dentro de su alcance vigente." Quien no es de todo el tenant (jefes, y RH, nómina o auditoría acotados a unidades) ve a un trabajador solo si lo alcanza hoy y también en alguna fecha de esa semana, con las reglas de `WorkdayReach`. El estado, la versión y los conteos son un solo valor por semana, así que la semana del traslado la ven los dos lados en lo que cada uno alcanza hoy: el jefe nuevo la ve (y las siguientes), nunca las anteriores, y el anterior, que ya no lo alcanza hoy, ninguna. Lo mismo para los casos, por la semana del caso.
- `SUPUESTO:` **`weekStart` es obligatorio y exacto; `workSiteId` es la adscripción de hoy; `status` filtra el estado efectivo y no los conteos** (`PA-028-38`). MET-046 cuenta cada trabajador y semana una vez sobre la última versión. Un día que no es el primero de la semana de nadie no tiene resúmenes. Los conteos son los de la semana en el alcance (y el centro) para que la página y el filtro no cambien los porcentajes.
- `SUPUESTO:` **Los casos se ordenan del más reciente al más antiguo y muestran quién de RH los tomó; el detalle agrega la versión objetada** (`PA-028-39`). 07 no da orden ni campos. RH necesita saber quién tiene un caso (como las correcciones muestran quién las propuso) y qué versión se objetó (su hash y si una nueva la reemplazó). Las transiciones del caso y la explicación de `NoChangeNeeded` se agregan al detalle en 28f-1b, y sus correcciones en 28f-2.
- `SUPUESTO:` **Un centro de otro tenant o inexistente en `workSiteId` da `404`, y uno del tenant fuera del alcance da una página vacía**, igual que un trabajador fuera del alcance en `GET /corrections` no revela si existe.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-010 (D54 DD-4), MET-046, D14 (vencido sin respuesta nunca es aceptado), RN-188 (última versión) | `TimesheetProgressHandler`, `TimesheetConformity` (28a) | `TimesheetHrReadTests.RF_REP_010_HR_reads_the_counts_of_the_week_…` |
| D63 (alcance vigente del jefe; el anterior pierde acceso) | `TimesheetProgressHandler` (`EmployeesAsync`) | `D63_the_manager_reads_the_progress_of_their_current_team_only_…` |
| D63 DD-1 (el jefe nuevo desde la fecha efectiva; RH de unidad desde el traslado) | `TimesheetWeekReach`, `WorkdayReach.ReachesOn` | `D63_a_new_manager_reads_the_weeks_from_the_one_of_the_transfer_…`, `D63_HR_of_a_work_site_reads_a_transferred_worker_…` |
| RF-COR-009 (CA2 adaptado a D29), D29 | `ObjectionCaseReadHandler` | `RF_COR_009_HR_lists_the_cases_of_objection_…` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | `Timesheet.View` / `Timesheet.Manage`, alcance, RLS | `SEC_003_HR_of_a_work_site_reads_only_its_cases_…`, `Tst050Tests` (matriz, aislamiento entre tenants, SEC-003 y el UUID vacío) |
| 07 §1.5 (cursor), §1.7 y §1.10 (cuota `read`, `no-store`) | `TimesheetReads.CheckPage`, `TimesheetEndpoints` | `OpenApiDocumentTests.The_reads_of_the_weekly_summary_…`, `TimesheetHrReadTests` (`Cache-Control`, `400`) |
| RN-169 (el documento tal como lo arma el generador, con la cabeza de la cadena; MINOR de #510) | `TimesheetCanonical.Document`, `TimesheetReads.Shown` | `TimesheetReadTests.RN_169_the_version_the_generator_writes_with_the_head_of_the_chain_…` |
| AI-01 §4 inv. 9 y 08 (sin datos personales en logs; nada de otro tenant) | sin logs nuevos | `TimesheetHrReadTests` (`NamesNothing`), `Tst050Tests` |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.

### Pruebas

- `tests/Jornada.IntegrationTests/TimesheetHrReadTests.cs` (6 pruebas, SQL Server en Testcontainers con la API e Identity reales y reloj fijo el martes 19 de enero de 2027). El mundo: Ana con una versión reemplazada y confirmada y otra pendiente; Beto con dos fechas objetadas y su caso abierto; Ciro con el plazo vencido sin que el job lo haya escrito; Dana confirmada, y con un caso resuelto de la semana anterior; Mario jefe de Ana y Beto.
  - RH del tenant: los ocho conteos, el elemento completo de Beto, la versión 2 de Ana, Ciro `NoResponse`; `status` que filtra sin cambiar los conteos; `workSiteId`; dos páginas con cursor; otra semana; `400 ValidationFailed` sin semana, con una fecha mal escrita, con `Superseded`, con un cursor de otros filtros y con `limit` 201; `404` con un centro inexistente y con el UUID vacío; `no-store`; logs sin nombres.
  - El jefe: solo su equipo y sus conteos; un centro fuera del equipo da una página vacía; `403` en los casos; tras terminar su relación con Beto ya no lo ve; el trabajador lee solo su semana.
  - Los casos: orden, el resumen completo, `status` simple y repetido, dos páginas con cursor, `400` y el detalle con quién lo tomó, su cierre y la versión objetada con su hash; `404` con un id inexistente.
  - RH de un centro: solo su caso, `404` con el de otro centro, solo su trabajador en el avance; nómina lee el avance y no los casos.
  - Jefe nuevo (Nora desde el miércoles 13, antes Mario): no ve ni cuenta la semana del 4; ve la del 11 (la del traslado) y la del 18. Mario no ve ninguna semana de Fede.
  - RH del centro de Beto con Gabi trasladada ahí el miércoles 13: no la ve en la semana del 4 y sí en la del 11; la lista de casos trae solo el caso de la semana del 11 (también por páginas de uno, que saltan el de la semana del 4 sin quedar vacías) y el detalle del caso de la semana del 4 da `404`; RH del tenant ve los dos.
- `TimesheetReadTests.RN_169_the_version_the_generator_writes_with_the_head_of_the_chain_…` (MINOR de #510).
- `OpenApiDocumentTests.The_reads_of_the_weekly_summary_…`: permiso, `x-rf`, `x-sec`, cuota `read` y `no-store` de las cinco lecturas.
- `Tst050Tests`: las tres operaciones en la matriz de permisos; el avance y el detalle en el aislamiento entre tenants (404 con el id de otro tenant), en SEC-003 y con el UUID vacío.
- MINOR `5024313599` de la revisión de #511 (cerrado en 28f-1b-1, §9): `NamesNothing` buscaba solo a Ana, Beto, Ciro y Dana. Ahora busca el id de cada persona que siembra el mundo o una prueba y los dos nombres que devuelven las lecturas, y la mutación 138 lo prueba.

### Mutaciones manuales

Continúan la numeración de §7. Cada una se aplicó sola, se compiló con `-warnaserror`, se corrió la clase indicada y se revirtió:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 114 | Sin el filtro del alcance en el avance (todo el tenant) | `TimesheetProgressHandler` | 3 (`RF_REP_010_…`, `D63_…`, `SEC_003_…`) |
| 115 | Una `Pending` vencida se muestra y cuenta `Pending` | `TimesheetProgressHandler.Shown` | 1 (`RF_REP_010_…`) |
| 116 | `status` filtra también los conteos | `TimesheetProgressHandler` | 1 (`RF_REP_010_…`) |
| 117 | "Alguna versión confirmada" solo si la última lo está | `TimesheetProgressHandler` | 2 (`RF_REP_010_…`, `D63_…`) |
| 118 | `workSiteId` no acota a los trabajadores | `TimesheetProgressHandler` | 2 (`RF_REP_010_…`, `D63_…`) |
| 119 | La primera versión de la semana en lugar de la última | `TimesheetProgressHandler` | 3 (`RF_REP_010_…`, `D63_…`, `SEC_003_…`) |
| 120 | El cursor repite el último trabajador de la página (`>=`) | `TimesheetProgressHandler` | 1 (`RF_REP_010_…`) |
| 121 | Un centro que el tenant no tiene no da `404` | `TimesheetProgressHandler` | 1 (`RF_REP_010_…`) |
| 122 | Sin el filtro del alcance en la lista de casos | `ObjectionCaseReadHandler` | 1 (`SEC_003_…`) |
| 123 | El detalle no comprueba el alcance | `ObjectionCaseReadHandler` | 1 (`SEC_003_…`) |
| 124 | Los casos del más antiguo al más reciente | `ObjectionCaseReadHandler` | 1 (`RF_COR_009_…`) |
| 125 | El cursor de casos repite el último (`<=`) | `ObjectionCaseReadHandler` | 1 (`RF_COR_009_…`) |
| 126 | El cursor de casos sin el filtro `status` | `ObjectionCaseReadHandler.Filters` | 1 (`RF_COR_009_…`) |
| 127 | Sin el nombre de quién tomó el caso | `ObjectionCaseReadHandler` | 1 (`RF_COR_009_…`) |
| 128 | El avance sin `no-store` | `TimesheetEndpoints` | 1 (`RF_REP_010_…`) |
| 129 | La lista de casos con `Timesheet.View` en lugar de `Timesheet.Manage` | `TimesheetEndpoints` | 2 (`D63_…`, `SEC_003_…`) |
| 130 | Un miembro más en el documento canónico (MINOR de #510) | `TimesheetCanonical.Document` | 1 (`TimesheetReadTests.RN_169_the_version_the_generator_writes_…`) |
| 131 | El avance sin la cuota `read` | `TimesheetEndpoints` | 1 (`OpenApiDocumentTests.The_reads_of_the_weekly_summary_…`) |
| 132 | Sin la comprobación de las fechas de la semana (toda semana alcanzada) | `TimesheetWeekReach` | 2 (`D63_a_new_manager_…`, `D63_HR_of_a_work_site_…`) |
| 133 | El avance sin el cruce con la semana | `TimesheetProgressHandler` | 2 (`D63_a_new_manager_…`, `D63_HR_of_a_work_site_…`) |
| 134 | La lista de casos sin el cruce con la semana | `ObjectionCaseReadHandler` | 1 (`D63_HR_of_a_work_site_…`) |
| 135 | El detalle del caso sin el cruce con la semana | `ObjectionCaseReadHandler` | 1 (`D63_HR_of_a_work_site_…`) |
| 136 | `ReachesOn` toma la adscripción de hoy en lugar de la de la fecha | `WorkdayReach` | 1 (`D63_HR_of_a_work_site_…`) |
| 137 | El equipo por el jefe de hoy en lugar del jefe de la fecha | `WorkdayReach` | 1 (`D63_a_new_manager_…`) |

Ninguna sobrevivió. La 130 corre `TimesheetReadTests`, la 131 `Jornada.Api.Tests`; las demás, `TimesheetHrReadTests`. Las 136 y 137 tocan `ReachesOn`, que solo usa el resumen: `Reaches` de las jornadas no cambia.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (634), `Jornada.Api.Tests` (314), `Jornada.ArchitectureTests` (241) y `Jornada.Modules.Compliance.Tests` (503): sin fallas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"`: `TimesheetHrReadTests`, `TimesheetReadTests`, `WorkdayReadEndpointsTests` (por la factorización de `WorkdayReach`), `Tst050Tests`, `TimesheetAnswerTests`, `TimesheetDeadlineTests`, `TimesheetIssuingTests` y `TimesheetSchemaTests` (67 pruebas), y antes del cruce con la semana `ArcoAccessExportTests`: todas correctas.
- `dotnet format whitespace --verify-no-changes --include` sobre los `.cs` tocados: sin cambios.
- Web: `pnpm -r typecheck`, `pnpm -r lint` y `pnpm run format:check` correctos; la regeneración del cliente, sin diferencias.
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py --base origin/main --head HEAD` (0 migraciones nuevas) y `check_conventional_commits.py` con el título `[BLK-F1-028] Lecturas de RH del resumen semanal (28f-1a)`: OK. `openapi/v1.json` y el cliente regenerado: sin diferencias tras compilar y volver a generar. Generadas: 793 líneas de `openapi/v1.json` y 700 del cliente.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **07 API-Timesheets, `GET /timesheets`:** que `weekStart` es obligatorio, la forma de la respuesta (`counts` con los conteos de MET-046 y los elementos con la última versión de cada trabajador), que `status` filtra el estado efectivo y no los conteos, que `workSiteId` es la adscripción vigente y que un centro inexistente da `404` (`PA-028-38`). Los roles de la fila frente a la matriz, que da `Timesheet.View` también a EMP y SUP (`PA-028-36`).
- **07 API-Timesheets, casos:** orden y paginación de la lista, y campos de la lista y del detalle (`PA-028-39`).
- **07 API-Timesheets / D63:** que el avance y los casos cruzan el alcance vigente con el de las fechas de la semana y que basta una fecha (`PA-028-37`).

### Rollback

Revertir el PR. No hay migración ni datos escritos: las tres rutas solo leen. El cliente regenerado pierde las tres operaciones, que nadie usa todavía (28g-2). La prueba del MINOR de #510 sale con el PR y no cambia nada de §7.

## 9. Eventos y notas de los casos (parte 28f-1b-1)

La parte crea los dos almacenes en que `/assign` y `/resolve` escribirán: `att.AttendanceEvent`, una fila append-only por transición de un caso de objeción, y `att.AttendanceNote`, la explicación de un cierre `NoChangeNeeded` (06 §3.7; `PA-028-15` opción a, `PA-028-40`). Van con su migración _expand_, RLS, filtros de EF, clases de tabla, `CHECK` escritos desde el núcleo de 28a, sus dos handlers ARCO y su línea del inventario (D56), antes de que nada escriba una fila. La nota cubre solo la explicación de un cierre `NoChangeNeeded`; el comentario de una objeción (`PA-028-19`) sigue abierto. No hay endpoints, comandos, permisos, eventos de integración ni entradas en la cadena: los dos endpoints quedan en 28f-1b-2 (plan, punto 6). La parte también cierra el MINOR `5024313599` de la revisión de #511 (§8) y corrige, por pedido del dueño al resolver el PR de documentación #496 (22-dic-2026), la descripción OpenAPI de `POST /corrections`: los casos de objeción son de BLK-F1-028, no de BLK-F2-005. `objectionCaseId` sigue rechazado (`400`) hasta 28f-2.

**Tamaño:** contra `main` (`5b217fa8`), unas 1 270 líneas agregadas a mano sin la migración: 480 de código y 790 de pruebas, más esta nota. Aparte: la migración que genera EF (107 líneas, con la clase `internal` y su resumen escritos a mano), 1 094 líneas generadas (929 del `Designer` y 165 del _snapshot_) y la línea cambiada de `openapi/v1.json` y del cliente.

| Qué | Dónde | Cómo |
|---|---|---|
| Vocabulario | `Persistence/AttendanceVocabulary.cs` | `SubjectType` = `TimesheetObjectionCase`; `EventType` = `Assigned` y los dos códigos de cierre de 28a (`CorrectionsResolved`, `NoChangeNeeded`); los estados del caso; `ActorKind` = `User`; `Kind` de la nota = `CaseResolution`; las longitudes de 06 (`vc(32)`, `vc(24)`, `nvc(1000)`). |
| Filas de las transiciones | `Persistence/AttendanceEventChecks.cs` | `CaseRows` pregunta al núcleo (`TimesheetObjectionCases.Assign` y `Resolve` con RH) qué transición permite y cuál pide explicación: `Assigned` de `Open` o `InProgress` a `InProgress`, y cada cierre de `InProgress` a `Resolved`. De ahí salen `CK_AttendanceEvent_Transition` y `CK_AttendanceEvent_Note` (`NoteId` si y solo si `NoChangeNeeded`). Cada regla deja pasar un valor fuera de su vocabulario para que solo lo rechace el `CHECK` del vocabulario. |
| `att.AttendanceEvent` | `AttendanceEventRecord.cs`, `AttendanceDbContext.ConfigureAttendanceEvent` | `[E]` (`RecordedAtUtc`, `ActorUserId`, `ActorKind`, `OnBehalfOfUserId`), `Id`, `SubjectType`, `SubjectId`, `EmployeeId`, `EventType`, `FromStatus`, `ToStatus`, `NoteId`. Ocho `CHECK`; `CK_AttendanceEvent_Actor` exige el usuario y ningún "en nombre de" (D14). PK no agrupada y `CIX_AttendanceEvent (TenantId, SubjectType, SubjectId, RecordedAtUtc, Id)`. Clase `AppendOnly` (06 §5.1): `DENY UPDATE, DELETE` y `TR_AttendanceEvent_AppendOnly`, que EF declara para guardar sin `OUTPUT`. |
| `att.AttendanceNote` | `AttendanceNoteRecord.cs`, `AttendanceDbContext.ConfigureAttendanceNote` | Como `time.PunchNote`: `Text nvc(1000)`, `Salt` y `Commitment` b32, `AuthorUserId`, `CreatedAtUtc`, `RetainUntilUtc`, `SuppressedAtUtc`, más `EmployeeId`, `Kind` y `SubjectId`. `CK_AttendanceNote_Suppression` (texto y sal juntos, o ninguno con el instante de la supresión) y `CK_AttendanceNote_Text` (sin texto vacío). Clase `Suppressible`: la aplicación solo inserta y lee; solo el rol de retención suprime. |
| Migración | `Migrations/20261222223243_AttendanceEventsAndNotes.cs` | Solo `CreateTable` y `CreateIndex`. RLS la aplica `db/security/010_rls.sql` por la columna `TenantId`, sin cambios; las clases, `db/security/table-classes.json`. |
| ARCO | `Retention/AttendanceEventHandlers.cs`, `AttendanceAccess.Record`, `AttendanceModule` | `AttendanceEventHandler` entrega los eventos del titular por `RecordedAtUtc` sin quién de RH actuó (`actorWithheld`); la supresión no aplica y la disociación conserva la fila seudónima. `AttendanceNoteHandler` entrega la explicación con su compromiso, sin la sal ni el autor; la supresión no aplica, la disociación por plazo falla cerrada hasta la vía privilegiada (33g-1, PR #48) y el bloqueo por plazo es de BLK-F2-001. `AttendanceStoreHandler.ExpireAsync` pasa a `virtual`. |
| Inventario | `PersonalDataInventory.cs` | `Handled(TimeRecord, "att.AttendanceEvent", "att.AttendanceNote")`. |
| Descripción de `POST /corrections` | `TimeTracking/Corrections/CorrectionEndpoints.cs`, `openapi/v1.json`, cliente | "hasta los casos de objeción de BLK-F1-028" en lugar de BLK-F2-005; el resto del texto no cambia. También el comentario de `CorrectionProposalTests`. |

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **28f-1b se divide en 28f-1b-1 (las dos tablas) y 28f-1b-2 (`/assign` y `/resolve`)** (plan, punto 6). Las tablas con su ARCO y sus pruebas ya llegan a ~1 300 líneas; los dos comandos con `Idempotency-Key`, `RowVersion`, la carrera, OpenAPI, cliente y TST-050 no caben en el mismo PR.
- `SUPUESTO:` **El `EventType` de un cierre es su código de resolución, y el de la asignación es `Assigned`** (`PA-028-45`). Así cada evento se explica solo y la base exige la nota de `NoChangeNeeded`. Tomar otra vez un caso `InProgress` (reasignarlo) es otro `Assigned`. La apertura no es un evento: la registra la respuesta `Objected` de `att.TimesheetAcknowledgement`, en la cadena.
- `SUPUESTO:` **Solo actúa una persona en su nombre** (`ActorKind` = `User`, con `ActorUserId` y sin `OnBehalfOfUserId`): RH toma y cierra un caso; el sistema nunca (D14) y no hay quiosco ni soporte.
- `SUPUESTO:` **Sin llaves foráneas** (`PA-028-44`): el sujeto es polimórfico (06 da `SubjectType` y `SubjectId`) y la nota es suprimible, como `req.RequestEvent.NoteId`. La coherencia entre el caso, su evento y su nota la da el comando de 28f-1b-2 en una transacción.
- `SUPUESTO:` **La explicación va al titular en su acceso** (`PA-028-42`): responde a su objeción, como la justificación de RH de una corrección (`time.PunchNote`, `EmployerResolution`). Nunca su sal ni quién la escribió (otra persona, `Audit`).
- `SUPUESTO:` **La transición se conserva aunque se suprima el texto** (`PA-028-15`): la fila del evento es append-only y conserva su `NoteId`, y la nota suprimida conserva su compromiso. La supresión del texto va con la disociación del trabajador por la vía privilegiada de retención (33g-1), que pregunta `IsHeld()` antes de borrar (D28). Hasta entonces la disociación por plazo falla cerrada (`PA-028-43`). Aquí nada se borra, así que no se pregunta ninguna retención legal.
- `SUPUESTO:` **`RetainUntilUtc` queda nulo hasta 28f-1b-2**, que lo calculará con la política de retención de `TimeRecord` como las demás notas. _Corregido en §10 (`PA-028-51`): las demás notas (`time.PunchNote`, `req.RequestNote`) también lo dejan nulo, porque R-LAB corre desde la baja; 28f-1b-2 hace lo mismo._

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 06 §3.7 ENT-AttendanceEvent, 03 §10, RN-188, `PA-028-40` | `AttendanceEventChecks`, `ConfigureAttendanceEvent`, migración | `AttendanceEventChecksTests` (3), `AttendanceEventSchemaTests.PA_028_40_the_event_table_takes_each_transition_…` |
| 06 §3.7 ENT-AttendanceNote, `PA-028-15` (explicación obligatoria; la transición queda aunque se suprima el texto) | `ConfigureAttendanceNote`, `AttendanceEventChecks.Note*` | `AttendanceEventSchemaTests.PA_028_15_the_note_table_keeps_an_explanation_…`, `SEC_005_…` |
| 06 §5.1 (AO y `Suppressible`), SEC-005, AI-01 §4 inv. 2 | `table-classes.json`, `HasTrigger` | `AttendanceEventSchemaTests.SEC_005_the_application_appends_an_event_and_a_note_…` |
| SEC-002, AI-01 §4 inv. 1 | RLS por introspección, `ITenantOwned` | `AttendanceEventSchemaTests.SEC_002_…`, `EF_Core_writes_an_event_and_its_note_…` |
| D56 (la nota de cierre `NoChangeNeeded`; `PA-028-19` sigue abierta), 08 §4.10 (PRV-018, PRV-020), D28 | `AttendanceEventHandler`, `AttendanceNoteHandler`, `AttendanceAccess`, inventario | `AttendanceAccessTests` (2 nuevas), `AttendanceHandlersTests`, `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests`, `ArcoAccessExportTests.PRV_018_the_access_delivers_the_transitions_…` y `D28_under_a_legal_hold_…` |
| AI-01 §4 inv. 9 (MINOR `5024313599` de #511) | sin cambios de código | `TimesheetHrReadTests` (`NamesNothing`) |
| Resolución del dueño en #496 (los casos de objeción son de BLK-F1-028) | `CorrectionEndpoints` (descripción) | `openapi/v1.json` y el cliente regenerados sin otras diferencias |

Esta parte no acredita ningún RF ni CA. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.

### Pruebas

- `tests/Jornada.IntegrationTests/AttendanceEventSchemaTests.cs` (5 pruebas, SQL Server en Testcontainers): cada fila de `CaseRows` entra y 17 formas fuera de ellas dan `547` (sin explicación, nota fuera de `NoChangeNeeded`, cierre desde `Open`, caso cerrado que se reabre o se vuelve a tomar, sin estado, sistema, quiosco, sin usuario, en nombre de otro); los nombres de los `CHECK`, los índices, ninguna llave foránea, el disparador y la clase. La nota con y sin texto y 6 formas que dan `547`. La API inserta y lee, pero no actualiza ni borra ninguna de las dos (`229`); la retención suprime el texto con su sal (a medias da `547`); el disparador detiene al dueño (`51000`), y el evento sigue apuntando a la nota suprimida con su compromiso. RLS: `33504` al escribir en otro tenant y nada visible desde B ni sin contexto. EF escribe por el filtro del tenant y B no lee nada.
- `ArcoAccessExportTests.AttendanceEvents.cs` (2): el paquete de acceso de Ana con sus dos eventos y su nota (texto y compromiso; sin la sal, sin el id de RH, nada de Bruno ni de B) y logs sin sus datos; con una retención legal, cada handler como lo llama el _pipeline_, sin preguntar la retención y sin cambiar ninguna fila. `ArcoAccessExportTests.Organization.cs` cuenta los dos almacenes como entregados.
- Unitarias: `AttendanceEventChecksTests` (3), `AttendanceAccessTests` (2 nuevas), `AttendanceHandlersTests` (los siete pares y la disociación de la nota) y `PersonalDataInventoryTests`.
- MINOR `5024313599` de #511: `NamesNothing` de `TimesheetHrReadTests` busca el id de cada persona que siembra el mundo o una prueba (trabajadores, Mario, RH, Fede, Nora, Gabi y las personas de cada rol, con sus usuarios) y los dos nombres que devuelven las lecturas ("Persona De Prueba" y "Persona de prueba"). Ana, Beto y Dana se contratan con `HireAsync`, igual que antes pero guardando su usuario.

### Mutaciones manuales

Continúan la numeración de §8. Cada una se aplicó sola, se compiló, se corrió la clase indicada y se revirtió:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 138 | Se registra el id de cada trabajador alcanzado en la semana del 18 (solo Fede) | `TimesheetProgressHandler` | 1 (`D63_a_new_manager_…`); con el `NamesNothing` anterior, pasa |
| 139 | El acceso de la nota entrega su sal | `AttendanceAccess.Record(AttendanceNoteRecord)` | 1 (`AttendanceAccessTests.PRV_018_a_note_…`) |
| 140 | El acceso del evento entrega `actorUserId` | `AttendanceAccess.Record(AttendanceEventRecord)` | 1 (`AttendanceAccessTests.PRV_018_an_event_…`) |
| 141 | El texto de la nota se retiene | `AttendanceAccess.Record(AttendanceNoteRecord)` | 1 (`AttendanceAccessTests.PRV_018_a_note_…`) |
| 142 | La disociación de la nota no hace nada en lugar de fallar cerrada | `AttendanceNoteHandler.ExpireAsync` | 1 (`AttendanceHandlersTests.SUPUESTO_the_dissociation_…`) |
| 143 | Ningún cierre pide nota | `AttendanceEventChecks.CaseRows` | 1 (`AttendanceEventChecksTests.PA_028_40_…`) |
| 144 | Sin registrar `AttendanceNoteHandler` | `AttendanceModule` | 1 (`PersonalDataInventoryGateTests.D56_…`) |
| 145 | Sin la nota en el inventario | `PersonalDataInventory` | 1 (`PersonalDataInventoryTests.D56_…`) |
| 146 | Sin `CK_AttendanceEvent_Note` | migración | 1 (`AttendanceEventSchemaTests.PA_028_40_…`) |
| 147 | La regla de la transición sin `IS NOT NULL` antes de `NOT IN` | migración | 1 (`AttendanceEventSchemaTests.PA_028_40_…`) |
| 148 | Sin `CK_AttendanceEvent_Actor` | migración | 1 (`AttendanceEventSchemaTests.PA_028_40_…`) |
| 149 | El evento `Suppressible` en la base de las pruebas | `TestDatabase.Classification` | 2 (`PA_028_40_…`, `SEC_005_…`) |
| 150 | La nota `AppendOnly` en el producto | `table-classes.json` | 1 (`AttendanceEventSchemaTests.PA_028_15_…`) |
| 151 | Sin `CK_AttendanceNote_Suppression` | migración | 2 (`PA_028_15_…`, `SEC_005_…`) |
| 152 | El acceso de los eventos sin el filtro del titular | `AttendanceEventHandler` | 1 (`ArcoAccessExportTests.PRV_018_the_access_delivers_the_transitions_…`) |

Ninguna sobrevivió. Antes de su cambio en `ArcoAccessExportTests.Organization.cs`, la prueba de Organization fallaba con los dos almacenes nuevos entregados.

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror` (después de revertir las mutaciones): 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (645), `Jornada.Modules.Compliance.Tests` (503), `Jornada.Api.Tests` (314) y `Jornada.ArchitectureTests` (241): sin fallas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.X"`: `AttendanceEventSchemaTests` (5), `ArcoAccessExportTests` (38), `TimesheetHrReadTests` (6), `TimesheetSchemaTests` (6), `RequestNoteSchemaTests` (2), `MigrationsModelTests` (14), `RlsCoverageTests` (9), `AppendOnlyTests` (8), `DatabasePermissionsTests` (2), `Tst050Tests` (4), `RetentionSchemaTests` (8), `TimesheetReadTests` (5), `TimesheetAnswerTests` (8) y `CorrectionProposalTests` (3): todas correctas.
- `dotnet format whitespace --verify-no-changes --include` sobre los `.cs` tocados: sin cambios. `pnpm run format:check`: correcto.
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py --base origin/main --head HEAD` (1 migración nueva, solo _expand_) y `check_conventional_commits.py` con el título `[BLK-F1-028] Eventos y notas de los casos de objeción (28f-1b-1)`: OK. `openapi/v1.json` y el cliente regenerados: solo cambia la descripción de `POST /corrections`.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **06 §3.7 ENT-AttendanceEvent:** el catálogo de `SubjectType` y `EventType`, que la apertura de un caso no es un evento y que solo RH actúa (`PA-028-45`).
- **06 §3.7 ENT-AttendanceNote:** sus columnas además de "como `time.PunchNote`" (`EmployeeId`, `Kind`, `SubjectId`), el catálogo de `Kind` y que no hay llaves foráneas (`PA-028-42`, `PA-028-44`).
- **08 §4.10:** que el acceso entrega la explicación de un caso al titular y que el texto se suprime con la disociación sin tocar el evento (`PA-028-42`, `PA-028-43`). Compatible con el PR de documentación #496.

### Rollback

Revertir el PR mientras la migración no se haya aplicado en ningún ambiente. Si ya se aplicó, la migración no se revierte: se agrega otra que borra las dos tablas (`DropTable`, con `// expand-contract: contract after …` y el PR que dejó de usarlas), y las clases y el inventario salen con el código. Hoy nada escribe en ellas, así que no hay datos que perder; desde 28f-1b-2 las filas son evidencia y no se borran. La prueba del MINOR de #511 sale con el PR y no cambia nada de §8; la descripción de `POST /corrections` vuelve a su texto anterior sin cambiar el contrato.

## 10. Tomar y cerrar los casos (parte 28f-1b-2)

La parte agrega las dos escrituras de RH sobre un caso de objeción: `POST /timesheet-objection-cases/{caseId}/assign` (`Open` o `InProgress` → `InProgress`) y `POST /timesheet-objection-cases/{caseId}/resolve` (`InProgress` → `Resolved`) (07 API-Timesheets, RN-188, D29). Cada transición escribe una fila de `att.AttendanceEvent` con quién y la hora confiable (03 §10, `PA-028-40`). Un cierre `NoChangeNeeded` guarda además su explicación en `att.AttendanceNote` (`Kind` = `CaseResolution`), y el evento la referencia por `NoteId` (`PA-028-15`). El caso, el evento, la nota y la entrada de la bitácora se confirman juntos o no se escribe nada. Las dos operaciones piden `Idempotency-Key` (07: Idem. `K`) y `Timesheet.Manage` ("HR, ADM"), y llevan OpenAPI, cliente y _fixtures_ de TST-050. El enlace de las correcciones con el caso sigue en 28f-2 (`PA-028-10`), así que aquí `CorrectionsResolved` solo puede rechazarse (`PA-028-55`). La parte también corrige el MINOR `5025431562` de la revisión de #512: §9 y `PA-028-19` ya no dan por resuelto el comentario de una objeción.

**Tamaño:** contra `main` (`7a451bb9`, con 28f-1b-1 ya fusionada como #512), 1 025 líneas agregadas a mano: 362 de código y 663 de pruebas, más esta nota. Aparte, lo generado: 366 líneas de `openapi/v1.json` y 236 del cliente. Sin migración. Cabe en un PR, así que no se divide (plan, punto 6).

| Qué | Dónde | Cómo |
|---|---|---|
| Cuerpo y respuesta | `Timesheets/ObjectionCaseTransitions.cs` | `/assign` sin cuerpo. `/resolve` con `{resolutionCode, explanation}`; un miembro desconocido da `400`. Las dos responden `{objectionCaseId, eventId, fromStatus, status, recordedAt, resolutionCode}`. |
| Validación | `ResolveObjectionCaseValidator` | `400 ValidationFailed` por campo: código distinto de `CorrectionsResolved` o `NoChangeNeeded` (sensible a mayúsculas); `NoChangeNeeded` sin explicación o solo con espacios (`PA-028-15`); explicación con `CorrectionsResolved`; más de 1 000 caracteres (06 `nvc(1000)`); un sustituto UTF-16 sin par, que no tiene forma UTF-8 y cuyo compromiso no probaría el texto. Ningún mensaje repite el texto. |
| Transición | `ObjectionCaseTransitions.ApplyAsync` | Lee el caso sin rastrear y devuelve `404` si no existe, es de otro tenant o queda fuera del alcance de hoy o del de las fechas de su semana (D63, `TimesheetWeekReach`). Toma el candado de la semana (`TimesheetLocks.Week`; sin él en 10 s, `409 TimesheetBusy`), vuelve a leer el caso rastreado y pregunta al núcleo de 28a (`TimesheetObjectionCases.Assign` o `Resolve`, con `AffectedEmployee` si quien llama es el trabajador). Escribe el evento, la nota con `NoChangeNeeded` (sal de 32 bytes, `Commitment` = HMAC-SHA256 de la sal sobre el texto en UTF-8) y el caso (`Status`, `AssignedToUserId` o `ResolvedAtUtc` y `ResolutionCode`, `UpdatedAtUtc`, `UpdatedByUserId`). Al final, la entrada de la bitácora. El `RowVersion` del caso respalda el candado. |
| Rechazos | `ObjectionCaseTransitions.Refused` | `ConflictOfInterest` → `403`; `InvalidStateTransition`, `CorrectionsNotFinal`, `NoCorrectionApplied` y `CorrectionsApplied` → `409 InvalidStateTransition`, cada uno con su mensaje; `ExplanationMissing` → `400`. |
| Bitácora | `IAuditTrail` | `ObjectionCaseAssigned` u `ObjectionCaseResolved` sobre `TimesheetObjectionCase`, con `Status` antes y después y, al cerrar, `ResolutionCode`. Nunca la explicación (`PA-028-53`). |
| Endpoints | `TimesheetEndpoints.cs`, `AttendanceModule.cs` | `TimesheetObjectionCases_Assign` y `TimesheetObjectionCases_Resolve`: `RF-COR-009`, `SEC-002`, `SEC-003`, `SEC-028`, `SEC-029`; `403`, `404` y `409`, más `400` en `/resolve`; `Idempotency-Key` obligatoria. |
| Contrato | `openapi/v1.json`, `packages/api-client` | Regenerados: dos operaciones y dos esquemas nuevos (`ObjectionCaseResolutionRequest`, `ObjectionCaseTransition`), sin otras diferencias. |
| Comentarios | `AttendanceEventRecord.cs`, `ReadObjectionCases.cs` | Ya no dicen que nada escribe los eventos; el detalle del caso todavía no muestra sus transiciones (`PA-028-52`). |

### Decisiones y `SUPUESTO:` de la parte

- `SUPUESTO:` **`CorrectionsResolved` da `409 InvalidStateTransition` hasta 28f-2** (`PA-028-10`, `PA-028-55`). RN-188 y 07 cierran así solo sobre correcciones ligadas al caso, y nada las liga todavía: `POST /corrections` sigue rechazando `objectionCaseId` y ningún escritor llena `ObjectionCaseId`. El núcleo se pregunta con cero correcciones y responde `NoCorrectionApplied`. El mensaje sugiere `NoChangeNeeded`. 28f-2 leerá aquí las correcciones del caso sin cambiar el contrato.
- **Cierre de un caso con revisión de referencia (resolución del dueño en #496, comentario 7974140560, `PA-028-46`, todavía no fusionada):** en un caso con un vínculo `ReferenceReview`, todo cierre lleva la explicación documentada de RH, también `CorrectionsResolved`. Esta parte la prohíbe con `CorrectionsResolved`, lo cual es compatible porque antes de 28f-2 ningún caso tiene vínculos. Al ligar correcciones, 28f-2 amplía el validador y `CK_AttendanceEvent_Note` solo para esos casos.
- `SUPUESTO:` **`RetainUntilUtc` queda nulo en la nota** (`PA-028-51`). Corrige el último `SUPUESTO:` de §9, que suponía que esta parte lo calcularía. Las demás notas (`time.PunchNote`, `req.RequestNote`) también lo dejan nulo, porque R-LAB (06, D17) corre desde la baja del trabajador, y la disociación por plazo de `att.AttendanceNote` falla cerrada hasta la vía privilegiada (`PA-028-43`). La orden decía "calcularlo"; se sigue al código y a 06, y se deja aquí para que el dueño lo vea.
- `SUPUESTO:` **`/assign` asigna el caso a quien llama** (`PA-028-54`). 07 no da cuerpo, y el núcleo de 28a pregunta quién actúa, no a quién se asigna. Si otra persona de RH ya lo había tomado, lo vuelve a tomar (otro `Assigned` desde `InProgress`; `PA-028-41` de #512, `PA-028-45` tras #496). Cualquier persona de RH con alcance lo cierra, no solo quien lo tomó; el evento dice quién fue.
- `SUPUESTO:` **Cada transición deja también una entrada en la bitácora de auditoría** (`PA-028-53`). RF-ADM-017 nombra "correcciones y resoluciones", y las dos escrituras hermanas (`ResolveCorrection` y `AnswerTimesheet`) la escriben. Las acciones `ObjectionCaseAssigned` y `ObjectionCaseResolved` no están en la lista de 06 ENT-AuditEntry, que termina en "…". No hay evento de integración (07 §5.2 no nombra ninguno para estas transiciones) ni entrada en la cadena (06 §5.3 tampoco): la evidencia es la fila append-only del evento.
- `SUPUESTO:` **Una transición que la máquina no permite es `409`** (07 §1.3: `InvalidStateTransition` 409). 28e-1 usa `422` porque 07 lo dice para las respuestas al resumen, y para los casos no dice nada. Lo mismo para los tres rechazos por correcciones, que hoy no pueden ocurrir.
- `SUPUESTO:` **Sin `If-Match`.** 07 marca las dos rutas solo con Idem. `K`, sin `E`. Las carreras las resuelven el candado de la semana, que ya comparten la emisión y las respuestas (`PA-028-16`), y el `RowVersion` del caso.
- `SUPUESTO:` **Sin reautenticación** (07 §2.2 no la pide para los casos).
- `SUPUESTO:` **El detalle del caso aún no muestra sus transiciones ni la explicación** (`PA-028-52`). Las muestran 28f-2 o 28g-2, que deciden qué ve RH. El acceso ARCO del trabajador sí los entrega desde 28f-1b-1.
- **Fuera de la parte:** el comentario de una objeción (`PA-028-19`, abierta); la vista web (28g-2); las notificaciones (28h).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 07 API-Timesheets, RN-188, D29, 03 §10, `PA-028-40` | `ObjectionCaseTransitions`, `TimesheetEndpoints` | `TimesheetCaseTransitionTests.RN_188_HR_takes_the_case_…`, `RN_188_a_case_closes_only_once_taken_…` |
| `PA-028-15` (explicación obligatoria en `att.AttendanceNote`, referenciada por `NoteId`) | `ResolveObjectionCaseValidator`, `ApplyAsync` | `ResolveObjectionCaseValidatorTests` (4, con 12 casos), `RN_188_HR_takes_the_case_…` (fila, compromiso), `RN_188_a_case_closes_only_once_taken_…` (`400` por campo) |
| `PA-028-10`, `PA-028-55` | `ApplyAsync` (sin correcciones ligadas) | `RN_188_a_case_closes_only_once_taken_…` |
| 07 §1.4 (Idem. `K`) | `.RequireIdempotencyKey()` | `RN_188_HR_takes_the_case_…` (repetición y `422 IdempotencyKeyReused`), `RN_188_a_case_closes_…` (`428`), `OpenApiDocumentTests.SEC_029_HR_and_the_administration_…`, `Tst050Tests` (`SameKey`) |
| `PA-028-16` (candado de la semana), `RowVersion` | `TimesheetLocks`, `ApplyAsync` | `PA_028_16_two_transitions_of_a_case_take_turns_…` |
| SEC-003, TST-050, D63 | `ApplyAsync` (alcance y `TimesheetWeekReach`) | `SEC_003_a_case_out_of_reach_…`, `Tst050Tests` (dos _fixtures_ nuevos) |
| SEC-029, 07 "HR, ADM", 07 §1.3 `ConflictOfInterest` | `RequiredPermissionMetadata(TimesheetManage)`, `Refused` | `SEC_003_a_case_out_of_reach_…`, `OpenApiDocumentTests.SEC_029_…`, matriz de `Tst050Tests` |
| RF-ADM-017, `PA-028-53` | `IAuditTrail` | `RN_188_HR_takes_the_case_…`, `A_close_whose_commit_fails_…` |
| 05 §5.5 (todo o nada) | transacción del comando | `A_close_whose_commit_fails_…` |
| AI-01 §4 inv. 9 (sin datos personales ni el texto en los logs) | `ApplyAsync` (no registra nada) | `NamesNothing` en cuatro pruebas |
| 08 §4.10 (PRV-018), `PA-028-42` | sin cambios (handlers de 28f-1b-1) | `PRV_018_the_access_of_the_worker_delivers_the_transitions_written_…` |
| MINOR `5025431562` de #512 | esta nota (§9, `PA-028-19`, plan) | — |

Esta parte no acredita ningún RF ni CA. RF-COR-009 queda incompleto hasta 28f-2 (el cierre con correcciones) y 28j. Ninguna prueba lleva el nombre de un CA, y nada se agrega a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.

### Pruebas

- `tests/Jornada.IntegrationTests/TimesheetCaseTransitionTests.cs` (6 pruebas, SQL Server en Testcontainers). Beto objetó la semana del 11 de enero de 2027, e Hilda e Iván son RH del tenant. El reloj de la API avanza un minuto antes de cada solicitud.
  - **El camino feliz:** Hilda toma el caso, la misma llave repite la respuesta, Iván lo vuelve a tomar e Hilda lo cierra como `NoChangeNeeded`. Se revisan las tres filas del evento (tipo, estados, hora, actor, sin "en nombre de"), la nota (texto, autor, `RetainUntilUtc` nulo, compromiso HMAC verificado), el caso y las tres entradas de la bitácora sin la explicación. Después: repetición, `422` con otro cuerpo, `409` sobre un caso cerrado, nada en la cadena ni en el _outbox_, y logs sin datos.
  - **El acceso del trabajador:** entrega sus dos eventos con `actorWithheld` y sin `actorUserId`, y la explicación con el caso, sin la sal ni el id de RH. Un trabajador sin caso no recibe nada.
  - **Transiciones inválidas:** cerrar desde `Open` da `409`; `CorrectionsResolved` da `409` con la sugerencia; siete cuerpos fuera de forma dan `400` con su campo; un miembro desconocido da `400`; sin llave, `428`; una explicación de 1 000 caracteres entra.
  - **Alcance y permisos:** RH de otro centro y un id inexistente dan `404`. El traslado de Gabi (D63): la semana del 4 da `404` a RH del centro nuevo y la del 11, `200`. La administración actúa; nómina, auditoría y el trabajador reciben `403`. Hilda no toma ni cierra el caso de su propia objeción (`403 ConflictOfInterest`), e Iván sí.
  - **Carreras:** sin el candado, `409 TimesheetBusy` sin escribir nada, y la misma llave pasa después. Un cierre que espera mientras otro cierra relee el caso y da `409`. Dos tomas simultáneas pasan las dos, una desde `Open` y otra desde `InProgress`. De dos cierres simultáneos pasa uno, y hay una sola nota.
  - **Falla al confirmar:** no queda ni el caso cerrado, ni el evento, ni la nota, ni la entrada de la bitácora; el reintento con la misma llave cierra.
- `Tst050/OperationFixtures.cs`: `TimesheetObjectionCases_Assign` (caso `Open`) y `TimesheetObjectionCases_Resolve` (caso `InProgress`, con el nuevo parámetro `caseStatus` de `ObjectedTimesheetAsync`), los dos con `SameKey`. Con ellos, `Tst050Tests` cubre el aislamiento entre tenants y la matriz de permisos de las dos operaciones, que están en la lista de SEC-003 en el orden del documento.
- `OpenApiDocumentTests.SEC_029_HR_and_the_administration_take_and_close_a_case_…`: permiso, roles, RF, SEC y llave obligatoria.
- `ResolveObjectionCaseValidatorTests` (4 pruebas, 12 casos).

### Mutaciones manuales

Continúan la numeración de §9. Cada una se aplicó sola, se compiló, se corrieron las clases indicadas y se revirtió:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 153 | Quien llama nunca cuenta como el trabajador afectado | `ApplyAsync` (actores) | 1 (`SEC_003_a_case_out_of_reach_…`: `ConflictOfInterest`) |
| 154 | Sin el alcance de las fechas de la semana (D63) | `ApplyAsync` (`TimesheetWeekReach`) | 1 (`SEC_003_a_case_out_of_reach_…`: la semana del 4 de Gabi) |
| 155 | Sin el candado de la semana | `ApplyAsync` | 1 (`PA_028_16_two_transitions_…`) |
| 156 | El compromiso sobre UTF-16 en lugar de UTF-8 | `ApplyAsync` (nota) | 1 (`RN_188_HR_takes_the_case_…`) |
| 157 | `RetainUntilUtc` a cinco años | `ApplyAsync` (nota) | 1 (`RN_188_HR_takes_the_case_…`) |
| 158 | Sin `UpdatedByUserId` | `ApplyAsync` (caso) | 1 (`RN_188_HR_takes_the_case_…`) |
| 159 | Sin la entrada de la bitácora | `ApplyAsync` | 1 (`RN_188_HR_takes_the_case_…`) |
| 160 | La explicación en los cambios de la bitácora | `ApplyAsync` | 1 (`RN_188_HR_takes_the_case_…`); sobrevivió a la primera versión de la prueba, que buscaba "bitácora" en un JSON que escapa los acentos, y ahora busca una palabra ASCII de la explicación |
| 161 | `NoCorrectionApplied` como `400` en lugar de `409` | `Refused` | 1 (`RN_188_a_case_closes_only_once_taken_…`) |
| 162 | `/resolve` sin `Idempotency-Key` obligatoria | `TimesheetEndpoints` | 3 de integración (`RN_188_HR_takes_the_case_…`, `RN_188_a_case_closes_…`, `Tst050Tests.SEC_003_an_operation_with_ids_…`) y 1 de `OpenApiDocumentTests` |
| 163 | `/assign` con `Timesheet.View` | `TimesheetEndpoints` | 1 de integración (`SEC_003_a_case_out_of_reach_…`: nómina actúa) y 1 de `OpenApiDocumentTests` |
| 164 | `NoChangeNeeded` con solo espacios pasa la validación | `ResolveObjectionCaseValidator` | 1 unitaria (`PA_028_15_a_body_out_of_its_shape_…`); la de integración sigue en `400` porque el núcleo rechaza el cierre sin explicación (`ExplanationMissing`), una segunda barrera |
| 165 | Una explicación con `CorrectionsResolved` pasa la validación | `ResolveObjectionCaseValidator` | 2 casos unitarios y 1 de integración (`RN_188_a_case_closes_…`) |

Ninguna sobrevivió a las pruebas finales.

### Comandos y evidencia

- `dotnet build -c Release -warnaserror` después de fusionar `main` (`7a451bb9`, con 28f-1b-1 fusionada como #512) y de revertir las mutaciones: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests` (656), `Jornada.Api.Tests` (315), `Jornada.ArchitectureTests` (241) y `Jornada.Modules.Compliance.Tests` (503): sin fallas.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.Timesheet*" --filter-class "*.AttendanceEvent*" --filter-class "*.ArcoAccessExport*" --filter-class "*.Tst050*"`: 109 pruebas, todas correctas (incluye `TimesheetCaseTransitionTests`, 6).
- `dotnet format whitespace --verify-no-changes --include` sobre los `.cs` tocados: sin cambios. `pnpm -r typecheck`, `pnpm -r lint` y `pnpm run format:check`: correctos.
- `pnpm --filter @jornada/api-client generate` y la compilación de la API: `openapi/v1.json` y el cliente sin diferencias con lo confirmado.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD` con el título `[BLK-F1-028] Asignar y cerrar casos de objeción (28f-1b-2)`, `check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` y `check_expand_contract.py --base origin/main --head HEAD` (sin migraciones nuevas): OK.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **07 API-Timesheets:** el cuerpo de `/resolve` (`resolutionCode`, `explanation`), la respuesta de las dos rutas, que `/assign` asigna a quien llama y que una transición no permitida da `409 InvalidStateTransition` (`PA-028-54`).
- **06 ENT-AuditEntry:** las acciones `ObjectionCaseAssigned` y `ObjectionCaseResolved` (`PA-028-53`).
- **06 §3.7 ENT-AttendanceNote:** que `RetainUntilUtc` queda nulo hasta la baja (R-LAB), como las demás notas (`PA-028-51`).
- **RN-188 y 07:** que `CorrectionsResolved` exige correcciones ligadas, así que no puede ocurrir antes de 28f-2 (`PA-028-55`).

### Rollback

Revertir el PR. No hay migración ni cambios de esquema. Los dos endpoints y sus esquemas OpenAPI salen con el código, y el cliente se regenera. Las filas que ya se hayan escrito en `att.AttendanceEvent`, `att.AttendanceNote` y `compl.AuditEntry` son evidencia append-only y se conservan. Un caso que quedó `InProgress` o `Resolved` conserva su estado, y los lectores de 28f-1a ya lo muestran. El MINOR de #512 es solo texto de esta nota.

## Preguntas abiertas (`PREGUNTA ABIERTA`), con lo que se asume mientras tanto

1. **`PA-028-1` (no bloquea 28a; [dueño] y [docs] antes de 28d-1):** D37 dice "dentro de las 24 h posteriores al cierre", y la espera por defecto (`summary_delay_hours` = 24) es exactamente esas 24 h: el job no tiene margen, y uno que corra un minuto tarde ya queda fuera de D37 (TST-084: "≤ 24 h después del cierre"). Además, con 24 h la entrega cae el martes a medianoche y el plazo vence el domingo, mientras 09 N-24 muestra la entrega del lunes con plazo al sábado. El catálogo no tiene clave para la ventana de D37: hoy solo es la cota superior de `summary_delay_hours`. Opciones: (a) espera por defecto menor (por ejemplo, 6 h) y la ventana de 24 h fija; (b) una clave de la ventana; (c) leer D37 como "a partir de las 24 h". Se asume: emitir en cierre + espera, nunca saltar uno tardío y medir con `GeneratedInTime` y la ventana como argumento. **Respuesta del dueño (19-dic-2026):** D37 fija el máximo de 24 h para generar, y propone 6 h como espera inicial configurable para dejar margen a sincronizaciones y reintentos. Como cambia las 24 h de RN-169 y 03 §12.3, va primero a un PR normativo que coordina los valores existentes; el comportamiento no cambia antes. 28d-1 mide TST-084, genera también los tardíos y separa generación, entrega en ventana y plazo de respuesta. **Resolución del dueño (22-dic-2026):** 6 h para nuevas altas, con el máximo de 24 h de D37; los 24 h ya guardados pasan a 6 h solo si el historial demuestra que son la semilla sin modificar; se conservan las elecciones explícitas (también de 24 h) y los valores de procedencia incierta, con un listado de excepciones para revisión; el cambio se versiona por vigencia sin alterar resúmenes emitidos; pruebas de migración repetida, alta nueva y configuración explícita de 24 h (03 RN-169, 11 TST-084). Lo implementa el PR de código del catálogo de políticas. **Segunda resolución del dueño (22-dic-2026), resuelve la pregunta nueva 2 de §4 del PR #496** («historial que demuestra la semilla» sin filas sembradas): sin fila vigente ni excepción aplicable en `org.PolicyValue` se hereda el catálogo, con 6 h desde la vigencia del cambio y sin fabricar una fila histórica; de las filas existentes solo se migra la semilla de 24 h demostrablemente intacta; se conservan las decisiones explícitas (también de 24 h) y los valores de origen incierto, que se reportan; la ausencia de autor o motivo no demuestra que una fila sea semilla; se conservan vigencias, históricos y el máximo de D37 (03 RN-169 y §12.3, 06 §9.3, 11 TST-084). Lo implementa el mismo PR de código.
2. **`PA-028-2` (no bloquea):** ¿en qué zona cierra la semana de quien cambia de centro o viaja a media semana? Se asume la zona de referencia (RN-002) de la última fecha de la semana, que da el llamador.
3. **`PA-028-3` (no bloquea):** ¿se emite el resumen de una semana con relación laboral o exención solo en parte? Se asume que sí, con sus siete fechas (`SUPUESTO` de §1).
4. **`PA-028-4` ([dueño] antes de 28e):** si el trabajador objeta una versión nueva mientras el caso de la versión reemplazada sigue abierto, ¿se abre otro caso o las fechas se suman al abierto? Se asume otro caso, uno por versión objetada (MET-046, N-35). **Resuelta por el dueño (19-dic-2026):** un caso por versión efectivamente objetada, con todos sus días (D29, D37). 28e vincula antecedentes y correcciones comunes para no duplicar efectos ni perder evidencia, y no traslada una aceptación a una versión nueva. La objeción diaria futura se coordina con P-09 sin fabricar una versión semanal. **Resolución del dueño (22-dic-2026):** los casos de una semana se relacionan con vínculos explícitos, sin editar las versiones; una corrección tiene un único caso originador en `ObjectionCaseId` y los demás la referencian en Attendance por su id, con unicidad por tenant, caso y corrección, validando trabajador y jornada en cada vínculo; consultarla desde dos casos nunca la vuelve a aplicar; se coordina con P-09 de #337 (06 ENT-TimesheetObjectionCaseLink). Pendiente de código en 28f-2. **Segunda resolución del dueño (22-dic-2026), resuelve la pregunta nueva 1 de §4 del PR #496** (cómo se crea un vínculo `Reference`): lo crea Attendance al abrir el caso de una versión nueva, recorriendo los casos previos vinculados del mismo resumen, solo cuando comprueba la relación entre versiones, el tenant, el trabajador, la corrección de origen y que la jornada efectiva corresponde con los días objetados (RN-005); la coincidencia de fecha sola no basta. Conserva el único `ObjectionCaseId` original, registra la procedencia y deduplica por tenant, caso y corrección; un reintento no vuelve a aplicar la corrección; ante ambigüedad deja una revisión explícita para RH con alcance y trazabilidad, sin vincular. Sin ruta manual para el flujo normal (ADR-IMP-014 punto 7; 06 ENT-TimesheetObjectionCaseLink; 07; 11 TST-070). Pendiente de código en 28f-2.
5. **`PA-028-5` ([docs] antes de 28e):** 07 da ejemplos de `reasonCode` de una objeción (`MissingOvertime`, `Other`) sin catálogo en 03 ni 06. Hace falta su lista y si el comentario es obligatorio con `Other`. 28a solo recibe las fechas. **Sigue abierta tras 28e-1:** el cuerpo de la objeción acepta solo las fechas y rechaza `reasonCode`, `comment` y `punchId` con `400` (§6), sin inventar catálogo.
6. **`PA-028-6` ([docs] antes de 28h):** N-24 incluye un "recordatorio antes de vencer los 5 días naturales", pero 07 §5.2 no tiene su evento y el catálogo de políticas no dice cuántos días antes se envía.
7. **`PA-028-7` (no bloquea):** ¿puede RH cerrar un caso con `NoChangeNeeded` cuando una corrección ligada quedó `Rejected` o `NoResponse`? Se asume que no: primero la resuelve (`EmployerResolved`, en disputa) o la retira (RN-164).
8. **`PA-028-8` (no bloquea):** 06 nombra `ChainHeadsJson` en plural, pero 05 §5.5 da una cadena por trabajador. Se asume una sola cabeza. **Resuelta por el dueño (19-dic-2026):** una cabeza por trabajador (con `PA-028-14`).
9. **`PA-028-9` ([espera BLK-F2-007]):** la entrega en la ventana laboral y la extensión del plazo que vence en una desconexión (RF-COR-009, RN-150). Hasta entonces la entrega es la generación y el plazo no se extiende, como en las correcciones. Como `att.Timesheet` es `ContentImmutable` y deja fuera de sus columnas mutables `DeliveredAtUtc` y `ResponseDueAtUtc` (06 ENT-Timesheet, `SUPUESTO`), la fila se inserta al entregar, con las dos fijadas; si la entrega o la extensión llegan después, la respuesta a esta pregunta dice si `ResponseDueAtUtc` pasa a mutable, como en `time.PunchCorrection`, o la extensión se registra como un hecho aparte.
10. **`PA-028-10` ([dueño], MAJOR; bloquea el cierre con correcciones de 28f):** 07 resuelve el caso "con correcciones creadas con `POST /corrections` y `objectionCaseId`", pero ese endpoint es de TimeTracking y TimeTracking no puede leer Attendance (05 §3.4: Attendance consume TimeTracking, no al revés), así que no puede comprobar que el caso exista, sea del trabajador y esté `InProgress`. Opciones: (a) un puerto en `TimeTracking.Contracts` para proponer correcciones de objeción, que llama el endpoint de casos de Attendance; (b) TimeTracking acepta el id sin comprobarlo y Attendance lo verifica al resolver el caso; (c) cambiar 05 §3.4. Las tres requieren ADR o `D##`. **Resuelta por el dueño (19-dic-2026): opción (a).** Attendance valida tenant, trabajador, autorización de RH, caso `InProgress`, fechas y concurrencia, y llama a un puerto de `TimeTracking.Contracts` que conserva las reglas e idempotencia de la corrección. El endpoint general no acepta un vínculo de objeción sin esa validación. Se formaliza en un ADR y en 07 antes de 28f, que revisa los consumidores de `POST /corrections` y prueba las carreras entre cierre y creación, el caso ajeno y los reintentos. 05 §3.4 permite esta dirección. **Resolución del dueño (22-dic-2026):** la `WorkdayDate` efectiva de la jornada a corregir, resuelta en el servidor según RN-005 (con cruces de medianoche), pertenece a `ObjectedDatesJson`; en una reasignación se validan origen y alcance sobre el destino; si no, `422 ObjectionDateMismatch`. Attendance serializa la admisión y el cierre por tenant y caso, persiste antes de llamar al puerto una operación pendiente con id idempotente que TimeTracking deduplica, registra el vínculo al confirmar y reconcilia por ese id antes de permitir el cierre; sin transacción abierta durante la llamada ni solo dos lecturas de estado (ADR-IMP-014; 06 ENT-TimesheetObjectionCaseOperation; 07). Pendiente de código en 28f-2.
11. **`PA-028-11` (no bloquea):** 06 escribe `ResponseDueAtUtc = DeliveredAtUtc + 5 días naturales`. Se lee como el fin del quinto día natural en la zona del trabajador (`SUPUESTO` de §1), igual que el plazo de una corrección.
12. **`PA-028-12` (no bloquea):** ¿un cambio meses después en una semana antigua (una corrección aceptada, la baja del trabajador) sigue emitiendo versiones? Se asume que sí, "cualquier cambio posterior" (RN-169), mientras el dato se conserve.
13. **`PA-028-13` (no bloquea; [docs]):** 06 §5.1 nombra `att.TimesheetAcknowledgement` como append-only y deja "att.* restantes" en `Projection`, lo que incluiría `att.Timesheet` y `att.TimesheetObjectionCase`. Pero una versión es evidencia de lo mostrado y no se reconstruye. Se asume `ContentImmutable` para las dos (§2), la clase más estricta que les cabe, como `rep.ExportJob`. Si el dueño prefiere `Projection`, el cambio es la clase de cada tabla en `table-classes.json` (el migrador regenera permisos y triggers) y quitar la declaración de su trigger en EF. **Confirmada por el dueño (19-dic-2026):** `ContentImmutable` para las dos, con su lista explícita de columnas mutables de estado y gestión, y `AppendOnly` para la respuesta. 06 §5.1 y §2.4 se ajustan en un PR normativo aparte.
14. **`PA-028-14` (no bloquea; antes de 28d-1):** `ChainHeadsJson` es `json` no nulo en 06 y `ISJSON` no acepta un `null` suelto, pero el documento de 28a lleva `"chainHead": null` para el trabajador sin cadena (con `PA-028-8`). Se asume que 28d-1 guarda la cabeza como objeto `{"seq":…,"entryHash":"…"}` y, sin cadena, un objeto vacío `{}`. El documento canónico, que es lo que se hashea, conserva su `null`. **Resuelta por el dueño (19-dic-2026):** así, y el documento de 28a conserva `"chainHead": null` y sus bytes exactos. 28b restringe la columna a objeto (`ISJSON(…, OBJECT)`) y la prueba ya no acepta `[]` (§2, mutación 37). El escritor y el lector de 28d-1 validan forma y tipos y rechazan un estado inválido sin convertirlo en ausencia de cadena.
15. **`PA-028-15` ([docs] antes de 28f):** 28a cierra un caso como `NoChangeNeeded` solo con una explicación (`Resolve(…, explained)`), pero 06 ENT-TimesheetObjectionCase no tiene dónde guardarla, y es texto libre. 06 §3.7 ya prevé `att.AttendanceEvent` y `att.AttendanceNote` para "transiciones … de casos y su texto libre", que aún no existen. Opciones: (a) esas dos tablas, que 28f crearía si nadie las crea antes; (b) una columna `ResolutionNoteId uid?` en el caso, con una migración _expand_ en 28f. 28b no agrega nada. **Resuelta por el dueño (19-dic-2026): opción (a).** `NoChangeNeeded` usa `att.AttendanceEvent` con `NoteId` hacia `att.AttendanceNote` (06 §3.7). Se exige la explicación y se preserva la transición aunque proceda suprimir el texto. La falta de un mecanismo para corregir una pausa no justifica cerrar el caso (#337).
16. **`PA-028-16` (no bloquea; [docs]):** el diagrama de 06 §2.4 pone `Timesheet ||--o{ TimesheetAcknowledgement` (cero o más respuestas por versión), mientras RN-188 y 28a responden una versión una sola vez: el trabajador, o el sistema al vencer. Se asume la UQ `(TenantId, TimesheetId)`, que cabe en "cero o más" pero es más estricta. Una versión nueva tiene su propia respuesta, y la anterior queda como evidencia en su versión. **Confirmada por el dueño (19-dic-2026):** RN-188 permite cero o una respuesta definitiva por versión, `NoResponse` incluida. Se conserva la UQ por tenant y versión, y la parte que escriba las respuestas (28d-2 o 28e) prueba la carrera de la respuesta contra el vencimiento.
17. **`PA-028-17` (no bloquea; [dueño]):** el plan de 28c decía rectificar "no aplica" con fundamento, pero 08 §4.10 dice que el registro de jornada, con sus resúmenes y objeciones, se rectifica "solo mediante un evento de corrección" (PRV-019). Se asume `ByCorrectionEvent` para las tres tablas (§3): se corrige el registro y sale una versión nueva. Si el dueño prefiere "no aplica" (por ejemplo `LegalObligation`, como `compl.DpaAcceptance`), el cambio es hacer virtual `Rectification` en la base y sobrescribirla en los tres handlers (los dos de 33i-1d-1 siguen igual).
18. **`PA-028-18` (no bloquea; [docs]):** 08 §4.10 dice que el acceso entrega un "extracto JSON + PDF con folios y hashes", sin decir qué parte de un resumen. Se asume que cada versión, también las reemplazadas, va con su contenido canónico completo y su hash (§3), porque es la evidencia de lo mostrado y así el titular puede verificarlo. El PDF no es parte de este paquete.
19. **`PA-028-19` ([docs] antes de 28e):** el comentario de una objeción va por `NoteId` a un almacén de notas de `att` que aún no existe (06 §3.7, `att.AttendanceNote`; con `PA-028-15`). D56 exige su línea de inventario y su handler antes de que 28e escriba una nota real. Se asume que la parte que lo cree (28e o 28f) agrega los dos. Hoy el acceso entrega solo el `noteId`. **Sigue abierta.** 28f-1b-1 crea `att.AttendanceNote` con su handler y su línea del inventario (§9), pero solo para la explicación de un cierre `NoChangeNeeded` (`Kind` = `CaseResolution`, `SubjectId` = el caso). El comentario de una objeción (`att.TimesheetAcknowledgement.NoteId`) necesitará su propio `Kind`, una migración que amplíe `CK_AttendanceNote_Kind` y revisar `AttendanceAccess` (el autor es el trabajador, el `SubjectId` y lo que entrega el acceso ARCO). Mientras tanto `POST /me/timesheets/{id}/object` sigue rechazando `comment` (§6, §10).

20. **`PA-028-20` (no bloquea; [docs]):** la zona que cierra la semana se toma de la adscripción de la última fecha de la semana en la que el trabajador está adscrito (Organization), no de la zona de referencia del día de Scheduling (RN-002), que además considera el teletrabajo. Las dos coinciden para quien trabaja en su centro. Para quien teletrabaja desde otra zona, el cierre puede moverse unas horas. Se asume la adscripción (§4), que no depende de la modalidad de cada día.
21. **`PA-028-21` (no bloquea; [docs] y Organization):** el perfil de RN-241 de cada fecha va sin SCIAN ni puesto (Organization no los expone) y sin exenciones del tenant (`org.RegistrationExemption` no existe). Una exención del instrumento por sector o puesto no se aplica todavía. Es lo mismo que el cálculo de la jornada (`Exempt: false`). Se cierra cuando Organization exponga esos datos, y entonces el resumen y la jornada los leen juntos.
22. **`PA-028-22` (no bloquea):** una corrección aparece en la fecha de su jornada (`WorkdayDate`). Una que reasigna la fecha de un marcaje aparece en su fecha original, y el marcaje en la fecha que lo tiene ahora. Se asume así (§4).
23. **`PA-028-23` ([dueño], no bloquea 28d-1; antes de tenants grandes):** el job es un barrido cada hora sobre la semana actual y las 6 anteriores. Esto tiene dos efectos. (a) Un cambio en una semana más vieja no da versión nueva, lo que contradice lo que asume `PA-028-12` ("cualquier cambio posterior"). (b) Cada hora se vuelve a armar el contenido de cada semana ya emitida para compararlo: 7 semanas × 7 lecturas de TimeTracking por trabajador. Opciones: un disparo por cambio (`WorkdayRecalculated` y los eventos de corrección) para las versiones nuevas, con el barrido solo para las versiones 1; o una ventana hacia atrás configurable. Se asume el barrido hasta decidir, con el costo medido en 28j.
24. **`PA-028-24` (no bloquea; con `PA-028-1`):** mientras la espera por defecto sea 24 h y la ventana de D37 también, la corrida de la hora en punto llega unos segundos después de cierre + 24 h. Casi todo resumen cuenta como tardío en TST-084 y en el log 2801, aunque se emite igual. Se resuelve con el PR normativo de la respuesta del dueño a `PA-028-1` (6 h por defecto), sin cambiar código.
25. **`PA-028-25` (no bloquea; [docs]):** cuando `L.week_start_day` cambia de vigencia, la semana que cruza el cambio puede no tener un inicio válido con ninguno de los dos valores. Ejemplo: lunes hasta el domingo 28 de marzo y domingo desde el lunes 29. El martes 30 da el domingo 28 con el valor nuevo, pero el 28 todavía es de una semana de lunes. RN-006 no dice qué semana se arma. Se asume que cada fecha usa el valor vigente en ella, que la fecha que ya no es primer día se cuenta como `skipped` sin lanzar (§5) y que esa semana de transición no lleva resumen. Opciones: la semana del cambio corre con el valor anterior hasta el primer inicio del nuevo, o se emite una semana corta.
26. **`PA-028-26` (no bloquea; [docs]):** el empleador con que se encadena `TimesheetAcknowledged` (05 §5.4: la raíz diaria que guarda la hoja) se toma de la relación laboral vigente en la última fecha de la semana con adscripción, la misma fecha que da la zona y las claves (`PA-028-2`). Para quien cambia de empleador dentro de la semana, la respuesta queda en la raíz del último. Tras una baja registrada después con último día anterior a la semana, se usa la última relación contratada hasta el fin de la semana (revisión de #501). Se asume así (§5), sin guardar el empleador en la versión (sin cambio de esquema).
27. **`PA-028-27` (no bloquea; [docs]):** 05 §9.2 describe `TimesheetDeadlineJob` como "diferido por resumen", mientras 06 crea el IX filtrado `WHERE Status = 'Pending'` para él. Se asume un barrido cada hora por tenant sobre ese índice (§5), que no pierde un vencimiento si se cae un job programado y es idempotente por construcción. El recordatorio de 05 §9.2 queda en 28h (`PA-028-6`).
28. **`PA-028-28` (no bloquea; [docs]):** 07 §5.2 lista `TimesheetRespondedV1` con `response` sin decir si incluye el `NoResponse` del sistema. Se asume que sí (§5), como `CorrectionRespondedV1`, porque Reporting lo necesita para el porcentaje sin respuesta de RF-REP-010 (28i) y Notifications para avisar a RH si lo decide.
29. **`PA-028-29` (no bloquea; [dueño]):** el vencimiento de una corrección escribe `CorrectionNoResponse` en la bitácora (`IAuditTrail`), y el de un resumen no escribe nada ahí: su evidencia es la respuesta del sistema (append-only) y su entrada en la cadena. ¿Hace falta también una acción `TimesheetNoResponse` en la bitácora? Se asume que no hasta decidir. Agregarla no cambia lo demás.
30. **`PA-028-30` (no bloquea; [docs]):** 07 §1.3 da `409` a `InvalidStateTransition`, mientras API-Timesheets da `422 InvalidStateTransition` a la respuesta fuera de plazo. La máquina de 28a da el mismo veredicto a una versión ya respondida y a una vencida. Se asume `422` para las dos (§6) hasta conciliar el catálogo.
31. **`PA-028-31` (no bloquea; [docs]):** la respuesta del trabajador lleva `IpCommitment` (06 ENT-TimesheetAcknowledgement), y la IP se conserva un año en la bitácora (05 §5.2). 06 ENT-AuditEntry no nombra acciones para el resumen. Se asume, como la aceptación de una corrección, una entrada `TimesheetAcknowledged` o `TimesheetObjected` en `IAuditTrail` con la sal del compromiso (§6).
32. **`PA-028-32` (no bloquea; [docs]):** una respuesta que no consigue el candado de la semana en 10 s (la emisión o el vencimiento lo tienen) no tiene código en 07 §1.3. Se asume `409 TimesheetBusy`, sin escribir nada y repetible con la misma llave (§6).
33. **`PA-028-33` (no bloquea; [docs]):** 07 da las lecturas del trabajador (`GET /me/timesheets` y su detalle) a "EMP" y la matriz no tiene un permiso propio para ellas. Se asume `Timesheet.View`, que el trabajador tiene sobre lo suyo, como `GET /me/corrections` con `Correction.View`. Los demás roles que lo tienen leen ahí solo su propio expediente (§7).
34. **`PA-028-34` (no bloquea; [docs]):** 07 no da el orden de `GET /me/timesheets`, ni si lista las versiones reemplazadas, ni qué filtra `from`. Se asume: todas las versiones, de la semana más reciente a la más antigua y de la versión más nueva a la más vieja, con cursor de 07 §1.5; `from` deja las semanas que terminan ese día o después (§7).
35. **`PA-028-35` (no bloquea; [docs]):** 07 nombra en el detalle el contenido por día, `contentSha256`, la versión y el plazo. Se asume que también trae el documento con su forma, `answer`, `objectionCase`, `supersededById`, `generatedAt` y `deliveredAt`, que UX-024 necesita, sin datos de nadie más (§7).
36. **`PA-028-36` (no bloquea; [docs]):** 07 da `GET /timesheets` a MGR, HR, ADM, PAY y AUD, pero la matriz da `Timesheet.View` también al trabajador (S) y a soporte. Se asume el permiso de la matriz con el alcance de cada quien: el trabajador lee el avance de su propia semana (§8).
37. **`PA-028-37` (resuelta por D63):** D63 es vinculante ("el jefe nuevo ve desde la fecha efectiva y dentro de su alcance vigente"), así que el avance y los casos cruzan el alcance de hoy con el de las fechas de la semana (DD-1), con las reglas de `WorkdayReach`. `SUPUESTO:` basta que la intersección con una de las siete fechas no sea vacía, porque el estado de la semana es un solo valor (§8). Queda para el PR de documentación decirlo en 07.
38. **`PA-028-38` (no bloquea; [docs]):** 07 no dice si `weekStart` es obligatorio, qué filtra `status`, qué adscripción toma `workSiteId` ni la forma de la respuesta. Se asume: semana obligatoria y exacta, estado efectivo de MET-046 (una `Pending` vencida es `NoResponse`), conteos de la semana sin el filtro ni la página, adscripción de hoy y `404` para un centro inexistente (§8).
39. **`PA-028-39` (no bloquea; [docs]):** 07 no da orden ni campos de los casos. Se asume del abierto más reciente al más antiguo, con quién de RH lo tomó, y en el detalle la versión objetada con su hash y la que la reemplazó (§8).
40. **`PA-028-40` (no bloquea; con `PA-028-15`):** la respuesta del dueño a `PA-028-15` nombra `att.AttendanceEvent` para `NoChangeNeeded`. 03 §10 pide que toda transición sea un evento append-only con actor, hora confiable y motivo, y la tomaría también `/assign`. Se asume que 28f-1b escribe un `AttendanceEvent` por cada transición del caso (`Open` → `InProgress` y → `Resolved`), y la nota solo con `NoChangeNeeded` (plan, punto 6).
41. **`PA-028-41` (no bloquea hasta 28f-2; [dueño]):** la revisión del PR de documentación #496 mostró que el recorrido de referencias de ADR-IMP-014 punto 7, que corre una sola vez al abrir el caso nuevo, no ve una corrección cuyo `Origin` se confirma después: un alta del caso previo que estaba `Pending` o `Uncertain` y la reconciliación confirma, o una corrección que RH agrega al caso de una versión reemplazada que sigue abierto. RH podría cerrar el caso nuevo sin ella (RN-188), o proponer otra y RN-160 retiraría la del caso previo. `SUPUESTO:` al confirmar un `Origin` (ruta directa o reconciliación), la misma transacción escribe en el outbox `TimesheetObjectionCaseOriginConfirmedV1`, y `LinkObjectionCaseReferencesJob` propaga esa corrección a cada caso posterior abierto (no `Resolved`) de la semana que encuentra al ejecutarse, con las mismas comprobaciones, deduplicación y `ReferenceReview` del punto 7 y `Provenance = AutoOnOriginConfirmed`; `/resolve` responde `409 InvalidStateTransition` mientras un caso anterior de la semana tenga un alta `Pending`, `Uncertain` o `Confirmed` sin `ReferencePropagatedAtUtc`, comprobado bajo el bloqueo del caso; un caso ya `Resolved` no recibe la referencia (ADR-IMP-014 puntos 7.7 y 7.8). También se asume, por una segunda observación de la misma revisión, que el job escribe los vínculos `PriorCase` antes de recorrer y que los casos previos son siempre los de una versión anterior del mismo trabajador y la misma semana, sin depender de que esos vínculos existan (punto 7.1). ¿Lo confirma el dueño, o prefiere otra forma (por ejemplo, que la confirmación tardía deje siempre una revisión explícita para RH)? **Resuelta por el dueño (22-dic-2026, comentario `7972557827` del PR #496):** «**PA-028-41.** Confirmo la propagación idempotente a los casos posteriores abiertos de ADR-IMP-014 §7.8, tanto por confirmación directa como por reconciliación, con la espera de §7.7. Mantener la revisión de RH para coincidencias ambiguas, la trazabilidad y el respeto a los casos ya resueltos. Para evitar que un vínculo faltante oculte una operación, identificar los casos por tenant, trabajador, misma semana y versión anterior. Materializar PriorCase de forma idempotente al iniciar el recorrido, antes de evaluar las correcciones. Usar el mismo criterio de pertenencia en cierre, propagación y recorrido de casos preexistentes. Cubrir concurrencia, reentrega y backfill en TST-070.» Quedó en ADR-IMP-014 (puntos 7.1, 7.7, 7.8 y 8), 05 §9.2, 06, 07, 10 BLK-F1-028 y 11 TST-070; siguen como `SUPUESTO` solo los nombres y el momento del recorrido de recuperación.
42. **`PA-028-42` (no bloquea; [docs]):** 06 define `att.AttendanceNote` "como `time.PunchNote`" sin `Kind`, `EmployeeId` ni `SubjectId`, y 08 §4.10 no dice si el acceso entrega su texto. Se asume la nota con esas tres columnas, `Kind` = `CaseResolution`, y su texto entregado al titular (responde a su objeción), nunca su sal ni su autor (§9).
43. **`PA-028-43` (no bloquea; [#48]):** el texto de la nota se suprime con la disociación del trabajador por la vía privilegiada de retención (33g-1), que pregunta `IsHeld()` antes (D28). Hasta entonces la disociación por plazo de `att.AttendanceNote` falla cerrada, como `time.PunchNote`, y el evento con su `NoteId` se conserva siempre (`PA-028-15`).
44. **`PA-028-44` (no bloquea; [docs]):** `att.AttendanceEvent` no tiene llave foránea al sujeto (polimórfico: `SubjectType` y `SubjectId`) ni a la nota (suprimible), como `req.RequestEvent`. Se asume que el comando de 28f-1b-2 escribe el caso, su evento y su nota en una sola transacción.
45. **`PA-028-45` (no bloquea; [docs]; numerada `PA-028-41` en la nota de 28f-1b-1, PR #512, y renumerada al fusionar `main` en el PR #496, donde `PA-028-41` ya era la pregunta de la propagación que resolvió el dueño):** 06 §3.7 da `EventType vc(32)` sin catálogo. Se asume que el de una asignación es `Assigned` (también al reasignar un caso `InProgress`) y el de un cierre, su código de resolución (`CorrectionsResolved`, `NoChangeNeeded`), y que la apertura no es un evento: la registra la respuesta `Objected` (§9).
46. **`PA-028-46` (resuelta por el dueño el 23-dic-2026; [dueño]):** ADR-IMP-014 ofrecía a RH, ante una revisión `ReferenceReview` duradera (`WorkdayChanged`, `ReassignmentSplit`), «una corrección nueva desde el caso, sujeta a RN-160»; pero esa corrección, sobre el mismo marcaje, retira la del caso anterior (RN-160, TST-068): el doble efecto que evita la propagación del punto 7.8 (revisión `5026076384` del PR #496). ¿Cómo atiende RH una revisión duradera sin ese retiro? `SUPUESTO:` mientras no se responda, la única vía es el cierre según RN-188 (por ejemplo, `NoChangeNeeded` con explicación), y la revisión queda en el detalle del caso como evidencia. **Resuelta por el dueño (23-dic-2026, comentario `7974140560` del PR #496):** «Para PA-028-46, mantener la vía de RN-188 con revisión explícita de RH y evidencia. ReferenceReview por sí sola no autoriza reemplazar una corrección ni implica que el asunto esté resuelto. RH comprueba el resultado y documenta por qué procede el código de cierre. NoChangeNeeded solo si verifica que no hace falta cambiar nada. Si persiste una discrepancia sin vía válida de resolución, dejar el caso en InProgress y escalar a revisión de RH, sin ofrecer una segunda corrección sobre el mismo marcaje que retire la anterior. Conservar origen, motivo y trazabilidad. Probar ambos desenlaces y ausencia de retiro involuntario (TST-068/070). Sobre la espera de recálculo, conservar el contrato de RN-223. Usar recuperación idempotente con reintento espaciado y conciliación de recorridos incompletos, sin depender exclusivamente de WorkdayRecalculatedV1. Probar recálculo sin cambios y evento consumido antes del borrado de la fila.» Quedó en ADR-IMP-014 (puntos 7.5 a 7.8 y 8), 05 §9.2, 06, 07, 10 BLK-F1-028 y 11 TST-068 y TST-070; la explicación en todo cierre de un caso con revisiones quedó también en 03 RN-188 y «Cierre sin cambios»; siguen como `SUPUESTO` el cambio de `CK_AttendanceEvent_Note`, el escalamiento como reasignación con `/assign`, el `409 CorrectionAlreadyOpen` de la admisión y los nombres, las claves y los valores del reintento y de la conciliación.
47. **`PA-028-47` (resuelta por el dueño el 23-dic-2026; [dueño]; privacidad):** la operación de un caso guarda el motivo de la corrección pedida en `att.AttendanceNote` (`ReasonNoteId`), porque la reconciliación de un pedido que nunca llegó a TimeTracking reenvía el mismo texto, y la nota `CorrectionReason` de `time.PunchNote` todavía no existe; pero `CK_AttendanceNote_Kind` solo admite `CaseResolution`, y el acceso ARCO (`AttendanceAccess.cs`, `PA-028-42`) solo entrega el texto de ese tipo (revisión `5026367912` del PR #496). `SUPUESTO:` la parte 28f-2 agrega `Kind = 'OperationReason'` y entrega su texto al titular, con la regla de `time.PunchNote` `CorrectionReason` (es el motivo de una corrección de su registro, D30), también cuando la operación quedó `Rejected` o `Pending` y el trabajador nunca vio la corrección; retención y supresión como la nota de cierre (R-LAB, `IsHeld()` antes, D28). ¿Lo confirma el dueño, o prefiere retener el texto de las operaciones que nunca crearon una corrección (`textWithheld`)? El número 49 lo usa la revisión siguiente (`PA-028-49`) y el 50 queda libre; 51 a 55 los usa la nota de 28f-1b-2 (rama `blk/f1-028-asignar`). **Resuelta por el dueño (23-dic-2026, comentario `7982590021` del PR #496):** «Incluir OperationReason en el acceso ARCO del titular conforme a D30 y la regla de CorrectionReason, también en Pending y Rejected. El estado por sí solo no justifica textWithheld. Proteger datos de terceros y aplicar las restricciones de acceso justificadas, con motivo auditable y revisión de privacidad cuando proceda. Aislar por tenant y titular. Conservar las reglas de retención y legal hold. Probar operación sin corrección, denegación de acceso cruzado y texto protegido.» Quedó en 06 (ENT-TimesheetObjectionCaseOperation, ENT-AttendanceNote) y 11 TST-070; siguen como `SUPUESTO` el nombre del `Kind` y la ampliación de `CK_AttendanceNote_Kind`.
48. **`PA-028-48` (resuelta por el dueño el 23-dic-2026; [dueño]):** la regla del dueño (`PA-028-46`) habla de «una segunda corrección sobre el mismo marcaje», pero una `AddPunch` no tiene marcaje objetivo: `ProposeCorrection.cs` solo busca las correcciones que reemplaza con `TargetPunchId`, `UQ_PunchCorrection_OpenPerPunch` filtra `TargetPunchId IS NOT NULL` y `AcceptCorrection.cs` no vuelve a simular la secuencia, así que dos casos pueden agregar cada uno un `ClockOut` a la misma jornada y el trabajador aceptar los dos: un efecto duplicado contra `PA-028-4` (revisión `5026399234` del PR #496). `SUPUESTO:` para una `AddPunch`, las comprobaciones de la admisión (ADR-IMP-014 punto 7.7 (c)) y el puerto (paso 6.2) usan la clave (trabajador, jornada efectiva, tipo de marcaje propuesto): con una corrección abierta o una operación `Pending`, `Uncertain` o `Confirmed` sin propagar de otro caso con la misma clave → `409 CorrectionAlreadyOpen` (en el puerto, rechazo guardado). ¿Confirma el dueño esa clave, o prefiere una más amplia (por ejemplo, cualquier corrección abierta de esa jornada que venga de otro caso)? **Resuelta por el dueño (23-dic-2026, comentario `7982590021` del PR #496):** «Para AddPunch usar (TenantId, EmployeeId, WorkdayDate efectiva, tipo propuesto) entre casos. No bloquear toda la jornada. Aplicar el control de ADR-IMP-014 §§6.2 y 7.7(c) antes de existir los vínculos, también con operaciones Pending, Uncertain o Confirmed sin propagar. Serializar por la clave y revalidar al aplicar para que una aceptación concurrente no duplique el efecto. Conservar 409 CorrectionAlreadyOpen y la idempotencia del reintento. Probar dos ClockOut concurrentes, cruce de medianoche y marcajes legítimos de otro tipo en TST-068/070. La clave restringe propuestas en conflicto, no la captura de marcajes reales.» Quedó en ADR-IMP-014 (pasos 6.2 y 7.7 (c)), 03 RN-160, 06 ENT-PunchCorrection, 07 (§1.3 y API-Timesheets) y 11 TST-068 y TST-070; sigue como `SUPUESTO` que la serialización por la clave es `PunchLocks.Worker`.
49. **`PA-028-49` (resuelta por el dueño el 23-dic-2026; [dueño]):** la quinta resolución (`PA-028-48`) pide la clave para `AddPunch` y «revalidar al aplicar». Si la propuesta solo mirara las adiciones abiertas de otro caso y la aplicación las ya aplicadas, el puerto podría crear una corrección (`Created`, guardada) que nunca se puede aplicar y que retiene el caso hasta que RH la retire (revisión `5028812349` del PR #496). Por eso las dos comprobaciones son distintas: al proponer cuentan la abierta y la ya aplicada; al aplicar, solo la ya aplicada, porque si contara la abierta dos abiertas se bloquearían entre sí para siempre (revisión `5028861055`); dos abiertas con la misma clave solo existen si la jornada efectiva de una cambia por RN-005, y la primera aceptación gana. La pregunta es solo si una `AddPunch` de otro caso ya aplicada (`Accepted` o `EmployerResolved`) bloquea la propuesta nueva y la segunda aceptación. Opciones: **(a), recomendada:** sí bloquea las dos; es coherente y falla pronto, con el `409 CorrectionAlreadyOpen` guardado al proponer; un segundo `ClockOut` legítimo de un turno partido necesitaría una propuesta del mismo caso o de otro tipo. **(b):** no bloquea ninguna de las dos; la segunda aceptación también aplica y el segundo `ClockOut` legítimo se admite. En las dos, «la clave restringe propuestas en conflicto, no la captura de marcajes reales»: los marcajes del dispositivo no pasan por esta regla. **Resuelta por el dueño (23-dic-2026, comentario `7983007337` del PR #496):** «**PA-028-49, precisión de PA-028-48.** Recomiendo (a) con la corrección del hallazgo de RN-162. Una AddPunch ya aplicada de otro caso bloquea un segundo efecto conflictivo tanto al proponer como al aceptar. Evaluar el marcaje creado en su estado efectivo vigente, con aislamiento por tenant y trabajador. Si fue invalidado, ya no bloquea. Si cambió de jornada o tipo, comparar contra su jornada y tipo actuales. Conservar por separado la propuesta original para auditoría. Al aceptar, serializar y revalidar en la misma operación, sin que dos propuestas abiertas se bloqueen mutuamente. La primera aplicación válida gana. La coincidencia de jornada y tipo sirve para detectar conflicto potencial. En turno partido, si la secuencia vigente demuestra que se trata de otro intervalo legítimo, no tratarlo como duplicado. Si falta evidencia, conservar la revisión explícita de RH sin inventar marcajes, alterar el tipo ni eludir el vínculo del caso. Cubrir en TST-068/070 duplicado, invalidación, reasignación, cambio de tipo, dos intervalos válidos y aceptación concurrente. Mantener intacta la captura real.» Quedó en ADR-IMP-014 (pasos 6.2 y 7.7 (c)), 03 RN-160, 06 ENT-PunchCorrection, 07 (§1.3, API-Corrections, API-Timesheets), TST-068 y TST-070, el registro y el decision-log. Sin evidencia de otro intervalo, la propuesta se admite marcada para la revisión explícita de RH, no se rechaza con `409` ni se aplica sola, y aceptarla no la aplica mientras siga marcada (D14, RN-164). `SUPUESTO` de forma, para 28f-2: el cálculo de la evidencia sobre la secuencia vigente y la forma de la marca, de la confirmación de RH y de su respuesta; no queda una elección del dueño.

Las preguntas de 28f-1b-2 (PR #513) empiezan en `PA-028-51`, porque #496 usa de `PA-028-45` a `PA-028-49`; `PA-028-50` queda libre.

51. **`PA-028-51` (no bloquea; [docs]):** el último `SUPUESTO:` de §9 decía que 28f-1b-2 calcularía `RetainUntilUtc` de la nota. Las notas hermanas (`time.PunchNote`, `req.RequestNote`) lo dejan nulo porque R-LAB corre desde la baja, y la disociación por plazo de `att.AttendanceNote` falla cerrada (`PA-028-43`). Se asume nulo también aquí (§10).
52. **`PA-028-52` (no bloquea; 28f-2 o 28g-2):** el detalle de RH (`GET /timesheet-objection-cases/{caseId}`) aún no muestra las transiciones ni la explicación del cierre. Se asume que las agrega la parte que diseñe la bandeja de RH, que decide qué ve RH de quién actuó. El trabajador ya las recibe en su acceso ARCO.
53. **`PA-028-53` (no bloquea; [docs]):** 06 ENT-AuditEntry no nombra acciones para los casos, pero RF-ADM-017 audita "correcciones y resoluciones", y `ResolveCorrection` y `AnswerTimesheet` escriben su entrada. Se asume `ObjectionCaseAssigned` y `ObjectionCaseResolved` sobre `TimesheetObjectionCase`, con el estado y el código, nunca la explicación (§10).
54. **`PA-028-54` (no bloquea; [docs]):** 07 no da cuerpo para `/assign` ni dice a quién se asigna. Se asume que quien llama toma el caso (o lo vuelve a tomar) y que cualquier persona de RH con alcance lo cierra, no solo quien lo tomó; el evento dice quién actuó (§10).
55. **`PA-028-55` (no bloquea; con `PA-028-10`):** RN-188 y 07 cierran un caso como `CorrectionsResolved` sobre las correcciones ligadas, y el enlace llega en 28f-2. Hasta entonces ningún caso tiene correcciones ligadas, y `/resolve` con `CorrectionsResolved` da `409 InvalidStateTransition` con un mensaje que sugiere `NoChangeNeeded` (§10). 28f-2 lee las correcciones del caso sin cambiar el contrato.

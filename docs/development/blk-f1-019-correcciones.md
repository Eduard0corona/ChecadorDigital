# BLK-F1-019 — Correcciones: dominio y API (TimeTracking)

> **Estado (7-dic-2026):** en curso. Parte 19a (núcleo puro, §1) fusionada ([#254](https://github.com/Eduard0corona/ChecadorDigital/pull/254)); parte 19b (esquema, §2) fusionada ([#255](https://github.com/Eduard0corona/ChecadorDigital/pull/255)); parte 19c-1 (políticas, alcance y simulación, §3) en revisión.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** como los bloques anteriores de F1, este empieza sin BLK-F1-011 a BLK-F1-015 (canal móvil, sincronización offline y notificaciones). Lo que necesita la entrega de la notificación (RN-163) o el dispositivo del trabajador lleva su `SUPUESTO:` visible en el PR de su parte.
>
> El bloque (10 BLK-F1-019) corrige sin borrar (P-1, D14): una corrección propone un valor, el trabajador lo acepta o lo rechaza, y el valor vigente es el original más las correcciones aceptadas o resueltas por el empleador (RN-162). Ya existen la máquina de estados del marcaje con `InvalidatedByCorrection` (RN-180), el canal `Correction` de `PunchRecordedV1`, las políticas `Correction.*` (`PolicyCatalog`), los permisos `CorrectionView`, `CorrectionRespondOwn`, `CorrectionPropose`, `CorrectionResolve` y `ApprovalDecide`, la reautenticación (`x-reauth`), `time.PunchNote` con su tipo `CorrectionReason`, y la vista `time.PunchView` con `IsCorrected`, `IsDisputed` y `OpenCorrectionId`. Se entrega en partes, cada una en su PR:
>
> 1. **19a — núcleo puro** (§1): tipos, estados y orígenes; la forma de una propuesta (RN-160); la máquina de RN-187; la simulación de la secuencia (RN-160); el valor vigente y sus banderas (RN-162); el plazo de respuesta (RN-163). Sin esquema ni endpoints.
> 2. **19b — esquema:** `time.PunchCorrection` (contenido inmutable por columna, estado proyectado) y `time.PunchCorrectionEvent` (append-only), con sus restricciones escritas desde el dominio, RLS y clases de tabla.
> 3. **19c — proponer y simular**, en dos PR (§3). **19c-1:** las políticas `Correction`, el alcance "si política" del jefe y `POST /corrections/simulate`. **19c-2:** `POST /corrections` del empleador (jefe si `manager_can_propose`, RH en su alcance → `PendingEmployee`), que rechaza con `ConflictOfInterest` la propuesta sobre el propio registro (RN-201 (1), §1); la propuesta que toma el lugar de la abierta (RN-160); el motivo en `time.PunchNote`; `ContentSha256`; la entrada `CorrectionProposed`; `PunchView.OpenCorrectionId`; `CorrectionProposedV1`.
> 4. **19d — responder:** `accept` (con `contentSha256`, evidencia y reautenticación si `reauth_on_accept`), `reject` (comentario y contrapropuesta opcional → `PendingApproval` ligada) y `withdraw`; la entrada `CorrectionResponded`.
> 5. **19e — aplicar:** al pasar a `Accepted` o `EmployerResolved`: valores vigentes en `PunchView`, el marcaje de canal `Correction` de un `AddPunch`, el cambio `InvalidatedByCorrection` de un `InvalidatePunch`, la fecha de un `ReassignWorkdayDate`, las banderas y el recálculo de la jornada (RN-165).
> 6. **19f — plazos:** `CorrectionDeadlineJob` (recordatorios −3/−1 y `NoResponse`, D14) y el atajo `POST /punches/{id}/request-invalidation` de la bandeja (RN-170).
> 7. **19g — resolución por el empleador:** `POST /corrections/{id}/resolve` (RN-164, `CorrectionResolved`, indicador `CorrectionWithoutConsent`). Depende de la pregunta abierta `PA-019-2`.
> 8. **19h — solicitud del trabajador:** origen `Employee` → `PendingApproval` con la ventana de RN-166 y su aprobación sin cambios o con cambios (RN-161). Depende de la pregunta abierta `PA-019-1`.
> 9. **19i — lecturas:** `GET /corrections`, `GET /me/corrections` y `GET /corrections/{id}` con original contra propuesto y línea de tiempo (RF-COR-007).
> 10. **19j — cierre:** TST-026 (sin exportación), TST-027, TST-067, TST-068 e INV-05 de punta a punta, y la revisión de la trazabilidad.
>
> Fuera del bloque (10): correcciones masivas (BLK-F2-012; `BatchId` queda nulo), periodos cerrados (BLK-F3-001; `IsExtemporaneous` queda en falso) y rutas multinivel (BLK-F2-004).
>
> **Decisiones del dueño que faltan (`PREGUNTA ABIERTA`), antes de 19g y 19h:**
>
> - **`PA-019-1` — aprobación de la solicitud del trabajador.** 07 y ADR-020 la mandan a la bandeja del puerto de aprobaciones de `Requests` (`/approvals/{stepId}/approve` con `changes`), que es de BLK-F2-004; 10 pone en este bloque un "aprobador simple jefe o RH". Opciones: (a, recomendada) una rebanada mínima del puerto ahora: un solo nivel en `req.ApprovalStep`, `OpenApprovalV1`/`ApprovalDecidedV1`, `IApprovalSubjectProvider`, `GET /approvals` y `POST /approvals/{stepId}/approve|reject`; (b) dejar RF-COR-004 y TST-027 para BLK-F2-004; (c) un `POST /corrections/{id}/approve` temporal, que se desvía del contrato.
> - **`PA-019-2` — evidencia de `EmployerResolved`.** `evidenceAttachmentId` apunta a `compl.Attachment`, que llega con BLK-F2-010. Opciones: (a) una carga mínima de adjuntos ahora; (b) evidencia temporal en texto con su `SUPUESTO`; (c) dejar `resolve` para cuando exista el adjunto.

## 1. Núcleo puro (parte 19a)

| Qué | Dónde | Cómo |
|---|---|---|
| Tipos, estados, orígenes y eventos | `TimeTracking/Domain/Corrections/CorrectionKind.cs`, `CorrectionStatus.cs`, `CorrectionOrigin.cs`, `CorrectionEventType.cs` | Los valores de 06 ENT-PunchCorrection (`Kind`, `Status`, `Origin`) y ENT-PunchCorrectionEvent (`EventType`). `CorrectionStatuses.IsOpen` (a lo más una abierta por marcaje, RN-160) e `IsApplied` (cambia el valor vigente y tiene `AppliedAtUtc`); `CorrectionOrigins.IsEmployer` (jefe, RH u objeción). |
| Forma de una propuesta | `Domain/Corrections/ProposedChange.cs` | `CorrectionShape.Check` como `CK_PunchCorrection_Shape` y `CK_PunchCorrection_ProposedNotFuture`: cada tipo lleva sus valores, la hora propuesta no pasa de ahora y `ReassignWorkdayDate` va solo a `d ± 1`. Los errores llevan el nombre del campo de 07 (`targetPunchId`, `proposed.punchType`, `proposed.occurredAt`, `proposed.workdayDate`) y el mensaje en es-MX. |
| Máquina de RN-187 | `Domain/Corrections/CorrectionMachine.cs` | `Start` da el estado y el evento iniciales (solicitud → `PendingApproval`/`Requested`; propuesta → `PendingEmployee`/`Proposed`; contrapropuesta → `CounterProposed`). `Decide(estado, origen, acción, papeles)` sigue la tabla `Transitions` y responde `Allowed` con su fila, `InvalidStateTransition` (409), `Forbidden` (403) o `ConflictOfInterest` (403). Los papeles son banderas (`AffectedEmployee`, `Proposer`, `Approver`, `Hr`, `System`) porque una persona puede tener varios. |
| Simulación de la secuencia | `Domain/Corrections/CorrectionSequence.cs` | `Simulate` repite RN-022 con los marcajes vigentes y el valor propuesto (`PunchSequence`, `OpenWorkday`, `PunchOrder`) y devuelve la secuencia con su veredicto y los marcajes que la corrección deja fuera de secuencia (`CorrectionInvalidSequence` si hay alguno). Solo juzga las correcciones que proponen un valor (`AddPunch`, `ChangeTime`, `ChangeType`); de una invalidación o una reasignación devuelve la secuencia que dejan, sin rechazarlas. |
| Valor vigente | `Domain/Corrections/EffectiveValue.cs` | `EffectiveValue.Of(original, aplicadas)` aplica las correcciones en orden de resolución (`AppliedAt`, luego id) y da las banderas `Corrected` y `Disputed`. |
| Plazo de respuesta | `Domain/Corrections/CorrectionDeadline.cs` | `ResponseDue(desde, zona, employee_response_days)`: el final del último día natural en la zona del trabajador, con la precisión de `datetime2(3)`. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una corrección nueva toma el lugar de la abierta solo si su autor podría retirarla: el proponente o RH.** RN-160 dice que una propuesta nueva pasa la anterior a `Withdrawn`, y 07 tiene `CorrectionAlreadyOpen` (409) para el marcaje que ya tiene una abierta. Cualquier otro recibe `CorrectionAlreadyOpen`: el trabajador responde a una propuesta rechazándola, con otro valor si quiere (RN-187), y el aprobador responde a una solicitud aprobándola con cambios. Desde `Rejected` o `NoResponse`, RN-187 da la propuesta nueva solo a RH (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una solicitud `PendingApproval` no se retira.** RN-187 deja retirar al proponente una corrección `PendingEmployee` y a RH una `Rejected` o `NoResponse`, y no tiene fila para retirar una solicitud. El trabajador que quiere otro valor solicita de nuevo, y la solicitud nueva toma el lugar de la anterior (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **RH que es el trabajador afectado no retira, reemplaza ni resuelve una corrección sobre su propio registro** (`ConflictOfInterest`). RN-164 lo dice de quien resuelve; aquí se extiende a las otras dos salidas de RH después de un rechazo o de la falta de respuesta, que deciden sobre la respuesta de ese mismo trabajador.
- **Nadie acepta una propuesta que hizo sobre su propio registro** (`ConflictOfInterest`, MAJOR de la revisión de [#254](https://github.com/Eduard0corona/ChecadorDigital/pull/254)). RH o un jefe que propone un cambio a su propia salida quedaría como proponente y como trabajador afectado, y aceptarla la daría por acordada sin contraparte (RN-201 (1), RN-161). Puede retirarla o rechazarla, que no cambian el valor vigente. La parte 19c-2 además rechaza proponer sobre el propio registro desde la ruta del empleador: ese cambio se solicita como trabajador y lo aprueba otra persona.
- `SUPUESTO:` **Una propuesta lleva solo los valores de su tipo; uno que el tipo no usa se rechaza** en vez de ignorarse. 06 pide los que cada tipo necesita y no prohíbe los demás. Un `ChangeTime` que además trae un tipo se leería como dos cambios, y el trabajador acepta exactamente lo que ve (RN-161).
- `SUPUESTO:` **La jornada de la simulación es la secuencia de la ruta del marcaje, no la agrupación por fecha de `Attendance`.** `TimeTracking` no consume `Attendance` (05 §3.4: el grafo de contratos es acíclico). Como esa agrupación, una jornada sin salida sigue abierta hasta `ClockIn + open_workday_max_hours` (RN-005), sin la gracia después del fin programado: una salida agregada a las 23:00 en un turno que terminó a las 18:00 arregla una salida olvidada, no es un marcaje fuera de toda jornada. Si la simulación admite una corrección que el cálculo lee fuera de secuencia, su marcaje pasa a revisión con `OutOfSequence` por la parte 18e (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Se rechaza la corrección que deja fuera de secuencia el marcaje que agrega o cambia, o uno que antes estaba en secuencia.** Un marcaje fuera de secuencia en otra parte de la jornada no la detiene. RN-160 pide que "la secuencia de la jornada" quede válida; leído al pie de la letra, una jornada con dos errores no se podría arreglar con una corrección a la vez, porque una corrección pendiente no cambia nada (RN-165) (`PREGUNTA ABIERTA`). Una jornada abierta no es un error: el ejemplo de RN-160 es `ClockIn` 09:00 sin salida.
- `SUPUESTO:` **`ReassignWorkdayDate` no mueve el marcaje en el tiempo, así que no cambia la secuencia de la simulación.** RN-160 lo acota a `d ± 1`; cómo agrupa el cálculo el marcaje reasignado es de la parte 19e.
- `SUPUESTO:` **Una invalidación nunca se rechaza por la secuencia que deja** (MAJOR de la revisión de [#254](https://github.com/Eduard0corona/ChecadorDigital/pull/254)). RN-160 simula "el valor propuesto", y una invalidación no propone ninguno: quita un marcaje y no mueve los demás. Lo que deja (una salida sin su entrada, el fin de una pausa sin su inicio) se completa con un `AddPunch` cuando la invalidación aplica (RN-180: "`Invalidated` → se puede proponer `AddPunch`"; RN-022: "si la corrección invalida el primero, el recálculo usa el segundo"), y mientras tanto el cálculo lo lee como dice RN-022 (parte 18e). Rechazarla dejaría como único camino para invalidar la entrada en revisión de una jornada con salida (RN-170) invalidar antes la salida legítima. La simulación devuelve de todos modos la secuencia que queda, para que quien propone la vea. Un cambio de hora que lleva la entrada después de la salida sí se rechaza, como el ejemplo de RN-160 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Un marcaje está `Disputed` mientras uno de sus valores vigentes (tipo, hora, fecha o invalidación) venga de una corrección `EmployerResolved`.** RN-162 dice "si alguna `EmployerResolved` afecta el valor vigente": un valor resuelto por el empleador y cambiado después por otra corrección que el trabajador aceptó ya no viene de la disputa.
- `SUPUESTO:` **El plazo corre hasta el final del último día natural en la zona del trabajador**, como el ejemplo de 07 (`"responseDueAt": "2027-01-21T05:59:59.999Z"`). Una propuesta entregada el 15 a cualquier hora se puede responder hasta el 20 a las 23:59:59.999. Desde cuándo cuenta (la entrega de RN-163, que llega con BLK-F1-021) lo decide la parte 19f.
- `SUPUESTO:` **El origen `Objection` es del empleador.** RN-169 dice que RH resuelve una objeción con correcciones de origen RH `PendingEmployee` ligadas al caso; 06 tiene el valor `Objection` aparte. Se trata como una propuesta del empleador: espera al trabajador y RH la puede resolver (RN-164).
- **RH puede retirar una corrección `Rejected` de cualquier origen.** La última fila de RN-187 no distingue el origen, a diferencia de "Resolver".
- **Sin aceptación tácita (D14):** la única fila del sistema lleva a `NoResponse`; solo el trabajador acepta y solo el aprobador aprueba (una prueba lo recorre sobre la tabla).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-160, TST-068 (la parte U: `AddPunch(ClockOut 08:30)` tras `ClockIn` 09:00 se rechaza; `ReassignWorkdayDate` a d+2 se rechaza) | `CorrectionSequenceTests.RN_160_an_exit_at_08_30_added_to_a_workday_with_its_entry_at_09_00_is_rejected_for_its_sequence`; `CorrectionShapeTests.RN_160_a_reassignment_goes_only_to_the_day_before_or_after_and_one_to_d_plus_2_is_rejected` |
| RN-160 (forma de cada tipo; hora no futura; simulación de hora, tipo, invalidación y reasignación; la invalidación de RN-170 y el `AddPunch` posterior de RN-180) | `CorrectionShapeTests` (5); `CorrectionSequenceTests` (12) |
| RN-161, RN-187 (estados iniciales; contrapropuestas; cada fila de la tabla) | `CorrectionMachineTests.A_request_of_the_worker_…`, `A_counterproposal_…`, `Each_row_of_RN_187_leaves_its_status_and_records_its_event` (13 casos), `An_agreed_resolved_or_withdrawn_correction_is_final` |
| RN-201, 02 A-1 (nadie aprueba su propia solicitud ni acepta su propia propuesta) | `CorrectionMachineTests.Nobody_approves_their_own_request`, `Nobody_accepts_a_proposal_they_made_about_their_own_record` (3 casos) |
| D14, RN-163, RN-164, TST-067 (la parte U: `NoResponse` y nunca `Accepted`; solo RH resuelve, nunca el jefe ni el trabajador afectado; disputa visible en el valor) | `CorrectionMachineTests.D14_the_time_running_out_leaves_no_response_and_nothing_but_the_worker_accepts`, `RN_164_only_HR_resolves_…`; `EffectiveValueTests.A_value_resolved_by_the_employer_is_disputed_while_it_is_in_force` |
| RN-160 (una abierta por marcaje; la nueva toma su lugar) | `CorrectionMachineTests.A_new_correction_takes_the_place_of_the_open_one_only_for_its_proposer_or_HR`, `Only_the_proposer_withdraws_…` |
| RN-162, RF-COR-001 CA1 (18:00 → 19:00 corregido; orden de resolución). Que el `Punch` original y su `entryHash` no cambian (P-1, TST-068) lo prueba la integración de la parte 19e | `EffectiveValueTests` (6) |
| RN-163 (plazo en días naturales de la zona del trabajador) | `CorrectionDeadlineTests` (3) |

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: 5 clases nuevas (`CorrectionMachineTests`, `CorrectionShapeTests`, `CorrectionSequenceTests`, `EffectiveValueTests`, `CorrectionDeadlineTests`, 54 casos); 399 en total, todas verdes.
- `Jornada.ArchitectureTests` 221 sin cambios.
- Sin cambios de esquema ni de API: nada usa todavía este código.

### Cambios a docs propuestos

- **03 RN-160:** decir quién puede reemplazar la corrección abierta y cuándo aplica `CorrectionAlreadyOpen`; qué marcajes forman "la jornada" de la simulación y que se rechaza lo que la corrección empeora, no los errores que ya estaban; que una reasignación no cambia la secuencia; que una invalidación no se rechaza por la secuencia que deja.
- **03 RN-187:** decir si una solicitud `PendingApproval` se puede retirar, y escribir como filas el reemplazo por una propuesta nueva (abierta, y desde `Rejected` o `NoResponse` solo RH).
- **03 RN-162:** precisar `Disputed` cuando un valor resuelto por el empleador cambia después con el acuerdo del trabajador.
- **03 RN-163 / 07 API-Corrections:** fijar que `responseDueAt` es el final del último día natural en la zona del trabajador.
- **06 ENT-PunchCorrection:** que `CK_PunchCorrection_Shape` exija nulos los valores que el tipo no usa.
- **03 RN-169 / 06:** decir si el origen `Objection` reemplaza al origen RH de las correcciones de una objeción.

### Rollback

Revertir el PR. Es código puro sin esquema, endpoints ni consumidores.

## 2. Esquema (parte 19b)

| Qué | Dónde | Cómo |
|---|---|---|
| `time.PunchCorrection` | `TimeTracking/Persistence/PunchCorrection.cs`, `TimeTrackingDbContext.ConfigurePunchCorrection`, migración `PunchCorrections` | Las columnas y tipos de 06 §10.2. PK no agrupada en `Id`; agrupado único `(TenantId, EmployeeId, WorkdayDate, Id)`; `UQ_PunchCorrection_OpenPerPunch (TenantId, TargetPunchId)` filtrado por los estados abiertos (a lo más una abierta por marcaje, RN-160); `IX_PunchCorrection_PendingEmployeeDue (TenantId, ResponseDueAtUtc) INCLUDE (EmployeeId)` filtrado por `PendingEmployee` (`CorrectionDeadlineJob`); `RowVersion` para la concurrencia de las transiciones. Clase `ContentImmutable` (06 §5.1): la aplicación solo actualiza `Status`, `StatusChangedAtUtc`, `ResponseDueAtUtc`, `AppliedAtUtc` y `CreatedPunchId` (permiso por columna), nadie borra, y `TR_PunchCorrection_ContentImmutable` detiene incluso al dueño de la base. |
| `time.PunchCorrectionEvent` | `Persistence/PunchCorrectionEvent.cs`, `ConfigurePunchCorrectionEvent` | Las columnas de 06 con el bloque `[E]`. Agrupado único `(TenantId, CorrectionId, RecordedAtUtc, Id)`, que cubre el IX `(TenantId, CorrectionId)` de 06 y da la línea de tiempo en orden. Clase `AppendOnly`: `DENY UPDATE, DELETE` y el trigger `INSTEAD OF`. |
| Restricciones desde el dominio | `TimeTracking/Corrections/CorrectionVocabulary.cs` | Las CK se escriben desde 19a, no a mano: la forma de cada tipo desde `CorrectionShape.Uses`; los estados abiertos y aplicados desde `CorrectionStatuses`; los estados que alcanza cada origen, con una búsqueda sobre `CorrectionMachine.Transitions` desde `Start`; y las transiciones de los eventos, fila por fila de la tabla. Si la máquina cambia, la siguiente migración lo muestra. |
| Llaves foráneas | `ConfigurePunchCorrection`, `ConfigurePunchCorrectionEvent` | Las de la DDL de 06 (`TargetPunchId` → `Punch`, `ParentCorrectionId` → la misma tabla), y como en las otras tablas junto al marcaje: el motivo (`ReasonNoteId` → `PunchNote`, único), el marcaje que crea un `AddPunch` (`CreatedPunchId` → `Punch`, único), la corrección del evento y su nota (única). |
| RLS y aislamiento | `db/security/table-classes.json`, `TestDatabase`, `TenantIsolationTests` | Las dos tablas tienen `TenantId` y quedan bajo la política de RLS con el resto del esquema; la siembra de `AddPunchCompanionsAsync` agrega una propuesta de RH con su motivo y su primer evento, así que la prueba de aislamiento las recorre con los dos tenants. |

### Decisiones y `SUPUESTO:`

- **La base de datos exige la forma estricta de 19a.** `CK_PunchCorrection_Shape` pide los valores de cada tipo y nulos los que no usa (el `SUPUESTO` de §1; la DDL de 06 solo pide los que usa). El cambio a 06 ya está propuesto en §1.
- `SUPUESTO:` **`CK_PunchCorrection_OriginStatus`: una corrección solo toma los estados que su origen alcanza por RN-187.** Una solicitud del trabajador nunca espera al trabajador, nunca queda sin respuesta y nunca la resuelve el empleador; una propuesta del empleador nunca espera aprobación. 06 no tiene esta CK; se calcula desde la máquina de 19a, así que no agrega una regla nueva (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`CK_PunchCorrection_Objection`: las correcciones de origen `Objection`, y solo ellas, llevan `ObjectionCaseId`** (RN-169, D29). 06 tiene la columna sin decir cuándo es nula (`PREGUNTA ABIERTA`).
- **`CK_PunchCorrection_CreatedPunch`: solo un `AddPunch` aplicado tiene `CreatedPunchId`**, como dice la descripción de la columna en 06. `CK_PunchCorrection_Applied` es la de 06.
- `SUPUESTO:` **`ActorRole` guarda el papel de 19a con el que actuó la persona** (`Proposer`, `AffectedEmployee`, `Approver`, `Hr`, `System`); 06 solo da `vc(32)`. `CK_PunchCorrectionEvent_Transition` admite el primer evento de cada origen por `Proposer` (`Requested`, `Proposed` y las dos contrapropuestas) y cada fila de RN-187 con el papel de esa fila, más las filas `Supersede` de la máquina: el reemplazo de RN-160 del supuesto de §1 (`PendingEmployee → Withdrawn` por `Hr`, `PendingApproval → Withdrawn` por `Proposer` o `Hr`), que no están en RN-187 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El sistema solo actúa como `System` y sin usuario; cualquier otro papel es una persona con su `ActorUserId`** (`CK_PunchCorrectionEvent_Actor`). Así el único evento del sistema es `NoResponse` (D14): nadie más que una persona propone, acepta o resuelve, y nunca hay correcciones automáticas (`PREGUNTA ABIERTA`).
- **Un rechazo lleva su comentario y una resolución del empleador su justificación y su evidencia** (`CK_PunchCorrectionEvent_Note`, `CK_PunchCorrectionEvent_Evidence`): RN-187 pide comentario al rechazar y RN-164 justificación y evidencia obligatorias; 06 marca `EvidenceAttachmentId` obligatorio en `EmployerResolved`.
- `SUPUESTO:` **Sin llave foránea para `BatchId`, `ObjectionCaseId`, `EvidenceAttachmentId` ni `DeviceId`.** Sus tablas no existen todavía (`time.CorrectionBatch` de BLK-F2-012, el caso de objeción, `compl.Attachment` de BLK-F2-010, la decisión D2) o son de otro módulo. La migración que cree cada tabla agrega la suya (`PREGUNTA ABIERTA`).
- **Restricciones menores:** `StatusChangedAtUtc ≥ ProposedAtUtc`, `ReauthAtUtc ≤ RecordedAtUtc`, `LedgerSeq ≥ 1`, un `ReasonCode` no vacío y una corrección que no es su propio padre.
- **Lo que la base no puede ver queda en el dominio:** que el `FromStatus` de un evento sea el estado vigente de su corrección (una fila contra otra; lo cuida `RowVersion` en las partes 19c y 19d) que la persona tenga el papel con el que actúa, y si un evento `Withdrawn` es un retiro o un reemplazo: los dos se guardan con el mismo `EventType`, así que el supuesto de §1 de que una solicitud `PendingApproval` no se retira solo lo garantiza `CorrectionMachine.Decide` (MINOR de [#255](https://github.com/Eduard0corona/ChecadorDigital/pull/255)).
- EF agrega por convención los índices de las llaves foráneas que ningún índice cubre por la izquierda (`IX_PunchCorrection_TargetPunchId`, `IX_PunchCorrection_ParentCorrectionId`, `IX_PunchCorrectionEvent_CorrectionId`). El primero sirve para el historial de correcciones de un marcaje.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| SEC-005, TST-046 (contenido inmutable; eventos append-only para la aplicación y el dueño) | `PunchCorrectionSchemaTests.SEC_005_of_a_correction_only_its_projected_status_changes_and_its_events_are_append_only_for_the_application_and_the_owner` |
| RN-160 (forma de cada tipo, `d ± 1`, hora no futura, una abierta por marcaje, un motivo por corrección) | `PunchCorrectionSchemaTests.RN_160_the_table_takes_each_kind_with_exactly_its_values_and_refuses_any_other_shape`; `CorrectionVocabularyTests.RN_160_…` (2) |
| RN-187, RN-164, D14 (primer evento de cada origen, cada fila por su papel, comentario, justificación y evidencia, solo el sistema vence el plazo) | `PunchCorrectionSchemaTests.RN_187_the_events_take_each_first_event_and_each_transition_by_its_part_and_refuse_any_other`; `CorrectionVocabularyTests.RN_187_…` (2), `RN_164_…` (3 casos) |
| SEC-002, TST-048, TST-049 (aislamiento por tenant de las dos tablas) | `TenantIsolationTests.SEC_002_…` (lista y siembra); `PunchCorrectionSchemaTests.SEC_002_a_correction_or_an_event_of_another_tenant_fails_with_error_33504_and_is_not_seen_by_it`; `RlsCoverageTests.SEC_002_…` |

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: `CorrectionVocabularyTests` (7 casos); 401 en total, todas verdes.
- `Jornada.IntegrationTests` en local con SQL Server 2022: `PunchCorrectionSchemaTests` (4), `TenantIsolationTests`, `RlsCoverageTests`, `DatabasePermissionsTests`, `AppendOnlyTests`, `PunchSchemaTests`, `PunchStatusChangeSchemaTests` y `RiskSignalSchemaTests` en verde; la suite completa, en CI.
- `Jornada.ArchitectureTests` 221 sin cambios.

### Cambios a docs propuestos

- **06 ENT-PunchCorrection:** agregar `CK_PunchCorrection_OriginStatus`, `CK_PunchCorrection_Objection` y `CK_PunchCorrection_CreatedPunch` a la DDL de §10.2, y las llaves de `ReasonNoteId` y `CreatedPunchId`.
- **06 ENT-PunchCorrectionEvent:** listar los valores de `ActorRole` y escribir la CK de transiciones (primer evento por el proponente; cada fila de RN-187 por su papel) y la del actor del sistema.

### Rollback

Revertir el PR. La migración solo crea las dos tablas, sin datos ni consumidores; su `Down` las borra.

## 3. Proponer y simular (parte 19c)

La parte 19c va en dos PR: **19c-1** (este apartado) trae las políticas `Correction`, el alcance "si política" del jefe y `POST /corrections/simulate`; **19c-2** trae `POST /corrections` del empleador con el motivo, `ContentSha256`, la entrada `CorrectionProposed`, el primer evento, la propuesta que toma el lugar de la abierta, `PunchView.OpenCorrectionId` y `CorrectionProposedV1`, sobre las mismas lecturas.

| Qué | Dónde | Cómo |
|---|---|---|
| Políticas `Correction` | `Organization.Contracts/CorrectionPolicies.cs`, `IOrganizationQueries.GetCorrectionPoliciesAsync`, `Organization/Policies/CorrectionPolicyValues.cs` | Los seis valores de 03 §12.3 (`manager_can_propose`, `employee_response_days`, `reminders_days_before`, `employee_request_window_days`, `employee_request_approver`, `reauth_on_accept`), cada uno del nivel más específico donde está el trabajador en la fecha de la jornada (RN-220, RN-222), o su defecto; nulo si ese día no tiene adscripción. Mismo patrón que `WorkdayPolicyValues`. |
| Alcance con condición | `IScopeResolver.ResolveConditionalAsync`, `EffectivePermissions` (`PermissionAuthorization.cs`) | `ResolveAsync` sigue leyendo solo las concesiones sin condición, así que una con condición falla cerrada donde nadie pregunta por ella. `ResolveConditionalAsync(usuario, permiso, condición)` devuelve el alcance de las concesiones de esa condición, y quien la pide comprueba la condición por cada trabajador. Para `Correction.Propose` es `Mgr(Team, CompanyPolicy)` de la matriz (RN-161: "si `P.Correction.manager_can_propose`, sobre su equipo"). |
| Origen de quien propone | `TimeTracking/Corrections/CorrectionReach.cs` (`ProposerScope.OriginAsync`) | `Hr` si el alcance sin condición incluye al trabajador; `Manager` si lo incluye el equipo y `manager_can_propose` del trabajador es verdadera en la fecha de la jornada; si no, el trabajador no está al alcance (404, 07 §2.3). |
| Lectura del cuerpo | `Corrections/CorrectionProposals.cs` | Cada campo por su nombre (uuid, fecha `uuuu-MM-dd`, tipos por su nombre y nunca por su número, hora RFC 3339 en UTC), miembros desconocidos rechazados, y luego la forma de RN-160 de `CorrectionShape.Check`. Los errores se juntan en un 400 `ValidationFailed` sin repetir el valor. |
| Lo que la corrección lee | `Corrections/CorrectionWindow.cs` | El origen; el marcaje canónico de ese trabajador con su valor y estado vigentes (`PunchView`), o 404; un marcaje invalidado da 409 `InvalidStateTransition`; la zona de referencia; que la corrección toque su jornada y cambie algo; `open_workday_max_hours` de la jornada (`GetWorkdayPoliciesAsync`); y los marcajes vigentes alrededor, sin los invalidados. `POST /corrections` (19c-2) usa la misma lectura. |
| Simulación | `Corrections/SimulateCorrection.cs`, `Corrections/CorrectionEndpoints.cs` | `POST /api/v1/corrections/simulate` (`Corrections_Simulate`, `Correction.Propose`, x-roles MGR, HR, ADM) reproduce la secuencia con `CorrectionSequence.Simulate` y responde `200 {valid, sequence[]}`. Cada marcaje lleva `punchId` (nulo el que agregaría un `AddPunch`), `punchType`, `occurredAt`, `verdict` (`InSequence`, `MissingClockIn`, `OutOfSequence`), `proposed` y `offending`. No guarda, no publica, no toca la cadena y no pide `Idempotency-Key`. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`manager_can_propose` se lee en la fecha de la jornada que se corrige**, como cualquier parámetro de una jornada (RN-222), y no en la fecha de hoy. Si la política cambió después, el jefe puede proponer sobre las jornadas que la tenían activa y ya no sobre las posteriores (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El administrador del tenant propone con origen `Hr`.** 06 no tiene un origen de administrador, y el administrador tiene `Correction.Propose` con su alcance, igual que RH (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una corrección es de una sola jornada.** El marcaje que corrige y la hora que propone caen, en la zona de referencia, en la fecha de la jornada, el día anterior o el siguiente. RN-004 lleva a la jornada anterior una salida después de la medianoche y a la siguiente una entrada temprana. Lo que caiga más lejos es de otra jornada: 400 en el campo que queda fuera (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una corrección que no cambia nada se rechaza** (400): un `ChangeTime` a la hora vigente o un `ChangeType` al tipo vigente. El trabajador aceptaría un cambio que no lo es (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Los marcajes que se simulan son los vigentes del trabajador desde `open_workday_max_hours` antes del primer instante que toca la corrección hasta el doble después del último.** Una jornada que empezó antes vence antes de ese instante (RN-005), así que la jornada queda completa. Después de él están los marcajes que un cambio de tipo o de hora puede sacar de secuencia (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La zona de un `AddPunch` es la del centro de trabajo del trabajador a la hora propuesta** (`GetPunchContextAsync`, la misma que habría tomado un marcaje a esa hora). Sin relación laboral vigente a esa hora no hay marcaje que agregar: 400 en `proposed.occurredAt` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El cuerpo de la simulación es el cambio, sin motivo ni caso de objeción**, y su respuesta es `{valid, sequence[]}`. 07 solo dice "valida la secuencia resultante sin guardar" y no da el cuerpo ni la respuesta. Un motivo enviado se rechaza como miembro desconocido, para que nadie crea que quedó guardado (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Por ahora solo simula el empleador** (jefe, RH, administrador). 07 pone también EMP en la fila de `/corrections/simulate`, pero la matriz de permisos da `Correction.Propose` a MGR, HR y ADM. La simulación del trabajador llega con su solicitud (19h, `PA-019-1`), con la ventana de RN-166 (`PREGUNTA ABIERTA`).
- **Un marcaje invalidado no se corrige** (409 `InvalidStateTransition`): RN-180 dice que en su lugar se propone un `AddPunch`.
- **Cualquier id fuera del alcance responde 404**, sea el trabajador, el marcaje de otro trabajador o un marcaje que no existe (07 §2.3, SEC-003).
- **Nadie propone sobre su propio registro desde la ruta del empleador.** Lo rechaza `POST /corrections` (19c-2), porque quien propone no puede aceptar su propia propuesta (§1). La simulación no guarda nada y no lo revisa.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-160, TST-068 (la parte I en la simulación: `AddPunch(ClockOut 08:30)` tras `ClockIn` 09:00 no se admite; la secuencia de cada tipo; nada se guarda) | `CorrectionSimulationTests.RN_160_HR_sees_the_sequence_each_correction_would_leave_and_an_exit_at_08_30_before_the_entry_at_09_00_is_not_admitted_and_nothing_is_saved` |
| RN-160, RN-180, 07 §1.3, §2.3 (forma, jornada, cambio que no cambia nada, ids fuera de alcance, marcaje invalidado) | `CorrectionSimulationTests.A_correction_is_refused_for_its_form_its_workday_a_change_that_changes_nothing_a_worker_or_punch_out_of_reach_and_an_invalidated_punch` |
| RN-161, RN-222 (el jefe propone a su equipo solo mientras la política del trabajador en la fecha de la jornada lo permite) | `CorrectionSimulationTests.RN_161_the_direct_manager_simulates_a_correction_of_their_team_only_while_the_policy_of_the_worker_lets_them_propose`; `ScopeAuthorizationTests.A_grant_with_a_condition_reaches_only_through_the_resolution_of_that_condition_and_never_through_the_plain_one` |
| RN-220, RN-222 (políticas `Correction` del nivel más específico en la fecha de la jornada) | `StructureEndpointsTests.The_correction_policies_of_a_workday_come_from_the_most_specific_level_on_its_date_and_a_worker_not_placed_on_it_has_none` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | `Tst050Tests` (fixture `Corrections_Simulate`; lista de SEC-003) |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022: `CorrectionSimulationTests` (3), `Tst050Tests` (3), la prueba de políticas `Correction` y `ScopeAuthorizationTests` en verde; la suite completa, en CI.
- `Jornada.Api.Tests` 205, `Jornada.Application.Tests` 82, `Jornada.ArchitectureTests` 221, `Jornada.Modules.Attendance.Tests` 324, `Jornada.Modules.Organization.Tests` 529, `Jornada.Modules.TimeTracking.Tests` 406, `Jornada.SharedKernel.Tests` 414 y `Jornada.Repo.Tests` 42, todas verdes.

### Cambios a docs propuestos

- **07 API-Corrections:** el cuerpo de `POST /corrections/simulate` (el de `POST /corrections` sin `reasonCode`, `reasonText` ni `objectionCaseId`) y su respuesta `200 {valid, sequence[{punchId, punchType, occurredAt, verdict, proposed, offending}]}`, con 404 por id fuera de alcance y 409 `InvalidStateTransition` por marcaje invalidado. Alinear sus roles con la matriz (MGR, HR, ADM) o agregar EMP a `Correction.Propose` con la ventana de RN-166.
- **05 §3.4:** agregar `GetCorrectionPoliciesAsync(employeeId, workdayDate)` a `IOrganizationQueries`.
- **03 RN-161:** decir que `manager_can_propose` es la del trabajador en la fecha de la jornada, y que el administrador propone con origen `Hr`.

### Rollback

Revertir el PR. No hay esquema ni datos nuevos: el endpoint solo lee, y la nueva consulta de `IOrganizationQueries` y la resolución con condición solo las usa este endpoint.

# BLK-F1-019 — Correcciones: dominio y API (TimeTracking)

> **Estado (7-dic-2026):** completo. Parte 19a (núcleo puro, §1) fusionada ([#254](https://github.com/Eduard0corona/ChecadorDigital/pull/254)); parte 19b (esquema, §2) fusionada ([#255](https://github.com/Eduard0corona/ChecadorDigital/pull/255)); parte 19c-1 (políticas, alcance y simulación, §3) fusionada ([#256](https://github.com/Eduard0corona/ChecadorDigital/pull/256)); parte 19c-2 (proponer, §4) fusionada ([#257](https://github.com/Eduard0corona/ChecadorDigital/pull/257)); parte 19d (rechazar y retirar, §5) fusionada ([#258](https://github.com/Eduard0corona/ChecadorDigital/pull/258)); parte 19e-1 (aceptar y aplicar un cambio de hora, de tipo o una invalidación, §6) fusionada ([#259](https://github.com/Eduard0corona/ChecadorDigital/pull/259)); parte 19e-2 (el marcaje de un `AddPunch` aceptado, §7) fusionada ([#260](https://github.com/Eduard0corona/ChecadorDigital/pull/260)); parte 19e-3 (aceptar `ReassignWorkdayDate` y que el cálculo siga la fecha asignada, §8) fusionada ([#261](https://github.com/Eduard0corona/ChecadorDigital/pull/261)); parte 19f-1 (recordatorios y `NoResponse` al vencer, §9) fusionada ([#262](https://github.com/Eduard0corona/ChecadorDigital/pull/262)); parte 19f-2 (el atajo `request-invalidation` de la bandeja, §10) fusionada ([#263](https://github.com/Eduard0corona/ChecadorDigital/pull/263)); parte 19i-1 (el detalle de una corrección, §11) fusionada ([#264](https://github.com/Eduard0corona/ChecadorDigital/pull/264)); parte 19i-2 (las listas de correcciones, §12) fusionada ([#265](https://github.com/Eduard0corona/ChecadorDigital/pull/265)); parte 19g (la resolución por el empleador con evidencia en texto, §13) fusionada ([#268](https://github.com/Eduard0corona/ChecadorDigital/pull/268)); parte 19h-1 (el puerto de aprobaciones y la bandeja, §14.1) fusionada ([#269](https://github.com/Eduard0corona/ChecadorDigital/pull/269)); parte 19h-2 (la solicitud del trabajador, §14.2) fusionada ([#270](https://github.com/Eduard0corona/ChecadorDigital/pull/270)); parte 19h-3a (la decisión de un paso, §14.3) fusionada ([#271](https://github.com/Eduard0corona/ChecadorDigital/pull/271)); parte 19h-3b (aplicar la decisión, §14.4) fusionada ([#272](https://github.com/Eduard0corona/ChecadorDigital/pull/272)); parte 19h-4 (la contrapropuesta del trabajador, §14.5) fusionada ([#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273)); parte 19j (el cierre, §15) fusionada ([#275](https://github.com/Eduard0corona/ChecadorDigital/pull/275)).
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** como los bloques anteriores de F1, este empieza sin BLK-F1-011 a BLK-F1-015 (canal móvil, sincronización offline y notificaciones). Lo que necesita la entrega de la notificación (RN-163) o el dispositivo del trabajador lleva su `SUPUESTO:` visible en el PR de su parte.
>
> El bloque (10 BLK-F1-019) corrige sin borrar (P-1, D14): una corrección propone un valor, el trabajador lo acepta o lo rechaza, y el valor vigente es el original más las correcciones aceptadas o resueltas por el empleador (RN-162). Ya existen la máquina de estados del marcaje con `InvalidatedByCorrection` (RN-180), el canal `Correction` de `PunchRecordedV1`, las políticas `Correction.*` (`PolicyCatalog`), los permisos `CorrectionView`, `CorrectionRespondOwn`, `CorrectionPropose`, `CorrectionResolve` y `ApprovalDecide`, la reautenticación (`x-reauth`), `time.PunchNote` con su tipo `CorrectionReason`, y la vista `time.PunchView` con `IsCorrected`, `IsDisputed` y `OpenCorrectionId`. Se entrega en partes, cada una en su PR:
>
> 1. **19a — núcleo puro** (§1): tipos, estados y orígenes; la forma de una propuesta (RN-160); la máquina de RN-187; la simulación de la secuencia (RN-160); el valor vigente y sus banderas (RN-162); el plazo de respuesta (RN-163). Sin esquema ni endpoints.
> 2. **19b — esquema:** `time.PunchCorrection` (contenido inmutable por columna, estado proyectado) y `time.PunchCorrectionEvent` (append-only), con sus restricciones escritas desde el dominio, RLS y clases de tabla.
> 3. **19c — proponer y simular**, en dos PR (§3). **19c-1:** las políticas `Correction`, el alcance "si política" del jefe y `POST /corrections/simulate`. **19c-2:** `POST /corrections` del empleador (jefe si `manager_can_propose`, RH en su alcance → `PendingEmployee`), que rechaza con `ConflictOfInterest` la propuesta sobre el propio registro (RN-201 (1), §1); la propuesta que toma el lugar de la abierta (RN-160); el motivo en `time.PunchNote`; `ContentSha256`; la entrada `CorrectionProposed`; `PunchView.OpenCorrectionId`; `CorrectionProposedV1`.
> 4. **19d — responder** (§5): `reject` con su comentario y `withdraw`, con la entrada `CorrectionResponded`. La aceptación pasa a 19e junto con la aplicación, porque `CK_PunchCorrection_Applied` pide `AppliedAtUtc` en una fila `Accepted`. La contrapropuesta del rechazo pasa a 19h (`PA-019-1`).
> 5. **19e — aceptar y aplicar**, en tres PR: `accept` (con `contentSha256`, evidencia y reautenticación si `reauth_on_accept`) y, al pasar a `Accepted` o `EmployerResolved`: valores vigentes en `PunchView`, el marcaje de canal `Correction` de un `AddPunch`, el cambio `InvalidatedByCorrection` de un `InvalidatePunch`, la fecha de un `ReassignWorkdayDate`, las banderas y el recálculo de la jornada (RN-165). **19e-1** (§6): `accept` con `ChangeTime`, `ChangeType` e `InvalidatePunch`. **19e-2** (§7): el marcaje que crea un `AddPunch`. **19e-3** (§8): el cálculo sigue la fecha de jornada de `PunchView` y se acepta `ReassignWorkdayDate`.
> 6. **19f — plazos:** `CorrectionDeadlineJob` (recordatorios −3/−1 y `NoResponse`, D14) y el atajo `POST /punches/{id}/request-invalidation` de la bandeja (RN-170). En dos PR: **19f-1** (§9) el job y **19f-2** (§10) el atajo de la bandeja.
> 7. **19g — resolución por el empleador** (§13): `POST /corrections/{id}/resolve` (RN-164, `CorrectionResolved`, indicador `CorrectionWithoutConsent`), con la evidencia en texto que decidió el dueño (`PA-019-2` = b).
> 8. **19h — solicitud del trabajador:** origen `Employee` → `PendingApproval` con la ventana de RN-166 y su aprobación sin cambios o con cambios (RN-161), y la contrapropuesta de un rechazo (RN-187), que crea esa solicitud ligada. Con la rebanada mínima del puerto de aprobaciones que decidió el dueño (`PA-019-1` = a). En cuatro PR (§14): **19h-1** el puerto, el esquema `req` y la bandeja; **19h-2** la solicitud; **19h-3** la decisión; **19h-4** la contrapropuesta del trabajador.
> 9. **19i — lecturas**, en dos PR. **19i-1:** `GET /corrections/{id}` con registrado contra propuesto, plazo y línea de tiempo (RF-COR-007, §11). **19i-2:** las listas `GET /corrections` (UX-072) y `GET /me/corrections` (UX-023) (§12).
> 10. **19j — cierre:** TST-026 (sin exportación), TST-027, TST-067, TST-068 e INV-05 de punta a punta, y la revisión de la trazabilidad.
>
> Fuera del bloque (10): correcciones masivas (BLK-F2-012; `BatchId` queda nulo), periodos cerrados (BLK-F3-001; `IsExtemporaneous` queda en falso) y rutas multinivel (BLK-F2-004).
>
> **Decisiones del dueño (7-dic-2026), antes de 19g y 19h:** `PA-019-1` = (a) "Rebanada del puerto", para 19h; `PA-019-2` = (b) "Evidencia en texto", para 19g (§13). Las opciones que se le presentaron:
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
| RN-220, RN-222 (políticas `Correction` del nivel más específico en la fecha de la jornada) | `StructureEndpointsCorrectionPoliciesTests.The_correction_policies_of_a_workday_come_from_the_most_specific_level_on_its_date_and_a_worker_not_placed_on_it_has_none` |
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

## 4. Proponer (parte 19c-2)

`POST /corrections` del empleador sobre las lecturas de 19c-1: la propuesta queda en `PendingEmployee` y espera al trabajador. Nada cambia el marcaje (P-1) ni el valor vigente (RN-165) hasta que se aplique (19e).

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Corrections/CorrectionEndpoints.cs` | `POST /api/v1/corrections` (`Corrections_Create`, `Correction.Propose`, x-roles MGR, HR, ADM, `Idempotency-Key` obligatoria) responde `201` con `Location` y `{correctionId, status, responseDueAt, contentSha256, proposedLocal}`. `proposedLocal.referenceTime` es la hora propuesta en la zona de referencia de la jornada (nula si la corrección no propone hora). |
| Cuerpo y motivo | `Corrections/ProposeCorrection.cs` (`CorrectionProposalRequest`, `ProposeCorrectionValidator`), `Domain/Corrections/CorrectionReason.cs` | El cambio se lee como en la simulación. Además pide `reasonCode` del catálogo, por su nombre exacto (un número se rechaza), y `reasonText` no vacío, de hasta 1,000 unidades UTF-16 y con UTF-8. Los errores se juntan en un 400 sin repetir el valor. |
| Orden de la transacción | `ProposeCorrectionHandler` | El candado de la secuencia del trabajador (`PunchLocks.Worker`). Las lecturas de `CorrectionWindow`. La simulación de RN-160: si deja la jornada fuera de secuencia, 422 `CorrectionInvalidSequence`. Las políticas `Correction` del día. Las correcciones del marcaje que reemplaza. El motivo en `time.PunchNote` (tipo `CorrectionReason`, con sal y compromiso). La entrada `CorrectionProposed`. La corrección, su primer evento `Proposed` y `PunchView.OpenCorrectionId`. Los eventos de integración. La bitácora, al final. |
| Contenido sellado | `Corrections/CorrectionLedger.cs` (`Content`, `ProposedBody`, `RespondedBody`) | `ContentSha256` es SHA-256 sobre JCS del contenido de la corrección, versión `v: 1`: id, trabajador, jornada, tipo, marcaje, valores propuestos, motivo de catálogo, compromiso del texto, origen, autor y corrección que reemplaza. La fila, su primer evento y la entrada llevan el mismo hash. El cuerpo de `CorrectionProposed` es el de 06 §5.3 con el compromiso del motivo, nunca su texto. |
| Reemplazo (RN-160) | `ProposeCorrectionHandler.WithdrawAsync` | Las correcciones del marcaje en `PendingEmployee`, `PendingApproval`, `Rejected` o `NoResponse` pasan a `Withdrawn` cuando `CorrectionMachine.Decide(…, Supersede, …)` lo permite: quien la propuso la reemplaza mientras está abierta, y RH reemplaza cualquiera. Cada una recibe su evento `Withdrawn` con el papel de su fila y el contenido que se reemplazó, su entrada `CorrectionResponded` y `CorrectionRespondedV1`. Se guardan antes de la nueva, porque `UQ_PunchCorrection_OpenPerPunch` sigue ocupado mientras la anterior esté abierta. Si la máquina no lo permite, 409 `CorrectionAlreadyOpen`. |
| Plazo (RN-163) | `CorrectionDeadline.ResponseDue` | El fin del día `employee_response_days` (5 por defecto) en la zona de referencia de la jornada, contado desde la propuesta. Ejemplo: una propuesta del 15-ene a las 20:00 en Ciudad de México vence el `2027-01-21T05:59:59.999Z`, igual que el ejemplo de 07. |
| Eventos | `TimeTracking.Contracts/IntegrationEvents/CorrectionEvents.cs` | `CorrectionProposedV1(correctionId, employeeId, workdayDate, status)` y `CorrectionRespondedV1(…)`, con `CorrectionStatusCode` (07 §5.2). Solo llevan ids, un día y una enumeración (05 §3.5). |
| Bitácora | `IAuditTrail` | `CorrectionProposed` (alcance `employeeId`, `targetPunchId`, `kind`; cambio `Status: null → PendingEmployee`) y un `CorrectionWithdrawn` por cada corrección reemplazada (alcance `supersededBy`). Nunca el motivo. |

Arreglos de paso, encontrados por las pruebas de esta parte:

- **El modelo de EF declara `TR_PunchCorrection_ContentImmutable`** (`TimeTrackingDbContext`, y el snapshot sin migración nueva, porque EF no crea triggers). Sin esa declaración EF usa `OUTPUT` sin `INTO` al cambiar el estado, y SQL Server lo rechaza (error 334) por el trigger de contenido inmutable de 19b. Es el mismo patrón que `PolicyValue` y `WorkScheduleVersion`.
- **El hash canónico de `Idempotency-Key` ya no da 500 con un sustituto suelto.** `JsonDocument` acepta el escape `\uD83D`, pero `WriteTo` lo rechaza con `InvalidOperationException`. Ahora ese cuerpo se hashea tal como llegó, y el enlace del endpoint lo rechaza con 400, igual que en el MINOR de [#163](https://github.com/Eduard0corona/ChecadorDigital/pull/163) para el marcaje.
- **Una reasignación a la jornada donde el marcaje ya está se rechaza** (MINOR de [#256](https://github.com/Eduard0corona/ChecadorDigital/pull/256)). `CorrectionWindow` lee `PunchView.WorkdayDate` y, cuando el cálculo ya la asignó, responde 400 en `proposed.workdayDate` a una `ReassignWorkdayDate` hacia esa misma fecha, igual que con la hora o el tipo vigentes. Mientras el cálculo no la asigna (columna nula), la reasignación se juzga solo por su forma y su ventana.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Nadie propone desde la ruta del empleador una corrección de su propio registro** (403 `ConflictOfInterest`, RN-201 (1)). RH o un jefe que olvidó su propia salida la solicitan como trabajador (19h), y la aprueba otra persona. Si no, la misma persona propondría y aceptaría (RN-161) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Qué se reemplaza.** La nueva propuesta reemplaza las correcciones abiertas del marcaje y las `Rejected` o `NoResponse`, que siguen esperando a RH (RN-164: retirar, proponer de nuevo o resolver). RN-187 da "nueva propuesta" desde esos dos estados solo a RH. Un jefe que encuentra una recibe `CorrectionAlreadyOpen`, igual que ante una abierta que no es suya. La nueva queda ligada a la última que reemplazó (`ParentCorrectionId`) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El plazo de respuesta cuenta desde la propuesta.** RN-163 lo cuenta desde la entrega de la notificación, que llega con BLK-F1-021 y puede moverlo. La columna es una proyección (06 §5.2). Mientras tanto, el aviso en la app cuenta como la entrega (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El primer evento y la entrada `CorrectionResponded` de un reemplazo no llevan dispositivo ni dirección** (`DeviceId` e `IpCommitment` nulos). RN-161 los pide como evidencia de una aceptación (19d). La web no tiene dispositivo, y el compromiso de una dirección necesita una sal que el evento no tiene dónde guardar. La persona actúa en su propio nombre (`OnBehalfOfUserId` nulo), porque las delegaciones llegan con su bloque. La evidencia opcional de RF-COR-002 es un adjunto, que llega con BLK-F2-010 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El cuerpo todavía no acepta el `objectionCaseId` de 07.** Los casos de objeción al resumen semanal (RN-169, D29) llegan con BLK-F2-005, y no se publica un id que todavía no puede existir. Mientras tanto, el cuerpo lo rechaza como cualquier miembro desconocido. Se agrega entonces como campo opcional, sin romper a ningún cliente (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El catálogo de motivos es el de UX-022** (`ForgotToPunch`, `NoSignal`, `AppFailure`, `KioskFailure`, `Other`), con el nombre del ejemplo de 07 para el primero. Es el mismo para las propuestas del empleador y las solicitudes del trabajador, y el tenant no lo cambia. El paquete normativo no da un catálogo (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El contenido sellado es la corrección misma** (su id, trabajador, jornada, tipo, marcaje, valores propuestos, motivo y compromiso, origen y autor), no el valor vigente del marcaje. El id del marcaje nombra el original, que nunca cambia (P-1). El id de la corrección liga una aceptación a esta propuesta y no a otra con los mismos valores. El texto del motivo entra por su compromiso con sal, así que el hash prueba el texto sin dejar que se adivine una vez suprimida la nota (`PREGUNTA ABIERTA`).
- **RF-COR-002 no se registra en `x-rf`.** Su CA1 pide la notificación (BLK-F1-021) y su CA2, la interfaz. TST-090 registra un RF solo cuando todos sus CA tienen prueba.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-161, RN-163, RN-160 (motivo), 06 §5.3, 05 §3.5, 08 §4.7 (RH propone una salida: fila, nota con compromiso, `ContentSha256` recalculado, primer evento, cadena verificada sin el texto, `CorrectionProposedV1`, bitácora sin el motivo, misma clave → misma respuesta) | `CorrectionProposalTests.RN_161_HR_proposes_an_exit_that_waits_for_the_worker_with_its_reason_apart_its_content_sealed_and_its_commitment_in_the_chain` |
| RN-160, RN-187 (reemplazo por quien propuso y por RH, `ParentCorrectionId`, `OpenCorrectionId`, `CorrectionResponded` en la cadena, `CorrectionRespondedV1`, `CorrectionWithdrawn`; el jefe no reemplaza la de RH ni una `Rejected`; 422 por secuencia inválida sin guardar nada) | `CorrectionProposalTests.RN_160_a_new_proposal_replaces_the_open_one_of_its_proposer_or_any_one_from_HR_and_one_that_breaks_the_sequence_is_refused` |
| RN-160, RN-201 (1), 07 §1.4 (sin motivo o con uno fuera de catálogo, texto vacío o largo, sustituto suelto, sin clave → 428, propio registro → 403, `objectionCaseId` → 400, trabajador → 403) | `CorrectionProposalTests.A_proposal_is_refused_without_its_reason_or_its_key_on_the_own_record_with_an_objection_case_and_to_a_worker`; `ProposeCorrectionValidatorTests` |
| 07 §1.4 (un cuerpo con un sustituto suelto no da 500) | `IdempotencyKeyTests.A_json_body_with_a_lone_surrogate_is_hashed_as_it_came_and_refused_by_the_binding_never_a_500` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | `Tst050Tests` (fixture `Corrections_Create`; lista de SEC-003) |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022: `CorrectionProposalTests` (3), `Tst050Tests` (3), `CorrectionSimulationTests` (3), `PunchCorrectionSchemaTests` y `MigrationsModelTests` en verde. La suite completa corre en CI.
- `Jornada.Modules.TimeTracking.Tests`: `ProposeCorrectionValidatorTests` (14). `Jornada.Api.Tests`: `IdempotencyKeyTests` (19).

### Cambios a docs propuestos

- **07 API-Corrections:** la respuesta `201` de `POST /corrections` con `proposedLocal.referenceTime` nulo cuando no se propone hora; `objectionCaseId` solo cuando existan los casos de BLK-F2-005; 403 `ConflictOfInterest` sobre el propio registro; el catálogo de `reasonCode`.
- **06 §5.3:** el contenido canónico de `ContentSha256` (lista de miembros, `v: 1`) y que `CorrectionResponded` de un reemplazo lleva `event: Withdrawn` con el papel `Proposer` o `Hr`.
- **03 RN-160 y RN-187:** decir que una propuesta nueva de RH reemplaza también una `Rejected` o `NoResponse`, y que la nueva apunta a la que reemplazó.

### Rollback

Revertir el PR. No hay migración nueva: la declaración del trigger solo cambia cómo EF escribe. Las filas que se hayan creado son append-only y quedan como historia. Una corrección `PendingEmployee` sin endpoint para responderla no cambia ningún valor vigente.

## 5. Rechazar y retirar (parte 19d)

Las dos respuestas que no cambian el valor vigente (RN-165): el trabajador rechaza la propuesta con un comentario, y quien la propuso, o RH, la retira. Ninguna toca el marcaje (P-1). Las dos dejan el marcaje libre para otra corrección (RN-160).

| Qué | Dónde | Cómo |
|---|---|---|
| Rechazar | `Corrections/CorrectionEndpoints.cs`, `Corrections/AnswerCorrection.cs` (`RejectCorrectionHandler`) | `POST /api/v1/corrections/{correctionId}/reject` (`Corrections_Reject`, `Correction.RespondOwn`, x-roles EMP, `Idempotency-Key` obligatoria). El cuerpo es `{comment}`: obligatorio, de hasta 1,000 unidades UTF-16 y con UTF-8 válido. Responde `200` con `{correctionId, eventId, fromStatus, status, recordedAt}`. |
| Retirar | `WithdrawCorrectionHandler` | `POST /api/v1/corrections/{correctionId}/withdraw` (`Corrections_Withdraw`, `Correction.Propose`, x-roles MGR, HR, ADM, `Idempotency-Key` obligatoria), sin cuerpo y con la misma respuesta. El papel sale de la persona: `Proposer` si la propuso, `Hr` si su alcance sin condición (RH, administrador) incluye al trabajador. `CorrectionMachine.Decide(…, Withdraw, …)` decide con el estado guardado. |
| Orden de la transacción | `CorrectionAnswers` | El candado de la secuencia del trabajador (`PunchLocks.Worker`). La corrección, leída de nuevo con seguimiento. La decisión de la máquina. En un rechazo, el comentario en `time.PunchNote` (tipo `CorrectionResponse`, con sal y compromiso). La entrada `CorrectionResponded`, con el compromiso del comentario y nunca su texto (`noteCommitment` nulo en un retiro). El evento `Rejected` o `Withdrawn` con su `LedgerSeq`. El estado nuevo de la fila. `PunchView.OpenCorrectionId` vacío si apuntaba a esta corrección. Después, `CorrectionRespondedV1` y la bitácora. |
| Respuestas de error | `CorrectionAnswers.Refused`, `NotFound` | 404 a quien no la ve. 403 `Forbidden` a quien la ve pero no le toca ese paso. 403 `ConflictOfInterest` a quien decidiría sobre su propio registro. 409 `InvalidStateTransition` desde un estado sin ese paso, y a un rechazo fuera de plazo. 428 sin clave. |
| Bitácora | `IAuditTrail` | `CorrectionRejected` y `CorrectionWithdrawn` con el cambio `Status: <de> → <a>`. Nunca el comentario. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El trabajador ve solo sus propias correcciones.** La de otro trabajador, o una que no existe, da 404 y nunca 403 (07 §2.3), así que la respuesta no dice que existe (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El plazo para responder termina en `ResponseDueAtUtc`, aunque `CorrectionDeadlineJob` (19f) todavía no haya marcado `NoResponse`.** RN-163 dice que al vencer la corrección queda en `NoResponse`, así que un rechazo tardío da 409 `InvalidStateTransition`, como cualquier estado sin respuesta del trabajador en RN-187 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El cuerpo del rechazo lleva solo el comentario, en el campo `comment`.** 07 no nombra el campo. La contrapropuesta de RN-187 crea una solicitud `PendingApproval` ligada, que necesita a su aprobador (`PA-019-1`, 19h). Hasta entonces el cuerpo la rechaza con 400, como cualquier miembro desconocido. El trabajador podrá pedir otro valor con su propia solicitud cuando exista esa parte (`PREGUNTA ABIERTA`). 19h-4 agrega `counterProposal` (§14.5).
- `SUPUESTO:` **El evento del rechazo no lleva dispositivo ni dirección** (`DeviceId` e `IpCommitment` nulos), igual que los eventos de 19c-2. RN-161 los pide como evidencia de una aceptación (19e). En un rechazo, la evidencia es el comentario, la persona y la hora confiable (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Ven una corrección para retirarla quien la propuso y RH con el trabajador en su alcance sin condición.** Para cualquier otra persona da 404, así que un jefe que no la propuso no sabe que existe. Quien la ve, pero no puede retirarla desde ese estado, recibe 403 `Forbidden`. RN-187 deja retirar `PendingEmployee` a quien la propuso, y `Rejected` o `NoResponse` solo a RH (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Un retiro sigue el estado guardado.** Quien la propuso todavía puede retirar una propuesta `PendingEmployee` vencida que el job de 19f no ha marcado como `NoResponse`. El retiro no cambia ningún valor y deja el mismo `Withdrawn` que RH elegiría desde `NoResponse` (RN-164) (`PREGUNTA ABIERTA`).
- **La aceptación pasa a 19e.** `CK_PunchCorrection_Applied` (19b) pide `AppliedAtUtc` en una fila `Accepted`, así que aceptar y aplicar van en la misma transacción. Así no queda una aceptación sin efecto ni una restricción relajada.
- **El caso del sustituto suelto en el comentario se prueba en el validador.** Por HTTP, el cliente de pruebas ya lo reemplaza al serializar el cuerpo.
- **El empleador de cada respuesta es el de la propuesta encadenada** (MAJOR de la revisión de [#258](https://github.com/Eduard0corona/ChecadorDigital/pull/258)). `CorrectionAnswers.EmployerAsync` lee el empleador de la entrada `CorrectionProposed` del primer evento (`IIntegrityLedger.GetFactAsync`, que ahora devuelve `EmployerId`), y nunca lo vuelve a derivar de Organization. Así, una baja o un cambio de patrón con fecha hacia atrás no deja sin empleador a un `AddPunch` (antes, 500) ni manda la respuesta a la raíz diaria de otro empleador (05 §5.4).
- **La descripción de `Corrections_Create` ya no promete un 404 para un caso de objeción** (MINOR de [#257](https://github.com/Eduard0corona/ChecadorDigital/pull/257)). Dice que el cuerpo todavía no acepta `objectionCaseId` y responde 400, como el supuesto 5 de §4.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-187, RN-160, RN-165, 06 §5.3, 05 §3.5, 08 §4.7 (el trabajador rechaza: evento `Rejected` con papel `AffectedEmployee`, nota `CorrectionResponse` con compromiso, entrada `CorrectionResponded` verificada sin el texto, marcaje intacto y libre, `CorrectionRespondedV1`, bitácora sin el comentario, misma clave → misma respuesta, segundo rechazo → 409) | `CorrectionAnswerTests.RN_187_the_worker_rejects_a_proposal_with_a_comment_apart_its_commitment_in_the_chain_and_the_punch_free_for_another_one` |
| RN-187, RN-164, 07 §2.3 (retiro por quien propuso desde `PendingEmployee`; RH desde `Rejected` y el administrador desde `NoResponse`; RH y el trabajador → 403; RH sin el trabajador en su alcance, un jefe que no la propuso y un id inexistente → 404; segundo retiro → 409) | `CorrectionAnswerTests.RN_187_the_proposer_withdraws_a_waiting_proposal_HR_one_the_worker_rejected_and_nobody_else_sees_them` |
| RN-187, RN-163, 07 §1.4 (sin comentario o con uno vacío o largo, contrapropuesta → 400, sin clave → 428, otro trabajador o id inexistente → 404, RH → 403, fuera de plazo → 409, nada guardado) | `CorrectionAnswerTests.A_rejection_is_refused_without_its_comment_with_a_counterproposal_out_of_time_and_to_anyone_but_its_worker`; `RejectCorrectionValidatorTests` |
| 05 §5.4, RN-187, D14 (un `AddPunch` rechazado después de una baja con fecha hacia atrás: 200, y la respuesta queda con el empleador de la propuesta) | `CorrectionAnswerTests.RN_187_an_added_punch_keeps_the_employer_of_its_proposal_so_its_worker_rejects_it_after_a_termination_dated_back` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | `Tst050Tests` (fixtures `Corrections_Reject` y `Corrections_Withdraw`, con `TestDatabase.AddCorrectionAsync`; lista de SEC-003) |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022: `CorrectionAnswerTests` (4), `Tst050Tests` y `ApiOperationTests` (6) en verde. La suite completa corre en CI.
- `Jornada.Modules.TimeTracking.Tests`: `RejectCorrectionValidatorTests` (5).
- Cliente Orval regenerado (`packages/api-client/src/generated`).

### Cambios a docs propuestos

- **07 API-Corrections:** el cuerpo de `reject` (`{comment}`, y `counterProposal` cuando exista 19h); la respuesta común de `reject` y `withdraw`; 404 a quien no ve la corrección; 409 a un rechazo después de `ResponseDueAtUtc`.
- **10 §BLK-F1-019:** la aceptación va con la aplicación (19e), y la contrapropuesta con la solicitud del trabajador (19h).
- **03 RN-187:** quién ve una corrección para retirarla, y que el retiro de una `PendingEmployee` vencida sigue el estado guardado.

### Rollback

Revertir el PR. No hay migración. Los rechazos y retiros guardados son append-only y quedan como historia. Sus filas terminan en `Rejected` o `Withdrawn`, que las partes siguientes ya esperan.

## 6. Aceptar y aplicar (parte 19e-1)

El trabajador acepta la versión de la corrección que vio, y la aceptación la aplica en la misma transacción (RN-161, RN-162, RN-165): el marcaje original nunca cambia (P-1, INV-05), pero su valor vigente en `PunchView` sigue la corrección y la jornada se recalcula. Esta parte cubre los tipos que cambian un marcaje que ya existe: `ChangeTime`, `ChangeType` e `InvalidatePunch`.

| Qué | Dónde | Cómo |
|---|---|---|
| Aceptar | `Corrections/CorrectionEndpoints.cs`, `Corrections/AcceptCorrection.cs` (`AcceptCorrectionHandler`) | `POST /api/v1/corrections/{correctionId}/accept` (`Corrections_Accept`, `Correction.RespondOwn`, x-roles EMP, `Idempotency-Key` obligatoria). El cuerpo es `{contentSha256}`: el SHA-256 de la versión vista, en base64url sin relleno (43 caracteres que se decodifican a 32 bytes y se vuelven a codificar igual). Responde `200` con `{correctionId, eventId, fromStatus, status, recordedAt, appliedAt, createdPunchId}`; `createdPunchId` queda nulo hasta 19e-2. |
| Contenido aceptado | `AcceptCorrectionHandler` | `CryptographicOperations.FixedTimeEquals` contra `PunchCorrection.ContentSha256`. Otro contenido → 409 `CorrectionContentMismatch`. |
| Reautenticación | `Jornada.Application/Authorization/RecentAuthenticationWindow.cs` | Si `Correction.reauth_on_accept` del trabajador en la fecha de la jornada lo pide, la autenticación (`auth_time`) debe tener a lo más 10 minutos (con 5 de tolerancia de reloj hacia el futuro). Si no, 401 `ReauthenticationRequired` con `WWW-Authenticate: Bearer error="insufficient_user_authentication", max_age=600`. Es la misma ventana de `RecentAuthentication` (x-reauth) y de `/session/reauthenticate`, ahora en un solo lugar. Un 401 no se guarda en la idempotencia (`SqlIdempotencyStore` olvida una respuesta 4xx sin comando confirmado), así que la misma clave sirve después de reautenticarse. |
| Evidencia | `time.PunchCorrectionEvent` (`Accepted`) | Persona y papel `AffectedEmployee`, hora confiable del servidor, el contenido aceptado (`ContentSha256`), el compromiso de la IP (`IpCommitment`, HMAC con una sal de 32 bytes) y `ReauthAtUtc` cuando la política pidió la reautenticación. La bitácora guarda la misma sal (`AuditRecord.IpSalt`), así que la dirección de `compl.AuditEntryNetwork` reproduce el compromiso del evento durante su retención (RN-161, 08 §4.7). |
| Aplicar | `AcceptCorrectionHandler.ApplyToPunchAsync` | `EffectiveValue.Of` con el marcaje original y todas las correcciones aplicadas, incluida esta (RN-162). `PunchView` toma la hora, el tipo, la fecha de jornada, `IsCorrected`, `IsDisputed` y `UpdatedAtUtc`. Un `InvalidatePunch` agrega además `time.PunchStatusChange` (`InvalidatedByCorrection`, referencia a la corrección, actor la persona) con su entrada `PunchStatusChanged` en la cadena, y la vista queda `Invalidated` (RN-180). `PunchCorrection.AppliedAtUtc` = hora de la aceptación. |
| Orden de la transacción | `AcceptCorrectionHandler` | El candado de la secuencia del trabajador. La corrección con seguimiento. El plazo, la máquina (`Decide(Accept)`), el contenido, el tipo y la reautenticación. La entrada `CorrectionResponded`. El evento `Accepted`. La aplicación (y la entrada `PunchStatusChanged` de una invalidación). `CorrectionRespondedV1`, después `PunchStatusChangedV1` o `WorkdayInputsChangedV1` (motivo nuevo `CorrectionApplied`, del día anterior al siguiente de las horas de antes y después), y la bitácora `CorrectionAccepted` con `Status: PendingEmployee → Accepted`. |
| Respuestas de error | `AcceptCorrectionHandler` | 400 sin `contentSha256` o con uno fuera de forma. 401 `ReauthenticationRequired`. 403 `Forbidden` a otro papel (RH) y `ConflictOfInterest` a quien la propuso. 404 a quien no es su trabajador, o a un id inexistente. 409 `InvalidStateTransition` desde un estado sin aceptación o fuera de plazo; 409 `CorrectionContentMismatch`; 409 `CorrectionKindNotYetApplicable` (hasta 19e-3, §8). 428 sin clave. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Como en el rechazo, la corrección de otro trabajador, o una que no existe, da 404, y un plazo vencido da 409 `InvalidStateTransition`** aunque `CorrectionDeadlineJob` (19f) todavía no haya marcado `NoResponse` (07 §2.3, RN-163) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El orden de las respuestas es estado, contenido, tipo y reautenticación.** La autenticación se pide solo cuando es lo único que falta, para que el trabajador no se reautentique y luego reciba un 409 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`AddPunch` y `ReassignWorkdayDate` todavía no se aceptan:** 409 `CorrectionKindNotYetApplicable`, y la corrección sigue en `PendingEmployee`. El marcaje de canal `Correction` de un `AddPunch` es 19e-2, y el cálculo que sigue la fecha de un `ReassignWorkdayDate` es 19e-3. Aceptarlos antes guardaría un valor que el cálculo no sigue (`PREGUNTA ABIERTA`). 19e-2 (§7) acepta `AddPunch` y 19e-3 (§8) acepta `ReassignWorkdayDate`, y retira el código.
- `SUPUESTO:` **Una política que no se puede leer pide la reautenticación** (falla cerrada), por ejemplo cuando el trabajador ya no tiene adscripción en la fecha de la jornada (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Un `auth_time` adelantado al reloj del API, dentro de la tolerancia de 5 minutos, cuenta como reciente y se guarda como la hora de la aceptación.** La evidencia nunca fecha la autenticación después del acto que permite (`CK_PunchCorrectionEvent_ReauthAtUtc`), y la hora confiable es la del API (MAJOR de la revisión de este PR) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La aceptación no toca `time.EmployeePunchState`.** La ruta del marcaje sigue leyendo el último marcaje como se registró: su tipo, su hora confiable, su paso de RN-022 y su jornada abierta de RN-005. Llevar ahí el valor vigente pide volver a recorrer la secuencia del trabajador, con el horario y las políticas de cada día, dentro del candado. Mientras tanto, una corrección del último marcaje puede dar al siguiente un `OutOfSequence` o un `NearDuplicate` que no tendría contra el valor vigente. Es una señal y nunca un marcaje perdido (D18), y el cálculo agrupa los valores vigentes (RN-162) (MAJOR de la revisión de este PR) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **En la web el evento no lleva dispositivo** (`DeviceId` nulo). RN-161 pide el dispositivo como evidencia; la app móvil mandará el suyo cuando responda correcciones (BLK-F1-011) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La aceptación de un plazo vencido, de un contenido distinto o de un tipo pendiente no se guarda como intento.** Solo queda la respuesta de error; la bitácora y la cadena guardan solo lo aceptado (`PREGUNTA ABIERTA`).
- **El compromiso de la IP del evento y el de la bitácora usan la misma sal.** `AuditRecord.IpSalt` (opcional, 32 bytes) deja que un comando que ya se comprometió con la dirección la pase a la bitácora. Sin ella, la bitácora genera su propia sal como antes.
- **La ventana de 10 minutos vive en `Jornada.Application`** (`RecentAuthenticationWindow`) porque el manejador, en un módulo, la necesita sin depender del host. `RecentAuthentication` y `SessionEndpoints` la usan.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-161, RN-162, RN-165, RN-187, INV-05, 06 §5.3, 08 §4.7 (el trabajador acepta un cambio de hora: evento `Accepted` con su evidencia, compromiso de la IP igual al de la bitácora, entrada `CorrectionResponded`, marcaje intacto, valor vigente en la vista, `CorrectionRespondedV1` y `WorkdayInputsChangedV1`, misma clave → misma respuesta, segunda aceptación → 409, una segunda corrección aplicada sobre la primera y la cadena verificada) | `CorrectionAcceptanceTests.RN_161_the_worker_accepts_a_change_of_time_with_its_evidence_and_the_value_in_force_follows_it_while_the_punch_stays` |
| RN-180, RN-162, RN-160 (una invalidación aceptada deja el marcaje `Invalidated` con su `PunchStatusChange` encadenado después de la respuesta, `PunchStatusChangedV1`, y no admite otra propuesta) | `CorrectionAcceptanceTests.RN_180_an_accepted_invalidation_leaves_the_punch_invalidated_with_its_change_of_status_chained_after_the_response` |
| RN-161, RN-163, 07 §1.4, §2.3 (hash fuera de forma → 400, otro contenido → 409, sin clave → 428, otro trabajador o id inexistente → 404, RH → 403, fuera de plazo → 409, nada guardado) | `CorrectionAcceptanceTests.An_acceptance_is_refused_with_another_content_a_hash_out_of_shape_out_of_time_and_to_anyone_but_its_worker` (19e-2 le quitó el caso de `AddPunch`, que ya se acepta: §7); `AcceptCorrectionValidatorTests` |
| RN-161, 08 (x-reauth) (con `reauth_on_accept`, una autenticación de más de 10 minutos → 401 con el reto; la misma clave después → 200. Con el reloj del API un minuto atrás del IdP, `ReauthAtUtc` = la hora de la aceptación; con los relojes al día, la hora del inicio de sesión, en segundos y minutos antes de la aceptación, en el evento y en la cadena) | `CorrectionAcceptanceTests.RN_161_with_reauth_on_accept_the_worker_accepts_only_within_ten_minutes_of_their_authentication_and_the_event_keeps_it`; `RecentAuthenticationWindowTests`; `RecentAuthenticationTests` |
| RN-161, 08 §4.7 (la bitácora guarda la sal que le pasa el comando) | `AuditTrailTests.A_command_that_committed_to_the_address_with_its_own_salt_gives_it_and_the_entry_keeps_that_commitment` |
| SEC-002, SEC-003, SEC-028, SEC-029, TST-050 | `Tst050Tests` (fixture `Corrections_Accept`, con el `contentSha256` que siembra `TestDatabase.AddCorrectionAsync`; lista de SEC-003) |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022: `CorrectionAcceptanceTests` (4), `CorrectionAnswerTests`, `AuditTrailTests` y `Tst050Tests` en verde (17). La suite completa corre en CI.
- `Jornada.Modules.TimeTracking.Tests`: `AcceptCorrectionValidatorTests`. `Jornada.Application.Tests`: `RecentAuthenticationWindowTests`. `Jornada.Api.Tests` completa.
- Cliente Orval regenerado (`packages/api-client/src/generated`).

### Cambios a docs propuestos

- **07 API-Corrections:** el cuerpo de `accept` (`{contentSha256}` en base64url) y su respuesta; `x-reauth` condicional a `Correction.reauth_on_accept` (401 `ReauthenticationRequired` con `WWW-Authenticate`); los códigos `CorrectionContentMismatch` y `CorrectionKindNotYetApplicable`; 409 `InvalidStateTransition` (y no `RequestAlreadyResolved`) a una corrección que ya no espera respuesta.
- **03 RN-161:** la evidencia en la web sin dispositivo, y el compromiso de la IP compartido con la bitácora.
- **10 §BLK-F1-019:** 19e en tres partes (19e-1, 19e-2 y 19e-3).

### Rollback

Revertir el PR. No hay migración. Las aceptaciones guardadas son append-only y quedan como historia, con su valor vigente en `PunchView`; las partes siguientes leen ese valor. `WorkdayInputsChangedV1.Reason = CorrectionApplied` solo lo publica esta parte, y los consumidores recalculan con cualquier motivo.

## 7. El marcaje de un `AddPunch` (parte 19e-2)

Al aceptarse un `AddPunch`, la misma transacción crea un marcaje nuevo de canal `Correction` (RF-COR-001, RN-162, 06 ENT-Punch). Ningún marcaje cambia: el nuevo nombra su corrección, entra a la cadena después de la respuesta y la jornada se recalcula con él.

| Qué | Dónde | Cómo |
|---|---|---|
| Esquema (expand) | `Persistence/Punch.cs`, `Persistence/TimeTrackingDbContext.cs`, migración `20261207095719_CorrectionPunches` | Columna nueva `time.Punch.CorrectionId` (`uniqueidentifier NULL`). Los CK del esqueleto, que solo admitían el canal `Web` con hora del servidor, se reemplazan: `CK_Punch_Channel` (`Web`, `Correction`), `CK_Punch_TrustedTimeSource` (las cuatro fuentes de RN-007), `CK_Punch_TimeEvidenceStatus` (los tres estados), `CK_Punch_TrustedNotAfterReceived` (la hora confiable nunca es posterior a la recepción), `CK_Punch_TimeOfChannel` (`Web` ⇒ `ServerReceipt`, `ServerObserved` y hora = recepción; `Correction` ⇒ `Unverifiable` y `UnanchoredEstimate`) y `CK_Punch_ChannelSource` (`Web` sin corrección; `Correction` con `CorrectionId` y `LedgerSeq`). Se retira `CK_Punch_ServerReceipt`, que `CK_Punch_TimeOfChannel` incluye. Solo se agregan columna y CK, sin borrar columnas ni tablas. |
| Aceptar un `AddPunch` | `Corrections/AcceptCorrection.cs` (`AcceptCorrectionHandler.AddPunchAsync`) | Después de la reautenticación, `PunchDays.ReadAsync` en la hora propuesta da dónde estaba el trabajador: centro, su zona, zona de referencia y modalidad del día. Sin relación laboral vigente entonces, o con otro empleador que el de la propuesta (una baja o un traslado registrados después de proponerla), 409 `CorrectionNotApplicable`. La corrección sigue en `PendingEmployee` y el trabajador todavía la puede rechazar. |
| El marcaje | `AcceptCorrectionHandler.AddPunchAsync` | `Id` = `ClientPunchId` (UUIDv7 nuevo). Empleador de la propuesta, centro del día, tipo propuesto, sin tipo de pausa. Canal `Correction`, no offline. Hora confiable = la propuesta, `Unverifiable`, `UnanchoredEstimate`. `ReceivedAtUtc` = `RecordedAtUtc` = la aceptación, y `SyncDelaySeconds` = la diferencia. Zona de captura = la del centro, inferida. `RecordedByUserId` = el trabajador que aceptó. Verificación `Pass` con `[]`, estado inicial `Valid`, riesgo 0. `EnvelopeSha256` = `ContentSha256` de la corrección aceptada. `CorrectionId` = la corrección. |
| Cadena y vista | `PunchLedger.PunchRecordedBody` (con `correctionId`), `time.PunchView` | Entrada `PunchRecorded` después de `CorrectionResponded`, bajo el empleador de la propuesta, sin `ipCheck` ni métodos. La vista: hora original = vigente = la propuesta, tipo propuesto, `Valid`, `IsCorrected`, sin disputa ni evidencia. `PunchCorrection.CreatedPunchId` = el marcaje nuevo, y la respuesta de `accept` lo devuelve en `createdPunchId`. |
| Lecturas | `Punches/PunchViews.cs` | `timeBound` de un marcaje sin ancla: `notBefore` nulo y `notAfter` = la recepción (07 `TimeBound`). Uno observado por el servidor sigue con las dos iguales a la recepción. |
| Eventos | `AcceptCorrectionHandler` | `CorrectionRespondedV1`, `PunchRecordedV1` (canal `Correction`, no offline) y `WorkdayInputsChangedV1` (`CorrectionApplied`, del día anterior al siguiente de la hora propuesta en la zona de referencia). `ImpossibleTravelDetector` ignora el marcaje porque no tiene ubicación. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La hora del marcaje es la propuesta, como estimación sin ancla** (`Unverifiable`, `UnanchoredEstimate`; RN-007). El trabajador y el empleador la acordaron, pero ningún reloj la observó, así que se presenta como "estimada" y nunca como certificada (AI-01 §4). Su ventana termina en la aceptación y no tiene inicio (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Sin sobre, `EnvelopeSha256` es el `ContentSha256` de la corrección aceptada, y `ClientPunchId` es el propio id del marcaje**, que ningún cliente pudo usar. `RecordedByUserId` es el trabajador que aceptó (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La zona de captura es la del centro del día, marcada como inferida**, porque no se capturó nada (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El marcaje no se verifica** (04 MET-052: el canal `Correction` no se evalúa). Queda `Pass` sin métodos, sin señales, riesgo 0 y `Valid`; la aceptación del trabajador es su evidencia (RN-161). Su vista es `IsCorrected`, así que su jornada lleva la bandera `Corrected` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Un `BreakStart` agregado no lleva tipo de pausa**, porque 06 ENT-PunchCorrection no lo propone, y el cálculo no lo toma como pausa (RN-026). Ver "Cambios a docs propuestos" (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El estado de la secuencia del trabajador (`time.EmployeePunchState`) no se mueve**, como con toda corrección: sigue los marcajes en el orden en que llegan, y la jornada abierta se cierra por sus propias horas (RN-005) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Sin relación laboral vigente con el empleador de la propuesta en la hora propuesta, la aceptación da 409 `CorrectionNotApplicable`** y la corrección sigue esperando respuesta (el trabajador puede rechazarla; D14). La validación va después de la reautenticación, en el mismo orden "lo único que falta" de §6 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La secuencia no se vuelve a simular al aceptar.** La propuesta ya pasó la simulación de RN-160, y otra corrección del mismo marcaje la retira (19c-2). Un marcaje que el trabajador registró entre la propuesta y la aceptación queda en la jornada y el cálculo lo ordena (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`CorrectionId` no tiene índice único** (06: "nada más en la ruta caliente"). Lo garantiza `UQ_PunchCorrection_CreatedPunchId`, y una corrección solo se acepta una vez (máquina de estados con candado) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`CK_Punch_Channel` admite solo `Web` y `Correction`.** Los canales móviles entran con sus partes (BLK-F1-011, BLK-F1-013), con sus propias reglas de hora en `CK_Punch_TimeOfChannel` (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-COR-001, RN-162, RN-007, 05 §5.5, 07 `TimeBound` (un `AddPunch` aceptado: marcaje nuevo de canal `Correction` con hora estimada sin ancla, su vista corregida, `CreatedPunchId`, cadena `[PunchRecorded, CorrectionProposed, CorrectionResponded, PunchRecorded]` con `correctionId`, `timeBound` sin inicio en `GET /punches/{id}`, `PunchRecordedV1` y `WorkdayInputsChangedV1`; hasta 19e-3, un `ReassignWorkdayDate` seguía en 409) | `CorrectionAcceptanceTests.RN_162_an_accepted_added_punch_is_a_new_punch_of_the_channel_Correction_with_an_estimated_time_chained_after_the_response` |
| RF-ADM-015 CA1, D14 (sin relación laboral vigente en la hora propuesta → 409 `CorrectionNotApplicable`, nada guardado, y el trabajador la rechaza) | `CorrectionAcceptanceTests.An_added_punch_is_not_accepted_where_the_worker_had_no_relation_with_its_employer_and_the_worker_may_still_reject_it` |
| RN-187 (MINOR de la revisión de 19d: dos rechazos a la vez dan un 200 y un 409; un rechazo y un retiro a la vez dejan cada paso saliendo del estado que escribió el anterior, una entrada `CorrectionResponded` por respuesta que pasó y la cadena verificada) | `CorrectionAnswerTests.RN_187_two_answers_at_the_same_time_leave_one_step_after_another_each_with_its_one_entry_in_the_chain` |
| 06 ENT-Punch, RN-007, INV-10 (los CK del canal: un marcaje de corrección nombra su corrección, lleva su hora como estimación y nunca después de su recepción; un `Web` sin corrección; ocho combinaciones rechazadas) | `PunchSchemaTests.A_punch_of_a_correction_names_it_and_keeps_its_agreed_time_as_an_estimate_never_later_than_its_receipt` |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022: `CorrectionAcceptanceTests`, `CorrectionAnswerTests`, `PunchSchemaTests`, `PunchCorrectionSchemaTests`, `PunchPipelineTests`, `Tst050Tests`, `PunchReadTests`, `PunchLedgerTests` y `CorrectionProposalTests` en verde (39). La prueba concurrente pasó en tres corridas seguidas. La suite completa corre en CI: en local llena el disco del contenedor de SQL.
- La migración se aplica en todas esas pruebas, que ejercen los CK de antes (`PunchPipelineTests`, `PunchSchemaTests`) y los nuevos.

### Cambios a docs propuestos

- **06 ENT-Punch:** la columna `CorrectionId` y los nombres de los CK (`CK_Punch_TimeOfChannel`, `CK_Punch_ChannelSource`, `CK_Punch_TrustedNotAfterReceived`).
- **06 ENT-PunchCorrection:** el tipo de pausa propuesto de un `AddPunch` de `BreakStart`, si se quiere que cuente como pausa.
- **07 API-Corrections:** el código `CorrectionNotApplicable` de `accept`. **07 `TimeBound`:** `notBefore` nulo en un marcaje de canal `Correction`.
- **03 RN-162:** la hora del marcaje de un `AddPunch` como `UnanchoredEstimate` y su zona de captura inferida.

### Rollback

Revertir el PR. La migración es expand: su `Down` quita los CK nuevos y la columna, y vuelve a poner los del esqueleto. Si ya hay marcajes de canal `Correction`, el `Down` falla en `CK_Punch_Channel`: esos marcajes son append-only y se quedan, así que el rollback deja el código anterior y conserva el esquema (expand/contract). El código anterior responde 409 `CorrectionKindNotYetApplicable` a un `AddPunch`.

## 8. Reasignar la fecha de jornada (parte 19e-3)

RN-004 da a cada jornada su fecha, y "la fecha solo cambia por corrección `ReassignWorkdayDate`" (RN-160: al día anterior o al siguiente). Esta parte acepta esa corrección y hace que el cálculo siga la fecha aceptada. El marcaje no cambia y su hora vigente tampoco. Cambia la fecha de su jornada, y se recalculan la jornada que deja y la que alcanza.

| Qué | Dónde | Cómo |
|---|---|---|
| Aceptar | `Corrections/AcceptCorrection.cs` | Se retiran el 409 `CorrectionKindNotYetApplicable` y su constante. Un `ReassignWorkdayDate` se aplica como los demás (§6): `EffectiveValue` le da al valor vigente la fecha propuesta, y `PunchView.WorkdayDate` la guarda, con `IsCorrected` y sin `OpenCorrectionId`. La hora y el tipo vigentes no cambian. |
| Días a recalcular | `AcceptCorrectionHandler.ApplyToPunchAsync` (`PunchEffect`) | El evento `WorkdayInputsChangedV1` (`CorrectionApplied`) va del día anterior a la fecha más temprana al día siguiente a la más tardía. Las fechas son las locales de la hora vigente antes y después, la fecha que tenía `PunchView.WorkdayDate`, la que recibe y, para una reasignación, la jornada de la corrección. Así se recalculan la jornada que el marcaje deja y la que alcanza. |
| Lectura para el cálculo | `ITimeTrackingQueries.PunchInForce` (`WorkdayDate`), `TimeTrackingQueries` | `PunchInForce` lleva un parámetro nuevo al final, `WorkdayDate` (opcional, nulo por omisión), leído de `PunchView.WorkdayDate`. |
| Motor | `Domain/Workdays/WorkdayPunch.cs` (`AssignedDate`), `WorkdayCalendar.Find`, `WorkdayGrouping` | `WorkdayInputsReader` pasa la fecha a `WorkdayPunch.AssignedDate`. La agrupación la hace ganar sobre RN-004 mientras la jornada quede a ±1 día de ella (ver los `SUPUESTO:`). |
| Ventana del recálculo | `WorkdayInputsReader` (`Reach` = 3) | El recálculo de `d` lee los marcajes de `d−2..d+2` y el calendario de `d−3..d+3` (antes `d−1..d+1` y `d−2..d+2`, 17a-3). Así ve entera cada jornada con un marcaje en `d−1..d+1` y le da la misma fecha que cualquier otro recálculo (BLOCKER de la revisión de este PR). |
| Cola del recálculo | `Workdays/RecalcQueuePolicy.Queued`, `WorkdayInputsChangedConsumer` | Cada `WorkdayInputsChangedV1` encola sus fechas y un día más de cada lado (`Reach` = 1): de `From−1` a `To+1`. Así se recalcula también la fecha asignada que queda a dos días del marcaje que llega, cambia o sale después de aceptar la reasignación (MAJOR de la revisión de este PR). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`PunchView.WorkdayDate` guarda solo la fecha que dio una corrección.** El cálculo guarda la suya en `att.WorkdayRecord` y no la escribe en la vista: la vista es de TimeTracking y la jornada es de Attendance. Nulo significa que RN-004 decide. Ver "Cambios a docs propuestos" (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una entrada con fecha asignada abre su propia jornada de esa fecha.** Una entrada asignada a otra fecha que la de la jornada abierta no se une a ella, aunque RN-005 la continuaría. La zona de referencia sigue siendo la de su propio día (RN-003) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Cualquier otro marcaje con fecha asignada (una salida, una pausa) mueve la jornada a esa fecha en cuanto entra en ella.** Decide el primero de esos marcajes en la jornada. Al moverse, la jornada deja su turno en ese momento. Los marcajes siguientes y las jornadas que se abren después ya la ven en esa fecha y con el turno libre, como si la fecha la hubiera traído su entrada. Así el resultado no depende de cuál marcaje de la jornada se reasignó (MAJOR de la revisión de este PR: antes la jornada se movía al final, el turno que dejaba no le llegaba a nadie y la jornada siguiente de esa fecha se calculaba sin horario) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La jornada movida o abierta en otra fecha toma el turno de esa fecha solo si está libre y si la jornada empieza antes de que el turno termine.** Si empieza con otro tipo de marcaje, el límite es el fin del turno más `missing_clockout_grace_hours`. Es la misma lectura de RN-004 para un turno que contiene el marcaje: una entrada después del fin del turno queda fuera de él. Si no, la jornada queda sin horario (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La fecha asignada vale solo mientras la jornada empieza y termina entre el día anterior y el siguiente de esa fecha**, como cualquier jornada de una fecha (RN-024). Se ignora una fecha a más de un día de la fecha local de su marcaje, y también la de una jornada con algún marcaje a más de un día de ella. La entrada que la tomó sigue abriendo su propia jornada, y un marcaje posterior que sale de ese alcance regresa la jornada con los marcajes que ya tiene. En los dos casos RN-004 decide la fecha. Con las fechas finales, los turnos se reparten otra vez en el orden de las jornadas, igual que en la lectura: el turno que una jornada deja pasa a la primera jornada de esa fecha a la que RN-004 o su corrección se lo da. No depende del calendario de la lectura, así que el resultado no cambia según el día que se recalcule (BLOCKER de la revisión de este PR: antes se ignoraba solo la fecha que el calendario no cubría, y una jornada podía quedar sin calcularse en ningún día). RN-160 limita la reasignación a ±1 día de la jornada de la corrección, pero la propuesta no exige que el marcaje esté en esa jornada, y un `ChangeTime` aceptado después puede alejar la hora de la fecha asignada (`PREGUNTA ABIERTA`: ¿debe `POST /corrections` rechazar la reasignación de un marcaje que no cae en la jornada que declara, o en sus días vecinos?).
- `SUPUESTO:` **El recálculo de `d` lee los marcajes de `d−2..d+2` y el calendario de `d−3..d+3`** (un día más de cada lado que en 17a-3). Con `d−1..d+1`, el recálculo de la fecha asignada podía ver solo una parte de una jornada que sale de su alcance, darle esa fecha y contarla dos veces. Con un día más, lo único que queda fuera es una jornada de más de un día entero (solo con una salida tardía fuera de secuencia, RN-005), igual que antes de esta parte. Cuesta dos contextos de día más por recálculo (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El rango de días a recalcular cubre las fechas involucradas, ±1 día**, como en §6 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El consumidor de Attendance encola un día más de cada lado de cada cambio** (MAJOR de la revisión de este PR). La fecha asignada está a un día o menos de su marcaje, y un marcaje que llega, cambia de hora o de estado después de aceptar la reasignación puede caer a dos días de ella. Ese marcaje regresa la jornada a RN-004, o la devuelve a la fecha asignada si sale, pero su cambio solo nombra los días a su alrededor, y la fecha asignada se quedaba con una jornada duplicada y una falta de salida que no existe. Se eligió ensanchar la cola en el único consumidor de `WorkdayInputsChangedV1` en vez de cada publicador (`RecordPunch`, los cambios de estado, las correcciones): cubre a todos, incluidos los que vengan. Cuesta dos fechas más por cambio (cinco en vez de tres para un marcaje). La otra salida que propuso la revisión, rechazar la reasignación que puede salirse de su alcance, no evita que un marcaje posterior la saque (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-160, RN-162, RN-004, 05 §5.5 (un `ReassignWorkdayDate` aceptado: el marcaje y su hora no cambian, `PunchView.WorkdayDate` = la fecha propuesta, `IsCorrected`, cadena `[PunchRecorded, CorrectionProposed, CorrectionResponded]` verificada, `WorkdayInputsChangedV1` del 13 al 16; otra reasignación de vuelta la reemplaza) | `CorrectionAcceptanceTests.RN_160_an_accepted_reassignment_gives_the_punch_its_workday_without_moving_it_in_time_and_both_workdays_are_recalculated` |
| RN-162, RN-004 (MINOR de la revisión de [#259](https://github.com/Eduard0corona/ChecadorDigital/pull/259): un `ChangeType` aceptado cambia `EffectivePunchType`, deja el marcaje y su hora, y publica solo los días alrededor de su hora, del 14 al 16) | `CorrectionAcceptanceTests.RN_162_an_accepted_change_of_type_changes_the_type_in_force_and_recalculates_only_the_days_around_its_unchanged_time` |
| RN-187, 07 §1.4 (MINOR de la revisión de [#260](https://github.com/Eduard0corona/ChecadorDigital/pull/260): un `AddPunch` aceptado otra vez con su llave da la misma respuesta y ninguna fila nueva; dos aceptaciones a la vez con llaves distintas dan un 200 y un 409, un solo `Punch` con ese `CorrectionId` y un solo `PunchRecorded` después de cada `CorrectionResponded`, con la cadena verificada) | `CorrectionAcceptanceTests.RN_187_an_added_punch_accepted_again_with_its_key_or_twice_at_once_is_recorded_only_once` |
| RN-004, RN-160 de punta a punta (una guardia sin horario de 00:30 a 06:00 del martes: el cálculo la pone en martes; RH propone reasignar la entrada al lunes, el trabajador acepta y el recálculo deja una sola jornada del lunes y ninguna del martes, con los mismos marcajes) | `WorkdayEndToEndTests.RN_004_a_night_without_a_shift_entered_after_midnight_moves_to_the_workday_before_once_the_worker_accepts_its_reassignment_and_its_day_keeps_none` |
| 17a-2, RN-160 (la lectura de marcajes vigentes lleva la fecha asignada) | `TimeTrackingQueriesTests.The_punches_of_a_worker_come_with_their_values_in_force_in_the_order_of_their_time_inside_the_interval_and_only_in_his_tenant` |
| RN-004, RN-005, RN-160 (agrupación: la entrada reasignada abre su jornada y su salida la sigue; toma el turno libre de su fecha si llega antes de que termine y ninguno si llega después; una salida reasignada mueve su jornada; la jornada que una salida reasignada mueve le deja su turno a la siguiente de esa fecha, igual que si se reasignara la entrada; la jornada que regresa a RN-004 toma el turno de su fecha antes que una posterior; una entrada asignada a otra fecha no continúa la jornada; una fecha a dos días de su marcaje se ignora con cualquier calendario; una jornada con un marcaje a dos días de la fecha asignada se queda con la fecha y el turno de RN-004) | `WorkdayGroupingTests.RN_160_*` (diez pruebas) |
| RN-024, RN-160 (BLOCKER de la revisión de este PR: el recálculo de cada fecha con la ventana del lector deja cada jornada una sola vez, en la fecha que le da la agrupación de todos los marcajes; con `d−1..d+1` la salida reasignada daba una jornada de más) | `WorkdayGroupingTests.RN_024_a_workday_with_the_date_of_a_correction_is_calculated_on_one_day_whichever_day_is_recalculated` |
| RN-024, RN-160 con el lector real (el escenario de la revisión: entrada y salida del lunes, reasignación de la entrada al miércoles con la jornada del martes, aceptada; recalcular del sábado al viernes deja una sola jornada, del lunes, con sus 9 h) | `WorkdayEndToEndTests.RN_024_a_reassignment_two_days_from_its_punch_leaves_the_workday_on_its_own_day_whichever_day_is_recalculated` |
| RN-024, RN-004 (ventana del lector: días `d−3..d+3`, marcajes `d−2..d+2`, cambio de zona) | `WorkdayInputsReaderTests.RN_024_the_days_go_from_d_minus_3_to_d_plus_3_…`, `A_change_of_zone_between_two_days_narrows_the_punches_read_…`, `A_day_on_which_the_worker_is_not_placed_…` |
| RN-024, RN-160, RN-223 (MAJOR de la revisión de este PR, el orden de llegada que describe: entrada del lunes a las 20:00 sin horario, reasignada al domingo y aceptada; la salida llega en línea a las 03:00 del martes y su cambio encola también el domingo; el recálculo de la cola deja una sola jornada, del lunes, cerrada con sus 7 h, ninguna en el domingo y ninguna falta después del plazo. Sin el día de más quedan dos jornadas) | `WorkdayEndToEndTests.RN_024_an_exit_that_arrives_after_a_reassignment_and_takes_the_workday_back_to_its_own_day_leaves_none_on_the_date_it_had` |
| RN-223 (la cola: cada cambio encola sus fechas y una más de cada lado, una sola vez; el tope de 366 fechas es del cambio) | `RecalcQueuePolicyTests.RN_223_a_change_queues_each_date_of_its_range_both_ends_included_and_one_more_on_each_side`, `RecalcQueueTests.RN_223_a_change_queues_each_of_its_dates_and_one_more_on_each_side_once_and_enqueues_a_job_of_its_tenant_after_its_commit_only_when_a_date_enters` |

### Pruebas

- `Jornada.Modules.Attendance.Tests` en verde (335). Las dos pruebas nuevas del turno que deja una jornada movida o regresada fallan sin el arreglo.
- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `CorrectionAcceptanceTests`, `TimeTrackingQueriesTests`, `WorkdayEndToEndTests`, `RecalculateWorkdayTests`, `RecalcQueueTests`, `CorrectionAnswerTests` y `CorrectionProposalTests`. La prueba de punta a punta del orden de llegada falla con `Reach` = 0 (dos jornadas) y pasa con el arreglo. La suite completa corre en CI.

### Cambios a docs propuestos

- **06 ENT-PunchView:** `WorkdayDate` es solo la fecha que dio un `ReassignWorkdayDate` aceptado, y nula mientras RN-004 decide. La fecha calculada vive en `att.WorkdayRecord`.
- **03 RN-004 / RN-160:** las reglas de agrupación con fecha asignada (los `SUPUESTO:` de arriba), incluido que la fecha vale solo mientras la jornada quede a ±1 día de ella.
- **10 BLK-F1-017:** el recálculo de `d` lee los marcajes de `d−2..d+2` y el calendario de `d−3..d+3`, y cada cambio de entradas encola sus fechas y un día más de cada lado.
- **07 API-Corrections:** se retira `CorrectionKindNotYetApplicable` de `accept`.

### Rollback

Revertir el PR. No hay migración. Una reasignación ya aceptada deja su fecha en `PunchView.WorkdayDate`. El código anterior la ignora: el cálculo vuelve a RN-004 y responde 409 `CorrectionKindNotYetApplicable` a las nuevas. La corrección aceptada y su entrada en la cadena se quedan, porque son append-only.

## 9. Plazos (parte 19f-1)

RN-163: el trabajador tiene `employee_response_days` días naturales para responder; recibe recordatorios `reminders_days_before` días antes del vencimiento y, al vencer, la corrección queda en `NoResponse`. **Nunca en `Accepted`** (D14). 05 §9.2 lo asigna a `CorrectionDeadlineJob`, diferido, en la cola `default`.

| Qué | Dónde | Cómo |
|---|---|---|
| Instantes | `Domain/Corrections/CorrectionDeadline.cs` | `ExpiresAt(due)` es el milisegundo después del último instante para responder (`ResponseDueAtUtc`, §1). `ReminderAt(due, k)` es `ExpiresAt − (k + 1)` días: el inicio del día `k` días antes del último. `Reminders` deja fuera los que caerían en el instante de la propuesta o antes, y los ordena. Con el ejemplo de 07 (último día el 20 en Ciudad de México): recordatorios el 17 y el 19 a las 00:00 locales, vencimiento el 21 a las 00:00. |
| Programar | `Corrections/CorrectionDeadlines.cs` (`CorrectionDeadlineScheduler`) | Consumidor de `CorrectionProposedV1` en el Worker. Si la propuesta espera al trabajador (`PendingEmployee` con `ResponseDueAtUtc`), programa un paso por recordatorio de la política vigente del día de la jornada y un paso de vencimiento en `ExpiresAt`. Cada paso es un job diferido de Hangfire con el `TenantId` (05 §9.2, `TenantJobFilter`). |
| Paso | `CorrectionDeadlineJob` | Envía `RemindCorrectionCommand` o `ExpireCorrectionCommand` por `IDispatcher` (transacción, outbox y auditoría). Si el resultado trae `NotBefore`, se programa de nuevo para ese instante. Un error lanza la excepción y Hangfire reintenta. |
| Recordatorio | `RemindCorrectionHandler` | Si la corrección sigue en `PendingEmployee` y el plazo no ha vencido, publica `CorrectionReminderDueV1` (correction, trabajador, jornada, días antes, `responseDueAt`). Si llega antes de su instante, se reprograma. En otro caso no hace nada. |
| Vencimiento | `ExpireCorrectionHandler` | Con el candado del trabajador (`PunchLocks`), relee la corrección. Si sigue en `PendingEmployee` y ya pasó `ExpiresAt`, la máquina de RN-187 decide `Expire` por el sistema (`NoResponse`). Agrega el evento del sistema (`ActorRole = 'System'`, `ActorKind = 'System'`, sin usuario), el hecho `CorrectionResponded` en la cadena del trabajador, `CorrectionRespondedV1` (`NoResponse`) y la auditoría `CorrectionNoResponse` del actor sistema. El marcaje, su vista y sus valores vigentes no cambian, y se libera `OpenCorrectionId`. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Los pasos se programan al guardar la propuesta, desde su `ResponseDueAtUtc`.** RN-163 cuenta desde la entrega de la notificación (RN-150), que llega con BLK-F1-021. Un paso que encuentra el plazo más tarde que cuando se programó se reprograma, así que un plazo que la entrega mueva no necesita otro paso (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **"3 y 1 días antes del vencimiento" es el inicio del día 3 (y 1) días antes del último día.** El trabajador lee el 19 que el plazo termina el 20. El instante cuenta días completos hacia atrás desde `ExpiresAt`: en una zona que cambia de desfase en medio cae una hora antes o después de la medianoche. Notificaciones lo entrega de todos modos en la ventana laboral del trabajador (RN-150). Un recordatorio que caería en el instante de la propuesta o antes se omite (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`CorrectionReminderDueV1` es un evento nuevo** que 07 §5.2 no lista. Un job se entrega al menos una vez, así que su consumidor (Notificaciones, BLK-F1-021) guarda un recordatorio por `(CorrectionId, ResponseDueAt, DaysBefore)`. Ver "Cambios a docs propuestos" (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El evento del sistema lleva el `ContentSha256` de la propuesta** (06: "lo que vio quien actuó") y ningún dispositivo, dirección, reautenticación ni nota: no actuó una persona (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Un paso que ya no tiene nada que hacer termina sin error:** la corrección se respondió, se retiró o ya no espera al trabajador. Así, un recordatorio de una corrección aceptada no sale y un vencimiento repetido no agrega otro evento (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Hasta que llegue Notificaciones (BLK-F1-021), `CorrectionReminderDueV1` no tiene consumidor.** Hasta ADR-IMP-008 (8-dic-2026), el outbox lo reintentaba y al final lo marcaba como veneno, como a `CorrectionRespondedV1`, `PunchStatusChangedV1` y otros eventos sin consumidor. Desde ADR-IMP-008 (la `PREGUNTA ABIERTA` Q12 de BLK-F1-006), TimeTracking lo declara sin consumidor y el *worker* lo marca como procesado al primer despacho. Lo publicado antes de que llegue Notificaciones no se le vuelve a entregar.
- `SUPUESTO:` **Hasta que corra el job, cuenta el estado guardado**, como en §5 y §6: una respuesta tardía da 409 `InvalidStateTransition` y quien la propuso todavía puede retirarla (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-163, D14, RN-187, RF-COR-005, TST-067 (parcial: sin aceptación tácita), 05 §9.2 (la propuesta programa los recordatorios −3/−1 y el vencimiento en sus instantes; el recordatorio de −3 solo publica `CorrectionReminderDueV1`; un paso adelantado se reprograma; al vencer, `NoResponse` por el sistema con cadena `[PunchRecorded, CorrectionProposed, CorrectionResponded]` verificada, el marcaje y su vista sin cambios, `CorrectionRespondedV1` y auditoría del sistema; repetir no agrega nada; aceptar después da 409 y RH puede retirarla) | `CorrectionDeadlineJobTests.RN_163_a_proposal_reminds_the_worker_and_at_its_deadline_the_system_leaves_it_NoResponse_never_Accepted` |
| RN-163, RN-187 (una propuesta que ya no espera al trabajador no programa pasos; el paso de una corrección respondida en medio no cambia nada) | `CorrectionDeadlineJobTests.RN_163_a_proposal_that_no_longer_waits_for_the_worker_gets_no_step_and_a_step_of_one_answered_meanwhile_changes_nothing` |
| RN-163 (instantes: vencimiento, recordatorios al inicio de los días antes del último, los que caerían antes de la propuesta se omiten) | `CorrectionDeadlineTests` (seis pruebas) |

### Pruebas

- `Jornada.Modules.TimeTracking.Tests` (`CorrectionDeadlineTests`) y `Jornada.ArchitectureTests` en verde.
- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `CorrectionDeadlineJobTests`, `RiskSignalAdditionTests` y la prueba de punta a punta de la reasignación de `WorkdayEndToEndTests` (los dos Workers de prueba registran ahora el consumidor nuevo). La suite completa corre en CI.

### Cambios a docs propuestos

- **07 §5.2:** agregar `CorrectionReminderDueV1` (`correctionId`, `employeeId`, `workdayDate`, `daysBefore`, `responseDueAt`), productor TimeTracking, consumidor Notificaciones.
- **03 RN-163:** cuándo cae cada recordatorio (los `SUPUESTO:` de arriba).
- **10 §BLK-F1-019:** 19f en dos partes (19f-1 y 19f-2).

### Rollback

Revertir el PR. No hay migración. Los jobs ya programados en Hangfire fallan al no encontrar su tipo y quedan en la lista de fallidos, donde se pueden borrar. Una corrección ya marcada `NoResponse` se queda así, con su evento y su entrada en la cadena, porque son append-only. RH la puede retirar (§5) y, con 19g, resolver (RN-164).

## 10. El atajo de la bandeja (parte 19f-2)

RN-170: validar un marcaje en revisión es un evento de estado, no una corrección (BLK-F1-018). **Invalidarlo sí es corrección** (`InvalidatePunch`, `PendingEmployee`): mientras tanto, el marcaje sigue `UnderReview` y en el cómputo. 07 API-PunchReviews da el atajo `POST /punches/{punchId}/request-invalidation` (MGR, HR, ADM; K).

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Punches/PunchEndpoints.cs` (`PunchReviews_RequestInvalidation`) | En el grupo API-PunchReviews, con `Correction.Propose`, `Idempotency-Key` y el mismo 201 con `Location` de `POST /corrections`. El cuerpo es el motivo: `reasonCode` del catálogo y `reasonText` obligatorio de hasta 1,000 caracteres. |
| Comando | `Corrections/ProposeCorrection.cs` (`RequestPunchInvalidationCommand`, su validador) | El validador revisa el motivo con las mismas reglas que la propuesta (`ProposeCorrectionValidator.ReasonErrors`). |
| Propuesta | `ProposeCorrectionHandler` | El mismo handler atiende los dos comandos. El atajo lee el marcaje y su jornada, y arma la propuesta `InvalidatePunch`. Después sigue el mismo camino que `POST /corrections` (`ProposeAsync`), con un estado requerido: bajo el candado del trabajador y después del alcance, un marcaje que no está `UnderReview` da 409 `InvalidStateTransition`. Un marcaje fuera de alcance, o que no existe, da 404 con el mensaje del marcaje. |
| Contrato | `openapi/v1.json`, `packages/api-client` | La operación nueva y `PunchInvalidationRequest`, con el cliente de Orval regenerado. TST-050 tiene su fixture. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El atajo es una propuesta del empleador: pide `Correction.Propose` y su alcance**, no `PunchReview.Resolve`. El jefe propone solo si `Correction.manager_can_propose` lo permite (RN-161). Todo lo demás es `POST /corrections`: el conflicto de interés (el revisor no puede ser el propio trabajador, RN-170), el reemplazo de la corrección abierta (RN-160), la cadena, el outbox y la auditoría (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Solo para un marcaje `UnderReview`:** es el atajo de la bandeja. Otro estado da 409 `InvalidStateTransition`, y la invalidación de un marcaje válido se propone con `POST /corrections` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La jornada de la corrección es la que ya le dio una corrección al marcaje** (`PunchView.WorkdayDate`) **o, si no, la fecha de su hora vigente en su zona de referencia**, como la lee la bandeja para `from` y `to`. Una salida después de medianoche cae en el día siguiente a su jornada, lo que RN-160 admite (el marcaje en la jornada, el día anterior o el siguiente). La fecha que calcula Attendance no se lee desde TimeTracking (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **07 no da cuerpo ni respuesta:** el cuerpo es el motivo de `POST /corrections` y la respuesta, su 201 con `Location` (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-170, RN-161, RN-163, RN-160, RN-180 (RH propone desde la bandeja la invalidación de un marcaje en revisión: 201 con `Location`, la misma llave da la misma respuesta, la fila `InvalidatePunch` de origen `Hr` con su plazo, el marcaje intacto y `UnderReview` con su corrección abierta, cadena `[PunchRecorded, PunchStatusChanged, CorrectionProposed]` verificada; otra propuesta de RH la reemplaza; el trabajador acepta y el marcaje queda `Invalidated` sin borrarse; después, 409) | `PunchInvalidationRequestTests.RN_170_HR_proposes_from_the_inbox_the_invalidation_of_a_punch_under_review_which_stays_under_review_until_the_worker_accepts_it` |
| RN-170, SEC-002, SEC-003 (un marcaje válido da 409 sin guardar nada; el motivo es obligatorio y del catálogo, sin repetir el valor; un miembro desconocido da 400; fuera de alcance o inexistente, 404; el trabajador, 403; sin llave, 428) | `PunchInvalidationRequestTests.RN_170_the_shortcut_is_only_for_a_punch_under_review_in_reach_with_its_reason_and_never_for_the_worker` |
| TST-050 (la operación nueva en la matriz de permisos y el aislamiento entre tenants) | `Tst050Tests` (fixture `PunchReviews_RequestInvalidation`) |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `PunchInvalidationRequestTests`, `CorrectionProposalTests` y `Tst050Tests`. La suite completa corre en CI.

### Cambios a docs propuestos

- **07 API-PunchReviews:** el cuerpo (`reasonCode`, `reasonText`) y la respuesta (201 como `POST /corrections`) de `request-invalidation`, su permiso (`Correction.Propose`) y el 409 para un marcaje que no está en revisión.

### Rollback

Revertir el PR. No hay migración. Las propuestas hechas con el atajo son correcciones como cualquier otra y se quedan, con su cadena y su auditoría.

## 11. El detalle de una corrección (parte 19i-1)

07 API-Corrections da `GET /corrections/{correctionId}`: "original vs. propuesto, `contentSha256`, línea de tiempo, plazos", para los involucrados. Es lo que el trabajador ve antes de responder (UX-023: "Registrado" contra "Propuesto", motivo, autor y plazo) y lo que RH sigue en UX-072. `POST /corrections` y el atajo de la bandeja ya apuntan a esta ruta con `Location`.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Corrections/CorrectionEndpoints.cs` (`Corrections_Get`) | Con `Correction.View` (S trabajador · T jefe · O RH, nómina y auditoría · A). 200 con `CorrectionDetail`; fuera de alcance o inexistente, 404. |
| Consulta | `Corrections/GetCorrection.cs` (`GetCorrectionQuery`, su handler) | Lee la corrección y comprueba que el alcance del que consulta llega a su trabajador. Después lee, una consulta por tipo, el marcaje con su vista, las notas (motivo y comentarios), los eventos en el orden de su `seq` y el nombre de cada persona que actuó (`ITenantMembers.FindAsync`). |
| Respuesta | `CorrectionDetail`, `CorrectedPunchView`, `PunchValueView`, `CorrectionReasonView`, `CorrectionActorView`, `CorrectionTimelineEntry` | El marcaje corregido con su valor registrado (que nunca cambia, P-1) y su valor vigente (RN-162), en UTC y en su zona de referencia, con su folio, su jornada y su estado. Los valores propuestos, con la hora propuesta en la zona de la jornada como la respondió `POST /corrections`. El motivo con su texto (null si la retención lo suprimió). Quién la propuso, el `contentSha256`, el plazo, `appliedAt` y el marcaje creado. La línea de tiempo trae cada paso con su actor (tipo, papel y nombre), su hora confiable, el hash que vio, la reautenticación, su nota y el `seq` de su entrada en la cadena. |
| Contrato | `openapi/v1.json`, `packages/api-client` | La operación y sus esquemas, con el cliente de Orval regenerado. TST-050 tiene su fixture y la cuenta en la lista de SEC-003. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"Involucrados" son quienes alcanzan al trabajador con `Correction.View`:** el trabajador, el jefe del equipo, RH, nómina y auditoría en su alcance, y la administración. Un proponente que ya no alcanza al trabajador (un jefe que cambió de equipo) ya no la ve, como cualquier otra lectura del registro del trabajador (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **"Plazos" es `responseDueAt`** (RN-163). Los recordatorios los entregan las notificaciones (BLK-F1-021), y la pantalla cuenta los días que faltan desde ese instante (UX-023: "quedan 4 días") (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La línea de tiempo es la de la corrección** (sus eventos, del más antiguo al más reciente). La de la jornada de RF-COR-007, con sus marcajes, revisiones, incidencias y recálculos, la lee el historial de la jornada (UX-021), y esta lectura da su parte de las correcciones. Por eso la operación todavía no lleva `x-rf` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Las personas se nombran por el nombre que muestra el tenant**, nunca por su id (UX-023: "Propuso: Paty R. (RH)"). Una persona que ya no está en el tenant queda sin nombre. La evidencia que no es para la pantalla (el dispositivo y el compromiso de la IP) se queda en la cadena (05 §5.3) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La hora propuesta de un `AddPunch` se muestra en la zona del marcaje que creó, si ya se aplicó, y si no en la del centro del trabajador a esa hora**, la misma que tomó `POST /corrections`. Sin relación laboral a esa hora no hay zona y `proposedLocal` es null (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-COR-007 (parte de las correcciones), RN-161, RN-163, RN-187, UX-023 (RH y el trabajador leen el mismo detalle de un `ChangeTime`: registrado y vigente en UTC y en la zona, propuesto con su hora local, motivo, autor por su nombre, plazo y `contentSha256`; tras el rechazo con comentario y el retiro de RH, la línea de tiempo trae los tres pasos en orden con su actor, su hora, su hash, el comentario y el `seq`; sin dispositivo ni compromiso de la IP) | `CorrectionDetailTests.RF_COR_007_the_detail_shows_the_recorded_and_the_proposed_value_the_deadline_and_each_step_with_its_actor` |
| SEC-003, RN-162 (un `AddPunch` no tiene marcaje que comparar y muestra la hora en la zona del centro; ya aceptado, nombra el marcaje creado y `appliedAt`; auditoría del tenant lo lee; RH de otro centro y otro trabajador reciben 404 `NotFound`, como un id que no existe) | `CorrectionDetailTests.SEC_003_the_detail_of_an_added_punch_is_only_for_whoever_reaches_the_worker` |
| TST-050 (la operación nueva en la matriz de permisos y el aislamiento entre tenants) | `Tst050Tests` (fixture `Corrections_Get`) |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `CorrectionDetailTests` y `Tst050Tests`. La suite completa corre en CI.

### Cambios a docs propuestos

- **07 API-Corrections:** el esquema de la respuesta de `GET /corrections/{correctionId}` (registrado y vigente, propuesto con su hora local, motivo, autor, plazo, línea de tiempo con actor, hash, nota y `seq`) y quiénes son los "involucrados" (`Correction.View`).

### Rollback

Revertir el PR. No hay migración ni escritura: es una lectura.

## 12. Las listas de correcciones (parte 19i-2)

07 API-Corrections da `GET /corrections?employeeId=&status=&from=&to=&origin=` y `GET /me/corrections?status=PendingEmployee`. La primera es la pantalla de RH (UX-072: "Correcciones y disputas", con las pestañas "Esperando al trabajador", "No aceptadas", "Sin respuesta" y "En disputa", y las columnas "trabajador, jornada, original → propuesto, autor, estado, fechas"). La segunda es la del trabajador (UX-023: las correcciones que esperan su respuesta).

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Corrections/CorrectionEndpoints.cs` (`Corrections_List`, `Corrections_ListMine`) | Los dos con `Correction.View`. 200 con `CorrectionPage` (`items`, `nextCursor`). Filtros mal formados o un cursor de otra lista, 400. En la de RH, un trabajador fuera de alcance o inexistente da 404. |
| Consulta | `Corrections/ListCorrections.cs` (`ListCorrectionsQuery`, `ListMyCorrectionsQuery`, `ListCorrectionsHandler`, `CorrectionLists`) | La lista de RH se acota al alcance del que consulta (`EmployeeScope.EmployeesAsync`, nulo = todo el tenant). La del trabajador, a su expediente (`ITenantMembers.GetEmployeeAsync`); sin expediente, la página está vacía. Se filtra por estados (varios a la vez), por orígenes, por trabajador y por jornada (`from` y `to` incluidas). El orden es de la propuesta más reciente a la más antigua (`ProposedAtUtc`, luego el id), con paginación por llave (*keyset*). El cursor guarda los filtros y no sirve en otra lista ni con otros filtros. Después, una consulta por tipo trae los marcajes corregidos, los nombres de los trabajadores (`GetEmployeeDisplayNamesAsync`) y los de quienes propusieron. |
| Respuesta | `CorrectionSummary` | El trabajador con su nombre, la jornada, el tipo, el origen, el estado y el marcaje que corrige como se registró (P-1), en UTC y en su zona. Los valores propuestos con la hora en la zona de la jornada, quién la propuso (su nombre), cuándo, el último cambio de estado, el plazo y `appliedAt`. |
| Lecturas compartidas | `Corrections/CorrectionReads.cs` | Los formatos de 07, los nombres de las personas y la hora propuesta en la zona de la jornada. `GET /corrections/{correctionId}` (19i-1) los usa sin cambiar su respuesta. |
| Contrato | `openapi/v1.json`, `packages/api-client` | Las dos operaciones y sus esquemas, con el cliente de Orval regenerado. TST-050 tiene sus fixtures, y `Corrections_List` (que recibe `employeeId`) está en la lista de SEC-003. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las dos listas van de la propuesta más reciente a la más antigua.** Es el historial de RH (UX-072) y también la bandeja del trabajador (UX-023): el plazo de cada corrección sigue el orden de su propuesta (RN-163). Las pestañas de UX-072 son filtros de `status`, con varios a la vez (`status=Rejected&status=NoResponse`). `from` y `to` acotan la jornada que corrige la corrección (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`GET /me/corrections` pide `Correction.View`**, que la matriz le da a cada trabajador sobre su propio registro (S), y lista las del expediente de la persona. `GET /corrections` lista las del alcance de quien consulta, así que un trabajador que la llama ve solo las suyas (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una fila muestra el marcaje como se registró** ("original → propuesto", UX-072), que nunca cambia (P-1). El valor vigente, el motivo y la línea de tiempo se leen en el detalle, así que una página no lee notas ni eventos (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El cursor guarda la hora de la propuesta y el id de la última fila**, junto con los filtros. Un cursor de otra lista o con otros filtros da 400, como en la bandeja de revisión (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| UX-072, UX-023, 05 §4.6, 07 §1.5 (RH ve las correcciones de su alcance de la más reciente a la más antigua, con el trabajador, la jornada, el marcaje registrado contra lo propuesto con su hora local, el autor por su nombre, el estado y las fechas; un `AddPunch` sin marcaje coincide con su detalle; filtros por estados, origen, trabajador y jornada; páginas con cursor, y el cursor de otros filtros o de otra lista da 400; auditoría del tenant ve las de los dos trabajadores; el trabajador ve solo las suyas en las dos listas y las pagina) | `CorrectionListTests.UX_072_the_lists_show_the_corrections_in_reach_newest_first_with_the_recorded_and_the_proposed_value_by_filters_and_pages` |
| SEC-003, 07 §2.3 (RH de otro centro no ve ninguna, y nombrar al trabajador o un id que no existe da 404 `NotFound`; una persona sin expediente tiene la lista vacía; los filtros mal formados dan 400 en es-MX sin repetir el valor) | `CorrectionListTests.SEC_003_a_worker_out_of_reach_is_not_found_and_the_filters_are_checked_without_repeating_their_values` |
| TST-050 (las dos operaciones en la matriz de permisos y el aislamiento entre tenants) | `Tst050Tests` (fixtures `Corrections_List` y `Corrections_ListMine`) |
| RN-162, UX-023 (MINOR de [#264](https://github.com/Eduard0corona/ChecadorDigital/pull/264): el detalle de una segunda corrección de un marcaje ya corregido trae el valor registrado y el vigente, cada uno en su zona) | `CorrectionDetailTests.RN_162_the_detail_of_a_punch_already_corrected_shows_its_recorded_value_and_the_one_in_force` |
| RN-162 (MINOR de [#264](https://github.com/Eduard0corona/ChecadorDigital/pull/264): un `AddPunch` aceptado conserva la zona del marcaje que creó aunque el centro cambie de zona; uno pendiente usa la del centro en ese instante, y sin relación laboral en ese instante, `proposedLocal: null`) | `CorrectionDetailTests.SEC_003_the_detail_of_an_added_punch_is_only_for_whoever_reaches_the_worker` |

### Pruebas

- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `CorrectionListTests`, `CorrectionDetailTests` y `Tst050Tests`. Los dos casos de los MINOR de [#264](https://github.com/Eduard0corona/ChecadorDigital/pull/264) se agregaron sin SQL Server local y corren en CI, como la suite completa.

### Cambios a docs propuestos

- **07 API-Corrections:** el esquema de las respuestas de `GET /corrections` y `GET /me/corrections` (`CorrectionPage`, `CorrectionSummary`), su orden, el filtro `status` con varios valores, `from` y `to` sobre la jornada, el 404 de un `employeeId` fuera de alcance y el permiso de `/me/corrections` (`Correction.View`).

### Rollback

Revertir el PR. No hay migración ni escritura: son lecturas.

## 13. Resolución por el empleador (parte 19g)

RN-164: "si la corrección fue rechazada o no respondida, RH puede resolver `EmployerResolved` con justificación y evidencia; la jornada queda con bandera `Disputed`". 07 da `POST /corrections/{correctionId}/resolve` (HR y ADM, con reautenticación, nunca el trabajador afectado) con `{"justification":"…","evidenceAttachmentId":"…"}`. El adjunto (`compl.Attachment`) llega con BLK-F2-010, así que el dueño decidió que por ahora la evidencia se describa en texto (`PA-019-2` = b).

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Corrections/CorrectionEndpoints.cs` (`Corrections_Resolve`) | `Correction.Resolve` con llave de idempotencia. 200 con `CorrectionResolution` (`fromStatus`, `status` = `EmployerResolved`, `recordedAt`, `appliedAt` y `createdPunchId` de un `AddPunch`). 400 por la forma, 401 `ReauthenticationRequired` con el reto de RFC 9470, 403 sin el permiso o `ConflictOfInterest`, 404 fuera de alcance y 409 `InvalidStateTransition`, `PunchBusy` o `CorrectionNotApplicable`. |
| Comando | `Corrections/ResolveCorrection.cs` (`ResolveCorrectionHandler`, `ResolveCorrectionValidator`) | Con el candado de la secuencia del trabajador: la justificación y la evidencia como notas (`EmployerResolution` y `ResolutionEvidence`), cada una con su sal y su compromiso. Luego el evento `EmployerResolved` con las dos notas, la hora confiable, el compromiso de la IP (con la sal de la entrada de auditoría) y `ReauthAtUtc`, la entrada `CorrectionResolved` en la cadena y la aplicación en disputa. Al final van los eventos y la auditoría `CorrectionResolved`. |
| Aplicación compartida | `Corrections/CorrectionApplier.cs` | Lo que `accept` hacía al aplicar, extraído sin cambiar su comportamiento: dónde cae un `AddPunch` (`PlaceAsync`), el id de su marcaje (`AppliedPunchId`), los valores vigentes, el cambio de estado de un `InvalidatePunch`, el marcaje de canal `Correction` y los eventos del cambio (`CorrectionEffect`). Una resolución marca el valor vigente, o el marcaje nuevo, con `IsDisputed`. |
| Cadena | `Corrections/CorrectionLedger.ResolvedBody` | `correctionId`, `resolution`, `resolvedBy`, `justificationCommitment`, `evidenceSha256` (nulo), `evidenceCommitment` y `appliedPunchId`. Va antes que el `PunchRecorded` o el `PunchStatusChanged` que causa (05 §5.5), con el id del marcaje nuevo elegido antes. |
| Esquema | Migración `ResolutionEvidence` (expand) | `PunchNote.Kind` admite `ResolutionEvidence`. `PunchCorrectionEvent.EvidenceNoteId` es nulo, con FK a la nota y único filtrado. `CK_PunchCorrectionEvent_Evidence` pide en `EmployerResolved` el adjunto **o** la nota de evidencia. |
| Evento | `CorrectionResolvedV1` (Contracts) | La corrección, el trabajador, la jornada y el estado, para que Notificaciones avise al trabajador (BLK-F1-021). El recálculo sale de los eventos del propio cambio (`WorkdayInputsChangedV1`, `PunchRecordedV1` o los de un cambio de estado). |
| Detalle | `Corrections/GetCorrection.cs` | El paso de la línea de tiempo lleva `evidence` (el texto de la nota, mientras no se suprima) junto a `note`. |
| Contrato | `openapi/v1.json`, `packages/api-client` | La operación y sus esquemas, con el cliente de Orval regenerado. TST-050 tiene su fixture (una corrección `Rejected`), y `Corrections_Resolve` está en la lista de SEC-003. |

### Decisiones y `SUPUESTO:`

- **Decisión del dueño `PA-019-2` = (b) "Evidencia en texto"** (7-dic-2026): evidencia temporal en texto, con su `SUPUESTO`, hasta los adjuntos de BLK-F2-010.
- `SUPUESTO:` **La evidencia en texto es una nota propia** (`time.PunchNote`, tipo `ResolutionEvidence`, en `PunchCorrectionEvent.EvidenceNoteId`). Se puede suprimir como cualquier nota, y su compromiso entra a la cadena (`evidenceCommitment`). `evidenceSha256` va nulo hasta que haya un archivo. El cuerpo lleva `evidenceText`, obligatorio y de hasta 1,000 caracteres (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El cuerpo no tiene `evidenceAttachmentId` hasta BLK-F2-010.** Un cuerpo que lo manda se rechaza (400) como cualquier miembro desconocido. Así no nombra un recurso que la suite de aislamiento (TST-050) tendría que encontrar en otro tenant (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`evidenceCommitment` entra al cuerpo de `CorrectionResolved`**, aunque 06 §5.3 no lo nombra: sin él, la cadena no probaría la evidencia en texto. La IP y la reautenticación quedan en el evento append-only, no en la cadena, igual que 06 §5.3 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Quién lo ve y en qué orden responde.** La corrección es visible para RH cuyo alcance de `Correction.Resolve` contiene al trabajador y para la administración. Para cualquier otro da 404 (07 §2.3). RH que es el trabajador afectado da 403 `ConflictOfInterest` (RN-164). El orden es alcance, estado, reautenticación (siempre: 07 §2.2 nombra "resolver correcciones") y dónde cae un `AddPunch`. Así la autenticación se pide solo cuando el paso es posible (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Nada se mete entre el rechazo y la resolución.** Una propuesta nueva reemplaza a la corrección `Rejected` o `NoResponse` del mismo marcaje (RN-160). Mientras esta conserve su estado, es la última de su marcaje, y su resolución se aplica encima de las demás en el orden de RN-162 (`PREGUNTA ABIERTA`). 19h-4 lo matiza: una contrapropuesta del trabajador queda ligada a la corrección `Rejected`, y mientras espera, la resolución da 409 (§14.5).
- `SUPUESTO:` **El indicador `CorrectionWithoutConsent` y la notificación quedan fuera de esta parte.** El tablero de cumplimiento calcula el indicador del estado `EmployerResolved`. La notificación al trabajador con la justificación (07) la manda el consumidor de `CorrectionResolvedV1` (BLK-F1-021). Por eso RF-COR-005 todavía no se declara cumplido (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La web no manda id de dispositivo**, así que `DeviceId` queda nulo en el evento (`PREGUNTA ABIERTA`).
- **Las listas leen los nombres y las zonas por lote** (MINOR de [#265](https://github.com/Eduard0corona/ChecadorDigital/pull/265)). `ITenantMembers.FindManyAsync` resuelve todos los nombres de una página con una sola consulta en `Jornada.Api` (la implementación por omisión recorre `FindAsync`, así que los dobles de prueba no cambian). Las zonas de los marcajes que crearon los `AddPunch` aceptados de la página salen de una sola lectura (`CorrectionReads.CreatedZonesAsync`); solo un `AddPunch` pendiente lee la organización en su instante. El contrato y las respuestas no cambian.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-164, D14, RN-162, 05 §5.5, 07 §2.2 (RH resuelve un `ChangeTime` rechazado: la respuesta y su repetición con la llave, las filas, el evento con IP y reautenticación, las dos notas, la auditoría, el cuerpo en la cadena verificada, el valor vigente con `IsDisputed`, los eventos `[CorrectionResolvedV1, WorkdayInputsChangedV1]`, la línea de tiempo del detalle con la nota y la evidencia; un segundo intento da 409) | `CorrectionResolutionTests.RN_164_HR_resolves_a_rejected_change_of_time_with_its_justification_and_evidence_and_the_value_in_force_is_in_dispute` |
| RN-164, D14, RN-163, 05 §5.5 (un `AddPunch` sin respuesta, `NoResponse` por el job, se resuelve como un marcaje nuevo en disputa que RH registró, con la cadena `[PunchRecorded, CorrectionProposed, CorrectionResponded, CorrectionResolved, PunchRecorded]` y los eventos `[CorrectionResolvedV1, PunchRecordedV1, WorkdayInputsChangedV1]`) | `CorrectionResolutionTests.RN_164_an_added_punch_the_worker_did_not_answer_is_resolved_as_a_new_punch_in_dispute_chained_after_the_resolution` |
| RN-164, RN-187, SEC-002, SEC-003, SEC-028, SEC-029, 07 §1.4, §2.2 y §2.3 (la forma por campo sin repetir el texto, miembros desconocidos y `evidenceAttachmentId`, 428 sin llave, el trabajador 403, RH fuera de alcance 404, `PendingEmployee` 409, `ConflictOfInterest` del administrador que es el trabajador, 401 con reto que no deja nada y dos a la vez dan 200 y 409) | `CorrectionResolutionTests.A_resolution_is_refused_without_its_texts_out_of_reach_of_its_own_record_before_the_worker_answered_and_without_a_recent_authentication` |
| RN-164 (la forma de la justificación y la evidencia, incluido el sustituto solitario, que no sobrevive a JSON) | `ResolveCorrectionValidatorTests` (tres pruebas) |
| RN-187, 06 (el esquema: `Rejected` y `NoResponse` → `EmployerResolved` con nota y evidencia; una evidencia que no existe se rechaza; la misma nota de evidencia en dos eventos da 2601 `UQ_PunchCorrectionEvent_EvidenceNoteId`) | `PunchCorrectionSchemaTests.RN_187_the_events_take_each_first_event_and_each_transition_by_its_part_and_refuse_any_other` |
| SEC-002, SEC-003 (TST-050: aislamiento y permisos de `Corrections_Resolve`) | `Tst050Tests` |
| RN-162 (`accept` sigue igual con la aplicación compartida) | `CorrectionAcceptanceTests` (sin cambios, en verde) |

### Pruebas

- `Jornada.Modules.TimeTracking.Tests` en verde (457) y `Jornada.ArchitectureTests` en verde (221).
- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `CorrectionResolutionTests`, `PunchCorrectionSchemaTests`, `CorrectionAcceptanceTests`, `CorrectionAnswerTests`, `CorrectionDeadlineJobTests`, `CorrectionDetailTests`, `CorrectionListTests`, `CorrectionProposalTests` y `Tst050Tests`. La suite completa corre en CI.

### Cambios a docs propuestos

- **06 §5.3 `CorrectionResolved`:** agregar `evidenceCommitment` (el compromiso de la evidencia en texto, mientras no haya adjunto).
- **06 ENT-PunchCorrectionEvent:** `EvidenceNoteId` uid? (FK a `PunchNote`, único), y la evidencia de `EmployerResolved` es el adjunto o esa nota. **06 ENT-PunchNote:** el tipo `ResolutionEvidence`.
- **07 API-Corrections `resolve`:** el cuerpo lleva `evidenceText` hasta BLK-F2-010, y `evidenceAttachmentId` entra con los adjuntos.

### Rollback

Revertir el PR. La migración solo agrega (expand): la columna `EvidenceNoteId`, su índice y su FK, y amplía dos `CHECK`. El código anterior no las usa. Una corrección ya resuelta conserva su estado `EmployerResolved`, sus notas y su entrada en la cadena, porque son append-only. El código anterior la muestra en la lista y en el detalle sin el paso de evidencia.

## 14. Solicitud del trabajador y su aprobación (parte 19h)

El dueño eligió la rebanada mínima del puerto de ADR-020 (`PA-019-1` = a): un solo nivel en `req.ApprovalStep`, los mensajes del puerto, el proveedor del sujeto, la bandeja y la decisión. La ruta multinivel, la delegación, el escalamiento y las rutas configurables siguen en BLK-F2-004. Se entrega en cinco PR:

1. **19h-1 — el puerto y la bandeja** (§14.1): los contratos de `Requests.Contracts.Approvals` (`OpenApprovalV1`, `IApprovalSubjectProvider`); el esquema `req` con `req.ApprovalStep`; el consumidor de `OpenApprovalV1`, que abre un paso de un nivel para el jefe directo o para RH según `P.Correction.employee_request_approver` (RN-161, RN-200, A-2); el proveedor de TimeTracking para `PunchCorrection`; y `GET /approvals/inbox`.
2. **19h-2 — la solicitud** (§14.2): `POST /corrections` del trabajador (origen `Employee` → `PendingApproval`, ventana de RN-166 con `CorrectionWindowExpired`), que escribe `OpenApprovalV1` en la misma transacción (ADR-020), y `CancelApprovalV1` para el paso de una solicitud reemplazada.
3. **19h-3a — la decisión** (§14.3): `POST /approvals/{stepId}/approve` (con `changes` = contrapropuesta) y `/reject` (comentario obligatorio), `req.RequestNote`, `ApprovalDecidedV1` e `IApprovalSubjectValidator`, con el validador de TimeTracking que revisa la corrección y la contrapropuesta antes de decidir.
4. **19h-3b — aplicar la decisión** (§14.4): el consumidor de `ApprovalDecidedV1` en TimeTracking (`Accepted`, `Withdrawn` con una `PendingEmployee` ligada, `Rejected`).
5. **19h-4 — la contrapropuesta del trabajador** (§14.5): el rechazo con contrapropuesta de una propuesta del empleador (RN-187: `Rejected` y una `PendingApproval` ligada).


### 14.1 El puerto y la bandeja (parte 19h-1)

ADR-020 define el puerto `Requests.Contracts.Approvals`: el módulo dueño del sujeto escribe `OpenApprovalV1` en la misma transacción que lo crea, Requests congela la ruta y abre el primer paso, y la bandeja unificada lee solo `req.ApprovalStep` (06 ENT-ApprovalStep, I-3). En esta parte nadie envía todavía el mensaje: lo escribirá `POST /corrections` del trabajador (19h-2). Las pruebas lo envían por el outbox como lo hará TimeTracking.

| Qué | Dónde | Cómo |
|---|---|---|
| Contratos del puerto | `Requests.Contracts/Approvals/OpenApprovalV1.cs`, `IApprovalSubjectProvider.cs` | `OpenApprovalV1` (07 §5.2) con módulo, tipo, sujeto, trabajador, tipo de ruta, solicitante y fechas: solo ids, enumeraciones y fechas. `IApprovalSubjectProvider` da la tarjeta (`SummaryJson`) de un sujeto del tenant en curso, o nulo si no existe. TimeTracking referencia solo ese espacio de nombres (regla de arquitectura `.Port`), y Requests nunca referencia `TimeTracking.Contracts`. |
| Esquema `req` | `Persistence/RequestsDbContext.cs`, migración `ApprovalSteps`, `RequestsSchemaMigration` (orden 80, después de `att`, como 06 §9.1) | `req.ApprovalStep` con las columnas de 06 más la auditoría `[C]`. Los `CHECK` de los vocabularios, el nivel ≥ 1, la coherencia del asignado, que el asignado nunca sea el trabajador (RN-201), la decisión completa e `ISJSON`. Los dos índices filtrados de 06, el índice por sujeto y un único filtrado de un paso pendiente por sujeto. Clase `Mutable` (el estado avanza; las decisiones quedan en `RequestNote` y en la auditoría, 19h-3), con RLS por `TenantId`. |
| Ruta del primer nivel | `Approvals/ApprovalRoute.cs` | `P.Correction.employee_request_approver` en la fecha del sujeto: `direct_manager` con jefe directo vigente (`IOrganizationQueries.GetDirectManagerAsync`, nuevo) que no sea el trabajador → `DirectManager`; en otro caso → `HrOfScope` (RN-161, RN-200, A-2). Vence 48 horas después de abrirse. |
| Consumidor | `Approvals/OpenApprovalConsumer.cs` (solo el Worker, `AddRequestsWorker`) | Idempotente por sujeto. Descarta y registra solo el motivo (`EventId` 1901) un mensaje fuera del puerto, sin fecha o cuyo sujeto ya no existe. Un tipo sin proveedor es una falla del despliegue: la entrega falla y se reintenta. |
| Tarjeta de una corrección | `TimeTracking/Corrections/CorrectionApprovalSubject.cs` | El proveedor de `PunchCorrection`: tipo, jornada, marcaje, su valor vigente con su hora local, los valores propuestos con la hora local, el motivo del catálogo y `isExtemporaneous`. Nunca el texto del motivo. |
| Bandeja | `Approvals/ApprovalInbox.cs`, `Approvals/ApprovalEndpoints.cs` (`Approvals_Inbox`) | `GET /api/v1/approvals/inbox` con `Approval.Decide` (MGR T, HR O, ADM A). Los pasos pendientes del jefe que es la persona y los de RH de su alcance, nunca los de la propia persona. Ordenados por `dueAt` y luego por id, en páginas con cursor (1–200, 50 por omisión) y filtros `subjectType`, `dueToday` y `escalated`. Cada elemento lleva la forma de 07 (`etag` incluido) y la respuesta lleva un `ETag` débil: con `If-None-Match` da 304. |
| Contrato | `openapi/v1.json`, `packages/api-client` | La operación y sus esquemas, con el cliente de Orval regenerado. TST-050 tiene su fixture (vacío: la bandeja no recibe ids). |

#### Decisiones y `SUPUESTO:`

- **Decisión del dueño `PA-019-1` = (a) "Rebanada del puerto"** (7-dic-2026): un solo nivel; la ruta multinivel, la delegación, el escalamiento y las rutas configurables siguen en BLK-F2-004.
- `SUPUESTO:` **El paso vence 48 horas naturales desde la solicitud** (la hora del mensaje `OpenApprovalV1`, no la de su entrega). RN-203 pide 48 h laborables con destino RH, que llegan con el calendario del aprobador y el escalamiento de BLK-F2-004; 48 h naturales vencen antes (una solicitud del viernes a las 17:00 vence el domingo y no el martes). Nada escala todavía: `dueAt` solo ordena la bandeja (`PREGUNTA ABIERTA`). **Alineado con la resolución del dueño del 19-dic-2026** (`PA-F2-004-3` = (a), nota de BLK-F2-004 §14): "48 h laborables" no son dos días hábiles sino 48 horas efectivas del horario del aprobador en su zona IANA, sin festivos aplicables, y sin horario el respaldo L–V 09:00–18:00 (03 RN-203). Con ese respaldo, una solicitud del viernes 8-ene-2027 a las 17:00 vence el lunes 18-ene-2027 a las 11:00, no el martes siguiente. La ventana natural de 48 h de esta parte sigue en `main` hasta que la reemplace la regla de la ruta en la parte 4j de BLK-F2-004.
- `SUPUESTO:` **Un sujeto abre un solo paso, cualquiera que sea su estado.** Una contrapropuesta del trabajador es una corrección nueva, y por lo tanto un sujeto nuevo (19h-4). El único filtrado protege contra dos entregas a la vez (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Sin política, sin jefe vigente o con un jefe que es el propio trabajador, el paso va a RH del alcance** (A-2, RN-201) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La tarjeta no lleva texto libre** (05 §3.4: el puerto solo cruza ids, códigos, fechas y horas). El texto del motivo está en el detalle de la corrección y estará en el del paso (19h-3) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **RH del alcance ve todos los pasos pendientes de los trabajadores que alcanza, también los asignados a un jefe**, porque puede reasignar o resolver cualquier solicitud de su alcance (A-4, 19h-3). Mientras no haya escalamiento (BLK-F2-004), así ningún paso espera donde nadie lo ve: ni el de un jefe sin usuario o sin el permiso ni el de un administrador que además es jefe directo. El jefe ve los pasos asignados a su registro de empleado cuando tiene `Approval.Decide` con su equipo (T) o con todo el tenant (A). El jefe no se lee del alcance, porque un alcance de todo el tenant absorbe el del equipo. 06 ENT-ApprovalStep dice que "la bandeja del jefe consulta ambos más los pasos `HrOfScope` de su alcance". Aquí un jefe que no es RH no ve los pasos de RH: tendría `allowedActions` que no puede ejercer, y la política `hr_of_scope` dejaría de significar que decide RH (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`dueToday` son las próximas 24 horas** (07 no dice en qué zona es "hoy"), y `escalated=true` no da ningún paso hasta BLK-F2-004 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Todavía no hay `ApprovalStepOpenedV1`** ni notificación al aprobador (RN-200). La notificación llega con BLK-F1-021 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El `ETag` de la página es débil**: los primeros 12 bytes del SHA-256 de los pasos, sus versiones y el cursor. El nombre del trabajador no entra (`PREGUNTA ABIERTA`).

#### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-161, RN-200, ADR-020, UX-051, RN-206, A-4, 07 API-Approvals (un `OpenApprovalV1` entregado dos veces abre un paso del jefe directo con su fila; la bandeja del jefe lo muestra con su trabajador, iniciales, tarjeta sin texto libre, `dueAt`, acciones, `batchApprovable` falso y `etag`; 304 con `If-None-Match`; RH del centro y la administración también lo ven, RH de otro centro no; el trabajador 403) | `ApprovalInboxTests.RN_161_a_correction_waits_for_the_direct_manager_of_its_worker_once_with_its_card_and_HR_of_its_scope_sees_it_as_well` |
| RN-161, A-2 (un administrador que es jefe directo del trabajador ve el paso asignado a él aunque su alcance sea todo el tenant, y RH del centro también) | `ApprovalInboxTests.RN_161_an_administrator_who_is_the_direct_manager_of_the_worker_sees_the_step_assigned_to_them` |
| A-2, RN-201, 07 §1.5 (sin jefe, RH de cada centro ve el paso de su trabajador y la administración ambos, nunca el suyo, que sí existe; páginas con cursor y un cursor de otra búsqueda rechazado; filtros `subjectType`, `dueToday` y `escalated`; los 400 por campo) | `ApprovalInboxTests.RN_201_without_a_manager_HR_of_its_scope_decides_never_about_itself_in_pages_with_a_cursor` |
| ADR-020 (un sujeto que no existe, y uno que existe pero sin fecha o de un módulo fuera del puerto, se descartan sin reintento; el mismo sujeto con su fecha y su módulo sí abre su paso) | `ApprovalInboxTests.A_command_its_route_cannot_keep_is_dropped_and_not_retried` |
| SEC-003 (un administrador de otro tenant no ve los pasos de este; un `OpenApprovalV1` de otro tenant que nombra una corrección de este se descarta sin abrir nada allá) | `ApprovalInboxTests.SEC_003_an_administrator_of_another_tenant_sees_no_step_and_a_command_of_it_naming_a_subject_of_this_one_is_dropped` |
| SEC-002, SEC-003 (TST-050: aislamiento y permisos de `Approvals_Inbox`) | `Tst050Tests` |
| RN-201, A-1, 06 ENT-ApprovalStep (cada clase de asignado con su id y nunca el propio trabajador, el vocabulario de 06, una decisión con quién y cuándo, el JSON de la tarjeta y de la decisión: cualquier otra forma da 547) | `ApprovalStepSchemaTests.RN_201_the_table_takes_each_kind_of_assignee_with_its_id_and_refuses_any_other_shape_whoever_writes_it` |
| ADR-020 (un solo paso pendiente por sujeto aunque dos entregas lleguen a la vez: el único filtrado da 2601; un paso cerrado al lado sí entra) | `ApprovalStepSchemaTests.A_subject_has_one_pending_step_even_when_two_deliveries_race_and_a_closed_step_beside_it_is_fine` |
| SEC-002, TST-049 (un paso de otro tenant da 33504 al escribirlo o moverlo, B no lo ve, no lo cambia ni lo borra, y sin `SESSION_CONTEXT` no se ve nada) | `ApprovalStepSchemaTests.SEC_002_a_step_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen` |
| 06 §9.1, RLS (el esquema `req` en el migrador, su clase de tabla y su RLS) | `MigrationsModelTests`, `OidcClientRegistrationTests`, `RlsCoverageTests` |

#### Pruebas

- `Jornada.ArchitectureTests` (221), `Jornada.Modules.TimeTracking.Tests` (457), `Jornada.Modules.Attendance.Tests` (331), `Jornada.Modules.Organization.Tests` (529) y `Jornada.Api.Tests` (206) en verde.
- `Jornada.IntegrationTests` en local con SQL Server 2022, en verde: `ApprovalInboxTests`, `MigrationsModelTests`, `OidcClientRegistrationTests`, `RlsCoverageTests` y `Tst050Tests`. `ApprovalStepSchemaTests` y la suite completa corren en CI.

#### Cambios a docs propuestos

- **06 ENT-ApprovalStep:** el único filtrado `(TenantId, SubjectType, SubjectId) WHERE Status = 'Pending'`, la auditoría `[C]` en la lista de columnas y la lectura de "la bandeja del jefe": quien es jefe ve los pasos asignados a él, y RH ve todos los pasos pendientes de su alcance (A-4).
- **07 API-Approvals:** `limit` y `cursor` en `GET /approvals/inbox`, la respuesta `{items, nextCursor}` y el `ETag` débil de la página.

#### Rollback

Revertir el PR. La migración solo crea el esquema `req` y su tabla (expand), y nada fuera de Requests la lee. Los pasos ya abiertos se quedan en la tabla sin efecto sobre las correcciones, porque ningún módulo consume todavía `ApprovalDecidedV1`.


### 14.2 La solicitud del trabajador (parte 19h-2)

El trabajador pide una corrección de su propio registro con la misma ruta que usa el empleador para proponer: `POST /corrections` (07 API-Corrections; RN-187 "Solicitud"). La corrección nace `PendingApproval` con origen `Employee`, sin plazo de respuesta, y la misma transacción escribe `OpenApprovalV1` en el outbox. Requests abre así el paso de §14.1 (ADR-020). Nadie decide todavía el paso: la decisión llega en 19h-3.

| Qué | Dónde | Cómo |
|---|---|---|
| Permiso de la ruta | `Permissions.CorrectionCreate`, `PermissionMatrix` | `Correction.Create` (S Employee; MGR T si política; O HrGeneralist; A TenantAdmin) solo autoriza la ruta de `POST /corrections` y `POST /corrections/simulate`. El alcance sale de `Correction.RespondOwn` para el propio registro (la persona como trabajador) y de `Correction.Propose` para los demás. `EmployeeScope.Union` colapsa a `WholeTenant` y pierde el registro propio, así que la ruta no puede tener un solo permiso con S y O a la vez. |
| Quién pide y quién propone | `Corrections/CorrectionReach.cs` (`ProposerScope.Self`), `CorrectionEndpoints.CreatorScopeAsync` | El registro propio, cuando la persona tiene `Correction.RespondOwn`, es una solicitud (`Employee`) aunque el alcance de RH también lo alcance (RN-201). El registro de otro trabajador es una propuesta del empleador, como en 19c-2. Sin `RespondOwn`, el registro propio sigue siendo `ConflictOfInterest`. `request-invalidation` de la bandeja sigue sin `Self`. |
| Ventana de RN-166 | `Corrections/ProposeCorrection.cs` | Una solicitud cuya jornada es anterior a `hoy − employee_request_window_days`, con "hoy" en la zona del trabajador, se rechaza con 422 `CorrectionWindowExpired` y no se guarda nada. RH sigue proponiendo fuera de la ventana. |
| Estado y plazo | `ProposeCorrection.cs`, `CorrectionProposalResult` | `CorrectionMachine.Start(Employee)` → `PendingApproval` con el evento `Requested` del `Proposer`. `ResponseDueAtUtc` queda nulo (no espera al trabajador) y `responseDueAt` es nulo en la respuesta. La auditoría registra `CorrectionRequested`. |
| Reemplazo (RN-160) | `ProposeCorrection.cs` | Una solicitud nueva del trabajador, o una propuesta de RH, retira la solicitud abierta del mismo marcaje como hasta ahora. Si la retirada estaba `PendingApproval`, el outbox lleva también `CancelApprovalV1` (`Superseded`) antes de `CorrectionProposedV1`. Si el marcaje ya tiene una propuesta del empleador abierta, la solicitud se rechaza con 409 `CorrectionAlreadyOpen` y un mensaje que pide responderla. |
| Cancelar el paso | `Requests.Contracts/Approvals/CancelApprovalV1.cs`, `Requests/Approvals/CancelApprovalConsumer.cs` (solo el Worker) | `CancelApprovalV1 {subjectType, subjectId, reason}` es el comando de ADR-020 (07 §5.2), con `reason` como enumeración (por ahora solo `Superseded`). El paso pendiente del sujeto pasa a `Cancelled` con su `UpdatedAtUtc`, sin decisión. Sin paso, o con uno ya cancelado, no hace nada. Un valor fuera de la enumeración se descarta y se registra solo el motivo (`EventId` 1902). |
| Tarjeta | `Corrections/CorrectionApprovalSubject.cs` | El proveedor solo da la tarjeta de una corrección que sigue `PendingApproval`. Si un `OpenApprovalV1` llega después de que su corrección fue reemplazada, no abre paso (`NoSubject`). Así, el orden de llegada de `CancelApprovalV1` y `OpenApprovalV1` no deja pasos huérfanos. |
| Contrato | `openapi/v1.json`, `packages/api-client` | El resumen y la descripción de `Corrections_Create` y `Corrections_Simulate`, `x-permission` `Correction.Create` y `responseDueAt` anulable en `CorrectionProposalResult` (también en la respuesta de `request-invalidation`, que comparte el registro y siempre lo lleva). Cliente de Orval regenerado. |
| MINOR de [#262](https://github.com/Eduard0corona/ChecadorDigital/pull/262) | `CorrectionDeadlineJobTests`, `CorrectionDeadlineTests` | Un paso de vencimiento y uno de recordatorio corridos en el alcance de otro tenant sobre una propuesta real vencida no hacen nada (RLS), y no se reprograma nada. Un caso en `America/Tijuana` que cruza el cambio de horario de marzo de 2027 fija el instante de los recordatorios según el `SUPUESTO` de `ReminderAt`. |
| MINOR de [#269](https://github.com/Eduard0corona/ChecadorDigital/pull/269) | `ApprovalInboxTests` | La prueba de SEC-003 aparta el comando que escribió la solicitud y entrega solo el de otro tenant. Así distingue un descarte allá de una deduplicación aquí: si corriera en este tenant, abriría el paso. Los descartes "sin fecha" y "fuera del puerto" usan una solicitud real que espera su aprobación, cuyo propio comando también se aparta. |

#### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`Correction.Create` es un permiso de ruta.** 07 §2.3 tiene una fila "Correcciones" con S (aceptar, rechazar, solicitar), T (proponer si política), O y A. La matriz la transcribe con `Correction.RespondOwn` (S) y `Correction.Propose` (T, O, A). La ruta que hace ambas cosas necesita un permiso con todos esos roles, y el alcance real sale de los otros dos (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El registro propio de quien tiene `Correction.RespondOwn` es siempre una solicitud,** también cuando la persona es RH o administración y su alcance la incluye. Así nunca se aprueba a sí misma y la solicitud sigue la ruta de RN-161 (RN-201) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La ventana de RN-166 cuenta días naturales en la zona del trabajador** y todavía no rechaza jornadas de periodos cerrados (BLK-F3-001), así que `isExtemporaneous` sigue falso. Las objeciones de RN-169 llegan con BLK-F2-005 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`OpenApprovalV1` y `CancelApprovalV1` van al outbox en la transacción de la corrección** (ADR-020), en el orden en que deben consumirse: primero la cancelación del paso reemplazado y después la apertura del nuevo. ADR-020 no enumera los valores de `reason`: el único por ahora es `Superseded`, una solicitud reemplazada (RN-160) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Solo una corrección `PendingApproval` tiene tarjeta.** Un paso no se abre para una solicitud que ya no espera aprobación (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La acción de auditoría de una solicitud es `CorrectionRequested`,** distinta de `CorrectionProposed` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El trabajador no retira su solicitud en esta parte,** salvo cuando la reemplaza con otra (RN-160). `withdraw` sigue siendo del proponente del empleador o de RH, como en 19d (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una solicitud rechazada por su aprobador todavía impide pedir otra sobre el mismo marcaje** ("solo RH puede proponer de nuevo"). En 19h-3, cuando exista el rechazo de un aprobador, el filtro de correcciones sin resolver dejará fuera las `Rejected` de origen `Employee` (`PREGUNTA ABIERTA`). 19h-3b lo hace (§14.4).
- `SUPUESTO:` **El paso de un jefe directo no se reasigna todavía cuando cambia el jefe** (RN-205, MINOR de [#269](https://github.com/Eduard0corona/ChecadorDigital/pull/269)). Reasignarlo al nuevo jefe desde la fecha efectiva llega con el consumidor del cambio de jefe en BLK-F2-004, junto con la ruta multinivel. Hasta entonces el jefe anterior lo sigue viendo, y RH del alcance lo ve y puede resolverlo (A-4). Un cambio ya programado cuando el paso se abre tampoco se cubre (`PREGUNTA ABIERTA`: ¿la bandeja y la decisión deben comprobar ya que el asignado sigue siendo el jefe vigente?).

#### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-187 "Solicitud", RN-161, ADR-020, 07 API-Corrections (simulación y solicitud del propio registro → 201 `PendingApproval` sin plazo, reintento con la misma llave; fila, evento `Requested`, vista, cadena verificada, `CorrectionProposedV1` y `OpenApprovalV1` en el outbox, auditoría `CorrectionRequested`; el paso de RH y su bandeja; el registro de otro trabajador da 404) | `CorrectionRequestTests.RN_187_the_worker_requests_a_change_of_their_own_record_which_waits_for_its_approver_and_opens_its_step` |
| RN-166 (422 `CorrectionWindowExpired` fuera de la ventana, sin guardar nada; el último milisegundo del día en que la jornada cumple 30 días, en la zona del trabajador, todavía entra; RH propone fuera de la ventana y su propuesta reemplaza la solicitud) | `CorrectionRequestTests.RN_166_the_worker_requests_only_workdays_of_their_window_and_HR_proposes_outside_it` |
| RN-160, ADR-020 (la solicitud nueva retira la anterior y cancela su paso, idempotente; la propuesta de RH retira la solicitud y cancela su paso; el trabajador recibe 409 frente a una propuesta abierta) | `CorrectionRequestTests.RN_160_a_new_request_or_a_proposal_of_HR_replaces_a_request_and_cancels_its_step_and_the_worker_answers_a_proposal_instead` |
| RN-201 (RH que también es trabajador pide como trabajador) | `CorrectionRequestTests.RN_201_HR_who_is_also_a_worker_asks_for_a_correction_of_their_own_record_as_its_worker` |
| RN-161, RN-200, A-2, ADR-020 (los pasos ahora los abre la solicitud real; un proveedor por tipo de sujeto; una propuesta del empleador no abre paso) | `ApprovalInboxTests` (todas sus pruebas) |
| SEC-003, ADR-020 (MINOR de [#269](https://github.com/Eduard0corona/ChecadorDigital/pull/269): con el comando de la solicitud apartado, el de otro tenant que la nombra no abre nada en ningún tenant; los descartes sin fecha o fuera del puerto se prueban sobre una solicitud real que espera su aprobación, y después el comando bien formado abre su paso) | `ApprovalInboxTests.SEC_003_an_administrator_of_another_tenant_sees_no_step_and_a_command_of_it_naming_a_subject_of_this_one_is_dropped`, `ApprovalInboxTests.A_command_its_route_cannot_keep_is_dropped_and_not_retried` |
| RN-201 (sin `RespondOwn`, el registro propio sigue siendo `ConflictOfInterest`) | `CorrectionProposalTests.A_proposal_is_refused_without_its_reason_or_its_key_on_the_own_record_with_an_objection_case_and_to_a_worker` |
| 07 §2.3 (la fila de `Correction.Create` y su condición "si política") | `PermissionMatrixTranscriptionTests`, `PermissionMatrixTests.SEC_028_every_condition_of_a_cell_is_where_07_puts_it_and_nowhere_else` |
| RN-163, aislamiento (MINOR de [#262](https://github.com/Eduard0corona/ChecadorDigital/pull/262): un paso en el alcance de otro tenant no hace nada) | `CorrectionDeadlineJobTests.RN_163_a_proposal_that_no_longer_waits_for_the_worker_gets_no_step_and_a_step_of_one_answered_meanwhile_changes_nothing` |
| RN-163 (MINOR de [#262](https://github.com/Eduard0corona/ChecadorDigital/pull/262): recordatorios a través del cambio de horario) | `CorrectionDeadlineTests.Across_a_change_of_hour_the_reminders_count_whole_days_back_from_the_deadline_so_they_come_an_hour_off_midnight` |
| SEC-002, SEC-003 (TST-050 de `Corrections_Create` y `Corrections_Simulate` con el permiso nuevo) | `Tst050Tests` |

#### Pruebas

- `Jornada.SharedKernel.Tests` (415), `Jornada.Modules.TimeTracking.Tests` (458), `Jornada.ArchitectureTests` (221), `Jornada.Application.Tests` (97) y `Jornada.Api.Tests` (`HostsSmokeTests`, `ScopeAuthorizationTests` y las de OpenAPI) en verde en local.
- `Jornada.IntegrationTests` (`CorrectionRequestTests`, `ApprovalInboxTests`, `CorrectionProposalTests`, `CorrectionDeadlineJobTests` y `Tst050Tests`) corren en CI: en este entorno ya no hay Docker.

#### Cambios a docs propuestos

- **07 §2.3:** el permiso de ruta `Correction.Create` en la fila "Correcciones" (S, T si política, O, A), separado del alcance que dan `Correction.RespondOwn` y `Correction.Propose`.
- **07 §5.2:** los campos de `CancelApprovalV1` en su propia fila (`subjectType`, `subjectId`, `reason`, como ADR-020), separados de los de `OpenApprovalV1`, y los valores de `reason` (`Superseded` para un sujeto reemplazado).
- **07 API-Corrections:** `responseDueAt` anulable en la respuesta de `POST /corrections` (nulo para una solicitud `PendingApproval`).

#### Rollback

Revertir el PR. No hay migración: el estado `Cancelled` ya está en el `CHECK` de `req.ApprovalStep` (§14.1). Las solicitudes ya guardadas quedan `PendingApproval` con su paso, sin efecto sobre los marcajes hasta 19h-3, y RH puede reemplazarlas con una propuesta.

### 14.3 La decisión de un paso (parte 19h-3a)

Quien tiene asignado un paso pendiente, o RH de su alcance (A-4), lo aprueba o lo rechaza desde la bandeja (07 API-Approvals). Antes de guardar nada, el módulo del sujeto revisa que siga esperando la decisión y que los `changes` sean válidos (`IApprovalSubjectValidator`, ADR-020). Requests guarda la decisión en el paso, el comentario aparte en `req.RequestNote` y publica `ApprovalDecidedV1`. TimeTracking la aplicará a la corrección en 19h-3b.

| Qué | Dónde | Cómo |
|---|---|---|
| Contratos del puerto | `Requests.Contracts/Approvals/ApprovalDecidedV1.cs`, `IApprovalSubjectValidator.cs` | `ApprovalDecidedV1 {stepId, subjectType, subjectId, decision, final, decisionPayloadJson, decidedByUserId, decidedAt}`: los campos de ADR-020 más quién y cuándo, para que el módulo registre a su actor. `IApprovalSubjectValidator.ValidateAsync` recibe el sujeto, la decisión y los `changes`, y devuelve un `ApprovalSubjectVerdict`: el error que la detiene, o la admisión con los `changes` reescritos en su forma canónica a partir de los valores validados. |
| Rutas | `Approvals/ApprovalEndpoints.cs` | `POST /approvals/{stepId}/approve` (`Approvals_Approve`, cuerpo `{comment, changes}`) y `POST /approvals/{stepId}/reject` (`Approvals_Reject`, cuerpo `{comment}`), con `Approval.Decide`, `Idempotency-Key` obligatoria e `If-Match` opcional con el `etag` de la bandeja (412 `ConcurrencyConflict` si cambió). La respuesta es el paso decidido con su `etag` nuevo, que también va en el encabezado `ETag`. Un miembro desconocido en el cuerpo da 400. |
| Quién decide | `Approvals/DecideApproval.cs` (`ReachesAsync`) | El jefe del paso `DirectManager`/`ManagerOfManager` asignado a su registro (T), o RH cuyas unidades (O) o el tenant completo (A) alcanzan al trabajador, sea cual sea el asignado (A-4). Fuera de eso, o con un paso que no existe, 404. La persona que es el trabajador del paso recibe 403 `ConflictOfInterest` (RN-201). Un paso ya decidido o cancelado da 409 `RequestAlreadyResolved` (RN-203), también cuando dos decisiones compiten (la versión de la fila). |
| Validación del cuerpo | `DecideApprovalValidator` | El comentario tiene hasta 1,000 caracteres y es UTF-16 bien formado. El rechazo exige un comentario no vacío (RN-182, RN-184). `changes` es un objeto o nulo. Los mensajes van en es-MX y nunca repiten lo enviado. |
| Revisión de TimeTracking | `TimeTracking/Corrections/CorrectionApprovalValidator.cs` | La corrección debe seguir `PendingApproval`; si un reemplazo la retiró antes de que llegara su `CancelApprovalV1`, 409 `RequestAlreadyResolved`. Una contrapropuesta (`changes.proposed`, RN-187) conserva el tipo, el marcaje y la jornada de la solicitud y pasa por las reglas de `POST /corrections`: la forma de su tipo, que cambie el valor vigente, la ventana de la jornada y la secuencia (422 `CorrectionInvalidSequence`). Los errores de campo se informan bajo `changes.proposed.*`. Una contrapropuesta igual a la solicitud, o para una invalidación, da 400. |
| Decisión | `DecideApproval.cs` | En una transacción: el paso pasa a `Approved` o `Rejected` con `DecidedByUserId`, `DecidedAtUtc` (reloj del servidor) y `DecisionPayloadJson` (los `changes` canónicos que devolvió el módulo, nunca el texto tal como llegó); la nota del comentario; `ApprovalDecidedV1` (`final` = verdadero: un solo nivel) en el outbox; y la auditoría `ApprovalApproved`/`ApprovalRejected` al final, con el sujeto, el trabajador y `withChanges`, sin el comentario. |
| Nota del comentario | `Persistence/RequestNote.cs`, migración `RequestNotes` | `req.RequestNote` con la forma de `time.PunchNote` (06 ENT-PunchNote): texto, sal de 32 bytes y compromiso `HMAC-SHA256(sal, UTF-8(texto))`, autor, fecha, retención y supresión. Clase `Suppressible`, con RLS por `TenantId` y el índice agrupado por paso. El paso guarda su `NoteId`. |
| Contrato | `openapi/v1.json`, `packages/api-client` | Las dos operaciones con su resumen y descripción en es-MX, `x-permission` `Approval.Decide` y los errores 400, 403, 404, 409, 412 (y 422 al aprobar). Cliente de Orval regenerado. |
| TST-050 | `Tst050/OperationFixtures.cs`, `TestDatabase.AddApprovalStepAsync`, `TestDatabase.AddCorrectionAsync` | Un paso de RH sobre una solicitud sembrada del trabajador en `PendingApproval` (origen `Employee`, sin plazo, evento `Requested`): quien lo alcanza lo decide (200) y la segunda credencial recibe la misma respuesta con la misma llave; otro tenant recibe 404, que así prueba el aislamiento. |
| MINOR de [#270](https://github.com/Eduard0corona/ChecadorDigital/pull/270) | `Persistence/RequestsLocks.cs`, `OpenApprovalConsumer`, `CancelApprovalConsumer`, `CorrectionRequestTests` | Los dos consumidores toman, dentro de la transacción de la entrega, el mismo candado de aplicación por sujeto (`req.ApprovalStep/{tenant}/{tipo}/{id}`); la apertura lo toma antes de leer la tarjeta. Si la cancelación va primero, la corrección ya está `Withdrawn` y la tarjeta da null; si va primero la apertura, la cancelación espera su commit y cancela el paso. Antes, con dos Workers y lectura confirmada por instantánea, la cancelación no veía el paso sin commit y quedaba un paso pendiente de una solicitud retirada. Un candado que no se concede en 10 s hace fallar la entrega, que el outbox reintenta. Pruebas nuevas: la cancelación de otro tenant y los valores fuera del puerto (`EventId` 1902) no tocan un paso pendiente y se entregan sin reintento; y la respuesta de una solicitud trae `responseDueAt` presente y nulo. |
| MINOR de [#263](https://github.com/Eduard0corona/ChecadorDigital/pull/263) | `PunchInvalidationRequestTests` | Un marcaje en revisión a las 19:00 de Ciudad de México (01:00 UTC del día siguiente) se invalida en su jornada local. Después de aceptar una reasignación de jornada, la invalidación toma `PunchView.WorkdayDate`. |

#### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El módulo del sujeto aplica la decisión al recibir `ApprovalDecidedV1`,** unos segundos después (ADR-020: eventualmente consistente). La respuesta trae el paso decidido, no el estado nuevo del sujeto que pide 07 ("paso actualizado + estado del sujeto"), ni `deliveryDeferredUntil` (RN-150 llega con la desconexión) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`ApprovalDecidedV1` lleva quién decidió y cuándo,** que ADR-020 no enumera, para que TimeTracking registre a su actor sin leer `req` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Hasta que llegue el consumidor de 19h-3b, el Worker reintenta `ApprovalDecidedV1`** como cualquier tipo de evento que todavía no conoce, y lo marca como veneno al agotar los intentos. Nada se despliega entre las dos partes (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **RH de su alcance decide cualquier paso de su alcance,** también uno del jefe directo (A-4: "RH puede resolver"), aunque su bandeja muestre solo los de `HrOfScope` (§14.1). El jefe decide solo los pasos asignados a su registro (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`If-Match` es opcional:** 07 marca las decisiones con `K` y no con `E`. Si llega, se compara con la versión del paso, como en las transiciones de configuración (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una contrapropuesta conserva el tipo, el marcaje y la jornada de la solicitud** y cambia solo los valores propuestos. Se rechaza si es igual a lo solicitado (eso es aprobar sin cambios) o si la solicitud es una invalidación, que no tiene valores. La secuencia se revisa con los marcajes vigentes al decidir (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Aprobar sin cambios no vuelve a simular la secuencia,** como aceptar una propuesta (19e-1): la solicitud ya la cumplió al guardarse (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El comentario de la decisión vive en `req.RequestNote`** con la forma de `time.PunchNote`, y nunca entra en la auditoría, el evento ni la tarjeta (`PREGUNTA ABIERTA`).

#### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-200, RN-203, 07 API-Approvals, ADR-020 (un validador por tipo de sujeto; `If-Match` vencido → 412; el jefe aprueba con el `etag` de la bandeja y un comentario; paso, nota con su compromiso, `ApprovalDecidedV1` y auditoría sin el texto; la misma llave repite la decisión; otra decisión → 409; la bandeja ya no lo muestra; la corrección sigue `PendingApproval` hasta 19h-3b) | `ApprovalDecisionTests.RN_200_the_direct_manager_approves_the_request_once_and_the_step_keeps_who_and_when_with_the_comment_apart` |
| RN-182, RN-184, A-4 (rechazo sin comentario, en blanco o de más de 1,000 caracteres → 400; un rechazo con `changes` → 400; sin llave → 428; RH rechaza un paso del jefe directo) | `ApprovalDecisionTests.RN_182_HR_of_the_scope_rejects_a_step_of_the_direct_manager_only_with_a_comment` |
| RN-201, 07 §2.3 (RH que es el trabajador del paso → 403 `ConflictOfInterest`; RH de otro centro y un paso inexistente → 404) | `ApprovalDecisionTests.RN_201_nobody_decides_about_their_own_record_and_a_step_out_of_reach_is_not_found` |
| RN-187, RN-160 (contrapropuestas inválidas por forma, por igualdad con la solicitud o con el valor vigente, o futuras → 400 bajo `changes`; una solicitud reemplazada antes de decidir → 409; la contrapropuesta válida queda en el paso y en el evento) | `ApprovalDecisionTests.RN_187_a_counterproposal_is_one_the_worker_could_be_proposed_and_a_request_replaced_meanwhile_is_already_resolved` |
| ADR-020, 05 §3.4 regla 7, PRV-002 (MAJOR de [#271](https://github.com/Eduard0corona/ChecadorDigital/pull/271): los `changes` se leen con un solo significado —un nombre repetido o escrito con otras mayúsculas da 400— y el paso y `ApprovalDecidedV1` guardan la contrapropuesta validada en su forma canónica, no el texto enviado) | `ApprovalDecisionTests.RN_187_a_counterproposal_is_one_the_worker_could_be_proposed_and_a_request_replaced_meanwhile_is_already_resolved` |
| RN-160, ADR-020 (MINOR de [#270](https://github.com/Eduard0corona/ChecadorDigital/pull/270): una cancelación entregada mientras la apertura de su paso no ha hecho commit espera el candado del sujeto y cancela el paso; con read committed snapshot, como Azure SQL, para que sin el candado la prueba falle) | `CorrectionRequestTests.RN_160_a_cancellation_delivered_while_the_opening_of_its_step_has_not_committed_waits_for_it_and_cancels_the_step` |
| SEC-002, SEC-003, TST-051 (MINOR de [#270](https://github.com/Eduard0corona/ChecadorDigital/pull/270): un `CancelApprovalV1` de otro tenant que nombra un paso pendiente no lo toca; uno fuera del puerto se descarta y se entrega sin error) | `CorrectionRequestTests.SEC_003_a_cancellation_of_another_tenant_or_outside_the_port_leaves_the_pending_step_as_it_is_and_is_delivered_without_a_retry` |
| RN-170 (MINOR de [#263](https://github.com/Eduard0corona/ChecadorDigital/pull/263): jornada local y jornada reasignada) | `PunchInvalidationRequestTests.RN_170_the_invalidation_corrects_the_local_workday_of_the_punch_or_the_one_an_accepted_correction_gave_it` |
| SEC-002, SEC-003, SEC-028, SEC-029 (TST-050 de `Approvals_Approve` y `Approvals_Reject`) | `Tst050Tests` |
| SEC-002, TST-049, 06 §5.1 (`req.RequestNote` bajo RLS —33504 al escribir o mover una nota a otro tenant, nada visible sin `SESSION_CONTEXT`— y `Suppressible`: la aplicación inserta y lee, nunca reescribe ni borra; solo la retención suprime el texto con su sal y conserva el compromiso; MINOR de [#271](https://github.com/Eduard0corona/ChecadorDigital/pull/271)) | `RequestNoteSchemaTests.SEC_002_a_note_of_another_tenant_fails_with_error_33504_is_not_seen_by_it_and_without_a_tenant_nothing_is_seen`, `RequestNoteSchemaTests.SEC_005_the_application_inserts_and_reads_a_note_the_retention_role_has_no_direct_dml_on_it_and_a_suppression_keeps_its_commitment` |

#### Pruebas

- `Jornada.SharedKernel.Tests` (415), `Jornada.Modules.TimeTracking.Tests` (458), `Jornada.ArchitectureTests` (221), `Jornada.Api.Tests` (206) y `Jornada.Repo.Tests` (42) en verde en local.
- `Jornada.IntegrationTests` (`ApprovalDecisionTests`, `CorrectionRequestTests`, `PunchInvalidationRequestTests`, `Tst050Tests` y `RequestNoteSchemaTests`) corren en CI: en este entorno ya no hay Docker.

#### Cambios a docs propuestos

- **ADR-020 y 07 §5.2:** `decidedByUserId` y `decidedAt` en `ApprovalDecidedV1`.
- **ADR-020:** `IApprovalSubjectValidator` devuelve, además del rechazo, los `changes` en la forma canónica que validó el módulo; Requests guarda y publica solo esa forma.
- **07 API-Approvals:** la respuesta de `approve` y `reject` es el paso decidido con su `etag`; el estado del sujeto se lee en su recurso cuando el módulo aplica la decisión. `If-Match` opcional con el `etag` de la bandeja.
- **06 §3.8:** `req.RequestNote` (Suppressible) con la forma de `time.PunchNote` para el comentario de una decisión.

#### Rollback

Revertir el código y dejar la tabla (expand/contract): la migración `RequestNotes` solo agrega `req.RequestNote`, y revertirla borra la justificación obligatoria de cada rechazo (RN-184), así que los pasos `Rejected` se quedarían sin su motivo. Los pasos ya decididos quedan `Approved` o `Rejected`. Ningún `ApprovalDecidedV1` se descarta en silencio: sin un consumidor, `InProcessIntegrationEventTransport` lanza `UnknownIntegrationEventException`, `OutboxDispatcher` lo reintenta hasta el máximo de intentos y lo marca como veneno con un log `Critical` (EventId 4102) y el contador `outbox.poison`, que el operador reconoce y limpia a mano. Las correcciones siguen `PendingApproval` y RH puede reemplazarlas.

### 14.4 Aplicar la decisión (parte 19h-3b)

TimeTracking recibe `ApprovalDecidedV1` de una corrección y la aplica (ADR-020: "el módulo dueño aplica el resultado a su agregado"). La solicitud del trabajador toma el paso de RN-187 que pide la decisión: `ApprovedAsIs` → `Accepted`, `Rejected` → `Rejected` o `ApprovedWithChanges` → `Withdrawn` con una contrapropuesta `PendingEmployee` ligada. El actor de ese paso es el aprobador (parte `Approver`), y el paso se encadena en la cadena del trabajador. Todo se guarda en la transacción de la entrega.

| Qué | Dónde | Cómo |
|---|---|---|
| Consumidor | `Corrections/ApplyCorrectionApproval.cs` (`ApprovalDecidedConsumer`), `TimeTrackingModule.AddTimeTrackingWorker` | Toma los `ApprovalDecidedV1` finales de `PunchCorrection` y envía `ApplyCorrectionApprovalCommand`, cuyo efecto se confirma con la entrega. Una decisión que ya no se puede aplicar se registra en el log (evento 1903, solo el motivo como enumeración) y se descarta sin reintentos. Si el trabajador está ocupado (`PunchBusy`), la entrega falla y se reintenta. |
| Aprobada sin cambios | `ApplyCorrectionApprovalHandler.ApproveAsync` | Con el candado del trabajador: el evento `ApprovedAsIs` de la parte `Approver`, con su entrada `CorrectionResponded` (sin nota) en la cadena, y la aplicación de una aceptación (`CorrectionApplier`, RN-162). Esto cubre el valor vigente, el cambio de estado de una invalidación, el marcaje de un `AddPunch` y el recálculo de sus días. Luego `CorrectionRespondedV1`, los eventos del efecto y la auditoría `CorrectionApprovedAsIs`. |
| Rechazada | `RejectAsync` | El evento `Rejected` del aprobador, sin nota (el comentario vive en `req.RequestNote`), que libera el marcaje sin cambiar el valor vigente (RN-165). Luego `CorrectionRespondedV1` y la auditoría `CorrectionRejected`. |
| Aprobada con cambios | `CounterProposeAsync` | Primero lee todo: los `changes` como en el validador, la ventana de la jornada, las políticas y el motivo de la solicitud. Después retira la solicitud (`ApprovedWithChanges` → `Withdrawn`), la guarda y crea la contrapropuesta: `ParentCorrectionId` = la solicitud, propuesta por quien decidió, con el motivo de la solicitud en una nota propia del mismo autor, su propio plazo (RN-163) y el marcaje reservado para ella (RN-160). Su primer evento es `CounterProposed` (parte `Proposer`), con su entrada `CorrectionProposed`. Luego `CorrectionRespondedV1` de la solicitud, `CorrectionProposedV1` de la contrapropuesta y las auditorías `CorrectionApprovedWithChanges` (con `counterProposalId`) y `CorrectionProposed` (con `parentCorrectionId` y `approvalStepId`). |
| Quién decidió | `Requests.Contracts/Approvals/ApprovalDecidedV1.cs` (`DecidedByEmployeeId`), `DecideApproval.cs` | Requests ya lee el expediente de quien decide para RN-201 y ahora lo publica en el evento. El Worker no lee las identidades del tenant (`NoTenantMembers`), así que TimeTracking compara ese expediente con el trabajador (RN-201) y con su jefe directo al decidir, sin leer `identity`. |
| Esquema | `CorrectionVocabulary.NoteCheck`, migración `ApproverRejection` | `CK_PunchCorrectionEvent_Note` acepta un `Rejected` de la parte `Approver` sin nota. Un rechazo del trabajador y una resolución del empleador siguen exigiendo la suya. La migración quita la restricción y la vuelve a crear. |
| Aprobar un `AddPunch` | `CorrectionApprovalValidator` (`PlacedAsync`) | Aprobar sin cambios un `AddPunch` coloca el marcaje como lo haría una aceptación. Si el trabajador ya no tenía relación laboral vigente con ese empleador a esa hora, la respuesta es 409 `CorrectionNotApplicable` y el paso sigue pendiente. Al aplicar se vuelve a revisar, por si la relación cambió entre la decisión y la entrega. |
| Pedir otra vez | `ProposeCorrection.cs` | Una solicitud del trabajador rechazada por su aprobador ya no frena otra solicitud ni otra propuesta sobre el mismo marcaje, y tampoco se reemplaza (RN-164 resuelve solo las propuestas del empleador). Esto cierra el `SUPUESTO` de §14.2. |

#### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La aplicación es idempotente por el estado de la corrección.** Un paso decide una sola corrección, así que si la corrección ya no espera aprobación (ya se aplicó, o una solicitud nueva la reemplazó después de decidir) la decisión se descarta sin escribir nada (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El paso se encadena cuando TimeTracking lo aplica.** Su hora confiable es el reloj de esa transacción, unos segundos después de `req.ApprovalStep.DecidedAtUtc` (ADR-020: eventualmente consistente). Así los eventos de la corrección y las entradas de la cadena conservan su orden (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **El comentario del aprobador no entra en TimeTracking.** El evento del paso no tiene nota, y su entrada en la cadena no tiene `noteCommitment`. El comentario y su compromiso viven en `req.RequestNote` (§14.3) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La contrapropuesta es una propuesta del empleador.** Su origen es `Manager` si quien decidió era el jefe directo del trabajador al decidir, y `Hr` en otro caso. La propone esa persona, y su motivo es el de la solicitud (código y texto, en una nota propia del mismo autor). Si ese texto fue suprimido, la decisión ya no se puede aplicar (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La secuencia de la contrapropuesta no se vuelve a simular al aplicarla.** Ya se simuló al decidir (§14.3), y una aceptación tampoco la simula (19e-1): el trabajador la acepta o la rechaza (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una decisión que no es final no cambia nada todavía.** Con un solo nivel, todas son finales; los niveles intermedios llegan con BLK-F2-004 (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una decisión que ya no cabe se descarta en lugar de reintentarse.** Por ejemplo, un `AddPunch` cuya relación laboral cambió entre la decisión y la entrega, o una contrapropuesta que ya no cambia el valor vigente. La solicitud queda `PendingApproval` con su paso decidido, y el trabajador o RH pueden reemplazarla (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **`ApprovalDecidedV1` lleva el expediente de quien decidió** (`decidedByEmployeeId`, nulo para una persona sin expediente). ADR-020 no lo enumera, pero el Worker no puede resolver el usuario a su expediente (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Aprobar sin cambios un `AddPunch` lo coloca como una aceptación,** así que antes de decidir se revisa que el trabajador tuviera relación laboral vigente a su hora con el empleador de la solicitud. Sin ella, la respuesta es 409 `CorrectionNotApplicable`, el paso sigue pendiente y el aprobador puede rechazarla (MINOR de [#272](https://github.com/Eduard0corona/ChecadorDigital/pull/272)) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una solicitud del trabajador rechazada por su aprobador no espera a nadie.** RN-164 resuelve solo las propuestas del empleador, así que no frena otra solicitud ni otra propuesta sobre el mismo marcaje y tampoco se reemplaza (`ProposeCorrection`, filtro `!(Status == Rejected && Origin == Employee)`). Es la lectura menos restrictiva para el trabajador entre RN-164 y RN-187 (MINOR de [#272](https://github.com/Eduard0corona/ChecadorDigital/pull/272)) (`PREGUNTA ABIERTA`).

#### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-200, RN-161, RN-162, ADR-020 (aprobada sin cambios: `Accepted` y aplicada a la hora de la entrega; evento `ApprovedAsIs` de la parte `Approver` por el jefe, sin nota; valor vigente corregido y marcaje libre; entrada `CorrectionResponded` del aprobador y `jornada-verify` en verde; `CorrectionRespondedV1` y `WorkdayInputsChangedV1`; auditoría con el paso y sin el comentario; la misma decisión entregada otra vez no escribe nada) | `ApprovalApplicationTests.RN_200_a_request_approved_as_it_was_is_applied_as_an_acceptance_once_with_the_approver_in_its_step_and_its_entry` |
| RN-187, RN-165 (rechazada: `Rejected` del aprobador sin nota en TimeTracking y con su comentario en Requests; el valor vigente no cambia y el marcaje queda libre; `CorrectionRespondedV1` y auditoría `CorrectionRejected`; el trabajador pide otra vez y la nueva solicitud llega a la bandeja) | `ApprovalApplicationTests.RN_187_a_request_rejected_by_its_approver_frees_the_punch_and_the_worker_can_ask_again` |
| RN-187, RN-160, RN-163 (aprobada con cambios: la solicitud `Withdrawn` por `ApprovedWithChanges`; la contrapropuesta del jefe, `Manager`, ligada, con el motivo de la solicitud, su plazo y el marcaje reservado; `CorrectionRespondedV1` y `CorrectionProposedV1`; cadena verificada; auditorías ligadas; el trabajador la lee y la acepta) | `ApprovalApplicationTests.RN_187_a_request_approved_with_changes_is_withdrawn_for_a_counterproposal_of_the_manager_that_waits_for_the_worker` |
| RN-161 (un `AddPunch` sin relación laboral a su hora: aprobarlo sin cambios → 409 `CorrectionNotApplicable` y el paso sigue pendiente; si la relación cambia entre la decisión y la entrega, se descarta sin escribir nada) | `ApprovalApplicationTests.RN_161_an_added_punch_is_approved_as_it_was_only_while_the_worker_had_a_labour_relation_at_its_time` |
| RN-161, RN-162 (un `AddPunch` con relación laboral a su hora, aprobado sin cambios: `Accepted` con `CreatedPunchId`, el paso `ApprovedAsIs` del jefe, un marcaje propio de canal `Correction` registrado por el aprobador a la hora de aplicación, `CorrectionResponded` → `PunchRecorded` con el mismo empleador y `jornada-verify` en verde, `CorrectionRespondedV1`, `PunchRecordedV1` y `WorkdayInputsChangedV1`; MINOR de [#272](https://github.com/Eduard0corona/ChecadorDigital/pull/272)) | `ApprovalApplicationTests.RN_161_an_added_punch_approved_as_it_was_records_its_punch_by_the_approver_after_the_step_with_its_entry_in_the_chain` |
| ADR-020 (`ApprovalDecidedV1` con `decidedByEmployeeId`) | `ApprovalDecisionTests.RN_200_the_direct_manager_approves_the_request_once_and_the_step_keeps_who_and_when_with_the_comment_apart` |
| RN-164 (`CK_PunchCorrectionEvent_Note`) | `CorrectionVocabularyTests.RN_164_a_rejection_and_a_resolution_carry_their_note_except_the_rejection_of_an_approver_whose_comment_stays_in_requests` |

#### Pruebas

- `Jornada.Modules.TimeTracking.Tests` (459) y `Jornada.ArchitectureTests` (221) en verde en local.
- `Jornada.IntegrationTests` (`ApprovalApplicationTests`, `ApprovalDecisionTests` y el resto de la suite) corren en CI: en este entorno ya no hay Docker.

#### Cambios a docs propuestos

- **ADR-020 y 07 §5.2:** `decidedByEmployeeId` en `ApprovalDecidedV1`; el módulo dueño aplica la decisión una vez por paso, según el estado de su sujeto.
- **06 ENT-PunchCorrectionEvent:** el `Rejected` de un aprobador no lleva nota en TimeTracking, porque su comentario vive en `req.RequestNote`.
- **03 RN-187:** la contrapropuesta del aprobador tiene origen `Manager` u `Hr` según quien decidió, y copia el motivo de la solicitud.

#### Rollback

Revertir el PR. La migración `ApproverRejection` solo cambia `CK_PunchCorrectionEvent_Note`. Si ya existe un `Rejected` de un aprobador sin nota, revertir la migración falla: esos eventos son append-only y no se borran, así que primero se revierte el código y la restricción se deja como está. Los `ApprovalDecidedV1` que lleguen después del rollback se reintentan como un tipo de evento desconocido, y las correcciones siguen `PendingApproval` hasta que se reemplacen.

### 14.5 La contrapropuesta del trabajador (parte 19h-4)

El trabajador que rechaza una propuesta del empleador puede contraproponer otro valor (07: "Trabajador rechaza con comentario y contrapropuesta opcional"; RN-187: "`Rejected` (+ `PendingApproval` ligada si hay contrapropuesta)"). La propuesta queda `Rejected` como sin contrapropuesta, y la misma transacción crea una solicitud del trabajador ligada a ella. Su aprobador la recibe en la bandeja como cualquier solicitud (ADR-020), y su decisión se aplica como en §14.4.

| Qué | Dónde | Cómo |
|---|---|---|
| Cuerpo y respuesta | `Corrections/AnswerCorrection.cs` (`CorrectionRejectionRequest`, `CorrectionRejection`), `CorrectionEndpoints.cs` | `counterProposal`, opcional, con la forma de `proposed` de `POST /corrections` (`punchType`, `occurredAt`, `workdayDate`). La respuesta de `reject` agrega `counterProposalId` (nulo sin contrapropuesta), y la de `withdraw` no cambia (`CorrectionAnswer`). |
| Validación | `RejectCorrectionHandler.CounterProposalAsync`, `CorrectionApprovalValidator.Relabel` y `SameAsRequested` | Antes de escribir nada, y después del estado y del plazo: una invalidación no lleva valores (400); la contrapropuesta se lee como una solicitud de `POST /corrections` del mismo tipo, marcaje y jornada; igual a la propuesta, 400 (es una aceptación); la ventana de la jornada y el valor vigente como en §4, con sus campos bajo `counterProposal`; y la secuencia (RN-022), 422 `CorrectionInvalidSequence`. `Relabel` ahora recibe la raíz del campo, la misma para el aprobador (`changes.proposed`) y para el trabajador (`counterProposal`). |
| La contrapropuesta | `Corrections/CorrectionCounterProposals.cs` (`AddAsync`) | Lo comparten el aprobador (19h-3b, refactorizado aquí) y el trabajador: su motivo en una nota propia, la corrección con el código del motivo de la que responde y `ParentCorrectionId`, su primer evento `CounterProposed` de la parte `Proposer` con su entrada `CorrectionProposed`, y el marcaje reservado (RN-160). La del trabajador es de origen `Employee`, la propone él, su motivo es el comentario del rechazo y no tiene plazo (su paso tiene el suyo). |
| Eventos y auditoría | `RejectCorrectionHandler` | `CorrectionRespondedV1` de la propuesta, `CorrectionProposedV1` (`PendingApproval`) y `OpenApprovalV1` de la contrapropuesta, en la misma transacción. Auditoría `CorrectionRejected` con `counterProposalId` y `CorrectionRequested` con `parentCorrectionId`. Ningún texto libre entra a la auditoría. |
| Resolver la original | `ResolveCorrection.cs`, `CorrectionCounterProposals.LineAsync` | Mientras una contrapropuesta de la corrección (o una contrapropuesta de esa contrapropuesta) espera, la resolución da 409 `InvalidStateTransition`: primero se decide la contrapropuesta (CP-26). Si una contrapropuesta de esa línea ya se acordó o se resolvió, también da 409: el valor acordado es el vigente y RH solo puede retirar la propuesta (MAJOR de la revisión de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273)). Si una contrapropuesta posterior del empleador o de un aprobador se rechazó o venció, también da 409: solo se resuelve la última de la línea (segundo MAJOR de la misma revisión). |

#### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El campo se llama `counterProposal` y tiene la forma de `proposed`.** 07 no nombra el campo; `counterProposal` es el nombre que 07 da a la contrapropuesta de vacaciones (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La contrapropuesta conserva el tipo, el marcaje y la jornada de la propuesta** y solo cambia sus valores, como la del aprobador (§14.3). Para una invalidación no hay valor que proponer: se rechaza sin contrapropuesta (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La contrapropuesta no pasa por la ventana de RN-166.** Responde dentro del plazo de RN-163: el trabajador no podía solicitar ese valor antes de que el empleador propusiera el suyo (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Su motivo es el código de la propuesta y el comentario del rechazo**, en una nota `CorrectionReason` propia, aparte de la nota `CorrectionResponse` del rechazo; cada una con su sal y su compromiso (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La validación va después del estado y del plazo.** Una propuesta que ya no espera respuesta da 409 antes de revisar la contrapropuesta, porque su forma depende del tipo de la propuesta (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **La propuesta rechazada sigue esperando a RH mientras la contrapropuesta espera aprobación.** Si la contrapropuesta se rechaza, se retira o vence, la propuesta queda como estaba y RH puede retirarla o resolverla, y la resolución se aplica encima de las demás en el orden de RN-162. Si la contrapropuesta se acuerda o se resuelve, es el valor vigente: resolver la propuesta da 409 `InvalidStateTransition` y RH solo puede retirarla. Así la resolución no reemplaza un valor acordado ni agrega un segundo marcaje con un `AddPunch` (RN-022; MAJOR de la revisión de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273)). La alternativa sería volver a simular la secuencia con los marcajes vigentes antes de resolver (422 `CorrectionInvalidSequence`) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **No se resuelve una propuesta cuya contrapropuesta espera.** La resolución da 409 hasta que se decida la contrapropuesta, como en CP-26 ("RH rechaza contrapropuesta y resuelve original") (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **En una línea de contrapropuestas solo se resuelve la última.** Una propuesta rechazada con contrapropuesta, esa contrapropuesta aprobada con cambios (§14.3) y la nueva propuesta rechazada o vencida dejan dos correcciones que RH podría resolver. Mientras la última espera a RH, resolver una anterior da 409 `InvalidStateTransition`; ya resuelta, la última es el valor vigente y la anterior sigue con 409. RH que prefiere el valor anterior retira primero la última. Así una línea nunca aplica dos valores del mismo marcaje ni dos marcajes de un `AddPunch` sin volver a simular la secuencia (RN-022, RN-160; segundo MAJOR de la revisión de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273)) (`PREGUNTA ABIERTA`).

#### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-187, RN-160, RN-161, ADR-020 (rechazo con contrapropuesta: la propuesta `Rejected` y la contrapropuesta `PendingApproval` de origen `Employee`, ligada, con el código del motivo de la propuesta, su comentario en una nota propia y el marcaje reservado; la misma llave da la misma respuesta; primer evento `CounterProposed`; cadena `[PunchRecorded, CorrectionProposed, CorrectionResponded, CorrectionProposed]` verificada sin el texto; `CorrectionRespondedV1`, `CorrectionProposedV1` y `OpenApprovalV1`; auditorías ligadas; el jefe la aprueba desde la bandeja y se aplica, y la propuesta sigue `Rejected`) | `CorrectionCounterProposalTests.RN_187_the_worker_rejects_a_proposal_with_a_counterproposal_linked_to_it_that_its_approver_approves_as_any_request` |
| RN-187, RN-160, RN-022 (una contrapropuesta que `POST /corrections` rechazaría: el valor vigente, la propuesta misma, un tipo en un cambio de hora, sin hora, fuera de la jornada, un miembro desconocido → 400 bajo `counterProposal`; fuera de secuencia → 422; contrapropuesta a una invalidación → 400; nada se escribe; sin contrapropuesta, `counterProposalId` nulo) | `CorrectionCounterProposalTests.RN_187_a_counterproposal_that_POST_corrections_would_refuse_is_refused_before_anything_is_written` |
| CP-26, RN-164 (RH rechaza la contrapropuesta desde la bandeja y resuelve la original → `EmployerResolved`; mientras la contrapropuesta espera, resolver da 409) | `CorrectionResolutionTests.CP_26_HR_rejects_the_counterproposal_of_the_worker_and_then_resolves_the_original_proposal_in_dispute` |
| CP-26, RN-022, RN-160 (la contrapropuesta de un `AddPunch` aprobada sin cambios agrega su marcaje; resolver la original encima da 409 sin escribir nada, y RH la retira: queda una sola salida y `jornada-verify` pasa; MAJOR de la revisión de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273)) | `CorrectionResolutionTests.CP_26_once_the_counterproposal_of_an_added_punch_is_approved_the_original_proposal_is_not_resolved_on_top_and_HR_withdraws_it` |
| CP-26, RN-022, RN-160, RN-164 (`AddPunch` rechazado con contrapropuesta, la contrapropuesta aprobada con cambios por RH y la nueva propuesta rechazada: resolver la primera da 409 sin escribir nada; resolver la última agrega su salida en disputa; resolver la primera encima sigue con 409; una sola salida y `jornada-verify` pasa; segundo MAJOR de la revisión de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273)) | `CorrectionResolutionTests.CP_26_in_a_line_of_counterproposals_only_the_last_proposal_waiting_for_HR_is_resolved_so_an_added_punch_gets_a_single_exit` |
| RN-187 (el cuerpo de `reject` ya conoce `counterProposal`: uno que no cambia nada da 400 bajo `counterProposal.occurredAt`) | `CorrectionAnswerTests` (validación del rechazo) |

#### Pruebas

- `Jornada.Modules.TimeTracking.Tests` (459) en verde en local.
- `Jornada.IntegrationTests` (`CorrectionCounterProposalTests`, `CorrectionResolutionTests`, `CorrectionAnswerTests`, `ApprovalApplicationTests` y el resto de la suite) corren en CI: en este entorno ya no hay Docker.

#### Cambios a docs propuestos

- **07 API-Corrections:** el cuerpo de `reject` (`comment`, `counterProposal` con la forma de `proposed`) y su respuesta (`counterProposalId`); 422 `CorrectionInvalidSequence` para una contrapropuesta fuera de secuencia; 409 en `resolve` mientras una contrapropuesta espera, después de que una se acordó o se resolvió, o mientras una contrapropuesta posterior espera a RH.
- **03 RN-187:** la contrapropuesta del trabajador conserva el tipo, el marcaje y la jornada, toma el código del motivo de la propuesta y el comentario del rechazo, y no pasa por la ventana de RN-166.

#### Rollback

Revertir el PR. No hay migración. Las contrapropuestas ya creadas son correcciones `PendingApproval` comunes: su paso se decide y se aplica como el de cualquier solicitud (§14.4). Sin este PR, el cuerpo de `reject` vuelve a rechazar `counterProposal` con 400.

## 15. Cierre del bloque (parte 19j)

El cierre prueba las correcciones de punta a punta con los módulos reales: el marcaje entra por la API, la corrección se propone, se responde, se aprueba o se resuelve por la API, el worker entrega sus eventos a `Requests`, `TimeTracking`, `Attendance` y `Reporting`, y los jobs corren cuando la prueba lo dice. En cada paso que deja una corrección pendiente se comprueba INV-05: la fecha se vuelve a encolar y a recalcular, y su jornada no se escribe (misma revisión, misma versión de fila). Además cierra lo que BLK-F1-017 dejó para este bloque: el faltante que llena una corrección queda `ResolvedByCorrection`, no `ResolvedByPunch`.

| Qué | Dónde | Cómo |
|---|---|---|
| Faltante resuelto por corrección | `Attendance/Workdays/MissingPunches.cs` (`FilledBy`, `Reconcile`) | `FilledBy` devuelve el marcaje vigente que llena el faltante (la salida de su segmento, el fin de su pausa o la entrada del segmento que cierra su salida) en lugar de un sí o no. Si ese marcaje lo agregó una corrección o su valor vigente viene de una (`Corrected`, RN-162), el faltante queda `ResolvedByCorrection`; un marcaje tardío sincronizado lo deja `ResolvedByPunch` (RN-025). |
| Pruebas de punta a punta | `tests/Jornada.IntegrationTests/WorkdayEndToEndTests.Corrections.cs` | El worker de `WorkdayEndToEndTests` ahora registra el módulo `Requests` y su worker (abre el paso de la solicitud y le avisa a `TimeTracking` lo que decidió su aprobador). CP-26 y su variante `NoResponse` usan un día hábil de los últimos días que no sea festivo del catálogo, porque `resolve` pide una autenticación reciente contra la hora real; los demás casos usan el miércoles 10 de marzo de 2027. |
| Registro de TST-090 | `tools/gates/implemented-rf.txt` | RF-COR-003 (CA1 y CA2) y RF-COR-004 (CA1 y CA2), con sus pruebas nombradas. |
| MINOR de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273) | `tests/Jornada.IntegrationTests/CorrectionAnswerTests.cs` | El supuesto 5 de §14.5 (estado y plazo antes que la contrapropuesta) queda probado. Un rechazo tardío con una contrapropuesta válida da 409 `InvalidStateTransition`, igual que un segundo rechazo con contrapropuesta sobre la propuesta que ya está `Rejected`. En los dos casos no nace ninguna corrección y la cadena no crece. |
| MINOR de [#275](https://github.com/Eduard0corona/ChecadorDigital/pull/275) | `tests/Jornada.IntegrationTests/WorkdayEndToEndTests.Corrections.cs` | La prueba de RF-COR-003 CA1, la que el gate TST-090 cuenta, comprueba toda la evidencia de la aceptación. Además del trabajador, la hora y el hash, comprueba el `IpCommitment` del evento `Accepted` (HMAC-SHA256 con la sal que guarda su auditoría, ADR-004) y el `DeviceId` nulo de la web. La API de estas pruebas corre detrás del gateway, como en producción. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un faltante que una corrección vacía sin llenarlo no queda resuelto: su fila se borra.** Pasa cuando la corrección invalida el marcaje del que trata el faltante (la entrada a la que le falta su salida, o la salida a la que le falta su entrada) o lo lleva a otra fecha. RN-025 resuelve un faltante "solo por corrección `AddPunch` aceptada o por marcaje tardío sincronizado", y el marcaje del que trataba ya no cuenta (RN-020). La detección queda en el outbox (`MissingPunchDetectedV1`) y la corrección en la cadena (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Un cambio de hora o de tipo que llena un faltante también lo deja `ResolvedByCorrection`**, no solo el `AddPunch` aceptado que nombra RN-025: la marca es la del marcaje vigente que lo llena (`Corrected`) (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Una corrección `EmployerResolved` que llena un faltante lo deja `ResolvedByCorrection`.** RN-025 dice "aceptada", pero el valor vigente de RN-162 cuenta las resueltas por el empleador igual que las aceptadas; la disputa se ve en la jornada y en el hecho diario (`IsDisputed`, `DisputedMinutes`), no en el faltante (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Las operaciones de corrección siguen sin `x-rf`.** RF-COR-003 y RF-COR-004 quedan registrados en TST-090 con sus pruebas, pero sus endpoints declaran `x-rf` cuando lleguen la notificación del trabajador (BLK-F1-021) y sus pantallas (BLK-F1-022), como dicen los comentarios de `CorrectionEndpoints` (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **TST-026 y TST-067 se cierran aquí hasta la jornada y el hecho diario.** TST-026 no incluye la sección "correcciones no aceptadas" de la exportación (BLK-F1-030; plan, punto 10). TST-067 cubre la falta de aceptación tácita, la justificación y la evidencia obligatorias, la disputa en la jornada y en el hecho diario, y la evidencia de la aceptación; la extensión del plazo por una desconexión (RN-150) espera a la notificación de BLK-F1-021, de la que también depende el inicio del plazo (§9), y la disputa en reportes, nómina y exportación espera a sus bloques (`PREGUNTA ABIERTA`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| CP-26, TST-026, RF-COR-003 CA2, RF-COR-005 CA1, INV-05 (RH propone la salida de las 18:00 a una jornada incompleta; el trabajador rechaza con "Salí a las 19:30." y esa hora como contrapropuesta, que llega a la bandeja de RH; RH la rechaza y resuelve la original; mientras tanto la jornada no se escribe; resuelta, la jornada cuenta 8 h efectivas en disputa, el faltante queda `ResolvedByCorrection` y el hecho diario muestra la disputa) | `WorkdayEndToEndTests.RF_COR_003_CA2_CP_26_a_rejection_that_says_19_30_reaches_HR_as_a_counterproposal_and_the_workday_stays_incomplete_until_HR_resolves_18_00_in_dispute` |
| CP-26 (variante), TST-026, TST-067, D14, RN-163, INV-05 (a las 23:59 del quinto día sigue `PendingEmployee`; a las 00:00 del sexto, `NoResponse`, nunca `Accepted`; aceptar tarde da 409; RH la resuelve y la jornada cuenta la salida en disputa) | `WorkdayEndToEndTests.CP_26_a_proposal_the_worker_does_not_answer_is_NoResponse_after_the_fifth_day_never_accepted_and_HR_resolves_it_in_dispute` |
| RF-COR-003 CA1, TST-067, RN-161, RN-025, ADR-004 (aceptada con su evidencia: el trabajador, la hora, el hash del contenido, el compromiso de la IP detrás del gateway con la sal de su auditoría y sin dispositivo en la web; la jornada cierra corregida y sin disputa, y el faltante queda `ResolvedByCorrection`; IP y dispositivo, MINOR de [#275](https://github.com/Eduard0corona/ChecadorDigital/pull/275)) | `WorkdayEndToEndTests.RF_COR_003_CA1_the_exit_HR_proposes_and_the_worker_accepts_is_the_value_in_force_and_closes_the_workday_corrected_with_its_evidence` |
| CP-27, TST-027, RF-COR-004 CA2, INV-05 (el trabajador solicita las 18:05; su jefe aprueba las 18:00; la solicitud queda `Withdrawn` y la contrapropuesta del jefe espera al trabajador, que la acepta; la jornada cierra a las 18:00) | `WorkdayEndToEndTests.RF_COR_004_CA2_CP_27_the_exit_the_worker_asks_for_at_18_05_and_the_manager_approves_at_18_00_goes_back_to_the_worker_who_accepts_18_00` |
| RF-COR-004 CA1, TST-027 (aprobada sin cambios: `Accepted` con origen `Employee` y la jornada cierra a las 18:05) | `WorkdayEndToEndTests.RF_COR_004_CA1_the_exit_the_worker_asks_for_at_18_05_approved_as_it_is_is_the_value_in_force_accepted_with_the_worker_as_its_origin` |
| TST-068, RN-160, RN-162, P-1 (`AddPunch(ClockOut 08:30)` → 422 `CorrectionInvalidSequence`; `ReassignWorkdayDate` a d+2 → 400; una segunda propuesta sobre el mismo marcaje deja la primera `Withdrawn`; tras las correcciones aceptadas, el marcaje original y su entrada de la cadena no cambian byte por byte y `jornada-verify` pasa) | `WorkdayEndToEndTests.RN_160_RN_162_an_exit_before_the_entry_and_a_reassignment_two_days_away_are_refused_a_second_proposal_withdraws_the_first_and_the_original_punch_never_changes` |
| RN-163, RN-187 (MINOR de [#273](https://github.com/Eduard0corona/ChecadorDigital/pull/273): un rechazo tardío con una contrapropuesta válida y un segundo rechazo con contrapropuesta sobre la propuesta ya `Rejected` dan 409 `InvalidStateTransition`, sin abrir ninguna corrección ni alargar la cadena) | `CorrectionAnswerTests.A_rejection_is_refused_without_its_comment_with_a_counterproposal_out_of_time_and_to_anyone_but_its_worker` |
| RN-025 (el faltante que llena una corrección queda `ResolvedByCorrection`; el que vacía, sin fila) | `MissingPunchTests.RN_025_a_missing_punch_a_correction_fills_is_resolved_by_correction_and_one_a_correction_empties_leaves_no_row`; `MissingPunchesTests.RN_025_the_punch_that_fills_a_missing_punch_says_whether_a_correction_added_or_changed_it` |

### Pruebas

- `Jornada.Modules.Attendance.Tests` (336) en verde en local; `python3 tools/check_rf_tests.py` en verde (16 RF).
- `Jornada.IntegrationTests` (`WorkdayEndToEndTests`, `MissingPunchTests` y el resto de la suite) corren en CI: en este entorno ya no hay Docker.

### Cambios a docs propuestos

- **03 RN-025:** un faltante que llena un cambio de hora o de tipo, o una corrección `EmployerResolved`, también queda resuelto por corrección; uno que una corrección vacía sin llenarlo deja de existir.
- **11 TST-026 y TST-067:** separar lo que se prueba en BLK-F1-019 (jornada y hecho diario) de lo que llega con BLK-F1-021 (extensión por desconexión) y BLK-F1-030 (exportación).

### Rollback

Revertir el PR. No hay migración. Los faltantes que ya quedaron `ResolvedByCorrection` siguen siendo válidos para el esquema (`Status` admite ese valor desde BLK-F1-017); sin este PR, el siguiente recálculo de su fecha los deja `ResolvedByPunch`.

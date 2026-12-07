# BLK-F1-019 — Correcciones: dominio y API (TimeTracking)

> **Estado (7-dic-2026):** en curso. Parte 19a (núcleo puro, §1) en revisión.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** como los bloques anteriores de F1, este empieza sin BLK-F1-011 a BLK-F1-015 (canal móvil, sincronización offline y notificaciones). Lo que necesita la entrega de la notificación (RN-163) o el dispositivo del trabajador lleva su `SUPUESTO:` visible en el PR de su parte.
>
> El bloque (10 BLK-F1-019) corrige sin borrar (P-1, D14): una corrección propone un valor, el trabajador lo acepta o lo rechaza, y el valor vigente es el original más las correcciones aceptadas o resueltas por el empleador (RN-162). Ya existen la máquina de estados del marcaje con `InvalidatedByCorrection` (RN-180), el canal `Correction` de `PunchRecordedV1`, las políticas `Correction.*` (`PolicyCatalog`), los permisos `CorrectionView`, `CorrectionRespondOwn`, `CorrectionPropose`, `CorrectionResolve` y `ApprovalDecide`, la reautenticación (`x-reauth`), `time.PunchNote` con su tipo `CorrectionReason`, y la vista `time.PunchView` con `IsCorrected`, `IsDisputed` y `OpenCorrectionId`. Se entrega en partes, cada una en su PR:
>
> 1. **19a — núcleo puro** (§1): tipos, estados y orígenes; la forma de una propuesta (RN-160); la máquina de RN-187; la simulación de la secuencia (RN-160); el valor vigente y sus banderas (RN-162); el plazo de respuesta (RN-163). Sin esquema ni endpoints.
> 2. **19b — esquema:** `time.PunchCorrection` (contenido inmutable por columna, estado proyectado) y `time.PunchCorrectionEvent` (append-only), con sus restricciones escritas desde el dominio, RLS y clases de tabla.
> 3. **19c — proponer y simular:** `POST /corrections` del empleador (jefe si `manager_can_propose`, RH en su alcance → `PendingEmployee`) y `POST /corrections/simulate`; la propuesta que toma el lugar de la abierta (RN-160); el motivo en `time.PunchNote`; `ContentSha256`; la entrada `CorrectionProposed`; `PunchView.OpenCorrectionId`; `CorrectionProposedV1`.
> 4. **19d — responder:** `accept` (con `contentSha256`, evidencia y reautenticación si `reauth_on_accept`), `reject` (comentario y contrapropuesta opcional → `PendingApproval` ligada) y `withdraw`; la entrada `CorrectionResponded`.
> 5. **19e — aplicar:** al pasar a `Accepted` o `EmployerResolved`: valores vigentes en `PunchView`, el marcaje de canal `Correction` de un `AddPunch`, el cambio `InvalidatedByCorrection` de un `InvalidatePunch`, la fecha de un `ReassignWorkdayDate`, las banderas y el recálculo de la jornada (RN-165).
> 6. **19f — plazos:** `CorrectionDeadlineJob` (recordatorios −3/−1 y `NoResponse`, D14) y el atajo `POST /punches/{id}/request-invalidation` de la bandeja (RN-170).
> 7. **19g — resolución por el empleador:** `POST /corrections/{id}/resolve` (RN-164, `CorrectionResolved`, indicador `CorrectionWithoutConsent`). Depende de la decisión D2.
> 8. **19h — solicitud del trabajador:** origen `Employee` → `PendingApproval` con la ventana de RN-166 y su aprobación sin cambios o con cambios (RN-161). Depende de la decisión D1.
> 9. **19i — lecturas:** `GET /corrections`, `GET /me/corrections` y `GET /corrections/{id}` con original contra propuesto y línea de tiempo (RF-COR-007).
> 10. **19j — cierre:** TST-026 (sin exportación), TST-027, TST-067, TST-068 e INV-05 de punta a punta, y la revisión de la trazabilidad.
>
> Fuera del bloque (10): correcciones masivas (BLK-F2-012; `BatchId` queda nulo), periodos cerrados (BLK-F3-001; `IsExtemporaneous` queda en falso) y rutas multinivel (BLK-F2-004).
>
> **Decisiones del dueño que faltan (`PREGUNTA ABIERTA`), antes de 19g y 19h:**
>
> - **D1 — aprobación de la solicitud del trabajador.** 07 y ADR-020 la mandan a la bandeja del puerto de aprobaciones de `Requests` (`/approvals/{stepId}/approve` con `changes`), que es de BLK-F2-004; 10 pone en este bloque un "aprobador simple jefe o RH". Opciones: (a, recomendada) una rebanada mínima del puerto ahora: un solo nivel en `req.ApprovalStep`, `OpenApprovalV1`/`ApprovalDecidedV1`, `IApprovalSubjectProvider`, `GET /approvals` y `POST /approvals/{stepId}/approve|reject`; (b) dejar RF-COR-004 y TST-027 para BLK-F2-004; (c) un `POST /corrections/{id}/approve` temporal, que se desvía del contrato.
> - **D2 — evidencia de `EmployerResolved`.** `evidenceAttachmentId` apunta a `compl.Attachment`, que llega con BLK-F2-010. Opciones: (a) una carga mínima de adjuntos ahora; (b) evidencia temporal en texto con su `SUPUESTO`; (c) dejar `resolve` para cuando exista el adjunto.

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

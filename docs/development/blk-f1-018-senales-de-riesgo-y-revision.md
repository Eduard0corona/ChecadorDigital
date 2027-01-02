# BLK-F1-018 — Señales de riesgo y bandeja de revisión de marcajes (TimeTracking)

> **Estado (7-dic-2026):** en curso. Parte 18a (`time.RiskSignal`, §1) fusionada ([#245](https://github.com/Eduard0corona/ChecadorDigital/pull/245)); parte 18b (señal asíncrona, §2) fusionada ([#246](https://github.com/Eduard0corona/ChecadorDigital/pull/246)); parte 18c-1 (validar y reabrir, §3) fusionada ([#247](https://github.com/Eduard0corona/ChecadorDigital/pull/247)); parte 18c-2 (bandeja, §4) fusionada ([#248](https://github.com/Eduard0corona/ChecadorDigital/pull/248)); parte 18c-3 (validación masiva, §5) fusionada ([#249](https://github.com/Eduard0corona/ChecadorDigital/pull/249)); parte 18d (viaje imposible, §6) fusionada ([#250](https://github.com/Eduard0corona/ChecadorDigital/pull/250)); parte 18e (fuera de secuencia desde Attendance, §7) fusionada ([#251](https://github.com/Eduard0corona/ChecadorDigital/pull/251)); parte 18f (cierre, §8) fusionada ([#252](https://github.com/Eduard0corona/ChecadorDigital/pull/252)), con su MINOR en un PR aparte. Lo que falta de "Terminado cuando" espera a otros bloques (§8).
>
> **Desviación del plan, aprobada por el dueño (7-dic-2026, "Avanzar 18a–18e"):** el bloque empieza sin BLK-F1-013 (sincronización offline), que sigue saltado con BLK-F1-011 a BLK-F1-015, igual que los bloques anteriores de F1 ("Adelantar F1", 3-dic-2026). Las partes que no dependen del canal móvil se construyen ahora, cada una con sus `SUPUESTO:` visibles en su PR; lo que necesita el dispositivo o el *watchdog* de evidencia espera a sus bloques.
>
> El bloque (10 BLK-F1-018) guarda cada señal de riesgo de un marcaje con su severidad (06 ENT-RiskSignal, RN-143, D35), agrega señales después del marcaje sin tocarlo (D18), pasa a "en revisión" el marcaje que cruza los umbrales (RN-144, RN-180) y da a quien revisa una bandeja para validar o reabrir (RF-VER-014, RN-170, RN-206). El catálogo de 06 §3.6.1, el puntaje (RN-143), el estado inicial, la máquina de estados y la tabla `time.PunchStatusChange` ya existen (BLK-F1-006). Se entrega en partes, cada una en su PR:
>
> 1. **18a — `time.RiskSignal`** (§1): la tabla con el catálogo de 06 §3.6.1 en sus restricciones (D35, la parte de TST-082 que es del esquema), append-only con borrado solo por retención (TST-046). `RecordPunch` guarda en ella las señales del camino del marcaje en la misma transacción, y el detalle del marcaje (`GET /punches/{id}`) las lee de ella en vez de leerlas del cuerpo de su entrada de la cadena.
> 2. **18b — señal asíncrona:** el comando que agrega una señal a un marcaje ya guardado. Escribe la fila `Async`, su entrada `PunchSignalAdded` (06 §5.3: `punchId`, `signal`, `severity`, `detector`) y recalcula `RiskScore` y `MaxSeverity` de `time.PunchView`. Si el marcaje está `Valid` y cruza `review_min_severity` o `risk_score_threshold` (RN-144), registra el cambio `AsyncSignalEscalation` a `UnderReview` con su entrada `PunchStatusChanged` (RN-180). Publica `PunchSignalAddedV1` y `PunchStatusChangedV1`, y consume `AddRiskSignalV1` (07 §5.2).
> 3. **18c — bandeja de revisión** (RF-VER-014), en dos partes:
>    - **18c-1:** `POST /punches/{id}/validate` (MGR, HR, ADM; nunca el propio trabajador, RN-170) y `POST /punches/{id}/reopen-review` (HR, ADM, con motivo).
>    - **18c-2:** `GET /punch-reviews` con sus filtros (§4).
>    - **18c-3:** `POST /punch-reviews/validate-batch` (RN-206).
> 4. **18d — `ImpossibleTravel`** (RN-147, RF-VER-012 CA2, la parte de viaje imposible de TST-065; §6): consumidor de `PunchRecordedV1` que compara la ubicación con las de los marcajes anterior y siguiente del trabajador contra `impossible_travel_kmh` y agrega la señal con 18b.
> 5. **18e — `OutOfSequence` desde Attendance** (RN-022, D18; la antigua parte 17e de BLK-F1-017; §7): el recálculo de la jornada envía `AddRiskSignalV1` por el marcaje que el motor reporta fuera de secuencia, y 18b lo pasa a "en revisión". Es la parte de Attendance de TST-031 (b).
> 6. **18f — cierre** (§8): la parte de jornada de TST-066 y la revisión de la trazabilidad del bloque.
>
> Fuera de esta entrega: **`SharedDevice`** (necesita el `DeviceId` del marcaje, que llega con BLK-F1-011 a BLK-F1-013, y una ventana sin política en 03 §12.3) y **`EvidenceWatchdogJob` / `EvidenceNotReceived`** con la parte de TST-082 del *watchdog* (BLK-F1-023, que a su vez espera la evidencia de BLK-F1-013 y BLK-F1-014). También quedan fuera la severidad y los pesos por tenant (03 §12.3 no tiene llave ni tabla) y el recordatorio del SLA de revisión (sin job ni evento en 07; las notificaciones son de BLK-F1-021).

## 1. `time.RiskSignal` (parte 18a)

| Qué | Dónde | Cómo |
|---|---|---|
| Fila de una señal | `TimeTracking/Persistence/PunchRiskSignal.cs` | Todas las columnas de 06 ENT-RiskSignal: `PunchId`, `EmployeeId`, `SignalCode` vc(40), `Severity` vc(8), `Weight` smallint, `DetectedBy` vc(8), `DetailJson` nvc(500), `LedgerSeq` y el bloque `[E]`. Los textos con intercalación binaria, como el resto de `time`. |
| Restricciones | `Punches/RiskSignalVocabulary.cs`, `TimeTrackingDbContext.ConfigureRiskSignal` | Se escriben desde el catálogo del dominio (`RiskSignals.Catalogue`, 34 nombres de 06 §3.6.1) y los enumerados `Severity` y `SignalDetection`: `CK_RiskSignal_SignalCode`, `_Severity`, `_DetectedBy`, `_Weight` (≥ 0), `_LedgerSeq`, `_DetailJson` (`ISJSON`) y `_Actor`. Un nombre fuera del catálogo es una violación de la restricción quienquiera que escriba (D35, TST-082). |
| Llaves e índices | misma configuración y migración `20261207021030_RiskSignals` | PK no agrupada por `Id`; índice agrupado único `CIX_RiskSignal (TenantId, EmployeeId, RecordedAtUtc, Id)` como pide 06; único `UQ_RiskSignal_PunchId_SignalCode (TenantId, PunchId, SignalCode)`; FK a `time.Punch` sin cascada y su índice `IX_RiskSignal_PunchId`. |
| Clase y permisos | `db/security/table-classes.json` | `AppendOnly` con `retentionDelete` (06 §5.1 y §5.2): `DENY UPDATE, DELETE` a los roles, *trigger* `INSTEAD OF` que detiene también al dueño (51000) y `retention.usp_PurgeRiskSignal` firmado para el modo `Retention`. La RLS la cubre por su columna `TenantId`. |
| Escritura síncrona | `Punches/RecordPunch.cs` | Cada señal del camino (`path.Signals`) se agrega como fila `Sync` en la misma transacción que el marcaje, con la severidad y el peso que hicieron su estado inicial, `RecordedAtUtc` del marcaje y actor `System` (05 §7.1 paso 8). |
| Lectura | `Punches/GetPunch.cs` | El detalle del marcaje lee sus señales de `time.RiskSignal` (por `RecordedAtUtc` y después en el orden del catálogo) en vez del cuerpo de su entrada `PunchRecorded`. Quien no revisa sigue viendo solo la categoría y la severidad (RN-143). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una señal del camino del marcaje no tiene entrada propia en la cadena; una asíncrona sí.** La fila `Sync` lleva `LedgerSeq` nulo porque la entrada `PunchRecorded` de su marcaje ya la nombra (campo `signals`). La fila `Async` (18b) lleva el `seq` de su propia entrada `PunchSignalAdded`. `CK_RiskSignal_LedgerSeq` lo exige, con `IS NOT NULL` escrito: una restricción acepta un resultado UNKNOWN, y sin él una señal asíncrona sin entrada pasaría (la prueba lo detectó).
- `SUPUESTO:` **Un marcaje lleva cada señal una sola vez** (`UQ_RiskSignal_PunchId_SignalCode`). 06 no lo dice. Así un detector asíncrono que se entrega dos veces no duplica la señal ni su peso (18b la tratará como idempotente).
- `SUPUESTO:` **Solo el sistema detecta una señal.** `ActorKind` es siempre `System`, sin `ActorUserId` ni `OnBehalfOfUserId` (`CK_RiskSignal_Actor`). Una persona valida o reabre (18c), y eso es un `PunchStatusChange`, no una señal.
- `SUPUESTO:` **`Weight` es el peso por omisión de RN-143 para la severidad que se dio** (Info 0, Low 10, Medium 30, High 60). 03 §12.3 no tiene llave para pesos por tenant (`PREGUNTA ABIERTA`). La fila guarda el peso para que el puntaje se pueda explicar aunque el peso cambie después; la restricción solo exige que no sea negativo.
- `SUPUESTO:` **El orden de lectura es `RecordedAtUtc` y después el orden del catálogo.** Las señales del camino tienen el mismo instante, y el orden del catálogo es el que ya devolvía el detalle (la prueba `RN_143_…` de BLK-F1-006 no cambia).
- **Se queda el índice de la FK (`IX_RiskSignal_PunchId`)** que agrega EF, igual que en las tablas anteriores de `time`. 06 pide `(TenantId, PunchId)`; el único `UQ_RiskSignal_PunchId_SignalCode` ya empieza por esas columnas y sirve a la bandeja.
- **El `SUPUESTO` de 6f-2 queda resuelto:** el detalle ya no reconstruye las señales del cuerpo de la entrada de la cadena (`PunchSignals`), que solo tenía las del camino. Desde 18b las asíncronas aparecen solas.
- **Los marcajes guardados antes de esta parte no tienen filas.** El esquema es *expand* y la tabla empieza vacía; en desarrollo y *staging* no hay datos de producción, así que no hay migración de datos. Su entrada de la cadena sigue nombrando sus señales.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 06 ENT-RiskSignal, D35, TST-082 (la parte del esquema: un nombre fuera del catálogo es una violación de la restricción) | `RiskSignalSchemaTests.D35_the_table_takes_every_name_of_the_catalogue_and_refuses_any_other_signal` (integración, en CI); `PunchReadsTests.The_check_constraint_of_the_names_is_the_catalogue_of_06_and_nothing_else` |
| SEC-005, 06 §5.1 y §5.2, TST-046 (append-only; borrado solo por el procedimiento firmado de retención) | `RiskSignalSchemaTests.SEC_005_a_signal_is_append_only_and_only_a_signed_procedure_of_the_retention_deletes_it` (integración, en CI); `AppendOnlyTests`, `DatabasePermissionsTests` (cubren la tabla nueva por `table-classes.json`) |
| SEC-002, 06 §4.1 (aislamiento por tenant) | `TenantIsolationTests` (la tabla entra en la lista esperada) |
| RN-143, 05 §7.1 paso 8 (filas del camino con su severidad y su peso; la suma es el puntaje) | `PunchPipelineTests.RF_MAR_004_…`, `PunchPipelineTests.SEC_011_RN_008_…` (integración, en CI); `PunchReadsTests.A_signal_of_the_punch_path_is_a_row_with_its_name_its_severity_and_its_weight_by_the_system_with_no_entry_of_its_own` (4 casos), `The_severity_a_row_keeps_is_the_one_of_its_case_not_the_default_of_the_catalogue` |
| RN-143 (el detalle muestra el código solo a quien revisa) | `PunchReadTests.RN_143_the_detail_of_a_punch_has_its_summary_how_it_arrived_its_value_in_force_and_its_signals_by_code_only_for_whoever_reviews_them` (integración, en CI) |
| Lectura estricta de una fila | `PunchReadsTests.A_row_with_a_name_or_a_severity_outside_its_check_constraint_is_an_inconsistency` |
| Modelo igual a su migración | `MigrationsModelTests` |

### Pruebas

- `Jornada.IntegrationTests`: `RiskSignalSchemaTests` (2 nuevas) y las de marcaje, lectura, aislamiento y permisos actualizadas. Corren en CI.
- `Jornada.Modules.TimeTracking.Tests`: `PunchReadsTests` reemplaza las pruebas de `PunchSignals` por las de las filas (272 en total).
- `Jornada.ArchitectureTests` 221 sin cambios (la migración es `internal partial`).

### Cambios a docs propuestos

- **06 ENT-RiskSignal:** decir que `LedgerSeq` es nulo para una señal del camino (la nombra `PunchRecorded`) y obligatorio para una asíncrona; agregar la unicidad `(TenantId, PunchId, SignalCode)` y que el actor es siempre `System`.
- **03 §12.3 / RN-143:** decidir si los pesos y severidades son configurables por tenant; hoy no hay llave.

### Rollback

Revertir el PR. Por expand/contract (06 §9.1) la migración no se deshace; una versión anterior del código ignora la tabla y lee las señales del cuerpo de la entrada `PunchRecorded`, que sigue igual. Las filas escritas mientras tanto se quedan (append-only) y no estorban.

## 2. Señal asíncrona (parte 18b)

| Qué | Dónde | Cómo |
|---|---|---|
| Contratos | `TimeTracking.Contracts/IntegrationEvents/PunchSignals.cs` | `SignalCode` (los 34 nombres de 06 §3.6.1 en el orden del catálogo), `SignalSeverityCode` y `PunchStatusChangeReasonCode`; los eventos `PunchSignalAddedV1 (PunchId, EmployeeId, Signal, Severity)` y `PunchStatusChangedV1 (PunchId, EmployeeId, From, To, Reason)` y el comando `AddRiskSignalV1 (PunchId, SignalCode, Severity)` de 07 §5.2. `WorkdayInputsChange` gana `PunchStatusChanged`. `PunchCodes` traduce en los dos sentidos por nombre; un número de un emisor más nuevo no se traduce (null). |
| Regla | `Domain/SignalEscalation.cs` | `Accepts`: solo una señal que 06 §3.6.1 da a un detector asíncrono, con una severidad de su catálogo (la de omisión o la otra de su caso). `Of`: el puntaje nuevo es el anterior más el peso de la señal (RN-143), la severidad mayor se actualiza y un marcaje `Valid` pasa a `UnderReview` (`AsyncSignalEscalation`, RN-180) cuando la señal lo pide (ver `SUPUESTO:`). |
| Comando | `Punches/AddRiskSignal.cs` | `AddRiskSignalCommand (PunchId, Signal, Detector)` con su validador. En una transacción, con el candado del trabajador (`PunchLocks.Worker`): la entrada `PunchSignalAdded` primero (06 §5.3: `punchId`, `signal`, `severity`, `detector`; nunca lo que se midió), la fila `Async` con su `seq`, y si escala, el `PunchStatusChange` del sistema con su entrada `PunchStatusChanged`, el estado y la categoría de `time.PunchView` (RN-143). `RiskScore`, `MaxSeverity` y `UpdatedAtUtc` de la vista. Después, `PunchSignalAddedV1` y, si escaló, `PunchStatusChangedV1` y `WorkdayInputsChangedV1` (un marcaje "en revisión" cuenta de forma provisional, RN-030). El marcaje nunca se toca (D18). |
| Una señal por código en el camino | `Domain/RiskSignals.OnePerCode`, `Punches/RecordPunch.cs` | Las señales del camino se reducen a una por código, con la severidad mayor, antes de decidir el estado inicial. Así las filas `Sync`, el puntaje y la entrada `PunchRecorded` nombran las mismas señales, y `UQ_RiskSignal_PunchId_SignalCode` nunca hace fallar un marcaje real (D18). Lo señaló la revisión de 18a como riesgo latente: hoy los detectores fijos dan códigos distintos y no hay ningún `IRiskSignalDetector`. |
| Consumidor | `Punches/AddRiskSignalConsumer.cs`, `TimeTrackingModule.AddTimeTrackingWorker`, `Jornada.Worker/WorkerHost.cs` | Toma `AddRiskSignalV1` del outbox (ADR-020) y envía el comando con detector `Attendance`; el efecto se confirma con la entrega. Un comando que nunca se podría cumplir se registra en el log (EventId 1801, solo el motivo como enumeración) y se descarta en vez de reintentarse para siempre. Un trabajador ocupado falla la entrega, que se reintenta. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La señal escala por sí misma, no por las que el marcaje ya tenía.** Un marcaje `Valid` pasa a revisión cuando la señal agregada es `OutOfSequence` (RN-022: siempre "en revisión"), cuando su severidad alcanza `review_min_severity`, o cuando pesa algo y el puntaje con ella alcanza `risk_score_threshold` (RN-144). Una señal `Info` pesa 0 y nunca escala por puntaje. Así, un marcaje que quien revisa validó con sus señales solo vuelve a revisión por una señal nueva que cuente.
- `SUPUESTO:` **Los umbrales son las políticas del trabajador a la hora oficial del marcaje**, las mismas con que se decidió su estado inicial (RN-144); si ya no tiene relación vigente entonces, las del tenant.
- `SUPUESTO:` **Solo cambia un marcaje `Valid`.** Uno "en revisión" se queda ahí (su categoría no cambia) y uno invalidado es terminal (RN-180); los dos guardan la señal y su peso.
- `SUPUESTO:` **El comando es idempotente por (marcaje, señal):** la primera gana y una entrega repetida no cambia nada (`UQ_RiskSignal_PunchId_SignalCode` de 18a). Una segunda señal del mismo código con otra severidad se descarta igual (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Toda señal asíncrona tiene su entrada `PunchSignalAdded`, aunque no cambie el estado** (06 §5.3 no distingue). Una `Info` también queda en la cadena.
- `SUPUESTO:` **`detector` es un enumerado cerrado** (`SignalDetector`). 06 no lista los valores; hoy solo existe `Attendance` (05 §7.1 paso 9), y cada parte que construye un detector agrega el suyo (18d: `ImpossibleTravel`).
- `SUPUESTO:` **Solo se aceptan señales asíncronas del catálogo con una severidad de su caso.** `OutOfSequence` es del camino del marcaje en 06 §3.6.1, así que hoy el comando lo rechaza; 18e, que lo envía desde Attendance, tiene que decidir si 06 lo da también a un detector posterior (`PREGUNTA ABIERTA`).
- `SUPUESTO:` **Las fechas que se recalculan son la fecha local del marcaje en su zona de referencia, la anterior y la siguiente**, igual que con un marcaje nuevo (RN-004).
- `SUPUESTO:` **El consumidor descarta en silencio, con log y sin datos personales,** un comando con un código o una severidad fuera del catálogo, una señal que no es de un detector posterior o un marcaje que no es canónico en el tenant del mensaje. Reintentarlo nunca lo arreglaría (la interfaz del consumidor pide revisar primero lo que haría fallar el comando).
- `SUPUESTO:` **Dos detectores del camino que dan el mismo código cuentan una vez, con la severidad mayor**, en vez de sumar sus pesos o hacer fallar la llave única (que perdería el marcaje, D18). 06 no lo dice; hoy no ocurre.
- **El puntaje nuevo parte de `PunchView.RiskScore`**, no de la suma de las filas: un marcaje guardado antes de 18a no tiene filas y su puntaje es el de la vista.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| 05 §7.1 paso 9, D18, RN-144, RN-180 (una señal posterior se encadena y manda a revisión un marcaje válido sin tocarlo, una sola vez) | `RiskSignalAdditionTests.RN_144_a_high_signal_of_attendance_chains_its_fact_and_sends_the_valid_punch_to_review_without_touching_it_and_once` (integración, en CI); `SignalEscalationTests.RN_144_a_signal_adds_its_weight_and_sends_a_valid_punch_to_review_by_itself_and_never_changes_another_status` (10 casos), `The_thresholds_are_the_ones_of_the_policies_of_the_worker` |
| RN-143 (puntaje y severidad mayor; una informativa no cambia el estado; uno "en revisión" se queda) | `RiskSignalAdditionTests.RN_143_an_informative_signal_chains_its_fact_and_leaves_the_punch_valid_and_one_under_review_stays_under_review` (integración, en CI) |
| 06 §5.3 (`PunchSignalAdded`: marcaje, señal, severidad y detector; nunca lo medido); cadena verificable | las dos anteriores (`ChainVerifier`); `SignalEscalationTests.The_fact_PunchSignalAdded_names_the_punch_the_signal_its_severity_and_its_detector_and_never_what_it_measured` |
| 06 §3.6.1, D35 (solo señales de un detector posterior con severidad de su catálogo) | `SignalEscalationTests.A_detector_after_the_punch_adds_only_the_signals_06_gives_to_one_with_a_severity_of_their_catalogue`, `The_command_refuses_a_signal_of_the_punch_path_or_a_severity_outside_its_catalogue` |
| 07 §5.2 (nombres de los contratos) | `SignalEscalationTests.Each_signal_of_the_catalogue_has_the_number_of_its_place_on_the_wire_and_back`, `Each_severity_and_each_reason_of_a_change_has_the_one_of_the_same_name_on_the_wire` |
| SEC-002 (un tenant nunca alcanza el marcaje de otro); comandos imposibles descartados | `RiskSignalAdditionTests.SEC_002_a_command_that_could_never_be_kept_is_dropped_and_a_tenant_never_reaches_the_punch_of_another` (integración, en CI) |
| D18 (una señal repetida en el camino nunca pierde el marcaje) | `RiskSignalsTests.D18_a_punch_has_each_signal_once_with_the_greatest_severity_two_detectors_gave_it_so_its_unique_key_never_loses_the_punch` |
| SEC-047, PRV-002 (el log del consumidor no lleva datos personales) | `RealSolutionTests.SEC_047_R8_…` (el motivo es una enumeración) |
| El Worker registra el consumidor | `HostsSmokeTests` |

### Pruebas

- `Jornada.IntegrationTests`: `RiskSignalAdditionTests` (3 nuevas). Corren en CI.
- `Jornada.Modules.TimeTracking.Tests`: `SignalEscalationTests` (16 nuevas) y una de `RiskSignalsTests`; 289 en total.
- `Jornada.ArchitectureTests` 221 y `Jornada.Api.Tests` `HostsSmokeTests` 7, sin cambios.

### Cambios a docs propuestos

- **06 §5.3 (`PunchSignalAdded`):** listar los valores de `detector` y decir que toda señal asíncrona tiene su entrada aunque no cambie el estado.
- **03 RN-144 / RN-180:** decir que una señal posterior escala por sí misma (severidad o puntaje con ella) y solo a un marcaje válido.
- **06 §3.6.1:** decidir si `OutOfSequence` también lo puede agregar un detector posterior (Attendance, 18e).
- **07 §5.2:** fijar los campos de `PunchSignalAddedV1`, `PunchStatusChangedV1` y `AddRiskSignalV1`, y qué hace el consumidor con un comando que nunca se podría cumplir.
- **06 ENT-RiskSignal:** un marcaje lleva cada código una vez; dos detectores del camino con el mismo código cuentan una vez, con la severidad mayor.

### Rollback

Revertir el PR. No hay migración. Las filas `Async`, sus entradas de la cadena y los cambios de estado escritos mientras tanto se quedan (append-only); una versión anterior los lee como cualquier otra fila o cambio. Un `AddRiskSignalV1` que quede en el outbox sin consumidor se queda sin entregar hasta que el código vuelva.

## 3. Validar y reabrir (parte 18c-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Permiso | `SharedKernel/Authorization/Permissions.cs`, `PermissionMatrix.cs` (versión 5) | `PunchReview.Reopen`: HR (alcance `O`) y ADM (`A`), la fila de `/punches/{punchId}/reopen-review` de 07 (RN-180: "RH"). `PunchReview.Resolve` sigue con MGR (jefe o delegado), HR y ADM. La transcripción de la matriz lo prueba (`NarrowedCells`). |
| Endpoints | `Punches/PunchEndpoints.cs` (grupo `API-PunchReviews`) | `POST /api/v1/punches/{punchId}/validate` (`PunchReview.Resolve`, cuerpo `{"comment": …}`) y `POST /api/v1/punches/{punchId}/reopen-review` (`PunchReview.Reopen`, cuerpo `{"reason": …}`). Los dos piden `Idempotency-Key` (07 §1.4), rechazan miembros desconocidos y responden `200` con `PunchReviewDecision` (`punchId`, `changeId`, `fromStatus`, `status`, `statusReasonCategory`, `reason`, `recordedAt`); `400`, `403`, `404` y `409` con problema. `openapi/v1.json` y el cliente Orval se regeneraron. |
| Comando | `Punches/ReviewPunch.cs` | `ReviewPunchCommand (Person, Scope, PunchId, Reason, Note)` con su validador (la nota de 1 a 1,000 unidades UTF-16 con UTF-8; el comentario es opcional y el motivo obligatorio; los mensajes nunca repiten el texto). El manejador, en una transacción con el candado del trabajador: marcaje canónico en el alcance de la persona o `404`; el propio trabajador `403 ConflictOfInterest` (RN-170, con cualquier rol); la transición de RN-180 o `409 InvalidStateTransition`. Escribe la nota `ReviewComment` (06 ENT-PunchNote, con su sal y su compromiso, ADR-004), la entrada `PunchStatusChanged` con el compromiso y nunca el texto, el `PunchStatusChange` de la persona (`ActorKind` `User`) con su `seq`, y el estado y la categoría de `time.PunchView`. El marcaje nunca se toca (D18). |
| Eventos | `Punches/PunchStatusEvents.cs` | `PunchStatusChangedV1` y `WorkdayInputsChangedV1` de la fecha local del marcaje, la anterior y la siguiente. Lo comparten la escalada de 18b y las decisiones de quien revisa. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un permiso nuevo, `PunchReview.Reopen`, para HR y ADM.** 07 §2.3 tiene una sola fila `API-PunchReviews` (MGR, HR, ADM; su leyenda dice "MGR Jefe/Delegado"), pero la tabla de endpoints da `reopen-review` solo a HR y ADM, y RN-180 dice "RH". Un jefe o un delegado no reabren (`403`).
- `SUPUESTO:` **El comentario de validar es opcional y el motivo de reabrir es obligatorio.** 07 dice "con comentario" para validar y "con motivo" para reabrir; RF-VER-014 CA1 no pide comentario y la validación masiva de 18c-2 tampoco lo tendría. Un comentario enviado en blanco se rechaza en vez de guardarse vacío.
- `SUPUESTO:` **El motivo de reabrir también es una nota `ReviewComment`** (06 ENT-PunchNote no tiene un `Kind` propio para él), con su compromiso en la cadena como el comentario de validar.
- `SUPUESTO:` **El propio trabajador recibe `403 ConflictOfInterest` con cualquier rol** (RN-170: "el revisor no puede ser el propio trabajador"; 07 §1). Se compara el registro de trabajador de la persona con el del marcaje. Se revisa después del alcance: a quien no alcanza el marcaje se le responde `404` antes de decirle nada más.
- `SUPUESTO:` **Un marcaje reabierto queda "en revisión" con la categoría `ManualReview`** (RN-143): lo mandó una persona, no una señal. Validarlo deja la categoría vacía; las señales y el puntaje se quedan (son hechos).
- `SUPUESTO:` **La persona actúa en su nombre** (`OnBehalfOfUserId` nulo), también un delegado de un jefe: las delegaciones llegan con su bloque.
- `SUPUESTO:` **Validar no es una entrada de la bitácora de auditoría; reabrir sí (desde 18c-2, §4).** RN-180 pide "bitácora" en la fila `Valid` → "Reabrir revisión" y no en la de validar; 08 §4.7 lista las correcciones y RN-170 dice que validar no es una. La evidencia de una validación es el `PunchStatusChange` con su actor y su entrada en la cadena del trabajador.
- `SUPUESTO:` **Los eventos son los mismos de la escalada de 18b**: `PunchStatusChangedV1` y `WorkdayInputsChangedV1` de la fecha local ±1 (RN-004, RN-030). La notificación al trabajador de RF-VER-014 CA1 es de BLK-F1-021.
- `SUPUESTO:` **La respuesta es `200` con `PunchReviewDecision`.** 07 no fija el cuerpo de la respuesta; es el cambio de estado registrado.
- **Sin `x-rf` de RF-VER-014 todavía:** sus CA piden la notificación (CA1, BLK-F1-021) y la propuesta de invalidación (CA2, correcciones). Los endpoints declaran SEC-002, SEC-003, SEC-028 y SEC-029.
- **La semilla de TST-050** (`TestDatabase.AddCanonicalPunchAsync(…, status)`) deja la vista "en revisión" sin el cambio que la habría mandado ahí: basta para probar autorización y aislamiento. Las dos operaciones repiten la misma llave para los mismos ids, así que la segunda credencial recibe la primera respuesta (07 §1.4).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-180, D18 (validar un marcaje "en revisión": cambio de la persona, nota con compromiso en la cadena, vista válida, marcaje intacto, una sola vez) | `ReviewPunchTests.RN_180_HR_of_the_site_validates_a_punch_under_review_with_the_commitment_of_its_comment_in_the_chain_and_only_once` (integración, en CI) |
| RN-180, RN-143 (reabrir un válido con motivo obligatorio, `ManualReview`; el jefe directo valida sin comentario, entrada sin compromiso, y nunca reabre) | `ReviewPunchTests.RN_180_the_administrator_reopens_a_valid_punch_with_a_reason_and_the_direct_manager_validates_it_without_a_comment_but_never_reopens` (integración, en CI) |
| RN-170, 07 §1 (`ConflictOfInterest`), SEC-028 (alcance: `404` fuera de él) | `ReviewPunchTests.RN_170_nobody_reviews_their_own_punches_and_a_punch_out_of_the_scope_is_not_found` (integración, en CI) |
| 06 ENT-PunchNote, ADR-004 (forma de la nota; mensajes sin el texto) | `ReviewPunchValidatorTests` (13 casos) |
| 07 §2.3, SEC-029 (matriz rol × operación; `PunchReview.Reopen` solo HR y ADM) | `PermissionMatrixTranscriptionTests`; `Tst050Tests` (matriz de roles y aislamiento, en CI) |
| SEC-002, SEC-003 (los ids de otro tenant responden `404`) | `Tst050Tests.SEC_003_an_operation_with_ids_answers_404_to_the_ids_of_another_tenant` (en CI) |
| 07 §1.4 (la misma llave responde la misma decisión) | la primera de `ReviewPunchTests` |

### Pruebas

- `Jornada.IntegrationTests`: `ReviewPunchTests` (3 nuevas), los dos casos nuevos de TST-050 y, en `RiskSignalAdditionTests`, la misma señal con su otra severidad (MINOR de la revisión de 18b: la primera gana y la entrega no se vuelve *poison*). Corren en CI.
- `Jornada.Modules.TimeTracking.Tests`: `ReviewPunchValidatorTests` (13 nuevas); 302 en total.
- `Jornada.SharedKernel.Tests` 414 (la transcripción de la matriz), `Jornada.ArchitectureTests` 221 y `Jornada.Api.Tests` 204.

### Cambios a docs propuestos

- **07 §2.3:** separar `PunchReview.Reopen` (HR, ADM) de la fila `API-PunchReviews`, como ya dice la tabla de endpoints.
- **07 API-PunchReviews:** fijar los cuerpos (`comment` opcional, `reason` obligatorio, 1,000 caracteres) y la respuesta `200` con la decisión.
- **03 RN-180 / RN-143:** decir que un marcaje reabierto toma la categoría `ManualReview`.
- **06 ENT-PunchNote:** decir que el motivo de reabrir también es `ReviewComment`.
- **08 §4.7:** decir si la validación también va a la bitácora de auditoría (RN-180 la pide al reabrir y no al validar).

### Rollback

Revertir el PR. No hay migración. Los cambios de estado, sus notas y sus entradas escritos mientras tanto se quedan (append-only); una versión anterior los lee como cualquier otro cambio. La matriz vuelve a la versión 4 y `PunchReview.Reopen` desaparece de las sesiones.

## 4. Bandeja de revisión (parte 18c-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Punches/PunchEndpoints.cs` (grupo `API-PunchReviews`) | `GET /api/v1/punch-reviews?status=&severity=&signal=&workSiteId=&from=&to=&limit=&cursor=` (`PunchReviews_List`, `PunchReview.View`: MGR `T`, HR `O`, ADM `A`, AUD `O`, soporte). `status`, `severity` y `signal` se repiten (`severity=High&severity=Medium`). Responde `200` con `PunchReviewPage` (`items`, `nextCursor`); `400` con los campos inválidos y `404` para un centro que no existe. Declara SEC-002, SEC-003, SEC-028 y SEC-029. `openapi/v1.json` y el cliente Orval se regeneraron. |
| Consulta | `Punches/ListPunchReviews.cs` | `ListPunchReviewsQuery` con su validador (`status` de 07 `PunchStatus`, `UnderReview` si no viene; `severity` de `Info`, `Low`, `Medium`, `High`; `signal` del catálogo de 06 §3.6.1; fechas de negocio como la búsqueda de marcajes; página de 1 a 200; el cursor de la misma búsqueda). El manejador lee los trabajadores del alcance de la persona (Organization), filtra `time.PunchView` por estado, por `MaxSeverity` y por la existencia de una fila de `time.RiskSignal` con alguno de los códigos, y `time.Punch` por centro y fechas en la zona de referencia de cada marcaje (la misma consulta de `GET /punches`). Ordena por el rango de `MaxSeverity` (`High` 4 … `Info` 1, sin señales 0) descendente, luego por la hora original ascendente y luego por id, con *keyset* `rango:ticks` + id en el cursor, atado a los filtros en su forma canónica. |
| Elemento | `PunchReviewItem` | `punch` (el `PunchSummary` de la búsqueda), `employee` (`employeeId`, `displayName`), `maxSeverity`, `riskScore`, `signals` (los `SignalView` del detalle, con su código: quien lee la bandeja revisa a ese trabajador) y `statusSince` (el último `PunchStatusChange` del marcaje o, sin ninguno, su registro). Sin coordenadas ni fotos (04 REP-018, D31). |
| Nombre del trabajador | `Organization.Contracts/IOrganizationQueries.cs` | `GetEmployeeDisplayNamesAsync` (hasta 200 por llamada; un id que no es del tenant no se responde): el `DisplayName` de 06 ENT-Employee, el "trabajador" de REP-018. Es un dato personal: solo va en la respuesta a quien lo revisa y nunca a la bitácora técnica. |
| Orden de las señales | `Punches/RiskSignalVocabulary.cs` | `Ordered`, el orden del detalle (las del camino del marcaje en el orden del catálogo, luego las agregadas en el orden en que llegaron), compartido por el detalle y la bandeja. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"Antigüedad" es la del marcaje**: dentro de cada severidad, el más antiguo primero por su hora original, el orden en que se vacía un rezago. El tiempo que lleva en su estado se responde aparte (`statusSince`) para el indicador de SLA de UX-071; el recordatorio del SLA sigue fuera (sin job ni evento en 07).
- `SUPUESTO:` **La severidad que ordena y filtra es la más alta del marcaje** (06 ENT-PunchView `MaxSeverity`). Un marcaje "en revisión" sin señales (p. ej. por una verificación fallida sin señal) va al final, después de `Info`.
- `SUPUESTO:` **`signal` lee `time.RiskSignal`**, que guarda las señales desde la parte 18a; un marcaje anterior (si existiera en algún ambiente) no tendría filas y no aparecería con ese filtro.
- `SUPUESTO:` **Los filtros `status`, `severity` y `signal` aceptan varios valores** (como `status` de `GET /punches`); `status` sin valor es `UnderReview`, la bandeja de 07.
- `SUPUESTO:` **El alcance es el de `PunchReview.View`** y nada más: la matriz da `Punch.View` a los mismos roles con el mismo alcance o uno mayor, así que el resumen del marcaje no muestra nada que la persona no pudiera leer en `GET /punches/{id}`. Un centro fuera del alcance pero existente responde `200` sin elementos (como la búsqueda), uno que no existe `404`.
- `SUPUESTO:` **Sin columna "revisor"** (REP-018 la lista): el revisor de un marcaje validado está en su `PunchStatusChange`, y la bandeja muestra sobre todo marcajes sin revisar. Se agrega cuando el reporte REP-018 se construya.
- `SUPUESTO:` **El nombre del trabajador viene de Organization en una consulta por página**, no de una copia en TimeTracking: no hay proyección de nombres en 06 y el nombre puede cambiar.
- **Sin `x-rf` de RF-VER-014 todavía**, como en 18c-1: la bandeja es parte de él, pero sus CA piden la notificación y la propuesta de invalidación.
- **Reabrir deja una entrada en la bitácora de auditoría** (MINOR de la revisión de 18c-1): RN-180 pone "bitácora" en la fila `Valid` → "Reabrir revisión". `ReviewPunchHandler` registra `PunchReviewReopened` al final del comando, después de los hechos encadenados del trabajador y en la misma transacción: entidad `Punch`, actor el revisor, alcance con el `changeId` y el cambio `Status` de `Valid` a `UnderReview`. El motivo se queda en su nota cifrada y nunca llega a la bitácora. `SUPUESTO:` validar sigue sin entrada (RN-180 no la pide); la pregunta para el dueño es si también se audita (08 §4.7).
- **Rendimiento:** el índice filtrado `IX_PunchView_UnderReview` (6c) cubre el estado, el trabajador, `MaxSeverity` y `RiskScore`; el orden por rango se calcula en SQL sobre los marcajes que quedan después de los filtros. Con `status=Valid` sobre todo un tenant grande la consulta recorre más filas; la bandeja normal es `UnderReview`.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-VER-014 (bandeja: orden por severidad y antigüedad, trabajador, señales con código, puntaje, `statusSince`, páginas con cursor; un validado sale de la bandeja) | `ReviewInboxTests.RF_VER_014_the_inbox_lists_the_punches_under_review_by_severity_then_age_with_their_worker_and_signals_by_pages` (integración, en CI) |
| RF-VER-014 ("filtrable por centro, motivo, fecha y riesgo"), SEC-028 (alcance de HR por centro; `403` a un trabajador; `404` de un centro que no existe) | `ReviewInboxTests.RF_VER_014_the_inbox_filters_by_status_severity_signal_site_and_dates_within_the_scope_of_the_reviewer` (integración, en CI) |
| 07 §1.5 (forma de los filtros y del cursor) | `ListPunchReviewsValidatorTests` (20 casos) |
| RN-180 ("bitácora" al reabrir: una entrada `PunchReviewReopened` sin el motivo; validar no deja ninguna), 08 §4.7 | `ReviewPunchTests.RN_180_the_administrator_reopens_a_valid_punch_with_a_reason_and_the_direct_manager_validates_it_without_a_comment_but_never_reopens` (integración, en CI) |
| 06 ENT-Employee `DisplayName` (lectura por id, límite, id ajeno omitido) | `PunchPipelineTests.The_names_of_the_work_sites_and_of_the_workers_and_the_fingerprints_of_the_entries_are_read_by_id_and_an_unknown_one_is_not_answered` (integración, en CI) |
| 07 §2.3, SEC-029; SEC-002, SEC-003 | `Tst050Tests` (matriz de roles, aislamiento y el `workSiteId` de otro tenant, en CI) |

### Pruebas

- `Jornada.IntegrationTests`: `ReviewInboxTests` (2 nuevas), el caso nuevo de TST-050, la lectura de nombres en `PunchPipelineTests` y la entrada de auditoría al reabrir en `ReviewPunchTests`. Corren en CI.
- `Jornada.Modules.TimeTracking.Tests`: `ListPunchReviewsValidatorTests` (20 nuevas); 322 en total.
- `Jornada.ArchitectureTests` 221, `Jornada.Modules.Attendance.Tests` 321 (su doble de `IOrganizationQueries`) y `Jornada.Api.Tests` 204.

### Cambios a docs propuestos

- **07 API-PunchReviews:** fijar la forma de `PunchReviewPage` y de su elemento (resumen, trabajador, severidad, puntaje, señales, `statusSince`), que los filtros se repiten y que `status` vacío es `UnderReview`.
- **07 / 09 UX-071:** decir qué es "antigüedad": la del marcaje (como aquí) o el tiempo en revisión.
- **04 REP-018:** decir de dónde sale la columna "revisor" (el `PunchStatusChange` más reciente de una persona).
- **08 §4.7:** agregar la reapertura de una revisión (`PunchReviewReopened`) a las acciones que se auditan, como pide RN-180.

### Rollback

Revertir el PR. No hay migración. La bandeja solo lee; las entradas `PunchReviewReopened` escritas mientras tanto se quedan en la bitácora (append-only) y una versión anterior las lista como cualquier otra. `GetEmployeeDisplayNamesAsync` sale del contrato de Organization junto con su único consumidor.

## 5. Validación masiva (parte 18c-3)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Punches/PunchEndpoints.cs` (grupo `API-PunchReviews`) | `POST /api/v1/punch-reviews/validate-batch` (`PunchReviews_ValidateBatch`, `PunchReview.Resolve`, el permiso de la validación individual), cuerpo `{"punchIds": […], "comment": …}`. Pide `Idempotency-Key` (07 §1.4), rechaza miembros desconocidos y responde `200` con `PunchValidationBatchResult`: un resultado por marcaje en el orden de la petición (07 §4.4, "resultado por elemento"); `400` con los campos inválidos y `404` si algún marcaje no existe o está fuera del alcance. Declara SEC-002, SEC-003, SEC-028 y SEC-029. `openapi/v1.json` y el cliente Orval se regeneraron. |
| Comando | `Punches/ValidatePunchBatch.cs` | `ValidatePunchBatchCommand (Person, Scope, PunchIds, Comment)` con su validador: de 1 a 50 marcajes, sin repetidos, y el comentario con las reglas de la validación individual (`ReviewPunchValidator`; los mensajes nunca repiten el texto). |
| Manejador | `ValidatePunchBatchHandler` | En la transacción del lote: lee los marcajes canónicos pedidos; si falta alguno o alguno es de un trabajador fuera del alcance, `404` para todo el lote y no valida nada. Luego valida cada uno con el manejador de la validación individual (`ReviewPunchHandler`, inyectado), con sus mismas comprobaciones y escrituras: nota propia con su sal y su compromiso, `PunchStatusChange`, entrada `PunchStatusChanged` y vista. Los toma ordenados por el id de su trabajador y luego por su posición, para que dos lotes tomen los candados por trabajador (05 §5.5) en el mismo orden y nunca se esperen en ciclo, y responde en el orden de la petición. |
| Resultado | `PunchValidationOutcome` | `punchId`, `outcome` (`Validated`, o el código de la validación individual: `ConflictOfInterest`, `InvalidStateTransition`, `PunchBusy`) y `decision` (la `PunchReviewDecision` de un validado; nula si no). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **a lo más 50 marcajes por lote**, el tamaño de un lote de sincronización (07 §4.2); 07 no fija el de la validación masiva.
- `SUPUESTO:` **un marcaje que no existe o está fuera del alcance da `404` a todo el lote** en vez de un resultado por elemento: un "no encontrado" por elemento respondería `200` a los ids de otro tenant (SEC-003) y diría cuáles existen. Los demás motivos (RN-170, RN-180, el candado) sí son por elemento.
- `SUPUESTO:` **un comentario opcional para todo el lote**, como en la validación individual; cada marcaje validado guarda su propia nota con esa misma frase, con su sal y su compromiso (06 ENT-PunchNote).
- `SUPUESTO:` **el permiso es `PunchReview.Resolve`**, el de la validación individual (07 §2.3, fila `API-PunchReviews`). La tabla de endpoints de 07 lista MGR, HR y ADM para `validate-batch`, y la leyenda de 07 §2.3 dice "MGR Jefe/Delegado": un delegado valida en lote igual que uno por uno, sin cambio a 07 (corregido en 18d por el MINOR 4820806117 de [#249](https://github.com/Eduard0corona/ChecadorDigital/pull/249)).
- `SUPUESTO:` **el propio marcaje del revisor se salta con `ConflictOfInterest`** y no detiene el lote (RN-170).
- `SUPUESTO:` **sin `batchId` ni `serverInstant`** en la respuesta (07 §4.4 los muestra para la sincronización): cada decisión ya lleva su `changeId` y su `recordedAt`.
- **Sin entrada de auditoría:** la validación individual no la tiene (§3, RN-180) y el lote es la suma de validaciones.
- **RN-206 permite la validación masiva de marcajes en revisión** y prohíbe las acciones masivas sobre correcciones; esta parte no toca correcciones.
- **Los 4 MINOR de la revisión de 18c-2** (solo pruebas): la bandeja se recorre con `?limit=1` hasta el final con dos marcajes de la misma severidad y la misma hora, así corren contra SQL Server las tres ramas del cursor (rango menor, mismo rango a una hora posterior y desempate por id en el orden de SQL Server); las señales de los dos `High` llegan en orden inverso a la hora de sus marcajes, para que el orden por antigüedad del marcaje no coincida con el de `statusSince`; un cursor de un tick más que `DateTime.MaxValue` se rechaza con `400`; y la entrada `PunchReviewReopened` fija quién reabrió (`ActorUserId` y `ActorRole`).

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-206, 07 §4.4 (un resultado por marcaje en el orden de la petición; uno no válido no detiene a los demás; nota, cambio y entrada por marcaje; cadenas verificadas; la misma llave responde lo mismo; salen de la bandeja) | `ValidateBatchTests.RN_206_a_reviewer_validates_several_punches_under_review_at_once_with_one_result_per_punch_in_order` (integración, en CI) |
| RN-170 (el propio marcaje se salta), SEC-028 (fuera del alcance, de otro tenant o inexistente: `404` para el lote), 07 §2.3 (`403` a un trabajador y a un auditor), forma del lote | `ValidateBatchTests.RN_170_a_batch_skips_the_own_punches_and_is_not_found_with_a_punch_out_of_reach` (integración, en CI) |
| 06 ENT-PunchNote, 07 §1 (forma del lote; mensajes sin el texto) | `ValidatePunchBatchValidatorTests` (6 casos) |
| 07 §2.3, SEC-029; SEC-002, SEC-003 (el `punchIds[]` de otro tenant responde `404`) | `Tst050Tests` (matriz de roles y aislamiento, en CI) |
| RF-VER-014 (bandeja de 18c-2: las tres ramas del cursor, el orden por antigüedad del marcaje), RN-180 (quién reabrió) | `ReviewInboxTests.RF_VER_014_the_inbox_lists_the_punches_under_review_by_severity_then_age_with_their_worker_and_signals_by_pages`, `ReviewPunchTests.RN_180_the_administrator_reopens_a_valid_punch_with_a_reason_and_the_direct_manager_validates_it_without_a_comment_but_never_reopens` (integración, en CI), `ListPunchReviewsValidatorTests` (cursor de un tick más que el máximo) |

### Pruebas

- `Jornada.IntegrationTests`: `ValidateBatchTests` (2 nuevas) y el caso nuevo de TST-050. Corren en CI.
- `Jornada.Modules.TimeTracking.Tests`: `ValidatePunchBatchValidatorTests` (6 nuevas) y un caso nuevo de `ListPunchReviewsValidatorTests`; 329 en total.
- Pruebas reforzadas por los MINOR de 18c-2: `ReviewInboxTests` y `ReviewPunchTests` (integración, en CI).

### Cambios a docs propuestos

- **07 API-PunchReviews:** fijar el cuerpo de `validate-batch` (`punchIds` de 1 a 50 sin repetidos, `comment` opcional), su resultado por elemento (`outcome` con los códigos de la validación individual y la decisión) y que un id inexistente o fuera del alcance da `404` al lote.

### Rollback

Revertir el PR. No hay migración. Las validaciones hechas en lote mientras tanto son las mismas filas que las individuales (append-only) y se quedan.

## 6. Viaje imposible (parte 18d)

| Qué | Dónde | Cómo |
|---|---|---|
| Política | `Organization.Contracts/PunchContext.cs`, `Organization/Policies/PunchPolicyValues.cs` | `Verification.impossible_travel_kmh` (03 §12.3: 250 km/h; el catálogo ya la tenía, de 1 a 2,000) llega a `PunchPolicies.ImpossibleTravelKmh`, resuelta por fecha como las demás llaves del marcaje: diez llaves y la regla, en una sola lectura. |
| Núcleo | `TimeTracking/Domain/ImpossibleTravel.cs` | `DistanceKm`: haversine sobre el radio medio de la Tierra (6,371.0088 km). `Exceeds(earlier, later, thresholdKmh)`: la distancia menos las precisiones de ambas lecturas, contra umbral × horas entre los dos marcajes, sin dividir entre un tiempo que puede ser cero. |
| Lectura guardada | `Domain/LocationReading.cs` | `FromMessage` lee de vuelta el texto `lat=…\|lon=…\|acc=…\|fix=…` que el camino del marcaje cifra en `time.PunchLocation` (05 §5.3). Solo acepta exactamente ese formato. |
| Detector | `Punches/ImpossibleTravelDetector.cs` | Consumidor de `PunchRecordedV1` en el worker (05 §7.1 paso 9). Lee el marcaje con su lectura y los marcajes del mismo trabajador con lectura comparable justo antes y justo después en hora confiable (RN-007), por el índice `(TenantId, EmployeeId, TrustedOccurredAtUtc, Id)`. Descifra las lecturas solo en memoria. Si un par supera el umbral, envía `AddRiskSignalCommand` (18b) por el segundo del par: `ImpossibleTravel` `Medium`, detector `ImpossibleTravel`. Si el candado del trabajador está ocupado, la entrega se revierte y se reintenta. Una lectura ilegible se salta con el evento de log 1802, que solo lleva el motivo (un enumerado). |
| Registro | `TimeTrackingModule.AddTimeTrackingWorker` | El consumidor va junto al de `AddRiskSignalV1`. El host Worker ya registraba el cifrado y Organization, y su rol de SQL hereda la lectura de `time.PunchLocation` del rol de la aplicación. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **siempre `Medium`, "sin viaje registrado"** (RN-147). `BusinessTrip` llega con su bloque, y con él el `Info` de quien está de viaje y la revalidación de RN-145.
- `SUPUESTO:` **la distancia se toma menos las precisiones de las dos lecturas.** RN-147 dice "haversine / Δt" y no habla de la precisión. Así, dos lecturas cuyos círculos se tocan nunca son un viaje: una lectura con 5 km de precisión, un minuto después de otra en la misma ciudad, no es un trayecto a 300 km/h. Dos marcajes en el mismo instante son imposibles en cuanto sus círculos se separan.
- `SUPUESTO:` **"consecutivos" son los marcajes del trabajador con lectura comparable más cercanos en hora confiable, antes y después.** Un marcaje sin lectura (la regla no la pidió, o la retención ya la borró) no corta la comparación. Se compara también con el siguiente porque un marcaje offline puede llegar después de uno posterior (05 §7.1); entonces el que ya estaba es el segundo del par y es el que recibe la señal. Dos marcajes en el mismo instante son cada uno el anterior del otro, así que los dos pueden recibir la señal; entre varios a la misma hora se toma el de id mayor, para que un reintento elija el mismo.
- `SUPUESTO:` **no se comparan lecturas simuladas** (ya llevan `MockLocationDetected`, `High`), **suprimidas ni de marcajes invalidados.**
- `SUPUESTO:` **el umbral es la política del trabajador a la hora del segundo marcaje del par**, o la del tenant si no tiene relación vigente a esa hora.
- `SUPUESTO:` **las lecturas se descifran de `time.PunchLocation` en el worker, en vez de usar `EmployeePunchState.LastLocationCell`** (06: geohash de 5 caracteres, ~5 km, "para `ImpossibleTravel`"). La celda solo guarda el último marcaje, así que no sirve para un marcaje que llega tarde, y su error de ~5 km daría falsos positivos en trayectos cortos. La columna sigue sin escribirse. La lectura descifrada no sale del worker: no se registra, no se guarda en otro lado y no se envía.
- **Sin `x-rf` de RF-VER-012:** su CA1 (`SharedDevice`) espera a BLK-F1-011–013.
- **Sin evento nuevo:** la señal y el cambio de estado publican los eventos de 18b.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RF-VER-012 CA2, TST-065 (viaje imposible): CDMX 09:00 y Monterrey 09:30 → `ImpossibleTravel` `Medium` `Async` en el segundo, "en revisión" con `AsyncSignalEscalation`; el marcaje no se toca (D18); la cadena verifica; una caminata de 2 km en 10 min y una lectura simulada no | `StructureEndpointsImpossibleTravelTests.RF_VER_012_CA2_a_punch_in_Monterrey_half_an_hour_after_one_in_Mexico_City_goes_to_review_with_ImpossibleTravel_and_a_walk_or_a_simulated_reading_does_not` (integración, en CI) |
| RN-147 con una entrega tardía (el marcaje anterior marca al siguiente) e idempotencia al llegar la entrega retenida | `StructureEndpointsImpossibleTravelTests.RN_147_a_punch_whose_delivery_comes_late_flags_the_punch_after_it_and_the_late_delivery_adds_nothing_more` (integración, en CI) |
| RN-147 (haversine / Δt contra el umbral), RF-VER-012 CA2 (704 km en 30 min) | `ImpossibleTravelTests` (15 casos) |
| 03 §12.3 `Verification.impossible_travel_kmh` en el contexto del marcaje | `PunchPolicyValuesTests`, `StructureEndpointsTests` (`PunchPolicies`) |

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: `ImpossibleTravelTests` (15 nuevas). `PunchGeofenceTests` y `ServerTimeTests` reciben la llave nueva.
- `Jornada.Modules.Organization.Tests`: `PunchPolicyValuesTests` lee la llave nueva con su candidato más específico.
- `Jornada.IntegrationTests`: las 2 nuevas de `StructureEndpointsTests` (archivo `StructureEndpointsTests.ImpossibleTravel.cs`), con una API y un worker reales que comparten la base, el reloj y la raíz de las KEK locales. `RiskSignalAdditionTests.Worker` acepta servicios que reemplazar al final. Corren en CI.
- Lo que lleva de los MINOR de 18c-3 ([#249](https://github.com/Eduard0corona/ChecadorDigital/pull/249)): en `ValidateBatchTests` el lote con un marcaje ajeno lleva otro que sigue "en revisión" al alcance de RH; tras los tres `404` no tiene `ReviewValidated` y la cadena de su trabajador no creció, y un lote de RH solo con él responde `Validated` (el control positivo). La nota de §3 y §5 cita la leyenda de 07 §2.3 ("MGR Jefe/Delegado") y retira la propuesta de cambio a 07 sobre el delegado.

### Cambios a docs propuestos

- **06 ENT-EmployeePunchState:** decir que `LastLocationCell` no se usa para `ImpossibleTravel` (el detector lee las lecturas cifradas de `ENT-PunchLocation` en el worker) o retirarla.
- **03 RN-147:** fijar que la distancia se toma menos las precisiones, qué marcajes son "consecutivos" (los que tienen lectura comparable, antes y después) y que las lecturas simuladas no se comparan.
- **06 §5.3 (`PunchSignalAdded.detector`):** listar `ImpossibleTravel` entre los detectores.

### Rollback

Revertir el PR. No hay migración. Las señales `ImpossibleTravel` agregadas mientras tanto son filas `Async` con su entrada en la cadena (append-only) y se quedan; los marcajes que mandaron a revisión se resuelven en la bandeja.

## 7. Fuera de secuencia desde Attendance (parte 18e)

El camino del marcaje decide la secuencia con los marcajes que ya tiene, en el orden en que llegan (RF-MAR-004). El recálculo de la jornada vuelve a emparejar los marcajes vigentes en el orden de su hora (RN-022, RN-024), así que puede encontrar fuera de secuencia un marcaje que entró en secuencia: la salida tardía de RN-005 (después de `ClockIn + open_workday_max_hours`, cuando el camino del marcaje ya había cerrado la jornada y la tomó como una salida sin entrada), o un marcaje que queda detrás de otro que llegó después (CP-31 b, cuando exista el canal offline). RN-022 dice que ese marcaje pasa a "en revisión" (D18); esta parte lo hace.

| Qué | Dónde | Cómo |
|---|---|---|
| Envío | `Attendance/Workdays/OutOfSequenceSignals.cs`, `RecalculateWorkday.cs` | Cada recálculo de la fecha, cambien o no sus filas, arma con `ToSend` un `AddRiskSignalV1` (`OutOfSequence`, `Medium`) por cada marcaje fuera de secuencia de las jornadas calculadas, una vez cada uno y en el orden de las jornadas. Los comandos van al outbox en la transacción del recálculo, junto con las filas y `WorkdayRecalculatedV1` cuando algo cambió. Attendance no infiere de `SegmentsJson` qué ya envió. |
| Aceptación | `TimeTracking/Domain/SignalEscalation.cs` (`AcceptsFromAttendance`), `AddRiskSignal.cs` (validador), `AddRiskSignalConsumer.cs` | Attendance puede agregar lo que acepta `Accepts` y además `OutOfSequence` con la severidad de su catálogo (`Medium`). Ningún otro detector puede agregarlo. El comando de 18b agrega la señal `Async` con su entrada `PunchSignalAdded` (detector `Attendance`) y, como RN-022 siempre manda a revisión, el cambio `AsyncSignalEscalation` con su entrada `PunchStatusChanged`, la categoría `OutOfSequence` en la vista y los eventos de 18b. El marcaje nunca se toca. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Attendance también agrega `OutOfSequence` después del marcaje**, aunque 06 §3.6.1 lo da al camino del marcaje (la pregunta que dejó abierta 18b, §2). Solo Attendance, y solo con `Medium`.
- **Cada recálculo envía el marcaje otra vez, y TimeTracking lo agrega una vez.** El comando es idempotente: un marcaje guarda una señal de cada código (la llave única de 18a), y el segundo comando no escribe nada, ni señal, ni entrada en la cadena, ni cambio de estado. Por eso un marcaje que quien revisa validó sigue válido (RN-180: solo una señal nueva lo regresa a revisión), y el recálculo no entra en un ciclo: el comando que no cambia nada no publica `PunchStatusChangedV1`, que es lo que vuelve a encolar la fecha. Antes, la parte infería de `SegmentsJson` qué marcajes ya había enviado; la revisión de [#251](https://github.com/Eduard0corona/ChecadorDigital/pull/251) mostró que las filas que escribió BLK-F1-017 ya traen la anomalía sin haber enviado el comando, así que esos marcajes nunca habrían llegado a revisión.
- `SUPUESTO:` **una fila escrita antes de 18e envía su marcaje con el siguiente recálculo de su fecha**, cambie o no. Una fecha que no se vuelva a recalcular no lo envía: no hay datos de producción anteriores a 18e (dev y staging no tienen datos reales, §1), así que no se hace un reenvío único de las fechas existentes (`PREGUNTA ABIERTA`: si se quiere uno para staging, o como paso del despliegue).
- `SUPUESTO:` **también se envían los marcajes que el camino del marcaje ya marcó fuera de secuencia al registrarse.** Attendance no lee las señales de un marcaje, y el comando no agrega nada a un marcaje que ya tiene la señal.
- `SUPUESTO:` **la señal no se retira cuando el marcaje vuelve a quedar en secuencia** (RN-022, borde: una corrección invalida el primero de dos `ClockIn` y el recálculo usa el segundo). La señal es append-only y el marcaje sigue "en revisión" hasta que alguien lo valida. Las correcciones llegan con BLK-F1-019.
- `SUPUESTO:` **un marcaje que sale de la secuencia, vuelve a ella y sale otra vez no vuelve a escalar**, porque ya tiene la señal (la llave única de 18a). Solo puede pasar con correcciones.
- **Sin evento nuevo:** el comando `AddRiskSignalV1` ya estaba en 07 §5.2. Lo nuevo es que Attendance lo envía con un código más.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| RN-022 ("otro caso → `OutOfSequence(p)`; p → `UnderReview`"), RN-005 (salida tardía), D18, la parte de Attendance de TST-031 (b): una salida 17 h después de la entrada se registra válida; el recálculo la reporta y envía `AddRiskSignalV1`; TimeTracking la manda a revisión con `AsyncSignalEscalation` y la categoría `OutOfSequence`; el marcaje no se toca; la cadena verifica; cada recálculo siguiente la envía otra vez y TimeTracking no agrega nada (una señal, las mismas entradas); ya validada, sigue válida | `WorkdayEndToEndTests.RN_022_an_exit_17_h_after_its_entry_is_valid_when_recorded_and_the_recalculation_sends_it_to_review_with_OutOfSequence_and_a_validation_stays` (integración, en CI) |
| RN-022, D18: una fila escrita antes de 18e (la anomalía guardada sin su comando) envía el marcaje con el siguiente recálculo de su fecha, aunque la fila no cambie, y el marcaje pasa a revisión | `WorkdayEndToEndTests.RN_022_a_row_written_before_part_18e_sends_its_punch_out_of_sequence_with_the_next_recalculation_of_its_date_though_nothing_changes` (integración, en CI) |
| RN-022: cada marcaje fuera de secuencia se envía una vez por recálculo, aunque dos jornadas de la fecha lo reporten; un faltante no se envía; en el orden de la jornada | `OutOfSequenceSignalsTests` (3 casos) |
| La aceptación de `OutOfSequence` solo desde Attendance y solo con `Medium` | `SignalEscalationTests.RN_022_Attendance_also_adds_OutOfSequence_with_its_severity_and_nothing_else_of_the_punch_path`, `SignalEscalationTests.The_command_refuses_a_signal_of_the_punch_path_or_a_severity_outside_its_catalogue`, `RiskSignalAdditionTests.SEC_002_a_command_that_could_never_be_kept_is_dropped_and_a_tenant_never_reaches_the_punch_of_another` |

### Pruebas

- `Jornada.Modules.Attendance.Tests`: `OutOfSequenceSignalsTests` (3 nuevas).
- `Jornada.Modules.TimeTracking.Tests`: un caso nuevo en `SignalEscalationTests` y tres casos más en la prueba del validador.
- `Jornada.IntegrationTests`: las dos nuevas de `WorkdayEndToEndTests`, cuyo worker ahora también registra `AddTimeTrackingWorker`. `RiskSignalAdditionTests` descarta `NearDuplicate` y `OutOfSequence` con `High` en vez de `OutOfSequence` con `Medium`. Corren en CI.
- Lo que lleva de los MINOR de 18d ([#250](https://github.com/Eduard0corona/ChecadorDigital/pull/250)), en `StructureEndpointsTests.ImpossibleTravel.cs`: `RN_147_the_limit_is_the_policy_of_the_worker_at_the_time_of_the_second_punch_of_each_pair` guarda `Verification.impossible_travel_kmh = 20` desde el 16-oct; el par del 15-oct a 40 km/h no da señal (250 a esa hora) y el primer marcaje del 16-oct, a unos 51 km/h, sí, aunque los tres se entreguen el 16-oct. `RN_147_a_punch_without_a_reading_does_not_break_the_comparison_and_a_suppressed_reading_or_an_invalidated_punch_is_never_compared` cubre los filtros de `Comparable()`: un marcaje intermedio sin lectura no corta la comparación, y un vecino con la lectura suprimida o `Invalidated` nunca se compara. Quitar cualquiera de los dos filtros, o resolver la política con la hora del primer marcaje, hace fallar una de ellas.

### No cubre

- CP-31 (b) completo: el `ClockIn` offline de las 08:55 que llega a las 12:00 necesita el canal offline (BLK-F1-013), y el retardo recalculado llega con BLK-F2-005. La salida tardía ejercita la misma rama: un marcaje en secuencia al registrarse que el recálculo deja fuera de ella.
- Las correcciones que sacan o regresan un marcaje de la secuencia (BLK-F1-019).

### Cambios a docs propuestos

- **06 §3.6.1:** decir que `OutOfSequence` también lo agrega Attendance después del marcaje, con `AddRiskSignalV1`.
- **07 §5.2 (`AddRiskSignalV1`):** listar `OutOfSequence` junto a `PunchDuringAbsence` entre las señales que envía Attendance.
- **05 §7.1 paso 9:** agregar que el recálculo de Attendance envía `OutOfSequence` para el marcaje que RN-022 deja fuera de secuencia.

### Rollback

Revertir el PR. No hay migración. Las señales `OutOfSequence` agregadas mientras tanto son filas `Async` con su entrada en la cadena (append-only) y se quedan; los marcajes que mandaron a revisión se resuelven en la bandeja. Los comandos que queden en el outbox al revertir se descartan con el log 1801 (`NotOfADetectorAfterThePunch`), sin reintentarse.

## 8. Cierre (parte 18f)

Esta parte prueba la parte de jornada de TST-066 y revisa contra 10 BLK-F1-018 lo que el bloque deja terminado y lo que espera a otros bloques. No cambia código de producción.

TST-066 pide que un marcaje `UnderReview` con señal `High` cuente provisionalmente, con indicador, en la jornada, los retardos, las faltas y la exportación a nómina, y que por sí solo no genere falta, descuento ni incidencia (PRV-022, RN-030, RN-143). De esas cuatro, la jornada y el hecho diario ya existen (BLK-F1-016 y BLK-F1-017); los retardos llegan con BLK-F2-005, las faltas con BLK-F2-010 y la exportación a nómina con BLK-F1-029 y BLK-F3-002.

| Qué | Dónde | Cómo |
|---|---|---|
| La jornada con un marcaje en revisión | `WorkdayEndToEndTests` (API, worker y módulos reales) | Entrada a las 09:00 y salida a las 18:00, válidas: 540 min brutos y 480 efectivos, nada provisional. A las 18:05 Attendance agrega `PunchDuringAbsence` `High` a la entrada, que pasa a "en revisión" (puntaje 60). El recálculo que pide el cambio de estado deja las mismas horas, las 480 provisionales y la bandera `Provisional` (RN-031). No abre faltantes, no reporta anomalías, no envía `OutOfSequence` y los marcajes siguen siendo los mismos dos, con sus filas idénticas columna por columna (también después de validar; el worker es dueño de la base y el `DENY UPDATE` no lo detendría). El hecho diario cuenta el día como trabajado, con `IsProvisional` y sin faltantes abiertos. Al validarlo (RN-030 (3)), el recálculo deja las mismas 480 sin nada provisional. |
| El núcleo | `WorkdayCalculatorTests.RN_030_a_punch_under_review_makes_the_workday_provisional`, `PunchPairingTests.RN_020_and_RN_030_a_punch_under_review_counts_and_its_segment_is_provisional_and_a_disputed_value_marks_it_disputed` (BLK-F1-016) | El motor cuenta el marcaje en revisión y marca provisional su segmento. Es la capa U de TST-066. |

### Revisión de "Terminado cuando" (10 BLK-F1-018)

| Criterio | Estado | Dónde, o qué falta |
|---|---|---|
| RF-VER-012 CA1 (`SharedDevice`) | Pendiente | Necesita el `DeviceId` del marcaje (BLK-F1-011 a BLK-F1-013) y la ventana sin política de 03 §12.3. |
| RF-VER-012 CA2 (`ImpossibleTravel`) | Cubierto (18d) | `ImpossibleTravelTests.RF_VER_012_CA2_a_punch_in_Mexico_City_at_0800_and_another_in_Monterrey_at_0830_is_an_impossible_trip` y la de integración `StructureEndpointsImpossibleTravelTests.RF_VER_012_CA2_a_punch_in_Monterrey_half_an_hour_after_one_in_Mexico_City_goes_to_review_with_ImpossibleTravel_and_a_walk_or_a_simulated_reading_does_not`. |
| RF-VER-014 CA1 (API) | Cubierto en la API (18c-1), salvo el aviso | El jefe directo valida (`ReviewPunchTests.RN_180_the_administrator_reopens_a_valid_punch_with_a_reason_and_the_direct_manager_validates_it_without_a_comment_but_never_reopens`), queda quién y cuándo en `time.PunchStatusChange` y en la cadena, y sale `PunchStatusChangedV1` (`ReviewValidated`). La notificación al trabajador es de BLK-F1-021. |
| TST-065 | Parte de viaje imposible | `SharedDevice` espera a BLK-F1-011 a BLK-F1-013; `DeviceIntegrityFailed`, a BLK-F1-011. |
| TST-066 | Parte de jornada (U e I) | Esta parte. Los retardos (BLK-F2-005), las faltas (BLK-F2-010) y la exportación a nómina (BLK-F1-029, BLK-F3-002), con sus bloques. |
| TST-082 | Parte del esquema (18a) | `RiskSignalSchemaTests.D35_the_table_takes_every_name_of_the_catalogue_and_refuses_any_other_signal`. El *watchdog* de evidencia (`EvidenceNotReceived`) espera a BLK-F1-023. |

También quedan fuera del bloque, como dice el encabezado: la severidad y los pesos por tenant (03 §12.3 no tiene llave ni tabla, y por eso SEC-021 no se declara), el recordatorio por SLA (sin job ni evento en 07; notificaciones en BLK-F1-021) y `QrTokenReplayed` (BLK-F1-024).

**Registros de los gates:** ningún RF ni SEC del bloque entra a `tools/gates/implemented-rf.txt` o `implemented-sec.txt`. RF-VER-012 tiene pendiente su CA1, RF-VER-014 su CA2 (la propuesta de invalidar, BLK-F1-019) y SEC-021 la configuración por tenant. Así, los gates no exigen pruebas que todavía no pueden existir.

### Trazabilidad

| ID | Prueba(s) |
|---|---|
| TST-066 (parte de jornada), RN-030 (1) y (3), RN-031 (`Provisional`), PRV-022: un marcaje "en revisión" por una señal `High` cuenta provisionalmente en la jornada y en el hecho diario; sin faltantes, sin anomalías y sin descuento; al validarse cuenta como válido con las mismas horas | `WorkdayEndToEndTests.TST_066_a_punch_under_review_with_a_High_signal_counts_provisionally_in_its_workday_and_its_daily_fact_and_never_lacks_or_loses_hours` (integración, en CI) |

### Pruebas

- `Jornada.IntegrationTests`: la nueva de `WorkdayEndToEndTests`. Corre en CI.

### No cubre

- Que el día con un marcaje en revisión nunca sea falta (RN-030 (1), RN-124): todavía no hay faltas (BLK-F2-010). Hoy el hecho diario cuenta el día como trabajado.
- Los retardos y las extras provisionales (RN-030 (2), BLK-F2-005) y la exportación a nómina con su indicador (BLK-F1-029, BLK-F3-002).

### Cambios a docs propuestos

- **11 TST-066:** listar también BLK-F1-017 (el hecho diario), BLK-F2-005 (los retardos) y BLK-F1-029 o BLK-F3-002 (la exportación a nómina). Hoy la fila lista BLK-F1-016, BLK-F1-018 y BLK-F2-010.

### Rollback

Revertir el PR. Solo agrega una prueba y la nota.

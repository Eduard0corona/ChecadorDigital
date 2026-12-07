# BLK-F1-018 — Señales de riesgo y bandeja de revisión de marcajes (TimeTracking)

> **Estado (7-dic-2026):** en curso. Parte 18a (`time.RiskSignal`, §1) fusionada ([#245](https://github.com/Eduard0corona/ChecadorDigital/pull/245)); parte 18b (señal asíncrona, §2) en revisión.
>
> **Desviación del plan, aprobada por el dueño (7-dic-2026, "Avanzar 18a–18e"):** el bloque empieza sin BLK-F1-013 (sincronización offline), que sigue saltado con BLK-F1-011 a BLK-F1-015, igual que los bloques anteriores de F1 ("Adelantar F1", 3-dic-2026). Las partes que no dependen del canal móvil se construyen ahora, cada una con sus `SUPUESTO:` visibles en su PR; lo que necesita el dispositivo o el *watchdog* de evidencia espera a sus bloques.
>
> El bloque (10 BLK-F1-018) guarda cada señal de riesgo de un marcaje con su severidad (06 ENT-RiskSignal, RN-143, D35), agrega señales después del marcaje sin tocarlo (D18), pasa a "en revisión" el marcaje que cruza los umbrales (RN-144, RN-180) y da a quien revisa una bandeja para validar o reabrir (RF-VER-014, RN-170, RN-206). El catálogo de 06 §3.6.1, el puntaje (RN-143), el estado inicial, la máquina de estados y la tabla `time.PunchStatusChange` ya existen (BLK-F1-006). Se entrega en partes, cada una en su PR:
>
> 1. **18a — `time.RiskSignal`** (§1): la tabla con el catálogo de 06 §3.6.1 en sus restricciones (D35, la parte de TST-082 que es del esquema), append-only con borrado solo por retención (TST-046). `RecordPunch` guarda en ella las señales del camino del marcaje en la misma transacción, y el detalle del marcaje (`GET /punches/{id}`) las lee de ella en vez de leerlas del cuerpo de su entrada de la cadena.
> 2. **18b — señal asíncrona:** el comando que agrega una señal a un marcaje ya guardado. Escribe la fila `Async`, su entrada `PunchSignalAdded` (06 §5.3: `punchId`, `signal`, `severity`, `detector`) y recalcula `RiskScore` y `MaxSeverity` de `time.PunchView`. Si el marcaje está `Valid` y cruza `review_min_severity` o `risk_score_threshold` (RN-144), registra el cambio `AsyncSignalEscalation` a `UnderReview` con su entrada `PunchStatusChanged` (RN-180). Publica `PunchSignalAddedV1` y `PunchStatusChangedV1`, y consume `AddRiskSignalV1` (07 §5.2).
> 3. **18c — bandeja de revisión** (RF-VER-014), en dos partes:
>    - **18c-1:** `POST /punches/{id}/validate` (MGR, HR, ADM; nunca el propio trabajador, RN-170) y `POST /punches/{id}/reopen-review` (HR, ADM, con motivo).
>    - **18c-2:** `GET /punch-reviews` con sus filtros y `POST /punch-reviews/validate-batch` (RN-206).
> 4. **18d — `ImpossibleTravel`** (RN-145, TST-065): consumidor de `PunchRecordedV1` que compara la ubicación con la del marcaje anterior del trabajador contra `impossible_travel_kmh` y agrega la señal con 18b.
> 5. **18e — `OutOfSequence` desde Attendance** (RN-022, D18; la antigua parte 17e de BLK-F1-017): el recálculo de la jornada envía `AddRiskSignalV1` por el marcaje que el motor reporta fuera de secuencia, y 18b lo pasa a "en revisión". Es la parte de Attendance de TST-031 (b).
> 6. **18f — cierre:** la parte de jornada de TST-066 y la revisión de la trazabilidad del bloque.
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

### Rollback

Revertir el PR. No hay migración. Las filas `Async`, sus entradas de la cadena y los cambios de estado escritos mientras tanto se quedan (append-only); una versión anterior los lee como cualquier otra fila o cambio. Un `AddRiskSignalV1` que quede en el outbox sin consumidor se queda sin entregar hasta que el código vuelva.

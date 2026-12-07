# BLK-F1-018 — Señales de riesgo y bandeja de revisión de marcajes (TimeTracking)

> **Estado (7-dic-2026):** en curso. Parte 18a (`time.RiskSignal`, §1) en revisión.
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

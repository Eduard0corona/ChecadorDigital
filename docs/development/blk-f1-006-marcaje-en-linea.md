# BLK-F1-006 — Marcaje en línea: API núcleo

> **Estado (4-dic-2026):** en curso. Las partes 6a (#151), 6b (#152) y 6c (#153) están fusionadas; la 6d (este PR) está lista.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-005. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-005.
>
> El bloque (10 BLK-F1-006) se entrega en partes, cada una en su PR. Reemplaza el marcaje provisional de BLK-F0-012 (`time.Punch` en línea, sin verificación ni cadena).
>
> 1. **6a** (#151; §1): el núcleo puro, sin tablas ni endpoints. Incluye el orden de RN-021, la secuencia de RN-022, el catálogo de señales de 06 §3.6.1 con el puntaje de RN-143, los detectores síncronos de un marcaje en línea, la decisión de RN-144 y el folio de 06. También el proyecto `tests/Jornada.Modules.TimeTracking.Tests` y el MINOR de #150.
> 2. **6b** (#152; §2): el contrato de Organization. `GetPunchContext` devuelve también los cuatro valores de política que usa el marcaje (`duplicate_window_seconds`, `clock_skew_threshold_seconds`, `review_min_severity`, `risk_score_threshold`) y el nombre del centro de trabajo.
> 3. **6c** (#153; §3): el esquema, en modo expand. `PunchAttempt`, `PunchView` y `EmployeePunchState`, y las columnas canónicas de `Punch` que escribe la tubería en línea (folio, contexto del día, verificación, estado inicial y `LedgerSeq`). Toma la opción A de la `PREGUNTA ABIERTA` Q1. `PunchNote` pasa a 6h, donde se usa.
> 4. **6d** (este PR; §4): la tubería de 05 §7.1. El orden es: entrada `PunchRecorded` del ledger, `Punch` con su `LedgerSeq`, `PunchView`, `EmployeePunchState` y outbox (`PunchRecordedV1`, `WorkdayInputsChangedV1`). Se agregan aquí los puntos de extensión `IMethodEvaluator` e `IRiskSignalDetector`, cuando ya existe el contexto del marcaje que reciben.
> 5. **6e**: los intentos. `PunchAttempt` con `PunchAttemptRecorded` y el 409 con su id; el conflicto de `ClientPunchId` va a `RejectedSubmission`.
> 6. **6f**: las lecturas y la inmutabilidad. `GET /punches/{id}`, su comprobante, la búsqueda por folio y `/me/punches` desde `PunchView`; `PUT`, `PATCH` y `DELETE` responden 405 y quedan en la auditoría.
> 7. **6g**: `GET /time` y la partición de *rate limiting* "marcaje en línea" (07 §1.7).
> 8. **6h**: las notas de D30. La tabla `PunchNote` con el compromiso del comentario (`CommentCommitment` de `Punch`) y las anotaciones.
> 9. **6i**: el cierre. `PunchStatusChange` (RN-180), el borrado del código provisional, el cliente de la API y los gates.

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Guardar y rechazar es un resultado exitoso.** `SqlUnitOfWork` revierte todo `Result` fallido. Un intento (`PunchAttempt`) o un envío rechazado (`RejectedSubmission`) se guarda en un resultado exitoso, y el endpoint lo traduce a 409. Así no se pierde (D18: nunca descartar un marcaje real).
- **No se registran en los gates requisitos con CA que el bloque no puede cumplir todavía.** Son RF-MAR-002 CA2, RF-MAR-003, RF-MAR-004 CA1 y CA2 (la app llega con BLK-F1-011 y el offline con BLK-F1-013) y RF-MAR-012 CA2. Cada parte registra solo lo que prueba por completo.

## 1. Núcleo puro (parte 6a)

Todo vive en `src/Modules/TimeTracking/Jornada.Modules.TimeTracking/Domain/`. Son tipos `internal` y puros: sin EF Core, sin ASP.NET, sin reloj. Quien llama les da los datos.

| Qué | Dónde | Cómo |
|---|---|---|
| Tipo de marcaje | `PunchType.cs` | `ClockIn = 0`, `BreakEnd = 1`, `BreakStart = 2`, `ClockOut = 3`. El valor es el rango de RN-021. |
| Orden (RN-021) | `PunchOrder.cs` | `PunchOrder.Instance` compara `PunchOrderKey`: la hora vigente, el rango del tipo, la recepción por el servidor y el id. Es determinista. |
| Secuencia (RN-022, RF-MAR-004) | `PunchSequence.cs` | `Step(estado, tipo)` sigue la tabla de RN-022. Un marcaje fuera de secuencia deja el estado como estaba. Una salida sin entrada es `MissingClockIn`. Con `nearDuplicate`, el marcaje queda fuera de secuencia sea del tipo que sea. `Replay` recorre una lista en orden. `Expected(estado)` da los botones que siguen (RF-MAR-004 CA1). |
| Señales (06 §3.6.1, RN-143) | `RiskSignals.cs` | Las 34 señales del catálogo, con su detector y su severidad por defecto. Tres señales tienen una severidad para cada caso: `ClockSkewExceeded` (en línea u offline), `ForeignSite` (centro permitido o no) y `PunchDuringAbsence` (vacaciones o incapacidad). Para ellas, `RiskSignals.Of` exige usar el método del caso. `RiskScore` suma los pesos (`Info 0`, `Low 10`, `Medium 30`, `High 60`) y da la severidad máxima. |
| Detectores en línea (05 §7.1 paso 4) | `SyncDetectors.cs` | `NearDuplicate` (RN-023): el mismo tipo que el último marcaje, a lo más `duplicate_window_seconds` de diferencia, en cualquier sentido (MINOR de #151, en 6b). `OutOfSequence` (RF-MAR-004). `ClockSkewExceeded` (RN-008): el reloj del dispositivo difiere de la hora confiable por más del umbral, en cualquier sentido; en línea es `Info`. `ClockSkewSeconds` da la columna de 06: dispositivo menos hora confiable, en segundos enteros truncados. |
| Estado inicial (RN-144, D18) | `InitialStatus.cs` | `Decide` sigue el orden de RN-144. Un `Reject` atribuible da `PunchDecision.Attempt(motivo)`. Una relación laboral no vigente da `Attempt(InactiveEmployment)`. En otro caso da `PunchDecision.Record(estado, justificación, puntaje, severidad máxima)`. El estado es `UnderReview` si hay `Fail`, si hay `OutOfSequence`, si la severidad máxima alcanza `review_min_severity`, si el puntaje alcanza `risk_score_threshold` o si un `Pending` lleva más de 24 h; si no, es `Valid`. Ninguna falla bloquea el marcaje. |
| Folio (06 ENT-Punch) | `Folio.cs` | `Folio.Of(id)` da `J-XXXXX-XXXXX`: los primeros 50 bits de SHA-256 del id en base32 de Crockford, el bit más significativo primero. `TryNormalize` lee un folio como lo escribe una persona: con o sin prefijo y guiones, en mayúsculas o minúsculas, con espacios, y con `O` como 0 e `I`/`L` como 1. |
| MINOR de #150 | `apps/web/src/pages/policies/EndPolicyGroupMemberPage.tsx` | Si la relectura de los miembros falla, el fin de una membresía dice el error. Antes tomaba la membresía de la caché, porque una lectura fallida también cuenta como leída después de montar. |
| Pruebas | `tests/Jornada.Modules.TimeTracking.Tests` (proyecto nuevo, en `Jornada.slnx`) | 79 pruebas unitarias con xUnit v3 y Shouldly. El vector dorado del folio se calculó aparte, en Python. |

### Decisiones y `SUPUESTO:` (parte 6a)

- `SUPUESTO:` **Una salida sin entrada es `MissingPunch(ClockIn)`, no `OutOfSequence`.** La tabla de RN-022 lo distingue: el trabajador olvidó la entrada, no el orden. La anomalía la registra el cálculo de la jornada; el marcaje no lleva señal.
- `SUPUESTO:` **Un casi duplicado queda fuera de secuencia sea del tipo que sea.** RN-023 lo dice para el segundo de dos marcajes del mismo tipo. Con la tabla sola, una segunda salida segundos después de la primera sería `MissingPunch(ClockIn)`, y el trabajador tendría que corregir una entrada que no falta. Para dos entradas o dos pausas, las dos reglas coinciden.
- **Un marcaje fuera de secuencia siempre queda en revisión**, aunque el tenant suba `review_min_severity` o `risk_score_threshold`. RN-022 lo pide ("p → UnderReview") y RF-MAR-004 CA2 lo prueba. Con los umbrales por defecto ya pasaba por su severidad (`Medium`).
- `SUPUESTO:` **El `Indeterminate` de RN-144 es el resultado de un método (RN-142).** RN-141 lo convierte en el resultado de la regla, que es `Fail` cuando ningún otro método de su grupo pasa. Por eso `VerificationOutcome` de Organization no tiene `Indeterminate`, y su `Fail` lo cubre.
- `SUPUESTO:` **Las severidades y los pesos son los de 06 §3.6.1 y RN-143.** Los dos documentos los llaman ajustables por tenant, pero 03 §12.3 no tiene claves para ellos.
- `SUPUESTO:` **`JustificationRequired` está apagado.** RN-144 lo activa "si la política lo activa", pero 03 §12.3 no tiene esa clave. `ReviewThresholds.JustificationOnHigh` queda listo para cuando exista.
- `SUPUESTO:` **El folio usa los 16 bytes del id en el orden de RFC 9562** (big-endian, como se lee su texto), no el de `Guid.ToByteArray()`. 06 no lo dice, y es el orden que otro lenguaje reproduce desde el texto del id.
- **Un folio escrito con su prefijo `J-` debe tener los 10 caracteres después.** Si no, `J-9P273-X01W` (un folio incompleto) se leería como otro folio que empieza con `J`.
- `SUPUESTO:` **El último desempate de RN-021 es el orden de `Guid` de .NET**, no el de `uniqueidentifier` de SQL Server, que compara los bytes en otro orden. El servidor y el recálculo ordenan en memoria con `PunchOrder`, así que el resultado es "idéntico en servidor y en recálculo" (RN-021). Ninguna lectura debe ordenar por `Id` en SQL y esperar el mismo resultado.
- **Los puntos de extensión `IMethodEvaluator` e `IRiskSignalDetector` llegan con la tubería (6d)**, junto con el contexto del marcaje que reciben. El compromiso del comentario llega con las notas (6h).

### Trazabilidad (parte 6a)

| Requisito | Código | Prueba |
|---|---|---|
| RN-021 | `PunchOrder` | `PunchOrderTests`: la hora vigente primero; a la misma hora, entrada, fin de pausa, inicio de pausa, salida; después la recepción y el id |
| RN-022, RF-MAR-004 (la secuencia) | `PunchSequence` | `PunchSequenceTests`: cada paso de la tabla, cada caso fuera de secuencia, la salida sin entrada, dos entradas, `Replay` y los botones esperados, que son exactamente los pasos en secuencia |
| RN-023 (casi duplicado) | `SyncDetectors.NearDuplicate`, `PunchSequence.Step(…, nearDuplicate)` | `SyncDetectorsTests`: dentro y fuera de la ventana, otro tipo, el primer marcaje, un marcaje anterior dentro y fuera de la ventana, y la ventana de 0. `PunchSequenceTests.A_near_duplicate_is_out_of_sequence_whatever_its_type` |
| RN-008 (en línea) | `SyncDetectors.ClockSkewExceeded`, `ClockSkewSeconds` | `SyncDetectorsTests`: adelante y atrás del umbral, en el umbral, sin reloj, y los segundos truncados |
| 06 §3.6.1, RN-143 | `RiskSignals`, `RiskScore` | `RiskSignalsTests`: el catálogo completo y sin repetidos, las tres señales con dos severidades, las severidades por defecto, los detectores, los pesos, dos `Low` suman 20 y sin señales no hay severidad |
| RN-144, D18 | `InitialStatus.Decide` | `InitialStatusTests`: `Pass` sin señales es válido; `Fail` queda en revisión; dos `Low` siguen válidos; `Medium` y un puntaje de 50 van a revisión; `Info` nunca; `Pending` a tiempo y vencido; el `Reject` antes que todo; la relación no vigente; la justificación solo con la política; fuera de secuencia con umbrales altos |
| 06 ENT-Punch `Folio` | `Folio` | `FolioTests`: los vectores calculados en Python, la forma de 06, el determinismo y la lectura de lo que escribe una persona |
| RF-ADM-012 (MINOR de #150) | `OpenMembership` | `PolicyGroupMembers.test.tsx`: "says the error when the members fail to read again, never the membership of the cache". Sin el cambio, la página muestra la membresía de la caché y la prueba falla |

No registra requisitos en los gates: la parte no tiene endpoints, y RF-MAR-001 a 005 completan sus CA con la tubería (6d a 6f).

## 2. El contexto del marcaje (parte 6b)

| Qué | Dónde | Cómo |
|---|---|---|
| Contrato | `Organization.Contracts/PunchContext.cs` | `PunchContext` suma `WorkSiteName` y `Policies`. `PunchPolicies` trae la ventana de casi duplicado y el umbral de reloj como `Duration`, la severidad mínima de revisión y el puntaje de revisión. `RiskSeverities` nombra las cuatro severidades como las nombra la opción de `review_min_severity`. |
| Valores | `Organization/Policies/PunchPolicyValues.cs` | Resuelve cada clave con la jerarquía de RN-220 o su default de 03 §12.3, igual que la política efectiva (5d-2). |
| Una lectura | `PolicyPlacements.CandidatesAsync(…, keys)`, `EffectiveVerificationRules.ResolveAsync(…, candidates)` | Los cuatro valores y `Verification.rule_id` se leen en una sola consulta de `org.PolicyValue`. Después, la regla se resuelve con lo ya leído. Es la ruta caliente del marcaje (05 §13.4). |
| Centro | `OrganizationQueries.GetPunchContextAsync` | El nombre del centro de la adscripción vigente se lee con su zona, en la misma consulta. |
| MINOR de #151 (desfase) | `Domain/SyncDetectors.ClockSkewSeconds` | Devuelve `int?`, el tipo de la columna de 06. Un reloj del dispositivo fuera del rango de `int` (antes de 1958 o después de 2094) satura en ±`int.MaxValue`. El valor no se trunca a un desfase falso ni lanza una excepción que pierda el marcaje (D18). |
| MINOR de #151 (orden) | `PunchOrderTests` | Una prueba fija que el tipo desempata antes que la recepción (RN-021). |
| MINOR de #151 (casi duplicado) | `Domain/SyncDetectors.NearDuplicate` | Compara la diferencia absoluta con la ventana ("≤ 60 s de diferencia", RN-023). Dos toques enviados a la vez pueden guardarse en otro orden que su recepción, y el segundo que se guarda lleva la señal igual. |

### Decisiones y `SUPUESTO:` (parte 6b)

- **Organization resuelve los valores; TimeTracking los usa.** TimeTracking no conoce el catálogo de claves ni la herencia de RN-220. Recibe los valores ya resueltos, como recibe la regla de verificación (5e-1).
- **La severidad viaja como el texto de la opción** (`Info`, `Low`, `Medium`, `High`, en `RiskSeverities`). TimeTracking la traduce a su `Severity` (6a). Una prueba comprueba que el contrato y las opciones de la clave son las mismas.
- **Los valores son los del día del contexto**, el mismo día que fija la relación laboral, la adscripción y la regla.
- **El nombre del centro es de la empresa, no de la persona**, como la zona. Va en el comprobante (07 `WorkSiteRef`). `municipality` se decide con el comprobante (6f): la tubería no lo usa.

### Trazabilidad (parte 6b)

| Requisito | Código | Prueba |
|---|---|---|
| 03 §12.3, RN-220 (los valores del marcaje) | `PunchPolicyValues` | `PunchPolicyValuesTests`: sin valores, los defaults de 03; cada valor del nivel más específico; las cinco claves de la lectura; las severidades del contrato son las opciones de la clave |
| RN-023, RN-008, RN-144 (los valores en el contexto) | `OrganizationQueries.GetPunchContextAsync` | `StructureEndpointsTests.The_context_of_a_punch_carries_the_values_of_the_punch_of_the_most_specific_level_and_the_name_of_the_work_site`: los defaults; un valor de organización, de centro, de razón social y del trabajador; un día anterior a los valores |
| 06 ENT-Punch `ClockSkewSeconds` (MINOR de #151) | `SyncDetectors.ClockSkewSeconds` | `SyncDetectorsTests.A_device_clock_out_of_the_range_of_an_int_saturates_the_skew_and_is_still_a_skew` (relojes de 1900 y 2200) |
| RN-021 (MINOR de #151) | `PunchOrder` | `PunchOrderTests.The_type_breaks_the_tie_before_the_receipt_by_the_server` |
| RN-023 (MINOR de #151) | `SyncDetectors.NearDuplicate` | `SyncDetectorsTests.A_punch_inside_the_window_before_the_last_one_is_also_a_near_duplicate` |
| RF-VER-010 CA3 (sin regresión) | `EffectiveVerificationRules` | Las pruebas de 5e-1 y 5e-2 (`RF_VER_010_CA1_…`, `RF_VER_010_CA2_…`, `RF_VER_010_CA3_…`, `PRV_016_…`) siguen en verde con la lectura compartida |

No registra requisitos nuevos en los gates: los valores se usan en la tubería (6d).

## 3. El esquema del marcaje (parte 6c)

Modo expand (ADR-016, 06 §9.1): una sola migración aditiva, `CanonicalPunchAndItsProjections`. El código de 6b sigue en línea contra este esquema hasta el *swap*. El gate de expand/contract no se toca.

| Qué | Dónde | Cómo |
|---|---|---|
| `Punch` canónico (opción A de Q1) | `Persistence/Punch.cs`, `TimeTrackingDbContext.ConfigurePunch` | Trece columnas nulables de 06 ENT-Punch: `Folio`, `ClockSkewSeconds`, `SyncDelaySeconds`, `IsCaptureTimeZoneInferred`, `ReferenceTimeZone`, `WorkMode`, `VerificationOutcome`, `MethodResultsJson`, `InitialStatus`, `InitialRiskScore`, `JustificationRequired`, `LedgerSeq` y `EnvelopeSha256` (`binary(32)`). `CK_Punch_Canonical` exige que una fila sea toda provisional (el esqueleto no escribe ninguna) o toda canónica (las escribe todas, más `EmployerId` y `WorkSiteId`, y el desfase siempre que hay reloj del dispositivo: RN-001). Cada columna tiene el CHECK de su dominio. El folio se valida con el alfabeto de Crockford bajo la intercalación binaria. `IX_Punch_TenantId_Folio` sirve la búsqueda por folio (RF-MAR-012). |
| `PunchAttempt` | `Persistence/PunchAttempt.cs` | Append-only (06 §5.1). Agrupado por trabajador y hora, como `Punch`, y `UQ (TenantId, ClientPunchId)` (RN-023). Lleva `EnvelopeSha256` (`binary(32)`, obligatorio), el bloque `[E]` de 06 §1.4 y los CHECK de tipo, canal (`Web`), razón, `ActorKind` y `LedgerSeq`. |
| `PunchView` | `Persistence/PunchView.cs` | Proyección con DML completo (06 §5.1). Tiene todas las columnas de 06, `RowVersion` incluido. Agrupada por `(TenantId, EmployeeId, OriginalOccurredAtUtc, PunchId)`. El índice filtrado de la bandeja de revisión (RF-VER-014) cubre `WHERE CurrentStatus = 'UnderReview'`. |
| `EmployeePunchState` | `Persistence/EmployeePunchState.cs` | Suprimible (06 §5.1). La aplicación inserta y actualiza solo las columnas de estado (`appUpdateColumns`); solo el rol de retención la borra, con la disociación. PK agrupada `(TenantId, EmployeeId)`. `WorkState` y `OpenWorkdayExpiresAtUtc` van juntos: `CK_EmployeePunchState_OpenWorkday` exige el vencimiento si hay jornada abierta, y ninguno si el estado es `Off`. |
| Clases y permisos | `db/security/table-classes.json` | `time.PunchAttempt` AppendOnly, `time.PunchView` Projection y `time.EmployeePunchState` Suppressible. El DbMigrator genera permisos y triggers desde aquí. RLS cubre las tres por introspección (`010_rls.sql`). |
| Vocabulario | `Punches/PunchVocabulary.cs` | Los CHECK salen de los mismos enums del dominio (6a): `PunchStatus`, `AttemptReason`, `Severity`, `WorkState` y la modalidad efectiva. |

### Decisiones y `SUPUESTO:` (parte 6c)

- **Opción A de Q1 por defecto** (el dueño no respondió): `time.Punch` se expande en su lugar. Las filas provisionales del esqueleto se quedan como están (append-only), y las canónicas llegan con la tubería (6d). Borrar el código provisional (6i) no borra sus filas.
- **Cada bloque trae sus columnas.** 6c agrega solo las columnas que escribe la tubería en línea de este bloque. Las de la app, el kiosco y el offline (`DeviceId`, `KioskId`, `DeviceSeq`, `ClaimedTimeJcs`, el ancla, `DeviceSignature`) llegan con BLK-F1-011 a 013. Las de los evaluadores concretos (geocerca, IP, QR, municipio, compromisos de ubicación, selfie e IP) llegan con BLK-F1-007 y 010. `CorrectionId` llega con BLK-F1-019, `SegmentKind` con RN-148 y `CommentCommitment` con 6h. Así ninguna columna queda sin quien la escriba, y ningún dato personal (como `LastLocationCell`) se guarda antes de que un bloque lo use.
- **`EnvelopeSha256` también en la web.** El sobre web no se firma, pero se hashea igual: es el SHA-256 de su JSON canónico (JCS). Así la idempotencia de RN-023 compara trabajador, dispositivo (ninguno en la web) y `EnvelopeSha256` en todos los canales, como pide 03. Es obligatorio en una fila canónica y en todo intento: un intento web reenviado con la misma llave y otro contenido es `ClientPunchIdConflict`, no un reintento (RN-023 b). `SUPUESTO:` 06 ENT-PunchAttempt lo marca nulable (`b32?`), pero todo intento viene de un sobre, y la tabla es nueva, así que se exige.
- **Los CHECK de canal siguen en `Web`** en `Punch` y `PunchAttempt`. El bloque de cada canal los ensancha.
- `SUPUESTO:` **`EmployeePunchState.WorkState`** (`Off`, `Working` u `OnBreak`) no está en 06. El tipo del último marcaje no basta para la secuencia esperada, porque un marcaje fuera de secuencia deja el estado como estaba: una entrada durante una pausa deja a la persona en pausa (RN-022, 6a). Esto resuelve Q6: la fila es suprimible (06 §5.1) y la aplicación actualiza solo su estado.
- `SUPUESTO:` **`EmployeePunchState.OpenWorkdayExpiresAtUtc`** en lugar de `OpenWorkdayDate` de 06. RN-022 empareja por jornada, y RN-005 cierra una jornada abierta en `min(fin programado + missing_clockout_grace_hours, ClockIn + open_workday_max_hours)`. La tubería fija ese instante con la entrada que abre la jornada. Desde ese instante, el siguiente marcaje lee a la persona fuera de toda jornada: una entrada al día siguiente de una salida olvidada no queda fuera de secuencia. La fecha de la jornada la asigna el cálculo (RN-004), así que la ruta caliente no puede usar `OpenWorkdayDate`.
- **`VerificationOutcome` acepta los cuatro valores de 06**, aunque la tubería escribe tres (el `Indeterminate` de un método llega como `Fail` de la regla, `SUPUESTO:` de 6a).
- **`PunchView` sin llave foránea a `Punch`**, como 06. Es reconstruible, y una llave foránea se comprueba sin RLS.
- **La concurrencia de `EmployeePunchState`** se resuelve en la tubería (6d), dentro de la transacción que bloquea la cabeza de la cadena del trabajador (05 §5.5). 06 no le da `RowVersion`.

### Trazabilidad (parte 6c)

| Requisito | Código | Prueba |
|---|---|---|
| TST-046 (tablas nuevas) | `table-classes.json`, triggers generados | `PunchSchemaTests.SEC_005_an_attempt_is_append_only_for_the_application_and_the_owner` (api y worker: 229; el dueño: 51000); `SEC_005_of_the_state_of_a_worker_the_application_changes_only_its_state_…` (estado sí, trabajador 230, borrado 229 salvo retención; la vista con DML completo) |
| TST-049, SEC-002 (aislamiento) | RLS por introspección | `TenantIsolationTests`: las tres tablas en la lista de tablas de tenant, con filas de los dos tenants; insertar en otro tenant o mover una proyección a otro tenant da 33504 |
| 06 ENT-Punch (expand) | `CK_Punch_Canonical` y los CHECK de dominio | `PunchSchemaTests.A_punch_is_wholly_provisional_or_wholly_canonical`: la fila canónica completa, sin reloj y sin desfase, la provisional; cada columna canónica que falta (`EnvelopeSha256` incluido, y el desfase cuando hay reloj), una provisional con una columna canónica (el hash del sobre incluido), cada dominio y el folio mal formado (547); la fila canónica es append-only (51000) |
| RN-023, 06 (llaves) | UQ y PK | `PunchSchemaTests.An_attempt_is_idempotent_by_its_key_and_the_projections_are_one_row_per_punch_and_per_worker` (2601, y la misma llave en el tenant B sí entra; 2627 y los CHECK de las tablas nuevas, incluida una jornada abierta sin vencimiento y un estado `Off` con vencimiento; un intento sin `EnvelopeSha256` da 515) |

No registra requisitos en los gates: la parte no tiene endpoints. RF-MAR-001 a 005 completan sus CA con la tubería (6d a 6f).

## 4. La tubería del marcaje en línea (parte 6d)

`RecordPunchHandler` (`Punches/RecordPunch.cs`) sigue 05 §7.1 para el canal web, en la transacción del comando: si algo falla, no queda nada.

| Qué | Dónde | Cómo |
|---|---|---|
| Bloqueos (RN-023, RN-022) | `Punches/PunchLocks.cs` | `sp_getapplock` exclusivo, de la transacción. Primero la llave (`time.Punch/{tenant}/key/{clientPunchId}`), después el trabajador (`…/employee/{id}`) y, dentro de `AppendAsync`, la cabeza de su cadena (05 §5.5): nunca se esperan en ciclo. Dos solicitudes con la misma llave se turnan, y la segunda encuentra la primera ya confirmada y responde con el original. Dos marcajes de un trabajador se turnan, y cada uno lee el estado que dejó el anterior. La espera es de 10 s; después responde `409 PunchBusy` sin registrar nada. |
| Hora confiable (RN-007) | `RecordPunch.cs` | La recepción por el servidor, al milisegundo de la columna. Se lee con los bloqueos tomados, así que los marcajes de un trabajador se registran en el orden de sus horas. |
| Sobre canónico (RN-023) | `PunchLedger.WebEnvelope`, `Integrity.Contracts/Ledger/ICanonicalJson.cs` | `EnvelopeSha256` es el SHA-256 del JCS del sobre web (el mismo JCS de la cadena, por el puerto `ICanonicalJson` de Integrity): todos los campos que acepta el endpoint, el id en su forma canónica y sin los opcionales nulos. Un reenvío compara trabajador, canal y hash. Una fila provisional del esqueleto no tiene hash y compara sus columnas, que son todo su sobre. |
| Contexto del día | `Punches/PunchDays.cs` | Suma la zona de referencia (RN-002) y el fin programado del día (RN-003, `ExpectedEnd`), que usa RN-005. |
| Valores de RN-005 | `Organization.Contracts/PunchContext.cs`, `Policies/PunchPolicyValues.cs` | `PunchPolicies` suma `MissingClockOutGrace` y `OpenWorkdayMax` (`missing_clockout_grace_hours`, `open_workday_max_hours`, 03 §12.3). Se resuelven con RN-220 en la misma lectura de 6b. |
| Jornada abierta (RN-005, RN-022) | `Domain/OpenWorkday.cs` | `ExpiresAt` fija, con la entrada que abre la jornada, el instante en que se cierra sin salida: `min(fin programado + gracia, entrada + máximo)`. El fin programado solo acota cuando la entrada llega antes que él más la gracia; una entrada posterior no es de ese turno. `Arrival` lee al trabajador fuera de toda jornada desde ese instante, y `After` da el vencimiento después del marcaje: lo fija una entrada que abre jornada, lo conserva un marcaje dentro de ella y lo borra uno que la deja. |
| Verificación (RN-141, RN-142) | `Domain/PunchVerification.cs`, `Punches/PunchExtensionPoints.cs` | La tubería llama a los `IMethodEvaluator` de los métodos que pide la regla para el tipo y la modalidad del día. Un método sin evaluador es `Indeterminate`. `PunchVerification.Of` da cada método una vez, en el orden del enum, y el resultado de la regla con `VerificationEvaluation` (5a). `MethodResultsJson` es `[{"m":…,"r":…}]`, la forma de 06. |
| Señales (05 §7.1 paso 6) | `Domain/SyncDetectors.cs`, `IRiskSignalDetector` | Casi duplicado, fuera de secuencia y reloj desfasado (6a), más las de los detectores registrados. Todavía no hay ninguno: cada uno llega con su bloque. |
| Estado inicial (RN-144) | `Domain/InitialStatus.cs` | Con los umbrales del contexto (6b). `Valid` o `UnderReview`; nunca se descarta (D18). |
| Códigos | `Punches/PunchCodes.cs` | Traduce el texto del sobre y de las columnas a los enums del dominio, de la regla y de los eventos, y la opción de `review_min_severity` a `Severity`. |
| Entrada del ledger (06 §5.3) | `PunchLedger.PunchRecordedBody` | Las 29 propiedades de `PunchRecorded`, leídas de las columnas del marcaje canónico, así que la cadena dice lo mismo que la fila. Lo que el canal web no tiene va en `null`. `methods` lleva los nombres de los métodos y `signals` los códigos, sin repetir y en el orden del catálogo. La forma es la del vector dorado (`tests/Jornada.Verifier.Tests/vectors/v1/chain.json`). |
| Persistencia (05 §5.5) | `RecordPunch.cs` | La entrada primero, para que el `Punch` lleve su `LedgerSeq`. Después, el `Punch` canónico con las columnas de 6c, su `PunchView` (estado, puntaje y severidad iniciales; sin jornada hasta el cálculo) y el `EmployeePunchState` (último marcaje, `WorkState` y vencimiento de la jornada abierta). Todo se confirma junto, o nada. |
| Eventos (07 §5.2) | `TimeTracking.Contracts/IntegrationEvents/` | `PunchRecordedV1` (`punchId`, `employeeId`, `type`, `occurredAt`, `status`, `channel`, `offline`) y `WorkdayInputsChangedV1` (`employeeId`, rango de fechas, `reason`), en el outbox de la misma transacción. Solo ids y enumeraciones públicas con su número fijo (05 §4). |
| Endpoint | `Punches/PunchEndpoints.cs`, `openapi/v1.json`, `packages/api-client` | El resumen y la descripción dicen lo que hace ahora: ya no es el esqueleto. |
| Pruebas | `tests/Jornada.Modules.TimeTracking.Tests`, `tests/Jornada.IntegrationTests/PunchPipelineTests.cs` | 16 pruebas unitarias nuevas (98 en el proyecto) y 5 de integración. La carrera de `PunchEndpointsTests` ahora toma el bloqueo de la llave antes de insertar, como la tubería. |

### Decisiones y `SUPUESTO:` (parte 6d)

- **Bloqueos de aplicación en lugar de atrapar la llave duplicada.** Con RCSI, la segunda solicitud no ve la fila sin confirmar de la primera. Si atrapara el 2601, el `Result` fallido revertiría todo y el reenvío respondería un error en lugar del original (RN-023 a). Con el bloqueo de la llave, espera a que la primera se confirme y responde con el original. Ninguna entrada de la cadena queda huérfana.
- `SUPUESTO:` **`409 PunchBusy`** cuando un bloqueo no llega en 10 s. Es la convención de los demás `…Busy` del repositorio (`RoleAssignmentsBusy`, `WorkModesBusy`, `ScheduleAssignmentsBusy`…); 07 §1.3 no tiene el código. No se registra nada, y reenviar el mismo sobre es seguro: si el otro marcaje fue el mismo, RN-023 responde con él.
- `SUPUESTO:` **`WorkdayInputsChangedV1` cubre del día anterior al siguiente** de la fecha local del marcaje. El cálculo asigna el marcaje a su jornada (RN-004), que puede ser la del día anterior (un turno nocturno) o la del siguiente (una entrada anticipada). 07 §5.2 admite "`workdayDate` o rango".
- `SUPUESTO:` **Los dos eventos se publican antes de tener consumidor.** Attendance los consume desde BLK-F1-017, como ya pasa con `PolicyChangedV1` (5d-1) y `ScheduleAssignmentChangedV1` (4d-1). Con un Worker en marcha, cada mensaje se reintenta y pasa a *poison* a los 10 intentos, con su alerta (BLK-F0-005). El mensaje no se pierde: queda en el outbox y se puede volver a despachar cuando llegue su consumidor. Ver la `PREGUNTA ABIERTA` Q12.
- `SUPUESTO:` **Un método sin evaluador es `Indeterminate`** (RN-142), y su grupo decide con RN-141. Mientras no lleguen los evaluadores de BLK-F1-007 y 010, una regla que exige un método da `Fail` y el marcaje queda en revisión: se guarda y no se presenta como verificado (D18). La regla por defecto (sin métodos) pasa.
- **En línea, `SyncDelaySeconds` es 0 e `IsCaptureTimeZoneInferred` es `false`**: el marcaje llega cuando se captura y la web manda su zona.
- **`JustificationRequired` sigue apagado** (`SUPUESTO:` de 6a): 03 §12.3 no tiene la clave.
- **`PunchView.WorkdayDate` queda vacío** hasta que el cálculo asigna la jornada (RN-004).
- **Los intentos siguen sin guardarse**: `InactiveEmployment` y `ChannelNotAllowed` responden 409 sin registrar nada, como en 5e-2. Se guardan como `PunchAttempt` en 6e.

### Trazabilidad (parte 6d)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-001, 05 §7.1, 06 §5.3 (marcaje web encadenado) | `RecordPunchHandler`, `PunchLedger.PunchRecordedBody` | `PunchPipelineTests.RF_MAR_001_a_web_punch_is_chained_and_recorded_with_its_view_the_state_of_the_worker_and_its_events`: la fila canónica (folio, desfase de 28 s, zona del día y no la del navegador, modalidad, verificación, estado y `LedgerSeq`), las 29 propiedades de la entrada, `jornada-verify` en verde, la vista, el estado y los dos eventos |
| RF-MAR-004 CA2, RN-022, RN-023, RN-005 | `OpenWorkday`, `PunchSequence`, `SyncDetectors` | `PunchPipelineTests.RF_MAR_004_…`: la secuencia, un marcaje fuera de secuencia y un casi duplicado en revisión, y una entrada después de que venció la jornada abierta (16 h y 1 min) que empieza otra en secuencia; la cadena completa verifica |
| RN-008 (en línea) | `SyncDetectors.ClockSkewExceeded` | `PunchPipelineTests.RN_008_…`: un desfase de 600 s es una señal `Info` y el marcaje sigue `Valid` |
| RN-023 (sobre canónico) | `PunchLedger.WebEnvelope`, `SameEnvelope` | `PunchPipelineTests.RN_023_…`: el reenvío con la llave en mayúsculas responde 200 y no encadena nada; la misma llave con otro contenido da 409 y no registra nada. `PunchEndpointsTests`: la carrera con la misma llave y las solicitudes concurrentes |
| `PunchBusy` | `PunchLocks` | `PunchPipelineTests.A_punch_that_waits_too_long_for_another_one_of_the_same_worker_records_nothing_and_is_told_to_try_again` |
| RN-005 | `OpenWorkday` | `OpenWorkdayTests`: el mínimo de las dos cotas, la entrada después del turno, el marcaje después del vencimiento, el vencimiento que fija, conserva o borra cada paso, la entrada después de una salida olvidada |
| RN-141, RN-142 | `PunchVerification` | `PunchVerificationTests`: la regla sin métodos, el método sin evaluador, cada método una vez y en orden, el grupo pendiente |
| 06 §5.3, RN-023 (formas canónicas) | `PunchLedger` | `PunchLedgerTests`: el sobre con todos sus campos y sin los nulos, las 29 propiedades, el marcaje sin hash |
| 03 §12.3 (claves de RN-005) | `PunchPolicyValues` | `PunchPolicyValuesTests` (las seis claves de la lectura) y `StructureEndpointsTests.The_context_of_a_punch_carries_the_values_of_the_punch_…` |
| Códigos | `PunchCodes` | `PunchCodesTests`: cada tipo y cada estado con su par, y las opciones de `review_min_severity` |

No registra requisitos nuevos en los gates: RF-MAR-001 completa sus CA con los intentos (6e) y las lecturas (6f).

## Preguntas abiertas

- `PREGUNTA ABIERTA` **Q1 (decisión del dueño, para 6c): cómo reemplazar la tabla provisional `time.Punch`.** 6c tomó la opción A por defecto.
  - **A (por defecto si no hay respuesta):** expandirla en su lugar. Las columnas nuevas son nulables, con un CHECK que exige "todo canónico o todo provisional", y el gate de expand/contract no se toca.
  - **B:** borrarla y crearla de nuevo, con una dispensa del gate. Es más limpia, y en `dev` no hay datos reales.
- Q2 a Q11 se resuelven en la parte que las usa, con `SUPUESTO:` si 03, 06 y 07 no alcanzan.
  - Q2: la ventana de 60 s; el servidor guarda los dos marcajes (RN-023, P-4).
  - Q3: `ChannelNotAllowed` como `PunchAttempt`.
  - Q4: `RejectedSubmission` ahora (TST-094) o con BLK-F1-013.
  - Q5: el ejemplo de folio de 02 frente al formato de 06.
  - Q6: `EmployeePunchState` como estado mutable. Resuelta en 6c: suprimible, con `appUpdateColumns` y `WorkState` (`SUPUESTO:`).
  - Q7: `PunchStatusChange` ahora o con BLK-F1-018.
  - Q8: la razón social de un intento sin relación laboral.
  - Q9: la salida sin entrada, resuelta en 6a.
  - Q10: la tabla `RiskSignal` con BLK-F1-018.
  - Q11: el canal `App` con BLK-F1-011.
- `PREGUNTA ABIERTA` **Q12 (para el dueño, desde 6d): los eventos sin consumidor.** `PunchRecordedV1` y `WorkdayInputsChangedV1` no tienen consumidor hasta BLK-F1-017. Con un Worker en marcha, cada marcaje deja dos mensajes que pasan a *poison* con su alerta. `PolicyChangedV1` y `ScheduleAssignmentChangedV1` ya están igual.
  - **A (por defecto si no hay respuesta):** publicarlos ya. Los mensajes esperan en el outbox, y se vuelven a despachar cuando llegue el consumidor.
  - **B:** no publicarlos hasta que exista su consumidor. Cada bloque consumidor tendría que recalcular desde los datos.

## Cambios a docs propuestos (para un PR de documentación del dueño)

- 03 RN-022 y RN-023: decir que un casi duplicado queda `OutOfSequence` sea del tipo que sea. Con la tabla sola, una segunda salida es `MissingPunch(ClockIn)`.
- 03 RN-144: el `Indeterminate` de un método llega como `Fail` de la regla (RN-141); la condición puede decir solo "verificación = `Fail`".
- 03 §12.3: una clave para pedir justificación ante una señal `High` (RN-144) y, si se quiere el ajuste por tenant de RN-143, claves para las severidades y los pesos.
- 02 RF-MAR-012: el ejemplo `J-7K3P-9Q2D` frente al formato `J-XXXXX-XXXXX` de 06 ENT-Punch.
- 06 ENT-Punch `Folio`: el orden de los bytes del id que entra al SHA-256 (RFC 9562, big-endian).
- 06 ENT-EmployeePunchState: agregar `WorkState` (`Off`, `Working`, `OnBreak`), la secuencia esperada que el tipo del último marcaje no da (6c).
- 06 ENT-EmployeePunchState: cambiar `OpenWorkdayDate` por `OpenWorkdayExpiresAtUtc`, el instante en que RN-005 cierra la jornada abierta. La ruta caliente lo necesita, y la fecha la asigna el cálculo (6c).
- 06 ENT-Punch `EnvelopeSha256`: decir que también se calcula para el sobre web sin firma, para que RN-023 compare lo mismo en todos los canales (6c).
- 06 ENT-PunchAttempt `EnvelopeSha256`: hacerlo obligatorio (`b32`), porque todo intento viene de un sobre y RN-023 lo compara (6c).
- 07 §1.3: agregar `PunchBusy` (409): otro marcaje del mismo trabajador o con la misma llave no terminó a tiempo, no se registró nada y el cliente reenvía el mismo sobre (6d).
- 07 §5.2 `WorkdayInputsChangedV1`: decir que un marcaje cubre del día anterior al siguiente de su fecha local, porque la jornada se asigna después (RN-004) (6d).
- 06 §5.3 `PunchRecorded`: decir que `signals` va sin repetir y en el orden del catálogo, y `methods` en el orden de `VerificationMethod`, para que el cuerpo sea reproducible (6d).

# BLK-F1-006 — Marcaje en línea: API núcleo

> **Estado (5-dic-2026):** completo, salvo el micro-benchmark informativo del p95, que mide BLK-F1-007 parte 7c (§15). Las partes 6a (#151), 6b (#152), 6c (#153), 6d (#154), 6e (#155), 6f-1 (#156), 6f-2 (#157), 6f-3 (#158), 6f-4 (#159), 6g-1 (#160), 6g-2 (#161), 6h-1 (#162), 6h-2 (#163), 6i-1 (#164) y 6i-2 (#165) están fusionadas. Lo que queda fuera está en §15.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-005. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-005.
>
> El bloque (10 BLK-F1-006) se entrega en partes, cada una en su PR. Reemplaza el marcaje provisional de BLK-F0-012 (`time.Punch` en línea, sin verificación ni cadena).
>
> 1. **6a** (#151; §1): el núcleo puro, sin tablas ni endpoints. Incluye el orden de RN-021, la secuencia de RN-022, el catálogo de señales de 06 §3.6.1 con el puntaje de RN-143, los detectores síncronos de un marcaje en línea, la decisión de RN-144 y el folio de 06. También el proyecto `tests/Jornada.Modules.TimeTracking.Tests` y el MINOR de #150.
> 2. **6b** (#152; §2): el contrato de Organization. `GetPunchContext` devuelve también los cuatro valores de política que usa el marcaje (`duplicate_window_seconds`, `clock_skew_threshold_seconds`, `review_min_severity`, `risk_score_threshold`) y el nombre del centro de trabajo.
> 3. **6c** (#153; §3): el esquema, en modo expand. `PunchAttempt`, `PunchView` y `EmployeePunchState`, y las columnas canónicas de `Punch` que escribe la tubería en línea (folio, contexto del día, verificación, estado inicial y `LedgerSeq`). Toma la opción A de la `PREGUNTA ABIERTA` Q1. `PunchNote` pasa a 6h, donde se usa.
> 4. **6d** (#154; §4): la tubería de 05 §7.1. El orden es: entrada `PunchRecorded` del ledger, `Punch` con su `LedgerSeq`, `PunchView`, `EmployeePunchState` y outbox (`PunchRecordedV1`, `WorkdayInputsChangedV1`). Se agregan aquí los puntos de extensión `IMethodEvaluator` e `IRiskSignalDetector`, cuando ya existe el contexto del marcaje que reciben.
> 5. **6e** (#155; §5): los intentos. `PunchAttempt` con `PunchAttemptRecorded` y el 409 con su id; el conflicto de `ClientPunchId` va a `RejectedSubmission`. Incluye el MINOR de #154.
> 6. **6f**: las lecturas y la inmutabilidad, en cuatro PR.
>    - **6f-1** (#156; §6): el `PunchSummary` completo de 07 (folio, estado con la categoría de su motivo, verificación, centro y huella), en `POST /punches` y en `/me/punches`, que se lee desde `PunchView`.
>    - **6f-2** (#157; §7): `GET /punches/{id}` (`PunchDetail`, con el alcance del que pregunta) y su comprobante (`PunchReceipt`). Incluye el MINOR de #156.
>    - **6f-3** (#158; §8): la búsqueda de RH y jefes (`GET /punches`, también por folio). Incluye los dos MINOR de #157.
>    - **6f-4** (#159; §9): `PUT`, `PATCH` y `DELETE` sobre `/punches/{id}` responden 405 `PunchEditNotAllowed` y el intento queda en la auditoría (RF-MAR-017 CA1). Incluye los dos MINOR de #158.
> 7. **6g**: la hora del servidor y el *rate limiting*, en dos PR.
>    - **6g-1** (#160; §10): `GET /time` con el instante del servidor, el umbral del reloj y la ventana offline de la persona.
>    - **6g-2** (#161; §11): la cuota `punch-online` de 07 §1.7 en `POST /punches`, con su 429 `RateLimited`.
> 8. **6h**: las notas de D30, en dos PR.
>    - **6h-1** (#162; §12): `PunchNote` y `PunchAnnotation`, con `POST` y `GET /punches/{punchId}/annotations` y la entrada `PunchAnnotationAdded`. Incluye el MINOR de #161.
>    - **6h-2** (#163; §13): el comentario al marcar, con su `PunchNote` y el `CommentCommitment` de `Punch`.
> 9. **6i**: el cierre, en dos PR.
>    - **6i-1** (#164; §14): `PunchStatusChange` con la máquina de RN-180, los CHECK que la guardan en la tabla y el cuerpo de `PunchStatusChanged`.
>    - **6i-2** (este PR; §15): la ventana de RN-023 de la persona en la web, el marcaje "en revisión" en la web, las pruebas por CA, el registro en los gates y los comentarios del esqueleto ya reemplazado. El esqueleto ya no escribe marcajes desde 6d; sus filas y las columnas nulas quedan hasta la fase *contract* (Q1).

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Guardar y rechazar es un resultado exitoso.** `SqlUnitOfWork` revierte todo `Result` fallido. Un intento (`PunchAttempt`) o un envío rechazado (`RejectedSubmission`) se guarda en un resultado exitoso, y el endpoint lo traduce a 409. Así no se pierde (D18: nunca descartar un marcaje real).
- **No se registran en los gates requisitos con CA que el bloque no puede cumplir todavía.** Son RF-MAR-002 CA2, RF-MAR-003, RF-MAR-004 CA1 y CA2 (la app llega con BLK-F1-011 y el offline con BLK-F1-013) y RF-MAR-012 CA2. Cada parte registra solo lo que prueba por completo. 6i-2 registra RF-MAR-001, RF-MAR-005 y SEC-011 (§15). RF-MAR-017 espera a BLK-F1-015: su CA2 pide detectar un marcaje alterado solo en su fila.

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
| RN-023, RN-008, RN-144 (los valores en el contexto) | `OrganizationQueries.GetPunchContextAsync` | `StructureEndpointsPunchPoliciesTests.The_context_of_a_punch_carries_the_values_of_the_punch_of_the_most_specific_level_and_the_name_of_the_work_site`: los defaults; un valor de organización, de centro, de razón social y del trabajador; un día anterior a los valores |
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
- `SUPUESTO:` **Los dos eventos se publican antes de tener consumidor.** Su consumidor llegaba en un bloque posterior, como pasa con `PolicyChangedV1` (5d-1) y `ScheduleAssignmentChangedV1` (4d-1). Mientras no tuvieron consumidor, con un Worker en marcha cada mensaje se reintentaba y pasaba a *poison* a los 10 intentos, con su alerta (BLK-F0-005), y un *poison* no se vuelve a reclamar. Hoy los dos tienen consumidor: `WorkdayInputsChangedV1` en Attendance y `PunchRecordedV1` en `ImpossibleTravelDetector`. Desde ADR-IMP-008 (8-dic-2026, Q12), un evento que se publica sin consumidor se declara en su módulo productor y el *worker* lo marca como procesado al primer despacho. Lo publicado antes de su primer consumidor no se vuelve a entregar: ese consumidor reconstruye desde la fuente lo que necesite (05 §9.1).
- `SUPUESTO:` **El fin programado solo acota la jornada abierta cuando la entrada llega antes que él más la gracia** (`fin + gracia > entrada`; MINOR de #154). RN-005 dice `min(fin programado + gracia, entrada + máximo)` sin esa condición. Aplicado al pie de la letra, una entrada después del turno (horas extra, o un turno cambiado sin reasignar) vencería al instante, y el siguiente marcaje la leería fuera de jornada. Una entrada posterior no es de ese turno, así que solo la acota el máximo. Se propone aclararlo en 03 RN-005.
- `SUPUESTO:` **Un método sin evaluador es `Indeterminate`** (RN-142), y su grupo decide con RN-141. Mientras no lleguen los evaluadores de BLK-F1-007 y 010, una regla que exige un método da `Fail` y el marcaje queda en revisión: se guarda y no se presenta como verificado (D18). La regla por defecto (sin métodos) pasa.
- **En línea, `SyncDelaySeconds` es 0 e `IsCaptureTimeZoneInferred` es `false`**: el marcaje llega cuando se captura y la web manda su zona.
- **`JustificationRequired` sigue apagado** (`SUPUESTO:` de 6a): 03 §12.3 no tiene la clave.
- **`PunchView.WorkdayDate` queda vacío** hasta que el cálculo asigna la jornada (RN-004).
- **Los intentos siguen sin guardarse**: `InactiveEmployment` y `ChannelNotAllowed` responden 409 sin registrar nada, como en 5e-2. Se guardan como `PunchAttempt` desde 6e (§5).

### Trazabilidad (parte 6d)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-001, 05 §7.1, 06 §5.3 (marcaje web encadenado) | `RecordPunchHandler`, `PunchLedger.PunchRecordedBody` | `PunchPipelineTests.RF_MAR_001_CA1_a_valid_web_entry_is_chained_opens_the_workday_and_answers_its_receipt_with_its_view_and_its_events` (nombre de 6i-2): la fila canónica (folio, desfase de 28 s, zona del día y no la del navegador, modalidad, verificación, estado y `LedgerSeq`), las 29 propiedades de la entrada, `jornada-verify` en verde, la vista, el estado y los dos eventos |
| RF-MAR-004 CA2, RN-022, RN-023, RN-005 | `OpenWorkday`, `PunchSequence`, `SyncDetectors` | `PunchPipelineTests.RF_MAR_004_…`: la secuencia, un marcaje fuera de secuencia y un casi duplicado en revisión, y una entrada después de que venció la jornada abierta (16 h y 1 min) que empieza otra en secuencia; la cadena completa verifica |
| RN-008 (en línea) | `SyncDetectors.ClockSkewExceeded` | `PunchPipelineTests.SEC_011_RN_008_…` (nombre de 6i-2): un desfase es una señal `Info` y el marcaje sigue `Valid`. Desde 6i-2, con un reloj dos horas adelantado (SEC-011) |
| RN-023 (sobre canónico) | `PunchLedger.WebEnvelope`, `SameEnvelope` | `PunchPipelineTests.RN_023_…`: el reenvío con la llave en mayúsculas responde 200 y no encadena nada; la misma llave con otro contenido da 409 y no registra nada. `PunchEndpointsTests`: la carrera con la misma llave y las solicitudes concurrentes |
| `PunchBusy` | `PunchLocks` | `PunchPipelineTests.A_punch_that_waits_too_long_for_another_one_of_the_same_worker_records_nothing_and_is_told_to_try_again` |
| RN-005 | `OpenWorkday` | `OpenWorkdayTests`: el mínimo de las dos cotas, la entrada después del turno, el marcaje después del vencimiento, el vencimiento que fija, conserva o borra cada paso, la entrada después de una salida olvidada |
| RN-141, RN-142 | `PunchVerification` | `PunchVerificationTests`: la regla sin métodos, el método sin evaluador, cada método una vez y en orden, el grupo pendiente |
| 06 §5.3, RN-023 (formas canónicas) | `PunchLedger` | `PunchLedgerTests`: el sobre con todos sus campos y sin los nulos, las 29 propiedades, el marcaje sin hash |
| 03 §12.3 (claves de RN-005) | `PunchPolicyValues` | `PunchPolicyValuesTests` (las seis claves de la lectura) y `StructureEndpointsPunchPoliciesTests.The_context_of_a_punch_carries_the_values_of_the_punch_…` |
| Códigos | `PunchCodes` | `PunchCodesTests`: cada tipo y cada estado con su par, y las opciones de `review_min_severity` |

No registra requisitos nuevos en los gates: RF-MAR-001 completa sus CA con los intentos (6e) y las lecturas (6f).

## 5. Los intentos y los envíos rechazados (parte 6e)

Lo que no es un marcaje ya no se pierde (D18). Un intento atribuible queda como `PunchAttempt` encadenado. Una llave usada por otro trabajador o con otro contenido queda en la bitácora `RejectedSubmission`. En los dos casos el comando termina con un resultado exitoso, y el endpoint responde 409 (decisión del bloque).

| Qué | Dónde | Cómo |
|---|---|---|
| Desenlaces | `Punches/RecordPunch.cs` (`PunchOutcome`) | `Recorded` (nuevo o el original de una llave repetida), `Attempted` (un intento nuevo o el original) y `Conflicted`. Lo que guardan se confirma con el comando. `PunchBusy` y la persona sin expediente siguen siendo fallas: no guardan nada. |
| Intento (RF-MAR-001 CA3, RN-144) | `RecordPunchHandler.AttemptAsync` | Sin relación laboral vigente (`InactiveEmployment`) o con la web fuera de los canales de la regla en la modalidad del día (`ChannelNotAllowed`, RN-141). El orden es: la entrada `PunchAttemptRecorded`, el `PunchAttempt` con su `LedgerSeq` y el evento `PunchAttemptRecordedV1`. El intento lleva las columnas del sobre, la hora confiable de la recepción, el hash del sobre y a la persona que lo envió (`ActorKind = User`). No mueve el `EmployeePunchState`: un intento no entra a la secuencia (RN-022). |
| Razón social del intento (Q8) | `Punches/AttemptEmployer.cs` | Toda entrada de la cadena nombra una razón social, la hoja de su raíz Merkle diaria (05 §5.4). Para `ChannelNotAllowed` es la vigente. Para `InactiveEmployment` es la de la relación más cercana: después de una baja, la última que empezó (de la que se le dio de baja); antes del alta, la primera. La fecha es la de la zona del centro, como en `GetPunchContextAsync`. Se lee con `GetEmployeePlacementsAsync`, que ya existía. |
| Entrada del ledger (06 §5.3) | `PunchLedger.PunchAttemptRecordedBody` | Las seis propiedades de `PunchAttemptRecorded`, leídas de las columnas del intento. El hash va en hexadecimal en minúsculas, igual que en `PunchRecorded`. |
| Idempotencia del intento (RN-023) | `RecordPunch.cs` | Con el bloqueo de la llave, se busca la llave en `Punch` y después en `PunchAttempt`. El mismo trabajador, canal y hash responden el mismo intento (409 con el mismo `attemptId`) aunque el trabajador ya pueda marcar. Para `ChannelNotAllowed`, el mensaje se vuelve a leer con el día de la hora del intento. |
| Conflicto de la llave (RN-023 b, TST-094) | `RecordPunchHandler.RejectAsync`, `Persistence/RejectedSubmission.cs` | Cualquier diferencia con un marcaje o un intento guarda una fila `RejectedSubmission` con `ClientPunchIdConflict`, el trabajador que reclama el envío (en la web, el de la persona autenticada), la llave y el hash de su sobre. No guarda nada del original y no entra a ninguna cadena. La respuesta es `409 ClientPunchIdConflict` sin datos del original. |
| Esquema | `Persistence/TimeTrackingDbContext.cs`, migración `RejectedSubmissionLog` | `time.RejectedSubmission` (06): `Id`, `TenantId`, `ReceivedAtUtc`, `Reason` (CHECK con los seis motivos de 06), `ClaimedEmployeeId?`, `ClientPunchId?` y `EnvelopeSha256?` (`binary(32)`). Va agrupada por `(TenantId, ReceivedAtUtc, Id)`. RLS por introspección (`TenantId`). Es una migración expand: una tabla nueva. |
| Clase de tabla | `db/security/table-classes.json`, `TestDatabase.Classification` | `AppendOnly` con `retentionDelete: true`: R-IP (un año), y la retención borra solo con su procedimiento firmado en modo `Retention`. |
| `attemptId` (07 §4) | `SharedKernel/Error.cs` (`WithReference`), `Api/Problems/ProblemMapping.cs` | Un `Error` puede llevar el id de lo que dejó guardado, con el nombre de su extensión (camelCase, sin los miembros de Problem Details). El host lo copia como extensión. `PunchNotRecorded` lleva `attemptId` y `reason`, igual que `PunchNotRecordedProblem` de 07. |
| Evento (07 §5.2) | `TimeTracking.Contracts/IntegrationEvents/PunchAttemptRecordedV1.cs` | `attemptId`, `employeeId` y `reason`, con `PunchAttemptReasonCode` de número fijo. Lo consume Attendance (evidencia de falta, RN-124) y Notifications. |
| Endpoint | `Punches/PunchEndpoints.cs`, `openapi/v1.json`, `packages/api-client` | Traduce cada desenlace. La descripción dice que el intento se guarda y que el conflicto queda en la bitácora. |

### Decisiones y `SUPUESTO:` (parte 6e)

- **`RejectedSubmission` llega ahora (Q4)**, porque TST-094 es de este bloque. Trae solo lo que llena la web. `ClaimedDeviceId` y `SourceIpHash` llegan con el canal firmado (BLK-F1-013), con una migración expand. El CHECK de `Reason` ya tiene los seis motivos de 06.
- `SUPUESTO:` **`RejectedSubmission` es `AppendOnly` con borrado por retención.** 06 §5.1 no la lista. Pero es una bitácora de seguridad con R-IP (un año), y el plan de BLK-F1-013 pide "DENY + trigger".
- `SUPUESTO:` **`SourceIpHash` no se guarda todavía.** 06 no define con qué sal se calcula, y una IP es un dato personal (08). BLK-F1-013 la define con los rechazos del canal firmado.
- `SUPUESTO:` **`ChannelNotAllowed` es un intento (Q3).** 06 ENT-PunchAttempt y 07 §4 lo listan como motivo. 02 dice "un canal no permitido no ofrece el botón (no hay intento, RN-141)": la página no lo ofrece (5g-1), pero un cliente que envía de todos modos deja su intento. Se propone alinear 02.
- `SUPUESTO:` **La razón social de un intento sin relación vigente es la de la relación más cercana (Q8)**, como dice la tabla. Toda persona con expediente tiene relación y adscripción desde su alta (BLK-F1-002). Si no las tuviera, no hay razón social para la cadena, y responde `PunchNotRecorded` sin `attemptId`.
- `SUPUESTO:` **Una persona sin expediente no deja intento.** No tiene cadena donde guardarlo (06 ENT-PunchAttempt pide `EmployeeId`). Responde `409 PunchNotRecorded` con `InactiveEmployment` y sin `attemptId`, aunque 07 lo marca obligatorio.
- `SUPUESTO:` **`PunchAttemptRecordedV1` se publica sin consumidor**, como los eventos de 6d (Q12). Desde ADR-IMP-008, TimeTracking lo declara sin consumidor y el *worker* marca sus mensajes como procesados.
- **El id del intento es el UUIDv7 que el servidor genera para el envío**, y el de un rechazo también. Un envío es una sola cosa: marcaje, intento o rechazo.
- **El 409 no tiene su esquema propio en OpenAPI todavía.** Tres códigos comparten el 409 de `POST /punches` (`PunchNotRecorded`, `ClientPunchIdConflict` y `PunchBusy`). El esquema `PunchNotRecordedProblem` de 07 llega con el cierre del cliente (6i).

### Trazabilidad (parte 6e)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-001 CA3, RN-144, 06 §5.3 (intento encadenado) | `RecordPunchHandler.AttemptAsync`, `PunchLedger.PunchAttemptRecordedBody`, `AttemptEmployer` | `PunchAttemptTests.RF_MAR_001_CA3_…`: el 409 con `attemptId`, la fila, la entrada con sus seis propiedades bajo la razón social de la relación, `jornada-verify` en verde, sin marcaje ni estado, el evento; el reenvío responde el mismo intento y no encadena; otro contenido va a la bitácora. `StructureEndpointsPunchContextTests.RF_ADM_015_CA1_…`: después de la baja, bajo la razón social de la que se le dio de baja, y antes del alta, bajo la de la primera relación |
| RF-VER-010 CA1, RN-141 | `RecordPunchHandler.AttemptAsync` | `StructureEndpointsPunchChannelTests.RF_VER_010_CA1_…`: el intento `ChannelNotAllowed` bajo la razón social vigente, y su reenvío con el mismo id y el mismo mensaje |
| RN-023 b, TST-094 | `RecordPunchHandler.RejectAsync` | `PunchAttemptTests.TST_094_…`: el 409 sin el id, el folio ni el trabajador del original; sin marcaje ni cadena para el segundo trabajador; la fila de la bitácora con su propio id; la cadena del original sin cambios y verificable |
| TST-046 (`RejectedSubmission`), SEC-002 | `table-classes.json`, RLS por introspección | `PunchSchemaTests.SEC_005_a_rejected_submission_…` (append-only para la aplicación y el dueño; la retención solo con su procedimiento firmado) y `TenantIsolationTests` (filtro y bloqueo de la tabla nueva) |
| 07 §4 (`attemptId`) | `Error.WithReference`, `ProblemMapping` | `ErrorTests` (3 pruebas) y `ProblemCatalogTests.The_id_an_error_left_recorded_…`. `PunchEndpointsTests`: la persona sin expediente no recibe `attemptId` |
| Q8 | `AttemptEmployer` | `AttemptEmployerTests` (4 pruebas): después de la baja, entre dos relaciones, antes del alta, la fecha en la zona del centro y sin relación |
| 07 §5.2 `PunchAttemptRecordedV1` | `PunchCodes.CodeOf(AttemptReason)` | `PunchCodesTests`: cada motivo con su par y el CHECK de la columna; `PunchAttemptTests` lee el evento del outbox |
| 06 §5.3 | `PunchLedger.PunchAttemptRecordedBody` | `PunchLedgerTests.The_body_of_PunchAttemptRecorded_…` |

No registra requisitos nuevos en los gates. RF-MAR-001 ya tiene su CA3, y el CA1 espera el comprobante (6f).

## 6. El resumen completo del marcaje (parte 6f-1)

Un marcaje se responde como lo pide 07 `PunchSummary`, al registrarlo y en el historial. El trabajador ve el folio, el estado, la categoría del motivo si está en revisión, la verificación, el centro y la huella de su entrada en la cadena (RF-MAR-012).

| Qué | Dónde | Cómo |
|---|---|---|
| Categoría del motivo (RN-143) | `Domain/ReviewCategory.cs` | `StatusReasonCategory` tiene las seis categorías de 07. `ReviewCategory.Of` sigue el orden de RN-144: primero el primer método de una regla que no pasó, después `OutOfSequence` y después la señal de mayor severidad (en empate, la primera del catálogo). Si nada de eso aplica, `ManualReview`. Cada método y cada señal del catálogo tiene su categoría. |
| La tubería la guarda | `RecordPunch.ViewOf` | `PunchView.StatusReasonCode` lleva la categoría de un estado inicial `UnderReview`, y queda vacío en uno `Valid`. |
| Resumen | `Punches/PunchContracts.cs`, `Punches/PunchViews.cs` | El `PunchSummary` tiene todas las propiedades de 07, cada una leída de las columnas canónicas de `Punch` y de su `PunchView`. `local` lleva la hora en la zona de referencia del día y en la de captura. `verification` sale de `MethodResultsJson`. `municipality` queda vacío y `evidenceUpload` dice que no hay selfie (la web no tiene ninguno de los dos). `PunchViews.ReadAsync` lee los nombres de los centros en una consulta y las huellas en una consulta por trabajador. |
| Nombre del centro | `IOrganizationQueries.GetWorkSiteNamesAsync` | Los nombres por id, en el tenant de la solicitud, a lo más 200 por consulta. Un id desconocido no aparece en la respuesta. |
| Huella (05 §5.5) | `IIntegrityLedger.GetFingerprintsAsync` | Los primeros 8 caracteres de `entryHash` en base32 de Crockford (`LedgerV1.Fingerprint`), por `seq` de la cadena del trabajador, a lo más 200 por consulta. |
| `POST /punches` | `RecordPunch.cs` (`PunchOutcome.Recorded`) | Un marcaje nuevo se responde con lo que la tubería ya tiene: su vista, el nombre del centro del día y la huella del recibo de su entrada. Un reenvío responde el original con su estado vigente (`OriginalAsync`). |
| `GET /me/punches` (RF-MAR-013) | `Punches/ListMyPunches.cs` | Lee `PunchView` unida a `Punch`, por la hora original y el id en orden descendente, con el mismo cursor. |
| Web | `apps/web` (prueba de `PunchPanel`), `packages/api-client` | El cliente se regenera. La página no cambia: usa `type`, `occurredAt` y `local.captureTimeZone`, que siguen igual. |

### Decisiones y `SUPUESTO:` (parte 6f-1)

- `SUPUESTO:` **Qué categoría lleva cada señal y cada método.** 06 §3.6.1 y 07 dan las categorías, pero no dicen cuál corresponde a cada señal o método.
  - Ubicación: los métodos de lugar (QR, geocerca, ubicación libre, IP) y las señales de ubicación, QR e IP.
  - Hora: `ClockSkewExceeded`, `TimeUnverifiable` y `OfflineDelayExceeded`.
  - Dispositivo: las señales del teléfono y del kiosco.
  - Identidad: la selfie, el PIN y el rostro.
  - `OutOfSequence`: también `NearDuplicate`, porque RN-022 lo trata como fuera de secuencia.
  - `ManualReview`: `OutsideScheduleWork` y `PunchDuringAbsence`, o cuando ningún método ni señal nombra el motivo. Un puntaje que llega al umbral siempre viene de señales, así que lleva la categoría de la más severa (corregido en 6f-2, MINOR de #156).

  Se propone agregar la columna a 06 §3.6.1.
- `SUPUESTO:` **`PunchView.StatusReasonCode` guarda la categoría del estado inicial.** 06 le da `vc(32)?` sin decir sus valores. Un cambio de estado posterior (RN-180, 6i y BLK-F1-018) escribe su motivo.
- `SUPUESTO:` **Las filas provisionales del esqueleto no se responden.** No tienen folio, verificación, entrada en la cadena ni vista. Ningún ambiente las tiene, porque el esqueleto no se desplegó (10 BLK-F0-012). El historial lee `PunchView`, así que no aparecen. Si un reenvío trae la llave de una de ellas, es `ClientPunchIdConflict`.
- **`municipality` queda vacío en la web.** El municipio sale de la ubicación de la captura (06 `Punch.MunicipalityCode`), y esa columna llega con los métodos de ubicación (BLK-F1-007). El comprobante muestra el centro.
- **La huella y el nombre del centro se leen por contrato** (05 §3.4). TimeTracking no lee las tablas de Integrity ni las de Organization.
- **Un centro o una entrada que falte es una inconsistencia**: la lectura falla con un error del servidor, sin inventar el dato. Los centros no se borran, y una entrada que falte es un incidente de integridad (SEC-006).

### Trazabilidad (parte 6f-1)

| Requisito | Código | Prueba |
|---|---|---|
| 07 `PunchSummary`, RF-MAR-012 (folio, estado, huella) | `PunchViews.Summary`, `RecordPunch` | `PunchPipelineTests.RF_MAR_001_…`: la respuesta completa (folio, hora de referencia y de captura, estado, verificación, centro, huella de la entrada, sin selfie) y el historial con el mismo resumen |
| RN-143 (la categoría, no la heurística) | `ReviewCategory`, `RecordPunch.ViewOf` | `ReviewCategoryTests` (6 pruebas) y `PunchPipelineTests.RF_MAR_004_…` (fuera de secuencia y casi duplicado: `OutOfSequence` en la vista y en la respuesta) |
| RN-023 a (el reenvío responde el original) | `RecordPunch.OriginalAsync` | `PunchPipelineTests.RN_023_…`: el mismo resumen. `PunchEndpointsTests.A_request_that_loses_the_race_…`: el ganador canónico de la carrera |
| RF-MAR-013 (historial desde la vista) | `ListMyPunchesHandler` | `PunchPipelineTests.RF_MAR_001_…` y `PunchEndpointsTests` (páginas, cursor y rango) |
| 05 §3.4 (contratos) | `GetWorkSiteNamesAsync`, `GetFingerprintsAsync` | `PunchPipelineTests.The_names_of_the_work_sites_and_the_fingerprints_…`: por id, sin desconocidos, con su límite |

No registra requisitos nuevos en los gates. RF-MAR-012 CA1 espera el comprobante y la búsqueda por folio (6f-2 y 6f-3), y RF-MAR-013 CA1 espera las correcciones (BLK-F1-019).

## 7. El detalle y el comprobante del marcaje (parte 6f-2)

Quienes tienen `Punch.View` en la matriz (jefes, RH, administradores, nómina, auditores y soporte; 07 §2.3) leen un marcaje completo dentro de su alcance: cómo llegó, su valor vigente y sus señales. El trabajador lee el comprobante de sus marcajes (RF-MAR-012).

| Qué | Dónde | Cómo |
|---|---|---|
| `GET /punches/{punchId}` (`Punch.View`) | `Punches/GetPunch.cs` (`GetPunchQuery`) | El `PunchDetail` de 07: el `PunchSummary` de 6f-1 más el canal, la recepción, el reloj del dispositivo, `offline`, la fecha de jornada, el valor vigente de `PunchView` (`effective`), las marcas de corrección y disputa y las señales. Fuera del alcance del que pregunta para `Punch.View`, 404, igual que un id de otro tenant o que no existe (07 §2.3). |
| Señales (RN-143) | `PunchSignals`, `ReviewCategory` | Los códigos de la entrada `PunchRecorded` de la cadena (06 §5.3), en su orden, con la severidad que les da la tubería en línea. Cada señal lleva su categoría y su severidad; el código solo va a quien tiene a ese trabajador en su alcance de `PunchReview.View`. Los demás ven `code: null`. |
| La entrada de la cadena | `IIntegrityLedger.GetFactAsync` | El tipo, la fuente, el cuerpo y la huella de una entrada por `seq` del trabajador, por contrato (05 §3.4). La lectura comprueba que sea el `PunchRecorded` de ese marcaje. |
| `GET /punches/{punchId}/receipt` (`Punch.ViewReceipt`) | `GetPunchReceiptQuery`, `ReceiptMethod` | El `PunchReceipt` de 07: folio, tipo, hora con su hora local y de referencia, centro, municipio, método, estado y huella. El método es el texto es-MX de los métodos de la regla, unidos con `+`, o el canal cuando la regla no pide ninguno (la web sin métodos: "Web"). |
| `Location` del 201 | `PunchEndpoints.RecordAsync` | Un marcaje nuevo responde `Location: /api/v1/punches/{punchId}` (07 §4), que 6d dejaba fuera mientras el detalle no existía. Un reenvío (200) no lo lleva. |
| Cliente | `packages/api-client` | Se regenera con `PunchDetail`, `PunchEffective`, `SignalView` y `PunchReceipt`. La web todavía no los usa: la pantalla de detalle y la de revisión llegan con BLK-F1-018 y el comprobante en la app con BLK-F1-011. |
| TST-050 | `OperationFixtures`, `Tst050Tests` | Las dos operaciones tienen su siembra (un marcaje canónico con su vista y su entrada, `TestDatabase.AddCanonicalPunchAsync`). El comprobante es solo de los marcajes propios, así que el aislamiento usa `SeedOwned`: siembra un marcaje del trabajador que es quien llama en cada tenant. |

### Decisiones y `SUPUESTO:` (parte 6f-2)

- `SUPUESTO:` **Las señales se leen de la entrada de la cadena hasta que exista `time.RiskSignal`** (06 ENT-RiskSignal, BLK-F1-018, Q10). La entrada `PunchRecorded` ya nombra las señales del marcaje, y su severidad es la del catálogo que usa la tubería (`ClockSkewExceeded` según `offline`). `ForeignSite` y `PunchDuringAbsence` tienen una severidad por caso que la entrada no dice; la tubería en línea no las registra todavía (geocerca en BLK-F1-010, ausencias en `Attendance`). Si una entrada las trae, la lectura falla en vez de adivinar su severidad.
- **El código de una señal solo va a quien revisa** (RN-143: "el trabajador ve la categoría del motivo, no la heurística"; 07: "detalle para revisores"). Quien revisa es quien tiene al trabajador en su alcance de `PunchReview.View`. Hoy solo nómina ve la categoría y la severidad sin el código: el auditor tiene `Punch.View` y `PunchReview.View` con el mismo alcance, así que fuera de él recibe 404 y dentro, el código (MINOR de #157).
- `SUPUESTO:` **El texto del método del comprobante.** 07 da un ejemplo ("Geofence + foto") sin el catálogo. Cada método se nombra en español (geocerca, ubicación, QR del centro, red autorizada, foto, kiosco, rostro), en el orden de la regla y con la primera letra en mayúscula. Sin métodos, el canal (app, kiosco, web, corrección, registro asistido). Un método o canal que 07 no nombra hace fallar la lectura.
- **El comprobante es solo de los marcajes propios**, como lo transcribe la matriz (07 §2.3, "registrar": `S` para todos los roles que tienen `Punch.ViewReceipt`). 07 §3 dice "EMP (propio), HR". RH lee lo mismo, y más, en el detalle. Se propone alinear 07 §3 con la matriz.
- **`GET /punches/{id}` sigue la matriz: el trabajador recibe 403.** 07 §3 dice "EMP (propio)", pero la matriz no le da `Punch.View`. Ver la `PREGUNTA ABIERTA` Q13.
- `SUPUESTO:` **Sin `?include=claimedTime`.** La hora declarada (`ClaimedTimeJcs`, D50) solo existe en un marcaje offline, que llega con BLK-F1-013. La web no la tiene.
- **Sin `ETag`.** Un marcaje no se modifica con `If-Match` (RF-MAR-017), así que las lecturas no lo llevan.
- **Sin selfie ni coordenadas.** Son vistas aparte con permiso de datos sensibles y bitácora (`/selfie`, `/location`, PRV-032), y llegan con sus métodos (BLK-F1-007 y BLK-F1-009).
- **El MINOR de #156:** la nota y el `<remarks>` de `ReviewCategory` ya no dicen que un puntaje sin señal dominante es `ManualReview`. Un puntaje siempre viene de señales y lleva la categoría de la más severa; `ReviewCategoryTests` prueba cinco señales `Low`.

### Trazabilidad (parte 6f-2)

| Requisito | Código | Prueba |
|---|---|---|
| 07 `PunchDetail`, RN-143 (código solo para revisores) | `GetPunchHandler`, `PunchSignals` | `PunchReadTests.RN_143_…`: el detalle completo de un marcaje en revisión (tres señales con categoría y severidad) para el administrador; nómina ve `code: null`; el marcaje válido sin señales y con la huella de la cadena. `PunchReadsTests` (orden, severidades en línea y offline, las dos señales que se rechazan, cuerpos mal formados) |
| 07 §2.3 (fuera del alcance, 404) | `GetPunchHandler.FindAsync` | `PunchReadTests.A_punch_out_of_the_scope_…`: RH del centro 200; RH y auditor de otro centro 404; id desconocido 404; el trabajador 403 |
| RF-MAR-012 (comprobante) | `GetPunchReceiptQuery`, `ReceiptMethod` | `PunchReadTests.RF_MAR_012_…`: el comprobante del propio marcaje; otro trabajador, el administrador y un id desconocido reciben 404. `PunchReadsTests.The_method_of_a_receipt_…` |
| SEC-003, SEC-029 (TST-050) | `OperationFixtures` | `Tst050Tests`: aislamiento entre tenants y la matriz de roles de las dos operaciones |
| 05 §3.4 (contratos) | `IIntegrityLedger.GetFactAsync` | `PunchReadTests.RN_143_…` (la huella y las señales salen de la entrada) |
| 07 §4 (`Location` del 201) | `PunchEndpoints.RecordAsync` | `PunchEndpointsTests.SEC_011_…`: el 201 apunta al detalle del marcaje |

No registra requisitos nuevos en los gates. RF-MAR-012 CA1 espera la búsqueda por folio (6f-3).

## 8. La búsqueda de marcajes (parte 6f-3)

Quienes tienen `Punch.View` en la matriz (jefes, RH, administradores, nómina, auditores y soporte; 07 §2.3) buscan los marcajes de los trabajadores que alcanzan, también por el folio de un comprobante (RF-MAR-012 CA1: "RH puede buscar el marcaje por ese folio").

| Qué | Dónde | Cómo |
|---|---|---|
| `GET /punches` (`Punch.View`) | `Punches/SearchPunches.cs` (`SearchPunchesQuery`), `PunchEndpoints.SearchAsync` | Los filtros de 07 §3 (`employeeId`, `workSiteId`, `from`, `to`, `status` con uno o varios de `PunchStatus`, y `folio`), más `limit` y `cursor` (07 §1.5). Responde la `PunchPage` de `/me/punches`: cada marcaje con su `PunchSummary`, del más reciente al más antiguo por su hora original y su id. |
| Alcance (05 §4.6, 07 §2.3) | `SearchPunchesHandler` | Solo los marcajes de los trabajadores del alcance de `Punch.View`. Un `employeeId` fuera del alcance, de otro tenant o que no existe recibe el mismo 404. Un `workSiteId` que no existe en el tenant, 404. |
| Folio | `Folio.TryNormalize` | El folio como lo escribe una persona: sin guiones, en minúsculas, con espacios, o con O por 0 e I o L por 1. Se compara normalizado. Un texto que no es un folio, 400. |
| Fechas de jornada (07 §1.5 y §1.8) | `BusinessDates` | `from` y `to` son fechas `AAAA-MM-DD` inclusivas en la zona de referencia de cada marcaje (Z3, `Punch.ReferenceTimeZone`). Van del inicio del primer día al inicio del día siguiente al último, con NodaTime y la TZDB del servidor; un día puede durar 23 o 25 horas donde la zona cambia de horario. |
| Cursor (07 §1.5) | `NameCursor` | Lleva la hora original y el id del último marcaje de la página, ligado a los filtros en su forma canónica (los estados sin repetir y ordenados, el folio normalizado). Un cursor de otra búsqueda, 400. |
| Validación | `SearchPunchesValidator` | Cada campo mal formado es un error con su nombre: una fecha que no es `AAAA-MM-DD`, `to` antes de `from`, un estado que no es de 07 (con las mayúsculas de 07), un folio inválido, `limit` fuera de 1 a 200 o un cursor que no es de esta búsqueda. |
| Cliente | `packages/api-client` | Se regenera con `Punches_List` y sus parámetros. La web todavía no la usa: la pantalla de búsqueda y la bandeja de revisión llegan con BLK-F1-018. |
| TST-050 | `OperationFixtures`, `Tst050Tests` | La operación usa la siembra del marcaje canónico de 6f-2, con su trabajador y su centro como ids de la consulta. |

### Decisiones y `SUPUESTO:` (parte 6f-3)

- `SUPUESTO:` **Las fechas se leen en la zona de referencia de cada marcaje** (07 §1.8, Z3). Un mismo día empieza a otra hora en Tijuana que en la Ciudad de México.
  - La búsqueda primero lee qué zonas tienen marcajes alrededor de las fechas, con un margen de UTC−12 a UTC+14.
  - Luego arma un solo predicado: para cada zona, los instantes entre sus medianoches. SQL Server lo evalúa junto con el *keyset* de la página.
- `SUPUESTO:` **El alcance llega como la lista de trabajadores que alcanza hoy** (`EmployeeScope.EmployeesAsync`). El contexto de `TimeTracking` no puede traducir el predicado sobre las tablas de la estructura (05 §3.4). El alcance de todo el tenant no filtra por trabajador, y un alcance vacío responde una página vacía.
- **Un centro del tenant fuera del alcance responde una página vacía; un centro que no existe, 404.** El alcance es de trabajadores (05 §4.6), no de centros. Responder 404 a un centro existente fuera del alcance obligaría a decidir qué centros "ve" cada quien, y la matriz no lo dice.
- **Los estados son los de 07 `PunchStatus`**, escritos como en 07 (`Valid`, `UnderReview`, `Invalidated`). Para varios estados se repite el parámetro (`?status=Valid&status=UnderReview`).
- `SUPUESTO:` **`operationId` `Punches_List`.** El fragmento OpenAPI de 07 no trae esta operación; se propone agregarla.
- `SUPUESTO:` **Busca y lee el detalle quien tiene `Punch.View` en la matriz (07 §2.3), no solo los roles que nombra 07 §3.** 07 §3 da `GET /punches` y `GET /punches/{punchId}` a jefes, RH, administradores y auditores. La matriz también da `Punch.View` a nómina (alcance `O`) y a soporte (`R`). El código sigue la matriz, como en 6f-2, y se propone alinear 07 §3 (MINOR de #158).
- `SUPUESTO:` **El cursor no va firmado**, igual que los demás de la API (`NameCursor`). Un cursor alterado solo mueve la página dentro de lo que el alcance y el RLS ya permiten.
- **Los dos MINOR de #157:**
  - §7 ya no dice que el auditor de otro centro ve la categoría sin el código.
  - `ReviewCategoryTests` prueba cinco señales `Low` de categorías distintas. La primera en llegar y la última del catálogo son de dispositivo, y la primera del catálogo es la única de ubicación. Así la prueba solo pasa con el desempate de 06 §3.6.1.

### Trazabilidad (parte 6f-3)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-012 CA1 (RH busca por folio) | `SearchPunchesHandler`, `Folio.TryNormalize` | `PunchReadTests.RF_MAR_012_HR_finds_a_punch_by_its_folio_…`: por folio en minúsculas y sin guiones, por trabajador, centro, estado y fechas; páginas de uno con su cursor. |
| 07 §1.5 y §1.8 (fechas en la zona de referencia) | `BusinessDates` | `PunchSearchTests`: la Ciudad de México, Tijuana con su día de 23 horas, extremos abiertos y el predicado por zona. `PunchReadTests.RF_MAR_012_…`: un marcaje de Tijuana y uno de la Ciudad de México en el mismo día. |
| 07 §1.5 (cursor ligado a los filtros) | `SearchPunchesHandler.Filters`, `After` | `PunchSearchTests.A_cursor_belongs_to_the_filters_…`. `PunchReadTests.RF_MAR_012_…`: el cursor en otra búsqueda, 400. |
| 07 §2.3 y 05 §4.6 (alcance, 404) | `SearchPunchesHandler` | `PunchReadTests.The_search_keeps_the_punches_of_the_scope_…`: RH del centro ve solo su centro; un trabajador fuera del alcance o desconocido, 404; un centro desconocido, 404; un centro fuera del alcance, página vacía; el trabajador, 403. |
| Validación (07 §1.3 `ValidationFailed`) | `SearchPunchesValidator` | `PunchSearchTests.The_validator_names_each_field_…` y `A_business_date_is_iso_…`. |
| SEC-003, SEC-029 (TST-050) | `OperationFixtures` | `Tst050Tests`: aislamiento entre tenants y la matriz de roles de `Punches_List`. |

No registra requisitos nuevos en los gates. RF-MAR-012 CA2 espera el cambio de estado de un marcaje (RN-180, 6i y BLK-F1-018).

## 9. Un marcaje no se edita ni se borra (parte 6f-4)

Ningún rol, tampoco el administrador, edita ni borra un marcaje: los cambios van por corrección (RF-MAR-017). La API responde que la operación no existe y guarda el intento en la bitácora del tenant (CA1).

| Qué | Dónde | Cómo |
|---|---|---|
| `PUT`, `PATCH` y `DELETE` sobre `/punches/{punchId}` | `PunchEndpoints.RefuseEditAsync` | Responden 405 `PunchEditNotAllowed` (07 §1.3) con `Allow: GET` (RFC 9110 §15.5.6), exista o no el marcaje y esté o no al alcance de quien llama. No leen el cuerpo ni tocan el marcaje. Quedan fuera del contrato (`ExcludeFromDescription`), porque 07 §3 dice que "no existen". |
| Bitácora | `RecordPunchEditAttemptCommand` | Una entrada `PunchEditAttempted` (06 ENT-AuditEntry) por intento, con la entidad `Punch`, el id de la ruta y el método en `ScopeJson` (`{"method":"PUT"}`). El cuerpo nunca se guarda. La entrada se escribe aunque el cliente cuelgue después de enviar. |
| Quién | `RequireAuthorization()` | Cualquier persona con sesión, de cualquier rol: el endpoint no declara permiso, solo pide una sesión (la política por defecto). Sin sesión, 401, como cualquier operación de la API. |
| 405 en el catálogo de errores | `ErrorType.MethodNotAllowed`, `Error.MethodNotAllowed`, `ProblemMapping` | La categoría que faltaba para que un módulo responda 405 con su propio código. El título es el del 405 que ya producía el ruteo (`MethodNotAllowed`). |

### Decisiones y `SUPUESTO:` (parte 6f-4)

- `SUPUESTO:` **Una sesión sin tenant (la plataforma) recibe el mismo 405 sin entrada en la bitácora.** La bitácora es de un tenant (06 ENT-AuditEntry) y la plataforma no tiene una propia todavía. Un operador de la plataforma tampoco alcanza los marcajes de un tenant.
- **El 405 no depende del marcaje.** Responder 404 a un id que no existe diría cuáles existen. La entrada guarda el id como llegó.
- **El método se guarda en mayúsculas.** El ruteo acepta `put` igual que `PUT`, y la entrada guarda el nombre canónico.
- **Fuera del contrato OpenAPI.** Por eso no entran en TST-050, que recorre las operaciones del documento. La prueba de RF-MAR-017 cubre los roles.
- **Los MINOR de #158:**
  - §7 y §8 nombran a quienes tienen `Punch.View` según la matriz, y §8 lo marca como `SUPUESTO:` con su cambio a docs propuesto.
  - `ReviewCategoryTests` prueba dos conjuntos de cinco señales `Low`. En cada uno, la primera del catálogo llega en medio y es la única de su categoría. En el primero gana la categoría mayor del conjunto y en el segundo la menor, así que solo pasa con el desempate del catálogo.
- **Sin X-CSRF no hay intento.** Con la cookie de la web, un `PUT` sin la cabecera es 400 antes de llegar al endpoint (SEC-044). Una página de otro sitio no actúa por la persona, así que no hay intento de esa persona que guardar.

### Trazabilidad (parte 6f-4)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-017 CA1 (405 y bitácora) | `RefuseEditAsync`, `RecordPunchEditAttemptHandler` | `PunchReadTests.RF_MAR_017_CA1_no_role_edits_or_deletes_a_punch_…` (nombre de 6i-2): el administrador, RH y el trabajador, con `PUT`, `PATCH` y `DELETE`, reciben 405 `PunchEditNotAllowed` con `Allow: GET`, también para un id que no existe. Sin sesión, 401. El marcaje queda igual, y la bitácora tiene una entrada por intento con su método. `PunchEditAttemptTests`: la entrada y los métodos que no son de edición. |
| 07 §1.3 (405 con código) | `ErrorType.MethodNotAllowed`, `ProblemMapping` | `ProblemCatalogTests`, `ProblemDetailsContractTests` y `ErrorTests`: la categoría da 405, su código y su título. |
| SEC-028 (cada endpoint declara cómo se autoriza) | `RequireAuthorization()` | `PermissionConventionTests.SEC_028_…` en el host real. |

No registra requisitos nuevos en los gates. RF-MAR-017 CA2 (un marcaje alterado en la base rompe la cadena) espera la verificación de integridad que compara el marcaje con su entrada. 6i-2 lo prueba con la cadena (§15).

## 10. La hora del servidor (parte 6g-1)

El dispositivo calcula su hora confiable a partir de la hora del servidor (RN-007, 05 §6.5). `GET /time` se la da con milisegundos. También da el umbral de desfase del reloj y la ventana offline que aplican a la persona.

| Qué | Dónde | Cómo |
|---|---|---|
| `GET /time` (`System_GetTime`, API-System) | `Time/ServerTimeEndpoints.cs`, `GetServerTimeQuery` | Responde el `ServerTime` de 07: `serverInstant` en UTC con milisegundos (se cortan, nunca se redondean hacia arriba), `maxClockSkewSeconds`, `offlineMaxWindowHours` y `timeToken`. |
| `Cache-Control: no-store` | `NoStore()`, `NoStoreOperationTransformer` | Un metadato del endpoint pone la cabecera antes del handler, y el documento OpenAPI la declara en el 200 (`const: no-store`), como el fragmento de 07. |
| Quién | `RequireAuthorization()` | Cualquier persona con sesión, de cualquier rol (07 §2.3, fila API-System). No declara permiso. Sin sesión, 401. |
| Los valores de la persona | `GetServerTimeHandler` | Un trabajador con relación laboral vigente recibe los valores de su ubicación, como los lee un marcaje suyo (RN-220, `GetPunchContextAsync`). Cualquier otra persona (sin expediente, sin relación vigente o sin tenant) recibe los del nivel del tenant, o los de 03 §12.3 si el tenant no los fija. |
| `offline_max_window_hours` en el contexto del marcaje | `PunchPolicies.OfflineMaxWindow`, `PunchPolicyValues` | Es el séptimo valor y se lee junto con los otros seis. También lo usará la señal `OfflineDelayExceeded` de BLK-F1-013. |
| El nivel del tenant | `IOrganizationQueries.GetTenantPunchPoliciesAsync`, `PolicyPlacement.Nobody` | Lee en una consulta los valores del tenant de las llaves del marcaje. Con la ubicación de nadie en particular, solo alcanzan los del nivel del tenant. Fuera de un tenant, el filtro de EF y el RLS no leen nada y quedan los valores por defecto. |
| Cliente | `packages/api-client` | Se regenera con `System_GetTime` y `ServerTime`. La web no lo usa; la app lo usará con BLK-F1-012. |
| TST-050 | `OperationFixtures` | La operación no tiene ids, así que entra en la matriz de roles de las operaciones de cualquier sesión. |

### Decisiones y `SUPUESTO:` (parte 6g-1)

- `SUPUESTO:` **`timeToken` es `null` para todos por ahora.** Autentica el instante para un dispositivo vinculado (07 §4.7). Los dispositivos llegan con BLK-F1-011 y sus marcajes offline con BLK-F1-013, que agrega la llave `time-token-v{n}` en Key Vault y el desfase medido (`EmployeeDevice.LastClockOffsetMs`). Para la web, 07 ya dice `null`.
- `SUPUESTO:` **`x-roles` sin el kiosco.** 07 §2.3 también le da `time` al kiosco, pero el kiosco todavía no tiene credenciales propias (`kioskClientCredentials`). Entra con su bloque.
- `SUPUESTO:` **Sin relación vigente, el nivel del tenant se lee en la fecha de la zona de referencia del país** (`America/Mexico_City`, como el catálogo normativo). Un valor del tenant no tiene un centro que le dé zona. La diferencia solo se nota el día en que empieza un valor del tenant, en las horas en que las zonas de México están en fechas distintas.
- **Sin 426.** 07 dice que `/time` nunca responde 426 por versión de app (RNF-028). Hoy la API no revisa `X-App-Version` en ninguna ruta. Cuando lo haga, `/time` y `/sync/*` quedan fuera.
- **Sin 429 en `/time`.** La cuota del marcaje en línea llega con 6g-2; `/time` sigue sin política (§11).
- **Los milisegundos se cortan.** El texto que el cliente copia a `lastSync` es el instante exacto que usó el servidor (07 §4.7).

### Trazabilidad (parte 6g-1)

| Requisito | Código | Prueba |
|---|---|---|
| 07 API-System `GET /time`, `ServerTime` (RN-007, 05 §6.5) | `ServerTimeEndpoints`, `GetServerTimeHandler` | `ServerTimeTests.The_time_of_the_server_has_milliseconds_…` (integración):<br>- el instante con milisegundos y `no-store`;<br>- sin valores del tenant, los de 03 §12.3;<br>- con valores del tenant y del trabajador, cada persona recibe los de su nivel más específico;<br>- sin sesión, 401.<br>`ServerTimeTests` (unitarias): sin tenant no se leen miembros; sin expediente o sin relación vigente, el nivel del tenant al mismo instante. |
| RN-008, D25 (`offline_max_window_hours`) | `PunchPolicyValues`, `PolicyPlacement.Nobody` | `PunchPolicyValuesTests`: el valor por defecto, el nivel más específico y el nivel del tenant para nadie en particular. `StructureEndpointsPunchPoliciesTests.The_context_of_a_punch_carries_…`: el valor de un centro en el contexto del marcaje. |
| 07 fragmento (`Cache-Control: no-store`) | `NoStoreOperationTransformer` | `OpenApiDocumentTests.The_time_of_the_server_declares_that_no_cache_keeps_it`. |
| SEC-028, SEC-029 | `RequireAuthorization()`, `OperationFixtures` | `PermissionConventionTests.SEC_028_…`; `Tst050Tests`: matriz de roles. |

No registra requisitos nuevos en los gates. SEC-014 (el `lastSync` autenticado con `timeToken`) espera BLK-F1-013.

## 11. La cuota del marcaje en línea (parte 6g-2)

Un marcaje en línea cuenta contra la cuota `punch-online` de 07 §1.7: 12 por minuto con ráfaga de 6. Por encima de la cuota, la API responde 429 `RateLimited` con `Retry-After` y no registra nada. La cuota protege el servicio de un cliente que reintenta sin parar; un trabajador marca unas cuatro veces al día.

| Qué | Dónde | Cómo |
|---|---|---|
| La política `punch-online` | `RateLimiting/PunchOnlinePolicy.cs`, `RateLimitingSetup` | `Microsoft.AspNetCore.RateLimiting` con un *token bucket* por persona en cada tenant (`tenant_id` y `sub` de la sesión), en la memoria de la instancia (05 §14.7). Sin cola: un marcaje de más se responde de inmediato, nunca se retiene. |
| Los límites | `PunchOnlineLimits` (sección `RateLimiting:PunchOnline`) | Por defecto, los de 07 §1.7: una cubeta de 6 que recupera uno cada 5 segundos (12 por minuto). Se cambian por configuración (`PermitsPerMinute`, `Burst`); unos límites inválidos detienen el arranque del host, no el primer marcaje. |
| El 429 | `RateLimitResponse` y las *status code pages* del host | `Retry-After` en segundos enteros (al menos 1), `RateLimit-Policy: "punch-online";q=12;w=60` y `RateLimit: "punch-online";r=0;t=5`. El cuerpo es el Problem Details `RateLimited` de 07 §1.3. |
| Dónde va en la tubería | `Program.cs` (`UseJornadaRateLimiting`) | Después de la autorización: la partición es la persona, y una solicitud sin sesión recibe su 401 sin gastar nada. Antes de la idempotencia: un 429 nunca se guarda como la respuesta de una llave. |
| `POST /punches` | `PunchEndpoints` (`RequireRateLimiting`) | Nombra la política. El nombre vive en `RateLimitPolicies` (Infrastructure), para que el host y los módulos usen el mismo. |
| El contrato | `RateLimitOperationTransformer` | La operación declara `x-rate-limit-policy: punch-online` y el `429` con `Retry-After` (entero, mínimo 1) y Problem Details, como el fragmento de 07. También declara `RateLimit-Policy` y `RateLimit`. El cliente generado no cambia. |
| Las demás pruebas de integración | `ApiServer` | Suben los límites, porque marcan muchas veces seguidas como una sola persona (ocho a la vez en `PunchEndpointsTests`). `PunchRateLimitTests` pone los suyos para ver el 429. |

### Decisiones y `SUPUESTO:` (parte 6g-2)

- `SUPUESTO:` **La partición es la persona en su tenant.** 07 §1.7 dice "dispositivo / usuario / kiosco". Hoy el marcaje en línea solo es de la web, así que la partición es la persona de la sesión, y cada tenant de la persona tiene su cubeta. El dispositivo y el kiosco tienen su partición cuando tengan credenciales propias (BLK-F1-011 y el bloque del kiosco).
- `SUPUESTO:` **La prioridad 1 sale de las particiones.** No hay limitador global ni compartido con otra política, así que ninguna otra cola gasta la cuota de un marcaje. Cuando lleguen `punch-sync` y las demás políticas, cada una tendrá sus propias particiones.
- `SUPUESTO:` **Las cabeceras `RateLimit-Policy` y `RateLimit` siguen el borrador IETF más reciente**, como campos estructurados: la cuota de la ventana (`q`, `w` en segundos), lo que queda (`r`) y los segundos para que haya más (`t`). El borrador todavía no es RFC y su formato puede cambiar.
- `SUPUESTO:` **Las cabeceras van solo en el 429.** 07 §1.7 las nombra con el 429 y no dice si también van en las respuestas que pasan; el borrador las permite en cualquier respuesta. Es una decisión de esta parte, no una regla de 07 (MINOR de #161). Va a los cambios a docs propuestos.
- **`Retry-After` redondea hacia arriba.** El cliente nunca reintenta antes de lo que dijo el limitador. Si el limitador no lo dice, se usa el tiempo de un permiso de la ventana (5 segundos).
- **Un reenvío del mismo sobre también cuenta.** La cuota se aplica antes de leer el cuerpo, así que no distingue un reenvío idempotente de un marcaje nuevo. Con 6 seguidos y 12 por minuto, un cliente que respeta `Retry-After` no pierde marcajes.
- **`GET /time` sigue sin política.** El fragmento de 07 le declara un `429`, pero no le pone `x-rate-limit-policy`, y la tabla de §1.7 no lo nombra. Queda sin cuota hasta que 07 diga cuál le toca; el WAF limita por IP antes (SEC-055). Va a los cambios a docs propuestos.
- **La cuenta es por instancia** (05 §14.7, MVP). Con varias instancias detrás del balanceador, una persona podría pasar la cuota en proporción. En el MVP no hay un almacén compartido de contadores.
- **Sin tenant, `GET /time` da los valores de 03 §12.3 (MINOR de #160).** La revisión de 6g-1 notó que la prueba unitaria sin tenant no distinguía ese caso, porque el *fake* respondía el nivel del tenant. Ahora el *fake* responde los valores por defecto fuera de un tenant, como la consulta real. Toda sesión trae un tenant, así que la prueba de integración no pide `GET /time` sin tenant: llama `IOrganizationQueries.GetTenantPunchPoliciesAsync` fuera de un tenant (300 s y 72 h) y dentro del tenant A (200 s y 48 h).

### Trazabilidad (parte 6g-2)

| Requisito | Código | Prueba |
|---|---|---|
| 07 §1.7 `punch-online` en `POST /punches` | `PunchOnlinePolicy`, `PunchOnlineLimits`, `RateLimitResponse`, `PunchEndpoints` | `PunchRateLimitTests.Past_the_burst_a_punch_gets_429_…` (integración):<br>- con 1 por minuto y ráfaga de 2, el tercer marcaje recibe 429 `RateLimited` con `Retry-After`, `RateLimit-Policy` y `RateLimit`;<br>- no registra nada: dos marcajes y dos entradas en la cadena;<br>- otro trabajador del tenant sigue marcando.<br>`RateLimitingTests` (el host real con un *endpoint* de prueba): los límites por defecto; la partición por persona y tenant; el 429 con su cuerpo y sus cabeceras; sin persona no se cuenta; los límites de la configuración y los inválidos que detienen el arranque. |
| 07 §1.3 `RateLimited` | Las *status code pages* (`ProblemMapping`) | `RateLimitingTests.Past_the_burst_…`: `application/problem+json` con `code` `RateLimited`. |
| 07 `GET /time` sin tenant (03 §12.3; MINOR de #160) | `GetServerTimeHandler`, `GetTenantPunchPoliciesAsync` | `ServerTimeTests.Outside_a_tenant_…` (unitaria): los valores por defecto, sin leer miembros. `ServerTimeTests` (integración): la consulta fuera de un tenant da los de 03 §12.3, y dentro del tenant, los suyos. |
| 07 fragmento (`x-rate-limit-policy`, `429`) | `RateLimitOperationTransformer` | `OpenApiDocumentTests.The_online_punch_declares_its_rate_limit_policy_…`: la política y el `429` de `POST /punches`; toda política es de 07 §1.7 y trae su `429`. |

No registra requisitos nuevos en los gates.

## 12. Las notas del trabajador (parte 6h-1)

D30: el trabajador agrega una nota a un marcaje ya registrado, y el marcaje no cambia. La nota es un hecho nuevo junto a él. Su texto vive en `time.PunchNote`, que la retención puede suprimir, y su compromiso con sal entra a la cadena del trabajador como `PunchAnnotationAdded`.

| Qué | Dónde | Cómo |
|---|---|---|
| Las tablas | `PunchNote` (suprimible) y `PunchAnnotation` (append-only), migración `PunchNotesAndAnnotations`, `db/security/table-classes.json` | 06 ENT-PunchNote y ENT-PunchAnnotation. La nota guarda el texto, su sal y su compromiso. Un CHECK exige el texto y la sal juntos hasta que la retención suprima los dos, y entonces exige la fecha de la supresión. La anotación guarda el mismo compromiso y su `LedgerSeq`, con llaves foráneas al marcaje y a la nota. Una nota es el texto de una sola anotación. |
| El compromiso | `PunchNotes.Commitment` | `HMAC-SHA256(sal de 32 bytes, UTF-8 del texto)` (05 §5.3, ADR-004), sobre el texto tal como se escribió. Mientras existen el texto y la sal, prueban que el texto es el original. Cuando la retención los suprime, el compromiso ya no se puede revertir. |
| La cadena | `PunchLedger.PunchAnnotationAddedBody` | `PunchAnnotationAdded` con `punchId`, `annotationId` y `noteCommitment` en base64url sin relleno (06 §5.3, la entrada de seq 4 del vector dorado), bajo la razón social del marcaje. Nunca lleva el texto. |
| `POST /punches/{punchId}/annotations` | `AnnotatePunchHandler`, `PunchEndpoints` | El permiso es `Punch.Record`, y solo para un marcaje canónico del trabajador de la persona. Cualquier otro (de otra persona, una fila provisional o un id que no es marcaje) da 404. Pide `Idempotency-Key` y responde 201 con la nota. |
| `GET /punches/{punchId}/annotations` | `ListPunchAnnotationsHandler` | `Punch.View` con el alcance de quien pregunta, como el detalle del marcaje. Fuera del alcance, 404. Las notas van de la más antigua a la más reciente, y `text` es `null` si la retención ya la suprimió. |
| TST-050 | `OperationFixtures`, `Tst050Tests` | Las dos operaciones. La suite de aislamiento usa un marcaje propio de quien llama. |

### Decisiones y `SUPUESTO:` (parte 6h-1)

- `SUPUESTO:` **El permiso del `POST` es `Punch.Record`, solo para los marcajes propios.** 07 §3 da la nota a EMP, y la matriz (07 §2.3) no tiene un permiso para ella. `Punch.Record` es `S` para toda persona. La nota además exige que el marcaje sea del trabajador de la persona, así el kiosco, que tendrá `Punch.Record` con alcance de centro, no escribe notas. Va a los cambios a docs propuestos.
- `SUPUESTO:` **El `GET` sigue `Punch.View`, y el trabajador recibe 403 (Q13).** 07 §3 da la lectura a "EMP (propio)", la misma diferencia con la matriz que la del detalle del marcaje. El trabajador verá sus notas en el detalle de su día (`GET /me/workdays/{workdayDate}`, que 07 §3 describe con las anotaciones) cuando llegue.
- `SUPUESTO:` **El texto se guarda tal como se escribió**, sin recortar ni normalizar, y el compromiso es sobre esos bytes. Se rechaza:
  - un texto vacío o con solo espacios;
  - uno de más de 1,000 unidades UTF-16, como cuenta `nvc(1000)` (un emoji fuera del plano básico cuenta dos);
  - uno con un sustituto suelto, que no tiene UTF-8.
- `SUPUESTO:` **Sin límite de notas por marcaje.** 07 no fija uno. La cuota `tenant-write` de 07 §1.7 las acotará cuando llegue. Va a los cambios a docs propuestos.
- **`RetainUntilUtc` queda vacío.** La nota sigue al marcaje (R-LAB: la relación y un año después de la baja), y la fecha se fija cuando termina la relación.
- **Sin evento de integración ni entrada de auditoría.** La nota no cambia el marcaje, su vista, su estado ni el estado del trabajador, y ningún cálculo la lee. Es un hecho del trabajador en su cadena, como el marcaje.
- **El texto no va a logs, telemetría, eventos ni a la cadena** (05 §13.3, D12). Solo va su compromiso.
- **Sin el candado del trabajador.** La nota no lee ni mueve la secuencia de RN-022. La cabeza de la cadena ya ordena las entradas (05 §5.5).
- **MINOR de #161: las cabeceras de la cuota son una decisión propia.** §11 y `RateLimitResponse` decían "como dice 07 §1.7", pero 07 §1.7 no dice si van solo en el 429. Ahora es un `SUPUESTO:` propio.

### Trazabilidad (parte 6h-1)

| Requisito | Código | Prueba |
|---|---|---|
| D30 (07 §3 `POST /punches/{punchId}/annotations`) | `AnnotatePunchHandler`, `PunchNote`, `PunchAnnotation` | `PunchAnnotationTests.D30_the_worker_adds_a_note_…` (integración):<br>- 201 con la nota, y la misma llave devuelve la misma nota;<br>- la nota con su sal y su compromiso, y la anotación con el mismo compromiso;<br>- la entrada `PunchAnnotationAdded` sin el texto, y la cadena verifica;<br>- el marcaje, su vista y los eventos no cambian;<br>- la aplicación no actualiza ni borra las dos tablas;<br>- el administrador lee las dos notas en orden. |
| D30 (quién escribe y quién lee) | `AnnotatePunchHandler`, `ListPunchAnnotationsHandler` | `PunchAnnotationTests.Only_the_worker_of_the_punch_…`:<br>- un texto vacío o demasiado largo da 400;<br>- otro trabajador, un id que no es marcaje o el administrador sin expediente reciben 404 sin guardar nada;<br>- RH del centro lee, RH de otro centro recibe 404 y el trabajador 403.<br>`Tst050Tests`: la matriz de roles y el aislamiento entre tenants. |
| 05 §5.3, ADR-004 (compromiso) y 06 §5.3 (`PunchAnnotationAdded`) | `PunchNotes`, `PunchLedger` | `PunchAnnotationTests` (unitarias):<br>- el HMAC calculado aparte;<br>- el cuerpo igual al del vector dorado;<br>- la forma del texto. |
| 06 §5.1 (clases de tabla) | `db/security/table-classes.json` | `RlsCoverageTests` y la compuerta del DbMigrator: toda tabla nueva queda bajo RLS y clasificada. |

No registra requisitos nuevos en los gates.

## 13. El comentario al marcar (parte 6h-2)

RF-MAR-001: el marcaje lleva un comentario opcional de hasta 280 caracteres (07 `PunchEnvelope.comment`). Como la nota de 6h-1, su texto vive aparte en `time.PunchNote`, que la retención puede suprimir. El marcaje guarda solo el compromiso con sal en `CommentCommitment`, y la entrada `PunchRecorded` lo lleva como `commentCommitment`.

| Qué | Dónde | Cómo |
|---|---|---|
| El sobre | `PunchEnvelope`, `RecordPunchValidator` | El sobre web acepta `comment`, que antes respondía 400 por ser un miembro desconocido. Un comentario nulo o ausente es un marcaje sin comentario. Se rechaza con 400 en `envelope.comment` un comentario en blanco, uno de más de 280 unidades UTF-16 y uno con un sustituto suelto. |
| La idempotencia | `PunchLedger.WebEnvelope` | El comentario entra al JCS del sobre tal como se escribió, así que forma parte de `EnvelopeSha256` (RN-023). El mismo sobre con el mismo comentario responde el original; otro comentario, o ninguno, con la misma llave es `ClientPunchIdConflict`. Un sobre sin comentario conserva el hash que tenía antes. |
| La nota | `PunchNotes.New`, `RecordPunchHandler` | Una `PunchNote` de tipo `PunchComment` sobre el marcaje, de la persona que marcó, a la hora de la recepción. Guarda el texto, una sal de 32 bytes y `HMAC-SHA256(sal, UTF-8(texto))` (ADR-004), en la misma transacción que el marcaje y su entrada. `PunchNotes` pasa a su propio archivo y lo comparten las dos partes. |
| La columna | `Punch.CommentCommitment`, migración `PunchCommentCommitment` | `binary(32)` nula (06 ENT-Punch). `CK_Punch_CommentCommitment` solo la admite en un marcaje canónico, cuya entrada lleva el compromiso. Solo *expand*: una columna nula y un CHECK que las filas existentes cumplen. |
| La cadena | `PunchLedger.PunchRecordedBody` | `commentCommitment` en base64url sin relleno (05 §5.3), como `locationCommitment` en los vectores dorados; `null` sin comentario. Nunca el texto. |

### Decisiones y `SUPUESTO:` (parte 6h-2)

- `SUPUESTO:` **Un comentario en blanco se rechaza en lugar de guardarse.** 07 no fija `minLength`. Pero una nota guarda un texto (06), y un cliente sin comentario lo omite o manda `null`.
- `SUPUESTO:` **Los 280 son unidades UTF-16**, como los 1,000 de la nota del trabajador, y así los cuentan .NET, el navegador y el cliente generado. `maxLength` de JSON Schema cuenta puntos de código, de modo que un comentario con emojis fuera del plano básico llega antes al límite. Va a los cambios a docs propuestos.
- **El hash del sobre cubre el comentario**, como dice 06 (`PREGUNTA ABIERTA` Q14, opción A por defecto). El hash queda en el marcaje y en la cadena después de que la retención suprima la nota.
- `SUPUESTO:` **Un intento y un envío rechazado no guardan el comentario.** 06 ENT-PunchAttempt y ENT-RejectedSubmission no tienen su compromiso, y `PunchAttemptRecorded` tiene seis campos sin él. Lo que conservan es el hash del sobre, que sí lo cubre, así que un reenvío del mismo sobre responde el mismo intento.
- **Ninguna respuesta devuelve el comentario.** 07 no tiene un campo para leerlo en `PunchSummary`, `PunchDetail` ni `PunchReceipt`. Se leerá con el detalle del día, cuando llegue.
- **`RetainUntilUtc` queda vacío**, como en la nota del trabajador: sigue al marcaje (R-LAB).
- **El texto no va a logs, telemetría, eventos ni a la cadena** (05 §13.3, D12). La prueba lo busca en la entrada, en los eventos y en la respuesta.
- **La página web de marcaje todavía no ofrece el campo.** Este PR deja lista la API y el cliente generado.

### Trazabilidad (parte 6h-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-001 (comentario opcional ≤ 280) | `RecordPunchValidator`, `RecordPunchHandler`, `PunchNotes` | `PunchCommentTests.RF_MAR_001_the_comment_of_a_punch_is_kept_apart_…` (integración):<br>- 201 sin repetir el comentario;<br>- la nota `PunchComment` con el texto, su sal y su compromiso, de la persona que marcó;<br>- `CommentCommitment` igual al compromiso, y `EnvelopeSha256` que cubre el comentario;<br>- la entrada con `commentCommitment` en base64url y sin el texto, y la cadena verifica;<br>- los eventos no lo mencionan;<br>- un marcaje sin comentario no tiene compromiso ni nota.<br>`PunchCommentTests.A_comment_that_does_not_fit_…`: en blanco, 281 caracteres o 281 unidades UTF-16 dan 400 sin guardar nada; 280 unidades caben; un intento no guarda el comentario.<br>`PunchCommentTests` (unitarias): la forma del comentario. |
| RN-023 (el comentario es parte del sobre) | `PunchLedger.WebEnvelope` | `PunchCommentTests` (integración): el reenvío responde el original sin una segunda nota; otro comentario, o ninguno, con la misma llave da `ClientPunchIdConflict`.<br>`PunchCommentTests` (unitarias): el comentario entra al JCS tal como se escribió, y un sobre sin comentario no cambia. |
| 06 §5.3 `commentCommitment`, 05 §5.3 | `PunchLedger.PunchRecordedBody` | `PunchCommentTests.The_body_of_PunchRecorded_carries_…` (unitaria): base64url sin relleno. |
| 06 ENT-Punch `CommentCommitment` | `Punch`, `TimeTrackingDbContext`, migración | `PunchSchemaTests`: una fila provisional con el compromiso da 547, y una canónica lo admite. |

No registra requisitos nuevos en los gates.

## 14. Los cambios de estado de un marcaje (parte 6i-1)

RN-180: después de la recepción, el estado de un marcaje solo cambia por un evento *append-only* con su actor, su hora confiable y su motivo (03 §10). La recepción misma no es un cambio: da el estado inicial (RN-144), que el marcaje conserva. Esta parte deja la tabla de 06 ENT-PunchStatusChange, la máquina de RN-180 y el cuerpo de la entrada `PunchStatusChanged`. Nada de este bloque cambia todavía un estado (§ Decisiones).

| Qué | Dónde | Cómo |
|---|---|---|
| La máquina | `Domain/PunchStatusMachine.cs` | Pura. Las seis transiciones de RN-180: `UnderReview` → `Valid` por `ReviewValidated` o `AutoRevalidated`; `UnderReview` o `Valid` → `Invalidated` por `InvalidatedByCorrection`; `Valid` → `UnderReview` por `ReviewReopened` o `AsyncSignalEscalation`. `Invalidated` es terminal. Dice también quién hace cada cambio (una persona o el sistema), cuáles no puede hacer el propio trabajador (RN-170), cuál lleva nota (reabrir) y cuáles su referencia (la aprobación de una revalidación, la corrección de una invalidación). |
| La tabla | `PunchStatusChange`, `TimeTrackingDbContext`, migración `PunchStatusChanges` | Las columnas de 06 con el bloque `[E]`. Agrupada por `(TenantId, PunchId, RecordedAtUtc, Id)`, que es la historia de un marcaje y cubre el IX `(TenantId, PunchId)` de 06. Llaves foráneas al marcaje y a la nota; una nota es el texto de un solo cambio. *Append-only* en `table-classes.json` (06 §5.1). Solo *expand*: una tabla nueva. |
| Los CHECK | `PunchStatusChangeVocabulary` | Se escriben desde la máquina, así que la tabla y el dominio guardan la misma RN-180: solo sus transiciones, cada motivo con su tipo de actor (`User` o `System`), la referencia y la nota que necesita, y `LedgerSeq ≥ 1`. Que la persona no sea el trabajador del marcaje solo lo revisa el dominio (06: "validación en dominio"). |
| La cadena | `PunchLedger.PunchStatusChangedBody` | Los seis campos de 06 §5.3: `punchId`, `from`, `to`, `reason`, `referenceId` (o `null`) y `noteCommitment` en base64url sin relleno (o `null`). Nunca el texto de la nota. |

### Decisiones y `SUPUESTO:` (parte 6i-1)

- `SUPUESTO:` **Quien escribe los cambios llega con sus bloques** (Q7). En BLK-F1-006 nada cambia el estado de un marcaje: validar y reabrir son de BLK-F1-018 (`/punches/{punchId}/validate`, `/punch-reviews`), la revalidación sigue a RN-145, la invalidación a las correcciones de BLK-F1-019, y la escalada a los detectores asíncronos de BLK-F1-018. BLK-F1-018 también lista `ENT-PunchStatusChange` y RN-180. Esta parte fija lo que todos ellos comparten: la tabla, la máquina y la forma canónica de la entrada, que es parte de `jornada-ledger/v1`.
- `SUPUESTO:` **`AsyncSignalEscalation` va de `Valid` a `UnderReview`.** RN-180 no tiene su fila, pero 05 §7.1 paso 9 dice que una señal asíncrona que cambia el estado emite `PunchStatusChanged`, y el único estado que una señal puede cambiar es el válido (RN-144). Una señal sobre un marcaje que ya está en revisión no cambia el estado, así que no deja un cambio.
- `SUPUESTO:` **Cada motivo tiene su tipo de actor**: una persona valida, reabre o cierra la corrección que invalida (`User`), y el sistema revalida o escala (`System`). RN-180 da la columna "Actor", y la tabla la guarda con un CHECK.
- `SUPUESTO:` **Validar no exige nota.** 07 dice "con comentario" en `/punches/{punchId}/validate`, pero RN-180 solo pide motivo al reabrir. La nota es opcional al validar y obligatoria al reabrir.
- **La vista guarda el motivo del cambio cuando el estado no es "en revisión".** `PunchView.StatusReasonCode` guarda la categoría que ve el trabajador mientras el marcaje está en revisión (6f-1). Ese mismo campo guardará el motivo de 06 cuando el marcaje quede válido o invalidado. Lo escribe quien cambie el estado, con su bloque.
- **Dos cambios simultáneos sobre el mismo marcaje quedan para quien los escriba** (riesgo que señaló la revisión de #164). La tabla valida cada fila por separado y no impide dos filas con el mismo `FromStatus` para un marcaje. Hoy nadie escribe cambios (Q7). BLK-F1-018 y BLK-F1-019 deben serializarlos, por ejemplo con el bloqueo por trabajador que ya serializa su cadena, y leer el estado vigente dentro de ese bloqueo antes de pedirle a la máquina la transición.
- **El vector dorado del verificador usa el motivo `ReviewedByManager`**, que no es de 06. El verificador no lee el cuerpo, así que la cadena verifica igual. El vector no se cambia, porque sus hashes son parte de la prueba de BLK-F1-003; la tabla rechaza ese motivo (`PunchStatusChangeSchemaTests`).

### Trazabilidad (parte 6i-1)

| Requisito | Código | Prueba |
|---|---|---|
| RN-180 (máquina de `Punch`) | `PunchStatusMachine` | `PunchStatusMachineTests` (unitarias): los 15 pares de estado y motivo, sin transición que deje el estado igual ni que salga de `Invalidated`; quién hace cada cambio, cuál lleva nota y cuál referencia. |
| RN-170 (el revisor no es el trabajador) | `PunchStatusMachine.ByReviewer` | `PunchStatusMachineTests.RN_180_and_RN_170_…` (unitaria). |
| 06 ENT-PunchStatusChange, RN-180 en la tabla | `PunchStatusChange`, `PunchStatusChangeVocabulary`, migración | `PunchStatusChangeSchemaTests.RN_180_the_table_takes_each_transition_…` (integración): las seis transiciones entran; cualquier otro cambio, un actor equivocado, la falta de referencia o de nota, un marcaje o una nota que no existen dan 547; una nota es de un solo cambio.<br>`PunchStatusMachineTests.The_check_constraints_…` (unitaria): los CHECK salen de la máquina. |
| TST-046 sobre la tabla nueva, SEC-005 | `table-classes.json` | `PunchStatusChangeSchemaTests.SEC_005_a_change_of_status_is_append_only_…` (integración): los roles de la aplicación insertan y no actualizan ni borran (229); el disparador detiene al dueño (51000). |
| SEC-002 (aislamiento) | RLS del migrador | `TenantIsolationTests`: la tabla está en la lista, con filas de los dos tenants. |
| 06 §5.3 `PunchStatusChanged` | `PunchLedger.PunchStatusChangedBody` | `PunchStatusMachineTests.The_body_of_PunchStatusChanged_…` (unitaria): los seis campos, el compromiso en base64url y una nota siempre con su compromiso. |

No registra requisitos nuevos en los gates.

## 15. El cierre del bloque (parte 6i-2)

Esta parte completa lo que la web y las pruebas le debían a los requisitos del bloque, y los registra en los gates. No agrega tablas, migraciones ni endpoints: `GET /me/punch-context` gana un campo.

| Qué | Dónde | Cómo |
|---|---|---|
| La ventana de RN-023 en la web | `MyPunchContext.DuplicateWindowSeconds`, `GetMyPunchContext`, `PunchPanel` | `GET /me/punch-context` lleva `duplicateWindowSeconds`, el valor vigente de `P.Attendance.duplicate_window_seconds` del trabajador en su día (6b). Es `null` sin relación laboral vigente. El panel no envía otro marcaje del mismo tipo dentro de esa ventana después de uno aceptado, y dice cuándo quedó el anterior (RF-MAR-005 CA2). Con `0`, la política la apagó y el panel no detiene nada. |
| "En revisión" en la web | `PunchPanel`, `es-MX` `page.punch` | Un marcaje que la API responde `UnderReview` ya no dice "Listo". Dice "Registrado — en revisión", el motivo por su categoría (`statusReasonCategory`, RN-143) en palabras sencillas y que cuenta para la jornada mientras se revisa, sin que la persona tenga que hacer nada (09 UX-012, D18). |
| Pruebas por CA | `PunchPipelineTests`, `StructureEndpointsTests.PunchChannel`, `PunchEndpointsTests`, `PunchReadTests.Edit`, `PunchPanel.test.tsx` | Cada CA de los requisitos que se registran tiene una prueba con su nombre (TST-090). Ver la tabla de trazabilidad. |
| Los gates | `tools/gates/implemented-rf.txt`, `implemented-sec.txt` | RF-MAR-001 y RF-MAR-005 en el de RF, y SEC-011 en el de SEC, con `BLK-F1-006`. RF-MAR-017 queda fuera hasta BLK-F1-015 (ver las decisiones). |
| `x-rf` y comentarios | `PunchEndpoints`, `TimeTrackingModule`, `TimeTrackingSchemaMigration`, `PunchEndpointsTests`, `OperationFixtures` | Los `x-rf` de los endpoints del marcaje nombran los RF que cubren, como el catálogo de 07 §3: el detalle también `RF-MAR-012` y el historial propio `RF-MAR-013` (MINOR de #165), y los comentarios que todavía describían el esqueleto caminante (BLK-F0-012) describen el marcaje en línea. |
| El contrato | `openapi/v1.json`, `packages/api-client` | Regenerados (`MyPunchContext.duplicateWindowSeconds`). |
| El MINOR de #163 | `PunchCommentTests` | Un sustituto suelto escapado en el JSON (`"\uD83D"`), como lo manda un cliente. System.Text.Json lo rechaza al leer el cuerpo, antes del validador: 400 `ValidationFailed`, nunca 500, sin el texto y sin guardar nada. |

### Decisiones y `SUPUESTO:` (parte 6i-2)

- `SUPUESTO:` **Los textos de cada categoría.** 09 no da el texto de cada motivo de UX-012 "En revisión". La web usa uno por categoría de 07 `StatusReasonCategory`, sin nombrar la señal ni la heurística (RN-143). Por ejemplo, "No pudimos confirmar dónde estabas." para `LocationNotVerified` y "RH lo revisará." para `ManualReview`.
- **Los 60 s quedan como respaldo.** Si el contexto todavía no responde o falla, el panel usa los 60 s de 03 §12.3. El servidor guarda el marcaje de todos modos (RN-023, P-4), así que el respaldo solo cambia lo que la web deja enviar.
- **No se mide la latencia de 2 s de RF-MAR-001 CA1** en la prueba. Una prueba de integración con Testcontainers no es una medida de rendimiento. La prueba cubre el resto del CA: el marcaje queda encadenado, abre la jornada y su comprobante responde. El p95 del CA se mide con las pruebas de carga con k6 (05 §20, 11 §1.3).
- `SUPUESTO:` **El micro-benchmark informativo de 10 BLK-F1-006 ("p95 ≤ 500 ms en micro-benchmark con Testcontainers") lo mide BLK-F1-007 parte 7c** (MINOR de #165). Esa parte cambia la ruta caliente de `POST /punches` (el método `WebIp`, `time.PunchNetwork` y `ipCheck` en la entrada), así que medirlo antes daría un número que 7c invalida. Es informativo: no rompe la suite ni bloquea el cierre.
- **La parte del dispositivo de RF-MAR-005 CA1** (el mismo `ClientPunchId` desde otro dispositivo) llega con la app (BLK-F1-011) y con TST-095 en BLK-F1-013. La web no tiene dispositivo, así que la prueba compara el trabajador y el sobre.
- **RF-MAR-017 CA2 se prueba con el verificador interno.** El dueño de la base apaga los disparadores *append-only*, altera la hora de un marcaje y la de su entrada, y los vuelve a encender. `ChainVerifier.Verify` rompe la cadena del trabajador en esa entrada (`EntryHashMismatch`), y el marcaje de esa entrada es el alterado. Comparar cada fila con su entrada sin alterar la entrada (TST-041) llega con `VerifyIntegrityJob` en BLK-F1-015.
- **RF-MAR-017 no se registra en el gate** (MAJOR de #165). Su CA2 dice "un marcaje alterado directamente en la base de datos": alterar solo la fila de `time.Punch` no rompe la cadena, y hoy nada lo detecta hasta `VerifyIntegrityJob`. 10 §3.2 pide a este bloque solo el CA1. BLK-F1-015 registra RF-MAR-017 con la prueba de la fila alterada sola. Las dos pruebas de hoy se quedan: el CA1 completo y la parte del CA2 que la cadena ya detecta.
- **SEC-011 se prueba con un reloj dos horas adelantado.** La hora oficial es la del servidor, que queda en el comprobante. La hora del dispositivo se guarda tal como llegó, con su desfase de 7,200 s, y el desfase es una señal `Info` que no cambia el estado en línea (RN-008).
- **"Agregar comentario" en UX-012 y la tarjeta completa del comprobante en la web** llegan con BLK-F1-007, junto con las pantallas del marcaje. Este bloque deja la API (6h-1, 6h-2) y el cliente generado.
- **No se registran** RF-MAR-002, RF-MAR-003 y RF-MAR-004 (la app y el offline), RF-MAR-012 (su CA2 necesita los cambios de estado y las notificaciones de BLK-F1-018) ni RF-MAR-013 (sus CA necesitan las correcciones y el historial offline de la app).
- **Un sustituto suelto escapado no llega al validador** (MINOR de #163). System.Text.Json no puede leerlo como texto y rechaza el cuerpo, igual que un JSON mal formado o un miembro desconocido. La respuesta es el 400 genérico, sin `errors`, porque el marco no da el campo. Que todos los cuerpos ilegibles nombren su campo sería un cambio de toda la API (07 §1.3), no de este bloque. El validador sigue rechazando un sustituto suelto que le llegue en un texto.
- **El esquema sigue en *expand*.** Las filas provisionales del esqueleto y las columnas nulas de `time.Punch` quedan hasta la fase *contract*, que espera la respuesta de Q1.

### Trazabilidad (parte 6i-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-001 CA1 (marcaje válido) | `RecordPunchHandler`, `GetPunchReceiptQuery` | `PunchPipelineTests.RF_MAR_001_CA1_a_valid_web_entry_is_chained_opens_the_workday_and_answers_its_receipt_…` (integración): la fila canónica, la entrada, `jornada-verify` en verde, la jornada abierta, y el comprobante con su folio, su hora, el método `Web`, el estado `Valid` y su huella. |
| RF-MAR-001 CA2 (verificación fallida) | `RecordPunchHandler`, `ReviewCategory`, `PunchPanel` | `StructureEndpointsPunchChannelTests.RF_MAR_001_CA2_a_web_punch_whose_verification_fails_is_recorded_under_review_…` (integración): una regla que exige `WebIp` sin evaluador da 201 `UnderReview` con `LocationNotVerified`, el resultado `Fail` con el método `Indeterminate`, y RH lo encuentra en `GET /punches?status=UnderReview`.<br>`PunchPanel.test.tsx` `RF_MAR_001_CA2_a_punch_recorded_under_review_says_so_…`: "Registrado — en revisión", el motivo y que cuenta mientras se revisa. |
| RF-MAR-001 CA3 (intento) | 6e | `PunchAttemptTests.RF_MAR_001_CA3_…` (de 6e). |
| RF-MAR-005 CA1 (reenvío idempotente) | `RecordPunchHandler` | `PunchEndpointsTests.RF_MAR_005_CA1_the_same_key_and_envelope_answer_the_original_punch_with_its_folio_…` (integración): el reenvío responde el mismo marcaje con su folio, y cualquier diferencia da 409 sin el folio ni otro dato del original. |
| RF-MAR-005 CA2 (casi duplicado en la web) | `GetMyPunchContext`, `PunchPanel` | `PunchPanel.test.tsx` `RF_MAR_005_CA2_a_punch_of_the_same_type_within_the_window_…` y la tabla `takes the window of RN-023 of the person from the context`: una ventana más corta que ya pasó, una que no ha pasado y una apagada.<br>`StructureEndpointsTests.PunchPolicies` (integración): el contexto da la ventana de la política del trabajador; `StructureEndpointsTests.PunchContext`: `null` sin relación vigente. |
| RF-MAR-017 CA1 | 6f-4 | `PunchReadTests.RF_MAR_017_CA1_…` (de 6f-4, con el nombre de 6i-2). |
| RF-MAR-017 CA2 (alteración en la base; parcial, sin registrar) | `ChainVerifier` (BLK-F1-003) | `PunchPipelineTests.RF_MAR_017_CA2_a_punch_altered_in_the_database_breaks_the_chain_…` (integración): cuatro marcajes; la cadena se rompe en la entrada 2 con `EntryHashMismatch`, con un solo quiebre, y el marcaje de esa entrada es el alterado. |
| RF-MAR-001 (sustituto suelto en el JSON), MINOR de #163 | System.Text.Json al enlazar el cuerpo, `ProblemDetailsNormalizer` | `PunchCommentTests.A_comment_that_does_not_fit_…` (integración): 400 `ValidationFailed` sin el texto, y sin marcaje, nota ni entrada. |
| SEC-011, RN-008 (en línea) | `RecordPunchHandler`, `SyncDetectors.ClockSkewExceeded` | `PunchPipelineTests.SEC_011_RN_008_a_clock_two_hours_ahead_is_kept_…` (integración): la hora oficial es la del servidor y la del comprobante, la del dispositivo se guarda exacta con su desfase de 7,200 s, y la señal es `Info` con el marcaje `Valid`. |

Registra en los gates RF-MAR-001 y RF-MAR-005 (TST-090) y SEC-011 (TST-093). RF-MAR-017 queda para BLK-F1-015.

## Preguntas abiertas

- `PREGUNTA ABIERTA` **Q1 (decisión del dueño, para 6c): cómo reemplazar la tabla provisional `time.Punch`.** 6c tomó la opción A por defecto.
  - **A (por defecto si no hay respuesta):** expandirla en su lugar. Las columnas nuevas son nulables, con un CHECK que exige "todo canónico o todo provisional", y el gate de expand/contract no se toca.
  - **B:** borrarla y crearla de nuevo, con una dispensa del gate. Es más limpia, y en `dev` no hay datos reales.
- Q2 a Q11 se resuelven en la parte que las usa, con `SUPUESTO:` si 03, 06 y 07 no alcanzan.
  - Q2: la ventana de 60 s; el servidor guarda los dos marcajes (RN-023, P-4). Resuelta en 6i-2: la web toma la ventana de la política de la persona, y los 60 s solo valen mientras el contexto no responde (§15).
  - Q3: `ChannelNotAllowed` como `PunchAttempt`. Resuelta en 6e: sí, como dicen 06 y 07 (`SUPUESTO:`).
  - Q4: `RejectedSubmission` ahora (TST-094) o con BLK-F1-013. Resuelta en 6e: ahora, con lo que llena la web.
  - Q5: el ejemplo de folio de 02 frente al formato de 06.
  - Q6: `EmployeePunchState` como estado mutable. Resuelta en 6c: suprimible, con `appUpdateColumns` y `WorkState` (`SUPUESTO:`).
  - Q7: `PunchStatusChange` ahora o con BLK-F1-018. Resuelta en 6i-1: la tabla, la máquina y el cuerpo de la entrada ahora; quien escribe los cambios llega con BLK-F1-018 y BLK-F1-019 (`SUPUESTO:`, §14).
  - Q8: la razón social de un intento sin relación laboral. Resuelta en 6e: la de la relación más cercana (`SUPUESTO:`, §5).
  - Q9: la salida sin entrada, resuelta en 6a.
  - Q10: la tabla `RiskSignal` con BLK-F1-018.
  - Q11: el canal `App` con BLK-F1-011.
- `PREGUNTA ABIERTA` **Q13 (para el dueño, desde 6f-2): el trabajador y el detalle de su marcaje.** 07 §3 da `GET /punches/{punchId}` a "EMP (propio)", pero la matriz (07 §2.3) no le da `Punch.View` al trabajador. 6f-2 sigue la matriz: el trabajador recibe 403 y lee su historial y su comprobante.
  - **A (por defecto si no hay respuesta):** seguir la matriz. Las categorías de sus marcajes en revisión ya están en el historial (`statusReasonCategory`), y el detalle es para quien revisa.
  - **B:** darle `Punch.View` con alcance `S` en la matriz (nueva versión de la matriz y de su transcripción). Vería las señales con su categoría, sin código.
- Q12 (para el dueño, desde 6d), **resuelta el 8-dic-2026 con ADR-IMP-008: los eventos sin consumidor.** `PunchRecordedV1` y `WorkdayInputsChangedV1` no tienen consumidor hasta BLK-F1-017. Con un Worker en marcha, cada marcaje deja dos mensajes que pasan a *poison* con su alerta. `PolicyChangedV1` y `ScheduleAssignmentChangedV1` ya están igual.
  - **A (por defecto si no hay respuesta):** publicarlos ya. Los mensajes esperan en el outbox, y se vuelven a despachar cuando llegue el consumidor.
  - **B:** no publicarlos hasta que exista su consumidor. Cada bloque consumidor tendría que recalcular desde los datos.
  - **Respuesta (ADR-IMP-008):** ni A ni B. Los eventos se publican ya y el módulo productor los declara sin consumidor (`AddIntegrationEventWithoutConsumer<T>`). El *worker* los marca como procesados, sin reintentos ni alerta, hasta que llegue su consumidor; lo publicado antes no se vuelve a entregar. Una prueba de la composición del *worker* exige consumidor o declaración para todo evento publicado.

- `PREGUNTA ABIERTA` **Q14 (para el dueño, desde 6h-2): el hash del sobre y el comentario suprimible.** `EnvelopeSha256` es el SHA-256 del JCS del sobre (06 ENT-Punch), y el sobre trae el comentario (05 §6.2). El hash se conserva en el marcaje y en la entrada `PunchRecorded`, que no se borran, junto con el resto del sobre. Cuando la retención suprima la nota, un comentario corto y común se podría confirmar contra ese hash probando un diccionario. Lo mismo pasará con las coordenadas del sobre de la app (BLK-F1-011).
  - **A (por defecto si no hay respuesta):** seguir 06 tal como está, como hace 6h-2. El hash cubre el sobre completo, el reenvío se compara igual en todos los canales y la firma de la app cubre los mismos bytes.
  - **B:** calcular el hash sobre el sobre con el compromiso en lugar del valor suprimible. Así no queda nada adivinable, pero la sal de cada envío es distinta, y el reenvío tendría que compararse con el texto mientras exista. Cambia 06 y RN-023.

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
- 03 RN-005: decir que el fin programado solo acota la jornada abierta cuando la entrada llega antes que él más la gracia. Una entrada posterior solo la acota el máximo (MINOR de #154, 6e).
- 02 §… (RN-143/RN-144, "un canal no permitido no ofrece el botón (no hay intento, RN-141)"): alinearlo con 06 ENT-PunchAttempt y 07 §4, que guardan `ChannelNotAllowed` como intento cuando un cliente envía de todos modos (6e).
- 06 §5.1: agregar `time.RejectedSubmission` como append-only con borrado por retención (R-IP) (6e).
- 06 ENT-RejectedSubmission: decir que, en la web, `ClaimedEmployeeId` es el trabajador de la persona autenticada (nunca el del original), y con qué sal se calcula `SourceIpHash` (6e).
- 05 §5.4 y 06 ENT-LedgerEntry `EmployerId`: decir qué razón social lleva la entrada de un intento sin relación laboral vigente: la de la relación más cercana (Q8, 6e).
- 07 §4 `PunchNotRecordedProblem`: decir qué responde a una persona sin expediente, que no tiene cadena donde guardar el intento. Hoy: `InactiveEmployment` sin `attemptId` (6e).
- 06 §3.6.1: agregar la categoría de cada señal (07 `StatusReasonCategory`), y la de cada método de 06 ENT-VerificationRule, como las fija `ReviewCategory` (6f-1).
- 06 ENT-PunchView `StatusReasonCode`: decir sus valores. Para el estado inicial, la categoría de 07; para un cambio de estado, el motivo de `PunchStatusChange` (6f-1).
- 07 `PunchSummary`: decir que `municipality` queda vacío sin un método de ubicación (la web), y que `evidenceUpload` de la web es `selfieRequired: false` (6f-1).
- 07 §3 `GET /punches/{punchId}/receipt`: alinear "EMP (propio), HR" con la matriz (`S` para todos), o darle a RH alcance `O` en `Punch.ViewReceipt` (6f-2).
- 07 §4 `PunchReceipt`: el ejemplo trae `verificationCode`, que el esquema no tiene, y el método "Geofence + foto" mezcla inglés y español. Fijar el catálogo de textos del método (6f-2).
- 06 ENT-RiskSignal: mientras no exista, decir que las señales de un marcaje en línea se leen de su entrada `PunchRecorded` con la severidad del catálogo (6f-2).
- 07 fragmento OpenAPI: agregar `GET /api/v1/punches` (`Punches_List`, `x-permission: Punch.View`) con sus parámetros, `PunchPage`, 400 y 404 (6f-3).
- 07 §3 `GET /punches` y `GET /punches/{punchId}`: alinear la lista de roles (jefes, RH, administradores y auditores) con la matriz de 07 §2.3, que también da `Punch.View` a nómina (`O`) y a soporte (`R`) (6f-3, MINOR de #158).
- 07 §3 `GET /punches`: decir que `from` y `to` son fechas de jornada en la zona de referencia de cada marcaje, que `status` se repite para varios estados y que un centro fuera del alcance responde una página vacía (6f-3).
- 07 §1.3 `PunchEditNotAllowed`: decir que lleva `Allow: GET`, que responde igual exista o no el marcaje, y que la bitácora guarda el método en `ScopeJson` sin el cuerpo (6f-4).
- 06 ENT-AuditEntry `PunchEditAttempted`: decir qué hace con un intento de una sesión sin tenant (la plataforma), que hoy no tiene bitácora propia (6f-4).
- 07 §3 `GET /time`: decir de qué nivel salen `maxClockSkewSeconds` y `offlineMaxWindowHours`: los del trabajador con relación vigente y, para cualquier otra persona, los del tenant en la fecha de la zona de referencia (6g-1).
- 07 §2.3, fila API-System: decir que el kiosco recibe `time` con sus credenciales de cliente, y hasta entonces queda fuera de `x-roles` (6g-1).
- 07 §1.7 y el fragmento de `GET /time`: decir qué política limita `/time`, que hoy declara un `429` sin `x-rate-limit-policy` (6g-2).
- 07 §1.7: fijar la versión del borrador IETF de `RateLimit-Policy` y `RateLimit`, y decir que van solo en el 429 (6g-2).
- 07 §1.7 `punch-online`: decir que la partición del usuario es por tenant y que un reenvío idempotente también cuenta (6g-2).
- 07 §2.3: agregar a la matriz la nota del trabajador (D30), o decir que la escribe quien tiene `Punch.Record`, solo sobre sus marcajes, y que la lee quien tiene `Punch.View` (6h-1).
- 07 §3 y el fragmento OpenAPI: agregar `PunchAnnotations_Create` y `PunchAnnotations_List`, con el cuerpo `{ text }`, la respuesta `{ annotationId, punchId, text, recordedAt }` y la lista `{ items }` (6h-1).
- 05 §5.3: decir que el compromiso de una nota es `HMAC-SHA256(sal, UTF-8(texto))` sobre el texto sin normalizar, y que el texto cuenta en unidades UTF-16 como `nvc(1000)` (6h-1).
- 07 §3 `POST /punches/{punchId}/annotations`: decir si hay un límite de notas por marcaje, o que lo acota la cuota `tenant-write` (6h-1).
- 07 `PunchEnvelope.comment`: decir que un comentario en blanco no es válido (`minLength: 1` y no solo espacios), y si los 280 cuentan unidades UTF-16 o puntos de código (6h-2).
- 05 §5.3 y 06 ENT-Punch `EnvelopeSha256`: según lo que decida Q14, decir si el hash del sobre cubre los valores suprimibles (el comentario y, con la app, las coordenadas) o sus compromisos (6h-2).
- 07 y D18: decir qué pasa con un sobre firmado (offline, BLK-F1-011) cuyo comentario no es válido. El marcaje no debe perderse, y el sobre firmado no se puede corregir (6h-2).
- 06 ENT-PunchAttempt: decir si un intento conserva el comentario de su sobre (hoy no tiene su compromiso) (6h-2).
- 03 RN-180: agregar la fila de `AsyncSignalEscalation` (`Valid` → `UnderReview`, del sistema, 05 §7.1 paso 9) y decir quién es el actor de cada motivo (6i-1).
- 06 ENT-PunchStatusChange: decir que la nota es de tipo `ReviewComment`, que reabrir la exige y validar no (07 dice "con comentario"), y qué referencia lleva cada motivo (6i-1).
- 07 §3 `GET /me/punch-context` y el fragmento OpenAPI: agregar `duplicateWindowSeconds`, la ventana de RN-023 del trabajador (o `null` sin relación vigente), para que la web no envíe un casi duplicado (RF-MAR-005 CA2) (6i-2).
- 09 UX-012 "En revisión": fijar el texto de cada categoría de 07 `StatusReasonCategory` (6i-2).
- 02 RF-MAR-001 CA1: decir cómo se mide el "≤ 2 s" (el p95 de las pruebas de carga de 05 §20, no una prueba funcional) (6i-2).
- 07 §1.3: decir que un cuerpo que no se puede leer (JSON mal formado, un miembro desconocido o un sustituto suelto escapado) responde 400 `ValidationFailed` sin `errors`, o fijar que nombre el campo (6i-2, MINOR de #163).

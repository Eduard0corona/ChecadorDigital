# BLK-F1-006 — Marcaje en línea: API núcleo

> **Estado (4-dic-2026):** en curso. La parte 6a está fusionada (#151); la 6b (este PR) está lista.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-005. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-005.
>
> El bloque (10 BLK-F1-006) se entrega en partes, cada una en su PR. Reemplaza el marcaje provisional de BLK-F0-012 (`time.Punch` en línea, sin verificación ni cadena).
>
> 1. **6a** (#151; §1): el núcleo puro, sin tablas ni endpoints. Incluye el orden de RN-021, la secuencia de RN-022, el catálogo de señales de 06 §3.6.1 con el puntaje de RN-143, los detectores síncronos de un marcaje en línea, la decisión de RN-144 y el folio de 06. También el proyecto `tests/Jornada.Modules.TimeTracking.Tests` y el MINOR de #150.
> 2. **6b** (este PR; §2): el contrato de Organization. `GetPunchContext` devuelve también los cuatro valores de política que usa el marcaje (`duplicate_window_seconds`, `clock_skew_threshold_seconds`, `review_min_severity`, `risk_score_threshold`) y el nombre del centro de trabajo.
> 3. **6c**: el esquema, en modo expand. `PunchAttempt`, `PunchView`, `EmployeePunchState` y `PunchNote`, y las columnas canónicas de `Punch` (folio, `LedgerSeq`, estado, regla y versión). Espera la `PREGUNTA ABIERTA` Q1.
> 4. **6d**: la tubería de 05 §7.1. El orden es: entrada `PunchRecorded` del ledger, `Punch` con su `LedgerSeq`, `PunchView`, `EmployeePunchState` y outbox (`PunchRecordedV1`, `WorkdayInputsChangedV1`). Se agregan aquí los puntos de extensión `IMethodEvaluator` e `IRiskSignalDetector`, cuando ya existe el contexto del marcaje que reciben.
> 5. **6e**: los intentos. `PunchAttempt` con `PunchAttemptRecorded` y el 409 con su id; el conflicto de `ClientPunchId` va a `RejectedSubmission`.
> 6. **6f**: las lecturas y la inmutabilidad. `GET /punches/{id}`, su comprobante, la búsqueda por folio y `/me/punches` desde `PunchView`; `PUT`, `PATCH` y `DELETE` responden 405 y quedan en la auditoría.
> 7. **6g**: `GET /time` y la partición de *rate limiting* "marcaje en línea" (07 §1.7).
> 8. **6h**: las notas de D30. `PunchNote` con el compromiso del comentario y las anotaciones.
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
- **El nombre del centro es de la empresa, no de la persona**, como la zona. Va en el comprobante (07 `WorkSiteRef`). `municipality` se decide en la tubería (6d).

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

## Preguntas abiertas

- `PREGUNTA ABIERTA` **Q1 (decisión del dueño, para 6c): cómo reemplazar la tabla provisional `time.Punch`.**
  - **A (por defecto si no hay respuesta):** expandirla en su lugar. Las columnas nuevas son nulables, con un CHECK que exige "todo canónico o todo provisional", y el gate de expand/contract no se toca.
  - **B:** borrarla y crearla de nuevo, con una dispensa del gate. Es más limpia, y en `dev` no hay datos reales.
- Q2 a Q11 se resuelven en la parte que las usa, con `SUPUESTO:` si 03, 06 y 07 no alcanzan.
  - Q2: la ventana de 60 s; el servidor guarda los dos marcajes (RN-023, P-4).
  - Q3: `ChannelNotAllowed` como `PunchAttempt`.
  - Q4: `RejectedSubmission` ahora (TST-094) o con BLK-F1-013.
  - Q5: el ejemplo de folio de 02 frente al formato de 06.
  - Q6: `EmployeePunchState` como estado mutable.
  - Q7: `PunchStatusChange` ahora o con BLK-F1-018.
  - Q8: la razón social de un intento sin relación laboral.
  - Q9: la salida sin entrada, resuelta en 6a.
  - Q10: la tabla `RiskSignal` con BLK-F1-018.
  - Q11: el canal `App` con BLK-F1-011.

## Cambios a docs propuestos (para un PR de documentación del dueño)

- 03 RN-022 y RN-023: decir que un casi duplicado queda `OutOfSequence` sea del tipo que sea. Con la tabla sola, una segunda salida es `MissingPunch(ClockIn)`.
- 03 RN-144: el `Indeterminate` de un método llega como `Fail` de la regla (RN-141); la condición puede decir solo "verificación = `Fail`".
- 03 §12.3: una clave para pedir justificación ante una señal `High` (RN-144) y, si se quiere el ajuste por tenant de RN-143, claves para las severidades y los pesos.
- 02 RF-MAR-012: el ejemplo `J-7K3P-9Q2D` frente al formato `J-XXXXX-XXXXX` de 06 ENT-Punch.
- 06 ENT-Punch `Folio`: el orden de los bytes del id que entra al SHA-256 (RFC 9562, big-endian).

# BLK-F1-013 — Sincronización offline: servidor (TimeTracking)

> **Estado (27-dic-2026):** en curso. La parte **13a** (esta nota con el plan de partes, la hora confiable pura de RN-007 y las señales de tiempo y de secuencia, §1) está en revisión, con las respuestas técnicas recomendadas a sus ocho preguntas aplicadas en el núcleo donde tocan código y **pendientes de formalizar por el dueño** (§1, «Respuestas técnicas recomendadas»). La parte **13b** (sobre v1, firma y `timeToken`, §2) está en revisión en el PR #546. La parte **13c** (composición pura de la validación y RN-144, §3) está en revisión sobre la 11a del PR #542, fusionada en su rama y todavía sin fusionar a `main`; 13d espera a 11b. Las partes de servidor no necesitan teléfonos ni cuentas. **13c acredita TST-030** (`[Trait("TST", "TST-030")]`); **nada de este bloque acredita todavía TST-056, TST-057, TST-096, RF-MAR-006 CA2, RF-MAR-007 CA1 ni SEC-011 a SEC-014**, y ninguna parte agrega nada a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.
>
> **Qué es** (10 BLK-F1-013 y §4.3): aceptar lotes de marcajes *offline* firmados sin perder ni duplicar ninguno. `POST /api/v1/sync/punches` (≤ 50, FIFO por `deviceSeq`) con verificación ECDSA sobre JCS, identidad por la vinculación del dispositivo a la hora de captura, idempotencia (RN-023), hora confiable (RN-007) como función pura y las señales `ClockSkewExceeded`, `TimeUnverifiable`, `OfflineDelayExceeded`, `SequenceGap` y `DeviceRevokedAfterCapture`. Solo se rechaza por motivos criptográficos o de identidad (`time.RejectedSubmission`); todo lo demás se registra, «en revisión» si hace falta (D18, D25).
>
> **Ya existen y este bloque los usa:** el catálogo de señales de 06 §3.6.1 en `RiskSignals` y la decisión inicial de RN-144 (`InitialStatus.Decide`), de BLK-F1-006; el detector en línea `SyncDetectors.ClockSkewExceeded` y `ClockSkewSeconds` (segundos truncados, saturados en el rango de `int`); el vocabulario de las columnas de hora de `PunchVocabulary` (`TrustedTimeSources`, `TimeEvidenceStatuses`); `GET /time` con `timeToken: null` mientras no exista la llave (BLK-F1-006, `SUPUESTO`); las políticas `ClockSkewThreshold` y `OfflineMaxWindow` de `PunchPolicies` (Organization); la canonicalización JCS de `Jornada.Verifier`.

## Desviación del plan, aprobada por el dueño (26-dic-2026, «Adelantar sin cuentas»)

10 hace depender este bloque de BLK-F1-006 y BLK-F1-010 (fusionados) y de **BLK-F1-011** (vinculación de dispositivo), cuya parte 11a está en revisión en el PR #542 (rama `claude/zen-allen-pvdzkc`) sin fusionar. El dueño autorizó el 26-dic-2026 adelantar sin cuentas el trabajo de servidor. **13a es solo código puro, sale de `main` y no depende del código de 11a**: ni de `DeviceAtCapture` ni de la ventana *offline* de la llave de software, que 13c toma de 11a (PR #542, fusionado en la rama de 13c; §3).

**Lo que sigue bloqueado:**

- **BLK-F1-011:** la tabla `time.EmployeeDevice` (11b) con `LastDeviceSeq` y `LastClockOffsetMs`, la llave pública con la que se verifica la firma, la vigencia del vínculo a la hora de captura (`DeviceAtCapture` de 11a) y los *endpoints* de vinculación (11c, 11d).
- **Llave del `timeToken` en Key Vault:** el sello HMAC `time-token-v{n}` de 07 §4.7 (BLK-F1-006 dejó `timeToken: null`). Sin ella, todo marcaje *offline* sale `TokenMissing`: estimación sin ancla, `TimeUnverifiable` y «en revisión». **[dueño]** crearla y decir cómo rota.
- **Teléfonos y cuentas:** los sobres reales firmados por la app (BLK-F1-012, BLK-F1-014), el veredicto de ADR-021 (propuesto) sobre el formato DER de la firma y los *payloads* dorados de versiones publicadas de la app (TST-060).

**Plan de partes.** Cada parte en su PR, fusionable sola y de ≤ ~1 500 líneas. Marcas: **[docs]** espera un PR de documentación (cambios a `docs/normative/v0.4/**`, que nunca van en un PR de código); **[dueño]** espera una decisión del dueño; **[espera X]** espera otro bloque, otra parte, teléfonos o cuentas.

1. **13a — nota y hora confiable pura** (§1, este PR): `TrustedTimeCalculator` (RN-007 literal, con la rama en línea), `OfflineDelayExceeded` contra una ventana recibida como argumento (RN-008, D25) y las señales de `deviceSeq`. Todo `internal` en `Domain/Time` y `Domain/Sync`, sin I/O ni reloj. **Sin bloqueo.**
2. **13b — sobre v1 y firma:** lectura y validación del `PunchEnvelope` de 07 §7 (`v` = 1, miembros, `monotonicNs` de hasta 20 dígitos a `Int128`, `deviceSeq` de 0 a 2^53 − 1, `MalformedEnvelope`); `ClaimedTimeJcs` y su SHA-256 guardados antes de cualquier cálculo (D50); verificador ECDSA P-256 en DER estricto sobre JCS (ADR-021 §1, propuesto) con los vectores dorados de la rama `blk/f0-002-spike-llaves-dispositivo`; sello y verificación del `timeToken` (HMAC-SHA256 sobre `deviceId ‖ serverInstant`) con la llave como argumento, que entrega el `TimeTokenVerdict` de 13a. **[dueño]** ratificar el formato DER de ADR-021.
3. **13c — composición pura `ValidateSubmission`:** el orden de 10 §4.3 (sobre → dispositivo → firma → identidad y tenant → hora confiable → revocación → ventana → `deviceSeq`), con `DeviceAtCapture` y la ventana de la llave de software de 11a, y la decisión de RN-144. Acredita TST-030. **Hecha en §3, en revisión**, sobre la 11a del PR #542 fusionada en su rama (**[espera 11a]** para fusionarse a `main`); **[docs]** el PR que formalice las respuestas recomendadas 1 a 5 y 9 antes de exponer nada (§1, §2), y las preguntas 17 a 26 (§3).
4. **13d — esquema (*expand*):** en `time.Punch`, las columnas de hora de 06 que faltan (`ClaimedTimeJcs`, `ClaimedTimeJcsSha256`, `TimeUncertaintyReason`, `TimeBoundWidthSeconds`, `LastSyncServerInstantUtc`, `LastSyncTokenVerified`, …), con `CHECK` desde los tipos de 13a (`None` se persiste, respuesta 7; `AnchorDataMissing` solo cuando el PR de docs lo agregue a 06, respuesta 3); en `time.RejectedSubmission`, `ClaimedDeviceId` y `SourceIpHash` (anunciados por BLK-F1-006). **[espera 11b]**; **[docs]** respuesta 3.
5. **13e — *endpoint*:** `POST /api/v1/sync/punches` con idempotencia por `(TenantId, ClientPunchId)` (RN-023), la transacción del lote, la partición de *rate limiting* de menor prioridad que el marcaje en línea, la exención del `426` (RNF-028), la refactorización de `RecordPunch` a un `PunchSubmission` con `TimeSource` (10 §4.3) y `GET /time` con `timeToken` y la medición de `LastClockOffsetMs`. También: el recibo truncado a milisegundos una sola vez a la entrada; la lectura y escritura de `LastDeviceSeq` serializadas en la transacción del marcaje (respuesta 4); la entrada de auditoría `DeviceSequenceRepeated`, atómica con el marcaje (respuesta 6); `timeUncertaintyReason: null` en línea en la API v1 (respuesta 7). `RecordPunch` pasa al núcleo exacto solo después del PR normativo de la respuesta 1, sin reescribir señales ya emitidas. OpenAPI y cliente. Se partirá en 13e-1 y 13e-2 si pasa de ~1 500 líneas. **[espera 13b, 13c y 13d]**; **[dueño]** la llave en Key Vault.
6. **13f — *payloads* de contrato (TST-060):** sobres de las versiones N-1 y N-2 aceptados mientras el resto de la API responde `426`; el primero se arma desde el esquema de 07. **[espera 13e]**; **[espera teléfonos]** para los *payloads* de versiones publicadas.
7. **13g — cierre:** TST-031 (b), TST-054, TST-055, TST-056 (con `jornada-verify` usando el mismo predicado, extraído a `Jornada.Verifier` antes de acreditarla, respuesta 8), TST-057, la parte de sincronización de TST-025 y TST-028, el registro en los *gates* de solo lo cubierto por completo y los cambios a docs consolidados. **[espera 13e y 13f]**.

## 1. Hora confiable y señales puras (parte 13a)

Todo es código puro dentro del módulo TimeTracking, `internal`: sin EF, sin ASP.NET, sin reloj ni *logs*, sin punto flotante, con tipos de NodaTime. Todo trabaja a milisegundos enteros, la precisión con que se guardan los instantes (06 `datetime2(3)` y `datetimeoffset(3)`, 07 `Instant`). Cada valor de política llega como argumento (el umbral de desfase y la ventana *offline*; la antigüedad máxima del ancla es una constante de plataforma que también se pasa); el veredicto del `timeToken` y el desfase medido por el servidor también. Nada lo usa todavía.

**Tamaño:** 1 535 líneas de código y pruebas: 561 de código (428 en `Domain/Time/TrustedTimeCalculator.cs` y 133 en `Domain/Sync/OfflineDetectors.cs`, con sus comentarios de documentación) y 974 de pruebas, más esta nota. `Domain/SyncDetectors.cs` queda igual que en `main`. La revisión con las respuestas recomendadas lo deja apenas por encima del ~1 500 del plan; no se parte, porque nada lo usa y partirlo dejaría el núcleo a medias.

| Qué | Dónde | Cómo |
|---|---|---|
| Predicado único `HasUsableAnchor` | `Domain/Time/TrustedTimeCalculator.cs` | `HasUsableAnchor(input, maxAnchorAge)` = `CapturedOffline` y ninguna condición fallida. `FirstFailedCondition` las revisa en el orden de RN-007 (1), cada ausencia donde se lee su valor, y devuelve la primera: sin `lastSync` o `timeToken` nulo → `TokenMissing`; sello que no verifica → `TokenInvalid`; captura sin `bootId` → `AnchorDataMissing`; `bootId` distinto (ordinal) → `Reboot`; captura sin `monotonicNs` → `AnchorDataMissing`; contador de la captura menor que el del ancla → `MonotonicRegression`; contador que corrió más que `maxAnchorAge` → `AnchorExpired`; ancla posterior a la recepción → `AnchorAfterReceipt`. Los límites son los de RN-007: contador igual al del ancla, exactamente 14 días y ancla igual a la recepción son utilizables. `maxAnchorAge` es `PlatformMaxAnchorAge` (14 días) o menos; cero, negativo o más de 14 días lanza `ArgumentOutOfRangeException`. |
| Cálculo | `TrustedTimeCalculator.Compute` | En línea: la recepción, `ServerReceipt`, `ServerObserved`, ventana (recepción, recepción). Con ancla utilizable: `lastSync.serverInstant + (monotonicNs − lastSync.monotonicNs)` en nanosegundos (`Int128`), saturada en `Instant.MaxValue` en vez de desbordarse, `MonotonicEstimate`, `AnchoredEstimate`, ventana (ancla, recepción). Sin ancla utilizable: el reloj del dispositivo menos `LastClockOffsetMs` (`DeviceClockCorrected`) o el reloj tal cual (`Unverifiable`), `UnanchoredEstimate`, ventana (`null`, recepción), `TimeUnverifiable` y la primera condición fallida; con `AnchorDataMissing`, `MissingAnchorData` dice qué faltó (`BootId`, `MonotonicNs` o ambos), nunca un valor del dispositivo. |
| Precisión | `Validate`, `ToWholeMilliseconds`, `Finish` | El recibo llega a milisegundos enteros (si no, `ArgumentException`: es un error de quien llama, que lo trunca una vez a la entrada en 13e). La estimación y el reloj del dispositivo se truncan a milisegundos enteros hacia el pasado, también antes de 1970, antes de comparar nada. |
| Acotación | `TrustedTimeCalculator.Finish` | Si la estimación truncada pasa la recepción, o quedó saturada en `Instant.MaxValue` (que no está a milisegundos enteros, así que no es un recibo posible), la hora confiable es la recepción, `ClampedToReceipt` y un solo `ClockSkewExceeded` (`Medium`), aunque el desfase también pase el umbral; la fuente, el estado y la ventana no cambian. Nada toca lo reclamado por el dispositivo (D50): la entrada no lleva `ClaimedTimeJcs`. |
| Desfase y demora | `Finish` | RN-001 exacto: `ClockSkew` = reloj del dispositivo − hora confiable (ya acotada) y `SyncDelay` = recepción − hora confiable, como `Duration` a milisegundos enteros. RN-008: `ClockSkewExceeded` si \|`ClockSkew`\| **>** umbral (la igualdad no da señal), `Medium` *offline* e `Info` en línea; cada código una vez. `ClockSkewSeconds` y `SyncDelaySeconds` (columnas `int` de 06) quedan como valores informativos, truncados hacia cero desde esas mismas duraciones y saturados en ±`int.MaxValue`. El detector en línea de BLK-F1-006 (`SyncDetectors`) no cambia: sigue en segundos enteros. |
| Resultado | `TrustedTimeResult` | Hora confiable, fuente, estado, ventana (`TrustedTimeBound`), condición fallida, `MissingAnchorData`, `ClampedToReceipt`, `ClockSkew`, `SyncDelay` y señales; `ClockSkewSeconds`, `SyncDelaySeconds`, `IsEstimated` (todo lo que no es `ServerObserved`) y `UncertaintyReason` para la columna de 06 (`None`, la condición, `ClampedToReceipt` o ambas separadas por coma). La ventana distingue lo que el servidor observó o selló de la estimación (pregunta 10 de BLK-F1-011). |
| Ventana *offline* | `Domain/Sync/OfflineDetectors.cs` | `OfflineDelayExceeded(syncDelay, window)`: `SyncDelay` **>** ventana, sobre la duración exacta → `OfflineDelayExceeded` (`Medium`); igual a la ventana, sin señal. La ventana llega hecha: 72 h por defecto (1 a 168, D25) o la de la llave de software, que calcula 11a. |
| `deviceSeq` | `OfflineDetectors.DeviceSequence` | En este orden: sin `deviceSeq` → `Absent` (sin señal y sin tocar el máximo; no es 0); otro `clientPunchId` del dispositivo ya trae la secuencia → `Repeat` (`SequenceGap` y `RaisesSecurityEvent`); el servidor no vio ninguna → `First`; la siguiente al máximo → `Next`; más adelante → `Gap` con cuántas faltan (`SequenceGap` `Low`); igual o menor que el máximo → `Behind` (`SequenceGap` `Low`). Una señal por hecho. `DeviceSeqCheck.LastDeviceSeq` es lo que guarda quien llama: el máximo observado, que uno tardío nunca baja. La secuencia y el máximo van de 0 a 2^53 − 1 (07); fuera de ahí, `ArgumentOutOfRangeException`. |

### Respuestas técnicas recomendadas (26-dic-2026)

La cuenta del dueño publicó en el PR #544 (comentario 8091183872, firmado «asistente autorizado por Eduardo», revisión de `5c11e9af`) respuestas técnicas recomendadas a las ocho preguntas de esta parte. Se tratan como **recomendación técnica, no como resolución normativa**: esta revisión las aplica en el núcleo puro, que nada expone todavía, y lo que pide cambiar 03, 05, 06 o 07 queda en «Cambios a docs propuestos» hasta que el dueño lo formalice. Ningún archivo de `docs/normative/**` cambia.

| # | Recomendación | En esta revisión | Queda para después |
|---|---|---|---|
| 1 | Comparación exacta, `>` estricto y la igualdad sin señal, sobre la precisión de los instantes guardados; los `int` de 06 como métricas informativas truncadas; el detector en línea fusionado no cambia sin PR normativo. | Aplicada: recibo a milisegundos enteros, estimación y reloj truncados hacia el pasado, `ClockSkew` y `SyncDelay` exactos, `OfflineDelayExceeded` sobre `Duration`. La sobrecarga que 13a había agregado a `SyncDetectors` se quitó: ese archivo queda como en `main`. | El PR de docs de RN-008 (y 07 §4.7, 10 §4.3). `RecordPunch` pasa al núcleo exacto en 13e solo después de ese PR, sin reescribir señales ya emitidas. |
| 2 | `max_anchor_age` = 14 días, constante de plataforma inyectada, nunca más; medida con el delta monotónico. | Aplicada: `PlatformMaxAnchorAge`; el núcleo rechaza ≤ 0 o > 14 días. | 03 §12.3; registrar en la evidencia el valor usado (13d o 13e). |
| 3 | Motivo `AnchorDataMissing` con el detalle de qué faltó, en el orden de RN-007; el mismo resultado sin ancla; sin código de señal nuevo (D35). | Aplicada: `AnchorFailure.AnchorDataMissing` y `MissingAnchorData`; la prueba de vocabulario lo admite como único extra a 06. | 03, 06 y 07 deben agregarlo; 13d no lo persiste antes. El `lastSync` incompleto, en 13b (abajo). |
| 4 | `Behind` lleva `SequenceGap` `Low`, distinto de `Gap` y `Repeat`; una señal por hecho; `LastDeviceSeq` = máximo observado; dominio 0..2^53 − 1. | Aplicada en `DeviceSequence` y `DeviceSeqCheck.LastDeviceSeq`. | 06 §3.6.1 y 07 §4.6. En 13c y 13e: buscar `Repeat` también entre capturas antiguas, actualizar el máximo solo con envíos atribuibles y serializar lectura y escritura en la transacción del marcaje (índice no único; pruebas de dos instancias, lote tardío, *replay* y `Repeat`). |
| 5 | `deviceSeq` nulo: aceptado, sin contador inventado ni señal, sin tocar el máximo, distinto de 0. | Aplicada: veredicto `Absent`; nulo con `usedByAnotherPunch` es un error de quien llama y lanza. | 05 §6.2 y 07 §4.6 lo pueden decir; volverlo obligatorio sería otro hilo normativo. |
| 6 | Evento de seguridad de `Repeat`: entrada de auditoría `DeviceSequenceRepeated` por la frontera de auditoría, atómica con el marcaje y la señal, solo referencias técnicas, con *dedup*. | Sin código: el núcleo sigue exponiendo solo `RaisesSecurityEvent`. | 13e (05 §5.2 y §7.1); el tipo, en el catálogo de auditoría con el PR de docs. |
| 7 | `None` en la columna, `null` en la API v1, sin dos significados de incertidumbre. | Sin cambio: el núcleo ya da `None`. | Persistir `None` en 13d y serializar `null` en línea en 13e, con pruebas del contrato actual y N-1. |
| 8 | Extraer solo el predicado puro y el orden de la primera falla a `Jornada.Verifier` antes de acreditar TST-056; la CLI no tiene la llave HMAC. | Sin código: el predicado sigue en `Domain/Time`. | Antes de 13g. La regla 1 de 05 §3.4 no deja que TimeTracking referencie `Jornada.Verifier` (ADR-IMP-002 solo exceptúa a Integrity y Reporting en `ModuleLibraries`): pasa por un adaptador puro en `Jornada.Infrastructure`, que ya lo referencia, o por un ADR que amplíe la lista. `jornada-verify` se apoya en evidencia autenticada del veredicto del servidor sobre el `timeToken`; sin ella, resultado incompleto, nunca «hora probada». |
| — | Saturar la suma del ancla en vez de desbordarse, sin punto flotante. | Aplicada: `Plus` satura en `Instant.MaxValue` y la acotación la lleva a la recepción, con `ClampedToReceipt`. | — |

**Lo que no se forzó:**

- **`lastSync` incompleto (respuesta 3).** La respuesta pide aplicar el motivo «también a `lastSync` incompleto conforme 07», pero 07 exige `serverInstant`, `monotonicNs` y `bootId` en `LastSync`: un sobre sin ellos no cumple el esquema y 13b lo leería como `MalformedEnvelope`, que se rechaza. El núcleo modela `LastSyncClaim` con los tres campos obligatorios, como 07. Si se prefiere conservar el marcaje (D18) con `AnchorDataMissing`, es una decisión de 13b y del PR de docs, no de este núcleo.
- **Dos criterios mientras tanto (respuesta 1).** Hasta 13e, el marcaje en línea de BLK-F1-006 sigue comparando segundos enteros y el núcleo compara la diferencia exacta. Solo difieren en el primer segundo después del umbral, en línea es `Info` (no cambia el estado) y el núcleo todavía no se usa, así que nada observable mezcla los dos; la respuesta lo admite mientras se documente la migración.
- **RN-008 dice `|ClockSkewSeconds|`.** Con la comparación exacta, 300.5 s guarda `ClockSkewSeconds` = 300 y aun así da la señal. Quien la recalcule desde las columnas debe usar los instantes guardados (todos a milisegundos), no el `int`: el PR de docs lo tiene que decir.

### Decisiones y `SUPUESTO:`

1. `SUPUESTO:` **el desfase y la demora se comparan con la diferencia exacta, a milisegundos enteros** (respuesta recomendada 1, aplicada, pendiente de formalizar por el dueño): \|reloj del dispositivo − hora confiable\| > umbral y recepción − hora confiable > ventana, con `>` estricto; la igualdad no da señal. Un desfase de 300.001 s pasa un umbral de 300; uno de 300 s no. 72 h y 1 ms pasan la ventana de 72 h. `ClockSkewSeconds` y `SyncDelaySeconds` se truncan hacia cero desde esas duraciones y solo informan. El detector en línea de BLK-F1-006 sigue en segundos enteros hasta 13e.
2. `SUPUESTO:` **los contadores monotónicos son `Int128`**: 07 admite hasta 20 dígitos, más que un `ulong`. La diferencia con el ancla se calcula en nanosegundos sin desbordarse; 13b los lee del texto del sobre.
3. `SUPUESTO:` **un `bootId` o un `monotonicNs` ausente en la captura es `AnchorDataMissing`** (respuesta recomendada 3, aplicada, pendiente de formalizar por el dueño): 07 permite omitirlos y RN-007 no dice qué pasa entonces. Sin el dato no se afirma `Reboot` ni `MonotonicRegression`. Se revisa donde se lee el valor: el token gana; sin `bootId` gana sobre un contador atrás o ausente; un `bootId` distinto gana sobre un contador ausente. `MissingAnchorData` dice cuál faltó. El marcaje queda como estimación sin ancla, nunca se rechaza (D18), sin código de señal nuevo (D35).
4. `SUPUESTO:` **el veredicto del `timeToken` es una entrada** (`Missing`, `Invalid`, `Valid`): «de otro dispositivo» y «`serverInstant` alterado» de la tabla de RN-007 son `Invalid`, porque el HMAC sobre `deviceId ‖ serverInstant` no verifica. Un sobre sin `lastSync` es `TokenMissing`. El núcleo no guarda llaves; el sello y su verificación son de 13b.
5. `SUPUESTO:` **`Verification.max_anchor_age` es la constante de plataforma `PlatformMaxAnchorAge`, 14 días** (05 §6.6, 07 §4.8; respuesta recomendada 2, aplicada, pendiente de formalizar por el dueño): no es política del tenant. Llega como argumento para que la evidencia pueda decir qué valor se usó; el núcleo rechaza uno no positivo o mayor de 14 días. Se mide con el contador monotónico; 03 §12.3 no tiene la clave.
6. `SUPUESTO:` **la señal de la acotación es la de *offline* (`Medium`)**: RN-007 (3) dice «señal `ClockSkewExceeded`» sin severidad, y solo una estimación *offline* puede pasar la recepción. Cuenta una vez aunque el desfase también pase el umbral.
7. `SUPUESTO:` **el desfase se mide contra la hora ya acotada** (RN-001 usa `TrustedTimestamp`, que la acotación cambió), así que una hora acotada tiene demora 0.
8. `SUPUESTO:` **`TimeUncertaintyReason` es `None` cuando nada aplica, también en línea** (tabla de RN-007 y 06; respuesta recomendada 7 para la columna), y la lista va separada por coma **sin espacio** (`TokenMissing,ClampedToReceipt`); 06 dice «lista separada por comas». Una estimación con ancla acotada da `ClampedToReceipt` sola.
9. `SUPUESTO:` **ningún valor en un extremo del rango de `Instant` lanza**: la resta del desfase se queda en el extremo, la suma del ancla se satura en `Instant.MaxValue` (respuesta recomendada adicional, aplicada) y la acotación los corta a la recepción. Un reloj de 1900 satura la demora en `int.MaxValue` y pasa cualquier ventana. Ningún dato del dispositivo pierde un marcaje (D18).
10. `SUPUESTO:` **la primera secuencia que el servidor ve de un dispositivo no lleva señal**: 05 §6.2 no fija el primer valor del contador, así que no hay de dónde medir un hueco. `Repeat` lo define quien llama (otro marcaje del mismo dispositivo con otro `clientPunchId` trae esa secuencia, también por debajo del máximo) y se revisa antes que todo, también sin secuencia previa. Una secuencia tardía es `Behind` con `SequenceGap` `Low` y no baja el máximo (respuesta recomendada 4); una ausente es `Absent`, sin señal (respuesta recomendada 5); las dos, aplicadas y pendientes de formalizar por el dueño. Fuera de 0 a 2^53 − 1 (07) lanza: 13b lo rechaza antes.
11. `SUPUESTO:` **la rama en línea vive en el calculador** porque RN-007 la incluye y TST-056 la recorre; compara exacto, como la *offline*. `RecordPunch` conserva su camino en línea, con el detector de BLK-F1-006 en segundos enteros, hasta que 13e lo refactorice a `PunchSubmission` con `TimeSource` (10 §4.3) después del PR normativo de la respuesta 1.
12. `SUPUESTO:` **los `enum` repiten las palabras de `PunchVocabulary`** (que alimentan los `CHECK` de 06) y las de `TimeUncertaintyReason` de 06; una prueba las mantiene iguales hasta que 13d derive el vocabulario de los tipos. `AnchorDataMissing` es el único extra conocido: 13d no puede persistirlo hasta que el PR de docs lo agregue a 06.
13. `SUPUESTO:` **el núcleo trabaja a milisegundos enteros, truncando hacia el pasado** (respuesta recomendada 1): `ServerReceivedAt` debe llegar así (lanza `ArgumentException`; ningún dato del dispositivo lo hace lanzar). Una estimación menos de 1 ms después de la recepción es la recepción y no se acota; un reloj 300.0005 s atrás es −300.001 s. 13e debe guardar `DeviceWallClock` truncado igual, explícitamente y sin depender de la conversión de SQL Server, para que el desfase se pueda recalcular de las columnas; el valor completo queda en `ClaimedTimeJcs` (D50).

### Preguntas abiertas

1. `PREGUNTA ABIERTA:` ¿el umbral de desfase y la ventana *offline* se comparan en **segundos enteros** (03 RN-008 compara las columnas `int`, como hace el detector en línea de BLK-F1-006) o con la **diferencia exacta** (07 §4.7 y 10 §4.3: `|deviceWallClock − hora confiable| > 300`)? **Recomendación aplicada, pendiente de formalizar por el dueño:** diferencia exacta a milisegundos enteros, `>` estricto, los `int` informativos; el detector en línea no cambia hasta el PR normativo (`SUPUESTO` 1 y 13).
2. `PREGUNTA ABIERTA:` ¿`Verification.max_anchor_age` es un valor fijo de la plataforma o una clave de la política de la empresa? **Recomendación aplicada, pendiente de formalizar por el dueño:** constante de plataforma de 14 días, inyectada y nunca mayor (`SUPUESTO` 5).
3. `PREGUNTA ABIERTA:` ¿qué motivo lleva una captura *offline* **sin `bootId` o sin `monotonicNs`**? **Recomendación aplicada, pendiente de formalizar por el dueño:** `AnchorDataMissing`, con el detalle de qué faltó (`SUPUESTO` 3); 06 todavía no lo tiene. Queda para 13b qué hacer con un `lastSync` incompleto (arriba).
4. `PREGUNTA ABIERTA:` ¿un `deviceSeq` **fuera de orden** (igual o menor que el último visto, sin otro marcaje que lo traiga) lleva `SequenceGap`, y `LastDeviceSeq` guarda el máximo visto o el último recibido? 08 F08 cuenta «`seq` fuera de orden o repetido»; 05 §6.2, 06 §3.6.1 y 07 §4.6 solo dan la señal a un hueco. **Recomendación aplicada, pendiente de formalizar por el dueño:** `Behind` con `SequenceGap` `Low` y el máximo observado, que uno tardío no baja (`SUPUESTO` 10). La serialización en la transacción queda para 13e.
5. `PREGUNTA ABIERTA:` ¿qué se hace con un **`deviceSeq` nulo**, que el esquema de 07 permite? **Recomendación aplicada, pendiente de formalizar por el dueño:** `Absent`, sin señal y sin tocar el máximo, distinto de 0 (`SUPUESTO` 10).
6. `PREGUNTA ABIERTA:` ¿dónde se registra el **evento de seguridad** de una secuencia repetida con otro `clientPunchId` (10 §4.3)? 06 y 08 no tienen catálogo de eventos de seguridad. **Recomendación registrada, sin código en esta parte, pendiente de formalizar por el dueño:** entrada de auditoría `DeviceSequenceRepeated` por la frontera de auditoría, atómica con el marcaje y la señal, en 13e; el núcleo solo expone `RaisesSecurityEvent`.
7. `PREGUNTA ABIERTA:` en línea, ¿`timeUncertaintyReason` es `None` (tabla de RN-007 y 06) o `null` (07 lo permite y la respuesta de BLK-F1-006 lo da `null`)? No cambia ningún resultado. **Recomendación registrada, pendiente de formalizar por el dueño:** `None` en la columna (13d) y `null` en la API v1 (13e); el núcleo ya da `None`.
8. `PREGUNTA ABIERTA:` TST-056 pide que **`jornada-verify` use la misma función `HasUsableAnchor`** sin reimplementarla, pero el calculador es `internal` del módulo, como se pidió para esta parte. **Recomendación registrada, pendiente de formalizar por el dueño:** extraer solo el predicado puro y el orden de la primera falla a `Jornada.Verifier` antes de acreditar TST-056, por un adaptador puro de `Jornada.Infrastructure` o un ADR que amplíe `ModuleLibraries`; la CLI no tiene la llave HMAC y se apoya en evidencia autenticada del veredicto del servidor. Mientras tanto, se queda en `Domain/Time`.

**Contradicciones entre 03, 05, 06 y 07 que encontré** (además de las preguntas 1, 4 y 7; la respuesta recomendada propone alinearlas todas):

- La **tabla de decisión de RN-007** no tiene la columna «ancla ≤ / > recepción» ni la fila `AnchorAfterReceipt`, aunque el pseudocódigo, 05 §6.5, 06 `TimeUncertaintyReason`, 07 §4.7, 10 §4.3 y TST-056 sí la tienen. Leída sola, la tabla haría utilizable un ancla posterior a la recepción. El núcleo sigue al pseudocódigo, porque todos los demás coinciden con él.
- **05 §6.5** y la descripción de `LastSync.timeToken` en 07 §7 dicen que sin `timeToken` válido la fuente es `DeviceClockCorrected`; 03 RN-007 y 07 §4.7 dan `Unverifiable` cuando no hay `LastClockOffsetMs`. La señal es la misma; el núcleo sigue a 03.
- **05 §6.6** llama al límite «antigüedad máxima de `lastSync`» sin decir que se mide con el contador monotónico; 03 lo mide como `monotonicNs − lastSync.monotonicNs`. El núcleo sigue a 03.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-007 (1), 05 §6.5, 07 §4.7, 10 §4.3, auditoría V3-02; respuestas recomendadas 2 y 3 | `TrustedTimeCalculator.HasUsableAnchor`, `FirstFailedCondition`, `PlatformMaxAnchorAge`, `AnchorDataFields` | `Each_condition_failing_alone…`, `When_several_conditions_fail…`, `Missing_anchor_data_names_only…`, `The_age_of_the_anchor_is_a_platform_constant…`, `A_shorter_age_is_still…`, los bordes de antigüedad, contador y recepción |
| RN-007 (2) y su tabla, TST-056 (parte pura), 06 `TrustedTimeSource`, `TimeEvidenceStatus`, `TimeUncertaintyReason`, 07 `TimeBound`, auditoría V3-04 | `TrustedTimeCalculator.Compute`, `TrustedTimeResult`, `TrustedTimeBound` | `Every_row_and_crossing_of_the_decision_table…` (96 combinaciones), `Online_the_receipt…`, `Without_a_usable_anchor_the_offset…`, `The_words_are_the_ones_of_06` |
| RN-007 (3), D50, TST-096 (e) (parte pura); respuesta recomendada adicional (saturación) | `TrustedTimeCalculator.Finish`, `Plus` | `Only_an_estimate_after_the_receipt…`, `A_clamped_estimate_whose_skew_also_passes…`, `An_anchored_estimate_after_the_receipt…`, `An_unanchored_estimate_after_the_receipt…`, `An_anchor_near_the_end_of_time…` |
| RN-001 (`ClockSkewSeconds`, `SyncDelaySeconds`), RN-008 (desfase), 06 §3.6.1 `ClockSkewExceeded`, 06 `datetime2(3)`, 07 `Instant`; respuesta recomendada 1 | `Finish`, `Validate`, `ToWholeMilliseconds`, `TrustedTimeResult.ClockSkew` y `SyncDelay` | `The_skew_passes_the_threshold_on_the_exact_duration…`, `The_clock_of_the_device_is_floored…`, `The_estimate_is_floored…`, `A_receipt_finer_than_a_millisecond…`, `A_clock_of_the_device_at_an_end_of_time…` |
| CP-30, RN-144, TST-030 (sin acreditar aquí; §3) | `Compute` + `InitialStatus.Decide` | `CP_30_without_a_reboot…`, `CP_30_with_a_reboot…` |
| RN-008 (ventana), D25, D18, TST-057 (parte pura); respuesta recomendada 1 | `OfflineDetectors.OfflineDelayExceeded` | `The_delay_passes_the_window_on_the_exact_duration` (24, 72 y 168 h), `Eighty_hours_pass_a_window_of_72…`, `A_delay_from_a_clock_at_the_start_of_time…` |
| 05 §6.2, 06 `LastDeviceSeq` y §3.6.1 `SequenceGap`, 07 §4.6 y `deviceSeq`, 08 F08, 10 §4.3; respuestas recomendadas 4 y 5 | `OfflineDetectors.DeviceSequence`, `DeviceSeqCheck` | las ocho pruebas de secuencia, entre ellas `A_late_batch_signals_each_fact_once…` |

**Sin `[Trait("TST", …)]`.** TST-030 no está cubierta por completo: CP-30 espera el resultado de un marcaje sincronizado, y aquí el veredicto del `timeToken` es una entrada supuesta `Valid` (no un sello verificado) y la decisión se arma a mano con `InitialStatus.Decide`, no con la composición de la sincronización. Se acredita en 13c (§3): allí CP-30 va por la composición desde un sobre firmado y un sello verdadero, con `[Trait("TST", "TST-030")]`. TST-056 y TST-057 se cubren solo en su parte pura (faltan el sello HMAC, `jornada-verify` y la integración); TST-096, en 13g.

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: 2 clases en `Sync/` con 194 casos, todos verdes (`TrustedTimeCalculatorTests` 154, `OfflineDetectorsTests` 40; eran 108 en la primera versión); el proyecto completo, 733 (647 en la primera versión, 539 antes del bloque).
- CP-30 en sus dos casos: sin reinicio, 10:00:00, desfase de 1 800 s, `ClockSkewExceeded` `Medium` y «en revisión»; con reinicio, `Unverifiable`, `Reboot`, `TimeUnverifiable` y «en revisión».
- Cada condición fallando sola (9 filas) y el orden cuando fallan varias, con las ausencias de la respuesta 3 en cada posición; la tabla de RN-007 cruzada (token {válido, sin `lastSync`, nulo, inválido} × arranque {igual, distinto, ausente} × contador {dentro, vencido, atrás, ausente} × ancla {≤, > recepción}); `MissingAnchorData` con cada combinación y con `DeviceClockCorrected` y la acotación.
- Bordes exactos: desfase de 299.999, 300, 300.001, 300.999 y 301 s en ambos sentidos (señal desde 300.001); ventana −1 ms, exacta y +1 ms para 24, 72 y 168 h (y −1 s, +999 ms y +1 s para 72 h); 300 s y medio milisegundo adelante sin señal y atrás con señal (truncado hacia el pasado); una estimación anterior a 1970 con medio milisegundo; un recibo con nanosegundos, rechazado; una estimación 0.999999 ms después de la recepción, sin acotar, y 1 ms después, acotada; acotación con desfase que también pasa el umbral, una sola señal.
- Antigüedad: la constante de 14 días, rechazos de 0, −1 ns, −14 días, 14 días + 1 ns y 15 días, y una antigüedad menor (7 días) que sigue siendo la que se pasa; bordes de 14 días (y +1 ns), contador igual al del ancla (y −1 ns), ancla contra recepción.
- Rango: contadores de 20 dígitos, un ancla una hora antes del final de `Instant` con el contador dos horas adelante (saturada y acotada, también con el recibo en el último milisegundo) y una que llega justo al último milisegundo sin acotarse; relojes del dispositivo en los extremos de `Instant` y en 1900, desfase saturado en ±`int.MaxValue`.
- Secuencia: `First`, `Next`, `Gap`, `Repeat` (también por debajo del máximo), `Behind` con señal y el máximo intacto, `Absent` con y sin máximo previo, nulo con `usedByAnotherPunch` (lanza), fuera de 0..2^53 − 1 para la secuencia y para el máximo, y un lote tardío (1, 2, 5, sin secuencia, 3, 4, 4 repetida, 6) con cuatro señales, un evento de seguridad y el máximo 1, 2, 5, 5, 5, 5, 5, 6.
- Propiedad «con el mismo `bootId` el resultado no depende de `deviceWallClock`»: lazo determinista con semilla fija (20 261 226, 1 000 rondas), porque CsCheck no está en el repositorio y no se agregan paquetes; la contraprueba muestra que sin ancla sí depende. Otro lazo con semilla (126, 2 000 rondas, en línea y *offline*, relojes con fracciones de milisegundo) revisa los invariantes: la hora nunca pasa la recepción y está a milisegundos enteros, `ClockSkew` y `SyncDelay` salen de los instantes truncados, `ClockSkewExceeded` solo con acotación o desfase mayor que el umbral, `notBefore` solo con ancla utilizable (o en línea), `MonotonicEstimate` solo con ancla utilizable, `MissingAnchorData` solo con `AnchorDataMissing`, cada código de señal una vez, la demora nunca es negativa y ningún reloj del dispositivo lanza.
- `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42, verdes.

### Mutaciones manuales

Cuarenta y tres, cada una aplicada sola, compilada, probada contra el proyecto completo (733 casos) y revertida: las 30 de esta revisión y, otra vez sobre el código final, las 13 de la primera versión cuyo código no cambió de forma. Ninguna sobrevivió, así que no se quitó código. «Fallan» cuenta casos (filas de teoría incluidas).

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | Desfase igual al umbral ya da señal (`>` → `>=`) | `SkewExceeded` | 3 |
| 2 | Demora igual a la ventana ya da señal (`>` → `>=`) | `OfflineDelayExceeded` | 3 |
| 3 | Sin truncar la estimación ni el reloj del dispositivo | `Finish` | 5 |
| 4 | Sin truncar la estimación | `Finish` | 3 |
| 5 | Sin truncar el reloj del dispositivo | `Finish` | 4 |
| 6 | Truncar hacia cero en vez de hacia el pasado (mal antes de 1970) | `ToWholeMilliseconds` | 1 |
| 7 | Sin exigir el recibo a milisegundos enteros | `Validate` | 3 |
| 8 | `AnchorDataMissing` (sin `bootId`) después de `Reboot` | `FirstFailedCondition` | 12 |
| 9 | `AnchorDataMissing` (sin contador) después de `MonotonicRegression`, que toma la ausencia por regresión | `FirstFailedCondition` | 5 |
| 10 | `AnchorDataMissing` (sin contador) antes de `Reboot` | `FirstFailedCondition` | 4 |
| 11 | `MissingAnchorData` sin llenar | `Compute` | 14 |
| 12 | `Behind` sin señal | `DeviceSeqCheck.Signal` | 5 |
| 13 | Una secuencia tardía baja el máximo | `DeviceSequence` | 4 |
| 14 | `Repeat` guarda su secuencia y no el máximo | `DeviceSequence` | 2 |
| 15 | Secuencia nula tratada como 0 | `DeviceSequence` | 6 |
| 16 | Nula con `usedByAnotherPunch` no lanza | `DeviceSequence` | 1 |
| 17 | Sin el tope de 2^53 − 1 | `ThrowIfOutsideTheDomain` | 4 |
| 18 | Sin revisar el máximo guardado | `DeviceSequence` | 5 |
| 19 | Sin saturar la suma del ancla | `Plus` | 1 |
| 20 | La estimación saturada no siempre se acota | `Finish` | 1 |
| 21 | Sin los límites de la antigüedad | `Validate` | 1 |
| 22 | Sin el límite de 14 días | `Validate` | 1 |
| 23 | Sin el límite de mayor que cero | `Validate` | 1 |
| 24 | La constante de plataforma en 15 días | `PlatformMaxAnchorAge` | 4 |
| 25 | Se acota también en la recepción (`>` → `>=`) | `Finish` | 5 |
| 26 | El desfase *offline* sale `Info` | `Finish` | 6 |
| 27 | Los segundos informativos se redondean hacia afuera | `TrustedTimeResult` | 11 |
| 28 | Los segundos informativos no saturan en `int` | `TrustedTimeResult` | 3 |
| 29 | Sin el tope del final del rango | `Minus` | 1 |
| 30 | Sin el tope del principio del rango | `Minus` | 1 |
| 31 | Sin la condición del `bootId` (primera versión, 1) | `FirstFailedCondition` | 14 |
| 32 | Contador igual al del ancla es regresión (`<` → `<=`) (2) | `FirstFailedCondition` | 5 |
| 33 | Exactamente 14 días ya vence (`>` → `>=`) (3) | `FirstFailedCondition` | 2 |
| 34 | Ancla igual a la recepción no sirve (`>` → `>=`) (4) | `FirstFailedCondition` | 1 |
| 35 | Sin acotación (5) | `Finish` | 10 |
| 36 | La acotación no agrega `ClockSkewExceeded` (7) | `Finish` | 10 |
| 37 | Se suma el desfase medido en lugar de restarlo (9) | `Compute` | 5 |
| 38 | `notBefore` = ancla aunque no sea utilizable (10) | `Compute` | 85 |
| 39 | Un `timeToken` inválido sirve de ancla (11) | `FirstFailedCondition` | 26 |
| 40 | `Repeat` solo si había secuencia previa (16) | `DeviceSequence` | 1 |
| 41 | La misma secuencia no es `Behind` (`<= 0` → `< 0`) (17) | `DeviceSequence` | 1 |
| 42 | Estimación con ancla sin revisar el predicado (18) | `Compute` | 73 |
| 43 | El predicado sin `CapturedOffline` (19) | `HasUsableAnchor` | 2 |

Las mutaciones 6, 8, 12, 13, 14 y 15 de la primera versión cambiaron de forma con esta revisión y son aquí la 25, la 26, la 29, la 30, la 28 y la 2.

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode` y `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.TimeTracking.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 733, 241 y 42 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 4 archivos `.cs` cambiados: sin cambios.
- `git diff origin/main -- src/Modules/TimeTracking/Jornada.Modules.TimeTracking/Domain/SyncDetectors.cs`: vacío.
- `python3 tools/check_banned_packages.py`, `check_rf_tests.py` y `check_sec_tests.py`: OK. `check_conventional_commits.py` sobre los commits de la rama con el título del PR: OK.
- Sin pruebas de integración ni migración: la parte no toca SQL. `openapi/v1.json` sin cambios (no hay *endpoints*). Sin paquetes nuevos.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación). Las marcadas con «respuesta *n*» formalizan la respuesta técnica recomendada correspondiente.

- **03 RN-008, 07 §4.7 y 10 §4.3 (respuesta 1):** el desfase y la ventana se comparan con la diferencia exacta de los instantes guardados (milisegundos enteros, truncados hacia el pasado), con `>` estricto; `ClockSkewSeconds` y `SyncDelaySeconds` de 06 son valores informativos truncados hacia cero y no la base de la comparación; el detector en línea migra en 13e, sin reescribir señales ya emitidas.
- **03 §12.3 y RN-007 (respuesta 2):** `Verification.max_anchor_age` como constante de plataforma de 14 días, no política del tenant, medida con el contador monotónico; un valor mayor exige ADR.
- **03 RN-007, 06 `TimeUncertaintyReason` y 07 (respuesta 3):** el motivo `AnchorDataMissing` (captura sin `bootId` o sin `monotonicNs`), su lugar en el orden (sin `bootId` antes de `Reboot`, sin contador después de `Reboot` y antes de `MonotonicRegression`) y su detalle (qué campo faltó, sin valores); qué pasa con un `lastSync` incompleto.
- **03 RN-007:** la columna «ancla ≤ / > recepción» y la fila `AnchorAfterReceipt` en la tabla de decisión.
- **05 §6.2, 06 §3.6.1 y `LastDeviceSeq`, 07 §4.6 y 08 F08 (respuestas 4 y 5):** `Behind` (llegada tardía) y `Repeat` con `SequenceGap` `Low`, distintos de un hueco; `LastDeviceSeq` guarda el máximo observado, que una secuencia tardía no baja; un `deviceSeq` nulo no lleva señal ni toca el máximo.
- **06 o 08 (respuesta 6):** el tipo de auditoría `DeviceSequenceRepeated` para el evento de seguridad de una secuencia repetida.
- **05 §6.5 y 07 §7 (`LastSync.timeToken`):** `DeviceClockCorrected` solo con `LastClockOffsetMs`; sin él, `Unverifiable`, como 03.
- **05 §6.6:** decir que la antigüedad del ancla se mide con el contador monotónico.
- **06 `TimeUncertaintyReason` y 07 `PunchSummary` (respuesta 7):** `None` en la columna y `null` en la API v1 en línea, y el separador de la lista.
- **11 TST-056 (respuesta 8):** el predicado compartido con `jornada-verify` vive en `Jornada.Verifier` (con el adaptador o el ADR que lo permita) y la CLI se apoya en evidencia autenticada del veredicto del `timeToken`.

### Rollback

Revertir el PR: son archivos nuevos que nada usa todavía (código en `Domain/Time` y `Domain/Sync`, pruebas en `Sync/` y esta nota). `Domain/SyncDetectors.cs` queda igual que en `main`. Sin esquema, *endpoints* ni configuración.

## 2. Sobre v1, firma y `timeToken` (parte 13b)

Todo es código puro dentro del módulo TimeTracking, `internal`, en `Domain/Sync`: sin EF, sin ASP.NET, sin reloj, *logs* ni Key Vault. El canonicalizador (`ICanonicalJson`), la llave pública registrada y las llaves del `timeToken` llegan como argumentos. Nada lo usa todavía: 13c lo compone y 13e lo expone. Se apoya solo en las formas de `TrustedTimeInput`, `LastSyncClaim` y `TimeTokenVerdict` de 13a, que la actualización de §1 con las respuestas recomendadas no cambia; no recorre `AnchorFailure` ni usa `OfflineDetectors` ni los umbrales.

**Tamaño:** 2 985 líneas de código y pruebas: 1 352 de código en 10 archivos (el lector, 794 en tres archivos parciales; el sobre leído, 156; el rechazo, 72; la firma con DER, base64url y P-256, 225; el `timeToken`, 105; con sus comentarios de documentación) y 1 633 de pruebas (5 archivos en `Sync/` y 4 líneas del `.csproj`), más esta sección. Los vectores copiados sin cambios suman otras 1 060 líneas.

| Qué | Dónde | Cómo |
|---|---|---|
| Lectura del sobre | `Domain/Sync/EnvelopeV1Reader.cs`, `.Profile.cs`, `.Schema.cs` | `TryRead(bytes o JsonElement, canonicalJson, out EnvelopeV1?, out EnvelopeRefusal?)` en tres pasos; el primero que falla decide. (1) UTF-8 válido y un solo valor JSON de hasta 64 niveles; si no, `InvalidJson` en `$`. (2) El perfil restringido de JCS (05 §5.3, ADR-021 §3) sobre todo el sobre, en el orden recibido: claves ASCII sin repetir y sin sustitutos sueltos, solo enteros (ni `1.0` ni `1E2` ni `-0`) dentro de ±(2^53 − 1). (3) El esquema de 07 §7: `v` primero; luego, por objeto, un miembro que el esquema no tiene (`additionalProperties: false`); luego los miembros en el orden de 07 (tipo → `enum` → `maxLength` → patrón o formato). Un `JsonElement` del lote se lee de su texto crudo, así que una clave repetida también se ve. |
| Sobre leído | `Domain/Sync/EnvelopeV1.cs` | `EnvelopeV1` y sus partes (`EnvelopeV1Time`, `EnvelopeV1LastSync`, `EnvelopeV1Evidence`, `EnvelopeV1Location`, `EnvelopeV1Kiosk`), con tipos: `deviceSeq` `long`, `monotonicNs` `Int128` (hasta 20 dígitos), `deviceWallClock` `OffsetDateTime`, `serverInstant` y `fixAt` `Instant`. `lat` y `lon` quedan como texto. El `ToString()` de cada registro da solo el nombre del tipo. |
| Rechazo | `Domain/Sync/EnvelopeRefusal.cs` | `EnvelopeRefusal(Kind, Path)`: 15 clases (`InvalidJson`, 6 del perfil y 8 del esquema) que 07 §4.4 reduce a `MalformedEnvelope`. La ruta está hecha solo de nombres del esquema, `<key>` para cualquier otra clave e índices `[i]`. Nunca lleva un valor ni el mensaje del *parser*. |
| Formas canónicas (D50) | `EnvelopeV1Reader.Canonical`, `EnvelopeCanonicalForms` | Salen del árbol recibido, por `ICanonicalJson` (`Jornada.Verifier.Jcs`): `EnvelopeJcs` (los bytes firmados, 07 §4.3) y `EnvelopeSha256`, su SHA-256; `ClaimedTimeJcs`, el JCS del miembro `time` tal como llegó, y `ClaimedTimeJcsSha256`. Se calculan antes de cualquier cálculo de hora y nunca desde los valores ya leídos: se conservan `t` y `z` minúsculas, `-00:00` y nueve decimales. |
| Entrada de RN-007 | `EnvelopeV1.ToTrustedTimeInput` | Arma `TrustedTimeInput` y `LastSyncClaim` de 13a con lo que trae el sobre y lo que sabe quien llama: si fue *offline*, el veredicto del `timeToken`, `LastClockOffsetMs` y la recepción. Un veredicto que contradice la presencia del `timeToken` lanza `ArgumentException`; sin `lastSync`, el veredicto se ignora. |
| Firma ES256 | `Domain/Sync/EnvelopeSignature.cs` | `Verify(envelopeJcs, signature, x, y)`, en el orden de ADR-021 §1. Primero la llave (`P256.IsPublicKey`: 32 + 32 bytes, menores que p y sobre la curva); si falla, `MalformedKey`. Luego el formato (`StrictBase64Url` y `DerEcdsaSignature.IsStrict`); si falla, `MalformedSignature`. Al final la criptografía (`ECDsa.VerifyData`, SHA-256, `Rfc3279DerSequence`): `Valid` o `InvalidSignature`. |
| DER y base64url estrictos | `DerEcdsaSignature.cs`, `StrictBase64Url.cs`, `P256.cs` | Portados de la referencia de BLK-F0-002. DER: una `SEQUENCE` de forma corta con dos `INTEGER` mínimos y positivos, nada después, `r` y `s` en [1, n − 1], de 8 a 72 bytes; la `s` alta se acepta. Base64url: alfabeto `A–Z a–z 0–9 - _`, sin relleno, longitud mod 4 ≠ 1, y la recodificación debe dar el mismo texto. |
| `timeToken` | `Domain/Sync/TimeToken.cs` | `Seal(deviceId, serverInstant, key)` = base64url sin relleno de HMAC-SHA256 sobre el UTF-8 de `jornada-time-token/v1\|{deviceId}\|{serverInstant}` (43 caracteres). `Verify(deviceId, serverInstant, token, keys)` → `TimeTokenVerdict`: `null` → `Missing`; el sello de alguna llave vigente → `Valid`; cualquier otro texto → `Invalid`. Prueba todas las llaves, sin salir antes, con `CryptographicOperations.FixedTimeEquals`. |
| Vectores dorados | `tests/vectors/envelope-v1/` | `README.md` y `synthetic.json` (100 positivos y 23 negativos), copiados byte a byte de la rama `blk/f0-002-spike-llaves-dispositivo` en `ad8240064dfe4ac511f7d70ff0974a4e40691904`. El proyecto de pruebas los enlaza y los corre. |

### Decisiones y `SUPUESTO:`

Esta lista se numera aparte de la de §1; se cita como «§2 `SUPUESTO` n».

1. `SUPUESTO:` **el JCS llega por `ICanonicalJson`** (Integrity.Contracts), respaldado por `Jornada.Verifier.Jcs`, porque la regla R1 de arquitectura impide a TimeTracking referenciar `Jornada.Verifier`. Las pruebas lo implementan con `Jcs`, como las de Attendance y Compliance. El perfil del paso 2 rechaza todo lo que `Jcs` rechaza y además `-0`, que `Jcs` escribiría `0` y así cambiaría lo firmado. Si `Jcs` lanzara después de que el perfil pasó, la excepción sube: una falla del servidor no es motivo para rechazar un marcaje (D18).
2. `SUPUESTO:` **las formas canónicas salen del árbol recibido** (D50). `ClaimedTimeJcs` es el JCS del miembro `time`, y `EnvelopeSha256` es el SHA-256 de `JCS(envelope)`, los mismos bytes que el dispositivo firmó (07 §4.3). El mismo bloque con otro espacio en blanco, otro orden u otros escapes (`\u00e9` frente a `é`) da los mismos bytes; un valor distinto da otros. Los hashes son de 32 bytes; su texto base64url para la API lo decide 13e.
3. `SUPUESTO:` **un solo rechazo por sobre: el primero que se encuentra**, en el orden de los tres pasos. El perfil se revisa sobre todo el sobre antes que el esquema, y el lector va antes que la firma (ADR-021 §1: un sobre fuera de perfil gana sobre una firma mal formada). `v` va primero para que un sobre de otra versión lo diga (`UnsupportedVersion`, que también es `MalformedEnvelope` porque 07 no tiene otro motivo). En cada objeto, un miembro desconocido gana sobre los demás.
4. `SUPUESTO:` **el rechazo no lleva valores del sobre** (invariante 9; ADR-021 §1): solo nombres del esquema, `<key>` e índices. Un problema de una clave (no ASCII, repetida o con un sustituto suelto) y un miembro desconocido se informan en la ruta del objeto que los contiene. 07 solo tiene `MalformedEnvelope`; la clase y la ruta sirven al diagnóstico del servidor, y 13e decide si se exponen.
5. `SUPUESTO:` **`deviceWallClock` sigue un subconjunto de la gramática de RFC 3339 §5.6** (no la completa: el desplazamiento se acota a ±18:00): `T` o `t`, `Z` o `z`, de 1 a 9 decimales, `-00:00`, desplazamientos de hasta ±18:00 (el límite de NodaTime), sin segundo intercalar (60 → `OutOfRange`) y un instante dentro del rango de NodaTime. Los instantes de 07 (`serverInstant`, `fixAt`) son exactamente `uuuu-MM-ddTHH:mm:ss.fffZ` y una fecha y hora reales. NodaTime lee `24:00:00.000` como la medianoche siguiente, así que se exige que el texto sea el que el instante escribe (pregunta 10). Lo que se lee no siempre cabe en SQL: `datetimeoffset` acepta solo ±14:00 y años 1 a 9999, así que 13d no puede guardar el derivado de un desplazamiento entre ±14:01 y ±18:00 hasta que se formalice una ruta de dato temporal en revisión, con el JCS intacto (respuesta recomendada 10).
6. `SUPUESTO:` **`maxLength` se cuenta en puntos de código**, como JSON Schema (pregunta 11).
7. `SUPUESTO:` **el lector revisa solo el esquema**. `lat` y `lon` quedan como texto sin revisar el rango (lo evalúa `LocationReading` después). `captureTz` no se resuelve ni se rechaza si no es una zona IANA (pregunta 12). No se revisa la coherencia de `breakType` con `type` (pregunta 14). Un comentario en blanco o con caracteres de control no se rechaza. Un `deviceSeq`, un `monotonicNs` o un `bootId` ausentes llegan como `null` a 13a.
8. `SUPUESTO:` **el traductor a RN-007 recibe de quien llama** `capturedOffline`, el veredicto del `timeToken`, `LastClockOffsetMs` y `ServerReceivedAt` (en milisegundos enteros, como exige 13a). Exige que el veredicto concuerde con la presencia del `timeToken`: un `timeToken` nulo es `Missing`, y solo él.
9. `SUPUESTO:` **el verificador recibe las dos coordenadas de 32 bytes**. Leer el JWK registrado (`kty`, `crv`, `d` prohibido, `alg` y `use` de ADR-021 §1) es de 11a (`DevicePublicKey`, PR #542, sin fusionar); las pruebas usan un sustituto, `TestJwk`. `InvalidSignature` y `MalformedSignature` son el `SignatureInvalid` de 07 §4.4, y 13c los traduce. `MalformedKey` no es un defecto del sobre (pregunta 16).
10. `SUPUESTO:` **el DER es el de ADR-021 §1, que sigue Propuesto** (veredicto pendiente de ejecución en teléfonos) y por ahora existe solo en la rama del spike. **[dueño]** Falta que el dueño ratifique el formato. La `s` alta se acepta (resolución del dueño, punto 2, en ese ADR). Si el formato cambiara, cambian `DerEcdsaSignature`, el argumento de `VerifyData` y los vectores.
11. `SUPUESTO:` **los vectores viven en `tests/vectors/envelope-v1/`**, como en el spike y en ADR-021 §12. Son copias byte a byte (blobs `218f347b…` y `427c65f0…`, iguales a los de la rama; LF, sin CR). No se copió `check_jcs_with_python.py`, así que las referencias del `README.md` a ese script y al proyecto de pruebas del spike quedan colgando hasta que se unifique la ruta. 07 §4.3 dice otra ruta (contradicción abajo).
12. `SUPUESTO:` **el patrón `^[A-Za-z0-9_-]{80,104}$` de `PunchSubmission.signature` en 07 no se aplica**: este verificador acepta cualquier DER estricto de 8 a 72 bytes (11 a 96 caracteres en base64url sin relleno), y la respuesta recomendada adicional pide que 13e tampoco descarte un DER estricto válido por ese patrón y que 07 se alinee al dominio del DER estricto. Un DER genuino de P-256 de menos de 80 caracteres es muy improbable (del orden de 2^-80), pero el contrato no debe rechazarlo.
13. `SUPUESTO:` **el `clientPunchId` de un sobre mal formado**, que necesitan `SyncItemRejected` y `RejectedSubmission`, lo saca 13e del texto cuando puede; el rechazo no lo trae.
14. `SUPUESTO:` **el mensaje del `timeToken` es el UTF-8 de `jornada-time-token/v1|{deviceId}|{serverInstant}`**. 07 escribe `deviceId ‖ serverInstant` (§4.1) y `deviceId | serverInstant` (`ServerTime.timeToken`) sin fijar los bytes. La etiqueta ata la llave a este uso. El dispositivo va en la forma minúscula de 07 `Uuid` y el instante en el texto de 07 `Instant`; los dos tienen longitud fija, así que no hay ambigüedad. Solo el servidor sella y verifica, así que el dispositivo nunca arma el mensaje. El formato queda congelado en cuanto 13e emita sellos: cambiarlo vuelve `Invalid` los sellos ya entregados y exigiría otra etiqueta y traslape.
15. `SUPUESTO:` **el sello son los 32 bytes del HMAC en base64url sin relleno** (43 caracteres, dentro del `maxLength` 128 de 07), **sin versión de llave dentro**: `Verify` prueba cada llave vigente (`time-token-v{n}`, rotación con traslape) sin salir antes. Ninguna llave, o una de menos de 32 bytes (RFC 2104 §3), lanza: es un error de configuración, no un veredicto.
16. `SUPUESTO:` **el veredicto del sello**: `null` → `Missing`. Todo texto que no sea un sello vigente para ese dispositivo e instante → `Invalid`: la cadena vacía (07 la admite como `string`), un texto mal formado y un instante que no está en milisegundos enteros (su texto de 07 sería el de otro instante). `Seal` exige un instante en milisegundos enteros de los años 0000 a 9999, así que 13e debe truncar el `serverInstant` de `GET /time` antes de sellarlo, como ya exige 07 `Instant`.
17. `SUPUESTO:` **el `deviceId` del sello lo pasa quien llama, y es el dispositivo que el servidor autenticó** (el registrado cuya llave verificó la firma), igual a `envelope.deviceId` cuando el sobre pasa las revisiones de 13c; nunca solo el que dice el sobre.

### Preguntas abiertas

La numeración sigue a la de §1.

9. `PREGUNTA ABIERTA:` ¿un **`time.lastSync` que no cumple el esquema** rechaza el marcaje? Por ejemplo, uno incompleto, con un `serverInstant` sin exactamente milisegundos, con un `monotonicNs` que no son dígitos o con un `timeToken` de más de 128 caracteres. 07 §4.4 y el esquema dicen `MalformedEnvelope` → `Rejected`, y `RejectedSubmission` no guarda el contenido. RN-007 trata un ancla mala como «sin ancla» (estimación, nunca rechazo), y D18 dice que no se descarta un marcaje real. El dispositivo firmó ese `lastSync`, así que uno mal formado señala una app con fallas o manipulada. **Mientras tanto, el esquema al pie de la letra** (`MalformedEnvelope`). La alternativa es leer `lastSync` aparte: si no cumple, el marcaje sigue como estimación sin ancla (`TokenInvalid` o `AnchorDataMissing`), con su señal. Es el `lastSync` incompleto que la respuesta recomendada 3 de §1 deja para 13b. Lo mismo vale, con menos peso, para `time.monotonicNs` y `time.bootId`.
10. `PREGUNTA ABIERTA:` ¿qué **gramática de `deviceWallClock`** se acepta? 07 dice `format: date-time`, sin patrón ni longitud. El camino web de BLK-F1-006 exige exactamente milisegundos, `±HH:mm`, un desplazamiento de hasta ±14:00 y años de 2 a 9998. Como un reloj rechazado aquí es un marcaje `Rejected`, **mientras tanto se acepta RFC 3339 con hasta 9 decimales** (§2 `SUPUESTO` 5). El tope de decimales mantiene `ClaimedTimeJcs` dentro del `varbinary(2000)` de 06: el peor bloque `time` que el esquema permite ocupa 1 762 bytes. Más decimales, un desplazamiento de más de ±18:00 o un segundo 60 son `MalformedEnvelope`. Propuesta: un patrón en 07 `OffsetDateTime`.
11. `PREGUNTA ABIERTA:` ¿`maxLength` se cuenta en **puntos de código** (JSON Schema; este lector) o en **unidades UTF-16** (el camino web, que mide `string.Length`)? Solo difiere en caracteres fuera del plano básico: un comentario de 141 a 280 emoji pasa aquí y no en la web. `PunchNote.Text` (`nvarchar(1000)`) cabe en ambos casos. Mientras tanto, puntos de código, que rechazan menos.
12. `PREGUNTA ABIERTA:` ¿un **`captureTz` que no es una zona IANA** conocida rechaza el sobre? 07 `IanaTimeZone` solo limita la longitud a 64; el camino web lo rechaza con un `400` si `JornadaTzdb` no lo resuelve, pero allí el cliente corrige y reintenta, mientras que aquí sería un `Rejected` sin vuelta. **Mientras tanto se acepta como texto**: RN-001 cae a la zona de las coordenadas, del quiosco o del dispositivo.
13. `PREGUNTA ABIERTA:` el **vector dorado `v095-breakstart-offline-no-lastsync-special-comment`** lleva un comentario de 401 puntos de código, más que el `maxLength` 280 de 07: el generador del spike no aplicó el esquema. ¿La app corta el comentario a 280 antes de firmar? Si no lo hace, un marcaje real con un comentario largo es `Rejected` y se pierde. **Mientras tanto se sigue a 07**: el lector lo rechaza (`TooLong` en `$.comment`), y la prueba lo registra; su firma se sigue verificando. Propuesta: que la app corte antes de firmar y que se regenere el vector en el spike (aquí no se toca, porque es copia byte a byte).
14. `PREGUNTA ABIERTA:` ¿qué se hace con un **`breakType` que no concuerda con `type`**? El esquema de 07 no los ata; `CK_Punch_BreakType` de 06 exige `breakType` con `BreakStart` y `null` en los demás, y el camino web rechaza con un `400` un `breakType` fuera de `BreakStart` (su `CHECK` admite `BreakStart` sin `breakType`). Un sobre así haría fallar la inserción. Mientras tanto, el lector no decide: 13c o 13d deben resolverlo antes de insertar (`MalformedEnvelope`, ignorar el miembro o «en revisión»).
15. `PREGUNTA ABIERTA:` ¿**cuánto traslape** lleva la rotación de la llave del `timeToken`? Un sello sirve de ancla hasta 14 días después de su `serverInstant` (`Verification.max_anchor_age`), y el marcaje puede llegar después, porque la ventana *offline* da una señal, no un rechazo. Retirar una llave vuelve `Invalid` esas anclas: `TimeUnverifiable` y «en revisión». Mientras tanto, `Verify` acepta la lista que reciba. Recomendación: conservar una llave retirada solo para verificar al menos 14 días más la ventana máxima de 168 h (21 días), o mientras se acepten marcajes *offline* tardíos; ante una llave comprometida, retirarla de inmediato y aceptar `TimeUnverifiable`. **[dueño]** con operación (Key Vault).
16. `PREGUNTA ABIERTA:` ¿qué resultado lleva un sobre cuyo **dispositivo tiene registrada una llave que no es un punto de P-256** (`MalformedKey`)? 07 §4.4 no lo prevé; 11a debería impedirlo al registrar la llave. Mientras tanto, 13b devuelve `MalformedKey` sin traducirlo. Recomendación para 13c: una falla del servidor (alerta, sin consumir el elemento), nunca `Rejected`, porque el sobre puede ser legítimo y la culpa es del registro.

### Respuestas técnicas recomendadas 9–16 (26-dic-2026)

Comentario 8092256551 en el PR #546, firmado «asistente autorizado por Eduardo». Son propuestas técnicas para formalizar con la norma antes de exponer el *endpoint*: **no** ratifican ADR-021 ni dan el visto bueno de dispositivos. Ninguna pregunta se da por resuelta.

| Pregunta | Recomendación | Qué se hizo |
|---|---|---|
| 9. `lastSync` fuera del esquema | Mantener estricto lo que da forma, identidad y autenticidad. Para los miembros **auxiliares** de la hora (`lastSync`, `bootId`, `monotonicNs`, sello, fecha del ancla), una lectura tolerante acotada con su propio veredicto de evidencia: estimación sin ancla en revisión, con el JCS y los hashes del árbol recibido intactos. Exige cambiar 03, 06 y 07 y OpenAPI antes de 13c/13e. | Registrada. **El lector estricto de 13b todavía no cumple D18 para un dato auxiliar de hora mal formado**: hoy lo rechaza como `MalformedEnvelope`. 13c/13e no se exponen así. |
| 10. Gramática de `deviceWallClock` | Emisión de apps nuevas: tres decimales, `T` mayúscula, ±14:00. Recepción *offline* tolerante y acotada, con el texto reclamado conservado. Lo que SQL no puede representar va a una ruta de dato temporal en revisión, formalizada antes de 13d; el derivado se cuantiza al milisegundo como en 13a, sin redondeo implícito de SQL. | Aplicada en la nota (`SUPUESTO` 5: subconjunto de RFC 3339 y límites de SQL para 13d). El lector no cambia. |
| 11. Puntos de código | Contar escalares Unicode (JSON Schema 2020-12 §6.3.1) en web, móvil, servidor y OpenAPI; validar aparte el almacenamiento (`nvarchar` cuenta unidades UTF-16) y los límites de UTF-8/JCS. | Coincide con el lector (`SUPUESTO` 6); ya hay pruebas de 280 y 281 con caracteres astrales. Igualar el camino web queda para su bloque. |
| 12. `captureTz` desconocida | No rechazar un hecho autenticado: resolver la zona según RN-001 (coordenada, centro del kiosco, zona declarada resoluble, y la de referencia del contexto solo como respaldo normativo, con `TzInferred` y revisión); nunca grabar una zona falsa. | Coincide con el lector (`SUPUESTO` 7); la resolución es de 13c. |
| 13. v095 | No recortar en silencio un comentario firmado: la app valida 280 escalares antes de firmar. v095 queda como negativo de contrato inmutable; agregar un vector de borde de 280/281 y una sola ruta de vectores documentada. | Coincide: v095 se rechaza y una prueba lo registra; 99 de los 100 positivos pasan el esquema. Los vectores nuevos van al generador del spike, para no romper la copia byte a byte. |
| 14. `breakType` contra `type` | Validar antes de firmar en la app. En una cola ya firmada, conservar el tipo y el hash y llevar el `breakType` efectivo a `null` solo con una regla normativa explícita de inconsistencia en revisión; sin debilitar `CK_Punch_BreakType` ni inferir deducciones. | Registrada para 13c/13d, que no exponen esa ruta hasta formalizarla. |
| 15. Rotación del `timeToken` | Al menos 21 días de verificación (14 d de ancla + 168 h de ventana + margen), parametrizados por operación: la llave nueva emite y la anterior solo verifica. Un sello ya no verificable da estimación sin ancla en revisión, nunca rechazo. Llave comprometida: retirarla de inmediato y alertar. Formato y veredicto versionados en la evidencia, sin guardar el secreto. | Registrada para 13e y operación (Key Vault). El formato de 13b (`SUPUESTO` 14 y 15) se congela antes de emitir y requiere vectores independientes. |
| 16. `MalformedKey` | Falla del servidor: `RetryLater` por elemento (o `503` si falla una dependencia global), sin ACK final, sin consumir el `clientPunchId`, sin `RejectedSubmission` ni `SignatureInvalid`; alerta interna mínima. Una falla inesperada del proveedor criptográfico tampoco es un rechazo final. | **Aplicada en el código:** `EnvelopeSignature.Verify` ya no convierte una `CryptographicException` de `ECDsa.Create` o `VerifyData` en `MalformedKey` o `MalformedSignature`. Con la llave sobre la curva y el DER estricto ya revisados, esa excepción es del servidor y se propaga. `MalformedKey` queda solo para la llave que la revisión demuestra inválida. El `RetryLater` es de 13e. |
| Adicional | El patrón 80–104 de `signature` en 07 descarta DER estrictos válidos cortos (11 a 96 caracteres); alinearlo al dominio del DER estricto. | Aplicada en la nota (`SUPUESTO` 12); el verificador ya acepta 8 a 72 bytes. |

**Contradicciones entre 05, 06, 07 y ADR-021 que encontré** (además de las preguntas 9 a 14):

- **Ruta de los vectores:** 07 §4.3 dice `tests/Jornada.Verifier.Tests/vectors/envelope-v1/`, 11 §3 dice `tests/golden/device-signatures/`, y el spike y ADR-021 §12 usan `tests/vectors/envelope-v1/`. Se siguió al spike, como pedía la tarea.
- **Un vector dorado positivo no cumple 07** (pregunta 13): los vectores y el esquema no salieron de la misma fuente.
- **07 `OffsetDateTime` no tiene longitud, y `ClaimedTimeJcs` de 06 es `varbinary(2000)`:** un reloj con miles de decimales cumpliría 07 y no cabría en 06. El lector lo acota (pregunta 10).
- **`RejectedSubmission` (06) guarda solo metadatos**: un `Rejected` por `MalformedEnvelope` pierde el contenido del marcaje, en tensión con D18 cuando el sobre es de un trabajador real (preguntas 9, 10, 12 y 13).
- **El camino web y el *offline* difieren en lo estricto** (`deviceWallClock`, `captureTz`, `maxLength`): el web devuelve un `400` que el cliente corrige; el *offline* no tiene vuelta, así que aquí se rechaza menos (preguntas 10 a 12).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 07 §4.2, §4.4 (`MalformedEnvelope`) y §7 (`PunchEnvelope`, `EnvelopeTime`, `LastSync`, `EnvelopeEvidence`), 05 §6.2 | `EnvelopeV1Reader`, `EnvelopeV1`, `EnvelopeRefusal` | `A_complete_envelope_is_read_member_by_member`, `An_envelope_with_only_the_required_members…`, las de rango, patrón, `enum`, tipo, miembro ausente o desconocido y versión |
| 05 §5.3 y ADR-021 §3 (perfil de JCS) | `EnvelopeV1Reader.Profile` | `A_number_outside_the_profile…`, `The_profile_is_checked_over_the_whole_envelope…`, `A_negative_zero_is_refused…`, `A_repeated_key_is_refused…`, `A_key_or_a_string_outside_the_profile…`, `A_nesting_deeper…` |
| Invariante 9, ADR-021 §1 (errores sin valores) | `EnvelopeRefusal`, `ToString()` de los registros | `A_refusal_carries_only_the_kind_and_a_path…` (17 sobres hostiles), `Every_path_of_a_refusal…` (35 rutas × 11 valores), `The_envelope_and_its_parts_never_write_their_values` |
| D50, 06 `ClaimedTimeJcs` y `ClaimedTimeJcsSha256`, TST-096 (e) (parte pura), 07 §4.3 (`EnvelopeSha256`) | `EnvelopeV1Reader.Canonical`, `EnvelopeCanonicalForms` | `The_canonical_forms_are_the_JCS…`, `The_claimed_time_keeps_the_text…`, `The_same_time_block_in_another_spelling…`, `The_claimed_time_comes_from_the_time_block_alone…`, `The_longest_time_block…fits…06` |
| RN-007 (entradas), 13a | `EnvelopeV1.ToTrustedTimeInput` | `The_envelope_gives_RN_007_its_clocks…`, `Without_lastSync…`, `A_verdict_that_contradicts…`, `The_extreme_clocks_this_reader_accepts…` |
| SEC-012 (parte del servidor), 07 §4.3 y §4.4 (`SignatureInvalid`), ADR-021 §1 (DER, `s` alta, orden) | `EnvelopeSignature`, `DerEcdsaSignature`, `StrictBase64Url`, `P256` | las 12 de `EnvelopeSignatureTests` (RFC 6979 A.2.5, `s` alta, 21 DER no estrictos, llaves mal formadas, orden) |
| ADR-021 §12, 07 §4.3 (vectores) | todo lo anterior | las 6 de `EnvelopeVectorTests` |
| RN-007 (`ValidTimeToken`), 05 §6.5, 07 §4.1, §4.7 y `ServerTime.timeToken` | `TimeToken` | las 11 de `TimeTokenTests` |

**Sin `[Trait("TST", …)]` ni registro en los *gates*.** SEC-011, SEC-012 y SEC-013 se cubren solo en parte (falta la composición de 13c, la llave registrada de 11a y el *endpoint* de 13e). TST-054 espera un `Rejected` (`SignatureInvalid`) por el lote; TST-096 (e) pide también `jornada-verify` y el acotamiento persistido. 13c (§3) agrega la composición con la llave registrada de 11a; se acreditan en 13e a 13g, con el *endpoint*.

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: 4 clases nuevas en `Sync/` con 265 casos, todos verdes (`EnvelopeV1ReaderTests` 226, `EnvelopeSignatureTests` 22, `EnvelopeVectorTests` 6, `TimeTokenTests` 11), más los auxiliares de `EnvelopeFixtures`. El proyecto completo pasa de 647 a 912.
- **Vectores:** los 100 positivos dan JCS y `envelopeSha256` byte a byte, `ClaimedTimeJcs` y firma `Valid`. 99 se leen; v095 se rechaza por `maxLength` (pregunta 13). El texto crudo de los 100 no es ya canónico, así que la reconstrucción no es vacía. Los 23 negativos dan el veredicto de la referencia en la capa de firma: 7 `InvalidSignature`, 11 `MalformedSignature` y 2 llaves (`key-point-not-on-curve` → `MalformedKey`; `key-wrong-curve` lo detiene el sustituto del JWK); los 3 fuera de perfil los rechaza `Jcs`. Por el lector y el verificador juntos, ninguno es válido: el flotante, el entero inseguro, la clave no ASCII y el miembro agregado los rechaza el lector, cada uno en su ruta. El verificador de Python del spike, corrido aparte sobre la copia, coincide en los 123 casos.
- **Firma:** las respuestas conocidas de RFC 6979 A.2.5 («sample», con `s` alta, y «test»); la `s` alta y su gemela baja; otro mensaje u otra llave; cada miembro firmado alterado; el orden de los miembros y los escapes no importan; 10 textos que no son base64url estricto y la firma nula; 21 DER no estrictos (P1363, BER, bytes de más, enteros no mínimos o negativos, `r` o `s` = 0 o n…); 6 llaves mal formadas; el orden llave → formato → criptografía; la ida y vuelta de base64url para longitudes de 0 a 40.
- **Sello:** la respuesta conocida calculada con la biblioteca estándar de Python (`hmac`, `hashlib`, `base64`); otro dispositivo; ±1 ms; un instante fuera de milisegundos enteros; 15 textos inválidos; la rotación con dos llaves y la llave retirada; llaves cortas o ausentes; el ancla de un sobre leído que llega a RN-007 como `Valid`; los sellos sintéticos de los vectores, bien formados pero `Invalid`. Un lazo determinista con semilla fija (13, 200 rondas) sustituye a CsCheck, que no está en el repositorio: sella y verifica, y cualquier cambio de un símbolo, del dispositivo o de 1 ms lo invalida.
- `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42, verdes.

### Mutaciones manuales

Treinta y cinco, cada una aplicada sola, compilada, probada contra el proyecto completo y revertida. Se compiló sin `TreatWarningsAsErrors` para que una advertencia causada por la propia mutación (código inalcanzable, `CA1822`) no la detuviera (10, 11, 12 y 17). Sobreviven cuatro, sin quitar código: la 2 es equivalente (con 72 bytes como máximo, `der[1] = longitud − 2` ya es menor que `0x80`; se conserva como en la referencia, para que el rechazo de la forma larga no dependa del tope); la 10 y la 11 son dos guardas que se cubren entre sí, y juntas mueren (12); la 30 solo cambia el tiempo, que una prueba unitaria no mide.

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | Bytes después de la `SEQUENCE` aceptados (`!=` → `>`) | `DerEcdsaSignature.IsStrict` | 1 |
| 2 | Longitud de forma larga aceptada (sin `der[1] >= 0x80`) | `IsStrict` | 0 (equivalente) |
| 3 | `INTEGER` no mínimo aceptado | `ReadInteger` | 3 |
| 4 | `INTEGER` negativo aceptado | `ReadInteger` | 1 |
| 5 | `r` o `s` igual a n aceptado (`<` → `<=`) | `InScalarRange` | 4 |
| 6 | `r` o `s` igual a 0 aceptado | `InScalarRange` | 3 |
| 7 | Solo `s` baja | `IsStrict` | 6 |
| 8 | El formato antes que la llave | `EnvelopeSignature.Verify` | 1 |
| 9 | Sin DER estricto (solo la BCL) | `Verify` | 5 |
| 10 | Base64url sin la recodificación | `StrictBase64Url.Decode` | 0 (la cubre 11) |
| 11 | Base64url sin revisar el alfabeto | `Decode` | 0 (la cubre 10) |
| 12 | Las dos juntas | `Decode` | 6 |
| 13 | Llave fuera de la curva aceptada | `P256.IsPublicKey` | 2 |
| 14 | Un `.` ya no es flotante (solo `e` y `E`) | `Profile.Integer` | 11 |
| 15 | `-0` aceptado | `Profile.Integer` | 2 |
| 16 | 2^53 como entero seguro | `MaxSafeInteger` | 2 |
| 17 | Sin `additionalProperties: false` en ningún objeto | `Schema.OnlyKnown` | 8 |
| 18 | Sin `additionalProperties: false` en la raíz | `Schema.Envelope` | 3 |
| 19 | `v` después de los miembros desconocidos | `Schema.Envelope` | 4 |
| 20 | El nombre de una clave desconocida en la ruta | `Profile.Object` | 6 |
| 21 | Clave repetida: gana la última | `Profile.Object` | 6 |
| 22 | Sustituto suelto ignorado | `Profile.Unescape` | 6 |
| 23 | `ClaimedTimeJcs` del sobre completo | `EnvelopeV1Reader.Canonical` | 4 |
| 24 | `maxLength` en unidades UTF-16 | `CodePoints` | 1 |
| 25 | Desplazamiento de ±18:00 rechazado (`>` → `>=`) | `ParseDateTime` | 4 |
| 26 | Instante de 07 sin la ida y vuelta (`24:00`) | `ParseInstant` | 2 |
| 27 | El traductor no revisa el veredicto | `ToTrustedTimeInput` | 1 |
| 28 | Solo cuenta la última llave (`\|=` → `=`) | `TimeToken.Verify` | 1 |
| 29 | Se comparan 16 bytes | `TimeToken.Verify` | 2 |
| 30 | Comparación que no es de tiempo constante (`SequenceEqual`) | `TimeToken.Verify` | 0 (mismo resultado) |
| 31 | HMAC sin el `deviceId` | `TimeToken.Message` | 5 |
| 32 | HMAC sin el instante | `TimeToken.Message` | 4 |
| 33 | HMAC sin la etiqueta | `TimeToken.Message` | 2 |
| 34 | Un instante fuera de milisegundos enteros verifica | `TimeToken.Verify` | 1 |
| 35 | La cadena vacía es `Missing` | `TimeToken.Verify` | 1 |

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode` y `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.TimeTracking.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 912, 241 y 42 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 15 archivos `.cs` nuevos: sin cambios.
- `python3 tools/check_banned_packages.py`, `check_rf_tests.py` y `check_sec_tests.py`: OK. `check_conventional_commits.py`: ver el cuerpo del PR.
- `check_jcs_with_python.py` del spike (biblioteca estándar de Python), corrido desde fuera del repositorio sobre la copia: los 100 positivos y los 23 negativos coinciden.
- Fusión con la revisión de 13a (`51dfffe0`) hecha en esta rama: sin conflictos en el código; en esta nota chocó solo el párrafo de *rollback* de §1, justo antes de §2, y se conservó el de 13a. Después de la fusión, `Jornada.Modules.TimeTracking.Tests` da 998 correctas (733 de 13a + 265 de 13b).
- Sin pruebas de integración ni migración: la parte no toca SQL. `openapi/v1.json` sin cambios (no hay *endpoints*). Sin paquetes nuevos.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **07 §4.3, 11 §3 y ADR-021 §12:** una sola ruta para los vectores del sobre.
- **07 §7 `OffsetDateTime`:** un patrón con el número de decimales, el rango del desplazamiento y sin segundo 60, acotado por el `varbinary(2000)` de 06 (pregunta 10).
- **07 §7:** decir que `maxLength` cuenta puntos de código (o unidades UTF-16) e igualar el camino web (pregunta 11); si `captureTz` debe resolverse (pregunta 12); la relación entre `breakType` y `type`, como el `CHECK` de 06 (pregunta 14).
- **07 §4.4 y 03 RN-007:** qué pasa con un `lastSync` que no cumple el esquema (pregunta 9) y con una llave registrada inválida (pregunta 16).
- **07 §4.1 y `ServerTime.timeToken`:** los bytes exactos del mensaje del sello (etiqueta, forma del `deviceId` y del instante, separador) y la política de traslape de `time-token-v{n}` (§2 `SUPUESTO` 14 y pregunta 15).
- **07 §7 `PunchSubmission.signature`:** alinear el patrón al dominio del DER estricto, de 11 a 96 caracteres (§2 `SUPUESTO` 12 y respuesta adicional).
- **03, 06 y 07 (respuestas recomendadas 9, 10, 14 y 16):** la lectura tolerante de los miembros auxiliares de la hora con su veredicto de evidencia; la ruta de dato temporal en revisión para lo que SQL no representa; la regla de `breakType` inconsistente en una cola firmada; `MalformedKey` y las fallas del proveedor criptográfico como `RetryLater`, no como `Rejected`.
- **07 §4.1 y operación (respuesta 15):** al menos 21 días de verificación al rotar la llave del `timeToken`, y el formato y el veredicto versionados en la evidencia.
- **Vectores del spike:** regenerar v095 con un comentario de hasta 280 caracteres, o documentar que la app corta antes de firmar (pregunta 13).
- **ADR-021:** ratificación del dueño del formato DER (§1 del ADR) y fusión del ADR a `main`.

### Rollback

Revertir los *commits* de 13b: son archivos nuevos que nada usa todavía (código en `Domain/Sync`, pruebas en `Sync/`, los vectores en `tests/vectors/envelope-v1/`, el enlace del `.csproj` de pruebas y esta sección). Sin esquema, *endpoints*, configuración ni llaves.

## 3. Composición pura (parte 13c)

Todo es código puro dentro del módulo TimeTracking, `internal`, en `Domain/Sync`: sin EF, sin ASP.NET, sin reloj, *logs*, Key Vault ni base de datos. Los dispositivos, las llaves del `timeToken`, el recibo y los hechos de la secuencia llegan como argumentos, y el canonicalizador también. Nada lo usa ni lo expone todavía: 13e lo llama desde el *endpoint*. Compone sin repetir su lógica 13a (`TrustedTimeCalculator`, `OfflineDetectors`), 13b (`EnvelopeV1Reader`, `EnvelopeSignature`, `TimeToken`, `ToTrustedTimeInput`), 11a (`DeviceStatusMachine.AtCapture`, `DeviceAttestation.OfflineWindow`, `DeviceBinding.Signals`) y BLK-F1-006 (`RiskSignals`, `InitialStatus.Decide`).

**11a viene del PR #542** (rama `claude/zen-allen-pvdzkc`, sin fusionar a `main`), fusionado sin cambios en esta rama en `7c1b626d`: `Domain/Devices/{DeviceAttestation,DeviceBinding,DeviceChallenge,DevicePublicKey,DeviceStatusMachine}.cs`, sus pruebas en `Devices/` y la nota `blk-f1-011-vinculacion-de-dispositivo.md`. No son de esta parte y se revisan en #542; si #542 cambia antes de fusionarse, esta rama se vuelve a fusionar con él.

**Tamaño:** 1 006 líneas de código y pruebas: 420 de código en 2 archivos (`SubmissionOutcome.cs`, 215, con las entradas y los resultados; `SubmissionValidation.cs`, 205, con la validación y RN-144; con sus comentarios de documentación) y 586 de pruebas en `Sync/SubmissionValidationTests.cs`, más esta sección. Medido contra `origin/blk/f1-013-sobre-y-firma` sin los archivos de 11a (1 335 líneas de código y pruebas y 161 de su nota).

| Qué | Dónde | Cómo |
|---|---|---|
| Entradas | `Domain/Sync/SubmissionOutcome.cs` | `SyncItem` (los bytes del sobre como llegaron y la firma); `DeviceSnapshot` (tenant, trabajador vinculado, las dos coordenadas de la llave registrada, `Status`, `RevokedAt`, los `BoundDeviceFacts` de 11a con `BoundAt`, `LastClockOffsetMs` y `SyncPolicy`); `SyncPolicy` (`ClockSkewThreshold`, `OfflineMaxWindowHours`, `ReviewThresholds`); `SubmissionContext` (tenant del canal, trabajador del usuario del *token*, recibo, llaves del `timeToken` y `DeviceSequenceFacts`). El `ToString()` de `SyncItem`, de `DeviceSnapshot` y de `SubmissionContext` da solo el nombre del tipo. |
| Resultados | `SubmissionOutcome` | Jerarquía cerrada (constructor privado, como `PunchDecision`): `Rejected` (cuatro motivos), `Attempt` (`DeviceRevokedBeforeCapture`), `NotBoundAtCapture`, `Candidate` y `ServerFault` (`MalformedKey`, `KioskSyncUnavailable`). Su `ToString()` está sellado y da solo el nombre del resultado. |
| Validación | `Domain/Sync/SubmissionValidation.cs` | `Validate(item, devices, context, canonicalJson)`: los ocho pasos de 10 §6 en orden; el primero que decide gana. (1) `EnvelopeV1Reader.TryRead` → `MalformedEnvelope`. (2) `kioskIdentification` → `ServerFault(KioskSyncUnavailable)`; sin `deviceId` o con uno desconocido → `UnknownDevice`. (3) `EnvelopeSignature.Verify` con la llave registrada: `MalformedKey` → `ServerFault`; `InvalidSignature` o `MalformedSignature` → `SignatureInvalid`. (4) Otro tenant → `TenantMismatch`; un `employeeId` del sobre o un usuario del *token* que no son el trabajador vinculado → `DeviceMismatch` y revisión forzada. (5) El veredicto del sello con el dispositivo autenticado, `ToTrustedTimeInput(capturedOffline: true, …)` y `Compute(…, PlatformMaxAnchorAge, umbral)`. (6) `AtCapture` a la hora confiable: revocado antes → `Attempt`; antes del vínculo, probado por el recibo → `NotBoundAtCapture`; solo por la estimación → revisión forzada; revocado después → `DeviceRevokedAfterCapture`. (7) `OfflineDelayExceeded` contra la `OfflineWindow` de 11a, y `DeviceBinding.Signals`. (8) `DeviceSequence`. Después, el `breakType` efectivo y la zona declarada. |
| RN-144 | `SubmissionValidation.Decide` | `Decide(candidate, reject, employmentInForce, verification, pendingOverdue, pathSignals)` → `SyncDecision(PunchDecision, señales)`. Une las señales del candidato y las del camino del marcaje con `RiskSignals.OnePerCode` (las del candidato primero), llama a `InitialStatus.Decide` con los umbrales del candidato y, si `ForcedReview` no es `None`, lleva a `UnderReview` un `Record` que salió `Valid`. No repite la decisión: un intento sigue siendo intento. |

### Decisiones y `SUPUESTO:`

Esta lista se numera aparte de las de §1 y §2; se cita como «§3 `SUPUESTO` n».

1. `SUPUESTO:` **una función pura con todo como argumento.** `Validate(item, devices, context, canonicalJson)` recibe el elemento como llegó (los bytes de `items[i].envelope` y la firma); los dispositivos del lote ya cargados por su id, de cualquier tenant, para distinguir `TenantMismatch` de `UnknownDevice` (una consulta por lote); el contexto del lote, y el canonicalizador (§2 `SUPUESTO` 1). No hay reloj: el recibo llega en el contexto.
2. `SUPUESTO:` **`DeviceSnapshot` lleva las coordenadas de la llave, no un `DevicePublicKey`.** `DevicePublicKey` de 11a solo existe sobre la curva, así que con él `MalformedKey` sería inalcanzable; una fila de `EmployeeDevice` corrupta sí puede llegar, y 13b la detecta. `BoundAt` sale de `BoundDeviceFacts`, una sola fuente. Las políticas (`SyncPolicy`) son las del trabajador vinculado, y las resuelve quien llama (pregunta 25).
3. `SUPUESTO:` **13e lee y escribe los hechos de la secuencia dentro de la transacción del marcaje, serializados por dispositivo** (respuesta 4). `DeviceSequenceFacts` trae `LastDeviceSeq` ya actualizado con los elementos anteriores del lote y una función `UsedByAnotherPunch(seq, clientPunchId)` que responde, sin E/S, con datos que quien llama ya tiene (capturas antiguas y elementos anteriores del lote): la secuencia se conoce solo después de leer el sobre. Un lote es de un solo dispositivo (07 §4.2), y el `EmployeeDeviceMismatch` de un sobre de otro dispositivo lo decide 13e antes de llamar.
4. `SUPUESTO:` **cinco resultados, y solo `Rejected` rechaza.** `Rejected` lleva las columnas de 06 `RejectedSubmission` que no son datos personales en claro (`ClientPunchId`, `ClaimedEmployeeId`, `ClaimedDeviceId`, `EnvelopeSha256`), todas nulas para un sobre mal formado (§2 `SUPUESTO` 13), y nunca valores del sobre. `Attempt` y `NotBoundAtCapture` llevan el sobre autenticado, el trabajador vinculado, el dispositivo y la hora confiable. `Candidate` lleva además el estado del vínculo, las señales, `SubmittedByAnotherWorker`, el `DeviceSeqCheck` (con el máximo y `RaisesSecurityEvent`), la revisión forzada, el `breakType` efectivo, la zona declarada resoluble y las políticas. `ServerFault` no consume el elemento: 13e responde `RetryLater` (respuesta 16).
5. `SUPUESTO:` **un sobre de kiosco (`kioskIdentification`) es `ServerFault(KioskSyncUnavailable)`, antes de buscar el dispositivo.** RN-151 y 05 §7.4 atribuyen ese marcaje al trabajador que el kiosco identificó y lo verifican con la llave del kiosco. TimeTracking no tiene la entidad del kiosco (está en Organization; su bloque es BLK-F1-024), y tratarlo como el de un teléfono lo atribuiría al dueño del dispositivo. Rechazarlo perdería un marcaje real (D18). Pregunta 20.
6. `SUPUESTO:` **un sobre sin `deviceId` es `UnknownDevice`.** 07 admite `deviceId` nulo (kiosco o web), pero en la sincronización de un teléfono no hay entonces llave con que verificar ni a quién atribuirlo.
7. `SUPUESTO:` **la llave se revisa antes que la firma** (13b): una llave registrada que no es un punto de P-256 es `ServerFault(MalformedKey)` aunque la firma sea mala o el tenant sea otro. `InvalidSignature` y `MalformedSignature` son el `SignatureInvalid` de 07 §4.4 (§2 `SUPUESTO` 9).
8. `SUPUESTO:` **sin una llave vigente del `timeToken`, un sello presente es `Invalid`** (estimación sin ancla, `TimeUnverifiable`, en revisión), no `Missing` ni una falla: mientras no exista la llave, `GET /time` da `timeToken: null` (BLK-F1-006), así que ningún sello presente puede ser del servidor. Un sello nulo, o un sobre sin `lastSync`, es `Missing`. Una falla de Key Vault no llega aquí: es un `503` del lote en 13e. El sello se verifica con el `deviceId` del dispositivo cuya llave verificó la firma (§2 `SUPUESTO` 17).
9. `SUPUESTO:` **`TenantMismatch` va después de la firma**: un sobre falso que nombra un dispositivo de otro tenant sale `SignatureInvalid` y no revela nada; solo una firma genuina de un dispositivo de otro tenant dice `TenantMismatch`. Con RLS, 13e tiene que leer el tenant del dispositivo con una consulta que vea otros tenants (solo el `TenantId`, sin otros datos ajenos); si no, el resultado será `UnknownDevice`. El motivo no existe en 06 ni en 07 (pregunta 17).
10. `SUPUESTO:` **un `employeeId` del sobre distinto del trabajador vinculado no rechaza.** 07 §4.3 exige que sean iguales, y 03, 06 y 07 solo tienen para eso el rechazo `EmployeeDeviceMismatch`; 10 §3 dice que la identidad es la vinculación y que ningún otro motivo rechaza. Como cambia el resultado, se sigue 10 §10: el marcaje es del trabajador vinculado, con `DeviceMismatch` (`Medium`, ya en 06 §3.6.1; sin código nuevo, D35) y siempre en revisión (`ReviewCause.EmployeeMismatch`). Un `employeeId` nulo no dice nada. Pregunta 18.
11. `SUPUESTO:` **el *token* de otro usuario se acepta, en revisión.** 10 §3 lo acepta («se acepta igual») y pide guardar `SubmittedByUserId`; 07 §4.3 exige que el empleado del *token* sea el del dispositivo. Por la misma razón que el `SUPUESTO` 10: el marcaje es del trabajador vinculado, `SubmittedByAnotherWorker` lo marca para que 13e guarde quién lo envió, con `DeviceMismatch` y siempre en revisión (`ReviewCause.SubmittedByAnotherWorker`). Un usuario sin registro de empleado cuenta como otro. Si los dos hechos se juntan, una sola señal. Pregunta 19.
12. `SUPUESTO:` **la revocación y el vínculo se juzgan a la hora confiable, al pie de la letra** (11a): revocado en ese instante o antes → `Attempt` (`DeviceRevokedBeforeCapture`) con la hora confiable; después → `DeviceRevokedAfterCapture`. Antes del vínculo (respuesta 10 de BLK-F1-011), solo lo prueba lo que el servidor observó. La única cota superior verificable de una captura es el recibo (`Bound.NotAfter`, RN-007), así que `NotBoundAtCapture` sale solo si el recibo es anterior a `BoundAt`. Si solo la estimación cae antes, el marcaje se conserva con revisión forzada (`EstimateBeforeBinding`), sin señal nueva ni ajuste de la hora. `NotBoundAtCapture` es un resultado propio y no un `AttemptReason`, porque `DeviceNotBoundAtCapture` todavía no está en 06. Preguntas 21 y 22.
13. `SUPUESTO:` **la zona declarada se conserva solo si la base de zonas la conoce** (`JornadaTzdb.Provider.GetZoneOrNull`, la misma búsqueda exacta que el camino en línea); si no, `DeclaredCaptureTz` es nulo, y el sobre conserva el texto (D50). No existe un resolvedor puro de coordenadas a zona (el camino en línea consulta municipios en la base), así que el resto de RN-001 es de 13e; nunca se graba una zona falsa (respuesta 12). Pregunta 24.
14. `SUPUESTO:` **un `breakType` en un tipo que no es `BreakStart` no se guarda**: `EffectiveBreakType` nulo, el tipo, el sobre y su hash intactos, y revisión forzada (`BreakTypeMismatch`). Así nunca se escribe lo que el `CHECK` de 06 rechaza y no se rechaza un marcaje firmado. Un `BreakStart` sin `breakType` se conserva sin revisión, como admiten el `CHECK` del código y el camino web. Es la salida conservadora de la respuesta 14 mientras no haya regla normativa, y no se expone antes. Pregunta 23.
15. `SUPUESTO:` **la ventana *offline* es la del dispositivo**: `DeviceAttestation.OfflineWindow(TrustedKeyStorage, OfflineMaxWindowHours)` (con una llave de software, 24 h como máximo), sobre la demora exacta de 13a. Las señales del dispositivo vinculado salen de `DeviceBinding.Signals` a la hora confiable.
16. `SUPUESTO:` **`deviceSeq` va al final y solo para candidatos.** Un `Attempt` o un `NotBoundAtCapture` se detienen antes del paso 8 y no calculan el máximo (pregunta 26). Un `deviceSeq` nulo no da nada y no pregunta por la repetición (13a).
17. `SUPUESTO:` **las señales van en el orden de los pasos, cada código una vez** (`RiskSignals.OnePerCode`), y todas son de 06 §3.6.1 (D35): `DeviceMismatch`, `TimeUnverifiable`, `ClockSkewExceeded` (`Medium` *offline*), `DeviceRevokedAfterCapture`, `OfflineDelayExceeded`, `WeakKeyStorage`, `DeviceIntegrityFailed`, `NewDevice` y `SequenceGap`.
18. `SUPUESTO:` **RN-144 se aplica una sola vez, con todas las señales** (`Decide`). Las de la validación van primero, y `OnePerCode` se queda con la más severa de cada código, así que el `ClockSkewExceeded` *offline* (`Medium`) gana al de en línea (`Info`) si el camino lo trajera; aun así, el camino no debe pasar su desfase en línea. La revisión forzada solo sube un `Valid` a `UnderReview`: no toca la justificación ni el puntaje, y un intento sigue siendo intento.
19. `SUPUESTO:` **unos hechos incoherentes lanzan, y la excepción sube**: un recibo fuera de milisegundos enteros, un dispositivo no activo sin `RevokedAt` o revocado antes de su vínculo (`AtCapture`), una decisión de RR. HH. incoherente (`DeviceBinding.Signals`), una ventana fuera de 1 a 168 h, una llave del `timeToken` corta. Son fallas del servidor, nunca un rechazo (§2 `SUPUESTO` 1); 13e responde `RetryLater` o `503`.
20. `SUPUESTO:` **no se expone mientras el lector de `lastSync` siga estricto** (respuesta 9): un miembro auxiliar de la hora mal formado todavía es `MalformedEnvelope`, que D18 no permite para un marcaje real.

### Preguntas abiertas

La numeración sigue a la de §2.

17. `PREGUNTA ABIERTA:` ¿**`TenantMismatch`** es un motivo de rechazo, y cómo se guarda? 10 §6 lo pide, pero no está en 06 `RejectedSubmission.Reason` ni en 07 §4.4, que tiene `EmployeeDeviceMismatch` (el `deviceId` del lote distinto del del sobre, 07 §4.2). Mientras tanto, el resultado puro lo distingue y 13e decide. Recomendación: responder al cliente `UnknownDevice` (no revela que el dispositivo existe en otro tenant), guardar `TenantMismatch` en la fila del tenant del canal sin datos del otro y agregarlo a 06 y 07.
18. `PREGUNTA ABIERTA:` ¿un **`employeeId` del sobre distinto del trabajador vinculado** rechaza (`EmployeeDeviceMismatch`, 07 §4.3 y §4.4) o se conserva? Mientras tanto, según 10 §10: aceptado para el trabajador vinculado, en revisión, con `DeviceMismatch` (§3 `SUPUESTO` 10). Rechazarlo pierde el marcaje (D18), que el dispositivo vinculado firmó.
19. `PREGUNTA ABIERTA:` ¿el **marcaje enviado con el *token* de otro usuario** va siempre a revisión? 10 §3 lo acepta citando RF-VER-013 CA2, cuyo texto en 02 habla de los marcajes pendientes de un dispositivo revocado; 07 §4.3 pide que el empleado del *token* sea el del dispositivo. Mientras tanto, según 10 §10: aceptado, con `DeviceMismatch` y en revisión (§3 `SUPUESTO` 11). Si el dueño confirma que basta con guardar `SubmittedByUserId`, se quitan la señal y la revisión en una línea.
20. `PREGUNTA ABIERTA:` ¿por dónde se sincronizan los **sobres de kiosco**? Mientras tanto, `ServerFault(KioskSyncUnavailable)`: 13e respondería `RetryLater` y la cola del kiosco esperaría sin fin. Recomendación: un camino propio con la llave del kiosco (BLK-F1-024) antes de que un kiosco sincronice; hasta entonces, la app del kiosco no los envía a `/sync/punches`.
21. `PREGUNTA ABIERTA:` ¿la **revocación se juzga con una estimación sin ancla**? Con el reloj del dispositivo como única hora, uno atrasado hace que un marcaje posterior a la revocación parezca anterior (candidato con `DeviceRevokedAfterCapture`), y uno adelantado convierte en intento un marcaje honesto. 10 y 11a dicen «a la hora confiable»; mientras tanto, al pie de la letra (§3 `SUPUESTO` 12). La alternativa es el criterio del vínculo: solo una cota del servidor decide, y la estimación lleva a revisión.
22. `PREGUNTA ABIERTA:` ¿qué guarda 13e para **`NotBoundAtCapture`**? El motivo propuesto `DeviceNotBoundAtCapture` (respuesta 10 de BLK-F1-011) no está en 06 `PunchAttempt.Reason`, así que 13e no puede guardarlo antes del PR de docs. Con el recibo como única cota, solo ocurre si el vínculo es posterior al recibo (una fila de vínculo con fecha futura). Recomendación: agregar el motivo a 06 y, mientras tanto, `RetryLater` con alerta.
23. `PREGUNTA ABIERTA:` ¿un **`BreakStart` sin `breakType`** es válido? El `CHECK` de 06 (DDL) exige un `breakType` con `BreakStart`; el `CK_Punch_BreakType` del código y el camino web lo admiten. ¿Y se formaliza la regla de §3 `SUPUESTO` 14 (otro tipo con `breakType`: nulo y en revisión), que la respuesta 14 pide como regla normativa explícita?
24. `PREGUNTA ABIERTA:` ¿en qué **orden resuelve 13e la zona** (RN-001)? RN-001 dice coordenadas → centro del kiosco → dispositivo y, si no, la de referencia con `TzInferred`; el camino en línea toma la declarada y la sustituye por la del municipio de las coordenadas. ¿Una zona inferida va a revisión, o basta con `TzInferred`?
25. `PREGUNTA ABIERTA:` ¿con las **políticas de qué instante** se juzga un marcaje tardío (umbral de desfase, ventana, umbrales de RN-144)? Mientras tanto, con las del trabajador vinculado que quien llama resuelve al recibir. Una política cambiada entre la captura y la sincronización (hasta 168 h después, o más) cambiaría el estado.
26. `PREGUNTA ABIERTA:` ¿un **intento actualiza `LastDeviceSeq`**? La respuesta 4 pide actualizar el máximo con los envíos atribuibles, y un intento lo es, pero el orden de 10 se detiene en la revocación, antes de `deviceSeq`. Recomendación: que 13e llame también a `OfflineDetectors.DeviceSequence` para los intentos, solo para el máximo y `Repeat`, sin agregar señales al intento.

### Contradicciones y huecos

- **10 §4.3 lista `DeviceRevokedBeforeCapture` entre los rechazos**; 05 §7.1 (paso 1), 06 `PunchAttempt` y 07 §4.4 (`AttemptRecorded`) lo hacen un intento atribuible. Se siguió a 05, 06 y 07.
- **10 cita RF-VER-013 CA2 para aceptar el *token* de otro trabajador**; el CA2 de 02 habla de los marcajes pendientes de un dispositivo revocado. Los dos tienen prueba con ese nombre (pregunta 19).
- **07 §4.3 (el trabajador del dispositivo, el del sobre y el del *token* son el mismo) contra 10 §3 (la identidad es la vinculación)**; se aplicó 10 §10 (preguntas 18 y 19).
- **`TenantMismatch` (10 §6) no está en 06 ni en 07** (pregunta 17).
- **`CK_Punch_BreakType`: el de 06 (DDL) exige `breakType` con `BreakStart`; el del código lo admite nulo** (pregunta 23).
- **05 §7.1 (paso 6) cuenta «dispositivo no vinculado» entre los detectores**, pero 06 §3.6.1 no tiene señal para eso (D35) y BLK-F1-011 propone un motivo de intento. Aquí la estimación antes del vínculo es revisión forzada sin señal, y la prueba del recibo es `NotBoundAtCapture` (pregunta 22).
- **RN-001 (la zona del dispositivo como tercera opción) contra el camino en línea** (la del municipio gana a la declarada) (pregunta 24).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 10 BLK-F1-013 §3 y §6 (orden), 05 §6.2 y §7.1 (paso 1) | `SubmissionValidation.Validate` | `An_envelope_that_fails_several_checks_gets_the_first_one_in_the_order_of_10` (6 casos) |
| 07 §4.4 (`MalformedEnvelope`, `UnknownDevice`, `SignatureInvalid`), 10 §6 (`TenantMismatch`), 06 `RejectedSubmission` | `Rejected`, pasos 1 a 4 | `An_envelope_that_is_not_one_of_version_1…` (3), `A_device_the_server_does_not_know_or_none_at_all…`, `A_signature_that_is_malformed_or_does_not_verify…` (5), `A_genuine_signature_of_a_device_of_another_tenant…` |
| Respuesta 16 (`MalformedKey`); RN-151 y 05 §7.4 (kiosco) | `ServerFault` | `A_registered_key_off_the_curve_is_a_fault_of_the_server…`, `An_envelope_of_a_kiosk_is_never_rejected…` |
| RN-007, CP-30, RF-MAR-007 CA1, RN-144, **TST-030** | pasos 5 y `Decide` | `RF_MAR_007_CA1_CP_30_…`, `CP_30_with_a_reboot_in_between…` (`[Trait("TST", "TST-030")]`) |
| RN-007 (`ValidTimeToken`), §2 `SUPUESTO` 17, `LastClockOffsetMs` | `Verdict`, paso 5 | `The_seal_of_the_anchor_is_checked_for_the_authenticated_device…` (7), `Without_an_anchor_the_offset_the_server_measured…` |
| 10 §3 (identidad), 07 §4.3, 10 §10 | paso 4 | `RF_VER_013_CA2_the_token_of_another_user…` (2), `An_employeeId_of_another_worker_in_the_envelope…` |
| 05 §7.1 (paso 1), 06 `PunchAttempt`, RF-VER-013 CA2, 11a `AtCapture`, respuesta 10 de BLK-F1-011 | paso 6 | `A_device_revoked_at_or_before_the_trusted_instant…` (2), `RF_VER_013_CA2_a_device_revoked_after_the_capture…`, `A_receipt_before_the_binding…`, `An_estimate_alone_before_the_binding…` |
| RN-008, D25, RF-MAR-006 CA2, 05 §6.6, 11a `OfflineWindow` y `DeviceBinding.Signals` | paso 7 | `The_delay_passes_the_offline_window_of_the_device` (7), `RF_MAR_006_CA2_…`, `The_signals_of_the_steps_come_in_their_order_each_once` |
| 05 §6.2, 08 F08, respuesta 4 | paso 8 | `The_sequence_is_checked_against_the_facts_the_caller_serialized` (7) |
| 06 `CK_Punch_BreakType`, respuesta 14 | `EffectiveBreakType` | `A_breakType_goes_only_with_a_BreakStart…` (5) |
| RN-001, respuesta 12 | `DeclaredCaptureTz` | `A_declared_zone_is_kept_only_when_the_time_zone_database_knows_it` (3) |
| RN-143, RN-144 | `Decide` | `RN_144_joins_the_signals_of_the_path_each_code_once…` y las de los pasos 4, 6 y 7 |
| Invariante 9 | `ToString()` | `An_outcome_and_what_comes_in_write_only_the_name_of_their_type` |

**TST-030 se acredita aquí**, con `[Trait("TST", "TST-030")]` en las dos pruebas de CP-30. Las dos van por `Validate` y `Decide` desde un sobre firmado de verdad y un sello hecho con `TimeToken.Seal`. Sin reinicio, la hora confiable es 10:00:00 local, con `ClockSkewExceeded` (1 800 s), y queda `UnderReview`. Con otro `bootId`, `TimeUnverifiable`, también en revisión. No hay registro de TST en los *gates*, y esta parte no agrega nada a `implemented-rf.txt` ni a `implemented-sec.txt`. RF-MAR-006 CA2, RF-MAR-007 CA1 y RF-VER-013 CA2 tienen pruebas nombradas solo de su parte pura; se registran cuando el *endpoint* las cubra (13e a 13g). SEC-011 a SEC-013 siguen en parte: falta el *endpoint*.

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: una clase nueva, `Sync/SubmissionValidationTests`, con 27 pruebas y 64 casos, todos verdes. El proyecto completo pasa de 1 111 a 1 175.
- **Sobres firmados de verdad:** cada sobre sale de una plantilla JSON, se canonicaliza con `Jcs` como en 13b y se firma en DER con una llave P-256 de `ECDsa` (`TestDeviceKey`); la llave registrada se lee del JWK con `DevicePublicKey` de 11a. El sello del ancla se hace con `TimeToken.Seal`.
- **Qué cubre:** los cuatro rechazos (y que no llevan nada del sobre, o solo sus ids y su hash); las dos fallas del servidor, con cualquier firma o tenant; el intento con la revocación igual a la captura o 1 ms antes; `NotBoundAtCapture` con el recibo 1 ms antes del vínculo y la revisión forzada con el recibo igual al vínculo; cada señal de los pasos (`DeviceMismatch`, `TimeUnverifiable`, `ClockSkewExceeded`, `DeviceRevokedAfterCapture`, `OfflineDelayExceeded` en 72 h, 168 h, 24 h de la llave de software y una ventana de 12 h, `WeakKeyStorage`, `DeviceIntegrityFailed`, `NewDevice`, `SequenceGap` por hueco, por atraso, por igual y por repetición, con el evento de seguridad); el orden de los pasos (el primero que falla gana) y el de las señales; las anclas (sin `lastSync`, sello nulo, llave retirada, otro dispositivo, sin llave vigente, dos llaves); el desfase medido sin ancla y la acotación al recibo; el `breakType` efectivo; la zona declarada; RN-144 con señales del camino, un empleo no vigente, un QR falso y una regla fallida; los `ToString()`.
- `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: verdes (ver «Comandos y evidencia»).

### Mutaciones manuales

Treinta y tres, cada una aplicada sola sobre `SubmissionValidation.cs`, compilada, probada contra el proyecto completo y revertida; la columna dice cuántos casos fallaron. Todas mueren. La 19 no compiló en su primera forma (un nombre repetido) y se rehízo con otro nombre. La 33 sobrevivió con los datos de la prueba de RN-144, porque `OnePerCode` conserva el primer lugar de cada código y la mayor severidad; se cambió el orden de las señales del camino en esa prueba y ahora muere. La 5 y la 6 se repitieron sobre la versión final del paso 4.

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | Sin la falla del kiosco | paso 2 | 1 |
| 2 | Tenant: `!=` → `==` | paso 4 | 49 |
| 3 | `MalformedKey` como `SignatureInvalid` | paso 3 | 1 |
| 4 | `MalformedSignature` ya no rechaza | paso 3 | 3 |
| 5 | `employeeId`: `!=` → `==` | paso 4 | 12 |
| 6 | Sin `ReviewCause.EmployeeMismatch` | paso 4 | 4 |
| 7 | Sin llave vigente, el sello es `Missing` | `Verdict` | 1 |
| 8 | `capturedOffline: false` | paso 5 | 25 |
| 9 | Antigüedad máxima del ancla de 1 h | paso 5 | 10 |
| 10 | Sin el intento por revocación anterior | paso 6 | 4 |
| 11 | Vínculo probado con `<=` | paso 6 | 1 |
| 12 | Sin `EstimateBeforeBinding` | paso 6 | 1 |
| 13 | Sin `DeviceRevokedAfterCapture` | paso 6 | 2 |
| 14 | Ventana siempre de llave de *hardware* | paso 7 | 2 |
| 15 | Sin `DeviceBinding.Signals` | paso 7 | 4 |
| 16 | La repetición se pregunta con otro `clientPunchId` | paso 8 | 6 |
| 17 | `breakType`: `!=` → `==` `BreakStart` | después del paso 8 | 3 |
| 18 | Zona desconocida conservada | después del paso 8 | 2 |
| 19 | Un usuario sin empleado no cuenta como otro | paso 4 | 1 |
| 20 | Revisión forzada invertida | `Decide` | 5 |
| 21 | Sin las señales del camino | `Decide` | 1 |
| 22 | `Rejected` sin `EnvelopeSha256` | `Reject` | 1 |
| 23 | Sello nulo juzgado con las llaves | `Verdict` | 1 |
| 24 | Solo la primera llave vigente | `Verdict` | 1 |
| 25 | Se guarda el `breakType` del sobre | `Candidate` | 2 |
| 26 | Dispositivo no activo como `UnknownDevice` | paso 2 | 7 |
| 27 | Sin `ReviewCause.SubmittedByAnotherWorker` | paso 4 | 2 |
| 28 | `DeviceMismatch` solo por el `employeeId` | paso 4 | 2 |
| 29 | La revisión forzada también pide justificación | `Decide` | 1 |
| 30 | Señales del dispositivo antes que la ventana | paso 7 | 1 |
| 31 | El vínculo lo decide la estimación | paso 6 | 1 |
| 32 | El kiosco después de buscar el dispositivo | paso 2 | 1 |
| 33 | Señales del camino antes que las de la validación | `Decide` | 0 → 1 |

### Comandos y evidencia

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.TimeTracking.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 1 175, 241 y 42 correctas.
- `dotnet format Jornada.slnx --verify-no-changes --include` sobre los 3 archivos `.cs` nuevos: sin cambios.
- `python3 tools/check_banned_packages.py`, `check_rf_tests.py` (25 RF declarados) y `check_sec_tests.py` (24 requisitos declarados): OK. `check_conventional_commits.py --base origin/blk/f1-013-sobre-y-firma` con el título «[BLK-F1-013] Composición pura de la validación del envío (13c)»: OK.
- Sin pruebas de integración ni migración: la parte no toca SQL. `openapi/v1.json` sin cambios (no hay *endpoints*). Sin paquetes nuevos.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **06 `RejectedSubmission.Reason` y 07 §4.4:** agregar `TenantMismatch`, y decir qué ve el cliente (pregunta 17).
- **07 §4.3 y §4.4, 03 RN-143:** que un `employeeId` del sobre o un usuario del *token* distintos del trabajador vinculado no rechazan, y con qué señal y estado se aceptan; alinear la cita de RF-VER-013 CA2 en 10 (preguntas 18 y 19).
- **10 §4.3:** sacar `DeviceRevokedBeforeCapture` de la lista de rechazos: es un intento (05 §7.1, 06, 07).
- **06 `PunchAttempt.Reason`, 03 RN-143 y 07 §4.4:** el motivo `DeviceNotBoundAtCapture` (pregunta 22, respuesta 10 de BLK-F1-011), y si la revocación se juzga con una estimación sin ancla (pregunta 21).
- **06 `CK_Punch_BreakType` y 07 §7:** si un `BreakStart` puede no tener `breakType`, y la regla del `breakType` inconsistente en una cola firmada (pregunta 23).
- **03 RN-001:** el orden de resolución de la zona de un marcaje sincronizado y si una zona inferida va a revisión (pregunta 24).
- **03 §12.3:** con las políticas de qué instante se juzga un marcaje tardío (pregunta 25).
- **05 §6.2 y 07 §4.6:** si un intento actualiza `LastDeviceSeq` (pregunta 26).
- **05 §7.4 y 07 §4.2:** el camino de sincronización de los sobres de kiosco (pregunta 20).

### Rollback

Revertir los *commits* de 13c: son dos archivos de código y uno de pruebas nuevos, que nada usa todavía, y esta sección. Sin esquema, *endpoints*, configuración ni llaves. La fusión de 11a (`7c1b626d`) se revierte aparte, o se deja hasta que #542 llegue a `main`.

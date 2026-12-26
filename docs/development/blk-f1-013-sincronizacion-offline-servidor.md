# BLK-F1-013 — Sincronización offline: servidor (TimeTracking)

> **Estado (26-dic-2026):** en curso. La parte **13a** (esta nota con el plan de partes, la hora confiable pura de RN-007 y las señales de tiempo y de secuencia, §1) está en revisión, con las respuestas técnicas recomendadas a sus ocho preguntas aplicadas en el núcleo donde tocan código y **pendientes de formalizar por el dueño** (§1, «Respuestas técnicas recomendadas»). Las partes de servidor siguientes no necesitan teléfonos ni cuentas, pero 13c y 13d esperan a BLK-F1-011. **Nada de este bloque acredita todavía TST-030, TST-056, TST-057, TST-096, RF-MAR-006 CA2, RF-MAR-007 CA1 ni SEC-011 a SEC-014**, y esta parte no agrega nada a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.
>
> **Qué es** (10 BLK-F1-013 y §4.3): aceptar lotes de marcajes *offline* firmados sin perder ni duplicar ninguno. `POST /api/v1/sync/punches` (≤ 50, FIFO por `deviceSeq`) con verificación ECDSA sobre JCS, identidad por la vinculación del dispositivo a la hora de captura, idempotencia (RN-023), hora confiable (RN-007) como función pura y las señales `ClockSkewExceeded`, `TimeUnverifiable`, `OfflineDelayExceeded`, `SequenceGap` y `DeviceRevokedAfterCapture`. Solo se rechaza por motivos criptográficos o de identidad (`time.RejectedSubmission`); todo lo demás se registra, «en revisión» si hace falta (D18, D25).
>
> **Ya existen y este bloque los usa:** el catálogo de señales de 06 §3.6.1 en `RiskSignals` y la decisión inicial de RN-144 (`InitialStatus.Decide`), de BLK-F1-006; el detector en línea `SyncDetectors.ClockSkewExceeded` y `ClockSkewSeconds` (segundos truncados, saturados en el rango de `int`); el vocabulario de las columnas de hora de `PunchVocabulary` (`TrustedTimeSources`, `TimeEvidenceStatuses`); `GET /time` con `timeToken: null` mientras no exista la llave (BLK-F1-006, `SUPUESTO`); las políticas `ClockSkewThreshold` y `OfflineMaxWindow` de `PunchPolicies` (Organization); la canonicalización JCS de `Jornada.Verifier`.

## Desviación del plan, aprobada por el dueño (26-dic-2026, «Adelantar sin cuentas»)

10 hace depender este bloque de BLK-F1-006 y BLK-F1-010 (fusionados) y de **BLK-F1-011** (vinculación de dispositivo), cuya parte 11a está en revisión en el PR #542 (rama `claude/zen-allen-pvdzkc`) sin fusionar. El dueño autorizó el 26-dic-2026 adelantar sin cuentas el trabajo de servidor. **13a es solo código puro, sale de `main` y no depende del código de 11a**: ni de `DeviceAtCapture` ni de la ventana *offline* de la llave de software, que 13c tomará de 11a cuando se fusione.

**Lo que sigue bloqueado:**

- **BLK-F1-011:** la tabla `time.EmployeeDevice` (11b) con `LastDeviceSeq` y `LastClockOffsetMs`, la llave pública con la que se verifica la firma, la vigencia del vínculo a la hora de captura (`DeviceAtCapture` de 11a) y los *endpoints* de vinculación (11c, 11d).
- **Llave del `timeToken` en Key Vault:** el sello HMAC `time-token-v{n}` de 07 §4.7 (BLK-F1-006 dejó `timeToken: null`). Sin ella, todo marcaje *offline* sale `TokenMissing`: estimación sin ancla, `TimeUnverifiable` y «en revisión». **[dueño]** crearla y decir cómo rota.
- **Teléfonos y cuentas:** los sobres reales firmados por la app (BLK-F1-012, BLK-F1-014), el veredicto de ADR-021 (propuesto) sobre el formato DER de la firma y los *payloads* dorados de versiones publicadas de la app (TST-060).

**Plan de partes.** Cada parte en su PR, fusionable sola y de ≤ ~1 500 líneas. Marcas: **[docs]** espera un PR de documentación (cambios a `docs/normative/v0.4/**`, que nunca van en un PR de código); **[dueño]** espera una decisión del dueño; **[espera X]** espera otro bloque, otra parte, teléfonos o cuentas.

1. **13a — nota y hora confiable pura** (§1, este PR): `TrustedTimeCalculator` (RN-007 literal, con la rama en línea), `OfflineDelayExceeded` contra una ventana recibida como argumento (RN-008, D25) y las señales de `deviceSeq`. Todo `internal` en `Domain/Time` y `Domain/Sync`, sin I/O ni reloj. **Sin bloqueo.**
2. **13b — sobre v1 y firma:** lectura y validación del `PunchEnvelope` de 07 §7 (`v` = 1, miembros, `monotonicNs` de hasta 20 dígitos a `Int128`, `deviceSeq` de 0 a 2^53 − 1, `MalformedEnvelope`); `ClaimedTimeJcs` y su SHA-256 guardados antes de cualquier cálculo (D50); verificador ECDSA P-256 en DER estricto sobre JCS (ADR-021 §1, propuesto) con los vectores dorados de la rama `blk/f0-002-spike-llaves-dispositivo`; sello y verificación del `timeToken` (HMAC-SHA256 sobre `deviceId ‖ serverInstant`) con la llave como argumento, que entrega el `TimeTokenVerdict` de 13a. **[dueño]** ratificar el formato DER de ADR-021.
3. **13c — composición pura `ValidateSubmission`:** el orden de 10 §4.3 (sobre → dispositivo → firma → identidad y tenant → hora confiable → revocación → ventana → `deviceSeq`), con `DeviceAtCapture` y la ventana de la llave de software de 11a, y la decisión de RN-144. Acredita TST-030. **[espera 11a]**; **[docs]** el PR que formalice las respuestas recomendadas 1 a 5 antes de exponer nada (§1).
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
| CP-30, RN-144, TST-030 (sin acreditar) | `Compute` + `InitialStatus.Decide` | `CP_30_without_a_reboot…`, `CP_30_with_a_reboot…` |
| RN-008 (ventana), D25, D18, TST-057 (parte pura); respuesta recomendada 1 | `OfflineDetectors.OfflineDelayExceeded` | `The_delay_passes_the_window_on_the_exact_duration` (24, 72 y 168 h), `Eighty_hours_pass_a_window_of_72…`, `A_delay_from_a_clock_at_the_start_of_time…` |
| 05 §6.2, 06 `LastDeviceSeq` y §3.6.1 `SequenceGap`, 07 §4.6 y `deviceSeq`, 08 F08, 10 §4.3; respuestas recomendadas 4 y 5 | `OfflineDetectors.DeviceSequence`, `DeviceSeqCheck` | las ocho pruebas de secuencia, entre ellas `A_late_batch_signals_each_fact_once…` |

**Sin `[Trait("TST", …)]`.** TST-030 no está cubierta por completo: CP-30 espera el resultado de un marcaje sincronizado, y aquí el veredicto del `timeToken` es una entrada supuesta `Valid` (no un sello verificado) y la decisión se arma a mano con `InitialStatus.Decide`, no con la composición de la sincronización. Se acredita en 13c. TST-056 y TST-057 se cubren solo en su parte pura (faltan el sello HMAC, `jornada-verify` y la integración); TST-096, en 13g.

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

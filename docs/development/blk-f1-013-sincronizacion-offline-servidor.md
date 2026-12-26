# BLK-F1-013 — Sincronización offline: servidor (TimeTracking)

> **Estado (26-dic-2026):** en curso. La parte **13a** (esta nota con el plan de partes, la hora confiable pura de RN-007 y las señales de tiempo y de secuencia, §1) está en revisión. Las partes de servidor siguientes no necesitan teléfonos ni cuentas, pero 13c y 13d esperan a BLK-F1-011. **Nada de este bloque acredita todavía TST-030, TST-056, TST-057, TST-096, RF-MAR-006 CA2, RF-MAR-007 CA1 ni SEC-011 a SEC-014**, y esta parte no agrega nada a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.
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
3. **13c — composición pura `ValidateSubmission`:** el orden de 10 §4.3 (sobre → dispositivo → firma → identidad y tenant → hora confiable → revocación → ventana → `deviceSeq`), con `DeviceAtCapture` y la ventana de la llave de software de 11a, y la decisión de RN-144. Acredita TST-030. **[espera 11a]**; **[dueño]** preguntas 4 a 6.
4. **13d — esquema (*expand*):** en `time.Punch`, las columnas de hora de 06 que faltan (`ClaimedTimeJcs`, `ClaimedTimeJcsSha256`, `TimeUncertaintyReason`, `TimeBoundWidthSeconds`, `LastSyncServerInstantUtc`, `LastSyncTokenVerified`, …), con `CHECK` desde los tipos de 13a; en `time.RejectedSubmission`, `ClaimedDeviceId` y `SourceIpHash` (anunciados por BLK-F1-006). **[espera 11b]**.
5. **13e — *endpoint*:** `POST /api/v1/sync/punches` con idempotencia por `(TenantId, ClientPunchId)` (RN-023), la transacción del lote, la partición de *rate limiting* de menor prioridad que el marcaje en línea, la exención del `426` (RNF-028), la refactorización de `RecordPunch` a un `PunchSubmission` con `TimeSource` (10 §4.3) y `GET /time` con `timeToken` y la medición de `LastClockOffsetMs`. OpenAPI y cliente. Se partirá en 13e-1 y 13e-2 si pasa de ~1 500 líneas. **[espera 13b, 13c y 13d]**; **[dueño]** la llave en Key Vault.
6. **13f — *payloads* de contrato (TST-060):** sobres de las versiones N-1 y N-2 aceptados mientras el resto de la API responde `426`; el primero se arma desde el esquema de 07. **[espera 13e]**; **[espera teléfonos]** para los *payloads* de versiones publicadas.
7. **13g — cierre:** TST-031 (b), TST-054, TST-055, TST-056 (con `jornada-verify` usando el mismo predicado, pregunta 8), TST-057, la parte de sincronización de TST-025 y TST-028, el registro en los *gates* de solo lo cubierto por completo y los cambios a docs consolidados. **[espera 13e y 13f]**.

## 1. Hora confiable y señales puras (parte 13a)

Todo es código puro dentro del módulo TimeTracking, `internal`: sin EF, sin ASP.NET, sin reloj ni *logs*, con tipos de NodaTime. Cada valor de política llega como argumento (la antigüedad máxima del ancla, el umbral de desfase y la ventana *offline*); el veredicto del `timeToken` y el desfase medido por el servidor también. Nada lo usa todavía.

**Tamaño:** 1 072 líneas de código y pruebas: 397 de código (298 en `Domain/Time/TrustedTimeCalculator.cs`, 87 en `Domain/Sync/OfflineDetectors.cs` y 12 netas en `Domain/SyncDetectors.cs`, con sus comentarios de documentación) y 675 de pruebas, más esta nota.

| Qué | Dónde | Cómo |
|---|---|---|
| Predicado único `HasUsableAnchor` | `Domain/Time/TrustedTimeCalculator.cs` | `HasUsableAnchor(input, maxAnchorAge)` = `CapturedOffline` y ninguna condición fallida. `FirstFailedCondition` las revisa en el orden de RN-007 (1) y devuelve la primera: sin `lastSync` o `timeToken` nulo → `TokenMissing`; sello que no verifica → `TokenInvalid`; `bootId` distinto (ordinal) → `Reboot`; contador de la captura menor que el del ancla → `MonotonicRegression`; contador que corrió más que `maxAnchorAge` → `AnchorExpired`; ancla posterior a la recepción → `AnchorAfterReceipt`. Los límites son los de RN-007: contador igual al del ancla, exactamente 14 días y ancla igual a la recepción son utilizables. |
| Cálculo | `TrustedTimeCalculator.Compute` | En línea: la recepción, `ServerReceipt`, `ServerObserved`, ventana (recepción, recepción). Con ancla utilizable: `lastSync.serverInstant + (monotonicNs − lastSync.monotonicNs)` en nanosegundos (`Int128`), `MonotonicEstimate`, `AnchoredEstimate`, ventana (ancla, recepción). Sin ancla utilizable: el reloj del dispositivo menos `LastClockOffsetMs` (`DeviceClockCorrected`) o el reloj tal cual (`Unverifiable`), `UnanchoredEstimate`, ventana (`null`, recepción), `TimeUnverifiable` y la primera condición fallida. |
| Acotación | `TrustedTimeCalculator.Finish` | Si la estimación pasa la recepción, la hora confiable es la recepción, `ClampedToReceipt` y `ClockSkewExceeded` (`Medium`); la fuente, el estado y la ventana no cambian. Nada toca lo reclamado por el dispositivo (D50): la entrada no lleva `ClaimedTimeJcs`. |
| Desfase y demora | `Finish`, `SyncDetectors.ClockSkewExceeded(…, offline)` | RN-001: `ClockSkewSeconds` = reloj del dispositivo − hora confiable (ya acotada) y `SyncDelaySeconds` = recepción − hora confiable, en segundos enteros saturados (columnas `int` de 06). RN-008: `ClockSkewExceeded` si \|`ClockSkewSeconds`\| > umbral, `Medium` *offline* e `Info` en línea; cada código una vez. El detector en línea de BLK-F1-006 delega en la nueva sobrecarga con `offline: false`. |
| Resultado | `TrustedTimeResult` | Hora confiable, fuente, estado, ventana (`TrustedTimeBound`), condición fallida, `ClampedToReceipt`, desfase, demora y señales; `IsEstimated` (todo lo que no es `ServerObserved`) y `UncertaintyReason` para la columna de 06 (`None`, la condición, `ClampedToReceipt` o ambas separadas por coma). La ventana distingue lo que el servidor observó o selló de la estimación (pregunta 10 de BLK-F1-011). |
| Ventana *offline* | `Domain/Sync/OfflineDetectors.cs` | `OfflineDelayExceeded(syncDelaySeconds, window)`: `SyncDelaySeconds` > ventana → `OfflineDelayExceeded` (`Medium`). La ventana llega hecha: 72 h por defecto (1 a 168, D25) o la de la llave de software, que calcula 11a. |
| `deviceSeq` | `OfflineDetectors.DeviceSequence` | En este orden: otro `clientPunchId` del dispositivo ya trae la secuencia → `Repeat` (`SequenceGap` y `RaisesSecurityEvent`); el servidor no vio ninguna → `First`; la siguiente → `Next`; más adelante → `Gap` con cuántas faltan (`SequenceGap` `Low`); igual o menor que la última vista → `Behind`, sin señal decidida (pregunta 4). |

### Decisiones y `SUPUESTO:`

1. `SUPUESTO:` **el desfase y la demora se comparan en segundos enteros**, truncados hacia cero como en el detector en línea de BLK-F1-006 y en las columnas `int` de 06: RN-008 compara `ClockSkewSeconds` y `SyncDelaySeconds`. Un desfase de 300.999 s no pasa un umbral de 300; uno de 301 s sí. Igual con la ventana: 72 h + 999 ms no la pasa; 72 h + 1 s sí (pregunta 1).
2. `SUPUESTO:` **los contadores monotónicos son `Int128`**: 07 admite hasta 20 dígitos, más que un `ulong`. La diferencia con el ancla se calcula en nanosegundos sin desbordarse; 13b los lee del texto del sobre.
3. `SUPUESTO:` **un `bootId` o un `monotonicNs` ausente en la captura no cumple su condición**: 07 permite omitirlos y RN-007 no dice qué pasa entonces. Sin `bootId` no es el arranque del ancla (`Reboot`); sin contador no se puede mostrar que no regresó (`MonotonicRegression`). El marcaje queda como estimación sin ancla, nunca se rechaza (D18) (pregunta 3).
4. `SUPUESTO:` **el veredicto del `timeToken` es una entrada** (`Missing`, `Invalid`, `Valid`): «de otro dispositivo» y «`serverInstant` alterado» de la tabla de RN-007 son `Invalid`, porque el HMAC sobre `deviceId ‖ serverInstant` no verifica. Un sobre sin `lastSync` es `TokenMissing`. El núcleo no guarda llaves; el sello y su verificación son de 13b.
5. `SUPUESTO:` **`Verification.max_anchor_age` llega como argumento** (14 días: 05 §6.6 y el comentario de RN-007); 03 §12.3 no tiene la clave (pregunta 2).
6. `SUPUESTO:` **la señal de la acotación es la de *offline* (`Medium`)**: RN-007 (3) dice «señal `ClockSkewExceeded`» sin severidad, y solo una estimación *offline* puede pasar la recepción. Cuenta una vez aunque el desfase también pase el umbral.
7. `SUPUESTO:` **el desfase se mide contra la hora ya acotada** (RN-001 usa `TrustedTimestamp`, que la acotación cambió), así que una hora acotada tiene demora 0.
8. `SUPUESTO:` **`TimeUncertaintyReason` es `None` cuando nada aplica, también en línea** (tabla de RN-007 y 06), y la lista va separada por coma **sin espacio** (`TokenMissing,ClampedToReceipt`); 06 dice «lista separada por comas». Una estimación con ancla acotada da `ClampedToReceipt` sola (pregunta 7).
9. `SUPUESTO:` **un reloj del dispositivo en un extremo del rango de `Instant` no lanza**: la resta del desfase se queda en el extremo, y la acotación lo corta a la recepción. Un reloj de 1900 satura la demora en `int.MaxValue` y pasa cualquier ventana. Ningún dato del dispositivo pierde un marcaje (D18).
10. `SUPUESTO:` **la primera secuencia que el servidor ve de un dispositivo no lleva señal**: 05 §6.2 no fija el primer valor del contador, así que no hay de dónde medir un hueco. `Repeat` lo define quien llama (otro marcaje del mismo dispositivo con otro `clientPunchId` trae esa secuencia) y se revisa antes que todo, también sin secuencia previa. Un `deviceSeq` negativo lanza: 07 fija el mínimo en 0 y 13b lo rechaza antes.
11. `SUPUESTO:` **la rama en línea vive en el calculador** porque RN-007 la incluye y TST-056 la recorre. `RecordPunch` conserva su camino en línea hasta que 13e lo refactorice a `PunchSubmission` con `TimeSource` (10 §4.3); el detector en línea no cambia de comportamiento.
12. `SUPUESTO:` **los `enum` repiten las palabras de `PunchVocabulary`** (que alimentan los `CHECK` de 06); una prueba las mantiene iguales hasta que 13d derive el vocabulario de los tipos.

### Preguntas abiertas

1. `PREGUNTA ABIERTA:` ¿el umbral de desfase y la ventana *offline* se comparan en **segundos enteros** (03 RN-008 compara las columnas `int`, como hace el detector en línea de BLK-F1-006) o con la **diferencia exacta** (07 §4.7 y 10 §4.3: `|deviceWallClock − hora confiable| > 300`)? Solo difieren en el primer segundo después del umbral, pero *offline* `ClockSkewExceeded` es `Medium` y cambia el estado del marcaje en esa franja. Mientras tanto, segundos enteros: 03 prevalece sobre 07 y así lo hace ya el código fusionado. Una lectura que concilia ambos textos es redondear `ClockSkewSeconds` hacia afuera; si el dueño la prefiere, cambian dos líneas y sus pruebas de borde.
2. `PREGUNTA ABIERTA:` ¿`Verification.max_anchor_age` es un valor fijo de la plataforma o una clave de la política de la empresa? 03 §12.3 no lo tiene. Mientras tanto, el núcleo lo recibe y 13c pasará 14 días.
3. `PREGUNTA ABIERTA:` ¿qué motivo lleva una captura *offline* **sin `bootId` o sin `monotonicNs`**? Mientras tanto, `Reboot` y `MonotonicRegression` (`SUPUESTO` 3); la alternativa es un motivo nuevo en 06 (`AnchorDataMissing`).
4. `PREGUNTA ABIERTA:` ¿un `deviceSeq` **fuera de orden** (igual o menor que el último visto, sin otro marcaje que lo traiga) lleva `SequenceGap`? 08 F08 cuenta «`seq` fuera de orden o repetido»; 05 §6.2, 06 §3.6.1 y 07 §4.6 solo dan la señal a un hueco. Como cambia el puntaje del marcaje, **el núcleo no lo decide**: lo clasifica como `Behind` sin señal, y 13c no puede tratarlo como libre de señal hasta la respuesta. Atada a esta: si `LastDeviceSeq` guarda el máximo visto o el último recibido (13c y 13e).
5. `PREGUNTA ABIERTA:` ¿qué se hace con un **`deviceSeq` nulo**, que el esquema de 07 permite? 13a exige un valor; la propuesta para 13c es no revisar la secuencia y no agregar señal.
6. `PREGUNTA ABIERTA:` ¿dónde se registra el **evento de seguridad** de una secuencia repetida con otro `clientPunchId` (10 §4.3)? 06 y 08 no tienen catálogo de eventos de seguridad. Mientras tanto, el núcleo solo expone `RaisesSecurityEvent`; la propuesta es una entrada de auditoría sin datos personales en 13e.
7. `PREGUNTA ABIERTA:` en línea, ¿`timeUncertaintyReason` es `None` (tabla de RN-007 y 06) o `null` (07 lo permite y la respuesta de BLK-F1-006 lo da `null`)? No cambia ningún resultado. Mientras tanto, el núcleo da `None` para la columna y la API sigue con `null` hasta que 13e lo decida.
8. `PREGUNTA ABIERTA:` TST-056 pide que **`jornada-verify` use la misma función `HasUsableAnchor`** sin reimplementarla, pero el calculador es `internal` del módulo, como se pidió para esta parte. Propuesta: moverlo como público a `Jornada.Verifier` (ya lo usan Integrity, Reporting e Infrastructure) cuando `jornada-verify` aprenda la evidencia de hora, en 13g o antes. Mientras tanto, se queda en `Domain/Time`.

**Contradicciones entre 03, 05, 06 y 07 que encontré** (además de las preguntas 1, 4 y 7):

- La **tabla de decisión de RN-007** no tiene la columna «ancla ≤ / > recepción» ni la fila `AnchorAfterReceipt`, aunque el pseudocódigo, 05 §6.5, 06 `TimeUncertaintyReason`, 07 §4.7, 10 §4.3 y TST-056 sí la tienen. Leída sola, la tabla haría utilizable un ancla posterior a la recepción. El núcleo sigue al pseudocódigo, porque todos los demás coinciden con él.
- **05 §6.5** y la descripción de `LastSync.timeToken` en 07 §7 dicen que sin `timeToken` válido la fuente es `DeviceClockCorrected`; 03 RN-007 y 07 §4.7 dan `Unverifiable` cuando no hay `LastClockOffsetMs`. La señal es la misma; el núcleo sigue a 03.
- **05 §6.6** llama al límite «antigüedad máxima de `lastSync`» sin decir que se mide con el contador monotónico; 03 lo mide como `monotonicNs − lastSync.monotonicNs`. El núcleo sigue a 03.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-007 (1), 05 §6.5, 07 §4.7, 10 §4.3, auditoría V3-02 | `TrustedTimeCalculator.HasUsableAnchor`, `FirstFailedCondition` | `Each_condition_failing_alone…`, `When_several_conditions_fail…`, los bordes de antigüedad, contador y recepción |
| RN-007 (2) y su tabla, TST-056 (parte pura), 06 `TrustedTimeSource`, `TimeEvidenceStatus`, `TimeUncertaintyReason`, 07 `TimeBound`, auditoría V3-04 | `TrustedTimeCalculator.Compute`, `TrustedTimeResult`, `TrustedTimeBound` | `Every_row_and_crossing_of_the_decision_table…` (48 combinaciones), `Online_the_receipt…`, `Without_a_usable_anchor_the_offset…`, `The_words_are_the_ones_of_06` |
| RN-007 (3), D50, TST-096 (e) (parte pura) | `TrustedTimeCalculator.Finish` | `Only_an_estimate_after_the_receipt…`, `An_anchored_estimate_after_the_receipt…`, `An_unanchored_estimate_after_the_receipt…` |
| RN-001 (`ClockSkewSeconds`, `SyncDelaySeconds`), RN-008 (desfase), 06 §3.6.1 `ClockSkewExceeded` | `Finish`, `SyncDetectors.ClockSkewExceeded(…, offline)` | `The_skew_passes_the_threshold_in_whole_seconds…`, `A_clock_of_the_device_at_an_end_of_time…` |
| CP-30, RN-144, TST-030 (sin acreditar) | `Compute` + `InitialStatus.Decide` | `CP_30_without_a_reboot…`, `CP_30_with_a_reboot…` |
| RN-008 (ventana), D25, D18, TST-057 (parte pura) | `OfflineDetectors.OfflineDelayExceeded` | `The_delay_passes_the_window_in_whole_seconds`, `Eighty_hours_pass_a_window_of_72…`, `A_delay_saturated…` |
| 05 §6.2, 06 `LastDeviceSeq` y §3.6.1 `SequenceGap`, 07 §4.6, 08 F08, 10 §4.3 | `OfflineDetectors.DeviceSequence`, `DeviceSeqCheck` | las cinco pruebas de secuencia |

**Sin `[Trait("TST", …)]`.** TST-030 no está cubierta por completo: CP-30 espera el resultado de un marcaje sincronizado, y aquí el veredicto del `timeToken` es una entrada supuesta `Valid` (no un sello verificado) y la decisión se arma a mano con `InitialStatus.Decide`, no con la composición de la sincronización. Se acredita en 13c. TST-056 y TST-057 se cubren solo en su parte pura (faltan el sello HMAC, `jornada-verify` y la integración); TST-096, en 13g.

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: 2 clases nuevas en `Sync/` con 108 casos, todos verdes (`TrustedTimeCalculatorTests` 88, `OfflineDetectorsTests` 20); el proyecto completo, 647 (539 antes).
- CP-30 en sus dos casos: sin reinicio, 10:00:00, desfase de 1 800 s, `ClockSkewExceeded` `Medium` y «en revisión»; con reinicio, `Unverifiable`, `Reboot`, `TimeUnverifiable` y «en revisión».
- Cada condición fallando sola (9 filas) y el orden cuando fallan varias; la tabla de RN-007 cruzada (token {válido, sin `lastSync`, nulo, inválido} × arranque × contador {dentro, vencido, atrás} × ancla {≤, > recepción}).
- Bordes −1 ms, exacto y +1 ms en cada umbral: antigüedad de 14 días (y +1 ns), contador igual al del ancla (y −1 ns), ancla contra recepción, acotación, desfase de 300 s (299.999, 300, 300.001, 300.999 y 301 s, en ambos sentidos) y ventana de 72 h (−1 s, −1 ms, exacta, +1 ms, +999 ms y +1 s).
- Contadores de 20 dígitos, relojes del dispositivo en los extremos de `Instant` y en 1900, y la forma de TST-057 (80 h con ventana de 72 → «en revisión», con 168 → válido, 30 h con la ventana de 24 de una llave de software → señal).
- Propiedad «con el mismo `bootId` el resultado no depende de `deviceWallClock`»: lazo determinista con semilla fija (20 261 226, 1 000 rondas), porque CsCheck no está en el repositorio y no se agregan paquetes; la contraprueba muestra que sin ancla sí depende. Otro lazo con semilla (126, 2 000 rondas, en línea y *offline*) revisa los invariantes: la hora nunca pasa la recepción, `notBefore` solo con ancla utilizable (o en línea), `MonotonicEstimate` solo con ancla utilizable, cada código de señal una vez, la demora nunca es negativa y ningún reloj del dispositivo lanza.
- `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42, verdes.

### Mutaciones manuales

Diecinueve, cada una aplicada sola, compilada, probada contra el proyecto completo y revertida. Ninguna sobrevivió, así que no se quitó código.

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | Sin la condición del `bootId` | `FirstFailedCondition` | 12 |
| 2 | Contador igual al del ancla es regresión (`<` → `<=`) | `FirstFailedCondition` | 5 |
| 3 | Exactamente 14 días ya vence (`>` → `>=`) | `FirstFailedCondition` | 1 |
| 4 | Ancla igual a la recepción no sirve (`>` → `>=`) | `FirstFailedCondition` | 1 |
| 5 | Sin acotación | `Finish` | 5 |
| 6 | Se acota también en la recepción (`>` → `>=`) | `Finish` | 3 |
| 7 | La acotación no agrega `ClockSkewExceeded` | `Finish` | 4 |
| 8 | El desfase *offline* sale `Info` | `Finish` | 3 |
| 9 | Se suma el desfase medido en lugar de restarlo | `Compute` | 2 |
| 10 | `notBefore` = ancla aunque no sea utilizable | `Compute` | 46 |
| 11 | Un `timeToken` inválido sirve de ancla | `FirstFailedCondition` | 14 |
| 12 | Sin el tope del final del rango | `Minus` | 1 |
| 13 | Sin el tope del principio del rango | `Minus` | 1 |
| 14 | La demora no satura en `int.MaxValue` | `WholeSeconds` | 2 |
| 15 | La demora exactamente en la ventana ya la pasa (`>` → `>=`) | `OfflineDelayExceeded` | 3 |
| 16 | `Repeat` solo si había secuencia previa | `DeviceSequence` | 1 |
| 17 | La misma secuencia no es `Behind` (`<= 0` → `< 0`) | `DeviceSequence` | 1 |
| 18 | Estimación con ancla sin revisar el predicado | `Compute` | 52 |
| 19 | El predicado sin `CapturedOffline` | `HasUsableAnchor` | 2 |

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode` y `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.TimeTracking.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 647, 241 y 42 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 5 archivos `.cs` nuevos o cambiados: sin cambios.
- `python3 tools/check_banned_packages.py`, `check_rf_tests.py` y `check_sec_tests.py`: OK. `check_conventional_commits.py`: ver el cuerpo del PR.
- Sin pruebas de integración ni migración: la parte no toca SQL. `openapi/v1.json` sin cambios (no hay *endpoints*). Sin paquetes nuevos.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **03 §12.3:** la clave `Verification.max_anchor_age` (14 días), que RN-007 usa y el catálogo no tiene (pregunta 2).
- **03 RN-007:** la columna «ancla ≤ / > recepción» y la fila `AnchorAfterReceipt` en la tabla de decisión; qué motivo lleva una captura sin `bootId` o sin `monotonicNs` (pregunta 3).
- **03 RN-008, 07 §4.7 y 10 §4.3:** una sola redacción del umbral y de la ventana (segundos enteros o diferencia exacta, y cómo se redondean `ClockSkewSeconds` y `SyncDelaySeconds` de 06) (pregunta 1).
- **05 §6.2, 06 §3.6.1, 07 §4.6 y 08 F08:** si una secuencia fuera de orden lleva `SequenceGap`, qué guarda `LastDeviceSeq` y qué pasa con un `deviceSeq` nulo (preguntas 4 y 5); dónde va el evento de seguridad de una secuencia repetida (pregunta 6).
- **05 §6.5 y 07 §7 (`LastSync.timeToken`):** `DeviceClockCorrected` solo con `LastClockOffsetMs`; sin él, `Unverifiable`, como 03.
- **05 §6.6:** decir que la antigüedad del ancla se mide con el contador monotónico.
- **06 `TimeUncertaintyReason` y 07 `PunchSummary`:** `None` o `null` en línea, y el separador de la lista (pregunta 7).
- **11 TST-056:** dónde vive el predicado compartido con `jornada-verify` (pregunta 8).

### Rollback

Revertir el PR: son archivos nuevos que nada usa todavía (código en `Domain/Time` y `Domain/Sync`, pruebas en `Sync/` y esta nota) y una sobrecarga de `SyncDetectors.ClockSkewExceeded` que el detector en línea usa con el mismo resultado de antes. Sin esquema, *endpoints* ni configuración.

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
5. `SUPUESTO:` **`deviceWallClock` sigue la gramática de RFC 3339 §5.6**: `T` o `t`, `Z` o `z`, de 1 a 9 decimales, `-00:00`, desplazamientos de hasta ±18:00 (el límite de NodaTime), sin segundo intercalar (60 → `OutOfRange`) y un instante dentro del rango de NodaTime. Los instantes de 07 (`serverInstant`, `fixAt`) son exactamente `uuuu-MM-ddTHH:mm:ss.fffZ` y una fecha y hora reales. NodaTime lee `24:00:00.000` como la medianoche siguiente, así que se exige que el texto sea el que el instante escribe (pregunta 10).
6. `SUPUESTO:` **`maxLength` se cuenta en puntos de código**, como JSON Schema (pregunta 11).
7. `SUPUESTO:` **el lector revisa solo el esquema**. `lat` y `lon` quedan como texto sin revisar el rango (lo evalúa `LocationReading` después). `captureTz` no se resuelve ni se rechaza si no es una zona IANA (pregunta 12). No se revisa la coherencia de `breakType` con `type` (pregunta 14). Un comentario en blanco o con caracteres de control no se rechaza. Un `deviceSeq`, un `monotonicNs` o un `bootId` ausentes llegan como `null` a 13a.
8. `SUPUESTO:` **el traductor a RN-007 recibe de quien llama** `capturedOffline`, el veredicto del `timeToken`, `LastClockOffsetMs` y `ServerReceivedAt` (en milisegundos enteros, como exige 13a). Exige que el veredicto concuerde con la presencia del `timeToken`: un `timeToken` nulo es `Missing`, y solo él.
9. `SUPUESTO:` **el verificador recibe las dos coordenadas de 32 bytes**. Leer el JWK registrado (`kty`, `crv`, `d` prohibido, `alg` y `use` de ADR-021 §1) es de 11a (`DevicePublicKey`, PR #542, sin fusionar); las pruebas usan un sustituto, `TestJwk`. `InvalidSignature` y `MalformedSignature` son el `SignatureInvalid` de 07 §4.4, y 13c los traduce. `MalformedKey` no es un defecto del sobre (pregunta 16).
10. `SUPUESTO:` **el DER es el de ADR-021 §1, que sigue Propuesto** (veredicto pendiente de ejecución en teléfonos) y por ahora existe solo en la rama del spike. **[dueño]** Falta que el dueño ratifique el formato. La `s` alta se acepta (resolución del dueño, punto 2, en ese ADR). Si el formato cambiara, cambian `DerEcdsaSignature`, el argumento de `VerifyData` y los vectores.
11. `SUPUESTO:` **los vectores viven en `tests/vectors/envelope-v1/`**, como en el spike y en ADR-021 §12. Son copias byte a byte (blobs `218f347b…` y `427c65f0…`, iguales a los de la rama; LF, sin CR). No se copió `check_jcs_with_python.py`, así que las referencias del `README.md` a ese script y al proyecto de pruebas del spike quedan colgando hasta que se unifique la ruta. 07 §4.3 dice otra ruta (contradicción abajo).
12. `SUPUESTO:` **el patrón `^[A-Za-z0-9_-]{80,104}$` de `PunchSubmission.signature` en 07 es forma de la petición** y lo revisa 13e, no este verificador, que acepta cualquier DER estricto de 8 a 72 bytes. Un DER genuino de P-256 de menos de 80 caracteres tiene una probabilidad del orden de 2^-88.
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

**Sin `[Trait("TST", …)]` ni registro en los *gates*.** SEC-011, SEC-012 y SEC-013 se cubren solo en parte (falta la composición de 13c, la llave registrada de 11a y el *endpoint* de 13e). TST-054 espera un `Rejected` (`SignatureInvalid`) por el lote; TST-096 (e) pide también `jornada-verify` y el acotamiento persistido. Se acreditan en 13c a 13g.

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
- Fusión de prueba, sin *commit*, con la actualización de 13a (`51dfffe0`): sin conflictos en el código y 998 pruebas del módulo verdes. En esta nota, la fusión choca solo en la última línea de §1 (13a reescribe el párrafo de *rollback*, justo antes de §2): se conservan ambos.
- Sin pruebas de integración ni migración: la parte no toca SQL. `openapi/v1.json` sin cambios (no hay *endpoints*). Sin paquetes nuevos.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **07 §4.3, 11 §3 y ADR-021 §12:** una sola ruta para los vectores del sobre.
- **07 §7 `OffsetDateTime`:** un patrón con el número de decimales, el rango del desplazamiento y sin segundo 60, acotado por el `varbinary(2000)` de 06 (pregunta 10).
- **07 §7:** decir que `maxLength` cuenta puntos de código (o unidades UTF-16) e igualar el camino web (pregunta 11); si `captureTz` debe resolverse (pregunta 12); la relación entre `breakType` y `type`, como el `CHECK` de 06 (pregunta 14).
- **07 §4.4 y 03 RN-007:** qué pasa con un `lastSync` que no cumple el esquema (pregunta 9) y con una llave registrada inválida (pregunta 16).
- **07 §4.1 y `ServerTime.timeToken`:** los bytes exactos del mensaje del sello (etiqueta, forma del `deviceId` y del instante, separador) y la política de traslape de `time-token-v{n}` (§2 `SUPUESTO` 14 y pregunta 15).
- **07 §7 `PunchSubmission.signature`:** aclarar que el patrón es de forma y no de criptografía (§2 `SUPUESTO` 12).
- **Vectores del spike:** regenerar v095 con un comentario de hasta 280 caracteres, o documentar que la app corta antes de firmar (pregunta 13).
- **ADR-021:** ratificación del dueño del formato DER (§1 del ADR) y fusión del ADR a `main`.

### Rollback

Revertir los *commits* de 13b: son archivos nuevos que nada usa todavía (código en `Domain/Sync`, pruebas en `Sync/`, los vectores en `tests/vectors/envelope-v1/`, el enlace del `.csproj` de pruebas y esta sección). Sin esquema, *endpoints*, configuración ni llaves.

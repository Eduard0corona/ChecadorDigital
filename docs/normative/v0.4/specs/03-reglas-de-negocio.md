# 03 — Reglas de negocio `RN`

> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026 · **Depende de:** `README.md` (D1–D63, vinculantes; si este documento lo contradice, prevalece el README), `01-marco-normativo.md` (NRM y parámetros legales §5), `02-vision-y-requisitos.md` (glosario §7, RF), `08-privacidad-y-seguridad.md` (antifraude, retención).
> **Alcance:** cálculos, validaciones, clasificaciones y máquinas de estado deterministas. No calcula montos de nómina (README §1.5; 01 S-09): produce **minutos, clasificaciones y banderas** para nómina.

---

## 0. Resumen y principios

1. **Registro ≠ cálculo.** El marcaje original es inmutable y exacto al segundo (NRM-009, RF-MAR-017). Todo lo demás (jornada, retardos, extras, saldos) es un **resultado derivado y recalculable**, versionado con las políticas que lo produjeron.
2. **Nunca inventar, nunca perder, nunca borrar** (P-1, P-2, P-4 de 02): no hay marcajes automáticos; ante duda se registra `UnderReview` (D18); las correcciones son eventos nuevos (D14).
3. **El tiempo trabajado se registra siempre**; la autorización solo cambia su clasificación (P-3, NRM-026).
4. **Instantes en UTC, evaluación en la zona de referencia** del día (Z1–Z8 de 02).
5. **Parámetros legales versionados por fecha de jornada** (NRM-018); la empresa solo mejora mínimos (nivel `M`) y nunca toca los fijos (`F`).
6. **Sin multas** (LFT 107): retardos, faltas y señales de riesgo producen **registros, indicadores y alertas**; toda sanción es acto humano ligado al reglamento interior (NRM-047/048) y ninguna señal antifraude tiene consecuencia por sí sola (PRV-022).
7. **Sin aceptación tácita** (D14, D21): silencio = `NoResponse`, nunca aceptación.
8. **Recalcular hasta el cierre; después, ajustar.** Tras `PayPeriodClose` el resultado exportado queda congelado y los cambios generan ajustes extemporáneos (RF-COR-008).
9. **Lo que la STPS no ha publicado es parámetro** (NRM-058), nunca código.

### 0.1 Convenciones de este documento

- **IDs:** bloques reservados por sección (§1: RN-001–019, §2: 020–039, §3: 040–059, §4: 060–079, §5: 080–099, §6: 100–119, §7: 120–139, §8: 140–159, §9: 160–179, §10: 180–199, §11: 200–219, §12: 220–239, §13: 240–249). Los huecos son intencionales.
- **Prioridad:** `MVP-N` = MVP núcleo de cumplimiento (D20) · `MVP` = resto del MVP · `F2` = Fase 2.
- **Parámetros:** `L.<key>` = parámetro legal de 01 §5 (con su nivel F/M/S/I); `P.<Política>.<key>` = política de empresa (§12.3 lista valores por defecto). Políticas: `Attendance`, `Verification`, `Overtime`, `Vacation`, `Correction`, `Approval`, `Travel`, `PayPeriod`.
- **Unidades:** instantes en UTC con milisegundos; duraciones en **segundos** internamente; "minutos" = `floor(segundos/60)` aplicado **una sola vez** al total del concepto (nunca por marcaje). Horas en ejemplos: `h:mm`.
- **Notación de días:** `d` = `WorkdayDate`; `W_d` = minutos efectivos trabajados; `S_d` = minutos efectivos programados; `L_d` = límite diario legal aplicable; `C_d` = tope ordinario del día.
- **Nombres:** se usan los del glosario de 02 §7. Valores nuevos de enumeraciones propuestos aquí se marcan *(nuevo)* para 06.

---

## 1. Modelo temporal

#### RN-001 · Representación temporal del marcaje
`MVP-N` · Traza: NRM-004, NRM-005; RF-MAR-001, RF-MAR-007; Z1, Z8
- **Definición:** cada `Punch` guarda: `TrustedTimestamp` (instante oficial UTC, RN-007), `DeviceWallClock` + `DeviceUtcOffsetMinutes`, `ServerReceivedAt` (UTC), `CapturedOffline` (bool), `CaptureTimeZone` (IANA: por coordenadas → zona; si no hay, la del centro del kiosco; si no, la del dispositivo), `ClockSkewSeconds = DeviceWallClockUtc − TrustedTimestamp`, `SyncDelaySeconds = ServerReceivedAt − TrustedTimestamp`. La `ReferenceTimeZone` se guarda en el `WorkdayRecord` (RN-002/003). Las horas locales **se derivan**; nunca son fuente de verdad.
- **Precisión de los instantes:** todo se calcula a la precisión con que se guardan los instantes (06 `datetime2(3)` y `datetimeoffset(3)`, 07 `Instant`): milisegundos enteros. `ServerReceivedAt` se toma una vez, a milisegundos enteros; la estimación de RN-007 y `DeviceWallClockUtc` se truncan a milisegundos enteros **hacia el pasado** (también antes de 1970) antes de comparar nada, y el `DeviceWallClock` que se guarda es ese valor truncado de forma explícita, sin depender del redondeo de SQL Server (el valor completo queda en `ClaimedTimeJcs`, D50). `ClockSkewSeconds` y `SyncDelaySeconds` son enteros **informativos**: la duración exacta truncada hacia cero a segundos enteros y saturada en ±`int.MaxValue`; `SyncDelaySeconds` nunca es negativo. Las señales de RN-008 se evalúan sobre las duraciones exactas (`ClockSkew`, `SyncDelay`), y quien recalcule una señal usa los instantes guardados, no estos enteros (un desfase de 300.5 s guarda `ClockSkewSeconds` = 300 y aun así pasa un umbral de 300).
- **Salidas:** exportación ISO 8601 con desplazamiento + nombre IANA (Z8).
- **Bordes:** zona desconocida (sin GPS ni dispositivo) → `CaptureTimeZone = ReferenceTimeZone` con marca `TzInferred`. La zona «del dispositivo» es la `captureTz` del sobre solo si la TZDB vigente la resuelve; su texto nunca se guarda como zona efectiva. Una `captureTz` que no resuelve no rechaza un marcaje autenticado: cuenta como ausente y aplica este borde. El orden de la definición vale igual para un marcaje sincronizado (BLK-F1-013): coordenadas utilizables → zona del lugar; si no, el centro del kiosco (identidad acreditada); si no, la `captureTz` válida; si no, la `ReferenceTimeZone` con `TzInferred`. La zona declarada nunca gana a unas coordenadas utilizables, y sin ubicación utilizable no se infiere otra zona. `TzInferred` es solo una bandera: no es señal ni manda a revisión por sí sola (si falla una regla de verificación, decide RN-144).
- **Ejemplo:** marcaje en Tijuana el 15-ene-2027 a las 22:03:11 locales → `TrustedTimestamp = 2027-01-16T06:03:11Z`; exportación `2027-01-15T22:03:11-08:00 [America/Tijuana]`.

#### RN-002 · Zona de referencia del día (la que "manda")
`MVP-N` · Traza: Z3, Z4; RF-MOD-004, RF-MOD-009; PA-07
- **Definición** (se evalúa en el instante del primer `ClockIn` efectivo; si no hay, en el inicio programado):
  ```
  if BusinessTrip aprobado/registrado cubre el instante AND trip.UseLocalTime:
      tz = zona del tramo (leg) activo en ese instante
           (viajes solo con fechas: día de salida → zona de origen; días intermedios y de regreso → zona del destino)
  elif modalidad efectiva del día == Remote (RN-140):
      tz = TeleworkLocation vigente; si no existe → zona del centro + alerta MissingTeleworkLocation
  else:
      tz = WorkSite de adscripción vigente en d
  ```
- **Bordes:** viajero sin viaje registrado → zona base y aviso "registra tu viaje" (PA-07, recomendación de 02); viaje registrado o aprobado después → recálculo (RN-145).
- **Ejemplo:** viaje CDMX→Tijuana del 10 al 14-jun-2027 con hora local; el 11-jun el turno de 09:00 se evalúa a las 09:00 `America/Tijuana` (16:00Z). `ClockIn` 09:05 PDT → sin retardo con tolerancia de 10 min.

#### RN-003 · Fijación de zona y duración en UTC
`MVP-N` · Traza: Z2, Z5; RF-MOD-009 CA2; RNF-010
- **Definición:** al registrarse el primer `ClockIn` de una jornada, su `ReferenceTimeZone` queda **fija** hasta el cierre de esa jornada, aunque los marcajes siguientes ocurran en otra zona. Toda duración = diferencia de instantes UTC. Las horas programadas (locales en la zona de referencia) se convierten a UTC con tzdb para esa fecha: hora local inexistente (salto de primavera) → primer instante válido posterior; hora ambigua (regreso de otoño) → primera ocurrencia.
- **Ejemplo (Ciudad Juárez, `America/Ciudad_Juarez`):** turno 22:00–06:00 del sáb 13-mar-2027 → 7 h reales (05:00Z–12:00Z); del sáb 6-nov-2027 → 9 h reales (04:00Z–13:00Z). Ver CP-03.

#### RN-004 · Fecha de jornada (`WorkdayDate`)
`MVP-N` · Traza: NRM-006; RF-MAR-008
- **Definición:**
  ```
  turnos candidatos = turnos programados de d-1, d, d+1 (d = fecha local del ClockIn en tz de referencia)
  c1 = { s : |ClockIn − s.StartUtc| ≤ P.Attendance.workday_association_window_minutes }
  if c1: s* = argmin |ClockIn − s.StartUtc| (empate → turno más temprano); WorkdayDate = s*.Date
  elif ∃ s : s.StartUtc ≤ ClockIn < s.EndUtc: WorkdayDate = s.Date        // retardo grande
  else: WorkdayDate = fecha local del ClockIn en la zona de referencia    // sin turno o fuera de turno
  ```
  La fecha solo cambia por corrección `ReassignWorkdayDate` (RN-160).
- **Parámetros:** `P.Attendance.workday_association_window_minutes` (240).
- **Ejemplo:** turno lun 22:00–mar 06:00; entra lun 21:55, sale mar 06:03 → una jornada con fecha lunes, 8:08 brutas. Sin turno, entra 31-dic 23:30 → fecha 31-dic.

#### RN-005 · Agrupación de tramos y jornada abierta
`MVP-N` · Traza: RF-MAR-008, RF-MAR-009, RF-MAR-010
- **Definición:** tras un `ClockOut`, un nuevo `ClockIn` se agrega a la **misma** jornada si (a) ambos pertenecen al mismo turno partido programado, o (b) el hueco < `P.Attendance.segment_merge_gap_hours` y RN-004 no lo asocia a otro turno. Si no, abre una jornada nueva; si queda con la misma `WorkdayDate` que la anterior → bandera `DoubleShift` y evaluación de RN-032. Una jornada sin `ClockOut` permanece abierta hasta `min(fin programado + P.Attendance.missing_clockout_grace_hours, ClockIn + P.Attendance.open_workday_max_hours)`; al vencer se declara `MissingPunch(ClockOut)` (RN-025) y la jornada se cierra como incompleta. Un `ClockOut` tardío (offline) se une a ella si su instante ≤ `ClockIn + open_workday_max_hours`; si no, entra con `OutOfSequence`.
- **Parámetros:** `segment_merge_gap_hours` (6), `missing_clockout_grace_hours` (4), `open_workday_max_hours` (16).
- **Ejemplo:** horario 09–14 y 16–20; marca 08:58, 14:02, 15:57, 20:01 → una jornada, 2 tramos, 9:08 trabajadas, 1:55 sin computar.

#### RN-006 · Semana laboral y semanas que cruzan un cambio de vigencia
`MVP` · Traza: NRM-025; ZG-08; RF-REP-002
- **Definición:** `WeekStart(d) = d − ((weekday(d) − L.week_start_day) mod 7)`; una jornada pertenece a la semana de su `WorkdayDate`. Si un parámetro semanal tiene versiones distintas dentro de la semana, se aplica `L.week_crossing_rule`:
  - `most_favorable` (defecto): por parámetro, el valor más favorable al trabajador: `weekly_max_ordinary_hours` → mínimo; `overtime_double_weekly_cap_hours` → mínimo (más horas triples); `overtime_triple_weekly_cap_hours` → mínimo.
  - `week_start`: valor vigente en `WeekStart`.
  - `prorate`: `Σ_{7 días} valor(día) / 7`, en minutos con truncamiento.
- **Salidas:** el resultado semanal guarda la regla y los valores usados (NRM-025 CA).
- **Ejemplo:** semana 27-dic-2027 a 2-ene-2028 (5 días con 46 h y 2 con 44 h): `most_favorable` = 44 h; `week_start` = 46 h; `prorate` = (5×46 + 2×44)/7 = 45:25 (2,725 min). Ver CP-17.

#### RN-007 · Hora oficial (`TrustedTimestamp`)
`MVP-N` · Traza: NRM-004; RF-MAR-007; SEC-014; 08 §4.5–4.6
- **Definición:**
  ```
  // 0. Antes de calcular nada: guardar el bloque `time` reclamado en JCS y su hash (D50); nunca se modifica
  ClaimedTimeJcs       = JCS(envelope.time)            // UTF-8, RFC 8785: la misma forma que cubre la firma
  ClaimedTimeJcsSha256 = SHA256(ClaimedTimeJcs)

  // 1. Predicado ÚNICO de ancla utilizable (auditoría V3-02). Se reutiliza tal cual en 05 §6.5, 07 §4.7 y TST-056/096
  HasUsableAnchor :=
         CapturedOffline
     and ValidTimeToken(deviceId, lastSync.serverInstant, lastSync.timeToken)  // HMAC del servidor, este dispositivo (05 §6.5)
     and bootId existe                                                          // dato de la captura (07 lo admite nulo)
     and bootId == lastSync.bootId                                              // mismo arranque
     and monotonicNs existe                                                     // dato de la captura (07 lo admite nulo)
     and monotonicNs >= lastSync.monotonicNs                                    // contador no regresivo
     and (monotonicNs − lastSync.monotonicNs) <= Verification.max_anchor_age   // ancla no vencida: delta monotónico ≤ 14 días
     and lastSync.serverInstant <= ServerReceivedAt

  // 2. Cálculo
  if not CapturedOffline:
      TrustedTimestamp = ServerReceivedAt                         // reloj del servidor (NTP)
      Source = ServerReceipt;      Status = ServerObserved
      timeBound = { notBefore: ServerReceivedAt, notAfter: ServerReceivedAt }
  elif HasUsableAnchor:
      TrustedTimestamp = lastSync.serverInstant + (monotonicNs − lastSync.monotonicNs)
      Source = MonotonicEstimate;  Status = AnchoredEstimate
      timeBound = { notBefore: lastSync.serverInstant, notAfter: ServerReceivedAt }
  else:
      if EmployeeDevice.LastClockOffsetMs existe:            // desfase medido por el servidor en GET /time autenticado
          TrustedTimestamp = DeviceWallClockUtc − EmployeeDevice.LastClockOffsetMs;  Source = DeviceClockCorrected
      else:
          TrustedTimestamp = DeviceWallClockUtc;                                    Source = Unverifiable
      Status = UnanchoredEstimate
      timeBound = { notBefore: null, notAfter: ServerReceivedAt }
      señal TimeUnverifiable; TimeUncertaintyReason = primera condición de (1) que falló, en este orden:
          TokenMissing (sin lastSync o sin timeToken) | TokenInvalid
          | AnchorDataMissing (captura sin bootId) | Reboot
          | AnchorDataMissing (captura sin monotonicNs) | MonotonicRegression
          | AnchorExpired | AnchorAfterReceipt

  // 3. Acotación (no toca ClaimedTimeJcs); instantes a milisegundos enteros (RN-001)
  if TrustedTimestamp > ServerReceivedAt:
      TrustedTimestamp = ServerReceivedAt; señal ClockSkewExceeded (Medium); TimeUncertaintyReason += ClampedToReceipt
  ```
  **Tabla de decisión** (fuente de verdad para TST-056 y TST-096; cualquier combinación no listada cae en la última fila aplicable):

  | Captura | `timeToken` | Arranque | Contador | Antigüedad del ancla | Ancla frente a la recepción | `TimeEvidenceStatus` | Fuente | `timeBound.notBefore` | `TimeUncertaintyReason` |
  |---|---|---|---|---|---|---|---|---|---|
  | En línea | — | — | — | — | — | `ServerObserved` | `ServerReceipt` | = recepción | `None` |
  | Offline | Válido | Igual | ≥ ancla | ≤ 14 días | ≤ recepción | `AnchoredEstimate` | `MonotonicEstimate` | ancla | `None` |
  | Offline | Válido | Igual | ≥ ancla | ≤ 14 días | > recepción | `UnanchoredEstimate` | `DeviceClockCorrected`/`Unverifiable` | `null` | `AnchorAfterReceipt` |
  | Offline | Válido | Igual | ≥ ancla | > 14 días | — | `UnanchoredEstimate` | ídem | `null` | `AnchorExpired` |
  | Offline | Válido | Igual | < ancla | — | — | `UnanchoredEstimate` | ídem | `null` | `MonotonicRegression` |
  | Offline | Válido | Igual | Ausente en la captura | — | — | `UnanchoredEstimate` | ídem | `null` | `AnchorDataMissing` |
  | Offline | Válido | Distinto (con o sin contador) | — | — | — | `UnanchoredEstimate` | ídem | `null` | `Reboot` |
  | Offline | Válido | Ausente en la captura | — | — | — | `UnanchoredEstimate` | ídem | `null` | `AnchorDataMissing` |
  | Offline | Ausente (o sin `lastSync`) | — | — | — | — | `UnanchoredEstimate` | ídem | `null` | `TokenMissing` |
  | Offline | Inválido, de otro dispositivo o con `serverInstant` alterado | — | — | — | — | `UnanchoredEstimate` | ídem | `null` | `TokenInvalid` |

  Notas de la tabla:
  - **Fuente sin ancla:** `DeviceClockCorrected` solo si existe un `LastClockOffsetMs` medido; si no, `Unverifiable`.
  - **`AnchorDataMissing`:** sin el dato no se afirma `Reboot` ni `MonotonicRegression`. El detalle técnico dice cuál faltó (`bootId` o `monotonicNs`), sin valores del dispositivo, y no hay código de señal nuevo (D35): la señal sigue siendo `TimeUnverifiable`. Nunca rechaza el marcaje (D18).
  - **Antigüedad del ancla:** se mide con el delta monotónico `monotonicNs − lastSync.monotonicNs`, no con `ServerReceivedAt − lastSync.serverInstant`; un ancla posterior a la recepción es otra falla (`AnchorAfterReceipt`). `Verification.max_anchor_age` = 14 días es una **constante de plataforma versionada**, no una política del tenant: se inyecta al cálculo y su versión queda en la evidencia del marcaje para reproducirlo con la regla de su fecha. Cambiarla, o volverla parametrizable, requiere ADR y prueba de compatibilidad.
  - **Acotación:** si la hora resultante se acota (paso 3), `TimeUncertaintyReason` agrega `ClampedToReceipt` (`AnchorExpired,ClampedToReceipt`; una estimación con ancla acotada lleva `ClampedToReceipt` sola), la fuente, el estado y la ventana no cambian, y `ClockSkewExceeded` (`Medium`) cuenta **una sola vez** aunque el desfase también pase el umbral de RN-008.

  `AnchoredEstimate` es una estimación **técnicamente computable** con un ancla autenticada; **ninguna** estimación equivale a una hora probada ante la autoridad.
  Aplica igual a kioscos offline. La hora del dispositivo **siempre** se conserva (NRM-004). El orden de procesamiento es por `TrustedTimestamp`.
- **Alcance probatorio (auditorías A-05 y V2-04):** para marcajes capturados sin conexión, `TrustedTimestamp` es una **estimación**: no es un tiempo certificado ni una prueba independiente de cuándo ocurrió el marcaje. La firma acredita que el sobre lo emitió la llave del dispositivo, y el `timeToken`, que el ancla `lastSync.serverInstant` la emitió el servidor; **ninguno** prueba que el contador monotónico, el `bootId` o la hora del dispositivo declarados sean fieles, ni que el evento no se haya fabricado durante la desconexión. **Lo único que el servidor observa es la recepción (`ServerReceivedAt`).** Reglas:
  - **Ventana de evaluación `timeBound`:** `notAfter = ServerReceivedAt` (observado). `notBefore = lastSync.serverInstant` **solo si `HasUsableAnchor`** es verdadero; en cualquier otro caso (token ausente o inválido, `bootId` o contador ausente en la captura, reinicio, contador regresivo, ancla vencida, ancla posterior a la recepción) `notBefore = null`. En línea, `notBefore = notAfter = ServerReceivedAt` (auditoría V3-04). La ventana sirve para **evaluar la plausibilidad** de la estimación (si el evento realmente se capturó después de la sincronización y las señales del dispositivo son fieles, la estimación debería caer dentro), **no** para afirmar que el evento ocurrió dentro de ella.
  - **`TimeEvidenceStatus`:** `ServerObserved` (en línea: hora de recepción observada por el servidor); `AnchoredEstimate` (offline con `HasUsableAnchor`); `UnanchoredEstimate` (offline sin `HasUsableAnchor`; `notBefore = null`).
  - **Valor reclamado intacto (D50, auditoría V3-03):** el bloque `time` del sobre se guarda **en su forma canónica JCS (RFC 8785), que es la forma que cubre la firma** (07 §4.3), en `ClaimedTimeJcs` (bytes UTF-8) con su `ClaimedTimeJcsSha256`. Se conserva su **valor semántico canónico**, no los bytes originales del cuerpo HTTP: dos envíos con distinto espacio, orden de claves o escapes producen el mismo JCS y el mismo hash. `TrustedTimestamp` es un valor derivado aparte; la acotación nunca modifica lo reclamado.
  - **Presentación:** toda hora con estado distinto de `ServerObserved` se etiqueta "estimada" en pantallas, reportes y exportaciones. Se exportan el estado, la ventana (con `notBefore` vacío si es desconocido), el valor reclamado, la razón de incertidumbre, el veredicto de atestación y la clasificación de riesgo (04 REP-028). Ningún texto del producto, del contrato ni del paquete para la autoridad presenta una hora estimada, o su ventana, como hecho certificado.
- **Ejemplo:** última sincronización 08:00:00 (monotónico 1,000,000 ms); marcaje offline con monotónico 8,200,000 ms y reloj del dispositivo 10:30 → `TrustedTimestamp` = 10:00:00; `ClockSkewSeconds` = 1,800. Ver CP-30.

#### RN-008 · Desfase de reloj y ventana offline
`MVP-N` · Traza: NRM-004; RF-MAR-006 CA2; F07, F09 de 08
- **Definición:** `ClockSkewExceeded` si `|ClockSkew| > P.Verification.clock_skew_threshold_seconds` (severidad `Medium` si offline; `Info` si en línea, porque la hora oficial ya es la del servidor). `OfflineDelayExceeded` si `SyncDelay > P.Verification.offline_max_window_hours × 3600 s` → `Medium` (marcaje `UnderReview`). Ningún marcaje se descarta por estas señales (D25).
- **Comparación exacta:** `ClockSkew = DeviceWallClockUtc − TrustedTimestamp` y `SyncDelay = ServerReceivedAt − TrustedTimestamp` son las duraciones exactas entre los instantes a milisegundos enteros de RN-001 (sin punto flotante), y se comparan con `>` estricto: la igualdad no da señal (300.000 s no la da; 300.001 s sí). Las columnas `ClockSkewSeconds` y `SyncDelaySeconds` son enteros informativos (RN-001) y no deciden la señal; quien recalcule una señal usa los instantes guardados. Si la hora se acotó a la recepción (RN-007, paso 3), ya se agregó `ClockSkewExceeded` (`Medium`) y esta regla no agrega otro: cada código cuenta una vez por marcaje.
- **Transición del camino en línea:** el detector en línea ya fusionado (BLK-F1-006) compara segundos enteros hasta que BLK-F1-013 (13e) lleve `RecordPunch` al cálculo exacto; en línea la señal es `Info` y la hora oficial es la recepción. Las señales ya emitidas no se reescriben ni se recalculan con la regla nueva.
- **Parámetros:** `clock_skew_threshold_seconds` (300), `offline_max_window_hours` (72 por defecto; configurable por empresa hasta un máximo de 168 = 7 días, D25).
- **Ejemplo:** marcaje capturado hace 80 h → se acepta `UnderReview` con `OfflineDelayExceeded`. Con ventana de 72 h, una demora de exactamente 72 h no da señal y una de 72 h + 1 ms sí.

---

## 2. De marcajes a jornada

#### RN-020 · Conjunto vigente de marcajes de una jornada
`MVP-N` · Traza: NRM-010; RF-COR-001; D14, D18
- **Definición:** `P(W) = { marcajes asociados a W } ∪ { marcajes agregados por PunchCorrection en Accepted | EmployerResolved }`, cada uno con su **valor vigente** (RN-162), excluyendo los que tengan estado vigente `Invalidated`. Los `UnderReview` se incluyen con `provisional = true` (RN-030). Correcciones en `PendingEmployee`, `PendingApproval`, `Rejected`, `NoResponse` o `Withdrawn` no alteran el cálculo (solo se muestran).

#### RN-021 · Orden y desempate
`MVP-N` · Traza: RF-MAR-004; RNF-008
- **Definición:** ordenar por (`hora vigente`, rango de tipo `ClockIn=0 < BreakEnd=1 < BreakStart=2 < ClockOut=3`, `ServerReceivedAt`, `PunchId`). Determinista e idéntico en servidor y en recálculo.

#### RN-022 · Emparejamiento (marcajes → tramos y pausas)
`MVP-N` · Traza: NRM-003, NRM-007; RF-MAR-002 CA2, RF-MAR-004
- **Definición:**
  ```
  estado = Off
  for p in P(W) ordenado:
    (Off, ClockIn)       → abre tramo; estado = Working
    (Working, BreakStart)→ abre pausa; estado = OnBreak
    (OnBreak, BreakEnd)  → cierra pausa; estado = Working
    (Working, ClockOut)  → cierra tramo; estado = Off
    (OnBreak, ClockOut)  → cierra pausa con marca ClosedByClockOut y cierra tramo; estado = Off
    (Off, ClockOut)      → anomalía MissingPunch(ClockIn); p no se empareja
    otro caso            → anomalía OutOfSequence(p); p → UnderReview; no se empareja
  fin: Working → MissingPunch(ClockOut); OnBreak → MissingPunch(BreakEnd) + MissingPunch(ClockOut)
  ```
- **Salidas:** `WorkSegment[]`, `Break[]`, anomalías. Un tramo sin inicio o sin fin **no** suma minutos (P-2). Un marcaje `OutOfSequence` tampoco, y su jornada queda `Provisional` por la causa de secuencia (RN-031).
- **Bordes:** dos `ClockIn` seguidos → el primero abre el tramo; el segundo queda `OutOfSequence`. Si la corrección invalida el primero, el recálculo usa el segundo: la jornada pierde la causa de secuencia, y la de revisión sigue mientras el segundo esté `UnderReview`.

#### RN-023 · Duplicados e idempotencia
`MVP-N` · Traza: RF-MAR-005; SEC-013; F08
- **Definición:** la clave de idempotencia es **única por (`TenantId`, `ClientPunchId`)** (fuente única: 06 `UQ_Punch_TenantId_ClientPunchId`). Ante un `ClientPunchId` ya registrado, el servidor compara con el original **trabajador, dispositivo/kiosco y hash del sobre canónico** (`EnvelopeSha256`): (a) si los tres coinciden, es un reintento legítimo y devuelve el marcaje original (mismo folio) sin crear otro; (b) si alguno difiere, responde `ClientPunchIdConflict` (409 en línea; `Rejected` en el lote) **sin incluir ningún dato del marcaje original**, registra un `RejectedSubmission` con motivo `ClientPunchIdConflict` y no crea marcaje (auditoría A-02). En el cliente, un marcaje del mismo tipo dentro de `P.Attendance.duplicate_window_seconds` después de otro aceptado no se crea. Si llegan al servidor dos marcajes del mismo tipo con `ClientPunchId` distinto y ≤ 60 s de diferencia, ambos se guardan (P-4), el segundo con señal `NearDuplicate` (`Info`) y RN-022 lo deja `OutOfSequence`.
- **Parámetros:** `duplicate_window_seconds` (60).

#### RN-024 · Marcajes fuera de orden y sincronización tardía
`MVP-N` · Traza: RF-MAR-004 CA2, RF-AUS-006 CA2; RNF-008
- **Definición:** al llegar un marcaje cuyo `TrustedTimestamp` es anterior a otros ya procesados: (1) se reinserta en el orden (RN-021); (2) se recalculan RN-004/005 para las jornadas `d−1..d+1`; (3) se recalcula todo lo dependiente (RN-223): retardos, faltas preliminares (se **anulan** si ahora hay marcaje), extras de la semana, saldos. Si la jornada pertenece a un periodo cerrado → RN-224.
- **Ejemplo:** `ClockIn` offline 08:55 que llega después de un `ClockIn` en línea de las 09:10 del mismo día → ambos se conservan; el de 08:55 abre el tramo y el de 09:10 queda `UnderReview` con `OutOfSequence` (RF-MAR-004 CA2).

#### RN-025 · Marcajes faltantes (`MissingPunch`)
`MVP-N` · Traza: NRM-007; RF-MAR-010; P-2
- **Definición:** se crea `MissingPunch(tipo)` cuando: (a) jornada abierta vence según RN-005 → `ClockOut`; (b) pausa abierta al cierre de la jornada → `BreakEnd`; (c) `ClockOut` sin `ClockIn` → `ClockIn`; (d) día programado sin marcajes ni ausencia → no es `MissingPunch` sino candidato a falta (RN-124). Notificación inmediata al trabajador con acceso a "Solicitar corrección"; al jefe si sigue abierto tras `P.Attendance.missing_punch_escalation_days`. Se resuelve **solo** por corrección `AddPunch` aceptada o por marcaje tardío sincronizado. La jornada queda `Incomplete`, sin horas estimadas.
- **Escalamiento (D59):** el instante base es la **detección definitiva** (`DetectedAtUtc`: el instante del recálculo que encuentra el faltante; en el caso (a), al vencer la jornada según RN-005), no la hora programada de salida. El plazo vence al transcurrir exactamente `missing_punch_escalation_days × 24 h` desde `DetectedAtUtc`, sobre instantes UTC (48 h por defecto; política configurable por tenant, §12.3), no en días de calendario, así que los turnos nocturnos y el cambio de horario no lo alteran. El **vencimiento** es ese instante; la **ejecución** es posterior: lo evalúa `MissingPunchDetectionJob`, que corre cada 5 min, en su primera corrida a partir del vencimiento (05 §9.2), nunca antes. Con el valor 3, no escala a las 48 h y revalida el faltante al cumplirse 72 h. Al vencer, Attendance **revalida**: si el faltante ya se resolvió, se cierra sin aviso; si sigue abierto y su ocurrencia no se escaló antes, fija `EscalatedAtUtc` y publica `MissingPunchEscalatedV1` por outbox (07 §5.2) con una **categoría de enrutamiento** (`recipient`): `Manager` si hay un jefe directo vigente con alcance sobre esa fecha (D63) y `Hr` si no lo hay (p. ej. tras una baja, o tras un traslado que deja la fecha fuera del alcance del jefe nuevo). La categoría nunca es una autorización congelada: el destinatario se revalida al entregar. Attendance solo detecta, escala y publica; no entrega, no concilia ni vuelve a publicar eventos antiguos. El escalamiento no sanciona ni declara ausencias.
- **Entrega del aviso (D59, D63):** la hace Notifications por **web**. Al entregar revalida que la ocurrencia siga abierta (si ya se resolvió, no avisa), el destinatario y su alcance, incluidos traslados y bajas: avisa al jefe directo vigente con alcance sobre esa fecha o, si no lo hay, a RH con permiso y alcance sobre el historial de esa relación laboral y ese periodo; nunca al jefe anterior sin alcance ni al extrabajador como si siguiera activo. Un administrador del tenant recibe el aviso, que lleva datos laborales, solo si tiene permiso explícito y alcance de RH u otro rol autorizado. Si no queda ningún destinatario, la entrega queda **pendiente no enrutable** y se genera una alerta operativa minimizada (solo el tenant, un conteo y una referencia opaca; sin nombres, marcajes ni detalle laboral; 05 §16); cuando vuelve a haber destinatario, la conciliación periódica la entrega una vez, sin duplicar el aviso ni perder la ocurrencia. Un aviso cuenta como entregado solo cuando se crean las notificaciones web de sus destinatarios autorizados, nunca porque el outbox procesó el evento. Correo y push son canales adicionales, no requisitos.
- **Un aviso por ocurrencia (D59):** un solo aviso por ocurrencia del faltante y canal, con la clave `OccurrenceId` (06 ENT-MissingPunch, ENT-MissingPunchEscalationNotice), y **sin recordatorios**: los reintentos técnicos y la entrega de un aviso pendiente no son recordatorios. Es una ocurrencia nueva, con su propia detección, su propio plazo y otro `OccurrenceId`, solo cuando el faltante realmente terminó por hechos o correcciones trazables y vuelve a abrirse (p. ej. se anuló la corrección o el marcaje que lo resolvía); un recálculo, un reintento o un traslado de fila no es reapertura ni da otro aviso. Una **baja laboral** no resuelve la jornada incompleta ni excluye el faltante: se escala y se deriva a RH como en la entrega. Solo lo cierran o lo excluyen hechos o correcciones trazables con motivo explícito (las dos vías de la definición, o una corrección que lo hace dejar de aplicar; 06 ENT-MissingPunch); ninguna marca técnica del escalamiento los sustituye.
- **Conciliación (D59, ADR-IMP-008):** es de **Notifications**, el consumidor, y comparte la clave del aviso (`OccurrenceId` y canal), así que el evento y la conciliación de una misma ocurrencia dan un solo aviso. Pide los datos a Attendance por un contrato de `IAttendanceQueries`, sin leer `att.MissingPunch` ni reproducir el outbox histórico; Attendance no vuelve a publicar eventos antiguos. Es **inicial y periódica**, con un **recorrido de respaldo**:
  - **Inicial (de arranque):** al arrancar su *handler* de `MissingPunchEscalatedV1` en un tenant, Notifications persiste el corte del tenant (ese instante, que los arranques posteriores no cambian) y pide, por páginas, las ocurrencias abiertas con `EscalatedAtUtc` anterior al corte: las de los eventos que se marcaron procesados sin entregarse (ADR-IMP-008). Guarda un punto de control tras persistir cada página, reintenta desde él y marca la conciliación inicial como completa solo después de persistir y procesar todas las páginas.
  - **Periódica y acotada** (por páginas y por corrida, con su propio punto de control): reintenta las entregas pendientes y no enrutables, y busca las ocurrencias abiertas escaladas desde `corte − margen` que no tienen aviso: las de una carrera con el corte y las de un evento que falló hasta quedar *poison* (05 §9.1). Su punto de control sobre `(EscalatedAtUtc, OccurrenceId)` empieza en `corte − margen` y nunca pasa de `ahora − margen`. El margen es mayor que la transacción más larga de `MissingPunchDetectionJob` más el desfase de reloj entre instancias. Hay dos riesgos. `EscalatedAtUtc` se toma antes del *commit*, así que la periódica se saltaría una fila confirmada después con un instante anterior a su punto de control. Además, una fila con `EscalatedAtUtc` anterior al corte puede confirmarse después de que la inicial leyó su página; en un despliegue escalonado, una instancia sin *handler* despacha su evento y lo marca procesado sin entregarlo. Por eso la periódica empieza antes del corte: la ventana `[corte − margen, corte)` la revisan las dos. Cada corrida vuelve a revisar la ventana de `ahora − margen`; la clave del aviso evita duplicados. El margen acota la ventana, pero no garantiza la recuperación: si una transacción más el desfase de reloj lo superan, la ocurrencia la recupera el recorrido de respaldo.
  - **Recorrido de respaldo** (periódico, por páginas y reanudable, con su propio punto de control sobre `(EscalatedAtUtc, OccurrenceId)`): en cada corrida, después de la periódica, avanza un número acotado de páginas. Cada vuelta empieza en el principio, sin límite inferior de `EscalatedAtUtc`, y revisa **todas** las ocurrencias abiertas y escaladas del tenant, incluidas las anteriores al corte y al punto de control de la periódica; avisa las que no tienen aviso. Al terminar una vuelta registra su fin y la siguiente empieza de nuevo en el principio, así que una fila confirmada después de que la vuelta pasó por su posición la revisa la vuelta siguiente. Usa el mismo contrato de `IAttendanceQueries` y la misma clave del aviso (`OccurrenceId` y canal): con el evento, la inicial o la periódica a la vez, da un solo aviso; antes de avisar revalida como la entrega (si la ocurrencia ya se resolvió, no avisa). No reproduce el outbox histórico.
- **Parámetros:** `missing_punch_escalation_days` (2; periodos de 24 h exactas sobre instantes UTC, contados desde `DetectedAtUtc`; no son días de calendario).
- **Ejemplo:** turno hasta 18:00, gracia 4 h → a las 22:00 sin salida se crea `MissingPunch(ClockOut)`; reportes muestran "incompleta" con 0 min imputados al tramo abierto.

#### RN-026 · Pausas y comida (arts. 63 y 64)
`MVP-N` · Traza: NRM-003, NRM-022; RF-MAR-003, RF-TUR-006
- **Definición:** cada tipo de pausa (`Meal`, `Rest`, `Personal`, `Lactation`, `UncountedTravel` *(nuevo)*) define `ExpectedMinutes`, `PunchRequired`, `Window`, `CanLeaveWorkplace` y `IsComputable`:
  ```
  IsComputable = tipo.IsComputableByPolicy
              OR (tipo.CanLeaveWorkplace == false AND L.break_counts_if_cannot_leave)   // art. 64, nivel F
              OR tipo == Lactation                                                    // art. 170 fr. IV
  ```
  - Pausa marcada: duración real; si `IsComputable` suma a `W_d`.
  - Pausa programada **no** marcada y `PunchRequired = false`: se descuenta `min(ExpectedMinutes, |tramos ∩ Window|)` si no es computable.
  - Pausa programada no marcada y `PunchRequired = true`: **no** se descuenta (no se inventa la pausa) y se crea alerta `BreakNotRecorded`.
  - Exceso: `BreakOverrun = real − ExpectedMinutes − P.Attendance.break_overrun_grace_minutes` si > 0 (incidencia, no retardo).
  - **Pausa sin clasificar (decisión del dueño del 28-dic-2026, BLK-F1-013):** un `BreakStart` marcado sin tipo (`BreakType` nulo, 06 `CK_Punch_BreakType`) no se rechaza ni recibe un tipo inventado. Hasta que RR. HH. la clasifique, su duración **no se descuenta** automáticamente de `W_d` ni se acredita como pausa de un tipo concreto; en el desglose aparece aparte, rotulada como **pausa sin clasificar**, con su cálculo provisional separado del trabajo acreditado. Clasificarla es un hecho nuevo, sin tocar el marcaje, y no se recalcula la historia en masa sin autorización. Su convivencia con las pausas programadas no descuenta minutos automáticamente (alineación de BLK-F1-016, partes 16a y 16b; el diseño es recomendación técnica del 28-dic-2026, `registro-de-aprobaciones.md` §3):
    - **Reserva, no liga:** primero se resuelven, sin cambio, las pausas marcadas con tipo y su liga con las programadas. Después, cada pausa programada que ninguna pausa con tipo tomó y cuya ventana traslapa una pausa sin tipo (o, mientras esa pausa no tiene fin, contiene su inicio) queda **pendiente de clasificación**. Reservarla no aprueba un tipo ni prueba que se tomó la pausa programada: una coincidencia exacta no vuelve `Meal` a la pausa sin tipo.
    - **Pendiente:** de su ventana no se descuenta ni se imputa ningún minuto, tampoco en otro tramo, y no da `BreakOverrun` ni `BreakNotRecorded` definitivos. Con varias candidatas, todas quedan pendientes, sin elegir un tipo por desempate y sin descontar dos veces. Una pausa programada que ya tomó una pausa con tipo nunca se reserva. Cada pendiente guarda su lugar en el plan de la versión de horario y los `BreakStart` que la reservan, sin afirmar una asociación confirmada (06 ENT-WorkdayRecord).
    - Las pausas programadas que ninguna pausa sin tipo toca siguen las reglas de arriba, incluida la pausa imputada (H-001), que esta alineación no ratifica.
    - Una pausa sin tipo abierta no recibe duración ni fin inventados: no suma minutos sin clasificar, pero deja pendiente la ventana que contiene su inicio. Como cualquier pausa, solo cuenta dentro de tramos cerrados (P-2), y la llegada anticipada se le aplica (RN-027). La jornada queda `Provisional` (RN-031).
    - **Ejemplos** (tramo 08:00–16:00, sin otra exclusión): sin horario, pausa sin tipo 12:00–12:30 → `W_d` 480 y 30 min sin clasificar; comida no computable programada 12:00–12:30 y pausa sin tipo 12:10–12:20 → `W_d` 480, 10 min sin clasificar y la comida pendiente, sin descontar los otros 20 ni imputar 30 en otro tramo; la misma comida marcada como `Meal` 12:00–12:30 → `W_d` 450.
  - **Pausa imputada (H-001; resolución delegada del dueño del 12-dic-2026 en el PR #337):** la pausa programada que se descuenta sin marcaje es una **pausa imputada**: un resultado del cálculo, no evidencia de que se tomó. La evidencia son los marcajes; la pausa imputada no crea ni modifica marcajes.
    - Se guarda aparte de las pausas marcadas (`deductedBreaks` en `SegmentsJson`, 06) y suma `ImputedBreakMinutes` (RN-027), que es parte de `NonComputableBreakMinutes` y no se descuenta dos veces.
    - Dondequiera que se muestre el desglose de la jornada al trabajador, al jefe o a RH, incluido el resumen semanal (RN-169), aparece separada de las pausas marcadas y rotulada como **pausa imputada, no acreditada**; nunca como descanso tomado.
    - El cálculo de `W_d` no cambia. Si una pausa no marcada puede descontarse lo decide el dictamen laboral (README §4.1, pregunta 11).
    - **Objeción:** el trabajador la objeta en el resumen semanal o, si está desactivado, desde el desglose de su jornada (P-09, abajo); la objeción entra al `TimesheetObjectionCase` existente (RN-169, D29), sin un flujo paralelo y sin inventar marcajes. Si se acredita que ese tiempo fue trabajado, el ajuste necesita un mecanismo trazable que conserve el original, ajuste el tiempo computable de la proyección y recalcule la jornada, la semana, la extra y los reportes afectados (RN-165, RN-223; en periodos cerrados, RN-224). Los tipos de corrección de RN-160 no lo representan: el tipo o la clasificación nueva se propone en un PR normativo previo a su implementación, sujeto al dictamen. Mientras no exista, el caso **no** se cierra con `NoChangeNeeded`: sigue abierto (el resumen, `Objected`) con el análisis motivado de RH, la evidencia y la ruta de revisión. **Resumen desactivado** (`P.Correction.weekly_summary_enabled = false`, §16; **decisión de diseño P-09** del dueño del 14-dic-2026 en el PR #337, §17):
      - **Decisión tomada:** el resumen sigue siendo configurable. Con el resumen desactivado, el trabajador objeta la pausa imputada desde el **desglose de su jornada** (objeción diaria). La objeción diaria reutiliza la atención y la resolución por RH de D29, con aceptación o rechazo de la corrección conforme a D14; la falta de objeción nunca implica aceptación. El caso distingue el **origen semanal o diario** y referencia obligatoriamente su evidencia: el diario conserva la fecha, el trabajador, el tenant, la versión de cálculo y evidencia inmutable de la pausa mostrada. No se fabrica un resumen, un acuse semanal ni un marcaje, y los resúmenes emitidos y sus hashes no cambian. Reintentar la misma objeción devuelve el caso existente. Si una objeción semanal también incluye esa pausa, se vinculan las dos evidencias en un solo caso, sin duplicar la gestión ni perder los demás días; también cuando una versión semanal anterior no incluía la pausa mostrada en el desglose. Cambiar la política no cierra casos abiertos.
      - **Especificación pendiente:** hoy 06 ENT-TimesheetObjectionCase exige `TimesheetId`, así que esta vía **no se implementa** hasta que un PR normativo previo especifique la evolución del contrato a partir de los requisitos que ya fija 06 (sin `TimesheetId` inventado ni resumen, acuse o marcaje fabricados; evidencia diaria inmutable; unicidad; migración *expand*): RN-169, RN-188, 06, 07, UX y las pruebas de autorización, concurrencia y cambio de política (`decision-log.md`). Mientras tanto no se crea un canal paralelo: el desglose la sigue rotulando como no acreditada y la falta de objeción no la convierte en descanso tomado ni equivale a aceptación (D14).
- **Ejemplo:** comida 60 min no computable marcada 14:00–15:10 → 70 min no computables y `BreakOverrun` de 10 min (gracia 0).

#### RN-027 · Horas efectivas trabajadas
`MVP-N` · Traza: NRM-001, NRM-003; RF-MAR-002 CA1; LFT 58
- **Definición:**
  ```
  Gross_d       = Σ (tramo.End − tramo.Start)               sobre tramos cerrados
  NonComp_d     = Σ pausas no computables dentro de tramos + pausas programadas descontadas (RN-026)
  Imputed_d     = floor(segundos de la unión de las pausas programadas descontadas sin marcaje / 60), una sola vez sobre el total (§0.1; RN-026); ya está dentro de NonComp_d y no se resta otra vez
  EarlyExcl_d   = si P.Attendance.early_arrival_counts == false: |tramos ∩ [primer ClockIn, ExpectedStart)| no cubierto por extra preautorizada; si no, 0
  W_d           = Gross_d − NonComp_d − EarlyExcl_d
  Unclass_d     = floor(segundos de las pausas sin clasificar cerradas dentro de tramos cerrados / 60), una sola vez sobre el total (§0.1; RN-026): su duración real; no está en NonComp_d ni se resta de W_d
  ```
- **Salidas:** `GrossMinutes`, `ComputableBreakMinutes`, `NonComputableBreakMinutes`, `ImputedBreakMinutes` (`Imputed_d`: la parte de `NonComputableBreakMinutes` que viene de pausas imputadas, RN-026; columna nueva en 06, nula mientras no se calcule; en las filas anteriores a la columna la completa solo el *backfill* técnico de 06 `WorkdayRecord`, con la evidencia `deductedBreaks` y las versiones de esa misma fila, `NULL` ante cualquier incertidumbre y sin el motor vigente; no es un recálculo de RN-223 ni de RN-224, no cambia `W_d`, `Revision`, exportaciones, snapshots ni resúmenes emitidos, que se muestran desde su `ContentJson` inmutable, y no es dictamen ni ratifica esta regla), `EffectiveMinutes (W_d)`, `ProvisionalMinutes` (aportados por tramos con algún marcaje `UnderReview` y por pausas sin clasificar, como unión; abajo), `DisputedMinutes` (aportados por valores `EmployerResolved`), `UnclassifiedBreakMinutes` (`Unclass_d`), banderas (RN-031).
- **Pausa sin clasificar (RN-026; alineación de BLK-F1-016):** `NonComp_d` no la incluye y `W_d` conserva su tiempo, salvo otra exclusión válida (`EarlyExcl_d` se toma una sola vez de lo que ya cuenta). `ProvisionalMinutes` es lo que queda en `W_d` de la **unión** de los instantes de los tramos con algún marcaje `UnderReview` y de las pausas sin clasificar, con el piso una vez, nunca la suma de contadores: una pausa sin clasificar dentro de un tramo en revisión no cuenta dos veces. `DisputedMinutes` no las incluye. `UnclassifiedBreakMinutes` es la duración real y **no** su aporte provisional a `W_d`: con llegada anticipada difieren. El desglose de ese aporte (`UnclassifiedProvisionalMinutes`) está pendiente (MET-018, 10 BLK-F1-016) y nada lo sustituye, ni la duración real ni un cero. La identidad `Gross_d = W_d + NonComp_d + EarlyExcl_d` sigue exacta en duraciones.
- **Ejemplo:** 08:57 entrada, comida no computable 14:00–15:10, salida 18:05 → `Gross` 548, `NonComp` 70, `W_d` = 478 (7:58). Si la comida no se marca y no es obligatoria (ventana 14–15) → 548 − 60 = 488, con `ImputedBreakMinutes` = 60.
- **Revisión pendiente (H-001):** el dictamen laboral (README §4.1, pregunta 11) **sigue pendiente**; ninguna aprobación de documentación lo sustituye. Dirección técnica propuesta, que el asesor debe validar (resolución delegada del dueño del 12-dic-2026 en el PR #337): distinguir la presencia, el tiempo efectivo a disposición del patrón, el tiempo no verificado, el descanso marcado, el descanso imputado, la extra trabajada y la autorización administrativa, sin duplicar ni perder minutos al clasificar. Campos conceptuales propuestos, sin renombrar el modelo antes del dictamen: `GrossMinutes`, `EffectiveWorkedMinutes`, `UnverifiedEarlyArrivalMinutes`, `OvertimeWorkedMinutes`, `OvertimeAuthorizedMinutes`, `OvertimePendingReviewMinutes`. Hasta el dictamen rige la fórmula de arriba. Su resultado se incorpora a RN-026, RN-027 y RN-071 antes de liberar con datos reales el cálculo laboral afectado (gate F1 → Piloto, 10 §5.3), con las pruebas de aceptación de los casos de BLK-F2-011; el desarrollo y las pruebas sintéticas continúan.

#### RN-028 · Descanso mínimo en jornada continua (art. 63)
`MVP` · Traza: NRM-022; RF-TUR-006 CA2
- **Definición:** si la jornada es continua (atributo del horario; sin horario: no partida) y `Σ pausas registradas (computables o no) < L.min_break_continuous_shift_minutes` → alerta `MinBreakNotTaken` (informativa; no altera `W_d`).
- **Ejemplo:** jornada continua de 8 h con una pausa de 20 min → alerta (faltan 10 min).

#### RN-029 · Sin redondeo en el registro; redondeo solo derivado
`MVP-N` · Traza: RF-TUR-007; NRM-001; LFT 82, 107
- **Definición:** las horas de marcaje, `W_d`, las clasificaciones de extra y la exportación para la autoridad **nunca** se redondean. Solo el layout de nómina puede redondear el total diario de `W_d` con `P.Attendance.rounding = {unit ∈ {1, 5, 10, 15}, mode ∈ {none, nearest, up}}`. El modo `down` **no existe** (retribuiría menos tiempo del trabajado) — `SUPUESTO`. El redondeo se aplica al total del día, nunca por marcaje.
- **Ejemplo:** `W_d` = 472, unidad 15: `nearest` → 465; `up` → 480; exportación legal: 472.

#### RN-030 · Marcajes en revisión dentro de los cálculos
`MVP-N` · Traza: D18; S-05 de 02; PRV-022
- **Definición:** un marcaje `UnderReview` cuenta provisionalmente en `W_d`, retardos y extras, con indicador `provisional`. Consecuencias: (1) un día con al menos un marcaje `Valid` o `UnderReview` **nunca** genera falta (RN-124); (2) incidencias derivadas de un marcaje en revisión (retardo, extra) se exportan como `provisional`; (3) al resolverse (`Valid` o `Invalidated`) se recalcula (RN-223). Suma a `W_d` y a `ProvisionalMinutes` solo dentro de un tramo: un marcaje que RN-022 deja `OutOfSequence` no se empareja ni suma minutos, antes o después de pasar a `UnderReview` (RN-031).

#### RN-031 · Estado de la jornada (banderas)
`MVP-N` · Traza: RF-MAR-010, RF-COR-005, RF-REP-010
- **Definición:** el `WorkdayRecord` lleva banderas combinables: `Open`, `Incomplete` (algún `MissingPunch` abierto), `Provisional` (algún `UnderReview`, alguna anomalía `OutOfSequence` o una pausa sin clasificar pendiente; abajo), `Corrected` (algún valor corregido), `Disputed` (algún `EmployerResolved`), `PostClose` (cambió después del cierre de su periodo), `NoAgreement` (trabajador sin convenio aceptado en esa fecha, RN-168), `Exempt` (RN-241). Las banderas se exportan siempre.
- **Pausa sin clasificar (RN-026; alineación de BLK-F1-016):** `Provisional` se enciende también siempre que la jornada tenga un `BreakStart` sin tipo pendiente de clasificación, aunque esté abierto, dure menos de un minuto o lo excluya entero la llegada anticipada: la condición no es `ProvisionalMinutes > 0`. Su causa específica es la bandera `UnclassifiedBreakPending`, que va junto con `Provisional` y nunca sustituye a sus otras causas ni a `Open` o `Incomplete`; al clasificarse se quita solo esa causa y se recalcula. No cambia el `PunchStatus` del marcaje, no crea una señal (D35) y no vuelve sospechoso un marcaje válido. Una jornada calculada con una `CalculationVersion` anterior a la 5 nunca la lleva (06 ENT-WorkdayRecord).
- **Causa de secuencia (RN-022; alineación de BLK-F1-016 con el cálculo ya implementado):** `Provisional` se enciende también con cualquier anomalía `OutOfSequence` de la jornada, desde el cálculo que la encuentra y aunque el marcaje todavía no esté `UnderReview`. Dice que el cálculo puede cambiar, no que la jornada esté mal ni que sus demás marcajes sean sospechosos. El marcaje fuera de secuencia no se empareja y no aporta minutos: la condición no es `ProvisionalMinutes > 0` y nada se cuenta dos veces. No agrega un `PunchStatus`, un código de señal (D35) ni una penalización: el marcaje lleva la señal `OutOfSequence` de RN-143 y pasa a revisión por RN-022. La causa se quita solo cuando un recálculo ya no encuentra la anomalía (una corrección o un marcaje tardío restablecen el orden), no al validar el marcaje. Revisión, secuencia y pausa sin clasificar son causas independientes que pueden coincidir, y solo la última tiene bandera propia: la de secuencia se reconoce por la anomalía `OutOfSequence` con su marcaje (`SegmentsJson` de 06 ENT-WorkdayRecord, incidencias de 07 API-Me) y la de revisión por el estado de los marcajes.

#### RN-032 · Descanso entre jornadas
`MVP` · Traza: RF-MAR-009 CA2, RF-REP-009
- **Definición:** si el hueco entre el último `ClockOut` de una jornada y el primer `ClockIn` de la siguiente < `P.Attendance.min_rest_between_workdays_hours` → alerta `ShortRestBetweenWorkdays` (informativa; la LFT no fija un mínimo general salvo regímenes especiales).
- **Parámetros:** `min_rest_between_workdays_hours` (8, `SUPUESTO`).

---

## 3. Horarios, turnos y calendario

#### RN-040 · Horario efectivo del día
`MVP` · Traza: RF-TUR-001, RF-TUR-003, RF-TUR-010
- **Definición:** para el trabajador y la fecha `d`: (1) sobrescritura de turno de `d` (cambio de turno autorizado); si no, (2) `ScheduleAssignment` vigente más específica: `Employee > PolicyGroup (mayor prioridad) > Team > WorkSite > Employer > Tenant`; (3) si no hay, "sin horario" (RN-044). Se usa la **versión** de la plantilla vigente en `d`.
- **Salidas:** `DayKind` (RN-041), tramos programados en la zona de referencia, pausas programadas, `S_d = Σ tramos programados − pausas programadas no computables`, `ExpectedStart`, `ExpectedEnd`, atributo `ContinuousShift`.
- **Ejemplo:** L–V 09:00–18:00 con comida 14–15 no computable → `S_d` = 480.

#### RN-041 · Tipos de día
`MVP` · Traza: NRM-033, NRM-035; RF-TUR-008, RF-TUR-009
- **Definición:** `DayKind ∈ {Workday, NonWorkingDay` *(nuevo)*`, RestDay, Holiday}`:
  - `RestDay` = descanso semanal **designado** (art. 69). Cada semana debe tener ≥ `L.weekly_rest_days_per_6_worked` días designados; por defecto, el domingo si es día libre del horario (art. 71), si no, el primer día libre de la semana.
  - `NonWorkingDay` = día libre adicional por la distribución acordada (p. ej., sábado en 5×2). **No** es descanso semanal: trabajar en él es tiempo extra, no "descanso laborado" — `SUPUESTO`.
  - `Holiday` = día de descanso obligatorio aplicable (RN-048) que cae en `Workday` o `NonWorkingDay`. Si cae en `RestDay`, el día sigue siendo `RestDay` con atributo `IsHoliday`.
  - `Holiday` con designación para laborar (art. 75) → atributo `DesignatedToWork` y se evalúa como día programado (retardos, faltas).
- **Ejemplo:** horario 5×2 (L–V), domingo 10-ene-2027 = `RestDay`, sábado 9-ene = `NonWorkingDay`, viernes 1-ene = `Holiday`.

#### RN-042 · Turnos rotativos
`MVP` · Traza: RF-TUR-003
- **Definición:** `pos(d) = ((d − Anchor) + Offset_cuadrilla) mod N` (índice 0). `pos` indica turno o descanso. Las sobrescrituras por fecha prevalecen (RN-040).
- **Ejemplo:** rotación de 21 días anclada el 1-ene-2027, cuadrilla B con desfase 7; el 8-ene: (7 + 7) mod 21 = 14 → posición 15 del ciclo (RF-TUR-003 CA1).

#### RN-043 · Horario flexible
`MVP` · Traza: RF-TUR-004
- **Definición:** banda de entrada `[BandStart, BandEnd]`, horas núcleo opcionales `[CoreStart, CoreEnd]`, objetivo diario `T_d` o semanal `T_w`. Referencia de retardo `LateRef = CoreStart ?? BandEnd`. Faltante de horas = `max(0, T_d − W_d)` (informativo o incidencia `HoursShortfall` según política). Para extra (RN-080): con objetivo diario, `S_d = T_d`; con objetivo semanal, `S_d = L_d` y el desborde se mide contra `T_w` (RN-081). No hay salida anticipada; hay `HoursShortfall`.
- **Ejemplo:** banda 07–10, objetivo 8 h; entra 09:45, sale 17:50 (sin pausa no computable) → sin retardo, 8:05. Entra 10:20 → retardo de 20 min antes de tolerancia (RF-TUR-004 CA2).

#### RN-044 · Personal sin horario fijo
`MVP-N` · Traza: NRM-002; RF-TUR-013; ZG-11
- **Definición:** se registran entradas y salidas y se calcula `W_d`; **no** se generan retardos, salidas anticipadas, faltas automáticas ni recordatorios de entrada. Días de descanso declarados. Para extra: `C_d = min(T_d ?? L_d, L_d)` con `L_d` según la clasificación real (RN-045). El recordatorio de jornada abierta sí aplica.

#### RN-045 · Clasificación diurna, nocturna o mixta (art. 60)
`MVP-N` · Traza: NRM-019; RF-TUR-005; L.`shift_window`, L.`mixed_night_threshold_hours`
- **Definición:**
  ```
  I = intervalos efectivos (tramos − pausas no computables), en la zona de referencia
      (para el horario: tramos programados − pausas programadas no computables)
  N = minutos reales de I cuya hora local ∈ [20:00, 24:00) ∪ [00:00, 06:00)      // L.shift_window.night
  D = |I| − N
  WorkdayType = Day si N = 0; Night si D = 0; Mixed si N < L.mixed_night_threshold_hours × 60 (210); si no, Night
  ```
  Se cuenta cada minuto real (UTC) y se etiqueta por su hora local (en cambios de horario el minuto repetido cuenta dos veces si es nocturno). **Gobierna** la clasificación del horario programado cuando el día tiene horario; la clasificación real se guarda como `ActualWorkdayType` y gobierna solo sin horario o en días no programados — `SUPUESTO` (evita que el propio tiempo extra reclasifique la jornada ordinaria).
- **Ejemplos:** 06:00–14:00 → `Day`; 15:00–22:30 → N = 150 → `Mixed` (7.5 h); 17:00–00:30 → N = 270 → `Night` (7 h); 18:00–01:00 → N = 300 → `Night`; 05:00–13:00 → N = 60 → `Mixed`.

#### RN-046 · Límite diario aplicable (`L_d`)
`MVP-N` · Traza: NRM-020, NRM-024; L.`daily_max_hours.*`, L.`minors_u16_daily_max_hours`
- **Definición:** `L_d = L.daily_max_hours[WorkdayType] × 60` (480 / 420 / 450); si el trabajador tiene < 16 años en `d`: `L_d = min(L_d, 360)`. La empresa puede fijar un valor menor (nivel `M`). Versión vigente en `d`.

#### RN-047 · Validación de horarios al programar
`MVP` · Traza: NRM-020, NRM-021, NRM-022, NRM-024, NRM-033; RF-TUR-002, RF-TUR-008, RF-TUR-012
- **Definición:** al guardar o asignar una plantilla o rotación se evalúa, por cada versión legal vigente en los próximos 60 días:

  | Regla | Condición | Acción por defecto (`P.Attendance.schedule_excess_action`: `warn` / `block`) |
  |---|---|---|
  | Diario art. 61 | `S_d > L_d` | `warn` si hay acuerdo de distribución documentado (con marca de riesgo, ZG-06); si no, `warn` + exige justificación |
  | Semanal art. 59 | `Σ S_d de la semana > tope semanal` | según política |
  | Art. 63 | `ContinuousShift` sin pausa ≥ 30 min | `warn` |
  | Art. 69 | > 6 días programados consecutivos o semana sin `RestDay` | `warn` |
  | Menores (177, 178) | < 16: > 6 h/día, periodos > 3 h sin reposo ≥ 1 h; < 18: domingo o festivo programado | `block` (nivel F) |

  60 días antes de un cambio de versión legal, se listan los horarios que lo excederán (RF-TUR-012 CA1).
- **Ejemplo:** 6×8 h en 2027 → "48 h programadas exceden el máximo semanal de 46 h vigente en 2027".

#### RN-048 · Calendario de días de descanso obligatorio
`MVP` · Traza: NRM-035; RF-TUR-009; L.`holiday.*`
- **Definición:** reglas `Fixed(MM-DD)`, `NthWeekday(mes, día, n)`, `Sexennial(10-01, año ≡ 2024 mod 6)`, `Election(entidad, fecha publicada por plataforma)` y `Company(Employer | WorkSite, CCT)`, cada una con vigencia y fundamento. Un festivo aplica al trabajador si es nacional o coincide con su razón social o centro de adscripción vigente en esa fecha.
- **Ejemplo 2027:** vie 1-ene, lun 1-feb, lun 15-mar, sáb 1-may, jue 16-sep, lun 15-nov, sáb 25-dic; jornada electoral dom 6-jun (activable por entidad).

#### RN-049 · Trabajo en domingo, descanso u obligatorio (banderas para nómina)
`MVP` · Traza: NRM-034, NRM-036; RF-HEX-007; L.`sunday_premium_min_pct`, L.`rest_day_work_additional_multiplier`, L.`holiday_work_additional_multiplier`
- **Definición:** por jornada con `W_d > 0`, según `P.Attendance.premium_day_attribution` (`workday_date` por defecto):
  - `SundayWork` si la `WorkdayDate` es domingo (aunque sea día programado: RF-HEX-007 CA2).
  - `RestDayWorkMinutes = min(W_d, L_d)` si `DayKind = RestDay`; `HolidayWorkMinutes = min(W_d, L_d)` si `Holiday` (el excedente sobre `L_d` va a extra, RN-080). Trabajo en festivo sin referencia de designación o acuerdo (art. 75) → alerta `HolidayWorkWithoutDesignation`.
  - Siempre se calcula y exporta además el **reparto por fecha calendario** (minutos por fecha local en la zona de referencia) para que nómina decida en jornadas que cruzan medianoche.
  Se exportan las banderas con los porcentajes o multiplicadores legales como dato informativo; **sin montos**.
- **Ejemplo:** sin horario, 31-dic 23:30 → 1-ene 07:30: `WorkdayDate` 31-dic (no festivo) → `HolidayWorkMinutes` = 0 con atribución por fecha de jornada; reparto calendario: 30 min el 31-dic y 450 min el 1-ene (festivo), identificados por separado (RF-MAR-008 CA2).

#### RN-050 · Séptimo día consecutivo
`MVP` · Traza: NRM-033; LFT 69
- **Definición:** si hay ≥ 7 `WorkdayDate` consecutivas con `W_d > 0` (cualquier `DayKind`) → alerta `SeventhConsecutiveDay` y bandera `WorkedWithoutWeeklyRest` *(nuevo)* en el 7º día (insumo para pago del art. 73), salvo que ese día ya tenga `RestDayWorkMinutes`.

#### RN-051 · Menores de edad
`MVP` · Traza: NRM-024, NRM-030; RF-HEX-008; D36; L.`minors_*`
- **Definición:** no se guarda la fecha de nacimiento (D36): el trabajador tiene `Turns16On` y `Turns18On` (fechas en que cumple 16 y 18 años; nulas si ya los cumplió al darse de alta). `IsUnder16(d) = Turns16On is not null AND d < Turns16On`; `IsUnder18(d) = Turns18On is not null AND d < Turns18On`. < 18: se bloquea programar domingos y festivos y autorizar extra (`L.minors_overtime_allowed = false`, `L.minors_sunday_holiday_work_allowed = false`); si se registra, se guarda (P-4) y se alerta con severidad alta. < 16: `L_d ≤ 360`, periodos ≤ 180 min, reposo ≥ 60 min entre periodos; violaciones registradas → alerta.

---

## 4. Puntualidad e incidencias

#### RN-060 · Entrada y salida esperadas
`MVP` · Traza: RF-INC-002, RF-INC-007, RF-INC-008, RF-AUS-005 CA2
- **Definición:**
  ```
  ExpectedStart = inicio del primer tramo programado
    → AuthorizedArrival si hay LateArrivalPermissionRequest Approved para d
    → fin del permiso si un HourlyLeaveRequest Approved cubre el inicio
    → +60 min si lactancia en modo "reducción al inicio"
  ExpectedEndOrdinary = fin del último tramo programado
    → AuthorizedDeparture si hay EarlyDepartureRequest Approved; −60 min si lactancia "reducción al final"
  ExpectedEndForReminders = fin de la extra preautorizada si existe; si no, ExpectedEndOrdinary
  ```
  Horario flexible: `ExpectedStart = LateRef` (RN-043) y no hay `ExpectedEndOrdinary` para salida anticipada. Las ausencias parciales aprobadas reducen los minutos esperados (RN-129).

#### RN-061 · Retardo (`LateArrival`)
`MVP` · Traza: NRM-047; RF-INC-002, RF-TUR-007
- **Definición:** solo en días programados (`Workday` o `Holiday` designado) con horario fijo o rotativo (flexible: `LateRef`, RN-043; sin horario: nunca). Con el primer `ClockIn` vigente:
  ```
  diff = ClockIn − ExpectedStart
  if P.Attendance.grace_in_minutes is null:  reportar diff > 0 como "diferencia" sin crear LateArrival   // NRM-047
  elif diff > grace_in_minutes:
      LateMinutes = diff                       si late_minutes_basis = from_scheduled_start (defecto)
                  = diff − grace_in_minutes    si late_minutes_basis = from_grace_end
      LateMinutes = min(LateMinutes, S_d)
  ```
  El regreso tardío de una pausa es `BreakOverrun` (RN-026), nunca retardo. Se recalcula al cambiar horario, permiso, corrección o al sincronizar.
- **Ejemplo:** turno 09:00, tolerancia 10: 09:08 → sin retardo; 09:11 → 11 min; 09:25 → 25 min (con `from_grace_end`: 1 y 15 min).

#### RN-062 · Retardo mayor y retardo excesivo
`MVP` · Traza: NRM-047, NRM-048; ZG-13
- **Definición:** `LateMinutes ≥ P.Attendance.major_late_threshold_minutes` → etiqueta `IsMajor`. `≥ P.Attendance.excessive_late_threshold_minutes` → incidencia `ExcessiveLateArrival` para RH. **Un día con tiempo trabajado nunca se convierte en falta.** Si el reglamento interior impide el acceso tras X min, no habrá marcaje y el día se evalúa por RN-124 (con el aviso de retardo como antecedente). Cualquier consecuencia disciplinaria sigue RN-127.

#### RN-063 · Salida anticipada (`EarlyDeparture`)
`MVP` · Traza: RF-INC-008
- **Definición:** con último `ClockOut` vigente y `grace_out_minutes` no nulo: si `ClockOut < ExpectedEndOrdinary − grace_out_minutes` → `EarlyDeparture` de `ExpectedEndOrdinary − ClockOut` minutos. Sin `ClockOut` (jornada incompleta) no hay salida anticipada. La lactancia en modo reducción no genera incidencia (NRM-045).
- **Ejemplo:** fin 18:00, sale 17:00 sin permiso → 60 min y la app ofrece "Agregar motivo / solicitar permiso" (RF-INC-008 CA2).

#### RN-064 · Pausa excedida y regreso tardío de permiso por horas
`MVP` · Traza: RF-INC-009; RF-MAR-003 CA1
- **Definición:** permiso por horas aprobado `[A, B]`: el trabajador marca `ClockOut`/`ClockIn` (o pausa tipo permiso). `PermissionMinutes = |[A, B] ∩ tiempo no trabajado|`; si el regreso `R > B + grace_in_minutes` → `LateReturn` *(nuevo)* de `R − B` minutos.
- **Ejemplo:** permiso 12:00–14:00; sale 12:01, regresa 13:55 → 114 min de permiso, sin incidencia. Regresa 14:30 → permiso 119 min (12:01–14:00) y `LateReturn` de 30 min.

#### RN-065 · Efecto del aviso de retardo (`LateArrivalNotice`)
`MVP` · Traza: RF-INC-003, RF-INC-004; D-4
- **Definición:** el aviso se liga al primer `ClockIn` de la jornada de su fecha. Etiqueta el `LateArrival`: `NotifiedInAdvance` si el aviso se creó (hora confiable de creación, aunque se haya encolado offline) antes de `ExpectedStart`; si no, `Notified`. Calcula `EtaDelta = ClockIn − ETA`. **No elimina ni justifica** el retardo, salvo `P.Attendance.late_notice_justifies = true` (entonces lo marca `Justified` en automático, sin borrarlo). Sin entrada al llegar `ExpectedEndOrdinary` → `NoArrival` y el día es candidato a falta con el aviso como antecedente (RN-124). Contador informativo de avisos por periodo.
- **Ejemplo:** turno 09:00, tolerancia 10; aviso a las 08:40 "llego 09:30"; entra 09:41 → `LateArrival` 41 min, `NotifiedInAdvance`, "+11 min sobre lo estimado".

#### RN-066 · Efecto del permiso para llegar tarde
`MVP` · Traza: RF-INC-005, RF-INC-006, RF-INC-007; D-4
- **Definición:** con permiso `Approved` (o aprobado con otra hora: `AuthorizedArrival`): `ExpectedStart = AuthorizedArrival` y la tolerancia aplica si `P.Attendance.grace_applies_after_permission` (defecto `true`, `SUPUESTO`). `PermissionMinutes = min(ClockIn, AuthorizedArrival) − PlannedStart` (solo minutos **no trabajados**; nunca se cuenta dos veces el mismo minuto), clasificado con o sin goce según el tipo. Aprobación posterior al marcaje → recálculo: el `LateArrival` se anula con historial. `Expired` o `Rejected` → sin efecto (el retardo queda y puede justificarse, RN-068). En series, cada fecha se evalúa por separado.
- **Ejemplo:** permiso sin goce hasta 11:00, turno 09:00, entra 10:55 → sin retardo; 115 min de "permiso sin goce" (RF-INC-007 CA1 ya alineado, C-08).

#### RN-067 · Efecto del permiso de salida anticipada
`MVP` · Traza: RF-INC-008
- **Definición:** con `EarlyDepartureRequest` `Approved` hasta `AuthorizedDeparture`: `PermissionMinutes = PlannedEnd − max(ClockOut, AuthorizedDeparture)`; si `ClockOut < AuthorizedDeparture − grace_out_minutes` → `EarlyDeparture` por la diferencia. Si la política es de **aviso** (`EarlyDepartureNotice`), la salida anticipada se crea igual con etiqueta `Notified`.
- **Ejemplo:** fin 18:00, permiso hasta 16:00, sale 16:02 → sin incidencia, 118 min de permiso; sale 15:30 → 120 min de permiso + `EarlyDeparture` de 30 min.

#### RN-068 · Justificación posterior
`MVP` · Traza: RF-INC-010, RF-AUS-007
- **Definición:** sobre `LateArrival`, `EarlyDeparture`, `BreakOverrun`, `LateReturn` o `UnjustifiedAbsence`, el trabajador puede enviar `Justification` dentro de `P.Attendance.justification_window_business_days` y antes del cierre del periodo; después, solo RH con motivo. Aprobada → la incidencia pasa a `Justified` (no se borra) con el `IsPaid` del tipo de justificación; rechazada → queda igual con el comentario. Si el periodo está cerrado → ajuste (RN-224).
- **Parámetros:** `justification_window_business_days` (3).

#### RN-069 · Recordatorios de marcaje
`MVP` · Traza: RF-MAR-011, RF-NOT-005; ZG-12
- **Definición:** entrada: `ExpectedStart + reminder_in_minutes` sin `ClockIn` ni ausencia, permiso o aviso; salida: `ExpectedEndForReminders + reminder_out_minutes` con jornada abierta; fin de pausa: `BreakStart + ExpectedMinutes + reminder_break_minutes`. Máximo **uno** por tipo y jornada. No se envían en `RestDay`, `NonWorkingDay`, `Holiday` no designado, ausencias ni a exentos (RN-241). Respetan la desconexión (RN-150), salvo el de salida con jornada abierta. Se programan como notificación local (funciona offline) y se cancelan al marcar.
- **Parámetros:** `reminder_in_minutes` (10), `reminder_out_minutes` (15), `reminder_break_minutes` (10).

#### RN-070 · Prohibición de multas, acumulación de retardos y sanciones
`MVP` (acumulación: `F2`) · Traza: NRM-047, NRM-048; RF-INC-013; L.`worker_fines_allowed`
- **Definición:** (1) `L.worker_fines_allowed = false` (F): no existe concepto de multa ni descuento monetario; la exportación a nómina de "tiempo no laborado" se limita a minutos realmente no trabajados (retardo, salida anticipada, permiso sin goce, falta) y nunca a múltiplos. (2) Reglas de acumulación (`F2`): contador por ventana → alerta **informativa** al jefe y a RH. (3) Una regla tipo "N retardos = 1 día sin goce" solo puede configurarse como **propuesta de suspensión disciplinaria** que exige RN-127; el sistema no la ejecuta en automático.
- **Ejemplo:** regla "4 retardos en 30 días → alerta": al 4º, alerta con el detalle; ningún efecto en nómina.

#### RN-071 · Entrada anticipada
`MVP` · Traza: RF-TUR-007 CA2; LFT 58
- **Definición:** por defecto `P.Attendance.early_arrival_counts = true` (el tiempo a disposición computa, art. 58). Activar `false` exige aceptar una advertencia legal; entonces los minutos previos a `ExpectedStart` no cubiertos por extra preautorizada se excluyen de `W_d` (RN-027) y se reportan como `EarlyArrivalExcludedMinutes`; el marcaje conserva la hora real.
- **Ejemplo:** opción en `false`, entrada 08:30 para turno 09:00 → el marcaje dice 08:30; el cómputo empieza a las 09:00; 30 min excluidos y visibles.
- **Revisión pendiente (H-001):** excluir minutos de `W_d` por falta de autorización choca con P-3 (02) y con NRM-026 (el tiempo real se registra y se computa, autorizado o no); suponer que toda llegada anticipada fue trabajo tampoco es correcto. Propuesta para el dictamen laboral (README §4.1, pregunta 11): con `false`, los minutos no se excluyen, sino que quedan como `UnverifiedEarlyArrivalMinutes`, pendientes de que el jefe o RH los clasifiquen, con objeción del trabajador. Es una propuesta de clasificación: no autoriza a borrar tiempo trabajado ni supone que toda presencia es trabajo (resolución delegada del dueño del 12-dic-2026 en el PR #337). Hasta el dictamen se conserva esta regla: `true` por defecto y advertencia legal para activar `false`.

---

## 5. Horas extra

#### RN-080 · Tope ordinario diario y excedente diario
`MVP` · Traza: NRM-020, NRM-021, NRM-026; RF-HEX-002; ZG-06
- **Definición** (base `P.Overtime.overtime_basis = agreed`, ver RN-082):
  ```
  W'_d = W_d − EmergencyMinutes_d                    (RN-089)
  Workday:        C_d = S_d                         si hay acuerdo de distribución documentado (marca DailyLegalLimitExceededByAgreement si S_d > L_d)
                  C_d = min(S_d, L_d)               si no
  NonWorkingDay:  C_d = 0
  RestDay|Holiday: C_d = 0;  Premium_d = min(W'_d, L_d)   (banderas RN-049, no son extra)
  Sin horario:    C_d = min(T_d ?? L_d, L_d)        (RN-044)
  Ordinary_d = min(W'_d, C_d)
  Excess_d   = W'_d − Ordinary_d − Premium_d
  ```
  Con `W_d` exacto, incluida la entrada anticipada si computa (RN-071). Jornadas `Incomplete` aportan solo tramos cerrados.
- **Ejemplo:** turno nocturno 22:00–05:00 (`S_d` = 420), `W_d` = 445 → `Excess_d` = 25.

#### RN-081 · Desborde semanal sobre el tope ordinario
`MVP` · Traza: NRM-020, NRM-025; RF-TUR-012 CA2
- **Definición:** `O_w = Σ Ordinary_d`; `Cap_w = min(L.weekly_max_ordinary_hours resuelto por RN-006, tope semanal de empresa o CCT si existe, T_w si horario flexible semanal) × 60`; `Overflow_w = max(0, O_w − Cap_w)`. El desborde se asigna cronológicamente a los últimos minutos ordinarios que cruzan `Cap_w` y se **reclasifica** de ordinario a excedente.
- **Ejemplo:** horario 6×8 no ajustado en la semana del 4-ene-2027: `O_w` = 2,880 > 2,760 → `Overflow_w` = 120, asignado a las 2 últimas horas del sábado. Ver CP-16.

#### RN-082 · Base de medición: jornada pactada vs. máximo legal
`MVP` · Traza: NRM-020, NRM-028; ZG-06, ZG-07
- **Definición:** siempre se calculan **dos** medidas:
  - `ExcessOverAgreed` = RN-080 + RN-081 con la base pactada (`S_d`, `T_w`). Es la base de los registros `Overtime`, de su autorización y de la clasificación dobles/triples cuando `overtime_basis = agreed` (defecto, `SUPUESTO`: la extra es la prolongación de la jornada del trabajador, art. 66).
  - `ExcessOverLegal` = mismas fórmulas con `C_d = L_d` en `Workday` y `NonWorkingDay` (o las horas del día pactado si el acuerdo documentado las fija por encima de `L_d`, con marca) y `Cap_w` legal. Es el indicador de cumplimiento de arts. 59 y 61 (RF-REP-009).
  Con `overtime_basis = legal_only`, la clasificación usa `ExcessOverLegal`.
- **Ejemplo:** horario 5×8 (40 h) en 2027; trabaja 6 h el sábado (`NonWorkingDay`) → `ExcessOverAgreed` = 360 (extra); `ExcessOverLegal` = 0 (sábado ≤ 8 h y semana 46 h ≤ 46 h). Ver CP-18.

#### RN-083 · Acumulación semanal y horas completas
`MVP` · Traza: NRM-027; CT 107/2018; L.`overtime_aggregation`
- **Definición:** `OTmin_w = Σ Excess_d + Overflow_w` (base de RN-082). `PayableHours_w = floor(OTmin_w / 60)`; `Remainder_w = OTmin_w mod 60`. `P.Overtime.remainder_handling`: `report` (defecto: el remanente se exporta en minutos sin clasificar y no se arrastra) o `pay_fraction` (mejora de empresa: se clasifican también fracciones). Todos los minutos excedentes acumulan, aunque el día no haya superado el umbral de detección (RN-087).
- **Ejemplo:** 5 días con 25 min extra → 125 min → 2 h pagables + 5 min de remanente (NRM-027 CA).

#### RN-084 · Clasificación dobles / triples / exceso ilegal y asignación a días
`MVP` · Traza: NRM-028, NRM-032; RF-HEX-006; L.`overtime_double_weekly_cap_hours`, L.`overtime_triple_weekly_cap_hours`
- **Definición:**
  ```
  DCap, TCap = topes de la semana (RN-006)
  recorrer minutos excedentes en orden cronológico; minuto m (1..OTmin_w):
     m ≤ DCap·60 → banda Double; m ≤ (DCap+TCap)·60 → banda Triple; si no → banda IllegalExcess
  hora h (1..PayableHours_w) se asigna al día donde se completa el minuto 60·h y toma la banda de ese minuto
  Double = #h en banda Double; Triple = #h en Triple; IllegalExcess = #h en IllegalExcess (se exporta como triple + alerta alta)
  Menor de 18 en algún día de la semana: todas las horas → Triple con marca MinorOvertime (art. 178) + alerta alta
  ```
  La clasificación es **independiente de la autorización** (P-3); la exportación separa autorizadas y no ratificadas (RN-086).
- **Ejemplo (2027, DCap 9, TCap 4):** excedentes lun 180, mar 120, mié 120, jue 120, vie 120 = 660 → 9 dobles (lun 3, mar 2, mié 2, jue 2) y 2 triples (vie). Con 900 min (lun 240, mar 240, mié 240, jue 180) → 9 dobles, 4 triples, 2 de exceso ilegal (NRM-028 CA).

#### RN-085 · Límites legales de extra: alertas sobre lo registrado
`MVP` · Traza: NRM-023, NRM-029; RF-REP-009; L.`overtime_max_hours_per_day`, L.`overtime_max_days_per_week`, L.`max_total_daily_hours`; ZG-05
- **Definición** (nunca bloquean el registro):

  | Alerta | Condición |
  |---|---|
  | `DailyOvertimeLimitExceeded` | `Excess_d > L.overtime_max_hours_per_day × 60` |
  | `OvertimeDaysLimitExceeded` | días con ≥ 1 minuto en banda `Double` (o en cualquier banda si `triples_count_toward_days_limit = true`; defecto `false`, S-04 de 01) > `L.overtime_max_days_per_week` |
  | `TotalDailyLimitExceeded` | `W_d − EmergencyMinutes_d > L.max_total_daily_hours × 60` (las triples cuentan, S-04) |
  | `IllegalOvertime` | `IllegalExcess > 0` |
  | `WeeklyOrdinaryLimitExceeded` | `Overflow_w^legal > 0`, con `Overflow_w^legal = max(0, Σ_d min(W'_d, C_d^legal) − Cap_w^legal)`, `C_d^legal = L_d` en `Workday` y `NonWorkingDay` (0 en `RestDay`/`Holiday`, que van a RN-049) y `Cap_w^legal = L.weekly_max_ordinary_hours` resuelto por RN-006 × 60. Mide **solo** el tope **semanal** de la jornada ordinaria (art. 59 + transitorio segundo del DOF 1-may-2026). El excedente **diario** sobre `L_d` (art. 61) ya es tiempo extraordinario (`Excess_d`, RN-080) y no se suma aquí, para no contarlo dos veces ni confundir el límite diario con el semanal; el exceso de horario **programado** sobre el art. 61 se alerta en RN-047 y MET-024. Multa: el art. 994 fr. I no menciona el art. 59 (ZG-18 de 01) |
  | `AboveArt784Threshold` (`Info`) | `OTmin_w > L.overtime_burden_threshold_weekly_hours × 60` |

- **Ejemplo:** jornada diurna de 12:30 efectivas con 8 h programadas → `TotalDailyLimitExceeded` (+30 min) y `DailyOvertimeLimitExceeded` (4:30 > 4 h). Ver CP-14.

#### RN-086 · Autorización previa, ratificación y estado de cada minuto extra
`MVP` · Traza: NRM-026, NRM-030; RF-HEX-001, RF-HEX-002, RF-HEX-003
- **Definición:** un `OvertimeRequest` `Approved` define ventanas o cantidades autorizadas por día. Cada minuto excedente es `PreAuthorized` (dentro de lo autorizado) o `Unauthorized`; estos últimos, tras ratificación, pasan a `Ratified` o `NotRatified` (con minutos y motivo). La autorización **nunca** bloquea el registro. Al autorizar se proyectan los límites (RN-085) con lo ya trabajado y lo programado: si se excederían → `P.Overtime.exceed_limit_action` (`warn_second_level` por defecto: advierte y exige 2º nivel con justificación; `block`: impide autorizar). Para menores y personas con `OvertimeRestricted` (embarazo o lactancia con riesgo, art. 166) la autorización se **bloquea** con constancia. Plazo de ratificación: hasta el cierre del periodo; después, solo RH.
- **Ejemplo:** 80 min no autorizados; el jefe ratifica 60 → 60 `Ratified` y 20 `NotRatified`, ambos visibles y exportados con su marca (RF-HEX-003 CA1).

#### RN-087 · Umbral de detección de extra no autorizada
`MVP` · Traza: RF-HEX-002
- **Definición:** al cerrar la jornada, si los minutos `Unauthorized` del día ≥ `P.Overtime.detection_threshold_minutes` → registro `Overtime` (`Unauthorized`) y notificación al jefe para ratificar. Por debajo del umbral no hay registro diario, pero los minutos acumulan (RN-083); al cierre de la semana, si los minutos no autorizados sin registro suman ≥ 60 → registro `Overtime` de tipo `WeeklyAccumulated` *(nuevo)*.
- **Parámetros:** `detection_threshold_minutes` (15).
- **Ejemplo:** fin 18:00, sale 19:20 sin autorización → `Overtime` de 80 min; sale 18:10 → sin registro, 10 min conservados. Cinco días con 13 min → registro semanal de 65 min (1 h + 5 min).

#### RN-088 · Alertas preventivas
`MVP` · Traza: RF-HEX-005
- **Definición:** (1) `OTmin_w ≥ P.Overtime.alert_pct_of_double_cap % × DCap × 60` → alerta al jefe y a RH; (2) jornada abierta cuyo `W_d` proyectado alcanzará `L_d` (o `max_total_daily_hours`) en < `P.Overtime.alert_minutes_before_daily_max` → alerta al supervisor; (3) `O_w` proyectado (trabajado + programado restante) > `Cap_w` → alerta.
- **Parámetros:** `alert_pct_of_double_cap` (80), `alert_minutes_before_daily_max` (30).
- **Ejemplo:** tope 9 h y 7:30 acumuladas el jueves → "Juan lleva 7.5 h extra esta semana (83 %)".

#### RN-089 · Prolongación por siniestro o riesgo inminente (art. 65)
`MVP` · Traza: NRM-031; L.`emergency_extension_pay_multiplier`
- **Definición:** el jefe o RH declara una ventana `EmergencyExtension` con motivo obligatorio. Los minutos trabajados dentro (`EmergencyMinutes_d`) no son extra, no consumen topes, no cuentan para `TotalDailyLimitExceeded` (se reportan aparte) y se exportan con multiplicador 1.0.

#### RN-090 · Exportación de extra para nómina
`MVP` · Traza: NRM-032; RF-HEX-006, RF-INT-002
- **Definición:** por trabajador y semana: por banda (`Double`, `Triple`, `IllegalExcess`→triple, `MinorOvertime`→triple): `Dias` (días distintos con ≥ 1 hora asignada de esa banda), `HorasExtra` (enteras), `TipoHoras` (mapeo configurable al catálogo SAT `c_TipoHoras`, no verificado en 01), separando `PreAuthorized`, `Ratified`, `NotRatified` y `Unauthorized` pendiente; remanente en minutos; `EmergencyMinutes`; banderas RN-049. Semanas que cruzan periodos de nómina: RN-225.
- **Ejemplo:** semana con 11 h (RN-084) → Dobles: `Dias` 4, `HorasExtra` 9; Triples: `Dias` 1, `HorasExtra` 2.

---

## 6. Vacaciones

#### RN-100 · Antigüedad y aniversario
`MVP` · Traza: RF-VAC-002; LFT 76
- **Definición:** `Anniversary_k = SeniorityDate + k años` (k ≥ 1); si `SeniorityDate` es 29-feb, en años no bisiestos el aniversario es 28-feb — `SUPUESTO`. En un reingreso RH decide la `SeniorityDate` (nueva `Employment`). Un cambio de `SeniorityDate` recalcula los periodos futuros y muestra a RH la diferencia de los pasados (no ajusta consumos en automático).

#### RN-101 · Derecho anual
`MVP` · Traza: NRM-037; RF-VAC-001, RF-VAC-002; L.`vacation_days_by_seniority`, L.`vacation_min_days_minors_u18`
- **Definición:** en cada aniversario se crea `VacationEntitlementPeriod(k)` con `E_k`:
  ```
  E_legal(n) = 10 + 2n                    si 1 ≤ n ≤ 5
             = 22 + 2·floor((n − 6)/5)    si n ≥ 6
  E_k = max(TablaEmpresa(k), E_legal(k)); si menor de 18 en el aniversario: max(E_k, 18)
  ```
  Una `VacationPolicy` con algún `TablaEmpresa(n) < E_legal(n)` (n = 1..50) se rechaza al guardar. Versión vigente en la fecha del aniversario.
- **Ejemplo:** antigüedad desde 15-mar-2022 → 15-mar-2027 (5 años) = 20 días; 7 años = 22; 11 años = 24; 31 años = 32.

#### RN-102 · Ventana de disfrute (6 meses) y alertas
`MVP` · Traza: NRM-040; RF-VAC-011; L.`vacation_grant_window_months`
- **Definición:** `GrantDeadline_k = Anniversary_k + 6 meses` (día inexistente → último día del mes). Si quedan días sin programar de ese periodo a `P.Vacation.alert_days_before_window_end` del vencimiento → alerta al trabajador, jefe y RH.
- **Ejemplo:** aniversario 10-mar-2027 → fecha límite 10-sep-2027; alerta el 11-ago-2027 (30 días antes).

#### RN-103 · Prescripción y días "vencidos"
`MVP` · Traza: RF-VAC-011; LFT 516; L.`labor_claim_prescription_years`
- **Definición:** `PrescriptionDate_k = GrantDeadline_k + 1 año` (exigibilidad al vencer la ventana, art. 516). Estados informativos del periodo: `PorPrescribir` desde `PrescriptionDate − 60 días`, `PrescriptionReached` después. **Nunca** se descuentan días en automático. Si `P.Vacation.expiry_marking_enabled = true` (defecto `false`), RH puede marcar "vencido" un periodo con acción explícita, motivo y advertencia legal; es reversible por ajuste.
- **Ejemplo:** aniversario 10-mar-2027 → por prescribir desde 12-jul-2028; prescripción 10-sep-2028.

#### RN-104 · Días que descuenta una solicitud
`MVP` · Traza: NRM-038; RF-VAC-005
- **Definición:** `DaysToDeduct([a, b]) = #{ d ∈ [a, b] : DayKind(d) = Workday }` según el horario o rotación del trabajador (festivos, `RestDay` y `NonWorkingDay` no descuentan); sin horario: días laborables declarados. Medios días: solo si `P.Vacation.allow_half_days` (defecto `false`).
- **Ejemplo:** horario L–V; solicitud lun 13 a dom 19-sep-2027 con festivo jue 16 → 4 días.

#### RN-105 · Saldo y orden de consumo
`MVP` · Traza: RF-VAC-003, RF-VAC-004
- **Definición:** por periodo: `Available = Generated + Adjustments − Taken − Scheduled − Pending` (las solicitudes `Pending` reservan saldo). Se consume primero el periodo más antiguo con saldo. Adelanto: solo si `P.Vacation.allow_negative_balance`, hasta `max_advance_days`, cargado al siguiente periodo. Los ajustes son movimientos compensatorios con motivo (nunca ediciones).
- **Ejemplo:** periodo 2025 con 2 disponibles y 2026 con 14; solicita 5 → 2 de 2025 y 3 de 2026.

#### RN-106 · Bloque continuo mínimo (art. 78)
`MVP` · Traza: NRM-039; ZG-17
- **Definición:** `Required_k = min(L.vacation_min_continuous_days, E_k)`. Un **bloque** es una secuencia de días de vacaciones del periodo k sin ningún `Workday` intermedio que no sea vacación (descansos y festivos intermedios no rompen). Al solicitar o aprobar: si no existe bloque ≥ `Required_k` y, tras la solicitud, `bloque_solicitado < Required_k` y `Available_k < Required_k` → `ContinuousBlockAtRisk`. `P.Vacation.continuous_block_enforcement = warn` (defecto: el trabajador confirma, art. 78 le da la potestad de distribuir) o `block`.
- **Ejemplo:** `E_k` = 14, sin vacaciones tomadas; solicita 5 días → quedarían 9 < 12 y no hay bloque → advertencia.

#### RN-107 · Traslapes
`MVP` · Traza: RF-VAC-005, RF-VAC-007, RF-AUS-002
- **Definición:** (1) festivos y descansos dentro del rango no consumen (RN-104); (2) una `MedicalLeave` validada que traslapa vacaciones programadas o en curso → los `Workday` cubiertos se **reintegran** al periodo de origen si `P.Vacation.medical_leave_interrupts_vacation` (defecto `true`, `SUPUESTO` basado en fuente secundaria; validar con abogado) y la fecha de regreso no se mueve sola; (3) no se puede solicitar sobre otra ausencia propia aprobada; (4) límite de ausencias simultáneas del equipo → advertencia o bloqueo según política.

#### RN-108 · Cancelación, regreso anticipado y reintegro
`MVP` · Traza: RF-VAC-008; LFT 79
- **Definición:** antes del inicio: si `inicio − ahora ≥ P.Vacation.auto_cancel_min_days_before` → `Cancelled` automático; si no → `CancellationRequested` con aprobación del jefe. Durante: regreso anticipado a petición del trabajador, o de la empresa con aceptación del trabajador → se reintegran los `Workday` desde la fecha de regreso. Cancelación por la empresa de vacaciones aprobadas → motivo + aceptación del trabajador. El reintegro vuelve al **periodo de origen** (conserva sus fechas límite).
- **Parámetros:** `auto_cancel_min_days_before` (5 días naturales).
- **Ejemplo:** vacaciones del 10 al 14 aprobadas; regreso anticipado el 12 → se reintegran 12, 13 y 14 y el marcaje del 12 no lleva `PunchDuringAbsence`.

#### RN-109 · Vacaciones proporcionales al término (art. 79)
`MVP` · Traza: NRM-042; RF-VAC-009
- **Definición:**
  ```
  k = años cumplidos a la fecha de baja T;  A_k = último aniversario ≤ T (A_0 = SeniorityDate)
  E_next = E_{k+1} (tabla aplicable)
  service_days = (T − A_k) + 1;  year_days = A_{k+1} − A_k  (365 o 366)
  Proportional = round_half_up(E_next × service_days / year_days, 2)
  Total = Proportional + Σ Available de periodos anteriores (los prescritos se listan aparte) − adelantos
  ```
  Se exportan días y la marca de prima ≥ `L.vacation_premium_min_pct`; sin montos.
- **Ejemplo:** `SeniorityDate` 10-mar-2024, baja 9-nov-2027 → k = 3, `E_next` = 18, `service_days` = 245, `year_days` = 366 → 12.05 días + saldo pendiente.

#### RN-110 · Constancia anual (art. 81)
`MVP` · Traza: NRM-041; RF-VAC-010; L.`vacation_annual_certificate_required`
- **Definición:** en cada aniversario se genera `VacationStatement` (antigüedad k, `E_k`, fechas programadas o "dentro de los 6 meses: hasta `GrantDeadline_k`"). Estados: `Generated → Delivered → Acknowledged`; sin acuse en 5 días → recordatorio; si cambian las fechas programadas se emite versión nueva (se conservan todas).

#### RN-111 · Vacaciones colectivas
`MVP` · Traza: RF-VAC-012
- **Definición:** RH define rango y alcance; por trabajador: `DaysToDeduct`; si `Available ≥ días` (o adelanto permitido) → `VacationRequest` `Approved` con origen `Collective` y acuse; si no → lista de excepciones para RH. Se excluyen las fechas con `MedicalLeave` o `StatutoryLeave`.

#### RN-112 · Sin compensación en dinero durante la relación
`MVP` · Traza: NRM-042; LFT 79
- **Definición:** con `Employment` vigente no existe la acción "pagar días de vacaciones"; solo RN-109 al terminar la relación.

---

## 7. Ausencias

#### RN-120 · Catálogo de tipos de ausencia y efectos
`MVP` · Traza: NRM-043, NRM-044, NRM-045, NRM-046; RF-AUS-001, RF-AUS-009
- **Definición:** cada `AbsenceType` (de sistema, mínimos no editables, o de empresa) fija: fundamento, unidad y conteo (RN-121), `IsPaid`, pagador informativo, si exige marcaje, efecto en minutos esperados, estado de asistencia, categoría de métrica (04), código de nómina, aprobador, visibilidad para el jefe ("Ausente" sin detalle) y si genera antigüedad.

| Tipo (código) | Fundamento | Conteo | ¿Marca? | Minutos esperados | Asistencia | Métrica | Bandera nómina | Aprobación |
|---|---|---|---|---|---|---|---|---|
| `MedicalLeave.GeneralIllness` | 42 fr. II; LSS | naturales (certificado) | No | 0 | Ausencia justificada | Ausentismo justificado | `INC_EG` + folio (subsidio 60 % desde 4º día, informativo) | Validación RH |
| `MedicalLeave.WorkRisk` | LSS | naturales | No | 0 | Justificada | Ausentismo por riesgo | `INC_RT` + folio | Validación RH |
| `MedicalLeave.Maternity` | 170 fr. II; LSS | naturales (42 + 42) | No | 0 | Licencia | Licencias | `INC_MAT` + folio | Validación RH |
| `StatutoryLeave.Paternity` | 132 fr. XXVII Bis | 5 laborables | No | 0 | Licencia con goce | Licencias | `LIC_PAT` | RH |
| `StatutoryLeave.Adoption` | 170 fr. II Bis | 42 naturales | No | 0 | Licencia con goce | Licencias | `LIC_ADOP` | RH |
| `StatutoryLeave.Lactation` | 170 fr. IV | horas/día, ≤ 6 meses | **Sí** | −60 o 2×30 computables | Asistencia normal | — | `LACT` (informativo) | RH |
| `StatutoryLeave.Oncology` | LSS 140 Bis; 170 Bis | naturales (certificado ≤ 28) | No | 0 | Licencia | Licencias | `LIC_140B` | Validación RH |
| `CivicDuty` | 132 fr. IX | horas o días | No (en el lapso) | − lapso | Justificada con goce | Justificada | `PER_CIV` | Jefe |
| `Commission` (sindical/Estado) | 132 fr. X | horas o días | No | − lapso | Justificada | Justificada | `COM` (goce según acuerdo) | Jefe + RH |
| `LeaveRequest` con goce (`IsPaid`) | CCT / política | días u horas | No | − lapso | Justificada con goce | Justificada | código del tipo | Jefe + RH |
| `LeaveRequest` sin goce | 423 / política | días u horas | No | − lapso | Justificada sin goce | Justificada | `PER_SG` | Jefe + RH |
| `JustifiedAbsenceUnpaid` | política | día | — | 0 | Justificada sin goce | Justificada | `FJ_SG` | Jefe/RH (vía justificación) |
| `UnjustifiedAbsence` | 47 fr. X; 784 fr. III | día | — | se mantiene | Falta | Ausentismo injustificado | `FALTA` | — (detección) |
| `DisciplinarySuspension` | 423 fr. X | ≤ 8 naturales | No | 0 | Suspensión | Separada | `SUSP` | RH con acta |
| `RelationshipSuspension` | 42 fr. III–VII | días | No | 0 | Suspensión de la relación | Separada | `SUSP42` | RH |
| `Vacation` | 76 | laborables | No | 0 | Vacaciones | — | `VAC` + prima | Jefe (+RH) |
| `BusinessTrip` (no es ausencia) | 58 | — | **Sí** (ubicación libre) | normales | Asistencia | — | — | Jefe o informativo |

#### RN-121 · Unidad de conteo
`MVP` · Traza: NRM-038, NRM-043; RF-AUS-002, RF-AUS-005
- **Definición:** `naturales`: todas las fechas del rango (incluye descansos y festivos; el `DayKind` se conserva como atributo para nómina). `laborables`: solo `Workday` del calendario del trabajador. `horas`: intervalo dentro de la jornada programada. Suspensión disciplinaria: días naturales — `SUPUESTO` (interpretación más protectora del tope de 8 días).
- **Ejemplo:** incapacidad inicial de 7 días desde el lunes → lunes a domingo (7 fechas), aunque el sábado sea `NonWorkingDay`.

#### RN-122 · Incapacidades (`MedicalLeave`)
`MVP` · Traza: NRM-044; RF-AUS-002; PRV (datos de salud)
- **Definición:** captura por RH (`Validated`) o por el trabajador con foto del certificado (`PendingValidation`). Desde `PendingValidation` se suspenden recordatorios y detección de faltas de esas fechas (provisional); si RH la rechaza (folio inválido o duplicado en el tenant), las fechas se reevalúan (RN-124). Subsecuentes y recaídas se ligan a la inicial. Rango = `[inicio, inicio + días − 1]` naturales. Solo RH ve ramo y folio; el jefe ve "Ausente".

#### RN-123 · Licencias legales
`MVP` · Traza: NRM-043, NRM-045; RF-AUS-005; L.`paternity_leave_working_days`, L.`maternity_*`, L.`lactation_*`, L.`oncology_leave`
- **Definición:**
  - **Paternidad:** las primeras `L.paternity_leave_working_days` (5) fechas `Workday` desde el inicio; no configurable a menos (nivel M).
  - **Maternidad:** las fechas las da el certificado IMSS; el sistema valida: prenatal ≥ `7 × (6 − t)` y posnatal ≤ `7 × (6 + t)` con `t ≤ 4` semanas transferidas (o `7 × max(8, 6 + t)` si se marca discapacidad u hospitalización del hijo) y advierte si no cuadra; no recalcula fechas.
  - **Adopción:** 42 naturales desde la recepción.
  - **Lactancia:** desde el parto hasta `parto + L.lactation_max_months`; modo `2 × 30 min` (pausas tipo `Lactation`, computables, sin `BreakOverrun` si cada una ≤ 30) o `reducción 60 min` (al inicio o al final, por acuerdo; RN-060).
  - **Licencia 140 Bis:** por certificado (≤ 28 días); alerta si la suma en 3 años móviles > 364.
- **Ejemplo:** paternidad desde jue 1-abr-2027 con horario L–V → 1, 2, 5, 6 y 7 de abril.

#### RN-124 · Falta preliminar y confirmada
`MVP` · Traza: NRM-046; RF-AUS-006; LFT 784 fr. III; PRV-022
- **Definición:** en `ExpectedEndOrdinary + P.Attendance.absence_detection_delay_hours` (zona de referencia), para cada día con `DayKind ∈ {Workday, Holiday designado}`:
  ```
  if Employment vigente AND sujeto a registro (RN-241) AND el día tiene horario (no aplica a "sin horario", RN-044)
     AND no hay marcajes vigentes (Valid o UnderReview) en la jornada
     AND no hay ausencia/permiso/vacación aprobada o MedicalLeave (incl. PendingValidation) que cubra el día completo
     AND no hay AbsenceNotice (→ estado "avisado, pendiente de clasificar", RN-125):
         crear UnjustifiedAbsence(Preliminary), notificar al trabajador (para justificar) y al jefe
  ```
  `Preliminary → Confirmed` al cierre del periodo o por acción de RH. Se **anula** sola si llegan marcajes tardíos o se registra una ausencia que cubra el día. Nunca se confirma con marcajes en revisión. Un `PunchAttempt` del día no impide la falta preliminar, pero se adjunta como evidencia a la notificación y a la justificación (08 §4.6).
- **Parámetros:** `absence_detection_delay_hours` (6).
- **Ejemplo:** turno mar 09:00–18:00 sin marcajes ni aviso → falta preliminar a las 00:00 del miércoles; marcajes offline del martes sincronizados el jueves → se anula con historial (CP-25).

#### RN-125 · Aviso de inasistencia (`AbsenceNotice`)
`MVP` · Traza: RF-INC-011; LFT 134 fr. V
- **Definición:** marca las fechas como `NotifiedPendingClassification` (sin falta preliminar). El jefe o RH lo clasifica en: incapacidad (al ligarse el certificado), permiso con o sin goce, vacaciones (con aceptación del trabajador) o falta (`UnjustifiedAbsence` con el aviso como antecedente). Sin clasificar al cierre → aparece en la lista previa (RN-225) y, si se cierra así, se exporta como `PendingClassification` (nunca como falta confirmada).

#### RN-126 · Alertas de faltas (art. 47 fr. X)
`MVP` · Traza: NRM-046; RF-AUS-010; L.`unjustified_absence_rescission_threshold`
- **Definición:** al confirmarse una falta, si existe una ventana de 30 días naturales que la contiene con ≥ 4 faltas `Confirmed` (umbral "> 3") → alerta a RH y al jefe con la evidencia por día (ausencia de marcaje, ausencia o rechazo de aviso, notificaciones enviadas y su entrega). Prealerta informativa con 3. Alerta adicional si hay ≥ `P.Attendance.consecutive_unjustified_alert_days` faltas en días programados consecutivos. El sistema **no** rescinde ni sanciona.
- **Ejemplo:** faltas confirmadas el 3, 10, 17 y 24-feb-2027 (21 días entre la primera y la cuarta) → alerta al confirmar la del 24.

#### RN-127 · Suspensión disciplinaria
`MVP` · Traza: NRM-048; LFT 423 fr. X, 107; L.`disciplinary_suspension_max_days`
- **Definición:** solo RH; requiere: versión del reglamento interior con fecha de depósito anterior a la conducta, acta de audiencia previa (fecha < inicio de la suspensión) y `días naturales ≤ 8`. Sin cualquiera de ellos → se rechaza. Efecto: fechas `DisciplinarySuspension` (no se espera marcaje, bandera `SUSP`), que no cuentan como faltas.
- **Ejemplo:** suspensión de 9 días → rechazada (NRM-048 CA).

#### RN-128 · Marcaje durante una ausencia
`MVP` · Traza: RF-AUS-009; P-4
- **Definición:** se registra con señal `PunchDuringAbsence` (`Info` en vacaciones o permisos, `High` en incapacidad) y alerta a RH. El tiempo trabajado cuenta en `W_d` (se paga). En vacaciones, la app ofrece el flujo de regreso anticipado (RN-108); no se reintegra solo. No aplica en fechas posteriores a un regreso anticipado registrado.

#### RN-129 · Ausencias parciales
`MVP` · Traza: RF-AUS-009 CA2; RF-INC-009
- **Definición:** permisos por horas, `CivicDuty` en horas y lactancia restan su lapso de los minutos esperados; dentro del lapso no hay retardo ni salida anticipada; los minutos se clasifican con el `IsPaid` del tipo.

#### RN-130 · Viajes y comisiones de trabajo
`MVP` · Traza: RF-MOD-004, RF-MOD-005; NRM-053
- **Definición:** un `BusinessTrip` **no** es ausencia: se espera marcaje con ubicación libre (RN-147) y aplican retardos y faltas normales con la zona del destino (RN-002). Un día de viaje sin marcajes es candidato a falta como cualquier otro, salvo `P.Travel.trip_day_without_punch = pending_classification`.

#### RN-131 · Precedencia y traslapes de ausencias
`MVP` · Traza: RF-AUS-001
- **Definición:** clasificación principal del día: `MedicalLeave > StatutoryLeave (día completo) > DisciplinarySuspension > RelationshipSuspension > Vacation > LeaveRequest (día completo) > CivicDuty/Commission > AbsenceNotice > UnjustifiedAbsence`. No se aprueban dos ausencias de día completo traslapadas, salvo `MedicalLeave`, que prevalece: vacaciones → RN-107; permisos con goce traslapados → se cancelan esas fechas con aviso.

---

## 8. Modalidades, verificación y señales de riesgo

#### RN-140 · Modalidad efectiva del día
`MVP-N` · Traza: NRM-049; 02 §4.2; RF-MOD-001..004
- **Definición:** `BusinessTrip vigente > WorkModeException aprobada > HybridPattern (del trabajador > del equipo) > WorkModeAssignment base`. Se guarda en el `WorkdayRecord` y en la exportación.

#### RN-141 · Regla de verificación efectiva y evaluación
`MVP-N` · Traza: RF-VER-010; D8, D11
- **Definición:** `VerificationRule` resuelta por jerarquía (RN-220), con variante por modalidad efectiva y por tipo de marcaje. Canal no permitido → la UI no ofrece el botón (no hay intento). Expresión: `Required = AND de grupos; grupo = OR de métodos`. Cada método devuelve `Pass | Fail | Indeterminate | Pending`. Resultado global: `Pass` si cada grupo tiene ≥ 1 `Pass`; `Pending` si algún grupo solo tiene `Pending`; en otro caso `Fail`.
- **Ejemplo:** "(QR o geocerca) y selfie": QR caducado + geocerca `Inside` + selfie-evidencia → `Pass`.

#### RN-142 · Resultado por método
`MVP-N` (facial 1:1: `F2`) · Traza: RF-VER-001..009; D11; 08 §4.2–4.3
- **Definición:**

  | Método | `Pass` | `Fail` / `Indeterminate` |
  |---|---|---|
  | Geocerca (versión vigente en `TrustedTimestamp`) | `accuracy ≤ max_accuracy_m` y `dist − r ≤ accuracy + margin_m`; o `dist + accuracy ≤ r` | `Outside(dist − r, redondeado a 10 m)`; `Indeterminate` si `accuracy > max_accuracy_m` y no cabe el círculo completo |
  | QR rotativo | firma HMAC válida, kiosco activo, `abs(ventana_QR − ventana(TrustedTimestamp)) ≤ 1` | firma falsa → **Reject** (RN-144); ventana fuera → `QrTokenExpired`; mismo código por varios trabajadores lejos del kiosco → `QrTokenReplayed` |
  | Web + IP | IP (de proxy confiable) ∈ CIDR permitidos | `IpNotAllowed`; IP de anonimizador → señal `AnonymizerIp` |
  | Ubicación libre | lectura con `accuracy ≤ max_accuracy_m` | permiso denegado → `Fail`; baja precisión → `Pass` + `LowLocationAccuracy` |
  | Selfie-evidencia (MVP, D11) | foto de la cámara de la app con rostro detectado en el dispositivo; **sin comparación** | sin foto → `Fail(SelfieMissing)`; calidad baja → `Pass` + `SelfieQualityLow` |
  | Facial 1:1 + liveness (`F2`) | `Match` | `NoMatch`/`LivenessFailed` → `Fail`; servicio caído → `Pending` (24 h) |

- **Parámetros:** `P.Verification.max_accuracy_m` (100), `margin_m` (0).
- **Ejemplo:** geocerca de 150 m; a 120 m del centro con precisión 20 m → `Inside`; a 400 m → `Outside(250 m)`.

#### RN-143 · Señales de riesgo y puntaje
`MVP-N` · Traza: RF-VER-012; SEC-021; D35; 06 §3.6.1; 08 §4.6 y §6
- **Definición:** el catálogo **canónico** de señales es el de **06 §3.6.1** (D35; CK de `time.RiskSignal.SignalCode`). Esta regla reproduce sus nombres y severidades por defecto para fijar el puntaje; ante cualquier diferencia, prevalece 06. 02, 07, 08 y 09 usan **solo** estos nombres (los alias anteriores —`LateSync`, `ClockTampering`, `DeviceRebooted`, `LowAccuracy`, `QrExpired`, `MockLocation`, `QrReuse`, `RevokedDevice`— ya no se usan). Severidad ajustable por tenant salvo `Reject`:
  - `Info`: `NearDuplicate`, `OffTripDestination`, `OutsideScheduleWork`, `EvidenceReencoded`, `PunchDuringAbsence` (en vacaciones), `ClockSkewExceeded` (en línea).
  - `Low`: `LowLocationAccuracy`, `ApproximateLocationOnly`, `SelfieQualityLow`, `SequenceGap`, `ForeignSite` (permitido), `KioskBurstPunches`, `NewDeviceLogin`, `IpLocationMismatch`, `WeakKeyStorage`, `KioskUnmanaged` (`F2`).
  - `Medium`: `ClockSkewExceeded` (offline), `TimeUnverifiable`, `OfflineDelayExceeded`, `OutOfSequence`, `ImpossibleTravel`, `SharedDevice`, `DeviceMismatch` (también un `employeeId` del sobre distinto del trabajador vinculado: el marcaje es del vinculado y va a revisión, 07 §4.3), `QrTokenExpired`, `AnonymizerIp`, `DeviceIntegrityFailed`, `DeviceRevokedAfterCapture` (teléfono del trabajador desvinculado después de la captura; RF-VER-013 CA2), `KioskRevokedAfterCapture`, `NewDevice` (24 h), `ForeignSite` (no permitido), `EvidenceNotReceived` (D35: la foto exigida por la regla no llegó dentro de la ventana offline + 7 días; mientras tanto el método queda `Pending`).
  - `High`: `MockLocationDetected`, `QrTokenReplayed`, `KioskPinMismatch`, `PunchDuringAbsence` (en incapacidad), `FaceMismatch` (`F2`), `LivenessFailed` (`F2`).
  - `Reject` (no editable; **no son señales**, no crean `Punch` ni `RiskSignal`): no atribuibles a `RejectedSubmission` (`SignatureInvalid`, `UnknownDevice` —también un dispositivo de otro tenant—, `MalformedEnvelope`, `EmployeeDeviceMismatch` —solo el `deviceId` del lote distinto del del sobre, 07 §4.2—, `KioskTokenInvalid`); atribuibles a `PunchAttempt.Reason` (`InactiveEmployment`, `QrSignatureInvalid`, `DeviceRevokedBeforeCapture` —en la sincronización offline, solo con la regla ratificada que pide RN-151—, `KioskRevokedBeforeCapture`, `ChannelNotAllowed`) (06 §3.6.1).
  Tampoco son señales los resultados de método de RN-142 (`Outside`, `Indeterminate`, `IpNotAllowed`, `SelfieMissing`), los eventos de seguridad de cuenta (sesiones concurrentes) ni la auditoría de cambios de geocerca.
  `RiskScore = Σ peso(severidad)` con pesos `Info 0, Low 10, Medium 30, High 60` (configurables).
- **Bordes:** las señales y el puntaje **nunca** generan descuentos, faltas ni sanciones (PRV-022); el trabajador ve la categoría del motivo, no la heurística. Una señal nueva se agrega primero en 06 §3.6.1.

#### RN-144 · Estado inicial del marcaje (D18)
`MVP-N` · Traza: D18; RF-VER-011; SEC-021
- **Definición:**
  ```
  if alguna señal Reject:                    no se crea Punch; PunchAttempt(motivo)
  elif Employment no vigente en TrustedTimestamp:  PunchAttempt(InactiveEmployment)          // RF-MAR-001 CA3
  else crear Punch:
     UnderReview si verificación ∈ {Fail, Indeterminate}
                 o severidad máxima ≥ P.Verification.review_min_severity (Medium)
                 o RiskScore ≥ P.Verification.risk_score_threshold (50)
                 o Pending > 24 h
     Valid en otro caso
     JustificationRequired = existe señal High (si la política lo activa)
  ```
  No existe acción "bloquear" para fallas de verificación (D18; RF-VER-011 ya alineado, C-02).
  **Revisión forzada (BLK-F1-013):** algunos hechos llevan a `UnderReview` un marcaje que el cálculo de arriba dejaría `Valid`, aunque el tenant suba `review_min_severity` o `risk_score_threshold`: siempre `OfflineDelayExceeded` (RN-008) y `TimeUnverifiable` (ninguna hora sin ancla se presenta como cierta, RN-007), y los casos de la sincronización que lo dicen (07 §4.3, RN-151, 06 `CK_Punch_BreakType`). Cada revisión forzada tiene una causa legible de un catálogo cerrado (el de 13c: `EmployeeMismatch`, `EstimateBeforeBinding`, `RevokedBeforeReceipt`, `AnchorAfterRevocation`, `BreakTypeMismatch`, `PastOfflineWindow`, `UnverifiableTime`). La causa no es una señal (D35) ni cambia el puntaje o `JustificationRequired`; se guarda con el marcaje y se ve en su detalle, y una revalidación automática (RN-145) no borra otra causa. Dónde se guarda lo define 13d/13e (10 BLK-F1-013). Un intento sigue siendo intento.
- **Ejemplo:** marcaje con `Outside` → `UnderReview`; con dos señales `Low` (20 puntos) y verificación `Pass` → `Valid`.

#### RN-145 · Revalidación automática y recálculo por aprobaciones posteriores
`MVP` · Traza: RF-MOD-003 CA2, RF-MOD-004 CA2
- **Definición:** al aprobarse un `BusinessTrip` (retroactivo ≤ `P.Travel.trip_retroactive_max_days`, defecto 7), una `WorkModeException` o un domicilio de teletrabajo que cubran la fecha de marcajes `UnderReview` cuyo **único** motivo sea de ubicación (`Outside`, `Indeterminate`, `ImpossibleTravel` sin viaje) y sin causa de revisión forzada (RN-144), se reevalúan con la regla del nuevo contexto; si pasan y no quedan señales ≥ `Medium` → `Valid` con evento `AutoRevalidated` (actor sistema, referencia a la aprobación). Siempre se recalculan zona de referencia, retardos y faltas de esas fechas.

#### RN-146 · Híbrido: porcentaje remoto y umbral del 40 %
`MVP` · Traza: NRM-049; RF-MOD-008; L.`telework_threshold_pct`
- **Definición:** por mes calendario (y en ventana móvil de 4 semanas): `RemotePctDays = jornadas con modalidad efectiva Remote / jornadas trabajadas × 100`; `RemotePctHours` análogo con `W_d`. Si cualquiera > `L.telework_threshold_pct` y el trabajador no tiene modalidad `Remote` ni acuerdo de teletrabajo vigente → alerta a RH (art. 330-A).
- **Ejemplo:** 9 de 20 jornadas remotas = 45 % → alerta.

#### RN-147 · Viajeros y personal de campo
`MVP` · Traza: NRM-051, NRM-053; RF-VER-003, RF-MOD-005, RF-VER-012 CA2
- **Definición:** ubicación libre (se registra, no restringe) + municipio y estado por geocodificación inversa. `OffTripDestination` (`Info`) si la distancia al destino declarado más cercano > `P.Travel.off_trip_destination_km` (100). `ImpossibleTravel`: velocidad entre marcajes consecutivos (haversine / Δt) > `P.Verification.impossible_travel_kmh` (250) → `Medium` sin viaje registrado, `Info` con viaje. Sin viaje registrado: zona base y aviso para registrarlo.
- **Ejemplo:** marcaje en CDMX 08:00 y en Monterrey 08:30 sin viaje → `ImpossibleTravel`.

#### RN-148 · Tiempo de traslado (política configurable)
`MVP` · Traza: NRM-053; LFT 58; S-06 y ZG-10 de 01; PA-11
- **Fundamento:** la LFT define jornada como tiempo "a disposición del patrón" (art. 58) y no regula el traslado; 01 asume (S-06) que el traslado ordenado durante la jornada es trabajo y el trayecto domicilio–centro no.
- **Definición:** el tipo de tramo se registra como atributo del `ClockIn`/`BreakEnd` (`Work`, `OrderedTravel`, `Waiting`, `Standby`) y del `ClockOut` ("hacia domicilio"); el traslado no computable se modela como pausa `UncountedTravel`.

  | Situación | Regla por defecto | Alternativas (`P.Travel.*`) |
  |---|---|---|
  | Traslado entre clientes o centros durante la jornada | Computa (piso legal; no configurable a menos) | — |
  | Domicilio ↔ centro de adscripción fijo | No computa (no se marca) | — |
  | Campo sin centro fijo: domicilio → primer cliente y último → domicilio | Computa menos `normal_commute_minutes` por tramo (defecto 0 = computa todo) | `field_home_legs = exclude` (con advertencia legal) |
  | Viaje ordenado (`BusinessTrip`) dentro del horario | Computa | — |
  | Viaje ordenado fuera del horario | Computa (`trip_travel_outside_schedule = count`) | `within_schedule_only`: el exceso se registra como `UncountedTravel` con advertencia legal |
  | Espera ordenada (aeropuerto, cliente) | Computa | — |
  | Pernocta y tiempo libre en destino | No computa (sin marcaje) | — |
  | Disponibilidad con obligación de responder | Computa si `standby_response_minutes ≤ 30` | umbral configurable |

  La política vigente se cita en el convenio de registro (RN-168).
- **Ejemplo:** técnico de campo con `normal_commute_minutes = 30`: `ClockIn` 07:10 "desde domicilio", `ClockOut` 17:40 "hacia domicilio", comida 60 no computable → `W_d` = 630 − 60 − 30 − 30 = 510.

#### RN-149 · Cruce de zonas horarias
`MVP` · Traza: Z4–Z6; RF-MOD-009
- **Definición:** la zona de cada jornada se fija en su primer `ClockIn` (RN-003); la siguiente jornada toma la zona vigente en su propio `ClockIn` (RN-002). Horario, retardo y clasificación (RN-045) se evalúan en la zona de la jornada. Si el cambio de zona hace que dos jornadas compartan `WorkdayDate`, aplica RN-005 (`DoubleShift` + RN-032). La app muestra la hora local del lugar y, si difiere, la de referencia (Z6).
- **Ejemplo:** ver CP-29 (Centro → Pacífico).

#### RN-150 · Desconexión
`MVP` · Traza: NRM-050; RF-MOD-007, RF-NOT-007; LFT 330-E fr. VI; NOM-037
- **Definición:** ventana de entrega = `[ExpectedStart, ExpectedEndForReminders + P.Attendance.disconnection_margin_minutes]` en días programados; fuera de ella, y en `RestDay`, `NonWorkingDay`, festivos, vacaciones, licencias y pausas de comida no computables, las notificaciones **no críticas** al trabajador se difieren al siguiente inicio de ventana y al remitente se le informa la hora de entrega. Excepciones: recordatorio de salida con jornada abierta, seguridad de la cuenta y contacto marcado "fuerza mayor" (motivo obligatorio, `OutOfHoursContact` en bitácora). Los plazos de respuesta (correcciones, resumen semanal) que venzan dentro de una ventana de desconexión se extienden al fin del siguiente día laboral. **Marcar nunca se bloquea**: un marcaje fuera de horario se registra con `OutsideScheduleWork` (`Info`) y entra al cómputo de extra. Obligatoria para `Remote` (y días remotos de híbridos); para el resto, activa por defecto y configurable.
- **Parámetros:** `disconnection_margin_minutes` (15).
- **Ejemplo:** Diego (remoto) termina a las 18:00; su jefe rechaza una solicitud el miércoles a las 21:00 → se entrega el jueves a las 09:00.

#### RN-151 · Kiosco y marcaje en otro centro
`MVP-N` · Traza: RF-MAR-015, RF-ADM-016, RF-VER-013; SEC-018
- **Definición:** marcaje en kiosco de un centro distinto al de adscripción → `ForeignSite` (`Low` si la política lo permite; `Medium` → `UnderReview` si no; nunca se bloquea, D18). Marcajes de un kiosco capturados antes de su revocación → aceptados con `KioskRevokedAfterCapture`; capturados después → `Reject` (en línea, la captura es la recepción y la igualdad con la revocación ya es revocado).
- **Vínculo y revocación en la sincronización offline** (teléfono del trabajador, BLK-F1-013): toda hora *offline* es una estimación, con ancla o sin ella, y la ventana de un ancla utilizable es de plausibilidad, no prueba (RN-007 «Alcance probatorio», 05 §6.5). Por eso ni la estimación ni un ancla sellada deciden de qué lado del vínculo o de la revocación cayó la captura. Deciden la recepción (`ServerReceivedAt`) y lo registrado en 06 `EmployeeDevice`:

  | Hecho | Resultado |
  |---|---|
  | `BoundAtUtc` posterior a la recepción | Lectura o reloj incoherente: falla del servidor, `RetryLater` con alerta (07 §4.4); nunca un intento |
  | Recepción igual o posterior al vínculo y estimación anterior a él | Revisión forzada (RN-144), sin señal nueva |
  | Recepción anterior a `RevokedAtUtc` | Se conserva con `DeviceRevokedAfterCapture`, que acredita la llegada del sobre con el dispositivo activo, no el acto físico |
  | Recepción igual o posterior a `RevokedAtUtc` | Revisión forzada, con `DeviceRevokedAfterCapture` solo si la estimación cae antes; un ancla sellada igual o después de `RevokedAtUtc` suma su propia causa |

  La sincronización no produce un `PunchAttempt` con `DeviceRevokedBeforeCapture` mientras no exista una regla ratificada sobre sobres construidos después de la revocación, con su evidencia, su código y su ruta de recuperación; `DeviceNotBoundAtCapture` no existe (06 no lo tiene) y solo se agregaría como motivo cerrado con una regla así. La credencial revocada sigue inactiva y no recibe anclas ni `timeToken` nuevos; liberar lo que quedó en revisión es una recuperación autorizada de RR. HH., nunca un umbral. Nada de esto toca la hora, `ClaimedTimeJcs` (D50) ni el formato del ledger. En el kiosco, el «antes» y el «después» sin conexión se fijan con su camino de sincronización (05 §7.4), sin que una estimación decida el lado.

---

## 9. Correcciones, convenio y resumen semanal

#### RN-160 · Tipos de corrección y validaciones
`MVP-N` · Traza: NRM-010; RF-COR-001
- **Definición:** `PunchCorrection.Kind ∈ {AddPunch, ChangeTime, ChangeType, InvalidatePunch, ReassignWorkdayDate}`. Validaciones al proponer: motivo de catálogo + texto obligatorios; hora propuesta ≤ ahora; al **simular** el valor propuesto, la secuencia de la jornada debe quedar válida según RN-022 (si no, se rechaza la propuesta con el error); `ReassignWorkdayDate` solo a `d ± 1`; a lo más **una** corrección abierta por marcaje (una nueva propuesta pasa la anterior a `Withdrawn`), salvo que la anterior esté marcada para la revisión explícita de RH por un conflicto entre casos de objeción: entonces una propuesta nueva de cualquier origen se rechaza con `CorrectionAlreadyOpen` y la marcada sigue hasta que RH la confirme o la retire (`SUPUESTO`, revisión `5029146904`, ADR-IMP-014 paso 6.2, Revisión de RH, punto (7)); una contrapropuesta del trabajador a una corrección de un caso de objeción hereda ese caso para todas estas comprobaciones, siguiendo `ParentCorrectionId` mientras la corrección sea una contrapropuesta, y si su madre está marcada para la revisión de RH se admite marcada (`SUPUESTO`, revisión `5029293086`, ADR-IMP-014 paso 6.2; RN-161); y salvo que una propuesta con origen en un caso de objeción **nunca** retira una corrección de **otro** caso de objeción: se rechaza con `CorrectionAlreadyOpen` y la anterior sigue (cuarta resolución del dueño del 23-dic-2026, comentario `7974140560` del PR #496, `PA-028-46`; ADR-IMP-014 pasos 6.2 y 7.7; para una `AddPunch`, que no tiene marcaje objetivo, entre casos la clave es `(TenantId, EmployeeId, WorkdayDate` efectiva`, tipo propuesto)`, sin bloquear toda la jornada, al proponer choca la de otro caso abierta (por su clave propuesta) o aplicada y vigente, y al aplicar (aceptación, aprobación sin cambios de RN-161 en el consumidor de `ApprovalDecidedV1`, con la respuesta temprana del validador, o resolución de RN-164) solo la aplicada y vigente, es decir, la que creó un marcaje que, con su valor vigente (RN-162), no está `Invalidated` y tiene el mismo tipo y la misma jornada efectiva vigentes: la primera aplicación aplica y la segunda recibe `409` (resolución del dueño de `PA-028-49`, comentario `7983007337`: la coincidencia es un conflicto potencial, y se juzga sobre la secuencia vigente con la definición conservadora de separador firme que confirmó el dueño (`PA-028-50`; ADR-IMP-014 paso 6.2): sin separador del tipo de límite opuesto entre el marcaje aplicado y la hora propuesta es un duplicado; con un separador firme (vigente, no `Invalidated` ni `UnderReview`) es otro intervalo; con uno no firme (en revisión, solo por una propuesta abierta o una operación `Pending` o `Uncertain`, o con una corrección abierta que lo invalidaría, le cambiaría el tipo o lo sacaría del intervalo) falta evidencia; dentro de no firme, «existe pero no firme» es un marcaje con su valor vigente, no `Invalidated` (en revisión o con una corrección abierta que lo quitaría), e «hipotético» el que solo existiría por una propuesta abierta o una operación `Pending` o `Uncertain`; al proponer los dos marcan, y al confirmar RH solo cuenta el que existe (`SUPUESTO`, revisión `5029651933`). El duplicado responde `CorrectionAlreadyOpen`, comprobado antes de la simulación de secuencia de este RN-160 (no `CorrectionInvalidSequence`); el otro intervalo sigue la simulación normal; y con falta de evidencia la propuesta no se rechaza ni se aplica sola: pasa a la revisión explícita de RH, sin aceptación tácita ni marcajes inventados; la definición conservadora de firme es decisión del dueño (`PA-028-50`); y en el orden inverso, una corrección que quitaría el único separador firme entre dos `AddPunch` aplicadas de casos distintos con la misma clave no se aplica al aceptarla, resolverla (RN-164) o aprobarla sin cambios (RN-161), las tres vías que aplican una corrección, y pasa a la revisión de RH con motivo auditable: antes de aplicarla se revalida la secuencia resultante en la misma operación serializada, se conservan los efectos actuales y la respuesta del trabajador y el resultado de la aplicación se registran por separado; RH no sustituye la aceptación ni retira efectos por fuera del flujo de D14 (resolución del dueño del 23-dic-2026, comentario `7983981865` del PR #496, `PA-028-50`); `SUPUESTO` (revisión `5029069505`): mientras una corrección está en revisión de RH, una aceptación o aprobación se registra como evento append-only sin aplicarla, el plazo de RN-163 queda suspendido y nunca se escribe `NoResponse` en una corrección respondida; si RH confirma, se aplica como `Accepted` con ese consentimiento, sin volver a exigir que el separador sea firme, pero sí que exista, como marcaje con su valor vigente y no `Invalidated`; uno hipotético, solo por una propuesta abierta o una operación `Pending` o `Uncertain`, no cuenta (la confirmación sustituye la firmeza, nunca la existencia: si la secuencia resultante dejaría dos efectos aplicados con la misma clave sin ningún separador, también en el orden inverso, responde `CorrectionAlreadyOpen`, no aplica, conserva los efectos actuales y la corrección sigue marcada, y RH solo puede retirarla; así el mismo estado final da `409` en los dos órdenes; revisiones `5029558749` y `5029606978`), y si no había respuesta, vuelve a `PendingEmployee` con un plazo nuevo, sin marca pero con la confirmación de RH registrada, de modo que al aceptarla después no se vuelve a exigir la firmeza (solo la existencia de un separador, el duplicado y las comprobaciones duras; si fallan, «revisión al aplicar», sin `NoResponse`; esa misma «revisión al aplicar» vale para cualquier corrección no marcada a la que al aplicar le falla o la marca una comprobación (duplicado, separador que existe pero ya no es firme u orden inverso; uno hipotético cuenta como ningún separador y es un duplicado, revisión `5029895594`), revisión `5029837812`; `SUPUESTO`, revisión `5029740857`); ADR-IMP-014 paso 6.2); la clave restringe propuestas en conflicto, no la captura de marcajes reales: quinta resolución del dueño del 23-dic-2026, comentario `7982590021`, `PA-028-48`); una corrección nunca modifica el `Punch` (P-1). Se puede corregir una corrección (cadena).
- **Clasificar una pausa sin clasificar (propuesta, no es un tipo vigente; 10 BLK-F1-016):** sería un tipo de corrección nuevo, nombre propuesto `ClassifyBreak`, por el flujo de D14, RN-161, RN-162 y RN-164, sin un flujo paralelo de RR. HH. y sin reutilizar `ChangeType`, que cambia `PunchType` y no `BreakType`: el `BreakStart` como marcaje objetivo, un tipo propuesto cerrado, motivo y evidencia, la versión esperada y la simulación del emparejamiento (RN-026). Se aplicaría como hecho nuevo, sin tocar el `Punch` ni su JCS, con el recálculo de RN-223 (RN-224 en un periodo cerrado). No entra a `PunchCorrection.Kind` sin un PR normativo previo a su implementación.
- **Ejemplo:** jornada con `ClockIn` 09:00 y sin salida; `AddPunch(ClockOut, 08:30)` → rechazada por secuencia inválida.

#### RN-161 · Quién propone y cómo se acuerda
`MVP-N` · Traza: RF-COR-002, RF-COR-003, RF-COR-004; §5.3 de 02
- **Definición:**

  | Origen | Estado inicial | Se considera **acordada** cuando |
  |---|---|---|
  | Trabajador | `PendingApproval` (ruta: jefe o RH según `P.Correction.employee_request_approver`) | el aprobador la aprueba **sin cambios** (al aplicar corren las mismas comprobaciones que en la aceptación, incluido el orden inverso de RN-160, resolución del dueño de `PA-028-50`, ADR-IMP-014 paso 6.2; una contrapropuesta a una corrección de un caso hereda ese caso y pasa las comprobaciones al proponer y al aplicar, `SUPUESTO`; la aprobación es asíncrona, ADR-020: el validador responde temprano y el consumidor de `ApprovalDecidedV1` aplica y repite las comprobaciones bajo el bloqueo, y si fallan registra la decisión pendiente de revisión de RH y avisa a RH, sin descartarla, `SUPUESTO`, ADR-IMP-014 paso 6.2, Aprobación asíncrona) |
  | Jefe (si `P.Correction.manager_can_propose`, sobre su equipo) o RH (en su alcance) | `PendingEmployee` | el trabajador la acepta |
  | Aprobador que modifica la solicitud del trabajador | nueva propuesta `PendingEmployee` ligada (contrapropuesta) | el trabajador acepta la contrapropuesta |

  Evidencia de cada aceptación: usuario autenticado, hora confiable, dispositivo, IP, hash del contenido aceptado; reautenticación si `P.Correction.reauth_on_accept`. Nadie acepta una corrección sobre su propio registro en nombre de otro.

  **Primer aprobador de una corrección pedida por el trabajador** (resolución del dueño del 22-dic-2026, PA-F2-004-43, opción (c)): `P.Correction.employee_request_approver` es la **única** fuente de ese valor. La ruta de `PunchCorrection` (RN-200, 06 ENT-ApprovalRoute) define el escalamiento y su nivel 1 guarda una referencia tipada a esta clave, sin copiar su valor ni permitir otra elección del primer aprobador. El aprobador se resuelve al abrir el flujo con el mismo criterio de BLK-F1-019 (19h): el valor de la clave para el trabajador en la fecha del sujeto; jefe directo si lo dice y existe y no es el propio trabajador; RH del alcance en los demás casos (A-1, A-2). La ruta congelada guarda la versión de la política aplicada y el resultado, y un cambio posterior de la política no modifica el expediente.

#### RN-162 · Valor vigente
`MVP-N` · Traza: NRM-010; RF-COR-001, RF-COR-007
- **Definición:** `valor_vigente(punch) = original` sobre el que se aplican, en orden de resolución, las correcciones `Accepted` y `EmployerResolved`. Banderas: `Corrected`, `Disputed` (si alguna `EmployerResolved` afecta el valor vigente), `CorrectionOrigin`. Los marcajes agregados por corrección llevan canal `Correction`.
- **Ejemplo:** salida original 18:00, corrección aceptada a 19:00 → reportes: "19:00 (corregido; original 18:00)".

#### RN-163 · Plazos y falta de respuesta
`MVP-N` · Traza: RF-COR-005; D14
- **Definición:** el trabajador tiene `P.Correction.employee_response_days` días naturales desde la **entrega** de la notificación (RN-150 puede diferirla); recordatorios `reminders_days_before` antes del vencimiento; al vencer → `NoResponse`. **No hay aceptación tácita** (D14). `SUPUESTO` (ADR-IMP-014 paso 6.2, revisión `5029069505`): el plazo queda suspendido mientras la corrección está en revisión explícita de RH por un conflicto entre casos de objeción, y el vencimiento nunca escribe `NoResponse` en una corrección que el trabajador ya respondió (RN-160; ADR-IMP-014 paso 6.2); también cuando a la aceptación de una corrección no marcada le falla o la marca una comprobación al aplicar (duplicado, que responde `409 CorrectionAlreadyOpen`; separador que existe pero ya no es firme; u orden inverso): la aceptación queda registrada y la corrección pasa a la revisión de RH («revisión al aplicar») con el plazo suspendido (`SUPUESTO`, revisiones `5029698953` y `5029837812`).
- **Parámetros:** `employee_response_days` (5), `reminders_days_before` ([3, 1]).

#### RN-164 · Resolución por el empleador (D14)
`MVP-N` · Traza: D14; RF-COR-005; F15 de 08
- **Definición:** desde `Rejected` o `NoResponse` de una propuesta del empleador, RH (no el jefe) puede: `Withdrawn`, nueva propuesta, o `EmployerResolved` con justificación y evidencia **obligatorias**. El usuario que resuelve no puede ser el trabajador afectado. Efecto: cambia el valor vigente, bandera `Disputed` en jornada, reportes, exportación de nómina y exportación para la autoridad (sección "correcciones no aceptadas"); notificación al trabajador con la justificación; indicador `CorrectionWithoutConsent` (alta) en el tablero de cumplimiento.

#### RN-165 · Efecto de las correcciones en cálculos y exportaciones
`MVP-N` · Traza: RF-COR-001 CA2, RF-INT-002
- **Definición:** al pasar a `Accepted` o `EmployerResolved` → recálculo (RN-223) de la jornada, la semana (extra), incidencias, faltas y saldos. Las pendientes no alteran cálculos. Toda exportación incluye original, corrección, autor, aceptación o disputa y fechas.

#### RN-166 · Correcciones sobre periodos cerrados y ventana del trabajador
`MVP` · Traza: RF-COR-008, RF-INT-001
- **Definición:** el trabajador puede solicitar correcciones de jornadas con `WorkdayDate ≥ hoy − P.Correction.employee_request_window_days`. Si la jornada está en un periodo cerrado, la solicitud se marca `Extemporaneous` y la aprueba **RH** (no el jefe). Las correcciones nacidas de una objeción del resumen semanal (RN-169) se admiten aunque la ventana haya vencido. Toda corrección aceptada sobre periodo cerrado genera un ajuste (RN-224).
- **Parámetros:** `employee_request_window_days` (30).

#### RN-167 · Correcciones masivas
`MVP` · Traza: RF-COR-006; RF-INC-012
- **Definición:** un lote crea **una** corrección individual por trabajador, cada una con su propio ciclo y aceptación; seguimiento de avance del lote. No existen aceptación, aprobación ni `EmployerResolved` masivos — `SUPUESTO` (la resolución por el empleador exige justificación individual).

#### RN-168 · Convenio de registro (D15)
`MVP-N` · Traza: NRM-014, NRM-015; RF-ADM-013; D15; ZG-02, ZG-19
- **Definición:** `TimeRecordingAgreement` por razón social; no se publica si falta alguna sección obligatoria de NRM-015. Estado del trabajador: `WithoutAgreement`, `Accepted(versión)` o `PendingReacceptance`. Canales de aceptación: app/web (evidencia RN-161), papel escaneado, cláusula de CCT o reglamento interior (con referencia); todos válidos y registrados con su canal. Al publicarse una versión nueva, los trabajadores quedan `PendingReacceptance` y sus registros siguen ligados a la **última versión aceptada**, con bandera `NewerVersionPending`. **No aceptar no bloquea el marcaje** (D15): las jornadas llevan `NoAgreement` y el trabajador aparece en el tablero y en la exportación como "sin convenio vigente aceptado"; recordatorios respetando la desconexión.

#### RN-169 · Resumen semanal y conformidad (D21, D29, D37)
`MVP` · Traza: NRM-016; RF-COR-009; D14, D21, D29, D37
- **Definición:** activo por defecto (`P.Correction.weekly_summary_enabled = true`), periodo **semanal** (D21). Se genera por trabajador `P.Correction.summary_delay_hours` después del fin de la semana (para recibir sincronizaciones tardías) y se entrega en su ventana laboral. Contiene, por día: marcajes con valor vigente, correcciones y estado, `W_d`, pausas imputadas separadas de las marcadas y rotuladas como no acreditadas (RN-026), extra clasificada (provisional), ausencias e incidencias; más el hash canónico del contenido ligado a las cabezas de la cadena. El trabajador tiene `summary_response_days` días **naturales** desde la entrega (D37; los vencimientos dentro de la desconexión se extienden, RN-150). Respuestas: `Acknowledged`; `Objected` (días y motivo) → crea **un solo** `TimesheetObjectionCase` para RH con todos los días objetados (D29), que RH resuelve con correcciones de origen RH (`PendingEmployee`, ligadas al caso con `ObjectionCaseId`) que el trabajador acepta o rechaza (D14), o cerrando el caso con explicación (`NoChangeNeeded`) solo cuando la investigación acredita que no procede ningún cambio, nunca porque los tipos de corrección vigentes (RN-160) no puedan representar el ajuste: entonces el caso sigue abierto con el análisis motivado, la evidencia y la ruta de revisión (pausa imputada: RN-026); o `NoResponse` al vencer el plazo (sin aceptación tácita). Cualquier cambio posterior en esa semana emite una **versión nueva**; la respuesta anterior queda como evidencia de la versión respondida. No bloquea la nómina. No se genera para exentos ni para semanas sin relación laboral vigente.
- **Pausa sin clasificar (RN-026; alineación de BLK-F1-016):** la forma vigente del contenido canónico (forma 1) queda congelada: no recibe la causa `UnclassifiedBreakPending` ni los minutos, intervalos o ventanas de la pausa, y no se reserializa. Una jornada con pausa sin clasificar sigue diciendo `Provisional`, un valor que la forma 1 ya tenía, y su `W_d` la conserva sin descuento. Mostrarla aparte en el resumen requiere una forma 2 (propuesta, 10 BLK-F1-016) con los minutos reales, la causa según la cobertura, los intervalos cerrados y las ventanas candidatas, nunca como tipo acreditado ni minutos imputados. Se emitiría solo por un cambio real de contenido o de forma de una semana que se genera o recalcula normalmente, sin reemisión masiva, y la respuesta a una versión de forma 1 no migra a la forma 2.
- **Parámetros:** `summary_delay_hours` (6; máximo 24, D37), `summary_response_days` (5).
- **Generación, entrega y plazo** (resolución del dueño del 19-dic-2026, `PA-028-1` de BLK-F1-028): son tres cosas distintas y cada una se mide por separado.
  - **Generación:** `summary_delay_hours` después del cierre de la semana laboral en la zona de referencia del trabajador. Por defecto **6 h**, configurable, para dejar margen a sincronizaciones tardías y a reintentos del job dentro de las **24 h** de D37, que son el máximo para generar (la clave no admite más de 24). TST-084 mide que el resumen se genere dentro de esa ventana. Un resumen que no se generó a tiempo (por ejemplo, porque el job no corrió) se genera igual en cuanto se pueda, nunca se omite, y cuenta como generado fuera de la ventana de D37.
  - **Entrega:** en la ventana laboral del trabajador (RN-150); puede ser posterior a la generación.
  - **Plazo de respuesta:** `summary_response_days` días naturales desde la **entrega**, no desde la generación ni desde el cierre; un resumen tardío conserva su plazo completo.
  - Hasta el 19-dic-2026 el valor por defecto era 24 h. El código vigente lo conserva hasta un PR de código posterior que alinea el catálogo de políticas y coordina los valores ya guardados (06 §9.3); el comportamiento no cambia antes de ese PR.
  - **Paso de 24 h a 6 h** (resolución del dueño del 22-dic-2026): con 24 h el job queda sin margen dentro de D37, así que:
    - los tenants **nuevos** reciben 6 h; el máximo sigue siendo 24 h (D37);
    - **sin fila se hereda el catálogo** (segunda resolución del dueño del 22-dic-2026): sin fila vigente ni excepción aplicable en `org.PolicyValue` (ningún nivel de RN-220 define la clave en la fecha), rige el valor del catálogo, que es **6 h desde la vigencia del cambio**. No se fabrica una fila histórica para quien no la tiene (06 §9.3). `SUPUESTO:` el aprovisionamiento deja de sembrar esta clave, así que un tenant nuevo hereda las 6 h del catálogo;
    - un valor de 24 h ya guardado pasa a 6 h **solo** cuando su historial demuestra que es la semilla sin modificaciones (la semilla de 24 h **demostrablemente intacta**, 06 §9.3); se conservan las elecciones explícitas del tenant, incluida una de 24 h, y los valores de procedencia incierta. La ausencia de autor o de motivo **no** demuestra que una fila sea semilla;
    - el cambio genera un **listado de excepciones** para revisión: se reportan los valores de procedencia incierta, y también los conservados por elección explícita de 24 h;
    - se conservan las vigencias y los históricos de `org.PolicyValue` (ninguna versión se borra ni se reescribe; la semilla intacta se cierra en la vigencia del cambio, salvo, `SUPUESTO` como en 06 §9.3, la que tiene `ValidFrom` igual o posterior a esa vigencia: cerrarla violaría `CHECK (ValidTo IS NULL OR ValidTo > ValidFrom)`, así que se conserva, sigue aplicando 24 h y se reporta en el listado de excepciones como «semilla posterior a la vigencia») y el máximo de 24 h de D37;
    - el cambio se versiona **por vigencia** (`ValidFrom` de 06 ENT-PolicyValue): los resúmenes ya emitidos no se alteran (cada versión es `ContentImmutable`) y la nueva espera rige para las semanas que cierran a partir de su vigencia;
    - repetir la migración no cambia nada más (es idempotente). TST-084 prueba la migración repetida, el alta nueva y la configuración explícita de 24 h.
- **Cabeza de la cadena** (`PA-028-8` y `PA-028-14`): el hash del contenido se liga a la cabeza de la cadena **del trabajador** al generar (una por trabajador, 05 §5.5), o a ninguna si todavía no tiene cadena (06 ENT-Timesheet).
- **Un caso por versión objetada** (`PA-028-4`; D29, D37): cada versión efectivamente objetada tiene **un** `TimesheetObjectionCase` con todos sus días objetados. El caso de una versión nueva se vincula con los antecedentes de la misma semana (los casos y las respuestas de versiones anteriores) y con las correcciones que comparten, para que ninguna corrección produzca efectos dos veces y no se pierda evidencia. Precisión del dueño del 22-dic-2026: los casos de una semana se relacionan con **vínculos explícitos** (06 ENT-TimesheetObjectionCaseLink), sin editar el contenido de las versiones; una corrección tiene un **único** caso originador, el de `ObjectionCaseId`, y los demás casos la referencian en Attendance por su id, con unicidad por tenant, caso y corrección; cada vínculo valida el trabajador y la jornada; consultar una corrección común desde dos casos nunca la vuelve a aplicar. **Referencias automáticas** (segunda resolución del dueño del 22-dic-2026; ADR-IMP-014 punto 7): al abrir el caso de una versión nueva, Attendance recorre los casos previos vinculados del mismo resumen y crea la referencia a una corrección solo cuando comprueba la relación entre versiones, el tenant, el trabajador, la corrección de origen y que la jornada efectiva corresponde con los días objetados (RN-005); la coincidencia de fecha sola no basta. Conserva el único `ObjectionCaseId` original, registra la procedencia y deduplica por tenant, caso y corrección; un reintento no vuelve a aplicar la corrección. Ante una ambigüedad no vincula: deja una revisión explícita para RH, con alcance y trazabilidad. No hay ruta manual para el flujo normal. La aceptación (`Acknowledged`) de una versión **nunca** se traslada a una versión nueva: cada versión tiene su propia respuesta (RN-188). La futura objeción diaria con el resumen desactivado (P-09 del PR #337, H-001, sin fusionar al 19-dic-2026) se coordina con este caso sin fabricar una versión semanal.
- **Cierre sin cambios** (`PA-028-15`): RH cierra un caso como `NoChangeNeeded` solo con una **explicación obligatoria**. La transición se registra como `att.AttendanceEvent` y la explicación como `att.AttendanceNote`, ligada por `NoteId` (06 §3.7). En un caso con un vínculo `ReferenceReview` (06 ENT-TimesheetObjectionCaseLink), todo cierre, no solo `NoChangeNeeded`, exige la explicación documentada de RH de por qué procede el código de cierre, y `NoChangeNeeded` solo procede si RH verifica que no hace falta cambiar nada (cuarta resolución del dueño del 23-dic-2026, comentario `7974140560` del PR #496, `PA-028-46`; ADR-IMP-014 punto 7.7); en los demás casos la regla no cambia. Si procede suprimir el texto (retención o ARCO, siempre después de `IsHeld()`, D28), se suprime la nota y la transición se conserva. La falta de un mecanismo para corregir una pausa no justifica cerrar el caso como `NoChangeNeeded` (H-001, PR #337).
- **Correcciones del caso** (`PA-028-10`, opción a; ADR-IMP-014): RH las propone desde el caso. Attendance valida el tenant, el trabajador, la autorización de RH, que el caso esté `InProgress`, las fechas y la concurrencia, y llama a un puerto de `TimeTracking.Contracts` que conserva las reglas de la corrección (RN-160…RN-166) y su idempotencia. `POST /corrections` no acepta el vínculo con un caso (`objectionCaseId`) sin esa validación (07 API-Corrections). Precisiones del dueño del 22-dic-2026:
  - **Fechas:** la `WorkdayDate` efectiva de la jornada que se corrige, resuelta en el servidor según RN-005 (incluidos los cruces de medianoche), pertenece a los días objetados del caso (`ObjectedDatesJson`). En una reasignación (`ReassignWorkdayDate`) se valida la jornada de origen y el alcance sobre la de destino, y se recalculan las dos fechas. La semana completa no autoriza; un caso accesible con una jornada ajena a sus días objetados se rechaza con `422 ObjectionDateMismatch` (07).
  - **Concurrencia:** Attendance serializa la admisión y el cierre por tenant y caso; antes de invocar el puerto valida `InProgress` y persiste una operación pendiente con un id idempotente, que TimeTracking usa para deduplicar. Al confirmar, registra el vínculo y finaliza la operación; tras una caída o una respuesta perdida reconcilia por ese id antes de permitir el cierre, y el cierre comprueba bajo la misma exclusión que no quedan operaciones pendientes o inciertas. Sin transacción SQL abierta durante la llamada (05 §3.5) y no solo con dos lecturas de estado (ADR-IMP-014, 06 ENT-TimesheetObjectionCaseOperation).

#### RN-170 · Revisión de marcajes vs. corrección
`MVP-N` · Traza: RF-VER-014
- **Definición:** **validar** un marcaje `UnderReview` es un evento de estado (`PunchReview`), no una corrección, y no requiere aceptación del trabajador. **Invalidarlo** sí es corrección (`InvalidatePunch`, `PendingEmployee`); mientras tanto, el marcaje sigue `UnderReview` y en el cómputo. El revisor no puede ser el propio trabajador.

---

## 10. Máquinas de estado

Convenciones: toda transición es un **evento append-only** con actor, hora confiable y motivo; "Notif." = notificación sujeta a RN-150. Estados de solicitudes según `RequestStatus` (`Pending`, `Approved`, `Rejected`, `Cancelled`, `Expired`); subestados propuestos se marcan *(nuevo)*.

#### RN-180 · `Punch` (`PunchStatus`)
`MVP-N` · Traza: D18; RF-MAR-017, RF-VER-011, RF-VER-014

| Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| — | Recepción | Trabajador / kiosco / sistema (sync) | RN-007, RN-141..144 | `Valid` / `UnderReview` / (`PunchAttempt`) | Comprobante; recálculo; Notif. al revisor si `UnderReview` |
| `UnderReview` | Validar | Jefe o RH en alcance (≠ trabajador) | evidencia revisada | `Valid` | Notif. al trabajador; comprobante actualizado |
| `UnderReview` | `AutoRevalidated` | Sistema | RN-145 | `Valid` | referencia a la aprobación |
| `UnderReview` / `Valid` | Corrección `InvalidatePunch` → `Accepted` / `EmployerResolved` | Trabajador / RH | RN-164 | `Invalidated` | recálculo; `Disputed` si `EmployerResolved` |
| `Valid` | Reabrir revisión | RH | motivo obligatorio | `UnderReview` | bitácora; Notif. |
| `Invalidated` | — | — | terminal (se puede proponer `AddPunch`) | — | — |

#### RN-181 · `LateArrivalNotice`
`MVP` · Traza: RF-INC-003, RF-INC-004

| Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| (cliente) `Queued` | Reconexión | App | — | `Sent` | conserva hora real de creación |
| — | Enviar | Trabajador | ETA obligatoria; antes de su primer `ClockIn` del día | `Sent` | Notif. inmediata al jefe y delegado (excepción crítica configurable) |
| `Sent` | Actualizar ETA | Trabajador | — | `Sent` (versión +1) | Notif. de actualización |
| `Sent` | "Enterado" / comentario | Jefe | — | `Sent` (atributo) | Notif. al trabajador |
| `Sent` | Primer `ClockIn` | Sistema | RN-065 | `Linked` | etiqueta el retardo |
| `Sent` | Llega `ExpectedEndOrdinary` sin entrada | Sistema | — | `NoArrival` | sugiere aviso de inasistencia; antecedente de RN-124 |
| `Sent` | Cancelar | Trabajador | sin `ClockIn` | `Cancelled` | Notif. |

#### RN-182 · `LateArrivalPermissionRequest`
`MVP` · Traza: RF-INC-005..007; RF-NOT-006

| Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| — | Solicitar | Trabajador | anticipación ≥ `P.Attendance.late_permission_min_notice` (si no: sugiere aviso o "extemporánea" si se permite) | `Pending` | Notif. al aprobador (RN-200); escalamiento RN-203 |
| `Pending` | Aprobar (opcional otra hora) | Aprobador | ≠ solicitante (RN-201); comentario opcional | `Approved` | `ExpectedStart` = hora autorizada; recálculo si ya marcó |
| `Pending` | Rechazar | Aprobador | comentario obligatorio | `Rejected` | Notif. |
| `Pending` | Cancelar | Trabajador | — | `Cancelled` | Notif. al aprobador |
| `Pending` | Llega la hora solicitada sin resolución | Sistema | — | `Expired` | retardo normal; puede justificar |
| `Approved` | Cancelar antes de la hora autorizada | Trabajador | — | `Cancelled` | Notif.; recálculo |
| `Approved` | Revocar | RH | motivo; antes de la fecha o con recálculo | `Cancelled` | bitácora |

#### RN-183 · `EarlyDepartureRequest` y `HourlyLeaveRequest`
`MVP` · Traza: RF-INC-008, RF-INC-009
- Igual que RN-182, con: expiración al llegar la hora de salida solicitada (o el inicio del permiso por horas); al aprobar, `ExpectedEndOrdinary` (RN-060) o el lapso del permiso (RN-129). Si la política es de **aviso**, se usa `EarlyDepartureNotice` con estados `Sent → Linked` (al `ClockOut`) como RN-181.

#### RN-184 · `VacationRequest`
`MVP` · Traza: RF-VAC-005..008, RF-VAC-012

| Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| — | Solicitar | Trabajador | saldo o adelanto (RN-105), traslapes (RN-107), bloque (RN-106), anticipación | `Pending` | reserva saldo; Notif. |
| `Pending` | Aprobar nivel i < n | Aprobador i | RN-201, RN-204 | `Pending` (nivel i+1) | Notif. siguiente nivel |
| `Pending` | Aprobar último nivel | Aprobador n | — | `Approved` | días a "programados"; crea ausencias por día; cancela recordatorios y faltas |
| `Pending` | Contraproponer fechas | Jefe | revalida saldo | `Pending` / `CounterProposed` *(nuevo)* | Notif. al trabajador |
| `CounterProposed` | Aceptar / rechazar | Trabajador | — | `Approved` / `Rejected` | — |
| `Pending` | Rechazar | Aprobador | comentario obligatorio | `Rejected` | libera reserva |
| `Pending` | Cancelar | Trabajador | — | `Cancelled` | libera reserva |
| `Pending` | Llega la fecha de inicio sin resolución | Sistema | — | `Expired` | libera reserva; Notif. |
| `Approved` | Solicitar cancelación | Trabajador | RN-108 | `Cancelled` (auto) / `CancellationRequested` *(nuevo)* | reintegro |
| `CancellationRequested` | Aprobar / rechazar | Jefe | — | `Cancelled` / `Approved` | reintegro si se aprueba |
| `Approved` | Regreso anticipado / incapacidad (RN-107) / cancelación por la empresa con aceptación | Trabajador / RH | RN-108 | `Approved` (días reintegrados) | movimiento de saldo con referencia |

#### RN-185 · Ausencias: `LeaveRequest`, `AbsenceNotice`, `MedicalLeave`, `UnjustifiedAbsence`
`MVP` · Traza: RF-AUS-002..007, RF-INC-011
- **`LeaveRequest`:** mismo ciclo que RN-184 (sin contrapropuesta); valida máximos y bolsas por tipo; sin goce exige confirmación "no se pagarán estos días".
- **`AbsenceNotice`:** `Sent → Classified(tipo destino)`; al cierre sin clasificar → exportado `PendingClassification` (RN-125).
- **`MedicalLeave`:** `PendingValidation → Validated | Rejected` (RH; folio único en el tenant); `Validated → Superseded` *(nuevo)* si se reemplaza por certificado corregido (con historial).
- **`UnjustifiedAbsence`:**

  | Estado | Evento | Actor | → Estado | Efectos |
  |---|---|---|---|---|
  | — | Detección (RN-124) | Sistema | `Preliminary` | Notif. trabajador y jefe |
  | `Preliminary` | Marcajes tardíos / ausencia registrada | Sistema | `Annulled` *(nuevo)* | historial |
  | `Preliminary` | Cierre de periodo / RH confirma | Sistema / RH | `Confirmed` | RN-126 |
  | `Preliminary` / `Confirmed` | Justificación aprobada | Jefe / RH | `Reclassified` *(nuevo)* (tipo destino) | ajuste si periodo cerrado |

#### RN-186 · `OvertimeRequest` y `Overtime`
`MVP` · Traza: RF-HEX-001..003

| Entidad / Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| `OvertimeRequest` — | Solicitar / asignar | Trabajador / jefe | RN-086 (límites, menores, protección) | `Pending` / `Approved` (asignación directa; aceptación del trabajador opcional por política) | `ExpectedEndForReminders` |
| `Pending` | Aprobar / rechazar / cancelar | Aprobador / trabajador | 2º nivel si excede límites | `Approved` / `Rejected` / `Cancelled` | Notif. |
| `Pending` | Pasa la ventana solicitada | Sistema | — | `Expired` | lo trabajado entra como `Unauthorized` |
| `Overtime` — | Cierre de jornada o semana (RN-087) | Sistema | umbral | `Unauthorized` | Notif. al jefe |
| `Unauthorized` | Ratificar total / parcial / rechazar | Jefe (RH tras cierre) | motivo en parcial o rechazo | `Ratified` / `PartiallyRatified` *(nuevo)* / `NotRatified` | el tiempo permanece registrado y clasificado |

#### RN-187 · `PunchCorrection` (`CorrectionStatus`)
`MVP-N` · Traza: D14; RF-COR-002..005

| Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| — | Proponer (empleador) | Jefe / RH | RN-160, RN-161 | `PendingEmployee` | Notif.; plazo RN-163 |
| — | Solicitar (trabajador) | Trabajador | RN-160, RN-166 | `PendingApproval` | Notif. al aprobador; escalamiento |
| `PendingApproval` | Aprobar sin cambios | Aprobador | RN-201; si no está marcada para la revisión de RH ni la marcaría el orden inverso (resolución del dueño, `PA-028-50`, RN-160) ni el criterio de tres salidas al aplicar (separador que existe pero ya no es firme; si la marcaría, «revisión al aplicar», `SUPUESTO`, revisión `5029837812`, ADR-IMP-014 paso 6.2); si no, la aprobación queda registrada pendiente de revisión de RH, sin aplicar (forma `SUPUESTO`), y la primera decisión registrada gana (RN-203): otra posterior → `409 RequestAlreadyResolved`, sin evento (`SUPUESTO`); se aplica en el consumidor de `ApprovalDecidedV1`, que repite las comprobaciones bajo el bloqueo y, si fallan, registra la aprobación pendiente de revisión de RH y avisa a RH, sin descartarla (`SUPUESTO`, ADR-IMP-014 paso 6.2, Aprobación asíncrona) | `Accepted` | recálculo |
| `PendingApproval` | Aprobar con cambios | Aprobador | si la solicitud está marcada para la revisión de RH → `409 CorrectionAlreadyOpen`, sin cambios, sin retiro ni contrapropuesta, hasta que RH levante la marca (`SUPUESTO`, ADR-IMP-014 paso 6.2, punto (7)); si la solicitud hereda un caso, la contrapropuesta lo hereda y pasa las comprobaciones de RN-160 al proponer: una `AddPunch` duplicada → `409 CorrectionAlreadyOpen` del validador sin retirar la solicitud; si aparece en el consumidor, el retiro y la contrapropuesta, que van juntos en su transacción, no se escriben y la solicitud queda marcada con la decisión registrada; con un separador no firme, se admite marcada para la revisión de RH (`SUPUESTO`, ADR-IMP-014 paso 6.2); si RH confirma una aprobación con cambios registrada, repite las comprobaciones al proponer sobre la contrapropuesta construida con esos `changes` y escribe juntos el retiro y la contrapropuesta `PendingEmployee` (marcada si el separador no es firme), y con un duplicado responde `409 CorrectionAlreadyOpen` y la solicitud sigue marcada; la solicitud original **nunca** se aplica; si RH retira, `Withdrawn` sin contrapropuesta (`SUPUESTO`, revisión `5029499996`, ADR-IMP-014 paso 6.2, tabla de la confirmación de RH) | `Withdrawn` + nueva `PendingEmployee` ligada | Notif. |
| `PendingApproval` | Rechazar | Aprobador | comentario; si está marcada para la revisión de RH, el rechazo queda registrado pendiente de revisión y la solicitud sigue `PendingApproval` hasta que RH confirme (entonces `Rejected`) o la retire; la primera decisión registrada cierra el paso en `Requests` (RN-203): otra posterior → `409 RequestAlreadyResolved`, sin evento (`SUPUESTO`, ADR-IMP-014 paso 6.2, punto (7)) | `Rejected` | Notif. |
| `PendingApproval` (marcada para la revisión de RH) | Retirar | RH | solo mientras está marcada; una `PendingApproval` no marcada sigue sin retiro (`409 InvalidStateTransition`); si el paso de aprobación sigue abierto en `Requests` (sin decisión registrada), se cierra con `CancelApprovalV1` (`SUPUESTO`, revisión `5030000000`, ADR-IMP-014 paso 6.2, Revisión de RH, punto (4)) | `Withdrawn`, sin contrapropuesta; la decisión registrada del aprobador, si la hay, se conserva en la cadena | Notif. |
| `PendingApproval`, `PendingEmployee`, `Rejected` o `NoResponse` (marcada para la revisión de RH) | Confirmar la revisión | RH | motivo auditado; bajo `PunchLocks.Worker`, revalida según la tabla de la confirmación de RH (existencia de un separador, no su firmeza, el duplicado y las comprobaciones duras); si no pasa → `409 CorrectionAlreadyOpen` y sigue marcada (`SUPUESTO`, ADR-IMP-014 paso 6.2, Revisión de RH, puntos (3), (5), (6) y (7)) | según la decisión registrada: `Accepted` (aceptación o aprobación sin cambios), `Rejected` (rechazo del aprobador), `Withdrawn` + nueva `PendingEmployee` ligada (aprobación con cambios), `EmployerResolved` (resolución de RN-164), `PendingEmployee` sin marca (sin respuesta) o el mismo estado sin marca (rechazo del trabajador, o `PendingApproval` sin decisión) | recálculo si aplica; Notif. |
| `PendingEmployee` | Aceptar | Trabajador | evidencia; si no está marcada para la revisión de RH ni la marcaría el orden inverso (resolución del dueño, `PA-028-50`, RN-160) ni el criterio de tres salidas al aplicar (separador que existe pero ya no es firme; si la marcaría, «revisión al aplicar», `SUPUESTO`, revisión `5029837812`, ADR-IMP-014 paso 6.2); si no, la respuesta queda registrada pendiente de revisión de RH, sin aplicar (forma `SUPUESTO`), y la primera decisión registrada gana (RN-203): otra posterior → `409 RequestAlreadyResolved`, sin evento (`SUPUESTO`); si la corrección no está marcada y al aplicar le falla o la marca una comprobación (una `AddPunch` duplicada, también la segunda de dos abiertas por RN-005 o cuando el único separador es hipotético; un separador que existe pero ya no es firme; o el orden inverso) → la aceptación queda registrada pendiente, la corrección se marca para la revisión de RH por la «revisión al aplicar», con el motivo de esa comprobación (`duplicado` responde `409 CorrectionAlreadyOpen`; los otros, aceptada pendiente de revisión), el plazo de RN-163 queda suspendido (nunca `NoResponse`) y se avisa a RH sin datos personales (`SUPUESTO`, revisión `5029698953`, ADR-IMP-014 paso 6.2) | `Accepted` | recálculo |
| `PendingEmployee` | Rechazar (con contrapropuesta opcional) | Trabajador | comentario; la contrapropuesta a una corrección de un caso hereda ese caso y pasa las comprobaciones de RN-160 al proponer (una `AddPunch` duplicada → `409 CorrectionAlreadyOpen` sin registrar el rechazo, operación única; con un separador no firme o con la corrección marcada para la revisión de RH, se admite marcada y no se aplica sin esa revisión) y al aplicarse; tras una aceptación registrada pendiente de revisión, rechazar → `409 RequestAlreadyResolved`, sin evento (`SUPUESTO`, ADR-IMP-014 paso 6.2) | `Rejected` (+ `PendingApproval` ligada si hay contrapropuesta) | Notif. a RH |
| `PendingEmployee` | Vence el plazo | Sistema | no está marcada para la revisión de RH (`SUPUESTO`, RN-163) | `NoResponse` | Notif. a RH |
| `PendingEmployee` | Retirar | Proponente | si está marcada para la revisión de RH, solo RH (`SUPUESTO`, ADR-IMP-014 paso 6.2) | `Withdrawn` | Notif. |
| `Rejected` / `NoResponse` (origen empleador) | Resolver | RH | RN-164; si no está marcada para la revisión de RH ni la marcaría el orden inverso (resolución del dueño, `PA-028-50`, RN-160) ni el criterio de tres salidas al aplicar (separador que existe pero ya no es firme; si la marcaría, «revisión al aplicar», `SUPUESTO`, revisión `5029837812`, ADR-IMP-014 paso 6.2); si no, sigue `NoResponse` o `Rejected` hasta la confirmación de RH, sin registrar aceptación (forma `SUPUESTO`); una `AddPunch` duplicada al aplicar → `409 CorrectionAlreadyOpen` a RH y el estado sigue igual, sin plazo de por medio; la confirmación de RH revalida la existencia de un separador, no su firmeza (`SUPUESTO`, revisiones `5029606978` y `5029698953`, ADR-IMP-014 paso 6.2) | `EmployerResolved` | `Disputed`; recálculo; Notif. |
| `Rejected` / `NoResponse` | Retirar / nueva propuesta | RH | una nueva propuesta no retira una marcada para la revisión de RH: responde `409 CorrectionAlreadyOpen` (`SUPUESTO`, RN-160) | `Withdrawn` | — |

#### RN-188 · `TimesheetAcknowledgement` (resumen semanal)
`MVP` · Traza: D21, D29, D37; RF-COR-009

| Estado | Evento | Actor | → Estado | Efectos |
|---|---|---|---|---|
| — | Generación (RN-169) | Sistema | `Pending` | Notif. en ventana laboral |
| `Pending` | "Estoy de acuerdo" | Trabajador | `Acknowledged` | evidencia + hash |
| `Pending` | "Objetar" (días, motivo) | Trabajador | `Objected` | crea **un** `TimesheetObjectionCase` (`Open`) para RH con los días objetados (D29); RH lo pasa a `InProgress` y a `Resolved` cuando las correcciones ligadas quedan resueltas o lo cierra con explicación (`NoChangeNeeded` solo si no procede ningún cambio, RN-169) |
| `Pending` | Vencen los 5 días naturales desde la entrega (D37) | Sistema | `NoResponse` | sin aceptación tácita |
| cualquiera | Cambia el contenido de la semana | Sistema | `Superseded` *(nuevo)* + nueva versión `Pending` | la respuesta previa se conserva |

- **Una respuesta definitiva por versión** (resolución del dueño del 19-dic-2026, `PA-028-16`): cada versión tiene cero o una respuesta definitiva en `TimesheetAcknowledgement` (`Acknowledged`, `Objected` o `NoResponse`), con unicidad por tenant y versión (06 ENT-TimesheetAcknowledgement). Cuando la respuesta del trabajador y el vencimiento concurren, queda exactamente una, nunca dos ni ninguna; TST-070 prueba esa carrera. Una versión nueva tiene su propia respuesta y la anterior queda como evidencia de su versión.
- **Cierre de un caso con revisión de referencia** (cuarta resolución del dueño del 23-dic-2026, comentario `7974140560` del PR #496, `PA-028-46`; ADR-IMP-014 punto 7.7): en un caso con un vínculo `ReferenceReview`, la revisión por sí sola no autoriza reemplazar una corrección ni implica que el asunto esté resuelto; RH comprueba el resultado y todo cierre (`CorrectionsResolved` o `NoChangeNeeded`) exige su explicación documentada de por qué procede el código de cierre, con `NoChangeNeeded` solo si verifica que no hace falta cambiar nada. Si persiste una discrepancia sin vía válida de resolución, el caso queda `InProgress` y se escala a revisión de RH, sin ofrecer una segunda corrección sobre el mismo marcaje que retire la anterior (RN-160); se conservan el origen, el motivo y la trazabilidad. Los casos sin ese vínculo siguen la regla general (solo `NoChangeNeeded` exige explicación).

#### RN-189 · `TimeRecordingAgreement` y `AgreementAcceptance`
`MVP-N` · Traza: NRM-014, NRM-015; D15

| Entidad / Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| Agreement `Draft` | Publicar | `TenantAdmin` | secciones NRM-015 completas | `Published` | aceptaciones `PendingReacceptance` / `Pending` |
| `Published` | Publicar versión nueva | `TenantAdmin` | — | `Superseded` | — |
| `Published` | Retirar | `TenantAdmin` | — | `Retired` | — |
| Acceptance `Pending` / `PendingReacceptance` | Aceptar (app/web) | Trabajador | lectura completa; evidencia | `Accepted` | registros ligados a esa versión |
| `Pending` / `PendingReacceptance` | Registrar aceptación en papel, CCT o RIT | RH | documento escaneado o referencia | `Accepted` (canal registrado) | — |
| `Pending` / `PendingReacceptance` | Declinar | Trabajador | — | `Declined` *(nuevo)* | no bloquea el marcaje (D15); alerta RH |
| `Accepted` | Nueva versión publicada | Sistema | — | `PendingReacceptance` (la previa sigue vigente para sus registros) | recordatorios |

#### RN-190 · `PayPeriodClose`
`MVP` · Traza: RF-INT-001, RF-COR-008

| Estado | Evento | Actor | Validaciones | → Estado | Efectos |
|---|---|---|---|---|---|
| `Open` | Iniciar cierre | `Payroll` / RH | — | `PreClosing` *(nuevo)* | lista previa (RN-225); datos aún editables |
| `PreClosing` | Cerrar | `Payroll` / RH | pendientes revisados; `P.PayPeriod.close_with_pending` | `Closed` | snapshot con hashes y versiones de política; faltas `Preliminary → Confirmed`; exportación |
| `Closed` | Reabrir | `TenantAdmin` / `Payroll` | motivo obligatorio | `Reopened` | bitácora; los ajustes pendientes se integran |
| `Reopened` | Cerrar | `Payroll` / RH | — | `Closed` (snapshot versión +1) | exportación de diferencias |

---

## 11. Aprobaciones

#### RN-200 · Resolución del aprobador
`MVP` · Traza: §5.3 de 02 (A-2); D38; RF-ADM-009
- **Definición:** `ApprovalRoute` por tipo de solicitud y alcance (Tenant, Employer, PolicyGroup), con niveles `DirectManager`, `ManagerOfManager`, `HrOfScope`, `SpecificUser` y umbrales (p. ej., vacaciones > 10 días → + RH). El jefe es el jefe directo vigente (`ManagerAssignment`; uno solo por trabajador, D38) **en la fecha de creación**; la pertenencia a varios equipos no crea varios jefes; sin jefe → RH del alcance (A-2). La ruta se "congela" al crear la solicitud, salvo RN-205. **Ruta congelada (resolución del dueño del 19-dic-2026, PA-F2-004-2):** al abrir el flujo se guarda la ruta resuelta con el id y la versión de la `ApprovalRoute` de la que salió; una solicitud de `req` la guarda en `Request.RouteSnapshotJson`, y un sujeto del puerto de aprobaciones sin `Request` (ADR-020), en `ApprovalRouteSnapshot` (append-only, por tenant, tipo, sujeto e instancia del flujo: una fila al abrir cada instancia y otra por cada resolución otra vez de RN-205; 06; confirmado por el dueño el 22-dic-2026, PA-F2-004-46); nunca en los dos lugares. En `PunchCorrection`, el nivel 1 de la ruta remite a `P.Correction.employee_request_approver` y la ruta congelada guarda la versión de esa política y el aprobador resuelto (RN-161, PA-F2-004-43). Un cambio posterior de la configuración no la toca: es la evidencia de con qué ruta se abrió. La ruta congelada no autoriza: al decidir, el servidor revalida siempre la autorización efectiva de quien decide (rol, permiso y alcance vigentes, RN-201, delegación vigente, A-4). En un sujeto del puerto, también revalida que el paso pertenece a la revisión vigente de su instancia (la mayor confirmada, RN-205; el paso guarda su instancia y su revisión, y los pasos pendientes de una revisión anterior pasan a `Superseded` al confirmarse la nueva): una pantalla anterior no autoriza al jefe anterior (resolución del dueño del 22-dic-2026, PA-F2-004-46).

#### RN-201 · Conflicto de interés
`MVP` · Traza: A-1; RF-ADM-010 CA2
- **Definición:** (1) nadie aprueba, valida ni resuelve algo cuyo beneficiario o sujeto es él mismo: si el aprobador resultante es el solicitante, la solicitud sube un nivel; (2) un delegado no aprueba sus propias solicitudes (suben al jefe del delegante); (3) en rutas de ≥ 2 niveles, si la misma persona aparece en dos niveles, el segundo sube al siguiente aprobador distinto (`P.Approval.require_distinct_approvers = true`); (4) RH no resuelve correcciones (`EmployerResolved`) ni revisa marcajes de su propio registro.

#### RN-202 · Delegación
`MVP` · Traza: A-3; RF-ADM-010
- **Definición:** `ApprovalDelegation(delegante, delegado, desde, hasta, tipos, reasignar_pendientes)`. Durante la vigencia, las solicitudes **nuevas** de esos tipos van al delegado; las pendientes solo si `reasignar_pendientes`. El delegante conserva la facultad de resolver. Las decisiones se registran "por delegación de X". Si el jefe tiene delegado por defecto, la delegación se activa sola al aprobarse sus vacaciones. Una delegación no se encadena (el delegado no puede re-delegar).

#### RN-203 · Escalamiento por falta de respuesta
`MVP` · Traza: §5.3 de 02; RF-NOT-006
- **Definición:** al vencer el plazo sin resolución, la solicitud se notifica al siguiente destino; **el aprobador original puede seguir resolviendo**; máximo 2 escalamientos; primera resolución gana (las demás acciones se rechazan con "ya resuelta"). En una corrección marcada para la revisión de RH, la primera decisión registrada también gana y cierra el paso en `Requests` (`Approved` o `Rejected`), como cualquier otra; solo la aplicación en `TimeTracking` queda abierta hasta que RH actúe, así que el escalamiento no corre sobre ese paso (no está pendiente) ni la bandeja lo muestra pendiente (`SUPUESTO`, revisión `5029441806`, ADR-IMP-014 paso 6.2, punto (7)). Los plazos, relojes, destinos y la anticipación de los permisos de esta tabla son los valores iniciales de las rutas de alcance `Tenant` (`ApprovalRoute.EscalationJson`, 06), no constantes del código; el servidor rechaza al guardar una ruta que exceda los límites de esta regla, incluido un tercer escalamiento (resolución del dueño del 19-dic-2026, PA-F2-004-1).

  | Tipo | Plazo | Reloj | Destino 1 → 2 |
  |---|---|---|---|
  | Permiso para llegar tarde / salida anticipada / por horas | `min(creación + 2 h, inicio solicitado − 60 min)` | reloj natural | jefe del jefe → RH |
  | Justificación de retardo o falta | 48 h | laborable | RH |
  | Vacaciones | 48 h | laborable | jefe del jefe → RH |
  | Permiso con o sin goce | 24 h | laborable | RH |
  | Horas extra (previas o ratificación) | 4 h | laborable | jefe del jefe |
  | Corrección solicitada por el trabajador | 48 h | laborable | RH |
  | Excepción de modalidad / viaje | 24 h | laborable | jefe del jefe |

  La incapacidad o licencia legal (`MedicalLeave`) no tiene fila en esta tabla: conserva el aviso a RH del alcance de 02 §5.3, sin plazo ni escalamiento (`EscalationJson` con `"mode":"NoticeOnly"`, 06), y ningún plazo se inventa para ella. Los demás tipos llevan escalamiento con ventana positiva. Un escalamiento notifica al siguiente destino y nunca agrega un nivel de aprobación (resolución del dueño del 22-dic-2026 sobre PA-F2-004-50, comentario 7972567771 del PR #497).

  "Laborable" (resolución del dueño del 19-dic-2026, PA-F2-004-3, opción (a)): el plazo acumula **horas efectivas del horario del aprobador**, en su zona IANA, sin los festivos que le aplican (RN-048); un fin de semana o un día sin horario no cuentan, y en una jornada parcial solo cuentan sus horas. Si el aprobador no tiene horario, se usa el horario de respaldo de la política `Approval.fallback_business_hours` (L–V 09:00–18:00, S-18, §12.3), en la misma zona y sin festivos aplicables. "48 h laborables" son 48 horas así acumuladas, no dos días hábiles. El reloj natural se conserva donde la tabla lo dice (permisos para llegar tarde, salida anticipada y por horas).

  **Calendario de quien espera** (resolución del dueño del 22-dic-2026, PA-F2-004-45): para una persona, su horario efectivo en su zona IANA. Para RH del alcance como grupo, o para un aprobador sin expediente, el calendario de respaldo de S-18 (`Approval.fallback_business_hours`, §12.3) en la zona del tenant (`Tenant.DefaultTimeZone`, 06): lunes a viernes de 09:00 a 18:00, sin los festivos aplicables (para ellos, solo los nacionales: párrafo siguiente) y sin las pausas no computables declaradas explícitamente. Solo se descuenta una pausa que existe, y ninguna se resta dos veces: las horas efectivas de un horario ya la excluyen. Los plazos naturales siguen donde esta tabla los prevé. El respaldo se lee con qué trabajador se resuelve la clave `Approval.fallback_business_hours` por RN-220 (`SUPUESTO`, revisión del PR #497, comentario 5025892373): para un aprobador que es una persona con expediente, con el valor resuelto **para el aprobador**, nunca para el trabajador del sujeto; para RH del alcance como grupo o un aprobador sin expediente, **solo con el valor de nivel `Tenant`**, sin los ajustes de razón social, centro, equipo, grupo de política ni trabajador, para que el calendario sea estable para el mismo grupo (PA-F2-004-49). Así, con la clave ajustada en una sola razón social, dos solicitudes de trabajadores de razones sociales distintas que esperan al mismo grupo de RH reciben el mismo vencimiento.

  **Festivos del respaldo de un grupo o de quien no tiene expediente** (resolución del dueño del 22-dic-2026, PA-F2-004-49, opción (a)): RN-048 liga un festivo a la razón social o al centro de un trabajador, y RH del alcance como grupo o un aprobador sin expediente no tienen ninguno. Para ellos, el respaldo S-18 aplica **únicamente los festivos nacionales** (`SUPUESTO:` las fechas de `plat.StatutoryHoliday` con `Scope = 'National'`, 06; no cuentan las jornadas electorales locales ni los calendarios de `sched.HolidayCalendar`), en `Tenant.DefaultTimeZone`, de lunes a viernes de 09:00 a 18:00, y solo descuenta las pausas no computables declaradas, sin doble descuento. El calendario es **estable para el mismo grupo**: no depende de la razón social ni del centro del solicitante, así que un festivo local del solicitante no lo altera y dos solicitantes de centros distintos reciben el mismo vencimiento para el mismo grupo y la misma hora de inicio. Una persona con expediente mantiene su horario, su zona y los festivos que le aplican según RN-048. Un calendario propio del grupo requeriría una regla explícita posterior.
- **Ejemplo:** permiso para llegar a las 11:00 enviado a las 07:00 → escala a las 09:00 (RF-NOT-006 CA1). Corrección pedida por el trabajador el viernes 8-ene-2027 a las 17:00 a un jefe sin horario (respaldo L–V 09:00–18:00, sin festivos esos días) → 1 h el viernes, 45 h de lunes 11 a viernes 15 y 2 h el lunes 18; escala a RH el lunes 18-ene-2027 a las 11:00. Con el respaldo sin pausas ni festivos, 24 h laborables desde el viernes a las 17:00 vencen el miércoles a las 14:00 (1 h el viernes, 9 h el lunes, 9 h el martes y 5 h el miércoles; p. ej., del viernes 22-ene-2027 al miércoles 27-ene-2027, PA-F2-004-45). Con RH como grupo y el respaldo, 24 h laborables desde el viernes 29-ene-2027 a las 17:00 vencen el jueves 4-feb-2027 a las 14:00, porque el lunes 1-feb-2027 es festivo nacional (1 h el viernes, 9 h el martes, 9 h el miércoles y 5 h el jueves), haya o no un festivo local en el centro del solicitante (PA-F2-004-49).

#### RN-204 · Aprobación en cadena
`MVP` · Traza: RF-ADM-009 CA2
- **Definición:** los niveles se resuelven en orden; un rechazo en cualquier nivel termina en `Rejected`; la aprobación del último nivel produce los efectos. Los umbrales se evalúan con los datos de la solicitud al crearla (y se reevalúan si se contrapropone).

#### RN-205 · Cambio de jefe con solicitudes pendientes
`MVP` · Traza: D38; RF-ADM-009; A-4
- **Definición:** al registrarse un nuevo `ManagerAssignment` (cambio de jefe directo, D38) con fecha efectiva F: las solicitudes `Pending` cuyo nivel actual es `DirectManager` (o `ManagerOfManager` derivado) se **reasignan** al nuevo jefe en F, con notificación a ambos jefes y al trabajador; los niveles ya aprobados conservan su validez; las resueltas no cambian. Si el nuevo jefe resulta ser el solicitante → RN-201. RH puede reasignar o resolver cualquier solicitud de su alcance (A-4), con registro.
- **Sujetos del puerto** (resolución del dueño del 22-dic-2026, PA-F2-004-46): en un sujeto sin `Request` (ADR-020), cada reasignación agrega una fila append-only de `ApprovalRouteSnapshot` (06) con la misma `FlowInstanceId`, una `Revision` creciente, `Cause = ManagerChanged` y la evidencia del cambio. La revisión es única por tenant, instancia y revisión; la actualización de una instancia se serializa y el evento se deduplica. Solo se resuelven otra vez los niveles pendientes; los pasos resueltos se conservan. La revisión vigente es la mayor confirmada, y al decidir se revalidan el alcance y la revisión (RN-200). Un paso del puerto que todavía no tiene instancia (versiones mezcladas al desplegar 4i: lo creó el código anterior al abrir o al reasignar, 06 ENT-ApprovalStep) se decide con la revalidación de RN-200 y RN-201, sin comparar revisión; la siguiente corrida del relleno le da su instancia, y si el código anterior lo reasignó en un sujeto que ya tenía instancia, agrega una revisión reconstruida (`BackfilledReassignment`) que no se acredita como un cambio de jefe observado y que, como una revisión `ManagerChanged`, conserva la ruta congelada (niveles pendientes y futuros, escalamiento) y solo cambia el aprobador reasignado: ningún nivel se pierde (`SUPUESTO:`, revisión del PR #497, comentarios 5025673440, 5025708361 y 5025751783). Hasta la marca del corte de 19h a 4i (06 ENT-ApprovalRoute), la ruta se congela solo con sus niveles obligatorios y ningún flujo tiene más de un nivel, porque el código anterior decide siempre como final; los flujos de `Leave`, con dos niveles obligatorios, no se abren hasta la marca, y un flujo abierto antes no gana niveles después (`SUPUESTO`, revisión del PR #497, comentario 5025781703). Una solicitud de `req` sigue en `Request.RouteSnapshotJson`, separada de esa tabla.

#### RN-206 · Acciones masivas
`MVP` · Traza: RF-INC-012
- **Definición:** permitidas en permisos, vacaciones, extras y validación de marcajes en revisión; **prohibidas** en correcciones (aceptación, aprobación o resolución) y en justificaciones con adjunto médico.

---

## 12. Políticas, vigencias, recálculo y cierre

#### RN-220 · Jerarquía de configuración y resolución de conflictos
`MVP-N` · Traza: O-4; RF-ADM-012, RF-VER-010
- **Definición:** `Plataforma/Ley (L.*) → Tenant → Employer → WorkSite → Team → PolicyGroup → Employee`; gana el nivel **más específico** que defina la clave (resolución **por clave**, no por política completa). Varios `PolicyGroup` con la misma clave → mayor prioridad numérica; empate → el grupo con `Id` menor y alerta de configuración ambigua. `Team` se ubica entre centro y grupo — `SUPUESTO` (02 no lo fija en O-4 pero sí en RF-TUR-010). La vista "política efectiva" muestra el valor y su origen.

#### RN-221 · Niveles legales y validación de mejoras
`MVP-N` · Traza: 01 §5; RF-PLT-008
- **Definición:** `F` (fijo): el tenant no puede modificarlo. `M` (mínimo): solo valores **más favorables** al trabajador (dirección declarada por clave: menor jornada, mayor tolerancia de tabla de vacaciones, mayor prima, etc.); un valor peor se rechaza al guardar con referencia al artículo. `S` (STPS pendiente): solo plataforma (§13). `I` (informativo): no afecta cálculos.
- **Ejemplo:** tabla de vacaciones con 10 días el primer año → rechazada "inferior al mínimo legal (12 días, art. 76)".

#### RN-222 · Vigencia temporal
`MVP-N` · Traza: NRM-018; RF-PLT-008 CA2; RNF-027
- **Definición:** toda política (legal o de empresa) es una serie de versiones `[valid_from, valid_to)`. El cálculo de una jornada usa las versiones vigentes en su `WorkdayDate` (semana: RN-006; vacaciones: fecha del aniversario o de cada día solicitado). Cada resultado guarda los identificadores de versión usados (reproducibilidad). Cambios de parámetros legales requieren doble aprobación de plataforma.
- **Ejemplo:** jornada del 31-dic-2026 → tope semanal 48 h; del 4-ene-2027 → 46 h.

#### RN-223 · Recálculo
`MVP-N` · Traza: RF-INC-002, RF-TUR-010, RF-COR-001
- **Definición:**

  | Disparador | Alcance del recálculo |
  |---|---|
  | Marcaje nuevo o tardío; cambio de estado de marcaje | jornadas `d−1..d+1`, su semana (extra), incidencias, faltas, % remoto |
  | Corrección `Accepted` / `EmployerResolved` | jornada(s) afectadas + semana |
  | Aprobación, rechazo o cancelación de permiso, ausencia, viaje, excepción, extra | fechas cubiertas + semanas + saldos |
  | Cambio de horario, asignación o calendario de festivos | fechas desde la vigencia del cambio |
  | Nueva versión de política (legal o de empresa) con vigencia pasada o presente | fechas desde `valid_from`, **solo en periodos abiertos** |
  | Cambio de `SeniorityDate` | periodos de vacaciones futuros (pasados: solo diferencia informativa) |

  El recálculo es idempotente y produce una versión nueva del resultado con el motivo. Nunca modifica marcajes.

#### RN-224 · Congelamiento tras el cierre y ajustes extemporáneos
`MVP` · Traza: RF-COR-008, RF-INT-001 CA2, RF-INT-002
- **Definición:** al cerrar un `PayPeriod` se guarda el snapshot exportado. Cambios posteriores sobre fechas de ese periodo (marcaje tardío, corrección, justificación, ratificación) **no** modifican el snapshot: se recalcula el resultado (bandera `PostClose`) y la diferencia `Δ = resultado_nuevo − snapshot` por concepto (minutos ordinarios, extra por banda, ausencias, incidencias) se exporta como `ExtemporaneousAdjustment` *(nuevo)* en el siguiente periodo abierto, con referencia a la fecha original. Una nueva versión de política con vigencia pasada **no** reprocesa periodos cerrados salvo acción explícita de RH ("reprocesar periodo"), que también genera ajustes. El registro legal (marcajes y correcciones) nunca se congela: siempre admite nuevos eventos.

#### RN-225 · Cierre de periodo
`MVP` · Traza: RF-INT-001, RF-COR-009
- **Definición:** lista previa obligatoria: solicitudes pendientes, marcajes `UnderReview`, faltas preliminares, jornadas `Incomplete`, avisos sin clasificar, extra `Unauthorized` sin ratificar, correcciones abiertas, resúmenes `Objected`. Con `P.PayPeriod.close_with_pending = export_as_pending` (defecto) se puede cerrar y esos conceptos se exportan con su marca (`provisional`, `pendiente`). **Semanas que cruzan el fin del periodo:** la extra de la semana parcial se exporta como provisional "semana a la fecha" y la clasificación definitiva (al terminar la semana) llega como ajuste en el periodo siguiente.
- **Pausa sin clasificar (propuesta, no implementada; 10 BLK-F1-016):** cuando exista la exportación de nómina, una pausa sin clasificar pendiente (RN-026) sería uno de esos conceptos: un concepto pendiente explícito, con código de dominio versionado propuesto `UNCLASSIFIED_BREAK_PENDING` (no es un código del SAT ni un tipo de pausa), estado `PendingClassification`, `amount = null` y sin instrucción de pago, descuento, falta ni penalización. Nunca se omite ni convierte `null` en 0; si el receptor solo acepta líneas liquidables, va en un conjunto explícito de pendientes, y su clasificación posterior llega como ajuste (RN-224). No bloquea el cierre ni la nómina (RN-169).

### 12.3 Políticas de empresa: claves y valores por defecto

| Clave | Defecto | Regla |
|---|---|---|
| `Attendance.workday_association_window_minutes` | 240 | RN-004 |
| `Attendance.segment_merge_gap_hours` / `missing_clockout_grace_hours` / `open_workday_max_hours` | 6 / 4 / 16 | RN-005 |
| `Attendance.duplicate_window_seconds` | 60 | RN-023 |
| `Attendance.missing_punch_escalation_days` | 2 | RN-025 |
| `Attendance.break_overrun_grace_minutes` | 0 | RN-026 |
| `Attendance.early_arrival_counts` | true | RN-071 |
| `Attendance.rounding` | `{1, none}` | RN-029 |
| `Attendance.min_rest_between_workdays_hours` | 8 | RN-032 |
| `Attendance.schedule_excess_action` | `warn` | RN-047 |
| `Attendance.premium_day_attribution` | `workday_date` | RN-049 |
| `Attendance.grace_in_minutes` / `grace_out_minutes` | null (sin política: solo diferencias) | RN-061, RN-063 |
| `Attendance.late_minutes_basis` | `from_scheduled_start` | RN-061 |
| `Attendance.major_late_threshold_minutes` / `excessive_late_threshold_minutes` | null / null | RN-062 |
| `Attendance.grace_applies_after_permission` | true | RN-066 |
| `Attendance.late_notice_justifies` | false | RN-065 |
| `Attendance.late_permission_min_notice` | antes del inicio del turno | RN-182 |
| `Attendance.justification_window_business_days` | 3 | RN-068 |
| `Attendance.reminder_in/out/break_minutes` | 10 / 15 / 10 | RN-069 |
| `Attendance.absence_detection_delay_hours` | 6 | RN-124 |
| `Attendance.consecutive_unjustified_alert_days` | 3 | RN-126 |
| `Attendance.disconnection_margin_minutes` | 15 | RN-150 |
| `Verification.clock_skew_threshold_seconds` | 300 | RN-008 |
| `Verification.offline_max_window_hours` | 72 (máx. 168, D25) | RN-008 |
| `Verification.max_accuracy_m` / `margin_m` | 100 / 0 | RN-142 |
| `Verification.review_min_severity` / `risk_score_threshold` | `Medium` / 50 | RN-144 |
| `Verification.impossible_travel_kmh` | 250 | RN-147 |
| `Overtime.overtime_basis` | `agreed` | RN-082 |
| `Overtime.detection_threshold_minutes` | 15 | RN-087 |
| `Overtime.remainder_handling` | `report` | RN-083 |
| `Overtime.exceed_limit_action` | `warn_second_level` | RN-086 |
| `Overtime.alert_pct_of_double_cap` / `alert_minutes_before_daily_max` | 80 / 30 | RN-088 |
| `Overtime.triples_count_toward_days_limit` | false (S-04 de 01) | RN-085 |
| `Vacation.continuous_block_enforcement` | `warn` | RN-106 |
| `Vacation.allow_negative_balance` / `max_advance_days` / `allow_half_days` | false / 0 / false | RN-105, RN-104 |
| `Vacation.auto_cancel_min_days_before` | 5 | RN-108 |
| `Vacation.alert_days_before_window_end` | 30 | RN-102 |
| `Vacation.expiry_marking_enabled` | false | RN-103 |
| `Vacation.medical_leave_interrupts_vacation` | true | RN-107 |
| `Correction.employee_request_approver` | jefe directo (única fuente del primer aprobador; la ruta de `PunchCorrection` remite a esta clave, PA-F2-004-43) | RN-161 |
| `Correction.manager_can_propose` | true | RN-161 |
| `Correction.employee_response_days` / `reminders_days_before` | 5 / [3, 1] | RN-163 |
| `Correction.employee_request_window_days` | 30 | RN-166 |
| `Correction.reauth_on_accept` | false | RN-161 |
| `Correction.weekly_summary_enabled` / `summary_delay_hours` / `summary_response_days` | true / 6 (máximo 24, D37; sin fila vigente ni excepción aplicable se hereda este valor desde la vigencia del cambio, sin fabricar una fila, y no se siembra por tenant, 06 §9.3) / 5 días naturales (D21, D37) | RN-169 |
| `Approval.require_distinct_approvers` | true | RN-201 |
| `Approval.fallback_business_hours` | L–V 09:00–18:00 (`{"days":["Mon","Tue","Wed","Thu","Fri"],"start":"09:00","end":"18:00","breaks":[]}`), sin pausas no computables salvo las declaradas en `breaks`; en la zona IANA del aprobador o, para RH del alcance como grupo o un aprobador sin expediente, en `Tenant.DefaultTimeZone` (PA-F2-004-45) y con únicamente los festivos nacionales (PA-F2-004-49). Se resuelve (RN-220) para el aprobador que es una persona con expediente, nunca para el trabajador del sujeto; para RH del alcance como grupo o un aprobador sin expediente, solo el valor de nivel `Tenant` (`SUPUESTO`, revisión del PR #497, comentario 5025892373) | RN-203 (S-18) |
| `Travel.trip_retroactive_max_days` | 7 | RN-145 |
| `Travel.off_trip_destination_km` | 100 | RN-147 |
| `Travel.normal_commute_minutes` / `field_home_legs` | 0 / `count_over_commute` | RN-148 |
| `Travel.trip_travel_outside_schedule` / `standby_response_minutes` | `count` / 30 | RN-148 |
| `Travel.trip_day_without_punch` | `absence_candidate` | RN-130 |
| `PayPeriod.close_with_pending` | `export_as_pending` | RN-225 |

`Verification.max_anchor_age` (14 días, RN-007) **no** es una política de empresa y por eso no está en esta tabla: es una constante de plataforma versionada que se inyecta al cálculo y queda registrada en la evidencia del marcaje; ningún tenant la edita, y cambiarla requiere ADR (05 §6.6, 07 §4.8).

**Políticas de un marcaje sincronizado tarde (BLK-F1-013):** una captura histórica no se juzga con las políticas de hoy. Primero se fija la hora (RN-007, con datos del servidor y constantes de plataforma); después, la versión de cada política vigente para ese instante (RN-220, RN-222), y se guardan sus identificadores, sus valores y la versión del decisor, para reproducir el resultado sin recalcularlo con la política de hoy. Si la versión no se puede resolver, o el instante estimado cae en un intervalo ambiguo sobre un cambio, el marcaje va a revisión con la causa explicada (RN-144), sin cambiar la hora ni aplicar sanciones retroactivas. `Verification.clock_skew_threshold_seconds` solo clasifica y nunca elige la hora; ninguna política extiende los máximos de 168 h ni de 24 h con llave de software ni descarta por demora (D25). 13e declara qué versión usa para la ventana y los umbrales (la de la captura o el control vigente al recibir); la autoridad del canal y la credencial se juzgan al recibir.

---

## 13. Parámetros STPS pendientes

#### RN-240 · Exigibilidad por tenant
`MVP-N` · Traza: NRM-058; ZG-01; L.`stps_rules_version`, L.`registration_mandatory_from`, L.`registration_size_band_schedule`
- **Definición:**
  ```
  if L.stps_rules_version is null:  MandatoryFrom(tenant) = L.registration_mandatory_from (2027-01-01)
  else: MandatoryFrom = mínima fecha de L.registration_size_band_schedule que coincida con
        (company_size_band, sector SCIAN, competencia federal/local) del Employer; sin coincidencia → valor por defecto
  ```
  Se calcula **por razón social** (es el patrón obligado). Antes de `MandatoryFrom` el sistema opera igual (registra y conserva, ZG-09); el tablero de cumplimiento muestra "no exigible aún" y las alertas de cumplimiento bajan a `Info`. `company_size_band` se deriva del número de trabajadores activos (umbrales en el instrumento) o lo captura RH con evidencia.

#### RN-241 · Sujeción al registro por trabajador y exenciones fundadas
`MVP-N` · Traza: NRM-002, NRM-054; RF-TUR-013; D19; L.`registration_exemptions`
- **Definición:** `SubjectToRegistration(empleado, d) = true` por defecto (S-01 de 01). Una exención (total o parcial; por sector, puesto, centro, grupo o persona) solo se activa con `legal_basis` (instrumento, artículo, fecha) y vigencia; sin fundamento se rechaza. Exención **total** → bandera `Exempt` en sus jornadas, sin recordatorios, sin `MissingPunch`, sin faltas derivadas de ausencia de marcaje ni resumen semanal; puede seguir marcando (se conserva) y la exportación lo lista "exento según disposición X". Exención **parcial** → solo dejan de exigirse los campos o reglas que indique (p. ej., pausas). El indicador "trabajador exceptuado" de D19 es esta misma bandera.

#### RN-242 · Campos mínimos y plantilla de exportación versionada
`MVP-N` · Traza: NRM-057, NRM-058; RF-AUT-006; L.`registration_min_fields`, L.`authority_export_format`
- **Definición:** `registration_min_fields` (por defecto `["start", "end"]`) determina qué conceptos se consideran **obligatorios** para el tablero de cumplimiento (p. ej., si la STPS exige pausas, `BreakNotRecorded` sube de severidad). Los campos nuevos se agregan como atributos extensibles por versión, sin migración destructiva. `authority_export_format = null` → formato propio con manifiesto; con plantilla publicada, el tenant genera con la vigente en la fecha de generación y puede regenerar con anteriores.
- **Pausa sin clasificar (RN-026; alineación de BLK-F1-016):** el vocabulario de campos del catálogo agrega `workday.unclassifiedBreakMinutes` (la duración real cerrada, nunca su aporte provisional) y `workday.unclassifiedBreakPending`, vacíos (desconocido, nunca 0 ni `false`) en una jornada calculada con una `CalculationVersion` anterior a la 5. `JORNADA-PROPIA` v1 queda exacta, igual que lo ya generado (archivos, manifiesto, firma y plantilla). Su columna «Señales» (`workday.flags`) es la lista extensible de banderas de la jornada, no el catálogo de señales de riesgo de D35: en una exportación nueva de una jornada de la versión 5 lleva `Provisional` y `UnclassifiedBreakPending` sin cambiar la plantilla ni el significado de ninguna bandera anterior, y en una jornada de una versión anterior nunca se fabrica esa causa. Si un consumidor de v1 trata ese conjunto como cerrado, su contrato se versiona antes de liberarlo. Una v2 con la duración real anulable y un estado explícito (`pendiente`, `sin pendiente`, `desconocido`) se prepara en un PR aparte y se publica solo por el proceso de catálogo y aprobación, nunca como predeterminada sin ratificación. No hay plantilla de la STPS mientras no exista un instrumento o formato verificado (RN-243).

#### RN-243 · Periodo de gracia y publicación de una versión STPS sin código
`MVP-N` · Traza: NRM-058 CA; RNF-027; L.`registration_grace_period_days`
- **Definición:** la plataforma carga una versión (`stps_rules_version` = referencia DOF), con vigencia, tabla de tamaños y fechas, exenciones, campos mínimos, plantilla y `grace_period_days`; doble aprobación; entra en vigor ≤ 1 h tras publicarse (RNF-027). Efectos: recálculo de `MandatoryFrom` por razón social (RN-240), aplicación de exenciones (RN-241) desde su vigencia (sin efecto retroactivo sobre periodos cerrados) y aviso a los tenants. Durante la gracia (`MandatoryFrom + grace_period_days`), las alertas de cumplimiento se muestran como `Info` con la leyenda "periodo de gracia".

---

## 14. Catálogo índice de reglas

| ID | Nombre | Prior. | Trazabilidad |
|---|---|---|---|
| RN-001 | Representación temporal del marcaje | MVP-N | NRM-004, NRM-005; RF-MAR-001, RF-MAR-007 |
| RN-002 | Zona de referencia del día | MVP-N | RF-MOD-004, RF-MOD-009 |
| RN-003 | Fijación de zona y duración en UTC | MVP-N | RF-MOD-009; RNF-010 |
| RN-004 | Fecha de jornada | MVP-N | NRM-006; RF-MAR-008 |
| RN-005 | Agrupación de tramos y jornada abierta | MVP-N | RF-MAR-008..010 |
| RN-006 | Semana laboral y cruce de vigencias | MVP | NRM-025 |
| RN-007 | Hora oficial (`TrustedTimestamp`) | MVP-N | NRM-004; RF-MAR-007; SEC-014 |
| RN-008 | Desfase de reloj y ventana offline | MVP-N | NRM-004; RF-MAR-006 |
| RN-020 | Conjunto vigente de marcajes | MVP-N | NRM-010; RF-COR-001 |
| RN-021 | Orden y desempate | MVP-N | RF-MAR-004 |
| RN-022 | Emparejamiento | MVP-N | NRM-003, NRM-007; RF-MAR-004 |
| RN-023 | Duplicados e idempotencia | MVP-N | RF-MAR-005; SEC-013 |
| RN-024 | Fuera de orden y sincronización tardía | MVP-N | RF-MAR-004; RF-AUS-006 |
| RN-025 | Marcajes faltantes | MVP-N | NRM-007; RF-MAR-010 |
| RN-026 | Pausas y comida (63, 64) | MVP-N | NRM-003, NRM-022; RF-MAR-003, RF-TUR-006 |
| RN-027 | Horas efectivas trabajadas | MVP-N | NRM-001, NRM-003; RF-MAR-002 |
| RN-028 | Descanso mínimo en jornada continua | MVP | NRM-022 |
| RN-029 | Sin redondeo en el registro | MVP-N | NRM-001; RF-TUR-007 |
| RN-030 | Marcajes en revisión en los cálculos | MVP-N | D18; PRV-022 |
| RN-031 | Estado de la jornada (banderas) | MVP-N | RF-MAR-010, RF-COR-005, RF-REP-010 |
| RN-032 | Descanso entre jornadas | MVP | RF-MAR-009, RF-REP-009 |
| RN-040 | Horario efectivo del día | MVP | RF-TUR-001, RF-TUR-003, RF-TUR-010 |
| RN-041 | Tipos de día | MVP | NRM-033, NRM-035; RF-TUR-008, RF-TUR-009 |
| RN-042 | Turnos rotativos | MVP | RF-TUR-003 |
| RN-043 | Horario flexible | MVP | RF-TUR-004 |
| RN-044 | Personal sin horario fijo | MVP-N | NRM-002; RF-TUR-013 |
| RN-045 | Clasificación diurna/nocturna/mixta | MVP-N | NRM-019; RF-TUR-005 |
| RN-046 | Límite diario aplicable | MVP-N | NRM-020, NRM-024 |
| RN-047 | Validación de horarios | MVP | NRM-020..022, NRM-024, NRM-033; RF-TUR-002, RF-TUR-008, RF-TUR-012 |
| RN-048 | Calendario de festivos | MVP | NRM-035; RF-TUR-009 |
| RN-049 | Domingo, descanso y festivo (banderas) | MVP | NRM-034, NRM-036; RF-HEX-007 |
| RN-050 | Séptimo día consecutivo | MVP | NRM-033 |
| RN-051 | Menores de edad | MVP | NRM-024, NRM-030; RF-HEX-008; D36 |
| RN-060 | Entrada y salida esperadas | MVP | RF-INC-002, RF-INC-007, RF-INC-008 |
| RN-061 | Retardo | MVP | NRM-047; RF-INC-002, RF-TUR-007 |
| RN-062 | Retardo mayor y excesivo | MVP | NRM-047, NRM-048 |
| RN-063 | Salida anticipada | MVP | RF-INC-008 |
| RN-064 | Pausa excedida y regreso tardío | MVP | RF-INC-009; RF-MAR-003 |
| RN-065 | Efecto del aviso de retardo | MVP | RF-INC-003, RF-INC-004 |
| RN-066 | Efecto del permiso para llegar tarde | MVP | RF-INC-005..007 |
| RN-067 | Efecto del permiso de salida anticipada | MVP | RF-INC-008 |
| RN-068 | Justificación posterior | MVP | RF-INC-010, RF-AUS-007 |
| RN-069 | Recordatorios de marcaje | MVP | RF-MAR-011, RF-NOT-005 |
| RN-070 | Sin multas; acumulación; sanciones | MVP / F2 | NRM-047, NRM-048; RF-INC-013 |
| RN-071 | Entrada anticipada | MVP | RF-TUR-007 |
| RN-080 | Tope ordinario diario y excedente | MVP | NRM-020, NRM-021, NRM-026; RF-HEX-002 |
| RN-081 | Desborde semanal | MVP | NRM-020, NRM-025; RF-TUR-012 |
| RN-082 | Base pactada vs. legal | MVP | NRM-020, NRM-028 |
| RN-083 | Acumulación semanal y horas completas | MVP | NRM-027 |
| RN-084 | Clasificación dobles/triples/exceso | MVP | NRM-028, NRM-032; RF-HEX-006 |
| RN-085 | Límites de extra: alertas | MVP | NRM-023, NRM-029; RF-REP-009 |
| RN-086 | Autorización y ratificación | MVP | NRM-026, NRM-030; RF-HEX-001..003 |
| RN-087 | Umbral de detección | MVP | RF-HEX-002 |
| RN-088 | Alertas preventivas | MVP | RF-HEX-005 |
| RN-089 | Prolongación por siniestro | MVP | NRM-031 |
| RN-090 | Exportación de extra para nómina | MVP | NRM-032; RF-HEX-006, RF-INT-002 |
| RN-100 | Antigüedad y aniversario | MVP | RF-VAC-002 |
| RN-101 | Derecho anual | MVP | NRM-037; RF-VAC-001, RF-VAC-002 |
| RN-102 | Ventana de 6 meses | MVP | NRM-040; RF-VAC-011 |
| RN-103 | Prescripción y vencidos | MVP | RF-VAC-011 |
| RN-104 | Días que descuenta una solicitud | MVP | NRM-038; RF-VAC-005 |
| RN-105 | Saldo y orden de consumo | MVP | RF-VAC-003, RF-VAC-004 |
| RN-106 | Bloque continuo mínimo | MVP | NRM-039 |
| RN-107 | Traslapes de vacaciones | MVP | RF-VAC-005, RF-VAC-007; RF-AUS-002 |
| RN-108 | Cancelación y reintegro | MVP | RF-VAC-008 |
| RN-109 | Vacaciones proporcionales | MVP | NRM-042; RF-VAC-009 |
| RN-110 | Constancia anual | MVP | NRM-041; RF-VAC-010 |
| RN-111 | Vacaciones colectivas | MVP | RF-VAC-012 |
| RN-112 | Sin compensación en dinero | MVP | NRM-042 |
| RN-120 | Catálogo de ausencias y efectos | MVP | NRM-043..046; RF-AUS-001, RF-AUS-009 |
| RN-121 | Unidad de conteo | MVP | NRM-038, NRM-043; RF-AUS-002, RF-AUS-005 |
| RN-122 | Incapacidades | MVP | NRM-044; RF-AUS-002 |
| RN-123 | Licencias legales | MVP | NRM-043, NRM-045; RF-AUS-005 |
| RN-124 | Falta preliminar y confirmada | MVP | NRM-046; RF-AUS-006 |
| RN-125 | Aviso de inasistencia | MVP | RF-INC-011 |
| RN-126 | Alertas de faltas | MVP | NRM-046; RF-AUS-010 |
| RN-127 | Suspensión disciplinaria | MVP | NRM-048 |
| RN-128 | Marcaje durante una ausencia | MVP | RF-AUS-009 |
| RN-129 | Ausencias parciales | MVP | RF-AUS-009; RF-INC-009 |
| RN-130 | Viajes y comisiones | MVP | NRM-053; RF-MOD-004, RF-MOD-005 |
| RN-131 | Precedencia de ausencias | MVP | RF-AUS-001 |
| RN-140 | Modalidad efectiva del día | MVP-N | NRM-049; RF-MOD-001..004 |
| RN-141 | Regla de verificación efectiva | MVP-N | RF-VER-010 |
| RN-142 | Resultado por método | MVP-N | RF-VER-001..009 |
| RN-143 | Señales de riesgo y puntaje | MVP-N | RF-VER-012; SEC-021; D35 |
| RN-144 | Estado inicial del marcaje (D18) | MVP-N | RF-VER-011 |
| RN-145 | Revalidación automática | MVP | RF-MOD-003, RF-MOD-004 |
| RN-146 | Híbrido: umbral del 40 % | MVP | NRM-049; RF-MOD-008 |
| RN-147 | Viajeros y campo | MVP | NRM-051, NRM-053; RF-VER-003, RF-MOD-005 |
| RN-148 | Tiempo de traslado | MVP | NRM-053 |
| RN-149 | Cruce de zonas horarias | MVP | RF-MOD-009 |
| RN-150 | Desconexión | MVP | NRM-050; RF-MOD-007, RF-NOT-007 |
| RN-151 | Kiosco y otro centro | MVP-N | RF-MAR-015; SEC-018 |
| RN-160 | Tipos de corrección | MVP-N | NRM-010; RF-COR-001 |
| RN-161 | Quién propone y acuerdo | MVP-N | RF-COR-002..004 |
| RN-162 | Valor vigente | MVP-N | NRM-010; RF-COR-001, RF-COR-007 |
| RN-163 | Plazos y falta de respuesta | MVP-N | RF-COR-005 |
| RN-164 | Resolución por el empleador | MVP-N | RF-COR-005 |
| RN-165 | Efecto de las correcciones | MVP-N | RF-COR-001 |
| RN-166 | Periodos cerrados y ventana | MVP | RF-COR-008 |
| RN-167 | Correcciones masivas | MVP | RF-COR-006 |
| RN-168 | Convenio de registro | MVP-N | NRM-014, NRM-015; RF-ADM-013 |
| RN-169 | Resumen semanal | MVP | NRM-016; RF-COR-009; D21, D29, D37 |
| RN-170 | Revisión vs. corrección | MVP-N | RF-VER-014 |
| RN-180 | Máquina: `Punch` | MVP-N | RF-MAR-017, RF-VER-011, RF-VER-014 |
| RN-181 | Máquina: `LateArrivalNotice` | MVP | RF-INC-003, RF-INC-004 |
| RN-182 | Máquina: `LateArrivalPermissionRequest` | MVP | RF-INC-005..007 |
| RN-183 | Máquina: `EarlyDepartureRequest` / `HourlyLeaveRequest` | MVP | RF-INC-008, RF-INC-009 |
| RN-184 | Máquina: `VacationRequest` | MVP | RF-VAC-005..008 |
| RN-185 | Máquinas de ausencias | MVP | RF-AUS-002..007, RF-INC-011 |
| RN-186 | Máquina: `OvertimeRequest` / `Overtime` | MVP | RF-HEX-001..003 |
| RN-187 | Máquina: `PunchCorrection` | MVP-N | RF-COR-002..005 |
| RN-188 | Máquina: `TimesheetAcknowledgement` | MVP | RF-COR-009 |
| RN-189 | Máquina: convenio y aceptación | MVP-N | NRM-014, NRM-015 |
| RN-190 | Máquina: `PayPeriodClose` | MVP | RF-INT-001 |
| RN-200 | Resolución del aprobador | MVP | RF-ADM-009 |
| RN-201 | Conflicto de interés | MVP | RF-ADM-010 |
| RN-202 | Delegación | MVP | RF-ADM-010 |
| RN-203 | Escalamiento | MVP | RF-NOT-006 |
| RN-204 | Aprobación en cadena | MVP | RF-ADM-009 |
| RN-205 | Cambio de jefe con pendientes | MVP | RF-ADM-009 |
| RN-206 | Acciones masivas | MVP | RF-INC-012 |
| RN-220 | Jerarquía de configuración | MVP-N | RF-ADM-012, RF-VER-010 |
| RN-221 | Niveles legales y mejoras | MVP-N | RF-PLT-008 |
| RN-222 | Vigencia temporal | MVP-N | NRM-018; RF-PLT-008 |
| RN-223 | Recálculo | MVP-N | RF-INC-002, RF-TUR-010 |
| RN-224 | Congelamiento y ajustes | MVP | RF-COR-008, RF-INT-001 |
| RN-225 | Cierre de periodo | MVP | RF-INT-001 |
| RN-240 | Exigibilidad por tenant | MVP-N | NRM-058 |
| RN-241 | Sujeción y exenciones | MVP-N | NRM-002, NRM-054; RF-TUR-013 |
| RN-242 | Campos mínimos y plantilla | MVP-N | NRM-057, NRM-058; RF-AUT-006 |
| RN-243 | Gracia y publicación STPS | MVP-N | NRM-058 |

---

## 15. Casos de prueba de referencia

Supuestos comunes salvo indicación: zona `America/Mexico_City`; semana inicia lunes; horario L–V 09:00–18:00 con comida 14:00–15:00 no computable, sin marcaje obligatorio (`S_d` = 480); sábado `NonWorkingDay`, domingo `RestDay`; tolerancia de entrada 10 min (`from_scheduled_start`), de salida 0; políticas en sus valores por defecto (§12.3); año 2027 (tope semanal 46 h, dobles 9 h, triples 4 h). Los IDs `CP-##` se mapearán a `TST-###` en 11.

| ID | Escenario | Datos de entrada | Resultado esperado | RN |
|---|---|---|---|---|
| CP-01 | Turno nocturno que cruza medianoche con comida | Turno lun 18-ene 22:00–mar 05:00 (`S_d` 420), comida 01:00–01:30 sin poder salir. Marcajes: 21:55 `ClockIn`, 01:00 `BreakStart` (tipo `Meal`), 01:30 `BreakEnd`, 05:20 `ClockOut` | Una jornada con fecha 18-ene; `Night` (`L_d` 420); comida computable; `W_d` 445; sin retardo; `Excess_d` 25 → `Overtime(Unauthorized)` 25 min. Variante comida con salida libre: `S_d` 390, `W_d` 415, `Excess_d` 25 | 004, 026, 027, 045, 080, 087 |
| CP-02 | Clasificación art. 60 | Horarios 15:00–22:30; 17:00–00:30; 05:00–13:00; 22:00–05:00 | `Mixed` (N 150, 7.5 h); `Night` (N 270, 7 h); `Mixed` (N 60); `Night` | 045, 046 |
| CP-03 | Cambio de horario en Ciudad Juárez | `America/Ciudad_Juarez`, turno sáb 6-nov 22:00–05:00 sin acuerdo de distribución; `ClockIn` 21:58, `ClockOut` 05:01. Variante sáb 13-mar 22:00–05:00 marcado exacto | `W_d` 483 (8:03 reales), `Night`, `S_d` 480, `C_d` 420 → extra 63 min. Variante: `S_d` y `W_d` 360, sin faltante ni extra | 003, 045, 080 |
| CP-04 | Tolerancia y base de minutos | `ClockIn` 09:08; 09:11; 09:11 con `from_grace_end`; 09:11 con `grace_in_minutes` null | Sin retardo; retardo 11; retardo 1; "diferencia 11 min" sin `LateArrival` | 061 |
| CP-05 | Aviso de retardo | Aviso 08:40, ETA 09:30; `ClockIn` 09:41. Variante: sin entrada en todo el día | `LateArrival` 41, `NotifiedInAdvance`, +11 min; aviso `Linked`. Variante: aviso `NoArrival` a las 18:00 y falta preliminar a las 00:00 con el aviso como antecedente | 065, 124, 181 |
| CP-06 | Permiso para llegar tarde aprobado | Permiso sin goce aprobado hasta 11:00; `ClockIn` 10:55 | Sin retardo; 115 min de permiso sin goce; `W_d` desde 10:55 | 060, 066 |
| CP-07 | Permiso aprobado después del retardo | `ClockIn` 10:40 → retardo 100; a las 12:00 se aprueba permiso hasta 11:00 | Retardo anulado con historial; 100 min de permiso | 066, 223 |
| CP-08 | Permiso expirado | Solicitud 07:00 para llegar 11:00; nadie responde; `ClockIn` 10:50 | Escala 09:00 al jefe del jefe; `Expired` a las 11:00; retardo 110 min; justificable 3 días hábiles | 182, 203, 068 |
| CP-09 | Salida anticipada | `ClockOut` 17:00 sin permiso; variante con permiso hasta 16:00 y salida 16:02 | `EarlyDeparture` 60; variante: sin incidencia, 118 min de permiso | 063, 067 |
| CP-10 | Permiso por horas con regreso tardío | Permiso 12:00–14:00; sale 12:01; regresa 14:30 | 119 min de permiso; `LateReturn` 30 min | 064, 129 |
| CP-11 | Semana con 11 h extra en 2027 | Semana 11–17-ene; `W_d`: lun 660, mar–vie 600; extra preautorizada | 660 min → 11 h: 9 dobles (lun 3, mar 2, mié 2, jue 2) + 2 triples (vie); CFDI Dobles `Dias` 4 / 9 h, Triples `Dias` 1 / 2 h; sin `OvertimeDaysLimitExceeded` (4 días con banda doble; con `triples_count_toward_days_limit = true` sí); `AboveArt784Threshold` | 083, 084, 085, 090 |
| CP-12 | Semana con 15 h extra en 2027 | Excedentes lun 240, mar 240, mié 240, jue 180 | 9 dobles, 4 triples, 2 de exceso ilegal (jue) exportadas como triples + `IllegalOvertime`; lun–mié 12 h totales sin alerta | 084, 085 |
| CP-13 | Acumulación de minutos | (a) 5 días × 25 min; (b) 5 días × 13 min | (a) 5 registros de 25 min; 2 h dobles + 5 min remanente. (b) Sin registros diarios; registro `WeeklyAccumulated` de 65 min; 1 h doble + 5 min. En ambos: `OvertimeDaysLimitExceeded` (5 días con minutos en banda doble) | 083, 085, 087 |
| CP-14 | Jornada de 12:30 | Horario 08:00–16:30 con comida 30 no computable (`S_d` 480); trabaja 07:00–20:00 con comida de 30 | `W_d` 750; `TotalDailyLimitExceeded` +30; `DailyOvertimeLimitExceeded` (270 > 240); todo registrado | 085 |
| CP-15 | Menor de 17 años | Jefe asigna 1 h extra; luego el menor sale 1 h después sin autorización | Asignación bloqueada (art. 178) con constancia; tiempo registrado; alerta alta inmediata; 1 h `Triple` con `MinorOvertime` | 051, 084, 086 |
| CP-16 | Horario 6×8 no ajustado a 2027 | L–S 08:00–16:30 comida 30 (`S_d` 480); semana 4–10-ene; trabaja exacto | `O_w` 2,880 > 2,760 → 2 h extra dobles asignadas al sábado; `WeeklyOrdinaryLimitExceeded`; advertencia de horario | 047, 081, 085 |
| CP-17 | Semana que cruza 2027→2028 | Distribución documentada 5 × 552 min (46 h); semana 27-dic-2027 a 2-ene-2028; trabaja exacto | `C_d` 552 con marca de riesgo; `most_favorable`: tope 2,640 → 120 min extra; `week_start`: 0; `prorate`: tope 2,725 → 35 min (remanente) | 006, 080, 081 |
| CP-18 | Base pactada vs. legal | Trabaja L–V 480 y sáb (`NonWorkingDay`) 360 | `ExcessOverAgreed` 360 → 6 h dobles y `DailyOvertimeLimitExceeded`; `ExcessOverLegal` 0; con `legal_only`: 0 h extra | 041, 082, 085 |
| CP-19 | Festivo, domingo y 7º día | (a) jue 16-sep 8 h con designación; sin designación. (b) Domingo programado (rotación) 8 h. (c) Trabaja lun 6 a dom 12-sep | (a) `HolidayWorkMinutes` 480, sin extra; sin designación + alerta. (b) `SundayWork`, sin `RestDayWorkMinutes`. (c) `SeventhConsecutiveDay`; domingo `RestDay` → `RestDayWorkMinutes` 480 | 041, 049, 050 |
| CP-20 | Vacaciones con festivo y FIFO | `SeniorityDate` 1-sep-2020; periodo 2026 con 2 disponibles (ya tuvo bloque de 12); solicita lun 13–dom 19-sep-2027 | `E` 2027 = 22; descuenta 4 días (jue 16 festivo; sáb y dom no); consume 2 de 2026 y 2 de 2027; sin advertencia de bloque (quedan 20) | 101, 104, 105, 106 |
| CP-21 | Vacaciones interrumpidas por incapacidad | Vacaciones aprobadas 4–15-oct (10 días); incapacidad validada 12–15-oct | 4 días reintegrados al periodo de origen; esas fechas quedan `MedicalLeave`; la fecha de regreso no cambia sola | 107, 122, 131 |
| CP-22 | Proporcionales al término | `SeniorityDate` 10-mar-2024; baja 9-nov-2027; saldo 2027 de 6 días | 18 × 245 / 366 = 12.05 + 6 = 18.05 días; marca de prima ≥ 25 % | 109 |
| CP-23 | Paternidad desde jueves | Inicio jue 1-abr-2027; tipo configurado con 4 días | Cubre 1, 2, 5, 6 y 7-abr; configuración de 4 días rechazada | 123, 221 |
| CP-24 | Faltas en 30 días | Faltas confirmadas 3, 10, 17 y 24-feb-2027 | Prealerta al confirmar la del 17; alerta con evidencia al confirmar la del 24; sin acción disciplinaria automática | 126 |
| CP-25 | Falta preliminar anulada por sincronización | Turno mar 9-mar sin marcajes; jue 11-mar 10:00 llegan `ClockIn` 08:55 y `ClockOut` 18:02 offline (geocerca `Inside`) | Falta `Preliminary` a las 00:00 del 10-mar; anulada con historial al sincronizar; marcajes `Valid`; `W_d` 487; 7 min excedentes sin registro | 024, 124, 087 |
| CP-26 | Corrección rechazada | 3-feb: `ClockIn` 09:00 sin salida; RH propone `ClockOut` 18:00; trabajador rechaza ("salí a las 19:30") con contrapropuesta; RH rechaza la contrapropuesta y resuelve | `PendingEmployee → Rejected` (+ `PendingApproval` 19:30 → `Rejected`); `EmployerResolved` con evidencia: vigente 18:00, `Disputed`, `W_d` 480; sección "correcciones no aceptadas" en exportación. Variante sin respuesta: `NoResponse` al 5º día, nunca `Accepted` | 162, 163, 164, 187 |
| CP-27 | Corrección del trabajador aprobada con cambio | Solicita salida 18:05; jefe aprueba 18:00 | Solicitud `Withdrawn` + contrapropuesta `PendingEmployee`; al aceptar: `Accepted`, vigente 18:00 | 161, 187 |
| CP-28 | Marcaje offline sincronizado 3 días después del cierre | Periodo semanal 1–7-mar cerrado lun 8-mar 10:00; vie 5-mar `ClockIn` 08:00 en línea; `ClockOut` 17:00 offline sincronizado lun 8-mar 19:00 | `OfflineDelayExceeded` (74 h) → `UnderReview`; snapshot intacto (viernes exportado incompleto, 0 min del tramo abierto); `W_d` 480; `ExtemporaneousAdjustment` +480 min (provisional) en el periodo 8–14-mar con referencia al 5-mar; resumen de la semana → versión 2 | 008, 024, 224, 169 |
| CP-29 | Viajero de zona Centro a Pacífico | Trabajador `Field`, base CDMX; viaje (solo fechas) 8–10-mar a Culiacán con hora local. Lun: `ClockIn` 07:30 CDMX, `ClockOut` 16:30 Culiacán. Mar: `ClockIn` 09:05 Culiacán. Variante sin viaje registrado | Lun: zona CDMX (día de salida); app "16:30 Culiacán · 17:30 hora base"; `W_d` 540 (traslado computa) → 60 min extra. Mar: zona `America/Mazatlan`, sin retardo. Variante: mar retardo 65 min + aviso; al registrar el viaje retroactivo, retardo anulado | 002, 003, 145, 148, 149 |
| CP-30 | Hora del dispositivo manipulada | Última sync 08:00:00; marcaje offline 2 h después por monotónico; reloj del dispositivo 10:30 | `TrustedTimestamp` 10:00:00; `ClockSkewExceeded` (1,800 s) → `UnderReview`; con reinicio intermedio: `TimeUnverifiable` | 007, 008, 144 |
| CP-31 | Duplicado y fuera de secuencia | (a) Mismo `ClientPunchId` enviado 2 veces. (b) `ClockIn` en línea 09:10 y `ClockIn` offline 08:55 sincronizado a las 12:00 | (a) Un solo marcaje, mismo folio. (b) Ambos conservados; 08:55 abre el tramo; 09:10 `OutOfSequence` → `UnderReview`; retardo recalculado con 08:55 (sin retardo) | 022, 023, 024 |
| CP-32 | Fuera de geocerca y viaje retroactivo | `OnSite`; lun 14-jun 09:02 a 3 km del centro (geocerca 150 m, precisión 15 m); mar 15-jun se aprueba viaje para el 14 | `Outside(2,850 m)` → `UnderReview`; al aprobar: `AutoRevalidated` → `Valid`; recálculo de zona y retardo | 142, 144, 145 |
| CP-33 | Desconexión en teletrabajo | Diego `Remote`, fin 18:00; jefe rechaza una solicitud mié 21:00; contacto "fuerza mayor"; Diego marca entrada 21:30 | Notificación entregada jue 09:00 y jefe informado; contacto inmediato con `OutOfHoursContact`; marcaje registrado con `OutsideScheduleWork` y extra no autorizada | 150, 087 |
| CP-34 | Híbrido sobre el 40 % | Marzo 2027: 9 de 20 jornadas remotas; sin acuerdo de teletrabajo. Variante modalidad `Remote` | Alerta "supera 40 %" (45 %); variante sin alerta | 146 |
| CP-35 | Delegación, autoaprobación y cambio de jefe | (a) Mariana de vacaciones 10–20-may con Luis delegado; solicitud del equipo el 12; solicitud de Luis. (b) Jefe A → B efectivo 10-may con 2 pendientes en nivel jefe y 1 ya aprobada por A pendiente en RH | (a) "Luis, por delegación de Mariana"; la de Luis sube al jefe de Mariana. (b) Las 2 se reasignan a B con notificación; la tercera sigue en RH con la aprobación de A válida | 201, 202, 205 |
| CP-36 | Cambio de política a mitad de periodo | Tolerancia 10 → 5 vigente desde mié 12-may; `ClockIn` 09:07 el lun 10 y el mié 12. Variante: cambio publicado el 12 con vigencia 3-may y periodo 3–9-may ya cerrado | Lun: sin retardo; mié: retardo 7. Variante: periodo cerrado intacto salvo "reprocesar periodo" (que genera ajustes) | 222, 223, 224 |
| CP-37 | Publicación de disposiciones STPS (datos ficticios de prueba) | Versión con micro (≤ 10) obligadas desde 1-ene-2028, gracia 60 días; razón social con 8 trabajadores; exención total de un puesto con fundamento; otra sin fundamento | `MandatoryFrom` 2028-01-01; alertas de cumplimiento `Info` hasta el fin de la gracia; puesto exento: `Exempt`, sin recordatorios ni faltas derivadas; exención sin `legal_basis` rechazada; sin despliegue de código | 240, 241, 243 |
| CP-38 | Lactancia | (a) Reducción 60 min al final; `ClockOut` 17:00. (b) Dos reposos `Lactation` 11:00–11:30 y 16:00–16:30 | (a) Sin `EarlyDeparture`; minutos esperados 420. (b) 60 min computables; sin `BreakOverrun` | 026, 060, 123 |
| CP-39 | Suspensión disciplinaria | (a) 9 días; (b) 5 días sin acta de audiencia; (c) 5 días con RIT depositado y acta previa | (a) y (b) rechazadas; (c) fechas `DisciplinarySuspension`, sin faltas | 127 |
| CP-40 | Convenio no aceptado | v2 publicada 1-feb; trabajador con v1 no acepta v2; trabajador nuevo sin aceptación | Marcajes `Valid` en ambos casos; el primero ligado a v1 con `NewerVersionPending`; el segundo con `NoAgreement` en jornadas, tablero y exportación | 168, 189 |

---

## 16. Contradicciones detectadas entre documentos

> **Historial — no reabrir.** Todas las filas de esta tabla están resueltas al 13-nov-2026; el estado consolidado está en el registro global de discrepancias (README §5). Las filas C-01 a C-15 quedaron corregidas en los documentos de origen (01, 02, 05, 06, 08, 09).

| # | Documentos | Contradicción | Resolución aplicada |
|---|---|---|---|
| C-01 | 02 §6.1, RF-VER-007 (MVP), RF-MAR-015 CA1, S-10 vs. README D11 | 02 pone la verificación facial 1:1 con liveness en el MVP | D11: en el MVP la selfie es evidencia sin comparación; 1:1 en `F2` (RN-142) |
| C-02 | 02 RF-VER-011 (`Block`), RF-VER-009 CA2, RF-MAR-015 CA3 vs. D18 | 02 permite bloquear el marcaje ante fallo de verificación, IP o centro ajeno | D18: siempre `UnderReview`; solo se rechaza por fallas criptográficas o de identidad (RN-144, RN-151). La UI sí puede ocultar canales no permitidos |
| C-03 | 02 RF-COR-009 vs. D21 | 02 fija la conformidad por periodo de nómina | D21: semanal por defecto (RN-169) |
| C-04 | 01 NRM-055 y §5.2 (`retention_default_years`: 5 años desde el registro); 08 §4.4 (mayor entre art. 804 y 5 años desde el registro) vs. D17 | Base del plazo de retención | D17: 5 años después de la baja (no afecta reglas de cálculo; corregir 01 y 08) |
| C-05 | 02 RF-MAR-006/007 vs. 08 §4.6 y matriz F07/F09 | Ventana offline 72 h vs. 7 días; nombres de señales distintos (`LateSync`/`OfflineDelayExceeded`, `ClockTampering`/`ClockSkewExceeded`, `DeviceRebooted`/`TimeUnverifiable`) | **Resuelta por D25 y D35:** 72 h por defecto, configurable hasta 168 h; fuera de ventana → `UnderReview` con `OfflineDelayExceeded`. Nombres canónicos de RN-143/06, sin alias; 02 y 08 corregidos |
| C-06 | 01 ZG-19 y P-02 vs. D15 | 01 sugiere bloqueo opcional del marcaje hasta aceptar el convenio | D15: nunca se bloquea (RN-168) |
| C-07 | Encargo del coordinador vs. glosario de 02 | `LeaveRequest` es permiso con/sin goce (no vacaciones); no existen `EarlyLeaveRequest`, `AbsenceRequest`, `WeeklySummaryAcknowledgement`, `RecordingAgreement`, `PeriodClose` | Se usan los nombres del glosario: `VacationRequest`, `EarlyDepartureRequest`/`HourlyLeaveRequest`, `LeaveRequest`/`AbsenceNotice`/`MedicalLeave`, `TimesheetAcknowledgement`, `TimeRecordingAgreement`/`AgreementAcceptance`, `PayPeriodClose` |
| C-08 | 02 RF-INC-007 CA1 y RF-INC-008 CA1 vs. principio de no doble cómputo | Exportan 2 h de permiso aunque el trabajador laboró parte del lapso (10:55–11:00; 16:00–16:02) | El permiso cuenta solo minutos no trabajados (115 y 118 min; RN-066/067). Ajustar los CA en 02 |
| C-09 | 02 RF-HEX-004 CA1 vs. 01 §5.1 | Ejemplo con límite diario de 3 h (texto previo a la reforma) | Vigente: 4 h desde 1-may-2026 (`L.overtime_max_hours_per_day`) |
| C-10 | 01 NRM-029 CA vs. 01 S-04 / ZG-05 | "Extra en 5 días → alerta" choca con que las triples no cuentan para el límite de 4 días | Se aplica S-04: cuenta el día si tiene minutos en banda doble (RN-085); el CA de NRM-029 se cumple cuando las 5 jornadas tienen dobles. Pendiente de validación legal (§18) |
| C-11 | 02 RF-COR-008 vs. D14 / NRM-016 | "Sobre periodos cerrados solo RH" impediría al trabajador objetar tras un cierre semanal rápido | El trabajador puede solicitar dentro de su ventana; si el periodo está cerrado, aprueba RH como extemporánea (RN-166) |
| C-12 | 02 RF-TUR-012 (traza "art. 61") vs. 01 | El máximo semanal está en el art. 59 + transitorio 2.º, no en el 61 | Se cita art. 59 (RN-081) |
| C-13 | RN-085 (versión anterior) | `WeeklyOrdinaryLimitExceeded` usaba `ExcessOverLegal` semanal, que suma el excedente diario sobre `L_d` (art. 61) con el desborde semanal (art. 59) | Corregido: la alerta usa solo `Overflow_w^legal` (art. 59 + transitorio 2.º); el excedente diario es extra (RN-080) |
| C-14 | RN-143 (versión anterior) vs. 06 §3.6.1 | RN-143 trataba `RevokedDevice` como alias de `KioskRevokedAfterCapture` y omitía `EvidenceReencoded`, `WeakKeyStorage`, `KioskPinMismatch`, `KioskUnmanaged` y `EvidenceNotReceived` | RN-143 alineado a 06 §3.6.1: `DeviceRevokedAfterCapture` (alias anterior `RevokedDevice`) y `KioskRevokedAfterCapture` son señales distintas |
| C-15 | README D35 vs. 06 `ENT-RiskSignal` (versión anterior) | 06 remitía el catálogo a RN-143 | Resuelto: 06 §3.6.1 es la fuente única; RN-143 lo reproduce y remite a él |

---

## 17. Supuestos y preguntas abiertas

**Supuestos**
- **SUPUESTO S-01:** la extra se mide contra la jornada **pactada** (`overtime_basis = agreed`); el exceso sobre el máximo legal se calcula siempre como indicador de cumplimiento (RN-082).
- **SUPUESTO S-02:** las horas en descanso semanal o festivo hasta `L_d` son "descanso/festivo laborado" (banderas arts. 73/75), no extra; el excedente sobre `L_d` sí es extra (RN-080).
- **SUPUESTO S-03:** se distingue `NonWorkingDay` (día libre por distribución) de `RestDay` (descanso del art. 69); trabajar en el primero es extra (RN-041).
- **SUPUESTO S-04:** el art. 60 se evalúa sobre intervalos efectivos (incluye pausas computables) y la clasificación del horario programado gobierna `L_d` (RN-045).
- **SUPUESTO S-05:** prima dominical y festivo se atribuyen por `WorkdayDate`; el reparto por fecha calendario se exporta siempre (RN-049).
- **SUPUESTO S-06:** los minutos de permiso excluyen los minutos trabajados (RN-066/067).
- **SUPUESTO S-07:** la tolerancia aplica también después de un permiso aprobado (RN-066).
- **SUPUESTO S-08:** sin redondeo por defecto; el modo `down` está prohibido (RN-029).
- **SUPUESTO S-09:** el remanente semanal (< 60 min) se reporta y no se arrastra; la empresa puede pagar fracciones (RN-083).
- **SUPUESTO S-10:** defaults de traslado de RN-148 (viaje ordenado fuera de horario computa; tramos domicilio–cliente de personal de campo computan menos el trayecto normal declarado, por defecto 0).
- **SUPUESTO S-11:** en viajes registrados solo con fechas, el día de salida se evalúa en la zona de origen (RN-002).
- **SUPUESTO S-12:** una incapacidad durante vacaciones reintegra los días (fuente secundaria de blog, sin tesis identificada) (RN-107).
- **SUPUESTO S-13:** proporcionales con días reales del año de servicio y 2 decimales (RN-109); aniversario de 29-feb → 28-feb (RN-100).
- **SUPUESTO S-14:** prescripción de vacaciones = aniversario + 18 meses; nunca se descuenta sola (RN-103).
- **SUPUESTO S-15:** la suspensión disciplinaria se cuenta en días naturales (RN-121, RN-127).
- **SUPUESTO S-16:** ~~ventana offline de 72 h (RN-008).~~ **Resuelto por D25:** 72 h por defecto, configurable hasta 7 días.
- **SUPUESTO S-17:** desconexión activa por defecto para todas las modalidades; obligatoria en remoto (RN-150).
- **SUPUESTO S-18:** "horas laborables" para escalamiento = horario del aprobador o L–V 09–18 (RN-203); rutas multinivel con aprobadores distintos (RN-201). **Precisado por el dueño (19-dic-2026, PA-F2-004-1 y PA-F2-004-3):** horas efectivas del horario del aprobador en su zona IANA, sin festivos aplicables; el respaldo L–V 09:00–18:00 vive en la política `Approval.fallback_business_hours` (§12.3), su única configuración. **Precisado por el dueño (22-dic-2026, PA-F2-004-45):** para RH del alcance como grupo o un aprobador sin expediente, el respaldo en `Tenant.DefaultTimeZone`, sin festivos aplicables ni las pausas no computables declaradas; nunca se descuenta una pausa inexistente ni se resta dos veces. **Precisado por el dueño (22-dic-2026, PA-F2-004-49, opción (a)):** en ese respaldo solo cuentan los festivos nacionales, y el calendario es el mismo para el mismo grupo, sea cual sea la razón social o el centro del solicitante; una persona con expediente conserva los festivos de RN-048. **Resolución de la clave (`SUPUESTO`, revisión del PR #497, comentario 5025892373):** para un aprobador con expediente, el valor de `Approval.fallback_business_hours` resuelto para él (RN-220); para RH como grupo o un aprobador sin expediente, solo el de nivel `Tenant`.
- **SUPUESTO S-19:** descanso mínimo entre jornadas de 8 h, solo informativo (RN-032).
- **SUPUESTO S-20:** minutos de extra bajo el umbral acumulan y generan un registro semanal al llegar a 60 (RN-087).
- **SUPUESTO S-21:** `Team` se ubica entre `WorkSite` y `PolicyGroup` en la jerarquía (RN-220).
- **SUPUESTO S-22:** los registros se ligan a la última versión del convenio aceptada por el trabajador (RN-168).
- **SUPUESTO S-23:** **Resuelto por D37:** el resumen semanal se genera dentro de las 24 h posteriores al cierre de la semana laboral y admite respuesta durante 5 días naturales; la objeción crea un solo caso (D29) (RN-169).
- **SUPUESTO S-24:** sin aceptación ni resolución masiva de correcciones (RN-167).

**Preguntas abiertas**
- **PREGUNTA ABIERTA P-01:** ¿Se confirma con un abogado laboralista que la extra se mide contra la jornada pactada cuando es menor a la legal (S-01) y que el descanso o festivo laborado hasta `L_d` no es además extra (S-02)?
- **PREGUNTA ABIERTA P-02:** ¿Se aceptan los defaults de traslado (RN-148), en especial que el viaje ordenado fuera de horario computa y cómo se trata el primer y el último tramo del personal de campo (PA-11)?
- **PREGUNTA ABIERTA P-03:** ¿Una incapacidad durante vacaciones reintegra los días por defecto (S-12)? Requiere validación legal.
- **PREGUNTA ABIERTA P-04:** ~~¿Ventana offline de 72 h (02) o de 7 días (08)?~~ **Resuelta por D25.**
- **PREGUNTA ABIERTA P-05:** ¿Prima dominical y festivo en jornadas que cruzan medianoche por fecha de jornada (S-05) o por fecha calendario?
- **PREGUNTA ABIERTA P-06:** ¿Se adopta solo la clasificación semanal de dobles/triples de 01 (NRM-028), o la lectura alternativa en la que el exceso sobre 4 h diarias o sobre 4 días ya es triple (arts. 66 y 68)? Hoy esos excesos solo generan alertas (RN-085).
- **PREGUNTA ABIERTA P-07:** ¿Debe existir la opción "la entrada anticipada no computa sin autorización" (RN-071), dado el riesgo frente al art. 58?
- **PREGUNTA ABIERTA P-08:** ¿El trabajador puede solicitar correcciones de periodos cerrados dentro de su ventana (RN-166, C-11), o solo RH?
- **PREGUNTA ABIERTA P-09:** ~~¿Por qué vía objeta el trabajador una pausa imputada (RN-026, H-001) si el tenant desactiva el resumen semanal (`P.Correction.weekly_summary_enabled = false`, RN-169)?~~ **Resuelta como decisión de diseño** (dueño, 14-dic-2026, PR #337): el resumen sigue siendo configurable y, si está desactivado, el trabajador objeta desde el desglose de su jornada, con la atención de D29 y la aceptación o el rechazo de D14 (RN-026). La evolución del contrato (hoy ENT-TimesheetObjectionCase exige `TimesheetId`) es **especificación pendiente** de un PR normativo previo a implementar esa vía (`decision-log.md`); hasta entonces aplica la salvaguarda de RN-026.

---

## 18. Puntos que requieren validación legal

Reglas implementadas con un criterio por defecto **configurable** que un abogado laboralista debe validar antes de la salida a producción (y de nuevo cuando la STPS publique sus disposiciones). Ninguno bloquea el desarrollo: todos son parámetros.

| # | Tema | Criterio por defecto | Riesgo si el criterio es incorrecto | Regla / parámetro |
|---|---|---|---|---|
| VL-01 | **Horas extra contra la jornada pactada** cuando es menor que la legal | La extra se mide contra la jornada pactada (`overtime_basis = agreed`); el exceso sobre el máximo legal se reporta aparte | Pagar de más (si basta el máximo legal) o reclamos de extra (si se mide contra el legal) | RN-080, RN-082; S-01; P-01 |
| VL-02 | **Distribución acordada vs. límite diario del art. 61** (p. ej., 5 × 9.2 h) | Se permite con acuerdo documentado y marca de riesgo; no se cuenta como extra diaria | Reclamo de extra diaria; la tesis de 1989 (reg. 227053) se dictó con el texto anterior del art. 59 | RN-047, RN-080; ZG-06 de 01 |
| VL-03 | **Unidad y alcance del transitorio cuarto** (9/9/10/11/12) y si las triples cuentan para el límite de 4 días y 4 h diarias | Tope **semanal** de horas dobles; las triples cuentan para las 12 h diarias pero no para los 4 días | Clasificación incorrecta de dobles/triples o alertas indebidas | RN-084, RN-085; ZG-04, ZG-05, S-03, S-04 de 01; P-06 |
| VL-04 | **Prima dominical y festivo en turnos que cruzan medianoche** | Se atribuyen por `WorkdayDate`; se exporta además el reparto por fecha calendario | Pago de prima o de festivo sobre la fecha equivocada | RN-049; S-05; P-05 |
| VL-05 | **Descanso o festivo laborado hasta `L_d`** | Bandera de descanso/festivo laborado (arts. 73 y 75), no extra; el excedente sobre `L_d` sí es extra | Doble pago o falta de pago | RN-049, RN-080; S-02 |
| VL-06 | **Incapacidad durante vacaciones** | Reintegra los días laborables cubiertos (`medical_leave_interrupts_vacation = true`); fuente secundaria, sin tesis identificada | Saldo de vacaciones mal calculado | RN-107; S-12; P-03 |
| VL-07 | **Tiempo de traslado de viajeros y personal de campo** | Computa el traslado ordenado y el viaje ordenado fuera de horario; domicilio–centro fijo no computa; tramos domicilio–cliente de campo computan menos el trayecto normal declarado (defecto 0) | Subcómputo de jornada (art. 58, "a disposición") o sobrecómputo | RN-148; S-06 y ZG-10 de 01; P-02 |
| VL-08 | **Prescripción de vacaciones** | 1 año desde que vence la ventana de 6 meses (art. 516); nunca se descuenta sola | Perder días que aún son exigibles, o mantener días prescritos | RN-103; S-14 |
| VL-09 | **Multa "por trabajador afectado"** | Exposición estimada por trabajador (art. 992: "se impondrá sanción por cada uno de los trabajadores afectados" cuando un acto u omisión afecte a varios) | Sub o sobreestimación del riesgo en tableros | 01 §3.11, ZG-20 |
| VL-10 | **Forma de acreditar el "acuerdo"** del registro (prueba plena) | Aceptación electrónica individual + cláusula de contrato, CCT o RIT; no aceptar no bloquea (D15) | Perder la prueba plena del art. 132 fr. XXXIV | RN-168; ZG-02, ZG-19 de 01 |
| VL-11 | **Entrada anticipada que no computa** sin autorización | Computa por defecto (art. 58); la opción contraria exige advertencia | Reclamo de tiempo a disposición no pagado | RN-071; P-07 |
| VL-12 | **Corrección resuelta por el empleador** sin aceptación (D14) | Se aplica con justificación y queda "en disputa" en todas las exportaciones | Valor probatorio reducido de esos días | RN-164 |
| VL-13 | **Tolerancia y retardos** convertidos en suspensión | Solo como propuesta de suspensión disciplinaria con RIT depositado, acta de audiencia y ≤ 8 días (arts. 107, 423 fr. X) | Nulidad de la sanción y reclamo de salarios | RN-070, RN-127 |
| VL-14 | **Art. 784 fr. VIII (9 h semanales) frente a los nuevos topes** | Alerta informativa `AboveArt784Threshold` | Carga de la prueba en extras entre 9 y 12 h | RN-085; ZG-03 de 01 |


# ADR-005 — Offline-first con marcajes firmados por dispositivo y hora confiable monotónica

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D6 (marcaje sin conexión en Expo) · `mechanism`: **propuesto** (marcajes firmados con llave de hardware, `timeToken`) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- D6 exige marcar sin conexión y sincronizar después. El personal de campo, de obra y de plantas con mala señal depende de ello (RF-MAR-006/007).
- RNF-007/008 piden al menos 1,000 marcajes o 14 días en cola, registro en ≤ 1 s y cero pérdidas ante cierre de la app, reinicio o batería agotada.
- Un marcaje offline es la vía más fácil de fraude: fabricar fechas, alterar la hora del teléfono o repetir envíos (08 §4.6, F07–F09).
- Expo: SQLCipher no funciona en Expo Go, y las llaves de hardware y las atestaciones requieren módulos nativos (08 S-07).

## Decisión

1. **Llave de dispositivo P-256 no exportable** (StrongBox o TEE en Android, Secure Enclave en iOS), creada en un módulo propio `@jornada/device-keys` (Expo Modules API) al vincular el dispositivo. La vinculación incluye atestación: Key Attestation y Play Integrity en Android, App Attest en iOS. Sin hardware seguro se usa una llave de software con la señal `WeakKeyStorage` y una ventana offline más corta.
2. **Sobre firmado** por marcaje: `clientPunchId` UUIDv7, `deviceSeq`, tiempos, evidencias y comentario. La firma es ECDSA-P256-SHA256 sobre el JCS del sobre. Las coordenadas viajan como strings.
3. **Tiempo:** cada marcaje lleva `deviceWallClock`, `monotonicNs` y `bootId`, más la última sincronización (`serverInstant`, `monotonicNs`, `bootId`) obtenida de `GET /api/v1/time`. El reloj monotónico debe **incluir el reposo**: `elapsedRealtimeNanos()` en Android y `CLOCK_MONOTONIC_RAW` (o `mach_continuous_time`) en iOS, **no** `systemUptime`. El servidor calcula `trustedOccurredAt` y guarda la fuente, junto con todas las horas y las señales `ClockSkewExceeded` y `TimeUnverifiable` (nombres canónicos del catálogo de 06, D35; `DeviceRebooted` es alias). Para las reglas manda la hora confiable (D18; el detalle lo fija 03).
4. **Cola local** en `expo-sqlite` con SQLCipher; la llave está en `expo-secure-store`. Si SQLCipher no está compilado, la app lo detecta con `PRAGMA cipher_version` y se niega a operar offline. El marcaje se persiste antes de confirmarlo en la UI, y la cola solo se borra tras `acked`.
5. **Sincronización idempotente:** lotes de hasta 50 en orden FIFO por `deviceSeq`. Cada elemento recibe una de estas respuestas: `accepted`, `duplicate`, `rejected` (solo por fallas criptográficas o de identidad) o `retryLater`. Los reintentos usan backoff exponencial con *jitter* y respetan `Retry-After`. La selfie se sube después y se verifica contra el hash firmado. La sincronización se dispara por eventos de la app; las tareas en segundo plano son solo una oportunidad. Los lotes de cualquier versión antigua de la app siempre se aceptan.
6. **Sin conflictos de escritura:** offline solo se inserta. Las anomalías (dos `ClockIn`, secuencias inválidas) se conservan con señal y van a revisión.
7. **Límites por política:** ventana offline de **72 h por defecto, configurable por empresa hasta 7 días** (D25; 24 h con llave de software); pasada la ventana el marcaje se acepta con `OfflineDelayExceeded`, **nunca se descarta**. Capacidad de 1,000 marcajes o 14 días. Caché de historial de 31 días.
8. **El kiosco** usa el mismo protocolo con su llave de dispositivo.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Confiar en la hora del dispositivo | Manipulable de forma trivial (F07) |
| Firmas HMAC con un secreto compartido en la app | El bundle JS es legible y el secreto se extrae |
| Usar las assertions de App Attest como firma de marcajes en iOS | Diferente de Android, con dependencias de disponibilidad; se usa App Attest solo para atestación |
| `AsyncStorage` o archivos sin cifrar | Incumple SEC-039 |
| *Background sync* como mecanismo principal | Sistemas operativos restrictivos; viola "sin depender de tareas en segundo plano" (RF-MAR-007) |

## Consecuencias

- **Positivas:** ningún marcaje real se pierde; el fraude offline se vuelve costoso y deja evidencia; la protección contra repeticiones y duplicados está garantizada (SEC-012..014); las horas son defendibles.
- **Negativas:** requiere *development builds* (EAS) y código nativo Kotlin/Swift (riesgo RT-05, con un spike temprano). Los dispositivos de gama baja sin TEE dan una garantía menor. El reloj monotónico debe validarse por plataforma.

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

D6, D18; RF-MAR-005, RF-MAR-006, RF-MAR-007, RF-VER-013; RNF-007, RNF-008, RNF-009, RNF-028; SEC-011, SEC-012, SEC-013, SEC-014, SEC-015, SEC-022, SEC-039; NRM-004; 08 §4.6, §6 (F07–F09); 05 §6.

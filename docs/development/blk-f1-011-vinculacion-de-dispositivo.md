# BLK-F1-011 — Vinculación de dispositivo, atestación y refresh ligado (TimeTracking)

> **Estado (26-dic-2026):** en curso. La parte **11a** (esta nota con el plan de partes y el núcleo puro de la vinculación, §1) está en revisión en #542, ajustada con las respuestas técnicas recomendadas que recibió ese PR (§1, «Respuestas técnicas recomendadas»). Las partes de servidor siguientes (11b a 11e) no necesitan teléfonos ni cuentas; las de cliente y el cierre (11f a 11h) sí. **Nada de este bloque acredita todavía RF-VER-013 ni SEC-012, SEC-015, SEC-022 o SEC-026**, y esta parte no agrega nada a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.
>
> **Qué es** (10 BLK-F1-011): que cada marcaje de la app venga de un dispositivo vinculado con una llave P-256 no exportable (05 §6.1, SEC-012). El servidor recibe la llave pública con su atestación (Key Attestation y Play Integrity en Android, App Attest en iOS; SEC-015), aplica la política de dispositivos activos (1 por defecto; cambio aprobado en automático con `NewDevice` durante 24 h o por RH; RF-VER-013, SEC-022), permite desvincular (el trabajador o RH) y liga el *refresh token* al dispositivo con un `device_assertion` firmado por su llave (05 §8.2, ADR-008, SEC-026). Sin hardware seguro, la llave de software se acepta con `WeakKeyStorage` y una ventana *offline* de 24 h (05 §6.6, 08 RR-12).
>
> **Ya existen y este bloque los usa:** el catálogo de señales de 06 §3.6.1 en `RiskSignals` (`WeakKeyStorage`, `DeviceIntegrityFailed`, `NewDevice`, `DeviceRevokedAfterCapture`), el motivo de intento `DeviceRevokedBeforeCapture` de `PunchAttempt`, la clave `Verification.offline_max_window_hours` del catálogo de políticas de Organization (72 por defecto, de 1 a 168, D25), el cliente OpenIddict `jornada-mobile` con Code + PKCE (BLK-F0-006, BLK-F0-011 parte 11b) y el verificador .NET de referencia y los vectores sintéticos del spike (PR #3, BLK-F0-002, sin fusionar).

## Desviación del plan, aprobada por el dueño (26-dic-2026, «Adelantar sin cuentas»)

10 hace depender este bloque de **BLK-F0-002** (el spike de llaves del PR #3: borrador, con el veredicto de ADR-021 «NO-GO por falta de ejecución» porque no se ha corrido en teléfonos) y de **BLK-F0-011** (la app base: su parte con dispositivos espera al dueño), además de BLK-F1-006 (fusionado). D60 dice que ninguna capacidad de *backend* que funcione sin la app la espera; el dueño autorizó el 26-dic-2026 adelantar el trabajo de servidor de este bloque sin cuentas de tienda ni teléfonos.

**Lo que se adelanta:** el núcleo puro (11a), el esquema (11b), los *endpoints* de vinculación con validadores probados contra cadenas y objetos sintéticos (11c), la desvinculación (11d) y el *handler* de *refresh* (11e). Los validadores **nunca** informan un éxito simulado en producción (D60): mientras no haya cuentas ni evidencia de dispositivo están apagados fuera de las pruebas, cada verificación sale `NotAvailable` y la vinculación queda con la ventana de 24 h de una llave de software (§1, `SUPUESTO` 4). La atestación tampoco se trata nunca como prueba de lugar, hora o actividad.

**Lo que sigue bloqueado:**

- **Teléfonos:** la evidencia de llave de hardware (la tabla por dispositivo de ADR-021 y los 100 vectores firmados en un teléfono, criterios C3 y C6), Key Attestation, Play Integrity y App Attest reales contra los servicios de Google y Apple, y el veredicto de ADR-021 que el dueño ratifica.
- **Cuentas (las aprovisiona el dueño, D60):** proyecto de Google Cloud y Play Console (vincular el proyecto, descifrar los veredictos de Play Integrity, pedir el aumento de cuota antes del piloto, SEC-055), Apple Developer (App ID con la capacidad App Attest) y EAS (solo el plan gratuito, ADR-021 §14).

**Plan de partes.** Cada parte en su PR, fusionable sola y de ≤ ~1 500 líneas. Marcas: **[docs]** espera un PR de documentación (cambios a `docs/normative/v0.4/**`, que nunca van en un PR de código); **[dueño]** espera una decisión del dueño; **[espera X]** espera otro bloque, otra parte, teléfonos o cuentas.

1. **11a — nota y núcleo puro** (§1, este PR): JWK P-256 y huella RFC 7638; almacenamiento de llave y ventana *offline*; veredicto de atestación y sus señales; decisión de la vinculación (límite, reemplazo, OTP, aprobación); máquina de estados con `RevokedReason`; desvinculación propia; revocación frente a la captura; reto de un solo uso. Todo `internal` en `Domain/Devices`, sin I/O ni reloj. **Sin bloqueo.**
2. **11b — esquema:** `time.EmployeeDevice` como lo describe 06 (RLS por `SESSION_CONTEXT`, `CHECK` desde los tipos de 11a, UQ de `PublicKeyThumbprint` por tenant, mutable solo en estado), el almacén de retos de un solo uso con RLS, las clases de tabla, los *handlers* ARCO de los datos técnicos suprimibles (`InstallationId`, `Model`, `OsVersion`, `AppVersionAtBinding`, `AttestationDetailJson`; D56, `IsHeld()` antes de suprimir, D28) y su línea del inventario. **[docs]** 06 no tiene la entidad del reto (propuesta abajo). **[dueño]** dónde se guarda «pendiente de aprobación de RH» (pregunta 2).
3. **11c — `POST /devices/challenges` y `POST /devices`:** `Idempotency-Key`, el reto canjeado en la misma escritura que el alta, `DeviceLimitReached` (409) y `ValidationFailed`, el evento `DeviceBoundV1`, OpenAPI y cliente. Validadores de Key Attestation (raíces de Google actualizables sin desplegar, revocación, sin longitud de cadena fija, *challenge* y llave de la hoja iguales a la `publicKeyJwk`; ADR-021 §11), de Play Integrity (`requestHash`) y de App Attest, probados con cadenas y objetos sintéticos y **apagados por bandera fuera de las pruebas** (D60). **[espera cuentas y teléfonos]** solo para encenderlos.
4. **11d — desvinculación:** `GET /me/devices`, `POST /me/devices/{deviceId}/revoke` (bloqueado si la app declaró pendientes, RF-MAR-006 CA3), `POST /employees/{employeeId}/devices/{deviceId}/revoke` (RH y ADM, SEC-018), `Termination` al terminar la relación laboral, el evento `DeviceRevokedV1` y la revocación de los *tokens* del dispositivo. **[espera 11c]**.
5. **11e — *refresh* ligado:** el *handler* de OpenIddict que exige `device_assertion` (JWT firmado con la llave del dispositivo) en cada *refresh*, con rotación y detección de reutilización que revoca la autorización completa (05 §8.2, ADR-008, SEC-026). **[espera 11c]**; **[dueño]** el formato de la firma del `device_assertion` (pregunta 9).
6. **11f — cliente `@jornada/device-keys` productivo:** API estable y pruebas nativas. **[dueño]** la decisión de fusionar el spike del PR #3; **[espera teléfonos]**.
7. **11g — UX-006 en la app:** la vinculación al final de la activación, la variante «cambio de dispositivo» (RF-VER-013 CA1) y el estado sin hardware seguro (sin mensaje alarmante). **[espera 11f]**.
8. **11h — cierre:** RF-VER-013 CA1 y CA2 de punta a punta, un *refresh token* copiado a otro dispositivo rechazado, emulador o app reempaquetada → `DeviceIntegrityFailed` (TST-065, parte), límite de 1 aplicado, registro en los *gates* de solo lo cubierto por completo y los cambios a docs consolidados. **[espera teléfonos y cuentas]**.

## 1. Núcleo puro (parte 11a)

Todo es código puro dentro del módulo TimeTracking (dueño de `time.EmployeeDevice`), `internal` y en `Domain/Devices`: sin EF, sin ASP.NET, sin reloj ni *logs*. Cada valor de la empresa llega como argumento (la ventana *offline*, el límite y el modo de aprobación); nada lo usa todavía.

**Tamaño:** 1 335 líneas de código y pruebas (790 en `Domain/Devices`  con sus comentarios de documentación; 545 de pruebas) más esta nota.

| Qué | Dónde | Cómo |
|---|---|---|
| Llave pública y huella | `DevicePublicKey.cs` | `TryRead(JsonElement)` en orden fijo: objeto, miembro repetido, `d` (privado), `kty` = `EC`, `crv` = `P-256`, `alg` = `ES256` y `use` = `sig` si están, `x` e `y` de 43 letras base64url estrictas (32 bytes, sin relleno ni espacios, última letra canónica), punto de la curva (aritmética entera: `y² ≡ x³ − 3x + b (mod p)` y coordenadas < p). `CanonicalJwk` con los cuatro miembros de RFC 7638 en orden; `Thumbprint` = SHA-256 de su UTF-8 (06 `PublicKeyThumbprint` b32). Los problemas no llevan valores de la llave. |
| Almacenamiento y ventana *offline* | `DeviceAttestation.cs` | `Fits`: StrongBox, TEE o Software en Android; Secure Enclave o Software en iOS. `Trusted`: el más débil entre lo declarado y lo probado, y Software sin prueba. `OfflineWindow`: la clave `Verification.offline_max_window_hours` (1 a 168) para una llave de hardware; 24 h (o menos, si la empresa eligió menos) para una de software. |
| Veredicto de atestación | `DeviceAttestation.cs` | `Combine`: `Failed` si una verificación falló, `Verified` si todas pasaron, `NotAvailable` si ninguna corrió (también sin verificaciones: nunca es éxito, D60), `Partial` en otro caso. |
| Decisión de la vinculación | `DeviceBinding.cs` | `Decide` en este orden: `replaceDeviceId` que no es un dispositivo activo del trabajador → `ReplacedDeviceNotActive`; quedar por encima del límite → `DeviceLimitReached`; sin OTP fresco → `ReauthenticationRequired`. Si vincula: el reemplazado, si es cambio (el trabajador tiene o tuvo otro) y si espera a RH. |
| Señales de un dispositivo vinculado | `DeviceBinding.cs` | `Signals` en el orden de 06 §3.6.1: `WeakKeyStorage` (Low) con llave de software, `DeviceIntegrityFailed` (Medium) con atestación `Failed`, `NewDevice` (Medium) en un cambio si la captura cae en las 24 h desde `BoundAt` o en el intervalo pendiente de RH `[BoundAt, HrDecidedAt)`, juzgado por el instante confiable de la captura y no por el estado al sincronizar; una captura anterior a `BoundAt` no es «dispositivo nuevo». Severidades de `RiskSignals.Of`. |
| Máquina de estados | `DeviceStatusMachine.cs` | `Active` → `Replaced` (`Replaced`) o `Revoked` (`Lost`, `AdminRevoked`, `Termination`); ambos terminales. `MayGive`: el trabajador da `Lost`; RH, `Lost` o `AdminRevoked`; el sistema, `Replaced` o `Termination`. `SelfRevoke`: no si no está activo ni si la app declaró pendientes. `AtCapture` sobre la vigencia `[BoundAt, RevokedAt)`: captura antes de la vinculación → `BeforeBinding` (clasificación aparte, sin decidir el resultado; pregunta 10); antes de la revocación → `RevokedAfterCapture` (se acepta con la señal); en el instante o después → `RevokedBeforeCapture` (intento). |
| Reto de un solo uso | `DeviceChallenge.cs` | `Lifetime` = 5 min; `CanRedeem` en este orden: de otro tenant, de otro usuario o inexistente → `NotIssuedToCaller`; ya canjeado → `AlreadyRedeemed`; fuera de `[IssuedAt, IssuedAt + 5 min)` → `Expired`. 11c contesta las tres con el mismo `ValidationFailed`. `NonceBytes` = 32. |

### Decisiones y `SUPUESTO:`

1. `SUPUESTO:` **la base64url de las coordenadas es estricta** (solo las 64 letras de RFC 4648 §5, sin relleno ni espacios, última letra canónica) y **un miembro repetido se rechaza**, lo guarde como lo guarde el *parser* de quien llama: una llave tiene un solo texto, como el sobre y su firma (07 §4.3). La BCL lanza `FormatException` ante bits sobrantes en la última letra en lugar de contestar `false`, así que se revisan antes.
2. `SUPUESTO:` **`PublicKeyJwk` guarda `CanonicalJwk`** (los cuatro miembros de RFC 7638), no el JWK recibido: un `kid` tolerado no se conserva, y dos vinculaciones de la misma llave guardan el mismo texto y la misma huella.
3. `SUPUESTO:` **06 nombra los cuatro veredictos sin definirlos**; `Combine` es la lectura que nunca convierte una verificación ausente en aprobada.
4. `SUPUESTO:` **un almacenamiento de hardware que la atestación no prueba cuenta como software** (24 h y `WeakKeyStorage`), y uno que no corresponde a la plataforma se rechaza (11c: `ValidationFailed`). Significa que no hay prueba de hardware, no que la llave esté en software. Mientras los validadores estén apagados, toda vinculación se trata como llave de software (pregunta 3). **En iOS, un App Attest válido no prueba `SecureEnclave`**: certifica la integridad de la app y su propia llave, no dónde vive la llave P-256 de los marcajes; 11c pasa «sin prueba» hasta que un ADR apruebe una prueba equivalente.
5. `SUPUESTO:` **la ventana de software nunca supera la de la empresa**: una llave sin hardware no recibe más confianza que una con él. Pasada la ventana, el marcaje se acepta «en revisión» y nunca se descarta (05 §6.6, D18).
6. `SUPUESTO:` **03 §12.3 no tiene clave para el límite de dispositivos ni para el modo de aprobación**; el núcleo los recibe como argumentos y los valores por defecto viven en `DeviceBindingPolicy` hasta que el catálogo de Organization los nombre: límite 1 (RF-VER-013) y aprobación de RH, la opción conservadora (pregunta 1).
7. `SUPUESTO:` **06 no tiene estado `Pending`, así que un cambio que espera a RH deja el dispositivo nuevo `Active`** (su llave tiene que existir para verificar los marcajes y no perder ninguno, D18) con la aprobación aparte (`RequiresHrApproval` y `HrDecidedAt`). Las capturas dentro del intervalo pendiente `[BoundAt, HrDecidedAt)` llevan `NewDevice`, más allá de las 24 h, para que queden «en revisión» como UX-006 se lo dice al trabajador. El intervalo se juzga por el instante confiable de la captura: una captura *offline* hecha mientras se esperaba conserva la señal aunque llegue después de la aprobación, y aprobar no la quita de los marcajes ya capturados. Un rechazo también cierra el intervalo (el dispositivo se revoca). Ambas ventanas son semiabiertas (pregunta 2).
8. `SUPUESTO:` **toda vinculación exige un OTP fresco, también la primera**: 05 §8.4 usa el SMS «solo para activar o cambiar de dispositivo» y la activación ya lo pide (pregunta 7). El cliente se entera del límite (`DeviceLimitReached`) antes de que se le pida el OTP, para mostrar primero la variante de UX-006.
9. `SUPUESTO:` **bajar el límite no revoca a nadie, pero una vinculación nueva debe dejar al trabajador dentro de él**; un trabajador por debajo del límite puede reemplazar un dispositivo propio. Cualquier dispositivo anterior, en cualquier estado, hace de la vinculación un cambio; solo la primera no lo es y no lleva `NewDevice` (pregunta 8).
10. `SUPUESTO:` **el veredicto del alta es un hecho del dispositivo, no un veredicto en caché de cada marcaje** (SEC-015 «sin caché» habla del veredicto de una solicitud): un dispositivo con atestación `Failed` agrega `DeviceIntegrityFailed` a cada marcaje. `Partial` y `NotAvailable` no agregan nada: un veredicto ausente no es evidencia de manipulación (D60) (pregunta 4).
11. `SUPUESTO:` **la desvinculación propia registra `Lost`**, el único motivo de 06 que corresponde al trabajador; RH da `Lost` (pérdida, robo) o `AdminRevoked`; el sistema da `Replaced` con una vinculación nueva y `Termination` al terminar la relación laboral (pregunta 5).
12. `SUPUESTO:` **la vigencia del vínculo es `[BoundAt, RevokedAt)`**: una captura en el instante exacto de la vinculación está dentro y una en el instante exacto de la revocación es posterior (la llave ya no valía). Un dispositivo reemplazado cuenta como revocado (07 §4.6 «revocado o reemplazado»). El motivo no cambia la respuesta (pregunta 6). Una captura anterior a la vinculación se clasifica aparte como `BeforeBinding`, sin señal nueva ni resultado decidido en el núcleo (pregunta 10).
13. `SUPUESTO:` **el reto vale desde su emisión hasta, sin incluir, los 5 min**; un instante anterior a la emisión también está fuera. Lleva 32 bytes aleatorios (256 bits; Key Attestation admite hasta 128 como `attestationChallenge`), que 11b y 11c sacan de un generador criptográfico.

### Preguntas abiertas

1. `PREGUNTA ABIERTA:` ¿cómo se llaman y qué valor por defecto tienen las claves del **límite de dispositivos activos** y del **modo de aprobación del cambio**? Propuesta: `Verification.max_active_devices` (1) y `Verification.device_change_approval` (`hr` por defecto, conservador; `automatic` como opción). Mientras tanto, el núcleo usa 1 y aprobación de RH.
2. `PREGUNTA ABIERTA:` ¿dónde guarda 06 que un cambio **espera la aprobación de RH**, si `NewDevice` sigue más allá de las 24 h mientras espera, y qué pasa si RH lo rechaza? Propuesta: columna `ApprovalPendingSinceUtc` (o una tabla append-only de aprobaciones) en lugar de un estado nuevo; el rechazo revoca el dispositivo nuevo con `AdminRevoked` y sus marcajes se quedan «en revisión», nunca se descartan.
3. `PREGUNTA ABIERTA:` ¿qué guarda la columna `KeyStorage`: lo declarado por la app o lo que el servidor confía? Propuesta: lo confiado (`Trusted`), con lo declarado en `AttestationDetailJson`. ¿Es aceptable que, sin cuentas, toda vinculación quede con la ventana de 24 h?
4. `PREGUNTA ABIERTA:` ¿el veredicto `Failed` del alta agrega `DeviceIntegrityFailed` a cada marcaje del dispositivo (como hace el núcleo), o solo el veredicto de cada solicitud (`X-Play-Integrity`, `X-App-Attest-Assertion`)? ¿`Partial` debe agregar alguna señal?
5. `PREGUNTA ABIERTA:` ¿06 necesita un motivo para la desvinculación voluntaria sin pérdida (por ejemplo, `SelfRevoked`), en lugar de `Lost`?
6. `PREGUNTA ABIERTA:` un teléfono **perdido o robado** podría fabricar capturas con fecha anterior a la revocación. 07 §4.6 excluye del drenado al kiosco `Compromised`, pero no dice nada del teléfono; ¿se aceptan sus capturas anteriores (como hoy, con `DeviceRevokedAfterCapture`, que de todos modos manda a revisión) o se tratan como el kiosco comprometido?
7. `PREGUNTA ABIERTA:` ¿cuánto tiempo vale el OTP como «fresco» para vincular (11c) y basta el de la activación para la primera vinculación?
8. `PREGUNTA ABIERTA:` ¿la primera vinculación, al activar la cuenta, lleva `NewDevice`? RF-VER-013 solo la menciona para el cambio; el núcleo no la agrega.
9. `PREGUNTA ABIERTA:` el `device_assertion` es un JWT ES256 (05 §8.2), cuya firma JWS es `r‖s` (RFC 7518 §3.4), mientras que el módulo nativo firma en DER (ADR-021 §1). ¿Convierte el cliente de DER a `r‖s`, o se define un formato propio? Lo necesita 11e.
10. `PREGUNTA ABIERTA:` una captura cuyo instante confiable es **anterior a `BoundAtUtc`**: la firma prueba que se poseía la llave, no que estuviera autorizada en esa fecha. ¿Qué se hace con ella? 06 §3.6.1 no tiene señal para eso y D35 prohíbe inventarla. El núcleo ya la clasifica como `BeforeBinding` y no le pone `NewDevice`; el resultado se decide en BLK-F1-013 (respuesta recomendada abajo).

### Respuestas técnicas recomendadas (26-dic-2026)

El comentario 8089060891 de #542, publicado desde la cuenta del dueño y firmado por un «asistente autorizado por Eduardo», da respuestas técnicas recomendadas a las nueve preguntas. Se registran como recomendaciones: las que cambian 03, 06 o 07 se formalizan en un PR de documentación. Aclara que no aprueba ADR-021 ni habilita atestación real.

**Lo que ya se aplicó en 11a:**

- **Pregunta 2, intervalo pendiente:** `BoundDeviceFacts` lleva `RequiresHrApproval` y `HrDecidedAt` en lugar de un booleano de estado actual, y `NewDevice` se decide por el instante de la captura (`SUPUESTO` 7). Con el booleano anterior, una captura *offline* hecha mientras se esperaba a RH, recibida después de la aprobación y pasadas las 24 h, perdía la señal y podía validarse sin revisión.
- **Pregunta 3, iOS:** un App Attest válido no prueba `SecureEnclave` para la llave de marcaje (`SUPUESTO` 4).
- **Pregunta 10, captura anterior a la vinculación** (comentario 8090110814, del mismo asistente): `AtCapture` recibe `BoundAt` y devuelve `BeforeBinding` para una captura anterior, distinta de `Active` y de `RevokedBeforeCapture`; las ventanas de `NewDevice` empiezan en `BoundAt` (`SUPUESTO` 12). Sin `RiskSignalCode` nuevo ni motivo persistido.

**Lo que espera otras partes o un PR de documentación:**

- **Pregunta 2 (11b, [docs]):** proyección de aprobación `NotRequired`, `Pending`, `Approved` o `Rejected` con pendiente desde, decidida en y actor, y transiciones inmutables y auditadas, en lugar de una columna que se borra. El rechazo revoca el dispositivo nuevo con `AdminRevoked` (motivo tipado del rechazo en la evidencia), retira sesiones y *tokens*, no reactiva el anterior y no toca marcajes ya capturados. API de decisión de RH/ADM con permiso, alcance, reautenticación e idempotencia. La respuesta 201 distingue el estado de la llave y el de la aprobación.
- **Pregunta 9 (11e):** JWS ES256 estándar. El adaptador JOSE del cliente convierte DER a `r‖s` fijo de 64 bytes; no hay formato propio y el servidor no acepta DER como JWS. Las firmas del sobre y de la cadena no cambian. El servidor fija ES256 y la llave registrada del dispositivo, tipo, audiencia del *refresh*, expiración corta y uso único ligado a la familia del *token*; no confía en un JWK del *assertion* (RFC 8725). Vectores cruzados Kotlin, Swift y .NET.
- **Pregunta 1 (11b/11c, [docs] 03 §12.3):** `Verification.max_active_devices` (entero, 1 por defecto, mínimo 1, máximo explícito del catálogo) y `Verification.device_change_approval` (`hr` por defecto, `automatic` como alternativa), resueltas en el servidor desde Organization con la versión de la política registrada.
- **Pregunta 3 (11b):** `KeyStorage` guarda la confianza efectiva de la llave concreta; lo declarado va como evidencia técnica minimizada.
- **Pregunta 4 (11c):** `DeviceIntegrityFailed` del alta se conserva como factor del dispositivo con origen tipado, separado de la evaluación fresca de cada solicitud, y la señal sale una sola vez por marcaje. `Partial` y `NotAvailable` no significan manipulación.
- **Pregunta 5 (11d, [docs] 06 y 07):** motivo nuevo `SelfRevoked` para la desvinculación voluntaria, distinto de `Lost`, agregado en expand/contract. **11d no expone la desvinculación propia hasta que 06 lo tenga**; mientras tanto el núcleo conserva `Lost` (`SUPUESTO` 11).
- **Pregunta 6:** se conserva RF-VER-013 CA2 tal como está en el núcleo; no se traslada la excepción `Compromised` del kiosco. Revocar quita sesión y *refresh* de inmediato. Añade la pregunta 10.
- **Pregunta 7 (11c):** privilegio de vinculación de un solo uso, emitido por el servidor, válido 5 min desde la verificación del OTP y ligado a tenant, usuario, sesión y reto. El `otpVerified` de `Decide` sale de ese privilegio, nunca del cliente. El OTP de la activación basta para la primera vinculación si sigue fresco.
- **Pregunta 8:** la primera vinculación no lleva `NewDevice`, como ya hace el núcleo; un cambio se determina con el historial persistido, no con la lista filtrada.
- **Pregunta 10 (BLK-F1-013, [docs] 06 ENT-PunchAttempt, RN-144 y 07):** si una observación del servidor o un límite verificable (por ejemplo, `ServerReceivedAt < BoundAtUtc`) prueba que la captura no podía estar dentro de la vigencia y el sobre es auténtico y atribuible, `PunchAttempt` encadenado con un motivo nuevo propuesto, `DeviceNotBoundAtCapture` (no `DeviceRevokedBeforeCapture` ni `DeviceNotBound`), y nunca un `Punch`. Si **solo** la estimación (`AnchoredEstimate` o `UnanchoredEstimate`, RN-007) cae antes del alta y la recepción es posterior, el reclamo se conserva (D18): verificación `Indeterminate`, estado `UnderReview` sin importar el umbral, categoría existente `DeviceNotVerified` o `TimeNotVerified`, sin ajustar la hora a `BoundAtUtc` ni validarla. Sin firma válida o identidad verificable, sigue `RejectedSubmission`. Un *replay* idéntico conserva el resultado original. El código nuevo no se emite a clientes que aún no lo interpreten (N-1).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 05 §6.1, SEC-012, 06 `PublicKeyJwk`/`PublicKeyThumbprint`, ADR-021 §1 (propuesto), RFC 7638 | `DevicePublicKey` | `DevicePublicKeyTests` (28) |
| 05 §6.1, §6.6, 08 RR-12, D25, D60, SEC-015, 06 `KeyStorage`/`Platform`/`AttestationResult` | `DeviceAttestation` | `DeviceAttestationTests` (38) |
| RF-VER-013, SEC-022, 07 API-Devices (`DeviceLimitReached`, `replaceDeviceId`), 06 §3.6.1 (`WeakKeyStorage`, `DeviceIntegrityFailed`, `NewDevice`), UX-006, ADR-005 (Propuesto) | `DeviceBinding` | `DeviceBindingTests` (20) |
| 06 ENT-EmployeeDevice (`Status`, `RevokedReason`, `PendingQueueCount`, `RevokedAtUtc`), RF-MAR-006 CA3, RF-VER-013 CA2, SEC-018, 05 §7.1 paso 1 | `DeviceStatusMachine` | `DeviceStatusMachineTests` (23) |
| 07 API-Devices (`POST /devices/challenges`), SEC-015, 05 §6.1, ADR-021 §11 | `DeviceChallenges` | `DeviceChallengesTests` (4) |

ADR-008, SEC-026 y 05 §8.2 (*refresh* ligado) se trazan en 11e; esta parte no los toca. Ninguna prueba lleva el nombre de un CA ni un `[Trait("TST", …)]`: RF-VER-013, los SEC y TST-065 se acreditan de punta a punta en 11h.

### Pruebas

- `Jornada.Modules.TimeTracking.Tests`: 5 clases nuevas en `Devices/` con 113 casos, todos verdes (`DevicePublicKeyTests` 28, `DeviceAttestationTests` 38, `DeviceBindingTests` 20, `DeviceStatusMachineTests` 23, `DeviceChallengesTests` 4); el proyecto completo, 652 (539 antes).
- Llaves: la del ejemplo de 07 (RFC 7517 A.1) y el generador de P-256, con huellas calculadas aparte con `hashlib` de Python; el orden de los miembros y los metadatos tolerados no cambian ni el texto guardado ni la huella; 24 JWK malos (cada problema y el orden entre ellos: `d` gana sobre `kty`), entre ellos una última letra no canónica, un punto fuera de la curva, una coordenada igual al primo del campo y el punto en el infinito; una llave fresca de la plataforma se lee y verifica su propia firma DER.
- Bordes de tiempo: `NewDevice` en el último milisegundo antes de las 24 h y en las 24 h, en el último milisegundo del intervalo pendiente de RH y en el instante de la decisión, y una captura del intervalo pendiente que llega después de la aprobación; la captura un milisegundo antes de la vinculación, en el instante de la vinculación, un milisegundo antes de la revocación, en el instante y después, en los tres estados; el reto en su emisión, en el último milisegundo, a los 5 min y antes de emitirse.
- `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42, verdes (`System.Text.Json` y `System.Security.Cryptography` no están prohibidos en `Domain`, 05 §3.4 regla 2).

### Mutaciones manuales

Doce, cada una aplicada sola, compilada, probada contra el proyecto completo y revertida:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | Se deja pasar un JWK con `d` | `DevicePublicKey.TryRead` | 2 |
| 2 | Todo punto está en la curva | `DevicePublicKey.IsOnCurve` | 3 |
| 3 | Se acepta una última letra no canónica | `DevicePublicKey.Coordinate` | 1 |
| 4 | La captura en el instante de la revocación se acepta (`<` → `<=`) | `DeviceStatusMachine.AtCapture` | 2 |
| 5 | `NewDevice` en el instante de las 24 h (`<` → `<=`) | `DeviceBinding.Signals` | 1 |
| 6 | Se confía en lo declarado aunque la prueba diga menos | `DeviceAttestation.Trusted` | 2 |
| 7 | El reto vale en el instante de los 5 min (`>=` → `>`) | `DeviceChallenges.CanRedeem` | 1 |
| 8 | El límite solo se revisa sin `replaceDeviceId` | `DeviceBinding.Decide` | 1 |
| 9 | Quitar `checks.Count == 0` de `Combine` | `DeviceAttestation.Combine` | 0 |
| 10 | El intervalo pendiente se juzga por el estado actual (`HrDecidedAt is null`) y no por el instante de la captura | `DeviceBinding.Signals` | 1 |
| 11 | Sin el corte en `BoundAt`: una captura anterior a la vinculación lleva `NewDevice` | `DeviceBinding.Signals` | 1 |
| 12 | Sin `BeforeBinding`: una captura anterior a la vinculación sale `Active` o `RevokedAfterCapture` | `DeviceStatusMachine.AtCapture` | 3 |

La novena sobrevivió porque la condición era redundante (`All` sobre nada es verdadero): se quitó y quedó un comentario.

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode` y `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.TimeTracking.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 652, 241 y 42 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 10 archivos `.cs` nuevos: sin cambios.
- `python3 tools/check_banned_packages.py`, `check_rf_tests.py` y `check_sec_tests.py`: OK. `check_conventional_commits.py`: ver el cuerpo del PR.
- Sin pruebas de integración ni migración: la parte no toca SQL. `openapi/v1.json` sin cambios (no hay *endpoints*). Sin paquetes nuevos.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **03 §12.3:** las dos claves de la política de dispositivos (pregunta 1).
- **06 ENT-EmployeeDevice:** cómo se guarda la aprobación pendiente de RH (pregunta 2), qué guarda `KeyStorage` (pregunta 3) y, si se decide, un motivo para la desvinculación voluntaria (pregunta 5).
- **06 §3 (entidad nueva):** el reto de vinculación (`time.DeviceChallenge`: `Id`, `TenantId`, `UserId`, `Nonce` b32, `IssuedAtUtc`, `RedeemedAtUtc`, retención corta), que 07 API-Devices usa y 06 no describe.
- **07 §4.6 y 05 §7.4:** el trato de las capturas de un teléfono perdido o robado (pregunta 6).
- **05 §8.2 y 07 §2:** el formato de la firma del `device_assertion` (pregunta 9).
- **06 §3.6.1 y SEC-015:** si el veredicto del alta se repite en cada marcaje y si `Partial` lleva señal (pregunta 4), y qué se hace con una captura anterior a `BoundAtUtc` (pregunta 10: motivo `DeviceNotBoundAtCapture` en 06 ENT-PunchAttempt, RN-144 y 07, según la respuesta recomendada).
- **06 ENT-EmployeeDevice y 07 API-Devices:** el motivo `SelfRevoked` (pregunta 5) y la proyección de aprobación del cambio con su API de decisión (pregunta 2), según las respuestas técnicas recomendadas.

### Rollback

Revertir el PR: son archivos nuevos que nada usa todavía (código en `Domain/Devices`, pruebas en `Devices/` y esta nota), sin esquema, *endpoints* ni configuración.

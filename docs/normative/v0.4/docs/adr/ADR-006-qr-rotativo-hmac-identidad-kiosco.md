# ADR-006 — QR rotativo HMAC estilo TOTP e identidad de kiosco con `private_key_jwt`

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D8 (kiosco/QR) · `mechanism`: **propuesto** (QR rotativo HMAC e identidad de kiosco) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- D8 incluye el método "kiosco / QR rotativo" en oficina. RF-VER-004 lo describe como un QR con código HMAC estilo TOTP que rota cada 30 s, y pide que funcione offline tanto en el kiosco como en la app.
- La identidad del kiosco es de dispositivo y no de persona (README §1.4). Debe poder revocarse al instante y no puede leer historiales (08 §4.7, SEC-018).
- Amenazas: QR fotografiado y compartido (F10), kiosco robado o falso (F11), PIN compartido (F02).

## Decisión

1. **QR:** `JQR1.{kioskShort}.{window}.{base32(trunc128(HMAC-SHA256(K_kiosk, "JQR1|tenantShort|kioskShort|window")))}`, con `window = floor(trustedUnixTime / step)` y un step de 30 s (configurable entre 15 y 120). El contenido es corto (~50 caracteres) y el QR resulta fácil de leer.
2. **Secreto `K_kiosk`** de 256 bits, generado por el servidor al emparejar. Se entrega una vez y se guarda en el Keystore o Keychain del kiosco; en el servidor se guarda cifrado con la DEK del tenant. Se rota a demanda y cada 90 días, y se revoca de inmediato.
3. **Hora del kiosco:** su hora confiable se obtiene con el mismo método monotónico de ADR-005, de modo que el kiosco funciona offline.
4. **Validación en el servidor:** MAC válido, kiosco activo a la hora confiable, trabajador habilitado en el centro y `|Δwindow| ≤ 1`. Señales: `QrTokenExpired`, `QrTokenReplayed` (alias `QrReuse`; catálogo canónico de 06 §3.6.1, D35) (mismo código desde dispositivos lejanos o fuera de la geocerca del centro). Un MAC inválido produce `Reject`.
5. **Variante:** el kiosco escanea un QR dinámico de la app del trabajador, firmado con la llave del dispositivo (`JEQ1…`).
6. **Identidad del kiosco:**
   - Se empareja con un código de un solo uso de 10 min.
   - Genera su par P-256 en hardware y lo registra con atestación.
   - Se crea un cliente OpenIddict `kiosk:{id}` con esa JWKS.
   - Obtiene tokens por `client_credentials` con **`private_key_jwt`** (RFC 7523), con alcance `kiosk:punch kiosk:qr` limitado a su centro y vida de 10 min.
   - Cada marcaje verifica el estado del kiosco (caché de 30 s).
   - Envía un latido cada 60 s y genera una alerta a los 15 min sin latido.
7. **Identificación del trabajador en el kiosco:** PIN (verificación offline con PBKDF2 más una re-verificación en el servidor con el PIN cifrado con RSA-OAEP hacia la plataforma) o credencial QR impresa firmada, con lista de revocación en caché.
8. Los marcajes capturados antes de una revocación se aceptan con la señal `KioskRevokedAfterCapture`. Tras revocar, el cliente OpenIddict pierde `kiosk:punch`/`kiosk:qr` y conserva 7 días solo `kiosk:drain` para vaciar su cola (capturas anteriores a la revocación); si el motivo es `Compromised`, el cliente se deshabilita sin `kiosk:drain` (05 §7.4, 07 §4.6).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| QR firmado con ECDSA por el kiosco (sin secreto compartido) | QR más grande (firma de 64 bytes) y más lento de leer en filas de entrada. Si se compromete la base, el atacante ya tiene acceso a datos de mayor valor. Queda como mejora si se mide la necesidad |
| QR firmado por el servidor (requiere conexión) | No funciona offline |
| Secreto de cliente compartido para el kiosco | Extraíble del dispositivo y no ligado al hardware |
| mTLS para kioscos | Más seguro, pero exige configuración en Application Gateway y en el SDK móvil; OpenIddict recomienda `private_key_jwt` por su simplicidad |

## Consecuencias

- **Positivas:** funciona offline en ambos extremos; la revocación es inmediata; no hay secretos en el bundle; un solo modelo de identidad de dispositivo sirve para la app y el kiosco.
- **Negativas:** el servidor guarda el secreto HMAC (cifrado). El reloj del kiosco debe mantenerse confiable. El PIN de 4 a 6 dígitos es débil por diseño, por lo que el PIN solo vale en ese kiosco y se recomienda combinarlo con selfie-evidencia (F02).

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

D8; RF-VER-004, RF-VER-005, RF-MAR-015, RF-ADM-016; SEC-017, SEC-018, SEC-019; 08 §6 (F02, F10, F11); 05 §7.3–7.4.

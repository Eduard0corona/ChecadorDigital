# BLK-F1-009 — Importación CSV, invitación y activación

> **Estado (5-dic-2026):** en curso. La parte 9a es este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-008. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-008.
>
> El bloque (10 BLK-F1-009) busca "dar de alta la plantilla de un piloto en minutos y activar trabajadores con o sin correo": RF-ADM-006, RF-ADM-007 y RF-ADM-008 con el flujo de 05 §8.4, sobre la organización de BLK-F1-002, la identidad de BLK-F0-006 y la app de BLK-F0-011. Se entrega en partes, cada una en su PR:
>
> 1. **9a** (este PR; §1): el esquema de la invitación y del código de activación, el generador y la normalización del código, y su HMAC con la pimienta de la plataforma.
> 2. **9b**: la API de invitaciones de RH (`Jornada.Api`): invitar, reenviar con un código nuevo, cancelar y listar con su estado; registra la pimienta en el *host* con validación que falla cerrada.
> 3. **9c**: el PDF por lote con el código y su QR (QuestPDF, SUPUESTO A-07), para los trabajadores sin correo ni teléfono.
> 4. **9d**: el canje en `Jornada.Identity`: las páginas de activación, la validación del código, el OTP (5 min, ≤ 5 intentos, SEC-027), la creación de la cuenta y la membresía, y `MembershipActivatedV1` para que la invitación pase a `Activated`.
> 5. **9e**: la invitación por correo con ACS (contenido mínimo, D22 y D26).
> 6. **9f** y **9g**: la importación CSV (`org.ImportJob`, RF-ADM-007): subir, validar por fila, reporte de errores e importación parcial o todo-o-nada; la prueba de 6,500 filas sintéticas.
> 7. **9h** y **9i**: la web: UX-079 (importar) y, en UX-077, invitar, reenviar y el estado de cada trabajador.
> 8. **9j**: la app: UX-001 (activar con el código o su QR) y el flujo de Maestro "activar con código QR".
> 9. **9k**: el SMS por `ISmsSender` detrás de bandera. Espera al proveedor (05 Q-02).

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Un trabajador solo de kiosco no recibe invitación ni cuenta** (05 §8.4, RF-ADM-006 CA1): sin correo ni teléfono, RH le entrega constancias en papel o PDF. Se puede invitar por código impreso a quien tenga teléfono pero no correo.
- **La pimienta** (`Activation:CodePepper`, base64 de 32 bytes o más) es la misma para `Jornada.Api`, que emite los códigos, y `Jornada.Identity`, que los canjea. Llega de Key Vault como la llave de seudonimización (guía del dueño §7). En Development y Test es aleatoria por arranque, y las E2E le pasan la misma a los dos *hosts*. Cambiarla invalida los códigos abiertos: RH los reenvía.
- **La API nunca lee el hash ni los intentos** (06 ENT-ActivationCode: "lo inserta `jornada_api`, lo canjea `jornada_identity`"). Emitir un código es insertarlo; reemplazarlo o cancelar la invitación es revocar los abiertos del trabajador.

## 1. El esquema y el código de activación (parte 9a)

- **`identity.ActivationCode`** (06 ENT-ActivationCode), en `JornadaIdentityDbContext`: el hash de 32 bytes (UQ), el canal, el vencimiento, el canje o la revocación y los intentos. Sin valores generados por la base, así que el `INSERT` de EF no lee nada de vuelta. CHECKs: el canal de su dominio (binario, sensible a mayúsculas), intentos ≥ 0 y nunca canjeado y revocado a la vez. IX `(TenantId, EmployeeId)` para revocar los abiertos de un trabajador.
- **Permisos** (`db/security/050_identity.sql`): `jornada_app_role` puede `INSERT`, `UPDATE (RevokedAtUtc)` y `SELECT` de `Id`, `TenantId`, `EmployeeId`, `RedeemedAtUtc` y `RevokedAtUtc`; nunca de `CodeHash`, `Attempts`, `Channel` ni `ExpiresAtUtc`. `jornada_identity_role` tiene todo el esquema, como antes. Fuera de RLS: `identity` es un esquema exento y la tabla está en la lista cerrada de 06 §4.2.
- **`org.Invitation`** (06 ENT-Invitation), en `OrganizationDbContext`, bajo RLS y clase `Mutable`: el canal, el código (`ActivationCodeId`, sin FK porque vive en otro esquema), el estado, el envío, el vencimiento, la activación y los recordatorios. CHECKs: canal y estado de sus enumeraciones (generados con `Enum.GetNames`), el vencimiento después del envío, `ActivatedAtUtc` solo y siempre en `Activated`, recordatorios ≥ 0. FK al trabajador. IX `(TenantId, Status, ExpiresAtUtc)` de 06; UQ filtrado de una invitación `Sent` por trabajador; UQ de un código por invitación.
- **`ActivationCodes`** (`Jornada.Infrastructure.Identity.Activation`): el generador (8 símbolos del base32 de Crockford con `RandomNumberGenerator`), la normalización de lo que la persona teclea (sin espacios ni guiones, en mayúsculas, O → 0 e I/L → 1; cualquier otro símbolo lo rechaza), la forma impresa `XXXX-XXXX` y la normalización del número de empleado con la regla de Organización (`^[A-Z0-9][A-Z0-9_./-]{0,31}$`).
- **`ActivationCodeHasher`**: `HMAC-SHA256(pimienta, "jornada-activation-code/v1\n" + código + "\n" + número)`, con vectores dorados calculados fuera de .NET. Solo acepta un código canónico y un número ya normalizado, y guarda su propia copia de la pimienta.
- **E2E** (MINOR 4811918493 de Eduard0corona/ChecadorDigital#192): la siembra registra al trabajador con el número de `E2E_EMPLOYEE_NUMBER`, nuevo en cada corrida, y la prueba del administrador lo busca y lo elige por ese número. Antes elegía el primer "Persona E2E", que en una base local reutilizada podía ser el de otra corrida.

### Decisiones y `SUPUESTO:` (parte 9a)

- `SUPUESTO:` el alfabeto es el base32 de Crockford (sin I, L, O ni U). 05 §8.4 dice "base32" sin más; este evita los símbolos que se confunden al leer un papel, y la normalización acepta O, I y L como 0 y 1. 8 símbolos son 40 bits.
- `SUPUESTO:` el HMAC cubre el código **y** el número de empleado. 06 dice "HMAC del código con pimienta de plataforma" y 05 §8.4 dice "8 caracteres base32 + número de empleado". Así el código no sirve sin el número, la búsqueda sigue siendo por el hash solo (UQ) y Identity nunca necesita el número en claro: lo recibe de la persona y lo pasa por el HMAC. El prefijo de dominio versiona el mensaje.
- `SUPUESTO:` `SELECT` de las columnas del `WHERE` para `jornada_app_role`. 06 dice "`INSERT` + `UPDATE (RevokedAtUtc)`", pero SQL Server exige `SELECT` de las columnas que filtra un `UPDATE` y la API revoca por `Id` o por `(TenantId, EmployeeId)` y los abiertos. Se concede solo de esas cinco columnas, ninguna con el hash.
- `SUPUESTO:` el IX `(TenantId, EmployeeId)` de `identity.ActivationCode` no está en 06; sirve a la revocación de los códigos abiertos de un trabajador.
- `SUPUESTO:` una sola invitación `Sent` por trabajador (UQ filtrado) y un código por invitación (UQ). 06 no lo dice; reenviar reemplaza el código de la invitación abierta, cuenta un recordatorio (RF-ADM-008 CA2) y revoca el anterior. Las cerradas son el historial.
- `SUPUESTO:` la tabla `identity.ActivationCode` tiene `Channel` (06 lo lista) aunque la invitación también lo tenga: Identity decide con él si envía OTP sin leer `org`.
- La retención R-OPS (30 días tras vencer) llega con el canje (9d), cuando haya filas reales que purgar.

### Tensiones abiertas

- **El teléfono del OTP (9d).** 05 §8.4 paso 2: "si hay teléfono, envía OTP por SMS". El teléfono del trabajador está cifrado en `org.Employee` (06 §6), y `Jornada.Identity` no lee el esquema `org`. Opciones: (a) la API copia el teléfono a la cuenta al emitir el código (deja un dato personal en `identity` antes de activar); (b) Identity pide el teléfono a la persona y la API lo compara (otra llamada entre *hosts*); (c) el OTP solo cuando la cuenta ya tiene teléfono. Se decide en 9d; mientras, el SMS queda detrás de bandera (05 Q-02).

### Trazabilidad (parte 9a)

- RF-ADM-008: `ActivationCodesTests` (generador, normalización, forma impresa, número de empleado, HMAC con vectores dorados); `ActivationCodeSchemaTests` y `InvitationSchemaTests` (CHECKs, UQ y FK).
- SEC-004 (permisos mínimos por *host*): `ActivationCodeSchemaTests.SEC_004_…` (la API inserta y revoca sin leer el hash; el *worker* tampoco; Identity lee, cuenta intentos y canjea).
- SEC-002 (aislamiento): `InvitationSchemaTests.SEC_002_…` (otro tenant no ve ni escribe invitaciones); `TestDatabase` clasifica `org.Invitation` como `Mutable`.
- 06 §4.2 (lista cerrada de exentas): `IdentitySchemaTests`.

### Cambios a docs propuestos (parte 9a)

- 06 ENT-ActivationCode: "HMAC del código **y el número de empleado** con pimienta de plataforma"; `SELECT` de `Id`, `TenantId`, `EmployeeId`, `RedeemedAtUtc` y `RevokedAtUtc` para `jornada_api`; IX `(TenantId, EmployeeId)`.
- 06 ENT-Invitation: UQ filtrado de una invitación `Sent` por trabajador y UQ `(TenantId, ActivationCodeId)`.
- 05 §8.4: el alfabeto (base32 de Crockford) y la normalización de O, I y L.

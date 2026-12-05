# BLK-F1-009 — Importación CSV, invitación y activación

> **Estado (5-dic-2026):** en curso. La parte 9a está en `main` (Eduard0corona/ChecadorDigital#193); la parte 9b es este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-008. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-008.
>
> El bloque (10 BLK-F1-009) busca "dar de alta la plantilla de un piloto en minutos y activar trabajadores con o sin correo": RF-ADM-006, RF-ADM-007 y RF-ADM-008 con el flujo de 05 §8.4, sobre la organización de BLK-F1-002, la identidad de BLK-F0-006 y la app de BLK-F0-011. Se entrega en partes, cada una en su PR:
>
> 1. **9a** (§1): el esquema de la invitación y del código de activación, el generador y la normalización del código, y su HMAC con la pimienta de la plataforma.
> 2. **9b** (este PR; §2): la emisión de códigos en `Jornada.Api` (la pimienta validada al arrancar, falla cerrada), imprimir los códigos de un lote de trabajadores (`POST /invitations/print`) y el seguimiento (`GET /invitations`).
> 3. **9c**: las hojas en PDF por lote con el código y su QR, a partir de la respuesta de 9b. Si se generan en el servidor (QuestPDF, condición SUPUESTO A-07, más una librería de QR) o en la web al imprimir se decide con la pantalla de invitaciones (9i).
> 4. **9d**: el canje en `Jornada.Identity`: las páginas de activación, la validación del código, el OTP (5 min, ≤ 5 intentos, SEC-027), la creación de la cuenta y la membresía, y `MembershipActivatedV1` para que la invitación pase a `Activated`.
> 5. **9e**: la invitación por correo con ACS (contenido mínimo, D22 y D26): `POST /employees/{employeeId}/invitations` con `Idempotency-Key` y `POST /invitations/resend`; el *worker* genera el código al enviar, así que nunca queda en claro en una respuesta guardada.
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

- **El contacto del trabajador en el canje (9d).** 05 §8.4 paso 2: "si hay teléfono, envía OTP por SMS", y para entrar después con contraseña la cuenta necesita un identificador (correo o celular). Ambos viven en `org.Employee` (datos personales, en claro bajo RLS; 06 ENT-Employee), y `Jornada.Identity` no lee `org`. 05 §4.4 le da a Identity "`SELECT` sobre vistas mínimas de `org` vía procedimiento". Opciones: (a) la API copia el contacto a `identity` al emitir el código (deja un dato personal ahí antes de activar); (b) un procedimiento que Identity ejecuta y que solo responde por el trabajador de un código abierto; (c) la persona teclea su correo o celular y se confirma con un código. Se decide en 9d con un ADR; mientras, el SMS queda detrás de bandera (05 Q-02). *(Corrige la versión de 9a, que decía que el teléfono está cifrado: 06 lo marca como dato personal, no cifrado.)*

### Trazabilidad (parte 9a)

- RF-ADM-008: `ActivationCodesTests` (generador, normalización, forma impresa, número de empleado, HMAC con vectores dorados); `ActivationCodeSchemaTests` y `InvitationSchemaTests` (CHECKs, UQ y FK).
- SEC-004 (permisos mínimos por *host*): `ActivationCodeSchemaTests.SEC_004_…` (la API inserta y revoca sin leer el hash; el *worker* tampoco; Identity lee, cuenta intentos y canjea).
- SEC-002 (aislamiento): `InvitationSchemaTests.SEC_002_…` (otro tenant no ve ni escribe invitaciones); `TestDatabase` clasifica `org.Invitation` como `Mutable`.
- 06 §4.2 (lista cerrada de exentas): `IdentitySchemaTests`.

### Cambios a docs propuestos (parte 9a)

- 06 ENT-ActivationCode: "HMAC del código **y el número de empleado** con pimienta de plataforma"; `SELECT` de `Id`, `TenantId`, `EmployeeId`, `RedeemedAtUtc` y `RevokedAtUtc` para `jornada_api`; IX `(TenantId, EmployeeId)`.
- 06 ENT-Invitation: UQ filtrado de una invitación `Sent` por trabajador y UQ `(TenantId, ActivationCodeId)`.
- 05 §8.4: el alfabeto (base32 de Crockford) y la normalización de O, I y L.

## 2. Imprimir los códigos y seguir las invitaciones (parte 9b)

- **Emisión** (`Jornada.Infrastructure.Identity.Activation`): `IActivationCodeIssuer` revoca los códigos abiertos del trabajador e inserta uno nuevo de 7 días **dentro de la transacción del comando** (`ActivationCodeDbContext` se enlista en `UnitOfWorkConnection`, como los contextos de los módulos): la invitación y su código se confirman juntos o ninguno. Fuera de un comando, sin tenant o con una hora que no sea UTC, falla. El código en claro existe solo en el resultado; `IssuedActivationCode.ToString()` lo omite.
- **El mapeo de `identity.ActivationCode`** pasa a `ActivationCodeMapping`, compartido por `JornadaIdentityDbContext` (migraciones e Identity) y `ActivationCodeDbContext` (la API), así que los dos lo ven igual.
- **La pimienta en el *host*** (`AddActivationCodeIssuing`, solo en `Jornada.Api`): `Activation:CodePepper` se valida al arrancar (presente, base64, ≥ 32 bytes; los mensajes nunca repiten el valor). En Development, `Test` y `Testing` se genera en memoria si falta, como la llave de seudonimización; en cualquier otro ambiente el *host* no arranca. El *worker* registra `NoActivationCodeIssuer`, que falla: no emite códigos.
- **`POST /invitations/print`** (RF-ADM-008, 05 §8.4 "código de activación impreso/QR"; `Organization.Manage`): de 1 a 100 trabajadores, todo o nada. Bloquea a cada trabajador en orden (06 §1.4), exige que exista (404) y que esté en el alcance de quien imprime (403); ninguno solo de kiosco (422 `EmployeeKioskOnly`), dado de baja ni con la cuenta ya activada (409); el problema identifica al trabajador que detuvo el lote por su id (`employeeId`). Para cada uno emite un código (`Printed`) y la invitación abierta lo sigue (un recordatorio más) o se abre una. Responde, en el orden pedido, la hoja de cada trabajador: nombre, número, el código impreso `XXXX-XXXX`, el contenido del QR `JACT1:{código}:{número}` y el vencimiento; con `Cache-Control: no-store`. La auditoría registra `InvitationSent` por invitación, sin código ni hash.
- **`GET /invitations`** (RF-ADM-008 CA2, 07): las invitaciones de los trabajadores del alcance, la más antigua primero (las que hay que recordar), con su nombre, canal, estado, envío, vencimiento, activación y recordatorios; nunca el código. Filtros `status` y `olderThanDays` (0 a 366), páginas por cursor ligado a los filtros (07 §1.5).
- **Pruebas:** `StructureEndpointsTests.Invitations` (integración con la API, Identity y SQL reales) y `ProductionHostTests` (sin pimienta, el *host* de producción no arranca).

### Decisiones y `SUPUESTO:` (parte 9b)

- `SUPUESTO:` imprimir es `POST /invitations/print`, **sin `Idempotency-Key`**, en lugar del `POST /employees/{employeeId}/invitations` con `K` de 07. El almacén de llaves guarda la respuesta 24 h (07 §1.4) y aquí la respuesta son los códigos en claro: guardarla rompería "el código nunca se guarda en claro" (06 ENT-ActivationCode). Repetir la impresión emite códigos nuevos y los del primer lote dejan de servir; el trabajador sigue con una sola invitación abierta. El *middleware* de idempotencia ignora la llave en esta ruta porque no la declara.
- `SUPUESTO:` el QR lleva `JACT1:{código canónico}:{número de empleado}` (versión 1, como `JQR1` del QR del kiosco): lo que la app necesita para llenar los dos campos y nada más; sin tenant, porque el hash lo encuentra.
- `SUPUESTO:` imprimir otra vez cuenta como recordatorio de la misma invitación (RF-ADM-008 CA2 "recordatorio") y reemplaza su canal y su código.
- `SUPUESTO:` un lote es todo o nada y de hasta 100 trabajadores: un error en uno detiene el lote, y RH lo corrige antes de imprimir hojas que no sirven. El PDF de 9c pagina sobre esta respuesta.
- `SUPUESTO:` se puede imprimir el código de quien tiene correo o teléfono (Decisiones del bloque); solo se excluye a quien marca solo en kiosco, porque no tiene cuenta que activar.
- Los mensajes de error nunca nombran al trabajador (un `Error` no lleva datos personales: puede llegar a un registro). El problema lo identifica por su id en la extensión `employeeId`, para que RH sepa cuál corregir.

### Trazabilidad (parte 9b)

- RF-ADM-008 (imprimir; un código abierto por trabajador; HMAC; 7 días; recordatorio; auditoría): `StructureEndpointsTests.RF_ADM_008_human_resources_print_a_code_of_7_days_per_worker_and_printing_again_revokes_the_one_before`.
- RF-ADM-008 y RF-ADM-006 CA1 (kiosco, baja, ya activada, todo o nada, forma): `StructureEndpointsTests.RF_ADM_008_a_worker_of_the_kiosk_only_terminated_or_already_active_gets_no_code_and_then_nobody_does`.
- RF-ADM-008 CA2 (filtros y páginas): `StructureEndpointsTests.RF_ADM_008_CA2_the_follow_up_filters_by_state_and_by_the_days_without_activating_and_pages`.
- SEC-029 (matriz y alcance): `StructureEndpointsTests.RF_ADM_008_SEC_029_printing_and_the_follow_up_need_Organization_Manage_and_stay_in_the_scope_of_the_caller`; el generador TST-050 cubre las dos rutas nuevas.
- Pimienta que falla cerrada: `ProductionHostTests.Without_a_pepper_of_the_activation_codes_the_Production_host_refuses_to_start`.

### Cambios a docs propuestos (parte 9b)

- 07 (tabla de Organización): `POST /invitations/print` sin `K` para el código impreso/QR (la respuesta lleva los códigos en claro), y `POST /employees/{employeeId}/invitations` con `K` para correo y SMS, cuya respuesta (202) no lleva código.
- 05 §8.4: el contenido del QR de activación (`JACT1:{código}:{número}`).

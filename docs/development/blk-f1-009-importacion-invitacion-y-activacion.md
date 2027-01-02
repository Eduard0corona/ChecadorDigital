# BLK-F1-009 — Importación CSV, invitación y activación

> **Estado (25-dic-2026):** en curso. Las partes 9a, 9b, 9d-1, 9d-2, 9d-3, 9d-4, 9c, 9f-1, 9j-1, 9j-2, 9i-1, 9i-2, 9e, 9e-2 y 9e-3 están en `main` (Eduard0corona/ChecadorDigital#193, Eduard0corona/ChecadorDigital#194, Eduard0corona/ChecadorDigital#195, Eduard0corona/ChecadorDigital#196, Eduard0corona/ChecadorDigital#197, Eduard0corona/ChecadorDigital#198, Eduard0corona/ChecadorDigital#199, Eduard0corona/ChecadorDigital#201, Eduard0corona/ChecadorDigital#202, Eduard0corona/ChecadorDigital#203, Eduard0corona/ChecadorDigital#204, Eduard0corona/ChecadorDigital#205, Eduard0corona/ChecadorDigital#445, con su corrección Eduard0corona/ChecadorDigital#448, Eduard0corona/ChecadorDigital#467 y la corrección 9e-3) y las partes 9f-2a (§15: el esquema de la importación, la subida del archivo por la API y `GET /imports/{id}`, Eduard0corona/ChecadorDigital#533) y 9f-2b-1 (§16: la validación asíncrona con el turno por tenant, los errores por fila, el encolado por el *outbox* y Hangfire, y el MINOR 5055889464 de #533; Eduard0corona/ChecadorDigital#535). La parte 9f-2b-2 (§17: `FailureCode` según la resolución del dueño 8073872451, `GET /imports/{id}/errors` y los MINOR pendientes de #535) es este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-008. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-008.
>
> El bloque (10 BLK-F1-009) busca "dar de alta la plantilla de un piloto en minutos y activar trabajadores con o sin correo": RF-ADM-006, RF-ADM-007 y RF-ADM-008 con el flujo de 05 §8.4, sobre la organización de BLK-F1-002, la identidad de BLK-F0-006 y la app de BLK-F0-011. Se entrega en partes, cada una en su PR:
>
> 1. **9a** (§1): el esquema de la invitación y del código de activación, el generador y la normalización del código, y su HMAC con la pimienta de la plataforma.
> 2. **9b** (§2): la emisión de códigos en `Jornada.Api` (la pimienta validada al arrancar, falla cerrada), imprimir los códigos de un lote de trabajadores (`POST /invitations/print`) y el seguimiento (`GET /invitations`).
> 3. **9c** (§7): las hojas por lote con el código y su QR, a partir de la respuesta de 9b. Las arma la web y las imprime el navegador, que también las guarda en PDF.
> 4. **9d**: el canje en `Jornada.Identity`, con el diseño de ADR-IMP-005, en tres partes:
   - **9d-1** (§3): el contacto del trabajador por procedimiento, el boleto de activación y las rutas `POST /api/activation/start` y `POST /api/activation/verify-otp` (OTP de 5 min, ≤ 5 intentos, SEC-027).
   - **9d-2** (§4): el MFA por rol. Antes toda cuenta exigía TOTP (`EveryAccountRequiresMfa`); una cuenta solo de trabajador entra con su contraseña o con código (05 §8.4 paso 3), y el MFA queda para los roles que lo exigen (SEC-024). Identity lee los roles con otro procedimiento acotado.
   - **9d-3** (§5): la página de activación (`login_hint=activation:{boleto}`), la contraseña, la cuenta y la membresía con su `EmployeeId`, y el canje con un `UPDATE` condicionado en un procedimiento con permisos del dueño (Identity no puede marcar `RedeemedAtUtc` por su cuenta), que publica `MembershipActivatedV1`.
   - **9d-4** (§6): el consumidor de `MembershipActivatedV1` en Organización: la invitación pasa a `Activated` y el trabajador recibe el rol `Employee` con alcance `Self`. Va justo después de 9d-3 y antes de cualquier despliegue: sin él, el *worker* no conoce el tipo y lo reintentaría hasta marcarlo como veneno.
> 5. **9e**: la invitación por correo con ACS (contenido mínimo, D22 y D26), detrás de la bandera del correo (D58), en dos partes:
   - **9e** (§13): `POST /employees/{employeeId}/invitations` con `Idempotency-Key` y `POST /invitations/resend` en la API, que solo piden el envío; el *worker* genera el código al enviar, así que nunca queda en claro en una respuesta guardada, en el *outbox* ni en un registro.
   - **9e-2** (§14; su corrección 9e-3 es este PR): la web: "Invitar por correo" en la ficha y en Personas, "Reenviar" en la página de invitaciones (9i-1) y el nombre en palabras de la acción `InvitationRequested` en la bitácora (UX-076).
> 6. **9f** y **9g**: la importación CSV (`org.ImportJob`, RF-ADM-007), en tres partes:
   - **9f-1** (§8): el lector del CSV de trabajadores: la codificación y el separador, el encabezado contra la plantilla, cada fila convertida y validada con sus errores por fila y columna, y la fecha de nacimiento convertida en los días de 16 y 18 (TST-088). Puro, sin base de datos.
   - **9f-2**: `org.ImportJob` y `org.ImportJobRow`, la subida del archivo, la validación asíncrona con las claves resueltas (razón social, centro, área, jefe), `GET /imports/{id}` y sus errores. La subida va por la API (D57, opción B de §8). Se divide en tres partes:
     - El interruptor `Imports:Enabled` se enciende solo al cerrar 9f-2b, 9f-2c y 9g, al pasar la compuerta de *staging* de D57 y al cumplir la compuerta de encendido de §15 (resolución del dueño 8070338663): borrado coordinado con el candado de retenciones, almacenamiento duradero de lo que pueda quedar retenido, *fence* del escritor tardío, prueba en Azure real y prueba de alta de retención concurrente. Hasta entonces, ningún ambiente admite subidas y 9f-2a no acredita disponibilidad para piloto.
     - **9f-2a** (§15): el esquema (`org.ImportJob`, `org.ImportJobRow` y sus tablas de control), `POST /imports` en *streaming* con su SHA-256, sus límites, sus cuotas y su `Idempotency-Key`, y `GET /imports/{id}`. El trabajo queda en `Uploaded`.
     - **9f-2b**: la validación asíncrona (`Uploaded` → `Validating` → `Validated`, con el lector de 9f-1 y las claves resueltas), los errores por fila en `org.ImportJobRow`, el encolado por el *outbox* y Hangfire con el contexto del tenant, y `GET /imports/{id}/errors`. Se divide en dos:
       - **9f-2b-1** (§16, Eduard0corona/ChecadorDigital#535): el turno por tenant (compare-and-set, `AttemptId`, `LastProgressAtUtc`, `RetakeCount`), la validación con las claves resueltas y los errores por fila, el encolado por el *outbox* y la cola `imports` de Hangfire, y el MINOR 5055889464 de #533.
       - **9f-2b-2** (§17, Eduard0corona/ChecadorDigital#537): `FailureCode` en `org.ImportJob` (migración de expansión) y el fin de la fila 1 artificial, según la resolución del dueño 8073872451; `failureCode` en `GET /imports/{id}`; `GET /imports/{id}/errors` con su fragmento OpenAPI y el cliente de la web; y los MINOR pendientes de la revisión de #535.
     - **9f-2c**: el mantenimiento (`ImportMaintenanceJob`), en dos partes. **9f-2c-1** (§18, este PR): el job recurrente por tenant, el vencimiento (`Expired`) y la recuperación del turno, sin borrar nada. **9f-2c-2**: el resto de lo que sigue en esta viñeta, con la frontera de Compliance de la compuerta 8070338663. En conjunto: vencer los trabajos (`Expired`), borrar los archivos huérfanos o vencidos y auditar `ImportFileDeleted` de lo que borre él (las subidas abortadas cuya limpieza ya se verificó en el acto lo dejan auditado desde 9f-2a, en la misma transacción de su constancia). Con él, o con BLK-F2-001, la purga firmada `retention.usp_PurgeImportReceiptsOlderThan` de `org.ImportReceipt` (06 §8). Además, en infraestructura, la regla del WAF para el cuerpo de `POST /imports` (ADR-009), que no se pudo validar sin `bicep` en este equipo.
   - **9g**: confirmar (`ValidOnly` o `AllOrNothing`), las altas y actualizaciones por número de empleado, y la prueba de 6,500 filas sintéticas:
     - **9g-1** (§19, Eduard0corona/ChecadorDigital#551): la admisión de `POST /imports/{id}/commit`, sin efectos.
     - **9g-2** (§20, Eduard0corona/ChecadorDigital#554): la reanudación de una confirmación detenida.
     - **9g-3a** (§21, este PR): el consumidor `ImportCommitJob`, encolado con la admisión y la reanudación, su toma del turno en el Orden de toma de 06, sus retomas y su detención. Todavía no aplica filas: detiene la confirmación con `ApplyNotAvailable`.
     - **9g-3b** y siguientes (pendiente, §21): aplicar las filas, el conflicto de claves, `ImportReceipt`, la prueba de cero efectos antes de `Failed` y la prueba de 6,500 filas.
> 7. **9h** y **9i**: la web: UX-079 (importar) y, en UX-077, invitar, reenviar y el estado de cada trabajador:
   - **9i-1** (§11): la pestaña "Activación" de UX-077 como página propia, `/personas/invitaciones`: quién no ha activado, cuántos días lleva y volver a imprimir su invitación, uno por uno o todos (RF-ADM-008 CA2).
   - **9i-2** (§12): la columna "Cuenta" en la lista de trabajadores, con el estado de la invitación de cada uno en `GET /employees`.
   - Quedan para después: "Reenviar a todos" por SMS, que llega con 9k (por correo llegó con 9e-2, §14); el embudo (invitados → abrieron → activos), que necesita saber quién abrió; y UX-079 (9h), que espera a 9f-2.
> 8. **9j**: la app, UX-001, en dos partes:
   - **9j-1** (§9): activar con el código y el número tecleados, el OTP en la app y la página "Activa tu cuenta" en el navegador del sistema con el boleto verificado.
   - **9j-2** (§10): "Escanear código impreso" con la cámara, con el permiso pedido en contexto y sin micrófono (TST-077).
   - Quedan para después: el enlace `…/activar/{código}`, que necesita el dominio de la app y sus archivos de verificación (`apple-app-site-association`, `assetlinks.json`), y el flujo de Maestro "activar con código QR", que llega con las pruebas en dispositivos de BLK-F0-011.
> 9. **9k**: el SMS por `ISmsSender` detrás de bandera. Espera al proveedor (05 Q-02).

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Un trabajador solo de kiosco no recibe invitación ni cuenta** (05 §8.4, RF-ADM-006 CA1): sin correo ni teléfono, RH le entrega constancias en papel o PDF. Se puede invitar por código impreso a quien tenga teléfono pero no correo.
- **La pimienta** (`Activation:CodePepper`, base64 de 32 bytes o más) es la misma para `Jornada.Api`, que emite los códigos, y `Jornada.Identity`, que los canjea. Llega de Key Vault como la llave de seudonimización (guía del dueño §7). En Development y Test es aleatoria por arranque, y las E2E le pasan la misma a los dos *hosts*. Cambiarla invalida los códigos abiertos: RH los reenvía.
- **La API nunca lee el hash ni los intentos** (06 ENT-ActivationCode: "lo inserta `jornada_api`, lo canjea `jornada_identity`"). Emitir un código es insertarlo; reemplazarlo o cancelar la invitación es revocar los abiertos del trabajador.

## 1. El esquema y el código de activación (parte 9a)

- **`identity.ActivationCode`** (06 ENT-ActivationCode), en `JornadaIdentityDbContext`: el hash de 32 bytes (UQ), el canal, el vencimiento, el canje o la revocación y los intentos. Sin valores generados por la base, así que el `INSERT` de EF no lee nada de vuelta. CHECKs: el canal de su dominio (binario, sensible a mayúsculas), intentos ≥ 0 y nunca canjeado y revocado a la vez. IX `(TenantId, EmployeeId)` para revocar los abiertos de un trabajador.
- **Permisos** (`db/security/050_identity.sql`): `jornada_app_role` puede `INSERT`, `UPDATE (RevokedAtUtc)` y `SELECT` de `Id`, `TenantId`, `EmployeeId`, `RedeemedAtUtc` y `RevokedAtUtc`; nunca de `CodeHash`, `Attempts`, `Channel` ni `ExpiresAtUtc`. `jornada_identity_role` tiene todo el esquema, como antes (la parte 9d-1 lo recorta en esta tabla: ver §3). Fuera de RLS: `identity` es un esquema exento y la tabla está en la lista cerrada de 06 §4.2.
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
- La retención R-OPS (30 días tras vencer) llega con el canje (9d-3), cuando haya filas reales que purgar.

### Tensiones abiertas

- **El contacto del trabajador en el canje (9d).** 05 §8.4 paso 2: "si hay teléfono, envía OTP por SMS", y para entrar después con contraseña la cuenta necesita un identificador (correo o celular). Ambos viven en `org.Employee` (datos personales, en claro bajo RLS; 06 ENT-Employee), y `Jornada.Identity` no lee `org`. 05 §4.4 le da a Identity "`SELECT` sobre vistas mínimas de `org` vía procedimiento". Opciones: (a) la API copia el contacto a `identity` al emitir el código (deja un dato personal ahí antes de activar); (b) un procedimiento que Identity ejecuta y que solo responde por el trabajador de un código abierto; (c) la persona teclea su correo o celular y se confirma con un código. Se decide en 9d con un ADR; mientras, el SMS queda detrás de bandera (05 Q-02). **Resuelta en 9d-1 con la opción (b): ADR-IMP-005, §3.** *(Corrige la versión de 9a, que decía que el teléfono está cifrado: 06 lo marca como dato personal, no cifrado.)*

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

- RF-ADM-008 (imprimir; un código abierto por trabajador; HMAC; 7 días; recordatorio; auditoría): `StructureEndpointsInvitationsTests.RF_ADM_008_human_resources_print_a_code_of_7_days_per_worker_and_printing_again_revokes_the_one_before`.
- RF-ADM-008 y RF-ADM-006 CA1 (kiosco, baja, ya activada, todo o nada, forma): `StructureEndpointsInvitationsTests.RF_ADM_008_a_worker_of_the_kiosk_only_terminated_or_already_active_gets_no_code_and_then_nobody_does`.
- RF-ADM-008 CA2 (filtros y páginas): `StructureEndpointsInvitationsTests.RF_ADM_008_CA2_the_follow_up_filters_by_state_and_by_the_days_without_activating_and_pages`.
- SEC-029 (matriz y alcance): `StructureEndpointsInvitationsTests.RF_ADM_008_SEC_029_printing_and_the_follow_up_need_Organization_Manage_and_stay_in_the_scope_of_the_caller`; el generador TST-050 cubre las dos rutas nuevas.
- Pimienta que falla cerrada: `ProductionHostTests.Without_a_pepper_of_the_activation_codes_the_Production_host_refuses_to_start`.

### Cambios a docs propuestos (parte 9b)

- 07 (tabla de Organización): `POST /invitations/print` sin `K` para el código impreso/QR (la respuesta lleva los códigos en claro), y `POST /employees/{employeeId}/invitations` con `K` para correo y SMS, cuya respuesta (202) no lleva código.
- 05 §8.4: el contenido del QR de activación (`JACT1:{código}:{número}`).

## 3. El inicio de la activación (parte 9d-1)

El diseño está en [ADR-IMP-005](../adr/ADR-IMP-005-canje-del-codigo-de-activacion.md) (propuesto; lo decide el dueño).

- **El contacto del trabajador** (`db/security/055_identity_activation.sql`): `[identity].ActivationContact(@ActivationCodeId, @AtUtc)` solo responde por un código abierto a esa hora. Fija su `TenantId` en `SESSION_CONTEXT`, lee de `org.Employee` el nombre, el correo, el celular y si tiene una relación laboral sin baja (solo si no es solo de kiosco y está `Active`), y borra el contexto al terminar, también si falla. `jornada_identity_role` recibe solo `EXECUTE`. El script corre después de las migraciones de todos los esquemas y no hace nada si falta alguna de sus tablas, así que la base de las pruebas que solo migra plataforma e identidad sigue arrancando.
- **Lo que Identity puede escribir en `ActivationCode`** (`db/security/050_identity.sql`, hallazgo de seguridad de la revisión de Eduard0corona/ChecadorDigital#195): el procedimiento solo vale tanto como la fila que lo limita, así que el `GRANT` del esquema se recorta en esa tabla. Identity lee todas sus columnas y actualiza solo `Attempts`. Tiene `DENY INSERT, DELETE` y `DENY UPDATE` de cada otra columna por nombre. Así, un *host* comprometido no puede emitir un código, ni reabrir uno vencido, canjeado o revocado, ni moverlo a otro trabajador o tenant, y por lo tanto tampoco puede hacer que el procedimiento le dé el contacto de un trabajador sin un código abierto emitido por la API. El `DENY` es por columna (gana al `GRANT` del esquema) y no de tabla con un `GRANT` de `Attempts`, porque que un `GRANT` de columna anule un `DENY` de tabla es una excepción de SQL Server que el modo de criterios comunes quita. Una prueba exige que `Attempts` sea la única columna que Identity puede actualizar, para que una columna nueva no herede el `UPDATE` del esquema sin que nadie lo note.
- **`ActivationContactReader`** ejecuta el procedimiento en la conexión de `JornadaIdentityDbContext` (único SQL a mano del *host*, en un `*Reader`, regla 5 de 05 §3.4). `ActivationContact.ToString()` omite el correo y el celular.
- **El boleto** (`ActivationTickets`): una carga de Data Protection con propósito `Jornada.Identity.Activation.v1`: el código, la etapa, la hora de emisión (`TimeProvider`) y, con OTP pendiente, el canal y el SHA-256 del OTP ligado al código. Vence a los 5 minutos con OTP pendiente y a los 15 ya verificado; cualquier alteración, etapa equivocada, vencimiento o cadena de más de 2,048 caracteres lo invalida.
- **`ActivationFlow`**:
  - `start` normaliza el código y el número, busca la fila por su HMAC y exige que siga abierta, con intentos y con un trabajador en activo.
  - Un código que llegó por correo o SMS ya prueba ese canal y devuelve el boleto verificado.
  - Uno impreso envía un OTP de 6 dígitos (`RandomNumberGenerator`) por SMS si hay celular y el SMS entrega; si no, por correo si hay correo y el correo entrega; si ninguno entrega, el código es la prueba.
  - `verify-otp` cuenta el intento antes de comparar (en tiempo constante) y devuelve el boleto verificado.
  - Cada OTP enviado o tecleado suma uno a `Attempts` con un `UPDATE` condicionado; con 5, el código ya no activa nada.
- **Las rutas** (`ActivationEndpoints`): `POST /api/activation/start` y `POST /api/activation/verify-otp`, anónimas, con `Cache-Control: no-store` y la cuota `auth-sensitive` de 07 §1.7: 10 por 15 minutos por **IP y cuenta** en cada ruta (`ActivationAttemptLimiter`). Antes de que la cuenta exista, la cuenta es el código: en `start`, el HMAC del código y su número (el mismo que guarda su fila); en `verify-otp`, el código del boleto; lo que no puede ser código ni boleto comparte una partición por IP. Así una planta detrás de una sola IP (NAT, CGNAT) activa a su gente a la vez y nadie en esa IP gasta la cuota del código de otro. Al agotarse, `429 RateLimited` con `Retry-After` (07 §1.3). Cualquier fallo responde el mismo `422 ActivationCodeInvalid` (07 §1.3), con el mismo cuerpo.
- **Los remitentes declaran si entregan** (`IIdentityEmailSender.Delivers` e `ISmsSender.Delivers`); los de hoy (`Unsent…`) dicen que no, así que en los ambientes reales un código impreso no envía OTP hasta que haya proveedor (ACS, D42; SMS, 05 Q-02).
- **La pimienta en Identity**: `AddActivationCodeHashing` (antes privada de la emisión) valida `Activation:CodePepper` al arrancar con las mismas reglas que la API; fuera de Development, `Test` y `Testing` el *host* no arranca sin ella. Las pruebas de integración le pasan la misma pimienta a los dos *hosts*.
- **Lo que quedó de la revisión de 9b** (Eduard0corona/ChecadorDigital#194):
  - La hoja lleva el número de empleado de la relación **vigente hoy** en la zona del centro de su adscripción (de su ingreso a su último día, ambos incluidos): el que el trabajador usa en el kiosco. El número de un traslado programado todavía no es suyo, y su código vence antes. Quien empieza después (ingreso o reingreso futuro) no tiene relación vigente: su hoja lleva la que empieza. Una baja, aunque sea en un día futuro, sigue deteniendo el lote.
  - `GET /invitations`: una invitación `Sent` cuyo código ya venció se filtra y se muestra como `Expired`, porque nada escribe ese estado (el código solo deja de servir). `status=Sent` ya no la incluye y `status=Expired` la devuelve.
  - Una prueba del "todo o nada" de la impresión: si la invitación falla después de emitir, el código anterior sigue vigente y no queda ninguno nuevo. También prueba las guardas del emisor (sin tenant, fuera de un comando, hora que no es UTC).

### Decisiones y `SUPUESTO:` (parte 9d-1)

- `SUPUESTO:` el contacto se lee con un procedimiento acotado al código abierto (ADR-IMP-005, decisión 1), la opción (b) de las tensiones abiertas de 9a. El nombre del procedimiento y su esquema (`identity`) no están en 05 §4.4.
- `SUPUESTO:` el `GRANT` del esquema `identity` a `jornada_identity_role` (050) se recorta en `ActivationCode` a `SELECT` y `UPDATE (Attempts)`. 05 §4.4 le da DML en todo el esquema; la tabla es de la API (06 ENT-ActivationCode: «lo inserta `jornada_api`»), e Identity solo la lee y cuenta intentos.
- `SUPUESTO:` el OTP solo va a un canal que el código no haya probado ya y que entregue (ADR-IMP-005, decisión 3). 05 §8.4 paso 2 dice "si hay teléfono, envía OTP por SMS"; sin un SMS que entregue, el correo hace sus veces, y sin ninguno el código y el número son la prueba, como para el trabajador sin teléfono.
- `SUPUESTO:` SEC-027 ("≤ 5 intentos") cuenta los OTP enviados **y** los tecleados sobre `ActivationCode.Attempts`, para acotar los SMS que alguien con el papel puede provocar. Un número de empleado equivocado no encuentra fila (el HMAC lo incluye), así que no se puede contar en su fila: lo detienen los 40 bits del código, el número, `auth-sensitive` y el WAF por IP (SEC-055).
- `SUPUESTO:` el `{id}` del `login_hint=activation:{id}` de 07 es el boleto verificado (`activationId`), no el ID de la fila: así la página de 9d-3 no consulta estado y el ID nunca sale del servidor.
- `SUPUESTO:` las respuestas, que 07 no define: `start` → `{ activationId, otpChannel, otpDestination }` (canal `Sms` o `Email`, o `null` sin OTP; el destino como `••78` o `b•••@example.com`) y `verify-otp` → `{ activationId }`.
- `SUPUESTO:` `auth-sensitive` también en `verify-otp`, con su propia partición por IP y código. 07 lo marca solo como "Anónimo". La partición de `start` es el HMAC del código y la de `verify-otp` el id de su fila, que sin leer la base no se pueden unir; los intentos de cada código ya se cuentan en su fila (≤ 5, SEC-027).
- `SUPUESTO:` la cuota se toma en la ruta, ya leído el cuerpo, y no con una política de `Microsoft.AspNetCore.RateLimiting`: la política parte la petición antes de leer el cuerpo y no ve el código. Usa el mismo `PartitionedRateLimiter` de ventana fija, en memoria por instancia (05 §14.7).
- `SUPUESTO:` el OTP reutiliza `SendSignInCodeAsync` de los remitentes del inicio de sesión con código (BLK-F0-006): el mensaje es el mismo ("tu código es…") y los dos expiran a los 5 minutos.
- El boleto lleva su hora y la valida con `TimeProvider`, en lugar de `ITimeLimitedDataProtector`, que vence con el reloj del sistema (ADR-IMP-005, alternativas).

### Trazabilidad (parte 9d-1)

- RF-ADM-008 (código impreso sin canal que entregue): `StructureEndpointsActivationTests.RF_ADM_008_a_printed_code_with_its_number_starts_the_activation_and_without_a_channel_that_delivers_the_code_is_the_proof`.
- RF-ADM-008 y SEC-027 (OTP de 5 min, ≤ 5 intentos que cuentan envíos y tecleos): `StructureEndpointsActivationTests.RF_ADM_008_SEC_027_a_printed_code_asks_for_a_one_time_password_and_each_one_sent_or_typed_spends_one_of_its_5_attempts`, `ActivationTicketsTests` (la vida del boleto) y `StructureEndpointsActivationTests.SEC_027_wrong_passwords_typed_at_the_same_time_never_count_past_the_5_attempts_of_the_code` (9d-2).
- RF-ADM-008 (el canal del código y el respaldo por correo): `StructureEndpointsActivationTests.RF_ADM_008_a_code_that_came_by_email_proves_that_channel_and_a_mobile_whose_sms_does_not_deliver_gets_the_password_by_email`.
- SEC-027 (mensajes genéricos sin enumeración): `StructureEndpointsActivationTests.RF_ADM_008_SEC_027_a_wrong_number_or_code_a_revoked_expired_redeemed_or_spent_code_and_a_worker_who_left_get_the_same_answer`.
- 07 §1.7 (`auth-sensitive`): `StructureEndpointsActivationTests.SEC_027_the_activation_takes_10_requests_per_15_minutes_per_IP_and_code_so_workers_behind_one_address_do_not_block_each_other`.
- SEC-004 (Identity solo ve al trabajador de un código abierto y nunca `org`): `StructureEndpointsActivationTests.SEC_004_the_identity_host_reads_the_worker_of_an_open_code_through_its_procedure_and_never_org_itself`.
- SEC-004 (Identity lee los códigos y solo cuenta sus intentos: sin `INSERT`, `DELETE` ni `UPDATE` de otra columna): `ActivationCodeSchemaTests.SEC_004_the_api_inserts_and_revokes_codes_without_reading_their_hash_and_the_identity_host_only_counts_their_attempts`.
- Pimienta que falla cerrada en Identity: `StructureEndpointsActivationTests.SEC_004_outside_development_the_identity_host_without_the_pepper_of_the_activation_codes_refuses_to_start`.
- RF-ADM-008 (el número vigente hoy, con un traslado programado y un ingreso futuro): `StructureEndpointsInvitationsTests.RF_ADM_008_the_sheet_carries_the_employee_number_in_force_today_never_the_one_of_a_transfer_on_a_later_day`.
- RF-ADM-008 CA2 (una invitación vencida se lee `Expired`): `StructureEndpointsInvitationsTests.RF_ADM_008_CA2_the_follow_up_filters_by_state_and_by_the_days_without_activating_and_pages`.
- RF-ADM-008 (el código y la invitación se confirman juntos; guardas del emisor): `StructureEndpointsInvitationsTests.RF_ADM_008_a_print_that_fails_after_issuing_leaves_the_codes_as_they_were_and_the_issuer_works_only_inside_a_command`.

### Cambios a docs propuestos (parte 9d-1)

- 05 §8.4 paso 2: el OTP va al celular si el SMS entrega, si no al correo; un código recibido por correo o SMS no pide OTP; sin canal que entregue, el código y el número son la prueba. Los intentos de SEC-027 cuentan envíos y tecleos.
- 05 §4.4: el procedimiento `[identity].ActivationContact`, acotado al código abierto, como la "vista mínima de `org` vía procedimiento" del canje; y en `identity.ActivationCode`, Identity solo con `SELECT` y `UPDATE (Attempts)`.
- 07 API-Session: las respuestas de `start` y `verify-otp`, `auth-sensitive` en las dos rutas y el `{id}` del `login_hint` como boleto opaco.

## 4. El segundo factor por rol (parte 9d-2)

- **`[identity].AccountRequiresMfa(@UserId, @AtUtc)`** (`db/security/056_identity_mfa.sql`) responde una fila con `RequiresMfa` y nada más. Pide el factor salvo que la cuenta sea solo de trabajador en todas sus membresías activas:
  - sin membresías activas, o con una sin trabajador vinculado (personal de RH o de plataforma, o una cuenta sin activar), lo pide;
  - en el tenant de cada membresía activa, lo pide si la persona tiene una asignación sin revocar y vigente cuyo rol no esté en `plat.Role` con `RequiresMfa = 0` (un código desconocido cuenta como que lo exige), o si su trabajador tiene un subordinado directo en `org.ManagerClosure` (el jefe directo, rol derivado).
  - Fija el `TenantId` de cada membresía en `SESSION_CONTEXT`, lo borra al terminar (también si falla) y `jornada_identity_role` solo tiene `EXECUTE`. Sin las tablas de `org` (una base de pruebas solo de identidad), el script crea una versión que siempre lo pide; la siguiente corrida de `db/security` con `org` la reemplaza por la completa.
- **`RoleBasedMfaPolicy`** sustituye a `EveryAccountRequiresMfa` en `Jornada.Identity` (con alcance por solicitud). Pregunta con `AccountMfaReader` (el `*Reader` del SQL a mano), y cualquier respuesta que no sea un "no" claro cuenta como "sí". La usan las tres consultas de siempre:
  - el inicio con contraseña, que pide el enrolamiento o el segundo paso;
  - la autorización: una sesión sin `mfa` de una cuenta que lo exige vuelve a iniciar sesión;
  - el inicio con código, solo para cuentas que no lo exigen.
- **La API no cambia:** sigue contando un rol de personal solo con `mfa` en `amr` (BLK-F0-007), así que un rol asignado después de iniciar sesión espera a una sesión con el factor.
- **E2E:** la cuenta del trabajador de la siembra ya no enrola TOTP.
  - `web-sign-in.spec.ts` comprueba que entra solo con contraseña (`amr` sin `mfa`), cierra sesión y vuelve a entrar.
  - El enrolamiento, con sus 10 códigos de recuperación y axe en cada página, y el segundo inicio con el código de la app pasan a `web-admin.spec.ts`, con la cuenta de `TenantAdmin`.
- **Los cuatro MINOR de la parte 9d-1** (Eduard0corona/ChecadorDigital#195):
  - `start` envía un OTP solo mientras quede un intento para teclearlo: el `UPDATE` condicionado del envío exige menos de 4 intentos, y el del tecleo menos de 5. Antes, el quinto envío gastaba el último intento en un OTP que ya no servía.
  - Pruebas nuevas: la vida del boleto (5 minutos con OTP pendiente, 15 ya verificado) con un `TimeProvider` falso, y ocho OTP equivocados a la vez que nunca cuentan más allá del quinto intento.
  - Ocho `start` a la vez con la misma hoja, cada uno desde su IP (y así con su propia cuota): solo 4 envían OTP, `Attempts` queda en 4 y salen 4 SMS.
  - `[identity].ActivationContact` no responde por un código revocado ni canjeado, ni por un trabajador bloqueado o disociado. Son los predicados que limitan SEC-004, y `ActivationFlow` descarta esos códigos antes de llamar al procedimiento, así que solo esta prueba los ejerce.
  - Dos más de la segunda revisión: ADR-IMP-005 y el plan de 9d-3 ya no dicen que Identity marca `RedeemedAtUtc` (el canje es de un procedimiento, porque 050 se lo niega), y la prueba lee los intentos del código abierto más reciente por su vencimiento, no por un `Id` que SQL Server no ordena por fecha.

### Decisiones y `SUPUESTO:` (parte 9d-2)

- `SUPUESTO:` el factor es por cuenta, no por tenant: quien es trabajador en un tenant y RH en otro lo necesita en los dos. La sesión de Identity es una para todos sus tenants (05 §8.1).
- `SUPUESTO:` una membresía activa sin trabajador pide el factor aunque no tenga roles. Es personal (alta asistida, RF-PLT-001) o una cuenta que aún no se activa, y SEC-024 prefiere pedirlo de más.
- `SUPUESTO:` una asignación cuenta desde que existe hasta un día después de su `ValidTo` (fecha UTC menos un día), sin leer la zona del tenant. Así cubre todas las zonas de México y solo puede pedir el factor de más. Una que empieza en el futuro ya lo pide.
- `SUPUESTO:` el rol derivado `Delegate` (02 §5.2) todavía no existe en la base. Cuando llegue la delegación, este procedimiento también la contará (lo dice el script).
- Cada inicio de sesión y cada autorización consultan el procedimiento, sin caché: son pocas filas por persona, y un rol revocado deja de pedir el factor en el siguiente inicio.

### Trazabilidad (parte 9d-2)

- SEC-024 (MFA para Jefe, RH, Admin, Auditor y Superadmin, no para el trabajador): `StructureEndpointsMfaTests.SEC_024_only_a_worker_signs_in_without_a_second_factor_and_a_role_over_others_or_a_team_asks_for_it`. Cubre:
  - la base solo de identidad;
  - el trabajador que entra solo con contraseña hasta el código de autorización;
  - la cuenta sin membresía y la membresía sin trabajador;
  - el rol vigente, revocado, vencido, que vence hoy y futuro;
  - el jefe directo;
  - otra membresía, activa o suspendida.
- SEC-004 (Identity solo ejecuta el procedimiento, no lee `org` y no deja el tenant en la sesión; la API no lo ejecuta): `StructureEndpointsMfaTests.SEC_004_the_identity_host_learns_whether_an_account_needs_a_second_factor_through_its_procedure_and_never_reads_the_roles`.
- SEC-027 (los 5 intentos con peticiones a la vez): `StructureEndpointsActivationTests.SEC_027_wrong_passwords_typed_at_the_same_time_never_count_past_the_5_attempts_of_the_code` y `StructureEndpointsActivationTests.SEC_027_starts_at_the_same_time_from_many_addresses_never_send_more_passwords_than_the_attempts_of_the_code_leave_to_type`.
- SEC-004 (el contacto solo por un código abierto de un trabajador activo): `StructureEndpointsActivationTests.SEC_004_the_identity_host_reads_the_worker_of_an_open_code_through_its_procedure_and_never_org_itself`.
- SEC-024 y TST-111 de punta a punta: `web-sign-in.spec.ts` (trabajador sin factor) y `web-admin.spec.ts` (enrolamiento, códigos de recuperación y segundo inicio con el código de la app, con axe).

### Cambios a docs propuestos (parte 9d-2)

- 05 §4.4: el procedimiento `[identity].AccountRequiresMfa`, que responde un bit, como segunda "vista mínima de `org` vía procedimiento".
- 08 SEC-024: el factor se exige por cuenta cuando cualquier membresía activa tiene un rol con datos de otros, es de un jefe directo o no tiene trabajador vinculado.

## 5. La cuenta y el canje (parte 9d-3)

- **La autorización con `login_hint=activation:{boleto}`** (`OidcEndpoints.AuthorizeAsync`): si el boleto verificado todavía activa, guarda el boleto en una *cookie* corta (`__Host-jornada-activation`, `PendingActivation`) y manda a `/Account/Activate`.
  - Lo hace aunque el navegador ya tenga una sesión: la cuenta que entra es la del boleto.
  - La dirección de regreso es la misma autorización sin el `login_hint`, así que el boleto no vuelve a viajar en una URL.
  - Con `prompt=none` responde `interaction_required`. Un boleto que ya no activa es solo una pista, y el inicio de sesión sigue como siempre.
- **"Activa tu cuenta"** (`ActivateModel`) saluda con el nombre que registró RH y pide la contraseña dos veces, con las reglas de siempre (longitud y lista de contraseñas filtradas, SEC-023).
  - Un boleto vencido, canjeado o revocado, o un trabajador dado de baja, reciben el mismo mensaje genérico (SEC-027).
  - Si el correo o el celular ya tienen cuenta, la página lo dice y manda a iniciar sesión; vincular esa cuenta queda para después.
- **`ActivationAccounts.ActivateAsync`** crea en una transacción la cuenta, su membresía activa con el `EmployeeId` del código y el canje:
  - la cuenta lleva el nombre, el correo y el celular de RH; un canal queda confirmado solo si el canje lo probó (el código llegó por ahí o el OTP fue ahí);
  - un fallo de contraseña, una cuenta que ya existe o un canje que llegó tarde revierten todo, y el código sigue abierto.
- **`[identity].RedeemActivationCode`** (`db/security/057_identity_redeem.sql`, ADR-IMP-005 decisión 6):
  - marca el código con un `UPDATE` condicionado (sin canjear, sin revocar y sin vencer): de dos activaciones con el mismo boleto, solo una canjea;
  - exige que la cuenta ya tenga la membresía activa del trabajador del código;
  - publica `MembershipActivatedV1` (`userId`, `employeeId`) en `outbox.OutboxMessage` con el `TenantId` del código;
  - fuera de una transacción falla. `jornada_identity_role` solo tiene `EXECUTE`; `ActivationRedemptionReader` es el `*Reader` que lo llama.
- **Al terminar**, la sesión abre con `amr` = `pwd` y vuelve a la autorización, que da a la app su código. Si el trabajador ya tiene un rol que exige segundo factor (un jefe directo, por ejemplo), enrola el factor antes, como en el inicio con contraseña (SEC-024).

### Decisiones y `SUPUESTO:` (parte 9d-3)

- `SUPUESTO:` el método de acceso de la activación es la contraseña. El inicio con código ya sirve después para quien tenga correo o celular confirmado; la passkey de la app llega con UX-001 (9j).
- `SUPUESTO:` el boleto pasa de la autorización a la página en una *cookie* `SameSite=Lax`, no `Strict`: la cadena de redirecciones empieza en la app (navegación entre sitios) y una `Strict` no llegaría. El formulario lleva su token *antiforgery*.
- `SUPUESTO:` un correo o celular que ya tiene cuenta detiene la activación con un mensaje que lo dice. Es el dato del propio trabajador, que ya probó el código y su número, así que no enumera a terceros.
- `SUPUESTO:` Identity publica `MembershipActivatedV1` con un procedimiento de `EXECUTE`, no con `INSERT` sobre `outbox`. 05 §4.4 le da DML solo en `identity`; el procedimiento arma el mensaje con los IDs del código, así que Identity no elige ni el tipo ni el contenido.

### Trazabilidad (parte 9d-3)

- RF-ADM-008, 05 §8.4 paso 3 (la página, la cuenta, la membresía, el canje, el código de autorización): `StructureEndpointsActivationAccountTests.RF_ADM_008_the_verified_ticket_opens_the_activation_and_the_password_creates_the_account_its_membership_and_the_redemption_in_one_step`. Cubre las contraseñas que no coinciden o son cortas (SEC-023), el mensaje de `MembershipActivatedV1` solo con IDs, el boleto gastado y que el boleto nunca viaja en otra URL.
- RF-ADM-008 y SEC-027 (cuenta existente, baja entre el boleto y la contraseña, página sin boleto, boleto falso): `StructureEndpointsActivationAccountTests.RF_ADM_008_an_email_that_already_has_an_account_or_a_ticket_that_stopped_working_leave_no_account_and_the_code_open`.
- SEC-004 (Identity no escribe `outbox`; el procedimiento exige transacción y la membresía del trabajador del código, canjea una sola vez y no canjea un código vencido; la API no lo ejecuta): `StructureEndpointsActivationAccountTests.SEC_004_the_identity_host_publishes_the_activation_only_through_its_procedure_inside_the_transaction_of_the_account`.

### Cambios a docs propuestos (parte 9d-3)

- 05 §4.4: el procedimiento `[identity].RedeemActivationCode` como la única escritura de Identity fuera de su esquema (el mensaje `MembershipActivatedV1` del canje).
- 05 §8.4 paso 3 y 07 API-Session: la página de activación detrás de `login_hint=activation:{boleto}`, la contraseña como método de la activación y el mensaje cuando el correo o el celular ya tienen cuenta.

## 6. La activación en la organización (parte 9d-4)

- **`MembershipActivatedV1(UserId, EmployeeId)`** vive en `Jornada.Modules.Organization.Contracts.IntegrationEvents`: solo IDs (05 §3.5), con los mismos nombres que escribe el procedimiento de 9d-3. El tenant viaja en el sobre del mensaje.
- **`MembershipActivatedConsumer`** se registra en `AddOrganizationModule`. Solo el *worker* lo ejecuta; la API solo lo registra, como todo *host* que agrega el módulo. Manda `RecordActivationCommand`, que entra en la transacción de la entrega; si falla, lanza y la entrega se reintenta.
- **`RecordActivationHandler`** corre bajo el candado de los roles del tenant (el mismo de `POST /role-assignments`):
  - la invitación `Sent` del trabajador pasa a `Activated`, con `ActivatedAtUtc` en el momento del canje;
  - la cuenta recibe `Employee` con alcance `Self` desde hoy, salvo que ya tenga uno vigente;
  - la bitácora guarda `InvitationActivated` y `RoleGranted`, hechos por el sistema.
- **Una segunda entrega** del mismo mensaje no cambia nada: la bandeja de entrada (*inbox*) la salta.
- **El rol tarda en verse:** la API guarda los roles de una persona hasta 60 segundos. Si la app pregunta antes de que el *worker* entregue el mensaje, el rol aparece en la siguiente lectura después de ese plazo.

### Decisiones y `SUPUESTO:` (parte 9d-4)

- `SUPUESTO:` el contrato vive en Organización, su único consumidor: quien lo publica es un *host* sin proyecto de contratos, y el mensaje lo escribe un procedimiento en SQL.
- `SUPUESTO:` el rol lo otorga (`GrantedByUserId`) quien envió la invitación por última vez, su RH; sin invitación, la propia cuenta. Las filas que cambian quedan con la cuenta como autora, porque su activación las cambió.
- `SUPUESTO:` el consumidor no vuelve a comprobar la membresía: Identity publicó el mensaje en la transacción que la creó, activa y con el trabajador. El *worker* no tiene el puerto de membresías (`ITenantMembers` falla cerrado ahí).

### Trazabilidad (parte 9d-4)

- RF-ADM-008 CA2 (estado `Activated`), 07 §5.2 (`MembershipActivatedV1` → Organización) y 05 §4.6 (el rol `Employee` sobre sí mismo): `StructureEndpointsActivationOrganizationTests.RF_ADM_008_CA2_the_worker_turns_an_activation_into_an_activated_invitation_and_the_role_Employee_once`. Cubre:
  - la activación de punta a punta y el despachador real del *outbox*;
  - la invitación activada y la de otro trabajador intacta;
  - el rol `Self` otorgado por quien imprimió el código, visible en `/me/session`;
  - la bitácora del sistema sin nombres;
  - la segunda entrega sin efecto y la reimpresión rechazada.

### Cambios a docs propuestos (parte 9d-4)

- 07 §5.2: `MembershipActivatedV1` también da a la cuenta el rol `Employee` (`Self`), y su contrato vive en los de Organización.

## 7. Las hojas de activación (parte 9c)

- **Elegir en Personas** (`PeoplePage`): la lista gana la columna "Elegir". Solo se ofrece a quien está vigente y no marca solo en kiosco (`canInvite`); los demás dicen "No aplica". La selección sobrevive a los filtros y a las páginas, y la barra dice cuántos van, con "Imprimir invitaciones" y "Quitar selección". Con más de 100 (el tope de `POST /invitations/print`), el botón se apaga y dice cuántos quitar.
- **La página de las hojas** (`/personas/invitaciones/imprimir`, `InvitationSheetsPage`, con `Organization.Manage`): recibe a los elegidos en el estado de la ruta. Primero dice para quién y avisa que las hojas nuevas anulan las de antes, y solo el botón "Generar las hojas" emite los códigos. Abrirla por su dirección o recargarla no emite nada: dice que no hay nadie elegido y regresa a Personas.
- **Una hoja por trabajador**: nombre, código, número de empleado, QR, vencimiento con la hora y la zona nombrada, los tres pasos de la app y "personal, de un solo uso". Cada hoja ocupa su página al imprimir (`print:break-after-page`), y el marco de la aplicación, la barra de la página y los botones no salen en el papel (`print:hidden`). "Imprimir" abre el diálogo del navegador, que también guarda en PDF. "Listo" vuelve a Personas y los códigos se pierden.
- **El QR** (`QrCode`, `qrPath`): un SVG dibujado en la página con `qrcode-generator` (MIT, sin dependencias), con corrección M y zona tranquila de 4 módulos. Es negro sobre blanco en cualquier tema y no usa estilos en línea (CSP). El código nunca sale del navegador en una petición, una imagen ni un archivo.
- **Una hoja impresa entre el canje y la entrega** (MINOR de la parte 9d-4, Eduard0corona/ChecadorDigital#198): mientras el *worker* no entrega `MembershipActivatedV1`, la invitación sigue `Sent` y RH puede volver a imprimirla, lo que emite otro código sobre la misma invitación. Al entregar la activación, Organización revoca los códigos del trabajador que siguen abiertos (`IActivationCodeRevoker`, con el `UPDATE (RevokedAtUtc)` que ya tienen la API y el *worker*): la hoja nueva no sirve, y el código canjeado conserva su canje sin revocación.
- **Los rechazos dicen quién**: `EmployeeKioskOnly` y los 409 de `POST /invitations/print` nombran al trabajador por su `employeeId`, con el nombre que ya tiene la página. Para distinguir los dos 409, la API les agrega su razón (`EmployeeTerminated`, `AccountActivated`); un 409 sin razón es otra impresión que terminó antes. Un error del servidor o de red ofrece reintentar.

### Decisiones y `SUPUESTO:` (parte 9c)

- `SUPUESTO:` las hojas se arman en la web y las imprime el navegador, no un PDF del servidor (QuestPDF). Los códigos ya llegan en claro a la web en la respuesta de 9b (`no-store`), así que el servidor no guarda ni arma otro archivo con ellos. Además, sin QuestPDF no hay que resolver su licencia (condición de A-07), y "Guardar como PDF" del navegador da el PDF por lote de 10 BLK-F1-009.
- `SUPUESTO:` el vencimiento se escribe en la zona del navegador que imprime, con su nombre largo en el instante del vencimiento (el de verano o el de invierno, según la fecha). La respuesta de 9b no trae la zona del centro de cada trabajador, y RH entrega las hojas donde las imprime.
- `SUPUESTO:` los dos 409 de la impresión llevan `reason` (07 §4, como `PunchNotRecorded`): `EmployeeTerminated` y `AccountActivated`. El código sigue siendo `InvalidStateTransition`, así que ningún cliente que ya lo lea cambia.
- `SUPUESTO:` la invitación activada conserva el código y el envío de su última hoja, así que su `ActivatedAtUtc` (el canje) puede quedar antes de su `SentAtUtc`. El código canjeado es el que tiene `RedeemedAtUtc` en `identity.ActivationCode`: el mensaje solo lleva la cuenta y el trabajador (07 §5.2).
- Dependencia nueva: `qrcode-generator` 2.0.4 (MIT, sin dependencias, con sus tipos, publicada el 7-ago-2025), justificada en `pnpm-workspace.yaml`.

### Trazabilidad (parte 9c)

- RF-ADM-008 (elegir a quién, sin emitir al abrir; hojas con código, QR, número y vencimiento; imprimir): `People.test.tsx` › "RF-ADM-008, the printed invitations" (`RF_ADM_008_offers_to_choose_only…`, `RF_ADM_008_generates_one_sheet_per_worker…`, `RF_ADM_008_a_print_refused_for_%s…`, el reintento, la página sin nadie elegido y el permiso).
- El QR y el estado de la ruta: `invitations.test.ts` (los tres patrones de búsqueda, la zona tranquila, lo determinista, y los estados que no traen a nadie).
- Las razones de los 409: `StructureEndpointsTests.Invitations` (`reason` `EmployeeTerminated` y `AccountActivated`).
- La hoja impresa entre el canje y la entrega, y la hora exacta de la activación: `StructureEndpointsTests.ActivationOrganization` (`RF_ADM_008_CA2_a_sheet_printed_between_the_redemption_and_its_delivery_is_revoked_when_the_activation_arrives`; `activatedAt` igual al `RedeemedAtUtc` del código).
- TST-111 de punta a punta, con axe en la lista con selección, en la página antes de emitir y en la hoja: `web-admin.spec.ts`, paso 7 (captura `admin-hojas-de-activacion`).

### Cambios a docs propuestos (parte 9c)

- 10 BLK-F1-009 y 05 §8.4: "PDF por lote" se cumple imprimiendo desde la web (el navegador guarda en PDF); QuestPDF no hace falta en el MVP para las hojas.
- 07 `POST /invitations/print`: los 409 llevan `reason` (`EmployeeTerminated`, `AccountActivated`) y el `employeeId` del trabajador que detuvo el lote.

## 8. El lector del CSV de trabajadores (parte 9f-1)

- **`CsvText`** lee el texto como lo guarda una hoja de cálculo (UX-079: "detección de codificación y separador"):
  - UTF-8 o UTF-16 por su marca de orden de bytes; sin marca, UTF-8 si los bytes lo son, y si no Windows-1252 (Excel en español guarda así su CSV);
  - el separador es el más frecuente del encabezado fuera de comillas: coma, punto y coma (Excel en español) o tabulador ("Texto Unicode");
  - RFC 4180: valores entre comillas con separadores, saltos de línea y comillas dobles. Las filas se numeran como en la hoja (el encabezado es la 1); una fila en blanco se salta y conserva su número;
  - rechaza el archivo entero si pasa de 20 MB o de 20,000 filas (07 §1), si no es texto, si está vacío o si unas comillas nunca cierran.
- **`EmployeeImportColumns`**: las 21 columnas de la plantilla en su orden, con su descripción para "Ver descripción de columnas" (RF-ADM-007: "plantilla descargable con columnas documentadas"). Siete son obligatorias: `numero_empleado`, `rfc_razon_social`, `nombre`, `primer_apellido`, `fecha_ingreso`, `periodicidad_pago` y `centro`.
- **`EmployeeImportReader`** convierte cada fila al vocabulario de la API y la valida:
  - fechas `aaaa-mm-dd` o `dd/mm/aaaa`; el celular de 10 dígitos con +52; "sí" y "no"; la periodicidad en español (semanal, catorcenal, quincenal, mensual); CURP y RFC en mayúsculas; el NSS sin espacios ni guiones; el número de empleado con la normalización de Organización;
  - después, las reglas de un trabajador nuevo (`EmployeeRules`: longitudes, caracteres, CURP con dígito verificador, RFC, NSS, correo, antigüedad no posterior al ingreso), con el primer problema de cada columna;
  - un número repetido en la misma razón social, o una CURP repetida, es error de la fila posterior: un archivo nunca da dos trabajadores (CA2);
  - las claves (razón social, centro, área, jefe) se quedan como texto: se resuelven contra la organización en 9f-2.
- **La fecha de nacimiento** (`fecha_nacimiento`, TST-088, D36) se convierte en el día en que cumple 16 y el día en que cumple 18, solo si aún no los cumple, con el "hoy" de la organización. La fila nunca la guarda.
- **Los dos MINOR de la parte 9c** (Eduard0corona/ChecadorDigital#199):
  - una impresión rechazada dice "ya no existe" solo con un 404; un 401 dice que la sesión terminó y cualquier otro rechazo sin código conocido (un 400, por ejemplo) dice que la selección no se pudo imprimir y pide elegir de nuevo, sin culpar a un trabajador;
  - una prueba con 101 trabajadores elegibles: con 100 elegidos el botón sirve y no hay aviso; con 101 se apaga y dice "quita 1 de la selección"; al quitar uno vuelve a servir.

### Decisiones y `SUPUESTO:` (parte 9f-1)

- `SUPUESTO:` los encabezados van en español, en minúsculas y con guion bajo. Se comparan sin mayúsculas, sin acentos y sin importar si las palabras se unen con espacio, guion o guion bajo.
- `SUPUESTO:` una columna que no es de la plantilla rechaza el archivo, para no ignorar en silencio un nombre mal escrito. Las columnas opcionales pueden faltar, y las vacías al final del encabezado se ignoran.
- `SUPUESTO:` sin correo ni celular, la fila es de un trabajador solo de kiosco (RF-ADM-006 CA1) sin columna de confirmación. El reporte de 9f-2 lo dirá por fila.
- `SUPUESTO:` el año de dos dígitos se rechaza: la hoja de cálculo oculta el siglo.
- `SUPUESTO:` quien nació un 29 de febrero cumple años el 1 de marzo en un año no bisiesto. Es el día de 18 más tardío, así que nunca trata como mayor de edad a un menor.
- `SUPUESTO:` los mensajes nunca llevan el valor de la celda. Una columna desconocida se nombra por su posición, porque la primera fila podría ser de datos. Van al reporte y a `ImportJobRow`; la web mostrará el valor junto al motivo leyéndolo del archivo que el usuario tiene (9h).
- El espacio de nombres es `Importing` y no `Imports`, que es palabra reservada de Visual Basic (CA1716).

### La subida del archivo (resuelta por D57)

> **Resuelta (D57, opción B):** el archivo se sube por la API en un solo `POST /imports` en `multipart/form-data` leído en *streaming*, sin SAS ni contenedor `staging` (07 §1.11, ADR-009). Se construye en 9f-2a (§15). El texto de abajo queda como registro de la pregunta.

07 §1.11 pide que el navegador suba el CSV con una SAS de delegación de usuario directo al contenedor `staging`. Tal como está la infraestructura, eso no funciona:

- la cuenta de Storage del entorno no tiene acceso público (`publicNetworkAccess: Disabled`, solo *private endpoint*, `infra/modules/storage.bicep`), y no tiene contenedor `staging`;
- el WAF limita el cuerpo a 2 MB y la subida de archivos a 10 MB (`infra/modules/gateway.bicep`), menos que los 20 MB de un CSV.

Opciones:

- **A.** Una cuenta de Storage aparte, solo para `staging`, con acceso público limitado a la SAS, CORS para el origen de la web, borrado a los 15 minutos y sin datos en reposo más allá de eso.
- **B (recomendada).** Subir por la API, como la selfie (D33): `PUT /imports/{id}/file` en `multipart/form-data` de hasta 20 MB, con el límite de subida del WAF en 20 MB. La API valida, calcula el hash, cifra y escribe en el contenedor `imports`, que ya existe. No abre ninguna cuenta a internet.

Cualquiera de las dos cambia 07 §1.11 (PR de documentación) y lleva un ADR. El dueño eligió B (D57).

### Trazabilidad (parte 9f-1)

- RF-ADM-007 CA1 (500 filas con 12 errores, con fila, columna y motivo, y el resto válidas): `EmployeeImportReaderTests.RF_ADM_007_CA1_a_file_of_500_rows_with_12_errors_shows_the_12_with_their_row_column_and_reason_and_the_rest_are_valid`.
- RF-ADM-007 (un número o una CURP repetidos en el archivo nunca dan dos trabajadores): `…RF_ADM_007_a_number_or_a_curp_repeated_in_the_file_is_an_error_of_the_later_row_and_never_two_workers`.
- TST-088 (solo los días de 16 y 18; la fecha de nacimiento en ninguna fila): `…TST_088_a_date_of_birth_in_the_file_becomes_only_the_days_of_16_and_18_and_is_never_kept`.
- RF-ADM-007 (codificación, separador, comillas, encabezado, límites, conversiones, mensajes sin valores, 20,000 filas en segundos): el resto de `EmployeeImportReaderTests`.

### Cambios a docs propuestos (parte 9f-1)

- 07 §1.11 y 05 (Blob): la subida de importaciones según la decisión del dueño (A o B, arriba). Ya aplicado en el paquete normativo con D57.
- 02 RF-ADM-007 o 09 UX-079: las columnas de la plantilla de trabajadores y sus formatos aceptados (fechas, celular, periodicidad, "sí"/"no").

## 9. La activación en la app (parte 9j-1)

- **"Activar mi cuenta"** en la pantalla de inicio de sesión abre UX-001 (`ActivationScreen`), con "Paso 1 de 5" y "Activa tu cuenta" (09 F-01). "Ya tengo cuenta" regresa al inicio de sesión.
- **El código y el número** se teclean como vienen en la hoja (9c) o en el mensaje: el código acepta su guion y minúsculas, y Identity lo normaliza (9a). `POST {issuer}/api/activation/start` los valida (`createActivationClient`, `src/auth/activation.ts`).
  - Si salió un OTP, la pantalla dice a dónde: "al celular terminado en 21" o "a a•••@example.com", con la máscara que da Identity (9d-1). El campo de 6 dígitos usa `textContentType="oneTimeCode"` y `autoComplete="sms-otp"`, acepta lo pegado y descarta lo que no es dígito. "Reenviar código" se habilita a los 60 s con su cuenta regresiva y vuelve a llamar a `start`.
  - `POST …/verify-otp` devuelve el boleto verificado. Sin OTP (una cuenta sin canal, 9d-1), `start` ya lo devuelve verificado y la pantalla pasa directo.
- **La contraseña** se crea en "Activa tu cuenta" de Identity (9d-3): la app abre la autorización OIDC con PKCE de siempre en el navegador del sistema, con `login_hint=activation:{boleto}` (`Session.signIn(loginHint)`). El código de autorización vuelve con la sesión, como en el inicio de sesión (05 §8.4 paso 3).
  - Si la persona cierra el navegador o la página no abre, la pantalla se queda en ese paso con "Crear mi contraseña" para intentarlo otra vez: el boleto dura 15 minutos, y la pantalla lo dice.
  - **"Volver a escribir el código"**, en el paso del OTP y en el de la contraseña, regresa al primer paso con el código y el número como se teclearon. Sirve cuando el boleto venció (Identity vuelve a mostrar la página sin boleto y la app no puede saberlo), cuando el OTP fue a un canal que ya no es de la persona o cuando el navegador nunca abrió. Volver a pulsar "Continuar" pide un boleto nuevo.
- **Los errores** se anuncian (`accessibilityLiveRegion`): un código o un número que no sirven reciben el mismo mensaje, sin decir cuál falló ni por qué (422, SEC-027); un OTP que no sirve tiene su propio mensaje; demasiados intentos (429) piden esperar; cualquier otra falla, una red caída incluida, dice "Necesitas conexión para activar tu cuenta.".
- **El MINOR de la parte 9f-1** (Eduard0corona/ChecadorDigital#201): la prueba de los repetidos dentro del archivo ya no lleva el prefijo `RF_ADM_007_CA2_`. CA2 pide que importar dos veces el mismo archivo no duplique trabajadores, y eso solo lo prueba la confirmación contra SQL Server. Si la prueba lo llevara, el gate TST-090 daría CA2 por cubierto antes de tiempo. `RF_ADM_007_CA2_` queda para la prueba de integración de 9g, que importará el mismo archivo dos veces; hasta entonces RF-ADM-007 no entra a `tools/gates/implemented-rf.txt`.

### Decisiones y `SUPUESTO:` (parte 9j-1)

- `SUPUESTO:` UX-001 pide también el número de empleado. El código solo no identifica al trabajador: su hash lleva el número (9a), y la hoja impresa trae los dos (9c).
- `SUPUESTO:` un mismo mensaje para el código vencido, el usado, el incorrecto o el de un trabajador dado de baja, en lugar de los mensajes por estado de UX-001: Identity responde igual en todos los casos (SEC-027). Por lo mismo, la pantalla no dice cuántos intentos quedan ("Te quedan 3 intentos").
- `SUPUESTO:` sin el logotipo de la empresa en el paso 1: antes de activar no hay sesión ni empresa conocida, y mostrarlo exigiría una lectura anónima por código.
- `SUPUESTO:` al terminar, la app muestra la sesión activa. Los pasos 2 a 5 de F-01 (aviso, convenio, permisos y foto, listo) llegan con sus bloques; el método de acceso de la activación es la contraseña (9d-3), y la passkey de la app queda para después.
- `SUPUESTO:` la app sin configuración de servidor no muestra "Activar mi cuenta" (`activation: null`), igual que el inicio de sesión.

### Trazabilidad (parte 9j-1)

- RF-ADM-008 CA1 y UX-001 (código y número, OTP enviado al celular, "Reenviar código" a los 60 s, el boleto verificado como `login_hint` y la sesión activa): `app.test.tsx` › "RF_ADM_008_CA1 checks the code and the number, verifies the password sent to the mobile and opens the page of the password with the verified ticket".
- UX-001 (OTP al correo, sin OTP, errores 422/429/red, OTP incorrecto sin contar intentos, navegador cerrado, volver al código desde la contraseña o el OTP, "Ya tengo cuenta"): el resto del `describe` "UX-001…" de `app.test.tsx`.
- 05 §8.4 y ADR-IMP-005 (las rutas, el cuerpo JSON sin caché, el QR `JACT1:{código}:{número}` para 9j-2, el `login_hint`): `activation.test.ts` y `oidc.test.ts` › "sends the activation of an account to the authorization as its login_hint (9d-3, 9j-1)".

### Cambios a docs propuestos (parte 9j-1)

- 09 UX-001: el campo "Número de empleado", el mensaje único de SEC-027 en lugar de los mensajes por estado y de "Te quedan 3 intentos", y el paso 1 sin logotipo.
- 09 UX-001 "Notas": el OTP vive en la app con la API JSON de Identity (05 §8.4, 07 API-Session, ADR-IMP-005), no en la página alojada; la página alojada es la de la contraseña.

## 10. Escanear la hoja impresa (parte 9j-2)

- **"Escanear código impreso"** en el paso del código (UX-001) abre `InvitationQrScanner`. Lee el QR de la hoja de 9c (`JACT1:{código}:{número}`, `parseInvitationQr` de 9j-1), llena el código y el número, y empieza la activación como si la persona los hubiera tecleado.
- **El permiso se pide en contexto** (09 F-01): primero la pantalla dice para qué es la cámara ("Solo la usa en esta pantalla y no guarda fotos"), y solo "Permitir la cámara" le pregunta al sistema.
  - Si la persona dice que no, la cámara no se muestra y "Escribir el código" regresa al campo: la cámara nunca es una barrera.
  - Si la negó para siempre, la pantalla lo dice y ofrece "Abrir Ajustes". Al volver a la app, el permiso se lee otra vez.
- **El escáner** es el del sistema que trae `expo-camera` (`CameraView` con `barcodeTypes: ['qr']`), sin biblioteca propia. Solo la primera hoja leída cuenta, aunque el escáner la reporte varias veces. Un QR que no es de una hoja dice "Ese código QR no es de una hoja de activación de Jornada." y sigue leyendo.
- **Permisos de la app** (TST-077): `android.permission.CAMERA` entra a `ALLOWED_ANDROID_PERMISSIONS` con su justificación. El *plugin* de `expo-camera` va sin micrófono (`microphonePermission: false`, `recordAudioAndroid: false`), así que ni `NSMicrophoneUsageDescription` ni `RECORD_AUDIO` llegan a la configuración resuelta. `check:permissions` lo comprueba contra la configuración real.
- **Dependencia nueva:** `expo-camera` ~58.0.14 (MIT, la del SDK 58, publicada el 28-oct-2026). Su única dependencia, `barcode-detector` (MIT), es el *polyfill* de su variante web, que la app no construye. Queda fija en 3.2.4 con `overrides` porque 3.2.5 tenía 11 días; las dos se justifican en `pnpm-workspace.yaml`.

### Decisiones y `SUPUESTO:` (parte 9j-2)

- `SUPUESTO:` el QR leído empieza la activación de inmediato, sin pedir "Continuar": es lo mismo que teclear los dos datos y oprimir el botón, y la persona ve el siguiente paso (el OTP) o el error en la misma pantalla.
- `SUPUESTO:` el texto del permiso de iOS (`NSCameraUsageDescription`) habla solo del QR. Cuando llegue la foto de evidencia (D27), su bloque lo amplía.
- `SUPUESTO:` el enlace universal `…/activar/{código}` de UX-001 queda fuera de esta parte. Ese enlace solo trae el código y no el número, así que la pantalla tendría que pedir el número de todos modos; además necesita el dominio de la app.

### Trazabilidad (parte 9j-2)

- RF-ADM-008 CA1 y UX-001 "Escanear código impreso" (para qué es la cámara, el permiso pedido solo al oprimir, un QR ajeno, la hoja leída una sola vez y la activación con su código y número): `app.test.tsx` › "RF_ADM_008_CA1 says what the camera is for, asks for it only then, and starts the activation with the code and the number of the QR".
- El permiso ya dado, negado o negado para siempre (con "Abrir Ajustes" y "Escribir el código"): el resto del `describe` "UX-001, the QR of the printed sheet" de `app.test.tsx`.
- TST-077 (la cámara permitida y justificada; sin micrófono): `permissions.test.ts` y `check:permissions` en el CI.

### Cambios a docs propuestos (parte 9j-2)

- 09 UX-001: el QR de la hoja lleva el código y el número (`JACT1:{código}:{número}`), y leerlo empieza la activación sin "Continuar".
- 09 UX-001 "Notas": el enlace universal `…/activar/{código}` necesita el número de empleado o un QR con los dos datos; se define cuando exista el dominio de la app.

## 11. Quién no ha activado (parte 9i-1)

- **La página "Invitaciones"** (`/personas/invitaciones`, `InvitationsPage`, con `Organization.Manage`) es la pestaña "Activación" de UX-077. Se llega desde Personas con el botón "Invitaciones", junto a "Nuevo trabajador".
- **Lo que muestra por omisión** es la lista de RF-ADM-008 CA2: las invitaciones sin activar enviadas hace 3 días o más, la más antigua primero (el orden de `GET /invitations`, 9b), de 200 en 200 con "Cargar más". Cada fila lleva el nombre (con enlace a su ficha), el estado, el tiempo sin activar en días completos, el medio, cuándo se envió, cuándo vence y cuántos recordatorios lleva.
- **Los filtros** son el estado (sin activar, vencidas, activadas, canceladas o todas) y los días desde el envío (cualquier día, 3, 7, 14 o 30 o más). Van tal cual a la API (`status` y `olderThanDays`), que respeta el alcance de la persona y nunca devuelve un código. Sin resultados, la página dice quién aparecería ahí o, con otros filtros, que nada coincide.
- **Volver a imprimir**: se puede elegir una invitación sin activar o vencida, una por una o con "Elegir a todos (n)" sobre las que hay en pantalla. "Volver a imprimir" lleva a los elegidos a la página de las hojas de 9c, que avisa que las hojas nuevas anulan las anteriores y emite los códigos solo con su botón. Una invitación activada o cancelada dice "No aplica": la activada ya no hace falta y la cancelada ya fue reemplazada. Se imprimen hasta 100 a la vez, como en Personas.
- **Los días** se cuentan con el reloj del servidor (`serverNow`, el encabezado `Date` de la API), el mismo que responde `olderThanDays`. Así, la fila y el filtro no se contradicen aunque el reloj del equipo esté mal.

### Decisiones y `SUPUESTO:` (parte 9i-1)

- `SUPUESTO:` la pestaña "Activación" de UX-077 es una página propia con su dirección, enlazada desde Personas, y no una pestaña dentro de la lista. Así se puede guardar y compartir, y la lista de trabajadores no carga dos tablas.
- `SUPUESTO:` mientras no haya correo (9e) ni SMS (9k), "Reenviar a todos (30)" de UX-077 se cumple volviendo a imprimir: hoy todas las invitaciones son impresas. Cuando llegue 9e, la página agrega "Reenviar" para las de correo, con `POST /invitations/resend`.
- `SUPUESTO:` el filtro de días ofrece 0, 3, 7, 14 y 30 en lugar de un número libre. La API acepta de 0 a 366, y una lista corta basta para "sin activar después de N días" (RF-ADM-008) sin validar lo que se teclea.
- `SUPUESTO:` el embudo de UX-077 (invitados → abrieron → activos) queda fuera: la invitación no registra cuándo se abrió. Se propone medirlo con el inicio de la activación de 9d-1 (el boleto), sin datos personales.

### Trazabilidad (parte 9i-1)

- RF-ADM-008 CA2 (la lista de sin activar a los 3 días y volver a imprimir en lote): `People.test.tsx` › "RF-ADM-008 CA2, the invitations without activation" (`RF_ADM_008_CA2_lists_who_has_not_activated_after_3_days…` y `RF_ADM_008_CA2_filters_by_status_and_days…`), más "Cargar más" con la selección conservada, el error con reintento y el permiso.
- TST-111 de punta a punta, con axe en la página: `web-admin.spec.ts`, paso 7 (la invitación recién impresa aparece con "0 días" y se puede elegir).

### Cambios a docs propuestos (parte 9i-1)

- 09 UX-077: la pestaña "Activación" es la página `/personas/invitaciones`. Mientras solo haya invitaciones impresas, "Reenviar a todos" es "Elegir a todos" y "Volver a imprimir". El embudo espera a que se registre quién abrió la invitación.
- 02 RF-ADM-008: "sin activar después de N días" se filtra con N = 3, 7, 14 o 30.

## 12. La cuenta de cada trabajador (parte 9i-2)

- **`GET /employees`** agrega `invitation` a cada trabajador: `{ status, sentAt }` de la invitación que dice cómo va su cuenta, o `null` si nunca se le invitó.
  - Esa invitación es la activada si la hay; si no, la abierta (un trabajador tiene una a la vez); si no, la última enviada.
  - Una enviada cuyo código ya venció se lee `Expired`, igual que en `GET /invitations`, porque nada escribe ese estado.
  - Nunca lleva el código, el medio ni a dónde se envió.
  - Se leen con una consulta por página, acotada a los trabajadores de esa página (≤ 200).
- **La columna "Cuenta"** en Personas (UX-077). Se revisa en este orden y gana lo primero que aplique:
  1. "Baja" si el trabajador tiene la baja;
  2. "Sin cuenta (kiosco)" si marca solo en kiosco;
  3. "Sin invitar" si nunca se le invitó;
  4. si no, según su invitación: "Activa", "Invitación enviada", "Sin activar, n días" (a partir de 3 días completos por el reloj del servidor, como el filtro de la página de invitaciones), "Invitación vencida" o "Invitación cancelada".
- **Quien ya activó no se elige para imprimir**: su fila dice "No aplica", igual que quien marca solo en kiosco. La API ya lo rechazaba con `AccountActivated`, pero la lista no lo sabía.
- El umbral de 3 días es `LATE_AFTER_DAYS`, compartido con el filtro por omisión de la página de invitaciones (RF-ADM-008 CA2). No es un parámetro legal.

### Decisiones y `SUPUESTO:` (parte 9i-2)

- `SUPUESTO:` el estado de la cuenta se deduce de la invitación, no de la membresía de Identity. Organización no lee `[identity]`, y `MembershipActivatedV1` (9d-4) ya deja la invitación en `Activated`. Una cuenta creada sin invitación (el primer TenantAdmin, RF-PLT-001) no es de un trabajador, así que no aparece en la lista.
- `SUPUESTO:` "Baja" gana sobre el estado de la invitación, como en UX-077: quien tiene la baja ya no entra a la app (RF-ADM-015).
- `SUPUESTO:` la columna va al final de la tabla, después de "Situación". UX-077 la pone antes del convenio, que todavía no existe.

### Trazabilidad (parte 9i-2)

- RF-ADM-008 (la cuenta de cada trabajador y nada que imprimir para quien ya activó): `People.test.tsx` › "UX-077, the account of each worker (part 9i-2)" (`RF_ADM_008_shows_where_the_account_of_each_worker_stands…`) y las filas completas de `RF_ADM_006_lists_the_current_workers…`.
- La invitación de cada trabajador en `GET /employees`, sin su código: `StructureEndpointsTests.Invitations` › `RF_ADM_008_the_list_of_workers_says_where_the_invitation_of_each_one_stands_without_its_code`.
- TST-111: `web-admin.spec.ts`, paso 7 (la invitación recién impresa aparece como "Invitación enviada" en Personas).

### Cambios a docs propuestos (parte 9i-2)

- 07 `GET /employees`: cada trabajador lleva `invitation` (`status`, `sentAt`), o `null` si nunca se le invitó. Se elige la activada, si no la abierta, si no la última enviada.
- 09 UX-077 "cuenta": se agregan "Sin invitar", "Sin cuenta (kiosco)", "Invitación vencida" e "Invitación cancelada" a "Invitado / Activo / Sin activar n días / Baja".

## 13. La invitación por correo (parte 9e)

- **La bandera** es la del correo de Notificaciones (`Notifications:Email:Enabled`, D58), apagada por omisión en todos los ambientes. La API la lee con las opciones de Notificaciones, sin validarlas (solo el *worker* envía y las valida al arrancar). Para invitar por correo, la bandera tiene que estar encendida en la API y en el *worker*.
- **`POST /employees/{employeeId}/invitations`** (RF-ADM-008, 05 §8.4 paso 1; `Organization.Manage`; con `Idempotency-Key`):
  - El cuerpo es `{ "channel": "Email" }`. `Printed` es un 400 que remite a `POST /invitations/print`; `Sms` es un 422 `InvitationChannelUnavailable` hasta 9k.
  - Con el correo apagado responde 422 `InvitationChannelUnavailable` ("imprime el código de activación"); sin el acuerdo de tratamiento, 409 `DpaNotAccepted`.
  - Bloquea al trabajador (06 §1.4), exige que exista (404) y que esté en el alcance (403). Rechaza, con su `employeeId`: solo de kiosco (422 `EmployeeKioskOnly`), con baja o con la cuenta activada (409 `InvalidStateTransition`, razón `EmployeeTerminated` o `AccountActivated`), sin correo (422 `EmployeeWithoutEmail`) y con un correo de invitación enviado hace menos de 15 minutos (422 `InvitationSentRecently`).
  - Responde 202 `{ channel, employeeIds }` con `Cache-Control: no-store`, sin código. Escribe en el *outbox* `InvitationEmailRequestedV1` (el trabajador y quién pidió; solo ids) y en la auditoría `InvitationRequested` sobre el trabajador, con `{ "channel": "Email" }`.
- **`POST /invitations/resend`** (`Organization.Manage`; con `Idempotency-Key`): de 1 a 100 invitaciones, cada una una vez; todo o nada.
  - Una que no existe, también si es de otro tenant (RLS), es un 404 con su `invitationId`. Después bloquea y revisa el alcance de sus trabajadores, como arriba.
  - Ya bajo el bloqueo, rechaza con 409 `InvalidStateTransition` y el `invitationId` la que está activada (razón `AccountActivated`), ya no abierta (`InvitationRevoked`) o no enviada por correo (`InvitationNotByEmail`: la impresa se vuelve a imprimir).
  - Después aplica las mismas reglas y la misma respuesta que invitar.
- **El *worker*** (`AddOrganizationWorker`):
  - El consumidor de `InvitationEmailRequestedV1` encola `SendInvitationEmailJob` en la cola `notifications` con el tenant, el trabajador, quién pidió y el instante del mensaje. Nada más: el correo y el código todavía no existen.
  - El trabajo corre `SendInvitationEmailCommand` dentro de su tenant (`TenantJobFilter`). Bajo el bloqueo del trabajador revisa otra vez la bandera, el acuerdo y las reglas de arriba, y que ningún envío de la invitación (impresión o correo) haya llegado después del pedido: si llegó, no envía nada (`Superseded`).
  - Luego revoca los códigos abiertos y emite uno (canal `Email`, con el número de empleado vigente hoy). La invitación abierta lo sigue, con un recordatorio más, o se abre una; queda sellada con quien pidió.
  - Envía el correo por `INotificationRequests` de Notificaciones, con el código en memoria. Solo si el proveedor lo tomó (o pudo tomarlo: respuesta desconocida, o el remitente lanzó una excepción, de la que solo se registra el tipo, como en `EmailDeliveryJob`) el comando guarda el código y la invitación, y registra `InvitationSent` por el sistema, después del correo.
  - Si el proveedor no lo tomó (saturado o no disponible), todo vuelve atrás y Hangfire reintenta 3 veces (60, 300 y 900 s), cada intento con un código nuevo. Si lo rechazó, todo vuelve atrás y no se reintenta: un aviso en el registro, sin datos del trabajador.
  - Con el correo encendido, el *worker* registra la emisión de códigos con la pimienta (`AddActivationCodeIssuing`, de Key Vault, validada al arrancar, falla cerrada fuera de Development). Con el correo apagado no la necesita y su trabajo no envía ni emite nada.
- **El correo** (`ActivationEmailTemplate`, es-MX), al correo del trabajador (`org.Employee.Email`):
  - El asunto es "Activa tu cuenta de Jornada".
  - El cuerpo lleva el código `XXXX-XXXX`, cómo activarlo en la app con el número de empleado ("si no lo conoces, pídelo a Recursos Humanos"), que es personal, de un solo uso y vence en 7 días, y que no se comparte.
  - Sin nombre, número de empleado, empresa, fecha ni enlace.
  - Su única variable, `codigo`, está clasificada `Sensitive`.
- **Identity** ya trata un código de canal `Email` como prueba del correo (9d-1): no pide OTP y la cuenta queda con el correo confirmado (9d-3).
- **La web** llegó con 9e-2 (§14).
- **Sin migraciones ni tablas nuevas**: usa `org.Invitation`, `identity.ActivationCode` y el *outbox* que ya existen, y el rol del *worker* ya inserta y revoca códigos (`jornada_worker_role` es miembro de `jornada_app_role`). Revertir este PR no deja nada en la base ni en `db/security/table-classes.json`. Los mensajes `InvitationEmailRequestedV1` que queden sin procesar tras un *rollback* el *worker* no los conoce: se reintentan hasta marcarse como veneno (ADR-IMP-008) y no envían nada.

### Decisiones y `SUPUESTO:` (parte 9e)

- `SUPUESTO:` el código se genera en el trabajo del *worker*, se envía y se olvida dentro del mismo comando. Existe en claro solo en su memoria y en el correo: nunca en la respuesta guardada de la llave de idempotencia, en el *outbox*, en los argumentos del trabajo, en la auditoría ni en un registro.
- `SUPUESTO:` el correo sale **dentro** de la transacción del comando. Si el proveedor lo toma y después falla el *commit*, el trabajador recibe un código que no existe, y el reintento le envía otro. El orden contrario dejaría la invitación `Sent` sin un correo enviado.
- `SUPUESTO:` Organización le pide el correo a Notificaciones con un puerto síncrono de su contrato (`Jornada.Modules.Notifications.Contracts.NotificationRequests.INotificationRequests`, 05 §3.4), no con un evento, porque el código no puede viajar en el *outbox*. La regla R6 de las pruebas de arquitectura solo permite ese espacio de nombres.
- `SUPUESTO:` este correo es la única excepción a `ChannelContentPolicy`, que solo deja leer variables `Public` en el correo: aquí el código es el contenido. No pasa por `notif` (ni notificación, ni centro, ni fila de entrega), porque el trabajador todavía no tiene cuenta.
- `SUPUESTO:` el correo no lleva el número de empleado: el código solo no sirve sin él (§1), y el correo no junta los dos factores. El trabajador lo pide a RH si no lo sabe.
- `SUPUESTO:` sin enlace `…/activar/{código}` hasta que exista el dominio de la app (§9).
- `SUPUESTO:` con el correo apagado, invitar y reenviar responden 422 `InvitationChannelUnavailable` con un mensaje claro, no 409 ni 503: es una regla del ambiente, y la web ofrece imprimir.
- `SUPUESTO:` el límite de frecuencia es de 15 minutos por trabajador entre correos de invitación, con 422 `InvitationSentRecently`. No es un 429: 07 §1.7 no tiene política de límite para esta ruta, y un 429 exige `x-rate-limit-policy`. Dos pedidos antes de que corra el *worker* envían un solo correo: el segundo trabajo encuentra un envío posterior a su pedido. Una impresión posterior al pedido gana.
- `SUPUESTO:` reenviar una invitación impresa es un 409 `InvitationNotByEmail`; para pasarla a correo se invita por correo. El recordatorio se cuenta al enviar, no al pedir.
- `SUPUESTO:` `InvitationEmailRequestedV1` es un evento nuevo, solo con ids (R7). La auditoría agrega la acción `InvitationRequested` sobre el trabajador.

### Preguntas abiertas (parte 9e)

- `PREGUNTA ABIERTA:` ¿cómo se entera RH de un correo rechazado por el proveedor? Hoy la invitación queda como estaba y solo hay un aviso en el registro, sin datos.
- `PREGUNTA ABIERTA:` ¿15 minutos y 422 están bien para el límite por trabajador, o se define una política de 07 §1.7 con su 429?
- `PREGUNTA ABIERTA:` ¿el correo debe llevar el número de empleado para que el trabajador no tenga que pedirlo?
- `PREGUNTA ABIERTA:` ¿reenviar una invitación impresa por correo debe cambiarla de canal en lugar de rechazarla?

### Trazabilidad (parte 9e)

- RF-ADM-008, de punta a punta: `StructureEndpointsInvitationEmailTests.RF_ADM_008_an_invitation_by_email_carries_its_code_only_in_the_email_and_a_resend_revokes_the_code_before`. Cubre:
  - el 202 sin código y la llave de idempotencia (repetición y reúso con otro cuerpo);
  - el mensaje con ids y el trabajo con ids;
  - el correo con el código, el HMAC de canal `Email` e Identity sin OTP;
  - la auditoría;
  - los 15 minutos y el reenvío que revoca el código anterior;
  - el código en ninguna columna de la base, en ningún argumento ni en ningún registro.
- Pedidos repetidos e impresión posterior: `RF_ADM_008_two_requests_before_the_worker_send_one_email_and_a_print_after_a_request_stands`. La misma prueba cubre las tres razones del 409 del reenvío: `InvitationNotByEmail` (una impresa), `InvitationRevoked` y `AccountActivated` (una por correo ya cerrada). Las dos últimas las agregó el PR de corrección del MINOR de Eduard0corona/ChecadorDigital#445. Mutaciones manuales: quitar el brazo `Status: not Sent` la hace fallar (una revocada pediría un correo, 202); invertir los dos primeros brazos ni siquiera compila (CS8510, patrón inalcanzable).
- Fallas del proveedor: `RF_ADM_008_an_email_refused_or_not_taken_by_the_provider_leaves_the_invitation_and_its_codes_as_they_were`.
- SEC-029 y SEC-002 (permisos, alcance, otro tenant) y las reglas del trabajador: `RF_ADM_008_SEC_029_inviting_by_email_needs_Organization_Manage_stays_in_the_scope_and_tenant_and_asks_for_workers_who_can_receive_it`. El generador TST-050 cubre las dos rutas nuevas, con el correo encendido en su API.
- D58: `RF_ADM_008_with_email_off_the_API_invites_nobody_by_email_and_the_job_sends_and_issues_nothing` y `HostsSmokeTests.The_worker_sends_no_email_by_default_and_with_email_on_composes_the_sender_of_acs_with_its_managed_identity_and_the_job` (ampliada).
- PRV-029 (contenido mínimo; ni la dirección ni el código en un registro): `ActivationEmailTemplateTests` y `EmailNotificationRequestsTests`.
- Unitarias de Organización: `InvitationEmailTests` (validadores, argumentos del trabajo, reintentos, puerto sin correo).
- Mutaciones manuales, cada una revertida. Detectadas:
  - quitar la bandera en la API;
  - quitar el `Superseded`;
  - tomar `Throttled` como enviado;
  - quitar el alcance;
  - escribir el código en la auditoría;
  - no revocar los códigos abiertos;
  - quitar los 15 minutos;
  - ignorar la bandera en el puerto de Notificaciones;
  - dejar salir del puerto la excepción del remitente.

  La comprobación de forma canónica en la plantilla resultó redundante (`ActivationCodes.Display` ya la hace) y se quitó.

### Cambios a docs propuestos (parte 9e)

- 07 (tabla de Organización):
  - `POST /employees/{employeeId}/invitations` con cuerpo `{ channel }`, y `POST /invitations/resend` con `{ invitationIds }` (1 a 100). Las dos responden 202 `{ channel, employeeIds }` sin código.
  - Los códigos `InvitationChannelUnavailable`, `EmployeeWithoutEmail` e `InvitationSentRecently` (422), y las razones `InvitationRevoked` e `InvitationNotByEmail` (409).
- 07 §5.2: el evento `InvitationEmailRequestedV1` (`EmployeeId`, `RequestedBy`), de Organización para su propio *worker*.
- 05 §8.4 paso 1: el código se genera al enviar el correo, en el *worker*. El correo lleva el código y no el número de empleado. Hay un correo de invitación cada 15 minutos por trabajador como máximo.
- 05 §3.4: el puerto `INotificationRequests` de Notificaciones para los correos que no son notificaciones de una cuenta.
- 09 UX-077: "Reenviar" por correo llega con 9e-2.

## 14. Invitar y reenviar por correo en la web (parte 9e-2)

- **"Invitar por correo" en la ficha** (UX-078, `PersonPage`): un botón bajo el nombre y el número.
  - Aparece para un trabajador activo que no marca solo en kiosco, con su relación vigente, sin baja registrada (tampoco con fecha posterior, como en §13) y con correo en sus datos.
  - Sin correo, en su lugar la ficha dice "No tiene correo en sus datos: agrégalo en Datos para invitarlo por correo, o imprime su invitación desde Personas."
  - Con la respuesta se vuelven a leer la ficha, la lista de trabajadores y las invitaciones.
- **"Invitar por correo" en Personas** (UX-077, `PeoplePage`): una columna al final, después de "Cuenta" (§12).
  - Lleva el botón "Invitar" en cada trabajador que puede recibir una invitación, con la misma regla que imprimir (`canInvite`), y "No aplica" en los demás: con baja, solo de kiosco o con la cuenta activa.
  - Su nombre accesible es "Invitar por correo a {nombre}", que empieza con las palabras visibles (WCAG 2.5.3).
  - Es uno por uno, porque la API invita a un trabajador por pedido.
- **"Reenviar" en Invitaciones** (9i-1, `InvitationsPage`):
  - Una columna "Reenviar por correo" al final, con "Reenviar" en cada invitación por correo sin activar o vencida, y "No aplica" en las demás (impresas, activadas y canceladas).
  - Junto a "Elegir a todos (n)", el botón "Reenviar por correo a todos (n)" con las invitaciones por correo de la página, en un solo `POST /invitations/resend`.
  - Se reenvían hasta 100 a la vez, como admite la API. Con más, el botón queda deshabilitado y la página dice "Se reenvían hasta 100 a la vez: filtra por más días para ver menos."
- **Cada envío se confirma antes** (`ConfirmDialog`), porque revoca el código abierto del trabajador.
  - Ficha y Personas: "¿Invitar por correo a {nombre}?", con "Le enviaremos un correo, a la dirección de sus datos, con un código de activación nuevo, personal y de un solo uso, que vence en 7 días. Si tenía otra invitación sin activar, ese código deja de servir." y el botón "Enviar invitación".
  - Invitaciones: "¿Reenviar por correo la invitación de {nombre}?" o "¿Reenviar por correo {n} invitaciones?", con "Reenviar invitación" o "Reenviar {n} invitaciones".
  - El diálogo se cierra con cualquier respuesta de la API, y el foco vuelve al botón que lo abrió.
- **El resultado se anuncia en una región viva**: un `role="status"` llamado "Resultado del envío por correo", que existe desde la primera confirmación para que un lector de pantalla lo anuncie. Las fallas van en un `role="alert"`.
  - El éxito nombra a quién se pidió el correo, nunca un código. La API responde 202 `{ channel, employeeIds }` sin él (§13), así que la web nunca lo tiene.
  - Para una invitación: "Listo: pedimos el correo de invitación de {nombre}. Debería llegarle en unos minutos."
  - Para un reenvío: "Listo: pedimos reenviar por correo la invitación de {nombre}. Debería llegarle en unos minutos, con un código nuevo."
  - Para varios: "Listo: pedimos reenviar por correo {n} invitaciones. Cada correo debería llegar en unos minutos, con un código nuevo."
- **La llave de idempotencia** (`useIdempotencyKey`, 07 §1.4) es una por cuerpo: `{ invite: employeeId, channel }` o `{ resend: invitationIds }`.
  - Se conserva solo cuando el pedido pudo llegar (sin conexión o 5xx) o sigue en curso (409 `Conflict` con `Retry-After`). "Intentar de nuevo" manda el mismo cuerpo con la misma llave, y volver a pedir lo mismo también la reusa.
  - Un 409 `Conflict` sin `Retry-After` significa que la misma llave ya se aplicó. Se lee como hecho: "Ya se había pedido el correo, pero su respuesta se perdió. Mostramos los datos al día."
  - Cualquier otra respuesta es final, y el siguiente pedido lleva otra llave.
- **Los errores se leen por su código y su razón, nunca por el texto de la API** (`emailFailure`).
  - El nombre del trabajador sale del pedido, buscando el `employeeId` o el `invitationId` del problema. Si el problema no lo trae, el texto dice "uno de los trabajadores".
  - "Vuelve a leer" en la tabla significa la ficha, `GET /employees` y `GET /invitations`.

| Respuesta de la API | Lo que dice la página | Vuelve a leer |
| --- | --- | --- |
| 422 `InvitationChannelUnavailable` (D58) | "No se envió: el envío por correo todavía no está disponible. Imprime la invitación: …", con el enlace "Imprimir su invitación" (o "sus invitaciones") a las hojas de 9c con los mismos trabajadores | sí |
| 422 `EmployeeWithoutEmail`, `InvitationSentRecently`, `EmployeeKioskOnly` | Que {nombre} no tiene correo, que recibió un correo hace unos minutos o que marca solo en el kiosco | sí |
| 409 `InvalidStateTransition`: `AccountActivated`, `EmployeeTerminated`, `InvitationRevoked`, `InvitationNotByEmail` | Que ya activó, que tiene la baja, que la invitación ya no está abierta o que no salió por correo. Con otra razón: "la invitación cambió mientras tanto" | sí |
| 409 `DpaNotAccepted` | El aviso del acuerdo de tratamiento (`DpaNotAcceptedNotice`) | sí |
| 403, 404 | Que está fuera de tu alcance o no tienes permiso; que ya no existe | sí |
| 400 | "No se envió: la solicitud no es válida. Recarga la página e intenta de nuevo.", con el código de soporte | sí |
| 401 | `ReauthNotice` con `sessionEnded`: "Tu sesión terminó", "No se pidió el correo: tu sesión terminó. Vuelve a entrar; regresarás a esta página." y "Volver a entrar", que lleva a una entrada simple. Con `ReauthenticationRequired`: "Confirma tu identidad", "…tu confirmación de identidad venció. Confírmala y vuelve a pedirlo." y "Confirmar mi identidad" | **no** |
| Sin conexión, 5xx | "No sabemos si se pidió: …", con "Intentar de nuevo"; el 5xx, con el código de soporte | no (la llave sigue) |
| 409 `Conflict` con `Retry-After` | "Todavía se está procesando. Intenta de nuevo en unos segundos.", con "Intentar de nuevo" | no (la llave sigue) |
| Cualquier otra | "No se envió. Intenta de nuevo más tarde.", con el código de soporte | sí |

- **El permiso**: las tres páginas ya piden `Organization.Manage` (`RequirePermission`), y quien no lo tiene ve "Sin acceso" y ningún botón. La API decide lo mismo por su cuenta (SEC-029, §13); la web solo deja de mostrar lo que no se puede hacer.
- **La bitácora** (UX-076): `InvitationRequested` se lee "Invitación por correo pedida", también en un reenvío, porque la API registra la misma acción (§13).
  - El alcance `{ "channel": "Email" }` se muestra como "Canal" con el valor tal como lo registró la API, igual que los demás valores del alcance.
- **Sin cambios fuera de la web y sus textos**: la API, el cliente generado, la base y los paquetes quedan igual.
  - `invitationsInvite` e `invitationsResend` ya estaban generadas.
  - `openapi/v1.json` no cambia.
- **Corrección 9e-3 (este PR; MINOR de la revisión de Eduard0corona/ChecadorDigital#467): el foco al reintentar (WCAG 2.4.3).** "Intentar de nuevo" vive en la falla que reintenta, que se borra al empezar el pedido para que cada respuesta se anuncie una vez y de nuevo, y el foco caía a `<body>`.
  - Ahora el botón lleva antes el foco a la región del resultado (`tabIndex={-1}` en `useEmailInvitations`, `EmailInvitations.tsx`), que sigue ahí durante el pedido y con su respuesta. Está vacía al recibirlo (la falla se dice en su alerta), así que no anuncia el resultado dos veces.
  - Lo mismo en las hojas de 9c (`InvitationSheetsPage.tsx`): "Reintentar" lleva el foco al título de la página y, con las hojas listas, al título de las hojas (09 §8.2).
  - Pruebas: "keeps the focus in the result while the same request goes again and once it is answered, and says each answer anew" (`EmailInvitations.test.tsx`) y "keeps the focus on the title while a failed print is tried again, and takes it to the title of the sheets once they are ready" (`People.test.tsx`). Las cinco mutaciones fallan: sin mover el foco en cada página, sin `tabIndex`, sin borrar el resultado al reintentar y sin el foco en las hojas listas.

### Decisiones y `SUPUESTO:` (parte 9e-2)

- `SUPUESTO:` en Personas se invita por correo uno por uno, con un botón en cada fila.
  - UX-077 pide "acciones masivas: invitar", pero `POST /employees/{employeeId}/invitations` invita a un trabajador por pedido.
  - La web no encadena pedidos para simular un lote, cada uno con su llave, su confirmación y su error.
  - La selección de la lista sigue siendo para imprimir (9c). Ver la pregunta 5.
- `SUPUESTO:` el botón se muestra aunque el correo esté apagado (D58).
  - Ningún dato de la API dice si el canal está disponible: no está en la sesión ni en otra ruta de `openapi/v1.json`, y no se inventa uno.
  - El 422 `InvitationChannelUnavailable` se dice en palabras y ofrece imprimir, sin romper la página. Ver la pregunta 6.
- `SUPUESTO:` en Invitaciones, el "Reenviar a todos (30)" de UX-077 es "Reenviar por correo a todos (n)".
  - Cubre las invitaciones por correo que muestra la página, hasta 100, en un pedido de todo o nada, como la API.
  - Las impresas se siguen volviendo a imprimir con "Elegir a todos (n)" (9i-1).
  - La selección es solo para imprimir: sus casillas no cambian, porque las usa `web-admin.spec.ts`. Ver la pregunta 7.
- `SUPUESTO:` la ficha ofrece "Invitar por correo" con las reglas de la API que puede saber: activo, no solo de kiosco, relación vigente sin baja (tampoco con fecha posterior) y con correo.
  - No sabe si la cuenta ya está activa, porque `GET /employees/{id}` no trae la invitación. Ese caso es el 409 `AccountActivated`, dicho en palabras.
  - En Personas, la lista no trae el correo: el botón sigue la regla de imprimir, y el 422 `EmployeeWithoutEmail` se dice en palabras.
- `SUPUESTO:` cada envío se confirma antes, porque revoca el código abierto: el *worker* revoca y emite uno nuevo (§13). El diálogo lo dice.
- `SUPUESTO:` el éxito dice "Debería llegarle en unos minutos", no que llegó. La API solo pide el envío, y un correo que el proveedor rechaza no llega (primera pregunta de §13).
- `SUPUESTO:` el texto de `InvitationSentRecently` dice "hace unos minutos", sin el número 15: el límite es de la API y puede cambiar (segunda pregunta de §13).
- `SUPUESTO:` un 401 sigue el patrón de 22e-1 (Eduard0corona/ChecadorDigital#462): `ReauthNotice` y nada se vuelve a leer.
  - Con la sesión terminada, esas lecturas también responderían 401 (el arreglo `12cce358` de `CorrectionActions.tsx`).
  - Como en UX-023 (`MyCorrectionPage`), una sesión que terminó va a una entrada simple (`sessionEnded`, 09 §2.5 "Sesión vencida"). Solo `ReauthenticationRequired` va a la entrada que confirma la identidad.
  - Las dos rutas no piden `x-reauth`. Si la API respondiera `ReauthenticationRequired`, la página pide confirmar la identidad.
- `SUPUESTO:` `InvitationRequested` se llama "Invitación por correo pedida", y el reenvío no tiene otro nombre porque la API registra la misma acción.
  - El valor `Email` del alcance no se traduce, como ningún valor del alcance: la bitácora muestra lo que se registró.
- `SUPUESTO:` sin E2E nuevo; el paso era opcional.
  - Pide SQL Server en Docker, el migrador y los dos *hosts* de .NET para mostrar un 422 que las pruebas de Vitest ya cubren contra el cliente generado. Además, en este equipo otra corrida de .NET usaba Docker.
  - El paso 7 de `web-admin.spec.ts` ya pasa axe por Personas con la columna nueva ("Invitar" en cada fila) y por Invitaciones con "Reenviar por correo", así que CI las revisa.

### Preguntas abiertas (parte 9e-2)

Las cuatro de §13 no llevan número; estas siguen la cuenta desde ellas.

- `PREGUNTA ABIERTA:` (5) ¿hace falta invitar por correo en lote desde Personas (UX-077, "acciones masivas: invitar")? Pediría en 07 una ruta de lote, como `POST /invitations/print`; hoy es uno por uno.
- `PREGUNTA ABIERTA:` (6) ¿debe la API decir si el correo está disponible, por ejemplo en la sesión, para que la web no ofrezca "Invitar por correo" ni "Reenviar" mientras D58 lo tenga apagado? Hoy se ofrecen, y el 422 se explica con la alternativa de imprimir.
- `PREGUNTA ABIERTA:` (7) el reenvío en lote es de todo o nada: una invitación con un correo de hace menos de 15 minutos, o que cambió, detiene a las demás. ¿Debe la API enviar las que puede y decir cuáles no, o debe la web dejar elegir cuáles reenviar? Hoy la página nombra a quien detuvo el lote, y las demás se reenvían una por una.

### Trazabilidad (parte 9e-2)

- RF-ADM-008, invitar y reenviar por correo desde la web, **sin acreditarlo**: el requisito no queda completo, porque faltan el SMS (9k), el embudo y la importación (9f-2 y 9g). Por eso no entra en `tools/gates/implemented-rf.txt` y los nombres de prueba no llevan ids de CA.
  - `EmailInvitations.test.tsx` › "UX-078, "Invitar por correo" in the record (BLK-F1-009 part 9e-2)", 13 pruebas:
    - el éxito con su llave y sin código, y cancelar;
    - el 422 de D58 con el enlace a imprimir;
    - el reintento con la misma llave (sin conexión, 503 y en curso) y la respuesta perdida;
    - el foco en el resultado mientras se reintenta y con la respuesta (9e-3);
    - los dos 401, cada uno con su entrada;
    - los 409, el 403 y el 404, con la ficha leída de nuevo;
    - el 400 con su código de soporte y `DpaNotAccepted`;
    - sin correo, solo de kiosco o con baja;
    - "Sin acceso".
  - "UX-077, "Invitar por correo" in the list of the workers (BLK-F1-009 part 9e-2)", 3 pruebas: la columna y su nombre accesible (WCAG 2.5.3), los cuatro 422 en palabras, y "Sin acceso".
  - "UX-077, "Reenviar" in the invitations (BLK-F1-009 part 9e-2)", 6 pruebas:
    - reenviar una;
    - las tres razones del 409, con el nombre por `invitationId`;
    - "Reenviar por correo a todos": el 422 nombrado por `employeeId` y el éxito con las invitaciones en el orden de la página;
    - D58 con imprimir;
    - el límite de 100;
    - nada que reenviar sin invitaciones por correo.
  - `emailInvitation.test.ts`, 6 pruebas:
    - cada respuesta leída por su código y su razón;
    - cuándo se conserva la llave y cuándo se vuelve a leer;
    - el cuerpo de la llave;
    - el trabajador encontrado por su id;
    - quién puede recibir o reenviar.
- UX-076: `AuditLog.test.tsx` › "names the request of an invitation by e-mail in words, on the worker, with its channel (BLK-F1-009 part 9e-2)", y `actionLabel` en `auditLog.test.ts`.
- UX-077 (§12): en `People.test.tsx`, las filas completas llevan la columna nueva y "Cuenta" pasa a ser la penúltima.
- Mutaciones manuales, cada una revertida. Las once fueron detectadas; entre paréntesis, cuántas pruebas fallaron.
  - otra llave en el reintento, por volver a crearla siempre (1);
  - el 422 `InvitationChannelUnavailable` como error genérico (4);
  - volver a leer después de un 401 (1);
  - intercambiar las razones `InvitationRevoked` e `InvitationNotByEmail` (2);
  - reenviar por correo una invitación impresa, con `canResend` sin el canal (5);
  - quitar `InvitationRequested` de las acciones conocidas de la bitácora (2);
  - el resultado fuera de la región viva, sin `role="status"` (6);
  - ofrecer invitar a quien tiene una baja con fecha posterior (2);
  - el pedido sin `Idempotency-Key` (2);
  - en un lote, nombrar al primer trabajador en lugar del que trae el problema (2);
  - llevar una sesión que terminó a confirmar la identidad, sin `sessionEnded` (1).

### Cambios a docs propuestos (parte 9e-2)

- 09 UX-077, Personas: "Invitar por correo" es una acción por trabajador (la columna "Invitar por correo"), no masiva, mientras 07 no tenga una ruta de lote (pregunta 5).
- 09 UX-077, pestaña "Activación":
  - "Reenviar a todos (n)" reenvía por correo las invitaciones por correo de la página, hasta 100.
  - Cada invitación tiene su propio "Reenviar".
  - Las impresas se vuelven a imprimir.
- 09 UX-078: el botón "Invitar por correo" en la ficha, con su confirmación (revoca el código anterior), y la indicación de agregar el correo cuando falta.
- 09 UX-076: el nombre "Invitación por correo pedida" para `InvitationRequested`, que también registra los reenvíos.

### Comandos (parte 9e-2)

```bash
export PATH=/opt/node24/bin:$PATH
pnpm install --frozen-lockfile
pnpm -r typecheck && pnpm -r lint && pnpm format:check && pnpm -r test
pnpm --filter @jornada/web exec vitest run src/pages/people src/pages/audit
```

### Rollback (parte 9e-2)

- Revertir el PR. Cambian solo la web y sus textos: sin migraciones y sin cambios en la API, en `openapi/v1.json` ni en el cliente generado.
- Tras revertir, la web deja de ofrecer el correo, y la bitácora muestra `InvitationRequested` con el nombre de la API.
- Los correos ya pedidos los envía el *worker* igual, si la bandera está encendida.

## 15. El esquema de la importación y la subida del archivo (parte 9f-2a)

Primera de las tres partes de 9f-2 (§ plan, punto 6). Las preguntas (8), (9) y (10) de esta parte las resolvió el dueño en el comentario 8066714140 del PR Eduard0corona/ChecadorDigital#533 (abajo, "Resolución del dueño sobre las preguntas 8 a 10"), y esta parte ya la aplica. Con D57 (opción B), el archivo se sube por la API en un solo `POST /imports` en `multipart/form-data`, leído en *streaming*, sin SAS ni contenedor `staging` (07 §1.11, ADR-009). El trabajo queda en `Uploaded`. La validación (9f-2b) y el mantenimiento (9f-2c) llegan después.

### Qué se construyó

- **Esquema** (06 ENT-ImportJob y ENT-ImportJobRow; migración `Imports` de Organización, solo de expansión):
  - `org.ImportJob` y `org.ImportJobRow` con sus columnas, sus índices y CHECK para cada enumeración (tipo, estado, modo de confirmación y estado de fila). Los conteos nunca son negativos, `RowJson` y `ErrorsJson` deben ser JSON, y `BlobPath` es exactamente `{tenant}/{uuid}` en minúsculas bajo el prefijo de su tenant.
  - Tres tablas de control: `org.ImportUpload` (la reserva de cada subida, con su *lease*), `org.ImportReceipt` (el recibo de un archivo, que sobrevive al trabajo) y `org.ImportAdmissionCounter` (la secuencia de admisión).
  - Un solo trabajo vivo y un solo recibo por archivo en cada tenant (índices únicos filtrados).
  - Las cinco tablas tienen `TenantId`, RLS con `SESSION_CONTEXT` por introspección (`db/security/table-classes.json`) y filtro de EF.
  - `org.ImportReceipt` es `AppendOnly` de vida limitada (06 §5.1; revisión, comentario 5055208026). La aplicación tiene `SELECT` e `INSERT`, con `DENY UPDATE, DELETE`. El trigger `INSTEAD OF UPDATE, DELETE` admite además el modo `Retention`, solo desde un procedimiento firmado de `retention`.
- **Idempotencia de la subida** (07 §1.4, D57; migración `UploadIdempotencyLease` de la API, solo de expansión):
  - `api.IdempotencyRecord.RequestHash` acepta nulo mientras la clave está reservada. Se agrega `LeaseUntilUtc`, y `CK_IdempotencyRecord_RequestHash` limita el nulo a una solicitud en curso.
  - `IUploadIdempotencyKeys` reserva la clave antes de leer el cuerpo y la renueva mientras llega el archivo. Al final la confirma con `RequestHash` (SHA-256 del JCS de `{operation:"Imports_Create",userId,kind,fileSha256}`) y la respuesta, o la libera.
  - Una clave en curso responde 409 con `Retry-After`. Una confirmada responde con su réplica o con 422 `IdempotencyKeyReused`. El middleware solo valida el encabezado y deja el resto al *endpoint* (`RequireStreamedIdempotencyKey`).
- **`POST /imports`** (`Imports_Create`), con `Organization.Manage` y el DPA aceptado:
  - 415 si no es `multipart/form-data` con frontera.
  - 413 si `Content-Length` pasa los 26,214,400 bytes, si el cuerpo contado los pasa (también con `chunked`) o si el archivo pasa los 20,971,520 bytes.
  - 400 si el multipart está mal formado dentro del tamaño: sin `kind` o sin `file`, partes repetidas o desconocidas, archivo vacío, `kind` de más de 64 bytes o que no es UTF-8.
  - 400 `ValidationFailed` si el `kind` no se acepta (07 §1.11), y 409 `DpaNotAccepted` sin el DPA vigente (PRV-001).
  - Cuotas: 10 por hora y 2 en *streaming* por tenant, contadas en SQL bajo el *applock* `imports:{TenantId}` antes de leer el cuerpo (429 con `Retry-After`). Además, 4 a la vez por instancia, en memoria (política `imports`).
  - El 429 de la hora espera a que salga de la ventana la reserva que abre un lugar (pregunta 10). Lleva `RateLimit-Policy: "imports";q=10;w=3600`. Los 429 de concurrencia llevan `"imports";q=2` (tenant) o `"imports";q=4` (instancia), sin `w`.
  - El archivo va directo al contenedor privado `imports` con identidad administrada, en bloques, mientras se calcula su SHA-256. El *blob* se confirma antes de crear el trabajo.
  - Mismo archivo otra vez: 409 `ImportAlreadyExists`, con `existingImportId` solo si quien pide puede leer el trabajo.
  - Si la subida no termina en su trabajo (error, límite, cancelación o una confirmación con resultado incierto), primero se adjudica la reserva y solo después se limpia el archivo, como explica "Abandono de una subida" abajo. El borrado se da por hecho solo cuando queda registrado en `FileDeletedAtUtc`; mientras no, la referencia se conserva para 9f-2c.
  - Responde 202 con `Location` y la auditoría `ImportUploaded` (alcance: tipo y SHA-256 del archivo; nunca el contenido).
- **`GET /imports/{id}`** (`Imports_Get`): el estado y los conteos. Responde 404 si el trabajo no existe, es de otro tenant (RLS) o quien pide no lo puede leer.
- **Infraestructura**: `Imports:ContainerUri` en la API (`infra/modules/appservice.bicep`, `writesImports`). Sin contenedor, la subida responde 503 con `Retry-After` y no lee nada.
- **Interruptor** `Imports:Enabled`, apagado por defecto y sin encender en ningún ambiente (ni Bicep ni `appsettings`). Apagado, `POST /imports` responde 503 con `Retry-After: 60` antes de todo lo demás: no lee el cuerpo, no toma clave ni reserva, no cuenta admisión y no toca Blob. `GET /imports/{id}` no cambia. Las pruebas que suben archivos lo encienden.
- **Abandono de una subida** (resolución técnica del dueño, comentario 8067920878, que cierra los MAJOR 5055336302, 5055339165 y 5055351625 y sustituye el arreglo de la ronda 3 para el comentario 5055206086). Principio: nunca se hace una limpieza destructiva a partir del resultado local de un commit remoto que pudo aplicarse o no. Que la petición haya visto un error no prueba nada. `ImportUploadCleanup` sigue estos pasos:
  1. **(A) Adjudicación.** En una unidad de trabajo propia, con conexión nueva y un límite de 30 s, hace bajo el *applock* `imports:{TenantId}` el compare-and-set `Streaming → Aborted` de esta reserva, sin trabajo (`AbortImportUploadCommand`, que devuelve si afectó la fila y ya no recibe `FileDeleted`). Solo una transición confirmada hace de esta petición la dueña del archivo. Si la reserva quedó en `Completed` con su trabajo (el commit de SQL se aplicó aunque se perdió la respuesta), el archivo y la respuesta son del trabajo: no se toca nada y la clave repite el 202. Si la adjudicación vence, falla o su resultado es incierto, no se borra nada, no se fija `FileDeletedAtUtc` y la referencia queda para 9f-2c.
  2. **Clave.** Se libera solo con el compare-and-set de `ReleaseAsync`, que exige la reserva propia aún en curso y sin `RequestHash`. Nunca libera una clave confirmada ni una que tomó otro. Si no se libera, la libera su *lease*.
  3. **Escritor detenido.** Cada llamada a Storage (cada bloque al llenarse y el commit) se espera dentro de la petición, y la renovación del *lease* ocurre durante la lectura: no hay renovador en segundo plano. Antes de limpiar, la subida ya está desechada y cualquier escritura posterior falla con `ObjectDisposedException`. La salida del cliente ya no corta una llamada a Storage a la mitad: cada una termina con la respuesta de Storage o con el *timeout* de su cliente. El *applock* no se sostiene durante la E/S de Blob.
  4. **Ruta poblada.** La ruta cuenta como poblada desde el primer bloque enviado, aunque su respuesta se haya perdido, o desde que se intentó el commit (`IImportBlobUpload.SentAny`); ya no desde el commit. Si nada llegó a Storage, se registra tal cual.
  5. **Retención legal (D28).** Antes de borrar se consulta `ILegalHoldQueries.HasAnyHoldAsync`, la regla a nivel tenant de 06 ENT-ImportJob para un archivo nunca validado. Si el tenant tiene alguna retención no liberada, o la consulta falla o vence, se pospone con alerta (métrica `imports.upload_cleanup` y un *warning* sin ruta, tenant ni contenido) y la referencia queda.
  6. **Limpieza única de importaciones** (`IImportBlobStore.DeleteAsync`; el protocolo de exportaciones no cambia):
     - sobre la ruta exacta, descarta los bloques sin confirmar con un commit de lista vacía e `If-None-Match: *`, que nunca sobrescribe un *blob* existente ni confirma bloques con datos;
     - borra el *blob* (`DeleteIfExists`);
     - verifica con `Get Block List (All)` que no quedan *blob* ni bloques, confirmados o no.
     Si Storage falla o algo queda, lanza.
  7. **(B) Constancia.** Un compare-and-set fija `FileDeletedAtUtc` en la misma reserva, solo si está en `Aborted`, sin trabajo y sin constancia previa (`RecordImportFileDeletedCommand`). Ocurre solo después de una limpieza verificada y si ninguna llamada del escritor quedó sin respuesta (`IImportBlobUpload.InDoubt`). Con una llamada sin respuesta, la ruta se limpia igual pero no se registra, porque esa escritura todavía podría aplicarse después de la verificación.
     - En la misma transacción, y solo si el compare-and-set afectó la fila, deja en la bitácora `ImportFileDeleted` (06 ENT-ImportJob, Archivo temporal, paso 3; revisión, comentario 5055671054). La entrada lleva la entidad `ImportUpload` y el `ImportUploadId`, sin `FileSha256` (la reserva no lo conoce) y sin datos personales. Si la auditoría falla, la constancia se revierte con ella. Un compare-and-set sin filas (una segunda constancia, otro tenant o una reserva `Completed`) no deja entrada.
- **Inventario de datos personales** (D56): `org.ImportJob`, `org.ImportJobRow`, `org.ImportUpload` y el contenedor `imports` son almacenes operativos. `org.ImportReceipt` y `org.ImportAdmissionCounter` son de control, sin datos del titular.

### `SUPUESTO:` y preguntas (parte 9f-2a)

- `SUPUESTO:` el *lease* de una subida dura 2 minutos y se renueva cada cuarto de *lease* mientras llegan bytes (`RateLimiting:Imports:LeaseSeconds`). Una subida que deja de avanzar libera su lugar al vencer.
- `SUPUESTO:` el `kind` mide 64 bytes como máximo y el archivo vacío es un multipart mal formado (400), no un 422.
- `SUPUESTO:` puede leer un trabajo quien tiene `Organization.Manage` sobre todo el tenant, o quien lo subió. Un alcance más estrecho no ve los archivos de otros, porque el CSV trae a toda la plantilla.
- `SUPUESTO:` la subida exige el DPA aceptado, como el resto de las escrituras con datos personales.
- Clases de `table-classes.json`, según 06 §5.1:
  - `org.ImportReceipt` es `AppendOnly` con `retentionDelete` (06 §5.1, fila AppendOnly, vida limitada de 5 años; §5.2; §8). Corrige el supuesto anterior, que la ponía como `Mutable`.
  - Su purga, `retention.usp_PurgeImportReceiptsOlderThan` con su `PurgeLogEntry` (06 §8), queda para 9f-2c o para BLK-F2-001. El migrador y la verificación de firmas no exigen que ya exista. No se agregó nada a `TransitionalRetentionTables`, que sigue vacía.
- `SUPUESTO:` `org.ImportJob`, `org.ImportJobRow`, `org.ImportUpload` y `org.ImportAdmissionCounter` son `Mutable`.
  - No aparecen por nombre en 06 §5.1. Cambian de estado y de conteos (ENT-ImportJob), y 06 §8 los pone en "Operativas" con `DELETE` (30 días, o 24 h para `ImportUpload`), así que no son append-only ni probatorias.
  - `ImportAdmissionCounter` se incrementa y solo lo borra `usp_PurgeTenant` (ENT-ImportJob, contador de admisión).
- `SUPUESTO:` apagadas, las importaciones responden el 503 de dependencia de 07 (`ServiceUnavailable` con `Retry-After`), el mismo de cuando no hay contenedor. 07 no tiene un código para una función no habilitada, y un 404 escondería una ruta que el contrato declara.
- `SUPUESTO:` cada paso del abandono (adjudicación, clave, retención, limpieza y constancia) espera hasta 30 s con su propio token, nunca el de la petición. Pasado ese tiempo el paso cuenta como incierto o fallido: no hay llamada destructiva posterior ni constancia, y la referencia queda para 9f-2c.
- `SUPUESTO:` si el *applock* no llega a tiempo, no se toca nada. La reserva sigue en `Streaming` hasta que vence su *lease* y queda como huérfana para 9f-2c. **Corregido en 9f-2b-1 (MINOR 5055889464):** la adjudicación ya no responde "no" (que se leía como "nada pendiente"), sino que falla, y el abandono cuenta como `AdjudicationUncertain`, con su métrica y su aviso (§16).
- `SUPUESTO:` el archivo de una subida abandonada nunca se validó, así que su alcance no se puede determinar. Se le aplica la regla a nivel tenant de 06 ENT-ImportJob para huérfanos: se borra si el tenant no tiene ninguna retención no liberada; si tiene alguna, o no se puede saber, se pospone con alerta. Por eso `Compliance.Contracts` gana `ILegalHoldQueries.HasAnyHoldAsync`, que es de solo lectura, se ejecuta bajo RLS y falla cerrado.
- **Riesgo abierto, no aceptado** (resolución del dueño 8070338663). Storage descarta por sí mismo los bloques sin confirmar a los 7 días (Put Block), con o sin retención legal, así que no son un soporte fiable de D28. Esta parte no confirma bloques para limpiarlos; la recomendación del dueño se refería a la limpieza y no prohíbe un diseño autorizado que preserve la evidencia. Antes de encender las importaciones con datos reales hace falta un almacenamiento privado duradero de la carga que pueda quedar retenida (por ejemplo, un *staging* privado con contenido confirmado, referencias y *fence*, sin hacerlo descargable ni crear un trabajo falso), validado con *staging* y D28/D56. Nada se registra como limpio por caducidad sin prueba.
- `SUPUESTO:` una llamada a Storage que terminó sin respuesta definitiva (un *timeout*, una conexión perdida, un 5xx) pudo aplicarse; un 4xx no. Con una de esas, la ruta se limpia pero no se registra. El *fence* verificable en Storage que excluya a un escritor tardío (por ejemplo, un *lease* de Blob con token en cada escritura) queda para 9f-2c, igual que la verificación posterior que registra esas rutas.
- `SUPUESTO:` 06 no dice qué pasa con una subida abortada a la que nunca llegó nada a Storage. Aquí se fija la constancia, porque no hay archivo que conservar, y se audita igual: toda constancia lleva su `ImportFileDeleted`. Para distinguirla, su alcance es `{"nothingStored": true}`.
- `SUPUESTO:` la reserva de una subida no guarda el SHA-256 de su archivo; solo lo guarda el trabajo. Por eso el `ImportFileDeleted` de una reserva abortada va sin `FileSha256`, como permite 06 ("si se conoce").
- `SUPUESTO:` Azurite borra los bloques sin confirmar con Delete Blob y Azure no. Por eso la prueba del descarte (`ImportBlobStoreTests`) usa una política del *pipeline* que responde como Azure, y no basta con el emulador solo.
- `SUPUESTO:` el commit de una lista vacía descarta los bloques sin confirmar. Está documentado por Azure (Put Block List y Get Block List) y probado aquí con Azurite. **Pendiente no acreditado:** comprobarlo en una cuenta real de Azure en *staging*, junto con los estados pendientes de los bloques. Las cuentas son del dueño y desde aquí no se puede.
- `SUPUESTO:` en el JCS del `RequestHash`, `userId` va con guiones (`D`) y `fileSha256` en hexadecimal en minúsculas.
- `SUPUESTO:` `org.ImportUpload` lleva índices por `(TenantId, Status, LeaseUntilUtc)`, `(TenantId, StartedAtUtc)` y `(TenantId, ImportJobId)` para contar las cuotas y para 9f-2c. 06 no la describe.
- `SUPUESTO:` el trabajo se queda en `Uploaded` sin encolar nada. El encolado por el *outbox* llega con 9f-2b. **Hecho en 9f-2b-1** (§16).
- `SUPUESTO:` el *worker* no escribe en `imports` por ahora (`writesImports: false`). 9f-2b le dará lectura y 9f-2c, borrado. **Lectura dada en 9f-2b-1** (`readsImports: true`, §16).
- `SUPUESTO:` el 429 de una cuota del tenant nombra la política `imports` en `RateLimit-Policy` y `RateLimit`, como el de la instancia. La ventana se distingue de la concurrencia por `w`, y el motivo (`UploadsPerHour` o `UploadsInProgress`) va en el cuerpo del problema.
- ~~`PREGUNTA ABIERTA:` (8)~~ **Resuelta** por el dueño (comentario 8066714140): ver abajo.
- ~~`PREGUNTA ABIERTA:` (9)~~ **Resuelta** por el dueño (comentario 8066714140): ver abajo.
- ~~`PREGUNTA ABIERTA:` (10)~~ **Resuelta** por el dueño (comentario 8066714140): ver abajo.

### Resolución del dueño sobre `HasAnyHoldAsync` y compuerta de encendido (comentario 8070338663)

- **La consulta queda como está:** `ILegalHoldQueries.HasAnyHoldAsync(TenantId)` es una consulta de existencia de Compliance.Contracts consumible por Organization (05 §3.4) y coincide con la regla de huérfanos de 06 ENT-ImportJob. No autoriza un borrado de forma irrevocable y no se generaliza al archivo validado, que necesita el alcance de sus filas. Se puede optimizar a `EXISTS` si se mide la necesidad, sin cambiar la semántica ni el lector firmado.
- **Carrera abierta, no resuelta en 9f-2a:** `ImportUploadCleanup.RunAsync` consulta las retenciones en un *scope* que se cierra y después borra fuera de él. Un alta de retención confirmada entre ambos pasos permitiría borrar algo ya protegido. `RetentionLocks` serializa altas, bajas y supresión con `compl.LegalHold/{tenant:N}`, y el applock `imports:{tenant}` es otro candado. D28 no se demuestra solo con una consulta previa.
- **Compuerta de encendido** (antes de `Imports:Enabled` en cualquier ambiente con datos reales; cada punto es un pendiente no acreditado):
  1. una frontera de Compliance que coordine la consulta y la E/S del borrado bajo el candado de retenciones, con *timeout* acotado y sin retener el applock de admisión, o un protocolo de autorización o *fence* duradero que también respeten las altas de retención, para 9f-2c y para el aborto inmediato. Se documenta el orden de candados; si la adquisición o la confirmación es incierta, se difiere y se conserva la referencia;
  2. una prueba de alta concurrente justo entre la consulta y el borrado: si el alta gana, no hay borrado ni constancia; si gana la limpieza, el alta se serializa después; si el resultado es incierto, no queda constancia falsa;
  3. el almacenamiento privado duradero de la carga que pueda quedar retenida (riesgo abierto de arriba);
  4. el *fence* verificable en Storage contra el escritor tardío;
  5. la prueba en Azure real de *staging* del descarte de bloques y de sus estados pendientes.
- `NothingWritten` no toca datos. Su constancia con `nothingStored: true` es evidencia diferenciada y no equivale a un borrado físico.

### Resolución del dueño sobre las preguntas 8 a 10 (comentario 8066714140)

Vinculante. Lo escribió el asistente autorizado por el dueño sobre `94190cad`. Esta parte la aplica así.

**(8) Los tipos `VacationBalances` y `ScheduleAssignments`.** Siguen respondiendo 400, pero no se difieren sin plan: son alcance MVP (RF-ADM-007, RF-VAC-004, RF-TUR-010).

- Hoy: 400 `ValidationFailed` en el campo `kind`, con los tipos admitidos ("Tipos admitidos: Employees."), sin trabajo ni otro efecto. La reserva ya tomada cuenta como admisión (pregunta 9) y se cierra como abortada. Como el archivo ya se leyó, sus bloques ya están en Storage: se limpian y la limpieza se registra solo como describe "Abandono de una subida". El contrato conserva los tres valores, sin confundirlos con los tipos habilitados.
- RF-ADM-007 **no se acredita** solo con `Employees`. `Employees` tampoco queda disponible para usuarios reales hasta cerrar 9f-2b, 9f-2c y 9g: el 202 de esta parte es de desarrollo.
- Ningún tipo se admite si solo puede quedar en `Uploaded` o `Validated` sin una confirmación real.
- **Condiciones para habilitar cada `kind`**, todas disponibles y probadas de punta a punta:
  1. plantilla versionada y descargable;
  2. lector (*parser*) puro, como el de 9f-1;
  3. resolución de claves y del permiso del dominio;
  4. validación asíncrona con errores por fila;
  5. confirmación en los dos modos (`ValidOnly` y `AllOrNothing`);
  6. idempotencia y recibo;
  7. limpieza (9f-2c);
  8. pruebas de punta a punta, incluido el CA1 del RF del dominio.
  - La UI y los docs anuncian la capacidad y la plantilla de forma coherente con lo habilitado.
- **Rebanada 9f-4 — `VacationBalances`** (RF-VAC-004 CA1, saldos iniciales y ajustes).
  - Depende de BLK-F2-008 (vacaciones: dominio, con `ENT-VacationLedgerEntry` y `ENT-VacationBalance`), de 9f-2b, de 9f-2c y de 9g.
  - Reglas del dueño:
    - trabajador y periodo válidos, días ≥ 0;
    - cada fila es un movimiento trazable e idempotente por `SourceId` o clave;
    - nunca sobrescribe el historial ni duplica el saldo;
    - dos confirmaciones del mismo efecto se reconcilian, no se suman.
  - Salida: la prueba de RF-VAC-004 CA1 (85 saldos validados y reportados por fila).
- **Rebanada 9f-5 — `ScheduleAssignments`** (RF-TUR-010 CA1 y CA2, asignación masiva por CSV).
  - Depende de BLK-F1-004 (`ScheduleAssignment` con vigencia), del cierre de periodo de BLK-F3-001 para CA2, de 9f-2b, de 9f-2c y de 9g.
  - Reglas del dueño:
    - clave y alcance vigentes;
    - vigencias, traslapes y especificidad (gana el más específico);
    - revalidación de periodos cerrados (CA2: se bloquea con mensaje);
    - el CSV nunca evita las reglas del dominio.
  - Salida: las pruebas de RF-TUR-010 CA1 (120 operadores a la rotación B, con la bitácora del lote) y CA2.
- Las dos rebanadas son requisito para acreditar RF-ADM-007 completo.

**(9) Una reserva persistida es una admisión.**

- Cuenta en la ventana de 10 por hora por su `StartedAtUtc`, sea cual sea su destino: completada, abortada (desconexión, multipart inválido, exceso descubierto al leer, archivo repetido) o con su *lease* vencido. No se devuelve a la cuota. Sí deja de ocupar concurrencia en cuanto se aborta o vence su *lease*.
- Lo que se rechaza **antes** de la reserva no crea admisión:
  - sin autorización;
  - 413 por `Content-Length`, 415 o 503;
  - 429 de la instancia o del tenant;
  - 409 de clave en curso;
  - DPA no aceptado.
  El 429 del tenant tampoco escribe nada.
- Un *replay* que lee un cuerpo nuevo para comparar su hash toma una reserva y cuenta una vez.
- Renovar el *lease* no cuenta otra admisión ni cambia `StartedAtUtc`.
- Borrar el *blob* no borra la reserva. La reserva se confirma en su propia transacción, así que una desconexión o un *rollback* posterior no la borran.
- **Para 9f-2c:** la limpieza nunca borra una reserva cuya admisión siga dentro de la ventana.
- Las cuotas iniciales se mantienen hasta medir (05 §20).

**(10) `Retry-After` de la cuota por hora.**

- `Retry-After = max(1, ceil((StartedAtUtc + 1 h − now).TotalSeconds))`, en segundos enteros.
  - Se calcula bajo el mismo *applock* y con el mismo `now` del rechazo, desde la reserva que debe salir de la ventana: con M ≥ N reservas en la ventana, la (M − N + 1)-ésima más antigua (la más antigua cuando M = N).
  - La ventana cuenta las reservas con `StartedAtUtc > now − 1 h`, así que en el instante que se anuncia ya se admite, salvo que otra petición tome el lugar antes. No se promete la plaza; el cliente reintenta con *jitter*.
  - No se lee el cuerpo. El valor viaja del resultado de la admisión (`ImportUploadAdmission`) a la respuesta.
- Los 30 s de concurrencia (2 por tenant y 4 por instancia) son una estimación operativa configurable (`InProgressRetryAfterSeconds`, `RetryAfterSeconds`), no la garantía de que se libere un lugar.
- Se mantienen el 1 s del 409 de clave en curso o perdida y los 60 s del 503.
- Cabeceras según 07 §1.7: la ventana con `w`, la concurrencia sin ella.

### Trazabilidad (parte 9f-2a)

- RF-ADM-007, **sin acreditarlo**: el requisito no queda completo, porque faltan la validación con los errores por fila (9f-2b), la confirmación (9g) y la página (9h). Por eso no entra en `tools/gates/implemented-rf.txt`.
- `StructureEndpointsTests.Imports.cs` (Azurite y SQL Server):
  - `RF_ADM_007_an_upload_streams_the_file_to_the_private_container_and_creates_its_import_once`: el *blob* y su SHA-256, el 202, la réplica, los 422 de la clave, los 409 con y sin `existingImportId`, el recibo, y la lectura por tenant, alcance y autor.
  - `RF_ADM_007_an_upload_over_its_limits_or_malformed_is_refused_and_leaves_nothing_behind`: 413, 400 y 415 sin *blob*, sin bloques sin confirmar, sin trabajo y sin clave. Incluye el 400 de `kind` y el multipart sin cierre con un archivo de 3 MiB, que ya subió bloques. Cuenta con `BlobStates.Uncommitted` y revisa con `Get Block List (All)` la ruta de cada reserva abortada (comentario 5055351625).
  - `RF_ADM_007_the_limits_of_the_tenant_and_a_key_in_progress_answer_before_the_body_is_read`: los 429 de cada cuota y el 409 de una clave en curso.
  - `PRV_001_without_the_agreement_or_the_container_an_upload_reads_nothing_and_keeps_no_key`.
- `ImportAdmissionTests` (5 pruebas, SQL Server con reloj controlado; preguntas 9 y 10, y la adjudicación de la ronda 4):
  - diez al mismo instante → 3600 s; la más antigua a 59 min 59.2 s → 1 s; el instante exacto se admite; otro tenant no espera;
  - reservas escalonadas, y el límite que baja de 10 a 6 con 10 en la ventana → la quinta más antigua;
  - abortada (adjudicada y con su limpieza registrada) y vencida: liberan la concurrencia y siguen contando en la hora; renovar no cambia `StartedAtUtc`; un rechazo no escribe;
  - (A) y (B) como compare-and-set: no se aborta una reserva `Completed` con trabajo, no se aborta dos veces, otro tenant no la ve, y la constancia cae solo sobre `Aborted` sin trabajo y una sola vez;
  - dos instancias a la vez: solo se admite el límite, y los demás reciben la misma espera.
- `StructureEndpointsTests.Imports.cs` también prueba, por HTTP:
  - el 429 de la hora con un cuerpo que ni siquiera es multipart: no se lee (leído, sería 400) y no se reserva nada;
  - las cabeceras de ventana y de concurrencia;
  - el *replay* como una sola admisión;
  - el 400 de `ScheduleAssignments` en el campo `kind`, con los tipos admitidos y sin trabajo.
- Arreglos de la última ronda de revisión:
  - `StructureEndpointsImportsTests.RF_ADM_007_uploads_are_off_by_default_and_then_an_upload_reads_nothing_reserves_nothing_and_counts_no_admission` (interruptor apagado: 503 sin reserva, *blob*, trabajo ni clave);
  - `StructureEndpointsTests.ImportsAbandon.cs` (resolución 8067920878; Azurite y SQL Server, con *wrappers* donde el emulador no puede fallar a pedido):
    - `…_a_completion_committed_in_sql_whose_answer_is_lost_keeps_its_job_its_file_and_its_answer`: el commit de SQL se aplica y luego lanza. Quedan el trabajo, la reserva `Completed`, el CSV y sus bloques, sin ninguna llamada de limpieza, y la misma clave repite el 202 con el mismo id.
    - `…_a_completion_that_never_reached_sql_is_aborted_and_its_file_cleaned_verified_and_recorded`: sin trabajo, limpieza verificada, constancia y clave libre.
    - `…_an_abort_without_its_answer_makes_no_destructive_call_and_keeps_the_reference_and_the_key`: el aborto falla antes o después de llegar a SQL. Ninguna llamada destructiva, los bloques siguen ahí, sin constancia y sin liberar la clave.
    - `…_a_call_to_storage_applied_without_its_answer_is_cleaned_but_its_deletion_is_never_recorded`: un commit de Storage o un bloque aplicados sin respuesta. La ruta se limpia y no se registra; con la limpieza fallida, el archivo y la referencia quedan.
    - `…_a_lost_lease_or_a_client_that_leaves_after_a_block_with_content_leaves_nothing_behind`: *lease* perdido (409) y cliente que se va a los 2.5 MiB.
    - `…_storage_or_the_legal_holds_failing_or_holding_leave_the_file_and_its_reference_without_a_false_record`: Storage falla o vence; el tenant tiene retención, o la consulta falla.
    - `…_after_the_record_a_late_write_is_refused_and_a_second_cleanup_recreates_nothing`: escritura tardía rechazada, dos limpiezas más que no recrean nada, constancia una sola vez.
  - `ImportBlobStoreTests` (Azurite con la semántica de Delete Blob de Azure, mediante una política del *pipeline*): la limpieza descarta los bloques que Delete Blob no alcanza, borra y verifica, en ese orden y de forma idempotente; si el borrado no surte efecto, la verificación lanza; un *blob* confirmado nunca se sobrescribe;
  - `LegalHoldQueriesTests.D28_a_tenant_has_a_hold_while_any_hold_of_its_own_is_not_released_whatever_it_covers`;
  - `ImportFileDeleted` (comentario 5055671054), probado en tres lugares:
    - `ImportAdmissionTests.RF_ADM_007_the_abort_adjudicates_…`: una sola entrada, con la entidad `ImportUpload`, el id y sin alcance ni cambios; ninguna cuando el compare-and-set no afecta filas (antes de adjudicar, `Completed`, otro tenant o una segunda constancia); y una auditoría que falla revierte la constancia. El tenant B se prueba con la reserva todavía en `Streaming`, antes de la adjudicación del tenant A, que sigue dando `true` (MINOR 5055667895).
    - `StructureEndpointsTests.ImportsAbandon.cs`: exactamente una entrada después de una limpieza verificada; ninguna cuando no hay constancia (el trabajo, un aborto incierto, una llamada en duda, una retención o un fallo de Storage); y una sola aunque haya limpiezas repetidas.
    - `RF_ADM_007_an_upload_over_its_limits_or_malformed_…`: 15 entradas para 15 constancias, 12 con `nothingStored`, sin datos personales.
  - prueba roja del comentario 5055351625: con el código de `69ec0887`, `RF_ADM_007_an_upload_over_its_limits_or_malformed_…` con el listado de `BlobStates.Uncommitted` falla (cuenta 4 rutas donde espera 1: el 413 de 20 MB + 1 y los dos 400 de 3 MiB dejaban bloques sin confirmar); con el arreglo pasa;
  - `ImportSchemaTests.SEC_005_a_receipt_is_append_only_and_only_a_signed_procedure_of_retention_deletes_it_in_the_retention_mode` (comentario 5055208026: `UPDATE` y `DELETE` negados a la aplicación, el trigger para el dueño, y el modo `Retention` desde un procedimiento firmado de prueba; esto último es estructural y no acredita la purga real).
- `ImportSchemaTests` (4 pruebas): los CHECK, los índices únicos, la llave foránea y el aislamiento (`SEC_002_the_imports_of_a_tenant_are_invisible_and_closed_to_another`).
- `IdempotencyStoreTests.RF_ADM_007_the_key_of_an_upload_is_reserved_without_a_hash_and_only_its_own_reservation_renews_confirms_or_releases_it`.
- TST-050: `Imports_Create` e `Imports_Get` en las compuertas de cada operación, y `Imports_Get` en la de aislamiento entre tenants.
- Unitarias: `ImportMultipartTests` (15 pruebas: frontera, orden de las partes, mal formados, límites de archivo y de cuerpo, progreso, `RequestHash` y rutas del *blob*) e `ImportsRateLimitTests` (3 pruebas).

### Cambios a docs propuestos (parte 9f-2a)

- 06: describir `org.ImportUpload`, `org.ImportReceipt` y `org.ImportAdmissionCounter`, y `api.IdempotencyRecord.LeaseUntilUtc` con su `RequestHash` nulo mientras la clave está reservada.
- 07 §1.7 y §1.11: la resolución de las preguntas 9 y 10 (comentario 8066714140): la reserva como admisión, la fórmula de `Retry-After` de la hora, los 30 s de concurrencia como estimación configurable, y las cabeceras de ventana y de concurrencia.
- 06 ENT-ImportJob (Reserva de subida): la limpieza no borra una reserva cuya admisión siga dentro de la ventana.
- 07 §1.11 y la plantilla de importación: los tres valores de `kind` del contrato frente a los habilitados, y el 400 con los tipos admitidos (pregunta 8).
- 06 ENT-ImportJob (Reserva de subida) y 07 §1.11, paso 3, y §1.4 (resolución 8067920878): una subida abortada no "intenta borrar su *blob* en el acto" sin más.
  - Primero se adjudica con el compare-and-set `Streaming → Aborted` bajo el *applock*, en una unidad de trabajo propia.
  - Solo limpia una transición confirmada sin trabajo, previa consulta de la retención a nivel tenant.
  - `FileDeletedAtUtc` se fija solo con una limpieza verificada (B).
  - Una reserva `Completed` con trabajo conserva su CSV y su respuesta aunque la petición haya visto un error.
- 06 ENT-ImportJob (Archivo temporal, paso 2): el borrado de una ruta descarta antes los bloques sin confirmar (commit de lista vacía con `If-None-Match: *`) y verifica con `Get Block List (All)`; ninguna regla confirma bloques con datos para borrarlos. También el riesgo de los 7 días de Storage para los bloques sin confirmar bajo retención legal.
- 05 §3.4 o 06 ENT-LegalHold: `ILegalHoldQueries.HasAnyHoldAsync`, la consulta a nivel tenant que usa la regla de huérfanos.

### Rollback (parte 9f-2a)

- Revertir el PR. Las dos migraciones son solo de expansión y se pueden dejar aplicadas: el código anterior no lee las tablas nuevas ni `LeaseUntilUtc`. Antes de desplegar el código anterior, no debe quedar ningún registro de `api.IdempotencyRecord` con `RequestHash` nulo, porque ese código espera un hash en cada registro. Una reserva abandonada se queda hasta que vence (24 h), así que hay que esperar o borrar esos registros.
- Si se quiere quitarlas: primero el código, y luego `Down` de `Imports` y de `UploadIdempotencyLease`, con las tablas vacías y sin claves reservadas.
- Los archivos del contenedor `imports` de subidas ya hechas se borran a mano hasta que llegue 9f-2c.
- Las clases de `table-classes.json` las aplica el migrador en cada corrida, con sus permisos y triggers. Si se revierte el código pero se dejan las tablas, hay que conservar su clasificación (incluido `org.ImportReceipt` como `AppendOnly`, con su trigger `TR_ImportReceipt_AppendOnly`), o quitar antes las tablas con el `Down` de `Imports`; si no, la compuerta del migrador falla por tablas sin clasificar. Cambiar la clase de una tabla en una base ya migrada hace que el migrador regenere sus permisos y su trigger en la siguiente corrida.
- El interruptor `Imports:Enabled` no tiene estado: apagado, nada cambia.
- La ronda 4 no tiene migraciones. `ILegalHoldQueries.HasAnyHoldAsync` es aditiva y de solo lectura, y nadie más la usa. Revertir la ronda deja intactas las reservas ya adjudicadas y sus constancias, y las referencias sin constancia siguen esperando a 9f-2c.

## 16. La validación asíncrona y el turno por tenant (parte 9f-2b-1)

Primera de las dos partes de 9f-2b (§ plan, punto 6). 9f-2b se dividió porque, completa, juntaba el turno, la validación, el encolado, un endpoint nuevo con su contrato OpenAPI y el cliente de la web. Esta parte deja el trabajo en `Validated` o en `Failed`, con sus filas en `org.ImportJobRow`. `GET /imports/{id}/errors`, su fragmento OpenAPI y el cliente de la web quedan para **9f-2b-2**.

`Imports:Enabled` sigue apagado en todos los ambientes: ninguna subida llega a la validación fuera de las pruebas. Esta parte no acredita la compuerta de encendido de §15 ni la disponibilidad para piloto, y RF-ADM-007 sigue sin acreditarse.

### Qué se construyó

- **El encolado** (07 §1.11, paso 4; 05 §9.2):
  - `CompleteImportUploadHandler` añade `ImportValidationRequestedV1(ImportJobId)` al *outbox* en la misma transacción que crea el trabajo en `Uploaded`.
  - En el *worker*, `ImportValidationRequestedConsumer` encola `ImportValidationJob.RunAsync(TenantId, ImportJobId)` en la cola `imports` de Hangfire. `TenantJobFilter` abre el contexto del tenant desde ese argumento, así que cada job fija su `SESSION_CONTEXT`.
  - La cola `imports` (`JornadaQueues.Imports`) tiene su propio servidor de Hangfire, con 2 trabajadores por instancia como máximo (`ImportWorkerCount`). El servidor principal ya no la atiende, igual que `exports`.
  - Reintentos de Hangfire: 3, a los 60, 300 y 900 s, como respaldo y no como mecanismo de retoma (corregido en 9f-2b-2, MINOR 5056958801): la retoma normal la programa el propio job (abajo, "El intento interrumpido"), y un reintento de Hangfire solo ocurre cuando una ejecución lanzó. No todo reintento es una retoma:
    - **falló el abandono** (el compare-and-set que cede el turno no respondió o no afectó la fila): la ejecución lanza `ImportValidationNotFinishedException` sin programar nada. El reintento encuentra el intento `InProgress` dentro de su plazo y se programa para el vencimiento observado (`LastProgressAtUtc` + plazo + margen); la retoma, con `RetakeCount` + 1, llega solo a esa hora;
    - **falló `Schedule` después de un abandono que sí se aplicó**: el intento ya declaró su caída (`LastProgressAtUtc` nulo), así que el reintento lo retoma en el acto, con `RetakeCount` + 1, sin esperar el plazo.
- **El turno por tenant** (06 ENT-ImportJob, Turno por tenant y Orden de toma), en `ImportTurn`, puro:
  - En curso: `Validating`, o `Committing` sin alto, con `AttemptId` y `LastProgressAtUtc` dentro del plazo de la fase.
  - En espera: `Uploaded`; `Committing` sin alto y sin `AttemptId`; o uno tomado cuyo plazo venció.
  - Orden: por (`QueuedAtUtc`, `Id`). Las confirmaciones nunca tomadas compiten como conjunto con su `QueuedAtUtc` mínimo, y dentro del conjunto gana el `AdmissionSequence` menor (decisión del dueño del 22-dic-2026).
  - `ImportTurnOptions` (sección `Imports:Turn`, validada al arrancar): `PhaseTimeoutSeconds` 600 (10 min), `RetakeLimit` 3 y `RowsPerBatch` 500.
- **La toma** (`TakeImportValidationTurnCommand`), en una transacción bajo el *applock* `imports:{TenantId}`:
  - Si el trabajo no espera una validación (otro tenant, terminado o una confirmación), termina sin efectos (`NothingToDo`). Si su validación está en curso con un intento dentro del plazo (`InProgress`), no la toma —una entrega repetida nunca corre dos validaciones del mismo trabajo— pero tampoco termina en silencio ni cuenta una retoma: el job se programa en Hangfire (duradero, en SQL) para el vencimiento observado de ese intento (`LastProgressAtUtc` + plazo de la fase + 5 s de margen entre relojes). Al despertar vuelve a leer todo bajo `imports:{TenantId}`: si el intento renovó su progreso, se programa otra vez para el nuevo vencimiento sin robar el turno; si terminó, acaba sin efectos; si venció, lo retoma con el compare-and-set por estado, `AttemptId` y plazo, borra las filas parciales y cuenta la retoma solo al tomar el nuevo intento. Así un intento que cayó sin ceder el turno (el *worker* detenido, o el abandono que no respondió) no deja el trabajo en `Validating` ni el turno del tenant tomado (MAJOR 5056835429 de la revisión de #535 y resolución del dueño 5056844821). Si programar falla, la excepción hace que Hangfire reintente.
  - Si hay otra importación del tenant en curso, espera (`NotItsTurn`). Si no hay ninguna en curso y le toca a otra, pide la validación de esa por el *outbox* y termina.
  - `Uploaded` → `Validating`: compare-and-set sobre `Status`, con un `AttemptId` nuevo, `LastProgressAtUtc = now` y `RetakeCount = 0`.
  - Retoma (06, Retomas acotadas): compare-and-set sobre el `AttemptId` que encontró y su plazo vencido, con un `AttemptId` nuevo y `RetakeCount + 1`. En la misma transacción borra las filas parciales del intento caído (06, Validación interrumpida).
  - Pasado el límite: no toma el turno. El trabajo pasa a `Failed` (con `AppliedRows = 0` en el mismo compare-and-set), se borran sus filas, se audita `ImportValidationFailed` con `{"reason": "RetriesExhausted"}`, se cuenta `retries_exhausted` en la métrica (la alerta de operación), se escribe el aviso 3912 y se pide la siguiente.
- **La validación** (`ImportValidationJob`):
  - Lee el archivo con `IImportBlobStore.ReadAsync` (nuevo, acotado a 20 MB) y comprueba que su SHA-256 sea el `FileSha256` del trabajo. Si no está (`ImportFileMissing`), si no coincide (`ImportFileChanged`) o si pasa de 20 MB (`ImportFileTooLarge`), el trabajo falla.
  - Lo lee con el lector de 9f-1. Un problema del archivo entero (codificación, encabezado, demasiadas filas) hace fallar el trabajo con el código del lector.
  - Resuelve las claves contra la organización (`ImportKeysQuery`, `ImportRowResolver`):
    - la razón social por RFC: existe y está activa;
    - el centro por clave: existe, está activo y la razón social opera ahí hoy (O-3, `WorkSiteEmployer` vigente en la zona del centro);
    - el área por clave: existe y está activa;
    - el jefe por número: vigente en la misma razón social, o en otra fila del archivo con la misma razón social que termine válida (sin errores propios después de resolver sus claves y con su propio jefe encontrado; se recalcula hasta que nada cambia, revisión de #535). Una fila que se nombra a sí misma ya es un error del lector.
  - Cada error va en su columna, sin el valor de la celda.
  - La clave de negocio `BusinessKeySha256` es el SHA-256 del JCS de `import-key/v1` (06, punto 2), con la razón social y el número. Se fija cuando ambos se conocen y el número no repite una fila anterior. El hash lo calcula `ImportKeyHash` en `Jornada.Infrastructure`, con el JCS de `Jornada.Verifier`, como `ImportRequestHash`: un módulo no puede referenciar `Jornada.Verifier` (05 §3.4, regla 1).
  - Escribe las filas por lotes de 500 (`WriteImportRowsCommand`). Cada lote es un compare-and-set sobre `Status = 'Validating' AND AttemptId = <el suyo>` que renueva `LastProgressAtUtc`. Si el intento perdió el turno, no escribe nada y termina sin efectos.
- **El cierre**:
  - `CompleteImportValidationCommand`: `Validated` con sus conteos (total, válidas, con error), `AttemptId` a nulo, auditoría `ImportValidated` con los conteos y, en la misma transacción bajo el *applock*, la petición de la siguiente importación que espera.
  - `FailImportValidationCommand`: `Failed` con `AppliedRows = 0` en el compare-and-set, sus filas borradas, el problema como errores de la fila 1 (el encabezado: `[{"column": null, "code", "message"}]`), auditoría `ImportValidationFailed` con el código y la petición de la siguiente. El mismo archivo se puede volver a subir (07 §1.11). **Sustituido en 9f-2b-2** (§17): el código va en `FailureCode`, en el mismo compare-and-set, y no se escribe ninguna fila.
- **El intento interrumpido**: cualquier otra excepción (Storage, SQL, el *worker* que se detiene) da el turno al instante (`AbandonImportValidationCommand`: compare-and-set sobre el intento que deja `LastProgressAtUtc` en nulo) y el job programa su retoma (duradera) tras una pausa que crece con sus retomas (1, 5 y 15 minutos, y de ahí 15). Esa ejecución lo retoma sin esperar el plazo, con un `RetakeCount` más, y pasado el límite lo lleva a `Failed` con `RetriesExhausted` y pide la siguiente, sea cual sea el límite configurado. Antes el job relanzaba y confiaba en los 3 reintentos de Hangfire, que se agotaban con `RetakeCount` 3 sin llegar a la toma que agota el límite (MINOR 5056912117 de la revisión de #535). Si el abandono o la programación no responden, se relanza y Hangfire reintenta, con dos casos distintos (corregido en 9f-2b-2, MINOR 5056958801): si falló el abandono, el reintento lo encuentra `InProgress` y se programa para su vencimiento; si el abandono se aplicó y falló la programación, el reintento lo retoma en el acto con `RetakeCount` + 1.
- **Registros y métricas**: la métrica `imports.validation` cuenta cada resultado por estado (`taken`, `retaken`, `not_its_turn`, `nothing_to_do`, `in_progress`, `validated`, `failed`, `retries_exhausted`, `attempt_lost`, `abandoned`). `in_progress` es la señal de que una entrega encontró la validación en curso y se programó para su vencimiento (también con el EventId 3913): repetida en un mismo trabajo, indica un intento que cayó sin ceder el turno. Los registros (EventId 3912 a 3917) llevan resultados, conteos, códigos y el tipo de excepción; nunca un valor del archivo, su ruta ni una fila.
- **MINOR 5055889464 de #533**: en `AbortImportUploadHandler`, un *applock* no concedido devolvía `false`, igual que un compare-and-set sin filas, y salía como `NotAdjudicated`, sin aviso y con la métrica de "nada pendiente". Ahora devuelve el fallo `ImportUploadRules.Lost()`, y `ImportUploadCleanup` lo cuenta como `AdjudicationUncertain`, con la métrica `adjudication_uncertain` y el aviso 3911, sin ninguna llamada destructiva.
- **Infraestructura**: el *worker* recibe la configuración del contenedor `imports` (`readsImports: true` en `infra/modules/appservice.bicep`) y registra el almacén con `AddJornadaImportFiles`. Su rol en el contenedor ya era Contributor (`blobWriters` en `infra/main.bicep`); esta parte solo lee. `bicep` no está instalado en este equipo, así que el cambio no se pudo compilar.
- **Sin migraciones**: el esquema de 9f-2a ya traía todas las columnas e índices (`AttemptId`, `LastProgressAtUtc`, `RetakeCount`, `IX_ImportJob_TenantId_Status_QueuedAtUtc` y el índice filtrado de las confirmaciones nunca tomadas).

### Supuestos y preguntas abiertas (parte 9f-2b-1)

- `SUPUESTO:` `ImportValidationRequestedV1` no está en el catálogo de eventos de 07 §5.2. Es interno de Organization (lo publica y lo consume el mismo módulo) y solo lleva el id del trabajo.
- `SUPUESTO:` un intento que sabe que cayó lo declara (deja `LastProgressAtUtc` en nulo) para que el reintento lo retome al instante; 06 solo cuenta la caída por su plazo.
- `SUPUESTO:` cuando se agotan los reintentos de Hangfire de una ejecución que no pudo ceder el turno ni programarse (o se pierde una ejecución programada), el trabajo se queda en `Validating` con el plazo vencido, y lo vuelve a encolar `ImportMaintenanceJob` (9f-2c), que lo retomará o lo hará fallar por el límite con la misma semántica (releer bajo el candado, compare-and-set por estado, `AttemptId` y plazo) y liberará al siguiente. La retoma programada no sustituye esa garantía: el mantenimiento sigue siendo requisito de la compuerta de encendido, y la prueba (iv) de la resolución del dueño 5056844821 (se agotan los reintentos y el mantenimiento encuentra el trabajo vencido) es deuda de 9f-2c. RF-ADM-007 no se acredita e `Imports:Enabled` sigue apagado.
- `SUPUESTO:` cuando la siguiente en el turno es una confirmación, no se encola nada: `ImportCommitJob` llega con 9g, y hasta entonces ningún trabajo llega a `Committing`.
- `SUPUESTO:` (temporal, deuda de 9f-2b-2) el problema de un archivo entero se guarda como errores de la fila 1 (el encabezado), con `column` nulo y su `code`, porque 06 todavía no tiene la columna `FailureCode`. El dueño resolvió añadirla (abajo); 9f-2b-2 la añade y deja de escribir la fila 1 antes de publicar `/errors`. **Hecho en 9f-2b-2** (§17).
- `SUPUESTO:` `NormalizedJson` queda nulo en esta parte. La confirmación (9g) volverá a leer el archivo del `FileSha256` y a normalizarlo, para no guardar CURP, RFC ni NSS en claro fuera del cifrado por sobre.
- `SUPUESTO:` una razón social, un centro o un área inactivos son errores de la fila: nadie nuevo entra ni se adscribe a ellos.
- `SUPUESTO:` el "hoy" de la lectura (fechas futuras, edad) es el más temprano entre las zonas de los centros del tenant, o la fecha UTC si no hay centros. Para el centro de cada fila se usa el hoy de su zona.
- `SUPUESTO:` los permisos del dominio (alcance de quien confirma), la CURP ya usada por otra persona y si cada fila es alta o actualización se revalidan en la confirmación (9g), que es donde surten efecto.
- `SUPUESTO:` 2 trabajadores por instancia para la cola `imports`, como en `exports`, hasta medir.
- ~~`PREGUNTA ABIERTA:` ¿qué debe guardar `NormalizedJson` (06)?~~ Resuelta por el dueño (abajo): sigue nulo en este corte; después, solo la evidencia mínima versionada y protegida.
- ~~`PREGUNTA ABIERTA:` ¿se añade a 06 `FailureCode`?~~ Resuelta por el dueño (abajo): sí, en 9f-2b-2, antes de `/errors`.

### Resolución del dueño sobre `NormalizedJson` y `FailureCode` (comentario 8073872451 del PR #535)

**`NormalizedJson`:** sigue nulo en este corte mientras no haya una representación protegida y verificable. Nunca será una segunda copia del CSV ni guardará CURP, RFC o NSS en claro (08 §4.7, SEC-034: TDE no sustituye el cifrado de columna o por sobre). Para 9f-2b-2, 9g y 9f-2c hay que precisar en 06:
- `FileSha256` identifica el archivo fuente, que se relee y revalida en cada confirmación y en cada retoma.
- `NormalizedJson`, o campos tipados equivalentes por ADR o docs, guarda solo la evidencia mínima versionada que se necesita después de borrar el CSV: las referencias verificadas de trabajador, razón social y centro; el periodo o la fecha; la clave de negocio según `Kind`; el estado; y los motivos codificados. Un alcance desconocido o parcial se marca así, sin inventar ids.
- Esos ids y hashes también vinculan personas: se clasifican como DP o SUP, solo se leen dentro del propio tenant y nunca van a logs ni a mensajes de error.
- No hay una política de conservación distinta de R-OPS.
- Dejar todas las filas nulas para siempre perdería la evaluación de holds por persona, centro, razón social o periodo después de borrar el CSV, y el hash de la clave no se puede invertir.
- **9g:** al confirmar, la clave se recalcula con `import-key/v1` y se compara con la de la validación. Si cambió, la fila se rechaza o se revalida explícitamente; el hash nunca se reescribe en silencio. Todo va con compare-and-set del intento y el efecto en una sola transacción. La referencia del trabajador creado se captura al aplicarlo.
- **9f-2c:** si las filas no demuestran un alcance, se aplica la regla conservadora de tenant al archivo, al trabajo y a sus filas. Ante cualquier hold aplicable o duda, se retiene y se alerta. Nunca se declara cobertura exhaustiva porque `NormalizedJson` falte.
- RF-ADM-007 no se acredita, y un `NormalizedJson` nulo nunca cuenta como evidencia suficiente.

**`FailureCode`:** sí. Se añade a `org.ImportJob` una columna nula y acotada (por ejemplo `varchar(64)`) con una lista cerrada de códigos estables (`ImportFileMissing`, `ImportFileChanged`, `ImportFileTooLarge`, `ImportUnknownColumn`, `RetriesExhausted`…), nunca texto libre ni valores.
- **Migración:** expand compatible con N-1, sin `NOT NULL` para los `Failed` históricos ni reconstrucción de la fila 1. El legado se documenta como nulo o `Unknown`. El CHECK de estados y códigos llega solo cuando se retiren los productores anteriores.
- **Al fallar:** el paso a `Failed` fija el código en el mismo compare-and-set, con cero efectos, la auditoría, el borrado de las filas parciales y la petición del siguiente turno, todo en una sola transacción.
- **`HaltReason`:** sigue siendo distinto (la detención recuperable en `Committing`). No se usa para `Failed`, y un `KeyConflict` no pasa a `Failed`.
- **La fila 1:** no se usa como marcador de un error del archivo entero. `RowNumber` 1 es una posición real y no debe contaminar los conteos, el CSV de errores por fila ni el alcance de retención.
- **Lectura:** `GET /imports/{id}` muestra `failureCode` con un mensaje genérico localizado; los errores por fila siguen en `/errors`, y un fallo del archivo vuelve como un problema a nivel archivo, sin una fila inventada.
- **Auditoría y conteos:** la auditoría es la prueba de la transición y del código, no la única fuente del estado visible. No se afirman `TotalRows` ni `ErrorRows` de una validación que no terminó.
- **Pruebas:** archivo faltante, cambiado e ilegible; retomas agotadas; entrega duplicada; retoma vieja; compare-and-set y rollback; falla de la auditoría; otro tenant (404); y `Validated` con errores reales por fila frente a `Failed` por archivo sin filas.

**Deuda declarada de 9f-2b-1, que se corrige en 9f-2b-2 antes de publicar `/errors`:** la migración de `FailureCode` no entra en este corte. Hasta entonces, el fallo de un archivo se escribe como errores de la fila 1 (`SUPUESTO` de arriba), y `FailImportValidationCommand` deja los conteos en cero. `Imports:Enabled` sigue apagado, `/errors` no existe y la fila 1 artificial no entra en ningún contrato v1. 9f-2b-2 añade la columna, deja de escribir la fila 1, expone `failureCode` en `GET /imports/{id}` y lleva las pruebas de arriba. **Aplicada en 9f-2b-2** (§17): la parte de `FailureCode` de la resolución, completa; `NormalizedJson` sigue nulo como pide.

### Trazabilidad (parte 9f-2b-1)

- RF-ADM-007, **sin acreditarlo**: faltan `GET /imports/{id}/errors` (9f-2b-2), el mantenimiento (9f-2c), la confirmación (9g) y la página (9h). No entra en `tools/gates/implemented-rf.txt`.
- `ImportValidationTests` (11 pruebas, SQL Server con reloj controlado, *outbox*, auditoría real y dos instancias):
  - `…_an_upload_is_validated_in_its_turn_…`: la posterior entregada primero no toma el turno y pide la anterior; `Validated` con 3/2/1, las filas, la clave `import-key/v1`, el error en su columna sin el valor, `ImportValidated` con sus conteos y la petición de la siguiente; una entrega repetida del trabajo ya validado no hace nada.
  - `…_a_file_missing_changed_or_unreadable_fails_…`: `ImportFileMissing`, `ImportFileChanged` y un encabezado ajeno (`ImportUnknownColumn`), cada uno con la fila 1 en `Error` y su código, su auditoría con ese motivo, los conteos en cero y la liberación del turno.
  - `…_two_instances_never_hold_the_turn_…`: cuatro tomas simultáneas desde dos instancias sobre dos trabajos, y exactamente una tiene el turno; una entrega durante la validación nunca la toma (`InProgress`) y la toma sola no programa nada.
  - `…_an_attempt_that_fell_without_giving_its_turn_up_…` ((i) de la resolución 5056844821): el intento escribe un lote y muere sin `Abandon`; la entrega antes del plazo queda `Validating`, programa la retoma para el vencimiento observado y no cuenta retoma; a esa hora la retoma borra la fila parcial, valida y el intento viejo ya no escribe.
  - `…_when_the_abandon_did_not_reach_the_database_…` ((ii)): falla la lectura y el abandono no llega a la base; el reintento de los 60 s programa la retoma para el plazo y a esa hora valida.
  - `…_a_delivery_repeated_while_the_attempt_lives_…` ((iii)): el intento vivo renueva su progreso, la ejecución programada no le roba el turno y se reprograma para el nuevo vencimiento; al terminar, la siguiente acaba sin efectos, sin retomas ni más programaciones.
  - (v), el intento viejo que escribe o cierra después de la retoma, lo cubre `…_a_fallen_attempt_is_taken_back_…`.
  - `…_a_fallen_attempt_is_taken_back_…`: las escrituras renuevan el plazo; a los 10 min sin progreso otra instancia lo retoma con `RetakeCount` 1 y sin filas parciales; el intento viejo ya no escribe ni termina.
  - `…_past_the_limit_of_retakes_…`: tres retomas y la cuarta caída falla con `RetriesExhausted` auditado, sin filas, y pide la siguiente.
  - `…_a_failure_that_may_heal_gives_the_turn_up_…`: Storage falla, el intento cede el turno y programa su retoma un minuto después; esa ejecución lo retoma en la otra instancia y valida.
  - `…_a_failure_that_repeats_ends_in_failed_by_the_limit_…` (MINOR 5056912117): con Storage caído, solo las ejecuciones del job (`Taken` y tres `Retaken`, con pausas de 1, 5 y 15 minutos) llegan a `RetriesExhausted`, auditan el motivo y piden la siguiente.
  - `…_another_tenant_neither_sees_…`: el trabajo de A, mientras espera (sin RLS, B lo tomaría), no existe en B ni deja filas; y la validación en curso de A no detiene la de B.
- `ImportAdmissionTests.RF_ADM_007_an_abort_whose_lock_of_the_tenant_does_not_come_in_time_…` (MINOR): otra transacción retiene el *applock*; la adjudicación falla con `UploadLeaseLost`, la reserva sigue en `Streaming` y, con el candado libre, se adjudica.
- Unitarias:
  - `ImportUploadCleanupTests` (MINOR): una adjudicación fallida da `AdjudicationUncertain`, con la métrica y el aviso, y sin llamadas al almacén; una que responde `false` sigue en `NotAdjudicated` sin aviso.
  - `ImportTurnTests` (4): uno en curso detiene a los demás; el plazo vencido o cedido vuelve a esperar; el orden entre clases, con el `Id` para desempatar; y las confirmaciones nunca tomadas por `AdmissionSequence`.
  - `ImportRowResolverTests` (6): cada clave y cada error en su columna, sin los valores; el jefe del archivo solo si su fila termina válida, también en cadena; un ciclo de jefes dentro del archivo (de dos y de tres filas) es error de sus filas y de las que cuelgan de ellas; O-3; el vector de `import-key/v1`; y el problema de archivo con su código.
- `ExportGenerationTests`: los servidores de Hangfire con la cola `imports` en el suyo.

### Mutaciones (parte 9f-2b-1)

Una por regla nueva: copia con `cp`, la mutación, la prueba, la restauración y `cmp` contra la copia (idéntico en las diez).

| Regla | Mutación | Prueba que falla |
|---|---|---|
| Uno en curso detiene el turno | `Next` ignora los que están en curso | `ImportTurnTests` (1 de 4) |
| Nunca tomadas por `AdmissionSequence` | se ordenan por `QueuedAtUtc` | `ImportTurnTests` (1 de 4) |
| La retoma borra las filas parciales | sin el `ExecuteDelete` | `…_a_fallen_attempt_is_taken_back_…` |
| Límite de retomas | `RetakeCount > RetakeLimit` | `…_past_the_limit_of_retakes_…` |
| Cada lote, compare-and-set sobre su intento | sin `AttemptId == …` | `…_a_fallen_attempt_is_taken_back_…` |
| Entrega repetida durante la validación | sin la comprobación de "en curso" del propio trabajo | `…_two_instances_never_hold_the_turn_…` |
| Un intento caído sin ceder el turno se queda en `Validating` | el job no programa la retoma con `InProgress` | `…_an_attempt_that_fell_…`, `…_when_the_abandon_did_not_reach_…`, `…_a_delivery_repeated_while_the_attempt_lives_…` |
| La versión exacta (`FileSha256`) | sin comparar el SHA-256 | `…_a_file_missing_changed_or_unreadable_…` |
| Razón social inactiva | no se comprueba el estado | `ImportRowResolverTests` (1 de 6) |
| Un ciclo de jefes del archivo queda `Valid` | sin la detección de ciclos | `…_a_cycle_of_managers_inside_the_file_…` |
| La subida encola su validación | sin `outbox.Add` | `StructureEndpointsImportsTests.RF_ADM_007_an_upload_streams_the_file_…` |
| MINOR 5055889464 | `return false` | `ImportAdmissionTests.RF_ADM_007_an_abort_whose_lock_…` |

### Cambios a docs propuestos (parte 9f-2b-1)

- 07 §5.2: `ImportValidationRequestedV1` como evento interno de Organization, o una nota de que los eventos internos de un módulo no van en el catálogo.
- 06 ENT-ImportJob (Retomas acotadas): un intento que sabe que cayó puede declararlo (`LastProgressAtUtc` nulo) para que el reintento lo retome sin esperar el plazo; y quién vuelve a encolar una validación cuyos reintentos de Hangfire se agotaron (`ImportMaintenanceJob`).
- 06 ENT-ImportJob (resolución del dueño, comentario 8073872451): la columna `FailureCode` (nula, acotada, lista cerrada, sin la fila 1) y lo que guarda `NormalizedJson` (la evidencia mínima versionada y protegida, nunca una copia del CSV); 07 `GET /imports/{id}` con `failureCode`.
- 05 §9.2: la cola `imports` con su servidor propio y 2 trabajadores por instancia.

### Rollback (parte 9f-2b-1)

- Revertir el PR. No tiene migraciones: el esquema es el de 9f-2a.
- Los eventos `ImportValidationRequestedV1` que queden en el *outbox* sin consumidor se marcan como fallidos y no tocan datos. Los jobs que queden en la cola `imports` sin su servidor no corren; se borran desde el panel de Hangfire.
- Los trabajos que hayan quedado en `Validating`, `Validated` o `Failed` no los lee el código anterior, salvo `GET /imports/{id}`, que muestra su estado. Con `Imports:Enabled` apagado no debería haber ninguno fuera de las pruebas.
- El MINOR se revierte con el resto: el *applock* no concedido volvería a contar como `NotAdjudicated`.
- En infraestructura, quitar `readsImports` deja al *worker* sin la configuración del contenedor; el rol se queda como estaba.

## 17. El código de falla y los errores por fila (parte 9f-2b-2)

Segunda y última parte de 9f-2b (§ plan, punto 6). Aplica la resolución del dueño sobre `FailureCode` (comentario 8073872451 del PR Eduard0corona/ChecadorDigital#535, registrada en §16) antes de publicar `/errors`, publica `GET /imports/{id}/errors` con su contrato y su cliente, y corrige los MINOR pendientes de la revisión de #535.

`Imports:Enabled` sigue apagado en todos los ambientes. Esta parte no acredita la compuerta de encendido de §15, la disponibilidad para piloto ni RF-ADM-007, y no cambia ningún plazo de retención. `NormalizedJson` sigue nulo (resolución 8073872451).

### Qué se construyó

- **`FailureCode`** (resolución del dueño 8073872451, la parte de `FailureCode`):
  - Migración `20261225210414_ImportJobFailureCode` de Organización, solo de expansión y compatible con N-1: `org.ImportJob.FailureCode varchar(64) COLLATE Latin1_General_100_BIN2 NULL`. Sin `NOT NULL`, sin valor por defecto y sin CHECK. El código anterior no mapea la columna y la deja nula; `tools/check_expand_contract.py` la acepta.
  - Lista cerrada de códigos estables (`ImportFailureCodes`): `ImportFileMissing`, `ImportFileChanged`, `ImportFileTooLarge`, `ImportFileNotText`, `ImportFileEmpty`, `ImportFileMalformed`, `ImportMissingColumns`, `ImportRepeatedColumn`, `ImportUnknownColumn`, `ImportTooManyRows`, `ImportKindNotSupported` y `RetriesExhausted`. Nunca texto libre, diagnósticos ni valores del archivo: `FailImportValidationCommand` recibe solo el código y rechaza uno fuera de la lista antes de tocar nada (sin escribir el valor en la excepción). Cada código tiene un mensaje genérico en español, el mismo para todo archivo.
  - Todo camino a `Failed` fija el código en el mismo compare-and-set de la transición, con `AppliedRows = 0`, el borrado de las filas parciales, la auditoría `ImportValidationFailed` con el código y la petición del siguiente turno, en una sola transacción bajo el *applock*: `FailImportValidationCommand` (archivo faltante, cambiado, demasiado grande, ilegible o de un tipo sin lector) y la toma que agota las retomas (`RetriesExhausted`).
  - **Sin la fila 1 artificial:** un fallo del archivo ya no escribe ninguna fila (`FileErrorsJson` y `HeaderRow` se retiraron). `RowNumber` 1 sigue siendo una posición real y no contamina los conteos, los errores por fila ni el alcance de retención.
  - `HaltReason` no cambia: sigue siendo la detención recuperable en `Committing` (9g). No se usa para `Failed`, y `KeyConflict` no está en la lista.
  - Los conteos de un `Failed` siguen en cero: una validación que no terminó no afirma `TotalRows` ni `ErrorRows`.
  - **Legado:** un `Failed` de 9f-2b-1 (solo en pruebas, con el interruptor apagado) queda con `FailureCode` nulo; no se reconstruye desde su fila 1. Se lee como una falla sin código, con el mensaje "La importación no se pudo validar: vuelve a subir el archivo.", y su fila 1 nunca se muestra (abajo).
- **`GET /imports/{id}`** gana `failureCode` y `failureMessage`: con `Failed`, el código (nulo en el legado) y su mensaje genérico; fuera de `Failed`, ambos nulos. Son propiedades nuevas de la respuesta, compatibles con v1. La descripción aclara que los conteos valen desde `Validated` y que en `Failed` son 0 y no son un resultado. La auditoría sigue siendo la prueba de la transición y del código, no la fuente del estado visible.
- **`GET /imports/{id}/errors`** (`Imports_ListErrors`; 07 §3 API-Admin-Organization, "`/imports/{id}/errors?cursor=`", y §1.5):
  - Permiso `Organization.Manage` (HR, ADM) y la misma regla de lectura que `GET /imports/{id}` (`ImportUploadRules.MayRead`: quien la subió o quien alcanza todo el tenant). Otro tenant (RLS), un alcance más estrecho que no la subió o un id que no existe: 404, la misma respuesta.
  - Respuesta `ImportErrorPage`: `{"items": [{"rowNumber", "errors": [{"column", "message"}]}], "nextCursor", "fileProblem"}`. `items` son las filas con `Status = 'Error'` en el orden del archivo (`rowNumber` como la hoja de cálculo: el encabezado es la fila 1); cada error lleva la columna de la plantilla (nula para toda la fila) y el mensaje, nunca el valor de la celda (se leen solo esas dos propiedades de `ErrorsJson`).
  - Paginación por cursor (07 §1.5): `limit` de 1 a 200, 50 por defecto; `nextCursor` nulo en la última página. El cursor es `NameCursor` con el último `rowNumber` y el id de la importación, ligado al filtro `importId`; un cursor mal formado, de otra importación o con un número que esta lista no escribió responde 400 `ValidationFailed` en `cursor`, igual que un `limit` fuera de rango.
  - Solo una validación terminada (`Validated`, `Committing` o `Committed`) muestra filas. Mientras no termina (`Uploaded`, `Validating`), `items` viene vacío, porque las filas se escriben por lotes y una retoma las borra.
  - Con `Failed`, `items` viene vacío y `fileProblem` lleva `{"code", "message"}` (los mismos de `failureCode` y `failureMessage`), sin una fila inventada. La fila 1 de un `Failed` del legado nunca se muestra. Fuera de `Failed`, `fileProblem` es nulo.
  - Política `read` de 07 §1.7 (por usuario, 600 por minuto), con su 429 en el contrato. Se agregó también a `GET /imports/{id}`.
  - En TST-050 (las compuertas de cada operación con `ImportAsync` como semilla) y en la suite de aislamiento entre tenants, como `Imports_Get`. `openapi/v1.json` regenerado y el cliente Orval de `packages/api-client` regenerado (`useImportsListErrors`, `ImportErrorPage`, `ImportRowErrorsView`, `ImportCellErrorView`, `ImportFileProblemView` e `ImportsListErrorsParams`).
- **MINOR de la revisión de #535:**
  - 5056803578: `BlobImportStore.ReadAsync` responde "no hay archivo" solo con `404 BlobNotFound`. Otro 404 (`ContainerNotFound`: un contenedor que falta o está mal configurado) se relanza, así que el intento cae y se reintenta en vez de hacer fallar la importación con `ImportFileMissing`.
  - 5056808578: `ImportRowResolverTests` comprueba la clave de negocio de la fila que solo tiene el error del centro (E-001 con GDL-09), y el comentario de la fila repetida ya no dice "still identified" (su número repetido es un error de su columna, así que no lleva clave).
  - 5056835272: prueba del *applock* de la toma (otra transacción retiene `imports:{TenantId}`; la toma espera y, pasados sus 10 s, falla con `ImportTurnLockNotGranted` sin tocar el trabajo, y el job lanza para que Hangfire reintente). La mutación "sin `LockAsync`" está en la tabla de abajo.
  - 5056926225 (TST-076): `ImportValidationTests` registra los mensajes de los módulos y del job (un `ILoggerProvider` en cada instancia y el `ILogger` del job en `RunAsync`, nivel `Trace`). En la validación, los archivos faltante, cambiado e ilegible y la falla que puede sanar se comprueba que ningún mensaje contiene Ana, Zamora, los demás nombres, un número de empleado (`E-\d{3}`), el RFC ni la ruta del *blob*, y que algo se registró; las tres pruebas llevan `[Trait("TST", "TST-076")]`.
  - 5056958801: §16 ya describe los reintentos de Hangfire como respaldo y separa el abandono fallido (el reintento lo encuentra `InProgress` y se programa para el plazo) de la programación fallida después de un abandono que sí se aplicó (el reintento lo retoma en el acto con `RetakeCount` + 1). Este segundo caso tiene ahora su prueba.
  - 5056959675: la rama `if (!abandoned) throw` tiene su prueba, con un despachador que lanza en `AbandonImportValidationCommand`: `RunAsync` lanza `ImportValidationNotFinishedException`, no programa nada, y la ejecución siguiente lo encuentra `InProgress` y se programa para el plazo. La prueba `…_when_the_abandon_did_not_reach_the_database_…` comprueba el `@@ROWCOUNT` (1). La mutación "`return` sin lanzar" está en la tabla.

### Supuestos y preguntas abiertas (parte 9f-2b-2)

- `SUPUESTO:` el legado se expone con `failureCode` nulo y no con un código inventado como `Unknown`: la base no guarda ninguno, y un nulo dice exactamente eso. El mensaje sí es el genérico de una falla sin código.
- `SUPUESTO:` un código que esta versión no conoce (escrito por una posterior mientras ambas corren) se lee con el mensaje de una falla sin código, en vez de fallar la lectura.
- `SUPUESTO:` el CHECK de los códigos y de "`Failed` tiene código" no entra en esta parte, como pide la resolución: llega en una parte posterior, cuando no quede ningún productor de la versión anterior (después de desplegar esta). Hasta entonces la lista cerrada la impone el código y la prueba `ImportFailureCodesTests`.
- `SUPUESTO:` solo se guarda el código; el mensaje del lector de 9f-1, que puede nombrar una posición o una columna de la plantilla, no se guarda, y la lectura muestra el mensaje genérico del código.
- `SUPUESTO:` `/errors` de un trabajo en `Expired` viene vacío: puede venir de `Uploaded` o de `Validating` con filas parciales, y 9f-2c decide qué queda de él.
- `SUPUESTO:` el cursor de `/errors` no está firmado, como el de las demás listas (`NameCursor`, SUPUESTO de BLK-F1-002); un cursor hecho a mano no alcanza nada que la consulta no permita, porque RLS, la regla de lectura y el filtro de la importación aplican a cada página.
- `SUPUESTO:` la política `read` de 07 §1.7 cubre las dos lecturas de importaciones (`Imports_Get` e `Imports_ListErrors`).
- `SUPUESTO:` el "CSV de errores protegido contra fórmulas" de 07 §1.11 es la descarga de la página de importación (9h); `/errors` responde JSON y no la implementa.
- `PREGUNTA ABIERTA:` ¿debe el problema del archivo llevar, además del mensaje genérico, un detalle estable y sin datos del archivo (por ejemplo, los nombres de las columnas de la plantilla que faltan con `ImportMissingColumns`) para UX-079? Hoy no lo lleva, que es lo más conservador; agregarlo es una propiedad nueva compatible con v1.

### Trazabilidad (parte 9f-2b-2)

- RF-ADM-007, **sin acreditarlo**: faltan el mantenimiento (9f-2c), la confirmación (9g) y la página (9h). No entra en `tools/gates/implemented-rf.txt`.
- `ImportValidationTests` (15 pruebas; antes 11):
  - `…_an_upload_is_validated_in_its_turn_…` (TST-076): ahora también `Validated` con errores reales por fila en `/errors` (fila 3 en `rfc_razon_social`, sin `fileProblem`) y `GET` sin `failureCode`.
  - `…_a_file_missing_changed_or_unreadable_fails_with_its_code_in_the_job_…` (TST-076): `ImportFileMissing`, `ImportFileChanged` e `ImportUnknownColumn` en `FailureCode`, sin filas, con la auditoría del código, conteos en cero, `GET` con su código y mensaje, `/errors` con `fileProblem` y sin filas, y la liberación del turno.
  - `…_the_failure_and_its_code_are_one_compare_and_set_with_the_audit_…` (nueva): la auditoría que falla revierte la transición, el código y el borrado de filas, sin pedir el siguiente; un código fuera de la lista no se escribe; la retoma deja al intento viejo sin poder fallar ni dejar su código; el intento vigente falla una vez y un duplicado no cambia nada.
  - `…_past_the_limit_of_retakes_…`: `FailureCode` `RetriesExhausted` en el mismo compare-and-set, conteos en cero y `fileProblem`.
  - `…_a_failure_that_may_heal_…` (TST-076): el tipo de la excepción sí se registra, y nada del archivo.
  - `…_an_abandon_that_fails_throws_…` (nueva, 5056959675) y `…_when_the_abandon_took_but_the_schedule_failed_…` (nueva, 5056958801).
  - `…_the_take_waits_for_the_lock_of_the_tenant_…` (nueva, 5056835272).
  - `…_when_the_abandon_did_not_reach_the_database_…`: el `@@ROWCOUNT` (1).
  - La retoma vieja, la entrega duplicada y el otro tenant siguen cubiertos por las pruebas de 9f-2b-1.
- `StructureEndpointsImportErrorsTests.RF_ADM_007_the_errors_of_an_import_are_its_rows_with_errors_by_pages_and_a_failed_file_is_one_problem_without_an_invented_row` (HTTP, nueva): páginas de 1 con su cursor y la última sin él, columna y mensaje de cada error, la fila válida fuera, el `Failed` con `failureCode`, `failureMessage` y `fileProblem` sin filas, el legado con su fila 1 oculta y sin código, `Validating` sin filas, los 400 de `limit` y `cursor` (también el de otra importación) y los 404 de otro tenant, de un alcance más estrecho y de un id que no existe.
- `ImportSchemaTests.RF_ADM_007_the_failure_code_is_a_nullable_bounded_column_without_a_check_…` (nueva): el `INSERT` del código anterior escribe un `Failed` con el código nulo; la columna es `varchar(64)`, nula, con la intercalación binaria y sin CHECK que la nombre.
- `ImportBlobStoreTests.RF_ADM_007_a_read_answers_no_file_only_when_the_blob_is_not_found_…` (nueva, Azurite): `BlobNotFound` es nulo y `ContainerNotFound` lanza.
- TST-050: `Imports_ListErrors` en las compuertas de cada operación y en la de aislamiento entre tenants.
- Unitarias: `ImportErrorsQueryTests` (1, nueva): `limit` de 1 a 200 y el cursor de esta importación, o 400 en `cursor` (mal formado, otro id con la huella de esta, un número no canónico o la huella de otra); `ImportFailureCodesTests` (2, nuevas): la lista cerrada, su longitud, su mensaje genérico, `KeyConflict` fuera y el legado; `EmployeeImportReaderTests`: todo código del lector está en la lista; `ImportRowResolverTests` (5; se retiró la prueba de `FileErrorsJson`): la clave de la fila con solo el error del centro.
- `MigrationsModelTests`: el modelo de Organización sin cambios pendientes con la migración nueva.

### Mutaciones (parte 9f-2b-2)

Cada mutación se aplicó sobre el código, se corrió la prueba indicada, se vio en rojo y se restauró el archivo (comparado byte a byte con su copia).

| Mutación | Prueba que la detecta | Resultado |
|---|---|---|
| Sin `FailureCode` en el compare-and-set de `FailImportValidationCommand` | `…_a_file_missing_changed_or_unreadable_fails_with_its_code_…` | roja |
| Sin `FailureCode` en el compare-and-set de `RetriesExhausted` de la toma | `…_past_the_limit_of_retakes_…` | roja |
| `Fail` sin borrar las filas parciales del intento | `…_the_failure_and_its_code_are_one_compare_and_set_…` | roja (la primera versión de la prueba no tenía fila parcial del intento vigente y quedaba verde; se le agregó) |
| La lista cerrada solo rechaza el nulo (`IsKnown` → `is null`) | `…_the_failure_and_its_code_are_one_compare_and_set_…` | roja |
| `/errors` de un `Failed` sin el problema del archivo aparte (cae a las filas) | HTTP `…_the_errors_of_an_import_…` y `…_a_file_missing_changed_or_unreadable_…` | rojas (2) |
| `/errors` muestra filas de una validación que no terminó | HTTP `…_the_errors_of_an_import_…` | roja |
| `/errors` sin el filtro `Status = 'Error'` | HTTP `…_the_errors_of_an_import_…` | roja |
| `/errors` sin `ImportUploadRules.MayRead` | HTTP `…_the_errors_of_an_import_…` | roja |
| El cursor sin comprobar que su id es la importación de la página | `ImportErrorsQueryTests` (unitaria) | roja (la prueba HTTP sola no la detectaba, porque el cursor de otra importación ya cambia la huella del filtro; se agregó la unitaria con la huella correcta y otro id) |
| `BlobImportStore` sin exigir `BlobNotFound` en el 404 | `ImportBlobStoreTests.…_a_read_answers_no_file_only_when_the_blob_is_not_found_…` | roja |
| "Sin `LockAsync`" en la toma (5056835272) | `…_the_take_waits_for_the_lock_of_the_tenant_…` | roja |
| "`return` sin lanzar" cuando el abandono falla (5056959675) | `…_an_abandon_that_fails_throws_…` | roja |

### Sin acreditar (parte 9f-2b-2)

- RF-ADM-007, la compuerta de encendido de §15 y la disponibilidad para piloto. `Imports:Enabled` sigue apagado.
- El CHECK de los códigos y de "`Failed` tiene código" (después de desplegar esta parte).
- `NormalizedJson` (resolución 8073872451): sigue nulo; su evidencia mínima versionada y protegida llega con 9g y 9f-2c.
- La prueba (iv) de la resolución 5056844821 (el mantenimiento encuentra el trabajo vencido) sigue siendo deuda de 9f-2c.
- La descarga del CSV de errores protegida contra fórmulas (9h).

### Cambios a docs propuestos (parte 9f-2b-2)

- 06 ENT-ImportJob: `FailureCode` vc(64)? con la lista cerrada de códigos, fijado por el compare-and-set de la transición a `Failed`; nulo fuera de `Failed` y en el legado; sin la fila 1 como marcador de un fallo del archivo; el CHECK cuando no queden productores anteriores.
- 07 §3 (API-Admin-Organization): `GET /imports/{id}` con `failureCode` y `failureMessage`, y `GET /imports/{id}/errors` con su forma (`items` con `rowNumber` y `errors` de columna y mensaje, `nextCursor` y `fileProblem`), sus filas solo de una validación terminada y el problema del archivo aparte en `Failed`.
- 07 §1.7: la política `read` en las lecturas de importaciones.

### Comandos (parte 9f-2b-2)

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores, 0 advertencias.
- `dotnet format Jornada.slnx --verify-no-changes --include <archivos .cs tocados>`: sin cambios.
- `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release`: 779/779.
- `dotnet test --project tests/Jornada.Api.Tests -c Release` (incluye `OpenApiDocumentTests` contra `openapi/v1.json` regenerado): 319/319.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release`: 241/241.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release -- --filter-class "*Import*" --filter-class "*Tst050*" --filter-class "*RlsCoverage*" --filter-class "*DatabasePermissions*" --filter-class "*SchemaTests" --filter-class "*MigrationsModel*" --filter-class "*OutboxPermissions*" --filter-class "*ApiOperation*"`: 187/187. `-- --filter-method "*Import*" --filter-method "*RF_ADM_007*"` (incluye las pruebas HTTP de `StructureEndpointsTests`): 42/42. `ImportValidationTests` después de los últimos cambios: 15/15.
- `pnpm --filter @jornada/api-client generate`; `pnpm -r typecheck`, `pnpm -r lint`, `pnpm --filter @jornada/api-client test` (61/61) y `pnpm run format:check`: en verde.
- `python3 tools/check_banned_packages.py`, `tools/check_rf_tests.py`, `tools/check_sec_tests.py`, `tools/check_conventional_commits.py --base origin/main --head HEAD` y `tools/check_expand_contract.py --base origin/main --head HEAD`: OK.

### Rollback (parte 9f-2b-2)

- Revertir el PR. La migración `ImportJobFailureCode` es solo de expansión y se puede dejar aplicada: el código anterior no mapea `FailureCode` y la deja nula. Si se quiere quitar, primero el código y luego el `Down` de la migración.
- Con el código anterior, un fallo del archivo vuelve a escribirse como la fila 1 y `/errors` desaparece del contrato (con el interruptor apagado no hay clientes reales). Los `Failed` escritos por esta parte conservan su `FailureCode`, que el código anterior ignora, y no tienen fila 1.
- El cliente regenerado se revierte con el resto; la web todavía no usa `/errors` (9h).
- Los MINOR se revierten con el resto: `ContainerNotFound` volvería a leerse como archivo faltante.

## 18. El mantenimiento: vencimiento y recuperación del turno (parte 9f-2c-1)

Primera de las dos partes de 9f-2c. `ImportMaintenanceJob` (05 §9.2: "horario, por tenant", cola `maintenance`) vence los trabajos que no llegaron a `Committing` y recupera el turno del tenant. **No borra ningún archivo ni ninguna fila**, tampoco las filas parciales de un `Validating` que vence (resolución del dueño 8093441960): la limpieza del CSV bajo el candado de las retenciones, los huérfanos de `ImportUpload`, la purga de `ImportReceipt`, R-OPS y el WAF son 9f-2c-2, que depende de la frontera de Compliance de la compuerta de encendido (resolución 8070338663, punto 1). `Imports:Enabled` sigue apagado.

### Qué se construyó

- **`MaintainImportsCommand`** (`Importing/ImportMaintenance.cs`), en una transacción bajo el *applock* `imports:{TenantId}`:
  - **Vencimiento** (06 ENT-ImportJob, Transiciones): cada trabajo en `Uploaded`, `Validating` o `Validated` cuyo `CreatedAtUtc` tiene 24 h o más pasa a `Expired`, del más antiguo al más nuevo. Es un compare-and-set sobre el estado, el `AttemptId` y `AppliedRows = 0` que encontró, que también limpia `AttemptId`. Un intento en curso pierde así el turno sin demora: sus escrituras y su cierre son compare-and-sets sobre su intento y ya no afectan nada. **Todas las filas se quedan**. Las parciales de un `Validating` quedan como *validación incompleta*: no acreditan resultados, no cuentan como válidas, `TotalRows`, `ValidRows` y `ErrorRows` no cambian y el trabajo nunca se presenta como validado. Las de un `Validated` se quedan como estaban. Su limpieza es R-OPS (30 días desde el estado terminal, bajo las retenciones, 9f-2c-2), así que el vencimiento no consulta retenciones ni hace nada destructivo. Cada transición que el compare-and-set confirma se audita una sola vez: `ImportExpired`, actor el sistema (sin usuario), `{"from": <estado ganado>}`, sin datos del archivo, filas, hashes ni datos personales. La auditoría va en la misma transacción que la transición, la liberación del turno y la petición de la siguiente. `Committing` no vence.
  - **Plazo único** (resolución 8093441960, condición 1): `ImportVocabulary.ValidityTerm`, 24 h, una constante normativa inicial y no una opción. Es el mismo reloj para los dos lados complementarios: la admisión de la confirmación de 9g exige `CreatedAtUtc > ahora − ValidityTerm`, y el vencimiento ocurre en `<=`. Cualquier cambio requiere una decisión versionada de plataforma, compartida por los dos lados y por todas las instancias, y nunca reescribe un vencimiento ya confirmado. La admisión de 9f-2a no usaba un plazo de 24 h (su `ImportUploadRules.Window` de 1 h es otra cosa: la ventana de subidas), así que no había otra constante que unificar.
  - **Ceros aplicados** (06: "si no se puede comprobar, el job no cambia de estado y se alerta"): un trabajo vencido con `AppliedRows` distinto de cero, o cuyo compare-and-set no afecta la fila, no cambia; se cuenta como `unverifiable`, con la métrica y el aviso 3919.
  - **Recuperación del turno**: después, con `ImportValidationRules.ReleaseAsync` (la misma de los cierres, que ahora devuelve el trabajo pedido), si ninguna importación del tenant está en curso y una espera, se pide su validación por el *outbox* (`ImportValidationRequestedV1`). Esa espera es una subida, o una validación cuyo intento cayó sin ceder el turno y cuya ejecución se perdió o agotó los reintentos de Hangfire. La toma existente decide con sus compare-and-sets: la retoma, o la lleva a `Failed` con `RetriesExhausted` si pasó el límite, y pide la siguiente. Cierra el `SUPUESTO` de 9f-2b-1 sobre `ImportMaintenanceJob` y la prueba (iv) de la resolución 5056844821.
- **`ImportMaintenanceJob`**: corre dentro de su tenant (`TenantJobFilter`), sin reintentos de Hangfire (la corrida de la hora siguiente hace lo mismo). Un fallo (el candado que no llega, SQL) se registra con su código o el tipo de la excepción (aviso 3920, métrica `failed`) y no se lanza. Una corrida con efectos registra sus conteos (3918).
- **`ImportMaintenanceFanOut`** (`[PlatformJob]`) encola uno por tenant en operación (`ITenantDirectory.ListOperatingAsync`) en la cola `maintenance`. **`ImportMaintenanceSchedule`** lo registra al arrancar el *worker*, cada hora en el minuto 20 UTC; si no puede, el *worker* arranca igual y lo registra al siguiente arranque (error 3921, solo con el tipo de la excepción).
- **Métrica** `imports.maintenance` por estado (`expired`, `unverifiable`, `requested`, `failed`); `unverifiable` y `failed` son alertas a operación. Los registros (3918 a 3921) llevan conteos, códigos y tipos; nunca un trabajo, una ruta ni una fila.
- **Solo el *worker***: `AddOrganizationWorker` registra el job, el *fan-out* y el calendario; la API no.
- Sin migraciones: el vencimiento usa columnas que ya existían.

### Supuestos y preguntas abiertas (parte 9f-2c-1)

- La acción de auditoría `ImportExpired` (con `from`): **resuelta por el dueño (8093441960); formalización documental pendiente** (06 ENT-ImportJob, 07 §1.11 y el catálogo de auditoría, y la referencia en 05 §9.2, en un PR de documentación aparte).
- `SUPUESTO:` "ningún efecto con `SourceId` = el job" (06) se cumple porque todavía no hay confirmación (9g): ningún trabajo llega a `Committing` ni aplica filas. Es una prueba estructural de inexistencia durante este corte deshabilitado; la condición 2 de abajo es requisito de 9g.
- `SUPUESTO:` el mantenimiento pide la validación del que espera aunque ya haya una pedida y aún sin tomar. La entrega repetida es idempotente por diseño (9f-2b-1: `NotItsTurn`, `InProgress` o `NothingToDo`) y cuesta a lo más un job por hora y tenant.
- `SUPUESTO:` el minuto 20 de cada hora, para no coincidir con los jobs del minuto 0.
- `SUPUESTO:` un trabajo vencido que estaba en `Validating` libera el turno en la misma transacción (la petición de la siguiente sale de `ReleaseAsync`).

**Condiciones del dueño para 9g y 9f-2c-2, antes de habilitar** (resolución 8093441960):

1. **Plazo único y complementario.** La admisión de la confirmación (9g) usa `ImportVocabulary.ValidityTerm` con `>`, y el vencimiento con `<=`; no hay un segundo reloj configurable. Si algún día se configura: un *snapshot* o versión por trabajo, o un *rollout* coherente; rechazo de configuración incompatible entre instancias; y nunca se reescriben vencimientos ya confirmados.
2. **La prueba de cero efectos no es solo `AppliedRows = 0`.** En la misma transacción y la misma barrera de concurrencia, 9g debe comprobar que no hay filas `Applied`/`Isolated` y que no hay efectos duraderos por `SourceId` en los módulos pertinentes, mediante contratos autorizados. Un estado incoherente o un resultado desconocido conserva el trabajo, la evidencia y el archivo, alerta y no permite reimportar. Pruebas al límite, de concurrencia con la admisión, de *worker* viejo, retoma, *replay* y *rollback*, de RLS y de multiinstancia.
3. **No confundir descartar el trabajo parcial de una retoma con purgar evidencia al expirar.** La excepción de 06 (Validación interrumpida) autoriza borrar las filas parciales al retomar para repetir la validación; no autoriza un borrado terminal inmediato. Al vencer, las filas se conservan como validación incompleta, el alcance queda indeterminado y 9f-2c-2 conserva la referencia privada al *blob*. Borrar parciales al vencer requeriría una excepción formal con Compliance y hold, con preservación de alcance y evidencia. Ninguna limpieza destructiva real ocurre fuera de los cinco puntos de la compuerta 8070338663, y el borrado nunca retrasa la liberación del turno.

### Trazabilidad (parte 9f-2c-1)

- RF-ADM-007, **sin acreditarlo**: faltan 9f-2c-2, la confirmación (9g) y la página (9h). No entra en `tools/gates/implemented-rf.txt`.
- `ImportValidationTests` (21 pruebas; antes 15; las nuevas en `ImportValidationTests.Maintenance.cs`):
  - `…_a_job_that_did_not_reach_committing_expires_24_hours_after_its_upload_and_an_attempt_in_progress_loses_its_turn_and_keeps_its_rows_as_incomplete` (TST-076): su último milisegundo no vence nada ni pide nada mientras el intento vive. Pasado el plazo vencen `Uploaded`, `Validating` y `Validated`, cada uno con un solo `ImportExpired` del sistema (sin usuario) y su `from`. El `Validating` tenía su intento vivo: pierde el turno (`AttemptLost` al escribir y al cerrar), conserva su fila parcial y sus contadores siguen en cero. El `Validated` conserva sus filas. el `Committing` detenido no vence; el trabajo dentro del plazo se pide; correr otra vez no vence nada más; el registro 3918 sin datos del archivo ni rutas.
  - `…_a_job_past_the_term_with_rows_applied_is_left_as_it_is_…`: `unverifiable`, sin cambio ni auditoría, con el aviso 3919.
  - `…_a_validation_that_fell_without_a_pending_run_is_asked_for_again_…` (prueba iv de 5056844821): antes del plazo no se pide; después, el mantenimiento lo pide y la toma lo retoma; tras la cuarta caída lo pide otra vez, la toma lo lleva a `Failed` con `RetriesExhausted` y se pide el siguiente, que se toma.
  - `…_the_maintenance_of_another_tenant_neither_expires_nor_asks_for_the_imports_of_this_one`: RLS.
  - `…_the_expiry_of_a_partial_validation_asks_no_legal_hold_and_deletes_neither_its_rows_nor_its_file`: con las retenciones no disponibles (`ILegalHoldQueries` falla y cuenta cada consulta), el `Validating` vence sin consultarlas, sin borrar su fila, su `BlobPath` ni su archivo, y su cierre tardío da `AttemptLost`.
  - `…_the_expiry_and_its_audit_are_one_transaction_…` (MINOR 5060596249 de la revisión): con un `Validating` vencido con una fila escrita y otro trabajo en espera, si la auditoría falla `MaintainAsync` lanza; el trabajo sigue en `Validating` con su intento (que todavía escribe), la fila sigue, no hay auditoría y no se pidió ninguna validación.
- Unitarias, `ImportMaintenanceScheduleTests` (6 casos, nuevas): el *fan-out* (uno por tenant, cola `maintenance`, su tenant como argumento, `[PlatformJob]` solo en el *fan-out*), el calendario (`import-maintenance`, `20 * * * *`, `Etc/UTC`, `maintenance`), el registro que falla (3921 sin el mensaje; la cancelación no se traga), solo el *worker*, la corrida que falla (3920 con el código o el tipo, nunca lanzada; la cancelación sí) y el plazo único (`ValidityTerm` = 24 h; no existe `ImportMaintenanceOptions`).
- `ReviewedLogParameters`: `ImportMaintenanceJob.LogFailed.failure` y `ImportMaintenanceSchedule.LogNotRegistered.exceptionType`.

### Mutaciones (parte 9f-2c-1)

Cada mutación se aplicó sobre `ImportMaintenance.cs`, se corrió `ImportValidationTests` (21) y se restauró el archivo desde su copia. Se rehicieron tras la resolución 8093441960 y el MINOR 5060596249.

| Mutación | Resultado |
|---|---|
| Borra las filas del `Validating` al vencer (el `ExecuteDelete` anterior) | rojas (2) |
| Confirma la transacción antes de la auditoría (auditoría fuera de la transacción) | rojas (4) |
| Se traga el fallo de la auditoría y sigue | roja (1) |
| `CreatedAtUtc < cutoff` en vez de `<=` (el milisegundo del plazo) | rojas (4) |
| Sin la comprobación de `AppliedRows` (ni la previa ni la del compare-and-set) | roja (1) |
| Sin la recuperación del turno (`ReleaseAsync`) | rojas (2) |
| `Committing` entre los que vencen | roja (1) |
| Sin la auditoría `ImportExpired` | rojas (2) |
| Sin `AttemptId` en el compare-and-set (corrida en `1579f6a8`) | **verde, equivalente**: bajo el *applock* nadie cambia `AttemptId` entre la lectura y el compare-and-set (las tomas y retomas lo toman; las escrituras de filas solo renuevan `LastProgressAtUtc`). Se conserva como defensa. |

### Sin acreditar (parte 9f-2c-1)

- RF-ADM-007, la compuerta de encendido de §15 (sus cinco puntos siguen abiertos) y la disponibilidad para piloto. `Imports:Enabled` sigue apagado.
- **9f-2c-2**: la limpieza del CSV de los trabajos terminados y de las reservas huérfanas o vencidas de `ImportUpload` (consulta de retención con el alcance de las filas o la regla de nivel tenant, borrado idempotente, verificación y `ImportFileDeleted`) bajo la frontera de Compliance; el *fence* del escritor tardío y la verificación de las rutas inciertas; la purga firmada `retention.usp_PurgeImportReceiptsOlderThan`; R-OPS (borrar `ImportJob` e `ImportJobRow` a los 30 días con la misma regla); la regla del WAF para `POST /imports`.

### Cambios a docs propuestos (parte 9f-2c-1)

Van en un PR de documentación aparte (resolución 8093441960):

- 06 ENT-ImportJob (Transiciones y bitácora): `ImportExpired` junto a `ImportValidated` e `ImportValidationFailed`, como hecho del sistema, una sola vez por transición confirmada por el compare-and-set, con `scope.from` (`Uploaded|Validating|Validated`) y el destino `Expired` implícito. Además: que el vencimiento de un `Validating` conserva sus filas parciales como validación incompleta, limpia `AttemptId`, libera el turno y pide el siguiente; que las filas solo se borran en R-OPS bajo las retenciones; y que el plazo de 24 h es uno solo para la admisión (`>`) y el vencimiento (`<=`).
- 07 §1.11 y el catálogo de acciones de auditoría: `ImportExpired`, `ImportValidated` e `ImportValidationFailed` (este último con un código estable del catálogo).
- 05 §9.2 (`ImportMaintenanceJob`): la recuperación del turno (pedir la validación del que espera cuando ninguno está en curso) como parte del job, y la referencia a `ImportExpired`.

### Comandos (parte 9f-2c-1)

- `dotnet build src/Hosts/Jornada.Worker -c Release`: 0 advertencias.
- `dotnet test tests/Jornada.Modules.Organization.Tests -c Release`: 785/785.
- `dotnet test tests/Jornada.ArchitectureTests -c Release`: 241/241.
- `dotnet test tests/Jornada.IntegrationTests -c Release --filter-class "*ImportValidationTests"`: 21/21.
- `dotnet format whitespace --verify-no-changes` sobre los archivos tocados: sin cambios.
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD`: OK.

### Rollback (parte 9f-2c-1)

- Revertir el PR. Sin migraciones ni estado nuevo: el calendario `import-maintenance` queda registrado en Hangfire hasta que se quite (`RemoveIfExists`) o hasta que su tipo desaparezca y Hangfire lo marque como inválido; no hace nada sin el código.
- Los trabajos ya vencidos se quedan en `Expired` con su auditoría (append-only) y con sus filas, que R-OPS (9f-2c-2) limpiará bajo las retenciones; revertir no las borra ni las reactiva. Con el interruptor apagado no hay subidas reales, así que en los ambientes desplegados no hay ninguno.


## 19. La admisión de la confirmación (parte 9g-1)

Primera parte de 9g: solo la **admisión** de `POST /imports/{id}/commit` (07 §3 API-Admin-Organization; 06 ENT-ImportJob, Transiciones y Admisión). La importación pasa de `Validated` a `Committing` en la petición; **no se aplica ninguna fila, no se encola nada y no hay consumidor**: `ImportCommitJob` llega en 9g-3. `Imports:Enabled` sigue apagado, así que en los ambientes desplegados la ruta responde 503.

### Qué se construyó

- **`POST /imports/{importId}/commit`** (`Imports_Commit`, `Importing/ImportEndpoints.cs`): `Organization.Manage` (HR, ADM), el mismo `Contract` (RF-ADM-007, SEC-027, SEC-029) y `Idempotency-Key` con el *middleware* normal, que guarda y repite la respuesta. Cuerpo `{ "mode": "ValidOnly" | "AllOrNothing" }` (`ImportVocabulary.CommitModes`); otro valor, o sin él, 400 `ValidationFailed` en `mode`. Con `Imports:Enabled` apagado, 503 con `Retry-After: 60` antes de todo (como `POST /imports`). Responde 202 con `Location` y `ImportView` en `Committing`.
- **`CommitImportCommand`** (`Importing/ImportCommits.cs`), en la transacción del despachador:
  1. `DpaGuard`: sin el contrato de encargo vigente, 409 `DpaNotAccepted` (PRV-001).
  2. El *applock* `imports:{TenantId}` (`ImportUploadRules.LockAsync`) antes de leer nada; después, `now = ImportClock.Now(timeProvider)`.
  3. El trabajo: si no existe, es de otro tenant (RLS) o `!ImportUploadRules.MayRead` (ni lo subió ni alcanza todo el tenant), 404 `NotFound` con el mensaje de `GET /imports/{id}`.
  4. El **contador de admisión** del tenant (`org.ImportAdmissionCounter`), leído bajo el candado: se inserta con 1 o se incrementa en uno. Nunca un `MAX` sobre `ImportJob`, cuyas filas se purgan.
  5. El **compare-and-set** `WHERE Id = @id AND Status = 'Validated' AND CreatedAtUtc > now − ValidityTerm` (el lado complementario del vencimiento, condición 1 de 8093441960), que fija `Status = Committing`, `CommitMode`, `CommitRequestedByUserId`, `CommitRequestedAtUtc = now`, `AdmissionSequence`, `QueuedAtUtc = now`, `AttemptId = null` y `UpdatedAtUtc`/`UpdatedByUserId`. Si no afecta una fila, 409 `InvalidStateTransition` (no está `Validated`, ya se confirma o terminó, o pasaron las 24 h aunque el mantenimiento no haya corrido).
  6. La auditoría `ImportCommitRequested` (entidad `ImportJob`, `{ mode, admissionSequence }`, sin datos personales ni del archivo).
- **Reversión del incremento**: el `TransactionBehavior` del despachador confirma solo un resultado exitoso y revierte uno fallido o una excepción (`IUnitOfWork`). Por eso el 409 del compare-and-set revierte también el incremento del contador: ningún trabajo recibe ni pierde una posición, y los rechazos no dejan huecos (06). Las pruebas lo verifican contra SQL.
- El `SUPUESTO` de `ImportValidationRules.ReleaseAsync` ahora dice que la admisión existe (9g-1), pero el consumidor llega en 9g-3: hasta entonces una confirmación admitida espera en `Committing` con `AttemptId` nulo (solo alcanzable con `Imports:Enabled` encendido, es decir, en las pruebas).
- TST-050: `Imports_Commit` con su *fixture* (una importación `Validated` recién subida por otra persona, la misma clave para los mismos ids, así que la segunda credencial recibe la repetición) y en la lista de operaciones con ids. `openapi/v1.json` y `packages/api-client/src/generated` regenerados. Sin migraciones: el esquema de 9f-2a ya tenía las columnas y el contador.

### Supuestos y preguntas abiertas (parte 9g-1)

- **PA-1, resuelta por el dueño (8102966656):** el éxito es **202 Accepted** con `Location` al `GET /imports/{id}` e `ImportView` en `Committing`, también para la reanudación de 9g-2. Admite el trabajo; no acredita filas aplicadas ni garantiza que termine.
- **PA-3, resuelta por el dueño (8102966656):** la acción es **`ImportCommitRequested`** con `{ mode, admissionSequence }`. Registra la admisión aceptada, no la solicitud HTTP ni las filas aplicadas. El actor es el usuario autenticado real (`ActorKind = User`) y coincide con `CommitRequestedByUserId` y `UpdatedByUserId`, no con quien subió el archivo. Hay una sola entrada por *compare-and-set* exitoso, en la misma transacción que el contador y el trabajo, sin CSV, filas, hashes ni datos personales. La reanudación de 9g-2 tendrá su propio `ImportCommitResumed`, sin otra posición ni cambios a la entrada original.
- **Respuesta perdida tras el commit (8102966656).** El comando marca la clave `Committed` en su propia transacción (`IdempotencyCommitParticipant`). Si la respuesta no llega a guardarse, la misma clave recibe **409 `Conflict` sin `Retry-After`**, con un detalle que remite al recurso (`AppliedWithoutResponse` del *middleware*). No hay otra admisión, otra posición ni otra auditoría, y nunca se responde un 202 por encontrar el trabajo en `Committing`. Otra clave recibe el 409 `InvalidStateTransition`. Para repetir el 202 en ese intervalo haría falta guardar la respuesta durable junto con el comando; es un cambio transversal del *middleware* que no entra en esta parte.
- `SUPUESTO:` todavía no se encola nada (`ImportCommitJob` es de 9g-3). 06 encola en la misma transacción cuando exista. **Hecho en 9g-3a** (§21): la admisión encola `ImportCommitRequestedV1` en su transacción.
- `SUPUESTO:` la admisión exige el contrato de encargo vigente (`DpaGuard`) como la subida: los datos de los trabajadores entran al tenant con la confirmación. 06 y 07 no lo dicen para el `commit`.
- `SUPUESTO:` un candado del tenant que no llega a tiempo responde **503 con `Retry-After: 1`**, no el 409 `UploadLeaseLost` de la subida: la contención es transitoria, el candado que no llegó no decidió ni escribió nada, y un reintento en un momento puede tomarlo. 07 no tiene código para este caso. (Redacción corregida en 9g-2 por 8104187946: el motivo no es la caché de la clave. `SqlIdempotencyStore.CompleteAsync` ya descarta una reserva en curso cuya respuesta es 400 o más, así que un 409 sin commit tampoco quedaría guardado; ver §20.)
- Un cuerpo ausente o un JSON mal formado lo rechaza el *binding* de ASP.NET (400) antes del endpoint, también con las importaciones apagadas. Un cuerpo JSON válido con cualquier `mode` recibe el 503 antes de validarse.

### Trazabilidad (parte 9g-1)

- RF-ADM-007 (CA2), **sin acreditarlo**: faltan la confirmación (9g-3), 9f-2c-2 y la página (9h). No entra en `tools/gates/implemented-rf.txt`, y ninguna prueba nueva lleva el prefijo `RF_ADM_007_CA`.
- `StructureEndpointsTests.ImportsCommit.cs` (6 pruebas, con un reloj detenido en la API y los *tokens* validados con el reloj real):
  - `…_a_commit_of_a_validated_import_is_admitted_with_the_next_position_of_the_counter_of_its_tenant`: 202 con `Location`, `Committing` y el modo; el actor de la auditoría (`User`) y `CommitRequestedByUserId` son el id conocido del usuario de la sesión, `UpdatedByUserId` es el mismo y quien subió el archivo es otro; en SQL `AdmissionSequence = 1`, `CommitRequestedAtUtc = QueuedAtUtc = now`, `AttemptId` nulo, contador en 1, un `ImportCommitRequested` con `ValidOnly:1` y nada en el *outbox*; la siguiente recibe 2; tras borrar los trabajos (purga), la siguiente recibe 3; 404 a un alcance menor que no la subió, a otro tenant y a un id inexistente, sin cambios; el contador de cada tenant es suyo.
  - `…_concurrent_commits_of_one_tenant_take_distinct_positions_under_its_lock`: 2 y después 6 peticiones a la vez (`Task.WhenAll`), todas 202, con posiciones distintas y sin huecos, y una sola `ImportCommitRequested` por admisión (8 entradas, 8 posiciones).
  - `…_a_lost_response_after_the_commit_never_admits_again_nor_answers_success_to_another_request`:
    - el *replay* con la misma clave después de que el trabajo avanza repite el 202 original (`Committing`), no el estado actual;
    - otra clave sobre el mismo trabajo da 409;
    - otro usuario con la misma clave da 422;
    - la clave `Committed` sin respuesta (el corte entre el commit y el guardado) da 409 `Conflict` sin `Retry-After` ni *replay*, otra clave da `InvalidStateTransition` y el trabajo queda igual;
    - contador en 2 y una auditoría por trabajo.
  - `…_a_commit_of_an_import_not_validated_or_past_its_24_hours_is_a_409_that_changes_nothing_and_rolls_the_counter_back`: 409 `InvalidStateTransition` para `Committing` (ya admitida), `Uploaded`, `Validating`, `Committed`, `Failed`, `Expired`, `Validated` subida hace exactamente 24 h y hace 3 días. Después de cada 409: la fila igual (con su `RowVersion`), el contador en su valor anterior y ninguna auditoría nueva. Con un milisegundo dentro del plazo (la precisión de `CreatedAtUtc`) se admite con la posición siguiente.
  - `…_the_same_key_repeats_the_admission_without_another_position_and_a_mode_outside_the_list_is_a_400`: `Partial`, `validonly` y `{}` dan 400 en `mode` sin escribir nada; la misma clave con el mismo cuerpo repite byte por byte con `Idempotent-Replayed: true`, sin otra posición ni otra auditoría; con otro cuerpo, 422 `IdempotencyKeyReused`.
  - `…_a_commit_is_refused_while_imports_are_off_and_without_the_agreement_and_then_changes_nothing`: sin contrato, 409 `DpaNotAccepted`; apagado, 503 con `Retry-After: 60` (también con un `mode` inválido) y la clave queda libre; ni contador, ni cambio, ni auditoría.
- TST-050 (`Tst050Tests`): la nueva operación en las suites de permisos (SEC-029) y de aislamiento (SEC-003).

### Mutaciones (parte 9g-1)

Cada mutación se aplicó sobre `ImportCommits.cs`, se corrió la prueba indicada y se restauró el archivo desde su copia.

| Mutación | Resultado |
|---|---|
| `CreatedAtUtc >= now − 24 h` en vez de `>` | roja: `…_not_validated_or_past_its_24_hours_…` (la de exactamente 24 h se admite) |
| Sin el *applock* | roja: `…_concurrent_commits_…` (un 500 por la clave duplicada del contador) |
| La posición con `MAX(AdmissionSequence)` sobre `ImportJob` | roja: `…_is_admitted_with_the_next_position_…` (tras la purga recibe 1, no 3) |
| Sin `Status = 'Validated'` en el compare-and-set | roja: `…_not_validated_or_past_its_24_hours_…` (un `Committing` se admite otra vez) |

### Sin acreditar (parte 9g-1)

- RF-ADM-007 y la compuerta de encendido de §15. `Imports:Enabled` sigue apagado.
- **9g-2 y 9g-3**: aplicar las filas (`ImportCommitJob`, su toma del turno por `AdmissionSequence`, la reanudación, la detención, `ImportReceipt`) y la comprobación de cero efectos de la condición 2 de 8093441960 antes de `Failed`.

### Cambios a docs propuestos (parte 9g-1)

Van en un PR de documentación aparte, como pide 8102966656:

- 07 (fila de `POST /imports/{id}/commit`): el código de éxito (202 con `Location` e `ImportView`, PA-1 resuelta), el 503 de la función apagada y el del candado que no llega, y `DpaNotAccepted`.
- 06 ENT-ImportJob y el catálogo de auditoría de 07: `ImportCommitRequested` con `{ mode, admissionSequence }` (PA-3 resuelta) y la revalidación de autorización, modo, archivo y hash, evidencias y política al ejecutar o reanudar.

### Comandos (parte 9g-1)

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias.
- `dotnet test tests/Jornada.ArchitectureTests -c Release`: 241/241.
- `dotnet test tests/Jornada.Modules.Organization.Tests -c Release`: 785/785.
- `dotnet test tests/Jornada.IntegrationTests -c Release -- --filter-class "*Import*" --filter-class "*StructureEndpointsTests" --filter-class "*Tst050Tests" --filter-class "*ApiOperationTests"`: 225/225 (incluye las 5 nuevas, `Tst050Tests` y las clases `*Import*`).
- `pnpm --filter @jornada/api-client generate`, `typecheck` y `lint`; `pnpm run format:check`: sin cambios ni hallazgos.
- `dotnet format whitespace --verify-no-changes` sobre los archivos tocados: sin cambios.

### Rollback (parte 9g-1)

- Revertir el PR. Sin migraciones. Con el interruptor apagado ninguna importación real llegó a `Committing`. Donde estuviera encendido (las pruebas), una admitida se quedaría en `Committing` sin consumidor y no vencería (06: `Committing` no vence). El contador y la auditoría `ImportCommitRequested` se quedan: el contador solo ordena, y la auditoría es append-only.

## 20. La reanudación de la confirmación (parte 9g-2)

Segunda parte de 9g: la **reanudación** de una confirmación detenida en `Committing`, en la misma petición `POST /imports/{id}/commit` con el mismo `mode` (06 ENT-ImportJob, Detención en `Committing` y Efectos parciales o inciertos → Concurrencia de la reanudación; resoluciones del dueño 8102966656 y 8104187946 en #551). Como en 9g-1, **no se aplica ninguna fila, no se encola nada y no hay consumidor**: `ImportCommitJob`, que detiene los trabajos y los toma, llega en 9g-3. En este corte solo se llega a un trabajo detenido sembrándolo en SQL (las pruebas). `Imports:Enabled` sigue apagado.

### Qué se construyó

- **`CommitImportHandler`** (`Importing/ImportCommits.cs`), mismo orden que 9g-1: `DpaGuard` → *applock* `imports:{TenantId}` → `now` → el trabajo (404 con `MayRead`). Después:
  1. **Compare-and-set de la reanudación**, en la transacción de la petición: `UPDATE org.ImportJob WHERE Id = @id AND Status = 'Committing' AND HaltedAtUtc IS NOT NULL AND CommitMode = @mode AND HaltReason = <el leído>`. Fija `CommitResumedByUserId` = autor, `QueuedAtUtc = now`, `AttemptId = null`, limpia `HaltReason` y `HaltedAtUtc`, y fija `UpdatedAtUtc`/`UpdatedByUserId`. **No toca** `AdmissionSequence`, `CommitRequestedByUserId`, `CommitRequestedAtUtc`, `CommitMode`, `AppliedRows` ni el contador de admisión. No comprueba las 24 h de la subida: solo cuentan antes de `Committing` (06).
  2. Si afecta una fila: la auditoría **`ImportCommitResumed`** y 202 con la vista, igual que la admisión (PA-1 de 9g-1).
  3. Si no: el camino de admisión de 9g-1 sin cambios (incremento del contador y compare-and-set sobre `Validated`). Si también falla, 409 `InvalidStateTransition`, y el resultado fallido revierte el incremento. Así, un trabajo detenido con otro modo, uno en `Committing` sin detención (en curso o esperando su primer turno), uno ya reanudado por otra petición y cualquier otro estado reciben 409 sin efectos: ni contador, ni auditoría, ni cambio en la fila (tampoco en `RowVersion`).
- La condición extra `HaltReason = <el leído>` asegura que la auditoría nombra el motivo que esta petición limpió. Dos reanudaciones se serializan con el candado, y una detención solo se fija sobre un trabajo no detenido. Si la detención cambió entre la lectura y el *compare-and-set*, no se afecta ninguna fila y la petición recibe 409.
- El mensaje de `NotAdmitted` cubre la reanudación: "no se puede confirmar ni reanudar: … o está detenida con otro modo".
- **`OrganizationAudit.Actions.ImportCommitResumed`**: entidad `ImportJob`. El actor es quien reanuda (el usuario autenticado, `ActorKind = User`). El *scope* es `{ mode, admissionSequence, haltReason, requestedByUserId }`: el motivo limpiado y el solicitante original, porque 06 pide registrar "al solicitante original y a quien reanuda". No incluye CSV, filas, hashes ni otros datos personales. La entrada `ImportCommitRequested` de la admisión nunca se reescribe, y la reanudación no asigna otra posición.
- `Imports_Commit`: el resumen y la descripción de OpenAPI cubren la reanudación. `openapi/v1.json` y `packages/api-client/src/generated` regenerados (solo cambia el texto). TST-050 no cambia: la operación y su *fixture* son los de 9g-1.
- **8104187946 (a):** el `SUPUESTO` del 503 del candado (`ImportCommitRules.LockNotGrantedCode`, el comentario del endpoint y §19) tenía un motivo equivocado. `SqlIdempotencyStore.CompleteAsync` **ya descarta** una reserva en curso cuya respuesta es 400 o más, así que un 409 sin commit tampoco quedaría guardado con la clave. El 503 con `Retry-After` es la respuesta correcta porque la contención es transitoria, no por la caché.
- **8104187946 (b):** una prueba demuestra que la misma `Idempotency-Key`, después de un 409 sin efectos, se ejecuta otra vez (no se repite el rechazo).

### Supuestos y preguntas abiertas (parte 9g-2)

- `SUPUESTO:` todavía no se encola nada al reanudar (`ImportCommitJob` es de 9g-3). 06 encola en la misma transacción cuando exista. **Hecho en 9g-3a** (§21): la reanudación encola `ImportCommitRequestedV1` en su transacción. Mientras tanto, una reanudada espera en `Committing` con `AttemptId` nulo y `CommitResumedByUserId` fijado. Por eso queda fuera del conjunto de "nunca tomadas" (`ImportTurnJob.IsNeverTakenCommit` y el índice filtrado `IX_ImportJob_TenantId_AdmissionSequence_NeverTaken`) y compite con su `QueuedAtUtc` propio, como pide el Orden de toma.
- `SUPUESTO:` el *payload* de `ImportCommitResumed`. 06 nombra la acción, pero no su contenido; el *scope* elegido es el mínimo que registra a ambos actores y el motivo limpiado.
- `SUPUESTO:` reanudar exige el contrato de encargo vigente (`DpaGuard`), igual que la admisión: el orden de 9g-1 no cambia.
- La reanudación se intenta primero, así que el camino de admisión solo corre si no hay una detención con ese modo. Un `commit` sobre un trabajo `Validated` nunca entra al compare-and-set de la reanudación, porque exige `Committing`.

### Trazabilidad (parte 9g-2)

- RF-ADM-007, **sin acreditarlo**: faltan la confirmación (9g-3), 9f-2c-2 y la página (9h). Ninguna prueba nueva lleva el prefijo `RF_ADM_007_CA`, y no entra en `tools/gates/implemented-rf.txt`. `Imports:Enabled` sigue apagado. Los cinco puntos de la compuerta de encendido de §15 (resolución 8070338663 en #533) y la condición 2 de 8093441960 (#547, cero efectos comprobados antes de `Failed`) siguen abiertos.
- `StructureEndpointsTests.ImportsResume.cs` (3 pruebas, nuevas) y una en `StructureEndpointsTests.ImportsCommit.cs`. `CommitRow` ahora incluye `CommitResumedByUserId`, `HaltReason`, `HaltedAtUtc`, `UpdatedByUserId` y `AppliedRows`, así que los "sin cambios" de 9g-1 también los comparan.
  - `…_a_halted_confirmation_resumes_with_the_same_mode_keeping_its_position_its_requester_and_the_audit_of_its_admission`:
    - escenario: una admisión real (posición 1 con su `ImportCommitRequested`), después detenida en SQL (`RetriesExhausted`, una fila aplicada, cola y hora de solicitud una hora atrás);
    - 404 a un alcance menor que no la subió y a otro tenant, sin cambios;
    - otro administrador reanuda: 202 con `Location`, `Committing`, sin `haltReason`, igual a `GET`;
    - en SQL, la fila es la detenida salvo `CommitResumedByUserId` = el id conocido de quien reanuda, `QueuedAtUtc = now`, detención nula, `AttemptId` nulo y `UpdatedAtUtc`/`UpdatedByUserId`; `AdmissionSequence`, `CommitRequestedByUserId`, `CommitRequestedAtUtc`, `CommitMode` y `AppliedRows` no cambian, y el contador sigue en 1;
    - un solo `ImportCommitResumed` con actor `User` = quien reanuda y el *scope* exacto (`ValidOnly`, 1, `RetriesExhausted`, el solicitante); el `ImportCommitRequested` es el mismo (secuencia, *scope* y hash);
    - nada en el *outbox*;
    - otra reanudación, ya sin detención: 409 sin cambios;
    - una nueva detención (`KeyConflict`) la reanuda el solicitante, con su propia entrada y la misma posición.
  - `…_a_resumption_with_another_mode_or_of_a_confirmation_not_halted_is_a_409_that_changes_nothing`:
    - 409 `InvalidStateTransition` en tres casos: detenida con otro modo, en `Committing` esperando su primer turno (con los dos modos) y en curso (`AttemptId` fijado);
    - después de cada 409: la fila igual (con `RowVersion`), el contador en 3 y ninguna auditoría nueva;
    - con su modo, la detenida se reanuda;
    - un trabajo subido hace 5 días y detenido se reanuda: las 24 h no aplican. Conserva su `AdmissionSequence` (90), la hora y el solicitante, y el contador no cambia.
  - `…_of_concurrent_resumptions_exactly_one_wins_and_the_same_key_repeats_its_answer`:
    - 6 reanudaciones simultáneas del mismo trabajo (`Task.WhenAll`), con claves distintas y de dos personas: exactamente un 202, cinco 409 `InvalidStateTransition`, una auditoría y el contador igual;
    - la clave ganadora repite su 202 byte por byte (`Idempotent-Replayed: true`, misma `Location`), sin otra reanudación;
    - la clave de una perdedora se ejecuta otra vez (su 409 no se guardó) y recibe otro 409, sin efectos.
  - `…_the_same_key_after_a_409_without_effects_runs_again_instead_of_repeating_the_refusal` (8104187946 b):
    - un `commit` sobre un trabajo `Uploaded` con una clave da 409, y no queda `IdempotencyRecord` para esa clave;
    - el trabajo pasa a `Validated` en SQL: la misma clave y el mismo cuerpo dan 202 sin `Idempotent-Replayed`, con la posición 1 y una auditoría;
    - desde ahí, la clave repite ese 202.
- Las rutas de 503 con la función apagada y de `DpaNotAccepted` ya están cubiertas en 9g-1; no se duplican.

### Mutaciones (parte 9g-2)

Cada mutación se aplicó sobre `ImportCommits.cs`, se corrieron las pruebas `*commit*` y `*resum*` de `Jornada.IntegrationTests` (53) y se restauró el archivo desde su copia.

| Mutación | Resultado |
|---|---|
| Sin `HaltedAtUtc IS NOT NULL` en el compare-and-set de la reanudación | rojas: las 3 de reanudación y `…_a_lost_response_…` (un `Committing` sin detención se "reanuda") |
| Sin `CommitMode = @mode` | roja: `…_another_mode_or_of_a_confirmation_not_halted_…` (la detenida en `AllOrNothing` se reanuda con `ValidOnly`) |
| La reanudación también cambia `AdmissionSequence` (+1000) | rojas: las 3 de reanudación |
| La reanudación también incrementa el contador | rojas: las 3 de reanudación |
| La reanudación no limpia `HaltedAtUtc` | rojas: las 3 de reanudación (la segunda reanudación y las concurrentes ganan más de una vez) |
| La reanudación no escribe `UpdatedAtUtc` (MINOR 5063508939 de #554; añadida en 9g-3a, §21, cuando `HaltAsync` de la prueba también mueve `UpdatedAtUtc` una hora atrás) | roja: `…_a_halted_confirmation_resumes_with_the_same_mode_…` (corrida en 9g-3a) |

La condición `HaltReason = <el leído>` es defensiva (la carrera que cubre no se puede provocar desde HTTP). Quitarla no pone ninguna prueba en rojo.

### Cambios a docs propuestos (parte 9g-2)

Van en un PR de documentación aparte:

- 06 ENT-ImportJob (Detención en `Committing`) y el catálogo de auditoría de 07: el *payload* de `ImportCommitResumed`, `{ mode, admissionSequence, haltReason, requestedByUserId }`, con quien reanuda como actor.
- 07 (fila de `POST /imports/{id}/commit`): la reanudación responde el mismo 202 que la admisión, y el 409 `InvalidStateTransition` cubre la detenida con otro modo, la no detenida y la ya reanudada.
- 07 §1.4: un `409 IdempotentRequestAlreadyApplied` tipado para una clave `Committed` sin respuesta guardada. Lo recomendó el dueño en #54 (comentario 8104185021). Queda **pendiente de la compatibilidad de los clientes y no se implementa aquí**: hoy sigue el 409 `Conflict` genérico de §19.

### Comandos (parte 9g-2)

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias.
- `dotnet test tests/Jornada.ArchitectureTests -c Release`: 241/241.
- `dotnet test tests/Jornada.Modules.Organization.Tests -c Release`: 785/785.
- `dotnet test tests/Jornada.IntegrationTests -c Release -- --filter-class "*Tst050Tests" --filter-class "*StructureEndpointsTests" --filter-class "*Import*" --filter-class "*ApiOperationTests"`: 230/230 (incluye las 4 nuevas y `Tst050Tests` sin cambios); `--filter-method "*commit*" --filter-method "*resum*"`: 53/53.
- `pnpm --filter @jornada/api-client generate` y `typecheck`, y `prettier --check` sobre lo generado: sin hallazgos.
- `dotnet format whitespace --verify-no-changes` sobre los archivos tocados: sin cambios.
- `python3 tools/check_rf_tests.py` y `python3 tools/check_sec_tests.py`: OK.

### Rollback (parte 9g-2)

- Revertir el PR. Sin migraciones. Con el interruptor apagado no hay trabajos detenidos reales (no hay `ImportCommitJob`). Las entradas `ImportCommitResumed` que existieran (solo en pruebas) se quedan, porque la auditoría es append-only.

## 21. El consumidor de la confirmación: encolado, turno y detención (parte 9g-3a)

Tercera parte de 9g, primera de 9g-3. Construye **`ImportCommitJob`**: la admisión (9g-1) y la reanudación (9g-2) lo encolan en su propia transacción, y el *worker* toma el turno del tenant en el Orden de toma de 06, retoma los intentos caídos con `RetakeCount` y detiene la confirmación conforme a 06 ENT-ImportJob (Turno por tenant, Orden de toma, Retomas acotadas y Detención en `Committing`). **Todavía no aplica ninguna fila**: el intento que toma el turno detiene la confirmación con un `HaltReason` documentado, `ApplyNotAvailable`, en vez de inventar un estado. `Imports:Enabled` sigue apagado, así que fuera de las pruebas nada llega aquí.

### El corte y por qué

9g-3 completo junta cuatro piezas, cada una con reglas propias de 06 y con condiciones del dueño: (1) el encolado y la toma del turno de la confirmación; (2) aplicar las filas de `Employees` en `ValidOnly` y en `AllOrNothing`, con la revalidación del autor, del archivo (`FileSha256`) y de cada fila contra el estado vigente, y la clave `import-key/v1` recalculada y comparada (resolución 8073872451); (3) el conflicto de claves (`Isolated`, `KeyConflict`) y la reconciliación antes de cerrar, con `Committed` y su `ImportReceipt` en la misma transacción; y (4) la prueba de cero efectos de la condición 2 de 8093441960 (por `SourceId` y filas `Applied`/`Isolated`, en la misma barrera) antes de `Failed`, con la prueba de 6,500 filas. Juntas superan con mucho un PR revisable, y (2) a (4) dependen de (1).

Este PR es (1), que se puede cerrar sin dejar estados a medias:

- Nunca hay un `Committed` sin sus efectos ni un `Failed` sin la prueba de cero efectos: en este corte ninguna ruta de la confirmación llega a `Committed` ni a `Failed`, y no se escribe `ImportReceipt`.
- Nunca se descarta una fila: la detención conserva el CSV, las filas, el progreso, la deduplicación (sigue en `Committing`, dentro de la UQ filtrada) y la precedencia (`AdmissionSequence`).
- Lo que no está listo deja el trabajo **detenido**, con un motivo de una lista cerrada (`ImportHaltReasons`), auditado y con alerta, y suelta el turno para que las demás importaciones del tenant avancen (06: un detenido ni está en curso ni espera).
- La detención es recuperable: una reanudación con el mismo `mode` (9g-2) lo devuelve a la cola, y cuando 9g-3b exista continuará desde ahí, revalidando a quien reanuda.

### Qué se construyó

- **Encolado** (06 Concurrencia: "antes de responder y de encolar `ImportCommitJob`"; Concurrencia de la reanudación: "registra `ImportCommitResumed` y encola `ImportCommitJob`"):
  - `CommitImportHandler` añade `ImportCommitRequestedV1(ImportJobId)` al *outbox* en la misma transacción que la admisión y que la reanudación, después de su auditoría. Un 409 no encola nada (el resultado fallido revierte la transacción), así que las reanudaciones simultáneas encolan una sola confirmación. Se quitan los dos `SUPUESTO` de "nada se encola hasta 9g-3" (§19 y §20).
  - En el *worker*, `ImportCommitRequestedConsumer` encola `ImportCommitJob.RunAsync(TenantId, ImportJobId)` en la cola `imports` (`HangfireImportCommitJobs`), con el tenant como argumento: `TenantJobFilter` abre su contexto y fija `SESSION_CONTEXT`, igual que en la validación. Solo el *worker* registra el consumidor y el job (`AddOrganizationWorker`).
  - **La siguiente en el turno** puede ser una confirmación: `ImportTurn.Request` pide la validación (`ImportValidationRequestedV1`) o la confirmación (`ImportCommitRequestedV1`) del trabajo elegido. Lo usan `ImportValidationRules.ReleaseAsync` (los cierres de la validación, la detención y el mantenimiento) y la toma que encuentra que le toca a otro, sea validación o confirmación. Cierra el `SUPUESTO` de 9f-2b-1 ("cuando la siguiente en el turno es una confirmación, no se encola nada") y el de `ReleaseAsync` de 9g-1.
  - `ImportMaintenanceJob` hereda el cambio: si ninguna importación del tenant está en curso, pide el trabajo del turno, también una confirmación que espera o cuyo intento cayó (06: "vigila las confirmaciones tomadas sin avance: las reencola").
- **La toma** (`TakeImportCommitTurnCommand`, `Importing/ImportCommitTurn.cs`), en una transacción bajo el *applock* `imports:{TenantId}`:
  - Si el trabajo no es una confirmación que espera (otro tenant por RLS, detenido, terminado o una validación), termina sin efectos (`NothingToDo`). 06: `ImportCommitJob` solo avanza un trabajo en `Committing` sin detención.
  - Si su confirmación está en curso (intento dentro del plazo), no la toma ni cuenta una retoma (`InProgress`), y el job se programa para el vencimiento observado más el margen de 5 s, como la validación.
  - Si otra va primero según `ImportTurn.Next` (entre clases y reanudaciones, por `QueuedAtUtc` e `Id`; entre las nunca tomadas, la de menor `AdmissionSequence`), pide la de esa otra en la misma transacción y termina (`NotItsTurn`). La selección y la toma son atómicas.
  - **Toma** de una que esperaba sin intento (nunca tomada o reanudada): compare-and-set `WHERE Status = 'Committing' AND HaltedAtUtc IS NULL AND AttemptId IS NULL`, con un `AttemptId` nuevo, `LastProgressAtUtc = now` y `RetakeCount = 0`.
  - **Retoma** de un intento caído: compare-and-set sobre el `AttemptId` que encontró y su plazo vencido (o su progreso declarado nulo por el abandono), con un `AttemptId` nuevo y `RetakeCount + 1`.
  - **Pasado el límite** (`RetakeCount + 1 > RetakeLimit`), no toma el turno: la confirmación se detiene con `RetriesExhausted` en un compare-and-set sobre el intento caído y su plazo. 06 manda a `Failed` una confirmación sin efectos, pero solo con la prueba de cero efectos en la misma transacción; esa prueba es de 9g-3b, así que aquí "no se puede hacer" y 06 pide detener. Aviso 3922.
- **La detención** (`HaltImportCommitCommand` y `ImportCommitTurnRules.HaltAsync`), en una transacción bajo el *applock*:
  - El motivo debe estar en la lista cerrada `ImportHaltReasons` (`RetriesExhausted`, `KeyConflict`, `ApplyNotAvailable`), o se rechaza antes de tocar nada, sin escribir el valor en la excepción. Nunca es un `FailureCode`.
  - Compare-and-set `WHERE Status = 'Committing' AND HaltedAtUtc IS NULL AND AttemptId = <el suyo>`: fija `HaltReason` y `HaltedAtUtc = now` y limpia `AttemptId`. Conserva `AppliedRows` y `LastProgressAtUtc` (el último avance, 06). Si el intento ya no tiene el turno, no cambia nada (`ImportAttemptLost`).
  - En la misma transacción: `ImportCommitHalted` (actor el sistema; `{ reason, appliedRows }`, sin datos del archivo, filas, hashes ni datos personales), la petición del siguiente trabajo que espera y la métrica `imports.commit` con `halted`, que es la alerta inmediata a operación (además del aviso 3924 del job).
- **`ImportCommitJob`** (`Importing/ImportCommitJob.cs`), en la cola `imports`, dentro de su tenant:
  1. Toma el turno; si no lo tiene, termina (y con `InProgress` se programa).
  2. **En este corte** no aplica filas: detiene la confirmación con `ApplyNotAvailable`. Si perdió el turno, termina sin efectos.
  3. Cualquier otra excepción cede el turno al instante (`AbandonImportCommitCommand`: compare-and-set sobre su intento que deja `LastProgressAtUtc` nulo) y programa la retoma con las pausas de la validación (1, 5 y 15 min). Si el abandono no responde, lanza `ImportCommitNotFinishedException` y Hangfire reintenta (3 veces, a los 60, 300 y 900 s); el reintento lo encuentra en curso y se programa para su vencimiento.
  - Registros 3922 a 3926 y métrica `imports.commit` (`taken`, `retaken`, `not_its_turn`, `nothing_to_do`, `in_progress`, `retries_exhausted`, `halted`, `attempt_lost`, `abandoned`): resultados, motivos de la lista cerrada y tipos de excepción; nunca un trabajo, una ruta, un valor ni una fila. `ReviewedLogParameters` registra `ImportCommitJob.LogHalted.reason` y `ImportCommitJob.LogAbandoned.exceptionType`.
- `Imports_Commit`: la descripción de OpenAPI dice que la admisión y la reanudación encolan la confirmación y que, en este corte, al tomar su turno queda detenida con `haltReason` `ApplyNotAvailable` y se puede reanudar con el mismo `mode`. `openapi/v1.json` y `packages/api-client/src/generated` regenerados (solo cambia el texto). TST-050 no cambia.
- **MINOR 5063508939 de #554**: en `StructureEndpointsTests.ImportsResume.cs`, `HaltAsync` también mueve `UpdatedAtUtc` una hora atrás, así que la aserción `with { UpdatedAtUtc = now }` detecta una reanudación que deje de escribirlo. La mutación quedó en la tabla de §20.
- Sin migraciones: el esquema de 9f-2a ya traía `HaltReason`, `HaltedAtUtc`, `AttemptId`, `LastProgressAtUtc`, `RetakeCount` y el índice filtrado de las nunca tomadas.

### Supuestos y preguntas abiertas (parte 9g-3a)

- `SUPUESTO:` `ApplyNotAvailable` es un `HaltReason` de transición, solo de este corte. Aparece en la lista cerrada y se audita como cualquier detención. 9g-3b deja de escribirlo, y las confirmaciones así detenidas (solo en pruebas, por el interruptor) continúan con una reanudación.
- `SUPUESTO:` el *payload* de `ImportCommitHalted` es `{ reason, appliedRows }`. 06 nombra la acción, pero no su contenido.
- `SUPUESTO:` `ImportCommitRequestedV1` no está en el catálogo de 07 §5.2, como `ImportValidationRequestedV1`: es interno de Organization y solo lleva el id.
- `SUPUESTO:` pasado el límite de retomas, la confirmación siempre se detiene con `RetriesExhausted` y nunca pasa a `Failed` en este corte, porque la prueba de cero efectos de la condición 2 de 8093441960 todavía no existe (06: "si la comprobación no pasa o no se puede hacer, queda detenida").
- `SUPUESTO:` un intento de confirmación que sabe que cayó lo declara (`LastProgressAtUtc` nulo), con la misma justificación que en la validación (§16). Reutiliza las pausas (`ImportValidationJob.RetakeDelays`), el margen y los reintentos de Hangfire de la validación: son las mismas constantes operativas, no nuevas.
- `SUPUESTO:` la detención conserva el `LastProgressAtUtc` del intento (su último avance) en vez de fijarlo en el instante de la detención, que ya queda en `HaltedAtUtc`.
- Un intento retomado compite con su `QueuedAtUtc` propio: una vez tomada, una confirmación deja el conjunto de las nunca tomadas (`AttemptId` fijado), así que una nunca tomada que espera desde antes va primero, aunque tenga una `AdmissionSequence` mayor. Es la regla literal del Orden de toma ("una retoma de un intento con el plazo vencido" compite por `QueuedAtUtc`). El conflicto de claves de 9g-3b protege la precedencia en ese caso: la de secuencia mayor aísla las filas en conflicto. La prueba `…_two_confirmations_…` lo fija.
- La alerta recurrente de un trabajo detenido y su escalamiento a las 24 h y a las 72 h (06, Detención en `Committing`) no están en este corte: hoy hay una alerta en la detención (métrica `halted` y aviso 3924). Van con el mantenimiento (9g-3b o 9f-2c-2).

### Trazabilidad (parte 9g-3a)

- RF-ADM-007, **sin acreditarlo**: faltan aplicar las filas (9g-3b), 9f-2c-2 y la página (9h). Ninguna prueba nueva lleva el prefijo `RF_ADM_007_CA`, y no entra en `tools/gates/implemented-rf.txt`. `Imports:Enabled` sigue apagado. Los cinco puntos de la compuerta de encendido de §15 (resolución 8070338663 en #533) siguen abiertos, igual que la condición 2 de 8093441960 (#547).
- `ImportValidationTests.Commit.cs` (5 pruebas, nuevas; SQL Server con reloj controlado, *outbox*, auditoría real y dos instancias):
  - `…_a_confirmation_takes_its_turn_in_the_order_of_06_and_halts_with_apply_not_available_…` (TST-076): una subida que espera desde antes va primero, aunque se entregue antes una confirmación, y la confirmación pide su validación. Al terminar la validación se pide la confirmación nunca tomada de menor `AdmissionSequence` (c1), no la de reloj más temprano (c2). c2 entregada no toma nada y pide c1. c1 se detiene con `ApplyNotAvailable` y `HaltedAtUtc = now`, sin `AttemptId`, con `RetakeCount` y `AppliedRows` en 0, sus filas iguales, un `ImportCommitHalted` del sistema con el *scope* exacto y la petición de c2. Después siguen c2 y c3, y la última pide la subida posterior. Una entrega repetida de una detenida no hace nada. Ningún `Committed`, `Failed`, `FailureCode`, `ImportReceipt`, fila `Applied` ni `Isolated`. Los registros no filtran nada.
  - `…_a_resumed_confirmation_competes_with_its_own_turn_…`: una reanudada con la posición 1 y un `QueuedAtUtc` posterior espera detrás de una nunca tomada con la posición 2. Después se toma con `RetakeCount` 0.
  - `…_a_fallen_attempt_of_confirmation_is_taken_back_with_its_count_and_past_the_limit_halts_with_retries_exhausted_never_failed` (TST-076): dentro del plazo una entrega se programa para el vencimiento más el margen y no cuenta una retoma; mientras tanto, la validación de otra espera. Hay tres retomas con `RetakeCount` 1, 2 y 3, y el intento viejo no puede detenerla. La cuarta caída la detiene con `RetriesExhausted`, auditada, sin `FailureCode`, conservando las filas y pidiendo la siguiente; aviso 3922.
  - `…_the_halt_is_one_transaction_with_its_audit_and_the_next_…`: un motivo fuera de la lista no se escribe. Si la auditoría falla, la detención se revierte con ella y no se pide la siguiente; el job cede el turno y programa la retoma al minuto, que retoma con `RetakeCount` 1 y detiene. Si además el abandono falla, el job lanza `ImportCommitNotFinishedException`, el intento conserva el turno y la siguiente entrega se programa para su vencimiento.
  - `…_two_instances_never_hold_the_turn_for_two_confirmations_and_another_tenant_neither_sees_nor_waits_and_maintenance_asks_again`: en B el trabajo de A no existe (RLS). De cuatro tomas simultáneas desde dos instancias, exactamente una gana, la de menor posición. La de A en curso no detiene la de B. Dentro del plazo el mantenimiento no pide nada; pasado el plazo pide la que va primero (la nunca tomada que espera desde antes) y la detención de esta pide la retoma de la caída. Las detenidas no se piden.
- `StructureEndpointsTests.ImportsCommit.cs` y `.ImportsResume.cs`: las aserciones de "nada en el *outbox*" pasan a exactamente un `ImportCommitRequestedV1` por admisión y por reanudación ganada. Ninguno por 409, por *replay*, por la clave perdedora repetida ni con la función apagada o sin el contrato. La admisión concurrente da uno por trabajo, y las 6 reanudaciones simultáneas, uno solo.
- Unitarias, `ImportCommitJobTests` (2, nuevas): la lista cerrada de `HaltReason` (cabe en vc(32), solo letras, nunca un `FailureCode`, ordinal), y el consumidor encola `ImportCommitJob.RunAsync` en `imports` con su tenant como primer argumento, registrado solo en el *worker*.

### Mutaciones (parte 9g-3a)

Cada mutación se aplicó con un script (copia, reemplazo exacto, `dotnet build tests/Jornada.IntegrationTests`, las pruebas indicadas y restauración comparada con la copia): las 5 de `ImportValidationTests.Commit.cs` o las `*commit*`/`*resum*` de los *endpoints*.

| Mutación | Archivo | Resultado |
|---|---|---|
| La admisión no encola (`outbox.Add` quitado) | `ImportCommits.cs` | rojas: 7 de 54 (`*commit*`/`*resum*`) |
| La reanudación no encola | `ImportCommits.cs` | rojas: 3 de 54 (las 3 de reanudación) |
| La reanudación no escribe `UpdatedAtUtc` (MINOR 5063508939) | `ImportCommits.cs` | roja: `…_a_halted_confirmation_resumes_…` |
| La toma ignora el orden (toma su trabajo aunque le toque a otro) | `ImportCommitTurn.cs` | rojas: 2 de 5 (`…_in_the_order_of_06_…`, `…_resumed_confirmation_competes_…`) |
| `ReleaseAsync` solo pide validaciones (no la confirmación siguiente) | `ImportValidation.cs` | rojas: 3 de 5 |
| Límite de retomas con `retakes > limit` | `ImportCommitTurn.cs` | roja: `…_past_the_limit_halts_with_retries_exhausted_never_failed` |
| Pasado el límite va a `Failed` en vez de detenerse | `ImportCommitTurn.cs` | roja: `…_never_failed` |
| La detención sin `ImportCommitHalted` | `ImportCommitTurn.cs` | rojas: 3 de 5 |
| La detención no pide la siguiente | `ImportCommitTurn.cs` | rojas: 5 de 5 |
| El compare-and-set de la detención sin `AttemptId` (el intento viejo detiene) | `ImportCommitTurn.cs` | roja: `…_never_failed` |
| Sin la rama `InProgress` del propio trabajo (una entrega repetida roba el turno) | `ImportCommitTurn.cs` | rojas: 2 de 5 |
| El abandono no limpia `LastProgressAtUtc` | `ImportCommitTurn.cs` | roja: `…_the_halt_is_one_transaction_…` |
| El job no detiene (aplica nada y deja el turno tomado) | `ImportCommitJob.cs` | rojas: 4 de 5 |
| La retoma sin el plazo vencido en el compare-and-set | `ImportCommitTurn.cs` | **verde, equivalente en este corte**: bajo el *applock*, la toma ya leyó que el intento no está en curso, y en 9g-3a nadie renueva `LastProgressAtUtc` sin el candado (la detención lo toma; el abandono lo deja nulo). Se conserva como defensa para 9g-3b, donde cada fila aplicada renovará el progreso. |

Todas las restauraciones se compararon con la copia (idénticas).

### Cambios a docs propuestos (parte 9g-3a)

Van en un PR de documentación aparte:

- 06 ENT-ImportJob (Detención en `Committing`) y el catálogo de auditoría de 07: el *payload* de `ImportCommitHalted` (`{ reason, appliedRows }`, actor el sistema) y la lista cerrada de `HaltReason` (`RetriesExhausted`, `KeyConflict` y, mientras no se aplique ninguna fila, `ApplyNotAvailable`), sin confundirla con `FailureCode`.
- 07 §5.2: `ImportCommitRequestedV1` como evento interno de Organization, junto a `ImportValidationRequestedV1` (ya propuesto en §16).
- 06 ENT-ImportJob (Orden de toma): precisar que una confirmación tomada y caída deja el conjunto de las nunca tomadas y compite con su `QueuedAtUtc`, aunque una nunca tomada de secuencia mayor espere desde antes. Es lo que hoy se lee del texto; precisarlo evita que se lea como un error.
- 07 (fila de `POST /imports/{id}/commit`): mientras la aplicación no exista, una confirmación admitida queda detenida con `ApplyNotAvailable` al tomar su turno. Solo si el dueño quiere dejar constancia en el contrato de una situación que el interruptor apagado impide en producción.

### Comandos (parte 9g-3a)

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release`: 241/241.
- `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release`: 787/787 (incluye las 2 nuevas).
- `dotnet test --project tests/Jornada.IntegrationTests -c Release -- --filter-class "*Import*" --filter-class "*Tst050Tests" --filter-class "*ApiOperationTests"`: 48/48 (incluye las 5 nuevas de `ImportValidationTests.Commit.cs`).
- `… -- --filter-class "*StructureEndpointsTests"`: 187/187 (47 min; incluye las de admisión y reanudación con las aserciones nuevas del *outbox* y el MINOR).
- `… -- --filter-method "*commit*" --filter-method "*resum*"`: 54 pruebas, la línea base de las mutaciones de los *endpoints* (en verde dentro de las dos corridas anteriores).
- `pnpm --filter @jornada/api-client generate` y `typecheck`, y `pnpm run format:check`: sin hallazgos.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include <los 16 archivos .cs tocados>`: sin cambios.
- `python3 tools/check_rf_tests.py` y `python3 tools/check_sec_tests.py`: OK (`tools/gates/implemented-rf.txt` sin cambios).

### Rollback (parte 9g-3a)

- Revertir el PR. Sin migraciones. Con el interruptor apagado no hay confirmaciones reales. Los `ImportCommitRequestedV1` que queden en el *outbox* sin consumidor se marcan como fallidos y no tocan datos, y los `ImportCommitJob` que queden en la cola `imports` se borran desde el panel de Hangfire.
- Las confirmaciones detenidas con `ApplyNotAvailable` o `RetriesExhausted` (solo en pruebas) se quedan detenidas. El código anterior las reanuda con el mismo `mode` y las deja esperando sin consumidor, como en 9g-2. Las entradas `ImportCommitHalted` se quedan, porque la auditoría es append-only.

### Pendiente (9g-3b y siguientes)

- **Aplicar las filas** de `Employees` (altas y actualizaciones por número de empleado vigente, con `UPDLOCK, HOLDLOCK`):
  - con la revalidación al tomar el turno: permisos y alcance de quien confirma o reanuda, el archivo contra `FileSha256` y las filas contra el estado vigente;
  - con `import-key/v1` recalculada y comparada, sin reescribirla en silencio (8073872451);
  - en `ValidOnly`, cada fila en su transacción con `Applied`, `AppliedRows`, `LastProgressAtUtc` y `RetakeCount = 0`; en `AllOrNothing`, una sola transacción;
  - cada escritura es un compare-and-set sobre el intento;
  - deja de escribir `ApplyNotAvailable`.
- **Conflicto de claves** (`Isolated` y la detención con `KeyConflict`) contra las confirmaciones de precedencia anterior todavía en `Committing`.
- **Reconciliación y cierre**: `Committed` con su `ImportReceipt` y `ImportCommitted` en la misma transacción.
- **La prueba de cero efectos** de la condición 2 de 8093441960: `AppliedRows = 0`, ninguna fila `Applied` ni `Isolated` y ningún efecto por `SourceId` mediante contratos autorizados, en la misma transacción y bajo el mismo candado, antes de `Failed`, también en la retoma agotada. Con pruebas al límite, de concurrencia con la admisión, de *worker* viejo, de retoma, de *replay*, de *rollback*, de RLS y de varias instancias.
- La alerta recurrente y el escalamiento a las 24 h y a las 72 h de las confirmaciones detenidas.
- La prueba de 6,500 filas (20 MB) con `punch-online` dentro de sus objetivos (05 §20, 07 S-09).
- Después: 9f-2c-2, la página (9h) y la compuerta de encendido de §15.

## 22. La aplicación de las altas: revalidación, conflicto de claves, reconciliación y recibo (parte 9g-3b-1)

Primera mitad de 9g-3b. `ImportCommitJob`, al tomar el turno, **aplica las filas** de una importación de `Employees` en vez de detenerse siempre con `ApplyNotAvailable` (06 ENT-ImportJob: Confirmación y reanudación, Turno liberado y conflicto de claves, Efectos parciales o inciertos y Recibo de aplicación). Revalida al ejecutar, da de alta a los trabajadores con las reglas de `POST /employees`, aísla las filas en conflicto, reconcilia y cierra en `Committed` con su `ImportReceipt`. Lo que este corte no puede aplicar sin inventar (actualizaciones, jefe directo, `Failed`) **detiene** la confirmación con un motivo de la lista cerrada. `Imports:Enabled` sigue apagado.

### El corte y por qué

De las piezas (2) a (4) de §21 quedan dos cortes:

- **9g-3b-1 (este PR)**: la revalidación al ejecutar, las **altas** en `ValidOnly` y `AllOrNothing` con su progreso, el conflicto de claves (`Isolated` y `KeyConflict`), la reconciliación y `Committed` con `ImportReceipt` e `ImportCommitted` en la misma transacción.
- **9g-3b-2**: la prueba de cero efectos de la condición 2 de 8093441960 antes de `Failed` (por `SourceId` y filas `Applied`/`Isolated`, en la misma barrera), la alerta recurrente con su escalamiento y la prueba de 6,500 filas.

El corte se cierra sin estados a medias:

- **Nunca `Committed` sin todos sus efectos y su recibo**: el cierre reconcilia las filas `Applied` con sus efectos (la relación laboral que cada una creó existe) y `AppliedRows` con ambas, bajo el candado del tenant y sobre el intento, y solo entonces escribe `Committed`, el `ImportReceipt` y `ImportCommitted` en la misma transacción.
- **Nunca `Failed`**: donde 06 manda a `Failed` (un `AllOrNothing` con una fila no válida; un `ValidOnly` que no aplicó ninguna), la confirmación se **detiene** (`RowsNotValid`, `NoRowApplied`), porque sin la prueba de cero efectos 06 pide detener ("si la comprobación no pasa o no se puede hacer, queda detenida").
- **Nunca se descarta una fila**: una fila que deja de ser válida queda como `Error` con sus errores (06), una en conflicto queda `Isolated`, y todo lo demás se conserva para la reanudación.
- **Lo que 06 no define no se inventa**: qué cambia una actualización de un trabajador vigente y desde cuándo, y desde cuándo rige el jefe directo del archivo, son decisiones del dueño (PREGUNTAS ABIERTAS). Una fila así detiene la confirmación con `ApplyNotAvailable` **antes de cualquier efecto** del intento, en vez de aplicar la fila a medias o de perder el valor de la columna.

### Qué se construyó

- **El alta compartida** (`Employees/Employees.cs`): el cuerpo de `CreateEmployeeHandler` pasa a `EmployeeRegistration.RegisterAsync`, sin cambiar sus reglas (razón social, alcance, unidades activas y O-3, menores, número tomado, CURP tomada, cifrado con el id en el AAD, `EmployeeCreated`). El *handler* conserva su guarda del DPA y su vista; la importación la llama con el mismo validador (`CreateEmployeeValidator`), así que una fila importada pasa exactamente las reglas de un alta manual (RF-ADM-006).
- **La revalidación al ejecutar** (06: "se revalidan los permisos y el alcance de quien confirma o reanuda, el archivo ... y las filas"; resoluciones 8102966656 y 8073872451), en `ReadImportCommitQuery` y `ImportCommitJob.PlanAsync`, en cada toma:
  - Solo `Employees` (otra clase detiene con `ApplyNotAvailable`).
  - El contrato de encargo vigente del tenant (PRV-001; si no, `DpaNotAccepted`).
  - Quien confirma (`CommitResumedByUserId`, si no `CommitRequestedByUserId`): miembro activo con `Organization.Manage` ahora, con su alcance resuelto por `PermissionReach` desde sus roles vigentes (`IPersonAccess`, como la exportación de reportes, D54); si no, `AuthorNotAllowed`. El alcance se vuelve a comprobar en cada fila (el alta responde `Forbidden` fuera de alcance), y eso también detiene con `AuthorNotAllowed`: es "la revalidación de los permisos", no un error de la fila.
  - El archivo de `FileSha256`: ausente, mayor que el límite, con otro hash, ilegible o sin una fila que la validación escribió, detiene con `FileNotVerified`.
  - Cada fila pendiente (`Valid` o `Isolated`) contra la organización vigente, con el mismo lector y el mismo resolvedor de la validación, y su clave `import-key/v1` **recalculada y comparada** (tiempo constante) con la escrita. Una fila que ahora tiene errores, o cuya clave cambió, queda `Error` con sus errores; **la clave guardada nunca se reescribe**.
- **Las altas en `ValidOnly`** (`ApplyImportRowCommand`, `Importing/ImportCommitApply.cs`): cada fila en su transacción, con:
  1. el compare-and-set del intento (`Status = 'Committing' AND HaltedAtUtc IS NULL AND AttemptId = <el suyo>`), que renueva `LastProgressAtUtc`;
  2. el candado de actualización sobre la clave natural (`UPDLOCK, HOLDLOCK` sobre la relación vigente de ese número en esa razón social; 06, Identidad de negocio duradera);
  3. el conflicto (06, punto 4): otro trabajo del tenant y de la clase todavía en `Committing`, con menor `AdmissionSequence`, con una fila de la misma clave fuera de `Error` → la fila pasa a `Isolated` sin efectos, en la misma transacción;
  4. una clave con relación vigente (una actualización) → `ImportRowIsUpdate` → la confirmación se detiene con `ApplyNotAvailable`;
  5. el alta, y la fila en `Applied` con su evidencia, `AppliedRows + 1`, `RetakeCount = 0` y `LastProgressAtUtc` (06, Retomas acotadas).

  Un rechazo del alta revierte la transacción entera de la fila (y el contexto olvida lo rastreado), y el job marca la fila como `Error` con el mensaje en su columna (`ImportRowResolver.ErrorsJson(Error)`), sin el valor, y sigue con la siguiente. Como cada fila aplicada queda `Applied` en la misma transacción que su efecto, una retoma solo aplica las pendientes: **nunca un alta dos veces**.
- **Las altas en `AllOrNothing`** (`ApplyAllImportRowsCommand`), en una sola transacción: primero los candados y los conflictos de todas las filas (solo lectura); con alguna en conflicto, solo la evidencia y el control (06, punto 5: las filas `Isolated`, los errores nuevos, la detención `KeyConflict` y su auditoría) y cero efectos; con alguna fila no válida (ahora o desde la validación), los errores y la detención `RowsNotValid`; con una actualización, `ApplyNotAvailable`. Si no, todas las altas; un rechazo lanza `ImportRowRefusedException`, la transacción revierte todas las altas ya guardadas, y el job marca esa fila y detiene con `RowsNotValid` en otra transacción. Las detenciones toman el candado del tenant antes de su primera escritura, en el orden de los demás escritores del turno.
- **La evidencia de una fila aplicada** (resolución 8073872451: "capturar referencia de trabajador creado al aplicar ... evidencia mínima versionada de identificadores"): `NormalizedJson = {"v":"import-applied/v1","employeeId","employmentId","assignmentId","employerId","workSiteId","departmentId"}`. Solo ids; nunca un nombre, una CURP, un RFC, un NSS ni una celda.
- **La reconciliación antes de aplicar más** (`ReconcileImportCommitCommand`; MAJOR 5065147508 de #559). 06, Confirmación y reanudación, pide reconciliar "en una reanudación, los efectos ya aplicados, con la misma reconciliación de antes de cerrar ...: si no cuadra, no aplica ninguna fila más y el job se vuelve a detener". En **toda** toma (la primera, una reanudación o una retoma, también con `AppliedRows = 0`; 8115711330 y MINOR 5065346076), corre esa reconciliación antes de `PlanAsync`, bajo el candado y sobre el intento (`ImportApplyRules.SquaresAsync`, la misma del cierre). Si no cuadra, detiene con `EffectsNotReconciled` en la misma transacción, sin dar ninguna alta más.
- **El conflicto antes de la revalidación** (MINOR 5065294465 de #559; 06, Turno liberado y conflicto de claves, puntos 4 y 5). Cada rechazo de la revalidación lleva la clave que escribió la validación (`ImportRowRefusal.Key`). Antes de marcarlo `Error`, `ImportApplyRules.ConflictingAsync` busca esa clave en otra confirmación del tenant y del tipo, admitida antes, en `Committing` y fuera de `Error`. Si la encuentra, la fila queda `Isolated` y la detención es `KeyConflict`: al cerrar en `ValidOnly`, y en la misma transacción y sin efectos en `AllOrNothing` (nunca `RowsNotValid`, que 9g-3b-2 convertirá en `Failed`). Pruebas: `…_a_row_in_conflict_is_isolated_before_its_revalidation_decides_…` en los dos modos.
- **SEC-034 en la importación** (MINOR 5065289530): la prueba de `ValidOnly` afirma que la alta de E-201 guarda `CurpCipher` y `CurpBlindIndex` y que el cifrado no contiene la CURP en claro; así la aserción del *rollback* de `AllOrNothing` prueba algo.
- **A quién se revalida** (MINOR 5065349455): el doble `Authors` guarda el acceso por persona. `…_a_resumed_confirmation_revalidates_who_resumed_it_and_not_who_asked_for_it_first`: quien reanudó suspendido y quien pidió activo detiene con `AuthorNotAllowed` sin efectos; al revés, la toma aplica y cierra.
- **Verificación estricta de la evidencia** (respuesta técnica del dueño 8115711330 en #559). `ImportApplyRules.Evidence` lee cada `import-applied/v1` sin poder fallar abierto: exige objeto, versión, ids no vacíos en forma canónica y ningún trabajador, relación o adscripción repetido entre filas. Ante JSON mal formado o de otro tipo devuelve "no cuadra"; nunca lanza. `SquaresAsync` comprueba que cada relación es **de ese trabajador con esa razón social**, así que no basta un empleo válido de otra persona del tenant. También comprueba que la adscripción nombrada es la que creó el alta para ese trabajador, centro y área. Un cambio posterior cierra esa fila (`ValidTo`) y nunca la reescribe, así que un movimiento legítimo no deshace la prueba. La reconciliación corre en **toda** toma, también con `AppliedRows = 0`.
- **La reconciliación y el cierre** (`CloseImportCommitCommand`), bajo el candado y sobre el intento: con filas `Isolated`, detiene con `KeyConflict` (06: "al terminar ... se detiene con `KeyConflict`"); si las filas `Applied` no coinciden con `AppliedRows`, o alguna no muestra su efecto (evidencia ausente, de otra versión o con una relación que no existe), `EffectsNotReconciled`; sin filas aplicadas, `RowsNotValid` (`AllOrNothing`) o `NoRowApplied` (`ValidOnly`). Si todo cuadra: `Committed` (compare-and-set también sobre `AppliedRows`), `ImportReceipt` (`ImportJobId`, `Kind`, `FileSha256`, `CommitMode`, `AppliedRows`, `CommittedAtUtc`), `ImportCommitted` del sistema con `{ mode, appliedRows }`, la petición del siguiente trabajo y la métrica `imports.commit` con `committed`; aviso 3927.
- **La lista cerrada `ImportHaltReasons`** suma `FileNotVerified`, `AuthorNotAllowed`, `DpaNotAccepted`, `RowsNotValid`, `NoRowApplied` y `EffectsNotReconciled` (letras, hasta 32, ninguno es un `FailureCode`); `ReviewedLogParameters` actualiza la descripción de `ImportCommitJob.LogHalted.reason`. `ApplyNotAvailable` sigue, ahora solo para lo que este corte no aplica.
- `OrganizationAudit.Actions.ImportCommitted`; `ImportVocabulary.AppliedRow` e `IsolatedRow`.
- `Imports_Commit`: la descripción de OpenAPI dice qué hace la confirmación al tomar su turno y que, en este corte, una actualización, un jefe directo, un conflicto o un fallo definitivo la dejan detenida, nunca en `Failed`. `openapi/v1.json` y `packages/api-client/src/generated` regenerados (solo el texto).
- **MINOR 5065145084 y 5065145354 de #559**: la prueba del intento vencido también manda `ApplyImportRowCommand` y `ApplyAllImportRowsCommand` con una fila real, y comprueba `ImportAttemptLost`, cero relaciones `E-70%`, cero `EmployeeCreated` y `AppliedRows = 0`. La prueba del conflicto suma E-504, que está en c2 y en c4 (admitida después y nunca tomada), y comprueba que en c2 queda `Applied`: solo aísla una confirmación admitida **antes**.
- **MINOR 5064535517 de #557**: `…_a_halt_keeps_the_rows_applied_and_the_last_progress_and_audits_the_rows_applied` siembra `AppliedRows = 1` y un `LastProgressAtUtc` conocido antes de detener con `ApplyNotAvailable`, y comprueba que la detención los conserva y que `ImportCommitHalted` lleva `appliedRows = 1`. Sus mutaciones están en la tabla de abajo.
- Sin migraciones: el esquema de 9f-2a ya trae `ImportJobRow.NormalizedJson`, `ImportReceipt` y los estados `Applied`/`Isolated`.

### Supuestos y preguntas abiertas (parte 9g-3b-1)

- `PREGUNTA ABIERTA:` **actualizaciones**. 06 (Identidad de negocio duradera) dice "alta o actualización" por la relación vigente, y 02 RF-ADM-007 "altas y actualizaciones por número de empleado", pero nada define qué columnas cambia una actualización ni con qué efecto en el tiempo (¿la adscripción con `ValidFrom` hoy, como un cambio de adscripción?, ¿los datos personales con su versión?, ¿las fechas de ingreso y antigüedad?, ¿una celda vacía borra o conserva?). Hasta decidirlo, una fila con relación vigente detiene con `ApplyNotAvailable` antes de cualquier efecto del intento (el plan lo detecta antes de aplicar; si aparece después, al aplicar, la fila no se toca).
- `PREGUNTA ABIERTA:` **jefe directo** (`jefe_numero_empleado`). Asignarlo es un evento con `ValidFrom` (`AssignManager`), y 06 no dice desde cuándo rige el del archivo (¿el ingreso?, ¿hoy?) ni qué pasa si el jefe es otra fila del mismo archivo. Mientras tanto, una fila con jefe detiene con `ApplyNotAvailable`; nunca se aplica sin él.
- `SUPUESTO:` los nuevos códigos de detención (`FileNotVerified`, `AuthorNotAllowed`, `DpaNotAccepted`, `RowsNotValid`, `NoRowApplied`, `EffectsNotReconciled`): 06 nombra las situaciones, no sus códigos.
- `SUPUESTO:` `RowsNotValid` y `NoRowApplied` sustituyen a `Failed` hasta 9g-3b-2; con la prueba de cero efectos, esas dos rutas pasarán a `Failed` y los códigos se quedarán solo para lo que siga sin poder probarse.
- `SUPUESTO:` el alcance de quien confirma se resuelve con sus roles como en una sesión con segundo factor (`multiFactor: true`): todos los roles con `Organization.Manage` lo exigen (SEC-024) y la admisión vino de una sesión así; es lo que hace `ReassignApproval` con `Approval.Decide`.
- `SUPUESTO:` un rechazo por alcance en una fila detiene toda la confirmación (`AuthorNotAllowed`) y no marca la fila: es la revalidación de los permisos (06), y quien confirma puede corregir su alcance y reanudar.
- `SUPUESTO:` al pasar una fila a `Error` en la confirmación se mueven `ValidRows` y `ErrorRows`, para que `GET /imports/{id}` y `/errors` coincidan con las filas. 06 no dice si conservan las cifras de la validación.
- `SUPUESTO:` la evidencia `import-applied/v1` (solo ids) es el contenido de `NormalizedJson` de una fila aplicada, y la reconciliación confía en su `employmentId`. 06 clasifica `NormalizedJson` como DP/SUP; aquí no lleva datos personales.
- `SUPUESTO:` el *payload* de `ImportCommitted` es `{ mode, appliedRows }` y su actor es el sistema; cada alta se audita además como `EmployeeCreated` con el autor de la confirmación como `CreatedByUserId`, igual que un alta manual.
- `SUPUESTO:` un `AllOrNothing` con filas en `Error` desde la validación no aplica ninguna: 06 admite el modo con errores (9g-1) pero "todas o ninguna" no deja aplicar las válidas.
- Sin cambio: si 06 pide `Failed` y la prueba de cero efectos no existe, detener; nunca un `Committed` sin todos sus efectos; nunca descartar filas.

### Trazabilidad (parte 9g-3b-1)

- RF-ADM-007, **sin acreditarlo**: faltan actualizaciones y jefe (preguntas abiertas), 9g-3b-2, 9f-2c-2 y la página (9h). Ninguna prueba nueva lleva el prefijo `RF_ADM_007_CA`, y `tools/gates/implemented-rf.txt` no cambia. `Imports:Enabled` sigue apagado. Los cinco puntos de §15 (#533) siguen abiertos, igual que la condición 2 de 8093441960.
- `ImportValidationTests.Apply.cs` (8 pruebas, nuevas; SQL Server con reloj controlado, validación real, cifrado y auditoría reales):
  - `…_valid_only_registers_each_row_on_its_own_a_fallen_worker_applies_only_what_was_missing_and_commits_with_its_receipt` (TST-076): el *worker* cae al enviar la segunda fila; la primera queda `Applied` con su progreso. La retoma aplica solo las pendientes (nunca E-201 dos veces), la fila con el número tomado queda `Error` en `numero_empleado` sin el valor, las cifras siguen a las filas, la evidencia nombra la relación y la adscripción creadas sin datos personales, el recibo y `ImportCommitted` (`{ mode, appliedRows }`, del sistema) se escriben una vez, dos `EmployeeCreated`, una entrega repetida no cambia nada, aviso 3927 y ningún registro filtra nada.
  - `…_all_or_nothing_registers_every_row_or_none_…`: una fila rechazada por el alta revierte la otra (ningún trabajador, ninguna CURP, ningún `EmployeeCreated`) y detiene con `RowsNotValid`; una fila con error desde la validación detiene sin efectos; todas válidas dan `Committed` con su recibo; nunca `Failed`.
  - `…_a_row_with_the_key_of_an_earlier_confirmation_is_isolated_…`: contra una confirmación de posición 1 detenida en `Committing`, en `ValidOnly` la fila en conflicto queda `Isolated`, la otra se aplica y la confirmación se detiene con `KeyConflict` (`appliedRows = 1`); en `AllOrNothing` la fila en conflicto queda `Isolated` y la otra ni se aplica ni se marca.
  - `…_each_take_revalidates_the_agreement_the_author_and_their_scope_the_file_and_the_key_of_each_row_before_any_effect`: sin DPA, `DpaNotAccepted`; autor suspendido, `AuthorNotAllowed`; autor de RH de otro centro, `AuthorNotAllowed` con la fila intacta; archivo cambiado, `FileNotVerified`; clave guardada distinta de la recalculada, la fila `Error` con su mensaje, el hash intacto y `RowsNotValid`; ningún efecto.
  - `…_the_reconciliation_never_commits_an_effect_it_cannot_show_and_a_stale_attempt_writes_nothing`: un intento viejo no marca filas ni cierra (`ImportAttemptLost`); una evidencia que nombra una relación inexistente y un `AppliedRows` que no cuadra detienen con `EffectsNotReconciled`; ningún recibo ni `ImportCommitted`.
  - `…_the_reconciliation_proves_each_effect_for_its_own_worker_and_a_legitimate_move_does_not_undo_it` (8115711330): una evidencia que nombra la relación válida de otra persona del tenant detiene la retoma con `EffectsNotReconciled` sin dar ninguna alta más; una adscripción cerrada por un movimiento legítimo (y otra abierta) sigue probando el alta, y la retoma cierra en `Committed` con su recibo y sin altas dobles.
  - `…_a_row_in_conflict_is_isolated_before_its_revalidation_decides_even_when_it_stopped_being_valid` (#560, MINOR 5065294465 de #559): una fila que la revalidación rechaza y cuya clave validada choca con una confirmación admitida antes queda `Isolated` y la detención es `KeyConflict`, en `ValidOnly` (las demás se aplican) y en `AllOrNothing` (sin efectos), nunca `RowsNotValid`.
  - `…_a_resumed_confirmation_revalidates_who_resumed_it_and_not_who_asked_for_it_first` (#560, MINOR 5065349455 de #559): quien reanudó suspendido detiene con `AuthorNotAllowed` sin efectos; quien pidió suspendido y quien reanudó activo, la toma aplica y cierra.
- `ImportValidationTests.Commit.cs`: `CommittingAsync` siembra filas realistas (la válida con su clave `import-key/v1` y un jefe directo, así que las 5 pruebas de 9g-3a siguen deteniéndose con `ApplyNotAvailable`, ahora por el jefe y antes de cualquier efecto); la del tenant B, revalidada contra B, se detiene con `NoRowApplied` y sus filas quedan `Error`; nueva la del MINOR. `World` sustituye `IPersonAccess` e `IDpaStatus` por dobles conmutables (la base de pruebas no tiene el esquema de identidad).
- Unitarias, `ImportCommitJobTests` (3 nuevas, 1 ampliada; la tercera es `…_reads_fail_closed_with_every_id_of_its_effect_and_none_repeated`, el lector estricto de 8115711330: JSON mal formado, otro tipo u otra versión, id vacío o no canónico y evidencia repetida dan "no cuadra" sin lanzar): la lista cerrada con los 9 motivos; qué rechazos del alta detienen (`Forbidden`, actualización) y cuáles marcan la fila en su columna (número, CURP, centro, campos del validador); y la evidencia que la reconciliación acepta (versión, `employmentId` válido).

### Mutaciones (parte 9g-3b-1)

Cada mutación se aplicó con un script sobre una copia del árbol (reemplazo exacto, `dotnet build tests/Jornada.IntegrationTests`, las pruebas indicadas y restauración comparada con la copia).

| Mutación | Archivo | Pruebas | Resultado |
|---|---|---|---|
| El conflicto con la precedencia invertida (`AdmissionSequence >` la propia) | `ImportCommitApply.cs` | `…_key_of_an_earlier_…` | roja |
| `AllOrNothing`: una fila rechazada no revierte las demás (sigue en vez de lanzar) | `ImportCommitApply.cs` | `…_all_or_nothing_…` | roja |
| `AllOrNothing` con conflicto aplica las demás (sin la detención en la misma transacción) | `ImportCommitApply.cs` | `…_key_of_an_earlier_…` | roja |
| La reconciliación no compara la evidencia con las relaciones | `ImportCommitApply.cs` | `…_reconciliation_never_…` | roja |
| La reconciliación no compara `AppliedRows` | `ImportCommitApply.cs` | `…_reconciliation_never_…` | roja |
| `Committed` sin `ImportReceipt` | `ImportCommitApply.cs` | `…_valid_only_…` | roja |
| `Committed` sin `ImportCommitted` (otra acción) | `ImportCommitApply.cs` | `…_valid_only_…` | roja |
| El compare-and-set de las escrituras sin `AttemptId` | `ImportCommitApply.cs` | `…_reconciliation_never_…` | roja |
| Una fila aplicada no reinicia `RetakeCount` | `ImportCommitApply.cs` | `…_valid_only_…` | roja |
| La clave recalculada no se compara con la guardada | `ImportCommitJob.cs` | `…_each_take_revalidates_…` | roja |
| El archivo no se compara con `FileSha256` | `ImportCommitJob.cs` | `…_each_take_revalidates_…` | roja |
| No se revalida el DPA | `ImportCommitJob.cs` | `…_each_take_revalidates_…` | roja |
| Un rechazo fuera de alcance marca la fila en vez de detener | `ImportCommitApply.cs` | `…_each_take_revalidates_…` | roja |
| `ValidOnly`: un rechazo de una fila detiene todo en vez de seguir | `ImportCommitApply.cs` | `…_valid_only_…` | roja |
| Una fila con jefe directo se aplica (sin detener con `ApplyNotAvailable`) | `ImportCommitJob.cs` | `…_takes_its_turn_in_the_order_of_06_…` | roja |
| MINOR #557: la detención limpia `LastProgressAtUtc` | `ImportCommitTurn.cs` | `…_a_halt_keeps_the_rows_applied_…` | roja |
| MINOR #557: la detención pone `AppliedRows = 0` | `ImportCommitTurn.cs` | `…_a_halt_keeps_the_rows_applied_…` | roja |
| MAJOR #559: la toma no reconcilia los efectos ya aplicados antes de aplicar más | `ImportCommitJob.cs` | `…_reconciliation_never_…` | roja |
| MINOR #559: `ApplyImportRowHandler` sin `RenewAsync` | `ImportCommitApply.cs` | `…_reconciliation_never_…` | roja |
| MINOR #559: `ApplyAllImportRowsHandler` sin el `RenewAsync` de las altas | `ImportCommitApply.cs` | `…_reconciliation_never_…` | roja |
| MINOR #559: `ApplyAllImportRowsHandler` sin el `RenewAsync` de la rama que detiene | `ImportCommitApply.cs` | `…_reconciliation_never_…` | **verde, equivalente**: `ImportCommitTurnRules.HaltAsync` vuelve a exigir el `AttemptId` en su propio compare-and-set; si no lo encuentra, el resultado es `ImportAttemptLost` y la transacción de la petición revierte las marcas. El `RenewAsync` de esa rama es una defensa en profundidad. |
| MINOR #559: el conflicto con `AdmissionSequence !=` la propia | `ImportCommitApply.cs` | `…_key_of_an_earlier_…` | roja |
| MINOR #559: el conflicto sin filtro de `AdmissionSequence` | `ImportCommitApply.cs` | `…_key_of_an_earlier_…` | roja |
| 8115711330: la relación no se compara con el trabajador de la evidencia | `ImportCommitApply.cs` | `…_proves_each_effect_…` | roja |
| 8115711330: el lector deja escapar `JsonException` | `ImportCommitApply.cs` | `…_reads_fail_closed_…` (unitaria) | roja |
| 8115711330: el job ignora la detención de la reconciliación previa y sigue | `ImportCommitJob.cs` | `…_proves_each_effect_…` | **verde, equivalente**: la detención limpió `AttemptId`, así que cada alta posterior responde `ImportAttemptLost` sin efectos. |
| MINOR 5065294465: una fila rechazada por la revalidación no se compara con las confirmaciones anteriores | `ImportCommitApply.cs` | `…_in_conflict_is_isolated_before_…` | roja |
| MINOR 5065294465: `RefuseImportRowsHandler` conserva el motivo pedido aunque aísle una fila | `ImportCommitApply.cs` | las 55 `*Import*` | **verde, defensa**: solo la alcanza `AllOrNothing` cuando el alta falla tras las comprobaciones, y entonces `ApplyAllImportRowsHandler` ya aisló y detuvo con `KeyConflict` cualquier fila rechazada en conflicto; ninguna confirmación anterior puede aparecer entre ambas transacciones (las posiciones son crecientes y una fila `Error` no vuelve). |
| MINOR 5065349455: el doble `Authors` ignora al usuario | `ImportValidationTests.Commit.cs` | `…_a_resumed_confirmation_revalidates_who_resumed_it_…` | roja |
| Sin `ChangeTracker.Clear()` tras un rechazo en `ValidOnly` | `ImportCommitApply.cs` | las 52 `*Import*` | **verde, no cubierta**: los rechazos probados (número o CURP tomados, alcance) ocurren antes de añadir entidades; solo la carrera con la UQ (`DbUpdateException` al guardar) deja entidades rastreadas. Se conserva como defensa; una prueba de esa carrera queda para 9g-3b-2. |

Todas las restauraciones se compararon con la copia (idénticas).

### Cambios a docs propuestos (parte 9g-3b-1)

Van en un PR de documentación aparte:

- 06 ENT-ImportJob (Detención en `Committing`): la lista cerrada de `HaltReason` con los motivos nuevos, y que `RowsNotValid` y `NoRowApplied` sustituyen a `Failed` mientras no exista la prueba de cero efectos.
- 06 ENT-ImportJob y el catálogo de auditoría de 07: el *payload* de `ImportCommitted` (`{ mode, appliedRows }`, actor el sistema) y el formato `import-applied/v1` de `NormalizedJson` en una fila aplicada.
- 06 ENT-ImportJob (Confirmación y reanudación): que las cifras `ValidRows`/`ErrorRows` siguen a las filas que la revalidación pasa a `Error`.
- Según lo que decida el dueño: qué cambia una actualización por importación y desde cuándo rige el jefe directo del archivo.

### Comandos (parte 9g-3b-1)

- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release`: 241/241.
- `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release`: 789/789 (incluye las 3 nuevas y la ampliada; MINOR 5065615508 de #560).
- `dotnet test --project tests/Jornada.IntegrationTests -c Release -- --filter-method "*Import*" --filter-method "*Tst050*" --filter-method "*ApiOperation*"`: 59/59 en e84c1d9f (incluye las 5 nuevas de `ImportValidationTests.Apply.cs` y la nueva de `.Commit.cs`). En 46517a21, `--filter-method "*Import*"`: 53/53 (la sexta de `.Apply.cs`, `…_proves_each_effect_…`; MINOR 5065346412). En 84df70c4 (#560), `--filter-method "*Import*"`: 55/55 (la séptima y la octava de `.Apply.cs`; MINOR 5065615508). En este PR, la aserción de SEC-034 de la prueba de `ValidOnly` descifra la CURP sellada con las llaves de la instancia y compara su índice ciego con el de ese valor (MINOR 5065617574 de #560).
- `… -- --filter-class "*StructureEndpointsTests*"`: 187/187 (45 min; cubre el alta manual tras extraer `EmployeeRegistration` y la admisión y reanudación).
- `pnpm --filter @jornada/api-client generate` (estable al repetirlo) y `typecheck`: sin hallazgos.
- `dotnet format whitespace Jornada.slnx --verify-no-changes`: ningún hallazgo en los archivos tocados (el SDK local 10.0.404 marca archivos ajenos a este PR, igual que en `main`).
- `python3 tools/check_rf_tests.py` y `python3 tools/check_sec_tests.py`: OK (`tools/gates/implemented-rf.txt` sin cambios).

### Rollback (parte 9g-3b-1)

- Revertir el PR. Sin migraciones. Con el interruptor apagado no hay confirmaciones reales.
- Si alguna confirmación de prueba llegó a `Committed`, sus trabajadores, su `ImportReceipt` y su auditoría se quedan (el recibo y la auditoría son append-only; los trabajadores son altas válidas). Las detenidas con los motivos nuevos se quedan detenidas; el código anterior, al reanudarlas, las vuelve a detener con `ApplyNotAvailable`.

### Pendiente (9g-3b-2 y siguientes)

- **Procedencia por `SourceId`** (06, Efectos parciales o inciertos: "los efectos con `SourceId` = el job"; 8115711330: "vínculo auditado inequívoco al job/fila"). El esquema vigente no guarda en `Employee`, `Employment` ni `EmployeeAssignment` el trabajo o la fila que los creó. Por eso 9g-3b-1 comprueba identidad y cardinalidad, pero no procedencia, y no detecta un efecto huérfano que no figure en ninguna evidencia. Hace falta una columna de origen con migración, más su lugar en 06 en un PR de documentación. No se inventa la procedencia: `Imports:Enabled` sigue en `false` y queda como compuerta antes de encender.
- **Respuestas técnicas a las dos preguntas de §22** (8115711330: actualización por *upsert* mínimo y jefe directo con `AssignManager` y D38). Son una propuesta de contrato que requiere ratificación de vigencias y campos. Este corte sigue deteniendo con `ApplyNotAvailable` hasta que se ratifiquen y se formalicen en 06.

- La prueba de cero efectos de la condición 2 de 8093441960 antes de `Failed` (también en la retoma agotada, en `RowsNotValid` y en `NoRowApplied`), con sus pruebas de concurrencia, *worker* viejo, retoma, *rollback*, RLS y varias instancias.
- Las actualizaciones y el jefe directo, cuando el dueño decida las preguntas abiertas.
- La alerta recurrente y el escalamiento a las 24 h y a las 72 h de las detenidas.
- La prueba de 6,500 filas (20 MB) con `punch-online` dentro de sus objetivos; procesar por lotes (`RowsPerBatch`) en `ValidOnly` si la prueba lo pide.
- Después: 9f-2c-2, la página (9h) y la compuerta de encendido de §15.

## 23. La procedencia de las altas importadas (parte 9g-3b-2a)

**Base:** `main` 3147d9be tras #564 (P-09 aprobada por el dueño el 28-dic-2026, opción A; recomendación técnica 8134292486). **Estado:** columnas, escritura de la procedencia y de la cobertura, y EF sin `OUTPUT` en las cuatro tablas. **Sin triggers todavía:** por la revisión adicional 8139477909, los triggers de inmutabilidad van en un paso posterior, después de la barrera de versiones. La reconciliación en ambas direcciones, la cerca de versión y la prueba de cero efectos antes de `Failed` van en 9g-3b-2b. `Imports:Enabled` sigue en `false`; RF-ADM-007 no se acredita.

- **Columnas (migración `ImportProvenance`):** `SourceImportJobId` uid? en `org.Employee`, `org.Employment` y `org.EmployeeAssignment`, sin FK, con IX filtrado `(TenantId, SourceImportJobId) WHERE SourceImportJobId IS NOT NULL`; `ImportJob.ProvenanceVersion` tinyint?. Es aditiva y nullable, y no rellena filas existentes.
- **Escritura:** `EmployeeRegistration.RegisterAsync` recibe `sourceImportJobId` y lo pone en las tres filas antes del `INSERT`, en la misma transacción que marca la fila `Applied` y escribe `import-applied/v1` (condición 1). `POST /employees` no lo pasa: sus altas quedan con `NULL`.
- **Cobertura:** el *compare-and-set* de la admisión (`ImportCommits`) fija `ProvenanceVersion = ImportVocabulary.ProvenanceVersion` (1); la reanudación no la toca (condición 6).
- **Compatibilidad con escritores anteriores (revisión 8139477909, punto 1):** EF SQL Server usa `OUTPUT` para leer `RowVersion`, y SQL Server lo rechaza en una tabla con triggers. Por eso este paso solo declara `HasTrigger` en `Employee`, `Employment`, `EmployeeAssignment` e `ImportJob`, y un binario de este modelo guarda igual con o sin triggers. Toda la suite de este PR corre así: binario nuevo contra esquema sin triggers. Los triggers (`db/security`) llegan en el paso siguiente, solo después de que todos los escritores (API y Worker) corran este modelo. Esa barrera se verifica con la versión desplegada, no con `Imports:Enabled`.
- **Rollback (punto 1):** se corrige hacia adelante. `Down` solo es seguro mientras ningún job haya escrito marcas ni cobertura (con `Imports:Enabled` apagado y antes de los triggers), y nunca después, porque borraría procedencia histórica.
- **Auditoría:** `SourceImportJobId` va en `Unaudited` de las tres entidades: no cambia después del alta, es metadato seudonimizado que no se expone, y la importación ya se audita a sí misma (`ImportCommitted`).

**Pruebas:**
- `ImportValidationTests.Apply.cs`, la de `ValidOnly` ampliada: las dos altas del job llevan `SourceImportJobId` en las tres tablas y la relación de E-203, que no se importó, no lo lleva. La cobertura que fija `AdmitAsync` es 1 (MINOR 5070300905).
- `StructureEndpointsTests.ImportsCommit.cs`: la admisión real fija `ProvenanceVersion = 1`.

**Comandos:**
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores.
- Organization.Tests 789/789; ArchitectureTests 241/241.
- Integración: `--filter-method "*Import*"` 55/55; `MigrationsModelTests` 14/14; la prueba de admisión de `ImportsCommit`.

**Pendiente:**
- **9g-3b-2a-2, triggers tras la barrera de versiones:** `db/security/090_import_provenance.sql`. Ya está probado en el head 183da3fa de #566, con la corrección de la lógica de tres valores. A eso se suman:
  - la guarda de `INSERT` para `ProvenanceVersion` (punto 2: un `INSERT` con cobertura no nula, 52011);
  - la guarda de que existan las columnas (`COL_LENGTH`);
  - el orden de rollback (retirar los triggers antes de cualquier `Down`);
  - los casos de prueba del MINOR 5070300662;
  - las pruebas con varias filas por sentencia y con el rol de la aplicación.
- **9g-3b-2b:**
  - la reconciliación en ambas direcciones con cardinalidades (52010 no autentica por sí solo un `INSERT` con marca: una marca aislada nunca es prueba);
  - la cerca de versión;
  - la prueba de cero efectos con cobertura válida antes de `Failed`;
  - la revalidación de las guardas en cada transacción.

## 24. Los triggers de la procedencia, tras la barrera de versiones (parte 9g-3b-2a-2)

**Base:** `main` 7ee6ce24 tras #566.

**Compuerta de fusión (8139477909 y respuesta 8141948172 de #567).** Que #566 esté en `main` no prueba que esté desplegado, y un CI verde no sustituye esta compuerta. `Imports:Enabled` sigue en `false`. La barrera se cierra de una de estas dos formas:
- **Primer despliegue.** El dueño confirma que no hay ningún ambiente con escritores activos, ni antiguos que puedan reiniciarse (incluidos dev y staging, y los procesos locales o manuales que compartan su base). Se documenta como «primer despliegue, cero escritores anteriores». Ese primer despliegue aplica el esquema y `090` antes de abrir tráfico y arranca solo binarios que contienen #566, con Imports apagado.
- **Ambientes existentes.** Se arma un inventario por ambiente de instancias, slots, jobs y revisiones con su SHA o digest real, no solo una etiqueta de imagen o de rama. Hay que confirmar que todo escritor que pueda llegar a esa base contiene #566 (o algo compatible y probado), incluidas réplicas o slots antiguos reactivables. Tampoco pueden quedar sesiones antiguas, jobs de reintento ni rollback automático hacia un binario con `OUTPUT`. Se comprueba la escritura ordinaria y el `rowversion` con los roles reales, y se registra la evidencia mínima, sin secretos.

Si falta evidencia, no se fusiona ni se instala `090`. Esta compuerta no autoriza ningún despliegue.

**Evidencia registrada (28-dic-2026).** El dueño confirmó en la conversación con el asistente: **primer despliegue, cero escritores anteriores**. Ningún ambiente tiene escritores activos ni antiguos que puedan reiniciarse. La barrera de convivencia queda satisfecha por ausencia. Condiciones del primer despliegue: aplicar el esquema y `090` antes de abrir tráfico, arrancar solo binarios que contienen #566 (7ee6ce24 o posterior) y mantener `Imports:Enabled=false`. Esta evidencia no autoriza desplegar. Si antes del primer despliegue apareciera algún ambiente con escritores, la confirmación deja de valer y hace falta el inventario.

- **`db/security/090_import_provenance.sql`** (condición 2):
  - `TR_<tabla>_SourceImportJobId` (52010) en `Employee`, `Employment` y `EmployeeAssignment` rechaza cualquier `UPDATE` que cambie, anule o asigne la procedencia (también a una fila previa).
  - `TR_ImportJob_ProvenanceVersion` (52011) es ahora `AFTER INSERT, UPDATE`. Una fila nueva con cobertura falla; se mira fila por fila: `inserted` sin fila del mismo `Id` en `deleted`. La cobertura solo se fija en `Validated` → `Committing`, y una vez fijada no cambia ni vuelve a `NULL`.
  - Cada caso de `NULL` se escribe explícito, por la lógica de tres valores.
  - Cada trigger exige que su tabla y su columna existan (`COL_LENGTH`).
- **`MERGE`.** SQL Server dispara el trigger una vez por cada acción del `MERGE`, con solo las filas de esa acción, así que la guarda anterior (`deleted` vacía) ya lo rechazaba: la mutación con la guarda anterior sigue dando 52011. La guarda fila por fila no depende de ese detalle. El caso queda como prueba de regresión (MINOR 5070939699).
- **Rollback (8141948172).** Retirar estos triggers solo se admite en una ventana coordinada, con cero marcas y cero coberturas demostradas y todos los escritores cercados. Si ya hay alguna marca o cobertura, se corrige hacia adelante conservando el esquema y los triggers. Si una emergencia obligara a retirarlos, todo escritor queda cerrado hasta reponerlos y verificarlos, sin `Down` y sin reabrir con un esquema indefenso. Retirar `090` con escritores abiertos dejaría de imponer P-09 en SQL, incluso con Imports apagado.

**Pruebas:**
- `ImportValidationTests.Apply.cs`, la de `ValidOnly`. Cada caso corre dos veces: con la conexión del dueño y con un login que solo tiene `jornada_app_role`, con el tenant en `SESSION_CONTEXT` (MINOR 5070939773).
  - Con 52010: anular, cambiar o asignar la procedencia en las tres tablas; asignarla a filas que no eran del job, incluida una adscripción de E-203 sembrada en la misma transacción; y un `UPDATE` de varias filas donde una sola rompe la regla (MINOR 5070300662).
  - Con 52011: reescribir la cobertura, volverla a `NULL`, fijarla en un job `Validated` sin pasarlo a `Committing`, un `INSERT` con cobertura y un `MERGE` que actualiza un job e inserta otro con cobertura.
  - Después de cada conexión, la prueba confirma que nada quedó escrito (MINOR 5070941719): 2 filas marcadas por tabla, E-203 sin marca ni adscripción nueva, la cobertura del job en 1, el job `Validated` sin cobertura y el mismo número de jobs.
- `StructureEndpointsTests.Employees.cs`, CA1: un alta de `POST /employees` deja `SourceImportJobId` en `NULL` en sus tres filas (MINOR 5070479243).
- Mutación: quitar la guarda de filas nuevas deja la prueba en rojo (el `INSERT` con cobertura).

**Comandos:**
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores.
- Integración: `*Import*` 55/55; `*RF_ADM_006*` 4/4; `MigrationsModelTests` 14/14; `ImportSchemaTests` 6/6; `OrganizationRetentionTests` 2/2.

**Pendiente (9g-3b-2b):**
- La reconciliación en ambas direcciones con cardinalidades. Ni una marca aislada ni estos triggers prueban el origen: 52010 no autentica el origen de un `INSERT`.
- La cerca de versión.
- La prueba de cero efectos con cobertura válida antes de `Failed`.
- La revalidación de las guardas en cada transacción.

## 25. Reconciliación en ambas direcciones y cerca de versión (parte 9g-3b-2b-1)

**Base:** `main` ee160ffb tras #567. `Imports:Enabled` sigue en `false`. No acredita RF-ADM-007.

Este corte aplica las condiciones 3 a 6 de la procedencia (06 ENT-ImportJob, Procedencia de los efectos; 8134292486 de #564) y el punto 4 de la revisión 8139477909 de #566: ni una marca aislada ni los triggers de `090` prueban el origen, y la prueba se arma con la reconciliación cardinal y la cerca.

- **`ImportApplyRules.SquaresAsync`**, la misma reconciliación de cada toma (`ReconcileImportCommitHandler`) y del cierre (`CloseImportCommitHandler`), ahora cuadra solo si se cumplen tres condiciones:
  - **Cobertura de este escritor:** el job tiene `ProvenanceVersion = ImportVocabulary.ProvenanceVersion`. Un `NULL` u otra versión es cobertura incierta, nunca prueba (condición 6).
  - **Ambas direcciones, por job:** las filas de `Employee`, `Employment` y `EmployeeAssignment` con `SourceImportJobId` = el job son exactamente los ids que nombran las evidencias `import-applied/v1`, una de cada tabla por evidencia. Como la evidencia no repite ids, conteos iguales y cada evidencia hallada entre las filas marcadas forman una biyección. Un efecto sin evidencia, una evidencia sin su efecto marcado o una marca repetida no cuadran (condición 3).
  - **Cada efecto marcado es el de su fila:** la relación de ese trabajador con ese patrón, y la adscripción que creó el alta en ese centro y departamento. Una adscripción cerrada después por un movimiento legítimo sigue probando el efecto, porque se cierra (`ValidTo`) y no se reescribe (condición 4).
  - **Ninguna evidencia fuera de `Applied`** (condición 5; recomendación técnica 8145501588 de #569): la reconciliación lee todas las filas del job con su estado. Solo la aplicación de una fila escribe `NormalizedJson`, como su evidencia, y la validación no escribe ninguno. Por eso un `NormalizedJson` en una fila `Valid`, `Error` o `Isolated` es una evidencia o algo que este corte no sabe clasificar, nunca una fila sin efectos, aunque `AppliedRows` y las marcas estén en cero. Se detiene y no se reescribe. `SUPUESTO:` el clasificador de este corte acepta como legítimo, fuera de `Applied`, solo el `NormalizedJson` nulo; si la validación llegara a escribir una forma propia, se agrega al clasificador.
  - Si algo no cuadra, el job se detiene con `EffectsNotReconciled` (condición 5). Las filas `Isolated` siguen deteniendo el cierre con `KeyConflict`.
- **`MarkAsync`** solo marca una fila pendiente sin `NormalizedJson`: nunca sobrescribe una evidencia fuera de `Applied`.
- **Cerca de versión en cada escritura que aplica filas (`RenewCoveredAsync`).** El *compare-and-set* del intento en `ApplyImportRowHandler` y en `ApplyAllImportRowsHandler` exige también `ProvenanceVersion = ImportVocabulary.ProvenanceVersion`. Así la guarda se revalida en cada transacción que aplica, y no solo al tomar el turno. Sin la cobertura de este escritor no se aplica ninguna fila y el intento termina sin efectos (`ImportAttemptLost`); la siguiente toma lo reconcilia y lo detiene.
- `SUPUESTO:` la cobertura incierta se detiene con `EffectsNotReconciled`, el motivo de «procedencia ajena o ambigua» de la condición 5, sin un motivo nuevo en la lista cerrada. Un job de una versión posterior también se detiene, en vez de esperar a un escritor más nuevo. Es lo más conservador mientras hay una sola versión (primer despliegue, §24).

**Pruebas (`ImportValidationTests`):**
- Nueva: `RF_ADM_007_the_reconciliation_squares_in_both_directions_and_the_fence_of_version_halts_a_job_without_coverage`.
  - Una adscripción histórica insertada con la marca del job, que ninguna evidencia nombra: la retoma se detiene con `EffectsNotReconciled` sin aplicar E-902.
  - Un job admitido sin cobertura: con el intento que tiene el turno, ni `ApplyImportRowCommand` ni `ApplyAllImportRowsCommand` aplican (`ImportAttemptLost`), y el Worker lo detiene antes de cualquier fila, sin rellenar la cobertura.
- `CommittingAsync` del mundo de pruebas admite ahora en dos pasos (`Validated` → `Committing`) con la cobertura, como la admisión real. `AdmitAsync` acepta `covered: false`.
- MINOR 5071385906 de #567 (control positivo), en la de `ValidOnly`, con la conexión del dueño y con `jornada_app_role`, en las tres tablas: un `UPDATE` de otra columna de las filas importadas y `SET SourceImportJobId = SourceImportJobId` devuelven 2 filas sin error.
- Nueva: `RF_ADM_007_an_evidence_outside_applied_halts_the_take_without_touching_the_row_even_with_zero_marks_and_counts`. Una evidencia `import-applied/v1` en una fila `Valid` y en una `Error`, y un JSON de forma desconocida, con `AppliedRows` en 0, sin marcas y con la cobertura v1: la toma se detiene con `EffectsNotReconciled`, sin marcar filas ni reescribir su `NormalizedJson`, sin recibo y sin `Committed`.
- Mutaciones: quitar la dirección inversa, la cerca o la lectura de la evidencia fuera de `Applied` deja su prueba en rojo.

**Comandos:**
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores.
- Integración `*Import*`: 57/57.
- `Jornada.Modules.Organization.Tests`: 789/789.
- `Jornada.ArchitectureTests`: 241/241.

**Pendiente (9g-3b-2b-2):** la prueba de cero efectos con cobertura válida antes de `Failed` (retomas agotadas, `AllOrNothing` sin filas válidas, `NoRowApplied`), atómica bajo el bloqueo y la transición, y nunca `Failed` para un bloqueo de política o de autoridad (Política vigente).

## 26. Fallo de la confirmación con cero efectos probados (parte 9g-3b-2b-2)

**Base:** #569 (9g-3b-2b-1). **Norma:** 06 ENT-ImportJob, Fallo de la confirmación (P-10, aprobada por el dueño el 28-dic-2026, PR de documentación #570). `Imports:Enabled` sigue en `false`. No acredita RF-ADM-007.

- **`ImportCommitTurnRules.FailOrHaltAsync`.** Solo acepta los tres fallos definitivos de P-10 (`RetriesExhausted`, `RowsNotValid`, `NoRowApplied`) y el fallo demostrado del archivo de P-11 (`FileNotVerified` con `ImportFileMissing` o `ImportFileChanged`). Cualquier otro motivo, incluidos los bloqueos de política o de autoridad, es un error de programación y nunca llega a `Failed` (Política vigente). Corre en la transacción del llamador, bajo el bloqueo `imports:{TenantId}`:
  0. Lee solo la fila que tiene este intento: el tenant por RLS, el intento, sin detención y dentro de su plazo. Si no la encuentra (un intento viejo, un id que no existe o el job de otro tenant), termina como intento perdido, sin escribir nada y sin lanzar una excepción (revisión técnica 8149211257 de #574). Después revalida la Política vigente con `ImportCommitAuthority.BlockAsync`, en la misma transacción y bajo el bloqueo (revisiones técnicas 8148491884 y 8149211257):
     - el interruptor del ambiente (`Imports:Enabled`), el tipo, y que el modo admitido corresponda al fallo (`RowsNotValid` solo en `AllOrNothing`, `NoRowApplied` solo en `ValidOnly`); si no, `ApplyNotAvailable`;
     - el contrato de encargo vigente; si no, `DpaNotAccepted`;
     - la membresía, el permiso y el alcance de quien confirma sobre las **unidades que nombran las filas** (patrón, centro y área de cada fila del archivo, resueltos al planear). Un alcance que no está vacío no basta: salvo que sea todo el tenant, cada unidad debe estar en él. Sin las unidades (archivo ausente o cambiado de P-11, o sin plan) la autoridad no se puede demostrar y se detiene con `AuthorNotAllowed`. Con alcance de todo el tenant, P-11 sigue pasando a `Failed`.
     Un bloqueo detiene el job con su propio motivo y nunca lo lleva a `Failed`. `FailOrHaltAsync` devuelve el motivo que de verdad escribió (`ImportCommitEnded`), y el paso, la bitácora 3924 y el nuevo 3930 de la toma lo usan (MINOR 5073452139). La toma del turno también revisa ahora `Imports:Enabled` antes de cualquier efecto.
  1. Lee la parte de la prueba de cero efectos que no cabe en el *compare-and-set*: ninguna `ImportJobRow` en `Applied` ni en `Isolated`, ninguna con `NormalizedJson` (una evidencia, también fuera de `Applied`, o una forma que este corte no clasifica; condición 5, 8145501588 de #569) y ninguna fila de `Employee`, `Employment` o `EmployeeAssignment` con `SourceImportJobId` = el job.
  1b. Sin efectos, comprueba que los conteos de diagnóstico cuadren con las filas: `TotalRows` = `ValidRows` + `ErrorRows`, cada uno igual al número de filas en ese estado, y ninguna fila de más. Si no cuadran, se detiene con `EffectsNotReconciled` (8148491884). Con efectos, se detiene con su propio motivo.
  2. Pasa a `Failed` con un *compare-and-set* sobre el intento que exige `AppliedRows = 0`, el tipo `Employees` y la cobertura de este escritor (condición 7). Fija `FailureCode` = el motivo (o el código del archivo en P-11), limpia `AttemptId` y deja `HaltReason` y `HaltedAtUtc` nulos.
  3. Escribe una sola vez `ImportCommitFailed` con `reason`, sin datos del archivo ni de las filas. Suelta el turno, pide el siguiente y cuenta `failed` en la métrica `imports.commit`. La alerta a operación es el registro 3928 con el `FailureCode` (fallos de las filas y del archivo; `HaltImportCommitCommand` devuelve si el job falló o se detuvo), o el 3929 cuando fallan las retomas agotadas; nunca el 3924 ni el 3922 de una detención (MAJOR 5073244914 de #574).
  4. Conserva las `ImportJobRow` y no escribe `ImportReceipt`. `CommitMode`, `AdmissionSequence` y `ProvenanceVersion` no cambian, y el archivo se puede volver a subir.
  5. Si la prueba no pasa o el *compare-and-set* no afecta una fila, se detiene con el mismo motivo (`HaltAsync`).
- **Dónde se usa:**
  - las retomas agotadas, en la toma del turno;
  - un `AllOrNothing` con una fila no válida, en el lote (`ApplyAllImportRowsHandler`) y en el rechazo (`RefuseImportRowsHandler`);
  - el cierre sin filas aplicadas (`CloseImportCommitHandler`: `RowsNotValid` en `AllOrNothing` y `NoRowApplied` en `ValidOnly`).

  - el fallo **demostrado** del archivo durante la confirmación (P-11, aprobada por el dueño el 28-dic-2026, opción (a), con la precisión técnica 8146996277 de #570):
    - el plan devuelve `FileNotVerified` con `ImportFileMissing` solo si el almacén responde que el blob esperado no existe (un acceso denegado, un tiempo agotado o un contenedor ausente lanzan, y el intento se reintenta);
    - lo devuelve con `ImportFileChanged` solo tras una lectura completa con otro SHA-256;
    - `HaltImportCommitCommand` lleva ese código y pasa por `FailOrHaltAsync`: sin efectos, `Failed` con el código del archivo como `FailureCode` y `reason`; con efectos, detenido con `FileNotVerified`;
    - sin un fallo demostrado, se detiene con `FileNotVerified` aunque no haya efectos: un archivo más largo de lo admitido (no se leyó completo), uno que el lector no interpreta y una fila de la validación que el lector no produce con el hash correcto.

  Los demás motivos siguen siendo una detención: `KeyConflict`, `ApplyNotAvailable`, `AuthorNotAllowed`, `DpaNotAccepted` y `EffectsNotReconciled`.
- **`GET /imports/{id}` y `/errors`** (07 §3, ajustado en #570; recomendación técnica 8146250372):
  - La fase de un `Failed` se reconoce por la admisión registrada (`AdmissionSequence`), no por el código ni por tener filas.
  - El de una confirmación conserva sus conteos de diagnóstico con `AppliedRows` = 0, y `/errors` pagina sus filas `Error` junto con `fileProblem`, con el motivo.
  - El de una validación, o uno sin admisión, conserva el contrato anterior: conteos en 0 y `/errors` vacío con `fileProblem`.
  - Se actualizaron las descripciones de los dos endpoints, `openapi/v1.json` y el cliente generado (`packages/api-client`). Ninguna pantalla de la web consume `fileProblem` ni los conteos de un `Failed`.
- **`ImportFailureCodes`** gana `RowsNotValid` y `NoRowApplied`, con su mensaje genérico. El de `RetriesExhausted` ya no habla solo de la validación. **`OrganizationAudit.Actions.ImportCommitFailed`** es la acción nueva.
- Un efecto marcado con el job lo detecta primero la reconciliación de la toma (`EffectsNotReconciled`, §25). La comprobación propia del fallo cubre el que aparece después de esa reconciliación.

**Pruebas (`ImportValidationTests`):**
- Retomas agotadas sin efectos: `Failed` con `FailureCode` `RetriesExhausted`, una sola `ImportCommitFailed`, sin detención, filas conservadas, sin recibo y la admisión intacta.
- `AllOrNothing`: c1 falla con `RowsNotValid`, y su vista muestra 2/1/1 con 0 aplicadas y `/errors` pagina la fila 3 junto con `fileProblem`; c2, con un efecto marcado, se detiene; el mismo archivo de c1 se vuelve a subir y validar.
- Una fila cuya clave ya no es la validada falla con `RowsNotValid` y un archivo cambiado con `ImportFileChanged`; las detenciones por contrato, autor y alcance siguen siendo detenciones.
- La confirmación de otro tenant sin filas válidas falla con `NoRowApplied`.
- Nueva: `RF_ADM_007_the_failure_proves_zero_effects_in_its_own_transaction_and_halts_with_an_effect_marked_after_the_take`, con el intento que tiene el turno; incluye un archivo que ya no está, que falla con `ImportFileMissing`, y una fila que el archivo no produce con el hash correcto, que se detiene con `FileNotVerified` sin `FailureCode`. Una entrega repetida del job fallido no hace nada (una sola `ImportCommitFailed`, sin recibo), y un almacén que no responde no demuestra ausencia: el intento cae y se reintenta, sin `FailureCode` ni bitácora.
- Nueva: `RF_ADM_007_the_failure_halts_instead_without_coverage_with_a_count_or_a_mark_out_of_place_or_with_its_policy_revoked`. Con el intento vigente y `RefuseImportRowsCommand`, catorce casos se detienen sin `FailureCode` y con el motivo escrito en el paso: sin cobertura, otra versión, `AppliedRows` sin filas `Applied`, una marca en `Employee` y otra en `EmployeeAssignment`, una fila `Isolated`, `NormalizedJson` fuera de `Applied`, conteos que no cuadran, el contrato revocado, el autor suspendido, el interruptor apagado, `RowsNotValid` en `ValidOnly`, el permiso conservado solo en otro centro y un alcance parcial sin las unidades. El control positivo, con un autor cuyo alcance es solo el centro de las filas y esas unidades, pasa a `Failed` (MINOR 5073246669, 5073452139 y 5073466334; 8148491884 y 8149211257).
- Nueva: `RF_ADM_007_a_failure_with_an_attempt_that_is_not_the_holder_is_lost_without_effects`: un intento viejo, un id que no existe y el job visto desde otro tenant terminan como intento perdido, sin auditoría y sin soltar el turno de quien lo tiene.
- Nueva: `RF_ADM_007_retakes_exhausted_with_the_policy_revoked_halt_with_its_reason_and_log_it_and_the_switch_off_halts_the_take`: retomas agotadas con el contrato revocado se detienen con `DpaNotAccepted` y registran 3930, nunca 3929 ni 3922. Con el interruptor apagado, la toma se detiene con `ApplyNotAvailable` sin ningún efecto.
- Mutaciones que dejan alguna prueba en rojo: quitar la marca de `Employee`, `NormalizedJson` o `Isolated` de `ZeroEffectsAsync`; lanzar en vez de devolver «perdido»; registrar el motivo pedido en vez del escrito; aceptar cualquier modo; no revisar el interruptor en la frontera o en la toma; aceptar un alcance no vacío sin revisar las unidades, o sin unidades; enviar la detención por política al 3922.
- Nueva: `RF_ADM_007_a_file_changed_after_an_effect_halts_with_file_not_verified_and_never_fails`. El archivo cambia después de aplicar E-997: la retoma se detiene con `FileNotVerified` y conserva la fila aplicada, sin `Failed`.
- MINOR 5072136539 de #569: la cerca también se prueba con un job admitido con otra versión (`ProvenanceVersion + 1`): no aplica filas, se detiene con `EffectsNotReconciled` y conserva la versión.
- Mutaciones: quitar la comprobación propia de cero efectos, o debilitar la cerca a «no nula», deja su prueba en rojo.

**Comandos:**
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 errores.
- Integración `*Import*`: 62/62, con los registros 3928 (archivo ausente) y 3929 (retomas agotadas) comprobados; la mutación que vuelve a registrar «detenido» deja la prueba en rojo.
- `Jornada.Modules.Organization.Tests`: 789/789.
- `Jornada.ArchitectureTests`: 241/241.

## 27. La página de importación de trabajadores (parte 9h-1, UX-079)

**Base:** `main` 75682936 tras #574. `Imports:Enabled` sigue en `false` en todos los ambientes, así que en producción la página muestra «La importación no está disponible por ahora».

**Qué hace.** `personas/importar` (`ImportPage.tsx`, con `Organization.Manage`), enlazada desde Personas («Importar»). Solo el tipo Trabajadores. La importación que se sigue va en `?importacion=<id>`, así que recargar vuelve a ella.
1. **Preparar el archivo.** Explicación de la plantilla. «Descargar plantilla CSV» arma en el navegador el encabezado de `EmployeeImportColumns` (21 columnas, 7 obligatorias), con BOM UTF-8 y CRLF, sin llamar al servidor. «Ver descripción de columnas» muestra cada columna y si es obligatoria.
2. **Subir.** Zona de arrastre con un botón visible equivalente (WCAG 2.5.7). El navegador comprueba un solo archivo `.csv`, no vacío y de 20 MiB como máximo. `POST /imports` lleva `kind=Employees`, el archivo y una `Idempotency-Key`. Respuestas:
   - 503 (interruptor apagado o sin almacenamiento): estado «no disponible», con enlace a «Nuevo trabajador».
   - 409 `DpaNotAccepted`: el aviso existente del contrato.
   - 409 `ImportAlreadyExists`: un mensaje y, si llega `existingImportId`, «Ver esa importación».
   - 429, 413 y 400/415: mensajes genéricos.
   - Cualquier otra: `ErrorState` con el código de soporte.
3. **Revisar.** Consulta `GET /imports/{id}` cada 2 s mientras valida o confirma. Un resumen en una región viva («N filas · V válidas · E con errores»), la tabla de errores de `/errors` paginada (fila, columna o «Toda la fila», motivo; nunca el valor de la celda) y `fileProblem` cuando lo hay. «Importar solo las válidas» aparece con filas válidas; «Importar todo o nada», solo sin filas con errores. «Corregir y volver a subir» regresa al paso 2. Confirmar pide un diálogo y envía `POST /imports/{id}/commit` con el modo y una `Idempotency-Key`.
4. **Resultado.** `Committed` con las altas aplicadas; una detención con un mensaje genérico, el código y lo aplicado hasta entonces; `Failed` con un mensaje genérico, el `FailureCode` y el problema del archivo; `Expired` con las 24 h.

**Fuera de este corte:** «Invitar a los nuevos», actualizaciones de trabajadores existentes y el desglose altas, actualizaciones y sin cambios (el servidor solo da altas), «Descargar errores», reanudar una detención y los otros tipos de importación.

**`SUPUESTO:`**
- «Importar todo o nada» solo se ofrece sin filas con errores: con errores no aplicaría ninguna.
- Una detención no tiene botón «Reanudar»: la página dice que necesita atención de RH o de operación.
- Los textos de `fileProblem` y de los errores por fila se muestran tal como llegan; la API no incluye datos del archivo.
- El diálogo de confirmación antes de confirmar (09 §2.5, acciones con efectos).
- El detalle estable en el problema del archivo (§18): la respuesta técnica del dueño en #537 (comentario 8078329113) mantiene el mensaje genérico en 9h-1. Un detalle de catálogo estable y opcional (`ImportMissingColumns`, con los identificadores canónicos de la plantilla, sin repetir el encabezado y sin datos personales) requiere una porción aditiva aparte con sus pruebas. RF-ADM-007 no se acredita por esto.

**Intentos congelados (#577; revisión técnica del dueño, comentario 8153235558, y MINOR 5074692379).**
- **Subida.** Cada objeto `File` elegido recibe su propia `Idempotency-Key`, un UUID aleatorio; nunca se deriva del nombre, el tamaño o la fecha, porque otro archivo con los mismos datos es otra subida y solo el servidor compara el SHA-256 real. Mientras la subida está en curso o su resultado es incierto (sin respuesta, 5xx incluido el 503, o 409 `Conflict` con `Retry-After`), el archivo y su clave no cambian: el botón «Elegir archivo», la entrada y la zona de arrastre se desactivan (soltar otro archivo se ignora y se anuncia por qué), y «Reintentar con el mismo archivo» reenvía el mismo `File` con la misma clave. Otro archivo se elige solo cuando la subida se resolvió (éxito o 4xx definitivo) o con «Elegir otro archivo», que avisa que la subida anterior pudo llegar al servidor; la página no infiere que no existe, no borra nada desde el navegador y no guarda ni el archivo ni su hash. La respuesta de éxito solo navega si es del intento vigente.
- **Confirmación.** El modo y la clave se fijan al confirmar y quedan congelados mientras el resultado está en duda (en curso, sin respuesta, 5xx o 409 `Conflict` con `Retry-After`): el otro modo y «Corregir y volver a subir» se desactivan, y «Reintentar la confirmación» reenvía el mismo modo con la misma clave. Una confirmación nueva, después de una respuesta definitiva, lleva una clave nueva.
- **409.** Con `sameKeyConflict(error) === 'running'` (409 `Conflict` con `Retry-After`) la página dice «La importación se está procesando» y vuelve a leer la importación cada `Retry-After`. Un 409 `InvalidStateTransition` y un 409 `Conflict` sin `Retry-After` (la petición ya se hizo y su respuesta se perdió) vuelven a leer la importación y muestran su estado real; una respuesta perdida o un 5xx también la vuelven a leer y ofrecen el reintento.

**Pruebas** (`ImportPage.test.tsx`, 19): el encabezado de la plantilla coincide con el del servidor y sus columnas obligatorias; la descarga no hace ninguna petición; subir envía `kind`, el archivo y la clave, y lleva al resumen y la tabla sin «todo o nada» cuando hay errores; el 503 muestra el estado «no disponible»; un archivo que no es CSV se rechaza antes de enviar; «solo las válidas» envía el modo con su clave y termina en `Committed`; las reglas de los modos; «Corregir y volver a subir»; los resultados detenido, `Failed` y `Expired`; el enlace en Personas. Desde #577: con la subida de A en curso no se puede elegir ni soltar B, y la respuesta de A la sigue; tras perder la respuesta de A, el reintento usa la misma clave y el mismo `File`; B con el mismo nombre, tamaño y fecha pero otros bytes recibe otra clave; un 409 `Conflict` con `Retry-After` dice «se está procesando», vuelve a leer la importación, bloquea el otro modo y el reintento conserva modo y clave; y las ramas de error de la confirmación: 409 `InvalidStateTransition`, 409 `Conflict` sin `Retry-After` y respuesta perdida (esta con reintento de mismo modo y clave). Sin cubrir: la transición de sondeo `Validating` → `Validated`.

**Comandos:** `pnpm --filter @jornada/web typecheck` y `lint` sin avisos; `ImportPage.test.tsx` 19/19 y `People.test.tsx` en verde; `pnpm --filter @jornada/web test`: 2058 en verde y 1 en rojo, `verify/zip.test.ts`, que no se toca aquí y también falla sin este cambio en este equipo (Node 22; el repositorio pide Node 24, el del CI).

**RF-ADM-007, sin acreditarlo:** faltan 9f-2c-2 y las preguntas abiertas de actualizaciones y jefe. Ninguna prueba lleva el prefijo `RF_ADM_007_CA` y `tools/gates/implemented-rf.txt` no cambia.

**Rollback:** revertir el commit; no hay migraciones ni cambios de contrato.

## 28. El texto del 503 de la importación (parte 9h-2)

**Base:** `main` 48d6a174 tras #577. Cierra el MINOR 5075137988 de #577: con un 503, la página no puede saber si el archivo llegó (un *gateway* puede responderlo después de que la API lo guardó), así que el texto de «La importación no está disponible por ahora» ya no dice «Tu archivo no se envió ni se guardó». Ahora dice que, mientras esté apagada, ningún archivo se procesa, junto a las acciones congeladas que avisan que la subida anterior pudo haber llegado.

**Pruebas:** `ImportPage.test.tsx` (19) fija que el aviso del 503 no afirma que el archivo no se envió ni se guardó, y que muestra «Reintentar con el mismo archivo» y el aviso de la subida anterior. Con el texto viejo, la prueba queda en rojo.

**Comandos:** `pnpm --filter @jornada/web typecheck`, `lint` y `pnpm run format:check` en verde; `ImportPage.test.tsx` 19/19; `pnpm --filter @jornada/i18n test` 12/12.

**RF-ADM-007, sin acreditarlo.** `Imports:Enabled` sigue apagado. **Rollback:** revertir el commit.

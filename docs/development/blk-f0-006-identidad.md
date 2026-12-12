# BLK-F0-006 — Identidad: OpenIddict, BFF y MFA

> **Estado (1-dic-2026):** el bloque va en PR apilados; con la parte 3c queda completo:
> 1. **1a** — El esquema `identity`: cuentas, membresías y almacenes de OpenIddict (§1).
> 2. **1b** — El servidor OpenIddict en `Jornada.Identity` y el registro de clientes (§2).
> 3. **2a** — Páginas Razor es-MX: inicio de sesión, segundo factor TOTP, selección de tenant, límites de tasa y contraseñas filtradas (§3).
> 4. **2b** — Segundo factor obligatorio: enrolamiento de la app autenticadora y códigos de recuperación (§4).
> 5. **2c** — Recuperación de contraseña y confirmación de cierre de sesión (§5).
> 6. **2d** — Inicio de sesión con código por correo o SMS para trabajadores (`ISmsSender` falso) y celular único en E.164 (§6).
> 7. **2e** — Passkeys (WebAuthn) como segundo factor (§7).
> 8. **3a** — `Jornada.Api` valida los access tokens (Bearer), toma el tenant solo del token (TST-053) y expone `/me/session` y `/me/tenants` (§8).
> 9. **3b** — BFF en `Jornada.Api`: cookie `__Host-jornada`, `X-CSRF`, `/api/v1/bff/*` y revalidación de la sesión (§9).
> 10. **3c** — E2E con Playwright (inicio de sesión web con MFA) y axe, HSTS en los dos *hosts* y el registro de SEC-023, SEC-024, SEC-026, SEC-027 y SEC-031 (§10).

## 1. Esquema `identity` (parte 1a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `JornadaUser` | `Jornada.Infrastructure/Identity` | La persona que inicia sesión (06 §3.2, `ENT-User`), global: puede pertenecer a varios tenants. ASP.NET Core Identity con passkeys (`IdentitySchemaVersions.Version3`), mapeado a `identity.User`, `UserClaim`, `UserLogin`, `UserToken` y `UserPasskey`. Sin `Role`/`UserRole`: los roles viven en `org.RoleAssignment` (05 §8.5). |
| `TenantMembership` | ídem | `(UserId, TenantId)`, `EmployeeId` opcional y único por tenant, `Status` (`Invited`, `Active`, `Suspended`, `Revoked`). Solo IDs. |
| `JornadaIdentityDbContext` + migración `InitialIdentity` | ídem | El esquema con los almacenes EF de OpenIddict (`OpenIddictApplications`, `Authorizations`, `Scopes`, `Tokens`). Instantes en `datetime2(3)` UTC, también el `LockoutEnd` de Identity (convertidor desde `DateTimeOffset`). `CHECK` de dominio en los dos `Status` (06 §1.1), con intercalación binaria: la de la base ignora mayúsculas y EF no podría leer `'active'`. Historial en `identity.__EFMigrationsHistory`. |
| `AddJornadaIdentityStore` | `IdentityServiceCollectionExtensions` | Registra el contexto y fija la versión de esquema de Identity: Identity la lee del proveedor de servicios, y sin ella el modelo no tendría passkeys y no coincidiría con la migración. Lo prueba `IdentityModelTests`. |
| `IdentitySchemaMigration` | `Jornada.DbMigrator` | Orden 20 de 06 §9.1: después de `plat`, antes de los módulos. |
| `db/security/050_identity.sql` | raíz | `jornada_identity_role`: DML en el esquema (`SUPUESTO:` excepción a 06 §5.1, tablas de biblioteca como `hangfire`), con `DENY` sobre `__EFMigrationsHistory`, que es del migrador. `jornada_app_role`: solo `SELECT` de `TenantMembership` (`GET /me/tenants`; `SUPUESTO:` 05 §4.4 no lo lista). |

El esquema está exento de RLS y de la clasificación de `table-classes.json` (06 §4.2); `RlsCoverageReader` ya lo tenía en la lista.

## 2. Servidor OpenIddict (parte 1b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `IdentityServerSetup` | `Jornada.Identity` | Identity (sin roles; contraseña ≥ 8 sin reglas de composición, SEC-023) con su cookie `__Host-jornada-id`, y el servidor OpenIddict: Authorization Code + PKCE (solo S256) y refresh tokens; sin *implicit* ni *password*. Access token de 15 min, JWT firmado sin cifrar (05 §8.1). Refresh con rotación y **sin margen de reutilización** (SEC-026). |
| `OidcEndpoints` | `Jornada.Identity/Oidc` | Los endpoints *passthrough*: `/connect/authorize`, `/connect/token` y `/connect/logout` (OpenIddict valida el protocolo antes). `/connect/revoke` y el descubrimiento los atiende OpenIddict. |
| `TenantMemberships` | ídem | Las membresías activas de una persona: de ellas sale el único tenant del token. |
| `SessionSignIn` | ídem | Abre la sesión del proveedor con `auth_time` y `amr` como *claims* (05 §8.3). Las páginas de la parte 2 lo llaman; las pruebas de la 1b, desde un endpoint solo de prueba. |
| `RefreshTokenReuseAlert` | ídem | Manejador de OpenIddict justo antes del que revoca la familia de un refresh ya canjeado: registra la alerta de SEC-026 (`EventId` 4201, `Critical`) con el cliente y la autorización seudonimizada. |
| `OidcTokenPruning` | ídem | Poda cada hora tokens y autorizaciones que ya no son válidos y tienen más de 14 días. |
| `OidcCredentials` | ídem | Certificados de firma y cifrado desde la configuración (Key Vault). Fuera de Development, sin ellos el *host* no arranca. |
| `JornadaOidc`, `OidcClientRegistration` | `Jornada.Infrastructure/Identity` | Los nombres del contrato (`api`, `jornada-api`, `tenant_id`, `tenant_hint`, `jornada-bff`, `jornada-mobile`) y el alta o actualización de los clientes. |
| `OidcClientsMigration` | `Jornada.DbMigrator` | Orden 21: registra los clientes de la sección `Identity:Clients` en cada despliegue. |

### Cómo decide el endpoint de autorización

1. **Sesión.** Sin sesión, o con `prompt=login` o `max_age`, manda a `/Account/Login` (página de la parte 2) con la solicitud como `ReturnUrl`, sin `prompt=login` ni `max_age` para que la sesión nueva la satisfaga sin bucle. Con `prompt=none` responde `login_required`.
2. **Cuenta.** Si no está `Active`, `access_denied`.
3. **Tenant** (05 §8.1, TST-053). Con `tenant_hint`, ese tenant si la membresía está activa; si no, `access_denied` (nunca lo sustituye por otro). Sin pista: la única membresía activa; ninguna, `access_denied`; varias, manda a `/Account/SelectTenant` (parte 2), que vuelve con `tenant_hint`.
4. **Token.** `sub`, `tenant_id`, `auth_time` y `amr` en el access token y en el de identidad: la API pide la reautenticación reciente desde el access token (05 §8.3, RFC 9470), también con Bearer. Sin nombre, correo, teléfono ni roles. Audiencia `jornada-api` con el *scope* `api`. Un *claim* privado con el *hash* del *security stamp* de la cuenta va solo en los códigos y refresh tokens cifrados.

En `/connect/token`, cada canje (código o refresh) vuelve a exigir que la cuenta esté activa y sin bloqueo, que su membresía en el tenant del token siga activa y que su *security stamp* sea el del inicio de sesión. Si no, `invalid_grant`: un cambio de contraseña o de segundo factor detiene todas las familias de refresh emitidas antes (SEC-026, revocación por usuario).

### Decisiones

- **Sin margen de reutilización del refresh.** OpenIddict acepta por defecto un refresh canjeado durante 30 s (peticiones concurrentes). Con margen cero, cualquier reutilización revoca la autorización y todos sus tokens. `SUPUESTO:` los clientes serializan sus *refresh* (la app móvil lo hará en BLK-F0-011; el BFF, en la parte 3).
- **Una familia por inicio de sesión.** No se crean autorizaciones permanentes: OpenIddict crea una *ad hoc* por flujo, así que una reutilización revoca solo esa sesión y no las de otros dispositivos (la prueba lo verifica).
- **Poda a 14 días**, la vida de un refresh: mientras un refresh canjeado pueda reproducirse, sigue en el almacén y su reutilización se detecta y revoca la familia.
- **Clientes registrados por el DbMigrator**, no al arrancar el *host*: varias instancias arrancando a la vez competirían por crear el mismo cliente. El *host* tampoco toca la base al arrancar.
- **Cookie del proveedor `SameSite=Lax`**, no `Strict`: la solicitud de autorización llega como navegación de primer nivel desde el origen del cliente, y una cookie `Strict` no viajaría (bucle de inicio de sesión). La cookie `Strict` es la del BFF (05 §8.2). `Path=/` explícito, porque el prefijo `__Host-` lo exige y por defecto la ruta es el `PathBase`.
- **El *security stamp* se revisa cada 5 min**, no cada 30 (el valor por defecto): con la cookie deslizante de 30 min, la revisión nunca llegaría a correr, porque la cookie se renueva y su hora de emisión se reinicia antes. Así, un cambio de contraseña o de segundo factor cierra las otras sesiones en 5 min como máximo. La revisión regenera el principal de la sesión y `SessionSignIn.CarryOverAsync` le pasa `auth_time` y `amr`, que describen el inicio de sesión y no la revisión.
- **`SUPUESTO:` cualquier `max_age` pide autenticación nueva.** 05 §8.3 solo usa `max_age=0`. Nunca deja una autenticación más vieja de lo pedido; la parte 2 puede afinarlo.
- **Paquetes mínimos:** `OpenIddict.Server.AspNetCore` (y la validación en la parte 3), no el metapaquete `OpenIddict.AspNetCore`, que arrastra el cliente OIDC y sus integraciones web.
- **IdentityModel alineado en 8.23.0:** OpenIddict sube `Microsoft.IdentityModel.Tokens` y `JsonWebTokens`, y `Microsoft.Data.SqlClient` pedía `Protocols.OpenIdConnect` y `System.IdentityModel.Tokens.Jwt` 7.7.1; Microsoft solo admite la familia en una misma versión, así que hay dos *pins* transitivos.
- **`Microsoft.Bcl.Cryptography` fijado en 10.0.16 (10-dic-2026):** `Microsoft.IdentityModel.Tokens` 8.23.0 lo arrastra desde 10.0.2, y ese día se publicó la vulnerabilidad alta GHSA-jhxf-6qff-p2jg para todas las versiones hasta 10.0.15. NU1903 rompe la restauración (`Directory.Build.props`), así que un tercer *pin* transitivo sube a 10.0.16, la versión que la corrige. Es una actualización de seguridad: no espera la cuarentena de 3 días de `dependabot.yml`.
- **Paquetes de .NET en 10.0.16 (11-dic-2026):** ese día se publicó la vulnerabilidad alta GHSA-fq9x-gv3c-8fxr para `Microsoft.Extensions.Identity.Core` 10.0.15, que llega desde `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, y NU1903 volvió a romper la restauración. Los 16 *pins* de `Directory.Packages.props` que estaban en 10.0.15 suben juntos a 10.0.16, la entrega de servicio que la corrige, para no mezclar versiones de una misma entrega (Identity 10.0.16 pide EF Core y `Microsoft.Extensions` 10.0.16). Con eso desaparecen también las alertas moderadas NU1902 (GHSA-47j5-f64q-w7xc) de los dos paquetes de Identity. Tampoco espera la cuarentena de 3 días. EF Core 10.0.16 sube la transitiva `Microsoft.Data.SqlClient` de 6.1.7 a 6.1.8 (MIT, mismas `SNI.runtime` 6.0.3 y `NativeInterop` 0.20.6); como la excepción de licencia de BLK-F0-004 pide aprobar cada actualización de SqlClient, el PR la pidió y el dueño la aprobó el 2026-12-11.

### Configuración

| Clave | Quién | Valor |
|---|---|---|
| `ConnectionStrings:Sql` | Identity, DbMigrator | Como los demás *hosts*. En Azure, la identidad administrada de `jornada_identity`. |
| `Identity:Issuer` | Identity | Origen público del proveedor (p. ej. `https://id.jornada.mx/`), HTTPS: emisor de los tokens y origen de los enlaces que manda por correo. Obligatorio fuera de Development (el *host* no arranca sin él); en Development, sin él, el de cada solicitud. |
| `Identity:Credentials:SigningCertificates:N`, `Identity:Credentials:EncryptionCertificates:N` | Identity | PFX en base64 desde Key Vault (BLK-F0-008). Varios por sección para la rotación de 90 días con traslape. Solo Development arranca sin ellos. |
| `Identity:Clients:Bff:Secret`, `:RedirectUris:N`, `:PostLogoutRedirectUris:N` | DbMigrator | El secreto viene de Key Vault en el *pipeline*; nunca en el repositorio. |
| `Identity:Clients:Mobile:RedirectUris:N`, `:PostLogoutRedirectUris:N` | DbMigrator | Los App Links / Universal Links verificados. |

En local: `dotnet run --project src/Hosts/Jornada.Identity --launch-profile https` (OpenIddict rechaza HTTP; usa el certificado de `dotnet dev-certs https`). En Development, OpenIddict crea sus certificados de desarrollo en el almacén del usuario.

`SUPUESTO:` el anillo de llaves de Data Protection (cookie del proveedor, tokens de Identity) se comparte entre instancias con el despliegue (BLK-F0-008/009). En local y en las pruebas basta el de cada proceso.

## 3. Páginas de la sesión (parte 2a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `Login` | `Jornada.Identity/Pages/Account` | Correo y contraseña (UX-130, personal con acceso a datos de terceros). Un solo mensaje genérico para todo fallo: contraseña equivocada, cuenta inexistente, bloqueada o inactiva (SEC-027, sin enumeración). Una cuenta inexistente cuesta la misma verificación de contraseña que una real (sin enumeración por tiempo). `autocomplete` para gestores de contraseñas y sin CAPTCHA (WCAG 3.3.8). |
| `LoginWith2fa` | ídem | Segundo factor con app autenticadora (SEC-024). Un código equivocado cuenta como intento fallido de la cuenta. Cada código se acepta una sola vez (`AuthenticatorCodes`). La sesión abre con `amr` = `pwd`, `otp`, `mfa`. Entre los dos pasos, la cookie corta de Identity (`__Host-jornada-2fa`, `SameSite=Strict`). |
| `SelectTenant` | ídem | Las membresías activas; la elegida vuelve a la solicitud de autorización como `tenant_hint`, que el endpoint revisa otra vez. Solo regresa a `/connect/authorize` (sin redirección abierta). |
| `SessionPagesSetup` | `Jornada.Identity/Pages` | Bloqueo de la cuenta a los 5 fallos por 5 min (Identity). Límite por IP de 20 intentos por minuto en cada formulario; arriba, 429 (SEC-027). Encabezados de una página con credenciales: `frame-ancestors 'none'`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, CSP; HSTS con *preload* fuera de Development (SEC-031). |
| `LocalBreachedPasswords`, `BreachedPasswordValidator` | `Jornada.Identity/Security` | Contraseñas filtradas o demasiado comunes, revisadas localmente (la contraseña no sale del *host*), con un mensaje genérico (SEC-023). |
| `UniqueEmailValidator` + índice único filtrado `EmailIndex` | ídem; migración `UniqueEmail` | Una cuenta por correo (el inicio de sesión busca por él); las cuentas sin correo pueden ser muchas. |
| `ITenantDirectory` | `Jornada.Identity/Oidc` | Los nombres de los tenants en la página de selección. |

### Decisiones

- **Mensaje genérico también para el bloqueo.** UX-130 pide un "mensaje de bloqueo temporal"; SEC-027 pide mensajes sin enumeración. Un mensaje distinto para una cuenta bloqueada revelaría que existe, así que el único mensaje dice las dos cosas ("…después de varios intentos fallidos la cuenta se bloquea unos minutos").
- **El límite cuelga del *endpoint* de la página, no de la ruta** (`[EnableRateLimiting]` en el modelo de la página): `/Account/Login/`, `/ACCOUNT/LOGIN` y cualquier otra forma que llegue a la página cuentan como el mismo formulario. Solo los POST son intentos.
- **Todo intento fallido cuesta exactamente una verificación de contraseña**, también el de una cuenta bloqueada, sin contraseña (invitada que aún no activa) o inexistente: Identity rechaza las dos primeras antes de calcular el *hash*, y el tiempo revelaría que la cuenta existe. Queda una diferencia menor: la escritura del intento fallido de una cuenta existente.
- **Cada código TOTP se acepta una sola vez:** se recuerdan todos los aceptados en 5 min, no solo el último (un código anterior sigue vigente después de usar uno nuevo), y el registro se guarda con el *concurrency stamp* de la cuenta, así que de dos POST simultáneos con el mismo código solo uno pasa.
- **El límite por IP no cubre el endpoint de token.** Los *refresh* de miles de usuarios detrás de un NAT de operador comparten IP. El código de autorización exige PKCE y el refresh es de un solo uso (SEC-026).
- **`SUPUESTO:` la IP del cliente llega bien al *host*:** App Service para Linux habilita los *forwarded headers*; detrás de Application Gateway (staging/prod) se configura con el despliegue (BLK-F0-009). Si no, todos los intentos compartirían una partición.
- **`PREGUNTA ABIERTA:` el conjunto de contraseñas filtradas** y su licencia (ninguno está en 05 §3.4.1). Mientras tanto, `SUPUESTO:` aplica una lista corta de contraseñas obvias escrita para este código, más el archivo de `Identity:BreachedPasswords:Path` (SHA-1 por línea, el formato habitual) si se configura. La lista vive en memoria (unos 40 B por entrada: caben algunos millones) y se carga al arrancar el *host*, así que una ruta mal configurada detiene el despliegue. El conjunto público completo (cerca de mil millones) necesitaría otra estructura (búsqueda binaria sobre el archivo ordenado), a decidir junto con el conjunto.
- **`SUPUESTO:` nombres de los tenants.** Viven en `plat.Tenant`, que aún no existe y que `jornada_identity` no lee. Hasta que llegue el módulo de plataforma (con una vista mínima para `jornada_identity`, 05 §4.4), cada tenant se muestra como "Empresa" y el inicio de su id.
- **Fuera de la parte 2a**: el enrolamiento y la MFA obligatoria (parte 2b, §4); la recuperación de contraseña y la confirmación de cierre de sesión (parte 2c, §5); el código por correo o SMS para trabajadores (`ISmsSender` falso) y las passkeys (parte 2d).

## 4. Segundo factor obligatorio (parte 2b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `IMfaPolicy` / `EveryAccountRequiresMfa` | `Jornada.Identity/Security` | Si una cuenta debe tener segundo factor (SEC-024). Desde BLK-F1-009 parte 9d-2 la política es `RoleBasedMfaPolicy`: por rol, con `[identity].AccountRequiresMfa`. |
| `EnrollAuthenticator` | `Jornada.Identity/Pages/Account` | Tras la contraseña correcta de una cuenta sin factor, cuando la política lo exige: clave de la app autenticadora (texto y enlace `otpauth://`), un código válido activa el factor, muestra 10 códigos de recuperación una sola vez y abre la sesión con `amr` = `pwd`, `otp`, `mfa` (CA de SEC-024: "se le obliga a enrolar antes de acceder"). Una cuenta que ya tiene factor va al segundo paso: el enrolamiento nunca reemplaza un factor. |
| `LoginWithRecoveryCode` | ídem | Un código de recuperación en lugar de la app; se consume al usarlo y un código equivocado cuenta como fallo de la cuenta. |
| `PendingSignIn` | `Jornada.Identity/Pages` | La cookie del paso pendiente (`__Host-jornada-2fa`) con el *hash* del *security stamp*: la abre `Login`, y las tres páginas del segundo paso (`LoginWith2fa`, `LoginWithRecoveryCode`, `EnrollAuthenticator`) la aceptan solo mientras el *stamp* no cambie. |
| `AuthenticatorCodes` | `Jornada.Identity/Security` | Verificación de códigos TOTP compartida por el segundo paso y el enrolamiento, con la protección contra repetición. |
| `JornadaUserStore` | ídem | El almacén de Identity con los códigos de recuperación guardados como SHA-256: Identity los guarda en claro en `identity.UserToken`, y son un segundo factor. El canje no delega en el de Identity, que guardaría los códigos restantes con un segundo *hash*. |
| `OidcEndpoints.AuthorizeAsync` | `Jornada.Identity/Oidc` | Una cuenta que debe tener factor no recibe token de una sesión abierta sin él (`amr` sin `mfa`): vuelve a iniciar sesión; con `prompt=none`, `interaction_required`. |

### Decisiones

- **`SUPUESTO:` toda cuenta que inicia sesión en el proveedor debe tener segundo factor** mientras no existan los roles. SEC-024 lo exige para los roles con acceso a datos de terceros, que viven en `org.RoleAssignment` (BLK-F0-007, que depende de este bloque). Es la lectura conservadora: hoy solo el personal entra con contraseña (UX-130), y los trabajadores tendrán sus métodos con la activación (BLK-F1-009), cuando la política lea los roles.
- **Una clave nueva en cada enrolamiento, y el paso pendiente atado al *security stamp*:** el inicio de sesión que manda a enrolar genera la clave de la app (`ResetAuthenticatorKeyAsync`, que cambia el *stamp*), y la cookie del paso pendiente (`PendingSignIn`) lleva el *hash* del *stamp* de ese momento. Así, la clave se mantiene dentro de ese paso pendiente (se puede recargar la página), pero cualquier paso pendiente anterior de la cuenta, quizá abierto con una contraseña filtrada, deja de valer: nunca ve ni enrola la clave que otra persona está enrolando. Lo mismo vale para el segundo paso y el código de recuperación (un cambio de contraseña entre los dos pasos también los cierra). Primero se guardan los códigos de recuperación y después se activa el factor: si cualquiera de los dos falla (por ejemplo, por concurrencia en la fila de la cuenta), el factor queda apagado, la página lo dice, no abre la sesión y el siguiente inicio de sesión vuelve a enrolar. Los códigos guardados antes de un factor que no se activó nunca se mostraron y no sirven: un código de recuperación exige el factor activo, y el siguiente enrolamiento los reemplaza.
- **El enrolamiento usa la cookie corta de Identity del segundo paso pendiente** (`__Host-jornada-2fa`), ahora de 15 min para dar tiempo a instalar la app. Quien conoce la contraseña de una cuenta que aún no tiene factor puede enrolar el suyo: es el primer uso de cualquier segundo factor; la contraseña sigue siendo la barrera.
- **Clave de la app en texto y enlace `otpauth://`**, sin código QR: un QR necesita una dependencia nueva o un generador propio. `SUPUESTO:` se agrega con la UI final si hace falta.
- **La clave TOTP queda como la guarda Identity** (en `identity.UserToken`): la verificación necesita recuperarla. La protege el cifrado en reposo de Azure SQL.

## 5. Recuperación de contraseña y cierre de sesión (parte 2c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `ForgotPassword` | `Jornada.Identity/Pages/Account` | "¿Olvidaste tu contraseña?" (UX-130). La misma respuesta para cualquier correo (SEC-027). Una cuenta activa con contraseña recibe un enlace que vence en una hora (`DataProtectionTokenProviderOptions.TokenLifespan`). El enlace empieza con el origen de `Identity:Issuer` (`PublicOrigin`), nunca con el `Host` de la solicitud. |
| `ResetPassword` | ídem | La contraseña nueva, revisada como cualquier otra (longitud, filtradas: SEC-023). Cambia el *security stamp*: cierra todas las sesiones y familias de refresh de la cuenta (SEC-026) y el enlace deja de servir. No abre sesión: se vuelve a entrar, con segundo factor. |
| `IIdentityEmailSender` | `Jornada.Identity/Security` | Los correos del proveedor, con contenido genérico (D26, D22): solo para qué es y el enlace, sin nombres. |
| `SpanishIdentityErrorDescriber` | ídem | Los mensajes de Identity que ve una persona, en es-MX. |
| `Logout` + `OidcEndpoints.EndSessionAsync` | `Jornada.Identity/Pages/Account`, `Oidc` | Un GET a `/connect/logout` cierra la sesión sin preguntar solo si su `id_token_hint` es de la cuenta de esa sesión (mismo `sub`); cualquier otro GET, con o sin *hint*, pide confirmación: la cookie `Lax` de la sesión viaja en una navegación entre sitios, así que un enlace en otro sitio podría cerrarla. La confirmación hace un POST al mismo endpoint (un POST entre sitios no lleva la cookie `Lax`). Sin sesión no hay nada que cerrar: vuelve directo al cliente. |

### Decisiones

- **`SUPUESTO:` el proveedor de correo** (Azure Communication Services, D42) llega con el módulo de notificaciones. Mientras tanto el proveedor de identidad no envía nada (`UnsentIdentityEmailSender`) ni registra el enlace, que es una credencial. Las páginas se comportan igual.
- **Enlace de una hora y de un solo uso**: el uso lo cierra el cambio de *stamp* de la contraseña nueva.
- **La contraseña nueva no abre sesión ni levanta un bloqueo**: la persona vuelve a iniciar sesión con su segundo factor.
- **El origen de los enlaces sale de la configuración, no de la solicitud**: con un `Host` falsificado, el correo llevaría a la persona un enlace válido a otro sitio, y el token a quien lo controla. Por eso `Identity:Issuer` es obligatorio fuera de Development (también fija el emisor de los tokens); el filtrado de `Host` del ingreso, cuando llegue la infraestructura, es una segunda barrera.
- **El `id_token_hint` no prueba quién tiene el navegador**: OpenIddict valida su firma y su emisor (y acepta uno vencido), así que el de cualquier cuenta pasaría. Solo cierra sin preguntar el *hint* de la cuenta de la sesión.

## 6. Inicio de sesión con código (parte 2d)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `LoginWithCode` | `Jornada.Identity/Pages/Account` | "Correo o celular" (UX-130, trabajadores). Cualquier identificador válido lleva a la misma página siguiente (SEC-027). Solo se envía código si el identificador es de una cuenta que puede usarlo: activa, sin bloqueo, con ese canal **confirmado** y sin segundo factor. |
| `EnterCode` | ídem | Los 6 dígitos (se puede pegar, con espacio o guion) y "Reenviar código" al minuto. Un mensaje genérico para cualquier fallo; un código equivocado cuenta como fallo de la cuenta (bloqueo tras 5). Un código correcto abre la sesión con `amr` = `sms` o `email`. |
| `SignInCodes` | `Jornada.Identity/Security` | El código: 6 dígitos aleatorios, vence en 5 min, admite 5 intentos (SEC-027) y se gasta al usarlo. Uno por cuenta a la vez, en `identity.UserToken` como *hash*, con canal, hora e intentos; uno nuevo reemplaza al anterior. Cada cuenta recibe como máximo uno por minuto, aunque lo pidan varios navegadores. Cada intento se guarda **antes** de comparar, con el *concurrency stamp* de la cuenta: de varias solicitudes simultáneas solo compara la que guardó su intento. |
| `PendingCodeSignIn` | `Jornada.Identity/Pages` | Cookie protegida `__Host-jornada-code` (15 min, `SameSite=Strict`) con lo que la persona escribió y la hora de su último código. Existe haya cuenta o no, así que "Reenviar código" responde igual en los dos casos. El correo o el celular nunca viajan en una URL. |
| `PhoneNumbers`, `UniquePhoneNumberValidator` | `Jornada.Identity/Security` | Celulares siempre en E.164 (`+525512345678`) y uno por cuenta. Respaldo en la base: índice único filtrado `PhoneNumberIndex` y `CK_User_PhoneNumber` (migración `UniquePhoneNumber`). |
| `ISmsSender`, `IIdentityEmailSender.SendSignInCodeAsync` | `Jornada.Identity/Security` | Envío del código. El SMS lleva solo el código y el nombre del producto (05 §10.1, D26). |

### Decisiones

- **Solo con un canal confirmado.** Un correo o un celular que capturó RH y nadie comprobó entregaría la cuenta a quien lo tenga (por ejemplo, un dígito mal escrito del celular). El canal cuenta solo con `EmailConfirmed` o `PhoneNumberConfirmed`, que confirmará la activación con su código (05 §8.4, BLK-F1-009). Hasta entonces, ninguna cuenta importada recibe código.
- **El intento se guarda antes de comparar.** Así, una ráfaga de solicitudes en paralelo no compara más códigos que los intentos guardados. Incluso antes de este cambio, una adivinanza solo ganaba si su escritura llegaba primero (la que gasta el código usa el mismo *stamp*), pero así el límite de 5 comparaciones vale literalmente.
- **Solo para cuentas sin segundo factor.** Una cuenta que tiene segundo factor o lo debe tener (personal con acceso a datos de terceros: SEC-024, UX-130) entra con contraseña y segundo factor; a esas cuentas nunca se les envía código, y la página lo explica con un texto fijo para todos. Con la política de entonces (`EveryAccountRequiresMfa`), ninguna cuenta recibía código en producción; desde BLK-F1-009 parte 9d-2 (`RoleBasedMfaPolicy`), un trabajador sin rol sobre datos de otros puede recibirlo cuando su canal esté confirmado.
- **`SUPUESTO:` el proveedor de SMS** no está elegido (05 §10.1, "por definir"; entra al inventario de subencargados, PRV-030). Mientras tanto `UnsentSmsSender` no envía nada ni registra el código, que es una credencial. El correo sigue el mismo `SUPUESTO` de la parte 2c.
- **`SUPUESTO:` diez dígitos sin clave de país son un celular de México** (+52), y el `1` después de +52 (eliminado en 2019, pero aún se escribe) se descarta. Un número de otro país empieza con `+`.
- **`SUPUESTO:` `amr` = `email`** para el código por correo: RFC 8176 no tiene un valor para ese caso, y permite valores no registrados (quien no los conoce los ignora). El código por SMS usa `sms`.
- **El *hash* del código no es una barrera**: con un millón de códigos posibles, quien lea la tabla lo prueba todo. Las barreras son la vida de 5 min y los 5 intentos. El *hash* solo evita que el código quede a la vista.
- **El tiempo de espera de "Reenviar código" se cuenta desde la cookie, no desde la cuenta.** Contarlo desde la cuenta diría si existe. Aparte, cada cuenta recibe como máximo un código por minuto, sin avisar (costo de SMS y *spam*).
- **Diferencia de tiempo:** a un identificador de una cuenta que puede usar código se le escribe y se le envía; a uno desconocido, no. Es la misma diferencia que aceptamos en "¿Olvidaste tu contraseña?" (parte 2c). El límite por IP (20/min por formulario) acota la enumeración por tiempo.
- **`CK_User_PhoneNumber` usa intercalación binaria**: con una intercalación de Windows (`Latin1_General_100_CI_AS`), `'²'` coincide con `[0-9]` en `LIKE`. La intercalación SQL del servidor lo rechaza de todos modos, pero el CHECK no debe depender de la intercalación de la base.
- **`SUPUESTO:`** la página de inicio de sesión ofrece las dos entradas (contraseña y código). Qué página abre primero según el cliente (por ejemplo, la app móvil va directo al código) se decide con la app (BLK-F0-011).

Incluye los 2 MINOR de la revisión de Eduard0corona/ChecadorDigital#60:
- un `userId` que no es GUID en el enlace de recuperación responde "El enlace no es válido", no 500;
- pruebas de que la contraseña nueva no abre sesión ni levanta un bloqueo.

## 7. Passkeys como segundo factor (parte 2e)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `EnrollPasskey` | `Jornada.Identity/Pages/Account` | La alternativa a la app autenticadora para una cuenta que debe tener segundo factor (SEC-024: "TOTP o passkeys"). Una passkey nueva y válida activa el factor, muestra 10 códigos de recuperación una sola vez y abre la sesión con `amr` = `pwd`, `pop`, `mfa`. No reemplaza un factor existente. |
| `LoginWithPasskey` | ídem | El segundo paso con la passkey después de la contraseña. `Login` manda aquí a una cuenta con passkey, y a `LoginWith2fa` a una que solo tiene la app; cada página enlaza a la otra cuando la cuenta tiene las dos. Una respuesta fallida cuenta como fallo de la cuenta (bloqueo a los 5, SEC-027). El contador de firmas se guarda antes de abrir la sesión. |
| `PasskeyCeremonies` | `Jornada.Identity/Security` | Las dos ceremonias WebAuthn sobre `IPasskeyHandler` de Identity, que hace las verificaciones (reto, origen, RP ID, firma, verificación del usuario). El estado entre las opciones y la respuesta vive en una cookie protegida propia (`__Host-jornada-passkey`, 5 min, `Strict`), atada a la cuenta y a la ceremonia, y se gasta con la primera respuesta. |
| `wwwroot/js/passkey.js` | `Jornada.Identity` | Pide las opciones a la página (POST con el token antifalsificación), corre `navigator.credentials.create()`/`.get()` y envía la respuesta en el formulario. Sin script en línea: la CSP solo permite scripts de este origen. |

### Decisiones

- **No se usa la API de passkeys de `SignInManager`.** Guarda el estado en la cookie del paso pendiente y la reemplaza, así que terminaría el paso pendiente atado al *stamp* (`PendingSignIn`). Además, su inicio de sesión con passkey se salta el segundo factor y registra `amr` = `pwd`. Por eso se usa directamente `IPasskeyHandler`, con estado propio.
- **Solo como segundo factor, después de la contraseña** (UX-130: "correo + contraseña + segundo factor (app autenticadora o llave de acceso/passkey)"). El inicio de sesión sin contraseña queda fuera de este bloque.
- **`amr` = `pop`** (RFC 8176, prueba de posesión de una llave): una passkey sincronizada no siempre vive en hardware, así que `hwk` diría más de lo que se sabe.
- **El RP ID es el host de `Identity:Issuer`, y una respuesta solo cuenta desde el origen público** (`PublicOrigin`: el del emisor, o el de la solicitud solo en Development). No cuenta el `Origin` ni el `Host` que traiga la solicitud. Es la misma regla de los enlaces por correo (parte 2c).
- **La verificación del usuario es obligatoria** (huella, rostro o PIN), y está escrita en la configuración en lugar de dejarla al valor por defecto. **`SUPUESTO:`** no se pide atestación ni se limita la lista de autenticadores.
- **Al enrolar la passkey se borra la clave de la app que nadie confirmó.** El inicio de sesión que manda a enrolar prepara una clave de la app, y la página de la app la muestra. Si la persona elige la passkey, esa clave se borra antes de activar el factor; si no, cualquiera que la hubiera visto (y supiera la contraseña) pasaría el segundo paso sin la passkey.
- **Al activarse el factor solo queda la passkey de ese enrolamiento** (`EnrolmentPasskeys`). Una passkey guardada por un enrolamiento que falló después (quizá de alguien que conocía la contraseña) empezaría a valer cuando la persona activara cualquier factor. Por eso el inicio de sesión que manda a enrolar borra las passkeys de una cuenta sin factor, igual que reinicia la clave de la app, y ambos enrolamientos borran cualquier otra justo antes de activar el factor.
- **Una respuesta por ceremonia:** después de una respuesta fallida, aun la correcta para las mismas opciones encuentra el estado gastado y hay que volver a pedirlas.
- **Defensa en profundidad:** la cuenta se revisa en el estado y en el resultado de Identity. Por las páginas, esas revisiones no pueden fallar solas, porque Identity ya revisa lo mismo.

Incluye el MINOR de la revisión de Eduard0corona/ChecadorDigital#61: la prueba de bloqueo y 429 del código usa los números de SEC-027 (5 y 20), no las constantes del código, y comprueba que no hay bloqueo antes del quinto fallo.

## 8. API: access tokens y tenant de cada solicitud (parte 3a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `AddJornadaApiAuthentication` | `Jornada.Api/Auth` | Valida localmente los access tokens de Jornada.Identity con OpenIddict.Validation (05 §8.1): firma con las llaves que publica el proveedor, emisor, audiencia `jornada-api` y vigencia. Solo los tokens emitidos para esta API: el token de identidad, el de refresh o un access token sin el scope `api` dan `401 Unauthenticated`. |
| `IdentityProviderConfigurationRetriever` | ídem | El documento de descubrimiento y el JWKS del proveedor, que lee el `OpenIdConnectConfigurationRetriever` de Microsoft.IdentityModel, solo por HTTPS. El `ConfigurationManager` los guarda en caché y los refresca, y publica varias llaves durante una rotación con traslape. |
| `UseJornadaApiAuthentication` | ídem | Autenticación, luego el `TenantScope` de la solicitud (TST-053) **solo** a partir del `tenant_id` del token, y luego autorización. Una cabecera, la ruta, la consulta o el cuerpo nunca eligen el tenant. |
| `GET /api/v1/me/session` | `Jornada.Api/Session` | La persona (`sub`), su tenant, cuándo y cómo se autenticó (`auth_time`, `amr`) y hasta cuándo esa autenticación cuenta como reciente (`reauthValidUntil`, el nombre de 07 §3; 05 §8.3: 10 min). Política `member`: autenticada y con un solo tenant en el token. |
| `GET /api/v1/me/tenants` | ídem | Las membresías activas de la persona, con la del token marcada, en la envoltura de lista de 07 §1.5. Lee `identity.TenantMembership` con el `SELECT` que ya tiene `jornada_app_role`. |
| `AuthenticationOperationTransformer` | `Jornada.Api/OpenApi` | Las operaciones que piden autorización declaran `bearerAuth` y el `401` (Problem Details de 07 §1.3) en `openapi/v1.json`. |

### Configuración

| Clave | Host | Qué es |
|---|---|---|
| `Identity:Authority` | Api | Emisor de Jornada.Identity (p. ej. `https://id.jornada.mx/`), HTTPS. Obligatorio fuera de Development (el *host* no arranca sin él); en Development, sin él, el *host* de identidad de `launchSettings.json` (`https://localhost:7280/`). |

### Decisiones

- **Sin `OpenIddict.Validation.SystemNetHttp`.** Arrastra `Microsoft.Extensions.Http.Polly`, que 05 §3.4 regla 4 no permite (solo como dependencia de `Microsoft.Extensions.Http.Resilience`). La validación sigue siendo de OpenIddict (05 §8.1); el documento de descubrimiento lo lee el `OpenIdConnectConfigurationRetriever` de Microsoft.IdentityModel (ya fijado en 8.23.0), con un cliente de `IHttpClientFactory` por solicitud.
- **`SUPUESTO:` roles y permisos vacíos** en `/me/session` hasta BLK-F0-007, que los carga por solicitud desde SQL (05 §8.5).
- **`SUPUESTO:` `/me/tenants` sin nombre del tenant**: todavía no hay catálogo de tenants con nombre (el directorio de la parte 2a tampoco lo tiene).
- **Un token autenticado sin `tenant_id` no abre ningún `TenantScope`**, y la política `member` lo rechaza. Los tokens de este proveedor siempre llevan uno.

## 9. BFF de la web (parte 3b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `AddJornadaBff` | `Jornada.Api/Auth` | Cliente confidencial OIDC de Jornada.Identity (`jornada-bff`; 05 §8.2) con el manejador de Microsoft: Code + PKCE (S256), `response_mode=query`, scopes `openid offline_access api`. Al volver, la sesión queda en la cookie `__Host-jornada` (`HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`, sin `Domain`), con 30 min de inactividad deslizante y 12 h como máximo. Un esquema de política elige Bearer si la solicitud trae `Authorization: Bearer`, y si no, la cookie. |
| `BffSession`, `BffTokens` | ídem | Cada vez que vence el access token (cada 15 min de uso), la sesión se confirma con Jornada.Identity mediante el refresh, que solo procede mientras la cuenta y la membresía sigan activas y el *stamp* no cambie (SEC-026). Si no se confirma, termina. Los refresh de una sesión se serializan y la respuesta se recuerda un minuto, así que las solicitudes simultáneas no reutilizan el refresh gastado (lo que revocaría la familia). |
| `CsrfProtection` | ídem | Una solicitud con la cookie que cambia algo (todo método salvo GET, HEAD, OPTIONS y TRACE) exige `X-CSRF: 1`; si no, `400 ValidationFailed` (07 §2, SEC-044). Vale siempre que viaje la cookie, haya o no una cabecera `Authorization`; la app móvil (Bearer, sin cookie) nunca la necesita. |
| `GET /api/v1/bff/login` | `Jornada.Api/Session` | El desafío OIDC. Solo sigue un `returnUrl` local, sin ningún carácter de control (el navegador quita TAB, CR y LF, y `/\t/evil.test` se volvería `//evil.test`), con las mismas reglas de `Url.IsLocalUrl`. `tenantHint` pide ese tenant (`tenant_hint`) y `reauthenticate=true` pide `max_age=0` (05 §8.3). |
| `POST /api/v1/bff/logout` | ídem | Revoca el refresh token (y su familia) y termina la cookie siempre, aunque Jornada.Identity no responda. La respuesta dice si la revocación se confirmó (`refreshRevoked`) y da la URL de cierre de sesión del proveedor; si la revocación no se confirma, queda un aviso en el log (sin datos personales, evento 4202). |
| `GET /api/v1/bff/session` | ídem | La misma forma que `/me/session`, solo con la cookie (política `web-session`). Una solicitud que además trae `Authorization` se rechaza (`403`), para que el tenant salga del mismo principal que recibe el endpoint. |
| `POST /api/v1/bff/switch-tenant` | ídem | Otro tenant de la persona (si no es una membresía activa, `404`): revoca el refresh actual y responde el `loginUrl` del inicio de sesión nuevo con `tenantHint`. |
| `ContractExtensions` | `Jornada.Api/OpenApi` | `x-rf`, `x-sec` y `x-roles` en cada operación (07 §7, nota A-10), con los roles de la fila API-Session de 07 §2.3 (sin KSK). |

### Configuración

| Clave | Host | Qué es |
|---|---|---|
| `Identity:Bff:ClientSecret` | Api | Secreto del cliente `jornada-bff` (Key Vault). Obligatorio fuera de Development; en Development, sin él, no se ofrece el inicio de sesión web (`/bff/login` responde `404`). |

En Jornada.Identity, el cliente `jornada-bff` registra como URI de redirección `{origen de la API}/api/v1/bff/signin-oidc` y como URI de cierre de sesión `{origen de la API}/api/v1/bff/signout-callback` (`Identity:Clients:Bff`).

### Decisiones

- **Rutas bajo `/api/v1/bff`**: 07 §3 dice "Rutas relativas a `/api/v1` salvo indicación", y la fila de `/bff/*` no indica otra cosa (la de salud sí: "fuera de `/api/v1`").
- **El manejador OIDC de Microsoft** (MIT), no el cliente de OpenIddict: su integración System.Net.Http arrastra Polly (05 §3.4 regla 4).
- **Los tokens viven cifrados en la cookie** (Data Protection, en trozos si hace falta) y solo los usa el BFF: para revalidar la sesión y para revocarla al salir. La SPA nunca ve un token.
- **`SUPUESTO:` el cierre de sesión no lleva `id_token_hint`**, para que el token no llegue a la SPA. Jornada.Identity pide confirmar (parte 2c).
- **`SUPUESTO:` una instancia de la API, o afinidad de la sesión a su instancia** (ARR affinity). Dos instancias que refresquen la misma sesión al mismo tiempo reutilizarían el refresh, lo que revoca la familia: la sesión termina (falla cerrado) y la persona vuelve a entrar.
- **Una sesión que no se puede confirmar termina con `401`, nunca con un `500`** (falla cerrado), también si Jornada.Identity no responde: tiempo agotado del backchannel, sin metadatos, inalcanzable o una respuesta que no es JSON. El `401` es lo que lleva a la SPA a iniciar sesión de nuevo (07 §8, *mutator* web).
- **`x-sec` por operación**: `/bff/login` SEC-023/024/044; `/bff/logout` y `/bff/switch-tenant` SEC-026/044; `/bff/session` SEC-024/026/044; `/me/session` SEC-024/026; `/me/tenants` SEC-026. `x-rf` vacío: no implementan RF.

Incluye el MINOR de la revisión de Eduard0corona/ChecadorDigital#68: las extensiones `x-rf`, `x-sec` y `x-roles` en cada operación.

## 10. E2E web y cierre del bloque (parte 3c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `@jornada/e2e` | `tests/e2e` | Playwright + `@axe-core/playwright` (11 §2). El navegador pasa por el BFF hasta Jornada.Identity y vuelve: contraseña, alta de la app autenticadora con el código TOTP que mostraría el teléfono (RFC 6238, calculado en la prueba), los diez códigos de recuperación, la sesión con `amr` `pwd`/`otp`/`mfa` y la cookie `__Host-jornada` estricta; luego un cambio sin `X-CSRF` (`400`), el cierre de sesión con la revocación confirmada (`refreshRevoked`), la confirmación de Identity y un segundo inicio con el código de la app. axe corre en cada página de identidad: inicio de sesión, alta, códigos, cierre y segundo paso (TST-111). Cómo correrlas en local: [`tests/e2e/README.md`](../../tests/e2e/README.md). |
| `Jornada.E2E.Seed` | `tests/Jornada.E2E.Seed` | Borra y crea la cuenta de la prueba con el `UserManager` de Identity (mismo *hash* y validaciones que el proveedor), con contraseña, una membresía activa y sin segundo factor. Solo corre en Development y nunca se despliega: los *hosts* siguen sin endpoints de prueba. |
| Job `e2e` | `.github/workflows/ci-frontend.yml` | SQL Server 2022 (la misma actualización acumulada que las pruebas de integración), migraciones con el cliente BFF registrado, siembra, los dos *hosts* con su perfil `https` y el certificado de desarrollo, Chromium y las pruebas. La contraseña de `sa`, el secreto del cliente y la contraseña de la cuenta se generan en cada corrida y se enmascaran en el log. |
| `TransportSecurityExtensions` | `Jornada.ServiceDefaults` | SEC-031 en los dos *hosts* que atienden navegadores: HSTS de un año con `includeSubDomains` y `preload`, solo fuera de Development. También lo llevan los errores: el manejador de excepciones borra las cabeceras antes de escribir un 500, así que la cabecera se vuelve a poner cuando la respuesta empieza (`Response.OnStarting`). Jornada.Identity ya lo tenía; Jornada.Api no. |

### Decisiones

- **Playwright en Node ahora, en `tests/e2e`** (decisión del dueño). `apps/web` llega con BLK-F0-010; su E2E de inicio de sesión podrá usar este mismo paquete o mudarlo.
- **El código TOTP se calcula en la prueba**, como lo haría la app del teléfono: los *hosts* no tienen ningún endpoint ni atajo de prueba.
- **Solo Chromium y solo el flujo que toca el bloque**, como pide 11 §6 para el PR ("humo de flujos tocados"). El recorrido completo en todos los navegadores es del nocturno contra `staging`, que no existe todavía (BLK-F0-008).
- **`ignoreHTTPSErrors` solo cubre el certificado de desarrollo de `localhost`**: las pruebas nunca apuntan a un *host* real.
- **El job `e2e` no es un check requerido de `main`** hasta que el dueño lo marque así en la protección de la rama (pregunta abierta del PR).
- **`SUPUESTO:` `includeSubDomains` en el dominio de la API**: todo subdominio de ese dominio atiende solo HTTPS, igual que el de Identity. Es requisito de la lista de *preload*.

Incluye los tres MINOR de la revisión de Eduard0corona/ChecadorDigital#69:

- **`/bff/login` es anónimo en el contrato** (07 §3, "Anónimo"): `x-roles` vacío y sin `security`. La prueba del contrato exige esa forma: una operación sin `security` no declara roles, y una con `security` declara al menos uno. Así, la suite de TST-050 no esperará un `401` ni un `403` que el endpoint nunca da.
- **Las 64 franjas de candados de `BffTokens` se usan todas**: el índice sale del primer byte del *hash* y no de un carácter hexadecimal, que solo alcanzaba 16. Un refresh lento ya no detiene a 1/16 de todas las sesiones.
- **La prueba de la cookie exige `Path=/` exacto**: `path=/api` también contenía `path=/`.

## 11. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 06 §1, §1.1, §3.2, §4.2; SEC-004 | `IdentitySchemaTests` (4), `IdentityModelTests` (2) |
| 05 §8.2 (Code + PKCE, sin *implicit* ni *password*) | `The_discovery_document_offers_only_the_code_flow_with_pkce_s256_and_refresh_tokens`, `An_authorization_request_without_pkce_or_with_plain_pkce_is_refused`, `A_code_is_not_exchanged_without_its_verifier_nor_twice`, `The_bff_must_authenticate_with_its_secret`, `The_mobile_app_is_a_public_client_with_pkce_and_refresh_tokens` |
| SEC-026 (access 15 min; rotación; reutilización revoca la familia y alerta; revocación por usuario) | `A_session_and_its_code_with_the_verifier_get_a_15_minute_access_token_…`, `SEC_026_a_refresh_token_rotates_and_its_reuse_revokes_the_whole_family_…`, `SEC_026_a_new_password_or_second_factor_stops_every_refresh_token_issued_before`, `The_pruning_keeps_a_redeemed_refresh_token_while_it_could_be_replayed_…` |
| 05 §8.1, TST-053 (parte servidor: un solo `tenant_id`) | `TST_053_a_member_of_two_tenants_chooses_one_…`, `A_tenant_hint_outside_the_active_memberships_is_refused_instead_of_replaced`, `A_person_without_an_active_membership_or_with_a_disabled_account_gets_no_code`, `A_refresh_token_stops_working_once_the_membership_is_revoked_or_the_account_disabled` |
| 05 §8.3 (`prompt=login`, `max_age`, `auth_time`, `amr`) | `Prompt_login_and_max_age_ask_for_a_fresh_sign_in_and_come_back_without_them`, `Without_a_session_the_authorization_endpoint_sends_the_person_to_sign_in_…`, `The_periodic_check_of_the_security_stamp_keeps_the_time_and_methods_of_the_sign_in` |
| Sesión del proveedor (*security stamp*) | `A_changed_security_stamp_closes_the_session_within_the_check_interval` |
| 05 §8.1 (certificados desde Key Vault; origen público obligatorio fuera de Development) | `OidcCredentialsTests` (4) |
| Registro de clientes | `OidcClientRegistrationTests` (4), `The_end_session_endpoint_closes_the_session_after_a_confirmation_and_returns_to_the_registered_uri_only` |
| UX-130, SEC-023, SEC-024 (segundo factor), SEC-027, TST-053 (selección) | `SessionPagesTests` (15) |
| SEC-024 (obligatoria; CA: enrolar antes de acceder), códigos de recuperación, sin redirección abierta en el segundo paso | `MfaEnrollmentTests` (8) |
| UX-130 (recuperación), SEC-023, SEC-026, SEC-027; cierre de sesión desde un enlace | `PasswordRecoveryTests` (5), `A_link_with_an_id_token_hint_closes_the_session_without_asking_only_when_the_hint_names_its_account` |
| UX-130 (código para trabajadores), SEC-023 (OTP), SEC-027 (5 min, ≤ 5 intentos, mensajes genéricos, bloqueo, 429), canal confirmado, celular único en E.164 | `CodeSignInTests` (10), `A_mobile_number_is_stored_in_e164_and_belongs_to_one_account` |
| SEC-024 (passkeys como segundo factor), 05 §8.3 (`amr`), SEC-027 (bloqueo) | `PasskeyTests` (10) |
| 05 §8.1–§8.3 (validación local, `auth_time`/`amr`, reautenticación reciente), TST-053 (tenant solo del token), 07 §3 (`/me/session`, `/me/tenants`) | `ApiSessionTests` (5), `IdentityAuthorityTests` (3) |
| 05 §8.2 (BFF: Code + PKCE, cookie, 30 min / 12 h), SEC-026 (revalidación y revocación al salir), SEC-044 (`X-CSRF`, cookie `__Host-` estricta), TST-053 (cambio de tenant), 07 §7 (extensiones; operación anónima sin roles) | `BffTests` (10), `BffTokensTests` (1), `Every_operation_declares_its_rf_sec_and_roles_and_the_session_is_not_for_the_kiosk` |
| 10 §BLK-F0-006 ("E2E Playwright de inicio de sesión web con MFA"), SEC-024, SEC-026, SEC-044, TST-111 (axe en las páginas de identidad) | `tests/e2e/specs/web-sign-in.spec.ts`, `tests/e2e/specs/totp.spec.ts` (vectores del RFC 6238) |
| SEC-031 (HSTS con *preload* en los *hosts*) | `SEC_031_Outside_development_every_https_answer_carries_hsts_with_preload_errors_included`, `SEC_031_In_development_there_is_no_hsts_…` (API); `SEC_031_Outside_development_the_pages_and_the_protocol_endpoints_carry_hsts_with_preload`, `SEC_031_In_development_there_is_no_hsts_…` (Identity) |

Las pruebas del servidor corren el *host* real contra SQL Server 2022 conectado con un *login* que solo tiene `jornada_identity_role`: lo que hace el *host* cabe en los permisos de 05 §4.4.

SEC-023, SEC-024, SEC-026, SEC-027 y SEC-031 quedan en `tools/gates/implemented-sec.txt` con la parte 3c. De SEC-031, el bloque cubre lo que está en el *host* (HSTS, cookies `Secure`); TLS ≥ 1.2, solo HTTPS y `Encrypt=True` de SQL son configuración de la plataforma (BLK-F0-008).

**Mutaciones (1b), todas detectadas:** margen de reutilización por defecto; PKCE `plain` admitido; refresh sin revisar la membresía; `tenant_hint` sustituido por la única membresía; sin el manejador de la alerta; `tenant_id` solo en el token de identidad; `max_age` ignorado; cuenta deshabilitada autorizada; *security stamp* con el intervalo por defecto; sin pasar `auth_time`/`amr` al principal regenerado; `auth_time`/`amr` solo en el token de identidad; refresh sin revisar el *security stamp*; el *stamp* en el access token. Equivalente: quitar `RequireProofKeyForCodeExchange()` del servidor, porque cada cliente también exige PKCE por su requisito `ft:pkce`.

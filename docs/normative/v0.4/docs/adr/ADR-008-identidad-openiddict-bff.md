# ADR-008 — Identidad propia con ASP.NET Core Identity + OpenIddict; web con BFF; móvil con refresh ligado al dispositivo

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: derivado — D12 (residencia) vía D16 del coordinador · `mechanism`: **propuesto** (OpenIddict + BFF) · `approvedScope`: Ninguno del dueño todavía (D16 es del coordinador) · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- D16 establece un proveedor de identidad propio en Mexico Central, porque Entra External ID no garantiza residencia en México. El SSO empresarial llega en Fase 2.
- Hay tres clases de cliente: web (jefes, RH, admin y portal del trabajador), móvil (trabajadores, muchos sin correo) y kiosco (identidad de dispositivo).
- Requisitos: MFA obligatoria para roles con datos de terceros (SEC-024); tokens cortos con rotación y detección de reutilización (SEC-026); cookies `Secure`/`HttpOnly`/`SameSite` y CSRF (SEC-044); activación sin correo (RF-ADM-006/008).

## Decisión

1. **`Jornada.Identity`**: ASP.NET Core Identity (`JornadaUser`) y **OpenIddict 7.x** con almacenes EF Core en el esquema `identity`, más Razor Pages en es-MX para login, MFA, recuperación, activación y selección de tenant.
2. **Modelo de usuarios:** `User` global y `TenantMembership(UserId, TenantId, EmployeeId?)`. El token lleva **un** `tenant_id`; para cambiar de tenant se emite un token nuevo.
3. **Web: BFF same-origin.** `Jornada.Api` es un cliente confidencial OIDC (Code + PKCE) y emite la cookie `__Host-jornada` (`HttpOnly`, `Secure`, `SameSite=Strict`, inactividad de 30 min, máximo absoluto de 12 h). La SPA nunca ve tokens. Las llamadas mutadoras exigen la cabecera `X-CSRF: 1`. Un esquema de política elige `Bearer` o `Cookie`.
4. **Móvil:** Code + PKCE en el navegador del sistema (`expo-auth-session`), con App Links o Universal Links. El access token dura 15 min. El **refresh token queda ligado al dispositivo**: cada refresh exige `device_assertion`, un JWT firmado con la llave del dispositivo (ADR-005) y validado en un *handler* de OpenIddict. Hay rotación, y si un refresh se reutiliza se revoca la autorización completa.
5. **Kiosco:** `client_credentials` con `private_key_jwt` (ADR-006).
6. **MFA:** TOTP o **passkeys**, con soporte nativo en Identity de .NET 10. Las operaciones sensibles (exportar, ver selfies o coordenadas, cambiar geocercas o reglas) exigen reautenticación de 10 min como máximo, usando `auth_time`, `amr` y `max_age=0`.
7. **Activación:** código impreso o QR, correo o SMS. Después viene el OTP (si hay teléfono) y la elección de método (OTP, contraseña con verificación contra filtradas, o passkey). Luego se aceptan el aviso de privacidad, el convenio y los consentimientos, y se vincula el dispositivo. **El dispositivo pasa a ser el factor:** no se usa SMS en cada login. Los trabajadores que solo marcan en kiosco no tienen `User`.
8. **Firma de tokens:** certificado X.509 en Key Vault (exportable y rotado cada 90 días). No se firma remotamente en Key Vault cada token, por los límites de transacciones (~330 refresh/s en el año 3). Los access tokens son JWT sin cifrar y se validan localmente.
9. **Autorización:** roles base, matriz de permisos estática y versionada, alcance organizacional en la aplicación y roles cargados por request con `HybridCache` de 60 s, sin incrustarlos en el token. Las pruebas se generan desde la matriz y el OpenAPI.
10. **Fase 2:** federación OIDC/SAML por tenant en `Jornada.Identity` y API pública con `client_credentials` por tenant.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Microsoft Entra External ID | Los datos de identidad quedan en la geografía Norteamérica o mundial, no en México (08 §4.7). Viola D12 y D16 |
| Duende IdentityServer | Licencia comercial; OpenIddict (Apache-2.0) cubre lo necesario |
| Keycloak autohospedado | Otra plataforma (Java) que operar y endurecer; se aleja del stack .NET del dueño |
| SPA con tokens en el navegador (sin BFF) | Expone los tokens a XSS; incumple la intención de SEC-044 |
| Login nativo con *password grant* | Desaconsejado (OAuth 2.0 Security BCP / OAuth 2.1) |
| SMS OTP en cada login | Costo y exposición de datos fuera de México; el dispositivo vinculado es un mejor factor |

## Consecuencias

- **Positivas:** residencia en México; un solo stack; estándares OAuth/OIDC (SSO sencillo en Fase 2); los tokens robados del móvil no sirven sin el hardware; los tokens nunca llegan a la web.
- **Negativas:** operamos un IdP, lo que implica superficie de ataque, actualizaciones y pentest (RT-09). Las Razor Pages de login requieren diseño en 09. Recuperar la cuenta de un trabajador sin correo ni teléfono depende de RH, que debe regenerar el código de activación.

## Estado

Propuesto — 13-nov-2026. Implementa D16.

## Trazabilidad

D12, D16; RF-ADM-008, RF-ADM-011, RF-INT-006 (Fase 2), RF-PLT-007; SEC-018, SEC-023, SEC-024, SEC-025, SEC-026, SEC-027, SEC-028, SEC-029, SEC-044; PRV-031; 08 §4.7, P-05; 05 §8.

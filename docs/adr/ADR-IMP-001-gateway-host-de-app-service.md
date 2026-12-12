# ADR-IMP-001 · Application Gateway llama a App Service con su host, y las apps leen el nombre público de X-Original-Host

## Contexto

- En staging y prod, Application Gateway WAF_v2 es la única entrada de internet. Recibe `app.`, `id.` y `verify.` del dominio y llama a los private endpoints de `Jornada.Api` y `Jornada.Identity` (05 §18.3, ADR-009). El dominio es `SUPUESTO: jornada.mx`.
- App Service solo responde a un nombre que conoce: su host `app-jornada-{api|id}-{env}.azurewebsites.net`, o un dominio propio enlazado a la app con su certificado.
- Microsoft recomienda conservar el nombre original entre el proxy y la app. Hacerlo exige dos cosas por cada nombre público:
  - un dominio propio en App Service, verificado con un registro `asuid` en el DNS del dueño;
  - el certificado del dominio enlazado a la app. App Service lo importa desde Key Vault con su propio principal, y el Key Vault no tiene acceso público (SEC-038).
- Nada de eso existe todavía: el dominio es un supuesto y el despliegue espera la suscripción.

## Decisión

1. **Application Gateway llama a cada app con el host de App Service** (`pickHostNameFromBackendAddress`), por HTTPS y con el certificado de App Service. La sonda `/alive` usa el mismo host.
2. **Las apps leen el nombre público de `X-Original-Host`**, que Application Gateway agrega cuando cambia el host. Leen la IP del cliente de `X-Forwarded-For` y el esquema de `X-Forwarded-Proto`. La cadena tiene **dos saltos**, y la confianza sigue a cada uno (SEC-020):
   - **el *front-end* de App Service**, el único camino al contenedor. Termina TLS, reenvía la solicitud y agrega a `X-Forwarded-For` la IP que se le conectó. La app ve como `RemoteIpAddress` una IP interna de la plataforma, que no sirve para decidir nada;
   - **Application Gateway**: la entrada que agregó el *front-end* (la última de `X-Forwarded-For`) **debe ser de `snet-agw`**. Solo así se sabe que la solicitud entró por el gateway. Entonces la entrada anterior, la que agregó el gateway, es la IP del cliente, y lo que haya antes lo pudo escribir el cliente y se descarta.
   - Si la última entrada no es de `snet-agw` (otro recurso de la VNet que llama al private endpoint), las cabeceras se ignoran: esa entrada es la IP de la solicitud, y no se aplican ni `X-Original-Host` ni `X-Forwarded-Proto`.
   - `ForwardedHeadersOptions` con `KnownNetworks = snet-agw` y `ForwardLimit = 1` no basta, porque la app nunca ve una IP de `snet-agw` como `RemoteIpAddress`. Vaciar `KnownNetworks`, como hace `ASPNETCORE_FORWARDEDHEADERS_ENABLED` en App Service, aceptaría un `X-Forwarded-For` falso. La lectura se implementa con un componente propio y probado: una entrada falsa del cliente se descarta, y una solicitud que no viene del gateway no aplica las cabeceras.
   - El formato exacto que llega (orden de las entradas y puertos) se comprueba en el primer despliegue de staging, antes de activar la restricción por IP.
   - Además, `AllowedHosts` se limita a los nombres públicos del entorno.
3. **El emisor de OpenIddict se fija en la configuración** (`https://id.{dominio}/`), sin deducirlo de la solicitud.
4. Las cookies del BFF no llevan `Domain`, así que el navegador las guarda para el nombre público que ve. El cambio de host del backend no las afecta.

La configuración de las apps (punto 2 y 3) llega con cd-backend (BLK-F0-009); este ADR fija el contrato que la infraestructura de BLK-F0-008 parte 8b-2 ya cumple.

## Implementación (BLK-F1-007 parte 7a)

- El punto 2 lo cumple `ForwardedRequestMiddleware` (`Jornada.ServiceDefaults`), el primero del *pipeline* de `Jornada.Api` y `Jornada.Identity`. Lo configura la sección `ClientAddress`: `FrontEnd = AppService` y `GatewayNetworks` con el prefijo de `snet-agw`, que el Bicep da a las apps cuando hay gateway. Sin configuración, Kestrel atiende directo y no se cree ninguna cabecera.
- Cuando los saltos no dicen quién llamó, el cliente queda desconocido; la IP interna de la plataforma nunca lo representa.
- **El esquema no se lee de `X-Forwarded-Proto`.** Detrás de App Service siempre es `https`: el *front-end* solo deja pasar HTTPS (`httpsOnly`) y el gateway solo enruta sus *listeners* HTTPS. Así ninguna cabecera decide el esquema.
- `X-Original-Host` se acepta solo como un nombre DNS y solo cuando el salto anterior es del gateway.
- Después de leerlas, el middleware quita las cabeceras de los proxies de la solicitud.
- Siguen pendientes la comprobación del formato en staging y `AllowedHosts`.

## Alternativas consideradas

| Alternativa | Por qué no (por ahora) |
|---|---|
| Conservar el nombre original, con dominios propios en App Service | Es lo que Microsoft recomienda, y la ruta si aparece algo que las cabeceras no resuelvan. Hoy exige DNS y certificados por app antes del primer despliegue, y que App Service importe certificados de un Key Vault sin acceso público |
| HTTP entre Application Gateway y la app | Quita el TLS dentro de la VNet, y App Service con `httpsOnly` redirige |
| `X-Forwarded-Host` con una regla de reescritura | Application Gateway ya manda `X-Original-Host`; una regla más no agrega nada |

## Consecuencias

- **Positivas:**
  - la infraestructura no depende del DNS ni de los certificados de las apps: solo Application Gateway lleva el certificado público, desde Key Vault;
  - el patrón de cabeceras reenviadas es el estándar de ASP.NET Core.
- **Negativas:**
  - si una app arma una URL absoluta con el host sin pasar por el middleware de cabeceras reenviadas, sale con el host de App Service. Lo cubren la prueba de humo de cd-backend y las pruebas E2E contra staging;
  - la confianza en las cabeceras depende de reconocer el salto del gateway detrás del *front-end* de App Service: una lectura mal hecha aceptaría una IP falsa (SEC-020) o rechazaría todas las legítimas (los marcajes web con restricción por IP caerían en `IpNotAllowed`). Por eso el componente tiene pruebas y el formato se comprueba en staging (revisión de Eduard0corona/ChecadorDigital#87).

## Estado

Propuesto, 2026-12-02 (BLK-F0-008 parte 8b-2). Se revisa con el primer despliegue de staging.

## Trazabilidad

BLK-F0-008, BLK-F0-009; ADR-008 (OpenIddict y BFF), ADR-009 (App Service y Application Gateway); 05 §18.3; SEC-020, SEC-038.

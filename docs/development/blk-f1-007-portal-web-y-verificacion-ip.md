# BLK-F1-007 — Portal web del trabajador y verificación web+IP

> **Estado (5-dic-2026):** en curso. La parte 7a es este PR.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-006. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-006.
>
> El bloque (10 BLK-F1-007) es la primera rebanada vertical real: un trabajador de oficina o remoto marca desde el navegador, con verificación por red. Se entrega en partes, cada una en su PR:
>
> 1. **7a** (este PR; §1): quién llama. Un componente propio lee la IP del cliente, el esquema y el nombre público solo a través de los saltos del *front-end* de App Service y de Application Gateway (ADR-IMP-001, SEC-020). Se usa en `Jornada.Api` y `Jornada.Identity`, y el Bicep le da a las apps la subred `snet-agw`.
> 2. **7b**: los rangos permitidos, en dos PR:
>    - **7b-1**: `org.AllowedIpRange` con `GET`/`POST /allowed-ip-ranges` y `POST /{id}/deactivate`, por tenant y por centro de trabajo.
>    - **7b-2**: la sección "Red de la oficina" de UX-092 en la web, con "Probar mi IP actual".
> 3. **7c**: `WebIpEvaluator` y la red del marcaje. Incluye la consulta de los rangos del trabajador en su día, `time.PunchNetwork` (IP y *user-agent*, 1 año), `AllowedIpRangeId` e `IpCommitment` en `Punch`, y `ipCheck` e `ipCommitment` en la entrada `PunchRecorded`. Cubre RF-MAR-016 CA1, RF-VER-009 CA1 y CA2, y las dos primeras partes de TST-064. También mide el p95 informativo de `POST /punches` con Testcontainers que 10 BLK-F1-006 pide (MINOR de #165).
> 4. **7d**: los anonimizadores. Una base local de ASN de nube y VPN, con su carga mensual por job y sin llamadas externas al marcar, y el detector síncrono `AnonymizerIp` (TST-064, tercera parte; F12). Su fuente y su licencia son la `PREGUNTA ABIERTA` Q1.
> 5. **7e**: el portal del trabajador en `/mi` (UX-010 y UX-012 en `[WT]`; RF-MAR-016 CA2), la prueba E2E "registrar entrada y salida web" con axe, y el registro en los gates.

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **La IP sale de un componente propio, no de `ForwardedHeadersOptions`.** 05 §7.6 y el plan dicen `ForwardedHeadersOptions` con `KnownNetworks`. ADR-IMP-001, más específico y posterior, explica por qué no basta detrás del *front-end* de App Service: la app nunca ve una IP de `snet-agw` como `RemoteIpAddress`. La parte 7a sigue al ADR (§1).
- **Una verificación fallida nunca bloquea** (D18, RN-144, RF-VER-011). Una IP fuera de los rangos da `Fail` en el método `WebIp` y el marcaje queda "en revisión" con `LocationNotVerified` (RN-143). Un anonimizador agrega la señal `AnonymizerIp` (`Medium`). La fila "No se registró (solo con política Bloquear)" de UX-012 no aplica: esa política no existe (D18, C-02).
- **La IP en claro vive solo en `time.PunchNetwork`** (05 §7.6, 06 ENT-PunchNetwork, R-IP de 1 año). El marcaje y la cadena llevan su compromiso con sal; ningún log, evento, respuesta ni telemetría la repite (SEC-047, 05 §16, TST-076).
- **La geolocalización del navegador no entra en este bloque.** El plan la pone "detrás de bandera (se activa con BLK-F1-010)", pero no hay infraestructura de banderas (`plat.FeatureFlag`, 05 §18.5) ni evaluador de geocerca. Llega completa con BLK-F1-010.

## 1. Quién llama (parte 7a)

ADR-IMP-001 punto 2: en staging y prod la solicitud pasa por dos saltos antes de llegar al contenedor. Application Gateway agrega a `X-Forwarded-For` la IP del cliente. Después, el *front-end* de App Service agrega la IP que se le conectó, que es la del gateway. La app ve como conexión una IP interna de la plataforma, que no sirve para decidir nada.

| Qué | Dónde | Cómo |
|---|---|---|
| La política | `ClientAddressPolicy` (`Jornada.ServiceDefaults`), sección `ClientAddress` | `FrontEnd` (`None` o `AppService`) y `GatewayNetworks` (CIDR de `snet-agw`). Sin configuración es `None`: Kestrel atiende directo (desarrollo y pruebas) y no se cree ninguna cabecera. Un valor inválido detiene el arranque del host. Tampoco arranca una red con bits después de su prefijo (`10.40.0.5/24`), que `IPNetwork.TryParse` aceptaría en silencio como `10.40.0.0/24`, ni un gateway sin `AppService`. |
| La lectura | `ForwardedRequest.Resolve` | Se lee desde la derecha de `X-Forwarded-For`, el único extremo que el cliente no puede escribir. La última entrada es la que agregó el *front-end*. Si es de `snet-agw`, la anterior es la del cliente y el nombre público es `X-Original-Host`; lo que haya antes lo escribió el cliente y se descarta. Si no es de `snet-agw` (no hay gateway, como en dev, u otro recurso de la VNet), la última entrada es el cliente y no se cree ninguna otra cabecera. Si los saltos no dicen quién llamó (falta la cabecera, la entrada no es una IP, o falta la entrada antes del gateway), el cliente es desconocido (`null`); la IP interna nunca lo representa. Acepta entradas con y sin puerto, IPv4 e IPv6, y una IPv4 mapeada en IPv6 se trata como IPv4. |
| El middleware | `ForwardedRequestMiddleware`, `UseJornadaForwardedRequest` | Va primero en `Jornada.Api` y en `Jornada.Identity`, antes de HSTS, los límites por IP, la auditoría y, en 7c, el marcaje. Hace tres cosas: pone al cliente como `RemoteIpAddress`, pone el esquema `https` detrás de App Service y pone el nombre público como host. Después quita las cabeceras de los proxies (`X-Forwarded-*`, `X-Original-Host`, `Forwarded`, `X-Client-IP`, `X-Client-Port`, `X-Real-IP`), en los dos modos, para que nada posterior las crea. |
| La infraestructura | `infra/modules/network.bicep`, `appservice.bicep`, `main.bicep` | Las tres apps reciben `ClientAddress__FrontEnd=AppService`. Cuando hay gateway (staging y prod) reciben también `ClientAddress__GatewayNetworks__0` con el prefijo de `snet-agw`, que `network.bicep` publica como salida. Dev no tiene gateway: la última entrada es el cliente. |
| Quien ya la leía | `HttpAuditActorAccessor`, el límite de intentos de inicio de sesión de Identity | Siguen leyendo `RemoteIpAddress`, que ahora es el cliente: la auditoría guarda su IP y su compromiso, y el límite de SEC-027 cuenta por cliente. |

### Decisiones y `SUPUESTO:` (parte 7a)

- `SUPUESTO:` **El esquema es `https` detrás de App Service, sin leer `X-Forwarded-Proto`.** ADR-IMP-001 dice que las apps leen el esquema de esa cabecera. Pero el *front-end* solo deja pasar HTTPS (`httpsOnly`), y el gateway solo enruta sus *listeners* HTTPS: los HTTP redirigen (`gateway.bicep`). Así ninguna cabecera decide el esquema. El ADR se actualiza con una sección de implementación.
- `SUPUESTO:` **El nombre público solo se acepta como nombre DNS**, con un solo valor de `X-Original-Host`. Cualquier otra cosa conserva el host de la solicitud. Limitar `AllowedHosts` a los nombres públicos de cada entorno (ADR-IMP-001) llega con la configuración de despliegue de cd-backend, cuando exista el dominio.
- **El formato exacto que llega se comprueba en staging** (ADR-IMP-001): el orden de las entradas y los puertos. El componente ya acepta los dos casos de puerto, y sus pruebas cubren los casos del ADR. Hasta comprobarlo, la restricción por IP de un tenant no se activa en staging.
- **No se registra SEC-020 en el gate todavía.** Su escenario completo es el marcaje web (el método da `Fail(IpNotAllowed)` y el marcaje queda "en revisión"), que llega con 7c junto con TST-064.

### Trazabilidad (parte 7a)

| Requisito | Código | Prueba |
|---|---|---|
| SEC-020 (IP solo de proxies confiables), ADR-IMP-001 | `ForwardedRequest.Resolve`, `ClientAddressPolicy` | `Jornada.ServiceDefaults.Tests/ForwardedRequestTests` (unitarias): la entrada antes del gateway, la entrada falsa del cliente que se descarta, varias cabeceras, IPv6 y puertos, la solicitud que no vino por el gateway, la ausencia de gateway, los saltos que no dicen quién llamó, el nombre público, el modo directo y la configuración inválida. |
| SEC-020 en el host real | `UseJornadaForwardedRequest` en `Program` | `Jornada.Api.Tests/ForwardedRequestTests`: con el host como en staging (`BehindGatewayApiFactory`), el cliente, `https`, el nombre público, las cabeceras quitadas y HSTS después del middleware. Sin gateway, la última entrada. Sin entrada válida, ningún cliente. En desarrollo, ninguna cabecera se cree. |

## Preguntas abiertas

- **Q1 (7d): de dónde sale la base local de ASN y con qué licencia.** 05 §7.6 dice "base local de ASN de nube/VPN (actualización mensual, sin llamadas externas)", pero 05 no tiene el job ni la fuente, y ningún documento fija su licencia. Opciones:
  - **A (por defecto):** la tabla pública `ip2asn` de iptoasn.com (dominio público, PDDL), descargada cada mes por un job del Worker a una tabla global en `plat`, más una lista curada en el repositorio de los ASN de nube y VPN.
  - **B:** GeoLite2 ASN de MaxMind. Exige cuenta, llave de licencia y atribución CC BY-SA.
  - **C:** sin detección de anonimizadores en el MVP. F12 queda sin la señal.

## Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §7.6: cambiar "`ForwardedHeadersOptions` confiando solo en la subred de Application Gateway (`KnownNetworks`)" por la lectura de dos saltos de ADR-IMP-001. El plan (10 BLK-F1-007) dice lo mismo.
- 08 SEC-047: agregar la IP a lo que se enmascara, como ya dicen 05 §16 y TST-076.
- 09 UX-012: quitar la fila "No se registró (solo con política Bloquear)", que contradice D18 y C-02.

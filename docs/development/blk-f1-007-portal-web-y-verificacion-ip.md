# BLK-F1-007 — Portal web del trabajador y verificación web+IP

> **Estado (5-dic-2026):** completo. Las partes 7a (#166), 7b-1 (#167), 7b-2 (#168), 7c-1 (#169), 7c-2 (#170), 7d (#171) y 7e-1 (#172) están fusionadas; la 7e-2 es este PR y cierra el bloque.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-006. Los bloques de F1 se integran en serie, en el orden de 10 §3: este se fusiona después de BLK-F1-006.
>
> El bloque (10 BLK-F1-007) es la primera rebanada vertical real: un trabajador de oficina o remoto marca desde el navegador, con verificación por red. Se entrega en partes, cada una en su PR:
>
> 1. **7a** (#166; §1): quién llama. Un componente propio lee la IP del cliente, el esquema y el nombre público solo a través de los saltos del *front-end* de App Service y de Application Gateway (ADR-IMP-001, SEC-020). Se usa en `Jornada.Api` y `Jornada.Identity`, y el Bicep le da a las apps la subred `snet-agw`.
> 2. **7b**: los rangos permitidos, en dos PR:
>    - **7b-1** (#167; §2): `org.AllowedIpRange` con `GET`/`POST /allowed-ip-ranges` y `POST /{id}/deactivate`, por tenant y por centro de trabajo.
>    - **7b-2** (#168; §3): la sección "Red de la oficina" de UX-092 en la web.
> 3. **7c**: el marcaje con la red, en dos PR:
>    - **7c-1** (#169; §4): `WebIpEvaluator` y la red del marcaje. Incluye la consulta de los rangos del trabajador en su día, `time.PunchNetwork` (IP y *user-agent*, 1 año), `AllowedIpRangeId` e `IpCommitment` en `Punch`, y `ipCheck` e `ipCommitment` en la entrada `PunchRecorded`. Cubre RF-MAR-016 CA1, RF-VER-009 CA1 y CA2, y las dos primeras partes de TST-064.
>    - **7c-2** (#170; §5): "Probar mi IP actual" en la "Red de la oficina" (la IP que ve el servidor y los rangos que la contienen), y el p95 informativo de `POST /punches` con Testcontainers que 10 BLK-F1-006 pide (MINOR de #165).
> 4. **7d** (#171; §6): los anonimizadores. Una base local de ASN de nube y VPN, con su carga mensual por job y sin llamadas externas al marcar, y el detector síncrono `AnonymizerIp` (TST-064, tercera parte; F12). Usa la opción A de la `PREGUNTA ABIERTA` Q1.
> 5. **7e**: el portal y el cierre, en dos PR:
>    - **7e-1** (#172; §7): el portal del trabajador en `/mi` (UX-010 y UX-012 en `[WT]`; RF-MAR-016 CA2): la ruta y el menú, el aviso del día, la web sin modo offline, el comprobante y el último registro.
>    - **7e-2** (este PR; §8): la regla que exige QR o foto en la web, con los métodos por tipo de marcaje en `/me/punch-context`; la prueba E2E "registrar entrada y salida web" en `/mi` con axe; el registro de RF-MAR-016, RF-VER-009 y SEC-020 en los gates con una prueba por criterio, y el cierre del bloque.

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
| SEC-020 (IP solo de proxies confiables), ADR-IMP-001 | `ForwardedRequest.Resolve`, `ClientAddressPolicy` | `Jornada.ServiceDefaults.Tests/ForwardedRequestTests` (unitarias): la entrada antes del gateway, la entrada falsa del cliente que se descarta, varias cabeceras, IPv6 y puertos, la solicitud que no vino por el gateway, la ausencia de gateway, los saltos que no dicen quién llamó, el nombre público, el modo directo y la configuración inválida. Desde 7b-1 (MINOR de #166), también el middleware detrás del *front-end*: con la dirección interna de App Service (`169.254.129.3`) y sin una entrada del cliente, la conexión queda sin cliente. `TestServer` no da ninguna dirección a la conexión, así que solo aquí se ve. |
| SEC-020 en el host real | `UseJornadaForwardedRequest` en `Program` | `Jornada.Api.Tests/ForwardedRequestTests`: con el host como en staging (`BehindGatewayApiFactory`), el cliente, `https`, el nombre público, las cabeceras quitadas y HSTS después del middleware. Sin gateway, la última entrada. Sin entrada válida, ningún cliente. En desarrollo, ninguna cabecera se cree. |
| SEC-020 y SEC-027 en `Jornada.Identity` (MINOR de #166, llegó en 7b-1) | `UseJornadaForwardedRequest` antes del límite de intentos y de OpenIddict | `SessionPagesTests.SEC_027_behind_the_gateway_…` (integración): con la configuración de staging, dos clientes detrás del mismo gateway tienen cuentas separadas en el límite de 20 intentos por IP. El documento de descubrimiento responde a una solicitud HTTP del contenedor porque ya es HTTPS, y su emisor es el nombre público. |

## 2. Los rangos permitidos (parte 7b-1)

05 §7.6: "`AllowedIpRange` (CIDR IPv4/IPv6) por tenant y centro". 07 tiene una sola fila para el recurso: `GET`/`POST` y `POST /{id}/deactivate` en `/allowed-ip-ranges`, "CIDR por tenant o centro", "ADM (reauth)", K / E, RF-VER-009. Esta parte guarda los rangos; el marcaje los usa desde 7c.

| Qué | Dónde | Cómo |
|---|---|---|
| El rango | `IpRange` (`Domain/Network`) | Lee un CIDR escrito exactamente, IPv4 o IPv6, y da su texto canónico (IPv6 comprimido y en minúsculas), su familia y su primera y última dirección (06 `RangeStart`/`RangeEnd`). Rechaza, con el motivo en español: una dirección sin prefijo; una IPv4 que no son cuatro números (`10.1/16`, que .NET leería como `10.0.0.1`); bits después del prefijo (`201.150.10.45/24`, que `IPNetwork.TryParse` aceptaría en silencio como `201.150.10.0/24`); una IPv4 mapeada en IPv6; una zona de enlace (`%eth0`); y prefijos más cortos que /8 en IPv4 o /16 en IPv6. |
| La tabla | `org.AllowedIpRange`, migración `AllowedIpRanges` | Las columnas de 06 ENT-AllowedIpRange con el bloque `[C]` y su índice `(TenantId, ScopeType, ScopeId, Status)`. Clase `Mutable` en `table-classes.json`, con RLS por introspección como toda tabla con `TenantId`. Los CHECK mantienen cada fila como una red: el nivel con o sin centro, la familia 4 o 6, las dos direcciones de 4 o 16 bytes y en orden, el periodo `[ValidFrom, ValidTo)` (06 §1.4) y el estado. Sin llave foránea al centro, como los valores de política, porque el nivel dice qué nombra `ScopeId`. |
| Los endpoints | `AllowedIpRangeEndpoints` (API-Admin-Organization) | `GET /allowed-ip-ranges` por descripción, con cursor y los filtros `status`, `scopeType` y `scopeId`; un `scopeId` que no es un centro del tenant es 404 (07 §1.3, §2.2), nunca una página vacía. `POST` con `Idempotency-Key` y autenticación reciente: 201 con `ETag`. `POST /{id}/deactivate` con `If-Match` y autenticación reciente; un rango ya inactivo responde igual, sin escribir nada. |
| El permiso | `AllowedIpRange.Manage` en `PermissionMatrix` (versión 4) | Solo el administrador (A), como `Employer.Manage`. |
| Las reglas | `AllowedIpRangeRules`, `CreateAllowedIpRangeHandler` | Un centro debe existir en la organización (404, también si es de otro tenant) y estar activo (409 `ReferenceInactive`). La misma red activa en el mismo nivel con un periodo que se cruza da 409 `DuplicateAllowedIpRange`, sin repetir datos de la otra fila. |
| La bitácora | `OrganizationAudit.AllowedIpRange` | `AllowedIpRangeCreated` y `AllowedIpRangeDeactivated` con el nivel, el centro, la red, la descripción, el periodo y el estado. Las dos direcciones repiten la red en bytes y quedan fuera. Una red de la empresa no es un dato personal. |
| El contrato | `openapi/v1.json`, `packages/api-client` | Regenerados. TST-050 tiene los *fixtures* de las tres operaciones. |

### Decisiones y `SUPUESTO:` (parte 7b-1)

- `SUPUESTO:` **Los rangos se leen con `Organization.View`**, como los centros a los que pertenecen: RH, el administrador, el auditor y soporte. Ningún documento dice quién los lee: 07 dice solo "ADM (reauth)", la matriz de 07 §2.3 da lectura del grupo a RH, AUD y SUP, y UX-092 da lectura al administrador de dispositivos. Un rango no guarda nada personal, y RH necesita saber por qué un marcaje quedó en revisión. La lectura del administrador de dispositivos llega con UX-093 si la pide.
- `SUPUESTO:` **Un permiso nuevo para escribirlos, `AllowedIpRange.Manage`**, porque `Organization.Manage` también es de RH y 07 dice "ADM". Sigue el precedente de `Employer.Manage` (07 §2.3: "la matriz fina (permiso por endpoint) vive en `PermissionMatrix`").
- `SUPUESTO:` **De /8 en IPv4 y de /16 en IPv6.** Ningún documento fija un mínimo. Un rango más amplio abarca casi todo Internet y vaciaría la verificación.
- `SUPUESTO:` **`DuplicateAllowedIpRange` (409)** para la misma red activa en el mismo nivel y en un periodo que se cruza. 07 no tiene código para el caso; sigue a `DuplicateWorkSiteCode`. Las redes que se traslapan sin ser la misma sí se permiten: un marcaje coincide con cualquiera. La comprobación no toma bloqueo: dos rangos iguales escritos al mismo instante solo repiten una red.
- **El rango no se edita.** 07 no tiene `PUT`: para cambiarlo se agrega uno nuevo y se desactiva el anterior. Así el rango con el que coincidió un marcaje conserva su texto (06 `Punch.AllowedIpRangeId`).
- **El periodo es de días**, `[ValidFrom, ValidTo)` como toda vigencia de negocio (06 §1.4). `validFrom` es obligatorio, como en los valores de política. En qué zona se compara el día del marcaje lo decide 7c, que es quien lo usa.
- **`Location` apunta a `/allowed-ip-ranges/{id}`**, que no tiene `GET` en 07, igual que los registros patronales. El `ETag` del rango viene en la respuesta y en cada elemento de la lista, que es lo que pide la desactivación.
- **La consulta del marcaje pasa a 7c**, que es quien la usa. Así esta parte no deja código sin consumidor.

### Trazabilidad (parte 7b-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-009 (los rangos), 05 §7.6 | `IpRange` | `Jornada.Modules.Organization.Tests/Network/IpRangeTests` (unitarias): el texto canónico con su primera y última dirección en IPv4 e IPv6, y cada forma rechazada con su motivo. |
| RF-VER-009, 07 `/allowed-ip-ranges` | `AllowedIpRangeEndpoints`, `CreateAllowedIpRangeHandler`, `DeactivateAllowedIpRangeHandler`, `ListAllowedIpRangesHandler` | `AllowedIpRangeEndpointsTests.RF_VER_009_an_administrator_adds_…` (integración): un rango de centro y uno de toda la organización, las direcciones de la fila, la lectura de RH y su 403 al escribir, la lista por descripción con filtros y cursor, el duplicado, la desactivación con `If-Match` y su repetición, y la bitácora. `RF_VER_009_a_range_is_refused_…`: los errores por campo, el centro de otro tenant o inexistente (404), el inactivo (409) y los CHECK de la tabla. |
| SEC-003 | RLS de `org.AllowedIpRange` | `AllowedIpRangeEndpointsTests.SEC_003_…`: el rango de otro tenant no se lista ni se desactiva (404). TST-050: las tres operaciones en las suites de roles y de aislamiento. |
| SEC-024 (reautenticación) | `RequireRecentAuthentication` | `AllowedIpRangeEndpointsTests.SEC_024_…`: once minutos después, crear y desactivar dan 401 `ReauthenticationRequired`; leer no. |
| La matriz | `PermissionMatrix` | `PermissionMatrixTranscriptionTests`: `AllowedIpRange.Manage` solo del administrador. |

## 3. La red de la oficina en la web (parte 7b-2)

UX-092 ("Centros, geocercas e IP") tiene la pestaña **Red de la oficina**: "rangos CIDR IPv4/IPv6 con descripción". El plan pone esa sección en este bloque ("CRUD de `AllowedIpRange` por tenant y centro (sección IP de UX-092)"). El resto de UX-092 (datos del centro, zonas y kioscos) es de BLK-F1-008 y BLK-F1-010.

| Qué | Dónde | Cómo |
|---|---|---|
| La lista | `OfficeNetworkPage` (`/configuracion/red`) | Las redes activas por descripción, con la red, dónde cuenta (toda la organización o el nombre del centro), el primer y el último día y el estado. "Mostrar también las redes desactivadas" quita el filtro `status=Active`. Lee página por página con "Cargar más", como los horarios. |
| El alta | `NewAllowedIpRangePage` (`/configuracion/red/nueva`) | La red en CIDR, la descripción, dónde cuenta (un `select` con los centros activos cuando es un centro), el primer día y el último día opcional (la API guarda el día siguiente, 06 §1.4). Con `Idempotency-Key`. El formulario solo pide algo con prefijo: la forma exacta la decide la API (7b-1), y su motivo aparece en el campo. |
| La desactivación | `OfficeNetworkPage`, panel `Deactivate` | "Desactivar" en una red activa abre una confirmación en la misma página, que toma el foco y dice qué pasa: ningún marcaje coincide desde ese momento y los que ya coincidieron la conservan. Se envía con el `ETag` que trajo la lista (`If-Match`). Un 412 o un 404 vuelven a leer la lista y lo dicen. |
| La reautenticación | `ReauthNotice` | Sin una autenticación reciente, el alta y la desactivación piden confirmar la identidad antes de capturar (05 §8.3), y vuelven a la misma página. Un 401 de la API lo vuelve a pedir y dice que no se guardó nada. |
| El menú | `menu.ts`, `App.tsx` | "Red de la oficina" con `AllowedIpRange.Manage`. Las dos rutas piden ese permiso (`RequirePermission`), aunque la API es la barrera. |
| Los textos | `@jornada/i18n` (`page.network.*`, `nav.officeNetwork`) | Los motivos propios del formulario: la misma red ya activa en ese lugar (`DuplicateAllowedIpRange`), y el centro inactivo (`ReferenceInactive`) o que ya no existe (404). |

### Decisiones y `SUPUESTO:` (parte 7b-2)

- `SUPUESTO:` **La sección tiene su entrada en el menú (`/configuracion/red`) y cubre toda la organización y cada centro.** UX-092 la pone como pestaña de un centro, pero la web todavía no tiene la página del centro (BLK-F1-008), y UX-092 no tiene lugar para las redes de toda la organización (`ScopeType = Tenant`), que 05 §7.6 y 07 sí tienen. Cuando llegue la página del centro, su pestaña puede mostrar esta lista filtrada por `scopeId`. Así ya se hizo con los horarios y las políticas.
- `SUPUESTO:` **La entrada pide `AllowedIpRange.Manage`, del administrador.** UX-092 es del administrador del tenant, y 09 §3.5 deja al auditor sin Configuración. RH, el auditor y soporte leen las redes en la API (`Organization.View`, 7b-1) aunque no tengan esta pantalla. El "DeviceAdmin: lectura" de UX-092 llega con UX-093.
- **"Probar mi IP actual" pasa a 7c.** Decir si la IP coincide con una red es el trabajo de `WebIpEvaluator`, que llega en 7c. Además, 07 no tiene ruta para eso, así que 7c la propone como `SUPUESTO:`.
- **La desactivación se confirma en la misma página, no en una página aparte.** 07 no tiene `GET /allowed-ip-ranges/{id}`, así que una página aparte no tendría de dónde leer la red ni su `ETag` al recargar. La lista ya los trae.
- **Sin advertencia de alcance en el alta.** RF-VER-009 no la pide: una red de toda la organización es una decisión del administrador. La API ya rechaza las redes más amplias que /8 o /16.
- **axe en `/configuracion/red`** queda para la primera E2E con una cuenta de administrador (§8). Las partes web anteriores (UX-095 y UX-096) tampoco tienen E2E propia todavía.

### Trazabilidad (parte 7b-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-009, UX-092 (la lista) | `OfficeNetworkPage` | `OfficeNetwork.test.tsx`: `RF_VER_009_lists_the_active_networks_…` (la red, el lugar con el nombre del centro, los días y el estado), las desactivadas a pedido y sin acción, y la lista vacía. |
| RF-VER-009, UX-092 (el alta) | `NewAllowedIpRangePage` | `RF_VER_009_adds_a_network_of_a_work_site_…` (el cuerpo con el día siguiente al último y la `Idempotency-Key`, solo los centros activos, y el mensaje en la lista), la red de toda la organización sin fin, lo que se comprueba antes de enviar, `RF_VER_009_shows_the_reason_of_the_API_…` y los tres motivos propios. |
| RF-VER-009 (la desactivación), 07 §1.6 | `Deactivate` | `RF_VER_009_deactivates_a_network_with_its_version_…` (`If-Match`, el foco y la lista sin la red), el 412 que vuelve a leer la lista. |
| SEC-024, 05 §8.3 (reautenticación) | `ReauthNotice` | Sin una autenticación reciente, el alta y la desactivación la piden antes de capturar y vuelven a la página. Un 401 la vuelve a pedir. |
| 09 §3.5 (menú por permiso) | `menu.ts`, `RequirePermission` | La entrada solo para quien tiene `AllowedIpRange.Manage`. Para RH, la lista y el formulario dicen "Sin acceso". |

## 4. El método WebIp y la red del marcaje (parte 7c-1)

05 §7.6: "IP del cliente desde `X-Forwarded-For` [...]; `AllowedIpRange` (CIDR IPv4/IPv6) por tenant y centro; [...] `time.PunchNetwork` guarda IP + user-agent (retención 1 año); el `Punch` guarda `ipCommitment` y `AllowedIpRangeId`". RF-VER-009: CA1, un marcaje web desde un rango permitido pasa; CA2, desde otra red queda en revisión. RF-MAR-016 CA1: el marcaje web guarda la IP y el *user-agent*.

| Qué | Dónde | Cómo |
|---|---|---|
| La consulta de los rangos | `IOrganizationQueries.FindAllowedIpRangeAsync`, `AllowedIpRangeMatch` | Los rangos activos del tenant y del centro del marcaje, vigentes el día del marcaje en la zona de su centro (`PunchContext.Date`), de la misma familia que la dirección y que la contienen. Si varios la contienen, gana el del centro sobre el del tenant (el nivel más específico, como en RN-220), después el más estrecho y después el id menor, para que el mismo marcaje nombre siempre el mismo rango. |
| El método | `WebIpEvaluator` | Con dirección, `Pass` con su rango o `Fail(IpNotAllowed)`. Sin dirección (los saltos no dijeron quién llamó, §1), `Indeterminate`. Solo corre cuando la regla del día pide `WebIp`. `Fail` e `Indeterminate` dejan el marcaje "en revisión" con `LocationNotVerified` (RN-143); nunca se rechaza (D18). |
| La red | `time.PunchNetwork`, `PunchNetworks` | Una fila por marcaje web con dirección, pida o no la regla `WebIp` (RF-MAR-016 CA1): la IP en claro (4 o 16 bytes), su sal de 32 bytes, el *user-agent* hasta 256 caracteres (vacío si el navegador no lo manda), `IsAnonymizer` (falso hasta 7d) y `RetainUntilUtc` a un año (R-IP). Clase `Suppressible` (06 §5.1): la app solo inserta y solo `jornada_retention_role` borra. Los intentos no guardan red: 06 la define 1:1 con el marcaje. |
| El marcaje | `Punch.AllowedIpRangeId`, `Punch.IpCommitment` | El rango que coincidió y `HMAC-SHA256(sal, UTF-8(IP))` (05 §5.3, ADR-004). Sus CHECK solo los admiten en un marcaje canónico, como `CommentCommitment`. |
| La cadena | `PunchLedger.PunchRecordedBody` | `ipCheck` es `{result, rangeId}` cuando la regla pidió `WebIp` y `null` cuando no. `ipCommitment` es el compromiso en base64url sin relleno. El cuerpo no se construye si el rango del marcaje no es el de su `ipCheck`. Ni la entrada, ni la respuesta, ni los eventos llevan la IP. |
| El esquema | migración `PunchNetworkAndIpCheck`, `db/security/table-classes.json` | Solo *expand*: dos columnas nulas en `time.Punch` y la tabla nueva con RLS, su FK al marcaje y su clase. |

### Decisiones y `SUPUESTO:` (parte 7c-1)

- `SUPUESTO:` **Los valores de `ipCheck.result` son `Pass`, `IpNotAllowed` e `Indeterminate`.** 06 §5.3 nombra el campo pero no sus valores; son el resultado de RN-142 con su código de falla. `MethodResultsJson` y la respuesta siguen con `Pass`/`Fail`/`Indeterminate`, porque `MethodResult` de 07 no tiene `IpNotAllowed`.
- `SUPUESTO:` **El mensaje del compromiso es el texto canónico de la IP**: IPv4 en decimal con puntos, IPv6 comprimida y en minúsculas, sin zona, y una IPv4 mapeada en IPv6 como su IPv4. 05 §5.3 da la forma del mensaje solo para la ubicación.
- `SUPUESTO:` **El día de la vigencia del rango es el del marcaje en la zona de su centro**, el mismo `PunchContext.Date` con el que Organización resuelve el resto del contexto. Así un marcaje a las 23:30 en Tijuana usa los rangos de ese día en Tijuana.
- **R-IP por defecto.** `RetainUntilUtc` se llena con un año desde la recepción (06 §8). El job de retención leerá el periodo vigente de `compl.RetentionPolicy` cuando llegue con su bloque.
- **Sin dirección no hay red.** Si los saltos no dijeron quién llamó, el marcaje no guarda `PunchNetwork` ni `IpCommitment`, y `WebIp` da `Indeterminate`.
- **SEC-020 entra al gate con 7e-2 (§8)**, con RF-MAR-016 y RF-VER-009. Sus pruebas, y las de TST-064, ya corren aquí.

### Trazabilidad (parte 7c-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-009 (el rango que coincide), 05 §7.6 | `AllowedIpRangeMatch` | `Jornada.Modules.Organization.Tests/Network/AllowedIpRangeMatchTests` (unitarias): el centro antes que el tenant aunque sea más amplio, el más estrecho y el id menor, los extremos del rango, la IPv4 mapeada, la otra familia y el prefijo de cada rango. |
| RF-VER-009 CA1 y CA2 (el método) | `WebIpEvaluator`, `IpCheck` | `Jornada.Modules.TimeTracking.Tests/PunchNetworkTests` (unitarias): `Pass` con el rango, `Fail` sin él, `Indeterminate` sin dirección (y sin consulta), y el resultado del método por cada valor. |
| RF-MAR-016 CA1 (la red), 05 §5.3 | `PunchNetworks`, `PunchNetwork` | `PunchNetworkTests`: la fila con su sal nueva y su retención de un año, el compromiso contra vectores calculados aparte, el texto canónico de cada forma de IP y el *user-agent* cortado sin partir un carácter. |
| 06 §5.3 (`ipCheck`, `ipCommitment`) | `PunchLedger.PunchRecordedBody` | `PunchLedgerTests.RF_VER_009_the_body_of_a_web_punch_…` (unitarias): los tres valores de `ipCheck`, el compromiso en base64url y la regla sin `WebIp`. `A_punch_whose_range_is_not_…`: el cuerpo se niega si el rango no es el de su verificación. |
| TST-064 partes 1 y 2, SEC-020, RF-VER-009 CA1 y CA2 | `RecordPunchHandler` con `WebIpEvaluator` detrás del gateway | `StructureEndpointsWebIpTests.RF_VER_009_CA1_a_web_punch_from_the_office_network_…` (integración; el prefijo `CA1` llega en 7e-2): el navegador que escribe la IP de la oficina antes de la suya queda "en revisión" con `IpNotAllowed` en la cadena; desde la oficina el marcaje es válido, nombra el rango del centro y no el del tenant, guarda la IP y el *user-agent* con su compromiso, la cadena verifica y no lleva la IP, y ninguna respuesta ni evento la lleva. |
| 06 ENT-Punch, ENT-PunchNetwork | migración, `TimeTrackingDbContext` | `PunchSchemaTests`: los CHECK de las dos columnas nuevas. `TenantIsolationTests`: `time.PunchNetwork` bajo RLS para leer y escribir. |
| MINOR de #167 (06 ENT-AllowedIpRange) | migración `AllowedIpRanges` | `AllowedIpRangeEndpointsTests.RF_VER_009_a_range_is_refused_…`: los seis CHECK de `org.AllowedIpRange`, cada uno con una fila que solo rompe ese; ahora también el periodo vacío (`ValidTo = ValidFrom`), un estado y un nivel que no existen. |
| Los dos MINOR de #168 (UX-092, la desactivación) | `OfficeNetworkPage` (`Deactivate`) | `OfficeNetwork.test.tsx`: un 404 dice que la red ya no existe, quita el botón y vuelve a leer la lista; un 401 vuelve a pedir la identidad sin ofrecer otra vez el botón; un 403 dice "No puedes desactivar redes" con su propia llave (`page.network.deactivate.forbidden`), no la del alta. |

## 5. Probar mi IP actual y el p95 (parte 7c-2)

09 UX-092: la sección "Red de la oficina" tiene "Probar mi IP actual", que muestra la IP con la que el servidor ve al administrador y si está en algún rango. 10 BLK-F1-006 pide además el p95 de `POST /punches` "en micro-benchmark con Testcontainers (informativo)" (RNF-004), que quedó para este bloque (MINOR de #165).

| Qué | Dónde | Cómo |
|---|---|---|
| La consulta | `GET /allowed-ip-ranges/current-address`, `CurrentAddressHandler` | Toma la dirección que dejó `ForwardedRequestMiddleware` (§1), la misma que tendría un marcaje web desde esa conexión. Responde `{address, matches}`: el texto canónico de la IP y los rangos activos del tenant de su familia que la contienen, en el orden del marcaje (`AllowedIpRangeMatch.Holding`: centro antes que tenant, el más estrecho y el id menor), así que el primero es el que nombraría un marcaje de un trabajador de ese centro, si ese día cuenta. Sin dirección, `{address: null, matches: []}`. Pide `Organization.View`, como la lista, y responde `Cache-Control: no-store`. |
| El orden | `AllowedIpRangeMatch.Holding` | `Best` es ahora el primero de `Holding`, así que la consulta y el marcaje ordenan con el mismo código. |
| La web | `OfficeNetworkPage`, `CurrentAddress`, `Probed` | Un botón "Probar mi IP actual" que pregunta solo al presionarlo (`enabled: false`, sin caché ni reintentos) y vuelve a preguntar cada vez. La respuesta llega a una región `aria-live="polite"`: la IP, los rangos con su red, su nivel (o el nombre del centro) y su periodo, o que no está en ninguna red activa y un marcaje desde ahí quedaría "En revisión". Si el servidor no supo la dirección, lo dice. Un error muestra su código de soporte. Al desactivar una red, o si la desactivación la encuentra cambiada o borrada, el resultado se borra hasta el siguiente clic (parte 7d, MINOR de #170). |
| El p95 | `PunchLatencyTests` | 5 marcajes de calentamiento y 50 medidos de un trabajador, detrás del gateway y con *user-agent*, contra SQL Server en un contenedor: toda la ruta de 05 §7.1 con la red de 7c-1. Escribe p50, p95 y el máximo en la salida de la prueba y solo afirma que cada marcaje respondió 201. |

### Decisiones y `SUPUESTO:` (parte 7c-2)

- `SUPUESTO:` **La ruta es `GET /allowed-ip-ranges/current-address`.** 07 no tiene una operación para "Probar mi IP actual". Queda bajo el recurso de los rangos, con `Organization.View`, porque solo dice la red de quien pregunta y los rangos que ya puede listar.
- `SUPUESTO:` **La respuesta no filtra por el día.** La vigencia de un rango se compara con el día del marcaje en la zona de su centro (§4), y la consulta no tiene centro. Por eso responde todos los rangos activos que contienen la IP, con su periodo, y la web lo muestra ("del 01/01/2027 al 31/12/2027").
- `SUPUESTO:` **La respuesta no filtra por el centro.** La consulta no sabe en qué centro marcaría quien pregunta, así que lee los rangos de todos los centros y los de la organización. El primero es el que nombraría un marcaje de un trabajador de ese centro, si ese día cuenta. Un trabajador de otro centro solo coincide con los rangos de su centro y los de la organización. La web muestra el centro de cada rango, y su texto lo dice (parte 7d, MINOR de #170).
- **`no-store`.** La respuesta es la IP de quien pregunta. Ningún intermediario la guarda.
- **Pregunta solo al presionar.** Abrir la sección no manda la IP de nadie a ninguna parte, y cada clic vuelve a medir.
- `SUPUESTO:` **El p95 es informativo**, como dice 10. CI no es la máquina de producción, así que la prueba no falla por tiempo. El presupuesto de RNF-004 lo vigila su alerta en producción (05 §11).

### Trazabilidad (parte 7c-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-009 (el orden del marcaje) | `AllowedIpRangeMatch.Holding` | `AllowedIpRangeMatchTests.RF_VER_009_the_ranges_that_hold_an_address_come_in_the_order_of_the_match_…` (unitaria): el centro, después el más estrecho y después el tenant, y ninguno para una dirección fuera. |
| UX-092 ("Probar mi IP actual"), RF-VER-009, SEC-020, SEC-003 | `CurrentAddressHandler`, `AllowedIpRanges_CurrentAddress` | `AllowedIpRangeEndpointsTests.RF_VER_009_the_current_address_is_the_one_a_web_punch_from_here_would_have_…` (integración, TST-064): sin *front-end* la dirección es nula; detrás del gateway es la del cliente y no la que escribió el navegador, con los rangos que la contienen en orden y `no-store`; IPv6 en su texto canónico; un rango de otro tenant que la contiene no aparece; un rango desactivado nunca coincide.<br>TST-050: la operación en las suites de roles y de aislamiento. |
| UX-092 (la web) | `OfficeNetworkPage` | `OfficeNetwork.test.tsx`, "Probar mi IP actual": nada se pide antes del clic; los rangos en orden con el nombre del centro y su periodo; ninguna red; sin dirección; el error con su código de soporte y una segunda pregunta. |
| RNF-004 (p95, informativo; MINOR de #165) | ruta de `POST /punches` | `PunchLatencyTests.RNF_004_the_p95_of_an_online_web_punch_is_measured_with_Testcontainers` (integración). |
| 06 ENT-PunchNetwork, TST-046 (MINOR de #169) | migración `PunchNetworkAndIpCheck`, `table-classes.json` | `PunchSchemaTests.SEC_005_the_network_of_a_punch_is_one_per_punch_…` (integración): `CK_PunchNetwork_IpAddress` (6 bytes y vacía), `CK_PunchNetwork_Retention`, `FK_PunchNetwork_Punch` y `UQ_PunchNetwork_PunchId`, cada uno con una fila que solo rompe ese; la app inserta y recibe 229 al actualizar o borrar, y el rol de retención borra (R-IP). |

## 6. Los anonimizadores (parte 7d)

05 §7.6: "base local de ASN de nube/VPN (actualización mensual, sin llamadas externas)". RF-VER-009 CA2: una IP fuera del rango deja el marcaje en revisión, y "si la IP es de un anonimizador se agrega la señal". F12: la VPN corporativa no se trata como anonimizador si la organización la puso en sus rangos.

| Qué | Dónde | Cómo |
|---|---|---|
| La base | `plat.AnonymizerNetwork`, migración `AddAnonymizerNetwork` | Global, sin `TenantId`: los rangos son de la red pública, no de un cliente. Cada fila es un rango (`Family` 4 o 6, `RangeStart` y `RangeEnd` de 4 o 16 bytes, `Asn`), con PK `(Family, RangeStart)`. Sus CHECK piden la familia, la longitud de cada dirección según la familia, el orden y un ASN de 32 bits. |
| La lista | `AnonymizerAsns` | Los ASN de las nubes públicas, del *hosting* donde los servicios de VPN rentan sus salidas, de los servicios de VPN más conocidos y de los relevos de Cloudflare WARP e iCloud Private Relay. Ninguno es una red de acceso de México (`AnonymizerAsnsTests`). Cambiarla es cambiar código y pasa por revisión. |
| El archivo | `Ip2AsnFile` | Lee `ip2asn-combined.tsv` de iptoasn.com línea por línea. Salta las líneas cuyo ASN no está en la lista sin leer sus direcciones, y de las que sí están pide un rango exacto de una familia y en orden. Una línea de más de 1024 caracteres o sin sus campos rechaza el archivo, con su número de línea y sin repetir su contenido. Después ordena los rangos y une los que se traslapan (con el ASN del primero) y los contiguos del mismo ASN, así que en una familia nunca se traslapan. |
| El job | `AnonymizerNetworksJob`, `AnonymizerNetworksSchedule` | Corre en el Worker el día 3 de cada mes a las 03:43 (America/Mexico_City), en la cola `maintenance`. Al arrancar, si la tabla está vacía, corre en ese momento. Solo habla con `https://iptoasn.com/` y no sigue redirecciones. Limita la descarga a 32 MB (por su `Content-Length` o, sin él, por lo que va leyendo) y su descompresión a 256 MB, y exige UTF-8 válido. Los dos límites, como los mínimos, son configurables para las pruebas. Un archivo con menos de 100 000 líneas o de 1000 rangos de la lista se rechaza. Si todo pasa, reemplaza las filas en una transacción (`DELETE` y `SqlBulkCopy` con `CHECK_CONSTRAINTS`). Un archivo rechazado deja la base como estaba, escribe el log 4332 (`Error`) y suma `anonymizer.networks.updates{status=rejected}`, que es la alerta. Una falla de red o de SQL es una excepción, y Hangfire reintenta. |
| La consulta del marcaje | `IAnonymizerNetworks` (`Platform.Contracts`), `SqlAnonymizerNetworks`, `AnonymizerNetworksReader` | Una búsqueda por la llave: el último rango de la familia que empieza en o antes de la dirección, y si termina en o después de ella. Una IPv4 mapeada en IPv6 se busca como IPv4. Corre en la conexión del comando, así que el marcaje nunca espera a Internet. |
| La señal | `SyncDetectors.AnonymizerIp`, `RecordPunchHandler` | `PunchNetwork.IsAnonymizer` guarda si la dirección está en la base, pida o no la regla `WebIp`. La señal `AnonymizerIp` (`Medium`, 30 puntos) solo se agrega cuando la regla pidió `WebIp` y la dirección dio `IpNotAllowed`. |
| Los permisos | `db/security/060_platform.sql` | `jornada_app_role` solo lee (`SELECT`). `jornada_worker_role` agrega `DELETE` e `INSERT` para el job. Nadie tiene `UPDATE` ni `ALTER`. |

### Decisiones y `SUPUESTO:` (parte 7d)

- **La fuente es la opción A de Q1:** `ip2asn-combined.tsv.gz` de iptoasn.com, de dominio público (PDDL), sin cuenta, llave ni atribución. Si el dueño elige B o C, cambian el job y la lista, no la tabla ni la señal.
- `SUPUESTO:` **La lista curada de ASN.** Ningún documento la fija. Se limita a nubes, *hosting*, VPN y relevos conocidos, y excluye las redes de acceso de México, porque de ahí se conectan los trabajadores.
- `SUPUESTO:` **La señal solo acompaña a `IpNotAllowed`.** RF-VER-009 CA2 la pone en una IP fuera del rango. Una dirección dentro de un rango es una red que la organización eligió, incluida su VPN corporativa (F12), y una regla sin `WebIp` no restringe la red. `IsAnonymizer` sí se guarda siempre, para que RH vea la red completa.
- `SUPUESTO:` **La primera carga es inmediata.** Con la tabla vacía (el primer despliegue), el job corre al arrancar el Worker y no espera hasta el día 3. Si SQL no responde al arrancar, el Worker arranca igual, escribe el log 4333 y el siguiente arranque registra el job otra vez.
- `SUPUESTO:` **Los mínimos de 100 000 líneas y 1000 rangos.** El archivo completo tiene más de 400 000 líneas y da decenas de miles de rangos de la lista. Un archivo cortado o vacío queda por debajo, y la base no se vacía por un error de la fuente.
- **Un archivo rechazado no se reintenta.** No es una falla transitoria: lo revisa una persona con la alerta. Una falla de red sí se reintenta.
- **El reemplazo es completo.** Un rango que deja de anunciar un ASN de la lista sale de la base el mes siguiente.

### Trazabilidad (parte 7d)

| Requisito | Código | Prueba |
|---|---|---|
| 05 §7.6 (el archivo), F12 | `Ip2AsnFile`, `BoundedReadStream` | `Jornada.Modules.Platform.Tests/Anonymizers/Ip2AsnFileTests` (unitarias): la unión de los rangos que se traslapan (con el ASN del primero) y de los contiguos del mismo ASN, el orden, el desbordamiento al final de la familia, el fin de línea CR y la falta del último salto, cada línea mal formada con su motivo, las líneas fuera de la lista que no se leen, la línea demasiado larga y el límite del flujo. |
| F12 (la lista) | `AnonymizerAsns` | `AnonymizerAsnsTests` (unitarias): cada ASN una vez, y ninguna red de acceso de México. |
| 05 §7.6 (el job), F12 | `AnonymizerNetworksJob`, `AnonymizerNetworksSchedule`, `AnonymizerNetworksReader`, `060_platform.sql` | `AnonymizerNetworksTests` (integración): el reemplazo de un mes por el siguiente, con sus búsquedas y la métrica; cada archivo que no es lo que debe ser (pocas líneas, pocos rangos, formato, no gzip, no UTF-8, demasiado grande) deja la base igual, con el log 4332 y la métrica `rejected`; una redirección y un 404 son excepciones; la app no puede escribir la tabla y el worker sí; los seis CHECK; el registro corre el job solo con la tabla vacía; el cliente no sigue redirecciones ni descomprime; sin SQL, el log 4333. |
| TST-064 parte 3, RF-VER-009 CA2, F12 | `SyncDetectors.AnonymizerIp`, `RecordPunchHandler` | `PunchNetworkTests.RF_VER_009_an_anonymizer_is_a_signal_only_behind_an_address_that_failed_WebIp` (unitaria): los siete casos de la señal.<br>`StructureEndpointsWebIpTests.RF_VER_009_CA2_a_web_punch_through_a_VPN_outside_the_ranges_…` (integración; el prefijo `CA2` llega en 7e-2): desde una VPN fuera de los rangos, el marcaje queda en revisión con `IpNotAllowed`, `IsAnonymizer` y la señal `AnonymizerIp` en la cadena, con 30 puntos; desde la VPN corporativa dentro de su rango, el marcaje es válido y sin señal aunque `IsAnonymizer` sea verdadero. |
| UX-092 (MINOR de #170) | `OfficeNetworkPage` (`readNetworksAgain`) | `OfficeNetwork.test.tsx`, "Probar mi IP actual": al desactivar la red que coincide, y cuando la desactivación responde 412, el resultado viejo desaparece sin volver a preguntar. |
| UX-092, RF-VER-009 (MINOR de #170) | §5, `README.md`, `page.network.probe.matches` | La frase del primer rango lleva la condición del centro y del día, y el `SUPUESTO:` del centro queda en §5. |

## 7. El portal del trabajador (parte 7e-1)

09 §3.2: el portal web del trabajador vive en `/mi`, con las pantallas de la app salvo lo indicado: sin modo offline (S-09) y sin QR ni foto. RF-MAR-016 CA2: si la regla no permite la web, no aparece el botón y se indica el canal permitido. UX-012 en `[WT]`: el resultado del marcaje, como un comprobante.

| Qué | Dónde | Cómo |
|---|---|---|
| La ruta y el menú | `menu.ts` (`ownPermission`, `isOnlyWorker`), `App.tsx`, `RequireOwnPermission` | "Mi jornada" (`/mi`) aparece a quien tiene `Punch.Record` para sí. Una sesión que solo es trabajador (sin permisos sobre otros) ve solo "Mi jornada", y la página de inicio la lleva a `/mi`. Quien además gestiona a otros ve "Inicio" y "Mi jornada". Abrir `/mi` sin `Punch.Record` muestra "Sin acceso"; la API rechaza el marcaje de todos modos. |
| La página | `MyDayPage` | El título "Mi jornada", el aviso "Hoy trabajas desde casa." cuando `/me/punch-context` dice un día remoto, y el panel del marcaje (`PunchPanel`), que deja la página de inicio. |
| Sin conexión | `useOnline`, `PunchPanel` | Mientras el navegador sabe que no tiene red (`navigator.onLine` y sus eventos `online` y `offline`), los botones se desactivan con "Sin conexión. Usa la app para registrar sin internet." La web no guarda marcajes para después. Una red que está arriba pero no llega a la API sigue siendo una respuesta perdida, con el mismo cuerpo al reintentar (RN-023). |
| El comprobante | `PunchReceipt` | Después de registrar: el título por tipo ("Entrada registrada", o "Entrada registrada — en revisión"), la hora oficial en la zona de captura con su fecha ("09:00 (estimada)" cuando su estado no es `ServerObserved`, RN-007), el lugar, cada método con su resultado, el estado, el folio y la huella de 8 caracteres. El lugar es la red según el resultado de `WebIp` ("Desde la web, red de la oficina", "fuera de la red de la oficina" o "sin confirmar la red"), o el municipio que da la API. Nunca una coordenada ni una dirección. |
| El último registro | `PunchPanel` | Sin un resultado en pantalla, la línea "Último registro: Entrada 09:00 · Válido · Folio …" y el botón "Ver comprobante" (`aria-expanded`, `aria-controls`), que abre y cierra el comprobante de ese marcaje. Ese marcaje puede venir de la app sin conexión (RF-MAR-004, cualquier canal), así que su hora, en la línea, en el comprobante, en "Trabajando desde" y en la lista del día, dice "(estimada)" cuando lo es (RN-007; `isEstimatedTime`, `TimeWithZone estimated`). Un estado que la web no conoce no se nombra: la línea y el comprobante lo omiten en vez de decir "Válido". |

### Decisiones y `SUPUESTO:` (parte 7e-1)

- `SUPUESTO:` **El saludo, el horario del día, los viajes y las acciones pendientes de UX-010 no están.** Necesitan `GET /me` y los bloques de esas funciones. El aviso solo dice lo que `/me/punch-context` ya sabe: un día remoto.
- `SUPUESTO:` **Los accesos rápidos (retardo, falta, permiso, vacaciones) se ocultan** hasta F2, como UX-010 dice de los que no aplican.
- `SUPUESTO:` **Un trabajador sin permisos sobre otros entra directo a su portal.** 09 §3.2 le da a `[WT]` sus propias rutas; la página de inicio de `[W]` queda para quien gestiona a otros, que llega a su portal desde el menú.
- `SUPUESTO:` **"Sin conexión" es lo que dice el navegador.** `navigator.onLine` solo es falso cuando el navegador sabe que no tiene red; no hay una prueba de red aparte.
- `SUPUESTO:` **`PunchSummary` no trae el canal.** Un marcaje sin `WebIp` no nombra la red, y su lugar es el municipio si la API lo da. El lugar por la zona de un centro ("Dentro de la zona de Tienda Centro") llega con las geocercas (BLK-F1-010).
- **La regla que exige QR o foto.** 09 §3.2 dice que entonces UX-010 muestra "Desde la computadora no puedes registrar. Usa la app o el kiosco." `/me/punch-context` no trae los métodos de la regla, así que esta parte no lo distingue. Llega en la 7e-2 (§8).
- **Riesgo: la profundidad de los tipos de i18next.** Las claves tipadas (unas 690, `as const`) están cerca del límite de TypeScript: con unas 24 claves más aparece TS2589 ("Type instantiation is excessively deep") en el primer ayudante que devuelve una cadena de `t`. Esta parte reutiliza `page.policies.methods.*` y agrega solo las claves que necesita. Propuesta, antes del siguiente bloque con muchas cadenas: `enableSelector: 'optimize'` de i18next, o separar los recursos en *namespaces*.

### Trazabilidad (parte 7e-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-016 CA2, RF-VER-010 CA1 | `PunchPanel` en `MyDayPage` | `MyDay.test.tsx`, `RF_MAR_016_CA2_when_the_rule_of_the_group_does_not_offer_the_web_there_is_no_button_and_it_names_the_channel_allowed`. |
| 09 §3.2 (sin modo offline), RF-MAR-016 `SUPUESTO:` | `useOnline`, `PunchPanel` | `MyDay.test.tsx`: sin red el botón se desactiva con el aviso, y vuelve con la red. |
| UX-012 en `[WT]`, RF-VER-009 CA1 y CA2 | `PunchReceipt` | `MyDay.test.tsx`: el comprobante desde la red de la oficina (lugar, método confirmado, Válido, folio y huella) y desde fuera de ella ("— en revisión", método no confirmado, En revisión). |
| UX-010 (el último registro, el aviso del día) | `PunchPanel`, `MyDayPage` | `MyDay.test.tsx`: la línea del último registro con su comprobante, que abre y cierra con su lugar y sin métodos; el aviso de un día remoto, y ninguno en un día presencial. |
| 09 §3.2 (`/mi`), 09 §3.5 (el menú) | `menu.ts`, `App.tsx`, `HomePage`, `RequireOwnPermission` | `App.test.tsx`: el menú por permisos; un trabajador entra a "Mi jornada" y solo la ve a ella; quien gestiona a otros ve "Inicio" y "Mi jornada"; `/mi` sin `Punch.Record` da "Sin acceso". |
| RN-007 (Presentación), AI-01 §4.5 (BLOCKER de #172) | `isEstimatedTime`, `TimeWithZone` (`estimated`), `PunchPanel`, `PunchReceipt` | `punch.test.ts`: `isEstimatedTime` por estado y bandera, y un estado desconocido nunca se muestra como observado. `compounds.test.tsx`: "07:58 (estimada) · 09:58 hora base". `MyDay.test.tsx`: un último registro de la app sin conexión dice "(estimada)" en su línea, en "Trabajando desde", en la lista del día y en su comprobante. |
| 07 `PunchStatus` (MINOR de #172) | `PunchPanel` (`lastWithoutStatus`) | `MyDay.test.tsx`: un estado desconocido no se llama "Válido"; la línea y el comprobante lo omiten. |
| 05 §7.6 (el job; MINOR de #171) | `AnonymizerNetworksJob` (`MaxDownloadSize`, `MaxTextSize`) | `AnonymizerNetworksTests` (integración): un cuerpo sin `Content-Length` que pasa del límite de descarga y un gzip de ceros que se infla por encima del límite de texto se rechazan con el log 4332 y la métrica `rejected`, y la base queda igual. |
| 06 `plat.AnonymizerNetwork` (MINOR de #171) | §6, cambios a docs propuestos | La unión de rangos dice qué ASN queda: une los que se traslapan (con el ASN del primero) y los contiguos del mismo ASN. |

## 8. QR o foto en la web, la E2E y el cierre (parte 7e-2)

09 §3.2: si la regla exige QR o foto, UX-010 en la web muestra "Desde la computadora no puedes registrar. Usa la app o el kiosco." 07 API-Me: `/me/punch-context` da la "regla de verificación efectiva por tipo". 10 BLK-F1-007, "Terminado cuando": RF-MAR-016 CA1 y CA2, RF-VER-009 CA1 y CA2 y TST-064 pasan, la E2E "registrar entrada y salida web" pasa y axe no da hallazgos serios ni críticos.

| Qué | Dónde | Cómo |
|---|---|---|
| Los métodos por tipo | `MyPunchContext.Methods`, `PunchTypeMethods`, `GetMyPunchContextHandler` | `/me/punch-context` agrega `methods`: para entrada, salida, inicio y fin de comida, los grupos de métodos que pide la regla del día en la modalidad del día (la variante del tipo o, sin ella, la regla por defecto). Cada grupo es una lista de métodos de la que basta uno, y se cumplen todos los grupos (RN-141). Un tipo que no pide nada da una lista vacía. Sin relación laboral vigente, `methods` es `null`, como el resto del día. |
| La regla en la web | `browserCanPass`, `PunchPanel` | Un tipo se ofrece cuando cada grupo tiene un método que el navegador puede intentar: todos salvo `RotatingQr`, `SelfieEvidence` y `FaceVerification`, que solo da la app o el kiosco. Si ningún tipo de la secuencia queda, el panel dice "Desde la computadora no puedes registrar. Usa la app o el kiosco." y no ofrece botones. Un canal que no permite la web sigue teniendo su propio aviso (RF-MAR-016 CA2), y tiene prioridad. |
| La E2E | `tests/e2e/specs/web-sign-in.spec.ts` (paso 8) | El trabajador de la siembra entra a `/` y llega a `/mi`, con el título "Mi jornada" y el aviso "Hoy trabajas desde casa.". Registra la entrada (comprobante "Entrada registrada", Válido y su folio) y la salida (comprobante "Salida registrada", estado "Fuera de jornada" y dos registros en la lista). axe corre en `/mi` después de la salida, y la API devuelve los dos marcajes en orden. |
| Los gates | `tools/gates/implemented-rf.txt`, `implemented-sec.txt` | RF-MAR-016, RF-VER-009 y SEC-020 quedan registrados con BLK-F1-007. Cada criterio de aceptación tiene una prueba con su nombre (`RF_MAR_016_CA1`, `RF_MAR_016_CA2`, `RF_VER_009_CA1`, `RF_VER_009_CA2`), y SEC-020 las de la parte 7a. |

### Decisiones y `SUPUESTO:` (parte 7e-2)

- `SUPUESTO:` **Los métodos por tipo van en `/me/punch-context`, no un booleano "la web puede".** 07 ya dice que el contexto da la regla efectiva por tipo, y la app la necesita igual para saber qué pedir antes de marcar. La forma es la de la regla (grupos de nombres de métodos), así que la web y la app la leen igual que el servidor la evalúa.
- `SUPUESTO:` **Un tipo que la web no puede verificar se oculta sin aviso cuando queda otro.** Por ejemplo, si la regla pide foto al iniciar la comida, el panel ofrece solo "Registrar salida". El aviso de 09 §3.2 sale solo cuando no queda ningún botón, para no decir "no puedes registrar" junto a un botón que sí registra.
- `SUPUESTO:` **La ubicación cuenta como un método que el navegador puede intentar.** 09 §3.2 solo excluye el QR y la foto. La geolocalización del navegador llega con BLK-F1-010; hasta entonces un marcaje web que pide geocerca no lleva ubicación, su método da `Indeterminate` y queda "en revisión" (D18). Nunca se rechaza.
- **Sin el filtro mientras una respuesta se perdió.** El reintento manda el mismo cuerpo (RN-023), así que el botón del tipo pendiente sigue aunque la regla haya cambiado. Tampoco hay filtro sin relación laboral vigente: el intento se guarda (RF-MAR-001 CA3).
- **axe en `/configuracion/red` no entra en esta E2E.** 10 no lo pide para este bloque, y la cuenta de la siembra solo es trabajador (así la E2E prueba que entra directo a `/mi`). Una cuenta de administrador en la siembra llega con la primera E2E de configuración; mientras, UX-092 tiene sus pruebas de componente (`OfficeNetwork.test.tsx`).

### Trazabilidad (parte 7e-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MAR-016 CA1 | `RecordPunchHandler`, `PunchNetworks` | `StructureEndpointsWebIpTests.RF_MAR_016_CA1_with_the_web_allowed_without_restriction_a_punch_from_a_laptop_is_recorded_with_the_channel_Web_…` (integración): con una regla que permite la web y no pide métodos, el marcaje detrás del gateway es válido, tiene canal `Web`, guarda la IP y el *user-agent* con su compromiso, y su entrada en la cadena lleva `ipCheck` nulo. |
| RF-MAR-016 CA2 | `PunchPanel` en `MyDayPage` | `MyDay.test.tsx`, `RF_MAR_016_CA2_…` (de 7e-1). |
| RF-VER-009 CA1 y CA2, TST-064 | `WebIpEvaluator`, `SyncDetectors.AnonymizerIp` | `StructureEndpointsWebIpTests.RF_VER_009_CA1_…` y `RF_VER_009_CA2_…` (integración): las pruebas de 7c-1 y 7d, con el criterio en el nombre. |
| SEC-020 | `ForwardedRequest` | `ForwardedRequestTests` de `Jornada.ServiceDefaults.Tests` y `Jornada.Api.Tests` (de 7a). |
| 07 API-Me ("regla de verificación efectiva por tipo"), RN-141 | `PunchTypeMethods`, `GetMyPunchContextHandler` | `PunchContextTests` (unitaria): la variante de cada tipo o la regla por defecto, en grupos y en el orden de la regla.<br>`StructureEndpointsTests` (integración): en la planta, la foto en los cuatro tipos; en la oficina, ningún método; sin relación laboral, `methods` nulo. |
| 09 §3.2 (QR o foto) | `browserCanPass`, `PunchPanel` | `punch.test.ts`: la tabla de `browserCanPass` por grupos y por tipo.<br>`PunchPanel.test.tsx`: la foto en la entrada da el aviso y ningún botón; "QR o red de la oficina" deja el botón; la foto al iniciar la comida oculta solo ese botón. |
| 10 BLK-F1-007 (E2E y axe), UX-010, UX-012 | `/mi` completo | `web-sign-in.spec.ts` (`@RF-MAR-016`): entrada y salida web en `/mi`, sus comprobantes, la lista, la API y axe sin hallazgos serios ni críticos, con la captura `marcaje-web-salida.png`. |

## Preguntas abiertas

- **Q1 (7d): de dónde sale la base local de ASN y con qué licencia.** 05 §7.6 dice "base local de ASN de nube/VPN (actualización mensual, sin llamadas externas)", pero 05 no tiene el job ni la fuente, y ningún documento fija su licencia. Opciones:
  - **A (por defecto):** la tabla pública `ip2asn` de iptoasn.com (dominio público, PDDL), descargada cada mes por un job del Worker a una tabla global en `plat`, más una lista curada en el repositorio de los ASN de nube y VPN.
  - **B:** GeoLite2 ASN de MaxMind. Exige cuenta, llave de licencia y atribución CC BY-SA.
  - **C:** sin detección de anonimizadores en el MVP. F12 queda sin la señal.

  La parte 7d implementa A (§6). Sigue abierta para el dueño: B o C cambian el job y la lista, no la tabla ni la señal.

## Cambios a docs propuestos (para un PR de documentación del dueño)

- 05 §7.6: cambiar "`ForwardedHeadersOptions` confiando solo en la subred de Application Gateway (`KnownNetworks`)" por la lectura de dos saltos de ADR-IMP-001. El plan (10 BLK-F1-007) dice lo mismo.
- 08 SEC-047: agregar la IP a lo que se enmascara, como ya dicen 05 §16 y TST-076.
- 09 UX-012: quitar la fila "No se registró (solo con política Bloquear)", que contradice D18 y C-02.
- 07 `/allowed-ip-ranges`: decir quién lee los rangos (aquí, `Organization.View`) y agregar `DuplicateAllowedIpRange` (409) al catálogo de errores (7b-1).
- 06 ENT-AllowedIpRange: fijar el prefijo mínimo (/8 en IPv4 y /16 en IPv6) y que `Cidr` se guarda en su texto canónico (7b-1).
- 09 UX-092: decir dónde se capturan las redes de toda la organización y quién lee la sección, y agregar "Probar mi IP actual" a 07 (7b-2): `GET /allowed-ip-ranges/current-address`, con `Organization.View`, `no-store` y los rangos activos sin filtro de día ni de centro (7c-2). Decir que la sección muestra el centro de cada rango y que el primero es el que nombraría un marcaje de un trabajador de ese centro, si ese día cuenta (7d, MINOR de #170).
- 06 §5.3 `PunchRecorded`: fijar los valores de `ipCheck.result` (`Pass`, `IpNotAllowed`, `Indeterminate`) y que `ipCheck` es `null` cuando la regla no pide `WebIp` (7c-1).
- 05 §5.3: fijar el mensaje del compromiso de la IP (su texto canónico) junto al de la ubicación (7c-1).
- 05 §7.6: decir que la vigencia del rango se compara con el día del marcaje en la zona de su centro, y cuál rango nombra el marcaje cuando varios lo contienen (7c-1).
- 05 §7.6: nombrar el job `AnonymizerNetworksJob` (mensual, cola `maintenance`, primera carga inmediata), su fuente (iptoasn.com, PDDL; Q1 A) y la lista curada de ASN (7d).
- 06: agregar la entidad `plat.AnonymizerNetwork` (global, sin `TenantId`), con sus columnas, su PK y sus CHECK, y decir que la carga une los rangos que se traslapan (con el ASN del primero) y los contiguos del mismo ASN (7d, MINOR de #171).
- 08 F12: decir que la señal `AnonymizerIp` solo acompaña a una IP fuera de los rangos, y que `PunchNetwork.IsAnonymizer` se guarda siempre (7d).
- 09 §3.2 y §3.5: decir que una sesión que solo es trabajador entra directo a `/mi`, y que quien también gestiona a otros ve "Inicio" y "Mi jornada" en el menú (7e-1).
- 09 UX-010 `[WT]`: decir que sin red el botón se desactiva con "Sin conexión. Usa la app para registrar sin internet." (S-09), y que la línea "Último registro" abre el comprobante (7e-1).
- 09 UX-012 `[WT]`: fijar el lugar de un marcaje web ("Desde la web, red de la oficina", "fuera de la red de la oficina", "sin confirmar la red") según el resultado de `WebIp` (7e-1).
- 07 API-Me `/me/punch-context`: agregar `methods` al esquema (los cuatro tipos con sus grupos de métodos, `null` sin relación laboral vigente), que es la "regla de verificación efectiva por tipo" que la tabla ya nombra (7e-2).
- 09 §3.2 y UX-010 `[WT]`: decir que la web oculta el botón de un tipo que pide QR o foto, y que el aviso "Desde la computadora no puedes registrar…" sale solo cuando no queda ningún botón (7e-2).

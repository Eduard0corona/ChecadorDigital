# BLK-F0-008 · IaC Bicep y entornos

Plan: [10 §3.1, BLK-F0-008](../normative/v0.4/specs/10-plan-de-implementacion.md). Implementa D4, D12, D22, D23, ADR-009, ADR-016, ADR-018 y ADR-019; 05 §4.4, §18.1-§18.3 y §19.1; SEC-004, SEC-030, SEC-032, SEC-036, SEC-038 y SEC-059; PRV-003 y PRV-030.

"Terminado cuando" (10):
- `dev` y `staging` desplegados desde el pipeline;
- Azure Policy niega un recurso en otra región (prueba);
- salidas de residencia versionadas;
- alertas de presupuesto activas;
- *what-if* limpio en un PR sin cambios.

Todo eso necesita la suscripción `sub-jornada-nonprod` y las credenciales federadas de GitHub (OIDC) del dueño. El bloque se construye por partes, y lo que se puede validar sin Azure va primero.

## 1. Estado por parte

| Parte | Qué | Estado |
|---|---|---|
| 8a | Bicep base: red, monitoreo, Key Vault, Storage, Container Registry y la cuenta WORM; parámetros por entorno; `ci-infra.yml` con `bicep build`, `bicep lint` y PSRule for Azure | En `main` (Eduard0corona/ChecadorDigital#84) |
| 8b-1 | Identidades administradas por principal de SQL, Azure SQL (General Purpose *serverless* en dev; ZR con respaldos ZRS en staging y prod, D23), App Service Premium v3 con las tres apps y sus *slots*, los roles de cada identidad y la telemetría con Entra ID en `Jornada.ServiceDefaults` | En `main` (Eduard0corona/ChecadorDigital#85; las sondas del Worker, Eduard0corona/ChecadorDigital#86) |
| 8b-2 | Application Gateway WAF_v2 en staging y prod, presupuestos y alertas de costo, retención de 1 año de las tablas de seguridad de Log Analytics | En `main` (Eduard0corona/ChecadorDigital#87) |
| 8c-1 | Azure Policy en `mg-jornada`: residencia con *deny* y la línea base de seguridad de 05 §18.1 (la auditoría de TDE y SSE llegó en 8c-2a; los diagnósticos obligatorios y Defender por suscripción siguen pendientes, §5) | En `main` (Eduard0corona/ChecadorDigital#88) |
| 8c-2a | `cd-infra.yml` con `infra/scripts/deploy.py` (*what-if* comentado en el PR y *deployment stacks* por entorno con OIDC), el bloqueo de la política WORM en prod, la auditoría de TDE y SSE, y la guía del dueño (`docs/operations/azure-bootstrap.md`) | Este PR |
| 8c-2b | El acceso del pipeline y de la operación a la red privada (usuarios contenidos de SQL, secretos, certificado y migrador) e `infra/residency/` | Pendiente: la decisión del dueño (§7) y la suscripción |

## 2. Parte 8a

### Qué se construyó

- **`infra/main.bicep`** (grupo `rg-jornada-{env}-mxc`) con los módulos de `infra/modules/`, cada uno sobre Azure Verified Modules:
  - `network`: VNet `vnet-jornada-{env}` (`10.40.0.0/16`) con `snet-agw`, `snet-app` (delegada a `Microsoft.Web/serverFarms`) y `snet-pe`, un NSG por subred y las zonas DNS privadas de SQL, blob, Key Vault y App Service enlazadas a la VNet (05 §18.3). El NSG de `snet-agw` admite lo que Application Gateway v2 necesita (GatewayManager en 65200-65535, el balanceador de Azure, y 80 y 443 de internet). Los tres niegan la salida por SSH y RDP;
  - `monitoring`: Log Analytics `log-jornada-{env}` con retención de 90 días y límite diario de ingesta, y Application Insights *workspace-based* con las IP enmascaradas y sin autenticación local (05 §16);
  - `keyvault`: `kv-jornada-{env}` con RBAC, *soft delete* de 90 días, *purge protection*, sin acceso público y con private endpoint (SEC-036, SEC-038); lock `CanNotDelete` en prod;
  - `storage`: `stjornada{env}` ZRS con los contenedores de 05 §13.5 (`selfies`, `attachments`, `exports`, `imports`, `tzdb`, `basemaps`). Solo admite Entra ID: sin claves compartidas ni acceso público. Usa TLS 1.2, cifrado de infraestructura, *soft delete* de 7 días, sin versionado ni *point-in-time restore*, y private endpoint de blob (SEC-032, SEC-038);
  - `registry`: `acrjornada{env}` Standard, sin usuario administrador ni *pull* anónimo (ADR-009).
- **`infra/anchor/main.bicep`** (grupo `rg-jornada-anchor-{env}-mxc`): la cuenta WORM `stjornadaanchor{env}`.
  - Usa el mismo módulo de Storage para la cuenta y el contenedor `anchors`. La política de inmutabilidad es un recurso nativo (`Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies`) en la misma plantilla, no una propiedad que traduce el módulo de AVM: Bicep la revisa contra el esquema del proveedor y el CI afirma que está. Periodo: 10 años en prod (3653 días, porque la política cuenta días y 10 años de calendario incluyen hasta 3 bisiestos; ADR-003), 1 día en dev y staging.
  - El grupo lleva el lock `CanNotDelete`, y solo la identidad del Worker escribe (rol en el contenedor; la identidad llegó en 8b-1, §3).
  - Toma la subred, la zona DNS y el workspace del grupo del entorno con `existing`, sin pasar salidas entre despliegues.
- **Parámetros**: `infra/env/{dev,staging,prod}.bicepparam` y `infra/anchor/env/*.bicepparam`.
- **CI**: `.github/workflows/ci-infra.yml`, sin credenciales de Azure, hace cuatro cosas:
  - `bicep build` y `bicep lint`, con las reglas de `infra/bicepconfig.json` como error;
  - `bicep build-params` de los seis archivos de parámetros;
  - PSRule for Azure sobre cada `.bicepparam`, que expande su plantilla con los valores del entorno;
  - la regla de residencia de PSRule: solo `mexicocentral`.

### Decisiones y `SUPUESTO:`

- **Versiones de los módulos de AVM publicadas hace al menos 14 días**, la misma regla que para las dependencias de npm (AGENTS.md regla 4). Bicep 0.49.2, PSRule 2.9.0 y PSRule.Rules.Azure 1.47.0 son herramientas de CI (MIT), no se despliegan.
- **Container Registry sin private endpoint**: solo lo ofrece el SKU Premium, y las imágenes no llevan datos personales (ADR-009, 05 §19.1). SEC-038 pide private endpoints para SQL, Storage, Key Vault y Service Bus. Standard en todos los entornos: Basic no pasa `Azure.ACR.MinSku` y su límite de almacenamiento no sirve para CI.
- **Application Insights sin autenticación local** (`Azure.AppInsights.LocalAuth`): la ingesta exige Entra ID. Antes del primer despliegue de las apps (8b), `UseAzureMonitor` de `Jornada.ServiceDefaults` debe pasar la credencial de la identidad administrada (hoy pasa solo la *connection string*), y cada app necesita el rol `Monitoring Metrics Publisher`. Si no, la telemetría se pierde sin error. Resuelto en 8b-1 (§3).
- **Exclusiones de PSRule** (`infra/ps-rule.yaml`, cada una con su motivo):
  - `Azure.ACR.ExportPolicy` y `Azure.ACR.GeoReplica` son funciones solo del SKU Premium;
  - `Azure.Log.Replication` guardaría una copia del workspace en otra región, y Mexico Central no tiene región pareada: rompería la residencia (D12, PRV-030);
  - `Azure.Deployment.SecureParameter` se suprime solo en los despliegues de los módulos de AVM de Key Vault y Container Registry: es un falso positivo de sus parámetros `secrets`, `keys` y `tokens`, que no se usan. Los parámetros propios los vigila el linter de Bicep (`secure-secrets-in-params` como error).
- **`SUPUESTO:` límites diarios de ingesta**: 0.5 GB en dev, 1 GB en staging y 4 GB en prod, el doble del volumen del piloto (05 §21: unos 2 GB al día). El dueño los ajusta en los `.bicepparam`.
- **`SUPUESTO:` los nombres globales de 05 §18.2 están libres en Azure** (`kv-jornada-dev`, `stjornadadev`, `acrjornadadev`…). Si alguno está tomado, `nameSuffix` (hasta 2 caracteres: `stjornadaanchorstaging` ya tiene 22 de los 24 que admite Storage) los distingue sin cambiar el resto.
- **La política WORM es un recurso nativo** (revisión de Eduard0corona/ChecadorDigital#84): así no depende de cómo el módulo de AVM traduzca una propiedad del contenedor, Bicep la valida contra el esquema del proveedor y la aserción la busca en el nivel superior de la plantilla compilada.
- **`immutabilityPolicyLocked` (false por omisión)** deja de declarar la política cuando ya está bloqueada: un PUT de ARM sobre una política bloqueada falla, y solo admite `extend` (revisión de Eduard0corona/ChecadorDigital#84). Para 8c quedan tres requisitos: el pipeline lo pone en `true` en prod solo después de comprobar el bloqueo; el stack de la cuenta WORM usa `action-on-unmanage` *detach*, para soltar la política sin intentar borrarla; y ningún `.bicepparam` lo fija (la aserción de prod lo vigila).
- **La política WORM se crea desbloqueada.** En prod la bloquea el pipeline después del despliegue (8c), porque el bloqueo es una acción de la API y no una propiedad de la plantilla.
- **La retención de 1 año de las tablas de seguridad** de Log Analytics (05 §16) va con la configuración de tablas en 8b-2. Los diagnósticos de SQL y App Service llegaron en 8b-1.

### Pruebas y evidencia

| Comando (job `Bicep (build, lint y PSRule)` de `ci-infra.yml`) | Resultado |
|---|---|
| `az bicep build` y `az bicep lint` de `infra/main.bicep` e `infra/anchor/main.bicep` | Sin errores. Un dominio de la nube escrito a mano en las zonas DNS privadas se detectó y se corrigió con `environment()` |
| `az bicep build-params` de los seis `.bicepparam` | Sin errores. El build y los parámetros fallan con cualquier advertencia del compilador: una propiedad desconocida en un objeto tipado (BCP037) es solo una advertencia, y los contenedores van con un tipo propio cerrado (`@sealed()`), así que una propiedad mal escrita es un error |
| `infra/tests/check_compiled.py` sobre el ARM compilado (con sus pruebas en `infra/tests/`) | La plantilla de la cuenta WORM declara en su nivel superior (con la única condición `!immutabilityPolicyLocked`, false por omisión) el recurso nativo `.../containers/immutabilityPolicies` del contenedor `anchors` con el periodo de `retentionDays`, el grupo tiene su lock `CanNotDelete` y prod cubre 10 años de calendario (≥ 3653 días) sin dar la política por bloqueada |
| PSRule for Azure sobre los seis `.bicepparam` | 1,710 reglas, 0 fallas. La primera corrida tuvo 22 fallas: se resolvieron con los NSG, Standard, la ingesta con Entra ID y las exclusiones justificadas |

## 3. Parte 8b-1

### Qué se construyó

- **`modules/identities.bicep`**: una identidad administrada **asignada por el usuario** por principal de base de datos de 05 §4.4: `id-jornada-{api|identity|worker|retention|reader}-{env}`.
  - La Api lleva `api` y `reader`; Identity, `identity`; el Worker, `worker`, `retention` y `reader`.
  - Cada app y su *slot* `staging` comparten las mismas identidades: una identidad asignada por el sistema no viaja con el *swap*, y el *slot* necesitaría sus propios roles y su propio usuario de SQL.
  - `main.bicep` publica el object ID de cada una (`databasePrincipalObjectIds`) para el script de 8c que crea los usuarios contenidos de `db/security/020_roles.sql` con `CREATE USER [jornada_api] FROM EXTERNAL PROVIDER WITH OBJECT_ID = '…'` y los agrega a sus roles.
- **`modules/sql.bicep`**: `sql-jornada-{env}-mxc` con `sqldb-jornada`.
  - **dev**: General Purpose *serverless* (`GP_S_Gen5`, 2 vCores, mínimo 0.5, pausa a los 60 minutos), sin redundancia de zona.
  - **staging y prod**: General Purpose `GP_Gen5` de 2 vCores con redundancia de zona (D23, ADR-019; 05 §21).
  - Solo Entra ID: el administrador es un grupo (`azureADOnlyAuthentication`), sin usuario ni contraseña de SQL. Sin acceso público, TLS 1.2 y private endpoint a la zona `privatelink.database.windows.net`.
  - Respaldos ZRS con PITR de 35 días (05 §19.3), y lock `CanNotDelete` en prod.
  - Auditoría hacia el workspace sin `BATCH_COMPLETED_GROUP`, que guardaría el texto de cada consulta: accesos y cambios de permisos, principales, roles y objetos (incluidas las políticas de RLS).
  - Los diagnósticos de la base excluyen `Errors`, `Deadlocks` y `Blocks`: un mensaje de error o el XML de un reporte (el `inputbuf`, con el texto del lote) puede llevar valores de las filas (la llave duplicada de una violación de unicidad o los literales de un script, por ejemplo), y esos valores pueden ser datos personales. Quedan las categorías con métricas y hashes de consultas. Los de `master` llevan solo `SQLSecurityAuditEvents`, la auditoría: sin una lista, el módulo manda `allLogs`, que en `master` incluye `Errors` y `Deadlocks` (revisión de Eduard0corona/ChecadorDigital#85).
- **`modules/appservice.bicep`**: el plan `asp-jornada-{env}` (Premium v3 Linux) y las apps en contenedor `app-jornada-{api|id|worker}-{env}`, cada una con su *slot* `staging`.
  - **dev**: una instancia P0v3, sin zonas, y la Api e Identity con su dominio público de App Service (no hay WAF, 05 §18.1).
  - **staging y prod**: 2 × P1v3 con redundancia de zona (05 §21), y la Api e Identity **solo por private endpoint** (el de la app y el de su *slot*), detrás de Application Gateway (8b-2).
  - El Worker nunca tiene acceso público ni private endpoint (05 §18.3).
  - Integración de VNet de salida en `snet-app`, solo para el tráfico privado: la salida a internet usa las IP de App Service (05 §18.3).
  - Las imágenes `{registro}/jornada-{api|identity|worker}:{imageTag}` se descargan con la identidad de la app (rol `AcrPull`). `imageTag` no tiene valor por omisión: llega de `JORNADA_IMAGE_TAG`, para que un despliegue de la infraestructura no cambie la versión de las apps (8c pasa la que desplegó cd-backend).
  - Sin credenciales básicas de FTP ni SCM, FTPS deshabilitado, HTTP/2, TLS 1.2, *Always On*, sin afinidad de sesión y *health check* en `/alive` (solo los checks `live`, para que una falla de SQL no saque todas las instancias a la vez).
  - La configuración de la app es solo la plantilla (`retainCurrentAppSettings: false`): `ASPNETCORE_ENVIRONMENT=Production`, `WEBSITES_PORT=8080`, `AZURE_CLIENT_ID`, Application Insights con `APPLICATIONINSIGHTS_AUTHENTICATION_STRING` y `ConnectionStrings__Sql` con `Authentication=Active Directory Managed Identity` y el client ID de la identidad.
  - Diagnósticos: solo `AppServicePlatformLogs` y `AppServiceAuditLogs`. Los registros HTTP y de consola llevan la IP del cliente y la salida de la app (invariante 9); la telemetría de la app va por OpenTelemetry, ya redactada.
- **Roles**, tipados en cada módulo con los nombres permitidos (un nombre mal escrito no compila) y asignados en `main.bicep`:

  | Recurso | Rol | Identidades |
  |---|---|---|
  | Container Registry | `AcrPull` | api, identity, worker |
  | Key Vault | `Key Vault Secrets User` | api, identity, worker |
  | Key Vault | `Key Vault Crypto User` (KEK por tenant y firma de exportaciones sin exportar la llave, 08) | api, worker |
  | Key Vault | `Key Vault Certificate User` (certificados de OpenIddict) | identity |
  | Application Insights | `Monitoring Metrics Publisher` | api, identity, worker |
  | `selfies`, `attachments`, `exports`, `imports` | `Storage Blob Data Contributor` | api, worker |
  | `tzdb` | `Storage Blob Data Contributor` / `Reader` | worker / api, identity |
  | `basemaps` | `Storage Blob Data Reader` | api |
  | `anchors` (cuenta WORM) | `Storage Blob Data Contributor` / `Reader` | worker / api |

- **La cuenta WORM** toma las identidades del Worker y de la Api del grupo del entorno con `existing`; desaparece el parámetro `writerPrincipalId`. Una aserción nueva sobre el ARM compilado exige que el contenedor `anchors` tenga **exactamente un rol de escritura**, `Storage Blob Data Contributor`, y que sea de la identidad del Worker (05 §5.6).
- **`Jornada.ServiceDefaults`**: `UseAzureMonitor` envía con la identidad administrada que nombra `APPLICATIONINSIGHTS_AUTHENTICATION_STRING` (`Authorization=AAD;ClientId=…`, la convención de los SDK de Azure Monitor). Sin la variable usa solo la *connection string* (desarrollo y pruebas). Un valor mal formado falla al iniciar, en lugar de perder la telemetría en silencio.

### Decisiones y `SUPUESTO:`

- **Identidades asignadas por el usuario, no por el sistema.** 05 §4.4 define cinco principales de SQL como "usuario contenido de Entra = identidad administrada", y `020_roles.sql` deja su creación a la IaC. Con identidades asignadas por el sistema, cada *slot* tendría otra identidad y el *swap* no las intercambia.
- **`SUPUESTO:` staging usa el mismo SKU que prod (2 × P1v3 ZR)** y no uno menor: así valida en staging lo que prod necesita (RT-01, SEC-059), incluida la redundancia de zona de Pv3 en Mexico Central.
- **`SUPUESTO:` `ASPNETCORE_ENVIRONMENT=Production` en los tres entornos de Azure.** `Development` y `Test` usan llaves efímeras y la autoridad local; el entorno se distingue en la telemetría con `OTEL_RESOURCE_ATTRIBUTES=deployment.environment.name={env}`.
- **El grupo administrador de SQL** (`grp-jornada-sql-admins-{env}`) lo crea el dueño, y su object ID llega de `JORNADA_SQL_ADMIN_GROUP_OBJECT_ID`. Miembros: el principal del pipeline (crea los usuarios y corre el migrador como `jornada_migrator`) y break-glass con PIM (SEC-030). El CI compila con un valor ficticio.
- **La connection string de Application Insights es una configuración de App Service, no un secreto de Key Vault**: sin Entra ID no permite enviar telemetría.

- **Excepciones nuevas de PSRule** (`infra/ps-rule.yaml`, cada una con su motivo):
  - `Azure.SQL.MaintenanceWindow`: Mexico Central no ofrece ventanas de mantenimiento de Azure SQL distintas de la del sistema (17:00 a 08:00, hora local), ni con ni sin redundancia de zona (*Feature availability by region*, 2026-10-01). Se reevalúa cuando la región las ofrezca;
  - `Azure.Deployment.AdminUsername`: las únicas propiedades `administratorLogin` son las del módulo de AVM de Azure SQL, que no se usan (el servidor es solo Entra ID, y `Azure.SQL.AADOnly` lo verifica);
  - `Azure.Deployment.SecureParameter` se suprime también en el módulo de Azure SQL, por su parámetro `keys` (TDE), que no se usa;
  - `Azure.AppService.PlanInstanceCount` y `Azure.AppService.AvailabilityZone` se suprimen solo en `asp-jornada-dev`: una instancia sin zonas, como pide 05 §18.1.
- **Defender for SQL y la evaluación de vulnerabilidades express** en los tres entornos (05 §16), sin correos de alertas: quedan en Defender for Cloud y en el workspace.

### Pendiente para desplegar las apps (fuera de este PR)

- **El puerto HTTP del Worker (resuelto en su propio PR).** App Service reinicia un contenedor que no responde a su *ping* HTTP, y su *health check* lee `/alive`. El host pasó a `WebApplication` con el SDK web y sirve solo las sondas `/health` y `/alive` de `ServiceDefaults`, sin encabezado `Server`.
- **La configuración propia de las apps** que no es infraestructura: la autoridad de Identity para la Api (`Identity:Authority`), los clientes de OIDC, la llave de seudonimización (`Telemetry:Pseudonymization`, desde Key Vault) y el anillo de llaves de Data Protection compartido entre instancias (cookies del BFF y antiforgery). Llega con cd-backend (BLK-F0-009) y la guía del dueño (8c).
- **El *slot* `staging` del Worker** corre el mismo código que producción mientras dura el despliegue: cd-backend debe impedir que sus jobs y el despachador de outbox corran a la vez (por ejemplo, con una configuración fija al *slot* que los desactive).
- **Las pruebas de humo contra un *slot* privado** (staging y prod) necesitan entrar por la VNet o por Application Gateway: se resuelve con cd-backend.
- **La auditoría de UPDATE o DELETE sobre las tablas probatorias** (05 §5.7) y su alerta llegan con las alertas.

### Pruebas y evidencia

| Comando | Resultado |
|---|---|
| `az bicep build`, `az bicep lint` y `az bicep build-params` (job `Bicep (build, lint y PSRule)`) | Sin errores ni advertencias. Los bucles cuyo arreglo depende de valores que solo se conocen al desplegar se escribieron sin bucle, y la connection string de Application Insights entra a la configuración fuera de la variable con bucle |
| `infra/tests/check_compiled.py` (11 pruebas propias; 6 mutantes detectados) | `OK (anchor-template)` con la aserción nueva: un solo escritor de `anchors`, la identidad del Worker; `OK (anchor-prod-params)` |
| PSRule for Azure sobre los seis `.bicepparam` | 2,903 reglas, 0 fallas. La primera corrida tuvo 23: Defender for SQL, la evaluación de vulnerabilidades, y las excepciones justificadas de arriba |
| `dotnet test` de `Jornada.ServiceDefaults.Tests` | 443 pruebas, 0 fallas, incluidas las 14 de `ApplicationInsightsAuthenticationTests` (2 mutantes detectados) |

## 4. Parte 8b-2

### Qué se construyó

- **`modules/gateway.bicep`** (solo staging y prod, `deployGateway`): `agw-jornada-{env}` WAF_v2 en las tres zonas, con autoescalado de 2 a `gatewayMaxCapacity` instancias y una IP pública estándar zonal (`pip-jornada-agw-{env}`).
  - **TLS**: política predefinida `AppGwSslPolicy20220101S` (TLS 1.2 como mínimo y 1.3, solo suites fuertes), HTTP/2 y el certificado `tls-jornada` del Key Vault del entorno. Se toma sin versión, así que la renovación entra sola, y se lee con la identidad propia `id-jornada-agw-{env}` (rol `Key Vault Secrets User`).
  - **Listeners**: `app.`, `id.` y `verify.` de `publicDomain` (staging: `staging.jornada.mx`; prod: `jornada.mx`, `SUPUESTO` de 05 §18.3), con SNI. Cada nombre tiene además un listener HTTP que solo redirige a HTTPS.
  - **Backends**: `app.` y `verify.` van a `Jornada.Api` e `id.` a `Jornada.Identity`, por HTTPS al host de App Service. Ese host resuelve al private endpoint por la zona privada enlazada a la VNet, y la sonda es `/alive`.
  - **WAF** (`waf-jornada-{env}`) en modo **Prevención**:
    - Default Rule Set 2.1 (incluye las reglas de OWASP CRS 3.3) y Bot Manager 1.1;
    - **acepta cuerpos de hasta 2 MB**, el más grande del contrato (la selfie, 07 §1.1; el lote de sincronización llega a 512 KB y el JSON a 256 KB). Inspecciona los primeros 128 KB, y la Api aplica cada límite propio. Con el tope de 128 KB que tenía la primera versión, el WAF habría respondido 413 a lotes offline válidos, y los marcajes reales se habrían quedado en el dispositivo (revisión de Eduard0corona/ChecadorDigital#87, invariante 3, D18);
    - la regla **920420** (tipos de contenido permitidos) está desactivada: su lista no incluye `image/jpeg`, y la selfie del contrato nunca llegaría. La Api valida el tipo de contenido de cada endpoint (415);
    - una regla de **límite por IP** (`gatewayRateLimitPerMinute`, 2,000 por minuto).
  - **Log scrubbing**: los registros del WAF borran los argumentos, el cuerpo (formulario y JSON), las cookies y la cabecera `Authorization`. La IP del cliente se queda: es un dato de seguridad con un año de retención (08, D13).
  - **Diagnósticos**: solo `ApplicationGatewayFirewallLog`, en la tabla propia `AGWFirewallLogs`. Sin el registro de acceso, que guarda la URL completa: la cadena de consulta puede llevar el texto de una búsqueda (invariante 9).
- **ADR-IMP-001** ([`docs/adr/`](../adr/ADR-IMP-001-gateway-host-de-app-service.md)): el gateway llama a cada app con el host de App Service, y las apps leen el nombre público de `X-Original-Host`, la IP de `X-Forwarded-For` y el esquema de `X-Forwarded-Proto`. Entre el gateway y la app está el *front-end* de App Service, así que la app confía en esas cabeceras **solo si la entrada que agregó el *front-end* es de `snet-agw`** (SEC-020). La lectura va en un componente propio con pruebas, porque `KnownNetworks` no ve ese salto (revisión de Eduard0corona/ChecadorDigital#87). El emisor de OpenIddict se fija en la configuración. Esa configuración de las apps llega con cd-backend.
- **Presupuesto** (`budget-jornada-{env}`, `Microsoft.Consumption/budgets` del grupo): mensual, con avisos al 80 %, al 100 % y al 120 % del gasto real (el disparador de RP-04 es pasar el presupuesto en 20 %) y al 100 % del pronóstico.
  - Los avisos van al correo de `JORNADA_BUDGET_CONTACT_EMAIL`, una variable obligatoria del entorno de GitHub (nunca el repositorio), y a los `Owner` del grupo. La API de presupuestos exige al menos un correo por aviso en un grupo de recursos: los roles solos no bastan (revisión de Eduard0corona/ChecadorDigital#87).
  - La fecha de inicio es fija (`JORNADA_BUDGET_START_DATE`, el mes del primer despliegue), para que el *what-if* no cambie cada mes.
- **Log Analytics**: las tablas de seguridad (`AGWFirewallLogs`, `AppServiceAuditLogs`, `StorageBlobLogs` y `AzureDiagnostics`, donde caen la auditoría de SQL y la de Key Vault) guardan **un año** (05 §16, 08 D13): 90 días interactivos y el resto en retención a largo plazo, más barata.

### Decisiones y `SUPUESTO:`

- **`SUPUESTO:` 2,000 solicitudes por minuto por IP.** Una planta entera puede salir por una sola IP en el cambio de turno (SEC-055: 1,000 marcajes por minuto de un tenant), y el rate limiter de la Api ya prioriza el marcaje por tenant, usuario y dispositivo (05 §8). Esta regla es solo la primera barrera contra un abuso grueso.
- **`SUPUESTO:` presupuestos mensuales** (05 §21): 200 en dev, 700 en staging (encendido solo en ventanas de pruebas, RP-04) y 2,800 en prod (el tope del piloto, sin el SMS de activación). Están en la moneda de facturación de la cuenta, que se supone en USD. El dueño los ajusta en los `.bicepparam`. El grupo WORM no tiene presupuesto propio: su costo es de centavos.
- **Mínimo de 2 instancias del gateway también en staging**: es la topología de prod (zonas). Para ahorrar fuera de las ventanas de pruebas, el gateway se detiene con `az network application-gateway stop`.
- **El certificado TLS lo crea o importa el dueño** en el Key Vault antes del primer despliegue de staging (guía de 8c). Sin él, el despliegue del gateway falla.

### Pruebas y evidencia

| Comando (job `Bicep (build, lint y PSRule)`) | Resultado |
|---|---|
| `az bicep build`, `az bicep lint` y `az bicep build-params` | Sin errores ni advertencias. La primera corrida detectó dos cosas: el linter rechazó el nombre `tlsCertificateSecretId` (parecía un secreto; es una URI y se renombró a `tlsCertificateUri`), y Bicep no admite bucles dentro de `concat()` (los listeners y las reglas pasaron a variables) |
| `infra/tests/check_compiled.py` (13 pruebas propias; 7 mutantes nuevos detectados) | `OK (anchor-template)`, `OK (anchor-prod-params)` y, nueva, `gateway-waf`: el WAF en Prevención acepta el cuerpo más grande del contrato (2 MB), no bloquea `image/jpeg` (920420) y sus registros borran argumentos, cuerpo, cookies y `Authorization` |
| PSRule for Azure sobre los seis `.bicepparam` | 3,169 reglas, 0 fallas, incluidas las de Application Gateway y su WAF (`Azure.AppGw.*`, `Azure.AppGwWAF.*`) |

## 5. Parte 8c-1

### Qué se construyó

- **`infra/policy/main.bicep`** (ámbito de grupo de administración, `mg-jornada.bicepparam`): las políticas que heredan `sub-jornada-nonprod` y `sub-jornada-prod` (05 §18.1). Cada asignación lleva una descripción con su referencia normativa y `metadata.assignedBy`.

  | Asignación | Definición | Efecto |
  |---|---|---|
  | `jornada-locations` | *Allowed locations* (integrada), solo `mexicocentral` | Deny |
  | `jornada-rg-locations` | *Allowed locations for resource groups* (integrada) | Deny |
  | `jornada-global-dns-acs` | Propia: `location: global` solo para zonas DNS (públicas y privadas), sus enlaces a VNet y Azure Communication Services | Deny |
  | `jornada-sql-public`, `jornada-sql-tls`, `jornada-sql-entra` | Azure SQL sin acceso público, con TLS 1.2 y solo con Entra ID (integradas) | Deny (`securityEffect`) |
  | `jornada-st-public`, `jornada-st-tls`, `jornada-st-sharedkey` | Storage sin acceso público, con TLS 1.2 y sin claves compartidas (integradas) | Deny (`securityEffect`) |
  | `jornada-kv-public` | Key Vault sin acceso público (integrada) | Deny (`securityEffect`) |
  | `jornada-sql-audit`, `jornada-app-tls` | Auditoría de Azure SQL y TLS 1.2 de App Service (integradas) | AuditIfNotExists |

- **Los GUID de las definiciones integradas se verificaron** contra su JSON en `github.com/Azure/azure-policy` (`built-in-policies/policyDefinitions`) el 2026-12-02, y cada uno lleva el archivo y la versión en un comentario.
- **`ci-infra.yml`** compila la plantilla, construye sus parámetros y pasa PSRule sobre ella.

### Decisiones y `SUPUESTO:`

- **Una definición propia para `global`.** La integrada *Allowed locations* deja pasar todo lo que tenga `location: global`, y 05 §18.1 solo admite `global` para DNS y Azure Communication Services (la excepción de correo de D12/D42). Si un recurso que la plataforma crea como `global` no está en la lista, el despliegue lo dice y se agrega con su motivo.
- **Las políticas de seguridad niegan (`securityEffect: Deny`).** La infraestructura ya cumple cada una (PSRule lo verifica), así que el *deny* solo detiene un cambio manual o un recurso nuevo que no cumpla. `Audit` existe para una emergencia, con un PR.
- **Fuera de esta parte**, porque necesitan identidades de la asignación (`DeployIfNotExists`) o el ámbito de suscripción: los diagnósticos obligatorios y Defender for Cloud por suscripción. Hoy los diagnósticos los fija el Bicep de cada recurso (PSRule lo revisa), y Defender for SQL está activo en el servidor (8b-1). Siguen pendientes (8c-2b).

### Pruebas y evidencia

| Comando (job `Bicep (build, lint y PSRule)`) | Resultado |
|---|---|
| `az bicep build`, `az bicep lint` y `az bicep build-params` de `infra/policy/` | Sin errores ni advertencias |
| PSRule for Azure, ahora también sobre `infra/policy/mg-jornada.bicepparam` | 3,200 reglas, 0 fallas. La primera corrida tuvo 24, todas de forma: cada asignación necesitaba `description` y `metadata.assignedBy` (`Azure.Policy.AssignmentDescriptors` y `Azure.Policy.AssignmentAssignedBy`) |
| Las aserciones de las partes anteriores | `OK (anchor-template)`, `OK (anchor-prod-params)` y `OK (gateway-waf)` |

## 6. Parte 8c-2a

### Qué se construyó

- **`infra/scripts/deploy.py`** (solo biblioteca estándar; cada llamada a `az` va como lista de argumentos, sin shell), con sus subcomandos:
  - `login`: inicia sesión con el **token OIDC** del job (`ACTIONS_ID_TOKEN_REQUEST_URL`, audiencia `api://AzureADTokenExchange`), sin secretos ni actions de terceros. El token va como argumento de `az` y nunca se imprime;
  - `policy [--what-if]`: las políticas de `mg-jornada`;
  - `what-if --environment`: la vista previa de `main.bicep` y `anchor/main.bicep` del entorno, para el comentario del PR. Dice si un grupo todavía no existe;
  - `deploy --environment [--lock-worm]`: los **deployment stacks** del entorno y de su cuenta WORM.

  `deploy` decide tres cosas por el pipeline:
  - **la etiqueta de las imágenes de cada slot es la que ya está desplegada en él** (`linuxFxVersion` de la Api en producción y en `staging`; `bootstrap` donde no hay app o slot), así que un despliegue de infraestructura no cambia la versión de las apps. Solo acepta `acrjornada{env}…/jornada-api:<etiqueta>`: una referencia por *digest* o de otro registro detiene el despliegue, porque la plantilla armaría una etiqueta que no existe. Tampoco borra la del slot `staging`, que después de un *swap* es el *rollback* (revisión de Eduard0corona/ChecadorDigital#89). Una etiqueta que no sea válida para Docker detiene el despliegue. `cd-infra.yml` y cd-backend comparten los grupos de `concurrency` de cada entorno (`jornada-azure-deploy-dev` y `jornada-azure-deploy-staging`, por job y no por workflow), para que nunca toquen el mismo entorno a la vez sin que la aprobación de staging detenga a dev. GitHub deja una sola corrida pendiente por grupo, y la guía dice cómo volver a lanzar una reemplazada;
  - **el estado del bloqueo de la política WORM se lee de Azure** y llega a la plantilla como `JORNADA_WORM_POLICY_LOCKED`, que leen los `.bicepparam` de `infra/anchor/env/`. Si la cuenta existe sin el contenedor `anchors` (un primer despliegue a medias), no hay política y el stack siguiente lo crea. Una política bloqueada deja de declararse (un PUT sobre ella falla);
  - **`--lock-worm` (solo prod)** bloquea la política solo si cubre 10 años de calendario (3653 días), sigue desbloqueada y trae su `etag` (`--if-match`). El bloqueo no tiene vuelta atrás.

  Los stacks sueltan sin borrar lo que deja la plantilla (`--action-on-unmanage detachAll`). El del entorno usa *deny settings* `denyDelete`, porque cd-backend escribe la configuración de las apps; el de la cuenta WORM, `denyWriteAndDelete`.
- **`.github/workflows/cd-infra.yml`**: no corre hasta que existe la variable de repositorio `AZURE_DEPLOY_ENABLED = true`.
  - En cada PR que toca `infra/`, el *what-if* de las políticas (`mg-jornada`), de dev y de staging como comentario, que se actualiza en cada push. Usa los entornos `plan-governance`, `plan-dev` y `plan-staging`, con la identidad de despliegue de cada ámbito: ARM pide para el *what-if* los mismos permisos que para desplegar. Esos entornos exigen la **aprobación del dueño**, así que el código de un PR solo recibe credenciales después de que el dueño lo revisa. Los PR de forks no corren.
  - Al fusionar en `main`, en orden: las políticas (entorno `governance`), dev y staging (con aprobación del dueño en el entorno). prod llega con BLK-F1-034.
- **Azure Policy**: `jornada-sql-tde` (TDE de Azure SQL, `AuditIfNotExists`) y `jornada-st-infraenc` (cifrado de infraestructura de Storage, `Audit`). Era lo que faltaba de 05 §18.1 (revisión de Eduard0corona/ChecadorDigital#88). El identificador publicado de la definición de TDE no es un GUID hexadecimal (`17k78e20-…`); así está en su JSON y en Microsoft Learn.
- **`JORNADA_DEPLOY_GATEWAY`**: staging y prod pueden desplegarse una vez sin gateway, porque el gateway necesita su certificado en un Key Vault que nace en ese mismo despliegue.
- **[`docs/operations/azure-bootstrap.md`](../operations/azure-bootstrap.md)**: la guía del dueño. Cubre el grupo de administración, los grupos de recursos, las tres identidades con sus credenciales federadas (la de despliegue y la de su entorno `plan-*`) y sus roles mínimos, el grupo administrador de SQL, el dominio, los entornos y variables de GitHub, y el primer despliegue con la prueba de Azure Policy.

### Decisiones y `SUPUESTO:`

- **Python y no un script de shell**: el despliegue tiene lógica que se puede romper (etiqueta, bloqueo WORM, credenciales), y así tiene pruebas con un `az` simulado.
- **El *what-if* del PR pide la aprobación del dueño.** ARM lo trata como un despliegue: valida la escritura de cada recurso, así que una identidad de solo lectura falla (revisión de Eduard0corona/ChecadorDigital#89). La otra opción, `pull_request_target` con el código del workflow de `main`, se descartó: una plantilla o un `.bicepparam` del PR puede leer variables y archivos del runner (`readEnvironmentVariable`, `loadTextContent`) y sacar el token en los nombres de recursos del *what-if*. Queda como pregunta para el dueño.
- **Las identidades de despliegue tienen permisos solo sobre sus grupos de recursos**, que crea el dueño, y solo pueden asignar los roles de la plantilla (*Role Based Access Control Administrator* con condición). Dos roles propios cubren lo que los integrados no dan sin subir a *Owner* (revisión de Eduard0corona/ChecadorDigital#89):
  - *Jornada Despliegues* (`Microsoft.Resources/deployments/*` en `mg-jornada`), para la plantilla de políticas;
  - *Jornada Candados* (`locks/read` y `locks/write` en los grupos), para los *locks* de la cuenta WORM, Key Vault y SQL.
- **Las políticas y los despliegues corren desde `main`**, también con `workflow_dispatch` (condición del job `policy`, de la que dependen los demás), y el entorno `governance` se limita a `main`. El *what-if* de un PR es la excepción: corre el workflow y `deploy.py` de la rama del PR con credenciales de despliegue, así que **aprobar un entorno `plan-*` equivale a aprobar un despliegue con ese código**, y la guía pide revisar antes el diff de `.github/workflows/` e `infra/scripts/` (revisión de Eduard0corona/ChecadorDigital#89).
- **`denyDelete` y no `denyWriteAndDelete` en el stack del entorno**: 05 §18.2 pide `denyWriteAndDelete` "en recursos críticos". El crítico es la cuenta WORM, que sí lo lleva. En el entorno, cd-backend necesita escribir la imagen de cada *slot*.

### Pruebas y evidencia

| Comando | Resultado |
|---|---|
| `python3 -m unittest discover -s infra/tests` (job `Bicep (build, lint y PSRule)`) | 32 pruebas, 0 fallas, 19 de ellas de `deploy.py` sobre un `az` simulado. Se detectan 16 mutantes, entre ellos los de la etiqueta por slot: el umbral de 3653 días, el estado del bloqueo, la etiqueta inválida, los *deny settings*, `detachAll`, el bloqueo fuera de prod, `bootstrap`, el token sin https, el `etag`, las variables obligatorias, la política ya bloqueada y la etiqueta que llega al stack |
| `az bicep build`, `az bicep lint`, `az bicep build-params` y PSRule | Sin errores. 3,204 reglas, 0 fallas, con las dos asignaciones nuevas y los `.bicepparam` que leen `JORNADA_WORM_POLICY_LOCKED` y `JORNADA_DEPLOY_GATEWAY` |
| Aserciones sobre el ARM compilado | `OK (anchor-template)`, `OK (anchor-prod-params)` (prod sigue sin darse por bloqueada sin la variable) y `OK (gateway-waf)` |
| `cd-infra.yml` en este PR | Sus cinco jobs se omiten: no existe `AZURE_DEPLOY_ENABLED`. `.github/scripts/check-pins.py` pasa (solo `actions/checkout`, ya fijada) |

## 7. Lo que falta y quién lo desbloquea

- **El acceso a la red privada (8c-2b).** Key Vault, Azure SQL y Storage solo aceptan private endpoint, y Azure Policy niega abrirlos. Ni un runner de GitHub ni el equipo del dueño llegan a ellos para importar el certificado, guardar secretos, crear los usuarios contenidos de SQL o correr el migrador. Las opciones (jobs de ACI dentro de la VNet, VPN punto a sitio o Bastion) están en §7 de la guía del dueño y son una **decisión del dueño**. La disponibilidad de ACI con VNet en Mexico Central no está documentada: se valida con `az`.
- **Desplegar** necesita lo que solo el dueño puede crear, paso a paso en la guía:
  - el grupo de administración `mg-jornada` y la suscripción `sub-jornada-nonprod`;
  - las identidades con sus credenciales federadas;
  - el grupo administrador de SQL;
  - los entornos y variables de GitHub;
  - el dominio y el certificado.

  Con eso se cierran los criterios de "Terminado cuando" que dependen de Azure: el despliegue de dev y staging desde el pipeline, la prueba de Azure Policy, las alertas de presupuesto activas, el *what-if* limpio en un PR sin cambios y las salidas de residencia (8c-2b).

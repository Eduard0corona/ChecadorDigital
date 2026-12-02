# BLK-F0-008 · IaC Bicep y entornos

Plan: [10 §3.1, BLK-F0-008](../normative/v0.4/specs/10-plan-de-implementacion.md). Implementa D4, D12, D22, D23, ADR-009, ADR-016 y ADR-018; 05 §18.1-§18.3 y §19.1; SEC-030, SEC-032, SEC-036, SEC-038 y SEC-059; PRV-003 y PRV-030.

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
| 8a | Bicep base: red, monitoreo, Key Vault, Storage, Container Registry y la cuenta WORM; parámetros por entorno; `ci-infra.yml` con `bicep build`, `bicep lint` y PSRule for Azure | Este PR |
| 8b | Azure SQL (General Purpose *serverless* en dev; ZR con respaldos ZRS en staging y prod, D23), App Service Premium v3 con las tres apps, *slots* e identidades, Application Gateway WAF_v2 en staging y prod, presupuestos y alertas de costo | Pendiente |
| 8c | Azure Policy en `mg-jornada`, `cd-infra.yml` (*what-if* comentado en el PR y *deployment stacks* por entorno con OIDC), el bloqueo de la política WORM en prod, `infra/residency/` y la guía del dueño para crear la suscripción y las credenciales | Pendiente; el despliegue necesita la suscripción |

## 2. Parte 8a

### Qué se construyó

- **`infra/main.bicep`** (grupo `rg-jornada-{env}-mxc`) con los módulos de `infra/modules/`, cada uno sobre Azure Verified Modules:
  - `network`: VNet `vnet-jornada-{env}` (`10.40.0.0/16`) con `snet-agw`, `snet-app` (delegada a `Microsoft.Web/serverFarms`) y `snet-pe`, y las zonas DNS privadas de SQL, blob, Key Vault y App Service enlazadas a la VNet (05 §18.3);
  - `monitoring`: Log Analytics `log-jornada-{env}` con retención de 90 días y límite diario de ingesta, y Application Insights *workspace-based* con las IP enmascaradas (05 §16);
  - `keyvault`: `kv-jornada-{env}` con RBAC, *soft delete* de 90 días, *purge protection*, sin acceso público y con private endpoint (SEC-036, SEC-038); lock `CanNotDelete` en prod;
  - `storage`: `stjornada{env}` ZRS con los contenedores de 05 §13.5 (`selfies`, `attachments`, `exports`, `imports`, `tzdb`, `basemaps`). Solo admite Entra ID: sin claves compartidas ni acceso público. Usa TLS 1.2, cifrado de infraestructura, *soft delete* de 7 días, sin versionado ni *point-in-time restore*, y private endpoint de blob (SEC-032, SEC-038);
  - `registry`: `acrjornada{env}` sin usuario administrador ni *pull* anónimo (ADR-009).
- **`infra/anchor/main.bicep`** (grupo `rg-jornada-anchor-{env}-mxc`): la cuenta WORM `stjornadaanchor{env}`.
  - Usa el mismo módulo de Storage, con el contenedor `anchors` y su política de inmutabilidad: 10 años en prod (ADR-003), 1 día en dev y staging.
  - El grupo lleva el lock `CanNotDelete`, y solo la identidad del Worker escribe (rol en el contenedor; la identidad llega en 8b).
  - Toma la subred, la zona DNS y el workspace del grupo del entorno con `existing`, sin pasar salidas entre despliegues.
- **Parámetros**: `infra/env/{dev,staging,prod}.bicepparam` y `infra/anchor/env/*.bicepparam`.
- **CI**: `.github/workflows/ci-infra.yml`, sin credenciales de Azure, hace cuatro cosas:
  - `bicep build` y `bicep lint`, con las reglas de `infra/bicepconfig.json` como error;
  - `bicep build-params` de los seis archivos de parámetros;
  - PSRule for Azure sobre cada `.bicepparam`, que expande su plantilla con los valores del entorno;
  - la regla de residencia de PSRule: solo `mexicocentral`.

### Decisiones y `SUPUESTO:`

- **Versiones de los módulos de AVM publicadas hace al menos 14 días**, la misma regla que para las dependencias de npm (AGENTS.md regla 4). Bicep 0.49.2, PSRule 2.9.0 y PSRule.Rules.Azure 1.47.0 son herramientas de CI (MIT), no se despliegan.
- **Container Registry sin private endpoint**: solo lo ofrece el SKU Premium, y las imágenes no llevan datos personales (ADR-009, 05 §19.1). SEC-038 pide private endpoints para SQL, Storage, Key Vault y Service Bus. Basic en dev y Standard en staging y prod (05 §21).
- **`SUPUESTO:` límites diarios de ingesta**: 0.5 GB en dev, 1 GB en staging y 4 GB en prod, el doble del volumen del piloto (05 §21: unos 2 GB al día). El dueño los ajusta en los `.bicepparam`.
- **`SUPUESTO:` los nombres globales de 05 §18.2 están libres en Azure** (`kv-jornada-dev`, `stjornadadev`, `acrjornadadev`…). Si alguno está tomado, `nameSuffix` (hasta 4 caracteres) los distingue sin cambiar el resto.
- **La política WORM se crea desbloqueada.** En prod la bloquea el pipeline después del despliegue (8c), porque el bloqueo es una acción de la API y no una propiedad de la plantilla.
- **La retención de 1 año de las tablas de seguridad** de Log Analytics (05 §16) va con la configuración de tablas en 8b, junto con los diagnósticos de SQL y App Service.

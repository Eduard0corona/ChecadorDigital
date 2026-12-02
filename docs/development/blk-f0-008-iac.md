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
  - `network`: VNet `vnet-jornada-{env}` (`10.40.0.0/16`) con `snet-agw`, `snet-app` (delegada a `Microsoft.Web/serverFarms`) y `snet-pe`, un NSG por subred y las zonas DNS privadas de SQL, blob, Key Vault y App Service enlazadas a la VNet (05 §18.3). El NSG de `snet-agw` admite lo que Application Gateway v2 necesita (GatewayManager en 65200-65535, el balanceador de Azure, y 80 y 443 de internet). Los tres niegan la salida por SSH y RDP;
  - `monitoring`: Log Analytics `log-jornada-{env}` con retención de 90 días y límite diario de ingesta, y Application Insights *workspace-based* con las IP enmascaradas y sin autenticación local (05 §16);
  - `keyvault`: `kv-jornada-{env}` con RBAC, *soft delete* de 90 días, *purge protection*, sin acceso público y con private endpoint (SEC-036, SEC-038); lock `CanNotDelete` en prod;
  - `storage`: `stjornada{env}` ZRS con los contenedores de 05 §13.5 (`selfies`, `attachments`, `exports`, `imports`, `tzdb`, `basemaps`). Solo admite Entra ID: sin claves compartidas ni acceso público. Usa TLS 1.2, cifrado de infraestructura, *soft delete* de 7 días, sin versionado ni *point-in-time restore*, y private endpoint de blob (SEC-032, SEC-038);
  - `registry`: `acrjornada{env}` Standard, sin usuario administrador ni *pull* anónimo (ADR-009).
- **`infra/anchor/main.bicep`** (grupo `rg-jornada-anchor-{env}-mxc`): la cuenta WORM `stjornadaanchor{env}`.
  - Usa el mismo módulo de Storage para la cuenta y el contenedor `anchors`. La política de inmutabilidad es un recurso nativo (`Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies`) en la misma plantilla, no una propiedad que traduce el módulo de AVM: Bicep la revisa contra el esquema del proveedor y el CI afirma que está. Periodo: 10 años en prod (3653 días, porque la política cuenta días y 10 años de calendario incluyen hasta 3 bisiestos; ADR-003), 1 día en dev y staging.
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
- **Container Registry sin private endpoint**: solo lo ofrece el SKU Premium, y las imágenes no llevan datos personales (ADR-009, 05 §19.1). SEC-038 pide private endpoints para SQL, Storage, Key Vault y Service Bus. Standard en todos los entornos: Basic no pasa `Azure.ACR.MinSku` y su límite de almacenamiento no sirve para CI.
- **Application Insights sin autenticación local** (`Azure.AppInsights.LocalAuth`): la ingesta exige Entra ID. Antes del primer despliegue de las apps (8b), `UseAzureMonitor` de `Jornada.ServiceDefaults` debe pasar la credencial de la identidad administrada (hoy pasa solo la *connection string*), y cada app necesita el rol `Monitoring Metrics Publisher`. Si no, la telemetría se pierde sin error.
- **Exclusiones de PSRule** (`infra/ps-rule.yaml`, cada una con su motivo):
  - `Azure.ACR.ExportPolicy` y `Azure.ACR.GeoReplica` son funciones solo del SKU Premium;
  - `Azure.Log.Replication` guardaría una copia del workspace en otra región, y Mexico Central no tiene región pareada: rompería la residencia (D12, PRV-030);
  - `Azure.Deployment.SecureParameter` se suprime solo en los despliegues de los módulos de AVM de Key Vault y Container Registry: es un falso positivo de sus parámetros `secrets`, `keys` y `tokens`, que no se usan. Los parámetros propios los vigila el linter de Bicep (`secure-secrets-in-params` como error).
- **`SUPUESTO:` límites diarios de ingesta**: 0.5 GB en dev, 1 GB en staging y 4 GB en prod, el doble del volumen del piloto (05 §21: unos 2 GB al día). El dueño los ajusta en los `.bicepparam`.
- **`SUPUESTO:` los nombres globales de 05 §18.2 están libres en Azure** (`kv-jornada-dev`, `stjornadadev`, `acrjornadadev`…). Si alguno está tomado, `nameSuffix` (hasta 2 caracteres: `stjornadaanchorstaging` ya tiene 22 de los 24 que admite Storage) los distingue sin cambiar el resto.
- **La política WORM es un recurso nativo** (revisión de Eduard0corona/ChecadorDigital#84): así no depende de cómo el módulo de AVM traduzca una propiedad del contenedor, Bicep la valida contra el esquema del proveedor y la aserción la busca en el nivel superior de la plantilla compilada.
- **`immutabilityPolicyLocked` (false por omisión)** deja de declarar la política cuando ya está bloqueada: un PUT de ARM sobre una política bloqueada falla, y solo admite `extend` (revisión de Eduard0corona/ChecadorDigital#84). Para 8c quedan tres requisitos: el pipeline lo pone en `true` en prod solo después de comprobar el bloqueo; el stack de la cuenta WORM usa `action-on-unmanage` *detach*, para soltar la política sin intentar borrarla; y ningún `.bicepparam` lo fija (la aserción de prod lo vigila).
- **La política WORM se crea desbloqueada.** En prod la bloquea el pipeline después del despliegue (8c), porque el bloqueo es una acción de la API y no una propiedad de la plantilla.
- **La retención de 1 año de las tablas de seguridad** de Log Analytics (05 §16) va con la configuración de tablas en 8b, junto con los diagnósticos de SQL y App Service.

### Pruebas y evidencia

| Comando (job `Bicep (build, lint y PSRule)` de `ci-infra.yml`) | Resultado |
|---|---|
| `az bicep build` y `az bicep lint` de `infra/main.bicep` e `infra/anchor/main.bicep` | Sin errores. Un dominio de la nube escrito a mano en las zonas DNS privadas se detectó y se corrigió con `environment()` |
| `az bicep build-params` de los seis `.bicepparam` | Sin errores. El build y los parámetros fallan con cualquier advertencia del compilador: una propiedad desconocida en un objeto tipado (BCP037) es solo una advertencia, y los contenedores van con un tipo propio cerrado (`@sealed()`), así que una propiedad mal escrita es un error |
| `infra/tests/check_compiled.py` sobre el ARM compilado (con sus pruebas en `infra/tests/`) | La plantilla de la cuenta WORM declara en su nivel superior (con la única condición `!immutabilityPolicyLocked`, false por omisión) el recurso nativo `.../containers/immutabilityPolicies` del contenedor `anchors` con el periodo de `retentionDays`, el grupo tiene su lock `CanNotDelete` y prod cubre 10 años de calendario (≥ 3653 días) sin dar la política por bloqueada |
| PSRule for Azure sobre los seis `.bicepparam` | 1,710 reglas, 0 fallas. La primera corrida tuvo 22 fallas: se resolvieron con los NSG, Standard, la ingesta con Entra ID y las exclusiones justificadas |

## 3. Lo que falta y quién lo desbloquea

- **8b** se puede escribir y validar igual, en CI.
- **8c** necesita lo que solo el dueño puede crear:
  - el grupo de administración `mg-jornada`;
  - la suscripción `sub-jornada-nonprod`;
  - una aplicación de Entra ID con credenciales federadas de GitHub (OIDC) para los entornos `dev` y `staging`;
  - los entornos de GitHub con sus variables (`AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`).

  Con eso, `cd-infra.yml` despliega, el *what-if* corre en cada PR y se pueden cerrar el resto de los criterios de "Terminado cuando": la prueba de Azure Policy, las salidas de residencia y las alertas de presupuesto.

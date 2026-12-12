# infra/: infraestructura como código (Bicep)

Los entornos de Azure de Checador Digital, todos en **Mexico Central** (D12, PRV-030), con **Bicep** y **Azure Verified Modules** (ADR-016, 05 §18.2). Plan: BLK-F0-008 ([10 §3.1](../docs/normative/v0.4/specs/10-plan-de-implementacion.md)). Nota del bloque: [`docs/development/blk-f0-008-iac.md`](../docs/development/blk-f0-008-iac.md).

## Qué hay

| Archivo | Qué despliega | Ámbito y grupo |
|---|---|---|
| `main.bicep` | La red (VNet `10.40.0.0/16` con `snet-agw`, `snet-app` y `snet-pe`, un NSG por subred y las zonas DNS privadas), Log Analytics y Application Insights, Key Vault, la cuenta de Storage de la app, Container Registry, las identidades administradas de las apps (una por principal de SQL de 05 §4.4), Azure SQL, App Service con las tres apps y sus *slots* `staging`, Application Gateway WAF_v2 (staging y prod) y el presupuesto del grupo | `rg-jornada-{env}-mxc` |
| `anchor/main.bicep` | La cuenta WORM de los anclajes diarios (`stjornadaanchor{env}`, contenedor `anchors` y su política de inmutabilidad como recurso nativo) y el lock `CanNotDelete` del grupo | `rg-jornada-anchor-{env}-mxc`, después de `main.bicep` |
| `policy/main.bicep` | Azure Policy del grupo de administración: residencia en Mexico Central con *deny* (`global` solo para DNS y Azure Communication Services) y la línea base de seguridad (sin acceso público en SQL, Storage y Key Vault, TLS 1.2, solo Entra ID en SQL y Storage, auditoría de SQL) | `mg-jornada`, antes que los entornos |
| `modules/*.bicep` | Un módulo por pieza, sobre los módulos de AVM de `br/public:avm/res/...` | — |
| `env/*.bicepparam`, `anchor/env/*.bicepparam` | Los valores de `dev`, `staging` y `prod` | — |
| `scripts/deploy.py` | El despliegue que corre `cd-infra.yml`: inicio de sesión con OIDC, *what-if*, *deployment stacks*, la etiqueta de imágenes desplegada y el bloqueo de la política WORM en prod (pruebas en `tests/test_deploy.py`) | — |
| `bicepconfig.json` | Las reglas del linter que fallan (sin ubicaciones ni URLs escritas a mano, sin parámetros ni variables sin usar, sin secretos en salidas…) | — |
| `ps-rule.yaml` | La configuración de PSRule for Azure (residencia: solo `mexicocentral`) y sus exclusiones, cada una con su motivo | — |

Todo lo que guarda datos queda **sin acceso público** y detrás de un private endpoint:
- Key Vault, con RBAC, *soft delete* de 90 días y *purge protection* (SEC-036), y las llaves `export-signing-v{n}` que firman los manifiestos de los paquetes probatorios (EC P-256, no exportables y sin rotación automática: se rota con un nombre nuevo, [nota de BLK-F1-030](../docs/development/blk-f1-030-paquete-probatorio.md) §3);
- Storage ZRS, solo con Entra ID, sin claves compartidas, con TLS 1.2 y cifrado de infraestructura (SEC-032);
- Azure SQL, solo con Entra ID (sin usuario ni contraseña de SQL), con respaldos ZRS y PITR de 35 días: *serverless* en dev y con redundancia de zona en staging y prod (D23).

Las apps entran a todo con **identidades administradas asignadas por el usuario**, que comparten con su *slot* `staging`, y cada rol va sobre el recurso o el contenedor que la app usa (la tabla está en la [nota del bloque](../docs/development/blk-f0-008-iac.md)). En staging y prod, la única entrada de internet es **Application Gateway WAF_v2** (TLS 1.2 y 1.3, Default Rule Set 2.1 en Prevención, límite por IP y registros sin el contenido de las solicitudes), con `app.`, `id.` y `verify.` del dominio hacia los private endpoints de la Api e Identity ([ADR-IMP-001](../docs/adr/ADR-IMP-001-gateway-host-de-app-service.md)). El Worker nunca recibe tráfico. Cada grupo tiene su presupuesto mensual con avisos, y las tablas de seguridad de Log Analytics guardan un año.

Container Registry (Standard) no guarda datos personales (ADR-009), así que no lleva private endpoint, que solo ofrece el SKU Premium. Queda sin usuario administrador ni *pull* anónimo. Application Insights no acepta autenticación local: las apps envían telemetría con su identidad administrada. Cada recurso manda sus diagnósticos al workspace del entorno.

## Validar (sin credenciales de Azure)

El job `Bicep (build, lint y PSRule)` de [`.github/workflows/ci-infra.yml`](../.github/workflows/ci-infra.yml) corre en cada PR que toca `infra/`. Con la CLI de Azure y Bicep 0.49.2 se repite así:

```bash
az bicep install --version v0.49.2
```

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null && az bicep lint --file infra/main.bicep
```

Los `.bicepparam` de `infra/env/` leen variables de entorno que en `cd-infra.yml` vendrán del entorno de GitHub: el object ID del grupo administrador de Azure SQL, la etiqueta de las imágenes desplegadas, el mes de inicio del presupuesto y el correo de sus avisos. Para compilar basta un valor ficticio:

```bash
export JORNADA_SQL_ADMIN_GROUP_OBJECT_ID=00000000-0000-0000-0000-000000000000 JORNADA_IMAGE_TAG=ci JORNADA_BUDGET_START_DATE=2027-01-01 JORNADA_BUDGET_CONTACT_EMAIL=presupuesto@example.invalid
```

```bash
az bicep build-params --file infra/env/dev.bicepparam --stdout > /dev/null
```

PSRule for Azure (PowerShell 7, módulos `PSRule` 2.9.0 y `PSRule.Rules.Azure` 1.47.0):

```bash
pwsh -c "Assert-PSRule -InputPath (Get-ChildItem infra/env, infra/anchor/env -Filter *.bicepparam).FullName -Module PSRule.Rules.Azure -Option infra/ps-rule.yaml"
```

## Desplegar

Lo hace [`.github/workflows/cd-infra.yml`](../.github/workflows/cd-infra.yml) con [`infra/scripts/deploy.py`](scripts/deploy.py): *what-if* comentado en cada PR y *deployment stacks* al fusionar en `main`, con credenciales federadas de GitHub (OIDC) y sin secretos. Antes, el dueño crea la suscripción, las identidades, el grupo administrador de SQL y los entornos de GitHub, siguiendo la guía [`docs/operations/azure-bootstrap.md`](../docs/operations/azure-bootstrap.md). El orden del despliegue es:
1. las políticas de `mg-jornada` (`policy/main.bicep`), una vez: así la residencia ya niega cuando se crean los grupos;
2. el grupo `rg-jornada-{env}-mxc` y `main.bicep`, con la etiqueta de imágenes que está desplegada;
3. los usuarios contenidos de SQL (`CREATE USER … FROM EXTERNAL PROVIDER WITH OBJECT_ID`, con los object ID de la salida `databasePrincipalObjectIds`) y sus roles de `db/security/020_roles.sql`, que necesitan un camino a la red privada (pendiente, §7 de la guía);
4. el grupo `rg-jornada-anchor-{env}-mxc` y `anchor/main.bicep`;
5. en prod, el bloqueo de la política de inmutabilidad, que es una acción y no una propiedad de ARM (`deploy.py deploy --environment prod --lock-worm`, BLK-F1-034).

`nameSuffix` (hasta 2 caracteres: `stjornadaanchorstaging` ya tiene 22 de los 24 que admite Storage) existe por si un nombre global de 05 §18.2 (`kv-jornada-dev`, `stjornadadev`, `acrjornadadev`…) ya está tomado en Azure.

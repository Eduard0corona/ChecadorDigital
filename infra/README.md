# infra/: infraestructura como código (Bicep)

Los entornos de Azure de Checador Digital, todos en **Mexico Central** (D12, PRV-030), con **Bicep** y **Azure Verified Modules** (ADR-016, 05 §18.2). Plan: BLK-F0-008 ([10 §3.1](../docs/normative/v0.4/specs/10-plan-de-implementacion.md)). Nota del bloque: [`docs/development/blk-f0-008-iac.md`](../docs/development/blk-f0-008-iac.md).

## Qué hay

| Archivo | Qué despliega | Ámbito y grupo |
|---|---|---|
| `main.bicep` | La red (VNet `10.40.0.0/16` con `snet-agw`, `snet-app` y `snet-pe`, un NSG por subred y las zonas DNS privadas), Log Analytics y Application Insights, Key Vault, la cuenta de Storage de la app y Container Registry | `rg-jornada-{env}-mxc` |
| `anchor/main.bicep` | La cuenta WORM de los anclajes diarios (`stjornadaanchor{env}`, contenedor `anchors` y su política de inmutabilidad como recurso nativo) y el lock `CanNotDelete` del grupo | `rg-jornada-anchor-{env}-mxc`, después de `main.bicep` |
| `modules/*.bicep` | Un módulo por pieza, sobre los módulos de AVM de `br/public:avm/res/...` | — |
| `env/*.bicepparam`, `anchor/env/*.bicepparam` | Los valores de `dev`, `staging` y `prod` | — |
| `bicepconfig.json` | Las reglas del linter que fallan (sin ubicaciones ni URLs escritas a mano, sin parámetros ni variables sin usar, sin secretos en salidas…) | — |
| `ps-rule.yaml` | La configuración de PSRule for Azure (residencia: solo `mexicocentral`) y sus exclusiones, cada una con su motivo | — |

Todo lo que guarda datos queda **sin acceso público** y detrás de un private endpoint:
- Key Vault, con RBAC, *soft delete* de 90 días y *purge protection* (SEC-036);
- Storage ZRS, solo con Entra ID, sin claves compartidas, con TLS 1.2 y cifrado de infraestructura (SEC-032).

Container Registry (Standard) no guarda datos personales (ADR-009), así que no lleva private endpoint, que solo ofrece el SKU Premium. Queda sin usuario administrador ni *pull* anónimo. Application Insights no acepta autenticación local: las apps envían telemetría con su identidad administrada. Cada recurso manda sus diagnósticos al workspace del entorno.

## Validar (sin credenciales de Azure)

El job `Bicep (build, lint y PSRule)` de [`.github/workflows/ci-infra.yml`](../.github/workflows/ci-infra.yml) corre en cada PR que toca `infra/`. Con la CLI de Azure y Bicep 0.49.2 se repite así:

```bash
az bicep install --version v0.49.2
```

```bash
az bicep build --file infra/main.bicep --stdout > /dev/null && az bicep lint --file infra/main.bicep
```

```bash
az bicep build-params --file infra/env/dev.bicepparam --stdout > /dev/null
```

PSRule for Azure (PowerShell 7, módulos `PSRule` 2.9.0 y `PSRule.Rules.Azure` 1.47.0):

```bash
pwsh -c "Assert-PSRule -InputPath (Get-ChildItem infra/env, infra/anchor/env -Filter *.bicepparam).FullName -Module PSRule.Rules.Azure -Option infra/ps-rule.yaml"
```

## Desplegar

Necesita la suscripción `sub-jornada-nonprod` y las credenciales federadas de GitHub (OIDC) por entorno. Las crea el dueño, y el despliegue lo hará `cd-infra.yml` con *what-if* en el PR y *deployment stacks* con `denySettings` (BLK-F0-008 parte 8c). El orden es:
1. el grupo `rg-jornada-{env}-mxc` y `main.bicep`;
2. el grupo `rg-jornada-anchor-{env}-mxc` y `anchor/main.bicep`;
3. en prod, el bloqueo de la política de inmutabilidad, que es una acción y no una propiedad de ARM.

`nameSuffix` (hasta 2 caracteres: `stjornadaanchorstaging` ya tiene 22 de los 24 que admite Storage) existe por si un nombre global de 05 §18.2 (`kv-jornada-dev`, `stjornadadev`, `acrjornadadev`…) ya está tomado en Azure.

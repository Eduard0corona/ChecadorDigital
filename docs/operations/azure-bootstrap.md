# Arranque de Azure: lo que crea el dueño antes del primer despliegue

Guía de BLK-F0-008 parte 8c para que `cd-infra.yml` pueda desplegar `dev` y `staging`. El pipeline no guarda ningún secreto de Azure: cada job entra con **credenciales federadas de GitHub (OIDC)**, y cada identidad solo tiene los permisos de su trabajo. Todo va en **Mexico Central**.

Orden: Azure (§1 a §4), GitHub (§5), primer despliegue (§6). Lo que todavía no se puede hacer desde aquí está en §7.

## 1. Grupo de administración y suscripción

1. Crea el grupo de administración **`mg-jornada`** y mueve debajo la suscripción **`sub-jornada-nonprod`**. `sub-jornada-prod` llega con BLK-F1-034.
2. Registra en la suscripción los proveedores que usa la plantilla:

   ```bash
   for ns in Microsoft.Web Microsoft.Sql Microsoft.Storage Microsoft.KeyVault Microsoft.Network Microsoft.OperationalInsights Microsoft.Insights Microsoft.ContainerRegistry Microsoft.ManagedIdentity Microsoft.Consumption Microsoft.Security; do az provider register --namespace "$ns"; done
   ```

3. Crea los cuatro grupos de recursos en `mexicocentral`. El pipeline los encuentra hechos, y así cada identidad tiene permisos solo sobre los suyos:
   - `rg-jornada-dev-mxc`
   - `rg-jornada-anchor-dev-mxc`
   - `rg-jornada-staging-mxc`
   - `rg-jornada-anchor-staging-mxc`

## 2. Identidades del pipeline

Una identidad por trabajo. Pueden ser aplicaciones de Entra ID o identidades administradas asignadas por el usuario. Cada una lleva una **credencial federada** con emisor `https://token.actions.githubusercontent.com`, audiencia `api://AzureADTokenExchange` y el sujeto de la tabla:

| Identidad | Sujeto de la credencial federada | Roles |
|---|---|---|
| `jornada-github-governance` | `repo:Eduard0corona/ChecadorDigital:environment:governance` | En `mg-jornada`: *Resource Policy Contributor* y el rol propio *Jornada Despliegues* (`Microsoft.Resources/deployments/*`), porque `az deployment mg create` es un despliegue de ARM en ese ámbito y *Resource Policy Contributor* no lo permite |
| `jornada-github-dev` | `repo:Eduard0corona/ChecadorDigital:environment:dev` | En los dos grupos de dev: *Contributor*, *Azure Deployment Stack Owner*, *Role Based Access Control Administrator* (con una condición que solo le permite asignar los roles de la plantilla) y el rol propio *Jornada Candados* (`Microsoft.Authorization/locks/read` y `/write`): la plantilla crea los *locks* `CanNotDelete` de la cuenta WORM (y de Key Vault y SQL en prod), y *Contributor* no los permite |
| `jornada-github-staging` | `repo:Eduard0corona/ChecadorDigital:environment:staging` | Los mismos, en los dos grupos de staging |

**El *what-if* de los PR usa estas mismas identidades.** ARM pide para el *what-if* los mismos permisos que para el despliegue (valida la escritura de cada recurso), así que una identidad de solo lectura no sirve. Cada identidad lleva una **segunda credencial federada** para su entorno `plan-*`:
- `jornada-github-governance`: `…:environment:plan-governance`;
- `jornada-github-dev`: `…:environment:plan-dev`;
- `jornada-github-staging`: `…:environment:plan-staging`.

Esos entornos exigen tu aprobación (§5). **Aprobar un entorno `plan-*` equivale a aprobar un despliegue con el código del PR**: con `pull_request`, GitHub corre el workflow y `deploy.py` de la rama del PR, y un PR podría cambiar el paso de *what-if* por un despliegue. Antes de aprobar, revisa el diff, sobre todo `.github/workflows/` e `infra/scripts/`.

Los roles que la plantilla asigna, y que la condición debe permitir, son:
- *AcrPull*;
- *Key Vault Secrets User*, *Key Vault Crypto User* y *Key Vault Certificate User*;
- *Monitoring Metrics Publisher*;
- *Storage Blob Data Contributor* y *Storage Blob Data Reader*.

Así la identidad del pipeline no puede darse a sí misma, ni a nadie, *Owner* o *User Access Administrator*.

Los dos roles propios se definen una vez, con `mg-jornada` como ámbito asignable:

| Rol propio | Acciones | Para qué |
|---|---|---|
| *Jornada Despliegues* | `Microsoft.Resources/deployments/*` | Que `jornada-github-governance` despliegue la plantilla de políticas sin ser *Contributor* del grupo de administración |
| *Jornada Candados* | `Microsoft.Authorization/locks/read`, `Microsoft.Authorization/locks/write` | Que las identidades de despliegue creen los *locks* de la plantilla sin ser *Owner*. Sin `delete`: los stacks sueltan en lugar de borrar (`detachAll`), y quitar un lock queda para una persona |

## 3. Grupo administrador de Azure SQL

Crea en Entra ID un grupo por entorno: `grp-jornada-sql-admins-dev` y `grp-jornada-sql-admins-staging`. Es el administrador Entra del servidor: SQL no tiene usuario ni contraseña (05 §4.4).
- Miembros permanentes: ninguno.
- Break-glass: elegible con PIM y alerta (SEC-030).
- El principal que crea los usuarios contenidos y corre el migrador se agrega cuando quede resuelta §7.

Anota el **object ID** de cada grupo para la variable `JORNADA_SQL_ADMIN_GROUP_OBJECT_ID` (§5).

## 4. Dominio y certificado (staging)

- El dominio (`SUPUESTO: jornada.mx`) con los nombres `app.staging`, `id.staging` y `verify.staging`. Los registros A apuntan a la IP pública del gateway: la salida `gatewayPublicIpAddress` del despliegue.
- Un certificado TLS con esos tres nombres, como certificado **`tls-jornada`** del Key Vault `kv-jornada-staging`. Ese Key Vault no tiene acceso público, así que importarlo depende de §7.

## 5. GitHub

En **Settings → Environments** crea los entornos y, en cada uno, sus variables (Variables, no Secrets: ninguna es secreta):

| Entorno | Protección | Variables |
|---|---|---|
| `governance` | Solo la rama `main` y revisor obligatorio: el dueño | `AZURE_CLIENT_ID` (de `jornada-github-governance`), `AZURE_TENANT_ID` |
| `plan-governance`, `plan-dev`, `plan-staging` | Sin restricción de rama (el *what-if* corre sobre la rama de cada PR) y **revisor obligatorio: el dueño**, porque la identidad puede desplegar | Las mismas variables que `governance`, `dev` y `staging`, respectivamente: la misma identidad (`AZURE_CLIENT_ID`) con su segunda credencial federada. `plan-staging` lleva también `JORNADA_DEPLOY_GATEWAY` con el mismo valor que `staging`, para que el *what-if* no muestre el gateway como nuevo en cada PR |
| `dev` | Solo la rama `main` | `AZURE_CLIENT_ID` (de `jornada-github-dev`), `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `JORNADA_SQL_ADMIN_GROUP_OBJECT_ID`, `JORNADA_BUDGET_START_DATE` (AAAA-MM-01, el mes del primer despliegue), `JORNADA_BUDGET_CONTACT_EMAIL` |
| `staging` | Solo la rama `main` y revisor obligatorio: el dueño | Las mismas, de staging, más `JORNADA_DEPLOY_GATEWAY = false` hasta el paso 3 de §6 |

Al final, en **Settings → Secrets and variables → Actions → Variables**, crea la variable de repositorio **`AZURE_DEPLOY_ENABLED = true`**. Sin ella, `cd-infra.yml` no corre.

## 6. Primer despliegue

1. Corre `cd-infra.yml` a mano (**Actions → CD Infra → Run workflow** en `main`). Despliega, en orden:
   - las políticas de `mg-jornada`;
   - dev: su grupo y su cuenta WORM;
   - staging, con tu aprobación y sin gateway.
2. Comprueba que la residencia niega: `az group create --name rg-prueba-politica --location eastus` debe fallar con `jornada-rg-locations`. Es el criterio "Azure Policy niega un recurso en otra región" de BLK-F0-008.
3. Importa el certificado (§4 y §7), quita `JORNADA_DEPLOY_GATEWAY` de los entornos `staging` y `plan-staging` y vuelve a correr el workflow: crea el gateway. Registra los DNS con la IP de `gatewayPublicIpAddress`.
4. Desde entonces, cada PR que toca `infra/` pide tu aprobación para su *what-if* (políticas, dev y staging). Apruébalo solo después de revisar el diff del PR (§2): con esa aprobación corre su código. El PR recibe un comentario por ámbito, y cada fusión en `main` despliega.
5. Cada despliegue ocupa el grupo de su entorno (`jornada-azure-deploy-dev`, `jornada-azure-deploy-staging`), el mismo que usará cd-backend, y GitHub deja una sola corrida pendiente por grupo. Si una corrida aparece como cancelada o reemplazada, el entorno puede haber quedado atrás de `main`: vuelve a lanzar **CD Infra** con **Run workflow** desde `main`.
6. Desde BLK-F1-029 (parte 29i-2), la Api solo lee el contenedor `exports` (*Storage Blob Data Reader*), y el Worker es el único que escribe ahí. Un despliegue anterior le dio a la Api *Storage Blob Data Contributor* sobre ese contenedor, y el modo incremental no borra asignaciones. Si desplegaste antes, quítala a mano en cada entorno, con el `principalId` de `id-jornada-api-<entorno>` y el id del contenedor: `az role assignment delete --assignee <principalId> --role "Storage Blob Data Contributor" --scope <id del contenedor exports>`.
7. Desde BLK-F1-030 (parte 30b), la plantilla crea en el Key Vault de cada entorno la llave `export-signing-v1` (EC P-256, solo firmar y verificar, no exportable), que firma los manifiestos de los paquetes probatorios, y les da a la Api y al Worker los valores `Exports__Signing__*`. Despliega la infraestructura (**CD Infra**) antes que la imagen que trae 30b: sin esos valores ni la Api ni el Worker arrancan. No crees, borres, deshabilites ni rotes estas llaves desde el portal: una versión nueva o una llave deshabilitada deja de publicar el JWKS y detiene la firma. Rotar es un PR que agrega `export-signing-v{n+1}` y, en otro despliegue, la activa (`docs/development/blk-f1-030-paquete-probatorio.md` §3).

## 7. Pendiente: acceso a la red privada

Key Vault, Azure SQL y Storage solo aceptan conexiones por private endpoint (SEC-038), y Azure Policy niega abrirles el acceso público. Ni un runner de GitHub ni tu equipo llegan a ellos. Hace falta un camino a la VNet para cinco cosas:
- importar el certificado TLS;
- guardar los secretos de las apps (por ejemplo, la llave de seudonimización y, desde BLK-F1-009, la pimienta de los códigos de activación `Activation:CodePepper`, base64 de 32 bytes o más, la misma para `Jornada.Api` y `Jornada.Identity`, y para `Jornada.Worker` cuando el correo está encendido (`Notifications:Email:Enabled`, D58: el *worker* emite el código de cada invitación por correo, BLK-F1-009 parte 9e), y desde BLK-F1-029 la llave de los enlaces de descarga de las exportaciones `Exports:DownloadLinkKey`, base64 de 32 bytes o más, solo para `Jornada.Api`);
- crear los usuarios contenidos de SQL (`CREATE USER … FROM EXTERNAL PROVIDER WITH OBJECT_ID`, con la salida `databasePrincipalObjectIds`);
- correr `Jornada.DbMigrator` en cada despliegue (BLK-F0-009);
- publicar los mapas base en el contenedor `basemaps`: desde BLK-F1-010, los municipios del INEGI ([Marco Geoestadístico](marco-geoestadistico.md)).

Las opciones, a decidir por el dueño:
- **Jobs del pipeline dentro de la VNet** (Azure Container Instances en una subred delegada, con NAT gateway para la salida). No hay que mantener servidores, pero falta confirmar que Mexico Central admita ACI en una VNet: la documentación no lo dice, se valida con `az`.
- **Acceso de operación**: una VPN punto a sitio (VPN Gateway, desde unos US$ 140 al mes) o Azure Bastion con una VM pequeña. Sirve también para soporte y para incidentes.
- Hasta decidirlo, el primer despliegue de staging funciona sin gateway y sin usuarios de SQL. Las apps no arrancan sin su configuración, y nada de eso afecta a dev.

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
| `jornada-github-governance` | `repo:Eduard0corona/ChecadorDigital:environment:governance` | *Resource Policy Contributor* en `mg-jornada` |
| `jornada-github-plan` | `repo:Eduard0corona/ChecadorDigital:environment:plan-dev` y `…:environment:plan-staging` | *Reader* en los cuatro grupos y un rol propio con `Microsoft.Resources/deployments/whatIf/action` y `Microsoft.Resources/deployments/validate/action` |
| `jornada-github-dev` | `repo:Eduard0corona/ChecadorDigital:environment:dev` | En los dos grupos de dev: *Contributor*, *Azure Deployment Stack Owner* y *Role Based Access Control Administrator*, este último con una condición que solo le permite asignar los roles de la plantilla |
| `jornada-github-staging` | `repo:Eduard0corona/ChecadorDigital:environment:staging` | Los mismos, en los dos grupos de staging |

Los roles que la plantilla asigna, y que la condición debe permitir, son:
- *AcrPull*;
- *Key Vault Secrets User*, *Key Vault Crypto User* y *Key Vault Certificate User*;
- *Monitoring Metrics Publisher*;
- *Storage Blob Data Contributor* y *Storage Blob Data Reader*.

Así la identidad del pipeline no puede darse a sí misma, ni a nadie, *Owner* o *User Access Administrator*.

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
| `governance` | Revisor obligatorio: el dueño | `AZURE_CLIENT_ID` (de `jornada-github-governance`), `AZURE_TENANT_ID` |
| `plan-dev`, `plan-staging` | Solo la rama `main` y PR (sin revisor) | `AZURE_CLIENT_ID` (de `jornada-github-plan`), `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` y las tres `JORNADA_*` de su entorno |
| `dev` | Solo la rama `main` | `AZURE_CLIENT_ID` (de `jornada-github-dev`), `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `JORNADA_SQL_ADMIN_GROUP_OBJECT_ID`, `JORNADA_BUDGET_START_DATE` (AAAA-MM-01, el mes del primer despliegue), `JORNADA_BUDGET_CONTACT_EMAIL` |
| `staging` | Solo la rama `main` y revisor obligatorio: el dueño | Las mismas, de staging, más `JORNADA_DEPLOY_GATEWAY = false` hasta el paso 3 de §6 |

Al final, en **Settings → Secrets and variables → Actions → Variables**, crea la variable de repositorio **`AZURE_DEPLOY_ENABLED = true`**. Sin ella, `cd-infra.yml` no corre.

## 6. Primer despliegue

1. Corre `cd-infra.yml` a mano (**Actions → CD Infra → Run workflow** en `main`). Despliega, en orden:
   - las políticas de `mg-jornada`;
   - dev: su grupo y su cuenta WORM;
   - staging, con tu aprobación y sin gateway.
2. Comprueba que la residencia niega: `az group create --name rg-prueba-politica --location eastus` debe fallar con `jornada-rg-locations`. Es el criterio "Azure Policy niega un recurso en otra región" de BLK-F0-008.
3. Importa el certificado (§4 y §7), quita `JORNADA_DEPLOY_GATEWAY` del entorno `staging` y vuelve a correr el workflow: crea el gateway. Registra los DNS con la IP de `gatewayPublicIpAddress`.
4. Desde entonces, cada PR que toca `infra/` recibe el *what-if* de dev y staging como comentario, y cada fusión en `main` despliega.

## 7. Pendiente: acceso a la red privada

Key Vault, Azure SQL y Storage solo aceptan conexiones por private endpoint (SEC-038), y Azure Policy niega abrirles el acceso público. Ni un runner de GitHub ni tu equipo llegan a ellos. Hace falta un camino a la VNet para cuatro cosas:
- importar el certificado TLS;
- guardar los secretos de las apps (por ejemplo, la llave de seudonimización);
- crear los usuarios contenidos de SQL (`CREATE USER … FROM EXTERNAL PROVIDER WITH OBJECT_ID`, con la salida `databasePrincipalObjectIds`);
- correr `Jornada.DbMigrator` en cada despliegue (BLK-F0-009).

Las opciones, a decidir por el dueño:
- **Jobs del pipeline dentro de la VNet** (Azure Container Instances en una subred delegada, con NAT gateway para la salida). No hay que mantener servidores, pero falta confirmar que Mexico Central admita ACI en una VNet: la documentación no lo dice, se valida con `az`.
- **Acceso de operación**: una VPN punto a sitio (VPN Gateway, desde unos US$ 140 al mes) o Azure Bastion con una VM pequeña. Sirve también para soporte y para incidentes.
- Hasta decidirlo, el primer despliegue de staging funciona sin gateway y sin usuarios de SQL. Las apps no arrancan sin su configuración, y nada de eso afecta a dev.

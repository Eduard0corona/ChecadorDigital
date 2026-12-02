// dev: integración continua de main (05 §18.1). Sin locks: se puede recrear.
using '../main.bicep'

param environmentName = 'dev'
param logDailyQuotaGb = '0.5'
param protectFromDeletion = false

// Sin WAF ni zonas (05 §18.1): una instancia P0v3, SQL serverless con pausa automática y las apps con su dominio público.
param sqlServerless = true
param sqlZoneRedundant = false
param appServiceSkuName = 'P0v3'
param appServiceInstanceCount = 1
param appServiceZoneRedundant = false
param appsPrivateIngress = false

// Del entorno de GitHub (cd-infra.yml, BLK-F0-008 parte 8c): el grupo administrador de SQL y la etiqueta desplegada.
param sqlAdministratorGroupObjectId = readEnvironmentVariable('JORNADA_SQL_ADMIN_GROUP_OBJECT_ID')
param imageTag = readEnvironmentVariable('JORNADA_IMAGE_TAG')

// Sin WAF (05 §18.1): las apps reciben por su dominio público de App Service.
param deployGateway = false

// Presupuesto del grupo (RP-04) y sus avisos: la fecha de inicio y los correos llegan del entorno de GitHub (cd-infra.yml,
// BLK-F0-008 parte 8c); los correos nunca van en el repositorio.
param monthlyBudget = 200
param budgetStartDate = readEnvironmentVariable('JORNADA_BUDGET_START_DATE')
param budgetContactEmails = empty(readEnvironmentVariable('JORNADA_BUDGET_CONTACT_EMAIL', ''))
  ? []
  : [readEnvironmentVariable('JORNADA_BUDGET_CONTACT_EMAIL', '')]

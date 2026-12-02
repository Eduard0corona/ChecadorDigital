// staging: topología de prod a menor escala, solo datos sintéticos (05 §18.1, SEC-053). Se puede apagar fuera de
// ventanas de pruebas.
using '../main.bicep'

param environmentName = 'staging'
param logDailyQuotaGb = '1'
param protectFromDeletion = false

// Topología de prod (05 §18.1, D23, ADR-009): SQL General Purpose con redundancia de zona, 2 × P1v3 con redundancia de
// zona (05 §21) y las apps detrás de Application Gateway, solo por private endpoint.
param sqlServerless = false
param sqlZoneRedundant = true
param appServiceSkuName = 'P1v3'
param appServiceInstanceCount = 2
param appServiceZoneRedundant = true
param appsPrivateIngress = true

// Del entorno de GitHub (cd-infra.yml, BLK-F0-008 parte 8c): el grupo administrador de SQL y la etiqueta desplegada.
param sqlAdministratorGroupObjectId = readEnvironmentVariable('JORNADA_SQL_ADMIN_GROUP_OBJECT_ID')
param imageTag = readEnvironmentVariable('JORNADA_IMAGE_TAG')

metadata name = 'Checador Digital: entorno'
metadata description = 'Los recursos de un entorno en su grupo rg-jornada-{env}-mxc (05 §18.1-§18.3, ADR-016). La cuenta WORM va aparte, en anchor/main.bicep. BLK-F0-008 partes 8a y 8b-1: red, monitoreo, Key Vault, Storage, Container Registry, identidades, Azure SQL y App Service; Application Gateway y los presupuestos llegan en la parte 8b-2.'

targetScope = 'resourceGroup'

@description('Entorno.')
@allowed([
  'dev'
  'staging'
  'prod'
])
param environmentName string

@description('Región: solo Mexico Central (D12, PRV-030).')
@allowed([
  'mexicocentral'
])
param location string = 'mexicocentral'

@description('Sufijo opcional para los nombres globalmente únicos (Key Vault, Storage, Container Registry), por si el nombre de 05 §18.2 ya está tomado en Azure. Hasta 2 caracteres: stjornadaanchorstaging ya usa 22 de los 24 de Storage.')
@maxLength(2)
param nameSuffix string = ''

@description('Espacio de direcciones de la VNet (05 §18.3).')
param vnetAddressPrefix string = '10.40.0.0/16'

@description('Límite diario de ingesta de Log Analytics en GB (05 §16, RT-11).')
param logDailyQuotaGb string

@description('Retención interactiva de Log Analytics y Application Insights en días (05 §16).')
param logRetentionInDays int = 90

@description('Si los recursos críticos llevan lock CanNotDelete (prod). El deployment stack agrega sus denySettings en cada entorno (BLK-F0-008 parte 8c).')
param protectFromDeletion bool

@description('Object ID del grupo de Entra ID administrador de Azure SQL: el principal del pipeline (crea los usuarios contenidos de 05 §4.4 y corre el migrador) y break-glass con PIM (SEC-030). Lo crea el dueño; llega por la variable de entorno JORNADA_SQL_ADMIN_GROUP_OBJECT_ID.')
param sqlAdministratorGroupObjectId string

@description('Nombre del mismo grupo.')
param sqlAdministratorGroupName string = 'grp-jornada-sql-admins-${environmentName}'

@description('Si la base es General Purpose serverless con pausa automática (dev, 05 §18.1).')
param sqlServerless bool

@description('Si la base tiene redundancia de zona (staging y prod, D23).')
param sqlZoneRedundant bool

@description('vCores de la base (05 §21: 2 en el piloto).')
@minValue(2)
param sqlVCores int = 2

@description('SKU del plan de App Service (05 §18.1, §21).')
param appServiceSkuName string

@description('Instancias del plan: 1 en dev, al menos 2 con redundancia de zona.')
@minValue(1)
param appServiceInstanceCount int

@description('Si el plan de App Service tiene redundancia de zona (staging y prod, ADR-009).')
param appServiceZoneRedundant bool

@description('Si Jornada.Api y Jornada.Identity reciben solo por private endpoint, detrás de Application Gateway (staging y prod, 05 §18.3).')
param appsPrivateIngress bool

@description('Etiqueta de las imágenes de las tres apps: la que cd-backend desplegó (BLK-F0-009). Sin valor por omisión, para que un despliegue de la infraestructura no cambie la versión de las apps; llega por la variable de entorno JORNADA_IMAGE_TAG.')
param imageTag string

@description('Etiquetas comunes de los recursos.')
param tags object = {}

var allTags = union(tags, {
  app: 'jornada'
  environment: environmentName
  managedBy: 'bicep'
  dataResidency: 'mexicocentral'
})

// Una identidad por principal de base de datos (05 §4.4), compartida por cada app y su slot staging.
module identities 'modules/identities.bicep' = {
  name: 'identities-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    tags: allTags
  }
}

var ids = identities.outputs.identities

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    retentionInDays: logRetentionInDays
    dailyQuotaGb: logDailyQuotaGb
    appInsightsRoleAssignments: [
      {
        principalId: ids.api.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Monitoring Metrics Publisher'
      }
      {
        principalId: ids.identity.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Monitoring Metrics Publisher'
      }
      {
        principalId: ids.worker.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Monitoring Metrics Publisher'
      }
    ]
    tags: allTags
  }
}

module network 'modules/network.bicep' = {
  name: 'network-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    addressPrefix: vnetAddressPrefix
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    tags: allTags
  }
}

module keyVault 'modules/keyvault.bicep' = {
  name: 'keyvault-${environmentName}'
  params: {
    name: 'kv-jornada-${environmentName}${nameSuffix}'
    location: location
    privateEndpointSubnetResourceId: network.outputs.privateEndpointSubnetResourceId
    privateDnsZoneResourceId: network.outputs.privateDnsZoneResourceIds.vault
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    protectFromDeletion: protectFromDeletion
    // Las tres apps leen secretos (referencias de configuración); Api y Worker usan las KEK por tenant y la llave de firma
    // de exportaciones sin exportarlas (08); Identity lee sus certificados de OpenIddict.
    roleAssignments: [
      {
        principalId: ids.api.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Key Vault Secrets User'
      }
      {
        principalId: ids.api.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Key Vault Crypto User'
      }
      {
        principalId: ids.identity.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Key Vault Secrets User'
      }
      {
        principalId: ids.identity.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Key Vault Certificate User'
      }
      {
        principalId: ids.worker.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Key Vault Secrets User'
      }
      {
        principalId: ids.worker.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'Key Vault Crypto User'
      }
    ]
    tags: allTags
  }
}

// Escriben la Api (selfies, adjuntos, importaciones) y el Worker (exportaciones, retención y tzdb); los roles van por
// contenedor, no sobre la cuenta.
var blobWriters = [
  {
    principalId: ids.api.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionIdOrName: 'Storage Blob Data Contributor'
  }
  {
    principalId: ids.worker.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionIdOrName: 'Storage Blob Data Contributor'
  }
]

// La cuenta de la app (05 §13.5): nombres de blob con UUID aleatorio, sin datos personales en nombres ni metadatos.
module storage 'modules/storage.bicep' = {
  name: 'storage-${environmentName}'
  params: {
    name: 'stjornada${environmentName}${nameSuffix}'
    location: location
    containers: [
      {
        name: 'selfies'
        publicAccess: 'None'
        roleAssignments: blobWriters
      }
      {
        name: 'attachments'
        publicAccess: 'None'
        roleAssignments: blobWriters
      }
      {
        name: 'exports'
        publicAccess: 'None'
        roleAssignments: blobWriters
      }
      {
        name: 'imports'
        publicAccess: 'None'
        roleAssignments: blobWriters
      }
      {
        // TzdbUpdateJob (Worker) la publica y cada instancia la carga al iniciar (05 §12).
        name: 'tzdb'
        publicAccess: 'None'
        roleAssignments: [
          {
            principalId: ids.worker.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Contributor'
          }
          {
            principalId: ids.api.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Reader'
          }
          {
            principalId: ids.identity.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Reader'
          }
        ]
      }
      {
        // Los mapas base los publica operación, no las apps; la Api solo los sirve.
        name: 'basemaps'
        publicAccess: 'None'
        roleAssignments: [
          {
            principalId: ids.api.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Reader'
          }
        ]
      }
    ]
    softDeleteDays: 7
    privateEndpointSubnetResourceId: network.outputs.privateEndpointSubnetResourceId
    privateDnsZoneResourceId: network.outputs.privateDnsZoneResourceIds.blob
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    tags: allTags
  }
}

module registry 'modules/registry.bicep' = {
  name: 'registry-${environmentName}'
  params: {
    name: 'acrjornada${environmentName}${nameSuffix}'
    location: location
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    roleAssignments: [
      {
        principalId: ids.api.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'AcrPull'
      }
      {
        principalId: ids.identity.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'AcrPull'
      }
      {
        principalId: ids.worker.principalId
        principalType: 'ServicePrincipal'
        roleDefinitionIdOrName: 'AcrPull'
      }
    ]
    tags: allTags
  }
}

module sql 'modules/sql.bicep' = {
  name: 'sql-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    serverless: sqlServerless
    zoneRedundant: sqlZoneRedundant
    vCores: sqlVCores
    administratorGroupName: sqlAdministratorGroupName
    administratorGroupObjectId: sqlAdministratorGroupObjectId
    privateEndpointSubnetResourceId: network.outputs.privateEndpointSubnetResourceId
    privateDnsZoneResourceId: network.outputs.privateDnsZoneResourceIds.sql
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    protectFromDeletion: protectFromDeletion
    tags: allTags
  }
}

module appService 'modules/appservice.bicep' = {
  name: 'appservice-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    skuName: appServiceSkuName
    instanceCount: appServiceInstanceCount
    zoneRedundant: appServiceZoneRedundant
    privateIngress: appsPrivateIngress
    appSubnetResourceId: network.outputs.appSubnetResourceId
    privateEndpointSubnetResourceId: network.outputs.privateEndpointSubnetResourceId
    privateDnsZoneResourceId: network.outputs.privateDnsZoneResourceIds.sites
    registryLoginServer: registry.outputs.loginServer
    imageTag: imageTag
    identities: ids
    sqlServerName: sql.outputs.serverName
    sqlDatabaseName: sql.outputs.databaseName
    applicationInsightsResourceId: monitoring.outputs.appInsightsResourceId
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    tags: allTags
  }
}

@description('El workspace de Log Analytics.')
output workspaceResourceId string = monitoring.outputs.workspaceResourceId

@description('La VNet.')
output virtualNetworkResourceId string = network.outputs.virtualNetworkResourceId

@description('El Key Vault.')
output keyVaultResourceId string = keyVault.outputs.resourceId

@description('La cuenta de Storage de la app.')
output storageResourceId string = storage.outputs.resourceId

@description('El servidor de inicio de sesión de Container Registry.')
output registryLoginServer string = registry.outputs.loginServer

@description('El servidor de Azure SQL.')
output sqlServerResourceId string = sql.outputs.serverResourceId

@description('Las apps de App Service (api, id y worker).')
output siteNames string[] = appService.outputs.siteNames

// Para el script que crea los usuarios contenidos de SQL con CREATE USER … FROM EXTERNAL PROVIDER WITH OBJECT_ID (05 §4.4,
// BLK-F0-008 parte 8c). Son identificadores, no secretos.
@description('El object ID de cada identidad, por principal de base de datos.')
output databasePrincipalObjectIds object = {
  jornada_api: ids.api.principalId
  jornada_identity: ids.identity.principalId
  jornada_worker: ids.worker.principalId
  jornada_retention: ids.retention.principalId
  jornada_reader: ids.reader.principalId
}

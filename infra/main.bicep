metadata name = 'Checador Digital: entorno'
metadata description = 'Los recursos de un entorno en su grupo rg-jornada-{env}-mxc (05 §18.1-§18.3, ADR-016). La cuenta WORM va aparte, en anchor/main.bicep. BLK-F0-008 partes 8a, 8b-1 y 8b-2: red, monitoreo, Key Vault, Storage, Container Registry, identidades, Azure SQL, App Service, Application Gateway WAF_v2 (staging y prod) y el presupuesto del grupo.'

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

@description('Etiqueta del slot staging de las tres apps, que puede ser otra (la versión anterior después de un swap, o la nueva durante un despliegue). Llega por la variable de entorno JORNADA_STAGING_IMAGE_TAG.')
param stagingImageTag string

@description('Retención total de las tablas de seguridad de Log Analytics en días (05 §16 y 08, D13: 1 año).')
param logSecurityRetentionInDays int = 365

@description('Si el entorno tiene Application Gateway WAF_v2 como entrada (staging y prod; dev no tiene WAF, 05 §18.1).')
param deployGateway bool

@description('El dominio público del entorno, para los listeners app., id. y verify. (05 §18.3, SUPUESTO: jornada.mx). Solo con Application Gateway.')
param publicDomain string = ''

@description('El nombre del certificado TLS en el Key Vault del entorno (un certificado con app., id. y verify. del dominio). Lo crea o importa el dueño antes del despliegue (BLK-F0-008 parte 8c).')
param tlsCertificateName string = 'tls-jornada'

@description('Solicitudes por minuto por IP antes de que el WAF bloquee (SEC-027, SEC-055).')
param gatewayRateLimitPerMinute int = 2000

@description('Instancias máximas del autoescalado de Application Gateway (mínimo 2, con redundancia de zona).')
param gatewayMaxCapacity int = 10

@description('El presupuesto mensual del grupo, en la moneda de facturación (05 §21, RP-04).')
@minValue(1)
param monthlyBudget int

@description('El primer día del mes desde el que cuenta el presupuesto (AAAA-MM-01, el mes del primer despliegue). Fijo, para que el what-if no cambie cada mes; llega por la variable de entorno JORNADA_BUDGET_START_DATE.')
@minLength(10)
@maxLength(10)
param budgetStartDate string

@description('Correos que reciben los avisos del presupuesto, además de los Owner del grupo: la API exige al menos uno por aviso en un grupo de recursos (los roles solos no bastan). Llegan por la variable de entorno JORNADA_BUDGET_CONTACT_EMAIL, nunca en el repositorio.')
@minLength(1)
param budgetContactEmails string[]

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
    securityRetentionInDays: logSecurityRetentionInDays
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

// La identidad con la que Application Gateway lee su certificado TLS de Key Vault.
module gatewayIdentity 'br/public:avm/res/managed-identity/user-assigned-identity:0.6.0' = if (deployGateway) {
  name: 'id-jornada-agw-${environmentName}'
  params: {
    name: 'id-jornada-agw-${environmentName}'
    location: location
    tags: allTags
  }
}

// Las llaves que firman los manifiestos de los paquetes probatorios (jornada-signature/v1, ADR-IMP-011; BLK-F1-030 parte 30b): una
// por kid, EC P-256 y con una sola versión en Key Vault. El Worker firma con la activa y la Api publica todas en
// /.well-known/jwks.json. Rotar (docs/development/blk-f1-030-paquete-probatorio.md §3): agregar export-signing-v{n+1} a la lista y
// desplegar; después, en otro despliegue, hacerla la activa. Ninguna sale de la lista ni se borra: los paquetes que firmó se siguen
// verificando con ella.
var exportSigningKids = [
  'export-signing-v1'
]

var exportSigningActiveKid = 'export-signing-v1'

module keyVault 'modules/keyvault.bicep' = {
  name: 'keyvault-${environmentName}'
  params: {
    name: 'kv-jornada-${environmentName}${nameSuffix}'
    location: location
    privateEndpointSubnetResourceId: network.outputs.privateEndpointSubnetResourceId
    privateDnsZoneResourceId: network.outputs.privateDnsZoneResourceIds.vault
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    protectFromDeletion: protectFromDeletion
    exportSigningKids: exportSigningKids
    // Las tres apps leen secretos (referencias de configuración); Api y Worker usan las KEK por tenant sin exportarlas (08);
    // Identity lee sus certificados de OpenIddict; Application Gateway lee el certificado TLS. Key Vault Crypto User también
    // cubre las llaves de firma de los manifiestos: el Worker firma (keys/sign) y la Api solo lee su parte pública (keys/read)
    // para /.well-known/jwks.json. El rol no da keys/create ni keys/delete, y la llave no es exportable.
    roleAssignments: concat([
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
    ], deployGateway
      ? [
          {
            principalId: gatewayIdentity!.outputs.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Key Vault Secrets User'
          }
        ]
      : [])
    tags: allTags
  }
}

// Escriben la Api (selfies, adjuntos, importaciones) y el Worker (retención y tzdb); los roles van por contenedor, no sobre
// la cuenta. Las exportaciones tienen los suyos.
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
        // El Worker genera los archivos de cada exportación (05 §11.4, BLK-F1-029 parte 29g-2); la Api solo los lee para su
        // descarga en stream (parte 29i-2). SUPUESTO: un despliegue anterior le dio Contributor a la Api; ese rol se quita a
        // mano (el modo incremental no borra asignaciones, docs/operations/azure-bootstrap.md §6).
        name: 'exports'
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
        ]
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
        // Los mapas base los publica operación, no las apps; la Api solo los sirve y el Worker carga de ahí los municipios del
        // Marco Geoestadístico (MunicipalitiesJob, BLK-F1-010 parte 10c-3).
        name: 'basemaps'
        publicAccess: 'None'
        roleAssignments: [
          {
            principalId: ids.api.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Reader'
          }
          {
            principalId: ids.worker.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Reader'
          }
        ]
      }
    ]
    // El respaldo de la limpieza diaria del Worker (ExpiredExportsJob, BLK-F1-029 parte 29i-3): cada archivo de una exportación
    // vale 7 días desde que se escribe (05 §11.4), y el día 8 la plataforma borra lo que quedó (un tenant fuera de operación,
    // una corrida fallida, los archivos de una generación fallida). Nunca antes: el blob se crea antes de que la exportación
    // se complete, así que a los 7 días de creado su enlace aún podría abrir.
    deleteAfterRules: [
      {
        name: 'exports-8-days'
        container: 'exports'
        deleteAfterDays: 8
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
    stagingImageTag: stagingImageTag
    identities: ids
    sqlServerName: sql.outputs.serverName
    sqlDatabaseName: sql.outputs.databaseName
    applicationInsightsResourceId: monitoring.outputs.appInsightsResourceId
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    keyVaultUri: keyVault.outputs.uri
    exportSigningKids: exportSigningKids
    exportSigningActiveKid: exportSigningActiveKid
    tzdbContainerUri: '${storage.outputs.blobEndpoint}tzdb'
    basemapsContainerUri: '${storage.outputs.blobEndpoint}basemaps'
    exportsContainerUri: '${storage.outputs.blobEndpoint}exports'
    importsContainerUri: '${storage.outputs.blobEndpoint}imports'
    // La cuenta WORM se despliega después, en su propio grupo y stack (infra/anchor/main.bicep): aquí solo se nombra, con el mismo nombre que allá.
    anchorsContainerUri: 'https://stjornadaanchor${environmentName}${nameSuffix}.blob.${environment().suffixes.storage}/anchors'
    gatewaySubnetAddressPrefix: deployGateway ? network.outputs.gatewaySubnetAddressPrefix : ''
    tags: allTags
  }
}

// La única entrada de internet en staging y prod (05 §18.3, ADR-009, ADR-IMP-001). Depende del rol de Key Vault de su
// identidad, que llega con el módulo de Key Vault.
module gateway 'modules/gateway.bicep' = if (deployGateway) {
  name: 'gateway-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    subnetResourceId: network.outputs.gatewaySubnetResourceId
    publicDomain: publicDomain
    tlsCertificateUri: '${keyVault.outputs.uri}secrets/${tlsCertificateName}'
    identityResourceId: gatewayIdentity!.outputs.resourceId
    apiBackendHost: appService.outputs.apiHostName
    identityBackendHost: appService.outputs.identityHostName
    rateLimitPerMinute: gatewayRateLimitPerMinute
    minCapacity: 2
    maxCapacity: gatewayMaxCapacity
    workspaceResourceId: monitoring.outputs.workspaceResourceId
    tags: allTags
  }
}

// El presupuesto del grupo (RP-04): avisos al 80 %, al 100 % y al 120 % del gasto real (el disparador de RP-04 es pasar
// el presupuesto en 20 %) y al 100 % del pronóstico. Los reciben los correos de la variable de entorno (al menos uno) y
// los Owner del grupo.
var budgetNotifications = {
  actual80: {
    threshold: 80
    thresholdType: 'Actual'
  }
  actual100: {
    threshold: 100
    thresholdType: 'Actual'
  }
  actual120: {
    threshold: 120
    thresholdType: 'Actual'
  }
  forecast100: {
    threshold: 100
    thresholdType: 'Forecasted'
  }
}

resource budget 'Microsoft.Consumption/budgets@2023-11-01' = {
  name: 'budget-jornada-${environmentName}'
  properties: {
    category: 'Cost'
    amount: monthlyBudget
    timeGrain: 'Monthly'
    timePeriod: {
      startDate: '${budgetStartDate}T00:00:00Z'
    }
    notifications: toObject(
      items(budgetNotifications),
      entry => entry.key,
      entry => {
        enabled: true
        operator: 'GreaterThanOrEqualTo'
        threshold: entry.value.threshold
        thresholdType: entry.value.thresholdType
        contactRoles: [
          'Owner'
        ]
        contactEmails: budgetContactEmails
      }
    )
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

@description('La IP pública de Application Gateway, para los registros DNS de app., id. y verify. (vacía sin gateway).')
output gatewayPublicIpAddress string = deployGateway ? gateway!.outputs.publicIpAddress : ''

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

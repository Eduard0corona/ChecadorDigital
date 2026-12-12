metadata name = 'Checador Digital: anclaje WORM'
metadata description = 'La cuenta WORM de los anclajes diarios en su propio grupo rg-jornada-anchor-{env}-mxc, con lock CanNotDelete y su propio deployment stack (ADR-003, 05 §5.6, ADR-016). Se despliega después de main.bicep, del que usa la subred de private endpoints, la zona DNS de blob, el workspace y las identidades del Worker y la Api.'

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

@description('El mismo sufijo de nombres globalmente únicos que main.bicep.')
@maxLength(2)
param nameSuffix string = ''

@description('El grupo de recursos del entorno (main.bicep).')
param environmentResourceGroupName string = 'rg-jornada-${environmentName}-mxc'

@description('Días de la política de inmutabilidad del contenedor anchors: 10 años en prod (3653 días, ADR-003); 1 día en dev y staging. Azure acepta de 1 a 146,000.')
@minValue(1)
@maxValue(146000)
param retentionDays int

@description('true cuando la política de inmutabilidad ya está bloqueada (prod, BLK-F0-008 parte 8c). Una política bloqueada no acepta otro PUT de ARM, solo la acción extend, así que la plantilla deja de declararla y la política sigue intacta. Lo pasa el pipeline (infra/scripts/deploy.py, variable JORNADA_WORM_POLICY_LOCKED) solo después de comprobar en Azure que está bloqueada; sin ella, false.')
param immutabilityPolicyLocked bool = false

@description('Etiquetas comunes de los recursos.')
param tags object = {}

var allTags = union(tags, {
  app: 'jornada'
  environment: environmentName
  managedBy: 'bicep'
  dataResidency: 'mexicocentral'
  purpose: 'worm-anchors'
})

resource virtualNetwork 'Microsoft.Network/virtualNetworks@2024-05-01' existing = {
  name: 'vnet-jornada-${environmentName}'
  scope: resourceGroup(environmentResourceGroupName)
}

resource privateEndpointSubnet 'Microsoft.Network/virtualNetworks/subnets@2024-05-01' existing = {
  parent: virtualNetwork
  name: 'snet-pe'
}

resource blobZone 'Microsoft.Network/privateDnsZones@2024-06-01' existing = {
  name: 'privatelink.blob.${environment().suffixes.storage}'
  scope: resourceGroup(environmentResourceGroupName)
}

resource workspace 'Microsoft.OperationalInsights/workspaces@2023-09-01' existing = {
  name: 'log-jornada-${environmentName}'
  scope: resourceGroup(environmentResourceGroupName)
}

// Las identidades del Worker (escribe) y de la Api (lee, 05 §2), del grupo del entorno (modules/identities.bicep).
resource workerIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' existing = {
  name: 'id-jornada-worker-${environmentName}'
  scope: resourceGroup(environmentResourceGroupName)
}

resource apiIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' existing = {
  name: 'id-jornada-api-${environmentName}'
  scope: resourceGroup(environmentResourceGroupName)
}

// El grupo entero no se puede borrar (05 §5.6). El deployment stack agrega denySettings (BLK-F0-008 parte 8c).
resource groupLock 'Microsoft.Authorization/locks@2020-05-01' = {
  name: 'jornada-anchor-no-delete'
  properties: {
    level: 'CanNotDelete'
    notes: 'Anclajes WORM diarios de la cadena de hashes (ADR-003): nunca se borran.'
  }
}

var accountName = 'stjornadaanchor${environmentName}${nameSuffix}'

// La cuenta y el contenedor, con el mismo módulo endurecido que la cuenta de la app. El soft delete queda activo antes
// de la política (05 §5.6).
module account '../modules/storage.bicep' = {
  name: 'storage-anchor-${environmentName}'
  params: {
    name: accountName
    location: location
    containers: [
      {
        name: 'anchors'
        publicAccess: 'None'
        // Solo el Worker escribe; el DBA y los operadores no tienen rol de escritura (05 §5.6, ADR-003). La Api lee los
        // anclajes para la verificación pública.
        roleAssignments: [
          {
            principalId: workerIdentity.properties.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Contributor'
          }
          {
            principalId: apiIdentity.properties.principalId
            principalType: 'ServicePrincipal'
            roleDefinitionIdOrName: 'Storage Blob Data Reader'
          }
        ]
      }
    ]
    softDeleteDays: 7
    privateEndpointSubnetResourceId: privateEndpointSubnet.id
    privateDnsZoneResourceId: blobZone.id
    workspaceResourceId: workspace.id
    tags: allTags
  }
}

resource storageAccount 'Microsoft.Storage/storageAccounts@2025-01-01' existing = {
  name: accountName
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2025-01-01' existing = {
  parent: storageAccount
  name: 'default'
}

resource anchorsContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-01-01' existing = {
  parent: blobService
  name: 'anchors'
}

// La política de inmutabilidad por tiempo del contenedor anchors, como recurso nativo: Bicep revisa sus propiedades
// contra el esquema del proveedor, sin depender de cómo un módulo intermedio las traduzca, y ci-infra.yml afirma que
// está en la plantilla compilada. Se crea desbloqueada: en prod la bloquea el pipeline después del despliegue
// (BLK-F0-008 parte 8c), porque el bloqueo es una acción y no una propiedad de ARM. Ya bloqueada, ARM no puede volver a
// mandarla (solo se extiende), así que deja de declararse; el stack la suelta sin borrarla (action-on-unmanage
// detach, 8c), y una política bloqueada tampoco se puede borrar.
resource anchorsImmutability 'Microsoft.Storage/storageAccounts/blobServices/containers/immutabilityPolicies@2025-01-01' = if (!immutabilityPolicyLocked) {
  parent: anchorsContainer
  name: 'default'
  properties: {
    immutabilityPeriodSinceCreationInDays: retentionDays
    allowProtectedAppendWrites: false
  }
  dependsOn: [
    account
  ]
}

@description('La cuenta WORM.')
output storageResourceId string = account.outputs.resourceId

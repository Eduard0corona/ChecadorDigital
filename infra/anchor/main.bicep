metadata name = 'Checador Digital: anclaje WORM'
metadata description = 'La cuenta WORM de los anclajes diarios en su propio grupo rg-jornada-anchor-{env}-mxc, con lock CanNotDelete y su propio deployment stack (ADR-003, 05 §5.6, ADR-016). Se despliega después de main.bicep, del que usa la subred de private endpoints, la zona DNS de blob y el workspace.'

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
@maxLength(4)
param nameSuffix string = ''

@description('El grupo de recursos del entorno (main.bicep).')
param environmentResourceGroupName string = 'rg-jornada-${environmentName}-mxc'

@description('Días de la política de inmutabilidad del contenedor anchors: 10 años en prod (3653 días, ADR-003); 1 día en dev y staging. Azure acepta de 1 a 146,000.')
@minValue(1)
@maxValue(146000)
param retentionDays int

@description('Identidad que escribe los anclajes (la del Worker, BLK-F0-008 parte 8b). Vacía: nadie tiene rol de escritura todavía.')
param writerPrincipalId string = ''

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

// El grupo entero no se puede borrar (05 §5.6). El deployment stack agrega denySettings (BLK-F0-008 parte 8c).
resource groupLock 'Microsoft.Authorization/locks@2020-05-01' = {
  name: 'jornada-anchor-no-delete'
  properties: {
    level: 'CanNotDelete'
    notes: 'Anclajes WORM diarios de la cadena de hashes (ADR-003): nunca se borran.'
  }
}

// El soft delete queda activo antes de la política (05 §5.6). La política se crea desbloqueada: en prod la bloquea el
// pipeline después del despliegue (BLK-F0-008 parte 8c), porque el bloqueo es una acción y no una propiedad de ARM.
module account '../modules/storage.bicep' = {
  name: 'storage-anchor-${environmentName}'
  params: {
    name: 'stjornadaanchor${environmentName}${nameSuffix}'
    location: location
    containers: [
      {
        name: 'anchors'
        publicAccess: 'None'
        immutabilityPolicy: {
          immutabilityPeriodSinceCreationInDays: retentionDays
          allowProtectedAppendWrites: false
        }
        // Solo el Worker escribe; el DBA y los operadores no tienen rol de escritura (ADR-003).
        roleAssignments: empty(writerPrincipalId)
          ? []
          : [
              {
                principalId: writerPrincipalId
                principalType: 'ServicePrincipal'
                roleDefinitionIdOrName: 'Storage Blob Data Contributor'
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

@description('La cuenta WORM.')
output storageResourceId string = account.outputs.resourceId

metadata name = 'Checador Digital: entorno'
metadata description = 'Los recursos de un entorno en su grupo rg-jornada-{env}-mxc (05 §18.1-§18.3, ADR-016). La cuenta WORM va aparte, en anchor/main.bicep. BLK-F0-008 parte 8a: red, monitoreo, Key Vault, Storage y Container Registry; SQL, App Service y Application Gateway llegan en la parte 8b.'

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

@description('Sufijo opcional para los nombres globalmente únicos (Key Vault, Storage, Container Registry), por si el nombre de 05 §18.2 ya está tomado en Azure.')
@maxLength(4)
param nameSuffix string = ''

@description('Espacio de direcciones de la VNet (05 §18.3).')
param vnetAddressPrefix string = '10.40.0.0/16'

@description('Límite diario de ingesta de Log Analytics en GB (05 §16, RT-11).')
param logDailyQuotaGb string

@description('Retención interactiva de Log Analytics y Application Insights en días (05 §16).')
param logRetentionInDays int = 90

@description('SKU de Container Registry (05 §21).')
@allowed([
  'Basic'
  'Standard'
])
param registrySku string

@description('Si los recursos críticos llevan lock CanNotDelete (prod). El deployment stack agrega sus denySettings en cada entorno (BLK-F0-008 parte 8c).')
param protectFromDeletion bool

@description('Etiquetas comunes de los recursos.')
param tags object = {}

var allTags = union(tags, {
  app: 'jornada'
  environment: environmentName
  managedBy: 'bicep'
  dataResidency: 'mexicocentral'
})

module monitoring 'modules/monitoring.bicep' = {
  name: 'monitoring-${environmentName}'
  params: {
    environmentName: environmentName
    location: location
    retentionInDays: logRetentionInDays
    dailyQuotaGb: logDailyQuotaGb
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
    tags: allTags
  }
}

// La cuenta de la app (05 §13.5): nombres de blob con UUID aleatorio, sin datos personales en nombres ni metadatos.
module storage 'modules/storage.bicep' = {
  name: 'storage-${environmentName}'
  params: {
    name: 'stjornada${environmentName}${nameSuffix}'
    location: location
    containers: [
      for container in [
        'selfies'
        'attachments'
        'exports'
        'imports'
        'tzdb'
        'basemaps'
      ]: {
        name: container
        publicAccess: 'None'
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
    sku: registrySku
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

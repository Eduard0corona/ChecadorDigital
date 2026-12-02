metadata description = 'VNet del entorno y zonas DNS privadas de los private endpoints (05 §18.3, SEC-038).'

@description('Entorno: dev, staging o prod.')
param environmentName string

@description('Región del entorno.')
param location string

@description('Espacio de direcciones de la VNet (05 §18.3: 10.40.0.0/16).')
param addressPrefix string

@description('Workspace de Log Analytics que recibe los diagnósticos.')
param workspaceResourceId string

@description('Etiquetas de los recursos.')
param tags object

// Una zona por servicio con private endpoint (05 §18.3), en este orden: las salidas las toman por índice. Las zonas DNS
// privadas son recursos globales: guardan nombres de registros, no datos.
var privateDnsZones = [
  'privatelink${environment().suffixes.sqlServerHostname}' // privatelink.database.windows.net
  'privatelink.blob.${environment().suffixes.storage}' // privatelink.blob.core.windows.net
  'privatelink.vaultcore.azure.net'
  'privatelink.azurewebsites.net'
]

module virtualNetwork 'br/public:avm/res/network/virtual-network:0.10.2' = {
  name: 'vnet-jornada-${environmentName}'
  params: {
    name: 'vnet-jornada-${environmentName}'
    location: location
    addressPrefixes: [
      addressPrefix
    ]
    subnets: [
      {
        // Application Gateway WAF_v2 (staging y prod, BLK-F0-008 parte 8b).
        name: 'snet-agw'
        addressPrefix: cidrSubnet(addressPrefix, 24, 0)
      }
      {
        // Integración de VNet de salida de App Service.
        name: 'snet-app'
        addressPrefix: cidrSubnet(addressPrefix, 24, 1)
        delegation: 'Microsoft.Web/serverFarms'
      }
      {
        // Private endpoints de SQL, Storage, Key Vault y las apps.
        name: 'snet-pe'
        addressPrefix: cidrSubnet(addressPrefix, 24, 2)
        privateEndpointNetworkPolicies: 'Disabled'
      }
    ]
    diagnosticSettings: [
      {
        workspaceResourceId: workspaceResourceId
      }
    ]
    tags: tags
  }
}

module zones 'br/public:avm/res/network/private-dns-zone:0.8.1' = [
  for (zone, index) in privateDnsZones: {
    name: 'pdns-${index}-${environmentName}'
    params: {
      name: zone
      location: 'global'
      virtualNetworkLinks: [
        {
          virtualNetworkResourceId: virtualNetwork.outputs.resourceId
          registrationEnabled: false
        }
      ]
      tags: tags
    }
  }
]

@description('La VNet del entorno.')
output virtualNetworkResourceId string = virtualNetwork.outputs.resourceId

@description('Subred de los private endpoints.')
output privateEndpointSubnetResourceId string = virtualNetwork.outputs.subnetResourceIds[2]

@description('Subred de la integración de VNet de App Service.')
output appSubnetResourceId string = virtualNetwork.outputs.subnetResourceIds[1]

@description('Subred de Application Gateway.')
output gatewaySubnetResourceId string = virtualNetwork.outputs.subnetResourceIds[0]

@description('Zonas DNS privadas por servicio.')
output privateDnsZoneResourceIds object = {
  sql: zones[0].outputs.resourceId
  blob: zones[1].outputs.resourceId
  vault: zones[2].outputs.resourceId
  sites: zones[3].outputs.resourceId
}

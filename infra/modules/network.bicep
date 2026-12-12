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

// snet-agw, la subred de Application Gateway: la primera /24 de la VNet.
var gatewaySubnetAddressPrefix = cidrSubnet(addressPrefix, 24, 0)

// Una zona por servicio con private endpoint (05 §18.3), en este orden: las salidas las toman por índice. Las zonas DNS
// privadas son recursos globales: guardan nombres de registros, no datos.
var privateDnsZones = [
  'privatelink${environment().suffixes.sqlServerHostname}' // privatelink.database.windows.net
  'privatelink.blob.${environment().suffixes.storage}' // privatelink.blob.core.windows.net
  'privatelink.vaultcore.azure.net'
  'privatelink.azurewebsites.net'
]

// Ninguna subred sale a administrar otras máquinas por SSH o RDP (movimiento lateral).
var denyManagementOutbound = {
  name: 'deny-management-outbound'
  properties: {
    priority: 4000
    direction: 'Outbound'
    access: 'Deny'
    protocol: 'Tcp'
    sourceAddressPrefix: '*'
    sourcePortRange: '*'
    destinationAddressPrefix: '*'
    destinationPortRanges: [
      '22'
      '3389'
    ]
  }
}

// Application Gateway v2 necesita la administración de la plataforma (GatewayManager, 65200-65535) y recibe HTTPS de
// internet (y HTTP para redirigir a HTTPS).
var gatewayRules = [
  {
    name: 'allow-gateway-manager'
    properties: {
      priority: 100
      direction: 'Inbound'
      access: 'Allow'
      protocol: 'Tcp'
      sourceAddressPrefix: 'GatewayManager'
      sourcePortRange: '*'
      destinationAddressPrefix: '*'
      destinationPortRange: '65200-65535'
    }
  }
  {
    name: 'allow-azure-load-balancer'
    properties: {
      priority: 110
      direction: 'Inbound'
      access: 'Allow'
      protocol: '*'
      sourceAddressPrefix: 'AzureLoadBalancer'
      sourcePortRange: '*'
      destinationAddressPrefix: '*'
      destinationPortRange: '*'
    }
  }
  {
    name: 'allow-internet-web'
    properties: {
      priority: 120
      direction: 'Inbound'
      access: 'Allow'
      protocol: 'Tcp'
      sourceAddressPrefix: 'Internet'
      sourcePortRange: '*'
      destinationAddressPrefix: '*'
      destinationPortRanges: [
        '80'
        '443'
      ]
    }
  }
  denyManagementOutbound
]

// La integración de VNet de las apps solo sale, y los private endpoints solo reciben de la VNet: bastan las reglas por
// defecto más la de movimiento lateral.
var securityGroups = [
  {
    subnet: 'snet-agw'
    rules: gatewayRules
  }
  {
    subnet: 'snet-app'
    rules: [
      denyManagementOutbound
    ]
  }
  {
    subnet: 'snet-pe'
    rules: [
      denyManagementOutbound
    ]
  }
]

module networkSecurityGroups 'br/public:avm/res/network/network-security-group:0.5.4' = [
  for group in securityGroups: {
    name: 'nsg-jornada-${environmentName}-${group.subnet}'
    params: {
      name: 'nsg-jornada-${environmentName}-${group.subnet}'
      location: location
      securityRules: group.rules
      diagnosticSettings: [
        {
          workspaceResourceId: workspaceResourceId
        }
      ]
      tags: tags
    }
  }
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
        addressPrefix: gatewaySubnetAddressPrefix
        networkSecurityGroupResourceId: networkSecurityGroups[0].outputs.resourceId
      }
      {
        // Integración de VNet de salida de App Service.
        name: 'snet-app'
        addressPrefix: cidrSubnet(addressPrefix, 24, 1)
        delegation: 'Microsoft.Web/serverFarms'
        networkSecurityGroupResourceId: networkSecurityGroups[1].outputs.resourceId
      }
      {
        // Private endpoints de SQL, Storage, Key Vault y las apps.
        name: 'snet-pe'
        addressPrefix: cidrSubnet(addressPrefix, 24, 2)
        privateEndpointNetworkPolicies: 'Disabled'
        networkSecurityGroupResourceId: networkSecurityGroups[2].outputs.resourceId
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

@description('El prefijo de snet-agw: las apps solo creen las cabeceras reenviadas cuando el salto anterior al front-end de App Service es de esta subred (ADR-IMP-001, SEC-020).')
output gatewaySubnetAddressPrefix string = gatewaySubnetAddressPrefix

@description('Zonas DNS privadas por servicio.')
output privateDnsZoneResourceIds object = {
  sql: zones[0].outputs.resourceId
  blob: zones[1].outputs.resourceId
  vault: zones[2].outputs.resourceId
  sites: zones[3].outputs.resourceId
}

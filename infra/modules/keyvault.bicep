metadata description = 'Key Vault del entorno: RBAC, soft delete de 90 días, purge protection y solo private endpoint (SEC-036, SEC-038).'

@description('Nombre del Key Vault (globalmente único).')
param name string

@description('Región del entorno.')
param location string

@description('Subred de los private endpoints.')
param privateEndpointSubnetResourceId string

@description('Zona DNS privada privatelink.vaultcore.azure.net.')
param privateDnsZoneResourceId string

@description('Workspace de Log Analytics que recibe los diagnósticos (incluye AuditEvent).')
param workspaceResourceId string

@description('Si se protege con un lock CanNotDelete (prod).')
param protectFromDeletion bool

@description('Etiquetas de los recursos.')
param tags object

module vault 'br/public:avm/res/key-vault/vault:0.14.3' = {
  name: name
  params: {
    name: name
    location: location
    sku: 'standard'
    enableRbacAuthorization: true
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true
    enableVaultForDeployment: false
    enableVaultForTemplateDeployment: false
    enableVaultForDiskEncryption: false
    publicNetworkAccess: 'Disabled'
    networkAcls: {
      bypass: 'AzureServices'
      defaultAction: 'Deny'
    }
    privateEndpoints: [
      {
        subnetResourceId: privateEndpointSubnetResourceId
        service: 'vault'
        privateDnsZoneGroup: {
          privateDnsZoneGroupConfigs: [
            {
              privateDnsZoneResourceId: privateDnsZoneResourceId
            }
          ]
        }
      }
    ]
    diagnosticSettings: [
      {
        workspaceResourceId: workspaceResourceId
      }
    ]
    lock: protectFromDeletion
      ? {
          name: 'jornada-no-delete'
          kind: 'CanNotDelete'
        }
      : null
    tags: tags
  }
}

@description('El Key Vault.')
output resourceId string = vault.outputs.resourceId

@description('El URI del Key Vault, para las referencias de App Settings.')
output uri string = vault.outputs.uri

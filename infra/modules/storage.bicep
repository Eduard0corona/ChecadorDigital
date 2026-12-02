import { blobServiceType } from 'br/public:avm/res/storage/storage-account:0.33.2'

metadata description = 'Cuenta de Storage ZRS endurecida: solo Entra ID, sin acceso público, TLS 1.2, soft delete y private endpoint de blob (05 §13.5, SEC-032, SEC-038).'

@description('Nombre de la cuenta (globalmente único, minúsculas y dígitos).')
param name string

@description('Región del entorno.')
param location string

// El tipo de los contenedores es el del módulo de AVM: una propiedad que no existe (una política de inmutabilidad mal
// escrita, por ejemplo) es una advertencia del compilador, y ci-infra.yml falla con cualquier advertencia.
@description('Contenedores de blob, con el tipo del módulo de AVM.')
param containers blobServiceType.containers

@description('Días de soft delete de blobs y contenedores (05 §19.3: 7).')
param softDeleteDays int

@description('Subred de los private endpoints.')
param privateEndpointSubnetResourceId string

@description('Zona DNS privada privatelink.blob.core.windows.net.')
param privateDnsZoneResourceId string

@description('Workspace de Log Analytics que recibe los diagnósticos.')
param workspaceResourceId string

@description('Etiquetas de los recursos.')
param tags object

module account 'br/public:avm/res/storage/storage-account:0.33.2' = {
  name: name
  params: {
    name: name
    location: location
    kind: 'StorageV2'
    skuName: 'Standard_ZRS'
    accessTier: 'Hot'
    // Solo Entra ID: sin claves compartidas ni SAS de cuenta (05 §13.5).
    allowSharedKeyAccess: false
    defaultToOAuthAuthentication: true
    allowBlobPublicAccess: false
    allowCrossTenantReplication: false
    allowedCopyScope: 'PrivateLink'
    publicNetworkAccess: 'Disabled'
    networkAcls: {
      bypass: 'AzureServices'
      defaultAction: 'Deny'
    }
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
    // SSE de la plataforma más una segunda capa de cifrado de infraestructura (SEC-032). Solo se fija al crear.
    requireInfrastructureEncryption: true
    blobServices: {
      deleteRetentionPolicyEnabled: true
      deleteRetentionPolicyDays: softDeleteDays
      containerDeleteRetentionPolicyEnabled: true
      containerDeleteRetentionPolicyDays: softDeleteDays
      // Sin versionado: el borrado de selfies y exportaciones debe ser real (05 §13.5), y la cuenta WORM usa política
      // por contenedor. Sin point-in-time restore: es incompatible con la inmutabilidad (05 §5.6).
      isVersioningEnabled: false
      restorePolicyEnabled: false
      containers: containers
      diagnosticSettings: [
        {
          workspaceResourceId: workspaceResourceId
        }
      ]
    }
    privateEndpoints: [
      {
        subnetResourceId: privateEndpointSubnetResourceId
        service: 'blob'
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
    tags: tags
  }
}

@description('La cuenta de Storage.')
output resourceId string = account.outputs.resourceId

@description('El endpoint de blob, para la configuración de las apps.')
output blobEndpoint string = account.outputs.primaryBlobEndpoint

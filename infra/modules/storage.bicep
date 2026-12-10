metadata description = 'Cuenta de Storage ZRS endurecida: solo Entra ID, sin acceso público, TLS 1.2, soft delete y private endpoint de blob (05 §13.5, SEC-032, SEC-038).'

@description('Nombre de la cuenta (globalmente único, minúsculas y dígitos).')
param name string

@description('Región del entorno.')
param location string

// Tipos cerrados (@sealed): una propiedad que no existe es un error de compilación, no un valor que el módulo ignora.
// Son un subconjunto del tipo de contenedor del módulo de AVM. La política de inmutabilidad de la cuenta WORM no pasa por
// aquí: es un recurso nativo en anchor/main.bicep.
@sealed()
@description('Un rol sobre un contenedor.')
type containerRoleType = {
  @description('La identidad que recibe el rol.')
  principalId: string

  @description('El tipo de la identidad: solo identidades de servicio.')
  principalType: 'ServicePrincipal'

  @description('El rol de datos: escribir o solo leer blobs. Nunca Owner ni un rol de administración.')
  roleDefinitionIdOrName: 'Storage Blob Data Contributor' | 'Storage Blob Data Reader'
}

@sealed()
@description('Un contenedor de blob, siempre sin acceso público.')
type containerType = {
  @description('El nombre del contenedor.')
  name: string

  @description('Sin acceso público: nunca otro valor.')
  publicAccess: 'None'

  @description('Los roles sobre el contenedor.')
  roleAssignments: containerRoleType[]?
}

@description('Contenedores de blob.')
param containers containerType[]

@sealed()
@description('Una regla de ciclo de vida: borra cada blob de un contenedor cierto número de días después de crearlo (05 §13.5, SEC-035).')
type deleteAfterRuleType = {
  @description('El nombre de la regla.')
  name: string

  @description('El contenedor: la regla toca solo sus blobs.')
  container: string

  @description('Los días desde la creación del blob después de los que se borra.')
  @minValue(1)
  deleteAfterDays: int
}

@description('Reglas de ciclo de vida de la cuenta, una por contenedor; vacío: sin política.')
param deleteAfterRules deleteAfterRuleType[] = []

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
    // El borrado lo hace la plataforma una vez al día; el soft delete de la cuenta guarda el blob borrado sus días.
    managementPolicyRules: [
      for rule in deleteAfterRules: {
        enabled: true
        name: rule.name
        type: 'Lifecycle'
        definition: {
          filters: {
            blobTypes: [
              'blockBlob'
            ]
            prefixMatch: [
              '${rule.container}/'
            ]
          }
          actions: {
            baseBlob: {
              delete: {
                daysAfterCreationGreaterThan: rule.deleteAfterDays
              }
            }
          }
        }
      }
    ]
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

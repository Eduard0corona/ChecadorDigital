metadata name = 'Checador Digital: Azure Policy'
metadata description = 'Las políticas del grupo de administración mg-jornada (05 §18.1, PRV-030, SEC-032, SEC-038): residencia en Mexico Central con deny (global solo para DNS y Azure Communication Services), sin acceso público en SQL, Storage y Key Vault, TLS 1.2 como mínimo, solo Entra ID en SQL y Storage, auditoría de SQL, y TDE y doble cifrado auditados. Las asignaciones heredan a sub-jornada-nonprod y sub-jornada-prod.'

targetScope = 'managementGroup'

@description('Regiones permitidas: solo Mexico Central (D12, PRV-030).')
param allowedLocations string[] = [
  'mexicocentral'
]

@description('Si las políticas de seguridad niegan (Deny) o solo auditan (Audit). La residencia siempre niega.')
@allowed([
  'Deny'
  'Audit'
])
param securityEffect string = 'Deny'

// Definiciones integradas de Azure Policy. Cada GUID se verificó contra su JSON en github.com/Azure/azure-policy
// (built-in-policies/policyDefinitions) el 2026-12-02.
var builtIn = {
  allowedLocations: 'e56962a6-4747-49cd-b67b-bf8b01975c4c' // General/AllowedLocations_Deny.json 1.1.0 (excluye location global)
  allowedLocationsForResourceGroups: 'e765b5de-1225-4ba3-bd56-1ac6695af988' // General/ResourceGroupAllowedLocations_Deny.json 1.1.0
  sqlPublicNetworkAccess: '1b8ca024-1d5c-4dec-8995-b1a932b41780' // SQL/SqlServer_PublicNetworkAccess_Audit.json 1.1.0
  sqlMinimumTls: '32e6bbec-16b6-44c2-be37-c5b672d103cf' // SQL/SqlServer_MiniumTLSVersion_Audit.json 2.0.0 (TLS 1.2 fijo)
  sqlEntraOnly: 'b3a22bc9-66de-45fb-98fa-00f5df42f41a' // SQL/SqlServer_ADOnlyEnabled_DisableADAuth_Deny.json 1.0.0
  sqlAuditing: 'a6fb4358-5bf4-4ad7-ba82-2cd2f41ce5e9' // SQL/SqlServerAuditing_Audit.json 2.0.0 (AuditIfNotExists)
  storagePublicNetworkAccess: 'b2982f36-99f2-4db5-8eff-283140c09693' // Storage/StoragePublicNetworkAccess_AuditDeny.json 1.1.0
  storageMinimumTls: 'fe83a0eb-a853-422d-aac2-1bffd182c5d0' // Storage/StorageAccountMinimumTLSVersion_Audit.json 1.0.0
  storageSharedKey: '8c6a50c6-9ffd-4ae7-986f-5fa6111f9a54' // Storage/StorageAccountAllowSharedKeyAccess_Audit.json 2.1.0
  keyVaultPublicNetworkAccess: '405c5871-3e91-4644-8a63-58e19d68ff5b' // Key Vault/PublicNetworkAccess_Audit.json 1.1.0
  appServiceMinimumTls: 'f0e6e85b-9b9f-4a4b-b67b-f730d42f1b0b' // App Service/RequireLatestTls_WebApp_Audit.json 2.2.0 (AuditIfNotExists)
  // El identificador publicado de esta definición no es un GUID hexadecimal ("k" en el primer grupo): es así en su JSON, en
  // su campo id y en Microsoft Learn.
  sqlTransparentDataEncryption: '17k78e20-9358-41c9-923c-fb736d382a12' // SQL/SqlDBEncryption_Audit.json 2.0.0 (AuditIfNotExists)
  storageInfrastructureEncryption: '4733ea7b-a883-42fe-8cac-97454c2a9e4a' // Storage/StorageAccountInfrastructureEncryptionEnabled_Audit.json 1.1.0
}

// "Allowed locations" deja pasar todo lo que tenga location global. 05 §18.1 solo admite global para DNS y Azure
// Communication Services (correo, la excepción de D12/D42): esta definición propia niega cualquier otro recurso global.
resource globalOnlyForDnsAndCommunication 'Microsoft.Authorization/policyDefinitions@2025-01-01' = {
  name: 'jornada-global-solo-dns-y-acs'
  properties: {
    displayName: 'Checador Digital: location global solo para DNS y Azure Communication Services'
    description: 'Niega los recursos con location global, salvo las zonas DNS (públicas y privadas), sus enlaces a VNet y Azure Communication Services (05 §18.1, D12, D42).'
    policyType: 'Custom'
    mode: 'Indexed'
    metadata: {
      category: 'General'
    }
    policyRule: {
      if: {
        allOf: [
          {
            field: 'location'
            equals: 'global'
          }
          {
            field: 'type'
            notIn: [
              'Microsoft.Network/dnszones'
              'Microsoft.Network/privateDnsZones'
              'Microsoft.Network/privateDnsZones/virtualNetworkLinks'
              'Microsoft.Communication/communicationServices'
              'Microsoft.Communication/emailServices'
              'Microsoft.Communication/emailServices/domains'
            ]
          }
        ]
      }
      then: {
        effect: 'deny'
      }
    }
  }
}

@sealed()
@description('Una asignación de política.')
type assignmentType = {
  @description('El nombre de la asignación (hasta 24 caracteres en un grupo de administración).')
  @maxLength(24)
  name: string

  @description('El nombre que se muestra.')
  displayName: string

  @description('Qué exige y por qué (la referencia normativa).')
  description: string

  @description('La definición: un GUID integrado o el id completo de una propia.')
  definitionId: string

  @description('Los parámetros de la definición.')
  parameters: object
}

var assignments assignmentType[] = [
  {
    name: 'jornada-locations'
    displayName: 'Checador Digital: solo Mexico Central (PRV-030)'
    description: 'Niega cualquier recurso fuera de Mexico Central; los recursos con location global los controla jornada-global-dns-acs (D12, PRV-030).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.allowedLocations)
    parameters: {
      listOfAllowedLocations: {
        value: allowedLocations
      }
      effect: {
        value: 'Deny'
      }
    }
  }
  {
    name: 'jornada-rg-locations'
    displayName: 'Checador Digital: grupos de recursos solo en Mexico Central (PRV-030)'
    description: 'Niega grupos de recursos fuera de Mexico Central: sus metadatos también se quedan en México (D12, PRV-030).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.allowedLocationsForResourceGroups)
    parameters: {
      listOfAllowedLocations: {
        value: allowedLocations
      }
      effect: {
        value: 'Deny'
      }
    }
  }
  {
    name: 'jornada-global-dns-acs'
    displayName: 'Checador Digital: global solo para DNS y ACS (05 §18.1)'
    description: 'Solo las zonas DNS, sus enlaces a VNet y Azure Communication Services pueden tener location global (05 §18.1, D12, D42).'
    definitionId: globalOnlyForDnsAndCommunication.id
    parameters: {}
  }
  {
    name: 'jornada-sql-public'
    displayName: 'Checador Digital: Azure SQL sin acceso público (SEC-038)'
    description: 'Azure SQL solo por private endpoint, sin acceso público (SEC-038).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.sqlPublicNetworkAccess)
    parameters: {
      effect: {
        value: securityEffect
      }
    }
  }
  {
    name: 'jornada-sql-tls'
    displayName: 'Checador Digital: Azure SQL con TLS 1.2 o más (SEC-032)'
    description: 'Azure SQL acepta solo TLS 1.2 o más (SEC-032).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.sqlMinimumTls)
    parameters: {
      effect: {
        value: securityEffect
      }
    }
  }
  {
    name: 'jornada-sql-entra'
    displayName: 'Checador Digital: Azure SQL solo con Entra ID (SEC-004)'
    description: 'Azure SQL solo con Entra ID: sin usuarios ni contraseñas de SQL (05 §4.4, SEC-004).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.sqlEntraOnly)
    parameters: {
      effect: {
        value: securityEffect
      }
    }
  }
  {
    name: 'jornada-sql-audit'
    displayName: 'Checador Digital: auditoría de Azure SQL (05 §16)'
    description: 'Reporta un servidor de Azure SQL sin auditoría (05 §16).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.sqlAuditing)
    parameters: {
      effect: {
        value: 'AuditIfNotExists'
      }
    }
  }
  {
    name: 'jornada-st-public'
    displayName: 'Checador Digital: Storage sin acceso público (SEC-038)'
    description: 'Storage solo por private endpoint, sin acceso público (SEC-038).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.storagePublicNetworkAccess)
    parameters: {
      effect: {
        value: securityEffect
      }
    }
  }
  {
    name: 'jornada-st-tls'
    displayName: 'Checador Digital: Storage con TLS 1.2 (SEC-032)'
    description: 'Storage acepta solo TLS 1.2 (SEC-032).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.storageMinimumTls)
    parameters: {
      effect: {
        value: securityEffect
      }
      minimumTlsVersion: {
        value: 'TLS1_2'
      }
    }
  }
  {
    name: 'jornada-st-sharedkey'
    displayName: 'Checador Digital: Storage solo con Entra ID (05 §13.5)'
    description: 'Storage solo con Entra ID: sin claves compartidas ni SAS de cuenta (05 §13.5).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.storageSharedKey)
    parameters: {
      effect: {
        value: securityEffect
      }
    }
  }
  {
    name: 'jornada-kv-public'
    displayName: 'Checador Digital: Key Vault sin acceso público (SEC-036, SEC-038)'
    description: 'Key Vault solo por private endpoint, sin acceso público (SEC-036, SEC-038).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.keyVaultPublicNetworkAccess)
    parameters: {
      effect: {
        value: securityEffect
      }
    }
  }
  {
    name: 'jornada-sql-tde'
    displayName: 'Checador Digital: Azure SQL con TDE (SEC-032)'
    description: 'Reporta una base de Azure SQL sin cifrado transparente de datos (TDE), salvo master (05 §18.1, SEC-032).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.sqlTransparentDataEncryption)
    parameters: {
      effect: {
        value: 'AuditIfNotExists'
      }
    }
  }
  {
    name: 'jornada-st-infraenc'
    displayName: 'Checador Digital: Storage con doble cifrado (SEC-032)'
    description: 'Reporta una cuenta de Storage sin cifrado de infraestructura, la segunda capa sobre el SSE de la plataforma, que no se puede apagar (05 §18.1, SEC-032).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.storageInfrastructureEncryption)
    parameters: {
      effect: {
        value: 'Audit'
      }
    }
  }
  {
    name: 'jornada-app-tls'
    displayName: 'Checador Digital: App Service con TLS 1.2 o más (SEC-032)'
    description: 'Reporta una app de App Service con TLS menor que 1.2 (SEC-032).'
    definitionId: tenantResourceId('Microsoft.Authorization/policyDefinitions', builtIn.appServiceMinimumTls)
    parameters: {
      effect: {
        value: 'AuditIfNotExists'
      }
    }
  }
]

resource assignment 'Microsoft.Authorization/policyAssignments@2025-01-01' = [
  for item in assignments: {
    name: item.name
    properties: {
      displayName: item.displayName
      description: item.description
      metadata: {
        assignedBy: 'Checador Digital: infra/policy/main.bicep (cd-infra.yml)'
      }
      policyDefinitionId: item.definitionId
      parameters: item.parameters
      enforcementMode: 'Default'
      nonComplianceMessages: [
        {
          message: '${item.displayName}. Ver infra/policy/main.bicep.'
        }
      ]
    }
  }
]

@description('Las asignaciones de política, por nombre.')
output assignmentNames string[] = [for (item, i) in assignments: assignment[i].name]

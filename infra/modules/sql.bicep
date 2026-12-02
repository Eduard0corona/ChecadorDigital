metadata description = 'Azure SQL del entorno (D23, ADR-019): General Purpose serverless en dev; General Purpose con redundancia de zona en staging y prod. Solo Entra ID, sin acceso público, TLS 1.2, respaldos ZRS con PITR de 35 días y auditoría hacia Log Analytics (05 §19.3, SEC-032, SEC-038).'

@description('Entorno: dev, staging o prod.')
param environmentName string

@description('Región del entorno.')
param location string

@description('Si la base es serverless con pausa automática (dev, 05 §18.1).')
param serverless bool

@description('Si la base tiene redundancia de zona (staging y prod, D23).')
param zoneRedundant bool

@description('vCores de la base (05 §21: 2 en el piloto).')
param vCores int

@description('Nombre del grupo de Entra ID administrador del servidor.')
param administratorGroupName string

@description('Object ID del grupo de Entra ID administrador del servidor.')
param administratorGroupObjectId string

@description('Subred de los private endpoints.')
param privateEndpointSubnetResourceId string

@description('Zona DNS privada privatelink.database.windows.net.')
param privateDnsZoneResourceId string

@description('Workspace de Log Analytics que recibe los diagnósticos y la auditoría.')
param workspaceResourceId string

@description('Si se protege con un lock CanNotDelete (prod).')
param protectFromDeletion bool

@description('Etiquetas de los recursos.')
param tags object

var databaseName = 'sqldb-jornada'

module server 'br/public:avm/res/sql/server:0.23.1' = {
  name: 'sql-jornada-${environmentName}-mxc'
  params: {
    name: 'sql-jornada-${environmentName}-mxc'
    location: location
    // Solo Entra ID: sin usuario ni contraseña de SQL (las apps entran con su identidad administrada).
    administrators: {
      administratorType: 'ActiveDirectory'
      azureADOnlyAuthentication: true
      login: administratorGroupName
      principalType: 'Group'
      sid: administratorGroupObjectId
      tenantId: tenant().tenantId
    }
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Disabled'
    privateEndpoints: [
      {
        subnetResourceId: privateEndpointSubnetResourceId
        service: 'sqlServer'
        privateDnsZoneGroup: {
          privateDnsZoneGroupConfigs: [
            {
              privateDnsZoneResourceId: privateDnsZoneResourceId
            }
          ]
        }
      }
    ]
    // Sin BATCH_COMPLETED_GROUP (el valor por omisión del módulo): guardaría el texto de cada consulta, que puede llevar datos
    // personales (invariante 9). Se auditan los accesos y los cambios de permisos, principales, roles y objetos, incluidas
    // las políticas de seguridad de RLS (SEC-004). La alerta de UPDATE o DELETE sobre las tablas probatorias (05 §5.7)
    // llega con las alertas, en una parte posterior.
    auditSettings: {
      state: 'Enabled'
      isAzureMonitorTargetEnabled: true
      auditActionsAndGroups: [
        'SUCCESSFUL_DATABASE_AUTHENTICATION_GROUP'
        'FAILED_DATABASE_AUTHENTICATION_GROUP'
        'DATABASE_PERMISSION_CHANGE_GROUP'
        'DATABASE_OBJECT_PERMISSION_CHANGE_GROUP'
        'SCHEMA_OBJECT_PERMISSION_CHANGE_GROUP'
        'DATABASE_PRINCIPAL_CHANGE_GROUP'
        'DATABASE_ROLE_MEMBER_CHANGE_GROUP'
        'DATABASE_OBJECT_CHANGE_GROUP'
        'SCHEMA_OBJECT_CHANGE_GROUP'
        'DATABASE_CHANGE_GROUP'
      ]
    }
    // Microsoft Defender for SQL (05 §16: Defender en SQL). Sin correos: las alertas quedan en Defender for Cloud y en el
    // workspace, no en buzones fuera de la residencia (D12).
    securityAlertPolicies: [
      {
        name: 'Default'
        state: 'Enabled'
        emailAccountAdmins: false
      }
    ]
    // La auditoría del servidor llega al workspace por los diagnósticos de master, y solo ella: sin una lista, el módulo
    // manda allLogs, que en master incluye Errors y Deadlocks (mensajes y texto de las sesiones, invariante 9).
    masterDatabaseDiagnosticSettings: [
      {
        workspaceResourceId: workspaceResourceId
        logCategoriesAndGroups: [
          {
            category: 'SQLSecurityAuditEvents'
          }
        ]
      }
    ]
    databases: [
      {
        name: databaseName
        availabilityZone: -1
        sku: serverless
          ? {
              name: 'GP_S_Gen5'
              tier: 'GeneralPurpose'
              family: 'Gen5'
              capacity: vCores
            }
          : {
              name: 'GP_Gen5'
              tier: 'GeneralPurpose'
              family: 'Gen5'
              capacity: vCores
            }
        autoPauseDelay: serverless ? 60 : -1
        minCapacity: serverless ? '0.5' : null
        zoneRedundant: zoneRedundant
        // Respaldos ZRS: se fija al crear y se conserva al migrar a Hyperscale (05 §19.3). Sin LTR (08).
        requestedBackupStorageRedundancy: 'Zone'
        backupShortTermRetentionPolicy: {
          retentionDays: 35
        }
        // Sin Errors, Deadlocks ni Blocks: sus mensajes y el XML de sus reportes (el inputbuf, el texto del lote) pueden llevar
        // valores de las filas, como la llave duplicada de una violación de unicidad o los literales de un script, y esos
        // valores pueden ser datos personales (invariante 9). Las categorías que quedan llevan métricas y hashes de consultas.
        diagnosticSettings: [
          {
            workspaceResourceId: workspaceResourceId
            logCategoriesAndGroups: [
              {
                category: 'SQLInsights'
              }
              {
                category: 'AutomaticTuning'
              }
              {
                category: 'QueryStoreRuntimeStatistics'
              }
              {
                category: 'QueryStoreWaitStatistics'
              }
              {
                category: 'DatabaseWaitStatistics'
              }
              {
                category: 'Timeouts'
              }
            ]
          }
        ]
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

resource sqlServer 'Microsoft.Sql/servers@2023-08-01' existing = {
  name: 'sql-jornada-${environmentName}-mxc'
}

// La evaluación de vulnerabilidades en su configuración express (sin cuenta de Storage): necesita Defender for SQL, que
// el módulo activa arriba.
resource vulnerabilityAssessment 'Microsoft.Sql/servers/sqlVulnerabilityAssessments@2023-08-01' = {
  parent: sqlServer
  name: 'default'
  properties: {
    state: 'Enabled'
  }
  dependsOn: [
    server
  ]
}

@description('El servidor de Azure SQL.')
output serverResourceId string = server.outputs.resourceId

@description('El nombre del servidor, para la cadena de conexión.')
output serverName string = server.outputs.name

@description('El nombre de la base de datos.')
output databaseName string = databaseName

metadata description = 'Log Analytics y Application Insights del entorno, en Mexico Central (05 §16, §19.1).'

@description('Entorno: dev, staging o prod.')
param environmentName string

@description('Región del entorno.')
param location string

@description('Retención interactiva en días (05 §16: 90).')
param retentionInDays int

@description('Límite diario de ingesta en GB (05 §16, RT-11): una cadena con decimales, p. ej. "0.5".')
param dailyQuotaGb string

@description('Retención total de las tablas de seguridad en días (05 §16 y 08, D13: 1 año). Después de la retención interactiva, el resto queda en retención a largo plazo, más barata.')
param securityRetentionInDays int

@sealed()
@description('Un rol sobre Application Insights.')
type roleAssignmentType = {
  @description('La identidad que recibe el rol.')
  principalId: string

  @description('El tipo de la identidad: solo identidades de servicio.')
  principalType: 'ServicePrincipal'

  @description('El rol: solo enviar telemetría con Entra ID.')
  roleDefinitionIdOrName: 'Monitoring Metrics Publisher'
}

@description('Los roles sobre Application Insights: las identidades de las apps que envían telemetría.')
param appInsightsRoleAssignments roleAssignmentType[]

@description('Etiquetas de los recursos.')
param tags object

// Las tablas de seguridad (05 §16, 08 D13: IP de origen y user-agent, 1 año): los registros del WAF, la auditoría de SCM
// de App Service, el acceso a blobs y AzureDiagnostics, donde caen la auditoría de Azure SQL (SQLSecurityAuditEvents) y la
// de Key Vault (AuditEvent).
var securityTables = [
  'AGWFirewallLogs'
  'AppServiceAuditLogs'
  'StorageBlobLogs'
  'AzureDiagnostics'
]

module workspace 'br/public:avm/res/operational-insights/workspace:0.16.2' = {
  name: 'log-jornada-${environmentName}'
  params: {
    name: 'log-jornada-${environmentName}'
    location: location
    skuName: 'PerGB2018'
    dataRetention: retentionInDays
    dailyQuotaGb: dailyQuotaGb
    tables: [
      for table in securityTables: {
        name: table
        retentionInDays: retentionInDays
        totalRetentionInDays: securityRetentionInDays
      }
    ]
    tags: tags
  }
}

// Workspace-based: la telemetría se guarda en el workspace de Mexico Central. Las IP se enmascaran (PRV-002). Sin
// autenticación local: la ingesta exige Entra ID, así que las apps envían con su identidad administrada (rol Monitoring
// Metrics Publisher y APPLICATIONINSIGHTS_AUTHENTICATION_STRING, que Jornada.ServiceDefaults pasa a UseAzureMonitor).
module appInsights 'br/public:avm/res/insights/component:0.8.0' = {
  name: 'appi-jornada-${environmentName}'
  params: {
    name: 'appi-jornada-${environmentName}'
    location: location
    workspaceResourceId: workspace.outputs.resourceId
    applicationType: 'web'
    kind: 'web'
    disableIpMasking: false
    disableLocalAuth: true
    roleAssignments: appInsightsRoleAssignments
    retentionInDays: retentionInDays
    tags: tags
  }
}

@description('El workspace de Log Analytics del entorno.')
output workspaceResourceId string = workspace.outputs.resourceId

@description('El componente de Application Insights del entorno.')
output appInsightsResourceId string = appInsights.outputs.resourceId

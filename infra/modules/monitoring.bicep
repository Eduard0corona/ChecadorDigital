metadata description = 'Log Analytics y Application Insights del entorno, en Mexico Central (05 §16, §19.1).'

@description('Entorno: dev, staging o prod.')
param environmentName string

@description('Región del entorno.')
param location string

@description('Retención interactiva en días (05 §16: 90).')
param retentionInDays int

@description('Límite diario de ingesta en GB (05 §16, RT-11): una cadena con decimales, p. ej. "0.5".')
param dailyQuotaGb string

@description('Etiquetas de los recursos.')
param tags object

module workspace 'br/public:avm/res/operational-insights/workspace:0.16.2' = {
  name: 'log-jornada-${environmentName}'
  params: {
    name: 'log-jornada-${environmentName}'
    location: location
    skuName: 'PerGB2018'
    dataRetention: retentionInDays
    dailyQuotaGb: dailyQuotaGb
    tags: tags
  }
}

// Workspace-based: la telemetría se guarda en el workspace de Mexico Central. Las IP se enmascaran (PRV-002). Sin
// autenticación local: la ingesta exige Entra ID, así que las apps envían con su identidad administrada (BLK-F0-008
// parte 8b: rol Monitoring Metrics Publisher y la credencial en UseAzureMonitor de Jornada.ServiceDefaults).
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
    retentionInDays: retentionInDays
    tags: tags
  }
}

@description('El workspace de Log Analytics del entorno.')
output workspaceResourceId string = workspace.outputs.resourceId

@description('El componente de Application Insights del entorno.')
output appInsightsResourceId string = appInsights.outputs.resourceId

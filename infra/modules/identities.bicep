metadata description = 'Identidades administradas asignadas por el usuario, una por principal de base de datos (05 §4.4, SEC-004). Cada app y su slot staging comparten las suyas: una identidad asignada por el sistema no viaja con el swap, y el slot necesitaría sus propios roles y su propio usuario de SQL.'

@description('Entorno: dev, staging o prod.')
param environmentName string

@description('Región del entorno.')
param location string

@description('Etiquetas de los recursos.')
param tags object

@export()
@sealed()
@description('Una identidad administrada asignada por el usuario.')
type identityInfo = {
  @description('El recurso, para asignarla a una app.')
  resourceId: string

  @description('El object ID de su service principal, para los roles de Azure y el usuario contenido de SQL.')
  principalId: string

  @description('El client ID, para que la app elija esta identidad (AZURE_CLIENT_ID, cadena de conexión de SQL y Application Insights).')
  clientId: string
}

@export()
@sealed()
@description('Las identidades de las apps, por principal de 05 §4.4.')
type identitiesType = {
  @description('jornada_api: Jornada.Api.')
  api: identityInfo

  @description('jornada_identity: Jornada.Identity.')
  identity: identityInfo

  @description('jornada_worker: Jornada.Worker.')
  worker: identityInfo

  @description('jornada_retention: la conexión separada de los jobs de retención y baja de tenant, en Jornada.Worker.')
  retention: identityInfo

  @description('jornada_reader: reportes y exportaciones, en Jornada.Api y Jornada.Worker.')
  reader: identityInfo
}

// El orden fija los índices de la salida.
var principals = [
  'api'
  'identity'
  'worker'
  'retention'
  'reader'
]

module identity 'br/public:avm/res/managed-identity/user-assigned-identity:0.6.0' = [
  for principal in principals: {
    name: 'id-jornada-${principal}-${environmentName}'
    params: {
      name: 'id-jornada-${principal}-${environmentName}'
      location: location
      tags: tags
    }
  }
]

@description('Las identidades, por principal.')
output identities identitiesType = {
  api: {
    resourceId: identity[0].outputs.resourceId
    principalId: identity[0].outputs.principalId
    clientId: identity[0].outputs.clientId
  }
  identity: {
    resourceId: identity[1].outputs.resourceId
    principalId: identity[1].outputs.principalId
    clientId: identity[1].outputs.clientId
  }
  worker: {
    resourceId: identity[2].outputs.resourceId
    principalId: identity[2].outputs.principalId
    clientId: identity[2].outputs.clientId
  }
  retention: {
    resourceId: identity[3].outputs.resourceId
    principalId: identity[3].outputs.principalId
    clientId: identity[3].outputs.clientId
  }
  reader: {
    resourceId: identity[4].outputs.resourceId
    principalId: identity[4].outputs.principalId
    clientId: identity[4].outputs.clientId
  }
}

metadata description = 'Container Registry del entorno: sin usuario administrador ni pull anónimo; las apps descargan con su identidad administrada (ADR-009).'

@description('Nombre del registro (globalmente único, letras y dígitos).')
param name string

@description('Región del entorno.')
param location string

@description('Workspace de Log Analytics que recibe los diagnósticos.')
param workspaceResourceId string

@sealed()
@description('Un rol sobre el registro: solo la descarga de imágenes.')
type roleAssignmentType = {
  @description('La identidad que recibe el rol.')
  principalId: string

  @description('El tipo de la identidad: solo identidades de servicio.')
  principalType: 'ServicePrincipal'

  @description('El rol: solo AcrPull. La publicación la hace cd-backend con su propio principal (BLK-F0-009).')
  roleDefinitionIdOrName: 'AcrPull'
}

@description('Los roles sobre el registro.')
param roleAssignments roleAssignmentType[]

@description('Etiquetas de los recursos.')
param tags object

// Las imágenes no llevan datos personales (ADR-009, 05 §19.1), así que el registro no necesita private endpoint, que solo
// ofrece el SKU Premium. El acceso queda solo con Entra ID: sin usuario administrador ni pull anónimo.
module registry 'br/public:avm/res/container-registry/registry:0.13.2' = {
  name: name
  params: {
    name: name
    location: location
    // Standard en todos los entornos: Basic tiene un límite de almacenamiento y de operaciones que no sirve para CI.
    acrSku: 'Standard'
    acrAdminUserEnabled: false
    anonymousPullEnabled: false
    publicNetworkAccess: 'Enabled'
    zoneRedundancy: 'Disabled'
    roleAssignments: roleAssignments
    diagnosticSettings: [
      {
        workspaceResourceId: workspaceResourceId
      }
    ]
    tags: tags
  }
}

@description('El registro.')
output resourceId string = registry.outputs.resourceId

@description('El servidor de inicio de sesión del registro.')
output loginServer string = registry.outputs.loginServer

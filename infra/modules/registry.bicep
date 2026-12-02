metadata description = 'Container Registry del entorno: sin usuario administrador ni pull anónimo; las apps descargan con su identidad administrada (ADR-009).'

@description('Nombre del registro (globalmente único, letras y dígitos).')
param name string

@description('Región del entorno.')
param location string

@description('Workspace de Log Analytics que recibe los diagnósticos.')
param workspaceResourceId string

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

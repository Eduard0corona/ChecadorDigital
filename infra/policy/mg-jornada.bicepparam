// Las políticas del grupo de administración mg-jornada (05 §18.1). Las despliega cd-infra.yml con
// `az deployment mg create --management-group-id mg-jornada` (BLK-F0-008 parte 8c), antes que los entornos: así la
// residencia ya niega cuando se crean los grupos de recursos.
using 'main.bicep'

param allowedLocations = [
  'mexicocentral'
]
param securityEffect = 'Deny'

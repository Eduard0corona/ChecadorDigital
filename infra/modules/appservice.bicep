metadata description = 'El plan de App Service Premium v3 Linux y las tres apps en contenedor (Jornada.Api, Jornada.Identity y Jornada.Worker), cada una con su slot staging, sus identidades administradas, integración de VNet de salida y, en staging y prod, entrada solo por private endpoint (05 §2, §18.1, §18.3; ADR-009).'

import { identitiesType } from 'identities.bicep'

@description('Entorno: dev, staging o prod.')
param environmentName string

@description('Región del entorno.')
param location string

@description('SKU del plan: P0v3 en dev; P1v3 en staging y prod (05 §18.1, §21).')
param skuName string

@description('Instancias del plan: 1 en dev; al menos 2 con redundancia de zona (05 §2).')
param instanceCount int

@description('Si el plan tiene redundancia de zona (staging y prod, ADR-009).')
param zoneRedundant bool

@description('Si Jornada.Api y Jornada.Identity reciben solo por private endpoint, detrás de Application Gateway (staging y prod, 05 §18.3). En dev no hay WAF y reciben por su dominio público de App Service.')
param privateIngress bool

@description('Subred delegada a Microsoft.Web/serverFarms para la integración de VNet de salida.')
param appSubnetResourceId string

@description('Subred de los private endpoints.')
param privateEndpointSubnetResourceId string

@description('Zona DNS privada privatelink.azurewebsites.net.')
param privateDnsZoneResourceId string

@description('El servidor de inicio de sesión de Container Registry.')
param registryLoginServer string

@description('La etiqueta de las imágenes de las tres apps en producción (la que cd-backend desplegó). Sin valor por omisión: un despliegue de la infraestructura con otra etiqueta cambiaría la versión de las apps.')
param imageTag string

@description('La etiqueta del slot staging, que puede ser otra: después de un swap guarda la versión anterior (el rollback, 05 §18.4), y durante un despliegue de cd-backend, la nueva.')
param stagingImageTag string

@description('Las identidades administradas de las apps (identities.bicep).')
param identities identitiesType

@description('El nombre del servidor de Azure SQL.')
param sqlServerName string

@description('El nombre de la base de datos.')
param sqlDatabaseName string

@description('El componente de Application Insights.')
param applicationInsightsResourceId string

@description('Workspace de Log Analytics que recibe los diagnósticos.')
param workspaceResourceId string

@description('El URI del Key Vault que guarda la KEK de cada tenant (cifrado de sobre, ADR-004).')
param keyVaultUri string

// "Kids" y no "Keys": son nombres de llaves, no material, y PSRule (Azure.Deployment.SecureParameter) toma por secreto
// un parámetro de módulo cuyo nombre termina en "key" o "keys".
@description('Los kid de las llaves de Key Vault que firman los manifiestos de los paquetes probatorios (jornada-signature/v1, BLK-F1-030 parte 30b): la Api las publica todas en /.well-known/jwks.json.')
param exportSigningKids string[]

@description('El kid con el que el Worker firma los manifiestos nuevos: uno de exportSigningKids.')
param exportSigningActiveKid string

@description('El URI del contenedor tzdb de la cuenta de Storage (05 §12): el Worker publica ahí cada versión validada y cada app carga la más nueva al iniciar.')
param tzdbContainerUri string

@description('El URI del contenedor basemaps de la cuenta de Storage (05 §7.2): operación publica ahí el Marco Geoestadístico del INEGI y el Worker carga los municipios cada mes (docs/operations/marco-geoestadistico.md).')
param basemapsContainerUri string

@description('El URI del contenedor exports de la cuenta de Storage (05 §11.4): el Worker escribe ahí los archivos de cada exportación, bajo {tenantId}/{exportId}/ y con nombre UUID (BLK-F1-029 parte 29g-2), y la Api los lee para su descarga (parte 29i-2).')
param exportsContainerUri string

@description('El URI del contenedor imports de la cuenta de Storage (05 §13.5, D57): la Api escribe ahí en streaming el CSV de cada importación, bajo {tenantId}/ y con nombre UUID (BLK-F1-009 parte 9f-2a).')
param importsContainerUri string

@description('El URI del contenedor anchors de la cuenta WORM stjornadaanchor<env> (05 §5.6, ADR-003): el Worker escribe ahí una sola vez el anclaje diario de cada tenant (Contributor, BLK-F1-015) y la Api lo lee para las pruebas de /integrity (Reader). La cuenta se despliega aparte (infra/anchor/main.bicep); este valor solo la nombra.')
param anchorsContainerUri string

@description('El prefijo de snet-agw cuando hay Application Gateway (staging y prod); vacío sin él (dev). Las apps solo creen X-Forwarded-For y X-Original-Host cuando el salto anterior al front-end de App Service es de esta subred (ADR-IMP-001, SEC-020).')
param gatewaySubnetAddressPrefix string

@description('Etiquetas de los recursos.')
param tags object

resource appInsights 'Microsoft.Insights/components@2020-02-02' existing = {
  name: last(split(applicationInsightsResourceId, '/'))
}

module plan 'br/public:avm/res/web/serverfarm:0.7.1' = {
  name: 'asp-jornada-${environmentName}'
  params: {
    name: 'asp-jornada-${environmentName}'
    location: location
    kind: 'linux'
    skuName: skuName
    skuCapacity: instanceCount
    zoneRedundant: zoneRedundant
    diagnosticSettings: [
      {
        workspaceResourceId: workspaceResourceId
      }
    ]
    tags: tags
  }
}

// Cada app se identifica con la identidad de su principal de SQL (05 §4.4); el Worker y la Api llevan además las de las
// conexiones separadas que usarán (retención y lectura). Los repositorios de las imágenes los publica cd-backend
// (BLK-F0-009) con `dotnet publish -t:PublishContainer`.
var apps = [
  {
    name: 'app-jornada-api-${environmentName}'
    repository: 'jornada-api'
    identity: identities.api
    additionalIdentityResourceIds: [
      identities.reader.resourceId
    ]
    receivesTraffic: true
    // Cifra y descifra las columnas sensibles con la KEK de cada tenant (BLK-F1-002).
    usesTenantKeys: true
    // Sirve el mapa de la web desde basemaps (Reader): el PMTiles por rangos, las fuentes y los íconos (ADR-022, BLK-F1-010 parte 10f-1).
    loadsBasemaps: true
    writesExports: false
    // Descarga en stream los archivos de las exportaciones desde exports (Reader, BLK-F1-029 parte 29i-2): sin el contenedor no arranca.
    readsExports: true
    // Escribe en streaming el CSV de cada importación en imports (Contributor, D57, BLK-F1-009 parte 9f-2a).
    writesImports: true
    readsImports: false
    writesAnchors: false
    // Lee los anclajes diarios de la cuenta WORM para las pruebas de /integrity (Reader, 05 §5.6, BLK-F1-015).
    readsAnchors: true
    signsManifests: false
    // Publica en /.well-known/jwks.json la parte pública de las llaves de firma (BLK-F1-030 parte 30b): sin ellas no arranca.
    publishesSigningKeys: true
  }
  {
    name: 'app-jornada-id-${environmentName}'
    repository: 'jornada-identity'
    identity: identities.identity
    additionalIdentityResourceIds: []
    receivesTraffic: true
    usesTenantKeys: false
    loadsBasemaps: false
    writesExports: false
    readsExports: false
    writesImports: false
    readsImports: false
    writesAnchors: false
    readsAnchors: false
    signsManifests: false
    publishesSigningKeys: false
  }
  {
    // Sin entrada (05 §18.3): nunca tiene acceso público ni private endpoint.
    name: 'app-jornada-worker-${environmentName}'
    repository: 'jornada-worker'
    identity: identities.worker
    additionalIdentityResourceIds: [
      identities.retention.resourceId
      identities.reader.resourceId
    ]
    receivesTraffic: false
    // Registra los mismos módulos que la Api, y los de Organización cifran CURP, RFC y NSS (BLK-F1-002 parte 2d-1): sin la KEK no arranca.
    usesTenantKeys: true
    // MunicipalitiesJob (BLK-F1-010 parte 10c-3) lee cada mes los municipios que operación publica en basemaps (Reader).
    loadsBasemaps: true
    // Genera las exportaciones de la cola exports y escribe sus archivos en exports (Contributor, 05 §11.4, BLK-F1-029 parte 29g-2).
    writesExports: true
    readsExports: false
    writesImports: false
    // ImportValidationJob lee el CSV de cada importación de imports para validarlo (D57, BLK-F1-009 parte 9f-2b). Su rol en el
    // contenedor ya es Contributor (blobWriters, main.bicep), que 9f-2c usará para borrar; esta parte solo lee.
    readsImports: true
    // Escribe una sola vez el anclaje diario de cada tenant en la cuenta WORM (Contributor, 05 §5.6, BLK-F1-015).
    writesAnchors: true
    readsAnchors: false
    // Firma el manifiesto de cada paquete probatorio con la llave activa, en Key Vault (BLK-F1-030 parte 30b): sin ella no arranca.
    signsManifests: true
    publishesSigningKeys: false
  }
]

var sqlHost = '${sqlServerName}${environment().suffixes.sqlServerHostname}'

// La misma configuración en la app y en su slot, salvo la imagen: las identidades son las mismas, así que nada cambia con
// el swap, y cada slot conserva su etiqueta.
var siteConfigs = [
  for app in apps: {
    linuxFxVersion: 'DOCKER|${registryLoginServer}/${app.repository}:${imageTag}'
    // Descarga de las imágenes con la identidad de la app (rol AcrPull): sin usuario administrador en el registro.
    acrUseManagedIdentityCreds: true
    acrUserManagedIdentityID: app.identity.clientId
    alwaysOn: true
    http20Enabled: true
    minTlsVersion: '1.2'
    scmMinTlsVersion: '1.2'
    ftpsState: 'Disabled'
    remoteDebuggingEnabled: false
    // App Service saca de rotación una instancia que no responde (ServiceDefaults: /alive solo con los checks `live`, para
    // que una falla de SQL no saque todas las instancias a la vez).
    healthCheckPath: '/alive'
  }
]

var slotSiteConfigs = [
  for (app, i) in apps: union(siteConfigs[i], {
    linuxFxVersion: 'DOCKER|${registryLoginServer}/${app.repository}:${stagingImageTag}'
  })
]

// La KEK de cada tenant (ADR-004), con la identidad de la app (Key Vault Crypto User): sin este valor la app no arranca fuera de
// Development.
var tenantKeySettings = {
  Encryption__KeyVaultUri: keyVaultUri
}

// La firma de los manifiestos de los paquetes probatorios (jornada-signature/v1, BLK-F1-030 parte 30b), con la identidad de la app (Key Vault
// Crypto User): el Worker firma con la llave activa y la Api publica todas. Sin el URI ninguna de las dos arranca fuera de Development.
var exportSigningSettings = union(
  {
    Exports__Signing__KeyVaultUri: keyVaultUri
    Exports__Signing__ActiveKey: exportSigningActiveKid
  },
  toObject(range(0, length(exportSigningKids)), i => 'Exports__Signing__PublishedKeys__${i}', i => exportSigningKids[i])
)

// Quién llama (ADR-IMP-001, SEC-020): el front-end de App Service es el único camino al contenedor y agrega al final de
// X-Forwarded-For la IP que se le conectó; con Application Gateway, esa IP es de snet-agw y la anterior es la del cliente.
var clientAddressSettings = union({
  ClientAddress__FrontEnd: 'AppService'
}, empty(gatewaySubnetAddressPrefix) ? {} : {
  ClientAddress__GatewayNetworks__0: gatewaySubnetAddressPrefix
})

// Los mapas base (05 §13.5): el Worker carga de ahí los municipios del Marco Geoestadístico (05 §7.2) y la Api sirve el mapa de la web (ADR-022);
// sin este valor el job no se registra y /map responde 404.
var basemapsSettings = {
  Basemaps__ContainerUri: basemapsContainerUri
}

// Los archivos de las exportaciones (05 §11.4): sin este valor el Worker no registra la generación y cada exportación espera en la cola, y la Api
// no arranca (no podría descargar ningún archivo).
var exportsSettings = {
  Exports__ContainerUri: exportsContainerUri
}

// Los archivos CSV de las importaciones (05 §13.5, D57): sin este valor la Api responde 503 a POST /imports antes de leer nada.
var importsSettings = {
  Imports__ContainerUri: importsContainerUri
}

// Los anclajes diarios en la cuenta WORM (05 §5.6): el Worker los escribe y la Api los lee; Identity no los toca.
var anchorsSettings = {
  Anchors__ContainerUri: anchorsContainerUri
}

var appSettings = [
  for app in apps: union({
    // Nunca Development ni Test en Azure: esos entornos usan llaves efímeras y la autoridad local.
    ASPNETCORE_ENVIRONMENT: 'Production'
    DOTNET_ENVIRONMENT: 'Production'
    // Las imágenes de .NET escuchan en 8080 (ASPNETCORE_HTTP_PORTS), y los contenedores no montan /home.
    WEBSITES_PORT: '8080'
    WEBSITES_ENABLE_APP_SERVICE_STORAGE: 'false'
    // La identidad por omisión de los clientes de Azure (Key Vault, Blob) en la app.
    AZURE_CLIENT_ID: app.identity.clientId
    // La tzdb que se actualiza sin desplegar (05 §12, ADR-015): el Worker la publica (Contributor) y las tres apps la leen al iniciar (Reader).
    Tzdb__ContainerUri: tzdbContainerUri
    // Application Insights solo acepta Entra ID (sin autenticación local): ServiceDefaults pasa la identidad al exportador.
    // La connection string se agrega en el módulo, porque se lee al desplegar.
    APPLICATIONINSIGHTS_AUTHENTICATION_STRING: 'Authorization=AAD;ClientId=${app.identity.clientId}'
    OTEL_RESOURCE_ATTRIBUTES: 'deployment.environment.name=${environmentName}'
    // Solo Entra ID: la app entra a SQL con su identidad (usuario contenido de 05 §4.4), sin contraseña.
    ConnectionStrings__Sql: 'Server=tcp:${sqlHost},1433;Database=${sqlDatabaseName};Authentication=Active Directory Managed Identity;User Id=${app.identity.clientId};Encrypt=True;TrustServerCertificate=False;Connect Timeout=30'
  }, clientAddressSettings, app.usesTenantKeys ? tenantKeySettings : {}, app.loadsBasemaps ? basemapsSettings : {}, app.writesExports || app.readsExports ? exportsSettings : {}, app.writesImports || app.readsImports ? importsSettings : {}, app.writesAnchors || app.readsAnchors ? anchorsSettings : {}, app.signsManifests || app.publishesSigningKeys ? exportSigningSettings : {})
]

// La connection string no es un secreto: sin Entra ID no permite enviar telemetría.
var applicationInsightsSettings = {
  APPLICATIONINSIGHTS_CONNECTION_STRING: appInsights.properties.ConnectionString
}

// Sin credenciales básicas de FTP ni de SCM: el despliegue entra con Entra ID (05 §18.4).
var basicPublishingCredentialsPolicies = [
  {
    name: 'ftp'
    allow: false
  }
  {
    name: 'scm'
    allow: false
  }
]

// Sin los registros HTTP ni de consola: llevan la IP del cliente y la salida de la app (invariante 9). La telemetría de
// la app va por OpenTelemetry, ya redactada.
var siteDiagnosticSettings = [
  {
    workspaceResourceId: workspaceResourceId
    logCategoriesAndGroups: [
      {
        category: 'AppServicePlatformLogs'
      }
      {
        category: 'AppServiceAuditLogs'
      }
    ]
  }
]

module site 'br/public:avm/res/web/site:0.24.0' = [
  for (app, i) in apps: {
    name: app.name
    params: {
      name: app.name
      location: location
      kind: 'app,linux,container'
      serverFarmResourceId: plan.outputs.resourceId
      httpsOnly: true
      clientAffinityEnabled: false
      managedIdentities: {
        userAssignedResourceIds: concat([app.identity.resourceId], app.additionalIdentityResourceIds)
      }
      keyVaultAccessIdentityResourceId: app.identity.resourceId
      virtualNetworkSubnetResourceId: appSubnetResourceId
      siteConfig: siteConfigs[i]
      configs: [
        {
          name: 'appsettings'
          // La plantilla es la única fuente de la configuración: un valor puesto a mano no sobrevive al despliegue.
          retainCurrentAppSettings: false
          properties: union(appSettings[i], applicationInsightsSettings)
        }
      ]
      publicNetworkAccess: app.receivesTraffic && !privateIngress ? 'Enabled' : 'Disabled'
      privateEndpoints: app.receivesTraffic && privateIngress
        ? [
            {
              subnetResourceId: privateEndpointSubnetResourceId
              service: 'sites'
              privateDnsZoneGroup: {
                privateDnsZoneGroupConfigs: [
                  {
                    privateDnsZoneResourceId: privateDnsZoneResourceId
                  }
                ]
              }
            }
          ]
        : []
      basicPublishingCredentialsPolicies: basicPublishingCredentialsPolicies
      diagnosticSettings: siteDiagnosticSettings
      slots: [
        {
          // cd-backend despliega aquí, corre el migrador y las pruebas de humo, y hace el swap (05 §18.4).
          name: 'staging'
          httpsOnly: true
          clientAffinityEnabled: false
          managedIdentities: {
            userAssignedResourceIds: concat([app.identity.resourceId], app.additionalIdentityResourceIds)
          }
          keyVaultAccessIdentityResourceId: app.identity.resourceId
          virtualNetworkSubnetResourceId: appSubnetResourceId
          siteConfig: slotSiteConfigs[i]
          configs: [
            {
              name: 'appsettings'
              retainCurrentAppSettings: false
              properties: union(appSettings[i], applicationInsightsSettings)
            }
          ]
          publicNetworkAccess: app.receivesTraffic && !privateIngress ? 'Enabled' : 'Disabled'
          privateEndpoints: app.receivesTraffic && privateIngress
            ? [
                {
                  subnetResourceId: privateEndpointSubnetResourceId
                  service: 'sites-staging'
                  privateDnsZoneGroup: {
                    privateDnsZoneGroupConfigs: [
                      {
                        privateDnsZoneResourceId: privateDnsZoneResourceId
                      }
                    ]
                  }
                }
              ]
            : []
          basicPublishingCredentialsPolicies: basicPublishingCredentialsPolicies
          diagnosticSettings: siteDiagnosticSettings
          tags: tags
        }
      ]
      tags: tags
    }
  }
]

@description('Los nombres de las apps, en el orden api, id y worker.')
output siteNames string[] = [for (app, i) in apps: site[i].outputs.name]

@description('El host de App Service de Jornada.Api: el backend de Application Gateway, que lo resuelve a su private endpoint.')
output apiHostName string = site[0].outputs.defaultHostname

@description('El host de App Service de Jornada.Identity.')
output identityHostName string = site[1].outputs.defaultHostname

metadata description = 'Application Gateway WAF_v2 con redundancia de zona, la única entrada de internet en staging y prod (05 §18.3, ADR-009, SEC-038): TLS 1.2 como mínimo y 1.3, Default Rule Set 2.1 (sobre OWASP CRS) en modo Prevención, límite de solicitudes por IP y los listeners app., id. y verify. hacia los private endpoints de Jornada.Api y Jornada.Identity.'

@description('Entorno: staging o prod (dev no tiene WAF, 05 §18.1).')
param environmentName string

@description('Región del entorno.')
param location string

@description('Subred snet-agw, dedicada a Application Gateway.')
param subnetResourceId string

@description('El dominio público del entorno: los listeners son app., id. y verify. de este dominio (05 §18.3).')
@minLength(1)
param publicDomain string

@description('La URI sin versión, en Key Vault, del certificado TLS de los tres nombres. Sin versión, Application Gateway toma la renovación sola.')
param tlsCertificateUri string

@description('La identidad asignada por el usuario con la que Application Gateway lee el certificado (Key Vault Secrets User).')
param identityResourceId string

@description('El host de App Service de Jornada.Api (app-jornada-api-{env}.azurewebsites.net): resuelve a su private endpoint por la zona DNS privada.')
param apiBackendHost string

@description('El host de App Service de Jornada.Identity.')
param identityBackendHost string

@description('Solicitudes por minuto por IP antes de bloquear (la primera barrera de SEC-027 y SEC-055).')
@minValue(1)
param rateLimitPerMinute int

@description('Instancias mínimas y máximas del autoescalado.')
@minValue(2)
param minCapacity int

@description('Instancias máximas del autoescalado.')
param maxCapacity int

@description('Workspace de Log Analytics que recibe los diagnósticos.')
param workspaceResourceId string

@description('Etiquetas de los recursos.')
param tags object

var gatewayName = 'agw-jornada-${environmentName}'

module publicIp 'br/public:avm/res/network/public-ip-address:0.13.0' = {
  name: 'pip-jornada-agw-${environmentName}'
  params: {
    name: 'pip-jornada-agw-${environmentName}'
    location: location
    skuName: 'Standard'
    publicIPAllocationMethod: 'Static'
    availabilityZones: [
      1
      2
      3
    ]
    tags: tags
  }
}

// El WAF en modo Prevención con el Default Rule Set 2.1 (incluye las reglas de OWASP CRS 3.3) y el de bots. El límite por
// IP es generoso a propósito: una planta entera puede salir por una sola IP en el cambio de turno (SEC-055: 1,000 marcajes
// por minuto de un tenant), y el rate limiter de la Api ya prioriza el marcaje por tenant, usuario y dispositivo (05 §8).
module wafPolicy 'br/public:avm/res/network/application-gateway-web-application-firewall-policy:0.3.0' = {
  name: 'waf-jornada-${environmentName}'
  params: {
    name: 'waf-jornada-${environmentName}'
    location: location
    policySettings: {
      state: 'Enabled'
      mode: 'Prevention'
      requestBodyCheck: true
      // El tope de aceptación sigue al contrato (07 §1.1): la selfie (PUT image/jpeg, sin multipart) llega hasta 2 MB, el
      // lote de sincronización hasta 512 KB y el JSON hasta 256 KB; cada límite propio lo aplica la Api. Con un tope menor,
      // el WAF respondería 413 a un lote offline válido y los marcajes reales quedarían en el dispositivo (invariante 3,
      // D18). 2 MB es el máximo de WAF_v2 con DRS. La inspección sigue en los primeros 128 KB.
      requestBodyInspectLimitInKB: 128
      maxRequestBodySizeInKb: 2048
      // Solo cuenta multipart/form-data con archivo: los adjuntos (10 MB, 07) van por SAS, no por el gateway.
      fileUploadLimitInMb: 10
      // Los registros del WAF no guardan el contenido de la solicitud: argumentos, cuerpo, cookies ni el token
      // (invariante 9). La IP del cliente sí se guarda: es un dato de seguridad con 1 año de retención (08, D13).
      logScrubbing: {
        state: 'Enabled'
        scrubbingRules: [
          {
            matchVariable: 'RequestArgNames'
            selectorMatchOperator: 'EqualsAny'
            state: 'Enabled'
          }
          {
            matchVariable: 'RequestPostArgNames'
            selectorMatchOperator: 'EqualsAny'
            state: 'Enabled'
          }
          {
            matchVariable: 'RequestJSONArgNames'
            selectorMatchOperator: 'EqualsAny'
            state: 'Enabled'
          }
          {
            matchVariable: 'RequestCookieNames'
            selectorMatchOperator: 'EqualsAny'
            state: 'Enabled'
          }
          {
            matchVariable: 'RequestHeaderNames'
            selectorMatchOperator: 'Equals'
            selector: 'Authorization'
            state: 'Enabled'
          }
        ]
      }
    }
    managedRules: {
      managedRuleSets: [
        {
          ruleSetType: 'Microsoft_DefaultRuleSet'
          ruleSetVersion: '2.1'
          // 920420 bloquea los tipos de contenido fuera de su lista, que no incluye image/jpeg: la selfie del contrato
          // (PUT /punches/{clientPunchId}/selfie) nunca llegaría y el marcaje quedaría en revisión por la infraestructura
          // (D18). La Api valida el tipo de contenido de cada endpoint (415).
          ruleGroupOverrides: [
            {
              ruleGroupName: 'PROTOCOL-ENFORCEMENT'
              rules: [
                {
                  ruleId: '920420'
                  state: 'Disabled'
                }
              ]
            }
          ]
        }
        {
          ruleSetType: 'Microsoft_BotManagerRuleSet'
          ruleSetVersion: '1.1'
        }
      ]
    }
    customRules: [
      {
        name: 'LimitePorIp'
        priority: 10
        ruleType: 'RateLimitRule'
        rateLimitDuration: 'OneMin'
        rateLimitThreshold: rateLimitPerMinute
        groupByUserSession: [
          {
            groupByVariables: [
              {
                variableName: 'ClientAddr'
              }
            ]
          }
        ]
        // Toda solicitud cuenta: la condición es "la IP no es 255.255.255.255", que nunca llega.
        matchConditions: [
          {
            matchVariables: [
              {
                variableName: 'RemoteAddr'
              }
            ]
            operator: 'IPMatch'
            negationConditon: true
            matchValues: [
              '255.255.255.255/32'
            ]
          }
        ]
        action: 'Block'
        state: 'Enabled'
      }
    ]
    tags: tags
  }
}

// Las referencias internas de la puerta de enlace se arman con su propio nombre.
func gatewayChild(gateway string, type string, name string) string =>
  resourceId('Microsoft.Network/applicationGateways/${type}', gateway, name)

// Un sitio por nombre público: los tres van por HTTPS al backend de su app. verify. sirve la verificación pública de la Api
// (05 §5.7).
var sites = [
  {
    name: 'app'
    backend: 'api'
  }
  {
    name: 'id'
    backend: 'identity'
  }
  {
    name: 'verify'
    backend: 'api'
  }
]

var httpsListeners = [
  for site in sites: {
    name: '${site.name}-https'
    properties: {
      frontendIPConfiguration: {
        id: gatewayChild(gatewayName, 'frontendIPConfigurations', 'public')
      }
      frontendPort: {
        id: gatewayChild(gatewayName, 'frontendPorts', 'https')
      }
      protocol: 'Https'
      hostName: '${site.name}.${publicDomain}'
      requireServerNameIndication: true
      sslCertificate: {
        id: gatewayChild(gatewayName, 'sslCertificates', 'tls')
      }
    }
  }
]

var httpListeners = [
  for site in sites: {
    name: '${site.name}-http'
    properties: {
      frontendIPConfiguration: {
        id: gatewayChild(gatewayName, 'frontendIPConfigurations', 'public')
      }
      frontendPort: {
        id: gatewayChild(gatewayName, 'frontendPorts', 'http')
      }
      protocol: 'Http'
      hostName: '${site.name}.${publicDomain}'
    }
  }
]

var redirects = [
  for site in sites: {
    name: '${site.name}-to-https'
    properties: {
      redirectType: 'Permanent'
      targetListener: {
        id: gatewayChild(gatewayName, 'httpListeners', '${site.name}-https')
      }
      includePath: true
      includeQueryString: true
    }
  }
]

var routingRules = [
  for (site, i) in sites: {
    name: site.name
    properties: {
      ruleType: 'Basic'
      priority: 100 + i * 10
      httpListener: {
        id: gatewayChild(gatewayName, 'httpListeners', '${site.name}-https')
      }
      backendAddressPool: {
        id: gatewayChild(gatewayName, 'backendAddressPools', site.backend)
      }
      backendHttpSettings: {
        id: gatewayChild(gatewayName, 'backendHttpSettingsCollection', 'https')
      }
    }
  }
]

var redirectRules = [
  for (site, i) in sites: {
    name: '${site.name}-redirect'
    properties: {
      ruleType: 'Basic'
      priority: 200 + i * 10
      httpListener: {
        id: gatewayChild(gatewayName, 'httpListeners', '${site.name}-http')
      }
      redirectConfiguration: {
        id: gatewayChild(gatewayName, 'redirectConfigurations', '${site.name}-to-https')
      }
    }
  }
]

module gateway 'br/public:avm/res/network/application-gateway:0.10.0' = {
  name: gatewayName
  params: {
    name: gatewayName
    location: location
    sku: 'WAF_v2'
    availabilityZones: [
      1
      2
      3
    ]
    autoscaleMinCapacity: minCapacity
    autoscaleMaxCapacity: maxCapacity
    enableHttp2: true
    firewallPolicyResourceId: wafPolicy.outputs.resourceId
    managedIdentities: {
      userAssignedResourceIds: [
        identityResourceId
      ]
    }
    // TLS 1.2 como mínimo y 1.3, solo con suites fuertes (05 §18.3).
    sslPolicyType: 'Predefined'
    sslPolicyName: 'AppGwSslPolicy20220101S'
    sslCertificates: [
      {
        name: 'tls'
        properties: {
          keyVaultSecretId: tlsCertificateUri
        }
      }
    ]
    gatewayIPConfigurations: [
      {
        name: 'gateway'
        properties: {
          subnet: {
            id: subnetResourceId
          }
        }
      }
    ]
    frontendIPConfigurations: [
      {
        name: 'public'
        properties: {
          publicIPAddress: {
            id: publicIp.outputs.resourceId
          }
        }
      }
    ]
    frontendPorts: [
      {
        name: 'https'
        properties: {
          port: 443
        }
      }
      {
        name: 'http'
        properties: {
          port: 80
        }
      }
    ]
    // El host de App Service resuelve a su private endpoint por la zona privatelink.azurewebsites.net enlazada a la VNet.
    backendAddressPools: [
      {
        name: 'api'
        properties: {
          backendAddresses: [
            {
              fqdn: apiBackendHost
            }
          ]
        }
      }
      {
        name: 'identity'
        properties: {
          backendAddresses: [
            {
              fqdn: identityBackendHost
            }
          ]
        }
      }
    ]
    // HTTPS también hacia la app, con el host de App Service (su certificado): la app recibe el nombre público en
    // X-Original-Host y la IP del cliente en X-Forwarded-For, y solo debe confiar en ellos desde snet-agw (SEC-020,
    // ADR-IMP-001).
    probes: [
      {
        name: 'alive'
        properties: {
          protocol: 'Https'
          path: '/alive'
          interval: 30
          timeout: 30
          unhealthyThreshold: 3
          pickHostNameFromBackendHttpSettings: true
          match: {
            statusCodes: [
              '200-399'
            ]
          }
        }
      }
    ]
    backendHttpSettingsCollection: [
      {
        name: 'https'
        properties: {
          protocol: 'Https'
          port: 443
          cookieBasedAffinity: 'Disabled'
          pickHostNameFromBackendAddress: true
          requestTimeout: 60
          probe: {
            id: gatewayChild(gatewayName, 'probes', 'alive')
          }
        }
      }
    ]
    // Por cada nombre, un listener HTTPS y uno HTTP que solo redirige a HTTPS (las apps además mandan HSTS).
    httpListeners: concat(httpsListeners, httpListeners)
    redirectConfigurations: redirects
    requestRoutingRules: concat(routingRules, redirectRules)
    // Solo los registros del WAF, con el contenido de la solicitud borrado (arriba). Sin el registro de acceso: lleva la URL
    // completa, y la cadena de consulta puede llevar el texto de una búsqueda (invariante 9).
    diagnosticSettings: [
      {
        workspaceResourceId: workspaceResourceId
        logAnalyticsDestinationType: 'Dedicated'
        logCategoriesAndGroups: [
          {
            category: 'ApplicationGatewayFirewallLog'
          }
        ]
      }
    ]
    tags: tags
  }
}

@description('La IP pública del entorno, para los registros DNS de app., id. y verify.')
output publicIpAddress string = publicIp.outputs.ipAddress

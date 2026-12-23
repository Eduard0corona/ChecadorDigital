# ADR-009 — Hosting en Azure App Service Premium v3 zone-redundant con Application Gateway WAF_v2

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D4 (Azure) · `mechanism`: **propuesto** (App Service Premium v3 + Application Gateway WAF) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- Hay que alojar tres procesos .NET 10 sin estado (`Jornada.Api`, `Jornada.Identity`, `Jornada.Worker`) en Mexico Central (D4, D12) con redundancia de zona (D12) y WAF (SEC-038).
- 08 no pudo verificar Container Apps ni App Service en Mexico Central.
- La verificación de este documento (13-nov-2026) encontró lo siguiente:
  - **App Service** aparece en la lista oficial de regiones de Premium v4 que incluye Mexico Central, aunque **sin zonas** para Pv4.
  - Los planes Premium v2/v3 admiten redundancia de zona "en cualquier región con zonas".
  - **Container Apps** solo aparece en un listado no oficial.
  - **Application Gateway v2** admite zonas "en todas las regiones con zonas".
- El dueño es desarrollador .NET; App Service es la plataforma más conocida en ese ecosistema.

## Decisión

1. **Azure App Service para Linux con contenedores**, en un plan **Premium v3** (P1v3 en el piloto, P2v3 en el año 1) **zone-redundant** con al menos 2 instancias. Las tres apps comparten plan en el MVP; desde el año 1 se separa un plan web (Api, Identity) de un plan worker.
2. **Imágenes** generadas con `dotnet publish -t:PublishContainer` (sin Dockerfile), escaneadas con Trivy, firmadas con *artifact attestations* y guardadas en ACR. El registro no contiene datos personales, así que puede ubicarse fuera de México si ACR no estuviera en la región.
3. **Slots** `staging` por app, con *warm-up* y *swap*. *Health checks* en `/health/ready`. *Always On* en el Worker. Autoescalado por CPU y cola, más **perfiles programados** antes de los picos de entrada.
4. **Borde:** **Application Gateway WAF_v2** zone-redundant, con política TLS moderna (1.2 como mínimo, 1.3 preferido), OWASP CRS, regla de rate limit por IP, listeners `app.`, `id.` y `verify.`, y certificados en Key Vault. La ruta de importación CSV (`POST /api/v1/imports`, D57) tiene una **política WAF propia por ruta**, una excepción acotada que se documenta aquí y no en un ADR nuevo (resolución delegada del dueño del 12-dic-2026, PR #336): admite su cuerpo (≤ 25 MB, 26,214,400 bytes; 07 §1.1) sin desactivar la inspección, y no relaja los límites ni los controles globales, que siguen para el resto de las rutas. Como el WAF no garantiza inspeccionar todo un cuerpo *multipart* de ese tamaño (su límite de inspección es menor), la API y el Worker validan el contenido completo (07 §1.11). Qué parte del *multipart* inspecciona realmente el WAF y los límites efectivos de gateway, App Service y API se verifican en staging (punto 6).
5. **Red:** las apps tienen el acceso público **deshabilitado** y reciben tráfico por private endpoint desde Application Gateway. La integración de VNet de salida se usa para llegar a SQL, Storage y Key Vault por private endpoint. El Worker no tiene entrada.
6. **Validación previa a prod:**
   - `az appservice list-locations --sku P1V3 --linux-workers-enabled`.
   - Creación de un plan con `zoneRedundant: true` en staging.
   - SKU WAF_v2 en la región.
   - Ruta de importación (D57): qué parte del cuerpo *multipart* inspecciona la política por ruta, que un cuerpo de 25 MB pase y uno mayor reciba `413` en gateway, App Service y API (también con `Transfer-Encoding: chunked`), y que el resto de las rutas conserve los límites globales.
   - **Plan B:** si Pv3 ZR no se ofrece, usar Pv4 sin ZR con 3 instancias (el RTO ante falla de zona pasa a minutos, mientras la plataforma reubica instancias) y reevaluar Container Apps cuando esté verificado.

## Alternativas consideradas

| Alternativa | Por qué no (por ahora) |
|---|---|
| Azure Container Apps | Disponibilidad en Mexico Central no verificada oficialmente. Sería buena opción (KEDA, Jobs) y se puede migrar después porque ya usamos contenedores |
| AKS | Sobredimensionado: operación de clúster, actualizaciones y seguridad de nodos para un equipo de una persona |
| App Service con despliegue de código (zip) | Funciona, pero los contenedores dan paridad entre entornos y portabilidad hacia Container Apps |
| Azure Front Door (WAF global) | El TLS termina en POP posiblemente fuera de México; agrega un componente global. Application Gateway mantiene todo en la región |
| Sin WAF (solo restricciones de App Service) | Incumple SEC-038 |
| Azure DDoS Network Protection | ≈ US$ 3,000/mes; desproporcionado en el MVP; se reevalúa en el año 2 |

## Consecuencias

- **Positivas:** plataforma conocida y documentada; zonas, slots y autoescalado administrados; tráfico y TLS dentro de México; costo predecible.
- **Negativas:** costo fijo del WAF (~US$ 350–450/mes) desde el piloto; con planes compartidos, el Worker compite por CPU con la API en el MVP (se separa en el año 1); la redundancia de zona de Pv3 en Mexico Central debe confirmarse en la práctica.

## Estado

Propuesto — 13-nov-2026. Condicionado a la validación del punto 6 (SEC-059).

## Trazabilidad

D4, D12, D57; RNF-001, RNF-002, RNF-003, RNF-005; SEC-031, SEC-038, SEC-053, SEC-059; 08 §4.8; 05 §2.2, §18.3, §19.1; 07 §1.1, §1.11.

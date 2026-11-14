# ADR-022 — Mapas con MapLibre GL JS y teselas PMTiles autohospedadas en Mexico Central

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: derivado — D12 (residencia) vía D45 del coordinador · `mechanism`: **propuesto** (MapLibre + PMTiles autohospedado) · `approvedScope`: Ninguno del dueño todavía (D45 es del coordinador) · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- La auditoría independiente de la v0.1 (hallazgo **A-09**) detectó dos propuestas incompatibles: 09 (SUPUESTO-UX-09) usaba **Leaflet + react-leaflet + Leaflet-Geoman** con teselas de un proveedor externo (preferentemente Azure Maps), y 05 §7.2 y 10 (SUPUESTO P-05) usaban **MapLibre GL + PMTiles** en Blob propio.
- La decisión afecta dependencias, tráfico de teselas, costo y **residencia (D12/D22)**: cada solicitud de tesela revela al proveedor la zona que se consulta. En el mapa de marcajes (RF-REP-014) o al revisar un marcaje en riesgo, eso equivale a enviar a un tercero la ubicación aproximada de un trabajador.
- Azure Maps no ofrece México como geografía de datos. D42 es la **única** excepción de residencia aprobada (correo), y no cubre mapas.
- Usos de mapa en el MVP: editor de geocercas (UX-092), mapa de marcajes (RF-REP-014, REP-023), revisión de evidencia de ubicación en web (D31: mapas solo en web) y fijar con *pin* el domicilio de teletrabajo.

## Decisión

1. **Librería:** **MapLibre GL JS** (licencia BSD-3) en la web, con un *wrapper* propio `@jornada/map` en `packages/` (componentes `MapView`, `GeofenceEditor` y `PunchMarkers`) para que los agentes no toquen la API de bajo nivel. Dibujo y edición de círculos y polígonos con **Terra Draw** (adaptador MapLibre) o `maplibre-gl-draw`; la elección final se toma en BLK-F1-010 con un prototipo de un día.
2. **Teselas:** mapa base vectorial **PMTiles** de México (derivado de OpenStreetMap, p. ej. de Protomaps), alojado en un contenedor Blob privado de **Mexico Central** y servido por la API con lectura por rangos (HTTP Range), **sin CDN global**. Actualización trimestral del archivo por un job. Atribución ODbL «© OpenStreetMap contributors» visible en el mapa.
3. **Sin terceros en tiempo de ejecución:** la CSP (`connect-src`, `img-src`, `worker-src`) limita el mapa al origen propio; fuentes y *sprites* del estilo también se autohospedan.
4. **Geocodificación:** en el MVP, el centro de trabajo se ubica con *pin* manual o pegando coordenadas; el municipio y la zona horaria se resuelven **localmente** con el Marco Geoestadístico del INEGI (05 §7.2). Geocodificación de direcciones con un servicio externo en **Fase 2**, y solo para domicilios de centros de trabajo (datos de la empresa), nunca para coordenadas o domicilios de trabajadores.
5. **Móvil:** sin mapas en el MVP (D31). Si en una fase posterior se necesitan, se usa MapLibre React Native con las mismas teselas.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Leaflet + teselas de Azure Maps | Azure Maps no tiene geografía México; las solicitudes de teselas revelarían ubicaciones consultadas a un tercero fuera de México sin excepción aprobada |
| Leaflet + PMTiles (`protomaps-leaflet`) | Viable, pero Leaflet renderiza vectores con un plugin; MapLibre es nativo para teselas vectoriales y tiene mejor rendimiento con muchos marcadores |
| Teselas públicas de OpenStreetMap (tile.openstreetmap.org) | Su política de uso prohíbe tráfico comercial intensivo y expone ubicaciones a un tercero |
| Mapbox GL | Licencia y costo por carga de mapa; proveedor fuera de México |

## Consecuencias

- **Positivas:** cumplimiento de D12 sin una excepción nueva; costo bajo y predecible (almacenamiento de un archivo de algunos GB y egress); funciona aunque falle un proveedor externo; prueba automatizable de que no hay conexiones a terceros.
- **Negativas:** hay que mantener el archivo PMTiles (job trimestral) y el estilo del mapa; sin autocompletado de direcciones en el MVP (el *pin* manual es algo más lento para RH); se agrega el *wrapper* `@jornada/map` al trabajo de frontend.

## Estado

Propuesto — 13-nov-2026 · v0.2 · tomado por el coordinador al atender la auditoría (D45). Sustituye SUPUESTO-UX-09 (09) y SUPUESTO P-05 (10).

## Trazabilidad

D12, D22, D31, D45; auditoría A-09; RF-VER-001, RF-VER-002, RF-REP-014; REP-023; UX-092; PRV-030; SEC-059; 05 §7.2; BLK-F1-010; TST-097.

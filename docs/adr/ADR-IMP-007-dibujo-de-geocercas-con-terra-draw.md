# ADR-IMP-007 · El dibujo de las geocercas en el mapa: Terra Draw

## Contexto

- ADR-022 §1 elige MapLibre GL JS para la web, con un *wrapper* propio `@jornada/map` (`MapView`, `GeofenceEditor`, `PunchMarkers`). Para dibujar y editar círculos y polígonos propone "Terra Draw (adaptador MapLibre) o `maplibre-gl-draw`", y deja la elección final para BLK-F1-010.
- RF-ADM-004 y UX-092 piden dibujar la zona de un centro como **círculo** (50 a 2,000 m, RF-VER-002) o **polígono** (hasta 50 vértices), moverla y ajustarla antes de guardarla. 07 `GeofenceDraft` guarda un círculo por su centro y su radio en metros.
- La API mide un círculo sobre el elipsoide (ADR-IMP-006). Un círculo dibujado en píxeles de Web Mercator no sería un círculo en el terreno: a la latitud de México su radio cambia con la dirección y con la latitud.
- La CSP es estricta (SEC-044, ADR-022 §3): nada de `unsafe-eval` ni de *workers* de `blob:`.
- Las licencias deben estar en la lista de 05 §3.4.1 (D52).

## Decisión

1. **Terra Draw** (`terra-draw` 1.40, MIT) con su adaptador **`terra-draw-maplibre-gl-adapter`** (1.5, MIT) dibuja las geocercas en `GeofenceEditor`, con tres modos:
   - **círculo** con `projection: 'globe'` y 64 segmentos: el radio se mide en metros sobre la esfera, no en píxeles;
   - **polígono**;
   - **selección**, que mueve la zona, ajusta el radio del círculo desde su borde con el centro fijo y mueve, agrega o borra los vértices del polígono.
2. **El editor nunca decide si una zona es válida.** Reporta la zona en los términos de la API (el centro y el radio, o los vértices con seis decimales) y la API responde con sus reglas.
3. **El centro de un círculo** sale de sus vértices, porque Terra Draw no lo guarda: es el promedio de sus vectores unitarios llevado a la esfera, que para vértices a la misma distancia y con rumbos parejos es el centro exacto. El radio es la distancia media a los vértices, en metros enteros.
4. **Terra Draw solo vive dentro de `@jornada/map`.** Las pantallas usan `GeofenceEditor` y `DrawnShape`, nunca la librería.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| `maplibre-gl-draw` (ISC) | No tiene modo de círculo. Haría falta un modo de terceros (los de `mapbox-gl-draw`) o uno propio, y el radio quedaría en la proyección del mapa |
| Dibujo propio sobre los eventos de MapLibre | Arrastrar vértices, puntos medios, deshacer y la selección son cientos de líneas que Terra Draw ya prueba |
| Leaflet con Leaflet-Geoman | ADR-022 eligió MapLibre; sería un segundo motor de mapas |
| Solo coordenadas y radio, sin mapa | Es el editor alternativo de UX-092 (WCAG 2.5.7), no el principal: dibujar sobre el mapa es como un administrador reconoce su centro |

## Consecuencias

- **Positivas:**
  - un círculo dibujado es el que la API guarda: mismo centro y radio, con la diferencia entre la esfera y el elipsoide (hasta 0.5 %, unos 9 m a 2 km) que ya acepta ADR-IMP-006 para la vista;
  - sin `eval` ni *workers* propios: Terra Draw dibuja con capas GeoJSON de MapLibre y no pide abrir la CSP;
  - licencias MIT, sin dependencias transitivas nuevas fuera de la lista.
- **Negativas:**
  - Terra Draw guarda los 64 vértices del círculo, no su centro: el editor lo recalcula (las pruebas de `shapes.test.ts` lo sostienen hasta 2 km);
  - dibujar pide un puntero. El editor alternativo sin mapa es parte del formulario de 10g;
  - una actualización de Terra Draw, mayor o menor (publica menores seguido), puede cambiar sus modos o sus propiedades (`mode`, `radiusKilometers`): el catálogo fija la versión menor con `~` (`~1.40.0`, y `~1.5.0` el adaptador) y el lockfile la exacta, así que una menor nueva entra solo con un cambio explícito del catálogo, revisado con las pruebas del editor (`shapes.test.ts`, `GeofenceEditor.test.tsx`).

## Estado

Propuesto (BLK-F1-010, parte 10f-2). El cambio del texto de ADR-022 §1 va en un PR de documentación.

## Trazabilidad

`BLK-F1-010`; ADR-022 §1 y §3; D45, D52; RF-ADM-004; RF-VER-002; UX-092; 07 `GeofenceDraft`; ADR-IMP-006; SEC-044.

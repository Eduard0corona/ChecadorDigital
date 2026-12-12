# Mapa base: publicar los mosaicos de México

Los mapas de la web (el editor de geocercas, el mapa de marcajes, la revisión de un marcaje y el historial propio en `/mi`) dibujan un mapa base vectorial de OpenStreetMap. Lo sirve la API, por rangos, desde el contenedor `basemaps` de la cuenta de Storage del entorno, en Mexico Central. Ningún proveedor de mosaicos ve la zona que alguien consulta, porque esa zona puede decir dónde estuvo un trabajador (ADR-022, D45; nota de BLK-F1-010, §12). La app móvil no muestra mapas en el MVP (D31, ADR-022 §5).

Nadie descarga nada de Protomaps automáticamente: **operación publica los archivos** y la API los lee en cuanto están.

- **Sin el archivo,** la API responde `404 BasemapUnavailable` y el mapa base no se dibuja. Las geocercas, la simulación y el marcaje siguen funcionando.
- **Con un archivo nuevo,** los mapas abiertos lo toman solos: el cliente de PMTiles compara la ETag de cada respuesta y, si cambió, vuelve a empezar con el archivo nuevo.

Hay que repetir esta guía **cada trimestre** (ADR-022) y en cada entorno nuevo. Las fuentes y los íconos (§3) solo cambian cuando cambia el estilo del mapa.

## 1. Lo que necesitas

- **La herramienta `pmtiles`** (go-pmtiles, licencia BSD-3-Clause): un solo ejecutable sin dependencias. Descarga el de tu sistema desde [github.com/protomaps/go-pmtiles/releases](https://github.com/protomaps/go-pmtiles/releases).
- **Azure CLI**, con tu sesión iniciada (`az login`).
- **El rol *Storage Blob Data Contributor*** en el contenedor `basemaps` de la cuenta del entorno (`stjornada<entorno>`), con tu identidad de Entra ID. Es el mismo rol y el mismo contenedor del [Marco Geoestadístico, §1](marco-geoestadistico.md#1-lo-que-necesitas), que dice cómo lo asigna el dueño. Las apps solo tienen *Reader*.
- **Un camino a la red privada del entorno.** Storage solo acepta conexiones por su private endpoint (SEC-038). Mientras el dueño no decida ese acceso ([Arranque de Azure, §7](azure-bootstrap.md#7-pendiente-acceso-a-la-red-privada)), los archivos no se pueden subir y el mapa base no se dibuja.
- **Varios GB libres** en disco para el recorte.

## 2. Recortar México de una compilación de Protomaps

Protomaps publica cada día una compilación del planeta (unos 120 GB, niveles de zoom 0 a 15) derivada de OpenStreetMap.

1. En [maps.protomaps.com/builds](https://maps.protomaps.com/builds), copia la URL del archivo `.pmtiles` de la compilación más reciente. Protomaps solo conserva las compilaciones de la última semana, y no recomienda usar sus URL desde una app: por eso se copia el recorte a nuestro contenedor.
2. Recorta México sin descargar el planeta. `pmtiles extract` lee de la URL solo las partes del recuadro:

   ```bash
   pmtiles extract "<URL de la compilación>" mexico.pmtiles --bbox=-118.6,14.4,-86.5,32.8
   ```

   - El recuadro va de la isla Guadalupe a Cozumel y de la frontera con Guatemala a la de Estados Unidos (longitud y latitud, oeste-sur-este-norte). Lleva también franjas de los países vecinos; no estorban.
   - Deja todos los niveles de zoom: el editor de geocercas dibuja círculos de 50 m, que necesitan el nivel 15. No uses `--maxzoom`.
   - `--download-threads=8` lo acelera.
3. Revisa el recorte:

   ```bash
   pmtiles verify mexico.pmtiles
   ```

   ```bash
   pmtiles show mexico.pmtiles
   ```

   `verify` no debe reportar errores. `show` debe decir que los mosaicos son vectoriales (`mvt`), con zoom de 0 a 15 y los límites del recuadro.

## 3. Las fuentes y los íconos del estilo

El estilo del mapa pide sus fuentes (glifos) y sus íconos (sprites) a la API, no a GitHub ni a otro sitio (ADR-022 §3). Salen del repositorio [protomaps/basemaps-assets](https://github.com/protomaps/basemaps-assets).

1. Descarga y descomprime [su ZIP](https://github.com/protomaps/basemaps-assets/archive/refs/heads/main.zip). Queda la carpeta `basemaps-assets-main`.
2. Sube las fuentes. Cada carpeta de `fonts/` es una fuente (`Noto Sans Regular`, `Noto Sans Medium`, …) con sus bloques `0-255.pbf`, `256-511.pbf`, …:

   ```bash
   az storage blob upload-batch --auth-mode login --account-name stjornada<entorno> --destination basemaps --destination-path protomaps/fonts --source basemaps-assets-main/fonts --pattern "*.pbf" --overwrite
   ```

3. Sube los íconos de la versión 4 (`light.json`, `light.png`, `light@2x.json`, `light@2x.png`, y lo mismo para `dark`, `white`, `black` y `grayscale`):

   ```bash
   az storage blob upload-batch --auth-mode login --account-name stjornada<entorno> --destination basemaps --destination-path protomaps/sprites --source basemaps-assets-main/sprites/v4 --overwrite
   ```

La API solo sirve fuentes con nombres de letras y dígitos ASCII separados por espacios, y bloques de 256 puntos de código hasta el `65280-65535.pbf`; íconos con nombres en minúsculas, `.json` o `.png`. Cualquier otro archivo del contenedor (los municipios del INEGI) nunca sale por estas rutas.

## 4. Subir el recorte

```bash
az storage blob upload --auth-mode login --account-name stjornada<entorno> --container-name basemaps --name protomaps/mexico.pmtiles --file mexico.pmtiles --overwrite
```

El nombre del blob es fijo: `protomaps/mexico.pmtiles`. El reemplazo es atómico: la API lee el archivo anterior o el nuevo, nunca una mezcla, y el nuevo trae otra ETag.

## 5. Cómo saber que quedó

```bash
az storage blob show --auth-mode login --account-name stjornada<entorno> --container-name basemaps --name protomaps/mexico.pmtiles --query "{bytes:properties.contentLength, etag:properties.etag, fecha:properties.lastModified}"
```

Con una sesión de la web, `GET /api/v1/map/basemap` con la cabecera `Range: bytes=0-16383` responde:

| Respuesta | Qué pasó | Qué hacer |
|---|---|---|
| `206`, con un cuerpo que empieza con `PMTiles` | El archivo está publicado. | Nada. |
| `404 BasemapUnavailable` | Falta `protomaps/mexico.pmtiles`, o el entorno no tiene el contenedor configurado (`Basemaps__ContainerUri`). | Súbelo (§4), o revisa el despliegue. |
| `400 InvalidRange` | La solicitud no pidió un solo rango de a lo más 16 MiB. | Es un error del cliente, no del archivo. |

Lo mismo para una fuente (`GET /api/v1/map/glyphs/Noto Sans Regular/0-255.pbf`) y un ícono (`GET /api/v1/map/sprites/light.json`): `200` si están, `404 BasemapUnavailable` si faltan.

La API no registra qué rangos pide cada persona: guardarlo sería guardar la zona que miró.

## 6. Licencias y atribución

- **Los mosaicos** son una obra producida de OpenStreetMap bajo la Open Database License (ODbL): el mapa debe mostrar «© OpenStreetMap contributors» con su enlace (ADR-022 §2). El componente del mapa (10f-2) pone esa atribución y la de Protomaps.
- **El diseño del estilo** es CC0; **el código de Protomaps y `pmtiles`**, BSD-3-Clause.
- **Las fuentes** son Noto Sans, bajo la SIL Open Font License (`fonts/OFL.txt` del ZIP); **los íconos** derivan de tangrams/icons, con licencia MIT.
- Protomaps pide que un servicio de mosaicos basado en sus archivos no se llame "Protomaps". El nuestro no es un servicio público: solo lo usan las apps de Checador Digital.

## 7. Lo que estos archivos no llevan

- **Datos personales:** ninguno. Son datos públicos de OpenStreetMap.
- **Datos del tenant:** ninguno. El mismo archivo sirve a todas las organizaciones, y por eso cualquier persona con sesión puede pedirlo.

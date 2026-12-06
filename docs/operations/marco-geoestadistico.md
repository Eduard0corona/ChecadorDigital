# Marco Geoestadístico: publicar los municipios del INEGI

La referencia legible de un marcaje ("Culiacán, Sin.") y la zona horaria sugerida de un centro salen de `plat.Municipality`: los límites de los municipios del Marco Geoestadístico del INEGI, consultados dentro de SQL Server. Ninguna coordenada sale de la base (05 §7.2, BLK-F1-010).

Nadie descarga nada del INEGI automáticamente: **operación publica el archivo** en el contenedor `basemaps` de la cuenta de Storage de cada entorno, y el Worker lo carga.

- **`MunicipalitiesJob`** corre el día 4 de cada mes a las 04:17 (hora del centro de México), en la cola `maintenance`.
- **Primera carga:** al arrancar, si la tabla está vacía, el Worker lo corre de inmediato. Así, el primer despliegue o el primer arranque después de publicar el archivo no esperan al día 4.
- **Reemplazo completo:** cada carga reemplaza todos los municipios en una sola transacción. El localizador ve la base anterior o la nueva, nunca la mitad.

Hay que repetir esta guía cuando el INEGI publique una edición nueva del Marco Geoestadístico (normalmente una vez al año) y en cada entorno nuevo.

## 1. Lo que necesitas

- **GDAL 3.8 o posterior**, por su `ogr2ogr`. Se instala, por ejemplo, con `brew install gdal`, `apt install gdal-bin` o el instalador OSGeo4W en Windows.
- **Azure CLI**, con tu sesión iniciada (`az login`).
- **El rol *Storage Blob Data Contributor*** en el contenedor `basemaps` de la cuenta del entorno (`stjornada<entorno>`), con tu identidad de Entra ID. La cuenta no acepta llaves compartidas ni SAS. Bicep solo da *Reader* a las apps, así que el dueño te asigna el rol una vez:

  ```bash
  az role assignment create --assignee "<tu object id>" --role "Storage Blob Data Contributor" --scope "$(az storage account show --name stjornada<entorno> --query id -o tsv)/blobServices/default/containers/basemaps"
  ```
- **Un camino a la red privada del entorno.** Storage solo acepta conexiones por su private endpoint (SEC-038), como Key Vault y SQL. Mientras el dueño no decida ese acceso ([Arranque de Azure, §7](azure-bootstrap.md#7-pendiente-acceso-a-la-red-privada)), el archivo no se puede subir y la referencia queda vacía. El marcaje no se detiene: sin municipio, la referencia y la zona sugerida simplemente no aparecen.

## 2. Descargar el Marco Geoestadístico

1. En el sitio del INEGI ([inegi.org.mx/temas/mg](https://www.inegi.org.mx/temas/mg/)), descarga la edición más reciente del Marco Geoestadístico **nacional** (el archivo de todo el país, no el de una entidad).
2. Descomprímelo. El archivo de los municipios es `conjunto_de_datos/00mun.shp`, con sus archivos `.dbf`, `.shx`, `.prj` y `.cpg` al lado. Trae los campos `CVEGEO` (la clave de cinco dígitos), `CVE_ENT`, `CVE_MUN` y `NOMGEO` (el nombre), en la proyección cónica conforme de Lambert del INEGI, en metros.

## 3. Convertirlo

El Worker lee **GeoJSON Text Sequences** (RFC 8142): un `Feature` por línea, en longitud y latitud (EPSG:4326), con `CVEGEO` y `NOMGEO`.

```bash
ogr2ogr -f GeoJSONSeq -t_srs EPSG:4326 -lco RS=NO -lco COORDINATE_PRECISION=6 -select CVEGEO,NOMGEO municipios.geojsons conjunto_de_datos/00mun.shp
```

- `-t_srs EPSG:4326` cambia los metros de Lambert por grados. Un archivo que se quede en metros se rechaza completo.
- `COORDINATE_PRECISION=6` deja seis decimales (unos 11 cm), de sobra para saber en qué municipio cae un punto, y reduce el archivo a la mitad.
- No hace falta simplificar los límites.
  - Si el archivo comprimido pasa de 512 MB, simplifícalo con una herramienta que conserve las fronteras compartidas entre municipios, como `mapshaper` con `-simplify keep-shapes`.
  - `ogr2ogr -simplify` no sirve: simplifica cada municipio por separado y abre huecos entre vecinos.

Revisa el resultado antes de subirlo:

```bash
wc -l municipios.geojsons
```

Debe dar el número de municipios de la edición, unos 2,475. El Worker rechaza un archivo con menos de 2,400 municipios o con municipios de menos de 32 entidades.

```bash
head -c 400 municipios.geojsons
```

Debe empezar con `{ "type": "Feature", "properties": { "CVEGEO": "01001", "NOMGEO": "Aguascalientes" }`, y las coordenadas deben ser como `-102.29…, 21.88…`, no como `2470000…`.

- **Si los acentos salen mal** (`AguascalientesÃ` en lugar de `Aguascalientes`), el `.dbf` de esa edición viene en Latin-1. Repite la conversión agregando `-oo ENCODING=ISO-8859-1`.
- **Cómo corrige el Worker los anillos:** un anillo en sentido contrario (como los guarda un shapefile) lo voltea. Un límite que se cruza a sí mismo lo repara.

## 4. Comprimirlo y subirlo

```bash
gzip -9 --keep municipios.geojsons
```

```bash
az storage blob upload --auth-mode login --account-name stjornada<entorno> --container-name basemaps --name inegi/municipios.geojsons.gz --file municipios.geojsons.gz --overwrite
```

El nombre del blob es fijo: `inegi/municipios.geojsons.gz`.

**Para cargarlo ya, sin esperar al día 4:**
- si la tabla está vacía, reinicia el Worker;
- si ya tenía municipios, lanza el job recurrente `municipalities` desde el panel de Hangfire, cuando exista, o espera al día 4.

## 5. Cómo saber si la carga funcionó

Todo queda en Application Insights del entorno, en los logs del Worker y en el contador `municipalities.updates`. El contador lleva la etiqueta `status`, con uno de tres valores:

| `status` | Log | Qué pasó | Qué hacer |
|---|---|---|---|
| `replaced` | 4341, información: "The local base of the municipalities now has N municipalities of 32 states." | La base tiene los municipios del archivo. | Nada. |
| `rejected` | 4342, error: "The file of the municipalities was rejected…", con el motivo | **La alerta.** El archivo no era lo que debía (en metros, cortado, de una sola entidad, con una línea que no es un municipio, más grande que los límites, o un límite que SQL Server no acepta). La base conserva lo que tenía. | Lee el motivo: nombra la línea y el límite, nunca un valor del archivo. Corrige la conversión (§3) y vuelve a subirlo. |
| `missing` | 4343, advertencia | El contenedor no tiene `inegi/municipios.geojsons.gz`. | Súbelo (§4). |

- **Si Blob Storage o SQL no responden,** el job falla y Hangfire lo reintenta. No cuenta como rechazo.
- **Si el Worker no pudo registrar el job al arrancar** (log 4344), el siguiente arranque lo registra.

## 6. Lo que este archivo no lleva

- **Datos personales:** ninguno. Es geografía pública del INEGI.
- **Zona horaria:** el Marco Geoestadístico no la trae. La del municipio sale de la base de zonas horarias (la de su entidad, o la propia de los 31 municipios que la base nombra; nota de BLK-F1-010, §6).
- **Abreviatura de la entidad** ("Sin."): tampoco la trae. Sale del catálogo de claves del INEGI, en el código.

# BLK-F1-029 — Motor de exportación, plantillas y bitácora (Reporting y Platform)

> **Estado (8-dic-2026):** en curso. Parte 29a (núcleo puro de la plantilla, §1) en este PR.
>
> El bloque (10 BLK-F1-029) genera, de forma asíncrona, las exportaciones para la autoridad a partir de plantillas versionadas del catálogo de la plataforma, con motivo, referencia y bitácora (RF-AUT-001, 002, 005, 006; NRM-057; PRV-035; SEC-054 en parte; D39). Sus dependencias (BLK-F1-001, 017, 019 y 020) están fusionadas. Ya existen: la tabla `plat.AuthorityExportTemplate` (sin dominio, endpoints ni semilla; la semilla del catálogo tiene `authority_export_format = null`), la cola `JornadaQueues.Exports` (sin consumidor), el contenedor `exports` en Bicep (sin política de ciclo de vida), el permiso `Export.Authority` (`PermissionMatrix`: RH, `TenantAdmin` y Auditor con concesión explícita), `RequireRecentAuthentication()` y las acciones `ExportRequested` y `ExportDownloaded` del vocabulario de la bitácora (sin uso). Plan de partes:
>
> 1. **29a — núcleo puro de la plantilla** (§1): el vocabulario de campos por conjunto de datos y la definición de una plantilla (`Platform.Contracts`), el lector estricto de `DefinitionJson` (Platform) y, en Reporting, el texto de cada valor por su tipo y formato, las columnas de un archivo con las sensibles vacías por defecto y el escritor CSV. Sin esquema ni endpoints.
> 2. **29b — reglas de la solicitud y del trabajo:** motivo (inspección, juicio, auditoría interna, solicitud del trabajador, otro) y referencia obligatorios (RF-AUT-005 CA1), justificación de lo sensible (RF-AUT-002 CA2), periodo dentro de la retención, máquina de estados de `ExportJob` (`Queued`, `Running`, `Completed`, `Failed`, `Cancelled`, `Expired`), caducidad de 7 días y token del enlace de descarga (HMAC, ≤ 24 h, ligado a sesión y usuario; D39).
> 3. **29c — catálogo de plantillas:** dominio y endpoints de plataforma (`/platform/authority-export-templates`: borrador, publicar, retirar, con el lector de 29a), semilla `JORNADA-PROPIA` v1 (RN-242: `authority_export_format = null` es el formato propio), la plantilla vigente en una fecha y las anteriores para regenerar (RN-242, RF-AUT-006), el contrato de consulta para Reporting, y RF-AUT-006 CA1 con la plantilla ficticia "STPS-prueba".
> 4. **29d — esquema `rep`:** `rep.ExportJob` y `rep.ExportFile` con RLS, clases de tabla y el índice de 06.
> 5. **29e — API de solicitud:** `POST /exports/authority` (reautenticación, `Idempotency-Key`, 202 con `Location`), `GET /exports`, `GET /exports/{id}`, `POST /exports/{id}/cancel` y la entrada `ExportRequested` de la bitácora con quién, alcance, motivo y, si aplica, la justificación (PRV-035).
> 6. **29f — contratos de datos:** lo que Reporting necesita leer de otros módulos para llenar el vocabulario (inicio y fin de la jornada, marcajes vigentes con su método de verificación, RFC y registro patronal de la razón social, trabajadores adscritos en el periodo incluidos los dados de baja, cabezas de las cadenas para el corte por `seq`).
> 7. **29g — generación:** el job de la cola `exports` (corte con aislamiento `SNAPSHOT`, CSV a Blob con prefijo `{tenantId}/` y nombre UUID sin datos personales (05 §13.5), `ExportFile` con SHA-256, `ExportCompletedV1`); RF-AUT-001 CA1 y RF-AUT-002 CA1/CA2 de punta a punta.
> 8. **29h — XLSX y PDF:** MiniExcel en *streaming* y QuestPDF (licencia "con condición", 05 §3.4.1 A-07), con su vigilancia de licencias.
> 9. **29i — descarga:** `POST /exports/{id}/files/{fileId}/download-links` y `GET …/content?token=` (sesión **y** token, `Cache-Control: no-store`, `ExportDownloaded` en la bitácora), TST-086, TST-052 y la limpieza a los 7 días con la política de ciclo de vida del contenedor.
> 10. **29j — web de exportación:** UX-075 (asistente de 4 pasos) y UX-113 (lista de descargas).
> 11. **29k — web de bitácora:** UX-076 (pestañas "Acciones" y "Exportaciones", con su CSV).
> 12. **29l — cierre:** RF en el registro de pruebas, trazabilidad y el informativo de 1 trabajador × 1 año ≤ 30 s.
>
> Fuera del bloque (10): el ZIP probatorio con manifiesto firmado, `ledger/`, `anclajes/`, `correcciones.csv` con la sección "no aceptadas" y `convenios.csv` (BLK-F1-030), el verificador y la página pública (BLK-F1-031), el acceso temporal del inspector (RF-AUT-007).
>
> **Decisiones tomadas con `SUPUESTO:` que se llevan como `PREGUNTA ABIERTA` en los PR de sus partes:**
>
> - **Cola.** 04 (tiempos de generación) habla de una cola prioritaria `exports-authority`, por encima de otras exportaciones; 05 §9.2 y 10 nombran `exports`, que ya existe (`JornadaQueues.Exports`). Se usa `exports`, y la prioridad de la autoridad sobre otras exportaciones se resuelve cuando existan otras (reportes, BLK-F1-032).
> - **Auditor.** `Export.Authority` es del Auditor solo con concesión explícita, y las concesiones aún no existen: hasta que existan, el Auditor no exporta (falla cerrado).
> - **Fuentes que aún no llegan a Reporting.** RF-AUT-002 pide también correcciones con su aceptación, respuestas al resumen semanal, convenio con su evidencia, exenciones con su fundamento, ausencias e incidencias, y los datos de identidad del trabajador. El primer vocabulario cubre lo que el código ya registra (§1); lo demás se agrega como campos o conjuntos nuevos cuando su fuente llegue a Reporting, y lo que es del paquete probatorio llega con BLK-F1-030.
> - **Paquete.** Este bloque produce los archivos de la plantilla, cada uno con su SHA-256 en `rep.ExportFile`; el ZIP, el manifiesto y su firma son de BLK-F1-030.

## 1. Núcleo puro de la plantilla (parte 29a)

| Qué | Dónde | Cómo |
|---|---|---|
| Vocabulario | `Platform.Contracts/Exports/ExportVocabulary.cs` | Los campos que una plantilla puede nombrar, por conjunto de datos: `workdays` (una fila por trabajador y jornada), `punches` (una por marcaje vigente) y `employees` (una por relación laboral y adscripción del periodo, incluidas las bajas, RF-AUT-001 CA1). Los tres comparten razón social (nombre, RFC, registro patronal), centro y trabajador (número, nombre). Cada campo tiene su tipo (`Text`, `WholeNumber`, `DecimalNumber`, `Minutes`, `Date`, `Instant`, `Boolean`, `Flags`) y si es sensible: solo `punch.latitude` y `punch.longitude`. `Admits` dice qué formatos de columna admite cada tipo. Vive en el contrato porque lo leen la plataforma, que valida, y Reporting, que llena, y la plataforma no consume módulos de negocio (05 §3.4). |
| Definición | `Platform.Contracts/Exports/ExportTemplateDefinition.cs` | Una versión ya validada: archivos (nombre, conjunto, formato `csv`/`xlsx`/`pdf`, separador del CSV, título del PDF) y sus columnas en orden (campo, encabezado, formato). El esquema de `DefinitionJson` se llama `jornada-export-template/v1`; un cambio de forma es un nombre nuevo. |
| Lector | `Platform/Domain/Exports/ExportTemplateParser.cs` | `Parse(json, out problems)` da la definición o, si no cabe, todos los problemas (hasta 20) con su ruta (`files[0].columns[2].field: …`) en español para UX-121. Estricto: una propiedad desconocida o repetida es un problema, no se ignora. Límites: 64 KiB, 1 a 10 archivos de nombre único, 1 a 60 columnas de encabezado único (sin distinguir mayúsculas). |
| Texto de un valor | `Reporting/Domain/Exports/ExportCellFormatter.cs` | Cultura invariante. Minutos enteros, nunca redondeados (RN-034), o `hh:mm` sin tope de horas (`25:00`). Fechas `yyyy-MM-dd` o `dd/MM/yyyy`. Instantes en ISO 8601 con el desplazamiento siempre con signo y los milisegundos solo si los hay (RF-AUT-002 CA1). Sí o no como `true`/`false` o `Sí`/`No`. Banderas unidas con `|` en orden ordinal. Un valor que no es del tipo de su campo falla en lugar de escribirse. |
| Columnas de un archivo | `Reporting/Domain/Exports/ExportLayout.cs` | Las columnas de un archivo para una solicitud. Las coordenadas exactas quedan como columnas vacías salvo que la solicitud las incluya con justificación (PRV-035, RF-AUT-002 CA2), y su valor ni siquiera se lee, así que la fuente no lo descifra. Un campo que el conjunto no tiene falla en lugar de omitir la columna. |
| CSV | `Reporting/Domain/Exports/CsvExportWriter.cs` | UTF-8 con BOM (05 §11.4), CR LF, encabezados de la plantilla y comillas de RFC 4180 solo cuando la celda tiene el separador, una comilla o un salto de línea. Escribe en un flujo que no busca (la subida a Blob) y lo deja abierto; da el número de filas. |

Las pruebas viven en `tests/Jornada.Modules.Platform.Tests/Exports` (el lector y el vocabulario) y en el proyecto nuevo `tests/Jornada.Modules.Reporting.Tests` (el texto de cada valor, las columnas y el CSV).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una plantilla elige entre los campos de un vocabulario que está en el código.** RN-242 pide columnas, orden, nombres y formato "sin código por formato": una plantilla nueva (la de la STPS) no necesita despliegue mientras use campos que existen; un dato nuevo sí, porque alguien tiene que leerlo.
- `SUPUESTO:` **Cada instante se escribe en la zona de referencia de su fila, y los campos `…Local` en la zona donde se capturó el marcaje** (RF-AUT-002: "hora local y de referencia con desplazamiento"). El desplazamiento cero se escribe `+00:00`, no `Z`.
- `SUPUESTO:` **La hora del reloj del dispositivo va como texto, tal cual la declaró** (`punch.deviceClock`, D50), y junto a ella van la fuente de la hora y el estado de su evidencia, para que ninguna hora estimada se lea como certificada (RN-007).
- `SUPUESTO:` **Una columna sensible no incluida se queda, vacía**, para que el archivo tenga la forma de la plantilla sea cual sea la solicitud. Las selfies no son columnas: son imágenes y no tienen lugar en un archivo de texto.
- `SUPUESTO:` **Una celda de texto que empieza como fórmula (`=`, `+`, `-`, `@`, tabulador o retorno) lleva un apóstrofo delante en el CSV** (OWASP, inyección en CSV). Solo texto: una coordenada negativa o un número se escriben tal cual. El hash del paquete es el del archivo escrito. Un encabezado o un título así se rechaza al guardar la plantilla.
- `SUPUESTO:` **El nombre de un archivo tiene de 1 a 31 letras minúsculas sin acento, dígitos o guiones**: es el nombre del archivo y el de la hoja de un XLSX, cuyo límite es 31.
- `SUPUESTO:` **El separador de un CSV es coma por defecto, o punto y coma, tabulador o barra vertical**; las banderas se unen con barra vertical en cualquier caso, porque la coma o el punto y coma pueden ser el separador.
- `SUPUESTO:` **El mismo campo puede ir en dos columnas con formatos distintos** (minutos y `hh:mm`); dos encabezados iguales no.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-242, RF-AUT-006 (columnas, orden, nombres y formato sin código por formato) | `ExportVocabulary`, `ExportTemplateDefinition`, `ExportTemplateParser`, `ExportLayout` | `ExportTemplateParserTests`, `ExportVocabularyTests`, `ExportLayoutTests` |
| RF-AUT-002 CA1 (inicio y fin en ISO 8601 con desplazamiento) | `ExportCellFormatter` | `ExportCellFormatterTests`, `CsvExportWriterTests.A_file_of_workdays_is_utf8_with_bom_…` (el CSV completo de jornadas llega en 29g) |
| PRV-035, RF-AUT-002 CA2 (coordenadas excluidas por defecto) | `ExportLayout` | `ExportLayoutTests.By_default_the_exact_coordinates_…` |
| 05 §11.4 (CSV UTF-8 con BOM) | `CsvExportWriter` | `CsvExportWriterTests` |
| RN-034 (minutos sin redondeo) | `ExportCellFormatter` | `ExportCellFormatterTests.Minutes_are_…` |

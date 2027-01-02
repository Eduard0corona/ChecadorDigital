# BLK-F1-029 — Motor de exportación, plantillas y bitácora (Reporting y Platform)

> **Estado (18-dic-2026):** en curso. Partes 29a (núcleo puro de la plantilla, §1), 29b (reglas de la solicitud y del trabajo, §2), 29c-1 (catálogo de plantillas: reglas, semilla y contrato, §3), 29c-2 (endpoints de plantillas, §4), 29d (esquema de exportaciones, §5), 29e-1 (solicitud de una exportación, §6), 29e-2 (lecturas y cancelación, §7), 29e-3 (cuota `exports`, §8), 29f-1 (contratos de Organization, §9), 29f-2 (contrato de TimeTracking, §10), 29f-3 (contratos de Attendance e Integrity, §11), 29g-1 (generador, §12), 29g-2 (almacén de archivos y lectura `SNAPSHOT`, §13), 29g-3 (job de la cola `exports`, §14), 29i-1 (enlaces de descarga, §15), 29i-2 (descarga del archivo, §16), 29i-3 (limpieza de las exportaciones vencidas, §17), 29j-1 (web de la exportación para la autoridad, §18), 29j-2 (centro de descargas, §19) y 29k (web de la bitácora, §20) y 29l (cierre, §21) fusionadas, con sus correcciones posteriores (§22 a §24). La parte 29h va en dos por D62, que separa el XLSX del PDF ("el XLSX **no** espera a QuestPDF"): la parte 29h-1 (XLSX en *streaming* con MiniExcel, §25) es este PR; la parte 29h-2 (PDF con QuestPDF) espera su licencia (D62: Community solo si Jornada cumple sus requisitos exactos; si no, la adquiere el dueño).
>
> El bloque (10 BLK-F1-029) genera, de forma asíncrona, las exportaciones para la autoridad a partir de plantillas versionadas del catálogo de la plataforma, con motivo, referencia y bitácora (RF-AUT-001, 002, 005, 006; NRM-057; PRV-035; SEC-054 en parte; D39). Sus dependencias (BLK-F1-001, 017, 019 y 020) están fusionadas. Ya existen: la tabla `plat.AuthorityExportTemplate` (sin dominio, endpoints ni semilla; la semilla del catálogo tiene `authority_export_format = null`), la cola `JornadaQueues.Exports` (sin consumidor), el contenedor `exports` en Bicep (sin política de ciclo de vida), el permiso `Export.Authority` (`PermissionMatrix`: RH, `TenantAdmin` y Auditor con concesión explícita), `RequireRecentAuthentication()` y las acciones `ExportRequested` y `ExportDownloaded` del vocabulario de la bitácora (sin uso). Plan de partes:
>
> 1. **29a — núcleo puro de la plantilla** (§1): el vocabulario de campos por conjunto de datos y la definición de una plantilla (`Platform.Contracts`), el lector estricto de `DefinitionJson` (Platform) y, en Reporting, el texto de cada valor por su tipo y formato, las columnas de un archivo con las sensibles vacías por defecto y el escritor CSV. Sin esquema ni endpoints.
> 2. **29b — reglas de la solicitud y del trabajo:** motivo (inspección, juicio, auditoría interna, solicitud del trabajador, otro) y referencia obligatorios (RF-AUT-005 CA1), justificación de lo sensible (RF-AUT-002 CA2), periodo (el límite de la retención por empresa llega con BLK-F2-001), máquina de estados de `ExportJob` (`Queued`, `Running`, `Completed`, `Failed`, `Cancelled`, `Expired`), caducidad de 7 días y token del enlace de descarga (HMAC, ≤ 24 h, ligado al usuario, al tenant y al archivo; la descarga de 29i exige además una sesión del mismo usuario; D39).
> 3. **29c — catálogo de plantillas**, en dos partes: **29c-1** (§3) las reglas de la plantilla vigente en una fecha y de las anteriores para regenerar (RN-242, RF-AUT-006), la forma de `authority_export_format`, la semilla `JORNADA-PROPIA` v1 (RN-242: `null` es el formato propio), el trigger que protege cada versión y el contrato de consulta para Reporting; **29c-2** los endpoints de plataforma (`/platform/authority-export-templates`: lista, borrador y publicar, con el lector de 29a) y RF-AUT-006 CA1 con la plantilla ficticia "STPS-prueba".
> 4. **29d — esquema `rep`:** `rep.ExportJob` y `rep.ExportFile` con RLS, clases de tabla y el índice de 06.
> 5. **29e — API de solicitud** (29e-1: la solicitud; 29e-2: las lecturas y cancelar; 29e-3: la cuota `exports`): `POST /exports/authority` (reautenticación, `Idempotency-Key`, 202 con `Location`), `GET /exports`, `GET /exports/{id}`, `POST /exports/{id}/cancel` y la entrada `ExportRequested` de la bitácora con quién, alcance, motivo y, si aplica, la justificación (PRV-035).
> 6. **29f — contratos de datos**, en tres partes: **29f-1** (§9) lo que Reporting lee de Organization (RFC y registros patronales de la razón social, código y nombre de los centros, y por páginas las relaciones laborales del periodo con su número y adscripciones, incluidas las que terminaron en él); **29f-2** (§10) los marcajes vigentes de TimeTracking con lo que registró cada uno y, solo si se piden y siguen guardadas, sus coordenadas; **29f-3** lo de Attendance e Integrity (inicio, fin y minutos de la jornada, cabezas de las cadenas para el corte por `seq`).
> 7. **29g — generación**, en tres partes: **29g-1** (§12) el generador, que arma las filas y los archivos de la plantilla desde los contratos de 29f, con el SHA-256 de cada archivo y el corte por `seq`, probado con dobles; **29g-2** (§13) la infraestructura: el almacén Blob (prefijo `{tenantId}/` y nombre UUID sin datos personales, 05 §13.5) probado con Azurite, y la lectura con aislamiento `SNAPSHOT` sobre la conexión compartida; **29g-3** (§14) el job de la cola `exports` (`ExportFile` con SHA-256, `CutoffJson`, `ExportCompletedV1`), con RF-AUT-001 CA1 y RF-AUT-002 CA1/CA2 de punta a punta.
> 8. **29h — XLSX y PDF**, en dos partes por D62: **29h-1** (§25) el XLSX en *streaming* con MiniExcel, con los tipos de cada columna (RF-REP-012) y la misma guarda de fórmulas que el CSV; **29h-2** el PDF con QuestPDF (licencia "con condición", 05 §3.4.1 A-07), que espera la decisión de su licencia (D62). Las dos con su vigilancia de licencias.
> 9. **29i — descarga**, en tres partes: **29i-1** (§15) la llave de Key Vault y `POST /exports/{id}/files/{fileId}/download-links` con la entrada de la bitácora; **29i-2** (§16) `GET …/content?token=` (sesión **y** token, `Cache-Control: no-store`, `ExportDownloaded` en la bitácora), TST-086 y TST-052; **29i-3** (§17) la limpieza diaria de las exportaciones vencidas y la política de ciclo de vida del contenedor.
> 10. **29j — web de exportación**, en dos partes: **29j-1** (§18) UX-075, el asistente de 4 pasos sobre `POST /exports/authority` en la sección "Autoridad"; **29j-2** (§19) UX-113, el centro de descargas (la lista de `GET /exports`, su estado y los enlaces de 29i).
> 11. **29k — web de bitácora** (§20): UX-076 (pestañas "Acciones" y "Exportaciones", con su CSV).
> 12. **29l — cierre** (§21): RF en el registro de pruebas, trazabilidad y el informativo de 1 trabajador × 1 año ≤ 30 s.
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
| Lector | `Platform/Domain/Exports/ExportTemplateParser.cs` | `Parse(json, out problems)` da la definición o, si no cabe, todos los problemas (hasta 20) con su ruta (`files[0].columns[2].field: …`) en español para UX-121. Estricto: una propiedad desconocida o repetida es un problema, no se ignora; un texto o un nombre con un sustituto UTF-16 suelto (`\ud800`) es "no es un JSON válido", no una excepción (MINOR de [#294](https://github.com/Eduard0corona/ChecadorDigital/pull/294), atendido en 29b). Límites: 64 KiB, 1 a 10 archivos de nombre único, 1 a 60 columnas de encabezado único (sin distinguir mayúsculas). |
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

## 2. Reglas de la solicitud y del trabajo (parte 29b)

Todo es puro y vive en `Reporting/Domain/Exports`: lo que necesita la base (que la razón social, los centros y los trabajadores existan y estén en el alcance de quien pide, que la plantilla esté vigente) lo revisa el comando de 29e.

| Qué | Dónde | Cómo |
|---|---|---|
| Solicitud | `AuthorityExportRequests.cs` | `Check(input, today, out problems)` da la solicitud normalizada o todos sus problemas, cada uno con su campo y su mensaje en español para UX-075. Motivo con su nombre exacto (`Inspection`, `Lawsuit`, `InternalAudit`, `EmployeeRequest`, `Other`) y referencia de hasta 120 caracteres, ambos obligatorios (RF-AUT-005 CA1). Coordenadas o fotos solo con justificación de hasta 400 caracteres (RF-AUT-002 CA2, PRV-035). Periodo con las fechas en orden, que termina hoy a más tardar, de cualquier largo. De 1 a 500 centros y de 1 a 1000 trabajadores, sin repetidos, o ninguno para todo el alcance. `CodeOf(problems)` da el código de 07: `ExportReasonRequired` antes que `SensitiveExportJustificationRequired`, y `ValidationFailed` para lo demás. |
| Trabajo | `ExportJobs.cs` | Los estados de 06 y sus cambios: en cola → generando → completada o fallida; en cola → cancelada; completada → caducada. Nada sale de un estado final. Los archivos viven 7 días y caducan en ese instante; un enlace se emite solo de una exportación completada antes de su caducidad, y después responde `ExportFileExpired` (409, TST-086). La ve quien la pidió o un `TenantAdmin`; la cancela solo quien la pidió y solo en cola (07). |
| Enlace de descarga | `DownloadLinkTokens.cs` | Un token que abre un archivo de una exportación para un usuario de un tenant, por a lo más 24 h y nunca después de que caduque el archivo (D39, SEC-054): su caducidad, en milisegundos, es la de 24 h o la del archivo si llega antes, y como la del archivo abre antes de ese instante, nunca en él (el mismo límite que `ExportJobs`, MINOR de #295). Como `ExpiresAtUtc` es `datetime2(3)`, mientras el archivo exista siempre se emite un enlace vigente. No se guarda: lleva su caducidad y un HMAC-SHA256 sobre el tenant, el usuario, la exportación, el nombre del archivo y esa caducidad, con una cadena de dominio propia. Se compara en tiempo constante y antes que la caducidad, así que uno falsificado es inválido, nunca caducado. No lleva identificadores (van en la ruta) y es seguro en una URL (base64url). La llave, de al menos 32 bytes, llega de Key Vault en 29i. |

Las pruebas están en `tests/Jornada.Modules.Reporting.Tests/Exports` (`AuthorityExportRequestsTests`, `ExportJobsTests`, `DownloadLinkTokensTests`). Nueve mutantes (comparaciones de caducidad, el mínimo de las dos caducidades del enlace, la revisión del HMAC, la referencia vacía, el límite de la referencia, las fotos sin justificación y la justificación sin nada sensible) hacen fallar al menos una prueba cada uno.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El periodo no tiene largo máximo y termina hoy a más tardar, en la zona de referencia de la plataforma (`America/Mexico_City`, §7).** La retención es configurable por empresa y se cuenta después de la baja (D17, C-04): un tope fijo rechazaría registros que siguen retenidos, como los de un trabajador activo desde hace años (MAJOR de #295). Lo que la retención ya quitó simplemente no está en el archivo, y lo bloqueado sí se exporta, porque entregarlo a la autoridad es la obligación legal para la que se conserva. El "periodo fuera de retención → error con el límite" de UX-075 llega con la retención por empresa (06 ENT-RetentionPolicy, BLK-F2-001), que conoce ese límite; hasta entonces nada se purga.
- `SUPUESTO:` **Una justificación sin nada sensible se descarta, no se rechaza**: los interruptores de UX-075 pueden apagarse después de escribirla.
- `SUPUESTO:` **Se nombran a lo más 500 centros y 1000 trabajadores uno por uno**; un alcance mayor es la razón social o el centro completos.
- `SUPUESTO:` **El motivo se escribe con su nombre exacto en inglés** (`Inspection`, …), como los demás valores de la API; un número o una lista de nombres es inválido.
- `SUPUESTO:` **Los 7 días de los archivos cuentan desde que se escriben, no desde la solicitud.** `ExpiresAtUtc` (no nulo en 06) es la solicitud más 7 días mientras espera y se vuelve a fijar al completar. Una exportación que espera en la cola no caduca: aún no tiene archivos.
- `SUPUESTO:` **Un proceso que muere al generar deja la exportación en "generando", y el job de 29g la retoma** en lugar de dejarla atorada, porque generar es idempotente: los archivos se escriben otra vez desde el mismo corte.
- `SUPUESTO:` **El token liga el enlace al usuario y al tenant, no al identificador de la sesión**; la descarga de 29i exige además una sesión del mismo usuario (TST-086: "el token no sirve sin sesión ni para otro usuario"). Así un enlace sigue sirviendo si la persona vuelve a iniciar sesión dentro de sus 24 h.
- `SUPUESTO:` **Una llave nueva invalida los enlaces ya emitidos**, y se emiten otra vez mientras el archivo exista (D39).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-005 CA1 (motivo y referencia obligatorios) | `AuthorityExportRequests` | `AuthorityExportRequestsTests.Without_reason_or_reference_it_is_not_generated`, `Each_reason_of_RF_AUT_005_passes` |
| RF-AUT-002 CA2, PRV-035 (lo sensible pide justificación) | `AuthorityExportRequests` | `AuthorityExportRequestsTests.Including_coordinates_or_photos_needs_a_justification` |
| RF-AUT-001 (periodo y alcance), D17 | `AuthorityExportRequests` | `AuthorityExportRequestsTests.The_period_has_its_dates_in_order_…`, `A_period_of_any_length_passes_…`, `No_work_sites_and_no_workers_mean_the_whole_employer` |
| 06 ENT-ExportJob, 07 API-Exports (estados, quién ve y cancela) | `ExportJobs` | `ExportJobsTests` |
| D39, SEC-054, TST-086 (enlace ≤ 24 h, archivo 7 días, otro usuario) | `ExportJobs`, `DownloadLinkTokens` | `DownloadLinkTokensTests` (con `A_link_never_outlives_its_file_and_agrees_with_the_file_at_its_last_instant`), `ExportJobsTests.A_link_is_issued_while_the_files_exist_…` (TST-086 de punta a punta en 29i) |

## 3. Catálogo de plantillas: reglas, semilla y contrato (parte 29c-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Reglas del catálogo | `Platform/Domain/Exports/AuthorityExportTemplateCatalog.cs` | La versión vigente en un día es la publicada del código que nombra `authority_export_format` cuya vigencia `[ValidFrom, ValidTo)` incluye el día, o la del formato propio (`JORNADA-PROPIA`) si el parámetro es `null` o el código nombrado no tiene versión ese día. Lo que un tenant puede elegir (UX-075: "plantilla vigente … con opción de una anterior") es la vigente primero y luego las demás publicadas cuya vigencia empezó ese día o antes, de la más reciente a la más antigua. Un borrador nuevo toma la versión siguiente de su código; solo se publica un borrador, y nunca si su vigencia se traslapa con otra versión publicada del mismo código. |
| Forma del parámetro | `Platform/Domain/Regulatory/RegulatoryShapes.cs`, `LegalParameterKeys.AuthorityExportFormat` | `authority_export_format` es `null` o el código de una plantilla como texto (`"STPS-2027"`): de 1 a 64 letras sin acento, dígitos o guiones. Otro valor se rechaza al crear la versión del catálogo, antes de sus dos aprobaciones. |
| Semilla | `db/seed/plat/020_authority_export_templates.sql` | `JORNADA-PROPIA` v1: tres CSV (`jornadas`, `marcajes`, `trabajadores`) con encabezados en español y los campos del vocabulario de 29a, vigente desde 1970-01-01 y unida al set `LFT-2026-05`. Idempotente por código y versión: si existe, solo comprueba que no cambió (50003). Una prueba unitaria lee su definición con el lector de 29a. |
| Protección en la base | `db/security/060_platform.sql` (`TR_AuthorityExportTemplate_Lifecycle`) | Una versión nace como borrador y solo cambia su estado: de borrador a publicada o retirada, y de publicada a retirada. Código, versión, definición, vigencia y set no cambian nunca; un alta que no es borrador, un cambio de contenido o un estado que retrocede dan 51005. Una versión no se borra, y cambiar su `Id` cuenta como borrarla: los dos dan 51004 (MINOR de [#296](https://github.com/Eduard0corona/ChecadorDigital/pull/296)). Vale aun para el dueño de la base. `jornada_app_role` la lee, da de alta borradores y cambia solo su estado (29c-2, §4). |
| Contrato para Reporting | `Platform.Contracts/Exports/IAuthorityExportTemplates.cs`, `Platform/Exports/SqlAuthorityExportTemplates.cs` | `GetChoicesAsync(day)` da lo que se puede elegir ese día con la vigente marcada; `FindAsync(id)` da una versión publicada o retirada con su definición ya leída (una exportación conserva la versión con la que se generó). Ningún borrador sale de la plataforma. |

Las pruebas están en `tests/Jornada.Modules.Platform.Tests/Exports` (`AuthorityExportTemplateCatalogTests`, `OwnFormatSeedTests`) y en `tests/Jornada.IntegrationTests/AuthorityExportTemplateCatalogTests.cs` (la semilla, el contrato sobre SQL Server real, el trigger y los permisos). Cuatro mutantes de las reglas (sin el formato propio de respaldo, las versiones futuras entre las anteriores, dos vigencias contiguas tomadas por traslapadas y un borrador vigente) hacen fallar al menos una prueba cada uno.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`authority_export_format` es `null` o el código de una plantilla como texto.** Nombrar la plantilla en el catálogo le da al formato oficial las dos aprobaciones de un set (RF-PLT-008 CA2, RN-243), mientras que la plantilla misma la publica un administrador de plataforma (07: `/publish`, PLA).
- `SUPUESTO:` **Si el código que nombra el catálogo no tiene versión publicada ese día, rige el formato propio**: una exportación para la autoridad nunca se niega por falta de plantilla, y el formato propio siempre tiene versión.
- `SUPUESTO:` **Las anteriores que se pueden elegir son todas las versiones publicadas, de cualquier código, cuya vigencia empezó ese día o antes**; una retirada ya no se ofrece, pero una exportación hecha con ella la conserva.
- `SUPUESTO:` **Una versión, aun en borrador, no cambia**: 07 no tiene `PUT`, así que corregir un borrador es crear otro con la versión siguiente; el abandonado no se ofrece ni bloquea nada.
- `SUPUESTO:` **`JORNADA-PROPIA` v1 rige desde 1970-01-01 y se une al set `LFT-2026-05`**, el que declara `authority_export_format = null`; sus coordenadas son columnas que quedan vacías salvo que la solicitud las incluya con justificación.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-242 (vigente en la fecha de generación, anteriores para regenerar), UX-075 | `AuthorityExportTemplateCatalog`, `SqlAuthorityExportTemplates` | `AuthorityExportTemplateCatalogTests`, `Jornada.IntegrationTests.AuthorityExportTemplateCatalogTests.The_own_format_is_seeded_…` |
| RF-AUT-006 (plantillas versionadas en el catálogo normativo) | `RegulatoryShapes`, `020_authority_export_templates.sql` | `AuthorityExportTemplateCatalogTests.The_official_format_is_…`, `OwnFormatSeedTests` (CA1 con "STPS-prueba" en 29c-2) |
| 06 §9.2 (semilla `JORNADA-PROPIA` v1), §9.1 (semillas idempotentes) | `020_authority_export_templates.sql` | `Jornada.IntegrationTests.AuthorityExportTemplateCatalogTests.The_seed_is_idempotent_…`, `A_seeded_version_that_no_longer_matches_…` |
| RN-242 (una exportación conserva su versión), SEC-004 | `TR_AuthorityExportTemplate_Lifecycle` | `Jornada.IntegrationTests.AuthorityExportTemplateCatalogTests.The_trigger_keeps_each_version_…`, `SEC_004_…` |

## 4. Endpoints de plantillas (parte 29c-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Platform/Exports/AuthorityExportTemplateEndpoints.cs` | API-Platform (07: `GET/POST · /publish /platform/authority-export-templates`, PLA, K): `GET` lista todas las versiones en todos sus estados (PLA y SUP, sin la definición); `GET /{templateId}` da una con su definición; `POST` crea un borrador (PLA, `Idempotency-Key` obligatoria, 201 con `Location`); `POST /{templateId}/publish` lo publica (PLA, `Idempotency-Key` opcional). Como el catálogo normativo, hasta que llegue el ámbito de la plataforma (RF-PLT-006) nadie tiene `Platform.View` ni `Platform.Manage`, así que responden 403 y las pruebas usan roles fijos. |
| Borrador | `Platform/Exports/AuthorityExportTemplateCommands.cs` | El validador revisa el código, la vigencia semiabierta en fechas ISO, el set y la definición con el lector de 29a: cada problema de la definición llega en el campo `definition` con su ruta (`files[0].columns[2].field: …`), para UX-121. El set debe existir y no estar retirado. La versión es la siguiente de su código y se numera con el candado de aplicación del código, así que dos borradores simultáneos toman versiones consecutivas. Se guarda el texto de la definición tal como llegó. |
| Publicación | `Platform/Exports/AuthorityExportTemplateCommands.cs` | Solo un borrador; su set ya debe estar publicado (RN-243: la plantilla entra con las dos aprobaciones de su versión del catálogo); y su vigencia no comparte días con otra versión publicada de su código (`PublishProblem` de 29c-1). La revisión y el cambio corren bajo el candado del código, así que dos publicaciones simultáneas que se traslapan nunca pasan las dos. Desde ese momento, `IAuthorityExportTemplates` la ofrece en los días de su vigencia sin desplegar código. |
| Base | `db/security/060_platform.sql`, `PlatformDbContext` | `jornada_app_role` recibe `INSERT` y `UPDATE (Status)`; nunca `DELETE`. EF declara el trigger (`HasTrigger`) para guardar sin `OUTPUT`; la migración `DeclareAuthorityExportTemplateTrigger` solo actualiza el modelo. |
| Contrato | `openapi/v1.json`, `packages/api-client` | Las cuatro operaciones con sus cuerpos (`AuthorityExportTemplateDraft`, `…Summary`, `…Page`, `…Detail`); el cliente de Orval regenerado. |
| MINOR de [#296](https://github.com/Eduard0corona/ChecadorDigital/pull/296) | `AuthorityExportTemplateCatalog.cs`, pruebas del catálogo, esta nota | El patrón del código usa `\A…\z`: con `^…$`, `"STPS-2027\n"` pasaba la forma del parámetro y sus dos aprobaciones y después regía en silencio el formato propio (prueba con `\n`, `\r\n` y un espacio al final, en el parámetro y en el código de una plantilla nueva). La teoría del trigger cubre también `ValidFrom` y `ParameterSetId`; `SEC_004_…` comprueba que la aplicación no da de alta una versión publicada ni retirada (51005) ni cambia `ValidFrom` (230). La fila de la protección en la base (§3) ya separa 51005 de 51004. |

Las pruebas están en `tests/Jornada.Modules.Platform.Tests/Exports/CreateAuthorityExportTemplateValidatorTests.cs` (la forma del borrador) y en `tests/Jornada.IntegrationTests/AuthorityExportTemplateEndpointsTests.cs` (de punta a punta en la API: "STPS-prueba" en vigor en sus fechas, la publicación antes y después de su set, la numeración, el traslape, 404, y quién lee y quién escribe), con los permisos de la base en `AuthorityExportTemplateCatalogTests.SEC_004_…`.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El detalle con la definición (`GET /{templateId}`) se agrega aunque 07 solo liste la lista, el alta y la publicación**, para que la consola muestre lo que publica.
- `SUPUESTO:` **Una plantilla se publica solo cuando su versión del catálogo ya está publicada**, y no se crea con una versión retirada: así el formato oficial y su plantilla entran con las mismas dos aprobaciones (RN-243).
- `SUPUESTO:` **Retirar no tiene endpoint en el MVP** (07 no lo lista). Un borrador abandonado no se ofrece ni bloquea nada: corregirlo es crear otro con la versión siguiente. Una versión publicada con un error se deja de ofrecer como vigente publicando otra plantilla y nombrándola en `authority_export_format` con una versión nueva del catálogo (dos aprobaciones).
- `SUPUESTO:` **La definición se guarda con el texto exacto que llegó**, sin reescribirla, y se valida al guardar; la publicación no la vuelve a leer porque una versión no cambia y el vocabulario solo crece.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-006 CA1 (parcial: la plantilla "STPS-prueba" publicada rige sin desplegar; la generación con ella llega en 29g) | `AuthorityExportTemplateEndpoints`, `PublishAuthorityExportTemplateHandler`, `SqlAuthorityExportTemplates` | `AuthorityExportTemplateEndpointsTests.A_template_the_platform_publishes_is_the_one_in_force_…` |
| RF-AUT-006 (la plantilla se valida al guardar), UX-121 | `CreateAuthorityExportTemplateValidator` | `CreateAuthorityExportTemplateValidatorTests`, `AuthorityExportTemplateEndpointsTests.A_definition_is_checked_when_it_is_saved_…` |
| RN-242 (un código tiene a lo más una versión vigente cada día), RN-243 (dos aprobaciones) | `PublishAuthorityExportTemplateHandler` | `AuthorityExportTemplateEndpointsTests` (traslape y set sin publicar) |
| SEC-028, SEC-029 (matriz de permisos de plataforma), SEC-004 | `AuthorityExportTemplateEndpoints`, `060_platform.sql` | `AuthorityExportTemplateEndpointsTests.A_definition_is_checked_…` (SUP lee, no escribe; un tenant no llega), `AuthorityExportTemplateCatalogTests.SEC_004_…` |

## 5. Esquema de exportaciones (parte 29d)

| Qué | Dónde | Cómo |
|---|---|---|
| `rep.ExportJob` | `Reporting/Persistence/ExportJob.cs`, `ReportingDbContext` | Las columnas de 06 ENT-ExportJob con el bloque `[C]`. Índice agrupado `(TenantId, RequestedAtUtc DESC, Id DESC)`: el índice de 06 con el id, para la lista de 07 `GET /exports` en un orden estable de la más nueva a la más vieja; la llave primaria `Id` no agrupada y la llave `(TenantId, Id)` para los archivos (una llave foránea se revisa sin RLS). CHECK: los valores de `Kind`, `Status` y `ReasonCode` salen de los enums del dominio (`ExportKind`, `ExportJobStatus`, `ExportReasonCode`); `ReportCode` (`REP-###`) existe solo en un reporte; una exportación para la autoridad lleva siempre plantilla, motivo y referencia (RN-242, RF-AUT-005 CA1); lo sensible va con su justificación y una justificación solo con él (PRV-035); `FiltersJson` y `CutoffJson` son objetos JSON; y los estados de `ExportJobs` se reflejan en la fila: empezada salvo en cola o cancelada, escrita (con `CompletedAtUtc` y `RowCount`) solo completada o caducada, y con `ErrorCode` solo fallida. Cada comparación va con `IS NOT NULL`, porque un CHECK pasa cuando su condición es desconocida. |
| `rep.ExportFile` | `Reporting/Persistence/ExportJob.cs`, `ReportingDbContext` | Llave `(TenantId, ExportJobId, FileName)` agrupada, con su exportación por `(TenantId, ExportJobId)`. CHECK: el blob es `{tenantId}/{exportJobId}/` y exactamente un UUID, todo en minúsculas (110 caracteres: sin otro segmento, sin `..` ni espacios al final), así que revisar el prefijo como cadena basta al leer (05 §4.5 (6), §11.4); el nombre solo tiene minúsculas, dígitos, punto, guion y guion bajo, y no empieza con punto, así que no es una ruta ni parte una cabecera; tamaño no negativo y tipo de contenido presente. |
| Clases | `db/security/table-classes.json` | `rep.ExportJob` es `ContentImmutable`: la aplicación actualiza solo `Status`, `StartedAtUtc`, `CompletedAtUtc`, `ExpiresAtUtc`, `CutoffJson`, `ManifestSha256`, `ManifestKid`, `VerificationCode`, `RowCount`, `ErrorCode`, `UpdatedAtUtc` y `UpdatedByUserId`, y nunca borra. `rep.ExportFile` es `AppendOnly` con `retentionDelete`: cumplida R-AUD, la retención borra sus archivos y luego la exportación, solo por su procedimiento firmado en el modo `Retention` (06 §8). La política de RLS las cubre por introspección (`010_rls.sql`), y EF declara sus triggers (`HasTrigger`). |
| Migración | `20261208184002_ReportingExports` | Solo crea las dos tablas (expand). |
| MINOR de [#297](https://github.com/Eduard0corona/ChecadorDigital/pull/297) | `tests/Jornada.IntegrationTests/AuthorityExportTemplateEndpointsTests.cs` | `Two_drafts_of_a_code_saved_at_once_…` ejercita el candado de las plantillas de 29c-2 con dos llamadas a la vez: dos borradores del mismo código toman las versiones 1 y 2 (sin un 500 del índice único), y de dos borradores traslapados publicados a la vez pasa exactamente uno (200 y 409). La base no tiene restricción para el traslape, así que sin el candado la prueba fallaría. |

Las pruebas están en `tests/Jornada.IntegrationTests/ExportSchemaTests.cs`: los valores de cada dominio y una fila válida por estado; cada CHECK rechaza la fila que rompe solo a él; la forma de los índices; un archivo de ninguna exportación o de una exportación de otro tenant; el aislamiento (SEC-002); y los permisos de `jornada_app_role` y `jornada_worker_role` con los triggers que detienen incluso al dueño (SEC-005, TST-046), y la purga de la retención R-AUD por procedimiento firmado.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`rep.ExportJob` es `ContentImmutable` y `rep.ExportFile` es `AppendOnly`, no `Projection` como 06 §5.1 dice de `rep.*`.** Una exportación no se reconstruye a partir de nada: su solicitud (quién, qué, por qué y con qué justificación, PRV-035) y sus archivos con su SHA-256 son la bitácora que 06 conserva (R-AUD). Se propone corregir la fila de 06 §5.1 en un PR de documentación.
- `SUPUESTO:` **`CutoffJson` (no nulo en 06) vale `{}` mientras la exportación espera**: el corte se toma al iniciar la generación (05 §11.4: "con corte en el `seq` de cada cadena al iniciar"), y 29g escribe su forma.
- `SUPUESTO:` **Los archivos de una exportación se escriben con su finalización, en una transacción**, así que una generación retomada (29b) nunca encuentra archivos de la anterior y `rep.ExportFile` puede ser append-only. Un blob subido por una generación que murió antes de esa transacción queda sin fila y lo borra la política de ciclo de vida a los 7 días (29i).
- `SUPUESTO:` **El nombre de un archivo tiene a lo más 64 caracteres** (`FileName` sin tamaño en 06): los 31 del nombre de la plantilla (29a) y su extensión, con espacio para los archivos de BLK-F1-030; el blob, 200 como las demás rutas de 06, y el tipo de contenido, 100.
- `SUPUESTO:` **`CompletedAtUtc` es cuándo se escribieron los archivos**: una exportación fallida no lo tiene; su error y su `UpdatedAtUtc` dicen cuándo y por qué.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 06 ENT-ExportJob, ENT-ExportFile (columnas, índice, archivos con su SHA-256) | `ExportJob`, `ExportFile`, `ReportingDbContext`, `ReportingExports` | `ExportSchemaTests.An_export_keeps_the_values_of_its_domain_…`, `A_file_hangs_from_an_export_…` |
| RN-242, RF-AUT-005 CA1 (plantilla, motivo y referencia de una exportación para la autoridad; parcial: la API llega en 29e) | `CK_ExportJob_Authority` | `ExportSchemaTests.An_export_keeps_the_values_of_its_domain_…` |
| PRV-035, RF-AUT-002 CA2 (lo sensible con su justificación; parcial) | `CK_ExportJob_Sensitive` | `ExportSchemaTests.An_export_keeps_the_values_of_its_domain_…` |
| 05 §4.5 (6), TST-052 (parcial: el blob bajo el prefijo de su tenant, sin `..` ni otro segmento; la verificación al leer llega en 29i) | `CK_ExportFile_BlobPath` | `ExportSchemaTests.A_file_hangs_from_an_export_…` |
| SEC-002 (aislamiento por tenant) | RLS por introspección, llave foránea con el tenant | `ExportSchemaTests.SEC_002_…` |
| SEC-005, TST-046 (la solicitud no cambia, los archivos son append-only), R-AUD (la retención los purga por procedimiento firmado) | `table-classes.json` (`retentionDelete`) | `ExportSchemaTests.SEC_005_…` |

## 6. Solicitud de una exportación para la autoridad (parte 29e-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Reporting/Exports/ExportEndpoints.cs` | API-Exports (07: `POST /exports/authority`, HR, ADM, AUD "si se otorga", reautenticación, K): `Export.Authority`, autenticación reciente e `Idempotency-Key` obligatorias; responde `202 Accepted` con `Location: /api/v1/exports/{id}` y `{"exportId", "status": "Queued"}`. Es el primer endpoint del módulo: `ReportingModule.MapReportingEndpoints` lo mapea. |
| Forma | `Reporting/Exports/RequestAuthorityExport.cs` (`RequestAuthorityExportValidator`) | La razón social y las fechas ISO (`2027-01-01`, como las escribe la API); de una plantilla nombrada, su código de hasta 64 caracteres y su versión desde 1. Lo demás lo decide 29b. |
| Reglas | `RequestAuthorityExportHandler` | `AuthorityExportRequests.Check` con el hoy de la zona de referencia: sin motivo o referencia, 422 `ExportReasonRequired`; lo sensible sin justificación, 422 `SensitiveExportJustificationRequired`; lo demás, 400 con cada campo. Después, la razón social existe y el alcance de quien pide llega a alguna unidad de la organización (404), el alcance cubre toda la solicitud (403), cada centro nombrado existe (404) y la razón social operó ahí algún día del periodo (400), y cada trabajador nombrado existe (404). |
| Plantilla | `RequestAuthorityExportHandler.Template` | De `IAuthorityExportTemplates.GetChoicesAsync(hoy)`: sin `template`, la vigente; con código y versión, esa si se ofrece hoy (vigente o anterior, RN-242); con código sin versión, la más nueva de ese código; otra cosa, 400 en `template`. Sin ninguna vigente hoy (no debería pasar: el catálogo siempre tiene el formato propio, RN-242), también 400 en `template`, con un mensaje que pide avisar a soporte. |
| Fila y bitácora | `RequestAuthorityExportHandler` | `rep.ExportJob` en `Queued` con la solicitud normalizada: `FiltersJson` guarda razón social, centros y trabajadores sin repetidos, fechas y qué es sensible (coordenadas, fotos), solo identificadores y fechas; `ExpiresAtUtc` a 7 días de la solicitud y `CutoffJson` en `{}` hasta 29g. En la misma transacción, la entrada `ExportRequested` de la bitácora (PRV-035, SEC-054): quién y con qué rol, el alcance (los mismos filtros), el motivo del catálogo, la plantilla, qué es sensible y, solo como su digest, la referencia y la justificación. |
| Contrato | `openapi/v1.json`, `packages/api-client` | `AuthorityExportDraft`, `ExportTemplateReference`, `ExportSensitiveChoice` y `ExportAccepted`; el cliente de Orval regenerado. |

Las pruebas están en `tests/Jornada.Modules.Reporting.Tests/Exports/RequestAuthorityExportTests.cs` (la forma, la plantilla elegida y los filtros) y en `tests/Jornada.IntegrationTests/StructureEndpointsTests.AuthorityExports.cs` (de punta a punta en la API: los códigos de 07, quién puede, lo que no existe, el alcance de RH de un centro, la plantilla, la fila en cola, la repetición con la misma `Idempotency-Key`, la bitácora sin los textos libres y otro tenant). La operación entra en TST-050 (`OperationFixtures`): la razón social, un centro donde opera y uno de sus trabajadores son los ids del cuerpo, cada uno de otro tenant responde 404.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El alcance de quien pide cubre toda la solicitud o se rechaza (403), y el archivo ya no depende de quién lo pidió.** La cubre si alcanza todo el tenant o la razón social, si cada centro nombrado es un centro de su asignación, o si hoy alcanza a cada trabajador nombrado. Sin centros ni trabajadores, hace falta todo el tenant o la razón social. Un alcance de área o de equipo nombra a sus trabajadores uno por uno; quien ya se fue queda fuera de un alcance de hoy, así que su registro lo exporta quien alcanza la razón social o su centro (RF-AUT-001 CA1).
- `SUPUESTO:` **El alcance propio de `Export.Authority` (S, "constancia propia" en la matriz) es la constancia del trabajador (RF-MAR-014), no este paquete**, que 07 da a RH, a la administración y al auditor: un alcance que no llega a ninguna unidad de la organización (solo los registros propios de quien pide) no encuentra la razón social (404, como una que no existe: no puede averiguar cuáles existen, y el 403 queda para los roles fuera de la matriz, SEC-029).
- `SUPUESTO:` **El auditor tiene `Export.Authority` solo "si se otorga" (07) y ese permiso explícito (`ExplicitGrant`) aún no tiene dónde guardarse**, así que su alcance no llega a nadie y no encuentra la razón social (404) hasta que llegue (falla cerrado).
- `SUPUESTO:` **Un centro o un trabajador nombrado que no existe en el tenant (o es de otro tenant) es 404, como la razón social (SEC-003)**; un centro del tenant donde la razón social no operó en el periodo es 400 en `workSiteIds`.
- `SUPUESTO:` **La plantilla es opcional**: sin ella, la vigente hoy; con ella, esa versión entre las de hoy; con código sin versión, la más nueva de ese código.
- `SUPUESTO:` **Sin una plantilla vigente hoy, la solicitud es 400 en `template`**: 07 no lista otro código para este endpoint y `InvalidStateTransition` es solo de la máquina de estados (07 §1); el catálogo siempre tiene el formato propio (RN-242), así que solo pasaría con el catálogo de la plataforma mal configurado.
- `SUPUESTO:` **La referencia y la justificación son texto libre que puede nombrar a alguien**, así que la bitácora guarda solo su digest (como la referencia de una aceptación en papel, 20g) y su texto queda en la solicitud, cuyo contenido nunca cambia (`TR_ExportJob_ContentImmutable`).
- `SUPUESTO:` **`zipPassword` todavía no se lee**: el cifrado opcional del ZIP (SEC-054) llega con el paquete de 29h; el cuerpo lo admite y lo ignora.
- `SUPUESTO:` **La solicitud no manda mensajes a una cola**: el job de 29g toma las exportaciones en `Queued` de la tabla, así que una solicitud nunca se pierde entre la fila y el mensaje.
- `SUPUESTO:` **Un trabajador nombrado que nunca trabajó para esa razón social o en esos centros se acepta y simplemente no aporta filas**: la población es la de RF-AUT-001 (adscritos a esos centros con esa razón social en el periodo) restringida a los nombrados.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-005 CA1 (sin motivo o referencia no se genera), RF-AUT-002 CA2 (lo sensible con su justificación) | `RequestAuthorityExportHandler`, `AuthorityExportRequests` | `StructureEndpointsAuthorityExportsTests.RF_AUT_005_CA1_without_a_reason_nothing_is_queued_…` |
| RF-AUT-001 (razón social, centros, trabajadores y periodo; parcial: la población la arma 29g) | `RequestAuthorityExportHandler.Filters` | `RequestAuthorityExportTests.The_filters_keep_identifiers_and_dates_only`, `StructureEndpointsAuthorityExportsTests.RF_AUT_005_…` |
| RN-242, RF-AUT-006 (plantilla vigente o anterior) | `RequestAuthorityExportHandler.Template` | `RequestAuthorityExportTests.RN_242_without_a_template_…`, `StructureEndpointsAuthorityExportsTests.RF_AUT_005_…` |
| SEC-029 (matriz y alcance: RH de un centro, auditor sin permiso explícito, nómina), SEC-002, SEC-003 (ids de otro tenant) | `ExportEndpoints`, `RequestAuthorityExportHandler` | `StructureEndpointsAuthorityExportsTests.RF_AUT_005_…`, `Tst050Tests` |
| SEC-045, SEC-054, PRV-035 (la solicitud en la bitácora con quién, alcance, motivo y justificación) | `RequestAuthorityExportHandler` | `StructureEndpointsAuthorityExportsTests.RF_AUT_005_…` |

## 7. Lecturas y cancelación (parte 29e-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Reporting/Exports/ExportEndpoints.cs` | API-Exports (07: `GET /exports?kind=&status=` y `GET /exports/{exportId}` para "Solicitante, ADM"; `POST /exports/{exportId}/cancel` para el solicitante, K). La matriz no tiene un permiso para leer exportaciones, así que los tres piden la política de cualquier persona del tenant (`AuthorizationPolicies.TenantMember`, la misma de `/me/session`), declaran los roles de cualquier sesión y el manejador decide qué ve cada quien. |
| Quién ve qué | `ExportReads.ViewerAsync`, `ListExportsHandler` | El solicitante ve sus exportaciones; el administrador del tenant (TenantAdmin con alcance de todo el tenant) ve todas; nadie más ve ninguna. Una exportación que quien llama no ve responde 404, igual que una que no existe, para no revelar que existe. Una persona de la plataforma no lee las exportaciones del tenant. |
| Lista | `ListExportsHandler`, `ListExportsValidator` | Filtros `kind` y `status` con los nombres exactos de 07; `limit` de 1 a 200 (50 por omisión); de la más reciente a la más antigua con cursor opaco atado a los filtros que lo hicieron (`NameCursor`): un cursor de otros filtros es 400 en `cursor`. Cada elemento lleva quién la pidió (identificador y nombre visible), el periodo, el estado, la caducidad (`expiresAt`) y si los archivos siguen disponibles (D39: hasta un milisegundo antes de caducar). |
| Detalle | `GetExportHandler` | El resumen, para una exportación a la autoridad su alcance (razón social, centros, trabajadores, qué es sensible, plantilla y referencia), el corte (`cutoff`, cuando 29g lo tome), la clave del manifiesto y los archivos de `rep.ExportFile` ordenados por nombre (aún ninguno: los escribe 29g). Los enlaces de descarga llegan con 29i. |
| Cancelar | `CancelExportHandler` | Solo el solicitante (cualquier otra persona recibe 404, también el administrador que la ve, con un mensaje que lo dice) y solo mientras espera en `Queued` (`ExportJobs.Next`): en cualquier otro estado, o si un trabajador la tomó en el mismo instante (`RowVersion`), 409 `InvalidStateTransition`. Deja la entrada `ExportCancelled` en la bitácora con quién y el cambio de estado, sin rol: ningún permiso de la matriz concede cancelar, sino ser el solicitante. |
| Contrato | `openapi/v1.json`, `packages/api-client` | `ExportPage`, `ExportSummary`, `ExportRequester`, `ExportView`, `AuthorityExportScope`, `ExportCutoff` y `ExportFileView`; el cliente de Orval regenerado. |

Las pruebas están en `tests/Jornada.Modules.Reporting.Tests/Exports/ExportReadsTests.cs` (los filtros, el cursor, el periodo, el alcance, el corte y la disponibilidad de los archivos) y en `tests/Jornada.IntegrationTests/StructureEndpointsTests.ExportReads.cs` (de punta a punta: quién lee qué, las páginas, el detalle, el 404 para quien no la ve, el 404 del administrador al cancelar, el 409 al cancelar dos veces, la bitácora sin rol y otro tenant). La solicitud con un centro o un trabajador de otro tenant junto a una razón social propia responde 404 y no encola nada (SEC-003, `StructureEndpointsTests.AuthorityExports.cs`, hallazgo de la revisión de [#299](https://github.com/Eduard0corona/ChecadorDigital/pull/299)). Las tres operaciones entran en TST-050 (`OperationFixtures`): el detalle con una exportación de otra persona (el administrador la ve), cancelar con una exportación de quien llama, y cada id de otro tenant responde 404.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"ADM" de 07 es el administrador con alcance de todo el tenant**: un TenantAdmin asignado a una razón social o a un centro ve solo lo que pidió, como cualquier otra persona.
- `SUPUESTO:` **Las lecturas y cancelar usan la política de cualquier persona del tenant en lugar de un permiso nuevo de la matriz**, porque 07 los da al solicitante, que puede ser cualquier persona (la constancia propia, los reportes de 04), y la regla de quién ve qué vive en el manejador; agregar un permiso `Export.View` a la matriz sería un cambio del paquete normativo.
- `SUPUESTO:` **Una exportación que quien llama no ve responde 404 y no 403**, para no revelar que existe (los casos IDOR de SEC-029).
- `SUPUESTO:` **Quien no pidió la exportación no la encuentra para cancelarla (404), aunque la vea (el administrador)**: 07 da cancelar solo al solicitante y la suite de TST-050 reserva el 403 para los roles fuera del contrato.
- `SUPUESTO:` **El identificador de un archivo (`fileId`) es su nombre**: `rep.ExportFile` tiene como llave el tenant, la exportación y el nombre, sin un identificador propio.
- `SUPUESTO:` **La acción de bitácora de la cancelación es `ExportCancelled`**: 06 enumera las acciones con "…" y cada módulo nombra las suyas.
- `SUPUESTO:` **El detalle muestra la referencia de la solicitud pero no la justificación de lo sensible**: la referencia es el folio que quien pide y el administrador necesitan para reconocerla; la justificación queda en la fila y su digest en la bitácora.
- `SUPUESTO:` **La entrada `ExportCancelled` no lleva rol (`ActorRole` vacío, que 06 admite)**: el rol de la bitácora es el del permiso con que se concedió la operación, y cancelar no lo concede un permiso de la matriz sino ser quien pidió la exportación (07: "Solicitante"); la entrada sí dice quién canceló (`ActorUserId`) y el cambio de estado, que es lo que pide SEC-045.
- `SUPUESTO:` **"Hoy" de la solicitud se cuenta en la zona de referencia de la plataforma (`America/Mexico_City`) y no en la zona por omisión del tenant**: con ese día termina el periodo (§3) y se elige la plantilla vigente (§6), y el catálogo de la plataforma decide en esa misma zona qué versión está vigente, igual que Organización lee en ella las asignaciones de hoy; contar "hoy" en otra zona pediría un día que el catálogo no considera. Hallazgo de la revisión de [#299](https://github.com/Eduard0corona/ChecadorDigital/pull/299).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 07 API-Exports (lista y detalle para el solicitante y el administrador; cancelar solo en cola) | `ListExportsHandler`, `GetExportHandler`, `CancelExportHandler` | `StructureEndpointsExportReadsTests.RF_AUT_005_the_requester_and_the_administrator_read_an_export_…` |
| RF-AUT-005, RF-REP-012 (parcial: la lista del centro de exportaciones; UX-113 llega con la web) | `ExportReads`, `ListExportsValidator` | `ExportReadsTests`, `StructureEndpointsExportReadsTests.RF_AUT_005_the_requester_…` |
| D39, SEC-054 (los archivos viven 7 días) | `ExportReads.Summary` | `ExportReadsTests` (un milisegundo antes y en la caducidad) |
| SEC-029 (quién ve qué, IDOR con 404, la plataforma no lee el tenant), SEC-002, SEC-003 (ids de otro tenant) | `ExportReads.ViewerAsync`, `ExportEndpoints` | `StructureEndpointsExportReadsTests.RF_AUT_005_the_requester_…`, `Tst050Tests` |
| SEC-045 (la cancelación en la bitácora) | `CancelExportHandler` | `StructureEndpointsExportReadsTests.RF_AUT_005_the_requester_…` |

## 8. Cuota `exports` (parte 29e-3)

| Qué | Dónde | Cómo |
|---|---|---|
| Solicitudes por hora | `Jornada.Api/RateLimiting/ExportsLimits.cs`, `ExportsPolicy.cs` | La política `exports` de 07 §1.7 en el host: un *token bucket* por tenant (`tenant_id` de la sesión) de `RateLimiting:Exports:RequestsPerHour` (20) que recupera una solicitud cada hora / 20 (3 minutos), sin cola. Pasado el límite, 429 `RateLimited` con `Retry-After`, `RateLimit-Policy: "exports";q=20;w=3600` y `RateLimit`, antes del manejador y antes de la idempotencia. Una sesión sin tenant no se cuenta (la autorización responde antes). |
| Exportaciones en curso | `Reporting/Exports/ExportQueue.cs` | El manejador de la solicitud, después de todas sus demás reglas, toma el candado del tenant (`sp_getapplock` exclusivo de la transacción, `rep.ExportJob/{tenant}/in-progress`, 10 s), cuenta las exportaciones del tenant en `Queued` o `Running` y, si llegan a `RateLimiting:Exports:InProgress` (3), responde 429 `RateLimited` con `Retry-After` de `RetryAfterSeconds` (60). Dos solicitudes al mismo tiempo se turnan y la segunda cuenta la primera. |
| El 429 de un manejador | `ErrorType.RateLimited`, `Error.RateLimited`, `ErrorCodes.RateLimited`, `ProblemMapping` | Una categoría nueva del núcleo que el host responde como 429 `RateLimited`, igual que el del limitador. La respuesta no se guarda como la de su `Idempotency-Key` (ningún comando se confirmó), así que reintentar con la misma llave vuelve a intentar. |
| Contrato | `openapi/v1.json` | `POST /exports/authority` declara `x-rate-limit-policy: exports` y su 429 con `Retry-After`, `RateLimit-Policy` y `RateLimit`. |
| Configuración | `RateLimiting:Exports` | El host lee `RequestsPerHour` (1 a 100,000) y Reporting `InProgress` (1 a 10,000) y `RetryAfterSeconds` (1 a 3600) de la misma sección; un valor fuera de rango detiene el arranque. Las pruebas de integración suben los límites (`ApiServer`) porque TST-050 pide varias exportaciones en un tenant. |

Las pruebas están en `tests/Jornada.Api.Tests/RateLimitingTests.cs` (los límites por omisión, la partición por tenant, el 429 de la hora con su política y un tenant que no afecta a otro), `tests/Jornada.Modules.Reporting.Tests/Exports/ExportQueueTests.cs` (los límites de en curso, el nombre del candado y el `Retry-After` solo en el 429), `ProblemCatalogTests` y `ProblemDetailsContractTests` (la categoría nueva) y `tests/Jornada.IntegrationTests/StructureEndpointsTests.ExportQuota.cs` (de punta a punta con 2 en curso y 5 por hora: una en cola y otra tomada llenan el lugar, el 429 no deja fila, cancelar libera lugar y la misma llave entonces encola, el 429 de la hora con su política, y otro tenant con su propio lugar).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"En curso" son las exportaciones del tenant en cola o generándose (`Queued`, `Running`), de cualquier tipo y de cualquier solicitante**: 07 particiona la política por tenant.
- `SUPUESTO:` **El tope de en curso se revisa al final de las reglas de la solicitud**, para que una solicitud con un error oiga de su error y no de la cola.
- `SUPUESTO:` **Nadie sabe cuándo termina una exportación en curso, así que el 429 de en curso pide reintentar en un minuto** (`RetryAfterSeconds`) y no manda `RateLimit-Policy` ni `RateLimit`, que describen una cuota con ventana.
- `SUPUESTO:` **Cada solicitud que llega al endpoint cuenta para la hora**, también una que el manejador rechaza después (400, 403, 404, 422) y la repetición de una `Idempotency-Key`: 07 cuenta solicitudes y el limitador corre antes del endpoint.
- `SUPUESTO:` **07 no da ráfaga a la política, así que la cubeta guarda la hora entera**: 20 seguidas y después una cada 3 minutos.
- `SUPUESTO:` **Los límites mayores de un plan (07 §1.7: `plat.Plan.LimitsJson`) llegan con los planes**; hasta entonces todos los tenants tienen los del host.
- `SUPUESTO:` **Si el candado del tenant no llega en 10 s, la solicitud recibe el mismo 429** (algo está atorado y reintentar más tarde es lo correcto).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 07 §1.7 `exports` (20 solicitudes por hora por tenant) | `ExportsLimits`, `ExportsPolicy`, `RateLimitingSetup` | `RateLimitingTests`, `StructureEndpointsExportQuotaTests.Past_its_exports_in_progress_or_its_requests_of_the_hour_…` |
| 07 §1.7 `exports` (≤ 3 en curso) | `ExportQueue`, `RequestAuthorityExportHandler` | `ExportQueueTests`, `StructureEndpointsExportQuotaTests.Past_its_exports_in_progress_…` |
| 07 §1.3 (`RateLimited` con `Retry-After`), 07 §1.4 (un 429 no se guarda como respuesta de la llave) | `ErrorType.RateLimited`, `ProblemMapping`, `ExportQueue.Answer` | `ProblemCatalogTests`, `ProblemDetailsContractTests`, `StructureEndpointsExportQuotaTests.Past_its_exports_in_progress_…` |
| SEC-002 (cada tenant con su cubeta y su cola) | `ExportsPolicy.PartitionOf`, `ExportQueue.Resource` | `RateLimitingTests`, `ExportQueueTests`, `StructureEndpointsExportQuotaTests.Past_its_exports_in_progress_…` |

## 9. Contratos de Organization (parte 29f-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Razón social | `IOrganizationQueries.GetEmployerProfileAsync`, `EmployerProfile` | El nombre, el RFC y los registros patronales de la razón social del tenant (activos o no, cada uno con su centro si lo tiene, por número): las columnas `employer.legalName`, `employer.rfc` y `employer.registrationNumber`. Son datos de la empresa, no personales. `RegistrationNumberFor(centro)` elige el de una fila: entre los de su centro y los de toda la razón social, uno activo antes que uno inactivo, luego el del centro antes que el general, luego el primero por número. |
| Centros | `IOrganizationQueries.GetWorkSiteLabelsAsync`, `WorkSiteLabel` | El código y el nombre de hasta 200 centros del tenant a la vez (`workSite.code`, `workSite.name`), como `GetWorkSiteNamesAsync`. |
| Relaciones del periodo | `IOrganizationQueries.ListEmployerEmploymentsAsync`, `EmployerEmployment` | Las relaciones laborales con la razón social que tocan el periodo (alta ≤ último día y baja ≥ primer día, ambos incluidos), también las que terminaron en él (RF-AUT-001 CA1), cada una con el número del trabajador y las adscripciones que la tocan dentro del periodo, con su vigencia completa. Por páginas de hasta 200 trabajadores: cada página trae todas las relaciones de sus trabajadores, en el orden de la base por trabajador y luego por alta, y la siguiente empieza después del último trabajador; una página vacía es el final. Los nombres siguen saliendo de `GetEmployeeDisplayNamesAsync`. |
| Dobles de prueba | `WorkdayWorld`, `WorkdayInputsReaderTests`, `PunchGeofenceTests`, `PunchNetworkTests`, `ServerTimeTests` | Los tres miembros nuevos lanzan `NotSupportedException`, como los demás que esos dobles no usan. |
| MINOR de [#301](https://github.com/Eduard0corona/ChecadorDigital/pull/301) | `tests/Jornada.IntegrationTests/StructureEndpointsTests.ExportQuota.cs`, `ExportQueueTests` | `Simultaneous_requests_of_a_tenant_with_room_for_one_…` lanza 5 solicitudes a la vez (llaves distintas) contra un tenant con lugar para una sola en curso: exactamente un 202, cuatro 429 `RateLimited` con `Retry-After` y una exportación en la base. Sin el candado del tenant (o con uno que se suelte antes de confirmar) las cinco contarían cero en curso y se encolarían. |

Las pruebas están en `tests/Jornada.Modules.Organization.Tests/EmployersAndSites/EmployerProfileTests.cs` (la elección del registro patronal) y en `tests/Jornada.IntegrationTests/StructureEndpointsTests.ExportSources.cs`. Esta última arma con la API una razón social con tres registros (uno inactivo) y dos centros, y a seis trabajadores: uno que cambia de centro, uno que se da de baja y se recontrata con otro número, uno que pasa a otra razón social, uno que salió antes del periodo, uno que llega después y uno de otra razón social. Luego recorre las páginas de uno en uno y comprueba que cada trabajador sale una vez, con todas sus relaciones juntas y en el mismo orden que una sola página, y que otro tenant no ve nada.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El registro patronal de una fila es el activo de su centro, si no el activo de toda la razón social; uno inactivo solo cuando no hay activo, y nunca el de otro centro.** 06 no guarda la historia del estado de un registro, así que su estado actual vale para todo el periodo.
- `SUPUESTO:` **Las páginas de relaciones se cortan por trabajador en el orden de la base** (`uniqueidentifier`), no por número de empleado: el número cambia entre relaciones de la misma persona y el corte por trabajador deja juntas todas sus relaciones. El generador (29g-1, §12) escribe las filas por trabajador en el orden de estas páginas y luego por fecha y hora.
- `SUPUESTO:` **Una relación trae las adscripciones del trabajador que la tocan dentro del periodo, con su vigencia completa**, sin recortarlas a la relación ni al periodo; el generador decide cómo recortarlas en cada fila.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-001 CA1 (los trabajadores del periodo, también los dados de baja; parcial: la generación llega en 29g) | `ListEmployerEmploymentsAsync` | `StructureEndpointsExportSourcesTests.An_export_reads_the_employer_with_its_registrations_the_work_sites_and_the_relations_of_a_period_…` |
| RN-242 (las columnas de la razón social y del centro de la plantilla), 06 ENT-Employer, ENT-EmployerRegistration, ENT-WorkSite | `GetEmployerProfileAsync`, `EmployerProfile.RegistrationNumberFor`, `GetWorkSiteLabelsAsync` | `EmployerProfileTests`, `StructureEndpointsExportSourcesTests.An_export_reads_the_employer_…` |
| SEC-002 (cada tenant lee solo lo suyo) | RLS y filtro del tenant de `OrganizationDbContext` | `StructureEndpointsExportSourcesTests.An_export_reads_the_employer_…` (otro tenant: nulo y vacío) |

## 10. Contrato de TimeTracking (parte 29f-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Marcajes para exportar | `ITimeTrackingQueries.GetPunchesForExportAsync`, `PunchForExport` | Los marcajes de un trabajador en un intervalo, los mismos y en el mismo orden que `GetPunchesInForceAsync` (los invalidados incluidos: el archivo muestra su estado), cada uno con sus valores vigentes (`PunchInForce`) y lo que registró: folio, razón social y centro de su relación, zonas de captura y de referencia, reloj que declaró el dispositivo o el navegador, fuente y estado de la hora (una hora estimada sale como estimada, RN-007), si fue sin conexión, canal, resultado de la verificación, municipio, resultado de la geocerca y `seq` en la cadena del trabajador. Son las columnas `punch.*` del vocabulario de 29a. |
| Coordenadas | `PunchCoordinates` | Solo cuando la exportación las pide (`withCoordinates`, RF-AUT-002 CA2): sin eso la consulta ni siquiera lee `time.PunchLocation`. De las lecturas que siguen guardadas (sin suprimir y antes de su `RetainUntilUtc`, D34) se descifran en memoria la latitud, la longitud y la precisión, con lo que dijo el dispositivo (simulada, aproximada). Nunca se registran. |
| Reloj | `TimeTrackingQueries` | El `IClock` del módulo, el mismo de `RecordPunch`, decide qué lecturas siguen guardadas. |
| Dobles de prueba | `WorkdayWorld`, `WorkdayInputsReaderTests` | El miembro nuevo lanza `NotSupportedException`, como los demás que esos dobles no usan. |
| MINOR de [#302](https://github.com/Eduard0corona/ChecadorDigital/pull/302) | `tests/Jornada.IntegrationTests/StructureEndpointsTests.ExportSources.cs` | Los bordes del periodo de `ListEmployerEmploymentsAsync`: Hugo, con último día el 1-feb (el primero del periodo), sale; Iris, con último día el 31-ene, no; Juan, con alta el 31-mar (el último), sale. Un `>` en lugar de `>=` en la baja, o un `<` en lugar de `<=` en el alta, hace fallar la prueba. |

La prueba está en `tests/Jornada.IntegrationTests/TimeTrackingQueriesTests.cs` (`RF_AUT_002_a_punch_for_the_export_…`): tres marcajes web, una lectura guardada 90 días en la entrada y otra (simulada y aproximada) guardada un día en la salida, como las guarda el marcaje (`PunchLocations.NewAsync`). Comprueba que sin coordenadas salen los mismos marcajes que lee el cálculo, con lo que registró cada uno; que con coordenadas cambian solo las coordenadas; que al vencer la retención de la salida deja de salir la suya, aunque el job aún no la borre; y que otro tenant no ve nada.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La fecha de retención es toda la regla de las coordenadas**: 06 dice que `RetainUntilUtc` se extiende con una disputa, una revisión abierta o una retención legal, así que una lectura vencida no se exporta aunque el job de retención (que llega con su bloque) todavía no la haya borrado.
- `SUPUESTO:` **Una lectura simulada o aproximada se exporta con sus coordenadas y lo dice** (`Mocked`, `Approximate`); el vocabulario de 29a aún no tiene columnas para eso, así que el generador las usará cuando una plantilla las pida.
- `SUPUESTO:` **La consulta es por trabajador**, como `GetPunchesInForceAsync`; el generador (29g) recorre los trabajadores de cada página de 29f-1. El corte por `seq` lo declara el manifiesto con la transacción `SNAPSHOT` de 29g; aquí cada marcaje solo trae su `seq`.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-002 CA1 (hora local y de referencia con desplazamiento, método de verificación; parcial: el archivo llega en 29g) | `GetPunchesForExportAsync`, `PunchForExport` | `TimeTrackingQueriesTests.RF_AUT_002_a_punch_for_the_export_…` |
| RF-AUT-002 CA2 (coordenadas exactas solo con justificación), D34 (retención de la ubicación), PRV-035 | `GetPunchesForExportAsync` (`withCoordinates`, `ReadingsAsync`) | `TimeTrackingQueriesTests.RF_AUT_002_a_punch_for_the_export_…` (sin pedirlas, ninguna; vencida, no sale) |
| SEC-002 (cada tenant lee solo lo suyo) | RLS y filtro del tenant de `TimeTrackingDbContext` | `TimeTrackingQueriesTests.RF_AUT_002_a_punch_for_the_export_…` (otro tenant: vacío) |

## 11. Contratos de Attendance e Integrity (parte 29f-3)

| Qué | Dónde | Cómo |
|---|---|---|
| Jornadas para exportar | `IAttendanceQueries.GetWorkdaysForExportAsync`, `WorkdayForExport` | Las jornadas calculadas de un trabajador cuya fecha cae en el rango, por fecha y luego por su lugar en ella (`Ordinal`, RN-005); una fecha sin jornada no sale. Cada una con lo que el cálculo escribió en `att.WorkdayRecord`: razón social y centro con que se calculó, zona de referencia, modalidad, tipo de día, festivo y si se designó a trabajarlo, clasificación (RN-045), primera entrada y última salida vigentes (una abierta no tiene fin: la salida nunca se estima), los minutos (S_d, bruto, W_d, pausas, provisionales, en disputa, ordinarios, excedentes, descanso y festivo), las banderas de RN-031 con `NoAgreement` y `Exempt`, y la versión del cálculo y del conjunto de reglas (RN-222). Son las columnas `workday.*` del vocabulario de 29a. |
| Fecha de jornada de cada marcaje | `WorkdayForExport.PunchIds` | Los marcajes que el cálculo puso en la jornada, los invalidados incluidos, leídos de `SegmentsJson` (`punches` e `invalidated`): de ahí toma el generador la columna `punch.workdayDate` (RN-004), que el marcaje solo trae cuando una corrección `ReassignWorkdayDate` se la dio. |
| Corte por `seq` | `IIntegrityLedger.GetChainHeadsAsync`, `ChainCut` | La cabeza de la cadena de hasta 200 trabajadores (una página de relaciones de 29f-1): su último `seq` y el `entryHash` de esa entrada, sin bloquear nada. Un trabajador sin cadena no sale, uno repetido se lee una vez y otro tenant no ve nada (RLS). Leída dentro de la transacción `SNAPSHOT` de 29g, la cabeza y los hechos que la exportación lee son del mismo momento: es el corte `ChainHeadSeq` de 07. |
| Dobles de prueba | `RacingAttendanceQueries` | El miembro nuevo delega en la consulta real. |
| 2 MINOR de [#303](https://github.com/Eduard0corona/ChecadorDigital/pull/303) | `tests/Jornada.IntegrationTests/TimeTrackingQueriesTests.cs` | La comida trae una lectura suprimida (`SuppressedAtUtc`, PRV-035, D34) que conserva su cifrado y sigue dentro de su retención: sale sin coordenadas, así que quitar el filtro de supresión hace fallar la prueba. La salida es simulada y no aproximada, así que cruzar `Mocked` con `Approximate` también la hace fallar (RF-AUT-002 CA2). |

Las pruebas están en `tests/Jornada.IntegrationTests/RecalculateWorkdayTests.cs` (`RF_AUT_002_a_workday_for_the_export_…`: una jornada que escribe el recálculo real, junto a una segunda jornada abierta de la misma fecha con minutos ya clasificados y jornadas fuera del rango; comprueba el orden, los valores, las banderas, los marcajes de cada jornada y que otro tenant no ve nada) y en `tests/Jornada.IntegrationTests/LedgerTests.cs` (`RF_AUT_001_the_heads_of_the_chains_are_the_cut_…`: dos cadenas, un trabajador sin cadena, el verificador que recorre la cadena hasta el corte, otro tenant y el límite de 200).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La jornada se exporta como el cálculo la escribió**, con la razón social, el centro y el calendario de ese cálculo, no los de hoy: es lo que se calculó (RN-222), y si algo cambió después, el recálculo ya escribió la jornada nueva.
- `SUPUESTO:` **Los minutos que aún no se clasifican salen en 0** (ordinarios, excedentes, descanso y festivo, hasta el bloque que los clasifica), igual que en `att.WorkdayRecord`; el archivo no distingue "0" de "aún no clasificado".
- `SUPUESTO:` **El corte se lee por páginas de 200 trabajadores**, como las relaciones de 29f-1; qué guarda `CutoffJson` lo decide 29g y qué declara el manifiesto, BLK-F1-030.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-002 (jornadas con inicio, fin y minutos; parcial: el archivo llega en 29g) | `GetWorkdaysForExportAsync`, `WorkdayForExport` | `RecalculateWorkdayTests.RF_AUT_002_a_workday_for_the_export_…` |
| RF-AUT-001 (el manifiesto de integridad declara el corte por `seq` de cada cadena, 05 §11.4; parcial: el manifiesto es de BLK-F1-030) | `GetChainHeadsAsync`, `ChainCut` | `LedgerTests.RF_AUT_001_the_heads_of_the_chains_are_the_cut_…` |
| SEC-002 (cada tenant lee solo lo suyo) | RLS y filtros de `AttendanceDbContext` e `IntegrityDbContext` | Las dos pruebas (otro tenant: vacío) |

## 12. Generador de la exportación (parte 29g-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Plan | `Exports/AuthorityExportPlan.cs` | Lo que genera una exportación, leído de la solicitud que guardó `FiltersJson` (29e-1): razón social, centros y trabajadores (ninguno es todos), periodo y si incluye las coordenadas exactas, con los archivos y columnas de la versión de plantilla elegida. Sin plan si los filtros no se leen como la solicitud los escribió. `Holds`: un día es de la exportación si es de su razón social, de un centro que alcanza y de una fecha del periodo (04 REP-028: "solo sus días bajo ese patrón"). |
| Población | `AuthorityExportGenerator.Population` | Por páginas de 200 trabajadores (29f-1): los que la solicitud nombra (todos si no nombra) con una adscripción del periodo a uno de sus centros (cualquiera si no nombra centros), los dados de baja y los trasladados incluidos (RF-AUT-001 CA1). |
| Filas | `Exports/AuthorityExportRows.cs` | `jornadas`: cada jornada calculada (29f-3) con su inicio y fin en la zona de referencia y en la zona donde se capturó el marcaje que los da, sus minutos y sus banderas (los nombres de sus estados). `marcajes`: cada marcaje (29f-2) con su fecha de jornada. `trabajadores`: una fila por relación y adscripción del periodo. Todas llevan razón social, RFC, el registro patronal de su centro, el centro y el trabajador (el número de la relación vigente ese día y el nombre). Un campo del vocabulario sin valor falla en lugar de escribirse vacío. |
| Archivos | `AuthorityExportGenerator.GenerateAsync`, `Domain/Exports/ExportFileStream.cs` | Un pase por archivo de la plantilla, en su orden; dentro de la transacción `SNAPSHOT` de 29g-2, cada pase lee los mismos hechos. Cada archivo va a la subida que da un `ExportFileOpener` (el contenedor `exports`, §13) a través de `ExportFileStream`, que cuenta los bytes y calcula su SHA-256 mientras se escriben, sin volver a leerlos (06 ENT-ExportFile, RF-AUT-003), y la subida se confirma solo cuando el archivo está completo (§13). El resultado da cada archivo (nombre `{plantilla}.csv`, tipo, filas, SHA-256 y tamaño) y el corte por `seq` de los trabajadores de la exportación: las cabezas de sus cadenas (29f-3), leídas en el primer pase. |
| Fallas | `ExportGenerationException`, `ExportGenerationErrors` | Un archivo en un formato que aún no se escribe (el PDF, que llega con 29h-2; el XLSX se escribe desde 29h-1, §25) o una razón social que ya no es del tenant fallan antes de escribir nada, con el código que guardará `ErrorCode` (sin datos personales). Una lectura que falla a la mitad (o una cancelación) sale tal cual, y su archivo queda sin confirmar (§13). |
| Privacidad | Todo lo anterior | Las coordenadas exactas se leen (y se descifran) solo si la solicitud las incluyó y la plantilla tiene columna para ellas; si no, la columna queda vacía (29a). Los nombres y las coordenadas solo van al archivo: nada se registra. |
| 2 MINOR de [#304](https://github.com/Eduard0corona/ChecadorDigital/pull/304) | `tests/Jornada.IntegrationTests/RecalculateWorkdayTests.cs` | Los bordes de `GetWorkdaysForExportAsync`: un solo día (el anterior) trae su jornada, y un rango que empieza el día después de la fecha trae la jornada de su último día y no las de la fecha; un `<` en lugar de `<=` en la fecha final, o un `>` en la inicial, hace fallar la prueba. La jornada abierta es un festivo no designado y cada uno de sus minutos tiene un valor propio, distinto de los de la jornada calculada, así que dos campos cruzados en el constructor posicional de `WorkdayForExport` (festivo y designado, provisional y en disputa, descanso y festivo trabajados, pausas) también la hacen fallar. |

Las pruebas están en `tests/Jornada.Modules.Reporting.Tests/Exports`, con dobles en memoria de los cuatro contratos (`ExportSources.cs`), que responden como dice cada contrato y anotan qué se les pidió. `AuthorityExportGeneratorTests` arma una razón social con dos centros (Monterrey y Tijuana) y cuatro trabajadores: Ana, que marca la entrada desde un navegador en Tijuana; Beto, que se da de baja a mitad del periodo; Carla, que se traslada de Tijuana a Monterrey; y Diego, que solo está en Tijuana. Comprueba la población con y sin centros y con trabajadores nombrados, las horas de inicio y fin en las dos zonas, la fecha de jornada de cada marcaje (reasignada, del cálculo o local) y lo que queda fuera (otra razón social, otra fecha), las coordenadas con y sin pedirlas, el SHA-256, el tamaño y las filas de cada archivo, las páginas de 200 con 450 trabajadores y las dos fallas, y (desde 29g-2) que cada archivo se confirma una vez completo y que el de una lectura que falla no se confirma. `AuthorityExportPlanTests` lee el plan de la solicitud; `AuthorityExportRowsTests` comprueba que cada campo del vocabulario tiene un valor de su tipo y el flujo que calcula el SHA-256.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las filas van por trabajador, en el orden de las páginas (el de la base), y luego por fecha y hora.** La plantilla v1 no tiene orden, y ordenar por número de trabajador obligaría a leer toda la población antes de escribir la primera fila. Un orden en la plantilla sería un esquema nuevo (`jornada-export-template/v2`).
- `SUPUESTO:` **Los valores enumerados se escriben con su código de 06** (`ClockIn`, `Valid`, `Web`, `ServerReceipt`, `OnSite` y los nombres de los estados en las banderas), no con una etiqueta en español: son estables y se cotejan con el registro. Una plantilla de la STPS que pida etiquetas necesitaría un formato de columna nuevo.
- `SUPUESTO:` **La hora local del inicio y del fin de una jornada es la de la zona donde se capturó el marcaje que la da** (Z6). Si ningún marcaje de la jornada cae en ese instante, se usa la zona de referencia.
- `SUPUESTO:` **La fecha de jornada de un marcaje es la que le dio una corrección `ReassignWorkdayDate` (RN-160); si no tiene, la que registró el cálculo; y mientras el cálculo no lo haya visto, su fecha local en la zona de referencia (RN-004).** Los marcajes y las jornadas se leen con 2 días de margen alrededor del periodo, para que un turno nocturno o una zona detrás de UTC no deje fuera un marcaje del periodo ni meta uno de otra fecha.
- `SUPUESTO:` **Una relación sin adscripción en el periodo se escribe una vez, sin centro, salvo que la exportación se limite a centros.** El fin de una adscripción se escribe como su último día (`ValidTo` menos un día), igual que el fin de la relación.
- `SUPUESTO:` **El número de trabajador de una fila es el de la relación vigente ese día.** Si ninguna relación cubre el día (una jornada registrada con la razón social fuera de las fechas de sus relaciones), se usa el de la más reciente.
- `SUPUESTO:` **El corte es de la población, no de las filas.** Un trabajador de la exportación entra al corte aunque no tenga jornadas ni marcajes en el periodo, porque el paquete dice de quién es el registro y hasta dónde llega su cadena.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-001 CA1 (todos los adscritos del periodo, también los dados de baja; parcial: de punta a punta en 29g-3) | `AuthorityExportGenerator.Population`, `AuthorityExportPlan.Holds` | `AuthorityExportGeneratorTests.RF_AUT_001_CA1_the_export_of_a_work_site_holds_every_worker_adscribed_in_the_period_…`, `Without_work_sites_…`, `An_export_of_some_workers_…` |
| RF-AUT-002 CA1 (inicio y fin en ISO 8601 con desplazamiento, hora local y de referencia; parcial: de punta a punta en 29g-3) | `WorkdayExportRow`, `PunchExportRow` | `AuthorityExportGeneratorTests.RF_AUT_002_CA1_each_workday_has_its_start_and_end_…`, `A_punch_is_of_the_workday_…` |
| RF-AUT-002 CA2, PRV-035 (coordenadas exactas solo con justificación) | `AuthorityExportGenerator.PunchRowsAsync`, `ExportLayout` | `AuthorityExportGeneratorTests.RF_AUT_002_CA2_by_default_…`, `RF_AUT_002_CA2_the_exact_coordinates_are_read_…` |
| RF-AUT-003 (SHA-256 de cada archivo; el manifiesto es de BLK-F1-030) | `ExportFileStream`, `GeneratedExportFile` | `AuthorityExportGeneratorTests.Each_file_is_written_…`, `AuthorityExportRowsTests.The_stream_of_a_file_…` |
| 05 §11.4, 04 REP-028 (corte por `seq` de cada cadena) | `GeneratedAuthorityExport.Cut` | `AuthorityExportGeneratorTests.RF_AUT_001_CA1_…` (el corte), `The_relations_are_read_in_pages_of_200_…` |
| RN-242 (columnas de la plantilla sin código por formato) | `AuthorityExportRows.cs` | `AuthorityExportRowsTests.Every_field_of_a_data_set_has_a_value_of_its_kind` |

## 13. Almacén de archivos y lectura `SNAPSHOT` (parte 29g-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Lectura de un instante | `Jornada.Application/ISnapshotReader.cs`, `Infrastructure/Persistence/SqlSnapshotReader.cs` | La conexión compartida del scope (05 §3.5) con una transacción de aislamiento `SNAPSHOT` a la que se unen todos los contextos de módulo: cada consulta de la lectura ve las filas confirmadas antes de la primera, aunque mientras tanto se confirmen marcajes o recálculos, y ninguna espera a una escritura (05 §11.4: "con aislamiento `SNAPSHOT` para el corte"). El tenant del scope va en la sesión, como en un comando. Siempre termina con *rollback*: lo que escriba no se guarda. Un comando dentro de la lectura se rechaza como uno anidado, y una lectura no empieza dentro de un comando. |
| La base lo permite | `DbMigrator/SnapshotIsolationReader.cs` | Azure SQL Database trae `ALLOW_SNAPSHOT_ISOLATION ON`; un SQL Server lo trae apagado (desarrollo y pruebas), y sin él toda lectura falla (error 3952). El migrador lo enciende si está apagado, fuera de transacción, y no toca una base que ya lo tiene. |
| Almacén de archivos | `Infrastructure/Exports/IExportBlobStore.cs`, `BlobExportStore.cs`, `ExportBlobPaths.cs` | El contenedor `exports` con la identidad de la app (sin llaves compartidas). Cada blob vive en `{tenantId}/{exportJobId}/{uuid}`: tres UUID en minúsculas y nada más (sin nombre de archivo ni datos personales, 05 §13.5), el último aleatorio para que no se adivine (05 §4.5 (3)), y el mismo prefijo que guarda `CK_ExportFile_BlobPath` (§5). Uno por scope, de su tenant: una ruta de otro tenant o con otra forma se rechaza antes de llamar al servicio (05 §4.5 (6), TST-052). |
| Subida | `Infrastructure/Exports/BlockBlobExportUpload.cs` | En bloques de 4 MiB que se envían al llenarse (sin el archivo entero en memoria); el blob aparece solo al confirmar la lista de bloques, con su tipo de contenido y sin metadatos. Una subida que se desecha sin confirmar no deja nada: el servicio descarta los bloques nunca confirmados. La confirmación rechaza una ruta que ya tiene blob (`If-None-Match: *`). |
| Generador | `AuthorityExportGenerator.GenerateAsync` | El `ExportFileOpener` da una subida; el generador la confirma cuando el archivo está completo y la desecha siempre. El escritor del CSV vacía lo que tiene aun cuando una lectura falla (un `StreamWriter` lo hace al desecharse), por eso no basta con cerrar el flujo. |
| Configuración | `ExportsServiceCollectionExtensions.AddJornadaExportFiles`, `WorkerHost`, Bicep | `Exports:ContainerUri` (Bicep: `Exports__ContainerUri`, solo en el Worker, que ya es Storage Blob Data Contributor del contenedor). Sin ese valor (desarrollo, pruebas) no hay almacén: la generación de 29g-3 no se registra y la exportación espera en la cola. |
| 3 MINOR de [#305](https://github.com/Eduard0corona/ChecadorDigital/pull/305) | `AuthorityExportGeneratorTests`, `ExportCellFormatter` | La fecha que registró el cálculo ahora decide en la prueba: la salida nocturna a la 01:00 del 1 de marzo es de la jornada del 28 de febrero (con solo su fecha local entraría a marzo) y la salida a las 00:30 del 1 de abril es de la jornada del 31 de marzo (con solo su fecha local quedaría fuera); un marcaje reasignado al 31 de marzo que el cálculo todavía tiene en el 1 de abril sale con la fecha de la reasignación (RN-160). Quitar la búsqueda en lo calculado, o darle prioridad sobre la reasignación, hace fallar la prueba. El `<summary>` de las horas y minutos vuelve a su método. El cierre de la subida tras una falla ya lo resuelve la confirmación explícita de esta parte (fila "Generador"). |

Las pruebas son de integración. `SnapshotReaderTests` (SQL Server): una fila que otra conexión confirma durante la lectura no aparece en la segunda consulta y sí después; cada lectura ve solo su tenant; lo escrito en una lectura no queda, una lectura que falla regresa la misma excepción, un comando dentro de una lectura y una lectura dentro de un comando se rechazan, y el scope sigue sirviendo después; el migrador enciende `ALLOW_SNAPSHOT_ISOLATION` en una base que lo tenía apagado. `ExportBlobStoreTests` (Azurite): un archivo confirmado está en su ruta con todos sus bytes en bloques, escritos de forma síncrona y asíncrona, y con su tipo; un *flush* no lo hace visible; una subida desechada sin confirmar no deja blob; un blob no se sobrescribe; borrar dos veces lo encuentra una vez; y las rutas de otro tenant, en mayúsculas, con otra carpeta, con `..` o con un nombre de archivo se rechazan. En las pruebas unitarias del generador, el doble de la subida anota qué se confirmó.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La lectura de un instante es un servicio de la persistencia compartida (`ISnapshotReader`), no del módulo**, porque los contratos que lee el generador son de cuatro módulos y todos usan la conexión del scope. Nunca escribe: la generación guarda sus filas en un comando aparte, después de la lectura (29g-3).
- `SUPUESTO:` **El migrador enciende `ALLOW_SNAPSHOT_ISOLATION`** en lugar de exigirlo a quien administra el servidor: en Azure SQL Database ya está encendido y no hace nada; en un SQL Server local la exportación no funcionaría sin él.
- `SUPUESTO:` **El almacén vive en `Jornada.Infrastructure`**, como los de la tzdb y los mapas base, con la verificación del prefijo del tenant en cada operación. La lectura del archivo para la descarga llega con 29i.
- `SUPUESTO:` **La subida es en bloques propios y no con `OpenWrite` del SDK**, que confirma lo escrito al vaciarse o desecharse el flujo y dejaría medio archivo como si estuviera completo.
- `SUPUESTO:` **Un archivo ya confirmado de una generación que falla después** (el segundo archivo falla) lo borra el job (29g-3) y, si no pudo, la política de ciclo de vida del contenedor (29i).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 05 §11.4, 04 REP-028 (el paquete se construye con una transacción `SNAPSHOT` y corte en el `seq` de cada cadena al iniciar; parcial: el job es de 29g-3) | `ISnapshotReader`, `SqlSnapshotReader`, `UnitOfWorkConnection.BeginAsync` | `SnapshotReaderTests.Every_query_of_a_read_sees_the_rows_committed_before_its_first_one_…`, `What_a_read_writes_is_never_kept_…`, `A_read_that_fails_…` |
| 05 §11.4, D23 (lee del primario con versiones de fila, sin réplica) | `SnapshotIsolationReader` | `SnapshotReaderTests.The_migrator_allows_snapshot_isolation_…` |
| 05 §13.5, 05 §4.5 (3) y (6), TST-052 (parcial: la descarga por ID es de 29i) | `ExportBlobPaths`, `BlobExportStore` | `ExportBlobStoreTests.A_path_is_of_an_export_of_the_tenant_of_the_scope_…` |
| 05 §11.4 (*streaming* a Blob `exports/{tenantId}/{exportId}/…`), RF-AUT-003 (el SHA-256 es de lo que queda en el contenedor) | `BlockBlobExportUpload`, `AuthorityExportGenerator.GenerateAsync` | `ExportBlobStoreTests.A_committed_file_is_in_the_container_…`, `An_upload_disposed_before_its_commit_…`, `A_committed_file_is_never_overwritten_…`; `AuthorityExportGeneratorTests.A_read_that_fails_half_way_…` |

## 14. Job de generación en la cola `exports` (parte 29g-3)

| Qué | Dónde | Cómo |
|---|---|---|
| De la solicitud a la cola | `RequestAuthorityExportHandler`, `Reporting.Contracts/IntegrationEvents/ExportEvents.cs`, `ExportRequestedConsumer`, `HangfireExportGenerationJobs` | La solicitud escribe `ExportRequestedV1` (solo el id) en el outbox, en su misma transacción: la exportación llega a la cola si y solo si la solicitud se confirma (05 §9.1). El Worker lo entrega a su consumidor, que encola `GenerateExportJob.RunAsync` en `exports` con el `TenantId` como primer argumento (`TenantJobFilter`). Una entrega repetida encola otro job: si la exportación sigue en `Running` la retoma y la genera de nuevo (la generación anterior borra sus archivos, ver "Dos generaciones de la misma"); si ya terminó o se canceló, no hace nada. La prueba de la cuota (`StructureEndpointsExportQuotaTests.Past_its_exports_in_progress_…`) fija un `ExportRequestedV1` con su id y su tenant por cada solicitud aceptada y ninguno por un 429. |
| Servidor propio | `AddJornadaJobServer`, `JornadaQueues` | Dos servidores de Hangfire en cada Worker: uno con todas las colas de 05 §9.2 menos `exports`, y otro solo con `exports` y a lo más `ExportWorkerCount` = 2 workers (ADR-019: "≤ 2 trabajos por instancia de Worker"). Una exportación larga no le quita workers al recálculo ni a los avisos, y nunca corren más de dos por instancia. |
| Tomar | `StartExportGenerationCommand` | `Queued` o `Running` → `Running` con el instante en que se toma (`ExportJobs`, 29b). La versión de fila que deja es la de esta generación. Una exportación terminada, cancelada, fallida o vencida no se genera: el job termina sin hacer nada. |
| Generar | `GenerateExportJob.ProduceAsync` | La versión de la plantilla con la que se pidió (`IAuthorityExportTemplates.FindAsync`; una definición que ya no cabe en el vocabulario es `AuthorityExportTemplateUnfitException`, no el `InvalidOperationException` con el que EF Core envuelve una falla transitoria de SQL, que se reintenta), el plan de sus filtros (`AuthorityExportPlan`) y, dentro de una lectura `SNAPSHOT` (§13), el generador de §12 escribiendo cada archivo en el almacén (§13). El instante del corte es el de la apertura de la lectura. |
| Completar | `CompleteExportGenerationCommand` | En una transacción: una fila de `rep.ExportFile` por archivo con su ruta, tipo, SHA-256 y tamaño; `Completed`, `CompletedAtUtc`, `ExpiresAtUtc` = escrito + 7 días (05 §11.4), `RowCount` (las filas de todos los archivos), `CutoffJson` y `ExportCompletedV1` (`Completed`) en el outbox. Solo si la versión de fila es todavía la que tomó. |
| Corte | `ExportCutoffs.Json` | `{"basis":"ChainHeadSeq","takenAt":"…Z","chains":[{"employeeId","seq","entryHash"}]}`: la cabeza de la cadena de cada trabajador de la exportación que tiene una, ordenadas por trabajador, con el hash en base64url y el instante al milisegundo (lo que guarda `datetime2(3)`). El manifiesto de BLK-F1-030 declara estos cortes (04 REP-028). |
| Fallar | `FailExportGenerationCommand`, `ExportGenerationErrors` | Una exportación que no puede generarse (`ExportGenerationException`: la versión de la plantilla o la razón social ya no están, los filtros no se leen, un formato o un tipo de exportación que aún no se escribe) falla al momento con su código y `ExportCompletedV1` (`Failed`). Cualquier otra falla (SQL, el almacén) la reintenta Hangfire 3 veces (a 1, 5 y 15 minutos) y el último intento falla la exportación con `ExportGenerationFailed`. En los dos casos el job borra los archivos que el intento confirmó; lo que no pudo borrar lo quita la política de ciclo de vida del contenedor (29i). |
| Worker que se detiene | `GenerateExportJob.GenerateAsync` | La cancelación deja la exportación en `Running`: Hangfire repite el job después del reinicio, que la retoma y la genera de nuevo desde un corte nuevo. |
| Completar sin respuesta | `GenerateExportJob.HoldsFilesAsync` | Si el envío de la finalización falla (la conexión se corta después del *commit*, el worker se detiene durante él), el job lee en un scope nuevo, con su propio tiempo límite, si las filas de `ExportFile` de la exportación nombran sus archivos. Si los nombran, la exportación quedó completa y el job termina sin borrar nada; si no, los borra y sigue el camino del reintento; si no puede leerlo, los deja para la política de ciclo de vida (29i). |
| Dos generaciones de la misma | `ExportGenerations.IsRunningIn`, `StartExportGenerationHandler` | La segunda la retoma con una versión de fila nueva y la genera de nuevo desde otro corte; la primera lo sabe al completar o fallar (ya no es suya) y borra sus archivos. Nunca quedan dos juegos de filas de `ExportFile`. Tomarla siempre escribe la fila, aunque sea en el mismo milisegundo que la toma anterior: EF Core no envía nada para una fila sin cambios, y sin versión nueva la primera generación la completaría. |
| Bitácora técnica | `GenerateExportJob` (eventos 2901–2908), `ReviewedLogParameters` | Solo el código de la falla y el nombre del tipo de la excepción: ni la exportación, ni sus trabajadores, ni el mensaje de la excepción, que puede llevar el nombre del servidor o de un blob (regla R8). |
| Eventos sin consumidor (ADR-IMP-008) | `ReportingModule` | `ExportCompletedV1` no tiene consumidor todavía (07 §5.2 se lo da a Notifications): `AddReportingModule` lo declara con `AddIntegrationEventWithoutConsumer` y el Worker marca sus mensajes procesados en lugar de reintentarlos hasta que sean veneno. `ExportRequestedV1` lo consume `ExportRequestedConsumer` cuando hay almacén; sin almacén (Development, las pruebas) se declara sin consumidor. `WorkerIntegrationEventsTests` falla sin las dos declaraciones. |
| 2 MAJOR y 2 MINOR de [#307](https://github.com/Eduard0corona/ChecadorDigital/pull/307) | `GenerateExportJob`, `AuthorityExportTemplateUnfitException`, `SqlAuthorityExportTemplates` | Una falla transitoria de SQL al leer la plantilla ya no falla la exportación como `ExportTemplateNotFound`: solo la definición que ya no cabe, con su propio tipo. Una finalización que confirmó pero perdió su respuesta ya no borra los archivos de una exportación completa. La nota y el consumidor dicen que una entrega repetida retoma la exportación en `Running`, y la prueba de la cuota fija el evento de cada solicitud aceptada. |
| 2 MINOR de [#306](https://github.com/Eduard0corona/ChecadorDigital/pull/306) | `OutboxBuffer`, `UnitOfWorkConnection`, `SqlSnapshotReader`, `ExportSources` (pruebas) | Un evento de integración agregado dentro de una lectura `SNAPSHOT` se rechaza: el *rollback* deshace las filas, pero el evento quedaría en el búfer y lo publicaría el siguiente comando del scope (05 §9.1). Al terminar, la lectura olvida lo que los contextos del scope rastrean, así que un comando posterior no guarda nada de ella. El job de esta parte lee en un scope propio, así que hoy no le pasa; las pruebas `OutboxTests.An_event_added_inside_a_snapshot_read_…` y `SnapshotReaderTests.What_a_read_writes_is_never_kept_…` lo fijan. El doble de la subida del generador rechaza bytes después de confirmar, como la subida real: confirmar antes de escribir el archivo hace fallar las pruebas del generador. |

Las pruebas de integración son `ExportGenerationTests`, con SQL Server, Azurite y los dobles de las fuentes de 29f. Cubren:

- Cada archivo está en el contenedor, bajo el prefijo de su tenant y su exportación, con el SHA-256, el tamaño y el tipo que dice su fila.
- La exportación queda completa con su corte, sus filas, su vencimiento y `ExportCompletedV1`.
- Beto, dado de baja en el periodo, está en ella (RF-AUT-001 CA1).
- Cada jornada tiene su inicio y su fin con desplazamiento, en la zona de referencia y en la de captura (RF-AUT-002 CA1).
- Las coordenadas exactas llegan al contenedor solo si la solicitud las incluyó (RF-AUT-002 CA2).
- Un job repetido no escribe nada.
- Una exportación sin plantilla falla al momento.
- Una fuente que falla después de confirmar un archivo lo borra, deja la exportación en `Running` para el reintento y, en el último intento, la falla.
- Una generación que otra retomó borra sus archivos.
- Una finalización que confirmó pero perdió su respuesta conserva sus archivos y la exportación queda completa; una que no confirmó los borra y se reintenta.
- Una falla transitoria al leer la plantilla se reintenta; una definición que ya no cabe falla la exportación al momento.
- Una exportación cancelada no se genera.
- Una solicitud llega a la cola `exports` con sus reintentos, y el servidor propio, de dos workers aunque se configuren cinco, la genera dentro de su tenant.

Las pruebas unitarias son `ExportGenerationsTests`: la forma del corte y su lectura, la versión de fila y el instante al milisegundo.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un evento nuevo, `ExportRequestedV1`, que 07 §5.2 no tiene.** La API no tiene cliente de Hangfire (solo el Worker tiene su almacenamiento y su servidor), y la exportación debe llegar a la cola si y solo si su solicitud se confirma. Por eso la solicitud escribe el evento en su transacción y el Worker encola la generación al entregarlo. Lleva solo el id.
- `SUPUESTO:` **El límite de ADR-019 se cumple con un servidor de Hangfire propio para `exports` en cada Worker**, con `WorkerCount` = mín(el configurado, 2), y no con un Worker aparte ni con un filtro de concurrencia. Las demás colas comparten el servidor de siempre.
- `SUPUESTO:` **Reintentos propios del job: 3, a 1, 5 y 15 minutos**, en lugar del filtro global. El último intento no lanza: falla la exportación con `ExportGenerationFailed` y el job termina; si ni eso pudo escribir (la base no responde), el job queda fallido en Hangfire, a la vista, y la exportación en `Running` hasta que alguien lo atienda. Una exportación que no puede generarse no se reintenta: generarla otra vez falla igual.
- `SUPUESTO:` **El vencimiento se cuenta desde que se escriben los archivos** (05 §11.4: "el archivo se conserva 7 días"), no desde la solicitud: al completar, `ExpiresAtUtc` pasa a escrito + 7 días.
- `SUPUESTO:` **Un worker que se detiene no falla la exportación**: queda en `Running` y Hangfire la retoma con un corte nuevo. No hay barrido de exportaciones `Running` abandonadas: el almacenamiento SQL de Hangfire devuelve a la cola el job de un servidor que murió.
- `SUPUESTO:` **No hay barrido que falle una exportación que se quedó en `Running`** porque ni su falla pudo escribirse: es el caso de una base que no responde en el último intento, y el job fallido de Hangfire lo deja a la vista. Mientras tanto cuenta en el límite de exportaciones en curso del tenant (§8).
- `SUPUESTO:` **Sin almacén de exportaciones, el Worker marca procesadas las solicitudes** (`ExportRequestedV1` declarado sin consumidor, ADR-IMP-008) y la exportación se queda en `Queued`: nada puede generarla y, si el evento no se declara, se reintentaría hasta ser veneno. Solo pasa en Development y en las pruebas: fuera de ellas `Exports:ContainerUri` viene de Bicep. Si después se configura el almacén, esas exportaciones no se generan solas.
- `SUPUESTO:` **Un job no distingue una exportación que dejó un worker detenido de una que otro job sigue generando**: una entrega repetida de `ExportRequestedV1` durante una generación la retoma y cuesta una generación completa (la primera borra lo que escribió). Nunca quedan dos juegos de archivos; distinguirlas pediría un arrendamiento con vencimiento o el id del job de Hangfire en la fila.
- `SUPUESTO:` **Una finalización cuyo resultado no se puede leer deja sus archivos** en el contenedor en lugar de borrarlos: borrar los de una exportación completa dejaría filas y un SHA-256 que no nombran nada, y un archivo sin fila lo quita la política de ciclo de vida a los 7 días (29i).
- `SUPUESTO:` **El corte lleva solo a los trabajadores que tienen cadena**: un trabajador sin marcajes encadenados no aparece en `chains`, y una exportación sin ninguno tiene `chains` vacío.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-001 CA1 (todos los adscritos del periodo, también los dados de baja), de punta a punta | `GenerateExportJob`, `AuthorityExportGenerator` | `ExportGenerationTests.RF_AUT_001_CA1_and_RF_AUT_002_CA1_each_file_is_in_the_container_…` |
| RF-AUT-002 CA1 (inicio y fin en ISO 8601 con desplazamiento, hora local y de referencia), de punta a punta | `GenerateExportJob`, `WorkdayExportRow` | `ExportGenerationTests.RF_AUT_001_CA1_and_RF_AUT_002_CA1_…` |
| RF-AUT-002 CA2, PRV-035 (lo minimizado solo con su justificación), de punta a punta | `AuthorityExportPlan`, `AuthorityExportGenerator.PunchRowsAsync` | `ExportGenerationTests.RF_AUT_002_CA2_the_exact_coordinates_reach_the_container_only_…` |
| 05 §11.4, RF-AUT-003 (el SHA-256 de cada archivo es de lo que quedó en el contenedor), 06 ENT-ExportFile | `CompleteExportGenerationHandler` | `ExportGenerationTests.RF_AUT_001_CA1_and_RF_AUT_002_CA1_…` |
| 05 §11.4, 04 REP-028 (corte en el `seq` de cada cadena al iniciar) | `ExportCutoffs`, `GenerateExportJob.ProduceAsync` | `ExportGenerationsTests.The_cut_…`; `ExportGenerationTests.RF_AUT_001_CA1_and_RF_AUT_002_CA1_…` |
| 07 §5.2 `ExportCompletedV1`, 05 §9.1 (outbox) | `ExportGenerations.Ended`, `CompleteExportGenerationHandler`, `FailExportGenerationHandler` | `ExportGenerationTests.RF_AUT_001_CA1_…`, `An_export_that_cannot_be_generated_fails_at_once_…`, `A_failure_of_a_source_…` |
| 05 §9.2 (cola `exports`), ADR-019 (≤ 2 trabajos por instancia de Worker), TST-051 (el job corre dentro de su tenant) | `AddJornadaJobServer`, `HangfireExportGenerationJobs`, `ExportRequestedConsumer` | `ExportGenerationTests.A_request_reaches_the_queue_exports_whose_own_server_of_at_most_two_workers_…` |
| 06 ENT-ExportJob (estados y `ErrorCode`), 29b `ExportJobs` | `StartExportGenerationHandler`, `FailExportGenerationHandler` | `ExportGenerationTests.A_cancelled_export_is_not_generated`, `A_generation_whose_export_another_took_back_…`, `A_failure_of_a_source_…` |

## 15. Enlaces de descarga (parte 29i-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `ExportEndpoints`, `IssueDownloadLinkHandler` | `POST /exports/{exportId}/files/{fileId}/download-links` (07: "Solicitante, ADM (reauth para autoridad)"), con la política `TenantMember` y `Cache-Control: no-store`. `fileId` es el nombre del archivo dentro de la exportación (§7). Sin `Idempotency-Key` (07: "—"): pedirlo otra vez emite otro enlace. |
| Llave | `ExportDownloadOptions`, `ExportDownloadOptionsValidator`, `ExportDownloadOptionsSetup`, `ReportingModule.AddReportingDownloads` | `Exports:DownloadLinkKey`, base64 de 32 bytes o más, desde Key Vault (SEC-054). Se valida al arrancar: fuera de Development y de las pruebas, sin ella o corta el host no arranca, y el mensaje nombra la clave pero nunca su valor. En Development y en las pruebas cada arranque toma una llave efímera al azar. Solo la registra `Jornada.Api`, el único que emite y abre enlaces. Se decodifica en cada uso y se borra de la memoria al terminar. |
| Orden de las respuestas | `IssueDownloadLinkHandler` | 1) Una exportación que quien pide no ve (`ExportJobs.CanSee`: su solicitante o un `TenantAdmin`) es el 404 de una que no existe. 2) Su estado (`ExportJobs.LinkRefusal`, 29b): 409 `ExportFileExpired` si sus archivos ya vencieron, 409 `InvalidStateTransition` mientras no tiene archivos. 3) El archivo: 404 si no es de esa exportación. 4) Para una exportación a la autoridad, la autenticación reciente: 401 `ReauthenticationRequired` con el desafío `WWW-Authenticate` de `RecentAuthenticationWindow` (10 minutos). Nadie vuelve a autenticarse por un enlace que no se puede emitir. |
| Enlace | `DownloadLinkTokens.Issue` (29b), `IssueDownloadLinkHandler.Url` | 200 `{downloadUrl, expiresAt}`. El enlace dura 24 h a lo más y nunca más que el archivo, al milisegundo. `downloadUrl` es relativo al origen de la API (`/api/v1/exports/{exportId}/files/{fileId}/content?token=…`), con el nombre y el token escapados; el token (base64url, 55 caracteres) está ligado al tenant, a la persona, a la exportación y al archivo. No se guarda. |
| Bitácora | `IAuditTrail`, acción `ExportDownloadLinkIssued` | Cada emisión, en la misma transacción, con quién (sin rol, como `ExportCancelled`), la exportación y en `scope` el archivo y hasta cuándo abre el enlace. El token nunca: es una credencial. |
| Contrato | `DownloadLinkContract` | RF-AUT-005; SEC-029 (ningún archivo se sirve por URL pública: el enlace pide además la sesión, 29i-2) y SEC-054 (enlace ≤ 24 h, llave en Key Vault). |

Las pruebas de integración son `StructureEndpointsExportDownloadLinksTests.RF_AUT_005_whoever_sees_a_completed_export_gets_a_link_of_24_hours_at_most_…`, con la API y un reloj que se mueve. Cubren:

- Una exportación en cola responde 409 `InvalidStateTransition`.
- Otra persona de RH, un archivo que no existe y una exportación que no existe responden 404.
- Quien la pidió obtiene un enlace con `no-store`, relativo al origen, con un token de 55 caracteres base64url y que vence a las 24 h; un `TenantAdmin` también obtiene el suyo.
- Con un archivo que vence en una hora, el enlace vence con él.
- Una sesión autenticada hace más de 10 minutos responde 401 `ReauthenticationRequired` con el desafío.
- Un archivo vencido, o una exportación `Expired`, responden 409 `ExportFileExpired`.
- La bitácora tiene una entrada por emisión, con quién la pidió (sin rol: el solicitante o el administrador), el archivo y su vencimiento, y nunca el token.
- RH de otro tenant responde 404.

Las pruebas unitarias son `ExportDownloadOptionsTests`: la llave efímera en Development y en las pruebas, el arranque que falla fuera de ellos sin la llave o con una inválida o corta (sin repetirla), la llave configurada que se borra después de cada uso y el enlace relativo y escapado. `ProductionHostTests.SEC_054_without_a_key_of_the_download_links_the_Production_host_refuses_to_start` prueba el host real.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La reautenticación se pide solo para los enlaces de una exportación a la autoridad, y la decide el handler**: la ruta no dice el tipo de la exportación. Los demás tipos (29j en adelante) emiten sus enlaces solo con la sesión.
- `SUPUESTO:` **Cada emisión va a la bitácora como `ExportDownloadLinkIssued`**, con el archivo y el vencimiento del enlace, nunca el token (TST-086: "cada emisión y descarga quedan en bitácora"). La descarga es `ExportDownloaded`, en 29i-2.
- `SUPUESTO:` **La entrada `ExportDownloadLinkIssued` no lleva rol (`ActorRole` vacío, que 06 admite)**, igual que `ExportCancelled` (§7): el rol de la bitácora es el del permiso con que se concedió la operación, y el enlace no lo concede un permiso de la matriz sino ser quien pidió la exportación o el administrador del tenant (07: "Solicitante, ADM"). La entrada dice quién lo pidió (`ActorUserId`); comparado con `RequestedByUserId` de la exportación, dice si fue el solicitante o el administrador.
- `SUPUESTO:` **`downloadUrl` es relativo al origen de la API**: la web lo abre en su mismo origen (BFF) y la app lo antepone a su URL base; así la API no necesita saber su nombre público.
- `SUPUESTO:` **La llave vive solo en `Jornada.Api`**, que emite y abre los enlaces; el Worker y `Jornada.Identity` no la tienen. En Development y en las pruebas es efímera: un enlace emitido antes de reiniciar la API ya no abre.
- `SUPUESTO:` **La respuesta es 200, no 201**: el enlace no es un recurso que se pueda consultar después, y lleva `Cache-Control: no-store` porque lleva una credencial.
- `SUPUESTO:` **Un archivo que no es de la exportación responde con el 404 propio de la exportación**, después de revisar su estado: una exportación en cola o vencida responde con su 409 aunque el archivo no exista.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-005 (descargar una exportación con su enlace; cada emisión en la bitácora), 07 `POST …/download-links` | `IssueDownloadLinkHandler`, `ExportEndpoints` | `StructureEndpointsExportDownloadLinksTests.RF_AUT_005_whoever_sees_a_completed_export_gets_a_link_…` |
| D39, SEC-054, TST-086 (parcial: el enlace ≤ 24 h y nunca más que el archivo; la descarga con sesión y token es de 29i-2) | `DownloadLinkTokens`, `IssueDownloadLinkHandler` | `StructureEndpointsExportDownloadLinksTests.RF_AUT_005_…`, `ExportDownloadOptionsTests.RF_AUT_005_the_link_is_relative_to_the_origin_…` |
| SEC-054 (la llave en Key Vault; falla cerrado sin ella) | `ExportDownloadOptionsValidator`, `ExportDownloadOptionsSetup` | `ExportDownloadOptionsTests.SEC_054_…`, `ProductionHostTests.SEC_054_without_a_key_of_the_download_links_…` |
| 07 §1.3 (`ReauthenticationRequired` para la autoridad), 08 (autenticación reciente) | `IssueDownloadLinkHandler`, `RecentAuthenticationWindow` | `StructureEndpointsExportDownloadLinksTests.RF_AUT_005_…` |

## 16. Descarga del archivo (parte 29i-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `ExportEndpoints`, `DownloadExportFileHandler` | `GET /exports/{exportId}/files/{fileId}/content?token=` (07), con la política `TenantMember` y `Cache-Control: no-store`. Pide la sesión **y** el token (D39). Es un GET, así que la cookie del BFF basta: `X-CSRF` solo se pide a los métodos que cambian algo, y la web abre el enlace tal cual. |
| Orden de las respuestas | `DownloadExportFileHandler` | El mismo de 29i-1 (§15): 1) una exportación que quien pide no ve responde 404; 2) su estado responde 409 `ExportFileExpired` o 409 `InvalidStateTransition`; 3) un archivo que no es de la exportación responde 404. Después viene el token: 4) uno que no abre (de otra persona, otro tenant, otra exportación u otro archivo; alterado o ausente) responde 404, y uno vencido responde 410 `DownloadLinkExpired`. 5) La entrada de la bitácora. 6) Al final se abre el blob; si ya no existe, responde 404 y la transacción se revierte, así que esa descarga no queda en la bitácora. |
| Respuesta | `ExportEndpoints.DownloadAsync`, `IExportBlobStore.OpenReadAsync` | El archivo en *stream* desde el contenedor `exports`. La ruta del archivo debe llevar el prefijo del tenant del scope (29g-2). `Content-Type` es el del archivo, y `Content-Disposition` es `attachment` con su nombre. `Content-Length` sale de `SizeBytes`, porque el flujo de Azure no permite buscar. `Repr-Digest: sha-256=:…:` (RFC 9530) lleva el SHA-256 de `rep.ExportFile`, para que quien descarga lo compruebe. El handler libera el flujo cuando termina la petición. |
| Bitácora | `IAuditTrail`, acción `ExportDownloaded` | Cada descarga, en la misma transacción: quién (sin rol, como `ExportDownloadLinkIssued`), la exportación y en `scope` el archivo. El token nunca, porque es una credencial. |
| 410 | `ErrorType.Gone`, `Error.Gone`, `ProblemMapping` | Una categoría nueva del SharedKernel. Responde 410 con el código `DownloadLinkExpired`, el único 410 de 07 §1.3. |
| Contenedor | `ExportDownloadOptions.ContainerUri`, `ExportDownloadOptionsValidator`, `UnconfiguredExportBlobStore` | `Exports:ContainerUri` es obligatorio en `Jornada.Api` fuera de Development y de las pruebas: sin él, el host no arranca (SEC-054, igual que la llave). En Development y en las pruebas puede faltar; entonces el almacén falla cualquier uso con una excepción, porque ahí no se completa ninguna exportación. `AddReportingWorker` registra ese mismo almacén cuando el Worker no tiene contenedor, solo para que resuelvan todos los handlers del módulo (incluida la descarga); la generación sigue sin registrarse. |
| Infraestructura | `infra/main.bicep`, `infra/modules/appservice.bicep` | El contenedor `exports` tiene sus propios roles: Contributor para el Worker, que genera, y Reader para la Api, que solo lee. `readsExports` le da a la Api `Exports__ContainerUri`. |
| Contrato | `DownloadContract` | RF-AUT-005; SEC-029 (ningún archivo se sirve por URL pública) y SEC-054 (enlace ≤ 24 h, contenedor y llave obligatorios). |

Las pruebas de integración son `StructureEndpointsExportDownloadsTests.TST_086_a_link_opens_the_file_only_with_the_session_of_its_person_until_it_expires_and_each_download_is_in_the_log`. Corren con la API, Azurite y un reloj que se mueve, y cubren:

- Sin sesión, responde 401.
- Responden 404: otra persona de RH; un `TenantAdmin` con el enlace de RH; un token alterado; sin token; y otro nombre de archivo.
- Quien pidió la exportación recibe 200 con los bytes, el tipo, el nombre, la longitud, `Repr-Digest` y `no-store`.
- A las 24 h y 1 s, el enlace responde 410 `DownloadLinkExpired`.
- Un enlace nuevo vuelve a abrir el archivo.
- Un blob borrado responde 404.
- La bitácora tiene una entrada `ExportDownloaded` por descarga servida, con quién descargó (sin rol), y nunca el token.
- A los 7 días, el archivo responde 409 `ExportFileExpired`.
- El administrador de otro tenant responde 404. Vería todas las exportaciones de su propio tenant, y la exportación se busca antes de revisar quién la ve y antes del token, así que solo el tenant da el 404. La prueba de los enlaces (§15) usa el mismo caso. Es el MINOR de la revisión de [#308](https://github.com/Eduard0corona/ChecadorDigital/pull/308).

`ExportBlobStoreTests.TST_052_a_committed_file_reads_back_from_its_first_byte_…` prueba la lectura del almacén contra Azurite: el archivo se lee desde el primer byte, uno que falta es `null` y uno de otro tenant se rechaza.

TST-050 cubre `Exports_DownloadFile`. Su fixture siembra una exportación completa con su token (con la llave de la prueba), porque la operación necesita el token además de los ids. `Query` es un campo nuevo de `OperationFixture` para los parámetros de consulta que no son ids. Las pruebas unitarias son:

- `ExportDownloadOptionsTests`: el contenedor obligatorio, el almacén que falla en Development, el almacén del contenedor registrado antes y el del Worker sin contenedor.
- `ProductionHostTests.SEC_054_without_the_container_of_the_exports_the_Production_host_refuses_to_start`.
- `ProblemCatalogTests` y `ErrorTests`, para la categoría nueva.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un token que no abre responde 404**, no 401 ni 403: así no revela si la exportación o el archivo existen para otra persona. Solo el vencido responde 410, porque 07 §1.3 y TST-086 lo piden.
- `SUPUESTO:` **El estado se revisa antes que el token**, como en 29i-1: un archivo vencido responde 409 `ExportFileExpired` aunque su enlace también haya vencido.
- `SUPUESTO:` **La descarga queda en la bitácora cuando empieza el *stream***: la transacción se confirma cuando el blob ya se abrió. Una descarga cortada a la mitad queda registrada igual.
- `SUPUESTO:` **La entrada `ExportDownloaded` no lleva rol (`ActorRole` vacío)**, igual que `ExportDownloadLinkIssued` (§15) y `ExportCancelled` (§7): ningún permiso de la matriz concede la descarga, sino la sesión de quien pidió la exportación o del administrador, con el token. La entrada dice quién descargó (`ActorUserId`).
- `SUPUESTO:` **`Repr-Digest` (RFC 9530) lleva el SHA-256** que ya guarda `rep.ExportFile`. No se usa `Content-MD5`, que es obsoleto.
- `SUPUESTO:` **La Api exige el contenedor fuera de Development y de las pruebas**, igual que la llave: sin él no podría servir ningún archivo, y un 500 en cada descarga sería peor que no arrancar.
- `SUPUESTO:` **Si un despliegue anterior le dio Contributor a la Api sobre `exports`, ese rol se quita a mano**: el despliegue incremental no borra asignaciones ([guía del dueño](../operations/azure-bootstrap.md) §6).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-AUT-005 (descargar con el enlace; cada descarga en la bitácora), 07 `GET …/content?token=` | `DownloadExportFileHandler`, `ExportEndpoints` | `StructureEndpointsExportDownloadsTests.TST_086_a_link_opens_the_file_only_with_the_session_of_its_person_…` |
| D39, TST-086 (sesión **y** token; 410 a las 24 h y 1 s; cada descarga en la bitácora) | `DownloadExportFileHandler`, `DownloadLinkTokens` | `StructureEndpointsExportDownloadsTests.TST_086_…` |
| TST-052 (el archivo se lee del contenedor con el prefijo del tenant) | `BlobExportStore.OpenReadAsync` | `ExportBlobStoreTests.TST_052_…` |
| SEC-029, SEC-054 (sin URL pública; contenedor y llave obligatorios) | `ExportDownloadOptionsValidator`, `UnconfiguredExportBlobStore`, Bicep | `ExportDownloadOptionsTests.SEC_054_anywhere_else_a_missing_container_fails_the_start`, `ProductionHostTests.SEC_054_without_the_container_…` |
| 07 §1.3 (`DownloadLinkExpired`, 410) | `ErrorType.Gone`, `ProblemMapping` | `ProblemCatalogTests`, `StructureEndpointsExportDownloadsTests.TST_086_…` |
| TST-050 (autorización de cada operación) | `OperationFixtures` (`Exports_DownloadFile`) | `Tst050Tests` |

## 17. Limpieza de las exportaciones vencidas (parte 29i-3)

| Qué | Dónde | Cómo |
|---|---|---|
| Job | `Reporting/Exports/ExpiredExportsJob.cs` (`ExpiredExportsJob`) | Corre dentro de su tenant (`TenantJobFilter`). Toma las exportaciones `Completed` con `ExpiresAtUtc` vencido (al milisegundo, como lo guarda `datetime2(3)`), de la más antigua a la más nueva, hasta 1,000 por corrida. De cada una borra sus archivos del contenedor `exports` (`IExportBlobStore.DeleteAsync`: un blob que ya no existe no es error) y después la vence. Cuenta en `exports.expired` y deja un log con solo conteos (EventId 2907). |
| Transición | `Reporting/Exports/ExportExpiry.cs` (`ExpireExportCommand`, `ExpireExportHandler`) | `Completed` → `Expired` (acción `Expire` de `ExportJobs`), solo si sus archivos ya no están disponibles (`ExportJobs.FilesAvailable` es falso). Cualquier otra cosa, o una concurrencia con otra limpieza, responde 409 `InvalidStateTransition` y no cambia nada. `UpdatedByUserId` queda en `null` porque lo hace el sistema. Las filas de `rep.ExportFile` se quedan. |
| Programación | `ExpiredExportsFanOut`, `ExpiredExportsSchedule` | 05 §9.2 ("Limpiezas", diario, cola `maintenance`, "exportaciones vencidas"). El *fan-out* (`[PlatformJob]`) encola un `ExpiredExportsJob` por cada tenant de `ITenantDirectory.ListOperatingAsync`, con su tenant como argumento. El `IHostedService` del Worker registra el job recurrente `expired-exports` todos los días a las 03:41 de `America/Mexico_City`. Si no puede registrarlo, deja el tipo de la excepción en el log (EventId 2908) y el Worker arranca igual; el siguiente arranque lo registra. |
| Registro | `ReportingModule.AddReportingWorker` | El job, el *fan-out* y la programación se registran solo cuando el Worker tiene el contenedor de las exportaciones, igual que la generación. |
| Ciclo de vida | `infra/modules/storage.bicep` (`deleteAfterRules`), `infra/main.bicep` | La regla `exports-8-days` (`managementPolicyRules` del módulo AVM) borra los *block blobs* bajo `exports/` 8 días después de creados. Es la red de seguridad para lo que la limpieza deja (05 §13.5, SEC-035): un tenant fuera de operación, una corrida que falló o los archivos de una generación que no terminó. |
| Gate | `infra/tests/check_compiled.py exports-lifecycle`, `ci-infra.yml` | Sobre el ARM compilado: una sola lista `deleteAfterRules`, una sola regla para `exports`, sus días son un entero con 7 < días ≤ 8, y llegan a `managementPolicyRules` con su filtro de prefijo y `daysAfterCreationGreaterThan`. |

Las pruebas:

- Integración, `ExportGenerationTests.An_export_keeps_its_files_7_days_and_then_the_daily_cleanup_deletes_them_and_expires_it_keeping_its_rows`, contra SQL y Azurite con un reloj que se mueve:
  - Las exportaciones A (completada ahora) y B (un día después) tienen sus seis blobs.
  - Un milisegundo antes de que venza A, la limpieza no hace nada.
  - Al vencer A, borra sus tres blobs y la vence. Sus filas de `rep.ExportFile` siguen iguales y B no cambia.
  - Correrla otra vez no hace nada.
  - Al día siguiente vence B, aunque uno de sus blobs ya no exista.
- Unitarias, `ExpiredExportsTests`:
  - El *fan-out* encola un job por tenant en operación, en `maintenance`.
  - La programación es diaria a las 03:41 de la Ciudad de México, en `maintenance`.
  - Solo un Worker con el contenedor limpia.
- Infraestructura, `ExportsLifecycleTests` (`infra/tests/test_check_compiled.py`): la regla aceptada y ocho maneras de debilitarla, todas rechazadas.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La política de ciclo de vida borra a los 8 días de creado el blob, nunca antes.** El blob se escribe antes de que la exportación se complete y `ExpiresAtUtc` cuenta 7 días desde que se completa, así que una regla de 7 días desde la creación podría borrar un archivo cuyo enlace sigue vigente.
- `SUPUESTO:` **La limpieza es diaria, no horaria** (05 §9.2). Entre el vencimiento y la corrida (hasta un día) el archivo sigue en el contenedor, pero nadie llega a él: los enlaces y las descargas se niegan por `ExpiresAtUtc` (29i-1 y 29i-2), no por el estado.
- `SUPUESTO:` **Los tenants que `ListOperatingAsync` no lista (suspendidos o en cierre) no se recorren.** Sus archivos los borra el ciclo de vida a los 8 días, y sus exportaciones siguen `Completed` con `ExpiresAtUtc` vencido, así que las lecturas ya no ofrecen sus archivos.
- `SUPUESTO:` **Las filas de `rep.ExportFile` se quedan** (nombre, tamaño y SHA-256) como registro de lo que se entregó. Solo se borra el blob, y su retención sigue la del tenant (BLK-F2-001).
- `SUPUESTO:` **El legal hold (D28) no extiende la vida del archivo.** El archivo es una copia de 7 días (05 §11.4); el legal hold conserva los registros de origen, y con ellos la exportación se genera otra vez con la misma plantilla (RF-AUT-006).
- `SUPUESTO:` **Hasta 1,000 exportaciones por tenant y corrida.** La cuota `exports` (20 por hora y tenant) permite completar a lo más 480 al día, así que nunca se acumulan.
- `SUPUESTO:` **El borrado deja el blob en el *soft delete* de la cuenta** (`softDeleteDays`, 05 §13.5), recuperable solo por operación; el versionado de `exports` sigue deshabilitado, así que no queda otra copia.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 05 §11.4 (el archivo se conserva 7 días), 05 §9.2 ("Limpiezas": exportaciones vencidas, diario, `maintenance`) | `ExpiredExportsJob`, `ExpireExportHandler`, `ExpiredExportsFanOut`, `ExpiredExportsSchedule` | `ExportGenerationTests.An_export_keeps_its_files_7_days_…`, `ExpiredExportsTests` |
| 03 §10 (máquina de estados de `ExportJob`: `Completed` → `Expired`) | `ExportJobs`, `ExpireExportHandler` | `ExportGenerationTests.An_export_keeps_its_files_7_days_…` |
| 05 §13.5, SEC-035 (políticas de *lifecycle*) | `storage.bicep` (`deleteAfterRules`), `main.bicep` (`exports-8-days`) | `check_compiled.py exports-lifecycle`, `ExportsLifecycleTests` |
| SEC-047 (sin datos personales en logs) | `ExpiredExportsJob.LogExpired`, `ExpiredExportsSchedule.LogNotRegistered` | `RealSolutionTests.SEC_047_R8_…` (`ReviewedLogParameters`) |

## 18. Web de la exportación para la autoridad (parte 29j-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Pantalla y ruta | `apps/web/src/pages/authority/AuthorityExportPage.tsx` (`AuthorityExportPage`, `ExportWizard`), `apps/web/src/app/App.tsx` | UX-075 en `/autoridad`, la entrada "Autoridad" del menú, que ya existía con `Export.Authority` sobre otros (`permissionsOverOthers` de `/me/session`) y `RequirePermission`, y que hasta ahora abría la página de "llega con". Cuatro pasos (Alcance, Contenido, Motivo, Resumen) con su indicador (`aria-current="step"` y "completado" para lectores de pantalla). En cada cambio de paso el foco va al encabezado "Paso n de 4: …". Al intentar avanzar, el resumen de errores de 09 §2.5 enlaza cada campo, y el foco va al primero con error. |
| Alcance | `AuthorityExportPage.tsx` (`WorkSitesField`), `WorkerPicker.tsx` | La razón social es obligatoria. Se ofrecen todas, también las inactivas, marcadas "(inactiva)" (`GET /employers`). Los centros son opcionales y son los de esa razón social (`GET /work-sites?employerId=`, casillas en un `fieldset`); cambiar de razón social los vacía. Los trabajadores son opcionales y se buscan por el inicio del nombre o apellido o por el número completo (`GET /employees?search=`, también los dados de baja, con la etiqueta "Baja"). Solo busca quien tiene `Organization.Manage`; sin él, la página dice que entran todos. Las dos fechas llevan `max` = hoy en `America/Mexico_City`, por el reloj del servidor (`serverNow`), y la ayuda lo dice. |
| Contenido | `AuthorityExportPage.tsx` | La plantilla es "La vigente hoy" y el cuerpo la omite (`template: null`), así que la API toma la vigente (RN-242). Dos interruptores (`role="switch"`), apagados por omisión: "Incluir coordenadas exactas" e "Incluir fotos". Con cualquiera encendido aparece la justificación, obligatoria y de hasta 400 caracteres. Con los dos apagados no se manda, aunque se haya escrito. |
| Motivo | `AuthorityExportPage.tsx` (`ReasonStep`) | Los cinco motivos de RF-AUT-005 como radios en un `fieldset` (Inspección, Juicio, Auditoría interna, Solicitud del trabajador, Otro), con los nombres exactos que lee la API (`Inspection`, `Lawsuit`, `InternalAudit`, `EmployeeRequest`, `Other`). La referencia es obligatoria, de hasta 120 caracteres, y se manda sin espacios al inicio ni al final. |
| Reglas y cuerpo | `apps/web/src/pages/authority/authorityExport.ts` (`checkValues`, `draftOf`, `placeErrors`, `exportToday`) | Las reglas de `AuthorityExportRequests` (29b), revisadas en el navegador para decirlas bajo cada campo: razón social, hasta 500 centros y 1,000 trabajadores, las dos fechas en orden y la final hoy a más tardar, la justificación de lo sensible, el motivo y la referencia. La API las revisa otra vez y su respuesta manda. `draftOf` arma el cuerpo de 07: sin centros ni trabajadores van `null` (toda la razón social), los trabajadores solo por su id e `includeSensitive` siempre. |
| Solicitud | `ExportWizard` (`useIdempotencyKey`, `exportsRequestAuthority`) | Un `Idempotency-Key` por cuerpo: reenviar el mismo cuerpo (sin conexión, 429, 409) conserva la llave. Tras el 202 la llave se olvida, y la siguiente exportación lleva otra. La confirmación (`role="status"`, con el foco en su encabezado) muestra el folio (`exportId`), el estado ("En cola") y "Te avisaremos cuando esté lista; puedes cerrar esta ventana.". |
| Respuestas | `ExportWizard` (`onError`, `FailureNotice`) | 400 `ValidationFailed`: cada campo vuelve a su paso (`template*` al de Contenido, `employeeIds` a los trabajadores); el primero lleva el asistente a su paso y el foco a su campo, y las claves desconocidas se listan en el resumen. 422 `ExportReasonRequired` va a Motivo y 422 `SensitiveExportJustificationRequired` a Contenido. Con un aviso `role="alert"` en el resumen: 403 "Fuera de tu alcance" y 404 "No encontramos parte del alcance", los dos con "Revisar el alcance" (el 404 vuelve a leer las listas); 409 "Esta solicitud ya está en camino"; 429 "Llegaste al límite de exportaciones"; sin conexión, "No sabemos si la solicitud llegó". Cualquier otra respuesta muestra `ErrorState` con su código de soporte. Ningún `detail` de la API llega a la persona. |
| Reautenticación | `AuthorityExportPage`, `pages/network/ReauthNotice.tsx` | Como las demás escrituras de 07 §2.2. Sin una autenticación reciente (`reauthValidUntil` contra `serverNow`), la página pide confirmar la identidad antes del asistente, y el inicio de sesión vuelve a `/autoridad` (`reauthenticateUrl`). Un 401 `ReauthenticationRequired` lo pide de nuevo y dice que no se pidió nada. |
| Textos | `packages/i18n/src/es-MX.ts` (`page.authority`) | Todo el texto visible, en es-MX, con los nombres de los estados de `ExportJob` que usará UX-113. |
| E2E | `tests/e2e/specs/web-admin.spec.ts` (paso 11) | Después del segundo inicio de sesión, el administrador recorre los cuatro pasos con axe y su captura (`admin-autoridad-*`), con la razón social, el centro y el trabajador de la corrida, del primero del mes a hoy. Pide la exportación con el formato propio de la semilla (`JORNADA-PROPIA` v1) y ve la confirmación con el folio. El tiempo de la prueba sube de 360 s a 420 s. |
| MINOR de [#310](https://github.com/Eduard0corona/ChecadorDigital/pull/310) | `ExportGenerationTests` (integración) | La limpieza diaria de un tenant no vence ni borra las exportaciones vencidas de otro. Una exportación de B, completa y vencida, con sus archivos en el mismo contenedor, sigue `Completed`, con sus filas y sus blobs, después de la limpieza de A; solo la limpieza de B, dentro de B, la vence (SEC-002, TST-051). Si la consulta perdiera el filtro de tenant, la prueba fallaría. |

Las pruebas:

- Unitarias de las reglas, `apps/web/src/pages/authority/authorityExport.test.ts` (11):
  - Las reglas de la solicitud, una por una: los cinco motivos por su nombre exacto, la referencia en blanco o de 121 caracteres, la justificación solo con algo sensible, el orden de las fechas, la final hoy a más tardar, y los 500 centros y 1,000 trabajadores.
  - El cuerpo exacto, con y sin centros, trabajadores y datos sensibles.
  - Los errores de la API puestos en su paso, el más temprano primero.
  - Hoy es el día en la Ciudad de México: a las 05:30 UTC del 10 de diciembre todavía es 9.
- De la página, `apps/web/src/pages/authority/AuthorityExport.test.tsx` (22), con la app completa contra un `fetch` falso:
  - La entrada del menú, y "Sin acceso" para un rol sin el permiso (Nómina).
  - El camino feliz: el cuerpo exacto, el `Idempotency-Key` con forma de UUID y la confirmación con el foco; ni nombres ni la referencia en la dirección de la página o de la solicitud.
  - Toda la razón social sin centros ni trabajadores, y quien no lee trabajadores sin la búsqueda.
  - El foco en el encabezado de cada paso, y lo elegido se conserva al volver.
  - Los campos obligatorios del alcance, y RF-AUT-005 CA1: ni motivo ni referencia en blanco dejan avanzar.
  - RF-AUT-002 CA2: con coordenadas, la justificación es obligatoria y se manda; con los dos interruptores apagados no se manda.
  - El fin del periodo con un reloj falso (`vi.useFakeTimers({ toFake: ['Date'] })`).
  - La misma llave tras un error de red y tras un 429, y otra llave para la siguiente exportación.
  - Un 400 en `to` vuelve al paso 1 con el foco en el campo; uno en `reference`, al paso 3; uno en `template`, al paso 2.
  - Los avisos de 403, 404, 409 y 429 (este último sin el `detail` en inglés de la API).
  - La reautenticación antes del asistente (`/api/v1/bff/login?returnUrl=%2Fautoridad&reauthenticate=true`) y después de un 401.
- E2E: el paso 11 de `web-admin.spec.ts` corre en el job `e2e` de CI, contra los hosts reales.
- De integración, `ExportGenerationTests.The_daily_cleanup_of_a_tenant_neither_expires_nor_deletes_the_expired_exports_of_another_tenant` (MINOR de [#310](https://github.com/Eduard0corona/ChecadorDigital/pull/310)): exportaciones vencidas de A y de B en el mismo contenedor; la limpieza de A vence y borra solo la suya.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Solo se ofrece la plantilla vigente.** 07 no tiene un endpoint del tenant que liste las plantillas (`/platform/authority-export-templates` es de la plataforma), así que el asistente omite `template` y la API toma la vigente hoy (RN-242). Elegir una versión anterior para regenerar (RF-AUT-006, UX-075: "con opción de una anterior") espera ese endpoint.
- `SUPUESTO:` **El resumen no muestra conteos.** UX-075 muestra "1,240 trabajadores · ~27,000 jornadas"; 07 no tiene un endpoint que los calcule antes de pedir la exportación, así que el resumen muestra el alcance elegido.
- `SUPUESTO:` **La reautenticación se pide antes del asistente, y lo escrito no se guarda en el navegador.** Ni la referencia ni la justificación se guardan para sobrevivir al inicio de sesión. Si la autenticación vence mientras se llena el asistente (401), lo escrito se pierde y se vuelve a llenar.
- `SUPUESTO:` **El Auditor ve la entrada "Autoridad".** `/me/session` lista `Export.Authority` entre sus permisos sobre otros (la concesión explícita de la matriz), y la API le responde 404 mientras esa concesión no tenga dónde guardarse (falla cerrado). La web no repite la regla de los roles.
- `SUPUESTO:` **Solo se listan los centros donde la razón social opera hoy** (`GET /work-sites?employerId=`). Un centro donde operó solo en el pasado no se elige uno por uno; sin elegir ninguno, la exportación cubre todos los de la razón social en el periodo.
- `SUPUESTO:` **Las razones sociales inactivas se ofrecen, marcadas "(inactiva)"**, porque su registro se sigue debiendo a la autoridad y la API las acepta.
- `SUPUESTO:` **No hay un interruptor "incluir dados de baja".** La API siempre los incluye (RF-AUT-001 CA1), y la búsqueda los encuentra con la etiqueta "Baja".
- `SUPUESTO:` **`/autoridad` abre directo en UX-075.** El enlace al centro de descargas (UX-113) llega con 29j-2 y la bitácora (UX-076) con 29k.
- `SUPUESTO:` **El aviso del 429 no dice números.** Los límites (20 por hora y 3 en curso, §8) se configuran, así que el texto dice "muchas en la última hora o varias en curso".
- `SUPUESTO:` **La búsqueda de trabajadores es la de 07** (`GET /employees?search=`: el inicio de un nombre o apellido, o el número completo; nunca CURP, RFC ni NSS), la misma que ya usa la web. Lo escrito viaja en la consulta de la API, como en el resto de la web, nunca en la dirección de la página, y el cuerpo de la exportación lleva solo ids.
- `SUPUESTO:` **Solo busca trabajadores quien tiene `Organization.Manage`** (07: `GET /employees`). Quien exporta sin él (el Auditor con concesión) no los elige, y la exportación los toma a todos.
- `SUPUESTO:` **El folio que muestra la confirmación es el `exportId`**: el 202 de 07 no trae otro.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-075 (asistente de 4 pasos), 09 §5.4, F-19, RF-AUT-001 (razón social, centros, trabajadores con los dados de baja, periodo) | `AuthorityExportPage`, `WorkerPicker`, `draftOf` | `AuthorityExport.test.tsx` (`RF_AUT_001_asks_for_the_export_…`, `asks for the whole employer …`), `authorityExport.test.ts`, `web-admin.spec.ts` (paso 11) |
| RF-AUT-002 CA2, PRV-035 (lo sensible apagado por omisión, con justificación) | `checkValues`, `draftOf`, paso Contenido | `AuthorityExport.test.tsx` (`RF_AUT_002_CA2_asks_why_…`, `sends no justification …`), `authorityExport.test.ts` |
| RF-AUT-005 CA1 (sin motivo no se genera; motivo y referencia) | `checkValues`, `ReasonStep` | `AuthorityExport.test.tsx` (`RF_AUT_005_CA1_never_asks_…`), `authorityExport.test.ts` |
| RN-242, RF-AUT-006 (la plantilla vigente) | `draftOf` (`template: null`), `placeErrors` (`template*`) | `authorityExport.test.ts`, `AuthorityExport.test.tsx` (`shows on the step of the content …`) |
| 07 §1.4 (`Idempotency-Key`), API-Exports (202, 400, 403, 404, 409, 422, 429) | `ExportWizard` (`useIdempotencyKey`, `onError`) | `AuthorityExport.test.tsx` (`the answers of the API`) |
| 05 §8.3, 07 "reauth" | `AuthorityExportPage`, `ReauthNotice` | `AuthorityExport.test.tsx` (`the recent authentication …`) |
| 09 §3.5 (menú por permiso) | `menu.ts` (`/autoridad`), `App.tsx` | `AuthorityExport.test.tsx` (`the menu of the tenant`) |
| 09 §8.2, TST-111 (foco, etiquetas, `fieldset`/`legend`, errores anunciados, axe) | `ExportWizard`, `WorkSitesField`, `ReasonStep`, `WorkerPicker` | `AuthorityExport.test.tsx` (`moves the focus …`), `web-admin.spec.ts` (paso 11, `expectAccessible`) |
| SEC-047 (sin datos personales en logs, adonde llegan las direcciones) | `ExportWizard` (nada en la ruta), `draftOf` (solo ids) | `AuthorityExport.test.tsx` (`RF_AUT_001_asks_for_the_export_…`), `web-admin.spec.ts` (paso 11) |
| SEC-002, TST-051 (la limpieza de un tenant no toca las exportaciones de otro; MINOR de [#310](https://github.com/Eduard0corona/ChecadorDigital/pull/310)) | `ExpiredExportsJob` (29i-3) | `ExportGenerationTests.The_daily_cleanup_of_a_tenant_neither_expires_nor_deletes_the_expired_exports_of_another_tenant` |

## 19. Centro de descargas (parte 29j-2)

| Qué | Dónde | Cómo |
|---|---|---|
| Pantallas y rutas | `apps/web/src/pages/downloads/DownloadsPage.tsx`, `ExportDetailPage.tsx`, `apps/web/src/app/App.tsx` | UX-113 en `/reportes/descargas` (la lista) y `/reportes/descargas/{exportId}` (una exportación). En la dirección solo va el id (`exportPath`), nunca un nombre ni la referencia. |
| Menú | `apps/web/src/app/menu.ts` (`member`, `isTenantWebPerson`), `session.tsx` (`useTenantWebPerson`), `pages/pages.tsx` (`RequireTenantWebPerson`) | La entrada "Descargas", después de "Reportes" (09 §3.5). No depende de un permiso de la matriz: `GET /exports` es de "Solicitante, ADM" y la API le responde a cada quien con lo suyo. La ve toda persona de un tenant en la web (`[W]`). No la ven quien solo es trabajador (su web es el portal `[WT]`, 09 §3.4) ni la plataforma (`Platform.View`; la API la rechaza con 403 en lo del tenant). Abierta por un enlace, la página les muestra "Sin acceso". |
| Lista | `DownloadsPage` (`useExports`, `ExportsTable`, `FiltersBar`), `exports.ts` | `GET /exports` de 50 en 50, de la más reciente a la más antigua, con "Cargar más" sobre el `cursor` de la API. Filtros de tipo y estado con los nombres exactos de la API; otro filtro empieza otra vez en la primera página, porque el cursor es de sus filtros. Cada fila muestra el nombre (el tipo, y el reporte si lo hay), el periodo, quién la pidió ("Tú", su nombre o "Alguien que ya no está en tu organización") y cuándo, el estado (icono y palabra), "Archivo disponible hasta el …" mientras `filesAvailable`, el folio (`exportId`) y el hash del paquete (`manifestSha256`, cuando lo hay), los dos con botón de copiar. Cada fila tiene "Ver detalle" y, si aplica, "Cancelar". Es una tabla simple con `caption`, `th scope` y encabezado de fila, no el `DataTable` virtualizado, porque las filas tienen varias líneas. |
| Estados | `exports.ts` (`statusBadge`, `shownStatus`, `statusLabel`, `kindLabel`), `packages/i18n/src/es-MX.ts` (`exportJob`) | En cola y Generando (pendiente), Lista (válido), Falló (peligro), Cancelada (inválido), Caducada (incompleto). Una exportación `Completed` cuyos archivos ya vencieron (`filesAvailable: false`, antes de que la limpieza diaria de 29i-3 la pase a `Expired`) se muestra como "Caducada". Un estado o un tipo que la web todavía no conoce se muestra como lo nombra la API. Los nombres de los estados pasan de `page.authority.statuses` a `exportJob.status`, compartidos por UX-075 y UX-113, y los de los tipos van en `exportJob.kind`. |
| Detalle | `ExportDetailPage` (`ExportDetail`) | `GET /exports/{exportId}`: tipo y estado, folio, quién la pidió y cuándo, periodo, motivo, referencia, datos sensibles incluidos, cuándo se generó, el corte, hasta cuándo viven los archivos, y el código de verificación, el hash del paquete y la llave de firma cuando los hay. Dice si espera, si falló (con su `errorCode` para soporte), si se canceló o si sus archivos caducaron. Un 404 dice "No encontramos esa exportación". |
| Archivos y descarga | `ExportDetailPage` (`ExportFiles`, `FileRow`, `FileMessage`), `apps/web/src/app/browser.ts` (`download`) | Cada archivo con su nombre, su tamaño (en unidades de 1,024) y su SHA-256 con botón de copiar. "Descargar" pide el enlace (`POST …/files/{fileId}/download-links`, con el `fileId` codificado en la ruta) y el navegador guarda el archivo con un `<a download>` del mismo origen y con la sesión: la página nunca lee el archivo, y el token del enlace no se muestra, no se registra ni se guarda fuera de la memoria de la página. El mismo enlace sirve mientras vive. Cuando caduca, la fila dice "El enlace caducó" y ofrece "Generar enlace nuevo", que pide otro. Un 409 `ExportFileExpired` dice "El archivo ya no está disponible (se conserva 7 días)", quita el botón y vuelve a leer la exportación. Un 409 `InvalidStateTransition` dice que todavía no hay archivos, y un 404, que no está el archivo. Sin conexión lo dice, y cualquier otra respuesta muestra `ErrorState` con su código de soporte. Sin `filesAvailable` no hay botón: "Ya no se puede descargar". |
| Reautenticación | `ExportFiles`, `pages/network/ReauthNotice.tsx` | El enlace de una exportación para la autoridad pide una autenticación de los últimos 10 minutos, y solo la API lo decide (§15). Su 401 `ReauthenticationRequired` muestra "Confirma tu identidad", dice que no se generó ningún enlace, y el inicio de sesión (`reauthenticate=true`) vuelve a la página de la exportación. |
| Cancelación | `apps/web/src/pages/downloads/CancelExport.tsx` (`CancelExport`, `readExportsAgain`) | Solo para quien la pidió y mientras está en cola (`canCancel`), en la lista y en el detalle. Un panel de confirmación toma el foco en su pregunta. `POST /exports/{exportId}/cancel` lleva un `Idempotency-Key` por exportación (`useIdempotencyKey`), que se conserva al reintentar tras un error de red. El éxito lo anuncia con el folio, toma el foco y vuelve a leer la lista y la exportación. Un 409 dice que ya no estaba en cola, y un 404, que solo quien la pidió puede cancelarla; los dos vuelven a leer. Al cerrar el panel el foco regresa al botón. |
| Actualización | `DownloadsPage` (`useExports`), `ExportDetailPage`, `exports.ts` (`REFRESH_MS`) | "Actualizar" vuelve a leer la lista. Además, mientras alguna exportación de las páginas cargadas (o la del detalle) está en cola o generándose, se vuelve a leer cada 30 s, solo con la pestaña visible (TanStack Query no repite en segundo plano), y la página lo dice. Sin exportaciones en curso no se repite nada. |
| Nombres accesibles | `packages/i18n/src/es-MX.ts` (`page.downloads.list.detailsLabel`, `page.downloads.files.regenerateLabel`) | El nombre de cada enlace y botón de una fila empieza con sus palabras visibles (WCAG 2.5.3): "Ver detalle de la exportación pedida el …", "Cancelar la exportación …", "Generar enlace nuevo para descargar …". El axe del E2E de [#312](https://github.com/Eduard0corona/ChecadorDigital/pull/312) marcó `label-content-name-mismatch` en "Ver detalle", cuyo nombre era "Ver la exportación pedida el …". |
| Copiar | `apps/web/src/pages/downloads/CopyButton.tsx` | Botón con un nombre accesible que dice qué copia y de cuál exportación. Al lado tiene una región `aria-live="polite"` visible con "Copiado" (o "No se pudo copiar…"), que se borra a los 4 s. |
| Enlaces | `apps/web/src/pages/authority/AuthorityExportPage.tsx` | `/autoridad` enlaza el centro de descargas bajo su introducción, y la confirmación de una exportación enlaza su página ("Seguirla en el centro de descargas"). |
| Textos | `packages/i18n/src/es-MX.ts` (`nav.downloads`, `exportJob`, `page.downloads`, `page.authority.downloads*`) | Todo el texto visible, en es-MX. Las fechas y horas, en la hora de la Ciudad de México, y la página lo dice. |
| MINOR de [#311](https://github.com/Eduard0corona/ChecadorDigital/pull/311) | `packages/api-client/src/mutator/problem.ts` (`ApiProblem.retryAfter`), `AuthorityExportPage.tsx` (`applied`), `es-MX.ts` (`page.authority.failure.applied`) | El asistente de UX-075 separa los dos 409 de 07 §1.4. Con `Retry-After`, la misma solicitud sigue en camino ("Esta solicitud ya está en camino"), y reintentar con la misma llave sí llega a la respuesta. Sin `Retry-After`, la solicitud ya se aplicó y su respuesta se perdió: la misma llave responde 409 para siempre. Entonces dice "Tu exportación quizá ya quedó pedida", pide buscarla en el centro de descargas antes de pedirla otra vez, y enlaza `/reportes/descargas`. `ApiProblem` guarda el `Retry-After` de la respuesta (o `null`). |
| E2E | `tests/e2e/specs/web-admin.spec.ts` (paso 12) | Desde la confirmación del paso 11, el administrador abre la página de la exportación (solo su id en la dirección, "En cola", su referencia) y vuelve a la lista, donde ve la fila de la corrida con "Tú", "En cola" y "Cancelar". Las dos pantallas pasan axe y dejan su captura (`admin-descargas-detalle`, `admin-descargas`). No la cancela: sin Worker se queda en cola. No se corrió en local, porque pide los hosts reales. |

Las pruebas:

- Unitarias, `apps/web/src/pages/downloads/exports.test.ts` (5): los estados en palabras ("Caducada" para la completa sin archivos, y un estado desconocido tal cual), la cancelación solo para quien la pidió y en cola (sin importar mayúsculas en los ids), el enlace caducado un minuto antes de su `expiresAt`, los tamaños y la ruta solo con el id.
- De la página, `apps/web/src/pages/downloads/Downloads.test.tsx` (19), con la app completa contra un `fetch` falso:
  - La entrada "Descargas" para una persona de la web sin permisos de exportación, y "Sin acceso" sin la entrada para quien solo es trabajador y para la plataforma.
  - La lista: columnas, nombre y periodo, "Tú", otro nombre y quien ya no está, los seis estados (con `data-status` además de la palabra), "Archivo disponible hasta el 16/12/2026 a las 10:05", el hash del paquete, "Cancelar" solo en la propia en cola, y `limit=50` sin `cursor`.
  - "Actualizar", los dos estados vacíos (con y sin el enlace a `/autoridad`, y el de los filtros, que mandan `status=Completed` y `kind=Authority`), "Cargar más" con el `cursor` de la API, y "Copiado" con el folio en el portapapeles.
  - La descarga desde la lista: el detalle con solo el id en la dirección, el tamaño y el SHA-256, el `POST …/download-links` sin consulta, `browser.download` con el `downloadUrl`, y el mismo enlace sin otro `POST` al segundo clic.
  - El 401 de la reautenticación (`/api/v1/bff/login?returnUrl=%2Freportes%2Fdescargas%2F…&reauthenticate=true`, sin descarga), el 409 `ExportFileExpired`, el enlace caducado con un reloj falso (`vi.useFakeTimers({ toFake: ['Date'] })`) y "Generar enlace nuevo", la exportación caducada sin botones y el 404.
  - La cancelación: solo la propia en cola, el foco en la pregunta y en el aviso, la misma llave con forma de UUID tras un error de red, el 409 con "Cerrar" y otra lectura de la lista, la cancelación desde el detalle, y sin el botón en la exportación de otra persona.
- `apps/web/src/app/App.test.tsx` (menú) y `apps/web/src/pages/authority/AuthorityExport.test.tsx` (los dos enlaces nuevos) cambian sus expectativas.
- MINOR de [#311](https://github.com/Eduard0corona/ChecadorDigital/pull/311): en `AuthorityExport.test.tsx`, el 409 con `Retry-After` dice que sigue en camino y no enlaza descargas. El 409 sin `Retry-After` dice "Tu exportación quizá ya quedó pedida" y enlaza `/reportes/descargas`. Al reintentar, manda la misma `Idempotency-Key` y vuelve a decir lo mismo, sin "Pedimos tu exportación". En `packages/api-client/src/mutator/web.test.ts`, `ApiProblem.from` guarda el `Retry-After` y es `null` sin él.
- E2E: el paso 12 de `web-admin.spec.ts` corre en el job `e2e` de CI, contra los hosts reales.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"Descargas" la ve toda persona de un tenant en la web, también Dirección.** UX-113 es de "Usuarios de la web", y 09 §3.5 dice que Dirección ve "solo Tablero de periodo (UX-110)… sin descargas con datos personales". La web no tiene una regla de roles para separarla: Dirección ve la entrada, y la API solo le lista lo que ella pidió.
- `SUPUESTO:` **Quien solo es trabajador no ve el centro de descargas.** UX-113 es `[W]` y su web es el portal `[WT]` (09 §3.4). Las constancias y el acceso ARCO del trabajador esperan su propia pantalla.
- `SUPUESTO:` **"Generando" no lleva porcentaje.** UX-113 muestra "Generando 45 %", pero 07 no expone el avance de la generación.
- `SUPUESTO:` **Los estados dicen "Lista" y "Caducada"**, como en la confirmación de 29j-1 (la exportación), y no "Listo" y "Caducado" (el archivo) de la ficha de UX-113.
- `SUPUESTO:` **Una exportación completa cuyos archivos vencieron se muestra "Caducada"** desde que `filesAvailable` es falso, aunque la limpieza diaria (29i-3) todavía no la haya pasado a `Expired`.
- `SUPUESTO:` **La lista se actualiza sola cada 30 s solo mientras hay algo en cola o generándose**, y solo con la pestaña visible. Si no, solo con "Actualizar". No hay aviso en vivo (*push* o SSE) en el MVP de la web.
- `SUPUESTO:` **El enlace se da por caducado un minuto antes de su `expiresAt`**, por el reloj del servidor (`serverNow`). La página no puede leer la respuesta de una descarga (`<a download>`), así que no ve un 410 `DownloadLinkExpired`; si aun así llega uno (por un desfase de reloj), el navegador muestra la descarga fallida y la persona genera otro enlace.
- `SUPUESTO:` **El mismo enlace se reutiliza mientras vive**, en lugar de pedir uno por clic: cada emisión queda en la bitácora (§15), y repetir clics no la llena. El enlace vive solo en la memoria de la página.
- `SUPUESTO:` **Tras confirmar la identidad la persona vuelve a pulsar "Descargar".** El inicio de sesión vuelve a la página de la exportación, pero la descarga no se reanuda sola. La página no revisa `reauthValidUntil` antes del clic, porque solo la API sabe si la exportación es de las que la piden.
- `SUPUESTO:` **La cancelación se confirma en un panel en la página, no en un diálogo modal**, como la revocación de roles. El administrador que ve la exportación de otra persona no tiene el botón, porque la API solo deja cancelar a quien la pidió (404).
- `SUPUESTO:` **"Archivo disponible hasta el …" lleva año y hora** ("16/12/2026 a las 10:05"), en la hora de la Ciudad de México, porque el archivo vence en un instante y la sesión no trae zona. La ficha muestra solo "20/11".
- `SUPUESTO:` **El folio es el `exportId`**, como en la confirmación de 29j-1. El hash del paquete (`manifestSha256`), el código de verificación y la llave de firma se muestran cuando la API los trae (BLK-F1-030 y 031). El enlace "Cómo verificar este paquete" (UX-132) llega con su pantalla.
- `SUPUESTO:` **Quien pidió una exportación y ya no está en el tenant se muestra como "Alguien que ya no está en tu organización"** (`displayName: null`, porque la API no encuentra su membresía).
- `SUPUESTO:` **"Pedir una exportación para la autoridad" en el estado vacío** solo aparece para quien tiene `Export.Authority` sobre otros.
- `SUPUESTO:` **El 409 sin `Retry-After` del asistente no busca la exportación por su cuenta**, porque la respuesta perdida no trae el folio. Dice que quizá ya quedó pedida y manda al centro de descargas. Cruzar la solicitud con la lista (por motivo, periodo y hora) daría por suya una exportación que podría no serlo.

Dudas de la API resueltas leyendo el servidor: el `fileId` es el nombre del archivo y va codificado en la ruta; `downloadUrl` es relativo al origen; si un enlace pide reautenticación lo decide el handler, solo para las exportaciones para la autoridad; cancelar responde 404 a quien no la pidió, también al `TenantAdmin`; el `cursor` es de sus filtros; `filesAvailable` lo calcula el servidor con su reloj; el nombre de quien la pidió es `null` si ya no es miembro del tenant; la sesión de la plataforma recibe 403 (`TenantMember`).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-113, 09 §5.6, RF-REP-012 CA1 (lista de archivos asíncronos: nombre, quién y cuándo, estado, "disponible hasta", folio y hash) | `DownloadsPage`, `ExportsTable`, `exports.ts` | `Downloads.test.tsx` (`shows each export …`, `loads the next page …`, `says that there is nothing yet …`), `exports.test.ts`, `web-admin.spec.ts` (paso 12) |
| D39, SEC-054, RF-AUT-005 (enlace de 24 h a lo más, regenerable mientras exista el archivo; archivo de 7 días) | `ExportFiles`, `linkExpired`, `browser.download` | `Downloads.test.tsx` (`opens an export from the list …`, `says that the link expired …`, `says that the file is no longer kept …`, `offers no download …`), `exports.test.ts` |
| RF-AUT-003 (SHA-256 de cada archivo y hash del paquete, para comparar) | `FileRow`, `CopyButton` | `Downloads.test.tsx` (`opens an export from the list …`, `copies the folio …`) |
| 05 §8.3, 07 API-Exports ("reauth para autoridad"), UX-113 ("descargas para la autoridad piden MFA reciente") | `ExportFiles` (401), `ReauthNotice` | `Downloads.test.tsx` (`asks to confirm the identity …`) |
| 07 `POST /exports/{exportId}/cancel`, 07 §1.4 (`Idempotency-Key`) | `CancelExport`, `canCancel` | `Downloads.test.tsx` (`the cancellation …`), `exports.test.ts` |
| 09 §3.5 ("Reportes — … Descargas"), 09 §3.4 | `menu.ts` (`member`, `isTenantWebPerson`), `RequireTenantWebPerson`, `App.tsx` | `Downloads.test.tsx` (`the menu …`), `App.test.tsx` |
| UX-075 ("descarga en UX-113") | `AuthorityExportPage` (enlaces) | `AuthorityExport.test.tsx` (`offers "Autoridad" …`, `RF_AUT_001_asks_for_the_export_…`) |
| 07 §1.4 (`Idempotency-Key`: 409 con `Retry-After` en curso, 409 sin él ya aplicada), MINOR de [#311](https://github.com/Eduard0corona/ChecadorDigital/pull/311) | `ApiProblem.retryAfter`, `AuthorityExportPage` (`applied`) | `AuthorityExport.test.tsx` (`says when the same request is still on its way …`, `sends to the downloads center …`), `web.test.ts` (`keeps the Retry-After …`) |
| 09 §8.2, §2.4, TST-111 (tablas con encabezados, estado con icono y palabra, botones de copiar con nombre, región viva, foco, axe) | `ExportsTable`, `ExportFiles`, `CopyButton`, `CancelExport` | `Downloads.test.tsx`, `web-admin.spec.ts` (paso 12, `expectAccessible`) |
| SEC-047 (sin datos personales en logs, adonde llegan las direcciones) | `exportPath` (solo el id), `browser.download` (el token no se registra) | `Downloads.test.tsx` (`opens an export from the list …`), `exports.test.ts`, `web-admin.spec.ts` (paso 12) |

## 20. Web de la bitácora (parte 29k)

| Qué | Dónde | Cómo |
|---|---|---|
| Pantallas y rutas | `apps/web/src/pages/audit/AuditLogPage.tsx` (`AuditLogLayout`, `AuditActionsPage`), `AuditExportsPage.tsx`, `apps/web/src/app/App.tsx` | UX-076 en `/autoridad/bitacora` (pestaña "Acciones") y `/autoridad/bitacora/exportaciones` (pestaña "Exportaciones"), las dos con `Audit.View` (`RequirePermission`). Las pestañas son enlaces (`NavLink`, con `aria-current="page"`) dentro de un `nav` con nombre, como las secciones de UX-097. Es de solo lectura: nada en la página escribe. |
| Menú y enlace | `apps/web/src/app/menu.ts`, `apps/web/src/pages/authority/AuthorityExportPage.tsx` | La entrada "Bitácora" va después de "Autoridad", con `Audit.View` sobre otros (07 `GET /audit-entries`: RH, `TenantAdmin`, Auditor y el administrador de dispositivos sobre lo suyo). "Autoridad" solo es la actual en su ruta exacta (`hasEntryBelow`). UX-075 enlaza la bitácora ("Ir a la bitácora") solo para quien la lee. |
| Filtros | `AuditLogPage` (`FiltersForm`), `apps/web/src/pages/audit/auditLog.ts` (`AuditFilters`, `checkFilters`, `auditParams`, `startOfDay`) | Acción y tipo de entidad (listas en palabras, ordenadas), id de la entidad, id de la persona, y desde y hasta en días completos de la Ciudad de México. `fromInstant` es el inicio del primer día y `toInstant` el inicio del día siguiente al último, exclusivo, como lo lee la API; el desfase sale de `Intl`, nunca fijo. "Solo accesos a datos sensibles" es la acción `SensitiveDataAccessed` de la API y deshabilita la lista de acciones. Se aplican juntos con "Aplicar filtros"; antes se revisan las reglas del validador de la API (UUID; ASCII sin espacios, de 1 a 64; fin no anterior al inicio), que se dicen bajo cada campo, y el foco va al primero con error. "Quitar filtros" vuelve a la lista sin filtros. Viven en el estado de la página, nunca en la dirección. |
| Lista | `AuditLogPage` (`useAuditEntries`, `Results`, `EntriesTable`, `ActorCell`) | `GET /audit-entries` de 50 en 50, de la más reciente a la más antigua, con "Cargar más" sobre el `cursor`, que es de sus filtros. Columnas: fecha y hora (encabezado de fila), quién (tipo, rol, "Tú" para la persona de la sesión y la marca "Acceso asistido"), acción en palabras, sobre qué (el tipo en palabras y el id) y motivo. Una región viva dice cuántas cargó y si hay más. Es una tabla simple con `caption` y `th scope`, no el `DataTable` virtualizado, porque el detalle tiene cualquier alto. |
| Detalle | `apps/web/src/pages/audit/AuditEntryDetails.tsx` | Fila expandible: el botón lleva `aria-expanded`, `aria-controls` y un nombre que dice de cuál acción es, y el foco se queda en él. Muestra folio, instante UTC, quién (tipo, rol, acceso asistido), id de la persona, id del acceso asistido, la acción y la entidad con sus códigos, el id de la entidad, el motivo, la IP ("Registrada y protegida" o "Sin IP registrada") y el hash de la entrada. Los cambios van campo por campo en una tabla (Campo, Antes, Después) con la etiqueta de cada campo; un objeto (una versión de una zona, una fila de historial) se muestra como la lista de sus miembros, y un campo protegido solo dice si cambió. El alcance va como lista. "Ver JSON" (`aria-expanded`) muestra la entrada como la manda la API. Dos botones acotan la lista a la persona o a la entidad, y el foco pasa a "Resultados". |
| Exportar CSV | `auditLog.ts` (`csvCell`, `toCsv`, `auditCsv`, `exportsCsv`, `csvName`), `AuditLogPage` (`CsvButton`), `apps/web/src/app/browser.ts` (`saveFile`) | El navegador escribe el CSV de las filas cargadas con los filtros aplicados: UTF-8 con BOM, coma, CR LF, las comillas de RFC 4180 y un apóstrofo delante de `=`, `+`, `-`, `@`, tabulador o retorno, como el escritor de 29a. Se llama `bitacora-acciones-AAAA-MM-DD.csv`, con el día de la Ciudad de México por el reloj del servidor, y se guarda con un `<a download>` a un *object URL* que se libera a los 10 s. La página dice qué incluye y, si hay más páginas, que se carguen antes; una región viva dice cuántas filas guardó. |
| Estados | `AuditLogPage` (`Results`, `ListFailure`) | Cargando, vacío (con y sin filtros), 404 ("No hay acciones de esa persona o de esa entidad a tu alcance"), 403 ("Sin acceso"), 400 ("Revisa los filtros", sin el `detail`), sin conexión (con "Reintentar") y cualquier otro error con su código de soporte. Los 4xx no se reintentan (`createQueryClient`). |
| Pestaña "Exportaciones" | `AuditExportsPage` (`ExportsTable`, `ExportAuditDetails`), `apps/web/src/pages/downloads/DownloadsPage.tsx` (`useExports`, `FiltersBar`, ahora exportados) | `GET /exports` con los filtros de tipo y estado del centro de descargas, "Cargar más" y su CSV (`bitacora-exportaciones-…`, con quién la pidió por su id). Columnas: la exportación y su periodo, quién la pidió y cuándo, motivo, estado y folio. Cada fila se expande: lo que cubre (`GET /exports/{id}`: referencia, datos sensibles, cuándo se generó) y sus acciones en la bitácora (`GET /audit-entries?entityType=ExportJob&entityId=…`: quién la pidió, generó un enlace o descargó un archivo, y cuál), más el enlace a su página en el centro de descargas. Un enlace lleva a "Acciones" con el tipo "Exportación" ya elegido, por el estado de la navegación. |
| Textos | `packages/i18n/src/es-MX.ts` (`nav.auditLog`, `page.auditLog`, `page.authority.auditLog*`) | Todo el texto visible, en es-MX. Las acciones, los tipos de entidad, los tipos de actor y los campos van en palabras con un catálogo de la web; lo que la web todavía no conoce se muestra como lo nombra la API. Las fechas y horas, en la hora de la Ciudad de México, y la página lo dice. |
| E2E | `tests/e2e/specs/web-admin.spec.ts` (paso 13) | Desde el menú, el administrador filtra "Acciones" por el tipo "Exportación" y el folio del paso 11, y ve "Exportación pedida" con "Tú" e "Inspección". En el detalle, la referencia aparece como protegida y `E2E-…` no está en la página (ni en el JSON). Descarga el CSV (`bitacora-acciones-AAAA-MM-DD.csv`, sin la referencia) y abre "Exportaciones", donde ve la fila de la corrida y, al expandirla, su acción en la bitácora. Las dos pestañas pasan axe y dejan su captura (`admin-bitacora-acciones`, `admin-bitacora-exportaciones`). No se corrió en local, porque pide los hosts reales. |
| MINOR de [#312](https://github.com/Eduard0corona/ChecadorDigital/pull/312) | `apps/web/src/pages/downloads/CancelExport.tsx` (`running`, `applied`), `es-MX.ts` (`page.downloads.cancel.running`, `applied`) | La cancelación del centro de descargas separa los 409 de 07 §1.4, como el asistente de UX-075 en 29j-2. Solo `InvalidStateTransition` dice que la exportación ya no está en cola y no se canceló. El 409 `Conflict` de `IdempotencyKeyMiddleware` con `Retry-After` dice que la cancelación anterior sigue en proceso y deja reintentar con la misma llave. Sin `Retry-After`, la cancelación anterior ya se aplicó y su respuesta se perdió: el panel dice que quizá ya se canceló, vuelve a leer la exportación y solo ofrece cerrar, porque reintentar daría el mismo 409. Otro 409 se muestra como error con su código de soporte. |
| 2 MINOR de la revisión de [#313](https://github.com/Eduard0corona/ChecadorDigital/pull/313) | `AuditLogPage` (`AuditActionsPage`: `formKey`, `entriesKey` y `resetQueries` en `apply`) | Un botón del detalle ("Ver solo las acciones de esta persona" o "sobre esta entidad") llena los filtros desde fuera del formulario: el formulario se vuelve a crear, sin los mensajes y sin el `aria-invalid` de lo que la persona había escrito, para que un lector de pantalla no anuncie un error que ya no existe (09 §8.2, WCAG 3.3.1). "Aplicar filtros" y "Quitar filtros" vuelven a leer la bitácora desde su primera página aunque los filtros no cambien, porque la misma llave no volvía a pedir nada: lo escrito mientras tanto aparece, y el CSV de los filtros aplicados lo incluye. |

Las pruebas:

- Unitarias, `apps/web/src/pages/audit/auditLog.test.ts` (14):
  - La inyección de fórmulas en el CSV: apóstrofo delante de `=`, `+`, `-`, `@`, tabulador y retorno (también con comillas y comas), y nada a mitad del texto.
  - Las comillas de RFC 4180, el BOM y CR LF, el nombre del archivo por el día de la Ciudad de México, y el CSV de una entrada con valores que parecen fórmulas.
  - El CSV de las exportaciones con el id de quien la pidió y sin su nombre.
  - `startOfDay` en la Ciudad de México (también con el horario de verano de 2022), Madrid y Nueva York. `auditParams`: solo lo dado, recortado, el actor en minúsculas, `toInstant` del día siguiente, y `PRV_032_…` (datos sensibles como la acción).
  - `checkFilters`, `readChanges` (plano, protegido e ilegible), `fieldLabel` (con la clave de una fila de historial), los nombres de acciones y entidades, y `valueText`.
- De la página, `apps/web/src/pages/audit/AuditLog.test.tsx` (28), con la app completa contra un `fetch` falso:
  - La entrada "Bitácora" con `Audit.View` (actual, con "Autoridad" no actual, la pestaña "Acciones" actual y `limit=50` sin más), y "Sin acceso" sin la entrada y sin pedir nada en las dos rutas para quien no la tiene. El enlace desde UX-075 solo para quien la lee.
  - La tabla: columnas, "Tú", el rol, "Sistema" sin rol, "Sin motivo", la región viva y la nota de la zona.
  - `RF_ADM_017_CA2_…`: la marca "Acceso asistido" solo en la acción de soporte, y el id del acceso asistido en su detalle.
  - `RF_ADM_017_CA1_…`: el cambio de una zona para registrar con antes y después en palabras (la versión con forma, centro y radio), quién, la IP protegida y la hora; `aria-expanded`, `aria-controls`, el foco en el botón, "Ver JSON" y cerrar.
  - `SEC_045_…`: un campo personal solo como "Cambió" o "Sin cambio", sin su *digest* en la tabla.
  - Los filtros exactos de 07 al aplicarlos (nada mientras se escriben), sin nada en la dirección; `SEC_047_…` con el botón de la persona; los errores bajo cada campo con el foco en el primero; `PRV_032_…` (la casilla deshabilita la acción, pide `SensitiveDataAccessed` y dice que no hay ninguna) y "Quitar filtros".
  - El botón de la entidad con el foco en "Resultados", "Cargar más" con el `cursor`, el CSV con `browser.saveFile` (nombre, tipo, BOM, una fórmula neutralizada y la región viva), el estado vacío, 404 y 403 sin reintentar, 400 y sin conexión con "Reintentar".
  - La pestaña "Exportaciones": columnas, filas, la región viva, el detalle con la referencia y las acciones de la exportación, el 404 de esas acciones, el enlace a "Acciones" con el tipo ya elegido (sin nada en la dirección) y su CSV sin nombres.
- MINOR de [#312](https://github.com/Eduard0corona/ChecadorDigital/pull/312), en `apps/web/src/pages/downloads/Downloads.test.tsx` (2): tras "Sin conexión", el 409 `Conflict` con `Retry-After` dice que la cancelación sigue en proceso y el tercer intento cancela con la misma `Idempotency-Key`; el 409 `Conflict` sin `Retry-After` dice "Quizá ya se canceló", nunca "no se canceló", quita el botón de confirmar y la fila queda "Cancelada" al volver a leer.
- 2 MINOR de la revisión de [#313](https://github.com/Eduard0corona/ChecadorDigital/pull/313), en `AuditLog.test.tsx` (2): tras un id de persona mal escrito, el botón de la persona en el detalle deja el campo con su id, sin mensaje y sin `aria-invalid`; y "Aplicar filtros" con los mismos filtros, y luego "Quitar filtros" sin ninguno, vuelven a pedir la primera página y muestran las acciones nuevas.
- E2E: el paso 13 de `web-admin.spec.ts` corre en el job `e2e` de CI, contra los hosts reales.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Los filtros viven en el estado de la página, no en la dirección.** El filtro de persona es el id de una persona, y el de entidad puede ser el id de un trabajador; la dirección llega a los logs (SEC-047). Por eso recargar la página los pierde y no hay enlace para compartir una búsqueda. El tipo "Exportación" que pide la pestaña "Exportaciones" va en el estado de la navegación.
- `SUPUESTO:` **No hay filtro "Solo acceso asistido de soporte".** 07 no filtra por tipo de actor ni por `assistedAccess`. La página marca esas acciones (RF-ADM-017 CA2), pero no las filtra, porque hacerlo sobre las filas cargadas daría resultados incompletos.
- `SUPUESTO:` **"Solo accesos a datos sensibles" es el filtro de la API por la acción `SensitiveDataAccessed`.** 06 nombra esa acción, pero hoy ningún comando la registra (PRV-032 llega con las vistas de selfies, coordenadas y adjuntos), así que por ahora responde vacío.
- `SUPUESTO:` **La IP se muestra solo como "Registrada y protegida" o "Sin IP registrada", y no hay dispositivo.** La API manda solo el compromiso con sal de la IP (`ipCommitment`), nunca la IP, y la entrada no guarda dispositivo ni agente de usuario. El "IP" de RF-ADM-017 CA1 queda como presencia, no como valor.
- `SUPUESTO:` **Quién actuó se muestra por tipo, rol, "Tú" e id, sin nombre.** La entrada solo trae el id y el rol, y el Auditor no puede leer `GET /users` (pide `Role.Manage`).
- `SUPUESTO:` **El CSV lo escribe el navegador con las filas cargadas.** 07 no tiene un CSV de la bitácora. La página lo dice y pide cargar las demás páginas antes. La descarga del CSV no queda en la bitácora, porque no pasa por la API.
- `SUPUESTO:` **La pestaña "Exportaciones" es `GET /exports`**, que al Auditor le lista solo las que él pidió y al `TenantAdmin` todas. Quién exportó qué en todo el tenant está en "Acciones" con el tipo "Exportación", y la pestaña lo enlaza.
- `SUPUESTO:` **El menú va por `Audit.View`**, así que también ven "Bitácora" RH y el administrador de dispositivos (UX-076 dice Admin y Auditor). La API decide qué alcanza cada quien.
- `SUPUESTO:` **Las acciones, las entidades y los campos en palabras son un catálogo de la web.** Lo que no conoce se muestra con el nombre de la API, y la lista del filtro de acciones solo ofrece las que conoce. Los valores de los cambios (estados, ids, instantes) se muestran como los manda la API; solo las etiquetas de los campos van en palabras.
- `SUPUESTO:` **Sin rango de fechas por defecto:** la lista abre con lo más reciente, de 50 en 50.
- `SUPUESTO:` **El detalle de una exportación muestra su referencia**, porque `GET /exports/{id}` se la da a quien la pidió y al administrador, como en UX-113. En la bitácora la referencia queda protegida (solo su *digest*).
- `SUPUESTO:` **El CSV de las exportaciones lleva el id de quien la pidió, no su nombre**, aunque la página lo muestre (AGENTS.md regla 7, lo más conservador).
- `SUPUESTO:` **El detalle de una exportación lista sus primeras 50 acciones**, sin "Cargar más". Si hay más, lo dice y enlaza a "Acciones" con el tipo y el folio ya elegidos (parte 29l).
- `SUPUESTO:` **La entrada del menú se llama "Bitácora"**, y la página lleva el título completo de UX-076.

Dudas de la API resueltas leyendo el servidor: `toInstant` es exclusivo ("antes de este instante") y `fromInstant` inclusivo; el `cursor` incluye el texto exacto de los seis filtros, así que otros filtros empiezan otra vez; `entityId` es ASCII imprimible sin espacios, de 1 a 64, y `actor` un UUID; un actor que nunca fue miembro o una entidad sin entradas al alcance responden 404 (también una de otro tenant); la acción de una exportación pedida guarda la referencia y la justificación como campos personales (solo su *digest*) y el alcance sin datos personales; un campo personal llega como `{"field","changed","digest"}` y uno plano como `{"field","before","after"}`; el actor de soporte llega con `kind: "Support"`, `supportGrantId` y `assistedAccess: true`; `Audit.View` es de RH y del Auditor por su alcance, del `TenantAdmin` en todo el tenant y del administrador de dispositivos solo sobre lo de sus dispositivos.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-076, RF-ADM-017 (bitácora con filtros por actor, entidad, fecha y acción; exportable), SEC-045 | `AuditActionsPage`, `FiltersForm`, `EntriesTable`, `auditLog.ts` | `AuditLog.test.tsx` (`shows each entry …`, `asks the API with the filters …`, `loads the next page …`), `auditLog.test.ts`, `web-admin.spec.ts` (paso 13) |
| RF-ADM-017 CA1 (antes y después, actor, IP y hora de un cambio de zona) | `AuditEntryDetails`, `readChanges`, `fieldLabel`, `valueMembers` | `AuditLog.test.tsx` (`RF_ADM_017_CA1_…`), `auditLog.test.ts` |
| RF-ADM-017 CA2, PRV-031 (acciones de un acceso asistido marcadas y visibles para el tenant) | `ActorCell`, `AuditEntryDetails` | `AuditLog.test.tsx` (`RF_ADM_017_CA2_…`) |
| RF-AUT-005, PRV-035 (quién exportó qué y por qué) | `AuditExportsPage`, `ExportAuditDetails` | `AuditLog.test.tsx` (`the tab "Exportaciones" …`), `web-admin.spec.ts` (paso 13) |
| PRV-032 (accesos sensibles) | `auditParams` (`sensitiveOnly`) | `auditLog.test.ts` y `AuditLog.test.tsx` (`PRV_032_…`) |
| 06 ENT-AuditEntry (un campo personal solo como si cambió y su *digest*), SEC-047 (sin datos personales en la dirección) | `AuditEntryDetails` (campos protegidos, IP), `exportsCsv`, filtros en el estado | `AuditLog.test.tsx` (`SEC_045_…`, `SEC_047_…`), `auditLog.test.ts`, `web-admin.spec.ts` (paso 13) |
| OWASP, inyección de fórmulas en CSV (como el escritor de 29a) | `csvCell`, `toCsv`, `browser.saveFile` | `auditLog.test.ts` (`puts an apostrophe …`), `AuditLog.test.tsx` (`exports a CSV …`) |
| 09 §3.5 ("Autoridad — … Bitácora de auditoría y de exportaciones"), UX-075 | `menu.ts`, `App.tsx`, `AuthorityExportPage` | `AuditLog.test.tsx` (`the menu …`) |
| 09 §8.2, TST-111 (tablas con encabezados, `aria-expanded`, foco, regiones vivas, axe) | `EntriesTable`, `AuditEntryDetails`, `CsvButton`, `ExportsTable` | `AuditLog.test.tsx`, `web-admin.spec.ts` (paso 13, `expectAccessible`) |
| 07 §1.4 (los 409 de `Idempotency-Key` al cancelar), MINOR de [#312](https://github.com/Eduard0corona/ChecadorDigital/pull/312) | `CancelExport` (`running`, `applied`) | `Downloads.test.tsx` (`lets the person ask again when the first cancellation of the key is still running …`, `says that the export may be cancelled already …`) |
| 09 §8.2 y WCAG 3.3.1 (sin errores que ya no existen), RF-ADM-017 ("Aplicar filtros" lee la bitácora), 2 MINOR de [#313](https://github.com/Eduard0corona/ChecadorDigital/pull/313) | `AuditActionsPage` (`formKey`, `resetQueries`) | `AuditLog.test.tsx` (`clears what was wrong in the filters …`, `reads the log again from its first page …`) |

## 21. Cierre (parte 29l)

| Qué | Dónde | Cómo |
|---|---|---|
| RF-AUT-006 CA1 de punta a punta | `tests/Jornada.IntegrationTests/StructureEndpointsTests.AuthorityExportTemplates.cs` | La plataforma crea el set "STPS-PRUEBA" con `authority_export_format = "STPS-prueba"` y la plantilla ficticia "STPS-prueba" (un archivo `jornadas` del conjunto de jornadas, con "Número de empleado" y "Fecha" en `dd/MM/yyyy`), las dos desde hoy. Un administrador de plataforma crea el set; otro crea la plantilla, aprueba el set con un tercero (RN-243) y publica el set y luego la plantilla. Antes de publicar, una exportación pedida por RH queda con el formato propio (`JORNADA-PROPIA`); después, una nueva queda con "STPS-prueba" (su `TemplateId` y la entrada `ExportRequested` de la bitácora). El job de la cola `exports`, dentro del tenant, la genera: `GET /exports/{id}` la da como `Completed` con `jornadas.csv`, y el archivo está en el contenedor (Azurite), bajo el prefijo del tenant, con BOM y el encabezado "Número de empleado,Fecha" en CR LF. Es la misma API y el mismo job, sin desplegar nada. Para eso, la API de prueba (`tests/Jornada.IntegrationTests/Support/ApiServer.cs`) ahora también migra el esquema `att`: la generación lee las jornadas con los módulos reales, y sin esas tablas fallaba con `ExportGenerationFailed`. El migrador de producción ya lo creaba. |
| RF-AUT-005 CA1 en el registro | `tests/Jornada.IntegrationTests/StructureEndpointsTests.AuthorityExports.cs` | La prueba de 29e-1 que ya probaba el CA1 (sin motivo no se encola nada; con motivo queda su alcance, su plantilla y quién lo pidió y por qué) lleva ahora su nombre: `RF_AUT_005_CA1_…`. |
| RNF-012 (informativo) | `tests/Jornada.IntegrationTests/ExportGenerationTests.cs` (`RNF_012_…`) | Ana con una jornada de 09:00 a 18:00 de Monterrey cada día entre semana del año que termina el día anterior a la solicitud (261 jornadas y sus 522 marcajes), pedida solo para ella. Mide con `Stopwatch` el job de la cola, desde leer la fila hasta los archivos en Azurite y la exportación completada, y escribe el tiempo en la salida de la prueba con el presupuesto de 30 s. Solo afirma que se completó con todas sus filas, como RNF-004 en `PunchLatencyTests`: la máquina de CI no es la de producción. |
| Registro de RF | `tools/gates/implemented-rf.txt` | RF-AUT-002, RF-AUT-005 y RF-AUT-006 entran con BLK-F1-029, así que TST-090 exige desde ahora una prueba `RF_AUT_00N_CAn_…` por cada CA del MVP. RF-AUT-001 no entra: su CA2 (5,000 trabajadores × 1 mes ≤ 15 min) es TST-104, de BLK-F3-002, y el gate pediría hoy una prueba que este bloque no tiene. Su CA1 ya tiene las suyas. |
| 2 MINOR de la revisión de [#313](https://github.com/Eduard0corona/ChecadorDigital/pull/313) | `apps/web/src/pages/audit/AuditExportsPage.tsx` (`ExportAuditDetails`), `AuditLogPage.tsx` (`presetOf`, `FiltersForm`), `auditLog.ts` (`checkFilters`, `FIRST_DAY`, `LAST_DAY`), `es-MX.ts` (`page.auditLog.exports.details.more`, `moreLink`, `page.auditLog.filters.dateOutOfRange`) | El detalle de una exportación muestra sus 50 acciones más recientes. Si la API da otra página (`nextCursor`), dice que hay más y que la solicitud (quién la pidió y por qué) puede estar entre ellas, y enlaza a "Acciones" con el tipo "Exportación" y el folio en el estado de la navegación, nunca en la dirección (SEC-047). Ahí se carga el resto con "Cargar más" (RF-AUT-005, PRV-035). Los filtros de días dicen bajo su campo una fecha fuera de lo que la API y la zona de referencia leen: un año de 5 o 6 cifras (que el campo de fecha acepta y antes se ignoraba sin avisar), antes del 01/01/1900 (`Date.UTC` lee los años 0 a 99 como 1900 a 1999) o después del 30/12/9998 (la API acepta instantes hasta el año 9998, y el último día pide el inicio del siguiente; con 31/12/9999, "Aplicar filtros" no hacía nada). Los campos llevan también `min` y `max`. |

Las pruebas:

- De integración (en el job `backend` de CI, con SQL Server y Azurite; no se corrieron en local):
  - `StructureEndpointsAuthorityExportTemplatesTests.RF_AUT_006_CA1_a_template_the_platform_publishes_is_the_one_the_tenants_generate_with_from_that_day_without_deploying_code`.
  - `StructureEndpointsAuthorityExportsTests.RF_AUT_005_CA1_without_a_reason_nothing_is_queued_and_an_export_is_queued_with_its_reason_its_scope_and_its_template_and_who_asked_why` (solo el nombre).
  - `ExportGenerationTests.RNF_012_the_export_of_one_worker_for_a_year_is_measured_from_the_queue_to_its_files`.
- Web, de los 2 MINOR de [#313](https://github.com/Eduard0corona/ChecadorDigital/pull/313): `auditLog.test.ts` (`says a day out of what the API and the zone of reference read …`: año de 5 cifras, 9999-12-31, 9998-12-31, 1899-12-31 y 0099-01-01 fuera; 1900-01-01 y 9998-12-30 dentro, con sus instantes) y `AuditLog.test.tsx` (`says a day out of range under its field …`, con el foco en "Desde" y sin pedir nada; `says when an export has more actions than the ones shown …`, que sigue el enlace hasta "Acciones" con el tipo y el folio, la dirección sin búsqueda y "Cargar más"). Sin el arreglo, las tres fallan.
- Los gates TST-090 (`check_rf_tests.py`, 20 RF) y TST-093 (`check_sec_tests.py`) pasan con el registro nuevo.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **RNF-012 se mide sobre los dobles de los contratos de 29f.** Mide la generación, la escritura de los archivos en Azurite y la fila de la exportación, no las consultas de los módulos sobre un año de datos reales. La medición completa, con 5,000 trabajadores × 1 mes, es TST-104 (BLK-F3-002).
- `SUPUESTO:` **RF-AUT-001 no entra al registro de RF con este bloque**, porque el gate exigiría su CA2, que es de BLK-F3-002. Entra con ese bloque.
- `SUPUESTO:` **PRV-035 y SEC-054 no entran al registro de SEC/PRV con este bloque.** El criterio de PRV-035 pide que la bitácora registre "quién la hizo, el alcance y el hash", y la de este bloque registra quién y el alcance al pedirla; el SHA-256 de cada archivo queda en `rep.ExportFile`. SEC-054 pide el manifiesto de hashes y su firma. Los dos llegan completos con el paquete de BLK-F1-030, que los registra.
- `SUPUESTO:` **La plantilla "STPS-prueba" de la prueba rige desde hoy**, porque RN-242 elige la vigente en el día de la generación en la zona de referencia de la plataforma, y una exportación pedida hoy no puede probar una vigencia futura sin mover el reloj.
- `SUPUESTO:` **La prueba de RF-AUT-006 corre el job junto a la API de prueba**, con el mismo contenedor de Azurite que lee la API, en lugar de un Worker aparte. Lo que pasa entre la cola y el Worker (Hangfire, el tenant del trabajo, los reintentos) ya lo prueba `ExportGenerationTests` (29g-3).
- `SUPUESTO:` **NRM-057 queda parcial.** Nombra también el área, el XLSX, el PDF legible y el manifiesto. 07 (`POST /exports/authority`) y RF-AUT-001 acotan por razón social, centro y trabajador, así que no hay filtro por área. El XLSX se escribe desde 29h-1 (§25); el PDF es 29h-2 (espera la licencia de QuestPDF, D62), y el manifiesto es de BLK-F1-030.

### Trazabilidad del bloque

Lo que 10 BLK-F1-029 pide para terminar y dónde quedó:

| Criterio (10 BLK-F1-029) | Partes | Prueba |
|---|---|---|
| RF-AUT-001 CA1 (un centro con todos sus trabajadores adscritos en el periodo, también los dados de baja) | 29f-1, 29g-1, 29g-3 | `AuthorityExportGeneratorTests.RF_AUT_001_CA1_…`, `ExportGenerationTests.RF_AUT_001_CA1_and_RF_AUT_002_CA1_…` |
| RF-AUT-002 CA1 (inicio y fin de cada jornada con su desfase) | 29a, 29f-3, 29g-1, 29g-3 | `AuthorityExportGeneratorTests.RF_AUT_002_CA1_…`, `ExportGenerationTests.RF_AUT_001_CA1_and_RF_AUT_002_CA1_…` |
| RF-AUT-002 CA2 (coordenadas exactas solo si se piden, con justificación) | 29a, 29b, 29d, 29f-2, 29g-1, 29g-3, 29j-1 | `AuthorityExportGeneratorTests.RF_AUT_002_CA2_…`, `ExportGenerationTests.RF_AUT_002_CA2_…`, `AuthorityExport.test.tsx` (`RF_AUT_002_CA2_…`) |
| RF-AUT-005 CA1 (sin motivo y referencia no se exporta) | 29b, 29e-1, 29j-1, 29l | `StructureEndpointsAuthorityExportsTests.RF_AUT_005_CA1_…`, `AuthorityExport.test.tsx` (`RF_AUT_005_CA1_…`) |
| RF-AUT-006 CA1 ("STPS-prueba" publicada y usada sin despliegue) | 29c-1, 29c-2, 29g-3, 29l | `AuthorityExportTemplateEndpointsTests.A_template_the_platform_publishes_is_the_one_in_force_…`, `StructureEndpointsAuthorityExportTemplatesTests.RF_AUT_006_CA1_…` |
| TST-086 (enlace ≤ 24 h) | 29b, 29i-1, 29i-2 | `DownloadLinkTokensTests`, `StructureEndpointsExportDownloadLinksTests.RF_AUT_005_whoever_sees_a_completed_export_gets_a_link_of_24_hours_at_most_…`, `StructureEndpointsExportDownloadsTests.TST_086_…` |
| 1 trabajador × 1 año ≤ 30 s (informativo, RNF-012) | 29l | `ExportGenerationTests.RNF_012_…` (escribe el tiempo; no lo afirma) |

Y lo que el bloque implementa (10, "Implementa"):

| Requisito | Partes | Estado |
|---|---|---|
| RF-AUT-001, 002, 005, 006 | 29a–29g, 29j-1, 29l | CA del MVP probados; RF-AUT-001 CA2 en BLK-F3-002 (TST-104) |
| RF-ADM-017 (UI) | 29k, 29l | `AuditLog.test.tsx` (`RF_ADM_017_CA1_…`, `RF_ADM_017_CA2_…`) |
| NRM-057 | 29a–29g, 29h-1 | Parcial: CSV y XLSX (desde 29h-1, §25) por fechas, razón social, centro o trabajador; PDF en 29h-2 (D62), manifiesto en BLK-F1-030 |
| PRV-035 | 29a, 29b, 29e-1, 29f-2, 29g, 29k, 29l | Minimización por defecto, justificación y bitácora; el hash en el paquete de BLK-F1-030 |
| SEC-054 (parte) | 29b, 29e-1, 29i-1, 29i-2 | Enlace ≤ 24 h con sesión y bitácora (`SEC_054_…` de la llave y el contenedor); manifiesto y firma en BLK-F1-030 |
| D39 | 29b, 29d, 29i-1, 29i-2, 29i-3, 29j-2 | Archivo 7 días, enlaces ≤ 24 h regenerables y limpieza diaria |
| UX-075, UX-113, UX-076 | 29j-1, 29j-2, 29k | Web con E2E y axe (`web-admin.spec.ts`, pasos 11 a 13) |
| `ENT-ExportJob`, `ENT-AuditEntry`, API-Exports | 29d, 29e, 29i | `ExportSchemaTests`, `StructureEndpointsTests.*Export*` |

Queda fuera del cierre: 29h (XLSX y PDF; el XLSX llegó después, con 29h-1 en §25, y el PDF es 29h-2, que espera la licencia de QuestPDF, D62), el paquete probatorio (BLK-F1-030), el verificador (BLK-F1-031) y TST-104 (BLK-F3-002).

## 22. MINOR de la revisión de [#314](https://github.com/Eduard0corona/ChecadorDigital/pull/314)

| Qué | Dónde | Cómo |
|---|---|---|
| RF-AUT-006 CA1 y RN-242 ("campos, orden, nombres, formato de archivo"): la prueba de punta a punta afirma también el formato de la fecha | `tests/Jornada.IntegrationTests/StructureEndpointsTests.AuthorityExportTemplates.cs` (`WorkedAsync`) | E-001 trabajó el día anterior a la solicitud: una jornada de 09:00 a 18:00 de la Ciudad de México en `att.WorkdayRecord`, escrita como la escribe el recálculo (con `AttendanceSchemaTests.Workday`). La generación la lee con el módulo real de Attendance, y `jornadas.csv` debe ser exactamente el BOM, "Número de empleado,Fecha" y `E-001,dd/MM/yyyy`, cada línea en CR LF. Antes, E-001 no tenía jornadas y el archivo salía solo con el encabezado. Así, una generación que ignorara el `format` de la columna (una columna sin formato escribe `yyyy-MM-dd`) seguía en verde. |

Las pruebas:

- De integración (en el job `backend` de CI, con SQL Server y Azurite; no se corrieron en local): `StructureEndpointsAuthorityExportTemplatesTests.RF_AUT_006_CA1_a_template_the_platform_publishes_is_the_one_the_tenants_generate_with_from_that_day_without_deploying_code`.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La jornada de la prueba se escribe como la escribe el recálculo, no con marcajes por la API.** Lo que va del marcaje al recálculo ya lo prueba `WorkdayEndToEndTests` (BLK-F1-017, parte 17d-4). Esta prueba demuestra que la generación, con los módulos reales y la plantilla publicada desde la plataforma, escribe sus campos y su formato.

## 23. Corrección: la completación con el reloj del worker detrás de la solicitud

La revisión de BLK-F1-032 (parte 32i-1, #426) encontró que `CompleteExportGenerationHandler` (`Exports/ExportGeneration.cs`) llevaba la completación a su inicio cuando el reloj del worker va detrás (`completed < started`), y luego calculaba la caducidad con `Instant.FromDateTimeUtc(completed)`. Ese inicio viene de SQL sin `DateTimeKind.Utc`, así que `FromDateTimeUtc` lanzaba una excepción y, en el último intento, la exportación quedaba `Failed` sin ninguna falla de sus fuentes. Pasa cuando el reloj del worker va detrás de la hora de la solicitud: el inicio es entonces la solicitud (`StartExportGenerationHandler`).

| Qué | Dónde | Cómo |
|---|---|---|
| La caducidad se calcula con el momento de la fila | `CompleteExportGenerationHandler` | `ExportReads.Moment(completed)`, que toma la hora como UTC sin importar con qué `Kind` se leyó, igual que la completación de un reporte de 32i-1. No cambia ningún valor guardado: la completación y la caducidad son las mismas que antes cuando el reloj no va detrás. |

Prueba: `ExportGenerationTests.A_worker_whose_clock_is_behind_the_request_completes_the_export_at_the_request_and_keeps_its_files_7_days_from_it` (el reloj un minuto antes de la solicitud). Sin la corrección falla: la exportación queda `Failed`, con inicio y sin completación. Con ella pasa, y la clase completa (19 pruebas) pasa también.

La revisión de #427 (MINOR) notó que la caducidad esperada coincidía con la que siembra la prueba (`RequestedAt` + 7 días), así que la aserción no probaba que la completación la escribiera. Desde BLK-F1-032 parte 32i-2, la prueba siembra otra caducidad (`RequestAsync(…, expires: RequestedAt.AddDays(1))`), y los 7 días desde la solicitud solo están si la completación los escribe.

**Rollback:** revertir el commit. No hay migración ni contrato.

## 24. RF-ADM-015 CA2: el traslado entre razones sociales en la exportación

02 RF-ADM-015 CA2 dice: "Dado una transferencia de la razón social A a la B desde el 1-dic, entonces las jornadas de noviembre aparecen bajo A y las de diciembre bajo B en las exportaciones". BLK-F1-002 (parte 2d-2) probó el traslado y la relación vigente de cada día, y dejó para este bloque la prueba en la exportación (10 BLK-F1-002, "Terminado cuando"; 11 TST-080, "cada periodo bajo su patrón").

| Qué | Dónde | Cómo |
|---|---|---|
| RF-ADM-015 CA2 de punta a punta | `tests/Jornada.IntegrationTests/StructureEndpointsTests.EmployerTransferExport.cs` | El tenant tiene dos razones sociales: A (`CPR990101AB1`, con el centro `CDMX-A`) y B (`XYZ010101AAA`, con el centro `CDMX-B`). RH contrata al trabajador en A el 5-oct-2026 con el número `A-001` y lo traslada a B desde el 1-dic con `POST /employees/{id}/transfer`, con el número `B-001`. El trabajador marca por la API, de 09:00 a 18:00 en la Ciudad de México, el 27 y el 30-nov y el 1 y el 2-dic. El worker entrega los cambios y recalcula las jornadas con los módulos reales, como en `WorkdayEndToEndTests` (BLK-F1-017, 17d-4). RH pide una exportación de A y otra de B por el mismo periodo, del 1-nov al 15-dic. El job de la cola `exports` (29g-3) las genera dentro del tenant, sobre SQL Server y Azurite. La prueba abre el paquete de cada exportación en el contenedor y lee `jornadas.csv`, `marcajes.csv` y `trabajadores.csv`. El de A tiene solo las jornadas de noviembre, el 30 incluido, con la razón social, el RFC, el centro y el número en A. El de B tiene solo las de diciembre, el 1 incluido, con los datos de B. Los marcajes van con sus jornadas. Cada paquete tiene una sola fila de trabajador: en el de A, la relación del 5-oct al 30-nov; en el de B, la que empieza el 1-dic y sigue abierta. |
| El arnés del recálculo, sin copiarlo | `tests/Jornada.IntegrationTests/WorkdayEndToEndTests.cs` | `NineToSix`, `WorkerAsync`, `PunchAsync`, `DeliverAsync`, `RecalculateAsync` y `RecordingJobs` pasan de `private` a `internal` sin cambiar su lógica, para que la prueba nueva use el mismo camino del marcaje al recálculo. |

No cambian el código de producción, el esquema, los contratos ni `docs/normative/**`. La prueba pasó desde la primera corrida y no encontró defectos.

Las pruebas:

- De integración (en el job `backend` de CI, con SQL Server y Azurite): `StructureEndpointsEmployerTransferExportTests.RF_ADM_015_CA2_after_a_transfer_from_employer_A_to_B_from_1_december_the_workdays_of_november_are_exported_under_A_and_those_of_december_under_B`. En local pasó cuatro veces, tres de ellas seguidas (de 39 a 43 s cada una), filtrada por método; la suite completa de integración no se corrió.
- Mutaciones: cada una se aplicó sola y se revirtió, y la prueba falló con las tres.
  - `AuthorityExportGenerator` filtra las jornadas por la razón social del plan en lugar de la de cada jornada. El paquete de A recibe también las del 1 y el 2-dic.
  - `WorkdayInputsReader` pone cada jornada bajo la última relación del trabajador en lugar de la vigente en su fecha. El paquete de A queda sin jornadas.
  - `OrganizationQueries.ListEmployerEmploymentsAsync` deja de filtrar las relaciones por la razón social. El paquete de A recibe también la relación `B-001`.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las fechas son de 2026 y el periodo va del 1-nov al 15-dic.** El catálogo regulatorio sembrado (`LFT-2026-05`) rige desde el 1-ene-2026, así que el recálculo necesita jornadas de 2026. Los marcajes llevan el reloj de la prueba en noviembre y diciembre. Antes de pedir las exportaciones, el reloj vuelve a la hora real, por dos razones de 07: el periodo debe terminar hoy a más tardar, y la reautenticación reciente se compara, con el reloj de la API, contra el `auth_time` del token, que es real. El 15-dic-2026 ya había pasado cuando se escribió esta parte.
- `SUPUESTO:` **La prueba vive con las de estructura**, como otro archivo parcial de `StructureEndpointsTests`. Ahí ya están el traslado, la solicitud de exportación y la lectura del contenedor, y el arnés del recálculo se toma de `WorkdayEndToEndTests`. Como la prueba de RF-AUT-006 CA1 (29l), corre el job junto a la API de prueba, con el mismo contenedor de Azurite.
- `SUPUESTO:` **Se prueba que cada jornada está bajo su patrón, no que la exportación sea reproducible.** TST-080 pide también que dos exportaciones con el mismo corte de `seq` den el mismo contenido canónico. Esa parte es del paquete con manifiesto (BLK-F1-030).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-ADM-015 CA2 (traslado de A a B desde el 1-dic: noviembre bajo A y diciembre bajo B en las exportaciones), TST-080 ("cada periodo bajo su patrón"), O-1 | `WorkdayInputsReader` (cada jornada bajo la relación vigente en su fecha, `EmployeePlacements.EmploymentOn`), `AuthorityExportPlan.Holds` (solo las filas de la razón social pedida), `OrganizationQueries.ListEmployerEmploymentsAsync` (solo las relaciones con esa razón social), `AuthorityExportGenerator.ExportWorker.NumberOn` (el número de la relación de ese día) | `StructureEndpointsEmployerTransferExportTests.RF_ADM_015_CA2_after_a_transfer_from_employer_A_to_B_from_1_december_the_workdays_of_november_are_exported_under_A_and_those_of_december_under_B` |

### Por qué RF-ADM-015 sigue sin registrarse

Con esta parte, los dos CA de RF-ADM-015 tienen prueba: `RF_ADM_015_CA1_…` (BLK-F1-002, 2e-4) y `RF_ADM_015_CA2_…`. El gate TST-090 ya lo aceptaría. Aun así, RF-ADM-015 no entra a `tools/gates/implemented-rf.txt`, porque su descripción en 02 pide más que sus CA y todavía falta esto:

- **Revocar los accesos y desvincular los dispositivos desde el día siguiente a la baja.** Hoy la baja bloquea el marcaje (CA1), y un trabajador dado de baja no recibe código de activación (BLK-F1-009). Pero no revoca la sesión de la app ni las credenciales, y no desvincula el celular (`TerminateEmployeeHandler` lo deja a los bloques dueños). La vinculación del dispositivo y su revocación son de BLK-F1-011 (RF-VER-013). El kiosco es de BLK-F1-024 (RF-ADM-016) y BLK-F2-002. Los tres esperan la app (D60).
- **Cancelar las solicitudes futuras:** es del módulo de solicitudes, BLK-F2-004.
- **Calcular las vacaciones proporcionales:** es de BLK-F2-008 (RF-VAC-009; 10 lo nombra como "RF-ADM-015 (proporcionales en bajas)").
- **Ofrecer la constancia de jornada:** es de BLK-F1-027. La constancia que RH genera para un trabajador dado de baja es la parte 27e-2, y el PDF es 27f, que depende de la licencia de QuestPDF (D62). La oferta en el diálogo de baja de UX-078 llega con la web de RH.
- **Conservar los datos según la retención:** es de RF-ADM-018 (BLK-F1-033 y BLK-F2-001). Hoy la baja no borra nada, pero la retención todavía no existe.

RF-ADM-015 entra al registro con el último de esos bloques, o antes si el dueño decide registrarlo solo por sus CA.

**Rollback:** revertir el commit. No hay migración ni contrato.

## 25. XLSX en *streaming* con MiniExcel (parte 29h-1)

D62 separa el XLSX del PDF: "MiniExcel como primera opción (tras revisar licencia, *streaming* y rendimiento) […]; el XLSX **no** espera a QuestPDF". 05 §11.4 pide "XLSX en streaming (MiniExcel; tipos reales, RF-REP-012)", y RF-REP-012 pide un "XLSX con tipos de dato correctos (no texto)". Esta parte escribe los archivos `xlsx` de una plantilla en la generación de una exportación para la autoridad. El PDF sigue fallando con `ExportFormatNotSupported` hasta la parte 29h-2, que espera la licencia de QuestPDF (D62).

| Qué | Dónde | Cómo |
|---|---|---|
| Paquete | `Directory.Packages.props`, `Jornada.Modules.Reporting.csproj` y los `packages.lock.json` de Reporting, de los tres hosts (Api, Worker, DbMigrator) y de cuatro proyectos de prueba (Reporting, Api, Architecture, Integration) | `MiniExcel.OpenXml` 2.0.1, con su única dependencia en net10.0: `MiniExcel.Core` 2.0.1. Solo el paquete de OpenXml; el CSV sigue siendo propio (29a). Ver "Licencia" abajo. |
| Escritor | `Reporting/Domain/Exports/XlsxExportWriter.cs` | Escribe una hoja con el nombre del archivo de la plantilla. El catálogo ya limita ese nombre a 31 caracteres, el máximo de una hoja (`ExportTemplateParser.MaxNameLength`). La primera fila lleva los encabezados de la plantilla en su orden, igual que el CSV, y después va una fila por cada fila del conjunto. Las filas pasan de la lectura a MiniExcel en un `IAsyncEnumerable`, una por una, sin juntarse. MiniExcel escribe la hoja con un búfer de 64 KiB en el flujo que solo avanza (la subida a Blob, a través de `ExportFileStream`) y lo deja abierto. La hoja lleva filtro automático y la fila de encabezados fija. Antes de escribir, el escritor rechaza un archivo que no sea XLSX y una columna con un formato que su campo no admite (`ExportVocabulary.Admits`). El CSV revisa eso al formatear cada celda; una celda con tipo no pasa por ese texto, así que en el XLSX la revisión se hace una vez, al principio. |
| Tipos por columna | `XlsxExportWriter.Cell`, `XlsxExportWriter.NumberFormat` | Ver la tabla de abajo. Un valor sin valor y una columna retenida (las coordenadas exactas sin justificación, PRV-035) dan una celda vacía. La columna retenida no se lee (29a). Un valor que no es del tipo de su campo falla como en el CSV (`ExportCellFormatter`). |
| Guarda de fórmulas | `Reporting/Domain/Exports/FormulaGuard.cs`, `CsvExportWriter.Cell` | La regla del CSV (29a) pasa a una clase propia, y la usan los dos escritores: un texto que empieza con `=`, `+`, `-`, `@`, un tabulador o un retorno de carro lleva un apóstrofo antepuesto. Además, en el XLSX ninguna celda es fórmula: MiniExcel escribe todo texto como cadena en línea (`t="inlineStr"`). |
| Límite de una hoja | `XlsxExportWriter.MaxRows`, `ExportFileTooLargeException`, `AuthorityExportGenerator.MaxSheetRows` | Una hoja admite 1,048,575 filas de datos (1,048,576 con el encabezado). Si llega una fila más, el escritor falla antes de leer sus celdas. El generador convierte esa falla en `ExportGenerationException` con el código nuevo `ExportFileTooLarge`, que no lleva datos personales y cabe en los 64 caracteres de `ErrorCode`, y el archivo queda sin confirmar (§13). MiniExcel no aplica ese límite al escribir (su lector sí), así que sin él saldría un archivo que Excel no abre completo. |
| Generador | `Reporting/Exports/AuthorityExportGenerator.cs` | El formato de cada archivo de la plantilla elige el escritor: `{archivo}.csv` con `text/csv; charset=utf-8`, o `{archivo}.xlsx` con `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`. El nombre es el mismo y solo cambia la extensión. Un PDF sigue fallando antes de escribir nada, con `ExportFormatNotSupported` ("this deployment writes CSV and XLSX files only"). |
| Paquete probatorio | `Reporting/Exports/EvidencePackageContent.ManifestRows`, `EvidencePackageWriter.DataRows` | `jornada-manifest/v1` solo da filas a un `.csv` o a un `.jsonl` (`ManifestV1.Problem`). Por eso una hoja se declara por su SHA-256 y su tamaño, sin filas, y `jornada-verify` la comprueba por hash (paso 1). Las filas de la exportación (`rep.ExportJob.RowCount`) se sumaban desde las filas del manifiesto, y así se perdían las de una hoja. Ahora son las del generador más las de los archivos que agrega el paquete (`correcciones.csv` y `convenios.csv`). El defecto lo encontró la prueba de integración nueva. |

Las celdas de cada tipo de campo:

| Tipo del campo | Formato de la columna | Celda | Formato de número |
|---|---|---|---|
| `Text` | — | Texto, con la guarda de fórmulas | — |
| `WholeNumber` | — | Número, entre −2⁵³ y 2⁵³; fuera de ese rango, el texto del CSV | General |
| `DecimalNumber` (las coordenadas) | — | Número si cabe exacto en un `double` (15 cifras significativas); si no, el texto del CSV | General |
| `Minutes` | Sin formato | Número de minutos (RN-034: enteros, sin redondear) | General |
| `Minutes` | `HoursAndMinutes` | Duración (fracción de día); un valor negativo va como el texto del CSV | `[h]:mm` (sin tope de horas, como el `25:00` del CSV) |
| `Date` | Sin formato | Fecha; antes del 1-mar-1900, el texto del CSV | `yyyy-mm-dd` |
| `Date` | `DayMonthYear` | Fecha; antes del 1-mar-1900, el texto del CSV | `dd/mm/yyyy` (separadores escapados, para que una configuración regional no los cambie) |
| `Instant` | — | Texto ISO 8601 con desplazamiento, como el CSV (RF-AUT-002 CA1) | — |
| `Boolean` | Sin formato | Booleano (en Excel en español se ve `VERDADERO` o `FALSO`) | — |
| `Boolean` | `YesNo` | Texto `Sí` o `No`, como el CSV | — |
| `Flags` | — | Texto unido con `\|`, como el CSV | — |

### Licencia (05 §3.4.1, gate G2b)

| Paquete | Versión | Licencia (SPDX) | Origen | Por qué |
|---|---|---|---|---|
| `MiniExcel.OpenXml` (directa) | 2.0.1, publicada el 29-nov-2026 | Apache-2.0 (expresión en el `nuspec`) | nuget.org; fuente en `github.com/mini-software/MiniExcel` (commit `ffc3059e` del `nuspec`) | D62 la nombra como primera opción para el XLSX; 05 §11.4 la pide para el *streaming*; escribe desde un `IAsyncEnumerable` a un flujo que no busca y no carga la hoja en memoria (medido abajo). |
| `MiniExcel.Core` (transitiva) | 2.0.1 | Apache-2.0 | La misma | Única dependencia de la anterior en net10.0. |

Apache-2.0 está en la fila "Permitidas" de 05 §3.4.1, sin condiciones adicionales. La obligación de Apache-2.0 (conservar el aviso de licencia y el `NOTICE` si existe al redistribuir) se cumple con el paquete tal como lo publica NuGet, que sale sin modificar en la imagen del Worker y de la API. `python3 tools/check_banned_packages.py` pasa. `tools/license_watch.py` (BLK-F0-009) la recoge sin cambios como dependencia directa (`MiniExcel.OpenXml` 2.0.1) y clasifica `Apache-2.0` como permitida, así que la vigilancia semanal ya la cubre. Las alternativas de D62 (ClosedXML, Open XML SDK) no se evaluaron porque la primera opción cumplió. La aprobación de G2b es del dueño, en el PR.

### Memoria

`XlsxExportWriterMemoryTests` escribe 60,000 jornadas de 12 columnas (con fecha `dd/mm/yyyy`, instantes, minutos en número y en `[h]:mm`, booleano, `Sí`/`No` y banderas) en un flujo que solo avanza y solo cuenta sus bytes. La fuente crea cada fila cuando se le pide, así que ninguna copia de las filas vive fuera del escritor. Cada 10,000 filas, la fuente mide el montón administrado que sigue alcanzable (`GC.GetTotalMemory(true)`, contra una línea base tomada después de una primera escritura de calentamiento que deja en el *pool* los búferes de MiniExcel y del ZIP) y los bytes ya escritos. En local, en una corrida sobre un *build* limpio:

| Filas | Montón retenido | Bytes escritos |
|---|---|---|
| 10,000 | 658,360 | 942,241 |
| 20,000 | 658,448 | 1,899,610 |
| 30,000 | 658,448 | 2,856,275 |
| 40,000 | 658,448 | 3,812,360 |
| 50,000 | 658,448 | 4,768,214 |
| 60,000 | 658,512 | 5,724,309 (de 5,738,890) |

Lo que el escritor retiene no crece con las filas (152 bytes entre la primera y la última medida), y los bytes salen a medida que llegan las filas. La prueba afirma estos límites con margen, para que no dependa de la máquina: menos de 8 MiB retenidos en cada medida, menos de 256 KiB de crecimiento, los bytes escritos en orden creciente, la primera medida con bytes ya escritos, más de tres cuartos del archivo escritos en la última medida y un archivo de más de 2 MiB. Corre sola, en una colección sin paralelismo (`MeasuresTheHeap`), porque mide el montón de todo el proceso.

### Las pruebas

- `XlsxExportWriterTests` (Reporting.Tests, 19 casos). Lee el archivo XML por XML (`Xlsx.cs`: tipo de cada celda, su formato de número y si es fórmula) y, de vuelta, con MiniExcel:
  - los tipos y formatos de número de cada tipo de campo;
  - la fecha del día de su fila, sea cual sea la zona, y un instante con el desplazamiento de su zona el día que Tijuana cambia la hora;
  - el nombre de la hoja y los encabezados y el orden de la plantilla, como en el CSV;
  - la guarda de fórmulas con `=1+1`, `+52 81 1234 5678`, `-5`, `@SUMA(A1:A2)`, un tabulador, un retorno de carro y `=HYPERLINK(…)`: cada uno igual que en el CSV y ninguna celda como fórmula (teoría de 7 casos);
  - una celda sin valor y una coordenada retenida vacías, y un archivo sin filas que conserva sus encabezados;
  - un texto fuera del plano básico (😀), un carácter de control y un texto con la forma de un escape (`_x0041_`) que vuelven como eran;
  - lo que una hoja de cálculo cambiaría (1899-12-31, minutos negativos en `hh:mm`, un decimal de 17 cifras, 2⁵³ + 1) va como el texto del CSV;
  - el límite de filas;
  - un flujo que no busca y queda abierto;
  - CSV y PDF rechazados (teoría de 2 casos);
  - un valor o un formato que no corresponde a su campo;
  - la cancelación.
- `XlsxExportWriterMemoryTests` (1 prueba, arriba).
- `AuthorityExportGeneratorTests`:
  - `An_xlsx_file_of_the_template_is_written_with_its_extension_and_type_and_says_cell_by_cell_what_its_csv_says`: la misma plantilla en CSV y en XLSX, comparada celda por celda con el texto del CSV según el formato de número de cada celda, con el SHA-256, el tamaño y las filas de cada archivo.
  - `An_xlsx_file_with_more_rows_than_a_sheet_holds_fails_with_its_code_and_is_not_committed`, con un límite de 5 filas.
  - La prueba del PDF ahora lleva también un XLSX en la plantilla y afirma el mensaje nuevo.
- `EvidencePackageContentTests.The_manifest_declares_the_rows_of_a_csv_of_the_template_and_none_of_an_xlsx_as_jornada_manifest_v1_asks`.
- Integración (SQL Server y Azurite), filtrada por clase:
  - `ExportGenerationTests.A_template_with_xlsx_files_is_generated_by_the_job_into_the_package_with_typed_cells_and_their_hashes_without_rows`: el job de la cola `exports` genera una plantilla con `jornadas` y `trabajadores` en XLSX y `marcajes` en CSV. El paquete firmado declara cada hoja por su hash y su tamaño, sin filas. Las horas de inicio y fin de RF-AUT-002 CA1 van como texto con su desplazamiento, la fecha como fecha (también leída de vuelta con MiniExcel) y los minutos como número. Beto aparece con su baja (RF-AUT-001 CA1), y `RowCount` cuenta las filas de las hojas. Esta prueba encontró el defecto de `DataRows`.
  - `EvidencePackageTests.A_package_with_xlsx_files_verifies_with_the_verifier_alone_and_declares_each_sheet_by_its_hash_and_size_without_rows`: el verificador solo (pasos 1 a 5) no encuentra nada. La misma exportación escrita otra vez, con el mismo corte y por un flujo que solo avanza, da el mismo contenido en cada entrada de cada hoja, y los mismos bytes en el resto del paquete salvo el manifiesto y su firma.
- Resultados en local: `Jornada.Modules.Reporting.Tests` 599 de 599; `Jornada.ArchitectureTests` 241; `Jornada.Api.Tests` 312; `Jornada.Repo.Tests` 42; `ExportGenerationTests` 20 de 20 y `EvidencePackageTests` 29 de 29, con las pruebas doradas del paquete. La suite completa de integración no se corrió.

### Mutaciones

Cada mutación se aplicó sola, a mano, y se revirtió; todas fallaron.

| # | Mutación | Pruebas que fallan |
|---|---|---|
| 1 | La fecha se escribe como texto (`LocalDatePattern.Iso`) | 4: tres de `XlsxExportWriterTests` y la del XLSX del generador |
| 2 | Se quita la guarda de fórmulas en el XLSX | 7: todos los casos de la teoría |
| 2b | Las columnas de texto se escriben como fórmula (`ColumnType.Formula`) | 13 |
| 3 | Se quita la duración de `HoursAndMinutes` (los minutos salen como texto) | 1: `Each_cell_has_the_type_of_its_field_…` |
| 4 | El límite de la hoja con `>` en lugar de `==` | 2: la del escritor y `FileTooLarge` del generador |
| 5 | El generador deja pasar el PDF | 1: la del PDF |
| 6 | `ManifestRows` da siempre `RowCount` (también a una hoja) | 1: `EvidencePackageContentTests` |
| 7 | Las filas se juntan con `ToListAsync` antes de escribir | La de memoria |
| 8 | La salida se junta en un `MemoryStream` y se copia al final | Solo la de memoria (las 19 funcionales pasan) |
| 9 | `DataRows` vuelve a sumar solo las filas del manifiesto | La de integración de `ExportGenerationTests` (`RowCount`) |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un instante va como texto ISO 8601 con desplazamiento, igual que en el CSV.** Una fecha de hoja de cálculo no tiene desplazamiento, RF-AUT-002 CA1 lo pide, y la zona cambia de una fila a otra (la hora local de cada jornada está en la zona donde se capturó, Z6). Las otras opciones serían escribir la hora local sin desplazamiento o crear un formato de columna nuevo, que exigiría `jornada-export-template/v2` (PREGUNTA ABIERTA 1).
- `SUPUESTO:` **`YesNo` va como el texto `Sí`/`No`, y un booleano sin formato va como booleano.** Una hoja de cálculo no tiene un tipo "Sí/No"; la plantilla que pide `YesNo` pide ese texto.
- `SUPUESTO:` **La guarda de fórmulas es la del CSV (29a): solo se guarda un texto escrito por una persona.** Un número, una fecha o una coordenada negativa se escriben tal cual. En el XLSX el apóstrofo se ve en la celda (por ejemplo, `'=1+1`), igual que al abrir el CSV. Así, un CSV y un XLSX de la misma plantilla dicen lo mismo, y un texto copiado fuera de la hoja sigue inerte. Los encabezados no se guardan: el catálogo rechaza uno que empiece como fórmula o que tenga caracteres de control (`ExportTemplateParser`).
- `SUPUESTO:` **Un retorno de carro dentro de un texto se lee de vuelta como salto de línea.** MiniExcel escribe el CR tal cual, y todo lector de XML lo normaliza a LF (XML 1.0 §2.11). La guarda sí se aplica a un texto que empieza con CR. Los nombres no admiten caracteres de control (`EmployeeRules.Name`), así que el caso solo puede venir de un texto libre.
- `SUPUESTO:` **Un carácter fuera del plano básico o de control se guarda con el escape `_xHHHH_` de OOXML**, y un texto con la forma de un escape se escapa a su vez (`_x005F_`). Es el escape que OOXML define para el texto de una celda, y MiniExcel lo lee de vuelta como era (probado con 😀, U+0001 y `_x0041_`).
- `SUPUESTO:` **Lo que una hoja de cálculo cambiaría va como el texto del CSV, no como número ni fecha:** una fecha antes del 1-mar-1900 (Excel cuenta el 29-feb-1900, que no existió), un decimal de más de 15 cifras significativas, un entero mayor que 2⁵³ y minutos negativos en `hh:mm`. Ninguno ocurre con los datos de hoy; así el dato no cambia sin avisar.
- `SUPUESTO:` **Más de 1,048,575 filas en una hoja hacen fallar la exportación con `ExportFileTooLarge`**, en lugar de partir el archivo en varias hojas. Ni la plantilla v1 ni `GeneratedExportFile` tienen hojas, y una hoja partida no es lo que pidió la plantilla. Con el tamaño del MVP no se llega al límite: 5,000 trabajadores × 1 mes (TST-104) son unas 110,000 jornadas y, con 2 a 4 marcajes por jornada, hasta unos 440,000 marcajes. El código no necesita migración: el `CHECK` de `ErrorCode` solo pide un texto no vacío de 64 caracteres o menos.
- `SUPUESTO:` **Los bytes de un XLSX no son deterministas, pero su contenido sí.** MiniExcel toma del reloj la hora de las entradas del ZIP del XLSX. Por eso dos generaciones con el mismo corte dan las mismas entradas con los mismos bytes, pero no el mismo SHA-256 del archivo. TST-080 pide "el mismo contenido canónico", y `EvidencePackageTests` lo comprueba entrada por entrada. La identidad byte a byte del paquete que dice la nota de BLK-F1-030 (§"El ZIP determinista") vale solo cuando la plantilla tiene únicamente CSV (PREGUNTA ABIERTA 2).
- `SUPUESTO:` **El manifiesto declara una hoja sin filas**, porque `jornada-manifest/v1` no las admite fuera de `.csv` y `.jsonl`, y cambiarlo sería `v2`. `jornada-verify` comprueba la hoja por su hash (paso 1). El paso 6, que BLK-F1-031 (31c-2) aún no implementa, leerá solo los CSV.
- `SUPUESTO:` **`LEEME.txt` sigue diciendo "En los CSV, …" en la frase del apóstrofo.** Cambiarla cambia los bytes de todo paquete, y con ellos los vectores dorados de `tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/*.zip`, que tendrían que regenerarse (`JORNADA_WRITE_VECTORS=1`) en un PR propio. Mientras tanto, la frase sigue siendo cierta y no promete nada del XLSX (PREGUNTA ABIERTA 3).
- `SUPUESTO:` **La fila de encabezados es la primera fila de la hoja, no el encabezado propio de MiniExcel.** Así no depende de la primera fila de datos: un archivo sin filas conserva sus encabezados, y cada uno va en la columna de su clave. Por eso no lleva el estilo del encabezado de MiniExcel (`HeaderStyle`) y se ve sin negritas. Lleva filtro automático y queda fija al desplazarse. Darle estilo es un cambio menor y reversible.
- `SUPUESTO:` **El XLSX de los reportes (BLK-F1-032) no entra en esta parte.** `ReportExportGenerator` arma texto para el CSV, y `ExportReport` y `RequestReportExport` responden 422 `ReportOptionNotAvailable` a `xlsx` y `pdf`. El XLSX de un reporte necesita código propio: filas con tipo en el generador del reporte, el escritor de esta parte y el formato en los dos handlers. Queda para una parte posterior de 32, con su prueba (PREGUNTA ABIERTA 4). `openapi/v1.json` no cambia: el contrato de las exportaciones para la autoridad no tiene formato (lo da la plantilla), y el de los reportes ya admite `xlsx` con su 422.
- `SUPUESTO:` **El lector de XLSX de las pruebas es propio** (`tests/Jornada.Modules.Reporting.Tests/Exports/Xlsx.cs`, enlazado también en `Jornada.IntegrationTests`). Lee el XML de la hoja (tipo, formato de número y fórmula de cada celda), que MiniExcel no expone al leer. Para leer de vuelta usa MiniExcel.

### `PREGUNTA ABIERTA`

1. **¿Un instante en una hoja debe ser texto con desplazamiento (hoy) o la hora local como fecha y hora de Excel?** La segunda opción se ordena y se filtra como fecha, pero pierde el desplazamiento que pide RF-AUT-002 CA1. Una tercera opción es tener las dos columnas con un formato de columna nuevo en `jornada-export-template/v2`.
2. **¿TST-080 debe exigir bytes idénticos también para el XLSX?** Para eso habría que fijar la hora de las entradas del ZIP del XLSX, lo que hoy MiniExcel no permite, o reescribir el ZIP del XLSX al subirlo. Hoy se exige el mismo contenido canónico, entrada por entrada.
3. **¿`LEEME.txt` debe decir que el apóstrofo aplica también a los XLSX?** Es una frase y la regeneración de los vectores dorados, en un PR propio.
4. **¿El XLSX de los reportes (RF-REP-012) va en una parte de BLK-F1-032 o en otra de este bloque?** Es la misma biblioteca y la misma regla de tipos, pero el generador de reportes es de 32.

### Cambios a docs propuestos

Solo son propuestas; ninguna se hace en este PR, y ningún cambio toca `docs/normative/v0.4/**`.

- **Nota de BLK-F1-032** (`blk-f1-032-reportes.md`: el Estado, los `SUPUESTO:` de 32e-1, la tabla de RF-REP-012, "Queda pendiente" y la fila "XLSX y PDF de los reportes"): separar el XLSX del PDF. El XLSX ya no espera a 29h (D62): la biblioteca y el escritor existen desde 29h-1, y el de los reportes es una parte de 32 (PREGUNTA ABIERTA 4). El PDF sí espera a 29h-2.
- **Nota de BLK-F1-030** (§"El ZIP determinista" y el orden de las entradas): decir que la identidad byte a byte vale para un paquete cuyos archivos de la plantilla son CSV, y que un XLSX se compara por el contenido de sus entradas (PREGUNTA ABIERTA 2).
- **Las notas de BLK-F1-030, 031 y 033 y la línea 150 de `ArcoAccessExports.cs`** ya hablan solo del PDF de 29h; con esta parte, "29h" en ellas es 29h-2.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| D62 (MiniExcel primero; el XLSX no espera a QuestPDF), 05 §11.4 (XLSX en *streaming*), 05 §3.4.1 (licencia) | `XlsxExportWriter`, `Directory.Packages.props` | `XlsxExportWriterMemoryTests.The_heap_the_writer_holds_does_not_grow_with_the_rows_and_the_bytes_leave_as_the_rows_arrive`, `XlsxExportWriterTests.It_writes_to_a_stream_that_cannot_seek_and_leaves_it_open` |
| RF-REP-012 ("XLSX con tipos de dato correctos (no texto)"; parcial: el XLSX de los reportes va en una parte posterior, y RF-REP-012 no se registra) | `XlsxExportWriter.Cell`, `NumberFormat` | `XlsxExportWriterTests.Each_cell_has_the_type_of_its_field_and_the_number_format_of_its_column`, `What_a_spreadsheet_would_change_goes_as_the_text_of_the_csv` |
| NRM-057 (parcial: el XLSX ya se escribe; el PDF es 29h-2, el área no existe en 07) | `AuthorityExportGenerator` | `AuthorityExportGeneratorTests.An_xlsx_file_of_the_template_is_written_…`, `ExportGenerationTests.A_template_with_xlsx_files_is_generated_by_the_job_…` |
| RN-242 (encabezados, orden y nombre de la plantilla, sin código por formato) | `XlsxExportWriter.Sheet` | `XlsxExportWriterTests.The_sheet_is_named_after_the_file_and_has_the_headers_and_the_order_of_the_template_as_the_csv` |
| RF-AUT-002 CA1 en una hoja (inicio y fin con desplazamiento; sin acreditar de nuevo) | `XlsxExportWriter.Cell` (`Instant` como texto) | `XlsxExportWriterTests.A_date_is_the_day_of_its_row_whatever_the_zone_and_an_instant_keeps_the_offset_…` |
| PRV-035 (coordenadas retenidas vacías) | `XlsxExportWriter.Cell` (`Withheld`) | `XlsxExportWriterTests.A_cell_without_value_and_a_withheld_coordinate_are_empty_…` |
| Inyección de fórmulas (la guarda de 29a) | `FormulaGuard` | `XlsxExportWriterTests.A_text_that_starts_like_a_formula_gets_the_apostrophe_of_the_csv_and_no_cell_is_ever_a_formula` |
| RF-AUT-003 y `jornada-manifest/v1` (SHA-256 y tamaño de cada hoja, sin filas) | `EvidencePackageContent.ManifestRows`, `EvidencePackageWriter.DataRows` | `EvidencePackageContentTests.The_manifest_declares_the_rows_…`, `EvidencePackageTests.A_package_with_xlsx_files_verifies_with_the_verifier_alone_…` |

No se acredita nada: NRM-057 y RF-REP-012 siguen parciales, y `tools/gates/implemented-rf.txt` y `implemented-sec.txt` no cambian. No hay migración, ni cambio de contrato (`openapi/v1.json`), ni cambio en `docs/normative/**`.

### Comandos y evidencia

Desde la raíz, con .NET 10:

- `dotnet restore Jornada.slnx --locked-mode`: sin errores, con los *lockfiles* regenerados (los 8 de los proyectos que usan Reporting).
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release`: 599 correctas. Lo mismo para `Jornada.ArchitectureTests` (241), `Jornada.Api.Tests` (312) y `Jornada.Repo.Tests` (42).
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.ExportGenerationTests"` (20) y `--filter-class "*.EvidencePackageTests"` (29).
- `dotnet format whitespace --verify-no-changes` sobre los `.cs` tocados: sin cambios.
- `python3 tools/check_banned_packages.py`, `check_rf_tests.py`, `check_sec_tests.py`, `check_expand_contract.py --base origin/main --head HEAD` y `check_conventional_commits.py`: ver el cuerpo del PR.

**Rollback:** revertir los commits. No hay migración ni cambio de contrato. Una exportación ya generada con XLSX conserva sus archivos hasta que vence (7 días, D39). Una plantilla con XLSX vuelve a fallar con `ExportFormatNotSupported`, como antes de esta parte. Al revertir, `MiniExcel.OpenXml` sale de `Directory.Packages.props` y de los *lockfiles*.

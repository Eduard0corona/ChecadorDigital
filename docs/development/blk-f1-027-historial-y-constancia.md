# BLK-F1-027 — Historial, comprobante y constancia PDF (Reporting, TimeTracking, Attendance y web)

> **Estado (13-dic-2026):** en curso. Parte 27a (reglas del periodo de la constancia, §3) en este PR. Las demás partes no han empezado.
>
> **Qué es** (10 BLK-F1-027): que el trabajador tenga acceso y prueba de su registro (NRM-008, PRV-017). UX-020 (historial por semana y mes; la caché offline de 31 días es de la app), UX-042 (mis documentos), UX-043 (privacidad y mis datos), RF-MAR-012 completo (estado actualizado y búsqueda por folio para RH), y la constancia PDF de ≤ 12 meses con código de verificación, también generable por RH para extrabajadores. Implementa RF-MAR-012, 013 y 014; NRM-008; PRV-017; UX-020, 042 y 043; `ENT-ExportJob` (`EmployeeCertificate`) y `ENT-PublicVerificationRecord`; API-Me, API-Punches y API-Exports. Terminado cuando: RF-MAR-012 CA1/CA2, 013 CA1/CA2 y 014 CA1/CA2; descarga de 12 meses en < 10 s (PRV-017 CA).
>
> **Por qué ahora.** 10 pone como dependencias BLK-F1-017, BLK-F1-019 y BLK-F1-014. Las dos primeras están en `main`; BLK-F1-014 (la cola offline del cliente) no. D60 (README §1.3, ratificada con #333) es vinculante: ninguna capacidad web, de backend o de cumplimiento que funcione sin la app la espera, y nombra expresamente "historial" y "constancias PDF (condicionadas a licencia, D62)". Lo único de este bloque que necesita BLK-F1-014 es la caché offline de 31 días de la app (RF-MAR-013 CA2), y las pantallas de la app siguen a los bloques de la app. La reordenación de 10 §2.9 del PR de documentación #334 ("BLK-F1-027 ya no espera a BLK-F1-014 (solo la caché offline de la app)") se cita **solo como propuesta, pendiente del dueño**; este plan se apoya en D60, no en #334.
>
> **Bloque mixto.** El backend vive en Reporting (la constancia es un `rep.ExportJob`), con lecturas nuevas en Attendance y TimeTracking por sus contratos (05 §3.4). La web vive en `apps/web` (`/mi/historial`, `/mi/documentos`, `/mi/privacidad`). Ninguna parte agrega paquetes NuGet ni npm salvo la del PDF, que espera la decisión del dueño sobre QuestPDF (D62).

## 1. Brecha: lo que ya existe y lo que falta

### 1.1 Lo que entregaron otros bloques

| Pieza | Ya existe (bloque y parte) | Cubre |
|---|---|---|
| `PunchSummary` de 07 (folio, estado con la categoría del motivo, verificación, centro y huella de 8 caracteres) en `POST /punches` y `GET /me/punches?fromInstant=&toInstant=&cursor=` | BLK-F1-006 6f-1 (`ListMyPunches`, lee `PunchView`) | RF-MAR-012 (los datos del comprobante), RF-MAR-013 (los marcajes propios, sin jornadas ni totales) |
| `GET /punches/{punchId}/receipt` (`Punch.ViewReceipt`, solo el propio; 404 para cualquier otro) | BLK-F1-006 6f-2 (`GetPunchReceiptQuery`, `ReceiptMethod`) | RF-MAR-012 CA1 (folio, hora local y de referencia, método, estado y huella). Prueba `PunchReadTests.RF_MAR_012_the_worker_reads_the_receipt_…` |
| `GET /punches?employeeId=&workSiteId=&from=&to=&status=&folio=` (`Punch.View`: jefe, RH, administrador, auditor) | BLK-F1-006 6f-3 (`SearchPunches`, `Folio.TryNormalize`) | RF-MAR-012 CA1 ("RH puede buscar el marcaje por ese folio"). Prueba `PunchReadTests.RF_MAR_012_HR_finds_a_punch_by_its_folio_…` |
| `GET /punches/{punchId}` | BLK-F1-006 6f-2 con `Punch.View` | Solo revisores: el trabajador recibe 403 (Q13 de BLK-F1-006), aunque 07 dice "EMP (propio)" |
| Cambios de estado de un marcaje (`/punches/{id}/validate`, `/reopen-review`, `/punch-reviews/validate-batch`, `/request-invalidation`) que actualizan `PunchView` y publican `PunchStatusChangedV1` | BLK-F1-018 y BLK-F1-019 | El comprobante lee el estado vigente de `PunchView`. Falta la prueba de RF-MAR-012 CA2 y la notificación al trabajador: el módulo `Notifications` está vacío (BLK-F1-021 no está en `main`) |
| `GET /me/corrections` y `GET /corrections/{id}` (valor registrado y vigente, estado, actor y línea de tiempo) | BLK-F1-019 19i-1 y 19i-2 | Lo que RF-MAR-013 CA1 pide de un día corregido ("ambos valores, quién lo corrigió y cuándo") |
| `att.WorkdayRecord`, `IAttendanceQueries.GetWorkdaysForExportAsync` y `GetAttendanceDaysAsync` | BLK-F1-017 y BLK-F1-029 29f-3 | Las jornadas calculadas, sin endpoint para el trabajador |
| `rep.DailyEmployeeFact` con `ScheduledMinutes`, `EffectiveMinutes`, `ProvisionalMinutes`, `DisputedMinutes` y las banderas `IsIncomplete`, `IsProvisional`, `IsCorrected`, `IsDisputed` | BLK-F1-017 17f y BLK-F1-032 32b-3 | La base de `/me/summary`; retardos, extra y ausencias esperan a BLK-F2-005, BLK-F2-011 y BLK-F2-010 |
| `rep.ExportJob` y `rep.ExportFile`; `ExportKind.EmployeeCertificate` ya está en el enum y en `CK_ExportJob_Kind`, sin uso | BLK-F1-029 29b y 29d | El tipo de la constancia en el esquema; `GenerateExportJob` rechaza todo lo que no sea `Authority` (`ExportKindNotSupported`) |
| `GET /exports`, `GET /exports/{exportId}`, `POST …/cancel`, `POST …/files/{fileId}/download-links` (token HMAC ≤ 24 h, D39) y `GET …/content?token=` (sesión **y** token, `Cache-Control: no-store`, `ExportDownloaded`) para quien la pidió o un `TenantAdmin`; limpieza diaria a los 7 días | BLK-F1-029 29e-2, 29i-1, 29i-2 y 29i-3 | El trabajador que pida su constancia ya la puede listar y descargar con estos endpoints; el centro de descargas web (UX-113, `/reportes/descargas`) está abierto a todo miembro del tenant (29j-2) |
| Cuota `exports`: 20 solicitudes por hora y ≤ 3 en curso **por tenant**, de cualquier tipo y solicitante | BLK-F1-029 29e-3 | Ver la `PREGUNTA ABIERTA` 6 |
| `Export.Authority` con `S(Employee)` en `PermissionMatrix`, reservado a la "constancia propia" | BLK-F0-007 y BLK-F1-029 29e (`SUPUESTO` de `RequestAuthorityExport`: el alcance propio no exporta el paquete de la autoridad) | El permiso del trabajador para su constancia, sin permiso nuevo |
| `VerificationCodes.New()` (12 caracteres de base32 de Crockford al azar, `XXXX-XXXX-XXXX`) | BLK-F1-030 30d-1 | El código de verificación de la constancia |
| `plat.PublicVerificationRecord` con `Kind` `EmployeeCertificate` permitido y sin uso; `RegisterPublicVerificationV1` desde `CompleteExportGenerationHandler` (hoy lanza `InvalidOperationException` para un tipo que no sea `Authority`, `SUPUESTO` 70 de BLK-F1-031); `GET /verify/{code}` y `POST /verify/manifests` | BLK-F1-031 31d y 31e | El registro y la página pública; la página UX-132 (31f) sigue pendiente |
| Contratos de datos de la exportación: `EmployerProfile`, `WorkSiteLabel`, `EmployerEmployment`, `EmployeePlacements` (Organization), los marcajes vigentes (TimeTracking), las jornadas (Attendance), las correcciones (`ICorrectionExportQueries`) y las cabezas de cadena con `LedgerV1.Fingerprint` (Integrity) | BLK-F1-029 29f-1 a 29f-3, BLK-F1-030 30e, BLK-F1-031 31c-1 | Las mismas fuentes que la exportación (PRV-017, matriz 12: "desde las mismas fuentes que la exportación (§11.4)") |
| Web: `/mi` (UX-010), `/mi/documentos` con el aviso de privacidad y el convenio (UX-042 parcial) | BLK-F1-007 7e-1, BLK-F1-020 20j-1 y 20j-2 | Las secciones "Convenio de registro" y "Aviso de privacidad" de UX-042; el convenio se descarga como texto exacto, no como PDF (`SUPUESTO` de 20f) |

### 1.2 Lo que falta

| Requisito | Falta |
|---|---|
| RF-MAR-012 CA2 | La prueba de que el comprobante refleja el paso de `UnderReview` a `Valid` o `Invalidated`, y la notificación al trabajador (BLK-F1-021). |
| RF-MAR-013 CA1 | `GET /me/workdays?from=&to=` (lista), `GET /me/summary` y la vista UX-020 con el indicador "Corregido", ambos valores, quién y cuándo. |
| RF-MAR-013 CA2 | La caché offline de 31 días con "Actualizado al dd/mm hh:mm": solo la app (la web no tiene modo offline, 09 §3.4 y S-09). Espera BLK-F1-014 (D60). |
| RF-MAR-014 CA1 | El PDF con todas las jornadas y un código de verificación válido en `/verify`. Espera D62 (QuestPDF). |
| RF-MAR-014 CA2 | La regla del periodo (27a, este PR) y su respuesta en `POST /me/certificates` (27e-1). |
| NRM-008, PRV-017 | La vista y el archivo con "los mismos datos que vería la autoridad"; la descarga de 12 meses en < 10 s. |
| UX-042, UX-043 | Las secciones "Constancia de mi registro de jornada" y "Descargar mis registros (CSV)"; la página "Privacidad y mis datos" con `GET /me/data`. |
| API-Me | `GET /me/workdays?from=&to=`, `GET /me/summary` (y el alias `GET /me/reports/summary` de API-Reports), `GET /me/documents`, `POST /me/certificates`, `GET /me/data`. `GET /me/workdays/{workdayDate}` es de BLK-F1-022 (UX-021). |
| API-Exports | `POST /employees/{employeeId}/certificates` (RH) y la generación del tipo `EmployeeCertificate`. |

## 2. Partes (un PR en Draft cada una, rama `blk/f1-027-<slug>`, en este orden)

Cada parte se fusiona sola. Las de backend con endpoint llevan la matriz de permisos (`PermissionMatrix` y la prueba generada de SEC-029), la suite de aislamiento (SEC-003), `openapi/v1.json` y `packages/api-client` regenerados, y pruebas de integración con Testcontainers acotadas a sus clases.

| Parte | Qué | Bloqueada por |
|---|---|---|
| **27a** (§3, este PR) | Reglas puras del periodo de la constancia: fechas en orden, termina hoy a más tardar, ≤ 12 meses por el calendario (RF-MAR-014 CA2 en la regla), con el mensaje de UX-042. Sin esquema ni endpoints. | — |
| **27b-1** | `GET /me/workdays?from=&to=` (lista; RF-MAR-013, RN-031): por día, inicio y fin en la zona de referencia, total, estado y banderas (`Incompleta`, `En revisión`, `Corregida`, `En disputa`), con el alcance propio de `Report.View`; un contrato de lectura de Attendance para Reporting o un endpoint de Attendance. Rango de ≤ 31 días por página (como REP-001 en pantalla). | Decisión del dueño sobre quién construye la lista (`PREGUNTA ABIERTA` 1) |
| **27b-2** | `GET /me/summary?granularity=week\|month&from=&to=` y el alias `GET /me/reports/summary`: trabajado contra programado, días en revisión, corregidos, en disputa e incompletos, desde `rep.DailyEmployeeFact`. Retardos, extra y ausencias van con la leyenda de D54 (DD-2) y D63 ("Sin registro", nunca "Falta") hasta BLK-F2-005, BLK-F2-011 y BLK-F2-010. | — |
| **27c** | Comprobante vigente (RF-MAR-012 CA2, la parte del comprobante): la prueba de integración de que `GET /punches/{id}/receipt` y `GET /me/punches` reflejan el paso a `Valid` o `Invalidated`. La notificación al trabajador se agrega cuando exista su canal. | La notificación: BLK-F1-021 |
| **27d** | Núcleo puro de la constancia: el contenido de REP-002 (REP-001 del periodo, folio, código de verificación, cabeza de la cadena al corte con `seq` y `LedgerV1.Fingerprint`, fecha de generación), por razón social, armado desde los contratos de 29f con dobles, y su CSV ("CSV opcional con los mismos datos", REP-002, PRV-017). Sin PDF ni I/O. | Respuestas a las `PREGUNTA ABIERTA` 4 y 5 (una constancia por razón social; plantilla de la autoridad o diseño fijo) |
| **27e-1** | `POST /me/certificates` (EMP, `Idempotency-Key`, `Export.Authority` con alcance propio): el trabajador sale de la sesión, nunca de la ruta ni del cuerpo; el periodo de 27a y su recorte a las relaciones laborales; `rep.ExportJob` `EmployeeCertificate` en la cola `exports`; la estrategia de constancia en `GenerateExportJob` junto a la de autoridad (y la de reportes pendiente de BLK-F1-032, D54 DD-6: migraciones `rep` coordinadas); el CSV en Blob `exports/{tenantId}/{exportId}/…`; `ExportRequested` en la bitácora; las lecturas y descargas de 29e-2 y 29i sin cambios. | Respuestas a las `PREGUNTA ABIERTA` 2, 6 y 10 |
| **27e-2** | `POST /employees/{employeeId}/certificates` (RH): la misma constancia para un trabajador de su alcance, también dado de baja (RF-MAR-014, RF-ADM-015); 404 fuera del alcance; la oferta en el diálogo de baja de UX-078 ("¿Generar su constancia de jornada?") queda para la web de RH. | Respuestas a las `PREGUNTA ABIERTA` 8 y 9 |
| **27f** | PDF de la constancia con folio y código de verificación (RF-MAR-014 CA1), su `ManifestSha256`, `RegisterPublicVerificationV1` con `Kind = EmployeeCertificate` y `/verify` que lo confirma sin datos personales (RF-AUT-004 CA1). | **D62**: el dueño decide si Jornada cumple los requisitos vigentes de QuestPDF Community o adquiere la licencia; la dependencia se declara con versión, licencia SPDX, obligaciones y aprobación de G2b, y pasa `check_banned_packages.py` y `check-pins.py`. También la `PREGUNTA ABIERTA` 3 |
| **27g-1** | Web UX-020 en `/mi/historial` (`[WT]`): "Semana \| Mes", navegador de periodo, resumen, una fila por día con sus badges, calendario del mes con lista alternativa accesible, "Corregido" con ambos valores, quién y cuándo (de `/me/corrections`), y "Descargar mi registro (PDF)" → UX-042. Sin modo offline. Vitest, i18n, axe y Playwright. | 27b-1 y 27b-2 |
| **27g-2** | Web UX-042: "Constancia de mi registro de jornada" (rango con el mismo último día que `LastDayFor`, "Generar", "Te avisaremos cuando esté lista", estado y descarga con los enlaces de 29i) y "Descargar mis registros (CSV)". | 27e-1; el aviso web, BLK-F1-021 (mientras tanto, el estado en la página y en el centro de descargas) |
| **27g-3** | UX-043 en `/mi/privacidad` y `GET /me/data`: qué se registra según los métodos de la persona y los plazos que de verdad se aplican. Los derechos ARCO son de BLK-F1-033 (D56) y se enlazan cuando existan; los permisos del celular son de la app. | `PREGUNTA ABIERTA` 12; BLK-F1-033 para la sección ARCO |
| **27h** | App: UX-020, UX-042 y UX-043 en `[M]` y la caché offline de 31 días con "Actualizado al …" (RF-MAR-013 CA2). | **BLK-F1-014** (D60) y los bloques de la app (BLK-F1-011 a BLK-F1-014) |
| **27i** | Cierre: registro de RF y PRV solo con todos sus CA de punta a punta (§5), PRV-017 (< 10 s para 12 meses) medido, y la revisión de la trazabilidad. | Lo anterior que aplique |

## 3. Parte 27a: reglas del periodo de la constancia

El primer paso natural: la regla que comparten la constancia del trabajador, la de RH y el CSV de "mis registros", sin depender de las preguntas abiertas de las demás partes. Todo es puro y vive en `Reporting/Domain/Exports`, junto a las reglas de la exportación para la autoridad (29b). No agrega esquema, endpoints, permisos ni paquetes, y no cambia `openapi/v1.json`.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Periodo | `EmployeeCertificateRequests.cs` (`EmployeeCertificatePeriod`) | El primer y el último día de jornada, ambos incluidos, y su `DateInterval`. |
| Regla | `EmployeeCertificateRequests.Check(from, to, today, out problems)` | Da el periodo o todos sus problemas, cada uno con su campo (`to`) y su mensaje en español, con el tipo `ExportRequestProblem` de 29b: fechas al revés ("La fecha final no puede ser anterior a la inicial.", y nada más); un fin posterior a hoy ("El periodo termina hoy a más tardar."); más de 12 meses ("Elige un periodo de máximo 12 meses. Puedes generar varios.", el texto de UX-042). Los dos últimos pueden ir juntos. El código es `ValidationFailed` (422). |
| Último día | `EmployeeCertificateRequests.LastDayFor(from)` | El día anterior al mismo día 12 meses después (`MaxMonths`), para que el formulario de UX-042 muestre el mismo límite que aplica el servidor. |

### Pruebas

`tests/Jornada.Modules.Reporting.Tests/Exports/EmployeeCertificateRequestsTests.cs` (9 pruebas, 15 casos): el trimestre de RF-MAR-014 CA1; un solo día y un periodo que termina hoy; 12 meses completos (1-ene a 31-dic, fin de mes, febrero); periodos de un día de más o de dos años; el 29 de febrero; el fin posterior a hoy; las fechas al revés solas; el fin posterior y el largo a la vez; y el límite de 12 meses. Los nombres son descriptivos: RF-MAR-014 CA2 de punta a punta (la solicitud respondida con el mensaje) llega con el endpoint de 27e-1, así que no se usa el prefijo `RF_MAR_014_CA2_` ni se toca `tools/gates/implemented-rf.txt`.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Los 12 meses son un límite del producto, no un parámetro legal.** Los fijan RF-MAR-014 ("máximo 12 meses"), UX-042 y REP-002 ("≤ 12 meses por solicitud"); ninguna norma de 01 los pide, así que no salen de `RegulatoryParameterSet` (invariante 7 de CLAUDE.md, que es para jornada, extra, vacaciones y festivos).
- `SUPUESTO:` **Se cuentan por el calendario desde el primer día:** el último día permitido es el anterior al mismo día 12 meses después. 1-ene a 31-dic pasa; 1-ene a 1-ene del año siguiente no. Si ese día no existe, NodaTime toma el último del mes, así que desde el 29-feb el periodo termina el 27-feb del año siguiente a más tardar (un día menos que un año natural; es el único caso, y lo conservador es no pasar de 12 meses).
- `SUPUESTO:` **Más de 12 meses responde `ValidationFailed` en `to` con el texto de UX-042**, que pide dividirlo (RF-MAR-014 CA2: "se le pide dividirlo"). 07 no tiene un código propio para esto (`Cambios a docs propuestos` 1).
- `SUPUESTO:` **Las fechas al revés se dicen solas**, porque con ellas el fin y el largo no significan nada; el fin posterior a hoy y el largo se dicen juntos, en ese orden, como en 29b.
- `SUPUESTO:` **"Hoy" lo decide el comando, no la regla.** La propuesta para 27e es la fecha de hoy en la zona de referencia de la adscripción vigente del trabajador (RN-002), porque sus fechas de jornada están en esa zona; 29b usa `America/Mexico_City` para la autoridad, que abarca varias zonas.
- **Fuera de esta parte:** quién pide para quién, el recorte del periodo a las relaciones laborales y un periodo sin relación laboral (27e-1 y 27e-2).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-MAR-014 CA2 (más de 12 meses: se pide dividirlo; en la regla, sin el endpoint), UX-042 (validación y su texto), 04 REP-002 ("≤ 12 meses por solicitud") | `EmployeeCertificateRequests.Check`, `PeriodTooLongMessage`, `LastDayFor` | `EmployeeCertificateRequestsTests.A_period_longer_than_12_months_asks_to_be_split`, `Twelve_whole_months_by_the_calendar_pass`, `From_29_February_…`, `The_limit_is_12_months` |
| RF-MAR-014 CA1 (el rango del 1-ene al 31-mar pasa; el PDF llega en 27f) | `EmployeeCertificateRequests.Check` | `EmployeeCertificateRequestsTests.A_quarter_of_the_past_passes_as_it_was_asked` |
| RF-MAR-014, 05 §12 (fechas de negocio como `LocalDate`, sin `DateTime.Now`) | `EmployeeCertificatePeriod`, `EmployeeCertificateRequests` | `One_day_and_a_period_that_ends_today_pass`, `A_period_that_ends_after_today_is_refused_on_its_end`, `Reversed_dates_answer_alone`, `A_period_both_in_the_future_and_too_long_says_both_on_its_end` |

## 4. Privacidad y aislamiento (para todas las partes)

Lo conservador, como `SUPUESTO:` de bloque, revisable por el dueño:

1. **El trabajador solo ve lo suyo.** Las rutas `/me/*` toman al trabajador de la sesión (alcance propio, `S`), nunca de la ruta ni del cuerpo. RH pide la constancia de otro solo dentro de su alcance (`IEmployeeScopeFilter`), también si ya se dio de baja; fuera de él, 404 (SEC-003). La autorización es del backend y de RLS; la UI nunca es la barrera.
2. **La constancia lleva solo lo que piden NRM-008, PRV-017 y REP-002:** razón social, RFC, registro patronal, centro, número y nombre del trabajador, y por jornada sus marcajes (tipo, hora local y de referencia con desplazamiento, canal, método, resultado legible de la verificación como "Dentro de la zona, 40 m", estado y folio), correcciones con su estado y totales; folio, código y cabeza de la cadena al corte. **Nunca** coordenadas exactas, selfies, IP, puntajes ni el detalle de las señales de riesgo: el trabajador ve su ubicación capturada en el detalle del marcaje (PRV-017, `GET /punches/{id}/location`), no en un documento pensado para entregarse a terceros.
3. **Nada personal en logs, telemetría, eventos ni bitácora técnica:** `ExportRequestedV1` y `ExportCompletedV1` llevan solo ids; la entrada `ExportRequested` de la bitácora lleva ids y fechas; los nombres y los marcajes solo van en el archivo.
4. **Enlaces y archivos:** los de 29i, sin cambios: token HMAC de ≤ 24 h ligado a usuario, tenant y archivo, más la sesión del mismo usuario, `Cache-Control: no-store`, `ExportDownloaded`; blobs con prefijo `{tenantId}/` y nombre UUID sin datos personales (05 §13.5); el archivo vive 7 días.
5. **El código de verificación no revela nada personal:** `/verify` responde tipo, fecha de generación, razón social (o "Patrón registrado" si es persona física) y número de registros; nunca el nombre, el número ni el periodo del trabajador, ni el tenant.
6. **Datos en reposo en México** (D12): el archivo en la cuenta `exports` de Mexico Central; el PDF se genera en el Worker, sin servicios externos.

## 5. `SUPUESTO:` y `PREGUNTA ABIERTA` del bloque

Los de la parte 27a están en §3.

1. **`GET /me/workdays?from=&to=`.** 10 da API-Me (`/me/workdays`) a BLK-F1-022; 07 traza la lista a RF-MAR-013 (este bloque) y el día (`/me/workdays/{workdayDate}`) a RF-COR-007 y UX-021 (BLK-F1-022). `SUPUESTO:` este bloque construye la lista y BLK-F1-022 el día; el que llegue primero deja la lectura de Attendance que el otro reutiliza. `PREGUNTA ABIERTA:` ¿se aprueba el reparto?
2. **Constancia antes del PDF.** D62 condiciona el PDF a la licencia. `SUPUESTO:` 27e-1 genera la constancia como CSV ("mis registros", PRV-017) **sin** código de verificación ni registro público, que llegan con el PDF en 27f; así ningún código confirma en `/verify` un archivo editable. `PREGUNTA ABIERTA:` ¿se entrega así, o la solicitud espera entera a D62?
3. **Qué es `ManifestSha256` de una constancia** (06 ENT-PublicVerificationRecord, binario de 32 bytes y único). `SUPUESTO:` el SHA-256 del PDF que recibe la persona, para que UX-132 pueda verificarlo subiendo el archivo cuando se apruebe la variante con solo el hash de `POST /verify/manifests` (`SUPUESTO` 80 de BLK-F1-031). `PREGUNTA ABIERTA:` ¿el PDF, o un manifiesto pequeño con los archivos de la constancia, como el del paquete?
4. **Una constancia por razón social.** El registro público tiene una sola `EmployerLegalName` y RF-MAR-014 pide "datos del patrón". `SUPUESTO:` una constancia cubre una razón social; si el periodo toca relaciones con dos, la solicitud lleva un `employerId` opcional y sin él responde 422 pidiendo elegir. 07 no define el cuerpo de `POST /me/certificates`, así que es incompleto, no incompatible. `PREGUNTA ABIERTA:` ¿se aprueba, o una sola constancia con varias secciones?
5. **Contenido del archivo de datos.** NRM-008 pide "los mismos datos que vería la autoridad". `SUPUESTO:` el CSV de la constancia usa la plantilla de la autoridad vigente (`JORNADA-PROPIA`) para ese trabajador, con el generador de 29g, y el PDF presenta REP-001. `PREGUNTA ABIERTA:` ¿plantilla de la autoridad, o un diseño fijo de REP-002?
6. **Cuota `exports`.** Es por tenant (20 por hora, ≤ 3 en curso de cualquier tipo): tres trabajadores pidiendo su constancia frenarían una exportación de RH para la autoridad. `SUPUESTO:` la constancia cuenta aparte, con a lo más una en curso por trabajador, sin tocar la de la autoridad. `PREGUNTA ABIERTA:` ¿se aprueba, y con qué límites?
7. **Tiempo objetivo.** PRV-017 y el "terminado cuando" de 10 piden < 10 s para 12 meses; 04 REP-002 y RNF-012 dicen ≤ 30 s (asíncrono). `SUPUESTO:` se mide el tiempo de punta a punta (solicitud a archivo listo) contra 10 s para un trabajador con 12 meses sintéticos, y se informa también el de 30 s. `PREGUNTA ABIERTA:` ¿los 10 s son del CSV (que podría ser síncrono) o del PDF?
8. **Quién pide la constancia de otro.** 07 da `POST /employees/{employeeId}/certificates` a HR; 04 REP-002 agrega al Auditor; `Export.Authority` tiene RH (O), `TenantAdmin` (A) y Auditor (G, con concesión). `SUPUESTO:` RH y `TenantAdmin` con el permiso que ya existe; el Auditor cuando existan las concesiones (falla cerrado, como en 29). `PREGUNTA ABIERTA:` ¿qué roles?
9. **Motivo y reautenticación de la constancia de RH.** RF-AUT-005 pide motivo para la exportación de la autoridad, no para la constancia. `SUPUESTO:` sin motivo obligatorio (el motivo queda `EmployeeRequest` en `rep.ExportJob`) y con reautenticación reciente para RH, que descarga datos de otra persona; el trabajador sobre lo suyo no se reautentica. `PREGUNTA ABIERTA:` ¿se aprueba?
10. **Periodo fuera de la relación laboral.** `SUPUESTO:` el periodo se recorta a las relaciones laborales que toca; uno que no toca ninguna es 422 ("No tienes una relación laboral en ese periodo."). La retención por empresa (BLK-F2-001) agregará su límite. `PREGUNTA ABIERTA:` ¿se aprueba el texto?
11. **`GET /me/documents`.** La página `/mi/documentos` de 20j compone `/me/agreement` y `/me/privacy-notice`. `SUPUESTO:` se construye `GET /me/documents` como lista de las constancias propias (con su estado) y de las versiones aceptadas, sin reemplazar esas lecturas. `PREGUNTA ABIERTA:` ¿o basta `GET /exports?kind=EmployeeCertificate`?
12. **Textos de retención en UX-043.** UX-043 dice "la ubicación exacta se borra a los 90 días", pero hoy no corre ninguna depuración (BLK-F2-001, y D56/BLK-F1-033 piden `IsHeld()` antes de habilitarla). `SUPUESTO:` la página dice solo lo que es cierto hoy (qué se registra y para qué) y muestra los plazos cuando la depuración corra. `PREGUNTA ABIERTA:` ¿se aprueba?
13. **PDF del convenio.** BLK-F1-020 dejó el PDF de lo aceptado "para una parte posterior o BLK-F1-027", y UX-042 lo pide. `SUPUESTO:` va con 27f, con la misma dependencia (D62). `PREGUNTA ABIERTA:` ¿se incluye en este bloque?
14. **Lecturas del trabajador sobre su marcaje.** 07 da `GET /punches/{punchId}` y `GET /punches/{punchId}/location` al trabajador sobre lo propio (PRV-017); hoy el detalle es solo de revisores y la ubicación no tiene endpoint. `SUPUESTO:` no entran en este bloque: el detalle del día es UX-021 (BLK-F1-022) y la ubicación con reautenticación y bitácora llega con BLK-F1-026 (PRV-032), que agrega la lectura propia. `PREGUNTA ABIERTA:` ¿se aprueba?
15. **RF-MAR-012 CA2.** `SUPUESTO:` 27c prueba el comprobante vigente; RF-MAR-012 no se registra en `implemented-rf.txt` hasta que exista la notificación (BLK-F1-021). `PREGUNTA ABIERTA:` ninguna, salvo que el dueño prefiera adelantar el aviso web sin BLK-F1-021.

## 6. En espera, y por qué

- **PDF de la constancia y su código (27f):** D62. El dueño decide la licencia (QuestPDF Community solo si Jornada cumple sus requisitos exactos vigentes; si no, la adquiere); no se asume elegibilidad. Hasta entonces RF-MAR-014 CA1 no se acredita.
- **Notificación del cambio de estado (RF-MAR-012 CA2) y aviso de "constancia lista" (UX-042):** BLK-F1-021 (en web, sin push, D60).
- **Caché offline de 31 días y pantallas de la app (27h, RF-MAR-013 CA2):** BLK-F1-014 y los bloques de la app (D60).
- **Retardos, extra y ausencias en el resumen (27b-2):** BLK-F2-005, BLK-F2-011 (P0, D54) y BLK-F2-010; mientras, la leyenda de D54.
- **Sección ARCO de UX-043:** BLK-F1-033 (D56).
- **Constancias de vacaciones de UX-042:** su bloque de vacaciones (O3); no son de este bloque.

## 7. Cambios a docs propuestos (para un PR de documentación del dueño)

Solo propuestas; ningún cambio a `docs/normative/**` va en un PR de código.

1. **07 `POST /me/certificates` y `POST /employees/{employeeId}/certificates`:** definir el cuerpo (`from`, `to` y, si se aprueba la 4, `employerId` opcional), la respuesta `202` con `Location` y el error de un periodo de más de 12 meses (`ValidationFailed` en `to` con el texto de UX-042, o un código propio).
2. **02 RF-MAR-014:** precisar "máximo 12 meses" por el calendario (del primer día al anterior al mismo día 12 meses después) y el caso del 29 de febrero.
3. **10 BLK-F1-022 y 07 API-Me:** quién construye `GET /me/workdays?from=&to=` (la 1).
4. **08 PRV-017, 04 REP-002, RNF-012 y 10 BLK-F1-027:** un solo tiempo objetivo para la descarga de 12 meses (< 10 s frente a ≤ 30 s) y a qué formato aplica (la 7).
5. **04 REP-002 y 07:** los roles de la constancia de otra persona (RH frente a RH y Auditor; la 8).
6. **06 ENT-PublicVerificationRecord:** qué es `ManifestSha256` para `EmployeeCertificate` (la 3) y si una constancia cubre una sola razón social (la 4).
7. **07 §1.7:** cómo cuenta la constancia en la cuota `exports` (la 6).
8. **09 UX-043:** que los textos de plazos de borrado dependan de que la depuración esté activa (la 12).
9. **10 BLK-F1-027 "Depende de":** alinearlo con D60 (lo propone #334, pendiente del dueño).
10. **07 `GET /punches/{punchId}`:** "EMP (propio)" frente a `Punch.View` sin el trabajador (Q13 de BLK-F1-006; la 14).

## 8. Trazabilidad del bloque (plan)

| Origen | Parte |
|---|---|
| RF-MAR-012 CA1 (folio, hora, método, estado, huella; RH busca por folio) | Ya cubierto por BLK-F1-006 (6f-2, 6f-3); se acredita en 27i junto con CA2 |
| RF-MAR-012 CA2 (estado actualizado y notificación) | 27c; la notificación con BLK-F1-021 |
| RF-MAR-013 CA1 (semana con un día corregido: indicador, ambos valores, quién y cuándo) | 27b-1, 27b-2, 27g-1 |
| RF-MAR-013 CA2 (31 días sin conexión) | 27h (BLK-F1-014) |
| RF-MAR-014 CA1 (PDF con todas las jornadas y código válido) | 27d, 27e-1, 27f (D62) |
| RF-MAR-014 CA2 (más de 12 meses: dividirlo) | 27a (regla), 27e-1 (de punta a punta), 27g-2 (formulario) |
| RF-MAR-014 (extrabajador por RH), RF-ADM-015 (oferta en la baja) | 27e-2 |
| NRM-008 (vista y archivo con los mismos datos que la autoridad) | 27b, 27d, 27e-1 |
| PRV-017 (consultar y descargar PDF/CSV; < 10 s para 12 meses) | 27b, 27e-1, 27f, 27i |
| UX-020, UX-042, UX-043 | 27g-1, 27g-2, 27g-3 (web); 27h (app) |
| `ENT-ExportJob` (`EmployeeCertificate`) | 27e-1, 27e-2 |
| `ENT-PublicVerificationRecord` (`EmployeeCertificate`) | 27f |
| API-Me (`/me/workdays`, `/me/summary`, `/me/documents`, `/me/certificates`, `/me/data`), API-Reports (`/me/reports/summary`) | 27b-1, 27b-2, 27e-1, 27g-2, 27g-3 |
| API-Punches (comprobante vigente) | 27c |
| API-Exports (`/employees/{employeeId}/certificates`, el tipo `EmployeeCertificate` en las lecturas y descargas existentes) | 27e-1, 27e-2 |

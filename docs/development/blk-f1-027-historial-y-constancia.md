# BLK-F1-027 — Historial, comprobante y constancia PDF (Reporting, TimeTracking, Attendance y web)

> **Estado (18-dic-2026):** en curso. Parte 27a (reglas del periodo de la constancia, §3) fusionada con [#377](https://github.com/Eduard0corona/ChecadorDigital/pull/377). Parte 27b-2 (resumen propio por semana o mes, §4, con el MINOR de la revisión de #377) fusionada con [#384](https://github.com/Eduard0corona/ChecadorDigital/pull/384). Parte 27c (comprobante vigente, §5) fusionada con [#387](https://github.com/Eduard0corona/ChecadorDigital/pull/387). Parte 27b-1 (la lista `GET /me/workdays`) cubierta por BLK-F1-022 22a ([#447](https://github.com/Eduard0corona/ChecadorDigital/pull/447)). Parte 27g-1 (historial por semana y mes en la web, §6) fusionada. Parte 27c-2 (aviso del cambio de estado del comprobante, RF-MAR-012 CA2, §12) en este PR. Las demás partes no han empezado.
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
| RF-MAR-012 CA2 | El comprobante: 27c (§5). La notificación: N-12 de la validación (BLK-F1-021 21e-2) y N-12 de la invalidación (27c-2, §12), con las `PREGUNTA ABIERTA` `PA-027-20` a `PA-027-22`. |
| RF-MAR-013 CA1 | La lista (`GET /me/workdays?from=&to=`) es de BLK-F1-022 22a (#447), el resumen de 27b-2 (§4, #384) y la vista UX-020 por semana de 27g-1 (§6, este PR), con el indicador "Corregido" en la fila y ambos valores, quién y cuándo en el día (UX-021, BLK-F1-022 22a-2 y 22b). Falta la respuesta del dueño a la `PREGUNTA ABIERTA` 17 (§6) y su prueba de punta a punta. |
| RF-MAR-013 CA2 | La caché offline de 31 días con "Actualizado al dd/mm hh:mm": solo la app (la web no tiene modo offline, 09 §3.4 y S-09). Espera BLK-F1-014 (D60). |
| RF-MAR-014 CA1 | El PDF con todas las jornadas y un código de verificación válido en `/verify`. Espera D62 (QuestPDF). |
| RF-MAR-014 CA2 | Su respuesta en `POST /me/certificates` (27e-1); la regla del periodo ya está (27a, #377). |
| NRM-008, PRV-017 | La vista y el archivo con "los mismos datos que vería la autoridad"; la descarga de 12 meses en < 10 s. |
| UX-042, UX-043 | Las secciones "Constancia de mi registro de jornada" y "Descargar mis registros (CSV)"; la página "Privacidad y mis datos" con `GET /me/data`. |
| API-Me | `GET /me/workdays?from=&to=`, `GET /me/summary` (y el alias `GET /me/reports/summary` de API-Reports), `GET /me/documents`, `POST /me/certificates`, `GET /me/data`. `GET /me/workdays/{workdayDate}` es de BLK-F1-022 (UX-021). |
| API-Exports | `POST /employees/{employeeId}/certificates` (RH) y la generación del tipo `EmployeeCertificate`. |

## 2. Partes (un PR en Draft cada una, rama `blk/f1-027-<slug>`, en este orden)

Cada parte se fusiona sola. Las de backend con endpoint llevan la matriz de permisos (`PermissionMatrix` y la prueba generada de SEC-029), la suite de aislamiento (SEC-003), `openapi/v1.json` y `packages/api-client` regenerados, y pruebas de integración con Testcontainers acotadas a sus clases.

| Parte | Qué | Bloqueada por |
|---|---|---|
| **27a** (§3, [#377](https://github.com/Eduard0corona/ChecadorDigital/pull/377)) | Reglas puras del periodo de la constancia: fechas en orden, termina hoy a más tardar, ≤ 12 meses por el calendario (RF-MAR-014 CA2 en la regla), con el mensaje de UX-042. Sin esquema ni endpoints. | — |
| **27b-1** (cubierta por BLK-F1-022 22a, [#447](https://github.com/Eduard0corona/ChecadorDigital/pull/447)) | `GET /me/workdays?from=&to=` (lista; RF-MAR-013, RN-031): por día, inicio y fin en la zona de referencia, total, estado y banderas (`Incompleta`, `En revisión`, `Corregida`, `En disputa`), rango de ≤ 31 días. La construyó BLK-F1-022 22a en Attendance con `Punch.ViewOwn` en lugar de `Report.View` (PA-022-2 de su nota), y 27g-1 la reutiliza. No queda nada por construir aquí. | — (la `PREGUNTA ABIERTA` 1 sigue pendiente del dueño, con 22a como la lectura que ambos bloques comparten) |
| **27b-2** (§4, [#384](https://github.com/Eduard0corona/ChecadorDigital/pull/384)) | `GET /me/summary?granularity=week\|month&from=&to=` y el alias `GET /me/reports/summary`: trabajado contra programado, días en revisión, corregidos, en disputa e incompletos, desde `rep.DailyEmployeeFact`. Retardos, extra y ausencias van con la leyenda de D54 (DD-2) y D63 ("Sin registro", nunca "Falta") hasta BLK-F2-005, BLK-F2-011 y BLK-F2-010. | — |
| **27c** (§5, [#387](https://github.com/Eduard0corona/ChecadorDigital/pull/387)) | Comprobante vigente (RF-MAR-012 CA2, la parte del comprobante): la prueba de integración de que `GET /punches/{id}/receipt` y `GET /me/punches` reflejan el paso a `Valid` o `Invalidated`. La notificación al trabajador se agrega cuando exista su canal. | La notificación: BLK-F1-021 |
| **27c-2** (§12, este PR) | Aviso del cambio de estado (RF-MAR-012 CA2, la parte de la notificación): N-12 de la invalidación (`PunchInvalidated`, evento propio con el id de N-12) cuando un marcaje en revisión queda `Invalidated` por una corrección, su migración *expand* de los `CHECK` de `notif`, el icono en el centro web y la prueba de punta a punta de las dos transiciones (comprobante y aviso). | — (`PA-027-20` a `PA-027-22` para el dueño) |
| **27d** | Núcleo puro de la constancia: el contenido de REP-002 (REP-001 del periodo, folio, código de verificación, cabeza de la cadena al corte con `seq` y `LedgerV1.Fingerprint`, fecha de generación), por razón social, armado desde los contratos de 29f con dobles, y su CSV ("CSV opcional con los mismos datos", REP-002, PRV-017). Sin PDF ni I/O. | Respuestas a las `PREGUNTA ABIERTA` 4 y 5 (una constancia por razón social; plantilla de la autoridad o diseño fijo) |
| **27e-1** | `POST /me/certificates` (EMP, `Idempotency-Key`, `Export.Authority` con alcance propio): el trabajador sale de la sesión, nunca de la ruta ni del cuerpo; el periodo de 27a y su recorte a las relaciones laborales; `rep.ExportJob` `EmployeeCertificate` en la cola `exports`; la estrategia de constancia en `GenerateExportJob` junto a la de autoridad (y la de reportes pendiente de BLK-F1-032, D54 DD-6: migraciones `rep` coordinadas); el CSV en Blob `exports/{tenantId}/{exportId}/…`; `ExportRequested` en la bitácora; las lecturas y descargas de 29e-2 y 29i sin cambios. | Respuestas a las `PREGUNTA ABIERTA` 2, 6 y 10 |
| **27e-2** | `POST /employees/{employeeId}/certificates` (RH): la misma constancia para un trabajador de su alcance, también dado de baja (RF-MAR-014, RF-ADM-015); 404 fuera del alcance; la oferta en el diálogo de baja de UX-078 ("¿Generar su constancia de jornada?") queda para la web de RH. | Respuestas a las `PREGUNTA ABIERTA` 8 y 9 |
| **27f** | PDF de la constancia con folio y código de verificación (RF-MAR-014 CA1), su `ManifestSha256`, `RegisterPublicVerificationV1` con `Kind = EmployeeCertificate` y `/verify` que lo confirma sin datos personales (RF-AUT-004 CA1). | **D62**: el dueño decide si Jornada cumple los requisitos vigentes de QuestPDF Community o adquiere la licencia; la dependencia se declara con versión, licencia SPDX, obligaciones y aprobación de G2b, y pasa `check_banned_packages.py` y `check-pins.py`. También la `PREGUNTA ABIERTA` 3 |
| **27g-1** (§6, este PR) | Web UX-020 en `/mi/historial` (`[WT]`), sobre el mes de BLK-F1-022 22b: "Semana \| Mes", navegador de periodo para ambos, el resumen de `/me/summary`, una fila por día con sus badges y el tipo de día ("Descanso", "Festivo"), y el calendario del mes con leyenda y su lista alternativa accesible. "Corregido" con ambos valores, quién y cuándo está en el día (UX-021, 22a-2 y 22b), a un clic de la fila, no en `/me/corrections` (§6). Sin modo offline. Vitest, i18n y axe manual; el paso de Playwright de 22e-1 sigue igual. | — ("Descargar mi registro (PDF)" → UX-042 espera 27e-1, 27f con D62 y 27g-2) |
| **27g-2** | Web UX-042: "Constancia de mi registro de jornada" (rango con el mismo último día que `LastDayFor`, "Generar", "Te avisaremos cuando esté lista", estado y descarga con los enlaces de 29i) y "Descargar mis registros (CSV)". | 27e-1; el aviso web, BLK-F1-021 (mientras tanto, el estado en la página y en el centro de descargas) |
| **27g-3** | UX-043 en `/mi/privacidad` y `GET /me/data`: qué se registra según los métodos de la persona y los plazos que de verdad se aplican. Los derechos ARCO son de BLK-F1-033 (D56) y se enlazan cuando existan; los permisos del celular son de la app. | `PREGUNTA ABIERTA` 12; BLK-F1-033 para la sección ARCO |
| **27h** | App: UX-020, UX-042 y UX-043 en `[M]` y la caché offline de 31 días con "Actualizado al …" (RF-MAR-013 CA2). | **BLK-F1-014** (D60) y los bloques de la app (BLK-F1-011 a BLK-F1-014) |
| **27i** | Cierre: registro de RF y PRV solo con todos sus CA de punta a punta (§8), PRV-017 (< 10 s para 12 meses) medido, y la revisión de la trazabilidad. | Lo anterior que aplique |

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

## 4. Parte 27b-2: resumen propio por semana o mes

`GET /me/summary?granularity=week|month&from=&to=` (API-Me) y su alias `GET /me/reports/summary` (API-Reports) dan, con un solo manejador y la misma respuesta, el resumen del periodo de UX-020 (y de la fila "Trabajador" de 04 §5): trabajado contra programado y los días sin registro, en revisión, corregidos, en disputa e incompletos, por semana o por mes, desde `rep.DailyEmployeeFact`. No agrega esquema, migraciones, permisos ni paquetes; `openapi/v1.json` y `packages/api-client` van regenerados.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Rutas | `Reports/MySummaryEndpoints.cs` (`Me_GetSummary`, `Reports_GetMySummary`), registradas en `ReportingModule.MapReportingEndpoints` | `Report.View` (su grant `S` es lo propio del trabajador), `x-rf` RF-MAR-013, `x-sec` SEC-002, SEC-028 y SEC-029, cuota `read` de la persona, `Cache-Control: no-store`, `200 MySummaryView` y `400` ProblemDetails. El trabajador sale de la sesión (`sub`), nunca de la ruta ni de un parámetro. |
| Consulta y validación | `Reports/GetMySummary.cs` (`GetMySummaryQuery`, `GetMySummaryValidator`) y `Reports/MySummary.cs` (`Check`) | `granularity` obligatoria y `week` o `month` (nada más, ni vacía); `from` y `to` obligatorias en `aaaa-mm-dd`, del 1-ene-2000 al 31-dic-2099 (`ReportCatalog.MinDate`/`MaxDate`) y en orden; por semana ≤ 31 días, por mes ≤ 12 meses tocados. Cada error es `400 ValidationFailed` en su campo, con un mensaje en español que no repite lo enviado. El largo solo se revisa con la granularidad y el orden bien. |
| Manejador | `GetMySummaryHandler` | El expediente de la persona en el tenant (`ITenantMembers.GetEmployeeAsync`, solo con la membresía activa) y que el alcance de `Report.View` lo alcance (`EmployeeScope.IncludesAsync`). Lee las filas de ese `EmployeeId` en el rango (búsqueda por la llave del hecho; RLS acota el tenant) y su última actualización (`dataAsOf`). La semana empieza en el `week_start_day` vigente en `from` y el cierre de la evaluación (`CERR`) toma las políticas mayores del rango, como `GET /reports`. |
| Núcleo puro | `MySummary.Periods`, `MySummary.Figures`, `MySummary.Build` | Cada semana o mes del rango en orden, el primero y el último recortados al rango, tengan días o no; cada día cuenta en el periodo de su `WorkdayDate`. Las cifras salen de las métricas de 32a (`WorkedTimeMetrics`, `AttendanceMetrics`, `MetricSets`); la fórmula vive allá. Falla si las filas son de más de un trabajador. |
| Respuesta | `Reports/MySummaryViews.cs` | `MySummaryView`: `metricVersion` (`met/v1`), `asOf`, `dataAsOf`, `from`, `to`, `granularity`, `weekStart` (solo por semana), `notices`, `totals` y `periods` (`start`, `end`, `figures`). `MySummaryFiguresView`: `days` y, como `ReportMetricView` (valor, numerador, `provisional` = `n_prov`, `disputed` = `n_disp`), `scheduledDays` (MET-002), `workedDays`, `scheduledHours` (MET-017 `HP`; minutos en `numerator`), `workedHours` (MET-018 `HT`), `provisionalHours`, `disputedHours`, `daysWithoutRecord`, `underReviewDays`, `correctedDays`, `disputedDays` e `incompleteDays`; `differenceMinutes` (`HT − HP`); y `lates`, `notifiedLates`, `overtimeHours` y `authorizedAbsenceDays`, siempre `null`. Sin id, nombre ni lugar del trabajador. |
| Lecturas compartidas | `Reports/ReportCalendar.cs` | `WeekStartAsync` (RN-006) y `ClosingAsync` (S5) salen de `GetReportHandler` sin cambiar lo que hacen, para que el resumen y los reportes lean lo mismo. |
| Matriz y TST-050 | `PermissionMatrix.cs` (solo el comentario de `Report.View`; `Version` sigue en 8) y `Tst050/OperationFixtures.cs` (`Me_GetSummary`, `Reports_GetMySummary`, por semana del 2 al 29 de noviembre de 2026) | Denegación por defecto: DEV, KSK y PLA no tienen `Report.View` (403). Sin ids en la ruta, así que no entran en la lista exacta de SEC-003. |

### Contrato

| | |
|---|---|
| Rutas | `GET /api/v1/me/summary` (tag API-Me) y `GET /api/v1/me/reports/summary` (tag API-Reports): mismo manejador y mismo cuerpo |
| Permiso | `Report.View`; el alcance debe alcanzar el expediente propio. `x-roles` (de la matriz): EMP, MGR, HR, ADM, PAY, AUD, EXE, SUP; cada uno ve solo lo suyo, y quien no tiene expediente (o cuyo alcance no lo alcanza: dirección con agregados, soporte) recibe los periodos sin días |
| Parámetros | `granularity=week\|month`, `from`, `to` (`aaaa-mm-dd`), todos obligatorios |
| Validación | `400 ValidationFailed` por campo: granularidad, formato, 2000–2099, orden, ≤ 31 días por semana, ≤ 12 meses tocados por mes |
| Respuesta | `200` `MySummaryView`, `Cache-Control: no-store` |
| Errores | `400`, `401` (sin sesión), `403` (sin `Report.View`), `429 RateLimited` (cuota `read`: 600 por minuto por persona) |

### Pruebas

- `tests/Jornada.Modules.Reporting.Tests/Reports/MySummaryTests.cs` (18 pruebas, 41 casos): la granularidad (solo `week` o `month`); las fechas (faltantes, formato, fuera de 2000–2099, al revés); los mensajes sin lo enviado; los límites de 31 días y 12 meses; el largo solo con la granularidad y el orden bien; las semanas desde el lunes y desde el domingo con la primera y la última recortadas; los meses recortados y a través del año; un solo día y el último día del calendario de un reporte; cada día en la semana de su fecha y los totales; un día fuera del rango; los días en revisión, corregidos, en disputa e incompletos con sus horas, `n_prov` y `n_disp`; un día no sujeto al registro; una fila anterior al conteo de marcajes (no disponible, nunca 0); un día cuya evaluación no ha cerrado; retardos, extra y ausencias en `null` con la leyenda; un rango sin días; y las precondiciones del núcleo.
- `tests/Jornada.IntegrationTests/StructureEndpointsTests.MySummary.cs` (3 pruebas): el trabajador ve solo sus días por semana y por mes, nunca los de otro, y el alias responde el mismo cuerpo; las filas de otro tenant con el mismo `EmployeeId` nunca aparecen (SEC-002); los `400`, el `403` de DEV y los periodos sin días de una persona sin expediente, en las dos rutas. Aquí solo compilan (sin Docker); corren en CI.
- TST-050: los dos `operationId` con su fixture.
- Los nombres son descriptivos (`RF_MAR_013_…` sin `CA`): RF-MAR-013 CA1 pide el indicador "Corregido" con ambos valores, quién y cuándo, que llega con 27b-1 y 27g-1, así que no se usa el prefijo `RF_MAR_013_CA1_` ni se toca `tools/gates/implemented-rf.txt`.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El cuerpo de la respuesta es de esta parte.** 07 nombra la ruta ("Resumen trabajado vs. programado, retardos, extra, ausencias") sin esquema; el DTO explícito de arriba no lleva datos del trabajador, porque quien llama es el trabajador.
- `SUPUESTO:` **`Report.View` con alcance propio**, como pidió el plan. Una persona sin expediente en el tenant, con la membresía no activa o cuyo `Report.View` no alcanza su expediente recibe los periodos sin días (`200`), como `GET /me/corrections` da una lista vacía; no un `403` ni un `404`, que dirían algo de la persona. DEV, KSK y PLA no tienen el permiso: `403`.
- `SUPUESTO:` **La semana empieza en el `week_start_day` del catálogo vigente en `from`** (RN-006; lunes en el seed `LFT-2026-05`, es decir la semana ISO), como `GET /reports`. Es un parámetro legal: no se fija como constante (invariante 7).
- `SUPUESTO:` **Cada día cuenta por su `WorkdayDate`**, la fecha de negocio que el hecho ya resolvió en la zona de referencia del trabajador (RN-002, RN-004), nunca por una fecha UTC; los periodos son densos y se recortan al rango.
- `SUPUESTO:` **Límites del rango:** ≤ 31 días por semana (la pantalla de REP-001 y la caché de 31 días de RF-MAR-013 CA2) y ≤ 12 meses tocados por mes (el archivo de REP-001 y la constancia de RF-MAR-014); como mucho 366 filas de un trabajador. Las fechas, de 2000 a 2099, como los reportes, para que ninguna semana salga del calendario de NodaTime.
- `SUPUESTO:` **Las cifras son métricas `met/v1`** (`ReportMetricView`, con `n_prov` y `n_disp`, 04 §1.3–1.4), no números sueltos: el cliente decide cómo mostrar "38 h 10 min de 46 h". Los días de calidad cuentan sobre `R` (los días sujetos al registro, como MET-020, 043 y 044).
- `SUPUESTO:` **Un día en revisión** es el badge "En revisión" de UX-020 y el estado `UnderReview` de la matriz: una jornada que descansa en un marcaje en revisión (`IsProvisional`) o un marcaje en revisión en la fecha (`PunchUnderReviewCount > 0`). Con una fila anterior al conteo de marcajes que no es provisional, la cifra es `null`.
- `SUPUESTO:` **Días sin registro** son los días esperados con su evaluación cerrada (`CERR`) y sin marcaje vigente (un marcaje en revisión cuenta, RN-030): "Sin registro", nunca "Falta" (D63). MET-006 (faltas) espera las ausencias de BLK-F2-010.
- `SUPUESTO:` **Retardos (MET-012/013), extra registrada (MET-028) y ausencias autorizadas son `null`, nunca 0,** hasta BLK-F2-005, BLK-F2-011 y BLK-F2-010, como `late` y `lateNotified` de 32c; `notices` lleva la leyenda de D54 con los códigos de 32d (`AuthorizedAbsencesNotRecorded`, `AuthorizedOvertimeNotRecorded`) que la web ya traduce. `differenceMinutes` no son horas extra (D54).
- `SUPUESTO:` **Cuota `read` de la persona** (600 por minuto), no `reports` del tenant (120 por minuto): el resumen lee a un trabajador, y todos los trabajadores abriendo su historial no deben agotar los reportes de RH.
- **Fuera de esta parte:** el saldo de vacaciones y los días por vencer (MET-034/036) y el resumen semanal pendiente (MET-046) de la fila "Trabajador" de 04 §5 son de sus bloques (vacaciones y BLK-F1-028); la lista de días es 27b-1 y la pantalla, 27g-1.

### `PREGUNTA ABIERTA`

1. ¿Se aprueba el cuerpo de la respuesta (`MySummaryView`) y los límites del rango (31 días por semana, 12 meses por mes)? Propuesta a 07 en §10 (11).
2. 07 da `/me/summary` a "EMP", pero `Report.View` publica en `x-roles` a todos los roles que lo tienen (cada uno con solo lo suyo). ¿Basta así, o el resumen debe tener un permiso propio de solo el trabajador (como `Me.View`, `Own()`) para que `x-roles` diga solo EMP? Propuesta en §10 (12).
3. ¿"Días en revisión" por día (lo construido) o el `%EnRevisión` de marcajes de MET-041 que cita 04 §5? Propuesta en §10 (13).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-MAR-013 (vista semanal y mensual: trabajado contra programado), UX-020 (resumen del periodo), 04 §5 (fila "Trabajador": MET-017/018) | `MySummaryEndpoints`, `GetMySummaryHandler`, `MySummary.Build`, `MySummary.Figures` | `MySummaryTests.Each_day_counts_in_the_week_of_its_date_…`, `A_month_counts_the_days_of_its_dates`; `StructureEndpointsMySummaryTests.RF_MAR_013_the_worker_gets_their_own_days_…` |
| RF-MAR-013 CA1 (la parte del resumen: los días corregidos, en revisión, en disputa e incompletos; RN-030, RN-031) | `MySummary.Figures` | `MySummaryTests.The_days_under_review_corrected_disputed_and_incomplete_…`, `A_day_older_than_the_count_of_punches_…` |
| D54 (DD-2 y RF-REP-006 CA1 provisional), D63 ("Sin registro", nunca "Falta") | `MySummary.Notices`, `MySummaryFiguresView` (`lates`, `notifiedLates`, `overtimeHours`, `authorizedAbsenceDays` en `null`) | `MySummaryTests.Lates_overtime_and_authorized_absences_…`, `A_day_whose_evaluation_has_not_closed_…` |
| RN-006 (`week_start_day`), RN-002 y RN-004 (fecha de negocio en la zona de referencia), invariante 8 | `ReportCalendar.WeekStartAsync`, `MySummary.Periods` | `MySummaryTests.A_range_by_week_has_every_week_…`, `A_range_by_month_has_every_month_…`, `One_day_is_one_period_…` |
| SEC-002 (aislamiento de tenant) | `GetMySummaryHandler` (lectura por `EmployeeId` bajo RLS) | `StructureEndpointsMySummaryTests.SEC_002_the_summary_never_reads_the_days_of_another_tenant_…` |
| SEC-028, SEC-029 (la matriz decide y el backend aplica el alcance; denegación por defecto) | `RequiredPermissionMetadata(Report.View)`, `EmployeeScope.IncludesAsync` | `StructureEndpointsMySummaryTests.The_summary_is_a_400_…_a_403_without_Report_View_…`; TST-050 (`Me_GetSummary`, `Reports_GetMySummary`) |
| 07 §4 (`400 ValidationFailed`) | `MySummary.Check`, `GetMySummaryValidator` | `MySummaryTests.The_granularity_is_week_or_month_…`, `The_dates_are_both_iso_dates_…`, `A_range_by_week_is_31_days_at_most_…`, `A_message_says_what_is_wrong_…` |

### MINOR de la revisión de [#377](https://github.com/Eduard0corona/ChecadorDigital/pull/377)

De la revisión de #377 (27a): MINOR 4901480169 — `EmployeeCertificateRequests.LastDayFor` (y con él `Check`) lanzaba `OverflowException` para un primer día de 9999, cuyo mismo día 12 meses después sale del calendario ISO de NodaTime.

| Qué | Dónde | Cómo |
|---|---|---|
| `LastDayFor` y `Check` nunca lanzan para una fecha válida del calendario ISO, y la regla del 29 de febrero sigue igual | `Reporting/Domain/Exports/EmployeeCertificateRequests.cs` (`LastDayFor`) | Cuenta los meses que quedan del mes del primer día al último mes del calendario: si son menos de 12, el último día permitido es `LocalDate.MaxIsoValue` (ningún fin que el calendario tenga es demasiado largo); si no, el día anterior al mismo día 12 meses después, como antes. `Check` no cambia. |
| La prueba que fallaba antes del arreglo | `EmployeeCertificateRequestsTests.A_period_near_the_end_of_the_calendar_is_answered_and_never_throws` | `Check(9999-06-01, 9999-12-31, hoy)` responde "El periodo termina hoy a más tardar." en vez de lanzar (antes: `System.OverflowException: Date computation would overflow calendar bounds` desde `LocalDate.PlusMonths` en `LastDayFor`, llamado por `Check`); y `LastDayFor` en 9999-06-01, 9999-01-01, 9998-12-31, 9998-02-28 y `MaxIsoValue`, `Check` con hoy en `MaxIsoValue`, y el primer día del calendario. Las 16 pruebas de la clase pasan. |

### Cambios a docs propuestos de la parte

Los puntos 11 a 13 de §10.

### Verificación local

Con el SDK de `global.json` en Linux, sin Docker (las pruebas de integración solo compilan; corren en CI):

| Comando | Resultado |
|---|---|
| `dotnet restore Jornada.slnx --locked-mode` | OK |
| `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | 0 advertencias, 0 errores; regenera `openapi/v1.json` |
| `dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build` | 524/524 |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225/225 |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42/42 |
| `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build` (incluye `OpenApiDocumentTests`) | 305/305 |
| `dotnet test --project tests/Jornada.SharedKernel.Tests -c Release --no-build` | 418/418 |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include <archivos .cs cambiados>` | sin cambios |
| `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `.github/scripts/check-pins.py` | OK (TST-090 con 24 RF, TST-093 con 24 requisitos, sin paquetes prohibidos, versiones fijadas) |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | OK, 0 migraciones nuevas |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-027] Resumen propio por semana o mes desde el hecho diario (27b-2)"` | OK |
| `pnpm install --frozen-lockfile`, `pnpm --filter @jornada/api-client generate`, `typecheck`, `lint` y `test` (61/61), `pnpm --filter @jornada/web typecheck`, `pnpm run format:check` | OK (Node 22 local; CI usa Node 24 de `.nvmrc`) |

## 5. Parte 27c: comprobante vigente

La parte del comprobante de RF-MAR-012 CA2 ("Dado un marcaje que pasa de `UnderReview` a `Valid` o `Invalidated`, entonces el comprobante refleja el nuevo estado y el trabajador recibe una notificación"): una prueba de integración de punta a punta de que `GET /punches/{punchId}/receipt` y `GET /me/punches` dicen el estado vigente después de cada una de las dos transiciones de RN-180 que salen de `UnderReview`. No cambia código de producción, esquema, contrato, permisos ni paquetes: el comprobante y la lista ya leen el estado de `time.PunchView` (BLK-F1-006 6f-2 y 6f-3), que la revisión (BLK-F1-018 18c-1) y la aceptación de una corrección (BLK-F1-019 19e-1) actualizan. La parte de la notificación al trabajador es de BLK-F1-021 (21e, N-12 desde `PunchStatusChangedV1`), así que RF-MAR-012 CA2 no se acredita aquí.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| `UnderReview` → `Valid` | `tests/Jornada.IntegrationTests/PunchReceiptStatusTests.cs`, `RF_MAR_012_the_receipt_and_the_punches_of_the_worker_say_valid_once_HR_validates_a_punch_under_review` | Una entrada de las 9:00 que Attendance encuentra en un día de incapacidad: la señal alta la manda "en revisión" (18b). El trabajador lee su comprobante en `UnderReview` y la lista con su categoría de revisión (RN-143). RH del centro la valida (`POST /punches/{punchId}/validate`). El comprobante es el mismo con `status` = `Valid` (folio, tipo, hora, centro, municipio, método y huella iguales: el marcaje no se toca, D18) y la lista dice `Valid` sin categoría. |
| `UnderReview` → `Invalidated` | `PunchReceiptStatusTests.RF_MAR_012_the_receipt_and_the_punches_of_the_worker_say_invalidated_once_the_worker_accepts_the_invalidation_of_a_punch_under_review` | El mismo marcaje en revisión. RH propone `InvalidatePunch` y, mientras el trabajador no responde, el comprobante sigue en `UnderReview` (una propuesta no cambia el estado). El trabajador la acepta (RN-161): `PunchStatusChangedV1` de `UnderReview` a `Invalidated` por `InvalidatedByCorrection`, y el comprobante es el mismo con `status` = `Invalidated`; la lista dice `Invalidated` sin categoría. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Las dos transiciones son las de CA2 tal como las escribe 02** (desde `UnderReview`). `Valid` → `Invalidated` (una invalidación aceptada sobre un marcaje vigente) ya la prueba `CorrectionAcceptanceTests.RN_180_an_accepted_invalidation_leaves_the_punch_invalidated_…` en `time.PunchView`, que es lo que leen el comprobante y la lista; `AutoRevalidated` (la otra salida a `Valid` de RN-180) no tiene todavía quien la emita.
- `SUPUESTO:` **El comprobante de un marcaje invalidado se sigue entregando**, con su estado. Es la prueba de que la persona registró su jornada (RF-MAR-012, "Historia"), y la invalidación no lo borra (D18, RN-170): solo deja de contar.
- **Nombres sin `CA`:** las pruebas se llaman `RF_MAR_012_…`, no `RF_MAR_012_CA2_…`, porque CA2 también pide la notificación; `tools/gates/implemented-rf.txt` no cambia (§8, 15).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-MAR-012 CA2 (la parte del comprobante: `UnderReview` → `Valid` y `UnderReview` → `Invalidated`) | `GetPunchHandler` (`GetPunchReceiptQuery`), `ListMyPunchesHandler`, sin cambios | `PunchReceiptStatusTests.RF_MAR_012_the_receipt_and_the_punches_of_the_worker_say_valid_once_…`, `…_say_invalidated_once_the_worker_accepts_…` |
| RN-180 (transiciones), RN-143 (categoría solo en revisión), D18 (el marcaje no se toca) | `PunchStatusMachine`, `ReviewPunch`, `CorrectionApplier`, sin cambios | las mismas |
| API-Punches (`GET /punches/{punchId}/receipt`), API-Me (`GET /me/punches`) | sin cambios | las mismas |

### Cambios a docs propuestos de la parte

Ninguno.

### Verificación local

Con el SDK de `global.json` en Linux, sin Docker (las pruebas de integración solo compilan; corren en CI):

| Comando | Resultado |
|---|---|
| `dotnet restore Jornada.slnx --locked-mode` | OK |
| `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | 0 advertencias, 0 errores; `openapi/v1.json` sin cambios |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225/225 |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42/42 |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include tests/Jornada.IntegrationTests/PunchReceiptStatusTests.cs` | sin cambios |
| `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `.github/scripts/check-pins.py` | OK (TST-090 con 24 RF, TST-093 con 24 requisitos, sin paquetes prohibidos, versiones fijadas) |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | OK, 0 migraciones nuevas |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-027] El comprobante y la lista del trabajador reflejan el estado vigente del marcaje (27c)"` | OK |

## 6. Parte 27g-1: historial por semana y mes en la web

UX-020 en `/mi/historial`, sobre el mes que dejó BLK-F1-022 22b: "Semana | Mes", el navegador de periodo para ambos, el resumen del periodo, la semana como una fila por día y el mes como calendario con su lista alternativa. Solo web e i18n: no cambia backend, esquema, migraciones, contrato (`openapi/v1.json`), permisos ni paquetes. Lee `GET /me/workdays` (BLK-F1-022 22a), `GET /me/workdays/{workdayDate}` (22a-2) y `GET /me/summary` (27b-2, §4), que ya están en `main`.

### Conciliación con lo que ya construyó BLK-F1-022

| UX-020 (09) y la fila 27g-1 de §2 | Antes de esta parte | En esta parte |
|---|---|---|
| (1) "Semana \| Mes" | Faltaba: 22b dejó solo el mes | Construido: el grupo "Ver tu historial por" con dos botones `aria-pressed`; `?semana=AAAA-MM-DD` abre la semana y `?mes=AAAA-MM` (o nada: el mes en curso) el mes |
| (2) Navegador "‹ 10–16 nov 2026 ›" | Hecho para el mes (22b, `PeriodPicker`) | La semana, con el mismo `PeriodPicker` y el primer día de la semana de la empresa |
| (3) Resumen: trabajado contra programado, retardos (n, avisados), tiempo extra, faltas, días en revisión | Faltaba en la web; el API es de 27b-2 (#384) | Construido desde `GET /me/summary`; "faltas" se lee "Días sin registro" (D63) y retardos y extra dicen que aún no se calculan (D54) |
| (4) Semana: una fila por día con badges (Retardo, En revisión, Corregido, En disputa, Incompleta, Vacaciones, Descanso, Festivo) | La fila por día con los badges de RN-031 (22b, `WorkdayDaysTable`) | La semana la reutiliza; se agregan "Descanso", "No laborable" y "Festivo" (`dayKind`, `isHoliday`). "Retardo" y "Vacaciones" esperan sus fuentes (BLK-F2-005 y el bloque de vacaciones) |
| (5) Mes: calendario con icono por día y leyenda; A11y: lista alternativa | Faltaba: 22b tenía la lista | Construido: `MonthCalendar` con su leyenda; la lista de 22b es la alternativa ("Ver como lista") |
| "Corregido" con ambos valores, quién y cuándo (RF-MAR-013 CA1; la fila de §2 decía "de `/me/corrections`") | Hecho en el día (UX-021) por 22a-2 y 22b, desde `GET /me/workdays/{workdayDate}` | Sin cambio: la fila dice "Corregido" y lleva al día. `/me/corrections` no sirve para esto: 07 lo traza a UX-023, no filtra por fecha y no dice si la hora es estimada (PA-022-10). `PREGUNTA ABIERTA` 17 |
| (6) "Descargar mi registro (PDF)" → UX-042 | La constancia no existe | No se ofrece: espera 27e-1, 27f (D62) y 27g-2 |
| Validación: navegar hasta el inicio de la relación laboral | Ninguna lectura del trabajador da esa fecha | Sin límite propio: `PREGUNTA ABIERTA` 18 |
| Sin conexión, caché de 31 días, pendientes, FlashList, deslizar | De la app | Fuera: 27h (BLK-F1-014, D60); la web no tiene modo offline (S-09) |
| Estado vacío "No hay registros esta semana." | — | "No hay jornadas calculadas en esta semana.", como el del mes de 22b (`SUPUESTO` abajo) |
| 27b-1 (la lista `GET /me/workdays`) | Hecha por 22a (#447) | La fila 27b-1 de §2 queda como cubierta (el cambio propuesto 4 de la nota de BLK-F1-022) |

### Qué se construyó

| Qué | Dónde |
|---|---|
| La página: modo, navegador, resumen, días y el 401 | `apps/web/src/pages/workdays/MyHistoryPage.tsx` (nuevo; `MyHistoryPage` sale de `MyWorkdayPages.tsx`) |
| El resumen del periodo | `HistorySummary.tsx` (nuevo) |
| El calendario del mes con su leyenda | `MonthCalendar.tsx` (nuevo) |
| Vistas, rangos, calendario, marcas, textos y cifras | `workdays.ts`: `historyViewOf`, `historySearchOf`, `myWeekPath`, `calendarOf`, `weekdaysFrom`, `dayMarkOf`, `dayStateText`, `dayKindChipOf`, `flagText`, `calendarDayText`, `useMyWeekStart`, `useMySummary`, `countOfMetric`, `signedDuration`; `failureOf` distingue el 401 |
| El tipo de día en la fila | `WorkdayDay.tsx` (`DayCells`) |
| "Tu sesión terminó" en UX-020, UX-021 y UX-055 | `MyWorkdayPages.tsx` (`SessionEndedNotice`, `WorkdaysFailure`) |
| Textos | `packages/i18n/src/es-MX.ts` (`page.workdays.session`, `page.workdays.history.*`, `page.workdays.days.dayKinds`) |
| Ruta y menú (solo el import y comentarios; el menú sigue con `Punch.ViewOwn`) | `apps/web/src/app/App.tsx`, `menu.ts` |

### Comportamiento

- **Modo y dirección.** `/mi/historial` abre el mes en curso, como en 22b; `?mes=AAAA-MM` otro mes; `?semana=AAAA-MM-DD` la semana de ese día (gana si vienen ambos). "Semana" desde el mes en curso abre la de hoy, y desde un mes pasado la de su día 1. "Mes" desde una semana abre el mes de su día. La navegación reemplaza la entrada del historial del navegador.
- **Lecturas.** Cada periodo pide del primer día a hoy a lo más: `GET /me/workdays?from=&to=` (con solo esas dos claves, como espera el paso 2 de `web-jornada.spec.ts`) y `GET /me/summary?granularity=week|month&from=&to=`. Un periodo por venir no pide nada. El primer día de la semana sale de `weekStart` de `GET /me/summary?granularity=week&from=hoy&to=hoy`, una lectura al abrir que no se repite.
- **Resumen.** "38 h 10 min de 46 h 00 min programadas"; la diferencia con signo ("−7 h 50 min"), solo si hay ambas cifras; los días sin registro, en revisión, corregidos, en disputa e incompletos; "Retardos" y "Tiempo extra registrado". Una cifra sin fuente dice "Sin dato", "Aún no se calculan" o "Aún no se registra", nunca 0. Las horas en revisión y en disputa van en una nota ("puede cambiar"). Siguen la leyenda de D54 (`notices`; un aviso desconocido se omite) y "Cifras al dd/mm/aaaa a las hh:mm" en la zona de referencia de los días mostrados.
- **Semana.** La tabla de 22b (`WorkdayDaysTable`) con los días de la semana hasta hoy: la fecha con enlace al día, la entrada y la salida (toda hora estimada dice "(estimada)", RN-007, D50), lo trabajado y el estado, con los badges de RN-031 y el tipo de día.
- **Mes.** Un calendario (`table` con `caption`; encabezados de columna con el nombre completo del día para el lector de pantalla). Las semanas empiezan en el primer día de la semana de la empresa. Cada día lleva un icono por prioridad: En disputa > Incompleta > En revisión > Corregido > En curso > Jornada calculada; un día sin jornada lleva "Sin jornada calculada". Nunca solo color: el nombre del día dice todas sus banderas ("Jueves 10 de diciembre de 2026: Corregido, En disputa"). Los días por venir no tienen icono ni enlace; hoy lleva borde y `aria-current="date"`. La leyenda muestra todos los iconos. "Ver como lista" cambia a la tabla y se anuncia (`aria-live`).
- **Sin `Report.View`** sobre sí mismo: el mes como lista, sin "Semana | Mes" ni resumen, como en 22b; no se pide `/me/summary`.
- **Errores.**
  - Si el primer día de la semana no se puede leer, el mes se muestra como lista y la semana dice "No pudimos saber en qué día empieza la semana en tu empresa." con "Reintentar".
  - Si falla el resumen, muestra el error estándar con su código de soporte y "Reintentar"; los días siguen.
  - Un 401 de cualquiera de las lecturas deja solo el título y "Tu sesión terminó" con "Volver a entrar" (la entrada simple con `returnUrl`, el patrón de 22e-1). No muestra "Reintentar", navegador ni modo, para no volver a leer.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El mes abre por omisión** (la ruta y el paso de Playwright de 22b y 22e-1 lo esperan); la semana abre con `?semana=`. `PREGUNTA ABIERTA` 16.
- `SUPUESTO:` **El primer día de la semana sale del resumen de hoy** (`weekStart` de `/me/summary` por semana, el `week_start_day` de RN-006), nunca de una constante. El vigente hoy sirve para todas las semanas del historial, como en UX-055. `PREGUNTA ABIERTA` 19.
- `SUPUESTO:` **"Corregido" con ambos valores, quién y cuándo está a un clic.** La fila de la semana dice "Corregido" (y "En disputa") y lleva al día, que los muestra (22a-2, 22b). No se usa `/me/corrections`. Ver la `PREGUNTA ABIERTA` 17: por ella, RF-MAR-013 no se registra en `tools/gates/implemented-rf.txt` y las pruebas no llevan `CA`.
- `SUPUESTO:` **Sin "Descargar mi registro (PDF)".** La constancia no existe todavía (27e-1, 27f con D62, 27g-2), y no se muestra un botón que no hace nada.
- `SUPUESTO:` **"Retardo" y "Vacaciones" no aparecen en las filas.** No tienen fuente todavía (BLK-F2-005 y el bloque de vacaciones); el resumen ya dice que los retardos aún no se calculan.
- `SUPUESTO:` **El estado vacío de la semana** dice "No hay jornadas calculadas en esta semana." (como el del mes de 22b), no el "No hay registros esta semana." de 09, porque una semana puede tener registros cuya jornada aún no se calcula. Propuesta 14 de §10.
- `SUPUESTO:` **"Cifras al …"** va en la zona de referencia de los días mostrados (05 §2.4), o en la de referencia por omisión si el periodo no tiene días.
- `SUPUESTO:` **Celdas del calendario a 360 px:** miden ≈ 46 px de ancho por 48 px de alto, porque siete columnas de 48 px no caben con los márgenes de 16 px. Están por encima de los 24 px de WCAG 2.5.8. Propuesta 17 de §10.
- `SUPUESTO:` **El 401 de `WorkdaysFailure`** antes mostraba el error con "Reintentar". Ahora dice "Tu sesión terminó" también en UX-021 y UX-055, que comparten el componente.
- **Sin límite inferior propio** de navegación (solo el de las fechas válidas, de 2000 a 2099). Ver la `PREGUNTA ABIERTA` 18.

### `PREGUNTA ABIERTA`

Siguen la numeración de §8.

16. **Vista por omisión.** 09 UX-020 pone "Semana | Mes" sin decir cuál abre. ¿El mes (lo construido, como 22b) o la semana en curso? Propuesta 14 de §10.
17. **RF-MAR-013 CA1 en la semana.** CA1 pide, para una semana con un día corregido, el indicador "corregido", ambos valores, quién y cuándo. Hoy la fila tiene el indicador, y el día (UX-021) tiene los valores, quién y cuándo, a un clic.
    - ¿Basta así, o van en la fila? Si van en la fila, `GET /me/workdays` tendría que traer las correcciones de cada día (un cambio de backend y de 07, fuera de esta parte), o la página tendría que leer el detalle de cada día de la semana.
    - Propuesta 15 de §10. Hasta la respuesta, RF-MAR-013 CA1 no se acredita.
18. **Límite de navegación.** UX-020 pide navegar "hasta el inicio de la relación laboral", y ninguna lectura del trabajador da esa fecha. ¿Se agrega a `GET /me` o al resumen? Mientras tanto, un periodo anterior al ingreso dice "No hay jornadas calculadas…". Propuesta 16 de §10.
19. **Primer día de la semana sin un reporte.** La web lo toma de `/me/summary`, que necesita `Report.View` y una lectura más al abrir. ¿Se agrega `weekStartDay` a `GET /me` o a la sesión? Propuesta 16 de §10.

### Pruebas

`apps/web/src/pages/workdays/workdays.test.ts`: 9 nuevas, y `myWeekPath` y el 401 de `failureOf` en las existentes.
- "the views of the history" (2): `historyViewOf` y `historySearchOf`.
- "the calendar of the month" (5): `calendarOf` desde lunes, desde domingo y en febrero; `weekdaysFrom`; `dayMarkOf` y `dayStateText`; `dayKindChipOf`; `calendarDayText`.
- "the figures of the summary" (2): `countOfMetric` y `signedDuration`.

`apps/web/src/pages/workdays/MyHistory.test.tsx` (nuevo): 16, contra un API falso de la sesión, `/me/workdays`, `/me/workdays/{workdayDate}` y `/me/summary`.
- Mes: el calendario desde lunes (lecturas, encabezados, semanas, nombres, iconos, días sin jornada y por venir, leyenda) y desde domingo; la lista alternativa con "(estimada)" y su anuncio; el mes sin el primer día de la semana.
- Resumen: las cifras, "−7 h 50 min", retardos y extra sin fuente, notas, avisos, "Cifras al …" y ningún "Falta"; "Sin dato"; el periodo sin días; el error con código de soporte.
- Semana: lecturas, filas, resumen, navegación y vuelta al mes; una semana de la dirección desde domingo; una semana por venir; el fallo del primer día de la semana.
- Sesión y permisos: el 401 en la lista y en el día, la sesión sin `Report.View` y la ausencia del botón del PDF.

`vitest run src/pages/workdays` pasó de 49 a 74 pruebas. La web completa: 86 archivos y 1792 pruebas.

**axe en Vitest:** el repositorio no lo usa, así que no se agregó.

**axe manual:** se corrió `@axe-core/playwright` 4.14.1 con Chrome, con las etiquetas WCAG 2.2 AA de `tests/e2e/support/axe.ts` y todas las severidades.
- Contra el servidor de Vite en un puerto libre, con el API simulado con `page.route`.
- Cinco estados (mes como calendario, mes como lista, semana, mes vacío y sesión terminada), a 360 y 1280 px.
- La primera pasada encontró `label-content-name-mismatch` (WCAG 2.5.3, *serious*) en los días 7, 8 y 9: "7" no es una palabra de "Lunes 07/12/2026: …". Se corrigió con `calendarDayText` ("Lunes 7 de diciembre de 2026: …").
- La segunda pasada: 0 hallazgos y sin desplazamiento horizontal.

**Playwright E2E no se corrió en local**, porque los puertos 7180, 7280, 7380 y 14341 son de una corrida a la vez; queda para CI.
- El paso 2 de `tests/e2e/specs/web-jornada.spec.ts` no cambia y sigue valiendo: `/me/workdays` con solo `from` y `to`, el `h2` del mes vacío y axe a 360 y 1280 px.
- Ahora ese axe también cubre "Semana | Mes" y el resumen real de `/me/summary`.

### Mutaciones

Cada una se aplicó sola, se corrió `vitest run src/pages/workdays` y se revirtió.

| # | Mutación | Detectada por |
|---|---|---|
| 1 | "Faltas" en lugar de "Días sin registro" en el resumen (D63) | `MyHistory.test.tsx` (1 prueba) |
| 2 | `timeText` sin "(estimada)" (RN-007, D50) | 11 pruebas (`MyHistory`, `Workdays`, `WorkdayTimeline`, `workdays`) |
| 3 | El calendario ignora el primer día de la semana (siempre lunes) | "starts the calendar on Sunday…" |
| 4 | Prioridad de los iconos: "Corregido" antes que "En disputa" | 2 pruebas (página y pura) |
| 5 | Retardos sin fuente como 0 | "says worked against scheduled…" |
| 6 | Tras un 401 sigue la navegación (`sessionEnded` siempre falso) | "says the session ended on a 401…" |
| 7 | El resumen pide hasta el fin del periodo y no hasta hoy | 2 pruebas (mes y semana) |
| 8 | La fila pierde el tipo de día ("Descanso", "Festivo") | 2 pruebas (lista del mes y semana) |
| 9 | El nombre del día con cero ("Lunes 07 de …", WCAG 2.5.3) | 2 pruebas (página y pura) |

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-020 (1) "Semana \| Mes" y (2) navegador | `MyHistoryPage` (`ModeSwitch`, `PeriodPicker`), `historyViewOf`, `historySearchOf`, `weekRange` | `MyHistory.test.tsx`: "moves to the week of today…", "opens a week of the address…", "asks nothing for a week still ahead"; `workdays.test.ts`: "the views of the history" |
| UX-020 (3) resumen; 27b-2 (§4); D54 (DD-2); D63 | `HistorySummary`, `useMySummary`, `countOfMetric`, `signedDuration` | "says worked against scheduled…", "says \"Sin dato\"…", "says there is nothing to summarize yet…", "shows the standard error…"; "the figures of the summary" |
| UX-020 (4) fila por día con badges; RN-031 | `WorkdayDaysTable` (22b), `DayCells`, `dayKindChipOf` | "moves to the week of today…", "offers the alternative list…"; "names a day that is not a working one…" |
| UX-020 (5) calendario, leyenda y lista alternativa (A11y, 09 §8.2, WCAG 2.5.3); RN-006 (`week_start_day`) | `MonthCalendar`, `calendarOf`, `weekdaysFrom`, `dayMarkOf`, `dayStateText`, `calendarDayText`, `useMyWeekStart` | "shows the month as a calendar…", "starts the calendar on Sunday…", "offers the alternative list…", "shows the month as its list alone…", "says it cannot tell the first day of the week…"; "the calendar of the month" |
| RN-007, D50 (ninguna hora estimada como certificada) | `timeText` (22b), sin cambios | "offers the alternative list… every estimated time as estimated", "moves to the week of today…" |
| RF-MAR-013 CA1 (parcial: el indicador en la semana y el enlace al día) | `WorkdayDaysTable`, `myDayPath` | "moves to the week of today…" (el 10, con "Corregido" y "En disputa", lleva a `/mi/historial/2026-12-10`) |
| 05 §8.5 (`Report.View` propio para el resumen; la UI no es la barrera) | `MY_SUMMARY_PERMISSION` | "is the month as a list without Report.View…" |
| 401 (el patrón de 22e-1) | `SessionEndedNotice`, `WorkdaysFailure`, `failureOf` | "says the session ended on a 401…", "…of a day (UX-021)…"; `failureOf` en `workdays.test.ts` |

### Cambios a docs propuestos de la parte

Los puntos 14 a 17 de §10.

### Rollback

Revertir los commits de la parte. No hay backend, esquema, migraciones, contrato, permisos ni paquetes que deshacer. Con eso, `/mi/historial` vuelve al mes como lista de 22b, y UX-021 y UX-055 vuelven al error con "Reintentar" ante un 401.

### Verificación local

Con Node 24 y `pnpm install --frozen-lockfile`; sin .NET, porque no hay cambios de backend.

| Comando | Resultado |
|---|---|
| `pnpm -r typecheck` | OK |
| `pnpm -r lint` | OK (0 advertencias) |
| `pnpm -r test` | OK: web con 86 archivos y 1792 pruebas, i18n con 12 y ui-web con 64. Una corrida en paralelo tuvo una prueba de `ui-web` que tardó de más por la carga; ese paquete no cambia, y sola y en serie pasa |
| `pnpm run format:check` | OK |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-027] Historial por semana y mes en la web (27g-1)"` | OK |
| `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` | OK: TST-090 con 25 RF, TST-093 con 24 requisitos, sin paquetes prohibidos |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | OK, 0 migraciones nuevas |

## 7. Privacidad y aislamiento (para todas las partes)

Lo conservador, como `SUPUESTO:` de bloque, revisable por el dueño:

1. **El trabajador solo ve lo suyo.** Las rutas `/me/*` toman al trabajador de la sesión (alcance propio, `S`), nunca de la ruta ni del cuerpo. RH pide la constancia de otro solo dentro de su alcance (`IEmployeeScopeFilter`), también si ya se dio de baja; fuera de él, 404 (SEC-003). La autorización es del backend y de RLS; la UI nunca es la barrera.
2. **La constancia lleva solo lo que piden NRM-008, PRV-017 y REP-002:** razón social, RFC, registro patronal, centro, número y nombre del trabajador, y por jornada sus marcajes (tipo, hora local y de referencia con desplazamiento, canal, método, resultado legible de la verificación como "Dentro de la zona, 40 m", estado y folio), correcciones con su estado y totales; folio, código y cabeza de la cadena al corte. **Nunca** coordenadas exactas, selfies, IP, puntajes ni el detalle de las señales de riesgo: el trabajador ve su ubicación capturada en el detalle del marcaje (PRV-017, `GET /punches/{id}/location`), no en un documento pensado para entregarse a terceros.
3. **Nada personal en logs, telemetría, eventos ni bitácora técnica:** `ExportRequestedV1` y `ExportCompletedV1` llevan solo ids; la entrada `ExportRequested` de la bitácora lleva ids y fechas; los nombres y los marcajes solo van en el archivo.
4. **Enlaces y archivos:** los de 29i, sin cambios: token HMAC de ≤ 24 h ligado a usuario, tenant y archivo, más la sesión del mismo usuario, `Cache-Control: no-store`, `ExportDownloaded`; blobs con prefijo `{tenantId}/` y nombre UUID sin datos personales (05 §13.5); el archivo vive 7 días.
5. **El código de verificación no revela nada personal:** `/verify` responde tipo, fecha de generación, razón social (o "Patrón registrado" si es persona física) y número de registros; nunca el nombre, el número ni el periodo del trabajador, ni el tenant.
6. **Datos en reposo en México** (D12): el archivo en la cuenta `exports` de Mexico Central; el PDF se genera en el Worker, sin servicios externos.

## 8. `SUPUESTO:` y `PREGUNTA ABIERTA` del bloque

Los de la parte 27a están en §3, los de la 27b-2 en §4, los de la 27c en §5, los de la 27g-1 en §6 (sus `PREGUNTA ABIERTA` siguen la numeración de esta lista, de la 16 a la 19) y los de la 27c-2 en §12 (`PA-027-20` a `PA-027-22`, que siguen la misma numeración).

1. **`GET /me/workdays?from=&to=`.** 10 da API-Me (`/me/workdays`) a BLK-F1-022; 07 traza la lista a RF-MAR-013 (este bloque) y el día (`/me/workdays/{workdayDate}`) a RF-COR-007 y UX-021 (BLK-F1-022). `SUPUESTO:` este bloque construye la lista y BLK-F1-022 el día; el que llegue primero deja la lectura de Attendance que el otro reutiliza. Llegó primero BLK-F1-022: 22a (#447) construyó la lista con `Punch.ViewOwn` (PA-022-2) y 27g-1 la reutiliza (§6). `PREGUNTA ABIERTA:` ¿se aprueba el reparto?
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
15. **RF-MAR-012 CA2.** `SUPUESTO:` 27c (§5) prueba el comprobante vigente y 27c-2 (§12) el aviso de las dos transiciones; RF-MAR-012 se registra en `implemented-rf.txt` en 27i, con CA1. `PREGUNTA ABIERTA:` `PA-027-20` a `PA-027-22` (§12).

## 9. En espera, y por qué

- **PDF de la constancia y su código (27f):** D62. El dueño decide la licencia (QuestPDF Community solo si Jornada cumple sus requisitos exactos vigentes; si no, la adquiere); no se asume elegibilidad. Hasta entonces RF-MAR-014 CA1 no se acredita.
- **Aviso de "constancia lista" (UX-042):** BLK-F1-021 (en web, sin push, D60). El aviso del cambio de estado (RF-MAR-012 CA2) lo hizo 27c-2 (§12); la push espera D60.
- **Caché offline de 31 días y pantallas de la app (27h, RF-MAR-013 CA2):** BLK-F1-014 y los bloques de la app (D60).
- **Retardos, extra y ausencias en el resumen (27b-2):** BLK-F2-005, BLK-F2-011 (P0, D54) y BLK-F2-010; mientras, la leyenda de D54.
- **"Descargar mi registro (PDF)" de UX-020 (27g-1):** la constancia (27e-1, 27f con D62) y su sección de UX-042 (27g-2); el botón se agrega con ellas.
- **"Retardo" y "Vacaciones" en las filas de UX-020 (27g-1):** BLK-F2-005 y el bloque de vacaciones; la API no los da todavía.
- **Sección ARCO de UX-043:** BLK-F1-033 (D56).
- **Constancias de vacaciones de UX-042:** su bloque de vacaciones (O3); no son de este bloque.

## 10. Cambios a docs propuestos (para un PR de documentación del dueño)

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
11. **07 API-Me `GET /me/summary` y API-Reports `GET /me/reports/summary`:** el esquema de la respuesta (`MySummaryView` de 27b-2), los límites del rango (≤ 31 días por semana, ≤ 12 meses por mes, fechas de 2000 a 2099) y el `400 ValidationFailed` (la `PREGUNTA ABIERTA` 1 de §4).
12. **07 §2.3 y API-Me:** los roles de `/me/summary`: 07 dice "EMP" y `Report.View` publica en `x-roles` todos los roles que lo tienen (la `PREGUNTA ABIERTA` 2 de §4).
13. **04 §5 (fila "Trabajador") y 09 UX-020:** "faltas" se lee "Sin registro" mientras no existan las ausencias (D63), y los días en revisión se cuentan por día, no como el `%EnRevisión` de marcajes de MET-041 (la `PREGUNTA ABIERTA` 3 de §4).
14. **09 UX-020 (vista por omisión y textos):** cuál abre, mes o semana (la 16); el estado vacío de la semana "No hay jornadas calculadas en esta semana." en lugar de "No hay registros esta semana." (una semana puede tener registros sin jornada calculada todavía); y "Retardos: Aún no se calculan" y "Tiempo extra registrado: Aún no se registra" mientras no existan sus fuentes, junto a la 13.
15. **02 RF-MAR-013 CA1 y 09 UX-020:** si "ambos valores, quién y cuándo" van en la fila de la semana o en el día (UX-021) a un clic de ella (la 17); si van en la fila, 07 `GET /me/workdays` con las correcciones de cada día (valor original y vigente, si es estimado, quién y cuándo).
16. **07 API-Me (`GET /me` o `GET /me/summary`):** la fecha de inicio de la relación laboral, para el límite de navegación de UX-020 (la 18), y el primer día de la semana del trabajador sin pasar por un reporte (la 19).
17. **09 UX-020 (A11y):** el nombre de cada día del calendario lleva el número que muestra como palabra ("Jueves 10 de diciembre de 2026: Corregido, En disputa"), por WCAG 2.5.3, y el tamaño de las celdas a 360 px (≈ 46 px de ancho, 48 px de alto) frente a la meta de 48 px de 09.

## 11. Trazabilidad del bloque (plan)

| Origen | Parte |
|---|---|
| RF-MAR-012 CA1 (folio, hora, método, estado, huella; RH busca por folio) | Ya cubierto por BLK-F1-006 (6f-2, 6f-3); se acredita en 27i junto con CA2 |
| RF-MAR-012 CA2 (estado actualizado y notificación) | 27c (§5: el comprobante y `/me/punches`); la notificación: BLK-F1-021 (21e-2, N-12 validado) y 27c-2 (§12, N-12 invalidado) |
| RF-MAR-013 CA1 (semana con un día corregido: indicador, ambos valores, quién y cuándo) | 27b-1 (BLK-F1-022 22a), 27b-2 (§4: el resumen con los días corregidos), 27g-1 (§6: el indicador en la semana; ambos valores, quién y cuándo en UX-021 de BLK-F1-022) |
| RF-MAR-013 CA2 (31 días sin conexión) | 27h (BLK-F1-014) |
| RF-MAR-014 CA1 (PDF con todas las jornadas y código válido) | 27d, 27e-1, 27f (D62) |
| RF-MAR-014 CA2 (más de 12 meses: dividirlo) | 27a (regla), 27e-1 (de punta a punta), 27g-2 (formulario) |
| RF-MAR-014 (extrabajador por RH), RF-ADM-015 (oferta en la baja) | 27e-2 |
| NRM-008 (vista y archivo con los mismos datos que la autoridad) | 27b, 27d, 27e-1 |
| PRV-017 (consultar y descargar PDF/CSV; < 10 s para 12 meses) | 27b, 27e-1, 27f, 27i |
| UX-020, UX-042, UX-043 | 27g-1 (§6), 27g-2, 27g-3 (web); 27h (app) |
| `ENT-ExportJob` (`EmployeeCertificate`) | 27e-1, 27e-2 |
| `ENT-PublicVerificationRecord` (`EmployeeCertificate`) | 27f |
| API-Me (`/me/workdays`, `/me/summary`, `/me/documents`, `/me/certificates`, `/me/data`), API-Reports (`/me/reports/summary`) | 27b-1 (BLK-F1-022 22a), 27b-2, 27e-1, 27g-1 (lee `/me/workdays` y `/me/summary`), 27g-2, 27g-3 |
| API-Punches (comprobante vigente) | 27c (§5) |
| API-Exports (`/employees/{employeeId}/certificates`, el tipo `EmployeeCertificate` en las lecturas y descargas existentes) | 27e-1, 27e-2 |

## 12. Parte 27c-2: aviso del cambio de estado del comprobante (RF-MAR-012 CA2)

La parte de la notificación de RF-MAR-012 CA2 («Dado un marcaje que pasa de `UnderReview` a `Valid` o `Invalidated`, entonces el comprobante refleja el nuevo estado y el trabajador recibe una notificación»). 27c (§5) ya probó el comprobante; esta parte agrega el aviso de la invalidación, que faltaba, y prueba de punta a punta las dos transiciones: la acción en la API, el *outbox*, el consumidor de Notifications en el *worker* y el centro del trabajador (`GET /me/notifications`, UX-040).

### Brecha

| Pregunta | Respuesta (antes de esta parte) |
|---|---|
| ¿El comprobante refleja `Invalidated`? | Sí. `GET /punches/{punchId}/receipt` y `GET /me/punches` leen `time.PunchView`, que actualizan la revisión y la corrección aceptada (27c, §5); la web lo pinta con la insignia «invalid» (`PunchReceipt.tsx`). |
| ¿Cómo llega un marcaje a `Invalidated`? | Solo por una corrección `InvalidatePunch` (RN-170: validar es revisión; invalidar es corrección). RN-180: `UnderReview` o `Valid` → `Invalidated` cuando la corrección queda `Accepted` (el trabajador acepta la propuesta del empleador, RN-161, o el aprobador aprueba la solicitud del trabajador, RN-187) o `EmployerResolved` (RN-164). TimeTracking publica `PunchStatusChangedV1` con `Reason = InvalidatedByCorrection` en los tres casos; el evento no dice cuál fue (07 §5.2 no enumera `reason`). |
| ¿Qué aviso recibía el trabajador? | N-07 al **proponer** la corrección (no al invalidarse), N-10 si RH la resolvió sin su acuerdo, y **nada** cuando el marcaje quedaba `Invalidated` porque él aceptó o porque se aprobó su solicitud: N-12 era solo la validación (`SUPUESTO` de BLK-F1-021 21e-2) y N-05 (solicitud resuelta) no está en el catálogo de F1. |
| ¿Hay un código de 09 §7.2 para un marcaje invalidado? | No uno propio. N-12 es «Marcaje revisado (validado o propuesta de invalidar)» → trabajador, push e in-app, «Tu registro fue revisado». La propuesta ya la cubre N-07 (21e-1), y CA2 pide el aviso cuando el estado cambia, no cuando se propone. |

Se pudo hacer sin tocar documentos normativos: 09 da el código (N-12), el destinatario, los canales y el texto visible; lo no resuelto queda como `PREGUNTA ABIERTA`.

### Qué se construyó

| Qué | Dónde | Cómo |
|---|---|---|
| Evento N-12 invalidado | `Notifications/Domain/Templating/NotificationEventDefinition.cs` (`NotificationEventCode.PunchInvalidated`), `Templates/NotificationCatalog.cs` (`PunchInvalidated`) | Un evento propio con el id de catálogo `N-12` (como el N-14 escalado comparte `N-14`): mismos canales (push e in-app; correo como caída), mismo texto visible («Tu registro fue revisado»), no obligatorio, no crítico. In-app: «Registro revisado» / «Uno de tus registros que estaba en revisión quedó como invalidado: ya no cuenta en tu jornada y su comprobante se conserva con ese estado.» Sin variables (el evento no trae tipo, fecha ni motivo, `PA-021-5`); enlace `/mi` (`PA-021-16`). |
| Cuándo avisa | `Events/PunchNotifications.cs` (`NotifiesInvalidation`, `Invalidated`) | Solo `UnderReview` → `Invalidated` por `InvalidatedByCorrection`. Uno por hecho: el id es el de 21e-2 (tenant, evento, marcaje, usuario, `OccurredAt`), distinto del de la validación por el código del evento. |
| Consumidor | `Events/RecordConsumers.cs` (`PunchReviewedConsumer`) | El mismo consumidor de `PunchStatusChangedV1` escribe N-12 validado o N-12 invalidado; cualquier otro cambio no pregunta por nadie ni escribe nada. Sin destinatario, el log dice el código del evento y el motivo, sin ids ni fechas (D26). |
| Asunto, acceso ARCO | `Domain/NotificationSubject.cs` (`Punch`), `Retention/NotificationAccess.cs` (sobre el propio registro: `true`) | Como N-12. |
| Migración (*expand*) | `Persistence/Migrations/20261223024247_NotificationPunchInvalidated.cs` | Generada con `dotnet ef migrations add NotificationPunchInvalidated --project src/Modules/Notifications/Jornada.Modules.Notifications --startup-project tests/Jornada.IntegrationTests --context NotificationsDbContext --configuration Release` y hecha `internal`. Solo ensancha `CK_Notification_EventCode`, `_IsCritical`, `_Subject` y `_TitleKey` para `PunchInvalidated` / `PunchInvalidated.v1`: toda fila que escribe el código N-1 sigue pasando. |
| Web | `apps/web/src/pages/notifications/notifications.ts` | Icono `CircleX` para `PunchInvalidated` en el centro (UX-040: «icono por tipo»); sin él mostraría la campana. Sin cambios de OpenAPI ni del cliente: el centro ya entrega `eventCode`, título y cuerpo. |

### Pruebas

| Prueba | Qué prueba |
|---|---|
| `tests/Jornada.IntegrationTests/PunchReceiptStatusTests.cs`, `RF_MAR_012_…_say_valid_once_HR_validates_a_punch_under_review` | Además de 27c: el *worker* entrega el *outbox* y el trabajador lee en su centro una N-12 `PunchReviewed` sobre ese marcaje, sin leer, con «Uno de tus registros fue revisado y quedó como válido.», enlace `/mi`, y su push y su correo `Skipped` (D58, D60). |
| `PunchReceiptStatusTests.RF_MAR_012_…_say_invalidated_once_the_worker_accepts_the_invalidation_of_a_punch_under_review` | Además de 27c: la N-12 `PunchInvalidated` sobre ese marcaje con su texto, enlace y entregas `Skipped`, junto a la N-07 de la propuesta que respondió. |
| `tests/Jornada.Modules.Notifications.Tests/Events/RecordNotificationsTests.cs` (`Only_a_punch_under_review_invalidated_by_a_correction_…`, `RF_MAR_012_an_invalidation_of_a_punch_under_review_reaches_the_worker_…`, TST-075 de N-12) | La tabla completa origen × destino × motivo; el borrador (definición, asunto, *payload* `{}`, texto, enlace, canales, id estable y distinto del de la validación); ni la push ni el correo llevan valores. |
| `RecordConsumersTests.cs` (`Consumers` con «N-12 invalidado», `A_change_of_status_other_than_…`, `N12_a_validation_and_an_invalidation_…`, `N12_without_a_recipient_the_log_names_…`) | Una por mensaje, por tenant, ninguna sin destinatario y un log sin ids; ningún otro cambio de estado escribe. |
| `Templates/NotificationCatalogTests.cs` | Canales, banderas y textos de 09 para la nueva fila; el orden del catálogo; TST-075 sobre 16 plantillas. |
| `apps/web/src/pages/notifications/notifications.test.ts` | El icono de `PunchInvalidated`. |

### Mutaciones

Cada mutación se aplicó a mano, se corrió la suite y se revirtió.

| Mutación | La mata |
|---|---|
| `NotifiesInvalidation` sin la condición de origen (`From == UnderReview`) | `Only_a_punch_under_review_invalidated_by_a_correction_…` |
| `NotifiesInvalidation` sin la condición de motivo | la misma |
| El consumidor ignora la invalidación (`if (!validated)`) | 4 pruebas de `RecordConsumersTests` y `PunchReceiptStatusTests.…_say_invalidated_…` (integración) |
| El consumidor escribe el borrador de la validación para la invalidación | 3 pruebas de `RecordConsumersTests` |
| El log sin destinatario nombra siempre `PunchReviewed` | `N12_without_a_recipient_the_log_names_the_event_that_was_not_created` |
| `Invalidated` usa la definición de N-12 validado | `RF_MAR_012_an_invalidation_…` y `N12_a_validation_and_an_invalidation_…` |

### Decisiones, `SUPUESTO:` y `PREGUNTA ABIERTA`

- `PA-027-20` (`PREGUNTA ABIERTA`): **el aviso de la invalidación es N-12, como evento propio, al cambiar el estado.** 09 §7.2 N-12 dice «validado o propuesta de invalidar» y 02 RF-MAR-012 CA2 pide el aviso cuando el marcaje pasa a `Invalidated`. `SUPUESTO:` se avisa al cambiar el estado (lo que pide CA2, de mayor precedencia que 09), con el código de N-12, porque la propuesta ya llega como N-07. Es un evento propio y no una versión 2 de la plantilla de N-12 porque el texto dice otra cosa y `NotificationCatalog.For` admite una sola plantilla por evento. Opciones para el dueño: (a) lo construido; (b) que N-07 y N-10 cuenten como el aviso de CA2 (la aceptación del propio trabajador quedaría sin aviso) y quitar esto; (c) otro código en 09 §7.2.
- `PA-027-21` (`PREGUNTA ABIERTA`): **un marcaje `Valid` invalidado por una corrección no avisa con N-12.** `SUPUESTO:` CA2 habla de un marcaje que sale de `UnderReview` y N-12 es el resultado de una revisión; el trabajador ya participó en esa corrección (N-07, o N-10 si RH la resolvió). ¿Debe avisar también?
- `PA-027-22` (`PREGUNTA ABIERTA`): **un marcaje en revisión que RH invalida con `EmployerResolved` recibe dos avisos**: N-10 (cambio aplicado sin acuerdo, en disputa) y N-12 invalidado (el estado del marcaje). `PunchStatusChangedV1` no distingue `Accepted` de `EmployerResolved` (`InvalidatedByCorrection` en ambos), y Notifications no puede preguntarle a TimeTracking (05 §3.4). `SUPUESTO:` se aceptan los dos, porque dicen hechos distintos y es lo conservador (nadie se queda sin saber). Opciones: (a) así; (b) un motivo nuevo en el evento para el caso de RH (cambio de contrato, 07 §5.2) y suprimir N-12 ahí.
- `SUPUESTO:` **el trabajador que aceptó la invalidación también recibe el aviso**: CA2 no distingue quién causó el cambio, y el aviso confirma que la corrección ya se aplicó (puede pasar tiempo entre la aceptación y la entrega del evento).
- `SUPUESTO:` **mismos canales, banderas y texto visible que N-12** (09 §7.2: push e in-app, no obligatoria, diferible, «Tu registro fue revisado»); el texto in-app es genérico y el detalle (el comprobante con su estado y la corrección) está tras el enlace (`PA-021-5`, `PA-021-16`).

### Registro en los gates

**No se acredita RF-MAR-012** en `tools/gates/implemented-rf.txt`, y las pruebas siguen sin `CA` en el nombre (§5, §8 punto 15):

- El registro es por RF y pide **todos** sus CA; la acreditación de RF-MAR-012 está planeada para 27i (§2, §11), junto con CA1, cuyas pruebas no llevan `CA1` en el nombre.
- La app no muestra todavía el comprobante ni recibe el aviso (el comprobante provisional que se actualiza al sincronizar, RF-MAR-012, y las push esperan BLK-F1-011 a BLK-F1-014, D60); en la web el aviso llega in-app y el correo de caída está apagado (D58).
- `PA-027-20` a `PA-027-22` deciden si este aviso es el que pide CA2.

### Cambios a docs propuestos de la parte

1. **09 §7.2 N-12:** «Marcaje revisado (validado o invalidado)», con el texto in-app de la invalidación, y decir si la propuesta de invalidar avisa con N-07 o con N-12 (`PA-027-20`).
2. **03 RN-180:** la columna «Efectos» de la fila `InvalidatePunch` → `Invalidated` con «Notif. al trabajador; comprobante actualizado», como la de «Validar» (`PA-027-20`, `PA-027-21`).
3. **07 §5.2 `PunchStatusChangedV1`:** enumerar `reason` y, si el dueño elige (b) en `PA-027-22`, distinguir la invalidación resuelta por RH.

### Rollback

Revertir el PR. La migración solo ensancha los `CHECK`; su `Down` los vuelve a estrechar y falla si ya hay filas de `PunchInvalidated` en `notif.Notification`: antes de bajarla se borran esas notificaciones (avisos de 90 días, sin valor probatorio; la corrección y el comprobante siguen en TimeTracking).

### Verificación local

Con el SDK de `global.json` en Linux y Docker (Testcontainers):

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | 0 advertencias, 0 errores; `openapi/v1.json` sin cambios |
| `dotnet test --project tests/Jornada.Modules.Notifications.Tests -c Release --no-build` | 441/441 |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` / `Jornada.Repo.Tests` | 241/241 / 42/42 |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class "*.PunchReceiptStatusTests" --filter-class "*.PunchAndAgreementNotificationsTests" --filter-class "*.NotificationSchemaTests" --filter-class "*.MigrationsModelTests" --filter-class "*.NotificationCenterTests" --filter-class "*.CorrectionNotificationsTests" --filter-class "*.PunchReadTests" --filter-class "*.CorrectionAcceptanceTests"` | 52/52 |
| `pnpm --filter web exec vitest run src/pages/notifications`, `pnpm --filter web typecheck`, `pnpm --filter web lint`, `pnpm run format:check` | 47/47, OK, OK, OK |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include <archivos tocados>` | sin cambios |
| `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py` | OK (TST-090 con 25 RF, TST-093 con 24 requisitos, sin paquetes prohibidos) |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | OK |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-027] Notificar el cambio de estado del comprobante (RF-MAR-012 CA2)"` | OK |

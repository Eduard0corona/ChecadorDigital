# BLK-F1-032 — Reportes básicos y tableros del día (Reporting)

> **Estado (19-dic-2026):** cerrado parcialmente por D54 (resolución del dueño del 10-dic-2026, ratificada con [#333](https://github.com/Eduard0corona/ChecadorDigital/pull/333)); parte 32h (el cierre, §15) fusionada en [#372](https://github.com/Eduard0corona/ChecadorDigital/pull/372), sus tres MINOR en [#374](https://github.com/Eduard0corona/ChecadorDigital/pull/374), el MINOR 4901429229 de #374 en [#380](https://github.com/Eduard0corona/ChecadorDigital/pull/380) y el MINOR 4901677040 de #380 (un `<summary>` repetido sobre `MatrixCsvLine`) en [#389](https://github.com/Eduard0corona/ChecadorDigital/pull/389). La exportación asíncrona, la parte pendiente del bloque (D54), va en dos: la parte 32i-1 (§16) en el PR [#426](https://github.com/Eduard0corona/ChecadorDigital/pull/426), con `POST /exports/reports`, su generación en la cola `exports` y su descarga con el alcance revalidado, y la parte 32i-2 (§17) fusionada en [#430](https://github.com/Eduard0corona/ChecadorDigital/pull/430), con el botón en el reporte, los reportes en UX-113 y N-29 en el catálogo de notificaciones, sin consumidor; sus dos MINOR van en la parte 32i-3 (§18), fusionada en [#432](https://github.com/Eduard0corona/ChecadorDigital/pull/432). La parte 32j-1 (§19), el XLSX de los reportes en segundo plano (`POST /exports/reports` con `format=xlsx`), con cada celda de su tipo y las mismas líneas, columnas y totales que el CSV, fusionada en [#494](https://github.com/Eduard0corona/ChecadorDigital/pull/494) (`66bed52`); la exportación síncrona sigue solo en CSV, como pide 07. En este PR: la parte 32j-2 (§20), "Generar en segundo plano" ofrece CSV o XLSX. Quedan pendientes, y adónde van: RF-REP-001 CA1 (retardo avisado, BLK-F2-005), RF-REP-006 CA1 (horas extra autorizadas, BLK-F2-011) y RF-REP-012 CA1 (el aviso web N-29, que espera la PREGUNTA ABIERTA 9, §17), sin acreditar ni registrar; RNF-011, pendiente (TST-103 con k6, BLK-F3-003); el PDF de los reportes (29h-2, D62); el encabezado de 04 §4.0 en el XLSX (preguntas 12 a 15, §19) y el XLSX de un reporte pequeño (pregunta 16, §20); `ExecutiveViewer` y la parte 32f (BLK-F3-003, D55); API-Timesheets (BLK-F1-028, DD-4). Historia: parte 32a (núcleo puro de métricas, §1) fusionada en [#316](https://github.com/Eduard0corona/ChecadorDigital/pull/316); parte 32b-1 (día de asistencia con jefe, horario y convenio, §2) fusionada en [#317](https://github.com/Eduard0corona/ChecadorDigital/pull/317); parte 32b-2 (conteos de marcajes y presencia viva, §3) fusionada en [#318](https://github.com/Eduard0corona/ChecadorDigital/pull/318); parte 32b-3 (columnas nuevas del hecho diario, §4) fusionada en [#319](https://github.com/Eduard0corona/ChecadorDigital/pull/319); parte 32c-1 (tablero del día, §5) fusionada en [#320](https://github.com/Eduard0corona/ChecadorDigital/pull/320); parte 32c-2 (Mi equipo hoy, §6) fusionada en [#321](https://github.com/Eduard0corona/ChecadorDigital/pull/321); parte 32d-1 (reportes en pantalla, §7) fusionada en [#322](https://github.com/Eduard0corona/ChecadorDigital/pull/322); parte 32d-2 (calidad del registro y centros bajo umbral, §8) fusionada en [#324](https://github.com/Eduard0corona/ChecadorDigital/pull/324); parte 32d-1b (matriz de asistencia REP-004, §9, con los 2 MINOR de #324) fusionada en [#325](https://github.com/Eduard0corona/ChecadorDigital/pull/325); parte 32e-1 (exportación CSV de los reportes en pantalla, §10, con el MINOR de #325) fusionada en [#326](https://github.com/Eduard0corona/ChecadorDigital/pull/326); parte 32e-2 (CSV de "Mi equipo hoy", §11) fusionada en [#327](https://github.com/Eduard0corona/ChecadorDigital/pull/327); parte 32g-1 (inicio de RH con `KpiTile` y UX-070 básico, §12) fusionada en [#328](https://github.com/Eduard0corona/ChecadorDigital/pull/328); parte 32g-2 (Mi equipo hoy en la web, §13) fusionada en [#329](https://github.com/Eduard0corona/ChecadorDigital/pull/329); parte 32g-3 (reportes en la web, §14) fusionada en [#330](https://github.com/Eduard0corona/ChecadorDigital/pull/330); el MINOR 4877922726 de [#330](https://github.com/Eduard0corona/ChecadorDigital/pull/330) (el resultado de una exportación se limpia al cambiar la elección, §14) fusionado en [#331](https://github.com/Eduard0corona/ChecadorDigital/pull/331).
>
> **Corrección posterior al cierre (14-dic-2026):** `GET /team/today?date=` de ayer y su CSV `GET /team/today/export?date=` mostraban las filas de ayer con el alcance de hoy solo; ahora cruzan el alcance de hoy con la estructura de la fecha de cada fila (D54 DD-1, reglas en D63), con el mismo `ReportReach` de los reportes (§6, "Alcance de un día pasado"). No acredita ni registra ningún RF nuevo.
>
> El bloque (10 BLK-F1-032) da los reportes básicos y los tableros del día sobre el hecho diario: RF-REP-001, 003, 006, 010, 011 y 012 (parcial), D23, UX-050 (web), UX-070 básico y UX-111 básicos, con ENT-DailyEmployeeFact y ENT-WorkdayRecord y las API de 07 API-Reports, API-Team y API-Exports. Terminado cuando se cumplan los CA de esos RF, el tablero del día responda con p95 ≤ 2 s para 2,000 trabajadores sintéticos (RNF-011, escala piloto) y las fórmulas de 04 estén probadas con datos dorados (TST-091 en su parte de 032 y TST-099). Ya existen: `rep.DailyEmployeeFact` denso con su proyección, su consumidor y su barrido nocturno (BLK-F1-017 partes 17f-1…3), los permisos `Report.View` y `Team.View` sin ningún endpoint que los use, la política `Reports.min_cell_size` en el catálogo y, de BLK-F1-029, el escritor CSV con BOM. Las métricas `met/v1` que se pueden calcular con lo construido son MET-002, MET-004 (sin ausencias), MET-005 (solo los contadores con fuente), MET-017 (solo `HP`), MET-018, MET-020 (sin `JI_vencidas`), MET-041, MET-043 (solo `%JornadasCorregidas`), MET-044, MET-045, MET-058 y MET-059; las de ausencias, retardos, cumplimiento de jornada, resúmenes y latencia offline esperan a sus bloques. Plan de partes:
>
> 1. **32a — núcleo puro de métricas `met/v1`** (§1): la fila del hecho como la leen las métricas, los conjuntos de 04 §3.0, el valor de una métrica con `n_prov` y `n_disp`, una clase por familia, el tablero del día (estado por persona y orden por urgencia) y la supresión de grupos pequeños de D40. Sin esquema, entidades de EF ni endpoints.
> 2. **32b-1 — el día de asistencia con jefe, horario y convenio** (contratos): el jefe directo con vigencia y las políticas de registro en `Organization.Contracts`, la situación del convenio en `Compliance.Contracts` (solo para Attendance) y `AttendanceDay` con jefe, tipo de horario, inicio de turno, inicio esperado, tolerancia de registro y convenio.
> 3. **32b-2 — conteos de marcajes y presencia viva** (`TimeTracking.Contracts`): conteos por estado actual e inicial, invalidados y por corrección por fecha, y la presencia de hoy (estado de trabajo, primera entrada, marcajes en revisión), en lote.
> 4. **32b-3 — columnas nuevas del hecho** (migración _expand_): jefe, horario, turno, inicio esperado, convenio y conteos de marcajes en `rep.DailyEmployeeFact`, nulas y sin _backfill_; el barrido crea también las filas de `d+1`.
> 5. **32c-1 — tablero del día**: `GET /dashboards/today` con `Team.View`, política `reports`, caché de 30 s, ETag y 304.
> 6. **32c-2 — `GET /team/today` y RNF-011**: la lista por urgencia con nombres por páginas de 200 y la prueba de 2,000 trabajadores con p95 ≤ 2 s y sin N+1.
> 7. **32d-1 — `GET /reports/{reportCode}`**: filtros, alcance, asistencia (REP-004/005) y trabajado contra programado (REP-010), con `met/v1`, `n_prov` y `n_disp` en el encabezado.
> 8. **32d-2 — calidad y defendibilidad** (§8): `record-quality` (REP-019 en su parte), con los centros bajo umbral destacados y TST-099 de punta a punta; **32d-1b** — la matriz de asistencia REP-004 (§9).
> 9. **32e — exportación síncrona CSV**: **32e-1** (§10) `GET /reports/{reportCode}/export` con `Report.Export`, reautenticación, bitácora y ≤ 10,000 líneas; **32e-2** (§11) `GET /team/today/export`, el CSV de la lista del día (REP-003, la de `GET /team/today`), con `Team.Export`.
> 10. ~~**32f — `ExecutiveViewer` con agregados**~~: sale del bloque (D55, DD-5) y va a BLK-F3-003 con UX-110 y TST-081; mientras, el rol tiene alcance vacío y denegación por defecto.
> 11. **32g-1 — web: `KpiTile` y UX-070 básico** (§12): el mosaico de 09 §2.4 y el inicio de quien lee la organización, con las filas "Hoy" (`GET /dashboards/today` con ETag) y "Defendibilidad del registro" (REP-019 del mes).
> 12. **32g-2 — web: UX-050 "Mi equipo hoy"** (§13): la página de inicio del jefe en `/equipo`, con contadores que filtran la lista, turno y alcance, la lista por urgencia releída con ETag y "Exportar lista (CSV)".
> 13. **32g-3 — web: UX-111 básicos en `/reportes`** (§14): Asistencia con su matriz, horas trabajadas vs. programadas y calidad del registro, con los filtros en la dirección, filtros guardados en el navegador y "Exportar CSV".
> 14. **32h — cierre parcial** (§15, D54): TST-091 de punta a punta, registro de los RF, trazabilidad, evidencia de RNF-011 y cambios a docs consolidados.
>
> Parte pendiente del bloque (D54): `POST /exports/reports` asíncrono (`202` con `Location` → cola `exports` → Blob privado → centro de descargas → aviso web), sobre `ExportJob`, `ExportFile`, `GenerateExportJob` y `ExportRequestedV1` de BLK-F1-029 con una estrategia de reportes, en dos partes. **32i-1** (§16) está hecha: el `POST`, la generación con el alcance de ese momento y la descarga revisada contra los trabajadores del archivo (D54, D63). **32i-2** (§17) pone el botón en el reporte, los reportes en UX-113 y N-29 en el catálogo de notificaciones. Queda pendiente el consumidor N-29 de `ExportCompletedV1` (el aviso web de BLK-F1-021), y con él el crédito de RF-REP-012 CA1 (§15): espera la PREGUNTA ABIERTA 9 (§17), cómo sabe Notifications quién pidió una exportación. **32j-1** (§19) agrega el XLSX a esta exportación (la síncrona sigue en CSV, 07); el PDF espera a 29h-2 (D62).
>
> **Decisiones del dueño (D54, D55 y D63, resolución del 10-dic-2026 ratificada con [#333](https://github.com/Eduard0corona/ChecadorDigital/pull/333)).** Eran las `PREGUNTA ABIERTA` DD-1…DD-6 de este plan; quedan así:
>
> - **DD-1 (D54, reglas en D63):** quien ve los días anteriores a un traslado o a un cambio de jefe es la **intersección** del alcance de hoy con la estructura de la fecha de la fila (S6, como se construyó en 32d-1): el jefe anterior deja de ver al trasladado, el nuevo lo ve desde la fecha efectiva y RH según su alcance, nunca entre tenants.
> - **DD-2 (D54):** la asistencia y "programadas contra trabajadas" se **muestran** antes de BLK-F2-010, con la leyenda "las ausencias autorizadas aún no se registran" (el aviso `AuthorizedAbsencesNotRecorded` de la API, que la web traduce); un día programado sin marcajes es "Sin registro", nunca "Falta" (D63).
> - **DD-3 (D54):** **cierre parcial**. RF-REP-001 CA1 (BLK-F2-005), RF-REP-006 CA1 (BLK-F2-011) y RF-REP-012 CA1 (exportación asíncrona de 50,000 filas con aviso web) no se acreditan ni se registran; lo provisional se queda como se construyó: 35 presentes y 5 sin registrar, horas programadas, trabajadas y su diferencia sin declarar autorizada ninguna hora (la diferencia no son horas extra legales y la falta de autorización no borra tiempo trabajado), y CSV síncrono de hasta 10,000 líneas. Los CA originales no se reescriben.
> - **DD-4 (D54):** API-Timesheets (`GET /timesheets`) y el porcentaje de resúmenes semanales confirmados del reporte de calidad van a BLK-F1-028.
> - **DD-5 (D55):** `ExecutiveViewer` va a BLK-F3-003 (UX-110, TST-081, supresión de celdas pequeñas con `max(5, Reports.min_cell_size)`); la parte 32f sale del bloque y el rol conserva alcance vacío con denegación por defecto.
> - **DD-6 (D54):** las migraciones de `rep` se coordinan entre bloques, sin cambios incompatibles concurrentes (como 32b-3 y 32e, que no se abrieron con una migración de `rep` de 029 sin fusionar).

## 1. Núcleo puro de métricas `met/v1` (parte 32a)

Todo vive en `src/Modules/Reporting/Jornada.Modules.Reporting/Domain/` y es puro: sin EF, sin ASP.NET, sin reloj (el instante lo da quien llama) y sin logs. Ningún parámetro legal ni política es una constante: lo que una métrica necesita de las políticas llega como argumento.

| Qué | Dónde | Cómo |
|---|---|---|
| Fila del hecho | `Metrics/FactRow.cs` | Un record propio con las columnas de 04 §2.2 que leen las métricas de 032, no la entidad de EF: así las métricas nombran columnas que `rep.DailyEmployeeFact` todavía no tiene (jefe, tipo de horario, convenio, conteos de marcajes, partes 32b-1…3), y el lector de 32d decide cómo llegan. Una columna sin fuente o que una fila vieja no tiene es `null`, nunca 0. Enumeraciones propias para `DayKind`, `ScheduleKind`, `WorkMode` y `AgreementStatus` con los nombres de 04. Solo identificadores y minutos: sin nombre, hora de marcaje, lugar ni texto libre. |
| Conjuntos | `Metrics/MetricSets.cs` | `E`, `R`, `PROG`, `AUT`, `EXP`, `ATT`, `ORPH` y `TRAB` de 04 §3.0 como pertenencia de una fila (el periodo y el alcance son las filas que recibe, cada una con la estructura de su fecha); `vig(e,d)` y quién cuenta en `n_prov`. Una pertenencia que necesita una columna que la fila no tiene es `null` (desconocida). `CERR` es `EvaluationClosing`: una fecha cierra al inicio del día siguiente en su zona más `open_workday_max_hours` más `absence_detection_delay_hours`. |
| Valor de una métrica | `Metrics/MetricValue.cs` | Conteo, horas (minutos / 60) o tasa, con `n_prov` y `n_disp`. Una tasa guarda numerador y denominador, porque la tasa de varias unidades es el cociente de sus sumas (04 §1.2), nunca el promedio de sus tasas; sobre una base vacía no tiene valor ("—"). `Unavailable` es la métrica sin fuente: la UI la oculta. Nada se redondea aquí. `MetricVersion.Current` es `met/v1`. |
| Asistencia | `Metrics/AttendanceMetrics.cs` | MET-002 (`DP = \|PROG\|`), MET-004 (`TA = \|ATT ∩ EXP ∩ CERR\| / \|EXP ∩ CERR\|`), MET-058 (`TJT`, siempre ≤ `TA`) y MET-059 (huérfanos actuales con su desglose abiertos + cerrados sin resolver, su tasa sobre `ATT ∩ EXP ∩ CERR`, la vista operativa sin `CERR` y `HuérfanosResueltos` no disponible hasta 32d-2). Además, los días "Sin registro" (`EXP ∩ CERR \ ATT`), que ocupan el lugar de `UNJ ∪ PND` en la identidad de control de MET-004. MET-004, MET-058 y MET-059 usan el mismo `CERR`. |
| Trabajado contra programado | `Metrics/WorkedTimeMetrics.cs` | MET-017 `HP = Σ_PROG S_d / 60` (`HE` no disponible: necesita `X_d`) y MET-018 `HT = Σ_R W_d / 60` en todas las fechas, con `HT_prov`, `HT_disp` y `HT_porDía = HT / \|TRAB\|`. |
| Calidad y defendibilidad | `Metrics/RecordQualityMetrics.cs` | MET-020 (`JI`, `DM`, `%JI`; `JI_vencidas` no disponible hasta 17d-3), MET-041 (`NM` y las tasas por estado actual e inicial, invalidados y por corrección; `IntentosRechazados` no disponible), MET-043 (`%JornadasCorregidas`), MET-044 (`JD`, `%JD`, `MinEnDisputa`; `SinConsentimiento` no disponible hasta el hecho de correcciones) y MET-045 (al corte: `%Convenio` sobre personas, pendientes de reaceptación y sin convenio; en el periodo: `%JornadasSinConvenio` sobre `TRAB`). |
| Tablero del día | `Dashboards/PresenceClassifier.cs` | MET-005 y UX-050: el estado de cada persona (Sin registrar, Por llegar, Trabajando, En pausa, Salió, No programado hoy; ningún estado de falta), el orden por urgencia (sin registrar primero) y los contadores: programados, presentes (trabajando y en pausa), sin registrar, remotos, en revisión y la tasa de presencia. Los contadores sin bloque fuente (con retardo, avisos, ausentes justificados, de viaje, alertas) son `null`. La tolerancia de registro (`grace_in_minutes ?? reminder_in_minutes`) llega por persona desde sus políticas. |
| Supresión de grupos pequeños | `Privacy/SmallCellSuppression.cs` | D40 y 04 §8.3: toda celda con menos de `k` personas distintas se suprime, con `k = max(5, Reports.min_cell_size)` y `max(10, Reports.min_cell_size)` en salud, licencias y suspensiones; luego, mientras una fila o columna tenga exactamente una celda suprimida, se suprime también la siguiente más pequeña. Cada celda suprimida dice por qué y, si es primaria, qué `k` no alcanzó (para "< 5" o "< 10"). |

Las pruebas están en `tests/Jornada.Modules.Reporting.Tests/Metrics`, `…/Dashboards` y `…/Privacy` (54 nuevas). `LeonMarch2027Tests` (con `[Trait("TST", "TST-091")]`) calcula cada métrica sobre el ejemplo de referencia de 04 §3.0 adaptado (`FactRows.cs`: centro León, marzo de 2027, 85 trabajadores de lunes a viernes con `S_d` = 480 y el festivo del 15): `DP` = 1,870; `TA` = 1,792 / 1,870 = 95.83 % con 78 días "Sin registro" (los 60 de ausencias autorizadas de 04 más los 18 de `UNJ` y `PND`, porque sin BLK-F2-010 no hay ausencias); `TJT` = 1,785 / 1,870; 7 huérfanos (6 abiertos y 1 cerrado sin resolver) de 1,792; `HP` = 14,960 h; `HT` = 14,212 h y 7.93 h por día trabajado; 14 incompletas de 1,799 días con marcajes; 7,165 marcajes; 58 jornadas corregidas; 1 en disputa con 90 min; 80 de 85 con convenio y 66 de 1,792 jornadas sin convenio; en cada valor, su numerador, su denominador, `n_prov` y `n_disp`. TST-099 en su parte pura (`[Trait("TST", "TST-099")]`): el día con solo un `ClockOut` entra a `ATT` y a `ORPH` y no a `TRAB`; con el `ClockIn` agregado pasa a `TRAB`; con el `ClockOut` anulado sale de `ATT`; la identidad de control se mantiene en los tres casos, y los tres indicadores dejan fuera las mismas fechas abiertas. `MetricPropertiesTests` comprueba sobre 100 periodos aleatorios (con su semilla en el mensaje) `ORPH ⊆ ATT`, `ORPH ∩ TRAB = ∅`, `TRAB ∩ PROG ⊆ ATT`, `TJT ≤ TA`, que el desglose de MET-059 suma el contador y que las sumas por centro son los totales. Siete mutantes (`vig` sin `W_d`, `CERR` con `>`, `n_prov` sin los huérfanos abiertos, la tolerancia con `>=`, sin supresión complementaria, `k` de salud sin la política y la reaceptación pendiente contada como sin convenio) hacen fallar al menos una prueba cada uno.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una métrica que necesita una columna que alguna de sus filas no tiene no está disponible (`null`), nunca 0** (mismo criterio que 17f-1). Las columnas nuevas de 32b-3 llegan sin _backfill_, así que un periodo con filas viejas da "no disponible" en MET-004, MET-059, las tasas sobre `DM` (MET-020, MET-043 y MET-044), MET-041 y MET-045 hasta que el barrido las reescribe; MET-002, MET-017, MET-018 y MET-058 solo leen columnas que ya existen.
- Decisión (D54 DD-2 y D63; era `SUPUESTO:`): **Sin ausencias (BLK-F2-010), `AUT = ∅` y `EXP = PROG`**: un día programado sin marcajes es "Sin registro", nunca "Falta" (RN-124 es de BLK-F2-010; art. 47 fr. X). Los días "Sin registro" ocupan el lugar de `UNJ ∪ PND`, y la identidad de control de MET-004 queda `|EXP ∩ CERR| = |ATT ∩ EXP ∩ CERR| + Sin registro`. MET-004 va con la leyenda "las ausencias autorizadas aún no se registran", que pone el reporte (32d-1).
- `SUPUESTO:` **Sin exenciones (RN-241), `R = E`**: `IsExempt` es siempre `false` hasta su bloque; el núcleo ya lo respeta si llega.
- `SUPUESTO:` **`CERR` cierra después, nunca antes**: una fecha `d` cierra al inicio de `d + 1` en su zona más `open_workday_max_hours` más `absence_detection_delay_hours` (16 h + 6 h por defecto), después de que cualquier jornada de `d` pudo terminar (RN-005) y pasó la detección de ausencias (RN-124); 04 §1.8 dice `ExpectedEndOrdinary + delay`. Vale también para el último día de un periodo recién terminado. Las dos son políticas: con varios grupos en el alcance, quien llama pasa la mayor de cada una.
- `SUPUESTO:` **`vig(e,d)` también es verdadero cuando `W_d > 0`**, aunque los conteos de marcajes falten o se hayan leído en otro momento: un tramo trabajado se forma con marcajes vigentes (RN-022, RN-027). Así `TRAB ∩ PROG ⊆ ATT` y `TJT ≤ TA` se cumplen siempre (TST-099), y una fila vieja con minutos trabajados ya cuenta como asistida.
- `SUPUESTO:` **Una fila sin `ScheduleKind` (escrita antes de 32b-3) está programada si `S_d > 0`** (RN-040: 0 si el día no es programado). Un día flexible sin minutos propios queda fuera hasta entonces, lo que solo quita días que podrían leerse "Sin registro".
- `SUPUESTO:` **`n_prov` y `n_disp` cuentan los trabajador-días que el valor cuenta o suma** (en una tasa, los de su numerador: "incluye N provisionales"). Una fila es provisional si alguna jornada descansa en un marcaje en revisión (RN-030) o si es un huérfano cuyo `MissingPunch` sigue abierto (04 §3.0: cuenta "provisionalmente" mientras su caso esté abierto); es disputada con `IsDisputed`.
- `SUPUESTO:` **MET-002, MET-017 y MET-018 cuentan todas las filas que reciben (las del periodo hasta el corte); solo MET-004, MET-058 y MET-059 filtran `CERR`**, como sus fórmulas.
- `SUPUESTO:` **MET-020, MET-041, MET-043 y MET-044 suman sobre `R`**: 04 no nombra el conjunto de MET-041; con `R = E` no cambia nada.
- `SUPUESTO:` **MET-045 cuenta personas en la fecha de corte que da quien llama** (el último día del periodo o hoy), una vez cada una; `PendingReacceptance` se muestra aparte y no cuenta como sin convenio (RN-168).
- `SUPUESTO:` **El desglose de MET-059 es "abiertos" = huérfanos con `MissingPunchOpenCount > 0` y "cerrados sin resolver" = los demás**, así que suma exactamente el contador. `HuérfanosResueltos` necesita los casos del periodo y queda no disponible hasta 32d-2.
- `SUPUESTO:` **En el tablero, `PROG_hoy` son los programados cuyo inicio ya llegó (o sin inicio fijo), o todos los del turno si se eligió uno**; "Presentes" incluye a quien trabaja sin estar programado, fuera del denominador de la tasa; "Remotos" cuenta a los programados y presentes en teletrabajo; "En revisión" cuenta personas con algún marcaje de hoy en revisión. Sin registrar exige que no haya `ClockIn`, como dice MET-005. Después de "sin registrar" (los avisos y retardos llegan con BLK-F2-005) el orden es por llegar, trabajando, en pausa, salió y no programado; dentro de cada estado, por inicio esperado (sin inicio, al final) y luego por persona, para que no dependa del orden de entrada.
- `SUPUESTO:` **`k = max(5, Reports.min_cell_size)` y, en salud, licencias y suspensiones, `max(10, Reports.min_cell_size)`**: la política solo sube los pisos de D40, que son decisiones de privacidad y no parámetros legales. Una celda de 0 personas también se suprime (04: "menos de `k`"). Un total que la tabla muestre entra como una columna (o fila) más, así la supresión complementaria también lo protege. Una celda complementaria no dice "< k", porque no es pequeña. Los empates de "la siguiente más pequeña" se resuelven por la clave, en orden ordinal.
- `SUPUESTO:` **Los datos dorados están en C#, no en _fixtures_ YAML** (`tests/fixtures/metrics/` no se crea): el proyecto de pruebas de Reporting no tiene lector de YAML (YamlDotNet solo lo referencia el de Attendance, y agregarlo cambia su `packages.lock.json`), y el ejemplo es una población generada por reglas (85 trabajadores × 31 días) que un YAML solo podría describir con un lenguaje de generación propio. Los casos legales de 03 §15 siguen en YAML; esto no es uno.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 04 §3.0 (conjuntos base; A-07: evidencia, presencia y trabajo) | `MetricSets` | `MetricSetsTests` |
| 04 §1.2 (tasas = cociente de sumas) | `MetricValue.Rate`, las tres familias | `AttendanceMetricsTests.A_rate_of_several_units_is_the_quotient_of_their_sums_…`, `MetricPropertiesTests.The_sums_by_work_site_are_the_totals_…` |
| 04 §1.3–1.4, G10 (`n_prov`, `n_disp`) | `MetricValue`, `MetricSets.IsProvisional` | `LeonMarch2027Tests`, `WorkedTimeMetricsTests.The_provisional_and_disputed_minutes_…` |
| 04 §1.8 (`CERR`) | `EvaluationClosing` | `MetricSetsTests.A_date_closes_at_the_start_of_the_next_day_…`, `AttendanceMetricsTests.TST_099_MET_004_MET_058_and_MET_059_leave_out_the_same_open_dates_…` |
| MET-002, MET-004, MET-058, MET-059; TST-091 (parte unitaria) | `AttendanceMetrics` | `LeonMarch2027Tests.MET_002_…`, `MET_004_…`, `MET_058_…`, `MET_059_…` |
| TST-099 (parte pura: `ORPH ⊆ ATT`, `ORPH ∩ TRAB = ∅`, `TJT ≤ TA`, identidad de control, mismo `CERR`) | `MetricSets`, `AttendanceMetrics` | `MetricSetsTests.TST_099_…` (3), `AttendanceMetricsTests.TST_099_…` (2), `MetricPropertiesTests.TST_099_…` (de punta a punta en 32d-2) |
| MET-017, MET-018 (REP-010 en su parte); TST-091 | `WorkedTimeMetrics` | `LeonMarch2027Tests.MET_017_…`, `MET_018_…`, `WorkedTimeMetricsTests` |
| MET-020, MET-041, MET-043, MET-044, MET-045 (REP-019 en su parte); TST-091 | `RecordQualityMetrics` | `LeonMarch2027Tests.MET_020_…`, `MET_041_…`, `MET_043_and_MET_044_…`, `MET_045_…`, `RecordQualityMetricsTests` |
| MET-005, UX-050 (RF-REP-001 CA1 provisional, sin acreditar por D54; el caso de punta a punta en 32c-2) | `PresenceClassifier` | `PresenceClassifierTests.The_shift_of_22_00_with_40_scheduled_…` y los demás de `PresenceClassifierTests` |
| D40, 04 §8.3 (TST-081 en su parte pura; de punta a punta en BLK-F3-003, D55) | `SmallCellSuppression` | `SmallCellSuppressionTests` |
| Un contador sin fuente es `null`, no 0 | `MetricValue.Unavailable`, `PresenceCounters` | `MetricValueTests.A_metric_without_its_source_…`, `AttendanceMetricsTests.Rows_without_the_counts_of_punches_…`, `RecordQualityMetricsTests.Rows_written_before_the_new_columns_…`, `PresenceClassifierTests.The_counters_without_a_source_are_null_never_zero` |

## 2. El día de asistencia con jefe, horario y convenio (parte 32b-1)

Contratos, sin migraciones ni columnas nuevas en `rep` (llegan en 32b-3). `AttendanceDay` gana los ocho valores de 04 §2.2 que 32a ya nombra en `FactRow` y que el hecho todavía no guarda; `DailyFactProjection` no los proyecta todavía. Cada valor sin fuente es `null` (S2).

| Qué | Dónde | Cómo |
|---|---|---|
| Jefe directo con vigencia | `Organization.Contracts/EmployeePlacements.cs`, `OrganizationQueries.GetEmployeePlacementsAsync` | `EmployeePlacements` trae las filas de `org.ManagerAssignment` del trabajador (`ManagerPeriod`: primer día incluido, último excluido, como ENT-ManagerAssignment) y `ManagerOn(date)` da el jefe de la fecha (D38). Es la misma lectura de las adscripciones y los equipos: una consulta más por trabajador, no una por fecha. |
| Tolerancia y recordatorio de entrada | `Organization.Contracts/WorkdayPolicies.cs`, `Policies/WorkdayPolicyValues.cs` | `GraceIn` (`Attendance.grace_in_minutes`, RN-061; `null` por defecto, NRM-047, y un nivel más específico puede volver a `null`) y `ReminderIn` (`Attendance.reminder_in_minutes`, RN-069; 10 min por defecto). Se leen con las otras siete claves en la misma consulta. No entran en `PolicyVersionsJson` ni en `RuleSetVersion` de la jornada: no la calculan. |
| Tipo de la plantilla | `Scheduling.Contracts/DayContext.cs` (`ScheduleAssignmentOfDay.TemplateKind`), `Domain/EffectiveDay.cs`, `Schedules/EffectiveSchedules.cs` | El día de horario dice el tipo de su plantilla (`Fixed`, `WeeklyVariable`, `Flexible` o `Unscheduled`; 06 ENT-WorkSchedule), que el horario efectivo ya leía. Así `ScheduleKind` no se deduce de los minutos. |
| Estado ante el convenio en cada corte | `Compliance.Contracts/AgreementStandingAt.cs`, `IComplianceQueries.GetAgreementStandingsAsync`, `Domain/Agreements/AgreementStanding.cs` (`Before`, `Contract`) | El estado justo antes de cada instante: `AgreementStandings.Of` (la regla de `/me/agreement` y del avance) sobre los actos registrados antes y las versiones publicadas antes, con la última publicada como la vigente entonces y las anteriores como sustituidas. Lee una vez las versiones del convenio del empleador (sin su texto) y los actos del trabajador sobre ellas, para todos los instantes del rango. Devuelve `WithoutAgreement`, `Accepted`, `PendingReacceptance` o `Declined` y el id y el número de la última versión aceptada. Solo identificadores y números. Lo consume solo Attendance: Reporting no puede leer Compliance (regla 6, sin cambios). |
| Día de asistencia | `Attendance.Contracts/AttendanceDay.cs`, `AttendanceQueries.cs`, `AttendanceDays.cs` | `Manager` (`ManagerOn`), `ScheduleKind` (`None` sin asignación o con plantilla `Unscheduled`; `Fixed` para `Fixed` y `WeeklyVariable`; `Flexible`), `ScheduleTemplateId` (la plantilla asignada), `ShiftStartLocalMinute` (minuto del día del inicio programado en la zona de referencia), `ExpectedStart` (el instante), `RegistrationGraceMinutes` (`grace_in ?? reminder_in`, MET-005, S21), `AgreementStatus` y `AgreementVersion` (el estado al final de la fecha: el inicio de `d + 1` en su zona). Las políticas se leen solo en las fechas con horas programadas, y el convenio una vez por empleador del rango. |

Pruebas: unitarias en `tests/Jornada.Modules.Attendance.Tests/Attendance/AttendanceDaysTests.cs` (tipo de horario, minuto local a ambos lados del cambio de horario de Tijuana, el día de 23 horas, la tolerancia de cero que gana al recordatorio), `tests/Jornada.Modules.Compliance.Tests/Agreements/AgreementStandingBeforeTests.cs` (cada corte entre la publicación de v1, la aceptación, v2 sustancial y el rechazo; el retiro; los nombres del contrato), `tests/Jornada.Modules.Organization.Tests/Employees/EmployeePlacementsTests.cs` y `Policies/WorkdayPolicyValuesTests.cs`. De integración (SQL Server, en CI): `WorkdayEndToEndTests.MET_045_the_attendance_of_each_date_carries_its_manager_…` con los módulos reales (jefe asignado por la API desde el martes, convenio v1 el lunes, aceptado el martes, v2 sustancial el miércoles y rechazado el jueves) y SEC-002 desde el tenant B (sin colocación, sin días y sin convenio); `ReportingDailyFactTests.RN_031_the_attendance_of_a_range_…` extendida (jefe por fecha, plantilla, 540, `ExpectedStart`, tolerancia de 7, convenio aceptado a media fecha y un día sin horas); `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_…` con `grace_in_minutes` y `reminder_in_minutes`; `DayContextTests` y `EffectiveScheduleTests` con el tipo de la plantilla.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El estado del convenio de una fecha es el de su final** (justo antes del inicio de `d + 1` en su zona de referencia). Para hoy coincide con "ahora" sin leer el reloj, y un día pasado no cambia con lo que pasó después. Una aceptación a media fecha cuenta para esa fecha (MET-045 cuenta personas al corte; RN-168 liga las jornadas por su instante, y eso ya lo hace `HasNoAgreement`).
- `SUPUESTO:` **Una versión retirada cuenta como retirada en todo momento**: 06 guarda cuándo se publicó cada versión, no cuándo se retiró. Antes de su retiro, quien aceptó una versión anterior se lee `Accepted` y no `PendingReacceptance` ni `Declined`, igual que en la proyección `compl.EmployeeAgreementStatus`. Una versión sustituida sí se lee vigente hasta que se publicó la siguiente.
- `SUPUESTO:` **`WeeklyVariable` es `Fixed` y ninguna plantilla es `Rotating`.** 06 tiene `Fixed`, `WeeklyVariable`, `Flexible` y `Unscheduled`; 04 §2.2 tiene `Fixed`, `Rotating`, `Flexible` y `None`. Una plantilla semanal variable repite las mismas horas cada semana y se conocen de antemano, que es lo que 04 distingue (MET-011 trata igual `Fixed` y `Rotating`). Un tipo que 06 no tiene se rechaza con una excepción, porque el `CHECK` de `sched.WorkSchedule` no lo admite.
- `SUPUESTO:` **`ExpectedStart` es el inicio de las horas programadas.** Sin permisos por horas (BLK-F2-005) no hay otro inicio esperado. `ExpectedStartLocalMinute` de 04 sale de él en 32b-3, y `ShiftStartLocalMinute` es su minuto local.
- `SUPUESTO:` **`RegistrationGraceMinutes` es `null` en una fecha sin horas programadas** (sin inicio esperado no hay "sin registrar"). No está en 04 §2.2 (S21).
- `SUPUESTO:` **`ScheduleTemplateId` se da también con una plantilla `Unscheduled`** (la asignación existe; `ScheduleKind` es `None`). Es `null` solo sin asignación.
- `SUPUESTO:` **`AgreementVersion` es el número de la última versión aceptada** (`int`, como 04 §2.2), no su id.
- `SUPUESTO:` **Las políticas se leen por cada fecha con horas programadas** (una consulta de valores por fecha, como el recálculo). Para un mes son unas 22 lecturas por trabajador. Si el barrido nocturno o el tablero lo resienten, se cambia por una lectura por rango.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 04 §2.2 `ManagerEmployeeId`, D38 | `EmployeePlacements.ManagerOn`, `ManagerPeriod.Covers`, `OrganizationQueries.GetEmployeePlacementsAsync` | `EmployeePlacementsTests`, `WorkdayEndToEndTests.MET_045_…`, `ReportingDailyFactTests.RN_031_the_attendance_of_a_range_…` |
| 04 §2.2 `ScheduleKind`, `ScheduleTemplateId`, `ShiftStartLocalMinute`; RN-044 | `ScheduleAssignmentOfDay.TemplateKind`, `AttendanceDays.ScheduleKind`, `AttendanceDays.LocalMinute` | `AttendanceDaysTests`, `DayContextTests`, `EffectiveScheduleTests`, `WorkdayEndToEndTests.MET_045_…` |
| MET-005 (`ExpectedStart`, `grace_in ?? reminder_in`), RN-061, RN-069, S21 | `WorkdayPolicies.GraceIn`/`ReminderIn`, `WorkdayPolicyValues`, `AttendanceDays.RegistrationGrace` | `WorkdayPolicyValuesTests`, `AttendanceDaysTests.MET_005_…`, `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_…` |
| MET-045, 04 §2.2 `AgreementStatus`/`AgreementVersion`, RN-168, S10 | `IComplianceQueries.GetAgreementStandingsAsync`, `AgreementStandings.Before`/`Contract`, `AttendanceDays.EndOf` | `AgreementStandingBeforeTests`, `AttendanceDaysTests.The_end_of_a_date_…`, `WorkdayEndToEndTests.MET_045_…` |
| SEC-002 (cada consulta nueva) | RLS + filtros de EF de `org`, `compl`, `sched` y `att` | `WorkdayEndToEndTests.MET_045_…` (tenant B: sin colocación, sin días, sin convenio), `StructureEndpointsWorkdayPoliciesTests.The_policies_of_a_workday_…` (tenant B) |

### MINOR de la revisión de [#316](https://github.com/Eduard0corona/ChecadorDigital/pull/316)

| Qué | Dónde | Cómo |
|---|---|---|
| La prueba del orden del tablero nunca llegaba al desempate por persona: los dos "sin registrar" ya se separaban por inicio esperado, así que quitar el `ThenBy` por `Employee` no la hacía fallar | `tests/Jornada.Modules.Reporting.Tests/Dashboards/PresenceClassifierTests.cs` (`The_order_does_not_depend_on_the_order_of_the_input`) | Tres personas "sin registrar" comparten el inicio de las 22:00, como en un turno, y llegan desordenadas en ambos sentidos. La prueba afirma su orden por persona tanto en `forward` como en `backward`. Sin el desempate, la prueba falla. |

## 3. Conteos de marcajes y presencia viva (parte 32b-2)

Dos lecturas nuevas de `ITimeTrackingQueries` para Reporting, con un índice nuevo en `time.PunchView` (migración `PunchViewEffectiveTime`, solo aditiva). `rep` no cambia: las columnas de conteos llegan en 32b-3 y la presencia la lee el tablero (32c-1). Solo identificadores, conteos e instantes. Sin logs nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| Conteos de marcajes por fecha | `TimeTracking.Contracts/PunchTallies.cs` (`PunchCounts`), `ITimeTrackingQueries.CountPunchesByDateAsync`, `TimeTrackingQueries.CountedPunches`, `Punches/PunchTallying.ByDate`/`Count` | Quien llama da, por fecha, los ids de los marcajes que el cálculo puso en ella (RN-004: los `punches` y los `invalidated` de `SegmentsJson` de sus jornadas). Una sola lectura de `PunchView` con `Punch` para todos los ids, con el trabajador en el filtro. Cuenta el total, los vigentes por estado actual (`Valid`, `UnderReview`, `Invalidated`), los que entraron "en revisión" (`InitialStatus`, RN-144) y los que creó un `AddPunch` aceptado (`CorrectionId`, RN-162). Un id repetido cuenta una vez. Un id que no es marcaje del trabajador en el tenant no cuenta. Toda fecha pedida vuelve, con `PunchCounts.None` si no tiene marcajes. |
| Presencia viva | `PunchTallies.cs` (`EmployeePresence`, `LiveWorkStateCode`), `ITimeTrackingQueries.GetPresenceAsync`, `TimeTrackingQueries.WorkStates`/`PunchesNear`, `PunchTallying.Presence`/`Window` | Dos lecturas por llamada, sea cual sea el número de trabajadores: `time.EmployeePunchState` (PK) y los marcajes cuya hora vigente cae en la ventana UTC de la fecha (inicio − 14 h, fin + 12 h: cualquier zona IANA), con su zona de referencia. En memoria se queda con los de la fecha en la zona de cada marcaje. El estado es el guardado, salvo `Off` desde que vence la jornada abierta sin salida (RN-005, la misma regla `OpenWorkday.Arrival` del siguiente marcaje). La primera entrada es el `ClockIn` más temprano no invalidado (RN-020; uno "en revisión" cuenta, D18). También cuenta los marcajes `UnderReview` de cualquier tipo. Devuelve una presencia por trabajador distinto, ordenada por id. Un id sin estado (nunca marcó, desconocido o de otro tenant) vuelve `Off`, sin entrada y con 0. |
| Lote sin N+1 ni límite de 2,100 parámetros | `TimeTrackingQueries` (`EF.Parameter(ids).Contains(...)`) | Los ids van en un solo parámetro `OPENJSON`, como en `ListAuditEntries`. Sin `EF.Parameter`, EF 10 puede mandar un parámetro por elemento. Con 3,000 ids el SQL declara los mismos parámetros que con uno. |
| Índice `IX_PunchView_Effective` | `TimeTrackingDbContext.ConfigurePunchView`, migración `20261210041610_PunchViewEffectiveTime` | `(TenantId, EmployeeId, EffectiveOccurredAtUtc) INCLUDE (EffectivePunchType, CurrentStatus)`. La clave agrupada va por la hora original (`CIX_PunchView`), pero la presencia y los marcajes vigentes del cálculo (`GetPunchesInForceAsync`) filtran por la hora vigente, que una corrección puede mover. Sin el índice, el tablero de 2,000 trabajadores (RNF-011) leería toda la historia de cada uno. El índice del plan (`(TenantId, WorkdayDate)`) no sirve: `PunchView.WorkdayDate` solo se llena con un `ReassignWorkdayDate` aceptado. |

Pruebas: unitarias en `tests/Jornada.Modules.TimeTracking.Tests/PunchTallyingTests.cs`:

- conteos por estado vigente, inicial y corrección, y un estado que 06 no tiene se rechaza;
- ids repetidos y ajenos, y una fecha vacía da ceros;
- la ventana de una fecha contiene su primer y último instante en todas las zonas de la tzdb;
- presencia con la jornada abierta vigente y vencida, sin estado y con un estado que RN-022 no tiene;
- la primera entrada sin invalidados, con la de revisión incluida;
- la fecha local por la zona de referencia: el mismo instante es del 15 en CDMX y del 14 en Tijuana;
- ids repetidos, y el orden.

Además, `PunchTallyQueriesTests.cs` revisa el SQL de EF para SQL Server sin conectarse: `OPENJSON(@ids)` y `OPENJSON(@workers)`, y los mismos parámetros con 3,000 ids que con uno.

De integración (SQL Server, en CI), en `tests/Jornada.IntegrationTests/PunchCountsAndPresenceTests.cs`:

- `The_counts_of_a_date_…`: entrada válida, segunda entrada fuera de secuencia "en revisión" y la salida de un `AddPunch` que propone RH y acepta la trabajadora (`Channel` `Correction`, `CorrectionId`). Luego la entrada invalidada y la segunda validada, después reabierta. Cubre también el id de otro trabajador, una fecha vacía, 3,000 ids y SEC-002 desde el tenant B (todo `None`).
- `The_presence_of_many_workers_…`: `Working`, `OnBreak`, `Working` con un marcaje en revisión y `Off` tras la salida de las 18:00 (00:00Z del 16, que es del 15 en CDMX, así que el 16 no tiene nada). Beto queda `Off` cuando vence su jornada abierta, con su entrada del 15. La entrada de las 09:00 invalidada deja como primera la de las 14:05 en revisión. Cubre también 3,000 trabajadores en una lectura y SEC-002 desde el tenant B (`Off`, `null`, 0).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Los marcajes de una fecha son los que el cálculo puso en ella** (RN-004), no los de la fecha local de su hora. Con una regla por fecha local, la salida de las 06:00 de un turno de 22:00 caería en el día siguiente y MET-059 contaría huérfanos falsos. Por eso la firma cambia respecto al plan (`dates` → ids por fecha). Un marcaje invalidado a más de `open_workday_max_hours` de toda jornada no pertenece a ninguna y no cuenta en ninguna fecha. **32b-3 debe pasar los ids:** Attendance los tiene en `att.WorkdayRecord.SegmentsJson`, pero `CalculatedWorkday` no los expone hoy.
- `SUPUESTO:` **La presencia de una fecha usa la fecha local de cada marcaje en su zona de referencia** (Z7), sin seguir `ReassignWorkdayDate`. Es la vista viva de hoy, no la jornada calculada.
- `SUPUESTO:` **El estado vivo es el de `time.EmployeePunchState` y no sigue las correcciones.** Una corrección no reescribe la secuencia guardada. Una jornada abierta vencida se lee `Off`, aunque la fila diga `Working` u `OnBreak`.
- `SUPUESTO:` **La primera entrada excluye los marcajes invalidados e incluye los que están "en revisión"**, porque un marcaje en revisión es real (D18).
- `SUPUESTO:` **Un id desconocido o de otro tenant vuelve `Off`, sin entrada y con 0**, igual que quien nunca marcó: la respuesta no deja distinguir si el id existe en otro tenant (SEC-002). El tablero solo pide ids de su alcance.
- `SUPUESTO:` **El índice nuevo es `IX_PunchView_Effective`**, en lugar del `(TenantId, WorkdayDate)` del plan. La migración lo crea sin `ONLINE = ON`, como los demás índices del repositorio (sin datos productivos todavía).
- `SUPUESTO:` **Los conteos son ceros reales, nunca `null`.** La fuente existe (los marcajes); `null` queda para lo que no tiene fuente (S2), y eso decide 32b-3 al proyectar.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 04 §2.2 `PunchCount`, `PunchValidCount`, `PunchUnderReviewCount`, `PunchInitialUnderReviewCount`, `PunchInvalidatedCount`, `PunchByCorrectionCount`; MET-041; RN-004, RN-144, RN-162 | `ITimeTrackingQueries.CountPunchesByDateAsync`, `PunchCounts`, `PunchTallying.ByDate`/`Count`, `TimeTrackingQueries.CountedPunches` | `PunchTallyingTests` (3), `PunchTallyQueriesTests.The_ids_of_the_punches_…`, `PunchCountsAndPresenceTests.The_counts_of_a_date_…` |
| MET-005, UX-050 (presentes, en revisión); RN-005, RN-020, RN-022, D18 | `ITimeTrackingQueries.GetPresenceAsync`, `EmployeePresence`, `LiveWorkStateCode`, `PunchTallying.Presence`/`Window`, `TimeTrackingQueries.WorkStates`/`PunchesNear` | `PunchTallyingTests` (4), `PunchTallyQueriesTests.The_workers_of_the_presence_…`, `PunchCountsAndPresenceTests.The_presence_of_many_workers_…` |
| RNF-011, D23 (sin N+1, límite de 2,100 parámetros) | `EF.Parameter(...)` en las tres lecturas, `IX_PunchView_Effective` | `PunchTallyQueriesTests` (2), 3,000 ids en las dos pruebas de integración |
| SEC-002 (las dos lecturas nuevas) | RLS y filtros de EF de `time` | `PunchCountsAndPresenceTests` (tenant B: conteos `None`; presencia `Off`, `null`, 0) |

### MINOR de la revisión de [#317](https://github.com/Eduard0corona/ChecadorDigital/pull/317)

| Qué | Dónde | Cómo |
|---|---|---|
| La aserción de `ScheduleTemplateId` no distinguía la plantilla de su versión ni de su asignación. En el mundo de las pruebas los tres ids valían `ScheduleVersion`, y la prueba de punta a punta solo afirmaba que el valor era único y no nulo. | `tests/Jornada.IntegrationTests/Support/WorkdayWorld.cs`, `ReportingDailyFactTests.cs`, `WorkdayEndToEndTests.AttendanceDay.cs` | El mundo da ids propios a la plantilla (`ScheduleTemplate`) y a la asignación (`ScheduleAssignmentId`), distintos del de la versión. `RN_031_…` afirma `ScheduleTemplate`. La de punta a punta compara el valor con el `WorkScheduleId` que `/schedule-assignments` guardó para la trabajadora. Ahora, si se proyectara la versión o la asignación, ambas pruebas fallarían. |

## 4. Columnas nuevas del hecho diario (parte 32b-3)

Migración _expand_ de `rep.DailyEmployeeFact` (`ReportingDailyFactColumns`): 16 columnas nuevas, todas nulas y sin _backfill_ (S18), con 7 CHECK con nombre. Attendance expone, por jornada, los ids de los marcajes que el cálculo puso en ella. La proyección los pasa a `CountPunchesByDateAsync` de 32b-2 y escribe lo nuevo de `AttendanceDay` (32b-1). El barrido nocturno cubre ahora `d−7..d+1` (S8). Solo identificadores, minutos, conteos e instantes. Sin endpoints ni logs nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| Columnas nuevas | `Persistence/DailyEmployeeFact.cs`, `ReportingDbContext`, migración `20261210044824_ReportingDailyFactColumns` | De 04 §2.2: `ManagerEmployeeId` (`uniqueidentifier`), `ScheduleKind` (`varchar(8)` BIN2), `ScheduleTemplateId` (`uniqueidentifier`), `ShiftStartLocalMinute`, `ExpectedStartLocalMinute`, `AgreementVersion` (`int`), `AgreementStatus` (`varchar(24)` BIN2), `NoAgreement` (`bit`) y los seis conteos (`PunchCount`, `PunchValidCount`, `PunchUnderReviewCount`, `PunchInitialUnderReviewCount`, `PunchInvalidatedCount`, `PunchByCorrectionCount`, `int`). Fuera de 04 §2.2: `ExpectedStartUtc` (`datetime2(3)`) y `RegistrationGraceMinutes` (`int`, S21). Todas nulas: una fila de antes, o la que escribe el código N-1 mientras corre la migración, dice "sin dato". |
| CHECK con nombre | `ReportingDbContext.OnModelCreating`, `ReportingVocabulary.ScheduleKinds`/`AgreementStatuses` | `CK_DailyEmployeeFact_ScheduleKind` (`Fixed`, `Rotating`, `Flexible`, `None`) y `CK_DailyEmployeeFact_AgreementStatus` (`Accepted`, `PendingReacceptance`, `WithoutAgreement`, `Declined`). `CK_DailyEmployeeFact_LocalMinutes` (0..1439). `CK_DailyEmployeeFact_ExpectedStart` (el instante y su minuto local, los dos o ninguno). `CK_DailyEmployeeFact_RegistrationGraceMinutes` (≥ 0). `CK_DailyEmployeeFact_AgreementVersion` (≥ 1 y con estado). `CK_DailyEmployeeFact_PunchCounts`: los seis o ninguno (cada uno `IS NOT NULL`, para que una fila con solo algunos sea falsa y no desconocida), ≥ 0, `Valid + UnderReview + Invalidated ≤ PunchCount` y los dos subconjuntos ≤ `PunchCount`. Cada CHECK acepta `NULL`. |
| Ids de marcajes por jornada | `Attendance.Contracts/AttendanceDay.cs` (`CalculatedWorkday.Punches`), `AttendanceQueries.Workday` | El último parámetro de `CalculatedWorkday` lleva los ids de `punches` y después los de `invalidated` de `att.WorkdayRecord.SegmentsJson`, con el lector privado que ya existía (`PunchIds`). Reporting no lee `att`. La regla 6 de arquitectura no cambia: Reporting ya consume `Attendance.Contracts` y `TimeTracking.Contracts`. |
| Proyección | `DailyFacts/DailyFactProjection.Apply`/`PunchesOf`, `DailyFactWriter.CountPunchesAsync`/`Write` | Copia de `AttendanceDay` el jefe, el tipo y la plantilla del horario, el inicio de turno, la tolerancia y el convenio. El inicio esperado se guarda al milisegundo (`DailyFactWriter.Utc`) y con su minuto local en la zona de referencia de la fecha (`JornadaTzdb.Provider`). `NoAgreement` es la unión de las banderas de las jornadas de la fecha. Los ids de una fecha son los de todas sus jornadas, cada uno una vez (RN-005). Se cuentan en una lectura para todas las fechas. Un valor sin fuente queda `null`, nunca 0 (S2): una fecha que TimeTracking no devolvió deja los seis conteos en `null`. |
| Consumidor y barrido | `WorkdayRecalculatedConsumer`, `DailyFactReconciliationJob` (`DaysAhead = 1`) | Los dos leen los conteos después de la asistencia, con las filas ya bloqueadas (`UPDLOCK, HOLDLOCK`). El barrido de las 02:00 de `d` escribe `d−7..d+1` (nueve fechas): la fila de `d+1` existe desde sus 00:00, con horario, inicio esperado y convenio, y conteos en 0. La corrida de la noche siguiente la vuelve a escribir como una de sus fechas. |
| Cambio de estado de un marcaje | `DailyFacts/PunchStatusChangedConsumer` (`WorkdayInputsChangedV1`), `DailyFactWriter.RewriteAsync` | Attendance publica `WorkdayRecalculatedV1` solo si la jornada cambia, y `SegmentsJson` guarda el estado de los marcajes emparejados, no el de uno fuera de secuencia (P-4, RN-022) ni el de una salida suelta (`MissingPunch(ClockIn)`). Por eso Reporting también consume `WorkdayInputsChangedV1` con `PunchStatusChanged` o `CorrectionApplied` y reescribe las fechas del evento como el consumidor del recálculo: filas bloqueadas, asistencia y conteos del momento. `PunchRecorded` no se lee: el id nuevo llega con el recálculo que lo agrega, que siempre cambia la jornada. Las fechas vecinas del evento (`d−1..d+1` de un cambio de estado) quedan densas, sin jornada, como las deja el barrido. Sin esto, un marcaje en revisión se leería como válido (o al revés, RN-030, D18) hasta el barrido, y para siempre fuera de sus nueve fechas. |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/DailyFacts/DailyFactProjectionTests.cs`:

- cada valor nuevo llega a su columna, con el inicio esperado al milisegundo y su minuto local en Tijuana;
- un valor sin fuente es `null`, y una fecha contada sin marcajes da 0;
- los ids de una fecha son los de todas sus jornadas, cada uno una vez;
- una sola lectura a TimeTracking con los ids de cada fecha, incluida una fecha sin jornadas, y sin llamada si no hay días;
- los vocabularios de las dos columnas de texto (y de `DayKind` y `WorkMode`) son los nombres de las enumeraciones de 32a.

De integración (SQL Server, en CI):

- `ReportingSchemaTests.RN_168_the_columns_of_part_32b_3_…`: pasan una fila sin columnas nuevas (S18), cada valor de los dos dominios, una fila completa, conteos en 0 y los minutos 0 y 1439. Cada CHECK nuevo rechaza lo suyo, revisado por nombre de restricción (17 casos, incluido un total sin sus partes). Los vocabularios son los de `AttendanceDays` y `Compliance.Contracts.AgreementStatus`.
- `ReportingDailyFactTests.RN_168_the_daily_fact_carries_the_manager_the_shift_the_agreement_and_the_punches_of_its_date`: entrada nacida en revisión, salida invalidada por corrección dentro de la jornada y salida añadida por la corrección, en revisión; jefe desde el miércoles y convenio v3 aceptado el martes. Da `(3, 1, 1, 1, 1, 1)`. Sin jefe ni aceptación, la versión 2 dice `WithoutAgreement` y `NoAgreement = 1`. En un festivo sin horas ni marcajes, el turno queda `null` y los conteos en 0.
- `DailyFactReconciliationTests`: `RN_031_a_run_reconciles_the_nine_dates_from_d_minus_7_to_d_plus_1_…` (la fila de `d+1` con sus columnas; métricas densas 8, 1, 0) y `S18_a_row_written_before_the_new_columns_is_filled_by_the_next_run_once` (8 _stale_ y luego nada). La primera prueba revisa además los conteos del miércoles y de las filas densas.
- `ReportingDailyFactTests.RN_030_the_counts_of_the_daily_fact_follow_the_status_of_a_punch_out_of_sequence_…`: una segunda entrada fuera de secuencia pasa a revisión, el recálculo no publica nada (la jornada no cambió) y el evento del cambio de estado deja la fila en `(2, 3, 2, 1)`; `PunchRecorded` no la toca y `CorrectionApplied` la devuelve a válido. `The_worker_registers_…` revisa el registro del consumidor nuevo; `PunchStatusChangedConsumerTests` (unitarias) fija qué motivos reescriben.
- `WorkdayEndToEndTests` y `WorkdayEndToEndTests.Corrections` con TimeTracking real: la jornada abierta y la incompleta cuentan 1; la de CP-26 cuenta 2, con 1 añadido por corrección.
- `MigrationsModelTests` cubre `ReportingDesignTimeFactory`; `dotnet ef migrations has-pending-model-changes` de `ReportingDbContext` no da cambios.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`ExpectedStartUtc` es una columna fuera de 04 §2.2 y 06.** El tablero la necesita para "sin registrar" (MET-005: inicio esperado más tolerancia antes de ahora) sin recalcular la zona de cada fila. Va con `RegistrationGraceMinutes` (S21) en "Cambios a docs propuestos" de 04 y 06.
- `SUPUESTO:` **El barrido escribe `d+1`** (S8), más allá del `d−7..d` de 04 §2.7. Un alta de `d+1` posterior a la corrida no tiene fila hasta el barrido siguiente o su primer recálculo.
- `SUPUESTO:` **Los ids de una fecha salen de sus jornadas.** Un invalidado a más de `open_workday_max_hours` de toda jornada no cuenta en ninguna fecha. Una fecha sin jornadas cuenta 0, no `null`: TimeTracking la contó y no encontró nada.
- `SUPUESTO:` **`NoAgreement` es `0` en una fecha sin jornadas**: no hay registro sin convenio que marcar. La situación del convenio (`AgreementStatus`) sí se escribe en todas las fechas.
- `SUPUESTO:` **Los conteos son `null` solo si TimeTracking no devolvió la fecha** (no pasa con la implementación de 32b-2, que devuelve toda fecha pedida) **o en una fila de antes.**
- `SUPUESTO:` **La primera corrida después de desplegar reescribe las filas de `d−7..d+1` y las cuenta como _stale_ una vez** (S18). Sin producción todavía, el aviso de discrepancias de esa noche no indica un error. Las filas más antiguas quedan "sin dato".
- `SUPUESTO:` **Los CHECK son conservadores:** `≤` en lugar de `=` para la suma de los tres estados (06 solo tiene tres, pero un estado nuevo no rompería el esquema). Entre `AgreementStatus` y la versión solo se exige que la versión tenga estado: `PendingReacceptance` y `Declined` llevan la versión aceptada antes, y `WithoutAgreement` puede no llevarla.
- `SUPUESTO:` **Los conteos de un cambio de estado salen de TimeTracking al entregar el evento**, que sale en la transacción del cambio, así que ya lo ve. Los ids de cada fecha son los de las jornadas de Attendance en ese momento, que no cambian por el estado de un marcaje ya incluido.
- `SUPUESTO:` **`ScheduleKind` es `varchar(8)` y `AgreementStatus` `varchar(24)`**: el primero es justo el largo de `Rotating` y `Flexible`, el segundo deja margen sobre `PendingReacceptance` (19). Los dos con intercalación BIN2, como las demás columnas de dominio.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 04 §2.2 (estructura, calendario, puntualidad, sujeción, banderas, calidad); 06 ENT-DailyEmployeeFact; S18 | `DailyEmployeeFact`, `ReportingDbContext` (7 CHECK), `ReportingVocabulary`, migración `ReportingDailyFactColumns` | `ReportingSchemaTests.RN_168_…`, `MigrationsModelTests` |
| 04 §2.2 conteos; MET-041; RN-004, RN-005 | `CalculatedWorkday.Punches`, `AttendanceQueries.Workday`, `DailyFactProjection.PunchesOf`, `DailyFactWriter.CountPunchesAsync` | `DailyFactProjectionTests` (2), `ReportingDailyFactTests.RN_168_…`, `WorkdayEndToEndTests` (3 aserciones) |
| RN-168, MET-045 (convenio); MET-005, MET-011 (inicio esperado, tolerancia); S2, S21 | `DailyFactProjection.Apply` | `DailyFactProjectionTests` (2), `ReportingDailyFactTests.RN_168_…` |
| 04 §2.7 paso 6; S8; S18 | `DailyFactReconciliationJob` (`DaysAhead`), `WorkdayRecalculatedConsumer` | `DailyFactReconciliationTests` (3) |
| 04 §2.7 (la fila como la fuente está ahora); RN-030, D18; MAJOR de la revisión de [#319](https://github.com/Eduard0corona/ChecadorDigital/pull/319) | `PunchStatusChangedConsumer`, `DailyFactWriter.RewriteAsync` | `ReportingDailyFactTests.RN_030_…`, `PunchStatusChangedConsumerTests` (4) |
| 05 §3.4 (Reporting no lee `att`) | `Attendance.Contracts` | `Jornada.ArchitectureTests` |

## 5. Tablero del día (parte 32c-1)

`GET /api/v1/dashboards/today?scope=&workSiteId=&departmentId=` (API-Reports, `Dashboards_Today`): contadores de personas de hoy (MET-005, `met/v1`) de los trabajadores del alcance que tienen fila de hoy en `rep.DailyEmployeeFact`, con su presencia en vivo de TimeTracking (32b-2). Reutiliza el núcleo puro de 32a (`PresenceClassifier.Count` sin turno elegido, `MetricSets.InProg`, `MetricValue`). Sin migraciones ni logs nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Dashboards/DashboardEndpoints.cs` | `Team.View` (x-roles MGR, HR, ADM, SUP), alcance de `IScopeResolver`, cuota `reports`, `Cache-Control: no-store`, `ETag` débil e `If-None-Match` → 304. 400 `ValidationFailed` (campo `scope`) y 404 `NotFound`, en es-MX y sin repetir la entrada. |
| Consulta | `Dashboards/GetTodayBoard.cs` (`GetTodayBoardHandler`, `TodayBoardReader`) | Valida `scope` (`direct`, `chain` o nada) y que el centro (`GetWorkSiteNamesAsync`) y el área (`DepartmentExistsAsync`, contrato nuevo de Organization) sean del tenant. Con `scope`, el equipo de quien pregunta (por su registro de empleado) se interseca con el alcance del permiso: nunca lo amplía. Lee las filas de `d−1..d+1` (CDMX) con los filtros y el alcance en SQL (desde 32c-2, `DashboardRows.Between` con un solo parámetro OPENJSON aunque la lista pase de 2,100 ids; en 32c-1 el alcance se filtraba en memoria), elige la fila de hoy de cada trabajador y pide la presencia una vez por fecha de hoy (una o dos). |
| Núcleo puro | `Dashboards/TodayBoard.cs`, `Persistence/DailyFactRows.cs` | `Today` (la fila cuya fecha es hoy en su zona de referencia; con dos, la posterior), `Input` (lo que lee el clasificador de 32a), `View` (contadores), `Tag`, `Matches` (comparación débil de RFC 9110 sobre una lista o `*`), `CacheKey`, `Describe` (el alcance como texto estable de ids) y, desde 32c-2, `ScopeKey` (ese texto resumido para la llave). `DailyFactRows.ToFactRow` convierte la fila en el `FactRow` de 32a. |
| Contadores | `TodayBoard.View` | Con fuente: `scheduled`, `present` (`working` + `onBreak`), `notRegistered`, `remote`, `underReview`, `missingPunches` (filas de hoy con `MissingPunchOpenCount > 0`), `withoutAgreement` (MET-045: `WithoutAgreement` o `Declined`) y `presenceRate` con numerador y denominador. `late`, `lateNotified`, `absentJustified`, `traveling`, `alerts` y `kiosksOffline` van en `null` (S2). |
| Caché | `ReportingModule`, `GetTodayBoardHandler`, `TodayBoard.EntryOptions` | `HybridCache` en memoria, 30 s (05 §11.2). Reporting la registra con `AddHybridCache` (idempotente, como Organization), para que un host o una prueba que carga Reporting sin Organization construya sus handlers, y referencia `Microsoft.Extensions.Caching.Hybrid`, ya fijado en `Directory.Packages.props`. Llave: `jornada:dashboards:today:{tenant}:Team.View:{alcance}:{equipo}:{centro}:{área}:{fecha ancla}`, solo ids. Desde 32c-2, `{alcance}` y `{equipo}` son `all`, `none` o el SHA-256 de `Describe` en base64url (43 caracteres, `ScopeKey`), así que la llave no crece con las unidades del alcance ni pasa el `MaximumKeyLength` de HybridCache (1,024 por defecto). La fábrica vuelve a abrir el `TenantScope` y su propio scope de DI, porque HybridCache no lleva el contexto de ejecución de quien llama. |
| Cuota `reports` | `Jornada.Api/RateLimiting/ReportsLimits.cs`, `ReportsPolicy.cs`, `RateLimitingSetup` | 07 §1.7: cubeta de 120 por tenant que recupera una cada 0.5 s, sin cola; `RateLimiting:Reports:RequestsPerMinute` de 1 a 100,000 (otro valor detiene el host). Partición por el tenant del token, como `exports`. |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Dashboards/TodayBoardTests.cs` (27 casos):

- `scope` válido e inválido; la intersección nunca amplía y `null` es todo el tenant;
- la fila de hoy por zona: a las 00:30 de CDMX, Tijuana sigue en el día anterior; una zona desconocida cae en CDMX; un traslado entre zonas se queda con la fecha posterior;
- la entrada del clasificador (inicio, tolerancia, modalidad y presencia; sin presencia, fuera y sin revisión; tolerancia nula o negativa, 0; día de descanso, no programado);
- el escenario de las 09:20 con seis personas: 4 programados, 3 presentes (2 trabajando, 1 en pausa), 1 sin registrar, 1 remoto, 1 en revisión, 1 faltante, 2 sin convenio, tasa 2/4;
- `withoutAgreement` en `null` si una fila no trae la columna; el tablero vacío; la fecha que comparten más filas;
- el ETag no cambia con `asOf` y cambia con cualquier contador; `If-None-Match` débil, en lista y `*`;
- `Describe` y `CacheKey`: el orden de las unidades no importa, el equipo y su alcance sí, la fecha cambia a medianoche de CDMX.

En `tests/Jornada.Api.Tests/RateLimitingTests.cs`: los límites por defecto de `reports`, el 429 `RateLimited` con `RateLimit-Policy: "reports";q=2;w=60` por tenant (otro tenant y `exports` no se afectan) y la configuración inválida.

De integración (SQL Server, en CI), `StructureEndpointsTests.TodayBoard.cs`:

- `RF_REP_001_CA2_…`: el jefe derivado del cierre ve a sus dos reportes directos, no al reporte de su reporte ni a quien no tiene jefe; `chain` no amplía; el administrador ve 4 y, con `scope=direct`, 0; `scope=everyone` da 400 sin repetir la entrada; un trabajador sin reportes recibe 403.
- `RF_REP_011_CA1_…`: RH de la razón social A sin filtro ve solo a A (2, 1 sin convenio); el centro de B le da 0; el área Ventas, 1 (el administrador, 2).
- `SEC_002_…`: el administrador de otro tenant ve ceros y tasa `null`; el centro y el área de este tenant, y un centro inexistente, le dan 404 `NotFound` (SEC-003).
- `The_board_is_never_stored_on_the_way_…`: `no-store` en 200 y 304, 304 con el ETag (también dentro de una lista), 200 con otro, y otro alcance trae otro ETag.
- TST-050: fixture de `Dashboards_Today` (centro y área del tenant) y su entrada en la lista exacta de SEC-003; `ApiServer` sube la cuota `reports` como las demás.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"Hoy" es la fecha de hoy en la zona de referencia de cada fila (S7 refinado)**, leída entre `d−1..d+1` de CDMX (la zona por defecto de un tenant, 06 §10.1). Un tenant con centros en dos zonas ve a cada quien con su propio hoy; la fecha de la respuesta es la que comparten más filas (empate: la posterior). Evita leer la zona del tenant, que no está en ningún contrato.
- `SUPUESTO:` **S6 para hoy:** en una fila de hoy (su fecha es la de hoy en su zona de referencia, la de su centro, que es también el hoy con el que `IEmployeeScopeFilter` lee la adscripción de cada trabajador) el alcance es el de hoy y la estructura de la fecha también, así que la intersección de 04 es el alcance mismo; además, una fila de hoy escrita antes de un traslado de hoy no le oculta el trabajador a su jefe nuevo. Los dos tableros sin `date` solo conservan filas de hoy (`TodayBoard.Today`), así que no necesitan la intersección. Una fila de un día pasado sí (D54 DD-1): `/team/today?date=` de ayer y su CSV la aplican desde la corrección de §6 ("Alcance de un día pasado"). `workSiteId` y `departmentId` filtran por el centro y el área de la fila del hecho; el área es exacta, sin su subárbol, hasta que el subárbol llegue a Reporting (32d-1).
- `SUPUESTO:` **`scope=direct|chain` estrecha el alcance con el equipo de quien pregunta**, por su registro de empleado; sin registro, el tablero queda vacío. Un jefe cuyo `Team.View` llega a sus reportes directos ve lo mismo con `chain`.
- `SUPUESTO:` **`DepartmentExistsAsync` es un contrato nuevo de Organization** para el 404 de un área de otro tenant (SEC-003); un área inactiva existe. El centro usa `GetWorkSiteNamesAsync`, que ya existía.
- `SUPUESTO:` **Quien está en el alcance sin fila de hoy no aparece** (S8): el barrido crea las filas de hoy y mañana, y un alta del día aparece con el barrido o su primer marcaje.
- `SUPUESTO:` **`missingPunches` cuenta personas con algún faltante abierto en su fila de hoy; `withoutAgreement` es `null` si alguna fila no trae la columna** (filas de antes de 32b-3, S18); `PendingReacceptance` no es "sin convenio" (MET-045). Una fila sin tolerancia cuenta con 0.
- `SUPUESTO:` **La caché es la `HybridCache` en memoria, sin capa distribuida**, que Reporting registra con `AddHybridCache` igual que Organization (la segunda llamada no hace nada) y con el paquete ya fijado en `Directory.Packages.props`. Dos personas con el mismo alcance comparten la entrada; `asOf` dice cuándo se calculó (hasta 30 s antes).
- `SUPUESTO:` **El ETag no incluye `asOf`**: un sondeo que encuentra los mismos contadores recibe su 304 aunque la caché haya renovado el tablero.
- `SUPUESTO:` **La cuota `reports` no tiene ráfaga aparte**: la cubeta es el minuto entero. Toda petición cuenta, también un 304, un 400, un 403 o un 404; los límites por plan (`plat.Plan.LimitsJson`) llegan con los planes.
- `SUPUESTO:` **El alcance se aplica en SQL con un solo parámetro OPENJSON** (desde 32c-2, §6): la lista de ids viene de Organization y puede pasar del límite de 2,100 parámetros de SQL Server. En 32c-1 se leían las filas de las tres fechas del tenant y el alcance se aplicaba en memoria. Con la caché de 30 s, una lectura por llave cada 30 s como mucho.
- `SUPUESTO:` (S9) **`Team.View` es exactamente el permiso de los roles de 07** (MGR, HR, ADM); la matriz le suma SUP. `Report.View` abriría el tablero también a nómina, auditoría y el visor ejecutivo.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-001 CA2 (alcance del jefe); MET-005 | `DashboardEndpoints`, `GetTodayBoardHandler`, `TodayBoardReader`, `TodayBoard` | `StructureEndpointsTodayBoardTests.RF_REP_001_CA2_…`, `TodayBoardTests` |
| RF-REP-011 CA1 (alcance de RH en el servidor) | `TodayBoardReader` (alcance, filtros) | `StructureEndpointsTodayBoardTests.RF_REP_011_CA1_…` |
| SEC-002, SEC-003 | `GetTodayBoardHandler` (404), RLS de `rep`, llave de la caché por tenant | `StructureEndpointsTodayBoardTests.SEC_002_…`, `Tst050Tests.SEC_003_…` |
| SEC-028, SEC-029 (TST-050) | `RequiredPermissionMetadata(Team.View)` | `Tst050Tests` (matriz de x-roles) |
| MET-045; S2; S18 | `TodayBoard.View` | `TodayBoardTests` |
| 05 §11.2 (caché 30 s); 07 `GET /dashboards/today` (304, no-store) | `GetTodayBoardHandler`, `TodayBoard.Tag`/`Matches`/`CacheKey` | `TodayBoardTests`, `StructureEndpointsTodayBoardTests.The_board_is_never_stored_on_the_way_…` |
| 07 §1.7 (cuota `reports`) | `ReportsLimits`, `ReportsPolicy`, `RateLimitPolicies.Reports` | `RateLimitingTests` (3), `OpenApiDocumentTests` |

## 6. Mi equipo hoy (parte 32c-2)

`GET /api/v1/team/today?scope=&shift=&date=&limit=&cursor=` (API-Team, `Team_Today`, UX-050): los contadores y los turnos de todo el alcance, y la lista de personas ordenada por urgencia con su estado, su primera entrada, su inicio esperado, su modalidad y sus banderas. Reutiliza el núcleo de 32a (`PresenceClassifier.Count` con turno elegido y `PresenceClassifier.Order`) y lo de 32c-1 (`TodayBoard`, `DailyFactRows`, ETag y caché). Sin migraciones ni logs nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Dashboards/DashboardEndpoints.cs` | `Team.View` (x-roles MGR, HR, ADM, SUP), alcance de `IScopeResolver`, cuota nueva `read`, `Cache-Control: no-store`, `ETag` débil e `If-None-Match` → 304. 400 `ValidationFailed` por campo (`scope`, `shift`, `date`, `limit`, `cursor`), en es-MX y sin repetir la entrada. Sin ids en la ruta ni en la consulta, así que no hay 404. |
| Consulta | `Dashboards/GetTeamToday.cs` (`GetTeamTodayValidator`, `GetTeamTodayHandler`, `TeamTodayReader`) | El validador revisa los formatos; el handler, que `date` sea hoy o ayer. `scope=direct\|chain` estrecha con el equipo de quien pregunta, como en 32c-1. El tablero sin nombres sale de la caché. De la página se piden los nombres a Organization (`GetEmployeeDisplayNamesAsync`, una lectura de hasta 200). |
| Núcleo puro | `Dashboards/TeamToday.cs` | `TryParseShift` (`HH:mm` → minuto del día), `TryParseDate` (ISO), `IsTodayOrYesterday` (zona por defecto del tenant), `Board` (turnos por `ShiftStartLocalMinute`, contadores y entradas por urgencia), `Page` (cursor por llave), `View` (nombres e iniciales), `Tag`, `CacheKey` e `Initials`. |
| Filas comunes | `Dashboards/DashboardRows.cs`; `TodayBoard.SharedDate` | Lo comparten los dos tableros: el alcance intersecado con el equipo; las filas de un rango de fechas con el alcance en SQL (`EF.Parameter(ids).Contains`, un solo parámetro OPENJSON aunque la lista pase de 2,100 ids); la presencia una vez por fecha. `TodayBoardReader` de 32c-1 ya lo usa y deja de filtrar en memoria. |
| Contadores y turnos | `TeamToday.Board` | `scheduled`, `present`, `working`, `onBreak`, `notRegistered`, `remote` y `underReview` del clasificador de 32a; `late`, `lateNotified`, `absentJustified`, `traveling` y `alerts` en `null` (S2). Con `shift`, los contadores son de ese turno. `shifts` lista cada hora de entrada (`HH:mm`) con cuántas personas tiene. |
| Personas | `TeamToday.Board`, `Page`, `View` | Orden de `PresenceClassifier.Order`. Cada persona: `employeeId`, `displayName` e `initials` (`null` si Organization no tiene el nombre), `state`, `firstClockIn`, `expectedStart`, `workMode`, `flags` (`UnderReview`, `MissingPunch`, `WithoutAgreement`, en ese orden) y `local` (07 §1.8: zona de referencia y horas `HH:mm` de la fila). `nextCursor` mientras queden personas. |
| Caché | `GetTeamTodayHandler`, `TodayBoard.EntryOptions` | La misma `HybridCache` de 30 s. Llave: `jornada:team:today:{tenant}:Team.View:{alcance}:{equipo}:{turno}:{fecha}`, solo ids, con el alcance y el equipo resumidos por `TodayBoard.ScopeKey` como en el tablero del día. La entrada no lleva nombres: se leen por página fuera de la caché. La fábrica abre el `TenantScope` y su scope de DI, como en 32c-1. |
| ETag | `TeamToday.Tag` | SHA-256 de la fecha, la versión de métricas, el turno, el cursor, los contadores, los turnos y las personas de la página, sin nombres ni `asOf`. |
| Cuota `read` | `Jornada.Api/RateLimiting/ReadLimits.cs`, `ReadPolicy.cs`, `RateLimitingSetup` | 07 §1.7: 600 por minuto por persona (partición tenant + sujeto, como `punch-online`), cubeta que recupera una cada 100 ms, sin cola; `RateLimiting:Read:RequestsPerMinute` de 1 a 100,000 (otro valor detiene el host). Por ahora solo la declara `/team/today`. |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Dashboards/TeamTodayTests.cs` (21 casos):

- `shift` y `date` válidos e inválidos; hoy y ayer sí, anteayer y mañana no;
- RF-REP-001 CA1 provisional (D54, sin acreditar) en el núcleo: 40 personas en el turno de 22:00 y 1 en el de 09:00, a las 22:15 con 35 trabajando: con `shift=22:00`, 40 programados, 35 presentes y 5 sin registrar, `late`/`lateNotified`/`absentJustified` en `null`; turnos `[09:00 = 1, 22:00 = 40]`; sin turno, 41 y 6;
- el orden por urgencia, las horas locales de Tijuana y las banderas;
- páginas de 3 sobre 7 personas, también con un cursor cuya persona ya no está;
- el ETag no cambia con los nombres; las iniciales; la llave de la caché; el validador (campos y cursor de otros filtros).

En `tests/Jornada.Api.Tests/RateLimitingTests.cs` (3): los límites por defecto de `read` (600, 100 ms), el 429 `RateLimited` con `RateLimit-Policy: "read";q=2;w=60` por persona (otra persona del mismo tenant no se afecta) y la configuración inválida que detiene el host.

De integración (SQL Server, en CI), `StructureEndpointsTests.TeamToday.cs`:

- `RF_REP_001_D54_interim_…` (era `RF_REP_001_CA1_adapted_…`; en 32h se renombró para que el gate no acredite el CA1): 40 filas del turno de 22:00 y 1 del de 09:00, 35 con estado de marcaje abierto. A las 22:15 (`shift=22:00`): 40, 35 y 5. A las 00:30 del día siguiente, `date=` de ayer sigue el turno; sin `date`, el turno de hoy tiene 0; anteayer da 400.
- `RF_REP_001_CA2_…`: el jefe con tres reportes directos (uno trabajando) recibe con `limit=2` dos personas con nombres e iniciales, y con el cursor la tercera; un cursor de otros filtros da 400 y `shift=noche` también, sin repetir la entrada; el administrador ve 4; un trabajador sin `Team.View`, 403.
- `SEC_002_…`: el administrador de otro tenant no ve a ninguna de estas personas; `no-store` en 200 y 304; 304 con el ETag; otro turno trae un 200 nuevo.
- TST-050: fixture de `Team_Today` (sin ids, así que no entra en la lista de SEC-003). `ApiServer` sube la cuota `read` como las demás.

`TodayBoardPerformanceTests` (TST-103, RNF-011, informativa; por D54 es evidencia parcial y RNF-011 sigue pendiente, §15): siembra con SQL 2,000 trabajadores (razón social, centro, empleo y adscripción), su hecho de hoy y el estado de marcaje de la mitad. Hace 1 lectura de calentamiento y 50 medidas sin caché de cada tablero (`TodayBoardReader`, y `TeamTodayReader` más los nombres de una página de 200). Pide p95 ≤ 2 s y entre 1 y 10 comandos de EF por lectura, contados en todos los `DbContext` con un interceptor, así que un N+1 la hace fallar. Escribe p50, p95 y máximo en la salida.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` (S7) **Sin `date`, "hoy" es el de cada fila en su zona**, como en el tablero del día. **`date` acepta hoy y ayer en la zona por defecto del tenant** (CDMX, 06 §10.1), para seguir el turno de 22:00 después de medianoche, y lee las filas de esa fecha. Una fila de un día ya pasado en su zona se ve con la intersección de D54 DD-1 (ver "Alcance de un día pasado", abajo).
- `SUPUESTO:` (S16) **Una página tiene hasta 200 personas y `limit` vale 200 por defecto** (lo que Organization lee de nombres a la vez), no los 50 de 07 §1.5. Los contadores y los turnos son de todo el alcance.
- `SUPUESTO:` **El cursor va por llave en el orden de urgencia**: alguien cuyo estado cambia entre dos páginas puede salir dos veces o ninguna, y el siguiente sondeo lo pone en su lugar. Un cursor de otros filtros da 400.
- Decisión (D54 DD-3; era `SUPUESTO:`): **`notice` no va en la respuesta hasta BLK-F2-005**, y las banderas son solo las que tienen fuente (sin `Late`).
- `SUPUESTO:` **`displayName` e `initials` van en `null` si Organization no tiene el nombre.** Los nombres no entran en la caché, el ETag ni los logs: solo en la respuesta.
- `SUPUESTO:` **El ETag no incluye los nombres**: un cambio de nombre, por sí solo, no cambia el ETag (y tampoco `asOf`, como en 32c-1).
- `SUPUESTO:` **La respuesta añade `metricVersion`, `shift`, `shifts` y `nextCursor`, y la lista se llama `people`** (como el ejemplo de 07 `GET /team/today`), no `items` (07 §1.5).
- `SUPUESTO:` **La cuota `read` no tiene ráfaga aparte** y toda petición cuenta, también 304, 400 y 403. Solo la declara `/team/today`; las demás lecturas de 07 se suman cuando se toquen.
- `SUPUESTO:` **El alcance se filtra en SQL con un parámetro OPENJSON** en los dos tableros (sustituye el filtro en memoria de 32c-1).
- `SUPUESTO:` (S8) **Quien está en el alcance sin fila de la fecha no aparece**, como en el tablero del día.
- `SUPUESTO:` **La prueba de rendimiento llama a los lectores directamente** (sin HTTP ni caché) y su p95 ≤ 2 s corre en CI aunque el plan la llame informativa; si resulta inestable, se baja a solo reportar.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-001 CA1 provisional (turno de 22:00; sin acreditar, D54) | `TeamToday.Board` (turno elegido), `GetTeamTodayHandler` (`date`) | `TeamTodayTests.RF_REP_001_D54_interim_…`, `StructureEndpointsTeamTodayTests.RF_REP_001_D54_interim_…` |
| RF-REP-001 CA2 (alcance del jefe, urgencia); UX-050 | `DashboardEndpoints`, `GetTeamTodayHandler`, `TeamTodayReader`, `TeamToday.Page`/`View` | `StructureEndpointsTeamTodayTests.RF_REP_001_CA2_…`, `TeamTodayTests` |
| RF-REP-011 CA1 (alcance en el servidor) | `DashboardRows.Between` (OPENJSON) | `StructureEndpointsTeamTodayTests.RF_REP_001_CA2_…`, `TodayBoardPerformanceTests` |
| D54 DD-1, reglas en D63 (RF-REP-011: en un día pasado, la intersección del alcance de hoy y el de la fecha; sin acreditar nada nuevo) | `ReportReaches`, `DashboardRows.IsPast`/`OnTheirDate`/`OnTheirDateAsync`, `TeamTodayReader` (lista y CSV) | `TeamTodayOfAPastDateTests` (8), `StructureEndpointsTeamTodayTests.RF_REP_011_D54_DD_1_…` (2: lista y CSV) |
| SEC-002 | RLS de `rep`, llave de la caché por tenant | `StructureEndpointsTeamTodayTests.SEC_002_…` |
| SEC-028, SEC-029 (TST-050) | `RequiredPermissionMetadata(Team.View)` | `Tst050Tests` (matriz de x-roles) |
| RNF-011 (TST-103) | `DashboardRows`, `TeamTodayReader`, `TodayBoardReader` | `TodayBoardPerformanceTests` |
| 07 §1.7 (cuota `read`) | `ReadLimits`, `ReadPolicy`, `RateLimitPolicies.Read` | `RateLimitingTests` (3), `OpenApiDocumentTests` |
| 07 `GET /team/today` (304, no-store, §1.8 `local`) | `TeamToday.Tag`/`CacheKey`, `DashboardEndpoints` | `TeamTodayTests`, `StructureEndpointsTeamTodayTests.SEC_002_…` |

### MINOR de la revisión de [#320](https://github.com/Eduard0corona/ChecadorDigital/pull/320)

| Qué | Dónde | Cómo |
|---|---|---|
| La llave de la caché crecía con las unidades del alcance: con muchas unidades podía pasar del `MaximumKeyLength` de HybridCache (1,024 por defecto), que entonces no guarda la entrada y cada sondeo recalcula el tablero | `Dashboards/TodayBoard.cs` (`ScopeKey`), `Dashboards/TeamToday.cs` (`CacheKey`); `TodayBoardTests.The_key_of_the_cache_keeps_its_length_…` | `ScopeKey` deja `all` y `none` como están y resume cualquier otro alcance en el SHA-256 de `Describe` en base64url (43 caracteres). Las dos llaves lo usan para el alcance y el equipo. La prueba arma un alcance de 60 áreas cuyo `Describe` pasa de 1,024 caracteres: la llave de cada tablero queda por debajo de 256 y sigue distinguiendo el alcance y el equipo con un área menos. |
| Ninguna prueba ejercía la presencia viva de `TodayBoardReader` (la lectura por fecha y la mezcla) | `tests/Jornada.Modules.Reporting.Tests/Dashboards/DashboardRowsTests.cs`; `StructureEndpointsTodayBoardTests.MET_005_the_board_counts_who_is_working_or_on_a_break_now_…`; `WorkingAsync` con `onBreak` | Unitaria: con un `ITimeTrackingQueries` falso que registra cada llamada, filas de dos fechas (hoy en CDMX y ayer en Tijuana) dan una lectura por fecha con sus trabajadores y el mismo instante, y las respuestas se mezclan; sin filas no se lee. De integración: con dos trabajando y una en pausa en `time.EmployeePunchState`, el tablero de las 12:00 da 4 programados, 3 presentes (2 trabajando, 1 en pausa), 1 sin registrar, 0 en revisión y tasa 3/4. |
| La nota decía que la caché era la que registra Organization, "sin paquetes nuevos" | §5 (fila "Caché" y su `SUPUESTO:`) | Dice que Reporting llama a `AddHybridCache` (idempotente, como Organization) y referencia el paquete ya fijado en `Directory.Packages.props`. |

### Alcance de un día pasado (D54 DD-1)

`GET /team/today?date=` y su CSV `GET /team/today/export?date=` aceptan ayer (`TeamToday.IsTodayOrYesterday`), pero `TeamTodayReader` filtraba las filas solo con el alcance de **hoy** (`DashboardRows.WithinAsync`: `scope.EmployeesAsync` y, con `scope=`, el equipo de hoy de quien pregunta); ninguna regla miraba la estructura de la fecha de la fila. Si un trabajador pasaba hoy del equipo del jefe A al del jefe B (efectivo hoy), B veía con `date=` de ayer la fila de ayer del trasladado (estado, entrada y banderas) aunque ayer no era de su equipo. D54 DD-1 (reglas en D63) dice que en un día pasado, tras un traslado o un cambio de jefe, se ve la **intersección** del alcance de hoy y el de esa fecha; `GET /reports/{reportCode}` ya lo hacía con `ReportReach` (§7). Sin migraciones, contratos nuevos, permisos ni logs nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| El alcance de una fecha, compartido | `Reports/ReportReaches.cs` (nuevo), `GetReportHandler.ReadAsync`, `ReportingModule` | El armado de `ReportReach` sale de `GetReportHandler.ReachAsync`, sin cambios, a un servicio con alcance de petición (`ReportReaches.OfAsync`): los jefes del equipo del alcance (con la cadena de hoy si es `chain`), las áreas con su subárbol y las membresías de los equipos del alcance (y del filtro `teamId`, o de todos para agrupar por equipo). El reporte en pantalla lo usa igual que antes. |
| Qué fila es de un día pasado | `DashboardRows.IsPast` | Su fecha es anterior a hoy en su zona de referencia (RN-002, S7), la de su centro: el mismo hoy con el que `IEmployeeScopeFilter` lee la adscripción de cada trabajador. |
| Qué filas ve quien pregunta | `DashboardRows.OnTheirDate`, `OnTheirDateAsync` | Una fila de hoy, con el alcance de hoy solo (S6 para hoy). Una de un día pasado, solo si además la toma `ReportReach` del alcance del permiso en su fecha (razón social, centro, área con subárbol, equipo vigente en la fecha o el jefe de la fecha) y, con `scope=direct\|chain`, el `ReportReach` de `EmployeeScope.TeamOf(…)` en su fecha (el jefe de la fecha, o alguien bajo quien pregunta en la cadena de hoy). Un filtro estrecha, nunca amplía. Sin filas pasadas no lee nada; con ellas arma los dos alcances una sola vez para el rango de sus fechas. |
| Lista y CSV | `TeamTodayReader.ReadAsync` | Con `date`, las filas leídas pasan por `OnTheirDateAsync` antes de la presencia y del tablero. El CSV lee el mismo tablero (`ITeamTodayBoards`, §11), así que la lista y el archivo ven lo mismo. Sigue habiendo una sola lectura de filas (OPENJSON con los ids del alcance de hoy, sin un parámetro por trabajador, así que el límite de 2,100 parámetros sigue sin alcanzarse); el alcance de la fecha agrega a lo más una lectura de la cadena por alcance, una del subárbol por área del alcance y una de membresías, nunca una por trabajador o por fila. |
| Caché de 30 s | `TeamToday.CacheKey` (solo su `<summary>`) | La llave no cambia: lo que el alcance y el equipo alcanzan en la fecha de una fila pasada depende solo del alcance (`ScopeKey` de `Describe`, con el expediente de quien pregunta), del equipo (también con ese expediente y su `chain`) y de la fecha, que ya están en ella. Como todo el tablero, una entrada vale hasta 30 s (`asOf`). |

Los tableros sin `date` (`GET /dashboards/today` y `GET /team/today`) **no necesitan la intersección**. Leen `d−1..d+1` de CDMX, pero `TodayBoard.Today` solo conserva la fila cuya fecha es hoy en su zona de referencia; una fila con fecha de ayer en CDMX sobrevive solo si en su zona todavía es ese día (Tijuana a las 00:30 de CDMX), es decir, si es el hoy de ese trabajador, que es también el hoy con el que `OrganizationScopeFilter` lee su adscripción en ese centro. Un turno de noche de ayer, aunque siga abierto después de medianoche, no entra al tablero de hoy (`TodayBoardTests`: "a las 00:30 de CDMX, Tijuana sigue en el día anterior"; `StructureEndpointsTeamTodayTests.RF_REP_001_D54_interim_…`: a las 00:30, sin `date`, el turno de 22:00 de ayer da 0). Así, en esos tableros toda fila es de hoy y vale S6 para hoy; `TodayBoardReader` no cambia.

`SUPUESTO:` **"Un día pasado" se mide en la zona de referencia de cada fila**, no en la de CDMX: con `date=` de ayer, a las 00:30 de CDMX, la fila de ayer de un trabajador de Tijuana es su hoy y se ve con el alcance de hoy solo, igual que en el tablero sin `date`; con `date=` de hoy, a las 23:30 de CDMX, la fila de hoy de un trabajador de Cancún ya es de un día pasado y se ve con la intersección. Así una misma fila se ve igual por las dos rutas.

Pruebas:

- Unitarias, `tests/Jornada.Modules.Reporting.Tests/Dashboards/TeamTodayOfAPastDateTests.cs` (8): ayer el jefe nuevo solo ve a quien tenía como jefe de esa fecha; una fila de hoy escrita antes del traslado no oculta al trasladado; RH de todo el tenant ve todo, RH de la razón social A solo las filas de A en su fecha y RH de Ventas las de Ventas y su subárbol; el equipo al que se estrecha se compara con el jefe de la fecha; qué fila es pasada según su zona (Tijuana a las 00:30); sin filas pasadas no se lee nada; la cadena de hoy y las membresías se leen una vez para el rango de fechas de las filas pasadas; con `scope=`, el alcance y el equipo se arman por separado.
- De integración (SQL Server 2022 en Testcontainers), en `StructureEndpointsTests.TeamToday.cs`, con Carla trasladada hoy del equipo de Ana al de Bruno (y su fila de hoy escrita antes del traslado, con Ana como jefa): `RF_REP_011_D54_DD_1_yesterday_on_my_team_today_shows_only_the_workers_on_the_team_on_that_date` (Bruno, con `date=` de ayer, solo ve a Darío, también con `scope=direct`; sin `date` y con la fecha de hoy ve a Carla y a Darío; Ana ve a Elena ayer y hoy; RH de todo el tenant y el administrador ven a los tres ayer) y `RF_REP_011_D54_DD_1_the_csv_of_my_team_today_of_yesterday_holds_only_the_workers_on_the_team_on_that_date` (lo mismo en el CSV, con el reloj real por la autenticación reciente; el archivo de Bruno de ayer no tiene el id ni el nombre de Carla).
- Mutación: con la línea de `TeamTodayReader` como estaba (`rows = … : read`), las dos de integración fallan (la lista y el CSV de ayer de Bruno traen a Carla); con tres mutantes de `DashboardRows.OnTheirDate` (conservar toda fila pasada, aplicar la intersección también a las de hoy, ignorar el equipo) fallan 5, 4 y 2 de las 8 unitarias.

Comandos corridos en local y su resultado:

- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` (con `-p:CreateHardLinksForCopyLocalIfPossible=true`, `-p:CreateHardLinksForCopyFilesToOutputDirectoryIfPossible=true` y `-p:CreateHardLinksForAdditionalFilesIfPossible=true`, solo para que quepa en el disco del contenedor; no cambia lo que se compila): 0 errores, 0 advertencias.
- `dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release --no-build`: 532 de 532.
- `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`: 225 de 225.
- `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build -- --filter-class Jornada.Api.Tests.HostsSmokeTests --filter-class Jornada.Api.Tests.ModuleCompositionTests` (el grafo de DI completo del Worker en Development): 14 de 14.
- `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-method …`: las 2 nuevas más las 19 de reportes, tableros, CSV, TST-091 y RNF-011 (`RF_REP_*`, los tres `SEC_002_…` de tablero, equipo y reporte, `MET_005_the_board_…`, `The_board_is_never_…`, `The_options_without_a_source_…`, `TST_091_…` y `TodayBoardPerformanceTests`): 21 de 21. El proyecto completo corre en el job `backend` de CI.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include <los .cs cambiados>`: sin cambios. `pnpm exec prettier --check docs/development/blk-f1-032-reportes.md`: sin cambios.
- `python3 tools/check_rf_tests.py` (24 RF), `python3 tools/check_sec_tests.py` (24 requisitos), `python3 tools/check_banned_packages.py` y `python3 .github/scripts/check-pins.py`: en verde. `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-032] Mi equipo hoy de ayer cruza el alcance con la estructura de la fecha (D54 DD-1)"`: en verde.

## 7. Reportes en pantalla (parte 32d-1)

`GET /api/v1/reports/{reportCode}?from=&to=&granularity=&groupBy=&mode=&employerId=&workSiteId=&departmentId=&teamId=&managerId=&managerReach=&employeeId=&workMode=&limit=&cursor=` (API-Reports, `Reports_Get`): asistencia (REP-005, alias `attendance`) y trabajado contra programado (REP-010, alias `worked-vs-scheduled`) con las métricas `met/v1` de 32a sobre `rep.DailyEmployeeFact`. Reutiliza `DailyFactRows.ToFactRow`, `DashboardRows.Between` (alcance en SQL con un parámetro OPENJSON) y `TodayBoard.InstantText` de 32c, y `NameCursor` de 29. Sin migraciones ni logs nuevos. La vista de matriz trabajador × día (`view=matrix`, REP-004) se separa en la parte 32d-1b para no pasar de ~1,500 líneas.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Reports/ReportEndpoints.cs` | `Report.View` con el alcance de `IScopeResolver`, cuota `reports`, `Cache-Control: no-store`. 400 `ValidationFailed` por campo, 404 (reporte desconocido o un id de filtro que el tenant no tiene) y 422. `x-rf`: RF-REP-003, RF-REP-006, RF-REP-011; `x-sec`: SEC-002, SEC-003, SEC-028, SEC-029. |
| Catálogo y vocabularios | `Reports/ReportDefinitions.cs` | `REP-005`/`attendance` y `REP-010`/`worked-vs-scheduled`; cualquier otro código (también `record-quality`, que llega en 32d-2) es 404. Rango de 92 días a lo más y 10,000 filas a lo más. Granularidad `day`, `week`, `month` o ninguna (el periodo completo, `"period"` en la respuesta); `year` y `payPeriod` son válidas pero 422 `ReportOptionNotAvailable`; `mode=current` o ninguno, `asClosed` es 422 (S13). |
| Validación | `Reports/GetReport.cs` (`GetReportValidator`) | Fechas ISO obligatorias, `to ≥ from`, rango ≤ 92 días, vocabularios de 07, `managerReach` solo con `managerId`, `limit` de 1 a 200 (50 sin él) y un cursor de esta misma consulta (los filtros van en el cursor). Mensajes en es-MX sin repetir la entrada. |
| Filtros | `GetReportHandler.FilterAsync`, `ReportFilter` | Cada id se comprueba en el tenant (RLS de Organization): uno que no existe es 404 (SEC-003); uno del tenant fuera del alcance solo deja el reporte vacío. Área con su subárbol de hoy (S15); equipo por la vigencia de la membresía en la fecha de cada fila (D38); jefe con `direct` (jefe de la fecha de la fila) o `chain` (él y todos bajo él hoy); razón social, centro, trabajador y modalidad efectiva (RN-140) van a SQL. |
| Alcance | `ReportReach` | Intersección (S6; D54 DD-1, D63): el trabajador debe estar en el alcance de hoy (`IEmployeeScopeFilter`) **y** su estructura de la fecha de la fila también: la razón social, el centro, el área (con su subárbol) o el equipo vigente de la fecha, o el jefe de la fecha para el alcance de equipo. Un traslado hacia el alcance muestra solo las fechas desde el traslado; hacia fuera, ninguna. Lo arma `ReportReaches` (desde la corrección "Alcance de un día pasado" de §6), el mismo que usa "Mi equipo hoy" de ayer. |
| Agrupación y periodos | `ReportPeriods`, `ReportBuilder.Lines` | Periodos recortados al rango; la semana empieza en el `week_start_day` del catálogo vigente en `from` (RN-006). `groupBy` por la unidad de la fecha de cada fila; con `team`, un trabajador en dos equipos cuenta en los dos y una sola vez en los totales; las filas sin la unidad van a un grupo con `groupId` nulo. Orden por id del grupo y fecha del periodo. |
| Cifras | `ReportBuilder.Figures` | Trabajadores distintos y días-trabajador; asistencia con `AttendanceMetrics` (programados, tasa de asistencia, sin registro, tasa de días trabajados, huérfanos) y el cierre de evaluación (`CERR`) de las políticas más largas del rango (S5); horas con `WorkedTimeMetrics` (programadas, trabajadas, provisionales, en disputa, por día trabajado; esperadas en `null`, S3) más `differenceHours` = trabajadas − programadas y las jornadas incompletas (MET-020). Cada métrica lleva valor, numerador, denominador, provisionales y en disputa; una métrica sin fuente es `null` (S2). Banderas: días-trabajador provisionales, corregidos, en disputa y sin convenio (`null` si alguna fila no tiene la columna). |
| Respuesta | `Reports/ReportViews.cs` | `reportCode`, `alias`, `metricVersion`, `asOf`, `dataAsOf` (la última actualización de las filas leídas), `from`, `to`, `granularity`, `groupBy`, `mode`, `weekStart`, `filters`, `notices` (`AuthorizedAbsencesNotRecorded`, y `AuthorizedOvertimeNotRecorded` en REP-010), `provisional` y `disputed` (n_prov, n_disp), `totals`, `rowCount`, `rows` (grupo, nombre, periodo y cifras) y `nextCursor`. |
| Nombres | `GetReportHandler.NamesAsync` | Solo de la página: razones sociales, centros, áreas, equipos y personas. El nombre de un jefe fuera del alcance va en `null`. Nunca en logs. |
| Organization | `IReportStructure` (`Organization.Contracts/ReportStructure.cs`), `ReportStructureQueries` | Subárbol de un área (de `DepartmentClosure`), membresías de equipos que se cruzan con el rango (de todos o de algunos), nombres de áreas y equipos (hasta 200 por lectura) y las políticas `Attendance` más largas de `open_workday_max_hours` y `absence_detection_delay_hours` vigentes en el rango, con sus valores por defecto. |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Reports/ReportTests.cs` (30 casos):

- el catálogo por código y alias, los reportes que no existen, `year`/`payPeriod` válidas pero para después y los vocabularios de 07;
- periodos recortados al rango y la semana que empieza en el día del catálogo;
- RF-REP-011 CA1: RRHH de la razón social A solo ve las filas de A, y del trasladado solo las fechas desde el traslado (los 16 días hábiles del 10 al 31);
- quien el alcance no alcanza hoy no se ve, ni en una fecha en que su unidad sí estaba en él;
- el jefe ve las filas cuyo jefe de la fecha es él, más las suyas; directo y cadena;
- una unidad del alcance se compara con la de la fecha de la fila; los filtros también;
- RF-REP-006 CA1 provisional (`RF_REP_006_D54_interim_…`, era `RF_REP_006_CA1_adapted_…`; sin acreditar, D54): 46 h programadas y 47.5 h trabajadas dan +1.5 h, sin la parte autorizada; CA2: con `workMode=remote` solo suman los días remotos (16 h);
- la asistencia de la quincena de León: tasas con su numerador y denominador, huérfanos y banderas; sin la columna del convenio en alguna fila, su bandera es `null`;
- grupos por equipo y semana (un trabajador en dos equipos cuenta en ambos y una vez en los totales), el grupo sin unidad y las páginas con cursor.

De integración (SQL Server, en CI), `StructureEndpointsTests.Reports.cs`:

- `RF_REP_011_CA1_…`: RRHH de Alfa ve 2 trabajadores y 8 días (el trasladado solo desde el miércoles), el administrador 15, `employerId` de Beta 7 (y 0 para RRHH de Alfa: un filtro nunca amplía); `groupBy=employer&granularity=day` da 10 filas, en páginas de 3 con cursor; un cursor de otra consulta es 400. `no-store`, `REP-005` y `met/v1`.
- `RF_REP_006_…`: 40 h programadas y 41.5 h trabajadas dan +1.5 h, `expectedHours` en `null`; con `workMode=remote`, 16 h.
- `SEC_002_…`: el área filtra con su subárbol; el administrador de otro tenant ve 0 filas y `dataAsOf` nulo, y cada filtro con un id de este tenant (razón social, centro, área, trabajador y jefe) le da 404 (SEC-003).
- `The_options_without_a_source_…`: `asClosed`, `year` y `payPeriod` son 422 `ReportOptionNotAvailable`; `record-quality` es 404; la validación da 400 por campo sin repetir la entrada; 110 trabajadores × 92 días por trabajador y día pasan de 10,000 filas: 422 `ReportTooLarge` (por trabajador sin día, 110 filas).

En `StructureEndpointsTests.ReportStructure.cs`: el subárbol, las membresías con vigencia, los nombres y el cierre más largo (16 h y 6 h por defecto; con un valor de equipo de 20 h desde el 15 de noviembre, 20 h en un rango de otoño y 16 h en octubre). TST-050: fixture de `Reports_Get` con todos sus ids y entrada en la lista de SEC-003.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` (S1) **Sin `rep.PeriodUnitFact` ni caché**: una lectura de las filas del rango por consulta (búsqueda por fecha con el alcance en un parámetro OPENJSON y los filtros que tienen columna) y el resto en memoria con la estructura de la fecha de cada fila. Un reporte se pide, no se sondea.
- `SUPUESTO:` **Un reporte en pantalla abarca 92 días a lo más** (una quincena, un mes o un trimestre); más es 400.
- Decisión (D54 DD-1, reglas en D63; era `SUPUESTO:` S6): **El alcance es la intersección**: el alcance de hoy y la estructura de la fecha de la fila. Un trasladado fuera del alcance ya no muestra sus fechas pasadas a quien lo tenía; uno dado de baja sigue visible en la unidad de su última adscripción.
- `SUPUESTO:` **Una fila sin jefe (escrita antes de 32b-1) nunca es del equipo de nadie**, ni para el alcance ni para el filtro `managerId`.
- `SUPUESTO:` **La semana empieza en el `week_start_day` vigente en `from`** para todo el reporte, leído del catálogo normativo (RN-006) en vez de un contrato nuevo de Organization.
- `SUPUESTO:` (S5) **El cierre de evaluación usa las políticas más largas vigentes en el rango** en todo el reporte: cierra después, nunca antes.
- `SUPUESTO:` **El nombre de un jefe solo se muestra si está en el alcance** de quien pregunta; si no, el grupo va con su id y nombre `null`.
- `SUPUESTO:` **Las filas van por id del grupo y luego por periodo**, no por nombre: el cursor no depende de nombres que pueden cambiar.
- `SUPUESTO:` **Las banderas son conteos de días-trabajador** (provisionales, corregidos, en disputa, sin convenio), y `provisional`/`disputed` del encabezado son los del total.
- Decisión (D54 DD-3; era `SUPUESTO:`): **`differenceHours` = trabajadas − programadas**, sin la parte autorizada de RF-REP-006 CA1, que llega con BLK-F2-011: la diferencia no son horas extra legales.
- `SUPUESTO:` (S13) **`mode=asClosed`, `year` y `payPeriod` son 422 `ReportOptionNotAvailable`** mientras no existan `PayPeriod` (BLK-F3-001) ni `rep.PeriodUnitFact` (BLK-F3-003).
- `SUPUESTO:` **`managerReach` sin `managerId` es 400**; `managerId` sin `managerReach` es `direct`.
- `SUPUESTO:` **Los avisos van como códigos** (`AuthorizedAbsencesNotRecorded`, `AuthorizedOvertimeNotRecorded`); la web los traduce (S3).
- Decisión (D55, DD-5; era `SUPUESTO:`): **`ExecutiveViewer` tiene alcance `Nothing`** (denegación por defecto hasta BLK-F3-003): recibe un reporte vacío, no un 403, y nunca registros individuales. Lo prueba de punta a punta `StructureEndpointsGoldenReportsTests.TST_091_…` (§15).
- `SUPUESTO:` **Un id de filtro del tenant fuera del alcance da un reporte vacío**, no 404: solo un id que el tenant no tiene es 404 (SEC-003).
- `SUPUESTO:` **La vista de matriz (`view=matrix`, REP-004, RF-REP-003 CA1) va en la parte 32d-1b** (§9).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-011 CA1 (alcance por razón social; traslado, D54 DD-1) | `ReportReach`, `GetReportHandler.ReadAsync` | `ReportTests.RF_REP_011_CA1_…`, `StructureEndpointsReportsTests.RF_REP_011_CA1_…` |
| RF-REP-006 CA1 provisional (sin acreditar, D54) y CA2 (filtro remoto) | `ReportBuilder.Figures`, `ReportFilter` | `ReportTests.RF_REP_006_D54_interim_…`, `ReportTests.RF_REP_006_CA2_…`, `StructureEndpointsReportsTests.RF_REP_006_…` |
| RF-REP-003 (REP-005: asistencia con totales) | `ReportBuilder`, `AttendanceMetrics` | `ReportTests.The_attendance_of_a_fortnight_…`; la matriz y su CA1, en §9 (32d-1b) |
| SEC-002, SEC-003 | RLS de `rep` y de `org`; `FilterAsync` | `StructureEndpointsReportsTests.SEC_002_…`, `Tst050Tests` (lista de SEC-003) |
| SEC-028, SEC-029 (TST-050) | `RequiredPermissionMetadata(Report.View)` | `Tst050Tests` (matriz de x-roles y fixture `Reports_Get`) |
| 07 `GET /reports/{reportCode}` (§1.5 cursor, 422 `ReportTooLarge`, S13) | `GetReportValidator`, `GetReportHandler`, `ReportBuilder.Page` | `StructureEndpointsReportsTests.The_options_without_a_source_…`, `ReportTests.The_pages_…` |
| RN-006 (inicio de semana), S5 (cierre), S15 (subárbol), D38 (vigencia) | `ReportPeriods`, `IReportStructure` | `ReportTests.The_periods_…`, `StructureEndpointsReportStructureTests.A_report_reads_the_subtree_…` |

## 8. Calidad del registro y centros bajo umbral (parte 32d-2)

`GET /api/v1/reports/record-quality` (o `REP-019`; API-Reports, `Reports_Get`): la calidad y defendibilidad del registro con las métricas `met/v1` de 32a sobre `rep.DailyEmployeeFact`, más los centros bajo el umbral de convenio aceptado con sus trabajadores. Reutiliza todo el armado de 32d-1 (catálogo, validación, filtros, `ReportReach`, periodos, grupos, páginas y nombres); solo agrega el reporte al catálogo, sus cifras y los destacados. Sin migraciones, contratos nuevos de Organization ni logs nuevos. La lista de presencia del día (REP-003) no entra aquí: su forma (personas, no grupos × periodos) no cabe en `ReportView`, la lista en pantalla ya existe como `/team/today` (UX-050, 32c-2) y lo que falta es su CSV, que va en la parte 32e-2.

| Qué | Dónde | Cómo |
|---|---|---|
| Catálogo | `Reports/ReportDefinitions.cs` | `ReportKind.RecordQuality`: `REP-019`/`record-quality`. `REP-003` y los demás códigos de 04 siguen en 404. |
| Cifras | `ReportBuilder.Figures`, `ReportRecordQualityView` | En los totales y en cada fila: MET-020 (jornadas incompletas, días con marcaje y su tasa; las vencidas en `null`), MET-041 (marcajes y tasas de válidos, en revisión, que entraron en revisión, anulados y por corrección; los intentos rechazados en `null`), MET-043 parcial (tasa de jornadas corregidas), MET-044 (jornadas, tasa y minutos en disputa; sin consentimiento en `null`), MET-045 al corte (`agreementCut`, tasa de convenio aceptado, pendientes de reaceptación, sin convenio y tasa de jornadas sin convenio), MET-058 y MET-059 con su desglose (abiertos, cerrados sin resolver y resueltos en `null`). Una métrica sin fuente es `null` (S2). |
| Corte de MET-045 | `ReportBuilder.CutOf` | La última fecha del periodo, o hoy (zona por defecto del tenant, S7) en un periodo en curso; el de los totales es el del rango y el de cada fila, el de su periodo. |
| Destacados | `Reports/RecordQualityHighlights.cs`, `GetReportHandler.HighlightsAsync` | Sobre las filas del alcance al corte de los totales, por el centro de la fila de cada trabajador ese día: los centros con `aceptados × 100 < personas × 95` (razón `AgreementBelowThreshold`), del peor al mejor (y por id), hasta 200; cada uno con su MET-045, cuántos no tienen el convenio aceptado y quiénes, por urgencia (sin convenio, rechazado, pendiente de reaceptación) y por id, hasta 200 entre todos los centros. Nombres del centro y de los trabajadores de Organization en una lectura cada uno; un centro sin columna de convenio al corte no se destaca. |
| Respuesta | `Reports/ReportViews.cs` | `highlights` (solo en REP-019; `null` en los otros) con `workSiteId`, `workSiteName`, `reasons`, `agreementRate`, `withoutAcceptedAgreement` y `workers` (`employeeId`, `displayName`, `agreementStatus`). `notices` de REP-019: `AuthorizedAbsencesNotRecorded` y `EnforceabilityNotEvaluated`. |
| Endpoint | `Reports/ReportEndpoints.cs` | La descripción nombra REP-019, sus métricas y su audiencia; `x-rf` suma RF-REP-010. |
| Audiencia de REP-019 | `ReportCatalog.AudienceOf`, `IScopeResolver.ResolveAmongAsync` (`EffectivePermissions`), `ReportEndpoints.GetAsync` | 04 §4 deja REP-019 a "RH · Dir (agregado) · Aud", más estrecho que los roles con `Report.View` (también jefe, nómina, trabajador y soporte). El endpoint lo lee solo con el alcance de los roles de su audiencia que cuentan en la sesión (RH, `TenantAdmin`, auditor y dirección, con el segundo factor de SEC-024); si ninguno tiene el permiso, 404 `NotFound` como un reporte que no existe (SEC-003), nunca 403 (SEC-029: los `x-roles` del endpoint no cambian). El equipo de un jefe que además es RH no entra al reporte. Dirección no alcanza a ningún trabajador (agregados, D40) y lo lee vacío. |
| Corrección a 32a | `Domain/Metrics/RecordQualityMetrics.cs` (`RateOverDays`) | Una tasa sobre `DM` solo cuenta en su numerador los días que están en `DM`: un día cuyo único marcaje se anuló por corrección puede quedar corregido sin marcaje vigente, y antes hacía que `MetricValue.Rate` lanzara (numerador > denominador) y el reporte diera 500 (TST-099). |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Reports/RecordQualityReportTests.cs` (8 casos), 3 filas nuevas en `ReportTests` y una en `tests/Jornada.Api.Tests/ScopeAuthorizationTests.cs`:

- las cifras de REP-019 contra los *fixtures* de León, marzo de 2027 (32a): cada métrica con su numerador y denominador, el corte, los provisionales y las que no tienen fuente en `null` (TST-091);
- **RF-REP-010 CA1:** un centro con 3 de 25 sin convenio aceptado (12 %) se destaca con los tres, por urgencia;
- un centro en 95 % exacto o sin la columna de convenio no se destaca; los bordes de `IsUnder`;
- el orden del peor al mejor y los topes de 200 trabajadores entre todos los centros;
- el corte: la última fecha de un periodo pasado u hoy en uno en curso; sin cierre, `ArgumentException` (sin corte, desde 32d-1b, MET-045 no disponible);
- RRHH de una razón social ve las cifras y los destacados de su alcance solamente; la audiencia de REP-019 es RH, `TenantAdmin`, auditor y dirección, y los otros reportes son de todos los roles de `Report.View`;
- `ResolveAmongAsync`: un jefe que además es RH de una razón social alcanza solo la razón social; nómina, jefe, trabajador y soporte dan `null`; dirección, `Nothing`; sin segundo factor RH no cuenta; un rol de la audiencia sin el permiso o un permiso inexistente, `null`; anónimo, `null`;
- **TST-099** en el reporte: el día huérfano, con la entrada agregada y con la salida anulada; la identidad de control de MET-004, `ORPH ⊆ ATT`, `ORPH ∩ TRAB = ∅` y el desglose de MET-059 en los tres.

De integración (SQL Server, en CI):

- `StructureEndpointsTests.RecordQuality.cs`, `RF_REP_010_CA1_…`: con 25 personas al corte en el centro A (22 aceptados; Carla aceptó hasta que llegó una versión nueva el viernes) y 20 en el B (19, 95 %), solo A se destaca, con "Ana Zamora" sin convenio, "Bruno Arias" rechazado y "Carla Mena" pendiente; totales 41 de 45, 2 pendientes y 2 sin convenio; los avisos, `no-store` y `REP-019`; por centro, cada fila con su MET-045; `attendance` sin destacados.
- `RF_REP_011_…`: nómina de todo el tenant y Elena como trabajadora reciben 404 `NotFound` en `record-quality` y en `REP-019` (sin ningún nombre) y siguen leyendo `attendance`; Ana, jefa de Bruno y Carla y RRHH de Beta, ve en REP-019 solo a Darío (su equipo no cuenta) y en REP-005 a los tres; RRHH de Alfa ve a Elena y Bruno (1 de 3), nunca a Darío; el administrador y el auditor ven los dos centros, el peor (B, 0 de 1) primero.
- `WorkdayEndToEndTests.OrphanPunch.cs`, **TST-099 de punta a punta** con los módulos reales: un día programado con solo un `ClockOut` a las 18:00 por la API se lee en `attendance` y `record-quality` como RRHH: asistió sin trabajar y es huérfano; la entrada de las 09:00 que propone RRHH y acepta el trabajador lo lleva a `TRAB` (8 h, corregido) y fuera de `ORPH`; en otra prueba, la anulación aceptada de la salida lo saca de `ATT` ("Sin registro") y el marcaje sigue en `time.Punch`. En cada paso, la identidad de control y los invariantes de conjuntos.
- `StructureEndpointsTests.Reports.cs`: el código que da 404 ahora es `punctuality` (`record-quality` ya existe).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El umbral de convenio aceptado es el 95 % por defecto de 04** (MET-045, rojo < 95 %), comparado exacto en enteros, sin política del tenant todavía (S-05 dice que los semáforos son configurables): se propone una política `Reports.agreement_threshold_percent` en 04/06.
- `SUPUESTO:` **Solo MET-045 produce destacados** (RF-REP-010 CA1); los demás semáforos de 04 van como valores en el reporte.
- `SUPUESTO:` **Un trabajador cuenta en el centro de su fila al corte**, no en el de hoy ni en el de su adscripción actual.
- `SUPUESTO:` **Los destacados van del peor centro al mejor, hasta 200 centros y 200 trabajadores entre todos** (los topes de nombres de `IOrganizationQueries`, S16), por urgencia (sin convenio, rechazado, pendiente) y luego por id.
- `SUPUESTO:` **La exigibilidad de cada razón social (`MandatoryFrom`, gracia, G6, RN-240/243) no se evalúa todavía**: el semáforo neutro de G6 necesita `EmployerRegistrationProfile`, que no tiene contrato fuera de Platform. El aviso `EnforceabilityNotEvaluated` lo dice.
- `SUPUESTO:` **El corte de MET-045 es la última fecha del periodo, u hoy en la zona por defecto del tenant (S7) en uno en curso**; las filas de d+1 (S8) no son un corte; un periodo que todavía no empieza no tiene corte y MET-045 sale "no disponible" (MINOR de #324, atendido en 32d-1b).
- `SUPUESTO:` (S2) **Las métricas sin fuente van en `null`**: vencidas de MET-020 (hasta el escalamiento de faltantes, 17d-3), intentos rechazados de MET-041 (hasta que su conteo llegue al hecho), sin consentimiento de MET-044 (hasta `rep.CorrectionFact`) y huérfanos resueltos de MET-059 (los casos del periodo aún no llegan a Reporting).
- `SUPUESTO:` **Una tasa sobre `DM` restringe su numerador a `DM`** (corrección a 32a): un día sin marcaje vigente no cuenta como corregido.
- `SUPUESTO:` **REP-003 (lista de presencia del día) no es un reporte de `GET /reports/{reportCode}`**: su pantalla es `/team/today` y su CSV va en la parte 32e-2; `GET /reports/REP-003` es 404.
- `SUPUESTO:` **REP-019 es de RH, `TenantAdmin`, auditor y dirección** (04 §4: "RH · Dir (agregado) · Aud"; ADM tiene todo el alcance de RH en la matriz); para jefe, delegado, nómina, trabajador y soporte es 404, como un reporte que no existe. Se lee solo con el alcance de esos roles.
- `SUPUESTO:` **REP-005 y REP-010 siguen abiertos a todos los roles de `Report.View`** aunque 04 §4 los deja a "J · RH · Dir" y "J · RH · Nom" (sin trabajador ni soporte; sin nómina en REP-005; sin auditor en ninguno de los dos). Basta con declarar su audiencia en `ReportCatalog.AudienceOf`; queda como PREGUNTA ABIERTA para el dueño.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-010 CA1 (centro con 12 % sin convenio, destacado con su lista) | `RecordQualityHighlights`, `GetReportHandler.HighlightsAsync` | `RecordQualityReportTests.RF_REP_010_CA1_…`, `StructureEndpointsRecordQualityTests.RF_REP_010_CA1_…` |
| RF-REP-011 (alcance de RRHH en REP-019) | `ReportReach` (32d-1) | `RecordQualityReportTests.Human_resources_of_an_employer_…`, `StructureEndpointsRecordQualityTests.RF_REP_011_human_resources_and_the_auditor_…` |
| 04 §4 audiencia de REP-019 (RH · Dir · Aud), SEC-003, SEC-024 | `ReportCatalog.AudienceOf`, `IScopeResolver.ResolveAmongAsync`, `ReportEndpoints.GetAsync` | `RecordQualityReportTests.REP_019_is_for_human_resources_…`, `ScopeAuthorizationTests.The_reach_among_an_audience_…`, `StructureEndpointsRecordQualityTests.RF_REP_011_human_resources_and_the_auditor_…` |
| TST-091 (REP-019 contra los datos dorados) | `ReportBuilder.Figures`, `RecordQualityMetrics`, `AttendanceMetrics` | `RecordQualityReportTests.The_record_quality_of_Leon_March_2027_…` |
| TST-099 (huérfano con entrada agregada y salida anulada) | `RecordQualityMetrics.RateOverDays`, `AttendanceMetrics` | `RecordQualityReportTests.TST_099_on_the_report_…`, `WorkdayEndToEndTests.TST_099_…` (dos pruebas) |
| 04 REP-019, MET-045 (corte, umbral), G6 (aviso) | `ReportBuilder.CutOf`, `RecordQualityHighlights.IsUnder` | `RecordQualityReportTests.The_cut_of_MET_045_…`, `RecordQualityReportTests.A_work_site_at_95_percent_…`, `RecordQualityReportTests.The_highlights_go_from_the_worst_…` |
| 07 `GET /reports/{reportCode}` (alias `record-quality`) | `ReportCatalog.TryFind` | `ReportTests` (filas de REP-019), `StructureEndpointsReportsTests.The_options_without_a_source_…` |

### MINOR de la revisión de [#322](https://github.com/Eduard0corona/ChecadorDigital/pull/322)

| Qué | Dónde | Cómo |
|---|---|---|
| El validador aceptaba cualquier fecha que leyera `LocalDatePattern.Iso`: con `from=9999-12-27&to=9999-12-31&granularity=week`, la semana de `PlusDays(6)` (o `PreviousOrSame` cerca del año 1) salía del calendario de NodaTime y la respuesta era 500, no 400 | `Reports/ReportDefinitions.cs` (`ReportCatalog.MinDate`, `MaxDate`), `Reports/GetReport.cs` (`GetReportValidator`); `ReportTests.A_date_outside_2000_to_2099_is_a_400_…` | `SUPUESTO:` un reporte pide fechas del 1-ene-2000 al 31-dic-2099 (ningún registro de un tenant es más viejo ni más lejano); fuera de ese rango, `from` o `to` es 400 con "Un reporte abarca fechas del 1 de enero de 2000 al 31 de diciembre de 2099." antes de calcular semanas o meses. La teoría cubre los dos extremos del calendario, cada borde del rango por su lado y dos semanas válidas en los bordes. |

### MAJOR de la revisión de [#324](https://github.com/Eduard0corona/ChecadorDigital/pull/324)

| Qué | Dónde | Cómo |
|---|---|---|
| REP-019 y su lista nominal de destacados (trabajadores sin convenio aceptado, con nombre y estado) quedaban abiertos a todos los roles de `Report.View`, aunque 04 §4 deja REP-019 a "RH · Dir (agregado) · Aud": un jefe, nómina o el trabajador podían leerlos | `IScopeResolver.ResolveAmongAsync` y `EffectivePermissions`, `ReportCatalog.AudienceOf` y `Unknown`, `ReportEndpoints.GetAsync` | El endpoint lee REP-019 solo con el alcance de los roles de su audiencia que cuentan en la sesión; si ninguno tiene `Report.View`, 404 `NotFound`. Pruebas: `ScopeAuthorizationTests.The_reach_among_an_audience_…`, `RecordQualityReportTests.REP_019_is_for_…` y `StructureEndpointsRecordQualityTests.RF_REP_011_human_resources_and_the_auditor_…`, que antes daba por buena la lectura de la jefa. |

## 9. Matriz de asistencia (parte 32d-1b)

`GET /api/v1/reports/REP-004` o `GET /api/v1/reports/attendance?view=matrix` (API-Reports, `Reports_Get`; 07 da al alias `attendance` los dos reportes, REP-005 resumen y REP-004 matriz): la matriz trabajador × fecha de 04 REP-004 con un estado por celda, la leyenda, los totales de cada trabajador y los de cada fecha (RF-REP-003 CA1). Reutiliza todo el armado de 32d-1 (validación, filtros, `ReportReach`, nombres y páginas): una matriz es el reporte de asistencia con `groupBy=employee` sobre el rango completo, más las celdas de cada fila y los totales por fecha sobre todas las filas leídas. Sin migraciones, contratos nuevos ni logs nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| Estados | `Reports/AttendanceMatrix.cs` (`MatrixStatus`, `StatusOf`) | Los de la leyenda de 04 que el hecho diario sabe decir en F1, en su orden: Asistió, Incompleta, En revisión, Sin registro (donde 04 tiene "Falta", S3), Pendiente, Descanso, Festivo, Remoto, Sin horario, Exento y No vigente. Con los conjuntos de 04 §3.0 que ya usan las métricas de 32a (`E`, `R`, `PROG`, marcaje vigente, `ORPH`, `CERR`), así que una celda nunca contradice a MET-002, MET-004 o MET-058 de las mismas filas. Una fila sin los conteos de marcajes ni minutos trabajados (anterior a 32b-3) tiene estado `null`. |
| Celdas | `AttendanceMatrix.Cells` | Una por fecha del rango, para un solo trabajador (otro trabajador en las filas lanza `ArgumentException`): estado, `worked` (`TRAB`, también en descanso o festivo), `provisional` (cuenta en `n_prov`), `corrected`, `disputed` y `noAgreement` (`null` sin la columna). Una fecha sin fila (sin relación vigente, antes de su alta o fuera del alcance de quien pregunta) es No vigente. |
| Totales de la fila | `AttendanceMatrix.Counts`, `ReportBuilder.Attendance` | Los días de cada estado en el orden de la leyenda, sin los que no aparecen ("días por categoría"), más las cifras de asistencia de 32d-1 con MET-003 nuevo (`expectedDays` = `\|EXP\|`, igual a MET-002 hasta BLK-F2-010) junto a MET-002 y la tasa con sus asistidos. |
| Totales por fecha | `AttendanceMatrix.Columns` | Sobre todas las filas del reporte, no solo las de la página: programados (`PROG`), presentes (Asistió, Incompleta, En revisión o Remoto: `ATT`) y sin registro (donde 04 cuenta los ausentes, S3). |
| Vista | `ReportCatalog.TryParseView`, `GetReportValidator` | `view=summary` (o sin él) o `matrix`; otra palabra es 400. `REP-004` es la matriz y con `view=summary` es 400; `attendance` con `view=matrix` es la matriz; `REP-005` y los demás reportes con `view=matrix` son 400. La matriz va por día y por trabajador: `granularity` distinta de `day` o `groupBy` distinto de `employee` es 400. Mensajes en es-MX sin repetir la entrada. |
| Respuesta | `Reports/ReportViews.cs` | `view` (`summary` o `matrix`) en todos los reportes; en la matriz, `reportCode` `REP-004`, `granularity` `day`, `groupBy` `employee`, `legend` (los estados en orden), `columns` (`date`, `scheduled`, `present`, `withoutRecord`) y en cada fila `matrix` con `cells` (`date`, `status`, `worked`, `provisional`, `corrected`, `disputed`, `noAgreement`) y `statusCounts` (`status`, `days`). En el resumen, `legend`, `columns` y `matrix` son `null`. `expectedDays` se agrega a las cifras de asistencia de todos los reportes. |
| Endpoint y cliente | `Reports/ReportEndpoints.cs`, `openapi/v1.json`, `packages/api-client` | Parámetro `view`; la descripción nombra REP-004. Cliente regenerado. |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Reports/AttendanceMatrixTests.cs` (6 casos y una teoría de 9) y una fila nueva en `ReportTests`:

- **RF-REP-003 CA1** en la quincena de León (32a): los estados del trabajador 0 con sus días por estado, MET-002 y MET-003 de 10 y la tasa de 4 de 10; los trabajadores 13 y 19 Incompleta el día 9, el 20 Incompleta, el 72 Descanso con `worked`, el 84 sin convenio;
- los totales de cada fecha suman lo mismo que `AttendanceMetrics` sobre las mismas filas (850 programados, 772 presentes y 78 sin registro);
- la precedencia: no vigente, exento, festivo, descanso y sin horario antes que el marcaje (un festivo que el trabajador fue designado a laborar sí está programado, art. 75); incompleta antes que en revisión, en revisión antes que remoto; sin marcaje, pendiente antes del cierre y sin registro después; sin conteos, `null`;
- una fecha sin fila es No vigente, y las filas de dos trabajadores lanzan;
- la leyenda en el orden de 04, y la vista con cada código y palabra (la teoría) y una palabra fuera del vocabulario.

De integración (SQL Server, en CI), `StructureEndpointsTests.Reports.cs`, `RF_REP_003_CA1_…`: Ana trabajó lunes y jueves en el centro y el miércoles en remoto, sin marcajes martes y viernes; Bruno tiene filas desde el miércoles. `attendance?view=matrix` da REP-004 con la leyenda, Ana `[Asistió, Sin registro, Remoto, Asistió, Sin registro]` con sus días por estado, MET-002 y MET-003 de 5 y la tasa con 3 asistidos, Bruno `[No vigente ×2, Asistió ×3]`, y los totales de cada fecha. `REP-004` sin vista es la matriz y `REP-005` el resumen sin `legend`, `columns` ni `matrix`; seis combinaciones de vista, agrupación y granularidad que no van juntas son 400 en su campo.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **`view=summary|matrix` distingue los dos reportes del alias `attendance`** (07 da al alias REP-005 y REP-004 sin decir cómo se elige); sin `view`, `attendance` es el resumen y `REP-004` la matriz. Se propone agregar `view` a la fila de `GET /reports/{reportCode}` de 07.
- `SUPUESTO:` **Un estado por celda, el primero que aplica**: no vigente; exento; sin programar (festivo, descanso, sin horario); y en un día programado con marcaje vigente, incompleta, luego en revisión, luego remoto, luego asistió (MET-004 cuenta los cuatro como asistidos, RN-030). Las banderas de la celda conservan lo que el estado no muestra (trabajado en descanso, provisional, corregido, en disputa, sin convenio).
- `SUPUESTO:` **Un día programado con solo marcajes huérfanos es Incompleta** (04 §3.0, A-07: un huérfano cuyo día cierra sin resolverse cuenta como jornada incompleta).
- `SUPUESTO:` (S3) **Sin las ausencias de BLK-F2-010 ni la puntualidad de BLK-F2-005 no hay Retardo, Falta preliminar, Falta, Avisó, Vacaciones, Incapacidad, Permiso, Licencia, Suspensión ni Viaje**: un día esperado cerrado sin marcaje vigente es "Sin registro" (nunca "Falta"), y uno sin cerrar es "Pendiente" (`CERR`, el mismo cierre de las métricas). Por lo mismo, no hay etiquetas enmascaradas para el jefe ("Aus" de Incapacidad y Suspensión) ni totales de retardos y faltas por fila.
- `SUPUESTO:` **Una fecha sin fila del trabajador, o fuera del alcance de quien pregunta (RF-REP-011), es No vigente**: la matriz no distingue "no tenía relación" de "no lo ves en esa fecha".
- `SUPUESTO:` **Las filas van por id del trabajador**, como en 32d-1 (el cursor no depende de nombres); 10,000 filas a lo más cuentan trabajadores.
- `SUPUESTO:` **La matriz solo va por día y por trabajador**; `granularity` o `groupBy` distintos son 400, no se ignoran.
- `SUPUESTO:` **Los totales por fecha son programados, presentes y sin registro** (donde 04 dice "presentes y ausentes"), sobre todo el reporte y no solo la página.
- `SUPUESTO:` **MET-003 (`DE = |EXP|`) es igual a MET-002 hasta BLK-F2-010**, porque `AUT` es vacío.
- `SUPUESTO:` **REP-004 se lee con todos los roles de `Report.View`, como REP-005 y REP-010** (32d-2): 04 §4 le da "J · RH · Aud", pero su audiencia frente a la matriz de permisos queda para el dueño junto con la de esos dos reportes (PREGUNTA ABIERTA de 32d-2). `ReportCatalog.AudienceOf` va por tipo de reporte, así que fijarla es una línea.
- `SUPUESTO:` **El filtro por estado de REP-004 ("comunes + estado") no va en esta parte**: la web filtra las filas de la página; un filtro en el servidor necesita decidir si es "algún día con ese estado" o "solo esas celdas".

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-003 CA1 (la matriz de una quincena con leyenda y totales por trabajador) | `AttendanceMatrix`, `GetReportHandler` | `AttendanceMatrixTests.RF_REP_003_CA1_…`, `StructureEndpointsReportsTests.RF_REP_003_CA1_…` |
| 04 REP-004 (estados con icono y abreviatura, totales por fila y por columna) | `MatrixStatus`, `AttendanceMatrix.Counts`, `AttendanceMatrix.Columns` | `AttendanceMatrixTests.The_totals_of_each_date_…`, `AttendanceMatrixTests.A_cell_takes_the_first_status_…`, `AttendanceMatrixTests.The_legend_…` |
| 04 MET-003 | `ReportBuilder.Attendance` | `AttendanceMatrixTests.RF_REP_003_CA1_…`, `StructureEndpointsReportsTests.RF_REP_003_CA1_…` |
| 07 alias `attendance` (REP-005 · REP-004), vista | `ReportCatalog.TryFind`, `ReportCatalog.TryParseView`, `GetReportValidator` | `AttendanceMatrixTests.The_view_goes_with_the_report`, `ReportTests` (fila de REP-004), `StructureEndpointsReportsTests.RF_REP_003_CA1_…` |
| RF-REP-011 (una fecha fuera del alcance es No vigente) | `ReportReach` (32d-1), `AttendanceMatrix.Cells` | `AttendanceMatrixTests.A_date_without_a_row_…` |

### MINOR de la revisión de [#324](https://github.com/Eduard0corona/ChecadorDigital/pull/324)

| Qué | Dónde | Cómo |
|---|---|---|
| El corte de MET-045 de un periodo que todavía no empieza era hoy, una fecha fuera del periodo: las semanas futuras de un mes en curso (o un `from` posterior a hoy) daban `%Convenio` sobre 0 personas y `PendReaceptación`/`SinConvenio` en 0, que parece "nadie sin convenio" (04 §1: sin fuente no es 0). | `ReportBuilder.CutOf`, `RecordQualityMetrics.Calculate`, `ReportBuilder.Figures`, `GetReportHandler` (`HighlightsAsync`), `ReportRecordQualityView.AgreementCut` | Un periodo cuyo inicio es posterior a hoy no tiene corte (`null`): `agreementCut` es `null`, `agreementRate`, `pendingReacceptance` y `withoutAgreement` son `null` ("no disponible") y no hay destacados. `%JornadasSinConvenio`, que no lee el corte, sigue igual. Un periodo que empieza hoy está en curso. `agreementCut` pasa a admitir `null` en el contrato (cliente regenerado). Prueba `RecordQualityReportTests.A_period_that_has_not_started_…`. |
| El tope de 200 centros de los destacados no tenía prueba. | `RecordQualityHighlights.Of` | `RecordQualityReportTests.The_highlights_are_at_most_200_work_sites_…`: con 201 centros bajo el umbral quedan 200, fuera el de mejor tasa aunque tenga el id menor; con los 201 en 0 % queda fuera el de id mayor. |

## 10. Exportación CSV de los reportes en pantalla (parte 32e-1)

`GET /api/v1/reports/{reportCode}/export` (API-Reports, `Reports_Export`): el mismo reporte que `GET /reports/{reportCode}` con los mismos parámetros (salvo `limit` y `cursor`: van todas las filas) en un CSV UTF-8 con BOM y CR LF (RF-REP-012 en su parte síncrona, CA2). Exige autenticación reciente (≤ 10 min, 07 §2.2 "exportaciones") y deja una entrada `ReportExported` en la bitácora con los filtros, las líneas y el SHA-256 del archivo. Sin migraciones ni logs nuevos; un permiso nuevo en la matriz (`Report.Export`, versión 7).

| Qué | Dónde | Cómo |
|---|---|---|
| Permiso | `Permissions.ReportExport`, `PermissionMatrix` (versión 7) | `Report.Export` con los roles de la fila `POST /exports/reports` de 07 (MGR, HR, ADM, PAY, AUD): jefe con su equipo (T), RH (O), administrador (A), nómina (O) y auditor (O). No es una fila de 07 §2.3, como la aceptación en papel de 20g; el trabajador con solo sus registros y `ExecutiveViewer` (solo agregados, D40) no lo tienen, así que la matriz responde 403 y SEC-029 lo comprueba. |
| Endpoint | `Reports/ReportEndpoints.cs` | Ruta propia `…/export` (07 no define una ruta síncrona; ver supuestos): `RequireRecentAuthentication()` (401 `ReauthenticationRequired` con el reto de RFC 9470), cuota `reports`, `no-store`, `text/csv` y `Content-Disposition` con `REP-###_desde_hasta.csv` (sin datos personales). `format=csv` (o nada); `xlsx` y `pdf` son 422 `ReportOptionNotAvailable`; `separator=comma\|semicolon\|tab` (`comma` sin él). REP-019 se exporta con el alcance de los roles de su audiencia (`ScopeForAsync`, el mismo que la lectura desde 32d-2): RH, el administrador y el auditor; el jefe y nómina reciben 404 como un reporte que no existe. |
| Comando | `Reports/ExportReport.cs` (`ExportReportCommand`, `ExportReportValidator`, `ExportReportHandler`) | Un comando para que la bitácora vaya en la transacción del comando (`IAuditTrail` al final). El validador es el del reporte más el formato y el separador. El handler pide el reporte a `GetReportHandler` con `EveryRow` (sin página ni cursor), corta en 10,000 líneas de datos (422 `ReportTooLarge`, sin bitácora), escribe en memoria y calcula el SHA-256. El handler no rechaza a un rol de la matriz (SEC-029): un alcance que no llega a nadie (un jefe sin expediente de trabajador) exporta el reporte vacío que le muestra la pantalla, con su encabezado y su línea `Total`. |
| Todas las filas | `Reports/GetReport.cs` | `GetReportQuery.EveryRow` (no es parte del cursor ni de la API) devuelve todas las filas en una página; los nombres se leen en lotes de 200 (`ReportStructureLimits.MaxNames`, el tope de las lecturas de Organización). |
| Tabla | `Reports/ReportCsv.cs` | Un resumen lleva las columnas del grupo (`Id del centro de trabajo`, `Centro de trabajo`, …; `Id del grupo`/`Grupo` sin `groupBy`), `Desde`, `Hasta`, `Trabajadores`, `Días-trabajador`, las métricas del tipo de reporte con encabezados en es-MX y los días de cada bandera; una línea por fila y una última línea `Total` con los totales de la pantalla. La matriz va en formato largo: una línea por trabajador y fecha con `Estado` (Asistió, Incompleta, En revisión, Sin registro, Pendiente, Descanso, Festivo, Remoto, Sin horario, Exento, No vigente), `Abreviatura` (A, I, ?, SR, …, D, Fe, Rm, SH, Ex, —), `Trabajó` y las banderas en `Sí`/`No`. |
| Escritura | `Domain/Exports/CsvExportWriter.cs` | Una sobrecarga para una tabla que no es de plantilla, con el mismo BOM, CR LF, comillas de RFC 4180 y apóstrofo ante `=`, `+`, `-`, `@`, tabulador o retorno al inicio, solo en las columnas de texto que escribe una persona (el nombre del grupo). Las cifras van con punto, sin separador de miles (cultura invariante): una diferencia negativa sigue siendo número. |
| Cliente | `openapi/v1.json`, `packages/api-client` | Operación `Reports_Export` (`x-permission: Report.Export`); cliente regenerado. |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Reports/ReportExportTests.cs` (13 casos y 5 teorías, 36 en total) y la fila de `Report.Export` en `PermissionMatrixTranscriptionTests`:

- **RF-REP-012 CA2**: el BOM `EF BB BF`, los encabezados con acentos y el archivo completo de un resumen por centro con su línea `Total`;
- **TST-091** (en su parte): la línea `Total` lleva los totales de la pantalla, no la suma de sus filas (un trabajador en dos centros cuenta una vez);
- una métrica sin fuente es una celda vacía, nunca 0; las columnas del grupo según `groupBy`; las de cada tipo de reporte (REP-010 con la diferencia negativa, REP-019 con el corte del convenio);
- un nombre que empieza como fórmula no se ejecuta y una cifra negativa no se protege; el separador configurable (`;` y tabulador);
- la matriz en formato largo con sus etiquetas, abreviaturas y banderas; cada estado de la leyenda con su etiqueta y una abreviatura propia (RNF-014: nunca solo color);
- el formato, el separador y el validador;
- el handler: todas las filas sin página, el nombre del archivo, las líneas, el SHA-256 del contenido y la entrada de bitácora con el código, el rango, el separador, los filtros y los cambios `lines` y `sha256`, sin nombres; las líneas de la matriz; un error del reporte se devuelve tal cual; un alcance vacío exporta el encabezado y `Total`, sin 403; 422 para XLSX y PDF; 10,100 líneas son 422 sin bitácora y 10,000 son un archivo; una fila con otro número de celdas lanza.

De integración (SQL Server, en CI), `StructureEndpointsTests.ReportExport.cs`, con el reloj real (la autenticación reciente compara el inicio de sesión del token con él): el resumen por centro con `;` es `text/csv; charset=utf-8`, `REP-005_2026-11-02_2026-11-06.csv`, `no-store`, con BOM, una línea del centro y `Total` con los trabajadores y días-trabajador de la pantalla; la matriz trae 10 líneas (2 trabajadores × 5 fechas) con No vigente antes del alta de Bruno; dos entradas `ReportExported` con sus filtros y el SHA-256 del archivo, sin nombres; XLSX 422, un separador fuera de 07 400; `ExecutiveViewer` 403; nómina exporta asistencia pero `record-quality` y `REP-019` le dan 404 sin datos ni entrada en la bitácora, y el administrador exporta `REP-019_2026-11-02_2026-11-06.csv`; once minutos después del inicio de sesión, 401 `ReauthenticationRequired` sin otra entrada en la bitácora. TST-050: fixture de `Reports_Export` en `OperationFixtures` (los mismos filtros que `Reports_Get`) y la operación en la lista de SEC-003.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Ruta propia `GET /reports/{reportCode}/export` en lugar de `?format=csv` sobre `GET /reports/{reportCode}`** (el plan decía lo segundo): la reautenticación y el permiso son metadatos del endpoint, la respuesta es otro tipo (`text/csv`, no `ReportView`) y el cliente generado queda limpio. 07 solo define `POST /exports/reports` asíncrono; se propone agregar la fila síncrona a 07.
- `SUPUESTO:` **Permiso `Report.Export` con los roles de `POST /exports/reports` en 07** (MGR, HR, ADM, PAY, AUD), no `Report.View`: el trabajador (S propios) y `ExecutiveViewer` (G, D40: "nunca exportación para EXE") tienen `Report.View` pero no exportan, y la matriz de SEC-029 exige que un rol dentro de `x-roles` no reciba 403. Se propone agregar la fila "API-Exports (reportes)" a 07 §2.3.
- `SUPUESTO:` **REP-019 se exporta solo con la audiencia de 04 §4** ("RH · Dir (agregado) · Aud", más el administrador; 32d-2): de quienes tienen `Report.Export`, RH, el administrador y el auditor; el jefe y nómina reciben 404, igual que al leerlo. Dirección no exporta (D40). Los otros reportes siguen con todos los roles de `Report.Export` mientras el dueño no fije sus audiencias (PREGUNTA ABIERTA de 32d-2).
- `SUPUESTO:` **10,000 líneas de datos como tope síncrono** (10 BLK-F1-032, "exportación síncrona ≤ 10,000 filas"); la matriz cuenta una por trabajador y fecha. Más es 422 `ReportTooLarge`: el `POST /exports/reports` asíncrono (07) llega cuando existan las piezas de 029 que necesita.
- `SUPUESTO:` **XLSX y PDF son 422 `ReportOptionNotAvailable`** hasta que entren MiniExcel y QuestPDF (29h, revisión G2b pendiente). Desde 32j-1 (§19) el XLSX se pide en segundo plano; esta exportación síncrona sigue en 422 para los dos, como pide 07, y el PDF espera a 29h-2 (D62).
- `SUPUESTO:` **Un resumen lleva una última línea `Total`** con los totales del rango tal como los muestra la pantalla (cada trabajador-día una vez), y **la matriz va en formato largo** (04: "trabajador–fecha–estado") sin repetir sus totales.
- `SUPUESTO:` **Una métrica va como su valor** (tasa de 0 a 1, horas o conteo) y una métrica sin fuente como celda vacía; numerador, denominador, `n_prov` y `n_disp` de cada métrica no van en el archivo (sí los días de cada bandera).
- `SUPUESTO:` **El archivo se escribe en memoria** (10,000 líneas son unos pocos megabytes) para que su SHA-256 vaya en la bitácora antes de responder; el archivo no se guarda.
- `SUPUESTO:` **La entrada de bitácora es `ReportExported` sobre la entidad `Report` con el código de 04 como id**; su alcance lleva código, rango, granularidad, agrupación, vista, formato, separador y los ids de los filtros, y sus cambios las líneas y el SHA-256 (PRV-035: nada personal).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-012 CA2 (acentos de un CSV en es-MX) | `CsvExportWriter.WriteAsync` (tabla), `ReportCsv` | `ReportExportTests.RF_REP_012_CA2_…`, `StructureEndpointsReportExportTests.RF_REP_012_…` |
| RF-REP-012 (separador configurable, bitácora con filtros) | `ReportExports.TryParseSeparator`, `ExportReportHandler` | `ReportExportTests.RF_REP_012_the_separator_…`, `ReportExportTests.An_export_writes_every_row_…`, `StructureEndpointsReportExportTests.RF_REP_012_…` |
| 10 BLK-F1-032 (síncrona ≤ 10,000 filas), 07 `ReportTooLarge` | `ExportReportHandler` | `ReportExportTests.More_than_10000_lines_…` |
| 07 §2.2 (reautenticación para exportaciones), SEC-054 | `ReportEndpoints` (`RequireRecentAuthentication`) | `StructureEndpointsReportExportTests.RF_REP_012_…` |
| 07 `POST /exports/reports` (roles), D40, SEC-028, SEC-029 | `Permissions.ReportExport`, `PermissionMatrix` | `PermissionMatrixTranscriptionTests`, `ReportExportTests.SEC_029_…`, `StructureEndpointsReportExportTests.RF_REP_012_…`, TST-050 (`Reports_Export`) |
| 04 §4 (audiencia de REP-019) en la exportación | `ReportEndpoints.ScopeForAsync`, `ReportCatalog.AudienceOf` | `StructureEndpointsReportExportTests.RF_REP_012_…` (nómina 404, administrador 200) |
| TST-091 (en su parte: el archivo suma como la pantalla) | `ReportCsv.Summary` | `ReportExportTests.TST_091_…`, `StructureEndpointsReportExportTests.RF_REP_012_…` |
| RNF-014 (estado con texto y abreviatura, nunca solo color) | `ReportCsv.Text` | `ReportExportTests.RNF_014_…` |
| SEC-003 (ids de otro tenant) | `GetReportHandler` (32d-1) | TST-050 `SEC_003_…` con `Reports_Export` |

### MINOR de la revisión de [#325](https://github.com/Eduard0corona/ChecadorDigital/pull/325)

| Qué | Dónde | Cómo |
|---|---|---|
| Ninguna prueba pedía la matriz con `granularity=day` y `groupBy=employee` explícitos: solo se probaban los rechazos, así que quitar `"day"` o `"employee"` del validador dejaba la suite en verde y daba 400 a la web que los manda. | `GetReportValidator` (32d-1b) | `AttendanceMatrixTests.The_matrix_is_by_day_and_by_worker_and_saying_so_is_no_error` (teoría de 8 filas: aceptados sin valor, vacíos o con `day`/`employee`; rechazos por campo; el resumen sigue aceptando otra granularidad y agrupación) y, en `StructureEndpointsReportsTests.RF_REP_003_CA1_…`, `attendance?view=matrix&granularity=day&groupBy=employee` da 200 con REP-004 y sus 2 filas. |

## 11. CSV de la lista de "Mi equipo hoy" (parte 32e-2)

`GET /api/v1/team/today/export` (API-Team, `Team_TodayExport`): la lista de `GET /team/today` (32c-2) con los mismos parámetros `scope`, `shift` y `date` (sin `limit` ni `cursor`: van todas las personas, en el orden de urgencia de la pantalla) en un CSV UTF-8 con BOM y CR LF (04 REP-003, "CSV de la lista"; UX-050 "Exportar lista (CSV)"; RF-REP-012 en su parte síncrona). Como 32e-1, exige autenticación reciente y deja una entrada `ReportExported` en la bitácora. Sin migraciones ni logs nuevos; un permiso nuevo en la matriz (`Team.Export`, versión 8).

| Qué | Dónde | Cómo |
|---|---|---|
| Permiso | `Permissions.TeamExport`, `PermissionMatrix` (versión 8) | `Team.Export` con los roles de `GET /team/today` en 07 (MGR, HR, ADM): jefe con su equipo (T), RH (O) y administrador (A). El soporte lee `Team.View` (`Support()`) pero no exporta. |
| Endpoint | `Dashboards/DashboardEndpoints.cs` | Ruta propia `…/export` junto a la lista (07 no la define; ver supuestos): `RequireRecentAuthentication()`, cuota `reports`, `no-store`, `text/csv` y `Content-Disposition` con `REP-003_fecha.csv` o `REP-003_fecha_HHmm.csv` con turno (sin datos personales). `separator=comma\|semicolon\|tab` (`comma` sin él). |
| Tablero compartido | `Dashboards/GetTeamToday.cs` (`ITeamTodayBoards`, `TeamTodayBoards`) | La lectura del tablero de 32c-2 (validación de `scope`, `shift` y `date` de hoy o ayer, armado del equipo y caché de 30 s) sale del handler de la lista a un servicio con alcance de petición, para que la lista y el CSV lean el mismo tablero en caché. La lista no cambia. |
| Comando | `Dashboards/ExportTeamToday.cs` (`ExportTeamTodayCommand`, `ExportTeamTodayValidator`, `ExportTeamTodayHandler`) | Un comando para que la bitácora vaya en su transacción. El validador es el de la lista más el separador. El handler lee el tablero una vez, corta en 10,000 personas (422 `ReportTooLarge` antes de leer un nombre, sin bitácora), lee los nombres en lotes de 200 (`IOrganizationQueries.MaxEmployeeDisplayNames`), escribe en memoria y calcula el SHA-256. Como 32e-1, no rechaza a un rol de la matriz (SEC-029): un alcance que no llega a nadie exporta el encabezado solo. |
| Tabla | `TeamTodayCsv` | `Id del trabajador`, `Trabajador`, `Estado` (Sin registrar, Por llegar, Trabajando, En pausa, Salió, No programado hoy: las palabras de UX-050, nunca "Falta"), `Entrada` y `Entrada programada` en `HH:mm` de la zona del centro de cada persona, `Zona horaria`, `Modalidad` (Presencial, Remoto, Campo) y `En revisión`, `Marcaje faltante` y `Sin convenio` en `Sí`/`No`. Solo el nombre es texto que escribe una persona: solo él lleva el apóstrofo ante una fórmula. Los contadores del encabezado no van. |
| Cliente | `openapi/v1.json`, `packages/api-client` | Operación `Team_TodayExport` (`x-permission: Team.Export`, `x-roles: MGR, HR, ADM`); cliente regenerado. TST-050: fixture de `Team_TodayExport` en `OperationFixtures` (sin ids, como `Team_Today`). |

Pruebas: unitarias en `tests/Jornada.Modules.Reporting.Tests/Dashboards/TeamTodayExportTests.cs` (9 casos y 1 teoría, 15 en total) y la fila de `Team.Export` en `PermissionMatrixTranscriptionTests`:

- **RF-REP-012 CA2**: el archivo exacto con BOM, encabezados con acentos, "Ñandú Pérez", la hora en la zona de Tijuana y las banderas en es-MX;
- cada estado con su palabra de UX-050 y un estado fuera del vocabulario lanza; una modalidad desconocida pasa tal cual;
- un nombre que empieza como fórmula no se ejecuta y uno con el separador va entre comillas; el nombre del archivo es código, fecha y turno;
- el handler: 450 personas leen el tablero una vez y los nombres en lotes de 200, 200 y 50, y la entrada de bitácora va al final con el código, la fecha, el alcance, el turno, el formato y el separador, y los cambios `lines` y `sha256`, sin nombres; un tablero rechazado es ese error sin nombres ni bitácora; 10,001 personas son 422 sin leer un nombre y 10,000 son un archivo; un alcance vacío exporta el encabezado, sin 403;
- el validador.

De integración (SQL Server, en CI), `StructureEndpointsTests.TeamTodayExport.cs`, con el reloj real: la lista de un jefe con tabulador es `text/csv`, `REP-003_fecha.csv`, `no-store`, con BOM, encabezado y una línea por persona en el orden de la pantalla (Bruno sin registrar antes que Ana trabajando); una entrada `ReportExported` con la fecha, el separador y el SHA-256, sin nombres; `separator=pipe` y una fecha de hace tres días son 400; el trabajador 403; once minutos después del inicio de sesión, 401 sin otra entrada en la bitácora.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Ruta propia `GET /team/today/export`** junto a la lista, como `…/export` de 32e-1, en lugar de `GET /reports/REP-003` (que sigue siendo 404): REP-003 es una lista de personas, no grupos × periodos, y su pantalla ya es `/team/today`. Se propone agregar la fila a 07 API-Team.
- `SUPUESTO:` **Permiso `Team.Export` con los roles de `GET /team/today` en 07** (MGR, HR, ADM) sin el soporte, que lee `Team.View` para atender un caso pero no se lleva la lista. Se propone agregar la fila "API-Team (exportación)" a 07 §2.3.
- `SUPUESTO:` **El archivo es el tablero completo leído una vez, sin los contadores del encabezado**: cada línea es una persona de la pantalla; los contadores ya están en el tablero del día (32c-1) y no son filas.
- `SUPUESTO:` **10,000 personas como tope síncrono**, como las líneas de 32e-1; más es 422 `ReportTooLarge` con el mensaje "elige un turno o tu equipo directo".
- `SUPUESTO:` **Nunca un 403 a un rol de la matriz** (SEC-029): un jefe sin expediente de trabajador exporta el encabezado solo, como la pantalla le muestra la lista vacía.
- `SUPUESTO:` **La entrada de bitácora es `ReportExported` sobre `Report` con id `REP-003`**; su alcance lleva la fecha del tablero y la pedida, el alcance, el turno del tablero, el formato y el separador, y sus cambios las líneas y el SHA-256 (PRV-035: nada personal).
- `SUPUESTO:` **Una modalidad fuera del vocabulario pasa tal cual** (una modalidad nueva no rompe la exportación); un estado fuera del vocabulario lanza: es un error de programación, porque los estados salen del mismo módulo.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 04 REP-003 (CSV de la lista), RF-REP-012 CA2 | `TeamTodayCsv`, `CsvExportWriter.WriteAsync` (tabla) | `TeamTodayExportTests.RF_REP_012_CA2_…`, `StructureEndpointsTeamTodayExportTests.RF_REP_012_…` |
| UX-050 (palabras del estado; "Exportar lista (CSV)") | `TeamTodayCsv.State` | `TeamTodayExportTests.S3_…`, `TeamTodayExportTests.A_state_or_a_work_mode_outside_the_vocabulary` |
| RF-REP-012 (separador configurable, bitácora con filtros) | `ExportTeamTodayHandler` | `TeamTodayExportTests.An_export_reads_the_board_once_…`, `StructureEndpointsTeamTodayExportTests.RF_REP_012_…` |
| 10 BLK-F1-032 (síncrona ≤ 10,000 filas), 07 `ReportTooLarge` | `ExportTeamTodayHandler` | `TeamTodayExportTests.More_than_10000_people_…` |
| 07 §2.2 (reautenticación para exportaciones), SEC-054 | `DashboardEndpoints` (`RequireRecentAuthentication`) | `StructureEndpointsTeamTodayExportTests.RF_REP_012_…` |
| 07 `GET /team/today` (roles), SEC-028, SEC-029 | `Permissions.TeamExport`, `PermissionMatrix` | `PermissionMatrixTranscriptionTests`, `TeamTodayExportTests.SEC_029_…`, `StructureEndpointsTeamTodayExportTests.RF_REP_012_…`, TST-050 (`Team_TodayExport`) |
| OWASP, inyección de fórmulas en CSV (como el escritor de 29a) | `CsvExportWriter` (texto protegido) | `TeamTodayExportTests.SEC_a_name_that_starts_a_formula_…` |

## 12. Inicio de RH: `KpiTile` y UX-070 básico (parte 32g-1)

El inicio de la web (`/`) de quien tiene `Organization.View` sobre otros (RH, el administrador y el auditor) es ahora UX-070 básico: la fila **Hoy** con el tablero del día de 32c-1 (`GET /api/v1/dashboards/today`) y la fila **Defendibilidad del registro** con REP-019 de 32d-2 (`GET /api/v1/reports/record-quality`), las dos con el compuesto nuevo `KpiTile` (09 §2.4). Solo web: sin cambios en el backend, sin migraciones, sin permisos nuevos y sin dependencias npm nuevas. El cliente generado ya tenía las dos operaciones; para el ETag se agrega una función escrita a mano en el _mutator_ del cliente.

| Qué | Dónde | Cómo |
|---|---|---|
| Compuesto | `packages/ui-web/src/compounds/KpiTile.tsx` (exportado en `index.ts`) | Etiqueta, cifra con `tabular-nums` y, si la hay, la variación en texto con su flecha (`delta`, `trendText`), nunca solo color. Con `href`, la tarjeta entera es el enlace y su nombre accesible es completo: "Sin registrar: 3. Ver lista" (UX-070 A11y; empieza con la etiqueta visible, WCAG 2.5.3); `actionText` ("Ver detalle" por omisión) y `linkComponent` para el `Link` del router. Sin `href` es un `role="group"` con el mismo nombre, sin la acción. `value: null` se ve "—" y se dice "sin dato", nunca 0; `valueText` dice "412 de 440" donde se ve "412/440", solo sin enlace: un enlace dice su cifra como se ve. Las partes van separadas por espacios que no se dibujan, para que el texto visible ("Sin registrar 3") quede dentro del nombre (WCAG 2.5.3, regla `label-content-name-mismatch` de axe). |
| Página de referencia | `apps/web/src/pages/reference/ReferencePage.tsx` (sección "Indicadores"), `apps/web/REFERENCE.md` (patrón "Indicador") | Cuatro mosaicos de ejemplo: con `valueText`, con enlace a la lista de la misma página, con tendencia y sin dato. El paso 6 de `web-sign-in.spec.ts` ya recorre la página con axe. |
| Inicio por rol | `apps/web/src/app/menu.ts` (`startsOnHrDashboard`), `apps/web/src/pages/pages.tsx` (`HomePage`) | S19: `Organization.View` sobre otros → UX-070. El trabajador sigue yendo a `/mi`; una sesión de plataforma (`Platform.View`) nunca cae en el tablero de un tenant; un jefe conserva el inicio que tenía (ver supuestos). Los permisos solo dan forma a la página: la API autoriza cada lectura (05 §8.5). |
| Fila "Hoy" | `apps/web/src/pages/home/dashboard.ts` (`useTodayBoard`, `nextBoardState`, `todayTiles`, `updatedText`), `HrDashboardPage.tsx` (`TodayRow`) | Solo con `Team.View` sobre otros: el auditor no la ve ni la pide. Presentes / Programados ("3/4", dicho "3 de 4"), Sin registrar, Retardos, En revisión y Kioscos sin conexión, en el orden de UX-070; un contador en `null` (S2) no lleva mosaico. La fecha del tablero y "Actualizado hace 20 s" (09 §6.5), recalculado cada segundo con el reloj del servidor y sin región viva. Se vuelve a leer cada 30 s (la caché de 32c-1) con `If-None-Match`: un 304 conserva las cifras y solo mueve "Actualizado hace…". Una relectura fallida conserva las cifras con un aviso (`role="status"`); un error sin cifras es `ErrorState` con "Reintentar" y el código de soporte. |
| Lectura condicional | `packages/api-client/src/mutator/fetch.ts` (`apiFetchConditional`, `ConditionalAnswer`), exportada en `index.ts` | El cliente generado no expone los encabezados. Junto a `apiFetch`, con su mismo transporte, reloj del servidor y `ApiProblem`, manda `If-None-Match` con la etiqueta anterior y devuelve el cuerpo con su ETag, o `notModified` en un 304. Un 304 sin etiqueta enviada es un error. `apiFetch` no cambia (solo se separan `send` y `bodyOf`); el código generado no se toca. |
| Fila "Defendibilidad del registro" | `dashboard.ts` (`monthToDate`, `qualityTiles`, `readsRecordQuality`), `HrDashboardPage.tsx` (`QualityRow`) | Con `Report.View` y un rol de la audiencia de REP-019 (RH, el administrador, el auditor o dirección; 04 §4 y 32d-2): soporte, que lee la organización, no la ve ni la pide. REP-019 del mes en curso hasta hoy en la Ciudad de México, por el reloj del servidor, pedido al abrir (S1). % con convenio aceptado (MET-045 al corte), jornadas en disputa (MET-044) y jornadas incompletas (MET-020), en el orden de UX-070; una métrica en `null` no lleva mosaico y una tasa sin base es "—". El encabezado dice "Del 01/12/2026 al 10/12/2026 · calculado 08:45" (`asOf` en la zona de referencia). |
| Tenant nuevo | `isEmptyTenant`, `HrDashboardPage` | En lugar de filas en cero: "Aún no hay registros. Completa el asistente para empezar." con "Ir al asistente" (`/configuracion/asistente`, UX-090) solo para quien tiene `Employer.Manage`. |
| Estados y textos | `HrDashboardPage`, `packages/i18n/src/es-MX.ts` (`kpi.*`, `page.home.today.*`, `page.home.quality.*`, `page.home.empty.*`, `page.home.zone`, `reference.kpi.*`) | Carga con `LoadingRows` mientras llega lo primero; cada fila con su propio error. Todos los textos con selectores tipados (RNF-015); las cifras con `Intl.NumberFormat` de es-MX ("1,204", "91.1%"). Nada de la persona en las direcciones: el reporte lleva solo `from` y `to`. |

Pruebas (Vitest; 37 nuevas):

- `packages/ui-web/src/compounds/KpiTile.test.tsx` (8): el enlace con su nombre completo, su `href`, `tabular-nums` y el texto visible "Sin registrar 3" dentro del nombre; un enlace con `valueText` dice la cifra como se ve; "Ver detalle" por omisión; el grupo sin enlace; un valor `null` es "—" y "sin dato", nunca 0; la variación en la tarjeta y en el nombre; `valueText`; `linkComponent` recibe `href` y `aria-label`;
- `packages/api-client/src/mutator/web.test.ts` (5 nuevas, 26 en el archivo): la primera lectura sin etiqueta devuelve el cuerpo y el ETag con las credenciales del mismo origen; con etiqueta, un 304 es `notModified`; un 304 sin ETag conserva la enviada; un 200 trae el cuerpo nuevo; un 429 y un 304 sin etiqueta enviada son `ApiProblem`;
- `apps/web/src/pages/home/dashboard.test.ts` (12): los mosaicos de "Hoy" en orden y sin los contadores en `null`; un conteo int64 como texto con miles ("1,204/1,250"), un cero como "0", Retardos y Kioscos cuando llegan; nunca "Ausentes" ni "Falta"; los mosaicos de defendibilidad, una métrica sin fuente fuera y una tasa sin base sin valor; quién lee REP-019 (los cuatro roles de su audiencia, también junto a otro rol, y ningún otro); el tenant nuevo (y que el tablero solo no basta); un 200 toma `asOf`, un 304 conserva el tablero con el momento de la respuesta y un 304 sin tablero lanza; "Actualizado hace…" en momento, segundos, minutos y "a las 09:00"; el mes en curso en la Ciudad de México (el 30-nov a las 23:30 ya es 1-dic en UTC); `countOf`;
- `apps/web/src/pages/home/HrDashboard.test.tsx` (11, con la app completa y una API falsa): RH ve las dos filas con los nombres completos de sus mosaicos, la fecha, "Actualizado hace 20 s", el periodo con "calculado 08:45", una sola lectura de REP-019 con `from=2026-12-01&to=2026-12-10`, ningún mosaico como enlace y nunca "Falta"; el auditor no tiene la fila "Hoy" ni pide el tablero; soporte, con `Report.View` pero fuera de la audiencia de REP-019, no tiene la fila "Defendibilidad del registro" ni la pide; el jefe y la plataforma conservan el inicio anterior sin pedir nada; los mosaicos sin fuente fuera y "Convenio aceptado: sin dato" con "—"; cada 30 s con el ETag: un 304 conserva las cifras y pasa a "Actualizado hace un momento", un 200 posterior las cambia ("4 de 4", "Actualizado hace 5 s") y la lectura siguiente manda el ETag nuevo; una relectura con 429 conserva las cifras con el aviso; un error inicial es `ErrorState` con "Código: 4BF9-2F35" sin afectar la otra fila, y "Reintentar" trae las cifras; el tenant nuevo con "Ir al asistente" para el administrador y sin el enlace para RH;
- `apps/web/src/pages/reference/ReferencePage.test.tsx` (1 nueva): la sección "Indicadores" con el enlace, `valueText`, la tendencia y el valor sin dato.

E2E: el paso 14 de `tests/e2e/specs/web-admin.spec.ts` abre "Inicio" desde el menú, espera los 200 de `GET /dashboards/today` y de `GET /reports/record-quality` (solo `from` y `to` en la dirección), ve el estado vacío o las filas, pasa axe y deja la captura `admin-inicio`. Corre en el job `e2e` de CI; no se corrió en local porque necesita SQL Server y los _hosts_.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Inicio por rol según S19, sin UX-050 todavía**: con `Organization.View` sobre otros, UX-070. Mientras no exista UX-050 "Mi equipo hoy" (parte 32g-2), quien tiene `Team.View` sin `Organization.View` (un jefe) conserva el inicio que tenía. Una sesión de plataforma nunca cae en el tablero de un tenant, aunque lea la organización. **Cerrado en la parte 32g-2 (§13):** el jefe empieza en UX-050.
- `SUPUESTO:` **Ningún mosaico es enlace todavía**: sus pantallas de destino (UX-050 en 32g-2, UX-111 en 32g-3, UX-071 y UX-072 con sus bloques) no existen, y un enlace a una sección que "llega con los siguientes pasos" no abre nada útil. `KpiTile` ya acepta `href` y `linkComponent`; las partes siguientes agregan el destino con el filtro aplicado (UX-070, "Acciones").
- `SUPUESTO:` **Sin `ScopeFilterBar` en esta parte**: el tablero del día filtra por centro y departamento pero no por razón social, y las opciones del alcance necesitan sus propias lecturas. La API ya aplica el alcance de cada persona (RF-REP-011, en el servidor). La fecha es siempre "Hoy".
- `SUPUESTO:` **Solo los mosaicos con fuente**: Retardos y Kioscos sin conexión aparecen solos cuando la API dé un valor (hoy llegan en `null`, S2); "Ausentes" no tiene contador hasta BLK-F2-010; correcciones esperando al trabajador, resúmenes semanales sin respuesta, excesos de jornada semanal y menores con tiempo excedente no tienen métrica en REP-019 todavía, así que tampoco hay indicador de severidad que mostrar (UX-070 lo pide con icono y palabra cuando exista). El banner normativo, "Pendientes de RH" y "Próximo cierre" quedan para sus bloques.
- `SUPUESTO:` **Qué dice "Actualizado hace…"**: tras un 200, el `asOf` del cuerpo (el momento de las cifras); tras un 304, el momento de la respuesta por el reloj del servidor, porque la API confirma que las cifras siguen vigentes. Menos de 5 s es "hace un momento"; después, segundos, minutos y, pasada una hora sin respuesta, "a las HH:mm" de la Ciudad de México.
- `SUPUESTO:` **El sondeo de 30 s se detiene con la página en segundo plano** (React Query sin `refetchIntervalInBackground`), y una relectura fallida conserva las cifras con un aviso en lugar de vaciar la fila.
- `SUPUESTO:` **La defendibilidad es el mes en curso al día** (04 §5: RH, "Hoy; mes"), en la zona de referencia y por el reloj del servidor, pedida al abrir y sin sondeo (S1); "calculado HH:mm" es el `asOf` de REP-019. Los `highlights` (con nombres de trabajadores) llegan en la respuesta pero no se muestran: son de UX-111 (32g-3).
- `SUPUESTO:` **Tenant nuevo = REP-019 sin días-trabajador en el mes y, para quien lee el tablero, nadie programado, presente ni sin registrar hoy.** El tablero solo no distingue un tenant nuevo de un día de descanso. El enlace al asistente solo con `Employer.Manage`, que es lo que exige su ruta.
- `SUPUESTO:` **Las horas y fechas de la página son de la zona de referencia** (`America/Mexico_City`, la de la exportación para la autoridad), y la página lo dice: "Las horas son de la Ciudad de México."
- `SUPUESTO:` **`apiFetchConditional` vive en el _mutator_ del cliente** (escrito a mano, no generado) y no en la página: reutiliza el transporte, el reloj del servidor y `ApiProblem` de `apiFetch`. Los _hooks_ generados siguen igual; el tablero usa su propia llave de caché (`TODAY_BOARD_KEY`), porque guarda el cuerpo con su ETag.
- `SUPUESTO:` **La fila "Defendibilidad del registro" sigue la audiencia de REP-019** (04 §4: RH, dirección agregada y auditoría, más el administrador; 32d-2): la web la pide solo si la sesión tiene uno de esos roles (`roles` de la sesión) además de `Report.View`, porque la API contesta 404 a cualquier otro. La lista de roles vive en `readsRecordQuality` y la reutiliza UX-111 (32g-3); la API sigue siendo la barrera.
- `SUPUESTO:` **En el E2E de CI la página muestra el estado vacío**: el job no corre `Jornada.Worker`, así que no se proyecta ningún hecho diario. El paso acepta también las filas, para una base local con el Worker.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-070 (filas "Hoy" y "Defendibilidad del registro", estado vacío → UX-090) | `HrDashboardPage`, `dashboard.ts` | `HrDashboard.test.tsx`, `dashboard.test.ts`, `web-admin.spec.ts` (paso 14) |
| 09 §2.4 `KpiTile`; UX-070 A11y (mosaico con nombre completo) | `KpiTile` | `KpiTile.test.tsx`, `ReferencePage.test.tsx` |
| RF-REP-001 (contadores del día, ≤ 60 s) | `todayTiles`, `useTodayBoard`, `TodayRow` | `dashboard.test.ts` (fila "Hoy"), `HrDashboard.test.tsx` |
| RF-REP-010 (defendibilidad: convenio aceptado, incompletas, en disputa) | `qualityTiles`, `monthToDate`, `QualityRow` | `dashboard.test.ts` (fila "Defendibilidad"), `HrDashboard.test.tsx` |
| RF-REP-011 y 05 §8.5 (alcance en el servidor; la UI no es la barrera); S19 | `startsOnHrDashboard`, `useHoldsOverOthers` | `HrDashboard.test.tsx` (auditor, jefe y plataforma) |
| 04 §4 (audiencia de REP-019: RH · Dir · Aud) | `readsRecordQuality`, `HrDashboardPage` | `dashboard.test.ts`, `HrDashboard.test.tsx` (soporte) |
| 09 §6.5 ("Actualizado hace 20 s"); 07 ETag y 304 del tablero | `apiFetchConditional`, `nextBoardState`, `updatedText`, `UpdatedAgo` | `web.test.ts` (lectura condicional), `dashboard.test.ts`, `HrDashboard.test.tsx` (304) |
| S2 (sin fuente no es 0); "Sin registro", nunca "Falta" | `todayTiles`, `qualityTiles`, `KpiTile` | `dashboard.test.ts`, `HrDashboard.test.tsx`, `KpiTile.test.tsx` |
| 09 §2.5 (carga, error con código de soporte, vacío) | `HrDashboardPage`, `TodayRow`, `QualityRow` | `HrDashboard.test.tsx` |
| RNF-014, RNF-015, TST-111 | `KpiTile`, `es-MX.ts` | `KpiTile.test.tsx`, `jornada/no-literal-ui-text`, axe en `web-admin.spec.ts` (paso 14) y `web-sign-in.spec.ts` (paso 6) |

## 13. Mi equipo hoy en la web (parte 32g-2)

La web tiene ahora UX-050 "Mi equipo hoy" en `/equipo`. Es la página de inicio del jefe (S19: con `Team.View` y sin `Organization.View`, UX-050) y una sección del menú para quien tiene `Team.View` sobre otros (jefe, RH, administrador y soporte). Lee `GET /api/v1/team/today` (32c-2) por páginas, con ETag cada 30 s, y exporta la lista con `GET /api/v1/team/today/export` (32e-2). Solo web: sin cambios en el backend, sin migraciones, sin permisos nuevos y sin dependencias npm nuevas. Para el CSV se agrega al _mutator_ del cliente una función escrita a mano que entrega el archivo tal como llega.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta, menú e inicio por rol | `apps/web/src/app/menu.ts` (`TEAM_TODAY_PATH`, `startsOnTeamToday`), `apps/web/src/app/App.tsx`, `apps/web/src/pages/pages.tsx` (`HomePage`) | Entrada "Mi equipo hoy" (ícono `users-round`) con `Team.View` sobre otros, después de "Inicio". `/` lleva al jefe a `/equipo`, y su menú no muestra "Inicio" (09 §3.4: "Mi equipo hoy — página de inicio del jefe"). RH, el administrador y el auditor siguen en UX-070, el trabajador en `/mi`, y una sesión de plataforma nunca cae en un tenant. La ruta pide `Team.View` como las demás secciones, pero la API decide qué lee cada quien (05 §8.5). |
| Lista | `apps/web/src/pages/team/team.ts` (`useTeamToday`, `nextTeamPage`, `previousPage`, `peopleOf`), `TeamTodayPage.tsx` | `useInfiniteQuery` con páginas de hasta 200 personas; "Cargar más personas" sigue `nextCursor`. Cada 30 s (09 §6.5, la caché de 32c-2) se releen las páginas cargadas, cada una con el ETag de su respuesta anterior (`apiFetchConditional` de 32g-1). Un 304 conserva la página y solo mueve "Actualizado hace…". Una persona que llega dos veces entre páginas se muestra una sola vez. Al cambiar de turno o de alcance, la lista anterior se queda en pantalla ("Actualizando…") hasta que llega la nueva, así que los selectores no se desmontan bajo el foco. |
| Turno y alcance | `ChoiceForm` | El turno aparece solo si la fecha tiene turnos ("Todo el día", "Turno 22:00 · 2 personas"). El alcance ofrece "Todas las personas que alcanzas", "Solo tu equipo directo" y "Toda tu cadena de mando". Van a la API como `shift` y `scope`, y no hay nada más en la dirección. |
| Contadores | `teamTiles`, `KpiTile` (`onToggle`, `pressed`, `detail`) | En el orden de UX-050 y solo los que tienen fuente (S2). Presentes ("1 trabajando · 1 en pausa"), Sin registrar y En revisión filtran la lista al tocarlos: la tarjeta es un botón de alternar (`aria-pressed`) que dice "Filtro aplicado" con una palomita. La lista dice "Solo «Sin registrar»: 1 de 6 personas cargadas." y ofrece "Quitar el filtro", que devuelve el foco al encabezado "Personas". Cada contador tiene su nombre completo: "Sin registrar: 3 personas. Filtrar la lista", y "Sin registrar: 3 personas. Filtro aplicado. Filtrar la lista" cuando está activo. El botón no lleva `aria-label`: su nombre es su propio texto, la frase entera solo para el lector de pantalla y las partes dibujadas ocultas a él, porque un `aria-label` debe contener el texto visible como una sola frase (WCAG 2.5.3, regla `label-content-name-mismatch` de axe) y "3 personas, 1 trabajando" no contiene "3 1 trabajando". |
| Personas | `PeopleTable`, `PresenceBadge`, `PersonTime`, `WorkMode`, `Flags` | Una tabla con encabezados, en el orden de urgencia de la API. Las iniciales son decorativas. El nombre no era enlace (S17) porque UX-055 no existía; desde la parte 22b de BLK-F1-022 (PR #453) enlaza a la semana de la persona en UX-055 para quien tiene `Punch.View`, y sin ese permiso sigue sin enlace. El estado va con ícono y la palabra de UX-050 (Sin registrar, Por llegar, Trabajando, En pausa, Salió, No programado hoy; nunca "Falta"). La hora es "Entrada 08:57" o "Entrada programada 08:30", con `TimeWithZone` en la zona del centro de cada persona. La modalidad va con ícono y palabra, y las banderas como palabras (En revisión, Marcaje faltante, Sin convenio aceptado) o "Ninguna". |
| Región viva | `useNotRegisteredAnnouncement` | Una sola región `aria-live="polite"`, siempre en la página. Dice "Sin registrar: ahora 2 personas" cuando ese contador cambia entre dos lecturas del mismo turno y alcance (UX-050 A11y). No se anuncian la primera lectura, otro turno o alcance, los demás contadores, "Actualizado hace…" ni la nota de relectura fallida. |
| Exportar | `ExportList`, `ExportFailureView`; `packages/api-client/src/mutator/fetch.ts` (`apiFetchFile`, `fileNameOf`, `ApiFile`), exportados en `index.ts` | "Exportar lista (CSV)" solo con `Team.Export` sobre otros, así que el soporte no lo ve. Pide el CSV del turno y el alcance elegidos con el separador por omisión de la API (coma). Lo guarda tal como llega, BOM incluido, con el nombre de `Content-Disposition` (`REP-003_2026-12-10_2200.csv`), y lo confirma en un `role="status"` propio. Errores: un 401 muestra el aviso de reautenticación existente (`ReauthNotice`, "Confirmar mi identidad", que vuelve a `/equipo`); un 422 `ReportTooLarge`, "La lista es demasiado grande"; un 429, "Espera un momento" con los segundos de `Retry-After`; sin red, un 403 o cualquier otro error, `ErrorState` (con código de soporte en el último caso). El `teamTodayExport` generado lee el cuerpo como texto y perdería el BOM; por eso existe `apiFetchFile`. |
| Estados y textos | `TeamTodayPage`, `packages/i18n/src/es-MX.ts` (`nav.teamToday`, `kpi.filter`, `kpi.applied`, `page.teamToday.*`) | Carga con `LoadingRows`. Un error muestra "Reintentar" y el código de soporte (un 403, "Sin acceso"). El estado vacío dice "Hoy no hay nadie programado en tu equipo.". Si una relectura falla, la lista se queda con una nota. Todos los textos usan selectores tipados (RNF-015), y las cifras, `Intl.NumberFormat` de es-MX. |
| Referencia | `apps/web/REFERENCE.md` (patrón "Indicador") | Documenta el modo filtro de `KpiTile` y `detail`. |

Pruebas (Vitest; 50 nuevas):

- `apps/web/src/pages/team/TeamToday.test.tsx` (18, con la app completa y una API falsa):
  - el jefe llega de `/` a `/equipo`, su menú no tiene "Inicio", y ve:
    - los nombres completos de los contadores (sin los que vienen en `null`) y "Actualizado hace 20 s";
    - cada fila con palabra, hora en su zona (Tijuana 07:02), modalidad y banderas, y "Nombre no disponible";
    - ningún enlace en la tabla, nunca "Falta", y una primera lectura sin parámetros ni `If-None-Match`;
  - el filtro por contador: `aria-pressed`, "Filtro aplicado" visible y en el nombre del botón, el texto del filtro, el cambio de un contador a otro, otro toque para quitarlo, y "Quitar el filtro" con el foco en "Personas";
  - turno y alcance:
    - las opciones del turno y las lecturas `shift=22%3A00` y `scope=direct&shift=22%3A00`, sin el ETag de otra elección;
    - sin turnos, no hay selector de turno;
  - "Cargar más personas" con `cursor=c2`, sin duplicados, y la nota del filtro mientras hay más páginas;
  - el estado vacío;
  - el error con "Código: 4BF9-2F35" y "Reintentar";
  - el sondeo con relojes falsos (con la sesión del soporte):
    - una sola región viva, y nada que exportar;
    - un 304 con `If-None-Match` conserva la lista;
    - un cambio de Presentes no se anuncia y uno de Sin registrar sí, con el ETag nuevo en la lectura siguiente;
    - una relectura con 429 conserva la lista con su nota, sin `role`;
  - exportar:
    - el camino feliz: `scope=chain&shift=22%3A00` aunque haya un filtro aplicado, `Accept` con `text/csv`, `saveFile` con `REP-003_2026-12-10_2200.csv` y los mismos bytes del servidor, que empiezan con EF BB BF, y "Descargamos REP-003_2026-12-10_2200.csv.". Los bytes se leen con `bytesOf` (`apps/web/src/test/bytesOf.ts`): con Node 24 (CI) el `Blob` de la respuesta es el de jsdom, sin `arrayBuffer()`, y un `FileReader` lo lee;
    - un 401 muestra el aviso, `browser.assign` va a `/api/v1/bff/login?returnUrl=%2Fequipo&reauthenticate=true`, y nada se guarda;
    - un 422 sin "Reintentar";
    - un 429 con `Retry-After: 30`, y "Reintentar" exporta;
    - un 500 con su código;
  - RH y el auditor siguen en UX-070 sin pedir la lista; el menú de RH lleva "Inicio" y "Mi equipo hoy"; el auditor, sin `Team.View`, recibe la página informativa en `/equipo`;
- `apps/web/src/pages/team/team.test.ts` (12):
  - `teamParams`;
  - los contadores en orden, con "1,204 personas", el cero como valor y solo tres que filtran; sin fuente, fuera; nunca "Falta";
  - `inFilter`; `peopleOf` sin duplicados; `previousPage`;
  - `nextTeamPage` con 200, 304, un 304 sin página y un `asOf` ilegible;
  - las palabras de estado y de modalidad ("Sin dato" para lo desconocido), los nombres de los filtros y `peopleText`;
- `apps/web/src/app/App.test.tsx` (2 nuevas):
  - `menuFor` del jefe (`/equipo`, `/reportes/descargas`), de quien además lee la organización, y de `Team.View` solo propio;
  - el jefe en `/` llega a "Mi equipo hoy" con el menú "Mi equipo hoy, Mi jornada, Reportes, Descargas";
- `apps/web/src/pages/home/HrDashboard.test.tsx` (1 cambiada): el jefe ya no conserva el inicio anterior; llega a `/equipo` sin pedir el tablero de RH ni REP-019. La plataforma, igual que antes;
- `packages/ui-web/src/compounds/KpiTile.test.tsx` (2 nuevas, 10 en el archivo):
  - `detail` debajo de la cifra y en el nombre;
  - el botón de alternar: `type="button"`, `aria-pressed`, "Filtrar la lista" por omisión y `actionText`, "Filtro aplicado" solo cuando está activo y también en el nombre, antes de la acción; lo dibujado, oculto al lector de pantalla; y clic y Enter llaman a `onToggle`;
- `packages/api-client/src/mutator/web.test.ts` (16 nuevas, 42 en el archivo):
  - `apiFetchFile`:
    - entrega los bytes con su BOM y el nombre, con `Accept: text/csv, application/problem+json` y credenciales del mismo origen;
    - sin nombre, `null`;
    - un 401 `ReauthenticationRequired` y un 422 son `ApiProblem`;
    - sin red, `ApiProblem` de red;
  - `fileNameOf` (RFC 6266/8187), en 12 casos: `filename*` con prioridad, comillas y escapes, UTF-8 con acento, codificación rota (vale `filename`), rutas recortadas a su último segmento, y `null` sin nombre o con uno vacío.

E2E: el paso 15 de `tests/e2e/specs/web-admin.spec.ts` abre "Mi equipo hoy" desde el menú y espera el 200 de `GET /team/today` sin nada en la dirección. Ve el estado vacío (el job no corre `Jornada.Worker`) o, en una base local con el Worker, los contadores. Comprueba que no aparece "Falta", pasa axe y deja la captura `admin-equipo-hoy`. Después exporta:

- dentro de la autenticación reciente del segundo inicio de sesión (paso 10), espera una descarga `REP-003_aaaa-mm-dd.csv` que empieza con BOM y lleva "Id del trabajador";
- pasada esa ventana, espera el 401 con el código `ReauthenticationRequired` y el reto `WWW-Authenticate` (`insufficient_user_authentication`), no cualquier 401, el aviso para confirmar la identidad y que no se guarde ningún archivo (desde la parte 32g-3, por el MINOR de [#329](https://github.com/Eduard0corona/ChecadorDigital/pull/329)). La rama que corrió queda como anotación de la prueba.

El tiempo del test sube a 9 min. Corre en el job `e2e` de CI; no se corrió en local porque necesita SQL Server y los _hosts_.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Solo Presentes, Sin registrar y En revisión filtran.** Cada persona de la lista dice por sí misma si cuenta en ellos (estado o bandera). Programados y Remotos no se pueden derivar por persona: Programados depende de si su entrada ya llegó o de si hay turno elegido (MET-005), y Remotos cuenta presentes sin horario que la lista no trae. Un filtro que no suma su contador confundiría. Se quedan como grupos con nombre, sin botón.
- `SUPUESTO:` **El filtro se aplica en la pantalla sobre las páginas ya cargadas**, porque la API no filtra por estado. Cuando hay más páginas, la página lo dice y ofrece "Cargar más personas".
- `SUPUESTO:` **El CSV es la lista completa del turno y el alcance**, aunque haya un filtro de contador aplicado (REP-003 es "la lista"; 32e-2 no filtra por estado). El texto de ayuda del botón lo dice.
- `SUPUESTO:` **Separador coma**: la web no tiene una preferencia de separador, así que se usa el valor por omisión de la API.
- `SUPUESTO:` **El botón de exportar se ve aunque la lista esté vacía** (un alcance sin nadie exporta el encabezado solo, 32e-2), y antes de que llegue la lista.
- `SUPUESTO:` **Sin selector de fecha**: siempre es "hoy" según la API. Seguir el turno de las 22:00 después de medianoche con `date` de ayer queda para cuando 09 lo pida.
- `SUPUESTO:` **El selector de alcance se muestra siempre con sus tres opciones.** A RH y al administrador, `direct` y `chain` les muestran su propio equipo de jefe (el de su expediente), que puede estar vacío; la API decide.
- `SUPUESTO:` **El turno se muestra solo si la fecha tiene turnos** (o si ya se eligió uno), y su etiqueta es la hora de entrada ("Turno 22:00 · 2 personas"), porque la API no da la hora de salida.
- `SUPUESTO:` **El jefe no tiene "Inicio" en el menú**: su página de inicio es "Mi equipo hoy" (09 §3.4). Quien lee la organización conserva "Inicio" (UX-070) y además ve "Mi equipo hoy".
- `SUPUESTO:` **Cualquier 401 de la exportación muestra el aviso de reautenticación**, como las demás exportaciones de la web: una sesión vencida del todo también se resuelve iniciando sesión otra vez.
- `SUPUESTO:` **El resultado de la exportación se anuncia en su propio `role="status"`** (WCAG 4.1.3: es la respuesta a lo que la persona pidió), aparte de la región viva de la lista, que solo anuncia Sin registrar. La nota de relectura fallida no se anuncia.
- `SUPUESTO:` **Las horas van en la zona del centro de cada persona** (`local.referenceTimeZone`, con `TimeWithZone`), y una nota al pie lo dice. La API ya da `HH:mm` local, pero `TimeWithZone` lleva el instante en `datetime`.
- `SUPUESTO:` **Los mosaicos de UX-070 (§12) siguen sin enlace a UX-050**: la página de RH no pasa un filtro en la dirección, y "Mi equipo hoy" ya está en el menú. Agregar `href` con filtro queda para una parte posterior.
- `SUPUESTO:` **El sondeo relee todas las páginas cargadas** (React Query relee en orden, con el cursor de la página anterior), cada una con su ETag. Si alguien cambia de lugar entre páginas, se muestra en su primer lugar.
- `SUPUESTO:` **Un estado o una modalidad desconocidos se dicen "Sin dato"**, y una bandera desconocida no se muestra, para que un valor nuevo de la API no rompa la página.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-050 (contadores que filtran, turno, lista por urgencia, palabras del estado, estado vacío) | `TeamTodayPage`, `team.ts` (`teamTiles`, `inFilter`, `stateLabel`, `workModeLabel`) | `TeamToday.test.tsx`, `team.test.ts`, `web-admin.spec.ts` (paso 15) |
| S19 (inicio por rol: si no, `Team.View` → UX-050); 09 §3.4 | `startsOnTeamToday`, `menuFor`, `HomePage` | `App.test.tsx`, `HrDashboard.test.tsx`, `TeamToday.test.tsx` (inicio por rol) |
| RF-REP-001 (lista del día), RF-REP-011 y 05 §8.5 (alcance en el servidor; la UI no es la barrera) | `useTeamToday`, `teamParams`, `useHoldsOverOthers` | `TeamToday.test.tsx` (turno y alcance, soporte sin exportar), `team.test.ts` |
| 09 §6.5 ("Actualizado hace…"); 07 ETag y 304 de `GET /team/today`; cursor | `useTeamToday`, `nextTeamPage`, `previousPage`, `peopleOf`, `UpdatedAgo` | `TeamToday.test.tsx` (sondeo, "Cargar más personas"), `team.test.ts` |
| UX-050 A11y (anuncia solo los cambios de Sin registrar; contador con nombre completo) | `useNotRegisteredAnnouncement`, `KpiTile` | `TeamToday.test.tsx`, `KpiTile.test.tsx` |
| RF-REP-012 (CSV de la lista), 04 REP-003, 07 `GET /team/today/export` (x-reauth, `ReportTooLarge`, 429) | `ExportList`, `exportFailure`, `apiFetchFile`, `fileNameOf` | `TeamToday.test.tsx` (exportar), `web.test.ts`, `web-admin.spec.ts` (paso 15) |
| 09 §2.4 `KpiTile` (filtro con `aria-pressed`, nunca solo color) | `KpiTile` (`onToggle`, `pressed`, `detail`) | `KpiTile.test.tsx`, `TeamToday.test.tsx` |
| S17 (el nombre enlaza a UX-055 solo con `Punch.View`, desde 22b de BLK-F1-022); S2 (sin fuente no es 0); "Sin registrar", nunca "Falta" | `PeopleTable`, `teamTiles` | `TeamToday.test.tsx`, `team.test.ts` |
| SEC-047 (nada de la persona en las direcciones, que llegan a los registros) | `teamParams`, `ExportList` | `TeamToday.test.tsx` (consultas), `web-admin.spec.ts` (paso 15) |
| RNF-014, RNF-015, TST-111 | `TeamTodayPage`, `es-MX.ts` | `jornada/no-literal-ui-text`, axe en `web-admin.spec.ts` (paso 15) |

## 14. Reportes en la web (parte 32g-3)

La web tiene ahora UX-111 "básicos" en `/reportes`, la entrada "Reportes" que el menú ya daba con `Report.View`. Lee `GET /api/v1/reports/{reportCode}` (32d-1, 32d-2 y 32d-1b) por páginas y exporta con `GET /api/v1/reports/{reportCode}/export` (32e-1). Ofrece Asistencia (REP-005) y su matriz por persona y día (REP-004), Horas trabajadas vs. programadas (REP-010) y Calidad y defendibilidad del registro (REP-019). Solo web: sin cambios en el backend, sin migraciones, sin permisos nuevos y sin dependencias npm nuevas. `DataTable` de `@jornada/ui-web` gana `rowHeader`, para fijar la primera columna.

| Qué | Dónde | Cómo |
|---|---|---|
| Ruta y página | `apps/web/src/app/App.tsx` (`'/reportes'` en `sectionPages`), `apps/web/src/pages/reports/ReportsPage.tsx` (`ReportsPage`) | La ruta pide `Report.View`, como la entrada del menú. Orden de la página: h1 "Reportes" y su introducción, lo que se ve (`ChoiceForm`), los filtros (`ScopeFilters`), los filtros guardados, "Exportar CSV" y el resultado. Los permisos solo dan forma a la página; la API decide qué lee cada quien (05 §8.5, RF-REP-011). |
| Qué se ve | `ChoiceForm`, `PeriodControl`; `reports.ts` (`ReportChoice`, `splitsFor`, `periodRange`, `useWeekStart`) | Selects con etiqueta: Reporte; Vista ("Resumen" o "Matriz por persona y día", solo en Asistencia); Tipo de periodo (Día, Semana o Mes) con `PeriodPicker` y ‹ ›; Desglose (solo lo que el periodo admite: nada en un día, por día en una semana, por día o semana en un mes); y Agrupar por (razón social, centro, área, equipo, jefe o persona). La matriz no lleva desglose ni agrupación (07). Sin parámetros, se abre la asistencia del mes en curso. El periodo en curso termina hoy, con "(hasta hoy)". La semana empieza en el día del tenant: la página lo lee del `weekStart` del reporte semanal de hoy (`limit=1`), nunca de una constante. Mientras lo lee, el periodo lo dice; si no puede, avisa y ofrece "Reintentar". |
| Filtros en la dirección | `reports.ts` (`choiceFromSearch`, `searchOf`, `normalized`, `reportParams`) | La dirección lleva la elección con parámetros en español, códigos e ids, nunca nombres: `reporte` (`asistencia`, `horas`, `calidad`), `vista=matriz`, `periodo` (`dia`, `semana`, `mes`), `fecha`, `desglose`, `agrupar`, `razonSocial`, `centro`, `area`, `equipo` y `modalidad` (`presencial`, `remoto`, `campo`). Solo se escribe lo que difiere de lo predeterminado, siempre en el mismo orden, y se reemplaza la entrada del historial en vez de agregar una. Al leerla se valida: un valor desconocido, una fecha fuera de 2000–2099 o un id que no es GUID se ignoran, y un cambio de reporte o de periodo quita lo que el nuevo no admite. A la API van `from`, `to`, `view`, `granularity`, `groupBy`, los ids, `workMode` y `limit=100`, más `cursor` en las páginas siguientes. |
| Filtros por unidad y modalidad | `ScopeFilters` (`ScopeFilterBar`), `useScopeCatalog` | Quien lee la organización (`Organization.View`: RH, administrador, soporte y auditor) recibe razón social, centro, área y equipo del catálogo del tenant (páginas de 200, ordenadas por nombre), con la nota "Las listas muestran las unidades de toda la empresa; una unidad fuera de tu alcance da un reporte vacío.". Un id de la dirección que el catálogo no tiene se muestra como "La unidad elegida". El jefe y nómina solo filtran por modalidad. Si un enlace los filtra por una unidad, la página dice "Este reporte está filtrado por una unidad de la organización cuyo nombre no puedes ver." y la API decide. "Limpiar filtros" (ícono `funnel-x`) quita las unidades y la modalidad, conserva el reporte y el periodo, y lleva el foco al encabezado del resultado. |
| Filtros guardados (S14, RF-REP-011 CA2) | `savedFilters.ts` (`savedFiltersKey`, `readSavedFilters`, `writeSavedFilters`, `withSaved`, `useSavedFilters`), `SavedFiltersPanel.tsx` | En `localStorage`, con la clave `jornada.reports.filters.v1:{tenantId}:{userId}`, así que cada persona de cada tenant ve solo los suyos. Cada lectura y escritura va en `try`/`catch`. Se guarda la dirección sin la fecha, con un nombre de hasta 60 caracteres y hasta 20 filtros. Un nombre igual (sin distinguir mayúsculas ni acentos) se reemplaza, y la lista se ordena por nombre. "Aplicar el filtro «x»" y "Borrar el filtro «x»" son botones con nombre completo; al borrar, el foco va al encabezado "Filtros guardados". El resultado se dice en un `role="status"`. Si el navegador no deja guardar (ventana privada), la página lo dice y sugiere los favoritos. |
| Encabezado del reporte | `ReportResults.tsx` (`ReportMeta`, `Totals`) | "Del 01/12/2026 al 10/12/2026 (hasta hoy) · Definiciones met/v1 · calculado a las 12:30". Después, "Incluye 3 días provisionales: pueden cambiar mientras sus jornadas no cierren." (`n_prov`) y los días en disputa (`n_disp`). Los avisos de la API se dicen en palabras en la lista "Avisos del reporte" ("Las ausencias autorizadas aún no se registran…", D54 DD-2). Los totales van en `KpiTile` dentro de la lista "Totales del periodo": las tasas con "41 de 50" y las horas como "41 h 30 min". |
| Resumen | `SummaryTable` (`DataTable` con `rowHeader`), `metricsOf`, `shownMetrics`, `formatMetric` | Una columna por métrica con fuente, con los nombres del CSV de 32e-1. La primera columna (grupo o periodo) es encabezado de fila (`th scope="row"`) y queda fija al desplazarse a lo ancho. La región que se desplaza tiene nombre y se alcanza con el teclado (axe `scrollable-region-focusable`). Una métrica sin fuente (S2) no tiene columna ni mosaico, nunca 0. Un valor nulo se ve "—" y se lee "Sin dato"; una fila sin fuente para esa métrica dice "No disponible". Los grupos sin unidad dicen "Sin centro de trabajo" (y similares) y los que no tienen nombre visible, "Nombre no disponible". REP-019 muestra 13 métricas en pantalla; el CSV las lleva todas. |
| Matriz (REP-004) | `MatrixLegend`, `MatrixTable`, `MatrixCell`, `StatusChip`, `DateTotals`; `matrixStatus`, `legendOf` | Una fila por persona con su nombre como encabezado de fila fijo, una columna por fecha (día de la semana y número a la vista, la fecha completa para el lector de pantalla), los días por estado y la asistencia. Cada celda lleva ícono y abreviatura sobre el color de su token (09 §2.2) y se lee como palabra con sus marcas ("Asistió, Provisional"). La "Leyenda" da ícono + abreviatura + palabra en el orden de la API, y "Marcas" explica `*` provisional, `✎` corregido, `⚖` en disputa y `+` trabajó en un día sin programar. Un día programado sin marcaje es "Sin registro", nunca "Falta" (S3). Debajo, "Totales por fecha" (programados, presentes y sin registro de cada fecha) en una región con desplazamiento que se alcanza con el teclado. |
| Centros bajo umbral (REP-019) | `Highlights`, `HighlightCard` | "Centros con menos de 95 % de convenio aceptado", al corte de la API. Cada centro es una tarjeta con su nombre (h4), "Convenio aceptado: 82% (41 de 50)", cuántas personas no lo tienen, el motivo en palabras y esas personas con la situación de su convenio, sin enlace (S17). Si la lista de la API (hasta 200 personas entre todos los centros) no las trae todas, una nota lo dice. Sin centros bajo el umbral, "Ningún centro de tu alcance está por debajo de 95 % de convenio aceptado.". |
| Páginas, carga y anuncios | `useReport` (`useInfiniteQuery` con `keepPreviousData`), `rowsOf`, `MoreRows`, `Results` | Páginas de 100 filas. "Cargar más filas" sigue `nextCursor`; "Mostrando 100 de 140 filas." es el contador, y al cargar la última página el foco pasa a él. Solo esa lectura mueve el foco, una vez: `MoreRows` se monta de nuevo con cada elección (`key`), así que un reporte de una sola página que llega después de cambiar un filtro deja el foco en el control que lo cambió (WCAG 3.2.2; MINOR 4877448570 de [#330](https://github.com/Eduard0corona/ChecadorDigital/pull/330)). Una fila repetida entre páginas se muestra una vez. Al cambiar la elección, el reporte anterior se queda en pantalla con " · Actualizando…" en su encabezado hasta que llega el nuevo, y entonces un `role="status"` oculto dice una vez "Reporte listo: N filas." (WCAG 4.1.3); el foco se queda en el control que se cambió. No hay sondeo (S1). |
| Estados | `ReportFailureView`, `reportFailure` | Carga con `LoadingRows`. Estado vacío: "No hay datos para este periodo y estos filtros.". Un 403 dice "Sin acceso". Un 404 de un reporte filtrado (la unidad ya no existe) ofrece "Limpiar filtros"; un 422 `ReportTooLarge` (más de 10,000 filas) pide acotar, sin reintento; cualquier otro error, `ErrorState` con "Reintentar" y código de soporte. |
| Exportar | `ExportReport`, `ExportFailureView`, `exportFailure`, `exportFileName`; `apiFetchFile` (32g-2) | "Exportar CSV" solo con `Report.Export` sobre otros (el soporte no lo ve). Exporta el reporte con la misma elección, sin `limit` ni `cursor`, y con el separador por omisión de la API (coma). El archivo se guarda tal como llega, BOM incluido, con el nombre de `Content-Disposition` (`REP-005_2026-12-01_2026-12-10.csv`; REP-004 para la matriz, REP-010 y REP-019); si no llega nombre, la web lo arma igual. El resultado se dice en su propio `role="status"`. `ExportReport` se monta de nuevo con cada elección (`key`, como `MoreRows`): al cambiar el reporte o un filtro desaparecen el resultado y el error de la exportación anterior, que nunca hablan de otro reporte (WCAG 3.3.1 y 4.1.3; MINOR 4877922726 de [#330](https://github.com/Eduard0corona/ChecadorDigital/pull/330)). Una exportación que sigue en curso al cambiar la elección guarda su archivo, el que la persona pidió y con su nombre, pero la página ya no la anuncia. Errores: un 401 muestra `ReauthNotice` ("Confirmar mi identidad", que vuelve a la misma dirección con los mismos filtros); un 422 `ReportTooLarge` pide acotar; un 429 dice cuántos segundos esperar (`Retry-After`) y ofrece "Reintentar"; sin red, un 403 o cualquier otro error, `ErrorState`. |
| Textos | `packages/i18n/src/es-MX.ts` (`page.reports.*`) | Todos los textos usan selectores tipados (RNF-015), y las cifras `Intl.NumberFormat` de es-MX. Un aviso, un estado, un motivo o una situación de convenio desconocidos no se muestran o se dicen "Sin dato", para que un valor nuevo de la API no rompa la página. |
| Referencia | `apps/web/REFERENCE.md` (patrones "Lista larga", "Filtros por alcance" y "Filtros en la dirección"), `packages/ui-web/src/compounds/DataTable.tsx` (`rowHeader`) | Documenta `rowHeader` de `DataTable` y el patrón de filtros en la dirección con filtros guardados en el navegador. |

Pruebas (Vitest; 64 nuevas):

- `apps/web/src/pages/reports/Reports.test.tsx` (34, con la app completa, una API falsa y el reloj en 2026-12-10):
  - RH abre la asistencia del mes en curso hasta hoy, sin nada en la dirección y con `from=2026-12-01&to=2026-12-10&limit=100`. Ve:
    - las fechas, "(hasta hoy)", las definiciones y la hora del cálculo;
    - "Incluye N días provisionales", los días en disputa y los avisos en palabras;
    - los totales;
    - la tabla, cuya primera columna son encabezados de fila;
    - las métricas nulas sin columna ni mosaico;
  - agrupar y desglosar desde los selects: la elección en la dirección (`agrupar=`, `desglose=`) y en la consulta. Los grupos sin unidad y sin nombre llevan su texto;
  - un enlace a horas trabajadas vs. programadas de una semana pasada, filtrado por un centro. La semana empieza en domingo según el `weekStart` de la API, y ‹ › va al periodo siguiente;
  - la espera del primer día de la semana, el aviso cuando la API no lo da y "Reintentar";
  - la matriz:
    - ícono, abreviatura y palabra en la leyenda;
    - las marcas en la celda y en su texto;
    - días por estado, asistencia y totales por fecha;
    - nunca "Falta";
  - los centros bajo 95 % con sus personas y el aviso de exigibilidad, y el texto cuando ningún centro está bajo el umbral;
  - el estado vacío;
  - "Cargar más filas" con `cursor`, sin duplicados, y el foco en el contador al final;
  - después de "Cargar más filas" de un reporte, cambiar "Agrupar por" a un reporte de una sola página deja el foco en el select, no en el contador;
  - fallas: 403 "Sin acceso"; 404 de un reporte filtrado con "Limpiar filtros", que lee todo el alcance y lleva el foco al encabezado; 422 sin reintento; 400 con código de soporte y "Reintentar";
  - RF-REP-011 (`RF_REP_011`):
    - el jefe y nómina, sin catálogo, filtran solo por modalidad, no leen el catálogo y ven las filas que da la API;
    - el jefe con un enlace filtrado por una unidad recibe la nota y la API decide;
    - RH filtra por un centro del catálogo (páginas de 200): el id va en la dirección y en la consulta, nunca el nombre;
  - `RF_REP_012`: el soporte, sin `Report.Export`, no ve "Exportar CSV"; el auditor sí;
  - la audiencia de REP-019 (04 §4): el jefe, nómina y el soporte no lo tienen en "Reporte", y un enlace con `reporte=calidad` abre asistencia con sus filtros sin pedir REP-019; RH, el auditor y la dirección sí lo tienen, y el enlace lo lee;
  - filtros guardados (`RF_REP_011_CA2_saves_Planta_turno_noche_…`; hasta 32h se llamaba `RF_REP_011_CA2 saves …` y el gate TST-090 no la contaba):
    - guardar "Planta — turno noche", reusarlo después de volver a montar la página y borrarlo, con el foco en "Filtros guardados";
    - el nombre es obligatorio, un nombre igual se reemplaza, y los filtros de otra persona no se muestran;
    - el navegador que no deja guardar;
  - exportar:
    - el camino feliz: los parámetros de la elección sin `limit`, `Accept` con `text/csv`, `saveFile` con el nombre del servidor y los mismos bytes con su BOM (leídos con `bytesOf`, igual con Node 22 que con Node 24, el de CI), y "Descargamos …";
    - un 401 con el aviso y la vuelta a la misma dirección, sin guardar nada;
    - un 422 sin reintento;
    - un 422 y después otro valor en "Agrupar por": el aviso desaparece y "Exportar CSV" queda disponible (MINOR 4877922726 de [#330](https://github.com/Eduard0corona/ChecadorDigital/pull/330));
    - un 429 con los segundos de `Retry-After`, y "Reintentar" exporta otra vez;
- `apps/web/src/pages/reports/reports.test.ts` (23):
  - la elección en la dirección: sin parámetros; cada parámetro en español con los ids en minúsculas; lo desconocido se ignora; matriz solo con asistencia y sin desglose ni agrupación; desgloses por periodo; escritura mínima, en orden y sin fecha para un filtro guardado; lo que un cambio deja fuera; limpiar filtros;
  - las fechas: hoy en la Ciudad de México con el reloj del servidor; día, semana desde el primer día del tenant y mes, recortados a hoy; un periodo futuro completo; la espera del primer día; `isoWeekStart`;
  - los parámetros de 07 y el nombre del CSV;
  - las cifras de `met/v1` (conteos, tasas, duraciones y el signo de la diferencia; sin fuente fuera, nunca 0; los nombres de grupo; la leyenda en el orden de la API);
  - `reportFailure` y `exportFailure`;
  - los reportes de cada rol: REP-019 solo para RH, el administrador, el auditor y la dirección, con la misma lista cada vez, y una elección de un reporte que la sesión no tiene abre asistencia con los filtros que admite;
- `apps/web/src/pages/reports/savedFilters.test.ts` (5): la clave por tenant y usuario; la lectura que solo acepta filtros y nada de un texto que no es JSON; agregar y reemplazar sin distinguir mayúsculas ni acentos; el límite de 20; leer y escribir en el navegador, y el aviso cuando el navegador no deja;
- `packages/ui-web/src/compounds/more-compounds.test.tsx` (2 nuevas): con `rowHeader`, encabezados de fila fijos, la esquina fija y las demás columnas no, y una región "Registros" con `tabindex="0"`; sin `rowHeader`, ni encabezados de fila ni región.

E2E: el paso 16 de `tests/e2e/specs/web-admin.spec.ts` abre "Reportes" desde el menú. Espera el 200 de `GET /reports/attendance` con solo `from`, `limit` y `to`, sin nada en la dirección de la página. Ve el estado vacío (el job no corre `Jornada.Worker`) o, en una base local con el Worker, la tabla. Comprueba que no aparece "Falta", pasa axe y deja la captura `admin-reportes`. Después elige "Calidad y defendibilidad del registro" (`?reporte=calidad`) y exporta, como el paso 15:

- dentro de la autenticación reciente del segundo inicio de sesión, espera una descarga `REP-019_aaaa-mm-dd_aaaa-mm-dd.csv` que empieza con BOM y lleva "Total";
- pasada esa ventana, espera el mismo 401 `ReauthenticationRequired` con su reto, el aviso para confirmar la identidad y que no se guarde ningún archivo. La rama que corrió queda como anotación de la prueba.

El tiempo del test sube a 10 min. Corre en el job `e2e` de CI; no se corrió en local porque necesita SQL Server y los _hosts_.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Los filtros por unidad salen del catálogo del tenant y solo los ve quien lee la organización** (`Organization.View`). La API todavía no da "las unidades de mi alcance", y el jefe y nómina no pueden leer el catálogo. Para ellos solo hay Modalidad, y la API aplica su alcance (RF-REP-011). Quien ve el catálogo recibe una nota: una unidad fuera de su alcance da un reporte vacío.
- `SUPUESTO:` **Sin filtros por persona ni por jefe, sin selector de columnas, sin elegir zona horaria, sin "incluir dados de baja", sin XLSX ni PDF y sin ir de una fila a UX-055.** Son lo que UX-111 tiene fuera de "básicos", y algunos piden datos personales en la dirección (SEC-047). Quedan para partes posteriores.
- `SUPUESTO:` **"Calidad y defendibilidad del registro" (REP-019) solo se ofrece a quien tiene un rol de su audiencia de 04 §4** (RH, `TenantAdmin`, auditor o dirección, los `roles` de la sesión): la API responde 404 a los demás roles de `Report.View` desde la parte 32d-2. Una dirección o un filtro guardado con `reporte=calidad` abre asistencia, con los filtros que admite, para el jefe, nómina, el trabajador y soporte. La lista de roles es la de `readsRecordQuality` del inicio de RH (32g-1), no una copia.
- `SUPUESTO:` **El primer día de la semana se lee del `weekStart` del reporte semanal de hoy** (`granularity=week`, `limit=1`), porque la web no tiene otra fuente de `week_start_day` y no puede ser una constante (RN-006).
- `SUPUESTO:` **El periodo en curso se recorta a hoy** ("hasta hoy"), para que los días futuros no aparezcan como programados. Un periodo futuro se pide completo, y la API responde lo que tenga.
- `SUPUESTO:` **Los filtros guardados viven en `localStorage` por tenant y usuario**, sin la fecha (cada vez muestran el periodo actual), hasta 20 y con nombres de hasta 60 caracteres. Un nombre igual sin distinguir mayúsculas ni acentos se reemplaza, y la lista se ordena por nombre. Son una comodidad de este navegador: no viajan a otro equipo ni a otra persona.
- `SUPUESTO:` **Los parámetros de la dirección van en español y con códigos** (`?reporte=calidad&periodo=semana`), con `replace`, para no dejar un paso del historial por cada select. Un valor desconocido se ignora.
- Decisión (D54; era `SUPUESTO:`): **Sin exportación asíncrona todavía**: más de 10,000 filas es 422 `ReportTooLarge`, y la página pide acotar el reporte. `POST /exports/reports` es la parte pendiente de este bloque, después de BLK-F1-021 (§15); hasta entonces RF-REP-012 CA1 no se acredita.
- `SUPUESTO:` **Separador coma**, el valor por omisión de la API, como en 32g-2.
- `SUPUESTO:` **REP-019 muestra en pantalla 13 de sus métricas**, las de defendibilidad y convenio, para que la tabla se pueda leer. El CSV las lleva todas.
- `SUPUESTO:` **Las marcas de la matriz son provisional, corregido, en disputa y "trabajó en un día sin programar"** (marcajes en un día de descanso, festivo o sin horario). La falta de convenio no se marca en la celda: está en REP-019.
- `SUPUESTO:` **Colores de la matriz**: "Sin registro" e "Incompleta" usan el token de incompleto (naranja, nunca rojo: no son error ni ausencia); "Asistió" y "Remoto", el de válido; "En revisión", el de revisión; Pendiente, Descanso, Festivo, Sin horario, Exento y No vigente son neutros. El estado nunca depende solo del color: siempre lleva ícono, abreviatura y palabra.
- `SUPUESTO:` **Un 404 se dice "No encontramos alguno de los filtros" solo cuando el reporte está filtrado**. Sin filtros, un 404 es una falla más, con código de soporte.
- `SUPUESTO:` **El umbral de 95 % es la definición de REP-019 en la API**: la web solo lo dice en el texto y no lo calcula.
- `SUPUESTO:` **Sin sondeo** (S1): el reporte se lee al abrir y al cambiar la elección.
- `SUPUESTO:` **"Reporte listo: N filas." se anuncia una vez por reporte nuevo**, y no por cada página ni mientras se ve el reporte anterior. El resultado de exportar y el de los filtros guardados van en sus propios `role="status"`.
- `SUPUESTO:` **En la celda de la matriz se ven ícono y abreviatura; la palabra se lee y está en la leyenda.** Una celda con la palabra completa haría la matriz ilegible en 31 columnas.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| UX-111 básicos (selector D/S/M, desglose, agrupación, tabla con primera columna fija, estado vacío) | `ReportsPage`, `ChoiceForm`, `SummaryTable`, `DataTable` (`rowHeader`) | `Reports.test.tsx`, `reports.test.ts`, `more-compounds.test.tsx`, `web-admin.spec.ts` (paso 16) |
| RF-REP-003 y 04 REP-004/005 (asistencia y matriz); S3 ("Sin registro", nunca "Falta") | `MatrixTable`, `MatrixCell`, `MatrixLegend`, `DateTotals`, `matrixStatus` | `Reports.test.tsx` (matriz), `reports.test.ts` (leyenda), `web-admin.spec.ts` (paso 16) |
| RF-REP-006 y 04 REP-010 (trabajado contra programado); RN-006 (inicio de semana del tenant) | `useWeekStart`, `isoWeekStart`, `periodRange` | `Reports.test.tsx` (semana), `reports.test.ts` (fechas) |
| RF-REP-010 y 04 REP-019 (calidad, centros bajo umbral) | `Highlights`, `HighlightCard` | `Reports.test.tsx` (centros bajo 95 %), `web-admin.spec.ts` (paso 16) |
| 04 §4 audiencia de REP-019 (RH · Dir · Aud; 404 de la API a los demás, parte 32d-2) | `reportsFor` (con `readsRecordQuality` de 32g-1), `withinReports`, `ChoiceForm` | `Reports.test.tsx` (REP-019 por rol), `reports.test.ts` (reportes de cada rol) |
| RF-REP-011 y 05 §8.5 (alcance en el servidor; la UI no es la barrera) | `ScopeFilters`, `useScopeCatalog`, `reportParams` | `Reports.test.tsx` (`RF_REP_011`) |
| RF-REP-011 CA2 y S14 (filtros guardados) | `savedFilters.ts`, `SavedFiltersPanel` | `Reports.test.tsx` (`RF_REP_011_CA2_saves_Planta_turno_noche_…`), `savedFilters.test.ts` |
| RF-REP-012, 07 `GET /reports/{reportCode}/export` (x-reauth, `ReportTooLarge`, 429) | `ExportReport`, `exportFailure`, `exportFileName`, `apiFetchFile` | `Reports.test.tsx` (exportar, `RF_REP_012`), `reports.test.ts`, `web-admin.spec.ts` (paso 16) |
| 04 §1.3 (`n_prov`, `n_disp`, avisos); S2 (sin fuente no es 0); D54 DD-2 | `ReportMeta`, `Totals`, `metricsOf`, `shownMetrics` | `Reports.test.tsx`, `reports.test.ts` (cifras) |
| SEC-047 (solo ids y códigos en las direcciones) | `choiceFromSearch`, `searchOf`, `reportParams` | `reports.test.ts`, `Reports.test.tsx` (RH filtra por un centro), `web-admin.spec.ts` (paso 16) |
| RNF-014, RNF-015, TST-111 (ícono + abreviatura + palabra, encabezados, foco, regiones con teclado) | `StatusChip`, `MoreRows`, `es-MX.ts` | `jornada/no-literal-ui-text`, `Reports.test.tsx`, axe en `web-admin.spec.ts` (paso 16) |

## 15. Cierre del bloque (parte 32h)

El cierre parcial (D54) de 10 BLK-F1-032 ("Terminado cuando: CA de los RF listados; tablero del día p95 ≤ 2 s con 2,000 trabajadores sintéticos (RNF-011, escala piloto); fórmulas de 04 probadas con fixtures"). Incluye TST-091 de punta a punta por la API, el registro en TST-090 de los RF cuyos CA tienen todos prueba, las decisiones del dueño en el plan de arriba, el estado de RNF-011 y los cambios a docs consolidados. No cambia código de producción.

| Qué | Dónde | Cómo |
|---|---|---|
| TST-091 de integración | `tests/Jornada.IntegrationTests/StructureEndpointsTests.GoldenReports.cs` (`[Trait("TST", "TST-091")]`), con `FactRows.cs` de las pruebas de Reporting enlazado en `Jornada.IntegrationTests.csproj` | Siembra con SQL la estructura del conjunto dorado: la razón social y el centro León de `FactRows` y sus 85 trabajadores con los mismos ids, vigentes desde 2020, más una segunda razón social sin nadie. Escribe las 2,635 filas de `LeonMarch2027` en `rep.DailyEmployeeFact`, en su fecha gemela de marzo de 2021, y lee como RH de la razón social REP-005 por centro, REP-010, REP-019 y la matriz REP-004. Compara cada MET con `n_prov` y `n_disp` de `LeonMarch2027Tests`, el CSV de cada reporte celda por celda contra la pantalla, los avisos de D54 y la ausencia de "Falta". El alcance: RH de otra razón social, `ExecutiveViewer`, el administrador de otro tenant y un filtro fuera del alcance leen 0 filas en cada reporte y en cada CSV (`SeesNothingAsync`) |
| La leyenda de DD-2 en la matriz web | `apps/web/src/pages/reports/Reports.test.tsx` (la prueba de la matriz de REP-004) | Afirma también "Las ausencias autorizadas aún no se registran…" en "Avisos del reporte". El resumen, REP-010 y REP-019 ya lo afirmaban; la API lo manda en cada reporte (`GetReport.Notices`) |
| Pruebas provisionales sin el nombre del CA | `TeamTodayTests`, `StructureEndpointsTests.TeamToday.cs`, `ReportTests` | `RF_REP_001_CA1_adapted_…` (unitaria y de integración) pasa a `RF_REP_001_D54_interim_…`, y `RF_REP_006_CA1_adapted_…` a `RF_REP_006_D54_interim_…`. El gate TST-090 cuenta como CA1 cualquier prueba `RF_REP_00N_CA1_…`, y D54 deja esos CA sin acreditar. Las pruebas no cambian |
| El nombre de la prueba de RF-REP-011 CA2 | `Reports.test.tsx` | `'RF_REP_011_CA2 saves "Planta — turno noche" …'` no tenía la forma `RF_REP_011_CA2_<descripción>` y el gate no la veía. Ahora se llama `RF_REP_011_CA2_saves_Planta_turno_noche_in_this_browser_and_reuses_it_then_deletes_it` |
| Registro de RF | `tools/gates/implemented-rf.txt` | RF-REP-003, RF-REP-010 y RF-REP-011 con BLK-F1-032, y un comentario que dice qué los cumple y qué no se registra |
| Las decisiones del dueño | El plan de arriba y §1, §6, §7 y §14 | DD-1…DD-6 dejan de ser `PREGUNTA ABIERTA` y quedan como decisiones con su D##. Los `SUPUESTO:` que dependían de ellas dicen ahora "Decisión (…; era `SUPUESTO:`)" |
| Esta sección | — | Con el estado del bloque arriba |

Las pruebas:

- **De integración** (SQL Server 2022 en Testcontainers, corridas en local):
  - `StructureEndpointsGoldenReportsTests.TST_091_the_golden_set_of_Leon_gives_the_metrics_of_04_on_screen_and_the_same_totals_in_each_csv_within_the_scope_of_each_role`, en verde.
  - Las 62 de reportes, tableros, hecho diario, TST-099 y RNF-011 (filtro por nombre), en verde.
  - El proyecto completo no cabe en el disco del contenedor local, porque crea una base de datos por prueba; corre en el job `backend` de CI.
- **Unitarias:** `Jornada.Modules.Reporting.Tests` (467), en verde.
- **Web:** `src/pages/reports` (62), en verde.
- **Gates:** TST-090 (`check_rf_tests.py`, 24 RF) y TST-093 (`check_sec_tests.py`) pasan con el registro nuevo.

### TST-091, cláusula por cláusula

TST-091 (11, niveles U e I; BLK-F1-032 · BLK-F3-003 · BLK-F3-004): "Dado el conjunto dorado de §3.3 (centro León, marzo 2027, y casos borde G1–G10 de 04 §3.0) · cuando se recalculan los hechos y se consultan las métricas y los reportes · entonces cada `MET-###` (met/v1) coincide con el valor esperado, incluidos `n_prov` y `n_disp`; los reportes en pantalla y sus exportaciones CSV/XLSX/PDF muestran los mismos totales; un periodo cerrado en modo 'como se cerró' da siempre el mismo resultado (snapshot); el alcance por rol se aplica en servidor".

| Cláusula | Unitaria (U) | Integración (I) | Web (Vitest y Testing Library) |
|---|---|---|---|
| Cada MET de `met/v1` que el bloque calcula coincide con su valor, con `n_prov` y `n_disp` | `LeonMarch2027Tests` (MET-002, 004, 017, 018, 020, 041, 043, 044, 045, 058 y 059); `RecordQualityReportTests.The_record_quality_of_Leon_March_2027_…`; `AttendanceMatrixTests` (los totales por fecha del conjunto dorado) | `TST_091_…` (REP-005, REP-010, REP-019 y REP-004 por la API, con las mismas cifras) | `reports.test.ts` (cifras: la web muestra lo que da la API) |
| Los reportes en pantalla y su CSV muestran los mismos totales | `ReportExportTests.TST_091_the_line_Total_carries_the_totals_of_the_screen_…`, `ReportExportTests.RF_REP_012_CA2_…` | `TST_091_…` (la línea del centro y `Total`, celda por celda, de REP-005, REP-010 y REP-019; la matriz en formato largo, cada una de sus 2,635 líneas comparada en sus diez columnas con su celda de la pantalla: el id y el nombre del trabajador de su fila, la fecha, el estado, la abreviatura y las cinco banderas; MINOR 4901429229 de [#374](https://github.com/Eduard0corona/ChecadorDigital/pull/374)); `RF_REP_012_the_csv_of_a_report_…` | `Reports.test.tsx` (exportar: los mismos bytes con su BOM) |
| … y en XLSX | `ReportExportTests.The_xlsx_of_a_summary_has_the_cells_of_its_csv_…`, `…_of_hours_and_of_record_quality_…`, `…_of_the_matrix_…` (32j-1, §19: cada línea del XLSX igual a la del CSV, celda por celda) | `A_report_exported_in_the_background_as_xlsx_has_the_cells_of_its_csv_…` (REP-010 por centro y REP-004 en segundo plano: cada línea igual a la del CSV síncrono y la línea `Total` igual a la pantalla). La exportación síncrona sigue en 422 para `xlsx` (07) | La web lo pide en segundo plano (32j-2, §20): `Reports.test.tsx`, "offers CSV, as before, or XLSX…" |
| … y en PDF | — | `format=pdf` da 422 `ReportOptionNotAvailable`, en la síncrona y en segundo plano | Pendiente: 29h-2, condicionado a la licencia de QuestPDF (D62) |
| Un periodo cerrado "como se cerró" da siempre lo mismo | — | `The_options_without_a_source_…` (`mode=asClosed` da 422, S13) | Pendiente: BLK-F3-003 (snapshots de cierre y `rep.PeriodUnitFact`) |
| El alcance por rol se aplica en el servidor | `ReportTests.RF_REP_011_CA1_…`, `ReportTests.A_unit_of_the_scope_is_matched_on_the_date_of_the_row` | `TST_091_…` (RH de otra razón social, `ExecutiveViewer`, otro tenant y un filtro: 0 trabajadores, sin filas ni destacados en REP-005, REP-010, REP-019 y REP-004, y sus CSV solo con el encabezado y un `Total` vacío; `ExecutiveViewer` no tiene `Report.Export` y recibe 403 en cada CSV); `RF_REP_011_CA1_…` (reporte y tablero); `RF_REP_001_CA2_…` (2); `SEC_002_…` (3); `RF_REP_011_human_resources_and_the_auditor_…` | `Reports.test.tsx` (`RF_REP_011 …`: la API decide, la página solo la sigue) |

Los casos borde de 04 §3.0:

| Caso | Estado | Prueba |
|---|---|---|
| G1 Sin horario | Probado | `MetricSetsTests.Without_a_schedule_a_day_is_never_scheduled_…`, `AttendanceMatrixTests.A_cell_takes_the_first_status_that_applies` |
| G2 Viajeros | Pendiente: los viajes y la zona del destino son de BLK-F2-006 | — |
| G3 Ausencias parciales | Pendiente: BLK-F2-010 (S3: sin ausencias, `EXP = PROG`) | — |
| G4 Festivos | Probado | `MetricSetsTests.A_working_day_with_a_schedule_is_scheduled_and_a_rest_day_…`, `ReportingDailyFactTests.RN_031_a_holiday_reaches_the_daily_fact_…`; el 15 de marzo del conjunto dorado |
| G5 Incapacidades y licencias | Pendiente: BLK-F2-010 | — |
| G6 Exentos y exigibilidad | Exentos probados; la exigibilidad no se evalúa todavía y lo dice el aviso `EnforceabilityNotEvaluated` (§8) | `MetricSetsTests.An_exempt_worker_is_left_out_of_every_count`, `RecordQualityMetricsTests.An_exempt_worker_or_one_not_subject_…` |
| G7 Altas, bajas y transferencias | Probado (D54 DD-1 y D63) | `ReportTests.RF_REP_011_CA1_…`, `StructureEndpointsReportsTests.RF_REP_011_CA1_…` (el traslado), `StructureEndpointsReportsTests.RF_REP_003_CA1_…` (`NotInForce` antes de la primera fecha) |
| G8 Medianoche | Probado donde se decide: el cálculo pone toda la jornada en su fecha (RN-004, BLK-F1-016/017) | `WorkdayCalculatorTests.RN_004_…`, `WorkdayEndToEndTests.RN_004_a_night_without_a_shift_entered_after_midnight_…` |
| G9 Jornada doble | Probado | `ReportingDailyFactTests.RN_005_a_double_shift_adds_its_two_workdays_in_one_row_…` |
| G10 Provisional y disputa | Probado | `LeonMarch2027Tests`, `StructureEndpointsGoldenReportsTests.TST_091_…` |

### Requisitos registrados en los gates

| Requisito | Gate | Pruebas que cumplen sus CA |
|---|---|---|
| RF-REP-003 CA1 (la matriz de una quincena con la leyenda y los totales de cada trabajador) | TST-090 | `AttendanceMatrixTests.RF_REP_003_CA1_…`, `StructureEndpointsReportsTests.RF_REP_003_CA1_…`; la web en `Reports.test.tsx` (la matriz de REP-004) |
| RF-REP-010 CA1 (el centro con 12 % sin convenio, destacado con su lista) | TST-090 | `RecordQualityReportTests.RF_REP_010_CA1_…`, `StructureEndpointsRecordQualityTests.RF_REP_010_CA1_…`; la web en `Reports.test.tsx` (centros bajo 95 %) |
| RF-REP-011 CA1 (RH de la razón social A ve solo a A) y CA2 (el filtro guardado "Planta — turno noche") | TST-090 | `ReportTests.RF_REP_011_CA1_…`, `StructureEndpoints{Reports,TodayBoard}Tests.RF_REP_011_CA1_…` (2); `Reports.test.tsx`: `RF_REP_011_CA2_saves_Planta_turno_noche_…` |

Lo que la descripción de cada RF agrega y no es CA llega con sus bloques, como en RF-ADM-006 y RF-ADM-002. En RF-REP-003, los estados de F2 (retardo, ausencias justificadas, vacaciones) llegan con BLK-F2-005 y BLK-F2-010. En RF-REP-010, el porcentaje de resúmenes semanales confirmados es de BLK-F1-028 (D54 DD-4); las correcciones por estado, las señales de riesgo y los marcajes offline tardíos llegan con sus bloques. En RF-REP-011, la zona de visualización (Z7), los dados de baja y los filtros por grupo y por trabajador en la web llegan después; los filtros guardados viven en el navegador (S14).

No se registran:

- **RF-REP-001** (D54): su CA2 tiene pruebas (`StructureEndpoints{TeamToday,TodayBoard}Tests.RF_REP_001_CA2_…`, 2), pero su CA1 ("2 con retardo avisado") necesita los avisos de BLK-F2-005, que lo registra. Mientras, 35 presentes y 5 sin registrar (`RF_REP_001_D54_interim_…`).
- **RF-REP-006** (D54): su CA2 tiene prueba (`ReportTests.RF_REP_006_CA2_…`), pero su CA1 ("de las que 1 h autorizada") necesita las horas extra autorizadas de BLK-F2-011, que lo registra. Mientras, la diferencia es lo trabajado menos lo programado (`RF_REP_006_D54_interim_…`).
- **RF-REP-012** (D54): su CA2 tiene pruebas (`ReportExportTests.RF_REP_012_CA2_…`, `TeamTodayExportTests.RF_REP_012_CA2_…`), pero su CA1 (50,000 filas en segundo plano con aviso web) necesita el aviso N-29, que espera la PREGUNTA ABIERTA 9 (§17). La exportación en segundo plano ya se pide desde la web y se descarga en UX-113 (32i-1 y 32i-2), sin aviso; el CSV síncrono sigue hasta 10,000 líneas. El XLSX se pide en segundo plano desde 32j-1 (§19; la síncrona sigue en 422, 07), y el PDF espera a 29h-2 (D62).
- **Ningún SEC ni PRV:** 10 no le asigna ninguno a este bloque. SEC-002, SEC-003, SEC-028 y SEC-029, que sus pruebas también ejercen, ya están registrados desde BLK-F0-004 y BLK-F0-007. PRV-034 ("registro no acordado" en el reporte de cumplimiento) sigue en BLK-F1-029 y BLK-F1-030 (20k); los días sin convenio de REP-019 no lo cumplen.

### RNF-011: evidencia parcial

`TodayBoardPerformanceTests.RNF_011_the_boards_of_today_of_2000_workers_answer_in_a_p95_of_2_seconds_without_a_query_per_worker` (32c-2, §6) siembra 2,000 trabajadores sintéticos de una razón social y lee 50 veces cada tablero (`TodayBoardReader`; `TeamTodayReader` con los nombres de una página). Las lecturas van sin caché y después de una de calentamiento. La prueba afirma un p95 ≤ 2 s y entre 1 y 10 comandos de EF por lectura, y escribe p50, p95 y máximo. Por D54 es **evidencia parcial**, y RNF-011 sigue pendiente, por tres razones:

- mide los lectores dentro del proceso contra SQL Server en un contenedor de CI, no los endpoints con su autenticación, cuota y red;
- no corre en Azure SQL de staging;
- no es TST-103 (k6, BLK-F3-003 y GA).

Sí demuestra que una lectura no crece con el número de trabajadores (sin N+1, D23).

### Fuera del bloque, y adónde va

| Qué | Adónde |
|---|---|
| RF-REP-001 CA1 (retardo avisado; `notice`, `late` y `lateNotified` en la lista) | BLK-F2-005 |
| RF-REP-006 CA1 (horas extra autorizadas) | BLK-F2-011 (adelantado con P0, H-002) |
| Las ausencias autorizadas (`UNJ`, `PND`, `AUT`, `EXP ≠ PROG`), el fin de la leyenda de DD-2, G3 y G5 | BLK-F2-010 |
| RF-REP-012 CA1: el consumidor N-29 de `ExportCompletedV1` (el aviso web) y el crédito del CA. `POST /exports/reports`, su generación y su descarga con el alcance revalidado, con el caso de 50,000 filas (32i-1, §16), el botón en el reporte, los reportes en UX-113 y la plantilla N-29 (32i-2, §17) ya están | Este bloque (D54), cuando el dueño responda la PREGUNTA ABIERTA 9 (§17), junto con `PA-021-3` |
| XLSX de los reportes: en segundo plano está hecho (32j-1, §19) y la web lo pide (32j-2, §20); la exportación síncrona sigue en 422, como pide 07. Faltan el encabezado de 04 §4.0 y el XLSX de un reporte de hasta 10,000 filas | Preguntas 12 a 16 (§19 y §20) |
| PDF de los reportes | 29h-2, condicionado a la licencia de QuestPDF (D62) |
| `ExecutiveViewer` (la parte 32f), UX-110 y TST-081 de punta a punta; `mode=asClosed`, snapshots y `rep.PeriodUnitFact`; TST-103 con k6 | BLK-F3-003 (D55) |
| API-Timesheets (`GET /timesheets`) y el porcentaje de resúmenes confirmados de REP-019 | BLK-F1-028 (D54 DD-4) |
| G2 (viajeros en la zona del destino) | BLK-F2-006 |
| La exigibilidad de G6 (`MandatoryFrom`, gracia) | Cuando `EmployerRegistrationProfile` tenga contrato fuera de Platform (§8) |
| Los `REP` de 04 que F1 no cubre (puntualidad, ausentismo, extra, vacaciones, cumplimiento) y UX-111 completo | BLK-F3-004 |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **TST-091 de integración usa marzo de 2021, el gemelo de marzo de 2027.** Los dos años empiezan en viernes y ninguno es bisiesto, así que cada fecha cae en el mismo día de la semana; la prueba lo afirma fila por fila. La exportación pide una autenticación reciente contra el reloj de la API, que entonces debe ser el real, y para ese reloj marzo de 2027 todavía no cierra. Las cifras no dependen del año: el cierre (`CERR`) y el corte de MET-045 solo piden que el mes haya pasado, y la prueba no pide semanas, la única lectura del catálogo normativo por fecha. Las pruebas unitarias siguen en 2027, como 04 §3.0.
- `SUPUESTO:` **La prueba escribe los hechos como los escribe el consumidor, no recalcula jornadas por la API.** Del marcaje al hecho ya lo prueban `ReportingDailyFactTests`, `DailyFactReconciliationTests` y `WorkdayEndToEndTests` (TST-099). Lo que agrega TST-091 es que las cifras de 04 salen de la base, del alcance y de la API iguales a las del núcleo puro, en pantalla y en CSV.
- `SUPUESTO:` **Las pruebas provisionales se renombran en lugar de borrarse.** Siguen probando el comportamiento provisional de D54 (35 presentes y 5 sin registrar; la diferencia sin la parte autorizada). Con el nombre `RF_REP_00N_D54_interim_…` no acreditan el CA1 ante TST-090. BLK-F2-005 y BLK-F2-011 escriben las `RF_REP_00N_CA1_…` de verdad.
- `SUPUESTO:` **RF-REP-010 y RF-REP-011 se registran con sus CA, aunque su descripción pida más**, con el precedente de RF-ADM-006 y RF-ADM-002: TST-090 exige los CA, y lo demás queda escrito arriba con su bloque.

### Preguntas abiertas del bloque

1. **La leyenda de DD-2 fuera de los reportes.** D54 y D63 la piden en "los reportes", y la API y la web la ponen en REP-004, REP-005, REP-010 y REP-019. El tablero del día, "Mi equipo hoy" (UX-050) y la fila "Hoy" de UX-070 no la llevan: quien está en una ausencia autorizada aparece "Sin registrar" (MET-005), nunca "Falta". ¿Deben llevarla también? `SUPUESTO:` no se cambia en 32h. Agregarla es un aviso más en la respuesta y su texto en la web.
2. **Audiencias de REP-004, REP-005 y REP-010** (abierta desde 32d-2, §8 y §9). 04 §4 las deja a "J · RH · Dir", "J · RH · Aud" y "J · RH · Nom", y hoy las lee todo rol con `Report.View`. ¿Se acotan como REP-019? `SUPUESTO:` siguen abiertas a `Report.View`; acotarlas es una línea en `ReportCatalog.AudienceOf`.
3. **El gemelo de 2021 en TST-091 de integración.** ¿Basta, o se quiere el conjunto en 2027 con un reloj de la API adelantado y la exportación probada aparte? `SUPUESTO:` basta, por la razón de arriba.

### Trazabilidad del bloque

Lo que 10 BLK-F1-032 pide para terminar y dónde quedó:

| Criterio (10 BLK-F1-032) | Partes | Prueba |
|---|---|---|
| RF-REP-001 CA1 (35 presentes, 2 con retardo avisado, 3 sin marcar) | 32a, 32c-2, 32g-2 | Sin acreditar (D54): `RF_REP_001_D54_interim_…` (unitaria y de integración), `PresenceClassifierTests.The_shift_of_22_00_with_40_scheduled_…` |
| RF-REP-001 CA2 (el jefe ve solo su alcance) | 32c-1, 32c-2, 32g-2 | `StructureEndpoints{TeamToday,TodayBoard}Tests.RF_REP_001_CA2_…` (tablero y equipo), `TeamToday.test.tsx` |
| RF-REP-003 CA1 (la matriz de una quincena) | 32d-1b, 32e-1, 32g-3 | `AttendanceMatrixTests.RF_REP_003_CA1_…`, `StructureEndpointsReportsTests.RF_REP_003_CA1_…`, `Reports.test.tsx` (matriz) |
| RF-REP-006 CA1 (46 h, 47.5 h, +1.5 h de las que 1 h autorizada) | 32a, 32d-1, 32g-3 | Sin acreditar (D54): `ReportTests.RF_REP_006_D54_interim_…` |
| RF-REP-006 CA2 (el filtro de remotos) | 32d-1, 32g-3 | `ReportTests.RF_REP_006_CA2_…`, `StructureEndpointsReportsTests.RF_REP_006_…` |
| RF-REP-010 CA1 (el centro con 12 % sin convenio) | 32a, 32d-2, 32g-1, 32g-3 | `RecordQualityReportTests.RF_REP_010_CA1_…`, `StructureEndpointsRecordQualityTests.RF_REP_010_CA1_…`, `Reports.test.tsx` |
| RF-REP-011 CA1 (RH de A ve solo a A) | 32c-1, 32c-2, 32d-1, 32d-2 | `ReportTests.RF_REP_011_CA1_…`, `StructureEndpoints{Reports,TodayBoard}Tests.RF_REP_011_CA1_…` (2), `StructureEndpointsGoldenReportsTests.TST_091_…` |
| RF-REP-011 CA2 (el filtro guardado) | 32g-3 | `Reports.test.tsx`: `RF_REP_011_CA2_saves_Planta_turno_noche_…`, `savedFilters.test.ts` |
| RF-REP-012 CA1 (50,000 filas en segundo plano con aviso) | 32i-1, 32i-2; el aviso espera la pregunta 9 (§17) | Sin acreditar (D54). La API, las 50,048 líneas y la descarga revalidada están en `StructureEndpointsReportExportsInBackgroundTests.A_report_exported_in_the_background_…` (§16); el botón tras el 422 `ReportTooLarge` del CSV síncrono y UX-113, en `Reports.test.tsx` y `Downloads.test.tsx` (§17). Falta el aviso web N-29 |
| RF-REP-012 CA2 (los acentos en Excel es-MX) | 32e-1, 32e-2, 32g-2, 32g-3 | `ReportExportTests.RF_REP_012_CA2_…`, `TeamTodayExportTests.RF_REP_012_CA2_…`, `StructureEndpoints{ReportExport,TeamTodayExport}Tests.RF_REP_012_…` (2) |
| RF-REP-012 (los formatos de 04 §4.0: XLSX con tipos reales) | 32j-1 | Sin acreditar: el XLSX en segundo plano, en `ReportExportTests.The_xlsx_of_…` y `StructureEndpointsReportExportsInXlsxTests.A_report_exported_in_the_background_as_xlsx_…` (§19); el PDF espera a 29h-2 (D62) |
| Tablero del día p95 ≤ 2 s con 2,000 trabajadores (RNF-011) | 32b-2, 32c-1, 32c-2 | Evidencia parcial (D54): `TodayBoardPerformanceTests.RNF_011_…` |
| Fórmulas de 04 probadas con datos dorados (TST-091, TST-099) | 32a, 32d-1, 32d-2, 32e-1, 32h | `LeonMarch2027Tests`, `RecordQualityReportTests`, `ReportExportTests.TST_091_…`, `StructureEndpointsGoldenReportsTests.TST_091_…`, `MetricSetsTests.TST_099_…`, `WorkdayEndToEndTests.TST_099_…` (2) |

Y lo que el bloque implementa (10, "Implementa"):

| Requisito | Partes | Estado |
|---|---|---|
| RF-REP-003, RF-REP-010, RF-REP-011 | 32a–32e, 32g, 32h | CA probados; registrados en TST-090 |
| RF-REP-001, RF-REP-006, RF-REP-012 | 32a–32e, 32g, 32i-1, 32i-2 | Cierre parcial (D54): CA2 probados, CA1 pendientes (BLK-F2-005, BLK-F2-011 y la pregunta 9, §17) |
| D23 (sin Hyperscale ni réplica de lectura; sin N+1) | 32b-2, 32c-1, 32c-2, 32d-1 | Agregación al vuelo sobre `rep.DailyEmployeeFact` (S1); `OPENJSON` y conteo de comandos en `TodayBoardPerformanceTests` |
| UX-050 (web), UX-070 básico, UX-111 básicos; los reportes en UX-113 | 32g-1, 32g-2, 32g-3, 32i-2 | `TeamToday.test.tsx`, `HrDashboard.test.tsx`, `Reports.test.tsx`, `Downloads.test.tsx`, `web-admin.spec.ts` (paso 16) |
| `ENT-DailyEmployeeFact`, `ENT-WorkdayRecord` | 32b-1, 32b-2, 32b-3 | `ReportingSchemaTests`, `ReportingDailyFactTests`, `DailyFactReconciliationTests` |
| API-Reports, API-Team, API-Exports | 32c-1, 32c-2, 32d-1, 32d-2, 32d-1b, 32e-1, 32e-2, 32i-1 | `StructureEndpointsTests.*Report*`, `*TeamToday*`, `*TodayBoard*`; `POST /exports/reports` en 32i-1 (§16) |
| API-Timesheets | — | Pasa a BLK-F1-028 (D54 DD-4) |

Queda fuera del cierre lo de la tabla "Fuera del bloque, y adónde va".

### Cambios a docs propuestos (PR de documentación aparte)

Ya los cubre el PR de documentación [#334](https://github.com/Eduard0corona/ChecadorDigital/pull/334) (no se repiten aquí):

- 10 BLK-F1-032: el cierre parcial con los tres CA pendientes y lo provisional, la leyenda de DD-2, "Sin registro" (D63), RNF-011 pendiente y la exportación asíncrona como parte pendiente del bloque. También el "No incluye" (`ExecutiveViewer` a BLK-F3-003; el resumen semanal a BLK-F1-028) y el "Depende de" BLK-F1-021 y BLK-F1-029.
- 10 BLK-F1-028: API-Timesheets y RF-REP-010 (parcial, el porcentaje de resúmenes); `GET /timesheets` trazado a RF-COR-009 y NRM-016 en 07.
- 07: las filas de `GET /reports/{reportCode}/export` y `GET /team/today/export` (roles, reautenticación, audiencia de REP-019, tope de 10,000 líneas) y sus filas de §2.3; `ReportTooLarge` y `ReportOptionNotAvailable` en §1.3; `POST /exports/reports` asíncrono (D54).
- 10 §3.7 y 12, regenerados.

Nuevos, que [#334](https://github.com/Eduard0corona/ChecadorDigital/pull/334) no cubre:

- 07 `GET /reports/{reportCode}`: el parámetro `view=summary|matrix`, que distingue REP-005 y REP-004 del alias `attendance` (§9).
- 07 `GET /team/today`: `date` (hoy o ayer), `shift`, `limit` de hasta 200 por omisión, la lista como `people` y `metricVersion`, `shift`, `shifts` y `nextCursor` en la respuesta (§6, S7, S16).
- 04 §2.2 (y por él 06 `ENT-DailyEmployeeFact`, que toma todas sus columnas): `ExpectedStartUtc` y `RegistrationGraceMinutes` (§4, S21).
- 04 §2.2 frente a 06: el vocabulario de `ScheduleKind` (`Fixed`, `Rotating`, `Flexible`, `None` frente a `Fixed`, `WeeklyVariable`, `Flexible`, `Unscheduled`; §2).
- 04 §2.7: el barrido escribe también `d+1` (S8, §4).
- 04 §1.8: `CERR` al inicio de `d + 1` más `open_workday_max_hours` más `absence_detection_delay_hours`, en lugar de `ExpectedEndOrdinary + delay` (§1).
- 04 MET-045 y 03 §12.3: la política `Reports.agreement_threshold_percent` para el umbral de 95 % (§8).
- 04 §4: las audiencias de REP-004, REP-005 y REP-010 frente a `Report.View`, según lo que decida el dueño (pregunta 2).
- 06 `ENT-PunchView`: el índice `IX_PunchView_Effective` `(TenantId, EmployeeId, EffectiveOccurredAtUtc)` de la presencia y los marcajes vigentes; 06 no lista índices de la proyección (§3).
- 11 §3.3: el conjunto dorado de métricas (`tests/Jornada.Modules.Reporting.Tests/Metrics/FactRows.cs`, en C#, no YAML; §1), y en TST-091 "MET-001…059" en lugar de "MET-001…057", porque MET-058 y MET-059 también tienen valor dorado.

## 16. Exportación asíncrona de reportes: API y generación (parte 32i-1)

`POST /api/v1/exports/reports` (API-Exports, `Exports_RequestReports`): el mismo reporte que `GET /reports/{reportCode}/export` (§10), pedido en segundo plano y sin el límite de 10,000 líneas. Responde `202` con `Location` a `GET /exports/{exportId}` y el cuerpo `ExportAccepted` del `POST /exports/authority`. La cola `exports` lo genera con el alcance que su solicitante tiene en ese momento, y el archivo se descarga por los endpoints de siempre solo mientras el alcance de quien lo baja alcance a todos los trabajadores que contiene (D54, D63). Agrega una tabla (`rep.ExportEmployee`, migración _expand_). No toca la web: el aviso N-29 de `ExportCompletedV1`, el botón y el crédito de RF-REP-012 CA1 son de 32i-2.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoint | `Exports/ExportEndpoints.cs` (`RequestReportAsync`) | `Report.Export` (07: MGR, HR, ADM, PAY, AUD), `RequireRecentAuthentication()`, `RequireIdempotencyKey()` y la cuota `exports`. El alcance es el de la exportación síncrona: `ReportEndpoints.ScopeForAsync` con la audiencia de REP-019, y 404 si el reporte no es para quien lo pide. `202` con `Location` y `ExportAccepted`; la cola llena es el 429 `RateLimited` de `ExportQueue`, como en autoridad |
| Cuerpo | `Exports/RequestReportExport.cs` (`ReportExportDraft`) | `reportCode` (código `REP-###` o alias) y los parámetros de `GET /reports/{reportCode}/export` sin `limit` ni `cursor`: `from`, `to`, `granularity`, `groupBy`, `mode`, `view`, `employerId`, `workSiteId`, `departmentId`, `teamId`, `managerId`, `managerReach`, `employeeId`, `workMode`, `format` y `separator` |
| Comando | `RequestReportExportCommand`, `RequestReportExportValidator`, `RequestReportExportHandler` | El validador es el del reporte más el formato, el separador y `reportCode` obligatorio (400). El handler responde 422 `ReportOptionNotAvailable` para `xlsx` y `pdf` y pide a `GetReportHandler.RefusalAsync` las mismas respuestas que la pantalla: 404 para un reporte que no existe o un filtro que el tenant no tiene, 422 para `asClosed`, `year` y `payPeriod`. Después revisa la cuota y escribe en una transacción tres cosas: la fila `ExportJob` (`Kind = Report`, `ReportCode` canónico, `REP-004` para la matriz), `ExportRequestedV1` en el outbox y la entrada `ExportRequested` en la bitácora |
| La lectura del reporte | `Reports/GetReport.cs` | `RefusalAsync` (lo que el reporte rechaza, sin leerlo) y `AnswerAsync(query, maxRows)`, que devuelve la vista y los trabajadores de sus filas (y los grupos nombrados con `groupBy=employee` o `manager`). La pantalla, el CSV síncrono y la generación usan el mismo camino (`PrepareAsync`) |
| Generación | `Exports/GenerateExportJob.cs`, `Exports/ReportExportGenerator.cs` | `ProduceAsync` elige la estrategia por `Kind`: autoridad como antes, reportes en un alcance de DI propio y lo demás `ExportKindNotSupported`. La de reportes lee los filtros, resuelve otra vez el alcance, pide el reporte con todas sus filas y escribe el CSV con `ReportCsv` y `CsvExportWriter`. El archivo lleva BOM, el separador pedido y el apóstrofo ante una fórmula, y va en _streaming_ a `IExportBlobStore` mientras se calcula su SHA-256 (`ExportFileStream`) |
| Completar | `CompleteReportExportCommand` y su handler | En una transacción: el `ExportFile` (append-only), las filas de `rep.ExportEmployee`, `Completed`, las líneas, el corte (`basis = ReportAsOf`, `takenAt`, `dataAsOf`), los 7 días del archivo y `ExportCompletedV1` en el outbox. Solo la generación que tomó la exportación la completa: otra recibe el 409 de siempre y borra su archivo, así que un reintento deja un archivo y una completación |
| El alcance en el job | `Jornada.Application/Authorization/PermissionReach.cs`, `IPersonAccess`; `Organization/Authorization/PersonAccessReader.cs`; `EmployeeAccounts.FindMembershipAsync` | Lo que `PermissionAuthorization` de la API hacía con un `ClaimsPrincipal` pasa a un núcleo común que toma las asignaciones. La API lo usa con las de la sesión, y el job con las que `IPersonAccess` lee sin caché del solicitante en el tenant de la exportación: su membresía, su expediente de trabajador y sus roles vigentes |
| Fallas | `ExportGenerationErrors` | Cuatro códigos nuevos, sin datos personales: `ExportAccessRevoked` (el solicitante ya no es miembro activo o ya no tiene `Report.Export` para ese reporte), `ExportScopeEmpty` (su alcance ya no alcanza a nadie), `ExportReportRefused` (el reporte rechaza ahora lo que admitió al pedirse) y `ExportReportTooLarge` (más de 1,048,575 líneas). Los reintentos, `ExportFiltersUnreadable` y `ExportGenerationFailed` siguen como en 29 |
| Descarga | `Exports/ReportExportAccess.cs`, `IssueDownloadLink.cs`, `DownloadExportFile.cs` | Además de quien ve la exportación (`ExportJobs.CanSee`: el solicitante y el administrador), el enlace y la descarga de un reporte resuelven el alcance de `Report.Export` de la sesión y piden que alcance a cada trabajador de `rep.ExportEmployee`. Si no, el 404 de una exportación que no se ve. El alcance de todo el tenant pasa sin leer las filas, y las otras clases de exportación no cambian |
| Esquema | `Persistence/ExportJob.cs` (`ExportEmployee`), `ReportingDbContext`, migración `ReportingExportEmployee`, `db/security/table-classes.json` | `rep.ExportEmployee (TenantId, ExportJobId, EmployeeId)`: PK agrupada en ese orden y FK a `ExportJob` con el tenant. Es `ITenantOwned` (filtro de EF) y tiene RLS por introspección. Su clase es `Mutable` porque la expiración borra sus filas; el `ExportFile` se queda como bitácora |
| Expiración | `Exports/ExportExpiry.cs` | Al expirar un archivo se borran sus filas de `rep.ExportEmployee` (`ExecuteDelete`) |
| Inventario | `Compliance/Retention/PersonalDataInventory.cs` | `rep.ExportEmployee` entre los almacenes operativos, con su retención de 7 días en un `SUPUESTO` |
| Cliente | `openapi/v1.json`, `packages/api-client` | La operación `Exports_RequestReports` (`x-permission: Report.Export`, `x-roles` de 07) y el esquema `ReportExportDraft`, con el cliente regenerado para el _hook_ de 32i-2 |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El archivo se genera con el alcance de ahora, no con el de la solicitud.** Si el alcance se angosta, el archivo trae menos filas: es lo que la pantalla muestra en ese momento, y D63 quiere que el jefe de antes deje de ver al trasladado. Fallar ante cada traslado haría frágil la exportación, y generar con el alcance de la solicitud metería trabajadores que el solicitante ya no alcanza. Si el alcance se ensancha, el archivo también crece (pregunta 5).
- `SUPUESTO:` **Sin membresía activa, sin `Report.Export` para ese reporte o con un alcance vacío, la generación falla sin archivo.** El job lee la membresía, y un miembro suspendido falla con `ExportAccessRevoked`, aunque en la API sus roles sigan contando mientras su sesión vive. Un alcance vacío al pedir se acepta, como el CSV síncrono que exporta el reporte vacío, y falla al generar con `ExportScopeEmpty`.
- `SUPUESTO:` **El segundo factor de SEC-024 (pregunta 4).** Un job no tiene sesión. La solicitud guarda en `FiltersJson` si su sesión pasó un segundo factor (`secondFactor`, `amr = mfa`). El job cuenta los roles que lo exigen solo si la solicitud lo pasó, así que nunca cuenta más que la solicitud. La descarga usa el segundo factor de su propia sesión, y la bitácora no lo guarda.
- `SUPUESTO:` **La descarga se niega con 404** (pregunta 6). Es la convención de las exportaciones (`ExportReads.NotFound`): quien ya no puede tener un archivo no distingue si existe, y no se dice de quién son los datos. Se revisa en cada enlace y en cada descarga, también con un enlace emitido antes del traslado.
- `SUPUESTO:` **Los trabajadores del archivo se guardan como ids en `rep.ExportEmployee`, no como un predicado del alcance.** "El equipo de M" es el mismo predicado aunque cambien sus miembros, y compararlo no niega el caso de D63. Las filas son solo ids, sin nombres; viven lo que vive el archivo (la expiración las borra a los 7 días) y no pasan por `IsHeld()`, porque son un control de acceso y los hechos de los que salen siguen en `rep.DailyEmployeeFact`.
- `SUPUESTO:` **Un archivo sin trabajadores** (un filtro que no deja filas) se descarga con el permiso: solo trae el encabezado y `Total`.
- `SUPUESTO:` **El tope es de 1,048,575 líneas después del encabezado** (pregunta 7), lo que cabe en una hoja de cálculo con su encabezado: RF-REP-012 CA2 abre el archivo en Excel. La línea `Total` de un resumen cuenta (`ReportCsv.FileLines`, `ReportExportRequest.FitsASheet`; MINOR de la revisión de #426, corregido en 32i-2): un resumen pasa con hasta 1,048,574 filas. Más falla con `ExportReportTooLarge`. 50,048 líneas pasan (las pruebas).
- `SUPUESTO:` **El nombre del archivo va en minúsculas, `rep-005_2026-08-01_2026-10-31.csv`** (pregunta 8): `CK_ExportFile_FileName` (29d) solo admite minúsculas. El CSV síncrono sigue en `REP-005_…`, porque no se guarda.
- `SUPUESTO:` **La solicitud pide autenticación reciente** (07 §2.2, "exportaciones"), como la síncrona y la de autoridad.
- `SUPUESTO:` **La bitácora usa el vocabulario de las exportaciones:** `ExportRequested` sobre `ExportJob`, como autoridad. El alcance lleva el reporte, el rango, la forma, el formato, el separador y los ids de los filtros, como `ReportExported` (§10), sin nada personal ni el segundo factor. Los cambios llevan el estado y el código del reporte.
- `SUPUESTO:` **`RowCount` no cuenta el encabezado ni la línea `Total`**, como las líneas de la exportación síncrona. La matriz no tiene `Total`.
- `SUPUESTO:` **El `ReportCode` de la exportación es el código canónico de 04**, `REP-004` para la matriz: `CK_ExportJob` pide `REP-###` cuando `Kind = Report`. `FiltersJson` guarda lo que se pidió, alias incluido.
- `SUPUESTO:` **El corte de un reporte es `{"basis":"ReportAsOf","takenAt":…,"dataAsOf":…}`**: cuándo leyó el reporte y hasta cuándo estaban actualizados sus hechos. `GET /exports/{id}` lo muestra como el de autoridad.
- La cancelación (solo en cola, 409 `InvalidStateTransition` después) y la expiración (7 días, `ExpiredExportsJob`) son las de 29, sin cambios. Una exportación cancelada no se genera.

### Preguntas abiertas de la parte

4. **El segundo factor en el job (SEC-024).** ¿Basta con guardar en la solicitud si su sesión lo pasó y nunca contar más en el job, o los roles que lo exigen nunca deben contar en el job? Con la segunda opción, un jefe o RH con MFA no podría exportar en segundo plano. `SUPUESTO:` la primera.
5. **Un alcance que se ensanchó entre la solicitud y la generación.** ¿El archivo crece con él, que es lo que la pantalla muestra en ese momento, o se acota a la intersección con el alcance de la solicitud? Acotarlo pediría guardar ese alcance. `SUPUESTO:` crece.
6. **El estado de la negativa de descarga.** ¿Basta el 404 de las exportaciones, o se quiere un 403 que diga que el archivo ya no es para quien lo pide? Ese 403 diría que existe. `SUPUESTO:` 404.
7. **El tope del archivo.** ¿1,048,575 líneas (una hoja de Excel), otro número, o ninguno? `SUPUESTO:` 1,048,575.
8. **El nombre del archivo en mayúsculas.** ¿Se relaja `CK_ExportFile_FileName` para que el archivo asíncrono se llame `REP-005_…` como el síncrono, o se queda en minúsculas? Relajarlo es una migración _expand_ de un `CHECK`. `SUPUESTO:` minúsculas.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-012 CA1 (50,000 filas en segundo plano con aviso): **en curso, sin acreditar** (D54). Falta el aviso web, que es de 32i-2 | `RequestReportExportHandler`, `ReportExportGenerator`, `CompleteReportExportHandler` | `StructureEndpointsReportExportsInBackgroundTests.A_report_exported_in_the_background_writes_50000_lines_…` (50,048 líneas, BOM, encabezado, `;`, SHA-256, `ExportCompletedV1`), sin el id del CA en el nombre |
| 07 `POST /exports/reports` (roles, K, `202` con `Location`), RF-REP-012 (las respuestas de la exportación síncrona) | `ExportEndpoints.RequestReportAsync`, `RequestReportExportValidator`, `GetReportHandler.RefusalAsync` | `StructureEndpointsReportExportsInBackgroundTests.A_report_exported_in_the_background_answers_as_the_export_on_screen_…`, `RequestReportExportTests` |
| D54 y D63 (el alcance al generar) | `ReportExportGenerator.ScopeAsync`, `PermissionReach`, `IPersonAccess` | `StructureEndpointsReportExportsInBackgroundTests.A_report_exported_in_the_background_is_generated_with_the_scope_…` |
| D54 y D63 (el alcance al descargar: el traslado y el permiso quitado) | `ReportExportAccess`, `IssueDownloadLinkHandler`, `DownloadExportFileHandler` | `StructureEndpointsReportExportsInBackgroundTests.The_file_of_a_report_exported_in_the_background_is_downloaded_only_while_…` |
| D39 (7 días del archivo), cancelación y reintentos de 29 | `ExportExpiry`, `CancelExport`, `GenerateExportJob` | Las dos pruebas anteriores; `ExportGenerationTests` (autoridad, sin cambios) |
| SEC-002 (`rep.ExportEmployee` por tenant), SEC-003 (TST-050) | Migración `ReportingExportEmployee`, RLS, `ITenantOwned` | `ExportSchemaTests.SEC_002_the_workers_of_the_file_of_an_exported_report_…`, `Tst050Tests.SEC_003_…` (`Exports_RequestReports`), la prueba de aislamiento de `A_report_exported_in_the_background_answers_…` |
| SEC-029 (TST-050), SEC-054 (reautenticación) | `RequiredPermissionMetadata(Report.Export)`, `RequireRecentAuthentication` | `Tst050Tests` (matriz de `x-roles`), `ExecutiveViewer` 403 |
| 08 (protección de fórmulas en el CSV) | `CsvExportWriter` (29a, 32e-1) | El centro `=1+1` sale como `'=1+1` en `A_report_exported_in_the_background_answers_…` |
| D56 (inventario de datos personales) | `PersonalDataInventory.Operational` | `PersonalDataInventoryTests`, `PersonalDataInventoryGateTests` |

No se registra nada en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

### Pruebas

- **Unitarias**, en `tests/Jornada.Modules.Reporting.Tests/Exports/RequestReportExportTests.cs` (6 casos y una teoría de 6, 12 en total):
  - la solicitud se lee de sus filtros como se escribió, con el segundo factor;
  - unos filtros que no se leen así dan `null`;
  - la bitácora lleva el reporte, los filtros, el formato y el separador, nunca el segundo factor;
  - el nombre del archivo;
  - la forma del cuerpo (código obligatorio, formato, separador, los 92 días del reporte);
  - el corte, que `ExportReads.Cutoff` lee;
  - el tope.

  En Compliance, la lista de almacenes operativos incluye `rep.ExportEmployee`.
- **De integración** (SQL Server y Azurite en Testcontainers), `StructureEndpointsTests.ReportExportsInBackground.cs`, con el reloj real y la generación y la expiración corridas por la prueba en la API, como Hangfire las corre en el worker:
  1. **50,000 líneas.** Siembra con SQL 544 trabajadores en 92 días (50,048 hechos) y pide REP-005 por trabajador y día con `;`. Comprueba:
     - la fila en cola con sus filtros y `secondFactor`;
     - `Completed` con 50,048 líneas y 7 días;
     - `rep-005_2026-08-01_2026-10-31.csv` con 544 trabajadores en `rep.ExportEmployee`;
     - la descarga: BOM, `text/csv`, el SHA-256 en los bytes y en `Repr-Digest`, 50,048 + 3 líneas, el encabezado en es-MX y 92 líneas por trabajador;
     - la línea `Total`;
     - la entrada `ExportRequested` sin el segundo factor;
     - un solo `ExportCompletedV1`.
  2. **Las respuestas, la cola y el aislamiento.**
     - `xlsx`, `pdf` y `asClosed` dan 422 `ReportOptionNotAvailable`.
     - `REP-999`, `record-quality` para nómina y un `employerId` ajeno dan 404.
     - `separator=pipe`, 120 días y sin `reportCode` dan 400. `ExecutiveViewer` recibe 403, y nada queda en cola.
     - Un filtro fuera del alcance de RH de un centro da 200 en la síncrona y 202 en la asíncrona.
     - La misma `Idempotency-Key` repetida da la misma exportación. Con otro cuerpo da 422 `IdempotencyKeyReused`.
     - Cancelar en cola da 200. Después, cancelarla otra vez da 409 `InvalidStateTransition`, y no se genera.
     - Un primer intento cuya completación falla deja la exportación en `Running` y sin blobs. El reintento deja un archivo y un `ExportCompletedV1`.
     - El centro `=1+1` sale como `'=1+1`. Una exportación completa no se cancela (409).
     - El administrador del tenant B recibe 404 al verla, cancelarla, pedir su enlace y descargarla.
  3. **El alcance al generar.**
     - RH sin su rol da `ExportAccessRevoked`, y RH suspendido también.
     - RH de un centro sin nadie da `ExportScopeEmpty`.
     - La jefa cuyo trabajador se trasladó después de pedir genera solo con el que le queda, y el CSV no trae al trasladado. Ninguno de los que fallan deja archivo.
  4. **El alcance al descargar.**
     - La jefa genera un archivo con Wendy, y Wendy se traslada. La jefa recibe 404 al pedir el enlace y con la URL que ya tenía; el administrador lo baja.
     - RH pierde su rol después de generar y recibe 404 en el enlace y en la descarga.
     - A los 7 días y un minuto, `ExpiredExportsJob` expira los archivos y borra sus trabajadores, y el enlace da 409 `ExportFileExpired`.
- `ExportSchemaTests.SEC_002_the_workers_of_the_file_of_an_exported_report_…`:
  - la PK y la FK;
  - el filtro y el bloqueo de RLS desde otro tenant;
  - el `DELETE` de la aplicación.
- TST-050: el _fixture_ de `Exports_RequestReports` en `OperationFixtures` y la operación en la lista de SEC-003.

### Comandos y evidencia

```text
dotnet build Jornada.slnx -c Release -warnaserror                      0 Warning(s), 0 Error(s)
dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release   544 correctas
dotnet test --project tests/Jornada.ArchitectureTests -c Release         233 correctas
dotnet test --project tests/Jornada.Api.Tests -c Release                 310 correctas (instantánea de OpenAPI)
dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release  438 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-method "*report_exported_in_the_background*" …  4 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class "*ExportSchemaTests" …                     5 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class "*ExportGenerationTests"                   18 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class "*Tst050Tests"                             3 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class "*MigrationsModelTests" (y Reporting/Rls)  31 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-method … (17 de exportaciones y reportes)         17 correctas
pnpm --filter @jornada/api-client generate && pnpm --filter @jornada/web typecheck                                       sin errores
python3 tools/check_rf_tests.py · check_sec_tests.py · check_expand_contract.py · check_banned_packages.py              pasan
```

### Cambios a docs propuestos (PR de documentación aparte)

- 07 API-Exports, `POST /exports/reports`: el esquema del cuerpo, que ni 07 ni su fragmento OpenAPI tienen. Es `ReportExportDraft`:
  - `reportCode` (obligatorio, `REP-###` o alias);
  - `from` y `to` (`yyyy-MM-dd`, hasta 92 días);
  - `granularity`, `groupBy`, `mode`, `view`;
  - `employerId`, `workSiteId`, `departmentId`, `teamId`, `managerId`, `managerReach`, `employeeId`, `workMode`;
  - `format` (`csv`; `xlsx` y `pdf` dan 422 hasta 29h);
  - `separator` (`comma` por defecto, `semicolon`, `tab`).

  La respuesta es `202 ExportAccepted` con `Location`. Los errores son los de `GET /reports/{reportCode}/export` más 401 `ReauthenticationRequired`, 422 `IdempotencyKeyReused` y 429 `RateLimited`. La reautenticación va en la fila y en §2.2.
- 06 ENT-ExportJob y ENT-ExportFile: la entidad nueva `ENT-ExportEmployee` (`rep.ExportEmployee`) con su vida (la del archivo) y su clase. Los códigos de `ErrorCode` de un reporte: `ExportAccessRevoked`, `ExportScopeEmpty`, `ExportReportRefused` y `ExportReportTooLarge`. El corte `ReportAsOf` en `CutoffJson`.
- 06 ENT-ExportFile frente a 04 y §10: el nombre `REP-###_desde_hasta.csv` en minúsculas (pregunta 8).
- 08 §5 (inventario de datos personales, D56): `rep.ExportEmployee` como almacén operativo de 7 días.
- 05 §11.4: la descarga de un reporte revalida el alcance contra los trabajadores del archivo (D54, D63).
- 10 BLK-F1-032: la parte pendiente en dos, 32i-1 (esta) y 32i-2 (el aviso N-29, el botón en el reporte y en UX-113, y el crédito de RF-REP-012 CA1).

### Rollback

Revertir el _squash_ del PR. La migración `ReportingExportEmployee` es _expand_ (una tabla nueva) y se queda: el código anterior no la lee, y una corrección hacia adelante la borra si hiciera falta. Al revertir:

- las exportaciones de reportes que estén en cola o en curso fallan con `ExportKindNotSupported` en el worker, como antes de esta parte;
- las ya completas se siguen descargando hasta su expiración, sin la revisión del alcance;
- `POST /exports/reports` vuelve a no existir (404) y el cliente generado pierde su _hook_, que la web aún no usa.

## 17. Exportación asíncrona en la web y N-29 en el catálogo (parte 32i-2)

La web pide en segundo plano un reporte que no cabe en el CSV síncrono, y UX-113 muestra los reportes como lo que son: sin folio, manifiesto firmado ni código de verificación. N-29 ("Tu archivo está listo") entra al catálogo de notificaciones, **sin consumidor**: `ExportCompletedV1` no dice quién pidió la exportación, y Notifications no puede preguntarlo (PREGUNTA ABIERTA 9). Por eso **RF-REP-012 CA1 sigue sin acreditar**: no hay prueba `RF_REP_012_CA1` ni cambio en `tools/gates/implemented-rf.txt`. Sin endpoints, eventos, permisos, paquetes ni reglas de arquitectura nuevos; la única migración es la _expand_ de los `CHECK` de `notif.Notification`.

| Qué | Dónde | Cómo |
|---|---|---|
| El botón | `apps/web/src/pages/reports/BackgroundExport.tsx`, `ReportsPage.tsx` | Cuando "Exportar CSV" responde 422 `ReportTooLarge`, el bloque dice que el reporte pasa de 10,000 filas y ofrece "Generar en segundo plano" (o acotarlo). El botón llama a `useExportsRequestReports` con su `mutationFn` propia, que agrega la `Idempotency-Key`. Con `202 ExportAccepted`, el bloque se cambia por la confirmación "Pedimos tu reporte" (con el foco en su título), el estado ("En cola") y el enlace "Seguirlo en el centro de descargas" a `/reportes/descargas/{exportId}` |
| El cuerpo | `reports.ts` (`backgroundDraft`) | El `ReportExportDraft` del mismo reporte que el CSV: el alias (`attendance`, …), las fechas, el desglose, la agrupación, `view=matrix` para la matriz, los ids de los filtros y la modalidad (`reportParams`); `mode`, `managerId`, `managerReach` y `employeeId` en `null`, `format = csv` y `separator = comma`. Escribe todos los campos, así que la misma elección es el mismo cuerpo |
| La llave | `ReportsPage.tsx` (`ExportReport`), `app/idempotency.ts` | `useIdempotencyKey` vive en el bloque de exportación, que se reinicia al cambiar la elección (está `key`-eado por ella), no en el bloque del 422. El mismo reporte pedido otra vez, desde el botón o tras un nuevo 422 de "Exportar CSV", conserva su llave; la llave se olvida al aceptarse (otra solicitud del mismo reporte es otra exportación) |
| Las respuestas | `reports.ts` (`backgroundFailure`), `BackgroundExport.tsx` | 401 → confirmar la identidad (`ReauthNotice`) y volver con los mismos filtros; sin red → "No sabemos si la solicitud llegó", con la misma llave; 422 `ReportOptionNotAvailable` → la opción aún no existe en segundo plano; 403; 404 (el reporte o una unidad del filtro ya no se alcanza); 409 con `Retry-After` → "ya está en camino"; 409 sin él → "quizá ya quedó pedido", con el enlace al centro de descargas; 429 → el límite de exportaciones de la organización, con sus segundos; cualquier otra (un 5xx incluido) → "No pudimos pedir el reporte" con su código de soporte. Cada falla dice si se pidió algo, y el mismo botón vuelve a pedirlo |
| La lista de UX-113 | `downloads/DownloadsPage.tsx`, `downloads/exports.ts` (`isReport`) | La fila de un reporte se nombra por su código ("Reporte REP-005") y su periodo, y en la columna "Folio" dice "Sin folio", sin botón de copiar ni hash. La cancelación de un reporte dice "Cancelamos el reporte pedido el …", sin folio (`cancelledText`) |
| El detalle de UX-113 | `downloads/ExportDetailPage.tsx` | El id se llama "Identificador" (con "Copiar el identificador"), y una nota dice que un reporte no lleva folio, manifiesto firmado ni código de verificación, y que su archivo se comprueba con su SHA-256. En cola o generándose, dice que la página se actualiza sola, sin prometer aviso. Una falla de la generación (`ExportAccessRevoked`, `ExportScopeEmpty`, `ExportReportRefused`, `ExportReportTooLarge`, §16) se dice con palabras y su código para soporte; las demás, como antes |
| El 404 del enlace | `ExportDetailPage.tsx` (`ExportFiles`) | En un reporte, el 404 de `POST …/download-links` dice que el archivo ya no existe o que el alcance de hoy ya no incluye a todas las personas que contiene (D54, D63, §16), y que se pida otra vez desde Reportes; la página vuelve a leer la exportación, como con cualquier 404 |
| Textos | `packages/i18n/src/es-MX.ts` | `page.reports.export.background` (en lugar de `page.reports.export.tooLarge`, que ya nada usa) y, en `page.downloads`, `list.noFolio`, `detail.identifier`, `detail.copyIdentifier`, `detail.reportNote`, `detail.waitingReport`, `detail.failedReasons`, `detail.failedCode`, `files.notFoundReport` y `cancel.doneReport`. La ayuda de "Exportar CSV" agrega "uno más grande se genera en segundo plano" |
| N-29 | `Notifications/Templates/NotificationCatalog.cs`, `Domain/Templating/NotificationEventDefinition.cs`, `Domain/NotificationSubject.cs` | `NotificationEventCode.ExportReady` (N-29), no obligatoria ni crítica, con in-app y correo por defecto y sin push (09 §7.2). In-app: "Archivo listo" / "Ya puedes descargar {{ tipo_archivo }}. El enlace de descarga caduca en 24 h; puedes generar otro mientras el archivo exista." Correo: "Tu archivo está listo", con el cuerpo genérico de 21a. `tipo_archivo` es una `Choice` `Personal` (`Authority` → "tu exportación para la autoridad", `Report` → "tu reporte"); el asunto es un `ExportJob` (`NotificationSubjectType.ExportJob`, el `exportId`). Va al final de `NotificationCatalog.All` |
| Esquema | `Persistence/Migrations/20261214153231_NotificationExportReady.cs` | _Expand_: `CK_Notification_EventCode`, `CK_Notification_IsCritical`, `CK_Notification_Subject` y `CK_Notification_TitleKey` admiten `ExportReady`, `ExportJob` y `ExportReady.v1`, porque salen del catálogo (21b). Solo ensanchan; el `Down` deja los de antes |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El segundo plano se ofrece al 422, no como un segundo botón.** UX-111 (09 §6.6) tiene un solo "Exportar", que pasa a segundo plano con más de 10,000 filas, y D54 deja el CSV síncrono como el camino de hasta 10,000 líneas. La página no sabe cuántas líneas tendrá el CSV antes de que la API responda, así que el 422 `ReportTooLarge` es el momento en que el reporte "no cabe".
- `SUPUESTO:` **La persona lo pide; nada se encola solo.** La cuota de exportaciones del tenant (20 por hora y 3 en curso, §16) es la misma de las exportaciones para la autoridad, y un reporte pedido sin querer ocuparía un lugar de una inspección. Por eso el 422 ofrece el botón y la opción de acotar el reporte.
- `SUPUESTO:` **La confirmación no promete aviso.** 09 UX-111 dice "Generaremos el archivo en segundo plano y te avisaremos"; mientras N-29 no tenga consumidor (pregunta 9), la página dice que lo busque en el centro de descargas y enlaza la exportación. Lo mismo en el detalle de un reporte en cola. Los textos de autoridad y el genérico de UX-113 que sí prometen aviso ("Te avisaremos cuando esté lista") **no se tocan** en esta parte: no hay consumidor de `ExportCompletedV1` para ninguna clase, así que también prometen algo que no ocurre (pregunta 10).
- `SUPUESTO:` **El cuerpo es el del CSV síncrono, con coma.** Mismo reporte, mismos filtros y el separador por omisión de la API, como el CSV que descarga "Exportar CSV". El separador configurable de RF-REP-012 no tiene control en la web todavía (ni para el síncrono).
- `SUPUESTO:` **Un reporte en UX-113 dice "Sin folio" y su detalle lo llama "Identificador".** El `exportId` es el folio de una exportación para la autoridad (29j), que sí tiene manifiesto firmado, código de verificación y hash del paquete; un reporte no tiene nada de eso (§16), y llamar "folio" a su id haría pensar que se verifica como una de autoridad. El id sigue en el detalle, con su botón de copiar, para soporte.
- `SUPUESTO:` **Las fallas de generación de un reporte se dicen con palabras.** Las cuatro de §16 dependen de lo que cambió entre la solicitud y la generación (el permiso, el alcance, el reporte, el tamaño), y la persona puede hacer algo distinto con cada una. Las demás siguen con el texto genérico y su código.
- `SUPUESTO:` **N-29 cubre las dos clases que se completan hoy**, autoridad y reporte. Solo una exportación completa avisaría: 09 §7.2 no tiene aviso de una fallida, que UX-113 muestra con su código. Una clase sin etiqueta (`Payroll`, `EmployeeCertificate`, `ArcoAccess`, `TenantOffboarding`) no escribe nada; cada una tendrá su etiqueta con su bloque.
- `SUPUESTO:` **`tipo_archivo` es `Personal`**, aunque la clase de un archivo no es un dato personal: "para la autoridad" dice que hay una inspección o un juicio, así que solo va in-app (D26) y la prueba de contrato de TST-075 la deja fuera del correo, que dice "Tu archivo está listo" sin más.
- `SUPUESTO:` **El texto in-app no lleva el folio** del ejemplo de 09 ("J-EXP-0042"): la API no tiene un folio corto (el folio es el `exportId`, 29j), un reporte no tiene folio y las plantillas no tienen condiciones (`PA-021-1`). La pantalla que abre el aviso (la exportación en UX-113) lo muestra.
- `SUPUESTO:` **N-29 entra al catálogo aunque nadie la escriba.** Así su plantilla pasa hoy la prueba de contrato de TST-075 y la de un evento por código, y el consumidor que decida la pregunta 9 solo agrega el escritor. Como el catálogo es el vocabulario de los `CHECK` de `notif.Notification` (21b), entrar al catálogo pide la migración _expand_; sin ella, `MigrationsModelTests` falla por un cambio de modelo pendiente.
- Sin paso E2E nuevo. `web-admin.spec.ts` ya cubre los reportes (paso 16) y el centro de descargas (paso 12), pero el botón solo aparece tras un 422 `ReportTooLarge`, que pide más de 10,000 líneas de reporte; la base del E2E no proyecta hechos diarios (sin `Jornada.Worker`), y el spec habla con la API real sin reemplazar sus respuestas (su único `page.route` bloquea otros orígenes). Las pruebas de Vitest cubren el flujo con la API simulada. Opción para el dueño: un `page.route` acotado que responda 422 solo al CSV síncrono del paso 16 y deje el `POST /exports/reports` real (pregunta 11).

### Preguntas abiertas de la parte

9. **Cómo sabe Notifications quién pidió una exportación (bloquea N-29 y RF-REP-012 CA1; relacionada con `PA-021-3`).** 07 §5.2 pone a Notifications como consumidor de `ExportCompletedV1`, pero el evento solo trae `exportId`, `kind` y `status`; la regla R6 (05 §3.4, `ContractWhitelist.Official`, `RealSolutionTests.R6_…`) solo deja a Notifications leer los `IntegrationEvents` de Reporting, así que no puede leer `rep.ExportJob.RequestedBy`. Es el mismo caso que `PA-021-3` (N-09 y `CorrectionRespondedV1` sin quien propuso), y conviene decidirlos juntos. Opciones:
   1. **Reporting pide el aviso con una `NotificationRequest` por el _outbox_.** Al completar, `CompleteReportExportHandler` (y su par de autoridad) escribe en la misma transacción una solicitud de N-29 para el solicitante, por `Notifications.Contracts.NotificationRequests`, que R6 ya permite de cualquier módulo hacia Notifications. Precedente: `RegisterPublicVerificationV1`, un comando que Reporting escribe en el _outbox_ para Platform. `ExportCompletedV1` no cambia y deja de tener a Notifications como consumidor. Pide el tipo `ExportReadyRequestedV1` (o un genérico) en `Notifications.Contracts`, su handler y su idempotencia. Cambios a docs propuestos: 07 §5.2, la fila de `ExportCompletedV1` con otros consumidores (o ninguno) y una fila nueva `ExportReadyRequestedV1 | Reporting | exportId, kind, requestedByUserId | Notifications`; 05 §3.4 y §10.2, que N-29 llega por `NotificationRequests`.
   2. **El usuario solicitante en `ExportCompletedV1`.** Se agrega `RequestedByUserId` (un identificador, 05 §3.5) al evento, aditivo y con la misma versión o como `ExportCompletedV2`. Notifications consume el evento como dice 07 y resuelve al destinatario con `Organization.Contracts.Recipients` (su membresía activa en el tenant). Es la opción (a) de `PA-021-3` aplicada a este evento. Cambios a docs propuestos: 07 §5.2, la fila `ExportCompletedV1 | Reporting | exportId, kind, status, requestedByUserId | Notifications` (o `V2`); 06 ENT-ExportJob, que el evento lleva `RequestedBy`.
   3. **Un puerto estrecho de Reporting para Notifications (MAJOR).** `Reporting.Contracts` expone una consulta (`IExportRequesters.FindRequesterAsync(exportId)`) y R6 la agrega a `ContractWhitelist.Official` como hoy `Recipients` y `Retention`. Cambia una regla de arquitectura, así que pide ADR o `D##`. Cambios a docs propuestos: 05 §3.4 (la excepción nueva) y 07 §5.2 sin cambio de campos, con una nota de que Notifications resuelve al solicitante por ese puerto.

   `SUPUESTO:` ninguna mientras el dueño decide; la plantilla espera en el catálogo y la web no promete el aviso.
10. **Los textos que ya prometen un aviso de exportación.** La confirmación de la exportación para la autoridad (`page.authority.done.body`, "Te avisaremos cuando esté lista") y el texto genérico de UX-113 en cola (`page.downloads.detail.waiting`) prometen un aviso que hoy no llega para ninguna clase de exportación. ¿Se cambian ahora por "búscala en el centro de descargas" (un cambio de texto en la web, con sus pruebas y el E2E del paso 12), o se dejan hasta que la pregunta 9 conecte N-29? `SUPUESTO:` se dejan; esta parte solo cuida los textos de reportes.
11. **Un paso E2E del segundo plano.** ¿Se agrega al paso 16 con un `page.route` que responda 422 `ReportTooLarge` al CSV síncrono, o se espera a una siembra con más de 10,000 líneas? `SUPUESTO:` ninguno por ahora; Vitest cubre el flujo.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-012 CA1 (50,000 filas en segundo plano con aviso): **sin acreditar** (D54). La web ya lo pide y lo descarga; falta el aviso (pregunta 9) | `BackgroundExport`, `backgroundDraft`, `backgroundFailure` | `Reports.test.tsx` ("Generar en segundo plano", 10 casos), sin el id del CA en el nombre |
| 09 UX-111 ("> 10,000 filas → segundo plano"), 07 `POST /exports/reports`, 07 §1.4 (`Idempotency-Key`) | `BackgroundExport`, `ExportReport` | `Reports.test.tsx`: el cuerpo y la llave; la misma llave tras un 502 y sin red; otra llave tras aceptarse; 401, 422 `ReportOptionNotAvailable`, 403, 404, 409 con y sin `Retry-After`, 429; `reports.test.ts` (`backgroundDraft`, `backgroundFailure`) |
| 09 UX-113, D39, D54 y D63 (un reporte sin folio ni manifiesto; el 404 del alcance) | `DownloadsPage`, `ExportDetailPage`, `isReport`, `isReportFailureCode`, `cancelledText` | `Downloads.test.tsx` (un reporte en segundo plano, 9 casos), `exports.test.ts` |
| 09 §7.2 N-29, D26, TST-075 (plantillas sin `Personal` en correo), D22 | `NotificationCatalog.ExportReady`, `NotificationSubjects.Of` | `NotificationCatalogTests`: la teoría de cada evento (N-29), la de los ids del catálogo, las `Choice` (`tipo_archivo`), `N29_a_ready_file_names_its_kind_only_in_app_and_the_email_is_generic` (2), `N29_a_kind_of_export_without_a_label_writes_nothing` (4) y la prueba de contrato de TST-075 sobre todo el catálogo |
| 06 ENT-Notification (`EventCode`, `SubjectType`, `TitleKey` del catálogo, 21b) | Migración `NotificationExportReady` | `MigrationsModelTests`, `NotificationSchemaTests` |

No se registra nada en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

### Pruebas

- **Web (Vitest)**, sin E2E nuevo (en "Decisiones"):
  - `Reports.test.tsx`, "Generar en segundo plano" (10 casos): el cuerpo y la `Idempotency-Key` con los filtros de un jefe; la misma llave tras un 502 y tras perder la conexión, y otra llave al pedir otra vez lo ya aceptado; el 401 con el regreso a los mismos filtros; 422 `ReportOptionNotAvailable`, 403, 404, 409 con `Retry-After` y 429 con sus segundos (5); el 409 sin `Retry-After` con el enlace al centro de descargas. Ninguno promete aviso. Cambian dos casos de "Exportar CSV": el 422 ofrece el botón y no pide nada solo, y cambiar los filtros quita el bloque.
  - `reports.test.ts`: `backgroundDraft` y `backgroundFailure` (2).
  - `Downloads.test.tsx`, "un reporte en segundo plano" (9 casos): la fila con "Sin folio" junto a una de autoridad con su folio; el detalle sin folio, manifiesto ni código de verificación, con su nota y la descarga; el 404 del enlace por el alcance; en cola sin promesa de aviso y la cancelación sin folio; las cuatro fallas con palabras (4) y otra con su código.
  - `exports.test.ts`: `isReport` e `isReportFailureCode`.
- **Unitarias de .NET**, en `NotificationCatalogTests`: N-29 en la teoría de los canales y el texto de 09, en la lista del catálogo (`The_catalog_has_each_event_of_F1_once_in_the_order_of_09`) y en las `Choice`; las pruebas de TST-075 la recorren con las demás (`checkedTemplates` pasa de 13 a 14); `N29_a_ready_file_names_its_kind_only_in_app_and_the_email_is_generic` (2) y `N29_a_kind_of_export_without_a_label_writes_nothing` (4).
- **De integración:** `NotificationSchemaTests` inserta una notificación de cada evento del catálogo (N-29 con `ExportJob` y `ExportReady.v1` incluida) y `MigrationsModelTests` comprueba que no quedan cambios de modelo pendientes.

### Comandos y evidencia

Sobre `5f80026` (`main` con 21f y 3m-3), como en la §6 del PR [#430](https://github.com/Eduard0corona/ChecadorDigital/pull/430):

```text
dotnet build Jornada.slnx -c Release -warnaserror                          0 Warning(s), 0 Error(s); openapi/v1.json sin cambios
dotnet test --project tests/Jornada.Modules.Notifications.Tests -c Release   337 correctas (con el compositor de correo de 21f)
dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release       545 correctas (con la del tope y la línea Total)
dotnet test --project tests/Jornada.ArchitectureTests -c Release             233 correctas
dotnet test --project tests/Jornada.Api.Tests -c Release                     311 correctas (instantánea de OpenAPI sin cambios)
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class …NotificationSchemaTests --filter-class …MigrationsModelTests --filter-class …EmailDeliveryJobTests   28 correctas (con el job de correo de 21f)
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class …ExportGenerationTests   19 correctas (con la siembra de la caducidad, MINOR de #427)
pnpm --filter @jornada/api-client generate                                   sin diferencias
pnpm --filter @jornada/web typecheck · lint                                  sin errores
pnpm --filter @jornada/web test                                              70 archivos, 1,389 correctas
pnpm --filter @jornada/i18n test · typecheck · lint                          12 correctas, sin errores
prettier --check (archivos tocados)                                          sin cambios
python3 tools/check_conventional_commits.py · check_rf_tests.py · check_sec_tests.py · check_expand_contract.py · check_banned_packages.py   pasan
```

### Cambios a docs propuestos (PR de documentación aparte)

- 07 §5.2, `ExportCompletedV1`: según la opción que se elija en la pregunta 9 (arriba, en cada opción).
- 06 ENT-Notification: `EventCode` admite `ExportReady` (N-29) y `SubjectType` admite `ExportJob`.
- 09 §7.2 N-29: el texto sin folio ("Ya puedes descargar tu reporte. El enlace de descarga caduca en 24 h; …"), con la clase del archivo solo in-app.
- 09 UX-111: "Generaremos el archivo en segundo plano" con la confirmación explícita de la persona tras el 422, y "te avisaremos" solo cuando N-29 esté conectada.
- 09 UX-113: los reportes sin folio, manifiesto ni código de verificación ("Sin folio"; el id como "Identificador"), y el texto del 404 del enlace cuando el alcance ya no cubre el archivo.

### Rollback

Revertir el _squash_ del PR. La migración `NotificationExportReady` es _expand_ (solo ensancha cuatro `CHECK`) y se queda: el código anterior no escribe `ExportReady`, y una corrección hacia adelante la estrecha si hiciera falta, cuando no haya filas con esos valores (hoy no puede haberlas: nada escribe N-29). Al revertir, la web vuelve al 422 que pide acotar el reporte, y UX-113 muestra el `exportId` de un reporte como folio. Las exportaciones de reportes ya pedidas siguen su curso.

## 18. Correcciones de la revisión de 32i-2 (parte 32i-3)

Los dos MINOR de la revisión de [#430](https://github.com/Eduard0corona/ChecadorDigital/pull/430), sin cambios de API, datos ni textos:

- **4917502109, la misma exportación con otra llave.** Con `POST /exports/reports` sin respuesta, "Exportar CSV" seguía habilitado: su clic quitaba el bloque de "Generar en segundo plano", la respuesta que llegaba después olvidaba la llave (`onSuccess`) y el nuevo 422 ofrecía pedir el mismo reporte con otra llave, es decir, dos exportaciones en cola (07 §1.4). Ahora `BackgroundExport` avisa a `ExportReport` mientras su petición espera (`onPending`, en `onMutate` y `onSettled`) y "Exportar CSV" queda deshabilitado hasta la respuesta. No se sube `accepted` a `ExportReport`: las pruebas de 32i-2 fijan que, ya aceptada una petición, un nuevo "Exportar CSV" con su 422 ofrezca otra exportación con otra llave.
- **4917494636, cifras de la §17.** "Comandos y evidencia" de la §17 lleva las cifras de la §6 del PR sobre `5f80026`.

### Pruebas

- **Web (Vitest)**, en `Reports.test.tsx`, "Generar en segundo plano": `keeps "Exportar CSV" disabled while the request in the background has no answer, …` retiene la respuesta del `POST`, comprueba que "Exportar CSV" está deshabilitado y que su clic no pide el CSV, y al responder muestra "Pedimos tu reporte" con "Exportar CSV" habilitado y una sola petición en segundo plano. Sin la corrección falla en `toBeDisabled()`.

### Comandos y evidencia

```text
pnpm --filter @jornada/web typecheck · lint                                  sin errores
pnpm --filter @jornada/web test                                              70 archivos, 1,390 correctas (sobre `main` con 32i-2)
prettier --check (archivos tocados)                                          sin cambios
python3 tools/check_conventional_commits.py · check_rf_tests.py · check_sec_tests.py · check_expand_contract.py · check_banned_packages.py   pasan
```

### Rollback

Revertir el _squash_ del PR: "Exportar CSV" vuelve a quedar habilitado mientras la petición en segundo plano espera. Sin migraciones ni datos.

## 19. XLSX de los reportes en segundo plano (parte 32j-1)

`POST /api/v1/exports/reports` con `format=xlsx` genera en la cola `exports` un XLSX del reporte: una hoja con los mismos encabezados, líneas, columnas y línea `Total` que el CSV del mismo reporte (TST-091), con cada celda de su tipo. La solicitud, el alcance revalidado al generar y al descargar (D54, D63), la bitácora, el tope de líneas y la vida del archivo son los de 32i-1 (§16), sin cambios. El PDF sigue en 422 `ReportOptionNotAvailable` (29h-2, D62). La exportación síncrona `GET /reports/{reportCode}/export` también sigue en 422 para `xlsx` y `pdf`, porque 07 lo pide así (su fila y la tabla de errores, "`format=xlsx|pdf` en la exportación síncrona"). Responde la PREGUNTA ABIERTA 4 de 29h-1 (nota de BLK-F1-029, §25): el XLSX de los reportes va en BLK-F1-032 (S22). No toca la web, el esquema ni `docs/normative/`.

| Qué | Dónde | Cómo |
|---|---|---|
| La tabla con tipo | `Reports/ReportCsv.cs` (`Sheet`, `ReportSheet`), `Domain/Exports/TableCellKind.cs` | `Sheet` arma una sola vez los encabezados, el tipo de cada columna (`Text`, `PersonText`, `Number`, `Date`) y las líneas con valores con tipo (un `int` o un `decimal`, una `LocalDate`, un texto o `null`), una a la vez. `Table`, la del CSV, es el texto de esa misma tabla, así que los dos archivos tienen las mismas líneas y columnas por construcción. Las métricas, la diferencia de horas, las banderas, los trabajadores y los días-trabajador son números; `Desde`, `Hasta`, `Fecha` y `Corte del convenio`, fechas; el nombre del grupo o del trabajador, texto que escribe una persona; los ids, los estados, las abreviaturas y `Sí`/`No`, texto |
| El escritor | `Domain/Exports/XlsxExportWriter.cs` (`WriteAsync` de una tabla, `TableCell`, `NumberFormat`) | El escritor de 29h-1 (MiniExcel, en _streaming_, un encabezado congelado con autofiltro) recibe ahora también una tabla que no es de una plantilla: el nombre de la hoja, los encabezados, el tipo de cada columna y las filas. Un número va como número en formato General, con los dígitos que escribe el CSV (el `decimal` tal cual: `0.6666666666666666666666666667`, `-0.5`). Una fecha va como fecha con formato `yyyy-mm-dd`; antes del 1 de marzo de 1900, como su texto ISO, la regla de 29h-1. El texto de una persona lleva el apóstrofo ante una fórmula (`FormulaGuard`, el del CSV), y `null` es una celda vacía. Un valor de otro tipo que su columna, o una fila con otro número de celdas, lanza. El tope por hoja (1,048,575 filas) es el de siempre, y la plantilla de autoridad pasa por el mismo camino |
| El formato | `Reports/ExportReport.cs` (`ReportFileFormat`, `ReportExports.TryParseFormat`, `Name`, `ContentType`, `FileName`) | `csv` (o nada), `xlsx` y `pdf` son de 07; cualquier otro es 400. `ContentType` da `text/csv; charset=utf-8` o `application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`, y `FileName` pone la extensión del formato |
| La solicitud | `Exports/RequestReportExport.cs` | El handler responde 422 `ReportOptionNotAvailable` solo a `pdf`, antes de leer nada; `xlsx` sigue el camino de `csv`. `ReportExportRequest.Format` lee el formato de `FiltersJson`, y la bitácora (`ExportRequested`) lo escribe: `"format": "xlsx"`. El nombre del archivo es `rep-010_2026-11-02_2026-11-06.xlsx`, en minúsculas (S26) |
| La generación | `Exports/ReportExportGenerator.cs` (`ProduceAsync`, `WriteAsync`) | Lee el formato con los demás filtros; uno ilegible es `ExportFiltersUnreadable`, y un `pdf` de otra versión, `ExportFormatNotSupported`, como el PDF de una plantilla. `WriteAsync` escribe el CSV con su BOM y su separador, o el XLSX con una hoja que se llama como el código del reporte (`REP-010`; `REP-004` la matriz). El archivo va al Blob con su tipo y su SHA-256 (`ExportFileStream`). Si el escritor pasara el tope de la hoja, la falla es `ExportReportTooLarge`, la de `FitsASheet` antes de escribir |
| La exportación síncrona | `ExportReportHandler` | Sin cambio de comportamiento: `xlsx` y `pdf` dan 422 (07). El mensaje dice ahora que el XLSX se pide en segundo plano |
| Cliente | `ExportEndpoints.cs`, `ReportEndpoints.cs`, `openapi/v1.json`, `packages/api-client` | Solo cambian las descripciones: `format` es `csv` o `xlsx` en segundo plano, y la síncrona remite a `POST /exports/reports`. `format` ya era un texto en `ReportExportDraft`, así que los esquemas no cambian. El cliente se regeneró con Orval |

### Contraste con 07 y 04

- **07 `POST /exports/reports`** ("Reporte en CSV (UTF-8 con BOM), XLSX o PDF. Asíncrono…; el alcance se revalida al generar y al descargar"): CSV y XLSX, con el alcance de 32i-1. El PDF da 422 hasta 29h-2 (D62).
- **07 `GET /reports/{reportCode}/export`** ("`format=xlsx|pdf` → `422 ReportOptionNotAvailable`") y la tabla de errores (`ReportOptionNotAvailable`, "`format=xlsx|pdf` en la exportación síncrona"): se cumplen sin cambios.
- **04 §4.0, formatos** ("XLSX con tipos reales (minutos como número, fechas como fecha)"): sí. Los minutos en disputa de REP-019, las horas con decimales y los conteos son números; las fechas son fechas.
- **04 §4.0, encabezado obligatorio** ("en pantalla, PDF y primera hoja de XLSX: empresa, filtros, periodo, modo, hora de datos, `MetricDefinitionVersion`, usuario y fecha de emisión; leyenda de provisionales (`n_prov`) y disputas (`n_disp`)"): **no** en 32j-1. La hoja trae los datos, como el CSV (pregunta 12).
- **04 REP-004** ("XLSX, PDF horizontal imprimible, CSV (formato largo trabajador–fecha–estado)"): el XLSX de la matriz va en el formato largo del CSV, no en la cuadrícula de la pantalla (pregunta 13).
- **04 §4.0** ("Hasta 10,000 filas → síncrono (≤ 10 s); más → asíncrono") frente a 07, que da 422 a la síncrona en XLSX: se sigue a 07 (pregunta 14).
- **TST-091** ("sus exportaciones CSV/XLSX/PDF muestran los mismos totales"): el XLSX queda probado en U e I (§15, la tabla de cláusulas); el PDF, pendiente.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` (S22) **El XLSX de los reportes es de BLK-F1-032** (la PREGUNTA ABIERTA 4 de 29h-1). La biblioteca y la regla de tipos son de 29h-1, pero la tabla, la solicitud y el generador de reportes son de este bloque. RF-REP-012 no se acredita por esto: su CA1 espera el aviso N-29 (pregunta 9).
- `SUPUESTO:` (S23) **El XLSX dice lo que dice el CSV, con su tipo** (como en 29h-1). Una tasa va de 0 a 1, sin formato de porcentaje, y las horas van con decimales, sin `[h]:mm`, porque el CSV y la pantalla las dan así y TST-091 pide los mismos totales. El valor del XML es el texto del CSV, así que un tercero compara los dos archivos sin redondeos.
- `SUPUESTO:` (S24) **`Sí` y `No` son texto, no booleanos.** Un booleano se vería `VERDADERO` o `FALSO` en un Excel en español, y el CSV dice `Sí` y `No`. Los ids, los estados y las abreviaturas de la leyenda también son texto, sin el apóstrofo, como en el CSV. Solo el nombre que escribe una persona lo lleva.
- `SUPUESTO:` (S25) **Una sola hoja, con el nombre del código del reporte**, sin hoja de encabezado ni las líneas de 04 §4.0 (pregunta 12). El encabezado queda congelado y con autofiltro, como en las plantillas.
- `SUPUESTO:` (S26) **El archivo se llama `rep-010_desde_hasta.xlsx`, en minúsculas** (la pregunta 8 de 32i-1: `CK_ExportFile_FileName` solo admite `[a-z0-9._-]`), como el CSV en segundo plano. El CSV síncrono sigue en `REP-###_…`, porque no se guarda.
- `SUPUESTO:` (S27) **`separator` se acepta y se guarda con un XLSX, pero no se usa.** Es del CSV. La bitácora lo escribe como antes (`comma` por defecto), para que la forma de la entrada no dependa del formato.
- `SUPUESTO:` (S28) **El tope de líneas es el mismo para los dos formatos** (1,048,575 después del encabezado, `FitsASheet`). Una hoja de Excel lo impone para el XLSX, y RF-REP-012 CA2 abre el CSV en Excel.
- `SUPUESTO:` (S29) **Un decimal de más de 15 cifras significativas va como número, no como texto**, a diferencia de las plantillas de 29h-1 (nota de BLK-F1-029, §25), que escriben como el texto del CSV "lo que una hoja de cálculo cambiaría". En un reporte casi toda tasa tiene 28 cifras (`MetricValue.Rate` divide en `decimal`: 1,792 / 1,870), así que esa regla dejaría como texto las tasas que 04 §4.0 pide con su tipo. El XML guarda todas las cifras, como el CSV, y una hoja de cálculo muestra 15, lo mismo que al abrir el CSV (pregunta 15).

### Preguntas abiertas de la parte

12. **El encabezado de 04 §4.0 en el XLSX.** 04 pide empresa, filtros, periodo, modo, hora de datos, `MetricDefinitionVersion`, usuario y fecha de emisión, con la leyenda de `n_prov` y `n_disp`, en la "primera hoja". Hay tres dudas:
    - ¿Va encima de la tabla en la misma hoja, lo que mueve el encabezado de las columnas y su autofiltro, o en una primera hoja propia antes de la de datos?
    - ¿"Usuario" es el nombre de quien lo emite (un dato personal más en un archivo que se comparte) o su id?
    - ¿El CSV lo lleva también?

    `SUPUESTO:` 32j-1 no lo escribe; va en 32j-2 con la respuesta.
13. **La forma del XLSX de la matriz (REP-004).** ¿Va en el formato largo del CSV (una línea por trabajador y fecha), que es lo que permite comparar los dos archivos celda por celda, o en la cuadrícula de la pantalla (un trabajador por fila y una fecha por columna)? `SUPUESTO:` el formato largo.
14. **El XLSX síncrono.** 04 §4.0 dice "hasta 10,000 filas → síncrono" para todos los formatos, y 07 da 422 a `format=xlsx` en la síncrona. ¿Se abre el XLSX en `GET /reports/{reportCode}/export`? `SUPUESTO:` no, se sigue a 07. Abrirlo sería un cambio a 07 y un `case` en `ExportReportHandler`.
15. **Las cifras de más de 15 dígitos en el XLSX.** ¿Una tasa va como número con todas sus cifras en el XML (una hoja de cálculo la lee con 15, como al abrir el CSV), como el texto del CSV (la regla de 29h-1 para lo que una hoja cambiaría), o la API la redondea a un número fijo de decimales para la pantalla, el CSV y el XLSX? `SUPUESTO:` como número (S29).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-REP-012 y 04 §4.0 (XLSX con tipos reales): **sin acreditar** | `ReportCsv.Sheet`, `XlsxExportWriter.WriteAsync` (tabla), `TableCell` | `ReportExportTests.The_xlsx_of_a_summary_has_the_cells_of_its_csv_…`, `…_of_hours_and_of_record_quality_…`, `…_of_the_matrix_…`, `A_value_goes_in_a_cell_of_its_kind_…` |
| TST-091 (los mismos totales en CSV y XLSX) | `ReportCsv.Table` desde `Sheet`, `ReportExportGenerator.WriteAsync` | Las tres anteriores (cada línea del XLSX igual a la del CSV); `StructureEndpointsReportExportsInXlsxTests.A_report_exported_in_the_background_as_xlsx_has_the_cells_of_its_csv_…` (contra el CSV síncrono y la pantalla) |
| 07 `POST /exports/reports` (CSV, XLSX o PDF; D54, D63) | `RequestReportExportHandler`, `ReportExportGenerator.ProduceAsync`, `ReportExports.ContentType` | `RequestReportExportTests` (el nombre, el tipo, la bitácora, el PDF en 422), la prueba de integración (el archivo, su tipo, su SHA-256, sus trabajadores y la bitácora) |
| 07 `GET /reports/{reportCode}/export` y la tabla de errores (síncrona: `xlsx|pdf` → 422) | `ExportReportHandler` | `ReportExportTests.The_export_on_screen_is_in_CSV_only_XLSX_and_PDF_are_422`, `StructureEndpointsTests.ReportExport.cs` (XLSX 422, sin cambios) |
| 08 (protección de fórmulas) | `FormulaGuard` en `TableCell` (`PersonText`) | El nombre `=HYPERLINK(…)` en la unitaria y el centro `=1+1` en la de integración salen como texto con su apóstrofo, sin fórmulas en la hoja |
| D62 (el XLSX no espera a QuestPDF; el PDF sí) | `RequestReportExportHandler`, `ReportExportGenerator` | `RequestReportExportTests.A_report_in_PDF_is_422_…`, `ReportExportTests.The_file_of_a_report_in_csv_and_in_xlsx_…` |

No se registra nada en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`, y ningún nombre de prueba nueva lleva el id de un CA.

### Pruebas

- **Unitarias**, en `tests/Jornada.Modules.Reporting.Tests`:
  - `Reports/ReportExportTests.Xlsx.cs` (6 nuevas; la clase pasa a `partial` para usar sus mismos reportes). Leen el XLSX desde su XML con `Xlsx.Read`, como lo lee un tercero:
    - un resumen: una hoja `REP-005`, el encabezado como texto y cada línea igual a la del CSV, guarda incluida; `Desde` y `Hasta` como fecha `yyyy-mm-dd`, las cifras como número General (la tasa con sus 28 decimales), una métrica sin valor vacía (nunca 0), el nombre `=HYPERLINK("x")` como texto con su apóstrofo y ninguna fórmula;
    - REP-010 y REP-019: la diferencia `-0.5` es número, las horas esperadas sin fuente quedan vacías y el corte del convenio es fecha;
    - la matriz: `REP-004`, la fecha como fecha y el estado, la abreviatura y las banderas como el texto del CSV, sin `Total`;
    - `TableCell`: la fecha, la fecha anterior a marzo de 1900 como texto, el número, la guarda solo en `PersonText` (un `-` fijo no la lleva) y los tipos que no caben (un texto en un número, un `double`);
    - el escritor rechaza una tabla con tipos o filas que no cuadran con sus encabezados, y una hoja que pasa su tope, con el mensaje de 29h-1;
    - `ReportExportGenerator.WriteAsync` da las mismas líneas en CSV (con BOM) y en XLSX (un ZIP) y no escribe un PDF.
  - `Reports/ReportExportTests.cs`: la teoría de formatos (`csv` por defecto, `xlsx`, `pdf`; `CSV` y `json` no) y la síncrona, que sigue en 422 para `xlsx` y `pdf` (renombrada `The_export_on_screen_is_in_CSV_only_XLSX_and_PDF_are_422`).
  - `Exports/RequestReportExportTests.cs`: la bitácora con `"format": "xlsx"`; el nombre `rep-005_….xlsx`, el formato leído de la solicitud y los dos tipos de contenido; el validador admite `xlsx` y `pdf` (el 422 es del handler); un PDF da 422 antes de leer nada (1 nueva).
- **De integración** (SQL Server y Azurite), `StructureEndpointsTests.ReportExportsInXlsx.cs`: Ana trabaja 450 de sus 480 minutos cada día y Bruno, en el centro `=1+1`, no marca. Se piden en segundo plano REP-010 por centro y REP-004 en XLSX, y se comprueba:
  - `Completed` con 2 líneas, el archivo `rep-010_2026-11-02_2026-11-06.xlsx` con sus dos trabajadores en `rep.ExportEmployee`, y la descarga con su nombre, su tipo de XLSX y el SHA-256 de su fila;
  - la hoja `REP-010`: cada línea igual a la del CSV síncrono del mismo reporte, sin fórmulas, y el centro `=1+1` como el texto `'=1+1`;
  - la línea `Total`: el rango como fechas, y las horas trabajadas, la diferencia y los trabajadores como números iguales a los de la pantalla;
  - la matriz `rep-004_….xlsx`: 11 líneas iguales a las del CSV síncrono, cada fecha como fecha y cada estado y bandera como texto;
  - `ExportRequested` con `"format": "xlsx"`.

  En `StructureEndpointsTests.ReportExportsInBackground.cs` se quita la línea que esperaba 422 para `xlsx` en segundo plano; `pdf` y `asClosed` siguen en 422.

### Mutaciones manuales

La nota no tenía una tabla numerada de mutaciones; esta empieza en 1. Cada mutación se aplicó sola, se corrieron las pruebas y se revirtió.

| # | Mutación | Resultado |
|---|---|---|
| 1 | `TableCell` escribe toda fecha como texto ISO | Fallan 4 (las tres de XLSX y la de `TableCell`) |
| 2 | Sin la guarda en `PersonText` | Fallan 2 (el resumen y `TableCell`) |
| 3 | Un número se escribe como texto | Fallan 3 |
| 4 | Sin el formato `yyyy-mm-dd` en las fechas (`NumberFormat` da `null`) | Fallan 3 (las fechas pierden su formato) |
| 5 | La solicitud no rechaza `pdf` | Falla `A_report_in_PDF_is_422_…` |
| 6 | La síncrona acepta `xlsx` | Falla `The_export_on_screen_is_in_CSV_only_…(xlsx)` |
| 7 | El tipo de contenido del XLSX es el del CSV | Falla la del nombre y el tipo; en integración, la descarga (`ContentType`) |
| 8 | La extensión de `xlsx` es `csv` | Fallan 2 (el nombre y la bitácora) |
| 9 | La hoja se llama `Hoja1` | Fallan 3 |
| 10 | La fecha de la matriz en una columna de texto | Falla la de la matriz (`TableCell` lanza) |
| 11 | El generador escribe CSV cuando se pide XLSX | Fallan 4 |
| 12 | La bitácora escribe siempre `"format": "csv"` | Falla la de la bitácora |
| 13 | El escritor no revisa el número de celdas de una fila | Falla la de la tabla que no cuadra |
| 14 | La guarda también en `Text` | Sobrevivió al principio, porque ningún texto fijo empieza como fórmula. Se agregó a `A_value_goes_in_a_cell_of_its_kind_…` que un `-` fijo no la lleva, y ahora falla |
| 15 | El generador nombra el archivo sin su formato (`.csv`) | Falla la de integración (`file.FileName`); ninguna unitaria corre `ProduceAsync` |

### Comandos y evidencia

```text
dotnet restore Jornada.slnx --locked-mode                                                     sin cambios
dotnet build Jornada.slnx -c Release --no-restore -warnaserror                               0 Warning(s), 0 Error(s)
dotnet test --project tests/Jornada.Modules.Reporting.Tests -c Release                       606 correctas
dotnet test --project tests/Jornada.ArchitectureTests -c Release                             241 correctas
dotnet test --project tests/Jornada.Api.Tests -c Release                                     313 correctas (instantánea de OpenAPI)
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class "*.StructureEndpointsTests"          163 correctas
dotnet test --project tests/Jornada.IntegrationTests -c Release --filter-class "*.ExportGenerationTests"
    --filter-class "*.EvidencePackageTests" --filter-class "*.Tst050Tests"                    53 correctas
dotnet format whitespace Jornada.slnx --verify-no-changes --include <los .cs tocados>          sin cambios
pnpm install --frozen-lockfile && pnpm --filter @jornada/api-client generate                  solo descripciones
pnpm --filter @jornada/api-client typecheck                                                   sin errores
npx --no-install prettier --check <la nota y el cliente generado>                             sin cambios
python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "…"     pasa
python3 tools/check_rf_tests.py · check_sec_tests.py · check_banned_packages.py               pasan
python3 tools/check_expand_contract.py --base origin/main --head HEAD                         pasa
```

### Cambios a docs propuestos (PR de documentación aparte)

- 07 API-Exports, `POST /exports/reports` (con lo que ya propone §16 para su cuerpo): `format` es `csv` (por defecto) o `xlsx`, y `pdf` da 422 `ReportOptionNotAvailable` hasta 29h-2 (D62). `separator` es solo del CSV. El XLSX es una hoja con el código del reporte, las mismas líneas que el CSV y celdas con tipo.
- 07 `GET /reports/{reportCode}/export`: sin cambio, salvo que el dueño abra el XLSX síncrono (pregunta 14).
- 04 §4.0: dónde va el encabezado obligatorio en el XLSX y qué es "usuario" (pregunta 12); en REP-004, si el XLSX va en formato largo o en cuadrícula (pregunta 13).
- 04 §3 o §4.0: con cuántas cifras van las tasas en los archivos (pregunta 15).
- 06 ENT-ExportFile: `ContentType` del XLSX (`application/vnd.openxmlformats-officedocument.spreadsheetml.sheet`) y el nombre `rep-###_desde_hasta.xlsx` en minúsculas (con la pregunta 8 de 32i-1).
- 10 BLK-F1-032 y BLK-F1-029: el XLSX de los reportes es de 032 (32j-1, S22); 29h queda con el PDF (29h-2).
- 11 TST-091: el XLSX con evidencia U e I; el PDF pendiente.

### Lo que sigue: 32j-2

- En la web, "Generar en segundo plano" ofrece CSV o XLSX (hoy no manda `format`, y la API entiende `csv`), y UX-113 muestra el `.xlsx` con su nombre y su tamaño, como cualquier archivo. Hecho en 32j-2 (§20).
- El encabezado de 04 §4.0 en el XLSX, según la respuesta a la pregunta 12.

### Tamaño

Tamaño, contra `main` (`0036cc60`; la rama salió de `1b0bfa05` y se rebasó sin conflictos, porque #492 solo tocó la web): 882 líneas agregadas sin generados (442 de código, 280 de pruebas y 160 de esta nota) y 177 borradas. Los generados (`openapi/v1.json` y el cliente de `packages/api-client`) agregan 15 y borran 15: solo descripciones.

### Rollback

Revertir el _squash_ del PR. Sin migraciones ni datos nuevos. Al revertir:

- `POST /exports/reports` vuelve a dar 422 a `xlsx`;
- un XLSX que esté en cola o en curso se genera como CSV (`rep-###_….csv`), porque el código anterior no lee el formato al generar;
- los XLSX ya completos se siguen descargando hasta su expiración (7 días), con su tipo guardado en `ExportFile`;
- el cliente regenerado vuelve a las descripciones anteriores.

## 20. El formato de un reporte en segundo plano, en la web (parte 32j-2)

Cuando "Exportar CSV" responde 422 `ReportTooLarge`, el bloque "Generar en segundo plano" de 32i-2 (§17) deja elegir el formato del archivo: CSV, como antes, o XLSX (Excel). Manda el `format` elegido en el cuerpo de `POST /exports/reports`, que 32j-1 (§19) ya genera. El PDF no se ofrece, porque la API lo responde con 422 hasta 29h-2 (D62). UX-113 no cambia: muestra el nombre y el tamaño que da la API (`rep-010_….xlsx`), como cualquier archivo. Sin cambios en la API, el cliente, el esquema ni `docs/normative/`. Sale de la rama de 32j-1 (#494).

| Qué | Dónde | Cómo |
|---|---|---|
| Los formatos | `pages/reports/reports.ts` (`BACKGROUND_FORMATS`, `BackgroundFormat`, `backgroundDraft`) | `csv` y `xlsx`, en ese orden. `backgroundDraft` recibe el formato (`csv` si no se dice) y lo escribe en el cuerpo, con el mismo separador (`comma`), que el XLSX guarda pero no usa (S27) |
| La elección | `pages/reports/BackgroundExport.tsx` | Un `fieldset` con la leyenda "Formato del archivo" y dos radios, "CSV" (marcado) y "XLSX (Excel)", antes del botón. Se deshabilita mientras la solicitud espera su respuesta, como "Exportar CSV" (revisión de #430) |
| Las llaves | `pages/reports/BackgroundExport.tsx` (`keyOf`) | Otro formato es otro cuerpo, y por eso otra llave: otro archivo. La llave del bloque de exportación (`keyFor`) solo recuerda el último cuerpo. Por eso el bloque guarda la llave de cada cuerpo que pidió: si se vuelve a un formato cuya respuesta se perdió (CSV, un 502, XLSX, CSV otra vez), sale con su primera llave y no se pide dos veces (07 §1.4). Al aceptarse una, solo se olvida la llave de ese cuerpo: otro formato cuya respuesta se perdió pudo encolarse, y pedido otra vez sale con su primera llave (revisión de #495) |
| Textos | `packages/i18n/src/es-MX.ts` (`page.reports.export.background.format`) | `legend`, `csv` y `xlsx` |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` (S30) **El XLSX se elige solo en "Generar en segundo plano"**, como dice el plan de §19, porque la exportación síncrona es solo CSV (07, pregunta 14). Un reporte de hasta 10,000 filas no tiene XLSX en la web (pregunta 16).
- `SUPUESTO:` (S31) **CSV queda marcado.** Es lo que la página pedía antes de esta parte, y lo que pide "Exportar CSV".
- `SUPUESTO:` (S32) **El formato no cambia mientras la solicitud espera.** Si cambiara, el clic siguiente pediría otro archivo con otra llave antes de saber si el primero llegó.
- `SUPUESTO:` (S33) **La llave de cada cuerpo vive en el bloque de exportación** (`ExportReport`), junto a `keyFor`, y se reconstruye con la elección. Si el bloque del segundo plano se rehace ("Exportar CSV" y otro 422), cada formato cuya respuesta se perdió vuelve con su primera llave. `useIdempotencyKey` no cambia, así que los demás formularios de la web no se tocan (revisión de #495; prueba `keeps the first key of a format whose answer was lost when the block is rebuilt…`).
- `SUPUESTO:` (S34) **La confirmación no repite el formato.** "Pedimos tu reporte" y el centro de descargas muestran el archivo con su nombre, que lleva la extensión.

### Preguntas abiertas de la parte

16. **El XLSX de un reporte pequeño.** 09 §6.6 y UX-111 ofrecen "Exportar → XLSX, CSV o PDF" desde cualquier reporte. 07 da 422 al XLSX síncrono, así que un reporte de hasta 10,000 filas no tiene XLSX en la web. ¿Se ofrece "Exportar XLSX" que siempre vaya a segundo plano (usa la cuota de 20 exportaciones por hora y pide reautenticación), o se espera a que se abra el XLSX síncrono (pregunta 14)? `SUPUESTO:` ninguna de las dos en 32j-2 **[docs]**.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 09 §6.6, UX-111 ("Exportar" → XLSX con tipos de dato reales), 07 `POST /exports/reports` ("CSV…, XLSX o PDF") | `BackgroundExport`, `BACKGROUND_FORMATS`, `backgroundDraft` | `Reports.test.tsx`: "offers CSV, as before, or XLSX, and asks for the same report in XLSX when it is chosen (32j-2)"; `reports.test.ts`: el cuerpo con `format: 'xlsx'` |
| 07 §1.4 (`Idempotency-Key`: el mismo cuerpo, la misma llave) | `keyOf` | "asks for another format with its own key, and for a format whose answer was lost again with its first key, so it is never queued twice (32j-2)" |
| Revisión de #430 (nada se pide dos veces mientras espera) | El `fieldset` deshabilitado | "keeps "Exportar CSV" disabled while…" (ahora también el radio de XLSX) |

No se acredita nada: RF-REP-012 sigue esperando N-29 (pregunta 9), y la parte no tiene prueba con id de CA.

### Pruebas

- `apps/web/src/pages/reports/Reports.test.tsx`, cuatro pruebas nuevas en "Generar en segundo plano":
  - los radios son `csv` y `xlsx`, en ese orden, sin PDF, y CSV está marcado; con XLSX, el cuerpo es el de la prueba de 32i-2 con `format: 'xlsx'`;
  - CSV con 502, XLSX con 502 y CSV otra vez: los formatos son `csv`, `xlsx`, `csv`; la llave de XLSX es otra, y la del tercer intento es la del primero.
  - lo mismo, pero el tercer intento sale de otro "Exportar CSV" y su 422, que rehacen el bloque: la llave del tercer intento sigue siendo la del primero (revisión de #495).
  - CSV con 502, XLSX con 202 y, tras otro "Exportar CSV" y su 422, CSV otra vez: sale con la llave del primer CSV, porque al aceptarse XLSX solo se olvidó la suya (revisión de #495).
- En la de "keeps "Exportar CSV" disabled…", el radio de XLSX también está deshabilitado mientras espera.
- `apps/web/src/pages/reports/reports.test.ts`: `backgroundDraft(…, 'xlsx')` es el cuerpo de CSV con `format: 'xlsx'`.
- `src/pages/reports/`: 79 de 79.

### Mutaciones manuales

Siguen la numeración de §19.

| # | Mutación | Resultado |
|---|---|---|
| 16 | `backgroundDraft` escribe siempre `format: 'csv'` | Fallan 3 (la unitaria y las dos nuevas) |
| 17 | Sin la llave de cada cuerpo (`keyOf` usa solo `keyFor`) | Falla la de las llaves: el tercer intento sale con otra |
| 18 | El `fieldset` no se deshabilita mientras espera | Falla la de "Exportar CSV" deshabilitado |
| 19 | `BACKGROUND_FORMATS` ofrece también `pdf` | Falla la de los radios |

### Comandos y evidencia

- `npx vitest run src/pages/reports/` en `apps/web`: 79 de 79.
- `npx tsc --noEmit -p .` y `npx eslint src/pages/reports/` en `apps/web`: sin errores.
- `npx prettier --check` sobre los archivos tocados: sin cambios.
- `check_conventional_commits.py`, `check_rf_tests.py`, `check_sec_tests.py` y `check_banned_packages.py`: OK.

### Cambios a docs propuestos (PR de documentación aparte)

- **09 UX-111:** "Exportar (XLSX, CSV, PDF)" dice qué formato es síncrono y cuál va siempre en segundo plano, según la respuesta a las preguntas 14 y 16.

### Tamaño

Contra `main` después de 32j-1 (`66bed52d`): 229 líneas agregadas (63 de código, 90 de pruebas y 76 de esta nota) y 11 borradas (7 de código y 4 de esta nota).

### Rollback

Revertir el _squash_ del PR. Sin migraciones ni datos. Al revertir, "Generar en segundo plano" vuelve a pedir solo CSV, y los XLSX ya pedidos se siguen generando y descargando.

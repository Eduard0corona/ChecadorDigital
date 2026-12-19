# BLK-F1-028 — Resumen semanal y conformidad (Attendance)

> **Estado (18-dic-2026):** en curso. En este PR: esta nota con el plan de partes y la parte **28a** (el núcleo puro del resumen semanal, §1). Nada de esquema, endpoints, jobs ni EF todavía.
>
> **Qué es** (10 BLK-F1-028): el refuerzo semanal del "registro acordado", activo por defecto (D21). `IssueTimesheetsJob` genera el resumen de cada trabajador dentro de las **24 h** posteriores al cierre de su semana laboral (D37); el trabajador tiene **5 días naturales** desde la entrega para decir "Estoy de acuerdo" u "Objetar", y al vencer sin respuesta queda `NoResponse`, **nunca** aceptado (D14); el resumen lleva el hash canónico de su contenido ligado a la cabeza de la cadena; una objeción abre **un solo caso para RH** con los días objetados, que se resuelve con correcciones (D29); un cambio posterior emite una versión nueva y la respuesta anterior queda como evidencia; la respuesta entra a la cadena como `TimesheetAcknowledged`; no se genera para exentos ni para semanas sin relación laboral. Implementa RF-COR-009, RF-REP-010 (parcial: el porcentaje de resúmenes confirmados, objetados y sin respuesta, D54 DD-4), NRM-016, RN-169, RN-188, D21, D29, D37, UX-024, `ENT-Timesheet`, `ENT-TimesheetAcknowledgement`, `ENT-TimesheetObjectionCase` y API-Timesheets completa, con `GET /timesheets` (D63). Terminado cuando: TST-070, TST-084, RF-COR-009 CA1 y CA2 (adaptado a D29) y TST-091 en la parte de MET-046. Depende de BLK-F1-019 (completo) y BLK-F1-021 (su núcleo web ya está en `main`).
>
> **Ya existen y este bloque los usa:** las tres claves de la empresa en el catálogo de políticas de Organization (`P.Correction.weekly_summary_enabled` = true, `summary_delay_hours` = 24 acotada de 0 a 24 y `summary_response_days` = 5 con mínimo 5, 03 §12.3, D37), que el contrato `CorrectionPolicies` excluye a propósito ("de su propio bloque"); los permisos `Timesheet.View`, `Timesheet.RespondOwn` y `Timesheet.Manage` en la matriz; el tipo de entrada `TimesheetAcknowledged` en el contrato del ledger y en el `CHECK` de `integ.LedgerEntry`; `IIntegrityLedger.GetChainHeadsAsync`; el origen `Objection` y la columna `ObjectionCaseId` de `time.PunchCorrection` con su `CHECK` (BLK-F1-019); `IRegistrationRules.GetSubjectionAsync` de Platform (RN-240 a RN-243); y la línea del inventario de datos personales `Future(TimeRecord, "BLK-F1-028", "att.Timesheet", "att.TimesheetAcknowledgement", "att.TimesheetObjectionCase")` (BLK-F1-033 33c-2b), que este bloque cierra creando los almacenes con sus handlers.
>
> **Plan de partes.** Cada parte en su PR, fusionable sola y de ≤ ~1 500 líneas. Marcas: **[docs]** espera un PR de documentación (cambios a `docs/normative/v0.4/**`, que nunca van en un PR de código); **[dueño]** espera una decisión del dueño; **[espera X]** espera otro bloque o parte; **[#48]** la ejecución en staging espera el mecanismo de supresión del PR #48, como los demás almacenes de BLK-F1-033.
>
> 1. **28a — nota y núcleo puro** (§1, este PR): la semana y su cierre en la zona IANA del trabajador; cuándo se emite (D37) y para quién (exentos, sin relación, apagado); el plazo de 5 días naturales hasta `NoResponse` (D14, D21); el documento canónico con su hash (JCS + SHA-256) ligado a la versión y a la cabeza de la cadena; las versiones; la máquina de respuestas de RN-188; el caso de objeción con sus días (D29); los conteos de MET-046. Todo `internal` en `Domain/Timesheets`, sin I/O ni reloj. **Sin bloqueo.**
> 2. **28b — esquema `att`:** `att.Timesheet` (`[C]`, `ContentJson` con `COMPRESS`, `ContentSha256` b32, `ChainHeadsJson`, `Status` con `CHECK` desde `TimesheetStatus`, UQ `(TenantId, EmployeeId, WeekStart, Version)` e IX filtrado `WHERE Status = 'Pending'` para `TimesheetDeadlineJob`); `att.TimesheetAcknowledgement` (append-only, `[E]`, `DENY UPDATE, DELETE` como las demás AO de 06 §5.1, `Response` con `CHECK` desde `TimesheetResponse`, `LedgerSeq`); `att.TimesheetObjectionCase` (`[C]`, `Status` y `ResolutionCode` con `CHECK` desde los tipos de 28a). RLS por `SESSION_CONTEXT`, filtros de EF, clases de tabla, migración _expand_ y cobertura de la prueba del catálogo de tablas. El inventario pasa de `Future` a `HandlerPending` con 28c. **Sin bloqueo.**
> 3. **28c — ARCO de los tres almacenes:** un `IPersonalDataHandler` por tabla con su acceso, como 33i-1d-1 hizo con los de Attendance: rectificar "no aplica" con fundamento (un resumen es evidencia de lo mostrado: se corrige el registro y sale una versión nueva), bloqueo, supresión o disociación según 08 §4.10 y la retención de registros laborales (5 años después de la baja), siempre con `IsHeld()` antes de suprimir (D28). El inventario queda `Handled`. **[#48]** solo para la supresión en staging.
> 4. **28d — generación y vencimiento**, en dos PR por tamaño:
>    - **28d-1 — `IssueTimesheetsJob` y versiones:** por tenant y en la zona de referencia de cada trabajador; las tres claves por un contrato nuevo de Organization (`TimesheetPolicies`, como `CorrectionPolicies`); la exención total de cada fecha por `IRegistrationRules` (hoy el cálculo de la jornada escribe `Exempt: false`); el contenido desde `att.WorkdayRecord` y las correcciones de TimeTracking; la cabeza por `GetChainHeadsAsync`; la versión nueva cuando cambia el contenido de la semana (`TimesheetVersions`), con `SupersededById`; el evento `TimesheetIssuedV1` (07 §5.2) por el _outbox_. Sin datos personales en logs ni eventos.
>    - **28d-2 — `TimesheetDeadlineJob`:** `NoResponse` al vencer, con su fila de `att.TimesheetAcknowledgement` y su entrada `TimesheetAcknowledged` (`body.response = NoResponse`), idempotente; el recordatorio queda en 28h. **[espera BLK-F2-007]** solo para extender el plazo que vence en una desconexión (RN-150).
> 5. **28e — API del trabajador:** `GET /me/timesheets`, `GET /me/timesheets/{id}`, `POST …/acknowledge` y `POST …/object` (con `Idempotency-Key`, `409 TimesheetContentMismatch`, `422 InvalidStateTransition` fuera de plazo), la fila de la respuesta y su entrada `TimesheetAcknowledged` en la misma transacción, el caso de objeción y los eventos `TimesheetRespondedV1` y `TimesheetObjectionCaseOpenedV1`; OpenAPI con `x-rf` y `x-roles`, suite de aislamiento entre tenants y cliente de API regenerado. **[docs]** el catálogo de `reasonCode` de una objeción (pregunta 5).
> 6. **28f — API de RH:** `GET /timesheets?weekStart=&status=&workSiteId=` (avance de conformidad con los conteos de 28a; jefe con su alcance vigente, D63), `GET /timesheet-objection-cases` y su detalle, `/assign` y `/resolve` (`NoChangeNeeded` con explicación). **[dueño]** el enlace de las correcciones con el caso: `POST /corrections` con `objectionCaseId` vive en TimeTracking, que no puede leer Attendance (pregunta 10).
> 7. **28g — web** (D60, D63: sin la app), en dos PR: **28g-1** UX-024 del trabajador en `/mi/semana/{id}` y su lista (días, versión, plazo, "Estoy de acuerdo", "Objetar" con al menos un día, el aviso de una versión nueva, "Sin registro" en un día sin marcajes), con axe a 360 y 1280 px; **28g-2** la vista de RH y jefes: el avance de conformidad y la bandeja de casos de objeción.
> 8. **28h — notificaciones con BLK-F1-021:** N-24 (resumen listo y recordatorio antes de vencer) y N-35 (caso de objeción a RH del alcance) como consumidores de los eventos de 28d y 28e, sin datos personales en push ni correo (D26). **[docs]** el recordatorio no tiene evento en 07 §5.2 ni clave de cuándo se envía (pregunta 6).
> 9. **28i — el porcentaje de RF-REP-010 con BLK-F1-032:** las columnas `AckStatus`, `AckVersion`, `AckGeneratedAtUtc`, `AckRespondedAtUtc` y `ObjectedDays` de `rep.WeeklyEmployeeFact` y MET-046 (`%Confirmados`, `%Objetados`, `%SinRespuesta`, `%ConfirmadoAlguna`, `DíasObjetados`) con las mismas reglas que `TimesheetConformity`. **[espera BLK-F1-032]** (`rep.WeeklyEmployeeFact` aún no existe).
> 10. **28j — cierre:** TST-070 y TST-084 de integración, RF-COR-009 CA1 y CA2 (adaptado a D29) de punta a punta, TST-091 en la parte de MET-046, registro en `tools/gates/implemented-rf.txt` solo de lo cubierto por completo y los cambios a docs consolidados.
>
> **Fuera del bloque:** la variante móvil de UX-024, que va en paralelo con la app (BLK-F1-011, D60) y no la espera nadie; las preferencias y la desconexión (BLK-F2-007); horas extra, ausencias, retardos y salidas anticipadas en el contenido (BLK-F2-004, BLK-F2-005 y BLK-F2-010, que lo agregan con una forma nueva, §1).

## 1. Núcleo puro (parte 28a)

Todo es código puro dentro del módulo Attendance, `internal` y en `Domain/Timesheets`: sin EF, sin ASP.NET, sin reloj ni logs. Cada número sale de un argumento (la clave de la empresa o el parámetro legal que el llamador lee), nunca de una constante. Nada lo usa todavía; 28b, 28d, 28e y 28f lo conectan.

**Tamaño:** cerca de 2 500 líneas (unas 610 de código, 580 de comentarios de documentación, 1 190 de pruebas y 150 de esta nota), por encima de la guía de ~1 500 por parte: el encargo de la parte pone el núcleo completo en un PR para que 28b a 28f partan de reglas ya probadas. Si la revisión lo prefiere, se separa con cambios mínimos en **28a-1** (semana, emisión, plazo, máquina y conteos) y **28a-2** (contenido, forma canónica, versiones y caso de objeción, que lee las decisiones de la máquina).

| Qué | Dónde | Cómo |
|---|---|---|
| Semana laboral y su cierre | `TimesheetWeek.cs` | RN-006: `WeekStart(d) = d − ((weekday(d) − week_start_day) mod 7)`, con `L.week_start_day` como argumento (lunes por defecto en 01); siete fechas, `Contains`. `Close(zone)` es el inicio del día siguiente a la última fecha en la zona de referencia del trabajador: el "domingo 23:59" de TST-084 es el último minuto dentro de la semana. Una semana de Tijuana que cruza el cambio de horario dura 167 o 169 horas y cierra igual a medianoche. |
| Cuándo se emite y para quién | `TimesheetIssuing.cs` | `TimesheetSettings` con las tres claves (rechaza una espera negativa o un plazo sin días). `IssueAt` = cierre + `summary_delay_hours` (horas transcurridas). `Decide` en este orden: `Disabled` (D21), `NoEmployment` (ninguna fecha con relación laboral), `Exempt` (toda fecha con relación tiene exención total, RN-241), `NotYet` y `Issue`; recibe las siete fechas exactas, porque una fecha omitida se leería como sin relación. `GeneratedInTime` dice si un resumen se generó dentro de la ventana de D37 tras el cierre, con la ventana como argumento (pregunta 1). Uno tardío se emite igual. |
| Plazo para responder | `TimesheetDeadline.cs` | `ResponseDue` = fin del último de los `summary_response_days` días naturales contados desde la fecha local de la entrega, menos 1 ms (`datetime2(3)`), como `CorrectionDeadline` de BLK-F1-019 para las mismas palabras de RN-163; `ExpiresAt` = el milisegundo siguiente; `IsOpen` hasta `ResponseDue` incluido. |
| Contenido de la semana | `TimesheetContent.cs` | Lo que el trabajador ve por día (RF-COR-009): jornadas con su ordinal, tipo de día, festivo, marcajes vigentes (id, tipo, instante, estado y si la hora es estimada), minutos programados, efectivos, provisionales y en disputa, banderas e incidencias; correcciones con su estado (`CorrectionStatusCode` de `TimeTracking.Contracts`). Valida siete fechas una vez, ordinales distintos desde 1, minutos no negativos, códigos no vacíos, banderas sin repetir, cada marcaje y cada corrección una vez en la semana y estados de corrección de RN-187. |
| Documento canónico y hash | `TimesheetCanonical.cs` | `Week` (la semana sola: `v`, `employeeId`, `weekStart`, `days`) y `Document` (la semana más `version` y `chainHead` = `{seq, entryHash}` o `null`); `WeekOf` recupera la semana de un `ContentJson` guardado; `Sha256` con `ICanonicalJson` de Integrity (la JCS de `jornada-verify`, la forma de `jornada-ledger/v1`, que no se toca). Ids en UUID, fechas `2027-01-11`, instantes `2027-01-11T15:00:00.000Z` y hashes en base64url sin relleno, como las correcciones. Marcajes ordenados por instante e id, correcciones por id, banderas e incidencias en orden ordinal: el mismo contenido siempre da el mismo hash. |
| Versiones | `TimesheetVersions.cs` | `Plan(latest, weekSha256)`: sin versión → `First` (1); el mismo contenido de la semana → `Unchanged` aunque la cabeza de la cadena se haya movido; otro contenido → `Next` (número siguiente) y la última queda `Superseded`, tenga la respuesta que tenga. Rechaza una última versión ya reemplazada o mal formada. |
| Máquina de RN-188 | `TimesheetMachine.cs` | Estados `Pending`, `Acknowledged`, `Objected`, `NoResponse` y `Superseded`; las filas de RN-188 como datos (`Transitions`). `Acknowledge` y `Object` solo para el trabajador del resumen, una vez por versión, dentro del plazo y sobre el hash que vio: otro actor → `Forbidden`; versión reemplazada u otro hash → `ContentMismatch` (07 `409`); ya respondida o fuera de plazo → `InvalidStateTransition` (07 `422`). `Object` deja cada fecha una vez y en orden, rechaza la objeción sin fechas o con una fecha de otra semana. `Expire` deja `NoResponse` desde `ExpiresAt` y nunca `Acknowledged`; `Supersede` desde cualquier estado salvo el propio. |
| Caso de objeción | `TimesheetObjectionCases.cs` | `Open` desde una objeción permitida (`Open` con sus fechas); `Assign` y `Resolve` solo para RH que no sea el trabajador (`Forbidden`, `ConflictOfInterest`); `Open` → `InProgress` → `Resolved`. Cierra con `CorrectionsResolved` si todas las correcciones ligadas son finales (`Accepted`, `EmployerResolved` o `Withdrawn`) y al menos una cambió el registro, o con `NoChangeNeeded` y explicación si ninguna lo cambió. |
| Conteos de MET-046 | `TimesheetConformity.cs` | Por la última versión de cada trabajador y semana: emitidos, pendientes, confirmados, objetados, sin respuesta (un `Pending` vencido cuenta como sin respuesta aunque el job no haya corrido), `%ConfirmadoAlguna` y `DíasObjetados`; `Closed` es el denominador `G`. Sin redondeos: los porcentajes los calcula quien muestra. |
| Referencia nueva | `Jornada.Modules.Attendance.csproj` | `Integrity.Contracts`, del que Attendance solo usa el espacio `Ledger` (`ICanonicalJson`, `ChainCut`): la tabla de 05 §3.4 ya le da ese puerto (`ContractWhitelist`: `Port("Attendance", "Integrity", Ledger)`), y 28d y 28e lo necesitan para `IIntegrityLedger`. Cambian, mecánicamente, los _lockfiles_ de los proyectos que referencian Attendance. Sin paquetes nuevos. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La semana cierra en la zona de referencia del trabajador (RN-002) de la última fecha de la semana**, que el llamador da: la del centro de trabajo mientras no haya viajes. El día en que empieza la semana es el parámetro legal `L.week_start_day`.
- `SUPUESTO:` **Las tres claves son las vigentes para el trabajador en la última fecha de la semana.** Un cambio posterior no alcanza esa semana, y sus versiones posteriores se emiten aunque el resumen se haya apagado después (RN-169: "cualquier cambio posterior … emite una versión nueva").
- `SUPUESTO:` **Una semana con al menos una fecha de relación laboral sin exención total tiene resumen, con sus siete fechas** (alta, baja o exención a media semana; 04 §2.3 `IsPartialEmployment`). Una exención parcial no lo impide.
- `SUPUESTO:` **El resumen se emite al cumplirse `summary_delay_hours` después del cierre y nunca se salta uno tardío**: el trabajador conserva el plazo completo desde la entrega. Que se generó a tiempo lo dice `GeneratedInTime` con la ventana de D37 como argumento (pregunta 1).
- `SUPUESTO:` **"5 días naturales desde la entrega" corre hasta el fin del último de esos días en la zona del trabajador**, como las correcciones (RN-163, `CorrectionDeadline`) y como 09 lo muestra (N-24 y UX-024: entregado el lunes 9, "Tienes hasta el sáb 14/11"). Hasta que exista la desconexión de BLK-F2-007, la entrega es el instante de la generación y el plazo no se extiende (pregunta 9).
- `SUPUESTO:` **El hash liga el contenido a su versión y a la cabeza de la cadena del trabajador al generar** (05 §5.5: una cadena por trabajador, así que una cabeza; `"chainHead": null` si aún no tiene cadena). La entrada `TimesheetAcknowledged` con ese hash liga la respuesta a ambos (NRM-016).
- `SUPUESTO:` **Lo que decide una versión nueva es el contenido de la semana solo** (`TimesheetCanonical.Week`): la cabeza se mueve con cualquier hecho del trabajador, de esta semana o de otra.
- `SUPUESTO:` **La forma del documento (`v` = 1) queda fija cuando se emita el primer resumen** (28d). Lo que aún no se calcula (horas extra clasificadas, ausencias, retardos y salidas anticipadas, bloques de F2) no aparece, en lugar de escribirse como cero: un cero diría "sin horas extra" cuando nadie las midió. El bloque que las calcule agrega una forma nueva, y cada versión emitida conserva la suya.
- `SUPUESTO:` **Nadie responde por el trabajador**: RN-188 da las respuestas al "Trabajador" y el vencimiento al "Sistema"; el resumen no tiene canal en papel como el convenio (RN-189).
- `SUPUESTO:` **Una respuesta después del plazo es `InvalidStateTransition` aunque `TimesheetDeadlineJob` no haya escrito el `NoResponse`**: decide el plazo, no la hora del job. Una respuesta a una versión reemplazada es `ContentMismatch`, tenga lo que tenga.
- `SUPUESTO:` **La versión nueva se entrega con su plazo completo**, aunque la anterior estuviera respondida o vencida; la respuesta anterior queda como evidencia y el caso abierto de una versión reemplazada sigue abierto hasta que RH lo resuelva.
- `SUPUESTO:` **Un caso por versión objetada** (04 MET-046 "uno por resumen objetado"; 09 N-35 "un caso por resumen"): las fechas de una objeción se acumulan en su caso, cada una una vez y en orden, y un caso no gana fechas después de abrirse (pregunta 4).
- `SUPUESTO:` **RH toma el caso antes de cerrarlo** (`Open` → `InProgress` → `Resolved`, RN-188) y puede tomarlo otra vez para reasignarlo. Una corrección ligada `Rejected` o `NoResponse` todavía espera a RH (RN-164: resolver, retirar o volver a proponer) y el caso no se cierra sobre ella (pregunta 7).
- `SUPUESTO:` **MET-046 cuenta un `Pending` vencido como sin respuesta**, nunca como confirmado ni pendiente; `DíasObjetados` suma solo las últimas versiones objetadas.
- **Las pruebas usan su propio `FakeClock`** (NodaTime no trae `NodaTime.Testing` en el repositorio y no se agrega un paquete) y la JCS de `jornada-verify` como `ICanonicalJson`, la misma implementación que Integrity registra.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RN-006, D37 (cierre en la zona del trabajador; TST-084 con Tijuana y Cancún) | `TimesheetWeek` | `TimesheetWeekTests` (14), con los cambios de horario de Tijuana de marzo y noviembre de 2027 |
| RN-169, D21, D37 (emisión tras el cierre; apagado; sin relación); RN-241 (exentos) | `TimesheetIssuing` | `TimesheetIssuingTests` (19) |
| RN-169, D37 (5 días naturales desde la entrega); 09 N-24 | `TimesheetDeadline` | `TimesheetDeadlineTests` (12) |
| RN-169, NRM-016 (hash canónico ligado a la cabeza de la cadena) | `TimesheetContent`, `TimesheetCanonical` | `TimesheetCanonicalTests` (10) |
| RN-169, RN-188 (versión nueva ante un cambio; la respuesta anterior queda) | `TimesheetVersions` | `TimesheetVersionsTests` (9) |
| RN-188, D14 (sin aceptación tácita), 07 `409` y `422` | `TimesheetMachine` | `TimesheetMachineTests` (18) |
| D29, RN-188 (un caso con los días objetados; se resuelve con correcciones) | `TimesheetObjectionCases` | `TimesheetObjectionCasesTests` (27) |
| 04 MET-046 (con su ejemplo: 340 = 290 / 12 / 38) | `TimesheetConformity` | `TimesheetConformityTests` (5) |

Ninguna prueba lleva el nombre de un CA ni un `[Trait("TST", …)]`: RF-COR-009, NRM-016, RN-169, RN-188, TST-070, TST-084 y TST-091 se acreditan al probarlos de punta a punta (28j), y esta parte no agrega nada a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`. La línea `Future` del inventario sigue igual hasta 28b.

### Pruebas

- `Jornada.Modules.Attendance.Tests`: 8 clases nuevas en `Timesheets/` con 114 casos, todos verdes (`TimesheetWeekTests` 14, `TimesheetIssuingTests` 19, `TimesheetDeadlineTests` 12, `TimesheetCanonicalTests` 10, `TimesheetVersionsTests` 9, `TimesheetMachineTests` 18, `TimesheetObjectionCasesTests` 27, `TimesheetConformityTests` 5); el proyecto completo, 600 (486 antes).
- Bordes: zonas de Ciudad de México, Tijuana y Cancún; semanas de Tijuana de 167 y 169 horas; una semana que empieza en domingo y cuya espera cruza el fin del horario de verano; semanas que cruzan mes y año; la emisión en el último milisegundo antes y en el instante de las 24 h; la entrega de madrugada en UTC que localmente es el día anterior; el vencimiento en el último milisegundo y en el siguiente; plazos que cruzan los dos cambios de horario; una versión nueva tras una respuesta con su propio plazo; objeciones con fechas repetidas y fuera de la semana; exentos totales y parciales; la forma JCS completa de una semana vacía.
- `Jornada.ArchitectureTests` 241 y `Jornada.Repo.Tests` 42, verdes (cambian el `.csproj` de Attendance y ocho _lockfiles_).

### Mutaciones manuales

Doce, cada una aplicada sola, compilada, probada contra las 113 de `Timesheets/` y revertida:

| # | Mutación | Dónde | Fallan |
|---|---|---|---|
| 1 | El vencimiento deja `Acknowledged` (aceptación tácita) | fila `Expire` de `TimesheetMachine.Transitions` | 3 |
| 2 | Se emite una hora después de las 24 h (`delayHours + 1`) | `TimesheetIssuing.IssueAt` | 7 |
| 3 | Plazo de 4 días naturales en vez de 5 | `TimesheetDeadline.ResponseDue` | 13 |
| 4 | Las fechas repetidas de una objeción no se dejan una vez (sin `Distinct`) | `TimesheetMachine.Object` | 2 |
| 5 | Una exención parcial deja sin resumen (`All` → `Any`) | `TimesheetIssuing.Decide` | 1 |
| 6 | Sin versión nueva tras una respuesta | `TimesheetVersions.Plan` | 4 |
| 7 | Un `Pending` vencido cuenta como pendiente | `TimesheetConformity.Of` | 1 |
| 8 | Se admite una respuesta fuera de plazo | `TimesheetMachine` (rechazo de respuestas) | 2 |
| 9 | El hash no se liga a la cabeza de la cadena | `TimesheetCanonical.Document` | 2 |
| 10 | La semana cierra un día antes | `TimesheetWeek.Close` | 16 |
| 11 | El caso se cierra con correcciones abiertas | `TimesheetObjectionCases.Resolve` | 5 |
| 12 | El sistema responde por el trabajador | `TimesheetMachine` (rechazo de respuestas) | 2 |

Tras la revisión de #468 (MINOR: la prueba de "cada hecho cambia el hash" no variaba los minutos programados y provisionales, el tipo de fecha, el ordinal ni el tipo del marcaje, y no había vector dorado de una jornada con marcajes), `Each_fact_of_the_week_changes_the_hash_of_the_content` varía también esos cinco miembros y `The_form_of_a_day_with_a_workday_and_its_punches_is_fixed_member_by_member` fija la JCS de un día con una jornada, dos marcajes (uno estimado y en revisión), sus códigos y una corrección. Seis mutaciones más de `TimesheetCanonical.WorkdayNode`, cada una sola contra `TimesheetCanonicalTests` (10) y revertida:

| # | Mutación | Fallan |
|---|---|---|
| 13 | Sin `provisionalMinutes` | 2 |
| 14 | Sin el `type` del marcaje | 2 |
| 15 | `DisputedMinutes` escrito en `provisionalMinutes` | 2 |
| 16 | Sin `scheduledMinutes` | 2 |
| 17 | Sin `dayKind` | 2 |
| 18 | Sin `ordinal` | 2 |

Tras la segunda revisión de #468 (MINOR: ninguna prueba cubría el desempate por `punchId` de dos marcajes con el mismo `OccurredAt`), la prueba de "mismo contenido en otro orden" lleva dos `BreakEnd` del mismo instante en orden invertido, y el vector dorado un `BreakStart` a la misma hora que el `ClockIn`, con su orden por `punchId` fijado:

| # | Mutación | Fallan |
|---|---|---|
| 19 | Sin el desempate por `punchId` (`ThenBy`) en `TimesheetCanonical.WorkdayNode` | 2 |

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode` y `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Attendance.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 600, 241 y 42 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include` sobre los 18 archivos `.cs` nuevos: sin cambios.
- `openapi/v1.json`: sin cambios (la parte no tiene endpoints).
- `python3 tools/check_rf_tests.py`, `check_sec_tests.py`, `check_banned_packages.py`, `check_expand_contract.py` y `check_conventional_commits.py`: ver el cuerpo del PR.
- Sin pruebas de integración: la parte no toca SQL.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **03 §12.3 y RN-169 / 05 §9.2:** separar la espera (`summary_delay_hours`) de la ventana de D37, o bajar la espera por defecto para que el job tenga margen dentro de las 24 h (pregunta 1); alinear el ejemplo de N-24 en 09 con el valor que se elija.
- **06 ENT-Timesheet:** `ResponseDueAtUtc` = fin del último día natural en la zona del trabajador (como RN-163), no `DeliveredAtUtc` + 120 h; `ChainHeadsJson` guarda una cabeza (`{seq, entryHash}` o `null`) (preguntas 8 y 11).
- **06 ENT-TimesheetObjectionCase:** enumerar `ResolutionCode` (`CorrectionsResolved`, `NoChangeNeeded`) y decir que una corrección `Rejected` o `NoResponse` impide cerrar (pregunta 7).
- **07 API-Timesheets:** el catálogo de `reasonCode` de una objeción (pregunta 5); **07 §5.2:** el evento del recordatorio de N-24 (pregunta 6).
- **04 MET-046:** un `Pending` vencido cuenta como sin respuesta aunque el job no haya corrido.
- **05 §3.4:** cómo se ligan las correcciones al caso sin que TimeTracking lea Attendance (pregunta 10).

### Rollback

Revertir el PR. Es código puro sin esquema, endpoints, jobs ni paquetes nuevos, y nada lo usa todavía; la referencia a `Integrity.Contracts` y los _lockfiles_ se revierten con él.

## Preguntas abiertas (`PREGUNTA ABIERTA`), con lo que se asume mientras tanto

1. **`PA-028-1` (no bloquea 28a; [dueño] y [docs] antes de 28d-1):** D37 dice "dentro de las 24 h posteriores al cierre", y la espera por defecto (`summary_delay_hours` = 24) es exactamente esas 24 h: el job no tiene margen, y uno que corra un minuto tarde ya queda fuera de D37 (TST-084: "≤ 24 h después del cierre"). Además, con 24 h la entrega cae el martes a medianoche y el plazo vence el domingo, mientras 09 N-24 muestra la entrega del lunes con plazo al sábado. El catálogo no tiene clave para la ventana de D37: hoy solo es la cota superior de `summary_delay_hours`. Opciones: (a) espera por defecto menor (por ejemplo, 6 h) y la ventana de 24 h fija; (b) una clave de la ventana; (c) leer D37 como "a partir de las 24 h". Se asume: emitir en cierre + espera, nunca saltar uno tardío y medir con `GeneratedInTime` y la ventana como argumento.
2. **`PA-028-2` (no bloquea):** ¿en qué zona cierra la semana de quien cambia de centro o viaja a media semana? Se asume la zona de referencia (RN-002) de la última fecha de la semana, que da el llamador.
3. **`PA-028-3` (no bloquea):** ¿se emite el resumen de una semana con relación laboral o exención solo en parte? Se asume que sí, con sus siete fechas (`SUPUESTO` de §1).
4. **`PA-028-4` ([dueño] antes de 28e):** si el trabajador objeta una versión nueva mientras el caso de la versión reemplazada sigue abierto, ¿se abre otro caso o las fechas se suman al abierto? Se asume otro caso, uno por versión objetada (MET-046, N-35).
5. **`PA-028-5` ([docs] antes de 28e):** 07 da ejemplos de `reasonCode` de una objeción (`MissingOvertime`, `Other`) sin catálogo en 03 ni 06. Hace falta su lista y si el comentario es obligatorio con `Other`. 28a solo recibe las fechas.
6. **`PA-028-6` ([docs] antes de 28h):** N-24 incluye un "recordatorio antes de vencer los 5 días naturales", pero 07 §5.2 no tiene su evento y el catálogo de políticas no dice cuántos días antes se envía.
7. **`PA-028-7` (no bloquea):** ¿puede RH cerrar un caso con `NoChangeNeeded` cuando una corrección ligada quedó `Rejected` o `NoResponse`? Se asume que no: primero la resuelve (`EmployerResolved`, en disputa) o la retira (RN-164).
8. **`PA-028-8` (no bloquea):** 06 nombra `ChainHeadsJson` en plural, pero 05 §5.5 da una cadena por trabajador. Se asume una sola cabeza.
9. **`PA-028-9` ([espera BLK-F2-007]):** la entrega en la ventana laboral y la extensión del plazo que vence en una desconexión (RF-COR-009, RN-150). Hasta entonces la entrega es la generación y el plazo no se extiende, como en las correcciones. Como `att.Timesheet` es `ContentImmutable` y deja fuera de sus columnas mutables `DeliveredAtUtc` y `ResponseDueAtUtc` (06 ENT-Timesheet, `SUPUESTO`), la fila se inserta al entregar, con las dos fijadas; si la entrega o la extensión llegan después, la respuesta a esta pregunta dice si `ResponseDueAtUtc` pasa a mutable, como en `time.PunchCorrection`, o la extensión se registra como un hecho aparte.
10. **`PA-028-10` ([dueño], MAJOR; bloquea el cierre con correcciones de 28f):** 07 resuelve el caso "con correcciones creadas con `POST /corrections` y `objectionCaseId`", pero ese endpoint es de TimeTracking y TimeTracking no puede leer Attendance (05 §3.4: Attendance consume TimeTracking, no al revés), así que no puede comprobar que el caso exista, sea del trabajador y esté `InProgress`. Opciones: (a) un puerto en `TimeTracking.Contracts` para proponer correcciones de objeción, que llama el endpoint de casos de Attendance; (b) TimeTracking acepta el id sin comprobarlo y Attendance lo verifica al resolver el caso; (c) cambiar 05 §3.4. Las tres requieren ADR o `D##`.
11. **`PA-028-11` (no bloquea):** 06 escribe `ResponseDueAtUtc = DeliveredAtUtc + 5 días naturales`. Se lee como el fin del quinto día natural en la zona del trabajador (`SUPUESTO` de §1), igual que el plazo de una corrección.
12. **`PA-028-12` (no bloquea):** ¿un cambio meses después en una semana antigua (una corrección aceptada, la baja del trabajador) sigue emitiendo versiones? Se asume que sí, "cualquier cambio posterior" (RN-169), mientras el dato se conserve.

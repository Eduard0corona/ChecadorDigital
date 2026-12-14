# BLK-F2-003 — Turnos avanzados y validación de horarios (Scheduling)

> **Estado (14-dic-2026):** en curso. La parte 3a (núcleo puro de rotaciones, §2) se fusionó en #375, la 3b (RN-047 completa y menores, pura, §3) en #386, la 3c (núcleo puro del horario flexible, §4) en #393, la 3d (esquema de rotaciones, sobrescrituras y distribuciones, §5) en #400, la 3g (plantillas flexibles en `/work-schedules`, §6) en #405, la 3e (`/shift-rotations` y asignación de rotaciones, §7) en #406, la 3f (sobrescrituras por fecha, §8) en #408, la 3i (menores al programar y en el cálculo, §9) en #411, la 3m-1 (rotaciones en la web, §10) en #412 y la 3j (banderas de domingo, descanso y festivo en la jornada, §11) en #421. La parte 3m-2 (sobrescrituras por fecha en la web, §12) va en este PR. Las demás están planeadas en §1.
>
> **Por qué ahora:** el bloque depende de BLK-F1-004 y BLK-F1-016 (10 BLK-F2-003), y los dos están en `main`. La 4e-3 de BLK-F1-004 (domicilio de teletrabajo) no toca horarios. La reorganización del plan de #334 pone este bloque primero en el motor laboral, con "prioridad preferente, no barrera". Ese PR está **propuesto, pendiente del dueño**: este plan no depende de que se apruebe, y la autoridad sigue siendo `main` con README §1.3 (D54 a D63). Por D60, ninguna parte espera a la app: todo lo de este bloque es de backend y web.
>
> **Alcance (10 BLK-F2-003):**
>
> - Turnos rotativos por ciclo (RN-042), horario flexible (RN-043) y tolerancias (RF-TUR-007).
> - Tipos de día completos (RN-041) y la validación al programar de RN-047 (límites diario y semanal del año, descanso semanal y 7.º día).
> - La distribución acordada con evidencia y la advertencia del art. 61 (NRM-021).
> - Menores (RN-051, NRM-024): se bloquea programar en domingo o con extra.
> - Las banderas de RN-049 y RN-050 (domingo, descanso y 7.º día).
> - UX-095 completo.
>
> **Terminado cuando:** TST-015, TST-016 y TST-019 (sus partes de programación) y los CA de RF-TUR-003, 004 y 007 pasan. Ver §15 para los CA que dependen de otro bloque.

## 0. Punto de partida

| Tema | Ya en `main` (BLK-F1-004, BLK-F1-005, BLK-F1-016, BLK-F1-017) | Lo que agrega este bloque |
|---|---|---|
| Plantillas | Fijas y semanales variables, con varios tramos y pausas por día (`DefinitionJson`, 4a y 4b). El tipo `Flexible` se rechaza con 400 "hasta BLK-F2-003" y `flex` debe ir vacío. | El horario flexible (RN-043): banda, horas núcleo y objetivo diario o semanal (3c y 3g). |
| RN-047 | Al guardar una versión: art. 61 por tipo de día, art. 59 contra el máximo del año, art. 63 y art. 69, por cada versión legal de los próximos 60 días. Todo advierte, con `acceptWarnings` y `ValidationResultJson` (4b-2). | El art. 69 de una rotación (3a). Los art. 61, 59 y 63 de una rotación (3b). Los menores, que bloquean (3b y 3i). La acción `warn`/`block` de `P.Attendance.schedule_excess_action`, que ya existe en el catálogo de políticas desde BLK-F1-005 (3b y 3e). |
| RN-041 | `Workday`, `NonWorkingDay`, `RestDay` y `Holiday` de una plantilla semanal, con festivos (4a y 4d-2). `DesignatedToWork` siempre es falso. Sin horario no hay días de descanso declarados (RN-044). | Los tipos de día de una rotación (3a). La designación de un festivo para laborar con `ShiftOverride.IsHolidayWorkDesignation` (3f). |
| Asignaciones | `/schedule-assignments` por nivel, con vigencia (4d-1). Las columnas `ShiftRotationId`, `CrewCode` y `WorkWeekDistributionId` existen, pero se rechazan con 400. | Asignar una rotación con su cuadrilla (3e) y una distribución acordada (3h). |
| Horario efectivo | RN-040 pasos 2 y 3 (asignación más específica o sin horario), `GetDayContextAsync` (4d-2 y 4f-1). | El paso 1 (sobrescritura del día, 3f) y la rotación en el paso 2 (3e). |
| Tolerancias | Las políticas `Attendance.grace_in_minutes`, `grace_out_minutes`, `late_minutes_basis`, `major_late_threshold_minutes`, `excessive_late_threshold_minutes` y `early_arrival_counts` (con su advertencia legal) existen desde BLK-F1-005. RN-071 ya está en el cálculo (`EarlyExcl_d`, BLK-F1-016). | Lo que falte de RF-TUR-007 en la configuración y en UX-095 (3k). Calcular el retardo es de BLK-F2-005 ("RF-TUR-007 (uso)"). |
| Menores | `Employee.Age16Date` y `MajorityDate` existen en Organization (D36), pero no salen por `Organization.Contracts`. La jornada pasa `UnderSixteen: false` con el `SUPUESTO` de BLK-F1-017. | Bloquear al programar (3b y 3i) y pasar la edad al cálculo (3i). |
| Banderas de nómina | `WorkdayRecord` tiene `RestDayWorkMinutes`, `HolidayWorkMinutes`, `IsSundayWork` y `CalendarSplitJson`. Solo el reparto calendario se llena. | RN-049 en la proyección de la jornada y el 7.º día de RN-050 como función pura (3j, §11). Las alertas de RN-049 y RN-050 se guardan en BLK-F2-011, y `WorkedWithoutWeeklyRest` espera su columna en 06. |
| Web | UX-095 mínima: plantilla fija con cuadrícula y una comida, y asignaciones (4g). | UX-095 completo (3m). |

## 1. Plan por partes

Cada parte es un PR que se puede fusionar por sí solo. El orden es núcleo puro → esquema → API → web. Una parte "pura" no tiene tablas, migraciones ni endpoints.

1. **3a — núcleo puro de rotaciones (#375, §2).**
   - Implementa: la posición de RN-042 con el desfase de la cuadrilla y la lectura de `PositionsJson` con su forma canónica. También el tipo de día de RN-041 en una rotación y la fila del art. 69 de RN-047 sobre el ciclo.
   - Bloqueo: ninguno.
2. **3b — RN-047 completa, pura (#386, §3).**
   - Implementa: los art. 61, 63 y 59 de una rotación, leídos de los turnos de sus versiones (por posición, y el semanal por cada 7 días seguidos). Las reglas de menores como funciones puras: `IsUnder16` e `IsUnder18` con `Age16Date` y `MajorityDate`; para < 18, domingo, festivo o `S_d > L_d` programados; para < 16, `L_d ≤ 360`, periodos ≤ 180 min y reposo ≥ 60 min. Los límites salen de `minors_*` del catálogo. También la decisión `warn`/`block`: `block` siempre en menores (nivel F); en lo demás, `schedule_excess_action`.
   - Bloqueo: ninguno. Ver `PA-F2-003-6` y `PA-F2-003-10`, que se siguen con su elección conservadora.
3. **3c — núcleo puro del horario flexible (RN-043; #393, §4).**
   - Implementa: la forma de `flex` (con los nombres del ejemplo de 06), `LateRef = CoreStart ?? BandEnd`, `ExpectedStart`, y `S_d` con objetivo diario (`T_d`) o semanal (`L_d`). También `HoursShortfall = max(0, T_d − W_d)`, la clasificación del art. 60 de un día flexible y sus tipos de día (RN-041).
   - Bloqueo: ninguno, con los `SUPUESTO` 10 y 22 a 27 (§13). Ver `PA-F2-003-3` y `PA-F2-003-12`.
4. **3d — esquema (#400, §5).**
   - Implementa: `sched.ShiftRotation`, `sched.ShiftRotationCrew`, `sched.ShiftOverride` y `sched.WorkWeekDistribution`, con RLS, auditoría, sus restricciones y la migración.
   - Bloqueo: ninguno. `PA-F2-003-4` (si la rotación se versiona) decide si hacen falta columnas de vigencia; mientras, se sigue `SUPUESTO` 9. `PA-F2-003-5` y `PA-F2-003-7` se siguen con su elección conservadora (§5).
5. **3e — `/shift-rotations` y asignación de rotaciones (#406, §7).**
   - Implementa: `GET/POST · PUT /shift-rotations` con cuadrillas, que valida que cada versión exista en el tenant y trabaje ese día, con las advertencias de RN-047 y `acceptWarnings`. También `/schedule-assignments` con `shiftRotationId` y `crewCode`, el horario efectivo con rotación y `GetDayContextAsync`, con RF-TUR-003 CA1 de punta a punta.
   - Bloqueo: ninguno; 3a, 3b y 3d están en `main`. `PA-F2-003-4` se sigue con `SUPUESTO` 9, y `PA-F2-003-10` con su elección conservadora (§7). Su pregunta nueva es `PA-F2-003-15` (§14).
6. **3f — sobrescrituras por fecha (#408, §8).**
   - Implementa: `GET/POST /employees/{employeeId}/shift-overrides` (jefe y RH en su alcance), RN-040 paso 1, `DesignatedToWork` (art. 75), RN-047 con `acceptWarnings` y la auditoría, con RF-TUR-003 CA2 de punta a punta. Con CA1 de 3e, RF-TUR-003 queda registrado.
   - Bloqueo: ninguno; 3d y 3e están en `main` (#400 y #406). `PA-F2-003-5` (cómo se deshace o reemplaza) se sigue con su elección conservadora (§8). Sus preguntas nuevas son `PA-F2-003-16` y `PA-F2-003-17` (§14).
7. **3g — plantillas flexibles (#405, §6).**
   - Implementa: `Flexible` en `/work-schedules` y su día efectivo, incluido lo que el cálculo lee: `S_d` y `ExpectedStart`. Lee `flex` con `FlexibleScheduleJson` y resuelve el día con `FlexibleSchedule.Resolve` (3c). También RN-047 de una plantilla flexible y RF-TUR-004 CA1 de punta a punta.
   - Bloqueo: ninguno; 3c ya está en `main` (#393). Sigue los `SUPUESTO` 36 a 47 (§13). Ver `PA-F2-003-14`.
8. **3h — distribuciones acordadas.**
   - Implementa: `GET/POST · PUT /work-week-distributions`, asignarlas, y la advertencia de riesgo del art. 61 (NRM-021, ZG-06) con `LegalRiskAcknowledgedByUserId`.
   - Bloqueo: el documento (`DocumentAttachmentId`) apunta a `compl.Attachment`, que llega con BLK-F2-010. Es la misma situación que `PA-019-2` de BLK-F1-019, así que hace falta una decisión del dueño (`PA-F2-003-7`).
9. **3i — menores al programar y en el cálculo (#411, §9).**
   - Implementa: `IMinorWorkers` en `Organization.Contracts`, que da `Age16Date` y `MajorityDate` de los menores que alcanza un nivel en unas fechas. Con ella, el bloqueo (422 `ScheduleViolatesLaw`, aun con `acceptWarnings`) al asignar una plantilla o una rotación a cualquier nivel, al sobrescribir y al versionar una plantilla, cuando programa a un menor lo que prohíben los art. 177 y 178 (TST-015, parte de programación). También `UnderSixteen` y `UnderEighteen` reales en `WorkdayInputsReader`, y `minors_u16_daily_max_hours` en el `S_d` de un horario flexible semanal (`under16DailyMax` de 3c).
   - Bloqueo: ninguno; 3b, 3e y 3f están en `main` (#386, #406 y #408). `PA-F2-003-6` se sigue con su elección conservadora (§9). Sus preguntas nuevas son `PA-F2-003-18` y `PA-F2-003-19` (§14). La alerta alta y `MinorOvertime` son de BLK-F2-011.
10. **3j — banderas de RN-049 y RN-050 en la jornada (#421, §11).**
    - Implementa: `IsSundayWork`, `RestDayWorkMinutes = min(W_d, L_d)` en `RestDay` y `HolidayWorkMinutes = min(W_d, L_d)` en `Holiday`, escritos en `att.WorkdayRecord` con `CalculationVersion` 3, y el 7.º día consecutivo como función pura (TST-019, las partes que no son alertas). También los dos MINOR de la revisión de #412.
    - Bloqueo: ninguno para lo que implementa. Guardar `SeventhConsecutiveDay` y `HolidayWorkWithoutDesignation` necesita `att.ComplianceAlert`, que es de BLK-F2-011, y `WorkedWithoutWeeklyRest` no tiene columna en 06 (§16). `PA-F2-003-11` se sigue con RN-049 tal cual. Sus preguntas nuevas son `PA-F2-003-26`, `PA-F2-003-27` y `PA-F2-003-28` (§14).
11. **3k — tolerancias.**
    - Implementa: lo que falte de RF-TUR-007 en la configuración: la ventana de marcaje anticipado y, si el dueño la pide, la tolerancia por plantilla.
    - Bloqueo: `PA-F2-003-8`. RF-TUR-007 CA1 (el retardo) se acredita con BLK-F2-005.
12. **3l — impacto de un cambio de versión legal.**
    - Implementa: la lista de horarios, rotaciones y distribuciones que excederán la versión legal que entra en vigor en 60 días (RN-047; RF-TUR-012 CA1).
    - Bloqueo: `PA-F2-003-9` (si va en este bloque o en el tablero de BLK-F2-011 y BLK-F3).
13. **3m en adelante — UX-095 completo, en varios PR.**
    - Implementa: turnos partidos y pausas por día, plantillas flexibles y sin horario, rotaciones con su vista previa de 4 semanas y sus cuadrillas, sobrescrituras, distribuciones con documento, validación en vivo y la pestaña de impacto.
    - Bloqueo: cada pantalla espera a su API. La validación en vivo necesita un endpoint de vista previa que 07 no tiene (§16).
    - Primer PR: **3m-1 — rotaciones en la web (#412, §10).** La lista, el detalle con su ciclo, sus cuadrillas y la vista previa de 4 semanas, el alta y la edición, y asignar una rotación con su cuadrilla desde "Asignaciones", sobre la API de 3e (#406). Bloqueo: ninguno. Su pregunta nueva es `PA-F2-003-25` (§14).
    - Segundo PR: **3m-2 — sobrescrituras por fecha en la web (este PR, §12).** Los cambios de turno de un trabajador por fecha y el alta de uno, con el turno o descanso, la designación del festivo y el motivo, sobre la API de 3f (#408). Bloqueo: ninguno. Su pregunta nueva es `PA-F2-003-29` (§14). También los dos MINOR de la revisión de #421.

**Fuera del bloque:** la asignación masiva por filtro o CSV de RF-TUR-010 CA1 (`ImportJob`), el bloqueo en periodo cerrado de RF-TUR-010 CA2 (BLK-F3-001) y el planificador de RF-TUR-011 (Fase 2).

## 2. Núcleo puro de rotaciones (parte 3a)

| Qué | Dónde | Cómo |
|---|---|---|
| Posición del ciclo (RN-042) | `Scheduling/Domain/ShiftRotationCycle.cs` (`ShiftRotationCycle`, `RotationPosition`, `RotationShift`) | `PositionOn(date, offset) = ((date − Anchor) + offset) mod N`, siempre entre 0 y N − 1, también antes del ancla. Una posición es un descanso o un turno: la versión de la plantilla (`WorkScheduleVersionId`) y el día de esa versión que se trabaja. El ciclo tiene de 2 a 366 días y al menos un turno. El desfase va de 0 a N − 1. |
| `PositionsJson` | `Scheduling/Domain/ShiftRotationJson.cs` | Lee `[{"workScheduleVersionId":"…","day":"Mon"},"Rest",…]`: una entrada por posición, desde la posición 0. Da todos los errores juntos, cada uno con su ruta (`[3].day`), en español, como `ScheduleDefinitionJson`. `Canonical` escribe la forma guardada: el UUID en minúsculas y los campos en orden fijo. |
| Tipo de día en una rotación (RN-041) | `ShiftRotationCycle.KindOf` y `RestDays`, `Scheduling/Domain/WeeklyRest.cs` | Un día con turno es `Workday`, aunque sea domingo (CP-19 (b): `SundayWork` sin `RestDayWorkMinutes`). Los demás días son libres. En cada semana de calendario (desde `week_start_day`) se designan como `RestDay` tantos días libres como pide `weekly_rest_days_per_6_worked`: primero el domingo, después los demás en orden. El resto es `NonWorkingDay`. La misma regla, en `WeeklyRest`, es ahora la que usa `ScheduleDefinition.RestDays` para las plantillas semanales. Los festivos se suman después, como en 4d-2. |
| Art. 69 de una rotación (RN-047; RF-TUR-008 CA1) | `ScheduleWarnings.OfRotation`, `ShiftRotationCycle.WindowsShortOfRest` | Cuenta los descansos de cada 7 días seguidos del ciclo, desde cada posición y dando la vuelta al final. Advierte `NoWeeklyRestDay` (LFT 69) por cada racha de ventanas con menos de `weekly_rest_days_per_6_worked` descansos: "Los 7 días seguidos desde el día 1 del ciclo tienen 0 días de descanso: no cumple 1 día de descanso por cada 6 trabajados (art. 69).". Se evalúa con cada versión legal de los próximos 60 días, como las plantillas, y la misma advertencia no se repite. |

**Pruebas** (`tests/Jornada.Modules.Scheduling.Tests/Rotations/`, 39 casos):

- `ShiftRotationCycleTests`:
  - El ejemplo de RN-042: N = 21, ancla 1-ene-2027, cuadrilla B con desfase 7, el 8-ene da el índice 14 (posición 15).
  - El ciclo hacia atrás del ancla.
  - 1,000 fechas y desfases al azar, con semilla fija, contra el recorrido del ciclo día por día.
  - Los ciclos y desfases que se rechazan.
  - Domingo trabajado y domingo libre en rotación (`[Trait("TST","TST-019")]`).
  - Una semana sin días libres.
  - Todo ciclo de 7 días anclado en lunes da los mismos tipos de día que la plantilla semanal equivalente: 127 combinaciones de días × 7 inicios de semana × 1 a 3 descansos.
- `RotationWarningsTests`:
  - 7 días seguidos (el texto de RF-TUR-008 CA1).
  - Ciclos que cumplen, como 6×1, 4×2, 2×1 y uno de 14 días.
  - La racha que cruza el final del ciclo, y dos rachas en un mismo ciclo.
  - Dos versiones legales con distinto número de descansos.
  - Una advertencia repetida entre versiones.
- `ShiftRotationJsonTests`: la lectura y su forma canónica, ciclos de 2 y 366 días, cada rechazo con su ruta, todos los errores juntos y el JSON demasiado anidado.

**Sin RF en `tools/gates/implemented-rf.txt`:** ningún CA queda cubierto de punta a punta. RF-TUR-003 CA1 dice "cuando se consulta", y eso llega con la API de 3e. RF-TUR-003 CA2 es la sobrescritura de 3f. RF-TUR-008 CA1 dice "cuando se guarda", que también es 3e. Por eso las pruebas se nombran por su regla (`RN_042_…`, `RN_047_…`) y no `RF_TUR_…`.

## 3. RN-047 completa y menores, pura (parte 3b)

Son funciones puras: sin tablas, migraciones, endpoints, EF, trabajos ni paquetes nuevos. Las llamarán 3e (guardar y asignar una rotación) y 3i (los menores que alcanza una asignación). Sus `SUPUESTO` son del 12 al 21 (§13).

| Qué | Dónde | Cómo |
|---|---|---|
| Art. 61 de una rotación (RN-047, RN-045, RN-046; RF-TUR-002 CA2, RF-TUR-005) | `ScheduleWarnings.OfRotation` y `DailyExcess`, `Scheduling/Domain/ScheduleWarnings.cs` | Cada turno se lee del día de su versión (`ScheduleDefinition`, con sus tramos y pausas) y se clasifica con el art. 60 en cada versión legal. Si `S_d > L_d` de su tipo (`daily_max_hours.*`), advierte `DailyMaxExceeded` (LFT 61). Las posiciones con las mismas horas y el mismo tipo van juntas: "Los días 1 a 3 y 5 del ciclo programan 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).". Una versión o un día que falta es `ArgumentException`: 3e lo valida antes contra la base. |
| Art. 63 de una rotación (RN-047; RF-TUR-006 CA2) | `ScheduleWarnings.OfRotation` | La misma regla que en una plantilla (4b-2): un turno continuo sin una pausa de al menos `min_break_continuous_shift_minutes`. Una sola advertencia con todas sus posiciones: "Los días 1 y 3 del ciclo son jornadas continuas sin un descanso de al menos 30 minutos (art. 63).". |
| Art. 59 de una rotación (RN-047, RN-006; RF-TUR-002 CA1; TST-016) | `ScheduleWarnings.OfRotation`, `ShiftRotationCycle.WindowsOverWeeklyMax` | Suma `S_d` de cada 7 días seguidos del ciclo, desde cada posición y dando la vuelta al final, contra el `weekly_max_ordinary_hours` de cada versión legal. Advierte `WeeklyMaxExceeded` (LFT 59) una vez por racha de ventanas que exceden, con la ventana de más horas: "Los 7 días seguidos desde el día 1 del ciclo programan 48 h y exceden el máximo semanal de 46 h vigente en 2027.". |
| Las cuatro filas de una rotación | `ScheduleWarnings.OfRotation` | Salen juntas por cada versión legal, en el orden 61, 63, 59 y 69 (la del art. 69 es la de 3a), sin repetir una advertencia igual. La de plantillas (`Of`) usa los mismos textos y no cambia. |
| Edad de un menor (RN-051; D36) | `MinorDates`, `Scheduling/Domain/MinorScheduleRules.cs` | `IsUnder16(d) = Age16Date ≠ null ∧ d < Age16Date`; `IsUnder18(d) = IsUnder16(d) ∨ (MajorityDate ≠ null ∧ d < MajorityDate)`. El día que cumple 16 o 18 ya tiene esa edad. 3i lee las dos fechas de Organization. |
| Domingo y festivo de un menor de 18 (RN-047, RN-051; LFT 178; NRM-024) | `MinorScheduleRules.Of` | Si `minors_sunday_holiday_work_allowed` es falso, un día que programa trabajo en domingo da `MinorSundayScheduled`, y uno que lo programa en un festivo da `MinorHolidayScheduled` (LFT 178). Cuenta toda fecha local que tocan sus tramos: un turno de sábado 18:00 a domingo 01:00 programa trabajo el domingo, y uno que termina a las 00:00 no. |
| Extra de un menor de 18 (RN-046, RN-051; LFT 178; TST-015) | `MinorScheduleRules.Of` | Si `minors_overtime_allowed` es falso, un día con `S_d > L_d` de su tipo da `MinorDailyOvertimeScheduled`. Una semana de calendario (desde `week_start_day`) cuya `Σ S_d` pasa del `weekly_max_ordinary_hours` más bajo vigente en ella da `MinorWeeklyOvertimeScheduled`: "La semana del lunes 4-ene-2027 programa 48 h y el máximo semanal es de 46 h: un menor de 18 años no trabaja horas extra (art. 178).". |
| Menor de 16 (RN-046, RN-051; LFT 177) | `MinorScheduleRules.Of` y `LongestPeriod` | `S_d > minors_u16_daily_max_hours` da `MinorDailyMaxExceeded`. Es el `L_d = min(L_d, 360)` de RN-046, así que da un solo hallazgo y no también el de extra. Un periodo de más de `minors_u16_max_period_hours` sin un reposo de al menos `minors_u16_min_rest_hours` da `MinorPeriodWithoutRest`: "El lunes 4-ene-2027 programa 4 h seguidas sin un reposo de al menos 1 h: un menor de 16 años trabaja periodos de a lo más 3 h (art. 177).". El periodo se mide en tiempo real, en la zona del día. |
| Valores del catálogo (AI-01 §4, invariante 7) | `LegalParameterKeys` (`Platform.Contracts`), `LegalValues.Minors` y `MinorKeys` | Agrega las cuatro claves `minors_*` que faltaban, con los nombres del seed `LFT-2026-05`. `MinorLimits` junta los valores de horarios (`ScheduleLimits`), `week_start_day` y los cinco `minors_*`. No hay valor por defecto: una clave que falta o de otro tipo es un error. Cada día usa la versión vigente en su fecha. |
| Acción `warn` / `block` (RN-047; `PA-F2-003-6` y `PA-F2-003-10`) | `ScheduleActions`, `Scheduling/Domain/ScheduleActions.cs` | `Decide(hallazgos, alcanzados)` separa lo que bloquea de lo que advierte, en su orden. Un hallazgo de menores bloquea siempre (nivel F). Los demás bloquean si `schedule_excess_action` dice `block` en algún nivel que alcanza la asignación. Sin niveles (una plantilla o rotación guardada sola) advierten. `Parse` acepta solo `warn` y `block`; otro valor es un catálogo mal cargado. |

**Cómo se siguen `PA-F2-003-6` y `PA-F2-003-10`:** con su elección conservadora (§14). Los hallazgos de menores solo salen de `MinorScheduleRules.Of`, que necesita las fechas de un trabajador, así que una plantilla o rotación sola nunca bloquea por menores. Se bloquea domingo, festivo, `S_d > L_d` y la semana sobre el máximo (menor de 18), y más de 6 h al día o de 3 h seguidas sin reposo de 1 h (menor de 16). A quién alcanza una asignación (equipo, centro, razón social u organización) lo decide 3i.

**Pruebas** (75 casos nuevos; el proyecto pasa de 349 a 424):

- `Rotations/RotationWarningsTests` (15 casos nuevos, 25 en total):
  - Art. 61: posiciones juntas y aparte, nocturna y mixta, el límite exacto y un minuto más por tipo (6 casos) y el máximo diario del catálogo.
  - Art. 63: con la pausa de 30 min (sí cumple), de 29 (no cumple) y con el mínimo del catálogo en 45.
  - Art. 59: TST-016 (6×8 en 2027 contra 46 h, y no en 2026 con 48), 48.02 h, rachas, la ventana de más horas, la racha que cruza el final y dos versiones legales.
  - Las cuatro filas a la vez, y la versión o el día que faltan.
- `Rotations/ShiftRotationCycleTests`: las ventanas semanales de un ciclo que da la vuelta (1 caso nuevo).
- `Minors/MinorScheduleRulesTests` (35 casos):
  - Las edades en su límite y la fila sin `MajorityDate`.
  - Domingo, el día que cumple 18, el turno que cruza al domingo y el que acaba a las 00:00. Festivo, festivo al cruzar la medianoche, festivo en domingo, y la bandera del catálogo.
  - TST-015 (17 años, 1 h extra, bloqueado aunque la política diga `warn`).
  - Extra diaria en el límite exacto y un minuto más, diurna y nocturna. Semanal: 48 h, 46 y 46.02 h, `week_start_day` en miércoles, el cambio a 44 h de 2028 y quien cumple 18 a media semana. El catálogo con 9 h diarias, 48 h semanales o extra permitida.
  - Menor de 16: 6 h y 6.02 h, 9 h con un solo hallazgo, periodos de 3 h y 3.02 h, reposos de 60 y 59 min, los valores del catálogo, cada tipo de pausa, la pausa corta, la comida con ventana más amplia y el cambio de horario de Tijuana.
  - Los valores por fecha, el adulto y los periodos mal dados.
- `Minors/MinorLimitValuesTests` (3 casos): las claves y los valores del seed, cambiar `minors_u16_max_period_hours` a 4 cambia lo que bloquea, y una clave que falta o de otro tipo se rechaza.
- `Schedules/ScheduleActionsTests` (21 casos): cada código de menores bloquea con o sin niveles; los demás siguen la política en cualquier nivel; sin niveles advierten; el orden de `Decide`; y `Parse`.

**Mutaciones:** 37 cambios a mano en las reglas nuevas (cada `>` por `>=`, cada valor del catálogo por una constante, cada regla quitada, el tipo de día ignorado, el inicio de la semana, el reposo al final de su ventana, la política ignorada y el mapeo de claves cruzado). Todos hacen fallar al menos una prueba. El de la bandera de extra en la semana sobrevivía, y por eso se agregó el caso de 48 h con extra permitida.

**Sin RF nuevo en `tools/gates/implemented-rf.txt`:** ningún CA nuevo queda cubierto de punta a punta. RF-TUR-002 y RF-TUR-006 ya están registrados por BLK-F1-004 con las plantillas. En una rotación, sus mensajes salen "cuando se guarda", y eso llega con la API de 3e; con una distribución acordada, en 3h. TST-015 y TST-016 se cubren en su parte pura y llevan `[Trait("TST", …)]`; el caso CP-15 de punta a punta es de 3i. Por eso las pruebas se nombran por su regla (`RN_047_…`, `RN_051_…`) y no `RF_TUR_…`.

**Trazabilidad de 3b:**

| Origen | Código | Pruebas |
|---|---|---|
| RN-047 art. 61; RN-045, RN-046; RF-TUR-002 CA2, RF-TUR-005; NRM-020 | `ScheduleWarnings.OfRotation`, `DailyExcess` | `RotationWarningsTests.RN_047_shifts_of_a_rotation_longer_than_the_daily_maximum_…`, `…_same_hours_and_type_warn_together_…`, `…_exactly_at_the_daily_maximum_of_its_type_…`, `…_the_daily_maximum_of_a_rotation_is_the_one_of_the_legal_values` |
| RN-047 art. 63; RF-TUR-006 CA2; NRM-022 | `ScheduleWarnings.OfRotation` | `RotationWarningsTests.RN_047_continuous_shifts_of_a_rotation_without_a_break_…` |
| RN-047 art. 59; RN-006; RF-TUR-002 CA1; TST-016; NRM-020 | `ScheduleWarnings.OfRotation`, `ShiftRotationCycle.WindowsOverWeeklyMax` | `RotationWarningsTests.RN_047_six_shifts_of_eight_hours_…_46_hours`, `…_checked_on_every_seven_days_in_a_row_…`, `…_each_set_of_legal_values_…`; `ShiftRotationCycleTests.The_weekly_windows_of_a_cycle_…` |
| RN-047, las cuatro filas; NRM-033 | `ScheduleWarnings.OfRotation` | `RotationWarningsTests.RN_047_every_rule_of_a_rotation_comes_at_once_…`, `A_shift_whose_version_is_not_given_…` |
| RN-051 (edades); D36 | `MinorDates` | `MinorScheduleRulesTests.RN_051_a_worker_is_under_16_and_under_18_…`, `A_worker_under_16_is_under_18_…` |
| RN-047 y RN-051, domingo y festivo; LFT 178; NRM-024 | `MinorScheduleRules.Of` | `MinorScheduleRulesTests.RN_051_work_programmed_on_a_sunday_…`, `A_shift_that_crosses_midnight_into_a_sunday_…`, `RN_051_work_programmed_on_a_day_of_mandatory_rest_…`, `The_sundays_and_the_holidays_of_a_minor_…_catalogue` |
| RN-051 y RN-046, extra de menor de 18; LFT 178; TST-015 | `MinorScheduleRules.Of` | `MinorScheduleRulesTests.RN_051_a_worker_of_17_…_blocked_for_overtime`, `RN_051_a_day_of_a_worker_under_18_exactly_at_the_maximum_…`, `The_overtime_of_a_minor_…_catalogue`, `RN_051_a_week_of_a_worker_under_18_…`, `A_week_of_a_minor_exactly_at_the_weekly_maximum_…`, `The_week_of_a_minor_starts_on_week_start_day_…`, `A_week_is_checked_when_…_any_day_of_it` |
| RN-051 y RN-046, menor de 16; LFT 177 | `MinorScheduleRules.Of`, `LongestPeriod` | `MinorScheduleRulesTests.RN_051_a_worker_under_16_programmed_over_6_hours_…`, `RN_051_a_worker_under_16_works_periods_of_at_most_3_hours`, `RN_051_a_rest_shorter_than_1_hour_…`, `The_periods_and_the_rests_…_catalogue`, `Only_a_meal_or_a_rest_ends_a_period_…`, `A_short_break_never_…`, `A_meal_with_a_wider_window_…`, `The_periods_…_in_the_zone_of_the_day`, `The_rules_of_a_minor_use_the_values_in_force_on_each_date` |
| AI-01 §4 (invariante 7); 01 §5.1 (`minors_*`) | `LegalParameterKeys`, `LegalValues.Minors`, `MinorKeys`, `MinorLimits` | `MinorLimitValuesTests` (3 pruebas) |
| RN-047 (acción); `PA-F2-003-6`, `PA-F2-003-10`; 03 §12.3 `schedule_excess_action` | `ScheduleActions` | `ScheduleActionsTests` (6 pruebas); `MinorScheduleRulesTests.RN_051_a_worker_of_17_…`, `The_rules_of_minors_do_not_reach_an_adult` |

**Comandos y resultados (13-dic-2026):**

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores (37.5 s). |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 424 de 424 (0 fallidas, 0 omitidas). |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225 de 225. |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42 de 42. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 11 `.cs` cambiados | Sin cambios. |
| `pnpm exec prettier --check docs/development/blk-f2-003-turnos-avanzados.md` | Sin cambios. |
| `python3 tools/check_rf_tests.py`, `tools/check_sec_tests.py`, `tools/check_banned_packages.py` y `.github/scripts/check-pins.py` | Pasan: TST-090 y TST-093 se cumplen, sin paquetes prohibidos. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: no hay migraciones. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] RN-047 completa de una rotación y menores, pura (3b)"` | Pasa: un commit `feat(BLK-F2-003)`. |

No se corre integración: 3b no toca SQL.

## 4. Núcleo puro del horario flexible (parte 3c)

Son funciones puras: sin tablas, migraciones, endpoints, EF, trabajos ni paquetes nuevos, y sin cambios en `openapi/v1.json` ni en el cliente generado. `/work-schedules` sigue rechazando `Flexible` con 400 hasta 3g, que llamará a estas funciones al guardar una plantilla flexible y al resolver su día efectivo. Sus `SUPUESTO` son el 10 (corregido) y del 22 al 27 (§13).

| Qué | Dónde | Cómo |
|---|---|---|
| Forma de `flex` (06 ENT-WorkScheduleVersion; `SUPUESTO` 10, 22 y 23) | `FlexibleScheduleJson`, `Scheduling/Domain/FlexibleScheduleJson.cs` | Lee `{"flex":{"bandStart","bandEnd","coreStart","coreEnd","targetDailyMinutes" o "targetWeeklyMinutes","days":[…],"breaks":[…]}}`, con los nombres del ejemplo de 06. Exige exactamente un objetivo. Las horas núcleo van las dos o ninguna, y empiezan dentro de la banda. `days` no repite días, y las pausas tienen la forma de las de una plantilla. Da todos los errores juntos, cada uno con su ruta (`flex.days[1]`), en español, con las mismas piezas de `ScheduleDefinitionJson` (campos, horas y pausas). Rechaza `days` con tramos, que es de un horario fijo, y un horario fijo sigue rechazando `flex`. `Canonical` escribe la forma guardada. |
| El horario flexible (RN-043) | `FlexibleSchedule`, `Scheduling/Domain/FlexibleSchedule.cs` | La banda y las horas núcleo en hora de reloj (pueden cruzar la medianoche), un objetivo `T_d` o `T_w` en minutos enteros, los días trabajados y sus pausas. El constructor repite las reglas de la lectura para quien lo construya sin texto. |
| `LateRef` y `ExpectedStart` (RN-043, RN-060) | `FlexibleSchedule.LateRef`, `FlexibleDay.ExpectedStart` | `LateRef = CoreStart ?? BandEnd`. `ExpectedStart` es `LateRef` en la fecha y la zona del día, con la regla de RN-003 para una hora que no existe o que se repite. No hay `ExpectedEndOrdinary`: un día flexible no tiene salida anticipada. El retardo (RN-061) lo mide BLK-F2-005. |
| Clasificación del art. 60 (RN-045; `SUPUESTO` 10, 24 y 26) | `FlexibleSchedule.Resolve`, `DayDefinition.ResolveSegments` | El intervalo empieza en `bandStart` y es el más corto que, en tiempo real y sin lo que descuentan las pausas que no computan, contiene `T_d`. Esas pausas se descuentan de sus ventanas como en RN-026, con el mismo código que una plantilla (`ResolveSegments`, que ahora comparten). Una pausa solo descuenta la parte de su ventana que cae dentro del intervalo; por eso una pausa cuya ventana queda después de cumplirse el objetivo, toda o en parte, alarga el intervalo solo por lo que descuenta (`EndOf`). Con objetivo semanal, el intervalo dura el mayor `daily_max_hours.*` de la versión legal. Se clasifica con `WorkdayClassifier`, con la ventana nocturna y el umbral del catálogo. |
| `S_d` (RN-043, RN-046) | `FlexibleDay.Scheduled` | Con objetivo diario, `S_d = T_d`, sea cual sea el tipo del día. Si pasa de `L_d`, RN-047 lo advertirá al guardar (3g). Con objetivo semanal, `S_d = L_d`: el `daily_max_hours` del tipo del día y, para un menor de 16, a lo más `minors_u16_daily_max_hours`, que pasa 3i. |
| Faltante de horas (RN-043; RF-TUR-004; `SUPUESTO` 25) | `FlexibleDay.HoursShortfall`, `FlexibleSchedule.WeeklyShortfall` | `HoursShortfall = max(0, T_d − W_d)`. Con objetivo semanal es nulo por día, y por semana es `max(0, T_w − W_w)`. Solo es la cifra: si es informativa o una incidencia lo decide quien la use (`PA-F2-003-12`). |
| Tipos de día (RN-041; `SUPUESTO` 27) | `FlexibleSchedule.KindOf` y `RestDays`, `WeeklyRest.OfWeek` | Un día de `days` es `Workday`. Los demás son libres y se designan como en una plantilla semanal: primero el domingo. La regla está ahora en `WeeklyRest.OfWeek`, y la usan `ScheduleDefinition` y `FlexibleSchedule`. |
| Valores del catálogo (AI-01 §4, invariante 7) | `ScheduleLimits` | La ventana nocturna, el umbral de mixta y los tres máximos diarios llegan en `ScheduleLimits`, de la versión legal del día. No hay constantes legales: los únicos números fijos son los minutos de un día y de una semana, que limitan la forma. |

**Cómo se sigue `PA-F2-003-3`:** con su elección conservadora (§14), que 3c fija así:

- **Los nombres son los de 06.** El ejemplo de 06 ya nombra `bandStart`, `bandEnd`, `coreStart` y `targetDailyMinutes`. Por eso `SUPUESTO` 10 se corrige: decía `targetMinutes` y `weeklyTargetMinutes`, y que 06 no nombraba campos. El objetivo semanal se llama `targetWeeklyMinutes`, por simetría.
- **Las horas núcleo van completas y dentro de la banda.** Así `LateRef` nunca queda después del fin de la banda, como dice RF-TUR-004.
- **El día se clasifica desde el primer minuto de la banda** (`SUPUESTO` 10). Es fijo y se conoce antes de la hora real, como pide RN-045 para el horario programado. Su límite: una entrada más tardía puede dar un tipo más estricto. Por ejemplo, con banda de 13:00 a 16:00 y 8 h, desde las 13:00 el día es mixto (máximo 7.5 h), pero quien entra a las 16:00 trabaja hasta las 24:00, con 4 h nocturnas. La clasificación real se sigue guardando como `ActualWorkdayType` (RN-045). Si el dueño prefiere el tipo más estricto de toda la banda, cambia una línea de `Resolve`.
- **Con objetivo semanal**, el intervalo dura el mayor máximo diario (`SUPUESTO` 24), así que el tipo no depende del `L_d` que decide.

**Pruebas** (92 casos nuevos; el proyecto pasa de 424 a 516):

- `Flexible/FlexibleScheduleJsonTests` (47 casos):
  - La lectura y su forma canónica, con los campos del ejemplo de 06 y sus `null`, un objetivo semanal, y banda, horas núcleo y pausa que cruzan la medianoche.
  - Cada rechazo con su ruta (42 casos): JSON inválido o demasiado anidado, falta `flex`, la banda, las horas núcleo (incompletas, fuera de la banda por un minuto, sin duración), los dos objetivos o ninguno, los rangos y tipos de cada objetivo, los días (faltan, vacíos, de más, desconocidos, repetidos), las pausas (de otro tipo, más largas que su ventana, lactancia que no computa, más de 24 h con el objetivo), campos desconocidos o repetidos y `days` con tramos.
  - Todos los errores juntos, y que un horario fijo no se lee como flexible ni al revés.
- `Flexible/FlexibleScheduleTests` (45 casos):
  - `LateRef` con y sin horas núcleo, en sus bordes y cruzando la medianoche. `ExpectedStart` en la Ciudad de México.
  - El ejemplo de RN-043 y RF-TUR-004 (banda de 07 a 10, 8 h; entra 09:45 y sale 17:50).
  - `HoursShortfall` en el borde y sin negativos. El faltante semanal, y el tiempo trabajado negativo.
  - `S_d` con objetivo diario (también nocturno) y semanal (por tipo), con máximos del catálogo distintos del seed, con el máximo mixto como el mayor, y con el tope de menor de 16.
  - Los cinco ejemplos de RN-045 como bandas, la clasificación desde el inicio de la banda y no desde su fin, y las pausas que no computan (alargan el intervalo) o que sí computan (no lo alargan).
  - Una pausa que no computa y cae después de cumplirse el objetivo, toda o en parte (23:00–00:00, 20:30–21:30, 20:00–21:00 con 6 h desde las 14:00), no alarga el intervalo: el día queda de 14:00 a 20:00, diurno. Una que el objetivo sí alcanza lo alarga solo por lo que descuenta, también con una ventana más larga que la pausa. Con objetivo semanal, una pausa después del mayor máximo no vuelve mixto el día (`S_d` = 8 h y no 7.5 h). Y un barrido de la ventana de una pausa de 60 minutos, de una y dos horas, en cada cuarto de hora de las 24 h desde la banda: lo clasificado siempre suma el objetivo.
  - El cambio de horario de Ciudad Juárez: 8 h reales desde las 22:00 y una banda dentro de la hora que no existe.
  - Los tipos de día de RN-041: su ejemplo, y las 127 combinaciones de días × 7 inicios de semana × 1 a 3 descansos contra la plantilla semanal equivalente.
  - El día que no se trabaja y las reglas del constructor.

**Mutaciones:** 32 cambios a mano en las reglas nuevas, uno a la vez. Todos hacen fallar al menos una prueba, menos uno equivalente:

- `LateRef`: desde `BandStart`, o sin mirar las horas núcleo. `ExpectedStart` en `BandStart`.
- Faltante: sin el `max(0, …)`, y el semanal también con objetivo diario.
- `S_d`: siempre `L_d`, el mayor máximo con objetivo semanal, o sin el tope de menor de 16.
- Clasificación: el intervalo desde `BandEnd` o desde `LateRef`, sin alargarlo por las pausas, alargándolo por todas las pausas que no computan aunque caigan fuera (la forma anterior a la revisión), con el máximo diurno en vez del mayor (objetivo semanal), en hora de reloj, o sin descontar las pausas.
- Forma: el constructor sin exigir un solo objetivo o con horas núcleo fuera de la banda. En la lectura, los dos objetivos o ninguno, campos desconocidos en `flex` o en la raíz, `days` con tramos, horas núcleo incompletas o fuera de la banda, banda sin duración, días repetidos o vacíos, objetivos de 0 o sobre el máximo, y más de 24 h con las pausas.
- Tipos de día: los descansos sin mirar los días trabajados.

Siete no compilaban como cambio directo (CS0162, código inalcanzable, y CA1822) y se escribieron con una condición falsa en tiempo de ejecución. El que sobrevive es quitar `Order()` de `Canonical`: un `FrozenSet` de pocos días ya se recorre en orden, pero eso no está garantizado, así que se deja.

**Sin RF en `tools/gates/implemented-rf.txt`:** ningún CA queda cubierto de punta a punta. RF-TUR-004 CA1 se cumple con marcajes reales, con la plantilla guardada y el día efectivo de 3g y el cálculo de la jornada. CA2 es un retardo, que mide BLK-F2-005 (§15). Por eso las pruebas se nombran por su regla (`RN_043_…`, `RN_045_…`) o `RF_TUR_004_…` sin `CA`.

**Trazabilidad de 3c:**

| Origen | Código | Pruebas |
|---|---|---|
| RN-043 (forma); 06 ENT-WorkScheduleVersion `flex`; `PA-F2-003-3` | `FlexibleScheduleJson.Parse`, `Canonical`; constructor de `FlexibleSchedule` | `FlexibleScheduleJsonTests.RN_043_a_flexible_definition_is_read_and_stored_in_one_form`, `The_fields_of_the_example_of_06_…`, `A_band_core_hours_and_a_break_that_cross_midnight_…`, `A_flexible_definition_is_refused_with_the_path_of_its_field`, `Every_reason_comes_at_once`, `A_fixed_definition_is_not_a_flexible_one_…`; `FlexibleScheduleTests.A_flexible_schedule_keeps_its_rules_…` |
| RN-043 (`LateRef`); RN-060 (`ExpectedStart`); RF-TUR-004 | `FlexibleSchedule.LateRef`, `FlexibleDay.ExpectedStart` | `FlexibleScheduleTests.RN_043_the_late_reference_is_the_start_of_the_core_hours_or_else_the_end_of_the_band`, `RN_060_the_expected_start_of_a_flexible_day_…`, `RF_TUR_004_a_band_of_07_to_10_with_a_target_of_8_hours_…` |
| RN-043 (`S_d`); RN-046; NRM-020 | `FlexibleSchedule.Resolve`, `FlexibleDay.Scheduled` | `FlexibleScheduleTests.RN_043_with_a_daily_target_the_scheduled_minutes_are_the_target_…`, `RN_043_with_a_weekly_target_the_scheduled_minutes_are_the_daily_maximum_…`, `The_scheduled_minutes_of_a_weekly_target_…_legal_values`, `RN_046_with_a_weekly_target_a_worker_under_16_…` |
| RN-043 (`HoursShortfall`); RF-TUR-004 | `FlexibleDay.HoursShortfall`, `FlexibleSchedule.WeeklyShortfall` | `FlexibleScheduleTests.RN_043_the_shortfall_of_a_day_…_never_negative`, `RF_TUR_004_with_a_weekly_target_the_shortfall_is_of_the_week_…`, `A_negative_time_worked_…`, `RF_TUR_004_a_band_of_07_to_10_…` |
| RN-045 (art. 60 de un día flexible); RN-003; RN-026; NRM-019 | `FlexibleSchedule.Resolve`, `DayDefinition.ResolveSegments` | `FlexibleScheduleTests.RN_045_a_flexible_day_is_classified_on_the_target_from_the_start_of_the_band`, `RN_045_…_from_the_first_minute_of_its_band_and_not_from_its_end`, `RN_045_the_breaks_that_do_not_count_lengthen_…`, `RN_045_a_break_that_does_not_count_and_falls_after_the_target_…`, `RN_045_a_break_that_the_target_reaches_lengthens_the_interval_only_by_what_it_deducts`, `RN_045_the_time_classified_is_the_target_wherever_the_window_…`, `RN_046_with_a_weekly_target_a_break_after_the_longest_maximum_…`, `RN_003_in_Ciudad_Juarez_the_target_of_a_night_…_is_real_time` |
| RN-041 (tipos de día) | `FlexibleSchedule.KindOf`, `RestDays`, `WeeklyRest.OfWeek` | `FlexibleScheduleTests.RN_041_the_days_of_a_flexible_schedule_have_the_kinds_of_a_weekly_template_…`, `A_day_the_flexible_schedule_does_not_work_…`; las de plantillas y rotaciones que ya existían (`DayKindTests`, `ShiftRotationCycleTests`) |
| AI-01 §4 (invariante 7) | `ScheduleLimits` en `Resolve` | `FlexibleScheduleTests.The_scheduled_minutes_of_a_weekly_target_…_legal_values` |

**Comandos y resultados (14-dic-2026):**

| Comando | Resultado |
|---|---|
| `dotnet restore --locked-mode Jornada.slnx` | Restaura sin cambios en los `packages.lock.json`. |
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores. `openapi/v1.json` no cambia. |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 516 de 516 (0 fallidas, 0 omitidas). |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225 de 225. |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42 de 42. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 9 `.cs` cambiados | Sin cambios. |
| `pnpm exec prettier --check docs/development/blk-f2-003-turnos-avanzados.md` | Sin cambios. |
| `python3 tools/check_rf_tests.py`, `tools/check_sec_tests.py`, `tools/check_banned_packages.py` y `.github/scripts/check-pins.py` | Pasan: TST-090 y TST-093 se cumplen, sin paquetes prohibidos. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: no hay migraciones. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Núcleo puro del horario flexible (3c)"` | Pasa: un commit `feat(BLK-F2-003)` y uno `fix(BLK-F2-003)`. |

No se corre integración: 3c no toca SQL.

**MAJOR de la revisión de #393:** `Resolve` alargaba el intervalo con todos los minutos esperados de las pausas que no computan, aunque `ResolveSegments` solo descuenta la parte de cada ventana que cae dentro. Con banda de 14:00, 6 h y una comida de 23:00 a 00:00, clasificaba de 14:00 a 21:00 (mixta, 60 minutos nocturnos) cuando 6 h desde las 14:00 son diurnas (RN-045), y con objetivo semanal daba `S_d` mixto (RN-046). Ahora el intervalo termina cuando el tiempo sin lo descontado llega al objetivo (`EndOf`): cada pausa toma los primeros minutos de lo que queda de su ventana, así que en un intervalo más corto toma los mismos minutos recortados en su fin, y basta buscar ese instante dentro de `objetivo + pausas que no computan`. Con pausas dentro del intervalo el resultado no cambia (las pruebas anteriores siguen igual). Volver a la forma anterior hace fallar 4 pruebas nuevas.

## 5. Esquema de rotaciones, sobrescrituras y distribuciones (parte 3d)

Solo esquema: cuatro tablas de `sched` con RLS, filtro de EF, su clase en `table-classes.json`, sus restricciones, la decisión de auditoría de cada columna y una migración que solo expande. No hay endpoints, comandos, eventos, trabajos ni web. Las escriben 3e (rotaciones y cuadrillas), 3f (sobrescrituras) y 3h (distribuciones). Sus `SUPUESTO` son del 28 al 35 (§13) y su pregunta nueva es `PA-F2-003-13` (§14).

| Qué | Dónde | Cómo |
|---|---|---|
| `sched.ShiftRotation` (06 ENT-ShiftRotation; RN-042) | `Scheduling/Persistence/RotationRecords.cs`, `SchedulingDbContext.ConfigureRotations`, `Scheduling/Rotations/RotationVocabulary.cs` | Las columnas de 06 con el bloque `[C]`. `Status` es `Active` o `Inactive` (BIN2, `Active` por defecto). `CHECK`: `CycleLengthDays` de 2 a 366 (`ShiftRotationCycle.MinLength` y `MaxLength`), `PositionsJson` es un arreglo JSON (`ISJSON(…, ARRAY)`) y el estado. Es `ContentImmutable`: solo cambian `Name`, `Status`, `UpdatedAtUtc` y `UpdatedByUserId` (`TR_ShiftRotation_ContentImmutable`). Llave alterna `UQ_ShiftRotation_TenantId_Id` e IX `(TenantId, Name, Id)` para la lista de 3e. |
| `sched.ShiftRotationCrew` (06 ENT-ShiftRotation) | `RotationRecords.cs`, `ConfigureRotations` | PK `(TenantId, ShiftRotationId, CrewCode)`, como 06. `CrewCode` es `varchar(16)` BIN2, igual que `ScheduleAssignment.CrewCode`. `CHECK`: `OffsetDays` de 0 a 365. FK `(TenantId, ShiftRotationId)` → `ShiftRotation (TenantId, Id)`, `NO ACTION`. Es `Mutable`. |
| `sched.ShiftOverride` (06 ENT-ShiftOverride; RN-040 paso 1) | `Scheduling/Persistence/OverrideRecords.cs`, `ConfigureOverrides` | Las columnas de 06 con `[C]`. `CHECK`: `ISJSON(DefinitionJson, VALUE)`, que acepta un objeto con tramos y pausas o la cadena `"Rest"`. El UQ `(TenantId, EmployeeId, WorkdayDate)` de 06 (`UQ_ShiftOverride_TenantId_EmployeeId_WorkdayDate`). Es `Mutable`. `EmployeeId` y `ApprovedByUserId` no tienen FK: son de otros esquemas. |
| `sched.WorkWeekDistribution` (06 ENT-WorkWeekDistribution; RF-TUR-002) | `Scheduling/Persistence/DistributionRecords.cs`, `ConfigureDistributions` | Las columnas de 06 con `[C]`. `CHECK`: `ISJSON(DailyMinutesJson)` y `ValidTo > ValidFrom` (vigencia semiabierta, como las asignaciones). `DocumentAttachmentId` es nulo y sin FK (`PA-F2-003-7`). Llave alterna `UQ_WorkWeekDistribution_TenantId_Id` e IX `(TenantId, Name, Id)` para la lista de 3h. Es `Mutable`. |
| Llaves de `sched.ScheduleAssignment` (06 §1.2) | `ConfigureAssignments` | `FK_ScheduleAssignment_ShiftRotation` `(TenantId, ShiftRotationId)` y `FK_ScheduleAssignment_WorkWeekDistribution` `(TenantId, WorkWeekDistributionId)`, `NO ACTION`, con sus índices. Las columnas existen desde 4d-1, que las rechaza con 400, así que ninguna fila las rompe. |
| RLS y filtro de EF (06 §4) | `TenantDbContext`, `Jornada.DbMigrator` (introspección) | Las cuatro tienen `TenantId` e implementan `ITenantOwned`. El migrador les pone el filtro y los tres bloqueos sin SQL nuevo, y EF aplica el filtro `Tenant`. |
| Clases (06 §5.1) | `db/security/table-classes.json`, `TestDatabase.Classification` | `ShiftRotation` es `ContentImmutable`; las otras tres, `Mutable`. Ninguna lleva `DENY UPDATE/DELETE`: 06 §5.1 no las pone entre las append-only. |
| Auditoría (RF-ADM-017) | `Scheduling/Auditing/SchedulingAudit.cs` | Una decisión por columna, que exige la prueba de cobertura. Las columnas de la rotación, la cuadrilla, la sobrescritura y la distribución van en claro, con sus JSON como objetos. El motivo de una sobrescritura va como dato personal: solo si cambió y su resumen. Las acciones llegan con los comandos (3e, 3f y 3h). |
| Migración | `Persistence/Migrations/20261214052834_ShiftRotationsOverridesAndDistributions.cs` | Solo `CreateTable` (4), `CreateIndex` y `AddForeignKey`: pasa el gate de expandir y contraer. |
| Desfase de una cuadrilla | `Scheduling/Domain/ShiftRotationCycle.cs` | La nota del `SUPUESTO` 4 dice ahora que la base guarda de 0 a 365 y que 3e revisa que sea menor que N. |

**Cómo se siguen `PA-F2-003-4`, `PA-F2-003-5` y `PA-F2-003-7`:**

- `PA-F2-003-4`: con `SUPUESTO` 9. La rotación no tiene columnas de vigencia, porque 06 no se las da, y la base impide cambiar su ciclo en la misma fila (`SUPUESTO` 28). Si el dueño decide versionarla, las columnas se agregan con otra migración de expansión.
- `PA-F2-003-5`: la sobrescritura tiene exactamente las columnas de 06, sin columna para deshacerla ni reemplazarla. Una segunda sobrescritura del mismo trabajador y día choca con el UQ (2601 en SQL, 409 en 3f).
- `PA-F2-003-7`: `DocumentAttachmentId` es nulo y sin llave foránea, como `EvidenceAttachmentId` con `PA-019-2`. `compl.Attachment` es de otro esquema (06 §1.2) y llega con BLK-F2-010. Qué vale una distribución sin documento lo decide 3h (§14).

**Pruebas:**

- `tests/Jornada.Modules.Scheduling.Tests/Schedules/SchedulingAuditTests.cs` (1 caso nuevo; el proyecto pasa de 516 a 517):
  - `Every_column_of_an_audited_row_is_audited_or_left_out_on_purpose` cubre ahora las cuatro tablas.
  - `An_override_records_its_day_as_json_and_its_reason_only_as_a_personal_field`: `"Rest"` como valor JSON y el motivo sin texto en claro.
- `tests/Jornada.IntegrationTests/ShiftRotationSchemaTests.cs` (9 pruebas con Testcontainers; solo corren en CI):
  - Las columnas, `CHECK`, triggers, FK e índices de las cuatro tablas y de `ScheduleAssignment`.
  - La rotación (rangos, arreglo, estado y su valor por defecto), la cuadrilla (PK, desfase y cuadrilla sin rotación), la sobrescritura (`"Rest"`, objeto, texto que no es JSON y el UQ) y la distribución (JSON, vigencia y documento por id).
  - Las llaves de la asignación: una rotación o distribución que no existe, la cuadrilla que la base no revisa y `NO ACTION` al borrar una rotación.
  - SEC-005 (TST-046): `jornada_app_role` y `jornada_worker_role` cambian el nombre y el estado de una rotación, reciben 230 en las demás columnas y 229 al borrarla. El dueño de la base recibe 51001 si toca el ciclo. La configuración es mutable.
  - SEC-002 (TST-049): B no ve ni escribe filas de A (33504). Una cuadrilla o una asignación de B no cuelga de una rotación o distribución de A (547). Sin `SESSION_CONTEXT` no se ve nada.
  - EF Core escribe las cuatro con el tenant del alcance, cambia el nombre y el estado de la rotación sin que el trigger lo impida, y B no las lee.
- `ShiftRotationSchemaTests` reusa los cuatro ayudantes de lectura del catálogo de `RetentionSchemaTests` (`ColumnsAsync`, `NamesAsync`, `KeyColumnsAsync` y `CountAsync`), que ya son `internal` en `main` desde #391.

**Sin RF en `tools/gates/implemented-rf.txt`:** ningún CA queda cubierto de punta a punta, porque 3d no tiene API. Por eso las pruebas se nombran por su regla (`RN_040_…`, `RN_042_…`, `SEC_002_…`, `SEC_005_…`) o por lo que prueban, y no `RF_TUR_…`.

**Trazabilidad de 3d:**

| Origen | Código | Pruebas |
|---|---|---|
| 06 ENT-ShiftRotation; RN-042; `SUPUESTO` 1, 2, 4 y 9 | `ShiftRotation`, `ShiftRotationCrew`, `ConfigureRotations` | `ShiftRotationSchemaTests.The_columns_of_the_rotations_…`, `RN_042_a_rotation_has_from_2_to_366_days_…`, `RN_042_a_crew_is_one_per_code_and_rotation_…` |
| 06 ENT-ShiftOverride; RN-040 (1), RN-041 (`DesignatedToWork`) | `ShiftOverride`, `ConfigureOverrides` | `ShiftRotationSchemaTests.RN_040_an_override_is_one_per_worker_and_day_…` |
| 06 ENT-WorkWeekDistribution; RF-TUR-002; NRM-021 | `WorkWeekDistribution`, `ConfigureDistributions` | `ShiftRotationSchemaTests.A_distribution_has_its_minutes_as_json_…` |
| 06 ENT-ScheduleAssignment y §1.2 | `ConfigureAssignments` | `ShiftRotationSchemaTests.RN_040_an_assignment_names_only_a_rotation_or_a_distribution_…` |
| 06 §4; SEC-002; TST-049 | introspección del migrador, `TenantDbContext` | `ShiftRotationSchemaTests.SEC_002_the_rotations_the_overrides_…`, `EF_Core_writes_a_rotation_with_its_crews_…` |
| 06 §5.1; SEC-005; TST-046 | `db/security/table-classes.json` | `ShiftRotationSchemaTests.SEC_005_of_a_rotation_only_its_name_and_status_change_…` |
| RF-ADM-017; 08 (datos personales en la bitácora) | `SchedulingAudit` | `SchedulingAuditTests.Every_column_of_an_audited_row_…`, `An_override_records_its_day_as_json_…` |

**Comandos y resultados (14-dic-2026, sobre `main` con #393):**

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores. |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 517 de 517 (0 fallidas, 0 omitidas). |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225 de 225. |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42 de 42. |
| `dotnet ef migrations has-pending-model-changes --context SchedulingDbContext` | "No changes have been made to the model since the last migration." `20261214052834_ShiftRotationsOverridesAndDistributions` es la última migración de `SchedulingDbContext`. Es lo que revisa `MigrationsModelTests`, que en local necesita Docker por el *fixture* del ensamblado. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 13 `.cs` nuevos o cambiados | Sin cambios en 12. `SchedulingAuditTests.cs` tiene 12 avisos en las líneas 88, 119 y 131, que ya estaban en `main` y este PR no toca. |
| `pnpm exec prettier --check docs/development/blk-f2-003-turnos-avanzados.md db/security/table-classes.json` | Sin cambios. |
| `python3 tools/check_rf_tests.py`, `tools/check_sec_tests.py`, `tools/check_banned_packages.py` y `.github/scripts/check-pins.py` | Pasan: TST-090 y TST-093 se cumplen, sin paquetes prohibidos. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: la migración solo expande. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Esquema de rotaciones, sobrescrituras y distribuciones (3d)"` | Pasa: un commit `feat(BLK-F2-003)`. |
| `dotnet build tests/Jornada.IntegrationTests -c Release -warnaserror` | Compila. `ShiftRotationSchemaTests` no corre en local (sin Docker): corre en CI. |

**MINOR de la revisión de #393, corregidos en esta parte:**

- La fila de comandos de 3b (§3) había tomado el commit `fix(BLK-F2-003)` de 3c: vuelve a decir "un commit `feat(BLK-F2-003)`", y la de 3c (§4) dice ahora "un commit `feat(BLK-F2-003)` y uno `fix(BLK-F2-003)`".
- El último punto del `SUPUESTO` 22 decía que la forma canónica escribe `null` en todos los campos que no se dan. `FlexibleScheduleJson.Canonical` escribe solo el objetivo que se da y pone `null` solo en las horas núcleo que faltan: el punto lo dice ahora así.

## 6. Plantillas flexibles en `/work-schedules` (parte 3g)

Usa el núcleo de 3c de punta a punta. `/work-schedules` acepta `Flexible` y guarda `flex` en su forma canónica, con sus cifras y la validación de RN-047. El horario efectivo resuelve el día flexible y se lo pasa al cálculo de la jornada. No hay tablas, migraciones, endpoints ni paquetes nuevos. `openapi/v1.json` y el cliente generado no cambian: el contrato de 07 ya tenía `kind` como texto y `definition` como objeto. Sus `SUPUESTO` son del 36 al 47 (§13) y su pregunta nueva es `PA-F2-003-14` (§14).

| Qué | Dónde | Cómo |
|---|---|---|
| Guardar `Flexible` (RN-043; 07 `/work-schedules`; `SUPUESTO` 36) | `ScheduleVocabulary.WritableKinds`; `ScheduleRules.Errors`, `DefinitionErrors` y `Definition`, que ahora da un `VersionDefinition` (`Schedules/WorkSchedules.cs`) | `Fixed`, `WeeklyVariable`, `Flexible` y `Unscheduled` se pueden escribir, todos los de 06. Una plantilla `Flexible` lleva `definition` con `flex`. Se lee con `FlexibleScheduleJson` y sus errores salen en `definition.flex.*`. Se guarda en su forma canónica (`SUPUESTO` 22). Un horario fijo o semanal sigue rechazando `flex`, y su mensaje ya no dice "llegan en BLK-F2-003" (`ScheduleDefinitionJson`). Una versión nueva se lee primero por su forma y después por el tipo de su plantilla: una versión con días en una plantilla flexible es 400 en `definition.flex`. |
| Cifras de la versión (06 ENT-WorkScheduleVersion; `SUPUESTO` 37 a 39) | `ScheduleFigures.Of(FlexibleSchedule, …)`, `DailyMinutes(FlexibleSchedule)` y `Weekly` | `WeeklyScheduledMinutes` es `T_d × días` con objetivo diario, o `T_w` con objetivo semanal. `DailyScheduledMinutes` es `T_d` por día, o vacío con objetivo semanal. `ScheduledWorkdayType` es el tipo más restrictivo de sus días, clasificados desde `bandStart` con los valores vigentes en `validFrom`. |
| RN-047 de una plantilla flexible (RF-TUR-002, RF-TUR-005; `SUPUESTO` 40 y 41) | `ScheduleWarnings.OfFlexible`; `ScheduleRules.EvaluateAsync` (tres sobrecargas), `PeriodsAsync`, `Until` y `LimitsAsync` | Los mismos días evaluados y las mismas versiones legales que una plantilla (60 días, 4b-2), con `acceptWarnings` y `ValidationResultJson`. Por cada versión legal se revisan tres artículos. Art. 61: por día con objetivo diario; con objetivo semanal, una vez si `T_w` pide en promedio más de `L_d`. Art. 59: lo que programa la semana. Art. 69: los días trabajados. El art. 63 no se evalúa. `Of` de las plantillas comparte `DailyWarning` y `AddWeekly`, sin cambiar sus textos ni su orden. |
| Vista de la versión | `ScheduleRules.View` | La definición canónica y los minutos de cada día, sin leer parámetros. |
| Día efectivo (RN-040, RN-041, RN-043; `SUPUESTO` 42 y 46) | `EffectiveDays.Resolve(…, FlexibleSchedule, …, ScheduleLimits)`, `Schedules/EffectiveSchedules.cs`; `FlexibleSchedule.Resolve`, con `FlexibleDay.Band`, `LatestEnd` y `Deducted` | `EffectiveSchedules` lee la versión de una plantilla `Flexible` con `FlexibleScheduleJson`. Por cada fecha de esa plantilla lee `DayRules` y las ocho claves de `ScheduleLimits` vigentes ese día. El tipo de día es el de 3c con los festivos encima. Solo un `Workday` se resuelve, y su clasificación sale en `Classification`. `EffectiveDay.Scheduled` sigue siendo solo de un horario fijo o semanal, y el día flexible va en `EffectiveDay.Flexible`. |
| Contrato del día (RN-060; `SUPUESTO` 43) | `Scheduling.Contracts/DayContext.cs`: `ScheduledHours.Flexible` (`FlexibleHours`), `ExpectedStart` y `ExpectedEndOrdinary`; `SchedulingQueries.Hours` | Un día flexible pasa un solo tramo, que va del inicio de la banda a su fin más tardío. `Effective` y `DeductedBreaks` son lo que clasifica 3c. `Scheduled` es `S_d`. `Continuous` es falso. `Breaks` son las pausas de la plantilla en su ventana. `ExpectedStart` es `LateRef` y `ExpectedEndOrdinary` es nulo. En un día fijo, `ExpectedEndOrdinary` es el fin de su último tramo, como antes. |
| Cálculo de la jornada (RN-004, RN-005, RN-071; `SUPUESTO` 44 y 45) | `WorkdayGrouping.Associate`; `WorkdayCalculator`, en el `WorkedTimePlan` y en `WorkdayResult.ExpectedEndOrdinary`; documentación de `WorkedTimePlan` | RN-004 mide la ventana y la contención desde el inicio del primer tramo, que en un día flexible es el inicio de la banda. RN-071 excluye solo lo anterior a ese inicio. `ExpectedEndOrdinaryUtc` sale del contrato: nulo en un día flexible. RN-005 no cambia de código, porque ya leía `ExpectedEnd`, que ahora es el fin más tardío. TimeTracking (`PunchDays`) tampoco cambia. En un turno fijo, el inicio del primer tramo es `ExpectedStart`, así que nada cambia. |
| Tablero y hecho diario (04 §2.2, MET-005; `SUPUESTO` 47) | Sin código nuevo: `AttendanceQueries` ya lee `ExpectedStart`. Solo cambia la documentación de `AttendanceDay`, `PresenceClassifier` y `TeamToday` | `ShiftStartLocalMinute` y `ExpectedStart` de un día flexible son `LateRef`. "Sin registrar" llega al cierre de la banda más la tolerancia. |

**Pruebas:**

- `tests/Jornada.Modules.Scheduling.Tests` (14 casos nuevos; el proyecto pasa de 517 a 531):
  - `Schedules/ScheduleRulesTests`:
    - El tipo `Flexible` ya no da error en `kind`, y `flexible` en minúsculas sí lo da.
    - Una plantilla flexible válida y una sin definición.
    - Los errores en `definition.flex.bandStart` y `definition.flex.days[1]`.
    - Cada tipo con la forma del otro.
    - La versión leída por su forma y por el tipo de su plantilla.
    - La forma canónica guardada y `WorksNoDay`.
  - `Flexible/FlexibleTemplateTests` (10 casos):
    - Art. 61 y 59 con 10 h diarias.
    - El objetivo semanal de 48 h, que advierte una vez, y uno de 40 h, que no advierte.
    - Art. 69 con 7 días.
    - Una banda nocturna, con 7 h y con 7.5 h.
    - 8 h sin pausa, sin el art. 63.
    - El máximo semanal de cada periodo.
    - Las cifras con objetivo diario y semanal, y los tipos mixto y nocturno.
    - El día trabajado con su banda, `LateRef`, lo clasificado, lo descontado y el fin más tardío.
    - Sábado, domingo y festivo.
    - Las horas que pasa `SchedulingQueries.Hours`, flexibles y fijas.
  - `Schedules/ScheduleEvaluationTests`: una versión flexible a lo largo de la reforma de 2027, y la fecha sin catálogo (400 en `validFrom`).
- `tests/Jornada.Modules.Attendance.Tests/Workdays/FlexibleWorkdayTests` (9 casos nuevos; el proyecto pasa de 352 a 361):
  - El ejemplo de RN-043, con `early_arrival_counts` verdadero y falso: 485 min, `ExpectedStart` a las 10:00 y sin `ExpectedEndOrdinary`.
  - RN-071: de 06:30 a 15:00 excluye 30 min.
  - RN-004 con una banda de 06:00 a 12:00 y entradas a las 06:30, 07:30, 11:30 y 13:00.
  - Una banda nocturna que se cruza después de la medianoche.
  - RN-005: la jornada abierta hasta las 22:00.
- `tests/Jornada.IntegrationTests` (con Testcontainers; también corren en CI):
  - `WorkScheduleEndpointsTests.RF_TUR_004_a_flexible_template_is_saved_…`:
    - Crear una plantilla con su definición canónica, sus cifras y el filtro `kind=Flexible`.
    - El objetivo semanal: 400 con sus dos advertencias, y 201 con `acceptWarnings`.
    - Una versión con días, que es 400 en `definition.flex`.
    - Una versión con horas núcleo.
    - Una plantilla fija con `flex`.
  - `A_template_is_refused_field_by_field_…`: el caso de `Flexible` era "kind" y ahora es una plantilla flexible sin definición y otra con `bandStart` mal escrito.
  - `WorkdayEndToEndTests.RF_TUR_004_CA1_…`, en el archivo nuevo `WorkdayEndToEndTests.Flexible.cs`, con cinco pasos:
    - La plantilla se guarda y se asigna por la API.
    - `GetDayContextAsync` da su tramo, su banda, `LateRef` y `S_d`.
    - La entrada de las 09:45 deja la jornada abierta hasta las 22:00.
    - Con la salida de las 17:50, la jornada tiene 485 min, `ExpectedStartUtc` a las 10:00, la entrada antes, `LateMinutes` en 0 y sin `ExpectedEndOrdinaryUtc`.
    - El hecho diario dice `Flexible`, el minuto 600 y 480 y 485 min.

**RF-TUR-004 no se registra en `tools/gates/implemented-rf.txt`.** El gate exige todos los CA no diferidos, y CA2 (un retardo de 20 min) lo mide BLK-F2-005. CA1 sí queda cubierto de punta a punta: la plantilla se guarda por la API, Scheduling da el día efectivo, los marcajes son reales por la API y la jornada se recalcula. Por eso su prueba se llama `RF_TUR_004_CA1_…`.

"No hay retardo" se prueba con lo que hoy guarda la jornada: `ExpectedStartUtc = LateRef` (10:00) y la primera entrada antes de esa hora. `LateMinutes` vale 0 porque RN-061 todavía no se calcula. BLK-F2-005 debe volver a correr esta prueba cuando calcule el retardo real. Las demás pruebas van por su regla (`RN_043_…`, `RN_047_…`, `RN_004_…`) o con `RF_TUR_004_…` sin `CA`.

**Trazabilidad de 3g:**

| Origen | Código | Pruebas |
|---|---|---|
| RN-043 (guardar); 06 ENT-WorkScheduleVersion; 07 `/work-schedules`; `SUPUESTO` 22 y 36 | `ScheduleVocabulary.WritableKinds`, `ScheduleRules.Errors`, `DefinitionErrors`, `Definition`, `View` | `ScheduleRulesTests.A_flexible_template_takes_…`, `A_version_reads_its_definition_by_its_shape_…`, `A_flexible_definition_is_stored_in_its_canonical_form`; `WorkScheduleEndpointsTests.RF_TUR_004_a_flexible_template_is_saved_…`, `A_template_is_refused_field_by_field_…` |
| 06 `WeeklyScheduledMinutes`, `ScheduledWorkdayType`; RN-045; `SUPUESTO` 37 a 39 | `ScheduleFigures.Of(FlexibleSchedule, …)`, `DailyMinutes`, `Weekly` | `FlexibleTemplateTests.The_figures_of_a_flexible_version_…`; `ScheduleEvaluationTests.RN_047_a_flexible_version_…` |
| RN-047 (art. 61, 59 y 69); RF-TUR-002, RF-TUR-005; NRM-020, NRM-033; `SUPUESTO` 40 y 41 | `ScheduleWarnings.OfFlexible`, `ScheduleRules.EvaluateAsync` | `FlexibleTemplateTests.RN_047_…` (6 pruebas); `ScheduleEvaluationTests.RN_047_a_flexible_version_…`; `WorkScheduleEndpointsTests.RF_TUR_004_a_flexible_template_is_saved_…` |
| RN-040, RN-041, RN-043 (día efectivo); AI-01 §4 (invariante 7); `SUPUESTO` 42 y 46 | `EffectiveDays.Resolve`, `EffectiveSchedules`, `ScheduleRules.LimitsAsync`, `FlexibleSchedule.Resolve` | `FlexibleTemplateTests.RN_043_a_day_worked_…`, `RN_041_the_days_of_a_flexible_template_…`; `WorkdayEndToEndTests.RF_TUR_004_CA1_…` |
| RN-060; `SUPUESTO` 43 | `ScheduledHours.Flexible`, `ExpectedStart`, `ExpectedEndOrdinary`, `FlexibleHours`; `SchedulingQueries.Hours` | `FlexibleTemplateTests.RN_060_the_hours_of_a_flexible_day_…`; `FlexibleWorkdayTests.RN_043_example_…` |
| RN-004, RN-005; `SUPUESTO` 43 y 44 | `WorkdayGrouping.Associate`; `ExpectedEnd` en RN-005 | `FlexibleWorkdayTests.RN_004_…` (5 casos), `RN_005_a_flexible_workday_…` (2 casos) |
| RN-071; RF-TUR-004 CA1; `SUPUESTO` 45 | `WorkdayCalculator` (`WorkedTimePlan`) | `FlexibleWorkdayTests.RN_043_example_…`, `RN_071_without_early_arrival_…` |
| RF-TUR-004 CA1 de punta a punta | todo lo anterior | `WorkdayEndToEndTests.RF_TUR_004_CA1_a_band_from_07_to_10_with_a_target_of_8_h_entered_at_09_45_and_left_at_17_50_…` |
| 04 §2.2, MET-005; `SUPUESTO` 47 | `AttendanceQueries` (sin cambio), documentación de `AttendanceDay`, `PresenceClassifier` y `TeamToday` | `WorkdayEndToEndTests.RF_TUR_004_CA1_…` (el hecho diario) |

**Comandos y resultados (14-dic-2026, sobre 3d, `7804377`):**

| Comando | Resultado |
|---|---|
| `dotnet restore Jornada.slnx --locked-mode` | Restaura sin cambiar ningún `packages.lock.json`. |
| `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | Compila: 0 advertencias y 0 errores. `openapi/v1.json`, que se genera al compilar, no cambia. |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 531 de 531 (0 fallidas, 0 omitidas). |
| `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 361 de 361. |
| `dotnet test` de `Jornada.Modules.Reporting.Tests`, `Jornada.Modules.TimeTracking.Tests` y `Jornada.Api.Tests` | 524, 475 y 306, sin fallas. |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225 de 225. |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42 de 42. |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.WorkScheduleEndpointsTests --filter-class Jornada.IntegrationTests.DayContextTests` | 11 de 11, con Docker. |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class Jornada.IntegrationTests.EffectiveScheduleTests --filter-class Jornada.IntegrationTests.WorkdayEndToEndTests` | 23 de 23, con Docker. Incluye `RF_TUR_004_CA1_…`. El resto del proyecto corre en CI. |
| `dotnet ef migrations has-pending-model-changes --context SchedulingDbContext --startup-project tests/Jornada.IntegrationTests` | "No changes have been made to the model since the last migration." Esta parte no tiene migración. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 24 `.cs` nuevos o cambiados | Sin cambios. |
| `pnpm exec prettier --check docs/development/blk-f2-003-turnos-avanzados.md` | Sin cambios. |
| `python3 tools/check_rf_tests.py`, `tools/check_sec_tests.py`, `tools/check_banned_packages.py` y `.github/scripts/check-pins.py` | Pasan: TST-090 se cumple para 24 RF y TST-093 para 24 requisitos, sin paquetes prohibidos. RF-TUR-004 no está en `implemented-rf.txt`. |
| `python3 tools/check_expand_contract.py --base 7804377 --head HEAD` | Pasa: sin migraciones. |
| `python3 tools/check_conventional_commits.py --base 7804377 --head HEAD --pr-title "[BLK-F2-003] Plantillas flexibles en /work-schedules (3g)"` | Pasa: un commit `feat(BLK-F2-003)`. |

**Mutaciones:** 12 cambios a mano, uno a la vez y restaurados. Todos hacen fallar al menos una prueba:

- `ExpectedStart` sin `LateRef`: falla en Scheduling y en Attendance.
- RN-071 desde `LateRef`: fallan 2 pruebas.
- RN-004 desde `LateRef`: fallan las entradas de las 06:30 y las 07:30.
- `ExpectedEndOrdinary` igual a `ExpectedEnd`.
- El art. 61 semanal con `>=`.
- Los minutos de la semana sin multiplicar por los días: fallan 3 pruebas.
- El fin más tardío desde el inicio de la banda: fallan 2 pruebas.
- `flex` guardado como llegó.
- El día flexible sin festivos.
- El tipo `Flexible` leído como días: fallan 2 pruebas.
- La versión sin leer su forma.
- Sin el art. 59 ni el 69: fallan 5 pruebas.

La prueba de la banda nocturna (`RN_004_an_entry_after_midnight_…`) no la mata ninguna de las mutaciones de RN-004, y está bien: allí `LateRef` y el inicio de la banda quedan dentro de la ventana. Esa prueba cuida la fecha de la jornada.
## 7. `/shift-rotations` y asignación de rotaciones (parte 3e)

Es la API de las rotaciones con sus cuadrillas, su asignación por nivel y su día efectivo. Escribe las tablas de 3d y usa el núcleo de 3a (posición y tipos de día) y de 3b (RN-047 de una rotación y `ScheduleActions`). No hay migración, trabajo ni paquete nuevo. No toca las sobrescrituras (3f), las plantillas flexibles (3g), las distribuciones (3h) ni los menores (3i). Sus `SUPUESTO` son del 48 al 60 (§13) y su pregunta nueva es `PA-F2-003-15` (§14).

| Qué | Dónde | Cómo |
|---|---|---|
| Rutas (07 API-Admin-Policies; RF-TUR-003, RN-042) | `Scheduling/Rotations/ShiftRotationEndpoints.cs`, `ShiftRotations.cs` y `RotationContracts.cs` | `GET /shift-rotations` (por nombre, con cursor y filtro `status`) y `GET /shift-rotations/{id}` (con `ETag`) piden `Policy.View` y leen todo el tenant. `POST` (con `Idempotency-Key`, 07: K) y `PUT /{id}` (con `If-Match`, 07: E; 428 sin él y 412 si cambió) piden `Policy.Manage` con alcance sobre todo el tenant; con uno menor, 403 (`SUPUESTO` 57). |
| Cuerpo y forma | `RotationRules.Errors`, `ShiftRotationDraft` y `ShiftRotationEdit` | El alta lleva `name`, `anchorDate`, `positions` (la forma de `PositionsJson` de 3a), `crews` (`crewCode` y `offsetDays`) y `acceptWarnings`. `cycleLengthDays` no se envía: es el número de posiciones. Un campo desconocido es 400. Todos los errores salen juntos, por ruta: el nombre de 1 a 200 caracteres sin espacios en los extremos, el ancla `AAAA-MM-DD`, los errores de `ShiftRotationJson` bajo `positions…` y de 1 a 100 cuadrillas (`SUPUESTO` 52). Cada clave va una sola vez y tiene la forma de `SUPUESTO` 51, y cada desfase va de 0 a N − 1 (`SUPUESTO` 4). Las posiciones se guardan en la forma canónica de 3a. |
| Cada versión existe en el tenant y trabaja ese día | `RotationRules.VersionsAsync` y `Shifts` | Lee las versiones que nombran los turnos con RLS y el filtro de EF. Una que no existe, o que es de otro tenant, es 404 con el día del ciclo (07 §2.4). Las que existen dan 400 en `positions[i].workScheduleVersionId` si su plantilla no es `Fixed` ni `WeeklyVariable`, o si está inactiva (`SUPUESTO` 50). Dan 400 en `positions[i].day` si la versión no tiene tramos ese día. |
| RN-047 al guardar (RF-TUR-008 CA1; `PA-F2-003-10`) | `RotationRules.EvaluateAsync` | Evalúa `ScheduleWarnings.OfRotation` de 3b (art. 61, 63, 59 y 69) desde hoy hasta 60 días después, con cada versión legal de esos días (`ScheduleRules.Horizon` y `PeriodsAsync`, los de 4b-2, y `SUPUESTO` 11). Pasa por `ScheduleActions.Decide(hallazgos, [])`: sin niveles alcanzados, todo advierte. Con advertencias y sin `acceptWarnings: true`, responde 400 `ScheduleWarningsNotAccepted` con cada mensaje en `errors.acceptWarnings` y no guarda nada (D14). Con él, guarda, y la respuesta del `POST` trae `warnings`. Si el catálogo no tiene hoy los valores, es 400. |
| Dónde queda la validación (`SUPUESTO` 48) | `SchedulingAudit.Validation` | 06 no da a la rotación `ValidationResultJson` ni `AcceptedWarningsByUserId`. La entrada `ShiftRotationCreated` lleva `validationResult` (los días evaluados y cada advertencia, con la forma de `ValidationResultJson`) y, con advertencias, `acceptedWarningsByUserId`. El `GET` y la lista dan `warnings: null`. |
| `PUT` sin reescribir días (`SUPUESTO` 9 y 56; `PA-F2-003-4`) | `UpdateShiftRotationHandler` | El `PUT` cambia `name` y `status` y agrega cuadrillas; el ciclo no es parte del cuerpo. `crews` lleva todas las cuadrillas: quitar una o cambiar su desfase es 409 `ShiftRotationCrewImmutable`, y un desfase nuevo ≥ N es 400. Agregar una cuadrilla no reevalúa RN-047 y mueve el `ETag`. Si dos `PUT` agregan la misma cuadrilla, el segundo recibe 412. |
| Bitácora (RF-ADM-017) | `SchedulingAudit` | `ShiftRotationCreated` y `ShiftRotationUpdated` dejan una entrada por comando, encadenada, con las columnas que decidió 3d. Cada cuadrilla nueva va como el campo `crew.{clave}`. |
| Asignar una rotación (07 `/schedule-assignments`; RF-TUR-010; RN-047 "al guardar o asignar") | `Assignments/ScheduleAssignments.cs` (`ScheduleErrors` y `AssignmentRules.RotationAsync`), `AssignmentContracts.cs` | El alta lleva `workScheduleId`, o `shiftRotationId` con `crewCode`, y nunca los dos (400 en `shiftRotationId`; sin ninguno, 400 en `workScheduleId`). `crewCode` va siempre con una rotación y solo con ella (`SUPUESTO` 53). La rotación debe existir en el tenant (404), estar activa (400, `SUPUESTO` 55) y tener esa cuadrilla (400). RN-047 se evalúa desde `validFrom` (`SUPUESTO` 11 y 49). Con advertencias, solo se asigna con `acceptWarnings`, y la entrada `ScheduleAssignmentCreated` guarda `validationResult` y `acceptedWarningsByUserId`. La asignación puede empezar cualquier día, también antes del ancla (`SUPUESTO` 3). La lista filtra por `shiftRotationId` (404 si no existe en el tenant), y su cursor guarda el filtro. La vista lleva `workScheduleId` (nulo con una rotación), `shiftRotationId` y `crewCode`. |
| Horario efectivo con rotación (RN-040 paso 2; RN-042; RN-041) | `Schedules/EffectiveSchedules.cs` (`RotationsAsync` y `RotationDayAsync`), `Domain/EffectiveDay.cs` y `Domain/AssignmentPrecedence.cs` | Las asignaciones de rotación compiten con las de plantilla por nivel (RN-040). Si gana una rotación, la posición del día es `PositionOn(d, desfase de su cuadrilla)`. El tipo de día sale de `ShiftRotationCycle.KindOf` (3a), con los festivos encima, como en 4d-2: un turno o un día libre en festivo es `Holiday`, y el `RestDay` designado sigue siendo `RestDay`. En un `Workday` se usan los tramos del día nombrado de la versión, en la fecha y la zona del trabajador (`SUPUESTO` 54), y el día se clasifica con el art. 60 y los valores de su fecha. |
| `GetDayContextAsync` y el hecho diario | `Scheduling.Contracts/DayContext.cs`, `SchedulingQueries.cs` y `Attendance/AttendanceDays.cs` | `ScheduleAssignmentOfDay` agrega `ShiftRotationId`, `CrewCode` y `RotationPosition` (desde 0). `WorkScheduleId`, `VersionId`, `VersionNumber` y `TemplateKind` son los de la versión del turno del día, y nulos en un descanso. Attendance da `ScheduleKind = Rotating` (`SUPUESTO` 60). `WorkdayInputsReader` y `AttendanceQueries` ya leían esos campos como opcionales. |
| `id` de la versión en `/work-schedules` (`SUPUESTO` 58) | `Schedules/ScheduleContracts.cs` (`WorkScheduleVersionView.Id`) | Es lo que nombra un turno (`positions[i].workScheduleVersionId`). Agrega un campo a la respuesta; los que ya había no cambian. |
| OpenAPI y cliente | `openapi/v1.json` y `packages/api-client/src/generated/**` | Se regeneran con el build y con `pnpm --filter @jornada/api-client generate`. Incluyen los cuatro `ShiftRotations_*`, `shiftRotationId`, `crewCode` y `acceptWarnings` en el alta de una asignación, el filtro `shiftRotationId` y el `id` de la versión. |
| Web (`SUPUESTO` 59) | `apps/web/src/pages/schedules/AssignmentsPage.tsx`, `packages/i18n/src/es-MX.ts` | En una asignación de rotación, la lista de asignaciones dice "Rotación, cuadrilla B", y no "Plantilla no disponible". Las pantallas de rotaciones son de UX-095 (3m en adelante). |

**Cómo se siguen `PA-F2-003-4` y `PA-F2-003-10`:**

- **`PA-F2-003-4`, con `SUPUESTO` 9.** El ancla, las posiciones y N no están en el `PUT`, y la base los protege con el trigger de 3d. Una cuadrilla solo se agrega. Para cambiar el ciclo, se crea una rotación nueva, se termina la asignación actual (`POST /schedule-assignments/{id}/end`) y se asigna la nueva desde una fecha.
- **`PA-F2-003-10`, con su elección conservadora.** Al guardar una rotación todo advierte. Al asignarla también (`SUPUESTO` 49): leer `schedule_excess_action` en los niveles que alcanza la asignación necesita ese alcance y las políticas de cada nivel, y las dos cosas llegan con 3i. Por ahora nada bloquea, porque sin trabajador no hay hallazgos de menores.

**Pruebas** (39 casos nuevos en Scheduling, que pasa de 517 a 556; 1 en Attendance; 6 de integración nuevas y 2 clases de integración ajustadas; 1 de la web):

- `tests/Jornada.Modules.Scheduling.Tests/Rotations/RotationRulesTests` (30 casos):
  - La forma del alta: el nombre, el ancla y las posiciones por su ruta.
  - De 1 a 100 cuadrillas, sin claves repetidas; la clave de la cuadrilla (válidas y rechazadas, también con `-`, minúsculas y 17 caracteres); el desfase de 0 a N − 1.
  - Todos los errores juntos, y el cuerpo que falta.
  - El `PUT`, con su estado, sus cuadrillas y el desfase contra el ciclo más largo mientras no se lee la fila.
  - El filtro de la lista y su cursor.
  - `Shifts`: la versión que no está (404 con el día del ciclo); la plantilla `Unscheduled`, `Flexible` o inactiva; y el día sin tramos.
  - `Cycle` y la vista, con las cuadrillas en orden.
- `Rotations/RotationDaysTests` (5 casos):
  - RN-042 CA1: la cuadrilla B, con desfase 7, el 8-ene-2027 está en el índice 14. Es la primera noche: de 22:00 en la Ciudad de México (04:00Z del 9-ene), nocturna.
  - Las cuadrillas A y C, y una fecha antes del ancla.
  - RN-041: de los descansos de una semana, el primero es `RestDay` y el otro `NonWorkingDay`, con el `weekly_rest_days_per_6_worked` vigente.
  - Los festivos sobre un turno, un día libre y el descanso.
  - Los argumentos que se rechazan.
- `Assignments/AssignmentRulesTests` (2 casos nuevos y 1 renombrado): `A_template_or_a_rotation_is_required`, `A_rotation_is_assigned_with_the_code_of_one_of_its_crews_instead_of_a_template`, `The_list_filters_by_a_rotation_too_and_its_cursor_keeps_it`, y la vista con una rotación.
- `Schedules/SchedulingAuditTests` (2 casos): la cuadrilla como fila `crew.{clave}` de su rotación, y la validación con sus días, cada advertencia y quién las aceptó.
- `tests/Jornada.Modules.Attendance.Tests/Attendance/AttendanceDaysTests`: `An_assignment_of_a_rotation_is_Rotating_on_a_shift_and_on_a_rest_position`.
- `tests/Jornada.IntegrationTests/ShiftRotationEndpointsTests.cs` (6 pruebas, con Testcontainers; hoy fijo el 4-ene-2027):
  - `RN_042_…`: alta, réplica con la misma `Idempotency-Key`, lectura con `ETag`, lista, 428 sin `If-Match`, una cuadrilla nueva, 412 con el `ETag` viejo, 409 al quitar o cambiar una cuadrilla, 400 con un desfase ≥ N, inactivar, y 404 de un id que no existe.
  - `RN_047_…`: los 7 días seguidos se rechazan con el texto de RF-TUR-008 CA1 y sin guardar nada. Con `acceptWarnings`, se guarda con su advertencia. La asignación se rechaza y luego se acepta de nuevo. La bitácora tiene los campos, los días evaluados (del 4-ene al 5-mar y del 1-feb al 2-abr) y quién aceptó, y la cadena se verifica.
  - Los rechazos campo por campo de la rotación y de su asignación (versión que no existe, de plantilla sin horario o inactiva, o día sin tramos; rotación inactiva, cuadrilla que falta o que no existe), sin escribir nada.
  - Aislamiento (07 §2.4): A no lee, cambia, lista, asigna ni filtra por la rotación de B (404, nunca 403). Una versión de B en una posición no existe para A, sola o junto a una de A. La rotación de B queda igual.
  - `SEC_029_…`: una RH con alcance de un centro y el auditor leen la lista y la rotación, y los dos reciben 403 al crearla o cambiarla. Nómina y el trabajador reciben 403 al leer. Lo rechazado no escribe nada. La matriz completa de roles es la de TST-050.
  - `RF_TUR_003_CA1_…` (antes `RN_040_…`; 3f la renombra): el equipo de Ana sigue la cuadrilla B. `GetDayContextAsync` da la noche del 8-ene (RF-TUR-003 CA1) con la versión y la posición 14, la posición 15 el 9-ene, y el `RestDay` sin versión el 20-ene. Antes de la asignación, el día es sin horario.
- `ScheduleAssignmentEndpointsTests`: plantilla y rotación juntas responden 400 en `shiftRotationId` y `crewCode`, y `crewCode` con una plantilla, 400 en `crewCode`.
- TST-050 (`Tst050/OperationFixtures.cs` y `Tst050Tests.cs`): los cuatro `ShiftRotations_*` están en la matriz, y `ShiftRotations_Get` y `_Update` en SEC-003. Como un alta de asignación lleva una plantilla o una rotación y nunca las dos, la matriz manda cada cuerpo (`OtherBodies`) y busca los ids de B en cada uno. Las versiones de `positions` son JSON opaco para la matriz, así que el aislamiento de una versión de B lo prueba `ShiftRotationEndpointsTests`.
- Web: `Assignments.test.tsx` agrega "names the crew of an assignment of a rotation, which has no template (BLK-F2-003)"; los *fixtures* llevan el `id` de la versión.

**Sin RF en `tools/gates/implemented-rf.txt`:** RF-TUR-003 CA1 y RF-TUR-008 CA1 quedan cubiertos de punta a punta (`ShiftRotationEndpointsTests.RN_040_…`, hoy `RF_TUR_003_CA1_…`, y `RN_047_…`), pero ninguno de los dos RF está completo. RF-TUR-003 CA2 es la sobrescritura de 3f. RF-TUR-008 CA2 es la incidencia de trabajo en descanso (3j y BLK-F2-011). RF-TUR-010 CA1 (asignación masiva) y CA2 (periodo cerrado) están fuera del bloque (§1). Por eso las pruebas se nombran por su regla (`RN_040_…`, `RN_042_…`, `RN_047_…`) o `SEC_029_…`, y no `RF_TUR_…_CA…`. RF-TUR-003 puede entrar con 3f, cuando tenga sus dos CA. Así fue: 3f renombra la prueba de CA1 como `RF_TUR_003_CA1_…` y registra RF-TUR-003 (§8).

**Trazabilidad de 3e:**

| Origen | Código | Pruebas |
|---|---|---|
| RF-TUR-003; RN-042; 07 `/shift-rotations`; `SUPUESTO` 9, 51 a 53, 56 y 57; `PA-F2-003-4` | `ShiftRotationEndpoints`, `RotationRules`, `Create…`, `Update…`, `Get…` y `ListShiftRotationsHandler` | `RotationRulesTests` (30); `ShiftRotationEndpointsTests.RN_042_a_rotation_is_created_read_listed_and_given_new_crews_…`, `A_rotation_and_its_assignment_are_refused_field_by_field_…` |
| "Cada versión existe en el tenant y trabaja ese día"; `SUPUESTO` 50 | `RotationRules.VersionsAsync` y `Shifts` | `RotationRulesTests.A_shift_that_names_a_version_not_in_the_tenant_…`, `A_shift_is_a_day_with_segments_of_an_active_fixed_or_weekly_template_…`; `ShiftRotationEndpointsTests.A_rotation_and_its_assignment_are_refused_…`, `The_rotations_versions_and_crews_of_another_tenant_…` |
| RN-047 al guardar y asignar; RF-TUR-008 CA1; D14; `PA-F2-003-10`; `SUPUESTO` 11, 48 y 49 | `RotationRules.EvaluateAsync`, `AssignmentRules.RotationAsync` y `SchedulingAudit.Validation` | `ShiftRotationEndpointsTests.RN_047_a_rotation_with_seven_days_in_a_row_and_its_assignment_…`; `SchedulingAuditTests.The_validation_of_a_rotation_records_…` |
| RF-TUR-010 (rotaciones); 06 `CK_ScheduleAssignment_Schedule`; `SUPUESTO` 53 y 55 | `AssignmentRules.ScheduleErrors`, `RotationAsync`, `View` y la lista | `AssignmentRulesTests.A_template_or_a_rotation_is_required`, `A_rotation_is_assigned_with_the_code_…`, `The_list_filters_by_a_rotation_too_…`; `ScheduleAssignmentEndpointsTests` |
| RN-040 paso 2; RN-042 (RF-TUR-003 CA1); RN-041; RN-045; `SUPUESTO` 54 | `EffectiveSchedules.RotationsAsync` y `RotationDayAsync`, `EffectiveDays.Resolve` (rotación) | `RotationDaysTests` (5); `ShiftRotationEndpointsTests.RF_TUR_003_CA1_a_worker_whose_team_follows_crew_B_…` |
| 04 §2.2 `ScheduleKind`; `SUPUESTO` 60 | `ScheduleAssignmentOfDay`, `SchedulingQueries` y `AttendanceDays.ScheduleKind` | `AttendanceDaysTests.An_assignment_of_a_rotation_is_Rotating_…`; `ShiftRotationEndpointsTests.RF_TUR_003_CA1_…` |
| RF-ADM-017 | `SchedulingAudit.Actions.ShiftRotationCreated`, `ShiftRotationUpdated` y `Crew` | `SchedulingAuditTests.A_crew_is_a_row_of_the_history_of_its_rotation_by_its_code`; `ShiftRotationEndpointsTests.RN_047_…` (entradas y cadena) |
| SEC-002, SEC-003 (TST-050); 07 §2.4 | RLS y filtro de EF en cada lectura | `Tst050Tests` (SEC-003, `ShiftRotations_Get` y `_Update`); `ShiftRotationEndpointsTests.The_rotations_versions_and_crews_of_another_tenant_…` |
| SEC-029 (TST-050) | `RequiredPermissionMetadata`, `RotationRules.OutOfScope` | `Tst050Tests` (matriz de roles); `ShiftRotationEndpointsTests.SEC_029_…` |
| 07 §1.4 y §1.6 (K / E) | `RequireIdempotencyKey`, `ReturnsEntityTag` y `RequireIfMatch` | `ShiftRotationEndpointsTests.RN_042_…` (réplica, 428 y 412) |
| `SUPUESTO` 58 y 59 | `WorkScheduleVersionView.Id`; `AssignmentsPage.tsx` | `Schedules.test.tsx` y `Assignments.test.tsx` |
| MINOR 4909903078 de #405 (3g) | `WorkSchedules.HasFlex`: un `flex` nulo o vacío no hace flexible una definición, con la misma tolerancia que `ScheduleDefinitionJson` | `WorkScheduleEndpointsTests.A_version_of_a_template_of_days_takes_a_null_or_empty_flex_as_its_template_does` |

**Rebase sobre #405 (3g, `9dad8a3`):** 3g y 3e tocaban la evaluación por periodos de `ScheduleRules` y el día efectivo. Se conservan de 3e `Horizon`, `PeriodsAsync` (nulo cuando falta un valor del catálogo) y `CatalogueGap`, y de 3g `LimitsAsync`, la evaluación de una versión flexible y la rama flexible de `EffectiveSchedules`, que ahora lee los festivos del día una sola vez, antes de la rama de rotación. Tras el rebase: `dotnet build Jornada.slnx -warnaserror` sin advertencias; Scheduling 570 de 570, Attendance 362 de 362, Api 307 de 307 (con la comparación de `openapi/v1.json`) y Architecture 225 de 225; integración con `--filter-class` de `ShiftRotation*`, `WorkSchedule*`, `DayContext*`, `EffectiveSchedule*`, `WorkdayEndToEnd*`, `Tst050*` y `ScheduleAssignment*`, 64 de 64; `pnpm --filter @jornada/api-client generate` sin diferencias; `pnpm --filter @jornada/web typecheck` sin errores; `vitest run src/pages/schedules`, 50 de 50.

**Comandos y resultados (14-dic-2026, sobre `main` con #400; Docker disponible en local):**

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores. Regenera `openapi/v1.json`. |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 556 de 556 (0 fallidas, 0 omitidas). |
| `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 353 de 353. |
| `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build` | 307 de 307, incluida la comparación con `openapi/v1.json`. |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 225 de 225. |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` | 42 de 42. |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build` con `--filter-class` de `ShiftRotationEndpointsTests` | 6 de 6. |
| Lo mismo con `ScheduleAssignmentEndpointsTests`, `DayContextTests`, `EffectiveScheduleTests`, `WorkScheduleEndpointsTests`, `ShiftRotationSchemaTests`, `MigrationsModelTests` y `RlsCoverageTests` | 54 de 54. |
| Lo mismo con `--filter-namespace Jornada.IntegrationTests.Tst050` | 6 de 6. |
| `dotnet ef migrations has-pending-model-changes --context SchedulingDbContext --project src/Modules/Scheduling/Jornada.Modules.Scheduling --startup-project tests/Jornada.IntegrationTests -c Release --no-build` | "No changes have been made to the model since the last migration." |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 27 `.cs` nuevos o cambiados | Sin cambios. |
| `pnpm install --frozen-lockfile` y `pnpm --filter @jornada/api-client generate` | El cliente generado es el de este PR. |
| `pnpm --filter @jornada/api-client typecheck`, `pnpm --filter @jornada/web typecheck` y `pnpm --filter @jornada/i18n typecheck` | Sin errores. |
| `pnpm exec vitest run` en `apps/web` | 60 archivos, 1,161 de 1,161. |
| `pnpm --filter @jornada/i18n test` y `pnpm --filter @jornada/i18n lint` | 12 de 12; sin avisos. |
| `pnpm exec eslint` y `pnpm exec prettier --check` sobre `apps/web/src/pages/schedules`, `es-MX.ts` y este documento | Sin avisos ni cambios. |
| `python3 tools/check_rf_tests.py`, `tools/check_sec_tests.py`, `tools/check_banned_packages.py` y `.github/scripts/check-pins.py` | Pasan: TST-090 y TST-093 se cumplen, sin paquetes prohibidos. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: no hay migraciones. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Rotaciones de turnos y su asignación por API (3e)"` | Pasa: un commit `feat(BLK-F2-003)`. |

## 8. Sobrescrituras por fecha (parte 3f)

Es la API de las sobrescrituras de turno por fecha y su lugar en el día efectivo: RN-040 paso 1 ("sobrescritura de turno de `d` (cambio de turno autorizado)"), que va antes que la asignación de una plantilla o de una rotación (RN-042: "Las sobrescrituras por fecha prevalecen"). Escribe la tabla `sched.ShiftOverride` de 3d y usa el núcleo de 3a (la forma de una posición) y de 3b (RN-047 y `ScheduleActions`). Va sobre 3e (#406, ya en `main`): usa su lectura de versiones y su día efectivo con rotación. No hay migración, trabajo ni paquete nuevo. De las plantillas flexibles (3g) solo toca su día efectivo: una sobrescritura también reemplaza un día flexible. No toca las distribuciones (3h), los menores (3i), las banderas (3j) ni la web (3m), salvo el MINOR de #406 en la web. Sus `SUPUESTO` son del 61 al 75 (§13) y sus preguntas nuevas son `PA-F2-003-16` y `PA-F2-003-17` (§14).

| Qué | Dónde | Cómo |
|---|---|---|
| Rutas (07 API-Admin-Policies, "MGR, HR", K; RF-TUR-003 CA2) | `Scheduling/Overrides/ShiftOverrideEndpoints.cs`, `ShiftOverrides.cs` y `OverrideContracts.cs` | `GET /employees/{employeeId}/shift-overrides` pide el permiso nuevo `ShiftOverride.View`. `POST` pide `ShiftOverride.Manage` y `Idempotency-Key` (428 sin ella), y responde 201 con `Location` a la lista de ese día. El trabajador debe estar en el alcance de quien llama: uno fuera del alcance es 404, igual que uno de otro tenant o que no existe (07 §1.3 y §2.2; `SUPUESTO` 67). |
| Permisos (matriz versión 9) | `SharedKernel/Authorization/Permissions.cs` y `PermissionMatrix.cs` | `ShiftOverride.View`: jefe (su equipo), RH, administrador, auditor y soporte. `ShiftOverride.Manage`: jefe (su equipo), RH y administrador. La fila de la ruta en 07 dice "MGR, HR", pero 07 §2.3 no da API-Admin-Policies al jefe (§16, hueco 37). |
| Cuerpo y forma | `OverrideRules.Errors`, `ShiftOverrideDraft` y `Domain/ShiftOverrideJson.cs` | Lleva `workdayDate` (`AAAA-MM-DD`), `definition`, `isHolidayWorkDesignation`, `reason` y `acceptWarnings`. `definition` es `"Rest"` o `{"workScheduleVersionId","day"}`, la forma de una posición de 3a (`SUPUESTO` 61). `reason` lleva de 1 a 200 caracteres sin caracteres de control, y se guarda recortado. Un campo desconocido es 400, también `approvedByUserId` (`SUPUESTO` 72). Todos los errores salen juntos, por ruta (`definition.workScheduleVersionId`, `definition.day`). La base guarda la forma canónica. |
| La versión existe en el tenant y trabaja ese día (`SUPUESTO` 62) | `OverrideRules.ShiftAsync`, con `RotationRules.VersionsAsync` de 3e | Una versión que no existe, o que es de otro tenant, es 404. Una de plantilla `Unscheduled` o `Flexible`, o inactiva, es 400 en `definition.workScheduleVersionId`. Un día sin tramos es 400 en `definition.day`. |
| El día del trabajador (`SUPUESTO` 65) | `CreateShiftOverrideHandler` | El día debe tener relación laboral y adscripción vigentes, que es lo que da un día a RN-040; si no, es 400 en `workdayDate`. Puede ser pasado, pero un día ya calculado no se recalcula solo (`SUPUESTO` 69). |
| Una por día (`PA-F2-003-5`; `SUPUESTO` 68) | `OverrideRules.Exists` | Un segundo `POST` del mismo día es 409 `DuplicateShiftOverride`. Se revisa antes de escribir, y por la llave única cuando llegan dos a la vez. No hay `PUT` ni `DELETE`. |
| Festivo designado (art. 75; RN-041 `DesignatedToWork`; `SUPUESTO` 64) | `CreateShiftOverrideHandler` y `EffectiveDays.Override` | `isHolidayWorkDesignation: true` va solo con un turno y en un día de descanso obligatorio del trabajador: los festivos del día efectivo, nacionales y de su calendario. Un turno en un festivo la necesita. Los tres errores son 400 en `isHolidayWorkDesignation`. |
| RN-047 al sobrescribir (`SUPUESTO` 66 y 75; D14) | `ScheduleWarnings.OfOverride` y `ScheduleActions.Decide` | Usa los valores legales del día. En el día revisa los art. 61 y 63. En su semana de calendario revisa los art. 59 y 69, solo si la sobrescritura la empeora. También advierte por el art. 69 si el día, programado solo por la sobrescritura, hace más de 7 − `weekly_rest_days_per_6_worked` días programados seguidos. Todo advierte: sin `acceptWarnings: true` responde 400 `ScheduleWarningsNotAccepted` y no guarda nada. Con él, la respuesta trae `warnings`, cada una desde la fecha del cambio. |
| Día efectivo (RN-040 paso 1; RN-042; RN-041) | `Schedules/EffectiveSchedules.cs` (`OverridesAsync` y `OverrideAsync`) y `Domain/EffectiveDay.cs` (`DayOverride` y `EffectiveDays.Override`) | Los pasos 2 y 3 no cambian. Después, cada día con sobrescritura toma su turno en la fecha y la zona del trabajador, con su clasificación del art. 60, o descanso. La asignación que reemplaza queda en `Schedule`. Un descanso deja el `RestDay` como está y convierte cualquier otro día en `NonWorkingDay`, o en `Holiday` si hay festivo. Un turno en el `RestDay` lo deja `RestDay`, con el turno programado (`SUPUESTO` 63). Un turno en un festivo sin designación no programa nada. En un día de una plantilla flexible, la sobrescritura reemplaza también la banda: el día queda sin `Flexible`, así que un descanso no programa nada y un turno solo programa sus horas. |
| `GetDayContextAsync` y el hecho diario (`SUPUESTO` 70 y 71) | `Scheduling.Contracts/DayContext.cs`, `SchedulingQueries.cs`, `Attendance/AttendanceDays.cs`, `AttendanceQueries.cs` y `Workdays/WorkdayInputsReader.cs` | `ScheduleOfDay` agrega `Override` (`ShiftOverrideOfDay`) y los valores calculados `WorkScheduleId` y `VersionId`, que son los de la sobrescritura si la hay. Con sobrescritura, `Unscheduled` es falso. Attendance lee `WorkScheduleId` y `VersionId` del día, y da `ScheduleKind = Fixed`, o `Rotating` si la asignación es de una rotación. |
| Bitácora (RF-ADM-017; `SUPUESTO` 74) | `SchedulingAudit.Actions.ShiftOverrideCreated` | Deja una entrada encadenada por alta. Lleva los campos que decidió 3d (`employeeId`, `workdayDate`, `definition`, `isHolidayWorkDesignation`, y `reason` solo como resumen), más `validationResult` (el día evaluado y cada advertencia) y, si hubo advertencias, `acceptedWarningsByUserId`. |
| Lista (07 §1.5; `SUPUESTO` 73) | `ListShiftOverridesHandler` | Va por fecha y después por id. `from` y `to` son opcionales e incluyentes; `to` antes de `from` es 400. `limit` va de 1 a 200, con `nextCursor`, que guarda el trabajador y el rango. Da `warnings: null`. |
| OpenAPI y cliente | `openapi/v1.json` y `packages/api-client/src/generated/**` | Se regeneran con el build y con `pnpm --filter @jornada/api-client generate`. Incluyen `ShiftOverrides_List` y `ShiftOverrides_Create`, con `ShiftOverrideDraft`, `ShiftOverrideView` y `ShiftOverridePage`. |
| Sin evento (`SUPUESTO` 69) | — | 07 §5.2 no tiene evento de sobrescritura, y `ScheduleAssignmentChangedV1` todavía no tiene consumidor (ADR-IMP-008). La sobrescritura no pone su día en `att.RecalcQueue`: una jornada ya calculada toma el turno nuevo cuando otra causa la recalcula, igual que hoy con un cambio de asignación (§16, hueco 39). |

**Cómo se sigue `PA-F2-003-5`:** con su elección conservadora. No hay `PUT` ni `DELETE`, y un segundo `POST` del mismo día es 409 `DuplicateShiftOverride`, con un mensaje que dice dónde consultar la que ya existe. Deshacerla o reemplazarla espera la respuesta del dueño.

**Rebase sobre #406 (3e, `0623c05`, que ya incluía #405 de 3g), y después sobre `main` con #406 (`5d8db87`) y #407 (`d78b7a1`), sin conflictos:** 3f se escribió sobre la 3e anterior (`cf769e3`), sin 3g. Los conflictos fueron de comentarios en `DayContext.cs` y `EffectiveDay.cs`, y en `SchedulingQueries.cs`, donde se conserva `Hours(day)` de 3g con el `Override` de 3f. Esta parte pasa a ser §8, sus `SUPUESTO` del 49 al 62 son ahora del 61 al 74, sus preguntas `PA-F2-003-15` y `16` son `PA-F2-003-16` y `17`, y sus huecos del 29 al 36 son del 36 al 43; sus referencias a los `SUPUESTO` y la pregunta de 3e usan los números nuevos (48 a 60 y `PA-F2-003-15`). Además, el rebase expone una interacción con los días flexibles de 3g, que 3f no conocía:

- `EffectiveDays.Override` hacía `day with { … }` sin limpiar `Flexible`. Un descanso en un día flexible lo dejaba con su banda, y `SchedulingQueries.Hours` daba horas flexibles en un día de descanso; un turno dejaba una banda vieja junto a su turno. Ahora las dos ramas dejan `Flexible` nulo.
- `ScheduleWarnings.OfOverride` solo leía `Scheduled`: la suma de la semana (art. 59), los `RestDay` sin turno y los días programados seguidos (art. 69) contaban un día flexible como no programado. Ahora usan `EffectiveDay.IsProgrammed` y `EffectiveDay.ProgrammedTime` (`S_d` de un día fijo o flexible), y la racha del art. 69 solo advierte si el día no estaba programado antes del cambio, tampoco por una banda (`SUPUESTO` 75).
- Lo demás ya era coherente: una sobrescritura en un día que rige una plantilla flexible se permite, y su turno es de una versión `Fixed` o `WeeklyVariable` (`SUPUESTO` 62, como `SUPUESTO` 50 de 3e). Attendance lee las horas de `SchedulingQueries.Hours`, y el día es `Fixed` (`SUPUESTO` 70).

**MINOR 4910469204 y 4910472283 de #406 (3e), en este PR:**

- `apps/web/src/pages/schedules/EndAssignmentPage.tsx`: la confirmación de "Terminar" de una asignación de rotación decía "Plantilla no disponible". Ahora nombra su cuadrilla ("Rotación, cuadrilla B"), con la misma rama que la lista de asignaciones (`SUPUESTO` 59). Prueba: `Assignments.test.tsx`, "names the crew of an assignment of a rotation in its confirmation (MINOR of #406)".
- `WorkScheduleEndpointsTests.A_version_of_a_template_of_days_takes_a_null_or_empty_flex_as_its_template_does` afirma la clave del rechazo, no solo el 400. La clave es `definition.days` y no `definition.flex`, como sugería la revisión: un `flex` con contenido hace flexible la versión (`HasFlex`, el MINOR de #405), y el lector de un horario flexible rechaza sus tramos por día. Si `HasFlex` dejara de tomar ese `flex` como flexible, el rechazo saldría en `definition.flex`, así que esa es la clave que distingue la rama.

**Pruebas** (59 casos nuevos en Scheduling, que pasa de 570 a 629; 1 en Attendance, que pasa de 362 a 363; 7 pruebas de integración nuevas, 1 renombrada, 1 ajustada y TST-050 con las dos operaciones nuevas; 1 de la web):

- `tests/Jornada.Modules.Scheduling.Tests/ShiftOverrides/OverrideDaysTests` (12 casos):
  - RN-040 paso 1: la sobrescritura gana al día de la plantilla (el turno de noche en vez de 09:00 a 18:00, con la asignación que reemplaza) y a la posición de una rotación (descanso en un turno y turno en el descanso).
  - RN-041: el descanso deja el `RestDay` y convierte el `Workday` y el `NonWorkingDay` en `NonWorkingDay`, y el festivo sigue festivo. Un turno en un día libre es `Workday`, y en el `RestDay` sigue `RestDay` con el turno.
  - Art. 75: el festivo designado se programa y se marca `DesignatedToWork`; sin designación no programa nada; la designación en un `RestDay` con festivo lo deja `RestDay`.
  - RN-044: una sobrescritura programa un día de quien no tiene horario.
  - Los argumentos que se rechazan.
- `ShiftOverrides/OverrideWarningsTests` (11 casos):
  - Art. 61 con el máximo de su tipo y el de los valores legales.
  - Art. 63 con y sin el descanso mínimo.
  - Art. 59: un turno el sábado 9-ene lleva la semana del 4-ene-2027 a 48 h, sobre las 46 h de 2027 (TST-016). En una semana que ya excedía, solo cuenta lo que agrega.
  - Art. 69: la semana sin `RestDay`, 7 días programados seguidos a través de dos semanas y los días de descanso de los valores legales.
  - Sin advertencias: un descanso, un turno dentro de los límites y quien no tiene horario.
  - El festivo designado se evalúa como día programado, y los días alrededor deben tener el del cambio.
- `ShiftOverrides/OverrideFlexibleDaysTests` (5 casos; el rebase sobre 3g):
  - RN-040 y RN-041: un descanso en un día flexible lo deja `NonWorkingDay` sin `Scheduled`, sin `Flexible` y sin horas para los otros módulos. Un turno en él programa solo sus horas, con su clasificación y sin banda.
  - Art. 59: un turno de 8 h el sábado 9-ene lleva a 48 h una semana flexible de 40 h; contando los días flexibles como nada, serían 8 h. Con objetivo semanal de 30 h, `S_d = L_d` también da 48 h (`SUPUESTO` 75).
  - Art. 69: los cinco días de la banda cuentan en los 7 días programados seguidos, y un turno en un día que la banda ya programaba no agrega días a la racha.
  - Art. 59: un descanso en un día flexible saca sus horas de la semana.
- `ShiftOverrides/OverrideRulesTests` (31 casos): la forma del cuerpo campo por campo y todos los errores juntos; los filtros de la lista y su cursor, que es del trabajador y del rango; y la lectura, la forma canónica y la fila rota de `DefinitionJson`.
- `tests/Jornada.Modules.Attendance.Tests/Attendance/AttendanceDaysTests`: `RN_040_a_day_with_a_change_of_shift_is_Fixed_…`, con `WorkScheduleId`, `VersionId` y `Unscheduled` del contrato.
- `tests/Jornada.SharedKernel.Tests/PermissionMatrixTranscriptionTests`: la fila de las sobrescrituras y su celda de `ShiftOverride.Manage`.
- `tests/Jornada.IntegrationTests/ShiftOverrideEndpointsTests.cs` (7 pruebas, con Testcontainers; hoy fijo el 4-ene-2027):
  - `RF_TUR_003_CA2_…`: RH sobrescribe el miércoles 6-ene de Ana con el turno de noche de otra plantilla. Comprueba la réplica con la misma `Idempotency-Key` y que `GetDayContextAsync` dé el turno de noche con la asignación que reemplaza. El 5 y el 7 siguen con su plantilla, y la lista lo trae. La bitácora tiene una entrada con su autor, sus campos y el motivo solo como resumen, y la cadena se verifica.
  - `RN_040_…`: el equipo de Ana sigue una rotación. El descanso del martes 5-ene da `NonWorkingDay` con la posición que reemplaza, y el miércoles sigue igual. Un segundo cambio del día, turno o descanso, es 409 `DuplicateShiftOverride` y el primero queda.
  - `RN_041_…`: un turno el 1-ene sin designación, la designación en un día que no es festivo y la designación con descanso son 400. Con designación, el 1-ene es `Holiday`, `DesignatedToWork` y programado. El descanso del 1-feb lo deja festivo.
  - `RN_047_…`: el turno del sábado 9-ene lleva la semana a 48 h, sobre las 46 h de 2027, y se rechaza con el texto del art. 59, sin guardar. Con `acceptWarnings` se guarda con su advertencia desde el 9-ene. La lista da `warnings: null`, y la bitácora guarda `validationResult` y quién aceptó, sin el motivo en claro.
  - `SEC_029_…`: Mara, jefa de Ana, crea y lee las de Ana, y Bruno no existe para ella (404 al leer y al crear). RH del centro crea las de Bruno y lee las de Ana; RH de otro centro recibe 404. El auditor lee y recibe 403 al crear, y nómina y el trabajador reciben 403. Lo rechazado no escribe nada.
  - `SEC_003_…`: un trabajador de B y una versión de B no existen para A (404), y B queda sin sobrescrituras.
  - Los rechazos campo por campo, de la versión (inexistente, sin horario, inactiva o sin tramos ese día), del día antes del alta y sin `Idempotency-Key`, sin escribir nada. Después, la lista por fecha en páginas, por rango y con el cursor de otro rango o de otro trabajador (400).
- `ShiftRotationEndpointsTests`: `RN_040_a_worker_whose_team_follows_crew_B_…` de 3e se renombra `RF_TUR_003_CA1_…`, sin otro cambio.
- `WorkScheduleEndpointsTests` (MINOR 4910472283 de #406): la clave `definition.days` del rechazo de una versión de días con un `flex` con contenido.
- Web (MINOR 4910469204 de #406): `Assignments.test.tsx` abre "Terminar" de una asignación de rotación y ve su cuadrilla en la confirmación.
- TST-050 (`Tst050/OperationFixtures.cs` y `Tst050Tests.cs`): `ShiftOverrides_List` y `ShiftOverrides_Create` entran en la matriz de roles y en SEC-003. Cada alta es un descanso en un día propio desde el 1-mar-2027. La versión de `definition` es JSON opaco para la matriz, así que el aislamiento de una versión de B lo prueba `ShiftOverrideEndpointsTests`.

**RF-TUR-003 en `tools/gates/implemented-rf.txt`:** CA1 (3e, `ShiftRotationEndpointsTests.RF_TUR_003_CA1_…`) y CA2 (`ShiftOverrideEndpointsTests.RF_TUR_003_CA2_…`) quedan cubiertos de punta a punta, así que el RF se registra con `BLK-F2-003`. Lo que queda fuera no es un CA: quién autoriza cuando no es el autor (`ApprovedByUserId`, `PA-F2-003-16`) y deshacer o reemplazar una sobrescritura (`PA-F2-003-5`). Las demás pruebas se nombran por su regla (`RN_040_…`, `RN_041_…`, `RN_047_…`) o `SEC_…`. RF-TUR-008 sigue sin registrar: su CA2 es de 3j.

**Trazabilidad de 3f:**

| Origen | Código | Pruebas |
|---|---|---|
| RF-TUR-003 CA2; 07 `/employees/{employeeId}/shift-overrides`; `SUPUESTO` 61, 68, 72 y 73; `PA-F2-003-5` | `ShiftOverrideEndpoints`, `OverrideRules`, `CreateShiftOverrideHandler` y `ListShiftOverridesHandler` | `OverrideRulesTests` (31); `ShiftOverrideEndpointsTests.RF_TUR_003_CA2_…`, `RN_040_…` (409), `A_change_is_refused_field_by_field_…` |
| RN-040 paso 1; RN-042 ("las sobrescrituras por fecha prevalecen"); RN-041; `SUPUESTO` 63 y 71 | `EffectiveDays.Override`, `EffectiveSchedules.OverridesAsync` y `SchedulingQueries.Schedule` | `OverrideDaysTests` (12); `ShiftOverrideEndpointsTests.RF_TUR_003_CA2_…` y `RN_040_…` |
| Art. 75; RN-041 `DesignatedToWork`; NRM-036; `SUPUESTO` 64 | `CreateShiftOverrideHandler` y `EffectiveDays.Override` | `OverrideDaysTests.RN_041_a_change_that_designates_a_holiday_…`; `ShiftOverrideEndpointsTests.RN_041_…` |
| RN-047 al sobrescribir; D14; `SUPUESTO` 66 y 74; `PA-F2-003-15` | `ScheduleWarnings.OfOverride`, `ScheduleActions.Decide` y `SchedulingAudit.Validation` | `OverrideWarningsTests` (11); `ShiftOverrideEndpointsTests.RN_047_…` |
| "La versión existe en el tenant y trabaja ese día"; `SUPUESTO` 62 y 65 | `OverrideRules.ShiftAsync` y `CreateShiftOverrideHandler` | `ShiftOverrideEndpointsTests.A_change_is_refused_…` y `SEC_003_…` |
| 04 §2.2 `ScheduleKind` y `ScheduleTemplateId`; `SUPUESTO` 70 y 71 | `ScheduleOfDay`, `AttendanceDays.ScheduleKind`, `AttendanceQueries` y `WorkdayInputsReader` | `AttendanceDaysTests.RN_040_a_day_with_a_change_of_shift_…` |
| RF-ADM-017; `SUPUESTO` 35 | `SchedulingAudit.Actions.ShiftOverrideCreated` | `ShiftOverrideEndpointsTests.RF_TUR_003_CA2_…` y `RN_047_…` (entrada, resumen del motivo y cadena) |
| SEC-002, SEC-003 (TST-050); 07 §2.4 | RLS y filtro de EF en cada lectura | `Tst050Tests` (SEC-003, `ShiftOverrides_List` y `_Create`); `ShiftOverrideEndpointsTests.SEC_003_…` |
| SEC-029 (TST-050); 07 §2.2; `SUPUESTO` 67 | `Permissions.ShiftOverrideView` y `ShiftOverrideManage`, `PermissionMatrix` (versión 9) y `OverrideRules.EmployeeErrorAsync` | `Tst050Tests` (matriz de roles); `PermissionMatrixTranscriptionTests`; `ShiftOverrideEndpointsTests.SEC_029_…` |
| 07 §1.4 (K) | `RequireIdempotencyKey` | `ShiftOverrideEndpointsTests.RF_TUR_003_CA2_…` (réplica) y `A_change_is_refused_…` (428) |
| RN-040 paso 1 sobre RN-043 (día flexible de 3g); RN-047; `SUPUESTO` 75 | `EffectiveDays.Override`, `EffectiveDay.IsProgrammed` y `ProgrammedTime`, `ScheduleWarnings.OfOverride` | `OverrideFlexibleDaysTests` (5) |
| MINOR 4910469204 y 4910472283 de #406 (3e); `SUPUESTO` 59 | `EndAssignmentPage.tsx` (`EndForm`) | `Assignments.test.tsx`; `WorkScheduleEndpointsTests.A_version_of_a_template_of_days_takes_a_null_or_empty_flex_…` |

**Comandos y resultados (14-dic-2026; Docker disponible en local).** Primero sobre #406 (`0623c05`); después del rebase sobre `main` con #406 (`5d8db87`) y #407 (`d78b7a1`), se repiten el build, las pruebas unitarias, de API y de arquitectura, y parte de la integración:

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores, sobre `0623c05` y sobre `d78b7a1`. `openapi/v1.json` no cambia. |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 629 de 629 (0 fallidas, 0 omitidas); 59 en `ShiftOverrides/`. |
| `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 363 de 363. |
| `dotnet test --project tests/Jornada.SharedKernel.Tests -c Release --no-build` | 420 de 420, con la transcripción de la matriz. |
| `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build` | 309 de 309 sobre `d78b7a1` (307 sobre `0623c05`), incluidas la comparación con `openapi/v1.json` y `PersonalDataInventoryGateTests` de #407: 3f no agrega tablas, y `sched.ShiftOverride` ya está clasificada. |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 230 de 230 sobre `d78b7a1` (225 sobre `0623c05`). |
| `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build` y `tests/Jornada.Modules.Compliance.Tests` | 42 de 42 y 414 de 414. |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build` con `--filter-class` de `*ShiftOverride*`, `*ShiftRotation*`, `*WorkSchedule*`, `*DayContext*`, `*EffectiveSchedule*`, `*ScheduleAssignment*`, `*MigrationsModel*` y `*RlsCoverage*`, sobre `0623c05` | 69 pruebas: 68 a la primera. La otra era la aserción nueva de `WorkScheduleEndpointsTests` (MINOR 4910472283 de #406) con `definition.flex`; con `definition.days`, la clase pasa 10 de 10. |
| Lo mismo con `*WorkdayEndToEnd*`, `*RecalculateWorkday*` y `*ReportingDailyFact*` | 36 de 36. |
| Lo mismo con `--filter-namespace Jornada.IntegrationTests.Tst050` | 6 de 6, sobre `0623c05` y sobre `d78b7a1`. |
| Sobre `d78b7a1`, `*ShiftOverride*`, `*WorkScheduleEndpoints*`, `*ShiftRotationEndpoints*`, `*RlsCoverage*` y `*MigrationsModel*` | 46 de 46. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 31 `.cs` nuevos o cambiados | Sin cambios. |
| `pnpm install --frozen-lockfile` y `pnpm --filter @jornada/api-client generate` | Sin cambios en `git status`: el cliente generado es el de este PR. |
| `pnpm --filter @jornada/api-client typecheck` y `pnpm --filter @jornada/web typecheck` | Sin errores. |
| `pnpm --filter @jornada/web exec vitest run src/pages/schedules` | 2 archivos, 51 de 51. |
| `eslint` y `prettier --check` sobre `EndAssignmentPage.tsx` y `Assignments.test.tsx` | Sin avisos ni cambios. Este documento está fuera de la lista de Prettier (`.prettierignore`). |
| `python3 tools/check_rf_tests.py` | "RF-TUR-003: 2/2 CA con prueba nombrada." TST-090 se cumple para 25 RF. |
| `python3 tools/check_sec_tests.py`, `tools/check_banned_packages.py` y `.github/scripts/check-pins.py` | Pasan: TST-093 se cumple para 24 requisitos, sin paquetes prohibidos. |
| `python3 tools/check_expand_contract.py --base d78b7a1 --head HEAD` | Pasa: no hay migraciones. |
| `python3 tools/check_conventional_commits.py --base d78b7a1 --head HEAD --pr-title "[BLK-F2-003] Sobrescrituras de horario por fecha (3f)"` | Pasa: un commit `feat(BLK-F2-003)`. |

## 9. Menores al programar y en el cálculo (parte 3i)

Es el `block` de la última fila de RN-047 (nivel F): un cambio de horario que programa a un trabajador menor de 18 lo que prohíben los art. 177 y 178 de la LFT no se guarda, ni con `acceptWarnings`. También es la edad real en el cálculo de la jornada (RN-051 y RN-046). Usa las reglas puras de 3b (`MinorScheduleRules` y `ScheduleActions`), el día efectivo de 3e, 3f y 3g, y una consulta nueva y estrecha de Organization. No hay migración, tabla, evento, trabajo ni paquete nuevo. Sus `SUPUESTO` son del 76 al 84 (§13), sus preguntas nuevas son `PA-F2-003-18` y `PA-F2-003-19` (§14) y sus huecos son del 44 al 49 (§16).

| Qué | Dónde | Cómo |
|---|---|---|
| Consulta de menores (RN-051; D36; 08 §3; `SUPUESTO` 78 y 79) | `Organization.Contracts/MinorWorkers.cs` (`IMinorWorkers`, `WorkerReach` y `MinorWorker`) y `Organization/Employees/MinorWorkerQueries.cs` | `ListAsync(nivel, destino, fechas)` da los trabajadores que el nivel alcanza en alguna de las fechas en que tienen menos de 18: el trabajador; los miembros de un grupo de políticas o de un equipo y los adscritos a un centro, en las fechas de su membresía o adscripción; y los de una relación laboral con la razón social, o con cualquiera del tenant, del alta a la baja. De cada uno da solo su id y sus dos fechas. Lee con RLS y el filtro de EF del tenant de la petición. Es una interfaz aparte, como `IReportStructure`, así que `IOrganizationQueries` no cambia. Scheduling y Attendance ya consumen `Organization.Contracts`, así que la lista blanca de contratos (R6) tampoco cambia. |
| Asignación de una plantilla o de una rotación, a cualquier nivel (`SUPUESTO` 76 a 78 y 82) | `CreateScheduleAssignmentHandler` y `Schedules/MinorChecks.AssignmentAsync` | Después de escribir la asignación en la transacción del comando, lee los menores que alcanza su destino en los días evaluados. De cada uno lee el horario efectivo, que ya incluye la asignación. Si en un día que la asignación rige programa lo prohibido, responde 422 `ScheduleViolatesLaw` y la transacción se revierte: no quedan la fila, el evento `ScheduleAssignmentChangedV1` ni la entrada de bitácora. Un día lo rige la asignación cuando no hay sobrescritura ni otra asignación más específica (RN-040). |
| Versión nueva de una plantilla (`SUPUESTO` 76 a 78 y 82) | `AddWorkScheduleVersionHandler` y `MinorChecks.VersionAsync` | Igual, con los menores de cada asignación de la plantilla vigente en los días evaluados desde `validFrom`. Rige los días cuya versión efectiva es la nueva. El 422 revierte también el cierre de la versión anterior (su `ValidTo`). |
| Sobrescritura (`SUPUESTO` 76 y 82) | `CreateShiftOverrideHandler` y `MinorChecks.OverrideAsync` | Revisa antes de las advertencias de RN-047. Toma los días de ±6 que ya lee 3f, con el día cambiado todavía sin guardar, y revisa ese día y su semana. Domingo, festivo designado (art. 75), `S_d > L_d`, semana sobre el máximo y, si tiene menos de 16, más de `minors_u16_daily_max_hours` o periodos sin reposo, son 422 aunque traiga `acceptWarnings: true`. |
| Qué se le cobra a un cambio (`SUPUESTO` 76 y 80) | `Domain/MinorProgramming.cs` y `Domain/MinorScheduleRules.cs` | `Decide` corre `MinorScheduleRules.Of` sobre los días leídos y bloquea solo lo que cae en un día que el cambio rige, o en la semana de ese día para el máximo semanal. Lo que otro horario ya programaba en otros días no se le cobra. Un día flexible entra como un tramo desde el inicio de la banda que dura su `S_d`. Con `ScheduledDay.LatestEnd` (nuevo), `DatesTouched` cuenta también el domingo o el festivo al que llega la última entrada posible. |
| Mensaje (08 §3; D36; `SUPUESTO` 81) | `MinorChecks.Refusal` y `ScheduleVocabulary.ScheduleViolatesLaw` | 422 con el código de 07 §1.3 y un texto que nombra las reglas, cada una una vez: "trabajo en domingo (art. 178)", "trabajo en un día de descanso obligatorio (art. 178)", "horas extra (art. 178)", "una jornada más larga que la máxima de su edad (art. 177)" y "periodos de trabajo sin el reposo que exige su edad (art. 177)". No nombra al trabajador, sus fechas ni los días. |
| Valores legales (AI-01 §4, invariante 7) | `MinorChecks.PeriodsAsync` y `LegalValues.MinorKeys` | Los límites salen del catálogo vigente en cada día: `ScheduleRules.LimitKeys` y las claves `minors_*`, con un juego por cada versión del catálogo que entra en los días evaluados. Si el catálogo no tiene alguna, responde el 400 de siempre (`CatalogueGap`) en `validFrom` o `workdayDate`. |
| Edad en el cálculo de la jornada (RN-051 y RN-046; `SUPUESTO` 83) | `Attendance/Workdays/WorkdayInputsReader.cs` y `Domain/Workdays/WorkdayCalculator.cs` (`WorkdayDay.UnderEighteen`) | `UnderSixteen` y `UnderEighteen` salen de `IMinorWorkers` para la fecha de cada día. Antes, `UnderSixteen` era falso con el `SUPUESTO` de BLK-F1-017. `UnderSixteen` aplica el tope de RN-046 a `L_d`, que el motor ya tenía. `UnderEighteen` es el insumo de `MinorOvertime`, que clasifica BLK-F2-011; hoy no cambia ninguna cifra. |
| Día flexible de un menor de 16 (RN-043 y RN-046; reemplaza `SUPUESTO` 46) | `Schedules/EffectiveSchedules.cs` y `Domain/EffectiveDay.cs` (`EffectiveDays.Resolve` con `under16DailyMax`) | Con objetivo semanal, `S_d = min(L_d, minors_u16_daily_max_hours)` en los días en que el trabajador tiene menos de 16 (`SUPUESTO` 83). La edad se lee una vez por llamada, y solo si hay un día flexible. |
| OpenAPI y cliente | `openapi/v1.json` y `packages/api-client/src/generated/**` | `ScheduleAssignments_Create`, `WorkScheduleVersions_Create` y `ShiftOverrides_Create` declaran el 422 y lo describen. Se regeneran con el build y con `pnpm --filter @jornada/api-client generate`; en el cliente solo cambian comentarios. `ProducesProblem(422)` cambia la descripción del 422 de esas operaciones de "IdempotencyKeyReused…" a "Unprocessable Entity", como en las rutas que ya declaraban un 422 (§16, hueco 49). |
| Web | `NewAssignmentPage.tsx` y `packages/i18n/src/es-MX.ts` | El 422 `ScheduleViolatesLaw` al asignar muestra "Este horario no se puede asignar a ese destino", con la razón de los art. 177 y 178 y sin datos del trabajador. |

**Cómo se sigue `PA-F2-003-6`:** con su elección conservadora (§14). Se bloquea toda asignación, sobrescritura o versión que, para un menor alcanzado en la fecha, programe domingo o festivo, `S_d > L_d` o una semana sobre el máximo; y, si es menor de 16, más de `minors_u16_daily_max_hours` al día o periodos más largos que `minors_u16_max_period_hours` sin un reposo de `minors_u16_min_rest_hours`. Lo que se asigna a un grupo, un equipo, un centro, una razón social o al tenant se evalúa contra cada menor que alcanza. La plantilla o la rotación sola no bloquea: crearlas no programa a nadie, y una rotación no tiene versiones que cambien sus turnos (`SUPUESTO` 84).

**MINOR 4911532506 y 4911546141 de #408 (3f), en este PR:**

- `apps/web/src/pages/schedules/EndAssignmentPage.tsx` y `AssignmentsPage.tsx` (4911532506): al terminar una asignación de rotación, el aviso de la lista decía "Terminaste la asignación del horario . Su último día es el …", sin plantilla. Ahora nombra su cuadrilla ("Terminaste la asignación de la rotación, cuadrilla B. Su último día es el 31/03/2027."), como ya lo hacía la confirmación (`SUPUESTO` 59). Prueba: `Assignments.test.tsx`, "names the crew of an ended assignment of a rotation in the message of the list (MINOR of #408)".
- `ShiftOverrideEndpointsTests.A_change_is_refused_field_by_field_…` (4911546141): el rechazo del 31-dic-2025 en `workdayDate` sale por el hueco del catálogo (`ScheduleRules.CatalogueGap`) y nunca llegaba a la rama "sin relación laboral y adscripción vigentes". Ahora `ExpectInvalidAsync` puede afirmar el mensaje. El 31-dic-2025 afirma el mensaje del catálogo. Un caso nuevo afirma el de la relación laboral: una trabajadora contratada el 1-mar-2027, el martes 5-ene-2027, que el catálogo cubre.

**Pruebas** (7 casos nuevos en Scheduling, que pasa de 629 a 636; 4 en Organization, que pasa de 676 a 680; 2 en Attendance, que pasa de 363 a 365; 6 pruebas de integración nuevas, 1 ajustada y `WorkdayWorld` con un `IMinorWorkers` sin menores; 1 caso nuevo y 1 fila nueva en la web):

- `tests/Jornada.Modules.Scheduling.Tests/Minors/MinorProgrammingTests.cs` (7 casos):
  - Un cambio solo se bloquea por los días que rige y sus semanas: rigiendo el miércoles, el domingo de la semana no es suyo, pero el máximo semanal sí; rigiendo un día de la semana siguiente, nada de esta semana es suyo; a un adulto nunca se le bloquea.
  - Un festivo designado bloquea, y uno sin designación no programa nada.
  - Un día flexible entra desde el inicio de la banda con su `S_d`, y un menor de 16 lo tiene como periodo sin reposo. El domingo al que llega la última entrada posible también cuenta.
  - El tope de `S_d` de un menor de 16 con objetivo semanal.
  - El mensaje del 422 nombra las reglas, sin fechas.
  - `MinorChecks.PeriodsAsync` toma un juego de valores por cada versión del catálogo, y da nulo si falta alguno.
- `tests/Jornada.Modules.Organization.Tests/Employees/MinorReachTests.cs` (4 casos): `MinorReach.Select` da solo a quien es menor en alguna fecha en que el nivel lo alcanza, por id. Da `Age16Date` solo si está adelante, y nada de quien no tiene fechas.
- `tests/Jornada.Modules.Attendance.Tests/Workdays/WorkdayInputsReaderTests.cs` (2 casos): `RN_051_each_day_says_whether_the_worker_is_under_16_and_under_18_…` y `RN_046_the_daily_limit_of_a_worker_under_16_is_minors_u16_daily_max_hours_…` (`L_d` de 6 h).
- `tests/Jornada.IntegrationTests/MinorScheduleEndpointsTests.cs` (6 pruebas, con Testcontainers; hoy fijo el 4-ene-2027; Beto cumple 18 el 1-jun-2027):
  - `RN_047_a_template_that_programs_Sunday_…`: una plantilla de domingo asignada a Beto es 422 con el texto exacto, sin su nombre. No quedan la asignación, el evento ni la bitácora. La misma plantilla se asigna a Ana (adulta) y a Beto desde que cumple 18, y una plantilla lícita se le asigna mientras tiene 17.
  - `RN_047_a_template_or_a_rotation_assigned_to_a_group_…`: la plantilla de domingo al equipo de Beto, una rotación que trabaja el domingo (con `acceptWarnings`) al mismo equipo y la plantilla a todo el tenant son 422. Las dos se asignan a un equipo de adultos.
  - `RN_047_a_change_of_shift_on_Sunday_on_a_holiday_or_with_overtime_…`: con `acceptWarnings`, una sobrescritura de Beto el domingo 10-ene, el festivo del 1-feb designado y un turno de 9 h el 6-ene (CP-15, "jefe asigna 1 h extra") son 422, sin guardar nada. Un descanso suyo y el mismo domingo de Ana se guardan.
  - `RN_047_a_new_version_that_programs_Sunday_…`: la versión que agrega el domingo a la plantilla de Beto es 422, y la anterior sigue abierta, sin entrada de bitácora. La misma versión se agrega a la plantilla de Ana.
  - `RN_046_the_day_of_a_weekly_flexible_schedule_of_a_worker_under_16_…`: una plantilla flexible semanal no se asigna a Beto con 15 años (periodos de 6 h sin reposo). Con la asignación escrita antes de 3i, `GetDayContextAsync` da 6 h a su día, 8 h al de Ana, y 8 h al de Beto desde que cumple 16.
  - `A_worker_under_18_of_another_tenant_…`: con un menor en B, el trabajador y el equipo de B no existen para A (404). La plantilla de domingo se asigna a todo A, a su equipo y a su Beto adulto.
- `ShiftOverrideEndpointsTests` (MINOR 4911546141 de #408): ver arriba.
- Web (MINOR 4911532506 de #408 y el 422): `Assignments.test.tsx` termina una asignación de rotación y ve su cuadrilla en el aviso de la lista. Además, una fila nueva de `it.each`: el 422 `ScheduleViolatesLaw` muestra "Este horario no se puede asignar a ese destino".

Las pruebas no llevan `TST-015` ni `CP-15` en el nombre: TST-015 también pide la alerta alta y `MinorOvertime` de BLK-F2-011, así que no queda cubierto de punta a punta. `tools/gates/implemented-rf.txt` e `implemented-sec.txt` no cambian.

**Trazabilidad de 3i:**

| Origen | Código | Pruebas |
|---|---|---|
| RN-047 (fila de menores, `block` nivel F); RN-051; art. 177 y 178; CP-15 y TST-015 (parte de programación); `PA-F2-003-6`; `SUPUESTO` 76, 77 y 82 | `MinorChecks`, `MinorProgramming`, `CreateScheduleAssignmentHandler`, `AddWorkScheduleVersionHandler` y `CreateShiftOverrideHandler` | `MinorProgrammingTests` (7); `MinorScheduleEndpointsTests.RN_047_…` (4) |
| Expansión de grupos y de versiones; RN-040; `SUPUESTO` 78 | `IMinorWorkers.ListAsync`, `MinorWorkerQueries` y `MinorReach` | `MinorReachTests` (4); `MinorScheduleEndpointsTests.RN_047_a_template_or_a_rotation_assigned_to_a_group_…` y `RN_047_a_new_version_…` |
| D36; 08 §3 (minimización); `SUPUESTO` 79 y 81 | `MinorWorker`, `MinorReach.Select` y `MinorChecks.Refusal` | `MinorReachTests`; `MinorProgrammingTests` (mensaje); `MinorScheduleEndpointsTests` (`ExpectBlocked`) |
| 07 §1.3 `ScheduleViolatesLaw` (422) | `ScheduleVocabulary.ScheduleViolatesLaw` y `ProducesProblem(422)` | `MinorScheduleEndpointsTests`; `Jornada.Api.Tests` (comparación con `openapi/v1.json`) |
| RN-043 y RN-046 (`S_d` de un menor de 16); `SUPUESTO` 80 y 83 (reemplaza 46) | `EffectiveSchedules`, `EffectiveDays.Resolve`, `MinorProgramming.Flexible` y `ScheduledDay.LatestEnd` | `MinorProgrammingTests` (flexible); `MinorScheduleEndpointsTests.RN_046_…` |
| RN-051 y RN-046 en el cálculo; `SUPUESTO` 83 | `WorkdayInputsReader` y `WorkdayDay.UnderEighteen` | `WorkdayInputsReaderTests.RN_051_…` y `RN_046_…` |
| SEC-002 y SEC-003 (RLS y filtro de EF) | `MinorWorkerQueries` sobre `OrganizationDbContext` | `MinorScheduleEndpointsTests.A_worker_under_18_of_another_tenant_…`; `RlsCoverageTests` |
| MINOR 4911532506 y 4911546141 de #408 (3f) | `EndAssignmentPage.tsx` y `AssignmentsPage.tsx`; `ShiftOverrideEndpointsTests` | `Assignments.test.tsx`; `ShiftOverrideEndpointsTests.A_change_is_refused_field_by_field_…` |

**Comandos y resultados (14-dic-2026; Docker disponible en local), sobre `main` en `3e3a94a`:**

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores. `openapi/v1.json` cambia solo en las tres operaciones (el 422 y su descripción). |
| `dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build` | 636 de 636 (7 en `Minors/`). |
| `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build` | 680 de 680 (4 en `MinorReachTests`). |
| `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 365 de 365. |
| `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build` | 309 de 309, incluidas la comparación con `openapi/v1.json` y `PersonalDataInventoryGateTests` (sin tablas nuevas). |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 230 de 230, incluida la lista blanca de contratos (R6). |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class …`, una clase a la vez | `MinorScheduleEndpointsTests` 6 de 6; `ShiftOverrideEndpointsTests` 7 de 7; `ScheduleAssignmentEndpointsTests` 8 de 8; `WorkScheduleEndpointsTests` 10 de 10; `ShiftRotationEndpointsTests` 6 de 6; `EffectiveScheduleTests` 4 de 4; `DayContextTests` 2 de 2; `RlsCoverageTests` 9 de 9; `WorkdayEndToEndTests` 19 de 19. |
| Lo mismo con las clases de Attendance que usan `WorkdayWorld` | La primera vez, `RecalculateWorkdayTests` (8), `ReportingDailyFactTests` (7 de 9) y `DailyFactReconciliationTests` (5 de 20) fallaron al construir el *host*: no tenía `IMinorWorkers`, porque esos *hosts* no llevan el módulo de Organization. Con `WorkdayWorld.Register` registrando uno sin menores: `RecalculateWorkdayTests` 8 de 8, `ReportingDailyFactTests` 9 de 9, `DailyFactReconciliationTests` 20 de 20, `MissingPunchTests` 7 de 7, `MissingPunchDetectionTests` 7 de 7 y `RecalcQueueTests` 9 de 9. |
| Lo mismo con `--filter-namespace Jornada.IntegrationTests.Tst050` | 6 de 6. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 26 `.cs` nuevos o cambiados | Sin cambios. |
| `pnpm install --frozen-lockfile` y `pnpm --filter @jornada/api-client generate` | El cliente generado cambia solo en comentarios de las tres operaciones. |
| `pnpm --filter @jornada/web test -- schedules` | 62 archivos, 1195 de 1195. |
| `typecheck` de `@jornada/web`, `@jornada/i18n` y `@jornada/api-client`; `eslint` de los archivos tocados de la web y de `@jornada/i18n` | Sin errores ni avisos. |
| `prettier --check` de los `.tsx` tocados, `es-MX.ts`, el cliente generado y esta nota | Sin cambios. Esta nota está fuera de la lista de Prettier (`.prettierignore`). |
| `python3 tools/check_rf_tests.py` y `tools/check_sec_tests.py` | Pasan: TST-090 para 25 RF y TST-093 para 24 requisitos, sin cambios en las listas. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: 0 migraciones, 0 hallazgos. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Menores al programar y en el cálculo (3i)"` | Pasa: un commit `feat(BLK-F2-003)` y el título. |

## 10. Rotaciones en la web (parte 3m-1)

Es la primera parte de UX-095 completo (3m): las rotaciones de RN-042 en la web, sobre `/shift-rotations` y `/schedule-assignments` de 3e (#406). No cambia la API, el esquema, `openapi/v1.json` ni el cliente generado. Sus `SUPUESTO` son del 90 al 97 (§13): empiezan en el 90 porque la 3i tomó del 76 en adelante, y del 85 al 89 quedan libres. Su pregunta nueva es `PA-F2-003-25` (§14). No agrega huecos: la vista previa sin endpoint es el hueco 10 (§16).

| Qué | Dónde | Cómo |
|---|---|---|
| Pestaña y rutas (`SUPUESTO` 97) | `apps/web/src/pages/schedules/SchedulesTabs.tsx` y `apps/web/src/app/App.tsx` | "Rotaciones" va entre "Plantillas" y "Asignaciones". `/configuracion/horarios/rotaciones` y `…/:rotationId` piden `Policy.View`; `…/nueva` y `…/:rotationId/editar` piden `Policy.Manage`, como las plantillas. La UI no es la barrera: la API revisa el permiso y el alcance de cada petición. |
| Lista | `RotationsPage.tsx` | Una tabla con el nombre (enlace al detalle), los días del ciclo, la fecha ancla, las cuadrillas con su desfase y el estado ("Con advertencias aceptadas" si las tiene), paginada con `nextCursor`. Sin rotaciones, un estado vacío. "Nueva rotación" solo sale a quien tiene `Policy.Manage` sobre otras personas; crearla pide además un alcance sobre todo el tenant, y eso lo decide la API (`SUPUESTO` 57). |
| Detalle (RN-042) | `RotationPage.tsx` y `RotationPreview.tsx` | La fecha ancla, los días del ciclo, el estado y las advertencias aceptadas al guardarla. El ciclo es una lista numerada ("Día 1 MATUTINO · Lunes, 06:00 a 14:00", "Día 3 Descanso"). Las cuadrillas van en una tabla con su clave, su desfase, el día del ciclo en que están en la fecha ancla y "Asignar", que solo sale con `Policy.Manage` y si la rotación está activa. La vista previa de 4 semanas es una tabla con una fila por fecha y una columna por cuadrilla (`SUPUESTO` 90; `PA-F2-003-25`). Una rotación que no existe (404) dice "Esa rotación no existe.". |
| Alta | `RotationFormPage.tsx` (`NewRotation`) y `rotation.ts` | Nombre, fecha ancla, el ciclo día por día y las cuadrillas con su clave y su desfase (`SUPUESTO` 91 a 94). En el navegador valida lo mismo que 3e: de 2 a 366 días con al menos un turno (`SUPUESTO` 2), claves `^[A-Z0-9][A-Z0-9_]{0,15}$` sin repetir, de 1 a 100 cuadrillas y desfases de 0 a N − 1 (`SUPUESTO` 4). La vista previa se recalcula mientras se escribe. El `POST` lleva `Idempotency-Key`. Las advertencias de RN-047 (400 `ScheduleWarningsNotAccepted`) se muestran con su texto, y se guardan con `acceptWarnings: true` solo si la persona las acepta y el formulario no cambió desde que se envió (D14). Los errores del servidor van a su campo (`positions[i]`, `crews[i].offsetDays`…) y el resumen los repite. |
| Edición (`SUPUESTO` 9) | `RotationFormPage.tsx` (`EditForm`) | Cambia el nombre y el estado, y agrega cuadrillas. El ciclo, el ancla y las cuadrillas guardadas se ven, pero no se editan (`SUPUESTO` 95). El `PUT` lleva `If-Match` con el ETag leído. Un 412 dice que la rotación cambió y ofrece volver a leerla; un 409 `ShiftRotationCrewImmutable` pone su mensaje en el grupo de cuadrillas. |
| Asignar una rotación (RF-TUR-010) | `NewAssignmentPage.tsx`, `AssignmentsPage.tsx` y `targets.ts` (`useEveryShiftRotation`) | "Qué se asigna": una plantilla o una rotación (`SUPUESTO` 96). Con una rotación se eligen la rotación activa y su cuadrilla, y se envían `shiftRotationId` y `crewCode`; una rotación con una sola cuadrilla la elige sola. Las advertencias de la asignación se aceptan como en el alta. "Asignar" en el detalle abre el formulario con la rotación y la cuadrilla elegidas (`?rotacion=…&cuadrilla=…`). El 422 `ScheduleViolatesLaw` de 3i se muestra igual que con una plantilla. Al guardar, el aviso de la lista nombra la rotación, la cuadrilla y el destino. |
| Textos | `packages/i18n/src/es-MX.ts` | `page.schedules.tabs.rotations` y el subárbol `page.schedules.rotations.*`, en es-MX y fuera de las llaves de `assignments`. |

**Validación de los campos (09 §2.5, "al salir del campo y al enviar"):** los formularios usan `mode: 'onTouched'`. `useFieldArray` revisa todo el arreglo al agregar o quitar una fila, así que el error de un día del ciclo o de una cuadrilla solo aparece cuando ese campo ya se tocó o ya se intentó enviar. Agregar o quitar un día vuelve a revisar las cuadrillas, porque el rango de los desfases depende de N.

**Sin e2e:** como las demás pantallas de horarios, se prueba con Vitest y Testing Library sobre una API falsa, que también revisa los encabezados (`Idempotency-Key` e `If-Match`). `tests/e2e` no cambia. RF-TUR-003 ya está en `tools/gates/implemented-rf.txt` (3f), así que la lista no cambia; tampoco `implemented-sec.txt`.

**Hallazgo de la revisión de 3i (PR #411), atendido en 3m-1:**

- MINOR 4912569960: `SUPUESTO` 83 decía que `UnderEighteen` "es falso si `UnderSixteen` lo es y no hay `MajorityDate`". El código hace lo contrario (`MinorWorker.IsUnder18(d) = IsUnder16(d) ∨ d < MajorityDate`, como `SUPUESTO` 15). Ahora dice que `UnderEighteen` es verdadero si `UnderSixteen` lo es, aunque no haya `MajorityDate`. El código no cambia.

**Pruebas que faltaban según la revisión de #411:** la revisión señaló que `MinorWorkerQueries` no tenía pruebas de las ramas de centro de trabajo, razón social y grupo de políticas, ni del día de la baja incluido (`TerminationDate + 1` como fin exclusivo). El código de 3i no cambia.

- `tests/Jornada.Modules.Organization.Tests/Employees/MinorReachTests.cs`, `An_employment_reaches_a_minor_through_the_day_it_ends_included` (unitaria): una relación que termina en la primera fecha pedida alcanza al menor ese día, y una que termina el día anterior no lo alcanza en ninguno. Al final de las fechas pasa lo mismo: contratado y dado de baja en la última fecha es un día dentro; contratado el día siguiente, ninguno.
- `tests/Jornada.IntegrationTests/MinorScheduleEndpointsTests.cs`, con SQL real:
  - `RN_047_a_template_assigned_to_the_work_site_the_employer_or_the_policy_group_of_a_worker_under_18_is_blocked`: la plantilla de domingo asignada al centro de Beto (por `EmployeeAssignment`), a su razón social (por `Employment`) y a un grupo de políticas que lo tiene (por `PolicyGroupMembership`) es 422 `ScheduleViolatesLaw` en los tres casos, sin guardar nada. Desde que cumple 18, los tres niveles la toman.
  - `RN_047_an_employer_reaches_a_worker_under_18_through_the_last_day_of_their_employment_and_not_after_it`: dos razones sociales, cada una con un Beto de 17. Uno se dio de baja el sábado 9-ene-2027 y el otro se da de baja el domingo 10-ene-2027. Por el contrato (`IMinorWorkers`), desde el domingo la primera razón social y el tenant ya no alcanzan al primero, y sí al segundo; el sábado el tenant alcanza a los dos. Por la API, la plantilla de domingo desde el 10-ene es 422 en la segunda razón social y se asigna en la primera.
  - `World` da también el centro y la razón social, y `WorldAsync` acepta la fecha de baja de Beto.

**Pruebas de 3m-1** (2 archivos nuevos y 38 casos en la web; `MinorReachTests` pasa de 4 a 5 casos y `MinorScheduleEndpointsTests` de 6 a 8 pruebas):

- `apps/web/src/pages/schedules/rotation.test.ts` (17 casos): la posición de RN-042 con el ejemplo de 03 (cuadrilla B con desfase 7, posición 15 de 21), hacia atrás del ancla y en 1000 casos con semilla contra recorrer el ciclo día por día; días en UTC con un 29 de febrero; fechas válidas; las 4 semanas de la vista previa; la lectura de las posiciones como las da la API; los días de una plantilla que puede nombrar una posición (ninguno de una flexible); las opciones de un día; y adónde va cada error de la API.
- `apps/web/src/pages/schedules/Rotations.test.tsx` (21 casos):
  - La lista con su paginación, su estado vacío y el error con "Reintentar"; quien solo lee no ve "Nueva rotación".
  - El detalle: el ciclo, las cuadrillas con su día en el ancla y "Asignar"; la vista previa desde el ancla y desde "Ver desde"; una rotación inactiva, sus advertencias aceptadas y un turno de una versión anterior; el lector; y el 404.
  - El alta: las opciones por plantilla (solo días con tramos de plantillas fijas y semanales activas); guardar con `Idempotency-Key`; lo que falta, sin enviar nada, y el desfase que vuelve a revisarse al agregar un día; las advertencias aceptadas solo con lo enviado; cada error de la API en su campo; y un turno que ya no existe (404).
  - La edición: las cuadrillas guardadas sin cambio, una nueva, y el `PUT` con `If-Match`; el 412 con "Volver a leer la rotación"; y el 409 de una cuadrilla guardada.
  - La asignación: desde "Asignar" con la rotación y la cuadrilla elegidas, y el aviso de la lista; la rotación y la cuadrilla obligatorias, con la única cuadrilla elegida sola; y las advertencias de la asignación.

Las pruebas no llevan ids de CA en el nombre: UX-095 sigue incompleto hasta las demás partes de 3m.

**Trazabilidad de 3m-1:**

| Origen | Código | Pruebas |
|---|---|---|
| UX-095 (rotaciones con su vista previa de 4 semanas y sus cuadrillas); RN-042; `SUPUESTO` 90 a 94 | `rotation.ts`, `shifts.ts`, `RotationPreview.tsx`, `RotationPage.tsx` y `RotationsPage.tsx` | `rotation.test.ts` (17); `Rotations.test.tsx` (lista y detalle) |
| RF-TUR-003 (rotaciones); 07 `/shift-rotations` (K / E): `Idempotency-Key`, `If-Match`, 412 y 409 `ShiftRotationCrewImmutable`; `SUPUESTO` 9 y 95 | `RotationFormPage.tsx` | `Rotations.test.tsx` (alta y edición) |
| RF-TUR-010 (asignar una rotación con su cuadrilla); `SUPUESTO` 96 | `NewAssignmentPage.tsx`, `AssignmentsPage.tsx` y `targets.ts` | `Rotations.test.tsx` (asignación) |
| RN-047 y D14 (advertencias a la vista, aceptadas solo por la persona) | `WarningsPanel` en `RotationFormPage.tsx` | `Rotations.test.tsx` (advertencias del alta y de la asignación) |
| 09 §2.5 (validación al salir del campo y al enviar, resumen de errores) | `RotationFormPage.tsx` (`dueMessage` y `FormErrorSummary`) | `Rotations.test.tsx` (formulario incompleto y errores de la API) |
| Permisos `Policy.View` y `Policy.Manage`; `SUPUESTO` 97 | `App.tsx`, `RotationsPage.tsx` y `RotationPage.tsx` | `Rotations.test.tsx` (lector y 403) |
| MINOR 4912569960 de #411 | `SUPUESTO` 83 (§13) | — (solo la nota) |
| Pruebas que faltaban según la revisión de #411: RF-ADM-015 CA1 (baja incluida) y `SUPUESTO` 78 (centro, razón social y grupo) | `MinorWorkerQueries` y `MinorReach` (sin cambios) | `MinorReachTests.An_employment_reaches_a_minor_…`; `MinorScheduleEndpointsTests.RN_047_a_template_assigned_to_the_work_site_…` y `RN_047_an_employer_reaches_…` |

**Comandos y resultados (14-dic-2026; Docker disponible en local), sobre `main` en `6a351d3`:**

| Comando | Resultado |
|---|---|
| `pnpm install --frozen-lockfile` | Sin cambios: el lockfile es el de `main`. |
| `pnpm --filter @jornada/web typecheck` y `pnpm --filter @jornada/web lint` (`eslint . --max-warnings 0`) | Sin errores ni avisos. |
| `pnpm --filter @jornada/web test` | 64 archivos, 1233 de 1233 (`rotation.test.ts` 17 y `Rotations.test.tsx` 21; con 3i eran 62 y 1195). La primera corrida, con el build de .NET y SQL Server a la vez, tuvo un *timeout* de 5 s en `BatchValidation.test.tsx`, que este PR no toca; la segunda pasó completa. |
| `pnpm --filter @jornada/i18n test`, `typecheck` y `lint` | 12 de 12, sin errores ni avisos. |
| `prettier --check` de los 14 archivos tocados en `apps/` y `packages/` | Sin cambios. Esta nota está fuera de la lista de Prettier (`.prettierignore`). |
| `dotnet test tests/Jornada.Modules.Organization.Tests --filter "FullyQualifiedName~MinorReachTests"` (Debug, con `TreatWarningsAsErrors`) | Compila sin advertencias; 5 de 5. |
| `dotnet test tests/Jornada.IntegrationTests --filter "FullyQualifiedName~MinorScheduleEndpointsTests"` | 8 de 8 (Testcontainers). Solo esa clase. |
| Lo mismo, solo las dos pruebas nuevas, con `MinorWorkerQueries` alterado a propósito (sin `AddDays(1)` y con la rama de centro invertida) | Las 2 fallan: la razón social ya no alcanza al Beto que se da de baja el domingo, y el centro da 201. Con el código real pasan. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los dos `.cs` de pruebas | `MinorReachTests.cs`, sin cambios. `MinorScheduleEndpointsTests.cs` da 12 avisos, todos en inicializadores de `JsonObject` que escribió 3i (líneas 259, 331 y 396); ninguno en las líneas nuevas, y las de 3i no se tocan. |
| `python3 tools/check_rf_tests.py` y `tools/check_sec_tests.py` | Pasan: TST-090 para 25 RF y TST-093 para 24 requisitos, sin cambios en las listas. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Rotaciones en la web (3m-1)"` | Pasa: un commit `feat(BLK-F2-003)` y el título. |

## 11. Banderas de domingo, descanso y festivo en la jornada (parte 3j)

Es RN-049 en la proyección de la jornada: `IsSundayWork`, `RestDayWorkMinutes` y `HolidayWorkMinutes` de `att.WorkdayRecord`, que existen desde BLK-F1-017 y hasta ahora se escribían en 0 y falso. También es el 7.º día consecutivo de RN-050 como función pura (TST-019, las partes que no son alertas). Las columnas ya existen, así que no hay migración, tabla, evento, trabajo ni paquete nuevo, y no cambian la API, `openapi/v1.json` ni el cliente generado. Sus `SUPUESTO` son del 98 al 106 (§13), sus preguntas nuevas son `PA-F2-003-26`, `PA-F2-003-27` y `PA-F2-003-28` (§14) y sus huecos son del 50 al 53 (§16). Atiende también los dos MINOR de la revisión de #412 (3m-1).

| Qué | Dónde | Cómo |
|---|---|---|
| `SundayWork` (RN-049; RF-HEX-007 CA2; `SUPUESTO` 98 y 99) | `Attendance/Domain/Workdays/WorkdayCalculator.cs` (`WorkdayResult.IsSundayWork`) | Verdadero si la jornada tiene `W_d > 0` y su `WorkdayDate` es domingo, con cualquier `DayKind`. Un domingo programado por una plantilla o una rotación también lo es, sin `RestDayWorkMinutes` (CP-19 (b)). La jornada nocturna del sábado que termina el domingo no lo es, y la del domingo que termina el lunes sí. Los minutos de cada fecha siguen en `CalendarSplitJson`. |
| `RestDayWorkMinutes` (RN-049; art. 73; `SUPUESTO` 99, 100 y 106) | `WorkdayResult.RestDayWorkMinutes` | `min(W_d, L_d)` si `DayKind = RestDay`, y 0 en los demás. `L_d` es el de RN-046 que el cálculo ya da (`DailyLimitMinutes`): sale del catálogo versionado por tipo de jornada y, para un menor de 16, de `minors_u16_daily_max_hours` (3i). No hay constantes. Un festivo que cae en el descanso semanal sigue siendo `RestDay` con `IsHoliday` (RN-041), así que da `RestDayWorkMinutes`. Lo que pasa de `L_d` es extra (RN-080), que calcula BLK-F2-011. |
| `HolidayWorkMinutes` (RN-049; art. 75; `SUPUESTO` 99) | `WorkdayResult.HolidayWorkMinutes` | `min(W_d, L_d)` si `DayKind = Holiday`, con o sin designación (`DesignatedToWork`, 3f; CP-19 (a)), y 0 en los demás. La jornada del 31-dic de 23:30 al 1-ene a las 07:30 es del 31-dic: `HolidayWorkMinutes` 0, con 30 min el 31-dic y 450 el 1-ene en el reparto calendario (el ejemplo de RN-049). La alerta `HolidayWorkWithoutDesignation` es de BLK-F2-011. |
| La fila (`SUPUESTO` 104 y 105) | `Attendance/Workdays/WorkdayRecords.cs` (`Fill` y `CalculationVersion`) | `Fill` escribe las tres columnas junto con las demás del cálculo, y `CalculationVersion` pasa de 2 a 3. El modelo de EF no cambia: solo cambian comentarios de `WorkdayRecord` y de `AttendanceDbContext`. `att.WorkdayRecord` es una proyección que se recalcula (06), no append-only: el recálculo la reescribe en su lugar, con una revisión nueva, como cualquier otro cambio del cálculo. |
| 7.º día consecutivo (RN-050; TST-019; `SUPUESTO` 102 y 103) | `Attendance/Domain/Workdays/SeventhConsecutiveDays.cs` (`SeventhConsecutiveDays.Of`, `WorkedDay` y `SeventhConsecutiveDay`) | Es pura. De las jornadas de un trabajador da cada 7.ª fecha de cada racha de fechas seguidas con `W_d > 0` (cualquier `DayKind`), con `WorkedWithoutWeeklyRest` falso si alguna jornada de esa fecha tiene `RestDayWorkMinutes`. La racha puede durar `7 − weekly_rest_days_per_6_worked` fechas, con el valor del catálogo, como en 3f. Una fecha con dos jornadas (`DoubleShift`) cuenta una vez. El recálculo todavía no la llama, porque la alerta y la bandera no tienen dónde guardarse. |
| Lectores de las columnas | `WorkdayForExport`, `AttendanceQueries` y `AuthorityExportRows` (exportación para la autoridad, BLK-F1-029) | La exportación ya leía `RestDayWorkMinutes` y `HolidayWorkMinutes` (`workday.restDayWorkMinutes` y `workday.holidayWorkMinutes`), que salían en 0. Ahora salen con su valor, sin cambiar el contrato. `IsSundayWork` no tiene campo en el vocabulario de exportación (hueco 51). El día de asistencia que proyecta el hecho diario de los reportes (`AttendanceDay` y `rep.DailyEmployeeFact`, BLK-F1-032; hueco 52) y la API no leen ninguna de las tres, y 07 no las define, así que la API no se amplía. Los comentarios de `WorkdayForExport` describen ahora las dos columnas, y citan RN-080 y RN-082 donde decían RN-050 y RN-051 (en `OrdinaryMinutes`, `ExcessOverAgreedMinutes` y `ExcessOverLegalMinutes`). |

**Decisiones y `SUPUESTO`** (el texto completo está en §13):

- 98: las banderas son de la fecha de la jornada, porque `premium_day_attribution` solo admite `workday_date`.
- 99: `W_d > 0` y `min(W_d, L_d)` se miden en minutos enteros (03 §0.1).
- 100: un festivo en el descanso semanal da `RestDayWorkMinutes`, con `IsHoliday` en la fila (`PA-F2-003-26`).
- 101: cada jornada de un turno doble tiene sus propias banderas, como dice RN-049 (`PA-F2-003-27`).
- 102: el 7.º día es cada 7.ª fecha de una racha (`PA-F2-003-28`).
- 103: el 7.º día se calcula, pero no se guarda; el "salvo" de RN-050 solo quita la bandera, no la alerta.
- 104: las filas de antes de 3j se corrigen con el siguiente recálculo de su fecha, sin barrido.
- 105: sin migración.
- 106: un menor tiene las mismas banderas, con su `L_d`.

**Cómo se sigue `PA-F2-003-11`:** con RN-049 tal cual. Las banderas van a la `WorkdayDate` (`premium_day_attribution = workday_date`, el único valor que admite el catálogo de políticas), y el reparto por fecha calendario sigue en `CalendarSplitJson` para que nómina decida (`SUPUESTO` 98).

**Lo que queda (no lo hace 3j):**

- Guardar las alertas `SeventhConsecutiveDay` y `HolidayWorkWithoutDesignation` en `att.ComplianceAlert`, y la incidencia "trabajo en día de descanso" de RF-TUR-008 CA2: BLK-F2-011, que llamará a `SeventhConsecutiveDays.Of` con las jornadas de cada racha.
- `WorkedWithoutWeeklyRest`: sin columna en 06 (hueco 8). La propuesta está en §17.
- `W'_d = W_d − EmergencyMinutes_d` (RN-080 y RN-089): mientras `EmergencyMinutes` sea 0, hasta BLK-F2-011, `W'_d = W_d` (hueco 50).
- `SundayWork` y los multiplicadores informativos en la exportación (hueco 51), y las banderas en el hecho diario de los reportes para MET-026 y MET-027 (hueco 52).
- La alerta alta de un menor que trabaja en domingo, festivo o descanso (RN-051): BLK-F2-011.

**MINOR de la revisión de #412 (3m-1), en este PR:**

- MINOR 4913211706: `An_employment_reaches_a_minor_through_the_day_it_ends_included` armaba las filas con el `+1` ya aplicado, así que nunca probaba `TerminationDate?.AddDays(1)` de `MinorWorkerQueries`. Ahora la conversión de una relación laboral a su periodo es `MinorReach.EmploymentPeriod(employeeId, hireDate, terminationDate)` (`Organization/Employees/MinorWorkerQueries.cs`), que la consulta usa, y la prueba la llama con la fecha de baja tal cual: la baja del 4-ene-2027 da el fin exclusivo 5-ene, y sin baja no hay fin. Sin el `+1`, la prueba falla (mutación a mano, revertida).
- MINOR 4913225266: en "Nueva asignación", después de un envío fallido, cambiar "Qué se asigna" dejaba en el resumen los errores del otro modo, con enlaces a controles que ya no están (09 §2.5; WCAG 2.2 3.3.1). Ahora, al cambiar de modo, `form.clearErrors` quita los errores de los campos del otro modo (`shiftRotationId` y `crewCode`, o `workScheduleId`), y el resumen solo lista los campos del modo elegido (`NewAssignmentPage.tsx`). Con el `NewAssignmentPage.tsx` de 3m-1, la prueba nueva falla.

**Pruebas** (38 casos nuevos en Attendance, que pasa de 365 a 403; 1 prueba de integración nueva en `RecalculateWorkdayTests`, que pasa de 8 a 9, y 1 en `WorkdayEndToEndTests`, que pasa de 19 a 20; 1 caso nuevo en la web, que pasa de 1233 a 1234; `MinorReachTests` sigue con 5 casos, 1 ajustado):

- `tests/Jornada.Modules.Attendance.Tests/Workdays/PremiumFlagsTests.cs` (27 casos), sobre el cálculo completo a partir de marcajes:
  - Domingo: con cada `DayKind`; otro día no lo es; la noche del sábado al domingo y la del domingo al lunes, con su reparto calendario; una entrada a las 00:30 del domingo en un turno del sábado de las 22:00 es del sábado.
  - Descanso: `W_d` sobre, igual y bajo `L_d` (480, 480 y 300); una noche en descanso usa el `L_d` nocturno (420 de 540).
  - Festivo: designado o no (4 casos); `RN_049_eight_hours_on_the_holiday_of_16_September_are_480_HolidayWorkMinutes_with_or_without_designation` (CP-19 (a)) y `RN_049_a_Sunday_programmed_by_a_rotation_is_SundayWork_without_RestDayWorkMinutes` (CP-19 (b)), las dos con `[Trait("TST","TST-019")]`; un festivo en el descanso semanal (RN-041).
  - `Workday` y `NonWorkingDay` en 0; el ejemplo de RN-049 (31-dic a 1-ene); un día flexible en domingo y en descanso; sin un minuto efectivo (abierta, incompleta o de 59 s), nada; un turno doble en descanso (300 y 300); menores (menor de 16: 360; menor de 18 y adulto: 480).
- `tests/Jornada.Modules.Attendance.Tests/Workdays/SeventhConsecutiveDaysTests.cs` (10 casos): CP-19 (c) con `[Trait("TST","TST-019")]` (del lunes 6 al domingo 12-sep-2027, con el domingo `RestDay`: el 12-sep, sin `WorkedWithoutWeeklyRest`; con seis días, nada); el 7.º día sin trabajo en descanso lleva la bandera; un día sin trabajo corta la racha; rachas de 6, 7, 13, 14 y 21 fechas; una fecha con dos jornadas cuenta una vez; con 2 descansos por semana, la 6.ª fecha; un valor del catálogo fuera de rango y minutos negativos lanzan; sin jornadas, nada.
- `tests/Jornada.Modules.Attendance.Tests/Workdays/WorkdayRecordsTests.cs` (1 caso nuevo y 2 ajustados): la fila lleva las banderas de su jornada (domingo 12-sep `RestDay` de 08:00 a 18:00: domingo y 480 de descanso; jueves 16-sep festivo de 09:00 a 14:00: 300 de festivo); `CalculationVersion` es 3; un recálculo reescribe las banderas y conserva `EmergencyMinutes`.
- `tests/Jornada.IntegrationTests/RecalculateWorkdayTests.cs`, `RN_049_the_minutes_of_a_rest_day_and_of_a_holiday_are_written_by_the_recalculation_of_each_tenant_and_refresh_a_row_of_an_older_version` (SQL real): en el tenant A, un descanso de 540 min da 480 de `RestDayWorkMinutes`; en el B, un festivo da 480 de `HolidayWorkMinutes`; la exportación de cada tenant ve solo lo suyo. Una fila de B puesta a mano en la versión 2 con 0 se reescribe con el siguiente recálculo (revisión 2, versión 3, 480), y otro recálculo ya no la cambia.
- `tests/Jornada.IntegrationTests/WorkdayEndToEndTests.Premiums.cs`, `RN_049_work_on_the_Sunday_rest_and_on_the_holiday_of_15_March_is_written_with_its_flags_and_read_by_the_export`: con los módulos reales y una plantilla de lunes a viernes de 9 a 18, el domingo 14-mar-2027 de 9 a 19 es `RestDay`, domingo y 480 de descanso; el lunes 15-mar (festivo) de 9 a 14 es `Holiday` con 300; el martes es `Workday`, sin banderas. La exportación lee lo mismo.
- `tests/Jornada.Modules.Organization.Tests/Employees/MinorReachTests.cs` (MINOR 4913211706): ver arriba.
- `apps/web/src/pages/schedules/Rotations.test.tsx`, `lists in the summary of errors only the fields of what is assigned once it changes (MINOR 4913225266 of #412)`: después de enviar vacío con una plantilla, el resumen tiene "Elige una plantilla." y la fecha; al cambiar a rotación, solo la fecha; al enviar, "Elige una rotación activa."; al volver a plantilla, ya no está. Cada enlace del resumen apunta a un control que existe, y no se envía nada.

**Mutaciones:** cambios a mano, uno a la vez y revertidos. Todos hacen fallar al menos una prueba:

- `PremiumMinutes` sin el `min` con `L_d`, junto con `IsSundayWork` sin `W_d > 0`: fallan 9 pruebas de Attendance.
- `SeventhConsecutiveDays.Of` sin empezar otra cuenta después de un 7.º día: fallan las rachas de 13, 14 y 21 fechas.
- `WorkdayRecords.Fill` sin escribir `IsSundayWork`: fallan 2 pruebas de `WorkdayRecordsTests`.
- `MinorReach.EmploymentPeriod` sin el `+1`: falla `An_employment_reaches_a_minor_through_the_day_it_ends_included`.
- `NewAssignmentPage.tsx` como lo dejó 3m-1: falla la prueba nueva de `Rotations.test.tsx`.

**Sin RF en `tools/gates/implemented-rf.txt`:** RF-TUR-008 CA2 pide la incidencia "trabajo en día de descanso", visible en reportes y en la exportación. 3j da la marca (`RestDayWorkMinutes`), pero la incidencia es de BLK-F2-011. RF-HEX-007 es de BLK-F2-011 (RF-HEX-001…008, con la autorización previa de RF-HEX-001); 3j le da el insumo, y su CA1 ("festivo trabajado: 8 h") necesita el campo y el multiplicador de la exportación (hueco 51). Por eso las pruebas se nombran por la regla y con `TST-019`, y `tools/gates/implemented-rf.txt` e `implemented-sec.txt` no cambian.

**Trazabilidad de 3j:**

| Origen | Código | Pruebas |
|---|---|---|
| RN-049 (`SundayWork`); RF-HEX-007 CA2 (insumo); NRM-034; CP-19 (b); `SUPUESTO` 98 y 99; `PA-F2-003-11` | `WorkdayResult.IsSundayWork` | `PremiumFlagsTests` (domingo, noches y CP-19 (b)); `WorkdayEndToEndTests.RN_049_…` |
| RN-049 (`RestDayWorkMinutes`); RF-TUR-008 CA2 (la marca); NRM-034; art. 73; RN-041; `SUPUESTO` 99, 100, 101 y 106 | `WorkdayResult.RestDayWorkMinutes` | `PremiumFlagsTests` (descanso, RN-041, turno doble y menores); `RecalculateWorkdayTests.RN_049_…`; `WorkdayEndToEndTests.RN_049_…` |
| RN-049 (`HolidayWorkMinutes`); RF-HEX-007 CA1 (insumo); NRM-036; art. 75; CP-19 (a); `SUPUESTO` 99 | `WorkdayResult.HolidayWorkMinutes` | `PremiumFlagsTests` (festivo, CP-19 (a) y el ejemplo del 31-dic); `RecalculateWorkdayTests.RN_049_…`; `WorkdayEndToEndTests.RN_049_…` |
| RN-050; NRM-033; CP-19 (c); TST-019 (sin las alertas); `SUPUESTO` 102 y 103; `PA-F2-003-28` | `SeventhConsecutiveDays.Of` | `SeventhConsecutiveDaysTests` (10) |
| 06 ENT-WorkdayRecord (`IsSundayWork`, `RestDayWorkMinutes`, `HolidayWorkMinutes` y `CalculationVersion`); `SUPUESTO` 104 y 105 | `WorkdayRecords.Fill` y `WorkdayRecords.CalculationVersion` | `WorkdayRecordsTests`; `RecalculateWorkdayTests.RN_049_…` (la fila de la versión 2) |
| SEC-002 y SEC-003 (RLS y filtro de EF), sin cambios | `RecalculateWorkdayHandler` y `AttendanceQueries` | `RecalculateWorkdayTests.RN_049_…` (dos tenants) |
| Exportación (BLK-F1-029); hueco 51 | `WorkdayForExport` (comentarios) | `RecalculateWorkdayTests.RN_049_…` y `WorkdayEndToEndTests.RN_049_…` (la exportación lee las columnas) |
| MINOR 4913211706 de #412; RF-ADM-015 CA1 (baja incluida) | `MinorReach.EmploymentPeriod` y `MinorWorkerQueries` | `MinorReachTests.An_employment_reaches_a_minor_through_the_day_it_ends_included` |
| MINOR 4913225266 de #412; 09 §2.5; WCAG 2.2 3.3.1 | `NewAssignmentPage.tsx` | `Rotations.test.tsx` (`lists in the summary of errors only the fields of what is assigned once it changes …`) |

**Comandos y resultados (14-dic-2026; Docker disponible en local), sobre `main` en `76f214e` (con #412 y #414), después de un rebase sin conflictos:**

| Comando | Resultado |
|---|---|
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores. `openapi/v1.json` no cambia. |
| `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 403 de 403 (con 3m-1 eran 365). |
| `dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build` | 681 de 681 (5 en `MinorReachTests`). |
| `dotnet test --project tests/Jornada.Api.Tests -c Release --no-build` | 310 de 310, incluidas la comparación con `openapi/v1.json` y `PersonalDataInventoryGateTests` (sin tablas nuevas). |
| `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build` | 232 de 232. |
| `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build -- --filter-class …`, una clase a la vez | `RecalculateWorkdayTests` 9 de 9; `WorkdayEndToEndTests` 20 de 20; `MinorScheduleEndpointsTests` 8 de 8 (por `MinorReach.EmploymentPeriod`). |
| `dotnet ef migrations has-pending-model-changes` de `AttendanceDbContext` y `OrganizationDbContext`, con `--startup-project tests/Jornada.IntegrationTests` | "No changes have been made to the model since the last migration." en los dos. |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los 13 `.cs` cambiados | Sin cambios. |
| `pnpm install --frozen-lockfile`; `pnpm --filter @jornada/web typecheck` y `lint` (`eslint . --max-warnings 0`) | Sin errores ni avisos. |
| `pnpm --filter @jornada/web test` | 64 archivos, 1234 de 1234 (con 3m-1 eran 1233). |
| `prettier --check` de los dos archivos tocados de la web y de esta nota | Sin cambios. Esta nota está fuera de la lista de Prettier (`.prettierignore`). |
| `python3 tools/check_rf_tests.py` y `tools/check_sec_tests.py` | Pasan: TST-090 para 25 RF y TST-093 para 24 requisitos, sin cambios en las listas. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: 0 migraciones, 0 hallazgos. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Banderas de domingo, descanso y festivo en la jornada (3j)"` | Pasa: un commit `feat(BLK-F2-003)` y el título. |
| `DateTime.Now`, `DateTime.UtcNow` y registros (`ILogger`) en las líneas agregadas | Ninguno. Las banderas no se registran ni se agregan a ningún evento. |

**Cambios a docs propuestos:** están en §17, marcados con "(3j)": 03 RN-049 (festivo en el descanso, turno doble, `W'_d` y minutos enteros), 03 RN-050 (qué días de una racha son 7.º día y que el "salvo" no quita la alerta), 03 §12.3 (`premium_day_attribution`), 02 RF-HEX-007 o 07 (los campos de exportación de las banderas), 10 y 11 (qué parte de TST-019 acredita este bloque) y la columna `WorkedWithoutWeeklyRest` de 06, que ya estaba propuesta.

**Rollback de 3j:** revertir el commit. No hay migración, tabla, evento ni contrato que deshacer: las columnas ya existían. Las filas que 3j escribió conservan sus banderas, porque el código anterior no escribe esas columnas: al recalcularlas solo vuelve a poner `CalculationVersion` 2. Mientras no haya datos productivos no hace falta más. Con datos, se limpiarían con un `UPDATE` de la proyección (no es append-only) en cada tenant, con RLS, o con un recálculo de un código que las escriba. Los dos MINOR de #412 se revierten con el mismo commit, sin efecto en datos.

## 12. Sobrescrituras por fecha en la web (parte 3m-2)

Es la segunda parte de UX-095 completo (3m): las sobrescrituras por fecha de RN-040 (paso 1) en la web, sobre `GET/POST /employees/{employeeId}/shift-overrides` de 3f (#408). En la web se llaman "cambios de turno", como el "cambio de turno autorizado" de RF-TUR-003. No cambia la API, el esquema, `openapi/v1.json` ni el cliente generado. Sus `SUPUESTO` son del 107 al 115 (§13), su pregunta nueva es `PA-F2-003-29` (§14) y sus huecos son el 54 y el 55 (§16). Atiende también los dos MINOR de la revisión de #421 (3j).

| Qué | Dónde | Cómo |
|---|---|---|
| Pestaña y rutas (`SUPUESTO` 107) | `apps/web/src/pages/schedules/SchedulesTabs.tsx`, `apps/web/src/app/App.tsx` y `override.ts` | "Cambios de turno" va después de "Asignaciones", y solo sale a quien tiene `ShiftOverride.View` sobre otras personas. `/configuracion/horarios/cambios` pide `ShiftOverride.View`, y `…/cambios/nuevo`, `ShiftOverride.Manage`: los permisos de 3f. La UI no es la barrera: la API revisa el permiso y el alcance de cada petición (un trabajador fuera del alcance es 404, como uno que no existe). |
| Lista (`SUPUESTO` 108, 114 y 115) | `ShiftOverridesPage.tsx` | Se busca al trabajador con la búsqueda de las políticas (`WorkerSearch`: el inicio del nombre o el número completo, solo activos). Sus cambios salen en una tabla, en el orden de la API (por fecha), con la fecha y su día ("Miércoles 06/01/2027"), lo que programa ("Descanso" u "OFICINA · Lunes, 09:00 a 18:00"), "Designado para laborarlo (art. 75)" si designa el festivo, y el motivo ("Sin motivo" si no tiene). "Desde" y "Hasta" acotan los días (`from` y `to`, opcionales): mientras una no es una fecha válida o la final es anterior a la inicial, no se pide nada y no se muestra la lista. Lee páginas de 200 y ofrece "Ver más cambios". Sin cambios, un estado vacío, que invita a registrar uno solo a quien puede. Un 404 dice "Ese trabajador no existe o no está en tu alcance"; un 403, "No puedes ver los cambios de turno"; lo demás, el error estándar con "Reintentar". |
| Alta (RN-040, RN-041; `SUPUESTO` 109 a 112) | `NewShiftOverridePage.tsx` y `override.ts` | El trabajador (llega elegido desde la lista), el día, el turno o descanso, la designación del festivo (solo con un turno) y el motivo. En el navegador valida lo mismo que 3f: un día de 1900 a 9998, una opción del selector y un motivo de una línea de hasta 200 caracteres sin caracteres de control, que se envía recortado y se omite si queda vacío. El `POST` lleva `Idempotency-Key`: la misma con el mismo trabajador y el mismo cuerpo, y otra si cambia cualquiera de los dos, porque el trabajador va en la ruta y no en el cuerpo. Al guardar, la lista del trabajador se vuelve a leer y dice "Guardaste el cambio de turno de … del …". |
| Advertencias y menores (RN-047, D14; 3i) | `NewShiftOverridePage.tsx` y `WarningsPanel` de `RotationFormPage.tsx` | Las advertencias de RN-047 (400 `ScheduleWarningsNotAccepted`) se muestran con su texto, y se guardan con `acceptWarnings: true` solo si la persona las acepta y el formulario no cambió desde que se envió, como en 3m-1. El 422 `ScheduleViolatesLaw` dice "Este cambio no se puede guardar" y que no es una advertencia que se pueda aceptar: no ofrece aceptarlo. |
| Errores de la API (`SUPUESTO` 113) | `override.ts` (`placeOfOverrideError`) y `NewShiftOverridePage.tsx` | Cada ruta de error va a su campo con un texto de `packages/i18n`, no con el de la API: `workdayDate` al día; `definition` y sus miembros al turno (`definition.day`: la plantilla ya no trabaja ese día de la semana); `isHolidayWorkDesignation` a la designación, con el texto que corresponde a lo que se envió; `reason` al motivo. El 409 `DuplicateShiftOverride` va al día. El 403, el 404, el 422 y la falta de respuesta o un 5xx (que pudieron guardarlo, 07 §1.4) dicen qué pasó; lo demás (`body`, un campo que la web no envía) da el error estándar. El resumen de errores solo enlaza controles que están en la página: cuando el turno pasa a descanso, la designación sale de la página, y su valor y su error se borran (como el MINOR 4913225266 de #412). |
| Búsqueda de trabajadores | `apps/web/src/pages/policies/WorkerSearch.tsx` | Acepta `initial`: un trabajador que otra página ya eligió, que se muestra elegido. Las páginas que ya la usaban no cambian. |
| Textos | `packages/i18n/src/es-MX.ts` | `page.schedules.tabs.overrides` y el subárbol `page.schedules.overrides.*`, en es-MX. |

**Decisiones y `SUPUESTO`** (el texto completo está en §13):

- 107: los cambios de turno son una pestaña de Horarios (UX-095), después de "Asignaciones"; UX-095 no los nombra (hueco 54).
- 108: el trabajador se busca con `GET /employees`, que pide `Organization.Manage`, así que la pantalla sirve a RH y a la administración (`PA-F2-003-29`; hueco 55).
- 109: los turnos que se eligen son los de una posición de rotación (`SUPUESTO` 50, 61 y 91), de cualquier día de la semana, o descanso.
- 110: la persona marca la designación del festivo; la web no sabe qué días son festivos del trabajador, y el 400 de la API dice si falta o si sobra.
- 111: el motivo es opcional, de una línea, y la página pide no escribir datos de salud ni otros datos personales (`PA-F2-003-13`).
- 112: sin editar ni deshacer (`PA-F2-003-5`). La página no lo anuncia, porque UX-095 no lo pide; solo el texto del 409 dice qué hacer.
- 113: los errores de la API se dicen con textos de la web; las advertencias, con el de la API.
- 114: la lista se lee por trabajador, con fechas opcionales y por páginas, y nombra la plantilla de cada turno cuando la puede leer.
- 115: el trabajador y el día guardado pasan entre la lista y el alta en el estado de la navegación, no en la URL.

**Sin RF en `tools/gates/implemented-rf.txt`:** RF-TUR-003 ya está registrado (3f), y UX-095 sigue incompleto (faltan las distribuciones, los festivos, el impacto 2027 y la validación en vivo). Por eso las pruebas no llevan ids de CA en el nombre, y `tools/gates/implemented-rf.txt` e `implemented-sec.txt` no cambian.

**Sin e2e:** `tests/e2e/specs/web-admin.spec.ts` no cubre ninguna pantalla de horarios, así que esta tampoco. Se prueba con Vitest y Testing Library sobre una API falsa, que también revisa el `Idempotency-Key`. `tests/e2e` no cambia.

**MINOR de la revisión de #421 (3j), en este PR:**

- MINOR 4914101359: en `RN_049_a_workday_without_an_effective_minute_carries_no_flag`, la jornada de 59 s era del jueves 16-sep, que no es domingo ni descanso, así que la prueba también pasaba si `W_d > 0` se midiera en segundos: `IsSundayWork` era falso por el día, no por los minutos. Ahora las tres jornadas sin un minuto efectivo (abierta, incompleta y de 59 s) son del domingo 12-sep, que es descanso y festivo (`RestDay` con `IsHoliday`), y la prueba revisa que la de 59 s es `RestDay`, con 59 s efectivos y sin `IsSundayWork`. Con `WorkdayResult.Worked` cambiado a `Time.Effective > Duration.Zero`, la prueba falla; con la prueba anterior, la misma mutación pasaba. Mutación a mano, revertida. El código no cambia.
- MINOR 4914102407: en `RN_050_a_date_with_two_workdays_counts_once_and_has_rest_day_work_if_either_has_it`, la 7.ª fecha tenía una jornada sin minutos y una trabajada. La que no tiene minutos se descarta antes del "o", así que la prueba no revisaba el "o" entre dos jornadas trabajadas. Ahora es una `[Theory]` con dos jornadas trabajadas en esa fecha, `new(+6, 300, 300)` y `new(+6, 200, 0)`, en los dos órdenes, además de la que no tiene minutos, y espera `WorkedWithoutWeeklyRest: false`. Con "la última gana" (`worked[date] = workday.RestDayWorkMinutes > 0`) falla el caso con la de descanso primero, y con `TryAdd` (la primera gana), el otro; con la prueba anterior, las dos mutaciones pasaban. Mutaciones a mano, revertidas. El código no cambia.

**Pruebas** (2 archivos nuevos y 41 casos en la web, que pasa de 1234 a 1275; Attendance pasa de 403 a 404 casos, por la `[Theory]`):

- `apps/web/src/pages/schedules/override.test.ts` (10 casos): el día que acepta la API (de 1900 a 9998, con 29 de febrero), su día de la semana en UTC, el motivo (vacío, 200 caracteres después de recortar, 201, y los caracteres de control C0, DEL y C1), lo que programa un cambio como lo da la API, adónde va cada ruta de error y el estado de la navegación.
- `apps/web/src/pages/schedules/ShiftOverrides.test.tsx` (31 casos):
  - La pestaña: sale con `ShiftOverride.View` y no sin él; las dos rutas detrás de su permiso.
  - La lista: los cambios del trabajador buscado, con su día, su turno, la designación y el motivo, y un turno de una versión anterior; las plantillas que no se pueden leer; "Desde" y "Hasta" con lo que se pide, y nada mientras el rango no es válido; la página siguiente; el estado vacío, con y sin `ShiftOverride.Manage`; y el 404, el 403 y otro error.
  - El alta: desde la lista con el trabajador elegido, con `Idempotency-Key` y el motivo recortado, y el aviso de la lista; las opciones por plantilla (solo días con tramos de plantillas fijas y semanales activas) y descanso; la designación con un turno, y descanso sin ella; lo que falta, sin enviar nada, con cada enlace del resumen a un control que existe; las advertencias aceptadas solo con lo enviado (D14); el 422 de menores sin nada que aceptar; el 403, el 404, el 503 y un 400 de `body`; cada error de la API en su campo con el texto de la web; una plantilla inactiva; los dos textos de la designación; la designación que sale del resumen, y del control, al elegir descanso; el 409 en el día; y la misma llave después de una respuesta perdida, y otra para otro trabajador.

**Mutaciones de la web:** cambios a mano en `NewShiftOverridePage.tsx`, uno a la vez y revertidos:

- Sin comparar los valores del formulario con los enviados (D14): falla la prueba de las advertencias.
- La llave sin el trabajador (`keyFor(draft)`): falla la de la respuesta perdida.
- Sin `form.clearErrors('designation')` al elegir descanso: falla la de la designación que sale del resumen.
- El resumen con la designación siempre en su lista de campos: pasa, porque el error ya se borró al elegir descanso. Las dos defensas son redundantes; sin las dos, falla la misma prueba.

**Trazabilidad de 3m-2:**

| Origen | Código | Pruebas |
|---|---|---|
| UX-095 (los cambios de turno de un trabajador); RN-040 (1); RF-TUR-003 (sobrescrituras por fecha; ya registrado); `SUPUESTO` 107, 108, 114 y 115 | `ShiftOverridesPage.tsx`, `SchedulesTabs.tsx`, `override.ts` y `WorkerSearch.tsx` | `ShiftOverrides.test.tsx` (pestaña y lista); `override.test.ts` |
| RF-TUR-003 CA2 (en la web); RN-041 (`DesignatedToWork`, art. 75); 07 `POST /employees/{employeeId}/shift-overrides` (K): `Idempotency-Key`, 409 `DuplicateShiftOverride`; `SUPUESTO` 109 a 112; `PA-F2-003-5` y `PA-F2-003-13` | `NewShiftOverridePage.tsx` y `override.ts` | `ShiftOverrides.test.tsx` (alta); `override.test.ts` |
| RN-047 y D14 (advertencias a la vista, aceptadas solo por la persona); RN-051 y 3i (422 `ScheduleViolatesLaw`, que no se acepta) | `NewShiftOverridePage.tsx` y `WarningsPanel` | `ShiftOverrides.test.tsx` (advertencias y menores) |
| 07 §1.3 (cada error de la API en es-MX); 09 §2.5 (validación al salir del campo y al enviar, resumen de errores solo con controles presentes); `SUPUESTO` 113 | `NewShiftOverridePage.tsx`, `placeOfOverrideError` y `packages/i18n` | `ShiftOverrides.test.tsx` (errores); `override.test.ts` |
| Permisos `ShiftOverride.View` y `ShiftOverride.Manage` (3f); `PA-F2-003-29` | `App.tsx`, `SchedulesTabs.tsx` y `ShiftOverridesPage.tsx` | `ShiftOverrides.test.tsx` (permisos) |
| MINOR 4914101359 de #421; RN-049; `SUPUESTO` 99 | `WorkdayResult.Worked` (sin cambios) | `PremiumFlagsTests.RN_049_a_workday_without_an_effective_minute_carries_no_flag` |
| MINOR 4914102407 de #421; RN-050; `SUPUESTO` 102 | `SeventhConsecutiveDays.Of` (sin cambios) | `SeventhConsecutiveDaysTests.RN_050_a_date_with_two_workdays_counts_once_…` (2 casos) |

**Comandos y resultados (14-dic-2026), sobre `main` en `52909b6` (con #422), después de un rebase sin conflictos:**

| Comando | Resultado |
|---|---|
| `pnpm install --frozen-lockfile` | Sin cambios: el lockfile es el de `main`. |
| `dotnet build Jornada.slnx -c Release -warnaserror` | Compila: 0 advertencias y 0 errores. `openapi/v1.json` no cambia. |
| `dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build` | 404 de 404 (con 3j eran 403). |
| `dotnet format whitespace Jornada.slnx --verify-no-changes --include` con los dos `.cs` de pruebas | Sin cambios. |
| `pnpm --filter @jornada/api-client generate` | Sin cambios en el cliente generado. |
| `pnpm --filter @jornada/web typecheck` y `pnpm --filter @jornada/web lint` (`eslint . --max-warnings 0`) | Sin errores ni avisos. |
| `pnpm --filter @jornada/web test` | 68 archivos, 1335 de 1335 (`override.test.ts` 10 y `ShiftOverrides.test.tsx` 31; sin ellos, `main` en `52909b6` da 66 y 1294). |
| `pnpm --filter @jornada/i18n test`, `typecheck` y `lint` | 12 de 12, sin errores ni avisos. |
| `prettier --check` de los 9 archivos tocados en `apps/` y `packages/` | Sin cambios. Esta nota está fuera de la lista de Prettier (`.prettierignore`). |
| `python3 tools/check_rf_tests.py` y `tools/check_sec_tests.py` | Pasan: TST-090 para 25 RF y TST-093 para 24 requisitos, sin cambios en las listas. |
| `python3 tools/check_expand_contract.py --base origin/main --head HEAD` | Pasa: 0 migraciones, 0 hallazgos. |
| `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F2-003] Sobrescrituras por fecha en la web (3m-2)"` | Pasa: un commit `feat(BLK-F2-003)` y el título. |
| `DateTime.Now`, `DateTime.UtcNow`, `console.*` y `ILogger` en las líneas agregadas | Ninguno. La web no registra nada del trabajador ni del motivo. |

**Cambios a docs propuestos:** están en §17, marcados con "(3m-2)": 09 UX-095 (los cambios de turno como sección de Horarios, o en la ficha de la persona de UX-078) y 07 (cómo encuentran al trabajador el jefe, el auditor y soporte, que leen las sobrescrituras sin `GET /employees`).

**Rollback de 3m-2:** revertir el commit. No hay migración, tabla, evento ni contrato que deshacer, y la API no cambia: las sobrescrituras guardadas desde la web son las mismas que las de la API, y siguen ahí. Los dos MINOR de #421 son pruebas y se revierten con el mismo commit, sin efecto en datos.

## 13. `SUPUESTO`

1. `SUPUESTO:` **`PositionsJson` es un arreglo** con una entrada por posición desde la posición 0, así que `CycleLengthDays` es su longitud (06 solo dice "posición → `WorkScheduleVersionId` + día o `Rest`"). Una entrada es `"Rest"` o `{"workScheduleVersionId","day"}`: el turno de ese día de esa versión, con sus tramos, pausas y clasificación.
2. `SUPUESTO:` **un ciclo tiene de 2 a 366 días** y al menos un turno. El tope cabe en `smallint` y cubre un ciclo anual. Un ciclo de 1 día es una plantilla diaria, y uno sin turnos no programa nada.
3. `SUPUESTO:` **el ciclo sigue hacia atrás del ancla.** Para una fecha anterior, `pos(d)` se calcula igual, con el módulo positivo. Que la asignación empiece antes del ancla no es un error.
4. `SUPUESTO:` **el desfase de una cuadrilla va de 0 a N − 1.** Un desfase mayor equivale a uno menor y solo confunde. 06 lo guarda en `smallint`.
5. `SUPUESTO:` **en una rotación, la semana de RN-041 es la semana de calendario** desde `week_start_day` (RN-006). Sus días libres se designan como en una plantilla semanal: el domingo primero, después los demás en orden, tantos como pide `weekly_rest_days_per_6_worked`. Una semana sin días libres no tiene `RestDay`, y es justo lo que advierte el art. 69.
6. `SUPUESTO:` **el art. 69 de una rotación se mide en cada 7 días seguidos del ciclo**, desde cualquier posición, no solo en las semanas que hoy ve cada cuadrilla. Así se cubren las cuadrillas que se agreguen después y un cambio de `week_start_day`. Con un descanso por semana, equivale a "más de 6 días programados consecutivos" de RN-047. Es más estricto que mirar solo las semanas de calendario, y puede advertir de una semana que hoy no trabaja ninguna cuadrilla.
7. `SUPUESTO:` **los límites legales salen del catálogo versionado** (`weekly_rest_days_per_6_worked`, `week_start_day` y, en 3b, `daily_max_hours.*`, `weekly_max_ordinary_hours` y `minors_*`), nunca de constantes (invariante 7). El único 7 del código es el número de días de una semana.
8. `SUPUESTO:` **ninguna regla legal se acepta en silencio.** Lo que advierte (art. 61, 59, 63 y 69) se guarda solo con `acceptWarnings` y queda en `ValidationResultJson`, como en 4b-2; con `schedule_excess_action = block` en un nivel alcanzado, bloquea al asignar (`SUPUESTO` 20). Lo de menores bloquea siempre, sin `acceptWarnings` (RN-047, nivel F; RN-051; NRM-024).
9. `SUPUESTO:` **una rotación con asignaciones no cambia sus posiciones, su ancla, su longitud ni sus desfases en la misma fila** (3d y 3e, hasta `PA-F2-003-4`). Hacerlo reescribiría días pasados, y con ellos las jornadas ya calculadas. `PUT` solo cambia el nombre y el estado, y agrega cuadrillas nuevas. Un cambio de ciclo es una rotación nueva con su asignación desde una fecha.
10. `SUPUESTO:` **la forma de `flex`** (3c; corregido al implementarla): `{"flex":{"bandStart","bandEnd","coreStart"?,"coreEnd"?,"targetDailyMinutes"?,"targetWeeklyMinutes"?,"days":[…],"breaks"?:[…]}}`. `bandStart`, `bandEnd`, `coreStart` y `targetDailyMinutes` son los nombres del ejemplo de 06; `coreEnd`, `targetWeeklyMinutes`, `days` y `breaks` no salen en él. Lleva exactamente uno de los dos objetivos y los días de la semana que se trabajan. La clasificación del art. 60 de un día flexible usa el intervalo `[bandStart, bandStart + T_d]` más las pausas no computables (`SUPUESTO` 24 y 26). Este `SUPUESTO` decía antes `targetMinutes` y `weeklyTargetMinutes`, y que 06 solo nombraba `flex`, sin campos: el ejemplo de 06 sí los nombra (§16).
11. `SUPUESTO:` **los días evaluados de una rotación son los de 4b-2:** desde el primer día de su asignación (o desde hoy, al guardarla sin asignar) hasta 60 días después del más tardío entre hoy (UTC) y ese día, partiendo en cada cambio de versión legal (3b y 3e).
12. `SUPUESTO:` **los turnos de una rotación se leen en hora de reloj, en UTC,** en el primer día de cada versión legal, igual que los días de una plantilla en 4b-2. Una rotación no tiene zona. La zona real del trabajador entra con sus días (3i) y en el cálculo de la jornada.
13. `SUPUESTO:` **el art. 61 de una rotación junta las posiciones con las mismas horas y el mismo tipo** en una advertencia. Así un ciclo largo no repite la misma frase por cada día.
14. `SUPUESTO:` **el art. 59 de una rotación se mide en cada 7 días seguidos del ciclo**, como el art. 69 (`SUPUESTO` 6). Da una advertencia por racha de ventanas que exceden, con la ventana de más horas. RN-047 dice "Σ S_d de la semana" sin decir qué semana de un ciclo, y las semanas de calendario cambian con la cuadrilla y con `week_start_day`. Es más estricto que mirar solo las semanas que hoy trabaja una cuadrilla.
15. `SUPUESTO:` **un menor de 16 también es menor de 18:** `IsUnder18(d) = IsUnder16(d) ∨ d < MajorityDate`. Organization ya exige una `MajorityDate` posterior cuando hay `Age16Date` (`CK_Employee_MinorDates`); la regla solo evita que una fila incompleta deje sin el art. 178 a un menor de 16.
16. `SUPUESTO:` **un día programa trabajo en toda fecha local que tocan sus tramos.** El art. 178 prohíbe trabajar en domingo y en días de descanso obligatorio, no solo la jornada que empieza en ellos. Un turno de sábado 18:00 a domingo 01:00 programa trabajo el domingo; uno que termina a las 00:00 no. No depende de `premium_day_attribution` (RN-049, `PA-F2-003-11`), que solo atribuye la prima.
17. `SUPUESTO:` **un festivo solo está programado si el día trabaja en él** (RN-041: un festivo sin `DesignatedToWork` no espera trabajo). 3i pasa los días que programan trabajo según RN-040 (con su designación de 3f, o un turno que cruza la medianoche hacia el festivo) y los festivos que aplican al trabajador (RN-048).
18. `SUPUESTO:` **cómo se mide un periodo de un menor de 16 (art. 177).** Un periodo termina solo en un reposo de al menos `minors_u16_min_rest_hours`. Una pausa más corta no lo corta y cuenta dentro de él: el periodo va de su primer a su último minuto de trabajo, así que una pausa corta nunca lo empeora. Son reposo el hueco entre dos tramos y las pausas `Meal` y `Rest`, computables o no (el art. 64 las sigue llamando reposo). Cada pausa se coloca desde el inicio de su ventana, por su duración, como la descuenta RN-026. `Personal`, `UncountedTravel` y `Lactation` no son reposo.
19. `SUPUESTO:` **la semana de un menor es la semana de calendario** desde `week_start_day` (RN-006), con el `weekly_max_ordinary_hours` más bajo vigente en sus días, como `most_favorable` de `week_crossing_rule`. Se revisa si el trabajador es menor de 18 en algún día de ella y `minors_overtime_allowed` es falso en alguno. 3i pasa semanas completas.
20. `SUPUESTO:` **`schedule_excess_action` gobierna las cuatro filas que no son de menores** (61, 59, 63 y 69). La columna de RN-047 se titula "Acción por defecto (`P.Attendance.schedule_excess_action`: `warn` / `block`)", y lo que dice cada fila es su valor por defecto, `warn`. Con `block`, toda advertencia bloquea al asignar. La "justificación" que pide el art. 61 sin acuerdo es la aceptación con `acceptWarnings` de 4b-2. Hasta 3h ninguna rotación tiene distribución acordada, así que el art. 61 sigue la política; con acuerdo documentado (VL-02, ZG-06) advertirá siempre, con su marca de riesgo.
21. `SUPUESTO:` **un hallazgo de menores tiene la forma de una advertencia** (`ScheduleWarning`, con su día y su fecha), pero no se guarda: un bloqueo se rechaza (`ScheduleViolatesLaw`, 422 en 07), en 3e y 3i. `ValidationResultJson` no cambia de forma.
22. `SUPUESTO:` **cómo se lee `flex`** (3c):
    - `flex` reemplaza a `days` con tramos: en un horario flexible, `days` de la raíz falta, es `null` o `{}`. Un horario fijo o semanal sigue rechazando `flex`.
    - `flex.days` lista los días trabajados (`Mon` a `Sun`, de 1 a 7, sin repetir), con cualquiera de los dos objetivos.
    - `breaks` es opcional. Son las pausas de un día de plantilla (RN-026), iguales todos los días trabajados, y cada ventana se lee en su ocurrencia que toca las 24 h desde `bandStart`.
    - Las horas son `HH:mm`, cada una en su primera ocurrencia después de la anterior. La banda dura menos de 24 h y puede cruzar la medianoche.
    - `targetDailyMinutes` va de 1 a 1,440 minutos enteros y `targetWeeklyMinutes` de 1 a 10,080. Son un día y una semana del reloj, no valores legales: lo legal lo advierte RN-047 al guardar (3g). `null` es no dado.
    - El objetivo diario más las pausas que no computan dura a lo más 24 h.
    - Se rechazan los campos desconocidos o repetidos, y todo valor de otro tipo. Todos los errores salen juntos, con su ruta.
    - Se guarda en una forma canónica, con los campos en orden fijo: solo `flex` (sin `days` de la raíz), la banda, las horas núcleo (`coreStart` y `coreEnd` en `null` si no se dan), solo el objetivo que se da (`targetDailyMinutes` o `targetWeeklyMinutes`, sin el otro), los días de lunes a domingo y `breaks` siempre (vacío si no hay pausas), con todos los campos de cada pausa.
23. `SUPUESTO:` **las horas núcleo van las dos o ninguna, y empiezan dentro de la banda** (`bandStart ≤ coreStart ≤ bandEnd`; `coreEnd` después de `coreStart`, a menos de 24 h). RN-043 las escribe como el intervalo `[CoreStart, CoreEnd]`. RF-TUR-004 dice "retardo solo si entra después del fin de la banda o de las horas núcleo": con un `coreStart` después de la banda, quien entra entre los dos no tendría retardo. Así `LateRef ≤ BandEnd` siempre.
24. `SUPUESTO:` **con objetivo semanal, el día se clasifica sobre el mayor `daily_max_hours.*`** de la versión legal del día, más las pausas que no computan, desde `bandStart`. Después, `S_d = L_d` del tipo que sale, con el tope de menor de 16 (`minors_u16_daily_max_hours`, RN-046), que pasa 3i. RN-043 dice `S_d = L_d`, pero `L_d` depende del tipo, y el tipo de las horas programadas. Un intervalo más largo desde el mismo inicio solo agrega minutos nocturnos, así que ningún día de `L_d` o menos desde ahí es de un tipo más estricto, y el tipo no depende del `L_d` que decide. El exceso de la semana sobre `T_w` es de RN-081, en el cálculo.
25. `SUPUESTO:` **el faltante de horas.** Con objetivo diario es por día: `HoursShortfall = max(0, T_d − W_d)` (RN-043). Con objetivo semanal no hay faltante por día (es nulo), y por semana es `max(0, T_w − W_w)` (RF-TUR-004: "faltante de horas = objetivo − trabajadas"). 3c solo da la cifra. Qué semana se mide (la de `week_start_day`, RN-006) y si es informativo o una incidencia lo decide quien lo use; hasta que haya una clave de política, es informativo (`PA-F2-003-12`).
26. `SUPUESTO:` **el intervalo clasificado se mide en tiempo real** desde `bandStart` en la zona del día, convertido como dice RN-003 (una hora que no existe pasa al primer instante válido después; una que se repite toma la primera). `T_d` es tiempo trabajado: en Ciudad Juárez, la noche en que se adelanta el reloj, 8 h desde las 22:00 terminan a las 07:00 de reloj. Las pausas que no computan se descuentan desde el inicio de su ventana, por `min(esperado, tiempo dentro de la ventana)`, como en una plantilla (RN-026), y alargan el intervalo solo por lo que descuentan: termina en el primer instante en que el tiempo sin ellas llega al objetivo, así que una pausa que cae después no lo alarga.
27. `SUPUESTO:` **los tipos de día de un horario flexible son los de una plantilla semanal con los mismos días** (RN-041). Un día de `flex.days` es `Workday`. De los libres se designan `weekly_rest_days_per_6_worked` como `RestDay`: primero el domingo y luego en el orden de la semana desde `week_start_day`. Los demás son `NonWorkingDay`. Los "días de descanso declarados" de RN-044 son de quien no tiene horario, no de un horario flexible.
28. `SUPUESTO:` **`ShiftRotation` es `ContentImmutable`** (3d). Solo cambian `Name`, `Status`, `UpdatedAtUtc` y `UpdatedByUserId`; el ciclo (`CycleLengthDays`, `AnchorDate`, `PositionsJson`) lo protege el trigger, aun contra el dueño de la base. Es `SUPUESTO` 9 llevado a la base. 06 §5.1 no la clasifica; se sigue el criterio de 4d-1 y 4e-1 con las asignaciones, que tampoco estaban en su lista.
29. `SUPUESTO:` **`ShiftRotationCrew` es `Mutable`, y 3e solo inserta cuadrillas** (`SUPUESTO` 9). No puede ser `ContentImmutable`, porque no tiene ninguna columna que deba cambiar y el migrador exige al menos una. Tampoco `AppendOnly`, porque 06 §5.1 reserva esa clase a la evidencia y en este bloque solo lleva `DENY` lo que 06 dice. Que un desfase no cambie lo garantiza 3e, no la base.
30. `SUPUESTO:` **`ShiftOverride` y `WorkWeekDistribution` son `Mutable`**, como la configuración de 06 §5.1. La distribución, además, tiene `PUT` con `If-Match` en 07, como `HybridPattern`. La sobrescritura solo tiene `POST` en 07: 3f solo inserta mientras `PA-F2-003-5` no tenga respuesta.
31. `SUPUESTO:` **los rangos de la base** (3d). `CycleLengthDays` va de 2 a 366 (`SUPUESTO` 2). `OffsetDays` va de 0 a 365: la fila de la cuadrilla no ve la N de su rotación, así que 3e revisa que sea menor que N (`SUPUESTO` 4). `Status` es `Active` o `Inactive`, lo que 06 §1.4 da a la configuración.
32. `SUPUESTO:` **la base revisa que cada JSON lo sea, no su forma** (3d). `PositionsJson` es un arreglo (`ISJSON(…, ARRAY)`, `SUPUESTO` 1). `DefinitionJson` de una sobrescritura es cualquier valor JSON (`ISJSON(…, VALUE)`): 06 dice "tramos y pausas del día o `Rest`", y el descanso de una posición es la cadena JSON `"Rest"` (3a). `DailyMinutesJson` es un objeto o un arreglo (`ISJSON(…)`). La forma de cada uno la revisa el código que lo escribe (3e, 3f y 3h), como `DefinitionJson` de las plantillas.
33. `SUPUESTO:` **las llaves foráneas** (3d):
    - La cuadrilla cuelga de `(TenantId, Id)` de su rotación (`UQ_ShiftRotation_TenantId_Id`), como `compl.LegalHoldCategory` de su `LegalHold`. Una FK se revisa sin RLS, así que la llave con el tenant impide que una fila de B cuelgue de una de A.
    - `ScheduleAssignment.ShiftRotationId` y `WorkWeekDistributionId` reciben su FK ahora, con el tenant en la llave por la misma razón. 06 §1.2 pide FK dentro del esquema, con `NO ACTION`, y "la migración que cree cada tabla agrega la suya" (BLK-F1-019). La FK a `WorkSchedule` de 4d-1 sigue solo por id.
    - `CrewCode` de una asignación no tiene FK a la cuadrilla: 06 no la pide, y que la rotación tenga esa cuadrilla lo revisa 3e.
    - Las columnas de otros esquemas (`EmployeeId`, `EmployerId`, los `…UserId` y `DocumentAttachmentId`) no tienen FK (06 §1.2).
34. `SUPUESTO:` **las columnas son exactamente las de 06** (3d). Solo se agregan los `CHECK` de 31 y 32, las llaves alternas con el tenant y los índices `(TenantId, Name, Id)` para las listas de 3e y 3h. Sin vigencia en la rotación (`PA-F2-003-4`), sin columna para deshacer una sobrescritura (`PA-F2-003-5`) y con `DocumentAttachmentId` nulo y sin FK (`PA-F2-003-7`, como `PA-019-2`).
35. `SUPUESTO:` **el motivo de una sobrescritura es dato personal en la bitácora** (3d). 06 no lo marca, pero es texto libre sobre el día de un trabajador, y la bitácora no guarda en claro nada que pueda serlo: solo si cambió y su resumen. Ver `PA-F2-003-13`.
36. `SUPUESTO:` **cómo se guarda una plantilla flexible** (3g). Una plantilla `kind = Flexible` lleva `definition` con `flex`. Se lee con `FlexibleScheduleJson` (3c) y se guarda en su forma canónica (`SUPUESTO` 22), así que `definition` vuelve en esa forma y no como llegó. Cada tipo lee su forma: un horario flexible no lleva `days` con tramos, y uno fijo, semanal o sin horario no lleva `flex`. Una versión nueva se lee por su forma (flexible si tiene `flex`) antes de conocer su plantilla. Después, el manejador la lee por el tipo de la plantilla y da el primer error. Así, una versión de días en una plantilla flexible es 400 en `definition.flex`. El `CHECK` de 06 ya admitía `Flexible`.
37. `SUPUESTO:` **`WeeklyScheduledMinutes` y el art. 59 de una plantilla flexible** usan lo que programa la semana: `T_d × días` con objetivo diario y `T_w` con objetivo semanal (3g). Con objetivo semanal, RN-043 dice `S_d = L_d`, pero ese es el tope diario de RN-080. Sumar `L_d` de cada día daría 40 h en cinco días diurnos aunque `T_w` sea de 30 h. RN-081 toma `T_w` como la semana ordinaria.
38. `SUPUESTO:` **`DailyScheduledMinutes` de una versión flexible** es `T_d` en cada día trabajado, y va vacío con objetivo semanal (3g). Con objetivo semanal, `S_d = L_d` depende del tipo del día, de la versión legal de la fecha y, desde 3i, de la edad, así que no es una cifra de la versión. El `S_d` de cada día lo da su día efectivo.
39. `SUPUESTO:` **el tipo de una versión flexible** (`ScheduledWorkdayType`) es el más restrictivo de sus días (3g). Cada día se clasifica desde `bandStart` (`SUPUESTO` 10 y 24), en UTC, en la primera fecha de ese día de la semana desde `validFrom` y con los valores vigentes en `validFrom`, como en una plantilla (4b-2). Como la banda y las pausas son iguales todos los días, todos dan el mismo tipo.
40. `SUPUESTO:` **el art. 61 de una plantilla flexible** (3g):
    - Con objetivo diario se revisa cada día, con el texto de una plantilla: "El lunes programa 10 h y el máximo diario de una jornada diurna es de 8 h (art. 61).".
    - Con objetivo semanal, `S_d = L_d` nunca pasa el máximo. Por eso se advierte una vez, sin día, cuando `T_w` pide en promedio más que `L_d` en los días trabajados (`T_w > días × L_d`), porque ninguna semana lo cumple sin horas extra: "El objetivo semanal de 48 h en 5 días pide en promedio 9.6 h al día y el máximo diario de una jornada diurna es de 8 h (art. 61).".
    - El art. 69 es el de una plantilla con los mismos días.
41. `SUPUESTO:` **un día flexible nunca es jornada continua** (3g). `flex` no tiene `continuous`, y un día es continuo solo si su definición lo dice (BLK-F1-004). Por eso el art. 63 no se evalúa al guardar y `ScheduledHours.Continuous` es falso. Ver `PA-F2-003-14`.
42. `SUPUESTO:` **el día efectivo flexible se resuelve con la versión legal vigente en su fecha** (3g). Además de `DayRules`, lee las ocho claves de `ScheduleLimits`: la ventana nocturna, el umbral de mixta, los tres máximos diarios, el máximo semanal, el descanso de la jornada continua y los descansos por semana. Si falta una, el día no se resuelve: es una excepción, como cuando falta `DayRules`. Los tipos de día son los de 3c (`SUPUESTO` 27), con los festivos de RN-048 encima.
43. `SUPUESTO:` **lo que un día flexible pasa al cálculo** (`ScheduledHours`, 3g):
    - Un solo tramo, del inicio de la banda a su fin más tardío. El fin más tardío es el instante en que termina el objetivo de quien entra al cierre de la banda: `T_d`, o con objetivo semanal el mayor máximo diario, sin las pausas que no computan, que se descuentan como en 3c. Ese tramo da la contención de RN-004 y el "fin programado" de RN-005 (`fin + missing_clockout_grace_hours`).
    - `Effective` y `DeductedBreaks` son lo que clasifica RN-045 (el objetivo desde `bandStart`), así que el tipo de la jornada es el de 3c.
    - `Scheduled` es `S_d`.
    - `ExpectedStart = LateRef` y `ExpectedEndOrdinary` es nulo (RN-060). La banda y `LateRef` van en `ScheduledHours.Flexible`.
    - Las pausas son las de la plantilla, en su ventana del día.
44. `SUPUESTO:` **RN-004 mide la ventana de asociación desde el inicio de la banda**, y no desde `ExpectedStart = LateRef` (3g). Con una banda de más de 4 h, quien entra al abrirse quedaría fuera de su día: con banda de 06:00 a 12:00, la entrada de las 06:30 está a 5.5 h de `LateRef`. En un turno fijo da lo mismo, porque `ExpectedStart` es el inicio del primer tramo.
45. `SUPUESTO:` **RN-071 excluye solo el tiempo anterior al inicio de la banda** cuando `early_arrival_counts` es falso (3g). RN-071 dice "antes de `ExpectedStart`", y con `ExpectedStart = LateRef` excluiría tiempo dentro de la banda. Con banda de 07:00 a 10:00, la entrada de las 09:45 perdería 15 min y no daría las "8 h 05 min" de RF-TUR-004 CA1, que permite entrar en cualquier momento de la banda.
46. `SUPUESTO:` **el día efectivo flexible no tiene el tope de menor de 16 hasta 3i** (3g). `under16DailyMax` va nulo porque la edad llega con 3i. Con objetivo semanal, `S_d` es el `L_d` de su tipo. 3i lo deja sin efecto (`SUPUESTO` 83).
47. `SUPUESTO:` **el tablero y el hecho diario leen `ExpectedStart = LateRef`** de un día flexible (3g). Así lo hacen `ShiftStartLocalMinute` y `ExpectedStart` de `AttendanceDay` (04 §2.2, MET-005), y "sin registrar" llega al cierre de la banda más la tolerancia, no al abrirse. `PresenceClassifier` y `TeamToday` decían "nulo sin hora fija (flexible)"; ahora dicen `LateRef` (RN-060). No cambia código, solo esa documentación.
48. `SUPUESTO:` **la validación de RN-047 de una rotación y de su asignación se guarda en la bitácora** (3e). 06 no da a `ShiftRotation` ni a `ScheduleAssignment` las columnas `ValidationResultJson` y `AcceptedWarningsByUserId` que tiene una versión de plantilla. La entrada que crea cada una lleva `validationResult` (los días evaluados y cada advertencia, con la forma de `ValidationResultJson`) y, si hubo advertencias, `acceptedWarningsByUserId`. Así la aceptación consta y nunca es tácita (D14). El `POST /shift-rotations` devuelve `warnings`; el `GET` y la lista dan `null`. La vista de una asignación no las trae. Ver `PA-F2-003-15`.
49. `SUPUESTO:` **la asignación de una rotación se evalúa con RN-047 desde `validFrom`, y todo advierte** (3e). Los días evaluados son los de `SUPUESTO` 11. `ScheduleActions.Decide` recibe cero niveles alcanzados, así que nada bloquea. Leer `schedule_excess_action` en los niveles que alcanza una asignación necesita su alcance y las políticas de cada nivel, que `Organization.Contracts` no da, y los menores llegan con 3i (`PA-F2-003-6` y `PA-F2-003-10`). La asignación de una plantilla sigue sin evaluarse al asignar, como en 4d-1: su versión ya se evaluó al guardarse.
50. `SUPUESTO:` **el turno de una rotación es un día con tramos de una plantilla `Fixed` o `WeeklyVariable` activa** (3e). Una `Unscheduled` no tiene días, y una `Flexible` (3g) tiene banda y objetivo, no los tramos de un turno. La versión puede estar cerrada, es decir, su plantilla puede tener otra más nueva. La rotación nombra la versión y no la plantilla, así que su turno no cambia cuando cambia la plantilla, ni si después se inactiva.
51. `SUPUESTO:` **la clave de una cuadrilla** lleva de 1 a 16 mayúsculas, dígitos o `_`, y empieza con letra o dígito (`A`, `B`, `TURNO_1`). 06 le da `vc(16)` sin forma. No lleva `-` porque nombra su campo en la bitácora (`crew.{clave}`, que solo admite letras, dígitos, `_` y `.`). No lleva minúsculas porque con BIN2 `a` y `A` serían dos cuadrillas.
52. `SUPUESTO:` **una rotación lleva de 1 a 100 cuadrillas.** Es un límite del tamaño de la petición, no un valor legal. Una planta tiene pocas cuadrillas, y quien tiene un desfase propio (RF-TUR-003: "desfase por trabajador o cuadrilla") es una cuadrilla de uno.
53. `SUPUESTO:` **la asignación de una rotación siempre nombra una de sus cuadrillas** (`crewCode`). 06 no da a la asignación un desfase propio, así que el desfase es el de la cuadrilla. Un desfase "por trabajador" es una cuadrilla de uno asignada a ese trabajador. `crewCode` sin rotación es 400.
54. `SUPUESTO:` **el turno de un día es el día nombrado de la versión, puesto en la fecha de la posición** (3e). `{"workScheduleVersionId","day":"Mon"}` toma los tramos y las pausas del lunes de esa versión y los pone en la fecha de la posición, sea cual sea su día de la semana, en la zona del trabajador (RN-003). El día solo elige qué tramos se usan. El tipo de día (RN-041) es el del ciclo (3a), no el de la plantilla.
55. `SUPUESTO:` **una rotación inactiva no se asigna de nuevo, y sus asignaciones siguen.** Inactivarla no reescribe días. Para dejar de usarla, se termina cada asignación (`POST /schedule-assignments/{id}/end`).
56. `SUPUESTO:` **agregar una cuadrilla no reevalúa RN-047.** Los art. 61, 63, 59 y 69 de una rotación se miden en cada 7 días seguidos desde cualquier posición (`SUPUESTO` 6 y 14), así que una cuadrilla nueva no agrega hallazgos. Su `ETag` sí cambia, y la bitácora registra la cuadrilla.
57. `SUPUESTO:` **solo un alcance sobre todo el tenant crea o cambia una rotación**, como las plantillas (4b) y las asignaciones (4d-1). Una rotación es un objeto de todo el tenant que puede seguir cualquier trabajador. Quien tiene `Policy.View` en un alcance menor las lee todas, porque no llevan datos de trabajadores.
58. `SUPUESTO:` **`/work-schedules` devuelve el `id` de cada versión** (3e). 07 no da el esquema de la respuesta, y sin el id un cliente no puede nombrar el turno de una posición (`positions[i].workScheduleVersionId`). Es un campo nuevo en la respuesta: lo que ya se leía no cambia.
59. `SUPUESTO:` **la web solo nombra la rotación en la lista de asignaciones** ("Rotación, cuadrilla B"). Sin esto, una asignación sin plantilla saldría como "Plantilla no disponible". Crear y asignar rotaciones en la web es de UX-095 (3m en adelante).
60. `SUPUESTO:` **el `ScheduleKind` de un día de rotación es `Rotating`**, en turno o en descanso, sea cual sea la plantilla del turno (04 §2.2). `ScheduleTemplateId` del hecho diario es la plantilla del turno del día, y es nulo en un descanso.
61. `SUPUESTO:` **`DefinitionJson` de una sobrescritura tiene la forma de una posición de rotación** (3f): `"Rest"` o `{"workScheduleVersionId","day"}`, el turno del día nombrado de una versión. 06 dice "tramos y pausas del día o `Rest`": el turno nombra el día de una versión que no cambia, en vez de copiar sus tramos y pausas, igual que una posición (`SUPUESTO` 1 y 32). Los tramos se ponen en la fecha de la sobrescritura y en la zona del trabajador (`SUPUESTO` 54). Se guarda en la forma canónica de 3a, y una fila que el módulo no lee es una fila rota, no un día sin horario.
62. `SUPUESTO:` **la versión de una sobrescritura sigue la regla de `SUPUESTO` 50.** Debe existir en el tenant (si no, 404), ser de una plantilla `Fixed` o `WeeklyVariable` activa (si no, 400 en `definition.workScheduleVersionId`) y tener tramos el día nombrado (si no, 400 en `definition.day`). Puede ser una versión cerrada.
63. `SUPUESTO:` **una sobrescritura no mueve el descanso semanal** (RN-041). Un descanso deja el `RestDay` como está y convierte cualquier otro día en `NonWorkingDay`, o en `Holiday` si hay festivo: no crea un `RestDay` nuevo. Un turno en el `RestDay` lo deja `RestDay` con el turno programado: trabajar en él sigue siendo descanso laborado (RN-049 `RestDayWorkMinutes`, art. 73), y RN-047 lo advierte por el art. 69. En los indicadores de 04 el día no entra en `PROG`, porque es `RestDay`, y así no cuenta como falta si no se trabaja: el art. 73 no obliga a trabajar el día de descanso. Cambiar el día de descanso de una semana es `PA-F2-003-17`.
64. `SUPUESTO:` **la designación de un festivo para laborar** (art. 75; RN-041 `DesignatedToWork`) va solo con un turno y en un día de descanso obligatorio del trabajador: los festivos de su día efectivo, nacionales y de su calendario (RN-048). Un turno en un festivo la necesita: sin ella no programaría nada (RN-041), así que es 400 y no un turno perdido. El día designado sigue siendo `Holiday`, o `RestDay` si ya lo era, con `DesignatedToWork` y el turno programado. Un descanso en un festivo lo deja festivo.
65. `SUPUESTO:` **la sobrescritura es de un día en que el trabajador tiene relación laboral y adscripción vigentes**, que es lo que da un día a RN-040; si no, es 400 en `workdayDate`. Puede ser un día pasado, como una asignación. El bloqueo en periodo cerrado (RF-TUR-010 CA2, RN-224) llega con BLK-F3-001. Una sobrescritura de un día ya calculado no lo recalcula sola (`SUPUESTO` 69).
66. `SUPUESTO:` **RN-047 de una sobrescritura mide lo que agrega, y todo advierte** (3f). Usa los valores legales del día. En el día revisa los art. 61 y 63 del turno. En su semana de calendario (`week_start_day`, RN-006), el art. 59 solo si la sobrescritura sube las horas de una semana que queda sobre el máximo, y el art. 69 solo si le quita un `RestDay` sin turno y queda con menos de `weekly_rest_days_per_6_worked`. También advierte por el art. 69 si el día, que la sobrescritura programa, hace más de 7 − `weekly_rest_days_per_6_worked` días programados seguidos, aunque crucen dos semanas. Los días alrededor se leen con su horario efectivo, también con sus otras sobrescrituras. Cada advertencia aplica desde la fecha del cambio. `ScheduleActions.Decide` recibe cero niveles alcanzados, así que todo advierte, como al asignar una rotación (`SUPUESTO` 49). La política del trabajador y los menores llegan con 3i (`PA-F2-003-6` y `PA-F2-003-10`).
67. `SUPUESTO:` **quién crea y lee una sobrescritura** (3f). Hay dos permisos nuevos en `API-Admin-Policies` (matriz versión 9). `ShiftOverride.View` lo tienen el jefe sobre su equipo, RH y el auditor sobre su alcance, el administrador y soporte. `ShiftOverride.Manage` lo tienen el jefe sobre su equipo, RH sobre su alcance y el administrador. La fila de 07 dice "MGR, HR"; el administrador tiene todo el grupo y la lectura sigue al grupo (AUD O R, SUP R), como en las demás filas. `Policy.View` y `Policy.Manage` no sirven porque no son del jefe. 07 §2.3 no da `API-Admin-Policies` al jefe (§16, hueco 37). El trabajador debe estar en el alcance de quien llama. Uno fuera de él es 404, igual que uno de otro tenant o que no existe (07 §1.3 y §2.2), para que un jefe no sepa si existe el trabajador de otro equipo.
68. `SUPUESTO:` **un segundo `POST` del mismo día es 409 con el código nuevo `DuplicateShiftOverride`** (`PA-F2-003-5`). 07 §1.3 no tiene un código para esto. El mensaje dice dónde consultar la que ya existe. Se revisa antes de escribir, y por la llave única de 3d cuando llegan dos a la vez.
69. `SUPUESTO:` **una sobrescritura no publica evento.** 07 §5.2 no tiene uno para ella, y `ScheduleAssignmentChangedV1`, el de las asignaciones, todavía no tiene consumidor (ADR-IMP-008). Por eso no pone su día en `att.RecalcQueue`: el día de una jornada ya calculada toma el turno nuevo cuando otra causa lo recalcula, igual que hoy con un cambio de asignación. Cuando haya consumidor, la sobrescritura necesita su evento o el de las asignaciones (§16, hueco 39).
70. `SUPUESTO:` **el `ScheduleKind` de un día con sobrescritura** (04 §2.2) es `Rotating` si la asignación que reemplaza es de una rotación, y `Fixed` en cualquier otro caso: un turno o un descanso conocido de antemano, sea cual sea la plantilla asignada. `ScheduleTemplateId` del hecho diario es la plantilla del turno de la sobrescritura, y es nulo en un descanso.
71. `SUPUESTO:` **el contexto del día separa la asignación de la sobrescritura** (3f). `ScheduleOfDay.Assignment` sigue siendo la asignación de RN-040 paso 2, la que la sobrescritura reemplaza ese día. `Override` (`ShiftOverrideOfDay`) es la sobrescritura, y los valores calculados `WorkScheduleId` y `VersionId` dicen qué rige el día: los de la sobrescritura si la hay, o los de la asignación. Con sobrescritura, el día no es "sin horario" (RN-044), aunque la asignación lo sea. Attendance lee esos dos valores (`ScheduleVersionId` del hecho diario).
72. `SUPUESTO:` **el motivo es texto tal cual y `ApprovedByUserId` queda nulo** (3f). `reason` lleva de 1 a 200 caracteres sin caracteres de control, y se guarda recortado; la bitácora solo guarda su resumen (`SUPUESTO` 35, `PA-F2-003-13`). 06 da `ApprovedByUserId` sin decir quién aprueba ni cuándo. 07 no tiene un paso de aprobación, y quien crea la sobrescritura ya tiene el permiso para hacerlo, así que la columna queda nula y el cuerpo no la acepta (400 por campo desconocido). Ver `PA-F2-003-16`.
73. `SUPUESTO:` **la lista de sobrescrituras de un trabajador** va por fecha y después por id. `from` y `to` son opcionales e incluyentes, y `to` antes de `from` es 400. `limit` va de 1 a 200 (50 por omisión), con `nextCursor`, que solo sirve para el mismo trabajador y el mismo rango (07 §1.5). Da `warnings: null`.
74. `SUPUESTO:` **la validación de RN-047 de una sobrescritura se guarda en la bitácora** (3f), como la de una rotación (`SUPUESTO` 48). 06 no da a `ShiftOverride` las columnas `ValidationResultJson` y `AcceptedWarningsByUserId`. La entrada `ShiftOverrideCreated` lleva `validationResult` (el día evaluado y cada advertencia) y, si hubo advertencias, `acceptedWarningsByUserId`. El `POST` devuelve `warnings`; la lista da `null`.
75. `SUPUESTO:` **RN-047 de una sobrescritura cuenta los días flexibles con su `S_d`** (3f, sobre 3g). Un día de una plantilla flexible alrededor del cambio es un día programado (art. 69) y suma su `S_d` a la semana (art. 59): `T_d` con objetivo diario y, con objetivo semanal, el `L_d` del día, como lo escriben RN-043 y RN-047 ("Σ S_d de la semana"). Con objetivo semanal eso puede advertir de una semana que `T_w` no excede, porque al guardar la plantilla la semana es `T_w` (`SUPUESTO` 37; §16, hueco 27). Es la opción conservadora: solo advierte, nunca bloquea, y se guarda con `acceptWarnings`. Un día flexible nunca es `RestDay`, y una sobrescritura lo reemplaza entero: el día queda sin banda.
76. `SUPUESTO:` **a un cambio solo se le cobra lo que él programa** (3i). Cuenta lo que cae en los días que rige: los de una asignación que gana en ellos (sin sobrescritura ni otra asignación más específica, RN-040), los de una versión vigente en ellos, o el día de una sobrescritura. Para el máximo semanal cuenta también la semana de esos días, aunque el exceso venga en parte de otros días de ella. Lo prohibido que otro horario ya programaba al menor en otros días no bloquea el cambio. La alternativa, rechazar cualquier cambio mientras el horario del menor tenga algo prohibido, impediría guardar justo el cambio que lo corrige.
77. `SUPUESTO:` **los días que se revisan son los de RN-047** (3i; `SUPUESTO` 11). Van del primer día que rige el cambio hasta 60 días después del más tardío entre hoy y ese día. Terminan antes del fin de una asignación (`validTo`) y el día en que el trabajador cumple 18. Se leen en semanas completas de `week_start_day`, más el día siguiente, al que puede llegar un turno de noche, para que el máximo semanal sume todos sus días. Se leen a lo más un año hacia atrás desde el último día (`EffectiveSchedules.MaxDays`), y desde el primer día que rige el cambio si el catálogo no cubre el inicio de su semana. Lo que el cambio programe después de esos días no se revisa al guardarlo (`PA-F2-003-19`).
78. `SUPUESTO:` **a quién alcanza un cambio** (3i). Una asignación alcanza a cada menor que pertenece a su destino en algún día revisado. Los miembros de un grupo de políticas o de un equipo, y los adscritos a un centro, cuentan en las fechas de su membresía o adscripción (`[ValidFrom, ValidTo)`). Los de una relación laboral con la razón social, o con cualquiera del tenant, cuentan del alta a la baja, las dos incluidas (RF-ADM-015 CA1). Una versión alcanza a los menores de cada asignación de su plantilla vigente en algún día revisado. Después, el día efectivo de cada menor dice qué días rige el cambio. Se revisa un menor tras otro, por id, y el primero con un hallazgo da el 422.
79. `SUPUESTO:` **la consulta de menores minimiza** (3i; D36; 08 §3). `IMinorWorkers` da solo el id y las dos fechas de RN-051 de quien tiene menos de 18 en alguna fecha pedida, nada de los demás, y `Age16Date` solo si es posterior a la primera fecha pedida. Ningún llamador escribe esas fechas, ni que un trabajador es menor, en logs, telemetría, eventos, el texto libre de la bitácora o un *problem detail*. Es una interfaz aparte de `IOrganizationQueries`, como `IReportStructure`, para que solo la usen Scheduling y Attendance.
80. `SUPUESTO:` **cómo leen las reglas de menores un día flexible** (3i, sobre 3c y 3g). Es un tramo desde el inicio de la banda que dura su `S_d`, con sus pausas, igual que lo clasifica 3c: lo más temprano que puede trabajarse. Para domingo y festivo cuenta también el día al que llega la última entrada posible (`FlexibleDay.LatestEnd`, el cierre de la banda más `S_d`). Así, un día flexible de 6 h es para un menor de 16 un periodo de 6 h sin reposo (art. 177). Un horario flexible solo se le asigna si su `S_d` no pasa de `minors_u16_max_period_hours`, porque `flex` no tiene pausas que partan el día en periodos.
81. `SUPUESTO:` **el 422 nombra las reglas y nada del trabajador** (3i; 08 §3). El texto nombra cada regla una vez, en el orden de los hallazgos, sin el trabajador, sus fechas ni los días. Con un destino de grupo no dice a qué menor alcanza: quien asigna con alcance de todo el tenant puede revisar a los trabajadores del destino en su ficha. Con un destino `Employee` o una sobrescritura, el 422 dice que ese trabajador es menor a quien ya puede programarlo, que es inevitable para explicar el rechazo.
82. `SUPUESTO:` **una asignación y una versión se revisan después de escribirse, en la transacción del comando** (3i). Así el día efectivo de cada menor las lee como quedarían guardadas (RN-040), y el 422 revierte la transacción (05 §3.5): no quedan la fila, el cierre de la versión anterior, el evento ni la entrada de bitácora. Una sobrescritura se revisa antes de escribirse, con el día cambiado en memoria, porque 3f ya lo calcula para RN-047.
83. `SUPUESTO:` **la edad sale de Organization para la fecha de cada día** (3i). En la jornada, `UnderSixteen` y `UnderEighteen` se leen una vez por cálculo, con los días de alrededor (±3), y `UnderEighteen` es verdadero si `UnderSixteen` lo es, aunque no haya `MajorityDate`. Con objetivo semanal, el `S_d` de un día flexible de un menor de 16 es `min(L_d, minors_u16_daily_max_hours)` (RN-046). Esto deja sin efecto `SUPUESTO` 46. `UnderEighteen` todavía no cambia ninguna cifra: lo lee `MinorOvertime`, que clasifica BLK-F2-011.
84. `SUPUESTO:` **3i solo revisa los tres cambios del plan:** asignar, sobrescribir y versionar una plantilla. Crear una plantilla o una rotación no programa a nadie, y `PUT /shift-rotations` no cambia sus turnos (`SUPUESTO` 9). Terminar una asignación (`POST /schedule-assignments/{id}/end`) y los cambios de Organization (entrar a un equipo, una adscripción nueva, capturar las fechas de un menor después) pueden hacer que le rija a un menor un horario prohibido, y no se revisan (§16, hueco 46). Lo que pase se registra igual (D18) y lo alerta BLK-F2-011.

Los números del 85 al 89 quedan libres: la 3i tomó del 76 en adelante, y 3m-1 empieza en el 90.

90. `SUPUESTO:` **la vista previa de 4 semanas se calcula en el navegador** (3m-1). Usa RN-042, `pos(d) = ((d − ancla) + desfase) mod N` con el módulo positivo (`SUPUESTO` 3), igual que `ShiftRotationCycle` de 3a; `rotation.test.ts` la compara con recorrer el ciclo día por día. Da 28 días desde la fecha ancla, o desde la que se elija en "Ver desde", con el día del ciclo de cada cuadrilla y su turno o descanso. No da el descanso semanal designado (RN-041), los festivos, las sobrescrituras ni a quién se asignó cada cuadrilla, porque 07 no tiene un endpoint de vista previa ni de horario efectivo (§16, hueco 10). Su texto de ayuda lo dice (`PA-F2-003-25`).
91. `SUPUESTO:` **un día del ciclo se elige de una lista** (3m-1): "Descanso" o un día con tramos de la última versión de una plantilla activa `Fixed` o `WeeklyVariable`, agrupados por plantilla ("MATUTINO · Lunes, 06:00 a 14:00"). Es lo que acepta 3e (`SUPUESTO` 50). La lista sale de `GET /work-schedules`, que da la última versión de cada plantilla, así que una versión anterior no se puede elegir aunque 3e la acepte. Una posición guardada que nombra una versión anterior se muestra como "Lunes de una versión anterior de su plantilla".
92. `SUPUESTO:` **ayudas al escribir una rotación nueva** (3m-1). Empieza con 2 días sin elegir y la cuadrilla A con desfase 0. "Agregar día" copia el turno o descanso del último día. Una cuadrilla nueva toma la primera letra libre de la A a la Z, con el desfase vacío y el foco en él. La clave se envía recortada y en mayúsculas. Nada de esto cambia lo que valida la API.
93. `SUPUESTO:` **el error de un día o de una cuadrilla aparece al salir de su campo o al enviar** (3m-1; 09 §2.5). `useFieldArray` revisa todo el arreglo al agregar o quitar una fila, y mostrar esos errores en filas que nadie ha tocado sería validar antes de salir del campo. Agregar o quitar un día vuelve a revisar las cuadrillas, porque el rango de los desfases depende de N.
94. `SUPUESTO:` **una rotación se nombra por su nombre** (3m-1). 06 ENT-ShiftRotation no tiene código, a diferencia de una plantilla, así que la lista, el detalle, el selector de la asignación y su aviso usan `name`.
95. `SUPUESTO:` **la edición envía las cuadrillas guardadas tal como están** (3m-1; `SUPUESTO` 9). La página no deja quitarlas ni cambiar su clave o su desfase, y el `PUT` las manda junto con las nuevas, porque 3e responde 409 `ShiftRotationCrewImmutable` si falta o cambia una. El ciclo y el ancla se muestran sin controles. Dejar de usar una rotación es inactivarla (`SUPUESTO` 55); no se borra.
96. `SUPUESTO:` **el formulario de asignación pregunta qué se asigna** (3m-1): una plantilla o una rotación, con botones de opción, porque una asignación lleva una plantilla o una rotación con su cuadrilla (3e; `SUPUESTO` 53). Con una rotación solo salen las activas (`SUPUESTO` 55), y la cuadrilla se elige de las suyas. Desde "Asignar" en el detalle llega con la rotación y la cuadrilla elegidas (`?rotacion=…&cuadrilla=…`). Sin esos parámetros empieza en "Una plantilla", como antes de 3m-1.
97. `SUPUESTO:` **rutas y permisos de las rotaciones** (3m-1): `/configuracion/horarios/rotaciones`, `…/nueva`, `…/:rotationId` y `…/:rotationId/editar`. Ver pide `Policy.View`, y crear o cambiar pide `Policy.Manage`, los permisos de `/shift-rotations` (3e; `SUPUESTO` 57). La página solo oculta lo que la sesión no puede hacer: la barrera es la API (AI-01 §4, invariante 1).
98. `SUPUESTO:` **las banderas de RN-049 son de la fecha de la jornada** (3j; S-05 y VL-04 de 03). `P.Attendance.premium_day_attribution` solo admite `workday_date` en el catálogo de políticas (`PolicyCatalog`), así que el cálculo no la lee: no hay otro valor que seguir. `IsSundayWork`, `RestDayWorkMinutes` y `HolidayWorkMinutes` salen de la `WorkdayDate` y de su `DayKind`, y los minutos de cada fecha calendario siguen en `CalendarSplitJson` para que nómina decida (`PA-F2-003-11`). Si el catálogo llega a admitir otro valor, el cálculo tendrá que leerlo y subir `CalculationVersion`.
99. `SUPUESTO:` **`W_d > 0` se mide en minutos enteros** (3j; 03 §0.1, "minutos" = `floor(segundos/60)` una sola vez). Una jornada con menos de un minuto efectivo (abierta, incompleta o de 59 s) no lleva banderas. `min(W_d, L_d)` se toma de los minutos enteros de cada uno, como las demás columnas de minutos de la fila.
100. `SUPUESTO:` **un festivo que cae en el descanso semanal da `RestDayWorkMinutes`, no `HolidayWorkMinutes`** (3j; RN-041). RN-041 deja ese día como `RestDay` con `IsHoliday`, y RN-049 lee el `DayKind`. Así no se cuentan dos veces los mismos minutos, y nómina ve que también era festivo en `IsHoliday`, que la fila y la exportación ya llevan (`PA-F2-003-26`).
101. `SUPUESTO:` **cada jornada de un turno doble tiene sus propias banderas** (3j; RN-005). RN-049 las define "por jornada con `W_d > 0`", así que dos jornadas de 300 min en un descanso dan 300 y 300. RN-080 escribe `Premium_d = min(W'_d, L_d)` por fecha, que daría 480 entre las dos y 120 de extra. 3j sigue RN-049, que es la regla de las columnas; BLK-F2-011, que calcula la extra, tendrá que decidir (`PA-F2-003-27`; hueco 53).
102. `SUPUESTO:` **el 7.º día consecutivo es cada 7.ª fecha de una racha** (3j; RN-050). La racha puede durar `7 − weekly_rest_days_per_6_worked` fechas con `W_d > 0`, el mismo conteo que usa RN-047 al cambiar un horario (3f, "> 6 días programados consecutivos"). Con el valor del catálogo (1), es la 7.ª fecha de RN-050. La fecha siguiente empieza otra cuenta: una racha de 14 fechas tiene dos, la 7.ª y la 14.ª (`PA-F2-003-28`). Una fecha con dos jornadas cuenta una vez, y tiene trabajo en descanso si alguna de las dos lo tiene.
103. `SUPUESTO:` **el 7.º día se calcula, pero no se guarda** (3j; RN-050; CP-19 (c)). `SeventhConsecutiveDays.Of` es pura y el recálculo todavía no la llama. La alerta `SeventhConsecutiveDay` va en `att.ComplianceAlert`, que es de BLK-F2-011, y `WorkedWithoutWeeklyRest` no tiene columna en 06 (hueco 8). El "salvo que ese día ya tenga `RestDayWorkMinutes`" se aplica solo a la bandera: la alerta se levanta igual, como piden CP-19 (c) (`SeventhConsecutiveDay`, y el domingo `RestDay` con 480) y MET-026 (`D7` = 1). BLK-F2-011 la llamará con las jornadas de cada racha, hasta su primera fecha.
104. `SUPUESTO:` **las filas de antes de 3j se corrigen con el siguiente recálculo de su fecha** (3j). `att.WorkdayRecord` es una proyección que se recalcula (06: "todo lo derivado es proyección recalculable"), no append-only. `CalculationVersion` pasa a 3 para distinguir una fila de la versión 1 o 2, que tiene las banderas en 0 y falso sea cual sea el día. Ningún barrido ni migración las reescribe, porque todavía no hay datos productivos. Cada una se corrige, con una revisión nueva, cuando su fecha se recalcula por el camino de siempre (`WorkdayInputsChangedV1`, `att.RecalcQueue` y `RecalculateWorkdaysJob`). Es lo mismo que se hizo con la versión 2 (BLK-F1-020, 20h).
105. `SUPUESTO:` **sin migración** (3j). Las tres columnas existen desde BLK-F1-017 (17c-1). `RestDayWorkMinutes` y `HolidayWorkMinutes` conservan su `HasDefaultValue(0)`, e `IsSundayWork` sigue siendo `bit` sin valor por defecto, así que el modelo de EF no cambia y `dotnet ef migrations has-pending-model-changes` no da cambios.
106. `SUPUESTO:` **un menor tiene las mismas banderas, con su `L_d`** (3j; RN-051). RN-049 no lo excluye, y `L_d` es el que RN-046 le da (`minors_u16_daily_max_hours` para un menor de 16, desde 3i): un menor de 16 con 8 h en su descanso da 360 de `RestDayWorkMinutes`. La alerta alta del trabajo de un menor en domingo, festivo o descanso (RN-051; MET-027, "menores → alerta alta") es de BLK-F2-011.
107. `SUPUESTO:` **los cambios de turno son una pestaña de Horarios** (3m-2; UX-095). El plan del bloque pone las sobrescrituras en UX-095 completo (10 BLK-F2-003, §1), pero 09 UX-095 no las nombra entre sus pestañas (hueco 54). Van después de "Asignaciones", porque una sobrescritura gana a la asignación de un día (RN-040), con las rutas `/configuracion/horarios/cambios` y `…/cambios/nuevo`. Se llaman "cambios de turno", como el "cambio de turno autorizado" de RF-TUR-003, y no "sobrescrituras". La pestaña sale con `ShiftOverride.View` sobre otras personas; ver pide `ShiftOverride.View`, y crear, `ShiftOverride.Manage`, los permisos de 3f (`SUPUESTO` 67). La página solo oculta lo que la sesión no puede hacer: la barrera es la API (AI-01 §4, invariante 1). La alternativa es la pestaña "Modalidad y horario" de la ficha de la persona (UX-078), que todavía no existe.
108. `SUPUESTO:` **el trabajador se busca con la búsqueda de las políticas** (3m-2; `WorkerSearch`, la de "Ver política efectiva de…" de UX-096), que lee `GET /employees` con `status=Active`: solo el nombre y el número, nunca la CURP, el RFC o el NSS. Esa lista pide `Organization.Manage` (RH y administración), así que el jefe, el auditor y soporte, que tienen `ShiftOverride.View` (y el jefe, `ShiftOverride.Manage`) sobre su alcance, ven el error de la búsqueda: la pantalla sirve a RH y a la administración, que es lo que dice 09 para UX-095 ("Admin, RH") (`PA-F2-003-29`; hueco 55). Tampoco se encuentra a un trabajador dado de baja; sus cambios siguen en la API.
109. `SUPUESTO:` **los turnos que se eligen son los de una posición de rotación** (3m-2; `SUPUESTO` 50, 61, 62 y 91): un día con tramos de la última versión de una plantilla `Fixed` o `WeeklyVariable` activa, agrupados por plantilla, o descanso. Cualquier día de la semana: el turno del lunes de una plantilla se puede programar un miércoles, como permite 3f. Un cambio que nombra una versión anterior se muestra con su día ("Martes de una versión anterior de su plantilla").
110. `SUPUESTO:` **la persona marca la designación del festivo** (3m-2; RN-041, art. 75; `SUPUESTO` 64). La casilla solo sale con un turno, y al elegir descanso se desmarca y pierde su error. La web no sabe qué días son festivos del trabajador: dependen de su calendario (RN-048), y 07 no da su horario efectivo (hueco 10). El 400 en `isHolidayWorkDesignation` se explica por lo que se envió: con la designación, "ese día no es festivo para el trabajador"; sin ella, "ese día es festivo: márcalo o programa descanso".
111. `SUPUESTO:` **el motivo es opcional, de una línea** (3m-2; `SUPUESTO` 72; `PA-F2-003-13`). Es un campo de texto de una línea, no un área de texto, porque la API rechaza los caracteres de control (un salto de línea, un tabulador). Se valida y se envía recortado, y vacío no se envía. El texto de ayuda pide no escribir datos de salud ni otros datos personales, porque lo ve quien consulta los cambios del trabajador. Mientras el dueño no decida `PA-F2-003-13`, no hay catálogo de motivos.
112. `SUPUESTO:` **sin editar ni deshacer** (3m-2; `PA-F2-003-5`). La lista no tiene acciones por fila. UX-095 no pide decir que un cambio no se edita, así que la página no lo anuncia; solo el 409 `DuplicateShiftOverride` dice que el trabajador ya tiene un cambio ese día y que lo revise en la lista o elija otro día.
113. `SUPUESTO:` **los errores de la API se dicen con textos de la web** (3m-2; 07 §1.3). Cada ruta de error de `POST /employees/{employeeId}/shift-overrides` tiene su texto en `packages/i18n`, que no repite el de la API: `workdayDate` (sin relación laboral o adscripción vigentes, o un hueco del catálogo normativo), `definition` (una plantilla inactiva o que ya no es fija ni semanal variable), `definition.day`, `isHolidayWorkDesignation` (`SUPUESTO` 110) y `reason`. El 404 tiene un solo texto para el trabajador y la versión, porque los dos responden `NotFound`. Las advertencias de RN-047 se muestran con el texto de la API, que es su contenido, como en 3m-1. Una ruta que la web no conoce (`body`, un campo que no envía) da el error estándar, sin el texto de la API.
114. `SUPUESTO:` **la lista se lee por trabajador** (3m-2; 07: la ruta es de un trabajador). "Desde" y "Hasta" son opcionales y van como `from` y `to`; se validan en el navegador (una fecha de 1900 a 9998 y la final no antes de la inicial), y mientras no son válidas no se pide nada ni se muestra la lista leída sin ellas. Lee páginas de 200 (`limit`) con "Ver más cambios". Los nombres de las plantillas salen de `GET /work-schedules` (`Policy.View`); si no se pueden leer, cada turno dice su día y "plantilla no disponible".
115. `SUPUESTO:` **el trabajador pasa entre la lista y el alta en el estado de la navegación** (3m-2), con su id y su etiqueta (nombre y número), y el día guardado para el aviso de la lista. No va en la URL, para que el nombre no quede en las direcciones del historial ni en los registros del servidor web. Si la página se abre sin ese estado (un enlace directo), empieza sin trabajador.

## 14. `PREGUNTA ABIERTA`

1. `PREGUNTA ABIERTA (PA-F2-003-1):` **¿Toda posición de descanso de una rotación es `RestDay`?** Para un ciclo 4×4 (cuatro días de trabajo y cuatro de descanso), ¿son descanso semanal los cuatro días, o solo los que se designan (y los demás `NonWorkingDay`, donde trabajar es tiempo extra y no "descanso laborado")? RN-041 habla de "días libres de la semana" de un horario, y RF-TUR-008 dice que los descansos "se derivan del horario o la rotación". Elección conservadora (3a): solo los designados por semana de calendario, igual que en una plantilla. Así no se inflan `RestDayWorkMinutes` ni la prima del art. 73. El 7.º día de RN-050 sigue protegiendo.
2. `PREGUNTA ABIERTA (PA-F2-003-2):` **¿Quién declara los días de descanso de quien no tiene horario** (RN-044, RF-TUR-013) y dónde se guardan? Viene abierta desde BLK-F1-004 (el campo `restDays`). Mientras, sin horario no hay `RestDay`.
3. `PREGUNTA ABIERTA (PA-F2-003-3):` **¿Cómo es `flex`?** Falta definir los campos que el ejemplo de 06 no tiene (`coreEnd`, el objetivo semanal, los días y las pausas), si las horas núcleo pueden ser solo un inicio, qué días se trabajan con objetivo semanal y cómo se clasifica el día (art. 60) antes de conocer la hora real. Elección conservadora: `SUPUESTO` 10 y 22 a 27, que 3c implementa (§4).
   - La alternativa para la clasificación es el tipo más estricto de cualquier entrada dentro de la banda (desde `LateRef`). Protege más a quien entra tarde cuando la banda llega a la noche, pero programa un `L_d` más bajo a quien entra temprano. Cambia una línea de `FlexibleSchedule.Resolve`.
   - Con objetivo semanal, la alternativa a `SUPUESTO` 24 es repartir `T_w` entre los días trabajados como `S_d`, en vez de `L_d`.
4. `PREGUNTA ABIERTA (PA-F2-003-4):` **¿Se versiona una rotación?** 06 no le da vigencia y 07 permite `PUT /shift-rotations`. Elección conservadora: `SUPUESTO` 9.
5. `PREGUNTA ABIERTA (PA-F2-003-5):` **¿Cómo se deshace o reemplaza una sobrescritura?** 07 solo tiene `GET/POST /employees/{employeeId}/shift-overrides`, y 06 la hace única por día. Elección conservadora: un segundo `POST` del mismo día es 409. Deshacerla espera la respuesta; mientras, se corrige con otra sobrescritura en otro día o con una corrección de la jornada. 3f la sigue: el 409 lleva el código nuevo `DuplicateShiftOverride` (`SUPUESTO` 68).
6. `PREGUNTA ABIERTA (PA-F2-003-6):` **¿Qué se bloquea para un menor al programar?** RN-047 dice "< 18: domingo o festivo programado". 10 dice "domingo o con extra". 07 dice "`block` en menores" en `/work-schedules`, pero una plantilla no tiene trabajador. Elección conservadora:
   - Se bloquea toda asignación, sobrescritura o versión que, para un menor alcanzado en la fecha, programe domingo o festivo, `S_d > L_d` o una semana sobre el máximo (lo que sería extra programada).
   - Si es menor de 16, también lo que pase de 6 h al día o de 3 h seguidas sin reposo de 1 h.
   - Lo que se asigna a un equipo, centro, razón social u organización se evalúa contra cada menor que alcanza.
   - La plantilla sola no bloquea.
   - 3b lo implementa como funciones puras (`MinorScheduleRules` y `ScheduleActions`, §3). A quién alcanza una asignación lo resuelve 3i.
7. `PREGUNTA ABIERTA (PA-F2-003-7):` **¿Cuál es el documento de una distribución acordada antes de BLK-F2-010?** Las opciones son las de `PA-019-2`: (a) una carga mínima de adjuntos; (b) una referencia en texto con su `SUPUESTO`; (c) esperar a BLK-F2-010. Sin documento, la distribución no cuenta como acuerdo y el exceso diario del art. 61 se trata como no documentado (advertencia y justificación, RN-047).
8. `PREGUNTA ABIERTA (PA-F2-003-8):` **¿Hay tolerancias por plantilla?** RF-TUR-001 y UX-095 las ponen en la plantilla. 03 §12.3 y 06 solo las tienen como políticas por nivel. Además, la "ventana de marcaje anticipado" de RF-TUR-007 no tiene clave. Elección conservadora: solo las políticas que ya existen; la plantilla las muestra, pero no las cambia.
9. `PREGUNTA ABIERTA (PA-F2-003-9):` **¿Dónde va la lista "Impacto 2027"** de RF-TUR-012 CA1: en este bloque (UX-095), en el tablero de cumplimiento (BLK-F2-011) o en ambos?
10. `PREGUNTA ABIERTA (PA-F2-003-10):` **¿En qué nivel se lee `schedule_excess_action`** cuando la plantilla o la rotación no tiene trabajador? Elección conservadora: al guardar una plantilla o rotación se advierte siempre. Se bloquea al asignar, si la política vigente en algún nivel alcanzado dice `block`. 3b lo implementa en `ScheduleActions.Decide`: sin niveles alcanzados, advierte; con `block` en alguno, bloquea (§3).
11. `PREGUNTA ABIERTA (PA-F2-003-11):` **¿A qué fecha se atribuye la prima dominical** de una jornada que cruza la medianoche (VL-04, README §4.1)? RN-049 usa `premium_day_attribution = workday_date`, y el reparto calendario ya se exporta. 3j sigue RN-049 tal cual.
12. `PREGUNTA ABIERTA (PA-F2-003-12):` **¿Qué política decide si el faltante de horas es informativo o una incidencia?** RN-043 dice "informativo o incidencia según política", pero 03 §12.3 no tiene esa clave. Tampoco dice qué semana se mide con objetivo semanal. Elección conservadora: 3c solo da la cifra (`SUPUESTO` 25) y, hasta que haya clave, es informativa: no genera incidencia ni descuento. Lo decide el dueño antes de que BLK-F2-005 (o quien la use) la muestre.
13. `PREGUNTA ABIERTA (PA-F2-003-13):` **¿`ShiftOverride.Reason` es texto libre o un catálogo de motivos?** 06 §1.3 deja el texto libre en las tablas `*Note`, que se pueden suprimir. Sin embargo, ENT-ShiftOverride da `Reason nvc(200)?` sin marcarlo como dato personal. Un motivo libre puede hablar de la salud o la familia del trabajador. Elección conservadora (3d): la columna es la de 06 y la bitácora la trata como dato personal (`SUPUESTO` 35). 3f necesita la respuesta para su contrato: ¿un catálogo, una nota suprimible con su retención, o el texto tal cual? 3f la sigue con `SUPUESTO` 72: texto tal cual de 1 a 200 caracteres, y en la bitácora solo su resumen.
14. `PREGUNTA ABIERTA (PA-F2-003-14):` **¿Un horario flexible puede ser jornada continua (art. 63)?** `flex` no tiene `continuous`, y 06 no lo dice. Elección conservadora (3g, `SUPUESTO` 41): no lo es, así que el art. 63 no se advierte al guardar y el cálculo no lo trata como `ContinuousShift`. La alternativa es agregar `flex.continuous` y evaluarlo sobre el intervalo que clasifica 3c, como el de una plantilla.
15. `PREGUNTA ABIERTA (PA-F2-003-15):` **¿Dónde se guarda la validación de RN-047 de una rotación y de su asignación?** RN-047 la pide "al guardar o asignar", y D14 pide que la aceptación conste. Sin embargo, 06 solo da `ValidationResultJson` y `AcceptedWarningsByUserId` a una versión de plantilla. Elección conservadora (3e): la entrada de bitácora de cada alta las lleva (`SUPUESTO` 48). Las opciones son agregar esas dos columnas a `ShiftRotation` y a `ScheduleAssignment` con una migración de expansión, o dejarlo en la bitácora. También falta decidir si la asignación de una plantilla debe evaluarse al asignar (`SUPUESTO` 49).
15. `PREGUNTA ABIERTA (PA-F2-003-16):` **¿Quién autoriza una sobrescritura, y cuándo se llena `ApprovedByUserId`?** 02 RF-TUR-003, 03 RN-040 y 06 la llaman "cambio de turno autorizado", y 06 da a ENT-ShiftOverride `ApprovedByUserId`. Sin embargo, 07 solo tiene `POST`, sin un paso de aprobación ni un estado pendiente. Elección conservadora (3f): quien tiene `ShiftOverride.Manage` en su alcance (jefe o RH) la crea, queda como autor en `CreatedByUserId` y en la bitácora, y `ApprovedByUserId` queda nulo (`SUPUESTO` 72). Las opciones son: (a) que el autor sea quien autoriza y la columna se llene con él; (b) un flujo de aprobación, por ejemplo jefe propone y RH aprueba, que no aplica la sobrescritura hasta aprobarla; (c) quitar la columna.
16. `PREGUNTA ABIERTA (PA-F2-003-17):` **¿Puede una sobrescritura mover el descanso semanal?** El art. 69 da un día de descanso por cada seis de trabajo, y RF-TUR-003 solo habla de "sobrescrituras puntuales por fecha", sin decir qué pasa con el descanso de la semana. Si un trabajador descansa el miércoles en vez del domingo, ¿el miércoles pasa a ser su `RestDay` de esa semana y el domingo un día libre o laborable, o el domingo sigue siendo el descanso semanal y trabajarlo es descanso laborado (RN-049, art. 73)? Elección conservadora (3f): la sobrescritura no mueve el `RestDay` (`SUPUESTO` 63). Un turno en él es trabajo en descanso con su prima, y RN-047 lo advierte por el art. 69. Moverlo cambiaría `RestDayWorkMinutes` y la prima del art. 73, así que necesita la decisión del dueño, y quizá una marca en la sobrescritura ("día de descanso de la semana").
17. `PREGUNTA ABIERTA (PA-F2-003-18):` **¿Dónde queda la constancia de un cambio que se bloquea por un menor?** CP-15 dice "asignación bloqueada (art. 178) con constancia". El 422 revierte la transacción del comando, y con ella la entrada de bitácora (RF-ADM-017), que va en la misma transacción. Solo queda la línea de log de `AuditBehavior`, con el tipo de comando y el código de error, sin el trabajador. Elección conservadora (3i): no se guarda nada del intento, para no dejar datos personales de un cambio que no ocurrió. Las opciones son: (a) una entrada de bitácora fuera de la transacción ("intento rechazado", con el autor, el destino y las reglas, sin las fechas del menor); (b) la alerta alta de BLK-F2-011, que ya pide RN-051 cuando se registra algo prohibido, también para el intento; (c) dejarlo en el log.
18. `PREGUNTA ABIERTA (PA-F2-003-19):` **¿Hasta cuándo se revisa a un menor al programar?** RN-047 revisa 60 días después del más tardío entre hoy y el inicio, pero un menor puede serlo años más. Una asignación abierta, una rotación con un ciclo largo o una versión nueva pueden programarle un domingo después de esos días sin que se revise al guardar. Elección conservadora (3i, `SUPUESTO` 77): los días de RN-047, porque son los que el sistema ya promete revisar y no tienen un costo sin límite con destinos grandes. Las opciones son: (a) toda la minoría dentro de un año; (b) revisar de nuevo cada día con un trabajo que avise lo que entra en los 60 días (BLK-F2-011).
19. `PREGUNTA ABIERTA (PA-F2-003-25):` **¿Qué debe mostrar la vista previa de 4 semanas de una rotación?** UX-095 pide "vista previa 4 semanas", sin decir si es el ciclo de cada cuadrilla o el horario efectivo de quienes la siguen. El efectivo incluye el descanso semanal designado (RN-041), los festivos, las sobrescrituras y la asignación más específica (RN-040). Elección conservadora (3m-1, `SUPUESTO` 90): el ciclo de cada cuadrilla, calculado en el navegador, con un texto que dice que no es el horario de cada persona. Las opciones son: (a) dejarla así; (b) un endpoint de vista previa (`POST /shift-rotations/preview`) que dé los tipos de día y las advertencias de RN-047 sin guardar, que también daría la validación en vivo de 3m; (c) `GET /employees/{employeeId}/effective-schedule?from=&to=` para ver el horario de una persona (§17).
20. `PREGUNTA ABIERTA (PA-F2-003-26):` **¿Qué bandera lleva el trabajo en un festivo que cae en el descanso semanal?** RN-041 deja el día como `RestDay` con `IsHoliday`, y RN-049 da `RestDayWorkMinutes` en `RestDay` y `HolidayWorkMinutes` en `Holiday`. Los art. 73 y 75 pagan cada uno un salario doble adicional, y 03 no dice si se suman. Mientras, se siguen RN-041 y RN-049 al pie de la letra (`SUPUESTO` 100): `RestDayWorkMinutes`, con `IsHoliday` en la fila. La alternativa es llenar las dos columnas.
21. `PREGUNTA ABIERTA (PA-F2-003-27):` **¿Las banderas de un turno doble se miden por jornada o por fecha?** RN-049 dice "por jornada con `W_d > 0`", y RN-080 escribe `Premium_d = min(W'_d, L_d)` por fecha. Con dos jornadas de 300 min en un descanso, por jornada son 600 de `RestDayWorkMinutes`; por fecha son 480 y 120 de extra. Mientras, se sigue RN-049 (`SUPUESTO` 101). BLK-F2-011 tendrá que elegir antes de calcular la extra.
22. `PREGUNTA ABIERTA (PA-F2-003-28):` **¿Qué fechas de una racha larga son "7.º día"?** RN-050 dice "≥ 7 `WorkdayDate` consecutivas … en el 7º día", sin decir qué pasa con la 8.ª o la 14.ª. Elección (`SUPUESTO` 102): cada 7.ª fecha (la 7.ª, la 14.ª…), porque cada una cierra seis días trabajados sin descanso (art. 69). La alternativa es marcar todas las fechas desde la 7.ª mientras siga la racha, que da más alertas y más días con la bandera de pago del art. 73.
23. `PREGUNTA ABIERTA (PA-F2-003-29):` **¿Cómo encuentran al trabajador en la web quienes leen o hacen cambios de turno sin `Organization.Manage`?** 07 da `ShiftOverride.View` al jefe (su equipo), al auditor y a soporte, y `ShiftOverride.Manage` al jefe, pero la búsqueda de trabajadores (`GET /employees`) pide `Organization.Manage`, y los nombres de las plantillas (`GET /work-schedules`), `Policy.View`, que el jefe tampoco tiene. Elección conservadora (3m-2, `SUPUESTO` 108): la pantalla sirve a RH y a la administración, como dice 09 para UX-095 ("Admin, RH"), y a los demás la API les responde con su error, sin abrir ningún permiso. Las opciones son: (a) dejarlo así; (b) una vista "Mi equipo" del jefe que liste a su equipo y lleve a sus cambios; (c) que `GET /employees` acepte a quien tiene `ShiftOverride.View`, limitado a su alcance y a los campos de la búsqueda; (d) los cambios de turno en la ficha de la persona (UX-078), para quien ya la puede abrir.

## 15. Trazabilidad por parte

| Parte | RF y CA | RN, NRM | Entidades y API | Pruebas |
|---|---|---|---|---|
| 3a | RF-TUR-003 CA1 (el cálculo; se acredita en 3e), RF-TUR-008 CA1 (el mensaje; se acredita en 3e) | RN-042, RN-041, RN-047 (art. 69); NRM-033 | — (forma de `PositionsJson` de ENT-ShiftRotation) | TST-019 (b), parte de programación |
| 3b | RF-TUR-002 CA1 y CA2, RF-TUR-005 y RF-TUR-006 CA2 en rotaciones (el mensaje; RF-TUR-002 y 006 ya están registrados por BLK-F1-004 con las plantillas) | RN-047 (las cinco filas y la acción), RN-045, RN-046, RN-051, RN-006; NRM-020, NRM-022, NRM-024, NRM-033 | — (claves `minors_*` en `Platform.Contracts`) | TST-015 y TST-016, partes puras (§3) |
| 3c | RF-TUR-004 (el cálculo de CA1; se acredita en 3g; CA2 con BLK-F2-005) | RN-043, RN-045, RN-046, RN-060, RN-041; NRM-020 | — (forma de `flex` de ENT-WorkScheduleVersion) | — (unitarias, §4) |
| 3d | — (sin API: los CA se acreditan con 3e, 3f y 3h) | RN-040, RN-042; NRM-021 (la columna del riesgo) | ENT-ShiftRotation con sus cuadrillas, ENT-ShiftOverride, ENT-WorkWeekDistribution; las FK de ENT-ScheduleAssignment | TST-046 y TST-049 de las cuatro tablas (`ShiftRotationSchemaTests`, §5) |
| 3e | RF-TUR-003 CA1 y RF-TUR-008 CA1 de punta a punta (RF-TUR-003 se registra con CA2 en 3f; RF-TUR-008, con CA2 en 3j y BLK-F2-011), RF-TUR-010 (asignar rotaciones) | RN-040, RN-041, RN-042, RN-045, RN-047; NRM-033 | `/shift-rotations`, `/schedule-assignments` y el `id` de versión en `/work-schedules` (API-Admin-Policies); `GetDayContextAsync` | TST-050 (SEC-003 y SEC-029) de `/shift-rotations` (`ShiftRotationEndpointsTests`, §7) |
| 3f | RF-TUR-003 CA2 de punta a punta (RF-TUR-003 queda registrado, con CA1 de 3e) | RN-040 (1), RN-041 (`DesignatedToWork`), RN-047; NRM-020, NRM-033, NRM-036 | ENT-ShiftOverride, `/employees/{employeeId}/shift-overrides`; `GetDayContextAsync` | TST-050 (SEC-003 y SEC-029) de las sobrescrituras (`ShiftOverrideEndpointsTests`, §8) |
| 3g | RF-TUR-004 CA1 (de punta a punta: plantilla guardada, día efectivo, marcajes reales y jornada; el RF no se registra porque CA2 es de BLK-F2-005) | RN-043, RN-047 (plantilla flexible), RN-040, RN-041, RN-004, RN-005, RN-060, RN-071; NRM-020 | ENT-WorkScheduleVersion (`flex`), `/work-schedules`, `ScheduledHours` de `GetDayContextAsync` | `WorkdayEndToEndTests.RF_TUR_004_CA1_…`, `WorkScheduleEndpointsTests.RF_TUR_004_…` y unitarias (§6) |
| 3h | RF-TUR-002 (con documento) | RN-047 (art. 61 con acuerdo); NRM-021 | ENT-WorkWeekDistribution, `/work-week-distributions` | — |
| 3i | — (RN-047 al asignar, sobrescribir y versionar; RF-TUR-003, 004 y 010 no cambian sus CA) | RN-047 (fila de menores, `block`), RN-051, RN-046, RN-043, RN-040; NRM-024; CP-15 (la asignación bloqueada) | `IMinorWorkers` en `Organization.Contracts`; 422 `ScheduleViolatesLaw` en `/schedule-assignments`, `/work-schedules/{id}/versions` y `/employees/{employeeId}/shift-overrides` | TST-015 (parte de programación; la alerta y `MinorOvertime` son de BLK-F2-011): `MinorScheduleEndpointsTests` y unitarias (§9) |
| 3j | RF-TUR-008 CA2 (la marca `RestDayWorkMinutes`; la incidencia es de BLK-F2-011), RF-HEX-007 CA1 y CA2 (insumo; el RF es de BLK-F2-011) | RN-049, RN-050 (calculado, sin guardar la alerta ni la bandera), RN-041; NRM-033, NRM-034, NRM-036 | `att.WorkdayRecord` (`IsSundayWork`, `RestDayWorkMinutes`, `HolidayWorkMinutes` y `CalculationVersion`) | TST-019: CP-19 (a) y (b) en las banderas y (c) en el 7.º día, sin las alertas (§11) |
| 3k | RF-TUR-007 (configuración) | RN-061 y RN-071 (insumos) | políticas `Attendance.*` | — |
| 3l | RF-TUR-012 CA1 | RN-047 (60 días) | — | TST-016 (advertencia) |
| 3m-1 | RF-TUR-003 y RF-TUR-010 en la web (rotaciones y su asignación; RF-TUR-003 ya está registrado) | RN-042, RN-047 (advertencias aceptadas, D14) | UX-095 (rotaciones, cuadrillas y vista previa de 4 semanas); `/shift-rotations` y `/schedule-assignments` de 3e, sin cambios | `rotation.test.ts` y `Rotations.test.tsx` (§10) |
| 3m-2 | RF-TUR-003 en la web (sobrescrituras por fecha; ya está registrado) | RN-040 (1), RN-041 (`DesignatedToWork`), RN-047 (advertencias aceptadas, D14; menores, 422) | UX-095 (los cambios de turno de un trabajador); `/employees/{employeeId}/shift-overrides` de 3f, sin cambios | `override.test.ts` y `ShiftOverrides.test.tsx` (§12) |
| 3m+ | RF-TUR-001…008 en la web | — | UX-095 | e2e de la web |

**CA del bloque que dependen de otro bloque:**

- RF-TUR-004 CA2 y RF-TUR-007 CA1 miden el retardo (RN-061), que es de BLK-F2-005 ("RF-TUR-007 (uso)"). Este bloque da `LateRef`, `ExpectedStart` y las tolerancias; los CA se acreditan cuando BLK-F2-005 calcule el retardo.
- RF-TUR-007 CA2 (RN-071) ya lo calcula BLK-F1-016. Se acredita junto con CA1.

## 16. Conflictos y huecos en los documentos

Ninguno hace incompatibles las partes 3a a 3g, la 3i, la 3j, la 3m-1 ni la 3m-2. Los que tocan partes futuras llevan su `SUPUESTO` o su `PREGUNTA ABIERTA`.

1. **Nombres de las edades:** 03 RN-051 dice `Turns16On` y `Turns18On`; 06 y el código dicen `Age16Date` y `MajorityDate` (D36).
2. **"Terminado cuando" incluye CA de otro bloque:** RF-TUR-004 CA2 y RF-TUR-007 CA1 son retardos de BLK-F2-005, que depende de este bloque (§15).
3. **Menores al programar:** RN-047 ("domingo o festivo"), 10 ("domingo o con extra") y 07 ("`block` en menores" en plantillas) no dicen lo mismo (`PA-F2-003-6`).
4. **Tolerancias:** RF-TUR-001 y UX-095 las ponen por plantilla, pero 03 §12.3 y 06 no tienen dónde guardarlas. Además, la ventana de marcaje anticipado no tiene clave (`PA-F2-003-8`).
5. **Forma de `flex` y de `PositionsJson`:** 06 no define `PositionsJson`, y de `flex` solo da un ejemplo (`SUPUESTO` 1, 10 y 22).
6. **Vigencia de la rotación:** `PUT /shift-rotations` puede reescribir el pasado (`PA-F2-003-4`).
7. **Deshacer una sobrescritura:** no existe en 07 (`PA-F2-003-5`).
8. **`WorkedWithoutWeeklyRest`:** RN-050 la marca como *(nuevo)*, pero no tiene columna en 06 `att.WorkdayRecord`. La alerta necesita `att.ComplianceAlert` (BLK-F2-011). 3j calcula las dos en `SeventhConsecutiveDays`, sin guardarlas (`SUPUESTO` 103).
9. **Documento de la distribución:** `DocumentAttachmentId` necesita `compl.Attachment` (BLK-F2-010) (`PA-F2-003-7`).
10. **Vista previa:** UX-095 pide validación en vivo y vista previa de la rotación, pero 07 no tiene un endpoint de vista previa ni de horario efectivo (igual que en BLK-F1-004 §13).
11. **Periodos de un menor de 16:** RN-047 y RN-051 dicen "periodos > 3 h sin reposo ≥ 1 h", sin decir cómo se mide un periodo ni qué pausa es reposo (`SUPUESTO` 18).
12. **Domingo de un menor:** RN-047 dice "domingo o festivo programado" sin decir qué pasa con un turno que cruza la medianoche hacia el domingo (`SUPUESTO` 16).
13. **Semana de una rotación:** RN-047 dice "Σ S_d de la semana" sin decir qué semana de un ciclo (`SUPUESTO` 14).
14. **Alcance de `schedule_excess_action`:** la columna de RN-047 la nombra para todas las filas, pero cada fila da su propia acción ("según política" solo en el art. 59) (`SUPUESTO` 20).
15. **El ejemplo de `flex` en 06** lo pone junto a `days` con tramos, y no tiene objetivo semanal, `coreEnd`, días ni pausas. Un horario flexible no tiene tramos fijos, y RN-043 sí tiene objetivo semanal y horas núcleo como intervalo (`SUPUESTO` 10, 22 y 23).
16. **Clasificación de un día flexible:** RN-045 clasifica el horario programado, pero un día flexible no tiene hora de entrada fija (`SUPUESTO` 10 y 24; `PA-F2-003-3`).
17. **`S_d = L_d` con objetivo semanal es circular:** `L_d` depende del tipo del día, y el tipo de las horas programadas (`SUPUESTO` 24).
18. **Faltante semanal y su política:** RN-043 escribe solo `max(0, T_d − W_d)`, RF-TUR-004 dice "objetivo − trabajadas" con objetivo diario o semanal, y "según política" no tiene clave en 03 §12.3 (`SUPUESTO` 25; `PA-F2-003-12`).
19. **`SUPUESTO` 10 contradecía a 06:** decía `targetMinutes` y `weeklyTargetMinutes`, y que 06 no nombraba campos. 3c lo corrige con los nombres del ejemplo de 06.
20. **Clases de las tablas de 3d:** 06 §5.1 no clasifica `ShiftRotation`, `ShiftRotationCrew`, `ShiftOverride` ni `WorkWeekDistribution` (`SUPUESTO` 28 a 30).
21. **Llaves de la asignación:** el diagrama de 06 §2.2 dibuja con línea punteada (referencia entre módulos, sin FK) la relación de `ScheduleAssignment` con la rotación y con la distribución. Sin embargo, las cuatro tablas son de `sched`, y 06 §1.2 pide FK dentro del esquema (`SUPUESTO` 33). Es el mismo caso que la FK a `WorkSchedule` de 4d-1.
22. **Motivo de una sobrescritura:** 06 §1.3 deja el texto libre en las notas que se pueden suprimir, pero ENT-ShiftOverride tiene `Reason nvc(200)?` sin marca de dato personal (`PA-F2-003-13`).
23. **Forma de `DefinitionJson` y `DailyMinutesJson`:** 06 solo dice "tramos y pausas del día o `Rest`" y "minutos por día de la semana" (`SUPUESTO` 32).
24. **"Fin programado" de un día flexible:** RN-004 (contención) y RN-005 (`fin programado + missing_clockout_grace_hours`) leen el fin del turno, pero RN-060 dice que un horario flexible no tiene `ExpectedEndOrdinary` (`SUPUESTO` 43).
25. **RN-004 con una banda ancha:** la ventana de 240 min desde `ExpectedStart` deja fuera de su día a quien entra al abrirse una banda de más de 4 h (`SUPUESTO` 44).
26. **RN-071 con horario flexible:** "antes de `ExpectedStart`", con `ExpectedStart = LateRef`, quitaría a RF-TUR-004 CA1 sus 15 min si `early_arrival_counts` es falso (`SUPUESTO` 45).
27. **RN-047 con objetivo semanal:** "`S_d > L_d`" no se da nunca con `S_d = L_d`, y "Σ S_d de la semana" no es lo que programa `T_w` (`SUPUESTO` 37 y 40).
28. **Art. 63 de un día flexible:** `flex` no tiene `continuous` (`PA-F2-003-14`).
29. **Cifras de una versión flexible:** 06 ENT-WorkScheduleVersion no dice cómo se calculan `WeeklyScheduledMinutes`, `ScheduledWorkdayType` ni los minutos de cada día sin tramos (`SUPUESTO` 37 a 39).
30. **Inicio de un día flexible en el tablero:** 04 §2.2 define `ShiftStartLocalMinute` como el inicio programado, y un día flexible no tiene una hora fija. El código de Reporting decía "nulo sin hora fija (flexible)" (`SUPUESTO` 47).
31. **Validación de una rotación y de su asignación:** RN-047 dice "al guardar o asignar" y D14 pide que la aceptación conste. Sin embargo, 06 no da a `ShiftRotation` ni a `ScheduleAssignment` dónde guardar el resultado ni quién aceptó (`SUPUESTO` 48; `PA-F2-003-15`).
32. **El cuerpo de `/shift-rotations`:** 07 solo da la ruta, los roles y "K / E". No dice el cuerpo, que el `PUT` no cambia el ciclo, ni qué pasa al quitar una cuadrilla. 3e usa el código nuevo `ShiftRotationCrewImmutable` (409) (`SUPUESTO` 9, 51 a 53 y 56).
33. **El id de la versión:** 07 no da el esquema de `/work-schedules`, y sin el id de la versión no se puede escribir una posición (`SUPUESTO` 58).
34. **`schedule_excess_action` al asignar:** leerlo por nivel necesita el alcance de una asignación y las políticas de cada nivel, y `Organization.Contracts` no da ninguna de las dos (`SUPUESTO` 49; 3i).
35. **Asignar una plantilla y RN-047:** RN-047 dice "al guardar o asignar", pero la asignación de una plantilla (4d-1) no se evalúa, porque su versión ya se evaluó al guardarse. 3e evalúa solo la asignación de una rotación (`SUPUESTO` 49; `PA-F2-003-15`).
36. **Forma de `DefinitionJson` de una sobrescritura:** 06 dice "tramos y pausas del día o `Rest`" sin dar su forma. 3f nombra el día de una versión, como una posición de rotación (`SUPUESTO` 61).
37. **El jefe y las sobrescrituras:** la fila de `/employees/{employeeId}/shift-overrides` en 07 dice "MGR, HR", pero 07 §2.3 no da `API-Admin-Policies` al jefe (MGR "—"). 3f sigue la fila, con dos permisos propios (`SUPUESTO` 67).
38. **El conflicto de una sobrescritura repetida:** 06 la hace única por trabajador y día, pero 07 §1.3 no tiene un código para el segundo `POST`. 3f usa el código nuevo `DuplicateShiftOverride` (409) (`SUPUESTO` 68; `PA-F2-003-5`).
39. **Sin evento de una sobrescritura:** 07 §5.2 tiene `ScheduleAssignmentChangedV1` para que Attendance recalcule, pero no tiene evento de sobrescritura, que también cambia la jornada de un día. Mientras no haya consumidor (ADR-IMP-008), ni una ni otra recalculan un día ya calculado (`SUPUESTO` 69).
40. **"Cambio autorizado" y `ApprovedByUserId`:** 02, 03 y 06 llaman a la sobrescritura "cambio de turno autorizado", y 06 tiene `ApprovedByUserId`, pero 07 no tiene un paso de aprobación (`SUPUESTO` 72; `PA-F2-003-16`).
41. **Validación de una sobrescritura:** RN-047 se evalúa "al guardar o asignar" y D14 pide que la aceptación conste, pero 06 no da a ENT-ShiftOverride `ValidationResultJson` ni `AcceptedWarningsByUserId` (`SUPUESTO` 74), igual que el hueco 31.
42. **RN-041 y las sobrescrituras:** RN-041 dice cómo se designa un festivo para laborar (`DesignatedToWork`), pero no qué tipo de día tiene un descanso o un turno de una sobrescritura, ni si una sobrescritura puede mover el descanso semanal. Tampoco 04 `PROG` dice si un turno programado en el `RestDay` es un día programado (`SUPUESTO` 63 y 64; `PA-F2-003-17`).
43. **`ScheduleKind` de un día sobrescrito:** 04 §2.2 da `Fixed`, `Rotating`, `Flexible` y `None`, sin decir cuál tiene un día que rige una sobrescritura (`SUPUESTO` 70).
44. **Constancia del bloqueo de un menor:** CP-15 pide "asignación bloqueada con constancia", pero 07 no dice dónde queda, y la bitácora de un comando rechazado se revierte con él (`PA-F2-003-18`).
45. **Días que se revisan a un menor:** RN-047 y RN-051 no dicen sobre qué días se bloquea a un menor al programar: los 60 días de RN-047 o toda su minoría (`SUPUESTO` 77; `PA-F2-003-19`).
46. **Cambios que no pasan por la programación:** terminar una asignación, entrar a un equipo, una adscripción nueva o capturar las fechas de un menor después pueden hacer que rija un horario prohibido, y ni RN-047 ni 07 piden revisarlos (`SUPUESTO` 84).
47. **Un día flexible y los periodos de un menor de 16:** RN-047 y RN-051 dicen "periodos > 3 h sin reposo ≥ 1 h", pero un día flexible no tiene tramos ni pausas que lo partan (`SUPUESTO` 80).
48. **El 422 y las rutas:** 07 §1.3 da `ScheduleViolatesLaw` (422) para "horario que viola regla `block` de RN-047 (menores)", pero solo la fila de `/work-schedules` dice "`block` en menores". Las de `/schedule-assignments` y `/employees/{employeeId}/shift-overrides` no lo dicen, y son donde bloquea (`PA-F2-003-6`).
49. **La descripción del 422 en OpenAPI:** `ProducesProblem(422)` reemplaza la descripción que pone el transformador de idempotencia ("IdempotencyKeyReused…") por "Unprocessable Entity", como ya pasa en otras rutas con 422. El código `IdempotencyKeyReused` sigue igual, pero la descripción ya no lo nombra en esas tres operaciones.
50. **`W_d` o `W'_d` en las banderas:** RN-049 escribe `min(W_d, L_d)` y RN-080 `min(W'_d, L_d)`, con `W'_d = W_d − EmergencyMinutes_d` (RN-089). Dan lo mismo mientras `EmergencyMinutes` sea 0, hasta BLK-F2-011.
51. **Banderas en la exportación:** RN-049 pide exportar las banderas "con los porcentajes o multiplicadores legales como dato informativo", y RF-HEX-007 CA1, "festivo trabajado: 8 h". El vocabulario de exportación (`ExportVocabulary.WorkdayFields`) tiene `workday.restDayWorkMinutes` y `workday.holidayWorkMinutes`, pero no `SundayWork` ni los multiplicadores (`sunday_premium_min_pct`, `rest_day_work_additional_multiplier` y `holiday_work_additional_multiplier`), y 07 no define esos campos. 3j no los agrega: son de la exportación (BLK-F1-029) y de la de nómina (BLK-F3-002).
52. **Banderas en el hecho diario:** 04 §2.2 pone las "Primas (banderas)" (`SundayWork`, `RestDayWorkMinutes`, `HolidayWorkMinutes`, `WorkedWithoutWeeklyRest` y `HolidayWorkWithoutDesignation`) en el hecho diario, y MET-026 y MET-027 las suman. Sin embargo, `rep.DailyEmployeeFact` (BLK-F1-032) no tiene esas columnas, y `AttendanceDay` no las da. 3j no las agrega: ampliar el hecho es de Reporting, con su migración y sus métricas.
53. **Turno doble:** RN-049 define las banderas por jornada, y RN-080 el `Premium_d` por fecha (`SUPUESTO` 101; `PA-F2-003-27`).
54. **Las sobrescrituras en UX-095:** 10 BLK-F2-003 pide "UX-095 completo" y el plan del bloque pone en él las sobrescrituras, pero 09 UX-095 no las nombra: sus pestañas son plantillas, rotaciones, distribución acordada, asignaciones, festivos e impacto 2027. Tampoco la pestaña "Modalidad y horario" de UX-078 (`SUPUESTO` 107).
55. **Quién busca al trabajador de una sobrescritura:** 07 da `ShiftOverride.View` al jefe, al auditor y a soporte, pero `GET /employees`, la única forma de encontrar a un trabajador por su nombre, pide `Organization.Manage` (RH y administración), y 09 da UX-095 a "Admin, RH" (`SUPUESTO` 108; `PA-F2-003-29`).

## 17. Cambios a docs propuestos

Solo son propuestas. Van en un PR de documentación aparte, con `validate_contracts.py --update-manifest`, y no forman parte de este PR.

- 03 RN-051: usar `Age16Date` y `MajorityDate` (los nombres de 06 y D36), o que 06 adopte `Turns16On` y `Turns18On`.
- 06 ENT-ShiftRotation: describir `PositionsJson` como en `SUPUESTO` 1 y decidir su vigencia (`PA-F2-003-4`).
- 06 ENT-WorkScheduleVersion: definir los campos de `flex` como en `SUPUESTO` 10, 22 y 23 (también `targetWeeklyMinutes`, `coreEnd`, `days` y `breaks`), y separar el ejemplo de un horario flexible del de uno fijo.
- 06 `att.WorkdayRecord`: agregar `WorkedWithoutWeeklyRest bit` (RN-050).
- 07 API-Admin-Policies:
  - Agregar cómo se deshace una sobrescritura (`PA-F2-003-5`).
  - Agregar un `POST /work-schedules/preview` (o `/shift-rotations/preview`) que valide sin guardar.
  - Agregar un `GET /employees/{employeeId}/effective-schedule?from=&to=`.
  - Aclarar que el `block` de menores aplica al asignar, no a la plantilla (`PA-F2-003-6`).
- 03 §12.3: una clave para la ventana de marcaje anticipado de RF-TUR-007, o quitarla del RF (`PA-F2-003-8`).
- 10 BLK-F2-003 "Terminado cuando": RF-TUR-004 CA2 y RF-TUR-007 CA1 se acreditan con BLK-F2-005.
- 03 RN-041: decir cómo se designa el descanso semanal en una rotación (`PA-F2-003-1`).
- 03 RN-047 y RN-051 (3b):
  - Definir el periodo y el reposo de un menor de 16 como en `SUPUESTO` 18.
  - Decir que un turno que cruza la medianoche hacia un domingo o festivo programa trabajo en él (`SUPUESTO` 16).
  - Decir que en una rotación la semana es cada 7 días seguidos del ciclo (`SUPUESTO` 14).
  - Decir si `schedule_excess_action` gobierna las cuatro filas que no son de menores (`SUPUESTO` 20).
- 07 API-Admin-Policies: poner `ScheduleViolatesLaw` también en `/schedule-assignments` y en las sobrescrituras, que es donde bloquea un menor (`PA-F2-003-6`).
- 03 RN-043 y RN-045 (3c): decir sobre qué intervalo se clasifica un día flexible, con objetivo diario y semanal, y escribir el faltante semanal (`SUPUESTO` 10, 24 y 25; `PA-F2-003-3`).
- 03 §12.3: una clave para el faltante de horas de RN-043, informativo o incidencia (`PA-F2-003-12`).
- 06 (3d):
  - §5.1: clasificar `sched.ShiftRotation` como `ContentImmutable` (con `Name` y `Status` como columnas que cambian) y las cuadrillas, sobrescrituras y distribuciones como `Mutable` (`SUPUESTO` 28 a 30).
  - §2.2: dibujar con línea continua las relaciones de `ScheduleAssignment` con `ShiftRotation`, `WorkWeekDistribution` y `WorkScheduleVersion`, que son FK dentro de `sched` (`SUPUESTO` 33).
  - ENT-ShiftRotation: los rangos de `CycleLengthDays` y `OffsetDays` (`SUPUESTO` 31).
  - ENT-ShiftOverride: decir qué es `Reason` (`PA-F2-003-13`) y cómo se escribe el descanso en `DefinitionJson` (`SUPUESTO` 32).
- 03 (3g):
  - RN-043 y RN-060: decir qué es el "fin programado" de un día flexible para RN-004 y RN-005, y que la ventana de RN-004 se mide desde el inicio de la banda (`SUPUESTO` 43 y 44).
  - RN-071: decir que en un horario flexible solo se excluye lo anterior a `bandStart` (`SUPUESTO` 45).
  - RN-047: escribir los art. 59 y 61 con objetivo semanal (`SUPUESTO` 37 y 40) y decir si el art. 63 alcanza a un horario flexible (`PA-F2-003-14`).
- 06 ENT-WorkScheduleVersion (3g): cómo se calculan `WeeklyScheduledMinutes` y `ScheduledWorkdayType` de una versión flexible (`SUPUESTO` 37 a 39), y `flex.continuous` si el dueño lo decide (`PA-F2-003-14`).
- 04 §2.2 y MET-005 (3g): `ShiftStartLocalMinute` y `ExpectedStart` de un día flexible son `LateRef` (`SUPUESTO` 47).
- 07 API-Admin-Policies `/work-schedules` (3g): decir que `kind = Flexible` lleva `definition.flex`, que se devuelve en su forma canónica, y que `dailyScheduledMinutes` va vacío con objetivo semanal (`SUPUESTO` 36 y 38).
- 06 (3e):
  - ENT-ShiftRotation y ENT-ScheduleAssignment: `ValidationResultJson` y `AcceptedWarningsByUserId`, como en ENT-WorkScheduleVersion, o decir que la bitácora es el registro (`PA-F2-003-15`).
  - ENT-ShiftRotation: la forma de `CrewCode` (`SUPUESTO` 51).
- 07 API-Admin-Policies (3e):
  - Los cuerpos de `/shift-rotations`: `name`, `anchorDate`, `positions`, `crews` y `acceptWarnings`, y el `PUT` con nombre, estado y cuadrillas, sin ciclo (`SUPUESTO` 9).
  - En §1.3, el código `ShiftRotationCrewImmutable` (409).
  - En `/schedule-assignments`: `shiftRotationId`, `crewCode` y `acceptWarnings`, con `ScheduleWarningsNotAccepted`.
  - El `id` de cada versión en `/work-schedules` (`SUPUESTO` 58).
- 03 RN-047 (3e): decir si la asignación de una plantilla se evalúa al asignar (`SUPUESTO` 49).
- 06 ENT-ShiftOverride (3f):
  - La forma de `DefinitionJson`: `"Rest"` o `{"workScheduleVersionId","day"}`, como una posición de rotación (`SUPUESTO` 61).
  - `ValidationResultJson` y `AcceptedWarningsByUserId`, como en ENT-WorkScheduleVersion, o decir que la bitácora es el registro (`SUPUESTO` 74; `PA-F2-003-15`).
  - Quién llena `ApprovedByUserId` y cuándo, o quitarla (`PA-F2-003-16`).
- 07 API-Admin-Policies (3f):
  - El cuerpo de `POST /employees/{employeeId}/shift-overrides`: `workdayDate`, `definition`, `isHolidayWorkDesignation`, `reason` y `acceptWarnings`, con `ScheduleWarningsNotAccepted`; y los filtros `from` y `to` de la lista (`SUPUESTO` 73).
  - En §1.3, el código `DuplicateShiftOverride` (409) (`SUPUESTO` 68).
  - En §2.3, dar al jefe (T) las sobrescrituras de su equipo, que pide la fila "MGR, HR", o quitarlo de la fila (`SUPUESTO` 67).
  - En §5.2, un evento de sobrescritura para Attendance, o decir que `ScheduleAssignmentChangedV1` también la cubre (`SUPUESTO` 69).
- 03 RN-041 (3f): el tipo de día de un descanso y de un turno de una sobrescritura, y si una sobrescritura mueve el descanso semanal (`SUPUESTO` 63 y 64; `PA-F2-003-17`).
- 04 §2.2 (3f): el `ScheduleKind` de un día con sobrescritura (`SUPUESTO` 70).
- 02 RF-TUR-003 (3f): decir quién autoriza el cambio de turno de la descripción (`PA-F2-003-16`).
- 03 RN-047 (3f): decir qué suma a la semana un día flexible con objetivo semanal cuando una sobrescritura cambia otro día de ella (`SUPUESTO` 75).
- 07 API-Admin-Policies (3i):
  - En las filas de `/schedule-assignments` y `/employees/{employeeId}/shift-overrides`, el 422 `ScheduleViolatesLaw` (`block` en menores), con o sin `acceptWarnings` (hueco 48).
  - Una descripción del 422 que nombre los dos códigos posibles (`ScheduleViolatesLaw` e `IdempotencyKeyReused`), o un 422 por código (hueco 49).
  - Dónde queda la constancia de un cambio bloqueado por un menor (CP-15; `PA-F2-003-18`).
- 03 RN-047 y RN-051 (3i):
  - Qué días se revisan a un menor al programar y qué se le cobra a un cambio (`SUPUESTO` 76 y 77; `PA-F2-003-19`).
  - Cómo se miden los periodos de un menor de 16 en un día flexible (`SUPUESTO` 80).
  - Si terminar una asignación o un cambio de Organization también revisan a los menores (`SUPUESTO` 84).
  - RN-043: el `S_d` de un menor de 16 con objetivo semanal es `min(L_d, minors_u16_daily_max_hours)` (`SUPUESTO` 83).
- 05 o 07 (3i): que `Organization.Contracts` da los menores que alcanza un nivel en unas fechas, solo con el id y las fechas de RN-051 (`SUPUESTO` 79).
- 09 UX-095 (3m-1):
  - Decir qué muestra la vista previa de 4 semanas de una rotación: el ciclo de cada cuadrilla o el horario efectivo (`SUPUESTO` 90; `PA-F2-003-25`).
  - Decir cómo se elige el turno de un día del ciclo (`SUPUESTO` 91) y que una rotación se nombra por su nombre (`SUPUESTO` 94).
- 07 API-Admin-Policies (3m-1): un `POST /shift-rotations/preview` que dé los días y las advertencias de RN-047 de un ciclo sin guardarlo, si el dueño elige la opción (b) de `PA-F2-003-25`. Es el mismo endpoint de vista previa que ya se propone arriba.
- 03 RN-049 (3j):
  - Decir qué bandera lleva el trabajo en un festivo que cae en el descanso semanal (`SUPUESTO` 100; `PA-F2-003-26`).
  - Decir si las banderas de un turno doble se miden por jornada o por fecha, y usar el mismo `W` que `Premium_d` de RN-080 (`W'_d`) (`SUPUESTO` 101; huecos 50 y 53; `PA-F2-003-27`).
  - Decir que `W_d > 0` se mide en minutos enteros (`SUPUESTO` 99).
- 03 RN-050 (3j): decir qué fechas de una racha larga son "7.º día", que la racha se mide con `weekly_rest_days_per_6_worked`, y que el "salvo que ese día ya tenga `RestDayWorkMinutes`" quita la bandera, no la alerta (`SUPUESTO` 102 y 103; `PA-F2-003-28`).
- 03 §12.3 (3j): `Attendance.premium_day_attribution` solo nombra `workday_date`. Decir qué otro valor admitiría (por fecha calendario, VL-04) o dejarlo como parte de la regla (`SUPUESTO` 98; `PA-F2-003-11`).
- 02 RF-HEX-007 o 07 (3j): los campos de exportación de las banderas de RN-049, `SundayWork` incluido, con sus multiplicadores informativos (hueco 51).
- 10 BLK-F2-003 y 11 TST-019 (3j): decir que este bloque acredita las banderas y el cálculo del 7.º día de CP-19, y que las alertas de CP-19 (a) sin designación y (c) se acreditan en BLK-F2-011.
- 09 UX-095 (3m-2): agregar los cambios de turno por fecha (sobrescrituras) como sección de "Horarios, turnos y festivos", con el trabajador, el día, el turno o descanso, la designación del festivo (art. 75) y el motivo, y la lista por trabajador y fechas; o ponerlos en la pestaña "Modalidad y horario" de UX-078 (`SUPUESTO` 107; hueco 54). Si se responde `PA-F2-003-5`, decir también cómo se deshace uno.
- 07 §2.3 o API-Admin-Organization (3m-2): cómo encuentra al trabajador quien lee o hace sobrescrituras sin `Organization.Manage`: el jefe, el auditor y soporte (`PA-F2-003-29`; hueco 55).

## 18. Cómo se valida

```bash
dotnet restore Jornada.slnx --locked-mode
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Attendance.Tests -c Release --no-build
dotnet test --project tests/Jornada.Modules.Organization.Tests -c Release --no-build
dotnet test --project tests/Jornada.Api.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
python3 tools/check_expand_contract.py --base origin/main --head HEAD
```

Las partes 3a, 3b y 3c no tienen integración: no tocan SQL. La 3d (`ShiftRotationSchemaTests`), la 3g (`WorkScheduleEndpointsTests`, `DayContextTests`, `EffectiveScheduleTests` y `WorkdayEndToEndTests`, con `WorkdayEndToEndTests.Flexible.cs`) la 3e (`ShiftRotationEndpointsTests` y TST-050), la 3f (`ShiftOverrideEndpointsTests` y TST-050) y la 3i (`MinorScheduleEndpointsTests`, y las clases de Attendance que usan `WorkdayWorld`) sí: necesitan Docker por Testcontainers, así que corren en CI con `dotnet test --project tests/Jornada.IntegrationTests -c Release --no-build`. En local se puede correr solo una clase con `-- --filter-class "Jornada.IntegrationTests.WorkScheduleEndpointsTests"`. La 3e, la 3f y la 3i cambian también `openapi/v1.json` y el cliente generado: `pnpm --filter @jornada/api-client generate` no debe dejar cambios, y la web se valida con `pnpm --filter @jornada/web typecheck` y `pnpm --filter @jornada/web test`. La 3m-1 es de la web: `pnpm --filter @jornada/web typecheck`, `lint` y `test` (con `rotation.test.ts` y `Rotations.test.tsx`), y `pnpm --filter @jornada/i18n test`. Sus pruebas que faltaban según la revisión de #411 corren con las de Organization y con `-- --filter-class "Jornada.IntegrationTests.MinorScheduleEndpointsTests"`. La 3j corre con las de Attendance y con `-- --filter-class "Jornada.IntegrationTests.RecalculateWorkdayTests"` y `"Jornada.IntegrationTests.WorkdayEndToEndTests"` (con `WorkdayEndToEndTests.Premiums.cs`). Sus MINOR de #412 corren con las de Organization y con `pnpm --filter @jornada/web test`. La 3m-2 es de la web: `pnpm --filter @jornada/web typecheck`, `lint` y `test` (con `override.test.ts` y `ShiftOverrides.test.tsx`), y `pnpm --filter @jornada/i18n test`. Sus MINOR de #421 corren con las de Attendance.

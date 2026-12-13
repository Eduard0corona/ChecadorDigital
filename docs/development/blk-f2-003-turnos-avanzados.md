# BLK-F2-003 — Turnos avanzados y validación de horarios (Scheduling)

> **Estado (12-dic-2026):** en curso. La parte 3a (núcleo puro de rotaciones, §2) va en el primer PR; las demás están planeadas en §1.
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
> **Terminado cuando:** TST-015, TST-016 y TST-019 (sus partes de programación) y los CA de RF-TUR-003, 004 y 007 pasan. Ver §5 para los CA que dependen de otro bloque.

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
| Banderas de nómina | `WorkdayRecord` tiene `RestDayWorkMinutes`, `HolidayWorkMinutes`, `IsSundayWork` y `CalendarSplitJson`. Solo el reparto calendario se llena. | RN-049 y RN-050 en la proyección de la jornada (3j). |
| Web | UX-095 mínima: plantilla fija con cuadrícula y una comida, y asignaciones (4g). | UX-095 completo (3m). |

## 1. Plan por partes

Cada parte es un PR que se puede fusionar por sí solo. El orden es núcleo puro → esquema → API → web. Una parte "pura" no tiene tablas, migraciones ni endpoints.

1. **3a — núcleo puro de rotaciones (este PR, §2).**
   - Implementa: la posición de RN-042 con el desfase de la cuadrilla y la lectura de `PositionsJson` con su forma canónica. También el tipo de día de RN-041 en una rotación y la fila del art. 69 de RN-047 sobre el ciclo.
   - Bloqueo: ninguno.
2. **3b — RN-047 completa, pura.**
   - Implementa: los art. 61, 63 y 59 de una rotación, leídos de los turnos de sus versiones (por posición, y el semanal por cada 7 días seguidos). Las reglas de menores como funciones puras: `IsUnder16` e `IsUnder18` con `Age16Date` y `MajorityDate`; para < 18, domingo, festivo o `S_d > L_d` programados; para < 16, `L_d ≤ 360`, periodos ≤ 180 min y reposo ≥ 60 min. Los límites salen de `minors_*` del catálogo. También la decisión `warn`/`block`: `block` siempre en menores (nivel F); en lo demás, `schedule_excess_action`.
   - Bloqueo: ninguno. Ver `PA-F2-003-6` y `PA-F2-003-10`.
3. **3c — núcleo puro del horario flexible (RN-043).**
   - Implementa: la forma de `flex`, `LateRef = CoreStart ?? BandEnd`, `ExpectedStart`, y `S_d` con objetivo diario (`T_d`) o semanal (`L_d`). También `HoursShortfall = max(0, T_d − W_d)` y la clasificación del art. 60 de un día flexible.
   - Bloqueo: ninguno, con el `SUPUESTO` de la forma (§3). Ver `PA-F2-003-3`.
4. **3d — esquema.**
   - Implementa: `sched.ShiftRotation`, `sched.ShiftRotationCrew`, `sched.ShiftOverride` y `sched.WorkWeekDistribution`, con RLS, auditoría, sus restricciones y la migración.
   - Bloqueo: `PA-F2-003-4` (si la rotación se versiona) decide si hacen falta columnas de vigencia. Mientras, se toma la opción conservadora de `SUPUESTO` 9.
5. **3e — `/shift-rotations` y asignación de rotaciones.**
   - Implementa: `GET/POST · PUT /shift-rotations` con cuadrillas, que valida que cada versión exista en el tenant y trabaje ese día, con las advertencias de RN-047 y `acceptWarnings`. También `/schedule-assignments` con `shiftRotationId` y `crewCode`, el horario efectivo con rotación y `GetDayContextAsync`, con RF-TUR-003 CA1 de punta a punta.
   - Bloqueo: depende de 3a, 3b y 3d. Ver `PA-F2-003-4`.
6. **3f — sobrescrituras por fecha.**
   - Implementa: `GET/POST /employees/{employeeId}/shift-overrides` (jefe y RH en su alcance), RN-040 paso 1, `DesignatedToWork` (art. 75) y la auditoría, con RF-TUR-003 CA2.
   - Bloqueo: depende de 3d. Ver `PA-F2-003-5` (cómo se deshace o reemplaza).
7. **3g — plantillas flexibles.**
   - Implementa: `Flexible` en `/work-schedules` y su día efectivo, incluido lo que el cálculo lee: `S_d` y `ExpectedStart`.
   - Bloqueo: depende de 3c.
8. **3h — distribuciones acordadas.**
   - Implementa: `GET/POST · PUT /work-week-distributions`, asignarlas, y la advertencia de riesgo del art. 61 (NRM-021, ZG-06) con `LegalRiskAcknowledgedByUserId`.
   - Bloqueo: el documento (`DocumentAttachmentId`) apunta a `compl.Attachment`, que llega con BLK-F2-010. Es la misma situación que `PA-019-2` de BLK-F1-019, así que hace falta una decisión del dueño (`PA-F2-003-7`).
9. **3i — menores al programar y en el cálculo.**
   - Implementa: una consulta de `Age16Date` y `MajorityDate` por fecha en `Organization.Contracts`. Con ella, el bloqueo al asignar, sobrescribir o versionar cuando alcanza a un menor (TST-015, parte de programación). También `UnderSixteen` y `UnderEighteen` reales en `WorkdayInputsReader`.
   - Bloqueo: depende de 3b, 3e y 3f. Ver `PA-F2-003-6`. La alerta alta y `MinorOvertime` son de BLK-F2-011.
10. **3j — banderas de RN-049 y RN-050 en la jornada.**
    - Implementa: `IsSundayWork`, `RestDayWorkMinutes = min(W_d, L_d)` en `RestDay`, `HolidayWorkMinutes` en `Holiday`, y el 7.º día consecutivo (TST-019, las partes que no son alertas).
    - Bloqueo: guardar `SeventhConsecutiveDay` y `HolidayWorkWithoutDesignation` necesita `att.ComplianceAlert`, que es de BLK-F2-011. `WorkedWithoutWeeklyRest` no tiene columna en 06 (§6).
11. **3k — tolerancias.**
    - Implementa: lo que falte de RF-TUR-007 en la configuración: la ventana de marcaje anticipado y, si el dueño la pide, la tolerancia por plantilla.
    - Bloqueo: `PA-F2-003-8`. RF-TUR-007 CA1 (el retardo) se acredita con BLK-F2-005.
12. **3l — impacto de un cambio de versión legal.**
    - Implementa: la lista de horarios, rotaciones y distribuciones que excederán la versión legal que entra en vigor en 60 días (RN-047; RF-TUR-012 CA1).
    - Bloqueo: `PA-F2-003-9` (si va en este bloque o en el tablero de BLK-F2-011 y BLK-F3).
13. **3m en adelante — UX-095 completo, en varios PR.**
    - Implementa: turnos partidos y pausas por día, plantillas flexibles y sin horario, rotaciones con su vista previa de 4 semanas y sus cuadrillas, sobrescrituras, distribuciones con documento, validación en vivo y la pestaña de impacto.
    - Bloqueo: cada pantalla espera a su API. La validación en vivo necesita un endpoint de vista previa que 07 no tiene (§6).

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

## 3. `SUPUESTO`

1. `SUPUESTO:` **`PositionsJson` es un arreglo** con una entrada por posición desde la posición 0, así que `CycleLengthDays` es su longitud (06 solo dice "posición → `WorkScheduleVersionId` + día o `Rest`"). Una entrada es `"Rest"` o `{"workScheduleVersionId","day"}`: el turno de ese día de esa versión, con sus tramos, pausas y clasificación.
2. `SUPUESTO:` **un ciclo tiene de 2 a 366 días** y al menos un turno. El tope cabe en `smallint` y cubre un ciclo anual. Un ciclo de 1 día es una plantilla diaria, y uno sin turnos no programa nada.
3. `SUPUESTO:` **el ciclo sigue hacia atrás del ancla.** Para una fecha anterior, `pos(d)` se calcula igual, con el módulo positivo. Que la asignación empiece antes del ancla no es un error.
4. `SUPUESTO:` **el desfase de una cuadrilla va de 0 a N − 1.** Un desfase mayor equivale a uno menor y solo confunde. 06 lo guarda en `smallint`.
5. `SUPUESTO:` **en una rotación, la semana de RN-041 es la semana de calendario** desde `week_start_day` (RN-006). Sus días libres se designan como en una plantilla semanal: el domingo primero, después los demás en orden, tantos como pide `weekly_rest_days_per_6_worked`. Una semana sin días libres no tiene `RestDay`, y es justo lo que advierte el art. 69.
6. `SUPUESTO:` **el art. 69 de una rotación se mide en cada 7 días seguidos del ciclo**, desde cualquier posición, no solo en las semanas que hoy ve cada cuadrilla. Así se cubren las cuadrillas que se agreguen después y un cambio de `week_start_day`. Con un descanso por semana, equivale a "más de 6 días programados consecutivos" de RN-047. Es más estricto que mirar solo las semanas de calendario, y puede advertir de una semana que hoy no trabaja ninguna cuadrilla.
7. `SUPUESTO:` **los límites legales salen del catálogo versionado** (`weekly_rest_days_per_6_worked`, `week_start_day` y, en 3b, `daily_max_hours.*`, `weekly_max_ordinary_hours` y `minors_*`), nunca de constantes (invariante 7). El único 7 del código es el número de días de una semana.
8. `SUPUESTO:` **ninguna regla legal se acepta en silencio.** Lo que hoy advierte (art. 61, 59, 63 y 69) se guarda solo con `acceptWarnings` y queda en `ValidationResultJson`, como en 4b-2. Lo de menores bloquea siempre, sin `acceptWarnings` (RN-047, nivel F; RN-051; NRM-024).
9. `SUPUESTO:` **una rotación con asignaciones no cambia sus posiciones, su ancla, su longitud ni sus desfases en la misma fila** (3d y 3e, hasta `PA-F2-003-4`). Hacerlo reescribiría días pasados, y con ellos las jornadas ya calculadas. `PUT` solo cambia el nombre y el estado, y agrega cuadrillas nuevas. Un cambio de ciclo es una rotación nueva con su asignación desde una fecha.
10. `SUPUESTO:` **la forma de `flex`** (3c): `{"bandStart","bandEnd","coreStart"?,"coreEnd"?,"targetMinutes"?, "weeklyTargetMinutes"?,"days":[…]}`. Lleva exactamente uno de los dos objetivos y los días de la semana que se trabajan. La clasificación del art. 60 de un día flexible usa el intervalo `[bandStart, bandStart + T_d]` más las pausas no computables. 06 solo nombra `flex`, sin campos.
11. `SUPUESTO:` **los días evaluados de una rotación son los de 4b-2:** desde el primer día de su asignación (o desde hoy, al guardarla sin asignar) hasta 60 días después del más tardío entre hoy (UTC) y ese día, partiendo en cada cambio de versión legal (3b y 3e).

## 4. `PREGUNTA ABIERTA`

1. `PREGUNTA ABIERTA (PA-F2-003-1):` **¿Toda posición de descanso de una rotación es `RestDay`?** Para un ciclo 4×4 (cuatro días de trabajo y cuatro de descanso), ¿son descanso semanal los cuatro días, o solo los que se designan (y los demás `NonWorkingDay`, donde trabajar es tiempo extra y no "descanso laborado")? RN-041 habla de "días libres de la semana" de un horario, y RF-TUR-008 dice que los descansos "se derivan del horario o la rotación". Elección conservadora (3a): solo los designados por semana de calendario, igual que en una plantilla. Así no se inflan `RestDayWorkMinutes` ni la prima del art. 73. El 7.º día de RN-050 sigue protegiendo.
2. `PREGUNTA ABIERTA (PA-F2-003-2):` **¿Quién declara los días de descanso de quien no tiene horario** (RN-044, RF-TUR-013) y dónde se guardan? Viene abierta desde BLK-F1-004 (el campo `restDays`). Mientras, sin horario no hay `RestDay`.
3. `PREGUNTA ABIERTA (PA-F2-003-3):` **¿Cómo es `flex`?** Falta definir los campos, si las horas núcleo pueden ser solo un inicio, qué días se trabajan con objetivo semanal y cómo se clasifica el día (art. 60) antes de conocer la hora real. Elección conservadora: `SUPUESTO` 10.
4. `PREGUNTA ABIERTA (PA-F2-003-4):` **¿Se versiona una rotación?** 06 no le da vigencia y 07 permite `PUT /shift-rotations`. Elección conservadora: `SUPUESTO` 9.
5. `PREGUNTA ABIERTA (PA-F2-003-5):` **¿Cómo se deshace o reemplaza una sobrescritura?** 07 solo tiene `GET/POST /employees/{employeeId}/shift-overrides`, y 06 la hace única por día. Elección conservadora: un segundo `POST` del mismo día es 409. Deshacerla espera la respuesta; mientras, se corrige con otra sobrescritura en otro día o con una corrección de la jornada.
6. `PREGUNTA ABIERTA (PA-F2-003-6):` **¿Qué se bloquea para un menor al programar?** RN-047 dice "< 18: domingo o festivo programado". 10 dice "domingo o con extra". 07 dice "`block` en menores" en `/work-schedules`, pero una plantilla no tiene trabajador. Elección conservadora:
   - Se bloquea toda asignación, sobrescritura o versión que, para un menor alcanzado en la fecha, programe domingo o festivo, `S_d > L_d` o una semana sobre el máximo (lo que sería extra programada).
   - Si es menor de 16, también lo que pase de 6 h al día o de 3 h seguidas sin reposo de 1 h.
   - Lo que se asigna a un equipo, centro, razón social u organización se evalúa contra cada menor que alcanza.
   - La plantilla sola no bloquea.
7. `PREGUNTA ABIERTA (PA-F2-003-7):` **¿Cuál es el documento de una distribución acordada antes de BLK-F2-010?** Las opciones son las de `PA-019-2`: (a) una carga mínima de adjuntos; (b) una referencia en texto con su `SUPUESTO`; (c) esperar a BLK-F2-010. Sin documento, la distribución no cuenta como acuerdo y el exceso diario del art. 61 se trata como no documentado (advertencia y justificación, RN-047).
8. `PREGUNTA ABIERTA (PA-F2-003-8):` **¿Hay tolerancias por plantilla?** RF-TUR-001 y UX-095 las ponen en la plantilla. 03 §12.3 y 06 solo las tienen como políticas por nivel. Además, la "ventana de marcaje anticipado" de RF-TUR-007 no tiene clave. Elección conservadora: solo las políticas que ya existen; la plantilla las muestra, pero no las cambia.
9. `PREGUNTA ABIERTA (PA-F2-003-9):` **¿Dónde va la lista "Impacto 2027"** de RF-TUR-012 CA1: en este bloque (UX-095), en el tablero de cumplimiento (BLK-F2-011) o en ambos?
10. `PREGUNTA ABIERTA (PA-F2-003-10):` **¿En qué nivel se lee `schedule_excess_action`** cuando la plantilla o la rotación no tiene trabajador? Elección conservadora: al guardar una plantilla o rotación se advierte siempre. Se bloquea al asignar, si la política vigente en algún nivel alcanzado dice `block`.
11. `PREGUNTA ABIERTA (PA-F2-003-11):` **¿A qué fecha se atribuye la prima dominical** de una jornada que cruza la medianoche (VL-04, README §4.1)? RN-049 usa `premium_day_attribution = workday_date`, y el reparto calendario ya se exporta. 3j sigue RN-049 tal cual.

## 5. Trazabilidad por parte

| Parte | RF y CA | RN, NRM | Entidades y API | Pruebas |
|---|---|---|---|---|
| 3a | RF-TUR-003 CA1 (el cálculo; se acredita en 3e), RF-TUR-008 CA1 (el mensaje; se acredita en 3e) | RN-042, RN-041, RN-047 (art. 69); NRM-033 | — (forma de `PositionsJson` de ENT-ShiftRotation) | TST-019 (b), parte de programación |
| 3b | RF-TUR-002 y RF-TUR-008 en rotaciones | RN-047, RN-046, RN-051; NRM-020, NRM-022, NRM-024, NRM-033 | — | TST-015 y TST-016, partes puras |
| 3c | RF-TUR-004 (cálculo de CA1 y CA2) | RN-043, RN-045; NRM-020 | — | — |
| 3d | — | RN-040, RN-042 | ENT-ShiftRotation, ENT-ShiftOverride, ENT-WorkWeekDistribution | Integración: RLS y restricciones |
| 3e | RF-TUR-003 CA1, RF-TUR-008 CA1, RF-TUR-010 (rotaciones) | RN-040, RN-042, RN-047 | `/shift-rotations`, `/schedule-assignments` (API-Admin-Policies) | — |
| 3f | RF-TUR-003 CA2 | RN-040 (1), RN-041 (`DesignatedToWork`); NRM-036 | ENT-ShiftOverride, `/employees/{employeeId}/shift-overrides` | — |
| 3g | RF-TUR-004 (la plantilla) | RN-043 | ENT-WorkScheduleVersion, `/work-schedules` | — |
| 3h | RF-TUR-002 (con documento) | RN-047 (art. 61 con acuerdo); NRM-021 | ENT-WorkWeekDistribution, `/work-week-distributions` | — |
| 3i | — | RN-051, RN-046; NRM-024 | consulta de edades en `Organization.Contracts` | TST-015 (programación) |
| 3j | RF-TUR-008 CA2 (la marca), RF-HEX-007 (insumo) | RN-049, RN-050; NRM-034, NRM-036 | `att.WorkdayRecord` | TST-019 |
| 3k | RF-TUR-007 (configuración) | RN-061 y RN-071 (insumos) | políticas `Attendance.*` | — |
| 3l | RF-TUR-012 CA1 | RN-047 (60 días) | — | TST-016 (advertencia) |
| 3m+ | RF-TUR-001…008 en la web | — | UX-095 | e2e de la web |

**CA del bloque que dependen de otro bloque:**

- RF-TUR-004 CA2 y RF-TUR-007 CA1 miden el retardo (RN-061), que es de BLK-F2-005 ("RF-TUR-007 (uso)"). Este bloque da `LateRef`, `ExpectedStart` y las tolerancias; los CA se acreditan cuando BLK-F2-005 calcule el retardo.
- RF-TUR-007 CA2 (RN-071) ya lo calcula BLK-F1-016. Se acredita junto con CA1.

## 6. Conflictos y huecos en los documentos

Ninguno hace incompatible la parte 3a. Los que tocan partes futuras llevan su `SUPUESTO` o su `PREGUNTA ABIERTA`.

1. **Nombres de las edades:** 03 RN-051 dice `Turns16On` y `Turns18On`; 06 y el código dicen `Age16Date` y `MajorityDate` (D36).
2. **"Terminado cuando" incluye CA de otro bloque:** RF-TUR-004 CA2 y RF-TUR-007 CA1 son retardos de BLK-F2-005, que depende de este bloque (§5).
3. **Menores al programar:** RN-047 ("domingo o festivo"), 10 ("domingo o con extra") y 07 ("`block` en menores" en plantillas) no dicen lo mismo (`PA-F2-003-6`).
4. **Tolerancias:** RF-TUR-001 y UX-095 las ponen por plantilla, pero 03 §12.3 y 06 no tienen dónde guardarlas. Además, la ventana de marcaje anticipado no tiene clave (`PA-F2-003-8`).
5. **Forma de `flex` y de `PositionsJson`:** 06 no la define (`SUPUESTO` 1 y 10).
6. **Vigencia de la rotación:** `PUT /shift-rotations` puede reescribir el pasado (`PA-F2-003-4`).
7. **Deshacer una sobrescritura:** no existe en 07 (`PA-F2-003-5`).
8. **`WorkedWithoutWeeklyRest`:** RN-050 la marca como *(nuevo)*, pero no tiene columna en 06 `att.WorkdayRecord`. La alerta necesita `att.ComplianceAlert` (BLK-F2-011).
9. **Documento de la distribución:** `DocumentAttachmentId` necesita `compl.Attachment` (BLK-F2-010) (`PA-F2-003-7`).
10. **Vista previa:** UX-095 pide validación en vivo y vista previa de la rotación, pero 07 no tiene un endpoint de vista previa ni de horario efectivo (igual que en BLK-F1-004 §13).

## 7. Cambios a docs propuestos

Solo son propuestas. Van en un PR de documentación aparte, con `validate_contracts.py --update-manifest`, y no forman parte de este PR.

- 03 RN-051: usar `Age16Date` y `MajorityDate` (los nombres de 06 y D36), o que 06 adopte `Turns16On` y `Turns18On`.
- 06 ENT-ShiftRotation: describir `PositionsJson` como en `SUPUESTO` 1 y decidir su vigencia (`PA-F2-003-4`).
- 06 ENT-WorkScheduleVersion: definir los campos de `flex` (`SUPUESTO` 10).
- 06 `att.WorkdayRecord`: agregar `WorkedWithoutWeeklyRest bit` (RN-050).
- 07 API-Admin-Policies:
  - Agregar cómo se deshace una sobrescritura (`PA-F2-003-5`).
  - Agregar un `POST /work-schedules/preview` (o `/shift-rotations/preview`) que valide sin guardar.
  - Agregar un `GET /employees/{employeeId}/effective-schedule?from=&to=`.
  - Aclarar que el `block` de menores aplica al asignar, no a la plantilla (`PA-F2-003-6`).
- 03 §12.3: una clave para la ventana de marcaje anticipado de RF-TUR-007, o quitarla del RF (`PA-F2-003-8`).
- 10 BLK-F2-003 "Terminado cuando": RF-TUR-004 CA2 y RF-TUR-007 CA1 se acreditan con BLK-F2-005.
- 03 RN-041: decir cómo se designa el descanso semanal en una rotación (`PA-F2-003-1`).

## 8. Cómo se valida

```bash
dotnet restore Jornada.slnx --locked-mode
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet test --project tests/Jornada.Modules.Scheduling.Tests -c Release --no-build
dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build
python3 tools/check_rf_tests.py && python3 tools/check_sec_tests.py && python3 tools/check_banned_packages.py
```

La parte 3a no tiene integración: no toca SQL.

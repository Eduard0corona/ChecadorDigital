# BLK-F1-004 — Horarios, modalidad y zona del día (Scheduling)

> **Estado (4-dic-2026):** en curso. Las partes 4a (#124), 4b (#125), 4b-2 (#126), 4c (#127), 4d-1 (#128), 4d-2 (#129), 4e-1 (#130), 4e-2 (#131), 4f-1 (#132), 4f-2a (#133), 4f-2b (#134), 4g-1 (#135) y 4g-2 (#136) están en `main`. Falta la 4e-3, que espera la `PREGUNTA ABIERTA` del domicilio de teletrabajo; mientras, sigue BLK-F1-005.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-003. Los bloques de F1 se integran en serie, en el orden de 10 §3.
>
> El bloque (10 BLK-F1-004) se entrega en partes, cada una en su PR:
>
> 1. **4a** (#124; §1): el núcleo puro, sin tablas ni endpoints.
>    - La clasificación del art. 60 (RN-045) y la conversión de una hora programada a UTC (RN-003), en `Scheduling.Contracts`, para compartirlas con el cálculo.
>    - La definición de un horario (`DefinitionJson`), su día en una fecha y una zona (las salidas de RN-040 y `S_d`, con las pausas de RN-026) y los tipos de día sin festivos (RN-041).
>    - TST-002 y la parte de conversión de TST-078.
> 2. **4b** (#125; §2): plantillas y versiones. `sched.WorkSchedule` y `sched.WorkScheduleVersion` con su migración (orden 50) y su auditoría, y `/work-schedules` (RF-TUR-001, con el tipo de jornada de RF-TUR-005 y las pausas de RF-TUR-006).
>    - **4b-2** (#126; §3): las advertencias de RN-047 del art. 61, 59, 63 y 69 al guardar una versión (RF-TUR-002, RF-TUR-005 y RF-TUR-006 CA2), con `acceptWarnings` y `ValidationResultJson`.
> 3. **4c** (#127; §4): festivos. `sched.HolidayCalendar` y sus entradas, `/holiday-calendars` y `/holidays` (RF-TUR-009, RN-048).
> 4. **4d**: asignaciones y horario efectivo, en dos PR.
>    - **4d-1** (#128; §5): asignaciones. `sched.ScheduleAssignment`, `/schedule-assignments` y el evento `ScheduleAssignmentChangedV1` (RF-TUR-010 sin el lote de CA1 ni el periodo cerrado de CA2).
>    - **4d-2** (#129; §6): el horario efectivo. RN-040 con la asignación más específica, RN-041 con festivos y RN-044 (sin horario), y la consulta por fecha que hace falta en `Organization.Contracts` (relación laboral, adscripción y equipos de cada día).
> 5. **4e**: modalidad, en tres PR.
>    - **4e-1** (#130; §7): la modalidad base con vigencia y los patrones híbridos. `sched.WorkModeAssignment`, `sched.HybridPattern`, `/employees/{employeeId}/work-modes` y `/hybrid-patterns` (RF-MOD-001 sin el motivo ni el CSV, y RF-MOD-002 sin las vistas de calendario).
>    - **4e-2** (#131; §8): la modalidad efectiva del día (RN-140 sin viajes ni excepciones): el patrón del trabajador, luego el de su equipo, luego el que nombra la modalidad base.
>    - **4e-3**: el domicilio de teletrabajo. `sched.TeleworkLocation` con el *pin* cifrado y `/me/telework-location` (RF-MOD-006).
> 6. **4f**: el contexto del día y la base de zonas, en tres PR.
>    - **4f-1** (#132; §9): `ISchedulingQueries.GetDayContextAsync(employeeId, date)` en `Scheduling.Contracts`: la modalidad efectiva, la zona de referencia de RN-002 sin viajes y el horario efectivo en esa zona.
>    - **4f-2a** (#133; §10): una sola tzdb por proceso (`JornadaTzdb`) en lugar de los proveedores estáticos de NodaTime, y la suite de las zonas de México que una tzdb nueva debe pasar (TST-116).
>    - **4f-2b** (#134; §11): `TzdbUpdateJob` semanal (descarga el `.nzd` de NodaTime, lo valida y lo publica en Blob) y la carga al iniciar cada host (05 §12, ADR-015).
> 7. **4g**: UX-095 mínima en la web (crear un horario fijo y asignarlo), en dos PR.
>    - **4g-1** (#135; §12): la lista de plantillas y el alta de una plantilla fija o semanal variable desde la cuadrícula de días, con su comida y las advertencias de RN-047.
>    - **4g-2** (#136; §13): las asignaciones (lista, alta con vigencia por trabajador, equipo, centro, razón social u organización, y fin). El horario efectivo de una persona en una fecha no tiene endpoint en 07: ver el `SUPUESTO` de §13.
>
> Fuera del bloque (10 BLK-F1-004): rotativos, flexibles, tolerancias y RN-047 completa, con las reglas de menores al programar (RN-051, art. 177 y 178; BLK-F2-003); viajes y excepciones de modalidad (BLK-F2-006).

## 1. Núcleo puro (parte 4a)

| Qué | Dónde | Cómo |
|---|---|---|
| Clasificación del art. 60 (RN-045) | `Scheduling.Contracts/Workdays/WorkdayClassifier.cs`, `WorkdayClassification`, `WorkdayType` | `Classify(intervals, zone, night, threshold)` suma el tiempo real de los intervalos (|I|) y el que cae en la ventana nocturna (N). El resultado es `Day` si N = 0, `Night` si D = 0, `Mixed` si N < umbral y `Night` en otro caso. Recorre cada intervalo por tramos: dentro de un intervalo de la zona el desplazamiento es fijo, así que cada tramo termina en la siguiente hora de la ventana, en el siguiente cambio de desplazamiento o al final del intervalo. La hora repetida del otoño cuenta dos veces si es nocturna; la hora saltada de la primavera no existe. Rechaza intervalos abiertos, desordenados o traslapados y un umbral que no sea positivo. |
| Ventana nocturna | `Scheduling.Contracts/Workdays/NightWindow.cs` | `FromParameter` lee el valor de `shift_window.night` del catálogo (`{"from":"20:00","to":"06:00"}`): `[from, to)`, cruzando la medianoche si `to` no es posterior a `from`. El umbral sale de `mixed_night_threshold_hours`. Ninguno de los dos es una constante del código (invariante 7). |
| Hora programada a UTC (RN-003) | `Scheduling.Contracts/Workdays/ReferenceTime.cs` | `InZone(local, zone)` usa `Resolvers.CreateMappingResolver(Resolvers.ReturnEarlier, Resolvers.ReturnStartOfIntervalAfter)`. Con eso, una hora inexistente toma el primer instante válido posterior (02:30 → 03:00) y una hora ambigua, su primera ocurrencia. `LenientResolver` no sirve: corre la hora saltada lo que dura el salto (02:30 → 03:30); una prueba lo fija. |
| Tipos de día | `Scheduling.Contracts/Workdays/DayKind.cs` | `Workday`, `NonWorkingDay`, `RestDay` y `Holiday` (RN-041). |
| Definición de un horario | `Domain/ScheduleDefinitionJson.cs`, `ScheduleDefinition`, `DayDefinition`, `ScheduledBreak`, `WallSpan`, `BreakType` | Lee `DefinitionJson` (06 ENT-WorkScheduleVersion). Devuelve la definición o todos los motivos de rechazo, cada uno con la ruta de su campo (`days.Mon.segments[0].start`). Los días y las pausas quedan en minutos de reloj desde la medianoche del día. Las reglas están en los `SUPUESTO` de abajo. |
| Día de un horario en una fecha (RN-040, RN-026) | `Domain/DayDefinition.Resolve`, `ScheduledDay`, `IntervalSets` | Convierte cada minuto de reloj en un instante con `ReferenceTime`. Las salidas son los tramos, las partes que toman las pausas que no computan, lo que queda (los intervalos que clasifica RN-045), `S_d` en tiempo real, `ExpectedStart`, `ExpectedEnd` y `ContinuousShift`. `ScheduledDay.Classify` aplica RN-045 con los parámetros del catálogo vigente en la fecha. |
| Descanso semanal designado (RN-041 sin festivos) | `Domain/ScheduleDefinition.KindOf` y `RestDays` | Un día trabajado es `Workday`. De los días libres, se designan como `RestDay` tantos como pida `weekly_rest_days_per_6_worked`: primero el domingo si está libre (art. 71) y luego los demás libres desde el primer día de la semana (`week_start_day`, RN-006). Los demás libres son `NonWorkingDay`. |
| Claves del catálogo | `Platform.Contracts/Regulatory/LegalParameterKeys.cs` | `ShiftWindowNight`, `MixedNightThresholdHours` y `WeeklyRestDaysPer6Worked`, con los nombres de la semilla `LFT-2026-05`. |
| Pruebas | `tests/Jornada.Modules.Scheduling.Tests` (proyecto nuevo, en `Jornada.slnx`) | 91 pruebas unitarias al fusionarse (92 con la del MINOR de #124, que llegó con la 4b). Las de propiedad usan generadores con semilla fija, sin paquete nuevo. Las de TST-078 usan la tzdb que trae NodaTime. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La librería compartida con el cálculo vive en `Scheduling.Contracts`.** 10 BLK-F1-004 pide "RN-045 en librería compartida con el cálculo" sin decir dónde. 05 §3.4 permite que Attendance consuma los contratos de Scheduling. Por eso la clasificación, la ventana nocturna, RN-003 y los tipos de día son públicos ahí, sin dependencias más allá de `SharedKernel` (NodaTime). No van en `SharedKernel`, que no lleva reglas de negocio (05 §3.2). La definición del horario y su resolución son internas del módulo: Attendance recibirá el día ya resuelto por `GetDayContext` (4f).
- `SUPUESTO:` **RN-045 compara tiempo real exacto, no minutos redondeados.** Para el horario todo cae en minutos enteros. Para la jornada real (BLK-F1-016), un intervalo con segundos cuenta sus segundos, y `N < umbral` se compara con esa precisión. Sin intervalos, el día es `Day` con cero minutos (N = 0).
- `SUPUESTO:` **Las horas de un día se colocan en orden.**
  - Cada hora va en su primera ocurrencia después de la anterior. Un tramo que termina a una hora anterior a la de su inicio termina al día siguiente (22:00–06:00), y un tramo posterior puede empezar después de la medianoche (18:00–23:00 y 00:30–03:00).
  - Los tramos de un día duran a lo más 24 horas desde el inicio del primero.
  - Un tramo que empieza y termina a la misma hora se rechaza. Dos tramos pueden tocarse (08:00–20:00 y 20:00–08:00).
  - La fecha del día es la del inicio de su primer tramo.
  - Los días no se traslapan entre sí, tampoco de domingo a lunes: un día que cruza la medianoche termina antes de que empiece el primer tramo del siguiente, o justo cuando empieza. Así ningún momento de la semana queda programado dos veces (la suma semanal de `S_d` de RN-040 y el turno de un marcaje de RN-004). El día que choca se rechaza en `days.<Día>`.
- `SUPUESTO:` **La ventana de una pausa va en la ocurrencia que traslapa la jornada.** Puede ser la noche anterior, el mismo día o el siguiente: la que traslapa el lapso entre el inicio del primer tramo y el fin del último. Si no traslapa ninguno, la pausa se rechaza. El ejemplo de 06 (comida de 14:00 a 15:00 entre los tramos 09:00–14:00 y 16:00–20:00) se lee y no descuenta nada.
- `SUPUESTO:` **Una pausa programada que no computa descuenta del horario lo mismo que RN-026 descuenta cuando no se marca: `min(expectedMinutes, |tramos ∩ ventana|)`.** RN-040 dice "`S_d` = Σ tramos − pausas no computables", pero una pausa fuera de los tramos no puede restar tiempo que no está programado. Para clasificar hace falta saber en qué minutos cae la pausa: se toma desde el inicio de su ventana. Dos pausas con la misma ventana toman partes consecutivas y nunca los mismos minutos. `punchRequired` no cambia `S_d`: solo decide, en la jornada real, si una pausa sin marcar se descuenta (RN-026).
- `SUPUESTO:` **La lactancia siempre computa (art. 170 fr. IV, RN-026).** Sin `computable`, una pausa de lactancia computa. Con `"computable": false`, se rechaza en vez de ignorar el valor.
- `SUPUESTO:` **Un horario fijo o semanal no lleva `flex`.** `flex` va omitido, nulo o vacío: los horarios flexibles llegan en BLK-F2-003.
- `SUPUESTO:` **A lo más 6 tramos y 6 pausas por día.** Se rechazan los campos desconocidos y los repetidos (JSON permite repetidos, pero su significado sería ambiguo), y cualquier valor de otro tipo.
- `SUPUESTO:` **Un tramo dentro de la hora saltada dura cero.** Se conserva en los tramos y no entra en los intervalos efectivos.
- `SUPUESTO:` **El descanso designado sale de la regla por defecto de RN-041.** `DefinitionJson` (06) no tiene campo para designar otro día. Ver la `PREGUNTA ABIERTA` de abajo.
- `SUPUESTO:` **Las pruebas de propiedad (la "P" de TST-002 y TST-078) usan generadores con semilla fija.** Así no hace falta un paquete nuevo (FsCheck exigiría declarar su licencia, D52). Cada propiedad compara contra un oráculo independiente:
  - la clasificación cuenta minuto por minuto, etiquetando cada minuto real con su hora local, en 2,000 casos;
  - la conversión mapea directo con la tzdb (`MapLocal`, la primera ocurrencia) en 3,000 casos.

  La mitad de los casos cae cerca de los cambios de desplazamiento de 2026 a 2030 en las zonas fronterizas. Rompiendo a propósito el corte en los cambios de desplazamiento, o usando `LenientResolver`, las dos propiedades fallan.

### Preguntas abiertas del bloque

Se hacen ahora para que el dueño pueda contestarlas antes de las partes que bloquean.

- `PREGUNTA ABIERTA:` **¿Se puede designar como descanso semanal otro día libre (art. 69, por convenio) distinto al de la regla por defecto?** Ejemplo: un 5×2 con miércoles y domingo libres donde el descanso pactado es el miércoles. Si sí, propongo un campo opcional `restDays` en `DefinitionJson` (cambio a 06). 4b no lo necesita: el campo sería aditivo y nada en 4b resuelve el descanso. 4d-2 sigue la regla por defecto como `SUPUESTO` (§6); el campo, si se aprueba, no migra nada.
- `PREGUNTA ABIERTA:` **¿`ScheduledWorkdayType` es de la versión o de cada día?** 06 lo guarda por versión, pero un horario semanal variable puede tener días diurnos y nocturnos. Propuesta: guardar la clasificación más restrictiva de la semana (la de menor máximo diario: nocturna, luego mixta, luego diurna) y calcular la de cada día al resolverlo. 4b sigue la propuesta como `SUPUESTO` (§2).
- `PREGUNTA ABIERTA:` **¿Qué distingue a `Fixed` de `WeeklyVariable`?** La definición es la misma (tramos por día de la semana). Propuesta: `Fixed` exige el mismo horario en todos los días trabajados; `WeeklyVariable` permite días distintos. 4b sigue la propuesta como `SUPUESTO` (§2).
- `PREGUNTA ABIERTA:` **¿Qué modalidad tiene un trabajador sin `WorkModeAssignment`?** RF-MOD-001 pide modalidad "sin huecos". Propuesta: `OnSite` implícito hasta la primera asignación. 4e-1 sigue la propuesta como `SUPUESTO` (§7).
- `PREGUNTA ABIERTA:` **Domicilio de teletrabajo:** ¿RH puede consultarlo o capturarlo (07 solo tiene `/me/telework-location`)? ¿El auditor lo ve? ¿De dónde sale su zona horaria si D45 prohíbe geocodificar: la elige el trabajador entre las de México o se toma la del centro? Bloquea 4e-3.
- `PREGUNTA ABIERTA:` **Un trabajador en varios equipos con asignación de horario:** ¿cuál gana en RN-040? Propuesta: la asignación de equipo con `ValidFrom` más reciente y, en empate, el menor `Id`. 4d-2 sigue la propuesta como `SUPUESTO` y marca el día (§6).

### Trazabilidad (parte 4a)

| Requisito | Código | Prueba |
|---|---|---|
| RN-045 / RF-TUR-005 (clasificación del art. 60) | `WorkdayClassifier`, `NightWindow` | `WorkdayClassifierTests` (TST-002): CP-02 en las 12 zonas, los ejemplos de RN-045 y de RF-TUR-005, los bordes de la ventana y del umbral, otro umbral y otra ventana que cambian el tipo (el valor sale del catálogo, no de una constante), la hora repetida y la saltada, intervalos reales con segundos y la propiedad contra el conteo minuto por minuto, con la ventana y el umbral también al azar |
| RN-003 (hora programada a UTC) | `ReferenceTime` | `ReferenceTimeTests` (TST-078): el ejemplo de Ciudad Juárez (7 y 9 horas), CP-03 (`S_d` 480 y 360), la hora saltada (no `LenientResolver`), la repetida y un tramo dentro del salto |
| TST-078 (conversión en las zonas de México) | `ReferenceTime`, `DayDefinition.Resolve` | `MexicanZonesTests`: la tabla de las 12 zonas es la de la tzdb en uso; un turno que cruza la medianoche dura lo mismo en todas en un día ordinario; las noches de cambio en la frontera; y la propiedad (tiempo real = reloj − cambio de desplazamiento) |
| RN-040 (salidas del día) / RN-026 (pausa programada) / RF-TUR-001 CA1 / RF-TUR-006 CA1 | `DayDefinition`, `ScheduledDay`, `IntervalSets` | `ScheduledDayTests`: 09–18 con comida 14–15 = 480; pausa que computa y lactancia; el ejemplo de 06; ventanas más largas que la pausa y a medias; dos pausas en la misma ventana; turno nocturno con pausa después de la medianoche; día partido después de la medianoche |
| 06 ENT-WorkScheduleVersion (`DefinitionJson`) | `ScheduleDefinitionJson` | `ScheduleDefinitionJsonTests`: el ejemplo de 06; 26 definiciones rechazadas con la ruta de su campo; todos los motivos a la vez; límites de tramos y pausas; 24 horas exactas; días que se traslapan (también de domingo a lunes) y turnos nocturnos que solo se tocan |
| RN-041 (tipos de día sin festivos) | `ScheduleDefinition.KindOf`, `RestDays` | `DayKindTests`: el ejemplo de RN-041 (5×2), sin domingo libre, otra semana y semana sin días libres |

No registra RF en `implemented-rf.txt`: RF-TUR-001, RF-TUR-005 y RF-TUR-006 completan sus CA con las plantillas y su asignación (4b y 4d).

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 10 BLK-F1-004: la librería compartida con el cálculo vive en `Scheduling.Contracts` (clasificación, ventana nocturna, RN-003 y tipos de día).
- 06 ENT-WorkScheduleVersion: las reglas de `DefinitionJson` de arriba (orden de las horas, 24 horas, días sin traslape entre sí, ventana que traslapa la jornada, lactancia, `flex` vacío, límites), y `restDays` si el dueño lo aprueba.
- 03 RN-040: `S_d` descuenta de cada pausa que no computa `min(ExpectedMinutes, |tramos ∩ Window|)`, desde el inicio de su ventana, igual que RN-026.
- 03 RN-045: con intervalos reales, la comparación con el umbral es en tiempo exacto; sin intervalos, `Day`.
- 11 TST-002 y TST-078: la "P" se cumple con generadores con semilla fija y un oráculo independiente.

## 2. Plantillas y versiones (parte 4b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tablas | `Persistence/ScheduleRecords.cs`, `SchedulingDbContext`, migración `WorkSchedules` (orden 50 del *migrator*, `SchedulingSchemaMigration`) | `sched.WorkSchedule` (`Mutable`) y `sched.WorkScheduleVersion` (`ContentImmutable`, solo `ValidTo` cambia) como en 06, con RLS por introspección, sus `CHECK` (tipos, estados, `ISJSON`, 0–10080 minutos, vigencia), la clave única por tenant y la de número de versión por plantilla. |
| Cifras de una versión | `Domain/ScheduleFigures.cs` | El tipo de jornada (RN-045, con `shift_window.night` y `mixed_night_threshold_hours` vigentes el primer día de la versión), `S_d` de cada día y su suma semanal. Se calculan una vez, al guardar. |
| API | `Schedules/WorkScheduleEndpoints.cs`, `WorkSchedules.cs`, `ScheduleContracts.cs` | `GET/POST /work-schedules`, `GET /work-schedules/{id}` y `POST /work-schedules/{id}/versions` (07, API-Admin-Policies): lectura con `Policy.View`; alta y versión con `Policy.Manage`, `Idempotency-Key` y alcance sobre todo el tenant. La vista devuelve la definición tal como se guardó, el tipo, los minutos por semana y los de cada día (`Mon` a `Sun`). |
| Auditoría | `Auditing/SchedulingAudit.cs`; `AuditedFields` pasa a `Jornada.Infrastructure.Auditing` | `WorkScheduleCreated` (los campos de la plantilla y `version.1` como un objeto con la definición como JSON) y `WorkScheduleVersionAdded` (`version.{n-1}` con su `validTo` y `version.{n}` completa). La entidad es la plantilla; una versión es una fila de su historial, como las relaciones de un trabajador. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Solo un alcance sobre todo el tenant crea plantillas o les agrega versiones.** Una plantilla es un objeto del tenant que cualquier trabajador puede llegar a tener, igual que los equipos de BLK-F1-002. RH con alcance de centro, área o razón social las consulta y recibe 403 al escribir.
- `SUPUESTO:` **Una versión nueva empieza después del primer día de la última, aunque esa fecha ya pasó.** Cierra la última con `ValidTo` = su primer día (vigencia semiabierta, 06 §1.4) y nunca toca otra. 409 `EffectiveDateConflict` si empieza el mismo día o antes. Si la fecha cae en un periodo ya calculado o cerrado, el recálculo y sus reglas son de los bloques del cálculo (BLK-F1-016 y siguientes); 4b no los anticipa.
- `SUPUESTO:` **El tipo de jornada es de la versión: el más restrictivo de sus días** (nocturna, luego mixta, luego diurna; la de menor máximo del art. 61). Es la propuesta de la `PREGUNTA ABIERTA` de §1. El tipo de cada día se calculará al resolverlo (4d/4f).
- `SUPUESTO:` **`Fixed` tiene las mismas horas cada día trabajado; con días distintos es `WeeklyVariable`.** Es la propuesta de la `PREGUNTA ABIERTA` de §1. Un `Fixed` con días distintos se rechaza en `kind` (400).
- `SUPUESTO:` **Una plantilla no tiene zona: sus cifras salen de la hora de reloj.** La zona se hereda del centro (RF-TUR-001). La versión se clasifica con la semana que empieza en su primer día, en UTC, sin cambios de hora. El día de un trabajador en una zona con cambio de hora lo resuelve RN-040 en su fecha (RN-003).
- `SUPUESTO:` **Las cifras usan los parámetros vigentes el primer día de la versión.** Si el catálogo cambia después, la versión conserva lo que se guardó: la jornada real se clasifica con los parámetros de su propio día (BLK-F1-016). Sin parámetros vigentes en esa fecha, 400 en `validFrom` (invariante 7: nunca constantes).
- `SUPUESTO:` **`Unscheduled` no lleva definición.** Guarda `{"days":{}}`, 0 minutos y tipo `Day`, sin leer parámetros. Una definición en una plantilla `Unscheduled` (o en su versión) se rechaza en `definition`.
- `SUPUESTO:` **`Flexible` se rechaza hasta BLK-F2-003** (400 en `kind`), aunque el `CHECK` de 06 ya lo admite.
- **`AuditedFields` pasa de Organization a `Jornada.Infrastructure.Auditing`** para que la usen todos los módulos. Las funciones estáticas quedan en `AuditValues` (CA1000). No cambia el comportamiento.

### Trazabilidad (parte 4b)

| Requisito | Código | Prueba |
|---|---|---|
| RF-TUR-001 CA1 (la plantilla L–V 09–18 con comida de 14 a 15 programa 8 h por día) | `ScheduleFigures`, `CreateWorkScheduleHandler` | `ScheduleFiguresTests`; `WorkScheduleEndpointsTests.RF_TUR_001_CA1_…` (480 por día, 2400 por semana, `Day`). La parte "cuando se asigna… lo ve en la app" llega con 4d y 4f. |
| RF-TUR-001 CA2 (una edición es una versión nueva y el historial conserva la anterior) | `AddWorkScheduleVersionHandler`, `sched.WorkScheduleVersion` `ContentImmutable` | `WorkScheduleEndpointsTests.RF_TUR_001_CA2_…` (historial con `validTo`, 409 `EffectiveDateConflict`, carrera de dos versiones) y `A_version_is_content_immutable_…` (230, 229 y 51001) |
| RF-TUR-005 (tipo de la plantilla) | `ScheduleFigures.Of` | `ScheduleFiguresTests` (06–14, 15:00–22:30, 18–01 y 22–05; la más restrictiva; los parámetros cuentan) y la plantilla vespertina `Mixed` por la API |
| RF-TUR-006 CA1 (pausas que computan y que no) | `ScheduleFigures.DailyMinutes` | `ScheduleFiguresTests` (540 con la pausa que computa, 480 con la comida) |
| SEC-029 (autorización) y TST-050 | `WorkScheduleEndpoints` | `WorkScheduleEndpointsTests.SEC_029_…` y las cuatro operaciones en las suites generadas (`OperationFixtures`), con aislamiento SEC-003 para `WorkSchedules_Get` y `WorkScheduleVersions_Create` |
| Aislamiento por tenant | RLS de `sched`, filtro de EF | `WorkScheduleEndpointsTests.The_templates_of_another_tenant_…` (404 y clave libre en otro tenant) |
| RF-ADM-017 (auditoría) | `SchedulingAudit` | `SchedulingAuditTests` (cobertura de columnas, `version.1`, cierre) y `WorkScheduleEndpointsTests.RF_ADM_017_…` (una entrada por comando, con persona y rol, nada si falla, cadena verificada) |
| Validación de la plantilla y de la versión | `ScheduleRules` | `ScheduleRulesTests` (clave, nombre, tipo, fecha, definición por tipo, rutas de los campos, todos los motivos a la vez) y `WorkScheduleEndpointsTests.A_template_is_refused_field_by_field_…` |

No registra RF en `implemented-rf.txt`: RF-TUR-001 completa su CA1 con la asignación (4d) y RF-TUR-005 y RF-TUR-006 con las advertencias de 4b-2.

### Cambios a docs propuestos (parte 4b)

- 07 `/work-schedules`: el cuerpo de alta (`code`, `name`, `kind`, `validFrom`, `definition`) y de versión (`validFrom`, `definition`), la vista con `dailyScheduledMinutes`, el filtro `kind` y los códigos `DuplicateWorkScheduleCode`, `EffectiveDateConflict` y `WorkScheduleBusy`.
- 06 ENT-WorkScheduleVersion: `ScheduledWorkdayType` es el más restrictivo de los días; `Unscheduled` guarda `{"days":{}}`.
- 06 ENT-WorkSchedule: qué distingue a `Fixed` de `WeeklyVariable`, si el dueño aprueba la propuesta.

## 3. Advertencias de RN-047 (parte 4b-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Reglas | `Domain/ScheduleWarnings.cs` (`ScheduleLimits`, `ScheduleWarning`) | Art. 61: `S_d` sobre el máximo diario del tipo de cada día (RN-045 del día). Art. 59: la semana sobre el máximo semanal vigente. Art. 63: un día marcado `continuous` sin una comida o un descanso (`Meal` o `Rest`) que dé dentro de la jornada al menos el mínimo (`DayDefinition.MinutesWithin`: `min(expectedMinutes, |tramos ∩ ventana|)`, como descuenta RN-026). Art. 69: una semana sin su día de descanso. Cada regla con los valores del catálogo vigentes en cada tramo de días evaluado; una advertencia repetida queda una vez, con el primer día en que aplica. |
| Evaluación | `ScheduleRules.EvaluateAsync` | Lee del catálogo la ventana nocturna, el umbral, los tres máximos diarios, el semanal, el descanso de la jornada continua y los días de descanso, desde el primer día de la versión hasta 60 días después del más tardío entre hoy y ese día, partiendo en cada cambio de la versión vigente de cualquiera de ellos (`ILegalParameters.GetNextChangeAsync`). Sin alguno, 400 en `validFrom`. |
| Siguiente cambio | `ILegalParameters.GetNextChangeAsync`, `CatalogSnapshot.NextChange` | El primer día después de una fecha en que la versión vigente de una clave es otra (u otra vez ninguna, o la primera). No basta el `ValidTo` de la vigente: de dos conjuntos con una versión para el mismo día gana el publicado después (RN-222), así que una reforma abierta publicada después empieza a regir en su primer día aunque la anterior siga abierta. Solo puede cambiar donde empieza o termina alguna versión de la clave, así que basta revisar esos días en orden. |
| API | `WorkScheduleDraft` y `WorkScheduleVersionDraft` con `acceptWarnings`; la vista con `warnings` y `warningsAcceptedBy` | Con advertencias y sin `acceptWarnings`, 400 `ScheduleWarningsNotAccepted` con cada mensaje en `errors.acceptWarnings` y nada guardado. Con `acceptWarnings: true`, se guarda: `ValidationResultJson` lleva los días evaluados y cada advertencia, y `AcceptedWarningsByUserId`, quien las aceptó. Ambos quedan en la bitácora con la versión. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Toda regla advierte; ninguna bloquea.** `P.Attendance.schedule_excess_action` vale `warn` por defecto (03 §12.3) y las políticas llegan con BLK-F1-005. Cuando existan, `block` rechazará la versión en lugar de pedir la aceptación.
- `SUPUESTO:` **Aceptar las advertencias es volver a guardar con `acceptWarnings: true`**, como `acceptLegalWarning` de `/policies` (07). La primera respuesta trae los mensajes en `errors.acceptWarnings` (la forma de error de 07 §1.3) y la versión guardada trae las advertencias completas en `warnings`.
- `SUPUESTO:` **Sin registro de acuerdos de distribución, ningún exceso diario cuenta con uno.** RN-047 pide justificación cuando no hay acuerdo documentado (RF-TUR-002). 4b-2 pide la aceptación con la persona que acepta, sin texto libre: un texto libre en la bitácora podría llevar datos personales. La referencia al acuerdo llega con los convenios (BLK-F2).
- `SUPUESTO:` **Los días evaluados van del primer día de la versión hasta 60 días después del más tardío entre hoy (UTC) y ese día.** RN-047 dice "por cada versión legal vigente en los próximos 60 días". Una versión que empieza en el pasado también se evalúa con los valores de su propio periodo.
- `SUPUESTO:` **Una jornada es continua cuando la definición lo dice** (`continuous: true`), no por tener un solo tramo. Así un sábado de 09:00 a 13:00 no advierte. Una comida o un descanso (`Meal` o `Rest`) que dé dentro de los tramos al menos `min_break_continuous_shift_minutes` cumple el art. 63, compute o no. Cuenta `min(expectedMinutes, |tramos ∩ ventana|)`: una ventana puede traslapar la jornada por unos minutos, así que `expectedMinutes` solo no dice cuánto descanso cae dentro (MAJOR de la segunda revisión de #126).
- `SUPUESTO:` **Solo una comida o un descanso es el descanso del art. 63** (MINOR de #126). La pausa de lactancia es otro derecho (art. 170 fr. IV) y siempre computa; un traslado no es reposo; una pausa personal no es la que concede el patrón. RN-047 solo dice "pausa ≥ 30 min": se toma la lectura que advierte más, y la advertencia se puede aceptar.
- `SUPUESTO:` **Art. 69 en una plantilla semanal es "los siete días trabajados".** Con un patrón que se repite cada semana, más de seis días seguidos solo ocurre si se trabajan los siete. El número sale de `weekly_rest_days_per_6_worked`.
- **Las reglas de menores** (art. 177 y 178, `block`) necesitan la edad del trabajador: van con el horario efectivo (4d-2). El listado de horarios que excederán un cambio de versión legal (RF-TUR-012 CA1) es un proceso aparte, fuera de 4b-2.
- Las claves `daily_max_hours.*` y `min_break_continuous_shift_minutes` entran a `LegalParameterKeys`; ya estaban en la semilla `LFT-2026-05`.
- **Los dos MINOR de la revisión de #125 van en esta parte.** Las claves de plantilla y las seis expresiones de `StructureVocabulary` terminan en `\z` en lugar de `$`: `$` también acepta un `\n` final, así que `"DIURNO\n"` pasaba la validación, se guardaba como otra clave y, con 32 caracteres más `\n`, el `INSERT` en `varchar(32)` respondía 500 en lugar de 400. La prueba de "una plantilla no tiene zona" ahora trabaja de lunes a sábado de 22:00 a 06:00, así que el sábado cruza el cambio de hora del 14 de marzo de 2027 en Ciudad Juárez: con una zona daría 420 minutos en lugar de 480.
- **El MAJOR de la revisión de #126: un tramo nuevo en cada cambio de versión, no solo en el `ValidTo`.** La evaluación partía solo en el `ValidTo` de los valores vigentes, así que una reforma publicada después y traslapada con un valor abierto (por ejemplo `daily_max_hours.day` = 7 desde el 1-mar-2027 sobre el 8 abierto desde 1970) no se evaluaba aunque cayera dentro de los 60 días. `ILegalParameters` gana `GetNextChangeAsync` y la evaluación parte en el más cercano de las ocho claves. Los tres MINOR de esa revisión también van aquí: las pruebas de `EvaluateAsync` (dos tramos, versión en el pasado, parámetro faltante, conjuntos traslapados), el flujo de advertencias en `POST /work-schedules/{id}/versions` y el art. 63 solo con `Meal` o `Rest`.

### Trazabilidad (parte 4b-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-TUR-002 CA1 (6×8 en 2027: "48 h programadas exceden el máximo semanal de 46 h vigente en 2027") | `ScheduleWarnings`, `ScheduleRules.EvaluateAsync` | `ScheduleWarningsTests.RF_TUR_002_CA1_…` y `WorkScheduleEndpointsTests.RF_TUR_002_and_RF_TUR_006_CA2_…` (400 sin aceptar, 201 al aceptar, la advertencia en la vista y en la bitácora; lo mismo en una versión nueva, que sin aceptar deja abierta la anterior) |
| RF-TUR-002 CA2 (un día de 10 h diurno advierte el art. 61) | `ScheduleWarnings` | `ScheduleWarningsTests.RF_TUR_002_CA2_…` y la prueba de integración |
| RF-TUR-005 (máximo de 8, 7 y 7.5 h por tipo, alerta al exceder) | `ScheduleLimits.DailyMax` | `ScheduleWarningsTests.RF_TUR_005_…` (18–01 y 18–01:30 nocturnas, 15–22:30 y 14:30–22:30 mixtas, 06–14 diurna) |
| RF-TUR-006 CA2 (jornada continua de 8 h sin pausa advierte el art. 63) | `ScheduleWarnings` | `ScheduleWarningsTests.RF_TUR_006_CA2_…` (sin pausa, con 30 min, con 20 min y sin marcar continua) y la prueba de integración |
| RN-047 art. 69 y cambio de valores en los días evaluados | `ScheduleWarnings` | `ScheduleWarningsTests.A_week_without_a_rest_day_…`, `Each_set_of_legal_values_…` (45 h dentro de 2027 y fuera de 2028) y `Every_rule_comes_at_once_…` |
| RN-047 días evaluados y tramos del catálogo; RN-222 conjuntos traslapados | `ScheduleRules.EvaluateAsync`, `CatalogSnapshot.NextChange` | `ScheduleEvaluationTests` (47 h desde el 7-dic-2026 advierte desde el 1-ene-2027; versión del 1-jun-2026 evaluada hasta hoy + 60; reforma publicada después desde el 1-mar-2027; 400 en `validFrom` sin un parámetro), `CatalogSnapshotTests.The_next_change_…`, `A_set_published_later_…`, `A_bound_of_a_version_…` y `RegulatoryCatalogTests.TST_079_…` sobre la semilla |
| Art. 63 solo con comida o descanso, y solo lo que cae dentro de la jornada | `ScheduleWarnings`, `DayDefinition.MinutesWithin` | `ScheduleWarningsTests.Only_a_meal_or_a_rest_…` (`Lactation`, `UncountedTravel` y `Personal` advierten) y `The_rest_of_article_63_is_the_part_of_the_break_inside_the_workday` (16:45–17:45 sobre 09:00–17:00 da 15 min y advierte; 16:15–17:15 da 45 y no) |

No registra RF en `implemented-rf.txt`: RF-TUR-002 y RF-TUR-005 completan su trazabilidad con la asignación (4d) y RF-TUR-006 con el descuento en la jornada real (BLK-F1-016).

### Cambios a docs propuestos (parte 4b-2)

- 07 `/work-schedules`: `acceptWarnings` en el alta y en la versión, el 400 `ScheduleWarningsNotAccepted` con `errors.acceptWarnings`, y `warnings` y `warningsAcceptedBy` en la vista.
- 06 ENT-WorkScheduleVersion: la forma de `ValidationResultJson` (`evaluatedFrom`, `evaluatedTo`, `warnings[]` con `code`, `legalBasis`, `day`, `from`, `message`).
- 03 RN-047: los días evaluados (desde el primer día de la versión hasta 60 días después del más tardío entre hoy y ese día), "continua" como lo que dice la definición y el descanso del art. 63 como una comida o un descanso.

## 4. Festivos (parte 4c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tablas | `Persistence/HolidayRecords.cs`, `SchedulingDbContext`, migración `HolidayCalendars` | `sched.HolidayCalendar` y `sched.HolidayCalendarEntry` (las dos `Mutable`) como en 06 ENT-HolidayCalendar, con RLS por introspección, sus `CHECK` (alcance y su id, entidad de 01 a 32, estado, tipo de día), la FK y la clave única por fecha. El calendario lleva `RowVersion` para su ETag. |
| Consultas a Organization | `IOrganizationQueries.GetWorkSiteEmployersAsync` y `EmployerExistsAsync` (`Organization.Contracts`) | Las razones sociales que operan en un centro, con su vigencia (06 ENT-WorkSiteEmployer), y si una razón social existe. Las dos pasan por el RLS de `org`: un id de otro tenant no existe. |
| Calendarios | `Holidays/HolidayCalendars.cs`, `HolidayEndpoints.cs`, `HolidayContracts.cs` | `GET/POST /holiday-calendars`, `GET/PUT /holiday-calendars/{id}` y `PUT /holiday-calendars/{id}/entries` (07, API-Admin-Policies). Lectura con `Policy.View`; escritura con `Policy.Manage` y alcance sobre todo el tenant. El alta pide `Idempotency-Key`; los dos `PUT`, `If-Match` (428 sin él, 412 con una versión vieja). `/entries` trae todos los días: una fecha que sigue cambia en su lugar, una que falta se borra y una nueva se agrega. |
| Festivos efectivos | `Holidays/EffectiveHolidays.cs` | `GET /holidays?year=&workSiteId=` (RN-048): los días del art. 74 de la plataforma y los de los calendarios activos que aplican. Sin centro, los de toda la organización; con centro, además los suyos y los de las razones sociales que operan en él, en los días en que operan. Cada día dice de dónde viene (`National` o `Calendar`, con el calendario y su alcance). |
| Auditoría | `Auditing/SchedulingAudit.cs` | `HolidayCalendarCreated`, `HolidayCalendarUpdated` y `HolidayCalendarEntriesReplaced` sobre el calendario. Cada día es una fila de su historial, `entry.{yyyyMMdd}` (el nombre de un campo de la bitácora solo lleva letras, dígitos, `_` y `.`). |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **"Todos" de 07 en `/holidays` es `Me.View`**, el permiso de cada rol del tenant salvo el kiosco. La fila de API-Admin-Policies de 07 §2.3 deja fuera a los trabajadores, y un festivo no nombra a nadie. Ver la `PREGUNTA ABIERTA` de abajo.
- `SUPUESTO:` **Solo un alcance sobre todo el tenant crea o cambia calendarios**, como las plantillas de 4b. RH con alcance de centro, área o razón social los consulta y recibe 403 al escribir.
- `SUPUESTO:` **La jornada electoral federal es nacional.** El art. 74 fr. IX aplica en todo el país, así que sale para todos sin calendario. Las elecciones locales llegan solo con `IncludeStateElectionsFor` de un calendario que aplica, cuando la plataforma las publica con su `StateCode`.
- `SUPUESTO:` **Un calendario de razón social aplica en un centro solo en los días en que esa razón social opera ahí** (vigencia semiabierta de 06 ENT-WorkSiteEmployer). Sin centro, no aplica: no hay a quién.
- `SUPUESTO:` **El alcance vive en el calendario** (`ScopeType`, `ScopeId`), así que `org.WorkSite.HolidayCalendarId` (06 ENT-WorkSite) queda sin uso. Un centro puede tener varios calendarios y Scheduling no escribe en `org`. Se propone a 06 quitar la columna.
- `SUPUESTO:` **Sin año, el año en curso en America/Mexico_City**, como `/legal-parameters` sin fecha. La zona de referencia del tenant llega con su configuración.
- `SUPUESTO:` **Nada se fusiona.** La misma fecha puede venir de varias fuentes (el 6 de junio, de la plataforma y de un calendario con la elección local), cada una con la suya. El cálculo (BLK-F1-016) lee la fecha. Orden: por fecha, primero los nacionales y luego los calendarios por nombre.
- `SUPUESTO:` **A lo más 500 días por calendario**, con fechas de 1970 a 9998 como el catálogo. Un calendario de varios años de una empresa queda muy por debajo.
- **Un calendario no se borra:** 07 no tiene `DELETE`. `Status = Inactive` lo deja de aplicar y conserva sus días.
- **Una carrera entre dos cambios de días** termina en 412: el calendario toma una versión nueva con cada cambio de días, y si el `INSERT` de una fecha choca con la clave única antes de que la versión falle, también responde 412.
- **Un id de razón social o de centro de otro tenant** responde 404 (07 §2.4), tanto en el alcance de un calendario como en `workSiteId`.
- **RF-TUR-009 CA2 por trabajador** ("solo afecta a los trabajadores adscritos a ese centro") llega con la adscripción vigente en cada fecha (4d y 4f). 4c resuelve por centro. El festivo trabajado como incidencia (art. 75) y que no descuente vacaciones son del cálculo y de las vacaciones.
- **El MINOR de la revisión de #127 va en esta parte (4d-1).** La prueba de RF-TUR-009 CA2 ahora pone días del calendario de la razón social B en los bordes de su vigencia: el 2-mar-2027 no sale en Monterrey (su `ValidTo` ahí, exclusivo), el 30-jun-2027 no sale en Mérida (un día antes de su `ValidFrom`) y el 1-jul-2027 sí sale. Antes ninguna fecha caía en un borde, así que un `<=` en lugar de `<` pasaba.

### Preguntas abiertas (parte 4c)

- `PREGUNTA ABIERTA:` ¿`/holidays` lleva su propio permiso en 07 §2.3 o basta `Me.View`? ("Todos" en 07, sin fila en la matriz).
- `PREGUNTA ABIERTA:` RN-048 dice "jornada electoral dom 6-jun (activable por entidad)". ¿La federal se activa por entidad, o solo las locales? 4c la toma como nacional.

### Trazabilidad (parte 4c)

| Requisito | Código | Prueba |
|---|---|---|
| RF-TUR-009 CA1 (2027: 1-ene, 1-feb, 15-mar, 1-may, 16-sep, 15-nov y 25-dic, más las jornadas electorales) | `GetEffectiveHolidaysHandler` sobre `ILegalParameters.GetHolidaysAsync` | `HolidayEndpointsTests.RF_TUR_009_CA1_…` (los ocho días con su clave, la federal como `Election`, el año por defecto en la zona de referencia) |
| RF-TUR-009 CA2 (un festivo local del centro Mérida solo aplica ahí) | `GetEffectiveHolidaysHandler` | `HolidayEndpointsTests.RF_TUR_009_CA2_…` (Mérida contra Monterrey y sin centro, la razón social con su vigencia de entrada y de salida, la elección local de la entidad 31, el calendario inactivo) |
| RN-048 (aplica si es nacional o coincide con la razón social o el centro) | ídem | ídem |
| SEC-029 (autorización) y TST-050 | `HolidayEndpoints` | `HolidayEndpointsTests.SEC_029_…` y las seis operaciones en las suites generadas (`OperationFixtures`), con aislamiento SEC-003 para las que llevan ids |
| 07 §1.6 (ETag e If-Match) | `HolidayRules.Expect`, `RowVersion` | `HolidayEndpointsTests.A_calendar_and_its_days_change_only_from_the_version_read_…` (428, 412, un `PUT` que repite no escribe, días en su lugar) |
| Aislamiento por tenant (07 §2.4) | RLS de `sched` y de `org`, filtro de EF | `HolidayEndpointsTests.The_calendars_and_the_work_sites_of_another_tenant_…` |
| RF-ADM-017 (auditoría) | `SchedulingAudit` | `SchedulingAuditTests` (cobertura de columnas, `entry.{yyyyMMdd}` con la forma de la bitácora) y `HolidayEndpointsTests.RF_ADM_017_…` (una entrada por comando, nada si falla, cadena verificada) |
| Validación | `HolidayRules` | `HolidayRulesTests` y `HolidayEndpointsTests.A_calendar_is_refused_field_by_field_…` |

No registra RF en `implemented-rf.txt`: RF-TUR-009 completa su CA2 con la adscripción por fecha (4d y 4f).

### Cambios a docs propuestos (parte 4c)

- 07 `/holiday-calendars`: el alta (`name`, `scopeType`, `scopeId`, `includeStateElectionsFor`, `entries` opcional), la edición (los mismos más `status`, sin días), `/entries` con la lista completa, la vista con `entries` y `etag`, y el resumen con `entryCount`.
- 07 `/holidays`: la forma de cada día (`date`, `source`, `kind`, `key`, `name`, `legalBasis`, `stateCode`, `holidayCalendarId`, `scopeType`, `scopeId`) y el año por defecto.
- 07 §2.3: el permiso de `/holidays`, si el dueño decide la pregunta.
- 06 ENT-WorkSite: quitar `HolidayCalendarId`.
- 03 RN-048: la federal como nacional (o por entidad, si el dueño lo decide) y el calendario de razón social solo en los días en que opera en el centro.

## 5. Asignaciones (parte 4d-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tabla | `Persistence/AssignmentRecords.cs`, `SchedulingDbContext`, migración `ScheduleAssignments` | `sched.ScheduleAssignment` como en 06 ENT-ScheduleAssignment, con el bloque `[C]`. Es `ContentImmutable`: solo cambian `ValidTo`, `UpdatedAtUtc` y `UpdatedByUserId`. RLS por introspección. `CHECK`: el nivel es uno de los seis de 06, `TargetId` es nulo solo para `Tenant`, hay exactamente una plantilla o una rotación y `ValidTo > ValidFrom`. FK a la plantilla e IX `(TenantId, TargetType, TargetId, ValidFrom) INCLUDE (ValidTo)`. |
| Trigger de contenido con `RowVersion` | `Jornada.DbMigrator` (`TableCatalogReader`, `PermissionScriptBuilder`) | El trigger `AFTER UPDATE` de una tabla `ContentImmutable` ya no toma las columnas `rowversion` por contenido. SQL Server las cambia en cada `UPDATE` y `UPDATE()` las da por cambiadas, así que la primera tabla `ContentImmutable` con el bloque `[C]` completo respondía 51001 a cualquier cambio de estado. Prueba en `AppendOnlyTests`. |
| Consultas a Organization | `IOrganizationQueries.EmployeeExistsAsync` y `TeamExistsAsync` (`Organization.Contracts`) | Si un trabajador o un equipo existe. Con `GetWorkSiteEmployersAsync` y `EmployerExistsAsync` de 4c cubren los cuatro niveles con id, todas por el RLS de `org`: un id de otro tenant no existe. |
| Asignaciones | `Assignments/ScheduleAssignments.cs`, `ScheduleAssignmentEndpoints.cs`, `AssignmentContracts.cs`, `AssignmentVocabulary.cs` | `GET/POST /schedule-assignments`, `GET /schedule-assignments/{id}` y `POST /schedule-assignments/{id}/end` (07, API-Admin-Policies). Lectura con `Policy.View`; escritura con `Policy.Manage` y alcance sobre todo el tenant (403 si no). Los dos `POST` piden `Idempotency-Key`. La lista filtra por `targetType`, `targetId`, `workScheduleId` y `activeOn`, con cursor por fecha de inicio e id. |
| Choque y carrera | `AssignmentRules.LockAsync` | Antes de buscar choques, el alta toma `sp_getapplock` (exclusivo, de la transacción, 10 s) sobre `sched.ScheduleAssignment/{tenant}/{nivel}/{destino}`. Dos altas del mismo destino a la vez crean una y la otra recibe 409 `ScheduleAssignmentOverlap`. Si espera más de 10 s, recibe 409 `ScheduleAssignmentsBusy`. Dos fines a la vez: el segundo choca con el `RowVersion` y recibe el mismo 409. |
| Evento | `Scheduling.Contracts/IntegrationEvents/ScheduleAssignmentChangedV1.cs`, `IOutbox` | El primer evento de integración del producto (07 §5.2): ids, `ValidFrom` (el primer día que puede cambiar: el inicio de un alta o el nuevo fin), nivel y destino. Va en la misma transacción que el cambio. El JSON del *outbox* gana convertidores ISO de `LocalDate` e `Instant` (`NodaTimeJsonConverters`), y la regla 7 de arquitectura acepta `LocalDate`. |
| Auditoría | `Auditing/SchedulingAudit.cs` | `ScheduleAssignmentCreated` (nivel, destino, plantilla, inicio y fin) y `ScheduleAssignmentEnded` (solo `validTo`) sobre la asignación. Una entrada por comando. |
| Pruebas | `AssignmentRulesTests`, `SchedulingAuditTests`, `ScheduleAssignmentEndpointsTests`, `AppendOnlyTests`, `OperationFixtures` | Validación por campo, cursor, nombre del candado, evento y vista. Cobertura de columnas de la auditoría. Ocho pruebas de integración y las cuatro operaciones en las suites de TST-050. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Solo un alcance sobre todo el tenant asigna o termina asignaciones**, como las plantillas y los calendarios. RH con alcance de centro, área o razón social las consulta y recibe 403 al escribir. Ver la `PREGUNTA ABIERTA` de abajo.
- `SUPUESTO:` **Quien tiene `Policy.View` lee todas las asignaciones.** Una asignación solo lleva ids y fechas, y el horario de cada trabajador ya lo leía con las plantillas. La vista por trabajador con su alcance es el horario efectivo (4d-2, 4f).
- `SUPUESTO:` **4d-1 solo asigna plantillas.** Las rotaciones y su cuadrilla son de BLK-F2-003, y el acuerdo de distribución semanal es de RF-TUR-002. `shiftRotationId`, `crewCode` y `workWeekDistributionId` no están en el contrato y se rechazan con 400 `ValidationFailed` (miembro desconocido, como `/punches`), no se ignoran. Las columnas sí existen, como en 06, para no migrar después.
- **`PolicyGroup` se asigna desde BLK-F1-005 (parte 5f).** Hasta entonces la API lo rechazaba (400 en `targetType`) porque los grupos no existían. Ahora pide el grupo (400 sin él, 404 si no es del tenant) y la lista filtra por grupo.
- `SUPUESTO:` **La vigencia es semiabierta, como las versiones de plantilla**: `validTo` es el primer día que ya no cubre. Una asignación de un día va del 4 al 5 de enero. Dos periodos que se tocan (uno termina el día en que empieza el otro) no chocan.
- `SUPUESTO:` **Un fin solo se adelanta.** `POST /{id}/end` exige `validTo` posterior a `ValidFrom` y, si ya tenía fin, anterior a ese fin. Si no, responde 409 `EffectiveDateConflict`, el código de las versiones. Alargar una asignación es crear otra desde su fin: el historial no se reescribe.
- `SUPUESTO:` **La plantilla debe estar activa y regir desde el inicio de la asignación**: su primera versión empieza en `validFrom` o antes. Si no, 400 en `workScheduleId` o en `validFrom`. Una plantilla que luego se inactiva no termina sus asignaciones.
- `SUPUESTO:` **El inicio puede estar en el pasado.** RN-223 recalcula desde un cambio de horario. RF-TUR-010 CA2 (periodo cerrado) y RN-224 llegan con los periodos de nómina. No hay periodos cerrados todavía y nada se calcula aún con las asignaciones.
- `SUPUESTO:` **La asignación masiva por filtro o CSV (RF-TUR-010 CA1) queda fuera de 4d-1.** El CSV es el `ImportJob` de RF-ADM-007 (`Kind = ScheduleAssignments`). Una asignación a un equipo, centro o razón social ya cubre a sus trabajadores sin lote.
- `SUPUESTO:` **`GET /schedule-assignments/{id}` se agrega a 07**, que solo lista `GET/POST` y `/{id}/end`. Es el `Location` del 201 y lo que lee TST-050.
- `SUPUESTO:` **El evento lleva `LocalDate`** y el *outbox* lo escribe en ISO 8601 (`"2027-01-04"`). Sin los convertidores, System.Text.Json escribía un objeto con sus propiedades. El nivel va como número (0 a 5, fijos) en la enumeración del contrato.
- **Un destino o una plantilla de otro tenant responden 404** (07 §2.4), en el alta y en los filtros de la lista. Un `targetId` sin `targetType` se busca en los cuatro niveles. `Jornada.IntegrationTests` ahora migra el esquema `outbox` en `ApiServer`, porque los comandos ya publican.
- **Una asignación no se borra:** 07 no tiene `DELETE`. Se termina.
- **Las reglas de menores al asignar (art. 177 y 178)** pasan a 4d-2. Necesitan la edad del trabajador en cada fecha y, para un equipo, centro o razón social, a quiénes alcanza la asignación cada día: es el horario efectivo.

### Preguntas abiertas (parte 4d-1)

- `PREGUNTA ABIERTA:` ¿RH con alcance de centro, área o razón social debe poder asignar horarios a los trabajadores de su alcance (y a su centro)? 4d-1 lo limita a un alcance sobre todo el tenant, como las plantillas.
- `PREGUNTA ABIERTA:` (de §1, ahora de 4d-2) un trabajador en varios equipos con asignación de horario: ¿cuál gana en RN-040?

### Trazabilidad (parte 4d-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-TUR-010 (asignar con vigencia a trabajador, equipo, centro, razón social o tenant, sin perder el historial) | `CreateScheduleAssignmentHandler`, `EndScheduleAssignmentHandler`, `ListScheduleAssignmentsHandler` | `ScheduleAssignmentEndpointsTests.RF_TUR_010_a_template_is_assigned_to_each_level_…` (los cinco niveles, filtros, páginas, lectura, fin y su adelanto, `Location`, repetición con la misma llave, un evento por cambio) y `RF_TUR_010_a_new_assignment_never_overlaps_…` |
| Sin choque por carrera | `AssignmentRules.LockAsync` | `Two_overlapping_assignments_of_the_same_target_sent_at_once_…` (cinco rondas, 201 y 409, una fila) y `A_new_assignment_that_waits_too_long_…` (candado tomado por SQL: 409 `ScheduleAssignmentsBusy`, otro destino no espera) |
| 07 §5.2 (`ScheduleAssignmentChangedV1` por *outbox*) | `AssignmentRules.Changed`, `IOutbox` | `AssignmentRulesTests` y las filas del *outbox* en la prueba de RF-TUR-010 (tenant, tipo, `validFrom` del alta y del fin) |
| SEC-029 (autorización) y TST-050 | `ScheduleAssignmentEndpoints`, `AssignmentRules.OutOfScope` | `ScheduleAssignmentEndpointsTests.SEC_029_…` y las cuatro operaciones en las suites generadas (`OperationFixtures`), con aislamiento SEC-003 |
| Aislamiento por tenant (07 §2.4) | RLS de `sched` y de `org`, filtro de EF | `ScheduleAssignmentEndpointsTests.The_targets_templates_and_assignments_of_another_tenant_are_not_found` |
| RF-ADM-017 (auditoría) | `SchedulingAudit` | `SchedulingAuditTests` (cobertura de columnas, campos del alta y del fin) y `ScheduleAssignmentEndpointsTests.RF_ADM_017_…` (una entrada por comando, nada si falla, cadena verificada) |
| 06 §5.1 (`ContentImmutable` con `RowVersion`) | `PermissionScriptBuilder.ContentImmutableTrigger` | `AppendOnlyTests.SEC_005_a_content_immutable_table_with_a_rowversion_…` |
| Validación | `AssignmentRules` | `AssignmentRulesTests` y `ScheduleAssignmentEndpointsTests.An_assignment_is_refused_field_by_field_…` |

No registra RF en `implemented-rf.txt`: RF-TUR-010 completa su CA1 con el lote y su CA2 con los periodos cerrados, y su vista de horario efectivo llega con 4d-2.

### Cambios a docs propuestos (parte 4d-1)

- 07 `/schedule-assignments`: el alta (`targetType`, `targetId`, `workScheduleId`, `validFrom`, `validTo` opcional), el fin (`validTo`), la vista (`id`, `targetType`, `targetId`, `workScheduleId`, `validFrom`, `validTo`), los filtros de la lista y `GET /{id}`.
- 07 §1.3 (códigos): `ScheduleAssignmentOverlap` y `ScheduleAssignmentsBusy` (409), y `EffectiveDateConflict` para un fin que no adelanta.
- 07 §5.2: la forma de `ScheduleAssignmentChangedV1` (`assignmentId`, `validFrom`, `targetType`, `targetId`) y fechas en ISO 8601.
- 06 ENT-ScheduleAssignment: los `CHECK` (nivel, `TargetId` nulo solo para `Tenant`, `ValidTo > ValidFrom`), la FK a `WorkSchedule` y la clase `ContentImmutable` con `ValidTo` como estado.
- 06 §5.1: el trigger de contenido no cuenta las columnas `rowversion`.

## 6. Horario efectivo (parte 4d-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Dónde está el trabajador cada día | `Organization.Contracts/EmployeePlacements.cs`, `IOrganizationQueries.GetEmployeePlacementsAsync` | Las relaciones laborales (razón social, alta y baja **inclusiva**), las adscripciones (centro y su zona IANA, vigencia semiabierta) y las membresías de equipo (vigencia semiabierta) de un trabajador, en tres consultas por el RLS de `org`. Da `null` si el id no es de un trabajador del tenant. `EmploymentOn`, `AdscriptionOn` y `TeamsOn` responden por fecha. |
| Precedencia | `Domain/AssignmentPrecedence.cs` | El paso 2 de RN-040, puro: entre las asignaciones vigentes en el día que nombran al trabajador, a uno de sus equipos de ese día, a su centro o a su razón social de ese día, o al tenant (sin destino), gana el nivel más específico (`Employee > Team > WorkSite > Employer > Tenant`). Empate entre equipos: ver los `SUPUESTO`. |
| Día efectivo | `Domain/EffectiveDay.cs` (`EffectiveDays.Resolve`) | Con la asignación elegida, su versión, los festivos del día y los valores vigentes: el `DayKind` de RN-041 con `IsHoliday` y `DesignatedToWork`, el día programado de 4a (tramos, pausas, `S_d`, `ExpectedStart`, `ExpectedEnd`, turno continuo) solo en un `Workday`, y su clasificación del art. 60 (RN-045). Sin asignación o con una plantilla `Unscheduled`, RN-044. |
| Servicio | `Schedules/EffectiveSchedules.cs` (interno, `Scoped`) | `GetDaysAsync(trabajador, primero, último, zona)` y `GetDayAsync`: a lo más 366 días por llamada. Lee en una consulta cada cosa del rango (asignaciones, plantillas con todas sus versiones, calendarios activos con sus días) y resuelve cada día en memoria. Los festivos nacionales salen del catálogo una vez por año. Lo usará `GetDayContext` (4f), y después las reglas de menores al programar (BLK-F2-003); no tiene endpoint. |
| Valores del catálogo | `Schedules/LegalValues.cs` | `week_start_day`, `weekly_rest_days_per_6_worked`, `shift_window.night` y `mixed_night_threshold_hours` vigentes en cada día (AI-01 §4, invariante 7). Un valor que falta o de otro tipo es un catálogo roto: excepción, nunca un valor por defecto. `WorkSchedules` ahora lee sus valores con la misma clase. |
| Regla 7 y regla 8 de arquitectura (MINOR de #128) | `ArchitectureRules.IntegrationEvents.cs`, `ArchitectureRules.LogClassification.cs` | Comparaban los tipos de NodaTime por nombre completo: un tipo propio llamado `NodaTime.LocalDate` pasaba. Ahora comparan con `typeof(NodaTime.LocalDate)`, `typeof(NodaTime.Instant)` y `typeof(NodaTime.Duration)`. Los *fixtures* `FxR7Violator.Contracts` y `FxLogViolator` declaran `NodaTime.LocalDate`, `NodaTime.Instant` y `NodaTime.Duration` falsos (`internal`, para no chocar con los reales en `Jornada.ArchitectureTests`, que referencia todos los *fixtures*: CS0433) y un evento con `LocalDateTime`, que sigue fuera de la lista. |
| Pruebas | `AssignmentPrecedenceTests`, `EffectiveDaysTests`, `EffectiveScheduleTests`, `FixtureTests` | 5 y 7 pruebas unitarias, 3 de integración contra SQL Server con tres trabajadores, dos razones sociales, dos centros en zonas distintas, dos equipos, dos calendarios y tres plantillas, y las dos aserciones nuevas de las reglas 7 y 8. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El descanso semanal sigue la regla por defecto de RN-041** (el domingo si es libre; si no, el primer día libre desde `week_start_day`), con `weekly_rest_days_per_6_worked` días. `DefinitionJson` no permite designar otro día (`PREGUNTA ABIERTA` de §1). Si el dueño aprueba `restDays`, el campo es aditivo y solo cambia `ScheduleDefinition.KindOf`.
- `SUPUESTO:` **Dos o más equipos del trabajador con asignación el mismo día: gana la de `ValidFrom` más reciente y, en empate, la de menor `Id`, y el día lleva `AmbiguousTeams`** para avisar de una configuración a revisar, como el empate entre `PolicyGroup` de RN-220. Desde BLK-F1-005 (parte 5f) el campo se llama `Ambiguous` y marca también el empate de prioridad entre grupos. Es la propuesta de la `PREGUNTA ABIERTA` de §1. Un solo equipo con asignación no es empate aunque el trabajador esté en varios.
- `SUPUESTO:` **El nivel `Employer` es la razón social de la relación laboral vigente en el día**, no la del centro de adscripción. Un centro puede servir a varias razones sociales (4c); la relación laboral dice para quién trabaja la persona. Desde BLK-F1-005 (parte 5f), el nivel `PolicyGroup` alcanza a quien es miembro del grupo ese día y, entre varios grupos con asignación, gana el de mayor prioridad (RN-040).
- `SUPUESTO:` **Los festivos de un día (RN-048) son los nacionales del art. 74 y los de los calendarios activos del tenant, de la razón social de la relación laboral y del centro de la adscripción vigentes ese día**, con las elecciones locales que cada calendario incluye (`includeStateElectionsFor`, 4c). Un traslado cambia los calendarios desde su fecha. El orden es estable: los nacionales primero, luego los calendarios por nombre e id.
- `SUPUESTO:` **Un día sin horario (RN-044) es `Workday`, u `Holiday` si le aplica un festivo, sin descanso declarado.** RN-044 habla de "días de descanso declarados", pero no hay dónde declararlos todavía (06 no tiene campo para una plantilla `Unscheduled` ni para un trabajador sin asignación). RN-049 sí cuenta el festivo trabajado de una persona sin horario, por eso el festivo sí se marca.
- `SUPUESTO:` **Solo un `Workday` tiene día programado.** Un festivo, un descanso o un día libre no tienen tramos, `S_d` ni clasificación, aunque la plantilla tenga tramos ese día de la semana. `DesignatedToWork` es siempre falso hasta que exista la sobrescritura de un día (paso 1 de RN-040, 06 ENT-ShiftOverride), que es la que designa un festivo para laborar (art. 75).
- `SUPUESTO:` **La zona de referencia por omisión es la del centro de la adscripción vigente en el día** (RN-002 presencial). Quien llama puede pasar otra (la de teletrabajo o un viaje, 4e y 4f) y se usa en todos los días del rango.
- `SUPUESTO:` **Los días sin relación laboral o sin adscripción vigente se omiten**: antes del alta, después de la baja (inclusiva) o en un hueco entre dos relaciones. Un id que no es de un trabajador del tenant da una lista vacía, igual que un trabajador de otro tenant (RLS de `org` y de `sched`).
- `SUPUESTO:` **Un dato guardado que rompe una regla del módulo es una excepción, no un día sin horario**: una plantilla sin versión vigente en un día de su asignación (4d-1 lo impide al asignar) o una definición que ya no se lee (4b la valida al guardar). Así un error nunca se presenta como "sin horario". El mensaje lleva solo ids y fechas.
- `SUPUESTO:` **`week_start_day` sale del catálogo `L`** (`LFT-2026-05`, `"Monday"`). La política del tenant que pueda cambiarlo llega con BLK-F1-005; entonces `EffectiveSchedules` la leerá antes que el catálogo.
- **Las reglas de menores al programar (RN-051, art. 177 y 178) no son de este bloque.** §3 y §5 las dejaban para el horario efectivo, pero 10 las pone en BLK-F2-003 ("menores (RN-051, NRM-024: bloqueo de programación en domingo o con extra)"), con la validación completa de RN-047 que BLK-F1-004 excluye, y RN-051 no está en lo que BLK-F1-004 implementa. Cuando lleguen, usarán este servicio para saber a qué menores alcanza una asignación cada día.
- **Regla 7 y regla 8 (MINOR de #128):** la respuesta del hilo hablaba de un `NodaTime.LocalDate` falso `public`; los falsos son `internal` (con `CS0436` suprimido en los dos *fixtures*), porque `Jornada.ArchitectureTests` referencia los *fixtures* y uno público choca con el real (CS0433). Las reglas cargan los ensamblados en el contexto por omisión, así que `typeof` compara la identidad real del tipo.

### Preguntas abiertas (parte 4d-2)

- Las dos de §1 que 4d-2 resuelve con `SUPUESTO`: el descanso designado por convenio (`restDays`) y el empate entre equipos.

### Trazabilidad (parte 4d-2)

| Requisito | Código | Prueba |
|---|---|---|
| RN-040 paso 2 (asignación más específica, vigencia semiabierta) | `AssignmentPrecedence.Choose` | `AssignmentPrecedenceTests` (los cinco niveles quitando el más específico cada vez, solo los destinos del trabajador ese día y después de un traslado, primer y último día, empate entre equipos, `Tenant` sin destino) |
| RN-040 pasos 2 y 3 sobre datos reales (nivel, versión vigente en `d`, sin horario) | `EffectiveSchedules.GetDaysAsync` | `EffectiveScheduleTests.RN_040_each_day_takes_the_most_specific_assignment_…` (centro, equipo, trabajador por un día, versión 2 desde su fecha, empate entre dos equipos, plantilla `Unscheduled`) |
| RN-040 salidas (`S_d`, `ExpectedStart`, `ExpectedEnd` en la zona de referencia) / RN-003 | `EffectiveDays.Resolve`, `ScheduledDay` | `EffectiveDaysTests.RN_040_example_…` (480 minutos, Ciudad de México y Tijuana) y `RN_003_a_night_shift_across_the_change_of_hour_of_Ciudad_Juarez_…` |
| RN-041 (tipos de día con festivos, `IsHoliday`) | `EffectiveDays.Resolve` | `EffectiveDaysTests.RN_041_example_…` (domingo 10, sábado 9 y viernes 1 de enero de 2027) y `A_holiday_on_the_weekly_rest_…` |
| RN-044 (sin horario) | `EffectiveDays.Resolve`, `EffectiveSchedules` | `EffectiveDaysTests.RN_044_…` y `EffectiveScheduleTests.Without_any_assignment_every_day_is_without_schedule_…` |
| RN-048 (festivos aplicables por centro y razón social del día) | `EffectiveSchedules.HolidayIndex` | `EffectiveScheduleTests.RN_040_…` (el calendario de Mérida antes del traslado, el de Beta después) y `Without_any_assignment_…` (1 de enero nacional y el calendario del centro) |
| RN-002 presencial (zona del centro de cada día) y aislamiento por tenant | `EffectiveSchedules`, RLS de `org` y `sched` | `EffectiveScheduleTests.A_worker_is_resolved_only_on_the_days_of_a_relation_and_in_the_zone_asked_and_never_across_tenants` (alta a mitad del rango, zona explícita, id desconocido, límites del rango, asignación del tenant B) |
| AI-01 §4 invariante 7 (valores vigentes, no constantes) | `LegalValues`, `EffectiveSchedules.RulesAsync` | `EffectiveDaysTests.The_weekly_rest_and_the_classification_come_from_the_values_in_force_…` (otro inicio de semana, dos descansos, otro umbral) y `A_definition_goes_with_…` |
| PRV-002 (regla 7) y SEC-047 (regla 8) por identidad de tipo | `ArchitectureRules.IntegrationEvents`, `ArchitectureRules.LogClassification` | `FixtureTests.PRV_002_R7_reports_types_that_borrow_the_names_of_NodaTime_…` y `SEC_047_R8_denies_by_default_…` (`BorrowedNodaTimeLogged`) |

No registra RF en `implemented-rf.txt`: RF-TUR-010 (vista del horario efectivo) y RF-TUR-013 se cierran cuando el horario efectivo llegue a los demás módulos y a la web (4f, 4g).

### Cambios a docs propuestos (parte 4d-2)

- 03 RN-040: el empate entre equipos del trabajador (más reciente, luego menor `Id`, con aviso), y el nivel `Employer` es la razón social de la relación laboral del día.
- 03 RN-041: el día programado (tramos, `S_d`, clasificación) solo existe en un `Workday` o en un `Holiday` con `DesignatedToWork`.
- 03 RN-044: cómo se declaran los días de descanso de una persona sin horario (campo en 06 o en la asignación), y que sus días son `Workday` u `Holiday` mientras no se declaren.
- 03 RN-048: los calendarios que aplican son los de la razón social y el centro vigentes en el día, no los de hoy.
- 06 ENT-Employment, ENT-EmployeeAssignment y ENT-TeamMembership: la baja es inclusiva y las adscripciones y membresías son semiabiertas, como ya las trata el código.

## 7. Modalidad base y patrones híbridos (parte 4e-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tablas | `Persistence/WorkModeRecords.cs`, `SchedulingDbContext`, migración `WorkModes` | `sched.WorkModeAssignment` y `sched.HybridPattern` como en 06, con el bloque `[C]`. La modalidad es `ContentImmutable` (solo cambian `ValidTo`, `UpdatedAtUtc` y `UpdatedByUserId`); el patrón es `Mutable` (07 `PUT` con `If-Match`). RLS por introspección. `CHECK`: la modalidad es una de las cuatro de 06, `HybridPatternId` va si y solo si es `Hybrid`, el dueño es `Employee` o `Team`, `ISJSON(WeekPatternJson)` y `ValidTo > ValidFrom`. FK de la modalidad al patrón, `UQ (TenantId, EmployeeId, ValidFrom) INCLUDE (ValidTo)` e `IX (TenantId, OwnerType, OwnerId, ValidFrom) INCLUDE (ValidTo)`. |
| Patrón semanal | `Domain/WeekPattern.cs`, `Domain/WeekPatternJson.cs` | Puro. Lee `{"Mon":"Remote","Fri":"Remote"}` (una semana) o `{"weeks":[{…},{…}]}` (ciclo A/B), con los errores por ruta (`weeks[1].Fri`), y lo guarda en forma canónica (días desde el lunes, `weeks` solo para un ciclo). `ModeOn(fecha, inicio)` da la modalidad de un día: la semana A es la semana ISO del primer día del patrón. |
| Modalidad base | `WorkModes/WorkModeAssignments.cs`, `WorkModeEndpoints.cs` | `GET/POST /employees/{employeeId}/work-modes` (07, API-Admin-Policies): `Policy.View` para leer y `Policy.Manage` para asignar, con el trabajador en el alcance de quien llama (404 si no existe en el tenant, luego 403). El alta cierra la modalidad anterior en su primer día: la anterior cubre hasta el día previo (RF-MOD-001 CA2). La lista filtra por `activeOn` (RF-MOD-001 CA1) con cursor por fecha de inicio e id. |
| Patrones híbridos | `WorkModes/HybridPatterns.cs`, `WorkModeEndpoints.cs` | `GET/POST /hybrid-patterns`, `GET` y `PUT /hybrid-patterns/{id}` con `ETag` e `If-Match`. Lectura con `Policy.View`; escritura con `Policy.Manage` y alcance sobre todo el tenant. Un patrón no se traslapa con otro del mismo dueño (409 `HybridPatternOverlap`). El `PUT` cambia los días y el periodo, nunca el dueño, y no deja fuera el primer día de una modalidad híbrida que lo usa (409 `EffectiveDateConflict`). La lista filtra por `ownerType`, `ownerId` y `activeOn`. |
| Candados | `Persistence/SchedulingLocks.cs` | `sp_getapplock` (exclusivo, de la transacción, 10 s) compartido por las asignaciones de horario (antes en `AssignmentRules`), las modalidades (`sched.WorkModeAssignment/{tenant}/{trabajador}`) y los patrones (`sched.HybridPattern/{tenant}/{tipo}/{dueño}`). El alta de una modalidad `Hybrid` toma primero el del dueño de su patrón y luego el del trabajador; ningún cambio de patrón toma el de un trabajador, así que el orden no se cruza. Si espera más de 10 s, 409 `WorkModesBusy`. |
| Auditoría | `Auditing/SchedulingAudit.cs` | `WorkModeAssigned` sobre la modalidad nueva, con la que cerró como fila `previous.{yyyyMMdd}` (solo su `validTo`) en la misma entrada. `HybridPatternCreated` y `HybridPatternUpdated` con el patrón como objeto. Un `PUT` que repite el patrón no escribe ni audita. |
| *Fixtures* de las reglas 7 y 8 (MINOR de #129) | `FxR7Violator.Contracts`, `FxLogViolator` | `FxR7Violator.Contracts` ya no suprime `CS0436` en todo el proyecto: lo hace con `#pragma` solo alrededor de `FxBirthdayRecordedV1`. `FxLogViolator` lo conserva en el `.csproj`, porque el generador de `[LoggerMessage]` repite el tipo en `Logging.g.cs`, adonde no llega un `#pragma` del archivo. |
| Pruebas | `WeekPatternTests`, `WorkModeRulesTests`, `SchedulingAuditTests`, `WorkModeEndpointsTests`, `OperationFixtures` | 62 pruebas unitarias nuevas, 10 de integración contra SQL Server y las seis operaciones en las suites de TST-050. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un trabajador sin modalidad es presencial** (`OnSite` implícito hasta la primera). Es la propuesta de la `PREGUNTA ABIERTA` de §1. La lista queda vacía y la modalidad efectiva (4e-2) dirá `OnSite`.
- `SUPUESTO:` **Una modalidad nueva empieza después del inicio de la última del trabajador y la cierra.** Se puede programar un cambio futuro (RF-MOD-001). Insertar una antes de un cambio programado reescribiría el historial: 409 `EffectiveDateConflict`. No hay `/end` (07 no lo tiene), así que el historial no tiene huecos (06: "sin huecos"). El inicio puede estar en el pasado, como en las asignaciones de horario.
- `SUPUESTO:` **Asignar una modalidad pide al trabajador en el alcance de quien llama**, como los demás cambios de un trabajador (BLK-F1-002), y no un alcance sobre todo el tenant como las asignaciones de horario. La ruta cuelga del trabajador. Un patrón híbrido sí pide todo el tenant: uno de equipo alcanza a todos sus miembros.
- `SUPUESTO:` **Quien tiene `Policy.View` lee todos los patrones**, como las asignaciones de horario: un patrón solo lleva un id y los días de la semana.
- `SUPUESTO:` **La modalidad `Hybrid` nombra un patrón vigente en su primer día.** El `CHECK` de 06 solo pide que lo nombre; que rija ese día lo garantiza el candado del dueño del patrón, que el alta toma antes de leer su periodo y que también toma el `PUT` que lo mueve. El patrón puede ser del trabajador o de un equipo, nunca de otro trabajador (400). El patrón efectivo de cada día lo resuelve 4e-2: el del trabajador, luego el de su equipo, luego el que nombra la modalidad base.
- `SUPUESTO:` **Un patrón solo aplica a una modalidad base `Hybrid`.** Un patrón de equipo no vuelve remoto a un presencial: el art. 330-B pide un acuerdo por escrito (lo resuelve 4e-2).
- `SUPUESTO:` **La semana A de un ciclo es la semana ISO (de lunes) que contiene el primer día del patrón**, sin importar el `week_start_day` del tenant, para que el ciclo no se mueva si ese valor cambia. Antes de esa semana el ciclo sigue con la misma paridad.
- `SUPUESTO:` **Un día omitido en el patrón es presencial**, y un patrón tiene al menos un día remoto y uno presencial en su ciclo: si todos son iguales, la modalidad es `Remote` u `OnSite`, no `Hybrid`. Los valores de un día son `OnSite` o `Remote`; `Field` no lleva patrón.
- `SUPUESTO:` **`TeleworkAgreementRef` es de una modalidad `Remote` o `Hybrid`**, de 1 a 200 caracteres sin saltos de línea, y se guarda sin espacios alrededor. Se audita como dato simple: 06 no lo marca **DP**.
- `SUPUESTO:` **`GET /hybrid-patterns/{id}` se agrega a 07**, que solo lista `GET/POST · PUT`. Es el `Location` del 201 y la fuente del `ETag` del `PUT`.
- **El "motivo" de RF-MOD-001 no está en 06** y se rechaza como miembro desconocido (400), no se ignora. Va a los cambios propuestos. **El CSV de RF-MOD-001** es el `ImportJob` de RF-ADM-007, fuera de 4e-1.
- **Sin evento de integración:** 07 §5.2 no lista uno de modalidad. Lo pedirá el recálculo cuando la modalidad llegue al cálculo (BLK-F2-006).
- **Las vistas de calendario de RF-MOD-002** (jefe y app) llegan con la modalidad efectiva y la UI; RF-MOD-002 CA2 (el del trabajador prevalece) es de 4e-2.

### Preguntas abiertas (parte 4e-1)

- `PREGUNTA ABIERTA:` ¿RH con alcance de centro, área o razón social puede crear o cambiar los patrones de los trabajadores y equipos de su alcance? 4e-1 lo limita a un alcance sobre todo el tenant, como las plantillas y las asignaciones de horario.
- `PREGUNTA ABIERTA:` ¿El "motivo" de un cambio de modalidad (RF-MOD-001) se guarda? 06 no tiene la columna. Propuesta: `ReasonNoteId` como en `WorkModeException`.

### Trazabilidad (parte 4e-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-MOD-001 CA1 (la modalidad de cada fecha) y CA2 (la nueva cierra la anterior el día previo) | `CreateWorkModeAssignmentHandler`, `ListWorkModeAssignmentsHandler` | `WorkModeEndpointsTests.RF_MOD_001_a_new_mode_closes_the_one_before_…` (presencial y luego híbrido desde el 1-feb, `activeOn` del 31-ene y del 1-feb, cambio futuro, 409 al reescribir, páginas, misma llave, `Location`) |
| RF-MOD-002 (patrón semanal o quincenal por trabajador o equipo; CA1 lunes y viernes remotos) | `WeekPattern`, `WeekPatternJson`, `CreateHybridPatternHandler`, `UpdateHybridPatternHandler` | `WeekPatternTests` (CA1, ciclo A/B desde la semana ISO, paridad hacia atrás, forma canónica) y `WorkModeEndpointsTests.RF_MOD_002_a_calendar_is_created_read_and_changed_…` (`ETag`, 428, 412, sin traslape, en uso, filtros) |
| Validación | `WorkModeRules`, `HybridPatternRules` | `WorkModeRulesTests` y `WorkModeEndpointsTests.A_mode_is_refused_…` y `A_calendar_is_refused_…` (por campo y por ruta del día; nada se escribe) |
| Sin choque por carrera | `SchedulingLocks` | `Two_modes_of_a_worker_or_two_calendars_of_an_owner_sent_at_once_…` (cinco rondas), `A_hybrid_mode_and_a_change_of_its_calendar_sent_at_once_…` (cinco rondas: o la modalidad y luego 409 al `PUT`, o el `PUT` y luego 400 a la modalidad) y `A_change_that_waits_too_long_…` (409 `WorkModesBusy`) |
| SEC-029 (autorización por alcance) y TST-050 | `WorkModeEndpoints`, `WorkModeRules.EmployeeErrorAsync`, `HybridPatternRules.OutOfScope` | `WorkModeEndpointsTests.SEC_029_…` (RH de un centro dentro y fuera de su alcance, auditor, nómina y trabajador) y las seis operaciones en las suites generadas (`OperationFixtures`), con aislamiento SEC-003 |
| Aislamiento por tenant (07 §2.4) | RLS de `sched` y de `org`, filtro de EF | `WorkModeEndpointsTests.The_workers_teams_modes_and_calendars_of_another_tenant_are_not_found` |
| 06 §5.1 (`ContentImmutable`) | `table-classes.json`, trigger del DbMigrator | `WorkModeEndpointsTests.SEC_005_a_mode_changes_only_its_end_…` |
| RF-ADM-017 (auditoría) | `SchedulingAudit` | `SchedulingAuditTests` (cobertura de columnas, fila `previous`, patrón como objeto) y `WorkModeEndpointsTests.RF_ADM_017_…` (una entrada por comando, nada si falla o no cambia, cadena verificada) |

No registra RF en `implemented-rf.txt`: RF-MOD-001 completa el motivo y el CSV, y RF-MOD-002 sus vistas y su CA2 con la modalidad efectiva (4e-2).

### Cambios a docs propuestos (parte 4e-1)

- 07 `/employees/{employeeId}/work-modes`: el alta (`workMode`, `hybridPatternId`, `teleworkAgreementRef`, `validFrom`), la vista (con `validTo` calculado) y los filtros `activeOn`, `limit` y `cursor`.
- 07 `/hybrid-patterns`: el alta (`ownerType`, `ownerId`, `weekPattern`, `validFrom`, `validTo`), el `PUT` (`weekPattern`, `validFrom`, `validTo`), la vista con `etag`, `GET /{id}` y los filtros de la lista.
- 07 §1.3 (códigos): `HybridPatternOverlap` y `WorkModesBusy` (409), y `EffectiveDateConflict` para una modalidad que no empieza después de la última o un periodo de patrón que deja fuera una modalidad que lo usa.
- 06 ENT-WorkModeAssignment: la clase `ContentImmutable` con `ValidTo` como estado, el índice único `(TenantId, EmployeeId, ValidFrom)` y, si el dueño lo aprueba, `ReasonNoteId` para el motivo de RF-MOD-001.
- 06 ENT-HybridPattern: la forma de `WeekPatternJson` (días `Mon` a `Sun` con `OnSite` o `Remote`, días omitidos presenciales, `weeks` con exactamente dos semanas), la semana A de un ciclo y el índice por dueño.
- 03 RN-140: un trabajador sin modalidad es presencial, y un patrón solo aplica a una modalidad base `Hybrid`.

## 8. Modalidad efectiva (parte 4e-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Regla pura (RN-140) | `Domain/WorkModePrecedence.cs` | `Resolve(fecha, trabajador, equipos del día, modalidades, patrones)` da la modalidad del día (`OnSite`, `Remote` o `Field`, nunca `Hybrid`), su origen (`DayModeSource`), la modalidad base, el patrón que la dio y si hubo empate entre equipos. Sin modalidad base vigente, presencial. Una base que no es `Hybrid` rige todos sus días, sin importar los patrones. Una base `Hybrid` toma el patrón del trabajador vigente ese día; si no hay, el de un equipo suyo ese día; si no hay, el que nombra la base, si sigue vigente; si no hay ninguno, presencial con `NoPatternInForce`. Dos modalidades base vigentes el mismo día son una excepción (la 4e-1 nunca las guarda). |
| Servicio | `WorkModes/EffectiveWorkModes.cs` (`Scoped`) | `GetDaysAsync(trabajador, primero, último)` y `GetDayAsync`, a lo más 366 días por llamada, en el tenant del alcance. Los equipos de cada día salen de `GetEmployeePlacementsAsync` (4d-2). Tres consultas en todo el rango: los lugares del trabajador, sus modalidades base y los patrones del trabajador, de sus equipos del rango o nombrados por una base híbrida; ninguna consulta de patrones si ninguna base del rango es híbrida. Un patrón guardado que ya no se lee es una excepción con su id. No tiene endpoint: lo usa `GetDayContextAsync` (4f-1, §9). |
| Pruebas | `WorkModePrecedenceTests`, `EffectiveWorkModeTests` | 12 pruebas unitarias y 2 de integración contra SQL Server. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un patrón solo aplica a una modalidad base `Hybrid`.** RN-140 pone `HybridPattern` sobre la modalidad base sin decir de cuál. Así, el patrón de un equipo no vuelve remoto a un presencial (el art. 330-B pide un acuerdo por escrito para el teletrabajo), ni presencial a un remoto. Es la propuesta de la 4e-1 (§7).
- `SUPUESTO:` **Entre los patrones de varios equipos del trabajador, gana el que empezó después y luego el de menor `Id`, con `AmbiguousTeams`**, como el empate de las asignaciones de horario (§6).
- `SUPUESTO:` **El patrón que nombra la modalidad base es el último recurso**: aplica aunque el trabajador ya no esté en ese equipo. Así una modalidad híbrida nunca queda sin días remotos por un cambio de equipo.
- `SUPUESTO:` **Una modalidad híbrida sin patrón vigente ese día es presencial, con `NoPatternInForce`**, para revisar. Pasa si el `PUT` de un patrón lo acorta después del primer día de la modalidad que lo usa (la 4e-1 solo protege ese primer día).
- `SUPUESTO:` **Se resuelven los días de una relación laboral; la adscripción no importa**, a diferencia del horario efectivo: la modalidad es del trabajador, no del centro.
- **Sin viajes ni excepciones de modalidad** (`BusinessTrip`, `WorkModeException`): llegan con BLK-F2-006, por encima de esta regla.
- **No se guarda todavía en el `WorkdayRecord`** (RN-140 lo pide): esa tabla llega con el cálculo (BLK-F2).

### Trazabilidad (parte 4e-2)

| Requisito | Código | Prueba |
|---|---|---|
| RN-140 sin viajes ni excepciones | `WorkModePrecedence.Resolve`, `EffectiveWorkModes` | `WorkModePrecedenceTests` (sin modalidad, base no híbrida, patrón propio, de equipo, nombrado, sin patrón vigente, cambio de modalidad, ciclo A/B, dos bases el mismo día) y `EffectiveWorkModeTests.RN_140_…` (con datos reales: presencial, híbrida con el patrón del equipo, empate entre dos equipos, patrón propio, patrón nombrado y acortado) |
| RF-MOD-002 CA1 (lunes y viernes remotos) y CA2 (prevalece el del trabajador) | `WorkModePrecedence.Resolve` | `WorkModePrecedenceTests.RF_MOD_002_CA1_…` y `RF_MOD_002_CA2_…`, y `EffectiveWorkModeTests.RN_140_…` |
| Aislamiento por tenant | RLS de `sched` y `org`, filtro de EF | `EffectiveWorkModeTests.A_worker_without_modes_is_on_site_and_a_worker_of_another_tenant_has_no_days_here` |

No registra RF en `implemented-rf.txt`: a RF-MOD-002 le faltan las vistas de calendario del jefe y de la app (UI).

### Cambios a docs propuestos (parte 4e-2)

- 03 RN-140: un patrón aplica solo a una modalidad base `Hybrid`; el orden dentro de `HybridPattern` (del trabajador, de un equipo suyo ese día, el que nombra la base); el empate entre equipos; y que una híbrida sin patrón vigente es presencial con aviso.

## 9. Contexto del día (parte 4f-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Contrato | `Scheduling.Contracts/ISchedulingQueries.cs`, `DayContext.cs` | `GetDayContextAsync(trabajador, fecha)` da un `DayContext` con tres partes: `ReferenceZone` (nombre IANA y `MissingTeleworkLocation`), `WorkMode` (modalidad del día, su origen, la modalidad base, el patrón y el empate) y `Schedule` (tipo de día, festivo, asignación y versión, festivos, horas programadas en UTC con `S_d` y la clasificación de RN-045). Solo ids y enumeraciones (05 §3.4). `DayMode` y `DayModeSource` pasan de `Domain` al contrato. Null si ese día el trabajador no tiene relación laboral o adscripción, o si el id no es de un trabajador del tenant. |
| Implementación | `SchedulingQueries.cs` (`Scoped`) | Lee los lugares del trabajador una sola vez (`GetEmployeePlacementsAsync`) y los pasa a `EffectiveWorkModes` y a `EffectiveSchedules`, que ganan una sobrecarga con los lugares ya leídos. Primero resuelve la modalidad, porque RN-002 saca la zona de ella; luego el horario en esa zona. Copia los tipos internos a los del contrato. |
| Pruebas | `DayContextTests` | 2 de integración contra SQL Server, por el contrato público y en el alcance de un tenant, como lo leerá otro módulo. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un día remoto toma la zona del centro con `MissingTeleworkLocation`** hasta que la 4e-3 guarde los domicilios de teletrabajo (06 ENT-TeleworkLocation). RN-002 lo dice así para un trabajador sin domicilio: "zona del centro + alerta". Cuando exista la 4e-3, un día remoto con domicilio vigente tomará su zona y la marca quedará en false.
- `SUPUESTO:` **Sin viajes, la zona depende solo de la fecha.** RN-002 se evalúa "en el instante del primer `ClockIn` efectivo; si no hay, en el inicio programado". Sin viajes, la modalidad y la adscripción son de la fecha y nada cambia dentro del día. El instante importará con los tramos de un viaje (BLK-F2-006), y entonces la consulta recibirá el instante.
- `SUPUESTO:` **Sin adscripción ese día no hay contexto**, aunque haya relación laboral: sin centro no hay zona de referencia (RN-002) ni horario efectivo (4d-2).
- **Un día a la vez**, como lo pide 10 (`GetDayContext(employeeId, date)`). El cálculo por rango (Attendance, BLK-F2) puede pedir después una variante por rango sobre las mismas piezas internas, que ya leen hasta 366 días.
- **Todavía no la consume nadie**: el marcaje la usará con la regla de verificación por modalidad (BLK-F1-005, 05 §7.1 paso 4) y `/me/punch-context` con el horario de hoy y mañana (07).

### Trazabilidad (parte 4f-1)

| Requisito | Código | Prueba |
|---|---|---|
| 10 BLK-F1-004: `GetDayContext` con horario efectivo, modalidad efectiva y zona de referencia | `ISchedulingQueries`, `SchedulingQueries` | `DayContextTests.The_context_of_a_day_has_its_mode_the_zone_that_mode_gives_and_the_schedule_converted_in_that_zone` (día remoto con `MissingTeleworkLocation`, festivo del art. 74, día presencial después del cambio de horario de Tijuana con 16:00Z en vez de 17:00Z, sábado libre) |
| RN-002 sin viajes (parcial) | `SchedulingQueries.GetDayContextAsync` | La misma: remoto → zona del centro con la alerta; presencial → zona del centro sin ella |
| RN-044 y día sin lugar | `SchedulingQueries.GetDayContextAsync` | `DayContextTests.A_worker_not_placed_that_day_has_no_context_and_one_without_modes_or_schedule_is_on_site_and_unscheduled` |
| Aislamiento por tenant | RLS de `sched` y `org`, filtro de EF | La misma: el trabajador de otro tenant no tiene contexto aquí, y una asignación del tenant A para todo su tenant llega a Bruno pero no a la Ana del tenant B (MINOR de #132, en 4f-2a) |

No registra RF en `implemented-rf.txt`: RF-MOD-009 (zona de referencia) se completa con el domicilio de teletrabajo (4e-3) y los viajes (BLK-F2-006).

### Cambios a docs propuestos (parte 4f-1)

- 05 §3.4: nombrar `ISchedulingQueries.GetDayContextAsync` y su DTO (`DayContext` con zona, modalidad y horario del día) junto a `IOrganizationQueries`.
- 03 RN-002: sin viajes, la zona depende solo de la fecha, y un día sin adscripción no tiene zona de referencia.

## 10. Una tzdb por proceso y su validación (parte 4f-2a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tzdb del proceso | `SharedKernel/JornadaTzdb.cs` | `Source` y `Provider` dan la tzdb en uso: la embebida en NodaTime o la que el host elija con `Use` antes de la primera lectura (4f-2b). La primera lectura la fija y ya no cambia mientras el proceso corre; otra distinta después lanza una excepción. Con la embebida reutiliza la caché que NodaTime ya comparte. |
| Prohibición | `BannedSymbols.Production.txt` | `DateTimeZoneProviders.Tzdb`, `DateTimeZoneProviders.Bcl` y `TzdbDateTimeZoneSource.Default` quedan prohibidos en `src/` (RS0030, error). Solo `JornadaTzdb` los lee, con un `#pragma` acotado. Los 12 usos que había (Organization, Platform, Scheduling, TimeTracking y los jobs) leen `JornadaTzdb.Provider`. |
| Zonas de México | `SharedKernel/MexicoTimeZones.cs` | `All` sale de la tzdb en uso, y `Of(fuente)` da las de una tzdb nueva antes de cargarla. `All` se calcula en su primera lectura y no al tocar la clase: revisar una tzdb nueva con `Of` no fija la embebida antes de que el host elija. |
| Suite de TST-116 | `SharedKernel/TzdbValidation.cs` | `Check(fuente, primer año, años)` da las razones por las que una tzdb no pasa: las 12 zonas de la tabla de TST-078 (ni una de más ni una de menos en `zone1970.tab`), sin horario de verano salvo las fronterizas, y las fronterizas con el segundo domingo de marzo y el primero de noviembre a las 02:00 (Ley de los Husos Horarios, DOF 28-oct-2022). Vacía si pasa. |
| Aislamiento de `sched` en el contexto del día (MINOR de #132) | `DayContextTests` | La prueba de aislamiento crea en el tenant A una asignación para todo su tenant: llega a Bruno desde el 16-mar y no a la Ana del tenant B, que sigue presencial y sin horario. Antes, las filas de `sched` del tenant A solo apuntaban a ids del tenant A, así que la prueba pasaba aunque faltaran el RLS de `sched` o el filtro de su contexto. |
| Pruebas | `TzdbValidationTests`, `JornadaTzdbTests` | 9 pruebas unitarias: la tzdb en uso pasa; se rechazan una fronteriza sin horario de verano, una zona que lo recupera, otras fechas u otro desplazamiento, y una zona de más o de menos. La selección fija la primera y rechaza otra después. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una sola tzdb por proceso, fijada al iniciar**, en un estático de escritura única y no en un `IDateTimeZoneProvider` inyectado. 05 §12 dice que las instancias cargan el `.nzd` nuevo "al reiniciar", y los usos actuales están en reglas estáticas (validación de zonas, fechas de vigencia, zonas de referencia). Así ningún cálculo mezcla dos versiones de una regla a media ejecución. La prohibición del analizador impide leer la embebida por fuera.
- `SUPUESTO:` **La suite de TST-116 revisa desplazamientos, no jornadas.** TST-078 vive en las pruebas de Scheduling, que un job no puede correr. La suite revisa en producción lo que hace pasar a TST-078: las mismas 12 zonas, sus desplazamientos y las fechas de cambio de las fronterizas, año por año desde el actual y por 5 años. Lo demás de TST-078 (la duración como diferencia de instantes, la hora inexistente o ambigua) es código del producto, no datos de la tzdb.
- `SUPUESTO:` **Una zona nueva de México, o un cambio de la ley, hace que se rechace la tzdb** hasta que una persona actualice la tabla de la suite y las pruebas de TST-078. Es lo que pide TST-116 ("rechazo y alerta si falla"). Pasó en 2022 con `America/Ciudad_Juarez` y con el fin del horario de verano.
- **La tzdb del build sigue siendo la embebida en NodaTime**: se actualiza con la versión del paquete. 05 §12 pide empaquetarla "en cada build"; descargarla al compilar haría el build no reproducible, y la carga al iniciar (4f-2b) la sustituye en cuanto el job valida una nueva.

### Trazabilidad (parte 4f-2a)

| Requisito | Código | Prueba |
|---|---|---|
| TST-116 (la suite) | `TzdbValidation.Check` | `TzdbValidationTests` (la tzdb en uso pasa; fronteriza sin horario de verano, zona que lo recupera, otras fechas, otro desplazamiento, zona de más o de menos) |
| 05 §12: una tzdb que se carga al reiniciar | `JornadaTzdb`, `BannedSymbols.Production.txt` | `JornadaTzdbTests` (sin elección, la embebida; una elegida antes de leer es la de todas las zonas; otra después se rechaza) |
| RNF-010 (parcial) | — | La descarga semanal y la carga al iniciar llegan en la 4f-2b |

### Cambios a docs propuestos (parte 4f-2a)

- 05 §12: la tzdb del proceso se fija al iniciar y no cambia mientras corre; los proveedores estáticos de NodaTime quedan prohibidos en el código del producto.
- 11 TST-116: la suite que corre el job son las 12 zonas de TST-078, sus desplazamientos y las fechas de cambio de las fronterizas, por 5 años desde el actual.

## 11. Actualización de la tzdb y su carga al iniciar (parte 4f-2b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Job semanal | `Infrastructure/TimeZones/TzdbUpdateJob.cs`, `TzdbUpdateSchedule.cs` | Job recurrente `tzdb-update` del Worker: lunes a las 04:17 de `America/Mexico_City`, cola `maintenance` (05 §9.2). Lee `https://nodatime.org/tzdb/latest.txt` (hasta 1 KiB) y solo acepta un `.nzd` del mismo origen: `https://nodatime.org/tzdb/tzdb{versión}.nzd`, sin puerto, usuario, consulta ni fragmento. Si la versión no es posterior a la embebida o ya está guardada, no descarga. Si lo es, la descarga (hasta 1 MiB, sin seguir redirecciones ni descomprimir), la valida y la publica. |
| Validación | `Infrastructure/TimeZones/TzdbFiles.cs` | Un `.nzd` pasa si NodaTime lo lee y lo valida, si es la versión que dice el nombre y si pasa la suite de TST-116 (`TzdbValidation.Check`, 4f-2a) desde el año en curso (UTC). Si no pasa, da las razones. |
| Almacén | `Infrastructure/TimeZones/BlobTzdbStore.cs` | El contenedor `tzdb` con la identidad administrada del host, sin claves (05 §13.5). Cada versión es el blob `tzdb{versión}.nzd`. La más nueva va por el orden de IANA (`2026ab` después de `2026z`), y se ignoran los blobs con otros nombres. Se escribe una sola vez (`If-None-Match: *`): si dos instancias publican la misma versión, queda la primera. Un blob de más de 1 MiB no se lee. |
| Carga al iniciar | `Infrastructure/TimeZones/TzdbStartup.cs` | Api, Identity y Worker llaman a `LoadJornadaTzdbAsync` justo después de `Build()`, antes de servir. Si el contenedor tiene una versión posterior a la embebida y vuelve a pasar la suite, la eligen con `JornadaTzdb.Use` (4f-2a). Si el almacén no responde en 30 s o falla, siguen con la embebida y registran un aviso solo con el tipo de la excepción. Si la versión guardada no pasa, registran un error y siguen con la embebida. |
| Registro | `TzdbServiceCollectionExtensions.cs` | `AddJornadaTzdb` registra el almacén si hay `Tzdb:ContainerUri`. Sin esa clave no hay almacén ni job, y el proceso usa la embebida (desarrollo, pruebas y CI). Un valor que no sea `https://…/<contenedor>`, sin consulta ni usuario, detiene el arranque. `AddJornadaTzdbUpdates` (solo el Worker) agrega el job, con un `HttpClient` de 1 min, sin redirecciones y con el límite de tamaño. |
| Infraestructura | `infra/modules/appservice.bicep`, `infra/main.bicep` | `Tzdb__ContainerUri` = `{blobEndpoint}tzdb` en las tres apps. El contenedor y sus roles ya existían: el Worker escribe y la Api e Identity leen. |
| Señales | `TzdbUpdateJob`, `TzdbStartup` | La métrica `tzdb.update.checks`, con `status` = `up_to_date`, `published` o `rejected`, en el medidor de Jornada. Los logs: 4301 (al día), 4302 (publicada), 4303 (rechazada, con la versión, la embebida y las razones), 4311 (cargada), 4312 (almacén no disponible), 4313 (guardada rechazada), 4314 (se eligió tarde) y 4321 (el job no se registró). Ninguno lleva datos personales. |
| Zonas de la tzdb elegida (MINOR de #133) | `JornadaTzdbTests`, `tests/fixtures/tzdb/tzdb2022a.nzd` | La prueba elige la tzdb 2022a real de NodaTime, anterior a la ley de 2022, y comprueba que `Provider` da su versión, su horario de verano en la Ciudad de México (−5 el 1-jul-2027, contra −6 de la embebida) y no tiene `America/Ciudad_Juarez`. Antes elegía una copia de la embebida, así que pasaba aunque `Provider` armara la caché con la tzdb de respaldo. |
| Pruebas | `TzdbUpdateTests`, `TzdbBlobStoreTests` | 35 pruebas del job, la carga y el registro, con NodaTime simulado. Usan la tzdb embebida como archivo, y la 2022a real para comprobar que la suite real la rechaza al descargarla y al iniciar. 3 pruebas del almacén sobre Azurite 3.37.0. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La alerta de TST-116 es un log de error y una métrica.** Un `.nzd` rechazado deja el log 4303 (o el 4313 al iniciar) y suma `tzdb.update.checks` con `status=rejected`. La regla de Azure Monitor que avisa a guardia llega con el bloque de alertas: 05 §16 no la lista todavía (propuesta abajo).
- `SUPUESTO:` **Un rechazo no se reintenta; un error de red sí.** La misma versión volvería a fallar hasta que una persona actualice la suite, así que el job termina sin error y el lunes siguiente vuelve a revisar. Una respuesta distinta de 200 o un fallo de red lanzan una excepción, y Hangfire reintenta (05 §9.2).
- `SUPUESTO:` **Al iniciar se vuelve a validar.** El archivo guardado pudo pasar con una suite anterior o cambiar en el contenedor. Validarlo cuesta milisegundos y evita cargar una tzdb que hoy no pasaría.
- `SUPUESTO:` **Si el almacén falla, se arranca con la embebida.** La embebida ya pasó la suite en CI, y no poder leer Blob no debe tirar la Api. El aviso 4312 deja ver el caso.
- `SUPUESTO:` **Una versión validada entra al reiniciar (05 §12).** El plazo de RNF-010 (≤ 7 días tras la versión de IANA) suma tres tiempos: lo que tarda NodaTime en publicar el `.nzd`, hasta 7 días hasta el lunes siguiente y el próximo reinicio o despliegue. Con el job semanal de 05 §12, ese plazo no está garantizado (propuesta abajo).
- `SUPUESTO:` **El origen es fijo.** El contenido de `latest.txt` no es de confianza: solo se descarga un `.nzd` de `nodatime.org` por HTTPS, sin redirecciones, aunque luego se valide.
- `SUPUESTO:` **Los blobs se nombran por versión y no con un UUID** (05 §13.5). Son datos públicos de IANA, sin datos personales, y así la versión más nueva se encuentra listando el contenedor, sin índice.
- **El orden de arranque.** `LoadJornadaTzdbAsync` corre justo después de `Build()`, antes de mapear endpoints y de arrancar los servicios en segundo plano. Las zonas `static readonly` de `RegulatoryQueries`, `AssignedRolesReader` y `EffectiveHolidays` se inicializan en su primer uso, que llega después. Si algo fijara la tzdb antes, `Use` lanzaría la excepción de 4f-2a: la carga la registra como error (4314) y la instancia sigue con la tzdb que ya estaba en uso.
- **Hangfire dispara con la zona del sistema operativo.** `JornadaRecurringJobs` registra los jobs recurrentes con `TimeZoneInfo`, y los datos de zonas del contenedor no son la tzdb del proceso. Una diferencia entre las dos solo movería la hora de disparo de un job, no un cálculo de jornada. Viene de BLK-F0-005 y no cambia aquí.
- **El job no reinicia las instancias.** 05 §12 pide la carga "al reiniciar", y reiniciar desde un job necesitaría permisos sobre App Service que el Worker no tiene.

### Trazabilidad (parte 4f-2b)

| Requisito | Código | Prueba |
|---|---|---|
| TST-116 (el job y la carga) | `TzdbUpdateJob.CheckAsync`, `TzdbFiles.Check`, `TzdbStartup.ChooseAsync` | `TzdbUpdateTests`: una versión nueva que pasa se publica y la siguiente revisión queda al día; una que no pasa se rechaza con el log 4303, la métrica `rejected` y la suite desde el año en curso; la tzdb 2022a real no pasa la suite real, ni al descargarla ni al iniciar; un archivo que no es `.nzd`, de otra versión o demasiado grande se rechaza; al iniciar, una guardada que no pasa se rechaza con el 4313 |
| RNF-010 | `TzdbUpdateSchedule`, `LoadJornadaTzdbAsync` en los tres hosts | `TzdbUpdateTests`: el job recurrente con su id, cola, cron y zona; al iniciar se elige la versión guardada más nueva si es posterior a la embebida |
| 05 §12: Blob, `FromStream` al reiniciar | `BlobTzdbStore`, `TzdbStartup` | `TzdbBlobStoreTests` (la más nueva por el orden de IANA, escritura única, límite de tamaño); `TzdbUpdateTests` (sin almacén, la embebida; el almacén caído, la embebida y el aviso 4312 sin el mensaje del SDK) |
| Origen fijo de la descarga | `TzdbUpdateJob.TryParseNzdUri`, `SocketsHttpHandler` sin redirecciones | `TzdbUpdateTests`: cada URL que no es `https://nodatime.org/tzdb/tzdb{versión}.nzd` se rechaza y nunca se pide |
| 05 §12: las zonas salen de la tzdb elegida (MINOR de #133) | `JornadaTzdb.TzdbSelection.Provider` | `JornadaTzdbTests.The_zones_come_from_the_chosen_database_and_not_from_the_embedded_one` (la tzdb 2022a real) |
| 05 §13.5: solo Entra ID | `ManagedIdentityCredential` en `AddJornadaTzdb` | `TzdbUpdateTests`: registro con y sin `Tzdb:ContainerUri`; las URI inválidas detienen el arranque |

### Cambios a docs propuestos (parte 4f-2b)

- 05 §16: agregar la alerta "tzdb rechazada" (logs 4303 o 4313, o `tzdb.update.checks` con `status=rejected`) a la lista de alertas.
- 05 §12: el job lee `latest.txt` de NodaTime y solo descarga de ese origen; cada versión es un blob `tzdb{versión}.nzd` que se escribe una vez; cada instancia vuelve a validar lo que carga y, si Blob falla, arranca con la embebida.
- 05 §12 y RNF-010: para cumplir los 7 días hace falta un reinicio después de publicar. Propuesta: correr el job a diario, o que operación programe un reinicio semanal después del job.
- 05 §13.5: los blobs de `tzdb` se nombran por versión (datos públicos), como excepción a los nombres con UUID.

## 12. Plantillas de horario en la web (parte 4g-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Menú y rutas | `apps/web/src/app/menu.ts`, `App.tsx` | La entrada "Horarios" (`/configuracion/horarios`) se muestra con `Policy.View`. El alta (`/configuracion/horarios/nuevo`) pide `Policy.Manage`. La API exige los mismos permisos (07), así que la web solo evita mostrar lo que la API rechazaría. |
| Lista | `pages/schedules/SchedulesPage.tsx` | Las plantillas por nombre, con su clave, tipo, jornada (RN-045), horas por semana y fecha de inicio de su última versión. Las cifras las calcula la API con los parámetros vigentes; si la versión tiene advertencias aceptadas, se indica. Pide páginas de 200 (el máximo de 07) y ofrece "Ver más horarios" cuando hay otra. "Nuevo horario" aparece solo con `Policy.Manage`. |
| Alta | `pages/schedules/NewSchedulePage.tsx`, `definition.ts` | La cuadrícula de UX-095: una tabla de días con "trabaja", inicio y fin, etiquetados "Lunes, inicio" (09 UX-095, A11y). Lleva una comida igual para todos los días trabajados, con ventana, duración, "cuenta como tiempo trabajado" y "se registra su inicio y su fin" (RF-TUR-006). Empieza con una semana de oficina: lunes a viernes de 09:00 a 18:00, con comida de 14:00 a 15:00 que no computa. El tipo sale de la cuadrícula: con el mismo horario cada día trabajado es `Fixed`; si no, `WeeklyVariable`. Así nunca se envía un tipo que la API rechazaría (4b). |
| Errores de la API | `definition.ts` (`placeErrors`) | Cada error de 07 §1.3 va a su lugar, con el día del que habla. La clave, el nombre y la fecha van a su campo. Una pausa (`definition.days.Mon.breaks…`) va a la comida, y el resto de la definición a la cuadrícula ("Lunes: …"). Una clave repetida (409 `DuplicateWorkScheduleCode`) va al campo de la clave. Una respuesta que no se puede ubicar muestra el estado de error con el código de soporte y deja el formulario como estaba. |
| Advertencias de RN-047 | `NewSchedulePage.tsx` | Si la API responde `ScheduleWarningsNotAccepted`, la página muestra sus advertencias y el botón "Guardar con estas advertencias". Ese botón reenvía lo mismo con `acceptWarnings: true`, y la versión guarda quién las aceptó (4b-2). Las advertencias se ven solo mientras el formulario tiene lo que se envió: cualquier cambio las quita, y guardar de nuevo las vuelve a pedir a la API. |
| `Idempotency-Key` de la web | `apps/web/src/app/idempotency.ts`, `NewSchedulePage`, `NewRegulatoryVersionPage` | 07 §1.4 exige la clave en cada POST que crea; sin ella la API responde 428 `IdempotencyKeyRequired`. La web no la mandaba, así que el alta de versiones del catálogo (UX-121, BLK-F1-001) habría fallado contra la API real; las pruebas simulan `fetch` y no lo veían. Ahora cada alta lleva una clave por operación: el mismo cuerpo reenviado (tras una respuesta perdida o un error) conserva su clave, y la API repite su primera respuesta en lugar de crear dos veces. Otro cuerpo, como la aceptación de las advertencias, lleva otra clave, porque la misma clave con otro cuerpo es un 422. |
| Textos | `packages/i18n/src/es-MX.ts` | `nav.schedules` y `page.schedules.*`. Todo texto visible sale de i18n (regla `jornada/no-literal-ui-text`). |
| MINOR de #134 | `tests/Jornada.IntegrationTests/TzdbUpdateTests.cs` | La prueba del registro del Worker revisa ahora el handler primario del cliente de `TzdbUpdateJob`, tal como lo arma la fábrica: `AllowAutoRedirect = false` y `AutomaticDecompression = None`. Una prueba nueva hace que nodatime.org responda con un 302 a otro host: el job falla con `HttpRequestException`, no pide el destino y no guarda nada. Con `AllowAutoRedirect = true`, la primera falla. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Horarios tiene su propia entrada en el menú**, con `Policy.View`, hasta que la página de Configuración liste sus pantallas. 09 §3.5 pone "Horarios, turnos y festivos" dentro de Configuración, y la entrada de Configuración pide `Organization.Manage`. Quien solo tiene `Policy.View` (RH) no llegaría a la pantalla.
- `SUPUESTO:` **La mínima de 10 BLK-F1-004 ("crear horario fijo") es la cuadrícula con un tramo por día y una comida.** No incluye tramos partidos, pausas distintas por día, tolerancias, flexibles ni "sin horario": son de UX-095 completo (BLK-F2-003). El tipo semanal variable sí se ofrece porque está en el alcance del bloque y sale de la misma cuadrícula.
- `SUPUESTO:` **La clasificación y las horas se ven al guardar, no mientras se escribe.** 09 UX-095 pide "validaciones en vivo junto al formulario" ("Nocturna · máximo 7 h", horas contra el máximo del año). Hoy solo la API las calcula con los parámetros vigentes: la web no repite la regla (RN-045 está en `Scheduling.Contracts`, en .NET). Las advertencias llegan al guardar, y la lista muestra la jornada y las horas. Propuesta abajo.
- **Ninguna aceptación tácita (D14, RN-047).** Las advertencias son de lo que se envió: si el formulario cambia, desaparecen y la siguiente respuesta de la API decide. Así "Guardar con estas advertencias" nunca guarda algo que la persona no leyó.
- **La UI no es la barrera.** El botón y la ruta del alta se esconden sin `Policy.Manage`, pero quien decide es la API.
- `SUPUESTO:` **Un RH con alcance menor que la organización ve "Nuevo horario".** La API solo deja crear plantillas con alcance sobre toda la organización (4b), y la sesión de 07 §3 no dice el alcance de cada permiso. Si guarda, la API responde 403 y la página explica que solo ese alcance las crea y que puede consultarlas. Propuesta abajo.
- **Sin datos personales.** La pantalla solo muestra plantillas de la organización.

### Trazabilidad (parte 4g-1)

| Requisito | Código | Prueba |
|---|---|---|
| UX-095 mínima: plantillas (lista) | `SchedulesPage` | `Schedules.test.tsx`: cada plantilla con tipo, jornada, horas por semana (también como texto) y fecha de inicio, y "Con advertencias aceptadas"; el estado vacío; "Ver más horarios" pide la página siguiente con su cursor y conserva la primera; sin `Policy.Manage`, ni botón ni formulario |
| RF-TUR-001: crear una plantilla fija o semanal variable | `NewSchedulePage`, `definitionOf`, `kindOf` | `Schedules.test.tsx`: la semana de oficina se envía como `Fixed` con su comida en cada día, con `X-CSRF`, y aparece en la lista; un sábado distinto y sin comida se envía como `WeeklyVariable`; sin días trabajados no se envía nada |
| RF-TUR-002 y RN-047: advertencias aceptadas con autor | `NewSchedulePage` | `Schedules.test.tsx`: las advertencias de la API y su aceptación reenvían lo mismo con `acceptWarnings: true`; un cambio en el formulario las quita sin enviar nada |
| RF-TUR-006: comida que computa y marcaje obligatorio | `definitionOf` | `Schedules.test.tsx` (el cuerpo enviado) y las pruebas de `definitionOf` |
| 07 §1.3: errores por campo | `placeErrors` | `Schedules.test.tsx`: la clave repetida en su campo; los errores de un día en la cuadrícula o en la comida, con el día; el 403 de un alcance menor, con su explicación; un error sin lugar con el código de soporte |
| 07 §1.4: `Idempotency-Key` en los POST que crean | `useIdempotencyKey` | `Schedules.test.tsx` y `RegulatoryCatalog.test.tsx`: cada alta lleva una clave UUID; tras una respuesta perdida, el reenvío lleva la misma clave; otro cuerpo, otra clave. Si cada envío generara una clave nueva, la prueba de la respuesta perdida falla |
| 09 §3.5, menú por permiso | `menu.ts` | `Schedules.test.tsx`: "Horarios" con `Policy.View`; sin él, ni la entrada ni la página |
| 05 §12: origen fijo de la descarga (MINOR de #134) | `AddJornadaTzdbUpdates` | `TzdbUpdateTests`: el handler primario sin redirecciones ni descompresión; un 302 de nodatime.org es una falla y su destino nunca se pide |

No registra RF en `implemented-rf.txt`: RF-TUR-001, RF-TUR-002, RF-TUR-005 y RF-TUR-006 se cierran con la asignación en la web (4g-2), y UX-095 se completa en BLK-F2-003.

### Cambios a docs propuestos (parte 4g-1)

- 09 §3.5 o UX-095: mientras Configuración no tenga su índice, "Horarios" va como entrada propia del menú con `Policy.View`, la lectura de 07.
- 07 §6: el *mutator* `web` también manda `Idempotency-Key` en los POST que crean, una por operación (hoy solo lo dice del `native`).
- 07 §3: que la sesión diga qué permisos se tienen sobre toda la organización (por ejemplo, `permissionsOverTenant`), para no ofrecer acciones que la API rechaza por alcance, como crear plantillas o asignar horarios.
- 07 y UX-095: un `POST /work-schedules/preview` (sin guardar) que devuelva la clasificación, los minutos y las advertencias de una definición, para las validaciones en vivo de UX-095 completo.

## 13. Asignaciones de horario en la web (parte 4g-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Secciones y rutas | `pages/schedules/SchedulesTabs.tsx`, `App.tsx` | Horarios tiene dos secciones, "Plantillas" y "Asignaciones", en una navegación con nombre ("Secciones de horarios") que marca la actual con `aria-current="page"`. La lista de asignaciones (`/configuracion/horarios/asignaciones`) pide `Policy.View`; el alta (`…/asignaciones/nueva`) y el fin (`…/asignaciones/{id}/terminar`) piden `Policy.Manage`, lo mismo que la API (07). |
| Lista | `pages/schedules/AssignmentsPage.tsx` | Cada asignación con su nivel, el nombre de su destino, su plantilla (clave y nombre), su primer día y su último día, o "Sin fin". La API guarda el primer día que ya no cubre (`validTo`, semiabierto); la lista muestra el día anterior (`lastDayOf`). Pide páginas de 200 y ofrece "Ver más asignaciones". Con `Policy.Manage`, cada fila tiene "Terminar", con un nombre accesible que dice cuál ("Terminar la asignación de OFICINA · Horario OFICINA a Ventas"). |
| Nombres de los destinos | `pages/schedules/targets.ts` (`useTargetNames`) | Los nombres salen de las listas de Organización: razones sociales, centros y equipos con `Organization.View`, y trabajadores con `Organization.Manage` (07). Solo se leen las listas de los niveles que aparecen, página por página y solo mientras falta un nombre. De un trabajador se usa el resumen de la lista (nombre y número); nunca `GET /employees/{id}`, que trae CURP, RFC, NSS y contacto. Quien no puede leer una lista, o si una página de la lista falla, ve "Nombre no disponible". |
| Alta | `pages/schedules/NewAssignmentPage.tsx` | Se elige el nivel (toda la organización, razón social, centro, equipo o trabajador), el destino, la plantilla, el primer día y, si tiene, el último. Razones sociales, centros y equipos salen de sus listas activas (`status=Active`). Un trabajador se busca por el inicio de su nombre o de un apellido, o por su número completo, entre los activos, y se elige en una lista de opciones; el elegido sigue visible si se busca otro nombre. Solo se ofrecen las plantillas activas. El último día se envía como `validTo` = último día + 1. Cambiar el nivel limpia el destino. |
| Errores del alta | `NewAssignmentPage.tsx` | Los 400 van a su campo (`validTo` va al último día). Los rechazos con motivo conocido se explican con el código de soporte: 409 `ScheduleAssignmentOverlap` (termina la actual primero), 409 `ScheduleAssignmentsBusy`, 403 de un alcance menor y 404 de un destino o una plantilla que ya no existen. El formulario se conserva. |
| Fin | `pages/schedules/EndAssignmentPage.tsx` | Muestra la asignación (plantilla, destino, primer día y, si tiene, su último día) y pide el último día con este horario. Se envía `validTo` = último día + 1. Un día antes del primero no se envía. El 409 `EffectiveDateConflict` (el fin solo se adelanta, 06 §5.1) va al campo con su explicación. También explica el 403 de un alcance menor y el 404. |
| "Asignar este horario" | `SchedulesPage.tsx`, `NewSchedulePage.tsx` | Al guardar una plantilla, el aviso de la lista ofrece "Asignar este horario", que abre el alta con esa plantilla elegida (`?plantilla=`). La plantilla se elige cuando su opción ya existe, y solo si está activa. |
| `Idempotency-Key` | `NewAssignmentPage.tsx`, `EndAssignmentPage.tsx` | El alta y el fin llevan su clave, una por operación (07 §1.4; `useIdempotencyKey` de 4g-1): tras una respuesta perdida, el reenvío lleva la misma. |
| Páginas compartidas | `pages/schedules/paging.ts` | `PAGE_SIZE` (200, el máximo de 07), `pageParams` y `usePages`, que lee las páginas de una lista una tras otra hasta tener lo que hace falta (los nombres, las opciones de un campo). Se detiene en la primera página que falla y no la vuelve a pedir sola (MAJOR de #136): si no, un error permanente en la página 2 (un 403, un 500, sin red) se pediría sin fin. Una plantilla o un nombre de una lista que falló se muestran como no disponibles, y el alta ofrece "Reintentar". |
| MINOR de #135 | `NewSchedulePage.tsx` | "inicio" y "fin" de un día con error llevan `aria-describedby` hacia los mensajes de la cuadrícula. Los mensajes de la API sobre la comida tienen su `id`, y la casilla "Incluye comida", a la que enlaza el resumen, los referencia. |
| Textos | `packages/i18n/src/es-MX.ts` | `page.schedules.tabs`, `page.schedules.assignCreated` y `page.schedules.assignments.*`. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El horario efectivo de una persona en una fecha no está en la web.** El plan de 4g-2 lo incluía, pero 07 no tiene un endpoint que lo dé: el servicio de 4d-2 es interno (`EffectiveSchedules`, sin endpoint) y `GetDayContextAsync` es para otros módulos. La mínima de 10 BLK-F1-004 ("crear horario fijo, asignar") queda completa sin él. Propuesta abajo.
- `SUPUESTO:` **El fin es una página, no un diálogo.** Pide una fecha y explica sus reglas, y una página con su ruta se enlaza desde la fila de la lista.
- **Con `PolicyGroup` desde BLK-F1-005 (parte 5f).** La web ofrece el nivel con los grupos activos (`GET /policy-groups`, `Policy.View`) y la lista nombra el grupo ("Grupo de políticas").
- `SUPUESTO:` **"Terminar" se ofrece en cada fila con `Policy.Manage`**, también en las que ya terminaron, porque la API deja adelantar un fin. Quien decide si la fecha vale es la API; la página explica su respuesta.
- **Un RH con alcance menor ve "Nueva asignación" y "Terminar".** Igual que con las plantillas (4g-1): la API solo deja asignar o terminar con alcance sobre toda la organización, y la sesión no dice el alcance. Si lo intenta, la página explica el 403.
- **La UI no es la barrera.** Los botones y las rutas se esconden sin `Policy.Manage`, pero quien decide es la API.
- **Sin datos personales de más.** Para nombrar a un trabajador se usa su nombre y su número de la lista de resúmenes, que ya pide `Organization.Manage`. El nombre que se muestra en el aviso de una asignación viaja en el estado del historial del navegador, nunca en la URL, en logs ni en telemetría.

### Trazabilidad (parte 4g-2)

| Requisito | Código | Prueba |
|---|---|---|
| UX-095 mínima: asignar (lista) | `AssignmentsPage`, `useTargetNames` | `Assignments.test.tsx`: cada asignación con nivel, nombre, plantilla, primer día y último día (o "Sin fin"); solo se leen las listas de los niveles que aparecen, la página siguiente solo mientras falta el nombre, y nunca el registro de un trabajador; sin `Organization.Manage`, "Nombre no disponible" sin pedir la lista; el estado vacío; "Ver más asignaciones" con su cursor; sin `Policy.Manage`, ni alta ni "Terminar" |
| RF-TUR-010: asignar con vigencia (sin el lote de CA1 ni el periodo cerrado de CA2) | `NewAssignmentPage` | `Assignments.test.tsx`: a toda la organización (`targetId: null`, sin fin, `X-CSRF` y clave UUID); a un equipo activo hasta un último día (`validTo` = día siguiente; no se ofrece el equipo inactivo); a un trabajador activo buscado por nombre, con el elegido visible al buscar otro; sin destino, plantilla o primer día, o con el último día antes del primero, no se envía nada; las plantillas inactivas no se ofrecen |
| RF-TUR-010: terminar una asignación | `EndAssignmentPage`, `lastDayOf` | `Assignments.test.tsx`: desde la lista, el último día se envía como `validTo` del día siguiente, con su clave, y la lista lo muestra; el 409 `EffectiveDateConflict` en su campo; un día antes del primero no se envía; el 403 y el 404 se explican; `lastDayOf` con fin de mes, año bisiesto y fin de año |
| 07 §1.3 y §1.4 | `NewAssignmentPage`, `EndAssignmentPage` | `Assignments.test.tsx`: 409 de traslape y de concurrencia, 403 y 404 con su explicación y el código de soporte; los 400 en su campo (`validTo` en el último día); tras una respuesta perdida, la misma clave |
| "Asignar este horario" | `SchedulesPage`, `NewAssignmentPage` | `Assignments.test.tsx`: el aviso de la plantilla nueva lleva al alta con esa plantilla elegida |
| Una página que falla (MAJOR de #136) | `usePages` | `Assignments.test.tsx`: un 403 en la página 2 de los equipos deja "Nombre no disponible" y esa página se pide una sola vez; un 403 en la página 2 de las plantillas muestra el error, se pide una sola vez, conserva las opciones leídas y "Reintentar" trae las demás. Sin la condición `isError`, las dos pruebas fallan |
| 09 §2.5, A11y (MINOR de #135) | `NewSchedulePage` | `Schedules.test.tsx`: "Lunes, inicio" y "Lunes, fin" se describen con el error del día, y "Martes, inicio" no; "Incluye comida" se describe con el error de la API sobre la comida. Sin el `aria-describedby`, las dos pruebas fallan |

Registra RF-TUR-002 y RF-TUR-006 en `tools/gates/implemented-rf.txt`: sus dos CA tienen prueba nombrada (4a y 4b-2), y la web ya captura la distribución y la comida, muestra las advertencias y deja aceptarlas con autor. No registra:

- **RF-TUR-001**: su CA1 termina en "el trabajador lo ve en la app", que llega con la pantalla de horario de la app.
- **RF-TUR-005**: sus ejemplos (18:00 a 01:00 nocturna con máximo de 7 h; 15:00 a 22:30 mixta con 7.5 h) están probados en `ScheduleFiguresTests` y `ScheduleWarningsTests`, pero no con el nombre `RF_TUR_005_CA<n>_…` que pide el gate. Se registra cuando un PR de backend las nombre así.
- **RF-TUR-010**: el lote de CA1 y el periodo cerrado de CA2 están fuera del bloque.

### Cambios a docs propuestos (parte 4g-2)

- 07 y UX-095: un `GET /employees/{employeeId}/effective-schedule?from=&to=` (HR, ADM y el propio trabajador) que devuelva el horario efectivo de cada día con su origen (la asignación y su nivel), el tipo de día y los festivos, para "el horario efectivo de una persona" en la web y en la app.
- 07: que `GET /schedule-assignments` devuelva el nombre del destino y la clave de la plantilla en cada fila (o una vista `ScheduleAssignmentSummary`), para que la lista no dependa de leer las listas de Organización ni de tener `Organization.Manage`.

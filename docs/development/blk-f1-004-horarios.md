# BLK-F1-004 — Horarios, modalidad y zona del día (Scheduling)

> **Estado (4-dic-2026):** en curso. La parte 4a (este PR) está lista.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-003. Los bloques de F1 se integran en serie, en el orden de 10 §3.
>
> El bloque (10 BLK-F1-004) se entrega en partes, cada una en su PR:
>
> 1. **4a** (este PR; §1): el núcleo puro, sin tablas ni endpoints.
>    - La clasificación del art. 60 (RN-045) y la conversión de una hora programada a UTC (RN-003), en `Scheduling.Contracts`, para compartirlas con el cálculo.
>    - La definición de un horario (`DefinitionJson`), su día en una fecha y una zona (las salidas de RN-040 y `S_d`, con las pausas de RN-026) y los tipos de día sin festivos (RN-041).
>    - TST-002 y la parte de conversión de TST-078.
> 2. **4b**: plantillas y versiones. `sched.WorkSchedule` y `sched.WorkScheduleVersion` con su migración (orden 50) y su auditoría, `/work-schedules` (RF-TUR-001, RF-TUR-002, RF-TUR-005, RF-TUR-006) y las advertencias de RN-047 del art. 61, 59, 63 y 69.
> 3. **4c**: festivos. `sched.HolidayCalendar` y sus entradas, `/holiday-calendars` y `/holidays` (RF-TUR-009, RN-048).
> 4. **4d**: asignaciones y horario efectivo. `sched.ScheduleAssignment`, `/schedule-assignments` y el evento `ScheduleAssignmentChangedV1`. Incluye RN-040 con la asignación más específica, RN-041 con festivos y RN-044 (sin horario), y la consulta por fecha que hace falta en `Organization.Contracts` (adscripción, razón social y equipos de un día).
> 5. **4e**: modalidad. `sched.WorkModeAssignment`, `sched.HybridPattern` y `sched.TeleworkLocation` (con el *pin* cifrado), `/employees/{employeeId}/work-modes`, `/hybrid-patterns` y `/me/telework-location` (RF-MOD-001, RF-MOD-002, RF-MOD-006 y RN-140 sin viajes ni excepciones).
> 6. **4f**: `ISchedulingQueries.GetDayContext(employeeId, date)` (horario efectivo, modalidad y zona de referencia de RN-002 sin viajes) y `TzdbUpdateJob` semanal con la validación de TST-116 (05 §12).
> 7. **4g**: UX-095 mínima en la web (crear un horario fijo y asignarlo).
>
> Fuera del bloque (10 BLK-F1-004): rotativos, flexibles, tolerancias y RN-047 completa (BLK-F2-003); viajes y excepciones de modalidad (BLK-F2-006).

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
| Pruebas | `tests/Jornada.Modules.Scheduling.Tests` (proyecto nuevo, en `Jornada.slnx`) | 86 pruebas unitarias. Las de propiedad usan generadores con semilla fija, sin paquete nuevo. Las de TST-078 usan la tzdb que trae NodaTime. |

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

- `PREGUNTA ABIERTA:` **¿Se puede designar como descanso semanal otro día libre (art. 69, por convenio) distinto al de la regla por defecto?** Ejemplo: un 5×2 con miércoles y domingo libres donde el descanso pactado es el miércoles. Si sí, propongo un campo opcional `restDays` en `DefinitionJson` (cambio a 06). Bloquea 4b.
- `PREGUNTA ABIERTA:` **¿`ScheduledWorkdayType` es de la versión o de cada día?** 06 lo guarda por versión, pero un horario semanal variable puede tener días diurnos y nocturnos. Propuesta: guardar la clasificación más restrictiva de la semana (la de menor máximo diario: nocturna, luego mixta, luego diurna) y calcular la de cada día al resolverlo. Bloquea 4b.
- `PREGUNTA ABIERTA:` **¿Qué distingue a `Fixed` de `WeeklyVariable`?** La definición es la misma (tramos por día de la semana). Propuesta: `Fixed` exige el mismo horario en todos los días trabajados; `WeeklyVariable` permite días distintos. Bloquea 4b.
- `PREGUNTA ABIERTA:` **¿Qué modalidad tiene un trabajador sin `WorkModeAssignment`?** RF-MOD-001 pide modalidad "sin huecos". Propuesta: `OnSite` implícito hasta la primera asignación. Bloquea 4e.
- `PREGUNTA ABIERTA:` **Domicilio de teletrabajo:** ¿RH puede consultarlo o capturarlo (07 solo tiene `/me/telework-location`)? ¿El auditor lo ve? ¿De dónde sale su zona horaria si D45 prohíbe geocodificar: la elige el trabajador entre las de México o se toma la del centro? Bloquea 4e.
- `PREGUNTA ABIERTA:` **Un trabajador en varios equipos con asignación de horario:** ¿cuál gana en RN-040? Propuesta: la asignación de equipo con `ValidFrom` más reciente y, en empate, el menor `Id`. Bloquea 4d.

### Trazabilidad (parte 4a)

| Requisito | Código | Prueba |
|---|---|---|
| RN-045 / RF-TUR-005 (clasificación del art. 60) | `WorkdayClassifier`, `NightWindow` | `WorkdayClassifierTests` (TST-002): CP-02 en las 12 zonas, los ejemplos de RN-045 y de RF-TUR-005, los bordes de la ventana y del umbral, la hora repetida y la saltada, intervalos reales con segundos y la propiedad contra el conteo minuto por minuto |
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

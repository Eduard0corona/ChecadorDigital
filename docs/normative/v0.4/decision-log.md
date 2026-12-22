# Decision log

Las decisiones y su texto completo viven en `README.md` §1.3 (D1–D63); el alcance aprobado por el dueño, en `registro-de-aprobaciones.md`; las decisiones técnicas, en `docs/adr/`. Este archivo es el índice de estado y el lugar donde se anotan las decisiones nuevas antes de incorporarlas al README.

## Estado al 2026-12-12

| Tipo | Decisiones | Estado |
|---|---|---|
| Confirmadas por el dueño (aprobadas en sesión; firma pendiente, D49) | D1–D6, D8, D10–D14, D22–D24, D42–D44, D47, D48, D51–D63 (D54–D63: resolución del 10-dic-2026, entregada el 11-dic-2026; ratificación técnica al fusionar su PR, con fecha efectiva aparte) | Vinculantes; se reabren solo con ADR nuevo |
| Del coordinador | D7, D9, D15–D21, D25–D41, D45, D46, D49, D50 | Provisionales; se siguen, pero pueden reabrirse |
| ADR *Aceptado* | ADR-003, ADR-007, ADR-013, ADR-018, ADR-019 | Implementan decisiones del dueño |
| ADR *Propuesto* | El resto (principio aprobado o no, mecanismo propuesto) | Se siguen; pueden reabrirse sin ADR nuevo |
| ADR *Reemplazado* | ADR-010 (por ADR-019) | Historial |

## Resoluciones anotadas

### 2026-12-19 — BLK-F1-028, resumen semanal (resolución del dueño en el PR #491; sin `D##` nueva)

- **Contexto:** la nota de BLK-F1-028 (`docs/development/blk-f1-028-resumen-semanal.md`, versión del PR #491) listaba las preguntas abiertas `PA-028-1` … `PA-028-16` y propuestas de cambios a 03, 05, 06 y 07.
- **Quién decide y cuándo:** el dueño, en el comentario `7861321826` del PR #491 (19-dic-2026 05:08 UTC; 18-dic-2026 23:08 en la Ciudad de México). Pidió separar la alineación normativa del PR de código.
- **Opciones elegidas:** `PA-028-13` y `PA-028-16` (clases `ContentImmutable` y `AppendOnly`, una respuesta definitiva por versión); `PA-028-8` y `PA-028-14` (una cabeza por trabajador, `ChainHeadsJson` objeto o `{}`); `PA-028-15` (`NoChangeNeeded` por `att.AttendanceEvent` y `att.AttendanceNote`); `PA-028-1` (`summary_delay_hours` = 6 h por defecto, 24 h de D37 como máximo); `PA-028-4` (un caso por versión objetada, con vínculos); `PA-028-10`, opción (a) (ADR-IMP-014). El detalle está en `registro-de-aprobaciones.md`; los textos, en 03 RN-169 y RN-188, 05, 06, 07, 10 BLK-F1-028 y 11.
- **Siguen abiertas:** `PA-028-2`, `-3`, `-5`, `-6`, `-7`, `-9`, `-11` y `-12`.
- **Pendientes de la resolución:** un PR de código alinea el valor por defecto de `summary_delay_hours` en el catálogo de políticas y coordina los valores ya sembrados por tenant (06 §9.3) antes de cambiar el comportamiento; la parte 28b corrige la prueba de esquema que aceptaba un arreglo JSON en `ChainHeadsJson`; un PR de documentación especifica la forma del vínculo entre casos de versiones de la misma semana antes de implementarlo; la parte 28f propone el mecanismo que impide ligar una corrección a un caso ya `Resolved` dentro de 05 §3.5.

### 2026-12-22 — BLK-F1-028, §4 del PR #496 (resolución del dueño en el PR #496; sin `D##` nueva)

- **Contexto:** el PR de documentación #496, que alinea BLK-F1-028 con la resolución del 19-dic-2026, dejó cuatro preguntas abiertas en su §4: los valores ya sembrados de `summary_delay_hours`, la forma del vínculo entre casos de una semana (`PA-028-4`), las fechas que valida Attendance y la concurrencia entre la creación y el cierre (`PA-028-10`).
- **Quién decide y cuándo:** el dueño, en el comentario «Resolución de §4 para BLK-F1-028 — 22-dic-2026» del PR #496.
- **Opciones elegidas:** 6 h para nuevas altas con migración de los 24 h solo si son la semilla sin modificar, conservando elecciones explícitas y procedencia incierta, con listado de excepciones y versionado por vigencia (RN-169); un caso por versión con vínculos explícitos y un único caso originador por corrección (06 ENT-TimesheetObjectionCaseLink); la jornada efectiva según RN-005 dentro de los días objetados, con `422 ObjectionDateMismatch` (07); serialización por tenant y caso con una operación pendiente idempotente que se reconcilia por su id, sin transacción abierta durante la llamada (ADR-IMP-014, 06 ENT-TimesheetObjectionCaseOperation). El detalle está en `registro-de-aprobaciones.md`.
- **Quedan atendidos** los pendientes de la entrada del 2026-12-19 sobre la forma del vínculo entre casos y el mecanismo que impide ligar una corrección a un caso ya `Resolved`.
- **Pendientes de código:** el PR de código del catálogo de políticas (6 h, migración, listado de excepciones y vigencia); la parte 28f-1b, que corrige la descripción OpenAPI de `POST /corrections` (dice BLK-F2-005 en lugar de BLK-F1-028); la parte 28f-2, con el puerto, las tablas `att.TimesheetObjectionCaseOperation` y `att.TimesheetObjectionCaseLink`, la columna `ObjectionOperationId` de `time.PunchCorrection`, el código `ObjectionDateMismatch` y las pruebas de TST-070.

### 2026-12-22 — BLK-F1-028, preguntas nuevas de §4 del PR #496 (segunda resolución del dueño en el PR #496; sin `D##` nueva)

- **Contexto:** la resolución anterior del mismo día dejó dos preguntas nuevas en §4 del PR #496: cómo se crea un vínculo `Reference` entre el caso de una versión nueva y una corrección común (`PA-028-4`), y si un tenant sin fila de `summary_delay_hours` en `org.PolicyValue` cuenta como semilla sin modificar.
- **Quién decide y cuándo:** el dueño, en el comentario «Resolución de las dos preguntas de §4 · BLK-F1-028» del PR #496.
- **Opciones elegidas:** Attendance crea el `Reference` al abrir el caso de una versión nueva, tras comprobar versión, tenant, trabajador, corrección de origen y jornada efectiva (RN-005) en los días objetados, con procedencia, deduplicación por tenant, caso y corrección, sin reaplicar la corrección, con revisión explícita de RH ante ambigüedad y sin ruta manual para el flujo normal (ADR-IMP-014 punto 7, 06 ENT-TimesheetObjectionCaseLink); sin fila vigente ni excepción aplicable se hereda el catálogo (6 h desde la vigencia del cambio, sin fila histórica fabricada), y de las filas existentes solo se migra la semilla de 24 h demostrablemente intacta, conservando decisiones explícitas, valores de origen incierto (reportados), vigencias, históricos y el máximo de D37 (03 RN-169, 06 §9.3). El detalle está en `registro-de-aprobaciones.md`.
- **Pendientes de código:** la parte 28f-2, con `LinkObjectionCaseReferencesJob`, el vínculo `ReferenceReview`, la transición `ReferenceScanCompleted` y sus pruebas de TST-070; el PR de código del catálogo de políticas, con la vigencia del valor por defecto, la migración de la semilla intacta, el listado de excepciones y las pruebas de TST-084.

## Pendientes

- **Dictamen legal** (README §4.1, preguntas 1–10): horas extra contra jornada pactada, prueba plena con aceptación electrónica, triples, prima dominical en turnos que cruzan medianoche, incapacidad durante vacaciones, traslado de viajeros, art. 784 fr. VIII, clasificación de destinos de custodia (D47), excepción de correo (D42) y convenio de registro.
- **Firma** de `registro-de-aprobaciones.md`.
- **Resolución del 10-dic-2026, pendientes del dueño:** dictamen sobre RN-026, RN-027 y RN-071 (H-001, README §4.1 pregunta 11), que sigue pendiente y es condición de liberación del cálculo laboral afectado con datos reales (gate F1 → Piloto, 10 §5.3), no del desarrollo ni de las pruebas sintéticas; reabrir o no D52 para un SAST determinista y confirmar que el repositorio público es intencional (H-009, README §4.2 pregunta 12); resolver el PR #48, dependencia de la ejecución definitiva de los procedimientos de retención (D56); ratificar ADR-004 y ADR-011 (H-008); anotar en `registro-de-aprobaciones.md` la fecha efectiva de ratificación de D54–D63 (la de la fusión de su PR; la fusión no sustituye la firma, el dictamen, la aceptación contractual ni la autorización de gastos); dominio oficial, responsable y suplente de privacidad, cuentas de ACS, Twilio, Google Play, Google Cloud, Apple y EAS, staging de Azure y licencias (QuestPDF, Play Integrity, driver nativo).
- **Alineación normativa de D54–D63** en PR de documentación aparte: 02/10/12 (cierre parcial de reportes, API-Timesheets, `ExecutiveViewer`, desacoplamiento web/móvil y orden del plan), 07 y ADR (importación por la API, `POST /exports/reports`, `MissingPunchEscalatedV1`), y 03 (RN-026, RN-027 y RN-071, H-001). **Prioridad en este backlog:** BLK-F2-011 (horas extra) se adelanta con P0 (H-002); el catálogo legal versionado de 01 §5.1 no acredita por sí solo el motor de horas extra. **Gate de alineación** (10 §5.1): ningún PR de código implementa un cambio incompatible con la especificación vigente hasta que se fusione el PR normativo correspondiente; lo incompleto se admite sin acreditarlo.
- **Coordinación de PR normativos:** #332 (H-006) y #333 (D54–D63) se coordinan: al fusionar uno, la rama del otro se actualiza con `main`, se regeneran `MANIFEST.json` y `CHECKSUMS_SHA256.txt` y se repiten las validaciones (`VALIDATION_OK`). #332 se fusionó primero (`712226b`, corrige 08 §4.5 por H-006): la rama de #333 se actualizó con `main` después de esa fusión, con el manifiesto y los checksums regenerados y las validaciones repetidas. Los PR de documentación normativa los fusiona solo el dueño. El PR #48 sigue siendo dependencia de la ejecución definitiva de los procedimientos de retención (D56).
- **Preguntas de producto** (README §4.2): empresas piloto, plan gratuito y precios, tenants suspendidos, kioscos revocados, horas semanales y presupuesto. El proveedor de SMS quedó resuelto en parte (D58: Twilio condicionado y canal deshabilitado hasta aprovisionarlo) y la retención de coordenadas resuelta (D56).
- **Punto de control STPS** (D44, 10 §2.8): al publicarse las disposiciones generales.

## Cómo registrar una decisión nueva

1. Anotarla aquí con fecha, contexto, opción elegida y quién decide.
2. Si la confirma el dueño, agregar la fila en `registro-de-aprobaciones.md`.
3. Incorporarla al README como `D##` (o como ADR) en un PR de documentación y regenerar el manifiesto (`tools/validate_contracts.py --update-manifest`).

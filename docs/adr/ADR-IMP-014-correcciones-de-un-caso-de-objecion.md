# ADR-IMP-014 · Las correcciones que resuelven un caso de objeción del resumen semanal

## Contexto

- RN-169 y D29: una objeción al resumen semanal abre **un** `TimesheetObjectionCase` para RH, y RH lo resuelve con correcciones de origen RH (`PendingEmployee`, ligadas con `ObjectionCaseId`) que el trabajador acepta o rechaza (D14).
- Hasta ahora, 07 decía que esas correcciones se creaban con `POST /corrections` y `objectionCaseId`. Ese endpoint es de TimeTracking, y el caso vive en Attendance (`att.TimesheetObjectionCase`).
- 05 §3.4: Attendance consume los contratos de TimeTracking (`TT → ATT`), no al revés. TimeTracking no puede leer el caso, así que no puede comprobar que exista, que sea del trabajador, que esté `InProgress` ni que quien llama sea RH con alcance sobre él.
- El código actual de `POST /corrections` (BLK-F1-019) rechaza `objectionCaseId` como cualquier miembro que no conoce (`400`), y `time.PunchCorrection` ya tiene `ObjectionCaseId` con `CK_PunchCorrection_Objection` (origen `Objection` si y solo si lleva caso).
- Es la `PREGUNTA ABIERTA` `PA-028-10` de BLK-F1-028 (`docs/development/blk-f1-028-resumen-semanal.md`), con tres opciones: (a) un puerto en `TimeTracking.Contracts` que llama el endpoint de casos de Attendance; (b) TimeTracking acepta el id sin comprobarlo y Attendance lo verifica al cerrar el caso; (c) cambiar 05 §3.4.
- El dueño eligió la opción (a) el 19-dic-2026 (comentario en el PR #491) y pidió formalizarla en un ADR y en 07 antes de la parte 28f.

## Decisión

1. **Las correcciones de un caso se crean desde el caso**, con `POST /timesheet-objection-cases/{caseId}/corrections` (07 API-Timesheets), que es de Attendance. Roles: RH y administración, con `Idempotency-Key`.
2. **Attendance valida antes de llamar a TimeTracking:**
   - el tenant (el caso existe en el tenant de la sesión; RLS y filtros de EF);
   - el trabajador (es el del caso; el cuerpo no lleva `employeeId` ni `objectionCaseId`);
   - la autorización de RH (permiso y alcance sobre el trabajador; quien llama no es el trabajador, `ConflictOfInterest`);
   - el estado (`InProgress`);
   - las fechas (la jornada que se corrige corresponde a las del caso);
   - la concurrencia: la creación y el cierre del caso (`/resolve`) no se intercalan, así que una corrección nunca queda ligada a un caso ya `Resolved` (el mecanismo, en Consecuencias).
3. **Attendance llama a un puerto de `TimeTracking.Contracts`** para proponer la corrección con origen `Objection` y el id del caso. El puerto conserva todas las reglas de la corrección (RN-160…RN-166: secuencia, una abierta por marcaje, plazos, conflicto de interés) y su idempotencia, las mismas que aplica `POST /corrections`. TimeTracking no lee Attendance: confía en el caso que le da el puerto, porque solo Attendance lo llama.
4. **`POST /corrections` no acepta `objectionCaseId`.** Si el cuerpo lo trae, con cualquier valor, responde `400 ValidationFailed`. Ninguna corrección se liga a un caso sin pasar por la validación del punto 2.
5. **Se formaliza antes de la parte 28f** (10 BLK-F1-028). La parte 28f:
   - revisa a los consumidores de `POST /corrections` (web, app y cliente generado de `@jornada/api-client`) para que ninguno envíe `objectionCaseId`;
   - prueba las carreras entre el cierre del caso y la creación de una corrección, un caso de otro tenant o fuera del alcance de RH, y los reintentos con la misma `Idempotency-Key` (TST-070).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| (b) `POST /corrections` acepta `objectionCaseId` sin comprobarlo y Attendance lo verifica al cerrar el caso | Deja crear correcciones ligadas a un caso inexistente, ajeno o ya cerrado, que el trabajador vería y podría aceptar antes de cualquier verificación. Un vínculo equivocado en una tabla de contenido inmutable no se corrige después |
| (c) Cambiar 05 §3.4 para que TimeTracking consuma contratos de Attendance | Crea un ciclo `TT ↔ ATT` en un grafo que 05 §3.4 exige acíclico y que `Jornada.ArchitectureTests` verifica |
| Que TimeTracking consulte el caso con un evento o una proyección propia | Agrega una copia eventual del estado del caso: la carrera entre el cierre y la creación quedaría abierta mientras la copia no se actualiza |

## Consecuencias

- **Positivas:**
  - la dirección de dependencias de 05 §3.4 no cambia: Attendance consume `TimeTracking.Contracts`, como ya permite la tabla;
  - las reglas y la idempotencia de la corrección siguen en un solo lugar (TimeTracking), y la validación del caso en otro (Attendance);
  - ninguna ruta general puede ligar una corrección a un caso sin validarlo.
- **Negativas:**
  - hay dos rutas que crean correcciones con las mismas reglas: la general y la del caso. El puerto debe ser el mismo código que usa `POST /corrections`, no una copia;
  - TimeTracking confía en el caso que recibe por el puerto. Solo Attendance lo llama, y el `CHECK` de `time.PunchCorrection` sigue exigiendo el origen `Objection` con caso;
  - la serialización entre la creación y el cierre del caso cruza dos módulos (`att` y `time`). 05 §3.5 solo admite una transacción compartida con el ledger y el outbox, así que el mecanismo que garantiza que ninguna corrección quede ligada a un caso ya `Resolved` no está decidido aquí: lo propone la parte 28f dentro de esa regla, o con una excepción explícita en un ADR o una `D##`, y lo prueba con la carrera (`PREGUNTA ABIERTA` del PR de documentación de BLK-F1-028).

## Estado

Propuesto, 19-dic-2026 (BLK-F1-028, `PA-028-10`). El dueño eligió la opción (a) el 19-dic-2026, en el comentario de resolución del PR #491. Se formaliza en el PR de documentación que alinea BLK-F1-028 (03 RN-169, 05 §3.4, 06 ENT-TimesheetObjectionCase y ENT-PunchCorrection, 07 API-Corrections y API-Timesheets, 10 BLK-F1-028, 11 TST-070).

## Trazabilidad

BLK-F1-028 (parte 28f); BLK-F1-019 (`POST /corrections`); RN-160…RN-166, RN-169, RN-188; D14, D29; 05 §3.4; 06 ENT-PunchCorrection, ENT-TimesheetObjectionCase; 07 API-Corrections, API-Timesheets; TST-070; ADR-001 (monolito modular).

# ADR-IMP-014 · Las correcciones que resuelven un caso de objeción del resumen semanal

## Contexto

- RN-169 y D29: una objeción al resumen semanal abre **un** `TimesheetObjectionCase` para RH, y RH lo resuelve con correcciones de origen RH (`PendingEmployee`, ligadas con `ObjectionCaseId`) que el trabajador acepta o rechaza (D14).
- Hasta ahora, 07 decía que esas correcciones se creaban con `POST /corrections` y `objectionCaseId`. Ese endpoint es de TimeTracking, y el caso vive en Attendance (`att.TimesheetObjectionCase`).
- 05 §3.4: Attendance consume los contratos de TimeTracking (`TT → ATT`), no al revés. TimeTracking no puede leer el caso, así que no puede comprobar que exista, que sea del trabajador, que esté `InProgress` ni que quien llama sea RH con alcance sobre él.
- El código actual de `POST /corrections` (BLK-F1-019) rechaza `objectionCaseId` como cualquier miembro que no conoce (`400`), y `time.PunchCorrection` ya tiene `ObjectionCaseId` con `CK_PunchCorrection_Objection` (origen `Objection` si y solo si lleva caso).
- Es la `PREGUNTA ABIERTA` `PA-028-10` de BLK-F1-028 (`docs/development/blk-f1-028-resumen-semanal.md`), con tres opciones: (a) un puerto en `TimeTracking.Contracts` que llama el endpoint de casos de Attendance; (b) TimeTracking acepta el id sin comprobarlo y Attendance lo verifica al cerrar el caso; (c) cambiar 05 §3.4.
- El dueño eligió la opción (a) el 19-dic-2026 (comentario en el PR #491) y pidió formalizarla en un ADR y en 07 antes de la parte 28f.
- El 22-dic-2026, en el PR de documentación #496, el dueño resolvió además las fechas que se validan, el vínculo de una corrección con varios casos y la concurrencia entre la creación y el cierre. Conserva 05 §3.5 (ninguna transacción compartida entre módulos, salvo la del ledger y el outbox) y la dirección Attendance → `TimeTracking.Contracts` de este ADR. Este ADR fija la recuperación y los estados que pidió.
- El mismo 22-dic-2026, en una segunda resolución sobre el PR #496, el dueño fijó cómo se crea el vínculo `Reference` (punto 7): lo crea Attendance al abrir el caso de una versión nueva, sin ruta manual para el flujo normal.

## Decisión

1. **Las correcciones de un caso se crean desde el caso**, con `POST /timesheet-objection-cases/{caseId}/corrections` (07 API-Timesheets), que es de Attendance. Roles: RH y administración, con `Idempotency-Key`.
2. **Attendance valida antes de llamar a TimeTracking:**
   - el tenant (el caso existe en el tenant de la sesión; RLS y filtros de EF);
   - el trabajador (es el del caso; el cuerpo no lleva `employeeId` ni `objectionCaseId`);
   - la autorización de RH (permiso y alcance sobre el trabajador; quien llama no es el trabajador, `ConflictOfInterest`);
   - el estado (`InProgress`);
   - las fechas (resolución del 22-dic-2026): la `WorkdayDate` efectiva de la jornada que se corrige pertenece a `ObjectedDatesJson` del caso. El servidor resuelve esa jornada según RN-005, incluidos los cruces de medianoche, y no la toma del cuerpo. En una `ReassignWorkdayDate`, valida la jornada de origen contra el caso y el alcance de quien llama sobre la jornada de destino, y recalcula las dos fechas. La semana completa del caso **no** autoriza: un caso accesible con una jornada ajena a sus días objetados → `422 ObjectionDateMismatch` (07). Las respuestas de autorización y aislamiento no cambian (`404` para un caso de otro tenant o fuera del alcance);
   - la concurrencia, con el protocolo del punto 6.
3. **Attendance llama a un puerto de `TimeTracking.Contracts`** para proponer la corrección con origen `Objection`, el id del caso y el id de la operación (punto 6). El puerto conserva todas las reglas de la corrección (RN-160…RN-166: secuencia, una abierta por marcaje, plazos, conflicto de interés) y su idempotencia, las mismas que aplica `POST /corrections`. TimeTracking no lee Attendance: confía en el caso que le da el puerto, porque solo Attendance lo llama.
4. **`POST /corrections` no acepta `objectionCaseId`.** Si el cuerpo lo trae, con cualquier valor, responde `400 ValidationFailed`. Ninguna corrección se liga a un caso sin pasar por la validación del punto 2.
5. **Un caso originador por corrección** (resolución del 22-dic-2026, `PA-028-4`): `time.PunchCorrection.ObjectionCaseId` guarda el **único** caso que la originó. Otro caso de la misma semana que comparte esa corrección la referencia en Attendance por su id (`att.TimesheetObjectionCaseLink`, 06), con unicidad por tenant, caso y corrección, y con el trabajador y la jornada validados en cada vínculo. Consultar una corrección común desde dos casos nunca la vuelve a aplicar: la aplica una sola vez TimeTracking, por su propio ciclo de vida (RN-187).
6. **Concurrencia y recuperación** (resolución del 22-dic-2026). Attendance serializa la admisión y el cierre de cada caso por tenant y caso; ninguna transacción SQL queda abierta durante la llamada al puerto, y no se resuelve con dos lecturas de estado:
   1. **Admisión**, en una transacción corta de Attendance: toma un bloqueo de aplicación exclusivo del caso, con el tenant y el caso en el recurso (como `TimesheetLocks`, con un SHA-256 que no nombra al trabajador), valida el punto 2 con el caso `InProgress` y persiste una operación `Pending` en `att.TimesheetObjectionCaseOperation` (06) con un `OperationId` idempotente: un reintento con la misma `Idempotency-Key` encuentra la misma operación. Confirma la transacción, lo que libera el bloqueo.
   2. **Llamada**, fuera de toda transacción: Attendance invoca el puerto con el `OperationId`. TimeTracking deduplica por `(TenantId, OperationId)`: una segunda llamada con el mismo id devuelve la misma corrección y nunca crea otra; con otro contenido la rechaza, como `IdempotencyKeyReused`.
   3. **Confirmación**, en otra transacción corta y bajo el mismo bloqueo: con la corrección creada, registra el vínculo del caso con la corrección (`att.TimesheetObjectionCaseLink`, papel `Origin`) y pasa la operación a `Confirmed` con su `CorrectionId`. Si el puerto rechazó la corrección por una regla (por ejemplo, `CorrectionInvalidSequence`), la operación pasa a `Rejected` con el código, sin vínculo, y la respuesta es ese error.
   4. **Caída o respuesta perdida:** si el proceso cae antes de confirmar, la operación queda `Pending`; si la llamada termina sin respuesta definitiva (tiempo agotado, conexión perdida), pasa a `Uncertain`. Las dos se **reconcilian por su `OperationId`**: Attendance vuelve a invocar el puerto con el mismo id y el mismo contenido. TimeTracking devuelve la corrección si ya existe, o la crea una sola vez si nunca llegó, y Attendance confirma o rechaza como en el paso 3. Reconcilian el reintento del mismo pedido y el cierre (paso 5), siempre fuera de toda transacción.
   5. **Cierre** (`/resolve`): primero reconcilia las operaciones `Pending` o `Uncertain` del caso; después, bajo el mismo bloqueo, comprueba que no queda ninguna y aplica las reglas de cierre de RN-188 sobre las correcciones vinculadas. Si queda alguna sin reconciliar, el cierre se rechaza (`409 InvalidStateTransition`) y el caso sigue `InProgress`.

   Así, si el cierre gana la carrera, la admisión encuentra el caso `Resolved` y no crea nada; si la admisión gana, el cierre encuentra la operación y no cierra hasta reconciliarla, y la corrección nueva entra a las reglas de cierre.
7. **Referencias automáticas al abrir el caso de una versión nueva** (segunda resolución del dueño del 22-dic-2026). Attendance crea el vínculo `Reference`; RH no tiene una ruta manual para el flujo normal:
   1. **Recorrido.** Al abrirse el caso de una versión nueva, Attendance recorre los casos previos vinculados del mismo resumen (los vínculos `PriorCase` del caso nuevo: casos de versiones anteriores del mismo trabajador y la misma semana) y toma como candidatas las correcciones con vínculo `Origin` de esos casos. `SUPUESTO:` el caso nuevo se vincula con **todos** los casos previos de la semana, no solo con el de la versión inmediata anterior, así que una corrección originada en la v1 llega también al caso de la v3; los vínculos `Reference` no se recorren, porque cada uno apunta a una corrección que ya tiene su `Origin` en otro caso previo.
   2. **Comprobaciones.** La referencia se crea solo si se comprueban **todas**: (a) la relación entre versiones: el caso previo es de una versión anterior del mismo resumen (mismo trabajador y `WeekStart`, `Version` menor, en la cadena de `SupersededById`); (b) el tenant: el caso nuevo, el previo y la corrección son del tenant de la sesión (RLS, filtros de EF y comprobación explícita); (c) el trabajador: es el mismo en los dos casos y en la corrección; (d) la corrección de origen: su `ObjectionCaseId` (leído de TimeTracking por su contrato) es el caso previo, y ese caso tiene su vínculo `Origin` con la operación `Confirmed` que la creó; (e) la jornada: la `WorkdayDate` efectiva de la jornada que corrige, resuelta en el servidor según RN-005 al momento del recorrido (incluidos los cruces de medianoche), es la misma jornada que validó el vínculo `Origin` y pertenece a `ObjectedDatesJson` del caso nuevo. **La coincidencia de fecha sola no basta:** una corrección de un marcaje de las 00:30 del miércoles que pertenece a la jornada del martes se refiere solo a un caso que objetó el martes.
   3. **Procedencia y deduplicación.** El vínculo `Reference` guarda el caso previo del que viene (`SourceCaseId`) y su procedencia (`Provenance = AutoOnNewVersion`), y se deduplica por tenant, caso y corrección (la UQ de 06). `time.PunchCorrection.ObjectionCaseId` conserva el único caso originador: la referencia no lo cambia ni llama al puerto.
   4. **Reintentos.** El recorrido es idempotente: repetirlo (reintento del job, reentrega del mensaje, reconciliación) solo inserta lo que falte. Una referencia **nunca** vuelve a aplicar la corrección: no crea otra, no cambia su estado ni su plazo y no se la vuelve a presentar al trabajador como una propuesta nueva; la aplica una sola vez TimeTracking (RN-187).
   5. **Ambigüedad.** Si las comprobaciones (a) a (d) se cumplen pero la jornada no se puede establecer sin duda, no se vincula automáticamente: queda una **revisión explícita para RH** en el caso nuevo (06: un vínculo `ReferenceReview`, que no es una referencia ni produce efectos), con la corrección, el caso previo, el motivo y el alcance de RH del caso. `SUPUESTO:` es ambigua (i) una jornada que, resuelta hoy, ya no es la que validó el vínculo `Origin` (por un marcaje tardío, una reasignación aplicada o un recálculo); (ii) una `ReassignWorkdayDate` con la jornada de origen y la de destino de un lado y otro de los días objetados; (iii) una jornada que el servidor no puede resolver todavía (recálculo pendiente). Una corrección cuya jornada sí se resuelve y cae fuera de los días objetados no se vincula ni deja revisión: no hay ambigüedad. `SUPUESTO:` si falla (a), (b), (c) o (d) no es ambigüedad sino una anomalía de integridad: no se vincula, no se deja revisión y se registra una alerta operativa sin datos personales (código e identificadores opacos, 05 §16).
   6. **Cuándo corre.** `SUPUESTO:` el recorrido no va en la transacción de la objeción del trabajador (no la retrasa ni la hace fallar si TimeTracking no responde): lo dispara el outbox al confirmar la apertura del caso (`TimesheetObjectionCaseOpenedV1`) en un job idempotente de Attendance (`LinkObjectionCaseReferencesJob`, 05 §9.2) con el contexto del tenant fijado. Lee TimeTracking fuera de toda transacción y escribe los vínculos y las revisiones en una transacción corta bajo el bloqueo del caso del punto 6. Al terminar registra en `att.AttendanceEvent` la transición `ReferenceScanCompleted` del caso, y `/resolve` no cierra el caso mientras falte (`409 InvalidStateTransition`), igual que con una operación sin reconciliar.
   7. **Efecto en el cierre.** `SUPUESTO:` las reglas de cierre de RN-188 del caso nuevo consideran sus correcciones `Origin` y `Reference` por igual. Una revisión pendiente no impide cerrar: RH la atiende con las rutas existentes (una corrección nueva desde el caso, sujeta a RN-160, o el cierre `NoChangeNeeded` con explicación), y queda en el detalle del caso como evidencia.
8. **Se formaliza antes de la parte 28f** (10 BLK-F1-028; en la nota del bloque, la parte 28f-2). Esa parte:
   - revisa a los consumidores de `POST /corrections` (web, app y cliente generado de `@jornada/api-client`) para que ninguno envíe `objectionCaseId`;
   - prueba las carreras entre el cierre del caso y la creación de una corrección (el cierre que gana y el alta que gana), la caída después de crear la corrección, el reintento sin duplicado con la misma `Idempotency-Key`, un caso de otro tenant o fuera del alcance de RH y el aislamiento entre tenants (TST-070);
   - implementa las referencias automáticas del punto 7 y prueba los reintentos, el cruce de medianoche, la ambigüedad y el aislamiento (TST-070).

## Estados de una operación

| Estado | Significa | Sale a |
|---|---|---|
| `Pending` | Admitida bajo el bloqueo; el puerto todavía no confirmó | `Confirmed`, `Rejected`, `Uncertain` |
| `Uncertain` | La llamada terminó sin respuesta definitiva | `Confirmed`, `Rejected` (por reconciliación) |
| `Confirmed` | La corrección existe y el vínculo `Origin` quedó registrado | — (final) |
| `Rejected` | El puerto rechazó la corrección por una regla; no hay vínculo | — (final) |

Mientras una operación del caso esté `Pending` o `Uncertain`, el caso no se cierra.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| (b) `POST /corrections` acepta `objectionCaseId` sin comprobarlo y Attendance lo verifica al cerrar el caso | Deja crear correcciones ligadas a un caso inexistente, ajeno o ya cerrado, que el trabajador vería y podría aceptar antes de cualquier verificación. Un vínculo equivocado en una tabla de contenido inmutable no se corrige después |
| (c) Cambiar 05 §3.4 para que TimeTracking consuma contratos de Attendance | Crea un ciclo `TT ↔ ATT` en un grafo que 05 §3.4 exige acíclico y que `Jornada.ArchitectureTests` verifica |
| Que TimeTracking consulte el caso con un evento o una proyección propia | Agrega una copia eventual del estado del caso: la carrera entre el cierre y la creación quedaría abierta mientras la copia no se actualiza |
| Una transacción SQL abierta durante la llamada al puerto | Cruza `att` y `time` en una transacción que 05 §3.5 no admite, y retiene el bloqueo mientras TimeTracking trabaja |
| Una ruta manual de RH para crear cada `Reference` (por ejemplo, `POST /timesheet-objection-cases/{caseId}/corrections/{correctionId}/link`) | El dueño la descartó para el flujo normal (22-dic-2026): Attendance tiene los datos para comprobar el vínculo y RH solo interviene en una ambigüedad |
| Referenciar toda corrección de un caso previo cuya fecha coincida con un día objetado | La coincidencia de fecha no prueba que sea la misma jornada (RN-005: un marcaje de madrugada puede ser del día anterior; una reasignación cambia la fecha), y el dueño la declaró insuficiente |
| Dos lecturas de estado (validar el caso al crear y otra vez al cerrar), sin exclusión ni operación pendiente | Entre la lectura y la escritura el otro lado puede pasar: una corrección quedaría ligada a un caso ya `Resolved`, y una respuesta perdida dejaría una corrección sin vínculo que nadie reconcilia |

## Consecuencias

- **Positivas:**
  - la dirección de dependencias de 05 §3.4 no cambia: Attendance consume `TimeTracking.Contracts`, como ya permite la tabla;
  - 05 §3.5 tampoco cambia: cada módulo confirma sus propias transacciones cortas, y los dos convergen por el `OperationId` idempotente;
  - las reglas y la idempotencia de la corrección siguen en un solo lugar (TimeTracking), y la validación del caso en otro (Attendance);
  - ninguna ruta general puede ligar una corrección a un caso sin validarlo, y ninguna corrección queda ligada a un caso ya `Resolved`.
- **Negativas:**
  - hay dos rutas que crean correcciones con las mismas reglas: la general y la del caso. El puerto debe ser el mismo código que usa `POST /corrections`, no una copia;
  - TimeTracking confía en el caso que recibe por el puerto. Solo Attendance lo llama, y el `CHECK` de `time.PunchCorrection` sigue exigiendo el origen `Objection` con caso;
  - hacen falta dos tablas en `att` (la operación y el vínculo) y una columna con su índice único en `time.PunchCorrection` (`ObjectionOperationId`, 06), con su migración en la parte que lo implemente;
  - un caso con una operación que no se puede reconciliar (por ejemplo, TimeTracking caído) no se cierra hasta que se reconcilie;
  - el caso de una versión nueva no se cierra hasta que termine su recorrido de referencias (punto 7), y una ambigüedad deja trabajo explícito a RH en lugar de un vínculo automático.

## Estado

Propuesto, 19-dic-2026 (BLK-F1-028, `PA-028-10`). El dueño eligió la opción (a) el 19-dic-2026, en el comentario de resolución del PR #491. Se formaliza en el PR de documentación que alinea BLK-F1-028 (03 RN-169, 05 §3.4, 06 ENT-TimesheetObjectionCase y ENT-PunchCorrection, 07 API-Corrections y API-Timesheets, 10 BLK-F1-028, 11 TST-070). Precisado el 22-dic-2026 con la resolución del dueño en el PR #496: fechas (punto 2), un caso originador por corrección (punto 5), concurrencia y recuperación (punto 6) y estados de una operación. Precisado otra vez el 22-dic-2026, en la segunda resolución del dueño en el PR #496: referencias automáticas al abrir el caso de una versión nueva (punto 7).

## Trazabilidad

BLK-F1-028 (parte 28f; 28f-2 en la nota del bloque); BLK-F1-019 (`POST /corrections`); RN-005, RN-160…RN-166, RN-169, RN-187, RN-188; D14, D29; 05 §3.4, §3.5, §9.2; 06 ENT-PunchCorrection, ENT-TimesheetObjectionCase, ENT-TimesheetObjectionCaseOperation, ENT-TimesheetObjectionCaseLink; 07 API-Corrections, API-Timesheets; TST-070; ADR-001 (monolito modular).

# BLK-F1-005 — Políticas de empresa, grupos y reglas de verificación

> **Estado (4-dic-2026):** en curso. La parte 5a (este PR) está lista.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-004. Los bloques de F1 se integran en serie, en el orden de 10 §3. BLK-F1-004 sigue abierto solo por la 4e-3 (el domicilio de teletrabajo), que espera la `PREGUNTA ABIERTA` de su nota; nada de este bloque depende de ella.
>
> El bloque (10 BLK-F1-005) se entrega en partes, cada una en su PR:
>
> 1. **5a** (este PR; §1): el núcleo puro, sin tablas ni endpoints.
>    - El catálogo de claves de 03 §12.3 con sus defaults y la comprobación de cada valor.
>    - La herencia de RN-220 con su origen y la prioridad de los grupos.
>    - La regla de verificación (`ExpressionJson`), su evaluación (RN-141) y la regla por defecto de 02 §4.1 (PRV-016, PRV-037).
>    - El MINOR de #136.
> 2. **5b**: reglas de verificación. `org.VerificationRule` con su migración, auditoría y `/verification-rules` (RF-VER-011 solo `Flag`). Una regla con `Block` se rechaza (prueba `RF_VER_011_CA4_…`).
> 3. **5c**: grupos de políticas. `org.PolicyGroup` y `org.PolicyGroupMembership` (`Manual`), `/policy-groups`, sus miembros y el impacto.
> 4. **5d**: valores de política. `org.PolicyValue`, `GET /policies` y `PUT /policies/{policy}/{key}`, con RN-221 contra el catálogo normativo (`ILegalImprovements`), `acceptLegalWarning`, vigencia y `PolicyChangedV1`; `POST /policies/impact`; `GET /employees/{employeeId}/effective-policy` con el origen de cada clave (RF-ADM-012).
> 5. **5e**: la regla efectiva en el marcaje.
>    - `GetPunchContext` devuelve la regla efectiva de cada modalidad con su origen.
>    - `/me/punch-context` mínimo en TimeTracking.
>    - `ChannelNotAllowed` en el `RecordPunch` provisional.
>    - Las pruebas de backend de RF-VER-010 CA1 y CA2, y el registro de PRV-016.
> 6. **5f**: asignaciones de horario a un grupo de políticas (RN-040), que BLK-F1-004 dejó rechazadas hasta este bloque (`ScheduleAssignments`, `AssignmentPrecedence` y los `SUPUESTO` de la 4d de su nota).
> 7. **5g**: UX-096 parcial en la web (verificación, grupos y política efectiva). La página de marcaje oculta el botón de un canal que la regla no permite (RF-VER-010 CA1).
>
> Fuera del bloque (10 BLK-F1-005): la acción `Block` ante una falla de verificación (D18, 03 C-02); los evaluadores concretos de cada método (BLK-F1-007, 010, 023 y 024); la membresía de grupos por regla (`Rule`), que 06 permite y este bloque no necesita.

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Sin `Block`.** 06 ENT-VerificationRule (`FailureAction Flag|Block`), 05 y UX-096 lo permiten, pero D18, RF-VER-011 CA4 y la línea "No incluye" del bloque lo excluyen. Manda la decisión: `FailureAction` solo tiene `Flag`, y una regla con `failureAction` o `block` se rechaza (5a). Ver los cambios a docs propuestos.
- `SUPUESTO:` **`Team` va entre `WorkSite` y `PolicyGroup`.** RN-220 y 03 S-21 lo ponen ahí; 02 O-4 no lo nombra.
- `SUPUESTO:` **`Verification.rule_id` es una clave de la política de verificación.** No está en la tabla de 03 §12.3, pero 06 ENT-VerificationRule dice que la regla se asigna "como valor de política". Con eso, la regla de un trabajador hereda por RN-220 como cualquier otra clave, y una excepción por trabajador es un valor de nivel `Employee`.
- `SUPUESTO:` **La regla efectiva depende de la modalidad del día, que es de Scheduling.** Organization no consume Scheduling (05 §3.4). Por eso `GetPunchContext` (5e) devolverá la regla con sus tres modalidades y quien llama (TimeTracking, que sí consume los dos) elige la del día.
- `SUPUESTO:` **Los defaults de privacidad (PRV-016, PRV-037) son la regla por defecto del código, no una siembra por tenant.** No hay un servicio de alta de tenant que siembre políticas (el alta asistida de BLK-F1-002 crea el tenant y su primer `TenantAdmin`). Un tenant sin `Verification.rule_id` en ningún nivel usa `DefaultVerificationRule`, que es igual para todos. La parte de retención de PRV-037 (fotos) llega con la selfie (BLK-F1-023, D27).
- `SUPUESTO:` **Un permiso nuevo para la configuración estructural (5b a 5d).** 07 pone las rutas de políticas, reglas y grupos como ADM, y la matriz de 04 da a RH `Policy.Manage` sobre su alcance para horarios. Propuesta para 5b: `Policy.Configure` (ADM con reautenticación) para reglas, grupos y valores que no son de un trabajador, como `Employer.Manage` en BLK-F1-002; la lectura con `Policy.View`. RH puede fijar `Verification.rule_id` de un trabajador de su alcance, porque D27 le da asignar el método alternativo a quien no quiere la foto.
- `SUPUESTO:` **Las rutas de aprobación (`ApprovalRoute`) no son de este bloque.** 06 las pone en el esquema `req` y las lee BLK-F1-019; las claves de `Approval` de 03 §12.3 sí están en el catálogo.

## 1. Núcleo puro (parte 5a)

| Qué | Dónde | Cómo |
|---|---|---|
| Vocabulario de verificación | `Organization.Contracts/Verification/VerificationVocabulary.cs` | Métodos (`RotatingQr`, `Geofence`, `FreeLocation`, `WebIp`, `SelfieEvidence`, `FaceVerification`), canales (`App`, `Kiosk`, `Web`, `SupervisorAssisted`), modalidades del día (`OnSite`, `Remote`, `Field`), tipos de marcaje, el resultado de un método (`Pass`, `Fail`, `Indeterminate`, `Pending`) y el de una regla (`Pass`, `Pending`, `Fail`), el requisito de ubicación y `FailureAction` (solo `Flag`). Son públicos: TimeTracking los usará en 5e y BLK-F1-006. |
| Regla de verificación | `Organization.Contracts/Verification/VerificationRuleDefinition.cs` | `VerificationRuleDefinition` tiene un `ModeRequirement` por modalidad: sus canales, su requisito por defecto y uno por tipo de marcaje si lo cambia. `MethodRequirement.AllOf` es la lista de grupos (Y) y cada grupo, la de sus métodos (O). El requisito de ubicación sale de los métodos: `Geofence` pide la geocerca, `FreeLocation` la ubicación libre y los demás ninguna. |
| Evaluación (RN-141) | `Organization.Contracts/Verification/VerificationEvaluation.cs` | `Evaluate(required, results)`: `Pass` si cada grupo tiene un método con `Pass`; si no, `Pending` si algún grupo tiene solo métodos `Pending`; si no, `Fail`. Un método sin resultado no pasa. Sin grupos, `Pass`. |
| Texto de una regla | `Domain/Verification/VerificationRuleJson.cs` | Lee `ExpressionJson` (06): `{"byWorkMode":{"OnSite":{"allowedChannels":[…],"default":{"allOf":[{"anyOf":[…]}]},"ClockIn":{…}},"Remote":{…},"Field":{…}}}`. Devuelve la regla o todos los motivos de rechazo, cada uno con la ruta de su campo (`byWorkMode.OnSite.default.allOf[0].anyOf[1]`). `Write` escribe siempre en el mismo orden. |
| Regla por defecto | `Domain/Verification/DefaultVerificationRule.cs` | La de 02 §4.1: presencial desde la app con QR rotativo **o** geocerca; remota desde la web o la app sin método ni ubicación (PRV-016); de campo desde la app con la ubicación libre. Ninguna pide foto ni biometría (PRV-037, D11). |
| Catálogo de claves | `Domain/Policies/PolicyCatalog.cs`, `PolicyValueKinds.cs`, `PolicyVocabulary.cs` | 75 claves: las 51 filas de 03 §12.3 escritas como 67 claves (una fila con varias claves es una por clave), las 5 de reportes de 04 S-08 que 06 §9.3 siembra con ellas, `Verification.rule_id` y las mejoras de los dos parámetros legales de los ejemplos de RN-221 y RN-222. Cada clave tiene su tipo (número entero con unidad y rango, sí/no, una opción, redondeo, lista de días, referencia a una regla o mejora legal), su default, la regla que la usa y, en tres, el valor que pide aceptar la advertencia legal (06 `LegalWarningAcceptedByUserId`). `Find` busca por política y nombre exactos. |
| Herencia (RN-220) | `Domain/Policies/PolicyResolution.cs` | `Resolve(candidates, placement, date, baseline)` da el valor de una clave para un trabajador en una fecha: el del nivel más específico que la fija, con su origen, el destino que la fija y el valor que aplica. Entre grupos gana la prioridad más alta; un empate de prioridad, o varios equipos, se resuelve por el menor id y marca la configuración como ambigua. Sin valores, el default de la plataforma o, para una mejora legal, la ley. |
| MINOR de #136 | `apps/web/src/pages/schedules/EndAssignmentPage.tsx` | Al terminar una asignación se guarda en la caché la asignación que respondió la API (`getScheduleAssignmentsGetQueryKey`), además de invalidar la lista. Antes, "Terminar" abierto otra vez mostraba primero el fin anterior mientras volvía a pedirla. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **RN-141 se aplica literal.** `Pending` si un grupo tiene **solo** métodos `Pending`; un grupo con uno `Pending` y otro `Fail` no es solo pendiente y la regla falla. `Pending` se revisa antes que `Fail`: un grupo pendiente gana a otro que falló. `Indeterminate` nunca pasa un grupo. Un método que no se evaluó cuenta como no pasado.
- `SUPUESTO:` **Los canales van por modalidad, no por regla.** 06 pone `allowedChannels` junto a `byWorkMode`, pero RF-VER-010 CA1 (un centro que solo marca en su kiosco) y CA2 (el híbrido que en sus días remotos usa la web) piden canales distintos según la modalidad del día. Una regla da los canales de cada modalidad.
- `SUPUESTO:` **El requisito de ubicación sale de los métodos.** 06 lo nombra aparte (`LocationRequirement`), pero solo puede ser uno coherente con los métodos: guardarlo aparte permitiría una regla que pide geocerca sin ubicación.
- `SUPUESTO:` **Toda regla da las tres modalidades del día; `Hybrid` no es una.** Un día híbrido es presencial o remoto según su patrón (RN-140), así que una regla con `Hybrid` se rechaza con ese motivo.
- `SUPUESTO:` **Se rechaza lo que es de fase 2.** `FaceVerification` (D11, PRV-037) y el canal `SupervisorAssisted` (06 ENT-Punch) se rechazan con el motivo "fase 2", no se ignoran.
- `SUPUESTO:` **A lo más 5 grupos por requisito, y sin repetidos.** Un grupo vacío, un método repetido en un grupo, un canal repetido, un campo desconocido o repetido y una modalidad sin canales se rechazan.
- `SUPUESTO:` **03 da los defaults y las reglas, no los rangos.** Un número tiene su mínimo por lo que cuenta (0, o 1 cuando 0 apagaría la regla sin decirlo) y sus límites de 03 o de una decisión cuando los da (`offline_max_window_hours` ≤ 168, D25; `min_cell_size` ≥ 5, D40; `summary_delay_hours` ≤ 24 y `summary_response_days` ≥ 5, D37; `duplicate_window_seconds` ≤ 60, RN-023 y P-4) o de su unidad: un día de minutos, una semana de horas, un año de días.
- `SUPUESTO:` **La ventana de duplicados del cliente no pasa de 60 s.** RN-023 dice que el cliente no crea un marcaje del mismo tipo dentro de `duplicate_window_seconds` después de otro aceptado. Una ventana larga taparía marcajes reales (un `ClockIn` al día siguiente, un segundo `BreakStart`), contra D18. El tope es el de casi duplicado del servidor (≤ 60 s, P-4): el cliente nunca suprime lo que el servidor no llamaría casi duplicado. Propuesta en "Cambios a docs propuestos".
- `SUPUESTO:` **D37 fija 5 días naturales para responder el resumen; el catálogo acepta más, nunca menos.** 03 la lista como clave configurable (RN-169) y la máquina de estados vence "los 5 días naturales". Un plazo mayor no le quita tiempo al trabajador; uno menor adelantaría el `NoResponse` (D14). Propuesta en "Cambios a docs propuestos".
- `SUPUESTO:` **Una clave cuya regla nombra un solo valor toma solo ese valor** (`premium_day_attribution`, `close_with_pending`) hasta que una regla nombre otro. `Correction.employee_request_approver` ("jefe directo", "jefe o RH" en RN-161) es `direct_manager` o `hr_of_scope`, los asignados de RN-200. `Attendance.late_permission_min_notice` ("antes del inicio del turno", RN-182) son minutos antes del inicio, 0 por defecto.
- `SUPUESTO:` **Una mejora legal lleva el nombre de su clave legal y se comprueba al guardar.** Solo están las dos de los ejemplos de RN-221 (la tabla de vacaciones) y RN-222 (la jornada máxima semanal); las demás llegan con el bloque que las lee. Su tipo acepta cualquier forma: RN-221 la compara con el parámetro vigente en 5d (`ILegalImprovements`, BLK-F1-001).
- `SUPUESTO:` **`Verification.rule_id` nulo es "la regla por defecto", nunca un valor que se guarda.** Su default es nulo y un valor guardado es el id de una regla (5b comprobará que existe y está activa).
- `SUPUESTO:` **Entre varios equipos gana el de menor id, marcado como ambiguo.** RN-220 ordena los grupos por prioridad pero no los equipos (D38: un trabajador puede estar en varios). Es la misma regla que la `PREGUNTA ABIERTA` de los equipos en RN-040 (nota de BLK-F1-004): si el dueño elige otra, cambian las dos.
- `SUPUESTO:` **Un nivel y un destino tienen un valor vigente por día.** Guardar un valor cierra el anterior (5d); si dos coincidieran, gana el que empezó después.
- **Sin TST de RN-141 ni de RN-220 en 11.** Las pruebas siguen el "Terminado cuando" del bloque: el ejemplo de RN-141 y dos grupos resueltos por prioridad.

### Trazabilidad (parte 5a)

| Requisito | Código | Prueba |
|---|---|---|
| RN-141 (evaluación); "Terminado cuando": "(QR o geocerca) y selfie" con QR caducado + `Inside` + selfie → `Pass` | `VerificationEvaluation` | `VerificationEvaluationTests`: `RN_141_example_an_expired_qr_with_the_geofence_inside_and_a_selfie_passes`; un grupo sin `Pass` falla; solo pendientes queda `Pending`; pendiente con fallido falla; pendiente gana a fallido; `Indeterminate` no pasa; sin resultado no pasa; sin grupos pasa; la ubicación sale de los métodos |
| RN-220; "Terminado cuando": conflictos entre dos grupos resueltos por prioridad | `PolicyResolution` | `PolicyResolutionTests`: `Two_groups_with_different_values_the_one_with_the_higher_priority_wins`; empate de prioridad y de equipos por el menor id, ambiguos; un grupo de menor prioridad con el mismo valor no es ambiguo; el nivel más específico; el equipo entre centro y grupo (S-21); valores de otros destinos o fuera de vigencia; CP-36 (la tolerancia cambia el miércoles); la ley como primer nivel de una mejora |
| 03 §12.3 (claves y defaults); RN-221 (forma del valor) | `PolicyCatalog`, `PolicyValueKinds` | `PolicyCatalogTests`: una muestra de cada política contra la tabla; 75 claves únicas con default salvo las legales; cada default es un valor válido de su clave; búsqueda exacta; 37 valores aceptados o rechazados (entre ellos los límites de D37 y de RN-023) sin repetir el valor en el motivo; los tres valores con advertencia legal |
| 06 ENT-VerificationRule (`ExpressionJson`); RF-VER-010 (variantes por modalidad y canal) | `VerificationRuleJson`, `VerificationRuleDefinition` | `VerificationRuleJsonTests`: una regla de kiosco con selfie y web en días remotos (los casos de CA1 y CA2); escribir y leer da el mismo texto; modalidades obligatorias y `Hybrid` rechazado; fase 2 con su motivo; `Block`, campos desconocidos y repetidos; texto que no es una regla; máximo de grupos |
| PRV-016; PRV-037 (sin biometría); 02 §4.1 | `DefaultVerificationRule` | `PolicyCatalogTests.PRV_016_the_default_method_of_a_remote_worker_captures_no_coordinates`; `The_default_rule_follows_02_4_1_for_each_mode_and_asks_for_no_photo_nor_biometrics` |
| MINOR de #136 | `EndAssignmentPage` | `Assignments.test.tsx`: "Terminar" abierto otra vez después de terminar muestra el fin nuevo desde la primera pintura. Sin el cambio, la página muestra primero el 30/06/2027 y la prueba falla |

No registra RF ni PRV en los gates: RF-ADM-012 y RF-VER-010 completan sus CA con las tablas, la vista y el marcaje (5b a 5g), y PRV-016 pide que la política se asigne a un trabajador nuevo, que llega con 5d y 5e. La prueba de PRV-016 ya lleva el nombre `PRV_016_…` para registrarla entonces.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 ENT-VerificationRule, 05 y UX-096: quitar `Block` de `FailureAction` (D18, RF-VER-011 CA4).
- 06 ENT-VerificationRule: `allowedChannels` dentro de cada modalidad de `byWorkMode`; `LocationRequirement` derivado de los métodos; el límite de 5 grupos y los rechazos de fase 2.
- 02 O-4: `Team` entre `WorkSite` y `PolicyGroup`, como RN-220 y 03 S-21.
- 03 §12.3: añadir `Verification.rule_id` (default: la regla por defecto de 02 §4.1) y los rangos de cada clave.
- 03 RN-023: el máximo de `duplicate_window_seconds` (60 s, el de casi duplicado de P-4).
- 03 RN-169: decir si `summary_response_days` admite más de los 5 días naturales de D37 o es fija.
- 03 RN-220: cómo se ordenan varios equipos de un trabajador (D38).
- 11: un TST para RN-141 y otro para RN-220.

# BLK-F1-005 — Políticas de empresa, grupos y reglas de verificación

> **Estado (4-dic-2026):** en curso. Las partes 5a (#137) y 5b (#138) están en `main`; la 5c (este PR) está lista.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001 a BLK-F1-004. Los bloques de F1 se integran en serie, en el orden de 10 §3. BLK-F1-004 sigue abierto solo por la 4e-3 (el domicilio de teletrabajo), que espera la `PREGUNTA ABIERTA` de su nota; nada de este bloque depende de ella.
>
> El bloque (10 BLK-F1-005) se entrega en partes, cada una en su PR:
>
> 1. **5a** (#137; §1): el núcleo puro, sin tablas ni endpoints.
>    - El catálogo de claves de 03 §12.3 con sus defaults y la comprobación de cada valor.
>    - La herencia de RN-220 con su origen y la prioridad de los grupos.
>    - La regla de verificación (`ExpressionJson`), su evaluación (RN-141) y la regla por defecto de 02 §4.1 (PRV-016, PRV-037).
>    - El MINOR de #136.
> 2. **5b** (#138; §2): reglas de verificación. `org.VerificationRule` con su migración, auditoría y `/verification-rules` (RF-VER-011 solo `Flag`). Una regla con `Block` se rechaza (prueba `RF_VER_011_CA4_…`). También los MINOR de #137.
> 3. **5c** (este PR; §3): grupos de políticas. `org.PolicyGroup` y `org.PolicyGroupMembership` (`Manual`), `/policy-groups`, sus miembros, el impacto y el cierre en la baja.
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
- `SUPUESTO:` **Un permiso nuevo para la configuración estructural (5b a 5d).** 07 pone las rutas de políticas, reglas y grupos como ADM, y la matriz de 04 da a RH `Policy.Manage` sobre su alcance para horarios. Desde 5b: `Policy.Configure` (ADM con reautenticación) para reglas, grupos y valores que no son de un trabajador, como `Employer.Manage` en BLK-F1-002; la lectura con `Policy.View`. RH puede fijar `Verification.rule_id` de un trabajador de su alcance, porque D27 le da asignar el método alternativo a quien no quiere la foto.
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
| 03 §12.3 (claves y defaults); RN-221 (forma del valor) | `PolicyCatalog`, `PolicyValueKinds` | `PolicyCatalogTests`: cada clave contra su default de la tabla (desde 5b; en 5a era una muestra); 75 claves únicas con default salvo las legales; cada default es un valor válido de su clave; búsqueda exacta; 37 valores aceptados o rechazados (entre ellos los límites de D37 y de RN-023) sin repetir el valor en el motivo; los tres valores con advertencia legal |
| 06 ENT-VerificationRule (`ExpressionJson`); RF-VER-010 (variantes por modalidad y canal) | `VerificationRuleJson`, `VerificationRuleDefinition` | `VerificationRuleJsonTests`: una regla de kiosco con selfie y web en días remotos (los casos de CA1 y CA2); escribir y leer da el mismo texto; modalidades obligatorias y `Hybrid` rechazado; fase 2 con su motivo; `Block`, campos desconocidos y repetidos; texto que no es una regla; máximo de grupos |
| PRV-016; PRV-037 (sin biometría); 02 §4.1 | `DefaultVerificationRule` | `PolicyCatalogTests.The_default_rule_of_remote_mode_captures_no_coordinates` (se llamaba `PRV_016_…` hasta 5b); `The_default_rule_follows_02_4_1_for_each_mode_and_asks_for_no_photo_nor_biometrics` |
| MINOR de #136 | `EndAssignmentPage` | `Assignments.test.tsx`: "Terminar" abierto otra vez después de terminar muestra el fin nuevo desde la primera pintura. Sin el cambio, la página muestra primero el 30/06/2027 y la prueba falla |

No registra RF ni PRV en los gates: RF-ADM-012 y RF-VER-010 completan sus CA con las tablas, la vista y el marcaje (5b a 5g), y PRV-016 pide que la política se asigne a un trabajador nuevo, que llega con 5d y 5e. El prefijo `PRV_016_` queda para la prueba de 5e que resuelva la regla efectiva de un remoto nuevo (MINOR de #137): con TST-093, cualquier prueba con ese prefijo daría el requisito por cubierto.

## 2. Reglas de verificación (parte 5b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Permiso | `Permissions.PolicyConfigure`, `PermissionMatrix` (versión 3) | `Policy.Configure`: solo `TenantAdmin`, en el grupo `API-Admin-Policies`. Es la fila "ADM (reauth)" de `/verification-rules` en 07. |
| Tabla | `org.VerificationRule` (`Persistence/PolicyRecords.cs`, migración `VerificationRules`) | `Id`, `[C]`, `Name` nvc(100), `Version` int, `ExpressionJson` (ISJSON), `FailureAction` vc(8) y `Status`, más `RowVersion` para el ETag. Sus `CHECK`: `ISJSON(ExpressionJson)`, `FailureAction = 'Flag'`, `Version ≥ 1` y el estado. UQ `(TenantId, Name)`. Es una tabla `Mutable` en `db/security/table-classes.json`, con RLS por `TenantId` como las demás de `org`. |
| Endpoints | `Policies/VerificationRuleEndpoints.cs` | `GET /verification-rules` (por nombre, con cursor y filtro `status`), `POST` con `Idempotency-Key`, `GET /{ruleId}` y `PUT /{ruleId}` con `If-Match`. Escribir pide `Policy.Configure` y una autenticación de los últimos 10 min (SEC-024); leer pide `Policy.View` (RH, ADM, AUD y soporte). |
| Comandos | `Policies/VerificationRules.cs` | Leen la regla con `VerificationRuleJson` (5a) y guardan su texto canónico. Cada rechazo lleva su ruta (`expression.byWorkMode.OnSite.default.allOf[0].anyOf[0]`). Un `failureAction` distinto de `Flag` se rechaza con el motivo de D18. `Version` sube solo cuando cambia el nombre o la regla. Un `PUT` que repite la regla, aunque sea en otro orden, no cambia la versión ni el ETag. |
| Auditoría | `OrganizationAudit` | `VerificationRuleCreated` y `VerificationRuleUpdated`, con la regla como objeto (`expression`) y la versión anterior y la nueva. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Las cuatro operaciones con `x-roles`, `x-permission`, `x-rf` y `x-sec`; el cliente de Orval regenerado. TST-050 las prueba (fixtures de las cuatro). |
| MINOR de #137 | `PolicyCatalogTests` | Los 75 defaults contra 03 §12.3 y 04 S-08, en lugar de una muestra; la prueba de la regla remota por defecto pierde el prefijo `PRV_016_`. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Una regla es una fila que cambia, con `Version`.** 06 pide `Version` y una UQ `(TenantId, Name, Version)`, lo que sugiere una fila por versión. Aquí cada regla es una fila: un cambio real sube `Version` y la auditoría guarda el texto anterior y el nuevo. `Verification.rule_id` (5d) apunta al `Id`, así que un trabajador sigue la versión vigente sin reasignarse. La UQ es `(TenantId, Name)`, más estricta que la de 06. Si el dueño quiere filas por versión, la tabla cambia antes de que 5d guarde referencias.
- `SUPUESTO:` **El nombre es único sin distinguir mayúsculas** (la intercalación de la base). "Oficinas" y "OFICINAS" no pueden ser dos reglas: en la UX-096 serían indistinguibles.
- `SUPUESTO:` **5b no desactiva reglas.** `Status` existe (`Active`), pero desactivar una regla que un nivel usa como `Verification.rule_id` pide saber quién la usa, y eso llega con los valores (5d). Hasta entonces el `PUT` no cambia el estado.
- **Leer las reglas con `Policy.View`**, el permiso de lectura de las políticas, en lugar de un permiso propio. 07 pone `GET` y `POST` en la misma fila, como ADM, pero RH y el auditor necesitan ver qué verifica a sus trabajadores, y la matriz de permisos ya les da `Policy.View`.

### Trazabilidad (parte 5b)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-010 (reglas por modalidad y tipo de marcaje); 07 `/verification-rules` | `VerificationRules`, `VerificationRuleEndpoints` | `VerificationRuleEndpointsTests.RF_VER_010_an_administrator_writes_a_rule_by_work_mode_and_each_change_raises_its_version`: alta, lectura de RH y 403 al escribir; versión 2; If-Match viejo → 412; la misma regla en otro orden no cambia versión ni ETag; renombrar → versión 3; nombre repetido → 409; lista por nombre con cursor; 404; `PUT` sin If-Match → 428; auditoría con la regla como objeto |
| RF-VER-011 CA4; D18 (sin rechazo ante una falla) | `VerificationRuleRules`, `CK_VerificationRule_FailureAction` | `RF_VER_011_CA4_a_rule_that_rejects_a_punch_out_of_a_geofence_an_ip_range_or_with_a_signal_of_risk_does_not_exist`: `Block` y `Reject` rechazados con el motivo; `failureAction` y `block` dentro de la regla rechazados en su ruta; un `INSERT` con `Block` viola el `CHECK` |
| 06 ENT-VerificationRule (forma de `ExpressionJson`; fase 2) | `VerificationRuleJson` | `A_rule_is_refused_with_the_path_of_each_field_and_phase_2_with_its_reason` |
| SEC-024 (reautenticación de 10 min); SEC-028, SEC-029 | `RequireRecentAuthentication`, `Policy.Configure` | `SEC_024_writing_a_rule_needs_an_authentication_of_the_last_ten_minutes_and_reading_it_does_not`; TST-050 (`Tst050Tests`, fixtures de las cuatro operaciones) |
| 03 §12.3 y 04 S-08 (cada default); MINOR de #137 | `PolicyCatalog` | `PolicyCatalogTests.Every_key_of_03_12_3_and_04_S_08_has_the_default_of_its_table` (75 casos) y `The_table_of_defaults_has_every_key_of_the_catalogue` |

No registra RF en los gates: RF-VER-010 completa CA1 a CA3 con la regla efectiva en el marcaje (5e). RF-VER-011 tiene más CA (el método alternativo, BLK-F1-023).

## 3. Grupos de políticas (parte 5c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tablas | `org.PolicyGroup` y `org.PolicyGroupMembership` (`Persistence/PolicyRecords.cs`, migración `PolicyGroups`) | `PolicyGroup`: `Id`, `[C]`, `Name` nvc(200), `Priority` int, `MembershipMode` vc(8) y `Status`, más `RowVersion` para el ETag; `CHECK` de la prioridad (0 a 1000), del modo (`Manual`) y del estado; UQ `(TenantId, Name)`. `PolicyGroupMembership`: PK `(TenantId, PolicyGroupId, EmployeeId, ValidFrom)`, `ValidTo`, `Source` (`Manual`), `CHECK` de vigencia, IX `(TenantId, EmployeeId, ValidFrom)` y una sola fila abierta por par (índice único filtrado), como `TeamMembership`. Las dos son `Mutable` en `db/security/table-classes.json`, con RLS por `TenantId`. |
| Endpoints | `Policies/PolicyGroupEndpoints.cs` (grupo `API-Admin-Organization`, como en 07) | `GET /policy-groups` (por nombre, con cursor y filtro `status`), `POST` con `Idempotency-Key`, `GET /{policyGroupId}` y `PUT /{policyGroupId}` con `If-Match`. Miembros: `GET /{policyGroupId}/members`, `POST /{policyGroupId}/members` y `POST /{policyGroupId}/members/{employeeId}/end`. Impacto: `POST /{policyGroupId}/impact` con `{"date"}`. |
| Permisos | `Policy.View`, `Policy.Configure`, `Organization.Manage` | El grupo se escribe con `Policy.Configure` (ADM) y se lee con `Policy.View`, como las reglas. Agregar y terminar miembros, y el impacto, piden `Policy.Configure`. La lista de miembros muestra trabajadores: pide `Organization.Manage` y solo enseña los de tu alcance, como los miembros de un equipo. |
| Comandos | `Policies/PolicyGroups.cs`, `Policies/PolicyGroupMembers.cs` | Un miembro entra con las reglas de un equipo, bajo el candado del trabajador: el grupo existe y está activo, el trabajador está en tu alcance, no tiene baja y trabaja sin interrupción desde el primer día, y el par no tiene una membresía abierta ni una que termine después del primer día nuevo. Terminar fija el primer día fuera del grupo, después del primero dentro. |
| Impacto (RF-ADM-012 CA1) | `GetPolicyGroupImpactHandler`, `PolicyGroupMembers.InForce` | Cuenta los miembros vigentes en la fecha con relación laboral vigente en la fecha (el último día laborado cuenta; el primer día fuera de la membresía no). Solo un número: no dice quiénes son. |
| Baja | `TerminateEmployeeHandler.EndMembershipsAsync` | La baja cierra los grupos como cierra los equipos: la membresía que pasa del último día termina el día siguiente y la que empezaría después se borra, porque nunca aplicó. Un reingreso no los devuelve. |
| Auditoría | `OrganizationAudit`, `WorkerChanges` | `PolicyGroupCreated` y `PolicyGroupUpdated` del grupo. Cada miembro es una entrada del trabajador (`PolicyGroupMemberAdded`, `PolicyGroupMemberEnded`) con el campo `policyGroup.{id}.{aaaammdd}`; la baja lo incluye en su entrada. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Las ocho operaciones con `x-roles`, `x-permission`, `x-rf` y `x-sec`; el cliente de Orval regenerado. TST-050 las prueba, con 404 para los ids de otro tenant en las seis que llevan ids. |

### Decisiones y `SUPUESTO:` (parte 5c)

- `SUPUESTO:` **Solo miembros manuales.** 06 también da `Rule` con `RuleJson` (puesto, centro, departamento), y RF-ADM-012 la menciona, pero el bloque no la necesita (está fuera desde el plan). La tabla no tiene `RuleJson` y el `CHECK` solo admite `Manual`; `Rule` llega con una migración que agregue la columna y relaje el `CHECK`. La API rechaza `membershipMode: "Rule"` con su motivo.
- `SUPUESTO:` **La prioridad va de 0 a 1000.** 06 da un `int` sin rango. Los empates se permiten: RN-220 los resuelve por el menor id y los marca como ambiguos (5a), así que no hay UQ de prioridad.
- `SUPUESTO:` **El nombre es único sin distinguir mayúsculas**, como el de las reglas.
- `SUPUESTO:` **5c no desactiva grupos**, por la misma razón que 5b con las reglas: desactivar un grupo pide saber qué valores (5d) y qué horarios (5f) cuelgan de él.
- **La lista de miembros pide `Organization.Manage`, no `Policy.View`.** Muestra nombres de trabajadores: el auditor y soporte leen el grupo, no a sus miembros. Es la misma regla de los miembros de un equipo.
- **El impacto no pide `Idempotency-Key`.** Es un `POST` que solo calcula y responde 200; 07 §1.4 pide la clave a los `POST` que crean (201/202). Cuenta los miembros en una fecha: con `Manual` es todo lo que cambia. El impacto de un valor (`/policies/impact`, con recálculos de periodos abiertos) llega con 5d.
- **Pendiente para 5e (de la revisión de #138):** la verificación de un marcaje debe guardar la `Version` de la regla junto con su `rule_id`, porque una regla es una fila que cambia.

### Trazabilidad (parte 5c)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012 (grupos con prioridad); 07 `/policy-groups` | `PolicyGroups`, `PolicyGroupEndpoints` | `StructureEndpointsTests.RF_ADM_012_an_administrator_writes_a_group_with_its_priority_and_human_resources_read_it`: alta, lectura de RH y 403 al escribir; forma (nombre, prioridad de 0 a 1000, `Rule` rechazado); cambio con If-Match; el mismo grupo no cambia el ETag; 412 y 428; nombre repetido sin distinguir mayúsculas (409); lista con cursor; 404; auditoría |
| RF-ADM-012 (miembros); D38 (varios a la vez) | `PolicyGroupMembers` | `RF_ADM_012_a_worker_is_in_several_groups_at_once_and_never_twice_in_the_same_one`: dos grupos a la vez; nunca dos veces en el mismo ni sobre su historia; antes del ingreso → 409; RH no escribe (403); lista por nombre con cursor, el auditor no la lee y RH con alcance de equipo solo ve a los suyos; 404; auditoría del trabajador |
| RF-ADM-012 CA1 ("afecta a 1,240") | `GetPolicyGroupImpactHandler` | `RF_ADM_012_CA1_the_impact_of_a_change_counts_the_members_in_force_on_its_day`: cinco fechas con miembros que entran, salen y se dan de baja; RH → 403; fecha inválida → 400; 404 |
| RF-ADM-015 (la baja cierra lo que vence) | `EndMembershipsAsync` | `RF_ADM_015_a_termination_ends_the_groups_of_the_worker_and_a_rehire_does_not_bring_them_back` |
| SEC-028, SEC-029; SEC-003 | `Policy.Configure`, `Organization.Manage` | TST-050 (`Tst050Tests`, fixtures de las ocho operaciones y la lista de SEC-003) |

No registra RF en los gates: RF-ADM-012 completa CA2 con la política efectiva (5d).

## Cambios a docs propuestos (para un PR de documentación del dueño)

- 06 ENT-VerificationRule, 05 y UX-096: quitar `Block` de `FailureAction` (D18, RF-VER-011 CA4).
- 06 ENT-VerificationRule: `allowedChannels` dentro de cada modalidad de `byWorkMode`; `LocationRequirement` derivado de los métodos; el límite de 5 grupos y los rechazos de fase 2.
- 02 O-4: `Team` entre `WorkSite` y `PolicyGroup`, como RN-220 y 03 S-21.
- 03 §12.3: añadir `Verification.rule_id` (default: la regla por defecto de 02 §4.1) y los rangos de cada clave.
- 03 RN-023: el máximo de `duplicate_window_seconds` (60 s, el de casi duplicado de P-4).
- 03 RN-169: decir si `summary_response_days` admite más de los 5 días naturales de D37 o es fija.
- 03 RN-220: cómo se ordenan varios equipos de un trabajador (D38).
- 06 ENT-VerificationRule: una fila por regla con `Version` que sube y UQ `(TenantId, Name)`, o decir si cada versión es una fila.
- 07 `/verification-rules`: la lectura con `Policy.View` (RH, ADM, AUD) y la escritura con ADM (reauth).
- 11: un TST para RN-141 y otro para RN-220.
- 06 ENT-PolicyGroup: el rango de `Priority` (0 a 1000), el nombre único y que `RuleJson` llega con `Rule`.
- 07 `/policy-groups`: la lectura del grupo con `Policy.View`, la de sus miembros con `Organization.Manage`, y el cuerpo y la respuesta de `POST /{id}/impact` (`date` → `employees`, sin `Idempotency-Key`).
- 02 RF-ADM-015 y 03: la baja cierra también los grupos de políticas, como los equipos.

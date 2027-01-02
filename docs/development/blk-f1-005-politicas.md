# BLK-F1-005 — Políticas de empresa, grupos y reglas de verificación

> **Estado (4-dic-2026):** en curso. Las partes 5a (#137), 5b (#138), 5c (#139), 5d-1 (#140), 5d-2 (#141), 5d-3 (#142), 5e-1 (#143), 5e-2 (#144), 5f (#145), 5g-1 (#146), 5g-2 (#147), 5g-3 (#148) y 5g-4 (#149) están en `main`; la 5g-5 (este PR) está lista. Falta la 5g-6 (el editor de valores), que espera la decisión del catálogo de claves; mientras, sigue BLK-F1-006.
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
> 3. **5c** (#139; §3): grupos de políticas. `org.PolicyGroup` y `org.PolicyGroupMembership` (`Manual`), `/policy-groups`, sus miembros, el impacto y el cierre en la baja.
> 4. **5d**: valores de política, en tres PR.
>    - **5d-1** (#140; §4): `org.PolicyValue`, `GET /policies` y `PUT /policies/{policy}/{key}`, con RN-221 contra el catálogo normativo (`ILegalImprovements`), `acceptLegalWarning`, vigencia y `PolicyChangedV1`. También los MINOR de #139.
>    - **5d-2** (#141; §5): `GET /employees/{employeeId}/effective-policy` con el origen de cada clave (RF-ADM-012 CA2), nunca por debajo de la ley del día. También el MINOR de #140.
>    - **5d-3** (#142; §6): `POST /policies/impact` (RF-ADM-012 CA1), con la misma resolución de 5d-2 en lote.
> 5. **5e**: la regla efectiva en el marcaje, en dos PR.
>    - **5e-1** (#143; §7): `GetPunchContext` devuelve la regla efectiva con su versión, su origen y sus tres modalidades (RF-VER-010 CA3). Registra PRV-016.
>    - **5e-2** (#144; §8): `ChannelNotAllowed` en el `RecordPunch` provisional según la modalidad del día, con el `reason` de 07 §4 y el mensaje en la web, y las pruebas de RF-VER-010 CA1 y CA2. Registra RF-VER-010. `/me/punch-context` pasa a 5g, que es quien lo usa.
> 6. **5f** (#145; §9): asignaciones de horario a un grupo de políticas (RN-040), que BLK-F1-004 dejó rechazadas hasta este bloque: la API las acepta, el horario efectivo elige el grupo de mayor prioridad y la web ofrece el nivel. Actualiza los `SUPUESTO` de la 4d y la 4g en la nota de BLK-F1-004.
> 7. **5g**: la web, en dos PR o más.
>    - **5g-1** (#146; §10): `GET /me/punch-context` mínimo en TimeTracking (la modalidad del día y sus canales). Con él la página de marcaje sustituye el botón de un canal que la regla no permite por el aviso de dónde marcar (RF-VER-010 CA1, 09 F-02). También el MINOR de #145.
>    - **5g-2** (#147; §11): UX-096 parcial, las reglas de verificación en la web. La sección Políticas lista las reglas con lo que pide cada modalidad, y el formulario crea o cambia una regla con la reautenticación de 07 §2.2.
>    - **5g-3** (#148; §12): los grupos de políticas en la web, en una pestaña de Políticas: la lista, el alta y el cambio de nombre o de prioridad, con la confirmación "afecta a N" del cambio de prioridad (RF-ADM-012 CA1).
>    - **5g-4** (#149; §13): los miembros de un grupo en la web: quién está y desde qué día, el alta de un trabajador desde un día y el fin de una membresía en su último día.
>    - **5g-5** (este PR; §14): la política efectiva de un trabajador en la web: el valor de cada clave en un día y de dónde viene, con los empates y los valores de la organización que la ley reemplazó (RN-220, RF-ADM-012 CA2). También el MINOR de #149.
>    - **5g-6** y siguientes: el resto de UX-096 parcial, los valores de política con la confirmación "afecta a N" (`POST /policies/impact`). Espera una decisión sobre el catálogo de claves en la web (propuesta en "Cambios a docs propuestos").
>
> Fuera del bloque (10 BLK-F1-005): la acción `Block` ante una falla de verificación (D18, 03 C-02); los evaluadores concretos de cada método (BLK-F1-007, 010, 023 y 024); la membresía de grupos por regla (`Rule`), que 06 permite y este bloque no necesita.

## Decisiones del bloque

Valen para todas las partes; cada una se aplica en la parte que la usa.

- **Sin `Block`.** 06 ENT-VerificationRule (`FailureAction Flag|Block`), 05 y UX-096 lo permiten, pero D18, RF-VER-011 CA4 y la línea "No incluye" del bloque lo excluyen. Manda la decisión: `FailureAction` solo tiene `Flag`, y una regla con `failureAction` o `block` se rechaza (5a). Ver los cambios a docs propuestos.
- `SUPUESTO:` **`Team` va entre `WorkSite` y `PolicyGroup`.** RN-220 y 03 S-21 lo ponen ahí; 02 O-4 no lo nombra.
- `SUPUESTO:` **`Verification.rule_id` es una clave de la política de verificación.** No está en la tabla de 03 §12.3, pero 06 ENT-VerificationRule dice que la regla se asigna "como valor de política". Con eso, la regla de un trabajador hereda por RN-220 como cualquier otra clave, y una excepción por trabajador es un valor de nivel `Employee`.
- `SUPUESTO:` **La regla efectiva depende de la modalidad del día, que es de Scheduling.** Organization no consume Scheduling (05 §3.4). Por eso `GetPunchContext` (5e) devolverá la regla con sus tres modalidades y quien llama (TimeTracking, que sí consume los dos) elige la del día.
- `SUPUESTO:` **Los defaults de privacidad (PRV-016, PRV-037) son la regla por defecto del código, no una siembra por tenant.** No hay un servicio de alta de tenant que siembre políticas (el alta asistida de BLK-F1-002 crea el tenant y su primer `TenantAdmin`). Un tenant sin `Verification.rule_id` en ningún nivel usa `DefaultVerificationRule`, que es igual para todos. La parte de retención de PRV-037 (fotos) llega con la selfie (BLK-F1-023, D27).
- `SUPUESTO:` **Un permiso nuevo para la configuración estructural (5b a 5d).** 07 pone las rutas de políticas, reglas y grupos como ADM, y la matriz de 04 da a RH `Policy.Manage` sobre su alcance para horarios. Desde 5b: `Policy.Configure` (ADM) para reglas, grupos y valores, como `Employer.Manage` en BLK-F1-002; las reglas y los valores piden además reautenticación, como en 07 (§2.2: reglas de verificación, geocercas, retención). La lectura va con `Policy.View`. D27 le da a RH asignar el método alternativo a quien no quiere la foto, es decir, fijar `Verification.rule_id` de un trabajador de su alcance. Esa excepción llega con el método alternativo (BLK-F1-023): en 5d-1 todos los valores, también los de un trabajador, los escribe `Policy.Configure`.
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
| Permisos | `Policy.View`, `Policy.Configure`, `Organization.Manage` | El grupo se escribe con `Policy.Configure` (ADM) y se lee con `Policy.View`, como las reglas (ver los `SUPUESTO:` de abajo). Agregar y terminar miembros, y el impacto, piden `Policy.Configure`. La lista de miembros muestra trabajadores: pide `Organization.Manage` y solo enseña los de tu alcance, como los miembros de un equipo. |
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
- `SUPUESTO:` **El grupo se lee con `Policy.View`** (RH, ADM, AUD y soporte). 07 pone toda la fila de `/policy-groups` como ADM. RH y el auditor necesitan ver qué grupos existen y su prioridad para entender la política de un trabajador, como con las reglas (5b).
- `SUPUESTO:` **La lista de miembros pide `Organization.Manage`, no `Policy.View` ni ADM.** 07 la pone como ADM. Muestra nombres de trabajadores: RH los lee sobre su alcance, como los miembros de un equipo; el auditor y soporte leen el grupo, no a sus miembros.
- **El impacto no pide `Idempotency-Key`.** Es un `POST` que solo calcula y responde 200; 07 §1.4 pide la clave a los `POST` que crean (201/202). Cuenta los miembros en una fecha: con `Manual` es todo lo que cambia. El impacto de un valor (`/policies/impact`, con recálculos de periodos abiertos) llega con 5d.
- **Pendiente para 5e (de la revisión de #138):** la verificación de un marcaje debe guardar la `Version` de la regla junto con su `rule_id`, porque una regla es una fila que cambia.

### Trazabilidad (parte 5c)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012 (grupos con prioridad); 07 `/policy-groups` | `PolicyGroups`, `PolicyGroupEndpoints` | `StructureEndpointsPolicyGroupsTests.RF_ADM_012_an_administrator_writes_a_group_with_its_priority_and_human_resources_read_it`: alta, lectura de RH y 403 al escribir; forma (nombre, prioridad de 0 a 1000, `Rule` rechazado); cambio con If-Match; el mismo grupo no cambia el ETag; 412 y 428; nombre repetido sin distinguir mayúsculas (409); lista con cursor; 404; auditoría |
| RF-ADM-012 (miembros); D38 (varios a la vez) | `PolicyGroupMembers` | `RF_ADM_012_a_worker_is_in_several_groups_at_once_and_never_twice_in_the_same_one`: dos grupos a la vez; nunca dos veces en el mismo ni sobre su historia; antes del ingreso → 409; RH no escribe (403); lista por nombre con cursor, el auditor no la lee y RH con alcance de equipo solo ve a los suyos; 404; auditoría del trabajador |
| RF-ADM-012 CA1 ("afecta a 1,240") | `GetPolicyGroupImpactHandler` | `RF_ADM_012_CA1_the_impact_of_a_change_counts_the_members_in_force_on_its_day`: cinco fechas con miembros que entran, salen y se dan de baja; RH → 403; fecha inválida → 400; 404 |
| RF-ADM-015 (la baja cierra lo que vence) | `EndMembershipsAsync` | `RF_ADM_015_a_termination_ends_the_groups_of_the_worker_and_a_rehire_does_not_bring_them_back`. Desde 5d-1 (MINOR de #139) cubre también una membresía con fin posterior a la baja: termina el día siguiente al último día y su campo va en la entrada de la baja |
| SEC-028, SEC-029; SEC-003 | `Policy.Configure`, `Organization.Manage` | TST-050 (`Tst050Tests`, fixtures de las ocho operaciones y la lista de SEC-003) |

No registra RF en los gates: RF-ADM-012 completa CA2 con la política efectiva (5d).

## 4. Valores de política (parte 5d-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Tabla | `org.PolicyValue` (`Persistence/PolicyRecords.cs`, migración `PolicyValues`) | Las columnas de 06: `Policy` y `ScopeType` vc(16), `Key` vc(96), `ScopeId` uid?, `ValueJson`, `ValidFrom`, `ValidTo`, `ChangeReason` nvc(400) y `LegalWarningAcceptedByUserId`, más `[C]` y `RowVersion` para el ETag. Sus `CHECK`: la política y el nivel de 06, `ScopeId` nulo solo en `Tenant`, `ValidTo > ValidFrom` e `ISJSON(ValueJson, VALUE)` (un valor puede ser un número, `true` o `null`). Índices: la UQ de 06 `(TenantId, Policy, Key, ScopeType, ScopeId, ValidFrom)` INCLUDE `ValidTo`, sin filtro, para que también cuente `Tenant`; y una sola fila abierta por serie (índice único filtrado en `ValidTo IS NULL`). Es `ContentImmutable` en `db/security/table-classes.json`: solo cambian `ValidTo` y los sellos de cambio, con su disparador. |
| Endpoints | `Policies/PolicyValueEndpoints.cs` (grupo `API-Admin-Policies`) | `GET /policies` con `policy`, `key`, `scopeType`, `scopeId`, `date`, `limit` y `cursor`, por política, clave y primer día. `PUT /policies/{policy}/{key}` con `scopeType`, `scopeId`, `validFrom`, `value`, `changeReason` y `acceptLegalWarning`; responde el valor con su `ETag`. |
| Permisos | `Policy.View`, `Policy.Configure` | Leer pide `Policy.View`; escribir, `Policy.Configure` (ADM) con una autenticación de los últimos 10 minutos (`ReauthenticationRequired`, 401). Un valor de nivel `Employee` pide al trabajador en el alcance de quien escribe (403 si no); los demás niveles piden el tenant completo. La lista solo muestra los valores de los trabajadores del alcance de quien lee; los de los demás niveles son configuración y los ve todo `Policy.View`. Un `scopeId` de un trabajador fuera del alcance es 404, como uno que no existe (07 §2.2). |
| Comando | `Policies/PolicyValues.cs` (`SetPolicyValueHandler`) | Una serie es una clave en un nivel y un destino. Bajo el candado de la serie (`sp_getapplock`), el valor nuevo empieza después del primer día del último (409 `EffectiveDateConflict` si no) y el último termina el primer día del nuevo. La historia nunca se reescribe. |
| Validaciones | `PolicyValueRules`, `ValueErrorAsync` | La forma del valor la da el tipo de su clave (5a). Una mejora legal con un primer día sin versión de su clave en el catálogo (antes de la semilla) es 400 en `validFrom`: no hay ley contra la cual compararla. Con advertencia legal (`early_arrival_counts = false`, RN-071) pide `acceptLegalWarning`, y el valor guarda quién la aceptó. `Verification.rule_id` pide una regla que exista (404) y esté activa (400). Una mejora legal se compara con el parámetro vigente en su primer día (RN-221, `ILegalImprovements`): `LegalMinimumViolation` (422) o `RegulatoryParameterLocked` (403). Una clave fuera del catálogo y un destino que no es del tenant son 404. |
| Evento | `Organization.Contracts/IntegrationEvents/PolicyChangedV1.cs` | `PolicyChangedV1(PolicyValueId, Policy, ValidFrom, ScopeType, ScopeId)`, en el outbox de la misma transacción. Las enumeraciones son públicas y llevan su número fijo. Todavía no tiene consumidor: Attendance lo leerá para recalcular desde `ValidFrom`. Mientras tanto, Organization lo declara sin consumidor (ADR-IMP-008). |
| 428 | `ErrorType.PreconditionRequired`, `ProblemMapping` | Un tipo de error nuevo para la condición previa que falta cuando el endpoint no la exige siempre (`PreconditionRequired`, 428). `IfMatchMiddleware` sigue dando su 428 a los endpoints que la exigen siempre. |
| Auditoría | `OrganizationAudit.PolicyValue` | `PolicyChanged` por cada valor nuevo y `PolicyValueEnded` por el que cierra (`validTo`). `value` va como objeto. `changeReason` es texto libre, así que solo guarda que cambió y su huella. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | Las dos operaciones con `x-roles`, `x-permission`, `x-rf` y `x-sec`; el cliente de Orval regenerado. TST-050 las prueba, y las dos van en la lista de SEC-003. |
| MINOR de #139 | esta nota (§3) y `StructureEndpointsTests.PolicyGroups.cs` | Los dos `SUPUESTO:` de lectura de 5c y el cuarto grupo de la prueba de la baja. |

### Decisiones y `SUPUESTO:` (parte 5d-1)

- `SUPUESTO:` **El evento lleva `PolicyValueId`, no `key`.** 07 §5.2 da `policy`, `key`, `validFrom` y el alcance, pero la regla 7 de arquitectura no deja cadenas en un evento: `Policy` y `ScopeType` van como enumeraciones con número fijo, y quien necesite la clave la lee por `PolicyValueId` con la consulta de Organization.
- `SUPUESTO:` **`If-Match` solo cuando la serie ya tiene valores.** 07 marca el `PUT` con E. El primer valor de una serie no tiene nada que haber leído, así que va sin `If-Match`, y uno con etiqueta responde 412 porque no nombra nada. Los siguientes piden la ETag del último valor: 428 sin ella, 412 si cambió. El 428 sale del manejador con `ErrorType.PreconditionRequired`, porque el endpoint no la exige siempre.
- `SUPUESTO:` **Repetir exactamente el último valor no cambia nada.** Si coinciden el primer día, el valor, el motivo y la advertencia, el `PUT` responde ese valor con su ETag, sin escribir ni pedir `If-Match`. Es el reintento después de una respuesta perdida.
- `SUPUESTO:` **Un valor nuevo empieza después del primer día del último**, aunque sea una fecha pasada (RN-222 recalcula desde ahí). La historia nunca se reescribe: un día igual o anterior es 409.
- `SUPUESTO:` **5d-1 no quita valores.** No hay "volver a heredar": un nivel que ya tiene valor solo cambia a otro. Quitar un valor es un fin sin sucesor y llega cuando la UX-096 lo pida.
- `SUPUESTO:` **El motivo del cambio se audita como dato personal** (que cambió y su huella). Es texto libre que puede nombrar a alguien; queda completo en la tabla y en la respuesta para quien lee las políticas.
- `SUPUESTO:` **Los valores de un trabajador solo los ve quien lo alcanza; los de los demás niveles, todo `Policy.View`.** 07 da la lectura a RH y ADM. Como en las reglas (5b), el auditor y soporte también leen la configuración.
- **Escribir un valor pide reautenticación** (07 §2.2, `RequireRecentAuthentication`). Un valor cambia qué regla de verificación aplica (`Verification.rule_id`), la geocerca (`Verification.margin_m`) o los umbrales de revisión, con el mismo efecto que editar la regla; leerlos no la pide.
- `SUPUESTO:` **Los miembros de un grupo y la adscripción de un trabajador no piden reautenticación.** Cambian quién pertenece a un nivel, no la regla del nivel, y son operaciones diarias de RH y ADM (5c, BLK-F1-002).
- **Una mejora legal nunca se acepta sin comparar** (RN-221). Si el catálogo no tiene versión de la clave en el primer día del valor (antes de la semilla: 2026-01-01 para la jornada semanal, 2023-01-01 para las vacaciones), el valor es 400 en `validFrom`, porque quedaría abierto en los años que sí tienen ley.
- `SUPUESTO:` **Escribir un nivel que no es de un trabajador pide el tenant completo.** Un ADM con alcance de equipo solo fija valores de sus trabajadores. Escribir sobre un trabajador fuera del alcance es 403, como los demás comandos de trabajadores del módulo (`EmployeeRules.OutOfScope`, los miembros de grupo de 5c); leerlo con el filtro `scopeId` es 404.
- `SUPUESTO:` **Un solo índice hace de UQ y de IX de 06.** La UQ empieza por `(TenantId, Policy, Key)` e incluye `ValidTo`, así que resuelve por clave sin el IX aparte.
- `SUPUESTO:` **No se guarda la versión legal contra la que se validó.** 06 no tiene la columna; la versión vigente en `ValidFrom` sale del catálogo normativo, que es append-only.
- `SUPUESTO:` **Un `scopeId` sin `scopeType` en la lista se busca en todos los niveles**, como el filtro de las asignaciones de horario. Un destino que no existe es 404.
- `SUPUESTO:` **La lista va por política, clave, primer día e id** (cursor de 07 §1.5), así la historia de cada clave sale en el orden de sus días. El id solo no basta: SQL Server ordena un `uniqueidentifier` por sus últimos bytes, que en un UUIDv7 son aleatorios. 07 no da orden ni los filtros `key`, `limit` y `cursor`.
- **Organization referencia `Platform.Contracts`** para `ILegalImprovements` (05 §3.4 permite los contratos de Platform).
- **Pendiente para 5d-2:** la política efectiva nunca da menos que la ley de cada día. Una mejora válida en su `ValidFrom` puede quedar por debajo de una reforma posterior (44 h en 2026 y 40 h en 2030); en ese caso la resolución aplica la ley (RN-220, RN-221).

### Trazabilidad (parte 5d-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012; RN-222 (versión por vigencia); 07 `/policies` | `SetPolicyValueHandler`, `ListPolicyValuesHandler` | `StructureEndpointsPolicyValuesTests.RF_ADM_012_an_administrator_versions_a_value_of_a_key_at_a_level_and_its_history_is_never_rewritten`: forma, clave y destino inexistentes (404), RH sin escritura (403), primer valor sin If-Match, 412 con etiqueta en serie vacía, repetición idéntica, 428, 412, días que reescriben la historia (409), lista por nivel y por fecha, `scopeId` en todos los niveles, filtros inválidos, cursor, auditoría con huella del motivo y `PolicyChangedV1` |
| RF-ADM-012; 07 §2.3 (alcance) | `TargetErrorAsync`, `ListPolicyValuesHandler` | `RF_ADM_012_the_values_of_a_worker_are_only_for_whoever_reaches_the_worker`: RH de un equipo solo ve los valores de sus trabajadores y los de los demás niveles, y un trabajador fuera de su alcance es 404 en el filtro; un ADM de equipo solo escribe los de sus trabajadores |
| RN-221 (TST-079); RN-071 (advertencia); `Verification.rule_id` | `ValueErrorAsync`, `PolicyValueRules.Errors` | `RN_221_a_value_that_names_a_rule_or_improves_a_legal_parameter_is_checked_when_it_is_saved`: `acceptLegalWarning`; regla inexistente (404) e inactiva (400); 44 h en 2026 aceptadas y en 2030 `LegalMinimumViolation`; tabla de vacaciones con 10 días el primer año (422); un primer día antes del catálogo (400 en `validFrom`); un rechazo no publica eventos |
| SEC-028, SEC-029; SEC-003 | `Policy.Configure`, `Policy.View` | TST-050 (`Tst050Tests`, fixtures de las dos operaciones y la lista de SEC-003) |
| SEC-024; 07 §2.2 (reautenticación) | `RequireRecentAuthentication` en `Policies_Set` | `SEC_024_writing_a_value_of_a_policy_needs_an_authentication_of_the_last_ten_minutes_and_reading_it_does_not`: 11 minutos después de iniciar sesión, `PUT` de `Verification.rule_id` y de la tolerancia es 401 `ReauthenticationRequired` y no publica; `GET` sigue en 200 |
| 06 §5.1 (contenido inmutable); RN-222 | `org.PolicyValue` en `table-classes.json` | `A_value_of_a_policy_is_content_immutable_only_its_end_changes_and_it_is_never_deleted`: la aplicación solo cambia `ValidTo` (230 en otra columna, 229 al borrar) y ni el dueño de la base reescribe el contenido (51001) |
| 07 §1.6 (428) | `ErrorType.PreconditionRequired` | `ProblemCatalogTests`, `ProblemDetailsContractTests` |

No registra RF en los gates: RF-ADM-012 completa CA2 con la política efectiva (5d-2).

## 5. Política efectiva (parte 5d-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Endpoint | `Policies/PolicyValueEndpoints.cs` (grupo `API-Admin-Organization`) | `GET /employees/{employeeId}/effective-policy` con `date` (hoy si falta) y `policy` (solo sus claves). Responde cada clave del catálogo con `value`, `origin`, `scopeId`, `policyValueId`, `legalParameterId`, `ambiguous` y `supersededPolicyValueId`. |
| Consulta | `Policies/EffectivePolicies.cs` (`GetEffectivePolicyHandler`) | Lee dónde está el trabajador ese día: la razón social de la relación laboral vigente (alta y baja incluidas), el centro de la adscripción, sus equipos y sus grupos con su prioridad. Lee los valores vigentes de esos niveles y resuelve cada clave con `PolicyResolution` (5a) sobre el default de la plataforma o la ley. |
| Nunca menos que la ley | `GetEffectivePolicyHandler.ItemAsync` | Una mejora de un parámetro legal se compara otra vez con la ley del día (`ILegalImprovements`). Si una reforma posterior la dejó por debajo (44 h en 2026 y 40 h desde 2030), aplica la ley y `supersededPolicyValueId` dice qué valor reemplaza (RN-221). |
| Permisos | `Organization.Manage` (HR, ADM) | Como las demás rutas de un trabajador. Un trabajador fuera del alcance es 404, como uno que no existe (07 §1.3). |
| MINOR de #140 | `LegalImprovementKind.Shape`, `PolicyCatalog` | Una mejora numérica tiene un dominio propio antes de compararse con la ley: `weekly_max_ordinary_hours` es un entero de 1 a 168. 0, −5 y 0.001 son 400 en `value`. |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | La operación `EffectivePolicy_Get` con `x-roles`, `x-permission`, `x-rf` y `x-sec`; el cliente de Orval regenerado. TST-050 la prueba, y va en la lista de SEC-003. |

### Decisiones y `SUPUESTO:` (parte 5d-2)

- `SUPUESTO:` **Se lee con `Organization.Manage`, no con `Policy.View`.** 07 la pone entre las rutas de un trabajador ("HR, ADM"), y esas rutas se leen con `Organization.Manage` y el alcance de quien llama. El auditor y soporte, que sí leen `GET /policies`, no la ven.
- `SUPUESTO:` **Un trabajador fuera del alcance es 404** (07 §1.3), aunque las rutas hermanas de 2d (`GET /employees/{employeeId}` y sus adscripciones) responden 403. Alinearlas queda propuesto abajo; esta ruta ya sigue a 07.
- `SUPUESTO:` **Sin `date`, hoy en la zona de referencia** (Ciudad de México), como las vigencias de los roles y `/legal-parameters`.
- `SUPUESTO:` **Un día sin relación laboral o sin adscripción es 400 en `date`.** Antes del alta o después de la baja no hay razón social ni centro de los cuales heredar, y una política "de nadie" engañaría.
- `SUPUESTO:` **La respuesta trae todas las claves del catálogo**, también las que nadie fija (`origin = Default` o `Law`), en el orden del catálogo. Es la "vista de política efectiva" de RF-ADM-012: lo que aplica y de dónde viene.
- `SUPUESTO:` **`Verification.rule_id` sin valor es `null` con origen `Default`**: la regla por defecto de la plataforma (02 §4.1), que 5e resuelve en el marcaje.
- `SUPUESTO:` **Un día antes de la primera versión legal de una clave da `null` con origen `Law`.** Desde #140 ningún valor de una mejora puede empezar antes del catálogo, así que no hay valor del tenant que mostrar.
- **La ley gana sobre una mejora que una reforma dejó atrás**, y la respuesta lo explica: `origin = Law`, la versión legal que aplica (`legalParameterId`) y el valor reemplazado (`supersededPolicyValueId`). El valor del tenant no se toca: la historia sigue intacta y vuelve a aplicar si la ley cambia a su favor.
- `SUPUESTO:` **Las horas semanales de una mejora son enteras** (MINOR de #140), como las de la ley en el catálogo. Una empresa con 37.5 h tendría que pedir el cambio de dominio.
- **5d-3 lleva el impacto** (`POST /policies/impact`, RF-ADM-012 CA1; §6) con esta misma resolución.

### Trazabilidad (parte 5d-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012 CA2; RN-220; 07 `GET /employees/{employeeId}/effective-policy` | `GetEffectivePolicyHandler`, `PolicyResolution` | `StructureEndpointsEffectivePolicyTests.RF_ADM_012_the_effective_policy_of_a_worker_says_the_value_of_each_key_and_where_it_comes_from`: el grupo de mayor prioridad sobre centro, equipo y razón social; dos equipos y dos grupos de la misma prioridad marcados como ambiguos; el default, la ley con su versión y `rule_id` nulo; el valor del trabajador; el filtro `policy`; la ley de 2030 sobre la mejora de 44 h; un día sin relación laboral, fecha y política inválidas (400); un trabajador inexistente o fuera del alcance (404) y el auditor (403) |
| RN-221 (TST-079; MINOR de #140) | `LegalImprovementKind.Shape` | `RN_221_a_value_that_names_a_rule_or_improves_a_legal_parameter_is_checked_when_it_is_saved` (0, −5 y 0.001 horas son 400) y `PolicyCatalogTests.A_value_is_checked_against_the_kind_of_its_key` |
| SEC-029; SEC-003 | `Organization.Manage` | TST-050 (`Tst050Tests`, fixture de `EffectivePolicy_Get` y la lista de SEC-003) |

No registra RF en los gates: RF-ADM-012 completa CA1 con el impacto (5d-3).

## 6. Impacto de un valor (parte 5d-3)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Endpoint | `Policies/PolicyValueEndpoints.cs` (grupo `API-Admin-Policies`) | `POST /policies/impact` con `{policy, key, scopeType, scopeId, validFrom}`: la clave, el nivel y el primer día del `PUT /policies/{policy}/{key}` que guardaría el valor. Responde `employees`, `overridden` y `ambiguous` con la clave, el nivel y el día. |
| Consulta | `Policies/PolicyImpacts.cs` (`GetPolicyImpactHandler`) | Ubica ese día a los trabajadores que el nivel y su destino nombran. Resuelve la clave de cada uno con `PolicyResolution` (RN-220): entran los valores vigentes ese día más el nuevo, que reemplaza al de su mismo nivel y destino. Cuenta dónde ganaría el nuevo, dónde lo desplaza un valor más específico y dónde ganaría solo por el desempate. |
| Ubicación en lote | `Policies/PolicyPlacements.cs` | La razón social, el centro, los equipos y los grupos de muchos trabajadores en un día, en cuatro consultas, sin importar cuántos sean: los trabajadores van como subconsulta, nunca como una lista de ids. La política efectiva de 5d-2 usa la misma carga con un solo trabajador. |
| Alcance de un valor | `PolicyResolution.Reaches` | Si el nivel y el destino de un valor nombran al trabajador de una ubicación, sin ver su vigencia. Antes era privado de `Resolve`. |
| Permisos | `Policy.Configure` (ADM), como el `PUT` | El destino responde como en el `PUT`: 404 si no existe, 403 si es un trabajador fuera del alcance, y 403 en los demás niveles si quien llama no administra todo el tenant (`PolicyValueRules.TargetErrorAsync`, ahora compartido). |
| Contrato y cliente | `openapi/v1.json`, `packages/api-client` | La operación `Policies_Impact` con `x-roles`, `x-permission`, `x-rf` y `x-sec`; el cliente de Orval regenerado. TST-050 la prueba, y va en la lista de SEC-003 por el `scopeId` del cuerpo. |

### Decisiones y `SUPUESTO:` (parte 5d-3)

- `SUPUESTO:` **"Afecta a" cuenta a quienes el valor les aplicaría ese día** (`employees`). No cuenta a todos los que su nivel alcanza: un trabajador con un valor más específico no cambia, y se cuenta aparte en `overridden`. Así, en RF-ADM-012 CA1, "afecta a 1,240" dice cuántas personas cambian de política al guardar.
- `SUPUESTO:` **Solo se cuenta, nunca se dice quiénes.** La respuesta lleva números y ningún id de trabajador, como el impacto de un grupo (5c). Quien quiera los nombres consulta la política efectiva de cada uno.
- `SUPUESTO:` **El cuerpo no lleva el valor.** A quién alcanza un valor depende de su nivel, su destino y su día, no de lo que dice. Un valor por debajo de la ley lo rechaza el `PUT` (RN-221) y no llega a aplicar, así que el impacto no lo predice.
- **El valor que reemplaza en su mismo nivel y destino no cuenta como más específico.** Guardar cierra el anterior el primer día del nuevo (5d-1). Un trabajador cuya clave venía de ese valor pasa al nuevo y se cuenta en `employees`.
- `SUPUESTO:` **Se cuenta a quien tiene relación laboral y adscripción vigentes ese día**, como en la política efectiva. Antes del alta o después de la baja no hay ubicación de la cual heredar.
- `SUPUESTO:` **El impacto no predice el 409 ni el 412 del `PUT`.** Un `validFrom` anterior al valor vigente de la serie o una `If-Match` vieja se ven al guardar.
- `SUPUESTO:` **Pide `Policy.Configure` (ADM) sin reautenticación ni `Idempotency-Key`**: no guarda, no audita y no publica eventos, como el impacto de un grupo. 07 lo pone como "ADM" sin clave.
- **Sin "recálculos en periodos abiertos".** 07 los menciona, pero todavía no hay periodos de pago (RF-INT-001) ni cálculos que recalcular. La respuesta no inventa un número: el campo se agrega cuando existan los periodos.

### Trazabilidad (parte 5d-3)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012 CA1; RN-220; 07 `POST /policies/impact` | `GetPolicyImpactHandler`, `PolicyPlacements`, `PolicyResolution` | `StructureEndpointsPolicyImpactTests.RF_ADM_012_CA1_the_impact_of_a_value_counts_the_workers_it_would_apply_to_and_those_a_more_specific_value_keeps`. Cubre: la organización, con el valor que reemplaza; una clave sin valores; un día antes del alta; la razón social, el centro y el equipo; un grupo con el trabajador propio, un grupo de mayor prioridad y un empate de la misma prioridad; el valor de un trabajador; 400 por cuerpo vacío, clave, destino y fecha; 404 por destino inexistente o de otro nivel; 403 a RH y a un administrador de un equipo fuera de su alcance; que contar no guarda nada |
| RN-220 | `PolicyResolution.Reaches` | `PolicyResolutionTests.A_value_reaches_the_worker_its_level_and_target_name_whatever_its_period` |
| SEC-028; SEC-029; SEC-003 | `Policy.Configure`, `PolicyValueRules.TargetErrorAsync` | TST-050 (`Tst050Tests`, fixture de `Policies_Impact` y la lista de SEC-003) |

RF-ADM-012 completa CA1 y CA2 en la API. Sigue sin registrarse en los gates hasta 5g, que trae la confirmación de la UI ("afecta a 1,240" antes de guardar).

## 7. Regla efectiva en el contexto del marcaje (parte 5e-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Contrato | `Organization.Contracts/Verification/EffectiveVerificationRule.cs`, `PunchContext.VerificationRule` | La regla de un trabajador en un día: `RuleId` y `Version` de la regla del tenant (nulos para la regla por defecto), el nivel que la fija (`PolicyValueScope`, nulo para el default), su destino, `Ambiguous` y la definición con sus tres modalidades. |
| Resolución | `Policies/EffectiveVerificationRules.cs` | `Verification.rule_id` se resuelve por RN-220 como cualquier clave, con los valores vigentes ese día en los niveles del trabajador. Después lee la regla que nombra con su versión. Si ningún nivel la nombra, aplica `DefaultVerificationRule` (02 §4.1). |
| Contexto del marcaje | `OrganizationQueries.GetPunchContextAsync` | Con la razón social y el centro que ya leía en la zona del centro, agrega los equipos y grupos de ese día (`PolicyPlacements.WithMembershipsAsync`) y la regla de esa fecha. |
| Carga compartida | `Policies/PolicyPlacements.cs` | `CandidatesAsync` (antes privada de la política efectiva) lee los valores vigentes de una clave, de una política o de todas, en los niveles de una ubicación. Ahora la usan la política efectiva y la regla del marcaje. |
| Gates | `tools/gates/implemented-sec.txt` | Registra PRV-016 con su prueba. |

### Decisiones y `SUPUESTO:` (parte 5e-1)

- **El contexto lleva las tres modalidades** (decisión del bloque): Organization no consume Scheduling. TimeTracking elige la del día en 5e-2.
- `SUPUESTO:` **La versión es la de la regla al leerla.** Una regla es una fila cuya `Version` sube con cada cambio (5b), así que el siguiente marcaje lee la nueva. Guardar `RuleId` y `Version` en el marcaje toca a BLK-F1-006, que registra la verificación (06 ENT-Punch todavía no tiene esas columnas; queda propuesto abajo).
- `SUPUESTO:` **Un valor que nombra una regla inexistente, o una regla que ya no se lee, es una excepción, no el default.** No puede pasar: el valor se guarda con una regla existente y activa (5d-1), una regla no se borra y su expresión se valida al guardarla (5b). Tomar el default en silencio aflojaría la verificación que el tenant configuró.
- `SUPUESTO:` **`Verification.rule_id` no se puede poner en nulo para volver al default.** El catálogo pide un id de regla; para quitar una regla a un nivel hay que nombrar otra. Si hace falta "volver al default", es un cambio del catálogo (propuesto abajo).
- `SUPUESTO:` **El marcaje hace cuatro consultas más**: equipos, grupos, valores de la clave y la regla. Son pequeñas y por índice. Si RNF lo pide, se cachean con BLK-F1-006.
- **RF-VER-010 CA3 ("ve la regla y su origen") se cumple con la política efectiva** de 5d-2 (`Verification.rule_id` con `origin` y `scopeId`) y con el contexto del marcaje. 07 no tiene una ruta aparte de "regla efectiva".
- **RF-VER-010 todavía no se registra en los gates**: CA1 y CA2 llegan con 5e-2.

### Trazabilidad (parte 5e-1)

| Requisito | Código | Prueba |
|---|---|---|
| PRV-016; PRV-037 (sin foto ni biometría) | `DefaultVerificationRule`, `EffectiveVerificationRules` | `StructureEndpointsEffectiveRuleTests.PRV_016_a_new_remote_worker_without_a_rule_of_the_tenant_gets_the_rule_by_default_which_captures_no_coordinates`: un trabajador nuevo con modalidad remota recibe la regla por defecto. En remoto pide web o app sin método ni ubicación, y ninguna modalidad pide foto ni biometría |
| RF-VER-010 CA3; RN-220 | `EffectiveVerificationRules`, `OrganizationQueries.GetPunchContextAsync` | `StructureEndpointsEffectiveRuleTests.RF_VER_010_CA3_the_effective_rule_of_a_worker_is_the_one_of_the_most_specific_level_with_its_version_and_its_origin`. Cubre la regla del grupo Vendedores con su versión y su origen, igual en la política efectiva; el default antes del valor y para quien no está en el grupo; la versión 2 tras editar la regla; y la regla propia del trabajador sobre la del grupo |

## 8. El canal del marcaje según la modalidad del día (parte 5e-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Canal del día | `TimeTracking/Punches/RecordPunch.cs` | Tras el contexto del marcaje (5e-1), lee la modalidad del día en Scheduling (`ISchedulingQueries.GetDayContextAsync`, 05 §7.1 paso 4) y mira si la regla de esa modalidad ofrece la web. Si no, responde `409 PunchNotRecorded` con `reason` `ChannelNotAllowed` y no registra nada. El texto dice dónde se marca: "Tu marcaje no se registró: en tu centro se marca en el kiosco, no desde la web." |
| Motivo del error | `SharedKernel/Error.cs` (`Reason`, `WithReason`), `Api/Problems/ProblemMapping.cs` | Un error puede llevar un motivo estable en PascalCase, que el host devuelve como la extensión `reason` (07 §4). `InactiveEmployment` lo usa también: la relación laboral no vigente ya lleva su motivo. |
| Referencia | `Jornada.Modules.TimeTracking.csproj` | TimeTracking consume `Scheduling.Contracts`, que 05 §3.4 permite (`SCH → TT`) y la lista de contratos de las pruebas de arquitectura ya tenía. |
| Web | `api-client` (`ApiProblem.reason`), `PunchPanel.tsx`, `es-MX.ts` | Con `ChannelNotAllowed` el panel muestra el texto de la API (dónde marcar) en lugar de "Tu cuenta no está activa", que queda para `InactiveEmployment` o un 409 sin motivo. |
| Siembras de prueba | `ApiServer.HireAsync`, `WorkerPersonAsync`, `Jornada.E2E.Seed` | Los trabajadores que marcan por web en las pruebas son remotos desde su alta: la regla por defecto solo ofrece la web en remoto (02 §4.1). |
| Gates | `tools/gates/implemented-rf.txt` | Registra RF-VER-010 con sus tres CA. |

### Decisiones y `SUPUESTO:` (parte 5e-2)

- **El servidor rechaza el canal aunque la UI no ofrezca el botón** (invariante 1 de CLAUDE.md: la UI nunca es barrera). RN-141 dice "la UI no ofrece el botón (no hay intento)", y 06 y 07 cuentan `ChannelNotAllowed` como intento atribuible (`PunchAttempt.Reason`). El rechazo del servidor cubre un cliente viejo o una llamada directa.
- `SUPUESTO:` **Sin `attemptId`**: igual que `InactiveEmployment` desde BLK-F1-002, el intento no se guarda todavía; `time.PunchAttempt` llega con BLK-F1-006, que agrega la extensión.
- **Un reintento de un marcaje ya registrado devuelve el original** aunque la regla haya cambiado después (RN-023): la búsqueda por `clientPunchId` va antes del canal, como antes de la relación laboral.
- `SUPUESTO:` **El día de la modalidad es la fecha del marcaje en la zona del centro**, la misma del contexto del marcaje. El día laboral de un turno que cruza la medianoche (RN-004) llega con Attendance.
- `SUPUESTO:` **Un trabajador ubicado en Organization y no en Scheduling no marca** (`InactiveEmployment`). No puede pasar: los dos leen la misma relación laboral y adscripción.
- `SUPUESTO:` **El texto nombra la modalidad y los canales de la regla**: "en tu centro", "en teletrabajo" o "en campo", y "desde la app", "en el kiosco" o los dos con "o". 09 F-02 solo da el ejemplo del centro ("En tu centro se registra en el kiosco de la entrada"). La regla siempre tiene un canal por modalidad (5b), así que siempre hay a dónde ir.
- `SUPUESTO:` **La web muestra el texto de la API** (es-MX, sin datos del trabajador, 07 §1.9) y solo usa el suyo si falta. Sustituir el botón antes del toque llega con 5g (`/me/punch-context`).
- **RF-VER-010 se registra ahora**: CA1 (el operador de Planta no marca por web, sí el de la oficina con la regla del tenant), CA2 (el lunes remoto sí, el martes presencial no) y CA3 (5e-1) tienen prueba. 5g mejora CA1 en la UI.

### Trazabilidad (parte 5e-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-010 CA1; RN-141; 07 §4 `PunchNotRecorded` | `RecordPunchHandler`, `Error.WithReason`, `ProblemMapping` | `StructureEndpointsPunchChannelTests.RF_VER_010_CA1_with_the_web_allowed_by_the_tenant_an_operator_of_a_plant_that_punches_only_at_the_kiosk_cannot_punch_from_the_web`. Cubre el operador de Planta (409, `ChannelNotAllowed`, el texto del kiosco, nada guardado), el de la oficina con la regla del tenant (201) y la regla por defecto antes de los valores ("desde la app") |
| RF-VER-010 CA2; RN-140 | `RecordPunchHandler` con `ISchedulingQueries` | `StructureEndpointsPunchChannelTests.RF_VER_010_CA2_a_hybrid_worker_punches_from_the_web_on_the_remote_Monday_and_not_on_the_on_site_Tuesday` |
| RF-MAR-001 CA3; RF-ADM-015 CA1 (motivo) | `RecordPunchHandler.NotRecorded` | Las pruebas de `StructureEndpointsTests.PunchContext` comprueban `reason` `InactiveEmployment` |
| 07 §4 `reason` | `Error.Reason`, `ProblemMapping.CreateProblem` | `ErrorTests.An_error_carries_a_stable_reason_only_when_it_is_given_one`, `ErrorTests.A_reason_that_is_not_pascal_case_is_rejected`, `ProblemCatalogTests.The_reason_of_an_error_becomes_the_extension_reason_and_an_error_without_one_has_none` |
| RF-VER-010 CA1 (web); 09 F-02 | `ApiProblem.reason`, `PunchPanel` | `web.test.ts` "reads the reason of a code that has several", `PunchPanel.test.tsx` "a worker whose rule does not offer the browser today is told where to punch…" |

## 9. Asignaciones de horario a grupos de políticas (parte 5f)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Ubicación del trabajador | `Organization.Contracts/EmployeePlacements.cs`, `Employees/OrganizationQueries.cs` | `GetEmployeePlacementsAsync` devuelve también las membresías de grupos de políticas con su vigencia y la prioridad del grupo (`PolicyGroupPeriod`, `PolicyGroupsOn`). `PolicyGroupExistsAsync` dice si un grupo es del tenant. |
| Destino de una asignación | `Scheduling/Assignments/ScheduleAssignments.cs` | `POST /schedule-assignments` acepta `targetType` `PolicyGroup` con su grupo (400 sin él, 404 si no es un grupo del tenant). La lista filtra por grupo, también por su id sin nivel. El candado y el traslape son los de cualquier destino: un grupo tiene una asignación vigente por día. |
| Precedencia (RN-040 paso 2) | `Scheduling/Domain/AssignmentPrecedence.cs` | `Employee > PolicyGroup > Team > WorkSite > Employer > Tenant`. Entre las asignaciones de varios grupos del trabajador gana el grupo de mayor prioridad y, con la misma prioridad, el de menor id, marcado como ambiguo (RN-220). `ChosenAssignment.AmbiguousTeams` pasa a `Ambiguous`, igual que `ScheduleAssignmentOfDay` en el contrato de Scheduling. |
| Horario efectivo | `Scheduling/Schedules/EffectiveSchedules.cs` | Lee las asignaciones de los grupos del trabajador vigentes en cada día, junto con las de sus equipos, centro, razón social y la organización. |
| Web (UX-095) | `apps/web/src/pages/schedules/targets.ts`, `NewAssignmentPage.tsx` | "Grupo de políticas" entre "Equipo" y "Trabajador" al asignar, con los grupos activos de `GET /policy-groups`; la lista nombra el grupo de una asignación. |

### Decisiones y `SUPUESTO:` (parte 5f)

- **La prioridad solo ordena a los grupos que tienen asignación**: un grupo de mayor prioridad sin horario no le quita el día a otro que sí lo tiene. RN-040 dice "`PolicyGroup` (mayor prioridad)" entre las asignaciones vigentes, igual que RN-220 resuelve por clave.
- **Empate de prioridad: el grupo de menor id y el día marcado como ambiguo**, como RN-220 con los valores de política. La misma marca sirve para el empate entre equipos de la 4d-2, así que el campo se llama `Ambiguous`.
- `SUPUESTO:` **La prioridad de cada día es la actual del grupo.** 06 guarda la prioridad sin historial, igual que la usa la política efectiva (5d-2). Cambiar la prioridad cambia el horario de los días pasados que aún se recalculen.
- `SUPUESTO:` **Un grupo inactivo o sin miembros se puede nombrar**, como un equipo inactivo (4d-1): la asignación nombra el destino, y el horario efectivo solo alcanza a quien es miembro ese día. 5c no desactiva grupos.
- **Entrar o salir de un grupo cambia el horario efectivo desde ese día** sin evento de Scheduling: no hay recálculo todavía (RN-223 llega con Attendance). El evento de una asignación (`ScheduleAssignmentChangedV1`) ya traía `PolicyGroup` desde la 4d-1.
- **La web lee los grupos con `Policy.View`**, el permiso con que se leen las asignaciones. Quien no lo tiene ve el nivel sin el nombre, como con los demás destinos.

### Trazabilidad (parte 5f)

| Requisito | Código | Prueba |
|---|---|---|
| RN-040 paso 2 (`PolicyGroup` mayor prioridad); RN-220 (empate) | `AssignmentPrecedence.Choose` | `AssignmentPrecedenceTests`: `RN_040_the_worker_wins_over_the_group_the_group_over_the_team_…`, `RN_040_among_the_assignments_of_several_groups_the_highest_priority_wins_whatever_started_last_and_a_tie_goes_to_the_lowest_group_id_flagged`, `Only_the_assignments_of_the_worker_their_groups_teams_work_site_and_employer_of_that_day_apply` |
| RN-040 con Organization y SQL; "Terminado cuando": conflictos entre dos grupos resueltos por prioridad | `EffectiveSchedules`, `OrganizationQueries.GetEmployeePlacementsAsync` | `EffectiveScheduleTests.RN_040_a_group_of_policies_wins_over_the_teams_and_among_the_groups_of_the_worker_with_an_assignment_the_highest_priority_wins`: grupos y miembros por la API, la prioridad sobre el equipo y sobre el grupo más antiguo, un grupo sin horario que no cuenta, el empate marcado, la salida de un grupo y el trabajador sobre el grupo |
| RF-TUR-010 (nivel grupo); 07 `/schedule-assignments` | `AssignmentRules`, `CreateScheduleAssignmentHandler`, `ListScheduleAssignmentsHandler` | `ScheduleAssignmentEndpointsTests`: la asignación a un grupo con su evento y sus filtros; 400 sin grupo y 404 con un id que no es grupo; el grupo de otro tenant no existe. `AssignmentRulesTests` con `PolicyGroup` entre los niveles |
| UX-095 (nivel grupo) | `targets.ts`, `NewAssignmentPage` | `Assignments.test.tsx` "assigns a template to an active group of policies and names it in the list (BLK-F1-005)" |

No registra requisitos en los gates: RF-TUR-010 espera la asignación masiva (CA1) y los periodos cerrados (CA2).

## 10. Dónde marca hoy el trabajador (parte 5g-1)

| Pieza | Dónde | Qué hace |
|---|---|---|
| El día del marcaje | `TimeTracking/Punches/PunchDays.cs` | Lee el contexto de Organization en un instante, la modalidad de esa fecha en Scheduling y los canales de la regla en esa modalidad, una vez cada uno y en el orden de 06. `RecordPunch` (5e-2) y el contexto nuevo lo leen igual, así que la página no ofrece un botón que el servidor luego rechace por el canal. |
| `GET /me/punch-context` | `TimeTracking/Punches/GetMyPunchContext.cs`, `PunchEndpoints.cs`, `PunchContracts.cs` (`MyPunchContext`) | Con `Punch.ViewOwn` (el permiso de API-Me) responde `status` `Active`, el instante del servidor, la fecha en la zona del centro, la zona, la modalidad del día (`OnSite`, `Remote`, `Field`) y sus canales. Sin expediente vinculado o sin relación laboral vigente responde `status` `InactiveEmployment` sin día. |
| Web | `PunchPanel.tsx`, `es-MX.ts` (`whereToPunch`, `channel`) | Si la regla de hoy no ofrece la web, el panel no muestra botones y dice dónde marcar: "En tu centro se marca en el kiosco, no desde la web." Vuelve a leer el contexto al regresar a la página, cada 5 minutos mientras está a la vista y tras un rechazo `ChannelNotAllowed`. |
| MINOR de #145 | `AssignmentPrecedenceTests`, `EffectiveScheduleTests` | El empate de prioridad entre dos grupos con los datos al revés: el grupo de menor id tiene la asignación más antigua y de mayor id, y aun así gana. |

### Decisiones y `SUPUESTO:` (parte 5g-1)

- `SUPUESTO:` **El contexto trae solo lo que usa la web.** 07 no da esquema para `/me/punch-context`, y su fila pide también los métodos de la regla por tipo, las geocercas, el horario de hoy y mañana, la ventana offline, el umbral de reloj y la siguiente acción. Esos llegan con la app (BLK-F1-012, que implementa el endpoint según 10). Agregarlos después no rompe a la web.
- **Un día que no se puede leer no es un error.** Responde 200 con `InactiveEmployment`, el mismo motivo de 07 §4, en lugar de 404 o 409, porque la persona sí tiene sesión y se le pregunta por su día. Una persona sin expediente (un administrador) recibe lo mismo.
- **La cuenta no activa conserva el botón.** RF-MAR-001 CA3 pide guardar el intento (`PunchAttempt`, BLK-F1-006) cuando quien no tiene relación vigente intenta marcar, y un botón oculto no lo dejaría. RF-VER-011 solo quita el botón para el canal no permitido ("no hay intento").
- **Solo una respuesta del contexto quita los botones.** Mientras carga, si falla o si la persona no está activa, los botones se quedan y decide el servidor (invariante 1 de CLAUDE.md). Mientras carga, los botones están deshabilitados, como cuando se lee el estado del día.
- **Un marcaje perdido conserva su botón** aunque la regla de hoy ya no ofrezca la web: reenviar el mismo cuerpo siempre es seguro (RN-023), y el servidor devuelve el original si había llegado.
- `SUPUESTO:` **La web arma el texto con sus claves** (la modalidad y cada canal unidos con "o", `Intl.ListFormat` es-MX) y no con el `detail` de la API: el contexto trae códigos, no textos. Es el mismo texto que el rechazo de 5e-2 sin "Tu marcaje no se registró:".
- **El contexto se vuelve a leer al regresar a la página, cada 5 minutos mientras está a la vista y tras un rechazo del canal** (MAJOR de #146). La app desactiva la relectura al enfocar para las demás consultas; esta la pide (`refetchOnWindowFocus: 'always'`, `refetchInterval`). Así, una página abierta desde otro día, o desde antes de un cambio de la regla, no esconde un marcaje que la regla de hoy permite. `SUPUESTO:` 5 minutos (`CONTEXT_REFRESH_MS`); el servidor decide siempre con el día del marcaje.
- **El permiso es `Punch.ViewOwn`** y no `Punch.Record`: es una lectura de API-Me ("EMP" en 07), y `Punch.Record` incluye al kiosco, que no tiene día propio.

### Trazabilidad (parte 5g-1)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-010 CA1 y CA2 antes del toque; RN-141 | `PunchDays`, `GetMyPunchContextHandler` | `StructureEndpointsPunchChannelTests.RF_VER_010_CA1_…` y `RF_VER_010_CA2_…` comprueban el contexto de cada persona y día junto con su marcaje: el operador de Planta (`OnSite`, `Kiosk`), el de la oficina (`App`, `Web`), la regla por defecto (`App`), el lunes remoto y el martes presencial |
| RF-ADM-015 CA1, RF-MAR-001 CA3 (contexto) | `GetMyPunchContextHandler` | `StructureEndpointsPunchContextTests.RF_ADM_015_CA1_after_a_termination_effective_on_the_15th_the_punch_of_the_16th_is_not_recorded`: activo el último día, con la fecha y la zona del centro; `InactiveEmployment` sin día al día siguiente y para una persona sin expediente |
| SEC-002, SEC-003, SEC-028 (TST-050) | `Me_GetPunchContext` | `Tst050Tests` con la operación en `OperationFixtures` |
| RF-VER-011 ("un canal no permitido no ofrece el botón"), 09 F-02 | `PunchPanel` | `PunchPanel.test.tsx`: "offers no button when the rule of the day does not offer the browser…", "names the other channels of the work mode of the day…", "keeps the button when…" (contexto con error y cuenta no activa), "after a refusal of the channel reads the rule of the day again…", "a lost punch keeps its button even when the rule of the day no longer offers the browser…" |
| RN-040, RN-220 (MINOR de #145) | `AssignmentPrecedence.ByPriority` | `AssignmentPrecedenceTests.RN_040_among_the_assignments_of_several_groups_…` (caso invertido) y `EffectiveScheduleTests.RN_040_a_group_of_policies_…` (la asignación del grupo de menor id, más antigua y creada al último) |

No registra requisitos nuevos en los gates: RF-VER-010 ya está registrado (5e-2) y la operación nueva lo declara en `x-rf`.

## 11. Reglas de verificación en la web (parte 5g-2)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Menú y lista | `menu.ts`, `policies/VerificationRulesPage.tsx` | "Políticas" aparece para quien tiene `Policy.View`, como Horarios. Lista las reglas por nombre con su versión y, en cada modalidad, sus canales y sus métodos ("QR del kiosco o Ubicación en la zona del centro y Foto de evidencia"). Sin reglas, explica que todos usan la regla por defecto. Con `Policy.Configure` ofrece "Nueva regla" y "Editar". |
| Formulario | `policies/VerificationRuleFormPage.tsx`, `policies/rule.ts` | El nombre y, por modalidad, los canales (App, Kiosco, Web) y las filas de métodos: basta uno de cada fila ("o") y se piden todas las filas ("y"), hasta 5. Una regla nueva empieza como la regla por defecto de 02 §4.1. Antes de enviar comprueba que cada modalidad tenga un canal y cada fila un método. Los errores de la API van al nombre, a su modalidad o debajo del formulario. Crea con `Idempotency-Key` y cambia con `If-Match`. |
| Reautenticación | `browser.ts` (`reauthenticateUrl`), `session.tsx` (`useRecentAuthentication`), `clock.ts` de `@jornada/api-client` (`serverNow`) | Sin una autenticación reciente (`reauthValidUntil` de la sesión, 05 §8.3), la página pide confirmar la identidad antes del formulario y luego regresa a él. La vigencia se compara con la hora del servidor (el header `Date` de las respuestas de la API), no con el reloj del equipo. Si vence a media captura, el 401 de la API lo dice y ofrece confirmarla de nuevo. |

### Decisiones y `SUPUESTO:` (parte 5g-2)

- `SUPUESTO:` **Las variantes por tipo de marcaje todavía no se editan.** La regla las admite (`ClockIn`, …) y la API las valida, pero la web solo edita la exigencia por defecto de cada modalidad. Las variantes que traiga una regla se conservan al guardar, y la página avisa que existen. UX-096 no las detalla; su editor llega cuando el dueño lo pida.
- **No se elige la acción ante un fallo:** siempre es `Flag` (D18, RF-VER-011 CA4), aunque UX-096 ofrece "Bloquear" por método (ya está propuesto quitarlo). El formulario no la envía y lo explica en un texto.
- **El "requisito de ubicación" de UX-096 sale de los métodos**, como en 5a: zona del centro con `Geofence`, libre con `FreeLocation`, ninguno sin ellos. No es un campo aparte. La ventana offline y los dispositivos por trabajador no son parte de la regla; llegan con su clave cuando exista en el catálogo.
- **La identidad se confirma antes de capturar, no al guardar**, porque el regreso del inicio de sesión recarga la página y perdería lo capturado. `SUPUESTO:` la sesión dice hasta cuándo vale la confirmación (`reauthValidUntil`). Si vence a media captura, el 401 lo dice. Guardar el borrador para ese caso (09 §2.5) queda pendiente.
- **La vigencia de la confirmación se mide con el reloj del servidor.** `reauthValidUntil` es una hora del servidor; un equipo con el reloj adelantado más de 10 minutos la vería vencida al regresar de confirmar y pediría confirmar sin fin. La web guarda el desfase del header `Date` de cada respuesta de la API (segundos enteros, suficiente para una ventana de 10 minutos) y, si una respuesta no lo trae, usa el reloj del equipo. La API sigue decidiendo con su 401.
- **No se sobrescribe el cambio de otra persona.** El 412 avisa que alguien cambió la regla y ofrece abrir la versión actual, que reinicia el formulario (su clave es el ETag).
- **La web no es barrera.** El menú, la lista y el formulario siguen a `Policy.View` y `Policy.Configure`, pero decide la API (invariante 1). Al leer una regla se descarta un canal o método que la web no conoce; la API tampoco los acepta (fase 2, 5b).
- `SUPUESTO:` **"Políticas" es la sección de UX-096** en Configuración (09 §3.5). Por ahora muestra las reglas; los grupos y los valores llegan a la misma sección en las partes siguientes.

### Trazabilidad (parte 5g-2)

| Requisito | Código | Prueba |
|---|---|---|
| RF-VER-010 (ADM define la regla por modalidad y canal), RN-141 | `VerificationRulesPage`, `VerificationRuleFormPage`, `rule.ts` | `VerificationRules.test.tsx`: "lists each rule with its channels and its methods in each mode…", "creates a rule from the rule by default with its key…", "changes a rule with its ETag and keeps its variants by type of punch…", "refuses a mode without channels and a row without a method…", "asks for at most five rows in a mode…"; `rule.test.ts` |
| RF-VER-011 CA4 (ninguna acción rechaza el marcaje) | `RuleForm` | "creates a rule from the rule by default…" (el borrador sin `failureAction`) |
| 07 §2.2 y 05 §8.3 (`x-reauth`) | `ReauthNotice`, `useRecentAuthentication`, `serverNow` | "asks to confirm the identity before the form when the authentication is not recent…", "asks to confirm the identity again when it expired while the person wrote (401)", "compares how long the authentication counts as recent with the clock of the server, not with a device ahead of it", "asks to confirm the identity when the server says it expired, though the device is behind"; `clock.test.ts` |
| 07 §1.4 y §1.6 (`Idempotency-Key`, `If-Match`), 07 §4 | `RuleForm` | "creates a rule… with its key", "says that someone else changed the rule in between (412)…", "puts a name already taken on the name", "shows each error of the API on its mode, or under the form", "says a rule that does not exist…" |
| La UI no es barrera (permisos de 07) | `menu.ts`, rutas con `RequirePermission` | "never shows them, nor their page, to whoever does not", "never opens the form to whoever only reads them", "lists each rule… without the writes to whoever only reads" |

No registra requisitos nuevos en los gates: son pruebas de la web y RF-VER-010 ya está registrado.

## 12. Grupos de políticas en la web (parte 5g-3)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Pestañas | `policies/PoliciesTabs.tsx` | Políticas tiene dos secciones: "Reglas de verificación" y "Grupos", como Horarios. |
| Lista | `policies/PolicyGroupsPage.tsx` | Los grupos por nombre con su prioridad, cómo se agregan sus miembros ("Uno por uno") y su estado. Con `Policy.Configure` ofrece "Nuevo grupo" y "Editar". Sin grupos, explica de dónde toma cada trabajador sus valores. |
| Formulario | `policies/PolicyGroupFormPage.tsx` | El nombre (1 a 200) y la prioridad (0 a 1000). Crea con `Idempotency-Key` y cambia con `If-Match`. Un cambio de nombre se guarda de inmediato. Un cambio de prioridad primero pregunta a `POST /policy-groups/{id}/impact` cuántos miembros tiene el grupo hoy, muestra "Este cambio afecta a 1,240 trabajadores" y solo guarda al confirmar (RF-ADM-012 CA1). |

### Decisiones y `SUPUESTO:` (parte 5g-3)

- **Solo el cambio de prioridad pide confirmación.** Cambia qué grupo gana para cada miembro (RN-220). El nombre no cambia ningún valor, y un grupo nuevo todavía no tiene miembros.
- `SUPUESTO:` **"Hoy" es el día del reloj del servidor en la zona del navegador.** La prioridad no tiene vigencia (06 no la versiona, propuesta de 5f), así que el cambio aplica desde hoy y el impacto se pregunta para hoy. La hora sale del encabezado `Date` de la API (`serverNow`, 5g-2), no del reloj del equipo, que puede estar adelantado o atrasado.
- **La confirmación es sobre lo que se preguntó.** Si la persona cambia el formulario después de ver el número, la confirmación desaparece y hay que volver a guardar, como las advertencias de los horarios (4g).
- **No se sobrescribe el cambio de otra persona.** El 412 ofrece abrir la versión actual, como en las reglas (5g-2).
- `SUPUESTO:` **El modo de membresía no se elige.** La API solo admite `Manual` ("los miembros se agregan uno por uno"); el formulario no lo envía.
- **Los miembros están en la parte siguiente** (5g-4, §13). Su lectura pide `Organization.Manage`, no `Policy.View`.

### Trazabilidad (parte 5g-3)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012 (grupos con prioridad), RN-220 | `PolicyGroupsPage`, `PolicyGroupFormPage` | `PolicyGroups.test.tsx`: "opens from the tab of Políticas and lists each group with its priority…", "creates a group with its key…", "refuses the priority … before asking the API", "saves a change of name at once, with its ETag…" |
| RF-ADM-012 CA1 ("afecta a 1,240 trabajadores" y la confirmación) | `GroupForm` | "says whom a change of priority reaches today and saves it only when confirmed (RF-ADM-012 CA1)", "does not keep a confirmation about a priority the person changed again", "says that a group without members today reaches nobody yet" |
| 07 §1.4, §1.6 y §4 | `GroupForm` | "says that someone else changed the group in between (412)…", "puts a name already taken on the name, and the errors of the API on their fields", "says a group that does not exist…" |
| Los permisos de 07 (la UI no es barrera) | rutas con `RequirePermission` | "never opens the groups to whoever does not read the policies…", "never opens the form of a group to whoever only reads them", "…without the writes to whoever only reads" |

No registra requisitos nuevos en los gates: son pruebas de la web.

## 13. Miembros de un grupo en la web (parte 5g-4)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Enlace | `policies/PolicyGroupsPage.tsx` | Con `Organization.Manage`, cada grupo tiene "Miembros". La columna del modo pasa a llamarse "Membresía". |
| Lista | `policies/PolicyGroupMembersPage.tsx` | Las membresías del grupo por nombre (07: `GET /policy-groups/{id}/members`, con las terminadas), con su primer día, su último día ("Sin fin" si no tiene) y su estado de hoy: "Por empezar", "Vigente" o "Terminada". Con `Policy.Configure` ofrece "Agregar trabajador" (si el grupo está activo) y "Terminar" en las membresías sin fin. Solo aparecen los trabajadores del alcance de la persona. |
| Alta | `policies/AddPolicyGroupMemberPage.tsx` | Busca al trabajador por nombre o número, como las asignaciones de horario: solo los resúmenes de `GET /employees` con `status=Active`. El primer día es hoy salvo que la persona elija otro. Envía `POST /policy-groups/{id}/members` con `Idempotency-Key`. |
| Fin | `policies/EndPolicyGroupMemberPage.tsx` | La persona elige el último día en el grupo y la API recibe el primer día fuera (`validTo`), como el fin de una asignación. La membresía vigente se busca en la lista del grupo, página por página, porque la API no lee una sola. |
| Lectura del grupo | `policies/group.ts` | `usePolicyGroup`, `serverToday` (el día del reloj del servidor, como el impacto de la 5g-3) y las rutas, compartidos por el formulario del grupo y las páginas de miembros. |
| Páginas | `schedules/paging.ts` | `usePages` pide la página siguiente aunque la anterior haya llegado tan rápido que ningún render la vio en camino (la cantidad de páginas leídas está entre sus dependencias). |

### Decisiones y `SUPUESTO:` (parte 5g-4)

- **Leer los miembros pide `Organization.Manage` además de `Policy.View`**, porque son trabajadores (07). Agregar o terminar pide `Policy.Configure` y `Organization.Manage`, porque la búsqueda lee la lista de trabajadores. La API decide con su alcance: un trabajador fuera de él es un 403 que la página explica.
- **Agregar o terminar una membresía no pide confirmación "afecta a N".** Afecta a un solo trabajador, y la página dice a quién y desde qué día.
- `SUPUESTO:` **El estado de una membresía y el primer día por defecto usan el día del reloj del servidor**, igual que el "hoy" del impacto (5g-3), nunca el reloj del equipo. La API no da un estado.
- **El último día se elige y la API recibe el día siguiente**, como en el fin de una asignación (4g). El mínimo es el primer día de la membresía; la API responde 409 `EffectiveDateConflict` si no se cumple.
- **Los rechazos de la API se dicen en palabras de la web, no con su `detail`**, como en las asignaciones:
  - el 409 `EffectiveDateConflict` del alta va al primer día;
  - el 409 `InvalidStateTransition` es "ya está en el grupo o está dado de baja" al agregar, y "ya terminó" al terminar;
  - el 409 `ReferenceInactive` es "grupo inactivo".
- **Un grupo inactivo no ofrece "Agregar trabajador".** La API lo rechazaría; la lista lo explica.
- **`usePages` no dependía de ver el render intermedio de cada página.** Con una respuesta instantánea, React Query notifica juntos el inicio y el fin de la carga, y el efecto no volvía a correr. La prueba de la membresía en la tercera página lo descubrió; ahora la cantidad de páginas leídas es una dependencia.

### Trazabilidad (parte 5g-4)

| Requisito | Código | Prueba |
|---|---|---|
| RF-ADM-012 (miembros manuales con vigencia) | `PolicyGroupMembersPage`, `AddPolicyGroupMemberPage`, `EndPolicyGroupMemberPage` | `PolicyGroupMembers.test.tsx`: "opens from the list of groups and shows each membership with its days and its state", "adds a worker found by name from today, with its Idempotency-Key…", "ends a membership in force on its last day: the API receives the first day out", "finds the membership in force on a later page of the members"; `membershipStatus` |
| 07 §1.4 y §4 (idempotencia, 403, 404 y 409) | `AddForm`, `EndForm` | "puts … under the first day", "says why the API refused a member", "refuses a last day before the first day, as the API does", "says that the membership ended meanwhile when the API answers so", "says when the worker has no membership in force in the group" |
| Los permisos de 07 (la UI no es barrera) | rutas con `RequirePermission` anidados | "never shows the members to whoever does not manage the organization (07: Organization.Manage)", "never opens … without its permissions", "shows the members without the writes to whoever does not configure the policies" |
| Privacidad (solo nombre y número) | `AddForm` | "adds a worker found by name…": la búsqueda lee solo `GET /employees` y nunca `GET /employees/{id}` |

No registra requisitos nuevos en los gates: son pruebas de la web.

## 14. Política efectiva de un trabajador en la web (parte 5g-5)

| Pieza | Dónde | Qué hace |
|---|---|---|
| Pestaña | `policies/PoliciesTabs.tsx` | Con `Organization.Manage`, Políticas tiene una tercera pestaña, "Política efectiva" (`/configuracion/politicas/efectiva`). |
| Página | `policies/EffectivePolicyPage.tsx` | La persona busca a un trabajador, elige el día (hoy por defecto) y, si quiere, una sola política. La tabla muestra cada clave con su política, su valor, su origen y una nota si se decidió por un empate o si la ley quedó por encima de un valor de la organización (07: `GET /employees/{id}/effective-policy`). |
| Búsqueda | `policies/WorkerSearch.tsx` | La búsqueda de un trabajador por el inicio de su nombre o su número completo, solo con los resúmenes de `GET /employees` (`status=Active`). La comparten el alta de miembros (5g-4) y esta página. |
| MINOR de #149 | `policies/EndPolicyGroupMemberPage.tsx` | El fin de una membresía busca la membresía vigente solo en los miembros leídos desde que se abrió la página. Antes, después de terminar y volver a agregar a un trabajador, "Terminar" mostraba primero la membresía anterior de la caché, con su primer día y su mínimo. |

### Decisiones y `SUPUESTO:` (parte 5g-5)

- **Ver la política efectiva pide `Organization.Manage` además de `Policy.View`.** La API lo pide para `GET /employees/{id}/effective-policy` (07), y la búsqueda lee la lista de trabajadores. Sin él no aparece la pestaña ni se abre la ruta. La API decide con el alcance: un trabajador fuera de él es un 404, que la página dice como "ya no existe o está fuera de tu alcance".
- `SUPUESTO:` **La clave se muestra con su código de 03 §12.3** (`max_daily_minutes`, `rule_id`). 03 no da un nombre en español ni una unidad para cada clave, y un catálogo propio de la web se desfasaría del de la API. La política sí se dice en palabras (Asistencia, Verificación…), porque son nueve y fijas. Propuesta en "Cambios a docs propuestos".
- **El valor se dice según su tipo, no según su clave:** un número con el formato de es-MX, sí o no, el código de una opción, una lista separada por comas y un valor de varias partes (el redondeo, `{unit, mode}`) parte por parte. La excepción es `Verification.rule_id`: se muestra el nombre de la regla, leído de `/verification-rules`, o "Regla por defecto de la plataforma" si no tiene.
- **El origen dice el nivel y su nombre** ("Centro de trabajo: Planta Norte"), leído como en las asignaciones (`useTargetNames`). El valor por defecto, la ley, la organización y la excepción del trabajador no llevan nombre.
- **Un empate y un valor reemplazado por la ley se señalan en su fila**, y un aviso arriba de la tabla cuenta las claves empatadas (RN-220: el empate lo resuelve la API de forma determinista, pero la persona debe revisarlo).
- `SUPUESTO:` **La búsqueda solo encuentra trabajadores activos**, como el alta de miembros. Consultar a alguien dado de baja en un día pasado queda para la página de trabajadores, que todavía no existe en la web.
- **El día por defecto es hoy por el reloj del servidor** (`serverToday`, 5g-3). Un día sin relación laboral o sin adscripción es el 400 de `date` de la API, que la página dice en palabras.

### Trazabilidad (parte 5g-5)

| Requisito | Código | Prueba |
|---|---|---|
| RN-220 y RF-ADM-012 CA2 (valor efectivo con su origen) | `EffectivePolicyPage`, `valueText`, `originText` | `EffectivePolicy.test.tsx`: "opens from the tab of Políticas and shows each key of a worker with its value and where it comes from", "asks the API for one policy and for another day", "says every kind of value of the catalogue in words" |
| 07 §4 (400 de `date` y 404 por alcance) | `Effective` | "says when the worker had no employment that day", "says when the worker is out of the scope of the person, as the API answers for one that does not exist", "asks for nothing without a day" |
| Los permisos de 07 (la UI no es barrera) | `PoliciesTabs`, ruta con `RequirePermission` anidados | "never shows the tab nor opens the page to whoever does not read the workers (07: Organization.Manage)", "never opens the page itself without Organization.Manage" |
| Privacidad (solo nombre y número) | `WorkerSearch` | la búsqueda lee solo `GET /employees` y nunca `GET /employees/{id}` |
| RF-ADM-012 (MINOR de #149) | `OpenMembership` | `PolicyGroupMembers.test.tsx`: "ends again the membership of a worker added again, never the one that ended before". Sin el cambio, la página muestra la membresía de 2020 mientras vuelve a pedir la lista y la prueba falla |

No registra requisitos nuevos en los gates: son pruebas de la web.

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
- 06 ENT-PolicyValue: `ValueJson` admite cualquier valor JSON (`ISJSON(…, VALUE)`); la tabla es de contenido inmutable (solo cambian `ValidTo` y los sellos); un solo índice hace de UQ y de IX por clave.
- 07 `/policies`: los filtros `key`, `limit` y `cursor` y el orden; `If-Match` solo desde el segundo valor de una serie (428/412) y la repetición idéntica; la lectura con `Policy.View` (también AUD y soporte) y los valores de un trabajador solo en el alcance; el `PUT` como ADM (reauth), y 400 en `validFrom` para una mejora legal anterior al catálogo.
- 07 §2.2 (lista de reautenticación): nombrar los valores de política, que cambian qué regla de verificación y qué geocerca aplican.
- 07 §5.2 `PolicyChangedV1`: `policyValueId` en lugar de `key`, con `policy` y `scopeType` como enumeraciones (regla 7 de arquitectura).
- 07 §1.6: el 428 de un endpoint que pide `If-Match` solo cuando el recurso ya existe.
- 07 `GET /employees/{employeeId}/effective-policy`: los parámetros `date` (hoy si falta) y `policy`, la forma de cada clave (`origin`, `scopeId`, `policyValueId`, `legalParameterId`, `ambiguous`, `supersededPolicyValueId`), el 400 de un día sin relación laboral y la lectura con `Organization.Manage`.
- 07 §1.3 y las rutas de 2d: `GET /employees/{employeeId}` y sus adscripciones y jefes responden 403 a un trabajador fuera del alcance; 07 pide 404. Alinearlas en un PR propio.
- 03 RN-221: una mejora numérica tiene un dominio además de la dirección (`weekly_max_ordinary_hours` entero ≥ 1).
- 07 `POST /policies/impact`: el cuerpo (`policy`, `key`, `scopeType`, `scopeId`, `validFrom`, sin el valor) y la respuesta (`employees`, `overridden`, `ambiguous`), con `Policy.Configure` sin `Idempotency-Key`; los "recálculos en periodos abiertos" cuando existan los periodos (RF-INT-001).
- 02 RF-ADM-012 CA1: "afecta a" cuenta a quienes el valor les aplicaría, no a quienes conservan un valor más específico.
- 06 ENT-Punch: `VerificationRuleId` y `VerificationRuleVersion` de la regla con que se evaluó el marcaje (o nulos con la regla por defecto), para reproducir la verificación (RN-222). Llegan con BLK-F1-006.
- 03 §12.3 `Verification.rule_id`: si un nivel puede volver a la regla por defecto (valor nulo) o solo nombrar otra regla.
- 03 RN-141 y RF-VER-011: "canal no permitido → la UI no ofrece el botón (no hay intento)" frente a 06 §3.6.1 y 07 §4, que guardan `ChannelNotAllowed` como `PunchAttempt`. Decir que el servidor rechaza el canal y guarda el intento cuando un cliente lo envía de todos modos.
- 07 §1.3 (fila de `PunchNotRecorded`): añadir el canal no permitido a los motivos de la descripción, como ya lo tiene §4.
- 09 F-02: el texto del canal no permitido en remoto y en campo ("en teletrabajo se marca desde la app"), no solo el del centro.
- 03 RN-040: la prioridad ordena solo a los grupos con asignación vigente; el empate de prioridad va al grupo de menor id con aviso de configuración ambigua, como RN-220; la prioridad que cuenta es la actual del grupo (06 no la versiona).
- 06 ENT-PolicyGroup: si `Priority` tiene historial (cambiarla cambia el horario y la política de días pasados que se recalculen).
- 07 API-Me `GET /me/punch-context`: el esquema de la respuesta (`status`, `serverInstant`, `date`, `timeZone`, `workMode`, `channels`, y lo que agregue la app) y que una persona sin relación vigente recibe 200 con `InactiveEmployment`; el permiso `Punch.ViewOwn`.
- 09 F-02: el aviso del canal no permitido antes del toque ("En tu centro se marca en el kiosco, no desde la web.") y que la cuenta no activa conserva el botón para guardar el intento (RF-MAR-001 CA3).
- UX-096 y 09 §3.5: "Políticas" como sección de Configuración que agrupa reglas, grupos y valores; si UX-096 incluye el editor de variantes por tipo de marcaje.
- 09 §2.5: conservar el borrador de un formulario con `x-reauth` cuando la confirmación de identidad vence a media captura.
- 03 §12.3 y 07: un nombre en español y una unidad para cada clave de política, servidos por la API (por ejemplo, junto a `GET /policies`) o en `packages/i18n`, para que la web diga cada clave en palabras y el editor de valores (5g-6) compruebe un valor antes de enviarlo (5g-5).

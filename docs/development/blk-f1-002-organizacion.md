# BLK-F1-002 — Estructura organizacional, trabajadores y alcance

> **Estado (3-dic-2026):** en curso. La parte 2a está fusionada (Eduard0corona/ChecadorDigital#102) y la 2b (este PR) está lista; siguen 2c–2f.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3), igual que BLK-F1-001. Lo que falta de F0 depende del dueño: la suscripción de Azure para `dev` y `staging`, el spike BLK-F0-002, las cuentas de Apple y Google y la etiqueta de docs. Los bloques de F1 se integran en serie, en el orden de 10 §3.
>
> El bloque se entrega en partes, cada una en su PR:
>
> 1. **2a** (Eduard0corona/ChecadorDigital#102): razones sociales, registros patronales IMSS y centros de trabajo (`/employers`, `/employers/{id}/registrations`, `/work-sites`), con la concurrencia de 07 §1.6 (`ETag` e `If-Match`) para toda la API (§1).
> 2. **2b** (este PR): áreas (árbol con tabla de cierre, movimiento y desactivación) y equipos (§2). El responsable y los miembros de un equipo llegan en 2d, con los trabajadores.
> 3. **2c**: cifrado de sobre de los datos personales (06 §6): `IFieldEncryptor`, `compl.TenantDataKey` (una DEK por tenant y año, envuelta con la KEK de Key Vault) e índices ciegos para buscar CURP, RFC y NSS.
> 4. **2d**: `Employee`, `Employment` y `EmployeeAssignment`: alta con datos mínimos, ficha, asignaciones, traslado, baja y reingreso (RF-ADM-006 CA1/CA2, RF-ADM-015 CA1/CA2). También los miembros de los equipos con vigencia: un trabajador puede estar en varios equipos (D38).
> 5. **2e**: jefe directo (`ManagerAssignment` y su cierre), `/role-assignments`, el filtro de alcance real (`OrganizationScopeFilter` con `EXISTS` sobre los cierres; hoy siempre responde falso), `IOrganizationQueries.GetPunchContext`, TST-085 y la parte de traslado de TST-080.
> 6. **2f**: `plat.Tenant`, el alta asistida del tenant y su primer administrador. Pregunta de diseño abierta: la API no escribe usuarios de identidad, y la activación de 05 §8.4 es de BLK-F1-009.
>
> El aviso a los tenants de una versión del catálogo publicada (pendiente de BLK-F1-001) llega con `plat.Tenant` en 2f.

## 1. Razones sociales, registros patronales y centros (parte 2a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `org.Employer`, `org.EmployerRegistration`, `org.WorkSite`, `org.WorkSiteEmployer` | `Persistence/StructureRecords.cs`, `OrganizationDbContext`, migración `Structure` | Las entidades de 06 §3.3 con el DDL de §10.1: `CHECK` del tipo de persona, del patrón del RFC por tipo, de la jurisdicción, del estado, del patrón del registro patronal, del tipo de centro, de las coordenadas dentro de México y del JSON de los domicilios; claves únicas por tenant (`UQ_Employer_TenantId_Rfc`, `UQ_EmployerRegistration_TenantId_RegistrationNumber`, `UQ_WorkSite_TenantId_Code`); columnas `[C]` con `RowVersion`. Las cuatro son `Mutable` en `db/security/table-classes.json` y quedan bajo RLS por la introspección de `010_rls.sql`. |
| `EntityTags`, `IfMatchMiddleware`, `EntityTagOperationTransformer` | `Jornada.Infrastructure/Http`, `Jornada.Api/Concurrency`, `Jornada.Api/OpenApi` | 07 §1.6 para toda la API: un endpoint declara `ReturnsEntityTag()` (su respuesta lleva `ETag: "<RowVersion en base64url>"`) o `RequireIfMatch()` (además exige `If-Match`). Sin la cabecera, el middleware responde 428 `PreconditionRequired` antes del handler; el handler compara la versión y responde 412 `ConcurrencyConflict` si cambió. El documento OpenAPI declara la cabecera `ETag`, el parámetro `If-Match` obligatorio y sus 412 y 428. `ErrorType.PreconditionFailed` se agregó a `SharedKernel` con su código del catálogo de 07 §1.3. |
| `Employer.Manage` | `Permissions`, `PermissionMatrix` (versión 2) | El permiso de escribir razones sociales y registros patronales: solo `TenantAdmin` (07: "ADM (HR R)"). La fila de API-Admin-Organization de 07 §2.3 no cambia; el permiso divide su escritura entre ADM (razones sociales) y ADM + HR con alcance (centros). |
| `/employers` | `Structure/Employers.cs`, `StructureEndpoints` | Lista por nombre con cursor, alta (`Idempotency-Key`), lectura, `PUT` completo y `/deactivate` (los dos con `If-Match`). El validador revisa el RFC (`Rfc`), el domicilio fiscal (`PostalAddress`), el régimen fiscal, la banda de tamaño, el SCIAN y la jurisdicción. Un RFC repetido es 409 `DuplicateEmployerRfc`. |
| `/employers/{id}/registrations` | `Structure/EmployerRegistrations.cs` | Lista, alta y `/deactivate`. Una razón social inactiva no recibe registros (409 `ReferenceInactive`). Un registro de un centro exige que la razón social opere en ese centro. Un número repetido es 409 `DuplicateRegistrationNumber`. |
| `/work-sites` | `Structure/WorkSites.cs` | Lista por nombre (filtro por estado y por razón social), alta, lectura, `PUT` y `/deactivate`. Sin `timeZone`, el centro toma la zona sugerida por su entidad (`MexicanTimeZones`, RF-ADM-003 CA1). Las razones sociales del cuerpo son las que operan ahí desde hoy: una nueva empieza hoy y una que ya no aparece termina hoy, en la zona del centro. Una clave repetida es 409 `DuplicateWorkSiteCode`. |
| Pruebas | `Jornada.Modules.Organization.Tests` (nuevo), `Jornada.Api.Tests/EntityTagTests`, `Jornada.IntegrationTests/StructureEndpointsTests`, `Tst050` | Ver §2. |

### Decisiones

- **Leer la estructura es de todo el tenant con `Organization.View`** (HR, ADM, AUD y SUP). La estructura no tiene datos de trabajadores, y RH la necesita completa para ubicar a la gente.
  - SUPUESTO: también los registros patronales, aunque 07 los lista solo para ADM, porque la relación laboral de 2d nombra uno y RH la captura. Cambio a docs propuesto.
- **Escribir un centro es de `Organization.Manage` acotado por el alcance de quien llama** (07 §2.3: "ADM, HR (O)").
  - Alcanzan un centro: el tenant completo, el centro mismo o una razón social que opera ahí. Un área o un equipo no alcanzan un centro, porque su gente trabaja en varios.
  - Agregar o quitar una razón social de un centro exige alcanzar esa razón social (o el centro).
  - Fuera de alcance responde 403 `Forbidden` (recurso visible, acción no permitida, 07 §1.3), antes de comparar la versión.
- **Una referencia que no existe o que es de otro tenant es 404, esté en la ruta, en la consulta o en el cuerpo** (07 §1.3). Así lo exige también la suite de aislamiento de TST-050 (SEC-003).
- **Los códigos 409 nuevos siguen el estilo de `DuplicateEmployeeNumber`:** `DuplicateEmployerRfc`, `DuplicateRegistrationNumber`, `DuplicateWorkSiteCode` y `ReferenceInactive`. Cambio a docs propuesto para el catálogo de 07 §1.3.
- **La concurrencia:**
  - La versión se compara al leer y otra vez en el `UPDATE` (`RowVersion` es el token de concurrencia de EF), así que un cambio que llega entre la lectura y el guardado también es 412.
  - Un `PUT` con los mismos datos no escribe nada: la versión que tiene el cliente sigue siendo la vigente.
  - Las razones sociales son parte de la vista de un centro, así que cambiarlas mueve la versión del centro.
  - Un `If-Match` débil (`W/`), una lista o `*` nunca coinciden: `*` anularía la comprobación.
  - **Desactivar algo ya inactivo responde 200 sin comparar la versión** (RFC 9110 §13.1.1: una petición ya aplicada puede responder éxito). Un reintento, o dos personas que desactivan a la vez, reciben la misma respuesta.
  - La desactivación de un registro patronal no lleva `If-Match`, porque 07 lo marca solo con `K`.
- **Las vistas llevan su `etag` también en el cuerpo,** como el ejemplo de 07 (`"etag": "\"AAAAAAAAB9E\""`), para que una fila de una lista se pueda editar sin otra lectura.
- **RF-ADM-002 CA2:** no hay `DELETE` (405). Desactivar conserva los datos y el historial, y de una razón social o un centro inactivos no cuelga nada nuevo. Que una razón social con trabajadores solo se pueda desactivar se vuelve a probar en 2d, con trabajadores.
- **SUPUESTO: el dígito verificador del RFC no se recalcula.** Lo verifica el SAT, y el RFC genérico `XAXX010101000` no pasaría. Sí se exige una fecha que exista, con cualquier siglo para el año de dos dígitos. Lo mismo para el registro patronal: 11 caracteres, una letra o dígito y diez dígitos, sin dígito verificador.
- **SUPUESTO: la zona sugerida es la de la mayor parte de la entidad** (zone1970.tab). Los municipios fronterizos con horario de EE. UU. (`America/Matamoros`, `America/Ciudad_Juarez`, `America/Ojinaga`) y Bahía de Banderas (`America/Bahia_Banderas`) reciben la de su entidad hasta que llegue `plat.Municipality` con la zona de cada municipio. Es un dato geográfico, no un parámetro legal (AI-01 §4, invariante 7). RH puede elegir otra zona, pero solo una de México.
- **SUPUESTO: una razón social que vuelve a un centro reabre su fila** (la clave de `WorkSiteEmployer` es el par, 06), y el hueco no queda. Una que se quita el mismo día en que se agregó nunca operó ahí: su fila se borra.
- **SUPUESTO: `RegistrationMandatoryFrom` queda nulo** hasta que se publique un instrumento de la STPS. El recálculo al publicarse llega con el aviso a los tenants (2f).
- **Las listas se paginan por (nombre, id)** con la intercalación de la columna, igual en el `ORDER BY` y en la comparación del cursor; 50 por página, máximo 200. Los registros de una razón social se paginan por (número, id) (MINOR de Eduard0corona/ChecadorDigital#102, corregido en 2b).
- **El cursor guarda los filtros de su consulta** (07 §1.5): uno que se reusa con otros filtros, o sin alguno, responde 400.
  - `SUPUESTO:` no va firmado con una HMAC del servidor. La API todavía no tiene una llave propia para eso (de Key Vault, o Data Protection con llaves persistidas). Un cursor armado a mano no alcanza nada que la consulta no permita: el filtro de tenant, RLS y el alcance aplican a cada página, y el nombre y el id solo dicen dónde empieza. Cambio a docs propuesto.
- **El representante legal es dato de la empresa para sus documentos.** No se registra en bitácoras: la auditoría solo guarda el tipo de comando y su resultado.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 §2.3 y API-Admin-Organization: el permiso `Employer.Manage` (solo ADM) y que los registros patronales los lea `Organization.View`.
- 07 §1.3: `DuplicateEmployerRfc`, `DuplicateRegistrationNumber`, `DuplicateWorkSiteCode` y `ReferenceInactive`.
- 07 API-Admin-Organization: la zona sugerida por entidad cuando falta `timeZone`, y las razones sociales de un centro como lista en su cuerpo (desde hoy y hasta hoy).

## 2. Áreas y equipos (parte 2b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `org.Department`, `org.DepartmentClosure`, `org.Team` | `Persistence/StructureRecords.cs`, `OrganizationDbContext`, migración `DepartmentsAndTeams` | Las entidades de 06 ENT-Department y ENT-Team. El área tiene padre (FK a sí misma), clave única por tenant (`UQ_Department_TenantId_Code`) y estado. El cierre guarda cada par (ancestro, descendiente) con su distancia: cada área es su propio ancestro a distancia 0, y `CK_DepartmentClosure_Depth` limita la distancia a 10. Las tres son `Mutable` y quedan bajo RLS. |
| `/departments` | `Structure/Departments.cs`, `StructureEndpoints.Tree.cs` | Lista por nombre con el padre de cada una (arma el árbol), alta como raíz o debajo de un área activa, lectura, `PUT` de clave y nombre, `/move` y `/deactivate` (los tres con `If-Match`). Una clave repetida es 409 `DuplicateDepartmentCode`. |
| `/teams` | `Structure/Teams.cs` | Lista por nombre, alta, lectura y `PUT` con `If-Match`. Un equipo da alcance de consulta, no autoridad de aprobación (D38). |
| Bloqueo del árbol | `DepartmentRules.LockTreeAsync` | `sp_getapplock` exclusivo por tenant hasta el fin de la transacción del comando. Lo toman el alta, el movimiento y la desactivación de un área. |

### Decisiones

- **Mover un área mueve su subárbol.** Las filas del cierre que van de sus ancestros anteriores a su subárbol se borran. Cada ancestro del padre nuevo (el padre incluido) recibe una fila hacia cada nodo del subárbol. Las filas dentro del subárbol no cambian.
  - Un área no queda debajo de sí misma ni de sus descendientes: 400 en `parentId`.
  - Tampoco pasa de 10 niveles bajo una raíz, contando la altura de su subárbol: 400 en `parentId`.
  - No se mueve debajo de un área inactiva: 409 `ReferenceInactive`.
  - Moverla adonde ya está no escribe nada: su versión no cambia.
- **`SUPUESTO:` el movimiento aplica hoy.** El árbol de `org` es el vigente. Un movimiento con fecha pasada o futura necesita la historia del árbol que guardan los reportes (`rep.DepartmentClosure` con vigencia, 06 ENT-ReportDimension, proyectada por eventos), y llega con ellos. Por eso el cuerpo de `/move` solo lleva `parentId`; agregar la fecha después no rompe a ningún cliente. RF-ADM-005 CA1 (un trabajador que pasó de Ventas a Marketing aparece en Ventas en los reportes de febrero) depende de la adscripción con vigencia (2d) y de esos reportes. Cambio a docs propuesto.
- **Dos cambios del árbol a la vez se serializan con un bloqueo por tenant.** Sin él, mover A debajo de B y B debajo de A al mismo tiempo pasaría las dos revisiones de ciclo y cerraría uno. También podría quedar el cierre de un nodo con los ancestros de un lugar que dejó, o un padre inactivo con un hijo activo. Con el bloqueo cada comando lee lo que confirmó el anterior. Renombrar no toca el árbol y no lo toma.
  - Un comando que espera el bloqueo más de 10 s responde 409 `DepartmentTreeBusy`, sin tocar el árbol: el cliente puede reenviarlo (MINOR de Eduard0corona/ChecadorDigital#103, que antes daba 500).
- **Desactivar un área exige que no tenga áreas activas debajo:** 409 `DepartmentHasActiveChildren`. No se desactiva en cascada. La revisión de trabajadores adscritos llega en 2d. Desactivar una inactiva responde 200 sin comparar la versión, como en 2a. No hay `DELETE` (405).
- **Alcance:**
  - Un área de alcance cubre su subárbol (05 §4.6). RH con alcance en un área cambia esa área y sus descendientes. Da de alta áreas debajo de ellas, y mueve dentro de su subárbol.
  - Una raíz, o un movimiento a la raíz, es de todo el tenant.
  - Una razón social, un centro o un equipo no alcanzan un área: el árbol los cruza.
  - En equipos, RH con alcance en un equipo cambia ese equipo.
  - `SUPUESTO:` dar de alta un equipo es de todo el tenant, porque el equipo cruza el árbol.
- **El equipo de 2b es su nombre y su estado.** El responsable (`LeaderEmployeeId`) y los miembros con vigencia nombran trabajadores, que llegan en 2d con su FK. 07 no lista desactivar un equipo: no hay ruta para eso (cambio a docs propuesto).
- **Lo que pidió la revisión de Eduard0corona/ChecadorDigital#102 (cinco MINOR), corregido aquí:**
  - El cursor guarda los filtros, y los registros patronales se paginan.
  - Un centro inactivo no recibe razones sociales nuevas: 409 `ReferenceInactive`.
  - `NarrowedCells` fija quién tiene `Employer.Manage` y `Organization.Manage`.
  - Las pruebas comprueban el desempate por id página por página, el cierre de un vínculo con historia y su reapertura.

### Cambios a docs propuestos (para un PR de documentación del dueño)

- 07 §1.3: `DuplicateDepartmentCode`, `DepartmentHasActiveChildren` y `DepartmentTreeBusy`.
- 07 API-Admin-Organization `/departments`: `/move` aplica hoy, con `{ parentId }` (null para la raíz), hasta que los reportes guarden la historia del árbol.
- 07 API-Admin-Organization `/teams`: `POST /{id}/deactivate`, como las demás piezas de la estructura.
- 07 §1.5: el cursor guarda los filtros; su firma HMAC espera una llave propia de la API.

## 3. Trazabilidad

| ID | Dónde | Pruebas |
|---|---|---|
| RF-ADM-002 CA1 (RFC con formato inválido no se guarda) | `Rfc`, `EmployerRules`, `CK_Employer_Rfc` | `RfcTests.RF_ADM_002_CA1_…`, `StructureEndpointsTests.RF_ADM_002_CA1_an_rfc_with_an_invalid_format_is_not_saved` (mes 13, 30 de febrero, minúsculas, longitud, tipo de persona cruzado, año no bisiesto; RFC repetido → 409; RH → 403) |
| RF-ADM-002 CA2 (solo se desactiva) | Sin `DELETE`; `/deactivate` de razón social y registro | `StructureEndpointsTests.RF_ADM_002_CA2_…` (`DELETE` → 405, 428 sin `If-Match`, 412 con otra versión, inactiva conserva datos e historial, nada nuevo cuelga de ella) |
| RF-ADM-003 CA1 (zona sugerida) | `MexicanTimeZones`, `WorkSiteRules.Zone` | `AddressAndZoneTests.RF_ADM_003_CA1_…`, `StructureEndpointsTests.RF_ADM_003_CA1_an_address_in_hermosillo_suggests_america_hermosillo` (zona elegida se respeta, zona fuera de México → 400, `PUT` sin zona la sugiere otra vez) |
| 07 §1.6 (`ETag`, `If-Match`, 412, 428) | `EntityTags`, `IfMatchMiddleware`, `StructureWrites.Expect` | `EntityTagTests`, `StructureRulesTests.A_change_applies_only_to_the_version_its_if_match_names`, `StructureEndpointsTests.A_change_is_applied_only_on_the_version_the_client_read_…` |
| 07 §2.3 "HR (O)" (alcance de RH en centros) | `StructureWrites.Reaches`, `MayLink` | `StructureRulesTests.A_scope_reaches_a_work_site_…`, `StructureEndpointsTests.Human_resources_change_the_work_sites_of_their_scope_only_and_read_all_of_them` |
| O-3 (razones sociales de un centro con vigencia) | `WorkSiteEmployer`, `UpdateWorkSiteHandler` | `StructureEndpointsTests.The_employers_of_a_work_site_start_and_stop_today_…` (borrado del mismo día; cierre de un vínculo con historia con la API a las 20:00 de Ciudad de México, que ya es el día siguiente en UTC; reapertura; centro inactivo → 409) |
| SEC-029, SEC-003 | `Organization.View`, `Organization.Manage`, `Employer.Manage`; RLS de `org` | `Tst050Tests` (matriz de roles y 404 entre tenants: las 13 operaciones de 2a y las 10 de 2b) |
| SEC-002 (RLS en las tablas nuevas) | `010_rls.sql`, `table-classes.json` | `RlsCoverageTests` (la compuerta del *migrator* cubre las cuatro tablas de 2a y las tres de 2b) |
| 07 §1.5 (paginación por cursor) | `NameCursor`, `StructureQueries` | `StructureRulesTests.A_cursor_…`, `…A_cursor_of_a_query_with_other_filters_does_not_decode`, `StructureEndpointsTests.The_employers_come_by_pages_of_a_cursor_…` (filtros cambiados → 400, registros patronales por páginas), `…RF_ADM_002_CA1_…` (desempate por id con `limit=1`) |
| RF-ADM-005 (árbol de áreas y equipos) | `Departments.cs`, `Teams.cs`, `DepartmentClosure` | `StructureEndpointsTests.A_department_moves_with_its_subtree_and_its_closure_follows_it`, `…The_tree_has_ten_levels_under_a_root_and_nothing_new_hangs_from_an_inactive_department` (también un padre cuyo único hijo está inactivo se desactiva), `StructureRulesTests.A_department_has_a_code_and_a_name_and_a_team_a_name` |
| 05 §4.6 (cierre mantenido al mover nodos) | `MoveDepartmentHandler`, `DepartmentRules.LockTreeAsync` | `StructureEndpointsTests.A_department_moves_…` (cierre en SQL tras cada movimiento, también entre dos ramas de un mismo árbol), `…Two_moves_at_once_never_close_a_cycle`, `…A_change_of_the_tree_that_waits_too_long_for_another_one_is_told_to_try_again` |
| 07 §2.3 "ADM, HR" con alcance en áreas y equipos | `DepartmentRules.ReachesAsync`, `TeamRules.Reaches` | `StructureEndpointsTests.Human_resources_change_the_departments_and_teams_of_their_scope_only_and_read_all_of_them` (movimiento con el origen o el destino fuera de alcance, a la raíz y dentro del alcance; desactivación dentro y fuera), `StructureRulesTests.A_scope_reaches_a_team_…` |
| SEC-028 (quién tiene cada acción de la fila) | `PermissionMatrix` | `PermissionMatrixTranscriptionTests.Each_action_of_a_narrowed_row_is_held_by_the_roles_07_names` (`Employer.Manage` solo ADM; `Organization.Manage` HR y ADM) |

Ningún RF se registra todavía en `tools/gates/implemented-rf.txt`. RF-ADM-005 CA1 necesita la adscripción con vigencia (2d) y los reportes por estructura histórica. RF-ADM-002 incluye el logotipo y la prueba de CA2 con trabajadores (2d), y RF-ADM-003 CA2 necesita las geocercas (BLK-F1-010).

# BLK-F0-007 — Autorización por permiso y alcance

> **Estado (1-dic-2026):** el bloque se cierra con la parte 7e. Fue en PR apilados:
> 1. **7a** — `PermissionMatrix`: los roles de 02 §5.2 (más `ExecutiveViewer`, D40) y la matriz de 07 §2.3 como permisos con alcance, en código y con sus invariantes probadas (§1).
> 2. **7b** — La base: `plat.Role` y `plat.RolePermission` sincronizadas desde la matriz, `org.RoleAssignment` con RLS y la carga de los roles de una persona por solicitud con `HybridCache` (60 s) (§2).
> 3. **7c** — La aplicación en la API: `RequirePermission` con denegación por defecto (`FallbackPolicy`), `x-permission` y `x-roles` en el contrato (cada operación anónima, de sesión o con permiso) y roles y permisos efectivos en `/me/session` (§3).
> 4. **7d** — El alcance por trabajador: `EmployeeScope`, `IScopeResolver` (desde la matriz y `org.RoleAssignment`), `.WhereInScope` sobre `IEmployeeScopeFilter` (interfaz y dobles de prueba; las tablas de cierre llegan con BLK-F1-002) y `ScopeAuthorizationHandler` para un trabajador (§4).
> 5. **7e** — Las suites de TST-050 generadas desde el documento OpenAPI que sirve el *host*: cobertura, matriz (SEC-029) y aislamiento (SEC-003), sobre las operaciones reales y tres endpoints de ejemplo (§5).
>
> Queda para BLK-F1-002: la estructura de la organización (`IEmployeeScopeFilter` sobre `org.ManagerClosure`, `org.DepartmentClosure` y las adscripciones) y los roles derivados (jefe directo y delegado), que hoy no tienen asignación con la que probarse.

## 1. La matriz (parte 7a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `Role`, `Roles` | `Jornada.SharedKernel/Authorization` | El catálogo de 06 ENT-Role: los 12 códigos, la abreviatura de la columna de 07 §2.3 y las banderas `RequiresMfa`, `IsDerived` y `AggregatesOnly`, más `IsPlatform` (el *realm* de plataforma, 05 §8.5). Es la fuente de `plat.Role`. |
| `PermissionCode`, `Permissions` | ídem | Los permisos finos (05 §8.5), `Area.Accion` en PascalCase y hasta 96 caracteres (`plat.RolePermission.Permission`). Uno o más por grupo de 07 §2.3. |
| `PermissionScope`, `PermissionCondition` | ídem | El alcance de cada celda: `S` (`Self`), `T` (`Team`), `O` (`Organization`), `A` (`Tenant`) y `G` (`Aggregates`) de 07 §2.3, más `Site` (el centro del kiosco), `Platform` y `SupportGrant` (acceso asistido vigente). La condición cubre lo que la celda pide además del rol: `+ grant` (`SensitiveDataGrant`), "si se otorga" (`ExplicitGrant`), "si política" (`CompanyPolicy`) y "dispositivos" (`DeviceEntriesOnly`). |
| `PermissionMatrix` | ídem | La matriz estática y versionada (`Version`): cada permiso con su grupo, si cambia datos y qué roles lo tienen, con qué alcance y con qué condición. Da los permisos efectivos de una persona con varios roles: se suman, y el alcance se evalúa por permiso (02 §5.2). |

### Decisiones

- **Leer y cambiar son permisos distintos.** Una celda `R` de 07 §2.3 (solo lectura) tiene el permiso de lectura y no el de cambio. Por ejemplo, el jefe tiene `Timesheet.View` con alcance `T`, pero no `Timesheet.Manage`.
- **El delegado comparte la columna `MGR`** del jefe directo (07 §2.3: "MGR Jefe/Delegado"). Los dos son roles derivados y nunca se asignan (06 ENT-RoleAssignment).
- **API-System y API-Session no tienen permiso.** Están abiertos a cualquier sesión del tenant (07 §2.3: "✓" en todas las columnas). El fragmento de 07 §7 tampoco pone `x-permission` en `System_GetTime`. Lo anónimo (`/bff/login`, API-PublicVerify) tampoco lo tiene. Así, cada operación del contrato cae en una de tres clases (anónima, de sesión o con permiso), y la parte 7b lo prueba sobre `openapi/v1.json`.
- **Los permisos de "lo propio"** (`*.RespondOwn`, `*.SubmitOwn`, `Me.Update`, `Notification.ManageOwn`) cambian solo datos de la persona. El auditor y la dirección tienen `Me.Update` y `Notification.ManageOwn` porque API-Me y API-Notifications marcan `S` en sus columnas. La regla de solo lectura se aplica a los datos de otros.
- **Las exportaciones son lecturas** (`ChangesData = false`): generan un archivo, pero no cambian el registro.
- **`PermissionCode`, no `Permission`.** El analizador CA1711 reserva el sufijo "Permission" y el repositorio no suprime advertencias.
- **En `Jornada.SharedKernel`**, porque es puro (sin ASP.NET Core ni EF Core) y todos lo referencian: los módulos y sus `Contracts`. La parte ASP.NET Core (políticas, metadatos del endpoint, transformadores de OpenAPI) llega en 7b, en el *host*.

### Invariantes probadas

| Regla | Fuente | Prueba |
|---|---|---|
| Los 12 roles con sus códigos, columnas y banderas | 02 §5.2, 06 ENT-Role, 07 §2.3 | `The_catalogue_has_the_twelve_roles_of_06_with_their_codes_and_flags` |
| El auditor solo lee | 05 §8.5, 07 §2.3 | `SEC_028_the_auditor_only_reads_and_never_changes_the_data_of_others` |
| La dirección solo ve agregados de otros | D40 | `SEC_028_the_executive_viewer_only_sees_the_data_of_others_as_aggregates` |
| El kiosco solo marca en su centro | 07 §2.3 | `SEC_028_the_kiosk_only_punches_at_its_work_site` |
| La plataforma no llega a datos de trabajadores; el soporte solo lee con acceso asistido | 05 §8.5, PRV-031 | `SEC_028_the_platform_never_reaches_the_data_of_workers_and_the_support_only_reads_them_with_an_assisted_access` |
| Un rol derivado llega a su equipo como máximo | D38 | `SEC_028_a_derived_role_reaches_its_team_at_most` |
| La evidencia de otros exige permiso de datos sensibles | 07 §2.3, PRV-032 | `SEC_028_the_evidence_of_others_needs_a_sensitive_data_grant` |
| Roles, datos sensibles y acceso asistido: solo el administrador del tenant | 07 §2.3 | `Only_the_tenant_administrator_manages_roles_and_sensitive_data_grants_and_approves_an_assisted_access` |
| Las celdas `R` no cambian datos de otros | 07 §2.3 | `A_read_only_cell_holds_no_permission_that_changes_the_data_of_others` |
| Los permisos se suman y cada uno conserva su alcance; sin rol no hay permisos | 02 §5.2, SEC-028 | `The_permissions_of_several_roles_add_up_and_each_keeps_its_own_scope` |
| Cada fila de 07 §2.3, con las letras del documento, es lo que la matriz da a cada columna; el jefe y el delegado tienen las mismas celdas | 07 §2.3 | `PermissionMatrixTranscriptionTests` (29 filas) |

Las invariantes atrapan un permiso que rompe una regla. La transcripción atrapa una celda mal copiada que no rompe ninguna; por ejemplo, Nómina con la exportación para la autoridad. La transcripción normaliza dos cosas, explicadas en la prueba: en una fila que solo lee, la `R` no se compara (07 escribe "T R" en "consultar de otros" y "O + grant" en la evidencia, y las dos son lecturas); y las condiciones se prueban aparte.

## 2. Roles en la base (parte 7b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `PlatformDbContext` + migración `InitialRoleCatalog` | `Jornada.Modules.Platform/Persistence` | `plat.Role` y `plat.RolePermission` (06 ENT-Role), sin tenant: el esquema `plat` está exento de RLS (06 §4.2). |
| `PlatformModule.MigrateAsync` | ídem | Aplica las migraciones y deja las dos tablas iguales a `Roles` y `PermissionMatrix`, en una transacción: agrega, actualiza y quita filas. La fuente de verdad es el código; las tablas sirven a las consultas SQL de auditoría (06). |
| `OrganizationDbContext` + migración `InitialRoleAssignment` | `Jornada.Modules.Organization/Persistence` | `org.RoleAssignment` (06 ENT-RoleAssignment) con las columnas `[C]`, la RLS del tenant (la genera `db/security/010_rls.sql`), la clase `Mutable` y el índice `(TenantId, UserId) INCLUDE (Role, ScopeType, ScopeId, ValidFrom, ValidTo)`. Restricciones `CHECK`: el rol es del catálogo asignable, el alcance es de 06, el de tenant y el propio no llevan `ScopeId` y los demás sí, el fin no es anterior al inicio y el auditor siempre tiene fin. |
| `IAssignedRoles` | `Jornada.Application/Authorization` | El puerto: los roles de una persona en el tenant del alcance, vigentes hoy. |
| `AssignedRolesReader` | `Jornada.Modules.Organization/Authorization` | La implementación: lee `org.RoleAssignment` con `HybridCache` por 60 s (05 §8.5), con el tenant en la llave (05 §4.5, punto 5), y filtra por la fecha de hoy en cada llamada, así un rol que termina a medianoche no dura un minuto más por la caché. Fuera de un tenant, lanza excepción. |
| `PlatformSchemaMigration`, `OrganizationSchemaMigration` | `Jornada.DbMigrator` | En el orden de 06 §9.1: `plat` (10), `identity` (20), `org` (30). |

### Decisiones

- **`SUPUESTO:` un tenant solo asigna roles de tenant.** 06 pide en la `CHECK` "el catálogo de `plat.Role` sin `Manager`/`Delegate`". También quedan fuera `PlatformAdmin` y `PlatformSupport`: un administrador de tenant que pudiera asignarlos escalaría fuera del tenant. Queda fuera `KioskDevice`, porque un kiosco es un dispositivo con credenciales de cliente, no una persona. El lector, además, ignora cualquier código que no sea asignable.
- **Códigos exactos**: `Role` y `ScopeType` usan la intercalación binaria, así que `'auditor'` no es `'Auditor'`, igual que en el código.
- **`SUPUESTO:` la vigencia se lee en la zona de la Ciudad de México** hasta que el tenant tenga la suya (BLK-F1-002, la zona de sus centros). Un día de rol empieza y termina ahí.
- **La caché guarda las filas y no el resultado**: la fecha se revisa en cada llamada.
- **La fábrica de la caché abre su propio alcance de DI** (contexto y conexión propios). Con la protección contra estampida de `HybridCache`, otras solicitudes se suman a la fábrica que arrancó la primera. Si esa primera se cancelara y su alcance se desechara, las demás perderían la consulta en curso.
- **La fábrica de `HybridCache` vuelve a abrir el alcance del tenant.** `HybridCache` corre la fábrica sin el contexto de ejecución del llamador, así que el `TenantScope` ambiental (un `AsyncLocal`) no le llega. Sin él, el filtro de EF y la RLS no devolverían nada: falla cerrado, pero ninguna persona tendría roles. Las pruebas lo detectaron.
- **Los contextos de los módulos tienen su fábrica de diseño dentro del módulo**, porque son internos. `MigrationsModelTests` construye cada contexto con su fábrica y exige que el modelo sea el de sus migraciones: un cambio del modelo sin su migración, como una `CHECK` que sale del código, falla ahí.
- **Los roles derivados** (jefe y delegado) llegan con BLK-F1-002 (`org.ManagerAssignment`) y con las delegaciones de `Requests`. Hoy `IAssignedRoles` solo da los asignados.

Incluye los cinco MINOR de la revisión de Eduard0corona/ChecadorDigital#72:

- **Las condiciones de cada celda se prueban** con el conjunto exacto `(permiso, rol, condición)`.
- **Las filas con paréntesis de 07 §2.3** (correcciones, avisos, solicitudes, aprobaciones, kioscos, convenio, ARCO y acceso asistido) se comprueban permiso por permiso, además de la celda por fila.
- **La celda `R` de RH en API-Kiosks** ("O R (credenciales: O)") es la que se prueba, en lugar de una tupla que no probaba nada.
- **La evidencia se separa en `Punch.ViewLocation` y `Punch.ViewSelfie`**, como `GET /punches/{punchId}/location` ("EMP (propio)") y `GET /punches/{punchId}/selfie` ("HR, ADM, AUD (grant)") de 07 §3. El trabajador ve sus coordenadas y no su selfie. `PREGUNTA ABIERTA:` PRV-017 habla de que el trabajador accede a sus "selfies vigentes"; si es así, `Punch.ViewSelfie` debe dar `S` al trabajador y 07 §3 debe decirlo.
- **Un `PermissionCode` sin construir** (`default`) se niega como cualquier permiso fuera de la matriz, en lugar de lanzar una excepción.

## 3. Autorización por permiso en la API (parte 7c)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `RequiredPermissionMetadata` | `Jornada.SharedKernel/Authorization` | El permiso que exige un endpoint, como metadato: `.WithMetadata(new RequiredPermissionMetadata(Permissions.PunchRecord))`. Es un *record* simple, así que un módulo lo declara sin depender de ASP.NET Core. |
| `RequireDeclaredPermissions` | `Jornada.Api/Auth/PermissionAuthorization.cs` | Convención `Finally` del grupo donde el *host* mapea todos sus endpoints (sesión, BFF y módulos). El permiso declarado se agrega como requisito de la política del endpoint (`IAuthorizationRequirementData`), así que se exige aunque el endpoint tenga otra política. El *host* no arranca si un permiso no está en la matriz o si el endpoint es además anónimo. |
| `FallbackPolicy` (`DeclaredPermissionRequirement`) | ídem | Denegación por defecto (05 §8.5, SEC-028): un endpoint sin permiso, sin política y sin `AllowAnonymous` se niega a todos. Solo pasan una solicitud sin endpoint (una ruta que no existe, que termina en 404) y los endpoints de rechazo que crea el enrutamiento (405, 415), porque no corren código de la API. |
| `EffectivePermissions` | ídem | Los roles de la persona en el tenant de la solicitud (`IAssignedRoles`) y los permisos que les da la matriz. Un rol con `RequiresMfa` cuenta solo si la sesión pasó un segundo factor (`amr` = `mfa`, SEC-024). |
| `/me/session`, `/bff/session` | `Jornada.Api/Session/SessionEndpoints.cs` | Devuelven los roles que cuentan para la sesión y sus permisos efectivos (07 §3: "roles, permisos efectivos"). |
| `x-permission`, `x-roles` | `Jornada.Api/OpenApi/ContractExtensions.cs` | Una operación con permiso publica `x-permission` (07 §1) y, en `x-roles`, los roles que la matriz le da, con las columnas de 07 §2.3. Las demás publican lo que declaran. |

### Decisiones

- **El segundo factor por rol se exige en la API, no solo en Identity.** `EveryAccountRequiresMfa` obliga hoy a toda cuenta con contraseña, pero los trabajadores entran con código (BLK-F1-009) y una persona puede tener varios roles. Por eso la API cuenta un rol de RH, de administración, etc. solo con `mfa` en `amr`. Sin segundo factor, la misma persona actúa solo como trabajador. (Desde BLK-F1-009 parte 9d-2, Identity pide el factor por rol con `RoleBasedMfaPolicy`; esta regla de la API sigue, y cubre el rol que se asigna después de iniciar sesión.)
- **Cada operación del contrato es de una de tres clases**, y la prueba del contrato lo exige: anónima (sin `security` y con `x-roles` vacío), con permiso (`x-permission` de la matriz y sus roles) o de sesión (API-System, API-Session: todos los roles de tenant menos el kiosco).
- **`IAssignedRoles` se resuelve solo al evaluar un permiso.** La política de respaldo corre en toda solicitud, incluidas las sondas y las rutas que no existen, que no deben tocar la base.
- **El permiso de un endpoint no tiene alcance.** El endpoint solo pregunta si la persona tiene el permiso. `Self`, `Team`, `Organization` y `Tenant` se evalúan contra el recurso o la consulta (§4: `ScopeAuthorizationHandler`, `.WhereInScope`). Todavía ningún endpoint del producto declara un permiso.

## 4. Alcance por trabajador (parte 7d)

RLS acota el tenant; el alcance acota la organización dentro de él (05 §4.6, ADR-002 punto 8).

| Pieza | Dónde | Qué hace |
|---|---|---|
| `EmployeeScope`, `OrganizationUnit` | `Jornada.Application/Authorization` | El conjunto de predicados de 05 §4.6: todo el tenant, los registros propios de la persona (`S`), su equipo como jefe directo o delegado (`T`, D38) y las unidades de sus asignaciones (`O`: razón social, centro, departamento o equipo). `Nothing` no alcanza a nadie. La unión de "todo el tenant" con cualquier otro alcance es todo el tenant. |
| `IScopeResolver` | ídem; la implementación es `EffectivePermissions` (`Jornada.Api/Auth`) | `Resolve(user, permission)`: une, sobre los roles que cuentan para la sesión (el segundo factor de SEC-024 incluido), el alcance que la matriz da a cada concesión del permiso, acotado por el alcance de la asignación del rol. |
| `IEmployeeScopeFilter` | `Jornada.Application/Authorization`; la implementación es `OrganizationScopeFilter` (módulo Organization) | La parte que depende de la estructura: quién es el trabajador de una persona, quién depende de ella y quién está adscrito a una unidad. Da un predicado sobre el `EmployeeId` (un árbol de expresiones que el proveedor traduce a `EXISTS`) y la respuesta para un trabajador. |
| `.WhereInScope(scope, filter, x => x.EmployeeId)` | `EmployeeScopeQueries` | Todo el tenant: la consulta sin predicado (RLS ya acota). `Nothing`: ninguna fila. Lo demás: el predicado de la estructura sobre el trabajador de cada fila, compuesto en un solo árbol sin `Invoke`. |
| `ScopeAuthorizationHandler`, `PermissionPolicyProvider` | `Jornada.Api/Auth/PermissionAuthorization.cs` | La autorización por recurso de 05 §4.6: `IAuthorizationService.AuthorizeAsync(user, employeeId, Permissions.TimesheetView.Value)`. Cada permiso de la matriz es también una política con su nombre. Con un `EmployeeId` como recurso, tener el permiso no basta: el trabajador debe estar en su alcance. El endpoint responde 404 si falla (07 §2.3), así no revela si el trabajador existe. |

### Decisiones

- **El resolvedor ya es el real.** Solo necesita la matriz y `org.RoleAssignment`, y las dos existen. Lo que llega con BLK-F1-002 es la estructura: `OrganizationScopeFilter` responde "no" mientras no haya trabajadores, adscripciones ni tablas de cierre (sin trabajadores, nadie está en una unidad, en un equipo ni es el registro de una persona). Falla cerrado: hoy solo "todo el tenant" alcanza a alguien. En BLK-F1-002 esa clase se vuelve el `EXISTS` sobre `org.ManagerClosure`, `org.DepartmentClosure` y las adscripciones vigentes.
- **Se aplica el más estrecho de los dos alcances.** `O`, el centro del kiosco y también `A` quedan acotados por la asignación. Un `TenantAdmin` asignado a una razón social no alcanza todo el tenant. `S` y `T` son siempre de la persona.
- **Una concesión con condición no alcanza a nadie todavía.** `+ grant`, "si se otorga", "si política" y "dispositivos" piden datos que guardan bloques posteriores (`org.SensitiveDataGrant`, etc.). Hasta entonces el permiso se tiene en el endpoint, pero no da ningún trabajador.
- **Ni los agregados, ni la plataforma, ni el acceso asistido alcanzan a un trabajador por rol.** `ExecutiveViewer` solo recibe agregados (D40). El realm de plataforma no tiene datos de trabajadores (05 §8.5). El acceso asistido llega con su propia concesión (RF-PLT-007).
- **`.WhereInScope` recibe la estructura y el selector del trabajador.** Es la forma explícita de `.WhereInScope(scope)` de 05 §4.6: el alcance es solo datos, y cada módulo pasa su `IEmployeeScopeFilter` y la columna del trabajador de su consulta.

## 5. Suites generadas de TST-050 (parte 7e)

Las suites leen el documento que sirve el *host* en `/openapi/v1.json`: las operaciones reales (las mismas de `openapi/v1.json`) más los endpoints de ejemplo de las pruebas. Corren con tokens reales de Jornada.Identity, sesiones reales del BFF, roles de `org.RoleAssignment` y RLS en SQL Server (`tests/Jornada.IntegrationTests/Tst050`).

| Pieza | Qué hace |
|---|---|
| `ApiOperation` | Lee cada operación del documento: método, ruta, `operationId`, credenciales (`bearerAuth`, `bffCookie`), `X-CSRF`, `x-permission`, `x-roles` y los IDs que toma en la ruta, la *query* o el cuerpo a cualquier profundidad (07 §2.4): un UUID (`format: uuid`), o un escalar llamado `id` o `…Id`, o los elementos de una lista `…Ids` (así publica el contrato un ID fuertemente tipado o un tenant). Lee también los parámetros declarados por `$ref` (`#/components/parameters/…`, con su esquema por `$ref`), como los de 07. En el cuerpo los nombra por su ruta (`target.employeeId`, `entries[].punchId`, `workSiteIds[]`), a través de `$ref`, `allOf`, `oneOf` y `anyOf`. |
| `OperationFixtures` | Cómo llamar cada operación: su cuerpo, qué nombran sus IDs (los crea en un tenant, estén en la ruta, la *query* o el cuerpo) y si cierra la sesión. **Toda operación necesita uno**: un endpoint nuevo sin *fixture* rompe CI. |
| `ExampleEndpoints` | Cuatro endpoints de ejemplo bajo `/api/v1/examples`, declarados como los de un módulo: un registro por ID (`Punch.View`), dos registros a la vez con un ID en la ruta y otro en la *query* (`Punch.View`), los registros de un trabajador con la autorización por recurso de §4 (`Timesheet.View`) y una lista sin IDs (`Role.Manage`, solo el administrador). Leen `sample.SampleRecord` con EF Core bajo RLS. |
| `TST_050_every_operation_of_the_document_has_a_fixture_and_the_real_ones_are_those_of_openapi_v1_json` | Cobertura: cada operación tiene `operationId` y *fixture*; cada operación con IDs (ruta, *query* o cuerpo) sabe crearlos; no hay *fixtures* de operaciones que ya no existen; las operaciones reales son exactamente las de `openapi/v1.json`; cada operación con permiso publica los roles de la matriz y las demás los de sesión. |
| `SEC_029_each_role_is_refused_by_every_operation_outside_its_x_roles_and_let_through_by_the_rest` | Matriz: sin credencial, toda operación no anónima responde 401. Luego, para cada rol de tenant, una persona con ese rol llama cada operación **con cada credencial que el contrato acepta** (token y sesión del BFF con `X-CSRF`): fuera de `x-roles` debe recibir 403, y dentro, ni 401, ni 403, ni un error del servidor (≥ 500). |
| `SEC_003_an_operation_with_ids_answers_404_to_the_ids_of_another_tenant` | Aislamiento (07 §2.4): para cada operación con IDs en la ruta, la *query* o el cuerpo, una persona con el mismo rol en los tenants A y B, con cada credencial de A, recibe 2xx con los IDs de A (la *fixture* es válida) y 404 con los de B. Si la operación lleva IDs en el cuerpo, la prueba verifica que el cuerpo de la *fixture* los lleve. Con varios IDs, además, cada uno de B entre los de A debe dar 404: es el BOLA típico, donde el recurso de la ruta es propio y el ID del cuerpo o de la *query* no, y una llave foránea simple no pasa por RLS. |

### Decisiones

- **El documento es el del *host* en ejecución, no el archivo versionado.** Así entran los endpoints de ejemplo, y la prueba de cobertura exige que las operaciones reales sean exactamente las de `openapi/v1.json`.
- **Los endpoints de ejemplo se mapean directamente en el enrutador, no en un grupo.** Un grupo mapeado tan tarde (en un `IStartupFilter`) recibe su propia fuente de endpoints: el enrutamiento la atiende, pero el documento (ApiExplorer) no la ve. La convención de permisos es la misma que el *host* aplica a su grupo.
- **Un endpoint con solo un permiso ya no es anónimo en el contrato.** `AuthenticationOperationTransformer` le pone `bearerAuth` o `bffCookie`, `X-CSRF` en métodos no seguros y las respuestas 401 y 403. Antes solo lo hacía con una política explícita, y un endpoint de módulo (solo `RequiredPermissionMetadata`) habría salido anónimo.
- **Un ID es lo que el contrato publica como UUID, o un escalar (cadena o entero) llamado `id` o `…Id`, o un elemento de una lista `…Ids`.** Se busca en la ruta, la *query* y el cuerpo a cualquier profundidad. Así entra `tenantId` del cuerpo de `switch-tenant`, que el contrato publica como cadena. `ApiOperationTests` lo prueba con un documento sintético que trae todas las formas: `id` a secas, listas de IDs, IDs anidados en objetos y en listas, `$ref`, `allOf`, un ID numérico y un esquema que se refiere a sí mismo.
- **Cuando los IDs nombran tenants de la persona y no datos de un tenant** (`switch-tenant`), una persona de A y de B puede usar B legítimamente. Por eso la *fixture* lo declara (`NamesTenantsOfThePerson`) y el aislamiento llama como persona solo de A: con el ID de B debe recibir 404.
- **Se prueban los roles que una persona puede tener por asignación** en un tenant: EMP, HR, ADM, PAY, AUD, DEV y EXE. El jefe directo y el delegado se derivan (BLK-F1-002), el kiosco es un dispositivo y la plataforma tiene su propio *realm*. Cuando exista su asignación, la suite los incluye sola (filtra `Roles.All`).
- **En un endpoint con solo un permiso se evalúan dos requisitos**, y los dos deben cumplirse: el que agrega `RequireDeclaredPermissions` y la política de respaldo, que también lee `RequiredPermissionMetadata` (sin `IAuthorizeData`, ASP.NET Core combina la política de respaldo con los requisitos del endpoint). Las mutaciones lo muestran: si se abre uno solo, el endpoint sigue cerrado; si se abre `HoldsAsync`, que alimenta a ambos, la suite de la matriz lo detecta.
- **La denegación por permiso es 403.** TST-050 admite 404 o 403 sin revelar existencia. El permiso se evalúa antes que el recurso, así que 403 no revela nada. El alcance por recurso (§4) y el acceso entre tenants responden 404.

## 6. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 05 §8.5 (`PermissionMatrix` estática y versionada), 02 §5.2, 06 ENT-Role, 07 §2.3, D40 (rol), SEC-028 (reglas de la matriz) | `PermissionMatrixTests` (17), `PermissionMatrixTranscriptionTests` (4, con las 29 filas y las 22 acciones de las filas con paréntesis) |
| 06 ENT-Role (`plat.Role`, `plat.RolePermission` sincronizadas desde el código) | `The_catalogue_of_roles_in_plat_is_the_matrix_and_every_migration_restores_it` |
| 06 ENT-RoleAssignment (restricciones), SEC-028 (solo roles de tenant) | `The_constraints_of_role_assignment_refuse_what_06_and_the_catalogue_forbid` |
| 05 §4.6 (roles con alcance y vigencia), SEC-002 (cada tenant los suyos) | `The_roles_of_a_person_are_those_of_the_tenant_of_the_scope_valid_today_in_the_zone_of_mexico_city`, `Outside_a_tenant_the_roles_of_a_person_are_never_read` |
| 05 §8.5 (`HybridCache` 60 s), 05 §4.5 (llave con tenant) | `A_change_of_the_roles_is_effective_within_60_seconds` |
| ADR-016 (migraciones al día con el modelo) | `MigrationsModelTests` |
| 05 §8.5 (`RequirePermission`, `FallbackPolicy`), SEC-028 (denegación por defecto; solo los roles de la matriz) | `SEC_028_an_endpoint_answers_only_to_the_roles_that_the_matrix_gives_its_permission`, `PermissionConventionTests` (3) |
| SEC-024 (un rol que exige segundo factor cuenta solo con él) | `SEC_024_a_role_that_needs_a_second_factor_counts_only_after_it_and_the_session_says_which_count` |
| TST-053 (los roles de otro tenant no cuentan) | `TST_053_a_role_in_another_tenant_never_counts_in_this_one` |
| 07 §1 (`x-permission`), 07 §2.3 (`x-roles` desde la matriz), SEC-029 (cada operación clasificada) | `PermissionContractTests` (2), `Every_operation_declares_its_rf_sec_and_roles_and_the_session_is_not_for_the_kiosk` |
| 05 §4.6 (`EmployeeScope`, `.WhereInScope`) | `EmployeeScopeTests` (8) |
| 05 §4.6 (`IScopeResolver`: unión acotada por la asignación; `T` del jefe y del delegado, D38), SEC-024 (sin segundo factor no hay alcance de RH), D40 (agregados), RF-PLT-007 (el soporte no alcanza por rol) | `The_scope_of_a_permission_is_the_union_of_its_grants_each_bounded_by_its_assignment`, `Without_a_second_factor_a_role_of_HR_reaches_nobody_and_neither_do_a_condition_aggregates_or_a_missing_tenant` |
| 05 §4.6 (`ScopeAuthorizationHandler`, políticas con nombre de permiso), SEC-028 (alcance por recurso; 404 fuera del alcance) | `SEC_028_a_permission_about_one_employee_needs_the_employee_in_its_scope_not_only_the_permission`, `A_policy_is_named_after_each_permission_of_the_matrix_and_any_other_name_is_the_one_the_host_registered`, `The_host_uses_the_permission_policies_and_its_structure_of_the_organization_fails_closed_until_it_has_one`, `SEC_028_one_employee_is_reached_only_inside_the_scope_of_the_assignment_and_otherwise_does_not_exist` |

| TST-050, 07 §2.4, SEC-003 (aislamiento por endpoint con IDs en ruta, *query* o cuerpo), SEC-029 (matriz × OpenAPI; un endpoint nuevo sin cobertura rompe CI) | `TST_050_the_generator_finds_every_id_of_the_path_the_query_and_the_body_at_any_depth`, `ApiOperationTests` (3), `TST_050_every_operation_of_the_document_has_a_fixture_and_the_real_ones_are_those_of_openapi_v1_json`, `SEC_029_each_role_is_refused_by_every_operation_outside_its_x_roles_and_let_through_by_the_rest`, `SEC_003_an_operation_with_ids_answers_404_to_the_ids_of_another_tenant` |
| 07 §7 (una operación con permiso exige credencial; 401 y 403) | `An_operation_with_only_a_permission_requires_a_caller_and_answers_401_and_403` |

SEC-003, SEC-028 y SEC-029 están registrados en `tools/gates/implemented-sec.txt` (TST-093).

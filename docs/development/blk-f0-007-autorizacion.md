# BLK-F0-007 — Autorización por permiso y alcance

> **Estado (1-dic-2026):** el bloque va en PR apilados:
> 1. **7a** — `PermissionMatrix`: los roles de 02 §5.2 (más `ExecutiveViewer`, D40) y la matriz de 07 §2.3 como permisos con alcance, en código y con sus invariantes probadas (§1).
> 2. **7b** — La base: `plat.Role` y `plat.RolePermission` sincronizadas desde la matriz, `org.RoleAssignment` con RLS y la carga de los roles de una persona por solicitud con `HybridCache` (60 s) (§2).
> 3. **7c** — La aplicación en la API: `RequirePermission` con denegación por defecto (`FallbackPolicy`), `x-permission` y `x-roles` en el contrato (cada operación anónima, de sesión o con permiso) y roles y permisos efectivos en `/me/session`.
> 4. **7d** — El alcance y las suites generadas: `IScopeResolver`, `EmployeeScope` y `.WhereInScope` (interfaces y dobles de prueba; las tablas de cierre llegan con BLK-F1-002), `ScopeAuthorizationHandler`, y el generador de TST-050 desde `openapi/v1.json`: matriz (SEC-029) y aislamiento (SEC-003) sobre endpoints de ejemplo.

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

## 3. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 05 §8.5 (`PermissionMatrix` estática y versionada), 02 §5.2, 06 ENT-Role, 07 §2.3, D40 (rol), SEC-028 (reglas de la matriz) | `PermissionMatrixTests` (17), `PermissionMatrixTranscriptionTests` (4, con las 29 filas y las 22 acciones de las filas con paréntesis) |
| 06 ENT-Role (`plat.Role`, `plat.RolePermission` sincronizadas desde el código) | `The_catalogue_of_roles_in_plat_is_the_matrix_and_every_migration_restores_it` |
| 06 ENT-RoleAssignment (restricciones), SEC-028 (solo roles de tenant) | `The_constraints_of_role_assignment_refuse_what_06_and_the_catalogue_forbid` |
| 05 §4.6 (roles con alcance y vigencia), SEC-002 (cada tenant los suyos) | `The_roles_of_a_person_are_those_of_the_tenant_of_the_scope_valid_today_in_the_zone_of_mexico_city`, `Outside_a_tenant_the_roles_of_a_person_are_never_read` |
| 05 §8.5 (`HybridCache` 60 s), 05 §4.5 (llave con tenant) | `A_change_of_the_roles_is_effective_within_60_seconds` |
| ADR-016 (migraciones al día con el modelo) | `MigrationsModelTests` |

SEC-003, SEC-028 y SEC-029 entran a `tools/gates/implemented-sec.txt` al cerrar el bloque (parte 7d), con la denegación por defecto (7c) y las suites generadas (7d).

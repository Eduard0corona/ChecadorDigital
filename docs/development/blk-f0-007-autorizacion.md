# BLK-F0-007 — Autorización por permiso y alcance

> **Estado (1-dic-2026):** el bloque va en PR apilados:
> 1. **7a** — `PermissionMatrix`: los roles de 02 §5.2 (más `ExecutiveViewer`, D40) y la matriz de 07 §2.3 como permisos con alcance, en código y con sus invariantes probadas (§1).
> 2. **7b** — La base y la aplicación: `plat.Role` y `plat.RolePermission` sincronizadas desde la matriz, `org.RoleAssignment` con RLS, carga de roles por solicitud con `HybridCache` (60 s), `RequirePermission` con denegación por defecto (`FallbackPolicy`), `x-permission` y `x-roles` en el contrato, y roles y permisos efectivos en `/me/session`.
> 3. **7c** — El alcance y las suites generadas: `IScopeResolver`, `EmployeeScope` y `.WhereInScope` (interfaces y dobles de prueba; las tablas de cierre llegan con BLK-F1-002), `ScopeAuthorizationHandler`, y el generador de TST-050 desde `openapi/v1.json`: matriz (SEC-029) y aislamiento (SEC-003) sobre endpoints de ejemplo.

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

## 2. Trazabilidad

| ID | Prueba(s) |
|---|---|
| 05 §8.5 (`PermissionMatrix` estática y versionada), 02 §5.2, 06 ENT-Role, 07 §2.3, D40 (rol), SEC-028 (reglas de la matriz) | `PermissionMatrixTests` (15), `PermissionMatrixTranscriptionTests` (3, con las 29 filas) |

SEC-003, SEC-028 y SEC-029 entran a `tools/gates/implemented-sec.txt` al cerrar el bloque (parte 7c), con la denegación por defecto y las suites generadas.

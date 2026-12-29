# BLK-F0-004 — Persistencia multi-tenant con RLS

> **Estado (29-nov-2026):** el bloque va en dos PR. El primero entrega la persistencia, la RLS y el DbMigrator con su compuerta de cobertura. El segundo entrega las tablas append-only, los roles con sus permisos por tabla y la auditoría SQL, con TST-046; esa parte está en §10.

## 1. Qué se entregó

| Pieza | Dónde | Qué hace |
|---|---|---|
| `ITenantOwned` | `Jornada.SharedKernel` | Marca de toda entidad de negocio: su tabla lleva `TenantId`. |
| `ITenantContext` | `Jornada.Application` | El tenant del flujo actual. Sale solo del token o la sesión BFF validados (BLK-F0-006), o del mensaje o job (BLK-F0-005). |
| `TenantScope` | `Jornada.Infrastructure/Tenancy` | Ámbito `AsyncLocal`. Se puede anidar con el mismo tenant; otro tenant dentro del mismo flujo se rechaza. |
| `TenantDbContext` | `Jornada.Infrastructure/Persistence` | Base de todo `DbContext` de módulo. Su `OnModelCreating` es sellado y aplica el filtro con nombre `"Tenant"` (EF Core 10) a toda entidad `ITenantOwned`. Una entidad con `TenantId` que no es `ITenantOwned` rompe el modelo. |
| `TenantSessionContextInterceptor` | ídem | En cada apertura de conexión ejecuta `sp_set_session_context … @read_only = 1`. Sin tenant no fija nada, y la RLS falla cerrada. |
| `TenantStampingInterceptor` | ídem | Al guardar estampa el tenant del ámbito en las entidades nuevas. Lanza excepción si no hay ámbito o si una entidad agregada, modificada o borrada es de otro tenant. |
| `UnitOfWorkConnection` + `SqlUnitOfWork` | ídem | Una conexión y una transacción por comando, compartidas por los contextos del ámbito (05 §3.5). Rechaza comandos anidados. |
| `UnitOfWorkStartupGuard` | ídem | Un *host* de Production no arranca sin unidad de trabajo transaccional (ninguna, o la *pass-through*). |
| `AddJornadaPersistence`, `AddTenantDbContext<T>` | ídem | Registro en DI. La cadena de conexión `ConnectionStrings:Sql` se lee al primer uso. Los contextos nunca usan *pool*. Api y Worker ya lo registran. |
| `db/security/010_rls.sql` | raíz | Función de predicado, y política regenerada por introspección en cada despliegue. |
| `Jornada.DbMigrator` | `src/Hosts` | Orden de 06 §9.1: migraciones por módulo (`ISchemaMigration`; ninguna todavía), luego los scripts de `db/security` incrustados en una transacción, luego la compuerta de cobertura. Termina con código distinto de cero si falla. |
| `Jornada.IntegrationTests` | `tests/` | SQL Server 2022 (CU27-GDR2) en Testcontainers, con una base nueva por prueba. |

## 2. Cómo se hizo

- **Dos capas que se prueban por separado.** Cada prueba de EF también muestra que la RLS sola habría bastado: `IgnoreQueryFilters(["Tenant"])` devuelve lo mismo, porque el predicado de la base filtra igual.
- **El SQL a mano vive en clases `*Reader`.** Hay tres: `SessionContextReader`, `SecurityScriptsReader` y `RlsCoverageReader`. La regla 5 de 05 §3.4 limita el SQL crudo a las clases `*Reader` revisadas, y la prueba de arquitectura la aplica a todo ensamblado, *hosts* incluidos. Los tres nombres llevan el sufijo para cumplir la regla tal como está, sin debilitarla, y su documentación explica por qué.
- **La política se regenera completa.** Una tabla nueva con `TenantId` queda cubierta en el siguiente despliegue sin escribir SQL. La compuerta revisa lo que quedó: el filtro y los tres bloqueos con `fn_TenantPredicate` en una política activa, más la lista cerrada de tablas exentas de 06 §4.2.
- **Pruebas sobre el entregable real.** El DbMigrator se ejecuta como proceso, igual que en el *pipeline*, y la prueba comprueba su código de salida. El contrato de la unidad de trabajo es una clase abstracta reutilizable (`UnitOfWorkContractTests`).
- **Regla 3 con `TenantDbContext`.** La prueba sobre la solución real construye los contextos con `TenantContexts.Create`, un doble de `ITenantContext`. El fixture `FxR3Tenant` prueba que así se reporta su tabla en otro esquema, y que la fábrica por omisión lo reporta como "no se pudo construir" en vez de saltarlo.

## 3. Trazabilidad

| ID | Prueba |
|---|---|
| TST-048 (SEC-002) | `RlsCoverageTests`: cobertura con filtro y 3 bloqueos; tabla nueva; tabla temporal y su historia; tabla exenta no listada; código de salida del proceso |
| TST-049 (SEC-002) | `TenantIsolationTests`: `SELECT` sin `WHERE` por tabla cubierta (la lista sale del catálogo), sin contexto da 0 filas, error 33504 al insertar o mover, contexto de solo lectura (error 15664). `TenantDbContextTests`: filtro y RLS por separado |
| TST-051, parte de conexión (SEC-002) | `ConnectionPoolTests`: un *pool* de tamaño 1 alterna tenants sin fuga; una conexión reabierta fuera de ámbito no lleva tenant |
| 05 §3.5, contrato de `IUnitOfWork` | `SqlUnitOfWorkContractTests`, con los cuatro puntos |
| 05 §4.3 | `TenantScopeTests`, `UnitOfWorkStartupGuardTests`, `TenantDbContextTests` (estampado y modelo) |
| 05 §3.4 regla 3 | `R3_builds_a_context_on_tenant_db_context_with_the_tenant_double_and_reports_its_table_in_another_schema` |

SEC-002 queda en `tools/gates/implemented-sec.txt`, con pruebas nombradas `SEC_002_…`.

## 4. Dependencias nuevas

| Paquete | Versión | Licencia | Para qué |
|---|---|---|---|
| `Testcontainers.MsSql` (y sus dependencias: `Testcontainers`, `Docker.DotNet.Enhanced`, `SharpZipLib`, `BouncyCastle.Cryptography`) | 4.17.0 | MIT | Solo pruebas: SQL Server en contenedor (05 §3.4.1 lo prevé así) |
| `Microsoft.Extensions.Hosting.Abstractions` | 10.0.15 | MIT | `IHostedService` e `IHostEnvironment` en `Jornada.Infrastructure` |
| `Microsoft.EntityFrameworkCore.SqlServer` en el runtime | 10.0.15 (ya estaba) | MIT | Ahora la usan `Jornada.Infrastructure`, Api, Worker y DbMigrator. Trae `Microsoft.Data.SqlClient` 6.1.7 y, con él, dos transitivas de licencia de Microsoft no permisiva: **`Microsoft.Data.SqlClient.SNI.runtime` 6.0.3** y **`Microsoft.Identity.Client.NativeInterop` 0.20.6** (vía `Microsoft.Identity.Client.Broker`). Excepción de versión exacta aprobada por el dueño, ver §7 |

## 5. `SUPUESTO:` principales

- **La unidad de trabajo rechaza los comandos anidados** (punto 3 del contrato). Es la opción conservadora, y con ella deja de existir el problema de auditar un comando anidado antes del *commit* externo (pregunta 5 de BLK-F0-003).
- **Sin estrategia de reintento de fallas transitorias.** Reintentar exige volver a correr el comando completo con los *change trackers* limpios. Se agrega con el despliegue.
- **La conexión de lectura `SqlRead` (05 §3.5) no se agrega todavía.** No hay consultas pesadas ni `*Reader` de módulo que la usen.
- **Las tablas de historia temporal o de ledger llevan solo el filtro.** SQL Server rechaza predicados de bloqueo sobre ellas (error 33510, reproducido) y tampoco admiten DML directo. Ver §8.
- **La base de datos no la crea el migrador.** En Azure la crea la IaC (BLK-F0-008); en desarrollo, un comando del README.
- **La imagen de SQL Server queda fijada en `2022-CU28-ubuntu-22.04`**, la misma en `compose.yaml` y en las pruebas, como la nota de BLK-F0-003 dejó pendiente.
  - **Actualización (diciembre de 2026):** Microsoft retiró de MCR la CU28 (su etiqueta y su digest responden `manifest unknown`, y ya no aparece en la lista de etiquetas). La imagen pasa a `2022-CU27-GDR2-ubuntu-22.04` (16.0.4315.2, publicada el 22 de octubre de 2026), que es la misma a la que hoy apunta `2022-latest`. Se cambió en los tres lugares a la vez: `compose.yaml`, `SqlServerFixture` y el job de E2E de `ci-frontend.yml` (fijado por digest).

## 6. Limitaciones conocidas

- **El despacho de eventos de dominio no está todavía.** El interceptor de `SaveChanges` que despacha antes del *commit* (05 §3.5) llega con el primer bloque cuyos agregados los emitan.
- **No hay `TenantResolutionMiddleware`.** Sacar el tenant del token es parte de BLK-F0-006, y el `TenantScope` por mensaje o job, de BLK-F0-005.
- **La compuerta reconoce el predicado por su definición normalizada**, exactamente `([Security].[fn_TenantPredicate]([TenantId]))`, como la guarda SQL Server sin importar cómo se escribió. Una función de otro esquema, otra cuyo nombre empieza igual, o la función correcta sobre otra columna no cuentan como cobertura: falla cerrado (MINOR de la revisión de Eduard0corona/ChecadorDigital#48).

## 7. Excepciones de licencia (resuelto)

El dueño las aprobó el **2026-11-29**, ambas de **versión exacta**, y quedaron declaradas en la descripción de Eduard0corona/ChecadorDigital#46 (D52: las licencias se revisan por dependencia en el PR). Las dos llegan por `Microsoft.Data.SqlClient` 6.1.7, que exige EF Core 10.0.15. Cada actualización de SqlClient vuelve a pedir aprobación.

**Actualización (11-dic-2026):** EF Core 10.0.16, la entrega que corrige la vulnerabilidad alta GHSA-fq9x-gv3c-8fxr, exige `Microsoft.Data.SqlClient` 6.1.8 (MIT). La 6.1.8 pide las mismas `SNI.runtime` 6.0.3 y `Microsoft.Identity.Client.Broker` 4.84.2 (que trae `NativeInterop` 0.20.6), así que las dos versiones de la excepción no cambian. Como cada actualización de SqlClient vuelve a pedir aprobación, se pidió en Eduard0corona/ChecadorDigital#343, y el dueño aprobó la 6.1.8 el **2026-12-11**.

| Paquete | Versión | Licencia | Notas |
|---|---|---|---|
| `Microsoft.Data.SqlClient.SNI.runtime` | 6.0.3 | Microsoft Software License Terms. `LICENSE.txt` con SHA-256 `9335e8ba…932a` | El mismo texto que la 6.0.2 aprobada en BLK-F0-003. Es la capa de red nativa de SqlClient |
| `Microsoft.Identity.Client.NativeInterop` | 0.20.6 | Microsoft Software License Terms. `LICENSE` con SHA-256 `0fe665c2…14e3`. Prohíbe compartirlo, distribuirlo o arrendarlo | Lo trae `Microsoft.Identity.Client.Broker`, dependencia de SqlClient. Es el *broker* de inicio de sesión de escritorio; en Linux no se carga. Al principio se omitió en #46 y se declaró al revisar los transitivos del runtime |

Ninguno de los dos se distribuye a terceros: corren solo en los servidores propios en Azure, y ni la app móvil ni la web los llevan.

### Permisos de los procedimientos de retención: firma de módulo (decidido por el dueño el 2026-11-29)

El paquete normativo se contradecía:
- **05 §4.4 (SEC-004):** sobre las tablas append-only, la retención actúa «solo mediante procedimiento».
- **06 §8:** los procedimientos de `retention` son propiedad de `jornada_retention_role`, sin `EXECUTE AS OWNER`.

Con dueños distintos (el rol contra `dbo`), la cadena de propiedad se rompe y SQL Server valida cada `DELETE` o `UPDATE` con los permisos de quien llama. La revisión de Eduard0corona/ChecadorDigital#47 lo encontró en las tablas AppendOnly y después en las Mutable, Projection y ContentImmutable que tocan `usp_PurgeTenant` y `usp_DissociateEmployee`.

**Decisión del dueño: firma de módulo.** Cada procedimiento de `retention` se firma con un certificado (`ADD SIGNATURE … BY CERTIFICATE`). El usuario creado desde ese certificado recibe solo el DML que ese procedimiento necesita. `jornada_retention_role` recibe `EXECUTE` sobre los procedimientos y ningún DML directo fuera de las tablas Suppressible (06 §5.1). Así se cumplen los dos textos.

**Qué hace este bloque:**
- El generador no le da al rol de retención nada sobre las tablas AppendOnly, Mutable, Projection ni ContentImmutable.
- En las Suppressible sí le da `UPDATE` y `DELETE` directos, como piden 06 §5.1 y 05 §4.4.
- Las pruebas montan un procedimiento firmado igual que lo hará el bloque de retención: esquema `retention` del rol, certificado con contraseña aleatoria por corrida y usuario del certificado con `DELETE`. Comprueban que el rol no puede borrar directo (229), que el procedimiento firmado sí puede con la bandera, y que el trigger sigue decidiendo: `IS_MEMBER` evalúa a quien llama aunque esté dentro del procedimiento firmado.

**Qué queda para el bloque de retención:**
- los procedimientos;
- su certificado, en Key Vault o generado y desechado en el despliegue;
- volver a firmar cuando cambie un procedimiento (un cambio invalida la firma);
- los `GRANT` del usuario del certificado.

La precisión de 05 §4.4 y 06 §5.1/§8 va al PR de documentación.

## 8. Cambios a docs propuestos (PR de documentación aparte)

- **06 §4.1 (script de referencia) y §4.3 punto 1 (compuerta), y TST-048 en 11.** Una tabla de historia temporal o de ledger lleva solo el **filtro**, no "filtro + 3 bloqueos": SQL Server rechaza los bloqueos sobre ella (error 33510). El script de referencia de 06 falla en cuanto exista una tabla temporal con `TenantId`.
- **06 §4.1: sin tablas cubiertas, no se crea la política.** `CREATE SECURITY POLICY` exige al menos un predicado, y el script de referencia concatenaría `NULL`.
- **05 §3.4 regla 5.** Precisar que el SQL de infraestructura revisado (contexto de sesión, scripts del migrador, consultas al catálogo) también vive en clases `*Reader`, o nombrar esas excepciones.
- **06 §9.1.** La especificación de auditoría de base corre fuera de la transacción de `db/security` (error 574).
- **05 §4.4, 06 §5.1 y 06 §8: firma de módulo en los procedimientos de `retention`** (decisión del dueño, §7). El rol de retención recibe `EXECUTE` y ningún DML directo fuera de las Suppressible. Cada procedimiento lleva sus permisos por un certificado.

Todo esto está en Eduard0corona/ChecadorDigital#48.

## 10. Segunda parte: append-only, roles, permisos y auditoría (TST-046, SEC-004, SEC-005)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `db/security/020_roles.sql` | raíz | Crea los roles `jornada_app_role`, `jornada_worker_role` (miembro del primero), `jornada_identity_role`, `jornada_retention_role` y `jornada_reader_role`. Ninguno recibe DDL ni `ALTER ANY SECURITY POLICY`. Los usuarios contenidos de Entra los crea la IaC de cada entorno (BLK-F0-008). |
| `db/security/table-classes.json` | raíz | La clase de cada tabla de negocio (06 §5.1): `AppendOnly`, `ContentImmutable`, `Suppressible`, `Projection` o `Mutable`. Hoy está vacío; cada bloque agrega sus tablas en el mismo PR que las crea. |
| `PermissionScriptBuilder` | DbMigrator | Por cada tabla clasificada genera, en este orden, dentro de la transacción de seguridad: `REVOKE` de todo a los roles, el `DROP` del trigger de otra clase, los `GRANT` de su clase, el `DENY UPDATE, DELETE` (append-only) y el trigger. Nunca otorga `UPDATE` ni `DELETE` a nivel de esquema. |
| Trigger `TR_<tabla>_AppendOnly` | generado | `INSTEAD OF UPDATE, DELETE`, de la plantilla de 06 §5.2. Lanza el error 51000 salvo un `DELETE` del rol de retención con `Jornada.PurgeMode` (`TenantPurge` o `Archive`; `Retention` en las de vida limitada). |
| Trigger `TR_<tabla>_ContentImmutable` | generado | `AFTER UPDATE`: lanza el error 51001 si cambia una columna fuera de `mutableColumns` y `setOnceColumns`. Las columnas `rowversion` no cuentan: SQL Server las cambia en cada `UPDATE` (BLK-F1-004 parte 4d-1). Una columna de `setOnceColumns` (BLK-F1-028 parte 28f-2a-1) conserva su `GRANT UPDATE`, pero el *trigger* une `inserted` y `deleted` por la llave primaria y lanza el error 51002 si ya tenía un valor y la actualización deja otro, incluido nulo. |
| `AuditSpecificationReader` | DbMigrator | Especificación `JornadaAppendOnlyAudit` (`UPDATE`, `DELETE` por `public` en cada tabla append-only) sobre la auditoría de servidor `JornadaAudit`. Se aplica fuera de la transacción, porque SQL Server no la admite dentro (error 574). En Azure SQL Database no hace nada: allí la configura la IaC. |
| Compuerta de clasificación | DbMigrator | Una tabla de negocio sin clasificar hace fallar el despliegue; tampoco recibe permisos (falla cerrada). |

**Pruebas:**
- `AppendOnlyTests` (TST-046):
  - los roles de la app insertan, pero `UPDATE` y `DELETE` dan error 229, y la auditoría registra los cuatro intentos con `succeeded = 0`;
  - el `DENY` de tabla gana sobre un `GRANT` de esquema puesto por error;
  - ni el dueño de la base modifica una fila (el trigger lanza 51000);
  - solo la retención con la bandera de purga borra, y nunca actualiza;
  - una tabla de contenido inmutable solo acepta cambios en sus columnas de estado;
  - una tabla que cambia de clase no conserva nada de la anterior.
- `DatabasePermissionsTests` (SEC-004):
  - ningún rol tiene DDL ni `ALTER ANY SECURITY POLICY`;
  - el rol de lectura solo lee.

**`SUPUESTO:` de esta parte:**
- Las tablas de los esquemas exentos (`plat`, `identity`, `outbox`, `hangfire`) no se clasifican en `table-classes.json`. Sus permisos llegan con sus bloques (BLK-F0-005 en adelante).
- Los procedimientos de `retention` (`usp_PurgeTenant` y los demás) llegan con el bloque de retención, firmados con certificado (§7). Mientras tanto, la prueba monta un procedimiento firmado de muestra en el esquema `retention`. Al rol nunca se le da `DELETE` directo sobre una tabla append-only.
- En SQL Server, la auditoría de servidor `JornadaAudit` la crea quien administra el servidor; el migrador solo agrega la especificación de la base.

**Mutaciones:** diez, todas detectadas:
- sin `DENY`;
- sin trigger append-only;
- un trigger que permite `UPDATE` en purga, o que ignora la bandera;
- sin `REVOKE`;
- sin trigger de contenido;
- el rol de lectura con `INSERT`;
- sin auditoría;
- la compuerta de clasificación apagada;
- un rol con `ALTER ANY SECURITY POLICY`.

La de `REVOKE` se escapó en la primera pasada: un `GRANT` reemplaza al `DENY` previo, así que hacía falta un cambio de clase que *quite* permisos (de Mutable a Suppressible).

## 11. MINOR de la revisión de la primera parte (Eduard0corona/ChecadorDigital#46)

| Hallazgo | Cambio | Prueba |
|---|---|---|
| `BeginAsync` fuera del `try/finally` de `SqlUnitOfWork`: una falla después de abrir la conexión la dejaba abierta y sin tenant en la sesión | `BeginAsync` pasa adentro del `try`, así que `EndAsync` la cierra | `A_command_that_fails_right_after_opening_the_connection_closes_it_…` (cancelación justo al abrir) |
| Sin prueba para un contexto creado dentro de un comando | Prueba nueva; `TenantDbContext` sella `OnConfiguring`, porque `Enlist` inicializa el contexto desde el constructor base, antes del cuerpo del constructor derivado | `A_context_first_resolved_inside_a_command_joins_its_transaction_and_rolls_back_with_it` |
| La compuerta sin prueba negativa para una historia sin filtro ni para una política deshabilitada | Dos casos negativos | `SEC_002_the_history_table_…_and_a_history_without_the_filter_is_a_hole`, `SEC_002_a_disabled_policy_covers_nothing_…` |
| TST-049 pasaba en vacío si la política no cubría ninguna tabla | Control `ShouldContain("[sample].[SampleRecord]")` antes del ciclo | `SEC_002_a_select_without_where_on_every_covered_table_…` |

**Mutaciones:** cinco, todas detectadas:
- `BeginAsync` fuera del `try`;
- `Enlist` sin `UseTransaction`;
- la compuerta sin `is_enabled = 1`;
- la compuerta excluye las tablas de historia;
- la lista de tablas cubiertas vacía.

## 12. Hallazgos de la revisión de la segunda parte (Eduard0corona/ChecadorDigital#47)

| Severidad | Hallazgo | Cambio | Prueba |
|---|---|---|---|
| BLOCKER | TST-049 recorría las tablas que tenían filtro y aceptaba un subconjunto: una tabla vacía, o una que perdió el filtro, pasaba sin comprobar nada | Recorre todas las tablas de negocio con `TenantId` (el universo de la compuerta), siembra filas de A y de B en cada una y exige la coincidencia exacta; la prueba sin tenant verifica antes que la tabla tiene filas | `SEC_002_a_select_without_where_on_every_tenant_table_…`, `SEC_002_without_a_tenant_in_the_session_every_tenant_table_returns_no_row` |
| MAJOR | `jornada_retention_role` no tenía `DELETE` en las tablas append-only: como los procedimientos de retención no usan `EXECUTE AS OWNER` (06 §8), la purga fallaba con 229 antes del trigger | Primero, un `DELETE` directo provisional. Luego, por decisión del dueño (§7), firma de módulo: el rol no tiene `DELETE` directo y el procedimiento firmado lleva el permiso | `SEC_005_only_the_retention_role_through_a_signed_procedure_with_the_purge_flag_…` |
| MAJOR | Las pruebas no ejercitaban la condición `IS_MEMBER` del trigger ni el rechazo del modo `Retention` en una tabla sin `retentionDelete` | Con la bandera puesta, el dueño recibe 51000 y la aplicación 229; prueba nueva con una tabla de vida limitada | `SEC_005_only_the_retention_role_…`, `SEC_005_the_retention_mode_deletes_only_from_an_append_only_table_of_limited_life` |
| MINOR | La compuerta de clasificación contaba `<esquema>.__EFMigrationsHistory` como tabla de negocio | Se excluye por nombre (`TenantDbContext.MigrationsHistoryTableName`); la aplicación no recibe permisos sobre ella | `The_migrations_history_table_of_a_module_is_not_a_business_table_to_classify` |
| MINOR | Las notas de licencia de los fixtures decían que ninguno trae el proveedor | `FxR3Tenant` lo trae por `Jornada.Infrastructure`, dentro de la excepción aprobada | — |
| MAJOR (2.ª pasada) | La prueba de SEC-004 solo leía `fn_my_permissions(NULL, 'DATABASE')`: un `ALTER` o `CONTROL` sobre un esquema o una tabla pasaba inadvertido, y nunca intentaba el DDL | También lee los permisos sobre los esquemas `sample` y `Security` y sobre cada tabla, e intenta `ALTER TABLE`, `DISABLE TRIGGER` y `ALTER SECURITY POLICY` con cada rol; al final verifica que nada cambió | `SEC_004_no_role_of_the_application_can_alter_the_security_policy_or_the_schema` |
| MINOR (2.ª pasada) | El rol de lectura no se probaba con `UPDATE` | Se agrega el intento (229) | `SEC_004_the_reader_role_only_reads_…` |
| MAJOR y MINOR (2.ª pasada) | Los procedimientos de retención también necesitarían permisos en las tablas Mutable, Projection y ContentImmutable, y el `DELETE` directo deja de cumplir «solo mediante procedimiento» (05 §4.4) | El dueño decidió la firma de módulo (§7). Se quita el `DELETE` directo; los permisos de cada procedimiento llegan con el bloque de retención | `SEC_005_only_the_retention_role_through_a_signed_procedure_…`, `SEC_005_the_retention_mode_…` |

**Mutaciones:** siete, todas detectadas:
- `SampleEvent` sin filtro;
- sembrar solo `SampleRecord`;
- el rol de retención sin `DELETE`;
- el trigger sin `IS_MEMBER`;
- el trigger que acepta siempre `Retention`;
- el trigger sin `NOT EXISTS (inserted)`;
- la compuerta que clasifica el historial de EF.

La primera se escapaba con la lista de tablas tomada de los predicados: quitarle el filtro a una tabla la sacaba de la lista.

**Segunda pasada:** tres mutaciones más, todas detectadas:
- `GRANT ALTER ON SCHEMA::sample` a la app;
- `GRANT CONTROL` de una tabla a un rol;
- el rol de lectura con `UPDATE`.

**Firma de módulo:** cinco mutaciones más, todas detectadas:
- volver a dar `DELETE` directo al rol de retención;
- el trigger sin `IS_MEMBER`;
- el trigger que acepta siempre `Retention`;
- el trigger sin `NOT EXISTS (inserted)`;
- de control, el procedimiento sin firma.

## 13. Tiempo de la suite de integración: plantillas por combinación de migraciones (24-dic-2026)

**Síntoma.** El job `backend` de CI pasó de 40-45 min a 60 min tras #518, a 76 min en #519 y a más de 90 min (cancelado por `timeout-minutes`, sin prueba roja) en main 9548f99 y en el PR #520. En local (4 CPU) las de integración tardaban 97 min 36 s.

**Causa.** Desde BLK-F1-033 (#515, #518, #519) cada corrida de `DatabaseMigrator` firma otra vez los procedimientos de `retention`: crea un certificado nuevo por cada uno de los 10 del inventario (06 §9.1, rotación `PerDeployment`). `CREATE CERTIFICATE` genera una llave RSA y cuesta unos 0.6 s de CPU de SQL Server. Una migración del producto completo pasó de unos 3 s a 12-19 s, y una segunda corrida sobre la misma base, de 1.5 s a 9-11 s. Las pruebas corrían el migrador una vez por prueba (`TestDatabase.CreateAsync`) y dos en cada prueba de la API: la base de identidad y luego `ApiServer.StartAsync`, que la migraba otra vez con los esquemas de la API. Con 4 hilos y SQL Server al límite de CPU, la suma de las duraciones de las pruebas era de 23 054 s. `StructureEndpointsTests`, una sola colección de 164 pruebas en serie, sumaba 86 min.

**Cambio (solo en el soporte de pruebas).**
- `SqlServerFixture.CreateDatabaseFromTemplateAsync`: la primera petición de cada combinación de migraciones (y de `READ_COMMITTED_SNAPSHOT`) crea una base, la llena con el migrador real, la respalda en el contenedor (`BACKUP ... COPY_ONLY`) y la borra. Cada prueba recibe su propia copia restaurada con un nombre nuevo (unos 0.4 s) y la sigue borrando al terminar. Una plantilla que falla no se guarda.
- `TestDatabase.CreateAsync` con RLS usa esa plantilla: las tablas de ejemplo y luego el migrador, como antes, pero una vez por combinación. Sin RLS no cambia.
- `ApiServer.StartAsync`: si nada ha usado el `IdentityServer` desde `StartAsync` (ni su base, ni su host, ni su cadena de conexión), su base se reemplaza, con el mismo nombre, por la copia de la plantilla de identidad + API. Luego se registran otra vez los clientes OIDC y el usuario del login del host. Así queda la base que da un despliegue que migra todos los módulos antes de arrancar los hosts. Si la prueba ya usó la identidad, como SEC-024, que pregunta a la identidad sola sin el esquema `org`, el migrador corre en el lugar como antes. Esa migración incremental sigue cubierta.

No se saltó, desactivó ni puso en cuarentena ninguna prueba, ni se quitó ninguna aserción. Las pruebas que prueban el migrador (`RetentionSignatureTests`, `RlsCoverageTests`, `AppendOnlyTests`, etc.) lo siguen llamando ellas mismas sobre su base.

**Resultado en local (4 CPU, misma máquina).** De 97 min 36 s a 26 min 51 s, con 1 467 de 1 467 en verde. La suma de duraciones bajó de 23 054 s a 6 099 s, y `StructureEndpointsTests` de 5 143 s a 1 461 s. `timeout-minutes: 90` se queda.

**Rollback.** Revertir el PR. Las pruebas vuelven a migrar una base por prueba.

## 9. Rollback

Revertir el *squash* del PR. No hay tablas de negocio ni datos. Una base ya migrada conserva la política y la función de RLS, que no estorban: las tablas cubiertas no existen sin los módulos. Se pueden quitar con `DROP SECURITY POLICY Security.TenantIsolation; DROP FUNCTION Security.fn_TenantPredicate;`.

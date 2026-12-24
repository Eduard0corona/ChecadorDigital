# ADR-IMP-015 · Procedimientos firmados de `retention` para toda la supresión y para la tubería de datos personales

## Contexto

- D56 exige que la supresión y la retención pasen por procedimientos firmados, con ejecución limitada y sin DML directo. ADR-004 no cambia.
- El PR de documentación #48 fijó el mecanismo en 06 §8 y §9.1 con cuatro decisiones del dueño, todas sin `D##` nueva (`registro-de-aprobaciones.md` §3):
  - 29-nov-2026, ratificada el 12-dic-2026: la firma de módulo con certificado;
  - 17-dic-2026: `jornada_retention_owner` es dueño del esquema;
  - 19-dic-2026: el alcance. D56 prevalece sobre el DML directo de las Suppressible, `PA-021-19` va por procedimientos firmados, `identity.TenantMembership` va por un procedimiento con contexto de tenant y el DbMigrator verifica las firmas;
  - 22-dic-2026: las tres preguntas que dejó la del 19-dic.
- La resolución del 19-dic-2026 pidió a BLK-F1-033 un ADR de implementación vinculado a D56 y ADR-004, antes del primer *host* operativo. La del 22-dic-2026 pidió registrar sus decisiones en este ADR.
- Lo que hay hoy en `main` (verificado al 22-dic-2026):
  - `src/Hosts/Jornada.DbMigrator/PermissionScriptBuilder.cs` (caso `Suppressible`) concede a `jornada_retention_role` `SELECT`, `UPDATE` y `DELETE` directos sobre las tablas Suppressible;
  - no existe ningún procedimiento firmado de `retention`;
  - la tubería (`PersonalDataPipeline`, `LegalHoldQueries`, `AuditTrail`, `AuditChain`) lee y escribe con EF Core;
  - la ayuda de prueba `CreateSignedPurgeProceduresAsync` (`tests/Jornada.IntegrationTests/AppendOnlyTests.cs`) crea `retention` a nombre del rol.

## Decisión

1. **Procedimientos firmados para la tubería** (19 y 22-dic-2026). El rol no recibe concesiones directas ni permisos generales. Todo su acceso pasa por procedimientos firmados de `retention`:
   - los objetos de `PA-021-19` de 06 §8;
   - la actualización de `compl.RetentionRun.SummaryJson`;
   - la lectura de las adscripciones de `org` estrictamente necesarias para `IsHeld()`;
   - la escritura de `compl.AuditEntry`, `compl.AuditEntryNetwork` e `integ.AuditChainHead`.

   Cada procedimiento valida el tenant y el alcance.
2. **La bitácora conserva su forma y su transacción** (22-dic-2026):
   - el hash de `jornada-audit/v1` se sigue calculando en C# (ADR-IMP-003, ADR-IMP-004);
   - en la misma transacción quedan la lectura de la cabeza con su control de concurrencia (hoy `UPDLOCK, ROWLOCK, HOLDLOCK` en `AuditChain`), la escritura de la entrada y el avance de la cadena;
   - se prueban carreras, reversión y acceso cruzado (TST-119 (k)).
3. **Habilitación separada de la resolución documental** (22-dic-2026). No se habilitan purgas reales con el rol mientras conserve DML directo sobre las Suppressible. Antes:
   - se migran consumidores y permisos;
   - se retiran las concesiones residuales;
   - se verifican con el rol real las firmas, el legal hold y las pruebas.

   Mientras tanto se permite preparar el *host* deshabilitado y hacer simulacros aislados con datos sintéticos. La transición no acredita el piloto ni sustituye TST-073, TST-098 ni TST-119.
4. **Certificados** (19 y 22-dic-2026):
   - cada firma aporta solo los permisos de su procedimiento;
   - un certificado se comparte únicamente entre procedimientos con permisos efectivos idénticos por objeto y operación, la misma finalidad, el mismo ámbito de confianza y el mismo ciclo de rotación;
   - si divergen, se separan los certificados antes de ampliar privilegios.
5. **Inventario procedimiento–certificado–permisos** (22-dic-2026). Se documenta en la sección siguiente y el DbMigrator lo comprueba en su paso de verificación de firmas (06 §9.1). Una discrepancia detiene el despliegue con código de salida distinto de cero.

## Inventario procedimiento–certificado–permisos

Los PR de código de BLK-F1-033 agregan una fila por procedimiento al crearlo, con su certificado, la finalidad, el ámbito de confianza, el ciclo de rotación y los permisos efectivos del usuario del certificado por objeto y operación. Esta tabla es la referencia que se revisa. La copia que lee el DbMigrator es `db/retention/inventory.json` (definida por la parte 33g-1a, PR de `blk/f1-033-retencion-firmada`): una prueba (`RetentionInventoryTests`) exige que las dos digan lo mismo, fila por fila. `PerDeployment` quiere decir que el DbMigrator crea un certificado nuevo en cada despliegue, con una contraseña aleatoria que no sale del servidor, firma y desecha la clave privada.

| Procedimiento | Certificado | Finalidad | Ámbito de confianza | Rotación | Permisos efectivos (objeto: operación) |
|---|---|---|---|---|---|
| `retention.usp_FindEmployeeAccount` | `retention_sign_account_read` | Leer la cuenta de un trabajador para la tubería de datos personales (PA-021-19) | Lectura de identity, sin RLS: el procedimiento coteja el contexto de tenant y filtra por él | `PerDeployment` | `identity.TenantMembership`: `SELECT` (`TenantId`, `EmployeeId`, `UserId`) |
| `retention.usp_GetRetentionRun` | `retention_sign_run_read` | Leer la corrida de retención de la operación para la tubería de datos personales (PA-021-19) | Lectura de compl con RLS: el procedimiento además coteja el contexto de tenant y filtra por él | `PerDeployment` | `compl.RetentionRun`: `SELECT` (`Id`, `TenantId`, `Status`, `SummaryJson`) |
| `retention.usp_GetArcoResolution` | `retention_sign_arco_read` | Leer la solicitud ARCO de la operación y su resolución autorizada para la tubería de datos personales (PA-021-19) | Lectura de compl con RLS: el procedimiento además coteja el contexto de tenant y filtra por él | `PerDeployment` | `compl.ArcoRequest`: `SELECT` (`Id`, `TenantId`, `Status`, `SubjectEmployeeId`); `compl.ArcoResolution`: `SELECT` (`TenantId`, `ArcoRequestId`, `ResolutionSha256`, `CanonicalJson`) |
| `retention.usp_FindArcoCommandRun` | `retention_sign_arco_run_read` | Leer lo ya ejecutado de una medida ARCO para la idempotencia de la tubería de datos personales (PA-021-19) | Lectura de compl con RLS: el procedimiento además coteja el contexto de tenant y filtra por él | `PerDeployment` | `compl.ArcoCommandRun`: `SELECT` (`TenantId`, `ArcoRequestId`, `Measure`, `DataCategory`, `IsDryRun`, `ItemCount`, `HeldCount`, `OutputSha256`) |
| `retention.usp_ListLegalHolds` | `retention_sign_hold_read` | Leer los legal holds vigentes y sus categorías para IsHeld() (D28, PA-021-19) | Lectura de compl con RLS: el procedimiento además coteja el contexto de tenant y filtra por él | `PerDeployment` | `compl.LegalHold`: `SELECT` (`Id`, `TenantId`, `ScopeType`, `ScopeId`, `PeriodFrom`, `PeriodTo`, `Status`, `PlacedByUserId`, `PlacedAtUtc`); `compl.LegalHoldCategory`: `SELECT` (`TenantId`, `LegalHoldId`, `DataCategory`) |
| `retention.usp_GetHoldPlacements` | `retention_sign_placement_read` | Leer las adscripciones y relaciones laborales de un trabajador que necesita IsHeld() (D28; resolución del 22-dic-2026) | Lectura de org con RLS: el procedimiento además coteja el contexto de tenant y filtra por él | `PerDeployment` | `org.Employee`: `SELECT` (`Id`, `TenantId`); `org.Employment`: `SELECT` (`Id`, `TenantId`, `EmployeeId`, `EmployerId`, `HireDate`, `TerminationDate`); `org.EmployeeAssignment`: `SELECT` (`TenantId`, `EmployeeId`, `WorkSiteId`, `ValidFrom`, `ValidTo`) |
| `retention.usp_RecordRunPurgeLog` | `retention_sign_run_purge_write` | Registrar la bitácora de purga de una medida de una corrida para la tubería de datos personales (PA-021-19) | Escritura de compl con RLS, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant y la operación | `PerDeployment` | `compl.RetentionRun`: `SELECT` (`Id`, `TenantId`, `Status`, `SummaryJson`); `compl.PurgeLogEntry`: `INSERT` |
| `retention.usp_RecordRunSummary` | `retention_sign_run_summary_write` | Registrar una medida en el resumen de una corrida para la tubería de datos personales (PA-021-19) | Escritura de compl con RLS, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant y la operación | `PerDeployment` | `compl.RetentionRun`: `SELECT` (`Id`, `TenantId`, `Status`, `SummaryJson`); `compl.RetentionRun`: `UPDATE` (`SummaryJson`) |
| `retention.usp_RecordArcoCommandRun` | `retention_sign_arco_run_write` | Registrar la ejecución de una medida ARCO para la tubería de datos personales (D56, PA-021-19) | Escritura de compl con RLS, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant y la operación | `PerDeployment` | `compl.ArcoRequest`: `SELECT` (`Id`, `TenantId`, `Status`); `compl.ArcoResolution`: `SELECT` (`TenantId`, `ArcoRequestId`, `ResolutionSha256`, `CanonicalJson`); `compl.ArcoCommandRun`: `SELECT` (`TenantId`, `ArcoRequestId`, `Measure`, `DataCategory`, `IsDryRun`); `compl.ArcoCommandRun`: `INSERT` |
| `retention.usp_RecordArcoPurgeLog` | `retention_sign_arco_purge_write` | Registrar la bitácora de purga de una medida ARCO para la tubería de datos personales (D56, PA-021-19) | Escritura de compl con RLS, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant y la operación | `PerDeployment` | `compl.ArcoRequest`: `SELECT` (`Id`, `TenantId`, `Status`); `compl.ArcoResolution`: `SELECT` (`TenantId`, `ArcoRequestId`, `ResolutionSha256`, `CanonicalJson`); `compl.ArcoCommandRun`: `SELECT` (`TenantId`, `ArcoRequestId`, `Measure`, `DataCategory`, `IsDryRun`); `compl.PurgeLogEntry`: `INSERT` |
| `retention.usp_LockAuditChainHead` | `retention_sign_audit_head_read` | Bloquear y leer la cabeza de la bitácora de auditoría del tenant para la tubería de datos personales (05 §5.2, PA-021-19) | Lectura de integ con RLS, en la transacción de la operación: el procedimiento además coteja el contexto de tenant | `PerDeployment` | `integ.AuditChainHead`: `SELECT` (`TenantId`, `LastSeq`, `LastEntryHash`, `UpdatedAtUtc`) |
| `retention.usp_AdvanceAuditChainHead` | `retention_sign_audit_head_write` | Avanzar la cabeza de la bitácora de auditoría del tenant a la entrada calculada para la tubería de datos personales (05 §5.2, PA-021-19) | Escritura de la bitácora de auditoría con RLS, en la transacción de la operación que guarda el candado de su cabeza: el procedimiento además coteja el contexto de tenant y que la entrada siga a la cabeza | `PerDeployment` | `integ.AuditChainHead`: `SELECT` (`TenantId`, `LastSeq`, `LastEntryHash`, `UpdatedAtUtc`); `integ.AuditChainHead`: `INSERT`; `integ.AuditChainHead`: `UPDATE` (`LastSeq`, `LastEntryHash`, `UpdatedAtUtc`) |
| `retention.usp_RecordAuditEntry` | `retention_sign_audit_entry_write` | Registrar una entrada de la bitácora de auditoría y su red para la tubería de datos personales (06 ENT-AuditEntry, PA-021-19) | Escritura de la bitácora de auditoría con RLS, en la transacción de la operación que guarda el candado de su cabeza: el procedimiento además coteja el contexto de tenant y que la entrada siga a la cabeza | `PerDeployment` | `integ.AuditChainHead`: `SELECT` (`TenantId`, `LastSeq`, `LastEntryHash`, `UpdatedAtUtc`); `compl.AuditEntry`: `SELECT` (`TenantId`, `Seq`, `EntryHash`); `compl.AuditEntry`: `INSERT`; `compl.AuditEntryNetwork`: `INSERT` |
| `retention.usp_SuppressPunchLocations` | `retention_sign_location_delete` | Suprimir las coordenadas de los marcajes por R-GEO o por la cancelación ARCO del titular, salvo disputa, revisión abierta o legal hold (D34, D28) | Supresión de time con RLS, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant, autoriza la corrida o la resolución y evalúa los legal holds de los candidatos antes de borrar | `PerDeployment` | `compl.RetentionRun`: `SELECT` (`Id`, `TenantId`, `Status`, `SummaryJson`); `compl.ArcoRequest`: `SELECT` (`Id`, `TenantId`, `Status`, `SubjectEmployeeId`); `compl.ArcoResolution`: `SELECT` (`TenantId`, `ArcoRequestId`, `CanonicalJson`); `compl.ArcoCommandRun`: `SELECT` (`TenantId`, `ArcoRequestId`, `Measure`, `DataCategory`, `IsDryRun`); `time.PunchView`: `SELECT` (`TenantId`, `PunchId`, `EmployeeId`, `CurrentStatus`, `IsDisputed`, `OpenCorrectionId`); `compl.LegalHold`: `SELECT` (`Id`, `TenantId`, `ScopeType`, `ScopeId`, `PeriodFrom`, `PeriodTo`, `Status`); `compl.LegalHoldCategory`: `SELECT` (`TenantId`, `LegalHoldId`, `DataCategory`); `org.Employee`: `SELECT` (`Id`, `TenantId`); `org.Employment`: `SELECT` (`TenantId`, `EmployeeId`, `EmployerId`, `HireDate`, `TerminationDate`); `org.EmployeeAssignment`: `SELECT` (`TenantId`, `EmployeeId`, `WorkSiteId`, `ValidFrom`, `ValidTo`); `time.PunchLocation`: `SELECT` (`TenantId`, `PunchId`, `CapturedAtUtc`); `time.PunchLocation`: `DELETE` |
| `retention.usp_SuppressPunchNetworks` | `retention_sign_network_delete` | Suprimir la dirección y el user-agent de los marcajes web por R-IP o por la cancelación ARCO del titular, salvo disputa, revisión abierta o legal hold (D28) | Supresión de time con RLS, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant, autoriza la corrida o la resolución y evalúa los legal holds de los candidatos antes de borrar | `PerDeployment` | `compl.RetentionRun`: `SELECT` (`Id`, `TenantId`, `Status`, `SummaryJson`); `compl.ArcoRequest`: `SELECT` (`Id`, `TenantId`, `Status`, `SubjectEmployeeId`); `compl.ArcoResolution`: `SELECT` (`TenantId`, `ArcoRequestId`, `CanonicalJson`); `compl.ArcoCommandRun`: `SELECT` (`TenantId`, `ArcoRequestId`, `Measure`, `DataCategory`, `IsDryRun`); `time.PunchView`: `SELECT` (`TenantId`, `PunchId`, `EmployeeId`, `CurrentStatus`, `IsDisputed`, `OpenCorrectionId`); `compl.LegalHold`: `SELECT` (`Id`, `TenantId`, `ScopeType`, `ScopeId`, `PeriodFrom`, `PeriodTo`, `Status`); `compl.LegalHoldCategory`: `SELECT` (`TenantId`, `LegalHoldId`, `DataCategory`); `org.Employee`: `SELECT` (`Id`, `TenantId`); `org.Employment`: `SELECT` (`TenantId`, `EmployeeId`, `EmployerId`, `HireDate`, `TerminationDate`); `org.EmployeeAssignment`: `SELECT` (`TenantId`, `EmployeeId`, `WorkSiteId`, `ValidFrom`, `ValidTo`); `time.PunchNetwork`: `SELECT` (`TenantId`, `PunchId`, `CapturedAtUtc`); `time.PunchNetwork`: `DELETE` |
| `retention.usp_DeleteRejectedSubmissions` | `retention_sign_rejected_delete` | Borrar por R-IP los envíos rechazados atribuidos a un trabajador, salvo legal hold (D28) | Borrado de retención de una tabla append-only de time con RLS, con Jornada.PurgeMode, en la transacción de la operación con el candado de los legal holds del tenant: el procedimiento además coteja el contexto de tenant y autoriza la corrida | `PerDeployment` | `compl.RetentionRun`: `SELECT` (`Id`, `TenantId`, `Status`, `SummaryJson`); `time.RejectedSubmission`: `SELECT` (`Id`, `TenantId`, `ReceivedAtUtc`, `ClaimedEmployeeId`); `time.RejectedSubmission`: `DELETE` |

## Alternativas

- **Concesiones directas, objeto por objeto** (resolución del 17-dic-2026 para `PA-021-19`). Las sustituyó la del 19-dic-2026: D56 pide la ejecución sin DML directo.
- **Otro mecanismo para la bitácora**, como una concesión directa o calcular el hash en SQL. Lo descartó la resolución del 22-dic-2026: la bitácora va por procedimientos firmados y el hash sigue en C#.
- **Habilitar purgas reales con la concesión directa probada con el rol real.** Lo descartó la resolución del 22-dic-2026.
- **Un certificado por procedimiento, siempre.** La resolución del 22-dic-2026 admite compartirlo con las cuatro condiciones del punto 4.

## Consecuencias

- Hecho en la parte 33g-1a (nota de BLK-F1-033, §29):
  - el usuario `jornada_retention_owner` y la propiedad del esquema (`db/security/080_retention.sql`);
  - el paso de firma del DbMigrator (certificados generados y rotados en cada despliegue, clave privada desechada) y el de verificación de firmas, permisos e inventario;
  - el primer procedimiento, `retention.usp_FindEmployeeAccount`, sin consumidor todavía;
  - la actualización de `CreateSignedPurgeProceduresAsync`;
  - TST-119 (a) (fuera de las Suppressible), (b), (c), (d), (g), (h) e (i) sobre ese procedimiento.
- Hecho en la parte 33g-1b (nota de BLK-F1-033, §30):
  - las lecturas de la tubería y de `IsHeld()` por cinco procedimientos más, cada uno con su certificado (la corrida, la solicitud ARCO con su resolución, lo ya ejecutado de una medida, los legal holds con sus categorías y las adscripciones y relaciones laborales de `org`), en la tabla de arriba;
  - la composición del *host* de retención en el Worker, que registra solo ahí las lecturas firmadas y la cuenta del trabajador por `retention.usp_FindEmployeeAccount`, y que ningún *host* usa todavía;
  - TST-119 (i) con su consumidor y (k) para las adscripciones de `org`, de lectura.
- Hecho en la parte 33g-1c (nota de BLK-F1-033, §31):
  - las escrituras de `PersonalDataPipeline` por cuatro procedimientos más, cada uno con su certificado (la bitácora de purga de una corrida y la de una solicitud ARCO, el resumen de la corrida y la ejecución de una medida ARCO), en la tabla de arriba; cada uno exige el candado de los legal holds del tenant en su transacción;
  - la composición del *host* de retención registra también esas escrituras, y ningún *host* la usa todavía;
  - TST-119 (j), y (e) en los procedimientos (resolución no autorizada, medida no resuelta u otra operación); `SummaryJson` de (k), de escritura.
- Hecho en la parte 33g-1d (nota de BLK-F1-033, §32):
  - la bitácora de auditoría de la tubería por tres procedimientos más, cada uno con su certificado (el candado y la lectura de la cabeza `integ.AuditChainHead`, su avance a la entrada siguiente, y la entrada con su red), en la tabla de arriba; el hash de `jornada-audit/v1` sigue en C#;
  - `AuditChain` y `AuditTrail` escriben por esos procedimientos solo en la composición del *host* de retención, que ningún *host* usa todavía; con un inicio de sesión real del rol, la tubería termina ya una operación;
  - TST-119 (k) sobre la bitácora: carreras, reversión y acceso cruzado.
- Hecho en la parte 33g-1e (nota de BLK-F1-033, §33): acceso, autorización y simulacro de `Location` y `Network` de TimeTracking; **la supresión falla cerrada**:
  - tres procedimientos más, cada uno con su certificado (las coordenadas de los marcajes, su red y los envíos rechazados), en la tabla de arriba. Cada uno valida el tenant, exige el candado de los legal holds del tenant en su transacción y autoriza la operación (la corrida en curso o la resolución autorizada); con una corrida responde 52002 en la lista y en el borrado, con cualquier corte, porque la base aún no tiene una política de retención verificable (BLK-F2-001); con una solicitud ARCO lista los candidatos del titular (para el simulacro), pero el borrado responde 52002 hasta que el procedimiento evalúe la cobertura de los legal holds (33g-1e2);
  - los tres *handlers* de TimeTracking se registran en todos los *hosts*, pero solo el rol de retención ejecuta los procedimientos: en cualquier otro *host* fallan cerrados. El *handler* falla cerrado antes de borrar y nunca acredita `Deleted`; solo el simulacro de una solicitud informa resultados, tras preguntar `IsHeld()` por cada trabajador. `Network` sigue fallando cerrado en la tubería hasta 33g-1f, por `compl.AuditEntryNetwork`;
  - TST-119 (b) y (e) de autorización (rol, contexto, operación y candado). La supresión, no.
- Hecho en la parte 33g-1e2 (nota de BLK-F1-033, §34): **los legal holds dentro de los procedimientos de borrado** de ubicación y red (D28; resolución del 24-dic-2026, pregunta 111 de la nota):
  - `retention.usp_SuppressPunchLocations` y `retention.usp_SuppressPunchNetworks` evalúan, antes de cada `DELETE`, bajo el candado de los legal holds del tenant y en la transacción de la operación, la cobertura de los holds de los candidatos con la semántica de `LegalHolds.Covers` y `dataDays: null` (en vigor, categoría, periodo, alcance con adscripciones y relaciones laborales, titular desconocido); un id de un trabajador retenido da 52002 y revierte la llamada entera. Leen en `READ COMMITTED` aunque quien llama abra su transacción en `SNAPSHOT`;
  - la evaluación va en línea en cada procedimiento: un objeto compartido rompería la cadena de propiedad hacia `compl` y `org` y tendría que firmarse aparte (punto 4). Sus dos certificados reciben los `SELECT` por columna de `compl.LegalHold`, `compl.LegalHoldCategory`, `org.Employee`, `org.Employment` y `org.EmployeeAssignment` de la tabla de arriba;
  - el borrado por solicitud ARCO de ubicación y red queda habilitado en los procedimientos y en los *handlers*, que siguen preguntando `IsHeld()` para el plan. `Network` sigue fallando cerrado en la tubería hasta 33g-1f, por `compl.AuditEntryNetwork`;
  - pruebas de paridad SQL–dominio y las pruebas (1)–(5) de la resolución con un inicio de sesión real del rol, salvo los casos del corte, que son del camino por plazo;
  - TST-119 (b) y (e) **de la supresión por solicitud ARCO** de ubicación y red. No de la corrida ni de los envíos rechazados, ni TST-073.
- Pendiente de código antes de habilitar la supresión por plazo de `time`:
  - BLK-F2-001: la política de retención verificable de la que se deriva el corte máximo de una corrida (06 §8, condición 1; pregunta 112); hasta entonces, el camino por plazo falla cerrado en los tres procedimientos;
  - con ella, la regla de R-IP para los envíos rechazados sin trabajador (pregunta 110 de la nota, §34: borrar sin hold posible, omitir con uno de tenant, posponer con alerta si uno más estrecho no se puede resolver), los casos del corte de la prueba (3) de la resolución y TST-119 (b) y (e) de la corrida.
- Pendiente de código, en la parte 33g-1f de la nota del bloque (§29):
  - los procedimientos de supresión de los demás almacenes;
  - el retiro coordinado de la concesión directa de `PermissionScriptBuilder`, al final;
  - TST-119 (e) con la herramienta y `Jornada.PurgeMode`, (f), y los casos de (a), (b) y (h) sin la diferencia transitoria.
- El *host* operativo queda deshabilitado hasta que se cumpla el punto 3.
- Nada de esto acredita los requisitos de ARCO y legal hold de D56, la prueba en staging real ni el piloto.

## Estado

Decidido por el dueño en sus resoluciones técnicas del 19 y del 22-dic-2026 en el PR #48 (sin `D##` nueva). El mecanismo (dueño, firma, verificación e inventario) está implementado desde la parte 33g-1a, con un procedimiento; la parte 33g-1b agrega las lecturas de la tubería, la 33g-1c sus escrituras, la 33g-1d su bitácora de auditoría la 33g-1e el acceso, la autorización y el simulacro de `Location` y `Network` de TimeTracking, y la 33g-1e2 la evaluación de los legal holds dentro de sus procedimientos de borrado, con lo que el borrado por solicitud ARCO queda habilitado; la supresión por plazo sigue fallando cerrada hasta BLK-F2-001. Los procedimientos de supresión de los demás almacenes, la migración de los *handlers* y el retiro de la concesión directa los completan los PR de código de BLK-F1-033 antes del primer *host* operativo.

## Trazabilidad

BLK-F1-033, BLK-F1-021 (`PA-021-19`), BLK-F2-001; D28, D56; ADR-004; SEC-002, SEC-004, SEC-005, SEC-045; TST-073, TST-098, TST-119; 05 §4.4; 06 §4.2, §5.1, §8, §9.1; ADR-IMP-003, ADR-IMP-004.

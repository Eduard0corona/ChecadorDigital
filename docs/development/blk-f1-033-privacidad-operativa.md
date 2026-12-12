# BLK-F1-033 — Privacidad operativa pre-piloto: ARCO manual y legal hold mínimo

> **Estado (12-dic-2026):** en curso. En este PR: esta nota con el plan de partes alineado a D56 y la parte **33a-1** (núcleo puro del legal hold, las categorías de datos y los días hábiles, §7).
>
> **Qué es** (10 BLK-F1-033): que los derechos ARCO y el congelamiento de la supresión existan **desde el primer dato personal real**, no desde GA (auditorías A-03 y A-04). Dos piezas: (1) **ARCO manual** con canal de solicitud, roles (el empleador es el responsable que resuelve; Jornada, el encargado que asiste y reenvía), verificación de identidad, `ArcoRequest` con temporizadores (PRV-018), bloqueo cuando aplica (PRV-020), bandeja mínima de RH, runbook con la matriz de 08 §4.10 y comandos supervisados `jornada-admin arco <acceso|rectificar|bloquear|suprimir|oponer>`; (2) **legal hold mínimo**: `ENT-LegalHold`, alta y levantamiento en API-Privacy-Admin con bitácora, y la verificación `IsHeld()` que **todo** proceso de supresión invoca (D28). Implementa PRV-018…021 (manual), PRV-020, PRV-025, RF-AUT-008 (mínimo), D28; `ENT-ArcoRequest`, `ENT-LegalHold`, `ENT-AuditEntry`; API-Privacy-Admin. Terminado cuando: TST-073 (con un job de supresión de prueba) y TST-098 (simulacros de los cuatro derechos, procedentes e improcedentes, con evidencia fechada); y TST-119 (a)–(g), que el PR #48 propone para 11 y asigna a este bloque, cuando #48 se fusione. Depende de BLK-F1-002 y BLK-F1-020, ya en `main`. Ningún job de supresión se habilita en producción sin este bloque, y BLK-F1-034 no abre la segunda semana del pentest sin él.
>
> **Cómo se entrega (D56, README §1.3, vinculante desde que el dueño fusionó #333 el 12-dic-2026):** se inicia de inmediato con **entrega parcial** para los almacenes que ya existen. Los criterios de selfies (BLK-F1-023), dispositivos (BLK-F1-011), ausencias e incapacidades (BLK-F2-010), notificaciones (BLK-F1-021) y los demás almacenes futuros quedan pendientes en sus bloques, y **el tratamiento integral no se declara terminado** mientras falten categorías o pruebas. Este plan sustituye al borrador de planeación del 9-dic-2026, escrito antes de D56.
>
> **Plan de partes.** Marcas: **[#48]** la ejecución definitiva (staging y producción) espera que el mecanismo del PR #48 (procedimientos de retención firmados con certificado, `EXECUTE` limitado, sin DML directo) se resuelva y lo ratifique el dueño; el desarrollo y las pruebas en CI no esperan. **[docs]** espera el PR de documentación con las claves de los plazos en el catálogo (§5, pregunta 1). **[espera X]** espera otro bloque o decisión.
>
> 1. **33a-1 — núcleo puro** (§7, este PR): legal hold acotado por D56 (persona, centro, razón social o tenant; categorías explícitas; periodo opcional), su ciclo (`Active` → `Released`, con revisión) y la regla pura de `IsHeld()`; `DataCategory` (las 10 de 06); calendario de días hábiles. Sin esquema ni endpoints.
> 2. **33a-2 — núcleo ARCO:** los 8 estados de 06 y su máquina; los plazos de D56 como argumentos (reenvío ≤ 3 días hábiles, alerta preventiva el día hábil 15, determinación en 20, ejecución en 15 más; la ampliación se registra y se justifica, una vez y nunca automática); canales (portal del trabajador o extrabajador, RH, recibida por Jornada como encargado) con folio; la matriz de 08 §4.10 como datos: **procedencia propuesta** por categoría con su fundamento, que decide el responsable; la resolución autorizada por categoría con su SHA-256 sobre JCS; las finalidades propias de Jornada separadas de las del empleador.
> 3. **33b-1 — esquema de retención:** `compl.LegalHold` (con sus categorías), `compl.RetentionRun` y `compl.PurgeLogEntry` (append-only con borrado de retención), con RLS, clases de tabla y restricciones escritas desde el dominio de 33a-1.
> 4. **33b-2 — esquema ARCO:** `compl.ArcoRequest` (UQ por folio), `compl.ArcoRequestEvent`, `compl.ArcoResolution` y `compl.ArcoCommandRun` (append-only), con RLS.
> 5. **33c — contrato por categoría y gate de CI:** `IPersonalDataHandler` e `IRetentionHandler` en `Compliance.Contracts.Retention` (§2), `ILegalHoldQueries.IsHeldAsync` (con las adscripciones de Organization; falla cerrado), la tubería única (`dry-run`, candado por tenant, idempotencia, `HeldSkipped`, `PurgeLogEntry`, `AuditEntry`), `LegalHoldPlacedV1`/`LegalHoldReleasedV1`, el inventario de categorías por almacén y la prueba de arquitectura que lo contrasta con los mecanismos registrados.
> 6. **33d — API de legal hold:** `GET`/`POST /legal-holds`, `POST /legal-holds/{id}/release` y la revisión (propuesta a 07), con reautenticación, `Idempotency-Key`, el permiso nuevo `LegalHold.Manage` en la matriz, bitácora, outbox, OpenAPI y suite de aislamiento.
> 7. **33e-1 — ARCO, recepción y bandeja:** `POST`/`GET /me/arco-requests`, `POST /arco-requests` (RH, y lo que recibe Jornada), `GET /arco-requests?status=&dueBefore=` y `GET /arco-requests/{id}`; el contacto `privacidad@<dominio-oficial>` configurable (§1). **[docs]**
> 8. **33e-2 — ARCO, ciclo de vida:** `verify-identity`, `extend` (con motivo), `respond` (la resolución autorizada del responsable), `mark-effected`, `reject` y el reenvío del encargado con constancia; `InvalidStateTransition`, `RequestAlreadyResolved`, `ConflictOfInterest`. **[docs]**
> 9. **33f — `ArcoDeadlineJob`:** por tenant: reenvío, alerta del día 15, vencida después del día 20 y recordatorio de ejecución; eventos sin datos personales para N-32 (la entrega llega con BLK-F1-021). **[docs]**
> 10. **33g-1 — supresión privilegiada:** procedimientos `retention.*` firmados con certificado (decisión del dueño del 29-nov-2026, nota de BLK-F0-004 §7, y PR #48) y los handlers de TimeTracking para `Location` y `Network` (omiten disputas, revisiones abiertas y lo retenido), con TST-119 (a)–(g), que #48 propone para 11 y asigna a este bloque. **El dueño del esquema `retention` está pendiente** de la `PREGUNTA ABIERTA` de #48 §4 (§5, pregunta 10): esta parte no se diseña sobre "`retention` propiedad de `jornada_retention_role`" (06 §8). **[#48]**
> 11. **33g-2 — TST-073** con un job de supresión de prueba (solo en pruebas) y RF-AUT-008 CA1 en su parte mínima. **[#48]** para repetirla en staging.
> 12. **33h-1 — herramienta administrativa:** `jornada-admin` como **contenedor privado en Azure** con identidad administrada y permisos mínimos, sin acceso SQL general (D56); `arco suprimir|bloquear` con tenant, alcance, folio, resolución autorizada, `dry-run`, `IsHeld()`, control de concurrencia, idempotencia, `AuditEntry` y resultado verificable (salida canónica con su SHA-256); Bicep del contenedor. **[#48]** **[espera 8c-2b]** (acceso a la red privada, decisión del dueño en BLK-F0-008).
> 13. **33h-2 — `rectificar` y `oponer`:** la propuesta de corrección de BLK-F1-019 y el cambio del método o la regla de verificación asignada. **[#48]** para staging.
> 14. **33i-1 — acceso, JSON:** el acceso de cada `IPersonalDataHandler` y el paquete `ArcoAccess` del motor de exportación (BLK-F1-029).
> 15. **33i-2 — acceso, PDF y entrega**, y `jornada-admin arco acceso`. **[espera 29h]** (licencia de QuestPDF, D62).
> 16. **33j-1 — portal del trabajador:** UX-043 `/mi/privacidad` en web; la variante móvil va en paralelo con la app (D60).
> 17. **33j-2 — web de RH:** UX-099 "Solicitudes ARCO".
> 18. **33j-3 — web:** UX-099 "Retención por litigio" y su entrada desde UX-090.
> 19. **33k — runbook:** `docs/privacy/arco-manual.md` (roles, contacto configurable, responsable operativo y suplente, plantillas para el abogado, reenvío, uso de la herramienta) y `docs/privacy/evidence/`.
> 20. **33l-1 — simulacros en CI:** TST-098 (a)–(f) sobre los almacenes existentes con datos sintéticos y evidencia fechada; TST-073; registro en los gates solo de lo cubierto por completo.
> 21. **33l-2 — simulacro en staging real** antes del piloto, operado por el responsable designado (D56). **[#48]** **[espera staging]** (BLK-F0-008 8c-2b y BLK-F1-034).
>
> **Fuera del bloque** (10 y D56): búsqueda automática en todos los almacenes, supresión verificable con constancia y "eliminar mi cuenta" (BLK-F3-006, TST-074); UI completa de retención, `RetentionJob` real, bloqueo de lectura restringida (PRV-024) y disociación al vencer (BLK-F2-001); la entrega de notificaciones N-32 (BLK-F1-021); "ARCO por vencer" en UX-070; los handlers de los almacenes que aún no existen (cada bloque integra el suyo antes de usarse con datos reales, D56); la marca de retención legal en el manifiesto del paquete probatorio (BLK-F1-030); el pentest (BLK-F1-034); el texto legal de las plantillas y del aviso (abogado).

## 1. Decisiones de D56 que rigen el bloque

- **Inicio y entrega parcial.** Se construye sobre Compliance, ADR-004 y los controles SQL existentes. Cada parte declara qué categorías y almacenes cubre; el cierre (33l) dice cuáles quedan pendientes y en qué bloque, y no declara terminado el tratamiento integral.
- **Contacto:** `privacidad@<dominio-oficial>`, **configurable**; el dominio está pendiente y el código nunca lo escribe (hoy ningún archivo de `src/` lo tiene: el aviso usa la variable `{contacto_de_datos}`, `PrivacyNoticeTemplates.cs:40-42`). D58 aclara que `privacidad@` es una dirección propuesta, no una cuenta existente.
- **Responsable operativo en el piloto:** el dueño, sujeto a designación formal, con un suplente que él designe. Es operación, no código: el runbook (33k) lo nombra y la herramienta (33h-1) solo la opera la persona designada.
- **Recepción:** portal del trabajador o extrabajador y RH, con folio y verificación de identidad (08 §4.10 paso 2).
- **Plazos operativos, sujetos a dictamen:** reenvío al empleador responsable en ≤ 3 días hábiles (compromiso interno: no reinicia ni amplía el plazo legal), alerta preventiva el día hábil 15, determinación en 20 días hábiles y ejecución en 15 días hábiles más. Las ampliaciones se registran y se justifican; **nunca son automáticas**. De dónde salen los números: §4 (`SUPUESTO` 1 y 2) y §5 (pregunta 1).
- **Roles:** el empleador suele ser el responsable y Jornada el encargado; se distinguen las finalidades propias de Jornada (33a-2, §5 pregunta 9).
- **Herramienta administrativa:** contenedor privado en Azure con identidad administrada y permisos mínimos, operado por el responsable designado, sin acceso SQL general a producción. Reutiliza el mecanismo del PR #48, que debe resolverse y ratificarse **antes de la ejecución definitiva**. Cada operación lleva tenant, alcance, folio, resolución autorizada, `dry-run`, validación de retención legal, control de concurrencia, idempotencia, auditoría y resultado verificable. **El operador ejecuta la resolución del responsable; no decide la procedencia.**
- **Contrato por categoría** (`IPersonalDataHandler`) para acceso, rectificación, bloqueo, supresión o disociación, retención, retención legal y auditoría; todo módulo nuevo con datos personales lo integra antes de usarse con datos reales; un **gate de CI** contrasta el inventario de categorías con los mecanismos registrados y no sustituye pruebas reales. Su relación con `IRetentionHandler` se fija en §2.
- **Simulacros** en CI con datos sintéticos y evidencia fechada; **repetición obligatoria en staging real** antes del piloto (33l-1 y 33l-2).
- **Retención legal** limitada al alcance necesario y autorizado (persona, unidad, razón social, periodo o categoría), **nunca toda la información de una persona por defecto**; crear, revisar y levantar exige autorización y bitácora. Por eso el `SUPUESTO` 8 del borrador ("el hold cubre todas las categorías") queda **sustituido** (§4).
- **Retención:** se conserva la tabla de 08 §4.4 (registros laborales 5 años después de la baja; coordenadas 90 días por defecto salvo retención justificada, que es la disputa o la retención legal de D34; selfies 90 días configurables 30–180; IP y telemetría 1 año; cuenta activa + 90 días; PITR 35 días), pendiente de validación jurídica. Este bloque no ejecuta la retención por plazo (es de BLK-F2-001); sus plazos los usa la propuesta de procedencia de 33a-2.

## 2. El contrato por categoría: `IPersonalDataHandler` e `IRetentionHandler`

D56 deja a esta nota fijar la relación entre el contrato por categoría que pide y el `IRetentionHandler` de 05 (§9.2 y la fila PRV-023..026 de §17) y 06 §8. **Decisión:**

1. **`IRetentionHandler` conserva su nombre y su papel de 05:** es la faceta de **retención por plazo** de una categoría en un almacén: con la política vigente (`compl.RetentionPolicy`) selecciona lo vencido y lo suprime, lo disocia o lo bloquea. Es lo que recorre `RetentionJob` (BLK-F2-001).
2. **`IPersonalDataHandler` es el contrato completo por categoría y almacén, y extiende al anterior** (`IPersonalDataHandler : IRetentionHandler`). Agrega lo que pide un titular: el **acceso** (lo que recibe), la **rectificación** (cómo se corrige: evento de corrección, edición con bitácora o "no aplica" con fundamento), el **bloqueo** y la **supresión o disociación por titular** que ordena una resolución ARCO. Cada operación que no aplica a la categoría se declara como tal, con su fundamento de 08 §4.10, en lugar de omitirse.
3. **La retención legal y la auditoría no las implementa el módulo:** las pone la tubería de Compliance, igual para los dos disparadores (plazo o resolución). La tubería es la única entrada a las operaciones que escriben o entregan datos y aporta tenant (RLS) y alcance; folio o corrida; resolución autorizada o política; `dry-run` primero (cuenta sin tocar); un candado de aplicación por tenant compartido con el alta y el levantamiento de holds (control de concurrencia); idempotencia por operación, folio o corrida, categoría y almacén; el filtro de retención legal, que es la regla pura `LegalHolds.Covers` de 33a-1 evaluada con las adscripciones de Organization; `PurgeLogEntry` (con `HeldSkipped`) y `AuditEntry`; y el resultado verificable (conteos y SHA-256 de los ids afectados en forma canónica). El handler **consulta ese filtro** por cada candidato o lo traduce a su consulta, como pide 06 ENT-LegalHold ("todo `IRetentionHandler` consulta `IsHeld(...)` y omite"), y nunca decide la procedencia.
4. **Consecuencias.** (a) Un módulo registra un handler por categoría y almacén, siempre como `IPersonalDataHandler`: no hay retención sin ARCO, y registrar solo un `IRetentionHandler` lo reporta el gate. (b) La supresión por plazo y la supresión por resolución (`jornada-admin arco suprimir`) ejecutan **el mismo código** del módulo. (c) El `IPersonalDataSource` del borrador (acceso, 33i-1) se funde en `IPersonalDataHandler`: no hay un tercer contrato.
5. **Inventario y gate (D56).** Compliance publica el inventario de categorías por almacén (las 10 de `DataCategory`, cada una con sus almacenes y el bloque que los construye; tabla de abajo). Una prueba de arquitectura (33c) contrasta el inventario con los `IPersonalDataHandler` de los ensamblados de `src/`: toda pareja categoría-almacén con datos tiene handler o figura como pendiente con su bloque, y ningún handler declara una pareja fuera del inventario. El gate prueba que el mecanismo existe, no que funcione: eso lo prueban TST-073 y TST-098.

Forma orientativa (las firmas las fija 33c):

```csharp
public interface IRetentionHandler
{
    DataCategory Category { get; }
    PersonalDataStore Store { get; }                       // Sql, Blob, Device…
    Task<PersonalDataResult> ExpireAsync(RetentionContext context, CancellationToken cancellationToken);
}

public interface IPersonalDataHandler : IRetentionHandler
{
    Task<PersonalDataResult> AccessAsync(PersonalDataContext context, CancellationToken cancellationToken);
    RectificationRoute Rectification { get; }              // CorrectionEvent, AuditedEdit, NotApplicable (con fundamento)
    Task<PersonalDataResult> BlockAsync(PersonalDataContext context, CancellationToken cancellationToken);
    Task<PersonalDataResult> SuppressAsync(PersonalDataContext context, CancellationToken cancellationToken);
}
// Los contextos llevan tenant, titular o selección, folio o corrida, dry-run y el filtro de retención legal; la tubería escribe PurgeLogEntry y AuditEntry.
```

**Categorías y almacenes hoy** (lo que la entrega parcial cubre). Se verificó contra `main` al 12-dic-2026 en dos pasadas: tabla por tabla contra `db/security/table-classes.json`, y columna por columna en las instantáneas de los modelos EF (`*ModelSnapshot.cs`), buscando toda columna que nombre a una persona: `EmployeeId`, `UserId`, `OwnerId`/`TargetId` de tipo `Employee`, nombres, contacto, IP y dispositivo.

| Categoría | Almacenes que existen | Pendiente (bloque) |
|---|---|---|
| `TimeRecord` | `time.Punch`, `PunchAttempt`, `PunchAnnotation`, `PunchStatusChange`, `PunchCorrection`, `PunchCorrectionEvent`, `PunchNote`, `EmployeePunchState`, `PunchView` (proyección); `integ.LedgerEntry` y su `integ.ChainHead` por trabajador; `att.WorkdayRecord`, `att.MissingPunch`; `compl.AgreementAcceptance`, `ConsentEvent`, `EmployeeAgreementStatus`; la identificación de `org.Employee`; los agregados de `rep.DailyEmployeeFact` | resumen semanal y objeciones (BLK-F1-028) |
| `Requests` | `req.ApprovalStep`, `req.RequestNote` | solicitudes e incidencias (BLK-F2-004, F2-005, F2-008) |
| `Location` | `time.PunchLocation` | — |
| `Selfie` | — | BLK-F1-023 |
| `Network` | `time.PunchNetwork`, `time.RejectedSubmission` (`ClaimedEmployeeId`, `SourceIpHash`; 06 §8 la pone en IP), `compl.AuditEntryNetwork` | — |
| `RiskSignals` | `time.RiskSignal` | — |
| `HealthDocuments` | — | BLK-F2-010 |
| `Audit` | `compl.AuditEntry` | — |
| `Account` | el esquema `identity` completo (usuarios, membresías, códigos de activación, inicios de sesión, passkeys y tokens de OpenIddict), `org.Invitation`, el contacto de `org.Employee` | tokens de push y credenciales de kiosco (BLK-F1-021, BLK-F2-002) |
| `Notifications` | — | BLK-F1-021 |
| Dispositivos (06 §8, sin valor en `DataCategory`) | — | BLK-F1-011 (§6) |

Las demás tablas que nombran a una persona y no tienen fila arriba:

- **Asignaciones de Scheduling a una persona**:
  - `sched.ScheduleAssignment` con `TargetType = 'Employee'`;
  - `sched.HybridPattern` con `OwnerType = 'Employee'`;
  - `sched.WorkModeAssignment` (`EmployeeId`, la modalidad y `TeleworkAgreementRef`, la referencia al convenio de teletrabajo del art. 330-B).

  `SUPUESTO:` son parte del registro de jornada (el horario y la modalidad pactados): el handler de Scheduling (33c) las entrega en el acceso ARCO dentro de `TimeRecord`. La disociación conserva las filas seudónimas y borra `TeleworkAgreementRef`, que puede identificar a la persona.
- **Relaciones seudónimas de `org`**:
  - `Employment` (con `EmployeeNumber`), `EmployeeAssignment`, `ManagerAssignment` y `ManagerClosure`;
  - `TeamMembership` y el líder de `Team` (`LeaderEmployeeId`);
  - el responsable de `WorkSite` (`ResponsibleEmployeeId`);
  - `RoleAssignment` y `PolicyGroupMembership`.

  La disociación de 06 §8 las conserva (solo borra los datos personales de `Employee`). `SUPUESTO:` el handler de Organization (33c) las incluye en el acceso ARCO dentro de `TimeRecord`, junto con la identificación de `org.Employee`.
- **Operativas de 06 §8** (sin valor en `DataCategory`): `api.IdempotencyRecord` (24 h), `rep.ExportJob` y `rep.ExportFile` (los archivos, 7 días), `att.RecalcQueue` y el `outbox`/`inbox`. Conservan su limpieza propia y no entran a una resolución ARCO por categoría. `SUPUESTO:` 33c las lista en el inventario como operativas, para que el gate las conozca y ningún handler las reclame.
- **Columnas de atribución** de quien hizo algo en tablas de configuración o de otra persona: `CreatedByUserId`, `UpdatedByUserId`, `PublishedByUserId`, `GrantedByUserId`, `RevokedByUserId`, `AcceptedWarningsByUserId`, `LegalWarningAcceptedByUserId`, `RequestedByUserId`, `DecidedByUserId`, `FirstApprovedByUserId` y `SecondApprovedByUserId`. `SUPUESTO:` pertenecen a `Audit`. El acceso ARCO del usuario las lista, y la supresión no las borra mientras dure la bitácora (5 años, 06 §8), porque sostienen quién hizo cada acto.
- **`compl.DpaAcceptance`**: la acepta un administrador del tenant (`AcceptedByUserId`, `SignatoryName`), no un trabajador. Entra en `Account` con su cuenta.
- **El empleador persona física y su representante legal** (`org.Employer.LegalName` con `PersonType` física, `LegalRepresentativeName`; `plat.PublicVerificationRecord.EmployerLegalName`): no son datos de un trabajador. Quedan con las finalidades propias de Jornada como responsable, que siguen como `PREGUNTA ABIERTA` (§5).

## 3. Lo que ya existe y se reutiliza (verificado contra `main` en `bd04e67`)

El borrador citaba líneas que ya se movieron; estas son las vigentes.

- **Permisos:** `Retention.View`, `Retention.Manage`, `Arco.SubmitOwn`, `Arco.View`, `Arco.Resolve` en `src/BuildingBlocks/Jornada.SharedKernel/Authorization/Permissions.cs:174-189` y su matriz en `PermissionMatrix.cs:163-172` (API-Admin-Policies y API-Privacy-Admin). **No existen** `LegalHold.Manage` (06 ENT-LegalHold) ni `BlockedData.Read` (06 §8): llegan con 33d y con BLK-F2-001.
- **Acceso ARCO como exportación:** `ExportJobKind.ArcoAccess` en `src/Modules/Reporting/Jornada.Modules.Reporting/Domain/Exports/ExportJobs.cs:21` y en `Reporting.Contracts/IntegrationEvents/ExportEvents.cs:19`; Compliance usa el puerto `Reporting.Contracts.Exports` (05 §3.4).
- **Bitácora:** `IAuditTrail` (`src/BuildingBlocks/Jornada.Application/Auditing/IAuditTrail.cs`) y `compl.AuditEntry` encadenada.
- **Rol de retención:** `jornada_retention_role` (`db/security/020_roles.sql:11`) y el generador de permisos `src/Hosts/Jornada.DbMigrator/PermissionScriptBuilder.cs:22,78-87,110-118` (en las tablas Suppressible da `UPDATE` y `DELETE` directos; el modo de purga `Retention` en las append-only de vida limitada). La firma de módulo de los procedimientos `retention.*` la decidió el dueño el 29-nov-2026 (nota de BLK-F0-004 §7) y está en el PR #48. **Quién es dueño del esquema `retention` no está resuelto:** 06 §8 dice `jornada_retention_role`, pero la prueba del agente de #48 en SQL Server 2022 mostró que con ese dueño un miembro del rol puede conceder `EXECUTE` sobre un procedimiento firmado a `jornada_app_role` y alterarlo (la firma se cae, pero cambia las comprobaciones), contra "`EXECUTE` únicamente, ni concederse permisos" y TST-119 (c)/(d). #48 §4 lo deja como `PREGUNTA ABIERTA` (propuesta: un usuario sin inicio de sesión dedicado como dueño, ni `dbo` ni el rol). Ni esta nota ni el código de este bloque se apoyan en ese dueño.
- **Tablas Suppressible hoy:** `time.PunchLocation`, `time.PunchNetwork`, `time.PunchNote`, `time.EmployeePunchState`, `req.RequestNote` y `compl.AuditEntryNetwork`.
- **Puerto `Compliance.Contracts.Retention`:** ya en la lista blanca de 05 §3.4 (`tests/Jornada.ArchitectureTests/Rules/ContractWhitelist.cs:73-74` y `:97-137`); su primer tipo es `DataCategory` (33a-1).
- **Festivos:** `ILegalParameters.GetHolidaysAsync(year)` (`src/Modules/Platform/Jornada.Modules.Platform.Contracts/Regulatory/ILegalParameters.cs`), con los días de 2026 a 2030 sembrados por `db/seed/plat/010_lft_2026_05.sql`. Compliance puede consumir `Platform.Contracts` (núcleo en la lista blanca), pero hoy no lo referencia; la referencia llega con la primera parte que lea festivos (33e-1).
- **Adscripciones:** `IOrganizationQueries.GetEmployeePlacementsAsync` y `EmployeePlacements` (`Organization.Contracts/EmployeePlacements.cs`): el sujeto de `IsHeld()`.
- **Zona del tenant:** `OperatingTenant.DefaultTimeZone` (`Platform.Contracts/Tenants/OperatingTenant.cs`), para la fecha de recepción.
- **Ciclo de vida del trabajador:** `org.Employee.DataLifecycleState` (`Active`, `Blocked`, `Dissociated`; `OrganizationDbContext.cs:361`), que hoy siempre nace `Active` (nota de BLK-F1-002, línea 190).
- **Patrones de jobs:** plazo diferido como `TimeTracking/Corrections/CorrectionDeadlines.cs`; reparto por tenant con `[PlatformJob]` como `Attendance/Workdays/MissingPunchDetectionFanOut.cs` (el `DailyFactReconciliationFanOut` del borrador no existe; Reporting tiene `DailyFactReconciliationJob` y `DailyFactReconciliationSchedule`).

## 4. `SUPUESTO:` del bloque, reconciliados con D56

Numerados como en el borrador; cada parte los repite en su PR cuando los usa.

1. **Días hábiles:** lunes a viernes menos los días de descanso obligatorio nacionales del catálogo (art. 74 LFT, festivos sin estado); los días de elección local cuentan como hábiles y las federales caen en domingo. El catálogo no tiene el calendario de la autoridad de datos (LFPA art. 28 agrega el 5 de mayo y los días de cierre): contarlos como hábiles adelanta los plazos, nunca los atrasa (§7).
2. **Conteo:** el día 1 es el primer día hábil después de la fecha de recepción, sea esta hábil o no; la fecha de recepción es la de la zona del tenant, sin hora de corte. Alerta al empezar el día hábil 15; vencida al día siguiente del día 20; la ejecución cuenta sus 15 días hábiles desde la fecha de la determinación; el reenvío del encargado cuenta sus 3 días hábiles desde que Jornada recibe. Cuando la solicitud llega por correo o papel, RH captura la fecha real de recepción, que no puede ser posterior a su registro. **Los números (3, 15, 20, 15) no viven en el código:** el núcleo los recibe como argumentos y las partes que los usan en ejecución esperan las claves del catálogo (§5, pregunta 1).
3. **Ampliación:** una sola (08 §4.1, art. 31 en la numeración que cita 08), por un periodo igual al original, pedida antes de vencer, con motivo registrado; **nunca automática** (D56).
4. **Identidad:** la solicitud del portal nace `IdentityVerified` (sesión autenticada); la de correo o papel nace `Received` y RH la verifica cotejando una identificación, sin guardar copia del documento; un representante solo por RH.
5. **Resolución autorizada** (D56; "firmada" en 08 §4.10): la registra el responsable (RH o `TenantAdmin`) en `POST /arco-requests/{id}/respond` con reautenticación de ≤ 10 min y MFA; su forma canónica (JCS) y su SHA-256 quedan en la bitácora, y la herramienta exige ese hash para ejecutar.
6. **Forma extra del esquema:** `ArcoResolution`, `ArcoCommandRun` y, en `PurgeLogEntry`, `ArcoRequestId`, `RetentionRunId` opcional (una operación ARCO no es una corrida) e `ItemsSha256`; y `LegalHold.Categories` (§6).
7. **Camino privilegiado (D56):** el contenedor de la herramienta con identidad administrada solo ejecuta procedimientos `retention.*` firmados (mecanismo de #48), sin suponer quién es dueño del esquema `retention` (§5, pregunta 10); `IsHeld()` se evalúa en C# bajo el candado de aplicación por tenant que comparten el alta y el levantamiento de holds; la `AuditEntry` la escribe la aplicación después, en la misma unidad de trabajo cuando se pueda.
8. **Alcance del legal hold (sustituye al 8 del borrador, incompatible con D56):** un hold nombra **sus categorías, al menos una**, y solo cubre esas; sin categorías se rechaza, en lugar de significar "nada" (perdería datos) o "todo" (D56 lo prohíbe). Sujetos de 06: persona, centro, razón social o tenant; el centro y la razón social cubren a quien estuvo adscrito o tuvo relación laboral con ellos en los días del dato; un dato sin días propios se trata como de todos los días. El texto libre (motivo, expediente) solo va a la bitácora como digest. Detalle en §7.
9. **Permisos:** leer, `Retention.View`; crear y revisar, `LegalHold.Manage` (`TenantAdmin`; RH o Auditor solo con concesión explícita, y falla cerrado); levantar, solo `TenantAdmin` con reautenticación (07). Ver §5, pregunta 4.
10. **`IsHeld()` al suprimir es la barrera;** nada extiende hoy un `RetainUntil`.
11. **Bloqueo:** durante la fase activa solo se registra la resolución; pasada la fase activa, `DataLifecycleState = 'Blocked'` (la lectura restringida de PRV-024 es de BLK-F2-001).
12. **Rectificar** marcajes es una propuesta de corrección (PRV-019); la ficha se rectifica en UX-077 y el comando liga el cambio a la solicitud.
13. **Oponer:** cambia el método o la regla de verificación asignada a uno sin ubicación ni foto, si la política del centro lo permite (08 §4.10).
14. **Almacenes que no existen:** figuran en el inventario como pendientes con su bloque (D56, §2); la respuesta al titular dice que no hay datos de esa categoría.
15. **El paquete de acceso** se entrega al titular si tiene cuenta; si no, RH lo entrega.
16. **Actor de la herramienta:** `System` con tipo `ArcoCommand`, más la identidad administrada del contenedor y la persona designada que lo opera, en la bitácora.
17. **`jornada-admin`** es un contenedor privado en Azure (D56), no un host con acceso general a SQL.
18. **Estados en UX-099:** se mapean los 8 de 06 a los de la pantalla en 33j-2.
19. **`ConflictOfInterest`:** quien resuelve no puede ser el titular.
20. **Evidencias** fechadas en `docs/privacy/evidence/` (TST-098).
21. **UX-043 sin adjuntos** en el MVP.

## 5. `PREGUNTA ABIERTA` para el dueño

Solo lo que D56 no responde; entre paréntesis, lo que se asume mientras tanto.

1. **Claves del catálogo para los plazos ARCO.** El invariante 7 pide parámetros legales desde el catálogo versionado, y 01 §5 no tiene claves para 20, 15 ni la ampliación (LFPDPPP), ni para los compromisos internos de D56 (reenvío en 3 días hábiles y alerta el día 15), que no son ley y no encajan en los niveles F, M, S o I. ¿Se agregan como se propone en §6 y con qué nivel los de D56? (El núcleo los recibe como argumentos; 33e-1, 33e-2 y 33f esperan el PR de documentación y un set nuevo del catálogo. Recomendación: nivel `F` con fundamento "D56", porque ningún tenant los cambia.)
2. **La "unidad" del legal hold.** 06 solo ofrece el centro de trabajo; D56 dice "unidad". ¿También área o equipo? (Solo centro.)
3. **Revisión del legal hold.** ¿Cada cuánto se revisa un hold activo y es un estado o un acto? (Un acto con bitácora que no cambia el estado; sin periodicidad forzada; UX-099 muestra la última revisión desde la bitácora.)
4. **Quién crea, revisa y levanta.** 06 dice `TenantAdmin` o RH con `LegalHold.Manage`; PRV-025 agrega al Auditor con permiso; 07 solo deja levantar a `TenantAdmin`. ¿Hace falta una segunda persona (cuatro ojos) para levantar? (`SUPUESTO` 9, sin cuatro ojos.)
5. **Hold de todo el tenant.** 06 lo permite; ¿es compatible con "el alcance necesario" de D56? (Se permite, con categorías explícitas y motivo, p. ej. una inspección de toda la empresa.)
6. **Días inhábiles.** ¿Calendario del art. 74 LFT (el del catálogo) o el de la autoridad de datos (LFPA art. 28)? ¿Hay hora de corte para la recepción? (LFT y sin hora de corte: plazos más cortos.)
7. **DML directo del rol de retención en las tablas Suppressible.** BLK-F0-004 §7 se lo concede; D56 habla de "sin DML directo". ¿La ratificación de #48 lo retira? (La identidad del contenedor solo recibe `EXECUTE` sobre procedimientos firmados; la concesión de BLK-F0-004 se queda hasta que #48 diga otra cosa.)
8. **Extrabajador sin cuenta vigente** (la cuenta vive hasta 90 días después de la baja). ¿RH registra su solicitud con identificación cotejada o se le da un acceso limitado al portal? (RH la registra, 08 §4.10 paso 2.)
9. **Finalidades propias de Jornada.** ¿Qué datos trata Jornada como responsable (cuentas de administradores, contacto comercial y de facturación, soporte, bitácoras de seguridad de la plataforma) y quién responde esas solicitudes? (El runbook los lista como pendientes; las responde el responsable operativo directamente, sin reenvío.)
10. **Dueño del esquema `retention`** (planteada en #48 §4, no aquí; se registra porque 33g-1, 33g-2 y TST-119 dependen de ella). 06 §8 lo da a `jornada_retention_role`, y con ese dueño un miembro del rol puede conceder `EXECUTE` y alterar los procedimientos firmados. (Nada en este bloque lo supone; 33g-1 espera la respuesta en #48. La propuesta de #48 es un usuario sin inicio de sesión dedicado.)

## 6. Cambios a docs propuestos del bloque (PR de documentación aparte)

- **01 §5:** sección nueva "Protección de datos" con `arco_response_business_days` (20), `arco_effect_business_days` (15) y `arco_extension_max_count` (1), nivel `F`, fundamento LFPDPPP; y los compromisos de D56 `arco_processor_forward_business_days` (3) y `arco_preventive_alert_business_day` (15), con el nivel que el dueño decida (§5, pregunta 1).
- **05 §3.4 y §9.2 (y la fila PRV-023..026 de §17):** el contenido de `Compliance.Contracts.Retention` (`DataCategory`, `IPersonalDataHandler`, `IRetentionHandler`, `ILegalHoldQueries`, eventos); `IPersonalDataHandler : IRetentionHandler`; la tubería única y el gate del inventario (§2).
- **06 ENT-LegalHold:** `Categories` (conjunto no vacío de `DataCategory`, D56); periodo inclusivo en sus dos extremos; alcance inmutable; la semántica de `IsHeld(employeeId, días del dato, categoría)` con adscripción en esos días y el dato sin días propios; la revisión como acto en `AuditEntry` (`LegalHoldReviewed`, `LegalHoldReleased` en la lista de `Action`).
- **06 ENT-RetentionPolicy:** el valor `Devices` que pide la fila "Dispositivos" de 06 §8, o quitar esa fila.
- **06 ENT-ArcoRequest y ENT-PurgeLogEntry:** fecha y constancia del reenvío del encargado, motivo de la ampliación, `ArcoResolution`, `ArcoCommandRun`, y en `PurgeLogEntry` `ArcoRequestId`, `RetentionRunId` opcional e `ItemsSha256` (`SUPUESTO` 6).
- **07 API-Privacy-Admin:** `categories` obligatorio al crear un hold; `POST /legal-holds/{id}/review`; motivo obligatorio en `/extend`; el registro y la constancia del reenvío.
- **08 §4.4 (último párrafo) y PRV-025:** el hold suspende la supresión **de las categorías que nombra** en su alcance (D56), no "toda supresión"; **PRV-018:** "días hábiles" y la alerta preventiva del día 15 (D56); **PRV-021:** el reenvío es un compromiso interno que no reinicia ni amplía el plazo legal; **§4.10:** la herramienta como contenedor privado con identidad administrada y "resolución autorizada".
- **10 BLK-F1-033:** la entrega parcial de D56 y la repetición del simulacro en staging.
- **06 §8 (dueño del esquema `retention`) y TST-119:** no se proponen aquí; están en el PR #48 (§4, `PREGUNTA ABIERTA`) y este bloque sigue lo que resuelva.
- **11 TST-073:** el hold de la prueba nombra las categorías que se intentan suprimir; **TST-098:** la entrega parcial (almacenes existentes) y el simulacro en CI más su repetición en staging.

## 7. Núcleo puro: legal hold, categorías y días hábiles (parte 33a-1)

| Qué | Dónde | Cómo |
|---|---|---|
| Categorías de datos | `Compliance.Contracts/Retention/DataCategory.cs` | Las diez de 06 ENT-RetentionPolicy, en su orden y con sus nombres exactos (son los valores que guardarán `RetentionPolicy`, `PurgeLogEntry` y las categorías de un hold). Pública en la parte `Retention` de los contratos, la que 05 §3.4 deja consumir a todos, porque cada módulo declarará con ella lo que guarda (§2). |
| Legal hold | `Compliance/Domain/Retention/LegalHold.cs` | Tipos de alcance de 06 (`Employee`, `WorkSite`, `Employer`, `Tenant`), estados (`Active`, `Released`), el alcance (sujeto, categorías, periodo opcional), el borrador, el hold y su levantamiento, y los motivos de rechazo. |
| Reglas del hold | `Compliance/Domain/Retention/LegalHolds.cs` | `Check` da los problemas de un borrador (sin sujeto, tipo desconocido, sin categorías, categoría desconocida, periodo invertido, expediente o motivo vacío o más largo que su columna de 06). `Place` lo coloca activo, con una copia congelada de sus categorías. `DecideReview` y `DecideRelease` deciden la revisión y el levantamiento (solo de un hold activo, nunca antes de colocarlo, el levantamiento con motivo); `Release` lo levanta. `Covers` es la regla de `IsHeld()`: el hold rige en el instante (de su colocación, incluida, a su levantamiento, excluido), nombra la categoría, su periodo toca los días del dato y el sujeto es la persona, un centro o una razón social donde estuvo uno de esos días, o el tenant. `Covering` da los holds que cubren (lo que reporta un `HeldSkipped`) e `IsHeld`, si alguno cubre. |
| Días hábiles | `Compliance/Domain/Arco/BusinessCalendar.cs` | Un calendario de los años cuyos festivos se leyeron. `IsBusinessDay` (lunes a viernes, no festivo), `BusinessDayAfter(fecha, n)` (el día hábil `n` contado después de la fecha, que nunca cuenta), `BusinessDaysElapsed(fecha, hoy)` (qué día del plazo es hoy) y `DateOf(instante, zona)` (la fecha de recepción en la zona IANA del tenant). Falla cerrado fuera de sus años. |

28 pruebas nuevas en `tests/Jornada.Modules.Compliance.Tests` (146 en total): `Retention/LegalHoldsTests.cs` (17), `Retention/DataCategoryTests.cs` (1) y `Arco/BusinessCalendarTests.cs` (10). Los festivos de las pruebas son los de 2026 y 2027 de 01 §5.4, como datos de prueba.

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Un hold nombra sus categorías, al menos una, y solo cubre esas** (D56; sustituye al `SUPUESTO` 8 del borrador). 06 no tiene la columna y 08 §4.4 todavía dice "toda supresión … del alcance"; por la precedencia de AGENTS.md (README > 06 > 08) rige D56, y el cambio va a §6. Un borrador sin categorías se rechaza en lugar de significar "nada" (dejaría correr la supresión y perdería datos) o "todo" (D56 lo prohíbe). Quien necesita todas las categorías las nombra: es una elección explícita y autorizada, que la UI nunca preselecciona.
- `SUPUESTO:` **Los estados son los dos de 06** (`Active`, `Released`): un hold congela desde el instante en que se coloca, sin borrador que deje los datos sin protección mientras espera. La **revisión** de D56 es un acto con bitácora que no cambia nada; un alcance distinto es un levantamiento y un hold nuevo (06: "mutable solo en estado").
- `SUPUESTO:` **El periodo del hold y los días del dato son inclusivos en sus dos extremos**, y un hold rige de su colocación (incluida) a su levantamiento (excluido). Un dato está cubierto cuando alguno de sus días cae en el periodo y, para un centro o una razón social, la persona estuvo adscrita o tuvo relación laboral con él en uno de esos días: hace falta un día que esté en los tres (`D56_a_hold_on_a_work_site_and_a_period_needs_a_day_in_both`). La relación laboral incluye su fecha de baja (`EmploymentPeriod`) y la adscripción excluye su `ValidTo` (`AdscriptionPeriod`), como en Organization.
- `SUPUESTO:` **Los días del dato son los días a los que se refiere**, en la zona de su registro (el día de un marcaje, los días de una solicitud; para una corrección, el día del marcaje que corrige). **Un dato sin días propios** (una cuenta, un documento sin fecha) se trata como de todos los días: cualquier periodo lo toca, y un centro o una razón social lo cubre si la persona estuvo ahí en algún día del periodo. Lo que no se puede ubicar fuera del alcance no se suprime.
- `SUPUESTO:` **La regla recibe a la persona como Organization la ubica en el tiempo** (`EmployeePlacements`). Si Organization no la puede ubicar en algún día del dato, un hold sobre un centro o una razón social **la retiene**. Eso pasa cuando no tiene adscripciones o relaciones laborales, o cuando ninguna cubre ese día: un hueco, o un marcaje después de la baja, que D18 nunca descarta. Lo decide la propia regla, no el llamador, y solo queda libre quien está ubicado en otro lado todos esos días. Un dato sin días propios se ubica donde la persona estuvo alguna vez. Quien no pueda resolver a la persona (un usuario que no es trabajador) trata el dato como retenido, nunca como libre (33c). Un tipo de alcance que la regla no conoce también retiene.
- `SUPUESTO:` **La regla no compara el tenant:** los holds se leen bajo RLS del tenant del dato (33c), así que un hold de otro tenant nunca llega a la regla.
- `SUPUESTO:` **Los textos libres** (expediente, motivo, motivo del levantamiento) se validan contra las columnas de 06 (120 y 400) y nunca se escriben en logs; en la bitácora solo van como digest (§4, `SUPUESTO` 8).
- `SUPUESTO:` **Días hábiles:** lunes a viernes menos los festivos que se le dan; quien construye el calendario le pasa los días de descanso obligatorio **nacionales** del catálogo (`StatutoryHoliday` sin `StateCode`) de cada año que declara. El calendario no lee el catálogo (es puro) y no tiene ningún plazo: `n` es un argumento (invariante 7). Elegir el art. 74 LFT y no el calendario de la autoridad de datos adelanta los plazos, nunca los atrasa (§4, `SUPUESTO` 1; §5, pregunta 6).
- `SUPUESTO:` **El día 1 es el primer día hábil después de la fecha de recepción**, sea esta hábil o no (recibida en sábado, domingo o festivo, el día 1 es el siguiente hábil; en viernes, el lunes), y **la fecha de recepción es la del instante en la zona IANA del tenant**, sin hora de corte (una hora de corte atrasaría todos los plazos).
- `SUPUESTO:` **El calendario falla cerrado fuera de sus años** (`InvalidOperationException`): un plazo que cruza a un año cuyos festivos no se leyeron nunca se calcula con una suposición. Los plazos de una solicitud abarcan a lo más dos años, así que bastan el de la recepción y el siguiente; un festivo fuera de los años declarados es un error de quien construye el calendario (`ArgumentException`).
- `DataCategory` va en `Compliance.Contracts.Retention`, no en `Domain/`: es una enumeración cerrada (los contratos solo llevan ids y enumeraciones) y la usarán los handlers de todos los módulos (33c). No agrega referencias ni cambia ningún `packages.lock.json`.

### Trazabilidad

| Requisito | Código | Prueba(s) |
|---|---|---|
| D56 (retención legal acotada: categorías explícitas, nunca todo por defecto) | `LegalHolds.Check`, `Place`, `Covers` | `LegalHoldsTests.D56_a_hold_without_categories_is_refused_instead_of_freezing_everything_or_nothing`; `D56_TST_098_d_a_hold_covers_only_the_categories_it_names`; `D56_the_categories_of_a_placed_hold_cannot_change_afterwards`; `D56_a_draft_with_its_scope_categories_case_reference_and_reason_has_no_problems` |
| D28, PRV-025 (persona, centro, razón social, periodo, con expediente) | `LegalHolds.Check`, `Covers` | `D28_a_draft_needs_a_subject_an_ordered_period_a_case_reference_and_a_reason`; `PRV_025_a_hold_on_a_person_…`, `…_on_a_work_site_…`, `…_on_a_legal_entity_…`, `…_on_the_tenant_…`; `D28_a_hold_on_a_period_covers_the_data_of_its_days_both_ends_included`; `D56_a_hold_on_a_work_site_and_a_period_needs_a_day_in_both` |
| TST-073 (parte U: nada se suprime mientras rige; el levantamiento queda registrado), RF-AUT-008 (mínimo) | `LegalHold.IsInForceAt`, `LegalHolds.Release` | `TST_073_RF_AUT_008_nothing_is_suppressed_while_the_hold_is_in_force_and_its_release_is_recorded` |
| D56 (revisar y levantar con autorización y bitácora: la parte pura) | `LegalHolds.DecideReview`, `DecideRelease` | `D56_only_an_active_hold_is_reviewed_or_released_and_a_release_needs_its_reason` |
| D28, 06 ENT-LegalHold (`IsHeld()` y lo que reporta `HeldSkipped`) | `LegalHolds.IsHeld`, `Covering` | `D28_PRV_025_IsHeld_is_true_when_any_hold_covers_and_names_the_ones_that_do_for_the_report`; `A_kind_of_scope_the_rule_does_not_know_freezes_instead_of_letting_a_suppression_through`; `D28_a_person_with_no_adscriptions_or_employments_is_held_by_a_work_site_or_legal_entity_hold_instead_of_freed`; `D28_a_datum_on_a_day_the_person_cannot_be_placed_is_held_by_a_work_site_or_legal_entity_hold` |
| 06 ENT-RetentionPolicy `DataCategory`, D56 (contrato por categoría) | `DataCategory` | `DataCategoryTests.D56_the_categories_are_exactly_the_ten_values_of_06_in_its_order` |
| PRV-018, D56 (plazos en días hábiles: día 1, alerta del día 15, determinación en 20, ejecución en 15 más) | `BusinessCalendar.BusinessDayAfter`, `BusinessDaysElapsed` | `BusinessCalendarTests.PRV_018_day_1_…`, `PRV_018_a_receipt_on_a_weekend_or_a_holiday_…`, `D56_PRV_018_the_alert_falls_on_business_day_15_…`, `D56_the_execution_counts_…`, `PRV_018_a_count_crosses_the_year_…`, `PRV_018_the_business_days_elapsed_…`, `A_holiday_on_a_weekend_changes_nothing` |
| PRV-021, D56 (reenvío en ≤ 3 días hábiles) | `BusinessCalendar.BusinessDayAfter` | `D56_PRV_021_the_forward_to_the_employer_skips_a_holiday_in_the_middle` |
| Invariantes 7 y 8 (sin constantes legales; zonas IANA, NodaTime) | `BusinessCalendar` (festivos y `n` como argumentos; `DateOf`) | `PRV_018_the_date_of_receipt_is_the_date_in_the_IANA_zone_of_the_tenant`; `The_calendar_knows_only_its_years_and_refuses_what_it_cannot_count` |

No registra requisitos en los gates (`implemented-rf.txt`, `implemented-sec.txt`): ningún RF ni PRV queda cubierto de punta a punta con un núcleo puro; TST-073 y TST-098 se acreditan en 33g-2 y 33l.

### Cambios a docs propuestos (PR de documentación aparte)

- 06 ENT-LegalHold: `Categories` y la semántica de `Covers` de esta parte (ya en §6).
- 06 ENT-RetentionPolicy: `Devices` (ya en §6).
- 01 §5: las claves de los plazos (ya en §6).

### Verificación local

Desde la raíz, con .NET 10.0.404: `dotnet restore Jornada.slnx --locked-mode`, `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` (0 advertencias), `dotnet test --project tests/Jornada.Modules.Compliance.Tests -c Release --no-build` (146), `dotnet test --project tests/Jornada.ArchitectureTests -c Release --no-build`, `dotnet test --project tests/Jornada.Repo.Tests -c Release --no-build`, `python3 .github/scripts/check-pins.py`, `python3 tools/check_rf_tests.py`, `python3 tools/check_sec_tests.py` y `python3 tools/check_conventional_commits.py`.

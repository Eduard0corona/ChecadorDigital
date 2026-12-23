# 06 — Modelo de datos `ENT`

> **Dueño de los IDs** `ENT-<Nombre>`.
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026.
> **Vinculante:** README D1–D63 (en especial D12, D14, D17, D18, D22, D23, D25–D30 y D33–D41), 05 §4, §5, §12 y **§13 (principios de datos)**, ADR-002/003/004/011/014/015/016/019.
> **Relación:** `03` (reglas, estados, claves de política), `04` §2 y §7 (contrato de los hechos `rep.*` y parámetros `P.Reports.*`), `02` §7 (glosario: los nombres de tablas y enumeraciones salen de ahí), `08` §3–§4 (inventario, retención, cifrado), `07` (API que expone este modelo).
> **Convenciones:** `SUPUESTO:` y `PREGUNTA ABIERTA:` como en el README. Identificadores de código y esquema en inglés.

---

## 0. Resumen

- **Una base Azure SQL Database General Purpose zone-redundant** (D23, ADR-019), compartida por todos los tenants, con **un esquema por módulo** y **Row-Level Security** por `TenantId` en todas las tablas de negocio (ADR-002).
- **Registro probatorio append-only** (`time.Punch` y eventos) sin datos personales en claro; los datos suprimibles (coordenadas, IP, selfie, texto libre) viven en tablas 1:1 separadas, con compromiso criptográfico con sal en la cadena (ADR-004).
- **Cadena SHA-256 por (tenant, trabajador)** en `integ.LedgerEntry` + raíz Merkle diaria por razón social en `integ.DailyMerkleRoot` + anclaje WORM en `integ.DailyAnchor` (ADR-003).
- **Todo lo derivado es proyección recalculable** (`time.PunchView`, `att.WorkdayRecord`, `rep.*`): nunca tiene valor probatorio propio.
- **Cifrado de sobre en la aplicación** (KEK por tenant en Key Vault → DEK por tenant-año) para columnas sensibles y blobs; crypto-shredding en la baja del tenant.
- **Reportes sin réplica de lectura** (D23): se sirven de hechos diarios y semanales precalculados con columnstore.

---

## 1. Convenciones

### 1.1 Nombres

| Elemento | Regla | Ejemplo |
|---|---|---|
| Esquema | Uno por módulo (05 §3.2), minúsculas | `time`, `org`, `att` |
| Tabla | PascalCase **singular**, nombre del glosario 02 §7 | `time.Punch`, `req.VacationRequest` |
| Columna | PascalCase; FK `<Entidad>Id`; instantes `…Utc`; fechas de negocio `…Date`; horas locales `…Local`; minutos `…Minutes` | `TrustedOccurredAtUtc`, `WorkdayDate`, `LateMinutes` |
| Enumeración | `varchar(32)` con el valor en inglés + `CHECK` de dominio | `PunchType IN ('ClockIn','ClockOut','BreakStart','BreakEnd')` |
| Booleano | `bit NOT NULL` con prefijo `Is`/`Has` | `IsProvisional` |
| PK / UQ / IX / CK / FK | `PK_<Tabla>`, `UQ_<Tabla>_<Cols>`, `IX_<Tabla>_<Cols>`, `CK_<Tabla>_<Regla>`, `FK_<Tabla>_<Ref>` | `UQ_Punch_TenantId_ClientPunchId` |
| Historial de migraciones | `__EFMigrationsHistory` en el esquema de cada módulo | `time.__EFMigrationsHistory` |

**Mapa de nombres pedidos en el encargo → nombres del glosario** (C-07 de 03; se usan los de la derecha):

| Encargo | Glosario / 05 | Encargo | Glosario / 05 |
|---|---|---|---|
| AllowedNetwork | `AllowedIpRange` | WeeklySummary | `Timesheet` (+ `TimesheetAcknowledgement`, `TimesheetObjectionCase`, `TimesheetObjectionCaseOperation`, `TimesheetObjectionCaseLink`) |
| KioskDevice | `Kiosk` (`KioskDevice` es el rol) | RecordingAgreement | `TimeRecordingAgreement` + `AgreementAcceptance` |
| Device | `EmployeeDevice` | PeriodClose | `PayPeriod` + `PayPeriodClose` |
| OrgUnit | `Department` | EarlyLeave / HourPermission | `EarlyDepartureRequest` / `HourlyLeaveRequest` |
| WorkModalityAssignment | `WorkModeAssignment` | LegalParameterSet | `RegulatoryParameterSet` |
| TravelAssignment | `BusinessTrip` | HashChain / ChainLink | `ChainHead` / `LedgerEntry` |
| PunchVerificationEvidence | `PunchLocation` + `PunchNetwork` + `PunchEvidence` (+ `PunchNote`) | DataSubjectRequest | `ArcoRequest` |
| AuditLog | `AuditEntry` | RetentionJob / PurgeLog | `RetentionRun` / `PurgeLogEntry` |
| Export | `ExportJob` (+ `ExportFile`) | Schedule / ShiftAssignment | `WorkSchedule` / `ScheduleAssignment` |

### 1.2 Esquemas por módulo

| Esquema | Módulo (05 §3.2) | RLS | Notas |
|---|---|---|---|
| `plat` | Platform | **No** | Catálogos globales y control del SaaS; prohibido guardar datos personales de trabajadores |
| `identity` | Jornada.Identity (host) | **No** | ASP.NET Core Identity + OpenIddict; solo IDs de tenant/trabajador |
| `org` | Organization | Sí | Estructura, trabajadores, roles, políticas, kioscos |
| `compl` | Compliance | Sí | Convenio, aviso, consentimientos, ARCO, retención, legal hold, auditoría, llaves, adjuntos |
| `sched` | Scheduling | Sí | Horarios, turnos, festivos, modalidades, viajes |
| `time` | TimeTracking | Sí | Dispositivos, marcajes, evidencias, señales, revisiones, correcciones |
| `att` | Attendance | Sí | Jornada calculada, incidencias, avisos, extra detectada, resumen semanal, cierre |
| `req` | Requests | Sí | Solicitudes, vacaciones, ausencias, motor de aprobaciones |
| `notif` | Notifications | Sí | Notificaciones, entregas, preferencias, tokens push |
| `integ` | Integrity | Sí | Ledger, cabezas de cadena, raíces y anclajes |
| `rep` | Reporting | Sí | Hechos, dimensiones, exportaciones, layouts |
| `api` | Host `Jornada.Api` | Sí | `IdempotencyRecord` |
| `outbox` | Infraestructura | **No** | Outbox/Inbox (solo IDs y enumeraciones) |
| `hangfire` | Infraestructura | **No** | Esquema propio de Hangfire |
| `Security`, `retention` | `db/security/` | — | Funciones de predicado RLS; procedimientos de purga (§5.4, §8) |

Sin FKs entre esquemas distintos (05 §13.1): las referencias entre módulos son IDs y se validan por contrato. Dentro de un esquema, FKs normales con `ON DELETE NO ACTION` (nunca cascada sobre tablas probatorias).

### 1.3 Tipos

| Concepto | Tipo SQL | Regla |
|---|---|---|
| Identificador | `uniqueidentifier` | **UUIDv7** generado en la aplicación (`Guid.CreateVersion7()`); el móvil genera `ClientPunchId`. Nunca `NEWID()`/`NEWSEQUENTIALID()` |
| Secuencias técnicas | `bigint IDENTITY` | Solo `outbox.OutboxMessage`, `compl.AuditEntry` y colas internas |
| Instante | `datetime2(3)` UTC, sufijo `Utc` | Lo fija la app con `TimeProvider` (05 §12); `DEFAULT SYSUTCDATETIME()` solo como red de seguridad en columnas de auditoría |
| Hora de pared del dispositivo | `datetimeoffset(3)` | Conserva el desplazamiento capturado (RN-001) |
| Fecha de negocio | `date` | `WorkdayDate`, `ValidFrom`/`ValidTo` de vigencias administrativas |
| Hora local de horario | `time(0)` | Siempre acompañada de la zona del contexto |
| Zona horaria | `varchar(64)` | ID IANA; prohibido `AT TIME ZONE` en SQL |
| Duraciones | `int` en **minutos** (o segundos si el nombre termina en `Seconds`) | RN: segundos internos, minutos con `floor` una sola vez |
| Días de vacaciones | `decimal(5,2)` | Proporcionales con 2 decimales (RN-109) |
| Montos (plataforma) | `decimal(12,2)` MXN | Solo planes y suscripción; nunca montos de nómina |
| Coordenadas de **centros** (no personales) | `decimal(9,6)` + `geography` | Geocercas y centros |
| Coordenadas de **trabajadores** | `varbinary` cifrado | Nunca en claro (§6) |
| Hash / compromiso | `binary(32)` | SHA-256 / HMAC-SHA256 |
| Texto libre | `nvarchar(1000)` (máx.) | Solo en tablas suprimibles `*Note` |
| JSON | `nvarchar(max)` + `CHECK (ISJSON(col) = 1)` | `SUPUESTO:` no se usa aún el tipo nativo `json` de Azure SQL para no atar el modelo a la versión del motor |
| Bytes canónicos del ledger | `varbinary(4000)` | UTF-8 exacto que se hashea; *in-row* para compresión de página |
| Longitudes de texto | nombres `nvarchar(100)`, nombres de entidad `nvarchar(200)`, correo `nvarchar(254)`, teléfono `varchar(16)` (E.164), RFC `varchar(13)`, códigos `varchar(32/64)` | — |

### 1.4 Columnas comunes

- **Entidades mutables** (configuración, solicitudes, proyecciones con edición): bloque `[C]` = `TenantId uniqueidentifier NOT NULL`, `CreatedAtUtc datetime2(3) NOT NULL`, `CreatedByUserId uniqueidentifier NULL`, `UpdatedAtUtc datetime2(3) NULL`, `UpdatedByUserId uniqueidentifier NULL`, `RowVersion rowversion NOT NULL`. `RowVersion` es la concurrencia optimista de EF Core (`IsRowVersion()`) y se expone como `ETag` (07 §1.6).
- **Eventos append-only**: bloque `[E]` = `TenantId`, `RecordedAtUtc datetime2(3) NOT NULL` (hora confiable del servidor), `ActorUserId uniqueidentifier NULL`, `ActorKind varchar(16) NOT NULL CHECK IN ('User','System','Kiosk','Support')`, `OnBehalfOfUserId uniqueidentifier NULL` (delegación).
- **Vigencias de negocio**: `ValidFrom date NOT NULL`, `ValidTo date NULL` (exclusivo, `[ValidFrom, ValidTo)`), `CHECK (ValidTo IS NULL OR ValidTo > ValidFrom)`; el solapamiento se impide en la aplicación con bloqueo `UPDLOCK` sobre la entidad padre y se verifica con prueba de integración. Las geocercas versionan por **instante** (`ValidFromUtc`/`ValidToUtc`) porque se evalúan a la hora confiable.
- **Sin borrado lógico genérico** (05 §13.3): configuración con `Status` (`Active`/`Inactive`); los datos personales se suprimen físicamente o se disocian.
- `TenantId` es la **primera columna** de toda clave agrupada de negocio (ADR-002).

### 1.5 Notación del catálogo (§3)

Tipos abreviados: `uid` uniqueidentifier · `dt` datetime2(3) UTC · `dto` datetimeoffset(3) · `vc(n)` varchar · `nvc(n)` nvarchar · `vb(n)` varbinary · `b32` binary(32) · `json` nvarchar(max) con ISJSON · `dec(p,s)` decimal. Sufijo `?` = admite nulos.
Marcas: **DP** dato personal · **DS** dato sensible (LFPDPPP o lista de SEC-034) · **SUP** suprimible (retención o disociación borra o anonimiza) · **ENC** cifrado de sobre (`varbinary` + `KeyVersion`) · **COM** su compromiso entra a la cadena · **AO** tabla append-only.
Retención (detalle §8): **R-LAB** (D17: activo durante la relación y 1 año tras la baja; bloqueado hasta 5 años tras la baja; después disociación) · **R-GEO** 90 días · **R-SELFIE** 90 días (D27) · **R-IP** 1 año · **R-AUD** 5 años · **R-CTA** cuenta + 90 días · **R-TEN** vida del tenant · **R-OPS** operativa corta (indicada).

---

## 2. Diagramas entidad-relación

Leyenda: línea continua `--` = FK dentro del esquema; línea punteada `..` = referencia lógica entre módulos (ID sin FK, 05 §13.1). Se omiten columnas; ver §3.

### 2.1 Plataforma, identidad y organización

```mermaid
erDiagram
  Tenant ||--o{ Subscription : contrata
  Plan ||--o{ Subscription : define
  Tenant ||--o{ UsageDaily : mide
  RegulatoryParameterSet ||--o{ RegulatoryParameter : agrupa
  Tenant ||..o{ TenantMembership : "membresías"
  User ||--o{ TenantMembership : "pertenece"
  TenantMembership }o..o| Employee : "es (opcional)"
  Employer ||--o{ EmployerRegistration : "registros IMSS"
  Employer ||--o{ WorkSiteEmployer : opera
  WorkSite ||--o{ WorkSiteEmployer : "aloja"
  WorkSite ||--o{ Geofence : tiene
  Geofence ||--o{ GeofenceVersion : versiona
  WorkSite ||--o{ AllowedIpRange : "rangos IP"
  WorkSite ||--o{ Kiosk : tiene
  Kiosk ||--|| KioskStatus : latido
  Employee ||--o{ Employment : "relaciones laborales"
  Employer ||--o{ Employment : contrata
  Employee ||--o{ EmployeeAssignment : "adscripción y área"
  WorkSite ||--o{ EmployeeAssignment : "centro"
  Department ||--o{ EmployeeAssignment : "area"
  Department ||--o{ Department : "padre"
  Employee ||--o{ ManagerAssignment : "jefe (historial)"
  Team ||--o{ TeamMembership : "miembros"
  PolicyGroup ||--o{ PolicyGroupMembership : "miembros"
  Employee ||--o{ KioskCredential : "PIN / credencial"
  User ||..o{ RoleAssignment : "roles con alcance"
  PolicyGroup ||--o{ PolicyValue : "valores por clave"
  Employee ||--o{ RegistrationExemption : "exento (RN-241)"
```

### 2.2 Planeación

```mermaid
erDiagram
  WorkSchedule ||--o{ WorkScheduleVersion : versiona
  ShiftRotation ||--o{ WorkScheduleVersion : "usa posiciones"
  WorkScheduleVersion ||..o{ ScheduleAssignment : "se asigna"
  ShiftRotation ||..o{ ScheduleAssignment : "se asigna"
  Employee ||..o{ ShiftOverride : "cambio por fecha"
  Employee ||..o{ WorkModeAssignment : "modalidad base"
  HybridPattern ||..o{ WorkModeAssignment : "patrón híbrido"
  Employee ||..o{ WorkModeException : "excepción del día"
  Employee ||..o{ BusinessTrip : viaja
  BusinessTrip ||--o{ BusinessTripLeg : tramos
  Employee ||..o{ TeleworkLocation : "domicilio teletrabajo"
  HolidayCalendar ||--o{ HolidayCalendarEntry : contiene
  StatutoryHoliday }o..o{ HolidayCalendar : "nacionales (plat)"
  WorkWeekDistribution }o..o{ ScheduleAssignment : "acuerdo de distribución"
```

### 2.3 Registro e integridad

```mermaid
erDiagram
  EmployeeDevice ||--o{ Punch : firma
  Kiosk ||..o{ Punch : "captura (org)"
  Punch ||--o| PunchLocation : "coordenadas (SUP)"
  Punch ||--o| PunchNetwork : "IP (SUP)"
  Punch ||--o| PunchEvidence : "selfie (SUP)"
  Punch ||--o{ PunchAnnotation : "notas D30"
  PunchAnnotation ||--|| PunchNote : "texto (SUP)"
  Punch ||--o{ RiskSignal : señales
  Punch ||--o{ PunchStatusChange : revisiones
  Punch ||--|| PunchView : "estado vigente"
  Punch ||--o{ PunchCorrection : "objetivo"
  PunchCorrection ||--o{ PunchCorrectionEvent : ciclo
  PunchCorrection ||--o| PunchCorrectionOperationOutcome : "resultado del puerto"
  PunchCorrection ||--o| Punch : "crea (AddPunch)"
  CorrectionBatch ||--o{ PunchCorrection : "masiva"
  EmployeePunchState ||..|| Punch : "último marcaje"
  ChainHead ||--o{ LedgerEntry : "cabeza por trabajador"
  LedgerEntry }o..|| Punch : "SourceId"
  DailyAnchor ||--o{ DailyMerkleRoot : "raíz por razón social"
  DailyMerkleRoot ||--o{ AnchorReceipt : "sello F2"
  AuditChainHead ||..o{ AuditEntry : "cadena de bitácora"
```

### 2.4 Jornada calculada y solicitudes

```mermaid
erDiagram
  WorkdayRecord ||--o{ Incident : "retardos, salidas"
  WorkdayRecord ||--o{ MissingPunch : faltantes
  WorkdayRecord }o--|| WorkweekRecord : "semana"
  WorkweekRecord ||--o{ OvertimeRecord : "extra detectada"
  WorkdayRecord ||--o| UnjustifiedAbsence : "falta"
  LateArrivalNotice }o..|| WorkdayRecord : "liga ClockIn"
  AbsenceNotice ||..o| LeaveRequest : "clasificación"
  Justification }o--|| Incident : justifica
  Timesheet ||--o| TimesheetAcknowledgement : "respuesta definitiva"
  Timesheet ||--o| TimesheetObjectionCase : "objeción D29"
  TimesheetObjectionCase ||--o{ TimesheetObjectionCaseOperation : "altas por el puerto"
  TimesheetObjectionCase ||--o{ TimesheetObjectionCaseLink : "vínculos con casos y correcciones"
  PayPeriod ||--o{ PayPeriodClose : "cierres y reaperturas"
  PayPeriodClose ||--o{ ExtemporaneousAdjustment : "ajustes"
  Request ||--o| LateArrivalPermissionRequest : subtipo
  Request ||--o| EarlyDepartureRequest : subtipo
  Request ||--o| HourlyLeaveRequest : subtipo
  Request ||--o| VacationRequest : subtipo
  Request ||--o| LeaveRequest : subtipo
  Request ||--o| MedicalLeave : subtipo
  Request ||--o| OvertimeRequest : subtipo
  Request ||--o{ RequestEvent : transiciones
  Request ||--o{ Absence : "materializa días"
  AbsenceType ||--o{ Absence : clasifica
  VacationEntitlementPeriod ||--o{ VacationLedgerEntry : movimientos
  VacationEntitlementPeriod ||--|| VacationBalance : saldo
  ApprovalRoute ||..o{ ApprovalStep : "ruta congelada"
  ApprovalStep ||--o{ ApprovalEscalation : escalamientos
  ApprovalDelegation ||..o{ ApprovalStep : "redirige"
```

### 2.5 Cumplimiento, notificaciones e información

```mermaid
erDiagram
  TimeRecordingAgreement ||--o{ TimeRecordingAgreementVersion : versiona
  TimeRecordingAgreementVersion ||--o{ AgreementAcceptance : "actos"
  EmployeeAgreementStatus }o--|| TimeRecordingAgreementVersion : "última aceptada"
  PrivacyNotice ||--o{ PrivacyNoticeVersion : versiona
  PrivacyNoticeVersion ||--o{ ConsentEvent : "consentimientos"
  LegalHold }o..o{ Employee : congela
  ArcoRequest ||--o{ ArcoRequestEvent : ciclo
  RetentionRun ||--o{ PurgeLogEntry : bitácora
  AuditEntry ||--o| AuditEntryNetwork : "IP (SUP)"
  Notification ||--o{ NotificationDelivery : canales
  MissingPunchEscalationNotice ||..o{ Notification : "aviso web"
  DailyEmployeeFact }o..|| WorkdayRecord : "proyección"
  WeeklyEmployeeFact }o..|| WorkweekRecord : "proyección"
  ExportJob ||--o{ ExportFile : archivos
  ExportJob ||..o| PublicVerificationRecord : "folio público (plat)"
  PayrollExportLayout ||..o{ ExportJob : "formato"
```

---

## 3. Catálogo de entidades

Las entidades núcleo (DDL en §10) llevan tabla completa; el resto usa la notación compacta de §1.5. "Índices" justifica cada índice por la ruta que atiende; en tablas de la ruta caliente del marcaje se minimiza su número (05 §13.4).

### 3.1 Plataforma (`plat`, sin RLS)

#### ENT-Tenant · `plat.Tenant`
Organización cliente: frontera de aislamiento y de facturación (RF-PLT-001, RF-PLT-005). Mutable. Retención: hasta la purga del tenant + constancia (PRV-027). Sin datos personales de trabajadores.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No | No | PK; es el `TenantId` de todo el modelo |
| `ShortCode` | vc(8) | No | No | No | Código base32 corto, único; entra al QR rotativo (`tenantShort`, ADR-006) |
| `DisplayName` | nvc(200) | No | No | No | Nombre comercial |
| `Status` | vc(16) | No | No | No | `Trial`, `Active`, `Grace`, `Suspended`, `Cancelled`, `Offboarding`, `Purged` (RF-PLT-005; PA-12: `Suspended` bloquea marcaje solo tras la gracia) |
| `DefaultTimeZone` | vc(64) | No | No | No | IANA por defecto para tenants nuevos |
| `DataRegion` | vc(32) | No | No | No | `mexicocentral` (D12) |
| `KekKeyName` | vc(127) | No | No | No | Nombre de la KEK del tenant en Key Vault (ADR-004) |
| `KekStatus` | vc(16) | No | No | No | `Active`, `PendingDestruction`, `Destroyed` |
| `TrialEndsAtUtc` | dt | Sí | No | No | Fin de prueba (RF-PLT-001) |
| `OffboardingStartedAtUtc` / `PurgedAtUtc` | dt | Sí | No | No | Inicio de la baja y purga: exportación completa disponible 30 días, purga a más tardar a los 90 (05 §9.2, RF-PLT-005) |
| `DatabaseRef` | vc(128) | Sí | No | No | Base dedicada (Fase 2, `plat.TenantDatabase`); nulo = compartida |
| `CreatedAtUtc`, `UpdatedAtUtc`, `RowVersion` | — | — | No | No | Auditoría y concurrencia |

PK `Id` (agrupada; bajo volumen). UQ `ShortCode`. CK `Status`, `KekStatus`. RF: PLT-001..006; RN-240 (exigibilidad se calcula por razón social).

#### ENT-Plan · `plat.Plan`
Oferta comercial (RF-PLT-002). `Id` uid PK · `Code` vc(32) UQ · `Name` nvc(100) · `PricePerEmployeeMxn` dec(12,2) · `MinimumMonthlyMxn` dec(12,2) · `FeaturesJson` json (funciones habilitadas, p. ej. `selfie`, `multiEmployer`, `payrollLayouts`, `nom151`) · `LimitsJson` json · `Status` vc(16) (`Active`, `Retired`) · `RowVersion`. Retención R-TEN.

#### ENT-Subscription · `plat.Subscription`
Contratación del tenant (RF-PLT-002/004). `Id` uid PK · `TenantId` uid · `PlanId` uid FK · `Status` vc(16) (`Trial`, `Active`, `PastDue`, `Grace`, `Suspended`, `Cancelled`) · `BillingCycle` vc(16) (`Monthly`, `Annual`) · `StartedAtUtc` dt · `CurrentPeriodEndUtc` dt · `GraceEndsAtUtc` dt? · `CancelledAtUtc` dt? · `ExternalBillingRef` vc(64)? · `RowVersion`. IX `(TenantId, Status)`. Un solo registro `Active|Trial|Grace` por tenant (UQ filtrado).

#### ENT-UsageDaily · `plat.UsageDaily`
Medición para facturación (RF-PLT-003, `BillableEmployee` S-11). PK `(TenantId, UsageDate)` · `BillableEmployees` int · `ActiveEmployees` int · `Kiosks` int · `WorkSites` int · `StorageBytes` bigint · `ExportsCount` int · `ComputedAtUtc` dt. Solo conteos (los calcula `BillingMeteringJob` dentro del alcance de cada tenant y los escribe aquí). R-TEN.

#### ENT-FeatureFlag · `plat.FeatureFlag`
Flags por plan, tenant y anillo (05 §18.5). `Id` uid PK · `Key` vc(64) · `ScopeType` vc(16) (`Global`, `Ring`, `Plan`, `Tenant`) · `ScopeId` vc(64)? · `Enabled` bit · `ValueJson` json? · `UpdatedAtUtc` · `RowVersion`. UQ `(Key, ScopeType, ScopeId)`.

#### ENT-RegulatoryParameterSet · `plat.RegulatoryParameterSet`
Versión publicable del catálogo normativo (RF-PLT-008, RN-222, RN-243). `Id` uid PK · `Code` vc(64) UQ (p. ej. `LFT-2026-05`, `STPS-2027-01`) · `Description` nvc(400) · `SourceRef` nvc(400) (DOF, artículo) · `Status` vc(16) (`Draft`, `PendingSecondApproval`, `Published`, `Withdrawn`) · `FirstApprovedByUserId` uid? · `SecondApprovedByUserId` uid? (CK distinto del primero) · `PublishedAtUtc` dt? · `RowVersion`. Un parámetro solo surte efecto si su set está `Published` (RNF-027: aplicación ≤ 1 h; las instancias refrescan caché cada 5 min).

#### ENT-RegulatoryParameter · `plat.RegulatoryParameter`
Fila del catálogo de 01 §5 (formato de 01 §5: `key`, `value`, vigencia, fundamento, nivel). `Id` uid PK · `ParameterSetId` uid FK · `Key` vc(96) (p. ej. `weekly_max_ordinary_hours`) · `ValueJson` json · `ValidFrom` date · `ValidTo` date? · `Level` vc(1) CK IN (`F`,`M`,`S`,`I`) · `ImprovementDirection` vc(8)? (`Lower`, `Higher`, `None`; para validar mejoras nivel M, RN-221) · `LegalBasis` nvc(200) · `SourceRef` nvc(400). IX `(Key, ValidFrom)` INCLUDE `(ValidTo, ValueJson, Level)` para resolver la versión vigente en una fecha. Semillas 2026–2030 en §9.

#### ENT-StatutoryHoliday · `plat.StatutoryHoliday`
Días de descanso obligatorio del art. 74 por fecha (RN-048, 01 §5.4). `Id` uid PK · `HolidayDate` date · `Key` vc(48) (`holiday.new_year`…) · `Scope` vc(16) (`National`, `State`) · `StateCode` char(2)? (INEGI, para jornadas electorales locales) · `IsElection` bit · `LegalBasis` nvc(200) · `ParameterSetId` uid FK. UQ `(HolidayDate, Key, StateCode)`.

#### ENT-AuthorityExportTemplate · `plat.AuthorityExportTemplate`
Plantilla versionada de exportación para la autoridad (RF-AUT-006, RN-242). `Id` uid PK · `Code` vc(64) · `Version` int · `DefinitionJson` json (archivos, columnas, orden, nombres, formato) · `ValidFrom` date · `ValidTo` date? · `Status` vc(16) (`Draft`, `Published`, `Retired`) · `ParameterSetId` uid FK. UQ `(Code, Version)`.

#### ENT-Role · `plat.Role` y `plat.RolePermission`
Catálogo de roles base y permisos (02 §5.2, 05 §8.5). **La fuente de verdad es `PermissionMatrix` en código**; `Jornada.DbMigrator` sincroniza estas tablas para consultas SQL de auditoría y para preparar roles personalizados (Fase 2). `plat.Role`: `Code` vc(32) PK (`Employee`, `Manager`, `Delegate`, `HrGeneralist`, `TenantAdmin`, `Payroll`, `Auditor`, `DeviceAdmin`, `ExecutiveViewer`, `KioskDevice`, `PlatformAdmin`, `PlatformSupport`) · `Name` nvc(100) · `RequiresMfa` bit (1 para todos salvo `Employee` y `KioskDevice`) · `IsDerived` bit (`Manager`, `Delegate`) · `AggregatesOnly` bit (1 solo en `ExecutiveViewer`: solo métricas agregadas con mínimo de `P.Reports.min_cell_size` personas por celda, 10 si involucra salud, D40, 04 §8.3). `plat.RolePermission`: PK `(RoleCode, Permission)` · `Permission` vc(96) · `DefaultScope` vc(16).

#### ENT-SupportAccessGrant · `plat.SupportAccessGrant`
Acceso asistido aprobado por el `TenantAdmin` (RF-PLT-007, PRV-031). `Id` uid PK · `TenantId` uid · `RequestedByUserId` uid · `ApprovedByUserId` uid? · `Scope` vc(16) (`ReadOnly`, `ReadWrite`) · `Reason` nvc(400) · `Status` vc(16) (`Requested`, `Approved`, `Rejected`, `Expired`, `Revoked`) · `ValidFromUtc` dt? · `ValidToUtc` dt? (CK ≤ 72 h) · `RowVersion`. IX `(TenantId, Status)`. Todas las acciones del soporte llevan `SupportGrantId` en `compl.AuditEntry`.

#### ENT-PublicVerificationRecord · `plat.PublicVerificationRecord`
Respaldo de la página pública `/verify` (RF-AUT-004), que no tiene contexto de tenant. **Sin datos personales.** `Code` vc(16) PK (código de verificación impreso) · `TenantId` uid · `ExportJobId` uid · `Kind` vc(24) (`AuthorityExport`, `EmployeeCertificate`, `VacationStatement`, `PayrollExport`) · `ManifestSha256` b32 · `EmployerLegalName` nvc(254) (razón social; si el patrón es persona física se muestra solo "Patrón registrado") · `RecordCount` int · `GeneratedAtUtc` dt · `ExpiresAtUtc` dt? · `RevokedAtUtc` dt?. Retención: la del registro de origen.

#### ENT-Municipality · `plat.Municipality`
Marco Geoestadístico INEGI para geocodificación inversa local y zona IANA (05 §7.2). `Code` char(5) PK (cve entidad + municipio) · `StateCode` char(2) · `Name` nvc(150) · `StateAbbrev` vc(8) · `TimeZone` vc(64) · `Boundary` geography (índice espacial). Semilla por carga de INEGI.

### 3.2 Identidad (`identity`, sin RLS)

#### ENT-User · `identity.User` (+ tablas de ASP.NET Core Identity)
Persona que inicia sesión, **global** (puede pertenecer a varios tenants; 05 §8.1). `JornadaUser : IdentityUser<Guid>` mapeado a `identity.User`; tablas estándar renombradas: `identity.UserClaim`, `identity.UserLogin`, `identity.UserToken`, `identity.UserPasskey` (.NET 10), sin `Role`/`UserRole` de Identity (los roles van en `org.RoleAssignment`). Columnas propias: `DisplayName` nvc(200) **DP** · `Email` nvc(254)? **DP** · `PhoneNumber` vc(16)? **DP** · `TotpSecret` (en `UserToken`, cifrado con Data Protection) **DS** · `LastLoginAtUtc` dt? · `Status` vc(16) (`Active`, `Locked`, `Disabled`, `Deleted`). Retención R-CTA (08 D02/D21); al suprimir se borran correo y teléfono y `Status = Deleted`.

#### ENT-TenantMembership · `identity.TenantMembership`
Une `User` con un tenant y, opcionalmente, con su `Employee` (05 §8.1). PK `(UserId, TenantId)` · `EmployeeId` uid? · `Status` vc(16) (`Invited`, `Active`, `Suspended`, `Revoked`) · `ActivatedAtUtc` dt? · `RevokedAtUtc` dt?. IX `(TenantId, EmployeeId)` UQ filtrado `EmployeeId IS NOT NULL`. El token lleva un solo `tenant_id` (05 §8.1). Sin RLS por estar en `identity`; solo IDs.

#### ENT-ActivationCode · `identity.ActivationCode`
Código de activación de un solo uso (05 §8.4, RF-ADM-008). `Id` uid PK · `TenantId` uid · `EmployeeId` uid · `CodeHash` b32 (HMAC del código con pimienta de plataforma) UQ · `Channel` vc(16) (`Email`, `Sms`, `Printed`) · `ExpiresAtUtc` dt (7 días) · `RedeemedAtUtc` dt? · `RevokedAtUtc` dt? · `Attempts` smallint. Lo inserta `jornada_api` (permiso específico `INSERT` + `UPDATE (RevokedAtUtc)`), lo canjea `jornada_identity`. Retención R-OPS 30 días tras vencer.

#### ENT-OpenIddictStore · `identity.OpenIddict*`
Almacenes EF Core de OpenIddict 7 (`OpenIddictApplications`, `OpenIddictAuthorizations`, `OpenIddictScopes`, `OpenIddictTokens`) con prefijo de esquema `identity`. Clientes: `jornada-bff` (confidencial), `jornada-mobile` (público, PKCE), `kiosk:{kioskId}` (uno por kiosco, `private_key_jwt` con la JWKS registrada al emparejar), `api:{tenantId}:{name}` (Fase 2). Los tokens de referencia/refresh se purgan con el *pruning* de OpenIddict (diario).

### 3.3 Organización (`org`)

#### ENT-Employer · `org.Employer`
Razón social / patrón (RF-ADM-002, O-1). Mutable, se desactiva y nunca se borra con historial. R-TEN.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No | No | PK |
| `TenantId` | uid | No | No | No | RLS |
| `LegalName` | nvc(254) | No | Si es persona física | No | Razón social o nombre del patrón |
| `Rfc` | vc(13) | No | Si es persona física | No | 12 (moral) o 13 (física) caracteres; CK de formato; UQ en el tenant |
| `PersonType` | vc(8) | No | No | No | `Moral`, `Physical` |
| `TaxRegime` | vc(8) | Sí | No | No | Clave SAT (opcional) |
| `FiscalAddressJson` | json | No | Si es persona física | No | Domicilio fiscal estructurado |
| `LegalRepresentativeName` | nvc(200) | Sí | **Sí** | No | Para documentos (convenio, constancias) |
| `LogoBlobPath` | vc(200) | Sí | No | No | Logo para PDF |
| `CompanySizeBand` | vc(16) | Sí | No | No | Banda de tamaño (RN-240) |
| `ScianCode` | vc(8) | Sí | No | No | Sector SCIAN (RN-240) |
| `Jurisdiction` | vc(8) | No | No | No | `Federal`, `Local` (competencia laboral, RN-240) |
| `RegistrationMandatoryFrom` | date | Sí | No | No | Cache de RN-240 recalculada al publicar parámetros STPS |
| `Status` | vc(16) | No | No | No | `Active`, `Inactive` |
| `[C]` | — | — | — | — | Columnas comunes |

PK `Id`. UQ `(TenantId, Rfc)`. CK `Rfc LIKE` patrón 12/13; `PersonType`; `Status`. RF: ADM-002, AUT-002; RN-240.

#### ENT-EmployerRegistration · `org.EmployerRegistration`
Registro patronal IMSS (1..n por `Employer`). `Id` uid PK · `[C]` · `EmployerId` uid FK · `RegistrationNumber` vc(11) · `WorkSiteId` uid? FK · `Status`. UQ `(TenantId, RegistrationNumber)`.

#### ENT-WorkSite · `org.WorkSite`
Centro de trabajo físico (RF-ADM-003, O-2, O-3). Mutable con `Status`. R-TEN.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No | No | PK |
| `TenantId` | uid | No | No | No | RLS |
| `Code` | vc(32) | No | No | No | Clave del centro, única en el tenant |
| `Name` | nvc(200) | No | No | No | Nombre |
| `Kind` | vc(16) | No | No | No | `Office`, `Plant`, `Store`, `Warehouse`, `Site` (obra), `Other` |
| `AddressJson` | json | No | No | No | Domicilio de la empresa (no personal) |
| `MunicipalityCode` | char(5) | Sí | No | No | INEGI (referencia a `plat.Municipality`) |
| `Latitude`, `Longitude` | dec(9,6) | Sí | No | No | Ubicación del centro |
| `TimeZone` | vc(64) | No | No | No | IANA; zona de referencia por defecto (Z3) |
| `ResponsibleEmployeeId` | uid | Sí | No | No | Responsable |
| `HolidayCalendarId` | uid | Sí | No | No | Calendario local (`sched`, referencia lógica) |
| `Status` | vc(16) | No | No | No | `Active`, `Inactive` |
| `[C]` | — | — | — | — | — |

PK `Id`. UQ `(TenantId, Code)`. CK `Status`, `Kind`. RF: ADM-003, MAR-015, AUT-001.

#### ENT-WorkSiteEmployer · `org.WorkSiteEmployer`
Relación n:m centro–razón social (O-3). PK `(TenantId, WorkSiteId, EmployerId)` · `ValidFrom` date · `ValidTo` date?.

#### ENT-Geofence · `org.Geofence` y ENT-GeofenceVersion · `org.GeofenceVersion`
Geocercas del centro con versiones; las anteriores se conservan para los marcajes históricos (RF-ADM-004 CA2, RN-142). `Geofence`: `Id` uid PK · `[C]` · `WorkSiteId` uid FK · `Name` nvc(100) · `Status`. `GeofenceVersion` (inmutable una vez creada): `Id` uid PK · `TenantId` · `GeofenceId` uid FK · `Shape` vc(8) (`Circle`, `Polygon`) · `CenterLatitude`, `CenterLongitude` dec(9,6)? · `RadiusM` int? (CK ≥ 30; se recomienda ≥ 50, 08 §4.3) · `Area` geography (índice espacial para consultas administrativas) · `GeoJson` nvc(max) (lo que descarga la app) · `ValidFromUtc` dt · `ValidToUtc` dt? · `CreatedByUserId` · `CreatedAtUtc`. IX `(TenantId, GeofenceId, ValidFromUtc)`. Cambios de geocerca exigen reautenticación (05 §8.3) y van a `AuditEntry` con antes/después.

#### ENT-AllowedIpRange · `org.AllowedIpRange`
CIDR permitidos para marcaje web (RF-VER-009, 05 §7.6). `Id` uid PK · `[C]` · `ScopeType` vc(16) (`Tenant`, `WorkSite`) · `ScopeId` uid? · `Cidr` vc(43) · `Family` tinyint (4/6) · `RangeStart`, `RangeEnd` vb(16) (para búsqueda por rango) · `Label` nvc(100) · `ValidFrom` date · `ValidTo` date? · `Status`. IX `(TenantId, ScopeType, ScopeId, Status)`.

#### ENT-Kiosk · `org.Kiosk`
Dispositivo compartido del centro (RF-ADM-016, ADR-006). Mutable.
`Id` uid PK · `[C]` · `WorkSiteId` uid FK · `Name` nvc(100) · `Mode` vc(16) (`RotatingQr`, `PunchStation`, `Both`) · `ShortCode` vc(6) (único en el tenant; `kioskShort` del QR) · `IdentificationMethods` vc(64) (`Pin`, `Card`, `EmployeeQr`) · `PublicKeyJwk` nvc(1000) · `PublicKeyThumbprint` b32 · `KeyStorage` vc(16) (`StrongBox`, `TEE`, `SecureEnclave`, `Software`) · `QrSecretCipher` vb(256) **ENC** (`K_kiosk`, cifrado con la DEK) · `QrSecretVersion` int · `QrSecretRotatedAtUtc` dt · `QrStepSeconds` smallint (CK 15–120, default 30) · `OidcClientId` vc(100) (`kiosk:{Id}`) · `Status` vc(16) (`Pending`, `Active`, `Revoked`) · `PairedAtUtc` dt? · `RevokedAtUtc` dt? · `RevokedReason` nvc(200)?. UQ `(TenantId, ShortCode)`. Los marcajes capturados antes de `RevokedAtUtc` se aceptan con `KioskRevokedAfterCapture` (RN-151).

#### ENT-KioskStatus · `org.KioskStatus`
Latido del kiosco separado de la configuración para no chocar con `RowVersion` (05 §7.4). PK `(TenantId, KioskId)` · `LastHeartbeatAtUtc` dt · `QueueLength` int · `BatteryPct` tinyint? · `AppVersion` vc(32) · `DedicatedMode` bit · `LastSyncAtUtc` dt?. Actualizado cada 60 s (UPDATE en sitio).

#### ENT-KioskPairingCode · `org.KioskPairingCode`
Código de emparejamiento de un solo uso, 10 min (RF-ADM-016). `Id` uid PK · `TenantId` · `KioskId` uid FK · `CodeHash` b32 · `ExpiresAtUtc` dt · `UsedAtUtc` dt? · `CreatedByUserId`. El canje (`POST /kiosks/pair`) es anónimo y no tiene contexto de tenant: el código mostrado incluye el `ShortCode` del tenant (`T4KQ-8H2M-PX`), con el que la API resuelve `TenantId` en `plat.Tenant` y fija `SESSION_CONTEXT` antes de buscar `CodeHash` (07 API-Kiosks). R-OPS 7 días.

#### ENT-KioskCredential · `org.KioskCredential`
PIN o credencial QR para identificarse en el kiosco (RF-VER-005, 05 §7.4). `Id` uid PK · `[C]` · `EmployeeId` uid FK · `Kind` vc(8) (`Pin`, `Card`) · `PinVerifier` vb(64)? (PBKDF2-SHA256 + sal + pimienta del centro) **DP** · `PinSalt` vb(16)? · `CardSerial` vc(32)? · `IssuedAtUtc` dt · `RevokedAtUtc` dt? · `FailedAttempts` smallint · `LockedUntilUtc` dt?. IX `(TenantId, EmployeeId)`. Se purga a la baja (R-CTA).

#### ENT-Department · `org.Department` (+ `org.DepartmentClosure`)
Árbol de áreas (RF-ADM-005). `Id` uid PK · `[C]` · `ParentId` uid? FK self · `Code` vc(32) · `Name` nvc(200) · `Status`. UQ `(TenantId, Code)`. `DepartmentClosure`: PK `(TenantId, AncestorId, DescendantId)` · `Depth` smallint; la mantiene `Organization` al mover nodos (05 §4.6). CK profundidad ≤ 10.

#### ENT-Team · `org.Team` (+ `org.TeamMembership`)
Equipo operativo transversal con responsable (RF-ADM-005). **Un trabajador puede pertenecer a varios equipos a la vez** (D38); el equipo da alcance de reporte y de consulta, **no** autoridad de aprobación (esa sale del jefe directo, `ENT-ManagerAssignment`). `Team`: `Id` uid PK · `[C]` · `Name` nvc(200) · `LeaderEmployeeId` uid? · `Status`. `TeamMembership`: PK `(TenantId, TeamId, EmployeeId, ValidFrom)` · `ValidTo` date? · CK `ValidTo IS NULL OR ValidTo > ValidFrom`; sin solapamiento del mismo par (equipo, trabajador) (validación en dominio, §1.4). IX `(TenantId, EmployeeId, ValidFrom)` INCLUDE `(TeamId, ValidTo)`. Se proyecta a `rep.EmployeeTeamBridge` (04 §2.5).

#### ENT-PolicyGroup · `org.PolicyGroup` (+ `org.PolicyGroupMembership`)
Grupo de políticas con prioridad (RF-ADM-012, RN-220). `PolicyGroup`: `Id` uid PK · `[C]` · `Name` nvc(200) · `Priority` int · `MembershipMode` vc(8) (`Manual`, `Rule`) · `RuleJson` json? (puesto, centro, departamento) · `Status`. `PolicyGroupMembership`: PK `(TenantId, PolicyGroupId, EmployeeId, ValidFrom)` · `ValidTo` date? · `Source` vc(8) (`Manual`, `Rule`). IX `(TenantId, EmployeeId, ValidFrom)`.

#### ENT-Employee · `org.Employee`
Persona trabajadora: **datos de identificación**, separados del registro probatorio (05 §5.8). Es lo que se disocia al vencer la retención. Mutable.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No (seudónimo) | No | PK; el único vínculo con la cadena (`employee` en `jornada-ledger/v1`) |
| `TenantId` | uid | No | No | No | RLS |
| `GivenNames` | nvc(100) | No | **Sí** | Sí | Nombre(s) |
| `FamilyName` | nvc(100) | No | **Sí** | Sí | Primer apellido |
| `SecondFamilyName` | nvc(100) | Sí | **Sí** | Sí | Segundo apellido |
| `DisplayName` | nvc(100) | No | **Sí** | Sí | Nombre corto (kiosco, listas) |
| `Email` | nvc(254) | Sí | **Sí** | Sí | Contacto (invitación) |
| `Phone` | vc(16) | Sí | **Sí** | Sí | E.164 |
| `CurpCipher` / `CurpBlindIndex` | vb(128) / b32 | Sí | **Sí** (DS por SEC-034) | Sí | **ENC**; índice ciego HMAC para búsqueda exacta |
| `RfcCipher` / `RfcBlindIndex` | vb(128) / b32 | Sí | **Sí** | Sí | **ENC** |
| `NssCipher` / `NssBlindIndex` | vb(128) / b32 | Sí | **Sí** | Sí | **ENC** |
| `KeyVersion` | int | Sí | No | No | Versión de la DEK usada |
| `ProfilePhotoBlobPath` | vc(200) | Sí | **Sí** | Sí | Foto opcional (kiosco), cifrada |
| `Age16Date` / `MajorityDate` | date | Sí | **Sí** | Sí | Solo para menores (RN-051, **D36**): fechas en que cumple 16 y 18; **no se guarda la fecha de nacimiento** |
| `OvertimeRestricted` | bit | No | **DS** (embarazo/lactancia) | Sí | RN-086, art. 166; sin causa explícita |
| `UsesKioskOnly` | bit | No | No | No | Sin correo ni teléfono (RF-ADM-006 CA1) |
| `DataLifecycleState` | vc(16) | No | No | No | `Active`, `Blocked`, `Dissociated` (PRV-023/024) |
| `BlockedAtUtc`, `DissociatedAtUtc` | dt | Sí | No | No | Hitos de retención |
| `[C]` | — | — | — | — | — |

PK `Id`. IX `(TenantId, FamilyName, GivenNames)` (búsqueda en RH), UQ filtrado `(TenantId, CurpBlindIndex) WHERE CurpBlindIndex IS NOT NULL`. CK `DataLifecycleState`. **Disociación:** columnas DP → `NULL`/`'—'`, `DisplayName = 'Persona disociada ' + 6 caracteres del Id`, borrado de blobs; `Id` permanece (la cadena sigue verificable). RF: ADM-006, ADM-015, ADM-018; PRV-023..026.

#### ENT-Employment · `org.Employment`
Relación laboral trabajador–patrón con fechas (glosario `Employment`, O-1, RF-ADM-015). `Id` uid PK · `[C]` · `EmployeeId` uid FK · `EmployerId` uid FK · `EmployeeNumber` vc(32) · `HireDate` date (ingreso) · `SeniorityDate` date (antigüedad para vacaciones, RN-100) · `TerminationDate` date? (último día laborado) · `TerminationReasonCode` vc(32)? · `IsTrustedPosition` bit (personal de confianza; no exime, S-06) · `PayPeriodFrequency` vc(16) (`Weekly`, `Biweekly14`, `Semimonthly`, `Monthly`). UQ filtrado `(TenantId, EmployerId, EmployeeNumber) WHERE TerminationDate IS NULL` (RF-ADM-006 CA2); IX `(TenantId, EmployeeId, HireDate)`. CK `TerminationDate >= HireDate`. Una sola relación vigente por trabajador (validación en dominio, O-1). Transferencia de razón social = cierre + nueva `Employment` con la misma `SeniorityDate` si RH lo indica.

#### ENT-EmployeeAssignment · `org.EmployeeAssignment`
Datos laborales con vigencia: centro de adscripción (O-2), departamento y puesto (RF-ADM-005/006). Cada cambio cierra la fila vigente y abre otra con todos los valores. `Id` uid PK · `[C]` · `EmployeeId` uid FK · `WorkSiteId` uid FK · `DepartmentId` uid? FK · `Position` nvc(120)? · `ValidFrom` date · `ValidTo` date?. IX `(TenantId, EmployeeId, ValidFrom)` INCLUDE `(ValidTo, WorkSiteId, DepartmentId)` (contexto del marcaje y dimensiones de reportes "vigentes a la fecha"); IX `(TenantId, WorkSiteId, ValidFrom)` (exportación por centro, RF-AUT-001 CA1). R-LAB.

#### ENT-ManagerAssignment · `org.ManagerAssignment` (+ `org.ManagerClosure`)
Jefe directo con vigencia (glosario `Manager`, O-5, RF-ADM-009, RN-205). **Un solo jefe directo vigente por trabajador a la vez, con historial** (D38). `ManagerAssignment`: `Id` uid PK · `[C]` · `EmployeeId` uid FK · `ManagerEmployeeId` uid FK · `ValidFrom` date · `ValidTo` date?. UQ filtrado `(TenantId, EmployeeId) WHERE ValidTo IS NULL` (a lo más una asignación abierta) + no solapamiento de vigencias validado en dominio con `UPDLOCK` sobre el trabajador (§1.4); CK `EmployeeId <> ManagerEmployeeId`; ciclos rechazados en dominio con la tabla de cierre (`ManagerCycleDetected`). `ManagerClosure`: PK `(TenantId, AncestorEmployeeId, DescendantEmployeeId)` · `Depth` smallint (solo relaciones **vigentes**; la historia se consulta en `ManagerAssignment`). IX `(TenantId, DescendantEmployeeId)`. Atiende "mi equipo hoy" y `ScopeAuthorizationHandler` (05 §4.6).

#### ENT-RegistrationExemption · `org.RegistrationExemption`
Exención fundada del registro (RN-241; es el indicador "trabajador exceptuado" de D19). `Id` uid PK · `[C]` · `ScopeType` vc(16) (`Employee`, `PolicyGroup`, `WorkSite`, `Employer`, `Position`) · `ScopeId` uid? · `ScopeValue` nvc(120)? (puesto) · `Kind` vc(8) (`Total`, `Partial`) · `PartialRulesJson` json? · `LegalBasis` nvc(400) (obligatorio: instrumento, artículo, fecha) · `ValidFrom` date · `ValidTo` date?. IX `(TenantId, ScopeType, ScopeId)`.

#### ENT-RoleAssignment · `org.RoleAssignment`
Rol con alcance y vigencia (05 §4.6, RF-ADM-011). `Id` uid PK · `[C]` · `UserId` uid · `Role` vc(32) (CK con el catálogo de `plat.Role`, incluido `ExecutiveViewer` (D40), sin `Manager`/`Delegate` que son derivados) · `ScopeType` vc(16) (`Tenant`, `Employer`, `WorkSite`, `Department`, `Team`, `Self`) · `ScopeId` uid? · `ValidFrom` date · `ValidTo` date? (obligatorio para `Auditor`) · `GrantedByUserId` uid. IX `(TenantId, UserId)` INCLUDE `(Role, ScopeType, ScopeId, ValidFrom, ValidTo)` (carga por request con `HybridCache` 60 s).

#### ENT-SensitiveDataGrant · `org.SensitiveDataGrant`
Permiso explícito para ver datos sensibles (08 §4.7, PRV-032): `Id` uid PK · `[C]` · `UserId` uid · `Category` vc(16) (`Selfie`, `Location`, `HealthDocument`) · `ValidTo` date? · `GrantedByUserId`. UQ `(TenantId, UserId, Category)`.

#### ENT-PolicyValue · `org.PolicyValue`
Valor de una clave de política de empresa en un nivel de la jerarquía, con vigencia (RN-220, RN-222, 03 §12.3). `Id` uid PK · `[C]` · `Policy` vc(16) (`Attendance`, `Verification`, `Overtime`, `Vacation`, `Correction`, `Approval`, `Travel`, `PayPeriod`, `Retention`, `Reports`) · `Key` vc(96) (p. ej. `grace_in_minutes`) · `ScopeType` vc(16) (`Tenant`, `Employer`, `WorkSite`, `Team`, `PolicyGroup`, `Employee`) · `ScopeId` uid? · `ValueJson` json · `ValidFrom` date · `ValidTo` date? · `ChangeReason` nvc(400) · `LegalWarningAcceptedByUserId` uid? (claves que exigen advertencia, p. ej. `early_arrival_counts = false`, RN-071). UQ `(TenantId, Policy, Key, ScopeType, ScopeId, ValidFrom)`; IX `(TenantId, Policy, Key)` INCLUDE (resolución por clave). Valores nivel M se validan contra `plat.RegulatoryParameter` al guardar (RN-221).

#### ENT-VerificationRule · `org.VerificationRule`
Regla de verificación (RF-VER-010, RN-141). Se asigna con la clave `Verification.rule_id` de `PolicyValue` (por modalidad y tipo de marcaje). `Id` uid PK · `[C]` · `Name` nvc(100) · `Version` int · `ExpressionJson` json (`{"byWorkMode":{"OnSite":{"ClockIn":{"allOf":[{"anyOf":["RotatingQr","Geofence"]},{"anyOf":["SelfieEvidence"]}]}}}, "allowedChannels":[…]}`) · `FailureAction` vc(8) (`Flag`; `Block` solo con alternativa, RN-144) · `Status`. UQ `(TenantId, Name, Version)`.

#### ENT-Invitation · `org.Invitation`
Seguimiento de invitación y activación para RH (RF-ADM-008). `Id` uid PK · `[C]` · `EmployeeId` uid FK · `Channel` vc(16) · `ActivationCodeId` uid (referencia a `identity.ActivationCode`) · `Status` vc(16) (`Sent`, `Activated`, `Expired`, `Revoked`) · `SentAtUtc` dt · `ExpiresAtUtc` dt · `ActivatedAtUtc` dt? · `ReminderCount` smallint. IX `(TenantId, Status, ExpiresAtUtc)`.

#### ENT-ImportJob · `org.ImportJob` (+ `org.ImportJobRow`)
Importación masiva CSV asíncrona e idempotente (RF-ADM-007). `ImportJob`: `Id` uid PK · `[C]` · `Kind` vc(24) (`Employees`, `VacationBalances`, `ScheduleAssignments`) · `FileSha256` b32 · `BlobPath` vc(200) · `Status` vc(16) (`Uploaded`, `Validating`, `Validated`, `Committing`, `Committed`, `Failed`, `Expired`) · `TotalRows`, `ValidRows`, `ErrorRows` int · `CommitMode` vc(16) (`ValidOnly`, `AllOrNothing`). UQ `(TenantId, Kind, FileSha256)` (importar dos veces el mismo archivo no duplica, CA2). `ImportJobRow`: PK `(TenantId, ImportJobId, RowNumber)` · `Status` vc(8) · `ErrorsJson` json? · `NormalizedJson` json? **DP** **SUP**. R-OPS: filas y archivo se borran a los 30 días.

### 3.4 Cumplimiento (`compl`)

#### ENT-TimeRecordingAgreement · `compl.TimeRecordingAgreement` y ENT-TimeRecordingAgreementVersion · `compl.TimeRecordingAgreementVersion`
Convenio de registro por razón social (RF-ADM-013, RN-168, RN-189). `Agreement`: `Id` uid PK · `[C]` · `EmployerId` uid · `Title` nvc(200) · `CurrentVersionId` uid?. `Version` (inmutable al publicar): `Id` uid PK · `TenantId` · `AgreementId` uid FK · `VersionNumber` int · `Status` vc(16) (`Draft`, `Published`, `Superseded`, `Retired`) · `ContentMarkdown` nvc(max) · `RenderedPdfBlobPath` vc(200)? · `ContentSha256` b32 (hash del documento exacto, evidencia RN-161) · `SectionsChecklistJson` json (NRM-015 completo para publicar) · `PublishedAtUtc` dt? · `PublishedByUserId`. UQ `(TenantId, AgreementId, VersionNumber)`. R-LAB.

#### ENT-AgreementAcceptance · `compl.AgreementAcceptance` — AO, COM
Acto de aceptación o declinación (RN-189, D15). `[E]` · `Id` uid PK · `EmployeeId` uid · `AgreementVersionId` uid FK · `Action` vc(16) (`Accepted`, `Declined`) · `Channel` vc(16) (`App`, `Web`, `Paper`, `Cct`, `InternalRegulation`) · `ContentSha256` b32 · `DeviceId` uid? · `IpCommitment` b32? · `ReauthAtUtc` dt? · `EvidenceAttachmentId` uid? (papel escaneado) · `ExternalReference` nvc(200)? (cláusula CCT/RIT) · `LedgerSeq` bigint. IX `(TenantId, EmployeeId, RecordedAtUtc)`. Entra a la cadena como `AgreementAccepted` (el declinar también, con `body.action`). R-LAB.

#### ENT-EmployeeAgreementStatus · `compl.EmployeeAgreementStatus`
Proyección del estado por trabajador y razón social (RN-168). PK `(TenantId, EmployeeId, EmployerId)` · `Status` vc(24) (`WithoutAgreement`, `Accepted`, `PendingReacceptance`, `Declined`) · `AcceptedVersionId` uid? · `PendingVersionId` uid? · `UpdatedAtUtc` dt. Reconstruible desde `AgreementAcceptance`.

#### ENT-PrivacyNotice · `compl.PrivacyNotice` (+ `compl.PrivacyNoticeVersion`)
Aviso de privacidad por razón social, versionado (RF-ADM-014, PRV-004/005). Misma forma que el convenio: `Version` con `ContentSha256`, `Kind` vc(16) (`Full`, `Simplified`), `PublishedAtUtc`.

#### ENT-ConsentEvent · `compl.ConsentEvent` — AO, COM
Consentimiento o revocación (PRV-006/008; biometría en Fase 2). `[E]` · `Id` uid PK · `EmployeeId` uid · `Purpose` vc(32) (`PrivacyNoticeShown`, `Location`, `Biometric`, `Communications`) · `Action` vc(16) (`Shown`, `Granted`, `Revoked`) · `PrivacyNoticeVersionId` uid? · `ContentSha256` b32 · `DeviceId` uid? · `LedgerSeq` bigint. Entra a la cadena como `ConsentRecorded`.

#### ENT-DpaAcceptance · `compl.DpaAcceptance` — AO
Aceptación del contrato de encargo por el tenant (PRV-001; guardia `DpaNotAccepted`). `[E]` · `Id` uid PK · `DpaVersion` vc(16) · `ContentSha256` b32 · `AcceptedByUserId` uid · `SignatoryName` nvc(200) **DP** · `SignatoryRole` nvc(100). R-TEN.

#### ENT-RetentionPolicy · `compl.RetentionPolicy`
Plazos por categoría de dato (RF-ADM-018, D17, D27, 08 §4.4). `Id` uid PK · `[C]` · `DataCategory` vc(32) (`TimeRecord`, `Requests`, `Location`, `Selfie`, `Network`, `RiskSignals`, `HealthDocuments`, `Audit`, `Account`, `Notifications`) · `ActiveAfterTerminationDays` int? · `BlockedUntilYearsAfterTermination` dec(4,1)? · `FixedDays` int? (categorías por antigüedad del dato) · `FinalAction` vc(16) (`Dissociate`, `Delete`; **sin truncado**: CK `DataCategory <> 'Location' OR FinalAction = 'Delete'`, porque D34 exige eliminar las coordenadas precisas y conservar solo el resultado de la verificación, el centro y la distancia redondeada a 100 m en `time.Punch`) · `ValidFrom` date. CK de mínimos: `TimeRecord` ≥ mínimo art. 804 (`retention_min_labor`, nivel F); `Selfie` 30–180 (D27); `Location` 30–180 (D34). UQ `(TenantId, DataCategory, ValidFrom)`.

#### ENT-LegalHold · `compl.LegalHold`
Retención por litigio (D28 en MVP, RF-AUT-008). Mutable solo en estado.

`Id` uid PK · `[C]` · `ScopeType` vc(16) (`Employee`, `WorkSite`, `Employer`, `Tenant`) · `ScopeId` uid · `PeriodFrom` date? · `PeriodTo` date? · `CaseReference` nvc(120) (expediente) · `Reason` nvc(400) · `Status` vc(16) (`Active`, `Released`) · `PlacedByUserId` uid · `PlacedAtUtc` dt · `ReleasedByUserId` uid? · `ReleasedAtUtc` dt? · `ReleaseReason` nvc(400)?. IX `(TenantId, Status, ScopeType, ScopeId)`. Efecto: todo `IRetentionHandler` consulta `IsHeld(employeeId, fecha, categoría)` y omite (registra `HeldSkipped` en `PurgeLogEntry`). Solo `TenantAdmin` o RH con permiso `LegalHold.Manage`; queda en `AuditEntry`.

#### ENT-ArcoRequest · `compl.ArcoRequest` (+ `compl.ArcoRequestEvent`, AO)
Solicitud de derechos ARCO (PRV-018..021; LFPDPPP arts. 22–31). `Id` uid PK · `[C]` · `Folio` vc(16) · `Kind` vc(16) (`Access`, `Rectification`, `Cancellation`, `Opposition`) · `SubjectEmployeeId` uid? · `RequesterIsSubject` bit · `Channel` vc(16) (`App`, `Web`, `Email`, `Paper`) · `ReceivedAtUtc` dt · `Status` vc(24) (`Received`, `IdentityVerified`, `InProgress`, `Extended`, `Answered`, `Effected`, `Rejected`, `Withdrawn`) · `ResponseDueDate` date (20 días) · `EffectDueDate` date? (15 días) · `ExtendedAtUtc` dt? (una vez, art. 31) · `OutcomeCode` vc(32)? · `LegalExceptionCode` vc(32)? (art. 25: obligación legal → bloqueo) · `RequestNoteText` nvc(1000)? **DP** **SUP** · `ResponseExportJobId` uid? (acceso: paquete con los datos del titular). `ArcoRequestEvent`: `[E]` · `ArcoRequestId` · `FromStatus` · `ToStatus` · `Comment` nvc(1000)? **SUP**. R-LAB del titular.

#### ENT-RetentionRun · `compl.RetentionRun` y ENT-PurgeLogEntry · `compl.PurgeLogEntry` — AO
Ejecución diaria de `RetentionJob` por tenant y su bitácora (PRV-023..026, RF-ADM-018 CA2). `RetentionRun`: `Id` uid PK · `TenantId` · `RunDate` date · `StartedAtUtc` · `CompletedAtUtc` dt? · `Status` vc(16) · `SummaryJson` json. UQ `(TenantId, RunDate)`. `PurgeLogEntry` (AO): `Id` bigint IDENTITY · `TenantId` · `RetentionRunId` uid · `DataCategory` vc(32) · `Store` vc(8) (`Sql`, `Blob`) · `Action` vc(16) (`Truncated`, `Deleted`, `Dissociated`, `Blocked`, `HeldSkipped`) · `SubjectRef` uid? (seudónimo: `EmployeeId` o `PunchId`) · `ItemCount` int · `RecordedAtUtc`. Sin datos personales. R-AUD.

#### ENT-AuditEntry · `compl.AuditEntry` — AO, cadena propia por tenant
Bitácora de auditoría (RF-ADM-017, SEC-045, RNF-023). `Id` bigint IDENTITY (agrupado con `OPTIMIZE_FOR_SEQUENTIAL_KEY`; 05 §13.2) · `TenantId` · `Seq` bigint (cadena por tenant) · `OccurredAtUtc` dt · `ActorUserId` uid? · `ActorKind` vc(16) · `ActorRole` vc(32)? · `SupportGrantId` uid? · `Action` vc(64) (`PolicyChanged`, `GeofenceChanged`, `RoleGranted`, `EmployeeUpdated`, `ExportRequested`, `ExportDownloaded`, `SensitiveDataAccessed`, `LegalHoldPlaced`, `PunchEditAttempted`…) · `EntityType` vc(64) · `EntityId` vc(64) · `ScopeJson` json? · `ChangesJson` json? (**sin valores personales en claro**: los campos DP se registran como `{"field":"Email","changed":true,"digest":"<HMAC tenant>"}`) · `Reason` nvc(400)? (texto de catálogo; motivos libres van a `ArcoRequest`/notas) · `IpCommitment` b32? · `PrevHash` b32 · `EntryHash` b32. UQ `(TenantId, Seq)`; IX `(TenantId, OccurredAtUtc)` (consulta 30 días ≤ 5 s, RNF-023); IX `(TenantId, EntityType, EntityId)`. R-AUD (5 años; luego borrado por `retention.usp_PurgeAuditOlderThan`, que conserva la cabeza anclada).

#### ENT-AuditEntryNetwork · `compl.AuditEntryNetwork`
IP y *user-agent* de la acción auditada, separados para poder borrarlos al año (08 D13). PK `(TenantId, AuditEntryId)` · `IpAddress` vb(16) **DP** **SUP** · `IpSalt` b32 **SUP** · `UserAgent` nvc(256) **SUP** · `RetainUntilUtc` dt. R-IP.

#### ENT-TenantDataKey · `compl.TenantDataKey`
DEK por (tenant, año) envuelta con la KEK (ADR-004). PK `(TenantId, KeyYear, KeyVersion)` · `WrappedDek` vb(512) · `KekKeyVersion` vc(64) · `Algorithm` vc(16) (`A256GCM`) · `CreatedAtUtc` · `RetiredAtUtc` dt?. Solo `jornada_api`/`jornada_worker` con `SELECT`; inserción por `IKeyRing`.

#### ENT-Attachment · `compl.Attachment`
Documento asociado (glosario `Attachment`; RF-AUS-008, convenio en papel, acuerdos de distribución). `Id` uid PK · `[C]` · `OwnerModule` vc(16) · `OwnerType` vc(32) · `OwnerId` uid · `Category` vc(24) (`MedicalCertificate`, `Justification`, `AgreementScan`, `DistributionAgreement`, `DisciplinaryRecord`, `CorrectionEvidence`, `Other`) · `Sensitivity` vc(16) (`Normal`, `Health`) **DS** si `Health` · `FileName` nvc(200) **DP** · `ContentType` vc(64) · `SizeBytes` int (CK ≤ 10 MB) · `Sha256` b32 · `BlobPath` vc(200) · `CekWrapped` vb(512) **ENC** · `KeyVersion` int · `Status` vc(16) (`PendingUpload`, `Scanning`, `Available`, `Rejected`, `Deleted`) · `RetainUntilUtc` dt?. IX `(TenantId, OwnerType, OwnerId)`. Acceso a `Health` solo con `SensitiveDataGrant` y bitácora (PRV-028/032). Retención: la del dueño (incapacidades: R-LAB con borrado del adjunto al pasar a bloqueo, 08 §4.4).

### 3.5 Planeación (`sched`)

#### ENT-WorkSchedule · `sched.WorkSchedule` y ENT-WorkScheduleVersion · `sched.WorkScheduleVersion`
Plantilla de horario (glosario `WorkSchedule`; RF-TUR-001/004/006/007, RN-040). `WorkSchedule`: `Id` uid PK · `[C]` · `Code` vc(32) · `Name` nvc(200) · `Kind` vc(16) (`Fixed`, `WeeklyVariable`, `Flexible`, `Unscheduled`) · `Status`. `WorkScheduleVersion` (inmutable; nueva versión por cambio, RN-040 usa la vigente en `d`): `Id` uid PK · `TenantId` · `WorkScheduleId` uid FK · `VersionNumber` int · `ValidFrom` date · `ValidTo` date? · `DefinitionJson` json — los **`Shift`** del glosario como objetos por día de semana o por posición de rotación: `{"days":{"Mon":{"segments":[{"start":"09:00","end":"14:00"},{"start":"16:00","end":"20:00"}],"breaks":[{"type":"Meal","window":["14:00","15:00"],"expectedMinutes":60,"punchRequired":false,"computable":false}],"continuous":false}}, "flex":{"bandStart":"07:00","bandEnd":"10:00","coreStart":null,"targetDailyMinutes":480}}` · `ScheduledWorkdayType` vc(8) (`Day`, `Night`, `Mixed`, calculado por RN-045 y guardado) · `WeeklyScheduledMinutes` int · `ValidationResultJson` json (RN-047) · `AcceptedWarningsByUserId` uid?. UQ `(TenantId, WorkScheduleId, VersionNumber)`.

#### ENT-ShiftRotation · `sched.ShiftRotation` (+ `sched.ShiftRotationCrew`)
Ciclo de turnos (glosario `ShiftRotation`, RN-042). `Id` uid PK · `[C]` · `Name` nvc(200) · `CycleLengthDays` smallint · `AnchorDate` date · `PositionsJson` json (posición → `WorkScheduleVersionId` + día o `Rest`) · `Status`. `ShiftRotationCrew`: PK `(TenantId, ShiftRotationId, CrewCode)` · `OffsetDays` smallint.

#### ENT-ScheduleAssignment · `sched.ScheduleAssignment`
Horario o rotación asignada con vigencia y prioridad de nivel (RF-TUR-010, RN-040). `Id` uid PK · `[C]` · `TargetType` vc(16) (`Employee`, `PolicyGroup`, `Team`, `WorkSite`, `Employer`, `Tenant`) · `TargetId` uid? · `WorkScheduleId` uid? · `ShiftRotationId` uid? · `CrewCode` vc(16)? · `WorkWeekDistributionId` uid? · `ValidFrom` date · `ValidTo` date?. CK exactamente uno de `WorkScheduleId`/`ShiftRotationId`. IX `(TenantId, TargetType, TargetId, ValidFrom)`.

#### ENT-ShiftOverride · `sched.ShiftOverride`
Sobrescritura de turno por fecha (cambio autorizado; RN-040 paso 1, RN-042). `Id` uid PK · `[C]` · `EmployeeId` uid · `WorkdayDate` date · `DefinitionJson` json (tramos y pausas del día o `Rest`) · `IsHolidayWorkDesignation` bit (art. 75, RN-041 `DesignatedToWork`) · `Reason` nvc(200)? · `ApprovedByUserId` uid?. UQ `(TenantId, EmployeeId, WorkdayDate)`.

#### ENT-WorkWeekDistribution · `sched.WorkWeekDistribution`
Acuerdo de distribución semanal documentado (RF-TUR-002; RN-080 `DailyLegalLimitExceededByAgreement`; ZG-06). `Id` uid PK · `[C]` · `EmployerId` uid · `Name` nvc(200) · `DailyMinutesJson` json (minutos por día de la semana) · `DocumentAttachmentId` uid? · `LegalRiskAcknowledgedByUserId` uid? · `ValidFrom` date · `ValidTo` date?.

#### ENT-HolidayCalendar · `sched.HolidayCalendar` (+ `sched.HolidayCalendarEntry`)
Festivos de empresa, CCT o locales que se suman a los del art. 74 (`plat.StatutoryHoliday`) (RN-048, RF-TUR-009). `HolidayCalendar`: `Id` uid PK · `[C]` · `Name` nvc(200) · `ScopeType` vc(16) (`Tenant`, `Employer`, `WorkSite`) · `ScopeId` uid? · `IncludeStateElectionsFor` char(2)? · `Status`. `HolidayCalendarEntry`: `Id` uid PK · `TenantId` · `HolidayCalendarId` FK · `HolidayDate` date · `Kind` vc(16) (`Company`, `Cct`, `ElectionLocal`) · `Name` nvc(100) · `LegalBasis` nvc(200)?. UQ `(TenantId, HolidayCalendarId, HolidayDate)`.

#### ENT-WorkModeAssignment · `sched.WorkModeAssignment`
Modalidad base con vigencia, sin huecos (02 §4.2, RF-MOD-001, RN-140). `Id` uid PK · `[C]` · `EmployeeId` uid · `WorkMode` vc(8) (`OnSite`, `Remote`, `Hybrid`, `Field`) · `HybridPatternId` uid? (CK obligatorio si `Hybrid`) · `TeleworkAgreementRef` nvc(200)? (art. 330-B) · `ValidFrom` date · `ValidTo` date?. IX `(TenantId, EmployeeId, ValidFrom)`.

#### ENT-HybridPattern · `sched.HybridPattern`
Calendario híbrido (RF-MOD-002). `Id` uid PK · `[C]` · `OwnerType` vc(16) (`Employee`, `Team`) · `OwnerId` uid · `WeekPatternJson` json (`{"Mon":"Remote","Tue":"OnSite",…}`, admite ciclos de 2 semanas) · `ValidFrom` date · `ValidTo` date?.

#### ENT-WorkModeException · `sched.WorkModeException`
Cambio de modalidad para una fecha (RF-MOD-003). `Id` uid PK · `[C]` · `EmployeeId` uid · `WorkdayDate` date · `WorkMode` vc(8) · `Status` vc(16) (`Pending`, `Approved`, `Rejected`, `Cancelled`, `Expired`) · `ApprovalSubjectRef` uid? (paso en `req.ApprovalStep`) · `ReasonNoteId` uid?. UQ filtrado `(TenantId, EmployeeId, WorkdayDate) WHERE Status IN ('Pending','Approved')`.

#### ENT-BusinessTrip · `sched.BusinessTrip` (+ `sched.BusinessTripLeg`)
Viaje o comisión (RF-MOD-004/005, RN-002, RN-130, RN-145). `BusinessTrip`: `Id` uid PK · `[C]` · `EmployeeId` uid · `StartDate` date · `EndDate` date · `UseLocalTime` bit (default 1, Z4) · `Purpose` nvc(200)? **DP** **SUP** · `Status` vc(16) (`Pending`, `Approved`, `Registered`, `Rejected`, `Cancelled`) · `IsRetroactive` bit. `BusinessTripLeg`: `Id` uid PK · `TenantId` · `BusinessTripId` FK · `Sequence` smallint · `DestinationMunicipalityCode` char(5)? · `DestinationLabel` nvc(120) · `TimeZone` vc(64) · `StartUtc` dt? · `EndUtc` dt? (tramos con hora; si nulos aplica la regla de fechas de RN-002). IX `(TenantId, EmployeeId, StartDate)`.

#### ENT-TeleworkLocation · `sched.TeleworkLocation`
Domicilio de teletrabajo declarado (RF-MOD-006; 08 D08). `Id` uid PK · `[C]` · `EmployeeId` uid · `AddressCipher` vb(1024) **DP** **DS** **ENC** · `GeofenceCipher` vb(256)? **ENC** (pin y radio, solo si la política exige geocerca en domicilio) · `KeyVersion` int · `TimeZone` vc(64) · `MunicipalityCode` char(5)? · `ValidFrom` date · `ValidTo` date? · `DeclaredAtUtc` dt (NOM-037: notificar cambios). R-LAB.

### 3.6 Registro (`time`)

#### ENT-EmployeeDevice · `time.EmployeeDevice`
Celular vinculado con su llave pública (RF-VER-013, SEC-022, 05 §6.1). Mutable solo en estado.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No | No | PK (`deviceId` del sobre) |
| `TenantId` | uid | No | No | No | RLS |
| `EmployeeId` | uid | No | No | No | Dueño |
| `UserId` | uid | No | No | No | Usuario que vinculó |
| `InstallationId` | uid | No | Sí (técnico) | Sí | ID de instalación de la app |
| `PublicKeyJwk` | nvc(1000) | No | No | No | EC P-256 (JWK) |
| `PublicKeyThumbprint` | b32 | No | No | No | RFC 7638; búsqueda al verificar firmas |
| `KeyStorage` | vc(16) | No | No | No | `StrongBox`, `TEE`, `SecureEnclave`, `Software` (`WeakKeyStorage`) |
| `Platform` | vc(8) | No | No | No | `Android`, `iOS` |
| `Model`, `OsVersion`, `AppVersionAtBinding` | vc(64) | Sí | Sí (técnico) | Sí | 08 D12 |
| `AttestationResult` | vc(16) | No | No | No | `Verified`, `Partial`, `Failed`, `NotAvailable` |
| `AttestationDetailJson` | json | Sí | Sí (técnico) | Sí | Veredictos (sin caché, SEC-015) |
| `Status` | vc(16) | No | No | No | `Active`, `Revoked`, `Replaced` |
| `BoundAtUtc` | dt | No | No | No | Vinculación |
| `RevokedAtUtc` | dt | Sí | No | No | Revocación; marcajes capturados antes → aceptados con `DeviceRevokedAfterCapture` |
| `RevokedReason` | vc(32) | Sí | No | No | `Replaced`, `Lost`, `AdminRevoked`, `Termination` |
| `LastDeviceSeq` | bigint | Sí | No | No | Último `deviceSeq` visto (detecta `SequenceGap`) |
| `LastClockOffsetMs` | int | Sí | No | No | Último desfase reloj del dispositivo − servidor **medido por el servidor** en un `GET /time` autenticado o en un lote en línea (nunca tomado de un sobre offline); rama `DeviceClockCorrected` de RN-007 |
| `LastSyncAtUtc` | dt | Sí | No | No | Última sincronización exitosa del dispositivo (auditoría V3-05) |
| `PendingQueueCount` | int | Sí | No | No | Capturas pendientes que reportó el dispositivo en su último contacto; si el dispositivo se revoca o se pierde con pendientes > 0, RH ve "capturas no recuperables" (05 §19.2) |
| `LastSeenAtUtc` | dt | Sí | No | No | Último contacto |
| `RowVersion` | rowversion | No | No | No | Concurrencia |

PK `Id`. UQ `(TenantId, PublicKeyThumbprint)`. IX `(TenantId, EmployeeId, Status)` (política de dispositivos activos, default 1). Retención: vida del dispositivo + 1 año (08 D12), después se anonimizan columnas técnicas; el `Id` y la llave pública se conservan con el registro (verificación de firmas históricas).

#### ENT-Punch · `time.Punch` — **AO**, núcleo probatorio
Marcaje / checada (glosario `Punch`; RN-001, RN-007, RN-142..144, RF-MAR-001..017). Una fila por hecho aceptado (incluidos los agregados por corrección `AddPunch`, canal `Correction`). **Nunca** se actualiza ni se borra (salvo `retention.usp_PurgeTenant` y archivado verificado, §5.4). Sin datos personales en claro.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No | No | PK no agrupada; UUIDv7 del servidor |
| `TenantId` | uid | No | No | No | RLS; líder de la clave agrupada |
| `EmployeeId` | uid | No | No (seudónimo) | No | Trabajador |
| `EmployerId` | uid | No | No | No | Razón social vigente a la hora confiable (O-1) |
| `WorkSiteId` | uid | No | No | No | Centro de adscripción vigente |
| `ClientPunchId` | uid | No | No | No | UUIDv7 del cliente; idempotencia (RN-023) |
| `Folio` | vc(13) | No | No | No | `J-XXXXX-XXXXX` (Crockford base32 de 50 bits de SHA-256(`Id`)); búsqueda por RH (RF-MAR-012) |
| `PunchType` | vc(16) | No | No | No | `ClockIn`, `ClockOut`, `BreakStart`, `BreakEnd` |
| `BreakType` | vc(24) | Sí | No | No | Solo `BreakStart`: `Meal`, `Rest`, `Personal`, `Lactation`, `UncountedTravel` (RN-026) |
| `SegmentKind` | vc(16) | Sí | No | No | RN-148: `Work`, `OrderedTravel`, `Waiting`, `Standby`, `ToHome` |
| `Channel` | vc(24) | No | No | No | `App`, `Kiosk`, `Web`, `Correction`, `SupervisorAssisted` (F2) |
| `DeviceId` | uid | Sí | No | No | `EmployeeDevice` que firmó (app); nulo en kiosco |
| `KioskId` | uid | Sí | No | No | Kiosco de captura (en el sobre del kiosco, `deviceId` = `KioskId`; el servidor lo mapea aquí, no a `DeviceId`) |
| `DeviceSeq` | bigint | Sí | No | No | Contador del dispositivo |
| `CapturedOffline` | bit | No | No | No | RN-001 |
| `TrustedOccurredAtUtc` | dt | No | No | No | **Hora oficial** (`TrustedTimestamp`, RN-007) |
| `TrustedTimeSource` | vc(24) | No | No | No | `ServerReceipt`, `MonotonicEstimate`, `DeviceClockCorrected`, `Unverifiable` |
| `ReceivedAtUtc` | dt | No | No | No | Recepción en servidor (`ServerReceivedAt`) |
| `DeviceWallClock` | dto | Sí | No | No | Hora del dispositivo con su desplazamiento (siempre se conserva, NRM-004) |
| `ClockSkewSeconds` | int | Sí | No | No | `DeviceWallClockUtc − TrustedTimestamp` (RN-001) |
| `SyncDelaySeconds` | int | No | No | No | `ReceivedAt − TrustedTimestamp` |
| `LastSyncServerInstantUtc` | dt | Sí | No | No | Ancla `lastSync.serverInstant` declarada en el sobre (offline) |
| `LastSyncTokenVerified` | bit | Sí | No | No | 1 si el `timeToken` del ancla verificó (07 §4.7); nulo en línea |
| `TimeBoundWidthSeconds` | int | Sí | No | No | Amplitud de la ventana `ReceivedAt − LastSyncServerInstant`; **nulo si no hay ancla verificada** (auditorías A-05 y V2-04; RN-007) |
| `TimeEvidenceStatus` | vc(24) | No | No | No | `ServerObserved`, `AnchoredEstimate`, `UnanchoredEstimate` (RN-007). Solo `ServerObserved` es hora observada; el resto se presenta como "estimada" |
| `ClaimedTimeJcs` | varbinary(2000) | Sí | No | No | Bloque `time` del sobre en **JCS** (RFC 8785, UTF-8), la forma que cubre la firma; se guarda antes de cualquier cálculo y nunca se modifica. Conserva el valor semántico canónico, no los bytes originales del cuerpo HTTP (D50); nulo en línea |
| `ClaimedTimeJcsSha256` | b32 | Sí | No | No | SHA-256 de `ClaimedTimeJcs`; lo recalcula `jornada-verify` |
| `TimeUncertaintyReason` | vc(64) | Sí | No | No | Primera condición fallida de `HasUsableAnchor` (RN-007): `TokenMissing`, `TokenInvalid`, `Reboot`, `MonotonicRegression`, `AnchorExpired`, `AnchorAfterReceipt`; más `ClampedToReceipt` si se acotó (lista separada por comas); `None` si no aplica |
| `DeviceAttestationVerdict` | vc(24) | Sí | No | No | Último veredicto de atestación del dispositivo al momento de procesar (`Verified`, `Basic`, `Failed`, `Unavailable`) |
| `CaptureTimeZone` | vc(64) | No | No | No | IANA del lugar de captura |
| `IsCaptureTimeZoneInferred` | bit | No | No | No | `TzInferred` (RN-001) |
| `ReferenceTimeZone` | vc(64) | No | No | No | Zona de referencia del contexto al registrar (la jornada la fija en `WorkdayRecord`) |
| `WorkMode` | vc(8) | No | No | No | Modalidad **efectiva** del día al registrar (RN-140): `OnSite`, `Remote`, `Field` (`Hybrid` es modalidad base, nunca efectiva) |
| `VerificationOutcome` | vc(16) | No | No | No | `Pass`, `Fail`, `Indeterminate`, `Pending` (RN-141) |
| `MethodResultsJson` | nvc(1000) | No | No | No | Resultado por método, sin coordenadas: `[{"m":"Geofence","r":"Outside","distanceM":300,"gv":"…"},{"m":"SelfieEvidence","r":"Pass"}]` (distancia a 100 m, D34) |
| `GeofenceResult` | vc(16) | Sí | No | No | `Inside`, `Outside`, `Indeterminate` (consultas) |
| `GeofenceDistanceM` | int | Sí | No | No | Distancia al borde **redondeada a 100 m** (0 si está dentro); es lo que se conserva de la ubicación tras los 90 días (D34). La distancia a 10 m vive en `PunchLocation` |
| `GeofenceVersionId` | uid | Sí | No | No | `org.GeofenceVersion` evaluada |
| `AllowedIpRangeId` | uid | Sí | No | No | Rango que coincidió (web) |
| `QrWindow` | bigint | Sí | No | No | Ventana TOTP leída (kiosco/QR) |
| `MunicipalityCode` | char(5) | Sí | No | No | Referencia legible (RF-VER-003); se conserva tras suprimir coordenadas |
| `InitialStatus` | vc(16) | No | No | No | `Valid`, `UnderReview` (RN-144); el vigente está en `PunchView` |
| `InitialRiskScore` | smallint | No | No | No | RN-143 |
| `JustificationRequired` | bit | No | No | No | Señal `High` con política activa |
| `SelfieSha256` | b32 | Sí | No | No | **COM** hash de la imagen final |
| `LocationCommitment` | b32 | Sí | No | No | **COM** HMAC con sal de las coordenadas (ADR-004) |
| `CommentCommitment` | b32 | Sí | No | No | **COM** del comentario al marcar |
| `IpCommitment` | b32 | Sí | No | No | **COM** de la IP |
| `EnvelopeSha256` | b32 | Sí | No | No | SHA-256 del JCS del sobre firmado |
| `DeviceSignature` | vb(80) | Sí | No | No | ECDSA P-256 DER |
| `CorrectionId` | uid | Sí | No | No | Solo canal `Correction`: corrección `AddPunch` que lo creó |
| `RecordedByUserId` | uid | Sí | No | No | Usuario autenticado (web/app); nulo en kiosco |
| `AppVersion` | vc(32) | Sí | No | No | Versión del cliente |
| `LedgerSeq` | bigint | No | No | No | `seq` de su entrada `PunchRecorded` |
| `RecordedAtUtc` | dt | No | No | No | Momento de persistencia |

PK no agrupada `Id`. **Agrupado** `CIX_Punch (TenantId, EmployeeId, TrustedOccurredAtUtc, Id)` con `FILLFACTOR = 90`: las inserciones del pico se reparten entre trabajadores (sin contención de última página) y la lectura natural (jornada, historial, exportación por trabajador) es un rango contiguo. UQ `(TenantId, ClientPunchId)` (idempotencia; reintentos de lote; **fuente única de la clave**). En colisión, el handler compara `EmployeeId`, `DeviceId`/`KioskId` y `EnvelopeSha256` antes de devolver el original; si difieren, `ClientPunchIdConflict` + `RejectedSubmission` (RN-023). IX `(TenantId, Folio)` (búsqueda de RH; no único: colisión de 50 bits improbable y se desambigua por fecha). **Nada más** en la ruta caliente: el resto de lecturas va por `PunchView` o `rep`. CK de dominios, `CK_Punch_BreakType` (solo con `BreakStart`), `CK_Punch_Channel_Source` (`Correction` ⇒ `CorrectionId` no nulo; `App` ⇒ `DeviceId` no nulo; `Kiosk` ⇒ `KioskId` no nulo). Retención R-LAB con disociación (la fila no se borra; el vínculo con la persona se elimina en `org.Employee`). RN-001, RN-007, RN-023, RN-144; RF-MAR-001..017; NRM-004/009.

#### ENT-PunchLocation · `time.PunchLocation` — SUP, 1:1
Coordenadas precisas cifradas con la sal del compromiso (ADR-004, PRV-015, 08 D07).

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `TenantId` | uid | No | No | No | RLS |
| `PunchId` | uid | No | No | No | 1:1 con `Punch` (FK) |
| `CapturedAtUtc` | dt | No | No | No | Copia de la hora confiable (orden de la clave y purga por rango) |
| `CoordinatesCipher` | vb(256) | Sí | **Sí** (geo) | **Sí** | **ENC** AES-256-GCM de `lat=…\|lon=…\|acc=…\|fix=…` (AAD `tenantId\|PunchLocation\|CoordinatesCipher\|punchId`) |
| `Salt` | b32 | Sí | No | **Sí** | Sal de `LocationCommitment`; se borra al truncar (compromiso irreversible) |
| `KeyVersion` | int | Sí | No | No | DEK usada |
| `AccuracyM` | int | Sí | No | No | Precisión reportada |
| `IsMocked` | bit | No | No | No | `mocked`/`isMock` (Android) |
| `IsApproximate` | bit | No | No | No | `ApproximateLocationOnly` |
| `DistanceToGeofenceM` | int | Sí | Sí (indirecto) | **Sí** | Distancia al borde redondeada a 10 m, para el revisor (05 §7.2); se borra con las coordenadas |
| `RetainUntilUtc` | dt | No | No | No | `CapturedAtUtc` + R-GEO (90 días por defecto, configurable 30–180, D34); se extiende si hay disputa, revisión abierta o legal hold |
| `SuppressedAtUtc` | dt | Sí | No | No | Momento de la supresión |

Agrupado `(TenantId, CapturedAtUtc, PunchId)` (inserción casi secuencial y purga por rango de fechas); UQ `(TenantId, PunchId)`. CK `CoordinatesCipher IS NULL OR Salt IS NOT NULL`. La supresión (D34) es `DELETE` de la fila por `jornada_retention` (no hay truncado a coordenadas aproximadas): de la ubicación solo quedan en `Punch` el resultado de la geocerca, el centro, `GeofenceDistanceM` (100 m) y `MunicipalityCode`; se respeta disputa, revisión abierta y legal hold (D28).

#### ENT-PunchNetwork · `time.PunchNetwork` — SUP, 1:1
IP y *user-agent* del marcaje web/kiosco (RF-MAR-016 CA1, 05 §7.6). PK `(TenantId, PunchId)` · `CapturedAtUtc` dt · `IpAddress` vb(16) **DP** **SUP** (en claro, 05 §7.6) · `IpSalt` b32 **SUP** · `UserAgent` nvc(256) **SUP** · `IsAnonymizer` bit · `RetainUntilUtc` dt (R-IP, 1 año). Agrupado `(TenantId, CapturedAtUtc, PunchId)`.

#### ENT-PunchEvidence · `time.PunchEvidence` — SUP, 1:1
Referencia a la selfie-evidencia cifrada en Blob (D11, D27, ADR-007).

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `TenantId` | uid | No | No | No | RLS |
| `PunchId` | uid | No | No | No | 1:1 con `Punch` |
| `CapturedAtUtc` | dt | No | No | No | Orden y purga |
| `DeclaredSha256` | b32 | No | No | No | Hash firmado en el sobre (= `Punch.SelfieSha256`) |
| `StoredSha256` | b32 | Sí | No | No | Hash de lo guardado (difiere si se recodificó: `EvidenceReencoded`) |
| `BlobPath` | vc(200) | Sí | No | **Sí** | `selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin` |
| `CekWrapped` | vb(512) | Sí | No | **Sí** | CEK del objeto envuelta con la DEK (**ENC**) |
| `KeyVersion` | int | Sí | No | No | — |
| `SizeBytes` | int | Sí | No | No | CK ≤ 2 MB |
| `Status` | vc(16) | No | No | No | `AwaitingUpload`, `Stored`, `HashMismatch`, `Reencoded`, `Deleted` |
| `UploadedAtUtc` | dt | Sí | No | No | — |
| `RetainUntilUtc` | dt | No | No | No | `CapturedAtUtc` + R-SELFIE (90 días; 30–180, D27); se extiende si hay disputa, revisión abierta o legal hold. Si la foto exigida no llega en la ventana offline + 7 días, `EvidenceWatchdogJob` agrega `EvidenceNotReceived` (D35) |
| `DeletedAtUtc` | dt | Sí | No | No | Borrado físico del blob |

Agrupado `(TenantId, CapturedAtUtc, PunchId)`; UQ `(TenantId, PunchId)`; IX filtrado `(TenantId, Status) WHERE Status = 'AwaitingUpload'` (reintentos). La imagen es **DP** (identificación); nunca se procesa con reconocimiento facial en el MVP (08 §4.2).

#### ENT-PunchNote · `time.PunchNote` — SUP
Texto libre del módulo `TimeTracking` separado de los hechos (05 §13.3): comentario al marcar, anotación del trabajador (D30), motivo y respuestas de correcciones, comentario de revisión. `Id` uid PK · `TenantId` · `EmployeeId` uid · `Kind` vc(24) (`PunchComment`, `PunchAnnotation`, `CorrectionReason`, `CorrectionResponse`, `ReviewComment`, `EmployerResolution`) · `SubjectId` uid (marcaje o corrección) · `Text` nvc(1000)? **DP** **SUP** · `Salt` b32? **SUP** · `Commitment` b32 (**COM**; se conserva) · `AuthorUserId` uid · `CreatedAtUtc` dt · `RetainUntilUtc` dt? · `SuppressedAtUtc` dt?. IX `(TenantId, SubjectId)`. Retención: R-LAB (los motivos de correcciones son parte de la trazabilidad, se suprimen con la disociación).

#### ENT-PunchAnnotation · `time.PunchAnnotation` — AO, COM
Nota del trabajador sobre un marcaje sin modificarlo (D30). `[E]` · `Id` uid PK · `PunchId` uid FK · `EmployeeId` uid · `NoteId` uid FK → `PunchNote` · `Commitment` b32 · `LedgerSeq` bigint. IX `(TenantId, PunchId)`. Entra a la cadena como `PunchAnnotationAdded` (**valor nuevo** de `LedgerEntryType`, compatible con `jornada-ledger/v1`: el tipo es un string del cuerpo canónico).

#### ENT-PunchAttempt · `time.PunchAttempt` — AO, COM
Intento **atribuible** a un trabajador que no se registra como marcaje (glosario `PunchAttempt`; RN-144, RF-MAR-001 CA3). `[E]` · `Id` uid PK · `EmployeeId` uid · `ClientPunchId` uid · `PunchType` vc(16) · `Channel` vc(24) · `DeviceId`/`KioskId` uid? · `TrustedOccurredAtUtc` dt · `Reason` vc(32) (`InactiveEmployment`, `QrSignatureInvalid`, `DeviceRevokedBeforeCapture`, `KioskRevokedBeforeCapture`, `ChannelNotAllowed`) · `EnvelopeSha256` b32? · `LedgerSeq` bigint. UQ `(TenantId, ClientPunchId)` (idempotente igual que `Punch`). Se adjunta como evidencia a faltas y justificaciones (RN-124). R-LAB.

#### ENT-RejectedSubmission · `time.RejectedSubmission`
Envío **no atribuible** (falla criptográfica o de identidad): bitácora de seguridad, no es marcaje ni entra a la cadena (05 §7.1 paso 1). `Id` uid PK · `TenantId` · `ReceivedAtUtc` dt · `Reason` vc(32) (`SignatureInvalid`, `UnknownDevice`, `MalformedEnvelope`, `EmployeeDeviceMismatch`, `KioskTokenInvalid`, `ClientPunchIdConflict`) · `ClaimedEmployeeId` uid? · `ClaimedDeviceId` uid? · `ClientPunchId` uid? · `EnvelopeSha256` b32? · `SourceIpHash` b32?. Agrupado `(TenantId, ReceivedAtUtc, Id)`. R-IP (1 año); alerta por picos (05 §16).

#### ENT-RiskSignal · `time.RiskSignal` — AO, COM
Señal de riesgo (glosario `RiskSignal`; **catálogo canónico en §3.6.1**, D35; reglas de severidad y puntaje en RN-143). `[E]` · `Id` uid PK no agrupada · `PunchId` uid FK · `EmployeeId` uid · `SignalCode` vc(40) (CK con el catálogo de §3.6.1) · `Severity` vc(8) (`Info`, `Low`, `Medium`, `High`) · `Weight` smallint · `DetectedBy` vc(8) (`Sync`, `Async`) · `DetailJson` nvc(500)? (sin coordenadas ni IP; p. ej. `{"skewSeconds":1800}`) · `LedgerSeq` bigint?. Agrupado `(TenantId, EmployeeId, RecordedAtUtc, Id)`; IX `(TenantId, PunchId)`. Retención: 1 año (08 D14) salvo que el marcaje tenga revisión, corrección o disputa (entonces sigue al marcaje); al vencer, `jornada_retention` **borra** la fila con `Jornada.PurgeMode = 'Retention'` (§5.2; no contiene datos personales en claro) y el hecho encadenado `PunchSignalAdded` permanece.

#### ENT-PunchStatusChange · `time.PunchStatusChange` — AO, COM
Cambio de estado de un marcaje (glosario `PunchReview`; RN-170, RN-180). `[E]` · `Id` uid PK · `PunchId` uid FK · `EmployeeId` uid · `FromStatus` vc(16) · `ToStatus` vc(16) · `Reason` vc(32) (`ReviewValidated`, `AutoRevalidated`, `ReviewReopened`, `InvalidatedByCorrection`, `AsyncSignalEscalation`) · `ReferenceId` uid? (aprobación de viaje, corrección) · `NoteId` uid? · `LedgerSeq` bigint. IX `(TenantId, PunchId)`. CK `ActorUserId` ≠ dueño (validación en dominio, RN-170).

#### ENT-PunchView · `time.PunchView` — proyección mutable
Estado vigente del marcaje (05 §5.2), reconstruible desde `Punch` + eventos. `PunchId` uid PK no agrupada · `TenantId` · `EmployeeId` uid · `OriginalOccurredAtUtc` dt · `EffectiveOccurredAtUtc` dt (tras correcciones) · `EffectivePunchType` vc(16) · `WorkdayDate` date? (asignada por el cálculo, RN-004) · `CurrentStatus` vc(16) (`Valid`, `UnderReview`, `Invalidated`) · `StatusReasonCode` vc(32)? · `RiskScore` smallint · `MaxSeverity` vc(8)? · `IsCorrected` bit · `IsDisputed` bit · `OpenCorrectionId` uid? · `HasEvidence` bit · `UpdatedAtUtc` dt · `RowVersion`. Agrupado `(TenantId, EmployeeId, OriginalOccurredAtUtc, PunchId)` (inmutable; historial y "mi equipo hoy"); IX filtrado `(TenantId, CurrentStatus, EffectiveOccurredAtUtc) INCLUDE (EmployeeId, MaxSeverity, RiskScore) WHERE CurrentStatus = 'UnderReview'` (bandeja de revisión RF-VER-014).

#### ENT-EmployeePunchState · `time.EmployeePunchState` — proyección mutable
Una fila por trabajador para la ruta caliente (secuencia esperada, detectores; 05 §13.4). PK `(TenantId, EmployeeId)` · `LastPunchId` uid · `LastPunchType` vc(16) · `LastTrustedOccurredAtUtc` dt · `LastLocationCell` vc(8)? **DP** **SUP** (geohash de 5 caracteres, ~5 km, para `ImpossibleTravel`) · `OpenWorkdayDate` date? · `UpdatedAtUtc` dt. Se borra con la disociación.

#### ENT-PunchCorrection · `time.PunchCorrection` — contenido AO, estado proyectado
Propuesta de cambio sobre un marcaje o jornada (glosario `PunchCorrection`; RN-160..167, RN-187, D14). Las columnas de contenido son inmutables (permiso por columna, §5.2); solo cambian las de estado, que se derivan de `PunchCorrectionEvent`.

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `Id` | uid | No | No | No | PK |
| `TenantId` | uid | No | No | No | RLS |
| `EmployeeId` | uid | No | No | No | Trabajador afectado |
| `WorkdayDate` | date | No | No | No | Jornada afectada |
| `Kind` | vc(24) | No | No | No | `AddPunch`, `ChangeTime`, `ChangeType`, `InvalidatePunch`, `ReassignWorkdayDate` |
| `TargetPunchId` | uid | Sí | No | No | Nulo solo en `AddPunch` |
| `ProposedPunchType` | vc(16) | Sí | No | No | `AddPunch`, `ChangeType` |
| `ProposedOccurredAtUtc` | dt | Sí | No | No | `AddPunch`, `ChangeTime` (CK ≤ propuesta) |
| `ProposedWorkdayDate` | date | Sí | No | No | `ReassignWorkdayDate` (± 1 día) |
| `ReasonCode` | vc(48) | No | No | No | Motivo de catálogo |
| `ReasonNoteId` | uid | No | No | No | Texto obligatorio en `PunchNote` (**SUP** ahí) |
| `Origin` | vc(16) | No | No | No | `Employee`, `Manager`, `Hr`, `Objection` |
| `ProposedByUserId` | uid | No | No | No | Autor |
| `ProposedAtUtc` | dt | No | No | No | Hora confiable |
| `ParentCorrectionId` | uid | Sí | No | No | Contrapropuesta o corrección de corrección |
| `BatchId` | uid | Sí | No | No | `CorrectionBatch` (masiva, RN-167) |
| `ObjectionCaseId` | uid | Sí | No | No | Caso de objeción semanal (D29): el **único** caso que originó la corrección. Solo lo fija el puerto de objeción que Attendance llama tras validar el caso (ADR-IMP-014), nunca `POST /corrections`. Otro caso que comparte la corrección la referencia en `att.TimesheetObjectionCaseLink`, no aquí |
| `ObjectionOperationId` | uid | Sí | No | No | La operación de Attendance que pidió la corrección por el puerto (`att.TimesheetObjectionCaseOperation`); con ella TimeTracking deduplica: un reintento o una reconciliación con el mismo id devuelve esta corrección y nunca crea otra (ADR-IMP-014); el resultado de cada id, también un rechazo, queda en `time.PunchCorrectionOperationOutcome`. Solo con `ObjectionCaseId`, y obligatoria con `Origin = 'Objection'` (`CK_PunchCorrection_ObjectionOperation`, junto a `CK_PunchCorrection_Objection`): toda corrección de objeción entra por el puerto con su operación. `SUPUESTO:` el `CHECK` se agrega validado (`WITH CHECK`) en la migración de 28f-2 porque en `main` ningún camino crea correcciones `Objection` antes del puerto; si el despliegue encontrara alguna, la migración se detiene en vez de crearlo `NOCHECK` |
| `IsExtemporaneous` | bit | No | No | No | Periodo cerrado (RN-166) |
| `ContentSha256` | b32 | No | No | No | Hash canónico de lo propuesto (evidencia de aceptación, RN-161) |
| `Status` | vc(24) | No | No | No | `PendingEmployee`, `PendingApproval`, `Accepted`, `Rejected`, `NoResponse`, `EmployerResolved`, `Withdrawn` (proyección) |
| `StatusChangedAtUtc` | dt | No | No | No | Proyección |
| `ResponseDueAtUtc` | dt | Sí | No | No | RN-163 (desde la **entrega** de la notificación) |
| `AppliedAtUtc` | dt | Sí | No | No | Cuando pasa a `Accepted`/`EmployerResolved` |
| `CreatedPunchId` | uid | Sí | No | No | `Punch` de canal `Correction` (solo `AddPunch` aplicada) |
| `RowVersion` | rowversion | No | No | No | Concurrencia de transiciones |

PK `Id` (no agrupada). Agrupado `(TenantId, EmployeeId, WorkdayDate, Id)`. UQ filtrado `(TenantId, TargetPunchId) WHERE Status IN ('PendingEmployee','PendingApproval') AND TargetPunchId IS NOT NULL` (a lo más una abierta por marcaje, RN-160). UQ filtrado `(TenantId, ObjectionOperationId) WHERE ObjectionOperationId IS NOT NULL` (una corrección por operación del puerto de objeción, ADR-IMP-014). IX filtrado `(TenantId, Status, ResponseDueAtUtc) WHERE Status = 'PendingEmployee'` (`CorrectionDeadlineJob`). CK de coherencia `Kind` ↔ columnas propuestas. `CK_PunchCorrection_Objection` (el caso, solo con `Origin = 'Objection'`) y `CK_PunchCorrection_ObjectionOperation` (la operación, solo con caso y obligatoria en `Objection`; ADR-IMP-014). R-LAB.

#### ENT-PunchCorrectionEvent · `time.PunchCorrectionEvent` — AO, COM
Transición del ciclo de vida (RN-187) con la evidencia de aceptación (RN-161). `[E]` · `Id` uid PK · `CorrectionId` uid FK · `EmployeeId` uid · `EventType` vc(24) (`Proposed`, `Requested`, `ApprovedAsIs`, `ApprovedWithChanges`, `Accepted`, `Rejected`, `CounterProposed`, `NoResponse`, `Withdrawn`, `EmployerResolved`) · `FromStatus` vc(24)? · `ToStatus` vc(24) · `ActorRole` vc(32) · `ContentSha256` b32 (lo que vio quien actuó) · `DeviceId` uid? · `IpCommitment` b32? · `ReauthAtUtc` dt? · `NoteId` uid? · `EvidenceAttachmentId` uid? (obligatorio en `EmployerResolved`, RN-164) · `LedgerSeq` bigint. IX `(TenantId, CorrectionId)`. Tipos en la cadena: `CorrectionProposed`, `CorrectionResponded`, `CorrectionResolved` (05 §5.2).

#### ENT-PunchCorrectionOperationOutcome · `time.PunchCorrectionOperationOutcome` — AO
Resultado definitivo de cada operación del puerto de objeción (ADR-IMP-014 paso 6.2; `SUPUESTO` de la revisión del PR #496): **un id, un resultado**. TimeTracking lo inserta en la misma transacción en la que decide: con la corrección creada (`Created`) o con el rechazo por una regla de RN-160…RN-166 (`Rejected`). Toda llamada posterior con el mismo `ObjectionOperationId` compara `RequestSha256`: con el mismo hash, incluida una reconciliación, devuelve este resultado sin volver a evaluar las reglas; con otro, `IdempotencyKeyReused` (`SUPUESTO` de la revisión del PR #496). Así, un id rechazado sigue rechazado aunque su causa desaparezca y nunca deja una corrección ligada al caso sin `Origin`. Un error transitorio no se guarda; `IdempotencyKeyReused` (el mismo id con otro contenido) tampoco, porque no cambia el resultado del id. `[E]` · `Id` uid PK · `EmployeeId` uid (el de la corrección pedida) · `ObjectionOperationId` uid (el `Id` de `att.TimesheetObjectionCaseOperation`) · `RequestSha256` b32 (hash canónico JCS del contenido que recibió el puerto) · `Outcome` vc(16) (`Created`, `Rejected`) · `CorrectionId` uid? FK → `PunchCorrection` (con `Created`) · `RejectionCode` vc(48)? (con `Rejected`: el código de 07 §1.3) · `DecidedAtUtc` dt. CK: `Created` ⇔ `CorrectionId` no nulo y `RejectionCode` nulo; `Rejected` ⇔ `RejectionCode` no nulo y `CorrectionId` nulo. UQ `(TenantId, ObjectionOperationId)` (dos llamadas simultáneas: la que pierde lee el resultado de la otra). Clase `AppendOnly` (§5.1); RLS como toda tabla con `TenantId`. Sin datos personales ni texto libre (ids, un código de catálogo y una hora). Retención: `PunchCorrection*` de R-LAB (§8). `SUPUESTO:` el nombre empieza con `PunchCorrection` para caer en esa categoría sin cambiar §8, y la lista de `db/security/table-classes.json` la agrega la parte 28f-2 con su migración.

#### ENT-CorrectionBatch · `time.CorrectionBatch`
Lote de correcciones masivas (RF-COR-006, RN-167): crea una corrección individual por trabajador. `Id` uid PK · `[C]` · `Description` nvc(200) · `Kind` vc(24) · `ParametersJson` json · `TotalCount` int · `AcceptedCount`, `RejectedCount`, `PendingCount` int (proyección) · `Status` vc(16).

#### 3.6.1 Catálogo canónico de señales de riesgo (D35)

**Fuente única** de los nombres de `time.RiskSignal.SignalCode` (CK) y de la dimensión "Señal de riesgo" de 04 §2.5; 02, 03, 05, 07 y 08 usan estos nombres (los de la columna "Alias" se aceptan solo en documentos anteriores). Severidad por defecto configurable por tenant (RN-143; pesos `Info 0`, `Low 10`, `Medium 30`, `High 60`); ninguna señal sanciona (PRV-022).

| `SignalCode` | Severidad por defecto | Detector | Alias | Nota |
|---|---|---|---|---|
| `NearDuplicate` | Info | Sync | — | Mismo tipo dentro de la ventana anti-duplicado |
| `OffTripDestination` | Info | Sync | — | Fuera del destino de un viaje aprobado |
| `OutsideScheduleWork` | Info | Async | — | Trabajo fuera de la ventana laboral (RN-150) |
| `EvidenceReencoded` | Info | Sync | — | Selfie con metadatos recodificada (05 §7.5) |
| `ClockSkewExceeded` | Info en línea · Medium offline | Sync | `ClockTampering` | RN-007/008 |
| `PunchDuringAbsence` | Info en vacaciones · High en incapacidad | Async (`Attendance`, ADR-020) | — | Agregada con `AddRiskSignalV1` |
| `LowLocationAccuracy` | Low | Sync | `LowAccuracy` | Precisión peor que `max_accuracy_m` |
| `ApproximateLocationOnly` | Low | Sync | — | Permiso de ubicación aproximada |
| `SelfieQualityLow` | Low | Sync | — | Sin rostro tras 2 intentos |
| `SequenceGap` | Low | Sync | — | Hueco de `deviceSeq` |
| `ForeignSite` | Low si el centro está permitido · Medium si no | Sync | — | RN-151 |
| `KioskBurstPunches` | Low | Async | — | Ráfaga en un kiosco |
| `NewDeviceLogin` | Low | Sync | — | — |
| `IpLocationMismatch` | Low | Sync | — | — |
| `WeakKeyStorage` | Low | Sync | — | Llave de software (05 §6.1); ventana offline de 24 h |
| `TimeUnverifiable` | Medium | Sync | `DeviceRebooted` | RN-007 |
| `OfflineDelayExceeded` | Medium | Sync | `LateSync` | Fuera de la ventana offline (D25) |
| `OutOfSequence` | Medium | Sync | — | RF-MAR-004 |
| `ImpossibleTravel` | Medium | Async | — | — |
| `SharedDevice` | Medium | Async | — | — |
| `DeviceMismatch` | Medium | Sync | — | — |
| `QrTokenExpired` | Medium | Sync | `QrExpired` | Ventana TOTP vieja |
| `AnonymizerIp` | Medium | Sync | — | 05 §7.6 |
| `DeviceIntegrityFailed` | Medium | Sync | — | Veredicto de atestación |
| `DeviceRevokedAfterCapture` | Medium | Sync | `RevokedDevice` | Teléfono revocado después de capturar (SEC-018) |
| `KioskRevokedAfterCapture` | Medium | Sync | — | Kiosco revocado después de capturar |
| `NewDevice` | Medium (24 h) | Sync | — | — |
| `EvidenceNotReceived` | Medium | Async (`EvidenceWatchdogJob`) | — | **D35:** la selfie exigida no llegó en la ventana offline + 7 días |
| `MockLocationDetected` | High | Sync | `MockLocation` | — |
| `QrTokenReplayed` | High | Async | `QrReuse` | — |
| `KioskPinMismatch` | High | Sync | — | El servidor no confirma el PIN del kiosco (05 §7.4) |
| `FaceMismatch`, `LivenessFailed` | High | Async | — | **Fase 2** (D11) |
| `KioskUnmanaged` | Low | Sync | — | **Fase 2** (SEC-019) |

**No son señales** (no crean `RiskSignal`): las fallas `Reject` de RN-143/RN-144. Las **no atribuibles** (`SignatureInvalid`, `UnknownDevice`, `MalformedEnvelope`, `EmployeeDeviceMismatch`, `KioskTokenInvalid`) van a `time.RejectedSubmission`; las **atribuibles** (`InactiveEmployment`, `QrSignatureInvalid`, `DeviceRevokedBeforeCapture`, `KioskRevokedBeforeCapture`, `ChannelNotAllowed`) a `time.PunchAttempt.Reason`.

### 3.7 Jornada calculada (`att`)

Todas las tablas de `att` salvo las marcadas **AO**, `Timesheet`, `TimesheetObjectionCase` y `TimesheetObjectionCaseOperation` (`ContentImmutable`, §5.1) son proyecciones recalculables (RN-223) con `RowVersion`; guardan `CalculationVersion`/`RuleSetVersion` para reproducibilidad (RN-222).

#### ENT-WorkdayRecord · `att.WorkdayRecord`
Registro de jornada del día (glosario `WorkdayRecord`; RN-002..005, RN-020..031, RN-040..049, RN-060..063, RN-080..082). PK `(TenantId, EmployeeId, WorkdayDate, Ordinal)` (`Ordinal` > 1 = `DoubleShift`). Columnas: **dimensiones vigentes a la fecha** `EmployerId`, `WorkSiteId`, `DepartmentId?`, `PayPeriodId?` · `ReferenceTimeZone` vc(64) (fija desde el primer `ClockIn`, RN-003) · `WorkMode` vc(8) · `DayKind` vc(16) (`Workday`, `NonWorkingDay`, `RestDay`, `Holiday`) · `IsHoliday`, `IsDesignatedToWork` bit · `WorkdayType`, `ActualWorkdayType` vc(8) · `ScheduleVersionId` uid? · `ExpectedStartUtc`, `ExpectedEndOrdinaryUtc`, `FirstClockInUtc`, `LastClockOutUtc` dt? · minutos (int): `ScheduledMinutes` (S_d), `GrossMinutes`, `ComputableBreakMinutes`, `NonComputableBreakMinutes`, `EarlyArrivalExcludedMinutes`, `EffectiveMinutes` (W_d), `ProvisionalMinutes`, `DisputedMinutes`, `LateMinutes`, `EarlyDepartureMinutes`, `PermissionMinutes`, `AbsenceMinutes`, `OrdinaryMinutes`, `ExcessOverAgreedMinutes`, `ExcessOverLegalMinutes`, `EmergencyMinutes`, `RestDayWorkMinutes`, `HolidayWorkMinutes` · `IsSundayWork` bit · banderas RN-031 (bit): `IsOpen`, `IsIncomplete`, `IsProvisional`, `IsCorrected`, `IsDisputed`, `IsPostClose`, `HasNoAgreement`, `IsExempt` · `AgreementVersionId` uid? · `LateArrivalNoticeId` uid? · `SegmentsJson` json (tramos, pausas, anomalías) · `CalendarSplitJson` json (minutos por fecha calendario, RN-049) · `PolicyVersionsJson` json · `CalculationVersion` int · `RuleSetVersion` vc(32) · `Revision` int · `LastRecalcReason` vc(48) · `CalculatedAtUtc` dt · `RowVersion`. IX `(TenantId, WorkdayDate) INCLUDE (EmployeeId, WorkSiteId, IsOpen, IsIncomplete, LateMinutes)` (tablero del día, RF-REP-001). Datos laborales **DP** por asociación (R-LAB); se disocian con el trabajador.

#### ENT-WorkweekRecord · `att.WorkweekRecord`
Resultado semanal (RN-006, RN-081..085, RN-090). PK `(TenantId, EmployeeId, WeekStart)` · `WeeklyCapMinutes` int · `WeekCrossingRule` vc(16) + `ParameterValuesJson` json (valores usados, NRM-025) · `OrdinaryMinutes`, `OverflowMinutes` (base pactada), `LegalOverflowMinutes` (`Overflow_w` con base legal, RN-082; art. 59, MET-021), `OvertimeMinutes` (OTmin_w), `PayableHours`, `RemainderMinutes`, `DoubleHours`, `TripleHours`, `IllegalExcessHours` int · `IsMinorOvertime` bit · `AssignmentJson` json (horas → días y bandas) · `AlertsJson` json · `IsComplete` bit (semana terminada) · `CalculationVersion` · `RowVersion`.

#### ENT-Incident · `att.Incident`
Incidencia derivada con identidad estable para justificarla (glosario `Incident`; RN-061..064, RN-068). `Id` uid PK (determinista: UUIDv5 de `TenantId|EmployeeId|WorkdayDate|Kind|Ordinal`) · `[C]` · `EmployeeId` · `WorkdayDate` · `Kind` vc(24) (`LateArrival`, `ExcessiveLateArrival`, `EarlyDeparture`, `BreakOverrun`, `LateReturn`, `HoursShortfall`) · `Minutes` int · `IsMajor` bit · `NoticeTag` vc(24)? (`NotifiedInAdvance`, `Notified`) · `Status` vc(16) (`Open`, `Justified`, `Annulled`) · `JustificationId` uid? · `IsProvisional` bit. IX `(TenantId, EmployeeId, WorkdayDate)`.

#### ENT-MissingPunch · `att.MissingPunch`
Marcaje faltante (glosario `MissingPunch`; RN-025). `Id` uid PK determinista · `[C]` · `EmployeeId` · `WorkdayDate` · `MissingType` vc(16) · `DetectedAtUtc` dt · `Status` vc(16) (`Open`, `ResolvedByPunch`, `ResolvedByCorrection`) · `EscalatedAtUtc` dt? (se fija al publicar `MissingPunchEscalatedV1`, **una sola vez por ocurrencia**; RN-025, D59) · `OccurrenceId` uid (identifica la ocurrencia y es la clave del aviso de `MissingPunchEscalatedV1`; el `Id` sigue siendo determinista, pero no sirve como clave porque un traslado lo cambia). **Ocurrencia:** empieza cuando la fila se crea o cuando el faltante, que había terminado por hechos o correcciones trazables, vuelve a abrirse: la fila resuelta pasa a `Open` otra vez (p. ej. se anuló la corrección o el marcaje que la resolvía) o, borrada porque dejó de aplicar (su marcaje salió de la fecha, la jornada volvió a abrirse o la fecha quedó exenta), un hecho posterior la vuelve a crear con el mismo `Id`. Entonces `DetectedAtUtc` toma ese instante, `OccurrenceId` toma un valor nuevo y `EscalatedAtUtc` vuelve a `NULL`, así que puede escalar otra vez al vencer el plazo de RN-025 (`missing_punch_escalation_days` × 24 h). Un recálculo con los mismos hechos, un reintento o un traslado de fila no es reapertura: cuando el faltante solo cambia de marcaje (la fila de otro `Id` toma su lugar), la fila nueva conserva `OccurrenceId`, `DetectedAtUtc` y `EscalatedAtUtc`, sigue siendo la misma ocurrencia y no se vuelve a avisar. Una baja laboral no cierra ni excluye la ocurrencia (RN-025). **Migración** (*expand*, BLK-F1-017): agrega `OccurrenceId uniqueidentifier NULL` con un *backfill* determinista e idempotente (`OccurrenceId = Id` en las filas con `NULL`) y el índice de la conciliación; no crea avisos ni entregas históricas; el `NOT NULL` va en un *contract* posterior. **Despliegue con versiones mezcladas:** el código anterior no conoce `OccurrenceId`. Un traslado suyo deja la fila nueva con `NULL`, que el *backfill* convertiría en otra ocurrencia, y una reapertura suya conserva el valor de la ocurrencia anterior. Por eso, mientras conviven las dos versiones, nada escala ni avisa. La versión que agrega la columna escribe `OccurrenceId` en todos los caminos (alta, traslado y reapertura), pero llega con el escalamiento de RN-025 y su conciliación apagados (configuración de la plataforma, no política del tenant). Se encienden solo cuando ya no corre ninguna instancia del código anterior y después de repetir el *backfill* sobre las filas que dejó en `NULL`. Como antes de encenderlos no existe ningún aviso, lo que el código anterior trasladó o reabrió no puede duplicar ni omitir el aviso de una ocurrencia: cada fila abierta escala una vez con el `OccurrenceId` que tiene al encenderse. IX filtrado `(TenantId, Status, DetectedAtUtc) WHERE Status = 'Open'`; IX filtrado `(TenantId, EscalatedAtUtc, OccurrenceId) WHERE Status = 'Open' AND EscalatedAtUtc IS NOT NULL` (páginas de la conciliación de RN-025).

#### ENT-UnjustifiedAbsence · `att.UnjustifiedAbsence`
Falta preliminar o confirmada (RN-124, RN-185). `Id` uid PK determinista · `[C]` · `EmployeeId` · `WorkdayDate` · `Status` vc(16) (`Preliminary`, `Confirmed`, `Annulled`, `Reclassified`) · `AbsenceNoticeId` uid? · `LateArrivalNoticeId` uid? · `ReclassifiedToTypeCode` vc(48)? · `EvidenceJson` json (notificaciones, intentos `PunchAttempt`) · `ConfirmedAtUtc` dt?. UQ `(TenantId, EmployeeId, WorkdayDate)`.

#### ENT-ComplianceAlert · `att.ComplianceAlert`
Alertas informativas de cumplimiento (RN-028, RN-032, RN-050, RN-085, RN-088, RN-126, RN-146). `Id` uid PK · `[C]` · `EmployeeId` · `AlertCode` vc(48) · `Severity` vc(8) · `PeriodStart`, `PeriodEnd` date · `DetailJson` json · `Status` vc(16) (`Open`, `Acknowledged`, `Superseded`). IX `(TenantId, Status, AlertCode)`.

#### ENT-LateArrivalNotice · `att.LateArrivalNotice`
Aviso de retardo informativo (RN-065, RN-181). `Id` uid PK · `[C]` · `EmployeeId` · `ClientNoticeId` uid (UQ por tenant; encolable offline, RNF-007) · `WorkdayDate` · `CreatedAtTrustedUtc` dt (hora confiable de creación aunque se envíe después) · `EstimatedArrivalUtc` dt · `ReasonCode` vc(32) · `ReasonNoteId` uid? · `Version` int · `Status` vc(16) (`Sent`, `Linked`, `NoArrival`, `Cancelled`) · `LinkedPunchId` uid? · `ManagerAcknowledgedAtUtc` dt?. IX `(TenantId, WorkdayDate, Status)`.

#### ENT-EarlyDepartureNotice · `att.EarlyDepartureNotice`
Aviso de salida anticipada cuando la política es de aviso (RN-067, RN-183). Misma forma que `LateArrivalNotice` con `EstimatedDepartureUtc` y estados `Sent`, `Linked`, `Cancelled`.

#### ENT-AbsenceNotice · `att.AbsenceNotice`
Aviso de inasistencia (RN-125, RN-185). `Id` uid PK · `[C]` · `EmployeeId` · `ClientNoticeId` uid · `StartDate`, `EndDate` date · `ReasonCode` vc(32) · `ReasonNoteId` uid? · `Status` vc(24) (`Sent`, `Classified`, `PendingClassification`) · `ClassifiedAsTypeCode` vc(48)? · `ClassifiedRequestId` uid? (→ `req.Request` creado) · `ClassifiedByUserId` uid?.

#### ENT-Justification · `att.Justification`
Justificación posterior de una incidencia o falta (glosario `Justification`; RN-068). `Id` uid PK · `[C]` · `EmployeeId` · `TargetType` vc(24) (`Incident`, `UnjustifiedAbsence`) · `TargetId` uid · `JustificationTypeCode` vc(48) · `IsPaid` bit · `NoteId` uid · `AttachmentIds` json? · `Status` vc(16) (`Pending`, `Approved`, `Rejected`, `Cancelled`) · `IsExtemporaneous` bit. Aprobación por el motor de `req` (§3.8, `SubjectType = Justification`).

#### ENT-OvertimeRecord · `att.OvertimeRecord`
Extra detectada y su ratificación (glosario `Overtime`; RN-086, RN-087, RN-186). `Id` uid PK determinista · `[C]` · `EmployeeId` · `Kind` vc(24) (`Daily`, `WeeklyAccumulated`) · `WorkdayDate` date? · `WeekStart` date · `TotalMinutes`, `PreAuthorizedMinutes`, `UnauthorizedMinutes`, `RatifiedMinutes`, `NotRatifiedMinutes` int · `Status` vc(24) (`PreAuthorized`, `Unauthorized`, `Ratified`, `PartiallyRatified`, `NotRatified`) · `OvertimeRequestId` uid? · `RatificationNoteId` uid?. IX filtrado `(TenantId, Status) WHERE Status = 'Unauthorized'`.

#### ENT-EmergencyExtension · `att.EmergencyExtension`
Ventana de prolongación por siniestro (RN-089). `Id` uid PK · `[C]` · `ScopeType` vc(16) (`Employee`, `Team`, `WorkSite`) · `ScopeId` uid · `StartUtc`, `EndUtc` dt · `ReasonNoteId` uid · `DeclaredByUserId` uid.

#### ENT-Timesheet · `att.Timesheet`
Resumen **semanal** versionado para conformidad (glosario `Timesheet`; RN-169, D21, D37): se genera `P.Correction.summary_delay_hours` después del cierre de la semana laboral del trabajador (6 h por defecto y, como máximo, dentro de las 24 h de D37; uno tardío se genera igual, RN-169), `ResponseDueAtUtc = DeliveredAtUtc + 5 días naturales` (`summary_response_days`); al vencer sin respuesta pasa a `NoResponse`. Clase **`ContentImmutable`** (§5.1): una versión es evidencia de lo que el trabajador vio y no se edita; un cambio emite otra versión (RN-169). Solo cambian `Status`, `SupersededById`, `UpdatedAtUtc` y `UpdatedByUserId`. `DeliveredAtUtc` y `ResponseDueAtUtc` no cambian: `SUPUESTO:` la fila se inserta al entregar la versión, con las dos ya fijadas (hoy la entrega es la generación y el plazo no se extiende, como en las correcciones). Si la entrega en la ventana laboral o la extensión del plazo por una desconexión (RN-150) llegan después de insertarla, la forma de registrarlas queda en `PREGUNTA ABIERTA` PA-028-9 (espera BLK-F2-007): `ResponseDueAtUtc` mutable, como en `time.PunchCorrection`, o la extensión como un hecho aparte. `Id` uid PK · `[C]` · `EmployeeId` · `WeekStart` date · `Version` int · `ContentJson` vb(max) (`COMPRESS` de los bytes exactos del documento canónico cuyo hash es `ContentSha256`; si el trabajador aún no tiene cadena, ese documento lleva `"chainHead": null` y esos bytes se conservan) · `ContentSha256` b32 · `ChainHeadsJson` json (la cabeza de la cadena **del trabajador** al generar, una por trabajador como en 05 §5.5: un objeto `{"seq": …, "entryHash": "…"}`, o `{}` si aún no tiene cadena; nunca `null`, un arreglo ni un escalar: `CHECK (ISJSON([ChainHeadsJson], OBJECT) = 1)`, que admiten SQL Server 2022 y Azure SQL Database. El `CHECK` solo comprueba que sea un objeto: el escritor y el lector validan la forma y los tipos de `seq` y `entryHash` y rechazan un estado inválido, sin convertirlo en "sin cadena") · `Status` vc(16) (`Pending`, `Acknowledged`, `Objected`, `NoResponse`, `Superseded`) · `GeneratedAtUtc`, `DeliveredAtUtc` dt · `ResponseDueAtUtc` dt · `SupersededById` uid?. UQ `(TenantId, EmployeeId, WeekStart, Version)`; IX filtrado `(TenantId, ResponseDueAtUtc) INCLUDE (EmployeeId) WHERE Status = 'Pending'` (`TimesheetDeadlineJob`, 05 §9.2).

#### ENT-TimesheetAcknowledgement · `att.TimesheetAcknowledgement` — AO, COM
Respuesta del trabajador a una versión (glosario; RN-188). `[E]` · `Id` uid PK · `TimesheetId` uid FK · `EmployeeId` · `Response` vc(16) (`Acknowledged`, `Objected`, `NoResponse`) · `ContentSha256` b32 · `ObjectedDatesJson` json? · `NoteId` uid? · `DeviceId` uid? · `IpCommitment` b32? · `LedgerSeq` bigint. Entra a la cadena como `TimesheetAcknowledged` (`body.response`). Cero o una respuesta definitiva por versión, `NoResponse` incluida (RN-188): UQ `(TenantId, TimesheetId)`. Cuando la respuesta del trabajador y el vencimiento concurren, la UQ deja exactamente una (TST-070). Clase `AppendOnly` (§5.1).

#### ENT-TimesheetObjectionCase · `att.TimesheetObjectionCase`
Un solo caso para RH por versión efectivamente objetada, con todos los días objetados de esa versión (D29, D37; RN-169); la objeción **no** crea correcciones automáticamente: RH resuelve proponiendo correcciones que el trabajador acepta o rechaza (D14). Clase **`ContentImmutable`** (§5.1): solo cambian `Status`, `AssignedToUserId`, `ResolvedAtUtc`, `ResolutionCode`, `UpdatedAtUtc` y `UpdatedByUserId`; las fechas objetadas no cambian después de abrirse. `Id` uid PK · `[C]` · `TimesheetId` uid FK · `EmployeeId` · `WeekStart` · `ObjectedDatesJson` json · `Status` vc(16) (`Open`, `InProgress`, `Resolved`) · `AssignedToUserId` uid? · `ResolvedAtUtc` dt? · `ResolutionCode` vc(32)?. Las correcciones que lo resuelven llevan `ObjectionCaseId`, y solo las crea el puerto de objeción de `TimeTracking.Contracts` después de que Attendance valida el caso (ADR-IMP-014); `POST /corrections` no acepta ese vínculo (07). El cierre como `NoChangeNeeded` exige una explicación: la transición se registra en `att.AttendanceEvent`, con el caso como sujeto, y la explicación en `att.AttendanceNote` por `NoteId` (§3.7); suprimir el texto no borra la transición. La falta de un mecanismo para corregir una pausa no justifica ese cierre (RN-169). El caso de una versión nueva se vincula con los antecedentes de la misma semana y con las correcciones comunes (RN-169) en `att.TimesheetObjectionCaseLink`, sin editar el contenido de ninguna versión ni de ningún caso: al abrirse, Attendance recorre sus casos previos (los de una versión anterior del mismo trabajador y la misma semana; `LinkObjectionCaseReferencesJob` escribe antes sus vínculos `PriorCase`) y crea las referencias que comprueba, o deja una revisión explícita para RH ante una ambigüedad (ADR-IMP-014 punto 7, segunda resolución del dueño del 22-dic-2026); el caso no se cierra mientras ese recorrido no haya terminado (transición `ReferenceScanCompleted` en `att.AttendanceEvent`). Por la tercera resolución del dueño del 22-dic-2026, `PA-028-41`: la confirmación posterior de una corrección `Origin` en un caso anterior se propaga a los casos posteriores abiertos de la semana, y un caso no se cierra mientras uno de sus casos previos (buscados por trabajador, semana y versión, no por los vínculos) tenga una operación `Pending`, `Uncertain` o `Confirmed` sin propagar (ADR-IMP-014 puntos 7.7 y 7.8); los casos abiertos antes de desplegar la parte 28f-2 los recorre una vez `BackfillObjectionCaseReferenceScansJob` (ADR-IMP-014 punto 8). Las correcciones del caso se piden con una operación de `att.TimesheetObjectionCaseOperation`; la admisión y el cierre se serializan por tenant y caso, y el caso no se cierra mientras tenga una operación `Pending` o `Uncertain` (ADR-IMP-014, resolución del dueño del 22-dic-2026).

#### ENT-TimesheetObjectionCaseOperation · `att.TimesheetObjectionCaseOperation`
Alta de una corrección del caso por el puerto de `TimeTracking.Contracts` (ADR-IMP-014, resolución del dueño del 22-dic-2026). Attendance la persiste `Pending` en una transacción corta, bajo el bloqueo de aplicación del caso (tenant y caso), después de validar que el caso esté `InProgress` y el resto de 07; luego llama al puerto fuera de toda transacción, y al confirmar registra el vínculo `Origin`, finaliza la operación y escribe en el outbox `TimesheetObjectionCaseOriginConfirmedV1` bajo el mismo bloqueo y en la misma transacción (propagación a los casos posteriores abiertos de la semana, ADR-IMP-014 punto 7.8). Estados: `Pending` (admitida; el puerto no confirmó) → `Confirmed` (la corrección existe y el vínculo quedó registrado), `Rejected` (el puerto la rechazó por una regla; sin vínculo) o `Uncertain` (la llamada terminó sin respuesta definitiva); `Uncertain` → `Confirmed` o `Rejected` solo por reconciliación. Una operación `Pending` o `Uncertain` se **reconcilia por su `Id`** (Attendance vuelve a invocar el puerto con el mismo id y el mismo contenido; TimeTracking devuelve el resultado guardado del id en `time.PunchCorrectionOperationOutcome`, la corrección o el rechazo, o decide una sola vez si nunca llegó) al reintentar el mismo pedido y antes de cerrar el caso. `SUPUESTO` (revisión del PR #496): la confirmación es idempotente bajo el bloqueo, solo `Pending` o `Uncertain` pasan a un estado final y un estado final nunca cambia; `/resolve` no reconcilia una `Pending` más reciente que `CreatedAtUtc` + `Attendance:ObjectionOperationLeaseSeconds` (configuración de plataforma, 05 §18.5; 120 s por defecto, mayor que el tiempo máximo de la llamada al puerto) y responde `409 InvalidStateTransition` (ADR-IMP-014 pasos 6.2 a 6.5). `/resolve` comprueba bajo el mismo bloqueo que no queda ninguna `Pending` o `Uncertain` en el caso y, por la tercera resolución del dueño del 22-dic-2026, `PA-028-41`, que ningún caso de una versión anterior del mismo trabajador y la misma semana (buscado por esos datos, no por los vínculos `PriorCase`) tiene una `Pending`, `Uncertain` o `Confirmed` con `ReferencePropagatedAtUtc` nulo. `Id` uid PK (el `OperationId` idempotente que recibe el puerto; UUIDv7 del servidor) · `[C]` · `CaseId` uid FK → `TimesheetObjectionCase` · `EmployeeId` (el del caso) · `IdempotencyKeySha256` b32 (de la `Idempotency-Key` del pedido) · `RequestSha256` b32 (hash canónico del cuerpo; la misma clave con otro cuerpo → `422 IdempotencyKeyReused`) · `RequestJson` json (la propuesta sin texto libre: tipo, marcaje, valores propuestos y `reasonCode`, para reconciliar con el mismo contenido) · `ReasonNoteId` uid (el texto del motivo en `att.AttendanceNote`, **SUP**) · `WorkdayDate` date (la jornada efectiva que resolvió el servidor según RN-005, de los días objetados del caso) · `Status` vc(16) (`Pending`, `Uncertain`, `Confirmed`, `Rejected`) · `CorrectionId` uid? (con `Confirmed`) · `OutcomeCode` vc(48)? (con `Rejected`: el código del error del puerto) · `CompletedAtUtc` dt? · `ReferencePropagatedAtUtc` dt? (con `Confirmed`: cuando `LinkObjectionCaseReferencesJob` terminó de propagar la corrección a los casos posteriores abiertos; `PA-028-41`; el nombre es **SUPUESTO**). CK: `Confirmed` ⇔ `CorrectionId` no nulo; `Rejected` ⇒ `OutcomeCode` no nulo; `ReferencePropagatedAtUtc` no nulo ⇒ `Confirmed`. UQ `(TenantId, CaseId, IdempotencyKeySha256)`; IX filtrado `(TenantId, CaseId) WHERE Status IN ('Pending','Uncertain')` (el cierre y la reconciliación); IX filtrado `(TenantId, CaseId) WHERE Status = 'Confirmed' AND ReferencePropagatedAtUtc IS NULL` (la propagación pendiente; el cierre de los casos posteriores consulta este índice y el anterior, porque un índice filtrado de SQL Server no admite `OR`). Clase **`ContentImmutable`** (§5.1): solo cambian `Status`, `CorrectionId`, `OutcomeCode`, `CompletedAtUtc`, `ReferencePropagatedAtUtc`, `UpdatedAtUtc` y `UpdatedByUserId`. Sin texto libre propio; datos laborales por asociación (R-LAB, `Timesheet*` en §8).

#### ENT-TimesheetObjectionCaseLink · `att.TimesheetObjectionCaseLink` — AO
Vínculos explícitos de un caso (`PA-028-4`, resolución del dueño del 22-dic-2026): con un caso anterior de la misma semana y con una corrección. Relacionan los casos de una semana sin editar el contenido de las versiones ni de los casos. Una corrección tiene un **único** caso originador, el de `time.PunchCorrection.ObjectionCaseId`, con un vínculo de papel `Origin` que registra la confirmación de su operación; los demás casos que la comparten la referencian aquí por su id con papel `Reference`. Consultar una corrección común desde dos casos nunca la vuelve a aplicar: la aplica una sola vez TimeTracking (RN-187). Al insertar un vínculo `Correction`, Attendance valida el trabajador (el del caso, el del caso anterior y el de la corrección son el mismo) y la jornada. En un `Reference` (el recorrido), la `WorkdayDate` efectiva de la corrección, resuelta al recorrer, pertenece a `ObjectedDatesJson` del caso (si no, no hay vínculo, ADR-IMP-014 punto 7), y el caso anterior es de la misma semana y de una versión anterior. En un `Origin`, `SUPUESTO` (revisión del PR #496): la jornada se validó en la admisión, bajo el bloqueo del caso (si no, `422 ObjectionDateMismatch`, 07, que solo existe en la admisión), y el vínculo se registra en la confirmación o la reconciliación (ADR-IMP-014 pasos 6.3 y 6.4) con la `WorkdayDate` de la operación, sin volver a resolverla: un marcaje tardío que mueve la jornada entre la admisión y la confirmación no deja la corrección sin `Origin`, y ese cambio lo atiende el punto 7.5 (`ReferenceReview`) en los casos siguientes. Un vínculo `ReferenceReview` valida el tenant, el trabajador y el caso previo (misma semana, versión anterior), pero **no** exige que su `WorkdayDate` (la del `Origin`) pertenezca a los días objetados del caso nuevo: justo registra que la jornada ya no coincide; nunca responde un código HTTP, porque lo escribe `LinkObjectionCaseReferencesJob`.

**Referencias automáticas** (segunda resolución del dueño del 22-dic-2026; ADR-IMP-014 punto 7). Los vínculos `Reference` los crea Attendance, sin ruta manual para el flujo normal: al abrirse el caso de una versión nueva, `LinkObjectionCaseReferencesJob` (05 §9.2) toma sus casos previos (los de una versión anterior del mismo trabajador y la misma semana: el único criterio del recorrido, la propagación y el cierre) y, de ellos, las correcciones `Origin`. Por la tercera resolución del dueño del 22-dic-2026, `PA-028-41`: 28e abre el caso sin vínculos `PriorCase`; antes de recorrer, el job inserta de forma idempotente (la UQ por tenant, caso y caso anterior) un vínculo `PriorCase` por cada caso previo, tras comprobar otra vez el tenant, el trabajador y la semana. Esos vínculos son el registro persistido del conjunto, que escribe el job; ninguna regla depende de que ya existan (ADR-IMP-014 punto 7.1). Crea la referencia solo si comprueba la relación entre versiones (el caso previo es de una versión anterior del mismo resumen), el tenant, el trabajador, la corrección de origen (su `ObjectionCaseId` es el caso previo, con su vínculo `Origin` y su operación `Confirmed`) y que la jornada efectiva de la corrección, resuelta según RN-005 al recorrer (con cruces de medianoche), es la que validó el vínculo `Origin` y pertenece a los días objetados del caso nuevo; **la coincidencia de fecha sola no basta**. Registra la procedencia (`SourceCaseId`, `Provenance`) y deduplica por tenant, caso y corrección: un reintento solo inserta lo que falte y nunca vuelve a aplicar la corrección. Ante una ambigüedad de la jornada no vincula: inserta un vínculo `ReferenceReview`, que es una revisión explícita para RH (con el alcance de RH del caso) y no una referencia ni produce efectos. Una corrección cuya jornada se resuelve fuera de los días objetados no deja nada solo si esa jornada sigue siendo la que validó su `Origin`; `SUPUESTO:` una jornada distinta de la validada deja `ReferenceReview` aunque caiga fuera de los días objetados (ADR-IMP-014 punto 7.5, (i) prevalece). Por la tercera resolución del dueño del 22-dic-2026, `PA-028-41`: el mismo job corre con alcance de una sola corrección cuando su `Origin` se confirma después (una operación en curso del caso previo que se reconcilia, o una corrección que RH agrega al caso de una versión reemplazada que sigue abierto), sobre cada caso posterior abierto de la semana, con las mismas comprobaciones, deduplicación y revisión, y `Provenance = AutoOnOriginConfirmed` (ADR-IMP-014 punto 7.8). `SUPUESTO:` la revisión va en esta tabla, y no en una entidad nueva, para que la UQ por tenant, caso y corrección deduplique también las revisiones y una corrección quede o referenciada o en revisión, nunca las dos.

`[E]` · `Id` uid PK · `CaseId` uid FK → `TimesheetObjectionCase` · `EmployeeId` · `LinkKind` vc(16) (`PriorCase`, `Correction`, `ReferenceReview`) · `PriorCaseId` uid? (con `PriorCase`) · `CorrectionId` uid? (con `Correction` y `ReferenceReview`) · `Role` vc(16)? (`Origin`, `Reference`; con `Correction`) · `WorkdayDate` date? (con `Correction`: la jornada efectiva validada; con `ReferenceReview`: la del vínculo `Origin`) · `OperationId` uid? (con `Origin`: la operación que lo confirmó) · `SourceCaseId` uid? (con `Reference` y `ReferenceReview`: el caso previo donde la corrección tiene su `Origin`) · `Provenance` vc(24)? (con `Reference` y `ReferenceReview`: `AutoOnNewVersion`, del recorrido al abrir el caso o del de recuperación; `AutoOnOriginConfirmed`, de la propagación; `SUPUESTO:` catálogo cerrado) · `ReviewReasonCode` vc(32)? (con `ReferenceReview`: `WorkdayChanged`, `ReassignmentSplit`, `WorkdayUnresolved`; `SUPUESTO:` catálogo cerrado, sin texto libre). CK de forma por `LinkKind` y `Role`; CK `PriorCaseId <> CaseId`; CK `SourceCaseId <> CaseId`. UQ filtrado `(TenantId, CaseId, CorrectionId) WHERE CorrectionId IS NOT NULL` (un vínculo o una revisión por tenant, caso y corrección); UQ filtrado `(TenantId, CaseId, PriorCaseId) WHERE PriorCaseId IS NOT NULL`; UQ filtrado `(TenantId, CorrectionId) WHERE Role = 'Origin'` (un solo originador por corrección). Clase `AppendOnly` (§5.1). Sin texto libre; R-LAB (`Timesheet*` en §8).

#### ENT-PayPeriod · `att.PayPeriod` y ENT-PayPeriodClose · `att.PayPeriodClose` (AO)
Periodo de nómina por razón social y sus cierres (RN-190, RN-224, RN-225). `PayPeriod`: `Id` uid PK · `[C]` · `EmployerId` · `Frequency` vc(16) · `StartDate`, `EndDate` date · `Status` vc(16) (`Open`, `PreClosing`, `Closed`, `Reopened`) · `CurrentSnapshotVersion` int. UQ `(TenantId, EmployerId, Frequency, StartDate)`. `PayPeriodClose` (AO): `[E]` · `Id` uid PK · `PayPeriodId` FK · `Action` vc(16) (`PreClose`, `Close`, `Reopen`) · `SnapshotVersion` int · `SnapshotBlobPath` vc(200)? · `SnapshotSha256` b32? · `PendingSummaryJson` json · `ReasonText` nvc(400)? · `PayrollExportJobId` uid?.

#### ENT-ExtemporaneousAdjustment · `att.ExtemporaneousAdjustment`
Diferencia por concepto sobre un periodo cerrado para el siguiente (RN-224). `Id` uid PK · `[C]` · `EmployeeId` · `OriginalWorkdayDate` date · `OriginalPayPeriodId` uid · `TargetPayPeriodId` uid? · `Concept` vc(32) · `DeltaMinutes` int · `DeltaValueJson` json? · `CauseType` vc(24) · `CauseId` uid · `ExportedInJobId` uid?. IX `(TenantId, TargetPayPeriodId)`.

#### ENT-RecalcQueue · `att.RecalcQueue`
Coalescencia de recálculos (05 §11.2). PK `(TenantId, EmployeeId, WorkdayDate)` · `Reason` vc(48) · `EnqueuedAtUtc` dt · `LockedUntilUtc` dt? · `Attempts` smallint; IX `(TenantId, EnqueuedAtUtc) INCLUDE (LockedUntilUtc)` (toma de lotes por tenant). Se borra al procesar. Como la tabla tiene RLS, el Worker no la barre entre tenants: cada `WorkdayInputsChangedV1` (con `TenantId`) encola un `RecalculateWorkdaysJob` por tenant con deduplicación (05 §4.3).

#### ENT-AttendanceEvent · `att.AttendanceEvent` — AO y ENT-AttendanceNote · `att.AttendanceNote` — SUP
Transiciones append-only de avisos, faltas, justificaciones, extra y casos (convención de 03 §10) y su texto libre; entre ellas, el cierre de un `TimesheetObjectionCase` como `NoChangeNeeded` con su explicación obligatoria (RN-169), cuya transición se conserva aunque se suprima la nota, y el fin del recorrido de referencias del caso de una versión nueva (`EventType = ReferenceScanCompleted`, sin nota; ADR-IMP-014 punto 7). `AttendanceEvent`: `[E]` · `Id` uid PK · `SubjectType` vc(32) · `SubjectId` uid · `EmployeeId` · `EventType` vc(32) · `FromStatus`/`ToStatus` vc(24)? · `NoteId` uid?. `AttendanceNote`: como `time.PunchNote` (`Text` **DP** **SUP**, `Salt`, `Commitment`).

### 3.8 Solicitudes y aprobaciones (`req`)

#### ENT-Request · `req.Request`
Base común de solicitudes (glosario `Request`/`RequestStatus`; RN-182..186). Herencia TPT: cada subtipo comparte `Id`. `Id` uid PK · `[C]` · `RequestType` vc(32) (`LateArrivalPermission`, `EarlyDeparture`, `HourlyLeave`, `Vacation`, `Leave`, `MedicalLeave`, `Overtime`) · `EmployeeId` uid (beneficiario) · `RequesterUserId` uid · `Origin` vc(16) (`Employee`, `Manager`, `Hr`, `Collective`, `NoticeClassification`) · `ClientRequestId` uid? (UQ por tenant; idempotencia) · `Status` vc(24) (`Pending`, `Approved`, `Rejected`, `Cancelled`, `Expired`, `CounterProposed`, `CancellationRequested`, `PendingValidation`, `Validated`, `Superseded`) · `EffectiveFrom`, `EffectiveTo` date · `SubmittedAtUtc` dt · `ResolvedAtUtc` dt? · `ExpiresAtUtc` dt? · `CurrentLevel` tinyint · `RouteSnapshotJson` json (ruta congelada, RN-200) · `ReasonCode` vc(48)? · `NoteId` uid?. IX `(TenantId, EmployeeId, EffectiveFrom)`; IX `(TenantId, Status, ExpiresAtUtc) WHERE Status = 'Pending'` (expiración). R-LAB.

#### Subtipos de `Request`
- **ENT-LateArrivalPermissionRequest** · `req.LateArrivalPermissionRequest`: `RequestId` PK/FK · `WorkdayDate` · `RequestedArrivalLocal` time(0) · `AuthorizedArrivalLocal` time(0)? · `IsPaid` bit · `SeriesId` uid? (RN-066, RN-182).
- **ENT-EarlyDepartureRequest** · `req.EarlyDepartureRequest`: `WorkdayDate` · `RequestedDepartureLocal` · `AuthorizedDepartureLocal`? · `IsPaid` (RN-067).
- **ENT-HourlyLeaveRequest** · `req.HourlyLeaveRequest`: `WorkdayDate` · `StartLocal`, `EndLocal` time(0) · `AbsenceTypeId` · `IsPaid` (RN-064, RN-129).
- **ENT-VacationRequest** · `req.VacationRequest` (+ `req.VacationRequestDay`): `StartDate`, `EndDate` · `DaysToDeduct` dec(5,2) · `CollectiveVacationId` uid? · `CounterStartDate`/`CounterEndDate` date? · `ContinuousBlockWarningAccepted` bit. `VacationRequestDay`: PK `(TenantId, RequestId, VacationDate)` · `Deducts` bit · `EntitlementPeriodId` uid? (RN-104..108, RN-184).
- **ENT-LeaveRequest** · `req.LeaveRequest`: `AbsenceTypeId` · `StartDate`, `EndDate` · `StartLocal`/`EndLocal`? (por horas) · `IsPaid` · `UnitCount` dec(5,2) · `SourceAbsenceNoticeId` uid? · `RitVersionDepositDate`, `HearingRecordDate` date? (suspensión disciplinaria, RN-127) (RN-120..123, RN-185).
- **ENT-MedicalLeave** · `req.MedicalLeave`: `Kind` vc(24) (`GeneralIllness`, `WorkRisk`, `Maternity`, `Oncology`) · `CertificateKind` vc(16) (`Initial`, `Subsequent`, `Relapse`) · `ParentMedicalLeaveId` uid? · `FolioCipher` vb(128) **DS** **ENC** · `FolioBlindIndex` b32 (UQ por tenant, RN-185) · `StartDate` date · `Days` smallint · `AttachmentId` uid? · `ValidatedByUserId` uid? (RN-122; solo RH ve ramo y folio).
- **ENT-OvertimeRequest** · `req.OvertimeRequest` (+ `req.OvertimeRequestDay`): `Origin` (`EmployeeRequest`, `ManagerAssignment`) · `RequiresSecondLevel` bit · `LimitProjectionJson` json. `OvertimeRequestDay`: PK `(TenantId, RequestId, WorkdayDate)` · `AuthorizedStartLocal`/`EndLocal`? · `AuthorizedMinutes` int (RN-086).

#### ENT-RequestEvent · `req.RequestEvent` — AO y ENT-RequestNote · `req.RequestNote` — SUP
Transiciones de toda solicitud (03 §10) y comentarios libres. `RequestEvent`: `[E]` · `Id` uid PK · `RequestId` FK · `EventType` vc(32) · `FromStatus`/`ToStatus` · `Level` tinyint? · `DelegatedFromEmployeeId` uid? · `PayloadJson` json? (p. ej. hora autorizada distinta) · `NoteId` uid?. `RequestNote`: como `time.PunchNote`.

#### ENT-AbsenceType · `req.AbsenceType`
Catálogo de tipos de ausencia con efectos (RN-120). Los de sistema se **siembran por tenant** al aprovisionarlo (`IsSystem = 1`, no editables), para mantener RLS uniforme. `Id` uid PK · `[C]` · `Code` vc(48) (p. ej. `MedicalLeave.GeneralIllness`) · `Name` nvc(100) · `Category` vc(24) · `LegalBasis` nvc(200) · `CountingUnit` vc(16) (`CalendarDays`, `WorkingDays`, `Hours`) · `IsPaid` bit · `PayerInfo` vc(16)? · `RequiresPunch` bit · `ExpectedMinutesEffect` vc(16) · `AttendanceStatus` vc(32) · `AbsenceCategory` vc(3) (CK `UNJ`, `PND`, `ILL`, `WRK`, `JUS`, `LIC`, `SEP`, `VAC`, o nulo si no es ausencia: lactancia, viaje; 04 §3.0, D41) · `PayrollCode` vc(16) · `ApproverPolicy` vc(32) · `ManagerSeesDetail` bit · `CountsForSeniority` bit · `MaxUnits` dec(6,2)? · `IsSystem` bit · `Status`. UQ `(TenantId, Code)`.

#### ENT-Absence · `req.Absence`
Materialización por día de ausencias aprobadas o validadas (lo que consume `Attendance`; RN-121, RN-131). PK `(TenantId, EmployeeId, AbsenceDate, SourceRequestId)` · `AbsenceTypeCode` vc(48) · `IsFullDay` bit · `StartLocal`/`EndLocal` time(0)? · `Minutes` int? · `IsPaid` bit · `Precedence` tinyint (RN-131) · `Status` vc(16) (`Active`, `Cancelled`, `Reinstated`). IX `(TenantId, AbsenceDate) INCLUDE (EmployeeId, AbsenceTypeCode, Status)` (tablero y calendario de equipo).

#### ENT-VacationEntitlementPeriod · `req.VacationEntitlementPeriod`
Derecho generado por año de servicio (glosario; RN-100..103). `Id` uid PK · `[C]` · `EmployeeId` · `EmploymentId` · `SeniorityYear` smallint · `AnniversaryDate` date · `EntitledDays` dec(5,2) · `GrantDeadline` date · `PrescriptionDate` date · `Status` vc(24) (`Active`, `NearPrescription`, `PrescriptionReached`, `MarkedExpired`, `Closed`) · `PolicyRef` json. UQ `(TenantId, EmploymentId, SeniorityYear)`.

#### ENT-VacationLedgerEntry · `req.VacationLedgerEntry` — AO
Movimientos de saldo (RN-105, ajustes compensatorios, nunca ediciones). `[E]` · `Id` uid PK · `EmployeeId` · `EntitlementPeriodId` FK · `EntryType` vc(24) (`Generated`, `Reserved`, `ReservationReleased`, `Taken`, `Reinstated`, `Adjustment`, `Advance`, `ExpiryMarked`, `ExpiryReverted`, `ProportionalSettlement`) · `Days` dec(5,2) (con signo) · `EffectiveDate` date · `SourceType` vc(24) · `SourceId` uid? · `ReasonCode` vc(48)? · `NoteId` uid?. IX `(TenantId, EntitlementPeriodId)`.

#### ENT-VacationBalance · `req.VacationBalance`
Saldo por periodo (glosario `VacationBalance`), proyección de `VacationLedgerEntry`. PK `(TenantId, EntitlementPeriodId)` · `EmployeeId` · `GeneratedDays`, `AdjustmentDays`, `TakenDays`, `ScheduledDays`, `PendingDays`, `AvailableDays` dec(5,2) · `UpdatedAtUtc` · `RowVersion`.

#### ENT-VacationStatement · `req.VacationStatement`
Constancia anual art. 81 con versiones (RN-110). `Id` uid PK · `[C]` · `EntitlementPeriodId` · `Version` int · `Status` vc(16) (`Generated`, `Delivered`, `Acknowledged`) · `ContentSha256` b32 · `PdfBlobPath` vc(200) · `VerificationCode` vc(16) · `DeliveredAtUtc`, `AcknowledgedAtUtc` dt?.

#### ENT-CollectiveVacation · `req.CollectiveVacation`
Vacaciones colectivas (RN-111). `Id` uid PK · `[C]` · `StartDate`, `EndDate` · `ScopeJson` json · `Status` vc(16) · `ExceptionsJson` json.

#### ENT-ApprovalRoute · `req.ApprovalRoute`
Ruta por tipo de solicitud y alcance (glosario; RN-200, RN-204). `Id` uid PK · `[C]` · `SubjectKind` vc(32) (tipos de `Request` + `PunchCorrection`, `OvertimeRatification`, `Justification`, `WorkModeException`, `BusinessTrip`) · `ScopeType` vc(16) (`Tenant`, `Employer`, `PolicyGroup`) · `ScopeId` uid? · `LevelsJson` json (`[{"level":1,"assignee":"DirectManager"},{"level":2,"assignee":"HrOfScope","when":{"days":{"gt":10}}}]`) · `EscalationJson` json (plazos RN-203) · `ValidFrom` date · `ValidTo` date?.

#### ENT-ApprovalStep · `req.ApprovalStep`
Decisión pendiente o tomada de un aprobador en un nivel (glosario `ApprovalStep`). **Fuente única de la bandeja unificada** (07 API-Approvals): cubre solicitudes de `req` y sujetos de otros módulos (`PunchCorrection` de `time`, `OvertimeRecord`/`Justification` de `att`, `WorkModeException`/`BusinessTrip` de `sched`), que la piden con el mensaje `OpenApprovalV1` del puerto `Requests.Contracts.Approvals` (ADR-020). `Id` uid PK · `[C]` · `SubjectModule` vc(16) · `SubjectType` vc(32) · `SubjectId` uid · `SubjectEmployeeId` uid · `RequesterUserId` uid · `Level` tinyint · `AssigneeKind` vc(24) (`DirectManager`, `ManagerOfManager`, `HrOfScope`, `SpecificUser`) · `AssigneeEmployeeId` uid? · `AssigneeUserId` uid? · `DelegatedFromEmployeeId` uid? · `Status` vc(16) (`Pending`, `Approved`, `Rejected`, `Skipped`, `Cancelled`, `Superseded`) · `DueAtUtc` dt · `EscalationLevel` tinyint · `DecidedByUserId` uid? · `DecidedAtUtc` dt? · `DecisionPayloadJson` json? · `NoteId` uid? · `SummaryJson` json (datos para la tarjeta de la bandeja). IX filtrado `(TenantId, AssigneeUserId, DueAtUtc) WHERE Status = 'Pending'` (asignación a un usuario: RH, usuario específico, delegado); IX filtrado `(TenantId, AssigneeEmployeeId, DueAtUtc) WHERE Status = 'Pending'` (pasos de `DirectManager`/`ManagerOfManager`, que se resuelven por empleado; la bandeja del jefe consulta ambos más los pasos `HrOfScope` de su alcance); IX `(TenantId, SubjectType, SubjectId)`.

#### ENT-ApprovalDelegation · `req.ApprovalDelegation` y ENT-ApprovalEscalation · `req.ApprovalEscalation` (AO)
Delegación temporal (RN-202) y escalamientos (RN-203). `ApprovalDelegation`: `Id` uid PK · `[C]` · `DelegatorEmployeeId` · `DelegateEmployeeId` (CK distinto) · `StartDate`, `EndDate` · `SubjectKindsJson` json · `ReassignPending` bit · `IsDefault` bit · `Status`. `ApprovalEscalation`: `[E]` · `Id` uid PK · `ApprovalStepId` FK · `EscalationLevel` tinyint · `EscalatedToEmployeeId` uid? · `EscalatedToUserId` uid?.

### 3.9 Notificaciones (`notif`)

- **ENT-Notification** · `notif.Notification`: mensaje in-app con contenido completo según permisos (RF-NOT-002; ADR-013). `Id` uid PK · `[C]` · `RecipientUserId` uid · `EventCode` vc(64) · `IsCritical` bit · `TitleKey` vc(96) · `PayloadJson` json **DP** (in-app, México) · `DeepLink` vc(200) · `SubjectType`/`SubjectId` · `DeliverAfterUtc` dt (desconexión, RN-150) · `ReadAtUtc` dt? · `ExpiresAtUtc` dt (90 días, R-OPS). IX `(TenantId, RecipientUserId, CreatedAtUtc DESC) INCLUDE (ReadAtUtc)`.
- **ENT-NotificationDelivery** · `notif.NotificationDelivery`: PK `(TenantId, NotificationId, Channel)` · `Channel` vc(8) (`Push`, `Email`, `Sms`) · `Status` vc(16) (`Pending`, `Sent`, `Failed`, `Skipped`) · `Attempts` smallint · `ProviderMessageId` vc(128)? · `LastErrorCode` vc(64)? · `SentAtUtc` dt?. El texto enviado fuera de México es genérico (D22, D26) y **no se guarda**.
- **ENT-MissingPunchEscalationNotice** · `notif.MissingPunchEscalationNotice`: aviso de una ocurrencia de faltante escalada (RN-025, D59). PK `(TenantId, OccurrenceId, Channel)`: **un aviso por tenant, ocurrencia y canal**, lo cree el evento `MissingPunchEscalatedV1` o la conciliación, que comparten la clave · `[C]` (`RowVersion` es el control de concurrencia: dos entregas simultáneas de la misma ocurrencia no crean dos avisos) · `Channel` vc(8) (`Web`; correo y push, si se agregan, son otro canal) · `MissingPunchId` uid (la fila de Attendance al crear el aviso; un traslado la cambia, la clave no) · `EmployeeId` uid · `WorkdayDate` date · `MissingType` vc(16) · `RecipientCategory` vc(8) (`Manager`, `Hr`: categoría de enrutamiento del evento, no autorización) · `Status` vc(16) (`Pending`, `Unroutable`, `Delivered`, `Closed`) · `Attempts` smallint · `LastAttemptAtUtc` dt? · `DeliveredAtUtc` dt? · `ClosedReason` vc(24)? (`Resolved`: la ocurrencia se resolvió antes de entregarse). `Delivered` se fija en la misma transacción que crea las `Notification` de los destinatarios autorizados (`SubjectType` `MissingPunchOccurrence`, `SubjectId` = `OccurrenceId`), revalidados al entregar; nunca porque el outbox procesó el evento. `Unroutable`: no hay destinatario autorizado; genera la alerta minimizada de 05 §16 y la conciliación periódica lo reintenta. Solo IDs y enumeraciones. Retención R-LAB (§8, categoría «Solicitudes e incidencias», con disociación): no se borra con la limpieza de notificaciones a 90 días, porque sin la fila la conciliación repetiría el aviso. IX filtrado `(TenantId, Status, LastAttemptAtUtc) WHERE Status IN ('Pending', 'Unroutable')`.
- **ENT-MissingPunchReconciliation** · `notif.MissingPunchReconciliation`: estado de la conciliación de RN-025 en un tenant (D59). PK `TenantId` · `[C]` · `CutoffUtc` dt (corte de la conciliación inicial: se persiste al arrancar el *handler* de `MissingPunchEscalatedV1` en el tenant y no cambia) · `InitialCheckpointJson` json? (última página persistida: `EscalatedAtUtc` y `OccurrenceId`) · `InitialCompletedAtUtc` dt? (solo tras persistir y procesar todas las páginas) · `PeriodicCheckpointJson` json? (hasta dónde revisó la conciliación periódica las ocurrencias escaladas desde `CutoffUtc − margen`; empieza ahí y nunca pasa de `ahora − margen`, RN-025) · `BackupCheckpointJson` json? (última página del recorrido de respaldo en la vuelta en curso: `EscalatedAtUtc` y `OccurrenceId`; vacío al empezar una vuelta, que no tiene límite inferior) · `BackupPassCompletedAtUtc` dt? (fin de la última vuelta completa del recorrido de respaldo) · `LastRunAtUtc` dt? · `Attempts` smallint · `LastErrorCode` vc(64)?. Sin datos personales. Retención: operativa, mientras viva el tenant (§8, «Operativas»); se borra con `retention.usp_PurgeTenant`.
- **ENT-NotificationPreference** · `notif.NotificationPreference`: PK `(TenantId, UserId, EventCode, Channel)` · `Enabled` bit (RF-NOT-004; los obligatorios se ignoran).
- **ENT-DeviceToken** · `notif.DeviceToken`: `Id` uid PK · `[C]` · `UserId` · `EmployeeDeviceId` uid? · `Provider` vc(8) (`Fcm`, `Apns`) · `Token` vc(512) **DP** (técnico) · `Status` vc(16) · `LastUsedAtUtc` dt. UQ `(TenantId, Provider, Token)`. Purga a 90 días de inactividad (08 D20).

### 3.10 Integridad (`integ`)

#### ENT-LedgerEntry · `integ.LedgerEntry` — **AO**, cadena por trabajador
Entrada encadenada `jornada-ledger/v1` (05 §5.3–§5.5, ADR-003; es el "ChainLink" del encargo).

| Columna | Tipo | Nulo | DP | SUP | Descripción |
|---|---|---|---|---|---|
| `TenantId` | uid | No | No | No | RLS |
| `EmployeeId` | uid | No | No (seudónimo) | No | Dueño de la cadena |
| `Seq` | bigint | No | No | No | 1..n continuo; orden de registro en servidor |
| `EntryType` | vc(32) | No | No | No | `PunchRecorded`, `PunchAttemptRecorded`, `PunchStatusChanged`, `PunchSignalAdded`, `PunchAnnotationAdded`, `CorrectionProposed`, `CorrectionResponded`, `CorrectionResolved`, `TimesheetAcknowledged`, `AgreementAccepted`, `ConsentRecorded` |
| `SourceId` | uid | No | No | No | ID del hecho (`Punch.Id`, evento…) |
| `EmployerId` | uid | No | No | No | Razón social vigente (hoja Merkle) |
| `RecordedAtUtc` | dt | No | No | No | `recordedAt`; define el día UTC del anclaje |
| `CanonicalBytes` | vb(4000) | No | No | No | UTF-8 exacto de `JCS(entry)` (sin datos personales en claro) |
| `PrevHash` | b32 | No | No | No | `entryHash` anterior (o génesis) |
| `EntryHash` | b32 | No | No | No | `SHA-256(PrevHash ‖ CanonicalBytes)` |

Agrupado **único** `(TenantId, EmployeeId, Seq)` (imposible bifurcar) con `DATA_COMPRESSION = PAGE`. IX `(TenantId, RecordedAtUtc) INCLUDE (EmployeeId, EmployerId, Seq, EntryHash)` con `OPTIMIZE_FOR_SEQUENTIAL_KEY = ON` (hojas del anclaje diario). UQ `(TenantId, EntryType, SourceId)` (un hecho, una entrada; reintentos idempotentes). Retención: igual que el hecho; tras la disociación permanece (seudónima). Diseñada compatible con una futura *ledger table* append-only (solo tipos admitidos, columnas nuevas nulas; SEC-010).

#### ENT-ChainHead · `integ.ChainHead`
Cabeza de cadena por trabajador, bloqueada con `UPDLOCK, ROWLOCK, HOLDLOCK` en cada inserción (05 §5.5). PK `(TenantId, EmployeeId)` · `LastSeq` bigint · `LastEntryHash` b32 · `GenesisHash` b32 · `UpdatedAtUtc` dt.

#### ENT-AuditChainHead · `integ.AuditChainHead`
Cabeza de la cadena de bitácora por tenant (05 §5.2). PK `TenantId` · `LastSeq` bigint · `LastEntryHash` b32 · `UpdatedAtUtc`.

#### ENT-DailyAnchor · `integ.DailyAnchor`
Índice SQL del documento `anchor.json` por tenant y día UTC; la fuente de verdad es el blob WORM (05 §5.6). PK `(TenantId, AnchorDate)` · `AnchorSha256` b32 · `PrevAnchorSha256` b32 · `TenantRoot` b32 · `AuditSeq` bigint · `AuditEntryHash` b32 · `LeafTotal` int · `BlobPath` vc(200) · `BlobVersionId` vc(64) · `BlobETag` vc(64) · `GeneratedAtUtc` dt · `Generator` vc(48) · `VerifiedAtUtc` dt? (último `VerifyIntegrityJob`) · `VerificationStatus` vc(16) (`Pending`, `Ok`, `Mismatch`).

#### ENT-DailyMerkleRoot · `integ.DailyMerkleRoot`
Raíz Merkle RFC 6962 por razón social y día (05 §5.6; "DailyMerkleRoot" del encargo). PK `(TenantId, AnchorDate, EmployerId)` · `LeafCount` int · `MerkleRoot` b32 · `LeavesBlobPath` vc(200) (`…/leaves/{employerId}.jsonl.gz`) · `LeavesSha256` b32 · `CreatedAtUtc` dt. Inmutable (AO).

#### ENT-AnchorReceipt · `integ.AnchorReceipt` — Fase 2
Sello RFC 3161 / constancia NOM-151 de una raíz (05 §5.10, D13). Se crea con migración aditiva al activar el add-on. `Id` uid PK · `TenantId` · `AnchorDate` · `EmployerId` uid? (nulo = `tenantRoot` o raíz de plataforma) · `Provider` vc(32) · `HashSha256` b32 · `TokenBlobPath` vc(200) (`…/nom151/{employerId}.tsr`) · `TimestampUtc` dt · `Status` vc(16).

### 3.11 Información (`rep`)

Contrato acordado con 04 (§2 y §7): **04 §2.2–§2.4 fija las columnas y su regla de cálculo**; aquí se fijan claves, índices y restricciones físicas. Todos los hechos son proyecciones recalculables (clase `Projection`, §5.1), con `TenantId` y RLS, sin coordenadas, IP, fotos, texto libre ni folios (04 §2.2, §8). Columnas nuevas se agregan como nulas (expand/contract). Parámetros de reporte: `P.Reports.*` en `org.PolicyValue` (§9.3).

#### ENT-DailyEmployeeFact · `rep.DailyEmployeeFact`
Hecho diario por trabajador (05 §11.1, ADR-014), **denso**: una fila por (tenant, trabajador, `WorkdayDate`) con `Employment` vigente, incluidos descansos y festivos (04 S-01). Columnas: **todas las de 04 §2.2** por grupo — clave y versión (`WeekStart`, `PayPeriodId`, `FactVersion`, `CalculationVersion`, `RuleSetVersion`), estructura vigente (`EmployerId`, `WorkSiteId`, `DepartmentId`, `ManagerEmployeeId`; **sin `TeamId`**: equipos y grupos por puente, D38), sujeción (`SubjectToRegistration`, `IsExempt`, `IsMinor`, `IsMinorU16`, `AgreementStatus`), calendario, modalidad (`BaseWorkMode`, `EffectiveWorkMode`, `OnBusinessTrip`), minutos de horario y trabajados (`ScheduledMinutes` = `S_d`, `ExpectedMinutes` = `X_d`, `EffectiveMinutes` = `W_d`, …), reparto calendario, ordinario y extra por banda, primas, puntualidad, otras incidencias, **ausencia del día** (`AbsenceTypeCode`, **`AbsenceCategory`** vc(3) con los códigos de 04 §3.0 —`UNJ`, `PND`, `ILL`, `WRK`, `JUS`, `LIC`, `SEP`, `VAC`—, `AbsenceFullDay`, `AbsenceMinutes`, `UnjustifiedState`), banderas de jornada, cumplimiento diario, calidad del registro (incluido el histograma `SyncDelayB0..B7`), verificación, desconexión y viaje. Tipos: minutos `int`, banderas `bit`, enumeraciones `varchar` con CK, `VacationDayDeducted` dec(3,1). Agrupado `(TenantId, WorkdayDate, EmployeeId)`; UQ `(TenantId, EmployeeId, WorkdayDate)` (upsert); **índice columnstore no agrupado** sobre dimensiones y medidas. Alimenta MET-001…057 (04 §3) y las dos métricas de ausentismo de D41 (total y no justificado, MET-007).

#### ENT-WeeklyEmployeeFact · `rep.WeeklyEmployeeFact`
Proyección de `att.WorkweekRecord` y del resumen semanal (RF-REP-007/009, RN-169). Columnas de 04 §2.3: clave (`WeekStart`, `WeekAnchorDate`, `EmployerIdAtAnchor`, `IsFinal`, `IsPartialEmployment`), topes (`LegalCapMinutes`, `WeekCrossingRuleUsed`, `AgreedCapMinutes`, `DoubleCapMinutes`, `TripleCapMinutes`), ordinario (`OrdinaryMinutesWeek`, `OverflowMinutes`, **`LegalOverflowMinutes`**), extra por banda y estado de autorización, alertas semanales y resumen semanal (`AckStatus`, `AckVersion`, `AckGeneratedAtUtc`, `AckRespondedAtUtc`, `ObjectedDays`). PK `(TenantId, WeekStart, EmployeeId)` · columnstore no agrupado. **Mensual y anual no se materializan por trabajador**: `GROUP BY` sobre los hechos o `PeriodUnitFact`.

#### ENT-DailySignalFact · `rep.DailySignalFact`
Disperso por (tenant, trabajador, `WorkdayDate`, `SignalCode` del catálogo §3.6.1) con conteo y severidad máxima (04 §2.1; MET-053). PK `(TenantId, WorkdayDate, EmployeeId, SignalCode)`.

#### ENT-RequestFact · `rep.RequestFact`
Una fila por caso (solicitud y subtipos, corrección pedida por el trabajador, revisión de marcaje, caso de objeción D29) con sus hitos (04 §2.4: `CaseKind`, `CreatedAtUtc`, `DueAtUtc`, `FirstActionAtUtc`, `ResolvedAtUtc`, `FinalStatus`, `EscalationCount`, `ResponseMinutesNatural`, `ResponseMinutesBusiness`…; MET-055/056). PK `(TenantId, CaseKind, CaseId)`; IX `(TenantId, CreatedAtUtc)`.

#### ENT-CorrectionFact · `rep.CorrectionFact`
Una fila por `PunchCorrection` con hitos y efecto en `W_d` (04 §2.4; MET-043/044). PK `(TenantId, CorrectionId)`; IX `(TenantId, ProposedAtUtc)`.

#### ENT-VacationPeriodFact · `rep.VacationPeriodFact` (+ `rep.VacationBalanceMonthly`)
Estado actual por periodo de vacaciones (04 §2.4; MET-034…040) y corte mensual del saldo. PK `(TenantId, EmployeeId, EntitlementPeriodId)`; `VacationBalanceMonthly`: PK `(TenantId, MonthStart, EmployeeId, EntitlementPeriodId)`.

#### ENT-AlertFact · `rep.AlertFact`
Una fila por alerta emitida `AL-##` de 04 §6 (tipo, severidad, sujeto, periodo, umbral, apertura, cierre). PK `(TenantId, Id)`; UQ de deduplicación `(TenantId, AlertCode, SubjectType, SubjectId, PeriodKey, Threshold)`.

#### ENT-PeriodUnitFact · `rep.PeriodUnitFact` (+ `rep.AggDirty`)
Agregado materializado **obligatorio desde el MVP** (D23 sin réplicas; 04 S-09): grano (tenant, `UnitType`, `UnitId`, `Grain` ∈ {`W`, `M`, `Y`, `P`}, `PeriodKey`, `WorkModeSlice` ∈ {`ALL`, `OnSite`, `Remote`, `Field`}) con sumas de las medidas aditivas y los **distintos** de cada grano por separado (04 §2.6). PK `(TenantId, UnitType, UnitId, Grain, PeriodKey, WorkModeSlice)` · `ComputedAtUtc` dt (se muestra "calculado hh:mm"). `rep.AggDirty`: PK `(TenantId, UnitType, UnitId, Grain, PeriodKey)` · `MarkedAtUtc`; lo vacía `AggregateRefreshJob` cada 5 min (04 §2.7, §7.1). Es la única fuente del tablero de dirección (`ExecutiveViewer`, D40), con supresión de celdas `< P.Reports.min_cell_size`.

#### ENT-FactSnapshot · `rep.DailyEmployeeFactSnapshot` y `rep.WeeklyEmployeeFactSnapshot`
Copia inmutable de las filas del periodo al cerrar o recerrar un `PayPeriod` (04 §2.8, RN-190, RN-224): mismas columnas + `SnapshotId` uid (= `att.PayPeriodClose.Id`). PK `(TenantId, SnapshotId, EmployeeId, WorkdayDate)` / `(…, WeekStart)`; columnstore agrupado. Clase **AppendOnly** (§5.1).

#### ENT-ReportDimension · `rep.EmployeeTeamBridge`, `rep.EmployeePolicyGroupBridge`, `rep.DepartmentClosure`, `rep.ManagerClosure`, `rep.DimDate`
Dimensiones y puentes de 04 §2.5 con vigencia (`ValidFrom`/`ValidTo`), proyectados desde `org` por eventos (`TeamMembership`, `PolicyGroupMembership`, `DepartmentClosure`, `ManagerAssignment`; D38). Los totales con puentes no son sumas de equipos (un trabajador en dos equipos cuenta en ambos). `DimDate` es global (sin `TenantId`, en `rep`, sin RLS por no tener la columna).
#### ENT-EmployeeDim · `rep.EmployeeDim`
Dimensión actual para listas (nombre y número de empleado; 05 §11.1), alimentada por eventos de `Organization`. PK `(TenantId, EmployeeId)` · `EmployeeNumber` vc(32) **DP** · `DisplayName` nvc(100) **DP** · `EmployerId` · `WorkSiteId` · `DepartmentId` · `IsActive` bit. Se disocia con el trabajador.

#### ENT-ExportJob · `rep.ExportJob` (+ ENT-ExportFile · `rep.ExportFile`)
Exportaciones asíncronas (05 §11.4, RF-AUT-001..005, RF-REP-012, RF-INT-002, RF-MAR-014; reportes REP-### de 04). `ExportJob`: `Id` uid PK · `[C]` · `Kind` vc(24) (`Authority`, `Payroll`, `Report`, `EmployeeCertificate`, `ArcoAccess`, `TenantOffboarding`) · `ReportCode` vc(8)? (`REP-###` de 04 cuando `Kind = Report`) · `Status` vc(16) (`Queued`, `Running`, `Completed`, `Failed`, `Cancelled`, `Expired`) · `FiltersJson` json · `TemplateId` uid? (plantilla de autoridad) · `LayoutId` uid? · `ReasonCode` vc(32)? (obligatorio en `Authority`) · `Reference` nvc(120)? · `IncludeSensitive` bit · `SensitiveJustification` nvc(400)? · `RequestedByUserId` · `RequestedAtUtc` · `StartedAtUtc`/`CompletedAtUtc` dt? · `ExpiresAtUtc` dt (7 días: vida del **archivo**; los **enlaces de descarga** son tokens HMAC ligados a usuario, tenant y archivo que caducan en ≤ 24 h y se regeneran mientras el archivo exista, D39; no se guardan, cada emisión y descarga van a `AuditEntry`) · `CutoffJson` json (`seq` por cadena) · `ManifestSha256` b32? · `ManifestKid` vc(64)? · `VerificationCode` vc(16)? · `RowCount` int? · `ErrorCode` vc(64)?. IX `(TenantId, RequestedAtUtc DESC)`. `ExportFile`: PK `(TenantId, ExportJobId, FileName)` · `BlobPath` · `Sha256` b32 · `SizeBytes` bigint · `ContentType`. Los blobs vencen a los 7 días; la fila queda como bitácora (R-AUD).

#### ENT-CustodyExportTarget · `rep.CustodyExportTarget`
Destino de la **copia de custodia** del cliente (D43, auditoría A-06; ADR-018 §6). `Id` uid PK · `[C]` · `EmployerId` uid? FK (nulo = todo el tenant) · `Contract` vc(24) (`PushToCustomerStorage`, `CustomerPull`; auditoría V3-06, D51) · `Kind` vc(16) (`AzureBlobSas`, `S3Compatible` para *push*; `Download` para *pull*) · `EndpointHost` nvc(255)? · `SecretRef` nvc(200)? (referencia a Key Vault con la URL/credencial de **solo escritura**; nunca se devuelve por la API) · `DeclaredRegion` nvc(64)? (región que declara el cliente, D47). **Nulabilidad por contrato (CK):** `PushToCustomerStorage` exige `EndpointHost`, `SecretRef` y `DeclaredRegion`; `CustomerPull` los exige nulos (el archivo queda en Blob de Jornada en Mexico Central hasta descargarse o caducar) y exige `PullRetentionDays` (por defecto 14) · `InstructionTextVersion` vc(16) · `InstructionAcceptedByUserId` uid · `InstructionAcceptedAtUtc` dt · `InstructionIp` vc(45) · `PendingChangeEffectiveAtUtc` dt? (cambio de destino en enfriamiento de 24 h; el destino vigente sigue activo) · `CustomerPublicKeyJwk` nvc(max) (llave pública del cliente: el paquete se cifra para él; Jornada no puede descifrarlo) · `Frequency` vc(8) (`Daily` por defecto, `Weekly`) · `PullRetentionDays` int? · `Status` vc(16) (`Configured`, `Verified`, `Failing`, `Paused`) · `LastCompletedAtUtc` dt? (*push*: checksum confirmado; *pull*: última copia con `CustomerAcknowledged`) · `LastVerifiedAtUtc` dt? (último acuse de verificación del cliente) · `ConsecutiveFailures` int · `CreatedByUserId` uid. El **estado de custodia del tenant** (`NotConfigured`, `Configured`, `Verified`, `Failing`, `Declined`) se expone en la vista `rep.vTenantCustodyStatus` (sin destino activo → `NotConfigured`; con `CustodyWaiver` vigente → `Declined`). IX `(TenantId, Status)`. Alerta a RH y `TenantAdmin` cuando `ConsecutiveFailures ≥ 3` días. RN: —; RF-AUT-001 (formato), NRM-055/056, D43.

#### ENT-CustodyExportRun · `rep.CustodyExportRun` (AO)
Una ejecución de copia de custodia. `[E]` · `Id` uid PK · `TargetId` uid FK · `FromSeq`/`ToSeq` por cadena (JSON compacto) o `WatermarkUtc` dt (incremental e idempotente) · `Status` vc(24): *push* `Running` → `Completed` (el destino confirmó el checksum) | `Failed`; *pull* `Running` → `Ready` → `Downloaded` → `CustomerAcknowledged` → `Verified` | `Expired` (no se descargó antes de `PullRetentionDays`; el archivo se borra) · `ChecksumConfirmed` bit? (solo *push*: `Content-MD5`/`x-amz-checksum-sha256`) · `ReadyAtUtc`/`DownloadedAtUtc`/`AcknowledgedAtUtc`/`ExpiresAtUtc` dt? (solo *pull*) · `DownloadedByUserId`/`AcknowledgedByUserId` uid? (solo *pull*; el acuse incluye el SHA-256 del archivo que el cliente conservó y debe coincidir con `ManifestSha256`) · `ManifestSha256` b32 · `SizeBytes` bigint · `Attempt` int · `StartedAtUtc`/`FinishedAtUtc` dt · `ErrorCode` vc(48)? (incluye `CustodyTargetNotAllowed`). Contenido: formato `jornada-ledger/v1` + CSV del paquete de autoridad (04 REP-028) + recibos de anclaje, verificable con `jornada-verify`. Retención R-LAB.

#### ENT-CustodyVerificationReceipt · `rep.CustodyVerificationReceipt` (AO)
Acuse del cliente de que verificó su copia (D48). `[C]` · `Id` uid PK · `TargetId` uid FK · `RunId` uid FK (copia verificada) · `VerifierVersion` vc(16) (`jornada-verify`) · `Result` vc(16) (`Pass`, `Fail`) · `ReportSha256` b32 (hash del reporte que sube el cliente) · `AcknowledgedByUserId` uid · `AcknowledgedAtUtc` dt. Un `Fail` alerta a plataforma y al cliente. Retención R-LAB.

#### ENT-CustodyWaiver · `rep.CustodyWaiver` (AO)
Renuncia por escrito a la copia de custodia (estado `Declined`, D48). `[C]` · `Id` uid PK · `EmployerId` uid? · `WaiverTextVersion` vc(16) · `AcceptedByUserId` uid · `AcceptedAtUtc` dt · `Ip` vc(45) · `RevokedAtUtc` dt? (al configurar un destino). Retención R-LAB.

#### ENT-PayrollExportLayout · `rep.PayrollExportLayout`
Layout de nómina configurable (glosario; RF-INT-002/003). `Id` uid PK · `[C]` · `Name` nvc(100) · `Preset` vc(16)? (`Contpaqi`, `Noi`, `Generic`) · `Format` vc(8) (`Csv`, `FixedWidth`, `Xlsx`) · `DefinitionJson` json (columnas, mapeo de conceptos a claves, unidades, agregación, redondeo RN-029) · `Version` int · `Status`.

### 3.12 Infraestructura (`outbox`, `api`)

- **ENT-OutboxMessage** · `outbox.OutboxMessage` (sin RLS; ADR-011): `Id` bigint IDENTITY agrupado (`OPTIMIZE_FOR_SEQUENTIAL_KEY = ON`) · `MessageId` uid UQ · `TenantId` uid · `Type` vc(128) (p. ej. `PunchRecordedV1`) · `PayloadJson` json (**solo IDs y enumeraciones**) · `OccurredAtUtc` · `AvailableAtUtc` · `ProcessedAtUtc` dt? · `Attempts` smallint · `LastError` nvc(1000)?. IX filtrado `(AvailableAtUtc, Id) WHERE ProcessedAtUtc IS NULL`. R-OPS 7 días.
- **ENT-InboxMessage** · `outbox.InboxMessage`: PK `(MessageId, Handler)` · `ProcessedAtUtc`. R-OPS 7 días.
- **ENT-IdempotencyRecord** · `api.IdempotencyRecord` (con RLS): PK `(TenantId, IdempotencyKey)` · `UserId` uid? · `RequestHash` b32 · `Status` smallint (HTTP) · `ResponseBody` vb(max)? (COMPRESS) · `ResponseHeadersJson` json? · `CreatedAtUtc` · `ExpiresAtUtc` (24 h). Purga horaria.

---

## 4. Row-Level Security

### 4.1 Script de referencia

`db/security/010_rls.sql`, idempotente, lo aplica `Jornada.DbMigrator` **en una sola transacción** después de las migraciones (ADR-016). Regenera la política completa por introspección: así una tabla nueva con `TenantId` queda cubierta sin escribir SQL a mano.

```sql
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF SCHEMA_ID(N'Security') IS NULL EXEC (N'CREATE SCHEMA Security AUTHORIZATION dbo;');

-- 1) La política referencia la función con SCHEMABINDING: se elimina antes de alterarla.
IF EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'TenantIsolation')
    DROP SECURITY POLICY Security.TenantIsolation;

-- 2) Predicado: falla cerrado si no hay TenantId en la sesión (CAST de NULL => ninguna fila).
EXEC (N'CREATE OR ALTER FUNCTION Security.fn_TenantPredicate(@TenantId uniqueidentifier)
RETURNS TABLE WITH SCHEMABINDING
AS RETURN
    SELECT 1 AS Allowed
    WHERE @TenantId = CAST(SESSION_CONTEXT(N''TenantId'') AS uniqueidentifier);');

-- 3) Política generada para TODA tabla con columna TenantId fuera de los esquemas exentos. Una tabla de historia (temporal o de
--    ledger) lleva solo el filtro: SQL Server rechaza predicados de bloqueo sobre ella (error 33510) y no admite DML directo.
DECLARE @body nvarchar(max), @sep nvarchar(4) = N',' + NCHAR(10);
SELECT @body = STRING_AGG(CONVERT(nvarchar(max),
         N'ADD FILTER PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj
       + CASE WHEN q.IsHistory = 1 THEN N'' ELSE
           N', ADD BLOCK PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj + N' AFTER INSERT,'
         + N' ADD BLOCK PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj + N' AFTER UPDATE,'
         + N' ADD BLOCK PREDICATE Security.fn_TenantPredicate(TenantId) ON ' + q.Obj + N' BEFORE UPDATE' END),
       @sep)
FROM (
    SELECT QUOTENAME(s.name) + N'.' + QUOTENAME(t.name) AS Obj,
           CASE WHEN t.temporal_type = 1 OR t.ledger_type = 1 THEN 1 ELSE 0 END AS IsHistory
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'TenantId'
    WHERE s.name NOT IN (N'plat', N'identity', N'outbox', N'hangfire', N'Security', N'retention')
      AND t.is_ms_shipped = 0
) AS q;

-- 4) CREATE SECURITY POLICY exige al menos un predicado: sin tablas que cubrir (base recién creada) no se crea la política.
IF @body IS NOT NULL
BEGIN
    DECLARE @sql nvarchar(max) = N'CREATE SECURITY POLICY Security.TenantIsolation ' + NCHAR(10)
        + @body + NCHAR(10) + N'WITH (STATE = ON, SCHEMABINDING = ON);';
    EXEC sys.sp_executesql @sql;
END;

COMMIT TRANSACTION;
```

**Contexto por conexión** (05 §4.3): `TenantSessionContextInterceptor` ejecuta en cada apertura `EXEC sys.sp_set_session_context @key = N'TenantId', @value = @tenantId, @read_only = 1;`. El valor sale solo del token o de la cookie BFF validados; en el Worker, de `TenantScope.Begin(tenantId)`.

### 4.2 Cobertura y excepciones

- **Todas** las tablas con `TenantId` de `org`, `compl`, `sched`, `time`, `att`, `req`, `notif`, `integ`, `rep` y `api` llevan 1 filtro + 3 bloqueos. Una tabla de historia (temporal o de ledger) lleva solo el filtro: SQL Server no admite predicados de bloqueo sobre ella (error 33510) y tampoco DML directo, así que el filtro basta para su lectura. Ningún principal de runtime recibe DML sobre una tabla de historia ni `ALTER` sobre su tabla actual, así que tampoco puede desactivar el versionado (`SET (SYSTEM_VERSIONING = OFF)`) para escribir en ella; lo verifica TST-119. Sin excepción de superusuario en el predicado (ADR-002): los jobs multi-tenant iteran tenants leyendo `plat.Tenant` y abren un alcance por tenant.
- **Esquemas exentos** (`plat`, `identity`, `outbox`, `hangfire`): no guardan datos personales de trabajadores (solo IDs, conteos y metadatos). Tablas exentas con `TenantId`: `plat.Subscription`, `plat.UsageDaily`, `plat.SupportAccessGrant`, `plat.PublicVerificationRecord`, `identity.TenantMembership`, `identity.ActivationCode`, `outbox.OutboxMessage`. Su acceso se limita por permisos (05 §4.4). `jornada_retention_role` lee `identity.TenantMembership` solo por un procedimiento firmado que exige el contexto del tenant, lo coteja con el de la operación y filtra en SQL; la firma por sí sola no aísla filas (§8).
- **Accesos anónimos que necesitan tenant** se resuelven antes de tocar tablas con RLS: emparejamiento de kiosco (el código incluye `Tenant.ShortCode`), canje de activación (`identity.ActivationCode` da `TenantId`), página pública `/verify` (solo `plat.PublicVerificationRecord`), alta de prueba (`plat`).
- Restricciones adoptadas (08 §4.7): nada de vistas indexadas, CDC ni Change Tracking sobre tablas con RLS; ningún principal de aplicación con `ALTER ANY SECURITY POLICY`; sin tablas temporales del sistema para datos personales.

### 4.3 Pruebas (Testcontainers SQL Server, `Jornada.IntegrationTests`)

1. **Gate de cobertura** (falla el pipeline y el DbMigrator). Exige cada tipo de predicado por separado y solo en una política habilitada. Contar 4 predicados no basta: no distingue cuáles faltan y no ve una política con `STATE = OFF`. Una tabla de historia exige solo el filtro. El predicado debe ser exactamente `Security.fn_TenantPredicate(TenantId)`: se compara la definición normalizada que guarda SQL Server, sin importar cómo se escribió. Así no cuentan una función del mismo nombre en otro esquema, otra cuyo nombre empieza igual ni la función correcta sobre otra columna.
   ```sql
   WITH Covered AS (
       SELECT p.target_object_id,
              SUM(CASE WHEN p.predicate_type = 0 THEN 1 ELSE 0 END) AS Filters,
              SUM(CASE WHEN p.predicate_type = 1 AND p.operation = 1 THEN 1 ELSE 0 END) AS AfterInsert,
              SUM(CASE WHEN p.predicate_type = 1 AND p.operation = 2 THEN 1 ELSE 0 END) AS AfterUpdate,
              SUM(CASE WHEN p.predicate_type = 1 AND p.operation = 3 THEN 1 ELSE 0 END) AS BeforeUpdate
       FROM sys.security_predicates p
       JOIN sys.security_policies sp ON sp.object_id = p.object_id AND sp.is_enabled = 1
       WHERE p.predicate_definition = N'([Security].[fn_TenantPredicate]([TenantId]))'
       GROUP BY p.target_object_id)
   SELECT s.name AS SchemaName, t.name AS TableName
   FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id
   JOIN sys.columns c ON c.object_id = t.object_id AND c.name = N'TenantId'
   LEFT JOIN Covered cv ON cv.target_object_id = t.object_id
   WHERE s.name NOT IN (N'plat', N'identity', N'outbox', N'hangfire', N'Security', N'retention')
     AND t.is_ms_shipped = 0
     AND (cv.target_object_id IS NULL OR cv.Filters < 1
          OR (t.temporal_type <> 1 AND t.ledger_type <> 1
              AND (cv.AfterInsert < 1 OR cv.AfterUpdate < 1 OR cv.BeforeUpdate < 1)));   -- debe devolver 0 filas
   ```
2. **Aislamiento**: con contexto de A, `SELECT` de filas de B → 0; `INSERT` con `TenantId` de B → error 33504; `UPDATE … SET TenantId = B` → 33504; sin contexto → 0 filas en todas las tablas de negocio (prueba parametrizada por tabla).
3. **Contexto de solo lectura**: un segundo `sp_set_session_context` en la misma conexión falla.
4. **Pool**: tras devolver la conexión al pool y reabrirla con otro tenant, el interceptor fija el nuevo valor (`sp_reset_connection` limpió el anterior).
5. **Permisos**: `fn_my_permissions` de cada principal no incluye `ALTER ANY SECURITY POLICY` ni DDL.
6. **Suite generada desde el OpenAPI** (07 §2.4): IDs de B con token de A → 404.
7. **Lista de exentas cerrada**: una consulta de `sys.columns` sobre los esquemas exentos con columna `TenantId` debe devolver exactamente las tablas listadas en §4.2 (una tabla nueva con `TenantId` en `plat`, `identity` u `outbox` rompe la prueba hasta justificarse aquí).

---

## 5. Append-only e integridad

### 5.1 Clasificación de tablas

`db/security/table-classes.json` clasifica **cada** tabla; el DbMigrator genera permisos y triggers a partir de él y una prueba falla si una tabla no está clasificada.

| Clase | Tablas | Permisos de `jornada_app_role` (api + worker) |
|---|---|---|
| **AppendOnly** | `time.Punch`, `time.PunchAttempt`, `time.PunchAnnotation`, `time.RiskSignal`, `time.PunchStatusChange`, `time.PunchCorrectionEvent`, `time.PunchCorrectionOperationOutcome`, `att.TimesheetAcknowledgement`, `att.TimesheetObjectionCaseLink`, `att.PayPeriodClose`, `att.AttendanceEvent`, `req.RequestEvent`, `req.VacationLedgerEntry`, `req.ApprovalEscalation`, `compl.AgreementAcceptance`, `compl.ConsentEvent`, `compl.DpaAcceptance`, `compl.AuditEntry`, `compl.ArcoRequestEvent`, `compl.PurgeLogEntry`, `integ.LedgerEntry`, `integ.DailyMerkleRoot`, `rep.DailyEmployeeFactSnapshot`, `rep.WeeklyEmployeeFactSnapshot` | `SELECT, INSERT`; `DENY UPDATE, DELETE`; trigger `INSTEAD OF UPDATE, DELETE`. Las de vida limitada (`time.RiskSignal` 1 año, `compl.AuditEntry` y `compl.PurgeLogEntry` 5 años) admiten además el modo `Jornada.PurgeMode = 'Retention'` (§5.2). Todo `DELETE` llega solo desde un procedimiento firmado de `retention` (§8), llamado por `jornada_retention_role`: el rol no tiene `DELETE` directo sobre estas tablas |
| **ContentImmutable** | `time.PunchCorrection` (mutables: `Status`, `StatusChangedAtUtc`, `ResponseDueAtUtc`, `AppliedAtUtc`, `CreatedPunchId`), `org.GeofenceVersion` (`ValidToUtc`), `sched.WorkScheduleVersion` (`ValidTo`), `compl.TimeRecordingAgreementVersion` publicada (`Status`), `att.Timesheet` (`Status`, `SupersededById`, `UpdatedAtUtc`, `UpdatedByUserId`; `DeliveredAtUtc` y `ResponseDueAtUtc` se fijan al insertar, `SUPUESTO` y PA-028-9 en ENT-Timesheet), `att.TimesheetObjectionCase` (`Status`, `AssignedToUserId`, `ResolvedAtUtc`, `ResolutionCode`, `UpdatedAtUtc`, `UpdatedByUserId`), `att.TimesheetObjectionCaseOperation` (`Status`, `CorrectionId`, `OutcomeCode`, `CompletedAtUtc`, `ReferencePropagatedAtUtc`, `UpdatedAtUtc`, `UpdatedByUserId`) | `SELECT, INSERT`, `UPDATE (columnas listadas)`; sin `DELETE`; trigger `AFTER UPDATE` que rechaza cambios fuera de la lista |
| **Suppressible** | `time.PunchLocation`, `time.PunchNetwork`, `time.PunchEvidence`, `time.PunchNote`, `att.AttendanceNote`, `req.RequestNote`, `compl.AuditEntryNetwork`, `time.EmployeePunchState` | App: `SELECT, INSERT` (+ `UPDATE` de estado de carga en `PunchEvidence`). La supresión (`UPDATE`/`DELETE`) la hace solo `jornada_retention_role`, y su objetivo es hacerla mediante los procedimientos firmados de `retention` (§8): D56 exige procedimientos firmados, ejecución limitada y ausencia de DML directo, y prevalece sobre la excepción de DML directo que esta fila daba al rol (resolución del dueño del 19-dic-2026). **Diferencia transitoria:** el generador de permisos aún concede al rol `SELECT, UPDATE, DELETE` directos sobre estas tablas, hasta migrar consumidores y permisos de forma coordinada (§8) |
| **Projection** | `time.PunchView`, `att.*` restantes, `req.VacationBalance`, `rep.*`, `compl.EmployeeAgreementStatus` | DML completo (reconstruibles) |
| **Mutable** | Configuración y solicitudes | DML completo; borrado lógico prohibido (se usa `Status`) |

Sin `GRANT` a nivel de esquema para `UPDATE`/`DELETE`: se otorgan tabla por tabla desde el manifiesto (un `DENY` de tabla no prevalece sobre un `GRANT` de columna en SQL Server, así que nunca se combinan).

### 5.2 Trigger de protección (plantilla generada)

```sql
CREATE OR ALTER TRIGGER [time].[TR_Punch_AppendOnly] ON [time].[Punch]
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    -- Única excepción: purga de tenant o archivado verificado, por el rol de retención y con bandera de sesión.
    -- El generador agrega 'Retention' solo en las tablas AppendOnly de vida limitada (RiskSignal, AuditEntry, PurgeLogEntry; §5.1).
    IF IS_MEMBER(N'jornada_retention_role') = 1
       AND CAST(SESSION_CONTEXT(N'Jornada.PurgeMode') AS varchar(16)) IN ('TenantPurge', 'Archive')
       AND NOT EXISTS (SELECT 1 FROM inserted)          -- solo DELETE, nunca UPDATE
    BEGIN
        DELETE p FROM [time].[Punch] AS p JOIN deleted AS d ON d.Id = p.Id;  -- no re-dispara el INSTEAD OF
        RETURN;
    END;
    THROW 51000, N'time.Punch es append-only: UPDATE y DELETE están prohibidos (05 §5.2).', 1;
END;
```

Además: **auditoría de Azure SQL** (`SCHEMA_OBJECT_ACCESS_GROUP` filtrada a UPDATE/DELETE sobre estas tablas) hacia Log Analytics con alerta inmediata (SEC-005); `VerifyIntegrityJob` y `jornada-verify` detectan cualquier alteración que eluda lo anterior (RNF-026).

### 5.3 Registro encadenado: forma canónica

Especificación `jornada-ledger/v1` (05 §5.3): `entryHash = SHA-256(prevHash ‖ UTF-8(JCS(entry)))`; génesis `SHA-256("jornada-ledger/v1|genesis|" + tenantId + "|" + employeeId)`. Sobre común: `{"v":1,"tenant","employer","employee","seq","type","source","recordedAt","body"}`. `CanonicalBytes` guarda exactamente los bytes hasheados. Campos de `body` por tipo (nunca datos personales en claro; texto libre, coordenadas e IP solo como compromisos):

| `type` | Campos de `body` |
|---|---|
| `PunchRecorded` | `punchType`, `breakType`, `segmentKind`, `channel`, `clientPunchId`, `deviceId`, `kioskId`, `deviceSeq`, `occurredAt` (hora confiable), `occurredAtSource`, `deviceWallClock`, `receivedAt`, `offline`, `referenceTz`, `captureTz`, `workMode`, `methods`, `geofence {result, distanceM, geofenceVersion}`, `qr {result, kioskId, window}`, `ipCheck {result, rangeId}`, `selfieSha256`, `locationCommitment`, `commentCommitment`, `ipCommitment`, `signals`, `status`, `envelopeSha256`, `deviceSignature`, `correctionId` |
| `PunchAttemptRecorded` | `clientPunchId`, `punchType`, `channel`, `occurredAt`, `reason`, `envelopeSha256` |
| `PunchStatusChanged` | `punchId`, `from`, `to`, `reason`, `referenceId`, `noteCommitment` |
| `PunchSignalAdded` | `punchId`, `signal`, `severity`, `detector` |
| `PunchAnnotationAdded` | `punchId`, `annotationId`, `noteCommitment` |
| `CorrectionProposed` | `correctionId`, `kind`, `targetPunchId`, `proposed {punchType, occurredAt, workdayDate}`, `reasonCode`, `reasonCommitment`, `origin`, `proposedBy`, `parentCorrectionId`, `contentSha256` |
| `CorrectionResponded` | `correctionId`, `event` (`Accepted`, `Rejected`, `ApprovedAsIs`, `ApprovedWithChanges`, `CounterProposed`, `NoResponse`, `Withdrawn`), `actorRole`, `actor`, `contentSha256`, `deviceId`, `ipCommitment`, `reauthAt`, `noteCommitment` |
| `CorrectionResolved` | `correctionId`, `resolution` (`EmployerResolved`), `resolvedBy`, `justificationCommitment`, `evidenceSha256`, `appliedPunchId` |
| `TimesheetAcknowledged` | `timesheetId`, `weekStart`, `version`, `response`, `contentSha256`, `objectedDates`, `deviceId` |
| `AgreementAccepted` | `agreementVersionId`, `action`, `channel`, `contentSha256`, `evidenceSha256`, `deviceId`, `ipCommitment` |
| `ConsentRecorded` | `purpose`, `action`, `noticeVersionId`, `contentSha256` |

Los IDs de usuario (`actor`, `proposedBy`) son UUID seudónimos globales. El orden de inserción, el bloqueo de `ChainHead` y la unicidad `(TenantId, EmployeeId, Seq)` siguen 05 §5.5. Los cortes de exportación se hacen en una transacción `SNAPSHOT` leyendo `ChainHead.LastSeq` de cada trabajador incluido.

### 5.4 Supresión LFPDPPP y cadena (ADR-004, 05 §5.8)

| Dato | Dónde vive | En la cadena | Supresión |
|---|---|---|---|
| Nombre, contacto, CURP/RFC/NSS, foto | `org.Employee`, `rep.EmployeeDim`, `identity.User` | No (solo `employeeId`) | Disociación al vencer R-LAB |
| Coordenadas + sal + distancia a 10 m | `time.PunchLocation` | `locationCommitment`; resultado y distancia a 100 m (D34) | `DELETE` a 90 días (D34) salvo disputa, revisión abierta o legal hold; al borrar la sal el compromiso es irreversible |
| Selfie | Blob `selfies` + `time.PunchEvidence` | `selfieSha256` | Borrado del blob y de la CEK a 90 días (D27) |
| IP / *user-agent* | `time.PunchNetwork`, `compl.AuditEntryNetwork` | `ipCommitment` | 1 año |
| Texto libre | `*.…Note` | `…Commitment` | Con la disociación (o antes, por ARCO procedente) |
| Señales | `time.RiskSignal` | `PunchSignalAdded` | 1 año, salvo que sustenten revisión o corrección |
| Todo el tenant | Todas las tablas y blobs | — | `retention.usp_PurgeTenant` + destrucción de la KEK (crypto-shredding, PRV-027) |

La cadena queda verificable tras cualquier supresión: lo que se borra son datos de tablas suprimibles o el vínculo persona ↔ `employeeId`; las hojas WORM contienen solo UUID seudónimos y hashes (declarado en el aviso de privacidad como dato disociado).

---

## 6. Cifrado

- **Sin Always Encrypted** (05 §5.8, ADR-004): no cubre blobs, impide crypto-shredding por tenant y choca con EF Core. Todo el cifrado de columnas es **de sobre en la aplicación** (`IFieldEncryptor`, llamadas explícitas, sin convertidores implícitos), además de TDE (por defecto, incluye respaldos) y SSE en Storage.

| Tabla.columna | Contenido | Búsqueda |
|---|---|---|
| `org.Employee.CurpCipher` / `RfcCipher` / `NssCipher` | Identificadores oficiales (SEC-034) | Índice ciego `…BlindIndex` |
| `org.Employee.ProfilePhotoBlobPath` (blob) | Foto de perfil | — |
| `time.PunchLocation.CoordinatesCipher` | Coordenadas precisas y precisión | — |
| `sched.TeleworkLocation.AddressCipher` / `GeofenceCipher` | Domicilio de teletrabajo | — |
| `req.MedicalLeave.FolioCipher` | Folio de incapacidad (salud) | `FolioBlindIndex` (unicidad por tenant) |
| `org.Kiosk.QrSecretCipher` | `K_kiosk` (ADR-006) | — |
| `time.PunchEvidence` (blob + `CekWrapped`) | Selfie | — |
| `compl.Attachment` (blob + `CekWrapped`) | Certificados, justificantes, escaneos | — |
| Fase 2: referencia biométrica | Foto de referencia facial | — |

- **Jerarquía de llaves:** KEK por tenant (Key Vault, RSA 3072, `wrapKey`/`unwrapKey`) → DEK por (tenant, año) en `compl.TenantDataKey` → AES-256-GCM por valor. Formato del valor cifrado: `0x01 ‖ keyYear(2) ‖ keyVersion(2) ‖ nonce(12) ‖ ciphertext ‖ tag(16)`; AAD = `tenantId|esquema.tabla|columna|rowId`. Blobs: CEK aleatoria por objeto envuelta con la DEK (metadato del blob y columna `CekWrapped`).
- **Índices ciegos:** `HMAC-SHA256(K_idx, valorNormalizado)` con `K_idx = HKDF(DEK_índice_del_tenant, "blind-index|" + columna)`; la DEK de índice se guarda en `TenantDataKey` con `KeyYear = 0` (no rota con el año para no invalidar búsquedas; rotarla exige recalcular los índices en lote).
- **Rotación:** anual de KEK (re-envolver DEK, sin recifrar datos); nueva DEK cada año calendario; los datos viejos se leen con su `KeyVersion`.
- **Crypto-shredding:** en la baja del tenant, tras `usp_PurgeTenant`, se programa la eliminación de la KEK (vence la *purge protection*) y `plat.Tenant.KekStatus = Destroyed`; columnas cifradas y blobs quedan ilegibles también en respaldos.
- **Identidad:** secretos TOTP y llaves de Data Protection de `Jornada.Identity` protegidos con una llave de Key Vault de plataforma (no por tenant: el usuario es global).

---

## 7. Volumen, particionamiento y archivado

### 7.1 Estimación a 3 años (fin de 2029)

Supuestos (02 §9, 05 §20): ~600 M marcajes acumulados; 1.05 M marcajes/día en el año 3; 4 marcajes por trabajador-día (~150 M trabajador-días con actividad); 60 % de marcajes con GPS, 20 % con selfie, 10 % web; 1 % de marcajes corregidos; 10 % revisados.

| Tabla | Filas (acumuladas o en régimen) | KB/fila con índices | Tamaño aprox. |
|---|---|---|---|
| `time.Punch` | 600 M | 0.75 | 450 GB |
| `integ.LedgerEntry` | 690 M (1.15 por marcaje) | 0.7–0.95 (PAGE) | 480–650 GB |
| `time.PunchView` | 600 M | 0.15 | 90 GB |
| `time.RiskSignal` | 180 M | 0.2 | 36 GB |
| `time.PunchStatusChange` | 60 M | 0.25 | 15 GB |
| `time.PunchLocation` | ~57 M en régimen (90 días) | 0.35 | 20 GB |
| `time.PunchNetwork` | ~38 M en régimen (1 año) | 0.15 | 6 GB |
| `time.PunchEvidence` | ~19 M en régimen (90 días) | 0.2 | 4 GB (+ ~2.3 TB en Blob) |
| `time.PunchCorrection` + eventos | 6 M + 15 M | 0.4 | 8 GB |
| `att.WorkdayRecord` | 150 M | 1.1 | 165 GB |
| `att.WorkweekRecord`, `Incident`, `MissingPunch`, `UnjustifiedAbsence` | ~65 M | 0.3 | 20 GB |
| `att.Timesheet` + `TimesheetAcknowledgement` | 19 M + 19 M | 2.0 / 0.3 | 44 GB |
| `rep.DailyEmployeeFact` (denso, ~130 columnas de 04 §2.2) | 130 M | 0.45 (rowstore + columnstore) | 60 GB |
| Otros `rep.*` (semanal, casos, señales, `PeriodUnitFact`, snapshots) | ~90 M | 0.25 | 22 GB |
| `req.*` (solicitudes, eventos, pasos, ausencias) | ~90 M | 0.3 | 27 GB |
| `notif.Notification` (90 días) | ~14 M | 0.5 | 7 GB |
| `compl.AuditEntry` | 50 M | 0.6 | 30 GB |
| `outbox.OutboxMessage` (7 días) | ~11 M | 0.4 | 5 GB |
| **Total** | | | **≈ 1.5–1.65 TB** (año 1: ≈ 0.13–0.26 TB) |

Implicación con D23: el año 1 cabe en General Purpose de 2–4 vCores (1 TB); el año 3 requiere ≥ 6 vCores (1.5 TB) y activa el disparador de migración a Hyperscale de ADR-019 §5 (70 % del máximo razonable), salvo que el archivado (§7.3) mantenga el volumen caliente por debajo.

### 7.2 Particionamiento

- **No se particiona en el MVP.** La primera migración de `Jornada.DbMigrator` crea `pf_MonthlyUtc` (`RANGE RIGHT` sobre `datetime2(3)`, fronteras mensuales 2026-11 → 2030-12, ampliadas por un job anual) y `ps_MonthlyUtc` (`ALL TO ([PRIMARY])`, único filegroup en Azure SQL Database).
- **Candidatas** si las mediciones del año 2 lo justifican (mantenimiento de índices por partición, eliminación de segmentos): `time.Punch` y `time.RiskSignal` por `TrustedOccurredAtUtc`/`RecordedAtUtc`, `integ.LedgerEntry` por `RecordedAtUtc`, `compl.AuditEntry` por `OccurredAtUtc`, `rep.DailyEmployeeFact` por `WorkdayDate`.
- **Restricción conocida:** los índices únicos globales (`UQ (TenantId, ClientPunchId)`, PK `Id`) no contienen la columna de partición y quedarían **no alineados**, lo que impide `SWITCH`/`TRUNCATE … WITH (PARTITIONS)`. Se acepta: el archivado no depende de `SWITCH` sino de borrado por lotes verificado (§7.3), y la idempotencia exige unicidad global.
- **Columnstore:** no agrupado en `rep.DailyEmployeeFact` y `rep.WeeklyEmployeeFact` (compatibles con RLS). Ninguno en tablas de la ruta caliente.

### 7.3 Archivado frío (RNF-031)

- Candidatos: registros de trabajadores en estado **bloqueado** (más de 1 año después de la baja, R-LAB) y, si hace falta, marcajes de más de 3 años de trabajadores activos.
- `ArchiveJob` (cola `maintenance`, por tenant): escribe Parquet por tenant-año (`archive/{tenantId}/{yyyy}/punches.parquet`, `workdays.parquet`, `ledger/{employeeId}.jsonl.gz`) con manifiesto SHA-256 en Blob ZRS (cool), **verifica** recalculando la cadena contra los anclajes WORM y solo entonces `retention.usp_ArchiveEmployeeRecords` borra en lotes de 5,000 filas con `Jornada.PurgeMode = 'Archive'`. `ChainHead` permanece; las exportaciones leen del archivo (≤ 60 s por trabajador-año).

### 7.4 Picos de marcaje

Escrituras por marcaje en línea: `Punch`, `PunchView`, `EmployeePunchState`, `LedgerEntry`, `ChainHead` (update), `OutboxMessage`, más 0–1 de `PunchLocation`/`PunchNetwork`/`PunchEvidence` y 0–2 `RiskSignal`. Todas con clave agrupada que reparte la inserción por trabajador o por tiempo con `OPTIMIZE_FOR_SEQUENTIAL_KEY`; `FILLFACTOR = 90` en índices agrupados por `(TenantId, EmployeeId, …)`. Lotes de sincronización: una transacción por lote con *batching* de EF Core (un viaje por tabla).

---

## 8. Retención y purga

`RetentionJob` (03:00 `America/Mexico_City`, uno por tenant, 05 §9.2) ejecuta un `IRetentionHandler` por módulo y almacén, registra `compl.RetentionRun` y una `compl.PurgeLogEntry` por categoría y acción, y **consulta legal hold antes de cada supresión** (`HeldSkipped`). Los plazos salen de `compl.RetentionPolicy` (defaults abajo; nunca menores al mínimo legal parametrizado).

| Categoría | Entidades | Default | Acción final |
|---|---|---|---|
| Registro de jornada (R-LAB, D17) | `Punch`, `PunchAttempt`, `PunchAnnotation`, `PunchStatusChange`, `PunchCorrection*`, `LedgerEntry`, `WorkdayRecord`, `Timesheet*`, `AgreementAcceptance`, `ConsentEvent` | Activo en la relación + 1 año tras la baja; **bloqueado** hasta 5 años tras la baja | Disociación: borrar DP de `Employee`/`EmployeeDim`/notas; las filas seudónimas quedan (o se archivan) |
| Solicitudes e incidencias | `req.*`, `att.Incident`, `att.*Notice`, `Justification`, `notif.MissingPunchEscalationNotice` (D59) | Igual que R-LAB | Disociación (notas borradas) |
| Incapacidades | `MedicalLeave`, `Attachment(Health)` | R-LAB | Al bloquear: borrado del adjunto; se conservan folio cifrado y fechas hasta la disociación |
| Coordenadas precisas | `PunchLocation` | **90 días (30–180, D34)** | `DELETE`; se conservan en `Punch` resultado, centro, distancia a 100 m y municipio; se extiende con disputa, revisión abierta o legal hold |
| Selfies | `PunchEvidence` + blob | **90 días (30–180, D27)** | Borrado de blob y CEK; se extiende con disputa, revisión abierta o legal hold |
| IP | `PunchNetwork`, `AuditEntryNetwork`, `RejectedSubmission` | 1 año | `DELETE` |
| Señales | `RiskSignal` | 1 año (si no sustentan revisión o corrección) | Disociación |
| Dispositivos | `EmployeeDevice` | Vida + 1 año | Anonimizar columnas técnicas |
| Cuenta | `identity.User`, `DeviceToken`, `KioskCredential` | Cuenta + 90 días | Borrado |
| Notificaciones | `Notification`, `NotificationDelivery` (no incluye `MissingPunchEscalationNotice`, que es R-LAB) | 90 días | `DELETE` |
| Bitácora | `AuditEntry` | 5 años | `retention.usp_PurgeAuditOlderThan` (conserva la cabeza anclada) |
| Operativas | `OutboxMessage`/`InboxMessage` 7 días; `IdempotencyRecord` 24 h; `ImportJobRow` 30 días; exportaciones (blobs) 7 días; `MissingPunchReconciliation` mientras viva el tenant (sin datos personales) | — | `DELETE` |
| Tenant dado de baja | Todo | Exportación completa disponible **30 días**; supresión a más tardar a los **90 días** de la terminación, salvo instrucción escrita del cliente de conservar (RF-PLT-005, PRV-027) | `retention.usp_PurgeTenant` + crypto-shredding + constancia (las copias PITR expiran ≤ 35 días después) |

- **Bloqueo** (PRV-024): `org.Employee.DataLifecycleState = 'Blocked'` → la API solo permite lectura a `Auditor` y a RH con permiso `BlockedData.Read`, siempre con bitácora.
- **Legal hold** (D28): `compl.LegalHold` activo para el trabajador, centro, razón social o periodo suspende toda supresión y archivado del alcance.
- **Procedimientos** (`retention`, `EXECUTE AS OWNER` prohibido): `usp_DissociateEmployee(@TenantId, @EmployeeId)`, `usp_ArchiveEmployeeRecords`, `usp_PurgeAuditOlderThan`, `usp_PurgeTenant`, más los de supresión de las tablas Suppressible y los del acceso de la tubería de datos personales (abajo). Cada uno valida `SESSION_CONTEXT('TenantId') = @TenantId`. Los que suprimen o archivan, además, fijan `Jornada.PurgeMode`, escriben `PurgeLogEntry` y registran `AuditEntry`.
  - **Dueño del esquema** (resolución del dueño del 17-dic-2026 en el PR #48; `registro-de-aprobaciones.md` §3): el esquema `retention` y sus procedimientos son de `jornada_retention_owner`, un usuario dedicado `WITHOUT LOGIN`, distinto de `dbo`, del dueño de las tablas de negocio y de las identidades de ejecución (`jornada_api`, `jornada_identity`, `jornada_worker`, `jornada_retention`, `jornada_reader`) y de despliegue (`jornada_migrator`) de 05 §4.4. No pertenece a ningún rol y ningún principal de ejecución recibe `IMPERSONATE` sobre él. Sustituye la propiedad por `jornada_retention_role`: el dueño de un esquema puede conceder `EXECUTE` sobre sus procedimientos y alterarlos, y con el rol como dueño no se cumplían TST-119 (c) y (d).
  - **Permisos de `jornada_retention_role`:** solo `EXECUTE`, concedido procedimiento por procedimiento sobre los autorizados (nunca sobre el esquema), sin `WITH GRANT OPTION` (no delega la ejecución), sin `ALTER`, `CONTROL`, `TAKE OWNERSHIP` ni `IMPERSONATE` sobre el esquema, sus procedimientos o su dueño, y sin DML general ni acceso directo a tablas.
  - **D56 prevalece** (resolución técnica del dueño del 19-dic-2026 en el PR #48; `registro-de-aprobaciones.md` §3): D56 exige procedimientos firmados, ejecución limitada y ausencia de DML directo. Esa exigencia prevalece sobre la excepción que 05 §4.4 y §5.1 daban a este rol: el DML directo de supresión en las tablas Suppressible. El objetivo es que toda supresión, también la de las Suppressible, pase por procedimientos firmados de `retention`. El acceso de la tubería de datos personales (`PA-021-19`) tampoco se concede directo (abajo).
  - **Diferencia transitoria con el código:** en `main`, `PermissionScriptBuilder` (`src/Hosts/Jornada.DbMigrator/PermissionScriptBuilder.cs`, caso `Suppressible`) todavía concede a `jornada_retention_role` `SELECT`, `UPDATE` y `DELETE` directos sobre cada tabla que `db/security/table-classes.json` clasifica como Suppressible. Esa diferencia queda documentada aquí hasta que consumidores (los *handlers* que hoy suprimen con DML directo) y permisos migren de forma coordinada. Mientras dure, es la única concesión del rol fuera de `EXECUTE` y no se extiende a otras tablas. Se prueba con el rol real antes de habilitar la ejecución definitiva (TST-119). **Habilitación de purgas reales** (resolución del dueño del 22-dic-2026 en el PR #48): no se habilitan purgas reales con el rol mientras conserve DML directo sobre las Suppressible. Antes se migran consumidores y permisos, se retiran las concesiones residuales y se verifican con el rol real las firmas, el legal hold y las pruebas; que TST-119 pase con la concesión directa no basta (D56, «sin DML directo»). Mientras tanto se permite preparar el *host* deshabilitado y hacer simulacros aislados con datos sintéticos. La transición no acredita el piloto ni sustituye TST-073, TST-098 ni TST-119. La resolución documental de este PR no es la habilitación operativa: esta la da el cumplimiento de esas condiciones en los PR de código de BLK-F1-033.
  - **Permisos por firma de módulo** (decisión del dueño del 29-nov-2026, ratificada en su resolución delegada del 12-dic-2026 sobre el PR #48 y conservada en sus resoluciones del 17, del 19 y del 22-dic-2026; `registro-de-aprobaciones.md` §3): como el dueño de los procedimientos (`jornada_retention_owner`) y el de las tablas (`dbo`) son distintos, la cadena de propiedad se rompe y un procedimiento sin firma no alcanza las tablas de negocio. Por eso cada procedimiento se firma (`ADD SIGNATURE … BY CERTIFICATE`) con su propio certificado, o con uno compartido por un conjunto estrictamente acotado de procedimientos, cuyo usuario recibe solo los permisos que esos procedimientos necesitan. La firma de cada procedimiento aporta solo los permisos que ese procedimiento requiere (19-dic-2026). **Certificado compartido** (resolución del dueño del 22-dic-2026): se admite únicamente entre procedimientos con permisos efectivos idénticos por objeto y operación, la misma finalidad, el mismo ámbito de confianza y el mismo ciclo de rotación; si divergen, se separan los certificados antes de ampliar privilegios. El inventario procedimiento–certificado–permisos se documenta en ADR-IMP-015 (`docs/adr/`) y el DbMigrator lo comprueba (§9.1). La firma agrega permisos, pero no cambia el usuario ni el contexto de la sesión: RLS sigue filtrando por el tenant de la sesión, y ningún procedimiento la evade (sin `EXECUTE AS OWNER`, sin tocar la política y sin principales exentos). Cambiar un procedimiento invalida su firma: el despliegue vuelve a firmarlo y el DbMigrator verifica las firmas después de la última modificación de módulos (condición 2, §9.1). La clave privada vive en Key Vault o se desecha tras firmar. El trigger append-only sigue decidiendo dentro del procedimiento firmado: `IS_MEMBER` evalúa a quien llama.
  - **Acceso de la tubería de datos personales** (`PA-021-19` de BLK-F1-021, `docs/development/blk-f1-021-notificaciones.md`; resoluciones del dueño del 17-dic-2026 y del 19-dic-2026): sin este acceso, bajo `jornada_retention_role` la supresión de una solicitud ARCO que nombra a un trabajador falla cerrada con el error 229 al resolver su cuenta, y la tubería (D56) tampoco lee la corrida, la solicitud ni el legal hold, ni escribe su bitácora. La resolución del 19-dic-2026 sustituye el acceso directo que daba la del 17-dic-2026 (`SELECT` de columnas de `identity.TenantMembership`, `SELECT` de `compl.RetentionRun`, `compl.ArcoRequest` y `compl.LegalHold`, e `INSERT` en `compl.PurgeLogEntry`): todo ese acceso pasa por procedimientos firmados de `retention`. El rol no recibe `SELECT`, `INSERT`, `UPDATE` ni `DELETE` directos sobre ninguno de estos objetos, ni `INSERT` general, ni acceso a tablas completas.
    - **Objetos y operaciones** (las de `PersonalDataPipeline` y `LegalHoldQueries` en `main` al 19-dic-2026):
      - `identity.TenantMembership`: la cuenta del trabajador (lectura).
      - `compl.RetentionRun`: la corrida (lectura) y el registro de cada medida en `SummaryJson` (escritura).
      - `compl.ArcoRequest` y `compl.ArcoResolution`: la solicitud y su resolución autorizada (lectura).
      - `compl.ArcoCommandRun`: lo ya ejecutado (lectura, para la idempotencia) y la ejecución (escritura).
      - `compl.LegalHold` y `compl.LegalHoldCategory`: los holds vigentes y sus categorías (lectura, para `IsHeld()`, D28).
      - `compl.PurgeLogEntry`: la bitácora de purga (escritura).
    - **Escrituras:** las de `ArcoCommandRun` y `PurgeLogEntry`, y la de `SummaryJson` de la corrida, las hace un procedimiento firmado dentro de la transacción de la operación, la misma que guarda el candado de los holds del tenant: si la operación se revierte, se revierten con ella. El usuario del certificado recibe solo la operación que su procedimiento hace sobre la tabla que escribe (`INSERT` en `ArcoCommandRun` o en `PurgeLogEntry`; `UPDATE` de `SummaryJson` en la corrida), más el `SELECT` de las columnas que el procedimiento lee para localizar la fila o comprobar la idempotencia (por ejemplo `Id`, `TenantId` o `Status`), porque SQL Server lo exige a un `UPDATE` con `WHERE` y no hay cadena de propiedad entre el dueño del procedimiento y el de la tabla; el rol, ninguna. Ese conjunto es el que comparan TST-119 (h) y el paso de firmas del DbMigrator (§9.1). El procedimiento escribe solo las filas de la operación que lo llama, en el tenant de la sesión. `ArcoCommandRun` y `PurgeLogEntry` siguen append-only (§5.1).
    - **Se conservan** la idempotencia (una medida ya ejecutada no se repite: `ArcoCommandRun` por solicitud, medida y categoría; el resumen de la corrida por categoría y medida), la comprobación de la resolución autorizada (su SHA-256 y que ordene la medida para la categoría) y el legal hold (`IsHeld()`, D28, con el candado del tenant). Las tablas de `compl` siguen bajo RLS.
    - **`identity.TenantMembership` no tiene RLS** (§4.2). Su procedimiento exige un contexto de tenant válido, fijado por el *host* autorizado (`SESSION_CONTEXT(N'TenantId')` no nulo y de solo lectura, 05 §4.3). Lo coteja con el tenant de la operación (`@TenantId`) y filtra por él en SQL. Sin contexto, o con un contexto distinto del tenant de la operación, falla sin devolver filas. Devuelve solo las columnas que la tubería usa (`TenantId`, `EmployeeId`, `UserId`). **La firma por sí sola no aísla filas:** da al procedimiento la lectura de la tabla de todos los tenants, y el aislamiento lo ponen esa comprobación y ese filtro.
    - **Otros objetos** (confirmados por el dueño el 22-dic-2026 en el PR #48): la misma lectura de `main` encontró que, bajo el rol, la tubería también escribe la bitácora de auditoría (`compl.AuditEntry`, `compl.AuditEntryNetwork` y la cabeza `integ.AuditChainHead` de `jornada-audit/v1`) y, para `IsHeld()`, lee las adscripciones del trabajador en `org` (`IOrganizationQueries.GetEmployeePlacementsAsync`). Tampoco reciben concesión directa ni ningún permiso general: van por procedimientos firmados, como la actualización de `SummaryJson` de la corrida.
      - **Adscripciones:** el procedimiento lee solo las adscripciones estrictamente necesarias para `IsHeld()`.
      - **Bitácora:** el hash de `jornada-audit/v1` se sigue calculando en C# (ADR-IMP-003, ADR-IMP-004). La lectura de la cabeza con su control de concurrencia, la escritura de la entrada (y de su `AuditEntryNetwork`) y el avance de la cadena quedan en la misma transacción, como hoy en `AuditChain` (`UPDLOCK, ROWLOCK, HOLDLOCK` sobre la cabeza del tenant).
      - Los procedimientos validan el tenant y el alcance (condición 1). Se prueban carreras, reversión y acceso cruzado (TST-119 (k)).
      - En `main`, la bitácora y las adscripciones todavía se escriben y se leen con el DML de EF Core, sin procedimiento firmado; los procedimientos llegan con los PR de código de BLK-F1-033 (10).
    - Otro objeto que la tubería necesite entra igual, con su prueba de permisos (TST-119 (h)), y se agrega a esta lista en un PR de documentación.
  - **Condiciones del mecanismo** (resolución delegada del 12-dic-2026; la verificación de la firma, del 17-dic-2026; su paso en el DbMigrator, del 19-dic-2026; el inventario de certificados y las pruebas de la bitácora, del 22-dic-2026):
    1. Cada procedimiento valida el tenant y el alcance de la operación. Los que suprimen o archivan, además, consultan legal hold (`IsHeld()`, D28) antes de hacerlo, exigen la autorización de la operación (con su folio cuando ejecuta una resolución, D56) y dejan `PurgeLogEntry` y `AuditEntry`; los de lectura y los que escriben la bitácora no dejan una `PurgeLogEntry` de sí mismos. `Jornada.PurgeMode` solo abre el modo de borrado del trigger (§5.2): no es autorización por sí solo.
    2. El despliegue vuelve a firmar cada procedimiento que cambió. Después de la última modificación de módulos y antes de declarar listo el despliegue, el DbMigrator verifica las firmas en un paso propio (§9.1): el firmante esperado, la firma vigente, los permisos efectivos, el inventario procedimiento–certificado–permisos y la ausencia de concesiones residuales. Si no se pueden restablecer y comprobar las firmas, el despliegue se detiene con código de salida distinto de cero, igual que la compuerta de RLS, que falla cerrada (§9.1). La clave privada y la contraseña del certificado nunca se registran en logs, salidas del pipeline, telemetría ni el repositorio.
    3. Pruebas negativas (TST-119), con el rol real (los permisos que le da el despliegue, no los de una ayuda de prueba) y antes de habilitar la ejecución definitiva: el rol no modifica ni borra directamente fuera de las Suppressible (ni en ellas, cuando se retire la diferencia transitoria), no cruza tenants, no delega la ejecución ni modifica procedimientos, no se concede permisos, y no altera la política de RLS ni los triggers; un procedimiento sin firma, o modificado después de firmarse, no alcanza datos privilegiados; el rol no lee `identity.TenantMembership` directo, y su procedimiento falla sin contexto o con otro tenant; los procedimientos de `ArcoCommandRun` y `PurgeLogEntry` no abren un `INSERT` general; y los de la bitácora, de `SummaryJson` y de las adscripciones resisten carreras, reversión y acceso cruzado.
    4. Esta ratificación no acredita los requisitos de ARCO y legal hold de D56 ni la prueba real en staging, que siguen en BLK-F1-033 (TST-073, TST-098), y no habilita purgas reales.

---

## 9. Migraciones y datos semilla

### 9.1 Herramienta y orden (ADR-016)

- **EF Core Migrations** por módulo, un `DbContext` por esquema (`HasDefaultSchema`, `MigrationsHistoryTable("__EFMigrationsHistory", schema)`), más los scripts idempotentes de `db/security/` (RLS, permisos, triggers, auditoría) y `db/seed/` (catálogos globales).
- `Jornada.DbMigrator` (pipeline, principal `jornada_migrator`): `plat` → `identity` → `org` → `compl` → `sched` → `time` → `att` → `req` → `notif` → `integ` → `rep` → `api`/`outbox` → `db/security/*` (en una transacción) → especificación de auditoría de base (fuera de esa transacción: SQL Server la rechaza dentro de una transacción de usuario, error 574; en Azure SQL Database la configura la IaC) → **gate de cobertura RLS y de clasificación de tablas** (falla cerrado: una tabla sin cubrir o sin clasificar, o un error al evaluarlo, detiene el despliegue con código de salida distinto de cero, antes de las semillas) → `db/seed/*` → **verificación de las firmas de `retention`** (abajo).
- **Verificación de las firmas** (resolución técnica del dueño del 19-dic-2026 en el PR #48; §8 condición 2): es un paso propio del DbMigrator, después de la última modificación de módulos (procedimientos, funciones, triggers y vistas) y antes de declarar listo el despliegue. Comprueba:
  - **Firmante esperado:** cada procedimiento de `retention` está firmado por su certificado autorizado y por ningún otro.
  - **Firma vigente:** la firma corresponde a la definición actual del procedimiento (`sys.crypt_properties`, `IS_OBJECTSIGNED`); un procedimiento alterado después de firmarse, o sin firma, no pasa.
  - **Permisos efectivos:** los del usuario de cada certificado son exactamente los que requieren sus procedimientos, y los de `jornada_retention_role`, exactamente los de §8 (incluida, mientras dure, la diferencia transitoria de las Suppressible).
  - **Inventario** (resolución del dueño del 22-dic-2026): cada procedimiento de `retention`, su certificado y los permisos del usuario del certificado coinciden con el inventario procedimiento–certificado–permisos de ADR-IMP-015. Un certificado que firma procedimientos con permisos efectivos distintos por objeto u operación, o un procedimiento, certificado o permiso fuera del inventario, no pasa.
  - **Sin concesiones residuales:** no queda ningún permiso de un certificado o procedimiento anterior, ninguna concesión de `EXECUTE` sobre un procedimiento de `retention` a un principal distinto de `jornada_retention_role` ni ninguna con `WITH GRANT OPTION`.

  Si no se pueden restablecer y comprobar las firmas, el despliegue se detiene con código de salida distinto de cero, como la compuerta de RLS. TST-119 (g) prueba la alteración, la firma ausente, el intento de delegar permisos y la discrepancia con el inventario.
- **Expand/contract**: solo cambios aditivos compatibles con el código N-1; borrados en versiones posteriores; sin *rollback* de esquema.
- Prohibido `HasData` para catálogos legales (cambian por vigencia): se siembran con `MERGE` idempotente en `db/seed/plat/*.sql` identificado por `ParameterSet.Code`.

### 9.2 Semillas globales (`plat`)

**Parámetros legales** (01 §5; set `LFT-2026-05`, nivel entre paréntesis):

| Clave | 2026 | 2027 | 2028 | 2029 | 2030 → |
|---|---|---|---|---|---|
| `weekly_max_ordinary_hours` (M) | 48 | 46 | 44 | 42 | 40 |
| `overtime_double_weekly_cap_hours` (F) | 9 | 9 | 10 | 11 | 12 |
| `overtime_triple_weekly_cap_hours` (F) | 4 desde 2026-05-01 | 4 | 4 | 4 | 4 |
| `overtime_max_hours_per_day` / `overtime_max_days_per_week` (F) | 3/3 hasta 2026-04-30; 4/4 desde 2026-05-01 | 4/4 | 4/4 | 4/4 | 4/4 |

Sin vigencia anual (vigentes desde su fundamento): `daily_max_hours.day/night/mixed` 8/7/7.5 (M) · `shift_window` (F) · `mixed_night_threshold_hours` 3.5 (F) · `max_total_daily_hours` 12 desde 2026-05-01 (F) · `min_break_continuous_shift_minutes` 30 (M) · `break_counts_if_cannot_leave` (F) · `weekly_rest_days_per_6_worked` 1 (M) · `sunday_premium_min_pct` 25 (M) · `rest_day_work_additional_multiplier` y `holiday_work_additional_multiplier` 2.0 (M) · `emergency_extension_pay_multiplier` 1.0 (M) · `overtime_burden_threshold_weekly_hours` 9 (I) · `minors_*` (F) · `week_start_day` lunes y `week_crossing_rule` `most_favorable` (M) · `vacation_days_by_seniority` tabla art. 76 desde 2023-01-01 (M) · `vacation_min_days_minors_u18` 18 · `vacation_min_continuous_days` 12 · `vacation_grant_window_months` 6 · `vacation_premium_min_pct` 25 · `maternity_*`, `adoption_maternal_leave_weeks`, `paternity_leave_working_days` 5, `lactation_*`, `oncology_leave` · `unjustified_absence_rescission_threshold` · `disciplinary_suspension_max_days` 8 · `worker_fines_allowed` false · `telework_threshold_pct` 40 · `retention_min_labor` (F) · `uma_daily_mxn` 117.31 (2026-02-01 → 2027-01-31, I; se actualiza cada año) · parámetros STPS (S) en `null` salvo `registration_mandatory_from` 2027-01-01 y `registration_min_fields` `["start","end"]`.

**Días de descanso obligatorio art. 74** (`plat.StatutoryHoliday`, 2026–2030; calculados con las reglas de RN-048):

| Año | 1-ene | 1er lun feb | 3er lun mar | 1-may | 16-sep | 3er lun nov | 25-dic | Otros |
|---|---|---|---|---|---|---|---|---|
| 2026 | jue 1 | 2-feb | 16-mar | vie | mié | 16-nov | vie | — |
| 2027 | vie 1 | 1-feb | 15-mar | sáb | jue | 15-nov | sáb | elección federal dom 6-jun (verificar con INE) |
| 2028 | sáb 1 | 7-feb | 20-mar | lun | sáb | 20-nov | lun | elecciones locales por entidad (se cargan al publicarse) |
| 2029 | lun 1 | 5-feb | 19-mar | mar | dom | 19-nov | mar | ídem |
| 2030 | mar 1 | 4-feb | 18-mar | mié | lun | 18-nov | mié | **1-oct (mar)** transmisión del Ejecutivo; elección federal dom 2-jun (verificar) |

**Otros catálogos:** `plat.Role`/`RolePermission` sincronizados desde `PermissionMatrix`; `plat.Municipality` (INEGI); plantilla de autoridad `JORNADA-PROPIA v1` (`authority_export_format = null`, RN-242); plan de prueba y planes S-01 de 02.

### 9.3 Semillas por tenant (aprovisionamiento, no migraciones)

`TenantProvisioningService` (transacción en el alcance del tenant nuevo): tipos de ausencia de sistema de RN-120 (`MedicalLeave.GeneralIllness`, `MedicalLeave.WorkRisk`, `MedicalLeave.Maternity`, `StatutoryLeave.Paternity`, `StatutoryLeave.Adoption`, `StatutoryLeave.Lactation`, `StatutoryLeave.Oncology`, `CivicDuty`, `Commission`, `LeaveRequest.Paid`, `LeaveRequest.Unpaid`, `JustifiedAbsenceUnpaid`, `UnjustifiedAbsence`, `DisciplinarySuspension`, `RelationshipSuspension`, `Vacation`) con `IsSystem = 1`; valores de política de 03 §12.3 a nivel `Tenant` (salvo `Correction.summary_delay_hours`, abajo), más los de reportes de 04 S-08 (`Reports.shortfall_threshold_minutes` 15, `Reports.review_sla_hours` 48 laborables, `Reports.bradford_enabled` false, `Reports.min_cell_size` 5 —10 en salud, licencias y suspensiones, D40—) y `Overtime.alert_headroom_minutes` 120; regla de verificación por defecto por modalidad (02 §4.1); `RetentionPolicy` por defecto (§8); rutas de aprobación de 02 §5.3; DEKs del año y de índice; `integ.AuditChainHead`.

**`Correction.summary_delay_hours`: sin fila se hereda el catálogo** (segunda resolución del dueño del 22-dic-2026; 03 RN-169). Para un trabajador sin fila vigente ni excepción aplicable en `org.PolicyValue` (ningún nivel de RN-220 define la clave en la fecha), la espera es la del catálogo: **6 h desde la vigencia del cambio**. No se fabrica una fila, ni histórica ni nueva, para un tenant que no la tiene. `SUPUESTO:` el aprovisionamiento ya no siembra esta clave, así que un tenant nuevo hereda las 6 h del catálogo y una semilla no se vuelve a confundir con una decisión; el catálogo guarda la vigencia de su valor por defecto (24 h hasta el día anterior a la vigencia del cambio, 6 h desde ella), para que la espera de una semana antigua se resuelva con el valor de entonces (RN-222). Las filas existentes:
- **solo** se migra la semilla de 24 h **demostrablemente intacta**. `SUPUESTO:` lo es la fila de alcance `Tenant` que el registro del aprovisionamiento identifica como creada por `TenantProvisioningService` con 24, que es la única versión de la clave en ese alcance (con el `ValidFrom` del alta y sin `ValidTo`) y sin ningún cambio posterior de la clave en la bitácora (tampoco uno que la regresó a 24). La migración la cierra con `ValidTo` = la vigencia del cambio (`[valid_from, valid_to)`, RN-222) sin tocar `ValueJson`, `ValidFrom` ni `ChangeReason`, y desde ahí el trabajador hereda el catálogo. `SUPUESTO:` si esa semilla intacta tiene `ValidFrom` igual o posterior a la vigencia del cambio (un alta con el código anterior el mismo día o después), no se puede cerrar sin violar `CHECK (ValidTo > ValidFrom)` (§1.4) ni borrarla o reescribirla: se conserva tal cual, sigue aplicando 24 h y aparece en el listado de excepciones como caso aparte («semilla posterior a la vigencia») para que el ADM decida con una versión nueva;
- se conservan las decisiones explícitas, incluidas las de 24 h (que el listado de excepciones también muestra, como pidió la primera resolución del 22-dic-2026, porque 24 h deja sin margen al job), y toda fila de otro alcance (`Employer` … `Employee`), que el aprovisionamiento nunca siembra;
- se conservan los valores de **origen incierto** y se reportan en el listado de excepciones. La ausencia de autor o de motivo **no** demuestra que una fila sea semilla: sin la evidencia del aprovisionamiento, la fila es de origen incierto;
- se conservan las vigencias y los históricos (ninguna versión se borra ni se reescribe) y el máximo de 24 h de D37 (la clave no admite más);
- repetir la migración no cambia nada más, y ningún resumen emitido se altera (TST-084).

---

## 10. DDL de referencia y configuración EF Core

DDL de referencia para las tablas núcleo (el esquema real lo generan las migraciones EF y debe coincidir; una prueba compara `sys.columns`/`sys.indexes` con este contrato). Esquemas creados previamente; `[time]` va entre corchetes por ser nombre de tipo.

### 10.1 Plataforma y organización

```sql
CREATE TABLE plat.Tenant (
    Id                      uniqueidentifier NOT NULL,
    ShortCode               varchar(8)       NOT NULL,
    DisplayName             nvarchar(200)    NOT NULL,
    Status                  varchar(16)      NOT NULL,
    DefaultTimeZone         varchar(64)      NOT NULL CONSTRAINT DF_Tenant_DefaultTimeZone DEFAULT ('America/Mexico_City'),
    DataRegion              varchar(32)      NOT NULL CONSTRAINT DF_Tenant_DataRegion DEFAULT ('mexicocentral'),
    KekKeyName              varchar(127)     NOT NULL,
    KekStatus               varchar(16)      NOT NULL CONSTRAINT DF_Tenant_KekStatus DEFAULT ('Active'),
    TrialEndsAtUtc          datetime2(3)     NULL,
    OffboardingStartedAtUtc datetime2(3)     NULL,
    PurgedAtUtc             datetime2(3)     NULL,
    DatabaseRef             varchar(128)     NULL,
    CreatedAtUtc            datetime2(3)     NOT NULL CONSTRAINT DF_Tenant_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
    UpdatedAtUtc            datetime2(3)     NULL,
    RowVersion              rowversion       NOT NULL,
    CONSTRAINT PK_Tenant PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Tenant_ShortCode UNIQUE (ShortCode),
    CONSTRAINT CK_Tenant_Status CHECK (Status IN ('Trial','Active','Grace','Suspended','Cancelled','Offboarding','Purged')),
    CONSTRAINT CK_Tenant_KekStatus CHECK (KekStatus IN ('Active','PendingDestruction','Destroyed')),
    CONSTRAINT CK_Tenant_DataRegion CHECK (DataRegion = 'mexicocentral')
);

CREATE TABLE org.Employer (
    Id                      uniqueidentifier NOT NULL,
    TenantId                uniqueidentifier NOT NULL,
    LegalName               nvarchar(254)    NOT NULL,
    Rfc                     varchar(13)      NOT NULL,
    PersonType              varchar(8)       NOT NULL,
    TaxRegime               varchar(8)       NULL,
    FiscalAddressJson       nvarchar(max)    NOT NULL,
    LegalRepresentativeName nvarchar(200)    NULL,
    LogoBlobPath            varchar(200)     NULL,
    CompanySizeBand         varchar(16)      NULL,
    ScianCode               varchar(8)       NULL,
    Jurisdiction            varchar(8)       NOT NULL,
    RegistrationMandatoryFrom date           NULL,
    Status                  varchar(16)      NOT NULL CONSTRAINT DF_Employer_Status DEFAULT ('Active'),
    CreatedAtUtc            datetime2(3)     NOT NULL CONSTRAINT DF_Employer_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
    CreatedByUserId         uniqueidentifier NULL,
    UpdatedAtUtc            datetime2(3)     NULL,
    UpdatedByUserId         uniqueidentifier NULL,
    RowVersion              rowversion       NOT NULL,
    CONSTRAINT PK_Employer PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_Employer_TenantId_Rfc UNIQUE (TenantId, Rfc),
    CONSTRAINT CK_Employer_PersonType CHECK (PersonType IN ('Moral','Physical')),
    CONSTRAINT CK_Employer_Rfc CHECK (
        (PersonType = 'Moral'    AND Rfc LIKE '[A-ZÑ&][A-ZÑ&][A-ZÑ&][0-9][0-9][0-9][0-9][0-9][0-9][A-Z0-9][A-Z0-9][A-Z0-9]')
     OR (PersonType = 'Physical' AND Rfc LIKE '[A-ZÑ&][A-ZÑ&][A-ZÑ&][A-ZÑ&][0-9][0-9][0-9][0-9][0-9][0-9][A-Z0-9][A-Z0-9][A-Z0-9]')),
    CONSTRAINT CK_Employer_Jurisdiction CHECK (Jurisdiction IN ('Federal','Local')),
    CONSTRAINT CK_Employer_Status CHECK (Status IN ('Active','Inactive')),
    CONSTRAINT CK_Employer_FiscalAddressJson CHECK (ISJSON(FiscalAddressJson) = 1)
);

CREATE TABLE org.WorkSite (
    Id                      uniqueidentifier NOT NULL,
    TenantId                uniqueidentifier NOT NULL,
    Code                    varchar(32)      NOT NULL,
    Name                    nvarchar(200)    NOT NULL,
    Kind                    varchar(16)      NOT NULL,
    AddressJson             nvarchar(max)    NOT NULL,
    MunicipalityCode        char(5)          NULL,
    Latitude                decimal(9,6)     NULL,
    Longitude               decimal(9,6)     NULL,
    TimeZone                varchar(64)      NOT NULL,
    ResponsibleEmployeeId   uniqueidentifier NULL,
    HolidayCalendarId       uniqueidentifier NULL,
    Status                  varchar(16)      NOT NULL CONSTRAINT DF_WorkSite_Status DEFAULT ('Active'),
    CreatedAtUtc            datetime2(3)     NOT NULL CONSTRAINT DF_WorkSite_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
    CreatedByUserId         uniqueidentifier NULL,
    UpdatedAtUtc            datetime2(3)     NULL,
    UpdatedByUserId         uniqueidentifier NULL,
    RowVersion              rowversion       NOT NULL,
    CONSTRAINT PK_WorkSite PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_WorkSite_TenantId_Code UNIQUE (TenantId, Code),
    CONSTRAINT CK_WorkSite_Kind CHECK (Kind IN ('Office','Plant','Store','Warehouse','Site','Other')),
    CONSTRAINT CK_WorkSite_Status CHECK (Status IN ('Active','Inactive')),
    CONSTRAINT CK_WorkSite_Coords CHECK ((Latitude IS NULL AND Longitude IS NULL)
        OR (Latitude BETWEEN 14.0 AND 33.0 AND Longitude BETWEEN -119.0 AND -86.0)),   -- territorio mexicano aproximado
    CONSTRAINT CK_WorkSite_AddressJson CHECK (ISJSON(AddressJson) = 1)
);

CREATE TABLE org.Employee (
    Id                      uniqueidentifier NOT NULL,
    TenantId                uniqueidentifier NOT NULL,
    GivenNames              nvarchar(100)    NOT NULL,
    FamilyName              nvarchar(100)    NOT NULL,
    SecondFamilyName        nvarchar(100)    NULL,
    DisplayName             nvarchar(100)    NOT NULL,
    Email                   nvarchar(254)    NULL,
    Phone                   varchar(16)      NULL,
    CurpCipher              varbinary(128)   NULL,
    CurpBlindIndex          binary(32)       NULL,
    RfcCipher               varbinary(128)   NULL,
    RfcBlindIndex           binary(32)       NULL,
    NssCipher               varbinary(128)   NULL,
    NssBlindIndex           binary(32)       NULL,
    KeyVersion              int              NULL,
    ProfilePhotoBlobPath    varchar(200)     NULL,
    Age16Date               date             NULL,
    MajorityDate            date             NULL,
    OvertimeRestricted      bit              NOT NULL CONSTRAINT DF_Employee_OvertimeRestricted DEFAULT (0),
    UsesKioskOnly           bit              NOT NULL CONSTRAINT DF_Employee_UsesKioskOnly DEFAULT (0),
    DataLifecycleState      varchar(16)      NOT NULL CONSTRAINT DF_Employee_DataLifecycleState DEFAULT ('Active'),
    BlockedAtUtc            datetime2(3)     NULL,
    DissociatedAtUtc        datetime2(3)     NULL,
    CreatedAtUtc            datetime2(3)     NOT NULL CONSTRAINT DF_Employee_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),
    CreatedByUserId         uniqueidentifier NULL,
    UpdatedAtUtc            datetime2(3)     NULL,
    UpdatedByUserId         uniqueidentifier NULL,
    RowVersion              rowversion       NOT NULL,
    CONSTRAINT PK_Employee PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT CK_Employee_DataLifecycleState CHECK (DataLifecycleState IN ('Active','Blocked','Dissociated')),
    CONSTRAINT CK_Employee_Contact CHECK (UsesKioskOnly = 1 OR Email IS NOT NULL OR Phone IS NOT NULL
                                          OR DataLifecycleState = 'Dissociated'),
    CONSTRAINT CK_Employee_Phone CHECK (Phone IS NULL OR Phone LIKE '+[1-9]%'),
    CONSTRAINT CK_Employee_Cipher CHECK ((CurpCipher IS NULL AND RfcCipher IS NULL AND NssCipher IS NULL) OR KeyVersion IS NOT NULL)
);
CREATE NONCLUSTERED INDEX IX_Employee_TenantId_Names ON org.Employee (TenantId, FamilyName, GivenNames) INCLUDE (DisplayName, DataLifecycleState);
CREATE UNIQUE NONCLUSTERED INDEX UQ_Employee_TenantId_CurpBlindIndex ON org.Employee (TenantId, CurpBlindIndex) WHERE CurpBlindIndex IS NOT NULL;
```

### 10.2 Registro

```sql
CREATE TABLE [time].EmployeeDevice (
    Id                      uniqueidentifier NOT NULL,
    TenantId                uniqueidentifier NOT NULL,
    EmployeeId              uniqueidentifier NOT NULL,
    UserId                  uniqueidentifier NOT NULL,
    InstallationId          uniqueidentifier NULL,
    PublicKeyJwk            nvarchar(1000)   NOT NULL,
    PublicKeyThumbprint     binary(32)       NOT NULL,
    KeyStorage              varchar(16)      NOT NULL,
    Platform                varchar(8)       NOT NULL,
    Model                   varchar(64)      NULL,
    OsVersion               varchar(64)      NULL,
    AppVersionAtBinding     varchar(64)      NULL,
    AttestationResult       varchar(16)      NOT NULL,
    AttestationDetailJson   nvarchar(max)    NULL,
    Status                  varchar(16)      NOT NULL CONSTRAINT DF_EmployeeDevice_Status DEFAULT ('Active'),
    BoundAtUtc              datetime2(3)     NOT NULL,
    RevokedAtUtc            datetime2(3)     NULL,
    RevokedReason           varchar(32)      NULL,
    LastDeviceSeq           bigint           NULL,
    LastClockOffsetMs       int              NULL,
    LastSyncAtUtc           datetime2(3)     NULL,
    PendingQueueCount       int              NULL,
    LastSeenAtUtc           datetime2(3)     NULL,
    RowVersion              rowversion       NOT NULL,
    CONSTRAINT PK_EmployeeDevice PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT UQ_EmployeeDevice_TenantId_Thumbprint UNIQUE (TenantId, PublicKeyThumbprint),
    CONSTRAINT CK_EmployeeDevice_KeyStorage CHECK (KeyStorage IN ('StrongBox','TEE','SecureEnclave','Software')),
    CONSTRAINT CK_EmployeeDevice_Platform CHECK (Platform IN ('Android','iOS')),
    CONSTRAINT CK_EmployeeDevice_Attestation CHECK (AttestationResult IN ('Verified','Partial','Failed','NotAvailable')),
    CONSTRAINT CK_EmployeeDevice_Status CHECK (Status IN ('Active','Revoked','Replaced')),
    CONSTRAINT CK_EmployeeDevice_Revoked CHECK ((Status = 'Active' AND RevokedAtUtc IS NULL) OR (Status <> 'Active' AND RevokedAtUtc IS NOT NULL))
);
CREATE NONCLUSTERED INDEX IX_EmployeeDevice_TenantId_EmployeeId_Status ON [time].EmployeeDevice (TenantId, EmployeeId, Status);

CREATE TABLE [time].Punch (
    Id                        uniqueidentifier  NOT NULL,
    TenantId                  uniqueidentifier  NOT NULL,
    EmployeeId                uniqueidentifier  NOT NULL,
    EmployerId                uniqueidentifier  NOT NULL,
    WorkSiteId                uniqueidentifier  NOT NULL,
    ClientPunchId             uniqueidentifier  NOT NULL,
    Folio                     varchar(13)       NOT NULL,
    PunchType                 varchar(16)       NOT NULL,
    BreakType                 varchar(24)       NULL,
    SegmentKind               varchar(16)       NULL,
    Channel                   varchar(24)       NOT NULL,
    DeviceId                  uniqueidentifier  NULL,
    KioskId                   uniqueidentifier  NULL,
    DeviceSeq                 bigint            NULL,
    CapturedOffline           bit               NOT NULL,
    TrustedOccurredAtUtc      datetime2(3)      NOT NULL,
    TrustedTimeSource         varchar(24)       NOT NULL,
    ReceivedAtUtc             datetime2(3)      NOT NULL,
    DeviceWallClock           datetimeoffset(3) NULL,
    ClockSkewSeconds          int               NULL,
    LastSyncServerInstantUtc  datetime2(3)      NULL,
    LastSyncTokenVerified     bit               NULL,
    TimeBoundWidthSeconds     int               NULL,
    TimeEvidenceStatus        varchar(24)       NOT NULL CONSTRAINT DF_Punch_TimeEvidence DEFAULT ('ServerObserved'),
    ClaimedTimeJcs            varbinary(2000)   NULL,
    ClaimedTimeJcsSha256      binary(32)        NULL,
    TimeUncertaintyReason     varchar(64)       NULL,
    DeviceAttestationVerdict  varchar(24)       NULL,
    SyncDelaySeconds          int               NOT NULL,
    CaptureTimeZone           varchar(64)       NOT NULL,
    IsCaptureTimeZoneInferred bit               NOT NULL,
    ReferenceTimeZone         varchar(64)       NOT NULL,
    WorkMode                  varchar(8)        NOT NULL,
    VerificationOutcome       varchar(16)       NOT NULL,
    MethodResultsJson         nvarchar(1000)    NOT NULL,
    GeofenceResult            varchar(16)       NULL,
    GeofenceDistanceM         int               NULL,
    GeofenceVersionId         uniqueidentifier  NULL,
    AllowedIpRangeId          uniqueidentifier  NULL,
    QrWindow                  bigint            NULL,
    MunicipalityCode          char(5)           NULL,
    InitialStatus             varchar(16)       NOT NULL,
    InitialRiskScore          smallint          NOT NULL,
    JustificationRequired     bit               NOT NULL,
    SelfieSha256              binary(32)        NULL,
    LocationCommitment        binary(32)        NULL,
    CommentCommitment         binary(32)        NULL,
    IpCommitment              binary(32)        NULL,
    EnvelopeSha256            binary(32)        NULL,
    DeviceSignature           varbinary(80)     NULL,
    CorrectionId              uniqueidentifier  NULL,
    RecordedByUserId          uniqueidentifier  NULL,
    AppVersion                varchar(32)       NULL,
    LedgerSeq                 bigint            NOT NULL,
    RecordedAtUtc             datetime2(3)      NOT NULL,
    CONSTRAINT PK_Punch PRIMARY KEY NONCLUSTERED (Id) WITH (FILLFACTOR = 90),
    CONSTRAINT FK_Punch_EmployeeDevice FOREIGN KEY (DeviceId) REFERENCES [time].EmployeeDevice (Id),
    CONSTRAINT CK_Punch_PunchType CHECK (PunchType IN ('ClockIn','ClockOut','BreakStart','BreakEnd')),
    CONSTRAINT CK_Punch_BreakType CHECK ((PunchType = 'BreakStart' AND BreakType IN ('Meal','Rest','Personal','Lactation','UncountedTravel'))
                                      OR (PunchType <> 'BreakStart' AND BreakType IS NULL)),
    CONSTRAINT CK_Punch_SegmentKind CHECK (SegmentKind IS NULL OR SegmentKind IN ('Work','OrderedTravel','Waiting','Standby','ToHome')),
    CONSTRAINT CK_Punch_Channel CHECK (Channel IN ('App','Kiosk','Web','Correction','SupervisorAssisted')),
    CONSTRAINT CK_Punch_ChannelSource CHECK (
           (Channel = 'App'        AND DeviceId IS NOT NULL AND DeviceSignature IS NOT NULL)
        OR (Channel = 'Kiosk'      AND KioskId  IS NOT NULL AND DeviceSignature IS NOT NULL)
        OR (Channel = 'Web'        AND RecordedByUserId IS NOT NULL)
        OR (Channel = 'Correction' AND CorrectionId IS NOT NULL)
        OR (Channel = 'SupervisorAssisted' AND RecordedByUserId IS NOT NULL)),
    CONSTRAINT CK_Punch_TrustedTimeSource CHECK (TrustedTimeSource IN ('ServerReceipt','MonotonicEstimate','DeviceClockCorrected','Unverifiable')),
    CONSTRAINT CK_Punch_TrustedNotAfterReceived CHECK (TrustedOccurredAtUtc <= ReceivedAtUtc),   -- RN-007: min(estimada, recepción)
    CONSTRAINT CK_Punch_WorkMode CHECK (WorkMode IN ('OnSite','Remote','Field')),          -- modalidad efectiva (RN-140)
    CONSTRAINT CK_Punch_GeofenceDistance CHECK (GeofenceDistanceM IS NULL OR GeofenceDistanceM % 100 = 0),  -- D34
    CONSTRAINT CK_Punch_VerificationOutcome CHECK (VerificationOutcome IN ('Pass','Fail','Indeterminate','Pending')),
    CONSTRAINT CK_Punch_GeofenceResult CHECK (GeofenceResult IS NULL OR GeofenceResult IN ('Inside','Outside','Indeterminate')),
    CONSTRAINT CK_Punch_InitialStatus CHECK (InitialStatus IN ('Valid','UnderReview')),
    CONSTRAINT CK_Punch_MethodResultsJson CHECK (ISJSON(MethodResultsJson) = 1),
    CONSTRAINT CK_Punch_LedgerSeq CHECK (LedgerSeq >= 1)
);
CREATE UNIQUE CLUSTERED INDEX CIX_Punch ON [time].Punch (TenantId, EmployeeId, TrustedOccurredAtUtc, Id) WITH (FILLFACTOR = 90);
CREATE UNIQUE NONCLUSTERED INDEX UQ_Punch_TenantId_ClientPunchId ON [time].Punch (TenantId, ClientPunchId) WITH (FILLFACTOR = 90);
CREATE NONCLUSTERED INDEX IX_Punch_TenantId_Folio ON [time].Punch (TenantId, Folio) WITH (FILLFACTOR = 90);

CREATE TABLE [time].PunchLocation (
    TenantId                uniqueidentifier NOT NULL,
    PunchId                 uniqueidentifier NOT NULL,
    CapturedAtUtc           datetime2(3)     NOT NULL,
    CoordinatesCipher       varbinary(256)   NULL,
    Salt                    binary(32)       NULL,
    KeyVersion              int              NULL,
    AccuracyM               int              NULL,
    IsMocked                bit              NOT NULL,
    IsApproximate           bit              NOT NULL,
    DistanceToGeofenceM     int              NULL,          -- 10 m, solo para el revisor (D34)
    RetainUntilUtc          datetime2(3)     NOT NULL,
    SuppressedAtUtc         datetime2(3)     NULL,
    CONSTRAINT PK_PunchLocation PRIMARY KEY NONCLUSTERED (TenantId, PunchId),
    CONSTRAINT FK_PunchLocation_Punch FOREIGN KEY (PunchId) REFERENCES [time].Punch (Id),
    CONSTRAINT CK_PunchLocation_Salt CHECK (CoordinatesCipher IS NULL OR (Salt IS NOT NULL AND KeyVersion IS NOT NULL)),
    CONSTRAINT CK_PunchLocation_Accuracy CHECK (AccuracyM IS NULL OR AccuracyM >= 0)
);
CREATE UNIQUE CLUSTERED INDEX CIX_PunchLocation ON [time].PunchLocation (TenantId, CapturedAtUtc, PunchId);
CREATE NONCLUSTERED INDEX IX_PunchLocation_TenantId_RetainUntilUtc ON [time].PunchLocation (TenantId, RetainUntilUtc)
    WHERE CoordinatesCipher IS NOT NULL;

CREATE TABLE [time].PunchEvidence (
    TenantId                uniqueidentifier NOT NULL,
    PunchId                 uniqueidentifier NOT NULL,
    CapturedAtUtc           datetime2(3)     NOT NULL,
    DeclaredSha256          binary(32)       NOT NULL,
    StoredSha256            binary(32)       NULL,
    BlobPath                varchar(200)     NULL,
    CekWrapped              varbinary(512)   NULL,
    KeyVersion              int              NULL,
    SizeBytes               int              NULL,
    Status                  varchar(16)      NOT NULL,
    UploadedAtUtc           datetime2(3)     NULL,
    RetainUntilUtc          datetime2(3)     NOT NULL,
    DeletedAtUtc            datetime2(3)     NULL,
    CONSTRAINT PK_PunchEvidence PRIMARY KEY NONCLUSTERED (TenantId, PunchId),
    CONSTRAINT FK_PunchEvidence_Punch FOREIGN KEY (PunchId) REFERENCES [time].Punch (Id),
    CONSTRAINT CK_PunchEvidence_Status CHECK (Status IN ('AwaitingUpload','Stored','HashMismatch','Reencoded','Deleted')),
    CONSTRAINT CK_PunchEvidence_Size CHECK (SizeBytes IS NULL OR SizeBytes BETWEEN 1 AND 2097152),
    CONSTRAINT CK_PunchEvidence_Stored CHECK (Status NOT IN ('Stored','Reencoded') OR (BlobPath IS NOT NULL AND CekWrapped IS NOT NULL))
);
CREATE UNIQUE CLUSTERED INDEX CIX_PunchEvidence ON [time].PunchEvidence (TenantId, CapturedAtUtc, PunchId);
CREATE NONCLUSTERED INDEX IX_PunchEvidence_AwaitingUpload ON [time].PunchEvidence (TenantId, CapturedAtUtc) WHERE Status = 'AwaitingUpload';

CREATE TABLE [time].PunchCorrection (
    Id                      uniqueidentifier NOT NULL,
    TenantId                uniqueidentifier NOT NULL,
    EmployeeId              uniqueidentifier NOT NULL,
    WorkdayDate             date             NOT NULL,
    Kind                    varchar(24)      NOT NULL,
    TargetPunchId           uniqueidentifier NULL,
    ProposedPunchType       varchar(16)      NULL,
    ProposedOccurredAtUtc   datetime2(3)     NULL,
    ProposedWorkdayDate     date             NULL,
    ReasonCode              varchar(48)      NOT NULL,
    ReasonNoteId            uniqueidentifier NOT NULL,
    Origin                  varchar(16)      NOT NULL,
    ProposedByUserId        uniqueidentifier NOT NULL,
    ProposedAtUtc           datetime2(3)     NOT NULL,
    ParentCorrectionId      uniqueidentifier NULL,
    BatchId                 uniqueidentifier NULL,
    ObjectionCaseId         uniqueidentifier NULL,
    ObjectionOperationId    uniqueidentifier NULL,
    IsExtemporaneous        bit              NOT NULL,
    ContentSha256           binary(32)       NOT NULL,
    Status                  varchar(24)      NOT NULL,
    StatusChangedAtUtc      datetime2(3)     NOT NULL,
    ResponseDueAtUtc        datetime2(3)     NULL,
    AppliedAtUtc            datetime2(3)     NULL,
    CreatedPunchId          uniqueidentifier NULL,
    RowVersion              rowversion       NOT NULL,
    CONSTRAINT PK_PunchCorrection PRIMARY KEY NONCLUSTERED (Id),
    CONSTRAINT FK_PunchCorrection_TargetPunch FOREIGN KEY (TargetPunchId) REFERENCES [time].Punch (Id),
    CONSTRAINT FK_PunchCorrection_Parent FOREIGN KEY (ParentCorrectionId) REFERENCES [time].PunchCorrection (Id),
    CONSTRAINT CK_PunchCorrection_Kind CHECK (Kind IN ('AddPunch','ChangeTime','ChangeType','InvalidatePunch','ReassignWorkdayDate')),
    CONSTRAINT CK_PunchCorrection_Shape CHECK (
           (Kind = 'AddPunch'            AND TargetPunchId IS NULL     AND ProposedPunchType IS NOT NULL AND ProposedOccurredAtUtc IS NOT NULL)
        OR (Kind = 'ChangeTime'          AND TargetPunchId IS NOT NULL AND ProposedOccurredAtUtc IS NOT NULL)
        OR (Kind = 'ChangeType'          AND TargetPunchId IS NOT NULL AND ProposedPunchType IS NOT NULL)
        OR (Kind = 'InvalidatePunch'     AND TargetPunchId IS NOT NULL)
        OR (Kind = 'ReassignWorkdayDate' AND TargetPunchId IS NOT NULL AND ProposedWorkdayDate IS NOT NULL
                                         AND ABS(DATEDIFF(day, WorkdayDate, ProposedWorkdayDate)) = 1)),
    CONSTRAINT CK_PunchCorrection_ProposedNotFuture CHECK (ProposedOccurredAtUtc IS NULL OR ProposedOccurredAtUtc <= ProposedAtUtc),
    CONSTRAINT CK_PunchCorrection_Origin CHECK (Origin IN ('Employee','Manager','Hr','Objection')),
    CONSTRAINT CK_PunchCorrection_Objection CHECK (
           (Origin = 'Objection'  AND ObjectionCaseId IS NOT NULL)
        OR (Origin <> 'Objection' AND ObjectionCaseId IS NULL)),
    -- ADR-IMP-014: el id de operación solo con caso, y toda corrección de objeción entra por el puerto con él.
    CONSTRAINT CK_PunchCorrection_ObjectionOperation CHECK (
           (ObjectionOperationId IS NULL OR ObjectionCaseId IS NOT NULL)
       AND (Origin <> 'Objection' OR ObjectionOperationId IS NOT NULL)),
    CONSTRAINT CK_PunchCorrection_Status CHECK (Status IN ('PendingEmployee','PendingApproval','Accepted','Rejected','NoResponse','EmployerResolved','Withdrawn')),
    CONSTRAINT CK_PunchCorrection_Applied CHECK (
           (Status IN ('Accepted','EmployerResolved')     AND AppliedAtUtc IS NOT NULL)
        OR (Status NOT IN ('Accepted','EmployerResolved') AND AppliedAtUtc IS NULL))
);
CREATE UNIQUE CLUSTERED INDEX CIX_PunchCorrection ON [time].PunchCorrection (TenantId, EmployeeId, WorkdayDate, Id);
CREATE UNIQUE NONCLUSTERED INDEX UQ_PunchCorrection_OpenPerPunch ON [time].PunchCorrection (TenantId, TargetPunchId)
    WHERE Status IN ('PendingEmployee','PendingApproval') AND TargetPunchId IS NOT NULL;
CREATE UNIQUE NONCLUSTERED INDEX UQ_PunchCorrection_ObjectionOperation ON [time].PunchCorrection (TenantId, ObjectionOperationId)
    WHERE ObjectionOperationId IS NOT NULL;
CREATE NONCLUSTERED INDEX IX_PunchCorrection_PendingEmployeeDue ON [time].PunchCorrection (TenantId, ResponseDueAtUtc)
    INCLUDE (EmployeeId) WHERE Status = 'PendingEmployee';

-- ADR-IMP-014 paso 6.2 (SUPUESTO de la revisión del PR #496): un id de operación, un resultado, también el rechazo.
CREATE TABLE [time].PunchCorrectionOperationOutcome (
    Id                      uniqueidentifier NOT NULL,
    TenantId                uniqueidentifier NOT NULL,
    EmployeeId              uniqueidentifier NOT NULL,
    ObjectionOperationId    uniqueidentifier NOT NULL,
    RequestSha256           binary(32)       NOT NULL,
    Outcome                 varchar(16)      NOT NULL,
    CorrectionId            uniqueidentifier NULL,
    RejectionCode           varchar(48)      NULL,
    DecidedAtUtc            datetime2(3)     NOT NULL,
    CONSTRAINT PK_PunchCorrectionOperationOutcome PRIMARY KEY NONCLUSTERED (Id),
    CONSTRAINT FK_PunchCorrectionOperationOutcome_Correction FOREIGN KEY (CorrectionId) REFERENCES [time].PunchCorrection (Id),
    CONSTRAINT CK_PunchCorrectionOperationOutcome_Outcome CHECK (
           (Outcome = 'Created'  AND CorrectionId IS NOT NULL AND RejectionCode IS NULL)
        OR (Outcome = 'Rejected' AND CorrectionId IS NULL     AND RejectionCode IS NOT NULL))
);
CREATE UNIQUE CLUSTERED INDEX UQ_PunchCorrectionOperationOutcome_TenantId_ObjectionOperationId
    ON [time].PunchCorrectionOperationOutcome (TenantId, ObjectionOperationId);
```

### 10.3 Integridad

```sql
CREATE TABLE integ.ChainHead (
    TenantId                uniqueidentifier NOT NULL,
    EmployeeId              uniqueidentifier NOT NULL,
    LastSeq                 bigint           NOT NULL,
    LastEntryHash           binary(32)       NOT NULL,
    GenesisHash             binary(32)       NOT NULL,
    UpdatedAtUtc            datetime2(3)     NOT NULL,
    CONSTRAINT PK_ChainHead PRIMARY KEY CLUSTERED (TenantId, EmployeeId) WITH (FILLFACTOR = 90),
    CONSTRAINT CK_ChainHead_LastSeq CHECK (LastSeq >= 0)
);

CREATE TABLE integ.LedgerEntry (
    TenantId                uniqueidentifier NOT NULL,
    EmployeeId              uniqueidentifier NOT NULL,
    Seq                     bigint           NOT NULL,
    EntryType               varchar(32)      NOT NULL,
    SourceId                uniqueidentifier NOT NULL,
    EmployerId              uniqueidentifier NOT NULL,
    RecordedAtUtc           datetime2(3)     NOT NULL,
    CanonicalBytes          varbinary(4000)  NOT NULL,
    PrevHash                binary(32)       NOT NULL,
    EntryHash               binary(32)       NOT NULL,
    CONSTRAINT PK_LedgerEntry PRIMARY KEY CLUSTERED (TenantId, EmployeeId, Seq) WITH (DATA_COMPRESSION = PAGE, FILLFACTOR = 90),
    CONSTRAINT FK_LedgerEntry_ChainHead FOREIGN KEY (TenantId, EmployeeId) REFERENCES integ.ChainHead (TenantId, EmployeeId),
    CONSTRAINT CK_LedgerEntry_Seq CHECK (Seq >= 1),
    CONSTRAINT CK_LedgerEntry_EntryType CHECK (EntryType IN ('PunchRecorded','PunchAttemptRecorded','PunchStatusChanged',
        'PunchSignalAdded','PunchAnnotationAdded','CorrectionProposed','CorrectionResponded','CorrectionResolved',
        'TimesheetAcknowledged','AgreementAccepted','ConsentRecorded')),
    CONSTRAINT CK_LedgerEntry_Bytes CHECK (DATALENGTH(CanonicalBytes) BETWEEN 2 AND 4000)
);
CREATE NONCLUSTERED INDEX IX_LedgerEntry_TenantId_RecordedAtUtc ON integ.LedgerEntry (TenantId, RecordedAtUtc)
    INCLUDE (EmployeeId, EmployerId, Seq, EntryHash) WITH (OPTIMIZE_FOR_SEQUENTIAL_KEY = ON, DATA_COMPRESSION = PAGE);
CREATE UNIQUE NONCLUSTERED INDEX UQ_LedgerEntry_TenantId_EntryType_SourceId ON integ.LedgerEntry (TenantId, EntryType, SourceId)
    WITH (DATA_COMPRESSION = PAGE);

CREATE TABLE integ.DailyAnchor (
    TenantId                uniqueidentifier NOT NULL,
    AnchorDate              date             NOT NULL,          -- día UTC de RecordedAtUtc (05 §5.6)
    AnchorSha256            binary(32)       NOT NULL,
    PrevAnchorSha256        binary(32)       NOT NULL,
    TenantRoot              binary(32)       NOT NULL,
    AuditSeq                bigint           NOT NULL,
    AuditEntryHash          binary(32)       NOT NULL,
    LeafTotal               int              NOT NULL,
    BlobPath                varchar(200)     NOT NULL,
    BlobVersionId           varchar(64)      NULL,
    BlobETag                varchar(64)      NOT NULL,
    GeneratedAtUtc          datetime2(3)     NOT NULL,
    Generator               varchar(48)      NOT NULL,
    VerifiedAtUtc           datetime2(3)     NULL,
    VerificationStatus      varchar(16)      NOT NULL CONSTRAINT DF_DailyAnchor_VerificationStatus DEFAULT ('Pending'),
    CONSTRAINT PK_DailyAnchor PRIMARY KEY CLUSTERED (TenantId, AnchorDate),
    CONSTRAINT CK_DailyAnchor_VerificationStatus CHECK (VerificationStatus IN ('Pending','Ok','Mismatch'))
);

CREATE TABLE integ.DailyMerkleRoot (
    TenantId                uniqueidentifier NOT NULL,
    AnchorDate              date             NOT NULL,
    EmployerId              uniqueidentifier NOT NULL,
    LeafCount               int              NOT NULL,
    MerkleRoot              binary(32)       NOT NULL,
    LeavesBlobPath          varchar(200)     NOT NULL,
    LeavesSha256            binary(32)       NOT NULL,
    CreatedAtUtc            datetime2(3)     NOT NULL,
    CONSTRAINT PK_DailyMerkleRoot PRIMARY KEY CLUSTERED (TenantId, AnchorDate, EmployerId),
    CONSTRAINT FK_DailyMerkleRoot_DailyAnchor FOREIGN KEY (TenantId, AnchorDate) REFERENCES integ.DailyAnchor (TenantId, AnchorDate),
    CONSTRAINT CK_DailyMerkleRoot_LeafCount CHECK (LeafCount >= 0)
);
```

> Orden de escritura: `AnchorDailyRootsJob` calcula raíces y documento en memoria, escribe primero los blobs WORM (`leaves/*.jsonl.gz` y `anchor.json`) y después inserta `DailyAnchor` y sus `DailyMerkleRoot` en una sola transacción (la FK exige el padre primero). Si la transacción falla, el reintento encuentra el blob existente, verifica que su SHA-256 coincide y solo completa las filas. `ChainHead` se crea con `LastSeq = 0` y la génesis en la misma transacción del primer hecho del trabajador.

### 10.4 Configuración EF Core de `Punch`

```csharp
// src/Modules/TimeTracking/Jornada.Modules.TimeTracking/Infrastructure/Configurations/PunchConfiguration.cs
internal sealed class PunchConfiguration : IEntityTypeConfiguration<Punch>
{
    public void Configure(EntityTypeBuilder<Punch> b)
    {
        b.ToTable("Punch", "time", t =>
        {
            t.HasTrigger("TR_Punch_AppendOnly");   // EF no usa OUTPUT sin declarar triggers
            t.HasCheckConstraint("CK_Punch_PunchType", "PunchType IN ('ClockIn','ClockOut','BreakStart','BreakEnd')");
            t.HasCheckConstraint("CK_Punch_TrustedNotAfterReceived", "TrustedOccurredAtUtc <= ReceivedAtUtc");
            // … resto de CK de §10.2 (una prueba compara el modelo EF contra el DDL de referencia)
        });

        b.HasKey(p => p.Id).IsClustered(false);
        b.Property(p => p.Id).HasConversion(PunchId.Converter).ValueGeneratedNever();   // UUIDv7 de la app
        b.HasIndex(p => new { p.TenantId, p.EmployeeId, p.TrustedOccurredAt, p.Id })
            .IsUnique().IsClustered().HasDatabaseName("CIX_Punch").HasFillFactor(90);
        b.HasIndex(p => new { p.TenantId, p.ClientPunchId })
            .IsUnique().HasDatabaseName("UQ_Punch_TenantId_ClientPunchId").HasFillFactor(90);
        b.HasIndex(p => new { p.TenantId, p.Folio }).HasDatabaseName("IX_Punch_TenantId_Folio").HasFillFactor(90);

        b.Property(p => p.TenantId).HasConversion(TenantId.Converter);
        b.Property(p => p.EmployeeId).HasConversion(EmployeeId.Converter);
        b.Property(p => p.ClientPunchId).HasConversion(ClientPunchId.Converter);
        b.Property(p => p.Folio).HasMaxLength(13).IsUnicode(false);

        // Enumeraciones como texto en inglés (05 §13.1)
        b.Property(p => p.PunchType).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
        b.Property(p => p.BreakType).HasConversion<string>().HasMaxLength(24).IsUnicode(false);
        b.Property(p => p.Channel).HasConversion<string>().HasMaxLength(24).IsUnicode(false);
        b.Property(p => p.TrustedTimeSource).HasConversion<string>().HasMaxLength(24).IsUnicode(false);
        b.Property(p => p.InitialStatus).HasConversion<string>().HasMaxLength(16).IsUnicode(false);
        b.Property(p => p.VerificationOutcome).HasConversion<string>().HasMaxLength(16).IsUnicode(false);

        // NodaTime en el dominio, UTC en la base (ADR-015)
        b.Property(p => p.TrustedOccurredAt).HasColumnName("TrustedOccurredAtUtc")
            .HasConversion(InstantConverters.ToUtcDateTime).HasPrecision(3);
        b.Property(p => p.ReceivedAt).HasColumnName("ReceivedAtUtc")
            .HasConversion(InstantConverters.ToUtcDateTime).HasPrecision(3);
        b.Property(p => p.RecordedAt).HasColumnName("RecordedAtUtc")
            .HasConversion(InstantConverters.ToUtcDateTime).HasPrecision(3);
        b.Property(p => p.DeviceWallClock).HasPrecision(3);                       // DateTimeOffset?
        b.Property(p => p.CaptureTimeZone).HasMaxLength(64).IsUnicode(false);     // IANA
        b.Property(p => p.ReferenceTimeZone).HasMaxLength(64).IsUnicode(false);

        // Resultados por método: serializador propio (no es el JSON canónico del ledger)
        b.Property(p => p.MethodResults).HasColumnName("MethodResultsJson")
            .HasConversion(MethodResultsJsonConverter.Instance, MethodResultsJsonConverter.Comparer)
            .HasMaxLength(1000);

        b.Property(p => p.SelfieSha256).HasConversion(Sha256.Converter).HasMaxLength(32).IsFixedLength();
        b.Property(p => p.LocationCommitment).HasConversion(Sha256.Converter).HasMaxLength(32).IsFixedLength();
        b.Property(p => p.DeviceSignature).HasMaxLength(80);

        b.HasOne<EmployeeDevice>().WithMany().HasForeignKey(p => p.DeviceId).OnDelete(DeleteBehavior.NoAction);

        // Append-only también en EF: cualquier modificación de una entidad cargada lanza excepción.
        foreach (var property in b.Metadata.GetProperties())
            property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);

        // El filtro global con nombre "Tenant" lo aplica TenantDbContext a toda entidad ITenantOwned (05 §4.3).
    }
}
```

El repositorio de `Punch` solo expone `Add` (sin `Update`/`Remove`); una prueba de arquitectura prohíbe llamar a `DbSet<Punch>.Update/Remove` y a `ExecuteUpdate/ExecuteDelete` sobre tablas `AppendOnly`.

---

## 11. Supuestos y preguntas abiertas

**Supuestos**
- ~~`SUPUESTO S-01:` coordenadas borradas o truncadas~~ **Resuelto por D34:** se borran a los 90 días (configurable 30–180, `SUPUESTO:` mismo rango que D27); se conservan resultado, centro, distancia a 100 m y municipio.
- ~~`SUPUESTO S-02:` sin fecha de nacimiento~~ **Resuelto por D36:** solo `Age16Date` y `MajorityDate` (RN-051).
- `SUPUESTO S-03:` el folio del comprobante (50 bits) no es único; RH desambigua por fecha. La huella corta del comprobante sale de `entryHash` (05 §5.5).
- `SUPUESTO S-04:` los tipos de ausencia de sistema se copian a cada tenant al aprovisionarlo (RLS uniforme); un cambio legal en ellos se propaga con un job de plataforma.
- `SUPUESTO S-05:` cada esquema tiene su tabla de texto libre suprimible (`time.PunchNote`, `att.AttendanceNote`, `req.RequestNote`) con compromiso con sal, en lugar de una tabla compartida (05 §13.1 prohíbe cruzar esquemas).
- `SUPUESTO S-06:` no se guarda una revisión por cada recálculo de `WorkdayRecord`; la reproducibilidad sale de `CalculationVersion`/`RuleSetVersion`/`PolicyVersionsJson`, de los eventos fuente y de los *snapshots* de cierre (RN-224). El historial visible de la jornada (RF-COR-007) se arma con marcajes, correcciones y sus eventos.
- `SUPUESTO S-07:` JSON en `nvarchar(max)` con `ISJSON`, no el tipo nativo `json`.

**Inconsistencias detectadas y cómo se resolvieron aquí** — *historial; todas resueltas al 13-nov-2026 (registro global en README §5). No reabrir.*
- `I-1` Retención de selfies: **D27** fija 90 días (30–180). 05, 08 y los ADR están alineados (**RESUELTO**, 13-nov-2026).
- `I-2` Rechazos: 03 RN-144 manda todo `Reject` a `PunchAttempt`; 05 §7.1 los manda a `time.RejectedSubmission`. Se separan: **atribuible** a un trabajador (empleo no vigente, QR con firma falsa, dispositivo o kiosco revocado antes de la captura) → `PunchAttempt` encadenado; **no atribuible** (firma inválida, dispositivo desconocido, sobre malformado) → `RejectedSubmission` (bitácora de seguridad).
- `I-3` Bandeja unificada: 05 §3.4 no permite que `TimeTracking` ni `Scheduling` consuman contratos de `Requests`. Para que `req.ApprovalStep` sea la única fuente de la bandeja (correcciones pedidas por el trabajador, ratificación de extra, justificaciones, excepciones de modalidad y viajes), esos módulos envían `OpenApprovalV1` (mensaje definido en `Requests.Contracts`) y consumen `ApprovalDecidedV1`. **Resuelto por ADR-020** (puerto `Requests.Contracts.Approvals`; 05 §3.4 actualizado).
- `I-4` Avisos (`LateArrivalNotice`, `EarlyDepartureNotice`, `AbsenceNotice`) quedan en `att` y no en `req`: no son solicitudes y su ligado con el marcaje es cálculo de `Attendance`; ponerlos en `req` crearía el ciclo `ATT ↔ REQ`. **Resuelto:** 05 §3.2 y ADR-020 los asignan a `Attendance`.
- `I-5` 05 §5.2 no lista el tipo de ledger para la anotación de D30: se agrega `PunchAnnotationAdded` (compatible con `v1`).
- `I-6` 01 §5.2 (`retention_default_years`: 5 años desde el registro) vs **D17** (5 años después de la baja): se sigue D17.
- `I-7` 02 RF-AUT-008 marca legal hold como Fase 2; **D28** lo pone en el MVP: modelado en el MVP (`compl.LegalHold`).
- `I-8` 03 RN-001 menciona `DeviceUtcOffsetMinutes`: queda contenido en `DeviceWallClock datetimeoffset(3)`; la API lo expone derivado.

**Preguntas abiertas para el dueño del producto**
- ~~`PREGUNTA ABIERTA P-01:` coordenadas a los 90 días~~ **Resuelta por D34** (borrar).
- `PREGUNTA ABIERTA P-02:` ¿Se archivan en frío los registros de trabajadores **bloqueados** (más de 1 año tras la baja) desde el inicio, para retrasar la migración a Hyperscale (ADR-019), aceptando exportaciones de ese periodo de hasta 60 s por trabajador-año?
- ~~`PREGUNTA ABIERTA P-03:` fecha de nacimiento~~ **Resuelta por D36.**
- `I-9` (revisión ola 3) Códigos de reportes y métricas: 04 ya existe; `rep.*` se alineó con 04 §2 (hecho denso, puentes de equipo, `PeriodUnitFact` desde el MVP, snapshots, `AbsenceCategory`, `LegalOverflowMinutes`, `P.Reports.*`).
- `I-10` (revisión ola 3) Catálogo de señales de riesgo canónico en §3.6.1 (D35); RN-143 de 03 debe reflejar `EvidenceNotReceived`, `DeviceRevokedAfterCapture`, `WeakKeyStorage`, `EvidenceReencoded` y `KioskPinMismatch`.


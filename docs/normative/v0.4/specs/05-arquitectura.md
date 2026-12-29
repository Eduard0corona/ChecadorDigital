# 05 — Arquitectura de la solución

> **Dueño de los IDs** `ADR-###` (junto con `docs/adr/`).
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Corte de verificación de servicios Azure/Expo:** 13-nov-2026.
> **Vinculante:** decisiones D1–D63 del `README.md` (D23 fija el nivel de base de datos, ADR-019; D25–D41 se reflejan en §6.6, §7, §9.2, §10, §11 y §23). Este documento las implementa; cambiar una de ellas exige ADR.
> **Relación:** `02` (glosario, RF, RNF), `08` (PRV/SEC), `01` (§4.B, §4.K, §5), `03` (reglas de cálculo y estados; en paralelo), `09` (UX; en paralelo), `06` (modelo de datos) y `07` (API) siguen los principios de §13 y §14.
> **Convención:** `SUPUESTO:` y `PREGUNTA ABIERTA:` como en el README. Los nombres de código siguen el glosario de `02` §7.

---

## 1. Resumen y principios arquitectónicos

**Forma de la solución.** Un **monolito modular en .NET 10** desplegado como tres procesos (`Jornada.Api`, `Jornada.Identity`, `Jornada.Worker`) en **Azure App Service (Linux, contenedores, zone-redundant)** detrás de **Application Gateway WAF_v2**, sobre **Azure SQL Database General Purpose (vCore) zone-redundant** (D23, ADR-019; una base compartida, `TenantId` + **Row-Level Security**; migración a Hyperscale cuando se crucen los disparadores de ADR-019 §5), Blob Storage ZRS (evidencias y exportaciones) y una cuenta Blob **WORM** separada para los anclajes diarios de integridad. Todo en **Mexico Central**. Clientes: web React (servida por la API como BFF), app móvil Expo offline-first y app kiosco Expo.

Principios (por orden de prioridad cuando chocan):
1. **P-A1 Nunca perder un marcaje real** (02 P-4, D18): el dispositivo persiste antes de confirmar; el servidor registra "en revisión" en lugar de rechazar; solo se rechaza por falla criptográfica.
2. **P-A2 Evidencia verificable por terceros**: todo hecho probatorio entra a una **cadena de hashes por trabajador** anclada diariamente en almacenamiento inmutable; un perito verifica sin acceso a nuestra base de datos (NRM-012, SEC-006/007/009).
3. **P-A3 Registro probatorio seudónimo, datos personales suprimibles**: el registro encadenado no contiene datos personales en claro; coordenadas, selfies, IP y texto libre viven aparte, cifrados y con compromiso criptográfico con sal (ADR-004).
4. **P-A4 Aislamiento por tenant en la base de datos**, no solo en el código (RLS falla cerrado).
5. **P-A5 Residencia solo México** (D12): ningún servicio guarda datos personales fuera de Mexico Central; lo que transita fuera (push, correo, SMS) va minimizado y declarado.
6. **P-A6 Convencional antes que ingenioso**: tecnologías Microsoft/BCL y librerías OSS maduras; un patrón por problema; sin dependencias con licencias comerciales sorpresivas.
7. **P-A7 Parámetros, no código**: reglas legales, plantillas de exportación y políticas versionadas por vigencia (02 P-6, RNF-027).
8. **P-A8 Explícito para agentes de IA**: módulos con fronteras verificadas por pruebas de arquitectura, contratos públicos pequeños, nombres del glosario.

---

## 2. Vistas C4

### 2.1 Contexto (C4 nivel 1)

```mermaid
flowchart LR
  classDef person fill:#08427b,color:#fff,stroke:#052e56
  classDef system fill:#1168bd,color:#fff,stroke:#0b4884
  classDef ext fill:#999,color:#fff,stroke:#6b6b6b

  W["Persona trabajadora<br/>[Persona]<br/>presencial, remota, híbrida, viajera"]:::person
  M["Jefe directo<br/>[Persona]"]:::person
  H["RH / Admin de empresa / Nómina<br/>[Persona]"]:::person
  A["Auditor / abogado<br/>[Persona]"]:::person
  P["Superadmin y soporte<br/>[Persona]"]:::person
  X["Autoridad laboral / perito<br/>[Persona externa]<br/>no usa el sistema"]:::person

  J["Control de Jornada (Jornada)<br/>[Sistema SaaS, Azure Mexico Central]<br/>registro de jornada, verificación, correcciones,<br/>incidencias, reportes, exportación probatoria"]:::system

  K["Kiosco del centro<br/>[Dispositivo]"]:::person
  APN["APNs / FCM<br/>[Externo, fuera de MX]<br/>push sin datos personales"]:::ext
  EM["Azure Communication Services Email<br/>[Externo, ubicación de datos EE. UU.]"]:::ext
  SMS["Proveedor SMS (OTP)<br/>[Externo, por definir]"]:::ext
  ATT["Play Integrity / App Attest<br/>[Externo]<br/>atestación de app y dispositivo"]:::ext
  NOM["PSC NOM-151 / TSA RFC 3161<br/>[Externo, Fase 2]<br/>recibe solo hashes"]:::ext
  FACE["Proveedor de verificación facial 1:1<br/>[Externo, Fase 2]"]:::ext
  PAY["Sistema de nómina del cliente<br/>[Externo]<br/>importa archivos"]:::ext

  W -- "marca, consulta, acepta correcciones (app/web)" --> J
  K -- "QR rotativo, estación de marcaje" --> J
  M -- "aprueba, revisa, tablero (web/app)" --> J
  H -- "configura, corrige, exporta (web)" --> J
  A -- "consulta y exporta (web)" --> J
  P -- "opera la plataforma (consola)" --> J
  J -- "paquete de exportación firmado (lo entrega RH)" --> X
  X -- "verifica con jornada-verify / página pública" --> J
  J --> APN
  J --> EM
  J --> SMS
  J --> ATT
  J -.-> NOM
  J -.-> FACE
  J -- "archivos de incidencias (RH los descarga)" --> PAY
```

### 2.2 Contenedores (C4 nivel 2)

```mermaid
flowchart TB
  classDef person fill:#08427b,color:#fff
  classDef ctr fill:#438dd5,color:#fff,stroke:#2e6295
  classDef db fill:#2f6f9f,color:#fff,stroke:#1d4a6b
  classDef ext fill:#999,color:#fff

  subgraph Clients["Clientes"]
    MOB["App móvil<br/>[Expo SDK 58, React Native 0.88, TS]<br/>offline-first, cola SQLCipher,<br/>llave de dispositivo (Keystore/Secure Enclave)"]:::ctr
    KIO["App kiosco<br/>[Expo, tablet Android/iPadOS]<br/>QR rotativo HMAC, PIN/credencial,<br/>selfie-evidencia, cola offline"]:::ctr
    SPA["Web SPA<br/>[React 19 + Vite + TS]<br/>trabajador, jefe, RH, admin, consola"]:::ctr
    CLI["jornada-verify<br/>[.NET tool / binario]<br/>verificación independiente"]:::ctr
  end

  subgraph Azure["Azure Mexico Central (3 zonas de disponibilidad)"]
    AGW["Application Gateway WAF_v2<br/>[zone-redundant]<br/>TLS 1.2+/1.3, OWASP CRS, rate limit por IP"]:::ctr
    subgraph ASP["App Service Plan Premium v3 Linux (zone-redundant, ≥2 instancias)"]
      API["Jornada.Api<br/>[ASP.NET Core 10]<br/>REST /api/v1 + BFF (cookie) + SPA estática<br/>+ verificación pública /verify"]:::ctr
      IDP["Jornada.Identity<br/>[ASP.NET Core Identity + OpenIddict 7]<br/>OIDC/OAuth2, MFA, passkeys, OTP,<br/>activación, private_key_jwt kioscos"]:::ctr
      WRK["Jornada.Worker<br/>[.NET 10 Generic Host]<br/>despachador outbox, Hangfire, anclaje diario,<br/>recálculo, notificaciones, exportaciones, retención"]:::ctr
    end
    SQL[("Azure SQL Database General Purpose (vCore)<br/>[zone-redundant, backups ZRS; ruta a Hyperscale]<br/>esquemas por módulo, RLS por TenantId,<br/>outbox, hangfire")]:::db
    BLOB[("Blob Storage ZRS<br/>selfies cifradas, adjuntos, exportaciones,<br/>importaciones, tzdb, mapas base")]:::db
    WORM[("Blob Storage ZRS — cuenta separada<br/>política de inmutabilidad bloqueada (WORM)<br/>anclajes diarios")]:::db
    KV["Key Vault<br/>KEK por tenant, llave de firma de exportaciones,<br/>certificados OpenIddict"]:::ctr
    MON["Log Analytics + Application Insights<br/>[workspace en Mexico Central]<br/>OpenTelemetry, sin datos personales"]:::ctr
    ACR["Container Registry"]:::ctr
  end

  APN["APNs / FCM"]:::ext
  ACS["ACS Email (datos: EE. UU.)"]:::ext
  SMSP["Proveedor SMS OTP"]:::ext
  GPI["Google Play Integrity API"]:::ext

  MOB -- "HTTPS JSON, Bearer (OIDC Code+PKCE)" --> AGW
  KIO -- "HTTPS, Bearer (client_credentials + private_key_jwt)" --> AGW
  SPA -- "HTTPS, cookie __Host- + cabecera X-CSRF" --> AGW
  CLI -.->|opcional: descarga anclajes públicos| AGW
  AGW --> API
  AGW --> IDP
  API -- "EF Core / SqlClient (identidad administrada)" --> SQL
  IDP --> SQL
  WRK --> SQL
  API --> BLOB
  WRK --> BLOB
  WRK -- "escritura única" --> WORM
  API -.->|lectura de anclajes| WORM
  API --> KV
  IDP --> KV
  WRK --> KV
  API --> MON
  IDP --> MON
  WRK --> MON
  WRK --> APN
  WRK --> ACS
  IDP --> SMSP
  API --> GPI
```

Notas: (1) todo el tráfico de entrada pasa por Application Gateway; las apps de App Service tienen el acceso público deshabilitado y reciben por *private endpoint* (§18.3). (2) SQL, Storage y Key Vault solo por *private endpoint*. (3) No hay broker de mensajes en el MVP (ADR-011) ni caché distribuida; ambos tienen ruta de adopción definida.

---

## 3. Estilo arquitectónico y estructura

### 3.1 Monolito modular vs. microservicios

| Criterio | Monolito modular (elegido) | Microservicios |
|---|---|---|
| Consistencia del registro (marcaje + cadena + outbox en una transacción) | Transacción SQL local | Sagas y consistencia eventual en el punto más sensible |
| Equipo (1 dueño backend + agentes de IA) | Un repo, un build, un despliegue, depuración local | Varios pipelines, contratos de red, trazas distribuidas obligatorias |
| Costo Azure en MVP | 1 plan App Service, 1 base | N servicios × zonas × entornos |
| Escala (año 3: ~1,000 marcajes/s en ráfaga, RNF-005) | Escala horizontal de procesos sin estado; la BD es el límite y se escala vertical (GP → Hyperscale, ADR-019) | Mismo límite de BD si se comparte; si no, más complejidad |
| Evolución | Módulos con fronteras verificadas; extraíbles a servicio si un módulo lo justifica (p. ej., `Notifications`) | — |

Decisión: **ADR-001**. Regla de extracción futura: un módulo se extrae solo si tiene necesidad de escala o de despliegue independiente medida, y ya se comunica exclusivamente por contratos y eventos.

### 3.2 Bounded contexts y módulos

| Módulo .NET (`Jornada.Modules.*`) | Esquema SQL | RF que cubre | Responsabilidad | Agregados principales (glosario 02) |
|---|---|---|---|---|
| `Platform` | `plat` | PLT, RF-AUT-006 (plantillas) | Tenants, planes, funciones, medición, catálogo normativo versionado, acceso asistido de soporte | `Tenant`, `Plan`, `Subscription`, `RegulatoryParameterSet`, `SupportAccessGrant` |
| `Organization` | `org` | ADM-001..012, 015, 016 | Razones sociales, centros, geocercas, áreas, equipos (membresía múltiple con vigencia, D38), trabajadores, relaciones laborales, jefe directo (uno vigente a la vez, con historial, D38), roles con alcance (incluido `ExecutiveViewer`, D40), grupos de políticas, kioscos | `Employer`, `WorkSite`, `Geofence`, `Department`, `Team` (+ `TeamMembership`), `Employee`, `Employment`, `ManagerAssignment`, `RoleAssignment`, `PolicyGroup`, `Kiosk` |
| `Compliance` | `compl` | ADM-013, 014, 017 (consulta), 018; AUT-008; PRV ARCO | Convenio, aviso de privacidad, consentimientos, DPA, ARCO, retención, bloqueo, legal hold, bitácora de auditoría | `TimeRecordingAgreement`, `AgreementAcceptance`, `PrivacyNotice`, `Consent`, `RetentionPolicy`, `LegalHold`, `ArcoRequest`, `AuditEntry` |
| `Scheduling` | `sched` | TUR, MOD | Horarios, turnos, rotaciones, festivos, modalidad efectiva del día, viajes, domicilio de teletrabajo | `WorkSchedule`, `Shift`, `ShiftRotation`, `ScheduleAssignment`, `HolidayCalendar`, `WorkModeAssignment`, `HybridPattern`, `BusinessTrip` |
| `TimeTracking` | `time` | MAR, VER, COR | Marcajes, verificación, señales de riesgo, revisión, dispositivos, correcciones y su aceptación | `Punch`, `PunchAttempt`, `PunchReview`, `RiskSignal`, `EmployeeDevice`, `PunchCorrection` |
| `Attendance` | `att` | Cálculo de jornada (03), MAR-010, INC-002, INC-003, INC-011, AUS-006, HEX-002, COR-009, INT-001 | `WorkdayRecord` derivado, faltantes, retardos y faltas detectados, **avisos de retardo, salida anticipada e inasistencia** (ADR-020), justificaciones, horas extra detectadas, resumen semanal y caso de objeción (D29, D37), cierre de periodo | `WorkdayRecord`, `MissingPunch`, `LateArrivalNotice`, `AbsenceNotice`, `Justification`, `OvertimeRecord`, `Timesheet`, `TimesheetAcknowledgement`, `TimesheetObjectionCase`, `PayPeriod` |
| `Requests` | `req` | INC (solicitudes), VAC, AUS, HEX (solicitudes), bandeja unificada | Solicitudes con rutas de aprobación, delegaciones, saldos de vacaciones; **motor de aprobaciones de todos los módulos** publicado como puerto `Requests.Contracts.Approvals` (ADR-020) | `Request` y derivados, `ApprovalRoute`, `ApprovalStep`, `ApprovalDelegation`, `VacationBalance` |
| `Reporting` | `rep` | REP, AUT-001..005, INT-002/003 | Hechos diario y semanal, hechos de casos, agregados por unidad y periodo materializados desde el MVP y snapshots de cierre (04 §2), tableros, exportaciones asíncronas, exportación para autoridad, layouts de nómina | `DailyEmployeeFact`, `WeeklyEmployeeFact`, `PeriodUnitFact`, `ExportJob`, `PayrollExportLayout` |
| `Notifications` | `notif` | NOT | Notificaciones in-app, push, correo, preferencias, desconexión, escalamientos | `Notification`, `NotificationDelivery`, `NotificationPreference`, `DeviceToken` |
| `Integrity` | `integ` | MAR-017, AUT-003/004, NRM-012 | Cadena de hashes, anclaje diario WORM, verificación, firma de manifiestos | `LedgerEntry`, `ChainHead`, `DailyAnchor` |
| *(host)* `Jornada.Identity` | `identity` | ADM-008 (activación), AUT de acceso, INT-006 (F2) | Usuarios, membresías por tenant, MFA, OIDC | `User`, `TenantMembership` |

Agrupación en bounded contexts: **Plataforma** (`Platform`), **Organización y cumplimiento** (`Organization`, `Compliance`), **Planeación** (`Scheduling`), **Registro** (`TimeTracking`, `Integrity`), **Jornada calculada** (`Attendance`), **Solicitudes** (`Requests`), **Información** (`Reporting`), **Comunicación** (`Notifications`), **Identidad** (host aparte).

### 3.3 Estructura de la solución

```
/                                   repo "jornada" (monorepo)
├─ Jornada.slnx                     solución (.slnx es el formato por defecto del SDK de .NET 10)
├─ Directory.Build.props            net10.0, C# 14, Nullable, TreatWarningsAsErrors, analizadores
├─ Directory.Packages.props         versiones centralizadas (Central Package Management)
├─ global.json                      SDK .NET 10 fijado
├─ compose.yaml                     desarrollo local con Docker Compose: SQL Server 2022 + Azurite (D53)
├─ src/
│  ├─ Hosts/
│  │  ├─ Jornada.Api/               REST + BFF + SPA (wwwroot) + /verify; Minimal APIs
│  │  ├─ Jornada.Identity/          OpenIddict server + Razor Pages de login/MFA/activación
│  │  ├─ Jornada.Worker/            outbox dispatcher, Hangfire server, jobs
│  │  ├─ Jornada.DbMigrator/        aplica migraciones EF + scripts de seguridad (solo en pipeline)
│  │  └─ Jornada.ServiceDefaults/   OpenTelemetry, health checks, resiliencia, redacción
│  ├─ BuildingBlocks/
│  │  ├─ Jornada.SharedKernel/      Entity, ValueObject, Result/Error, IDs fuertes, IDomainEvent
│  │  ├─ Jornada.Application/       ICommandHandler/IQueryHandler, ITenantContext, IUserContext, IUnitOfWork
│  │  └─ Jornada.Infrastructure/    EF Core base (TenantDbContext), interceptores RLS, outbox/inbox,
│  │                                cifrado de sobre (IFieldEncryptor), Blob, Key Vault, Hangfire, tiempo
│  ├─ Modules/
│  │  ├─ Platform/        Jornada.Modules.Platform  +  Jornada.Modules.Platform.Contracts
│  │  ├─ Organization/    Jornada.Modules.Organization  +  .Contracts
│  │  ├─ Compliance/      …                              +  .Contracts
│  │  ├─ Scheduling/      …                              +  .Contracts
│  │  ├─ TimeTracking/    …                              +  .Contracts
│  │  ├─ Attendance/      …                              +  .Contracts
│  │  ├─ Requests/        …                              +  .Contracts
│  │  ├─ Reporting/       …                              +  .Contracts
│  │  ├─ Notifications/   …                              +  .Contracts
│  │  └─ Integrity/       …                              +  .Contracts
│  └─ Tools/
│     ├─ Jornada.Verifier/          librería de verificación (sin dependencias de la plataforma)
│     └─ Jornada.Verifier.Cli/      dotnet tool "jornada-verify" + binarios autocontenidos
├─ tests/
│  ├─ Jornada.ArchitectureTests/    ArchUnitNET: fronteras de módulos, capas, prohibiciones
│  ├─ Jornada.Modules.<X>.Tests/    unitarias por módulo (xUnit v3, Shouldly)
│  ├─ Jornada.IntegrationTests/     Testcontainers SQL Server: RLS, aislamiento, append-only, cadena
│  ├─ Jornada.Verifier.Tests/       vectores dorados + verificador Python de referencia en CI
│  └─ load/                         k6
├─ apps/  web/  mobile/  kiosk/     (§15)
├─ packages/  api-client/  device-keys/  offline-queue/  i18n/  shared/   (§15)
├─ db/security/                     RLS, permisos, triggers append-only (SQL idempotente)
├─ infra/                           Bicep (§18)
└─ docs/
```

**Estructura interna de un módulo** (un proyecto con tipos `internal`, carpetas por capa y por caso de uso):
```
Jornada.Modules.TimeTracking/
  Domain/            Punch.cs, PunchCorrection.cs, RiskSignal.cs, Verification/… (sin dependencias de infraestructura)
  Application/       Punches/RecordPunch/{RecordPunchCommand, Handler, Validator}.cs
                     Sync/SyncPunchBatch/…, Corrections/ProposeCorrection/…, Queries/…
  Infrastructure/    TimeTrackingDbContext.cs, Configurations/, Migrations/, Readers/
  Endpoints/         PunchEndpoints.cs (MapGroup("/api/v1/punches"))
  TimeTrackingModule.cs   AddTimeTrackingModule(IServiceCollection), MapTimeTrackingEndpoints()
Jornada.Modules.TimeTracking.Contracts/
  ITimeTrackingQueries.cs, IntegrationEvents/PunchRecorded.cs, Dtos/…
```

### 3.4 Dependencias permitidas

```mermaid
flowchart LR
  PLT[Platform] --> ORG[Organization]
  ORG --> COMP[Compliance]
  ORG --> SCH[Scheduling]
  ORG --> TT[TimeTracking]
  ORG --> REQ[Requests]
  ORG --> ATT[Attendance]
  ORG --> REP[Reporting]
  SCH --> TT
  SCH --> REQ
  SCH --> ATT
  TT --> ATT
  REQ --> ATT
  COMP --> ATT
  ATT --> REP
  TT --> REP
  REQ --> REP
  APR{{"Puerto de aprobaciones<br/>Requests.Contracts.Approvals"}}
  REQ ==>|implementa| APR
  TT -.->|OpenApprovalV1| APR
  ATT -.->|OpenApprovalV1| APR
  SCH -.->|OpenApprovalV1| APR
  INTG[Integrity]
  TT -.->|IIntegrityLedger| INTG
  COMP -.->|IIntegrityLedger| INTG
  ATT -.->|IIntegrityLedger| INTG
  REP -.->|manifiestos| INTG
  NOT[Notifications]
```
La flecha continua `A → B` significa "B puede consumir el **contrato** de A" (consultas síncronas de `A.Contracts`, comandos publicados por A o eventos de integración de A); ese grafo es **acíclico**. `Platform.Contracts` (parámetros normativos, *feature flags*, registro de verificación pública) y la parte de retención de `Compliance.Contracts` (`ILegalHoldQueries`, `IRetentionPolicyQueries`, eventos `LegalHoldPlacedV1`/`LegalHoldReleasedV1`, que usan los `IRetentionHandler` de cada módulo) son consumibles por todos (se omiten esas flechas); `Platform` y `Compliance` no consumen a los módulos de negocio. Las flechas punteadas hacia el **puerto de aprobaciones** (ADR-020) significan "usa el puerto": `TimeTracking`, `Attendance` y `Scheduling` envían `OpenApprovalV1`/`CancelApprovalV1` y consumen `ApprovalDecidedV1`, e implementan `IApprovalSubjectProvider`; es la **única** parte de `Requests.Contracts` que pueden referenciar, y `Requests` nunca referencia sus contratos. Por eso los avisos de retardo, salida anticipada e inasistencia viven en `Attendance` (06 §3.7). Por la flecha `TT → ATT`, las correcciones que resuelven un caso de objeción del resumen semanal (RN-169) las crea Attendance con un puerto de `TimeTracking.Contracts`, después de validar el caso; TimeTracking no lee Attendance y `POST /corrections` no acepta el vínculo con un caso (ADR-IMP-014). **`Requests` → `Scheduling` para aprobar (resolución del dueño del 19-dic-2026, PA-F2-004-4; ADR-020 §2):** el motor de aprobaciones solo consulta de `Scheduling.Contracts` el **calendario del aprobador** (su horario en su zona IANA y los festivos que le aplican, para el reloj laborable de RN-203), por un contrato acotado que recibe al aprobador y un intervalo y no devuelve nada del sujeto; nunca lee de `Scheduling` datos del sujeto para aprobar, que siguen llegando por el puerto (`IApprovalSubjectProvider`). Si el contrato existente expone más de lo requerido (hoy `ISchedulingQueries.GetDayContextAsync` da la modalidad, la zona y el horario de cualquier trabajador), la operación se aísla en una interfaz específica de `Scheduling.Contracts`, y la regla 6 lo verifica antes de introducir la dependencia. `Notifications` consume eventos de todos y nadie depende de él salvo por `INotificationRequests` (contrato). `Integrity` no depende de ningún módulo de negocio. Con la misma lógica de puerto, `Reporting.Contracts.Exports` (`RequestExportV1`) lo usan `Compliance` (acceso ARCO) y `TimeTracking` (constancia del trabajador) sin depender del resto de `Reporting`.

| Módulo | Puede consumir contratos de | Puerto de aprobaciones | Transversales |
|---|---|---|---|
| `Platform` | — | — | — |
| `Organization` | Platform | — | Integrity (bitácora), Notifications |
| `Compliance` | Platform, Organization | — | Integrity, Notifications |
| `Scheduling` | Platform, Organization | Usa (`WorkModeException`, `BusinessTrip`) | Notifications |
| `TimeTracking` | Platform, Organization, Scheduling | Usa (`PunchCorrection` pedida por el trabajador) | Integrity, Notifications |
| `Requests` | Platform, Organization, Scheduling (para aprobar, solo el calendario del aprobador: ADR-020 §2) | **Implementa** | Notifications |
| `Attendance` | Platform, Organization, Scheduling, TimeTracking, Requests, Compliance | Usa (`OvertimeRecord`, `Justification`) | Integrity, Notifications |
| `Reporting` | Platform, Organization, TimeTracking, Requests, Attendance | — | Integrity (manifiestos), Notifications |
| `Integrity` | — (solo `SharedKernel`) | — | — |
| `Notifications` | Eventos de todos; consultas de destinatarios a Organization | — | — |

Reglas verificadas en CI (`Jornada.ArchitectureTests`):
1. Un módulo solo referencia `SharedKernel`, `Application`, `Infrastructure` y proyectos `*.Contracts` de otros módulos. **Nunca** el proyecto interno de otro módulo.
2. `Domain/` no referencia EF Core, ASP.NET Core ni Azure SDK.
3. Ninguna clase de un módulo accede a tablas de otro esquema (los `DbContext` mapean solo su esquema; prueba sobre el modelo EF).
4. Prohibidos en todo el repo: `MediatR`, `MassTransit`, `AutoMapper`, `FluentAssertions` (cambiaron a licencias comerciales en 2025); `Polly` solo transitivo vía `Microsoft.Extensions.Http.Resilience` (cuota de mantenimiento para referencias directas desde nov-2026). Las licencias se revisan por dependencia en el PR, sin escáner en CI (D52), contra la lista de §3.4.1.
5. Prohibido `FromSqlRaw` con interpolación; SQL crudo solo con `FromSql($"...")` parametrizado o Dapper en clases `*Reader` revisadas. El SQL de infraestructura escrito a mano (fijar el contexto de sesión, aplicar los scripts de `db/security`, leer el catálogo en el DbMigrator) también vive en clases `*Reader`: los valores van como parámetros y los identificadores que salen del catálogo se citan con corchetes escapados, nunca se interpolan valores.
6. El grafo de referencias a `*.Contracts` coincide con la tabla anterior (`ContractWhitelist` de `Jornada.ArchitectureTests`) y no tiene ciclos; desde `TimeTracking`, `Attendance` y `Scheduling` solo se referencian tipos de `Requests.Contracts.Approvals`; todo `subjectType` de `ApprovalStep` tiene un `IApprovalSubjectProvider` registrado; el motor de aprobaciones de `Requests` solo usa de `Scheduling.Contracts` el contrato acotado del calendario del aprobador, y agregarlo no crea ciclos (ADR-020; TST-089).

#### 3.4.1 Licencias de dependencias (D52)

No hay escáner de licencias en CI (la revisión de dependencias de GitHub requiere GitHub Code Security, que una cuenta personal no ofrece). Cada dependencia directa nueva de lo que se despliega o se distribuye (paquete NuGet o npm, imagen base de un contenedor propio, fuente tipográfica, ícono, imagen o conjunto de datos), y cada actualización de **versión mayor** de una que ya está (así cambian las licencias, como pasó con los paquetes de la regla 4), se declara en su PR con licencia SPDX y justificación (AGENTS.md regla 4), y la revisan el dueño y la revisión por agentes (gate G2b de 10 §5.1) contra esta lista. La lista es propuesta del coordinador y revisable (D46); se reevalúa cuando haya una organización con GitHub Code Security o antes de GA. **Cambios de licencia en dependencias ya aceptadas:** el dueño decidió (18-nov-2026) que debe existir una **revisión por IA** que detecte cuándo una dependencia deja de ser gratuita (o pasa a una licencia no permitida) y **busque alternativas**, y aprobó su diseño el mismo día: el workflow programado `license-watch.yml` (ya en `main` y ejercitado en GitHub, ver al final de este párrafo) corre cada semana y a demanda, con los permisos **por job** (05 §18.4): `detect` con `contents: read`; `analyze`, el único job con el modelo, con solo `contents: read` y **sin escritura**, ni siquiera por la GitHub App: el agente corre con el token del propio job (`github_token: ${{ github.token }}`), porque sin ese parámetro `claude-code-action` cambia el token OIDC por el token de instalación de la App de Claude, que trae permisos de escritura aunque el bloque `permissions` del job no los tenga; por eso `analyze` tampoco lleva `id-token: write`; y `report`, que crea los issues y no usa el modelo, con `contents: read` e `issues: write`. Nunca se dan al nivel del workflow: el agente lee texto no confiable de los paquetes y no puede recibir `issues: write`. (1) Un script lee las dependencias directas y su versión en uso: en NuGet, `Directory.Packages.props` (los `PackageVersion`, que tienen prioridad) y los `*.csproj`; en npm, la versión **declarada** en los `package.json` del workspace (la mínima de un rango, con los alias `npm:` revisados con el paquete real; leer las versiones resueltas de `pnpm-lock.yaml` es una mejora pendiente) y, si la versión no es exacta (propiedades de MSBuild, rangos sin versión), solo revisa la última publicada. Consulta el registro público (NuGet, npm) y compara la licencia de la **versión en uso** con la de la **última publicada**, sea cambio mayor, menor o de parche, sin depender de los PR de Dependabot. (2) Las licencias que NuGet declara como archivo (`file:`) llevan la huella SHA-256 del texto del archivo (`file:LICENSE.md#sha256:…`), para que un cambio de términos bajo el mismo nombre también avise; en npm, `SEE LICENSE IN …` se compara solo por el texto declarado (hueco conocido). Marca si la licencia cambió, si la de la última versión no está en una fila permitida o con condición de esta lista, o si no puede determinarla (falla hacia el lado seguro). (3) Solo si marca algo interviene el agente de IA, con los datos del script: redacta qué cambió, qué categoría de esta lista pasa a ser, alternativas, costo aproximado de migrar y recomendación; la licencia de cada alternativa la confirma el script contra el registro, no el agente, y los textos de los paquetes se tratan como datos no confiables. (4) La salida es un *issue* con etiqueta `licencia` y marcador oculto contra duplicados; aceptar la licencia nueva (una entrada en `.github/license-watch.accepted.json`, con la huella si es de archivo) o migrar lo decide el dueño y se documenta en un ADR. No cubre las dependencias transitivas ni lo que no es un paquete (fuentes, íconos, datos), que siguen revisándose en el PR, ni el umbral de ingresos de QuestPDF (SUPUESTO A-07), que no figura en ningún registro: su alerta es un criterio de salida del piloto hacia GA en 10 §2.5. Dependabot, `tools/check_banned_packages.py` y la revisión por agentes no detectan ese cambio (esta última no corre en los PR de Dependabot, D52, y las actualizaciones menores y de parche no se revisan en el PR): lo detecta `license-watch.yml`. **Ejercitado en GitHub:** el simulacro manual con `dry_run` del 19-nov-2026 (ejecución 44600468115 sobre una rama desechable con `ag-grid-enterprise`, `highcharts` y `react`) revisó 3 dependencias y marcó solo las dos comerciales, el análisis por IA propuso alternativas cuya licencia confirmó el script, y redactó los dos issues sin crearlos; la ejecución programada del 1-dic-2026 en `main` (46572162577, sin `dry_run`) creó los issues #64–#66 por la licencia `file:` de los tres paquetes de Hangfire, y la del 8-dic-2026 (47975506694) no los duplicó ("0 issues por crear (3 ya tenían uno)"). Esos tres issues se cerraron el 23-dic-2026: el dueño aceptó la huella de licencia `file:LICENSE.md#sha256:2193a68f969523d7` en `.github/license-watch.accepted.json` con referencia a ADR-012 y alcance de solo servidor, sin modificación ni distribución. La evidencia son los registros de esas ejecuciones; sus artefactos se conservaban 7 días.

| Categoría | Licencias | Regla |
|---|---|---|
| Permitidas | MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, 0BSD, Zlib, Unlicense, CC0-1.0 | Sin condiciones adicionales |
| Permitida solo para fuentes tipográficas | OFL-1.1 (SIL Open Font License; p. ej. `Inter`, 09 §2) | Autoalojadas, sin vender la fuente por separado |
| Con condición | MPL-2.0 (copyleft de archivo) | Sin modificar los archivos MPL; si se modifican, publicar su fuente |
| Con condición | CC-BY-4.0 (íconos e ilustraciones) | Atribución donde corresponda |
| Con condición | LGPL-3.0 (núcleo de Hangfire, ADR-012) | Solo en el servidor, sin modificarla y sin distribuirla: nunca en la app móvil, el kiosco ni el *bundle* web |
| Con condición | ODbL (datos de OpenStreetMap, D45) | Atribución visible en el mapa |
| Con condición | QuestPDF Community | Gratis mientras los ingresos anuales sean < US$ 1 M (SUPUESTO A-07); después, licencia Professional |
| Prohibidas sin ADR | AGPL, GPL, SSPL, OSL, EUPL, RPL, CPAL, BUSL, Elastic-2.0, CC-BY-NC, PolyForm-Noncommercial y cualquier licencia comercial o *source-available* | Los paquetes que cambiaron a licencia comercial están además en la regla 4 |
| No listada | Cualquier licencia que no aparezca en una fila | La decide el dueño en el PR; hasta entonces no entra |
| Herramientas y servicios de prueba o desarrollo que no se distribuyen | k6 (AGPL-3.0); SQL Server 2022 en contenedor (Testcontainers y Docker Compose; términos de Microsoft, solo para pruebas y desarrollo) y Azurite | Solo en CI o en desarrollo local: nunca como dependencia del código ni dentro de una imagen que se despliegue |

**Alcance.** La lista aplica a las dependencias directas de lo que se despliega o se distribuye. No aplica a: (a) los paquetes del sistema operativo de las imágenes base (Debian, Ubuntu o Azure Linux bajo `mcr.microsoft.com/dotnet/*`), que cubre Trivy (SEC-050); (b) los servicios gestionados de Azure, que se rigen por sus términos de servicio; (c) la infraestructura de pruebas y desarrollo que no se despliega ni se distribuye (última fila de la tabla).

### 3.5 Contratos internos, CQRS ligero y eventos

- **Comandos** (`ICommand<TResult>` + `ICommandHandler<,>`): cargan agregados con EF Core, aplican invariantes, guardan y escriben al outbox **en la misma transacción**. Devuelven `Result<T>` (errores tipados → Problem Details, §14).
- **Consultas** (`IQuery<TResult>` + `IQueryHandler<,>`): `AsNoTracking` + proyección a DTO; consultas pesadas con Dapper en `*Reader`. Usan la conexión de lectura (`IReadDbConnectionFactory`, cadena `SqlRead`), que en el MVP apunta al **primario** (D23: sin réplicas legibles en General Purpose) y tras migrar a Hyperscale a una réplica `ApplicationIntent=ReadOnly` sin cambiar código (§11.3).
- **Despachador propio** (~150 líneas en `Jornada.Application`): resolución por DI, *decorators* para validación, transacción, auditoría y métricas. Sin MediatR.
- **Consultas entre módulos**: interfaces en `*.Contracts` (p. ej. `IOrganizationQueries.GetPunchContext(employeeId, instant)` devuelve relación laboral vigente, centro, regla de verificación efectiva y geocercas vigentes). Implementación en el módulo dueño; solo lectura; cacheables.
- **Eventos de dominio** (`IDomainEvent`): dentro del módulo, despachados por un interceptor de `SaveChanges` antes del commit (misma transacción).
- **Eventos de integración** (`record` en `*.Contracts/IntegrationEvents`, versionados `PunchRecordedV1`): se escriben al **outbox** en la transacción y se entregan *at-least-once* tras el commit (§9). **Solo IDs y enumeraciones, nunca datos personales** (el consumidor consulta lo que necesita).
- **Unidad de trabajo compartida**: un comando usa **una conexión y una transacción SQL** (`IUnitOfWork`); los `DbContext` de módulo que participan (el propio, `Integrity` para el ledger, la tabla de outbox) se enlistan con `Database.UseTransaction`. Es la única excepción al aislamiento de esquemas y está limitada a `IIntegrityLedger` y `IOutbox`.

---

## 4. Multi-tenancy

### 4.1 Modelo

- **Base de datos compartida, esquema compartido**, columna `TenantId uniqueidentifier NOT NULL` en **toda** tabla de negocio, primera columna de la clave agrupada o de un índice que la incluya (ADR-002).
- **Tablas de infraestructura sin RLS** (`outbox.*`, `hangfire.*`, `plat.*`, `identity.*`): **prohibido** guardar en ellas datos personales de trabajadores (solo IDs y metadatos). Accesibles solo por los principales que las necesitan (§4.4).

### 4.2 Row-Level Security con `SESSION_CONTEXT`

```sql
-- db/security/010_rls.sql (idempotente; lo aplica Jornada.DbMigrator)
CREATE FUNCTION Security.fn_TenantPredicate(@TenantId uniqueidentifier)
RETURNS TABLE WITH SCHEMABINDING AS
RETURN SELECT 1 AS Allowed
WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
GO
-- Generado por script para cada tabla con columna TenantId:
ALTER SECURITY POLICY Security.TenantIsolation
  ADD FILTER PREDICATE Security.fn_TenantPredicate(TenantId) ON [time].[Punch],
  ADD BLOCK  PREDICATE Security.fn_TenantPredicate(TenantId) ON [time].[Punch] AFTER INSERT,
  ADD BLOCK  PREDICATE Security.fn_TenantPredicate(TenantId) ON [time].[Punch] AFTER UPDATE,
  ADD BLOCK  PREDICATE Security.fn_TenantPredicate(TenantId) ON [time].[Punch] BEFORE UPDATE;
```
- **Sin excepción de "superusuario" en el predicado.** Ningún principal de aplicación cruza tenants en tablas de negocio: los procesos multi-tenant (anclaje, retención, recálculo masivo) **iteran tenants** y abren un alcance por tenant. Si no hay `TenantId` en la sesión, las tablas de negocio devuelven cero filas (falla cerrado).
- **Cobertura verificada**: prueba de integración que compara `sys.security_predicates` con todas las tablas que tienen columna `TenantId` **fuera de los esquemas exentos** `plat`, `identity`, `outbox`, `hangfire` (filtro + 3 bloqueos cada una; una tabla de historia temporal o de ledger, solo el filtro: 06 §4.2); las tablas exentas con `TenantId` están listadas explícitamente en 06 §4.2 y una prueba falla si aparece una nueva no listada; el pipeline falla si una tabla nueva no está cubierta (SEC-002). Si una tabla usa *temporal tables*, su tabla de historia también se agrega con el filtro (08 §4.7); SQL Server no admite predicados de bloqueo sobre ella (error 33510).
- Restricciones de Microsoft que adoptamos: nada de vistas indexadas sobre tablas con RLS; CDC/Change Tracking deshabilitados; ningún principal de aplicación con `ALTER ANY SECURITY POLICY`.

### 4.3 Cómo se fija el contexto

**Por request (API):**
1. `TenantResolutionMiddleware` toma `tenant_id` **solo** del token validado (claim) o de la cookie de sesión BFF; nunca de cabeceras, ruta o cuerpo. Rutas `/api/v1/{…}` que reciben IDs de otro tenant devuelven **404**.
2. `ITenantContext` (scoped, respaldado por `AsyncLocal`) expone `TenantId`.
3. `TenantSessionContextInterceptor : DbConnectionInterceptor` ejecuta en **cada apertura de conexión** `EXEC sys.sp_set_session_context @key=N'TenantId', @value=@t, @read_only=1;`. El pool de conexiones limpia el contexto con `sp_reset_connection`, así que fijarlo en cada apertura es obligatorio. Para ahorrar viajes, el `IUnitOfWork` abre la conexión una vez por comando.
4. **Filtros globales de EF Core** (filtro con nombre `"Tenant"` de EF Core 10) en todas las entidades `ITenantOwned`, y un interceptor de `SaveChanges` que estampa `TenantId` en entidades nuevas y lanza excepción si no coincide con el contexto. No usar `AddDbContextPool` con interceptores que dependan del scope.

**En el Worker:** cada mensaje de outbox y cada job de Hangfire lleva `TenantId` en sus argumentos. Un filtro de Hangfire (`TenantJobFilter`) y el despachador de outbox crean un scope de DI y un `TenantScope.Begin(tenantId)` antes de ejecutar el handler. Los jobs de plataforma (p. ej. `AnchorDailyRootsJob`) solo leen `plat.Tenant` (sin RLS) y encolan un job por tenant.

### 4.4 Principales de base de datos (SEC-004)

| Principal (usuario contenido de Entra = identidad administrada) | Usado por | Permisos |
|---|---|---|
| `jornada_api` | Jornada.Api | DML sobre esquemas de negocio; `DENY UPDATE, DELETE` sobre tablas append-only; `INSERT, SELECT` en `outbox`; sin DDL |
| `jornada_identity` | Jornada.Identity | DML solo en esquema `identity`; `SELECT` sobre vistas mínimas de `org` vía procedimiento (estado de membresía) |
| `jornada_worker` | Jornada.Worker | Igual que `jornada_api` + `hangfire`, `outbox` (UPDATE de estado) |
| `jornada_retention` | Jobs de retención y baja de tenant (en Worker, conexión separada) | Solo `EXECUTE`, procedimiento por procedimiento, sobre los procedimientos firmados de `retention` (`usp_PurgeTenant`, `usp_DissociateEmployee`…), auditados. **D56 prevalece** sobre la excepción de DML directo en las tablas suprimibles (resolución del dueño del 19-dic-2026; 06 §8): toda supresión, también la de esas tablas, y todo el acceso de la tubería de datos personales (`PA-021-19`: `identity.TenantMembership`, `compl.RetentionRun`, `compl.ArcoRequest`, `compl.ArcoResolution`, `compl.ArcoCommandRun`, `compl.LegalHold`, `compl.LegalHoldCategory` y `compl.PurgeLogEntry`; además, confirmado por el dueño el 22-dic-2026, las adscripciones de `org` estrictamente necesarias para `IsHeld()` y la bitácora `compl.AuditEntry`, `compl.AuditEntryNetwork` e `integ.AuditChainHead`, con el hash de `jornada-audit/v1` calculado en C# y la cabeza, la entrada y el avance de la cadena en la misma transacción) pasan por esos procedimientos, sin DML, lectura ni `INSERT` directos. **Diferencia transitoria:** el generador de permisos aún concede `SELECT`, `UPDATE` y `DELETE` directos sobre las tablas suprimibles, hasta migrar consumidores y permisos de forma coordinada; mientras la conserve, no se habilitan purgas reales con el rol (resolución del dueño del 22-dic-2026; 06 §8). El esquema y sus procedimientos son de `jornada_retention_owner` (usuario `WITHOUT LOGIN`, distinto de `dbo`, del dueño de las tablas de negocio y de las identidades de esta tabla); el rol no delega la ejecución (`WITH GRANT OPTION`) ni tiene `ALTER`, `CONTROL` ni `IMPERSONATE`. Cada procedimiento lleva por **firma de módulo** solo los permisos que requiere (certificado por procedimiento, o compartido solo entre procedimientos con permisos efectivos idénticos por objeto y operación, la misma finalidad, el mismo ámbito de confianza y el mismo ciclo de rotación; inventario procedimiento–certificado–permisos en ADR-IMP-015, que el DbMigrator comprueba). `identity.TenantMembership` no tiene RLS: su procedimiento exige el contexto del tenant, lo coteja con el de la operación y filtra en SQL, porque la firma sola no aísla filas. Después de la última modificación de módulos, el DbMigrator verifica firmante, firma vigente, permisos efectivos y concesiones residuales; si no puede restablecer y comprobar las firmas, el despliegue se detiene (06 §9.1). Sin `EXECUTE AS OWNER` ni evasión de RLS. Condiciones y pruebas negativas: 06 §8, TST-119 |
| `jornada_reader` | Consultas de reportes y exportaciones (primario en el MVP; réplica de lectura solo tras migrar a Hyperscale, ADR-019) | `SELECT` |
| `jornada_migrator` | Pipeline (DbMigrator) | `db_owner` en ventana de despliegue; nunca en runtime |
| Break-glass (grupo Entra) | Emergencias | Elevación JIT con PIM, alerta inmediata (SEC-030) |

### 4.5 Protección contra fugas entre tenants

Capas: (1) RLS; (2) filtros EF; (3) IDs no adivinables (UUIDv7) y 404 en acceso cruzado; (4) **suite de aislamiento** generada desde el OpenAPI: para cada endpoint con IDs, llamar con token del tenant A usando IDs de B → 404/403; un endpoint sin cobertura rompe el pipeline (SEC-003); (5) cachés con llave que incluye `TenantId` (prueba unitaria sobre `ICacheKeyFactory`); (6) nombres de blobs con prefijo `{tenantId}/` y verificación de prefijo antes de leer; (7) alerta sobre errores 33504 (violación de predicado de bloqueo).

### 4.6 Alcance por razón social y por jerarquía

RLS cubre **solo** el tenant (08 SUPUESTO S-05). El alcance organizacional se aplica en la aplicación:
- `RoleAssignment(UserId, Role, ScopeType ∈ {Tenant, Employer, WorkSite, Department, Team, Self}, ScopeId, ValidFrom, ValidTo)`; el jefe obtiene alcance implícito por `ManagerId` (directo o cadena completa según política).
- Tablas de cierre `org.ManagerClosure(AncestorEmployeeId, DescendantEmployeeId, Depth)` y `org.DepartmentClosure`, mantenidas por el módulo `Organization` al cambiar jefes o áreas.
- `IScopeResolver.Resolve(user, permission)` → `EmployeeScope` (conjunto de predicados). Las consultas lo aplican con `.WhereInScope(scope)` (traduce a `EXISTS` sobre las tablas de cierre y asignaciones vigentes). Las autorizaciones por recurso usan `ScopeAuthorizationHandler` (`IAuthorizationService.AuthorizeAsync(user, employeeId, Permissions.ViewTimesheet)`).
- Principio para reportes históricos (detalle en 03/06): la vista operativa usa la estructura **vigente**; los reportes de periodo usan la estructura **vigente a la fecha del dato** (RF-REP-011, RF-ADM-005).

### 4.7 Base de datos dedicada (Fase 2)

- `plat.TenantDatabase(TenantId, Server, Database, Status)` y `ITenantConnectionResolver`: por defecto la base compartida; los tenants Empresarial pueden ir a una base dedicada (General Purpose, Hyperscale o pool elástico) en el mismo servidor lógico de Mexico Central.
- Mismo esquema, mismas migraciones (DbMigrator hace *fan-out*), **RLS sigue activo** como defensa en profundidad.
- Movimiento de tenant: copia por tenant (scripts de exportación por `TenantId`), verificación de cadenas en destino y conmutación con ventana de mantenimiento. Los anclajes WORM no cambian.

---

## 5. Integridad y valor probatorio

> Objetivo (08 §4.5, 01 §3.10): demostrar ante un perito (LFT 836-D) que (a) cada registro no se alteró después de capturarse, (b) existía en una fecha cierta, (c) cada corrección es un acto posterior, trazable y aceptado (o marcado "en disputa", D14), y (d) nadie, incluido nuestro DBA, puede reescribir la historia sin que se detecte.

### 5.1 Modelo de amenazas que atiende

| Actor | Ataque | Control |
|---|---|---|
| RH / admin del tenant | Editar o borrar marcajes, "limpiar" horas extra | No existe operación de edición (405); correcciones = eventos con aceptación; cadena |
| Operador de plataforma / DBA | `UPDATE` directo en SQL, reescribir la cadena completa | `DENY` + triggers; auditoría SQL de DML sobre tablas probatorias; anclajes en WORM fuera de su alcance (RBAC separado + política bloqueada) |
| Atacante con la base restaurada o copiada | Inyectar o quitar registros antiguos | Raíces diarias en WORM + cadena de anclajes; el verificador detecta la primera ruptura |
| Trabajador | Fabricar marcajes offline con fecha anterior | Firma de dispositivo con llave no exportable, `deviceSeq`, hora confiable monotónica (§6) |

### 5.2 Modelo append-only

- **Tablas probatorias, solo `INSERT`** (lista canónica y clasificación completa en 06 §5.1): `time.Punch`, `time.PunchAttempt`, `time.PunchAnnotation`, `time.PunchStatusChange`, `time.RiskSignal`, `time.PunchCorrectionEvent`, `att.TimesheetAcknowledgement`, `compl.AgreementAcceptance`, `compl.ConsentEvent`, `compl.AuditEntry`, `integ.LedgerEntry`, entre otras. Protección: `DENY UPDATE, DELETE` a `jornada_api`/`jornada_worker` + trigger `INSTEAD OF UPDATE, DELETE` que lanza error (salvo `retention.usp_PurgeTenant`, que valida principal y bandera de sesión). Auditoría SQL (`SCHEMA_OBJECT_ACCESS_GROUP` filtrada a esas tablas, UPDATE/DELETE) hacia Log Analytics con alerta inmediata.
- **Estado vigente = proyección**: `time.PunchView` (estado actual, último motivo, hora vigente tras correcciones) y `att.WorkdayRecord` son tablas mutables **reconstruibles** desde los eventos; no tienen valor probatorio propio.
- **Correcciones (D14, RF-COR-001..005)**: `PunchCorrection` es un agregado cuyo ciclo de vida (`PendingEmployee → Accepted | Rejected | NoResponse → EmployerResolved | Withdrawn`) se persiste como eventos `PunchCorrectionEvent`; el valor vigente se deriva de original + correcciones `Accepted`/`EmployerResolved`. Nunca se toca el `Punch`.
- **Lo que entra a la cadena** (`LedgerEntryType` v1; campos de `body` por tipo en 06 §5.3): `PunchRecorded`, `PunchAttemptRecorded`, `PunchStatusChanged`, `PunchSignalAdded`, `PunchAnnotationAdded` (nota del trabajador, D30), `CorrectionProposed`, `CorrectionResponded`, `CorrectionResolved`, `TimesheetAcknowledged`, `AgreementAccepted`, `ConsentRecorded`. **No entra** lo derivado (`WorkdayRecord`, métricas): se recalcula desde lo encadenado. La bitácora `AuditEntry` tiene **su propia cadena por tenant** (mismo algoritmo).

### 5.3 Forma canónica y algoritmo de hash (especificación `jornada-ledger/v1`)

- **Serialización canónica:** JSON canónico **RFC 8785 (JCS)** restringido: claves ASCII; valores `string`, `integer`, `boolean`, `null`, objetos y arreglos; **sin números de punto flotante** (distancias en metros enteros; coordenadas **nunca** van en claro) y enteros solo en el rango seguro ±(2⁵³−1) (valores mayores, como nanosegundos monotónicos, van como string). Fechas como string RFC 3339 en UTC con milisegundos (`2027-01-15T15:02:11.482Z`); IDs como UUID en minúsculas; binarios en base64url sin relleno. Con esa restricción, JCS coincide con `json.dumps(obj, sort_keys=True, separators=(",", ":"), ensure_ascii=False)` de Python, lo que permite un verificador independiente de ~150 líneas.
- **Hash de entrada:** `entryHash = SHA-256( prevHash ‖ UTF-8(JCS(entry)) )`, con `prevHash` de 32 bytes. Génesis: `prevHash₀ = SHA-256(UTF-8("jornada-ledger/v1|genesis|" + tenantId + "|" + employeeId))`.
- **Estructura de la entrada:**

```json
{"v":1,"tenant":"0193c1c4-…","employer":"0193c1c5-…","employee":"0193c1d0-…","seq":1842,
 "type":"PunchRecorded","source":"0193f2aa-…","recordedAt":"2027-01-15T15:02:11.482Z",
 "body":{"punchType":"ClockIn","channel":"App","clientPunchId":"0193f2a9-…","deviceId":"0193c1e2-…","deviceSeq":311,
  "occurredAt":"2027-01-15T15:01:58.120Z","occurredAtSource":"MonotonicEstimate",
  "deviceWallClock":"2027-01-15T09:02:30.000-06:00","receivedAt":"2027-01-15T15:02:11.470Z","offline":true,
  "referenceTz":"America/Mexico_City","captureTz":"America/Mexico_City",
  "methods":["Geofence","SelfieEvidence"],"geofence":{"result":"Outside","distanceM":300,"geofenceVersion":"0193a0…"},
  "qr":null,"ipCheck":null,"selfieSha256":"q1w2…","locationCommitment":"Zx9…","commentCommitment":null,
  "signals":["ClockSkewExceeded"],"status":"UnderReview","envelopeSha256":"8f3…","deviceSignature":"MEUCIQ…"}}
```

- **Ubicación en la cadena (D34):** el cuerpo canónico solo lleva el resultado de la geocerca, la versión evaluada y `distanceM` = distancia al borde **redondeada a 100 m** (0 si está dentro); es lo único de ubicación que sobrevive a la supresión de coordenadas a los 90 días. La distancia a 10 m que ve el revisor vive en `time.PunchLocation` (suprimible, 06).
- **Compromisos con sal** para datos suprimibles: `locationCommitment = HMAC-SHA256(key = salt₃₂, msg = UTF-8("lat=19.432608|lon=-99.133209|acc=12|fix=2027-01-15T15:01:55Z"))`; la sal aleatoria vive junto a las coordenadas cifradas en `time.PunchLocation`. Mientras existan, se demuestra que son las originales; al suprimirlas (90 días, D34, PRV-015) se borra también la sal y el compromiso queda irreversible (las coordenadas tienen poca entropía; sin sal serían recuperables por fuerza bruta). Igual para comentario libre (`commentCommitment`) e IP (`ipCommitment`). La selfie usa `SHA-256` de los bytes finales (alta entropía).
- **Versionado:** el campo `v` fija el esquema canónico; un cambio incompatible crea `v:2` y el verificador soporta todas las versiones. **Vectores dorados** (`tests/Jornada.Verifier.Tests/vectors/v1/*.json`) y el verificador Python corren en CI contra la implementación C#.

### 5.4 Cadena por (tenant, trabajador) — decisión

| Opción | Concurrencia en picos | Exportar un trabajador | Supresión / disociación | Veredicto |
|---|---|---|---|---|
| **(tenant, trabajador)** | Serialización solo por trabajador (sin contención entre trabajadores) | Cadena completa del trabajador sin datos de terceros | Se borra el vínculo persona↔`employeeId`; la cadena seudónima sigue verificable | **Elegida** |
| (tenant, día) | Serializa todas las inserciones del tenant: con 25,000 trabajadores en 15 min, contención en una fila | Requiere incluir hashes de otros trabajadores | Igual | Descartada |
| Global | Peor | Peor | Igual | Descartada |

NRM-012 ("encadenamiento por tenant/periodo + raíz diaria") se cumple con la cadena por trabajador **más** la raíz Merkle diaria por razón social (§5.6). La cadena sobrevive a transferencias entre razones sociales (O-1): cada entrada lleva el `employer` vigente.

### 5.5 Inserción concurrente y orden

Dentro de la transacción del comando (`IIntegrityLedger.AppendAsync`):
1. `SELECT LastSeq, LastEntryHash FROM integ.ChainHead WITH (UPDLOCK, ROWLOCK, HOLDLOCK) WHERE TenantId=@t AND EmployeeId=@e` (crea la fila con la génesis si no existe).
2. Calcula `entryHash` en la aplicación con `seq = LastSeq + 1`.
3. `INSERT integ.LedgerEntry` (clave agrupada única `(TenantId, EmployeeId, Seq)` → imposible bifurcar) y `UPDATE integ.ChainHead`.
4. Commit junto con el `Punch` y el outbox. El `seq` refleja el **orden de registro en servidor**, no la hora del hecho (los marcajes offline llegan después y conservan `occurredAt`).

Costo: 1 lectura con bloqueo + 2 escrituras por hecho; el bloqueo es por trabajador y prácticamente sin contención. El comprobante (RF-MAR-012) muestra los primeros 8 caracteres base32 de `entryHash`.

### 5.6 Raíz Merkle diaria por razón social y anclaje WORM

- **Lote diario:** día **UTC** de `recordedAt` (evita ambigüedades de zonas y horario de verano). `AnchorDailyRootsJob` corre a las **00:10 UTC** (18:10 hora del Centro del día anterior; cumple el "≤ 02:00 local" de SEC-007) y encola un job por tenant.
- **Hojas** (una por par razón social–trabajador con actividad ese día): `leaf = SHA-256(0x00 ‖ UTF-8(JCS({"employee":…,"seq":<último seq del día>,"entryHash":…})))`. Como la cadena enlaza todo lo anterior, probar la última entrada del día prueba todas las previas.
- **Árbol:** RFC 6962 §2.1 (Certificate Transparency): `node = SHA-256(0x01 ‖ L ‖ R)`, división en la mayor potencia de 2, hojas ordenadas por `employee` ascendente. Prueba de inclusión = *audit path* RFC 6962. Árbol vacío = `SHA-256("")`.
- **Documento de anclaje por tenant y día** (`anchor.json`, canónico JCS):
```json
{"v":1,"tenant":"…","date":"2027-01-15","basis":"UTC","prevAnchorSha256":"…",
 "employers":[{"employer":"…","leafCount":5321,"root":"…"}],
 "audit":{"seq":99812,"entryHash":"…"},"tenantRoot":"…",
 "generatedAt":"2027-01-16T00:10:42Z","generator":"Jornada.Worker/1.4.2"}
```
  `tenantRoot` = Merkle RFC 6962 de las raíces de razón social más la cabeza de la bitácora. `prevAnchorSha256` encadena los anclajes: un día faltante o reescrito se detecta. Se escribe un anclaje aunque no haya actividad.
- **Almacenamiento:** cuenta `stjornadaanchor<env>` (ZRS) **separada**, en grupo de recursos propio con *resource lock* `CanNotDelete` y *deployment stack* con `denySettings`; contenedor `anchors` con **política de inmutabilidad por tiempo bloqueada** (10 años, extensible; mínimo 1 día y máximo 146,000 días según Microsoft; un contenedor con política bloqueada solo puede borrarse vacío). Rutas: `anchors/v1/{tenantId}/{yyyy}/{MM}/{dd}/anchor.json` y `…/leaves/{employerId}.jsonl.gz` (hojas para recalcular). Solo la identidad del Worker tiene `Storage Blob Data Contributor` en ese contenedor; el DBA y los operadores no tienen rol de escritura. Soft delete activo antes de aplicar la política; *point-in-time restore* deshabilitado (incompatible con inmutabilidad).
- `integ.DailyAnchor` (SQL) guarda `anchorSha256`, ETag y versión del blob para búsqueda rápida; la fuente de verdad es el blob.
- **Raíz de plataforma (opcional, recomendado):** Merkle de `(tenantId hasheado, anchorSha256)` publicado en `https://verify.jornada.mx/anchors/platform/{date}` como testigo público (sin datos personales). Es el insumo natural para un sello RFC 3161 único diario (§5.10).
- Los archivos de hojas contienen UUIDs seudónimos y hashes. Se conservan con la política WORM aunque el trabajador se haya disociado: no son datos personales sin la tabla de correspondencia (que sí se suprime). Declararlo en el aviso de privacidad (dato disociado).

### 5.7 Verificación

| Mecanismo | Qué hace | Cuándo |
|---|---|---|
| `VerifyIntegrityJob` (interno) | Recalcula todas las entradas del día anterior y su enlace con las cabezas del anclaje previo; muestra rotatoria de 1/7 de los trabajadores con recálculo completo (todo el histórico cada semana); compara anclajes SQL vs WORM | Diario 01:00 UTC; alerta **P1** ante discrepancia (RNF-026) |
| Auditoría SQL | Cualquier UPDATE/DELETE sobre tablas probatorias, por cualquier principal → alerta en minutos | Continuo |
| **`jornada-verify` (CLI)** | Verificación offline del paquete exportado: (1) SHA-256 de cada archivo vs `manifest.json`; (2) firma JWS del manifiesto (ES256) con la llave pública publicada; (3) recálculo de cada cadena (`seq` continuo, `entryHash`); (4) pruebas de inclusión de las cabezas diarias en `tenantRoot`; (5) cadena de anclajes; (6) consistencia CSV ↔ entradas (cada fila referencia `entryHash`). Modo `--online` compara además los anclajes con los publicados por `verify.jornada.mx` (servidos desde WORM). Salida: texto es-MX + JSON; código de salida ≠ 0 si hay discrepancias, con la primera ruptura (trabajador, `seq`) | Por el perito, el abogado o el inspector |
| Página pública `/verify` (RF-AUT-004) | Folio o código → "Auténtico / No coincide", fecha, razón social y número de registros, sin datos personales; subida de manifiesto | Siempre; con rate limit |

`jornada-verify` se publica como repositorio **abierto** (MIT) con binarios autocontenidos firmados (Windows/macOS/Linux), la especificación `jornada-ledger/v1` y un verificador Python de referencia (solo biblioteca estándar). Esto atiende NRM-017 (documentación técnica para peritaje; su versión completa es Fase 2).

**Paquete de exportación probatoria** (ZIP, RF-AUT-001..003): `LEEME.txt`, `manifest.json` + `manifest.jws` (firma con llave EC P-256 de Key Vault `export-signing-v{n}`, firma remota sin exportar la llave; JWKS en `https://verify.jornada.mx/.well-known/jwks.json`), `reporte.pdf`, `jornadas.csv`, `marcajes.csv`, `correcciones.csv` (con sección "no aceptadas"), `convenios.csv`, `ledger/{employeeId}.jsonl`, `anclajes/{fecha}.json` + `pruebas/{fecha}/{employeeId}.json`, plantilla de formato usada (RF-AUT-006).

### 5.8 Compatibilidad con supresión LFPDPPP

| Dato | Dónde vive | En la cadena | Supresión |
|---|---|---|---|
| Nombre, CURP, correo, teléfono | `org.Employee` (+ cifrado de columna para CURP/RFC/NSS) | No (solo `employeeId`) | Disociación: se borran o anonimizan los campos; la cadena seudónima queda |
| Coordenadas precisas + sal | `time.PunchLocation` (cifrado de sobre) | Solo `locationCommitment`; resultado de geocerca y distancia a 100 m | Borrado a 90 días salvo disputa o legal hold (D34, PRV-015); se conservan resultado, centro, distancia a 100 m y municipio |
| Selfie | Blob `selfies` (cifrado de sobre por objeto) | `selfieSha256` | Borrado a 90 días por defecto, configurable 30–180, salvo disputa, revisión abierta o legal hold (D27, PRV-023): el job borra el blob con su ETag verificado y la CEK de la fila, sin regla de ciclo de vida (§7.5) |
| Comentario libre, IP | `time.PunchNote`, `time.PunchNetwork` | Compromisos con sal | Borrado según §4.4 de 08 |
| Datos de un tenant que se va | Todas las tablas + blobs | — | `retention.usp_PurgeTenant` + **crypto-shredding**: se destruye la KEK del tenant en Key Vault (tras purge protection) y quedan ilegibles columnas cifradas y blobs, **también en respaldos** (PRV-027) |

**Jerarquía de llaves (ADR-004):** KEK por tenant en Key Vault (RSA 3072, software-protected; envolver/desenvolver) → DEK por (tenant, año) guardada envuelta en `compl.TenantDataKey` → cifra columnas sensibles (AES-256-GCM, nonce aleatorio, AAD = `tenantId|tabla|columna|rowId`) y, por cada blob, una CEK aleatoria envuelta con la DEK (metadato del blob; en las selfies, **solo** en la columna `CekWrapped` de la fila, nunca en metadatos ni etiquetas del blob, 06 §6, propuesta del 26-dic-2026 de BLK-F1-023). DEKs desenvueltas en memoria con caché de 1 h. **Límite honesto:** la supresión de un trabajador individual borra en caliente; en respaldos PITR persiste hasta su expiración (≤ 35 días), como declara 08 §4.4. El crypto-shredding garantiza borrado criptográfico inmediato solo por tenant. Lo mismo vale para una selfie: borrar su blob y la CEK de la fila no es una supresión criptográfica individual definitiva e inmediata (la CEK sellada puede quedar en PITR ≤ 35 días y el objeto en el *soft delete* de 7 días), y un *restore* reconcilia las supresiones antes de habilitar el servicio (§19.3).

Se eligió cifrado de sobre en la aplicación en lugar de Always Encrypted porque (a) aplica igual a columnas y blobs, (b) permite crypto-shredding por tenant, (c) evita las restricciones de EF Core con columnas AE. Para búsqueda exacta (p. ej. CURP) se guarda un índice ciego `HMAC-SHA256(llave del tenant, valor normalizado)`.

### 5.9 Ledger tables de Azure SQL — decisión

**No se usan en el MVP** (ADR-003). Motivos (08 §4.5): impiden borrar historial y hacer TRUNCATE, no se pueden revertir, complican migraciones EF/DACPAC y bloquean la baja de tenants. Nuestra cadena + WORM da evidencia de manipulación verificable **por terceros sin acceso a la base**, cosa que el digest de Ledger no ofrece por sí solo. **Preparación para el spike de Fase 2 (SEC-010):** `integ.LedgerEntry` se diseña compatible con una tabla ledger append-only (solo tipos admitidos, solo columnas nuevas que acepten nulos, sin datos personales), de modo que pueda convertirse en defensa en profundidad frente al DBA si el spike lo aprueba.

### 5.10 Gancho NOM-151 (Fase 2)

- Interfaz en MVP: `ITimestampAuthority.StampAsync(byte[] sha256, CancellationToken) → TimestampToken (DER RFC 3161)`. Implementaciones: `NoOpTimestampAuthority` (MVP), `Rfc3161TimestampAuthority` (TSA genérica), `Nom151PscTimestampAuthority` (PSC acreditado por Economía, add-on por tenant, D13).
- Qué se sella: la raíz diaria de cada razón social (o `tenantRoot`, según el plan contratado); se guarda `…/{dd}/nom151/{employerId}.tsr` en WORM y la referencia en `integ.DailyAnchor`. El verificador valida la firma del PSC y la huella.
- Solo sale de México un **hash**; no hay datos personales (08 §2.1). Opción de bajo costo a evaluar: sellar la raíz de plataforma diaria con una TSA RFC 3161 desde el MVP (una solicitud al día).

---

## 6. Offline-first móvil (app y kiosco)

### 6.1 Identidad del dispositivo y llaves

- **Paquete nativo propio `@jornada/device-keys`** (Expo Modules API, Kotlin + Swift; requiere *development build*, no Expo Go, 08 S-07):
  - Genera un par **EC P-256 no exportable**: Android Keystore con `setIsStrongBoxBacked(true)` si existe, si no TEE; iOS Secure Enclave (`SecureEnclave.P256.Signing`). Sin requerir biometría para firmar (el marcaje no debe fallar por el sensor).
  - Firma `SHA-256` arbitrario; exporta la llave pública (JWK).
  - Atestación: Android **Key Attestation** (cadena de certificados con el *challenge* del servidor) y token de **Play Integrity** (solicitud estándar con `requestHash`); iOS **App Attest** (atestación al vincular; *assertions* en solicitudes en línea sensibles).
  - Reloj monotónico que **incluye el tiempo en reposo**: Android `SystemClock.elapsedRealtimeNanos()`; iOS `clock_gettime_nsec_np(CLOCK_MONOTONIC_RAW)` (equivalente a `mach_continuous_time`). **No usar `ProcessInfo.systemUptime`**: excluye el tiempo en reposo profundo y rompería la estimación (corrige la nota de 08 §4.6; validar en dispositivo en el spike).
  - `bootId`: Android `Settings.Global.BOOT_COUNT`; iOS `sysctl kern.boottime` (derivado del reloj de pared, por eso solo sirve como detector de cambio junto con la regla "monotónico actual < último monotónico guardado ⇒ hubo reinicio").
  - Señales: `Location.isMock()`/`mocked` (Android), almacenamiento de llave (`StrongBox|TEE|SecureEnclave|Software`).
- **Vinculación** (`POST /api/v1/devices`, RF-VER-013, SEC-022): `{publicKeyJwk, keyStorage, attestation, platform, model, osVersion, appVersion, installationId}` → el servidor valida atestación (Android: cadena hasta raíz de Google, *challenge*, nivel de seguridad; iOS: atestación App Attest), aplica la política de dispositivos activos (default 1) y devuelve `deviceId`. Sin hardware seguro: se acepta llave de software con señal `WeakKeyStorage` y ventana offline reducida (08 RR-12).

### 6.2 Sobre del marcaje y firma

```json
{"v":1,"clientPunchId":"0193f2a9-…(UUIDv7)","employeeId":"…","deviceId":"…","deviceSeq":311,"type":"ClockIn",
 "time":{"deviceWallClock":"2027-01-15T09:02:30.000-06:00","monotonicNs":"812345678901234","bootId":"57",
         "lastSync":{"serverInstant":"2027-01-15T13:00:04.210Z","monotonicNs":"805145600000000","bootId":"57","timeToken":"q0Zr…"}},
 "captureTz":"America/Mexico_City",
 "evidence":{"location":{"lat":"19.432608","lon":"-99.133209","accuracyM":12,"fixAt":"…","mocked":false,"approximate":false},
             "qr":"JQR1.K7Q3.56912340.AB3D…","selfieSha256":"…"},
 "comment":null,"appVersion":"1.6.0"}
```
- Firma: `ECDSA-P256-SHA256` sobre `JCS(envelope)`; se envía `{envelope, signature}`. Las coordenadas viajan como **strings** (sin floats en la canonicalización) y el servidor las separa a `time.PunchLocation`.
- `deviceSeq`: contador monotónico por instalación, persistido en la cola; huecos → señal `SequenceGap` (Low).
- El kiosco usa el mismo formato con su `deviceId`, más `employeeId` identificado por PIN o credencial (§7.4).

### 6.3 Cola local cifrada

- `expo-sqlite` con **SQLCipher** (`useSQLCipher: true` en el config plugin; verificar `PRAGMA cipher_version` al arrancar: si SQLCipher no está compilado, `PRAGMA key` no falla y la base queda **sin cifrar** → la app se niega a operar offline y reporta el error). Llave aleatoria de 256 bits en `expo-secure-store` (Keychain `WHEN_UNLOCKED_THIS_DEVICE_ONLY` / Keystore). No usar `withExclusiveTransactionAsync` (abre otra conexión sin la llave); usar `withTransactionAsync`.
- Tablas: `pending_punch(client_punch_id PK, envelope, signature, selfie BLOB NULL, state ∈ {pending, sending, acked, failed}, attempts, last_error, created_mono)`, `server_state` (último *sync*, desfase), `cache_*` (historial 31 días, geocercas, reglas efectivas, horario).
- **Persistir antes de confirmar en UI** (RNF-008): la transacción local termina antes de mostrar el comprobante provisional. Capacidad mínima 1,000 marcajes o 14 días (RNF-007).
- Cerrar sesión o desvincular con pendientes: bloqueado o con advertencia explícita (RF-MAR-006 CA3). La cola se borra solo tras `acked`.

### 6.4 Protocolo de sincronización (idempotente)

- **Disparadores:** después de cada marcaje, al volver a primer plano, al recuperar red (`expo-network`), cada 60 s con la app abierta y pendientes; tareas en segundo plano (`expo-background-task`) solo como oportunidad, nunca como requisito.
- **Lote:** `POST /api/v1/sync/punches` con ≤ 50 elementos en orden de `deviceSeq` (FIFO). Respuesta por elemento: `accepted {punchId, folio, entryHashShort, status}`, `duplicate {…original}` (solo si coinciden trabajador, dispositivo y hash del sobre), `rejected {reason}` (fallas criptográficas o de identidad, 08 §4.6, o `ClientPunchIdConflict`, RN-023) o `retryLater`. La selfie se sube después del `accepted` (`PUT /api/v1/punches/{clientPunchId}/selfie`), con reintento independiente; el servidor compara contra `selfieSha256` firmado.
- **Idempotencia:** clave natural `(TenantId, ClientPunchId)` con índice único (fuente única para 03/06/07). Un reintento devuelve el original **solo si coinciden trabajador, dispositivo/kiosco y `EnvelopeSha256`**; si no, `ClientPunchIdConflict` sin datos del original y registro en `RejectedSubmission` (RN-023, RF-MAR-005, SEC-013). Entrega *at-least-once*.
- **Reintentos:** backoff exponencial con *jitter* completo (1 s → 5 min), respeta `429 Retry-After`. El rate limiting da **prioridad a marcajes en línea** sobre lotes de sincronización (§14.5).
- **Orden y conflictos:** no hay edición offline, solo inserciones; no aplica "gana la última escritura". El servidor ordena por hora confiable para calcular la jornada; anomalías (dos `ClockIn` de dispositivos distintos, secuencia inválida) se conservan con `OutOfSequence` y van a revisión (RF-MAR-004). Avisos de retardo e inasistencia encolados offline (RNF-007) usan el mismo esquema de ID de cliente.
- **Versiones antiguas:** los lotes de sincronización de cualquier versión anterior **siempre** se aceptan (RNF-028), aunque el resto de la API responda `426`.

### 6.5 Hora oficial y desfase

Se registran **todas**: `deviceWallClock` (con desplazamiento), `monotonicNs` + `bootId`, `receivedAt` (servidor, UTC) y `trustedOccurredAt` con su fuente (`ServerReceipt` en línea, `MonotonicEstimate`, `DeviceClockCorrected`, `Unverifiable`).
- **Predicado único `HasUsableAnchor`** (definido en 03 RN-007; auditoría V3-02): `ValidTimeToken(deviceId, lastSync.serverInstant, lastSync.timeToken)` **y** mismo `bootId` **y** contador no regresivo **y** ancla no vencida (≤ 14 días) **y** `lastSync.serverInstant ≤ receivedAt`. Solo si es verdadero: `trustedOccurredAt = lastSync.serverInstant + (monotonicNs − lastSync.monotonicNs)` (`MonotonicEstimate`, `AnchoredEstimate`). Si es falso: `deviceWallClock − EmployeeDevice.LastClockOffsetMs` (desfase medido por el servidor en el último `GET /time` autenticado; `DeviceClockCorrected`; sin ese dato, `Unverifiable`), `UnanchoredEstimate`, `timeBound.notBefore = null` y señal `TimeUnverifiable` con la primera condición que falló. Siempre `min(·, receivedAt)`. La tabla de decisión de RN-007 es la fuente de verdad.
- `|deviceWallClock − trustedOccurredAt| > umbral` (default 5 min, 02 RF-MAR-007) → `ClockSkewExceeded` (nombre canónico del catálogo de señales de 06 §3.6.1, D35; `ClockTampering` es alias). Igual para `TimeUnverifiable` (alias `DeviceRebooted`) y `OfflineDelayExceeded` (alias `LateSync`).
- La sincronización de reloj del cliente usa `GET /api/v1/time` (instante del servidor con ms; el cliente corrige con RTT/2) en cada contacto exitoso. La respuesta trae `timeToken` = HMAC del servidor sobre `deviceId ‖ serverInstant`, que el dispositivo copia en `lastSync`; sin un `timeToken` válido el servidor no confía en `lastSync.serverInstant` (lo firma el dispositivo, no el servidor) y usa `DeviceClockCorrected` + `TimeUnverifiable` (07 §4.7).
- **Qué hora manda:** la hora confiable (`TrustedTimestamp`, glosario 02) para las reglas de jornada, conforme a D18 y a lo que fije 03. La exportación para la autoridad muestra la hora confiable y la del dispositivo.
- **Límite probatorio (auditorías A-05 y V2-04):** offline, la hora es una **estimación**, no tiempo certificado ni prueba independiente de ocurrencia: el `timeToken` autentica el ancla y la firma autentica el origen de la llave, pero ninguno demuestra que el `monotonicNs` o el `bootId` declarados sean verdaderos, ni que el evento no se haya creado de forma retroactiva durante la desconexión. El servidor solo **observa** la recepción. La ventana `timeBound` (`notBefore` = ancla **solo si `HasUsableAnchor`**, si no `null`; `notAfter` = recepción; en línea ambos = recepción) sirve para evaluar la plausibilidad, no para afirmar que el evento ocurrió en ella. Se persisten `TimeEvidenceStatus` (`ServerObserved`, `AnchoredEstimate`, `UnanchoredEstimate`), el bloque de tiempo reclamado en JCS con su hash (`ClaimedTimeJcs`, `ClaimedTimeJcsSha256`, D50), `TimeBoundWidthSeconds` (nulo sin ancla), `TimeUncertaintyReason` y el último veredicto de atestación. Mitigaciones: ventana offline corta (D25), atestación (§6.1), señales de riesgo y revisión (RN-007, 04 REP-028, TST-094…096).

### 6.6 Límites por política

| Parámetro | Default propuesto | Nota |
|---|---|---|
| Ventana offline sin revisión (`Verification.offline_max_window_hours`) | **72 h** por defecto; configurable por empresa hasta **7 días** (D25) | Pasada la ventana: se acepta `UnderReview` con `OfflineDelayExceeded`, **nunca se descarta**. El valor vigente lo entrega `GET /time` y `/me/punch-context` (07) |
| Ventana con llave de software | 24 h | `WeakKeyStorage` |
| Capacidad de cola | 1,000 marcajes / 14 días | RNF-007 |
| Antigüedad máxima de `lastSync` para estimar | 14 días | Más allá → `TimeUnverifiable` |
| Caché de historial | 31 días | RF-MAR-013 |

---

## 7. Verificación

### 7.1 Tubería de verificación en el servidor

`RecordPunchCommandHandler` ejecuta pasos ordenados (cada uno es una clase pura y probable en aislamiento):

1. **Autenticidad** (token, membresía, dispositivo vinculado, firma del sobre, credencial de kiosco). Falla no atribuible → `Reject` (no es marcaje; se registra en `time.RejectedSubmission`, bitácora de seguridad); falla atribuible (empleo no vigente, QR con firma falsa, dispositivo o kiosco revocado **antes** de la captura) → `time.PunchAttempt` encadenado (06 I-2). Dispositivo o kiosco revocado **después** de la captura → se acepta con `DeviceRevokedAfterCapture`/`KioskRevokedAfterCapture` (SEC-018). En el kiosco, el `deviceId` del sobre es el `KioskId` (06 `ENT-Punch`).
2. **Idempotencia** (`ClientPunchId`).
3. **Hora confiable** (§6.5).
4. **Contexto** vía `IOrganizationQueries`/`ISchedulingQueries`: centro, regla de verificación efectiva (RF-VER-010) según modalidad efectiva del día, geocercas vigentes a la hora confiable.
5. **Evaluadores de método** (`IMethodEvaluator`): `GeofenceEvaluator`, `FreeLocationEvaluator`, `RotatingQrEvaluator`, `WebIpEvaluator`, `SelfieEvidenceEvaluator`, (`FaceVerificationEvaluator`, Fase 2, asíncrono).
6. **Detectores síncronos** (`IRiskSignalDetector`): integridad de dispositivo, ubicación simulada, baja precisión, ubicación aproximada, desfase de reloj, retraso offline, secuencia, dispositivo no vinculado.
7. **Decisión** (`VerificationDecisionPolicy`): por método `Flag` (default) o `Block` (solo con alternativa, RF-VER-011) → `Valid`, `UnderReview` o `PunchAttempt`; puntaje `RiskScore = Σ peso(señal)` y severidades configurables por tenant (08 §6) excepto `Reject`.
8. **Persistencia** en una transacción: `Punch`, `PunchLocation`, `RiskSignal[]`, `PunchView`, entrada de ledger, outbox `PunchRecordedV1`.
9. **Detectores asíncronos** (Worker, al consumir `PunchRecordedV1`): `SharedDevice`, `QrTokenReplayed`, `ImpossibleTravel` (necesita marcajes que pueden llegar tarde), `KioskBurstPunches`; `PunchDuringAbsence` lo detecta `Attendance` y lo agrega con el comando `AddRiskSignalV1` (ADR-020); `EvidenceNotReceived` lo agrega `EvidenceWatchdogJob` (§9.2) si la selfie exigida no llega en la ventana offline + 7 días (D35; plazo y bordes en 03 RN-143). Los nombres son los del catálogo canónico de 06 §3.6.1. Si agregan señales que cambian el estado, emiten `PunchSignalAdded` + `PunchStatusChanged` (ambos encadenados) y notifican.

Ninguna señal produce sanciones ni descuentos (PRV-022): el estado `UnderReview` cuenta provisionalmente (02 S-05) hasta la decisión humana en la bandeja (RF-VER-014).

### 7.2 GPS y geocerca

- Captura única al marcar (sin segundo plano, PRV-014; verificación estática del `AndroidManifest`/`Info.plist` en el pipeline de EAS). `expo-location` con timeout 15 s y precisión objetivo ≤ 50 m.
- **Evaluación en servidor** con NetTopologySuite: círculo por distancia geodésica (haversine); polígono por punto-en-polígono en proyección local (UTM de la zona). Regla dentro/fuera con precisión y margen: la define 03 (02 RF-VER-002 propone "dentro si distancia al borde ≤ precisión"). Resultado: `Inside | Outside(distanceM) | Indeterminate(accuracyM)` + `geofenceVersionId`; la distancia se guarda **dos veces**: redondeada a 10 m en `time.PunchLocation` (suprimible a 90 días, para el revisor) y redondeada a 100 m en `time.Punch` y en la cadena (permanente, D34). Las geocercas se guardan versionadas (`geography` en SQL para consultas administrativas; GeoJSON para la app).
- La app evalúa offline con geocercas descargadas **solo para UX**; el resultado del servidor manda (RF-VER-002 CA3).
- **Referencia legible sin enviar coordenadas fuera de México** (RF-VER-003): geocodificación inversa **local** contra el Marco Geoestadístico del INEGI (polígonos de municipios cargados en SQL `geography`) → "Culiacán, Sin." y zona IANA por tabla municipio→zona. Ningún servicio externo de geocodificación recibe coordenadas de trabajadores.
- **Mapas** (editor de geocercas, mapa de marcajes RF-REP-014): MapLibre GL con mapa base **PMTiles** (derivado de OpenStreetMap) alojado en nuestro Blob de Mexico Central; ningún proveedor de mosaicos ve la zona consultada. El domicilio de teletrabajo se fija con *pin* en ese mapa, sin geocodificación externa.

### 7.3 QR rotativo (kiosco)

- **Algoritmo** (ADR-006), estilo TOTP (RFC 6238) con HMAC completo: `window = floor(trustedUnixTime / step)` (step default 30 s, configurable 15–120); `mac = HMAC-SHA256(K_kiosk, "JQR1|" + tenantShort + "|" + kioskShort + "|" + window)`, truncado a 128 bits; contenido del QR: `JQR1.{kioskShort}.{window}.{base32(mac)}` (~50 caracteres → QR pequeño y fácil de leer).
- `K_kiosk` (256 bits) lo genera el servidor al emparejar, se entrega una vez por TLS y se guarda en el Keystore/Keychain del kiosco; en servidor, cifrado con la DEK del tenant. **Rotación** a demanda y automática cada 90 días; revocación inmediata (RF-ADM-016 CA3).
- El kiosco calcula `window` con **su hora confiable** (misma técnica monotónica de §6.5, sincronizada con `/time`), por lo que funciona offline.
- **Validación** (servidor): MAC válido, kiosco activo a la hora confiable, trabajador habilitado en ese centro, `|window − window(trustedOccurredAt)| ≤ 1`. Señales: `QrTokenExpired` (ventana vieja), `QrTokenReplayed` (mismo código desde dispositivos a > 1 km o fuera de la geocerca del centro del kiosco), `QrSignatureInvalid` → `Reject`.
- Variante (SEC-017): el kiosco escanea un **QR dinámico generado en la app del trabajador** (`JEQ1.{deviceId}.{trustedTime}.{firma ECDSA del dispositivo}`), útil cuando la tablet tiene buena cámara y el trabajador no.

### 7.4 Kiosco

- **App Expo separada** (`apps/kiosk`, bundle `mx.jornada.kiosk`) para tablets Android 10+ o iPadOS 16+ (RNF-017). Modos: "QR rotativo", "estación de marcaje" o ambos.
- **Emparejamiento** (RF-ADM-016, SEC-018): código de un solo uso (10 min) generado en la web → el kiosco crea su par de llaves en hardware (`@jornada/device-keys`) → `POST /api/v1/kiosks/pair {code, publicKeyJwk, attestation}` → el servidor registra un cliente OpenIddict `kiosk:{kioskId}` con esa JWKS → el kiosco obtiene tokens por `client_credentials` con **`private_key_jwt`** (alcance `kiosk:punch kiosk:qr`, limitado a su centro, vida 10 min). Revocación: se retiran `kiosk:punch` y `kiosk:qr` al instante y el estado del kiosco se verifica en cada marcaje (caché 30 s); durante 7 días el cliente solo puede obtener `kiosk:drain` para sincronizar capturas **anteriores** a `RevokedAtUtc` (RF-ADM-016, 07 §4.6). Si el motivo es `Compromised` (robo, manipulación) el cliente se deshabilita por completo y no hay `kiosk:drain`: lo pendiente se recupera por otra vía con revisión de RH.
- **Latido** cada 60 s (`POST /api/v1/kiosks/me/heartbeat`: cola, batería, versión, modo dedicado); alerta a los 15 min sin latido (RF-NOT-003).
- **Identificación del trabajador** (RF-VER-005): número de empleado + PIN (4–6 dígitos) o credencial QR impresa (firmada por la plataforma, verificable offline con la llave pública y lista de revocación en caché). Verificación offline del PIN contra verificadores PBKDF2-SHA256 (sal + pimienta del centro) en la base cifrada del kiosco; el kiosco envía además el PIN cifrado con la llave pública de la plataforma (RSA-OAEP) y el servidor lo re-verifica (`KioskPinMismatch`, High). Bloqueo 5 min tras 5 fallos.
- Datos personales en el kiosco: solo nombre corto y foto de perfil opcional del centro (caché cifrada); se purgan al desvincular.
- Endurecimiento: guía de modo dispositivo dedicado (Android *lock task* con aprovisionamiento por QR de propietario de dispositivo; iPadOS Acceso Guiado/MDM) en MVP; verificación de estado `KioskUnmanaged` en Fase 2 (SEC-019).

### 7.5 Selfie-evidencia (MVP) y ruta a Face 1:1 (Fase 2)

- **Captura** solo con la cámara de la app (`expo-camera`, frontal; sin galería). Detección de **presencia** de rostro en el dispositivo (Android ML Kit Face Detection / iOS Vision `VNDetectFaceRectanglesRequest`) sin generar plantillas ni comparar; si no hay rostro se pide repetir y, tras 2 intentos, se registra con `SelfieQualityLow`.
- **Compresión** a 640 px JPEG calidad ~0.6 (≤ 150 KB, RNF-019) con `expo-image-manipulator`, que recodifica y elimina EXIF. Antes de firmar, la app normaliza la orientación (sin etiqueta de orientación ≠ 1) y convierte a sRGB sin perfil de color incrustado. El hash se calcula sobre los bytes finales y entra al sobre firmado.
- **Servidor** (propuesta del 26-dic-2026 de BLK-F1-023, partes 23a y 23b; la confirma la fusión de su PR de documentación, sin `D##`): límite 2 MB, verificación de tipo real y hash firmado en el orden de 07 `Punches_UploadSelfie`, y después:
  - **Perfil cerrado del JPEG, validación estructural.** Recorrido estricto de la sintaxis de T.81 (anexo B) sin decodificar y sin dependencias (no MetadataExtractor, que solo lee metadatos): SOI; un solo SOF de Huffman de línea base, extendido o progresivo, de 8 bits y de 1 a 4 componentes; lados ≤ 2,048 px y ≤ 4,194,304 px (4 Mi) en total como máximo operativo del servidor, que no se deriva del tamaño comprimido y se valida con dispositivos (la app entrega 640 px); a lo más 96 segmentos y 32 barridos; tablas de cuantización y de Huffman definidas antes de usarse; parámetros de cada barrido coherentes con su SOF; un barrido sin datos de entropía se rechaza; EOI después de al menos un barrido. Comprueba estructura y parámetros declarados, **no** que la imagen sea válida o decodificable ni que tenga los mismos píxeles. Antes de aceptar JPEG de producción o exponer la ruta, la decodificabilidad se comprueba con un decodificador acotado y revisado, o con una validación equivalente en aislamiento, sin Face ni biometría y sin servicios nuevos (precondición de 10 BLK-F1-023).
  - **Metadatos: se quitan sin recodificar** (salvo que el dueño decida recodificar). Se eliminan byte a byte los segmentos de metadatos (EXIF con orientación 1 o sin ella, XMP, IPTC, APP2 que no es ICC, miniaturas, comentarios, un JFIF con campos no permitidos) y todo lo que sigue al primer EOI válido, sin guardarlo, registrarlo ni interpretarlo (ni segunda imagen, ni MPF, ni adjunto); el SOF, las tablas y los datos de entropía quedan intactos. JFIF se conserva solo con campos permitidos, y la cabecera Adobe solo si es la permitida, única y coherente con los componentes del SOF. Si se quitó algo, estado `Reencoded`, `storedSha256` del JPEG resultante en claro y `EvidenceReencoded` (`Info`) una sola vez; si no, `Stored` con `storedSha256` = `declaredSha256` (06 ENT-PunchEvidence). Los nombres `Reencoded` y `EvidenceReencoded` se conservan aunque no se recodifique. No se afirma equivalencia perceptual ni que se elimine información escondida en las tablas o los coeficientes, y un EOI falso o cortado no se repara quitando.
  - **415, no eliminación,** cuando quitar el segmento cambiaría la foto que verá RH: orientación EXIF ≠ 1 o EXIF ilegible, cualquier perfil ICC incrustado (también uno sRGB), cabecera Adobe no permitida, repetida o incoherente, y quitar el único JFIF cuando eso haría leer tres componentes como RGB. No es `HashMismatch`, no cambia el marcaje ni el hash firmado y la evidencia sigue esperando (07 `Punches_UploadSelfie`); si el perfil de la app no garantiza orientación y color normalizados, 415 hasta una solución normada.
  - **Cifrado y blob.** Cifrado de sobre con una CEK por objeto, guardada solo en la fila (06 §6: formato del objeto, AAD y `KeyVersion`) → Blob `selfies/{tenantId}/{yyyy}/{MM}/{dd}/{uuid}.bin` (nombre sin datos personales; `{uuid}` aleatorio, versión 4), escrito una sola vez y sin metadatos, con la etiqueta de índice `retainUntil` (§13.5). `BlobPath` guarda contenedor y nombre; el prefijo `{tenantId}/` del nombre y la forma exacta de la ruta se comprueban antes de cualquier petición (§4.5 (6)). El ETag del objeto escrito, o del mismo objeto leído y autenticado, se guarda en `BlobETag` (06).
- **Acceso:** la revisión humana obtiene la imagen por `GET /api/v1/punches/{id}/selfie` (permiso explícito de dato sensible + reautenticación reciente + bitácora `SensitiveDataAccessed`, PRV-032); la API descifra y transmite con `Cache-Control: no-store`. No se emiten URLs SAS de selfies (el contenido está cifrado en la aplicación; cumple la intención de SEC-035).
- **Subida:** siempre a través de la API (`PUT /api/v1/punches/{clientPunchId}/selfie`, D33), nunca con SAS directa, con el orden y las respuestas de 07 `Punches_UploadSelfie`; `EvidenceReencoded` se detecta en ese `PUT` y se encadena como `PunchSignalAdded`. Si la foto exigida sigue sin llegar (`AwaitingUpload` o `HashMismatch`) estrictamente después de la hora confiable de captura + la ventana offline histórica del marcaje + 7 días → `EvidenceNotReceived` (`Medium`, D35), una sola vez; el método `Pending` por esa espera no va a revisión a las 24 h (03 RN-143, RN-144).
- **Retención:** 90 días por defecto (configurable 30–180, D27) por `RetentionJob`; se extiende si la foto está ligada a una disputa, a una revisión abierta o a un legal hold (D28). Propuesta del 26-dic-2026 de BLK-F1-023 (parte 23b), sin `D##`:
  - **La autoridad es SQL:** política verificable, fecha confiable original, estado actual, disputa, revisión, corrección o retención histórica del dato y el *fence* compartido con la admisión de una retención (06 §8, D28, BLK-F2-001). Sin política o *fence* disponibles, no se borra.
  - **La etiqueta `retainUntil` es solo un índice aproximado:** una consulta por etiquetas puede ir atrasada y Set Blob Tags no cambia el ETag, así que ni la etiqueta ni el ETag prueban que no haya una retención. **Ninguna regla de ciclo de vida borra selfies por etiqueta.** Cuando cambia `RetainUntilUtc` (también al liberar una retención según la regla vigente), la etiqueta se reindexa de forma idempotente y eventual con una intención durable, monotónica por versión de la fila, y un barrido SQL paginado de respaldo encuentra omisiones del índice y reservas huérfanas. Una retención indefinida nunca se resuelve inventando una fecha.
  - **Borrado condicionado al ETag:** exige el `BlobETag` verificado (`If-Match`); `NULL`, `412`, tiempo agotado, `404` del contenedor o una identidad incierta llevan a reconciliación, alerta y falla cerrada, nunca a un borrado incondicional. Solo un `BlobNotFound` verificado, bajo el mismo *fence* y sin escritor tardío, prueba la ausencia. El CAS de SQL no protege un objeto sustituido entre la lectura y el borrado (`If-Match` sí), e `If-Match` no sustituye el *fence* ni la retención. Se conservan la referencia, el ETag y la intención durable hasta verificar el resultado y completar el registro de la supresión; la baja de la CEK y la finalización también van con autorización y bajo D28 y D56. Límite de la supresión por objeto: §5.8.
- **Alternativa sin justificar (D27):** quien no quiera tomarse la foto la pide en la app; RH le asigna una regla de verificación sin selfie sin exigir motivo (queda en `AuditEntry`).
- **Prohibición** de procesar selfies-evidencia con reconocimiento facial (08 §4.2) → regla de arquitectura: el módulo `TimeTracking` no puede referenciar `IFaceVerificationProvider` salvo en `FaceVerificationEvaluator`, que solo se activa con consentimiento biométrico vigente (Fase 2).
- **Fase 2** (ADR-007): `IFaceVerificationProvider.VerifyAsync(referenceImage, probeImage, livenessSessionId)` con adaptadores Azure AI Face (Acceso Limitado; no disponible en Mexico Central → remisión declarada) o un proveedor especializado; procesamiento en cola con contrapresión (RNF-005), resultado como `PunchSignalAdded`/`FaceVerificationCompleted`; sin plantillas persistidas (PRV-011); referencia en contenedor separado con acceso restringido; consentimiento art. 8 (PRV-008).

### 7.6 Web + IP

- IP del cliente: `ForwardedHeadersOptions` confiando **solo** en la subred de Application Gateway (`KnownNetworks`), tomando la IP no confiable más a la derecha de `X-Forwarded-For`; cualquier otra cabecera se ignora (SEC-020; prueba de integración con cabeceras falsificadas).
- `AllowedIpRange` (CIDR IPv4/IPv6) por tenant y centro. Detección de anonimizadores con base **local** de ASN de nube/VPN (actualización mensual, sin llamadas externas) → `AnonymizerIp`.
- Geolocalización del navegador opcional según la regla; mismo evaluador de geocerca.
- Resultado en ledger como `ipCheck: {result, rangeId}` y `ipCommitment` (la IP en claro vive en `time.PunchNetwork`, 1 año).

---

## 8. Identidad y acceso (D16)

### 8.1 Componentes

- **`Jornada.Identity`**: ASP.NET Core Identity (`JornadaUser : IdentityUser<Guid>`) + **OpenIddict 7.x** (servidor + almacenes EF Core en esquema `identity`), Razor Pages es-MX para login, MFA, recuperación, activación y selección de tenant. Alojado en Mexico Central (08 P-05 resuelta por D16).
- **Modelo:** `User` global (persona que inicia sesión) + `TenantMembership(UserId, TenantId, EmployeeId?, Status)`. Una persona puede trabajar en dos tenants o ser auditora de varios: elige tenant al iniciar sesión y el token lleva **un solo** `tenant_id`; cambiar de tenant exige un token nuevo.
- **Llaves de firma de tokens:** certificado X.509 en Key Vault (exportable, cargado al arrancar, rotación cada 90 días con traslape). No se firma cada token remotamente en Key Vault: con 300,000 usuarios y refresh cada 15 min serían ~330 firmas/s, por encima de los límites de transacciones del vault. Access tokens JWT **sin cifrar** (consumidor interno), validados localmente por `OpenIddict.Validation` en `Jornada.Api`.

### 8.2 Flujos por cliente

| Cliente | Flujo | Detalles |
|---|---|---|
| **Web** (SPA) | **BFF same-origin**: `Jornada.Api` es cliente confidencial OIDC (Authorization Code + PKCE) de `Jornada.Identity`; tras el login emite cookie `__Host-jornada` (`HttpOnly`, `Secure`, `SameSite=Strict`), inactividad 30 min, absoluta 12 h | La SPA nunca ve tokens. Las llamadas a `/api/v1` llevan la cookie y la cabecera `X-CSRF: 1` (las solicitudes *cross-site* no pueden fijarla); antiforgery en formularios. Un esquema de política elige `Bearer` si hay `Authorization`, si no `Cookie` |
| **Móvil** | Authorization Code + PKCE en navegador del sistema (`expo-auth-session` / ASWebAuthenticationSession / Custom Tabs), *redirect* por App Link/Universal Link verificado | Access token 15 min; **refresh token ligado al dispositivo**: cada `refresh_token` exige el parámetro `device_assertion` (JWT firmado con la llave de `@jornada/device-keys`, validado en un *handler* de OpenIddict). Un refresh robado no sirve sin el hardware. Rotación con detección de reutilización (OpenIddict revoca la autorización completa). Desbloqueo local opcional con biometría del SO (no la tratamos) |
| **Kiosco** | `client_credentials` + `private_key_jwt` (RFC 7523) | Un cliente OpenIddict por kiosco con su JWKS; alcance mínimo; revocable al instante |
| **API pública** (Fase 2) | `client_credentials` por tenant + alcances (`read:workdays`…) | RF-INT-004 |
| **SSO** (Fase 2) | Federación OIDC/SAML 2.0 en `Jornada.Identity` por tenant (esquemas dinámicos), descubrimiento por dominio, opción "solo SSO" | SEC-025, RF-INT-006 |

### 8.3 MFA y reautenticación

- **Obligatoria** (SEC-024) para Jefe, RH, Admin, Nómina, Auditor, DeviceAdmin, `ExecutiveViewer` (D40) y Superadmin: TOTP o **passkeys** (soporte nativo de passkeys en ASP.NET Core Identity de .NET 10). Para jefes que solo usan la app: TOTP o passkey en el mismo navegador del sistema.
- **Reautenticación reciente** (≤ 10 min, claims `auth_time` y `amr`) para exportar, ver selfies o coordenadas y cambiar geocercas o reglas: la API responde `401` con `WWW-Authenticate: … error="insufficient_user_authentication"` y el BFF redirige con `max_age=0`.

### 8.4 Invitación y activación (RF-ADM-008), incluidos trabajadores sin correo

1. RH invita: correo, SMS o **código de activación impreso/QR** (8 caracteres base32 + número de empleado; vigencia 7 días; un solo uso).
2. La app escanea el QR o captura el código → `Jornada.Identity` valida el código y, si hay teléfono, envía OTP por SMS (5 min, ≤ 5 intentos, SEC-027).
3. El trabajador define su método: **teléfono + OTP**, contraseña (≥ 8, se recomiendan ≥ 15, verificación contra contraseñas filtradas con *k-anonymity* local; SEC-023) o passkey.
4. Aviso de privacidad simplificado (PRV-005), convenio (PRV-034; no bloquea, D15), consentimientos aplicables.
5. Vinculación del dispositivo (§6.1). Desde ahí el **dispositivo es el factor**: no se pide SMS en cada inicio de sesión (costo y privacidad); el SMS solo se usa para activar o cambiar de dispositivo.
- Trabajadores **solo de kiosco** (sin correo ni teléfono, RF-ADM-006 CA1) no tienen `User`: se identifican con PIN/credencial en el kiosco y RH les entrega constancias en papel o PDF.

### 8.5 Autorización

- **Roles base** del 02 §5.2 (no editables en MVP) → **permisos** finos (`Permissions.Punch.Record`, `Timesheet.View`, `Correction.Propose`, `Export.Authority`, `SensitiveData.ViewSelfie`…) en una matriz estática versionada en código (`PermissionMatrix`).
- Políticas ASP.NET Core: `RequirePermission(p)` (denegación por defecto con `FallbackPolicy`) + autorización por recurso con `ScopeAuthorizationHandler` (§4.6). Los roles y alcances se cargan por request desde SQL con `HybridCache` (60 s), no se incrustan en el token (cambios efectivos en ≤ 1 min; el token queda pequeño).
- **Pruebas generadas** desde `PermissionMatrix` × endpoints del OpenAPI (SEC-029): un endpoint sin entrada en la matriz rompe el pipeline.
- **Superadmin y soporte** (RF-PLT-006/007, PRV-031): realm de plataforma sin acceso a datos de trabajadores; con `SupportAccessGrant` aprobado por el `TenantAdmin` (≤ 72 h, solo lectura por defecto), el token lleva `support_grant_id` y toda acción se audita como "acceso asistido".
- **Auditor** con vigencia (`RoleAssignment.ValidTo`) y solo lectura.
- **`ExecutiveViewer`** (D40): rol de dirección que solo recibe **agregados**; `IAggregateDisclosurePolicy` (en `Reporting`) suprime toda celda con menos de `P.Reports.min_cell_size` personas distintas (5 por defecto; 10 si la celda involucra salud, licencias o suspensiones) con supresión complementaria (04 §8.3). Sus endpoints nunca devuelven listas de personas ni recorrido a la evidencia; una prueba generada verifica que ninguna respuesta para este rol contenga `employeeId`.
- **Jefe directo** (D38): se deriva de `org.ManagerAssignment` vigente (uno por trabajador a la vez, con historial); la pertenencia a uno o varios equipos (`org.TeamMembership`) da alcance de reporte por equipo, no autoridad de aprobación.

---

## 9. Mensajería y procesos en segundo plano

### 9.1 Outbox transaccional (ADR-011)

- `outbox.OutboxMessage(Id bigint IDENTITY [clave agrupada, OPTIMIZE_FOR_SEQUENTIAL_KEY=ON], MessageId uniqueidentifier UNIQUE, TenantId, Type, PayloadJson, OccurredAtUtc, AvailableAtUtc, ProcessedAtUtc NULL, Attempts, LastError)`; `outbox.InboxMessage(MessageId, Handler, ProcessedAtUtc)` con PK compuesta para idempotencia de consumidores.
- **Escritura:** en la misma transacción del comando (`IOutbox.Add(integrationEvent)`).
- **Despacho:** `OutboxDispatcher` (BackgroundService en `Jornada.Worker`, una tarea por instancia): `SELECT TOP (200) … WITH (UPDLOCK, READPAST, ROWLOCK) WHERE ProcessedAtUtc IS NULL AND AvailableAtUtc <= SYSUTCDATETIME() ORDER BY Id`; para cada mensaje abre scope de DI + `TenantScope`, invoca los *handlers* suscritos (en proceso), registra en inbox y marca procesado. Varias instancias en paralelo gracias a `READPAST`. Reintentos con backoff (`AvailableAtUtc`); tras 10 intentos → *poison* + alerta. Sondeo adaptativo 200 ms (con carga) a 2 s (en reposo).
- **Semántica:** *at-least-once*, sin orden global garantizado; los consumidores son idempotentes y, cuando el orden importa (recálculo de jornada), recalculan desde la fuente en lugar de aplicar deltas.
- **Por qué no Service Bus en MVP:** los *private endpoints* (SEC-038) de Service Bus exigen el nivel **Premium** (~US$ 700/mes por unidad de mensajería), y con un solo despliegue y una sola base la cola en SQL da la misma garantía transaccional sin otra pieza. Service Bus (todos los niveles son zone-redundant en regiones con zonas) se adopta cuando ocurra alguno de estos disparadores: webhooks y API pública (Fase 2), extracción de un módulo a servicio, o carga del outbox > 20 % de la E/S de log de la BD. La interfaz `IIntegrationEventTransport` permite cambiar el transporte sin tocar a los publicadores.

### 9.2 Jobs programados (ADR-012)

**Tecnología:** **Hangfire 1.8** (LGPL, núcleo gratuito) con almacenamiento SQL Server en el esquema `hangfire` de la misma base, servidores dentro de `Jornada.Worker` (≥ 2 instancias). Motivos: convencional para devs .NET, reintentos automáticos, trabajos diferidos (escalamientos), trabajos recurrentes con zona horaria, dashboard. Alternativas evaluadas: Quartz.NET (más configuración, sin dashboard), Container Apps Jobs (no verificado en Mexico Central y obliga a otra plataforma de hosting), WebJobs (menos control). Dashboard expuesto en `Jornada.Api` en `/ops/jobs`, solo `PlatformAdmin` con elevación JIT y en modo solo lectura.

Colas: `critical` (integridad), `default`, `recalc`, `notifications`, `exports`, `imports`, `maintenance`. La cola `imports` tiene un presupuesto global de *workers* acotado por instancia, para que las importaciones no le quiten capacidad al marcaje (07 §1.7, D57).

| Job | Programación | Cola | Qué hace | Traza |
|---|---|---|---|---|
| `AnchorDailyRootsJob` | 00:10 UTC diario → uno por tenant | critical | Raíces Merkle por razón social, anclaje WORM, `DailyAnchor`; falla → P1 | SEC-007 |
| `VerifyIntegrityJob` | 01:00 UTC diario | critical | §5.7 | RNF-026, SEC-009 |
| `MissingPunchDetectionJob` | cada 5 min, por tenant | default | Faltantes y candidatos a falta (RF-MAR-010); escalamiento de los faltantes abiertos al vencer `missing_punch_escalation_days` × 24 h exactas (UTC; 48 h con el valor por defecto, política configurable por tenant, 03 §12.3) desde su detección definitiva con `MissingPunchEscalatedV1` y su categoría de enrutamiento (RN-025, D59). Solo detecta, escala y publica por outbox: la entrega y la conciliación son de Notifications (`MissingPunchNoticeReconciliationJob`, BLK-F1-021) | NRM-007 |
| `MissingPunchNoticeReconciliationJob` | inicial al arrancar el *handler* de `MissingPunchEscalatedV1` en cada tenant (con corte persistido; reanuda desde su punto de control) y después periódica, cada hora, por tenant | notifications | Conciliación de RN-025 (D59) con un contrato de `IAttendanceQueries`, sin leer `att.MissingPunch` ni reproducir el outbox: la inicial avisa las ocurrencias abiertas escaladas antes del corte y se marca completa solo tras persistir y procesar todas las páginas; la periódica, acotada por páginas, reintenta los avisos pendientes y no enrutables y avisa las ocurrencias escaladas sin aviso (carreras con el corte, eventos *poison*), con un punto de control que empieza en `corte − margen` y nunca pasa de `ahora − margen`; y el recorrido de respaldo, por páginas y reanudable con su propio punto de control, avanza unas páginas en cada corrida y en cada vuelta revisa todas las ocurrencias abiertas escaladas sin aviso, incluidas las anteriores al punto de control de la periódica (una transacción más el desfase de reloj que superan el margen), y al terminar empieza de nuevo (RN-025). Misma clave que el evento (`OccurrenceId` y canal, 06 ENT-MissingPunchEscalationNotice) | NRM-007 |
| `ServerReminderJob` | cada 5 min | notifications | Respaldo de recordatorios locales (RF-MAR-011) | RF-NOT-005 |
| `EscalateRequestJob` | diferido por solicitud (calculado en horas laborables del aprobador) | notifications | Escala si sigue pendiente (idempotente) | RF-NOT-006 |
| `CorrectionDeadlineJob` | diferido | default | Recordatorios −3/−1 días y `NoResponse` al vencer; nunca `NoResponse` mientras la corrección está marcada para la revisión de RH, por una condición explícita de la marca y no solo por su estado (`SUPUESTO`, ADR-IMP-014 paso 6.2, revisiones `5029069505` y `5029146904`) | RF-COR-005 |
| `IssueTimesheetsJob` | **semanal**, por tenant, en la zona de referencia de cada trabajador: `P.Correction.summary_delay_hours` después del cierre de su semana laboral (6 h por defecto), dentro de las **24 h** de D37, que son el máximo; un resumen tardío se genera igual y cuenta fuera de la ventana (RN-169, TST-084) | default | Genera `att.Timesheet` (resumen **semanal**, no por periodo de nómina) y lo entrega en la ventana laboral (RN-169, D21); generación, entrega y plazo de respuesta se miden por separado | RF-COR-009 |
| `TimesheetDeadlineJob` | diferido por resumen | default | Recordatorio y, a los **5 días naturales** de la entrega (`summary_response_days`, D37), `NoResponse`; una objeción crea **un solo** `TimesheetObjectionCase` para RH (D29) | RF-COR-009 |
| `LinkObjectionCaseReferencesJob` | por evento: `TimesheetObjectionCaseOpenedV1` (recorrido completo del caso) y `TimesheetObjectionCaseOriginConfirmedV1` (propagación de una sola corrección de origen a los casos posteriores abiertos de la semana, `PA-028-41`) por el outbox, por tenant (`SUPUESTO`); mientras espera un recálculo pendiente (fila de `att.RecalcQueue`), diferido por sí mismo con espera exponencial entre `Attendance:ReferenceScanRetryInitialSeconds` y `Attendance:ReferenceScanRetryMaxSeconds` (30 s y 900 s, `SUPUESTO`), y encolado de un solo intento por `WorkdayRecalculatedV1` (solo acelera) y por `SweepObjectionCaseReferenceScansJob` (ADR-IMP-014 punto 7.5, cuarta resolución del dueño del 23-dic-2026) | default | Inserta de forma idempotente un vínculo `PriorCase` por cada caso de una versión anterior del mismo trabajador y la misma semana (comprobando tenant, trabajador y semana), recorre esos casos previos del caso de una versión nueva y crea los vínculos `Reference` que comprueba (versión, tenant, trabajador, corrección de origen y jornada efectiva de RN-005 en los días objetados) o una revisión explícita para RH ante una ambigüedad; idempotente por tenant, caso y corrección, nunca reaplica la corrección; al terminar fija `ReferenceScanCompletedAtUtc` del caso (no es un evento de `att.AttendanceEvent`). Con alcance de una corrección, busca al ejecutarse los casos posteriores abiertos (no `Resolved`) de la misma semana del mismo trabajador, aplica las mismas reglas a cada uno (`Provenance = AutoOnOriginConfirmed`) y marca `ReferencePropagatedAtUtc` de la operación (ADR-IMP-014 puntos 7 y 7.8, 06 ENT-TimesheetObjectionCaseLink) | RF-COR-009 |
| `BackfillObjectionCaseReferenceScansJob` | **una vez**, al terminar el despliegue de la parte 28f-2 de BLK-F1-028 (sin instancias del código anterior), por tenant (`SUPUESTO`) | default | Recorre, con el contexto del tenant fijado (`SESSION_CONTEXT`) para cada caso, todo `TimesheetObjectionCase` abierto (no `Resolved`) con `ReferenceScanCompletedAtUtc` nulo, con el mismo recorrido y las mismas reglas de `LinkObjectionCaseReferencesJob`, y fija esa columna: los `TimesheetObjectionCaseOpenedV1` anteriores se despacharon sin consumidor y no se vuelven a entregar. Idempotente: repetirlo no cambia nada (ADR-IMP-014 punto 8) | RF-COR-009 |
| `SweepObjectionCaseReferenceScansJob` | **recurrente**, cada `Attendance:ReferenceScanSweepIntervalMinutes` (60 min por defecto, `SUPUESTO`), por tenant | default | Conciliación de los recorridos incompletos (cuarta resolución del dueño del 23-dic-2026): con el contexto del tenant fijado (`SESSION_CONTEXT`), encola de un solo intento `LinkObjectionCaseReferencesJob` para cada `TimesheetObjectionCase` abierto (no `Resolved`) con `ReferenceScanCompletedAtUtc` nulo y para cada operación `Confirmed` sin `ReferencePropagatedAtUtc`, cualquiera que sea el estado de su caso (un caso de origen `Resolved` puede tener su propagación pendiente, y sin ella el caso posterior no se cierra), que esperan desde hace más de `Attendance:ReferenceScanSweepMinAgeMinutes` (60 min, `SUPUESTO`); recupera una cadena de reintentos perdida, no recorre en línea y no sustituye al recorrido de recuperación del despliegue; un job duplicado es inofensivo (idempotente bajo el bloqueo del caso) (ADR-IMP-014 puntos 7.5 y 8) | RF-COR-009 |
| `PeriodCloseJob` | según calendario de `PayPeriod` | default | Recordatorios de pre-cierre y lista de pendientes (RN-225); el cierre lo ejecuta una persona | RF-INT-001 |
| `RecalculateWorkdaysJob` | por evento, coalescido | recalc | §11.2 | — |
| `AggregateRefreshJob` | cada 5 min por tenant con claves sucias; reconstrucción nocturna | recalc | `rep.PeriodUnitFact` desde los hechos (04 §2.7, §7.1) | RF-REP-002, RNF-011 |
| `EvidenceWatchdogJob` | horario | default | Selfies exigidas no recibidas (`AwaitingUpload` o `HashMismatch`) estrictamente después de la captura confiable + la ventana offline histórica + 7 días → `EvidenceNotReceived` (D35, 03 RN-143), idempotente por hecho y con un `TenantScope` por tenant | RF-VER-008 |
| `ExportJob` | a demanda | exports | Exportaciones asíncronas (§11.4) | RF-REP-012, RF-AUT-001 |
| `ImportValidationJob`, `ImportCommitJob` | a demanda (Outbox) | imports | Validan el CSV y confirman sobre la versión `FileSha256` (06 ENT-ImportJob): ≤ 1 en curso por tenant: solo un Worker adquiere el turno, con una toma atómica y exclusiva bajo el bloqueo por tenant (entre clases y reanudaciones va primero lo que espera desde antes y, entre las confirmaciones nunca tomadas, la de menor `AdmissionSequence`, con la selección y la toma atómicas; resolución del dueño del 22-dic-2026), y los demás esperan en SQL sin contar como en curso (un `commit` aceptado que espera en la cola no ocupa el turno, un job detenido en `Committing` lo suelta y una validación caída no cuenta; decisión del dueño del 17-dic-2026 sobre la P-04 de 06 §11), con *timeout* y cancelación; una validación interrumpida se retoma desde el principio al vencer su plazo, con un intento nuevo que borra las filas parciales, y una entrega duplicada no corre en paralelo; las retomas de un intento caído se cuentan en SQL (`RetakeCount`) y, agotadas, la validación pasa a `Failed` y la confirmación también si se comprueba en la misma transacción que no tuvo efectos, o si no se detiene, así que un archivo o una fila que tumban el Worker no retienen el turno del tenant; la confirmación persiste su progreso y se reanuda tras un reinicio sin aplicar una fila dos veces (D57). `ImportCommitJob` solo avanza un job que `POST /imports/{id}/commit` ya pasó a `Committing` con *compare-and-set*, así que la expiración de 24 h no alcanza a un `commit` aceptado que espera en la cola; un job detenido no lo avanza hasta que una reanudación, también con *compare-and-set*, limpia la detención. La reanudación no toma el turno: vuelve a competir por él con el mismo modo, con su turno propio y sin recuperar prioridad por antigüedad, y, al tomarlo, revalida permisos, archivo, filas, versiones y efectos ya aplicados. Soltar el turno no libera el bloqueo de duplicados (la UQ filtrada de `ImportJob` y el recibo) ni permite repetir efectos: una fila cuya clave de negocio (dentro del tenant y del `Kind`) coincide con la de una confirmación admitida antes y todavía sin reconciliar se aísla sin efectos, y su job se detiene (`KeyConflict`) hasta reconciliarla. La admisión del `commit` se serializa por tenant y asigna la precedencia `AdmissionSequence`, desde un contador persistente por tenant, conservada en reintentos y reanudaciones y distinta del turno de ejecución (`CommitRequestedAtUtc` guarda la hora real de la admisión y no decide la precedencia; decisión del dueño del 22-dic-2026); el conflicto se comprueba en la transacción que aplica los efectos, y en `AllOrNothing` un conflicto deja cero efectos de negocio. `KeyConflict` es una espera recuperable con el escalamiento de 24 h y 72 h; la reanudación vuelve a evaluar cada clave con el modo original (decisión del dueño del 19-dic-2026; 06 ENT-ImportJob, Turno liberado y conflicto de claves) | RF-ADM-007 |
| `ImportMaintenanceJob` | horario, por tenant | maintenance | `Expired` a las 24 h de la subida sin llegar a `Committing` (el mismo plazo único que la admisión del `commit`: vence con `CreatedAtUtc <= ahora − 24 h`), con *compare-and-set* y `ImportExpired` en la bitácora una sola vez por transición confirmada (actor sistema, `scope.from` = el estado que ganó), en la misma transacción que la transición, la liberación del turno y la solicitud del siguiente por Outbox; no borra el archivo ni las filas: las parciales de un `Validating` quedan como validación incompleta hasta R-OPS (06 ENT-ImportJob, Transiciones y Bitácora; resolución delegada 8093441960 del PR #547). Limpia el CSV de los jobs que llegan a `Committed`, `Failed` o `Expired` y los blobs de reservas de subida abortadas o vencidas sin job, tras comprobar que no hay una carga activa: consulta legal hold (D28, D56; un job sin filas o con la validación incompleta usa la regla de nivel tenant de las reservas huérfanas; si la consulta falla, pospone y alerta), borra de forma idempotente, verifica que el blob ya no existe y solo entonces registra `ImportFileDeleted` (borrado lógico; la eliminación definitiva llega al vencer el *soft delete*, §13.5); si Storage falla o el resultado es incierto, conserva la referencia, reintenta y alerta al agotar los reintentos. Reencola las validaciones caídas y, de respaldo, los jobs que esperan turno sin uno en curso en el tenant. Vigila las confirmaciones tomadas sin avance y sin detención (una que espera turno no cuenta y nunca se detiene por esperar): los reencola o, agotadas las retomas persistidas (`RetakeCount`; una validación que las agota pasa a `Failed`, y una confirmación también si se comprueba que no tuvo efectos), los detiene con motivo, instante y último avance, con alerta inmediata y recurrente, escalada a operación a las 24 h y con intervención y revisión documentada a las 72 h de la última detención (plazos configurables, sin expiración automática). Un job detenido no se reencola; solo lo saca una reanudación, que limpia la detención. Purga jobs, filas y reservas según 06 §8 solo con el borrado de su blob verificado (una reserva `Completed`, con la referencia ya en su job) y tras consultar legal hold con el alcance de sus filas (`HeldSkipped`, D28) (D57; 06 ENT-ImportJob) | RF-ADM-007 |
| `RetentionJob` | 03:00 `America/Mexico_City` diario, por tenant | maintenance | Selfies (90 días, D27) y coordenadas precisas (90 días, D34), bloqueo, supresión; recibos de importación de más de 5 años (`retention.usp_PurgeImportReceiptsOlderThan`, 06 §8); omite lo que tenga disputa, revisión abierta o legal hold (D28); reporte | PRV-023..026 |
| `TenantOffboardingJob` | diario | maintenance | Día 30 de la baja: fin de la exportación completa disponible; a más tardar día 90: `usp_PurgeTenant`, crypto-shredding y constancia (salvo instrucción escrita del cliente de conservar) | PRV-027, RF-PLT-005 |
| `KioskHeartbeatMonitorJob` | cada minuto | notifications | Alerta de kiosco sin latido | RF-ADM-016 |
| `TzdbUpdateJob` | semanal | maintenance | §12 | RNF-010 |
| `BillingMeteringJob` | diario | maintenance | `BillableEmployee` | RF-PLT-003 |
| Limpiezas | diario | maintenance | Outbox > 7 días, idempotencia > 24 h, notificaciones > 90 días, tokens push inactivos > 90 días, exportaciones vencidas | — |

Todos los jobs son **idempotentes** y reciben `TenantId` explícito; los recurrentes usan `RecurringJobOptions.TimeZone` con IDs IANA.

---

## 10. Notificaciones

### 10.1 Canales y residencia (ADR-013)

| Canal | Proveedor | Dónde se procesan los datos | Contenido permitido |
|---|---|---|---|
| **Push** | **FCM HTTP v1 (Android) y APNs con token .p8 (iOS), directo desde el Worker**; tokens nativos con `getDevicePushTokenAsync` de `expo-notifications` | Google y Apple (fuera de México); almacenan el mensaje mientras el dispositivo está desconectado | Texto **genérico** en es-MX + `notificationId` + `deepLink` (D26). **Sin nombres** (ni del destinatario ni de terceros), sin horas, sin motivos, sin tipo de incidencia, sin coordenadas. Ej.: "Tienes un aviso nuevo de tu equipo" / "Tienes una corrección por revisar" |
| **Correo** | **Azure Communication Services Email**, ubicación de datos **Estados Unidos** (México no está entre las ubicaciones de datos de ACS) | EE. UU. (y los servidores de correo del destinatario). **No es solo tránsito (D42):** ACS guarda en reposo allá el remitente (`MailFrom`) y, temporalmente, las direcciones de destinatarios con rebote duro | **Igual de genérico que el push** (D22, D26): saludo sin nombre, sin nombres de personas, sin detalles de jornada; solo conteos agregados y un enlace que exige iniciar sesión (enlaces de descarga ≤ 24 h, D39). Sin adjuntos con datos personales |
| **SMS** | Proveedor por definir (`ISmsSender`); solo OTP y activación en MVP | Fuera de México (según proveedor) | Código + nombre del producto |
| **In-app** | `notif.Notification` en SQL (Mexico Central) | México | Contenido completo según permisos, retención 90 días |

Se descarta **Expo Push Service** (otro subencargado en EE. UU. con tokens y payloads; FCM/APNs son inevitables de todos modos) y **Notification Hubs** (disponibilidad no verificada en Mexico Central y no elimina el paso por FCM/APNs). Todos los envíos de fuera de México se listan en el inventario de subencargados (PRV-003, PRV-030).

### 10.2 Flujo

1. Un evento de integración (`LateArrivalNoticeSubmittedV1`, `CorrectionProposedV1`…) llega a `Notifications`.
2. `RecipientResolver` aplica el catálogo de eventos (RF-NOT-003: destinatarios por rol y alcance, obligatoriedad).
3. `PreferenceEvaluator` aplica preferencias por evento × canal (RF-NOT-004) y la **ventana de desconexión** en la zona del destinatario (RF-NOT-007); lo no crítico se difiere con un job programado a la siguiente apertura de jornada.
4. Se crea `Notification` (in-app) y una `NotificationDelivery` por canal (estado, intentos, `providerMessageId`).
5. Senders (`IPushSender`, `IEmailSender`, `ISmsSender`) con reintentos (`Microsoft.Extensions.Http.Resilience`); tokens inválidos (FCM `UNREGISTERED`, APNs 410) se marcan y se cae a in-app + correo (RF-NOT-001 CA2).
6. Métricas de entrega: p95 entrega al proveedor ≤ 10 s para avisos de retardo (RNF-021).

### 10.3 Plantillas y reglas

- Plantillas Liquid (Fluid) es-MX versionadas en el repo por evento × canal, con variables tipadas. Cada variable lleva clasificación (`Public`, `Personal`, `Sensitive`); **una prueba de contrato** falla si una plantilla de push **o de correo** usa una variable `Personal` o `Sensitive` (PRV-029, D22, D26); solo las plantillas in-app pueden usarlas.
- Recordatorios de marcaje: **notificaciones locales** programadas por la app a partir del horario en caché (funcionan offline), canceladas al marcar; push del servidor como respaldo (RF-MAR-011).
- Resumen diario para jefes (RF-NOT-008): correo o push con **conteos** y enlace; el detalle se ve en la app/web.
- Escalamiento: jobs diferidos (§9.2) en horas laborables del aprobador; notifican a ambos niveles.
- Faltante escalado (`MissingPunchEscalatedV1`, RN-025, D59): un solo aviso web por tenant, ocurrencia y canal (06 ENT-MissingPunchEscalationNotice), sin recordatorios. `RecipientResolver` toma `recipient` como categoría de enrutamiento y revalida al entregar el estado de la ocurrencia, el destinatario y su alcance (traslados y bajas, D63); un administrador sin permiso y alcance de RH no recibe el aviso. Sin destinatario, el aviso queda no enrutable y se genera la alerta minimizada de §16. El aviso cuenta como entregado solo cuando se crean las `Notification` de sus destinatarios, nunca porque el outbox procesó el evento; lo que no se entrega lo retoma `MissingPunchNoticeReconciliationJob` (§9.2).

---

## 11. Reportes y métricas

### 11.1 Modelo de lectura

- **Grano base:** `rep.DailyEmployeeFact` — una fila **densa** por (tenant, trabajador, `WorkdayDate` con relación vigente) con dimensiones **vigentes a esa fecha** (`EmployerId`, `WorkSiteId`, `DepartmentId`, `ManagerEmployeeId`, modalidad base y efectiva, `WorkdayType`) y medidas en minutos enteros, banderas de calidad y la categoría de ausencia `AbsenceCategory`. **El contrato de columnas es 04 §2.2** (`ENT-DailyEmployeeFact`, 06 §3.11). Los **equipos y grupos de políticas son multivaluados** (D38): van por puentes con vigencia (`rep.EmployeeTeamBridge`, `rep.EmployeePolicyGroupBridge`), no como columna `TeamId`.
- **Otros hechos** (04 §2.1): `rep.WeeklyEmployeeFact` (extra, tope art. 59 con `LegalOverflowMinutes`, resumen semanal), `rep.DailySignalFact`, `rep.RequestFact`, `rep.CorrectionFact`, `rep.VacationPeriodFact`, `rep.AlertFact` y los snapshots de cierre `rep.DailyEmployeeFactSnapshot`/`rep.WeeklyEmployeeFactSnapshot` (RN-224).
- **Índice columnstore no agrupado** sobre los hechos diario y semanal: combinaciones no materializadas por `GROUP BY` al vuelo (año 3: ~110 M filas/año; un tenant-mes de 25,000 trabajadores = 775 k filas, segundos o menos). RLS es compatible con columnstore (no lo es con vistas indexadas, por eso no se usan).
- **Agregados materializados desde el MVP** (D23 elimina la réplica; 04 S-09): `rep.PeriodUnitFact` (unidad organizacional × semana/mes/año/periodo de nómina × modalidad), refrescado por `AggregateRefreshJob` cada 5 min sobre las claves marcadas en `rep.AggDirty` (frescura ≤ 15 min, 04 §7.1). Sirve los tableros de periodo y de dirección (RNF-011: ≤ 5 s con 25,000).
- **Dirección (`ExecutiveViewer`, D40):** solo lee `rep.PeriodUnitFact` y agregados con supresión de celdas pequeñas (§8.5); el tablero muestra **dos** métricas de ausentismo, total y no justificado (D41, MET-007).
- `rep.EmployeeDim` (proyección con nombre y número de empleado para listas) alimentada por eventos de `Organization`; se suprime junto con el trabajador.

### 11.2 Recálculo incremental

- Cualquier cambio en las entradas de una jornada (marcaje, cambio de estado, corrección aceptada o resuelta, solicitud aprobada o cancelada, horario o modalidad asignados, festivo, política) emite `WorkdayInputsChangedV1(tenantId, employeeId, workdayDate[, rango])`.
- `att.RecalcQueue` con clave única `(TenantId, EmployeeId, WorkdayDate)` **coalesce** cambios en ráfaga; `RecalculateWorkdaysJob` toma lotes, recalcula con el motor de reglas de 03 (función pura `WorkdayCalculator.Calculate(inputs, ruleSet) → WorkdayResult`), actualiza `att.WorkdayRecord` (proyección versionada con `CalculationVersion` y `RuleSetVersion`) y hace *upsert* del hecho diario.
- Marcajes tardíos (offline) y correcciones sobre **periodos cerrados**: se recalcula el registro y el hecho, y el delta se marca como "ajuste extemporáneo" para la siguiente exportación de nómina (RF-COR-008, RF-INT-001); el archivo ya exportado no cambia.
- Cambios masivos (política que afecta a 1,240 trabajadores, RF-ADM-012): recálculo por lotes acotado a periodos abiertos, con progreso visible.
- **Tablero del día** (RF-REP-001): consulta directa a `att.WorkdayRecord` + `time.PunchView` del día con alcance aplicado; caché 30 s por (tenant, alcance); la web consulta cada 30 s (sin SignalR en MVP).

### 11.3 Consultas pesadas

- **Sin réplica de lectura en el MVP (D23, ADR-019):** General Purpose no ofrece réplicas legibles, así que reportes, tableros de periodo y exportaciones leen del **primario** con el principal `jornada_reader`. Se sostiene porque (a) leen **agregados precalculados** (`rep.DailyEmployeeFact`, `rep.WeeklyEmployeeFact`, `att.WorkdayRecord`) con columnstore, no marcajes crudos; (b) *Read Committed Snapshot* (activo por defecto) evita bloqueos con las escrituras del pico; (c) las exportaciones corren en la cola `exports` con ≤ 2 trabajos por instancia, en *streaming* y con aislamiento `SNAPSHOT` para el corte; (d) las exportaciones masivas programadas evitan las ventanas pico (06:30–09:30 y 21:30–22:30).
- **Tras migrar a Hyperscale** (disparadores de ADR-019 §5): la cadena `SqlRead` pasa a `ApplicationIntent=ReadOnly` (réplica HA) y, si compite con la recuperación ante fallas, se agrega una **réplica con nombre** para reportes y exportaciones. No requiere cambios de código.
- Límites: consultas de reportes con `CommandTimeout` 30 s; más de 10,000 filas → asíncrono (RF-REP-012).

### 11.4 Exportaciones asíncronas

- `rep.ExportJob(Id, TenantId, Kind, Filters, Template, Status, RequestedBy, Reason, Reference, CreatedAtUtc, CompletedAtUtc, ExpiresAtUtc, FilesSha256…)`; motivo obligatorio para exportaciones de autoridad (RF-AUT-005); bitácora con alcance y hash (PRV-035).
- Generación en `Jornada.Worker` con *streaming* a Blob `exports/{tenantId}/{exportId}/…`: CSV (UTF-8 con BOM, separador configurable), XLSX en streaming (MiniExcel; tipos reales, RF-REP-012), PDF (QuestPDF; licencia Community gratuita para ingresos < US$ 1 M anuales, después Professional).
- **Exportación para la autoridad** = paquete de §5.7, construido con una transacción `SNAPSHOT` (en el primario en el MVP; en la réplica tras Hyperscale) con corte en el `seq` de cada cadena al iniciar (el manifiesto declara los cortes). Plantilla de columnas tomada de `RegulatoryParameterSet` (RF-AUT-006, NRM-058): el generador interpreta la plantilla, no hay código por formato.
- **Descarga** por la API autenticada (stream con auditoría `ExportDownloaded`). El archivo se conserva **7 días**; cada **enlace de descarga** es un token firmado (HMAC del servidor, ligado a usuario, tenant y archivo) que caduca en **≤ 24 h** y se regenera bajo demanda mientras el archivo exista (D39, SEC-054); el token no sustituye a la sesión. Firma del manifiesto con Key Vault (`export-signing`), cifrado opcional del ZIP con contraseña (AES-256, SEC-054).
- Objetivos: 1 trabajador × 1 año ≤ 30 s; 5,000 × 1 mes ≤ 15 min; nómina 5,000 × quincena ≤ 2 min (RNF-012).
- **Exportación a nómina:** motor de *layouts* (`PayrollExportLayout`: CSV, TXT ancho fijo, XLSX) con mapeo de conceptos y marcas de disputa y ajuste (RF-INT-002/003).

---

## 12. Zona horaria y tiempo (ADR-015)

| Tema | Decisión |
|---|---|
| Instantes en BD | `datetime2(3)` en **UTC**, columnas con sufijo `Utc` (`OccurredAtUtc`) |
| Hora de pared del dispositivo | `datetimeoffset(3)` (conserva el desplazamiento capturado) |
| Fechas de negocio | `date` (`WorkdayDate`); horas de horario `time(0)` |
| Zonas | Identificadores **IANA** `varchar(64)` (02 §4.3); nunca desplazamientos fijos ni zonas de Windows; no usar `AT TIME ZONE` en SQL |
| Dominio y reglas | **NodaTime 3.x** (`Instant`, `LocalDate`, `LocalDateTime`, `ZonedDateTime`, `DateTimeZone`, `Duration`, `Period`) en `Scheduling`, `Attendance`, `Requests`. Motivo: tipos distintos para instante vs. fecha local evitan los errores clásicos de cruce de medianoche, horario de verano fronterizo y jornadas en otra zona (RNF-010) |
| Persistencia | Convertidores EF propios: `Instant ↔ DateTime(UTC)`, `LocalDate ↔ DateOnly`, `LocalTime ↔ TimeOnly` (sin librerías de terceros) |
| API | `DateTimeOffset` (instantes, ISO 8601 con desplazamiento; UTC `Z` para instantes del servidor), `DateOnly`, `TimeOnly` y strings IANA; NodaTime no aparece en el contrato OpenAPI (cliente TS simple) |
| Reloj | `TimeProvider` (.NET) inyectado en todo; adaptador `IClock` de NodaTime sobre `TimeProvider`; pruebas con `FakeTimeProvider` |
| tzdb | NodaTime trae su tzdb, pero RNF-010 exige actualizar ≤ 7 días tras cada versión IANA: `TzdbUpdateJob` descarga el `.nzd` publicado por NodaTime, lo valida (pruebas con las zonas mexicanas, incluidas las fronterizas con horario de verano), lo guarda en Blob y las instancias lo cargan con `TzdbDateTimeZoneSource.FromStream` al reiniciar; también se empaqueta en cada build |
| Reloj del servidor | Hosts de App Service y Azure SQL sincronizados por la plataforma con NTP (RNF-009: deriva ≤ 100 ms); `receivedAt` siempre lo fija la aplicación con `TimeProvider`, no la BD, para un solo origen de tiempo |
| Clientes | Solo **muestran**: `Intl.DateTimeFormat` con `timeZone` IANA enviado por el servidor (hora local de captura y de referencia, Z6/Z7). Ningún cálculo de jornada en el cliente |

---

## 13. Datos y almacenamiento — principios para `06-modelo-de-datos.md`

### 13.1 Convenciones

- **Esquema por módulo** (§3.2); tablas en **PascalCase singular** en inglés con los nombres del glosario (`time.Punch`, `org.WorkSite`); columnas PascalCase; FKs `<Entidad>Id`; instantes `…Utc`; enumeraciones como `varchar(32)` con el nombre en inglés (legible en exportaciones y consultas) y `CHECK` de dominio.
- Cada módulo tiene su `DbContext` con `HasDefaultSchema` y su tabla de historial de migraciones en su esquema.
- **Sin FKs entre esquemas de módulos distintos** (las referencias son IDs; la consistencia la garantizan los contratos y eventos). FKs normales dentro de un esquema.

### 13.2 Claves

- **ID público:** `uniqueidentifier` con **UUIDv7** generado en la aplicación (`Guid.CreateVersion7()`); el móvil genera `ClientPunchId` UUIDv7.
- **Cuidado:** SQL Server ordena `uniqueidentifier` comparando primero los últimos 6 bytes, así que UUIDv7 **no** es secuencial para SQL Server. Por eso, en tablas de alto volumen el índice agrupado **no** es el GUID:
  - `time.Punch`: agrupado `(TenantId, EmployeeId, OccurredAtUtc, Id)`; PK no agrupada `(Id)`; único `(TenantId, ClientPunchId)`.
  - `integ.LedgerEntry`: agrupado único `(TenantId, EmployeeId, Seq)`.
  - `outbox.OutboxMessage`, `compl.AuditEntry`: `bigint IDENTITY` agrupado con `OPTIMIZE_FOR_SEQUENTIAL_KEY = ON`.
  - Tablas de catálogo y configuración (bajo volumen): PK agrupada en `Id`.
- Concurrencia optimista con `rowversion` en agregados mutables (configuración, solicitudes); la API la expone como `ETag`.

### 13.3 Append-only, auditoría y supresión

- Tablas probatorias de §5.2: solo INSERT (permisos + trigger), sin columnas de datos personales en claro, sin texto libre (va a tablas suprimibles con compromiso en ledger).
- **Tablas suprimibles separadas** (1:1 con el hecho): `time.PunchLocation` (coordenadas cifradas + sal + `RetainUntilUtc`), `time.PunchNote`, `time.PunchNetwork`, `time.PunchEvidence` (referencia al blob de selfie). La retención opera con `DELETE`/`UPDATE` sobre ellas sin tocar el registro probatorio.
- **Sin borrado lógico genérico.** Las entidades de configuración usan ciclo de vida (`Active/Inactive`, "desactivar" de RF-ADM-002). Los datos personales se **suprimen físicamente** o se **disocian** según la política (08 §4.4). Estado de bloqueo (`Blocked`) con política de acceso de solo auditor (PRV-024).
- **Historia de negocio con vigencias explícitas** (`ValidFrom`/`ValidTo` en `date`) para relaciones laborales, asignaciones, modalidades, horarios, jefes, geocercas versionadas y parámetros normativos (02 P-6, RF-ADM-004 CA2). El "antes/después" administrativo va a `AuditEntry`.
- **Tablas temporales del sistema:** no se usan para datos personales (su historia impide la supresión sin desactivar el versionado). Si se usan para configuración, su historia debe llevar predicado RLS (SEC-002; solo el filtro, 06 §4.2), y ningún principal de runtime tiene DML sobre ella ni puede desactivar el versionado (TST-119).
- `compl.AuditEntry`: append-only, cadena por tenant, campos sensibles enmascarados en `Before/After` (JSON), retención 5 años (SEC-045, RNF-023).

### 13.4 Particionamiento, índices y picos

- **Sin particionamiento activo en el MVP.** General Purpose (D23) admite hasta 1–4 TB según los vCores (ADR-019); el volumen del año 1 (~0.25 TB) cabe con holgura y el del año 3 (~1.2–1.5 TB) es uno de los disparadores de migración a Hyperscale. La función y el esquema de partición mensual se crean desde la primera migración (06 §7) y las claves incluyen `…Utc` para permitir particionar por mes (`Punch`, `LedgerEntry`, `RiskSignal`, `AuditEntry`) si las mediciones del año 2 lo justifican, junto con el **archivado** a Blob (Parquet por tenant-año, verificable) para RNF-031.
- **Ruta caliente del marcaje:** índices mínimos en tablas de inserción (cada índice extra cuesta en el pico). Lecturas de estado por trabajador en tablas pequeñas mutables: `time.EmployeePunchState` (último marcaje, tipo, hora, celda de ubicación) e `integ.ChainHead`, ambas con una fila por trabajador y bloqueo de fila.
- Lotes de sincronización: inserción por lotes con un solo viaje por tabla (EF Core 10 *batching*) dentro de la transacción del lote, una entrada de ledger por marcaje.
- `FILLFACTOR` 90 en índices agrupados por `(TenantId, EmployeeId, …)` (inserciones distribuidas).

### 13.5 Cifrado y blobs

- TDE (por defecto, incluye respaldos) + cifrado de sobre de la aplicación para columnas sensibles (`varbinary(max)` + `KeyVersion`): coordenadas precisas, CURP/RFC/NSS, domicilio de teletrabajo, metadatos de salud, secretos de kiosco, referencias biométricas (Fase 2). Índices ciegos HMAC para búsqueda exacta (§5.8).
- Cuenta de Storage `stjornada<env>` (ZRS, sin acceso público ni claves compartidas; solo Entra ID) con contenedores: `selfies`, `attachments`, `exports`, `imports`, `tzdb`, `basemaps`. Nombres con UUID aleatorio, sin datos personales en nombres ni metadatos; etiquetas de índice `retainUntil`; *soft delete* 7 días; versionado deshabilitado en `selfies`, `exports` e `imports` (para que el borrado sea real; el CSV temporal de `imports` lo borra `ImportMaintenanceJob`, no una regla de ciclo de vida, D57). Ninguna purga de filas borra la última referencia (`BlobPath`) a un blob de `imports` cuyo borrado no se haya verificado; `ImportFileDeleted` acredita el borrado lógico y la eliminación definitiva llega al vencer el *soft delete* (06 ENT-ImportJob). Anclajes en la cuenta WORM separada (§5.6).
- **Contenedor `selfies`** (propuesta del 26-dic-2026 de BLK-F1-023, parte 23b; la confirma la fusión de su PR de documentación, sin `D##`):
  - **Objetos.** Escritura única (`If-None-Match: *`), `application/octet-stream`, solo texto cifrado y **sin metadatos** (la CEK vive solo en SQL, 06 §6); etiqueta `retainUntil` en UTC y de ancho fijo (`uuuu-MM-ddTHH:mm:ss.fffZ`, redondeada hacia arriba al milisegundo, nunca anterior a `RetainUntilUtc`), que es un índice y nunca la autoridad. **Sin regla de ciclo de vida** que borre por etiqueta: el borrado es del job, con el ETag verificado (§7.5). La aplicación nunca crea el contenedor (lo crea Bicep). Sin SAS ni Shared Key (D33, 07 §1.11).
  - **Permisos.** Roles personalizados con las `DataActions` exactas (`Microsoft.Storage/storageAccounts/blobServices/containers/blobs/…`), asignados al alcance del contenedor `selfies`: la definición publicada de `Storage Blob Data Contributor` no enumera las operaciones de etiquetas, y no se sube a `Storage Blob Data Owner`. **API:** `write` y `read` (la lectura sirve para reconciliar) y `tags/write` (un Put Blob con etiquetas la exige). **Worker:** `read` y, cuando se habilite la retención, `tags/read`, `filter/action` y `delete`; `tags/write` solo si reindexa la etiqueta. Ninguna identidad administra ni borra contenedores ni tiene credenciales delegadas. Bicep y sus guardas se revisan, y los roles se validan en *staging* autorizado con las identidades administradas reales: carga con etiqueta, consulta acotada al contenedor, lectura, y como negativas el borrado desde la API, el acceso a otros contenedores y la carga desde el Worker si no está prevista. Azurite no acredita RBAC (D56, D61).

---

## 14. API — principios para `07-api.md`

1. **REST + JSON**, Minimal APIs agrupadas por módulo (`MapGroup("/api/v1/punches").WithTags("Punches")`), `TypedResults` para un OpenAPI preciso. **OpenAPI 3.1** generado por `Microsoft.AspNetCore.OpenApi` (.NET 10) **en build** (`Microsoft.Extensions.ApiDescription.Server`) a `openapi/v1.json` versionado en el repo.
2. **Versionado** por ruta (`/api/v1`); cambios incompatibles solo en `/v2` con 6 meses de aviso (RNF-029). En CI, `oasdiff breaking` contra `main` bloquea cambios incompatibles en `v1`.
3. **Idempotencia:** marcajes por `clientPunchId`; demás `POST` que crean recursos con cabecera `Idempotency-Key` (UUID), guardada 24 h en `api.IdempotencyRecord(TenantId, Key, RequestHash, Status, Body)`; misma clave con cuerpo distinto → `422`.
4. **Paginación por cursor** (`?limit=50&cursor=…` → `nextCursor`), orden estable; conteos totales solo bajo demanda (`?includeTotal=true`) en listas acotadas.
5. **Errores RFC 9457 Problem Details** (`AddProblemDetails`): `type` = `https://errors.jornada.mx/{code}`, `code` estable (p. ej. `DpaNotAccepted`, `PunchOutOfWindow`), `traceId`, `errors` de validación; mensajes es-MX para mostrar. Nunca filtrar existencia de recursos de otro tenant (404).
6. **Validación:** validación integrada de Minimal APIs (.NET 10) con anotaciones en DTOs para forma; reglas de negocio en los handlers (`Result` → Problem Details). DTOs explícitos por operación (sin *mass assignment*, SEC-043); límites de tamaño por endpoint (selfie ≤ 2 MB, lote ≤ 50).
7. **Rate limiting** (`Microsoft.AspNetCore.RateLimiting`, *token bucket* particionado): por tenant, usuario, dispositivo y kiosco, con **prioridades**: marcaje en línea > lote de sincronización > lectura > reportes/exportaciones; `429` + `Retry-After`. Regla de WAF por IP como primera barrera (SEC-055, SEC-027). Contadores en memoria por instancia en MVP (aproximación aceptable con 2–6 instancias); Redis si se requieren límites exactos. Excepción: los límites por tenant de la política `imports` (07 §1.7, D57) se cuentan en SQL con las reservas de subida, bajo un bloqueo por tenant en la transacción que las inserta (06 ENT-ImportJob), para que valgan entre instancias.
8. **Tiempo y formatos:** §12; IDs UUID en minúsculas; montos y duraciones en minutos enteros.
9. **Concurrencia:** `ETag`/`If-Match` en actualizaciones de configuración.
10. **Versión de app:** cabecera `X-App-Version`; versión no soportada → `426` excepto `/sync/*` y `/time` (RNF-028).
11. **Endpoints especiales:** `GET /api/v1/time`, `POST /api/v1/sync/punches`, `POST /api/v1/devices`, `POST /api/v1/kiosks/pair`, públicos `GET /verify/{code}` y `/.well-known/jwks.json`.
12. **Cliente TypeScript compartido** (`packages/api-client`) generado con **Orval** desde `openapi/v1.json`: funciones `fetch` tipadas + *hooks* TanStack Query + esquemas Zod (reutilizados en formularios). *Mutator* propio por plataforma: web (cookie + `X-CSRF`), móvil y kiosco (Bearer + refresh ligado al dispositivo + `X-App-Version`). La generación corre en CI y falla si el cliente versionado difiere del contrato.

---

## 15. Frontends

### 15.1 Monorepo

```
apps/
  web/        React 19 + TypeScript + Vite; React Router 7; servida por Jornada.Api (wwwroot) → mismo origen
  mobile/     Expo SDK 58 (React Native 0.88, New Architecture, Hermes), Expo Router — bundle mx.jornada.app
  kiosk/      Expo SDK 58, Expo Router — bundle mx.jornada.kiosk
packages/
  api-client/     generado (Orval)
  device-keys/    módulo nativo Expo (Kotlin/Swift): llaves, firma, atestación, reloj monotónico (§6.1)
  offline-queue/  cola SQLCipher + protocolo de sync (compartido por mobile y kiosk)
  i18n/           recursos es-MX (i18next), formateadores de fecha/hora/número
  shared/         enums, reglas de presentación, utilidades
```
- **Gestor:** **pnpm 10** con *workspaces* (soporte de monorepo de Expo); `node-linker=hoisted` si Metro lo requiere (validar en el spike). Node 24 LTS. Scripts por workspace; Turborepo opcional si el tiempo de build lo pide.
- Lint y formato: ESLint + Prettier; TypeScript `strict`; regla de lint que prohíbe cadenas visibles sin i18n (RNF-015).

### 15.2 Web

- **Estado de servidor:** TanStack Query 5 (hooks generados); estado de UI local con React (sin Redux).
- **Formularios:** React Hook Form + Zod (esquemas generados del OpenAPI + reglas de UI).
- **i18n:** i18next es-MX; fechas dd/mm/aaaa, 24 h por defecto (RNF-015); `Intl` con zona IANA.
- **Mapas:** MapLibre GL + PMTiles propio (§7.2).
- **Seguridad:** CSP estricta emitida por el host (sin `unsafe-inline`; *nonce* si hace falta), `frame-ancestors 'none'`, `Referrer-Policy`, cookies `__Host-` (SEC-044).
- **Restricciones para la librería de componentes (la elige 09):** WCAG 2.2 AA verificable (RNF-013), componentes localizables a es-MX, tabla de datos con virtualización y columnas fijas (matriz trabajador × día), selector de fecha con zona horaria, compatible con React Hook Form, *theming* por *tokens*, licencia OSS permisiva o costo explícito (evitar dependencias "enterprise" obligatorias para funciones básicas), sin dependencias que requieran `unsafe-inline` en CSP.

### 15.3 Móvil y kiosco

- **Requiere *development builds*** (EAS Build): SQLCipher, `@jornada/device-keys`, detección de rostro en dispositivo; Expo Go no sirve (SQLCipher no está en Expo Go).
- **Librerías Expo:** `expo-sqlite` (SQLCipher), `expo-secure-store`, `expo-location`, `expo-camera`, `expo-image-manipulator`, `expo-notifications` (tokens nativos), `expo-auth-session`/`expo-web-browser`, `expo-local-authentication`, `expo-network`, `expo-keep-awake` (kiosco). TanStack Query con persistencia sobre la base cifrada para el historial de 31 días.
- **Almacenamiento seguro:** tokens y llave de la base en `expo-secure-store`; nada sensible en `AsyncStorage`; `android:allowBackup=false`; `FLAG_SECURE` en pantallas de selfie e historial (SEC-039, SEC-041).
- **Actualizaciones OTA (EAS Update):** solo JS/recursos; política `runtimeVersion: fingerprint` (una actualización nunca llega a un binario con nativo incompatible); **firma de código de actualizaciones** (`codeSigningCertificate`) para que solo se ejecuten bundles nuestros; canales `production`/`pilot`; despliegue gradual por porcentaje y *rollback*. **Riesgos:** una OTA defectuosa puede romper el marcaje de toda la plantilla en minutos → pruebas E2E en granja de dispositivos antes de publicar, despliegue escalonado 5 % → 25 % → 100 %, *kill switch* remoto por *feature flag* y la cola offline como red de seguridad; cumplir las políticas de tiendas (no cambiar el propósito de la app por OTA).
- **Build y publicación:** EAS Build (perfiles `development`, `preview`, `production`), EAS Submit a tiendas con *phased release*. EAS procesa código, no datos personales.
- **Telemetría móvil:** OpenTelemetry/Application Insights hacia el workspace de Mexico Central con *scrubbing* (sin Sentry en MVP para no sumar un subencargado fuera de México); fallos nativos desde Play Console y App Store Connect (agregados).

---

## 16. Observabilidad

- **Instrumentación:** OpenTelemetry .NET (trazas, métricas, logs) con la **Azure Monitor OpenTelemetry Distro** en `Jornada.ServiceDefaults`; Application Insights *workspace-based* sobre **Log Analytics en Mexico Central** (Microsoft documenta resiliencia de zona para Log Analytics en Mexico Central). Web y móvil envían telemetría al mismo workspace.
- **Logs estructurados** con `LoggerMessage` generado por código y **clasificación de datos + redacción** (`Microsoft.Extensions.Compliance.Redaction`): atributos `[PersonalData]`, `[SensitiveData]`; `employeeId`/`userId` se registran **seudonimizados con HMAC** (llave rotada), coordenadas, tokens, CURP, correos, IP e imágenes **nunca** (SEC-047, PRV-002). Sin cuerpos de request; instrumentación SQL sin parámetros ni texto con literales.
- **Correlación:** `traceparent` W3C de cliente a servidor; `tenant.id` como dimensión (no es dato personal); `X-Request-Id` devuelto al cliente y mostrado en errores para soporte.
- **Métricas propias** (`Meter "Jornada"`): `punch.received` / `punch.recorded` por canal, método y estado; `punch.sync.lag` (histograma `receivedAt − occurredAt`); `verification.failure` por método; `risk.signal` por código; `ledger.append.duration`; `outbox.lag`; `anchor.job.status`; `kiosk.heartbeat.age`; `notification.delivery.latency` por canal.
- **Alertas** (Azure Monitor → grupo de acción de guardia): disponibilidad sintética de `/health` y de un marcaje sintético (pruebas de disponibilidad de App Insights; solo datos sintéticos); 5xx > 1 %; p95 de marcaje > 500 ms (RNF-004); CPU/log IO de SQL > 80 %; `outbox.lag` > 2 min; jobs fallidos en `critical`; **anclaje no generado o discrepancia de integridad (P1)**; DML sobre tablas probatorias; violaciones RLS (33504); picos de `Reject`; exportaciones masivas (SEC-046); importación detenida en `Committing` (inmediata y recurrente; escala a operación a las 24 h y exige intervención con revisión documentada a las 72 h, D57) y limpieza de importaciones pospuesta por no poder evaluar la retención legal o con los reintentos de Storage agotados (06 ENT-ImportJob); avisos de faltante escalado no enrutables (RN-025: solo tenant, conteo y una referencia opaca, sin nombres, marcajes ni detalle laboral); expiración de certificados; *throttling* de Key Vault.
- **Tableros:** Azure Workbooks — operación (tasa de marcaje, latencias, colas), sincronización (retraso por versión de app), verificación (fallas por método), kioscos (latidos), notificaciones (entrega), integridad (anclajes por día).
- **Retención:** 90 días interactivo en Log Analytics; tablas de seguridad 1 año (D13 de 08); auditoría de negocio en SQL 5 años. Límite diario de ingesta y muestreo adaptativo para controlar costo.
- **Defender for Cloud** (App Service, SQL, Storage, Key Vault) y auditoría de Azure SQL hacia el mismo workspace.

---

## 17. Seguridad — trazabilidad SEC/PRV (MVP) → mecanismo

| ID | Mecanismo en esta arquitectura | § |
|---|---|---|
| SEC-001 | `docs/security/threat-model.md` revisado por release mayor (checklist en la plantilla de release) | 18.5 |
| SEC-002 | RLS con `SESSION_CONTEXT` read-only, filtro + bloqueo, prueba de cobertura | 4.2 |
| SEC-003 | Filtros EF + suite de aislamiento generada del OpenAPI | 4.5 |
| SEC-004 | Principales `jornada_api/identity/worker/retention/reader/migrator` con identidades administradas | 4.4 |
| SEC-005 | `DENY` + triggers `INSTEAD OF` + auditoría SQL en tablas probatorias | 5.2 |
| SEC-006 | Cadena SHA-256 por trabajador, JCS, `seq` único, inserción serializada por trabajador | 5.3–5.5 |
| SEC-007 | Raíz Merkle diaria por razón social en cuenta WORM separada con política bloqueada | 5.6 |
| SEC-009 | `VerifyIntegrityJob`, `jornada-verify` (offline/online), página `/verify` | 5.7 |
| SEC-011 | `receivedAt`, `deviceWallClock`, `trustedOccurredAt` + fuente y desfase | 6.5 |
| SEC-012 | Llave P-256 no exportable por instalación; firma ECDSA del sobre JCS | 6.1–6.2 |
| SEC-013 | `clientPunchId` único, `deviceSeq`, ventana offline | 6.4 |
| SEC-014 | Reloj monotónico con reposo + `bootId`; `lastSync` autenticado con `timeToken` del servidor; señales de hora | 6.5 |
| SEC-015 | Key Attestation, Play Integrity (`requestHash`), App Attest; veredictos como señales sin caché | 6.1, 7.1 |
| SEC-016 | `mocked`/`isMock`, heurísticas servidor (velocidad, precisión, repetición, IP) | 7.1–7.2 |
| SEC-017 | QR HMAC estilo TOTP, ventana ±1, variante QR del trabajador | 7.3 |
| SEC-018 | Emparejamiento de un solo uso, `private_key_jwt`, alcance `kiosk:punch`, revocación, latido | 7.4 |
| SEC-019 (guía) | Guía de modo dedicado/MDM | 7.4 |
| SEC-020 | `ForwardedHeaders` solo de la subred del Application Gateway; CIDR por centro; ASN local | 7.6 |
| SEC-021 | Tubería de verificación, catálogo de señales con severidad configurable, `Reject` solo criptográfico | 7.1 |
| SEC-022 | Vinculación con atestación, límite de dispositivos, `SharedDevice` | 6.1, 7.1 |
| SEC-023 | Code+PKCE, OTP/contraseña con verificación de filtradas, passkeys | 8.2–8.4 |
| SEC-024 | MFA obligatoria (TOTP/passkeys) + reautenticación ≤ 10 min | 8.3 |
| SEC-026 | Access 15 min, refresh con rotación + reutilización revoca familia, refresh ligado a dispositivo, inactividad web 30 min | 8.2 |
| SEC-027 | Rate limit por IP/cuenta, OTP ≤ 5 intentos y 5 min, mensajes genéricos | 8.4, 14 |
| SEC-028 | Permisos + `ScopeAuthorizationHandler` + tablas de cierre; denegación por defecto | 4.6, 8.5 |
| SEC-029 | Pruebas generadas desde `PermissionMatrix` × OpenAPI | 8.5 |
| SEC-030 | PIM/JIT para Azure y BD, break-glass con alerta, sin acceso directo en operación normal | 4.4, 18 |
| SEC-031 | Política TLS de Application Gateway (TLS 1.2 mínimo, 1.3 preferido), HSTS con preload, `Encrypt=True` | 18.3 |
| SEC-032 | TDE y SSE por defecto, auditados con Azure Policy | 18.2 |
| SEC-034 | Cifrado de sobre AES-256-GCM, DEK por tenant-año, KEK en Key Vault, índices ciegos | 5.8, 13.5 |
| SEC-035 | Contenedores privados, solo Entra ID, sin SAS ni Shared Key; imágenes subidas y servidas por la API con permiso y bitácora; roles personalizados por contenedor; selfies borradas por `RetentionJob` con el ETag verificado, sin lifecycle por etiquetas (`retainUntil` es un índice) | 7.5, 13.5 |
| SEC-036 | Key Vault RBAC, soft delete, purge protection, private endpoint, rotación anual de KEK | 18.3 |
| SEC-037 | Identidades administradas, OIDC de GitHub a Azure, secret scanning + push protection, cero secretos en apps | 18.4 |
| SEC-038 | Private endpoints para SQL, Storage y Key Vault (Service Bus no se usa en MVP); WAF_v2 con OWASP CRS | 2.2, 18.3 |
| SEC-039 | SQLCipher + SecureStore; selfies offline en la base cifrada; borrado tras `acked` | 6.3 |
| SEC-041 | Hermes, sin modo debug, R8, `allowBackup=false`, MobSF en CI | 15.3, 18.4 |
| SEC-042 | Checklists ASVS 5.0 L2 y MASVS v2 L1+RESILIENCE en el repo | 18.5 |
| SEC-043 | DTOs explícitos, límites de tamaño, verificación de tipo y del perfil cerrado del JPEG (estructural), eliminación de metadatos sin recodificar y 415 cuando quitarlos cambiaría la imagen | 7.5, 14 |
| SEC-044 | CSP estricta, cookies `__Host-` `SameSite=Strict`, `X-CSRF`, antiforgery | 8.2, 15.2 |
| SEC-045 | `AuditEntry` append-only con cadena por tenant, anclada diariamente | 5.6, 13.3 |
| SEC-046 | Defender for Cloud + alertas de exportación masiva, accesos sensibles, RLS, `Reject`, JIT | 16 |
| SEC-047 | Redacción por clasificación, HMAC de IDs, sin cuerpos ni parámetros SQL | 16 |
| SEC-048 | SQL General Purpose ZR (Hyperscale tras migración, ADR-019), PITR 35 días con backups ZRS, simulacro trimestral de restauración | 19 |
| SEC-050 | Dependabot, agentes IA (D52), Trivy (contenedores), PSRule (Bicep), ZAP en staging, licencias por PR (D52) | 18.4 |
| SEC-051 | Pentest externo antes de GA con alcance multi-tenant, offline y kiosco | 18.5 |
| SEC-052 | Runbooks de incidente (fuga entre tenants, kiosco comprometido, filtración de selfies, ruptura de integridad) | 19.4 |
| SEC-053 | Ramas protegidas, imágenes con *artifact attestations* de GitHub, EAS firmado, entornos sin datos productivos | 18.4 |
| SEC-054 | Manifiesto con SHA-256 por archivo + JWS ES256 con llave de Key Vault; enlace de descarga ≤ 24 h regenerable mientras el archivo exista (7 días, D39); cifrado opcional | 5.7, 11.4 |
| SEC-055 | Rate limiting por tenant/usuario/dispositivo/kiosco con prioridades; pruebas de carga; cuota de Play Integrity ampliada antes de GA | 14, 20 |
| SEC-058 | Proceso de personal (fuera de la arquitectura) | — |
| SEC-059 | Inventario de residencia (§19.1) + salidas de `az` adjuntas en `infra/residency/` antes de desplegar prod | 19.1 |
| SEC-060 | Instrucción verificable + validación de destino en proxy de salida (anti-SSRF/DNS rebinding), cifrado con llave del cliente, secretos en Key Vault, enfriamiento de 24 h (08 §4.11) | 19.5 |
| PRV-001 | Guardia `DpaAccepted` en comandos de invitación/alta (409 `DpaNotAccepted`) | 3.5 |
| PRV-002 | Telemetría con redacción y prueba automática del esquema de eventos; eventos de integración solo con IDs | 3.5, 16 |
| PRV-003 / PRV-030 | Inventario de subencargados versionado; Azure Policy *Allowed locations* = `mexicocentral` (+ `global` solo para DNS y ACS) que hace fallar el despliegue de recursos fuera de México | 19.1, 18.2 |
| PRV-004..007, 034, 036 | Módulo `Compliance`: plantillas versionadas (aviso, convenio), generación de PDF, eventos `PrivacyNoticeShown`/`AgreementAccepted` encadenados, re-aceptación por versión | 3.2, 5.2 |
| PRV-008..013 | Biometría apagada en MVP; selfie sin procesamiento biométrico (regla de arquitectura); `IFaceVerificationProvider` solo con consentimiento (Fase 2) | 7.5 |
| PRV-014 | Sin permisos de ubicación en segundo plano; verificación estática en el pipeline de EAS | 7.2 |
| PRV-015 | `time.PunchLocation` cifrada con `RetainUntilUtc`; borrado a 90 días (D34) y destrucción de la sal; en `Punch` solo resultado y distancia a 100 m | 5.3, 7.2, 13.3 |
| PRV-016, 037 | Defaults de política del tenant nuevo en `Platform`/`Organization` | — |
| PRV-017 | Historial y constancia PDF del trabajador desde las mismas fuentes que la exportación | 11.4 |
| PRV-018..021 | Bandeja ARCO con temporizadores (jobs diferidos) en `Compliance` | 9.2 |
| PRV-019 | Rectificación solo por `PunchCorrection` | 5.2 |
| PRV-022 | Señales nunca sancionan; `UnderReview` provisional; decisión humana registrada | 7.1 |
| PRV-023..026 | `RetentionJob` con un `IRetentionHandler` por módulo y almacén (SQL, Blob, caché, dispositivo vía sync), estados activo → bloqueado → suprimido, legal hold, prueba de búsqueda en todos los almacenes | 9.2, 13.3 |
| PRV-027 | `TenantOffboardingJob` + `usp_PurgeTenant` + crypto-shredding de la KEK del tenant | 5.8 |
| PRV-028 | Sin campo de diagnóstico; adjuntos cifrados con permiso solo RH | 13.5 |
| PRV-029 | Plantillas con clasificación de variables y prueba de contrato | 10.3 |
| PRV-031 | `SupportAccessGrant` con caducidad y auditoría visible al tenant | 8.5 |
| PRV-032 | Evento `SensitiveDataAccessed` en cada vista de selfie, coordenadas, adjunto o exportación | 7.5 |
| PRV-033 | Runbook de vulneraciones (≤ 24 h al responsable) | 19.4 |
| PRV-035 | Plantilla de exportación minimizada por defecto; inclusión de coordenadas/selfies con motivo y bitácora | 11.4 |

---

## 18. Despliegue e infraestructura

### 18.1 Entornos

| Entorno | Suscripción | Propósito | Diferencias con prod |
|---|---|---|---|
| `local` | — | Desarrollo con **Docker Compose** (`compose.yaml`, D53): SQL Server 2022 en contenedor (RLS idéntico), Azurite, emulación de proveedores; los hosts se ejecutan con `dotnet run` | Sin Azure |
| `dev` | `sub-jornada-nonprod` | Integración continua de `main` | 1 instancia P0v3, SQL General Purpose *serverless* (pausa automática), sin WAF, sin zona-redundancia |
| `staging` | `sub-jornada-nonprod` | Preproducción, DAST, pruebas de carga reducidas, simulacros | Topología de prod (WAF, private endpoints) a menor escala; **solo datos sintéticos** (SEC-053) |
| `perf` (temporal) | `sub-jornada-nonprod` | Pruebas de volumen del año 3 | Se crea y destruye con IaC |
| `prod` | `sub-jornada-prod` | Producción | — |

Grupo de administración `mg-jornada` con **Azure Policy**: *Allowed locations* = `mexicocentral` (excepción `global` solo para DNS y Communication Services, ver §19.1) con efecto *deny* (PRV-030), acceso público deshabilitado en SQL/Storage/Key Vault, TLS mínimo 1.2, configuración de diagnóstico obligatoria, Defender habilitado, TDE/SSE auditados (SEC-032).

### 18.2 IaC: Bicep (ADR-016)

- **Bicep** con **Azure Verified Modules** (`br/public:avm/res/...`), `infra/main.bicep` + `infra/modules/*` + `infra/env/{dev,staging,prod}.bicepparam`. Elegido sobre Terraform: nativo de Azure, sin archivo de estado que proteger, *what-if* integrado, mismo ecosistema que el dueño (.NET/Azure).
- Despliegue con **deployment stacks** (`az stack group create … --deny-settings-mode denyWriteAndDelete` en recursos críticos). La cuenta WORM y su grupo de recursos van en un **stack separado** con `CanNotDelete`.
- PR: `bicep build` + PSRule for Azure + `what-if` como comentario; merge: despliegue a `dev` → `staging` → `prod` con aprobación.
- Nomenclatura: `rg-jornada-{env}-mxc`, `app-jornada-{api|id|worker}-{env}`, `asp-jornada-{env}`, `sql-jornada-{env}-mxc`/`sqldb-jornada`, `stjornada{env}`, `stjornadaanchor{env}`, `kv-jornada-{env}`, `agw-jornada-{env}`, `log-jornada-{env}`, `acrjornada{env}`.

### 18.3 Red y borde

- VNet `vnet-jornada-{env}` (10.40.0.0/16): `snet-agw` (/24, Application Gateway), `snet-app` (/24, delegada a `Microsoft.Web/serverFarms` para integración de VNet de salida), `snet-pe` (/24, private endpoints). Zonas DNS privadas `privatelink.database.windows.net`, `privatelink.blob.core.windows.net`, `privatelink.vaultcore.azure.net`, `privatelink.azurewebsites.net`.
- **Entrada:** Internet → Application Gateway WAF_v2 (zone-redundant; política TLS predefinida moderna con TLS 1.2 mínimo y 1.3; reglas OWASP; regla de rate limit por IP; listeners `app.`, `id.` y `verify.` del dominio — `SUPUESTO:` dominio `jornada.mx`) → private endpoints de `Jornada.Api` y `Jornada.Identity` (acceso público de las apps deshabilitado). `Jornada.Worker` no tiene entrada.
- **Salida:** integración de VNet solo para tráfico privado (SQL, Storage, Key Vault por private endpoint); salida a Internet (FCM, APNs, ACS, SMS, Play Integrity) por las IP de salida de App Service.
- Certificados TLS en Key Vault referenciados por Application Gateway con identidad administrada; renovación automática (CA integrada o ACME).
- Sin DDoS Network Protection en MVP (≈ US$ 3,000/mes); protección de infraestructura por defecto + WAF + rate limiting. Reevaluar en año 2.

### 18.4 CI/CD (GitHub Actions)

| Workflow | Disparador | Pasos |
|---|---|---|
| `ci-backend.yml` | PR | restore → build (`TreatWarningsAsErrors`) → pruebas unitarias → `Jornada.ArchitectureTests` → `Jornada.IntegrationTests` (Testcontainers SQL Server: RLS, aislamiento, append-only, cadena) → verificador Python vs vectores dorados → regenerar `openapi/v1.json` y `api-client` (falla si difieren) → `oasdiff breaking` → paquetes prohibidos (`tools/check_banned_packages.py`) |
| `claude-code-review.yml` | PR de ramas del repositorio marcados como listos (Ready) y en cada push posterior; los borradores no se revisan y su check termina en rojo (**no corre** además en PR de Dependabot, de forks ni en los que modifican este workflow, D52) | Revisión de código y de seguridad por agentes de IA (D52): seis revisores en paralelo, uno por área del diff, contra las invariantes de AI-01 §4; comentarios en línea y un resumen con conteo `BLOCKER`/`MAJOR`/`MINOR`; el check `claude-review` falla con `BLOCKER` o revisión incompleta y es obligatorio en `main` (D52) |
| `ci-frontend.yml` | PR | pnpm install → typecheck → lint (incluye i18n) → pruebas (Vitest) → build web → axe (WCAG) |
| `ci-mobile.yml` | PR | typecheck/pruebas; con etiqueta `build`: EAS Build `preview`; análisis estático de permisos (PRV-014) y MobSF (SEC-041) |
| `cd-backend.yml` | merge a `main` | `dotnet publish -t:PublishContainer` (imágenes sin Dockerfile) → Trivy → *artifact attestation* → push a ACR → slot `staging` de cada app → **`Jornada.DbMigrator`** (principal `jornada_migrator`) → *smoke tests* → *swap* → repetir en prod con aprobación del entorno |
| `cd-infra.yml` | cambios en `infra/` | what-if → deployment stack por entorno |
| `mobile-release.yml` | tag `mobile-v*` | EAS Build `production` → EAS Submit (*phased release*) / EAS Update por canal con firma de código |
| `license-watch.yml` (BLK-F0-009) | `schedule` semanal (lunes) y `workflow_dispatch` con `dry_run`; en un PR solo corren las pruebas del script | `detect` (`tools/license_watch.py`: dependencias directas contra NuGet y npm; `contents: read`) → `analyze` (solo si hubo hallazgos: agente de IA sin escritura que analiza y propone alternativas; solo `contents: read`, con `github_token: ${{ github.token }}` y sin `id-token: write`, para que no reciba el token de la App de Claude) → `report` (verifica las alternativas contra el registro y crea un *issue* con etiqueta `licencia` por hallazgo nuevo; `contents: read` e `issues: write`, sin modelo); los permisos van por job, nunca al nivel del workflow; detalle en §3.4.1 |

- Autenticación de GitHub a Azure por **OIDC federado** por entorno (sin secretos); *secret scanning* + *push protection*; Dependabot; ramas protegidas con revisión obligatoria; `CODEOWNERS` exige al dueño en `db/security/`, `src/Modules/Integrity/`, `src/Hosts/Jornada.Identity/` e `infra/` (SEC-037, SEC-053).
- **Migraciones (ADR-016): EF Core Migrations** por módulo como fuente de verdad del esquema + **scripts SQL idempotentes** en `db/security/` (predicados y política RLS regenerados por introspección, permisos, triggers append-only, auditoría). `Jornada.DbMigrator` los aplica en orden (módulos en orden de dependencia → seguridad → **verificación de cobertura RLS**, que hace fallar el despliegue si hay huecos). Regla **expand/contract**: cada migración es compatible con el código N-1 (solo aditiva; los borrados van en una versión posterior), porque corre antes del *swap*. Sin *rollback* de esquema: se corrige hacia adelante; PITR como último recurso. Se descartó DbUp como herramienta principal para no mantener el modelo EF y el SQL a mano por separado.

### 18.5 Releases, *feature flags* y configuración

- *Trunk-based*, ramas cortas, versionado semántico del backend y de las apps; notas de versión generadas.
- **Feature flags** en BD (`plat.FeatureFlag` por plan, tenant y anillo) con `Microsoft.FeatureManagement` y un proveedor propio; anillos: 0 (tenant interno), 1 (pilotos), 2 (todos). Mismo mecanismo para el *kill switch* de la app móvil y para funciones de plan (RF-PLT-002).
- **Configuración por tenant** en BD (políticas, reglas de verificación, retención, plantillas) con vigencia y auditoría; configuración de plataforma en *App Settings* con referencias a Key Vault.
- Antes de GA: modelo de amenazas (SEC-001), checklist ASVS 5.0 L2 / MASVS (SEC-042), pentest externo (SEC-051), DAST ZAP nocturno en staging.

---

## 19. Disponibilidad y recuperación (D12)

### 19.1 Inventario de residencia (SEC-059, PRV-030)

Verificado con documentación oficial de Microsoft al 13-nov-2026; **antes de desplegar prod** se adjuntan las salidas de `az` por servicio en `infra/residency/`.

| Servicio | Estado en Mexico Central | Evidencia | Decisión / alternativa |
|---|---|---|---|
| Región | 3 zonas de disponibilidad, **sin región pareada** | *Azure regions list* (actualizada 2026-10-13) | — |
| Azure SQL Database | Disponible (la región aparece en la tabla de *serverless*); redundancia de zona disponible para GP, BC y Hyperscale "en todas las regiones con zonas"; respaldos solo **LRS/ZRS** (geo solo a región pareada) | *Region availability* (2026-10-01); *Reliability in Azure SQL Database* (2026-05-27); *Resource limits vCore single databases* (13-nov-2026: GP Multi-AZ en todos los tamaños, sin read scale-out) | **General Purpose ZR + backups ZRS** (D23, ADR-019). Validar con `az sql db create --edition GeneralPurpose --zone-redundant true --backup-storage-redundancy Zone` en staging; validar Hyperscale ZR antes de una migración |
| App Service | Disponible: Mexico Central aparece en la lista de Premium v4, **sin zonas para Pv4**; Pv2/Pv3 soportan redundancia de zona "en cualquier región con zonas" | *Configure Premium v4* (2026-10-19); *Reliability in App Service* (2026-01-22) | **Premium v3** ZR. Validar `az appservice list-locations --sku P1V3 --linux-workers-enabled`. Si Pv3 ZR no se ofrece: Pv4 sin ZR × 3 instancias (RTO de zona de minutos) |
| Container Apps | **No verificado** con fuente oficial (solo un listado no oficial) | — | No se usa (ADR-009) |
| Application Gateway WAF_v2 | Redundancia de zona "en todas las regiones con zonas" | *Reliability in Application Gateway v2* (2026-01-22) | Se usa; validar SKU en la región |
| Blob Storage + inmutabilidad | Foundational; ZRS en regiones con zonas; la inmutabilidad funciona con toda redundancia; **sin GRS/GZRS** (requieren par) | *Storage redundancy* (2026-08-11); *Immutable storage* (2026-08-25) | ZRS para todo |
| Key Vault | Foundational (08 §4.8) | — | Se usa; validar SKU |
| Log Analytics / App Insights | Log Analytics **disponible con resiliencia de zona** en Mexico Central; App Insights *workspace-based* guarda en el workspace | *Availability zones in Azure Monitor* (2026-04-27) | Workspace en Mexico Central (corrige el "probable" de 08) |
| Service Bus | Foundational; todos los niveles ZR en regiones con zonas; private endpoints solo Premium | *Reliability in Service Bus* (2026-01-27); *Network security* | No en MVP (ADR-011) |
| Container Registry | No verificado | — | Las imágenes no contienen datos personales: si no estuviera en la región, el registro puede estar en otra sin violar D12 |
| Notification Hubs | No verificado en Mexico Central | *Reliability in Notification Hubs* (2026-08-27) no la lista | No se usa; FCM/APNs directos (ADR-013) |
| Communication Services Email | **México no es ubicación de datos** (opciones: EE. UU., Europa, Brasil, Canadá, etc.) | *ACS data residency and privacy* (2026-09-23) | ACS con ubicación **EE. UU.** como **excepción formal D42** (metadatos en reposo: remitente y rebotes duros), contenido minimizado, Microsoft como subencargado en el DPA; registros de entrega en Log Analytics de Mexico Central; sin Event Grid global (ADR-013) |
| SMS a México | ACS requiere *Messaging Connect* (vista previa, socio Infobip) | *Messaging Connect* | Proveedor por definir tras `ISmsSender` (`PREGUNTA ABIERTA`) |
| Azure AI Face | No verificado; se asume no disponible (08) | — | Fase 2, remisión declarada o proveedor alterno (ADR-007) |
| FCM / APNs / Play Integrity | Globales, fuera de México | — | Sin datos personales en payload; el token de Play Integrity solo lleva veredictos y `requestHash` |
| Entra ID | Global | — | Solo identidades del personal de operación (no de trabajadores; D16) |
| GitHub, EAS Build/Update | Fuera de México | — | Código y binarios, sin datos personales |
| Página de estado | Fuera de la región a propósito (debe funcionar si la región cae) | — | Sin datos personales |

### 19.2 RPO y RTO

| Escenario | RPO | RTO | Mecanismo |
|---|---|---|---|
| Falla de instancia | 0 | < 1 min | ≥ 2 instancias por app, *health checks* |
| **Falla de una zona** | **0** | **≤ 5 min** (SQL < 30 s según Microsoft; App Service y Application Gateway siguen en las otras zonas) | SQL General Purpose ZR (réplicas de cómputo y almacenamiento en otras zonas, failover automático), Storage ZRS, App Service ZR, Application Gateway ZR |
| Despliegue defectuoso | 0 | ≤ 15 min | *Swap* inverso de slots; migraciones expand/contract; OTA con *rollback*. Aprobaciones de BLK-F2-004 (resolución del dueño del 23-dic-2026, comentario 7973669882 del PR #497; ADR-018 §4 no cambia): antes de activar la marca del corte `ApprovalsV2CutoverCompletedAtUtc` (06 ENT-ApprovalRoute) se prepara y prueba en staging una versión compatible de respaldo (flujos de varios niveles y `DueAtUtc` nulo en la bandeja, ARCO, lectores y Workers); sin ella no se activa la marca. Después, el *swap* inverso va a esa versión compatible, nunca al binario 19h original, que falla con nulos |
| Error lógico, borrado o corrupción | ≤ 5 min (PITR) | ≤ 4 h | Restauración PITR a una base nueva (en General Purpose el tiempo crece con el tamaño: el simulacro trimestral lo mide y es disparador de migración a Hyperscale si excede 4 h, ADR-019) + conciliación; los dispositivos reenvían lo pendiente (idempotente) |
| Caída **temporal** de toda la región | **0 para los marcajes ya confirmados por el servidor** (persisten en la región, sujeto a su durabilidad). **Capturas pendientes en colas locales: mejor esfuerzo, sin garantía** (auditoría V3-05): se recuperan si el dispositivo y su almacenamiento siguen intactos hasta sincronizar (capacidad de la cola: ≥ 1,000 marcajes o 14 días, RNF-007); se pierden si el teléfono se destruye, se roba, se desinstala la app, se borra o se daña su almacenamiento antes de sincronizar. Lo que se sincronice después de la **ventana offline** (72 h por defecto, máximo 7 días, D25) se acepta, pero en revisión con `OfflineDelayExceeded` | **Sin compromiso**: depende de Microsoft (horas a días). App y kiosco siguen capturando offline; web, reportes y exportaciones no disponibles | D12 acepta RTO alto. Al restablecerse, RH ve por dispositivo la última sincronización y si tenía capturas pendientes (`EmployeeDevice.LastSyncAt`, `PendingQueueCount` reportado); los dispositivos dados de baja o perdidos con pendientes se informan al empleador como **capturas no recuperables** |
| **Pérdida permanente** de la región — **evidencia laboral** (`CustodyEvidenceRecovery`, D48) | **Condicional por tenant:** antigüedad del último envío de custodia **completado** (checksum confirmado por el destino) **y verificado** por el cliente (`jornada-verify`, acuse registrado); sin copia configurada o con renuncia (`Declined`) → **sin RPO** | Lo que tarde el cliente en entregar su copia; la evidencia es legible y verificable con `jornada-verify` sin la plataforma | Copia de custodia del cliente (§19.5, D43, D47) |
| **Pérdida permanente** de la región — **servicio completo** (`OperationalDisasterRecovery`, D48) | **Sin RPO garantizado** | **Sin RTO garantizado** | No hay copia de Azure fuera de la región (D12). La copia de custodia **no** reconstruye el servicio: faltan cuentas y credenciales, roles, dispositivos y llaves, kioscos, integraciones y configuración de notificaciones (§19.5). Reconstruir en otra región exigiría una decisión nueva del dueño sobre residencia; riesgo declarado en el contrato (08 RR-14) |

*Nota histórica — RESUELTO (13-nov-2026):* 02 RNF-003 ya está alineado con D12 y con esta tabla; no requiere cambios.

**Copia de custodia del cliente (D43, antes de GA):** alcance, RPO probatorio, estado por tenant y política de destinos en §19.5 (auditorías A-06, V2-01 y V2-06). Ayuda además al patrón a cumplir su obligación de conservar (art. 804). Descartada por el dueño: copia en otra nube mexicana. Opcional en Fase 2: **testigo público** de la raíz diaria de plataforma (solo hashes) fuera de la región.

### 19.3 Respaldos

- **SQL:** respaldos automáticos (General Purpose, D23) con PITR de **35 días** y redundancia de almacenamiento de respaldo **ZRS** (se fija al crear; se conserva al migrar a Hyperscale). **Sin LTR por defecto** (08: prolonga datos suprimidos). La LTR es por base, no por tenant: un tenant que necesite respaldos largos va a base dedicada (Fase 2) o usa sus exportaciones.
- **Blob:** ZRS + *soft delete* 7 días; anclajes en WORM; exportaciones regenerables desde el ledger.
- **Restauración y supresiones:** un *restore* de SQL (PITR) o de un blob borrado no debe volver a hacer disponibles datos ya suprimidos (p. ej. la CEK sellada de una selfie en un respaldo, 06 §6): antes de habilitar el servicio se reconcilian las supresiones registradas (propuesta del 26-dic-2026 de BLK-F1-023).
- **Key Vault:** *soft delete* 90 días + *purge protection*; respaldo de llaves restaurable solo dentro de la geografía.
- **Simulacro trimestral** de restauración PITR en staging con evidencia (SEC-048) y **simulacro semestral** de falla de zona (reinicio forzado de réplica / failover) documentado (RNF-003 ajustado).

### 19.4 Runbook (alto nivel)

1. **Detección:** alertas de disponibilidad sintética, 5xx, latencia, SQL, anclaje o integridad (§16); Azure Service Health.
2. **Clasificación:** P1 (un tenant no puede marcar en línea, pérdida o alteración de datos, fuga entre tenants), P2, P3 (RNF-030).
3. **Comunicación:** página de estado (fuera de la región), correo al `TenantAdmin` de los tenants afectados, banner in-app al restablecer. Mensaje clave para la operación: "las apps siguen registrando sin conexión; no se pierden marcajes".
4. **Mitigación por escenario:** zona (verificar failover automático, escalar instancias en zonas sanas); región (esperar a Microsoft, no improvisar despliegues fuera de México sin decisión del dueño); error lógico (congelar escrituras del módulo afectado con *feature flag*, PITR a base nueva, conciliar); integridad (aislar, preservar evidencia, comparar con WORM, notificar al responsable ≤ 24 h, PRV-033); seguridad (runbooks de fuga entre tenants, robo de credenciales, kiosco comprometido, filtración de selfies, SEC-052).
5. **Recuperación:** absorber la tormenta de sincronización (escalado programado, prioridades del rate limiter), ejecutar `VerifyIntegrityJob` sobre la ventana, generar anclajes atrasados (el documento registra `generatedAt` tardío), revisar `outbox.lag`.
6. **Postmortem** sin culpables con acciones correctivas (Reg. art. 66 si hubo vulneración).

---

### 19.5 Copia de custodia: alcance, RPO probatorio, estado y destinos (D43, D47, D48)

**Qué recupera y qué no (D48).** La copia sirve para `CustodyEvidenceRecovery`: preservar y **leer** la evidencia laboral sin la plataforma. No sirve para `OperationalDisasterRecovery`.

| Incluye (formato `jornada-ledger/v1` + CSV del paquete REP-028) | No incluye |
|---|---|
| Marcajes con estado, hora y estado de evidencia, valor reclamado y ventana (RN-007); correcciones con la respuesta del trabajador; convenios y su aceptación; resúmenes semanales y objeciones; avisos, permisos, vacaciones, ausencias (sin adjuntos) y horas extra que afectan la jornada; cadena de hashes, raíces Merkle y recibos de anclaje | Cuentas, credenciales y factores de autenticación; roles y permisos; dispositivos, llaves de dispositivo y de tenant; kioscos y sus secretos |
| **Datos maestros para interpretarla:** trabajadores (número, nombre, CURP o identificador laboral, razón social, centro, fechas de relación), razones sociales, centros y geocercas vigentes, horarios y turnos, políticas y parámetros legales **en las versiones aplicadas** | Fotos de evidencia y coordenadas (minimización, D27/D34); adjuntos de ausencias (salud); configuración de notificaciones, integraciones y sus secretos; jobs; datos de facturación del servicio |

**Dos contratos (D51, auditoría V3-06).** `PushToCustomerStorage`: Jornada escribe en el almacenamiento del cliente (Blob o S3 compatible) y el destino confirma el checksum (`Completed`). `CustomerPull` (para empresas sin nube): el paquete queda listo en Blob de Jornada en Mexico Central (`Ready`); un `TenantAdmin` con MFA lo descarga (`Downloaded`), confirma en la app que lo conservó con el SHA-256 del archivo (`CustomerAcknowledged`) y, al verificarlo con `jornada-verify`, registra el acuse (`Verified`); si no se descarga en `PullRetentionDays` (14 por defecto), pasa a `Expired`, se borra y se alerta. Una copia `Ready` o `Downloaded` **no** cuenta como custodia.

**RPO probatorio (condicional).** Para cada tenant: *push*, antigüedad del último `CustodyExportRun` **completado** (checksum confirmado) con un acuse de verificación vigente (`CustodyVerificationReceipt`, al menos **trimestral**); *pull*, antigüedad de la última copia en **`CustomerAcknowledged`** con un acuse de verificación vigente. **Sin descarga y acuse (pull) o sin acuse vigente (push), el RPO probatorio se reporta como "no disponible"**, nunca como cero. Máximo objetivo: frecuencia + 3 días si el cliente atiende las alertas.

**Estado de custodia por tenant:** `NotConfigured` → `Configured` (destino probado o *pull* configurado) → `Verified` (acuse vigente) · `Failing` (*push*: ≥ 3 días sin envío completado; *pull*: una copia `Ready` sin descargar 7 días o una `Expired`) · `Declined` (renuncia por escrito con acuse en la app, `CustodyWaiver`). Para pasar a productivo, el tenant debe estar en `Configured`, `Verified` o `Declined`; el tablero de RH y de plataforma muestra el estado y su RPO.

**Destinos (D47):** cualquier región por instrucción verificable del responsable, con los controles de 08 §4.11 (SEC-060): solo HTTPS, credenciales de solo escritura, anti-SSRF y anti-DNS rebinding, cifrado con la llave del cliente antes del envío, secretos en Key Vault, cambio de destino con reautenticación, aviso a todos los admins y 24 h de enfriamiento. `CustodyExportJob` corre en el Worker con identidad sin acceso a otros tenants (RLS) y egress solo por un proxy de salida que aplica la validación de destino.

## 20. Capacidad y rendimiento

**Supuestos** (02 §9): año 1 = 200 tenants, 40,000 trabajadores, ~140,000 marcajes/día; año 3 = 1,500 tenants, 300,000 trabajadores, ~1.05 M marcajes/día; retención para ~2,000 M marcajes; ~30 % de los activos del día marca en una ventana de 15 min.

| Magnitud (año 3) | Cálculo | Resultado | Implicación |
|---|---|---|---|
| Pico de entrada promedio | 300,000 × 0.9 activos × 0.30 / 900 s | ~90 marcajes/s | Minutos pico ~3× → ~270/s ≈ RNF-005 (250/s sostenidos) |
| Ráfaga (tormenta de sincronización) | RNF-005 | 1,000 marcajes/s × 60 s | Lotes de 50, prioridad del rate limiter, contrapresión `429` solo a sync |
| Escrituras SQL por marcaje | `Punch`, `PunchView`, `EmployeePunchState`, `PunchLocation`, `LedgerEntry`, `ChainHead`, `Outbox` (+ 0–2 `RiskSignal`) | ~8 filas, ~8–10 KB de log | 1,000/s ≈ 10 MB/s de log. Límite de log de General Purpose: 9 MiB/s (2 vCores), 18 (4), 36 (8), 50 (≥ 12) → el piloto con 2 vCores aguanta su escala (≤ 5,000 trab.), el año 1 requiere 4–8 vCores; medir en `perf` (disparador de ADR-019) |
| Almacenamiento SQL | ~2 KB por marcaje (fila + ledger canónico + índices) × 600 M | ~0.25 TB (año 1); ~1.2–1.5 TB (año 3); ~4 TB con retención completa | GP admite 1 TB (2–4 vCores) a 4 TB (≥ 24 vCores): el año 1 cabe; el año 3 o el archivado definen la **migración a Hyperscale** (128 TB) según ADR-019 §5; archivado frío (RNF-031) la retrasa |
| Hechos diarios | 300,000 × 365 | ~110 M filas/año | Columnstore |
| Selfies (si 20 % de marcajes las usan, como 06 §7.1) | 1.05 M × 0.2 × ~120 KB × 90 días (D27) | ~2.3 TB en Blob | Costo bajo (Hot ZRS); borrado por `RetentionJob`, con la etiqueta `retainUntil` como índice y sin lifecycle (§7.5) |
| Outbox | 1–2 mensajes por marcaje | ≤ 2,000 msg/s en pico | Despachador ≥ 2,000 msg/s con 2–3 instancias; disparador de Service Bus (§9.1) |
| Recálculos de jornada | ~1 por trabajador-día + correcciones | ~300,000/día, coalescidos | Cola `recalc` fuera del camino crítico |

**Dimensionamiento inicial:** piloto → SQL General Purpose ZR 2 vCores (4 si `sync-storm` supera el 70 % de log); año 1 → General Purpose ZR 4–8 vCores (sin réplica, D23); App Service 3 × P2v3 (web) + 2 × P1v3 (worker). Año 3 → previsiblemente **Hyperscale** 12–16 vCores tras migración (+ réplica con nombre para reportes); 4–6 × P2v3 con autoescalado por CPU y cola de solicitudes + **perfiles programados** de escalado antes de los picos predecibles (06:30–09:30 y 21:30–22:30, hora del Centro). No escalar la BD durante el pico (el cambio de cómputo provoca desconexiones breves): se dimensiona para el pico.

**Pruebas de carga** (k6, desde una VM en Mexico Central, solo datos sintéticos; antes de GA, antes de cada versión mayor y mensual reducida en staging):
1. `peak-morning`: 250 marcajes/s × 20 min (55 % app GPS, 20 % app QR, 10 % kiosco, 10 % web IP, 5 % con selfie) → p95 servidor ≤ 500 ms, errores < 0.1 % (RNF-004/005).
2. `sync-storm`: 1,000 marcajes/s × 60 s en lotes de 50 con 10 % de duplicados → cero pérdidas, cero duplicados, p95 ≤ 2× (RNF-005, RNF-008).
3. `dashboards`: 500 jefes consultando cada 30 s + 50 usuarios de RH con reportes mensuales → RNF-011.
4. `exports`: autoridad 5,000 × 1 mes ≤ 15 min; nómina 5,000 × quincena ≤ 2 min (RNF-012).
5. `soak`: 8 h a 50 marcajes/s (fugas de memoria y de conexiones).
6. `volume`: base sintética de 600 M marcajes en `perf` → consulta trabajador-año ≤ 1 s (RNF-006).

---

## 21. Costos estimados de Azure (orden de magnitud)

`SUPUESTOS:` precios de lista de pago por uso en USD por mes, sin IVA ni descuentos, tomados como referencia de regiones de EE. UU.; **Mexico Central suele ser más cara**: validar con la *Azure Pricing Calculator* antes de presupuestar. Tipo de cambio supuesto: 19 MXN/USD. Con reservas o *savings plan* de 1–3 años, SQL y App Service bajan 25–40 %.

| Recurso | Piloto / MVP núcleo (≤ 10 tenants, ≤ 5,000 trab.) | Año 1 (200 tenants, 40,000 trab.) | Año 3 (1,500 tenants, 300,000 trab.) |
|---|---|---|---|
| App Service Premium v3 (ZR) | 2 × P1v3: 250–300 | 3 × P2v3 + 2 × P1v3: 900–1,100 | 6 × P2v3 + 3 × P1v3: 2,200–2,800 |
| Azure SQL (D23: General Purpose ZR + backups ZRS en piloto y año 1; Hyperscale ZR tras migración) | GP 2 vCore: 450–650 | GP 6–8 vCore: 1,300–2,000 | Hyperscale 16 vCore + réplica con nombre 8 vCore: 7,000–10,000 |
| Application Gateway WAF_v2 | 350–450 | 450–600 | 700–1,000 |
| Storage (Blob ZRS + WORM) | 20–40 | 80–150 | 400–700 |
| Log Analytics + App Insights | ~2 GB/día: 150–250 | ~10 GB/día: 600–900 | 40–60 GB/día (*commitment tier*): 2,500–3,500 |
| Key Vault, ACR, DNS | 30–50 | 50–80 | 100–150 |
| Defender for Cloud | 100–150 | 200–300 | 500–800 |
| ACS Email | < 10 | 20–40 | 100–200 |
| SMS OTP (activación y cambio de dispositivo) | ~250 único | 200–400 | 800–1,500 |
| Service Bus Premium (si se activa el disparador) | — | — | ~700 |
| No productivos (dev, staging, perf) | 600–900 | 900–1,200 | 1,500–2,000 |
| **Total mensual aproximado** (sin el SMS único) | **~1,950–2,800 USD (≈ MXN 37–53 mil)** | **~4,700–6,800 USD (≈ MXN 89–129 mil)** | **~16,500–23,500 USD (≈ MXN 0.31–0.45 M)** |

Referencia: con la hipótesis de precio de 02 (S-01: MXN 39–69 por trabajador), el año 1 factura ~MXN 1.6–2.8 M/mes, así que la infraestructura sería ~3–8 % del ingreso. La partida que más crece es SQL; la palanca principal es reservar cómputo y mantener el registro caliente acotado con archivado (RNF-031).

---

## 22. Riesgos técnicos y mitigaciones

| # | Riesgo | P / I | Mitigación |
|---|---|---|---|
| RT-01 | Un servicio o SKU elegido no está disponible o no es zone-redundant en Mexico Central (SQL General Purpose ZR y, al migrar, Hyperscale ZR; App Service Pv3 ZR, WAF_v2, ACR) | Media / Alta | Validación con `az` en staging antes de prod (SEC-059); alternativas definidas en §19.1 |
| RT-02 | Pérdida permanente de la región sin copia fuera de ella (D12) | Muy baja / Muy alta | Decisión del dueño sobre copia en México fuera de Azure, respaldo al cliente y testigo público de anclajes (§19.2) |
| RT-03 | La BD es cuello de botella en el pico (marcajes + outbox + Hangfire) | Media / Alta | Pruebas de carga tempranas, índices mínimos en la ruta caliente, lotes, escalado vertical de General Purpose y migración a Hyperscale por disparadores (ADR-019), disparador hacia Service Bus, Hangfire fuera del camino crítico |
| RT-04 | Error de canonicalización o cambio de serialización que rompa cadenas | Baja / Muy alta | Especificación `v1` congelada, vectores dorados, verificador Python independiente en CI, `CODEOWNERS` en `Integrity` |
| RT-05 | Módulo nativo `@jornada/device-keys` (Kotlin/Swift) difícil para un equipo centrado en backend | Media / Alta | Spike en el primer bloque; módulo pequeño (~500 líneas) con pruebas en dispositivos reales; documentación de cada API nativa usada |
| RT-06 | Reloj monotónico mal elegido o reinicios frecuentes (gama baja) | Media / Media | `CLOCK_MONOTONIC_RAW`/`elapsedRealtime`, señales `TimeUnverifiable`, pruebas de manipulación de hora (SEC-014) |
| RT-07 | GPS falso indetectable en iOS | Alta / Media | Métodos combinados por riesgo del puesto, heurísticas en servidor, revisión humana (08 RR-02) |
| RT-08 | Una actualización OTA defectuosa rompe el marcaje masivamente | Baja / Muy alta | Firma de actualizaciones, *fingerprint*, despliegue escalonado, *kill switch*, E2E en granja, cola offline |
| RT-09 | Seguridad del IdP propio (OpenIddict) | Media / Alta | Flujos mínimos y estándar, defaults de la librería, ASVS L2, pentest, actualizaciones al día |
| RT-10 | Fuga entre tenants por error de código | Baja / Muy alta | RLS que falla cerrado, filtros EF, suite de aislamiento generada, alertas |
| RT-11 | Costo de Log Analytics desbordado | Media / Media | Muestreo, tablas Basic, límite diario, *commitment tier* |
| RT-12 | Cambios de licencia de dependencias OSS | Media / Media | Lista de prohibidas, revisión de licencias al agregar una dependencia (D52) y revisión semanal por IA de cambios de licencia que busca alternativas (`license-watch.yml`, §3.4.1; en `main` y ejercitado en GitHub desde el 19-nov-2026), preferir BCL/Microsoft |
| RT-13 | Las disposiciones de la STPS exigen formato o campos nuevos | Media / Alta | Plantillas de exportación en el catálogo normativo; el ledger guarda más de lo mínimo |
| RT-14 | Contención por trabajador cuando dos dispositivos marcan a la vez | Baja / Baja | Bloqueo por fila en `ChainHead` (milisegundos); reintento automático ante *deadlock* |
| RT-15 | Hangfire con almacenamiento SQL agrega carga de sondeo | Baja / Media | Esquema propio, intervalos ajustados, colas separadas; Redis como almacenamiento alterno si se mide problema |

---

## 23. Supuestos y preguntas abiertas

**Supuestos**
- `SUPUESTO A-01:` dominio `jornada.mx` y subdominios `app.`, `id.`, `verify.` (placeholder).
- `SUPUESTO A-02:` SQL General Purpose ZR con respaldos ZRS (D23) y App Service Premium v3 ZR se pueden aprovisionar en Mexico Central (documentación general de Microsoft; se valida con `az`).
- `SUPUESTO A-03:` lote de anclaje = día UTC (técnico); los reportes usan la fecha de jornada local.
- `SUPUESTO A-04:` el cifrado de sobre de la aplicación sustituye a Always Encrypted para las columnas de SEC-034 (cumple el criterio de 08: "un DBA no ve texto claro").
- `SUPUESTO A-05:` la web no funciona offline (02 S-09); el portal del trabajador web y el panel comparten la SPA.
- `SUPUESTO A-06:` App kiosco separada de la app del trabajador (dos binarios, código compartido en `packages/`).
- `SUPUESTO A-07:` licencia Community de QuestPDF aplica mientras los ingresos anuales sean < US$ 1 M (se contrasta con los ingresos previstos en los criterios de salida del piloto, 10 §2.5).
- ~~`SUPUESTO A-08:` textos de push genéricos~~ **Resuelto por D26:** push y correo genéricos, sin nombres (§10.1).

**Inconsistencias detectadas en otros documentos** — *historial; todas resueltas al 13-nov-2026 (registro global en README §5)*
1. ~~02 RF-VER-006/007 marcan la verificación facial como MVP~~ **RESUELTO (13-nov-2026):** 02 ya los tiene en Fase 2 (D11).
2. ~~02 RNF-003 contradice D12~~ **RESUELTO (13-nov-2026):** 02 RNF-003 alineado con §19.2.
3. ~~Ventana offline por defecto~~ **Resuelta por D25:** 72 h configurable hasta 7 días (§6.6).
4. ~~Nombres de señales~~ **Resuelta por D35:** el catálogo canónico de `RiskSignal` está en 06 §3.6.1; 02, 03, 08 y este documento usan esos nombres (los de 02 quedan como alias).
5. ~~08 §4.6 propone `systemUptime` en iOS~~ **RESUELTO (13-nov-2026):** 08 §4.6 usa un reloj que incluye el reposo y `timeToken`.
6. ~~08 SEC-035 pide SAS ≤ 5 min para selfies~~ **Resuelta por D33:** la selfie se sube y se sirve por la API (§7.5).
7. Revisión técnica ola 3: la bandeja unificada exigía dependencias no permitidas en §3.4; **resuelto por ADR-020** (puerto de aprobaciones de `Requests`).

**Preguntas abiertas para el dueño del producto**
- ~~`PREGUNTA ABIERTA Q-01:` Recuperación ante pérdida permanente de la región~~ **RESUELTO (13-nov-2026, D43):** copia de custodia en el almacenamiento de cada cliente antes de GA + riesgo residual en contrato (§19.2).
- `PREGUNTA ABIERTA Q-02:` Proveedor de **SMS para OTP/activación** (datos fuera de México): ¿cuál, o se prefiere activar solo con código impreso/QR y correo para reducir SMS?
- ~~`PREGUNTA ABIERTA Q-03:` ¿Se acepta **ACS Email con ubicación de datos en EE. UU.** con contenido minimizado?~~ **RESUELTO (13-nov-2026, D42):** se acepta como excepción formal y documentada a D12/D22.
- ~~`PREGUNTA ABIERTA Q-04:` Ventana offline por defecto~~ **Resuelta por D25** (72 h, configurable hasta 7 días).
- `PREGUNTA ABIERTA Q-05:` ¿Se adelanta al MVP el **sello RFC 3161 diario de la raíz de plataforma** (una solicitud al día, solo hash) como refuerzo de fecha cierta antes de la NOM-151 premium?
- ~~`PREGUNTA ABIERTA Q-06:` Presupuesto: ¿se aprueba Hyperscale desde el inicio?~~ **Resuelta por D23:** General Purpose ZR en el piloto, Hyperscale al cruzar disparadores (ADR-019).

---

## 24. Índice de ADRs

| ADR | Título | Estado | Secciones |
|---|---|---|---|
| [ADR-001](../docs/adr/ADR-001-monolito-modular-dotnet.md) | Monolito modular en .NET 10 | Propuesto | 3 |
| [ADR-002](../docs/adr/ADR-002-multi-tenancy-rls-session-context.md) | Multi-tenancy con BD compartida, `TenantId`, RLS y filtros EF Core | Propuesto | 4 |
| [ADR-003](../docs/adr/ADR-003-cadena-hashes-anclaje-worm.md) | Cadena de hashes por trabajador + raíz Merkle diaria + anclaje WORM; sin Ledger tables en MVP | **Aceptado** (D13) | 5 |
| [ADR-004](../docs/adr/ADR-004-separacion-datos-suprimibles-cifrado-sobre.md) | Registro probatorio seudónimo, compromisos con sal y cifrado de sobre con crypto-shredding por tenant | Propuesto | 5.8, 13 |
| [ADR-005](../docs/adr/ADR-005-offline-first-marcajes-firmados.md) | Offline-first con marcajes firmados por dispositivo y hora confiable monotónica | Propuesto | 6 |
| [ADR-006](../docs/adr/ADR-006-qr-rotativo-hmac-identidad-kiosco.md) | QR rotativo HMAC estilo TOTP e identidad de kiosco con `private_key_jwt` | Propuesto | 7.3–7.4 |
| [ADR-007](../docs/adr/ADR-007-selfie-evidencia-ruta-face.md) | Selfie como evidencia en MVP y puerto para verificación facial 1:1 en Fase 2 | **Aceptado** (D11) | 7.5 |
| [ADR-008](../docs/adr/ADR-008-identidad-openiddict-bff.md) | Identidad propia con ASP.NET Core Identity + OpenIddict; BFF web; refresh ligado a dispositivo | Propuesto | 8 |
| [ADR-009](../docs/adr/ADR-009-hosting-app-service-waf.md) | Hosting en App Service Premium v3 zone-redundant con Application Gateway WAF_v2 | Propuesto | 2, 18.3 |
| [ADR-010](../docs/adr/ADR-010-azure-sql-hyperscale.md) | Azure SQL Database Hyperscale zone-redundant | **Reemplazado por ADR-019** (D23) | — |
| [ADR-011](../docs/adr/ADR-011-outbox-sql-sin-broker.md) | Outbox transaccional en SQL con despachador propio; Service Bus diferido | Propuesto | 9.1 |
| [ADR-012](../docs/adr/ADR-012-jobs-hangfire.md) | Procesos en segundo plano con Hangfire en `Jornada.Worker` | Propuesto | 9.2 |
| [ADR-013](../docs/adr/ADR-013-notificaciones-sin-datos-personales.md) | Push directo FCM/APNs sin datos personales, correo ACS minimizado (excepción D42), SMS solo OTP | **Aceptado** (D22, D42) | 10 |
| [ADR-014](../docs/adr/ADR-014-reportes-hechos-diarios.md) | Reportes sobre hechos diarios precalculados con recálculo incremental y exportaciones asíncronas firmadas | Propuesto | 11 |
| [ADR-015](../docs/adr/ADR-015-tiempo-utc-nodatime.md) | Tiempo: UTC, NodaTime, IANA tzdb actualizable y `DateTimeOffset` en la API | Propuesto | 12 |
| [ADR-016](../docs/adr/ADR-016-iac-bicep-cicd-migraciones.md) | IaC con Bicep, CI/CD en GitHub Actions y migraciones EF Core con DbMigrator | Propuesto | 18 |
| [ADR-017](../docs/adr/ADR-017-monorepo-cliente-openapi.md) | Monorepo pnpm y cliente TypeScript generado con Orval | Propuesto | 14, 15 |
| [ADR-018](../docs/adr/ADR-018-residencia-mexico-dr.md) | Residencia solo México, inventario de servicios y estrategia de recuperación | **Aceptado** (D12, D42, D43) | 19 |
| [ADR-019](../docs/adr/ADR-019-azure-sql-general-purpose.md) | Azure SQL Database General Purpose (vCore) zone-redundant con ruta de migración a Hyperscale | **Aceptado** (D23) | 11.3, 13.4, 19, 20, 21 |
| [ADR-020](../docs/adr/ADR-020-bandeja-aprobaciones-contrato-requests.md) | Bandeja unificada de aprobaciones como puerto de `Requests` y grafo de dependencias entre módulos | Propuesto (adoptado en revisión técnica; D46) | 3.2, 3.4 |
| ADR-021 *(reservado)* | Resultado del spike de llaves de dispositivo (lo escribe BLK-F0-002, 10) | Por escribir | 6.1 |
| [ADR-022](../docs/adr/ADR-022-mapas-maplibre-pmtiles.md) | Mapas con MapLibre GL JS y teselas PMTiles autohospedadas en Mexico Central | Propuesto (D45) | 7.2, 15 |

> **Estados (D46):** *Aceptado* = implementa una decisión confirmada por el dueño del producto; *Propuesto* = mejor propuesta vigente, se sigue en la implementación pero puede reabrirse sin ADR nuevo.

---

## Fuentes verificadas (13-nov-2026)

- Azure regions list (Mexico Central: 3 zonas, sin par; act. 2026-10-13): https://learn.microsoft.com/azure/reliability/regions-list
- Azure SQL Database region availability (act. 2026-10-01): https://learn.microsoft.com/en-us/azure/azure-sql/database/region-availability
- Reliability in Azure SQL Database (redundancia de zona, respaldos LRS/ZRS; act. 2026-05-27): https://learn.microsoft.com/en-us/azure/reliability/reliability-sql-database
- Resource limits for single databases, vCore (GP: máx. datos y tasa de log por vCore, Multi-AZ, sin read scale-out; consultado 13-nov-2026, D23): https://learn.microsoft.com/en-us/azure/azure-sql/database/resource-limits-vcore-single-databases
- Convert an existing database to Hyperscale (conversión en línea, *cutover* manual, corte típico < 1 min): https://learn.microsoft.com/azure/azure-sql/database/convert-to-hyperscale
- Configure Premium v4 tier for App Service (lista de regiones; act. 2026-10-19): https://learn.microsoft.com/en-us/azure/app-service/app-service-configure-premium-v4-tier
- Reliability in Azure App Service (act. 2026-01-22): https://learn.microsoft.com/en-us/azure/reliability/reliability-app-service
- Reliability in Application Gateway v2 (act. 2026-01-22): https://learn.microsoft.com/th-th/Azure/reliability/reliability-application-gateway-v2
- Reliability in Azure Service Bus (act. 2026-01-27): https://learn.microsoft.com/en-us/azure/reliability/reliability-service-bus
- Network security for Azure Service Bus (private endpoints solo Premium): https://learn.microsoft.com/azure/service-bus-messaging/network-security
- Storage redundancy (act. 2026-08-11): https://learn.microsoft.com/en-us/azure/storage/common/storage-redundancy
- Immutable storage for blob data (act. 2026-08-25): https://learn.microsoft.com/en-us/azure/storage/blobs/immutable-storage-overview
- Availability zones in Azure Monitor (Mexico Central con resiliencia; act. 2026-04-27): https://learn.microsoft.com/en-us/azure/azure-monitor/logs/availability-zones
- Reliability in Notification Hubs (act. 2026-08-27): https://learn.microsoft.com/en-gb/azure/reliability/reliability-notification-hubs
- ACS data residency and privacy (ubicaciones de datos; act. 2026-09-23): https://learn.microsoft.com/en-us/azure/communication-services/concepts/privacy
- ACS Messaging Connect (vista previa): https://learn.microsoft.com/en-my/azUre/communication-services/concepts/sms/messaging-connect
- Microsoft Q&A, productos en Mexico Central (ago-2024): https://learn.microsoft.com/en-us/answers/questions/1856291/products-available-on-mexico-central-region
- OpenIddict, assertion-based client authentication: https://documentation.openiddict.com/configuration/assertion-based-client-authentication
- Passkeys en ASP.NET Core Identity (.NET 10): https://learn.microsoft.com/en-us/aspnet/core/security/authentication/passkeys
- Expo SDK 58 (15-oct-2026, React Native 0.88): https://expo.dev/changelog/sdk-58 · changelog: https://expo.dev/changelog
- Expo, envío directo por FCM/APNs: https://docs.expo.dev/push-notifications/sending-notifications-custom/
- Expo SQLite (SQLCipher): https://docs.expo.dev/versions/latest/sdk/sqlite/
- `systemUptime` y tiempo en reposo (Swift Forums): https://forums.swift.org/t/systemuptime-not-adequate-to-get-the-elapsed-realtime-since-boot/74350
- Polly y la cuota de mantenimiento (nov-2026): https://codewithmukesh.com/blog/http-resilience-without-polly-dotnet
- MediatR/AutoMapper comerciales: https://www.jimmybogard.com/automapper-and-mediatr-commercial-editions-launch-today/
- Precios de referencia Azure SQL (no oficial, 2025): https://www.cloudbolt.io/azure-costs/azure-sql-pricing/
- **No verificado:** Container Apps, Container Registry, Key Vault Premium y Azure AI Face en Mexico Central (tabla dinámica de productos por región no legible); precios específicos de Mexico Central.


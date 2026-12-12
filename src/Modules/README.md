# Módulos del monolito (`src/Modules/`)

Los diez módulos de negocio del monolito modular (ADR-001, `05-arquitectura.md` §3.2 y §3.3). Cada módulo son **dos proyectos**:

- `Jornada.Modules.<X>`: la implementación. Tipos `internal`; lo único público es la clase estática `<X>Module` con `Add<X>Module(IServiceCollection)` y `Map<X>Endpoints(IEndpointRouteBuilder)`.
- `Jornada.Modules.<X>.Contracts`: lo único que los demás módulos pueden referenciar de `<X>` (consultas síncronas, comandos publicados y eventos de integración versionados; solo IDs y enumeraciones, nunca datos personales). Tiene un tipo marcador público `<X>Contracts` para poder localizar el ensamblado con `typeof(<X>Contracts).Assembly`.

**Endpoints de un módulo (BLK-F0-012).** `Map<X>Endpoints` mapea los endpoints del módulo sobre el grupo que le pasa el host, que ya exige los permisos declarados. Cada endpoint:
- declara su permiso con `RequiredPermissionMetadata` (SharedKernel) y su contrato con `ContractExtensions` (`x-rf` y `x-sec`, `Jornada.Infrastructure.Http`);
- devuelve el `Result` del dispatcher con `ToHttpResult` o un error con `ToProblem` (`Jornada.Infrastructure.Http`). El Problem Details lo escribe el host (`IErrorResponseWriter`): un módulo nunca arma respuestas de error a mano ni depende de `Jornada.Api`.

Estado hoy: Platform tiene el catálogo normativo (BLK-F1-001); Organization la estructura, los trabajadores y los roles con alcance (BLK-F0-007, BLK-F1-002); Integrity y Compliance la cadena de hashes y la bitácora (BLK-F1-003); Scheduling el núcleo de horarios, las plantillas con versiones, los festivos, las asignaciones, el horario efectivo, la modalidad base, los patrones híbridos, la modalidad efectiva y el contexto del día para otros módulos (`ISchedulingQueries`) (BLK-F1-004, partes 4a a 4f-1); y TimeTracking el marcaje provisional del esqueleto caminante (`time.Punch`, `POST /api/v1/punches` y `GET /api/v1/me/punches`, BLK-F0-012), que BLK-F1-006 reemplaza. Las referencias entre módulos son solo a contratos y siguen el grafo de abajo: Compliance → `Integrity.Contracts`, Scheduling → `Platform.Contracts` y `Organization.Contracts`, y TimeTracking → `Organization.Contracts`. Cada bloque funcional agrega lo suyo. El `DbContext` de un módulo deriva de `TenantDbContext` (`Jornada.Infrastructure`), configura su modelo en `ConfigureModel`, se registra con `AddTenantDbContext<T>(schema)` y sus migraciones se aplican desde `Jornada.DbMigrator` (`ISchemaMigration`, orden de 06 §9.1); la regla 3 de las pruebas de arquitectura compara su esquema con la constante `<X>Module.Schema` (interna).

## Módulos, esquemas y responsabilidades

Fuente: `05-arquitectura.md` §3.2 (ahí están también los RF que cubre cada módulo y sus agregados).

| Módulo (`Jornada.Modules.*`) | Esquema SQL (`<X>Module.Schema`) | Responsabilidad |
|---|---|---|
| `Platform` | `plat` | Tenants, planes, funciones, medición, catálogo normativo versionado (`RegulatoryParameterSet`), acceso asistido de soporte |
| `Organization` | `org` | Razones sociales, centros, geocercas, áreas, equipos (membresía múltiple con vigencia, D38), trabajadores, relaciones laborales, jefe directo (uno vigente, con historial, D38), roles con alcance (incluido `ExecutiveViewer`, D40), grupos de políticas, kioscos |
| `Compliance` | `compl` | Convenio, aviso de privacidad, consentimientos, DPA, ARCO, retención, bloqueo, legal hold, bitácora de auditoría |
| `Scheduling` | `sched` | Horarios, turnos, rotaciones, festivos, modalidad efectiva del día, viajes, domicilio de teletrabajo |
| `TimeTracking` | `time` | Marcajes, verificación, señales de riesgo, revisión, dispositivos, correcciones y su aceptación |
| `Attendance` | `att` | `WorkdayRecord` derivado, faltantes, retardos y faltas, avisos de retardo, salida anticipada e inasistencia (ADR-020), justificaciones, horas extra detectadas, resumen semanal y caso de objeción (D29, D37), cierre de periodo |
| `Requests` | `req` | Solicitudes con rutas de aprobación, delegaciones, saldos de vacaciones; motor de aprobaciones de todos los módulos, publicado como puerto `Requests.Contracts.Approvals` (ADR-020) |
| `Reporting` | `rep` | Hechos diario y semanal, hechos de casos, agregados por unidad y periodo, snapshots de cierre, tableros, exportaciones asíncronas, exportación para autoridad, layouts de nómina |
| `Notifications` | `notif` | Notificaciones in-app, push, correo, preferencias, desconexión, escalamientos |
| `Integrity` | `integ` | Cadena de hashes, anclaje diario WORM, verificación, firma de manifiestos |

`Jornada.Identity` (esquema `identity`) no es un módulo: es un host aparte (`src/Hosts/`).

## Dependencias permitidas

Copia fiel de `05-arquitectura.md` §3.4. Si este archivo difiere de la fuente, prevalece `05-arquitectura.md` (y se corrige este archivo).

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

La flecha continua `A → B` significa "B puede consumir el **contrato** de A" (consultas síncronas de `A.Contracts`, comandos publicados por A o eventos de integración de A); ese grafo es **acíclico**. `Platform.Contracts` (parámetros normativos, *feature flags*, registro de verificación pública) y la parte de retención de `Compliance.Contracts` (`ILegalHoldQueries`, `IRetentionPolicyQueries`, eventos `LegalHoldPlacedV1`/`LegalHoldReleasedV1`, que usan los `IRetentionHandler` de cada módulo) son consumibles por todos (se omiten esas flechas); `Platform` y `Compliance` no consumen a los módulos de negocio. Las flechas punteadas hacia el **puerto de aprobaciones** (ADR-020) significan "usa el puerto": `TimeTracking`, `Attendance` y `Scheduling` envían `OpenApprovalV1`/`CancelApprovalV1` y consumen `ApprovalDecidedV1`, e implementan `IApprovalSubjectProvider`; es la **única** parte de `Requests.Contracts` que pueden referenciar, y `Requests` nunca referencia sus contratos. Por eso los avisos de retardo, salida anticipada e inasistencia viven en `Attendance` (06 §3.7). `Notifications` consume eventos de todos y nadie depende de él salvo por `INotificationRequests` (contrato). `Integrity` no depende de ningún módulo de negocio. Con la misma lógica de puerto, `Reporting.Contracts.Exports` (`RequestExportV1`) lo usan `Compliance` (acceso ARCO) y `TimeTracking` (constancia del trabajador) sin depender del resto de `Reporting`.

| Módulo | Puede consumir contratos de | Puerto de aprobaciones | Transversales |
|---|---|---|---|
| `Platform` | — | — | — |
| `Organization` | Platform | — | Integrity (bitácora), Notifications |
| `Compliance` | Platform, Organization | — | Integrity, Notifications |
| `Scheduling` | Platform, Organization | Usa (`WorkModeException`, `BusinessTrip`) | Notifications |
| `TimeTracking` | Platform, Organization, Scheduling | Usa (`PunchCorrection` pedida por el trabajador) | Integrity, Notifications |
| `Requests` | Platform, Organization, Scheduling | **Implementa** | Notifications |
| `Attendance` | Platform, Organization, Scheduling, TimeTracking, Requests, Compliance | Usa (`OvertimeRecord`, `Justification`) | Integrity, Notifications |
| `Reporting` | Platform, Organization, TimeTracking, Requests, Attendance | — | Integrity (manifiestos), Notifications |
| `Integrity` | — (solo `SharedKernel`) | — | — |
| `Notifications` | Eventos de todos; consultas de destinatarios a Organization | — | — |

Reglas verificadas en CI por `Jornada.ArchitectureTests` que tocan a estos proyectos (texto completo en `05-arquitectura.md` §3.4):

- Regla 1: un módulo solo referencia `SharedKernel`, `Application`, `Infrastructure` y proyectos `*.Contracts` de otros módulos. **Nunca** el proyecto interno de otro módulo.
- Regla 2: `Domain/` no referencia EF Core, ASP.NET Core ni Azure SDK.
- Regla 3: ninguna clase de un módulo accede a tablas de otro esquema.
- Regla 6: el grafo de referencias a `*.Contracts` coincide con la tabla anterior y no tiene ciclos.

Hoy cada `.csproj` de módulo referencia los bloques de construcción que usa (`Jornada.SharedKernel`, `Jornada.Application` y, los que persisten, `Jornada.Infrastructure`) y su propio `.Contracts`. Filas de la tabla materializadas: `TimeTracking → Organization.Contracts` (contexto de marcaje). La referencia a un `.Contracts` ajeno se agrega en el bloque que la necesita, y solo si la tabla la permite.

SUPUESTO ([ADR-IMP-002](../../docs/adr/ADR-IMP-002-referencias-del-modulo-integrity.md), propuesto; BLK-F1-003 parte 3b-1): `Integrity` referencia `Jornada.SharedKernel`, `Jornada.Application`, `Jornada.Infrastructure`, su `.Contracts` y la librería `src/Tools/Jornada.Verifier`. La fila de la tabla ("— (solo `SharedKernel`)") se lee como "no consume contratos de ningún módulo", que es lo que dice su columna: `IIntegrityLedger` se enlista en la transacción del comando (05 §3.5), y eso exige `IUnitOfWork` y `TenantDbContext`. `Jornada.Verifier` es la única excepción a la regla 1 (`ArchitectureRules.ModuleLibraries`) y vale solo para el proyecto interno de `Integrity`: así el escritor de la cadena es la misma librería que la verifica (10 BLK-F1-003). `TimeTracking`, `Compliance` y `Attendance` llegan a `Integrity` solo por `Integrity.Contracts.Ledger`; `Organization` y `Reporting` siguen transversales hasta que existan la bitácora (3c) y los manifiestos. El cambio a la fila y a la regla 1 de 05 §3.4 se propone en la nota del bloque.

## Cómo agregar un módulo

Un módulo nuevo es un cambio de arquitectura: primero se aprueba (ADR o `D##`) y se refleja en `05-arquitectura.md` §3.2 y §3.4 con un PR de documentación (nunca dentro de un PR de código). Después, en el PR del bloque:

1. Crear `src/Modules/<X>/Jornada.Modules.<X>/` y `src/Modules/<X>/Jornada.Modules.<X>.Contracts/`, copiando los `.csproj` de un módulo existente (el `.Contracts` sin referencias; el módulo con `FrameworkReference` a `Microsoft.AspNetCore.App` solo para `IEndpointRouteBuilder`).
2. En el módulo, `<X>Module.cs` con la clase pública estática `<X>Module`: la constante interna `Schema` (esquema SQL, en minúsculas y corto), `Add<X>Module(IServiceCollection)` (que registra los ensamblados del módulo con `AddJornadaApplication`) y `Map<X>Endpoints(IEndpointRouteBuilder)`. Todo lo demás es `internal`, con carpetas `Domain/`, `Application/`, `Infrastructure/` y `Endpoints/` solo cuando llevan un archivo.
3. En el `.Contracts`, el tipo marcador público estático `<X>Contracts`.
4. Referencias de proyecto solo a lo que permite el grafo de arriba. Una dependencia nueva entre módulos se agrega a la tabla de `05-arquitectura.md` §3.4 antes que al `.csproj`.
5. Agregar ambos proyectos a `Jornada.slnx` (carpeta `/src/Modules/<X>/`) y registrar el módulo en los hosts (`Add<X>Module` y `Map<X>Endpoints`).
6. Agregar el módulo y su esquema a las pruebas de arquitectura (`tests/Jornada.ArchitectureTests`) y a la tabla de este archivo; sus pruebas unitarias van en `tests/Jornada.Modules.<X>.Tests`.

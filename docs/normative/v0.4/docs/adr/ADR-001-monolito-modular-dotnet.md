# ADR-001 — Monolito modular en .NET 10

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D2 (.NET/C#) · `mechanism`: **propuesto** (monolito modular, módulos y procesos) · `approvedScope`: Solo el principio (.NET) · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- El backend debe ser .NET 10 (D2) y lo construirán agentes de IA por bloques, dirigidos por un dueño cuyo fuerte es el backend .NET (README §1, contexto del encargo).
- El hecho más sensible del sistema, registrar un marcaje, debe escribir de forma **atómica** el `Punch`, su entrada en la cadena de hashes, su proyección y el evento de integración (05 §5.5, §9.1). Partir eso en servicios obliga a sagas en el punto donde la consistencia es un requisito legal (LFT 132 fr. XXXIV, 836-D).
- El volumen del año 3 (~1,000 marcajes/s en ráfaga, RNF-005) lo limita la base de datos, no el cómputo de la aplicación.
- Hay 15 módulos funcionales (`MAR`, `VER`, `MOD`, `TUR`, `INC`, `VAC`, `AUS`, `HEX`, `COR`, `REP`, `NOT`, `ADM`, `AUT`, `INT`, `PLT`) que necesitan fronteras claras para que los agentes trabajen en paralelo sin acoplarse.

## Decisión

1. **Un monolito modular** en una solución `Jornada.slnx`, desplegado como tres procesos sin estado: `Jornada.Api` (REST + BFF + SPA), `Jornada.Identity` (OIDC) y `Jornada.Worker` (outbox, jobs). Un proceso adicional, `Jornada.DbMigrator`, corre solo en el pipeline.
2. **Diez módulos** alineados a bounded contexts: `Platform`, `Organization`, `Compliance`, `Scheduling`, `TimeTracking` (MAR+VER+COR), `Attendance`, `Requests` (INC+VAC+AUS+HEX), `Reporting` (REP+AUT+INT), `Notifications` e `Integrity`. Cada uno tiene dos proyectos, `Jornada.Modules.X` (tipos `internal`) y `Jornada.Modules.X.Contracts` (interfaces de consulta, DTOs y eventos de integración), además de su propio esquema SQL y su propio `DbContext`.
3. **Reglas verificadas en CI** con ArchUnitNET: un módulo solo referencia los `*.Contracts` de otros; el dominio no depende de infraestructura; cada `DbContext` mapea únicamente su esquema; hay una lista de paquetes prohibidos por licencia (MediatR, MassTransit, AutoMapper, FluentAssertions).
4. **CQRS ligero** con un despachador propio de comandos y consultas. Los eventos de dominio se procesan dentro del módulo; los de integración pasan por outbox (ADR-011).
5. **Transacción compartida** únicamente para `IIntegrityLedger` e `IOutbox`: una conexión y una transacción por comando.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Microservicios por módulo | Sagas en el registro probatorio, N pipelines, costo por zona y entorno, trazas distribuidas obligatorias, demasiada carga operativa para un equipo de una persona más agentes |
| Monolito en capas sin módulos | Acoplamiento creciente; los agentes tocarían todo; extraer piezas después sería difícil |
| Un proyecto por capa por módulo (Domain/Application/Infrastructure/Api) | Unos 50 proyectos y más fricción, sin beneficio frente a las carpetas más las pruebas de arquitectura |
| MediatR o MassTransit para la mensajería interna | Licencias comerciales desde 2025; un despachador propio ocupa unas 150 líneas |

## Consecuencias

- **Positivas:** consistencia transaccional donde más importa; un build y un despliegue; depuración local con Docker Compose (SQL Server 2022 y Azurite) y los hosts con `dotnet run` (D53; antes .NET Aspire); fronteras explícitas que facilitan asignar bloques a agentes; un módulo (por ejemplo `Notifications`) se puede extraer después si se mide la necesidad.
- **Negativas:** hay una sola base de datos como punto de escala, lo que se mitiga con escalado vertical de General Purpose y migración a Hyperscale al cruzar disparadores (ADR-019, D23). La disciplina de fronteras depende de las pruebas de arquitectura. Un error grave en un módulo puede degradar el proceso entero, lo que se mitiga con al menos dos instancias y *health checks*.
- **Regla de extracción:** solo se extrae un módulo con una necesidad medida de escala o de despliegue independiente, y siempre que ya se comunique exclusivamente por contratos y eventos.

## Estado

Propuesto — 13-nov-2026. Requiere aprobación del dueño del producto.

## Trazabilidad

D2, D10; RNF-005, RNF-006; NRM-009, NRM-012; 05 §3; ADR-010, ADR-011.

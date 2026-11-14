# ADR-002 — Multi-tenancy: BD compartida con `TenantId`, Row-Level Security y filtros EF Core

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D1, D3 (SaaS multi-tenant sobre Azure SQL) · `mechanism`: **propuesto** (BD compartida + RLS con `SESSION_CONTEXT`) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- El producto es un SaaS B2B (D1) para miles de tenants: 1,500 en el año 3 (02 §9), desde pymes hasta empresas de 25,000 trabajadores.
- Una fuga entre tenants expondría datos personales, incluidos sensibles, y es el peor incidente posible (08 §4.7, RNF-025, SEC-002/003).
- Azure SQL Database es obligatorio (D3).
- 08 propone RLS con `SESSION_CONTEXT` fijado desde el token, y advierte de canales laterales, de las tablas temporales y de las vistas indexadas.

## Decisión

1. **Base compartida, esquema compartido.** Toda tabla de negocio lleva `TenantId uniqueidentifier NOT NULL` como columna líder de su clave agrupada o de un índice.
2. **RLS en SQL** mediante la función `Security.fn_TenantPredicate(@TenantId)`, que compara contra `CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier)`. Se aplica un predicado de filtro y tres de bloqueo (AFTER INSERT, AFTER UPDATE, BEFORE UPDATE) en cada tabla. **El predicado no tiene excepción para ningún principal de aplicación.** Si falta el contexto, el resultado es cero filas.
3. **El contexto se fija en cada apertura de conexión** con un `DbConnectionInterceptor` (`sp_set_session_context … @read_only = 1`). El valor sale únicamente del token o de la sesión BFF validados. En el Worker se usa `TenantScope.Begin(tenantId)` por mensaje o job. Los procesos multi-tenant iteran tenants.
4. **Defensa en la aplicación:** filtro global con nombre `"Tenant"` (EF Core 10) en todas las entidades `ITenantOwned`, estampado automático de `TenantId` y respuesta 404 en accesos cruzados.
5. **Tablas de infraestructura sin RLS** (`outbox`, `hangfire`, `plat`, `identity`). Está prohibido guardar en ellas datos personales de trabajadores.
6. **Principales de BD separados** (`jornada_api`, `jornada_identity`, `jornada_worker`, `jornada_retention`, `jornada_reader`, `jornada_migrator`), autenticados con identidades administradas de Entra. Ninguno tiene `ALTER ANY SECURITY POLICY` en tiempo de ejecución.
7. **Coverage gates en CI:** una prueba compara `sys.security_predicates` con las tablas que tienen `TenantId`. Además, una suite de aislamiento generada desde el OpenAPI intenta, para cada endpoint, usar IDs del tenant B con un token del tenant A.
8. **Alcance organizacional** (jefe → equipo, RH por razón social o centro) **en la aplicación**, con tablas de cierre y `ScopeAuthorizationHandler`. RLS cubre solo el tenant.
9. **Fase 2:** base dedicada por tenant mediante `plat.TenantDatabase` e `ITenantConnectionResolver`, con el mismo esquema y RLS activo.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Base por tenant desde el MVP | 1,500 bases: costo, migraciones en abanico, operación y reportes de plataforma complejos. Queda como opción Empresarial en Fase 2 |
| Esquema por tenant | Las mismas desventajas operativas, sin aislamiento real de cómputo |
| Solo filtros de EF Core | Un SQL crudo, un job o un error de desarrollo filtran datos; no hay defensa en la base |
| RLS con principal "superusuario" para jobs | Aumenta la superficie: los jobs pueden iterar tenants con su contexto |
| Elastic Database Tools (shard map) | Sobredimensionado para el MVP; un catálogo propio basta en Fase 2 |

## Consecuencias

- **Positivas:** el aislamiento falla cerrado en la base de datos; la protección se puede verificar automáticamente; el costo es de una sola base.
- **Negativas:** un viaje extra por apertura de conexión, mitigado abriendo la conexión una vez por comando; no se puede usar `AddDbContextPool` con interceptores que dependan del scope; no se pueden usar vistas indexadas, CDC ni Change Tracking; las tablas de historia temporal necesitan su propio predicado; existe el problema del "vecino ruidoso", mitigado con rate limiting por tenant y una base dedicada en Fase 2.
- Las consultas de plataforma (salud agregada por tenant) se calculan con jobs por tenant y se guardan en `plat`.

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

D1, D3; RNF-025; SEC-002, SEC-003, SEC-004, SEC-028; PRV-031; 08 §4.7, S-05; 05 §4.

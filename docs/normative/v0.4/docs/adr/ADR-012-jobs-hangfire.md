# ADR-012 — Procesos en segundo plano con Hangfire en `Jornada.Worker`

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: no aplica · `mechanism`: **propuesto** (jobs con Hangfire) · `approvedScope`: Ninguno · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

Se necesitan:

- **Jobs recurrentes** con zona horaria: anclaje diario, verificación de integridad, detección de faltantes, retención y purga, medición, actualización de tzdb y monitoreo de kioscos.
- **Jobs diferidos:** escalamientos en horas laborables (RF-NOT-006), vencimientos de correcciones (RF-COR-005), notificaciones fuera de la ventana de desconexión (RF-NOT-007).
- **Colas de trabajo pesado:** exportaciones (RNF-012) y recálculo masivo.

Requisitos adicionales: reintentos, visibilidad operativa, ejecución por tenant (ADR-002) e idempotencia. La plataforma de hosting es App Service (ADR-009). Container Apps Jobs no está verificado en Mexico Central.

## Decisión

1. **Hangfire 1.8** (núcleo LGPL-3.0, gratuito) con almacenamiento SQL Server en el esquema `hangfire` de la base principal, sin RLS y sin datos personales en los argumentos.
2. **Servidores Hangfire dentro de `Jornada.Worker`** (al menos 2 instancias), con las colas `critical`, `default`, `recalc`, `notifications`, `exports` y `maintenance`, y concurrencia configurada por cola.
3. **Todos los jobs reciben `TenantId` explícito.** `TenantJobFilter` abre un scope de DI y un `TenantScope` antes de ejecutar. Los jobs de plataforma solo enumeran tenants y encolan un job por cada uno.
4. **Jobs recurrentes** con `RecurringJobOptions.TimeZone` en IANA: `AnchorDailyRootsJob` a las 00:10 UTC y `RetentionJob` a las 03:00 `America/Mexico_City`, entre otros (catálogo en 05 §9.2).
5. **Idempotencia obligatoria:** cada job verifica su condición al ejecutar (por ejemplo, "¿sigue pendiente?" antes de escalar).
6. **Dashboard** montado en `Jornada.Api` en `/ops/jobs`, solo para `PlatformAdmin` con elevación JIT y en modo de solo lectura.
7. Las alertas por fallos en la cola `critical` son P1 (anclaje e integridad).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Quartz.NET (clúster con ADO.NET) | Válido, pero exige más configuración, no trae dashboard y es menos familiar para el dueño |
| Container Apps Jobs | No verificado en Mexico Central; obliga a otra plataforma de hosting |
| App Service WebJobs | Menor control de colas y reintentos; programación limitada |
| Azure Functions (timer y cola) | Otro modelo de despliegue y de hosting; los planes con red privada y zonas son más caros; fragmenta el monolito |
| `BackgroundService` propios para todo | Habría que reinventar persistencia, reintentos, diferidos y dashboard |
| Hangfire Pro (Redis, batches) | No hace falta en el MVP; se evalúa si se mide un problema de carga |

## Consecuencias

- **Positivas:** convencional en .NET; jobs diferidos y recurrentes con zona horaria listos para usar; reintentos; visibilidad; sin infraestructura nueva.
- **Negativas:** carga de sondeo en SQL (mitigada con un esquema propio, intervalos ajustados y colas separadas; Redis es la alternativa si se mide un problema). La licencia LGPL permite el uso comercial de la librería sin modificarla.

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

RF-MAR-010, RF-MAR-011, RF-NOT-005, RF-NOT-006, RF-NOT-007, RF-COR-005, RF-COR-009, RF-ADM-016, RF-ADM-018, RF-PLT-003; PRV-023..027; SEC-007, SEC-009; RNF-010, RNF-012, RNF-026; 05 §9.2.

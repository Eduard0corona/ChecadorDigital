# ADR-011 — Outbox transaccional en SQL con despachador propio; Service Bus diferido

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: no aplica · `mechanism`: **propuesto** (outbox en SQL sin broker) · `approvedScope`: Ninguno · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- Los módulos se comunican con eventos de integración (ADR-001). Varios son críticos: recalcular la jornada, notificar un aviso de retardo y ejecutar detectores de riesgo asíncronos.
- Los eventos no pueden perderse ni publicarse si la transacción se revierte, así que se necesita un **outbox** transaccional.
- SEC-038 exige private endpoints para Service Bus si se usa, y los private endpoints de Service Bus solo existen en el nivel **Premium** (~US$ 700/mes por unidad de mensajería). Todos los niveles son zone-redundant en regiones con zonas (documentación oficial, 13-nov-2026).
- El MVP tiene un solo despliegue y una sola base. El volumen esperado en el año 3 es de hasta ~2,000 mensajes/s en ráfaga.

## Decisión

1. **Tabla `outbox.OutboxMessage`** (`bigint IDENTITY` agrupado con `OPTIMIZE_FOR_SEQUENTIAL_KEY`, `MessageId` único, `TenantId`, `Type`, `PayloadJson` **solo con IDs**, `AvailableAtUtc`, `ProcessedAtUtc`, `Attempts`, `LastError`), escrita en la misma transacción del comando mediante `IOutbox`.
2. **`OutboxDispatcher`** en `Jornada.Worker`: lee lotes de 200 con `UPDLOCK, READPAST, ROWLOCK` y procesa en paralelo seguro en varias instancias. Para cada mensaje crea un scope de DI y un `TenantScope`, invoca los *handlers* en proceso y registra en `outbox.InboxMessage(MessageId, Handler)` para garantizar idempotencia. Reintenta con backoff; después de 10 intentos el mensaje pasa a *poison* con alerta. El sondeo es adaptativo, de 200 ms a 2 s.
3. **Semántica** *at-least-once* sin orden global. Los consumidores son idempotentes y, cuando el orden importa, recalculan desde la fuente.
4. **Interfaz `IIntegrationEventTransport`** para cambiar a Service Bus sin tocar a los publicadores.
5. **Disparadores para adoptar Service Bus Premium:** webhooks o API pública (Fase 2); extracción de un módulo a otro proceso o servicio; el outbox supera el 20 % de la E/S de log de la BD; o `outbox.lag` p95 mayor a 5 s sostenido en los picos.

## Alternativas consideradas

| Alternativa | Por qué no (por ahora) |
|---|---|
| Service Bus Standard | Sin private endpoints, lo que incumple SEC-038 |
| Service Bus Premium desde el MVP | ~US$ 700/mes fijos y una pieza más, sin una necesidad que no cubra la cola en SQL |
| Storage Queues | Sin private endpoint por cola dedicada, con semántica más pobre, y aun así exige outbox |
| MassTransit o Wolverine con outbox | MassTransit v9 es comercial; Wolverine agrega un modelo de programación nuevo para el equipo. El despachador propio es pequeño y explícito |
| Despacho en proceso sin outbox (después del commit) | Pierde eventos si el proceso cae entre el commit y la publicación |

## Consecuencias

- **Positivas:** consistencia transaccional sin componentes extra; menor costo; simple de depurar; los mensajes nunca salen de la base en México.
- **Negativas:** más carga en la BD (sondeo y escrituras de estado), que se monitorea con `outbox.lag` y la E/S de log. No hay *fan-out* nativo ni sesiones. El despachador es código propio (~300 líneas) que hay que probar a fondo (concurrencia, *poison*, idempotencia).

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

SEC-038; RNF-005, RNF-021; PRV-002 (eventos solo con IDs); 08 §4.8; 05 §3.5, §9.1.

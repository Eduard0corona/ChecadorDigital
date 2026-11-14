# ADR-010 — Azure SQL Database Hyperscale zone-redundant

> **Metadatos de decisión (D46):** estado **Reemplazado** por ADR-019 · `decisionId`: D23 · `approvalRef`: `../registro-de-aprobaciones.md` §1

> **Estado: REEMPLAZADO por [ADR-019](ADR-019-azure-sql-general-purpose.md)** (decisión D23 del dueño del producto, 13-nov-2026). El MVP usa **General Purpose (vCore) zone-redundant** y no depende de réplicas de lectura. Hyperscale queda como **destino de migración** cuando se cumpla alguno de los disparadores de ADR-019 §5. Este documento se conserva solo como registro histórico; no implementar lo que dice.

## Contexto

- D3 fija Azure SQL Database. D12 exige redundancia de zona, y Mexico Central no tiene región pareada, así que los respaldos solo pueden ser LRS o ZRS.
- **Volumen:** ~600 M marcajes en el año 3 y diseño para ~2,000 M con la retención completa (02 §9). A ~2 KB por marcaje (fila, entrada de ledger canónica e índices) son ~1.2–1.5 TB en el año 3 y ~4 TB con la retención completa. General Purpose tiene un máximo de 4 TB; Hyperscale llega a 128 TB.
- **Lecturas pesadas:** tableros, reportes y exportaciones (RNF-011/012) que no deben competir con el pico de escrituras.
- Microsoft documenta la redundancia de zona para GP, BC y Hyperscale "en todas las regiones con zonas", con respaldos LRS o ZRS. Mexico Central aparece en la tabla de disponibilidad de *serverless* (13-nov-2026).

## Decisión

1. **Hyperscale, hardware standard-series (Gen5), zone-redundant**, con 1 réplica de alta disponibilidad y **redundancia de almacenamiento de respaldo ZRS**. Estas opciones se fijan al crear la base.
2. **Cómputo provisionado** en producción: 2 vCore en el piloto, 4–8 en el año 1 y 12–16 en el año 3, dimensionado para el pico (no se escala durante el pico, porque el cambio de cómputo provoca desconexiones breves). *Serverless* en dev.
3. ~~**La réplica HA como réplica de lectura** para reportes, tableros de periodo y exportaciones.~~ **No aplica al MVP (D23, ADR-019 §3):** el MVP no depende de réplicas de lectura; los reportes leen agregados precalculados en el primario. Solo tras una migración a Hyperscale la cadena `SqlRead` podrá apuntar a una réplica, sin cambiar código.
4. **PITR de 35 días**, sin LTR por defecto (08 §4.4). La LTR es por base, no por tenant.
5. **Una base compartida** con esquemas por módulo y RLS (ADR-002). Base dedicada en Fase 2.
6. ~~**Validación** de Hyperscale ZR antes de producción; plan B General Purpose ZR.~~ **Invertido por D23:** General Purpose ZR es la decisión vigente (ADR-019) y Hyperscale es el destino de migración.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| General Purpose ZR | Más barata al inicio, pero con techo de 4 TB, restauración proporcional al tamaño y sin réplicas legibles en ZR (las réplicas de lectura son de Business Critical). Migrar a Hyperscale después es posible, aunque sea una operación más. Queda como plan B |
| Business Critical | Réplica legible y menor latencia, pero cuesta ~2.5× GP y tiene el mismo techo de 4 TB |
| SQL Managed Instance | Más cara y lenta de aprovisionar; no aporta para este caso |
| Pool elástico multi-base | Corresponde a la base dedicada por tenant (Fase 2) |
| Cosmos DB u otra base NoSQL para eventos | Viola D3; se pierde la transacción conjunta del registro, el ledger y el outbox |

## Consecuencias

- **Positivas:** crecimiento sin migración; restauración PITR casi constante respecto al tamaño (útil para el RTO ante errores lógicos); réplica de lectura sin costo extra; compatibilidad con RLS, columnstore, Always Encrypted y Ledger (para el spike de Fase 2).
- **Negativas:** costo mayor que GP en el piloto (la redundancia de zona exige la réplica HA). Un solo servidor lógico en una sola región (ver ADR-018). La disponibilidad de Hyperscale ZR en Mexico Central se confirma en la práctica.

## Estado

~~Propuesto — 13-nov-2026.~~ **Reemplazado por ADR-019 — 13-nov-2026 (D23).** La `PREGUNTA ABIERTA Q-06` (05 §23) quedó resuelta por D23: General Purpose en el piloto, Hyperscale al cruzar disparadores.

## Trazabilidad

D3, D12; RNF-003, RNF-006, RNF-011, RNF-012, RNF-031; SEC-048; 05 §11.3, §13, §19, §20, §21.

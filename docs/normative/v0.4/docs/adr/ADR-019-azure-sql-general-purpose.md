# ADR-019 — Azure SQL Database General Purpose (vCore) zone-redundant, con ruta de migración a Hyperscale

> **Metadatos de decisión (D46):** estado **Aceptado** · `decisionOwner`: dueño del producto · `decisionId`: D23 · `principle`: aprobado · `mechanism`: aprobado (Azure SQL General Purpose con redundancia de zona) · `approvedScope`: General Purpose ZR para el piloto con migración a Hyperscale por disparadores · `acceptedAt`: 2026-11-13 · `approvalRef`: `../registro-de-aprobaciones.md` §1 (aprobado en sesión; firma pendiente, D49)

## Contexto

- **D23** (dueño del producto, 13-nov-2026): la base del piloto es **Azure SQL Database General Purpose (vCore) con redundancia de zona**; se migra a Hyperscale cuando la carga lo requiera. El MVP **no** debe depender de capacidades exclusivas de Hyperscale o Business Critical (p. ej., réplicas de lectura): los reportes se sirven de agregados precalculados. Sustituye a ADR-010.
- D3 (Azure SQL Database), D12 (solo Mexico Central, redundancia de zona, respaldos LRS/ZRS porque la región no tiene par), D24 (un desarrollador con agentes: menos piezas y menos costo fijo en el piloto).
- **Límites de General Purpose, standard-series (Gen5), cómputo provisionado** (Microsoft Learn, *Resource limits for single databases using the vCore purchasing model*, consultado 13-nov-2026):

  | vCores | Máx. datos | Máx. tasa de log | Multi-AZ | Read scale-out |
  |---|---|---|---|---|
  | 2 / 4 | 1 TB | 9 / 18 MiB/s | Sí | No |
  | 6 | 1.5 TB | 27 MiB/s | Sí | No |
  | 8 / 10 | 2 TB | 36 / 45 MiB/s | Sí | No |
  | 12–20 | 3 TB | 50 MiB/s | Sí | No |
  | 24–80 | 4 TB | 50 MiB/s | Sí | No |

  Hyperscale: 128 TB, 100 MiB/s de log, réplicas legibles (HA y con nombre).
- **Conversión a Hyperscale** (Microsoft Learn, *Convert an existing database to Hyperscale*): la base sigue en línea durante la copia; el *cutover* final suele causar menos de un minuto de indisponibilidad; se puede programar un *cutover* manual (hay 24 h para iniciarlo una vez lista; mientras tanto la copia es síncrona y puede subir la latencia de escritura); la facturación de Hyperscale empieza tras el *cutover*.
- Volumen proyectado (02 §9, 06 §7): ~0.25 TB al cierre del año 1 y ~1.2–1.5 TB en el año 3 con índices; ráfaga de 1,000 marcajes/s ≈ 10 MB/s de log (05 §20).

## Decisión

1. **Producción:** Azure SQL Database **General Purpose, standard-series (Gen5), provisionado, zone-redundant**, con redundancia de almacenamiento de respaldo **ZRS** (se fija al crear) y PITR de **35 días**; **sin LTR** por defecto (08 §4.4). *Serverless* solo en `dev` (la pausa automática es incompatible con la operación 24×7 de producción).
2. **Dimensionamiento:** piloto **2 vCores** (se sube a 4 si la prueba `sync-storm` de 05 §20 supera el 70 % de `avg_log_write_percent`); año 1 **4–8 vCores**. Se dimensiona para el pico y no se cambia el cómputo durante las ventanas de 06:30–09:30 y 21:30–22:30 (hora del Centro).
3. **Sin dependencia de réplicas de lectura.** Todas las lecturas van al primario en el MVP:
   - tableros y reportes leen **agregados precalculados** (`rep.DailyEmployeeFact`, `rep.WeeklyEmployeeFact`, `att.WorkdayRecord`; ADR-014) con índice columnstore no agrupado;
   - *Read Committed Snapshot* (activo por defecto en Azure SQL Database) evita bloqueos lector/escritor; las exportaciones usan aislamiento `SNAPSHOT` para un corte consistente por `seq` (06 §5);
   - la cola `exports` de Hangfire limita la concurrencia (≤ 2 trabajos por instancia de Worker) y procesa en *streaming*;
   - el principal `jornada_reader` y la cadena `ConnectionStrings:SqlRead` existen desde el día uno: en el MVP apuntan al primario; tras migrar a Hyperscale se cambia la cadena a `ApplicationIntent=ReadOnly` sin tocar código (`IReadDbConnectionFactory`).
4. **Prohibido** depender de: réplicas legibles o con nombre, In-Memory OLTP, tamaños de log o de datos por encima del límite del objetivo vigente. Solo se usan capacidades disponibles en GP y en Hyperscale: RLS, columnstore, particionamiento, `SNAPSHOT`, `OPTIMIZE_FOR_SEQUENTIAL_KEY`, auditoría, TDE.
5. **Disparadores de migración a Hyperscale** (basta uno; revisión mensual en el tablero de capacidad):
   - tamaño de datos proyectado a 6 meses > 70 % del máximo del objetivo que sea razonable pagar (referencia: 2 TB con 8–10 vCores; techo absoluto 4 TB);
   - `avg_log_write_percent` p95 en pico > 70 % con 12 vCores (techo de 50 MiB/s);
   - el simulacro trimestral de PITR excede el RTO de 4 h para errores lógicos (en GP la restauración crece con el tamaño);
   - RNF-011 deja de cumplirse aun con agregados materializados y se necesita una réplica legible;
   - un tenant Empresarial exige base dedicada (Fase 2; puede ir a GP, Hyperscale o pool elástico).
6. **Procedimiento de migración** (runbook en `docs/runbooks/sql-hyperscale-migration.md`, se escribe al activarse un disparador): (a) validar con `az` que Hyperscale zone-redundant con respaldos ZRS se ofrece en Mexico Central; (b) ensayo en `perf` con una copia del volumen real; (c) `ALTER DATABASE … MODIFY (EDITION = 'Hyperscale', SERVICE_OBJECTIVE = 'HS_Gen5_n')` con *cutover* manual entre 01:00 y 04:00 (Centro), fuera de picos y de jobs `critical`; (d) la app reintenta (resiliencia de SqlClient) y la cola offline absorbe el corte; (e) después: `SqlRead` → `ApplicationIntent=ReadOnly`, ajuste de costos y de RTO en 05 §19–21. La reversa a GP existe con restricciones de plazo documentadas por Microsoft (verificar al momento).
7. **Preparación desde el MVP:** claves agrupadas con columna temporal en tablas de alto volumen, función y esquema de partición mensual creados (sin particionar hasta medir), archivado a Blob previsto (06 §7). Una sola base compartida con esquemas por módulo y RLS (ADR-002).

## Alternativas consideradas

| Alternativa | Por qué no (por ahora) |
|---|---|
| Hyperscale ZR desde el inicio (ADR-010) | Mayor costo fijo en el piloto (la redundancia de zona exige réplica HA); D23 lo difiere. Es el destino de migración |
| Business Critical | ~2.5× GP; mismo techo de 4 TB; su réplica legible es justo la dependencia que D23 prohíbe |
| GP *serverless* en producción | Pausa automática y arranque en frío incompatibles con marcajes 24×7 |
| Pool elástico | Corresponde a bases dedicadas por tenant (Fase 2) |
| SQL Managed Instance | Más cara y lenta de aprovisionar; sin beneficio para el caso |

## Consecuencias

- **Positivas:** menor costo del piloto (ver 05 §21); misma superficie de T-SQL que Hyperscale; migración en línea con corte breve; el diseño de reportes por agregados ya era el de ADR-014.
- **Negativas:** techo de 4 TB y 50 MiB/s de log; la restauración PITR tarda más conforme crece la base (RTO de errores lógicos); una operación de migración futura que hay que ensayar; los reportes y exportaciones compiten con el pico en el primario (mitigado con agregados, colas y límites de concurrencia, y con perfiles de horario para exportaciones masivas).
- **Riesgo:** que GP zone-redundant no se ofrezca en Mexico Central para el objetivo elegido → se valida con `az sql db create --edition GeneralPurpose --zone-redundant true --backup-storage-redundancy Zone` en staging antes de producción (SEC-059).

## Estado

**Aceptado** — 13-nov-2026 (D23). **Reemplaza a [ADR-010](ADR-010-azure-sql-hyperscale.md).**

## Trazabilidad

D3, D12, D23, D24; RNF-003, RNF-006, RNF-011, RNF-012, RNF-031; SEC-048, SEC-059; ADR-002, ADR-014, ADR-018; 05 §11.3, §13.4, §19, §20, §21; 06 §7.

# ADR-014 — Reportes sobre hechos diarios precalculados con recálculo incremental y exportaciones asíncronas firmadas

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D23 (sin réplicas de lectura en el MVP) · `mechanism`: **propuesto** (hechos diarios precalculados) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- REP pide tableros del día (≤ 60 s de frescura) y de periodo (día, semana, mes y año) con desglose por estructura (RF-REP-001/002). Los rendimientos exigidos son: tablero p95 ≤ 2 s con 2,000 trabajadores y ≤ 5 s con 25,000; reporte mensual de 5,000 trabajadores ≤ 10 s (RNF-011).
- Exportaciones: autoridad 5,000 × 1 mes ≤ 15 min; nómina ≤ 2 min (RNF-012).
- Las entradas de una jornada cambian después del hecho: marcajes offline tardíos, correcciones aceptadas o resueltas, aprobaciones, cambios de horario o de política. Los periodos cerrados no deben alterar lo ya exportado (RF-COR-008, RF-INT-001).
- La estructura organizacional es histórica: el dato se reporta con la estructura vigente en su fecha (RF-REP-011).
- RLS impide usar vistas indexadas (08 §4.7).

## Decisión

1. **Grano base `rep.DailyEmployeeFact`:** una fila **densa** por (tenant, trabajador, `WorkdayDate` con relación vigente) con dimensiones vigentes a esa fecha y medidas en minutos enteros, más banderas de calidad (incompleta, en revisión, corregida, en disputa, convenio, conformidad). El contrato de columnas es 04 §2.2 (`ENT-DailyEmployeeFact` en 06); equipos y grupos van por tablas puente con vigencia (D38), no como columna.
2. **Índice columnstore no agrupado** sobre los hechos diario y semanal. Los agregados por unidad organizacional y periodo (`rep.PeriodUnitFact`, 04 §2.1) **se materializan desde el MVP** (D23 elimina la réplica legible; 04 S-09) y los refresca `AggregateRefreshJob` cada 5 min sobre claves sucias; las combinaciones no materializadas se calculan con `GROUP BY` al vuelo sobre el columnstore. Al cerrar un periodo de nómina se copian los snapshots inmutables (`rep.DailyEmployeeFactSnapshot`, `rep.WeeklyEmployeeFactSnapshot`).
3. **Recálculo incremental:** cualquier cambio de entradas emite `WorkdayInputsChangedV1`. `att.RecalcQueue`, con clave única por trabajador-día, coalesce las ráfagas. `RecalculateWorkdaysJob` usa la función pura `WorkdayCalculator` (reglas de 03), actualiza `att.WorkdayRecord` (con `CalculationVersion` y `RuleSetVersion`) y hace *upsert* del hecho. En periodos cerrados se marca un "ajuste extemporáneo" para la siguiente exportación de nómina.
4. **Tablero del día** desde `att.WorkdayRecord` + `time.PunchView` con alcance aplicado, caché de 30 s y consulta de la web cada 30 s (sin SignalR en el MVP).
5. **Lecturas pesadas sobre los agregados en el primario** (D23, ADR-019: General Purpose sin réplicas legibles) con el principal `jornada_reader` y la cadena `SqlRead`, que apuntará a una réplica `ApplicationIntent=ReadOnly` solo tras migrar a Hyperscale. Más de 10,000 filas se procesan de forma asíncrona en la cola `exports` con concurrencia limitada.
6. **Exportaciones asíncronas** (`rep.ExportJob`) en `Jornada.Worker` con *streaming* a Blob: CSV UTF-8 con BOM, XLSX con MiniExcel y PDF con QuestPDF (Community mientras los ingresos sean < US$ 1 M). Los archivos se conservan 7 días y se descargan por la API autenticada y auditada; cada enlace de descarga caduca en ≤ 24 h y se regenera bajo demanda mientras el archivo exista (D39, SEC-054). El motivo es obligatorio en las exportaciones para la autoridad.
7. **Exportación para la autoridad** = paquete probatorio de ADR-003: manifiesto con SHA-256 por archivo y JWS ES256 firmado por Key Vault, ledger, anclajes y pruebas, con un corte por `seq` declarado. La **plantilla de columnas** sale del catálogo normativo (RF-AUT-006): el generador interpreta la plantilla y no hay código por formato.
8. **Nómina:** motor de *layouts* configurables (CSV, ancho fijo, XLSX) con mapeo de conceptos y marcas de disputa y ajuste.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Calcular todo al vuelo desde los marcajes | No cumple RNF-011 con 25,000 trabajadores; duplica la lógica de 03 en SQL |
| Vistas indexadas | Incompatibles con RLS |
| Almacén analítico separado (Synapse, Fabric, Databricks) | Disponibilidad y residencia por verificar; costo y complejidad sin necesidad en el año 1 |
| Agregados por evento con deltas (+/− minutos) | Frágil ante eventos desordenados y duplicados; recalcular el trabajador-día desde la fuente es idempotente |
| SignalR para el tablero en tiempo real | No hace falta con la frescura de 60 s; Azure SignalR no está verificado en la región |

## Consecuencias

- **Positivas:** rendimiento predecible; una sola fuente de cálculo (`WorkdayCalculator`); reprocesos idempotentes; formatos para la autoridad adaptables sin desplegar.
- **Negativas:** consistencia eventual de segundos a minutos entre un marcaje y el reporte (aceptable). Almacenamiento extra (~110 M filas/año en el año 3). El recálculo masivo por cambios de política consume cómputo y se acota a periodos abiertos.

## Estado

Propuesto — 13-nov-2026. Ajustado por D23 (agregados materializados desde el MVP, sin réplica), D38 (equipos por puente) y D39 (enlaces ≤ 24 h).

## Trazabilidad

D23, D38, D39, D40, D41; 04 §2, §7; RF-REP-001..014, RF-AUT-001..006, RF-INT-001..003, RF-COR-008; RNF-011, RNF-012, RNF-031; NRM-057, NRM-058; SEC-054; PRV-035; 05 §11.

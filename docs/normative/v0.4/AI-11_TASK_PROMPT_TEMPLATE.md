# Plantilla de ejecución de bloque para un agente

> La plantilla completa del prompt, con su ejemplo (BLK-F1-013), está en `specs/10-plan-de-implementacion.md` §4.2 y §4.3; este archivo es el resumen de entrada y salida. Si difieren, prevalece 10 §4.

## Entrada

```text
Block ID: BLK-<FASE>-###
Versión de docs: {{DOCS_TAG}}
Dependencies verified: <bloques previos con merge>
Normative files read: <archivo §sección: IDs>
Decisiones aplicables: D…, ADR-…
```

## Ejecución obligatoria

1. Releer el bloque en 10 §3 y sus dependencias.
2. Identificar las invariantes de `AI-01` §4 que toca el bloque.
3. Escribir primero las pruebas exigidas (TST, CP de 03 como fixtures, CA de RF con nombre `RF_XXX_NNN_CAn_…`).
4. Implementar el cambio mínimo dentro del módulo indicado (05 §3).
5. Ejecutar unitarias, integración con SQL Server real (Testcontainers), arquitectura, contrato y seguridad.
6. Comprobar migraciones expand/contract y cobertura RLS de toda tabla nueva.
7. Registrar `SUPUESTO`, `PREGUNTA ABIERTA` y "Cambios a docs propuestos".
8. Entregar el PR en Draft con autoverificación y rollback.

## Verificaciones v0.4

- Ninguna consulta de tenant sin `SESSION_CONTEXT` ni filtros; ningún acceso cruzado en API, jobs o consultas directas.
- Ningún `UPDATE`/`DELETE` sobre tablas append-only; correcciones como eventos.
- Idempotencia según RN-023 (conflicto sin datos ajenos).
- Hora offline según la tabla de decisión de RN-007 (`HasUsableAnchor`), con `ClaimedTimeJcs` intacto.
- Parámetros legales leídos de `RegulatoryParameterSet`, nunca constantes.
- Sin datos personales en logs, telemetría, push ni correo.
- `openapi/v1.json` sin cambios incompatibles y cliente regenerado.
- `IsHeld()` antes de cualquier supresión.

## Salida (cuerpo del PR en Draft)

```text
Título: [BLK-<FASE>-###] <Título>
1. Resumen (≤ 10 líneas)
2. Trazabilidad: ID (RF/RN/NRM/SEC/PRV/UX/TST) → archivo(s) → prueba(s)
3. Decisiones y SUPUESTO tomados; dependencias directas nuevas o con versión mayor, con licencia SPDX y justificación (05 §3.4.1)
4. PREGUNTA ABIERTA para el dueño
5. Migraciones: DDL resumido, expand/contract, impacto en ruta caliente
6. Pruebas: comandos ejecutados y resultado; capturas o video (UI); métricas
7. Checklist de gates (10 §5.2)
8. Cambios a docs propuestos
9. Reporte de autoverificación y rollback
```

# Fuente única de verdad — paquete normativo v0.4

**Identificador del paquete:** `v0.4-auditoria-v0.3-atendida`
**Fecha:** 2026-11-13
**Estado:** apto para iniciar F0; **no congelado**. Pendiente: dictamen laboral y de protección de datos (README §4.1), firma de `registro-de-aprobaciones.md`, DPA y aviso reales. La etiqueta git de documentación (`{{DOCS_TAG}}`) la crea y aprueba el dueño después de esa revisión.

## Regla de autoridad

Este directorio (`docs/normative/v0.4/`) es la única fuente normativa del repositorio. No se mezclan archivos sueltos, copias en caché ni los ZIP de versiones anteriores (v0.1–v0.3, que quedan solo como historial). Si existe una discrepancia, prevalece el archivo de este directorio cuyo hash aparece en `MANIFEST.json`; entre documentos, rige la jerarquía de `AI-00_README_FIRST.md`.

## Integridad

- `MANIFEST.json` lista cada archivo del paquete con tamaño y SHA-256; `CHECKSUMS_SHA256.txt` repite los hashes en formato `sha256sum`.
- `python3 tools/validate_contracts.py` verifica ambos y corre las validaciones del paquete; el resultado de la última corrida queda en `VALIDATION_RESULTS.txt`.
- Todo cambio en el paquete se hace en un PR de documentación (nunca dentro de un PR de código), regenera el manifiesto con `--update-manifest` y debe terminar en `VALIDATION_OK`.

## Qué contiene la v0.4

- 12 documentos (01–12), 21 ADR (ADR-001…020 y ADR-022; ADR-021 reservado), registro de aprobaciones y herramientas de validación.
- 1,100 IDs trazables, sin duplicados ni referencias rotas; cobertura **documental** completa de RF, NRM y SEC/PRV del MVP (no es cobertura implementada).
- Respuesta a tres auditorías independientes (README §5): v0.1 (13 hallazgos), v0.2 (8) y v0.3 (8).

## Qué no autoriza

Piloto con datos reales, despliegue productivo, venta de "cumplimiento legal" ni contenido de disposiciones de la STPS no publicadas.

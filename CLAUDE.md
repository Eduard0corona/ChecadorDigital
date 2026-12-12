# CLAUDE.md — reglas de trabajo y revisión en Checador Digital

SaaS de registro electrónico de jornada para México: monolito modular .NET 10 + Azure SQL multi-tenant con RLS, registros append-only con cadena de hashes, app Expo con marcaje offline firmado y web React. Este archivo resume; **la autoridad es el paquete normativo**.

**Reglas permanentes para cualquier agente de código: [`AGENTS.md`](AGENTS.md)** (las 8 reglas mínimas de 10 §4.1). Este archivo las complementa con los invariantes y la severidad de la revisión; ramas, commits, PR, *gates* y comandos locales: [`docs/development/convenciones.md`](docs/development/convenciones.md) y la sección "Cómo validar localmente" del [`README.md`](README.md).

## Fuente de verdad

- Paquete normativo v0.4: `docs/normative/v0.4/` (orden de lectura en `AI-00_README_FIRST.md`).
  - Contrato del agente: `AI-01_AGENT_OPERATING_CONTRACT.md` (leer primero).
  - Decisiones vinculantes (todas las `D##` vigentes): `README.md` §1.3; alcance aprobado por el dueño: `registro-de-aprobaciones.md`.
  - Reglas y estados: `specs/03-reglas-de-negocio.md`; arquitectura: `specs/05-arquitectura.md` y `docs/adr/`.
  - Datos y RLS: `database/06-modelo-de-datos.md`; API y fragmento OpenAPI: `contracts/07-api.md`.
  - Privacidad y seguridad: `specs/08-privacidad-y-seguridad.md`; plan por bloques: `specs/10-plan-de-implementacion.md`; pruebas: `tests/11-estrategia-de-pruebas.md`.
- Cualquier cambio en `docs/normative/v0.4/**` va en un PR de documentación (nunca dentro de un PR de código), regenera `MANIFEST.json` y `CHECKSUMS_SHA256.txt` con `python3 docs/normative/v0.4/tools/validate_contracts.py --update-manifest` (no confundir con el `tools/` de la raíz, que son los gates de CI) y debe terminar en `VALIDATION_OK`.
- Notas de implementación por bloque: `docs/development/`; ADR que surjan al construir: `docs/adr/`.

## Invariantes que la revisión debe verificar (resumen de AI-01 §4; la lista completa está allí)

1. Toda tabla con `TenantId` bajo RLS con `SESSION_CONTEXT` + filtros de EF; contexto fijado por request y en cada job. Autorización en backend + RLS; la UI nunca es barrera.
2. Marcajes, correcciones, convenios, cadena de hashes y auditoría son append-only (`DENY UPDATE/DELETE`); una corrección es un evento nuevo y el original nunca se toca; sin aceptación tácita (D14).
3. Nunca descartar un marcaje real: verificación fallida → "en revisión" (D18); nunca marcajes automáticos.
4. Idempotencia por `(TenantId, ClientPunchId)` comparando trabajador, dispositivo y `EnvelopeSha256`; conflicto sin datos ajenos (RN-023).
5. Hora offline exactamente como la tabla de decisión de RN-007 (`HasUsableAnchor`); `ClaimedTimeJcs` intacto (D50); ninguna hora estimada se presenta como certificada.
6. Cadena SHA-256 sobre JCS (`jornada-ledger/v1`, congelado), raíz Merkle diaria y anclaje WORM; `jornada-verify` debe pasar.
7. Parámetros legales (jornada, horas extra, vacaciones, festivos) desde `RegulatoryParameterSet` versionado; nunca constantes.
8. UTC + NodaTime + zonas IANA; prohibido `DateTime.Now`/`UtcNow`.
9. Sin datos personales en logs, telemetría, eventos, push ni correo; datos en reposo solo en México salvo la excepción de correo (D12, D42); `IsHeld()` antes de suprimir (D28).
10. Nada que dependa de Hyperscale o réplicas de lectura en el MVP (D23); sin microservicios, Kubernetes, broker, MediatR, MassTransit, AutoMapper ni FluentAssertions sin ADR.
11. Secretos solo en Key Vault.

Severidad de hallazgos (AI-01 §8): `BLOCKER` seguridad, aislamiento, integridad probatoria, privacidad o regla legal; `MAJOR` cambio reversible de experiencia u operación (requiere ADR o `D##`); `MINOR` convención.

## Pull requests

- Siempre en **borrador**; el dueño decide cuándo marcar listo y fusionar. Nunca auto-merge, push directo a `main` ni force-push de ramas compartidas.
- Trunk-based: rama `blk/<fase>-<###>-<slug>` → PR a `main`; commits `feat(BLK-F1-013): …`.
- El cuerpo del PR usa la salida de `docs/normative/v0.4/AI-11_TASK_PROMPT_TEMPLATE.md`, ya disponible como `.github/PULL_REQUEST_TEMPLATE.md` (resumen, trazabilidad, supuestos, preguntas abiertas, migraciones, pruebas, checklist de gates, cambios a docs propuestos, autoverificación y rollback).

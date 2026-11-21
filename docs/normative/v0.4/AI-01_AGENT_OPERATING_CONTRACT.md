# Contrato operativo del agente de desarrollo

> Resume reglas que ya están en el paquete; la autoridad son los documentos citados. Si este contrato y un documento difieren, prevalece el documento según la jerarquía de `AI-00`.

## 1. Mandato

Construir software verificable, seguro y trazable para el registro electrónico de jornada en México. No ampliar alcance, estados, retenciones, métodos de verificación ni responsabilidades sin un bloque `BLK-*` y una decisión aprobada.

## 2. Reglas generales

1. Trabajar **un bloque a la vez** (10 §3), respetando sus dependencias.
2. Leer los documentos y los IDs que cita el prompt del bloque antes de editar código.
3. No inventar reglas legales, de privacidad, de tiempo ni de aislamiento: si falta algo, elegir la opción más conservadora (no perder datos, no exponer datos, no relajar seguridad), marcarla con `SUPUESTO:` y listar la `PREGUNTA ABIERTA` en el PR (10 §4.1, regla 7).
4. Escribir las pruebas exigidas antes o junto con el código; cada CA de RF con prueba nombrada (TST-090).
5. Nunca modificar `docs/normative/**` dentro de un PR de código: proponer el cambio en "Cambios a docs propuestos".
6. No desplegar a producción ni usar datos personales reales sin los gates de 10 §5.

## 3. Restricción tecnológica (README D1–D10, D16, D23; ADR-001…022)

Backend: .NET 10 / ASP.NET Core / C#, monolito modular (05 §3), EF Core, **Azure SQL Database General Purpose** con redundancia de zona (D23; nada que dependa de Hyperscale o de réplicas de lectura en el MVP), outbox en SQL y Hangfire (ADR-011, ADR-012), identidad propia ASP.NET Core Identity + OpenIddict (D16). Web: React + TypeScript (shadcn/ui). Móvil: Expo + React Native Paper. Cliente de API generado desde OpenAPI (ADR-017). Mapas: MapLibre + PMTiles propio (ADR-022). **Prohibido sin ADR:** microservicios, Kubernetes, broker de mensajes, MediatR, MassTransit, AutoMapper, FluentAssertions, Polly directo (10 §4.1, regla 4).

## 4. Invariantes que nunca se debilitan (v0.4)

1. **Multi-tenant:** toda tabla con `TenantId` bajo Row-Level Security con `SESSION_CONTEXT` + filtros de EF; el contexto se fija por request y en cada job (06 §4, ADR-002). Autorización en backend + RLS; la UI nunca es barrera.
2. **Append-only:** marcajes, correcciones, convenios, cadena de hashes y auditoría no se actualizan ni se borran; el usuario de la app tiene `DENY UPDATE/DELETE` (06 §5). Una corrección es un evento nuevo; **el original nunca se toca**.
3. **Correcciones (D14):** sin aceptación tácita; si el trabajador no acepta, queda "en disputa".
4. **Nunca descartar un marcaje real (D18):** una verificación fallida deja el marcaje "en revisión"; solo se rechaza por fallas criptográficas o de identidad. Nunca crear marcajes automáticos.
5. **Idempotencia (RN-023):** clave única `(TenantId, ClientPunchId)`; un reintento devuelve el original solo si coinciden trabajador, dispositivo y `EnvelopeSha256`; si no, `ClientPunchIdConflict` sin datos ajenos.
6. **Hora offline (RN-007):** implementar literalmente el pseudocódigo y la tabla de decisión; `MonotonicEstimate` solo con `HasUsableAnchor`; `timeBound.notBefore = null` sin ancla utilizable; guardar `ClaimedTimeJcs` antes de calcular (D50). Ninguna estimación se presenta como hora certificada.
7. **Integridad:** cadena SHA-256 por trabajador sobre JCS (formato `jornada-ledger/v1`, congelado), raíz Merkle diaria por razón social y anclaje en Blob WORM (ADR-003, D13); la verificación independiente (`jornada-verify`) debe seguir pasando.
8. **Parámetros legales versionados:** jornada máxima, topes de horas extra, vacaciones y festivos salen de `RegulatoryParameterSet` con vigencia (01 §5); **nunca** en el código.
9. **Tiempo:** UTC en BD, NodaTime y zonas IANA; prohibido `DateTime.Now`/`UtcNow` (usar `TimeProvider`/NodaTime) (ADR-015).
10. **Privacidad:** sin datos personales en logs, telemetría, eventos de integración, push ni correo (D22, D26); datos en reposo solo en México, con la única excepción de correo (D12, D42); selfie solo como evidencia en el MVP (D11); antes de suprimir, `IsHeld()` (legal hold, D28).
11. **Errores y contrato:** RFC 9457 Problem Details; `openapi/v1.json` generado y sin cambios incompatibles (`oasdiff`); cada operación con `x-rf`, `x-sec` y `x-roles` (07 §7).
12. **Secretos:** solo en Key Vault; nunca en el repo, en logs ni en respuestas de la API.

## 5. Artefactos por bloque

Código, migraciones expand/contract, pruebas exigidas, evidencia de ejecución, OpenAPI y cliente regenerado cuando aplique, documentación técnica del módulo, `SUPUESTO`/`PREGUNTA ABIERTA` y PR en Draft con el formato de `AI-11`.

## 6. Definition of Done

La de cada bloque en 10 §3 y la lista de 10 §4.2 (sección 8): CA y TST verdes en CI, build sin warnings, cobertura RLS, suite de aislamiento, sin datos personales en logs (TST-076), accesibilidad si hay UI, y PR Draft completo; la revisión de seguridad por agentes (D52) no se verifica en el borrador sino en el gate G2b de 10 §5.1, tras marcar el PR como Ready. Ningún bloque se da por terminado con cobertura **documental** (11 §5.2.1).

## 7. Entrega y ramas

Trunk-based sobre `main` (10 §1): rama `blk/<fase>-<###>-<slug>`, commits `feat(BLK-F1-013): …`, **PR en Draft**; el dueño decide cuándo marcar listo y fusionar. Nunca auto-merge, push directo a `main` ni force-push de ramas compartidas.

## 8. Ambigüedad y severidad

`BLOCKER`: seguridad, aislamiento entre tenants, integridad probatoria, privacidad o una regla legal. `MAJOR`: cambio reversible de experiencia u operación (requiere ADR o fila `D##`). `MINOR`: convención.

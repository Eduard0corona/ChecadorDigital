# Changelog del paquete normativo

El detalle de cada hallazgo y dónde se corrigió está en `README.md` §5 (registro global de discrepancias y respuesta a auditorías).

## v0.4 — 2026-11-13

Atiende la auditoría comparativa de la v0.3 (V3-01…V3-08).

- Hora offline: predicado único `HasUsableAnchor` y tabla de decisión en RN-007 (03), 05 §6.5, 07 §4.7 y el prompt de ejemplo de BLK-F1-013; `timeBound.notBefore` solo con ancla utilizable; en línea, `notBefore = notAfter` = recepción.
- Bloque de tiempo reclamado guardado en JCS canónico con su hash (D50).
- ADR-018: pérdida permanente de la región separada en recuperación probatoria (RPO condicional) y operativa (sin garantía).
- RPO 0 solo para lo confirmado por el servidor; colas locales con mejor esfuerzo.
- Copia de custodia con contratos `PushToCustomerStorage` y `CustomerPull` (D51).
- Versiones: prompts y fixtures usan `{{DOCS_TAG}}`; linter `tools/check_doc_version.py`.
- Clasificación jurídica de destinos (D47) marcada como hipótesis pendiente de dictamen.
- Corregido texto viejo que contradecía correcciones anteriores (prompt de ejemplo de BLK-F1-013, TST-055, RF-MAR-005 CA1).
- Primera publicación en el repo `ChecadorDigital` con estructura de paquete normativo (`AI-00`, `AI-01`, `AI-11`, manifiesto, checksums y `tools/validate_contracts.py`).

### Cambios posteriores a la publicación de v0.4

- 2026-11-17 — **D52:** se elimina CodeQL; la revisión de seguridad del código la hacen el dueño y los agentes de IA (`claude-code-review.yml`). La revisión por agentes corre solo en PR marcados como listos, no en borradores, y su check `claude-review` es obligatorio en `main` y termina en rojo en los borradores; el dueño aprueba el gate G2b de 10 §5.1. Sin escáner de licencias en CI, y se decide crear una revisión por IA de cambios de licencia con búsqueda de alternativas (aún no existe): se revisan por dependencia en el PR (05 §3.4.1, nueva lista; 05 §18.4, RT-12, 10 BLK-F0-001, 11 TST-109 y ADR-016 ajustados; `tools/check_banned_packages.py` con su nombre real en 10). El dueño acepta el hueco de cobertura (PR de Dependabot, de forks y los que modifican el workflow). Actualiza README §1.3 (fila D52) y §4.2 (pregunta 11, resuelta), AI-01 §6 (la revisión por agentes se verifica en el gate G2b), 05 §17/§18.4, 08 (§ CI y SEC-050), 10 (BLK-F0-001, lista de terminado y §5.1 con el gate G2b), 11 (TST-109, §5), 12 (regenerada) y ADR-016.
- 2026-11-18 — **D52, revisión de licencias por IA:** se aprueba el diseño del workflow semanal `license-watch.yml` (por crear; 05 §3.4.1): compara la licencia de la versión en uso con la última publicada (también menores y parches), el agente de IA interviene solo si hay cambio y busca alternativas verificadas por el script, y la salida es un *issue*. `license-watch.yml` se implementa dentro de BLK-F0-009 (sin bloque nuevo) y la alerta del umbral de QuestPDF es un criterio de salida del piloto hacia GA. Actualiza 05 (§3.4.1 con las fuentes de versión que lee el script, §18.4 con su fila de workflow, RT-12, A-07), 10 (BLK-F0-001, BLK-F0-009, §2.5), 11 (TST-109), ADR-016, README (fila D52), `registro-de-aprobaciones.md` y la matriz 12.
- 2026-11-19 — **D52, `license-watch.yml` implementado:** el workflow semanal de revisión de licencias por IA y su script (`tools/license_watch.py`, con pruebas) están en `main` (PR #13, BLK-F0-009). Se quita "por crear" de 05 (§3.4.1, §18.4, RT-12), ADR-016, README (fila D52) y 11 (TST-109), y 05 §3.4.1 documenta lo que el script hace: huella SHA-256 de las licencias `file:` de NuGet (en npm, `SEE LICENSE IN …` se compara solo por el texto), entradas aceptadas en `.github/license-watch.accepted.json` y el hecho de que el análisis por IA y la creación de issues no se han ejercitado en GitHub hasta su primera ejecución manual con `dry_run`. Matriz 12 regenerada.
- 2026-11-21 — **D53:** se descarta .NET Aspire. El entorno `local` se levanta con Docker Compose (`compose.yaml`: SQL Server 2022 + Azurite) y los hosts con `dotnet run`; desaparece `Jornada.AppHost` y `Jornada.ServiceDefaults` queda sin paquetes de Aspire. Motivo: `Aspire.Hosting.*` trae `Polly.Core` como transitiva y la regla 4 de 05 §3.4 solo admite Polly vía `Microsoft.Extensions.Http.Resilience`; el dueño prefirió quitar Aspire a abrir una excepción. Cambian 05 (§3.3, §3.4.1, §18.1), 10 (alcance de BLK-F0-003), 11 (ambientes) y ADR-001; el rango de decisiones vinculantes pasa a D1–D53.

- 2026-12-11 — **Plan alineado con D54–D63:** 10 §2.9 nueva con el orden de la resolución del 10-dic-2026 y las dependencias que se relajan (D60: BLK-F1-021 sin BLK-F1-011 salvo el push, BLK-F1-026 sin BLK-F1-023 salvo la selfie, BLK-F1-027 sin BLK-F1-014 salvo la caché de la app, núcleo de backend de BLK-F1-024 sin BLK-F1-012). BLK-F1-032: cierre parcial (D54), exportación asíncrona pendiente, `ExecutiveViewer` y el avance de conformidad fuera; BLK-F1-028 con API-Timesheets completa (DD-4); notas de D56 en BLK-F1-033, D61 en BLK-F1-015, D55 en BLK-F3-003 y D54 en BLK-F3-004. §2.9 da paso propio (7) a la parte web y de backend de BLK-F1-022, 024, 026 y 027. 07: `GET /timesheets` traza RF-COR-009 y NRM-016 (la parte de RF-REP-010 queda en el «Implementa» de BLK-F1-028) y `POST /exports/reports` describe el flujo asíncrono; se transcriben las exportaciones síncronas en CSV que ya están en `main` (BLK-F1-032): `GET /reports/{reportCode}/export` en API-Reports y `GET /team/today/export` en API-Team, sus filas de §2.3, `ReportTooLarge` también para ellas y `ReportOptionNotAvailable` en §1.3 (por RF-REP-012, el generador suma API-Team a BLK-F3-004). 10 §3.7 completa y 12 regenerados con `build_matrix.py`, sin ediciones a mano.

## v0.3 — 2026-11-13

Atiende la auditoría comparativa de la v0.2 (V2-01…V2-08): separación de custodia probatoria y recuperación operativa (D48), política de destinos por instrucción del responsable (D47, SEC-060), matriz ARCO de los cuatro derechos (08 §4.10), orden del gate F1 (BLK-F1-033 privacidad antes de BLK-F1-034), modelo de confianza de la hora offline, métricas de marcajes huérfanos, metadatos de decisión en los ADR y `registro-de-aprobaciones.md`.

## v0.2 — 2026-11-13

Atiende la auditoría de la v0.1 (A-01…A-13): excepción formal de correo (D42), idempotencia única (RN-023), ARCO y legal hold antes del piloto, tiempo offline como estimación, copia de custodia del cliente (D43), métricas de asistencia, limpieza de contradicciones, mapas (ADR-022), contrato OpenAPI, cobertura documental vs. implementada, estado de ADR y estrategia comercial 2027 (D44).

## v0.1 — 2026-11-12/13

Primera versión: marco normativo, visión y requisitos, reglas de negocio, reportes y métricas, arquitectura con 20 ADR, modelo de datos, API, privacidad y seguridad, UX, plan de implementación, estrategia de pruebas y matriz de trazabilidad; dos revisiones independientes de consistencia.

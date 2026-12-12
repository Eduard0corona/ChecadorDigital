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

- 2026-12-11 — **D54–D63 (resolución técnica consolidada del 10-dic-2026):** se registran las diez decisiones en README §1.3 y en `registro-de-aprobaciones.md`; quedan ratificadas cuando el dueño fusiona este PR. D54 cierre parcial de BLK-F1-032 y DD-1…DD-6; D55 `ExecutiveViewer` a BLK-F3-003; D56 ARCO, retención y retención legal; D57 importación CSV por la API; D58 correo y SMS; D59 `MissingPunchEscalatedV1`; D60 app en paralelo; D61 anclaje WORM; D62 licencias, SLA de seguridad y mutación; D63 confirmaciones operativas. README §4: pregunta 11 al abogado (H-001), pregunta 12 al dueño (H-009, D52) y preguntas 3 y 7 resueltas. El rango de decisiones vinculantes pasa a D1–D63. La alineación de 02, 03, 07, 10, 12 y los ADR va en PR aparte.
- 2026-12-12 — **Ajustes de la revisión del PR #333 (D54–D63):** el dueño aprueba técnicamente D54–D63, condicionado a sus observaciones. D54 incorpora el escenario de aceptación de RF-REP-012 CA1 (exportación asíncrona de 50,000 filas con notificación web; el CA no cambia) y los criterios de cierre de la exportación asíncrona; el CSV síncrono de hasta 10,000 líneas queda como medida provisional. BLK-F2-011 se adelanta con prioridad P0 (H-002) y el catálogo legal no acredita por sí solo el motor de horas extra. El dictamen de H-001 (RN-026, RN-027 y RN-071) sigue pendiente y es condición de liberación con datos reales (gate F1 → Piloto); el desarrollo y las pruebas sintéticas continúan. Gate de alineación normativa para los PR de código (10 §5.1). La fusión del PR es la ratificación técnica, con fecha efectiva aparte de la entrega del 11-dic-2026, y no sustituye la firma del registro, el dictamen, la aceptación contractual ni la autorización de gastos; se mantiene la gobernanza de fusión. #332 y #333 se coordinan (al fusionar uno, el otro trae `main`, regenera manifiesto y checksums y repite las validaciones) y el PR #48 sigue como dependencia de los procedimientos de retención. Cambian README (§1.3 y §4.1 pregunta 11), `registro-de-aprobaciones.md`, `decision-log.md` y 10 (BLK-F2-011, §5.1 y §5.3).

## v0.3 — 2026-11-13

Atiende la auditoría comparativa de la v0.2 (V2-01…V2-08): separación de custodia probatoria y recuperación operativa (D48), política de destinos por instrucción del responsable (D47, SEC-060), matriz ARCO de los cuatro derechos (08 §4.10), orden del gate F1 (BLK-F1-033 privacidad antes de BLK-F1-034), modelo de confianza de la hora offline, métricas de marcajes huérfanos, metadatos de decisión en los ADR y `registro-de-aprobaciones.md`.

## v0.2 — 2026-11-13

Atiende la auditoría de la v0.1 (A-01…A-13): excepción formal de correo (D42), idempotencia única (RN-023), ARCO y legal hold antes del piloto, tiempo offline como estimación, copia de custodia del cliente (D43), métricas de asistencia, limpieza de contradicciones, mapas (ADR-022), contrato OpenAPI, cobertura documental vs. implementada, estado de ADR y estrategia comercial 2027 (D44).

## v0.1 — 2026-11-12/13

Primera versión: marco normativo, visión y requisitos, reglas de negocio, reportes y métricas, arquitectura con 20 ADR, modelo de datos, API, privacidad y seguridad, UX, plan de implementación, estrategia de pruebas y matriz de trazabilidad; dos revisiones independientes de consistencia.

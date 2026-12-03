# Registro de aprobaciones del dueño del producto

> **Propósito (D49, auditoría v0.2 V2-07):** dejar constancia verificable de qué aprobó el dueño del producto, cuándo, por qué canal y con qué alcance, para no confundir las decisiones del dueño con propuestas del coordinador o de los agentes.
> **Canal de esta etapa:** sesiones de trabajo con el coordinador (Claude), mediante preguntas explícitas de opción múltiple que el dueño respondió. Las fechas están en hora de America/Mazatlán.
> **Estado del registro:** **pendiente de firma.** Hasta que el dueño lo firme (al final), estas decisiones cuentan como *aprobadas en sesión*, no como acta formal. Toda aprobación futura se agrega aquí antes de cambiar un ADR a *Aceptado*.

## 1. Decisiones aprobadas por el dueño

| Decisión | Fecha | Origen | Alcance aprobado (`approvedScope`) | Documentos/ADR afectados |
|---|---|---|---|---|
| D1 | 12-nov-2026 | Solicitud inicial del dueño ("un sistema que ofrezca a las empresas…") | SaaS para empresas en México | README, 02 |
| D2 | 12-nov-2026 | Preferencia declarada del dueño (programa en C#/.NET) | **Principio:** backend en .NET/C#. *No* incluye el estilo (monolito modular), que es propuesta del ADR-001 | ADR-001 (principio) |
| D3, D4 | 12-nov-2026 | Respuesta a la pregunta "Infra": *Azure + SQL Server* | **Principio:** Azure y SQL Server (Azure SQL Database). *No* incluye el mecanismo multi-tenant (RLS), que es propuesta del ADR-002 | ADR-002 (principio), ADR-009, ADR-019 |
| D5, D6 | 12-nov-2026 | Respuesta a la pregunta "Clientes": *Web React + app Expo* | Web en React; app móvil en React Native/Expo con marcaje sin conexión | ADR-005 (principio), ADR-017 (principio) |
| D8 | 12-nov-2026 | Respuesta a la pregunta "Verificación": *GPS + geocercas, Kiosco/QR, Selfie, Web* | Los cuatro métodos, configurables por empresa | ADR-006 (principio), ADR-007 |
| D10 | 12-nov-2026 | Respuesta a la pregunta "Formato": *Markdown listo para repo* | Documentación en Markdown con IDs y bloques | README |
| D11 | 13-nov-2026 | Respuesta: *Evidencia en MVP, 1:1 en Fase 2* | Selfie solo como evidencia en el MVP; verificación facial 1:1 en Fase 2 | ADR-007 |
| D12 | 13-nov-2026 | Respuesta: *Solo México* | Datos en reposo del SaaS solo en México; RTO alto aceptado ante caída de la región | ADR-018 |
| D13 | 13-nov-2026 | Respuesta: *Add-on premium en Fase 2* | Cadena de hashes + anclaje WORM en MVP; NOM-151 como add-on en Fase 2 | ADR-003 |
| D14 | 13-nov-2026 | Respuesta: *Se aplica, marcada en disputa* | Sin aceptación tácita de correcciones | 03, 02 |
| D22 | 13-nov-2026 | Respuesta: *Reposo en MX, tránsito mínimo fuera* | Push y SMS en tránsito con contenido mínimo (el correo queda en D42) | ADR-013 |
| D23 | 13-nov-2026 | Respuesta: *General Purpose y escalar* | Azure SQL General Purpose con redundancia de zona para el piloto | ADR-019 |
| D24 | 13-nov-2026 | Respuesta: *Yo + agentes de IA* | Un desarrollador dirigiendo agentes | 10 |
| D42 | 13-nov-2026 | Respuesta a la auditoría v0.1, A-01: *Excepción formal para correo* | ACS Email en EE. UU. como única excepción de residencia, con metadatos declarados | ADR-013, ADR-018, 08 |
| D43 | 13-nov-2026 | Respuesta a la auditoría v0.1, A-06: *Copia en almacenamiento del cliente* | Copia de custodia cifrada y verificable antes de GA; riesgo residual en contrato | ADR-018, 05, 10 |
| D44 | 13-nov-2026 | Respuesta a la auditoría v0.1, A-13: *Mantener y reevaluar en dic.* | Calendario actual; segmentos como hipótesis comercial; punto de control STPS | 10 |
| D47 | 13-nov-2026 | Respuesta a la auditoría v0.2, V2-06: *Donde instruya el cliente* | Destino de custodia en cualquier región por instrucción verificable del responsable, con controles | ADR-018, 05, 06, 07, 08 |
| D48 | 13-nov-2026 | Respuesta a la auditoría v0.2, V2-01: *Evidencia + datos para leerla* | `CustodyEvidenceRecovery` sí; DR operativo sin RPO/RTO garantizado ante pérdida permanente | ADR-018, 05, 10, 11 |
| D51 | 13-nov-2026 | Respuesta a la auditoría v0.3, V3-06: *Mantener con contrato propio* | Descarga programada (`CustomerPull`) con estados, caducidad y sin RPO probatorio hasta descarga y acuse | ADR-018, 05, 06, 07, 10, 11 |
| D52 | 17-nov-2026 | Instrucción directa del dueño en sesión: "No ocupamos CodeQL… todos los reviews de seguridad del código los haremos nosotros con los agentes" | Sin CodeQL; la revisión de seguridad del código la hacen el dueño y los agentes de IA (revisión por áreas en los PR marcados como listos —no en borradores—, `claude-code-review.yml`; no corre en PR de Dependabot, de forks ni en los que modifican el workflow); se mantienen SCA, *secret scanning*, Trivy, PSRule, ZAP y MobSF. Riesgo residual aceptado: sin SAST determinista. El mismo día el dueño **aceptó el hueco** de cobertura (sin revisión por agentes en PR de Dependabot, de forks ni en los que modifican el workflow; respuesta "Aceptamos el hueco" a la pregunta 11 de README §4.2). También confirmó el texto del riesgo residual de D52 ("Confirmo el texto del riesgo residual de D52") y precisó que los PR en borrador no se revisan hasta marcarlos como Ready. Además decidió **exigir el check `claude-review` obligatorio en `main`** para que un PR listo no se fusione antes de que termine la revisión; la regla de protección de rama la configura el dueño en GitHub (pendiente). También aprobó que en los borradores el check `claude-review` termine en rojo ("sí, aplica lo de rojo en borradores") y el gate **G2b** de 10 §5.1 (tras G2 el dueño marca Ready; `claude-review` verde sin `BLOCKER`; correcciones del agente con máx. 2 rondas; si la revisión no corre decide el dueño en G4): respuesta "Lo apruebo tal cual". El dueño decidió además que las licencias se revisen por dependencia en el PR, sin escáner en CI, y pidió el PR de documentación con la lista de licencias de 05 §3.4.1 ("Sí, prepara el PR de documentación"); la lista es propuesta del coordinador y revisable. Sobre los cambios de licencia en dependencias ya aceptadas (p. ej. en PR de Dependabot), decidió el 18-nov-2026: "Hay que crear una revisión por IA cuando las licencias dejen de ser gratuitas, para que busque alternativas"; esa revisión no existía entonces y se implementó después (PR #13, `license-watch.yml`). El mismo día aprobó su diseño ("Acuerdo con las recomendaciones, prepara el PR de documentación"): workflow semanal `license-watch.yml` que compara la licencia de la versión en uso con la última publicada, incluye versiones menores y de parche, excluye dependencias transitivas y abre un *issue* por hallazgo; las dos preguntas abiertas del PR (bloque de `license-watch.yml` y alerta de QuestPDF) las resolvió el coordinador por autorización expresa del dueño ("Las preguntas abiertas, respondelas tú. Te autorizo que lo hagas"): `license-watch.yml` va en BLK-F0-009, sin bloque nuevo, y la alerta de QuestPDF es un criterio de salida del piloto hacia GA (10 §2.5); ambas son revisables por el dueño | README, AI-01, 05, 08, 10, 11, 12, ADR-016 |
| D53 | 21-nov-2026 | Instrucción directa del dueño en sesión: ante el conflicto entre los paquetes `Aspire.Hosting.*` (traen `Polly.Core`) y la regla 4 de 05 §3.4, eligió la opción "C. Descartar Aspire" (frente a una excepción acotada o a ampliar la regla) | Sin .NET Aspire ni `Jornada.AppHost`; desarrollo local con Docker Compose (SQL Server 2022 + Azurite) y `dotnet run` | README, 05, 10, 11, ADR-001 |

## 2. Decisiones del coordinador (no aprobadas por el dueño todavía)

D7 (cliente de API generado desde OpenAPI), D9 (idioma: documentación en español, código en inglés), D15–D21, D25–D41, D45, D46, D49 y D50. Son la mejor propuesta vigente y se siguen, pero pueden reabrirse. Para aprobarlas, el dueño agrega una fila a la tabla 1 con su alcance.

## 3. Mecanismos técnicos propuestos (ADR en estado *Propuesto*)

Los ADR cuyo **principio** está aprobado pero cuyo **mecanismo** no (p. ej. ADR-001 monolito modular, ADR-002 RLS con `SESSION_CONTEXT`) quedan *Propuesto* con el campo "principio aprobado". Cuando el dueño acepte un mecanismo, se registra aquí y el ADR pasa a *Aceptado* con `acceptedAt` y `approvalRef`.

| Mecanismo | Fecha | Origen | Alcance aprobado (`approvedScope`) | Documentos afectados |
|---|---|---|---|---|
| Firma de módulo en los procedimientos de `retention` | 29-nov-2026 | Respuesta del dueño en sesión a la contradicción entre 05 §4.4 y 06 §8 señalada por la revisión de BLK-F0-004 (#47). Eligió «Firma de módulo» frente a «Permisos directos al rol» y «Procedimientos de `dbo`» | Cada procedimiento de `retention` se firma con un certificado cuyo usuario recibe solo el DML de ese procedimiento. `jornada_retention_role` recibe `EXECUTE` y ningún DML directo fuera de las tablas Suppressible. Sin `EXECUTE AS OWNER` | 05 §4.4, 06 §5.1, 06 §8 |

## 4. Firma

| Dueño del producto | Fecha | Firma |
|---|---|---|
| | | |

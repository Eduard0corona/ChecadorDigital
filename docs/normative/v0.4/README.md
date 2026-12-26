# Control de Jornada — Documentación del sistema

> **Nombre provisional del producto:** "Control de Jornada" (codename de código: `Jornada`).
> **Estado:** **v0.4** — atiende las auditorías de la v0.1, v0.2 y v0.3 (§5). Apta para **iniciar F0**. **No** es especificación jurídicamente definitiva ni autoriza el piloto: antes faltan el dictamen laboral y de protección de datos (§4.1), la firma de `registro-de-aprobaciones.md` y el DPA y el aviso reales. No existe todavía una etiqueta git de documentación: la crea y aprueba el dueño después de esa revisión, y los prompts la referencian como `{{DOCS_TAG}}`.
> **Fecha de corte de la investigación legal:** 13 de noviembre de 2026 (las disposiciones generales de la STPS aún no se publican; se esperan en la primera quincena de diciembre, sin fecha oficial).

Este directorio contiene la documentación necesaria para construir un SaaS multi-empresa (B2B) que permita a empleadores en México cumplir con la obligación de **registro electrónico de la jornada laboral** (art. 132, fr. XXXIV de la Ley Federal del Trabajo, exigible a partir del 1 de enero de 2027), y que además resuelva la gestión diaria de asistencia: avisos de retardo, permisos para llegar tarde con autorización, vacaciones, ausencias, horas extra, reportes y métricas.

---

## 1. Contexto para cualquier agente o persona que lea estos documentos

### 1.1 El problema

- La reforma a la LFT publicada en el DOF el 1 de mayo de 2026 (reducción gradual de jornada de 48 a 40 horas para 2030) adicionó la fracción XXXIV al art. 132: el patrón debe **registrar electrónicamente la jornada de cada persona trabajadora, con hora de inicio y de finalización, y entregarlo a la autoridad cuando lo requiera**.
- El registro **hace prueba plena** si se acredita que fue **acordado** entre trabajador y empleador → el sistema debe generar evidencia de ese acuerdo y de la integridad de los registros.
- Multa por incumplimiento: 250 a 5,000 UMA (art. 994, fr. IV Bis).
- La STPS debe emitir **disposiciones de carácter general** (ámbito de aplicación, excepciones). Al 12-nov-2026 **no se han publicado**. Declaraciones de la STPS: no se impondrá tecnología única; adopción gradual priorizando grandes y medianas empresas; flexibilidad para micro y pequeñas. **El sistema debe ser configurable para adaptarse cuando salgan esas reglas.**
- Calendario de jornada máxima semanal: 2026: 48 h · 2027: 46 h · 2028: 44 h · 2029: 42 h · 2030: 40 h.

### 1.2 La propuesta de valor

1. **Cumplimiento verificable**: registros inmutables, con trazabilidad de correcciones aceptadas por el trabajador, exportables para la autoridad.
2. **Todas las modalidades de trabajo**: presencial, remoto (teletrabajo), híbrido y **viajero/campo** (personas que pasan poco tiempo en la oficina).
3. **Gestión de incidencias**: avisos de retardo, permisos para llegar tarde (con autorización), vacaciones, ausencias, horas extra.
4. **Reportes y métricas** por día, semana, mes y año.

### 1.3 Decisiones tomadas

> **Cómo leer esta sección:** las decisiones **confirmadas por el dueño del producto** (D1–D6, D8, D10–D14, D22–D24, D42–D44, D47–D48, D51–D63; registro en `registro-de-aprobaciones.md`, pendiente de firma) no se reabren sin un ADR nuevo. Las **tomadas por el coordinador** (D7, D9, D15–D21, D25–D41, D45–D46, D49–D50) son provisionales y revisables, igual que los ADR en estado *Propuesto* (D46). Si un documento contradice esta sección, el documento está mal.

| # | Decisión | Valor |
|---|----------|-------|
| D1 | Modelo de negocio | SaaS multi-tenant B2B para empleadores en México |
| D2 | Backend | .NET (versión LTS vigente: .NET 10), ASP.NET Core, C# |
| D3 | Base de datos | **SQL Server — Azure SQL Database** |
| D4 | Nube | **Microsoft Azure**, preferentemente región **Mexico Central** (validar disponibilidad de cada servicio) |
| D5 | Web (jefes, RH, administración) | **React + TypeScript** |
| D6 | App móvil (trabajadores) | **React Native con Expo + TypeScript**; checar **sin conexión** con sincronización posterior |
| D7 | Cliente de API compartido | Generado desde OpenAPI, usado por web y móvil |
| D8 | Métodos de verificación del MVP (todos configurables por empresa/centro/grupo) | **GPS + geocercas** (ubicación solo al checar, sin rastreo continuo) · **Kiosco / QR rotativo** en oficina · **Selfie** (MVP: evidencia; verificación facial 1:1 en Fase 2 — ver D11) · **Checar desde la web** (opcionalmente restringido por IP/red corporativa) |
| D9 | Idioma | Documentación en **español**; identificadores de código en **inglés** (ver glosario en `02-vision-y-requisitos.md`) |
| D10 | Formato | Markdown en repo, requisitos con IDs trazables, implementación por bloques |

#### Decisiones posteriores a la ola 1 (13-nov-2026)

Confirmadas por el dueño del producto:

| # | Decisión | Valor |
|---|----------|-------|
| D11 | Selfie / biometría | **MVP: la selfie se guarda solo como evidencia** (sin comparación automática), con revisión humana cuando hay señales de riesgo. **Fase 2: verificación facial 1:1 con liveness** (Azure AI Face requiere aprobación de Acceso Limitado; iniciar solicitud). Esto **ajusta D8**: en el MVP la selfie es evidencia, no verificación biométrica automática. |
| D12 | Residencia de datos y recuperación ante desastres | **Solo México**: todo en Azure Mexico Central con redundancia entre zonas (ZRS/zone-redundant). Sin réplica fuera de México. Se acepta un RTO alto ante la caída de la región completa; documentar RPO/RTO. Ningún servicio que guarde datos personales fuera de México. *(Excepción única: correo, D42. Custodia ante pérdida de región: D43.)* |
| D13 | Integridad / NOM-151 | **MVP: cadena de hashes propia + anclaje diario en almacenamiento inmutable (Blob WORM)**. **Fase 2: constancia NOM-151 diaria por empresa como add-on premium** con un PSC acreditado. |
| D14 | Correcciones no aceptadas por el trabajador | **No hay aceptación tácita.** RH puede aplicar la corrección, pero queda marcada como **"no aceptada / en disputa"** en reportes y exportaciones; el original nunca se borra. |

Tomadas por el coordinador con base en la convergencia de los documentos de la ola 1 (revisables):

| # | Decisión | Valor |
|---|----------|-------|
| D15 | Convenio de registro no aceptado | **No bloquea el marcaje** (la obligación de registrar existe igual); el trabajador aparece "sin convenio aceptado", con alertas a RH. |
| D16 | Identidad | **Proveedor de identidad propio** (ASP.NET Core Identity + OpenIddict) alojado en Mexico Central, por D12 (Entra External ID no garantiza residencia en México). SSO empresarial OIDC/SAML (federación) en Fase 2. |
| D17 | Retención | Configurable por empresa; **por defecto 5 años después de la baja**; mínimo permitido: lo que exige la LFT (art. 804). |
| D18 | Falla de verificación | El marcaje **se registra "en revisión"** (no se rechaza) y cuenta provisionalmente; solo se rechaza por fallas criptográficas o de integridad. |
| D19 | Regímenes especiales (hogar, campo, autotransporte, plataformas) | Fuera del MVP como lógica específica; se cubren con políticas configurables y una bandera de "trabajador exceptuado" para cuando la STPS defina exenciones. |
| D20 | Secuencia de entrega | Primero un **"MVP núcleo de cumplimiento"** (marcaje, verificación GPS/QR/web/selfie-evidencia, correcciones con aceptación, exportación para la autoridad, reportes básicos); después incidencias, vacaciones, ausencias y horas extra completas. Ver 02 §6.1 y 10. |
| D21 | Resumen periódico | Confirmación semanal del resumen de jornada por el trabajador **activada por defecto** (configurable), como refuerzo del "registro acordado". |

#### Decisiones posteriores a la ola 2 (13-nov-2026)

Confirmadas por el dueño del producto:

| # | Decisión | Valor |
|---|----------|-------|
| D22 | Interpretación de "Solo México" (D12) | **Datos en reposo solo en México.** Servicios que solo transportan mensajes (push vía APNs/FCM, SMS) pueden estar fuera de México **con contenido mínimo**. *(El correo no es solo tránsito: ACS guarda metadatos en EE. UU.; se rige por la excepción D42.)* Contenido mínimo = sin nombres de personas ni detalles de jornada; el detalle se consulta en la app tras iniciar sesión. Se declara en el aviso de privacidad. |
| D23 | Nivel de base de datos | **Azure SQL Database General Purpose (vCore) con redundancia de zona** para el piloto; migrar a Hyperscale cuando la carga lo requiera. El MVP no debe depender de capacidades exclusivas de Hyperscale/Business Critical (p. ej. réplicas de lectura): los reportes se sirven de agregados precalculados. Sustituye lo que diga ADR-010. |
| D24 | Equipo de implementación | **Un desarrollador (el dueño) dirigiendo agentes de IA** por bloques pequeños, secuenciales y verificables, con gates de revisión; sin suponer trabajo paralelo de varios humanos. |

Tomadas por el coordinador para conciliar contradicciones de la ola 2 (revisables):

| # | Decisión | Valor |
|---|----------|-------|
| D25 | Ventana offline | **72 horas por defecto**, configurable por empresa hasta un máximo de **7 días**. Marcajes que llegan fuera de la ventana: se aceptan como "en revisión" con señal de riesgo (no se descartan). |
| D26 | Contenido de notificaciones | Push y correo **genéricos** (p. ej. "Tienes un aviso nuevo de tu equipo"); nombre, hora y motivo solo dentro de la app. Ajusta RF-INC-003 CA1 y similares. |
| D27 | Fotos de evidencia (selfie MVP) | Retención por defecto **90 días** (configurable 30–180), salvo que estén ligadas a una disputa o retención por litigio. Quien no quiera tomarse la foto puede pedir **método alternativo sin justificar**; RH lo asigna. |
| D28 | Retención por litigio (legal hold) | **En el MVP**: RH/legal puede congelar la supresión de los registros de un trabajador o periodo. |
| D29 | Objeción al resumen semanal | Genera **un solo caso para RH** con los días objetados; RH lo resuelve mediante correcciones (que el trabajador acepta o rechaza, D14). |
| D30 | Nota del trabajador sobre un marcaje | **Permitida**; se guarda como anotación ligada al marcaje, sin modificarlo. |
| D31 | Jefes en móvil | Bandeja de aprobaciones y "mi equipo hoy" en móvil; **mapas y fotos de evidencia solo en web** en el MVP. |
| D32 | Respaldo fuera de Azure | ~~No en el MVP. Fase 2: exportación programada y cifrada por empresa a su propio almacenamiento.~~ **Sustituida por D43** (disponible antes de GA). |

#### Decisiones posteriores a la ola 3 (13-nov-2026) — tomadas por el coordinador para conciliar (revisables)

| # | Decisión | Valor |
|---|----------|-------|
| D33 | Subida de la selfie-evidencia | **A través de la API** (como define 05), no con URL SAS directa del cliente. |
| D34 | Coordenadas GPS | Las coordenadas precisas se eliminan a los **90 días** (igual que las fotos, D27), salvo disputa o legal hold; se conservan el resultado de verificación (dentro/fuera de geocerca, centro) y la distancia redondeada a 100 m. |
| D35 | Evidencia que nunca llega | Se agrega la señal de riesgo `EvidenceNotReceived` (severidad media). El **catálogo canónico de señales de riesgo es el de 06**; 02 y 08 usan esos nombres. |
| D36 | Menores de edad | No se guarda la fecha de nacimiento; se guardan las fechas en que la persona cumple 16 y 18 años (suficiente para las reglas de menores). |
| D37 | Resumen semanal (D21/D29) | Se genera dentro de las **24 h posteriores al cierre de la semana laboral**; el trabajador tiene **5 días naturales** para confirmar u objetar; la objeción crea **un solo caso** para RH. Alinea RN-169, RF-COR-009, 05 y 09. |
| D38 | Equipos | Un trabajador puede pertenecer a **varios equipos**, pero tiene **un solo jefe directo** vigente a la vez (con historial). |
| D39 | Enlaces de descarga de exportaciones | Caducan en **≤ 24 h** (SEC-054); se pueden regenerar bajo demanda mientras el archivo exista. |
| D40 | Rol de dirección | Se crea el rol **`ExecutiveViewer`**: solo métricas agregadas, con mínimo de 5 personas por celda (10 si involucra salud). |
| D41 | Ausentismo | Se reportan **dos métricas**: ausentismo total (incluye permisos justificados e incapacidades) y ausentismo no justificado; el tablero muestra ambas. |

#### Decisiones posteriores a la auditoría independiente de la v0.1 (13-nov-2026)

Confirmadas por el dueño del producto:

| # | Decisión | Valor |
|---|----------|-------|
| D42 | Excepción de residencia para correo (auditoría A-01) | **Única excepción a D12/D22.** El correo transaccional usa Azure Communication Services Email con *Data Location* **United States** (México no es una ubicación disponible). Allá quedan **en reposo**: el remitente/dominio (`MailFrom`) hasta que se elimine, las **direcciones de destinatarios con rebote duro** (temporalmente, para antiabuso) y datos de diagnóstico del servicio. El cuerpo es genérico (D26); los registros de entrega van a Log Analytics de Mexico Central; **no se usa el system topic global de Event Grid** para eventos de correo. Microsoft queda documentado como **subencargado**, y la remisión se declara en el aviso de privacidad y en el DPA (08 §4.8). Push y SMS siguen como tránsito con contenido mínimo (D22). |
| D43 | Copia de custodia en almacenamiento del cliente (auditoría A-06) | Sustituye a D32. **Exportación periódica, cifrada y verificable** (registros, correcciones, convenios, cadena de hashes, raíces Merkle y recibos de anclaje, verificable con `jornada-verify`) al almacenamiento que designe cada empresa (Blob/S3 compatible por URL con permisos de solo escritura, o descarga programada). **Disponible antes de GA**, y obligatorio ofrecerla a todo cliente productivo. El contrato declara el riesgo residual de pérdida permanente de la región. RPO/RTO diferenciados para falla de zona, caída regional temporal y pérdida permanente (05 §19). *(Alcance y destinos precisados por D47 y D48, auditoría v0.2.)* |
| D44 | Estrategia comercial 2027 (auditoría A-13) | Se mantiene el calendario (piloto ~mayo, GA ~agosto 2027). Segmentos de entrada: empresas que, según la gradualidad anunciada por la STPS, tendrían más tiempo (pymes) — **hipótesis comercial**: al 13-nov-2026 no hay excepción ni plazo oficial publicado para pymes, así que no se vende como plazo legal, y empresas que quieran adelantarse con un piloto. Los clientes tempranos documentan su método transitorio (reloj checador o registro actual) hasta migrar. **Punto de control obligatorio cuando la STPS publique sus disposiciones** (se esperan en la primera quincena de diciembre de 2026): revisar alcance, segmentos y calendario (10 §2.8). |

Tomadas por el coordinador al atender la auditoría (revisables):

| # | Decisión | Valor |
|---|----------|-------|
| D45 | Mapas (auditoría A-09) | **MapLibre GL JS + teselas vectoriales PMTiles autohospedadas** (mapa base OpenStreetMap, con atribución ODbL) en Blob Storage de Mexico Central; sin proveedores de teselas externos, así las URL de teselas no revelan ubicaciones de marcajes a terceros. La CSP limita las conexiones del mapa al origen propio. Ubicar un centro de trabajo: pin manual o coordenadas pegadas en el MVP; geocodificación de direcciones en Fase 2 (solo direcciones de centros, nunca datos de trabajadores). ADR-022. |
| D46 | Estado de los ADR (auditoría A-12, precisado por la auditoría v0.2 V2-07) | Cada ADR distingue el **principio** que aprueba el dueño (p. ej. ".NET", "Azure SQL multi-tenant") del **mecanismo técnico** que propone el ADR (p. ej. "monolito modular", "RLS con `SESSION_CONTEXT`"). Un ADR es **Aceptado** solo si el dueño aprobó el mecanismo (no basta el principio); si solo está aprobado el principio, queda **Propuesto** con "principio aprobado: Dxx". Cada ADR lleva los campos `decisionOwner`, `decisionId`, `approvedScope`, `acceptedAt` y `approvalRef`, que apunta a `registro-de-aprobaciones.md`. Los *Propuesto* se siguen en la implementación, pero pueden reabrirse sin ADR nuevo. |

#### Decisiones posteriores a la auditoría comparativa de la v0.2 (13-nov-2026)

Confirmadas por el dueño del producto (registro en `registro-de-aprobaciones.md`):

| # | Decisión | Valor |
|---|----------|-------|
| D47 | Destinos de la copia de custodia (auditoría V2-06) | **Donde instruya el cliente**, en cualquier región. Se clasifica —**como hipótesis jurídica pendiente de dictamen**, §4.1 pregunta 8— como **entrega al responsable conforme a su instrucción**: Jornada, como encargado, devuelve datos al empleador o los envía al destino que este designa; no es una transferencia de Jornada a un tercero ni una excepción a D12, que rige el almacenamiento propio del SaaS. Requisitos: (1) **instrucción verificable**: la configura un `TenantAdmin` con MFA y reautenticación, que acepta un texto versionado identificando proveedor, región declarada y responsabilidad del empleador; queda registrada en `CustodyExportTarget` y en `AuditEntry`; (2) el **DPA** y la plantilla de aviso del cliente contemplan la entrega; (3) **México se sugiere por defecto**; (4) **controles técnicos** de 08 §4.11 (SEC-060) (anti-SSRF y DNS rebinding, solo HTTPS, sin redirecciones, cifrado con la llave del cliente antes del envío, secretos en Key Vault sin devolverse nunca, cambio de destino con reautenticación, aviso a todos los `TenantAdmin` y 24 h de enfriamiento). |
| D48 | Alcance de la copia de custodia frente a la recuperación ante desastres (auditoría V2-01) | Se separan dos capacidades. **`CustodyEvidenceRecovery`** (lo que sí se promete): la evidencia laboral y los datos maestros necesarios para interpretarla (05 §19.4). **`OperationalDisasterRecovery`** ante pérdida permanente de Mexico Central: **sin RPO ni RTO garantizados para la plataforma**, porque no son recuperables desde la copia cuentas y credenciales, roles, dispositivos y llaves, kioscos, integraciones ni configuración de notificaciones. **RPO probatorio** = antigüedad del **último envío completado** (checksum confirmado por el destino) y **verificado** (el cliente corre `jornada-verify` y registra el acuse; al menos trimestral). Cada tenant tiene un **estado de custodia** (`NotConfigured`, `Configured`, `Verified`, `Failing`, `Declined`); para pasar a productivo el cliente debe configurarla o **renunciar por escrito** (`Declined`, con acuse firmado en la app). |

Tomada por el coordinador (revisable):

| # | Decisión | Valor |
|---|----------|-------|
| D49 | Registro verificable de aprobaciones (auditoría V2-07) | Las decisiones del dueño se registran en `registro-de-aprobaciones.md` con fecha, canal, alcance aprobado y documentos afectados. Las aprobaciones de esta etapa se dieron en sesiones de trabajo con el coordinador (respuestas a preguntas explícitas). **Firma del dueño pendiente**: hasta firmar el registro, D42–D44 y D47–D48 se tratan como aprobadas en sesión, no como acta formal. |

#### Decisiones posteriores a la auditoría comparativa de la v0.3 (13-nov-2026)

Confirmada por el dueño del producto:

| # | Decisión | Valor |
|---|----------|-------|
| D51 | Descarga programada de la copia de custodia (auditoría V3-06) | **Se mantiene, con contrato propio** (`CustomerPull`), para empresas sin almacenamiento en la nube: estados `Ready` → `Downloaded` → `CustomerAcknowledged` → `Verified`, con caducidad del archivo. Mientras no haya descarga **y** acuse del cliente, **no se reporta RPO probatorio** para ese tenant. El envío a almacenamiento del cliente queda como contrato separado (`PushToCustomerStorage`). |
| D52 | Revisión de seguridad del código: agentes de IA, sin CodeQL | **No se usa CodeQL** (ni otro SAST de plataforma) **ni la revisión de dependencias de GitHub** (requiere GitHub Code Security, que una cuenta personal no ofrece): las licencias se revisan por dependencia en el PR (nueva o con cambio de versión mayor), contra la lista de 05 §3.4.1; y una revisión semanal por IA (`license-watch.yml`, diseño aprobado el 18-nov-2026 en 05 §3.4.1; en `main` y ejercitado en GitHub: simulacro con `dry_run` y ejecuciones programadas que crean y no duplican issues, 05 §3.4.1) detecta cuándo una dependencia deja de ser gratuita y busca alternativas; no hay escáner de licencias en CI. La revisión de seguridad del código (SAST de SEC-050) la hacen **los agentes de IA junto con el dueño**: en los PR de ramas de este repositorio **una vez marcados como listos (Ready)** y en cada push posterior, `claude-code-review.yml` corre seis revisores en paralelo, uno por área del diff, contra las invariantes de AI-01 §4 y con la severidad de AI-01 §8 (`BLOCKER` o revisión incompleta falla el check); el dueño revisa y fusiona (CLAUDE.md). **Los borradores no se revisan** hasta que se marcan como listos (decisión del dueño, 17-nov-2026), y un borrador no se puede fusionar; en un borrador del repositorio el check `claude-review` **termina en rojo** ("sin revisar") y no omitido, porque un check omitido cuenta como aprobado y podría satisfacer la regla obligatoria cuando el PR pase a listo mientras la revisión aún corre. **El check `claude-review` es obligatorio en `main`** (decisión del dueño, 17-nov-2026; regla de protección de rama o *ruleset* que configura el dueño en GitHub): un PR listo no se fusiona hasta que la revisión termine, y `BLOCKER` o revisión incompleta lo dejan en rojo. **Esa revisión no corre en tres casos** y el check no falla por ello: los PR de Dependabot, los PR desde forks y los PR que modifican `claude-code-review.yml` (la action solo corre si el workflow es idéntico al de `main`; el job publica `not-run` y el check queda en verde). En esos tres casos **no hay revisión de seguridad automática**, y **el dueño aceptó ese hueco** (17-nov-2026): no se exige por ello revisión manual adicional ni `CODEOWNERS` (esos casos quedan con el check en verde, porque un job omitido cuenta como aprobado); el dueño sigue decidiendo cuándo fusionar cada PR (CLAUDE.md). Para los bloques de 10, esa revisión es el gate **G2b** de §5.1 (después de G2, tras marcar el PR como Ready). Se mantienen el SCA (Dependabot y `tools/check_banned_packages.py`), *secret scanning* con *push protection*, Trivy, PSRule, ZAP y MobSF. **Riesgo residual aceptado:** no hay análisis estático determinista, la revisión por agentes no es exhaustiva y quedan sin ella los tres casos anteriores (hueco aceptado por el dueño); se compensa con las pruebas de aislamiento y de RLS, el pentest externo (SEC-051) y el checklist ASVS/MASVS antes de GA (SEC-042). Reemplaza toda mención a CodeQL en 05, 08, 10, 11, 12 y ADR-016. |
| D53 | Desarrollo local sin .NET Aspire | **No se usa .NET Aspire.** El entorno `local` se levanta con **Docker Compose** (`compose.yaml` en la raíz: SQL Server 2022 en contenedor, con el mismo RLS que Azure SQL, y Azurite) y los hosts se ejecutan con `dotnet run`; las credenciales locales salen de variables de entorno o de los secretos de usuario de .NET, nunca del repositorio. Desaparece el proyecto `Jornada.AppHost`; `Jornada.ServiceDefaults` se conserva (telemetría, *health checks*, resiliencia, redacción) sin paquetes de Aspire. Las pruebas de integración siguen con Testcontainers (11). Motivo: los paquetes `Aspire.Hosting.*` traen `Polly.Core` como dependencia transitiva y la regla 4 de 05 §3.4 solo admite Polly vía `Microsoft.Extensions.Http.Resilience`; el dueño prefirió quitar Aspire a abrir una excepción a esa regla. |

Tomada por el coordinador (revisable):

| # | Decisión | Valor |
|---|----------|-------|
| D50 | Bloque de tiempo reclamado (auditoría V3-03) | Se conserva el **valor semántico canónico** del bloque `time` en **JCS (RFC 8785)**, que es exactamente la forma que cubre la firma del sobre (07 §4.3), con su SHA-256 (`ClaimedTimeJcs`, `ClaimedTimeJcsSha256`). **No** se guardan los bytes originales del cuerpo HTTP: el protocolo no los firma, así que no aportan prueba verificable, y duplicarían datos suprimibles del sobre (coordenadas). Las pruebas comparan el hash JCS calculado de forma independiente (TST-096). |

#### Decisiones de la resolución técnica consolidada del 10-dic-2026

Origen: resolución técnica consolidada del 10-dic-2026 (las diez preguntas abiertas del agente de desarrollo y la auditoría del commit `98915d0`), que el dueño entregó en sesión el 11-dic-2026 (fecha de entrega). **Ratificación técnica:** la fusión, por el dueño, del PR de documentación que agrega esta tabla (resolución §16). Su fecha es la **fecha efectiva de ratificación**, distinta de la de entrega: consta en el historial de git y el siguiente PR de documentación la anota en `registro-de-aprobaciones.md`. La ratificación técnica no sustituye la firma del registro (D49), el dictamen jurídico (§4.1), la aceptación contractual (incluida la de licencias) ni la autorización de gastos. **Gobernanza de fusión (sin cambios):** los PR de documentación normativa los fusiona solo el dueño; su autorización previa para PR de código se conserva dentro de su alcance, condicionada a la alineación normativa y a los gates G1–G4, incluido G2b (10 §5.1). **Alineación:** las normas que cada decisión toca (RF, RN, contratos de API, ADR, bloques, pruebas y matriz 12, en 02, 03, 07, 08, 10, 11, 12 y los ADR) se alinean en PR de documentación aparte. Mientras tanto, si un documento contradice esta tabla, el documento está mal, pero **ningún PR de código implementa un cambio incompatible con la especificación vigente hasta que se fusione el PR normativo que la alinea**: lo incompleto se admite sin acreditarlo; lo incompatible, no (10 §5.1).

Confirmadas por el dueño del producto (registro en `registro-de-aprobaciones.md`):

| # | Decisión | Valor |
|---|----------|-------|
| D54 | Cierre de BLK-F1-032 (reportes) y respuesta a DD-1…DD-6 | **Cierre parcial:** lo construido se entrega sin acreditar los RF incompletos, y sus CA originales no se reescriben. Quedan pendientes: **RF-REP-001 CA1** (distinguir "retardo avisado" de "sin registro" cuando exista BLK-F2-005; mientras, el caso se muestra como 35 presentes y 5 sin registrar), **RF-REP-006 CA1** (horas extra autorizadas, cuando exista BLK-F2-011; mientras, se muestran horas programadas, trabajadas y su diferencia, sin declarar autorizadas horas que no lo están; la diferencia no equivale a horas extra legales y la falta de autorización no borra tiempo trabajado; BLK-F2-011 se adelanta con prioridad P0 (H-002), y el catálogo legal versionado de 01 §5.1 —jornada semanal de 48/46/44/42/40 h y tope semanal de extra doble de 9/9/10/11/12 h— no acredita por sí solo el motor de horas extra) y **RF-REP-012 CA1** (escenario de aceptación: dado un reporte de 50,000 filas, se genera en segundo plano y el usuario recibe una notificación web con el enlace; el CA original no cambia ni se reduce; mientras, solo como medida provisional, CSV síncrono de hasta 10,000 líneas). **DD-1:** en un día pasado, tras un traslado o un cambio de jefe, se ve la intersección del alcance actual y el de esa fecha (reglas en D63). **DD-2:** los reportes se muestran antes de BLK-F2-010 con una leyenda explícita: las ausencias autorizadas aún no se registran. **DD-4:** API-Timesheets pasa a BLK-F1-028. **DD-5:** `ExecutiveViewer` pasa a BLK-F3-003 (D55). **DD-6:** las migraciones de `rep` se coordinan entre bloques, sin cambios incompatibles concurrentes. **Exportación asíncrona de reportes:** `POST /exports/reports` → `202 Accepted` con `Location` → cola `exports` (Outbox SQL + Hangfire) → archivo en Blob privado → centro de descargas → notificación web. Reutiliza `ExportJob`, `ExportFile`, `GenerateExportJob` y `ExportRequestedV1` con una estrategia de reportes junto a la de autoridad, sin romperla; conserva auditoría, idempotencia, caducidad, cancelación, protección contra fórmulas CSV y autorización por tenant y alcance, que se revalida al generar y al descargar. No depende de push, correo ni la app. **Criterios de cierre:** se conservan los CA originales de RF-REP-012 y se verifican el caso de 50,000 filas, errores, cancelación, reintentos, duplicados, accesos revocados y aislamiento de tenants. **RNF-011** sigue pendiente mientras no haya evidencia. |
| D55 | `ExecutiveViewer` diferido (precisa D40) | La vista ejecutiva se construye en **BLK-F3-003** (UX-110, TST-081). Mientras tanto el rol tiene alcance vacío y denegación por defecto, y nunca recibe registros individuales como sustituto. Se conserva `SmallCellSuppression`: umbral general `max(5, Reports.min_cell_size)`, umbral de categorías sensibles (salud y las demás que marque la especificación) `max(10, Reports.min_cell_size)` y supresión complementaria por fila y columna, incluidos los totales. Los umbrales son controles internos de privacidad, no mínimos legales. El rol no se libera sin pruebas de que agregados, exportaciones, filtros y consultas sucesivas no exponen individuos ni permiten inferirlos por diferencias o totales. |
| D56 | Derechos ARCO, retención y retención legal (BLK-F1-033) | Se **inicia de inmediato** sobre Compliance, ADR-004 y los controles SQL existentes. Se permite una **entrega parcial** para los almacenes que ya existen, sin acreditar los criterios de selfies, dispositivos, ausencias u otros almacenes aún no construidos; el tratamiento integral no se declara terminado mientras falten categorías o pruebas. **Contacto:** `privacidad@<dominio-oficial>`, configurable (dominio pendiente). **Responsable operativo en el piloto:** el dueño, sujeto a designación formal, con un suplente que él designe. **Recepción:** portal del trabajador o extrabajador y RH, con folio y verificación de identidad. **Plazos operativos** (sujetos a dictamen): reenvío al empleador responsable en ≤ 3 días hábiles (compromiso interno; no reinicia ni amplía el plazo legal), alerta preventiva el día hábil 15, determinación en 20 días hábiles y ejecución en 15 días hábiles más; las ampliaciones se registran y justifican, nunca son automáticas. El empleador suele ser el responsable y Jornada el encargado; se distinguen las finalidades propias de Jornada. **Herramienta administrativa:** contenedor privado en Azure con identidad administrada y permisos mínimos, operado por el responsable designado; sin acceso SQL general a producción. Reutiliza el mecanismo del PR #48 (procedimientos de retención firmados con certificado, `EXECUTE` limitado, sin DML directo), que debe resolverse y ratificarse antes de la ejecución definitiva. Cada operación lleva tenant, alcance, folio, resolución autorizada, simulación previa (`dry-run`), validación de retención legal, control de concurrencia e idempotencia, auditoría y resultado verificable; el operador ejecuta la resolución del responsable, no decide la procedencia. **Contrato por categoría** de datos (nombre propuesto `IPersonalDataHandler`; su relación con el `IRetentionHandler` de 05 se fija en la nota del bloque) para acceso, rectificación, bloqueo, supresión o disociación, retención, retención legal y auditoría; todo módulo nuevo con datos personales lo integra antes de usarse con datos reales, y un gate de CI contrasta el inventario de categorías con los mecanismos registrados (no sustituye pruebas reales). **Simulacros** en CI con datos sintéticos y evidencia fechada, y repetición obligatoria en staging real antes del piloto. **Retención legal** limitada al alcance necesario y autorizado (persona, unidad, razón social, periodo o categoría), nunca toda la información de una persona por defecto; crear, revisar y levantar exige autorización y bitácora. **Retención:** se conserva la tabla de 08 §4.4 (registros laborales 5 años después de la baja, coordenadas 90 días por defecto salvo retención justificada, que es la disputa o la retención legal de D34, selfies 90 días configurables 30–180, IP y telemetría 1 año, cuenta activa + 90 días, PITR 35 días), pendiente de validación jurídica. |
| D57 | Importación masiva de trabajadores por CSV | **Opción B: carga a través de la API** con *streaming* a un Blob privado; no se abre una cuenta de almacenamiento pública para cargas directas. Caso de capacidad: 6,500 trabajadores en un archivo; archivo CSV ≤ **20 MB** y transporte ≤ **25 MB**. Proceso asíncrono con Hangfire y Outbox SQL: se persiste `ImportJob`, se guarda el archivo temporal con su hash y versión exacta, se valida en segundo plano y se confirma sobre esa misma versión; se impiden la doble ejecución y los cambios entre validación y confirmación. La confirmación aplica solo las filas válidas o todo o nada, según un modo explícito. Se reutiliza `EmployeeImportReader` acotando la memoria (filas, columnas, codificación, duplicados): la carga en *streaming* no vuelve *streaming* toda la validación. Límites de concurrencia por tenant y globales, limpieza de temporales, control del tamaño real, auditoría sin datos personales innecesarios y protección contra fórmulas en el CSV de errores; que caduque un SAS no equivale a borrar el archivo. **WAF:** política propia para la ruta de importación sin desactivar la inspección (hoy, globales: `fileUploadLimitInMb: 10`, `maxRequestBodySizeInKb: 2048`, `requestBodyInspectLimitInKB: 128`), verificando los límites efectivos de gateway, App Service y API. Las importaciones dejan el flujo SAS de 07 §1.11 (los adjuntos lo conservan); 07 y el ADR correspondiente se alinean en un PR aparte. |
| D58 | Invitaciones por correo y SMS | Las integraciones se desarrollan **sin bloquear** el resto. **Correo:** Azure Communication Services (D42). **SMS:** Twilio como **candidato**, condicionado a cobertura, entregabilidad, costos, contrato y privacidad en México, y al inventario de residencia de D12/D22 antes de habilitarlo. **Invitación impresa con QR:** se mantiene como alternativa. Interfaces independientes del proveedor, adaptadores de prueba, configuración por entorno, secretos en Key Vault y habilitación por bandera; los canales externos quedan **deshabilitados** hasta aprovisionar cuentas, verificar dominio y remitente y aprobar el tratamiento de datos. `notificaciones@`, `privacidad@` y `soporte@<dominio-oficial>` son direcciones propuestas, no cuentas existentes. Se conservan los controles de la invitación (HMAC, caducidad de 7 días, revocación del código anterior al reenviar, canje transaccional, una invitación abierta por trabajador, códigos nunca en claro, `Cache-Control: no-store`) y mensajes sin datos personales innecesarios (D26). |
| D59 | Aviso al jefe por marcaje faltante | Se aprueba el evento **`MissingPunchEscalatedV1`**, sin dependencia de la app. Reutiliza `MissingPunchDetectionJob` y `MissingPunchDetectedV1`; nunca inventa marcajes ni imputa horas a tramos abiertos. **Instante base:** la detección definitiva del faltante (al vencer el plazo de cierre de jornada aplicable), no la hora programada de salida. El escalamiento se programa a **48 horas naturales** de ese instante, con política configurable y el instante base registrado, considerando turnos nocturnos y zonas IANA. Al vencer se revalida que la incidencia siga abierta, que la relación y el destinatario sean válidos y que no se haya enviado: si ya se corrigió, se cierra sin aviso; si sigue abierta, se persiste el estado y se publica `MissingPunchEscalatedV1` por Outbox. Se avisa por **web** al jefe autorizado o, sin destinatario válido, a RH según su alcance; correo y push son canales adicionales, no dependencias. Un solo aviso por incidencia, salvo una política explícita de recordatorios; sin sanciones ni ausencias automáticas. **Incidencias históricas:** como los eventos sin consumidor se marcan procesados y no se reentregan (ADR-IMP-008), una conciliación inicial y periódica desde las incidencias persistidas, idempotente y sin avisar las ya resueltas; nunca se reproduce el Outbox histórico. |
| D60 | App móvil en paralelo, sin dependencias artificiales | La app se desarrolla **en paralelo** y ninguna capacidad web, de backend o de cumplimiento que funcione sin ella la espera. Se reactiva el spike del PR #3 (borrador, con sus compuertas). **Sin app:** notificaciones web, historial y pantallas de jornada, correcciones y bandeja de revisión sin selfies, constancias PDF (condicionadas a licencia, D62), resumen semanal y hojas de tiempo en web, y ausencias, retardos y horas extra en backend y web. El **kiosco/QR** separa su núcleo de backend y los flujos que no requieren app. **Solo móvil:** marcaje offline, llave y atestación del dispositivo, selfies móviles y push. Cuentas organizacionales de Google Play y Apple Developer, proyecto de Google Cloud y EAS: las aprovisiona el dueño. Play Integrity y App Attest quedan aprobadas técnicamente (Play Integrity, tras revisar sus términos); nunca se simula una atestación exitosa en producción ni se trata como prueba de lugar, hora o actividad. Se conservan alternativas de marcaje para quien no tenga un dispositivo compatible o no quiera selfie, sin reconocimiento facial generalizado, rastreo continuo ni usos secundarios de las imágenes. |
| D61 | Anclaje WORM, paquete probatorio y verificador | El anclaje diario se **construye de inmediato** conforme a ADR-003, sin algoritmo alternativo (la contradicción H-006 de 08 §4.5, que invertía el orden de concatenación, se corrige antes en un PR de documentación aparte): raíz diaria UTC con hojas por (razón social, trabajador), raíz por razón social, raíz del tenant, cabeza de la bitácora y `prevAnchorSha256`; escritura idempotente en la cuenta WORM separada con identidades mínimas; `VerifyIntegrityJob` diario más el recorrido completo periódico, con alertas; luego BLK-F1-030 (paquete con manifiesto firmado y pruebas de inclusión) y BLK-F1-031 (verificador independiente y página pública sin datos personales). Las pruebas en CI con Azurite sirven para desarrollar, **no** acreditan inmutabilidad: la validación definitiva (política bloqueada, denegación de modificar y borrar, reintentos, discrepancias, permisos, recuperación y verificación independiente) es en **staging de Azure**. La retención de 10 años de los anclajes se concilia con la política de datos personales y el riesgo de reidentificación. NOM-151 sigue en Fase 2. La firma del paquete y el WORM no sustituyen el acuerdo laboral. |
| D62 | Licencias, actualizaciones de seguridad y mutación nocturna | **PDF:** QuestPDF Community solo si Jornada cumple sus requisitos exactos vigentes; si no, la licencia la adquiere el dueño. **XLSX:** MiniExcel como primera opción (tras revisar licencia, *streaming* y rendimiento), con ClosedXML u Open XML SDK como alternativas; el XLSX **no** espera a QuestPDF. Se mantienen `license-watch.yml` y el inventario de licencias aceptadas; cada dependencia documenta versión, licencia, obligaciones y la aprobación de G2b. No se asume elegibilidad ni se contratan licencias sin autorización. **Actualización de seguridad de .NET y del driver nativo de SQL:** se prepara; antes de fusionar se documentan CVE, paquete, versiones vulnerable y corregida, aplicabilidad, licencia exacta del driver nativo, impacto y regresión. Ni aprobación masiva de PR de dependencias ni espera automática de 90 días cuando el riesgo pide actuar antes. **SLA interno:** crítico 24–72 h, alto 7 días, moderado 30 días, bajo 90 días, ajustable por explotabilidad, exposición y mitigaciones. **Mutación nocturna** (Stryker.NET u otra compatible) con presupuesto de CI configurable y resultados conservados como evidencia. Objetivos iniciales: motor de jornada 90 %, horas extra 90 %, retención y retención legal 90 %, correcciones 85 %, integridad criptográfica 85 %. Se mide primero la línea base, los mutantes equivalentes o excluidos se justifican y ningún porcentaje se declara alcanzado sin ejecutarlo. |
| D63 | Confirmaciones operativas | **Traslados** (equipo, centro, cambio de jefe): se respeta la vigencia efectiva y se conserva el historial. El **jefe anterior** pierde el acceso tras el traslado (haber sido jefe no da acceso histórico); el **jefe nuevo** ve desde la fecha efectiva y dentro de su alcance vigente; **RH** ve el historial según sus permisos y alcance, nunca entre tenants. Un día sin marcajes se muestra **"Sin registro"**, nunca "Falta" automática. Los reportes sin ausencias construidas llevan la leyenda de D54. Las **hojas de tiempo** (API-Timesheets y resumen) van en BLK-F1-028, sin depender de la app. La **conformidad semanal** admite conformidad, objeción y correcciones trazables, sin aceptación por silencio (D14). Los comentarios de seguridad de la revisión por agentes que se reportaron atendidos se **revisan uno por uno** (corrección y evidencia), nunca se cierran en lote. |


### 1.4 Actores / roles (base, se refinan en 02)

- **Trabajador** (presencial, remoto, híbrido, viajero).
- **Jefe directo** (aprueba permisos, vacaciones, horas extra; recibe avisos de retardo).
- **RH / Administrador de empresa** (configura políticas, centros de trabajo, calendarios; gestiona correcciones; genera reportes y exportaciones).
- **Auditor / solo lectura** (por ejemplo despacho externo o área legal).
- **Dispositivo kiosco** (identidad de dispositivo, no de persona).
- **Superadministrador de plataforma** (operación del SaaS).
- **Autoridad laboral** (no usa el sistema; recibe exportaciones).

### 1.5 Fuera de alcance del MVP (salvo que un documento lo justifique)

Cálculo de nómina/timbrado CFDI (solo exportación para nómina), NOM-035, reclutamiento, evaluación de desempeño, rastreo continuo de ubicación, monitoreo de pantalla/productividad.

---

## 2. Convenciones

### 2.1 IDs trazables

| Prefijo | Significado | Documento dueño |
|---------|-------------|-----------------|
| `NRM-###` | Requisito derivado de norma laboral | 01-marco-normativo.md |
| `PRV-###` | Requisito de privacidad / protección de datos | 08-privacidad-y-seguridad.md |
| `SEC-###` | Requisito de seguridad | 08-privacidad-y-seguridad.md |
| `RF-<MOD>-###` | Requisito funcional por módulo | 02-vision-y-requisitos.md |
| `RNF-###` | Requisito no funcional | 02-vision-y-requisitos.md |
| `RN-###` | Regla de negocio (cálculos, validaciones, estados) | 03-reglas-de-negocio.md |
| `MET-###` | Métrica / KPI | 04-reportes-y-metricas.md |
| `REP-###` | Reporte / exportación | 04-reportes-y-metricas.md |
| `ADR-###` | Decisión de arquitectura | adr/ y 05-arquitectura.md |
| `ENT-<Nombre>` | Entidad del modelo de datos | 06-modelo-de-datos.md |
| `API-<recurso>` | Grupo de endpoints | 07-api.md |
| `UX-###` | Pantalla / flujo | 09-ux-flujos-y-pantallas.md |
| `BLK-<FASE>-###` | Bloque de implementación | 10-plan-de-implementacion.md |
| `TST-###` | Caso/estrategia de prueba | 11-estrategia-de-pruebas.md |

Módulos para `RF-<MOD>`: `MAR` (marcaje/registro de jornada) · `VER` (verificación: GPS, geocerca, QR/kiosco, selfie, web/IP) · `MOD` (modalidades: presencial, remoto, híbrido, viajero) · `TUR` (turnos, horarios, calendarios) · `INC` (incidencias: aviso de retardo, permiso para llegar tarde, salidas anticipadas) · `VAC` (vacaciones) · `AUS` (ausencias: incapacidades, permisos con/sin goce, faltas) · `HEX` (horas extra) · `COR` (correcciones de registros y aceptación del trabajador) · `REP` (reportes y métricas) · `NOT` (notificaciones) · `ADM` (administración de empresa, estructura organizacional, usuarios) · `AUT` (exportación para autoridad / inspección) · `INT` (integraciones: nómina, HRIS, SSO) · `PLT` (plataforma SaaS: tenants, planes, facturación del servicio).

### 2.2 Reglas de redacción

- Cada requisito: ID, título, descripción, **criterios de aceptación** verificables (preferir Dado/Cuando/Entonces), prioridad (**MVP / Fase 2 / Futuro**) y trazabilidad (a qué `NRM`/`PRV`/`RF` responde).
- Marcar explícitamente: **`SUPUESTO:`** (decisión razonable tomada sin confirmación) y **`PREGUNTA ABIERTA:`** (requiere decisión del dueño del producto). Cada documento termina con una sección "Supuestos y preguntas abiertas".
- Datos legales: citar artículo y fuente; si algo no se pudo verificar, decirlo. No inventar contenido de lineamientos STPS no publicados: modelarlo como **parámetro configurable**.
- Sin relleno: denso, específico, implementable.

---

## 3. Mapa de documentos

> **Ubicación (repo `ChecadorDigital`):** este paquete vive en `docs/normative/v0.4/`. Las rutas de esta tabla y los comandos de las herramientas son **relativos a esa raíz**. En el texto, los documentos se citan por número (`01`…`12`) y los ADR por ID. Archivos de control del paquete: `AI-00_README_FIRST.md` (orden de lectura), `AI-01_AGENT_OPERATING_CONTRACT.md`, `AI-11_TASK_PROMPT_TEMPLATE.md`, `CANONICAL_SOURCE_OF_TRUTH.md`, `CHANGELOG.md`, `decision-log.md`, `MANIFEST.json`, `CHECKSUMS_SHA256.txt` y `VALIDATION_RESULTS.txt`.

| Archivo | Contenido |
|---------|-----------|
| `README.md` | Este archivo: contexto, decisiones, convenciones, índice |
| `specs/01-marco-normativo.md` | LFT (registro electrónico, jornada, horas extra, descansos, vacaciones, permisos, teletrabajo, conservación de documentos), NOM-037, estado de lineamientos STPS → requisitos `NRM` |
| `specs/02-vision-y-requisitos.md` | Visión, personas, alcance MVP, glosario ES↔EN, requisitos funcionales `RF` y no funcionales `RNF` |
| `specs/03-reglas-de-negocio.md` | Cálculo de jornada, tolerancias, retardos, turnos nocturnos, horas extra, vacaciones, ausencias, festivos, máquinas de estado de solicitudes y correcciones → `RN` |
| `specs/04-reportes-y-metricas.md` | Métricas por día/semana/mes/año, fórmulas, reportes, exportación para autoridad y para nómina → `MET`, `REP` |
| `specs/05-arquitectura.md` | Arquitectura de solución en Azure, módulos, multi-tenancy, integridad del registro, offline, verificación, notificaciones, observabilidad, despliegue |
| `database/06-modelo-de-datos.md` | Entidades, esquema SQL Server, índices, RLS, retención |
| `contracts/07-api.md` | API REST (OpenAPI), autenticación, sincronización offline, webhooks |
| `specs/08-privacidad-y-seguridad.md` | LFPDPPP, biometría, geolocalización, aviso de privacidad, derechos ARCO, retención, seguridad → `PRV`, `SEC` |
| `specs/09-ux-flujos-y-pantallas.md` | Flujos y pantallas de app móvil, kiosco, portal de jefe y panel de RH → `UX` |
| `specs/10-plan-de-implementacion.md` | Bloques de implementación para agentes, orden, dependencias, definición de terminado |
| `tests/11-estrategia-de-pruebas.md` | Estrategia de QA, casos críticos de cumplimiento, pruebas de integridad, rendimiento y seguridad |
| `registro-de-aprobaciones.md` | Qué aprobó el dueño, cuándo y con qué alcance (D49); pendiente de firma |
| `specs/12-matriz-de-trazabilidad.md` | NRM → RF → RN → ENT/API → BLK → TST; SEC/PRV → mecanismo → BLK → TST; huecos de cobertura (generada con `tools/build_matrix.py`) |
| `docs/adr/ADR-###-*.md` | Decisiones de arquitectura (ADR-001 a ADR-020; ADR-010 reemplazado por ADR-019; ADR-021 reservado para el resultado del spike del módulo nativo de llaves) |
| `tools/check_refs.py` | Valida que no haya IDs duplicados ni referencias a IDs inexistentes en el paquete (`python3 tools/check_refs.py --quiet`) |
| `tools/check_doc_version.py` | Detecta versiones de documentación obsoletas: etiquetas `docs-vX.Y` escritas a mano y estados editoriales que no coinciden con el README (`python3 tools/check_doc_version.py`) |
| `tools/build_matrix.py` | Regenera la matriz 12 y el reporte de cobertura (`--coverage`, `--write specs/12-matriz-de-trazabilidad.md`) |
| `tools/validate_contracts.py` | Validación completa del paquete: `MANIFEST.json` y `CHECKSUMS_SHA256.txt`, referencias, cobertura documental, versión editorial, tablas Markdown y fragmento OpenAPI → `VALIDATION_OK` (`python3 tools/validate_contracts.py`; `--update-manifest` tras cambiar archivos) |

### 3.1 Estado al cierre de la v0.4 (13-nov-2026)

| Concepto | Cantidad |
|----------|----------|
| Requisitos normativos `NRM` | 60 (55 MVP) |
| Privacidad `PRV` / seguridad `SEC` | 38 / 60 |
| Requisitos funcionales `RF` / no funcionales `RNF` | 170 (158 MVP) / 31 |
| Reglas de negocio `RN` / casos de prueba de referencia `CP` | 132 / 40 |
| Métricas `MET` / reportes `REP` | 59 / 33 |
| Entidades `ENT` / grupos de API `API` (~300 operaciones descritas; contrato ejecutable = `openapi/v1.json` generado en el repo, 07 §7) | 159 / 31 |
| Pantallas `UX` / flujos | 70 / 20 |
| Bloques de implementación `BLK` | 77 (F0 12 · F1 34 · F2 12 · F3 13 · F4 6) |
| Casos de prueba `TST` | 118 |
| ADR | 22 (ADR-001…022; ADR-010 reemplazado; ADR-021 reservado) |
| IDs totales / duplicados / referencias rotas | 1,100 / 0 / 0 |
| **Cobertura documental** (vínculos entre documentos, no pruebas ejecutadas; 11 §5.2.1): RF MVP sin bloque · sin prueba · NRM MVP sin RF · SEC/PRV MVP sin mecanismo | 0 · 0 · 0 · 0 |
| Cobertura implementada | No aplica todavía: no hay repositorio. Se reportará por gate desde CI (11 §5.2.1) |

**Revisión independiente:** dos revisores que no escribieron los documentos conciliaron contradicciones contra D1–D41. El revisor legal cotejó la LFT vigente y el decreto del 1-may-2026 (arts. 59, 61, 66, 68, 74, 76–81, 107, 110, 132 XXXIV, 330-E, 784, 804, 992, 994 IV Bis y NOM-037) sin encontrar errores de fondo. El revisor técnico corrigió un fallo en la sincronización offline: el servidor confiaba en una hora de referencia que firmaba el propio dispositivo, lo que permitía fechar marcajes hacia atrás. Ahora se exige un `timeToken` HMAC emitido por el servidor (07 §4.7). También validó el fragmento OpenAPI de 07.

### 3.2 Cómo usar esta documentación con agentes

1. El paquete ya está en el repo `ChecadorDigital` en `docs/normative/v0.4/` (con sus herramientas en `tools/`). F0 puede empezar con la v0.4. Después de la revisión legal de §4.1 y de firmar el registro de aprobaciones, crea una **etiqueta git real** (`docs-vX.Y`) y apruébala; los prompts nunca escriben la versión a mano, usan `{{DOCS_TAG}}` (10 §1), y `tools/check_doc_version.py` falla si aparece una versión obsoleta.
2. Implementa en el orden de `10-plan-de-implementacion.md`, un bloque `BLK-*` a la vez, con la **plantilla de prompt por bloque** (10 §4). Cada prompt cita los IDs que implementa; el agente lee solo esas secciones.
3. Cada PR se entrega como Draft y pasa los gates de 10 §5. Las pruebas `TST-*` (y los `CP-*` de 03 como regresión) son la definición de terminado.
4. Una decisión nueva se registra como ADR o como una fila `D##` aquí, y se vuelve a correr `tools/validate_contracts.py` (que incluye `check_refs.py` y `build_matrix.py --coverage`) y, si cambió algún archivo, `--update-manifest`.
5. Cuando la STPS publique sus disposiciones generales, ejecuta el bloque de adecuación STPS de 10 §6: debería resolverse con parámetros (`RegulatoryParameterSet`, 01 §5.3) sin cambiar código.

## 4. Preguntas abiertas que quedan

### 4.1 Para un abogado laboral y de protección de datos (laboral: detalle en 03 §18 "Puntos que requieren validación legal")

1. ¿Las horas extra se miden contra la **jornada pactada** o contra el **máximo legal**? (supuesto actual: contra la pactada, y el exceso legal se reporta aparte).
2. ¿Basta la **aceptación electrónica** del convenio y de las correcciones para que el registro haga prueba plena?
3. Aplicación de **triples** con el límite de 4 h × 4 días de la reforma.
4. **Prima dominical y festivos** en turnos que cruzan medianoche: ¿por fecha de jornada o por fecha calendario?
5. ¿Una **incapacidad durante vacaciones** reintegra los días? (supuesto actual: sí, configurable).
6. Política de **tiempo de traslado** de viajeros y personal de campo.
7. El **art. 784 fr. VIII** no se reformó y sigue hablando de 9 h extra: cómo afecta la carga de la prueba con los nuevos topes.
8. **Protección de datos — destinos de custodia (D47):** ¿es correcto clasificar como *entrega al responsable conforme a su instrucción* la copia que Jornada envía al almacenamiento que designa el empleador (en cualquier región)? Debe revisarse quién controla la cuenta de destino, su proveedor, los roles de responsable y encargado, posibles subencargados y lo que deben decir el DPA y el aviso. **Es una hipótesis jurídica formalizada, no un hecho certificado** (auditoría V3-08).
9. **Protección de datos — excepción de correo (D42):** suficiencia de declarar a Microsoft como subencargado con metadatos en reposo en EE. UU. (remitente y direcciones con rebote duro), y redacción del DPA y del aviso.
10. **Convenio de registro:** forma y contenido mínimos para que la aceptación electrónica sostenga la "prueba plena" (relacionado con la pregunta 2).
11. **Tiempo trabajado (H-001 de la resolución del 10-dic-2026):** RN-026, RN-027 y RN-071 pueden subestimar el tiempo efectivo: con `early_arrival_counts` desactivada se excluye la llegada anticipada sin extra preautorizada, y los descansos programados no computables se descuentan aunque no requieran marcaje y la persona quizá no los tomó. ¿Cómo distinguir presencia física, tiempo a disposición del patrón, tiempo anticipado pendiente de clasificar, descanso acreditado o imputado, tiempo extra trabajado y autorización administrativa? Mientras no haya dictamen, el código sigue la especificación vigente y la propuesta de cambio va en un PR de documentación con `PREGUNTA ABIERTA`. **Sigue abierta:** su resolución (dictamen incorporado a la norma) es **condición de liberación** del cálculo laboral afectado con datos reales (gate F1 → Piloto, 10 §5.3); el desarrollo y las pruebas con datos sintéticos continúan.

### 4.2 Para el dueño del producto

1. ¿Se aceptan las decisiones del coordinador D15–D21, D25–D41 y D45–D46, y los ADR en estado *Propuesto* (D46)? Aceptarlos los pasa a *Aceptado* con fecha.
2. ¿Se aprueba el `timeToken` en el sobre de firma v1 antes de congelarlo? (07 §4.7).
3. ~~**Proveedor de SMS** para activar trabajadores sin correo (ACS SMS a México está en vista previa).~~ **RESUELTO en parte (D58):** Twilio como candidato, condicionado a cobertura, costos, contrato, privacidad y residencia; el canal queda deshabilitado hasta aprovisionarlo.
4. ¿Plan gratuito hasta 10 trabajadores, y se confirma la hipótesis de precios por trabajador activo (02 §10)?
5. ¿Hay **empresas piloto**? Si alguna es planta sin smartphones, hay que adelantar el kiosco compartido.
6. ¿Se bloquea el marcaje cuando un tenant queda suspendido por falta de pago? (afecta el cumplimiento del cliente; 02 PA-12).
7. ~~¿Coordenadas con retención configurable 30–180 días como las fotos, o fijas en 90 (D34)?~~ **RESUELTO (D56):** 90 días por defecto, salvo retención justificada, que es la de D34 (disputa o retención legal) y no abre otra excepción; pendiente de validación jurídica.
8. Un kiosco revocado por compromiso pierde su cola offline: ¿se acepta recuperarla manualmente?
9. Horas reales por semana para el proyecto y presupuesto para pentest, abogado y un revisor de frontend (afecta el calendario de 10).
10. Antes del primer dato real del piloto: **firmar** `registro-de-aprobaciones.md` (D49), en particular residencia, correo, custodia y destinos (D12, D42, D43, D47, D48), y aprobar el DPA, el aviso y la cláusula de riesgo residual del contrato (gate F1 → piloto, 10 §5.3).
11. ~~**Cobertura de la revisión por agentes (D52):** los PR de Dependabot, los de forks y los que modifican `claude-code-review.yml` quedan sin revisión de seguridad automática. ¿Se exige revisión manual del dueño en esos PR (`CODEOWNERS` y protección de rama) o se acepta el hueco?~~ **RESUELTO (17-nov-2026, dueño): se acepta el hueco.** Se registra en D52 y en `registro-de-aprobaciones.md`; no se exige revisión manual adicional ni protección de rama por este motivo.
12. **Análisis estático determinista (H-009 de la resolución del 10-dic-2026):** ¿se reabre D52 para agregar un SAST determinista complementario (no necesariamente CodeQL), sin sustituir la revisión por agentes ni los controles SCA, *secret scanning*, Trivy, PSRule, ZAP y MobSF? D52 no se modifica sin tu decisión. También: confirmar que el repositorio público es intencional y pedir una revisión específica de secretos.

## 5. Respuesta a las auditorías independientes y registro global de discrepancias

### 5.1 Auditoría de la v0.1

La auditoría del 13-nov-2026 (análisis documental, sin código ni Azure real) dio **aprobación condicionada** a la v0.1. La columna de estado refleja la verificación de la auditoría comparativa de la v0.2 y lo que se cerró en la v0.3:

| ID | Gravedad | Hallazgo (resumen) | Estado v0.2 | Dónde |
|---|---|---|---|---|
| A-01 | P0 | ACS Email guarda metadatos en reposo en EE. UU.; no es "solo tránsito" | **Mitigado por decisión del dueño (D42); cierre jurídico pendiente**: DPA y aviso reales revisados por abogado y firma del registro (D49). Excepción única y formal para correo; subencargado declarado; matriz de residencia actualizada; sin Event Grid global | README D12/D22/D42; 05 §10.1, §19.1, Q-03; 08 §4.8, §4.9, RR-09; ADR-013, ADR-018 |
| A-02 | P1 | Dos claves de idempotencia incompatibles | **Corregido en documentos** (confirmado por la auditoría v0.2): fuente única `UQ(TenantId, ClientPunchId)`; reintento solo si coinciden trabajador, dispositivo y hash del sobre; si no, `409 ClientPunchIdConflict` sin datos ajenos | 03 RN-023; 05 §6.4; 06 ENT-Punch, RejectedSubmission; 07 §1.4, §4; 11 TST-094, TST-095 |
| A-03 | P1 | ARCO hasta F3, con datos reales desde el piloto | **Corregido en v0.3** (parcial en v0.2, ver V2-02): los cuatro derechos con matriz por dato y almacén y comandos supervisados en BLK-F1-033, exigido por el gate del piloto; F3 lo automatiza | 10 BLK-F1-033, §2.1, §2.6, §5.3; 11 TST-098 |
| A-04 | P1 | Legal hold "MVP" pero construido en F2 | **Corregido en v0.3** (parcial en v0.2, ver V2-03): legal hold mínimo e `IsHeld()` en BLK-F1-033, que ahora se ejecuta **antes** del gate BLK-F1-034; ningún job de supresión sin él | 10 BLK-F1-033, BLK-F2-001, §5.3; 11 TST-073 |
| A-05 | P1 | El tiempo offline no se puede certificar | **Corregido en v0.3** (parcial en v0.2, ver V2-04): la hora offline es una **estimación**, sin garantía de ocurrencia; `notBefore` nulo sin ancla verificada; `TimeEvidenceStatus`; valor reclamado intacto; contrato JSON y pruebas | 03 RN-007; 05 §6.5; 06 ENT-Punch; 07 §4.7; 04 REP-028; 08 RR-13; 11 TST-096 |
| A-06 | P1 | Pérdida permanente de la región sin copia | **Riesgo mitigado, no eliminado (D43, D48):** copia de custodia de la evidencia en el almacenamiento del cliente antes de GA, con RPO probatorio condicional; el servicio completo **no** tiene RPO/RTO garantizado ante pérdida permanente; riesgo en contrato | README D43; 05 §19.2; ADR-018; 06 ENT-CustodyExportTarget, ENT-CustodyExportRun; 07 API-Exports; 08 RR-14; 10 BLK-F3-013; 11 TST-100 |
| A-07 | P2 | MET-004 se infla con marcajes huérfanos | **Corregido** (con el ajuste V2-05 en v0.3): tres conceptos (evidencia, presencia reportada, jornada con trabajo); MET-058 y MET-059 con población actual separada de casos resueltos | 04 §3.0, MET-004, MET-058, MET-059; 11 TST-099 |
| A-08 | P2 | Contradicciones ya resueltas presentadas como pendientes | **Corregido** (confirmado): listas de contradicciones marcadas como historial con fecha; este registro es la fuente única | Este apartado |
| A-09 | P2 | Proveedor de mapas sin decidir | **Corregido en especificación (D45, ADR-022)**; pendiente validar en BLK-F1-010 la lectura por rangos de PMTiles y su rendimiento | ADR-022; 05 §7.2; 09; 10 BLK-F1-010; 11 TST-097 |
| A-10 | P2 | OpenAPI validado solo como fragmento | **Especificación corregida; implementación pendiente de F0 y CI** (V2-08): el contrato ejecutable `openapi/v1.json`, el *ruleset* de Spectral y la suite de autorización se crean en el repo; el contrato se congela solo con CI verde y sin cambios incompatibles | 07 §7; ADR-017; 11 §1 |
| A-11 | P2 | La matriz se confunde con cobertura real | **Corregido** (confirmado): cobertura documental separada de la implementada; reporte de gate desde CI | 11 §5.2.1; 12 §1; este README §3.1 |
| A-12 | P2 | ADR "no reabrir" en estado Propuesto | **Corregido en v0.3** (parcial en v0.2, ver V2-07): cada ADR distingue principio aprobado de mecanismo propuesto y lleva `decisionOwner`, `decisionId`, `approvedScope`, `acceptedAt` y `approvalRef`; registro de aprobaciones pendiente de firma | README §1.3, D46; adr/; 05 §24 |
| A-13 | P1 | Sin producto para el 1-ene-2027 | **Riesgo comercial aceptado (D44):** se mantiene el calendario; los segmentos son **hipótesis comercial** (no hay plazo oficial para pymes); punto de control al publicarse las disposiciones de la STPS | README D44; 10 §2.4, §2.8 |

**Efecto en el calendario:** v0.2: +2 puntos en F1 (absorbidos por la holgura de abril; el piloto sigue en ~3-may) y +3 en F3: **GA pasa de ~2-ago a ~9-ago-2027** (10 §2.3). v0.3: +1 punto en F1 (BLK-F1-033 pasa a `L`; cabe en la capacidad de abril) y el posible excedente de BLK-F3-013 sale de la reserva STPS de F3: **sin cambio de fechas**.

### 5.2 Auditoría comparativa de la v0.2

Dictamen: **aprobación condicionada para iniciar F0**; no congelar como especificación jurídicamente definitiva ni autorizar el piloto todavía. Así quedó cada hallazgo en la v0.3:

| ID | Gravedad | Hallazgo (resumen) | Estado v0.3 | Dónde |
|---|---|---|---|---|
| V2-01 | P1 | La copia de custodia no es recuperación operativa completa | **Resuelto por decisión del dueño (D48):** se separan `CustodyEvidenceRecovery` (evidencia + datos maestros para interpretarla) y `OperationalDisasterRecovery` (sin RPO/RTO garantizado); RPO probatorio condicional al último envío completado y verificado; estado de custodia por tenant, con renuncia firmada como única alternativa | README D48; 05 §19.2, §19.5; ADR-018; 06 ENT-CustodyVerificationReceipt, ENT-CustodyWaiver; 07 API-Exports; 10 BLK-F3-013 y gate GA; 11 TST-100 |
| V2-02 | P1 | ARCO pre-piloto no cubre los cuatro derechos | **Corregido:** matriz por tipo de dato y almacén (acceso, rectificación, cancelación, oposición, fundamento de improcedencia, ejecución); comandos supervisados `jornada-admin arco`; simulacros procedentes e improcedentes | 08 §4.10; 10 BLK-F1-033; 11 TST-098 |
| V2-03 | P1 | El gate F1 quedó antes del bloque de privacidad | **Corregido:** IDs intercambiados para respetar el orden de ejecución (privacidad = BLK-F1-033, gate = BLK-F1-034), dependencia explícita, pentest ampliado a ARCO, legal hold y retención | 10 §3.2, calendario, BLK-F1-033/034; 11 TST-110 |
| V2-04 | P1 | Garantía demasiado fuerte sobre la hora offline | **Corregido:** sin afirmación de ocurrencia; ventana solo para evaluar plausibilidad; `notBefore = null` sin ancla verificada; `TimeEvidenceStatus`; bloque reclamado intacto (en v0.3; en v0.4 se precisa como JCS canónico, D50); esquema OpenAPI y pruebas de ausencia o manipulación de `timeToken`, contador y arranque | 03 RN-007; 05 §6.5; 06 ENT-Punch; 07 §4.7 y §7; 04 REP-028; 08 RR-13; 11 TST-096 |
| V2-05 | P2 | MET-059 mezcla población actual con casos resueltos | **Corregido:** huérfanos actuales (abiertos + cerrados sin resolver) separados de `HuérfanosResueltos`; mismo filtro `CERR` que MET-004/058; ejemplo y invariantes | 04 MET-058, MET-059; 11 TST-099 |
| V2-06 | P1 | Destinos de exportación fuera de México sin política | **Resuelto por decisión del dueño (D47):** entrega al responsable por instrucción verificable, en cualquier región, con DPA y controles anti-SSRF/DNS rebinding, cifrado previo, secretos en Key Vault y enfriamiento de 24 h | README D47; 08 §4.11, SEC-060; 05 §19.5, §17; 06; 07; 11 TST-100 |
| V2-07 | P2 | Confirmado vs. Propuesto en ADR; sin registro de aprobación | **Corregido:** metadatos de decisión en los 21 ADR (principio vs. mecanismo); `registro-de-aprobaciones.md` con fecha, canal y alcance; **firma pendiente** (D49) | README §1.3, D46, D49; adr/; registro-de-aprobaciones.md |
| V2-08 | P2 | A-10 marcado "Corregido" sin contrato completo | **Corregido el estado:** A-10 queda como "especificación corregida; implementación pendiente de F0 y CI" | §5.1 |

### 5.3 Auditoría comparativa de la v0.3

Dictamen: **aprobación condicionada para iniciar F0**; no congelar la especificación jurídica ni iniciar el piloto con datos reales. Así quedó cada hallazgo en la v0.4:

| ID | Gravedad | Hallazgo (resumen) | Estado v0.4 | Dónde |
|---|---|---|---|---|
| V3-01 | P1 | ADR-018 aún prometía reconstruir el servicio importando la copia | **Corregido:** el objetivo de pérdida permanente se reescribió en dos partes (`CustodyEvidenceRecovery` con RPO probatorio condicional; `OperationalDisasterRecovery` sin RPO/RTO garantizado); se eliminó "importar la copia" como forma de restablecer el SaaS | ADR-018 §4; 02 RNF-003 |
| V3-02 | P1 | El pseudocódigo no exigía ancla autenticada | **Corregido:** predicado único `HasUsableAnchor` (token válido, mismo arranque, contador no regresivo, ancla ≤ 14 días, ancla ≤ recepción) en 03, 05, 07 y el prompt de ejemplo; tabla de decisión como fuente de verdad; prueba parametrizada que usa la misma función | 03 RN-007; 05 §6.5; 07 §4.7; 10 ejemplo BLK-F1-013; 11 TST-056 |
| V3-03 | P1 | "Bytes originales" vs. JSON canónico | **Corregido (D50):** se conserva el valor canónico JCS, que es lo que cubre la firma, con su hash; no se guardan los bytes del cuerpo HTTP; vectores de espacio, orden y escapes | README D50; 03 RN-007; 06 ENT-Punch; 07 §4.7; 11 TST-096 |
| V3-04 | P2 | Predicado de `notBefore` no único | **Corregido:** `notBefore` = ancla solo con `HasUsableAnchor`, `null` en todos los demás casos (incluido reinicio con token válido); en línea, `notBefore = notAfter` = recepción; esquema OpenAPI actualizado | 03 RN-007; 07 §7; 11 TST-056 |
| V3-05 | P2 | "RPO 0 en dispositivos" como garantía | **Corregido:** RPO 0 solo para lo confirmado por el servidor; colas locales con mejor esfuerzo; RH ve capturas no recuperables de dispositivos perdidos | 05 §19.2; ADR-018; 02 RNF-003; 06 EmployeeDevice; 11 TST-107 |
| V3-06 | P2 | Descarga programada sin contrato claro | **Resuelto por decisión del dueño (D51):** contratos `PushToCustomerStorage` y `CustomerPull` con estados, nulabilidad y caducidad; sin descarga y acuse no hay RPO probatorio | README D51; 05 §19.5; 06; 07; 08 §4.11; 10 BLK-F3-013; 11 TST-100 |
| V3-07 | P2 | Referencias a versiones antiguas | **Corregido:** los prompts y fixtures usan `{{DOCS_TAG}}`; estado editorial unificado en v0.4; linter `tools/check_doc_version.py` | 10 §1, §4, gate F0; 11; tools/ |
| V3-08 | P1 (validación externa) | Clasificación jurídica de destinos y excepción ACS | **Pendiente de dictamen (no se resuelve con documentos):** D47 marcado como hipótesis jurídica; preguntas 8–10 para el abogado en §4.1; se mantiene el gate legal antes del piloto | README D47, §4.1; 08 §4.11 |

Además, la revisión de la v0.4 encontró y corrigió texto viejo que contradecía correcciones anteriores: el **prompt de ejemplo de BLK-F1-013** todavía describía la idempotencia anterior a A-02 y el algoritmo de hora anterior a V2-04, y TST-055 y 02 RF-MAR-005 CA1 decían "devolver el original" sin comparar trabajador, dispositivo y contenido.

**Pendiente para autorizar el piloto (no se resuelve con documentos):** revisión del abogado laboralista (§4.1), firma del registro de aprobaciones, DPA y aviso reales, y la ejecución verde de BLK-F1-033 y BLK-F1-034.

**Registro global de discrepancias:** las tablas de contradicciones de cada documento (03 §16, 04 §10.2, 05 §23, 06 §11, 07 §8, 09 §10.3, 10 §8) son **historial**; al 13-nov-2026 todas sus filas están resueltas. Una discrepancia nueva se anota **aquí** con fecha, documentos, decisión (`D##` o ADR) y estado; las tablas de los documentos no se usan para discrepancias nuevas.

| Fecha | Discrepancia | Documentos | Resolución | Estado |
|---|---|---|---|---|
| 2026-12-11 | H-006: 08 §4.5 escribía `SHA-256(canonical(evento) ‖ prevHash)`, con el orden de concatenación invertido respecto de ADR-003, 05 §5.3 y 06 | 08 §4.5; ADR-003; 05 §5.3; 06 | 08 deja de repetir la fórmula y cita 05 §5.3, la especificación única de `jornada-ledger/v1` (`SHA-256(prevHash ‖ UTF-8(JCS(entry)))`). No cambia `jornada-ledger/v1`: el código (`LedgerV1`, `LedgerEntry`, `AuditV1`), los verificadores C# y Python y los vectores dorados ya usan ese orden | Resuelto |
| 2026-12-25 | 08 §4.10 ponía «coordenadas e IP» en una sola fila de evidencia de verificación (cancelación «Procede salvo disputa o legal hold»), mientras 06 ENT-AuditEntryNetwork y §8 clasifican la red de la bitácora como R-IP de una acción auditada; una resolución genérica `Network/Suppress` podía leerse como cancelación anticipada de IP de auditoría | 08 §4.10; 06 §8, ENT-AuditEntryNetwork, ENT-PunchNetwork, ENT-RejectedSubmission | Resolución del dueño del 25-dic-2026 en el PR #525 (pregunta 115 de la nota de BLK-F1-033), sin `D##`: la fila de evidencia es la de los marcajes (`time.PunchLocation`, `time.PunchNetwork`); la red de la bitácora y los envíos rechazados son «Bitácoras de auditoría y seguridad», sin cancelación anticipada durante su retención; una excepción tendría que escribirse por categoría y almacén con resolución firmada y validación del responsable | Resuelta en este PR de documentación |

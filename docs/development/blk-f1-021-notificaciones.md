# BLK-F1-021 — Notificaciones núcleo (Notifications)

> **Estado (14-dic-2026):** en curso. Parte 21a (núcleo puro, §1) fusionada en el PR #373; parte 21b (esquema `notif`, §2) fusionada en el PR #379; parte 21c (API del centro in-app, §3) fusionada en el PR #385 (`cd92e0f`); parte 21d (la campana y la bandeja web de UX-040, §4) en este PR.
>
> El bloque (10 BLK-F1-021) hace que el trabajador y RH se enteren de lo que requiere acción, sin datos personales fuera de México (D22, D26): `Notification` in-app con un centro mínimo, `NotificationDelivery`, `DeviceToken`, push directo a FCM HTTP v1 y APNs (.p8) desde el Worker, correo por ACS, plantillas es-MX con **variables clasificadas** y su prueba de contrato (push y correo sin `Personal` ni `Sensitive`), los eventos de F1 (corrección propuesta y resuelta, resultado de revisión, faltante, convenio pendiente) y la caída a in-app y correo ante un token inválido. Implementa RF-NOT-001, RF-NOT-002, RF-NOT-003 (subconjunto), PRV-029, D22, D26, ADR-013 y RNF-021 (instrumentación), con ENT-Notification, ENT-NotificationDelivery, ENT-DeviceToken y API-Notifications. Terminado cuando: TST-075, RF-NOT-001 (caída de canal) y métricas de entrega publicadas.
>
> Ya existen: el módulo `Jornada.Modules.Notifications` vacío con su esquema `notif` reservado (sin tablas), `Notifications.Contracts` sin tipos, la regla de arquitectura R6 (Notifications lee los demás módulos solo por sus `IntegrationEvents`, más `Organization.Contracts.Recipients` y `Compliance.Contracts.Retention`, que todavía no tienen tipos; los demás llegan a él solo por `NotificationRequests`) y los eventos que consumirá: `CorrectionProposedV1`, `CorrectionRespondedV1`, `CorrectionResolvedV1`, `CorrectionReminderDueV1` y `PunchStatusChangedV1` (TimeTracking), `MissingPunchDetectedV1` (Attendance) y `AgreementVersionPublishedV1` (Compliance), todos con solo identificadores, fechas y enumeraciones (05 §3.5). Ninguno tiene consumidor todavía, así que se marcan procesados sin reentrega (ADR-IMP-008): el aviso de lo ocurrido antes de que exista su consumidor no se recupera reproduciendo el Outbox.
>
> **Dependencias (D60).** 10 pone "Depende de: BLK-F1-019, BLK-F1-011". D60 manda que nada que funcione sin la app la espere: las notificaciones web no dependen de BLK-F1-011, y solo push y `DeviceToken` son de móvil. El reordenamiento del plan que lo escribe (adelantar el núcleo web de 021 al paso 4) está **propuesto en el PR #334, pendiente del dueño**. BLK-F1-019 ya está completo.
>
> Se entrega en partes pequeñas, cada una en su PR y fusionable sola (núcleo puro → esquema → API → web → consumidores → canales externos):
>
> 1. **21a — núcleo puro** (§1): plantillas con variables clasificadas y su renderizador seguro, el catálogo es-MX de los eventos de F1, la prueba de contrato de TST-075 (parte C) y la función pura de caída de canal. Sin esquema, entidades de EF, endpoints ni consumidores. **Sin bloqueo.**
> 2. **21b — esquema `notif`**: `notif.Notification` y `notif.NotificationDelivery` (06 §3.9) con RLS por `SESSION_CONTEXT`, filtros de EF y clases de tabla; `EventCode`, `TitleKey` y `PayloadJson` desde el catálogo de 21a; `Channel` solo `Push` o `Email` (in-app es la propia `Notification`), `Status` y `LastErrorCode` desde los tipos de 21a; `ExpiresAtUtc` = creación + 90 días; cobertura de RLS en la prueba del catálogo de tablas. Sin `DeviceToken` (21h). El borrado a 90 días (06 §8) consulta `IsHeld()` antes de suprimir (D28): si el mecanismo de retención legal de BLK-F1-033 (D56) aún no existe, el job no se programa y nada se borra (conservar de más se corrige; borrar lo retenido no). **Bloqueo parcial:** solo el borrado, por BLK-F1-033.
> 3. **21c — API del centro in-app** (§3): `GET /me/notifications?unread=&cursor=`, `GET /me/notifications/{id}` (`PA-021-9`), `POST /me/notifications/{id}/read` y `POST /me/notifications/read-all`; el contador de no leídas (RF-NOT-002 CA1); el texto completo se arma al leer con el catálogo (`PA-021-10`); solo las propias, con su matriz de permisos, la suite de aislamiento entre tenants, `x-rf`, `x-sec` y `x-roles`, y el cliente de API regenerado. **Sin bloqueo** (D60).
> 4. **21d — web: la campana y la bandeja de UX-040**: el contador con su etiqueta accesible ("3 notificaciones sin leer"), la lista con no leídas en negritas, abrir (marca leída y sigue el enlace), "Marcar todo como leído" y el estado vacío "No tienes notificaciones.", con axe a 360 y 1280 px. La pestaña Preferencias es de BLK-F2-007. **Sin bloqueo.**
> 5. **21e — consumidores de F1**, en dos o tres PR: los destinatarios por `Organization.Contracts.Recipients` y, por cada evento, su notificación idempotente (una por evento consumido) con su plan de entregas de 21a. `CorrectionProposedV1` (`PendingEmployee`) → N-07, `CorrectionReminderDueV1` → N-08, `CorrectionResolvedV1` (`EmployerResolved`) → N-10, `PunchStatusChangedV1` (a `Valid` por revisión) → N-12, `MissingPunchDetectedV1` → N-14 y `AgreementVersionPublishedV1` → N-25 a cada trabajador de la razón social que deba aceptarlo. N-09 (`CorrectionRespondedV1`) **espera `PA-021-3`**: el evento no dice quién propuso. Con push y correo apagados, todo llega in-app. **Bloqueo parcial:** N-09.
> 6. **21f — correo por ACS detrás de su bandera**: la interfaz del remitente independiente del proveedor, el adaptador de prueba, la bandera apagada por defecto en todos los entornos (D58), los reintentos, la conexión por identidad administrada y lo demás en Key Vault, sin tema global de Event Grid, y la métrica `notification.delivery.latency` por evento y canal (RNF-021, TST-115, 05 §10.2 paso 6). ACS guarda en EE. UU. el remitente y, temporalmente, las direcciones con rebote duro: es la única excepción a la residencia en México (D12, D42), y por eso el correo es tan genérico como la push. **Bloqueo:** el envío real espera el aprovisionamiento de ACS y la verificación del dominio y el remitente (D58); el código y sus pruebas no.
> 7. **21g — aviso del faltante escalado (D59)**: el consumidor de `MissingPunchEscalatedV1` con el aviso web al jefe autorizado o, sin destinatario válido, a RH en su alcance; uno por ocurrencia en `notif.MissingPunchEscalationNotice`, la conciliación inicial y periódica desde las incidencias persistidas (`notif.MissingPunchReconciliation`, `MissingPunchNoticeReconciliationJob`) y el destinatario revalidado al entregar. **Bloqueo:** el contrato está en el PR #335 (sin fusionar) y el evento lo publica una parte de BLK-F1-017 que tampoco existe (publicación, `IAttendanceQueries` y la ocurrencia). La plantilla y su prueba de contrato ya caben en el catálogo de 21a.
> 8. **21h — push y `DeviceToken`**: `notif.DeviceToken` (token cifrado, `UQ`, purga a los 90 días sin actividad, 06 §8), `PUT /me/push-tokens` y `DELETE /me/push-tokens/{tokenId}`, FCM HTTP v1 y APNs (.p8) desde el Worker con credenciales en Key Vault, payload `{nid, type}` con título "Jornada" (09 §7.1), y RF-NOT-001 CA2 de punta a punta (token inválido → marcado → in-app y correo) con la función de 21a. **Bloqueo:** la app y sus cuentas (BLK-F1-011, D60; Google Play, Apple Developer y el proyecto de Google Cloud los aprovisiona el dueño).
> 9. **21i — cierre**: TST-075 en `staging` (la inspección del payload enviado a FCM/APNs y ACS), registro de RF-NOT-001…003 en el registro de implementados, métricas de entrega publicadas (Workbook), la entrega a los bloques que la esperan (el `x-rf` de RF-COR-002 y RF-COR-005, RF-VER-014 CA1) y los cambios a docs consolidados. **Bloqueo:** la parte S de TST-075 y RF-NOT-001 CA2 esperan 21f y 21h.
>
> Fuera del bloque: preferencias evento × canal, desconexión, escalamientos por falta de respuesta y resumen diario (BLK-F2-007, que estrechará la caída de 21a "según las preferencias"); SMS y WhatsApp como canal de notificación (Fase 2). Lo que otros bloques esperan de este y se conecta cuando exista 21e: el aviso a los tenants de BLK-F1-001, el instante de entrega de RN-163 (BLK-F1-019), los avisos de BLK-F1-020 a RH, N-29 "exportación lista" para la exportación asíncrona de BLK-F1-032 y el aviso de retardo de RF-NOT-001 CA1 (BLK-F2-005).
>
> **Preguntas abiertas (`PREGUNTA ABIERTA`), con lo que se asume mientras tanto:**
>
> - **`PA-021-1` (no bloquea):** ¿se adopta Fluid? 05 §10.3 y 10 dicen "plantillas Fluid". 21a usa un renderizador mínimo con el subconjunto más pequeño de Liquid (`{{ nombre }}`), sin paquete nuevo (§1, "Fluid"). Se adopta Fluid cuando una plantilla necesite condicionales, plurales o filtros; las plantillas aceptadas hoy son Liquid válido y no cambian.
> - **`PA-021-2` (no bloquea 21a):** ¿la caída a correo vale también cuando la push no se intenta (apagada por D60 o sin token) y cuando falla por otra causa, o solo ante un token inválido, como dice RF-NOT-001 CA2? Se asume que en todos esos casos (§1). Mientras el correo esté apagado (D58), no cambia nada.
> - **`PA-021-3` (bloquea N-09 en 21e):** `CorrectionRespondedV1` no lleva a quien propuso, y N-09 va a "Quien la propuso". Notifications no puede preguntarle a TimeTracking (05 §3.4). Opciones: (a) agregar al evento el usuario que propuso (un identificador, 05 §3.5); (b) dejar N-09 fuera de F1.
> - **`PA-021-4` (no bloquea):** ¿el texto in-app nombra a la persona (09 §7.2 N-09: "Lupita no aceptó el cambio") y da horas y motivos ("a las 18:00", "Motivo: …")? UX-040 lo permite en la bandeja tras autenticarse, pero los eventos no los llevan y 05 §3.4 solo deja leer los destinatarios de Organization. Se asume el texto con lo que trae el evento y el detalle en la pantalla que abre el enlace (§1).
> - **`PA-021-5` (no bloquea):** `PunchStatusChangedV1` no trae el tipo ni la fecha del marcaje, así que N-12 no puede decir "Tu entrada del 13/11". Opciones: agregarlos al evento o aceptar el texto genérico con el detalle tras el enlace (lo que hace 21a).
> - **`PA-021-6` (no bloquea):** RF-MAR-010 CA1 y 09 N-14 dicen "No registraste tu salida de hoy"; 21a escribe la fecha con su día ("del mié 12/11") porque la notificación se lee días después y el faltante se detecta al cerrar la jornada, a veces al día siguiente.
> - **`PA-021-7` (no bloquea):** el texto push de N-07: 02 RF-COR-002 CA1 y 05 §10.1 dicen "Tienes una corrección por revisar"; 09 §7.2 dice "Tienes un cambio en tu registro por revisar". Se usa el de 02 y 05, de mayor precedencia.
> - **`PA-021-8` (no bloquea 21a; decide 21e):** N-08 escribe la fecha límite como fecha local del trabajador, y `CorrectionReminderDueV1` trae un instante (`ResponseDueAt`). ¿La zona sale de `Organization.Contracts.Recipients` o el evento trae la fecha local?
> - **`PA-021-9` (no bloquea):** 07 menciona `GET /me/notifications/{id}` ("la app abre el detalle con…") pero no está en la tabla de API-Notifications. Se asume que existe y se agrega en 21c.
> - **`PA-021-10` (no bloquea; decidida en 21b como `SUPUESTO`, §2):** ¿el texto in-app se guarda o se arma al leer desde `TitleKey` y `PayloadJson` (06)? Se arma al leer: `TitleKey` es `{EventCode}.v{versión de la plantilla in-app}` (`CorrectionProposed.v1`) y `PayloadJson` un objeto con los valores de las variables de esa versión, clasificados como en 21a; una notificación de 90 días se lee con la plantilla con la que se escribió. El dueño puede pedir guardar el texto en su lugar.
> - **`PA-021-11` (no bloquea):** ¿el enlace del correo abre la notificación (`nid` opaco) o la pantalla del asunto? 21a lo trata como público: debe llevar solo el identificador opaco de la notificación, nunca el de un marcaje, corrección o persona. Un UUIDv7 revela su instante de creación; se asume aceptable porque no dice nada de la jornada.
> - **`PA-021-12` (no bloquea):** 11 §3.3 pone las plantillas en `src/Modules/Notifications/Templates/`; 21a las pone dentro del proyecto (`src/Modules/Notifications/Jornada.Modules.Notifications/Templates/`) para que compilen con el módulo.
> - **`PA-021-13` (no bloquea):** ¿dónde está el contador de no leídas de RF-NOT-002 CA1? 07 no tiene una ruta para él. 21c usa el conteo bajo demanda de 07 §1.5 sobre la propia lista: `GET /me/notifications?unread=true&includeTotal=true&limit=1` devuelve `total` (§3). Si el dueño prefiere una ruta propia (`GET /me/notifications/unread-count`), se agrega sin quitar la otra.
> - **`PA-021-14` (no bloquea):** RF-NOT-002 pide "filtro por tipo", y la fila de 07 solo tiene `unread` y `cursor`. 21c no agrega el filtro; cada notificación trae su `eventCode`. Si la bandeja de 21d lo necesita (UX-040 no lo dibuja), se agrega `?eventCode=` (aditivo, con el filtro en el cursor).
> - **`PA-021-15` (no bloquea):** ¿la desconexión (RN-150) difiere también la notificación in-app, o solo su push y su correo? 06 pone `DeliverAfterUtc` en la notificación y RN-150 dice que "se entrega" al abrir la ventana, y los plazos de RN-163 cuentan desde la entrega; 21c no muestra una notificación antes de su `DeliverAfterUtc` (§3). En F1 da igual: 21e escribe el instante de creación hasta BLK-F2-007.
> - **`PA-021-16` (no bloquea 21d; decide 21e):** ¿qué vocabulario tiene `deepLink`? 07 solo dice que push y correo llevan `deepLink` y que la app abre el detalle con `GET /me/notifications/{id}`; 09 §3.2 da a la web las rutas `/mi/…` de las pantallas del trabajador (`/mi/correcciones/{id}` para UX-023, `/mi/documentos` para UX-042). La bandeja web de 21d sigue el enlace tal cual dentro de la web (§4), así que 21e debe escribir rutas que la web tenga (las de 09 §3.2), o el dueño decide una ruta neutral que cada cliente traduzca (la app con su navegación, la web con la suya). Las pruebas de integración de 21c insertan `/correcciones/{id}`, que la web no tiene (abre su página "no encontrada"); da igual mientras nada escriba notificaciones reales. Se asume la ruta de la web de 09 §3.2.

## 1. Núcleo puro (parte 21a)

Todo es código puro dentro del módulo, `internal`: sin EF, sin ASP.NET, sin reloj ni logs. Nada lo usa todavía; 21b, 21c y 21e lo conectan.

| Qué | Dónde | Cómo |
|---|---|---|
| Variable clasificada | `Domain/Templating/TemplateVariable.cs` | Nombre en `snake_case` en español (como las del convenio), tipo (`Text`, `Date`, `Count`, `Choice`, `Url`) y clasificación `Public`, `Personal` o `Sensitive` (05 §10.3, ADR-013). Un `Text` o una `Date` nunca es `Public`: en una notificación un texto libre es un nombre, un motivo o un comentario, y una fecha es un día del registro de alguien (falla cerrado). Un `Choice` tiene claves con el nombre del miembro de la enumeración del evento y etiquetas es-MX de una línea sin llaves. |
| Texto de plantilla | `Domain/Templating/TemplateText.cs` | El subconjunto más pequeño de Liquid: solo `{{ nombre }}`. Sin etiquetas, filtros, propiedades, ciclos, inclusiones ni comentarios, y ninguna llave en el texto literal, así que una plantilla solo lee sus variables declaradas y las variables de un texto son exactamente sus marcas (la prueba de contrato se apoya en eso). Rechaza caracteres de control y de dirección bidireccional; título y asunto son de una línea; máximo 2,000 caracteres. Se arma en una sola pasada: un valor que parece marca se escribe tal cual. |
| Valores | `Domain/Templating/TemplateValues.cs` | Ligados a la definición de un evento: un valor no declarado, de otro tipo o escrito dos veces es un defecto. Fecha "mié 12/11" (día abreviado es-MX y día/mes, sin año), conteo "1,234", elección → su etiqueta, URL absoluta `https` sin usuario ni contraseña, texto de una línea de hasta 200 caracteres sin caracteres de control. |
| Canales | `Domain/NotificationChannel.cs` | `InApp`, `Push`, `Email`. Sin SMS: en el MVP es solo para activación y OTP (RF-NOT-001). |
| Política de contenido | `Domain/Templating/ChannelTemplate.cs` | `ChannelContentPolicy.MayRead`: in-app lee cualquier variable; push y correo solo `Public` (PRV-029, D22, D26). |
| Definición de un evento | `Domain/Templating/NotificationEventDefinition.cs` | Código, id de 09 (`N-07`…), obligatorio, crítico, canales por defecto (siempre con in-app), variables y plantillas por canal. No se construye si push o correo insertan una variable `Personal` o `Sensitive`, si una plantilla inserta una variable no declarada o una declarada no se usa, si falta la plantilla de un canal que el evento alcanza (el correo también cuando push es canal por defecto, porque es su caída) o sobra la de uno que no alcanza, o si el título in-app o el de push insertan variables. `Render` vuelve a revisar la política (defensa en profundidad). |
| Catálogo es-MX | `Templates/NotificationCatalog.cs` | Los siete eventos de F1 (tabla abajo), en el orden de 09 §7.2. Push con título "Jornada" (09 §7.1) y el texto genérico de 09; correo con ese texto de asunto y un cuerpo sin nombre: "Hola:", el texto, "Para ver el detalle, inicia sesión en Jornada:", el enlace y "Por tu privacidad, este correo no incluye datos de tu registro." (ADR-013, D42). |
| Caída de canal | `Domain/Delivery/ChannelFallback.cs` | `Plan`: in-app siempre (es la notificación); push si es canal por defecto, está encendido y hay token activo; si no se intenta queda `Skipped` con su motivo (`ChannelDisabled`, `NoPushToken`) y cae a correo. El correo, por defecto o como caída, queda `Skipped` si está apagado (D58) o no hay dirección. `AfterPush`: marca inválidos los tokens que el proveedor rechazó por eso; si aceptó alguno, `Sent`; si hay fallas que pueden pasar y quedan intentos, `Pending` con esos tokens; si no, `Failed` y cae a correo, salvo que ya haya uno. Con push y correo apagados, todo queda solo in-app. Recibe ids de token, nunca el token. |
| Proyecto de pruebas | `tests/Jornada.Modules.Notifications.Tests` | Nuevo (xUnit v3 y Shouldly, como los demás); `InternalsVisibleTo` en el módulo y entrada en `Jornada.slnx`. Sin paquetes nuevos. |

Catálogo de F1 (09 §7.2; todos "Diferible", así que ninguno es crítico):

| Id | Evento | Para | Canales por defecto | Obligatorio | Título in-app | Push y asunto | Variables |
|---|---|---|---|---|---|---|---|
| N-07 | `CorrectionProposed` | Trabajador | Push, in-app, correo | Sí | Corrección por revisar | Tienes una corrección por revisar | `fecha_jornada`, `enlace` |
| N-08 | `CorrectionReminder` | Trabajador | Push, in-app | Sí | Corrección por vencer | Un cambio en tu registro vence pronto | `fecha_jornada`, `fecha_limite`, `enlace` |
| N-09 | `CorrectionResponded` | Quien la propuso | In-app, correo | No | Respuesta a una corrección | Hay respuesta a una corrección | `respuesta`, `fecha_jornada`, `enlace` |
| N-10 | `CorrectionEmployerResolved` | Trabajador | Push, in-app, correo | Sí | Cambio aplicado sin tu acuerdo | Hay una actualización en tu registro | `fecha_jornada`, `enlace` |
| N-12 | `PunchReviewed` | Trabajador | Push, in-app | No | Registro revisado | Tu registro fue revisado | `enlace` |
| N-14 | `MissingPunchDetected` | Trabajador | Push, in-app | No | Te falta un registro | Te falta un registro | `tipo_registro`, `fecha_jornada`, `enlace` |
| N-25 | `AgreementPending` | Trabajador | Push, in-app | Sí | Convenio por revisar | Tu empresa tiene un documento para ti | `enlace` |

`fecha_jornada`, `fecha_limite`, `respuesta` y `tipo_registro` son `Personal` y solo aparecen in-app (p. ej., "No registraste tu salida del mié 12/11. Puedes solicitar la corrección desde el detalle."); `enlace` es `Public`.

### Fluid

`Fluid.Core` 3.0.1 (MIT) es la versión vigente; para `net10.0` trae `Parlot` 2.5.1 (MIT) y `Microsoft.Extensions.FileProviders.Abstractions` 10.0.0. **No se agrega:** 21a solo necesita escribir variables, y un paquete con dos dependencias transitivas suma su revisión de licencia (D62, G2b), sus *lockfiles* y una superficie de etiquetas y filtros que la prueba de contrato tendría que cerrar. El subconjunto aceptado es Liquid válido que Fluid escribe igual (`PA-021-1`).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La gramática es el subconjunto más pequeño de Liquid (`{{ nombre }}`)**, sin Fluid por ahora (`PA-021-1`).
- `SUPUESTO:` **Los nombres de variable van en `snake_case` en español**, como `{razon_social}` del convenio (BLK-F1-020): la plantilla es texto es-MX que lee el dueño.
- `SUPUESTO:` **Una variable `Text` o `Date` nunca es `Public`**. Es más estricto que 05 §10.3, que solo pide la clasificación; impide que un nombre o una fecha declarados públicos por error lleguen a push o correo.
- `SUPUESTO:` **Todo evento de F1 es in-app**: 05 §10.2 paso 4 crea primero la `Notification` y luego una entrega por canal, y la push y el correo la abren (07: "la app abre el detalle con `GET /me/notifications/{id}`").
- `SUPUESTO:` **El título in-app es el mismo para todas las notificaciones de un evento**, porque 06 lo guarda como clave (`TitleKey`) y las variables en `PayloadJson`; el título de push es "Jornada" (09 §7.1).
- `SUPUESTO:` **Todo evento con push por defecto tiene plantilla de correo**, porque el correo es la caída de una push que no llega (RF-NOT-001 CA2), aunque el correo no sea su canal por defecto.
- `SUPUESTO:` **N-07 usa "Tienes una corrección por revisar"** (02 RF-COR-002 CA1, 05 §10.1) y no el texto de 09 (`PA-021-7`).
- `SUPUESTO:` **El texto in-app usa solo lo que trae el evento** (identificadores, la fecha de la jornada y enumeraciones): sin hora, tipo de cambio, motivo ni nombre; el detalle está en la pantalla que abre el enlace (`PA-021-4`, `PA-021-5`). Una fecha se escribe con su día de la semana, nunca "hoy" (`PA-021-6`).
- `SUPUESTO:` **N-12 es solo la validación** (RN-170): una propuesta de invalidar es una corrección y le llega al trabajador como N-07.
- `SUPUESTO:` **N-25 es el convenio** (`AgreementVersionPublishedV1`); el aviso de privacidad nuevo se agrega cuando tenga su evento.
- `SUPUESTO:` **Ningún evento de F1 es crítico**: 09 §7.2 los marca "Diferible".
- `SUPUESTO:` **Una push que no se intenta (apagada o sin token), que se agota en reintentos o que el proveedor rechaza cae a correo como la del token inválido** (`PA-021-2`); las preferencias de BLK-F2-007 estrecharán esta caída. Una notificación nunca recibe dos correos.
- `SUPUESTO:` **Con varios tokens, la push llegó si el proveedor la aceptó para alguno**; solo se marcan los tokens rechazados por inválidos y solo se reintentan los que tuvieron una falla que puede pasar. El número de intentos es un ajuste operativo, no un parámetro legal.
- `SUPUESTO:` **El motivo de una entrega `Skipped` se guarda en `LastErrorCode`** (06 no tiene columna de motivo): así el registro de entregas de RF-NOT-001 dice por qué alguien solo recibió la notificación in-app.
- `SUPUESTO:` **Push y correo empiezan apagados en todo entorno** (`ChannelSwitches.Off`): correo hasta aprovisionar ACS (D58), push hasta la app y sus cuentas (D60).
- **El catálogo vive en C#**, como el de `DocumentTemplate` de Compliance: lo compila el módulo y lo recorre la prueba de contrato sin leer archivos.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| TST-075 (parte C), PRV-029, D22, D26, ADR-013 (ninguna plantilla de push ni de correo usa `Personal`/`Sensitive`) | `NotificationCatalog`, `ChannelContentPolicy`, `NotificationEventDefinition` | `NotificationCatalogTests.TST_075_no_push_or_email_template_of_the_catalog_uses_a_personal_or_sensitive_variable` (recorre las 13 plantillas de push y correo), `TST_075_a_push_and_an_email_never_carry_a_personal_value_even_when_every_variable_has_one`, `TST_075_the_fixed_text_of_a_push_or_email_has_no_hour_date_or_address`; `NotificationEventDefinitionTests.PRV_029_a_push_or_email_template_that_reads_a_personal_or_sensitive_variable_does_not_build` |
| 05 §10.3 (variables clasificadas, plantillas versionadas en el repositorio) | `TemplateVariable`, `TemplateText`, `TemplateValues` | `TemplateTextTests` (7), `TemplateValuesTests` (11) |
| RF-NOT-003 (subconjunto: por evento, destinatarios, canales por defecto y si es obligatorio; texto genérico), 09 §7.1 y §7.2 | `NotificationCatalog` | `NotificationCatalogTests.Each_event_has_the_channels_the_mandatory_flag_and_the_generic_text_of_09`, `The_catalog_has_each_event_of_F1_once_in_the_order_of_09`, `The_in_app_texts_carry_the_detail_the_events_have`, `The_choices_cover_the_members_of_the_enumerations_of_the_events_they_come_from` |
| RF-NOT-001 CA2 en su parte pura (token inválido → marcado → in-app y correo), 05 §10.2 paso 5, 09 §7.1 regla 6; el CA de punta a punta en 21h | `ChannelFallback` | `ChannelFallbackTests.A_push_rejected_for_an_invalid_token_marks_the_token_and_falls_to_in_app_and_email` y los otros 11 de la clase |
| D58 (correo apagado por bandera → solo in-app) | `ChannelSwitches`, `ChannelFallback` | `ChannelFallbackTests.D58_…` (2), `The_events_of_the_catalog_reach_their_recipients_in_app_only_while_push_and_email_are_off` |

Ninguna prueba lleva el nombre `RF_NOT_00N_CAn_…`: ningún CA de RF-NOT queda cubierto de punta a punta en esta parte, y no se agregan entradas a `tools/gates/implemented-rf.txt` ni a `implemented-sec.txt`.

### Pruebas

- `Jornada.Modules.Notifications.Tests` (proyecto nuevo): 5 clases, 120 casos, todos verdes (`TemplateTextTests` 26, `TemplateValuesTests` 30, `NotificationEventDefinitionTests` 19, `NotificationCatalogTests` 32, `ChannelFallbackTests` 13).
- Mutantes: con `ChannelContentPolicy.MayRead` siempre verdadero y `{{ tipo_registro }} {{ fecha_jornada }}` en la push de N-14 fallan 13 pruebas, entre ellas las dos de TST-075 del catálogo; la prueba de contrato no depende de la guarda del constructor.
- `Jornada.ArchitectureTests` 225 y `Jornada.Repo.Tests` 42, sin cambios y verdes.

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode`: sin errores (el `packages.lock.json` del proyecto nuevo se generó con su propio `dotnet restore`; ningún otro *lockfile* cambió).
- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Notifications.Tests`, `Jornada.ArchitectureTests` y `Jornada.Repo.Tests`: 120, 225 y 42 correctas.
- `python3 .github/scripts/check-pins.py`: código de salida 0.
- `python3 tools/check_rf_tests.py`: "OK: TST-090 cumplido para 21 RF declarado(s)."
- `python3 tools/check_sec_tests.py`: "OK: TST-093 cumplido para 24 requisito(s) declarado(s)."
- `python3 tools/check_banned_packages.py` (también con `--require-assets`): "OK: sin paquetes prohibidos (276 archivo(s) de dependencias revisado(s))."
- Sin pruebas de integración: la parte no toca SQL.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR (los cambios a `docs/normative/v0.4/**` van en un PR de documentación).

- **09 §7.2 N-07:** alinear el texto push con 02 RF-COR-002 CA1 y 05 §10.1 ("Tienes una corrección por revisar"), o al revés (`PA-021-7`).
- **09 §7.2 N-09, N-10, N-12 y N-14 / 02 RF-MAR-010 CA1:** marcar los textos in-app como ejemplos del detalle (que sale de la pantalla que abre el enlace) y cambiar "de hoy" por la fecha con su día (`PA-021-4`…`PA-021-6`).
- **07 API-Notifications:** agregar `GET /me/notifications/{id}` a la tabla (`PA-021-9`).
- **07 §5.2:** agregar a `CorrectionRespondedV1` el usuario que propuso (`PA-021-3`) y, si el dueño lo quiere en el texto, el tipo y la fecha del marcaje a `PunchStatusChangedV1` (`PA-021-5`).
- **05 §10.3:** fijar que una variable de texto libre o de fecha nunca es `Public` y que la gramática admitida es `{{ variable }}` mientras no se adopte Fluid (`PA-021-1`).
- **05 §10.2 / 06 ENT-NotificationDelivery:** decir que una entrega no intentada queda `Skipped` con su motivo en `LastErrorCode` y que la caída a correo cubre también la push no intentada (`PA-021-2`).
- **06 ENT-Notification:** decir si el texto in-app se guarda o se arma al leer desde `TitleKey` y `PayloadJson`, y cómo se versionan las plantillas (`PA-021-10`).
- **11 §3.3:** ruta de las plantillas dentro del proyecto del módulo (`PA-021-12`).
- **10 BLK-F1-021 "Depende de":** BLK-F1-011 solo para push y `DeviceToken` (D60); lo propone el PR #334, pendiente del dueño.

### Rollback

Revertir el PR. Es código puro sin esquema, endpoints, consumidores ni paquetes nuevos; nada lo usa todavía.

## 2. Esquema `notif` (parte 21b)

Las dos tablas de 06 §3.9 con su migración, su RLS y los permisos de su clase. Nada escribe en ellas todavía: 21c lee y marca leídas, 21e inserta las notificaciones con su plan de entregas de 21a, y 21f y 21h mueven las entregas. Sin endpoints, consumidores, *jobs* ni paquetes nuevos.

| Qué | Dónde | Cómo |
|---|---|---|
| `notif.Notification` | `Persistence/Notification.cs`, `Persistence/NotificationsDbContext.cs` | Las columnas de 06 ENT-Notification con el bloque `[C]` (06 §1.4: `CreatedAtUtc`, `CreatedByUserId`, `UpdatedAtUtc`, `UpdatedByUserId`, `RowVersion`). `PK_Notification (Id)` no agrupada; el índice de 06 `(TenantId, RecipientUserId, CreatedAtUtc DESC) INCLUDE (ReadAtUtc)` es el agrupado `CIX_Notification` con `Id DESC` al final (único, orden estable de la lista de 07 y del contador de no leídas de RF-NOT-002 CA1, que leen el mismo rango); `UQ_Notification_TenantId_Id` es lo que referencia una entrega. Los códigos van en `varchar` con intercalación binaria (`Latin1_General_100_BIN2`): un CHECK distingue mayúsculas. |
| `notif.NotificationDelivery` | `Persistence/NotificationDelivery.cs` | Las columnas de 06 ENT-NotificationDelivery. `PK_NotificationDelivery (TenantId, NotificationId, Channel)` agrupada: una entrega por canal. `FK_NotificationDelivery_Notification (TenantId, NotificationId)` → `(TenantId, Id)`, sin cascada: una llave foránea se revisa sin RLS, así que incluye el tenant (MINOR de #120). |
| Vocabulario de los CHECK | `Persistence/NotificationsVocabulary.cs` | Cada CHECK sale del catálogo y los tipos de 21a, no de texto copiado: los siete `EventCode`, el `TitleKey` de cada uno, `IsCritical` igual al de su evento (ninguno de F1 es crítico), el `SubjectType` de cada evento, `Channel` `Push` o `Email`, los cuatro `Status` y los motivos de `Skipped` por canal. Cada CHECK rechaza solo la fila que rompe su regla (`[EventCode] NOT IN (…) OR …`), así que un error 547 nombra la regla rota. Un evento o una versión de plantilla nuevos cambian un CHECK, y `MigrationsModelTests` falla hasta que llega su migración. |
| Asunto | `Domain/NotificationSubject.cs` | `NotificationSubjects.Of(evento)`: correcciones → `PunchCorrection` (`CorrectionId`), N-12 → `Punch` (`PunchId`), N-14 → `MissingPunch` (el `Id` de `MissingPunchDetectedV1`), N-25 → `TimeRecordingAgreementVersion` (`AgreementVersionId`). |
| Clave del título | `NotificationEventDefinition.TemplateVersion`, `.TitleKey` | `TitleKey` = `{EventCode}.v{TemplateVersion}` (`CorrectionProposed.v1`); la versión empieza en 1 y el catálogo de hoy es la 1 (`PA-021-10`). |
| Migración | `Persistence/Migrations/20261213000455_NotificationsAndDeliveries.cs` | Aditiva: crea el esquema, las dos tablas, sus restricciones y el índice; no toca nada existente, así que el código N-1 no la nota (06 §9.1, *expand/contract*). `internal`, como las demás de los módulos. |
| DbMigrator | `src/Hosts/Jornada.DbMigrator/NotificationsSchemaMigration.cs`, `MigratorHost.cs` | Orden 90: después de `req` y antes de `integ` (06 §9.1). Historial en `notif.__EFMigrationsHistory`. |
| RLS | `db/security/010_rls.sql` (sin cambios) | `Security.TenantIsolation` se regenera por introspección: cada tabla con `TenantId` recibe el filtro y los tres predicados de bloqueo sin SQL por tabla. `RlsCoverageTests` (TST-048) lo comprueba para las dos. |
| Clases de tabla | `db/security/table-classes.json` | Las dos `Suppressible` (`SUPUESTO`, abajo): la aplicación lee e inserta y solo actualiza la marca de lectura (`ReadAtUtc`, `UpdatedAtUtc`, `UpdatedByUserId`) y el estado de una entrega (`Status`, `Attempts`, `ProviderMessageId`, `LastErrorCode`, `SentAtUtc`); solo `jornada_retention_role` borra. |
| EF Core | `NotificationsModule.AddNotificationsModule` | `AddTenantDbContext<NotificationsDbContext>("notif")`: el filtro global `Tenant` y el interceptor que fija el tenant al guardar, como en todo módulo. El módulo ahora referencia `Jornada.Infrastructure` (los *lockfiles* que lo usan agregan esa referencia y paquetes que ya estaban en el repositorio). |

### DDL

- `notif.Notification`: `Id`, `TenantId`, `RecipientUserId`, `SubjectId` `uniqueidentifier`; `EventCode varchar(64)`, `TitleKey varchar(96)`, `DeepLink varchar(200)`, `SubjectType varchar(32)` (BIN2); `IsCritical bit`; `PayloadJson nvarchar(max)`; `DeliverAfterUtc`, `ExpiresAtUtc`, `CreatedAtUtc datetime2(3)`; `ReadAtUtc`, `UpdatedAtUtc datetime2(3) NULL`; `CreatedByUserId`, `UpdatedByUserId uniqueidentifier NULL`; `RowVersion rowversion`. CHECK: `CK_Notification_EventCode`, `_TitleKey`, `_IsCritical`, `_Subject`, `_PayloadJson` (`ISJSON(…, OBJECT)`), `_DeepLink`, `_DeliverAfterUtc` (≥ creación), `_ReadAtUtc` (nula o ≥ creación), `_ExpiresAtUtc` (= creación + 90 días).
- `notif.NotificationDelivery`: `TenantId`, `NotificationId uniqueidentifier`; `Channel varchar(8)`, `Status varchar(16)`, `ProviderMessageId varchar(128) NULL`, `LastErrorCode varchar(64) NULL` (BIN2); `Attempts smallint`; `SentAtUtc datetime2(3) NULL`. CHECK: `CK_NotificationDelivery_Channel`, `_Status`, `_Attempts` (≥ 0), `_Sent` (`SentAtUtc` exactamente cuando `Sent`), `_Attempted` (`Sent` y `Failed` con al menos un intento), `_Skipped` (`Skipped` exactamente con un motivo de su canal en `LastErrorCode`), `_LastErrorCode` (letras y dígitos), `_ProviderMessageId` (ASCII visible sin espacios, solo tras un intento).

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **El texto in-app se arma al leer** (`PA-021-10`): no se guarda título ni cuerpo, sino `TitleKey` con la versión de la plantilla y `PayloadJson`, un objeto JSON con los valores de las variables de esa versión, por nombre. Una plantilla que cambia de texto o de variables sube de versión y conserva la anterior mientras haya notificaciones que la usen (90 días). Los valores siguen la clasificación de 21a: `PayloadJson` es **DP** (06), vive en México, solo lo lee in-app el destinatario y nunca va a push, correo, logs ni telemetría. La forma exacta de cada valor (escrito, como "mié 12/11", o crudo) la fija 21e con su prueba, porque es quien lo escribe; el CHECK de 21b solo exige un objeto.
- `SUPUESTO:` **Las dos tablas son `Suppressible`** (06 §5.1 no lista `notif`). No son `Mutable` porque una notificación y sus entregas son el registro de lo que se avisó y por qué canal (RF-NOT-001): la aplicación no lo reescribe ni lo borra. Como en `time.EmployeePunchState` y en el estado de carga de `time.PunchEvidence`, la aplicación actualiza solo sus columnas de estado; el borrado a 90 días es de `jornada_retention_role` (06 §8: "Notificaciones … 90 días, `DELETE`").
- **Nada se borra en 21b** (D28). El borrado a 90 días debe consultar `IsHeld()` antes de suprimir, y el mecanismo de retención legal de BLK-F1-033 (D56) todavía no existe: el PR #371 (33a-1) trajo solo la regla pura `LegalHolds.IsHeld`; los holds guardados (`compl.LegalHold`, 33b-1), la consulta `ILegalHoldQueries.IsHeldAsync` y la tubería única por la que pasa toda supresión (33c) aún no están. Por eso 21b no agrega ni programa ningún *job* de borrado: las filas se conservan de más hasta que existan. El permiso del rol de retención ya está, y la prueba de permisos lo ejercita. Las dos tablas son los almacenes de la categoría `Notifications` que el inventario de BLK-F1-033 deja pendiente en este bloque; su `IPersonalDataHandler` llega cuando 33c fije el contrato, antes de que 21e escriba datos reales (D56).
- `SUPUESTO:` **`ExpiresAtUtc` = `CreatedAtUtc` + 90 días exactos**, con un CHECK de igualdad: R-OPS es retención operativa (06 §1.5), una constante como los 7 días de una exportación, no un parámetro legal. Si BLK-F1-033 la vuelve configurable por tenant, una migración aditiva relaja el CHECK.
- `SUPUESTO:` **`Channel` solo `Push` o `Email`**: in-app es la propia `Notification` y 06 lista también `Sms`, pero en el MVP el SMS es solo de activación y OTP (RF-NOT-001, D58). Agregarlo es relajar el CHECK.
- `SUPUESTO:` **Una entrega `Skipped` lleva su motivo en `LastErrorCode`** (como dijo 21a) y el CHECK acepta solo los motivos de su canal (`Push`: `ChannelDisabled`, `NoPushToken`; `Email`: `ChannelDisabled`, `NoEmailAddress`); un estado distinto de `Skipped` no lleva un motivo de omisión. Una prueba de contrato comprueba que los pares que producen `Plan` y `AfterPush` son exactamente los del CHECK.
- `SUPUESTO:` **Una push `Skipped` puede tener intentos**: la que se quedó sin tokens antes de un reintento (MINOR 4901328531, abajo). `Sent` y `Failed` tienen al menos uno.
- `SUPUESTO:` **`LastErrorCode` es un código de letras y dígitos, nunca el texto del proveedor**, que podría traer una dirección o un token; `ProviderMessageId` es ASCII visible sin espacios y solo existe tras un intento.
- `SUPUESTO:` **`DeepLink` es una ruta dentro de la aplicación**: empieza con `/`, no con `//`, sin `\` y en ASCII visible sin espacios. Nunca una URL absoluta: un enlace de notificación no puede llevar a otro sitio, y la web y la app lo resuelven contra su propio origen. El enlace del correo (`enlace`, 21a) es otra cosa: lo arma 21f con el origen público y el `nid` opaco (`PA-021-11`).
- `SUPUESTO:` **`SubjectType` y `SubjectId` no son nulos**, como en 06 (sin `?`): todo evento de F1 trae el identificador de aquello de lo que avisa, y el CHECK fija el tipo de asunto de cada evento.
- `SUPUESTO:` **`DeliverAfterUtc` ≥ `CreatedAtUtc`**: la desconexión (RN-150) es de BLK-F2-007; hasta entonces 21e escribe el instante de creación.
- **Sin `DeviceToken`**: es de 21h.
- **Sin atributos de datos personales en las entidades**: la convención del repositorio los usa solo en parámetros de log; las entidades documentan en su comentario qué columna es DP (`PayloadJson`). 21b no agrega logs.

### Hallazgos de la revisión de 21a (PR #373), atendidos en 21b

- **MINOR 4901328531 — `ChannelFallback.AfterPush` sin resultados.** Antes rechazaba una lista vacía. Ahora un intento sin resultados (todos los tokens a los que iba se invalidaron antes de enviarlo, por otra push o por el propio destinatario) queda `Skipped` con `NoPushToken` (`PushAttemptDecision.PushSkip`) y cae a correo como en `Plan`: ninguno si la notificación ya tiene uno, y `Skipped` con su motivo si el correo está apagado (D58) o no hay dirección. Sigue rechazando un token repetido. Pruebas: `A_push_left_without_tokens_before_it_is_sent_is_skipped_for_lack_of_a_token_and_falls_to_email` (intentos 1, 2 y 3, comparado con `Plan` sin tokens), `A_push_left_without_tokens_gets_no_second_email_and_without_an_address_its_email_is_skipped_for_that`, `D58_a_push_left_without_tokens_with_email_off_leaves_the_notification_in_app_only` y `An_attempt_reaches_each_token_once_within_its_attempts`.
- **MINOR 4901329142 — `NotificationEventDefinitionTests`, líneas 88 y 89.** Los cinco casos que deben fallar por la regla de plantillas usaban una plantilla in-app que no inserta todas las variables, así que el constructor los rechazaba por "una variable declarada que ninguna plantilla inserta" aunque faltara la regla. Ahora todos usan `InAppWithEverything` y comprueban el mensaje de su regla. Mutantes: con la regla del correo desactivada (`if (false && reachesEmail != email is not null)`) falla la prueba (línea 92); con la de push desactivada, también (línea 86). Restaurado el archivo, es idéntico al de antes de mutar.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 06 ENT-Notification, ENT-NotificationDelivery, §3.9 | `NotificationsDbContext`, `NotificationsVocabulary`, migración `NotificationsAndDeliveries` | `NotificationSchemaTests.A_notification_keeps_an_event_of_the_catalog_…`, `A_delivery_is_one_per_channel_of_a_notification_…`; `NotificationsVocabularyTests` (5) |
| SEC-002, TST-048, TST-049 (RLS por `SESSION_CONTEXT`, sin tenant no se ve nada) | RLS por introspección, filtro de EF | `RlsCoverageTests.SEC_002_the_migrator_covers_every_tenant_table_…`, `NotificationSchemaTests.SEC_002_the_notifications_and_deliveries_of_a_tenant_are_invisible_…` (TST-049), `EF_Core_writes_a_notification_with_its_deliveries_for_the_tenant_of_the_scope_…` |
| SEC-005, 06 §5.1 (clases de tabla), 06 §8 (borrado a 90 días por el rol de retención) | `table-classes.json` | `NotificationSchemaTests.SEC_005_of_a_notification_only_its_read_mark_and_the_status_of_its_deliveries_change_…` |
| RF-NOT-001 CA2 en su parte pura (el registro de entregas dice por qué solo llegó in-app) | `ChannelFallback`, `NotificationsVocabulary.SkipReasons` | `NotificationsVocabularyTests.The_reasons_a_delivery_of_each_channel_is_skipped_for_are_exactly_those_the_fall_of_channel_gives_it`, las de la MINOR 4901328531 |
| 06 §9.1 (orden del migrador) | `NotificationsSchemaMigration` | `OidcClientRegistrationTests` (orden de las migraciones), `MigrationsModelTests` |

Igual que en 21a, ningún CA de RF-NOT queda cubierto de punta a punta: sin entradas nuevas en `tools/gates/implemented-rf.txt` ni en `implemented-sec.txt`.

### Pruebas

- `Jornada.Modules.Notifications.Tests`: 131 casos, todos verdes (`ChannelFallbackTests` 18, `NotificationEventDefinitionTests` 20, `NotificationsVocabularyTests` 5 nueva, `NotificationCatalogTests` 32, `TemplateTextTests` 26, `TemplateValuesTests` 30).
- `Jornada.ArchitectureTests` 225 y `Jornada.Api.Tests` 305 (el contenedor de la API y del Worker con el contexto nuevo), verdes.
- `Jornada.IntegrationTests`: `NotificationSchemaTests` (5, nueva) y los cambios a `RlsCoverageTests`, `OidcClientRegistrationTests`, `MigrationsModelTests` y `TestDatabase` compilan con `-warnaserror`, pero **no se corrieron localmente (Docker no disponible); los corre el job Backend de CI**. Sin base de datos se comprobó que el modelo coincide con la migración (`dotnet ef migrations has-pending-model-changes`: "No changes have been made to the model since the last migration") y se revisó el script SQL que genera.

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode`: sin errores.
- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Notifications.Tests`, `Jornada.ArchitectureTests` y `Jornada.Api.Tests`: 131, 225 y 305 correctas.
- `python3 tools/check_expand_contract.py --base origin/main --head HEAD`: "Migraciones nuevas revisadas: 1; hallazgos: 0; avisos de contract: 0."
- `python3 .github/scripts/check-pins.py`: código de salida 0.
- `python3 tools/check_rf_tests.py`: "OK: TST-090 cumplido para 24 RF declarado(s)."
- `python3 tools/check_sec_tests.py`: "OK: TST-093 cumplido para 24 requisito(s) declarado(s)."
- `python3 tools/check_banned_packages.py` (también con `--require-assets`): "OK: sin paquetes prohibidos (276 archivo(s) de dependencias revisado(s))."
- `python3 tools/check_conventional_commits.py --base origin/main --head HEAD --pr-title "[BLK-F1-021] Esquema notif: notificaciones y entregas (21b)"`: "OK: convención de commits y título del PR cumplidas."

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **06 §5.1:** agregar `notif.Notification` (actualiza `ReadAtUtc`) y `notif.NotificationDelivery` (actualiza su estado) a `Suppressible`.
- **06 ENT-Notification:** `TitleKey` = `{EventCode}.v{versión}` y `PayloadJson` = los valores de las variables de esa versión, el texto se arma al leer (`PA-021-10`); `DeepLink` es una ruta de la aplicación; el vocabulario de `SubjectType`; el índice agrupado con `Id DESC`.
- **06 ENT-NotificationDelivery:** `Channel` sin `Sms` en el MVP; el motivo de `Skipped` en `LastErrorCode` (ya propuesto en 21a, `PA-021-2`); `LastErrorCode` es un código, nunca el texto del proveedor.

### Rollback

Revertir el PR y, si ya se aplicó en un entorno, dejar el esquema: la migración es aditiva y nada fuera del módulo lo lee. Las tablas vacías no estorban al código N-1; una migración posterior puede quitarlas (*contract*) si el bloque se abandona.

## 3. API del centro in-app (parte 21c)

Las cuatro operaciones de 07 API-Notifications sobre las notificaciones de la propia persona, con el texto completo armado al leer (`PA-021-10`) y el contador de no leídas. Nada escribe notificaciones todavía (21e); las pruebas las insertan en SQL como las escribirá 21e. Sin esquema nuevo, migraciones, consumidores, *jobs* ni paquetes nuevos.

| Operación | `operationId` | Permiso (`x-permission`) | `x-roles` | Cuota | Respuesta |
|---|---|---|---|---|---|
| `GET /api/v1/me/notifications?unread=&includeTotal=&limit=&cursor=` | `MyNotifications_List` | `Notification.ManageOwn` | EMP, MGR, HR, ADM, PAY, AUD, DEV, EXE | `read` (por persona, 600/min) | 200 `MyNotificationPage` (`items`, `nextCursor`, `total`); 400 `ValidationFailed` (`limit`, `cursor`) |
| `GET /api/v1/me/notifications/{notificationId}` | `MyNotifications_Get` | `Notification.ManageOwn` | ídem | `read` | 200 `MyNotificationView`; 404 |
| `POST /api/v1/me/notifications/{notificationId}/read` | `MyNotifications_MarkRead` | `Notification.ManageOwn` | ídem | ninguna (`SUPUESTO`, abajo) | 200 `MyNotificationView`; 404 |
| `POST /api/v1/me/notifications/read-all` | `MyNotifications_MarkAllRead` | `Notification.ManageOwn` | ídem | ninguna | 204 |

Las cuatro con `x-rf: [RF-NOT-002]` y `x-sec: [SEC-002, SEC-003, SEC-028, SEC-029]`. El permiso ya estaba en `PermissionMatrix` (`Writes(NotificationManageOwn, "API-Notifications", Own())`, la fila S de 07 §2.3 para "Todos"); `x-roles` sale de la matriz, sin KSK, PLA ni SUP. Sin cambios a la matriz ni a su versión.

| Qué | Dónde | Cómo |
|---|---|---|
| Endpoints | `Center/MyNotificationEndpoints.cs`, `NotificationsModule.MapNotificationsEndpoints` | `MapGroup("/api/v1")` con la etiqueta `API-Notifications`; cada uno con `RequiredPermissionMetadata` y `ContractExtensions` (denegado por defecto, SEC-028), resumen y descripción es-MX. El usuario sale del `sub` del token; el tenant, del contexto de la petición (filtro de EF `Tenant` y RLS). `Cache-Control: no-store` en las tres que devuelven texto (07 §1.10: datos personales). |
| Qué ve la persona | `Center/MyNotifications.cs` (`VisibleTo`) | `RecipientUserId` = la persona, `DeliverAfterUtc` ≤ ahora y `ExpiresAtUtc` > ahora, en el tenant del token. Lo usan las cuatro operaciones, así que lo que no se lista tampoco se abre ni se marca. |
| Vista | `MyNotifications.View`, `MyNotificationView` | `id`, `eventCode`, `title`, `body`, `deepLink`, `createdAt` y `readAt` (RFC 3339 en UTC con milisegundos, 07 `Instant`). Sin `subjectType`, `subjectId`, `isCritical` ni `payload`: la pantalla que abre el enlace trae el detalle. |
| Lista | `Center/ListMyNotifications.cs` | El orden del índice agrupado `CIX_Notification` (`CreatedAtUtc DESC, Id DESC`), así que una página es un *seek* del rango de la persona. `limit` de 1 a 200, 50 sin él. Cursor `NameCursor` con los *ticks* de `CreatedAtUtc` y el `Id` de la última fila, ligado al filtro `unread` (`list=me-notifications&unread=…`); otro filtro o un cursor que no decodifica → 400 en `cursor`. `includeTotal=true` cuenta con los mismos filtros, antes del cursor. |
| Detalle | `Center/GetMyNotification.cs` | La misma vista; no marca leída. 404 `NotFound` igual para la de otra persona, de otro tenant, diferida, vencida o inexistente (07 §1.3). |
| Marcar leída y todas | `Center/MarkMyNotificationsRead.cs` | Un `UPDATE` (`ExecuteUpdateAsync`) por llamada, dentro de la transacción del comando, que escribe solo `ReadAtUtc`, `UpdatedAtUtc` y `UpdatedByUserId` (las columnas que `table-classes.json` deja actualizar a la aplicación) con la hora del `IClock` de NodaTime cortada al milisegundo de las columnas, y solo en filas visibles con `ReadAtUtc IS NULL`: repetir no cambia nada y conserva la primera hora (idempotente sin `Idempotency-Key`, 07 "Idem —"). La de una sola vuelve a leer la fila y responde la vista. |
| Texto al leer | `Center/NotificationTexts.cs` | La plantilla in-app que nombra `TitleKey` en `NotificationCatalog.All`, con los valores de `PayloadJson`. Si no se puede armar, la notificación se lista igual con texto genérico (abajo). El motivo va al log como enumeración (`UnreadableText`, EventId 2101), nunca el *payload*, sus valores ni un id (SEC-047). |
| Formato de `PayloadJson` | `Domain/Templating/NotificationPayload.cs` | Fijado aquí (abajo); 21e lo escribe así. Se lee con `JsonDocument` (profundidad máxima 4, miembros repetidos rechazados) y cada valor pasa por las mismas revisiones de `TemplateValues` que al escribirlo. |
| Contrato | `openapi/v1.json`, `packages/api-client/src/generated/**` | Regenerados: el build de `Jornada.Api` escribe el documento y `pnpm --filter @jornada/api-client generate` el cliente (hooks y Zod de `api-notifications`, modelos `MyNotificationPage`, `MyNotificationView`, `MyNotificationsListParams`). |
| Pruebas de integración | `tests/Jornada.IntegrationTests/Support/ApiServer.cs`, `Tst050/OperationFixtures.cs`, `Tst050/Tst050Tests.cs` | `ApiServer` ahora migra `notif` (orden 90, como el migrador). TST-050: un *fixture* por operación (la lista y "todas" sin id; detalle y marcar con una notificación de la persona del trabajador que es quien llama, `SeedOwned` por `MemberOfAsync`, y de otra persona para la matriz de roles) y las dos operaciones con id en la lista de SEC-003. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **Formato de `PayloadJson`** (21b lo dejaba a 21e, §2; lo fija el primer lector): un objeto JSON con un miembro por variable, por su nombre, con el valor **crudo**, nunca el escrito, para que lo escriba la plantilla de la versión de la notificación. `Text`: cadena; `Date`: cadena `AAAA-MM-DD` (07 §1.5), la fecha ya en la zona que le da sentido (se escribe "mié 12/11"); `Count`: entero JSON ≥ 0; `Choice`: la clave (`ClockOut`), que se escribe con su etiqueta; `Url`: cadena `https` absoluta. Solo se leen las variables de la plantilla in-app; los demás miembros (el `enlace` del correo, uno de otra versión) se ignoran. Coincide con lo que 21b ya insertaba en sus pruebas (`{"fecha_jornada":"2027-07-14"}`).
- `SUPUESTO:` **Una notificación cuyo texto no se puede armar se lista igual**, nunca se oculta ni hace fallar la lista: ocultarla perdería un aviso obligatorio (una corrección por responder, RN-163) y un 500 se llevaría el resto del centro. Conserva su enlace, sus fechas y su marca de lectura. Con `TitleKey` conocido y valores que no se leen: el título de su plantilla (un título in-app no inserta variables) y el cuerpo genérico "Ábrela para ver el detalle."; con `TitleKey` desconocido: "Tienes una notificación" y el mismo cuerpo. Ningún valor del *payload* se muestra ni se registra. El CHECK `CK_Notification_TitleKey` de 21b impide guardar una clave desconocida mientras el código que la escribe sea el que la lee; solo la ve el código N-1 leyendo una notificación escrita con una plantilla de la versión siguiente (*expand/contract*, ADR-016), que es lo que simula la prueba de integración quitando el CHECK.
- `SUPUESTO:` **Visibilidad**: solo las entregadas (`DeliverAfterUtc` ≤ ahora; `PA-021-15`) y no vencidas (`ExpiresAtUtc` > ahora: el borrado a 90 días llega con BLK-F1-033, y mientras tanto una vencida ya no existe para su destinatario). "Marcar todas" marca las que la persona ve en ese instante; una diferida llega después sin leer.
- `SUPUESTO:` **El contador de la campana es el conteo de 07 §1.5** (`unread=true&includeTotal=true`, `PA-021-13`), no una ruta nueva. Las notificaciones de una persona viven 90 días, unas pocas al día, muy por debajo del tope de 10,000 de 07 §1.5, y se cuentan sobre el mismo rango del índice agrupado. Sin `includeTotal`, `total` es `null`.
- `SUPUESTO:` **`unread` tiene tres valores**: `true` lista las no leídas, `false` las leídas y sin él todas (RF-NOT-002: "Leídas y no leídas"). `includeTotal` y `limit` no cambian filas, así que no entran al cursor.
- `SUPUESTO:` **Abrir el detalle (`GET`) no marca leída**: un GET es seguro (RFC 9110 §9.2.1) y una vista previa o un reintento no deben cambiar nada. La app marca leída al abrir (UX-040: "abrir notificación (la marca leída)") con `POST …/read`, que responde la misma vista.
- `SUPUESTO:` **Ruta `/me/notifications/{notificationId}`**: 07 escribe `{id}`; el repositorio nombra cada parámetro de ruta por su recurso (`{correctionId}`, `{versionId}`), y la suite TST-050 los reconoce por su formato `uuid`. Existe por `PA-021-9`.
- `SUPUESTO:` **`POST …/read-all` responde 204** sin cuerpo (07 no fija la respuesta): la app vuelve a leer el contador. **`POST …/{id}/read` responde 200 con la vista**, la misma del detalle.
- `SUPUESTO:` **Las dos escrituras no llevan cuota del host**: la de las escrituras en 07 §1.7 es `tenant-write`, que el host aún no tiene (las limita el WAF, SEC-055, como las demás escrituras de los tenants fuera de `punch-online` y `exports`). Se suman cuando exista, con su prueba del 429. Las lecturas van a `read`, como `GET /team/today`.
- `SUPUESTO:` **La hora del servidor se corta al milisegundo** antes de usarla: el mismo instante filtra la fila (`DeliverAfterUtc` ≤ ahora) y se escribe como `ReadAtUtc`, así que `CK_Notification_ReadAtUtc` (≥ creación) siempre se cumple y lo que responde la API es lo que quedó guardado.
- **Sin auditoría propia**: marcar leída no es un cambio de configuración ni del registro (SEC-045); el `AuditBehavior` deja, como en todo comando, el tipo y el resultado.
- **Sin `RF_NOT_002_CA1_…`**: el CA1 es "el ícono muestra 3 y cada una se marca leída al abrirla", y el ícono y abrir son de la web (21d). Las pruebas de 21c llevan nombres descriptivos; sin entradas nuevas en `tools/gates/implemented-rf.txt` (RF-NOT-002 tampoco tiene todavía el filtro por tipo, `PA-021-14`).

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| 07 API-Notifications (`GET /me/notifications?unread=&cursor=`, `POST …/{id}/read`, `POST …/read-all`), `PA-021-9` (`GET …/{id}`) | `MyNotificationEndpoints`, `ListMyNotificationsHandler`, `GetMyNotificationHandler`, `MarkMyNotificationsReadHandler` | `NotificationCenterTests.The_center_lists_only_the_own_delivered_notifications_newest_first_by_pages_…`; `OpenApiDocumentTests.The_in_app_center_is_of_every_role_over_itself_…` |
| RF-NOT-002 (leídas y no leídas, contador; CA1 en su parte de API: 3 no leídas → `total` 3, se marca leída al abrir) | `ListMyNotificationsQuery.Unread`, `IncludeTotal`; `MarkMyNotificationReadCommand` | `NotificationCenterTests.The_center_lists_only_…` (contador 3 tras marcar dos, pestañas `unread=true/false`) |
| `PA-021-10` (texto al leer), 06 ENT-Notification `TitleKey`/`PayloadJson` | `NotificationTexts`, `NotificationPayload` | `NotificationTextsTests` (12), `NotificationPayloadTests` (29); `NotificationCenterTests.A_notification_whose_text_cannot_be_built_is_still_listed_…` |
| 07 §1.5 (cursor, `limit`, `includeTotal`, 400 con otro filtro) | `ListMyNotificationsHandler.Filters`, `.After`, `ListMyNotificationsValidator` | `MyNotificationsPageTests` (12); `NotificationCenterTests.The_center_lists_only_…` |
| SEC-002, SEC-003 (aislamiento por tenant y por persona; 404 sin datos) | `VisibleTo`, filtro `Tenant`, RLS | `NotificationCenterTests.SEC_003_a_person_of_two_tenants_sees_and_marks_in_each_only_…`; TST-050 `SEC_003_an_operation_with_ids_answers_404_to_the_ids_of_another_tenant` (con `MyNotifications_Get` y `MyNotifications_MarkRead`) |
| SEC-028, SEC-029 (permiso declarado, matriz) | `RequiredPermissionMetadata(Permissions.NotificationManageOwn)` | TST-050 `TST_050_every_operation_of_the_document_has_a_fixture_…` y `SEC_029_each_role_is_refused_…`; `PermissionConventionTests.SEC_028_every_endpoint_of_the_host_that_declares_a_permission_requires_it_…`; `OpenApiDocumentTests.Every_operation_declares_its_rf_sec_and_roles_…` |
| SEC-005, `table-classes.json` (solo la marca de lectura) | `MarkMyNotificationsReadHandler.MarkAsync` | `NotificationCenterTests.The_center_lists_only_…` (`ReadAtUtc`, `UpdatedAtUtc`, `UpdatedByUserId` leídos de la fila); 21b `SEC_005_of_a_notification_only_its_read_mark_…` |
| 07 §1.7 (`read`), §1.10 (`no-store`) | `.RequireRateLimiting(RateLimitPolicies.Read)`, `.NoStore()` | `OpenApiDocumentTests.The_in_app_center_is_of_every_role_over_itself_…`, `.The_online_punch_declares_its_rate_limit_policy_and_every_policy_its_429`; `NotificationCenterTests` (cabecera `Cache-Control`) |
| SEC-047 (sin datos personales en logs) | `MyNotifications.LogGenericText` (solo la enumeración) | `ArchitectureTests` R8 (parámetros de log clasificados) |

### Pruebas

- `Jornada.Modules.Notifications.Tests`: 184 casos, todos verdes (53 nuevos: `NotificationPayloadTests` 29, `NotificationTextsTests` 12, `MyNotificationsPageTests` 12).
- `Jornada.Api.Tests`: 306, verdes (una nueva en `OpenApiDocumentTests`; `The_document_generated_in_memory_matches_the_versioned_openapi_v1_json` comprueba el documento regenerado).
- `Jornada.ArchitectureTests`: 225, verdes.
- `Jornada.IntegrationTests`: `NotificationCenterTests` (3, nueva), los *fixtures* de TST-050 y la migración de `notif` en `ApiServer` compilan con `-warnaserror`, pero **no se corrieron localmente (Docker no disponible); los corre el job Backend de CI**. Eso incluye las tres pruebas de TST-050 (`TST_050_every_operation_…`, `SEC_029_…`, `SEC_003_…`) con las cuatro operaciones nuevas y toda prueba que levanta `ApiServer`, que ahora también migra `notif`.
- `packages/api-client`: `pnpm -r typecheck`, `pnpm -r lint`, `pnpm run format:check` y `pnpm --filter @jornada/api-client test` (61) verdes; regenerar dos veces da el mismo resultado.

### Comandos y evidencia

- `dotnet restore Jornada.slnx --locked-mode`: sin errores; sin cambios en los *lockfiles*.
- `dotnet build Jornada.slnx -c Release --no-restore -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test` de `Jornada.Modules.Notifications.Tests`, `Jornada.Api.Tests` y `Jornada.ArchitectureTests`: 184, 306 y 225 correctas.
- `pnpm install --frozen-lockfile`, `pnpm --filter @jornada/api-client generate` y `git diff --exit-code -- packages/api-client/src/generated` tras el commit: sin diferencias.
- `python3 tools/check_rf_tests.py`: "OK: TST-090 cumplido para 24 RF declarado(s)."
- `python3 tools/check_sec_tests.py`: "OK: TST-093 cumplido para 24 requisito(s) declarado(s)."
- `python3 tools/check_banned_packages.py` (también con `--require-assets`): "OK: sin paquetes prohibidos (276 archivo(s) de dependencias revisado(s))."
- `python3 .github/scripts/check-pins.py`: código de salida 0.
- `python3 tools/check_expand_contract.py --base origin/blk/f1-021-esquema-notif --head HEAD`: "Migraciones nuevas revisadas: 0; hallazgos: 0; avisos de contract: 0."
- `python3 tools/check_conventional_commits.py --base origin/blk/f1-021-esquema-notif --head HEAD --pr-title "[BLK-F1-021] API del centro de notificaciones in-app (21c)"`: "OK: convención de commits y título del PR cumplidas."

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **07 API-Notifications:** agregar `GET /me/notifications/{id}` a la tabla (`PA-021-9`, ya propuesto en 21a); la respuesta de `POST …/{id}/read` (la notificación) y de `POST …/read-all` (204); `unread` con tres valores; el contador como `?unread=true&includeTotal=true` o la ruta que el dueño elija (`PA-021-13`); y, si se quiere, el filtro por tipo `?eventCode=` (`PA-021-14`).
- **07 §1.7:** decir qué operaciones de API-Notifications van a `read` (las lecturas) y a `tenant-write` (las escrituras); y que `tenant-write` todavía no existe en el host.
- **06 ENT-Notification:** el formato de `PayloadJson` (valores crudos por nombre de variable: fecha `AAAA-MM-DD`, clave de la elección, entero, URL `https`), y que el texto in-app se arma al leer con el título de la plantilla y un cuerpo genérico si los valores no se leen (`PA-021-10`).
- **03 RN-150 / 06 ENT-Notification `DeliverAfterUtc`:** decir si la desconexión difiere también la notificación in-app (`PA-021-15`).
- **02 RF-NOT-002:** separar el CA1 en su parte de API (contador y marca al abrir) y su parte de web (el ícono), para que una prueba de la API pueda nombrarlo.

### Rollback

Revertir el PR. No hay migración ni cambio de esquema: las tablas de 21b quedan como estaban y nada fuera del módulo usa los endpoints (la web llega en 21d). El cliente generado vuelve a su versión anterior con el mismo `revert`. Si alguien ya marcó leídas en un entorno, esas marcas quedan y no estorban al código anterior.

## 4. Web: la campana y la bandeja de UX-040 (parte 21d)

La campana del encabezado y la pestaña Bandeja de UX-040 en la web, sobre la API de 21c con el cliente generado (`useMyNotificationsList`, `useMyNotificationsMarkRead`, `useMyNotificationsMarkAllRead`; ningún `fetch` a mano). Sin endpoints, esquema, migraciones ni paquetes nuevos. La pestaña Preferencias es de BLK-F2-007 y el filtro por tipo espera `PA-021-14`: ninguno se dibuja. La web no es la barrera: la API responde a cada persona solo lo suyo (RLS, filtro `Tenant`, `RecipientUserId`, 21c).

| Qué | Dónde | Cómo |
|---|---|---|
| Campana | `apps/web/src/pages/notifications/NotificationBell.tsx`, `apps/web/src/app/Shell.tsx` | Un enlace a `/mi/notificaciones` en el encabezado de todas las páginas ("Tu cuenta"), con el ícono, el texto visible "Notificaciones" y el número en una insignia (de 99 en adelante, "99+"). Su nombre accesible es "3 notificaciones sin leer", en singular con una ("1 notificación sin leer") y solo "Notificaciones" sin ninguna o mientras no se sabe. `aria-current="page"` en la bandeja. El *shell* la muestra a quien tiene `Notification.ManageOwn` (todos los roles de un tenant sobre sí mismos; nunca la plataforma). |
| Contador | `notifications.ts` (`useUnreadCount`, `unreadLabel`, `badgeText`, `unreadCountOf`) | El conteo de 07 §1.5 que dejó 21c (`?unread=true&includeTotal=true&limit=1`, `PA-021-13`), `total` como número o como texto. Se vuelve a leer al volver a la página (`refetchOnWindowFocus: 'always'`) y cada minuto mientras está abierta; sin *socket*. |
| Anuncio | `NotificationBell.tsx` | Una región `status` oculta dice la etiqueta nueva cuando el número **sube** (llegó una notificación con la página abierta); nada en la primera lectura ni cuando baja, y al bajar se vacía para no quedarse con un número que ya no es cierto. |
| Ruta | `apps/web/src/app/App.tsx` | `mi/notificaciones` (09 §3.2) dentro de `RequireOwnPermission` con `Notification.ManageOwn`: sin él, la página "Sin acceso" y ninguna lectura. Sin entrada de menú: la campana es la entrada. |
| Bandeja | `NotificationsPage.tsx` | De la más reciente a la más antigua, 50 por página con "Cargar más notificaciones" (el `nextCursor` de la API). Cada notificación es un botón con el ícono de su tipo, su título (negritas si no está leída), "Sin leer" en palabras con un punto (nunca solo el peso o el color), el texto completo y cuándo llegó en `<time>`. Filtro "Mostrar": Todas, Sin leer, Leídas (`unread` sin valor, `true`, `false`). Estados de 09 §2.5: cargando (filas), error con su código de soporte y "Reintentar", y vacío por filtro ("No tienes notificaciones.", "No tienes notificaciones sin leer.", "No tienes notificaciones leídas."). |
| Abrir | `NotificationsPage.tsx` (`open`), `notifications.ts` (`internalRoute`) | Primero `POST …/{id}/read`; solo con su respuesta se vuelven a leer el contador y la lista y se sigue el enlace con el *router* de la web. Mientras se marca, la notificación está ocupada (`aria-busy`) y las demás esperan. Si falla: la persona se queda con el error, su código y "Reintentar"; un 404 dice "Esa notificación ya no está disponible." y vuelve a leer la lista. |
| Solo rutas de la web | `internalRoute` | Solo una ruta ASCII visible que empieza con exactamente una `/` y sin `\` (la regla de `CK_Notification_DeepLink`, 21b): nunca una URL absoluta, `//host`, `/\host`, `javascript:` o una ruta relativa. Una ruta así siempre resuelve al mismo origen. Lo demás no se sigue (abajo). |
| Marcar todo | `NotificationsPage.tsx` | "Marcar todo como leído" (solo con alguna sin leer) → `POST …/read-all` y se vuelven a leer el contador y la lista; el resultado, "Listo: marcamos todas tus notificaciones como leídas.", toma el foco (el botón desaparece con él). Si falla, una alerta con su código y el botón sigue. |
| Hora | `notifications.ts` (`arrivedAt`) | Relativa con la hora del servidor (`serverNow`): "Hace un momento", "Hace 5 min", "Hace 3 h", "Hace 2 días"; desde los 7 días, "El 06/12/2026" en la zona de referencia de la web (`America/Mexico_City`, la de la exportación para la autoridad), y la página lo dice ("Las fechas son de la Ciudad de México.") cuando muestra alguna. |
| Textos | `packages/i18n/src/es-MX.ts` (`app.notifications`, `page.notifications`) | Todos los textos visibles; plurales con la convención del repositorio (`_other`). |
| Siembra E2E | `tests/Jornada.E2E.Seed/Program.cs` | Tres notificaciones sin leer del trabajador en `notif.Notification`, como las escribirán los productores de 21e: N-14 (`MissingPunchDetected.v1`, `/mi`), N-12 (`PunchReviewed.v1`, `/mi`) y N-25 (`AgreementPending.v1`, `/mi/documentos`), creadas hace 10, 20 y 30 min. SQL de la siembra en el tenant (`ExecuteInTenantAsync`), sin endpoint nuevo: nada de producción escribe notificaciones todavía. |
| E2E | `tests/e2e/specs/web-notifications.spec.ts`, `tests/e2e/README.md` | El trabajador ve "3 notificaciones sin leer" en "Mi jornada", abre la bandeja (axe y captura a 360 y 1280 px), abre el convenio con el ratón (→ "Mis documentos", la campana en 2) y el marcaje revisado con el teclado (→ "Mi jornada", "1 notificación sin leer"), marca todo como leído (la campana en "Notificaciones", axe y captura) y filtra "Sin leer" (estado vacío, axe); la API confirma `total` 0 y las tres leídas. |

### Decisiones y `SUPUESTO:`

- `SUPUESTO:` **La campana es la entrada a la bandeja** para todo el que tiene `Notification.ManageOwn`, en `/mi/notificaciones` (09 §3.2), sin entrada propia en el menú: 09 §3.1 la pone en el encabezado de todas las pestañas de la app y la web del trabajador tiene sus mismas pantallas (§3.2); el "Mis notificaciones (UX-040)" de la web de jefes (§3.4) es ese mismo enlace. Si el dueño quiere además la entrada del menú, se agrega sin quitar la campana.
- `SUPUESTO:` **Refresco al volver a la página y cada minuto**, sin *socket* ni *push* a la web (D60 y 21c no tienen canal en vivo). Un minuto es un tope de demora razonable para avisos diferibles (09 §7.2 marca "Diferible" todos los de F1) y una consulta al minuto por pestaña abierta cabe de sobra en la cuota `read` (600/min por persona).
- `SUPUESTO:` **Se anuncia solo una subida del contador** (09 §8.2: "resultados importantes", nunca contadores de tiempo); la primera lectura y las bajadas no se anuncian.
- `SUPUESTO:` **Un enlace que no es ruta de la web no se sigue ni se marca leído**: la notificación queda sin leer y la página dice "No podemos abrir la pantalla de esta notificación desde aquí. La dejamos sin leer para que no se te pase." Es lo conservador: marcarla perdería el aviso de algo que la persona quizá debe hacer (una corrección por responder, RN-163) sin haberle mostrado la pantalla. La API ya impide guardar otra cosa (21b), así que solo pasaría con datos corruptos.
- `SUPUESTO:` **Se navega solo después de marcar**, nunca en paralelo: UX-040 dice "abrir notificación (la marca leída)", y navegar antes dejaría a la persona en la pantalla con la notificación sin leer si el `POST` falla. Si falla, se queda en la bandeja con "Reintentar".
- `SUPUESTO:` **La tarjeta entera es la acción rápida**: abrir lleva a la pantalla del asunto (UX-040: "acciones rápidas que abren la pantalla correspondiente"). Botones con verbo por tipo ("Revisar", "Responder") esperan a que 21e fije los enlaces de cada evento (`PA-021-16`); hoy todos abren igual.
- `SUPUESTO:` **Filtro por lectura** (Todas, Sin leer, Leídas): RF-NOT-002 "Leídas y no leídas", con el `unread` de tres valores de 21c. El filtro por tipo no se dibuja (`PA-021-14`).
- `SUPUESTO:` **Hora relativa con el reloj del servidor**, y fecha absoluta desde los 7 días en la zona de referencia de la web con su aviso en la página: la API no dice la zona de la persona (como en la exportación para la autoridad), y "Hace 9 días" se lee peor que una fecha. Una hora en el futuro (relojes desfasados) se muestra "Hace un momento".
- `SUPUESTO:` **"99+" en la insignia** con el número exacto en el nombre accesible: la insignia no crece sin límite en 360 px y el lector de pantalla oye el número real.
- **El nombre accesible es un texto para lectores de pantalla, no un `aria-label`** (hallazgo del primer CI de este PR): con `aria-label="3 notificaciones sin leer"` sobre el texto visible "Notificaciones" y la insignia "3", axe marca `label-content-name-mismatch` (*serious*, WCAG 2.5.3) porque el nombre no contiene "Notificaciones3" en su orden, y ocultar solo la insignia con `aria-hidden` no cambia lo que axe lee como visible. El enlace lleva ahora su nombre en un `sr-only` ("3 notificaciones sin leer", tal como pide UX-040) y "Notificaciones" y la insignia con `aria-hidden`; el nombre sigue conteniendo la palabra visible "notificaciones", así que quien la dice a un control por voz llega al enlace. La prueba `is in the header of every page …` exige que el enlace no tenga `aria-label`.
- **Texto genérico**: una notificación cuyo texto la API no pudo armar (21c: "Tienes una notificación", "Ábrela para ver el detalle.", un `eventCode` que la web no conoce) se muestra y se abre como cualquier otra, con el ícono genérico de la campana.

### Hallazgo de la revisión de 21c (PR #385), atendido en 21d

- **MINOR (hilo 4901910887):** la prueba del cursor rechazado solo tenía un número de 20 cifras (`99999999999999999999`), que ya rechaza el tope de longitud, así que la comprobación `ticks > DateTime.MaxValue.Ticks` de `ListMyNotificationsHandler.After` no tenía prueba. `MyNotificationsPageTests.A_cursor_of_another_filter_or_list_or_that_does_not_decode_is_refused_with_its_field` agrega `4000000000000000000`: 19 cifras, cabe en un `long` y pasa del último *tick* de `DateTime`. Mutación: sin `|| ticks > DateTime.MaxValue.Ticks`, esa prueba falla (`ArgumentOutOfRangeException` al construir el `DateTime`); restaurada, 184 de 184.

### Hallazgo de la revisión de 21d (PR #390), atendido en un PR aparte

- **MINOR 4908647350 — la bandeja se quedaba ocupada al abrir un enlace a sí misma.** Tras guardar la marca, `open` seguía la ruta sin volver `opening` a `null`, suponiendo que `navigate` siempre desmonta la página. Un `deepLink` a la misma ruta (`/mi/notificaciones` o `/mi/notificaciones?x=1`, válido para `internalRoute` y para `CK_Notification_DeepLink`) no la desmonta, y todas las tarjetas se quedaban deshabilitadas, con `aria-busy` en la abierta, hasta salir y volver. Ahora `open` libera las tarjetas antes de seguir la ruta (`NotificationsPage.tsx`). Prueba: `frees every notification once one that opens this same page is marked read, since the page stays` (`Notifications.test.tsx`): la ruta queda en la bandeja con `?x=1`, se manda una sola marca y las dos tarjetas quedan habilitadas, sin `aria-busy`. Mutante: sin esa línea la prueba falla; restaurada, pasa. Comandos: `pnpm exec vitest run src/pages/notifications` (46 de 46), `pnpm run typecheck`, `pnpm exec eslint src/pages/notifications` y `pnpm exec prettier --check apps/web/src/pages/notifications`, en verde. No acredita ni registra ningún RF.

### Sin registro de RF-NOT-002

`tools/gates/implemented-rf.txt` no cambia. La prueba de la web se llama `RF_NOT_002_CA1_the_bell_shows_3_and_each_notification_is_marked_read_when_it_is_opened` (`Notifications.test.tsx`) y el E2E lleva `@RF-NOT-002`, pero el RF no está completo: le faltan el filtro por tipo (`PA-021-14`) y las acciones rápidas por tipo, y nada escribe todavía notificaciones reales (21e). El plan registra RF-NOT-001…003 en 21i.

### Trazabilidad de la parte

| Origen | Código | Prueba |
|---|---|---|
| RF-NOT-002 CA1 ("el ícono muestra 3 y cada una se marca leída al abrirla"); UX-040 A11y ("3 notificaciones sin leer") | `NotificationBell`, `useUnreadCount`, `unreadLabel`, `NotificationsPage.open` | `Notifications.test.tsx`: `RF_NOT_002_CA1_the_bell_shows_3_and_each_notification_is_marked_read_when_it_is_opened`, las 7 de "the bell of the header"; `notifications.test.ts` ("the label of the bell"); E2E `web-notifications.spec.ts` pasos 2 a 5 |
| 09 §3.1, §3.2 y §3.4 (campana en el encabezado, `/mi/notificaciones`) | `Shell.tsx`, `App.tsx` | `is in the header of every page …` (desde `/configuracion`), `is not there for a session without the in-app center …` |
| UX-040 Bandeja (no leídas en negritas, ícono por tipo, texto completo, hora relativa); RF-NOT-002 "leídas y no leídas" | `NotificationItem`, `eventIcons`, `arrivedAt`, `listParams` | `lists the newest first with the unread ones in bold …`, `filters by the read mark …`, `loads the next page with the cursor of its filter …`; `notifications.test.ts` ("when a notification arrived", "the inbox") |
| UX-040 "abrir notificación (la marca leída)" | `open` | `opens a notification only once its mark is saved, and stays with the error and "Reintentar" when it is not`, `reads the list again when the notification opened no longer exists (404) …` |
| Solo rutas internas (`CK_Notification_DeepLink`, 21b) | `internalRoute` | `never follows a link that is not a route of the web (…)` (5 casos), `notifications.test.ts` ("the route a notification opens", 14 casos) |
| UX-040 "marcar todo como leído" | `useMyNotificationsMarkAllRead`, `invalidateNotifications` | `"Marcar todo como leído" marks every one, then reads the counter and the list again …`, `says when "Marcar todo como leído" fails …` |
| UX-040 estado vacío; 09 §2.5 estados | `EmptyInbox`, `ErrorState`, `LoadingRows` | `shows the empty state of UX-040 without anything, and that of each filter`, `shows the standard error with its support code …` |
| 21c texto genérico | `DEFAULT_EVENT_ICON` | `opens a notification whose text the API could not build …` |
| 09 §8.2 (anuncios) | región `status` de `NotificationBell` | `reads the counter again when the page comes back into view, and announces once that it grew` |
| TST-111 (axe a 360 y 1280 px) | — | E2E `web-notifications.spec.ts` (`@TST-111`) |

### Pruebas

- `apps/web`: 58 archivos, 1132 pruebas, todas verdes; 45 nuevas en `src/pages/notifications` (`notifications.test.ts` 22, `Notifications.test.tsx` 23, con la API falsa con estado de las demás páginas: `fetch` sustituido, la lista por páginas con su cursor, marcar una y todas).
- Mutaciones de la web, cada una probada y revertida (las 13 hacen fallar al menos una prueba): la etiqueta sin el caso de cero (10 fallan) y sin el singular (3); navegar antes de marcar (2) y aunque falle la marca (2); la página sin `internalRoute` (5), la regla sin el patrón (15) y sin el rechazo de `\` (3); "Marcar todo" sin volver a leer (1); el 404 sin volver a leer (1); abrir sin volver a leer el contador (1); la campana que no vacía el anuncio al bajar (1), que anuncia todo cambio (1) y que no relee al volver a la página (1).
- `packages/i18n`: 12; `packages/ui-web`: 56; verdes.
- `Jornada.Modules.Notifications.Tests`: 184 de 184 (un caso más dentro de una prueba existente).
- E2E: `tests/e2e` pasa `typecheck` y `lint`, pero **no se corrió localmente (Docker no disponible); lo corre el job `e2e` de CI**, con la siembra nueva.

### Comandos y evidencia

- `apps/web`: `pnpm run typecheck`, `pnpm run lint` (0 avisos) y `pnpm run test` (1132 correctas).
- `packages/i18n` y `packages/ui-web`: `typecheck`, `lint` y `test` verdes; `tests/e2e`: `typecheck` y `lint` verdes.
- `pnpm run format:check`: "All matched files use Prettier code style!"
- `dotnet build Jornada.slnx -c Release -warnaserror`: 0 advertencias, 0 errores.
- `dotnet test --project tests/Jornada.Modules.Notifications.Tests -c Release --no-build`: 184 correctas.
- `dotnet format whitespace Jornada.slnx --verify-no-changes --include tests/Jornada.Modules.Notifications.Tests/Center/MyNotificationsPageTests.cs`: sin cambios. En `tests/Jornada.E2E.Seed/Program.cs` reporta 10 hallazgos en los inicializadores de una línea de `JornadaUser` del administrador y de la cuenta sin rol, líneas que este PR no toca: los mismos 10 aparecen en `origin/main` (CI no corre `dotnet format`).
- `python3 tools/check_rf_tests.py`: "OK: TST-090 cumplido para 24 RF declarado(s)."
- `python3 tools/check_sec_tests.py`: "OK: TST-093 cumplido para 24 requisito(s) declarado(s)."
- `python3 tools/check_banned_packages.py`: "OK: sin paquetes prohibidos (276 archivo(s) de dependencias revisado(s))."
- `python3 .github/scripts/check-pins.py`: código de salida 0.

### Cambios a docs propuestos

Solo propuestas; ninguna se hace en este PR.

- **09 UX-040 y §3.4:** que en la web la campana del encabezado es la entrada a `/mi/notificaciones` para todos los roles de un tenant (§3.1 la pone solo en la app), y si "Mis notificaciones" del menú de jefes es además una entrada propia.
- **09 UX-040:** el filtro por lectura (Todas, Sin leer, Leídas), la hora relativa con fecha absoluta desde los 7 días, "99+" en la insignia y qué pasa con un enlace que no se puede abrir.
- **07 API-Notifications / 06 ENT-Notification `DeepLink`:** el vocabulario de `deepLink`: rutas de la web de 09 §3.2 o una ruta neutral que cada cliente traduce (`PA-021-16`).
- **02 RF-NOT-002:** separar el CA1 en su parte de API y su parte de interfaz (ya propuesto en 21c).

### Rollback

Revertir el PR. Sin migración ni cambio de esquema ni de API: la web vuelve a no tener campana ni bandeja, y la siembra E2E deja de escribir sus tres notificaciones (las de corridas anteriores quedan en la base local y no estorban). El caso de prueba agregado de 21c no cambia código.

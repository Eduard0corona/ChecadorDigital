# BLK-F1-021 — Notificaciones núcleo (Notifications)

> **Estado (13-dic-2026):** en curso. Parte 21a (núcleo puro, §1) fusionada en el PR #373; parte 21b (esquema `notif`, §2) en este PR.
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
> 3. **21c — API del centro in-app**: `GET /me/notifications?unread=&cursor=`, `GET /me/notifications/{id}` (`PA-021-9`), `POST /me/notifications/{id}/read` y `POST /me/notifications/read-all`; el contador de no leídas (RF-NOT-002 CA1); el texto completo se arma al leer con el catálogo (`PA-021-10`); solo las propias, con su matriz de permisos, la suite de aislamiento entre tenants, `x-rf`, `x-sec` y `x-roles`, y el cliente de API regenerado. **Sin bloqueo** (D60).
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

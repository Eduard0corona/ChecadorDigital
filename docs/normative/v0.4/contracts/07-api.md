# 07 — API REST `API`

> **Dueño de los IDs** `API-<recurso>`.
> **Estado editorial:** v0.4 — sigue la versión del README (historial de cambios en README §5) · **Fecha:** 13-nov-2026.
> **Vinculante:** README D1–D63 (en especial D14, D15, D18, D21, D22, D25–D31 y D33–D41), 05 §6 (offline), §7 (verificación), §8 (identidad), §12 (tiempo) y **§14 (principios de API)**, ADR-005/006/008/015/017.
> **Relación:** `06` (modelo de datos; los recursos exponen sus entidades `ENT-*`), `04` (códigos `REP-###`/`MET-###` de API-Reports y API-Metrics), `03` (estados y transiciones que la API permite), `02` (RF), `08` (PRV/SEC), `09` (pantallas `UX-*` que consumen la API).
> **Convenciones:** `SUPUESTO:` y `PREGUNTA ABIERTA:` como en el README. Rutas, propiedades JSON y códigos de error en inglés; mensajes para mostrar en es-MX.

---

## 0. Resumen

- **REST + JSON** bajo `https://app.jornada.mx/api/v1` (05 A-01), Minimal APIs agrupadas por módulo; contrato **OpenAPI 3.1** generado en build (`openapi/v1.json`) y cliente TypeScript generado con Orval (`packages/api-client`).
- **Tres clientes con flujos distintos:** web por **BFF con cookie** (`__Host-jornada` + `X-CSRF: 1`), móvil con **Bearer** (Code + PKCE, refresh ligado al dispositivo) y kiosco con **`client_credentials` + `private_key_jwt`**. API pública en Fase 2.
- **Marcaje nunca se pierde** (P-A1): `POST /punches` (en línea) y `POST /sync/punches` (lotes offline firmados) son idempotentes por `clientPunchId`, siempre aceptan versiones viejas de la app y solo rechazan por fallas criptográficas o de identidad (D18).
- **Errores RFC 9457** con `code` estable de un catálogo de dominio; **idempotencia** con `Idempotency-Key`; **paginación por cursor**; **concurrencia** con `ETag`/`If-Match`; **rate limiting** por tenant con prioridad al marcaje.
- **Sin datos personales fuera de la sesión**: notificaciones genéricas (D26); los detalles se leen aquí con autenticación.

---

## 1. Principios

### 1.1 Estilo y rutas

| Regla | Detalle |
|---|---|
| Base | `/api/v1/…` en `Jornada.Api`; el host de identidad (`id.jornada.mx`) expone OIDC y activación; verificación pública en `verify.jornada.mx` (`/verify/*`, `/.well-known/jwks.json`) |
| Recursos | Sustantivos en plural, *kebab-case*: `/punches`, `/late-arrival-notices`, `/pay-periods` |
| Alcance propio | `/me/…` = el trabajador o usuario autenticado (sin `employeeId` en la ruta) |
| Acciones de dominio | `POST /<recurso>/{id}/<verbo>` cuando la operación es una transición de estado de 03 §10 (`/corrections/{id}/accept`); **nunca** `PUT`/`PATCH` sobre estados |
| Edición de configuración | `PUT` (reemplazo completo del DTO de edición) con `If-Match`; `POST` para crear; sin `DELETE` sobre entidades con historial: `POST …/deactivate` |
| Registro probatorio | **No existen** `PUT`/`PATCH`/`DELETE` sobre `/punches/{id}`: responden **405** `PunchEditNotAllowed` y el intento va a bitácora (RF-MAR-017 CA1) |
| JSON | Propiedades *camelCase*; enumeraciones como string en inglés (los mismos valores que 06); `null` explícito para ausencias; IDs UUID en minúsculas; duraciones en **minutos enteros** (sufijo `Minutes`) |
| DTOs | Explícitos por operación (sin *mass assignment*, SEC-043); validación de forma con anotaciones (validación integrada de Minimal APIs .NET 10), reglas de negocio en handlers → Problem Details |
| Tamaños | Cuerpo JSON ≤ 256 KB (lote de sincronización ≤ 512 KB); selfie ≤ 2 MB; adjuntos ≤ 10 MB por SAS; CSV de importación ≤ 20,000 filas y ≤ 20 MB de archivo (20,971,520 bytes), con cuerpo HTTP ≤ 25 MB (26,214,400 bytes), por la API con *streaming* (§1.11, D57). Unidades de todo el contrato: 1 KB = 1,024 bytes y 1 MB = 1,048,576 bytes |

### 1.2 Contrato OpenAPI 3.1

- Generado por `Microsoft.AspNetCore.OpenApi` en build a `openapi/v1.json` (versionado en el repo, 05 §14.1). Cada endpoint declara `operationId` estable (`Punches_Create`, `Sync_SubmitPunches`), `tags` = grupo `API-*`, respuestas con `TypedResults` y extensión `x-permission` (permiso de `PermissionMatrix`) y `x-rate-limit-policy`.
- `oasdiff breaking` contra `main` bloquea cambios incompatibles en `v1` (RNF-029). El fragmento normativo de marcaje y sincronización está en §7.

### 1.3 Errores: Problem Details (RFC 9457)

Todas las respuestas 4xx/5xx usan `application/problem+json`:

```json
{
  "type": "https://errors.jornada.mx/CorrectionInvalidSequence",
  "title": "La corrección deja la jornada en un orden inválido",
  "status": 422,
  "detail": "Una salida a las 08:30 sería anterior a la entrada de las 09:00.",
  "instance": "/api/v1/corrections",
  "code": "CorrectionInvalidSequence",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01",
  "errors": { "proposed.occurredAt": ["Debe ser posterior a la entrada vigente."] }
}
```

`title`/`detail` en es-MX (§1.9); `code` es el contrato (los clientes deciden por `code`, nunca por texto); `errors` solo en validación. Nunca se revela la existencia de recursos de otro tenant ni fuera del alcance: **404** (05 §4.5); 403 solo cuando el recurso es visible pero la acción no está permitida.

**Catálogo de códigos** (`Jornada.SharedKernel.Errors`; una prueba verifica que todo `code` emitido esté aquí):

| `code` | HTTP | Cuándo |
|---|---|---|
| `ValidationFailed` | 400 | Forma inválida (incluye `errors`) |
| `Unauthenticated` | 401 | Sin sesión o token inválido |
| `ReauthenticationRequired` | 401 | Acción sensible sin `auth_time` ≤ 10 min; cabecera `WWW-Authenticate: Bearer error="insufficient_user_authentication", max_age=600` (05 §8.3) |
| `MfaRequired` | 401 | Rol con MFA obligatoria sin `amr` de segundo factor |
| `Forbidden` | 403 | Permiso o alcance insuficiente sobre recurso visible |
| `ConflictOfInterest` | 403 | Aprobar, validar o resolver algo propio (RN-201, RN-170) |
| `NotFound` | 404 | No existe o no es visible (incluye otro tenant) |
| `PunchEditNotAllowed` | 405 | Intento de editar o borrar un marcaje |
| `RequestAlreadyResolved` | 409 | Transición sobre solicitud o paso ya resuelto (primera resolución gana, RN-203); también una segunda decisión del aprobador, o una segunda respuesta del trabajador, sobre una corrección marcada para la revisión de RH cuya primera decisión ya quedó registrada pendiente, sin agregar evento: el paso de aprobación ya se cerró en `Requests` con la primera decisión y solo la aplicación en `TimeTracking` espera a RH (`SUPUESTO`, ADR-IMP-014 paso 6.2, punto (7)) |
| `InvalidStateTransition` | 409 | Transición no permitida por la máquina de estados de 03 §10 |
| `CorrectionAlreadyOpen` | 409 | Ya hay una corrección abierta para el marcaje (RN-160); también al crear una contrapropuesta que hereda un caso (`/corrections/{id}/reject` con contrapropuesta o `/approvals/{stepId}/approve` con `changes`) cuya `AddPunch` es duplicada, sin retirar ni rechazar la corrección madre: en `/reject` la operación síncrona se revierte entera; en la aprobación es la respuesta temprana del validador, y si el duplicado aparece después, el consumidor no escribe el retiro ni la contrapropuesta y marca la solicitud para la revisión de RH con la decisión registrada (`SUPUESTO`, ADR-IMP-014 paso 6.2, Aprobación asíncrona); también, con cualquier origen, si una corrección del marcaje está en revisión de RH, que ninguna propuesta retira, y al aprobar con `changes` una solicitud marcada (`/approvals/{stepId}/approve`), que queda igual (`SUPUESTO`, ADR-IMP-014 paso 6.2, Revisión de RH, punto (7)); también cuando RH confirma una corrección marcada y no queda ningún separador que exista entre dos efectos aplicados con la misma clave (uno hipotético, solo por una propuesta abierta o una operación `Pending` o `Uncertain`, no cuenta): no se aplica nada, se conservan los efectos actuales y sigue marcada (`SUPUESTO`, revisiones `5029606978` y `5029651933`); y al aceptar (`/accept`) una corrección no marcada que al aplicar es duplicada: la aceptación queda registrada, la corrección pasa a la revisión de RH («revisión al aplicar», motivo `duplicado`) con el plazo suspendido y RH recibe el aviso (con `separador no firme`, que solo cubre un separador que existe, u `orden inverso` la respuesta no es `409` sino aceptada pendiente; un separador hipotético cuenta como ninguno y es `duplicado`, revisión `5029895594`); en una resolución de RN-164 duplicada, el estado no cambia (`SUPUESTO`, revisión `5029698953`); desde un caso de objeción, también si otro caso de la semana tiene sobre el marcaje un alta en curso o sin propagar, o si el marcaje tiene una corrección de otro caso de objeción, que el puerto nunca retira, o, en una `AddPunch`, si otro caso ya agrega el mismo tipo de marcaje a la misma jornada, abierta o aplicada y vigente (el marcaje que creó, con su valor vigente, no está invalidado y conserva ese tipo y esa jornada; ADR-IMP-014 pasos 6.2 y 7.7 (c); quinta resolución del dueño del 23-dic-2026, `PA-028-48`; aplicada y vigente: resolución del dueño de `PA-028-49`), o, al aplicar una `AddPunch` de un caso (aceptarla, aprobarla sin cambios por RN-161, en el consumidor y con la respuesta temprana del validador, o resolverla por RN-164), otra de otro caso con la misma clave ya quedó aplicada y sigue vigente (una abierta no bloquea al aplicar). Frente a una aplicada solo es `409` el **duplicado**: ningún marcaje vigente del tipo de límite opuesto la separa de la hora propuesta. Esta comprobación va antes de la simulación de secuencia de RN-160, así que el duplicado responde `CorrectionAlreadyOpen` y no `CorrectionInvalidSequence`. Con un separador firme no hay error; con uno no firme (en revisión, solo por una propuesta abierta o una operación `Pending` o `Uncertain`, o con una corrección abierta que lo invalidaría, le cambiaría el tipo o lo sacaría del intervalo) la propuesta se admite marcada para la revisión explícita de RH y no se aplica mientras siga marcada (ADR-IMP-014 paso 6.2; la forma es `SUPUESTO`, y la definición conservadora de firme, decisión del dueño, `PA-028-50`); el reenvío o la reconciliación del mismo id devuelven el mismo `409`, guardado como resultado del id |
| `PeriodClosed` | 409 | Acción que exige periodo abierto (p. ej. aprobación directa por jefe sobre periodo cerrado, RN-166) |
| `PeriodHasBlockingPending` | 409 | Cierre con pendientes y política `block` (RN-225) |
| `OverlappingAbsence` | 409 | Ausencia de día completo traslapada (RN-131) |
| `DuplicateEmployeeNumber` | 409 | Número de empleado repetido en la razón social (RF-ADM-006 CA2) |
| `CustodyTargetNotAllowed` | 422 | Destino de custodia no permitido: esquema distinto de HTTPS, redirección, host que resuelve a IP privada, *loopback*, *link-local* o de metadatos, o credencial con permisos de lectura (SEC-060) |
| `ClientPunchIdConflict` | 409 | `clientPunchId` ya usado con otro trabajador, dispositivo o contenido; no se devuelve nada del original (RN-023) |
| `ManagerCycleDetected` | 422 | Asignación de jefe que crea ciclo (RF-ADM-009 CA1) |
| `DpaNotAccepted` | 409 | Invitar o dar de alta sin DPA aceptado (PRV-001); también subir una importación (`POST /imports`, sin crear el `ImportJob` ni ningún efecto; comentario 8132409218 del PR #562) y confirmarla o reanudarla (`POST /imports/{id}/commit`, resolución del dueño del 26-dic-2026, PR #551) |
| `PlanLimitReached` | 409 | Límite duro del plan en altas (nunca en marcajes, RF-PLT-003) |
| `PunchNotRecorded` | 409 | Marcaje en línea registrado como `PunchAttempt` (empleo no vigente, QR con firma falsa, dispositivo revocado antes de la captura); incluye `attemptId` y `reason` |
| `PunchRejected` | 422 | Falla criptográfica o de identidad no atribuible (firma inválida, dispositivo desconocido); no se registra marcaje (D18) |
| `DeviceNotBound` | 403 | Token móvil sin dispositivo vinculado activo |
| `DeviceLimitReached` | 409 | Vincular más dispositivos de los permitidos sin reemplazo confirmado |
| `KioskRevoked` | 403 | Kiosco revocado (llamadas nuevas) |
| `PairingCodeInvalid` | 422 | Código de emparejamiento inválido, vencido o usado (mensaje genérico) |
| `ActivationCodeInvalid` | 422 | Código de activación inválido o vencido (host de identidad) |
| `SelfieHashMismatch` | 422 | El SHA-256 de la imagen no coincide con `selfieSha256` firmado |
| `SelfieAlreadyStored` | 409 | La evidencia ya fue recibida |
| `CorrectionInvalidSequence` | 422 | La simulación de RN-022 con el valor propuesto queda inválida (RN-160) |
| `CorrectionWindowExpired` | 422 | Fuera de `employee_request_window_days` (RN-166) |
| `CorrectionContentMismatch` | 409 | El `contentSha256` enviado no coincide con la versión vigente (lo que vio el trabajador cambió) |
| `EmployerResolutionRequiresEvidence` | 422 | `EmployerResolved` sin justificación o evidencia (RN-164) |
| `TimesheetContentMismatch` | 409 | Respuesta a una versión de resumen ya reemplazada (`Superseded`) |
| `ObjectionDateMismatch` | 422 | Corrección desde un caso de objeción accesible cuya jornada efectiva (o, en una reasignación, la jornada de origen) no es uno de los días objetados del caso; solo en la admisión del alta, no al confirmar ni al reconciliar (RN-169, ADR-IMP-014) |
| `InsufficientVacationBalance` | 422 | Saldo insuficiente sin adelanto permitido (RN-105) |
| `ContinuousBlockRequired` | 422 | Bloque continuo con política `block` (RN-106) |
| `OvertimeLimitExceeded` | 422 | Autorización que excede límites con política `block` (RN-086) |
| `MinorOvertimeForbidden` | 422 | Extra, domingo o festivo para menor de 18 o persona con restricción (RN-051, RN-086) |
| `LegalMinimumViolation` | 422 | Valor de política peor que el mínimo legal (RN-221) |
| `RegulatoryParameterLocked` | 403 | Intento del tenant de modificar un parámetro nivel F o S |
| `ScheduleViolatesLaw` | 422 | Horario que viola regla `block` de RN-047 (menores) |
| `ExportReasonRequired` | 422 | Exportación para la autoridad sin motivo o referencia (RF-AUT-005) |
| `SensitiveExportJustificationRequired` | 422 | Incluir coordenadas o selfies sin justificación (RF-AUT-002 CA2) |
| `ReportTooLarge` | 422 | Consulta en pantalla o exportación síncrona (`GET …/export`) > 10,000 filas: usar `POST /exports/reports` (RNF-011) |
| `ReportOptionNotAvailable` | 422 | Opción válida de un reporte que todavía no se ofrece: `mode=asClosed`, granularidad `year` o `payPeriod` mientras no existan los periodos de nómina, o `format=xlsx\|pdf` en la exportación síncrona |
| `LegalHoldActive` | 409 | Operación de supresión o purga bloqueada por legal hold (D28) |
| `ExportFileExpired` | 409 | Pedir enlace de un archivo de exportación ya vencido (7 días): hay que generar la exportación otra vez |
| `DownloadLinkExpired` | 410 | Token de descarga vencido (≤ 24 h, D39): pedir uno nuevo con `/download-links` |
| `ImportAlreadyExists` | 409 | `POST /imports` con un archivo (mismo `kind` y `FileSha256`) que ya tiene en el tenant una importación viva o confirmada, o el recibo de una ya aplicada (06 ENT-ImportJob); lleva `existingImportId` **solo** si el actor puede consultar esa importación (`GET /imports/{id}`, §2.2); si no puede, o si el job ya se purgó, no lleva ningún dato del job (§1.11, D57) |
| `IdempotencyKeyReused` | 422 | Misma `Idempotency-Key` con cuerpo distinto |
| `IdempotencyKeyRequired` | 428 | POST de creación sin `Idempotency-Key` |
| `PreconditionRequired` | 428 | `PUT` sin `If-Match` |
| `ConcurrencyConflict` | 412 | `If-Match` no coincide con la versión actual |
| `PayloadTooLarge` | 413 | Excede límites de §1.1 (lote > 50 elementos: `SyncBatchTooLarge`) |
| `UnsupportedMediaType` | 415 | Tipo de contenido no permitido (selfie distinta de `image/jpeg`) |
| `UnsupportedAppVersion` | 426 | Versión de app no soportada (**nunca** en `/sync/*` ni `/time`, RNF-028) |
| `RateLimited` | 429 | Cuota agotada; `Retry-After` |
| `TenantSuspended` | 403 | Tenant suspendido: solo lectura y exportaciones (RF-PLT-005; marcaje según PA-12) |
| `ServiceUnavailable` | 503 | Dependencia caída, función deshabilitada en el ambiente o contención transitoria sin efectos (p. ej. el bloqueo `imports:{TenantId}` del `commit` que no llega a tiempo, resolución del dueño del 26-dic-2026, PR #551); `Retry-After` |

### 1.4 Idempotencia

- **Marcajes y lotes:** clave natural `clientPunchId` (UUIDv7 del cliente), única por tenant (06 `UQ_Punch_TenantId_ClientPunchId`). Un reenvío devuelve el original con el mismo folio **solo si coinciden trabajador, dispositivo/kiosco y hash del sobre canónico**; si alguno difiere → `409 ClientPunchIdConflict` (en lote: `Rejected` con `reason: ClientPunchIdConflict`), **sin datos del marcaje original** (RN-023, RF-MAR-005). No usan `Idempotency-Key`.
- **Avisos encolados offline:** `clientNoticeId` en el cuerpo, misma semántica.
- **Resto de `POST` que crean recursos (201/202):** cabecera **`Idempotency-Key`** (UUID) **obligatoria**; se guarda 24 h en `api.IdempotencyRecord` con el hash canónico del cuerpo y la respuesta. Misma clave y mismo cuerpo → se repite la respuesta original (con `Idempotent-Replayed: true`); misma clave y cuerpo distinto → **422** `IdempotencyKeyReused`.
- **`POST /imports` (D57; resolución delegada del dueño del 12-dic-2026, PR #336):** `Idempotency-Key` obligatoria, pero el `RequestHash` **no** se calcula sobre el cuerpo *multipart*, que nunca se copia a memoria: es el SHA-256 del JCS (RFC 8785) de `{"operation": "Imports_Create", "userId": …, "kind": …, "fileSha256": …}`, es decir, la operación, el actor y cada parámetro que cambia el resultado (si `POST /imports` llegara a recibir otro, como `mode`, entra en ese objeto). `FileSha256` se calcula al leer el archivo en *streaming* (sin *buffering* ni copia del cuerpo completo). Antes de leer el cuerpo, junto con la reserva de subida (§1.11), se consulta la clave en `api.IdempotencyRecord` (del tenant, PK `(TenantId, IdempotencyKey)`; 06 ENT-IdempotencyRecord):
  - **Libre** (no existe, venció o es una reserva en curso con su plazo vencido): se reserva en curso con `RequestHash` nulo, porque todavía no hay `fileSha256`, y con un plazo (`LeaseUntilUtc`) que se renueva junto con el *lease* de `ImportUpload` mientras se lee; así una subida larga no pierde su clave a media lectura. Al terminar la lectura se fija `RequestHash`, y el registro de la respuesta, el `ImportJob` y el cierre de las dos reservas se confirman en **una** transacción. Esa transacción toma el bloqueo por tenant de la reserva de subida y comprueba con *compare-and-set* que las dos reservas siguen siendo de esta petición: la de subida en `Streaming`, sin el archivo borrado y con su *lease* vigente; la de la clave en curso y con su plazo vigente. Si alguna ya no lo es (el *lease* venció y `ImportMaintenanceJob` limpió la reserva, o un reintento tomó la clave), se revierte sin crear el job ni responder `202`: responde **409** con `Retry-After`, como una clave en curso, y no modifica la reserva ni la clave que ya son de otro (06 ENT-ImportJob).
  - **En curso con su plazo vigente:** **409** con `Retry-After`, sin leer el cuerpo (una segunda petición con la misma clave no corre en paralelo), como cualquier `POST` cuya clave sigue en curso.
  - **Ya confirmada:** se lee el archivo para calcular `fileSha256` y se compara al terminar la lectura: misma clave con los mismos datos → se repite la respuesta original (`Idempotent-Replayed: true`); misma clave con otro archivo, otro `kind` u otro actor → **422** `IdempotencyKeyReused`. En ambos casos se borra el blob recién escrito y no se crea otro `ImportJob`.
  - **Subida abortada sin efectos** (413, 400, 409 `ImportAlreadyExists`, *lease* perdido, desconexión o error antes de la transacción): borra su blob y **libera** en el acto la clave que reservó, si sigue siendo suya, como cualquier respuesta de error sin efectos, así que el reintento normal con la misma clave tras una desconexión corre como petición nueva. Si una caída impide liberarla, un reintento la toma en cuanto vence su plazo.
- **`POST /imports/{id}/commit` (resolución del dueño del 26-dic-2026, PR #551, PA-1):** `Idempotency-Key` obligatoria, con el hash canónico del cuerpo (`mode`) y el actor. Misma clave y mismo cuerpo → se repite la respuesta **original** (el `202` con la `ImportView` en `Committing` de la admisión o de la reanudación, no la foto actual: el progreso se consulta en `Location`), sin otra admisión, posición ni auditoría; otro cuerpo u otro actor → **422** `IdempotencyKeyReused`; una clave nueva sobre un job en estado incompatible → **409** `InvalidStateTransition` (06 ENT-ImportJob). Un rechazo sin efectos (4xx, o el `503` del bloqueo que no llega a tiempo) no queda guardado con la clave: la misma clave puede volver a intentarse, y nunca se guarda un `409` transitorio. **Excepción a la repetición (respuesta perdida):** si el comando se confirmó y la clave quedó `Committed` pero su respuesta no llegó a guardarse, la misma clave recibe **409 sin `Retry-After`**, con un detalle que remite a `GET /imports/{id}`; no se repite el `202`, no hay otra admisión, posición ni auditoría, y nunca se responde éxito a otra petición por encontrar el job en `Committing`. Hoy ese `409` lleva el código genérico `Conflict` del *middleware* de claves (el mismo que la clave en curso, que sí lleva `Retry-After: 1`). Repetir el `202` en ese intervalo exigiría guardar la respuesta, o una referencia durable, en la misma transacción del comando, ligada a tenant, actor, operación, hash y resultado; queda como objetivo de diseño posterior. `PROPUESTA` (no vinculante; recomendación del asistente autorizado por el dueño en el PR #54, comentario 8104185021, pendiente de la compatibilidad de los clientes): emitir para ese caso, en todos los `POST` con `Idempotency-Key`, el código tipado `409 IdempotentRequestAlreadyApplied` sin `Retry-After`, distinto del `409` en curso, de `422 IdempotencyKeyReused` y de los conflictos de dominio, solo después de que los clientes admitan el nuevo código y el legado (Q-04 de §8).
- **Acciones de transición** (`/approve`, `/accept`…): `Idempotency-Key` **recomendada** (obligatoria para la app móvil, que reintenta); sin ella, la máquina de estados protege (segunda llamada → 409 `RequestAlreadyResolved`).

### 1.5 Paginación, filtrado y orden

- **Cursor opaco:** `?limit=50&cursor=…` (máx. `limit` 200) → `{"items":[…],"nextCursor":"…"|null}`. El cursor codifica (base64url, firmado con HMAC del servidor) la clave de orden y los filtros; cambiar filtros con un cursor viejo → 400.
- **Conteos** solo bajo demanda: `?includeTotal=true` en listas acotadas (≤ 10,000), devuelve `"total"`.
- **Filtros** por nombre de propiedad: `?employeeId=…&status=Pending&status=Approved&from=2027-01-01&to=2027-01-31` (rangos de fecha de negocio `from` incluyente, `to` incluyente; rangos de instante `fromInstant`/`toInstant` semiabiertos).
- **Alcance organizacional** como filtros estándar en listas y reportes: `employerId`, `workSiteId`, `departmentId`, `teamId`, `scope=direct|chain` (jefes). El servidor siempre intersecta con el alcance del usuario (RF-REP-011).
- **Orden:** `?sort=-occurredAt,employeeName`; cada lista documenta los campos ordenables y su orden por defecto estable (desempate por `id`).

### 1.6 Concurrencia

- Toda entidad mutable devuelve `ETag: "<RowVersion en base64url>"` (06 §1.4). `PUT` y transiciones de recursos de configuración exigen `If-Match` → 412 `ConcurrencyConflict` si cambió; 428 si falta.
- Lecturas de sondeo (tablero, "mi equipo hoy", bandeja) aceptan `If-None-Match` → **304** sin cuerpo.

### 1.7 Rate limiting por tenant

`Microsoft.AspNetCore.RateLimiting`, *token bucket* particionado; contadores en memoria por instancia en el MVP (05 §14.7), salvo los límites por tenant de la política `imports`, que se cuentan en SQL bajo un bloqueo por tenant (06 ENT-ImportJob, reserva de subida) para que valgan entre instancias. Respuesta `429` con `Retry-After` y cabeceras `RateLimit-Policy`/`RateLimit` (borrador IETF).

| Política (`x-rate-limit-policy`) | Partición | Límite por defecto | Prioridad |
|---|---|---|---|
| `punch-online` | dispositivo / usuario / kiosco | 12 por minuto (ráfaga 6) | 1 (más alta; nunca se degrada por otras colas) |
| `punch-sync` | dispositivo / kiosco | 30 lotes por minuto | 2 (primera en recibir `429` en tormentas, 05 §20) |
| `tenant-write` | tenant | 1,200 por minuto | 3 |
| `read` | usuario | 600 por minuto | 3 |
| `reports` | tenant | 120 por minuto | 4 |
| `exports` | tenant | 20 solicitudes por hora; ≤ 3 en curso | 5 |
| `imports` | tenant (en SQL, entre instancias) y global por instancia | 10 subidas por hora por tenant; ≤ 2 subidas en *streaming* a la vez por tenant y ≤ 4 por instancia de la API; ≤ 1 validación o confirmación en curso por tenant (las demás esperan turno: por orden de espera entre clases y reanudaciones, y por `AdmissionSequence` entre confirmaciones nunca tomadas; 05 §9.2, 06 ENT-ImportJob) | 5 |
| `auth-sensitive` | IP + cuenta | 10 por 15 min (OTP, activación, emparejamiento, `/verify`) | — |

El WAF limita por IP antes (SEC-055). Planes Empresarial pueden ampliar `tenant-write`, `reports` y `exports` (`plat.Plan.LimitsJson`).

**Política `imports` (D57; resolución delegada del dueño del 12-dic-2026, PR #336; S-09 resuelto):** sus valores son *defaults* operativos iniciales que se revisan con medición (BLK-F1-009, 05 §20) y no se relajan sin evidencia. Los límites por tenant se cuentan con las reservas de subida y los jobs en SQL (06 ENT-ImportJob), no solo en la memoria de una instancia; para el de validación o confirmación en curso cuenta solo el job que un Worker ya tomó, bajo un bloqueo por tenant y en el orden de toma de 06 ENT-ImportJob (Turno por tenant; entre confirmaciones nunca tomadas, la de menor `AdmissionSequence`, resolución del dueño del 22-dic-2026): un `commit` aceptado que espera en la cola, un job detenido o una validación caída no cuentan ni detienen las demás importaciones del tenant (decisión del dueño del 17-dic-2026 sobre la P-04 de 06 §11: el detenido suelta el turno sin liberar el bloqueo de duplicados ni permitir repetir efectos, y las filas de otro archivo sobre las mismas claves de negocio se aíslan hasta reconciliar; el 19-dic-2026 el dueño precisó la precedencia de admisión, la identidad de la clave y la espera con `KeyConflict`, y el 22-dic-2026 fijó la precedencia por `AdmissionSequence`, 06 ENT-ImportJob, Turno liberado y conflicto de claves); el de 4 por instancia protege la memoria de cada una. Cuando la petición excede un límite de subida, el `429` con `Retry-After` sale **antes de leer el cuerpo**. Además, el Worker tiene un presupuesto global de *workers* para la cola `imports`, y la subida y los jobs tienen cuotas (esta política), *timeouts* y cancelación (desconexión del cliente, expiración). El marcaje conserva la prioridad: `punch-online` no se degrada por las importaciones.

### 1.8 Tiempo y zonas horarias (05 §12, RN-001)

- **Instantes** en ISO 8601 / RFC 3339 con milisegundos y `Z` (`"occurredAt": "2027-01-15T15:02:11.482Z"`); el cliente solo los muestra.
- **Fechas de negocio** `YYYY-MM-DD` (`workdayDate`, `from`, `to`) interpretadas en la **zona de referencia del trabajador** (Z3); **horas locales** `HH:mm` (`requestedArrival`) siempre junto a la fecha y la zona del contexto.
- Cada recurso con horas devuelve el bloque `local` calculado por el servidor:
  ```json
  "local": { "referenceTime": "2027-01-15T09:02:11.482-06:00", "referenceTimeZone": "America/Mexico_City",
             "captureTime": "2027-01-15T09:02:11.482-06:00", "captureTimeZone": "America/Mexico_City" }
  ```
- Reportes y vistas de RH aceptan `?timeDisplay=reference|viewer` (Z7; por defecto `reference`) y la zona del visor en `X-Time-Zone` (IANA).
- `GET /time` entrega la hora del servidor para la hora confiable del dispositivo (§4.6).

### 1.9 Localización

`Accept-Language: es-MX` (único idioma del MVP, S-16); `title`, `detail` y textos de catálogos (`displayName` de motivos y tipos) se devuelven en ese idioma; las claves (`code`, enumeraciones) nunca se traducen. Fechas y números los formatea el cliente con `Intl` (RNF-015).

### 1.10 Cabeceras transversales

| Cabecera | Dirección | Uso |
|---|---|---|
| `Authorization: Bearer …` | → | Móvil, kiosco, API pública |
| Cookie `__Host-jornada` + `X-CSRF: 1` | → | Web (BFF); sin `X-CSRF` → 400 en métodos no seguros |
| `X-App-Version` | → | Móvil y kiosco (`1.6.0+mobile`); versión no soportada → 426 salvo `/sync/*` y `/time` |
| `X-Device-Id` | → | Móvil (dispositivo vinculado) |
| `X-Play-Integrity` / `X-App-Attest-Assertion` | → | Opcional en `POST /punches` y `POST /devices`; `requestHash` = SHA-256 del JCS del sobre (SEC-015; veredicto como señal, sin caché) |
| `Idempotency-Key`, `If-Match`, `If-None-Match` | → | §1.4, §1.6 |
| `traceparent` | ↔ | Correlación W3C |
| `X-Request-Id` | ← | Se muestra en errores para soporte |
| `ETag`, `Location`, `Retry-After`, `Deprecation`, `Sunset` | ← | §1.6, §6.2 |
| `Cache-Control: no-store` | ← | En toda respuesta con datos personales y en descargas sensibles |

### 1.11 Archivos

- **Selfie-evidencia:** `PUT /punches/{clientPunchId}/selfie` directo a la API (05 §6.4, §7.5): la API verifica tipo real, EXIF y hash, cifra con CEK por objeto y escribe en Blob. **No** se emiten URL SAS para selfies (el contenido se cifra en la aplicación; cumple la intención de SEC-035).
- **Importaciones CSV (D57; resolución delegada del dueño del 12-dic-2026, PR #336):** **por la API, sin SAS**. `POST /imports` es **una sola** petición *multipart* (el campo `kind` y una sola parte de archivo) que recibe el CSV completo, persiste la importación y responde `202` con `Location`; no hay paso `complete`.
  - **Orden:** (1) autorización y política `imports` de §1.7 (si la petición excede un límite de subida, `429` con `Retry-After` antes de leer el cuerpo); (2) reserva de subida en SQL (06 ENT-ImportJob) y de la `Idempotency-Key` (§1.4); (3) lectura en *streaming*, sin *buffering* del cuerpo completo, al contenedor privado `imports` (05 §13.5) con prefijo `{tenantId}/` y nombre aleatorio, calculando el SHA-256 y contando los bytes mientras escribe; (4) una transacción, bajo el bloqueo por tenant de la reserva, que comprueba con *compare-and-set* que la reserva de subida y la de la `Idempotency-Key` siguen siendo de esta petición (si no, se revierte sin `202`, §1.4), registra la idempotencia, crea el `ImportJob` en `Uploaded`, cierra la reserva y encola la validación (Outbox + Hangfire).
  - **Tamaño:** ≤ 20 MB de CSV (20,971,520 bytes) y ≤ 25 MB de cuerpo HTTP (26,214,400 bytes, con los encabezados y todas las partes del *multipart*). Exceder cualquiera de los dos responde **413** `PayloadTooLarge`: antes de leer si `Content-Length` ya lo declara y, si no, en cuanto el conteo durante la lectura lo pasa, también con `Transfer-Encoding: chunked` o con un *multipart* mal formado. Un *multipart* inválido que no excede el tamaño responde 400 `ValidationFailed`. El gateway aplica a esta ruta una política WAF propia sin desactivar la inspección (ADR-009); como el WAF no garantiza inspeccionar todo el cuerpo, la API y el Worker validan el contenido completo.
  - **Versión exacta:** la validación y la confirmación trabajan sobre el archivo de `FileSha256`; antes de aplicar se revalidan el hash, los permisos del actor y los datos de negocio (06 ENT-ImportJob).
  - **Mismo archivo otra vez** (mismo `kind` y `FileSha256`, con otra `Idempotency-Key`): si el tenant tiene una importación de ese archivo en `Uploaded`, `Validating`, `Validated`, `Committing` o `Committed`, o el recibo de una ya aplicada, se responde **409** `ImportAlreadyExists`, se borra el blob y no se crea otro job (RF-ADM-007 CA2). El cuerpo lleva `existingImportId` solo si el actor puede consultar esa importación (`GET /imports/{id}`, §2.2); si no puede, o si el job ya se purgó y solo queda el recibo, no lleva ningún dato del job (ni id, ni estado, ni autor, ni fechas): solo dice que ese archivo ya no se puede importar. Dos subidas simultáneas del mismo archivo terminan igual: la violación de la UQ se traduce a ese `409`, nunca a un 500. Las importaciones en `Failed` o `Expired` no cuentan, porque 06 solo permite esos estados con cero filas aplicadas: el mismo archivo se puede volver a subir y crea un job nuevo.
  - **Limpieza:** al llegar a `Committed`, `Failed` o `Expired` (`Expired`: 24 h desde la subida sin llegar a `Committing`) empieza la limpieza del CSV: un job consulta la retención legal (si no se puede evaluar, pospone y alerta), borra el blob y verifica que ya no existe antes de registrarlo (`ImportFileDeleted`, borrado lógico); si Storage falla, conserva la referencia, reintenta y alerta. `Committing` no expira ni pierde el archivo, tampoco detenido. Toda subida abortada (413, 409, 422, desconexión o error) intenta borrar su blob en el acto y libera la `Idempotency-Key` que haya reservado (§1.4); los huérfanos que deje una caída o un borrado fallido los limpia el mismo job a partir de las reservas, que no se purgan hasta verificar el borrado (06 ENT-ImportJob, 05 §9.2). Que caduque un enlace no equivale a borrar el archivo.
  - **Bitácora** (06 ENT-ImportJob, Bitácora de la validación y la expiración; resolución delegada 8093441960 del PR #547): la validación y la expiración son hechos del sistema, sin usuario: `ImportValidated` (con los conteos de filas), `ImportValidationFailed` (con `reason`, código estable del catálogo, nunca una excepción cruda) e `ImportExpired` (con `scope.from`: `Uploaded`, `Validating` o `Validated`, el estado que ganó el *compare-and-set*); el fallo de la confirmación también: `ImportCommitFailed` (con `reason`: `RetriesExhausted`, `RowsNotValid`, `NoRowApplied`, `ImportFileMissing` o `ImportFileChanged`; 06 ENT-ImportJob, Fallo de la confirmación; P-10 y P-11, aprobadas por el dueño el 28-dic-2026), una sola vez por transición confirmada y sin datos del archivo ni de las filas, hashes de claves de negocio ni datos personales. La expiración usa el mismo plazo que la admisión del `commit` (se admite con `CreatedAtUtc > ahora − 24 h`, se vence con `<=`) y no borra el archivo ni las filas: `ImportExpired` no es `ImportFileDeleted` ni una purga.
  - **Contrato y clientes:** `POST /imports/{id}/complete` se retira. Nunca llegó a `openapi/v1.json` ni a un cliente generado (verificado el 12-dic-2026), así que retirarla no es un cambio incompatible de `v1` (§6.2); la parte 9f-2 publica `POST /imports` en el contrato generado y regenera el cliente (ADR-017).
  - El CSV de errores se protege contra fórmulas.
- **Adjuntos:** flujo de 3 pasos con **SAS de delegación de usuario** (Entra; las cuentas no tienen claves compartidas): `POST /attachments` → `{uploadUrl, expiresAt}` (≤ 5 min, solo `create`/`write`, contenedor `staging`, un blob) → el cliente sube → `POST …/{id}/complete` (la API valida tipo, tamaño, hash, cifra y mueve). Lo que no se completa en 15 min lo borra una regla de ciclo de vida.
- **Descargas** (exportaciones, constancias, adjuntos, selfies): siempre *stream* por la API autenticada, con bitácora (`SensitiveDataAccessed` o `ExportDownloaded`) y `Cache-Control: no-store`. Los **enlaces de descarga** de exportaciones (`downloadUrl`) llevan un token firmado ligado a usuario, tenant y archivo que **caduca en ≤ 24 h** y se regenera bajo demanda mientras el archivo exista (7 días) (D39, SEC-054); el token se suma a la sesión, no la reemplaza.

---

## 2. Autenticación y autorización

### 2.1 Clientes y flujos (05 §8.2, ADR-008)

| Cliente | Flujo | Credencial ante la API | Particularidades |
|---|---|---|---|
| **Web** (SPA React, mismo origen) | BFF: `Jornada.Api` es cliente confidencial OIDC (Code + PKCE) de `Jornada.Identity` | Cookie `__Host-jornada` (`HttpOnly`, `Secure`, `SameSite=Strict`; inactividad 30 min, absoluta 12 h) + `X-CSRF: 1` | La SPA nunca ve tokens. Endpoints `/bff/login`, `/bff/logout`, `/bff/session`, `/bff/switch-tenant` |
| **Móvil** (Expo) | Code + PKCE en navegador del sistema; *redirect* por App Link/Universal Link | `Authorization: Bearer` (JWT 15 min) + `X-Device-Id` | `refresh_token` exige `device_assertion` (JWT firmado con la llave del dispositivo); reutilización revoca la familia |
| **Kiosco** (Expo) | `client_credentials` + `private_key_jwt` (RFC 7523), cliente `kiosk:{kioskId}` | Bearer 10 min, alcance `kiosk:punch kiosk:qr` limitado a su centro; tras una revocación que no sea por compromiso, solo `kiosk:drain` durante 7 días (§4.6) | El kiosco **no** lee historiales; estado verificado en cada marcaje (caché 30 s) |
| **API pública** (Fase 2, RF-INT-004) | `client_credentials` por tenant (`api:{tenantId}:{name}`) | Bearer con alcances `read:employees`, `read:workdays`, `read:punches`, `read:requests`, `write:employees` | Mismas rutas `/api/v1`; solo endpoints marcados `x-public-api: true` |
| **Plataforma** | Realm de plataforma en `Jornada.Identity` (MFA + elevación JIT) | Cookie BFF de consola | `/api/v1/platform/*`; sin acceso a datos de trabajadores salvo `SupportAccessGrant` (claim `support_grant_id`) |

Un token lleva **un solo** `tenant_id` (05 §8.1); `TenantResolutionMiddleware` lo toma solo del token o de la cookie (nunca de cabeceras, ruta o cuerpo).

**Vínculo del contexto de sesión (`PROPUESTA`, no vinculante; recomendaciones técnicas del asistente autorizado por Eduardo: comentario 8168195806 del PR #582; para la app, comentario 8170225241 del PR #584; y sus precisiones, comentario 8172145333 del PR #585; no son resoluciones del dueño; pendiente de su decisión, `PREGUNTA ABIERTA Q-05` de §8).** Los clientes ya cierran la frontera entre sesiones cuando observan un cambio (web: un cliente de consultas por época, #582; app: épocas de la sesión y transporte cercado por época, #584, ya integrado en `549a889f`, `docs/development/blk-f0-011-app-movil.md` §2b). Este vínculo cubre el intervalo en que otra pestaña o el sistema sustituye la sesión y el cliente aún cree estar en la anterior. Nada de esta sección se implementa ni se exige mientras el dueño no apruebe 07, 05 y 08 con su política de compatibilidad.

- **Referencia de contexto.** `GET /bff/session` (web) y `GET /me/session` (app) devuelven una **referencia opaca de contexto** emitida por el servidor (nombre provisional `contextRef`). No es una credencial nueva: no es token ni cookie, no autentica por sí sola y no sirve fuera de la sesión que la emitió, salvo como prueba de origen del marcaje web sin firma, dentro de su ventana (viñeta propia), sin volver a autorizar nada con ella. Identifica la combinación de sesión autenticada real, tenant, sujeto y contexto de autorización o su versión, incluidos los cambios de alcance cuando se puedan acreditar.
- **En cada petición protegida.** Las lecturas, las escrituras y las reanudaciones (reintentos con la misma `Idempotency-Key`) llevan la referencia de la época del cliente que las originó, en una cabecera (nombre provisional `X-Session-Context`). Antes de leer, de escribir y de consultar o reservar la `Idempotency-Key`, el BFF o la API la comparan con la sesión autenticada real, el tenant, el sujeto y el contexto de autorización vigentes.
- **Cuándo cambia.** Una autenticación nueva cambia la referencia aunque sea la misma persona en el mismo tenant. También la cambian otro tenant (`/bff/switch-tenant`) y un cambio de roles, permisos o alcance acreditable. Una renovación legítima del mismo contexto (renovación de la cookie del BFF, rotación del `refresh_token` en la app, reautenticación reciente, 05 §8.3) **no** la cambia sin necesidad.
- **Lo que nunca hace.**
  - El tenant o el usuario de la cabecera nunca son autoridad: `TenantResolutionMiddleware` sigue tomándolos solo del token o de la cookie.
  - Ni la referencia, ni un derivado suyo (hash, cifrado), ni su comparación se escriben en logs, telemetría o bitácora.
  - La cabecera no sustituye MFA, la reautenticación, `X-CSRF` ni la autorización de cada recurso (§2.2, 05 §8.5).
  - `Cache-Control: no-store` se mantiene.
- **Sin coincidencia.** Si la referencia falta (una vez exigida), expiró o no coincide, la respuesta es un error tipado (código provisional `SessionContextMismatch`; se recomienda `409` sin `Retry-After`, y `401` con su desafío solo para una autenticación no válida, Q-05 punto 1), sin datos de identidad, tenant ni referencia ajena y sin efecto de negocio: ninguna lectura, escritura, reserva de `Idempotency-Key` ni registro de dominio bajo la sesión vigente. El cliente cierra la época anterior y vuelve a leer la sesión. **Nunca** reenvía automáticamente el cuerpo ni la clave de la sesión A bajo la sesión B. Una operación que el servidor ya admitió bajo A conserva su atribución a A. Este error no provoca un refresco OIDC, no consulta ni reserva la idempotencia, no afirma que el efecto de un intento anterior no ocurrió y nunca se confunde con el `409 IdempotentRequestAlreadyApplied` de Q-04: el cliente cierra la época, vuelve a leer y reconcilia con autorización, sin repetir automáticamente.
- **Elementos firmados, fuera de la exigencia (`SUPUESTO`; D18, RNF-028, P-A1 «Marcaje nunca se pierde», RN-065, AI-01 §4 inv. 3; revisiones `5081171365` y `5081206205`).** `POST /sync/punches`, `POST /punches` con sobre firmado, `POST /sync/notices` (cada aviso firmado con la llave del dispositivo, §4.9) y `PUT /punches/{clientPunchId}/selfie` de un marcaje con sobre firmado **no** se rechazan por la referencia. La selfie se juzga por el `selfieSha256` que va dentro del sobre firmado (el `Content-Digest` debe coincidir, con `422 SelfieHashMismatch` si no) y por la identidad de captura de ese sobre, nunca por la sesión que la sube: así un marcaje sincronizado tras volver a autenticarse no queda sin su evidencia (D11, D27, SEC-043, RNF-019; revisión `5086369415`). La exención cubre solo los elementos realmente autenticados por el contrato de sobre y firma, nunca una ruta por su nombre ni un campo que mande el cliente: la exención depende solo de que sean válidos la firma, JCS y la identidad de captura (vínculo, tenant, trabajador, dispositivo y llave). La secuencia, la revocación del dispositivo (BLK-F1-013; §4.6, SEC-018: se acepta con `DeviceRevokedAfterCapture`) y el permiso o empleo vigente (RN-144: un `PunchAttempt` atribuible) no deciden la exención: se resuelven después con sus reglas de siempre (§4.4, §4.6, RN-144) y nunca con un rechazo por la referencia (revisión `5086347337`). Un sobre o un aviso válido se juzga por su firma e identidad de captura (tenant, trabajador, dispositivo y llave, BLK-F1-013), no por la sesión que lo sincroniza. Si la referencia falta o no coincide, se procesa igual con las reglas de §4.4, §4.5 y §4.9 y BLK-F1-013, y el desajuste solo se cuenta, sin datos personales. Así, volver a autenticarse entre la captura y la sincronización nunca descarta un marcaje real ni deja sin evaluar un aviso (`NotifiedInAdvance`, RN-065). Quién puede drenar una cola sigue las reglas propuestas para BLK-F1-012/014 (la misma identidad acreditada, nunca bajo otra; el kiosco aparte): la sesión B no ve, no drena ni recibe la respuesta de los elementos de A, y la falta de referencia no equivale a aceptación ni permite atribuirlos a B. Un rechazo de sincronización no borra la cola; la recuperación durable y la deduplicación conservan la evidencia. Queda en Q-05, punto 6.
- **Marcaje web sin firma (`SUPUESTO`; D18, P-A1; revisión `5081218445`).** `POST /punches` de la web no trae sobre firmado. Si trae una referencia **presente y válida** que demuestra que la originó la **misma persona** en el **mismo tenant**, y no coincide solo porque esa persona volvió a autenticarse o cambió de alcance, el marcaje **no** se rechaza por la referencia, pero solo si se cumple todo esto (comentario 8172145333, punto 8): es la recepción original, nunca un reenvío automático; la referencia histórica es auténtica y todavía verificable dentro de una ventana que apruebe el dueño, nunca una expirada, revocada o alterada; es el mismo trabajador acreditado, con autorización vigente para marcar y sin revocación ni cambio de vínculo que invalide su identidad; y se aplican la misma clave e idempotencia y las reglas de hora y evidencia de siempre. La referencia no firma el cuerpo ni demuestra el instante físico: no se reconstruye la hora ni se registra bajo otra persona. El desajuste solo se cuenta. Si algo no se cumple, el cliente dice que **esta solicitud no se admitió** (nunca «tu marcaje anterior no se registró» sin una reconciliación autorizada, porque un intento previo incierto pudo haberse admitido) y ofrece marcar de nuevo o corregir por el flujo vigente, sin inventar el instante ni reintentar bajo otra sesión. Esta excepción no se extiende a ninguna otra escritura, y ella y su ventana son una decisión normativa del dueño. Si la referencia **falta** (no hay cómo saber quién originó la petición; revisión `5081247046`) o la sesión vigente es de **otra persona u otro tenant**, se trata como falla de identidad: se rechaza sin efecto, la pestaña vieja cierra su época y la persona vuelve a marcar con su propia sesión. Queda en Q-05, punto 8.
- **Rutas especiales.** `GET /bff/session` y `GET /me/session` son el arranque (_bootstrap_): no exigen la referencia, la emiten. Las rutas públicas (`/verify`, 07 API-PublicVerify), `/bff/login`, las de salud y versión y `/time` tampoco la exigen. `POST /bff/logout` autenticado y `POST /bff/switch-tenant` **sí** la exigen, porque tienen efecto (revocan o cambian la sesión): con CSRF y MFA como hoy, una pestaña de A nunca revoca ni cambia la sesión B por una cookie sustituida; ante un desajuste el servidor no toca B, y el cliente cierra A localmente y confirma la intención con la sesión recién leída. El logout ya sin sesión sigue siendo idempotente. Plataforma, soporte y la API pública necesitan su propia matriz; no se supone que usan la sesión del trabajador. El cliente no crea un ciclo de sesión ni guarda en caché datos de una época sin verificar.
- **Despliegue.** Coordinado y por compuertas, no por una fecha: primero la emisión de la referencia; luego los lectores y el cliente generado que aceptan el contrato anterior y los códigos nuevos; después la comprobación en modo de observación, solo con contadores agregados, hasta acreditar la cobertura de rutas y clientes y la ausencia de cruces y de errores de arranque; finalmente la exigencia, con la bandera apagada hasta un GO explícito. Un rollback es compatible y no reabre una frontera ya exigida. Una vez exigida, falla cerrada en las rutas que la exigen, sin excepción permanente para clientes antiguos en ellas: una app sin soporte recibe el `426` de la versión mínima (§1.3). La excepción permanente de RNF-028 se mantiene: `/sync/*` y `/time` nunca responden `426`, para que una app N-2 siga entregando su cola sin conexión (D18, TST-060); no es una exención de autenticación ni de la validación de los sobres. De la referencia quedan fuera las rutas especiales que no la exigen (viñeta anterior), los elementos firmados, `/time` (que no devuelve datos de nadie) y, en las condiciones de su viñeta (referencia presente de la misma persona y el mismo tenant), el marcaje web sin firma.
- **App (Bearer y dispositivo, comentario 8170225241).** En la app la referencia se liga a su contexto de `Authorization: Bearer` y `X-Device-Id` (y a `device_assertion` en el refresco), no a la cookie ni a `X-CSRF` de la web. El servidor decide la identidad y el permiso, con la transición de versiones de autorización, el error tipado, el rechazo sin efecto y nunca un reenvío bajo otra identidad. El kiosco es otra frontera (identidad del dispositivo) y queda fuera de esta propuesta.
- **Pruebas de integración propuestas** (sesiones sintéticas, sin credenciales reales, dos pestañas o dos sesiones):
  - A→B antes de que el cliente vuelva a leer la sesión;
  - una lectura y una escritura, con su reintento, que llevan el contexto de A;
  - el mismo usuario y tenant con una autenticación nueva;
  - un `POST /sync/punches` y un `POST /punches` con sobre firmado cuya referencia falta o no coincide, y que aun así se procesan con su identidad de captura (D18, P-A1);
  - un `PUT /punches/{clientPunchId}/selfie` con la referencia de la época anterior tras volver a autenticarse, que se guarda si su hash coincide con el `selfieSha256` firmado y se rechaza con `422 SelfieHashMismatch` si no, sin mirar la referencia (D11, D27);
  - un `POST /sync/notices` firmado en el mismo caso, que se procesa y evalúa `NotifiedInAdvance` (RN-065);
  - un `POST /punches` web sin firma de la misma persona y el mismo tenant tras una reautenticación con su referencia presente (se procesa), frente al que llega sin referencia o es de otra persona u otro tenant (se rechaza sin efecto);
  - una referencia falsificada, expirada o revocada; un cambio de trabajador o de permisos en el mismo tenant; una lectura y una escritura con la autorización reducida;
  - un `POST /bff/logout` o `/bff/switch-tenant` desde una pestaña antigua, que no revoca ni cambia la sesión B;
  - un doble envío y un resultado incierto, y sesiones concurrentes;
  - un lote mixto de `/sync`, una firma inválida, A→B, A que vuelve a autenticarse, un aviso firmado de una app N-2 y una revocación, sin perder ni inventar `NotifiedInAdvance`;
  - un despliegue mixto y su rollback;
  - una app N-2 sin la cabecera que entrega su cola por `/sync/*` sin recibir `426` (RNF-028, TST-060);
  - un cambio de permisos o de alcance;
  - una renovación legítima, que conserva la referencia;
  - la expiración;
  - `401` y `403`;
  - una petición ya admitida bajo A frente a una aún no admitida;
  - ningún efecto ni registro de B por un intento de A;
  - la app con Bearer y `X-Device-Id`, incluido el refresco con `device_assertion`.

### 2.2 Roles, permisos y alcance

- **Roles base** de 02 §5.2 → permisos finos de `PermissionMatrix` (05 §8.5), cargados por request desde `org.RoleAssignment` (`HybridCache` 60 s). `Manager` se deriva de `org.ManagerClosure` (directo o cadena completa según política) y `Delegate` de `req.ApprovalDelegation` vigente.
- **Alcance** por permiso (05 §4.6): `Self`, `Team` (jefe/delegado), `Org` (RH, Nómina, Auditor y DeviceAdmin según `ScopeType`/`ScopeId` de su asignación: tenant, razón social, centro, departamento), `Tenant` (TenantAdmin). Toda consulta aplica `.WhereInScope(scope)`; acceso a un recurso fuera del alcance → 404.
- **MFA obligatoria** para `Manager`, `HrGeneralist`, `TenantAdmin`, `Payroll`, `Auditor`, `DeviceAdmin`, `ExecutiveViewer` y plataforma (SEC-024).
- **`ExecutiveViewer`** (D40): solo agregados de `API-Reports`/`API-Metrics` con supresión de celdas `< P.Reports.min_cell_size` personas (5; 10 en salud, licencias y suspensiones) y supresión complementaria (04 §8.3); ninguna respuesta incluye listas de personas ni `employeeId` (prueba generada, §2.4).
- **Jefe directo** (D38): `Manager` sale del `ManagerAssignment` vigente (uno a la vez); los equipos (`/teams/{id}/members`, membresía múltiple) solo dan alcance `Team` de consulta para quien tenga un `RoleAssignment` con `ScopeType = Team`.
- **Reautenticación ≤ 10 min** (`ReauthenticationRequired`) para: exportaciones, descargas de exportaciones, ver selfie o coordenadas o adjuntos de salud, cambiar geocercas, rangos IP, reglas de verificación, roles, retención y legal hold, resolver correcciones (`EmployerResolved`), reemplazar dispositivo y, si `Correction.reauth_on_accept`, aceptar correcciones.
- **Datos sensibles** (selfie, coordenadas, documentos de salud): además del rol, `org.SensitiveDataGrant` vigente; cada acceso escribe `SensitiveDataAccessed` (PRV-032). Por D31, esas vistas existen **solo en web** (`x-clients: [web]`): desde el móvil devuelven 403.

### 2.3 Matriz grupo de endpoints × rol

`S` = propio · `T` = equipo (jefe o delegado) · `O` = alcance organizacional asignado · `A` = todo el tenant · `R` = solo lectura · `G` = solo agregados con mínimo de celda (D40) · `—` = sin acceso. EMP Trabajador · MGR Jefe/Delegado · HR RH · ADM TenantAdmin · PAY Nómina · AUD Auditor · DEV DeviceAdmin · EXE `ExecutiveViewer` · KSK Kiosco · PLA PlatformAdmin · SUP Soporte (con acceso asistido vigente). Las filas usan los grupos `API-*` de §3; el texto entre paréntesis indica el subconjunto de rutas.

| Grupo | EMP | MGR | HR | ADM | PAY | AUD | DEV | EXE | KSK | PLA | SUP |
|---|---|---|---|---|---|---|---|---|---|---|---|
| API-System, API-Session | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | `time` | ✓ | ✓ |
| API-Me (perfil, contexto, historial propio) | S | S | S | S | S | S | S | S | — | — | — |
| API-Punches (registrar) | S | S | S | S | S | — | — | — | ✓ (su centro) | — | — |
| API-Punches (consultar de otros) | — | T R | O R | A R | O R | O R | — | — | — | — | R |
| API-Punches (evidencia: selfie y coordenadas, solo web) | S (sus coordenadas en historial, PRV-017) | — | O + grant | A + grant | — | O R + grant | — | — | — | — | — |
| API-Sync | S | S | S | S | S | — | — | — | ✓ | — | — |
| API-Devices | S | S | S | S | S | — | — | — | — | — | — |
| API-PunchReviews | — | T | O | A | — | O R | — | — | — | — | R |
| API-Corrections | S (aceptar, rechazar, solicitar) | T (proponer si política) | O (proponer, resolver) | A | O R | O R | — | — | — | — | R |
| API-Timesheets | S | T R | O | A | O R | O R | — | — | — | — | R |
| API-Notices (retardo, salida, inasistencia) | S | T (enterado, clasificar) | O | A | O R | O R | — | — | — | — | R |
| API-Requests, API-Vacations, API-Overtime | S | T | O | A | O R | O R | — | — | — | — | R |
| API-Approvals (bandeja, decisiones y delegaciones) | — | T | O (reasignar) | A | — | — | — | — | — | — | — |
| API-Team (mi equipo hoy) | — | T | O | A | — | — | — | — | — | — | R |
| API-Team (exportación CSV de la lista) | — | T | O | A | — | — | — | — | — | — | — |
| API-Admin-Organization (razones sociales, centros, estructura, equipos, trabajadores, importación, invitaciones) | — | — | O | A | — | O R | — | — | — | — | R |
| API-Kiosks (administración de kioscos y credenciales) | — | — | O R (credenciales: O) | A | — | — | O | — | — | — | R |
| API-Geofences (geocercas y simulación; reautenticación) | — | — | O | A | — | O R (historial) | O R | — | — | — | R |
| API-Admin-Policies (políticas, reglas, rutas, horarios, festivos, modalidades, tipos de ausencia) | — | — | O | A | — | O R | — | — | — | — | R |
| API-Admin-Policies (roles y permisos de datos sensibles) | — | — | — | A | — | — | — | — | — | — | — |
| API-Admin-Policies (convenio y aviso, administración) · API-Agreement, API-Privacy (trabajador) | S (aceptar) | S | O R | A | — | O R | — | — | — | — | R |
| API-Admin-Policies (retención) · API-Privacy-Admin (legal hold) | — | — | O R | A | — | O R | — | — | — | — | — |
| API-Admin-Policies (bitácora `/audit-entries`) | — | — | O R | A R | — | O R | O R (dispositivos) | — | — | — | — |
| API-Privacy-Admin (ARCO) | S (crear y consultar propias) | — | O | A | — | O R | — | — | — | — | — |
| API-PayPeriods | — | — | O | A | O | O R | — | — | — | — | R |
| API-Reports, API-Metrics | S (propios) | T | O | A | O | O | — | G | — | — | R |
| API-Reports (exportación síncrona) y API-Exports (reportes) | — | T | O | A | O | O | — | — | — | — | — |
| API-Exports (autoridad) | S (constancia propia) | — | O | A | — | O (si se otorga) | — | — | — | — | — |
| API-Exports (nómina) | — | — | O | A | O | — | — | — | — | — | — |
| API-Integrity | — | — | O R | A R | — | O R | — | — | — | — | R |
| API-Notifications | S | S | S | S | S | S | S | S | — | — | — |
| API-SupportAccess (tenant aprueba) | — | — | — | A | — | — | — | — | — | — | solicita |
| API-Platform | — | — | — | — | — | — | — | — | — | ✓ | R |
| API-PublicVerify (sin sesión) | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ | ✓ |

La matriz fina (permiso por endpoint) vive en `PermissionMatrix` y se publica en el OpenAPI (`x-permission`).

### 2.4 Pruebas generadas

- **Permisos:** `PermissionMatrix` × endpoints del OpenAPI → cada combinación rol × endpoint devuelve lo esperado; un endpoint sin entrada en la matriz rompe el pipeline (SEC-029).
- **Aislamiento:** para cada endpoint con IDs en ruta o cuerpo, token del tenant A con IDs de B → 404 (SEC-003).
- **Clientes:** endpoints `x-clients: [web]` llamados con Bearer móvil → 403.
- **Agregación mínima (D40):** para cada endpoint accesible por `ExecutiveViewer`, la respuesta con datos sintéticos no contiene `employeeId` ni nombres, y toda celda con menos de `P.Reports.min_cell_size` personas aparece suprimida.

---

## 3. Catálogo de endpoints

Rutas relativas a `/api/v1` salvo indicación. Columna **Idem.**: `K` = `Idempotency-Key` obligatoria · `N` = clave natural (`clientPunchId`/`clientNoticeId`) · `E` = `If-Match` · `—` = no aplica. Roles con las abreviaturas de §2.3; el alcance se aplica siempre. Las respuestas de lista usan la envoltura de §1.5. Columna **Traza**: los requisitos que la ruta cumple o alimenta, completos. Cuando otros bloques implementan uno de esos RF sin construir la ruta (consumen su dato o cumplen el RF de forma transversal), el propósito nombra al bloque **dueño** de la ruta (`dueño: BLK-…`): la traza no cambia y `tools/build_matrix.py` asigna el grupo de la ruta solo a ese bloque en 10 §3.7.

### API-System — tiempo, salud, versión

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/time` | Instante del servidor con ms para la hora confiable (no responde 426) | Cualquiera autenticado; kiosco | — | RN-007, 05 §6.5 |
| GET | `/app-versions/{platform}` | Versión mínima, recomendada y bandera *kill switch* | Anónimo | — | RNF-028, 05 §15.3 |
| GET | `/health/live`, `/health/ready` (fuera de `/api/v1`) | Salud para App Service y sintéticos; sin datos | Anónimo (solo red interna para `ready`) | — | 05 §16 |

`GET /time` → `200 {"serverInstant":"2027-01-15T13:00:04.210Z","maxClockSkewSeconds":300,"offlineMaxWindowHours":72,"timeToken":"q0Zr…"}`; `Cache-Control: no-store`. `timeToken` = `base64url(HMAC-SHA256(K_time, deviceId ‖ serverInstant))` con una llave de plataforma en Key Vault (`time-token-v{n}`, rotación con traslape): autentica que ese instante lo emitió el servidor para ese dispositivo (§4.7).

### API-Session — sesión, tenant y activación

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/bff/login?returnUrl=` | Inicia OIDC (BFF) | Anónimo | — | 05 §8.2 |
| POST | `/bff/logout` | Cierra sesión y revoca refresh | Web | — | SEC-026 |
| GET | `/bff/session` | Usuario, tenant, roles, permisos efectivos, `reauthValidUntil` | Web | — | 05 §8.5 |
| POST | `/bff/switch-tenant` | Cambia de tenant (nuevo login con `tenant_hint`) | Web | — | 05 §8.1 |
| GET | `/me/session` | Igual que `/bff/session` para Bearer | Móvil | — | — |
| GET | `/me/tenants` | Tenants a los que pertenece el usuario | Web, móvil | — | 05 §8.1 |
| POST | `https://id.jornada.mx/api/activation/start` | Valida código de activación (impreso, QR, correo o SMS) y envía OTP si hay teléfono | Anónimo (`auth-sensitive`) | — | RF-ADM-008, 05 §8.4 |
| POST | `https://id.jornada.mx/api/activation/verify-otp` | Verifica OTP (5 min, ≤ 5 intentos) y continúa el login OIDC con `login_hint=activation:{id}` | Anónimo | — | SEC-027 |

Endpoints OIDC estándar del host de identidad (`/connect/authorize`, `/connect/token`, `/connect/revoke`, `/connect/logout`, `/.well-known/openid-configuration`) no se repiten aquí.

### API-Me — trabajador

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/me` | Perfil del trabajador: centro, razón social, modalidad, horario del día, estado del convenio | EMP | — | UX-041 |
| GET | `/me/punch-context` | Todo lo que la app necesita para marcar offline: regla de verificación efectiva por tipo, canales permitidos, geocercas vigentes (GeoJSON + versión), horario de hoy y mañana, ventana offline, umbral de reloj, siguiente acción esperada | EMP | — | RF-VER-010, RN-141, 05 §6.3 |
| GET | `/me/workdays?from=&to=` | Jornadas calculadas (día) con tramos, pausas, totales, incidencias y banderas | EMP | — | RF-MAR-013, RN-031 |
| GET | `/me/workdays/{workdayDate}` | Detalle del día con marcajes (valor original y vigente), correcciones y anotaciones | EMP | — | RF-COR-007, UX-021 |
| GET | `/me/summary?granularity=week\|month&from=&to=` | Resumen trabajado vs. programado, retardos, extra, ausencias | EMP | — | RF-MAR-013 |
| GET | `/me/documents` | Constancias, convenios aceptados, constancias de vacaciones | EMP | — | UX-042 |
| POST | `/me/certificates` | Genera constancia PDF del registro (≤ 12 meses) → `ExportJob` `EmployeeCertificate` | EMP | K | RF-MAR-014 |
| GET | `/me/data` | "Mis datos": inventario de lo que se guarda y plazos (aviso simplificado) | EMP | — | PRV-017, UX-043 |

### API-Agreement y API-Privacy — convenio y aviso (trabajador)

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/me/agreement` | Versión vigente por aceptar, estado (`WithoutAgreement`, `Accepted`, `PendingReacceptance`, `Declined`), contenido y `contentSha256` | EMP | — | RN-168, RN-189 |
| POST | `/me/agreement/accept` | Acepta la versión (`{versionId, contentSha256}`); evidencia RN-161 | EMP | K | RF-ADM-013, D15 |
| POST | `/me/agreement/decline` | Declina (no bloquea el marcaje) | EMP | K | D15 |
| GET | `/me/agreement/versions/{versionId}/document` | PDF de lo aceptado | EMP | — | RF-ADM-013 |
| GET | `/me/privacy-notice` | Aviso simplificado y enlace al integral | EMP | — | PRV-005 |
| POST | `/me/privacy-notice/acknowledge` | Registra `PrivacyNoticeShown` | EMP | K | PRV-004 |
| GET | `/me/consents` · POST `/me/consents/{purpose}/grant` · POST `/me/consents/{purpose}/revoke` | Consentimientos separados y revocables (ubicación informativa, comunicaciones; biometría en Fase 2) | EMP | K | RF-ADM-014, PRV-006/008 |

### API-Devices — vinculación del dispositivo móvil

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/devices/challenges` | Reto de un solo uso (5 min) para atestación | EMP (móvil) | — | SEC-015, 05 §6.1 |
| POST | `/devices` | Vincula el dispositivo con su llave pública y atestación | EMP (móvil) | K | RF-VER-013, SEC-022 |
| GET | `/me/devices` | Dispositivos vinculados | EMP | — | RF-VER-013 |
| POST | `/me/devices/{deviceId}/revoke` | Desvincula (bloqueado si hay pendientes declarados por la app) | EMP | — | RF-MAR-006 CA3 |
| POST | `/employees/{employeeId}/devices/{deviceId}/revoke` | Revocación por RH (pérdida, robo) | HR, ADM | — | SEC-018 |

`POST /devices` (cuerpo):
```json
{
  "challengeId": "0193f2b0-1c2d-7e3f-8a9b-0c1d2e3f4a5b",
  "installationId": "0193f2b0-aaaa-7bbb-8ccc-0ddd1eee2fff",
  "publicKeyJwk": { "kty": "EC", "crv": "P-256", "x": "f83OJ3D2xF1Bg8vub9tLe1gHMzV76e8Tus9uPHvRVEU", "y": "x_FEzRu9m36HLN_tue659LNpXW6pCyStikYjKIWI5a0" },
  "keyStorage": "StrongBox",
  "platform": "Android", "model": "SM-A145M", "osVersion": "14", "appVersion": "1.6.0",
  "attestation": { "kind": "AndroidKeyAttestation", "certificateChain": ["MIIC…", "MIIC…"], "playIntegrityToken": "eyJ…" },
  "replaceDeviceId": null
}
```
`201` → `{"deviceId":"…","status":"Active","keyStorage":"StrongBox","attestationResult":"Verified","offlineMaxWindowHours":72,"replacedDeviceId":null}`. Para iOS: `"attestation": {"kind":"AppleAppAttest","keyId":"…","attestationObject":"o2Nm…","clientDataHash":"…"}`. Sin hardware seguro: `keyStorage = "Software"` → aceptado con ventana offline de 24 h (`WeakKeyStorage`, 05 §6.6). Errores: `DeviceLimitReached` (exige `replaceDeviceId` + reautenticación con OTP), `ValidationFailed` (reto vencido).

### API-Punches — marcajes

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/punches` | Registrar marcaje en línea (app, kiosco o web) | EMP, KSK | N | RF-MAR-001..003, 015, 016; RN-007, RN-141..144 |
| GET | `/me/punches?fromInstant=&toInstant=&cursor=` | Historial propio de marcajes (31 días se cachean en la app) | EMP | — | RF-MAR-013 |
| GET | `/punches/{punchId}` | Detalle: valor original y vigente, estado, verificación, señales (categoría para el trabajador; detalle para revisores) | EMP (propio), MGR, HR, ADM, AUD | — | RF-MAR-012, RN-143 |
| GET | `/punches/{punchId}/receipt` | Comprobante (`PunchReceipt`): folio, horas local y de referencia, método, estado, huella | EMP (propio), HR | — | RF-MAR-012 |
| GET | `/punches?employeeId=&workSiteId=&from=&to=&status=&folio=` | Búsqueda por RH o jefe (incluye por folio) | MGR, HR, ADM, AUD | — | RF-MAR-012 CA1 |
| PUT | `/punches/{clientPunchId}/selfie` | Sube la selfie-evidencia (`image/jpeg`, ≤ 2 MB, `Content-Digest`) | EMP, KSK | N | D11, D27, RNF-019 |
| GET | `/punches/{punchId}/selfie` | Ver selfie (web, reautenticación, grant, bitácora) | HR, ADM, AUD (grant) | — | PRV-032, D31 |
| GET | `/punches/{punchId}/location` | Coordenadas descifradas (web, reautenticación, grant, bitácora); al trabajador solo las propias | EMP (propio), HR, ADM (grant) | — | PRV-017, PRV-032 |
| POST | `/punches/{punchId}/annotations` | Nota del trabajador sobre su marcaje (≤ 1,000 caracteres; no lo modifica) | EMP | K | D30 |
| GET | `/punches/{punchId}/annotations` | Notas del marcaje | EMP (propio), MGR, HR, ADM, AUD | — | D30 |
| PUT/PATCH/DELETE | `/punches/{punchId}` | **No existe**: 405 `PunchEditNotAllowed` + bitácora | — | — | RF-MAR-017 |

**`POST /punches` — sobre firmado (app y kiosco) o sin firma (web).** Mismo esquema que un elemento del lote (§4.2):

```json
{
  "envelope": {
    "v": 1,
    "clientPunchId": "0193f2a9-7c1e-7d2a-9f10-3b8c2d4e5f60",
    "employeeId": "0193c1d0-4e5f-7a6b-8c7d-9e0f1a2b3c4d",
    "deviceId": "0193c1e2-1111-7222-8333-944455566677",
    "deviceSeq": 311,
    "type": "ClockIn",
    "breakType": null,
    "segmentKind": "Work",
    "time": {
      "deviceWallClock": "2027-01-15T09:02:30.000-06:00",
      "monotonicNs": "812345678901234",
      "bootId": "57",
      "lastSync": { "serverInstant": "2027-01-15T13:00:04.210Z", "monotonicNs": "805145600000000", "bootId": "57", "timeToken": "q0Zr…" }
    },
    "captureTz": "America/Mexico_City",
    "evidence": {
      "location": { "lat": "19.432608", "lon": "-99.133209", "accuracyM": 12, "fixAt": "2027-01-15T15:01:55.000Z", "mocked": false, "approximate": false },
      "qr": null,
      "selfieSha256": "q1w2e3r4t5y6u7i8o9p0a1s2d3f4g5h6j7k8l9z0x1c",
      "kioskIdentification": null
    },
    "comment": null,
    "appVersion": "1.6.0"
  },
  "signature": "MEUCIQDx8m…"
}
```

- **Web:** `signature = null`, `deviceId = null`, `employeeId` se ignora (sale de la sesión), `time` solo con `deviceWallClock`; la IP la toma el servidor (05 §7.6).
- **Kiosco:** `deviceId = kioskId`, `evidence.kioskIdentification = {"method":"Pin","employeeNumber":"10234","pinCipher":"<RSA-OAEP base64url>"}` o `{"method":"Card","cardToken":"JCD1…"}`; el servidor re-verifica el PIN (`KioskPinMismatch`, RN-151).

Respuestas:
- `201 Created` (`Location: /api/v1/punches/{punchId}`):
  ```json
  {
    "outcome": "Accepted",
    "serverInstant": "2027-01-15T15:02:11.490Z",
    "punch": {
      "punchId": "0193f2aa-5b6c-7d8e-9f00-112233445566",
      "clientPunchId": "0193f2a9-7c1e-7d2a-9f10-3b8c2d4e5f60",
      "folio": "J-7K3P9-Q2D4X",
      "type": "ClockIn",
      "occurredAt": "2027-01-15T15:02:11.482Z",
      "occurredAtSource": "ServerReceipt",
      "local": { "referenceTime": "2027-01-15T09:02:11.482-06:00", "referenceTimeZone": "America/Mexico_City",
                 "captureTime": "2027-01-15T09:02:11.482-06:00", "captureTimeZone": "America/Mexico_City" },
      "status": "Valid",
      "statusReasonCategory": null,
      "verification": { "outcome": "Pass", "methods": [ { "method": "Geofence", "result": "Inside" }, { "method": "SelfieEvidence", "result": "Pass" } ] },
      "workSite": { "id": "0193a0aa-0000-7000-8000-000000000001", "name": "Planta Norte" },
      "municipality": "Culiacán, Sin.",
      "fingerprint": "8F3K2M9Q",
      "evidenceUpload": { "selfieRequired": true, "uploadPath": "/api/v1/punches/0193f2a9-7c1e-7d2a-9f10-3b8c2d4e5f60/selfie" }
    }
  }
  ```
- `200 OK` con `"outcome": "Duplicate"` y el marcaje original (mismo folio).
- `409 PunchNotRecorded` con extensiones `attemptId`, `reason` (`InactiveEmployment`, `QrSignatureInvalid`, `DeviceRevokedBeforeCapture`, `KioskRevokedBeforeCapture`, `ChannelNotAllowed`): se guardó un `PunchAttempt` (RF-MAR-001 CA3).
- `422 PunchRejected` con `reason` (`SignatureInvalid`, `UnknownDevice`, `MalformedEnvelope`, `EmployeeDeviceMismatch`): no atribuible, va a `RejectedSubmission`.
- Un marcaje con verificación fallida **no** es error: `201` con `"status": "UnderReview"` y `statusReasonCategory` (`LocationNotVerified`, `TimeNotVerified`, `DeviceNotVerified`, `IdentityNotVerified`, `OutOfSequence`) — el trabajador ve la categoría, no la heurística (RN-143).

**`PUT /punches/{clientPunchId}/selfie`:** cuerpo binario `image/jpeg`; cabecera `Content-Digest: sha-256=:<base64>:` (RFC 9530). `204` si el hash coincide con `selfieSha256` firmado (si traía EXIF se recodifica y se marca `EvidenceReencoded`, SEC-043); `409 SelfieAlreadyStored`; `422 SelfieHashMismatch` (el dispositivo la marca fallida; no se reintenta); `404` si el marcaje aún no se sincroniza (reintentar después del `Accepted`); `413`, `415`.

**`GET /punches/{punchId}/receipt`** → `{"folio","type","occurredAt","local",…,"workSite","municipality","method":"Geofence + foto","status","fingerprint","verificationCode":null}`; el comprobante provisional offline lo arma la app y se reemplaza al sincronizar.

### API-Sync — sincronización offline

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/sync/punches` | Lote FIFO de ≤ 50 marcajes firmados (no responde 426) | EMP (móvil), KSK | N por elemento | RF-MAR-005..007, RNF-007/008, D25 |
| POST | `/sync/notices` | Lote de avisos de retardo, salida e inasistencia encolados offline | EMP (móvil) | N por elemento | RNF-007, 05 §6.4 |

Protocolo completo en §4.

### API-Kiosks — kiosco (dispositivo) y su administración

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/kiosks` | Alta de kiosco en un centro (modo, métodos de identificación) | DEV, ADM | K | RF-ADM-016 |
| POST | `/kiosks/{kioskId}/pairing-codes` | Código de un solo uso (10 min) que incluye el `ShortCode` del tenant | DEV, ADM | K | RF-ADM-016 CA1 |
| POST | `/kiosks/pair` | Canje del código por el kiosco: registra su llave y recibe `K_kiosk` (una sola vez) y datos OIDC | Anónimo (`auth-sensitive`) | — | SEC-018, ADR-006 |
| GET | `/kiosks?workSiteId=&status=` · GET `/kiosks/{kioskId}` | Lista y estado (último latido, cola, batería, versión) | DEV, ADM, HR (R) | — | RF-ADM-016 |
| PUT | `/kiosks/{kioskId}` | Configuración (nombre, modo, métodos, paso del QR) | DEV, ADM | E | RF-ADM-016 |
| POST | `/kiosks/{kioskId}/rotate-qr-secret` | Rotación del secreto (a demanda; automática cada 90 días) | DEV, ADM | — | ADR-006 |
| POST | `/kiosks/{kioskId}/revoke` | Revocación inmediata (QR inválidos al instante) | DEV, ADM | — | RF-ADM-016 CA3 |
| GET | `/kiosks/me/config` | Configuración vigente del kiosco, centro, zona, regla de verificación | KSK | — | 05 §7.4 |
| GET | `/kiosks/me/roster?since=` | Plantilla del centro para identificación offline: número de empleado, nombre corto, verificador PBKDF2 del PIN, foto opcional; incremental | KSK | — | RF-VER-005, 05 §7.4 |
| GET | `/kiosks/me/revocations?since=` | Credenciales QR impresas revocadas | KSK | — | 05 §7.4 |
| GET | `/kiosks/me/qr-secret` | Entrega única del secreto nuevo tras una rotación pendiente | KSK | — | ADR-006 |
| POST | `/kiosks/me/heartbeat` | Latido cada 60 s (cola, batería, versión, modo dedicado) | KSK | — | RF-ADM-016 CA2 |
| POST | `/employees/{employeeId}/kiosk-credentials` | Emite PIN (se muestra una vez) o credencial QR imprimible | HR, ADM | K | RF-VER-005 |
| POST | `/employees/{employeeId}/kiosk-credentials/{id}/revoke` | Revoca credencial | HR, ADM | — | 05 §7.4 |

`POST /kiosks/pair` → `201`:
```json
{
  "kioskId": "0193d0aa-…", "tenantShortCode": "T4KQ", "kioskShortCode": "8H2M",
  "oidc": { "clientId": "kiosk:0193d0aa-…", "tokenEndpoint": "https://id.jornada.mx/connect/token",
            "scopes": ["kiosk:punch", "kiosk:qr"], "assertionAlg": "ES256" },
  "qrSecret": "base64url-256-bits", "qrSecretVersion": 1, "qrStepSeconds": 30,
  "workSite": { "id": "…", "name": "Planta Norte", "timeZone": "America/Mazatlan" },
  "mode": "Both", "identificationMethods": ["Pin", "Card"]
}
```
El QR rotativo **lo calcula el kiosco offline** (ADR-006); la API no lo genera. La validación del QR ocurre al recibir el marcaje que lo trae (`evidence.qr`).

### API-Geofences — verificación de ubicación (administración y simulación)

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/work-sites/{workSiteId}/geofences` | Geocercas y su versión vigente | HR, ADM, DEV (R) | — | RF-ADM-004 |
| POST | `/work-sites/{workSiteId}/geofences` | Nueva geocerca (círculo o polígono GeoJSON) | HR, ADM (reauth) | K | RF-ADM-004 |
| PUT | `/geofences/{geofenceId}` | Nueva **versión** (la anterior se conserva para marcajes históricos) | HR, ADM (reauth) | E | RF-ADM-004 CA2 |
| POST | `/geofences/{geofenceId}/deactivate` | Desactivar | HR, ADM (reauth) | E | — |
| GET | `/geofences/{geofenceId}/versions` | Historial de versiones | HR, ADM, AUD | — | RF-ADM-004 CA2 |
| POST | `/geofences/evaluate` | "Simular marcaje en este punto": `{workSiteId, lat, lon, accuracyM, at?}` → resultado de RN-142 con la versión vigente en `at` | HR, ADM | — | RF-ADM-004, RN-142 |

La evaluación real ocurre en el servidor al recibir el marcaje; la evaluación offline de la app con `/me/punch-context` es solo UX (RF-VER-002 CA3).

### API-PunchReviews — revisión de marcajes en riesgo

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/punch-reviews?status=UnderReview&severity=&signal=&workSiteId=&from=&to=` | Bandeja de revisión ordenada por severidad y antigüedad | MGR, HR, ADM, AUD (R) | — | RF-VER-014, UX-071 |
| POST | `/punches/{punchId}/validate` | `UnderReview → Valid` con comentario (no es corrección; ≠ trabajador) | MGR, HR, ADM | K | RN-170, RN-180 |
| POST | `/punch-reviews/validate-batch` | Validación masiva (permitida, RN-206); resultado por elemento | MGR, HR, ADM | K | RN-206 |
| POST | `/punches/{punchId}/reopen-review` | `Valid → UnderReview` con motivo | HR, ADM | K | RN-180 |
| POST | `/punches/{punchId}/request-invalidation` | Atajo: propone corrección `InvalidatePunch` (sigue `UnderReview` hasta la respuesta) | MGR, HR, ADM | K | RN-170 |

### API-Corrections — correcciones con aceptación del trabajador

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/corrections` | Proponer (jefe/RH → `PendingEmployee`) o solicitar (trabajador → `PendingApproval`); no acepta `objectionCaseId`: las correcciones de un caso de objeción se crean desde el caso (API-Timesheets, ADR-IMP-014); `409 CorrectionAlreadyOpen` si el marcaje tiene una corrección en revisión de RH, que no se retira (`SUPUESTO`, ADR-IMP-014 paso 6.2) | EMP, MGR (si `manager_can_propose`), HR, ADM | K | RF-COR-001..004, RN-160, RN-161 |
| POST | `/corrections/simulate` | Valida la secuencia resultante sin guardar (RN-160) | EMP, MGR, HR, ADM | — | RN-160 |
| GET | `/corrections?employeeId=&status=&from=&to=&origin=` | Lista y disputas (`status=EmployerResolved`) | MGR, HR, ADM, PAY (R), AUD (R) | — | UX-072 |
| GET | `/me/corrections?status=PendingEmployee` | Correcciones por responder | EMP | — | UX-023 |
| GET | `/corrections/{correctionId}` | Detalle: original vs. propuesto, `contentSha256`, línea de tiempo, plazos | Involucrados | — | RF-COR-007 |
| POST | `/corrections/{correctionId}/accept` | Trabajador acepta `{contentSha256}` (reauth si política); si está marcada para la revisión de RH o la marcaría el orden inverso (`PA-028-50`), la respuesta queda registrada pendiente de revisión, sin aplicar, y otra respuesta posterior → `409 RequestAlreadyResolved` (ADR-IMP-014 paso 6.2; `SUPUESTO`); si no está marcada y al aplicar le falla o la marca una comprobación (una `AddPunch` duplicada, también si el único separador es hipotético → `409 CorrectionAlreadyOpen`; un separador que existe pero ya no es firme o el orden inverso → `200` aceptada pendiente de revisión), la aceptación queda registrada pendiente, la corrección se marca para la revisión de RH («revisión al aplicar») con el motivo de la comprobación (`duplicado`, `separador no firme` u `orden inverso`; revisión `5029896440`), el plazo queda suspendido y se avisa a RH sin datos personales (`SUPUESTO`, revisión `5029698953`); si RH ya la había confirmado sin respuesta (punto (5)), no se vuelve a exigir la firmeza, solo que exista un separador, el duplicado y las comprobaciones duras (`SUPUESTO`, revisión `5029740857`) | EMP (propia) | K | RF-COR-003, RN-161 |
| POST | `/corrections/{correctionId}/reject` | Trabajador rechaza con comentario y contrapropuesta opcional; una contrapropuesta a una corrección de un caso hereda ese caso para las comprobaciones de ADR-IMP-014 paso 6.2 al proponer (`409 CorrectionAlreadyOpen` si es una `AddPunch` duplicada, sin registrar el rechazo, porque la operación se revierte entera; marcada para la revisión de RH con un separador no firme o si la corrección madre está marcada) y, después, al aplicarse por la aprobación (`SUPUESTO`) | EMP (propia) | K | RN-187 |
| POST | `/corrections/{correctionId}/withdraw` | Retira el proponente o RH; si está marcada para la revisión de RH, solo RH la retira (ADR-IMP-014 paso 6.2, Revisión de RH, puntos (4) y (7); `SUPUESTO`); RH también retira una solicitud `PendingApproval` marcada (→ `Withdrawn`, sin contrapropuesta, con la decisión registrada del aprobador conservada y, si el paso sigue abierto, `CancelApprovalV1`); una `PendingApproval` no marcada sigue sin retiro → `409 InvalidStateTransition` (`SUPUESTO`, revisión `5030000000`, RN-187) | Proponente, HR | K | RN-187 |
| POST | `/corrections/{correctionId}/resolve` | `EmployerResolved` desde `Rejected`/`NoResponse` con justificación y evidencia (queda **en disputa**); si está marcada para la revisión de RH o la marcaría el orden inverso (`PA-028-50`), sigue `NoResponse`/`Rejected` hasta la confirmación de RH (ADR-IMP-014 paso 6.2, punto (6)) | HR, ADM (reauth; ≠ trabajador) | K | D14, RN-164 |
| POST | `/correction-batches` · GET `/correction-batches/{id}` | Corrección masiva: una individual por trabajador, sin aceptación masiva | HR, ADM | K | RF-COR-006, RN-167 |

La aprobación de una corrección **solicitada por el trabajador** se hace desde la bandeja (`/approvals/{stepId}/approve`, con `changes` = contrapropuesta → nueva `PendingEmployee`, RN-187). La decisión es asíncrona (ADR-020): `DecideApproval` valida con `IApprovalSubjectValidator` sin guardar nada, cierra el paso, responde `200` y publica `ApprovalDecidedV1`, y `TimeTracking` aplica después en `ApprovalDecidedConsumer`. Para una corrección, el validador da la respuesta temprana de mejor esfuerzo (los `409` de esta sección, sin bloqueo) y el consumidor es autoritativo: repite las comprobaciones bajo `PunchLocks.Worker` y, si fallan, nunca descarta la decisión: la registra pendiente de revisión de RH, marca la corrección con motivo auditable y avisa a RH sin datos personales; con `changes`, el retiro y la contrapropuesta se escriben juntos ahí o ninguno (`SUPUESTO`, revisión `5029440453`, ADR-IMP-014 paso 6.2, Aprobación asíncrona). La aprobación sin cambios aplica la corrección (`ApplyCorrectionApproval`, en el consumidor) con las mismas comprobaciones que `/accept`, en la misma operación bajo `PunchLocks.Worker`: si quitaría el único separador firme entre dos `AddPunch` aplicadas de casos distintos con la misma clave (`InvalidatePunch`, `ChangeType`, `ChangeTime` o `ReassignWorkdayDate`), no se aplica y pasa a la revisión explícita de RH; no es un `409`, salvo una `AddPunch` duplicada (`409 CorrectionAlreadyOpen` como respuesta temprana del validador; en el consumidor, la decisión queda registrada y la corrección marcada por la «revisión al aplicar», que cubre también el separador que existe pero ya no es firme y el orden inverso) (ADR-IMP-014 paso 6.2; resolución del dueño de `PA-028-50`). Mientras la corrección está en revisión de RH, la aprobación se registra como evento append-only (aprobada, pendiente de revisión) sin aplicarla; si RH confirma, se aplica como `Accepted` con esa aprobación, tras revalidar según la tabla de la confirmación de RH de ADR-IMP-014 paso 6.2 (existencia de un separador, no su firmeza) (`SUPUESTO`, revisión `5029069505`, también la forma).

`POST /corrections` (propuesta de RH):
```json
{
  "employeeId": "0193c1d0-4e5f-7a6b-8c7d-9e0f1a2b3c4d",
  "workdayDate": "2027-01-14",
  "kind": "AddPunch",
  "targetPunchId": null,
  "proposed": { "punchType": "ClockOut", "occurredAt": "2027-01-15T00:05:00.000Z", "workdayDate": null },
  "reasonCode": "ForgotToPunch",
  "reasonText": "Salida registrada en bitácora de vigilancia a las 18:05."
}
```
`201` → `{"correctionId":"…","status":"PendingEmployee","responseDueAt":"2027-01-21T05:59:59.999Z","contentSha256":"…","proposedLocal":{"referenceTime":"2027-01-14T18:05:00.000-06:00"}}`. Errores: `CorrectionInvalidSequence`, `CorrectionAlreadyOpen`, `CorrectionWindowExpired`, `ConflictOfInterest`. El cuerpo no lleva `objectionCaseId`: si lo trae, con cualquier valor, → `400 ValidationFailed`. Ninguna corrección se liga a un caso de objeción por esta ruta, porque TimeTracking no puede validar el caso (05 §3.4); se crean con `POST /timesheet-objection-cases/{caseId}/corrections` (ADR-IMP-014).

`POST /corrections/{id}/accept` → `{"contentSha256":"…"}`; si cambió la versión → `409 CorrectionContentMismatch`. `200` → corrección `Accepted` con `appliedAt` y, para `AddPunch`, `createdPunchId` (canal `Correction`). En una `AddPunch` con origen en un caso de objeción, si otra `AddPunch` de otro caso con la misma clave ya quedó aplicada y sigue vigente (el marcaje que creó, con su valor vigente, no está invalidado y conserva ese tipo y esa jornada efectiva) y ningún marcaje vigente del tipo de límite opuesto la separa de la hora propuesta (duplicado) → `409 CorrectionAlreadyOpen` sin aplicar (ADR-IMP-014 paso 6.2; resolución del dueño de `PA-028-49`); si la corrección no estaba marcada, sigue la «revisión al aplicar» (también con un separador que existe pero ya no es firme o con el orden inverso, que responden aceptada pendiente de revisión, no `409`; revisión `5029837812`): la aceptación queda registrada pendiente, la corrección se marca para la revisión de RH, el plazo queda suspendido y se avisa a RH sin datos personales (`SUPUESTO`, revisión `5029698953`). Con un separador firme, aplica; con uno no firme, o si la propuesta sigue marcada para la revisión de RH, no aplica y queda en esa revisión hasta que RH la confirme (`SUPUESTO` de forma), salvo que la corrección ya lleve una confirmación de RH del punto (5) de la Revisión de RH: entonces no se vuelve a exigir la firmeza, solo que exista un separador (un marcaje existente, no uno hipotético), el duplicado y las comprobaciones duras (`SUPUESTO`, revisión `5029740857`). Si la corrección que se acepta, de cualquier tipo y origen, quitaría el único separador firme entre dos `AddPunch` aplicadas de casos distintos con la misma clave (`InvalidatePunch`, `ChangeType`, `ChangeTime` o `ReassignWorkdayDate`), no se aplica, se conservan los efectos actuales y pasa a la revisión explícita de RH (resolución del dueño de `PA-028-50`: se revalida la secuencia resultante en la misma operación). Mientras la corrección está en revisión de RH, la aceptación se registra como evento append-only (aceptada, pendiente de revisión) y no se aplica, con un resultado de aceptada pendiente que no es `409` (`SUPUESTO`, revisión `5029069505`, también la forma); el plazo queda suspendido; si RH confirma, se aplica como `Accepted` con ese consentimiento, tras revalidar la existencia de un separador (no su firmeza), el duplicado y las comprobaciones duras, según la tabla de la confirmación de RH de ADR-IMP-014 paso 6.2.

`POST /corrections/{id}/resolve` → `{"justification":"…","evidenceAttachmentId":"…"}`; `200` → `EmployerResolved`, jornada con bandera `Disputed` y notificación al trabajador con la justificación. En una `AddPunch` con origen en un caso de objeción, si otra `AddPunch` de otro caso con la misma clave ya quedó aplicada y sigue vigente (el marcaje que creó, con su valor vigente, no está invalidado y conserva ese tipo y esa jornada efectiva) y ningún marcaje vigente del tipo de límite opuesto la separa de la hora propuesta (duplicado) → `409 CorrectionAlreadyOpen` sin aplicar y el estado sigue igual (`Rejected` o `NoResponse`), sin plazo de por medio; RH puede retirarla; con un separador que existe pero ya no es firme o con el orden inverso, no se aplica y queda marcada para la revisión de RH, sin registrar aceptación (`SUPUESTO`, revisión `5029837812`) (ADR-IMP-014 paso 6.2; resolución del dueño de `PA-028-49`; `SUPUESTO`, revisión `5029698953`). Con un separador firme, aplica. La resolución es la acción del empleador sin consentimiento (RN-164): nunca registra una aceptación del trabajador. Si la corrección está marcada para la revisión de RH (falta de evidencia, o porque quitaría el único separador firme entre dos `AddPunch` aplicadas de casos distintos con la misma clave: `InvalidatePunch`, `ChangeType`, `ChangeTime` o `ReassignWorkdayDate`, resolución del dueño de `PA-028-50`), no se aplica: sigue `NoResponse` o `Rejected`, marcada para esa revisión, con una respuesta cuya forma es `SUPUESTO`; cuando RH confirma con motivo auditado, la resolución sigue como `EmployerResolved`, tras revalidar la existencia de un separador (no su firmeza), el duplicado y las comprobaciones duras (`SUPUESTO`, revisión `5029069505`; ADR-IMP-014 paso 6.2, Revisión de RH, punto (6)).

### API-Timesheets — resumen semanal y conformidad

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/me/timesheets?status=&from=` | Resúmenes semanales propios | EMP | — | RF-COR-009, UX-024 |
| GET | `/me/timesheets/{timesheetId}` | Contenido por día, `contentSha256`, versión y plazo (`responseDueAt` = entrega + 5 días naturales, D37) | EMP | — | RN-169 |
| POST | `/me/timesheets/{timesheetId}/acknowledge` | "Estoy de acuerdo" `{contentSha256}` | EMP | K | RN-188, D21 |
| POST | `/me/timesheets/{timesheetId}/object` | Objeción por días → **un solo caso** para RH con los días objetados (no crea correcciones; RH las propone después) | EMP | K | D29, D37, RN-169 |
| GET | `/timesheets?weekStart=&status=&workSiteId=` | Avance de conformidad (dueño: BLK-F1-028, D54 DD-4); alimenta el porcentaje de resúmenes confirmados, objetados y sin respuesta del reporte de calidad del registro | MGR (R), HR, ADM, PAY (R), AUD (R) | — | RF-COR-009, RF-REP-010, NRM-016 |
| GET | `/timesheet-objection-cases?status=` · GET `/{caseId}` | Casos de objeción (D29) | HR, ADM | — | D29 |
| POST | `/timesheet-objection-cases/{caseId}/assign` · `/resolve` | Asignar y cerrar el caso; se resuelve con correcciones creadas desde el caso (fila siguiente; el trabajador las acepta o rechaza, D14) o con `resolutionCode = NoChangeNeeded` y explicación obligatoria, solo si la investigación acredita que no procede ningún cambio, nunca por una limitación de los tipos de corrección (la transición en `att.AttendanceEvent` y el texto en `att.AttendanceNote`, RN-169). `/resolve` no cierra mientras el caso tenga un alta de corrección `Pending` o `Uncertain` sin reconciliar ni, en el caso de una versión nueva, antes de que termine su recorrido de referencias ni mientras un caso de una versión anterior del mismo trabajador y la misma semana tenga un alta `Pending`, `Uncertain` o confirmada sin propagar (`409 InvalidStateTransition`; ADR-IMP-014 punto 7.7, tercera resolución del dueño del 22-dic-2026, `PA-028-41`). En un caso con una revisión `ReferenceReview`, todo cierre lleva su explicación (03 RN-188, ADR-IMP-014 punto 7.7, cuarta resolución del dueño del 23-dic-2026, `PA-028-46`) | HR, ADM | K | D29 |
| POST | `/timesheet-objection-cases/{caseId}/corrections` | Proponer una corrección que resuelve el caso (`PendingEmployee`, ligada con `ObjectionCaseId`). Attendance valida el tenant, el trabajador, la autorización de RH, que el caso esté `InProgress`, que la jornada sea uno de los días objetados (`422 ObjectionDateMismatch`) y la concurrencia, y la crea con un puerto de `TimeTracking.Contracts` que conserva las reglas y la idempotencia de `POST /corrections` (ADR-IMP-014) | HR, ADM | K | D29, RN-169, RN-161 |

`POST /me/timesheets/{id}/object`:
```json
{ "contentSha256": "9c1f…", "days": [
  { "date": "2027-01-12", "reasonCode": "MissingOvertime", "comment": "Salí a las 20:10, no a las 18:00.", "punchId": "0193f1…" },
  { "date": "2027-01-14", "reasonCode": "Other", "comment": "No tomé comida.", "punchId": null } ] }
```
`200` → `{"timesheetId":"…","status":"Objected","objectionCaseId":"…","objectedDays":2}`. `409 TimesheetContentMismatch` si la versión ya fue reemplazada. Fuera del plazo de 5 días naturales → `422 InvalidStateTransition` (el resumen ya está en `NoResponse`). El resumen lo genera `IssueTimesheetsJob` `summary_delay_hours` después del cierre de la semana (6 h por defecto), dentro de las 24 h de D37 (RN-169, 05 §9.2).

`POST /timesheet-objection-cases/{caseId}/corrections` (ADR-IMP-014): el cuerpo es el de `POST /corrections` sin `employeeId` ni `objectionCaseId`, porque el trabajador y el caso salen de la ruta. `201` como en `POST /corrections`, con la corrección `PendingEmployee` ligada al caso. Antes de llamar al puerto, Attendance comprueba, en este orden:
- que el caso exista en el tenant y en el alcance de RH de quien llama (si no, `404`, como hasta ahora: nunca se revela un caso de otro tenant o fuera del alcance) y que quien llama no sea el trabajador (`403 ConflictOfInterest`);
- que el caso esté `InProgress` (si no, `409 InvalidStateTransition`, también cuando el caso se cerró mientras tanto);
- las fechas (resolución del dueño del 22-dic-2026): el servidor resuelve la jornada que se corrige según RN-005, incluidos los cruces de medianoche (un marcaje de la madrugada puede pertenecer a la jornada del día anterior), sin tomar su fecha del cuerpo, y exige que su `WorkdayDate` efectiva pertenezca a `ObjectedDatesJson` del caso. En una `ReassignWorkdayDate`, la jornada de origen debe pertenecer al caso y quien llama debe tener alcance sobre la jornada de destino; el servidor recalcula las dos fechas. Que la jornada caiga en la semana del caso **no** basta. Con un caso accesible y una jornada ajena a sus días objetados → `422 ObjectionDateMismatch`.
- que no haya otra corrección sobre el mismo marcaje desde otro caso de la semana, buscado por tenant, trabajador y semana (los casos de una versión anterior y, en el mismo sentido, los posteriores abiertos), no por los vínculos del caso, que pueden faltar mientras el recorrido no termina: con una corrección abierta según RN-160 cuyo `ObjectionCaseId` es otro de esos casos, o con una operación de otro de esos casos sobre el marcaje `Pending`, `Uncertain` o `Confirmed` sin propagar (en una `AddPunch`, sin marcaje objetivo: la misma jornada efectiva y el mismo tipo de marcaje propuesto, abierta o aplicada y vigente por el valor vigente del marcaje creado, quinta resolución del dueño del 23-dic-2026, `PA-028-48`; resolución del dueño de `PA-028-49`: frente a una aplicada solo choca el duplicado, sin separador del tipo de límite opuesto, antes de la simulación de secuencia; con un separador firme no choca y con uno no firme se llama al puerto y la propuesta se admite en revisión explícita de RH, ADR-IMP-014 paso 6.2) → `409 CorrectionAlreadyOpen`, sin llamar al puerto, para no ofrecer una segunda corrección que retire la anterior (también si el marcaje tiene una corrección en revisión de RH, de cualquier caso o sin caso, `SUPUESTO`, ADR-IMP-014 paso 6.2; RN-160; cuarta resolución del dueño del 23-dic-2026, `PA-028-46`; tercera, `PA-028-41`, por el criterio de pertenencia; `SUPUESTO` de la forma: se comprueba bajo el bloqueo de la semana del trabajador y el del caso, como respuesta temprana; la garantía es el puerto de TimeTracking, que en su propia transacción rechaza con `409 CorrectionAlreadyOpen`, en vez de retirarla, una corrección del marcaje de otro caso de objeción, aunque se haya creado después de estas comprobaciones; ADR-IMP-014 pasos 6.2 y 7.7 (c)).

**Concurrencia y recuperación** (ADR-IMP-014; 06 ENT-TimesheetObjectionCaseOperation): la admisión y el cierre del caso se serializan por tenant y caso y, antes, por la semana del trabajador, siempre con el bloqueo de semana primero, como `/assign` y `/resolve` ya hacen en `main` (`SUPUESTO`, ADR-IMP-014 pasos 6.1 y 6.5 y punto 7.7 (c)). Bajo esa exclusión, la admisión valida lo anterior y persiste una operación `Pending` con un id idempotente; la llamada al puerto ocurre fuera de toda transacción, y TimeTracking deduplica por ese id. Al confirmar, Attendance registra el vínculo y finaliza la operación (`Confirmed`, o `Rejected` con el error de la corrección, que es lo que responde). Si la respuesta se pierde, la operación queda `Pending` o `Uncertain` y se reconcilia por su id: reenviar la misma `Idempotency-Key` devuelve la misma corrección, nunca una segunda, y `/resolve` reconcilia primero y, bajo la misma exclusión, no cierra mientras quede alguna (`409 InvalidStateTransition`). `SUPUESTO` (revisión del PR #496): el resultado de cada id, también un rechazo, queda guardado en TimeTracking, así que reenviar la misma clave después de un rechazo devuelve el mismo error aunque su causa haya desaparecido (para volver a intentar, otra `Idempotency-Key`); y `/resolve` no reconcilia un alta `Pending` reciente, cuyo pedido puede seguir en curso: responde `409 InvalidStateTransition` y RH reintenta (ADR-IMP-014 pasos 6.2 a 6.5). Así, una corrección nunca queda ligada a un caso ya `Resolved`. Los errores de la corrección son los de `POST /corrections`; la misma `Idempotency-Key` con otro cuerpo → `422 IdempotencyKeyReused`.

**Referencias automáticas** (segunda resolución del dueño del 22-dic-2026; ADR-IMP-014 punto 7; 06 ENT-TimesheetObjectionCaseLink): ninguna ruta crea un vínculo `Reference`. Al abrirse el caso de una versión nueva (`POST /me/timesheets/{id}/object`), Attendance recorre fuera de esa petición los casos previos del mismo resumen (los de una versión anterior del mismo trabajador y la misma semana, cuyos vínculos `PriorCase` escribe ese recorrido) y referencia una corrección común solo si comprueba la relación entre versiones, el tenant, el trabajador, la corrección de origen y que su jornada efectiva (RN-005) pertenece a los días objetados del caso nuevo; la coincidencia de fecha sola no basta. La respuesta de la objeción no cambia y no espera al recorrido; un reintento de la objeción con la misma `Idempotency-Key` no repite nada. Por la tercera resolución del dueño del 22-dic-2026, `PA-028-41`: cuando una corrección de un caso anterior se confirma después (un alta que estaba `Pending` o `Uncertain`, o una que RH agrega al caso de la versión reemplazada que sigue abierto), Attendance la propaga con las mismas reglas a los casos posteriores abiertos de la semana, y `/resolve` de esos casos responde `409 InvalidStateTransition` hasta que termine (ADR-IMP-014 punto 7.8); los casos abiertos antes de desplegar la parte 28f-2 los recorre una vez un job de recuperación (05 §9.2). `SUPUESTO:` el detalle del caso (`GET /timesheet-objection-cases/{caseId}`) muestra sus correcciones con su papel (`origin` o `reference`), el caso previo y la procedencia de cada referencia, y las revisiones pendientes para RH (`referenceReviews`: la corrección, el caso previo y el motivo de catálogo), sin datos de otro trabajador; una revisión no es una referencia. Por la cuarta resolución del dueño del 23-dic-2026 (`PA-028-46`): una revisión por sí sola no autoriza reemplazar una corrección ni implica que el asunto esté resuelto; RH comprueba el resultado y cierra según RN-188 documentando por qué procede el código de cierre (`NoChangeNeeded` solo si verifica que no hace falta cambiar nada), o, si persiste una discrepancia sin vía válida de resolución, deja el caso `InProgress` y lo escala a revisión de RH (`SUPUESTO`: reasignándolo con `/assign`), sin una segunda corrección sobre el mismo marcaje que retire la anterior; se conservan el origen, el motivo y la trazabilidad (ADR-IMP-014 punto 7.7). Un caso con un recálculo pendiente en una de sus jornadas muestra el recorrido como pendiente y `/resolve` responde `409` hasta que el reintento propio o la conciliación periódica lo terminan, sin depender solo de `WorkdayRecalculatedV1` (misma resolución; ADR-IMP-014 punto 7.5). Sin códigos de error nuevos.

### API-Notices — avisos de retardo, salida anticipada e inasistencia

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/late-arrival-notices` | Aviso con hora estimada y motivo (también vía `/sync/notices`) | EMP | N | RF-INC-003, RN-065, RN-181 |
| POST | `/late-arrival-notices/{id}/eta` | Actualiza hora estimada (versión +1) | EMP | K | RN-181 |
| POST | `/late-arrival-notices/{id}/cancel` | Cancela antes del primer `ClockIn` | EMP | K | RN-181 |
| POST | `/late-arrival-notices/{id}/acknowledge` | "Enterado" con comentario opcional | MGR, HR | K | RF-INC-003 CA2 |
| GET | `/late-arrival-notices?date=&status=` · GET `/me/late-arrival-notices` | Avisos del equipo / propios | MGR, HR, ADM / EMP | — | UX-052 |
| POST | `/early-departure-notices` · `/{id}/cancel` | Aviso de salida (política de aviso) | EMP | N | RN-067, RN-183 |
| POST | `/absence-notices` | Aviso de inasistencia | EMP | N | RF-INC-011, RN-125 |
| POST | `/absence-notices/{id}/classify` | Clasifica en incapacidad, permiso, vacaciones (con aceptación) o falta | MGR, HR | K | RN-125, UX-073 |
| GET | `/absence-notices?status=PendingClassification` | Pendientes de clasificar | MGR, HR, ADM | — | RN-225 |

`POST /late-arrival-notices`:
```json
{ "clientNoticeId": "0193f2c0-…", "workdayDate": "2027-01-15", "estimatedArrival": "09:30",
  "reasonCode": "Transport", "reasonText": null,
  "time": { "deviceWallClock": "2027-01-15T08:40:12.000-06:00", "monotonicNs": "…", "bootId": "57", "lastSync": { "serverInstant": "…", "monotonicNs": "…", "bootId": "57" } },
  "deviceId": "0193c1e2-…", "signature": "MEUCIF…" }
```
`201` → `{"noticeId":"…","status":"Sent","createdAt":"2027-01-15T14:40:12.000Z","tag":"WillBeNotifiedInAdvance"}`. La hora confiable de creación sigue RN-007 (la firma es opcional en web).

### API-Requests — permisos, ausencias, incapacidades y horas extra (solicitudes)

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/late-arrival-permissions` | Permiso para llegar tarde (fecha, hora solicitada, motivo; serie opcional) | EMP (o RH en su nombre) | K | RF-INC-005, RN-066, RN-182 |
| POST | `/early-departure-requests` | Permiso de salida anticipada | EMP | K | RF-INC-008, RN-067, RN-183 |
| POST | `/hourly-leave-requests` | Permiso por horas | EMP | K | RF-INC-009, RN-064 |
| POST | `/leave-requests` | Permiso con o sin goce, licencias legales, suspensión disciplinaria (solo RH, con evidencia RN-127) | EMP, HR | K | RF-AUS-003..005, RN-120..127 |
| POST | `/medical-leaves` | Incapacidad: RH (`Validated`) o trabajador con foto del certificado (`PendingValidation`) | EMP, HR | K | RF-AUS-002, RN-122 |
| POST | `/medical-leaves/{id}/validate` · `/reject` · `/supersede` | Validación documental (folio único) | HR | K | RN-185 |
| POST | `/overtime-requests` | Solicitud o asignación previa de extra por día | EMP, MGR | K | RF-HEX-001, RN-086 |
| POST | `/overtime-requests/{id}/accept` | Aceptación del trabajador si la política la exige | EMP | K | RN-186 |
| POST | `/justifications` | Justificación de retardo, salida, pausa excedida o falta (con adjuntos) | EMP, HR | K | RF-INC-010, RF-AUS-007, RN-068 |
| GET | `/me/requests?type=&status=` · GET `/requests?employeeId=&type=&status=&from=&to=` | Solicitudes propias / del alcance | EMP / MGR, HR, ADM, PAY, AUD | — | RF-INC-012 |
| GET | `/requests/{requestId}` | Detalle con ruta congelada, pasos, contexto y línea de tiempo | Involucrados | — | UX-038 |
| POST | `/requests/{requestId}/cancel` | Cancelación (o `CancellationRequested` en vacaciones aprobadas, RN-108) | EMP, HR | K | RN-182..186 |
| POST | `/requests/{requestId}/revoke` | Revocación de un permiso aprobado por RH con motivo | HR | K | RN-182 |
| POST | `/attachments` · POST `/attachments/{id}/complete` · GET `/attachments/{id}/content` | Adjuntos por SAS (§1.11); los de salud solo RH con grant | EMP, HR | K | RF-AUS-008, PRV-028 |

`POST /late-arrival-permissions`:
```json
{ "workdayDate": "2027-11-14", "requestedArrival": "11:00", "isPaid": false, "reasonCode": "MedicalAppointment",
  "reasonText": "Cita en el IMSS.", "seriesDates": null }
```
`201` → `{"requestId":"…","status":"Pending","approver":{"kind":"DirectManager","displayName":"Mariana R."},"expiresAt":"2027-11-14T17:00:00.000Z","escalatesAt":"2027-11-14T15:00:00.000Z"}`.

### API-Vacations — saldos, calendario y constancias

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/me/vacation-balance` | Saldo por periodo, fechas límite y prescripción, proyección | EMP | — | RF-VAC-003, RN-102..105 |
| POST | `/vacation-requests/preview` | Días que descuenta, saldo antes/después, bloque continuo, traslapes del equipo | EMP | — | RN-104..107 |
| POST | `/vacation-requests` | Solicitud (reserva saldo) | EMP | K | RF-VAC-005, RN-184 |
| POST | `/vacation-requests/{id}/counter-proposal/accept` · `/reject` | Respuesta a fechas contrapropuestas | EMP | K | RN-184 |
| POST | `/vacation-requests/{id}/early-return` | Regreso anticipado (reintegro) | EMP, HR | K | RN-108 |
| GET | `/team/vacation-calendar?from=&to=&scope=` | Calendario de equipo con límites de ausencias simultáneas | MGR, HR | — | RF-VAC-007 |
| GET | `/employees/{employeeId}/vacation-periods` · `/vacation-ledger` | Periodos y movimientos | HR, ADM, AUD | — | RF-VAC-003 |
| POST | `/employees/{employeeId}/vacation-adjustments` | Ajuste compensatorio con motivo (saldos iniciales, correcciones) | HR | K | RF-VAC-004, RN-105 |
| POST | `/vacation-periods/{periodId}/mark-expired` · `/revert-expiry` | Marcar vencido con advertencia (si la política lo permite) | HR | K | RN-103 |
| GET | `/me/vacation-statements` · POST `/me/vacation-statements/{id}/acknowledge` | Constancia anual art. 81 y acuse | EMP | K | RF-VAC-010, RN-110 |
| POST | `/collective-vacations` · GET `/collective-vacations/{id}` | Vacaciones colectivas con lista de excepciones | HR, ADM | K | RF-VAC-012, RN-111 |
| GET | `/employees/{employeeId}/proportional-vacation?terminationDate=` | Cálculo de proporcionales al término | HR, PAY | — | RF-VAC-009, RN-109 |

### API-Overtime — extra detectada y ratificación

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/me/overtime?weekStart=` | Extra propia por semana y banda (provisional hasta cerrar la semana) | EMP | — | UX-036 |
| GET | `/overtime-records?status=Unauthorized&weekStart=&scope=` | Extra del equipo por ratificar y acumulados vs. límites | MGR, HR, PAY (R) | — | RF-HEX-002/005, UX-054 |
| GET | `/employees/{employeeId}/workweeks/{weekStart}` | Resultado semanal: dobles, triples, exceso, regla de semana cruzada | MGR, HR, PAY, AUD | — | RN-081..085 |
| POST | `/emergency-extensions` | Declara ventana de siniestro (art. 65) con motivo | MGR, HR | K | RN-089 |

La ratificación se resuelve en la bandeja (`subjectType = OvertimeRecord`; `changes.ratifiedMinutes` para parcial, RN-186).

### API-Approvals — bandeja unificada y delegación

`req.ApprovalStep` es la fuente única (06 §3.8): cubre solicitudes, correcciones pedidas por el trabajador, ratificación de extra, justificaciones, excepciones de modalidad y viajes.

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/approvals/inbox?subjectType=&dueToday=&escalated=` | Pendientes del usuario (propios y por delegación), con contexto para decidir en ≤ 2 toques; soporta `If-None-Match` | MGR, HR, ADM | — | RF-INC-012, UX-051 |
| GET | `/approvals/{stepId}` | Detalle y contexto por tipo (saldo, calendario, incidencias en 90 días, acumulado de extra) | Asignado, HR | — | UX-052 |
| POST | `/approvals/{stepId}/approve` | Aprobar; `changes` opcional según tipo; en una corrección aprobada sin cambios, las comprobaciones al aplicar de ADR-IMP-014 paso 6.2 (orden inverso: no se aplica, conserva los efectos actuales y pasa a revisión de RH; resolución del dueño de `PA-028-50`); la decisión se aplica después, en `ApprovalDecidedConsumer`: los `409` de esta fila son la respuesta temprana del validador, y si las comprobaciones fallan en el consumidor la decisión queda registrada pendiente de revisión de RH, con la corrección marcada y RH avisado, nunca descartada (`SUPUESTO`, ADR-IMP-014 paso 6.2, Aprobación asíncrona); en una solicitud marcada, la primera decisión registrada cierra el paso en `Requests` y otra posterior responde `409 RequestAlreadyResolved` sin evento (`SUPUESTO`); si la solicitud está marcada para la revisión de RH, la aprobación con `changes` responde `409 CorrectionAlreadyOpen` y la solicitud queda igual, sin retiro ni contrapropuesta, hasta que RH levante la marca (`SUPUESTO`, ADR-IMP-014 paso 6.2, punto (7)); con `changes` en una corrección que hereda un caso, la contrapropuesta `PendingEmployee` que crea hereda el caso y pasa las comprobaciones al proponer (`SUPUESTO`, ADR-IMP-014 paso 6.2): una `AddPunch` duplicada → `409 CorrectionAlreadyOpen` del validador y la solicitud **no** se retira; si el duplicado aparece en el consumidor, no escribe el retiro ni la contrapropuesta, que van juntos en su transacción, y la solicitud queda marcada con la decisión registrada; si RH confirma esa decisión, repite las comprobaciones al proponer y escribe juntos el retiro y la contrapropuesta con los `changes` registrados (duplicado → `409 CorrectionAlreadyOpen`, sigue marcada), nunca aplica la solicitud original, y si RH retira no hay contrapropuesta (`SUPUESTO`, revisión `5029499996`, ADR-IMP-014 paso 6.2, tabla de la confirmación de RH); con un separador no firme, la contrapropuesta se admite marcada para la revisión de RH; y después se aplica por `/accept` con las comprobaciones al aplicar | Asignado, delegado, HR (A-4) | K | RN-200..204 |
| POST | `/approvals/{stepId}/reject` | Rechazar con comentario obligatorio; en una corrección marcada para la revisión de RH, el rechazo queda registrado pendiente de revisión y la solicitud sigue `PendingApproval` hasta que RH confirme o la retire; la primera decisión registrada cierra el paso en `Requests` (`Rejected`), sin escalamiento posterior, y otra posterior → `409 RequestAlreadyResolved`, sin evento (`SUPUESTO`, ADR-IMP-014 paso 6.2, punto (7)) | Asignado, delegado, HR | K | RN-182, RN-184 |
| POST | `/approvals/batch-approve` | Aprobación masiva (solo permisos, vacaciones sin conflicto y extra; **nunca** correcciones ni justificaciones médicas); resultado por elemento | MGR, HR | K | RN-206 |
| POST | `/approvals/{stepId}/reassign` | Reasignar a otro aprobador con motivo | HR, ADM | K | A-4, RN-205 |
| GET | `/approval-delegations` · POST · POST `/{id}/end` | Delegaciones propias (o de un jefe, por RH) | MGR, HR | K | RF-ADM-010, RN-202 |
| GET | `/employees/{employeeId}/approval-preview?subjectKind=` | "¿A quién llegaría?" | HR, ADM | — | RF-ADM-009 |

`GET /approvals/inbox` (elemento). `dueAt` es nulo **solo** en un paso de una ruta con aviso sin escalamiento (`NoticeOnly`, `MedicalLeave`, 06 ENT-ApprovalStep), que no vence: `dueToday=true` lo excluye, y la bandeja ordena por `dueAt` con los nulos al final, después de todos los pasos con fecha, y entre ellos por `createdAt` (`SUPUESTO`, revisión del PR #497, comentario 5025860833). `openapi/v1.json` vive en la raíz del repositorio (código, fuera de este paquete) y hoy declara `dueAt` como cadena obligatoria: el PR de código de 4h lo hace anulable allí y regenera los clientes:
```json
{ "stepId": "…", "subjectType": "LateArrivalPermission", "subjectId": "…", "level": 1,
  "employee": { "id": "…", "displayName": "Lupita García", "initials": "LG" },
  "summary": { "workdayDate": "2027-11-14", "requestedArrival": "11:00", "scheduledStart": "09:00", "isPaid": false },
  "context": [ { "code": "LateArrivals90Days", "value": 3 } ],
  "dueAt": "2027-11-14T15:00:00.000Z", "escalated": false, "delegatedFrom": null,
  "allowedActions": ["Approve", "ApproveWithChanges", "Reject"], "batchApprovable": true, "etag": "\"AAAAAAAAB9E\"" }
```
Un paso `NoticeOnly` (validación documental de una incapacidad por RH del alcance), con `dueAt` nulo:
```json
{ "stepId": "…", "subjectType": "MedicalLeave", "subjectId": "…", "level": 1,
  "employee": { "id": "…", "displayName": "Lupita García", "initials": "LG" },
  "summary": { "startDate": "2027-11-14", "endDate": "2027-11-20" },
  "context": [], "dueAt": null, "escalated": false, "delegatedFrom": null,
  "allowedActions": ["Approve", "Reject"], "batchApprovable": false, "etag": "\"AAAAAAAAB9F\"" }
```
`POST /approvals/{stepId}/approve` → `{"comment": null, "changes": {"authorizedArrival": "10:30"}}`; otras formas de `changes`: `{"counterProposal":{"startDate":"…","endDate":"…"}}` (vacaciones), `{"ratifiedMinutes":60,"reason":"…"}` (extra), `{"proposed":{…}}` (corrección pedida por el trabajador → contrapropuesta `PendingEmployee`). Respuesta: paso actualizado + estado del sujeto; aviso de entrega diferida si el trabajador está en desconexión (`"deliveryDeferredUntil"`, RN-150). Errores: `RequestAlreadyResolved`, `ConflictOfInterest`, `OvertimeLimitExceeded`, `PeriodClosed`.

`GET /approvals/{stepId}`, paso cancelado (resolución del dueño del 19-dic-2026, PA-F2-004-42, opción (a)): `resolution` da la fecha y hora de la cancelación y **no atribuye** la cancelación a nadie mientras no acredite al actor: un paso se cancela porque el trabajador retiró o reemplazó su solicitud, o porque la cerró otra persona o el sistema (`CancelApprovalV1`, D14), y el paso no guarda cuál. Ni la API ni la interfaz deducen "por el trabajador". Atribuirla en el futuro exige antes una causa **explícita y autorizada** definida en este documento: el campo y su catálogo, quién la registra y quién puede verla (RN-200, SEC-028), con el cambio del contrato y de UX-052.

Al decidir (`approve`, `reject`, `reassign`, `batch-approve`), el servidor revalida siempre la autorización efectiva de quien decide (permiso, alcance, delegación vigente y conflicto de interés, RN-201, A-4); la ruta congelada (`Request.RouteSnapshotJson` o `ApprovalRouteSnapshot`, 06) es evidencia de con qué ruta se abrió el flujo, no una autorización (resolución del dueño del 19-dic-2026, PA-F2-004-2). En un sujeto del puerto, revalida además que el paso pertenece a la revisión vigente de su instancia (su `FlowInstanceId` y `RouteRevision`, 06 ENT-ApprovalStep, frente a la mayor confirmada de `ApprovalRouteSnapshot`; un paso de una revisión anterior ya quedó `Superseded` y responde `409`): un paso de una revisión anterior ya no espera una decisión y una pantalla anterior no autoriza al jefe anterior (resolución del dueño del 22-dic-2026, PA-F2-004-46; RN-200, RN-205). Un paso del puerto sin `FlowInstanceId` (creado por una instancia de 19h durante las versiones mezcladas de 4i, al abrir el flujo o al reasignar, 06 ENT-ApprovalStep) decide con esa revalidación de RN-200 y RN-201 y `Pending`, sin la comparación de revisión: una reasignación de 19h que lo haya dejado obsoleto ya lo pasó a `Superseded`, el `ManagerChangedV1` del consumidor de 4i espera (reintento o cola de mensajes fallidos, que se reprocesa tras la última corrida) y la siguiente corrida del relleno le da su instancia, con la revisión 0 `Backfilled` o la siguiente `BackfilledReassignment`, que copia la ruta congelada de la revisión anterior (niveles futuros, escalamiento, referencia de `PunchCorrection`) y solo cambia el aprobador reasignado; decidido antes de esa corrida, la cadena sigue con la ruta de la revisión mayor de la instancia del sujeto, si la tiene (`SUPUESTO:`, revisión del PR #497, comentarios 5025673440, 5025708361 y 5025751783). Como una instancia de 19h siempre decide con `Final: true`, antes de la marca del corte ningún flujo tiene más de un nivel, y después la reversión va a una versión compatible de respaldo, nunca al binario 19h original (06 ENT-ApprovalRoute, «Corte de 19h a 4i»; `SUPUESTO`, revisión del PR #497, comentario 5025781703; resolución del dueño del 23-dic-2026, comentario 7973669882).

Reasignación y filtro de RH en la web (resoluciones técnicas recomendadas de PA-F2-004-60 y PA-F2-004-61, opción (a), del asistente autorizado por Eduardo, comentario 8091189455 del PR #543; sin `D##` nueva ni API nueva en este corte):

- **Destino de `POST /approvals/{stepId}/reassign` (PA-F2-004-60):** la API conserva sus dos destinos, RH del alcance (`HrOfScope`) y un usuario nombrado (`SpecificUser`), pero la web solo ofrece `HrOfScope` (`userId` nulo) en este corte. Ni `GET /users` (`Role.Manage`, de ADM) ni los expedientes de `GET /employees` son una lista de aprobadores elegibles. Si después hace falta elegir a una persona, la opción preferida es (b): una lectura estrecha ligada al `stepId`, con `Approval.Reassign`, que comprueba que el paso sigue pendiente y que el trabajador es visible, y devuelve solo el id y el nombre mínimo de los candidatos con `Approval.Decide` efectivo y vigente en su alcance, sin quien reasigna, sin conflictos de RN-201 y nunca de otro tenant; el `POST` revalida, porque la elegibilidad puede cambiar. No se adopta ahora: exige su propio cambio de este documento, sin ensanchar la matriz de §2.3. Se mantienen el motivo del catálogo, `If-Match` y la misma `Idempotency-Key` ante una respuesta incierta (§1.4); reasignar no decide ni reinicia plazos por sí solo, y desde una tarjeta lleva al detalle (UX-051, UX-052), sin una acción silenciosa.
- **Filtro por centro (PA-F2-004-61):** `GET /approvals/inbox` no acepta un filtro por centro ni trae el centro del trabajador. El filtro «Centro actual del trabajador» de UX-051 es una presentación del MVP en el cliente; la API sigue aplicando el alcance a cada lectura y a cada acción (SEC-028), y el filtro nunca muestra un paso que la bandeja no dio. Si el costo o la escala de leer todas las personas del centro lo piden, la opción (b) es un filtro por centro en servidor o una proyección mínima del centro, con índice, paginación y la misma autoridad de `Approval.Inbox`, sin truncar en silencio ni ampliar los datos de trabajadores para filtrar; no se adopta en este corte.

### API-Team — "mi equipo hoy"

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/team/today?scope=direct\|chain&shift=&date=&limit=&cursor=` | Contadores y lista ordenada por urgencia, paginada por cursor opaco como en §1.5, salvo que la página va en `people` (no en `items`), `nextCursor` siempre está presente (`null` en la última página) y `limit` va de 1 a 200 (200 si se omite); `date` es hoy o ayer, y en un día pasado la lista es la intersección del alcance actual y el de esa fecha (D54 DD-1, reglas en D63); `If-None-Match` (sondeo de 30 s) (dueño: BLK-F1-032) | MGR, HR, ADM | — | RF-REP-001, RF-REP-011, UX-050, D31 |
| GET | `/team/today/export?scope=direct\|chain&shift=&date=&separator=comma\|semicolon\|tab` | CSV síncrono de la lista de `GET /team/today` (REP-003, UX-050 "Exportar lista"): todas las personas en el orden de la pantalla y con el mismo alcance; en un día pasado (`date` = ayer), la lista y el CSV muestran la intersección del alcance actual y el de esa fecha (D54 DD-1, reglas en D63). UTF-8 con BOM, `no-store`, entrada `ReportExported` en la bitácora sin nombres; más de 10,000 personas → `422 ReportTooLarge` (dueño: BLK-F1-032) | MGR, HR, ADM — reauth | — | RF-REP-001, RF-REP-011, RF-REP-012, UX-050 |
| GET | `/employees/{employeeId}/workdays?from=&to=` · `/{workdayDate}` | Jornada de un trabajador (vista jefe/RH) | MGR, HR, ADM, PAY, AUD | — | UX-055 |

`GET /team/today` → `{"asOf":"…","date":"2027-01-15","counters":{"scheduled":24,"present":18,"working":16,"onBreak":2,"late":3,"lateNotified":2,"notRegistered":2,"absentJustified":1,"traveling":1,"remote":3,"underReview":1,"alerts":1},"people":[{"employeeId":"…","displayName":"Diego Ruiz","initials":"DR","state":"NotRegistered","firstClockIn":null,"workMode":"OnSite","notice":{"type":"LateArrival","estimatedArrival":"09:30","reasonCode":"Transport"},"flags":["Late"]}],"nextCursor":null}` (ejemplo abreviado; el esquema completo es `TeamTodayView` del OpenAPI). Ausencias médicas aparecen como `AbsentJustified` sin tipo (RN-122).

### API-Admin-Organization — estructura, trabajadores e importación

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET/POST · GET/PUT `/{id}` · POST `/{id}/deactivate` | `/employers` | Razones sociales (RFC validado y único) | ADM (HR R) | K / E | RF-ADM-002 |
| GET/POST · DELETE→`/{id}/deactivate` | `/employers/{employerId}/registrations` | Registros patronales IMSS | ADM | K | RF-ADM-002 |
| GET/POST · GET/PUT `/{id}` · POST `/{id}/deactivate` | `/work-sites` | Centros (zona IANA sugerida por ubicación) | ADM, HR (O) | K / E | RF-ADM-003 |
| GET/POST · POST `/{id}/deactivate` | `/allowed-ip-ranges` | CIDR por tenant o centro | ADM (reauth) | K / E | RF-VER-009 |
| GET/POST · PUT/`move` · POST `/{id}/deactivate` | `/departments` | Árbol de áreas (mover con fecha efectiva) | ADM, HR | K / E | RF-ADM-005 |
| GET/POST · PUT · `/members` | `/teams` | Equipos y miembros con vigencia; un trabajador puede estar en **varios** equipos (D38) | ADM, HR | K / E | RF-ADM-005 |
| GET/POST · PUT · `/members` · POST `/{id}/impact` | `/policy-groups` | Grupos de políticas, reglas de membresía e impacto ("afecta a 1,240") | ADM | K / E | RF-ADM-012 |
| GET `?search=&status=&workSiteId=` · POST | `/employees` | Búsqueda y alta (datos mínimos, DPA aceptado) | HR, ADM | K | RF-ADM-006, PRV-001 |
| GET · PUT | `/employees/{employeeId}` | Ficha y datos personales (CURP/RFC/NSS opcionales, cifrados) | HR, ADM | E | RF-ADM-006 |
| GET · POST | `/employees/{employeeId}/assignments` | Centro, área y puesto con fecha efectiva | HR, ADM | K | RF-ADM-005/006 |
| GET · POST | `/employees/{employeeId}/manager` | Jefe directo con vigencia: **uno vigente a la vez** con historial (D38); el `POST` cierra la asignación anterior en `validFrom − 1` y detecta ciclos | HR, ADM | K | RF-ADM-009, RN-205 |
| POST | `/employees/{employeeId}/transfer` | Transferencia de razón social o centro con fecha efectiva | HR, ADM | K | RF-ADM-015, O-1 |
| POST | `/employees/{employeeId}/terminate` | Baja con fecha y motivo (revoca accesos al día siguiente, cancela solicitudes futuras, calcula proporcionales, ofrece constancia) | HR, ADM | K | RF-ADM-015 |
| POST | `/employees/{employeeId}/rehire` | Reingreso: nueva relación laboral (RH decide antigüedad) | HR, ADM | K | RF-ADM-015, RN-100 |
| GET · POST | `/employees/{employeeId}/exemptions` | Exención fundada (bandera "exceptuado", RN-241) | ADM | K | D19, RN-241 |
| GET | `/employees/{employeeId}/effective-policy?date=` | Política efectiva por clave con su origen | HR, ADM | — | RN-220, RF-ADM-012 |
| POST | `/employees/{employeeId}/invitations` · POST `/invitations/resend` | Invitación (correo, SMS, código impreso/QR); reenvío masivo | HR, ADM | K | RF-ADM-008 |
| GET | `/invitations?status=Sent&olderThanDays=3` | Sin activar | HR, ADM | — | RF-ADM-008 CA2 |
| POST | `/imports` | Sube el CSV completo por la API en una sola petición (*multipart*: `kind` + archivo, en *streaming*; §1.11, D57) y persiste la importación → `202` con `Location`; la validación es asíncrona y no hay paso `complete`. `413` si excede 20 MB de archivo o 25 MB de cuerpo; `409` `ImportAlreadyExists` si el mismo archivo ya tiene una importación viva o confirmada, o su recibo (`existingImportId` solo si el actor puede consultarla); `429` por la política `imports` (§1.7); `409` `DpaNotAccepted` mientras la organización no acepte el contrato de encargo vigente (PRV-001), sin crear el `ImportJob` ni ningún efecto y sin que sea un código nuevo ni una autorización de carga (comentario 8132409218 del PR #562); `503` con `Retry-After` si las importaciones no están habilitadas en el ambiente o falta el almacenamiento de archivos | HR, ADM | K | RF-ADM-007 |
| GET | `/imports/{id}` · `/imports/{id}/errors?cursor=` | Estado, conteos (incluidas las filas aplicadas), motivo de detención si la confirmación se detuvo y errores por fila/columna. En `Failed`, el código estable (`FailureCode`) con su mensaje genérico, común a las dos fases, y en `/errors` como `fileProblem`. La fase se distingue por el hecho duradero de la admisión (`AdmissionSequence` fijado), nunca por el código ni por tener filas: un fallo de la validación (o uno anterior sin admisión demostrable) conserva el contrato anterior, con los conteos en 0, que no representan al archivo, y `/errors` sin filas; un fallo de la confirmación acreditado (06 ENT-ImportJob, Fallo de la confirmación; P-10) conserva sus conteos de diagnóstico (`TotalRows`, `ValidRows`, `ErrorRows` con las reclasificaciones persistidas, y `AppliedRows` = 0) y `/errors` pagina, junto con `fileProblem`, sus filas `Error` reales (sin filas `Error`, `items` vacío y cursor nulo; nunca una fila inventada), sin `NormalizedJson`, valores ni hashes y con el mismo alcance y 404 que antes | HR, ADM | — | RF-ADM-007 CA1 |
| POST | `/imports/{id}/commit` | `{mode: ValidOnly\|AllOrNothing}`; confirma sobre la versión validada (`FileSha256`), revalidando hash, permisos y datos de negocio, y responde `409 InvalidStateTransition` si la importación no está `Validated`, también si ya se confirmó. El paso a `Committing` ocurre en esta petición, como *compare-and-set* sobre el estado y las 24 h desde la subida, antes de encolar la confirmación; es la admisión, serializada por tenant bajo el bloqueo `imports:{TenantId}`, que asigna la precedencia `AdmissionSequence` frente a los conflictos de claves (desde un contador persistente por tenant, conservada en reintentos y reanudaciones y distinta del turno de ejecución; `CommitRequestedAtUtc` guarda la hora real de la admisión y no decide la precedencia; decisiones del dueño del 19 y del 22-dic-2026): un `commit` aceptado ya no expira aunque espere en la cola `imports`, y si la expiración de 24 h ganó la carrera, o el plazo ya venció aunque `ImportMaintenanceJob` no haya corrido, responde ese `409` sin encolar nada (06 ENT-ImportJob). Única excepción: una importación detenida en `Committing` (por un error permanente o con filas aisladas por un conflicto de claves, 06 ENT-ImportJob) se reanuda con el mismo `mode` (intervención con bitácora del solicitante original y de quien reanuda). La reanudación no toma el turno del tenant: vuelve a competir por él con el mismo modo, con su turno propio y sin recuperar prioridad por antigüedad, y cuando un Worker lo toma revalida los permisos y el alcance de quien reanuda, el archivo (versión validada y hash), las filas, las versiones y los efectos ya aplicados. La reanudación es un *compare-and-set* sobre la detención (`HaltedAtUtc` fijado) que, en la misma transacción, fija a quien reanuda, limpia el motivo y el instante de la detención y encola; si el job no está detenido (otra reanudación ganó o la confirmación sigue en curso) o el `mode` pedido no es el del job (el *compare-and-set* compara también `CommitMode`, que no cambia al reanudar), responde `409 InvalidStateTransition` sin encolar. La reanudación reconcilia los efectos antes de cerrar: termina en `Committed` con efectos reconciliados, o en `Failed`, sin recibo, solo si se comprueba en la misma transacción que no hubo ninguno y que no quedan filas aisladas; con filas aisladas por un conflicto de claves se detiene otra vez con `KeyConflict`, una espera recuperable que conserva el CSV y la deduplicación, y cada reanudación vuelve a evaluar cada clave con el modo original sin repetir lo aplicado; agotar reintentos nunca acredita `Committed` (06 ENT-ImportJob). **Respuestas (resolución del dueño del 26-dic-2026, PR #551):** la admisión y la reanudación responden `202 Accepted` con `Location` al `GET /imports/{id}` y la `ImportView` en `Committing` (admite el trabajo; no acredita filas aplicadas ni que termine); `400 ValidationFailed` si `mode` falta o no es uno de los dos; `409 DpaNotAccepted` sin el contrato de encargo vigente (PRV-001); `404` si no existe o el actor no puede consultarla; `409 InvalidStateTransition` también si está detenida con otro modo, ya se reanudó o espera turno; `503` con `Retry-After` si las importaciones no están habilitadas en el ambiente (antes de cualquier efecto; la clave no queda guardada y sirve para reintentar) o si el bloqueo `imports:{TenantId}` no llega a tiempo (contención transitoria sin efectos; la misma clave sirve para reintentar). Cada admisión deja una sola `ImportCommitRequested` `{ mode, admissionSequence }` y cada reanudación una `ImportCommitResumed` `{ mode, admissionSequence, haltReason, requestedByUserId }`, con el usuario real como actor; la reanudación no cambia la posición, el solicitante, la hora de admisión, el modo ni el contador, y no depende de las 24 h de la subida (06 ENT-ImportJob). La misma `Idempotency-Key` repite la respuesta original y nunca aplica dos veces, con la excepción de la respuesta perdida de §1.4; la máquina de estados de 06 ENT-ImportJob protege el resto (D57) | HR, ADM | K | RF-ADM-007 CA2 |
| GET | `/onboarding/checklist` | "Listo para operar" del asistente | ADM | — | RF-ADM-001 |

### API-Admin-Policies — políticas, reglas, horarios, modalidades y catálogos

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/policies?policy=&scopeType=&scopeId=&date=` | Valores por clave y nivel con vigencia | HR (R), ADM | — | RN-220, RN-222 |
| PUT | `/policies/{policy}/{key}` | Nuevo valor con `scopeType`, `scopeId`, `validFrom` (versiona; valida mínimos legales nivel M; claves con advertencia exigen `acceptLegalWarning`) | ADM | E | RN-221, RF-ADM-012 |
| POST | `/policies/impact` | Impacto de un cambio (trabajadores, recálculos en periodos abiertos) | ADM | — | RF-ADM-012 CA1 |
| GET | `/legal-parameters?date=&key=` | Parámetros legales vigentes (solo lectura para el tenant) | HR, ADM, PAY, AUD | — | RF-PLT-008, RN-221 |
| GET/POST · PUT `/{id}` | `/verification-rules` | Reglas `(A o B) y C` por modalidad y tipo de marcaje | ADM (reauth) | K / E | RF-VER-010, RN-141 |
| GET/POST · PUT `/{id}` | `/approval-routes` | Rutas por tipo y alcance con umbrales y escalamiento: `LevelsJson` y `EscalationJson` con la forma de 06 ENT-ApprovalRoute, validados en servidor con los límites de RN-203 (como máximo dos escalamientos). Un `PUT` crea una versión nueva con su `validFrom` (versiona, como `/policies`) y nunca reescribe una versión que ya estuvo vigente. Las rutas de alcance `Tenant` vienen sembradas, una por cada `SubjectKind` de 06 ENT-ApprovalRoute, con los valores iniciales de 02 §5.3 y RN-203, solo con los niveles obligatorios: el RH opcional y el 2.º nivel de extra se agregan con una versión explícita, con umbral, unidad y vigencia validados, sin umbral global (PA-F2-004-44). Cada nivel se clasifica por su `SubjectKind` y la ruta obligatoria de 02 §5.3, no por su número: un nivel obligatorio (p. ej. jefe y RH en `Leave`) es incondicional y no lleva `when`; un nivel opcional sin umbral del catálogo del tipo, sin unidad o sin vigencia válida se rechaza, y si el catálogo no tiene un umbral aplicable el nivel no se puede activar (06 ENT-ApprovalRoute, «Clase de nivel»). Un nivel fuera de las dos clases (p. ej. un nivel 3 `SpecificUser` en `Leave`) se rechaza con `400 ValidationFailed`, con o sin `when`, y una versión que quita, sustituye o cambia el `assignee` de un nivel obligatorio también (resolución del dueño del 22-dic-2026 sobre `PA-F2-004-50`, opción (a), comentario 7972567771). `ManagerOfManager` y `SpecificUser` solo caben como nivel en el 2.º nivel opcional de extra; un nivel adicional con ellos en otra ruta no es configurable en esta entrega (brecha de RF-ADM-009 y RN-200, 06), y la siembra no acredita RF-ADM-009. `EscalationJson` distingue con `mode` el **escalamiento con ventana positiva** (`Escalation`, obligatorio en todo tipo con fila en RN-203, con 1 o 2 `destinations`; `window` nula, cero o negativa, o `destinations` vacío → `400 ValidationFailed`, `SUPUESTO` de la revisión del PR #497, comentario 5025782336) del **aviso sin escalamiento** (`NoticeOnly`, solo en `MedicalLeave`, que conserva el aviso a RH del alcance de 02 §5.3 sin plazo; en otro tipo, o con `window`, → `400 ValidationFailed`). El escalamiento de RN-203 no agrega niveles, y A-1…A-4 siguen aplicando a los pasos. El nivel 1 de `PunchCorrection` es siempre la referencia a `Correction.employee_request_approver` (`PolicyReference`, 06): la ruta no copia ni cambia ese aprobador (RN-161, PA-F2-004-43). Antes de la marca del corte de 19h a 4i (`ApprovalsV2CutoverCompletedAtUtc`, 06 ENT-ApprovalRoute), activar un nivel opcional se acepta y la respuesta lleva `appliesAfterCutover: true` con una nota: solo se aplica a los flujos que se abran después del corte (`SUPUESTO`, revisión del PR #497, comentario 5025781703) | ADM | K / E | RF-ADM-009, RN-200, RN-203 |
| GET/POST · POST `/{id}/versions` | `/work-schedules` | Plantillas y versiones (devuelve advertencias de RN-047; `block` en menores) | HR, ADM | K | RF-TUR-001..007, RN-047 |
| GET/POST · PUT | `/shift-rotations` | Rotaciones y cuadrillas | HR, ADM | K / E | RF-TUR-003, RN-042 |
| GET/POST · POST `/{id}/end` | `/schedule-assignments` | Asignaciones por nivel con vigencia | HR, ADM | K | RF-TUR-010 |
| GET/POST | `/employees/{employeeId}/shift-overrides` | Cambio de turno o designación de festivo por fecha | MGR, HR | K | RN-040, RN-041 |
| GET/POST · PUT | `/work-week-distributions` | Acuerdos de distribución con documento | HR, ADM | K / E | RF-TUR-002 |
| GET/POST · PUT · `/entries` | `/holiday-calendars` | Festivos de empresa, CCT o locales (los del art. 74 vienen de plataforma) | HR, ADM | K / E | RF-TUR-009, RN-048 |
| GET | `/holidays?year=&workSiteId=` | Festivos efectivos (nacionales + calendarios) | Todos | — | RN-048 |
| GET/POST | `/employees/{employeeId}/work-modes` | Modalidad base con vigencia | HR, ADM | K | RF-MOD-001 |
| GET/POST · PUT | `/hybrid-patterns` | Patrones híbridos | HR, ADM | K / E | RF-MOD-002 |
| POST | `/work-mode-exceptions` · GET `/me/work-mode-exceptions` | Excepción del día (solicitud → bandeja o directa por jefe) | EMP, MGR | K | RF-MOD-003, RN-145 |
| POST | `/business-trips` · GET `/me/business-trips` · POST `/{id}/cancel` | Viajes y comisiones (retroactivo ≤ 7 días) | EMP, MGR, HR | K | RF-MOD-004, RN-145 |
| GET · PUT | `/me/telework-location` | Domicilio de teletrabajo (pin en mapa propio, cifrado) | EMP, HR | E | RF-MOD-006 |
| GET/POST · PUT | `/absence-types` | Catálogo (los de sistema no son editables) | ADM | K / E | RF-AUS-001, RN-120 |
| GET/POST · PUT | `/pay-period-calendars` | Calendarios de periodos por razón social y frecuencia | PAY, ADM | K / E | RF-INT-001 |
| GET/POST · PUT `/{id}` | `/payroll-layouts` | Layouts (CONTPAQi, NOI, genérico) con vista previa | PAY, ADM | K / E | RF-INT-002/003 |
| GET/POST · POST `/{id}/versions` · `/{id}/publish` | `/agreements` | Convenio por razón social; publicar exige secciones NRM-015 | ADM | K | RF-ADM-013, RN-189 |
| GET | `/agreements/{id}/acceptance-progress` | Avance por trabajador (`WithoutAgreement`, `PendingReacceptance`…) | HR, ADM, AUD | — | RF-ADM-013 CA1 |
| POST | `/employees/{employeeId}/agreement-acceptances` | Registrar aceptación en papel, CCT o RIT con documento | HR | K | RN-189 |
| GET/POST · `/{id}/publish` | `/privacy-notices` | Aviso de privacidad por razón social | ADM | K | RF-ADM-014 |
| GET · PUT | `/retention-policies` | Plazos por categoría (≥ mínimos legales) | ADM (reauth) | E | RF-ADM-018, D17, D27 |
| GET/POST · POST `/{id}/revoke` | `/role-assignments` | Roles con alcance y vigencia (auditor con fecha de fin) | ADM (reauth) | K | RF-ADM-011 |
| GET/POST · POST `/{id}/revoke` | `/sensitive-data-grants` | Permisos de ver selfie, coordenadas o documentos de salud | ADM (reauth) | K | PRV-032 |
| GET | `/audit-entries?actor=&entityType=&entityId=&action=&fromInstant=&toInstant=` | Bitácora (sin valores personales en claro) | ADM, HR (R), AUD (R) | — | RF-ADM-017, RNF-023 |
| POST | `/dpa/accept` · GET `/dpa` | Contrato de encargo del tenant | ADM | K | PRV-001 |

### API-PayPeriods — cierre de periodo

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/pay-periods?employerId=&status=&from=` | Periodos | PAY, HR, ADM, AUD (R) | — | RF-INT-001 |
| POST | `/pay-periods/{id}/pre-close` | `Open → PreClosing` y genera la lista previa | PAY, HR | K | RN-190, RN-225 |
| GET | `/pay-periods/{id}/pending?category=` | Pendientes con enlaces: solicitudes, `UnderReview`, faltas preliminares, incompletas, avisos sin clasificar, extra sin ratificar, correcciones abiertas, resúmenes objetados | PAY, HR | — | RN-225, UX-074 |
| POST | `/pay-periods/{id}/close` | `PreClosing → Closed` (*snapshot* con hashes y versiones; faltas se confirman); opcional `payrollLayoutId` → exportación | PAY, HR | K | RN-190, RN-224 |
| POST | `/pay-periods/{id}/reopen` | Reapertura con motivo | ADM, PAY | K | RN-190 |
| GET | `/pay-periods/{id}/adjustments` | Ajustes extemporáneos que entran al periodo | PAY, HR | — | RN-224, RF-INT-001 CA2 |

### API-Reports y API-Metrics — consultas por día, semana, mes y año

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/dashboards/today?scope=&workSiteId=&departmentId=` | Tablero del día (presencia, retardos, faltantes, en revisión; MET-005, REP-003) (dueño: BLK-F1-032) | MGR, HR, ADM | — | RF-REP-001, RF-REP-011, RNF-011 |
| GET | `/dashboards/period?role=&granularity=week\|month\|year\|payPeriod&from=&to=&groupBy=` | Tablero de periodo por rol (mosaicos de 04 §5) desde `rep.PeriodUnitFact` y hechos | MGR, HR, ADM, PAY, AUD, EXE (G) | — | RF-REP-002 |
| GET | `/reports/{reportCode}?from=&to=&granularity=day\|week\|month\|year\|payPeriod&groupBy=employer\|workSite\|department\|team\|manager\|employee&mode=asClosed\|current&…` | Reporte en pantalla; `reportCode` = `REP-###` de 04 §4 con formato en pantalla, o su alias (tabla siguiente); `mode` para periodos cerrados (04 §2.8) | MGR (T), HR, ADM, PAY, AUD; EXE (G, sin `groupBy=employee`) | — | RF-REP-003..011 |
| GET | `/reports/{reportCode}/export?…&format=csv&separator=comma\|semicolon\|tab` | Exportación síncrona del reporte en pantalla con sus mismos filtros (sin `limit` ni `cursor`) y su mismo alcance (en días pasados, la intersección del alcance actual y el de cada fecha, D54 DD-1): CSV UTF-8 con BOM, `no-store`, entrada `ReportExported` en la bitácora sin datos personales; más de 10,000 líneas → `422 ReportTooLarge` (para eso, `POST /exports/reports`); `format=xlsx\|pdf` → `422 ReportOptionNotAvailable` | MGR (T), HR, ADM, PAY, AUD — reauth; REP-019 solo HR, ADM, AUD (al jefe y a nómina, 404, como al leerlo) | — | RF-REP-011, RF-REP-012 |
| GET | `/metrics/{metricCode}/series?from=&to=&granularity=&groupBy=` | Serie temporal de una métrica `MET-###` de 04 §3 (`met/v1`), con `n_prov` y `n_disp` | MGR, HR, ADM, PAY, AUD, EXE (G) | — | RF-REP-002 |
| GET | `/reports/punch-map?from=&to=&workSiteId=` | Mapa de marcajes REP-023 (web; reautenticación + grant de ubicación; coordenadas solo dentro de su retención de 90 días, D34) | HR, ADM | — | RF-REP-014, D31 |
| GET | `/me/reports/summary?granularity=&from=&to=` | Resumen propio (alias de `/me/summary`) | EMP | — | RF-MAR-013 |

| Alias de `reportCode` | Reporte (04) | Métricas principales (04) |
|---|---|---|
| `attendance` | REP-005 (resumen) · REP-004 (matriz) | MET-002…006 |
| `punctuality` | REP-006 | MET-011…016 |
| `absenteeism` | REP-008 | MET-007 (**total y no justificado**, D41), MET-008, MET-009 |
| `worked-vs-scheduled` | REP-010 | MET-017…020 |
| `overtime` | REP-011 | MET-028…033 |
| `vacations` | REP-014 | MET-034…040 |
| `max-hours-compliance` | REP-013 | MET-021…027 |
| `record-quality` | REP-019 | MET-041…049 |

Los reportes en pantalla leen `rep.DailyEmployeeFact`/`rep.WeeklyEmployeeFact`/`rep.PeriodUnitFact` (sin réplica, D23); más de 10,000 filas → `422 ReportTooLarge` con sugerencia de `POST /exports/reports`. Cada fila incluye las banderas de calidad (`provisional`, `corrected`, `disputed`, `noAgreement`).

### API-Exports — exportaciones asíncronas con hash

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/exports/authority` | Paquete probatorio para inspección o juicio (ZIP + manifiesto JWS) | HR, ADM, AUD (si se otorga) — reauth | K | RF-AUT-001..006, SEC-054 |
| POST | `/exports/payroll` | Exportación de nómina con layout (incluye ajustes y marcas de disputa) | PAY, HR | K | RF-INT-002/003 |
| POST | `/exports/reports` | Reporte en CSV (UTF-8 con BOM), XLSX o PDF. Asíncrono (D54): `202` con `Location`, cola `exports`, archivo en Blob privado y aviso web al terminar; el alcance se revalida al generar y al descargar | MGR, HR, ADM, PAY, AUD | K | RF-REP-012, D54 |
| POST | `/employees/{employeeId}/certificates` | Constancia para un (ex)trabajador | HR | K | RF-MAR-014 |
| GET | `/exports?kind=&status=` · GET `/exports/{exportId}` | Estado, progreso, archivos con SHA-256, manifiesto, código de verificación, corte | Solicitante, ADM | — | RF-AUT-005 |
| POST | `/exports/{exportId}/files/{fileId}/download-links` | Emite (o regenera) el enlace de descarga: `{downloadUrl, expiresAt}` con `expiresAt` ≤ 24 h (D39); `409` si el archivo ya venció (7 días) | Solicitante, ADM (reauth para autoridad) | — | D39, SEC-054 |
| GET | `/exports/{exportId}/files/{fileId}/content?token=` | Descarga (*stream*; exige sesión **y** token vigente; bitácora `ExportDownloaded`); token vencido → `410` con indicación de regenerar | Solicitante, ADM | — | RF-AUT-005, PRV-035, D39 |
| POST | `/exports/{exportId}/cancel` | Cancela si está en cola | Solicitante | K | — |
| GET · PUT | `/exports/custody-target` | Consulta o configura el destino de la **copia de custodia** (D43, D47): tipo, URL/credencial de solo escritura (va a Key Vault y nunca se devuelve), **región declarada**, llave pública del cliente, frecuencia y **aceptación del texto de instrucción** (versión). Un cambio queda en enfriamiento de 24 h y avisa a todos los `TenantAdmin`; destino no permitido → `422 CustodyTargetNotAllowed` (SEC-060) | ADM — reauth + MFA | K | D43, D47, SEC-060, NRM-055/056 |
| DELETE | `/exports/custody-target/pending-change` | Cancela un cambio de destino en enfriamiento | ADM — reauth | — | D47 |
| GET | `/exports/custody-runs/{runId}/download` | *Pull* (D51): descarga del paquete cifrado de una copia `Ready`; pasa a `Downloaded`. Enlace de un solo uso ≤ 24 h (D39) | ADM — MFA | — | D51 |
| POST | `/exports/custody-runs/{runId}/acknowledgement` | *Pull*: el cliente confirma que conservó el archivo, con su SHA-256 (debe coincidir con el manifiesto) → `CustomerAcknowledged` | ADM | K | D51 |
| GET | `/exports/custody-status` | Estado de custodia del tenant (`NotConfigured`, `Configured`, `Verified`, `Failing`, `Declined`), RPO probatorio (último completado y último verificado) y alertas | ADM, AUD, `PlatformOps` | — | D48 |
| POST | `/exports/custody-runs/{runId}/verification-receipts` | Registra el acuse de verificación del cliente (versión de `jornada-verify`, resultado, hash del reporte) | ADM | K | D48 |
| POST · DELETE | `/exports/custody-waiver` | Registra o revoca la renuncia por escrito a la copia de custodia (texto versionado) | ADM — reauth + MFA | K | D48 |
| POST | `/exports/custody-target/test` | Envía un paquete de prueba firmado y verifica escritura y descifrado del lado del cliente (instrucciones con `jornada-verify`) | ADM | K | D43 |
| GET | `/exports/custody-runs?from=&to=` | Historial de ejecuciones con estado, `manifestSha256`, tamaño y errores | ADM, AUD | — | D43 |

`POST /exports/authority`:
```json
{ "employerId": "…", "workSiteIds": ["…"], "employeeIds": null, "from": "2027-01-01", "to": "2027-06-30",
  "template": { "code": "JORNADA-PROPIA", "version": 1 },
  "reasonCode": "Inspection", "reference": "Orden de inspección STPS/123/2027",
  "includeSensitive": { "coordinates": false, "selfies": false }, "sensitiveJustification": null,
  "zipPassword": null }
```
`202 Accepted` (`Location: /api/v1/exports/{id}`) → `{"exportId":"…","status":"Queued"}`. Al completar, `GET /exports/{id}` → `{"status":"Completed","files":[{"fileId":"…","name":"jornada-export-2027H1.zip","sha256":"…","sizeBytes":18273645}],"manifestSha256":"…","manifestKid":"export-signing-v1","verificationCode":"V7Q2-K9M4-XP3D","cutoff":{"basis":"ChainHeadSeq","takenAt":"…"},"expiresAt":"…"}` (`expiresAt` = vida del archivo, 7 días; cada `fileId` se descarga con un enlace de `/download-links` de ≤ 24 h, D39). La notificación de exportación lista es genérica y su enlace abre la pantalla de exportaciones (D26). Incluye a los trabajadores adscritos en el periodo, también los dados de baja (RF-AUT-001 CA1). Errores: `ExportReasonRequired`, `SensitiveExportJustificationRequired`, `ReauthenticationRequired`, `RateLimited`.

### API-Integrity y API-PublicVerify — verificación de integridad

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/integrity/employees/{employeeId}/ledger?fromSeq=&toSeq=&cursor=` | Entradas de la cadena (bytes canónicos base64url, `prevHash`, `entryHash`) | HR (R), ADM, AUD | — | NRM-012, SEC-006 |
| GET | `/integrity/anchors?from=&to=` | Anclajes diarios: `anchorSha256`, `prevAnchorSha256`, `tenantRoot`, raíces por razón social, ruta del blob WORM, estado de verificación | HR (R), ADM, AUD | — | SEC-007 |
| GET | `/integrity/proofs?employeeId=&date=` | Prueba de inclusión RFC 6962 de la última entrada del día en la raíz de su razón social y en `tenantRoot` | HR (R), ADM, AUD | — | 05 §5.6 |
| POST | `/integrity/verifications` · GET `/integrity/verifications/{id}` | Verificación asíncrona de un rango (trabajadores, fechas) con reporte y primera ruptura | ADM, AUD | K | RNF-026, SEC-009 |
| GET | `https://verify.jornada.mx/verify/{code}` | Página pública: "Auténtico / No coincide", fecha, razón social y número de registros, sin datos personales (HTML o JSON por `Accept`) | Anónimo (`auth-sensitive`) | — | RF-AUT-004 |
| POST | `https://verify.jornada.mx/verify/manifests` | Sube `manifest.json` + `manifest.jws` y responde autenticidad | Anónimo | — | RF-AUT-004 CA2 |
| GET | `https://verify.jornada.mx/anchors/platform/{date}` | Raíz de plataforma diaria (testigo público, solo hashes) | Anónimo | — | 05 §5.6 |
| GET | `https://verify.jornada.mx/.well-known/jwks.json` | Llaves públicas de firma de manifiestos | Anónimo | — | SEC-054 |

`GET /integrity/proofs` → `{"employeeId":"…","date":"2027-01-15","leaf":{"employee":"…","seq":1842,"entryHash":"…"},"employerId":"…","employerRoot":"…","auditPath":["…","…"],"tenantRoot":"…","tenantPath":["…"],"anchorSha256":"…","anchorBlob":"anchors/v1/{tenantId}/2027/01/15/anchor.json"}`. Todos los hashes en hex minúscula.

### API-Privacy-Admin — ARCO, legal hold y datos bloqueados

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/me/arco-requests` · GET `/me/arco-requests` | El titular presenta y consulta su solicitud | EMP | K | PRV-018 |
| POST | `/arco-requests` | Registrar solicitud recibida por otro canal (correo, papel) | HR, ADM | K | PRV-018 |
| GET | `/arco-requests?status=&dueBefore=` · GET `/{id}` | Bandeja con plazos (20 días respuesta, 15 efectividad, una ampliación) | HR, ADM, AUD (R) | — | PRV-019..021 |
| POST | `/arco-requests/{id}/verify-identity` · `/extend` · `/respond` · `/mark-effected` · `/reject` | Ciclo de vida; acceso genera `ExportJob` `ArcoAccess`; rectificación de marcajes solo por corrección (PRV-019); cancelación con excepción art. 25 → bloqueo | HR, ADM | K | LFPDPPP arts. 22–31 |
| GET · POST | `/legal-holds` | Congelar supresión por trabajador, centro, razón social o periodo con expediente | ADM, HR (con permiso) — reauth | K | D28, RF-AUT-008 |
| POST | `/legal-holds/{id}/release` | Liberar con motivo | ADM — reauth | K | D28 |
| GET | `/employees/{employeeId}/blocked-data` | Consulta de datos en estado bloqueado | AUD, HR (permiso `BlockedData.Read`) | — | PRV-024 |

### API-Notifications — notificaciones y preferencias

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| GET | `/me/notifications?unread=&cursor=` | Centro de notificaciones in-app (contenido completo según permisos, 90 días) | Todos | — | RF-NOT-002 |
| POST | `/me/notifications/{id}/read` · POST `/me/notifications/read-all` | Marcar leídas | Todos | — | RF-NOT-002 |
| GET · PUT | `/me/notification-preferences` | Preferencias por evento × canal (los obligatorios no se desactivan) | Todos | E | RF-NOT-004 |
| PUT | `/me/push-tokens` · DELETE `/me/push-tokens/{tokenId}` | Registro del token nativo FCM/APNs (idempotente por token) | EMP, MGR (móvil) | — | ADR-013 |
| GET | `/me/disconnection-window` | Ventana de desconexión efectiva (RN-150) | Todos | — | RF-NOT-007 |

Push y correo llevan solo texto genérico + `notificationId` + `deepLink` (D22, D26); la app abre el detalle con `GET /me/notifications/{id}`.

### API-Platform y API-SupportAccess — plataforma SaaS

| Método | Ruta | Propósito | Roles | Idem. | Traza |
|---|---|---|---|---|---|
| POST | `/signup` | Alta de prueba (correo corporativo verificado; 14 días, ≤ 25 trabajadores) | Anónimo (`auth-sensitive`) | K | RF-PLT-001 |
| GET/POST · GET `/{id}` | `/platform/tenants` | Tenants con plan, uso, estado y salud agregada (sin datos de trabajadores) | PLA | K | RF-PLT-006 |
| POST | `/platform/tenants/{id}/suspend` · `/reactivate` · `/extend-trial` · `/start-offboarding` | Estados del tenant; `start-offboarding` deja la exportación completa disponible 30 días y programa la purga a más tardar a los 90 días (salvo `retainOnInstruction` con documento del cliente) | PLA (JIT) | K | RF-PLT-005, PRV-027 |
| GET/POST · PUT | `/platform/plans` | Planes, funciones y límites | PLA | K / E | RF-PLT-002 |
| GET · PUT | `/platform/tenants/{id}/subscription` | Suscripción y cambio de plan | PLA, ADM (lectura propia en `/subscription`) | E | RF-PLT-002/004 |
| GET | `/platform/usage?from=&to=` | Medición diaria (`BillableEmployee`) | PLA | — | RF-PLT-003 |
| GET/POST · POST `/{id}/approve` (×2) · `/publish` | `/platform/regulatory-parameter-sets` | Catálogo normativo con doble aprobación y vigencia (≤ 1 h en vigor) | PLA (dos personas distintas) | K | RF-PLT-008, RN-243 |
| GET/POST | `/platform/statutory-holidays` | Festivos art. 74 y jornadas electorales por entidad | PLA | K | RN-048 |
| GET/POST · `/publish` | `/platform/authority-export-templates` | Plantillas de exportación para la autoridad | PLA | K | RF-AUT-006 |
| GET/POST · PUT | `/platform/feature-flags` · `/platform/notices` | Flags por anillo/plan/tenant y avisos (banner) | PLA | K / E | 05 §18.5, RF-PLT-006 |
| POST | `/platform/support-access-requests` | Soporte solicita acceso asistido | SUP | K | RF-PLT-007 |
| GET · POST `/{id}/approve` · `/reject` · `/revoke` | `/support-access-grants` | El `TenantAdmin` aprueba (≤ 72 h, solo lectura por defecto) | ADM | K | PRV-031 |
| GET | `/subscription` · `/invoices` · `/invoices/{id}/content` | Suscripción y facturas propias | ADM | — | RF-PLT-004 |

**Conteo:** 240 filas que cubren **≈ 300 operaciones** (método + ruta) en 27 secciones `API-*`.

---

## 4. Protocolo de sincronización offline

### 4.1 Garantías

1. **Nada se pierde** (P-A1, RNF-008): el dispositivo persiste el marcaje en la cola SQLCipher antes de mostrar el comprobante provisional y solo lo borra tras un resultado **final** del servidor.
2. **Exactamente una vez en efecto** sobre entrega *at-least-once*: idempotencia por `(TenantId, clientPunchId)`.
3. **Solo inserciones**: no hay edición offline ni "gana la última escritura"; las anomalías se conservan con señal (`OutOfSequence`, `NearDuplicate`) y van a revisión (RN-022..024).
4. **Compatibilidad perpetua**: `/sync/punches` acepta cualquier versión anterior del sobre (`v`) y de la app (RNF-028); nunca responde 426.

### 4.2 Formato del lote

`POST /api/v1/sync/punches` · `Content-Type: application/json` · ≤ 50 elementos · ≤ 512 KB · selfies **no** van en el lote.

```json
{
  "batchId": "0193f2d0-0000-7000-8000-00000000aa01",
  "deviceId": "0193c1e2-1111-7222-8333-944455566677",
  "clientSentAt": { "deviceWallClock": "2027-01-15T19:40:00.000-06:00", "monotonicNs": "830000000000000", "bootId": "57" },
  "items": [
    { "envelope": { "v": 1, "clientPunchId": "0193f2a9-7c1e-7d2a-9f10-3b8c2d4e5f60", "…": "…" }, "signature": "MEUCIQDx8m…" },
    { "envelope": { "v": 1, "clientPunchId": "0193f2b1-8d2f-7e3b-a021-4c9d3e5f6a71", "…": "…" }, "signature": "MEQCIF9a…" }
  ]
}
```

- `items` en orden **FIFO por `deviceSeq`** (más antiguo primero). El sobre es el de §3 (API-Punches) y el esquema normativo está en §7 (`PunchEnvelope`).
- `deviceId` del lote debe coincidir con el de cada sobre (si no → ese elemento `Rejected`/`EmployeeDeviceMismatch`).
- Kiosco: un lote puede mezclar trabajadores; cada sobre trae `kioskIdentification`.

### 4.3 Firma

| Aspecto | Regla |
|---|---|
| Qué se firma | `JCS(envelope)`: el objeto `envelope` completo tal como se envía (RFC 8785 restringido de 05 §5.3: claves ASCII, sin números de punto flotante —coordenadas como string, precisión en metros enteros—, enteros en ±(2⁵³−1), `monotonicNs` como string) |
| Algoritmo | **ECDSA P-256 con SHA-256** (`ES256`), llave no exportable de `@jornada/device-keys` (StrongBox/TEE/Secure Enclave) |
| Codificación | Firma DER (ASN.1, como la producen Android Keystore y Secure Enclave) en **base64url sin relleno** |
| Llave pública | La registrada en `POST /devices` (app) o `POST /kiosks/pair` (kiosco); el servidor la busca por `deviceId` |
| Verificación | El servidor reconstruye `JCS(envelope)` desde el JSON recibido, verifica la firma, calcula `envelopeSha256 = SHA-256(JCS(envelope))` (entra al ledger, 06 §5.3) y comprueba: dispositivo del mismo tenant; `EmployeeDevice.EmployeeId = envelope.employeeId = empleado del token` (app); cliente OIDC `kiosk:{deviceId}` (kiosco); `selfieSha256` coincide luego con la imagen subida |
| Web | Sin firma (`signature = null`); la autenticidad la da la sesión BFF; el canal `Web` no admite sincronización |

Vectores de prueba de la firma y del JCS del sobre se publican junto con los del ledger (`tests/Jornada.Verifier.Tests/vectors/envelope-v1/`), y la app los ejecuta en CI (`packages/device-keys`).

### 4.4 Resultado por elemento

`200 OK` con un resultado por elemento, **en el mismo orden**:

```json
{
  "batchId": "0193f2d0-0000-7000-8000-00000000aa01",
  "serverInstant": "2027-01-16T01:40:01.120Z",
  "results": [
    { "clientPunchId": "0193f2a9-…", "outcome": "Accepted",
      "punch": { "punchId": "0193f2aa-…", "folio": "J-7K3P9-Q2D4X", "status": "UnderReview",
                 "statusReasonCategory": "TimeNotVerified", "occurredAt": "2027-01-15T15:01:58.120Z",
                 "occurredAtSource": "MonotonicEstimate", "timeEvidenceStatus": "AnchoredEstimate", "isEstimated": true,
                 "timeBound": { "notBefore": "2027-01-15T14:02:10.000Z", "notAfter": "2027-01-16T01:40:00.870Z" },
                 "fingerprint": "8F3K2M9Q", "selfieRequired": true } },
    { "clientPunchId": "0193f2b1-…", "outcome": "Duplicate",
      "punch": { "punchId": "0193f2b2-…", "folio": "J-M2X7Q-4KD9P", "status": "Valid", "fingerprint": "Q2W7R1KD", "selfieRequired": false } },
    { "clientPunchId": "0193f2b8-…", "outcome": "AttemptRecorded", "reason": "InactiveEmployment", "attemptId": "0193f2b9-…" },
    { "clientPunchId": "0193f2c3-…", "outcome": "Rejected", "reason": "SignatureInvalid" },
    { "clientPunchId": "0193f2c7-…", "outcome": "RetryLater", "retryAfterSeconds": 30 }
  ],
  "nextSyncHintSeconds": 60
}
```

| `outcome` | Significado | Acción del dispositivo |
|---|---|---|
| `Accepted` | Marcaje registrado; `status` `Valid` o `UnderReview` ("en revisión", D18) | Marca `acked`, actualiza el comprobante, sube la selfie si `selfieRequired`, borra de la cola al terminar |
| `Duplicate` | Ya existía el mismo `clientPunchId` **con el mismo trabajador, dispositivo y hash de sobre**; devuelve el original | Igual que `Accepted` |
| `AttemptRecorded` | Atribuible pero no es marcaje (`InactiveEmployment`, `QrSignatureInvalid`, `DeviceRevokedBeforeCapture`, `KioskRevokedBeforeCapture`, `ChannelNotAllowed`); quedó `PunchAttempt` encadenado | Final: borra de la cola y muestra "Tu marcaje no se registró: …" |
| `Rejected` | No atribuible (`SignatureInvalid`, `UnknownDevice`, `MalformedEnvelope`, `EmployeeDeviceMismatch`) o `ClientPunchIdConflict` (RN-023: mismo `clientPunchId` con otro trabajador, dispositivo o contenido; no devuelve datos del original); va a `RejectedSubmission` | Final sin reintento automático: estado `failed`, visible al trabajador 30 días y adjunto al diagnóstico de soporte (no se borra en silencio) |
| `RetryLater` | Transitorio de ese elemento | Reintenta con *backoff*; conserva el orden |

Fallas de todo el lote: `503` + `Retry-After` (dependencia caída; nada se guardó: la transacción del lote se revierte), `429` (cuota `punch-sync`), `413 SyncBatchTooLarge`, `401` (token vencido: refrescar y reintentar).

### 4.5 Procesamiento en el servidor

1. Valida forma y tamaño; resuelve el dispositivo o kiosco.
2. **Una transacción por lote** (05 §13.4): bloquea primero, **en orden ascendente de `EmployeeId`**, las filas `integ.ChainHead` de todos los trabajadores del lote (evita *deadlocks* entre lotes de kiosco con trabajadores en común).
3. Por elemento, en orden de llegada: autenticidad (§4.3) → idempotencia → hora confiable (§4.7) → contexto (`IOrganizationQueries`, `ISchedulingQueries`) → evaluadores y detectores síncronos (05 §7.1) → decisión (RN-144) → persistencia (`Punch`, suprimibles, señales, `PunchView`, `EmployeePunchState`, ledger, outbox `PunchRecordedV1`).
4. *Commit*; los detectores asíncronos (`ImpossibleTravel`, `SharedDevice`, `QrTokenReplayed`, `KioskBurstPunches`; `PunchDuringAbsence` desde Attendance, ADR-020) corren al consumir el evento y pueden agregar `PunchSignalAdded` + `PunchStatusChanged`.

### 4.6 Reintentos, disparadores y orden

- **Disparadores:** tras cada marcaje, al volver a primer plano, al recuperar red, cada 60 s con la app abierta y pendientes; tareas en segundo plano solo como oportunidad (RF-MAR-007).
- **Backoff** exponencial con *jitter* completo de 1 s a 5 min; respeta `Retry-After`; un solo envío en curso por dispositivo.
- **Orden:** el dispositivo envía FIFO por `deviceSeq` y no envía el lote N+1 hasta resolver el N. El servidor calcula la jornada por hora confiable (RN-021), no por orden de llegada; huecos de `deviceSeq` → `SequenceGap` (`Low`).
- **Selfie:** `PUT /punches/{clientPunchId}/selfie` (siempre por la API, D33) después del `Accepted`, con reintento independiente durante la ventana offline + 7 días; si no llega, `EvidenceWatchdogJob` agrega la señal `EvidenceNotReceived` (`Medium`, catálogo canónico de 06 §3.6.1, D35).
- **Dispositivo revocado o reemplazado:** si el trabajador inicia sesión de nuevo en el mismo teléfono, la cola se envía y los marcajes capturados antes de la revocación se aceptan con `DeviceRevokedAfterCapture` (SEC-018). Un **kiosco revocado** puede pedir tokens con alcance restringido `kiosk:drain` durante 7 días, que solo permiten `/sync/punches` con capturas anteriores a la revocación (RF-ADM-016: "su cola pendiente se sincroniza aunque haya sido desactivado después"); **no** si el motivo de la revocación es `Compromised` (05 §7.4), porque un kiosco robado podría fabricar capturas con fecha anterior.

### 4.7 Relojes y hora confiable

- **Sincronización del reloj:** el cliente guarda el monotónico antes (`m0`) y después (`m1`) de `GET /time` o de cualquier lote, y fija `lastSync = {serverInstant, monotonicNs: (m0 + m1) / 2, bootId, timeToken}` (corrige RTT/2).
- **`lastSync` autenticado (revisión ola 3):** `serverInstant` viaja dentro del sobre firmado, pero lo firma el **dispositivo**; sin `timeToken`, una app manipulada podría inventar un `serverInstant` pasado y fechar hacia atrás un marcaje offline con un monotónico coherente. Por eso el servidor solo usa `MonotonicEstimate` si `timeToken` verifica para ese `deviceId` y `serverInstant`; si falta o no verifica → `DeviceClockCorrected` con `TimeUnverifiable` (el marcaje se acepta en revisión, D18). Los vectores de prueba del sobre incluyen ambos casos (TST-056).
- **Cálculo en servidor** (RN-007, 05 §6.5; auditoría V3-02): en línea → `ReceivedAt` (`ServerObserved`, `timeBound` = recepción en ambos extremos). Offline → se evalúa el **predicado único `HasUsableAnchor`** de RN-007 (`timeToken` válido para este `deviceId` y `serverInstant` **y** mismo `bootId` **y** monotónico no regresivo **y** ancla ≤ 14 días **y** `serverInstant ≤ receivedAt`). Verdadero → `lastSync.serverInstant + (monotonicNs − lastSync.monotonicNs)` (`MonotonicEstimate`, `AnchoredEstimate`, `notBefore` = ancla). Falso → `deviceWallClock − EmployeeDevice.LastClockOffsetMs` medido por el servidor en el último `GET /time` autenticado (`DeviceClockCorrected`; sin ese dato, `Unverifiable`), `UnanchoredEstimate`, `notBefore = null`, `TimeUnverifiable` con la primera condición fallida. Siempre `min(estimada, ReceivedAt)` y, si se acota, `ClockSkewExceeded`. La tabla de decisión de RN-007 es la fuente de verdad.
- **Desfase:** `|deviceWallClock − hora confiable| > Verification.clock_skew_threshold_seconds` (300) → `ClockSkewExceeded` (`Medium` offline, `Info` en línea, RN-008).
- Se guardan y exportan **todas** las horas: confiable y su fuente, del dispositivo con su desplazamiento, y de recepción.
- **Alcance probatorio (auditorías A-05 y V2-04):** la hora de un marcaje offline es una estimación, no tiempo certificado ni prueba independiente de ocurrencia (RN-007, 05 §6.5). `PunchSummary`, `PunchSubmissionResult` y `GET /punches/{id}` incluyen `occurredAtSource`, `timeEvidenceStatus` (`ServerObserved`, `AnchoredEstimate`, `UnanchoredEstimate`), `isEstimated` (true si el estado no es `ServerObserved`), `timeBound: {notBefore: Instant | null, notAfter: Instant}` (`notBefore` = ancla solo si `HasUsableAnchor`; si no, `null`; en línea, ambos = recepción) y `timeUncertaintyReason`. El detalle para RH y auditor (`GET /punches/{id}?include=claimedTime`) agrega `claimedTime`: el bloque `time` en JCS (la forma que cubre la firma) y su `claimedTimeJcsSha256` (D50). Las apps muestran "hora estimada" cuando `isEstimated = true`; ninguna respuesta presenta la ventana como hecho certificado.

### 4.8 Límites (D25)

| Parámetro | Valor | Efecto al excederlo |
|---|---|---|
| Ventana offline (`Verification.offline_max_window_hours`) | **72 h** por defecto; configurable por empresa hasta **168 h (7 días)** | Se acepta `UnderReview` con `OfflineDelayExceeded`; **nunca se descarta** |
| Ventana con llave de software (`WeakKeyStorage`) | 24 h | Igual |
| Capacidad mínima de la cola | 1,000 marcajes o 14 días (RNF-007) | La app advierte al 80 % y bloquea el cierre de sesión con pendientes |
| Lote | ≤ 50 elementos, ≤ 512 KB | `413` |
| Frecuencia | 30 lotes/min por dispositivo | `429` + `Retry-After` |
| Antigüedad de `lastSync` útil | 14 días | `TimeUnverifiable` |

### 4.9 Avisos offline

`POST /sync/notices` con `{"items":[{"kind":"LateArrival|EarlyDeparture|Absence","notice":{…},"signature":"…"}]}`; la firma (ES256 con la llave del dispositivo, como §4.3) cubre `JCS(notice)` completo, incluidos `clientNoticeId`, `workdayDate`, la hora estimada, `reasonCode` y el bloque `time` con `lastSync.timeToken`; mismo esquema de resultado (`Accepted`, `Duplicate`, `Rejected`, `RetryLater`) e idempotencia por `clientNoticeId`. La hora confiable de creación del aviso sigue §4.7 y decide `NotifiedInAdvance` (RN-065). Las demás solicitudes requieren conexión (S-09 de 02).

---

## 5. Webhooks (Fase 2) y eventos de dominio

### 5.1 Webhooks (RF-INT-005, Fase 2)

- **Suscripción:** `POST /webhook-subscriptions` (`TenantAdmin`) `{url (https), eventTypes[], description}` → `{id, secret}` (se muestra una vez; rotación con dos secretos activos 24 h). Se activa con Service Bus como transporte (05 §9.1, disparador de la Fase 2).
- **Carga mínima ("delgada"):** solo IDs, enumeraciones e instantes; **sin nombres ni detalles de jornada**. El receptor consulta la API pública con su token (coherente con D22: el destino lo elige el responsable y la API entrega el detalle con autorización).
- **Firma:** cabeceras `Jornada-Event-Id`, `Jornada-Event-Type`, `Jornada-Delivery-Attempt` y `Jornada-Signature: t=<unix>,v1=<hex(HMAC-SHA256(secret, t + "." + cuerpo))>`; el receptor rechaza si `|ahora − t| > 300 s`.
- **Reintentos:** ante no-2xx o tiempo de espera de 10 s: 1 min, 5 min, 30 min, 2 h, 6 h, 12 h y 24 h (hasta 72 h); después se desactiva la suscripción y se notifica al `TenantAdmin`. Entrega *at-least-once*, sin orden garantizado; el receptor deduplica por `Jornada-Event-Id`.
- **Eventos públicos:** `punch.recorded`, `punch.status_changed`, `workday.calculated`, `correction.resolved`, `request.decided`, `timesheet.responded`, `pay_period.closed`, `export.completed`, `employee.created`, `employee.updated`, `employee.terminated`.

```json
{ "id": "0193f3aa-…", "type": "pay_period.closed", "occurredAt": "2027-01-16T02:00:00.000Z",
  "tenantId": "…", "data": { "payPeriodId": "…", "employerId": "…", "snapshotVersion": 1, "payrollExportId": "…" } }
```

### 5.2 Eventos de integración internos (outbox, 05 §3.5)

`record` versionados en `*.Contracts/IntegrationEvents`; **solo IDs y enumeraciones** (PRV-002); todos llevan `messageId`, `tenantId`, `occurredAt`. Comandos entre módulos por mensaje se marcan *(cmd)*.

| Evento | Productor | Carga resumida | Consumidores |
|---|---|---|---|
| `PunchRecordedV1` | TimeTracking | `punchId`, `employeeId`, `type`, `occurredAt`, `status`, `channel`, `offline` | Attendance (recálculo), detectores asíncronos, Notifications, Reporting |
| `PunchStatusChangedV1` / `PunchSignalAddedV1` | TimeTracking | `punchId`, `employeeId`, `from`, `to`, `reason` / `signal`, `severity` | Attendance, Notifications |
| `PunchAttemptRecordedV1` | TimeTracking | `attemptId`, `employeeId`, `reason` | Attendance (evidencia de falta), Notifications |
| `PunchEvidenceStoredV1` | TimeTracking | `punchId`, `status` | Reporting |
| `CorrectionProposedV1` / `CorrectionRespondedV1` / `CorrectionResolvedV1` | TimeTracking | `correctionId`, `employeeId`, `workdayDate`, `status` | Attendance, Notifications |
| `OpenApprovalV1` / `CancelApprovalV1` *(cmd, puerto de ADR-020)* | TimeTracking (corrección pedida por el trabajador), Attendance (ratificación de extra, justificación), Scheduling (excepción de modalidad, viaje) | `subjectModule`, `subjectType`, `subjectId`, `subjectEmployeeId`, `subjectKind`, `requesterUserId` | Requests |
| `AddRiskSignalV1` *(cmd)* | Attendance (`PunchDuringAbsence`) | `punchId`, `signalCode`, `severity` | TimeTracking |
| `CreateRequestFromNoticeV1` *(cmd)* | Attendance (clasificación de aviso de inasistencia) | `absenceNoticeId`, `employeeId`, `absenceTypeCode`, `dates` | Requests |
| `ApprovalStepOpenedV1` / `ApprovalEscalatedV1` | Requests | `stepId`, `subjectType`, `subjectId`, `assigneeUserId`, `level` | Notifications |
| `ApprovalDecidedV1` | Requests | `stepId`, `subjectType`, `subjectId`, `decision`, `final` | Módulo dueño del sujeto, Notifications |
| `RequestSubmittedV1` / `RequestDecidedV1` | Requests | `requestId`, `type`, `employeeId`, `status`, `effectiveFrom`, `effectiveTo` | Attendance, Notifications, Reporting (Scheduling **no** los consume: sus sujetos —excepciones de modalidad y viajes— vuelven por `ApprovalDecidedV1`, ADR-020) |
| `AbsenceMaterializedV1` | Requests | `employeeId`, `dates[]`, `absenceTypeCode` | Attendance |
| `WorkdayInputsChangedV1` | Varios | `employeeId`, `workdayDate` o rango, `reason` | Attendance (`RecalcQueue`) |
| `WorkdayRecalculatedV1` | Attendance | `employeeId`, `workdayDate`, `revision`, `flags` | Reporting, Notifications; Attendance (vuelve a encolar `LinkObjectionCaseReferencesJob` de un recorrido que esperaba ese recálculo, solo como acelerador: el evento sale solo si algo cambió y puede consumirse antes de que se borre la fila de `att.RecalcQueue`, así que el reintento propio y la conciliación periódica terminan el recorrido; ADR-IMP-014 punto 7.5, cuarta resolución del dueño del 23-dic-2026) |
| `MissingPunchDetectedV1` / `UnjustifiedAbsenceDetectedV1` / `OvertimeDetectedV1` | Attendance | `employeeId`, `workdayDate`, `id`, `kind` | Notifications (la ratificación la abre Attendance con `OpenApprovalV1`) |
| `MissingPunchEscalatedV1` (D59) | Attendance | `missingPunchId`, `occurrenceId`, `employeeId`, `workdayDate`, `kind`, `detectedAt`, `recipient` (`Manager` \| `Hr`: categoría de enrutamiento, no autorización) | Notifications (aviso web; al entregar revalida que la ocurrencia siga abierta, el destinatario y su alcance con los contratos de Organization, incluidos traslados y bajas). Attendance lo publica una sola vez por ocurrencia del faltante, al vencer `missing_punch_escalation_days` × 24 h exactas desde `detectedAt` (48 h por defecto; política configurable por tenant, 03 §12.3) y tras revalidar que sigue abierto (RN-025), y nunca vuelve a publicar uno antiguo. `occurrenceId` es la clave de idempotencia del aviso: uno por tenant, ocurrencia y canal, que un traslado de fila no cambia (06 ENT-MissingPunch, ENT-MissingPunchEscalationNotice). Procesar el evento no marca el aviso como entregado: lo que no se entrega lo retoma la conciliación periódica o su recorrido de respaldo (RN-025) |
| `LateArrivalNoticeSubmittedV1` / `AbsenceNoticeSubmittedV1` | Attendance | `noticeId`, `employeeId`, `workdayDate` | Notifications |
| `TimesheetIssuedV1` / `TimesheetRespondedV1` / `TimesheetObjectionCaseOpenedV1` | Attendance | `timesheetId`, `employeeId`, `weekStart`, `response` / `objectionCaseId` | Notifications, Reporting; Attendance (`TimesheetObjectionCaseOpenedV1`: `LinkObjectionCaseReferencesJob`, ADR-IMP-014 punto 7) |
| `TimesheetObjectionCaseOriginConfirmedV1` (`PA-028-41`; el nombre es `SUPUESTO`) | Attendance | `objectionCaseId`, `operationId`, `correctionId` | Attendance (`LinkObjectionCaseReferencesJob`: propagación a los casos posteriores abiertos, ADR-IMP-014 punto 7.8) |
| `PayPeriodClosedV1` / `PayPeriodReopenedV1` | Attendance | `payPeriodId`, `employerId`, `snapshotVersion` | Reporting (exportación), Notifications |
| `EmployeeHiredV1` / `EmployeeUpdatedV1` / `EmployeeTerminatedV1` / `EmployeeTransferredV1` / `ManagerChangedV1` | Organization | `employeeId`, `effectiveDate`, campos cambiados (nombres de campo, no valores) | Todos los que proyectan; Identity (baja de membresía) |
| `PolicyChangedV1` / `ScheduleAssignmentChangedV1` | Organization / Scheduling | `policy`, `key` o `assignmentId`, `validFrom`, alcance | Attendance |
| `RegulatoryParameterSetPublishedV1` | Platform | `parameterSetId`, `validFrom` | Organization (RN-240), Attendance |
| `AgreementVersionPublishedV1` / `AgreementAcceptedV1` | Compliance | `agreementVersionId`, `employerId` / `employeeId`, `action` | Notifications, Attendance (bandera `NoAgreement`) |
| `DeviceBoundV1` / `DeviceRevokedV1` / `KioskPairedV1` / `KioskRevokedV1` / `KioskHeartbeatMissedV1` | TimeTracking / Organization | `deviceId`/`kioskId`, `employeeId`/`workSiteId` | Notifications, Identity (revocación de cliente) |
| `MembershipActivatedV1` | Identity | `userId`, `employeeId` | Organization (`Invitation`) |
| `ExportCompletedV1` | Reporting | `exportId`, `kind`, `status` | Notifications (el `PublicVerificationRecord` lo registra Reporting con el comando `RegisterPublicVerification` de `Platform.Contracts`, porque Platform no consume a Reporting, 05 §3.4) |
| `LegalHoldPlacedV1` / `LegalHoldReleasedV1` | Compliance | `legalHoldId`, `scopeType`, `scopeId` | Retención (todas las bibliotecas `IRetentionHandler`) |
| `DailyAnchorCreatedV1` / `IntegrityMismatchDetectedV1` | Integrity | `anchorDate`, `anchorSha256` / `employeeId`, `seq` | Operación (alerta P1), Reporting |
| `TenantProvisionedV1` / `TenantOffboardingStartedV1` | Platform | `tenantId`, `planCode` / `stage` | Todos (semillas, purga) |

---

## 6. Cliente TypeScript, versionado y deprecación

### 6.1 Generación (ADR-017)

- **Orval** genera `packages/api-client` desde `openapi/v1.json`: funciones `fetch` tipadas, *hooks* TanStack Query 5 y esquemas **Zod** (reutilizados por React Hook Form). CI regenera y falla si difiere del contrato versionado.
- Estructura: `src/generated/{tag}.ts` (uno por grupo `API-*`), `src/zod/{tag}.zod.ts`, `src/mutators/{web,native}.ts`, `src/index.ts`.
- **Mutators** por plataforma: `web` (cookie same-origin + `X-CSRF: 1`, redirección a `/bff/login` ante `401 Unauthenticated` y a reautenticación ante `ReauthenticationRequired`); `native` (Bearer, refresh con `device_assertion`, `X-App-Version`, `X-Device-Id`, `Idempotency-Key` automática en POST de creación y transiciones, reintento solo de métodos idempotentes).
- Errores tipados: unión discriminada por `code` generada desde el catálogo de §1.3 (`isProblem(e, "CorrectionAlreadyOpen")`).
- `packages/offline-queue` **no** usa el cliente generado para `/sync/*` ni para la firma: implementa el protocolo de §4 con los tipos generados (`PunchEnvelope`, `SyncBatchResponse`) y el JCS de `packages/device-keys`.

```ts
// orval.config.ts (extracto)
export default {
  jornada: {
    input: "../../openapi/v1.json",
    output: { mode: "tags-split", target: "src/generated", schemas: "src/generated/model", client: "react-query",
              override: { mutator: { path: "src/mutators/fetcher.ts", name: "fetcher" },
                          query: { useQuery: true, useInfinite: true, useInfiniteQueryParam: "cursor" } } },
  },
  jornadaZod: { input: "../../openapi/v1.json", output: { mode: "tags-split", target: "src/zod", client: "zod" } },
};
```

### 6.2 Versionado y deprecación

- **Ruta mayor** `/api/v1`; cambios incompatibles solo en `/api/v2` con **6 meses** de aviso (RNF-029). Compatibles en `v1`: agregar endpoints, propiedades opcionales en solicitudes, propiedades nuevas en respuestas, valores nuevos de enumeraciones **marcadas como extensibles** (`x-extensible-enum: true`; los clientes generados tratan valores desconocidos como `Unknown`).
- **Deprecación:** `deprecated: true` en el OpenAPI + cabeceras `Deprecation: @<unix>` (RFC 9745) y `Sunset: <fecha HTTP>` (RFC 8594) + enlace `Link: <…>; rel="deprecation"`; telemetría de uso por versión de app.
- **Paquete** `@jornada/api-client` con SemVer `1.x` ligado a `/v1`; la app fija la versión generada en su build.
- **Apps móviles:** soporte N-2 durante ≥ 90 días y actualización forzada con `426` (RNF-028), **excepto** `/sync/*` y `/time`, que aceptan cualquier versión para no perder marcajes.
- **Sobre de marcaje:** el campo `v` versiona el formato firmado; el servidor soporta todas las versiones publicadas (igual que `jornada-ledger/v1`).

---

## 7. Fragmento OpenAPI 3.1 de referencia (marcaje y sincronización)

Normativo para estas rutas; el `openapi/v1.json` generado debe ser equivalente (prueba de contrato).

> **Alcance de este fragmento (auditoría A-10):** solo cubre marcaje y sincronización (7 rutas). El catálogo de §3 describe las ~300 operaciones, pero **no** es un contrato ejecutable. El contrato completo es `openapi/v1.json`, generado en cada build desde el código (*code-first*, ADR-017) y versionado en el repo. Cada bloque que agrega endpoints lo actualiza, y CI lo valida con: (1) **Spectral** con un *ruleset* propio (`openapi/.spectral.yaml`: Problem Details en errores, `Idempotency-Key` en POST no idempotentes, paginación por cursor, `operationId` estable y extensiones obligatorias `x-rf`, `x-sec` y `x-roles` por operación); (2) validación OpenAPI 3.1; (3) `oasdiff breaking` contra `main`; (4) regeneración del cliente Orval sin diferencias; (5) la suite de autorización TST-050 se genera desde `x-roles` y falla si una operación no tiene prueba. Hasta que exista el repo, la cobertura de la API es **documental**.

```yaml
openapi: 3.1.0
info:
  title: Jornada API — marcaje y sincronización (fragmento normativo)
  version: 1.0.0
  description: >-
    Fragmento de referencia de 07-api.md §7. Cubre hora del servidor, registro de marcajes en línea,
    consulta de marcajes y comprobante, subida de selfie-evidencia y sincronización offline por lotes.
servers:
  - url: https://app.jornada.mx
tags:
  - name: API-System
  - name: API-Punches
  - name: API-Sync
security:
  - bearerAuth: []
  - bffCookie: []
paths:
  /api/v1/time:
    get:
      operationId: System_GetTime
      tags: [API-System]
      summary: Hora del servidor (no responde 426 por versión de app)
      security:
        - bearerAuth: []
        - bffCookie: []
        - kioskClientCredentials: [kiosk:punch]
      responses:
        '200':
          description: Instante del servidor con milisegundos.
          headers:
            Cache-Control:
              schema: { type: string, const: no-store }
          content:
            application/json:
              schema: { $ref: '#/components/schemas/ServerTime' }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '429': { $ref: '#/components/responses/RateLimited' }
  /api/v1/punches:
    post:
      operationId: Punches_Create
      tags: [API-Punches]
      summary: Registrar un marcaje en línea (app y kiosco con sobre firmado; web sin firma)
      description: >-
        Idempotente por envelope.clientPunchId. Un fallo de verificación no es error: se registra con
        status UnderReview (D18). Solo se rechaza por fallas criptográficas o de identidad.
      x-permission: Punch.Record
      x-rate-limit-policy: punch-online
      security:
        - bearerAuth: []
        - bffCookie: []
        - kioskClientCredentials: [kiosk:punch]
      parameters:
        - $ref: '#/components/parameters/AppVersion'
        - $ref: '#/components/parameters/DeviceIdHeader'
        - $ref: '#/components/parameters/Csrf'
        - name: X-Play-Integrity
          in: header
          required: false
          description: Token de Play Integrity con requestHash = SHA-256 de JCS(envelope) (señal, sin caché).
          schema: { type: string, maxLength: 8192 }
        - name: X-App-Attest-Assertion
          in: header
          required: false
          description: Assertion de App Attest (iOS) sobre SHA-256 de JCS(envelope).
          schema: { type: string, maxLength: 8192 }
      requestBody:
        required: true
        content:
          application/json:
            schema: { $ref: '#/components/schemas/PunchSubmission' }
      responses:
        '201':
          description: Marcaje registrado (Valid o UnderReview).
          headers:
            Location:
              schema: { type: string }
          content:
            application/json:
              schema: { $ref: '#/components/schemas/PunchSubmissionResult' }
        '200':
          description: Duplicado; se devuelve el marcaje original con el mismo folio.
          content:
            application/json:
              schema: { $ref: '#/components/schemas/PunchSubmissionResult' }
        '400': { $ref: '#/components/responses/ValidationFailed' }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '403': { $ref: '#/components/responses/Forbidden' }
        '409': { $ref: '#/components/responses/PunchNotRecorded' }
        '413': { $ref: '#/components/responses/PayloadTooLarge' }
        '422': { $ref: '#/components/responses/PunchRejected' }
        '426': { $ref: '#/components/responses/UpgradeRequired' }
        '429': { $ref: '#/components/responses/RateLimited' }
        '503': { $ref: '#/components/responses/ServiceUnavailable' }
  /api/v1/me/punches:
    get:
      operationId: Punches_ListMine
      tags: [API-Punches]
      summary: Historial propio de marcajes
      x-permission: Punch.ViewOwn
      x-rate-limit-policy: read
      parameters:
        - $ref: '#/components/parameters/FromInstant'
        - $ref: '#/components/parameters/ToInstant'
        - $ref: '#/components/parameters/Limit'
        - $ref: '#/components/parameters/Cursor'
        - $ref: '#/components/parameters/AppVersion'
      responses:
        '200':
          description: Página de marcajes ordenados por occurredAt descendente.
          content:
            application/json:
              schema: { $ref: '#/components/schemas/PunchPage' }
        '400': { $ref: '#/components/responses/ValidationFailed' }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '426': { $ref: '#/components/responses/UpgradeRequired' }
        '429': { $ref: '#/components/responses/RateLimited' }
  /api/v1/punches/{punchId}:
    get:
      operationId: Punches_Get
      tags: [API-Punches]
      summary: Detalle de un marcaje (valor original y vigente, estado, verificación y señales)
      x-permission: Punch.View
      x-rate-limit-policy: read
      parameters:
        - $ref: '#/components/parameters/PunchId'
      responses:
        '200':
          description: Detalle del marcaje.
          content:
            application/json:
              schema: { $ref: '#/components/schemas/PunchDetail' }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '404': { $ref: '#/components/responses/NotFound' }
  /api/v1/punches/{punchId}/receipt:
    get:
      operationId: Punches_GetReceipt
      tags: [API-Punches]
      summary: Comprobante del marcaje (RF-MAR-012)
      x-permission: Punch.ViewReceipt
      x-rate-limit-policy: read
      parameters:
        - $ref: '#/components/parameters/PunchId'
      responses:
        '200':
          description: Comprobante.
          content:
            application/json:
              schema: { $ref: '#/components/schemas/PunchReceipt' }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '404': { $ref: '#/components/responses/NotFound' }
  /api/v1/punches/{clientPunchId}/selfie:
    put:
      operationId: Punches_UploadSelfie
      tags: [API-Punches]
      summary: Subir la selfie-evidencia de un marcaje ya aceptado
      description: >-
        La API verifica tipo real y EXIF, compara el SHA-256 con selfieSha256 firmado, cifra con una CEK por
        objeto y guarda en Blob. No se emiten URL SAS para selfies (05 §7.5).
      x-permission: Punch.Record
      x-rate-limit-policy: punch-sync
      security:
        - bearerAuth: []
        - kioskClientCredentials: [kiosk:punch]
      parameters:
        - $ref: '#/components/parameters/ClientPunchId'
        - $ref: '#/components/parameters/AppVersion'
        - name: Content-Digest
          in: header
          required: true
          description: "RFC 9530, p. ej. sha-256=:X48E9qOokqqrvdts8nOJRJN3OWDUoyWxBf7kbu9DBPE=:"
          schema: { type: string, pattern: '^sha-256=:[A-Za-z0-9+/]{43}=:$' }
      requestBody:
        required: true
        content:
          image/jpeg:
            schema: { type: string, format: binary, maxLength: 2097152 }
      responses:
        '204': { description: Evidencia almacenada (o recodificada sin metadatos). }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '404': { $ref: '#/components/responses/NotFound' }
        '409': { $ref: '#/components/responses/Conflict' }
        '413': { $ref: '#/components/responses/PayloadTooLarge' }
        '415': { $ref: '#/components/responses/UnsupportedMediaType' }
        '422': { $ref: '#/components/responses/ValidationFailedUnprocessable' }
        '429': { $ref: '#/components/responses/RateLimited' }
  /api/v1/sync/punches:
    post:
      operationId: Sync_SubmitPunches
      tags: [API-Sync]
      summary: Lote FIFO de hasta 50 marcajes firmados capturados offline (nunca responde 426)
      x-permission: Punch.Record
      x-rate-limit-policy: punch-sync
      security:
        - bearerAuth: []
        - kioskClientCredentials: [kiosk:punch]
        - kioskClientCredentials: [kiosk:drain]
      parameters:
        - $ref: '#/components/parameters/AppVersion'
        - $ref: '#/components/parameters/DeviceIdHeader'
      requestBody:
        required: true
        content:
          application/json:
            schema: { $ref: '#/components/schemas/SyncBatchRequest' }
      responses:
        '200':
          description: Un resultado por elemento, en el mismo orden.
          content:
            application/json:
              schema: { $ref: '#/components/schemas/SyncBatchResponse' }
        '400': { $ref: '#/components/responses/ValidationFailed' }
        '401': { $ref: '#/components/responses/Unauthenticated' }
        '403': { $ref: '#/components/responses/Forbidden' }
        '413': { $ref: '#/components/responses/PayloadTooLarge' }
        '429': { $ref: '#/components/responses/RateLimited' }
        '503': { $ref: '#/components/responses/ServiceUnavailable' }
components:
  securitySchemes:
    bearerAuth:
      type: http
      scheme: bearer
      bearerFormat: JWT
      description: App móvil (Authorization Code + PKCE; refresh ligado al dispositivo).
    bffCookie:
      type: apiKey
      in: cookie
      name: __Host-jornada
      description: Web por BFF; los métodos no seguros exigen además la cabecera X-CSRF.
    kioskClientCredentials:
      type: oauth2
      description: Kiosco con client_credentials y private_key_jwt (RFC 7523).
      flows:
        clientCredentials:
          tokenUrl: https://id.jornada.mx/connect/token
          scopes:
            kiosk:punch: Registrar marcajes en el centro del kiosco
            kiosk:qr: Operar el QR rotativo
            kiosk:drain: Sincronizar la cola capturada antes de una revocación (7 días)
  parameters:
    AppVersion:
      name: X-App-Version
      in: header
      required: false
      description: Versión del cliente móvil o kiosco (p. ej. 1.6.0+mobile).
      schema: { type: string, maxLength: 32 }
    DeviceIdHeader:
      name: X-Device-Id
      in: header
      required: false
      schema: { $ref: '#/components/schemas/Uuid' }
    Csrf:
      name: X-CSRF
      in: header
      required: false
      description: Obligatoria con la cookie BFF en métodos no seguros.
      schema: { type: string, const: '1' }
    PunchId:
      name: punchId
      in: path
      required: true
      schema: { $ref: '#/components/schemas/Uuid' }
    ClientPunchId:
      name: clientPunchId
      in: path
      required: true
      schema: { $ref: '#/components/schemas/Uuid' }
    FromInstant:
      name: fromInstant
      in: query
      required: false
      schema: { $ref: '#/components/schemas/Instant' }
    ToInstant:
      name: toInstant
      in: query
      required: false
      schema: { $ref: '#/components/schemas/Instant' }
    Limit:
      name: limit
      in: query
      required: false
      schema: { type: integer, minimum: 1, maximum: 200, default: 50 }
    Cursor:
      name: cursor
      in: query
      required: false
      schema: { type: string, maxLength: 512 }
  responses:
    Unauthenticated:
      description: Sin sesión o token inválido (code Unauthenticated, ReauthenticationRequired o MfaRequired).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    Forbidden:
      description: Permiso insuficiente o dispositivo no vinculado (Forbidden, DeviceNotBound, KioskRevoked, TenantSuspended).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    NotFound:
      description: No existe o no es visible (incluye otro tenant).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    ValidationFailed:
      description: Forma inválida (ValidationFailed).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    ValidationFailedUnprocessable:
      description: Regla de negocio incumplida (p. ej. SelfieHashMismatch).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    Conflict:
      description: Conflicto de estado (p. ej. SelfieAlreadyStored).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    PunchNotRecorded:
      description: Intento atribuible registrado como PunchAttempt; extensiones attemptId y reason.
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/PunchNotRecordedProblem' }
    PunchRejected:
      description: Falla criptográfica o de identidad no atribuible; no se registra marcaje.
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/PunchRejectedProblem' }
    PayloadTooLarge:
      description: Excede el tamaño permitido (PayloadTooLarge o SyncBatchTooLarge).
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    UnsupportedMediaType:
      description: Tipo de contenido no permitido.
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    UpgradeRequired:
      description: Versión de app no soportada (UnsupportedAppVersion). Nunca en /sync/* ni /time.
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    RateLimited:
      description: Cuota agotada (RateLimited).
      headers:
        Retry-After:
          schema: { type: integer, minimum: 1 }
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
    ServiceUnavailable:
      description: Dependencia no disponible; nada se guardó.
      headers:
        Retry-After:
          schema: { type: integer, minimum: 1 }
      content:
        application/problem+json:
          schema: { $ref: '#/components/schemas/ProblemDetails' }
  schemas:
    Uuid:
      type: string
      format: uuid
      pattern: '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
    Instant:
      type: string
      format: date-time
      description: Instante RFC 3339 en UTC con milisegundos (sufijo Z).
      pattern: '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$'
    OffsetDateTime:
      type: string
      format: date-time
      description: Hora de pared con desplazamiento, p. ej. 2027-01-15T09:02:30.000-06:00.
    IanaTimeZone:
      type: string
      maxLength: 64
      examples: [America/Mexico_City]
    Base64UrlSha256:
      type: string
      description: SHA-256 en base64url sin relleno.
      pattern: '^[A-Za-z0-9_-]{43}$'
    PunchType:
      type: string
      enum: [ClockIn, ClockOut, BreakStart, BreakEnd]
    BreakType:
      type: string
      enum: [Meal, Rest, Personal, Lactation, UncountedTravel]
    SegmentKind:
      type: string
      enum: [Work, OrderedTravel, Waiting, Standby, ToHome]
    PunchStatus:
      type: string
      enum: [Valid, UnderReview, Invalidated]
    TrustedTimeSource:
      type: string
      enum: [ServerReceipt, MonotonicEstimate, DeviceClockCorrected, Unverifiable]
    TimeEvidenceStatus:
      type: string
      enum: [ServerObserved, AnchoredEstimate, UnanchoredEstimate]
      description: Estimación ≠ tiempo certificado (RN-007). Solo ServerObserved es hora observada por el servidor.
    TimeBound:
      type: object
      required: [notBefore, notAfter]
      description: Ventana para evaluar la plausibilidad de una hora estimada; no prueba que el evento ocurrió dentro de ella (RN-007).
      properties:
        notBefore:
          oneOf:
            - $ref: '#/components/schemas/Instant'
            - type: 'null'
          description: Ancla lastSync.serverInstant solo si HasUsableAnchor (RN-007); null si no hay ancla utilizable; en línea es igual a notAfter.
        notAfter: { $ref: '#/components/schemas/Instant' }
    StatusReasonCategory:
      type: string
      x-extensible-enum: true
      enum: [LocationNotVerified, TimeNotVerified, DeviceNotVerified, IdentityNotVerified, OutOfSequence, ManualReview]
    ServerTime:
      type: object
      required: [serverInstant, maxClockSkewSeconds, offlineMaxWindowHours]
      properties:
        serverInstant: { $ref: '#/components/schemas/Instant' }
        maxClockSkewSeconds: { type: integer, minimum: 0 }
        offlineMaxWindowHours: { type: integer, minimum: 1, maximum: 168 }
        timeToken:
          type: [string, 'null']
          maxLength: 128
          description: base64url(HMAC-SHA256(K_time, deviceId | serverInstant)); null para la web (sin dispositivo vinculado).
    PunchSubmission:
      type: object
      required: [envelope, signature]
      additionalProperties: false
      properties:
        envelope: { $ref: '#/components/schemas/PunchEnvelope' }
        signature:
          description: ECDSA P-256 SHA-256 sobre JCS(envelope), DER en base64url sin relleno; null solo en web.
          type: [string, 'null']
          pattern: '^[A-Za-z0-9_-]{80,104}$'
    PunchEnvelope:
      type: object
      description: Sobre firmado versión 1 (05 §6.2). Sin números de punto flotante.
      required: [v, clientPunchId, type, time, captureTz, evidence]
      additionalProperties: false
      properties:
        v: { type: integer, enum: [1] }
        clientPunchId: { $ref: '#/components/schemas/Uuid' }
        employeeId:
          oneOf:
            - $ref: '#/components/schemas/Uuid'
            - type: 'null'
        deviceId:
          oneOf:
            - $ref: '#/components/schemas/Uuid'
            - type: 'null'
        deviceSeq: { type: [integer, 'null'], minimum: 0, maximum: 9007199254740991 }
        type: { $ref: '#/components/schemas/PunchType' }
        breakType:
          oneOf:
            - $ref: '#/components/schemas/BreakType'
            - type: 'null'
        segmentKind:
          oneOf:
            - $ref: '#/components/schemas/SegmentKind'
            - type: 'null'
        time: { $ref: '#/components/schemas/EnvelopeTime' }
        captureTz: { $ref: '#/components/schemas/IanaTimeZone' }
        evidence: { $ref: '#/components/schemas/EnvelopeEvidence' }
        comment: { type: [string, 'null'], maxLength: 280 }
        appVersion: { type: [string, 'null'], maxLength: 32 }
    EnvelopeTime:
      type: object
      required: [deviceWallClock]
      additionalProperties: false
      properties:
        deviceWallClock: { $ref: '#/components/schemas/OffsetDateTime' }
        monotonicNs: { type: [string, 'null'], pattern: '^[0-9]{1,20}$' }
        bootId: { type: [string, 'null'], maxLength: 64 }
        lastSync:
          oneOf:
            - $ref: '#/components/schemas/LastSync'
            - type: 'null'
    LastSync:
      type: object
      required: [serverInstant, monotonicNs, bootId]
      additionalProperties: false
      properties:
        serverInstant: { $ref: '#/components/schemas/Instant' }
        monotonicNs: { type: string, pattern: '^[0-9]{1,20}$' }
        bootId: { type: string, maxLength: 64 }
        timeToken:
          type: [string, 'null']
          maxLength: 128
          description: >-
            Sello del servidor recibido en GET /time (o en la respuesta de un marcaje o lote) que autentica
            serverInstant para ese dispositivo. Sin él, o si no verifica, la hora se calcula como
            DeviceClockCorrected con la señal TimeUnverifiable (nunca se rechaza).
    EnvelopeEvidence:
      type: object
      additionalProperties: false
      properties:
        location:
          oneOf:
            - $ref: '#/components/schemas/LocationEvidence'
            - type: 'null'
        qr: { type: [string, 'null'], pattern: '^(JQR1|JEQ1)\.[A-Za-z0-9._-]{8,120}$' }
        selfieSha256:
          oneOf:
            - $ref: '#/components/schemas/Base64UrlSha256'
            - type: 'null'
        kioskIdentification:
          oneOf:
            - $ref: '#/components/schemas/KioskIdentification'
            - type: 'null'
    LocationEvidence:
      type: object
      required: [lat, lon, accuracyM, fixAt, mocked, approximate]
      additionalProperties: false
      properties:
        lat: { type: string, pattern: '^-?[0-9]{1,2}\.[0-9]{1,7}$' }
        lon: { type: string, pattern: '^-?[0-9]{1,3}\.[0-9]{1,7}$' }
        accuracyM: { type: integer, minimum: 0, maximum: 100000 }
        fixAt: { $ref: '#/components/schemas/Instant' }
        mocked: { type: boolean }
        approximate: { type: boolean }
    KioskIdentification:
      type: object
      required: [method]
      additionalProperties: false
      properties:
        method: { type: string, enum: [Pin, Card, EmployeeQr] }
        employeeNumber: { type: [string, 'null'], maxLength: 32 }
        pinCipher: { type: [string, 'null'], description: PIN cifrado RSA-OAEP hacia la llave de plataforma (base64url). }
        cardToken: { type: [string, 'null'], maxLength: 512 }
    LocalTimes:
      type: object
      required: [referenceTime, referenceTimeZone, captureTime, captureTimeZone]
      properties:
        referenceTime: { $ref: '#/components/schemas/OffsetDateTime' }
        referenceTimeZone: { $ref: '#/components/schemas/IanaTimeZone' }
        captureTime: { $ref: '#/components/schemas/OffsetDateTime' }
        captureTimeZone: { $ref: '#/components/schemas/IanaTimeZone' }
    MethodResult:
      type: object
      required: [method, result]
      properties:
        method:
          type: string
          x-extensible-enum: true
          enum: [Geofence, FreeLocation, RotatingQr, WebIp, SelfieEvidence, KioskIdentity, FaceVerification]
        result: { type: string, enum: [Pass, Fail, Indeterminate, Pending, Inside, Outside] }
    VerificationSummary:
      type: object
      required: [outcome, methods]
      properties:
        outcome: { type: string, enum: [Pass, Fail, Indeterminate, Pending] }
        methods:
          type: array
          items: { $ref: '#/components/schemas/MethodResult' }
    WorkSiteRef:
      type: object
      required: [id, name]
      properties:
        id: { $ref: '#/components/schemas/Uuid' }
        name: { type: string }
    EvidenceUpload:
      type: object
      required: [selfieRequired]
      properties:
        selfieRequired: { type: boolean }
        uploadPath: { type: [string, 'null'] }
    PunchSummary:
      type: object
      required: [punchId, clientPunchId, folio, type, occurredAt, occurredAtSource, timeEvidenceStatus, isEstimated, timeBound, local, status, verification, fingerprint]
      properties:
        punchId: { $ref: '#/components/schemas/Uuid' }
        clientPunchId: { $ref: '#/components/schemas/Uuid' }
        folio: { type: string, pattern: '^J-[0-9A-HJKMNP-TV-Z]{5}-[0-9A-HJKMNP-TV-Z]{5}$' }
        type: { $ref: '#/components/schemas/PunchType' }
        occurredAt: { $ref: '#/components/schemas/Instant' }
        occurredAtSource: { $ref: '#/components/schemas/TrustedTimeSource' }
        timeEvidenceStatus: { $ref: '#/components/schemas/TimeEvidenceStatus' }
        isEstimated: { type: boolean }
        timeBound: { $ref: '#/components/schemas/TimeBound' }
        timeUncertaintyReason: { type: [string, 'null'] }
        local: { $ref: '#/components/schemas/LocalTimes' }
        status: { $ref: '#/components/schemas/PunchStatus' }
        statusReasonCategory:
          oneOf:
            - $ref: '#/components/schemas/StatusReasonCategory'
            - type: 'null'
        verification: { $ref: '#/components/schemas/VerificationSummary' }
        workSite:
          oneOf:
            - $ref: '#/components/schemas/WorkSiteRef'
            - type: 'null'
        municipality: { type: [string, 'null'] }
        fingerprint: { type: string, pattern: '^[0-9A-Z]{8}$', description: Primeros 8 caracteres base32 de entryHash. }
        evidenceUpload: { $ref: '#/components/schemas/EvidenceUpload' }
    PunchSubmissionResult:
      type: object
      required: [outcome, serverInstant, punch]
      properties:
        outcome: { type: string, enum: [Accepted, Duplicate] }
        serverInstant: { $ref: '#/components/schemas/Instant' }
        punch: { $ref: '#/components/schemas/PunchSummary' }
    SignalView:
      type: object
      required: [category, severity]
      properties:
        code: { type: [string, 'null'], description: Solo para revisores; el trabajador ve la categoría (RN-143). }
        category: { $ref: '#/components/schemas/StatusReasonCategory' }
        severity: { type: string, enum: [Info, Low, Medium, High] }
    PunchDetail:
      allOf:
        - $ref: '#/components/schemas/PunchSummary'
        - type: object
          required: [channel, receivedAt, offline, effective, isCorrected, isDisputed, signals]
          properties:
            channel: { type: string, enum: [App, Kiosk, Web, Correction, SupervisorAssisted] }
            receivedAt: { $ref: '#/components/schemas/Instant' }
            deviceWallClock:
              oneOf:
                - $ref: '#/components/schemas/OffsetDateTime'
                - type: 'null'
            offline: { type: boolean }
            workdayDate: { type: [string, 'null'], format: date }
            effective:
              type: object
              required: [type, occurredAt]
              properties:
                type: { $ref: '#/components/schemas/PunchType' }
                occurredAt: { $ref: '#/components/schemas/Instant' }
            isCorrected: { type: boolean }
            isDisputed: { type: boolean }
            openCorrectionId:
              oneOf:
                - $ref: '#/components/schemas/Uuid'
                - type: 'null'
            signals:
              type: array
              items: { $ref: '#/components/schemas/SignalView' }
    PunchReceipt:
      type: object
      required: [folio, type, occurredAt, local, method, status, fingerprint]
      properties:
        folio: { type: string }
        type: { $ref: '#/components/schemas/PunchType' }
        occurredAt: { $ref: '#/components/schemas/Instant' }
        local: { $ref: '#/components/schemas/LocalTimes' }
        workSite:
          oneOf:
            - $ref: '#/components/schemas/WorkSiteRef'
            - type: 'null'
        municipality: { type: [string, 'null'] }
        method: { type: string, description: Texto es-MX de los métodos usados. }
        status: { $ref: '#/components/schemas/PunchStatus' }
        fingerprint: { type: string }
    PunchPage:
      type: object
      required: [items, nextCursor]
      properties:
        items:
          type: array
          items: { $ref: '#/components/schemas/PunchSummary' }
        nextCursor: { type: [string, 'null'] }
    ClientClock:
      type: object
      required: [deviceWallClock]
      properties:
        deviceWallClock: { $ref: '#/components/schemas/OffsetDateTime' }
        monotonicNs: { type: [string, 'null'], pattern: '^[0-9]{1,20}$' }
        bootId: { type: [string, 'null'], maxLength: 64 }
    SyncBatchRequest:
      type: object
      required: [batchId, deviceId, items]
      additionalProperties: false
      properties:
        batchId: { $ref: '#/components/schemas/Uuid' }
        deviceId: { $ref: '#/components/schemas/Uuid' }
        clientSentAt: { $ref: '#/components/schemas/ClientClock' }
        items:
          type: array
          minItems: 1
          maxItems: 50
          items: { $ref: '#/components/schemas/PunchSubmission' }
    SyncPunchRef:
      type: object
      required: [punchId, folio, status, fingerprint, selfieRequired]
      properties:
        punchId: { $ref: '#/components/schemas/Uuid' }
        folio: { type: string }
        status: { $ref: '#/components/schemas/PunchStatus' }
        statusReasonCategory:
          oneOf:
            - $ref: '#/components/schemas/StatusReasonCategory'
            - type: 'null'
        occurredAt: { $ref: '#/components/schemas/Instant' }
        occurredAtSource: { $ref: '#/components/schemas/TrustedTimeSource' }
        timeEvidenceStatus: { $ref: '#/components/schemas/TimeEvidenceStatus' }
        isEstimated: { type: boolean }
        timeBound: { $ref: '#/components/schemas/TimeBound' }
        fingerprint: { type: string }
        selfieRequired: { type: boolean }
    SyncItemAccepted:
      type: object
      required: [clientPunchId, outcome, punch]
      properties:
        clientPunchId: { $ref: '#/components/schemas/Uuid' }
        outcome: { type: string, enum: [Accepted, Duplicate] }
        punch: { $ref: '#/components/schemas/SyncPunchRef' }
    SyncItemAttemptRecorded:
      type: object
      required: [clientPunchId, outcome, reason, attemptId]
      properties:
        clientPunchId: { $ref: '#/components/schemas/Uuid' }
        outcome: { type: string, const: AttemptRecorded }
        reason:
          type: string
          enum: [InactiveEmployment, QrSignatureInvalid, DeviceRevokedBeforeCapture, KioskRevokedBeforeCapture, ChannelNotAllowed]
        attemptId: { $ref: '#/components/schemas/Uuid' }
    SyncItemRejected:
      type: object
      required: [clientPunchId, outcome, reason]
      properties:
        clientPunchId: { $ref: '#/components/schemas/Uuid' }
        outcome: { type: string, const: Rejected }
        reason: { type: string, enum: [SignatureInvalid, UnknownDevice, MalformedEnvelope, EmployeeDeviceMismatch, ClientPunchIdConflict] }
    SyncItemRetryLater:
      type: object
      required: [clientPunchId, outcome, retryAfterSeconds]
      properties:
        clientPunchId: { $ref: '#/components/schemas/Uuid' }
        outcome: { type: string, const: RetryLater }
        retryAfterSeconds: { type: integer, minimum: 1, maximum: 3600 }
    SyncItemResult:
      oneOf:
        - $ref: '#/components/schemas/SyncItemAccepted'
        - $ref: '#/components/schemas/SyncItemAttemptRecorded'
        - $ref: '#/components/schemas/SyncItemRejected'
        - $ref: '#/components/schemas/SyncItemRetryLater'
      discriminator:
        propertyName: outcome
        mapping:
          Accepted: '#/components/schemas/SyncItemAccepted'
          Duplicate: '#/components/schemas/SyncItemAccepted'
          AttemptRecorded: '#/components/schemas/SyncItemAttemptRecorded'
          Rejected: '#/components/schemas/SyncItemRejected'
          RetryLater: '#/components/schemas/SyncItemRetryLater'
    SyncBatchResponse:
      type: object
      required: [batchId, serverInstant, results, nextSyncHintSeconds]
      properties:
        batchId: { $ref: '#/components/schemas/Uuid' }
        serverInstant: { $ref: '#/components/schemas/Instant' }
        results:
          type: array
          maxItems: 50
          items: { $ref: '#/components/schemas/SyncItemResult' }
        nextSyncHintSeconds: { type: integer, minimum: 0 }
    ProblemDetails:
      type: object
      description: RFC 9457 con code estable del catálogo de 07 §1.3.
      required: [type, title, status, code, traceId]
      additionalProperties: true
      properties:
        type: { type: string, format: uri }
        title: { type: string }
        status: { type: integer, minimum: 400, maximum: 599 }
        detail: { type: [string, 'null'] }
        instance: { type: [string, 'null'] }
        code: { type: string }
        traceId: { type: string }
        errors:
          type: [object, 'null']
          additionalProperties:
            type: array
            items: { type: string }
    PunchNotRecordedProblem:
      allOf:
        - $ref: '#/components/schemas/ProblemDetails'
        - type: object
          required: [attemptId, reason]
          properties:
            code: { const: PunchNotRecorded }
            attemptId: { $ref: '#/components/schemas/Uuid' }
            reason: { type: string, enum: [InactiveEmployment, QrSignatureInvalid, DeviceRevokedBeforeCapture, KioskRevokedBeforeCapture, ChannelNotAllowed] }
    PunchRejectedProblem:
      allOf:
        - $ref: '#/components/schemas/ProblemDetails'
        - type: object
          required: [reason]
          properties:
            code: { const: PunchRejected }
            reason: { type: string, enum: [SignatureInvalid, UnknownDevice, MalformedEnvelope, EmployeeDeviceMismatch, ClientPunchIdConflict] }
```

Verificación aplicada a este fragmento (script de CI `tools/openapi/check_fragment.py`): todas las `$ref` resuelven, `operationId` únicos, parámetros de ruta declarados y obligatorios, `required` ⊆ `properties`, cada esquema es JSON Schema 2020-12 válido y los ejemplos de §3–§4 validan contra `PunchSubmission`, `PunchSubmissionResult`, `SyncBatchResponse`, `ServerTime` y `PunchNotRecordedProblem`. En CI se agrega la validación completa con un validador de OpenAPI 3.1.

---

## 8. Supuestos y preguntas abiertas

**Supuestos**
- `SUPUESTO S-01:` dominios `app.`, `id.` y `verify.jornada.mx` (05 A-01, *placeholder*).
- `SUPUESTO S-02:` un marcaje en línea registrado como `PunchAttempt` responde **409 `PunchNotRecorded`** (no 201) para que la app muestre de inmediato "no se registró"; en lote es el resultado `AttemptRecorded`.
- `SUPUESTO S-03:` un lote de sincronización se procesa en **una** transacción; ante una falla transitoria se revierte completo (`503` + `Retry-After`) y el dispositivo reintenta el mismo lote (idempotente).
- `SUPUESTO S-04:` los kioscos revocados conservan 7 días un token `kiosk:drain` para vaciar su cola (RF-ADM-016).
- `SUPUESTO S-05:` los límites de §1.7 son iniciales y se ajustan con las pruebas `peak-morning` y `sync-storm` de 05 §20.
- ~~`SUPUESTO S-06:` códigos de reporte provisionales~~ **Resuelto (revisión ola 3):** `reportCode` = `REP-###` de 04 (con alias legibles) y `metricCode` = `MET-###` (API-Reports y API-Metrics).
- `SUPUESTO S-07:` webhooks con carga delgada (solo IDs); el detalle se obtiene por la API pública (Fase 2).
- `SUPUESTO S-08:` los avisos encolados offline se firman con la llave del dispositivo cuando vienen de la app, para que la hora confiable de creación (RN-065) no sea falsificable.
- ~~`SUPUESTO S-09:` límites de concurrencia de importación~~ **Resuelto (resolución delegada del dueño del 12-dic-2026, PR #336):** la política `imports` de §1.7 (10 subidas por hora por tenant, 2 subidas en *streaming* a la vez por tenant, 4 por instancia y 1 validación o confirmación en curso por tenant) queda como *default* operativo inicial: los límites por tenant valen entre instancias, se revisan con medición (BLK-F1-009, con la prueba de 20 MB / 6,500 trabajadores y `punch-online` dentro de sus objetivos, 05 §20) y no se relajan sin evidencia.

**Inconsistencias detectadas y cómo se resolvieron** — *historial; todas resueltas al 13-nov-2026 (registro global en README §5). No reabrir.*
- `I-1` El encargo pide "subida de selfie con URL SAS de corta vida"; 05 §6.4/§7.5 y ADR-007 deciden subirla **por la API** (cifrado en la aplicación, verificación de EXIF y hash; sin SAS para selfies, intención de SEC-035). Se sigue 05; la SAS de ≤ 5 min se usa para adjuntos (§1.11). Las importaciones CSV también se suben por la API desde D57.
- `I-2` 05 §6.4 lista resultados `accepted/duplicate/rejected/retryLater`, pero 03 RN-144 crea `PunchAttempt` (atribuible) para empleo no vigente y otras causas: se agrega `AttemptRecorded` y se reserva `Rejected` para lo no atribuible (06 I-2).
- `I-3` La bandeja unificada (`req.ApprovalStep`) requiere que `TimeTracking` y `Scheduling` consuman `Requests.Contracts` (`OpenApprovalV1`, `ApprovalDecidedV1`). **Resuelto por ADR-020** (puerto de aprobaciones; 05 §3.4).
- `I-4` ~~La selfie que nunca llega no tiene señal~~ **Resuelto por D35:** `EvidenceNotReceived` (`Medium`) en el catálogo canónico de 06 §3.6.1.
- `I-7` (revisión ola 3) La objeción al resumen semanal ya no crea correcciones automáticas: un solo caso para RH (D29); plazos de D37.
- `I-5` 02 RF-MAR-015 CA3 permite bloquear el marcaje en un centro ajeno; D18 y RN-151 lo prohíben: la API registra `UnderReview` con `ForeignSite`.
- `I-6` D31 (mapas y fotos solo en web) se aplica con `x-clients: [web]` en las rutas de selfie, coordenadas y mapa de marcajes.

**Preguntas abiertas para el dueño del producto**
- ~~`PREGUNTA ABIERTA Q-01:` subida de la selfie por la API~~ **Resuelta por D33.**
- ~~`PREGUNTA ABIERTA Q-02:` `EvidenceNotReceived`~~ **Resuelta por D35.**
- `PREGUNTA ABIERTA Q-03:` ¿La API pública y los webhooks (Fase 2) se ofrecen solo en el plan Empresarial (02 S-01) o también como add-on del Profesional?
- `PREGUNTA ABIERTA Q-04:` ¿Cuándo se adopta `409 IdempotentRequestAlreadyApplied` (sin `Retry-After`) para una clave `Committed` sin respuesta guardada (`PROPUESTA` de §1.4; PR #54, comentario 8104185021)? Antes de emitirlo, los clientes (web, app y el cliente generado) deben admitir el código nuevo y el legado `Conflict` sin `Retry-After`, con pruebas de despliegue mixto; hasta entonces se responde el `409 Conflict` genérico. Hoy (comentario 8132409218 del PR #562): `409 Conflict` sin `Retry-After` solo para la clave `Committed` sin respuesta guardada, y `409` con `Retry-After` para la clave en curso; se mantienen el `422` del *mismatch* y el `503` de la contención transitoria. La adopción va en un PR transversal de BLK-F0-005, cuando la web, la app, el cliente generado y los demás consumidores admitan ambos códigos y el contrato, el OpenAPI y el catálogo estén versionados y probados; el cliente no repite el efecto y lee el recurso autorizado (en importaciones, `GET /imports/{id}`). Los estados internos 0/1 de 06 ENT-IdempotencyRecord (`InProgress`, con *lease*; `Committed`, marcado en la transacción del comando) se documentan en otro PR de BLK-F0-005, sin cambiar el esquema aquí.
- `PREGUNTA ABIERTA Q-05:` ¿Se adopta el **vínculo del contexto de sesión** (`PROPUESTA` de §2.1; recomendaciones técnicas del asistente autorizado por Eduardo, comentarios 8168195806 del PR #582 y 8170225241 del PR #584)? Falta decidir:
  1. El **código y su estado:** `409 SessionContextMismatch` (conflicto con la época del cliente, sin reintento) o `401` con un `WWW-Authenticate` propio, y su lugar en el catálogo de §1.3.
  2. El **nombre de la cabecera** (`X-Session-Context` provisional) y si va en todas las rutas protegidas o solo en las que leen o escriben datos de negocio.
  3. La **forma de la referencia:** opaca y firmada por el servidor, o un identificador guardado; su duración (la de la sesión del BFF; en la app, la del `refresh_token` o la de la época); y si incluye una versión del contexto de autorización.
  4. El **versionado:** qué cambios de alcance se pueden acreditar hoy y cuáles quedan para una versión de autorización que todavía no existe.
  5. La **compatibilidad:** las fases del despliegue, la duración del modo de observación, el momento de la exigencia, el tratamiento de las versiones antiguas de la app (`426`) y la convivencia con Q-04 (`409 IdempotentRequestAlreadyApplied`).
  6. La **app:** la referencia en el refresco con `device_assertion` y su relación con la cola sin conexión (`/sync`, BLK-F1-013 y BLK-F1-014). Los sobres capturados conservan su identidad de captura, y la referencia de la época que sincroniza no los reatribuye. Los avisos de `POST /sync/notices` van firmados (§4.9) y se proponen igual que los sobres: juzgados por su firma e identidad de captura, nunca rechazados por la referencia ni reatribuidos a la sesión que sincroniza. La subida de la selfie de un marcaje con sobre firmado (`PUT /punches/{clientPunchId}/selfie`) también: se juzga por el `selfieSha256` firmado y la identidad de captura del sobre, y el desajuste solo se cuenta.
  7. **Observabilidad sin datos personales:** cómo se cuentan los rechazos sin registrar la referencia.
  8. El **marcaje web sin firma** (`POST /punches`): si una referencia presente que demuestra la misma persona y el mismo tenant con una autenticación o un alcance nuevos se procesa con la identidad vigente (`SUPUESTO` de §2.1), y una referencia que falta, otra persona u otro tenant se rechaza como falla de identidad (D18, P-A1), o si se prefiere otra regla que nunca pierda el marcaje de ese instante.
  - **Recomendación técnica del asistente autorizado por Eduardo** (comentario 8172145333 del PR #585, sobre el head 96923da9; no vinculante, no es resolución del dueño, no modifica D18 ni autoriza despliegue): adoptar el vínculo con estas precisiones, ya reflejadas en §2.1:
    1. `409 SessionContextMismatch` sin `Retry-After` ni reintento automático cuando la autenticación es válida pero la referencia falta, no es válida, expiró o no corresponde; `401` con desafío solo para una autenticación no válida y `403`/`404` para la autorización real; RFC 9457, catálogo de §1.3, OpenAPI y cliente generado lo distinguen de Q-04, de la clave en curso y del `422`.
    2. `X-Session-Context` y `contextRef` como nombres propuestos, con un contrato explícito por ruta y cliente; el arranque autenticado emite la referencia con `no-store`; el logout autenticado y el cambio de tenant la exigen.
    3. Referencia opaca y autenticada, ligada a una generación de sesión y a actor, tenant y dispositivo cuando aplique: de preferencia un identificador aleatorio resuelto por el servidor si se acredita la consistencia de su estado distribuido; si no, una referencia protegida criptográficamente con separación de propósito, un anillo de llaves consistente entre instancias y validación de expiración y audiencia. Siempre se compara con la autoridad actual del servidor (descifrarla nunca basta); sin caché alterna de autorizaciones; nunca en URL, `localStorage` ni logs. Su validez sigue los límites de sesión de §2.1; una renovación legítima conserva la generación, y la rotación de llaves, una autenticación nueva, la revocación o el cambio de tenant no resucitan un contexto. Si el dueño adopta la excepción del marcaje web sin firma, la forma elegida debe permitir verificar el origen de una generación anterior durante su ventana, solo como prueba de origen y sin volver a autorizar con ella (revisión `5081305363`). TTL y minimización se definen en diseño y privacidad antes de implementar.
    4. Alcance acreditable: primero tenant, sujeto y generación; luego una versión de la autorización efectiva del servidor (asignaciones con `ScopeType`/`ScopeId`, vigencia, `ManagerAssignment`, delegación, permisos sensibles o JIT, pertenencia activa, dispositivo según la ruta). Las listas de `/me` no prueban por sí solas el alcance ni su revocación (§2.2 cachea permisos 60 s; D63). No se promete detectar todo cambio de inmediato sin una versión o invalidación fiable; la autorización del recurso se revisa en cada petición aunque el contexto coincida; si el contexto exigido no se puede acreditar, falla cerrada; un efecto admitido bajo A conserva su actor y tenant, revisando la concurrencia entre comparación, autorización, reserva y confirmación.
    5. Compatibilidad por compuertas con bandera apagada hasta un GO explícito; Q-04 independiente; `/sync/*` y `/time` nunca `426`; sin fijar duraciones ni versión mínima de la app sin evidencia.
    6. Cola firmada: exención solo de los elementos autenticados por el contrato de sobre y firma, con las verificaciones y las pruebas que lista §2.1.
    7. Observabilidad: contadores sin datos personales ni referencias (faltante, desajuste, no válida, expirada; ruta plantilla, tipo de cliente, fase y resultado) con cardinalidad acotada; nunca cookie, Bearer, cabeceras, hash de la referencia, cuerpo ni identificadores de trabajador, dispositivo o tenant; alertas por cambio de tasa y cobertura; la observación no aprueba datos reales; la bitácora de seguridad sigue su propio contrato.
    8. Marcaje web sin firma: de acuerdo con que la falta, alteración, vencimiento, otro tenant u otra persona, o la imposibilidad de verificar el origen nunca generan un marcaje para la sesión vigente; el caso limitado de la misma persona y el mismo tenant, con las condiciones de §2.1, es una decisión normativa del dueño que debe quedar separada en Q-05 antes de volverse vinculante.

  Hasta la decisión, los clientes cierran la frontera solo cuando observan el cambio (05 §8.2) y el servidor sigue siendo la autoridad de identidad y permiso.


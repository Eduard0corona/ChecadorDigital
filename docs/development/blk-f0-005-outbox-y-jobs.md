# BLK-F0-005 — Outbox, jobs y contexto de tenant en procesos de fondo

> **Estado (29-nov-2026):** el bloque va en tres PR:
> 1. El outbox transaccional, su despachador y el contexto de tenant de cada mensaje (§1–§5).
> 2. Hangfire con `TenantJobFilter` y los jobs recurrentes con zona IANA (§8).
> 3. La idempotencia por `Idempotency-Key` (`api.IdempotencyRecord`).

## 1. Qué se entregó (parte 1: outbox)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `IOutbox` | `Jornada.Application` | `Add(evento)` dentro de una transacción de la unidad de trabajo: un comando o la transacción de un consumidor. El evento se escribe en esa transacción justo antes del *commit*, así que se publica solo si se confirma (05 §9.1). Un evento que el consumidor agrega sin comando no pasa por validación ni auditoría; para eso, el consumidor envía un comando que lo agregue. Fuera de ambas, o sin tenant, lanza excepción. |
| `IIntegrationEventConsumer<T>` | ídem | El consumidor ("handler" en 05 §9.1). Recibe el evento y un `IntegrationEventContext` (id del mensaje, tenant y momento del comando). |
| `OutboxBuffer` | `Jornada.Infrastructure/Outbox` | Guarda los eventos del comando en curso. `SqlUnitOfWork` los escribe antes del *commit* y los descarta si el comando falla, para que no los herede el siguiente comando del ámbito. |
| `OutboxDbContext` + migración `InitialOutbox` | ídem | El modelo del esquema `outbox` (06 §3.12), con su historial en `outbox.__EFMigrationsHistory`. `OutboxMessage` usa un `bigint IDENTITY` agrupado con `OPTIMIZE_FOR_SEQUENTIAL_KEY`, un `MessageId` único y un índice filtrado de pendientes. `InboxMessage` tiene la clave `(MessageId, Handler)`. |
| `OutboxReader`, `InboxReader` | ídem | El SQL a mano: el *insert* del comando, la reclamación con `UPDLOCK, READPAST, ROWLOCK`, el resultado y el registro en el inbox. Llevan el sufijo `*Reader` por la regla 5 de 05 §3.4. |
| `OutboxDispatcher` | ídem | `BackgroundService` del Worker. Reclama lotes de 200 y entrega cada mensaje. Anota el resultado en la misma transacción: procesado, o un intento más con espera exponencial. A los 10 intentos el mensaje pasa a *poison*: deja de reclamarse, emite un log `Critical` y suma al contador `outbox.poison`. El sondeo es adaptativo: 200 ms con trabajo y 2 s en reposo. Métricas: `outbox.dispatched` (por `outcome`), `outbox.poison` y `outbox.lag`. |
| `IIntegrationEventTransport` + `InProcessIntegrationEventTransport` | ídem | El transporte (ADR-011). Cada consumidor corre en un ámbito de DI propio, con `TenantScope.Begin(tenant del mensaje)` y dentro de una transacción de la unidad de trabajo. Esa transacción registra primero la entrega en el inbox; si el registro ya existía, el consumidor no se invoca. Un comando que el consumidor envíe se une a esa transacción (punto 3 del contrato de `IUnitOfWork`): su efecto y el registro del inbox se confirman juntos. Si el comando falla, aunque el consumidor ignore el fallo, la entrega entera se revierte con `ConsumerCommandFailedException` y se reintenta. Un comando dentro de ese comando sigue rechazado. |
| `AddIntegrationEventConsumer<TEvent, TConsumer>`, `AddOutboxDispatcher` | ídem | Registro en DI. El Worker registra el despachador. `AddJornadaPersistence` registra `IOutbox` en los dos *hosts*. |
| `OutboxSchemaMigration` | `Jornada.DbMigrator` | Aplica las migraciones de `outbox` después de las de módulos y antes de `db/security` (06 §9.1). |
| `db/security/030_outbox.sql` | raíz | Permisos (05 §4.4). La app puede insertar y leer mensajes. El Worker solo actualiza las columnas de estado y puede insertar y leer en el inbox. Nadie borra. |

## 2. Cómo se hizo

- **El evento entra en la transacción del comando, no en una propia.** `SqlUnitOfWork` vacía el búfer después de que la acción tiene éxito y antes del *commit*. Si el vaciado falla, revierte todo.
- **Idempotencia del consumidor en su misma transacción.** El registro en el inbox y el trabajo del consumidor se confirman o se revierten juntos. Si se pierde el resultado de la primera entrega (entrega *at-least-once*), la segunda encuentra el registro y no repite el efecto.
- **Un comando del consumidor se une a su transacción.** El consumidor corre en la transacción que abre el transporte (`SqlUnitOfWork.ExecuteConsumerTransactionAsync`). Si envía un comando por `IDispatcher`, ese comando no abre otra transacción ni se rechaza: se une a la del consumidor, como describe el punto 3 del contrato de `IUnitOfWork`. Así su efecto y el registro del inbox se confirman juntos. Si el comando falla, sea con un resultado fallido o con una excepción, la transacción queda marcada *rollback-only*. La entrega entera se revierte con `ConsumerCommandFailedException` y se reintenta, aunque el consumidor haya ignorado el fallo. Fuera de un consumidor, y dentro del comando que se unió, un comando anidado sigue rechazado. Un comando del consumidor que rechaza un validador nunca llega a la unidad de trabajo, porque la validación va antes de la transacción. Por eso el `Dispatcher` avisa de todo comando fallido con `IUnitOfWork.OnCommandFailed`, y la entrega queda *rollback-only* igual.
- **La auditoría de un comando unido espera el final de la entrega.** `AuditBehavior` corre cuando el comando unido termina, pero la transacción del consumidor sigue abierta. Por eso la entrada se difiere con `IUnitOfWork.TryDeferToOuterTransaction`, un miembro con implementación por defecto que no difiere nada. Si la entrega se confirma, se escribe. Si se revierte, un éxito se descarta, porque su efecto no ocurrió, y un fallo se escribe, porque el comando sí falló (05 §13.3, SEC-045). Fuera de un consumidor nada cambia: la entrada se escribe después del *commit* del comando.
- **Contexto de tenant por mensaje (TST-051).** El despachador no tiene tenant: el esquema `outbox` está exento de RLS (06 §4.2). Cada consumidor corre en el tenant de su mensaje. La prueba lo comprueba sin el filtro de EF: lo que el consumidor ve es lo que deja pasar la RLS.
- **Migraciones con `dotnet-ef`** (herramienta local en `.config/dotnet-tools.json`). El proyecto de arranque de diseño es `tests/Jornada.IntegrationTests`, que referencia `Microsoft.EntityFrameworkCore.Design` y tiene la fábrica en `Support/DesignTimeFactories.cs`; ningún *host* lleva las herramientas de diseño. Comando para una migración nueva:
  ```bash
  dotnet tool restore
  dotnet ef migrations add <Nombre> --project src/BuildingBlocks/Jornada.Infrastructure --startup-project tests/Jornada.IntegrationTests --context OutboxDbContext --output-dir Outbox/Migrations
  ```
  El `.editorconfig` marca `src/**/Migrations/*.cs` como código generado.

## 3. Trazabilidad

| ID | Prueba(s) |
|---|---|
| Terminado cuando: un comando con *rollback* no deja mensaje | `A_command_that_rolls_back_leaves_no_message_and_one_that_commits_leaves_one_stamped_with_its_tenant`, `A_failed_command_leaves_nothing_for_the_next_command_of_the_same_scope` |
| Terminado cuando: doble entrega sin efecto doble | `A_message_delivered_twice_reaches_its_consumer_once_and_its_effect_happens_once`, `A_command_sent_by_a_consumer_joins_its_transaction_so_its_effect_and_the_inbox_record_commit_together` |
| Contrato de `IUnitOfWork`, punto 3 (comando de un consumidor) | `A_failed_command_of_a_consumer_rolls_the_whole_delivery_back_even_if_the_consumer_ignores_the_failure` (resultado fallido y excepción capturada), `A_command_sent_from_inside_the_command_of_a_consumer_is_still_refused` |
| 05 §13.3, SEC-045 (auditoría de un comando unido) | `A_consumer_that_fails_after_its_command_succeeded_rolls_both_back_and_no_audit_entry_says_the_command_happened`, las aserciones de auditoría de las pruebas anteriores y, en `AuditTests`, `With_a_unit_of_work_that_defers_the_entry_of_a_joined_command_waits_for_the_outer_end_and_a_success_rolled_back_is_dropped` |
| Contrato de `IUnitOfWork`, punto 3 (comando del consumidor rechazado por un validador) | `A_failed_command_of_a_consumer_rolls_the_whole_delivery_back_even_if_the_consumer_ignores_the_failure(mode: Invalid)`; en `FailedCommandReportTests`, `A_command_rejected_by_a_validator_failed_by_its_handler_or_that_throws_is_reported_and_a_successful_one_is_not` |
| 05 §9.1 (despliegue con un consumidor nuevo de un evento existente; `SUPUESTO`) | `A_worker_delivers_only_to_the_consumers_it_knows_so_a_consumer_added_to_an_existing_event_needs_a_deployment_without_overlap` |
| 06 §1 (instantes `datetime2(3)` con el reloj de la app) | `Every_instant_of_the_outbox_is_datetime2_3`, `The_claim_and_the_retry_delay_follow_the_clock_of_the_app_not_the_one_of_the_server` |
| Contrato de `IUnitOfWork`, punto 3 (comando del consumidor que no se puede resolver o con el token cancelado) | `A_failed_command_of_a_consumer_rolls_the_whole_delivery_back_even_if_the_consumer_ignores_the_failure(mode: Unresolvable)`; en `FailedCommandReportTests`, `A_command_whose_handler_cannot_be_resolved_or_whose_token_is_cancelled_is_reported_too` |
| Contrato de `IOutbox` (en la transacción de un consumidor) | `An_event_a_consumer_adds_without_a_command_is_written_when_its_delivery_commits_and_discarded_when_it_rolls_back` |
| TST-051 (SEC-002), parte de outbox | `SEC_002_a_message_runs_its_consumer_inside_its_tenant_and_the_consumer_sees_only_the_rows_of_that_tenant` |
| 05 §9.1 (`UPDLOCK, READPAST`, varias instancias) | `Two_dispatchers_in_parallel_process_every_message_exactly_once`. Un contador en el transporte ve las reclamaciones dobles que el inbox ocultaría |
| 05 §9.1 (reintentos, *poison*) | `A_message_whose_consumer_keeps_failing_is_retried_with_a_delay_and_becomes_poison_after_the_maximum_attempts`, `A_failed_attempt_waits_before_the_next_one_and_a_message_no_consumer_knows_is_retried_not_dropped` |
| 05 §4.4 (permisos de `outbox`) | `SEC_004_the_application_writes_messages_the_worker_updates_their_state_and_records_deliveries_and_nobody_deletes` |

**Mutaciones:** treinta y uno, todas detectadas:
- sin descartar el búfer;
- sin vaciado antes del *commit*;
- sin inbox;
- sin `TenantScope` por mensaje;
- sin `UPDLOCK`;
- sin límite de intentos;
- sin espera entre intentos;
- `LastError` con el mensaje de la excepción;
- un tipo desconocido marcado como procesado;
- el Worker sin `UPDATE` de estado;
- la app con `UPDATE` completo;
- el transporte con la transacción de un comando (rechaza el comando del consumidor);
- un comando fallido del consumidor sin marcar *rollback-only*, una vez por resultado fallido y otra por excepción;
- el *commit* pese a *rollback-only*;
- un comando dentro del comando unido;
- el `GRANT` del Worker sin `AvailableAtUtc`;
- el Worker con `DELETE` o con `UPDATE` sobre el inbox;
- la unidad de trabajo que nunca difiere la auditoría;
- la auditoría que escribe un éxito revertido;
- la auditoría que descarta un fallo revertido;
- lo diferido sin correr tras el *commit*;
- lo diferido sin correr tras una excepción;
- el `Dispatcher` sin avisar de un resultado fallido, o de una excepción;
- la unidad de trabajo que ignora el aviso;
- el pipeline arrancado fuera del `try` del aviso (excepciones síncronas);
- la reclamación con el reloj del servidor;
- la espera con el reloj del servidor;
- una columna de instante sin `datetime2(3)`.

La de `UPDLOCK` solo se detecta contando las entregas en el transporte, porque el inbox protege al consumidor.

## 4. Dependencias nuevas

| Paquete | Versión | Licencia | Para qué |
|---|---|---|---|
| `Microsoft.EntityFrameworkCore.Design` (`PrivateAssets=all`) | 10.0.15 | MIT | Solo `Jornada.IntegrationTests`, como proyecto de arranque de `dotnet-ef`. Sus transitivas, también MIT: `Humanizer.Core`, `Microsoft.Build.Framework`, `Microsoft.CodeAnalysis.*`, `Microsoft.Extensions.DependencyModel`, `Microsoft.VisualStudio.SolutionPersistence`, `Mono.TextTemplating`, `Newtonsoft.Json` y `System.Composition.*` |
| `dotnet-ef` (herramienta local) | 10.0.15 | MIT | Generar las migraciones |

## 5. `SUPUESTO:` principales

- **Agregar un consumidor a un evento que ya existe se despliega sin traslape de Workers**: los N-1 se detienen antes de que arranquen los N, y los mensajes esperan en el outbox mientras tanto. La alternativa es que la versión nueva publique un evento `…V2` que solo ella consume. Un Worker entrega a los consumidores que él registra y después marca el mensaje como procesado, así que un consumidor nuevo perdería lo que un Worker viejo procesó durante el traslape. Un tipo de evento nuevo no lo necesita: un Worker viejo reintenta el tipo que no conoce. Es una regla para el despliegue del Worker (BLK-F0-008).
- **Los instantes del outbox son `datetime2(3)` y salen del reloj de la app** (`TimeProvider`, 06 §1): la reclamación, la espera entre intentos y las marcas de procesado y de inbox ya no usan `SYSUTCDATETIME()`. La migración `OutboxInstantPrecision` corrige la precisión de `InitialOutbox`, y quita y recrea el índice filtrado de pendientes, porque SQL Server no deja alterar columnas de las que depende un índice.
- **`PayloadJson` es `nvarchar(max)` con `CHECK (ISJSON(...) = 1)`**, no el tipo `json` de 06 §3.12: SQL Server 2022, el motor local y el de las pruebas, no tiene ese tipo. Pasar a `json` en Azure SQL es una migración posterior.
- **Un mensaje de un tipo que el Worker no conoce se reintenta, no se marca procesado.** Durante un despliegue gradual, un Worker viejo puede leer el evento de una versión nueva; a los 10 intentos pasa a *poison* con alerta. Por eso todo evento publicado debe tener al menos un consumidor registrado o estar declarado sin consumidor (ADR-IMP-008, §10).
- **Espera entre intentos:** empieza en 1 s y se duplica en cada intento, con un tope de 5 min. 05 §9.1 dice «*backoff*» sin fijar los valores.
- **El *poison* es el mensaje con `Attempts >= 10` y sin procesar.** Así no hace falta una columna nueva en 06 §3.12.
- **`LastError` guarda solo el tipo de la excepción**, nunca su mensaje, que podría traer datos personales (PRV-002).
- **Los logs del despachador solo llevan el número de intento y la excepción** (regla R8: ni `Guid` ni cadenas). La excepción pasa por la redacción de `ServiceDefaults`.
- **El nombre del evento en la tabla es el nombre de su *record*** (`PunchRecordedV1`). Dos *records* con el mismo nombre fallan al registrar a su consumidor.

## 6. Pendiente

- La tercera parte (`Idempotency-Key`) está en §9.
- La purga horaria de `api.IdempotencyRecord` y la de `outbox` a los 7 días (06 §7) llegan con el bloque de retención. Mientras tanto, una clave vencida se reemplaza al reusarse.
- `UserId` de `api.IdempotencyRecord` toma el claim `sub` cuando BLK-F0-006 valide el token; mientras no haya autenticación, queda nulo.

## 7. Rollback

Revertir el *squash*. En una base ya migrada quedan el esquema `outbox` vacío y sus permisos, que no estorban. Se pueden quitar con `DROP TABLE outbox.InboxMessage, outbox.OutboxMessage, outbox.__EFMigrationsHistory; DROP SCHEMA outbox;`.

## 8. Segunda parte: Hangfire (05 §9.2, ADR-012)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `AddJornadaJobs`, `AddJornadaJobServer` | `Jornada.Infrastructure` | Registran Hangfire 1.8.25 con almacenamiento SQL Server en el esquema `hangfire`. Las conexiones salen de `Microsoft.Data.SqlClient` con la cadena de la aplicación, y se usan los valores recomendados para SQL Server 2016+. El Worker usa `AddJornadaJobServer`, con las colas de 05 §9.2. `Hangfire.SqlServer` no da prioridad entre colas: las toma en orden alfanumérico e ignora el orden del arreglo. El aislamiento entre colas se hará con servidores o con un `WorkerCount` por cola (ADR-012 §2) cuando lleguen los jobs de negocio. Cada job corre en su propio ámbito de DI (activador de Hangfire.NetCore). |
| `TenantJobFilter` | `Jornada.Infrastructure/Jobs` | Antes de correr el job busca su argumento `TenantId` y abre `TenantScope`, con lo que la conexión y la RLS quedan en ese tenant. Lo cierra al terminar. Sin `TenantId` y sin `[PlatformJob]`, el job falla con `JobWithoutTenantException` sin correr su cuerpo y sin reintentos: el `AutomaticRetry` global excluye esa excepción. |
| `[PlatformJob]` | ídem | El único tipo de job que corre sin tenant (ADR-012 punto 3): enumera tenants y encola un job por cada uno. |
| `StronglyTypedIdNewtonsoftConverter` | ídem | Hangfire guarda los argumentos con Newtonsoft.Json. El convertidor guarda los IDs fuertes como texto UUID, igual que `StronglyTypedIdJsonConverter` en System.Text.Json. |
| `JornadaRecurringJobs.AddOrUpdateInZone` | ídem | Registra un job recurrente con una zona IANA validada contra el tzdb de NodaTime (05 §12). Un id de Windows o una errata fallan al registrar. |
| `JornadaQueues` | ídem | `critical`, `default`, `recalc`, `notifications`, `exports`, `maintenance`. |
| `HangfireSchemaMigration` | `Jornada.DbMigrator` | Instala o actualiza el almacenamiento con `SqlServerObjectsInstaller` antes de `db/security`. Los *hosts* corren con `PrepareSchemaIfNecessary = false` porque sus identidades no tienen DDL (SEC-004). |
| `db/security/040_hangfire.sql` | raíz | `SELECT, INSERT, UPDATE, DELETE` sobre el esquema `hangfire` solo para `jornada_worker_role` (05 §4.4). |

**Trazabilidad:**

| ID | Prueba(s) |
|---|---|
| TST-051 (SEC-002), parte de jobs | `SEC_002_a_job_runs_inside_the_tenant_of_its_argument_and_sees_only_the_rows_of_that_tenant` (sin el filtro de EF) |
| Terminado cuando: un job sin `TenantId` falla | `A_job_without_a_tenant_argument_fails_before_running_and_is_not_retried` |
| ADR-012 punto 3 (jobs de plataforma) | `A_platform_job_runs_without_a_tenant` |
| ADR-012 punto 4 (recurrentes con zona IANA) | `A_recurring_job_keeps_its_iana_zone_and_queue_and_a_zone_that_is_not_iana_is_refused` |
| 05 §4.4, SEC-004 (permisos de `hangfire`) | `SEC_004_only_the_worker_role_touches_the_hangfire_schema` |

**Mutaciones:** siete, todas detectadas:
- el filtro sin `TenantScope`;
- el filtro que deja pasar un job sin tenant;
- el filtro que ignora `[PlatformJob]`;
- reintentos de un job sin tenant;
- sin convertidor de IDs;
- la zona sin validar;
- el Worker sin permisos en `hangfire`.

**Dependencias nuevas:**

| Paquete | Versión | Licencia | Para qué |
|---|---|---|---|
| `Hangfire.Core`, `Hangfire.SqlServer`, `Hangfire.NetCore` | 1.8.25 | LGPL-3.0, con doble licencia comercial (`LICENSE.md`) | Jobs del Worker (ADR-012). Fila «Con condición» de 05 §3.4.1: solo en el servidor, sin modificar y sin distribuir. Llegan a los *hosts* por `Jornada.Infrastructure`, y no entran nunca en la app móvil, el kiosco ni el *bundle* web |
| `Newtonsoft.Json` (pin transitivo) | 13.0.4 | MIT | `Hangfire.Core` pide ≥ 11.0.1, que tiene una vulnerabilidad alta (GHSA-5crp-9r3c-p9vr, NU1903) |

**`SUPUESTO:`**
- **`GRANT` a nivel de esquema en `hangfire`.** El almacenamiento de Hangfire es una caja negra de infraestructura con sus propias tablas. La regla «nunca a nivel de esquema» de 06 §5.1 es para las tablas de negocio.
- **La API no encola jobs todavía**, así que no tiene permisos en `hangfire`. El *dashboard* `/ops/jobs` llega en F3 (10 §BLK-F0-005, riesgos).
- **La cola de un job recurrente va en el job**, con el argumento `queue` de Hangfire 1.8. `RecurringJobOptions.QueueName` está obsoleto.

## 9. Tercera parte: `Idempotency-Key` (07 §1.4, 05 §14 punto 3)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `api.IdempotencyRecord`, `ApiDbContext` y la migración `InitialApi` | `Jornada.Infrastructure/Idempotency` | La tabla de 06 §3.12 en el esquema `api`, con RLS: es clase `Mutable` en `table-classes.json`. Sus instantes son `datetime2(3)` por la convención de `TenantDbContext` (06 §1), que vale para todos los módulos. Tiene la PK `(TenantId, IdempotencyKey)`, `RequestHash binary(32)`, la respuesta comprimida con GZIP (el formato de `COMPRESS`) y un índice por `ExpiresAtUtc` para la purga. |
| `SqlIdempotencyStore` | ídem | `BeginAsync` guarda la clave nueva como «en curso» en su propia transacción, antes de que corra la solicitud. Una solicitud concurrente con la misma clave la encuentra, o choca con la PK, y recibe 409. Con la misma clave y el mismo hash devuelve la respuesta guardada; con otro hash, 422. `CompleteAsync` guarda el estado, las cabeceras de contrato (`Content-Type`, `Location`, `ETag`, `Last-Modified` y `Retry-After`) y el cuerpo. Una respuesta de error (4xx) de una solicitud sin ningún comando confirmado no se guarda, porque no hubo efecto: puede ser un límite de tasa, un permiso o una validación. El reintento corre otra vez en lugar de repetir 24 h un rechazo que quizá ya no aplica. `AbandonAsync` olvida una clave cuyo comando no se confirmó. |
| `IdempotencyCommitParticipant` (un `ICommitParticipant` de `SqlUnitOfWork`) | ídem y `Persistence` | En la transacción de cada comando de la solicitud, justo antes del *commit*, marca el registro como `Committed`. Así, una solicitud que falla después del *commit* conserva su clave: el reintento recibe 409 y nunca repite el efecto. Una clave «en curso» que lleva 5 min sin *commit* es de una solicitud que murió (una caída del proceso), y un reintento la retoma. Cada solicitud conoce la identidad de su registro (`CreatedAtUtc`): si sigue viva cuando un reintento ya retomó la clave, su marca no encuentra su registro, lanza `IdempotencyKeyLostException` y el comando se revierte. `CompleteAsync` y `AbandonAsync` tampoco tocan el registro del reintento. |
| `ApiSchemaMigration` | `Jornada.DbMigrator` | Aplica las migraciones de `api` (orden 905), entre las de `outbox` y `hangfire` y antes de `db/security` (06 §9.1). |
| `IdempotencyKeyMiddleware`, `RequireIdempotencyKey()` y `AcceptIdempotencyKey()` | `Jornada.Api/Idempotency` | El *middleware* solo actúa en los POST de endpoints con `IdempotencyKeyMetadata`, y solo para ellos resuelve el store. Respuestas: <ul><li>sin cabecera en un POST que la exige, 428 `IdempotencyKeyRequired`;</li><li>una cabecera que no es UUID, 400 `ValidationFailed` con el error en el campo `Idempotency-Key`;</li><li>la misma clave en curso, 409 `Conflict` con `Retry-After`;</li><li>la misma clave cuyo comando se confirmó pero cuya respuesta no se guardó (una caída, o un fallo después del *commit*), 409 `Conflict` **sin** `Retry-After` y con un detalle que manda a consultar el recurso: el efecto ya ocurrió y la respuesta no va a volver;</li><li>la repetición lleva `Idempotent-Replayed: true`.</li></ul>Un 5xx o una excepción llaman a `AbandonAsync`. |
| `CanonicalRequestHash` | ídem | SHA-256 del método, la ruta y el cuerpo. Un cuerpo JSON se canoniza antes: ordena los miembros de cada objeto por nombre y quita los espacios. El orden de los arreglos se respeta, porque es contenido. Cualquier otro cuerpo se usa tal cual. |
| `IdempotencyKeyOperationTransformer` | `Jornada.Api/OpenApi` | Declara en OpenAPI la cabecera (UUID, obligatoria u opcional) y sus respuestas: 409 y 422 siempre, y 428 si es obligatoria. Spectral lo revisará (07 §5) cuando se active con el primer endpoint; hoy no corre en CI. |
| `ProblemCodes.IdempotencyKeyReused`, `ProblemCodes.IdempotencyKeyRequired` | `Jornada.Api/Problems` | Los dos códigos de 07 §1.3. |

**Trazabilidad:**

| ID | Prueba(s) |
|---|---|
| Terminado cuando: misma `Idempotency-Key` con cuerpo distinto → 422 | `The_same_key_with_another_body_or_on_another_endpoint_is_refused_with_422` (HTTP), `The_same_key_with_another_body_is_a_mismatch_and_with_the_same_body_while_running_is_in_progress` (SQL) |
| 07 §1.4 (repetición con `Idempotent-Replayed`, un solo efecto) | `The_same_key_and_body_repeat_the_first_response_with_the_replay_header_and_a_single_effect`, `The_same_json_with_other_member_order_and_spacing_is_the_same_request`, `A_new_key_starts_and_after_its_response_the_same_key_and_body_replay_that_response` |
| 07 §1.3 (428, 400, 409) | `A_post_that_creates_a_resource_without_the_header_is_refused_with_428`, `A_key_that_is_not_a_uuid_is_a_validation_error_on_the_header`, `The_same_key_while_the_first_request_runs_is_a_409_and_the_endpoint_runs_once` |
| 07 §1.4 (transiciones: recomendada; solo POST) | `A_transition_action_accepts_a_request_without_the_header_and_an_endpoint_without_the_metadata_ignores_it`, `Only_a_post_takes_the_key_a_put_goes_by_If_Match` |
| Fallos sin efecto doble | `A_server_error_forgets_the_key_so_the_retry_runs_and_is_then_replayed`, `An_exception_forgets_the_key_so_the_retry_runs`, `A_request_that_fails_after_its_command_committed_keeps_its_key_so_a_retry_never_repeats_the_effect`, `A_request_whose_command_failed_forgets_its_key_so_the_retry_runs`, `A_key_in_progress_past_its_lease_is_taken_over_and_a_committed_one_is_not`, `An_abandoned_key_and_an_expired_key_start_again`, `A_request_with_two_commands_marks_its_key_and_both_commit` |
| Efecto aplicado sin respuesta guardada | `A_request_that_failed_after_its_commit_is_never_run_again_and_its_retry_is_told_to_read_the_resource`, `A_request_that_fails_after_its_command_committed_keeps_its_key_so_a_retry_never_repeats_the_effect` |
| La clave es del sujeto (SEC-002) | `Another_user_of_the_tenant_with_the_same_key_gets_422_and_never_the_response_of_the_first`, `The_key_of_one_user_is_never_replayed_nor_taken_over_for_another_user_of_the_tenant` |
| TST-049 completo en `api.IdempotencyRecord` (lectura, sin sesión, 33504) | `TenantIsolationTests` (la tabla entra en la lista de control y en la prueba de 33504) |
| Errores sin efecto y cabeceras de contrato (07 §1.4, §1.6, §1.7) | `A_rate_limited_response_forgets_the_key_so_the_retry_after_its_delay_runs`, `A_replay_carries_the_headers_of_the_contract_of_the_original_response`, `An_error_response_without_a_committed_command_is_forgotten_and_one_after_a_commit_is_stored` |
| Una sola vez por clave aunque la solicitud pierda su plazo | `A_request_that_outlives_its_lease_cannot_commit_its_command_over_the_retry_that_took_its_key`, `A_request_that_outlives_its_lease_neither_abandons_nor_overwrites_the_record_of_the_retry` |
| TST-049 (SEC-002) sobre `api.IdempotencyRecord` | `SEC_002_the_same_key_in_another_tenant_is_another_record_and_never_replays_the_response_of_the_first`, `Each_tenant_has_its_own_keys` |
| 07 §5 (OpenAPI) | `IdempotencyOpenApiTests` (3 pruebas) |

**Mutaciones:** treinta y siete, todas detectadas, y una equivalente. En el *middleware*:
- sin 428;
- hash de los bytes crudos;
- sin la ruta en el hash;
- un 5xx guardado;
- sin abandonar ante una excepción;
- sin la cabecera de repetición;
- arreglos ordenados;
- «en curso» que corre la solicitud;
- sin `Location` guardada;
- también en métodos que no son POST;

y en el store:
- el participante sin registrar;
- `AbandonAsync` que borra una clave confirmada;
- sin retomar una clave vencida su plazo;
- retomar también una confirmada;
- el participante después del *commit*;
- la clave sin anotar en la solicitud;
- la marca sin comprobar la identidad del registro;
- la marca sin comprobar que afectó una fila;
- la marca que exige «en curso» (el segundo comando de una solicitud);
- `AbandonAsync` sin comprobar la identidad;
- `CompleteAsync` sin comprobar la identidad;
- OpenAPI sin el 409;
- un error sin *commit* guardado;
- un error después de un *commit* olvidado;
- la repetición sin `ETag`;
- la repetición sin `Last-Modified`;
- OpenAPI sin `Idempotent-Replayed`;
- OpenAPI sin el 400;
- una clave confirmada sin respuesta tratada como «en curso»;
- ese caso con `Retry-After`;
- «en curso» sin `Retry-After`;
- el store sin comprobar el sujeto;
- el store sin guardar el sujeto;
- otro sujeto que retoma una clave vencida;
- el *middleware* sin sujeto;
- `CompleteAsync` y `AbandonAsync` con otra identidad.

La equivalente es la identidad sin truncar a milisegundos. EF tipa el parámetro como `datetime2(3)`, igual que la columna, así que el valor se redondea igual al insertarlo y al compararlo. El truncado se queda porque hace explícito que la identidad es exactamente lo que guarda la base.

**`SUPUESTO:`**
- **Una respuesta de error sin ningún comando confirmado no se guarda.** No tuvo efecto, así que repetirla no protege nada y bloquearía el reintento (un 429, un 403). La «respuesta original» de 07 §1.4 se guarda para lo que tuvo efecto o respondió con éxito.
- **Una clave confirmada sin respuesta guardada → 409 `Conflict` sin `Retry-After`.** El catálogo de 07 §1.3 no tiene un código para «ya se aplicó y su respuesta no se conservó»; `PREGUNTA ABIERTA` para el dueño (abajo). La ausencia de `Retry-After` y el detalle la distinguen de una clave en curso.
- **La clave es del tenant y del sujeto autenticado** (el claim `sub` del token validado; `UserId` de 06 §3.12). Si el `sub` no es un UUID, por ejemplo el `client_id` de *client credentials*, el sujeto es un UUID estable derivado de él (SHA-256 con prefijo de dominio), así que nunca cae en «sin sujeto». Un principal autenticado sin sujeto recibe 403 `Forbidden`, en lugar de compartir sus claves. La misma clave de otro usuario del tenant es 422 `IdempotencyKeyReused`: nunca recibe una respuesta generada para otro, ni se salta la autorización del endpoint. Tampoco puede retomar una clave en curso cuyo plazo venció.
- **En curso → 409 `Conflict`** con `Retry-After: 1`, un código que ya está en el catálogo. 07 §1.4 no dice qué responder a una segunda solicitud con la misma clave mientras la primera corre.
- **El método y la ruta entran en el hash.** Una clave reusada en otro endpoint con el mismo cuerpo es 422, no una repetición.
- **Plazo de 5 min para una clave en curso sin *commit*.** Queda muy por encima de la solicitud más larga de la API, porque el trabajo largo es asíncrono (202 + job).
- **Sin tenant, el *middleware* no busca la clave**: una solicitud sin tenant no está autenticada y su autorización la rechaza. El *middleware* va después de la resolución del tenant, que llega en BLK-F0-006.
- **Los estados 0 (en curso) y 1 (confirmado) viven en la columna `Status`**, que fuera de esos dos valores guarda el código HTTP (06 §3.12). Así no hace falta una columna nueva.

**Cambios a docs propuestos:**
- **07 §1.4** debería decir qué se responde a una clave en curso (aquí, 409 `Conflict` con `Retry-After`) y que el método y la ruta entran en el hash.
- **07 §1.3** podría agregar un código propio para una clave ya aplicada cuya respuesta no se conservó, por ejemplo `IdempotentRequestAlreadyApplied` (409). Es la `PREGUNTA ABIERTA` de esta parte.
- **06 §3.12** debería documentar los valores 0 y 1 de `Status`.

**Rollback:** revertir el *squash* y, en una base ya migrada, borrar el esquema `api` **antes** de correr el DbMigrator de la versión revertida. Ese paso es obligatorio. La versión revertida ya no clasifica `api.IdempotencyRecord` en `table-classes.json`, y `api` no es un esquema exento, así que la compuerta de clasificación (06 §5.1) lanzaría `SecurityGateException` y detendría el despliegue. La política `Security.TenantIsolation` tiene `SCHEMABINDING`, así que primero se quitan los predicados de la tabla. Todo va en una transacción:

```sql
BEGIN TRANSACTION;
ALTER SECURITY POLICY Security.TenantIsolation
    DROP FILTER PREDICATE ON api.IdempotencyRecord,
    DROP BLOCK PREDICATE ON api.IdempotencyRecord AFTER INSERT,
    DROP BLOCK PREDICATE ON api.IdempotencyRecord AFTER UPDATE,
    DROP BLOCK PREDICATE ON api.IdempotencyRecord BEFORE UPDATE;
DROP TABLE api.IdempotencyRecord, api.__EFMigrationsHistory;
DROP SCHEMA api;
COMMIT;
```

El script se probó contra SQL Server 2022, con otras tablas en la política y con `api.IdempotencyRecord` como única tabla. Las claves que se pierden son de las últimas 24 h: tras el rollback, un reintento con la misma clave vuelve a ejecutar la operación.

## 10. Eventos publicados sin consumidor (ADR-IMP-008)

> **Estado (8-dic-2026):** cambio posterior al bloque, a raíz de la `PREGUNTA ABIERTA` Q12 de BLK-F1-006 y de `AgreementAcceptedV1` (BLK-F1-020, parte 20f-1). El dueño eligió el registro explícito entre tres opciones.

**Problema.** Nueve tipos que el código escribe en el outbox no tenían consumidor en el *worker*: sus consumidores de 07 §5.2 (Notifications, Reporting, Attendance) llegan en bloques posteriores. El transporte los trataba como eventos de una versión nueva, así que cada mensaje agotaba sus 10 intentos y quedaba como *poison*, con alerta falsa. `CorrectionResolvedV1` lo mostraba (primer commit del PR).

| Pieza | Dónde | Qué hace |
|---|---|---|
| `AddIntegrationEventWithoutConsumer<TEvent>` | `OutboxServiceCollectionExtensions` | El módulo productor declara un evento que publica y que ningún módulo de esta versión consume todavía. |
| `IntegrationEventRegistry.DeclareWithoutConsumer` | `Jornada.Infrastructure/Outbox` | El tipo declarado queda conocido (mismo control de nombre único que un consumidor) y sin *handlers*. |
| `InProcessIntegrationEventTransport` | ídem | Un tipo conocido sin *handlers* no se entrega: el despachador lo marca como procesado al primer despacho, sin ámbito de DI, sin transacción, sin fila en el inbox y sin leer la carga. Un tipo desconocido sigue lanzando `UnknownIntegrationEventException` y se reintenta hasta volverse *poison*. |
| Declaraciones | `Add{X}Module` de TimeTracking (6), Attendance, Organization y Scheduling | Cada una con los consumidores previstos de 07 §5.2. El bloque del primer consumidor quita su línea. |
| `WorkerIntegrationEventsTests`, `PublishedIntegrationEvents` | `tests/Jornada.Api.Tests` | Todo tipo que el código de los *hosts* pasa a `IOutbox.Add<T>` (tabla `MethodSpec` de cada ensamblado `Jornada.*` que cargan los tres *hosts*) y todo nombre de evento de un script de `db/` que nombra `outbox.OutboxMessage`, en cualquier forma, debe estar consumido por el *worker* real (`WorkerHost.CreateBuilder`) o declarado. Una declaración con consumidor o sin productor falla. Una llamada con argumento genérico o con un tipo no `sealed` falla, porque no se puede atribuir a un evento. |

**Trazabilidad:**

| ID | Prueba(s) |
|---|---|
| ADR-IMP-008 (declarado: procesado sin ámbito, sin transacción, sin inbox y sin leer la carga) | `OutboxTests.An_event_a_module_publishes_without_consumer_is_marked_processed_at_the_first_dispatch_without_a_scope_a_transaction_an_inbox_record_or_reading_its_payload` |
| ADR-IMP-008 (desconocido: *poison* tras el máximo de intentos) | `OutboxTests.An_event_the_worker_does_not_know_is_still_retried_until_it_is_poison_after_the_maximum_attempts` |
| `SUPUESTO:` del despliegue escalonado con un evento nuevo | `OutboxTests.In_a_rolling_deployment_an_older_worker_retries_a_new_event_and_the_newer_worker_that_declares_it_marks_it_processed` |
| Una declaración vieja no oculta a un consumidor | `OutboxTests.A_declaration_without_consumer_does_not_hide_a_consumer_of_the_same_event` |
| Ningún evento publicado sin consumidor ni declaración (en adelante) | `WorkerIntegrationEventsTests.Every_event_the_hosts_publish_is_consumed_by_the_worker_or_declared_without_consumer`, `Every_event_a_script_of_db_writes_to_the_outbox_is_known_to_the_worker` |
| Ninguna declaración vieja | `WorkerIntegrationEventsTests.Every_event_declared_without_consumer_is_published_and_still_has_no_consumer` |
| El escáner ve lambdas y métodos `async` y reporta lo que no puede atribuir | `WorkerIntegrationEventsTests.The_scan_finds_the_events_of_lambdas_and_async_methods_and_reports_what_it_cannot_attribute` |
| La lectura de `db/` ve toda forma que nombra la tabla del outbox (sin `INTO`, con corchetes, con base de datos, `MERGE`, literal sin `N`, SQL dinámico) | `WorkerIntegrationEventsTests.The_scan_of_db_sees_the_events_of_every_form_that_names_the_outbox` |

**Mutaciones** (todas detectadas):
- quitar la declaración de `PunchStatusChangedV1`: falla la cobertura y nombra el tipo;
- declarar `PunchRecordedV1`, que ya tiene consumidor: falla la prueba de declaraciones viejas y nombra el tipo;
- registrar la declaración sin que el tipo quede conocido: el mensaje declarado vuelve a reintentarse (falla la prueba de integración);
- leer la carga antes de buscar *handlers*: el mensaje con una carga que no es el evento cuenta un intento con `JsonException` (falla la prueba de integración);
- abrir el ámbito de DI antes de buscar *handlers*: el contador de ámbitos pasa de 1 a 2 (falla la prueba de integración).

**`SUPUESTO:`**
- **La declaración va en `Add{X}Module`, no en una extensión de *worker*.** Describe lo que publica el módulo, Scheduling y Compliance no tienen extensión de *worker*, y en la API no tiene efecto (no hay despachador).
- **Lo publicado antes del primer consumidor no se vuelve a entregar.** No hay datos productivos todavía, y el consumidor reconstruye desde la fuente lo que necesite (05 §9.1). El primer consumidor de un evento declarado es un consumidor nuevo de un evento existente: se despliega sin traslape o con `…V2` (§5).
- **El escáner no ve un tipo que se escriba en el outbox sin `IOutbox.Add<T>` ni un script de `db/`.** Hoy no hay ninguno: el único `INSERT` en C# es `OutboxReader`, que recibe el nombre que fijó `IOutbox.Add`.

**Rollback:** revertir el *squash*. Sin migraciones. Con el código anterior, los mensajes de los nueve tipos vuelven a reintentarse hasta volverse *poison*. Los que ya se marcaron como procesados quedan así, porque no tenían consumidor.

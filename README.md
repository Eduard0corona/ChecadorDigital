# Checador Digital

SaaS B2B para que empleadores en México lleven el **registro electrónico de la jornada laboral** (LFT art. 132 fr. XXXIV, exigible desde el 1-ene-2027) y gestionen asistencia de personal presencial, remoto, híbrido y viajero: marcaje con verificación (GPS + geocercas, kiosco/QR, selfie como evidencia, web), marcaje sin conexión, avisos de retardo, permisos para llegar tarde con autorización, vacaciones, ausencias, horas extra, correcciones que el trabajador acepta o rechaza, reportes y métricas por día, semana, mes y año, y exportación para la autoridad.

> En la documentación el producto aparece con el nombre provisional "Control de Jornada"; el código usa el codename `Jornada`.

## Estado actual

- **Fase:** **F0 — Fundaciones** (10 §2). **BLK-F0-001** (monorepo, convenciones para agentes y CI de PR) está en `main`: la base de la solución .NET y del workspace pnpm (sin código de negocio), las herramientas de *gate* de `tools/`, la plantilla de PR, `CODEOWNERS` y los workflows de CI.
- **Esqueleto del monolito (BLK-F0-003)** está en `main`: los cuatro *hosts* (`Jornada.Api`, `Jornada.Identity`, `Jornada.Worker`, `Jornada.DbMigrator`), el `compose.yaml` de desarrollo local (SQL Server 2022 y Azurite; sin .NET Aspire, D53), `Jornada.ServiceDefaults` (OpenTelemetry, *health checks*, redacción de datos personales), los *building blocks* `SharedKernel` y `Application`, los diez módulos vacíos con sus `*.Contracts`, el documento `openapi/v1.json` generado en el *build* y las pruebas de arquitectura. Todavía **no hay persistencia, identidad ni lógica de negocio**: llegan con BLK-F0-004 y siguientes; `apps/` empieza con BLK-F0-010 y el despliegue, con BLK-F0-008 y BLK-F0-009.
- **Persistencia multi-tenant con RLS (BLK-F0-004)** en `main`: `Jornada.Infrastructure` (`TenantDbContext` con el filtro "Tenant" de EF Core, interceptores que fijan el `SESSION_CONTEXT` y estampan el `TenantId`, `TenantScope`, unidad de trabajo con una conexión y una transacción por comando), `db/security/010_rls.sql` (RLS regenerada por introspección) y `Jornada.DbMigrator` con la compuerta de cobertura RLS, probados contra SQL Server 2022 en `tests/Jornada.IntegrationTests` (Testcontainers). Segunda parte: roles y permisos por tabla generados desde `db/security/table-classes.json`, tablas append-only con `DENY` y trigger, y auditoría SQL (TST-046). Nota del bloque: [`docs/development/blk-f0-004-persistencia-multi-tenant.md`](docs/development/blk-f0-004-persistencia-multi-tenant.md).
- **Outbox y contexto de tenant en procesos de fondo (BLK-F0-005, parte 1)**: `IOutbox` escribe los eventos de integración en la transacción del comando; el `OutboxDispatcher` del Worker los entrega con `UPDLOCK, READPAST`, reintentos y *poison*, y corre cada consumidor en el tenant de su mensaje con idempotencia por inbox (05 §9.1, ADR-011). Segunda parte: Hangfire en el Worker, con `TenantJobFilter` (un job sin `TenantId` falla), colas de 05 §9.2 y jobs recurrentes con zona IANA. Tercera parte: `Idempotency-Key` en los POST que la declaran, con `api.IdempotencyRecord` (RLS, 24 h), repetición con `Idempotent-Replayed`, 422 con otro cuerpo y sin efecto doble tras un fallo (07 §1.4). Nota del bloque: [`docs/development/blk-f0-005-outbox-y-jobs.md`](docs/development/blk-f0-005-outbox-y-jobs.md).
- **Identidad (BLK-F0-006)**: `Jornada.Identity` (ASP.NET Core Identity + OpenIddict 7 sobre el esquema `identity`) con páginas es-MX de inicio de sesión, segundo factor obligatorio (app autenticadora o passkey), recuperación, código por correo o SMS y selección de tenant; tokens con un solo `tenant_id`, refresh con rotación y detección de reutilización; `Jornada.Api` valida los tokens y es el BFF de la web (cookie `__Host-jornada`, `X-CSRF`, revalidación cada 15 min); HSTS en los dos *hosts*; E2E de inicio de sesión web con MFA y axe en `tests/e2e`. Nota del bloque: [`docs/development/blk-f0-006-identidad.md`](docs/development/blk-f0-006-identidad.md).
- **Autorización por permiso y alcance (BLK-F0-007)**: `PermissionMatrix` versionada en código (roles de 02 §5.2 más `ExecutiveViewer`, matriz de 07 §2.3), `plat.Role` sincronizada y `org.RoleAssignment` con RLS, roles por solicitud con `HybridCache` (60 s), denegación por defecto en la API (un rol que exige segundo factor cuenta solo con él), `x-permission` y `x-roles` en el contrato, alcance por trabajador (`EmployeeScope`, `.WhereInScope`, `ScopeAuthorizationHandler`; la estructura de la organización llega con BLK-F1-002) y las suites de TST-050 generadas desde el OpenAPI (matriz SEC-029, aislamiento SEC-003). Nota del bloque: [`docs/development/blk-f0-007-autorizacion.md`](docs/development/blk-f0-007-autorizacion.md).
- **Entrega continua (BLK-F0-009, en curso)**: el *gate* expand/contract de las migraciones (`tools/check_expand_contract.py`, ADR-016, 11 §5.5) y `license-watch.yml` (05 §3.4.1). `cd-backend.yml` espera la infraestructura de BLK-F0-008. Nota del bloque: [`docs/development/blk-f0-009-entrega-continua.md`](docs/development/blk-f0-009-entrega-continua.md).
- **IaC Bicep (BLK-F0-008, en curso)**: `infra/` con la red, el monitoreo, Key Vault, Storage, Container Registry, la cuenta WORM de los anclajes, Azure SQL, App Service con las tres apps y las identidades administradas de cada una, Application Gateway WAF_v2, los presupuestos y las políticas de Azure Policy del grupo de administración (residencia con *deny*), en Mexico Central, y `cd-infra.yml`, que las despliega con OIDC cuando el dueño configura Azure ([guía](docs/operations/azure-bootstrap.md)) y con Azure Verified Modules; `ci-infra.yml` lo compila y lo valida con PSRule for Azure. El despliegue espera la suscripción de Azure. Guía: [`infra/README.md`](infra/README.md). Nota del bloque: [`docs/development/blk-f0-008-iac.md`](docs/development/blk-f0-008-iac.md).
- **Web base (BLK-F0-010)**: `packages/tokens` (09 §2.2-§2.3: CSS de Tailwind y tema de Paper generados de `tokens.json`, con el contraste probado), `packages/i18n` (es-MX y formatos de RNF-015), `packages/api-client` (Orval desde `openapi/v1.json`, regenerado y comparado en CI), `packages/ui-web` (shadcn/ui y los compuestos de 09 §2.4) y `apps/web` (React 19, Vite, React Router 7, Tailwind 4), servida por `Jornada.Api` con CSP estricta, con menú por permiso y la regla de lint contra cadenas fijas. Patrones de pantalla: [`apps/web/REFERENCE.md`](apps/web/REFERENCE.md). Nota del bloque: [`docs/development/blk-f0-010-web-base.md`](docs/development/blk-f0-010-web-base.md).
- **App móvil base (BLK-F0-011, en curso)**: `apps/mobile` con Expo SDK 58 (*development builds*), Expo Router, React Native Paper con el tema de `@jornada/tokens` y los textos de `@jornada/i18n`; configuración nativa endurecida (sin respaldo, R8, solo HTTPS en release, permisos bloqueados), perfiles de EAS, OTA firmada preparada y apagada, inicio de sesión Code + PKCE contra `jornada-mobile` con el *refresh token* en SecureStore, el transporte nativo de `@jornada/api-client` (Bearer, `X-App-Version`, 426) y `ci-mobile.yml` con typecheck, Jest, el *bundle* de Metro y la verificación estática de permisos de TST-077. La instalación en dispositivos, los App Links y Maestro esperan las cuentas de Apple, Google y EAS. Nota del bloque: [`docs/development/blk-f0-011-app-movil.md`](docs/development/blk-f0-011-app-movil.md).
- **Catálogo normativo versionado (BLK-F1-001; F1 adelantado por decisión del dueño mientras se cierra la compuerta F0→F1)**: el catálogo de 01 §5 en `plat` con su semilla literal (set `LFT-2026-05`) y los festivos del art. 74 de 2026–2030, sembrados por el *migrator* (`db/seed`), e `ILegalParameters` para leer el valor vigente en una fecha, la semana que cruza un cambio (RN-006) y los festivos; ninguna constante legal en el código. Una versión nueva del catálogo entra en vigor sin desplegar código: borrador, dos aprobaciones de personas distintas y publicación (`/api/v1/platform/regulatory-parameter-sets`, RF-PLT-008 CA2), con triggers que imponen ese flujo en la base e impiden cambiar una versión ya aprobada o publicada; el tenant lee los valores vigentes en `/api/v1/legal-parameters`. Sobre el catálogo, `ILegalImprovements` rechaza un valor de empresa que empeora el mínimo legal vigente en su fecha (RN-221) e `IRegistrationRules` calcula desde cuándo una razón social debe llevar el registro, su gracia y quién está exento (RN-240–243), con el instrumento ficticio de CP-37 publicado por la API en las pruebas. La consola web `/plataforma/catalogo-normativo` (UX-121 mínima) lista las versiones, crea un borrador con su fuente legal y lleva sus dos aprobaciones y su publicación. Nota del bloque: [`docs/development/blk-f1-001-catalogo-normativo.md`](docs/development/blk-f1-001-catalogo-normativo.md).
- **Estructura organizacional (BLK-F1-002, en curso; F1 adelantado por decisión del dueño)**: razones sociales con RFC validado y único, sus registros patronales IMSS y centros de trabajo con la zona IANA sugerida por su entidad y las razones sociales que operan ahí (`/api/v1/employers`, `/api/v1/work-sites`, RF-ADM-002 y RF-ADM-003). Árbol de áreas con tabla de cierre, que se mueven con su subárbol y sin ciclos, y equipos (`/api/v1/departments`, `/api/v1/teams`, RF-ADM-005). Nada se borra: se desactiva. RH cambia solo la estructura de su alcance. Cifrado de sobre de los datos personales (`IFieldEncryptor`, ADR-004): AES-256-GCM con una DEK por tenant y año en `compl.TenantDataKey`, envuelta con la KEK del tenant en Key Vault (KEK locales solo en Development), e índices ciegos para la búsqueda exacta. Trabajadores con su relación laboral y su adscripción con fecha efectiva (`/api/v1/employees`, RF-ADM-006): número de empleado único por razón social, solo kiosco cuando no hay correo ni celular, y CURP, RFC y NSS opcionales guardados cifrados (SEC-034). Baja con fecha y motivo, reingreso con una relación laboral nueva y traslado entre razones sociales o centros con fecha efectiva (RF-ADM-015), con el estado `Active`/`Terminated` en la zona de cada centro. Equipos con responsable y miembros con vigencia (`/api/v1/teams/{id}/members`): un trabajador puede estar en varios equipos a la vez, nunca dos veces en el mismo, y la baja cierra sus equipos (D38). Jefe directo con vigencia e historial (`/api/v1/employees/{id}/manager`, RF-ADM-009): uno vigente a la vez, sin ciclos (422 `ManagerCycleDetected`), con su tabla de cierre, y la baja termina los jefes del trabajador y de sus reportes (D38). Roles con alcance y vigencia (`/api/v1/role-assignments`, RF-ADM-011, D40): el administrador asigna desde hoy, con los alcances de cada rol, y revoca al instante sin borrar la fila; el último administrador no se revoca, y asignar o revocar pide una autenticación de los últimos 10 minutos (401 `ReauthenticationRequired`, 05 §8.3). Cada permiso alcanza solo a los trabajadores de su alcance, en SQL: los de la unidad donde están adscritos hoy (centro, área con su subárbol, razón social o equipo), los reportes directos del jefe (o toda su cadena, si la política del tenant lo dice), que recibe el rol `Manager` desde el cierre, y los registros propios de la persona por el trabajador vinculado a su membresía (RF-ADM-011 CA2: RH de un centro recibe 403 por un trabajador de otro). El marcaje ya es del trabajador vinculado y guarda la razón social y el centro vigentes en la fecha de la zona de su centro; sin relación laboral vigente, por ejemplo desde el día siguiente a la baja, no se registra (409 `PunchNotRecorded`, RF-ADM-015 CA1). La plataforma da de alta tenants (`/api/v1/platform/tenants`, RF-PLT-001 asistida): activos, con sus datos en Mexico Central, un código corto libre y el nombre de su KEK, y el selector de tenant de Jornada.Identity muestra el nombre de cada empresa; el primer administrador del alta espera una decisión del dueño. Toda la API tiene ya la concurrencia de 07 §1.6: `ETag` en las respuestas e `If-Match` obligatorio para cambiar (412 si la versión cambió, 428 si falta). Nota del bloque: [`docs/development/blk-f1-002-organizacion.md`](docs/development/blk-f1-002-organizacion.md).
- **Horarios (BLK-F1-004, en curso; F1 adelantado por decisión del dueño)**: el núcleo puro en `Scheduling` (parte 4a): la clasificación diurna, nocturna o mixta del art. 60 (RN-045) y la conversión de una hora programada a UTC en las zonas de México (RN-003), compartidas con el cálculo en `Scheduling.Contracts`, y la definición de un horario con su día en una fecha (`S_d`, pausas de RN-026, tipos de día de RN-041). Plantillas de horario con versiones por fecha efectiva (`/api/v1/work-schedules`, RF-TUR-001; parte 4b): fijas, semanales variables o sin horario, con el tipo de jornada y los minutos programados por día y por semana calculados con los parámetros vigentes del catálogo; una edición es una versión nueva que cierra la anterior, que ya no cambia (`ContentImmutable`), y cada alta o versión queda en la bitácora. Festivos (parte 4c): calendarios de la empresa, del contrato colectivo o locales por organización, razón social o centro (`/api/v1/holiday-calendars`, RF-TUR-009), y los festivos efectivos de un año (`/api/v1/holidays`, RN-048), con los del art. 74 de la plataforma y los de los calendarios que aplican a un centro y a las razones sociales que operan en él. Asignaciones (parte 4d-1): una plantilla asignada con vigencia a un trabajador, equipo, centro, razón social o a toda la organización (`/api/v1/schedule-assignments`, RF-TUR-010), sin choques en el mismo destino, con fin que solo se adelanta, bitácora y el primer evento de integración por *outbox* (`ScheduleAssignmentChangedV1`). Horario efectivo (parte 4d-2): el horario de cada día de un trabajador con la asignación más específica según dónde está ese día (RN-040), el tipo de día con sus festivos (RN-041, RN-048) y los días sin horario (RN-044), en la zona de su centro. Modalidad (parte 4e-1): la modalidad base de cada trabajador con vigencia y sin huecos (`/api/v1/employees/{employeeId}/work-modes`, RF-MOD-001; presencial, remota, híbrida o de campo, donde cada cambio cierra la anterior el día previo) y los patrones híbridos semanales o de dos semanas de un trabajador o un equipo (`/api/v1/hybrid-patterns`, RF-MOD-002), con bitácora. Modalidad efectiva (parte 4e-2): la modalidad de cada día de un trabajador (RN-140 sin viajes ni excepciones), con el patrón del trabajador sobre el de su equipo (RF-MOD-002 CA2), solo para una modalidad base híbrida. Contexto del día (parte 4f-1): `ISchedulingQueries.GetDayContextAsync` en `Scheduling.Contracts` da a los demás módulos la modalidad, la zona de referencia (RN-002 sin viajes) y el horario efectivo de un trabajador en una fecha. Zonas horarias (partes 4f-2a y 4f-2b): una sola tzdb por proceso (`JornadaTzdb`); el Worker descarga cada semana el `.nzd` de NodaTime, lo valida con la suite de las zonas de México (TST-116) y lo publica en Blob, y la Api, Identity y el Worker cargan al iniciar la versión validada más nueva (05 §12, RNF-010). En la web (parte 4g-1), Horarios lista las plantillas con su jornada y sus horas por semana, y da de alta una plantilla fija o semanal variable desde la cuadrícula de días, con su comida y la aceptación de las advertencias de la LFT; y asigna las plantillas con vigencia a un trabajador, equipo, centro, razón social o a toda la organización, y termina una asignación (parte 4g-2; UX-095 mínima). Nota del bloque: [`docs/development/blk-f1-004-horarios.md`](docs/development/blk-f1-004-horarios.md).
- **Políticas de empresa (BLK-F1-005, en curso; F1 adelantado por decisión del dueño)**: el núcleo puro en `Organization` (parte 5a): el catálogo de las claves de 03 §12.3 con sus defaults y la comprobación de cada valor, la herencia por clave de RN-220 (organización, razón social, centro, equipo, grupo de políticas por prioridad y trabajador) con el origen de cada valor, y la regla de verificación por modalidad y tipo de marcaje con su evaluación de RN-141 ("(QR o geocerca) y selfie") y la regla por defecto de 02 §4.1, que no captura coordenadas de un trabajador remoto ni pide foto o biometría (PRV-016, PRV-037); las reglas de verificación del tenant (parte 5b): `org.VerificationRule` y `/verification-rules`, que escribe solo el administrador con reautenticación (`Policy.Configure`), con versión por cambio, auditoría y sin acción `Block` (D18, RF-VER-011 CA4); los grupos de políticas (parte 5c): `org.PolicyGroup` con prioridad y miembros manuales con vigencia (`/policy-groups`), el impacto de un cambio en una fecha (RF-ADM-012 CA1) y la baja que los cierra; los valores de política (parte 5d-1): `org.PolicyValue` con `GET /policies` y `PUT /policies/{policy}/{key}`, un valor por clave, nivel y destino desde una fecha que cierra el anterior sin reescribir la historia (RN-222), la comprobación de una mejora legal contra la ley vigente en su primer día (RN-221), la advertencia legal aceptada (RN-071), la regla de verificación que existe y está activa, los valores de un trabajador solo para quien lo alcanza y el evento `PolicyChangedV1`; la política efectiva de un trabajador (parte 5d-2): `GET /employees/{employeeId}/effective-policy`, cada clave con su valor y su origen por la jerarquía de RN-220, los empates marcados y nunca por debajo de la ley del día (RN-221); el impacto de un valor antes de guardarlo (parte 5d-3): `POST /policies/impact`, a cuántos trabajadores aplicaría desde su primer día, cuántos conservan un valor más específico y cuántos llegarían solo por un desempate (RF-ADM-012 CA1); la regla de verificación efectiva en el contexto del marcaje (parte 5e-1): la de `Verification.rule_id` del nivel más específico con su versión y su origen, o la regla por defecto, que en remoto no captura coordenadas (RF-VER-010 CA3, PRV-016); el canal del marcaje según la modalidad del día (parte 5e-2): un marcaje web que la regla de ese día no permite no se registra (`409 PunchNotRecorded` con `reason` `ChannelNotAllowed`) y la web dice dónde marcar (RF-VER-010 CA1 y CA2); los horarios asignados a un grupo de políticas (parte 5f): el nivel `PolicyGroup` de `/schedule-assignments` y de la web, y el horario efectivo que entre varios grupos del trabajador elige el de mayor prioridad, con el empate marcado (RN-040); dónde marca hoy el trabajador (parte 5g-1): `GET /me/punch-context` con la modalidad del día y los canales de su regla, y la página de marcaje que, si la regla no ofrece la web, no muestra el botón y dice dónde marcar (RF-VER-010 CA1, 09 F-02); las reglas de verificación en la web (parte 5g-2): la sección Políticas con las reglas y lo que pide cada modalidad, y el formulario de una regla nueva o de un cambio, con la reautenticación de 07 §2.2; los grupos de políticas en la web (parte 5g-3): la lista, el alta y el cambio de nombre o de prioridad, que antes de guardar dice a cuántos trabajadores afecta (RF-ADM-012 CA1); los miembros de un grupo en la web (parte 5g-4): quién está en cada grupo y desde qué día, el alta de un trabajador desde un día y el fin de una membresía en su último día; la política efectiva de un trabajador en la web (parte 5g-5): el valor de cada clave en un día y de dónde viene, con los empates y los valores que la ley reemplazó. Nota del bloque: [`docs/development/blk-f1-005-politicas.md`](docs/development/blk-f1-005-politicas.md).
- **Marcaje en línea (BLK-F1-006, completo salvo el micro-benchmark informativo del p95, que mide BLK-F1-007 parte 7c; F1 adelantado por decisión del dueño)**: el núcleo puro en `TimeTracking` (parte 6a): el orden de los marcajes con su desempate (RN-021), la secuencia de la jornada con los botones que siguen y el marcaje fuera de secuencia que se conserva en revisión (RN-022, RF-MAR-004), el catálogo de señales de riesgo de 06 §3.6.1 con su puntaje (RN-143), los detectores de un marcaje en línea (casi duplicado, fuera de secuencia y reloj desfasado), el estado inicial de RN-144 que nunca bloquea un marcaje por una verificación fallida (D18) y el folio legible `J-XXXXX-XXXXX`; el contexto del marcaje (parte 6b): los valores de política que usa (ventana de casi duplicado, umbral de reloj, severidad mínima y puntaje de revisión) del nivel más específico, y el nombre del centro de trabajo; el esquema en modo expand (parte 6c): las columnas canónicas de `time.Punch` junto a sus filas provisionales, los intentos append-only y las proyecciones del marcaje (`PunchView`, `EmployeePunchState`); la tubería del marcaje en línea (parte 6d): cada marcaje web se encadena en el ledger del trabajador y se guarda canónico, con su folio, el resultado de su regla de verificación, sus señales y su estado inicial, junto con su vista, el estado de la secuencia del trabajador con la jornada abierta que vence (RN-005) y sus eventos, todo en una transacción; un reenvío del mismo sobre responde con el original aunque llegue al mismo tiempo (RN-023); los intentos y los envíos rechazados (parte 6e): un marcaje sin relación laboral vigente o por un canal no permitido queda como intento encadenado y el 409 lleva su `attemptId` (RF-MAR-001 CA3), y una llave reusada por otro trabajador o con otro contenido queda en la bitácora `RejectedSubmission` sin un dato del original (RN-023, TST-094); el resumen completo del marcaje (parte 6f-1): al registrarlo y en el historial, cada marcaje se responde con su folio, su estado con la categoría de su motivo si está en revisión (RN-143), su verificación, su centro y la huella de su entrada en la cadena (RF-MAR-012); el detalle y el comprobante (parte 6f-2): quienes tienen el permiso de consulta de marcajes (jefes, RH, administradores, nómina, auditores y soporte) leen un marcaje de su alcance con su canal, su valor vigente y sus señales (el código solo para quien revisa, RN-143), y el trabajador lee el comprobante de sus marcajes con su método en español (RF-MAR-012); la búsqueda (parte 6f-3): con ese mismo permiso se buscan los marcajes del alcance por trabajador, centro, estado, fechas de jornada en la zona de cada marcaje y por el folio del comprobante escrito como sea (RF-MAR-012 CA1); la inmutabilidad (parte 6f-4): ningún rol edita ni borra un marcaje, la API responde 405 `PunchEditNotAllowed` y el intento queda en la bitácora del tenant (RF-MAR-017 CA1); la hora del servidor (parte 6g-1): `GET /time` da el instante con milisegundos, sin caché, con el umbral de desfase del reloj y la ventana offline de la persona (RN-007, RN-008); la cuota del marcaje en línea (parte 6g-2): por encima de 12 marcajes por minuto por persona, con ráfaga de 6, la API responde 429 `RateLimited` con `Retry-After` y no registra nada (07 §1.7); las notas del trabajador (parte 6h-1): el trabajador agrega una nota a su marcaje sin modificarlo, el texto queda aparte con su compromiso con sal en la cadena (`PunchAnnotationAdded`), y quien consulta los marcajes de otros las lee (D30); el comentario al marcar (parte 6h-2): el marcaje acepta un comentario opcional de hasta 280 caracteres, que queda aparte como nota y solo su compromiso entra al marcaje y a la cadena (RF-MAR-001); los cambios de estado (parte 6i-1): la tabla append-only de los cambios de estado de un marcaje y la máquina de RN-180, cuyos CHECK solo admiten sus transiciones con su actor, su referencia y su nota, y la forma de la entrada `PunchStatusChanged`; el cierre (parte 6i-2): la web toma la ventana de casi duplicado de la política de la persona (RF-MAR-005), anuncia un marcaje en revisión con su motivo en palabras sencillas y que cuenta mientras se revisa (RF-MAR-001, D18), y RF-MAR-001, RF-MAR-005 y SEC-011 quedan registrados en los gates con una prueba por criterio de aceptación (RF-MAR-017 espera la verificación de integridad de BLK-F1-015). Nota del bloque: [`docs/development/blk-f1-006-marcaje-en-linea.md`](docs/development/blk-f1-006-marcaje-en-linea.md).
- **Portal web y verificación web+IP (BLK-F1-007, en curso; F1 adelantado por decisión del dueño)**: quién llama (parte 7a): `Jornada.Api` y `Jornada.Identity` leen la IP del cliente, el esquema y el nombre público solo a través de los saltos del *front-end* de App Service y de Application Gateway, con un componente propio y no con `ForwardedHeadersOptions` (ADR-IMP-001, SEC-020). Sin configuración atienden directo y no creen ninguna cabecera; una configuración inválida detiene el arranque. El Bicep les da la subred del gateway. Rangos IP permitidos (parte 7b-1): el administrador agrega las redes de la oficina de toda la organización o de un centro de trabajo, en notación CIDR IPv4 o IPv6 y con vigencia, y las desactiva sin borrarlas (`/api/v1/allowed-ip-ranges`, RF-VER-009); con autenticación reciente, bitácora y una red escrita exactamente (sin bits después del prefijo, de /8 o /16 en adelante). La sección "Red de la oficina" de la web (parte 7b-2, UX-092) las lista, agrega y desactiva con la confirmación de identidad. El marcaje las usa desde la parte 7c. Nota del bloque: [`docs/development/blk-f1-007-portal-web-y-verificacion-ip.md`](docs/development/blk-f1-007-portal-web-y-verificacion-ip.md).
- **Pendiente del dueño** (no se puede hacer desde el repositorio): ajustes de GitHub (protección de `main`, escaneo de secretos, Dependabot) y la etiqueta git `{{DOCS_TAG}}` del paquete normativo. Pasos en [`docs/development/ajustes-del-repositorio.md`](docs/development/ajustes-del-repositorio.md). **Atención:** mientras el repositorio sea privado y de una cuenta personal, GitHub no ofrece *push protection* y no se usa CodeQL (D52); la sección 0 de ese documento plantea las salidas.
- **Fuente normativa:** [`docs/normative/v0.4/`](docs/normative/v0.4/AI-00_README_FIRST.md), apta para iniciar F0. **No** autoriza el piloto con datos reales: faltan el dictamen laboral y de protección de datos, la firma del registro de aprobaciones y el DPA y el aviso reales (ver su `README.md` §4).
- **Calendario tentativo** (un desarrollador + agentes de IA): MVP núcleo ~abril de 2027, piloto ~mayo, disponibilidad general ~agosto de 2027.

## Stack (decisiones D1–D10, D16, D23)

| Capa | Tecnología |
|---|---|
| Backend | .NET 10, ASP.NET Core, monolito modular, EF Core |
| Base de datos | Azure SQL Database General Purpose con redundancia de zona, multi-tenant con RLS |
| Nube | Azure, región Mexico Central (datos en reposo solo en México, excepción documentada de correo) |
| Web (jefes, RH, administración) | React + TypeScript |
| Móvil (trabajadores) y kiosco | React Native con Expo, marcaje sin conexión firmado |
| Identidad | ASP.NET Core Identity + OpenIddict |

## Estructura del repositorio

```text
.github/            Plantilla de PR, CODEOWNERS, Dependabot y workflows de CI (CI Docs, CI Backend, CI Frontend,
                    CI Guards)
docs/
  normative/v0.4/   Paquete normativo (fuente de verdad): AI-00, AI-01, AI-11, README con decisiones,
                    specs/, contracts/, database/, tests/, docs/adr/, tools/, MANIFEST y checksums
  adr/              ADR de implementación (decisiones que surgen al construir)
  development/      Convenciones de trabajo, ajustes del repositorio y notas por bloque
  legal/            Dictámenes, DPA, avisos y convenios (cuando existan)
  operations/       Runbooks y entornos
  releases/         Evidencia de gates y versiones
packages/shared/    Único paquete del workspace por ahora (utilidades compartidas, de arranque)
src/
  Hosts/            Jornada.Api, Jornada.Identity, Jornada.Worker, Jornada.DbMigrator y Jornada.ServiceDefaults
                    (telemetría, health checks, redacción)
  BuildingBlocks/   Jornada.SharedKernel y Jornada.Application (despachador propio, sin MediatR)
  Modules/          Los diez módulos (Jornada.Modules.<X> + <X>.Contracts), por ahora solo con su XModule.cs
openapi/            v1.json: contrato OpenAPI 3.1 generado en el build y versionado (CI falla si difiere)
tests/              Jornada.Repo.Tests (línea base y paquetes prohibidos), pruebas por building block y host,
                    Jornada.ArchitectureTests (reglas de 05 §3.4 con fixtures que las violan) y sus fixtures
tools/              Gates y herramientas de CI en Python (ver tools/README.md). No es docs/normative/v0.4/tools/
Jornada.slnx        Solución .NET (formato .slnx del SDK 10)
compose.yaml        Desarrollo local con Docker Compose: SQL Server 2022 y Azurite (D53; sin .NET Aspire)
global.json · Directory.Build.props · Directory.Packages.props · nuget.config · BannedSymbols.txt · BannedSymbols.Production.txt · .editorconfig
                    Línea base de compilación .NET (net10.0, C# 14, advertencias como errores, versiones centralizadas)
package.json · pnpm-workspace.yaml · pnpm-lock.yaml · .npmrc · .nvmrc · tsconfig.base.json · eslint.config.mjs · .prettierrc.json
                    Workspace pnpm 10 con Node 24
AGENTS.md · CLAUDE.md
                    Reglas permanentes para agentes de código y reglas de revisión
```

Llegan con los siguientes bloques (estructura de 05 §3.3 y §15.1): `apps/kiosk` y los demás paquetes de `packages/`.

## Cómo validar localmente

Es lo mismo que ejecuta el CI de cada PR (detalle por workflow y por *gate* en [`docs/development/convenciones.md`](docs/development/convenciones.md)). Desde la raíz del repositorio.

**Prerrequisitos**

| Herramienta | Versión | Dónde se fija |
|---|---|---|
| .NET SDK | 10.0.404 o un parche posterior de la banda 10.0.4xx | `global.json` |
| Node.js | 24 (LTS) | `.nvmrc`, `engines` de `package.json` |
| pnpm | 10 | `packageManager` de `package.json` (con `corepack enable` se usa esa versión) |
| Python | 3.10 o superior (se prueba con 3.13); PyYAML y openapi-spec-validator para validar los docs | — |

**Backend (.NET)**

```bash
dotnet restore Jornada.slnx
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet test --solution Jornada.slnx -c Release --no-build
python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/v1
```

La última línea es el verificador Python de referencia de `jornada-ledger/v1` (solo biblioteca estándar) sobre los vectores dorados que también comprueba `Jornada.Verifier.Tests` (TST-044, BLK-F1-003).

**Frontend (pnpm)**

```bash
pnpm install --frozen-lockfile
pnpm -r typecheck
pnpm -r lint
pnpm -r test
pnpm run format:check
```

**App móvil (Expo)**: la verificación de permisos de TST-077 sobre la configuración nativa de release (sin dispositivo); el typecheck, el lint y Jest de la app ya corren con los comandos anteriores. Para abrir la app hace falta un *development build* (no hay Expo Go: SQLCipher y `@jornada/device-keys` son nativos); detalles en la [nota del bloque](docs/development/blk-f0-011-app-movil.md).

```bash
pnpm --filter @jornada/mobile check:permissions
```

**E2E web (Playwright + axe)**: necesitan SQL Server y los *hosts* `Jornada.Identity` y `Jornada.Api` corriendo; los pasos están en [`tests/e2e/README.md`](tests/e2e/README.md). En CI corren en el job `e2e` de `ci-frontend.yml`.

**Herramientas y *gates* del repositorio** (el de paquetes prohibidos revisa también los transitivos si corre después de restaurar)

```bash
python3 tools/check_banned_packages.py
python3 tools/check_rf_tests.py
python3 tools/check_sec_tests.py
python3 tools/check_conventional_commits.py --base "$(git merge-base origin/main HEAD)" --head HEAD --pr-title "[BLK-F0-001] Título"
python3 tools/check_expand_contract.py --base origin/main --head HEAD
python3 -m unittest discover -s tools/tests -p "test_*.py"
```

**Documentación** (debe terminar en `VALIDATION_OK`)

```bash
python3 -m pip install --require-hashes -r tools/requirements.txt   # PyYAML y openapi-spec-validator con hashes; una sola vez
python3 docs/normative/v0.4/tools/validate_contracts.py
python3 docs/normative/v0.4/tools/check_doc_version.py
```

## Desarrollo local

Sin .NET Aspire (D53): los servicios de los que dependen los *hosts* corren en contenedores con Docker Compose y los *hosts* se ejecutan con `dotnet run`. Hace falta Docker (Docker Desktop o Docker Engine con el *plugin* `compose`).

1. Define la contraseña del usuario `sa` del SQL Server local, fuera del repositorio. Puede ser una variable de entorno o una línea `JORNADA_SQL_SA_PASSWORD=...` en un archivo `.env` en la raíz, que git ignora. Docker Compose se niega a arrancar si falta.
2. Levanta SQL Server 2022 (en `127.0.0.1:14330`) y Azurite (blobs en `127.0.0.1:10000`):

   ```bash
   docker compose up -d
   ```

3. Ejecuta los *hosts* que necesites, cada uno en su terminal: el aplicador de migraciones primero y luego los demás.

   ```bash
   dotnet run --project src/Hosts/Jornada.DbMigrator
   ```

   ```bash
   dotnet run --project src/Hosts/Jornada.Api
   ```

Los *hosts* leen la cadena de conexión de `ConnectionStrings:Sql` (BLK-F0-004). Pásala por variable de entorno, nunca en el repositorio; en Azure nombra la identidad administrada del *host*, sin contraseña. Para el SQL Server local, crea la base una vez y exporta la cadena en cada terminal:

```bash
docker compose exec sqlserver /opt/mssql-tools18/bin/sqlcmd -C -U sa -P "$JORNADA_SQL_SA_PASSWORD" -Q "IF DB_ID(N'jornada') IS NULL CREATE DATABASE jornada;"
```

```bash
export ConnectionStrings__Sql="Server=127.0.0.1,14330;Database=jornada;User Id=sa;Password=$JORNADA_SQL_SA_PASSWORD;TrustServerCertificate=True"
```

El migrador termina con código distinto de cero si la cobertura RLS tiene un hueco. Para Azurite basta `UseDevelopmentStorage=true`. Para detener los contenedores: `docker compose down`; para además borrar sus datos: `docker compose down -v`.

## Cómo se trabaja

Un bloque `BLK-*` a la vez (`docs/normative/v0.4/specs/10-plan-de-implementacion.md`), en su rama `blk/<fase>-<###>-<slug>`, con commits `tipo(BLK-F#-###): descripción` y **PR en Draft** con la [plantilla](.github/PULL_REQUEST_TEMPLATE.md); el dueño revisa y decide cuándo fusionar. Convenciones completas: [`docs/development/convenciones.md`](docs/development/convenciones.md). Reglas para agentes: [`AGENTS.md`](AGENTS.md) y [`CLAUDE.md`](CLAUDE.md).

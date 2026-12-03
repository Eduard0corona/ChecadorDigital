# BLK-F1-001 — Catálogo normativo versionado

> **Estado (3-dic-2026):** en curso, en PR por partes.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3). Lo que falta de F0 depende del dueño: la suscripción de Azure para `dev` y `staging`, el spike BLK-F0-002, las cuentas de Apple y Google y la etiqueta de docs. Los bloques de F1 se siguen integrando en serie, en el orden de 10 §3, y la compuerta se cierra cuando lleguen esos pendientes.
>
> 1. **1a** (Eduard0corona/ChecadorDigital#98): las tablas del catálogo en `plat`, la semilla literal de 01 §5 (set `LFT-2026-05`), los festivos del art. 74 de 2026–2030, las semillas en el *migrator*, `ILegalParameters` (versión vigente por fecha, semana que cruza un cambio y festivos) con caché de 5 min (§1).
> 2. **1b** (este PR): la doble aprobación de plataforma (`/platform/regulatory-parameter-sets`, `/platform/statutory-holidays`), los triggers que protegen una versión aprobada o publicada y `/legal-parameters` para el tenant (§2).
> 3. **1c**: la validación de mejoras de nivel M (RN-221), los cálculos de RN-240–243 con el instrumento ficticio de CP-37 (TST-037).
> 4. **1d**: UX-121 mínima (lista, nueva versión, aprobar).
>
> El aviso a los tenants de una versión publicada necesita su catálogo (`plat.Tenant`, BLK-F1-002) y llega con él.

## 1. El catálogo y su lectura (parte 1a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `plat.RegulatoryParameterSet`, `plat.RegulatoryParameter`, `plat.StatutoryHoliday`, `plat.AuthorityExportTemplate` | `Jornada.Modules.Platform/Persistence`, migración `AddRegulatoryCatalog` | Las entidades de 06. El JSON va en `nvarchar(max)` con `ISJSON(…, VALUE)`. Los códigos se comparan con intercalación binaria. Hay `CHECK` de estado, de nivel, de dirección, de vigencia no vacía y de aprobadores distintos, y un festivo local solo puede ser de una elección. Ninguna FK es en cascada: un set publicado nunca se borra. La plantilla de autoridad llega como tabla; sus filas, con BLK-F1-029. |
| `db/seed/plat/010_lft_2026_05.sql` | `db/seed/plat` | El set `LFT-2026-05` con las 92 filas de 01 §5 (§5.1–§5.4), transcritas literalmente con su fundamento, nivel y dirección, y sus 38 días de 2026–2030: siete por año, el 1-oct-2030 y las elecciones federales del 6-jun-2027 y del 2-jun-2030 (`IsElection = 1`, por verificar con el INE). Es idempotente por `ParameterSet.Code` (06 §9.1): crea el set entero si no existe (como borrador, con sus filas, y lo publica al final, porque los triggers de 1b solo aceptan filas en un borrador) y, si existe, nunca escribe en él. Solo comprueba que sus filas y sus días siguen siendo los de la semilla, con comparación exacta de mayúsculas y espacios; si no lo son (una semilla editada después de publicarse o una fila cambiada a mano), el despliegue falla con el error 50001 (filas) o 50002 (días), porque corregir el catálogo es un set nuevo. En 1b, la semilla de los días (`020_statutory_holidays.sql`) se unió a la del set: los días son del set y se crean con él. |
| `SeedScriptsReader` | `Jornada.DbMigrator` | Corre `db/seed/**` en una transacción, al final y solo si pasan las compuertas de RLS y de clasificación (06 §9.1). Cada semilla no hace nada en una base sin el esquema del catálogo. |
| `060_platform.sql` | `db/security` | En 1a, `jornada_app_role` solo leía el catálogo; en 1b, también crea borradores y mueve su estado (§2). |
| `ILegalParameters` y sus tipos | `Jornada.Modules.Platform.Contracts/Regulatory` | `GetAsync(key, día)`, `GetWeeklyAsync(key, inicio de semana, regla)` (RN-006, en minutos) y `GetHolidaysAsync(año)`. Cada valor lleva su id, su vigencia, su nivel, su dirección, su fundamento y el código de su set: un resultado guarda la versión con la que se calculó (RN-222). |
| `LegalCatalog` | `Jornada.Modules.Platform/Regulatory` | La instantánea de los sets publicados se recarga cada 5 min (06; RNF-027 pide ≤ 1 h). Hay una sola carga a la vez. Una versión con vigencia futura ya está en la instantánea y aplica en su fecha sin despliegue. |
| Dominio puro | `Jornada.Modules.Platform/Domain/Regulatory` | `HolidayRule` (RN-048: `Fixed`, `NthWeekday`, `Sexennial`, `Election`), `CatalogSnapshot` (la versión vigente por fecha) y `WeekCrossing` (RN-006: `most_favorable`, `week_start`, `prorate`). |

### Decisiones

- **Vigencia `[ValidFrom, ValidTo)` de RN-222.** El "Hasta" de 01 §5 es inclusivo, así que se guarda como el día siguiente: 48 h hasta el 2026-12-31 queda como `ValidTo = 2027-01-01`. Una prueba fija los bordes (31-dic-2026 → 48 h, 1-ene-2027 → 46 h, 30-abr-2026 → 3 h extra por día, 1-may-2026 → 4 h).
- **SUPUESTO: "—" en "Desde" se guarda como 1970-01-01.** Significa vigente desde su fundamento, antes de cualquier fecha que maneje el producto.
- **SUPUESTO: la semilla se publica sin aprobadores.** Su aprobación es la revisión del dueño en el PR (G2) y el registro de aprobaciones del paquete normativo. Por eso el `CHECK` de un set publicado exige `PublishedAtUtc` y no los dos aprobadores. La doble aprobación de plataforma (RF-PLT-008 CA2) aplica a todo set que se cree después, en 1b. El `CHECK` sí exige aprobadores distintos y que el segundo nunca llegue sin el primero.
- **De dos sets publicados con una versión para el mismo día, gana el publicado después.** Una corrección del catálogo es un set nuevo, nunca la edición de una fila.
- **Los festivos se corrigen igual.** De cada año, clave y entidad cuentan solo los días del set publicado al último (MAJOR de Eduard0corona/ChecadorDigital#98). Si el INE mueve la elección de 2027, el set de corrección publica la nueva fecha y el 6-jun deja de ser descanso; no quedan los dos días. Quitar un día sin reemplazarlo (una elección cancelada) no se puede expresar todavía; llegará con su caso en la parte 1b.
- **Una semilla nunca escribe en un set publicado** (MINOR de #98). Las dos semillas crean su set completo o comprueban que no cambió, y una prueba cubre la fila editada, la fila borrada y el día movido.
- **Las reglas de los festivos son datos.** Las filas `holiday.*` llevan su regla en JSON (`{"rule":"NthWeekday","month":2,"weekday":"Monday","n":1}`), y los días son filas de `plat.StatutoryHoliday` (AI-01 §4, invariante 7). Una prueba de integración comprueba, año por año, que los días sembrados son los que dan las reglas sembradas. Las fechas de las elecciones las publica la plataforma; no se calculan.
- **`ImprovementDirection` también en los topes de nivel F** (`overtime_double_weekly_cap_hours` y `overtime_triple_weekly_cap_hours`, `Lower`). `most_favorable` lo necesita para elegir el valor de una semana que cruza un cambio (RN-006: "→ mínimo").
- **SUPUESTO: un día sin tope (`null`) es el valor más alto.** Nunca gana cuando lo mejor es menor, y `prorate` de una semana con un día sin tope no tiene promedio: queda sin tope. Solo pasa en la semana del 1-may-2026 con el tope de horas triples.
- **Los valores compuestos de 01 §5 se guardan como JSON con nombres en inglés.** Por ejemplo, `vacation_days_by_seniority` es `{"1":12,…,"31-35":32,"thereafter":{"everyYears":5,"addDays":2}}`, `telework_threshold_pct` es `{"greaterThan":40}` y `unjustified_absence_rescission_threshold` es `{"moreThanAbsences":3,"withinDays":30}`. Cada bloque que los use los lee con su propio tipo.
- **La caché es propia** (una instantánea inmutable con su instante de carga), no `HybridCache`, que tendría que serializarla. `IClock` la hace probable con `FakeTimeProvider`.
- **`Status` es `varchar(24)`, no `vc(16)`.** 06 dice `vc(16)`, pero su propio valor `PendingSecondApproval` tiene 21 caracteres. Cambio a docs propuesto.
- **`ISJSON([ValueJson], VALUE)`.** Sin `VALUE`, SQL Server solo acepta objetos y arreglos, y un parámetro puede ser `48`, `null` o `"Monday"`.
- **El *realm* de plataforma (RF-PLT-006) no existe todavía.** Los *endpoints* de 1b quedan detrás de `Platform.Manage` y del *realm* que traiga su bloque; mientras tanto, nadie puede llamarlos (denegación por defecto).

## 2. La doble aprobación y la lectura del tenant (parte 1b)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `GET /platform/regulatory-parameter-sets`, `GET /platform/regulatory-parameter-sets/{setId}` | `Regulatory/RegulatoryEndpoints.cs`, `RegulatoryQueries.cs` | Las versiones del catálogo en todos sus estados, con sus aprobadores y cuántas filas y días tienen, y una versión con sus filas y días (PLA, SUP). |
| `POST /platform/regulatory-parameter-sets`, `POST /platform/statutory-holidays` | `CreateRegulatoryParameterSet.cs` | Crean una versión como borrador (PLA, con `Idempotency-Key`). El validador exige código (`LFT-2027-01`), fuente y al menos una fila o un día; cada fila con clave, valor JSON, vigencia `[ValidFrom, ValidTo)` no vacía, nivel F/M/S/I, dirección, fundamento y fuente; sin dos versiones de una clave que se traslapen ni días repetidos. Un código tomado responde 409 `RegulatoryParameterSetCodeTaken`, y un día que ya está en otra versión (misma fecha, clave y entidad; índice único de 06), 409 `StatutoryHolidayTaken`. Las dos rutas usan el mismo comando: un set de días es una versión del catálogo con la misma doble aprobación. |
| `POST …/{setId}/approve` | `ApproveAndPublishRegulatoryParameterSet.cs` | La primera aprobación pasa el borrador a `PendingSecondApproval`. La segunda debe ser de otra persona: la misma persona recibe 403 `ConflictOfInterest`. Una tercera aprobación, o una aprobación de una versión publicada, responde 409 `InvalidStateTransition`. |
| `POST …/{setId}/publish` | `ApproveAndPublishRegulatoryParameterSet.cs` | Publica una versión con sus dos aprobaciones (si no las tiene, 409 `InvalidStateTransition`). Sus filas entran en vigor en sus fechas: al momento en esta instancia (`LegalCatalog.Invalidate()`) y en ≤ 5 min en las demás (RNF-027). |
| `GET /legal-parameters?date=&key=` | `RegulatoryQueries.cs` | Los valores vigentes en una fecha para el tenant (HR, ADM, PAY, AUD): valor, vigencia, nivel, dirección, fundamento y el código de la versión de la que vienen. Nunca muestra las versiones ni sus aprobaciones. |
| `GET /platform/statutory-holidays?year=` | `RegulatoryQueries.cs` | Los días de descanso vigentes de un año, con las jornadas electorales (PLA, SUP). |
| Triggers de `plat` | `db/security/060_platform.sql` | `TR_RegulatoryParameterSet_Published`: una versión publicada no cambia ni se borra (error 51001). `TR_RegulatoryParameter_DraftOnly` y `TR_StatutoryHoliday_DraftOnly`: las filas y los días solo entran, cambian o salen de un borrador (51002). Aplican a todos, también al dueño de la base. |
| Permisos de SQL | `db/security/060_platform.sql` | `jornada_app_role` lee el catálogo, inserta versiones, filas y días, y solo actualiza `Status`, los dos aprobadores y `PublishedAtUtc` de una versión. Nunca borra. |
| `LegalParameter.View` | `PermissionMatrix` | El permiso de `GET /legal-parameters` con los roles de 07 (HR O, ADM A, PAY O, AUD O). 07 no le da código de permiso; se nombró aquí. |

### Decisiones

- **La primera aprobación cierra la versión.** Desde `PendingSecondApproval`, los triggers rechazan cualquier cambio a sus filas y días, así que la segunda persona aprueba exactamente lo que vio la primera.
- **SUPUESTO: una versión con sus dos aprobaciones sigue en `PendingSecondApproval` hasta su publicación.** 06 no tiene un estado "aprobada", y publicar es un acto aparte en 07 (`/publish`). La publica cualquier PLA, también una de las dos personas que aprobaron.
- **Un día de descanso está en una sola versión.** El índice único de 06 (fecha, clave, entidad) cruza las versiones: una corrección de un día lleva otra fecha, y un día que no cambia se queda en la versión que lo tiene. El comando lo comprueba antes de escribir y responde 409; si otra solicitud lo toma entre la comprobación y la escritura, la transacción del comando descarta también el borrador.
- **EF guarda sin `OUTPUT` en las tablas con triggers** (`HasTrigger`), porque SQL Server rechaza `OUTPUT` sin `INTO` en ellas. El cambio solo toca el *snapshot* del modelo; no hay migración.
- **SUPUESTO: sin fecha, `/legal-parameters` usa hoy en America/Mexico_City.** La zona de referencia del tenant llega con su organización (BLK-F1-002). Los parámetros cambian por día, así que la zona solo importa cerca de la medianoche.
- **SUPUESTO: las pruebas dan PLA y SUP con un doble de `IAssignedRoles`.** Un tenant nunca asigna un rol de plataforma y el *realm* de RF-PLT-006 no existe todavía, así que `RegulatoryEndpointsTests` agrega el rol a personas elegidas sobre la carga real de `org.RoleAssignment`. En producción, nadie puede llamar a los *endpoints* de plataforma hasta ese bloque. Mientras tanto, la clave de idempotencia de una persona de plataforma queda en el tenant de su sesión.
- **Quitar un día sin reemplazarlo** (una elección cancelada) sigue sin poder expresarse. Necesita una versión que retire días, y llega con su caso.

## 3. Trazabilidad

| ID | Dónde | Pruebas |
|---|---|---|
| RF-PLT-008 (almacenamiento y vigencia), RN-222, NRM-018 | `plat.Regulatory*`, `LegalCatalog`, `CatalogSnapshot` | `CatalogSnapshotTests`, `LegalCatalogTests`, `RegulatoryCatalogTests` (TST-079: valores por fecha, sets no publicados sin efecto, vigencia futura sin despliegue) |
| RF-TUR-012, NRM-025 (máximo semanal por año, semana que cruza) | `weekly_max_ordinary_hours`, `GetWeeklyAsync`, `WeekCrossing` | `WeekCrossingTests` y `CatalogSnapshotTests` (TST-017 parte, CP-17: 2,640 / 2,760 / 2,725 min) |
| RF-TUR-009 CA1, NRM-035, RN-048 | `holiday.*`, `plat.StatutoryHoliday`, `HolidayRule` | `HolidayRuleTests`, `RegulatoryCatalogTests.RF_TUR_009_CA1_…` |
| RNF-027 | `LegalCatalog.RefreshInterval` (5 min) | `LegalCatalogTests.A_publication_takes_effect_within_the_refresh_without_a_deployment` |
| RF-PLT-008 CA2 (doble aprobación, publicación sin despliegue) | `/platform/regulatory-parameter-sets`, `ApproveRegulatoryParameterSetHandler`, `PublishRegulatoryParameterSetHandler` | `RegulatoryEndpointsTests.RF_PLT_008_CA2_…` (borrador y una aprobación sin efecto, misma persona → 403, tercera aprobación → 409, publicada → vigente al momento solo en sus fechas) |
| RN-222 (una corrección es una versión nueva) | Código único, triggers de `plat`, un día en una sola versión | `RegulatoryEndpointsTests.RN_222_…`, `RegulatoryCatalogTests.The_triggers_keep_a_published_set_as_it_was_published_even_for_the_owner`, `…A_published_set_is_never_deleted_and_an_approved_one_no_longer_takes_rows` |
| API-Admin-Policies `/legal-parameters`, SEC-029 | `ListLegalParametersHandler`, `LegalParameter.View` | `RegulatoryEndpointsTests.SEC_029_…`, `Tst050Tests` (matriz y aislamiento) |
| SEC-004 (permisos por rol) | `060_platform.sql` | `RegulatoryCatalogTests.SEC_004_the_application_creates_drafts_and_moves_their_status_but_never_edits_or_deletes_the_catalogue` |
| AI-01 §4 invariante 7 | Ninguna constante legal en el código: valores y reglas de festivos en el catálogo | `LegalParameterKeys` solo nombra claves |

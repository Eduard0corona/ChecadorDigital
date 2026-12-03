# BLK-F1-001 — Catálogo normativo versionado

> **Estado (3-dic-2026):** en curso, en PR por partes.
>
> **Desviación del plan, aprobada por el dueño (3-dic-2026, "Adelantar F1"):** el bloque empieza antes de cerrar la compuerta F0→F1 (10 §5.3). Lo que falta de F0 depende del dueño: la suscripción de Azure para `dev` y `staging`, el spike BLK-F0-002, las cuentas de Apple y Google y la etiqueta de docs. Los bloques de F1 se siguen integrando en serie, en el orden de 10 §3, y la compuerta se cierra cuando lleguen esos pendientes.
>
> 1. **1a** (este PR): las tablas del catálogo en `plat`, la semilla literal de 01 §5 (set `LFT-2026-05`), los festivos del art. 74 de 2026–2030, las semillas en el *migrator*, `ILegalParameters` (versión vigente por fecha, semana que cruza un cambio y festivos) con caché de 5 min (§1).
> 2. **1b**: la doble aprobación de plataforma (`/platform/regulatory-parameter-sets`, `/platform/statutory-holidays`), `/legal-parameters` para el tenant, la validación de mejoras de nivel M (RN-221), los cálculos de RN-240–243 con el instrumento ficticio de CP-37 (TST-037) y el aviso a los tenants.
> 3. **1c**: UX-121 mínima (lista, nueva versión, aprobar).

## 1. El catálogo y su lectura (parte 1a)

| Pieza | Dónde | Qué hace |
|---|---|---|
| `plat.RegulatoryParameterSet`, `plat.RegulatoryParameter`, `plat.StatutoryHoliday`, `plat.AuthorityExportTemplate` | `Jornada.Modules.Platform/Persistence`, migración `AddRegulatoryCatalog` | Las entidades de 06. El JSON va en `nvarchar(max)` con `ISJSON(…, VALUE)`. Los códigos se comparan con intercalación binaria. Hay `CHECK` de estado, de nivel, de dirección, de vigencia no vacía y de aprobadores distintos, y un festivo local solo puede ser de una elección. Ninguna FK es en cascada: un set publicado nunca se borra. La plantilla de autoridad llega como tabla; sus filas, con BLK-F1-029. |
| `db/seed/plat/010_lft_2026_05.sql` | `db/seed/plat` | El set `LFT-2026-05` con las 92 filas de 01 §5 (§5.1–§5.4), transcritas literalmente con su fundamento, nivel y dirección. Es idempotente por `ParameterSet.Code` (06 §9.1): crea el set entero si no existe y, si existe, nunca escribe en él. Solo comprueba que sus filas siguen siendo las de la semilla; si no lo son (una semilla editada después de publicarse o una fila cambiada a mano), el despliegue falla con el error 50001, porque corregir el catálogo es un set nuevo. |
| `db/seed/plat/020_statutory_holidays.sql` | `db/seed/plat` | Los 38 días de 2026–2030: siete por año, el 1-oct-2030 y las elecciones federales del 6-jun-2027 y del 2-jun-2030 (`IsElection = 1`, por verificar con el INE). Funciona igual que la semilla del set; si los días no coinciden, falla con el error 50002. |
| `SeedScriptsReader` | `Jornada.DbMigrator` | Corre `db/seed/**` en una transacción, al final y solo si pasan las compuertas de RLS y de clasificación (06 §9.1). Cada semilla no hace nada en una base sin el esquema del catálogo. |
| `060_platform.sql` | `db/security` | `jornada_app_role` solo lee el catálogo. Ningún rol de la aplicación lo cambia todavía (las escrituras de la doble aprobación llegan con 1b). |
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

## 2. Trazabilidad

| ID | Dónde | Pruebas |
|---|---|---|
| RF-PLT-008 (almacenamiento y vigencia), RN-222, NRM-018 | `plat.Regulatory*`, `LegalCatalog`, `CatalogSnapshot` | `CatalogSnapshotTests`, `LegalCatalogTests`, `RegulatoryCatalogTests` (TST-079: valores por fecha, sets no publicados sin efecto, vigencia futura sin despliegue) |
| RF-TUR-012, NRM-025 (máximo semanal por año, semana que cruza) | `weekly_max_ordinary_hours`, `GetWeeklyAsync`, `WeekCrossing` | `WeekCrossingTests` y `CatalogSnapshotTests` (TST-017 parte, CP-17: 2,640 / 2,760 / 2,725 min) |
| RF-TUR-009 CA1, NRM-035, RN-048 | `holiday.*`, `plat.StatutoryHoliday`, `HolidayRule` | `HolidayRuleTests`, `RegulatoryCatalogTests.RF_TUR_009_CA1_…` |
| RNF-027 | `LegalCatalog.RefreshInterval` (5 min) | `LegalCatalogTests.A_publication_takes_effect_within_the_refresh_without_a_deployment` |
| SEC-004 (permisos por rol) | `060_platform.sql` | `RegulatoryCatalogTests.SEC_004_the_application_only_reads_the_catalogue` |
| AI-01 §4 invariante 7 | Ninguna constante legal en el código: valores y reglas de festivos en el catálogo | `LegalParameterKeys` solo nombra claves |

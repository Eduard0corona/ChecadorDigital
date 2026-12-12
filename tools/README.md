# tools/ — herramientas y gates de CI

Herramientas del repositorio que el CI de cada PR ejecuta como *gates* (BLK-F0-001). Todas usan **solo la biblioteca estándar de Python** (3.10 o superior; probadas con 3.13), escriben sus mensajes en español y siguen el mismo contrato de salida.

> No confundir con `docs/normative/v0.4/tools/`, que contiene los validadores del paquete normativo (`validate_contracts.py`, `check_doc_version.py`). Esas no se modifican aquí.

## Contrato de salida

| Código | Significado |
|---|---|
| `0` | Sin hallazgos (o gate sin registros que verificar, con un `AVISO` explícito). |
| `1` | Hay hallazgos, **o no se pudo verificar** (falta el restore/install, un archivo normativo cambió de formato, un registro inválido). Las herramientas **fallan cerradas**: nunca pasan en silencio. |
| `2` | Uso incorrecto de la línea de comandos (argumentos faltantes). |

Todas aceptan `--root DIR` (por defecto, la raíz del repositorio, es decir, la carpeta que contiene `tools/`) para ejecutarse sobre otro árbol, por ejemplo en las autopruebas.

## Resumen

| Herramienta | Qué verifica | Referencia | Job de CI |
|---|---|---|---|
| `check_banned_packages.py` | Sin MediatR, MassTransit, AutoMapper, FluentAssertions ni Polly directo | 05 §3.4 regla 4 | `CI Guards` → `banned-packages` |
| `check_rf_tests.py` | Una prueba `RF_XXX_NNN_CAn_...` por cada CA de cada RF declarado implementado | TST-090 | `CI Guards` → `rf-sec-gates` |
| `check_sec_tests.py` | Prueba `SEC_###_...`/`PRV_###_...` o evidencia fechada por cada SEC/PRV declarado implementado | TST-093 | `CI Guards` → `rf-sec-gates` |
| `check_conventional_commits.py` | Conventional Commits con ID de bloque y título de PR `[BLK-F#-###] Título` | AGENTS.md regla 8 | `CI Guards` → `conventions` |
| `check_expand_contract.py` | Las migraciones nuevas son aditivas (expand/contract); un borrado va en un PR contract posterior | ADR-016, 11 §5.5 | `CI Guards` → `conventions` |
| `tests/test_*.py` | Autopruebas de todo lo anterior | — | `CI Guards` → `tools-selftest` |

Autopruebas (sin red ni escritura en el repositorio; cada prueba usa un directorio temporal):

```bash
python3 -m unittest discover -s tools/tests -p "test_*.py"
```

## `check_banned_packages.py`

```bash
python3 tools/check_banned_packages.py [--root DIR] [--require-assets]
```

Script de Python (shebang `python3`). Prohíbe, sin distinguir mayúsculas:

| Paquete | Alcance | Motivo |
|---|---|---|
| `MediatR`, `MassTransit`, `AutoMapper`, `FluentAssertions` y sus `X.*` | cualquier forma (directa o transitiva) | pasaron a licencias comerciales en 2025 |
| `Polly`, `Polly.*`, `Microsoft.Extensions.Http.Polly` | **solo referencia directa**; el transitivo vía `Microsoft.Extensions.Http.Resilience` se permite | cuota de mantenimiento para referencias directas desde nov-2026 |

Fuentes revisadas: `Directory.Packages.props` y todo `*.csproj`/`*.fsproj`/`*.vbproj`/`*.props`/`*.targets`/`*.proj` (`PackageReference`, `PackageVersion`, `GlobalPackageReference`, `PackageDownload`, `DotNetCliToolReference`, `Reference`; se ignoran los comentarios XML y `Remove`), `packages.config`, `packages.lock.json` (Polly solo si es `Direct`), `.config/dotnet-tools.json`, directivas `#:package` de aplicaciones de un solo archivo y todo `project.assets.json` (en `obj/` o `artifacts/obj/`; paquetes resueltos, transitivos incluidos). Polly directo es hallazgo; Polly transitivo solo se admite si llega por `Microsoft.Extensions.Http.Resilience` (directo o vía `Microsoft.Extensions.Resilience` sin referencia directa). El recorrido ignora `node_modules`, `bin`, `obj` y `.git`, pero **no es una barrera**: además se revisa todo proyecto listado en un `.slnx`/`.sln` (aunque esté en una carpeta ignorada o bajo `docs/`), todo proyecto alcanzable por `<ProjectReference Include="...">` y los `Directory.Build.props`/`.targets` y `Directory.Packages.props` de sus carpetas ancestro. Los nombres de ítem y de atributo de MSBuild no distinguen mayúsculas (`<packagereference include=...>`). Una referencia de paquete con una propiedad sin resolver (`Include="$(Evil)"`) **no se puede verificar y falla** (`NO VERIFICABLE`); en `<Reference>` (ensamblados) se ignora. Una solución que lista un proyecto inexistente falla cerrada. **La garantía fuerte** contra un paquete prohibido, transitivo incluido, es la revisión de `project.assets.json` después del `restore` con `--require-assets` (job `backend`), que falla si algún proyecto no tiene el suyo; el escaneo estático del job rápido `banned-packages` cubre los casos directos.

Cada hallazgo sale como `archivo:línea: paquete prohibido 'X' (cómo). Regla ...`. Un `PackageVersion` de Polly (que solo fija una versión) produce un `AVISO`, no un fallo. Criterio de terminado del plan: un PR que agrega `MediatR` falla en CI.

## Gates de aceptación: `check_rf_tests.py` (TST-090) y `check_sec_tests.py` (TST-093)

Los bloques que implementan los requisitos aún no existen, así que los gates **no se ejercen sobre todo el catálogo**: solo sobre los IDs declarados *implementados* en un registro versionado. `SUPUESTO:` el registro se declara a mano (TST-090 dice "RF MVP con bloque terminado" y nada une aún el registro con el plan): es lo más simple que falla cerrado y que no inventa el estado de los bloques. `PREGUNTA ABIERTA:` ¿se deriva el registro de los bloques con merge? Sería un cambio de diseño de estas herramientas. Con el registro vacío pasan con un aviso explícito. El PR de un bloque agrega al registro los IDs que implementa **en el mismo PR** que agrega sus pruebas.

```bash
python3 tools/check_rf_tests.py  [--root DIR] [--registry ARCHIVO] [--requirements ARCHIVO] [--report]
python3 tools/check_sec_tests.py [--root DIR] [--registry ARCHIVO] [--catalog ARCHIVO] [--evidence-dir DIR] [--report]
```

`--report` imprime la cobertura global (la "cobertura implementada" de 11 §5.2.1) sin fallar por faltantes; solo falla si un archivo normativo no se puede analizar.

### Formato de los registros

`tools/gates/implemented-rf.txt` y `tools/gates/implemented-sec.txt`: una entrada por línea, `ID` o `ID BLK-F#-###`; `#` inicia un comentario; las líneas en blanco se ignoran.

```text
RF-MAR-005 BLK-F1-006   # el bloque es opcional y sirve de trazabilidad
RF-MAR-006
```

Un ID mal formado, duplicado o inexistente en 02 / 08 es un error con `archivo:línea`.

### RF: una prueba por cada CA

El parser extrae los CA directamente de `docs/normative/v0.4/specs/02-vision-y-requisitos.md` (`#### RF-XXX-NNN · Título` y `- **CAn:** ...`); si el formato cambia, falla con un mensaje que lo dice. Los CA marcados `(Fase 2)` o `(Futuro)` se **difieren** y no se exigen (se avisan). Para cada CA exigible debe existir una prueba **activa** nombrada `RF_<ÁREA>_<NNN>_CA<n>_<descripción>` bajo `tests/**`, `apps/**` o `packages/**`:

```csharp
// C# (xUnit v3): método con [Fact]/[Theory], o DisplayName
[Fact]
public async Task RF_MAR_005_CA1_DuplicateReturnsOriginalPunch() { /* ... */ }
```

```ts
// TypeScript (Vitest / Playwright): título de it()/test()
test('RF_MAR_005_CA2_rapid second punch is rejected', async () => { /* ... */ });
```

No cuentan: pruebas comentadas, atributos con argumentos de más de 16 KiB o sin cierre (se tratan como omitidos), `[Fact(Skip = ...)]`, `[Fact(Explicit = true)]`, `it.skip`, `it.todo`, `test.fixme`, `xit`, `skipIf`/`runIf`, un objeto de opciones que omite (`test('…', { skip: true }, fn)`, también `todo`/`fails` o la forma `{ skip }`; solo `false` literal no omite), opciones o títulos que no se pueden verificar (una variable, una llamada o una expresión entre paréntesis como segundo argumento, un objeto con spread `{ ...opts }`, claves calculadas `{ ['skip']: true }`, accesores `get skip()` o métodos abreviados `skip() { … }`, un título que sigue tras la comilla como `'RF_…' + x`, o un título que no cierra dentro de la ventana; las flechas con tipo de retorno, `(): void =>`, y las genéricas, `<T,>(x: T) =>`, sí cuentan como función), una llamada sin función (`test('…')`, que Vitest trata como pendiente), métodos auxiliares sin `[Fact]`/`[Theory]`, `describe(...)` por sí solo (tampoco `test.describe(...)`, `test.step(...)` ni los ganchos `test.beforeEach(...)` y similares de Playwright/Vitest), archivos en `node_modules`/`bin`/`obj`/`dist`, ni pruebas fuera de `tests/`, `apps/` y `packages/`. Extensiones: `.cs`, `.ts`, `.tsx`. **Límites conocidos:** la detección es textual, así que una prueba dentro de `describe.skip(...)`/`describe.todo(...)` o de un bloque `#if false` **cuenta como activa**, y también una que se omite en tiempo de ejecución desde su cuerpo (`ctx.skip()` de Vitest, `test.skip(condición)` de Playwright, `Assert.Skip`/`Assert.SkipWhen`/`Assert.SkipUnless` de xUnit v3): la revisión del PR debe rechazar esas omisiones en pruebas de un CA; un archivo de pruebas de más de 1 MiB que menciona IDs de RF/SEC se rechaza (falla cerrado) y los argumentos se analizan con ventanas acotadas para que el costo sea lineal.

### SEC/PRV: prueba o evidencia fechada

Para cada ID registrado basta **una** de dos cosas:

1. Una prueba activa nombrada `SEC_###_<descripción>` o `PRV_###_<descripción>` (mismas reglas de detección que arriba).
2. Evidencia fechada bajo `docs/security/evidence/`: un archivo **no vacío** cuya ruta (nombre o carpeta) contiene el ID (`SEC-001` o `SEC_001`) y una fecha `AAAA-MM-DD` válida, por ejemplo `docs/security/evidence/SEC-001_2026-12-01_modelo-de-amenazas.md` o `docs/security/evidence/2026-12-01/SEC-001.md`.

Si falta, el mensaje incluye el criterio D/C/E de 08 que hay que demostrar.

## `check_conventional_commits.py`

```bash
python3 tools/check_conventional_commits.py --base <sha> --head <sha> --pr-title "[BLK-F0-001] Título"
```

Valida `git log --no-merges base..head` (los commits de fusión se ignoran) y el título del PR. Requiere ambos commits en el clon (`actions/checkout` con `fetch-depth: 0`). Las referencias se validan y git se invoca sin shell.

| Elemento | Regla |
|---|---|
| Commit | `tipo(BLK-F#-###): descripción`; `!` antes de los dos puntos marca un cambio incompatible. |
| Tipos | `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `build`, `ci`, `chore`, `revert` (en minúsculas). |
| Ámbito | `BLK-F[0-4]-###` obligatorio, salvo el trabajo que no es de un bloque: `docs`, `ci` y `chore` van sin ámbito o con uno libre (`docs: clarify the README`, `docs(D52): record the decision`, `ci: make claude-review fail on drafts`); el ámbito `ci` con cualquier tipo (`fix(ci): pin the action`); y los ámbitos `deps`/`deps-dev` de Dependabot (`build(deps): ...`, `ci(deps): ...`; también con `chore`). Un ID de bloque mal escrito (`BLK-F0-01`, `blk-f0-001`) nunca pasa como ámbito libre. |
| Título del PR | `[BLK-F#-###] Título`. También se aceptan, sin bloque, los títulos de PR de `docs`/`ci`/`chore`, de `fix(ci)` y de Dependabot con la forma de un commit válido. |
| Reverts | `Revert "<asunto válido>"` (el que generan `git revert` y el botón de GitHub) es válido si lo revertido lo es; incluye el revert de un PR fusionado por *squash*, `Revert "[BLK-F#-###] Título (#N)"` (y el revert de ese revert). En el título del PR, `Revert "[BLK-F#-###] Título (#N)"`. |

Ejemplo correcto: `feat(BLK-F0-001): add root build props`. Cada error imprime el formato y un ejemplo.

## `check_expand_contract.py`

```bash
python3 tools/check_expand_contract.py --base <sha> --head <sha>
```

Revisa las migraciones de EF Core que cambiaron entre la base común y `--head` (`git diff base...head`, sin detección de renombres). Las migraciones corren antes del *swap* (05 §18.4), así que el código N-1 sigue en línea contra el esquema nuevo: toda migración nueva es aditiva (ADR-016 punto 5, 06 §9.1, 11 §5.5). Lee el C# sin compilarlo, en todo método de la migración que recibe un `MigrationBuilder`: `Up()`, un segundo `Up()` o un auxiliar, con cuerpo entre llaves o con `=>`. Los comentarios y las cadenas no cuentan, y `Down()` no se revisa.

| Hallazgo | Por qué rompe el código N-1 |
|---|---|
| `DropColumn`, `DropTable`, `DropSchema`, `DropSequence` | Todavía usa lo que se borra. |
| `RenameColumn`, `RenameTable`, `RenameSequence` | Usa el nombre anterior. |
| `AlterColumn` que cambia el tipo: CLR, tipo de columna, longitud, precisión, escala, `unicode`, longitud fija, `rowVersion`, o volverla calculada (`computedColumnSql`, `stored`) o al revés | Escribe con el tipo anterior (una columna calculada EF la rehace con `DROP` + `ADD`). Solo pasa **ensanchar** `varchar`, `nvarchar` o `varbinary` (`nvarchar(100)` → `nvarchar(200)` o `(max)`); un tipo o una longitud que no es un literal (una constante) nunca cuenta como ensanchar. |
| `AlterColumn` que vuelve `NOT NULL` una columna que admitía nulos, **aunque tenga valor por defecto** | EF escribe todas las columnas que mapea, así que manda `NULL` explícito y el valor por defecto no aplica. |
| `AddColumn` `NOT NULL` sin `defaultValue`, `defaultValueSql`, `computedColumnSql`, `rowVersion` ni identidad | Su `INSERT` no conoce la columna. |
| `Sql(...)` con `DROP` (de tabla, columna, esquema, secuencia, vista, función, procedimiento, tipo o sinónimo), `ALTER TABLE … DROP … COLUMN`, `ALTER COLUMN`, `sp_rename` o `ALTER SCHEMA … TRANSFER` | DDL destructivo. Para redefinir una vista o una función se usa `CREATE OR ALTER`. |
| `Sql(...)` cuyo argumento no es un literal (ni una concatenación de literales), o es una cadena interpolada con huecos `{...}` | **No verificable**: el SQL va escrito en línea. |
| El `MigrationBuilder` usado de otra forma que `migrationBuilder.Método(...)` (un alias, `?.` o pasado como argumento), o una llamada a un método que no es una operación de `MigrationBuilder` (un método de extensión) | **No verificable**: esconde las operaciones. Un método de la migración con `this MigrationBuilder` se revisa como los demás. |
| Un `.Designer.cs` nuevo con código de migración (un `Up()` o una clase que hereda de `Migration`) | Se revisa como la migración. El que genera EF (solo `[Migration]` y `BuildTargetModel`) no se revisa. |
| Un `.cs` dentro de una carpeta `Migrations` (a cualquier profundidad) que no tiene la forma `<14 dígitos>_<Nombre>.cs` ni es el *snapshot*, un `.cs` nuevo o editado en otra parte que declara una migración (`[Migration(...)]` o una clase que hereda de `Migration`), o uno que se llama `*ModelSnapshot.cs` pero declara una migración o trae su código | **No verificable**: EF descubre las migraciones por el atributo, no por el nombre del archivo. |
| Una migración que ya está en la base se edita, se borra o se renombra (su `.cs` o su `.Designer.cs`) | El esquema se corrige hacia adelante, con una migración nueva. El *snapshot* del modelo no se revisa. |

**PR "contract".** Un borrado legítimo va en un PR separado y **posterior** al que dejó de usar lo que se borra (11 §5.5). Con EF, el patrón es:
1. En el PR de *expand*, se quita la propiedad del modelo y se vacía el `Up()` generado. El *snapshot* queda sin la columna, pero la columna sigue en la base.
2. En un PR posterior, una migración escrita a mano la borra y lo declara con una línea de comentario:

```csharp
// expand-contract: contract after 20261201171012_StopUsingLegacy: Legacy dejó de leerse y escribirse en la versión anterior
```

`<MigrationId>` debe cumplir tres condiciones:
- ser una migración de la **misma carpeta** `Migrations`;
- estar **en la base** (fusionada antes que el PR);
- ser **anterior** a la que declara el contract.

El motivo es obligatorio.

**La declaración sola no basta: el gate comprueba contra el modelo de la base.** Lee el `*ModelSnapshot.cs` de esa carpeta en la base, que es lo que mapea el código N-1 y sigue en línea hasta el *swap*. El gate lee las columnas de `Property`, `PrimitiveCollection` y `ToJson`, y las de los tipos *owned* y complejos (`OwnsOne`, `OwnsMany`, `ComplexProperty`, `ComplexCollection`). Si el *snapshot* configura una tabla con cualquier otra llamada (`SplitToTable`, `ToView`, `HasData`…), los contracts sobre esa tabla salen **no verificables**. Cada operación del contract debe quedar fuera de lo que ese modelo usa:

| Operación del contract | Pasa si el modelo de la base… |
|---|---|
| `DropColumn`, `RenameColumn` | ya no mapea la columna (también como `Nav_Prop` de un tipo *owned*) |
| `DropTable`, `RenameTable` | ya no mapea la tabla |
| `DropSchema`, `DropSequence`, `RenameSequence` | ya no nombra el esquema o la secuencia |
| `AlterColumn` con cambio de tipo | ya mapea la columna con el tipo nuevo (o ya no la mapea) |
| `AlterColumn` a `NOT NULL` | ya la mapea como obligatoria (o ya no la mapea) |
| `AddColumn` `NOT NULL` sin valor por defecto | no mapea la tabla |
| `Sql(...)` destructivo | nunca: el contract usa la operación de EF equivalente, que sí se puede comprobar |

**Tampoco debe nombrarlo el SQL escrito a mano de la base.** El código N-1 usa columnas también desde el SQL de sus clases `*Reader` (05 §3.4 regla 5), y los scripts de `db/` corren en cada despliegue. Por eso un contract falla si, en la base, lo nombran:
- los literales de cadena del C# de `src/` fuera de las carpetas `Migrations`;
- los `.sql` de `db/`;
- o la definición vigente de una vista que mapea un *snapshot* de la base (`ToView`): el último `CREATE [OR ALTER] VIEW` de esa vista en las migraciones de la base, fuera de `Down()`. El código N-1 lee la vista, y la vista lee esas columnas.

El gate solo da por leída la definición de una vista si cada `Sql(...)` del método que la crea recibe un literal o varios unidos por `+` (sin huecos interpolados) y ningún literal con `VIEW` queda fuera de esos argumentos. Si la definición está en una constante, la arma otra llamada (`string.Concat`, `string.Format`, una variable) o una migración posterior vuelve a nombrar la vista de una forma que el gate no lee, todo contract sale NO VERIFICABLE.

La búsqueda es por palabra entera y sin distinguir mayúsculas. `[LastError]` y `outbox.OutboxMessage` cuentan, pero `@LastError` o `IX_X_LastError` no. Para una columna, solo cuenta un archivo que también nombre su tabla. Por último, una operación cuyo nombre, tabla o esquema no es un literal no se puede comprobar.

Por eso el PR que quita la propiedad del modelo y el que borra la columna no pueden ser el mismo. Lo que el contract cubre sale como `AVISO`, y lo que no cubre falla. Una declaración inválida también falla, igual que una carpeta sin *snapshot* en la base, y un contract nunca disculpa lo que no se puede verificar.

## Supuestos y límites

- `SUPUESTO:` `check_conventional_commits.py` deja pasar sin ID de bloque los commits y títulos de `docs`, `ci` y `chore` (ámbito libre o ninguno) y `fix(ci)`: es lo que `main` ya usa (de 46 commits reales, 33 se habrían rechazado con la regla estricta) y AGENTS.md regla 8 solo fija el formato para los commits de bloque. El dueño puede endurecerlo en `tools/check_conventional_commits.py` si prefiere un ámbito cerrado.
- `SUPUESTO:` `MediatR.*`, `Microsoft.Extensions.Http.Polly` (predecesor obsoleto de `Microsoft.Extensions.Http.Resilience`) se tratan según lo descrito arriba; el dueño puede ajustarlo en `check_banned_packages.py`.
- Las pruebas de aceptación se detectan en `.cs`, `.ts` y `.tsx`; flujos Maestro (`.yaml`), pruebas de IaC con PSRule o del verificador Python no se reconocen todavía: para SEC/PRV se cubren con evidencia fechada, y para RF habría que extender `tools/_gate_common.py`.
- `SUPUESTO:` el gate de expand/contract supone que cada versión fusionada en `main` se despliega en orden en cada entorno, así que la migración que una contract cita ya corrió con la versión anterior. `cd-backend.yml` (BLK-F0-009, pendiente de la suscripción de Azure) debe sostenerlo: nunca promover a un entorno una versión con contract sin haber desplegado antes la que la precede.
- La detección es textual (no compila): un nombre correcto dentro de una prueba que nunca se ejecuta (por ejemplo, un archivo fuera de cualquier proyecto de pruebas) no se detecta; el gate comprueba nombres, y que las pruebas pasen lo comprueban `dotnet test` y `pnpm -r test`.

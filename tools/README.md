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
| `check-banned-packages` | Sin MediatR, MassTransit, AutoMapper, FluentAssertions ni Polly directo | 05 §3.4 regla 4 | `CI Guards` → `banned-packages` |
| `check_licenses.py --ecosystem nuget\|npm` | Licencias permisivas en las dependencias resueltas | 05 §3.4 regla 4, SEC-050 | `CI Backend` y `CI Frontend` (después de restore/install) |
| `check_rf_tests.py` | Una prueba `RF_XXX_NNN_CAn_...` por cada CA de cada RF declarado implementado | TST-090 | `CI Guards` → `rf-sec-gates` |
| `check_sec_tests.py` | Prueba `SEC_###_...`/`PRV_###_...` o evidencia fechada por cada SEC/PRV declarado implementado | TST-093 | `CI Guards` → `rf-sec-gates` |
| `check_conventional_commits.py` | Conventional Commits con ID de bloque y título de PR `[BLK-F#-###] Título` | AGENTS.md regla 8 | `CI Guards` → `conventions` |
| `tests/test_*.py` | Autopruebas de todo lo anterior | — | `CI Guards` → `tools-selftest` |

Autopruebas (sin red ni escritura en el repositorio; cada prueba usa un directorio temporal):

```bash
python3 -m unittest discover -s tools/tests -p "test_*.py"
```

## `check-banned-packages`

```bash
python3 tools/check-banned-packages [--root DIR]
```

Archivo ejecutable **sin extensión** (shebang `python3`). Prohíbe, sin distinguir mayúsculas:

| Paquete | Alcance | Motivo |
|---|---|---|
| `MediatR`, `MassTransit`, `AutoMapper`, `FluentAssertions` y sus `X.*` | cualquier forma (directa o transitiva) | pasaron a licencias comerciales en 2025 |
| `Polly`, `Polly.*`, `Microsoft.Extensions.Http.Polly` | **solo referencia directa**; el transitivo vía `Microsoft.Extensions.Http.Resilience` se permite | cuota de mantenimiento para referencias directas desde nov-2026 |

Fuentes revisadas: `Directory.Packages.props` y todo `*.csproj`/`*.fsproj`/`*.vbproj`/`*.props`/`*.targets`/`*.proj` (`PackageReference`, `PackageVersion`, `GlobalPackageReference`, `PackageDownload`, `DotNetCliToolReference`, `Reference`; se ignoran los comentarios XML y `Remove`), `packages.config`, `packages.lock.json` (Polly solo si es `Direct`), `.config/dotnet-tools.json`, directivas `#:package` de aplicaciones de un solo archivo y `obj/project.assets.json` si existe (paquetes resueltos; para Polly solo las dependencias directas del proyecto). El recorrido ignora `node_modules`, `bin`, `obj` y `.git`, pero **no es una barrera**: además se revisa todo proyecto listado en un `.slnx`/`.sln` (aunque esté en una carpeta ignorada o bajo `docs/`), todo proyecto alcanzable por `<ProjectReference Include="...">` y los `Directory.Build.props`/`.targets` y `Directory.Packages.props` de sus carpetas ancestro. Los nombres de ítem y de atributo de MSBuild no distinguen mayúsculas (`<packagereference include=...>`). Una referencia de paquete con una propiedad sin resolver (`Include="$(Evil)"`) **no se puede verificar y falla** (`NO VERIFICABLE`); en `<Reference>` (ensamblados) se ignora. Una solución que lista un proyecto inexistente falla cerrada. **La garantía fuerte** contra un paquete prohibido, transitivo incluido, es la revisión de `obj/project.assets.json` después del `restore` (job `backend`); el escaneo estático del job rápido `banned-packages` cubre los casos directos.

Cada hallazgo sale como `archivo:línea: paquete prohibido 'X' (cómo). Regla ...`. Un `PackageVersion` de Polly (que solo fija una versión) produce un `AVISO`, no un fallo. Criterio de terminado del plan: un PR que agrega `MediatR` falla en CI.

## `check_licenses.py`

```bash
python3 tools/check_licenses.py --ecosystem nuget   # después de: dotnet restore Jornada.slnx
python3 tools/check_licenses.py --ecosystem npm     # después de: pnpm install --frozen-lockfile
# opciones: --root DIR  --policy ARCHIVO  --pnpm-json ARCHIVO (npm)  --nuget-cache DIR (nuget)
```

- **NuGet:** lee `obj/project.assets.json` de cada proyecto (los mismos que descubre `check-banned-packages`: recorrido, solución y `ProjectReference`) (paquetes resueltos, transitivos incluidos) y la licencia del `.nuspec` en la caché de NuGet: `license type="expression"` (SPDX), `type="file"` (reconocida por su contenido: MIT, Apache-2.0, BSD, ISC; cualquier mención de copyleft o de restricciones de uso —Commons Clause, Business Source License, "solo uso no comercial"— la descarta y queda como licencia desconocida) o `licenseUrl` con un mapeo conocido (`licenses.nuget.org`, `opensource.org`, `apache.org`). Todo lo demás es **licencia desconocida = hallazgo**.
- **npm:** ejecuta `pnpm licenses list --json` en la raíz. Incluye dependencias de desarrollo; los paquetes del propio workspace no se listan.
- **Falla cerrado:** si hay proyectos `.csproj` sin `obj/project.assets.json`, o un `package.json` sin `node_modules`, sale con `1` y pide el restore/install. Si el repositorio no tiene proyectos .NET (o workspace pnpm), avisa y sale con `0`: no hay nada que verificar.
- **Expresiones SPDX:** `OR` pasa si alguna alternativa es permitida; `AND` exige todas; `WITH` evalúa la licencia base.

### Política y excepciones: `tools/licenses/policy.json`

`allowed` lista las licencias SPDX aceptadas (MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, 0BSD, Unlicense, CC0-1.0, Zlib, BlueOak-1.0.0, BSL-1.0, CC-BY-3.0/4.0, MIT-0, Python-2.0, PSF-2.0). `PREGUNTA ABIERTA:` Hangfire 1.8 (LGPL-3.0) y QuestPDF Community, que el plan exige (ADR-012, ADR-014), no están en la lista: hará falta una excepción aprobada por el dueño cuando lleguen; `aliases` normaliza textos frecuentes ("Apache 2.0", "The MIT License"). Para aceptar un paquete concreto se agrega una **excepción** con paquete, versión exacta (sin comodines), justificación y fecha de aprobación del dueño:

```json
"exceptions": [
  {
    "ecosystem": "nuget",
    "package": "Ejemplo.Paquete",
    "version": "1.2.3",
    "justification": "Solo herramienta de build; el dueño aprobó la licencia MPL-2.0 el 2026-12-01.",
    "date": "2026-12-01"
  }
]
```

La versión es siempre exacta. El nombre admite un único `*` final (prefijo de al menos 3 caracteres) para cubrir las variantes por plataforma de un mismo paquete, por ejemplo `lightningcss-*`: pnpm solo instala las de la plataforma actual y la lista cambia entre macOS y Linux. Una excepción que ya no se usa produce un `AVISO` para retirarla. Las excepciones las aprueba el dueño: no se agregan sin su aprobación y cambios a la política requieren su revisión (`CODEOWNERS`).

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

No cuentan: pruebas comentadas, atributos con argumentos de más de 16 KiB o sin cierre (se tratan como omitidos), `[Fact(Skip = ...)]`, `[Fact(Explicit = true)]`, `it.skip`, `it.todo`, `test.fixme`, `xit`, métodos auxiliares sin `[Fact]`/`[Theory]`, `describe(...)` por sí solo, archivos en `node_modules`/`bin`/`obj`/`dist`, ni pruebas fuera de `tests/`, `apps/` y `packages/`. Extensiones: `.cs`, `.ts`, `.tsx`. **Límites conocidos:** la detección es textual, así que una prueba dentro de `describe.skip(...)`/`describe.todo(...)` o de un bloque `#if false` **cuenta como activa**; un archivo de pruebas de más de 1 MiB que menciona IDs de RF/SEC se rechaza (falla cerrado) y los argumentos se analizan con ventanas acotadas para que el costo sea lineal.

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
| Ámbito | `BLK-F[0-4]-###` obligatorio, salvo: `docs` y `chore` pueden ir sin ámbito (`docs: clarify the README`) y los ámbitos `deps`/`deps-dev` de Dependabot (`build(deps): ...`, `build(deps-dev): ...`, `ci(deps): ...`; también con `chore`). |
| Título del PR | `[BLK-F#-###] Título`. También se aceptan, sin bloque, los títulos de PR de `docs`/`chore` y de Dependabot con la forma de un commit válido. |
| Reverts | `Revert "<asunto válido>"` (el que generan `git revert` y el botón de GitHub) es válido si lo revertido lo es; en el título del PR, `Revert "[BLK-F#-###] Título"`. |

Ejemplo correcto: `feat(BLK-F0-001): add root build props`. Cada error imprime el formato y un ejemplo.

## Supuestos y límites

- `SUPUESTO:` `MediatR.*`, `Microsoft.Extensions.Http.Polly` (predecesor obsoleto de `Microsoft.Extensions.Http.Resilience`) y las licencias de atribución CC-BY-3.0/4.0, Python-2.0, PSF-2.0, BSL-1.0, BlueOak-1.0.0 y MIT-0 se tratan según lo descrito arriba; el dueño puede ajustarlo en `check-banned-packages` y `policy.json`.
- Las pruebas de aceptación se detectan en `.cs`, `.ts` y `.tsx`; flujos Maestro (`.yaml`), pruebas de IaC con PSRule o del verificador Python no se reconocen todavía: para SEC/PRV se cubren con evidencia fechada, y para RF habría que extender `tools/_gate_common.py`.
- La detección es textual (no compila): un nombre correcto dentro de una prueba que nunca se ejecuta (por ejemplo, un archivo fuera de cualquier proyecto de pruebas) no se detecta; el gate comprueba nombres, y que las pruebas pasen lo comprueban `dotnet test` y `pnpm -r test`.
- `check_licenses.py --ecosystem nuget` espera la ubicación predeterminada `obj/project.assets.json` de cada proyecto.

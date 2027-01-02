# Convenciones de trabajo

Cómo se ramifica, se hace commit, se abre un PR y se pasan los *gates* en Checador Digital (BLK-F0-001). Es la guía práctica de lo que dicen `AGENTS.md` (10 §4.1) y `CLAUDE.md`; si difieren, prevalecen esos archivos y, sobre ellos, el paquete normativo (`docs/normative/v0.4/specs/10-plan-de-implementacion.md` §4 y §5).

Los pasos que solo puede hacer el dueño en GitHub (protección de `main`, escaneo de secretos, Dependabot, la etiqueta `{{DOCS_TAG}}`) están en [`ajustes-del-repositorio.md`](ajustes-del-repositorio.md).

## 1. Un bloque, una rama, un PR en Draft

- Se trabaja **un bloque `BLK-*` a la vez** (10 §3), con sus dependencias ya fusionadas.
- **Rama:** `blk/<fase>-<###>-<slug>`, con la fase en minúsculas, tres dígitos y un `slug` en minúsculas, sin acentos y con guiones. Ejemplos: `blk/f0-001-monorepo-y-ci`, `blk/f1-013-sync-servidor`.
  - `SUPUESTO:` los PR de documentación sin bloque usan `docs/<slug>` y los de mantenimiento `chore/<slug>`; los de Dependabot, `dependabot/...`. El plan solo fija la rama de bloque.
- **Flujo *trunk-based*** (10 §1): ramas cortas desde `main` y PR hacia `main`. Nunca se hace push directo a `main`, force-push de ramas compartidas ni auto-merge.
- **PR siempre en Draft.** El dueño decide cuándo lo marca como listo y lo fusiona (*squash merge*). Los PR los abre la identidad del agente y el dueño los aprueba como `CODEOWNER` (10 §5.1, G4).
- **Título del PR:** `[BLK-<FASE>-###] <Título>`, por ejemplo `[BLK-F0-001] Monorepo, convenciones para agentes y CI de PR`.
- **Cuerpo del PR:** la plantilla [`.github/PULL_REQUEST_TEMPLATE.md`](../../.github/PULL_REQUEST_TEMPLATE.md) (resumen, trazabilidad, decisiones y `SUPUESTO:`, `PREGUNTA ABIERTA:`, migraciones, pruebas, checklist de gates, cambios a docs propuestos, autoverificación y rollback). Se llena completa; lo que no aplica dice "No aplica" y por qué.
- **Etiqueta `ready-for-owner`:** cuando el CI está en verde y la autoverificación del PR está completa (G1), se pide al dueño aplicarla. Es una etiqueta de GitHub que el dueño crea una vez (ver `ajustes-del-repositorio.md`).

## 2. Commits: Conventional Commits con ID de bloque

```text
tipo(BLK-F#-###): descripción en inglés, en imperativo
```

| Elemento | Regla |
|---|---|
| Tipos | `feat`, `fix`, `docs`, `test`, `refactor`, `perf`, `build`, `ci`, `chore`, `revert` (siempre en minúsculas) |
| Ámbito | `BLK-F[0-4]-###` obligatorio y en mayúsculas, con tres dígitos |
| Excepciones | `docs`, `ci` y `chore` pueden ir sin ámbito o con uno libre cuando el cambio no pertenece a un bloque (`docs: clarify the README`, `docs(D52): record the decision`, `ci: make claude-review fail on drafts`); `fix(ci)`; y los ámbitos `deps` y `deps-dev` de Dependabot (`build(deps): ...`, `build(deps-dev): ...`, `ci(deps): ...`) |
| Cambio incompatible | `!` antes de los dos puntos: `feat(BLK-F1-006)!: change punch contract` |
| Fusiones | Los commits de merge se ignoran |
| Reverts | El asunto que generan `git revert` y el botón de GitHub, `Revert "<asunto válido>"`, es válido si el asunto revertido lo es. Con *squash*, el commit revertido de un bloque es el título del PR con ` (#N)`, así que `Revert "[BLK-F#-###] Título (#N)"` también es válido (es el rollback de AGENTS.md regla 8); lo mismo vale para el título del PR |
| Idioma | Commits y código en inglés (AGENTS.md regla 2); documentación en español de México |

Correctos: `feat(BLK-F0-001): add root build props` · `fix(BLK-F1-013): reject replayed ClientPunchId` · `docs: clarify the README`.
Rechazados: `feat: add props` (falta el ámbito) · `Feat(BLK-F0-001): add props` (tipo en mayúscula) · `fix(blk-f0-001): x` (ámbito en minúsculas) · `chore(BLK-F9-001): x` (la fase 9 no existe).

Como el PR se fusiona con *squash*, en `main` queda el título del PR (`[BLK-F0-001] Título`). El *gate* revisa cada commit de la rama y el título; si un commit no cumple, se reescribe en **tu** rama de bloque (rebase interactivo o `git commit --amend`) y se sube con `git push --force-with-lease` solo a esa rama. Nunca a `main` ni a una rama compartida.

## 3. `SUPUESTO:` y `PREGUNTA ABIERTA:`

Ante una ambigüedad no se inventa (AGENTS.md regla 7): se elige **la opción más conservadora** (la que no pierde datos, no expone datos y no relaja seguridad), se marca y se pregunta.

- En el código o la configuración: `// SUPUESTO: <qué se asumió y por qué>` (en el comentario del formato del archivo).
- **Idioma de los comentarios** (AGENTS.md regla 2): el código fuente (`src/`, `tests/`, `packages/`, `apps/`) y sus comentarios van en inglés. Los archivos de configuración, de compilación y de CI son documentación operativa para el dueño y pueden comentarse en español o en inglés: hoy los de .NET, los workflows, `.gitignore` y `CODEOWNERS` están en español y los del workspace pnpm en inglés (`SUPUESTO:` de BLK-F0-001; unificarlos es un cambio de convención, no de funcionamiento). Los marcadores `SUPUESTO:` y `PREGUNTA ABIERTA:` se escriben siempre literales.
- En el PR: sección 3 (decisiones y `SUPUESTO:`) y sección 4 (`PREGUNTA ABIERTA:` con la opción que se asumió mientras tanto).
- Si el hallazgo es una contradicción o un error en `docs/normative/**`, **no se edita** en el PR de código: va en la sección 8 del PR ("Cambios a docs propuestos"). Un cambio normativo es un PR de documentación aparte, regenera `MANIFEST.json` y `CHECKSUMS_SHA256.txt` con `python3 docs/normative/v0.4/tools/validate_contracts.py --update-manifest` y debe terminar en `VALIDATION_OK`.

## 4. Gates de revisión (resumen de 10 §5)

| Gate | Quién | Qué se verifica | Salida |
|---|---|---|---|
| **G0 Listo para empezar** | Dueño | Dependencias con merge; IDs resueltos en la versión de docs; preguntas abiertas respondidas o asumidas por escrito | Bloque "en curso" |
| **G1 PR Draft verde** | Agente + CI | CI completo verde; autoverificación; checklist de 10 §5.2 marcada por el agente | PR Draft con etiqueta `ready-for-owner` |
| **G2 Revisión del dueño** | Dueño | Lectura del diff con 10 §5.2; casos borde; nombres del glosario; pruebas que de verdad prueban | Comentarios; máximo 2 rondas (a la 3.ª se replantea el bloque) |
| **G3 Verificación desplegada** | Dueño | Despliegue en `dev` (o `staging` si toca infraestructura, seguridad o integridad); *smoke*; revisión visual en 360 px y 1280 px | Evidencia en el PR |
| **G4 Merge** | Dueño | Aprobación como `CODEOWNER` y *squash merge* | Bloque cerrado |

Los *gates* por fase (F0 → F1, F1 → piloto, ...) están en 10 §5.3. El de F0 → F1 incluye "CI de PR ≤ 15 min (p50)" y "`docs/` etiquetados con `{{DOCS_TAG}}` y `check_doc_version.py` verde".

## 5. Cómo correr cada *gate* en local

Desde la raíz del repositorio. Requisitos: .NET SDK 10.0.404 o un parche posterior de la banda 10.0.4xx (`global.json`), Node 24 (`.nvmrc`), pnpm 10, Python 3.10 o superior, y PyYAML y `openapi-spec-validator` (solo para validar los docs: `python3 -m pip install --require-hashes -r tools/requirements.txt`). Código de salida `0` es éxito; `1`, hallazgos. Las herramientas de `tools/` **fallan cerradas**: si no pueden verificar algo (por ejemplo, falta el `restore`), salen con `1` en lugar de pasar en silencio. Detalle en [`tools/README.md`](../../tools/README.md).

| Qué verifica | Comando | Notas |
|---|---|---|
| Restauración | `dotnet restore Jornada.slnx --locked-mode` | Falla si la resolución difiere de `packages.lock.json` (SEC-053); tras cambiar un paquete, `dotnet restore Jornada.slnx` sin la opción y subir los lockfiles. Antes de compilar y de correr el gate de paquetes prohibidos sobre lo resuelto |
| Compilación sin advertencias | `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | `TreatWarningsAsErrors` ya está en `Directory.Build.props` |
| Pruebas .NET | `dotnet test --solution Jornada.slnx -c Release --no-build` | xUnit v3 sobre Microsoft.Testing.Platform (modo nativo de .NET 10) |
| Vectores de `jornada-ledger/v1`, `jornada-audit/v1`, `jornada-anchor/v1`, del paquete probatorio, su firma, el reporte de `jornada-verify` y la raíz de plataforma `jornada-platform-anchor/v1` (TST-043, TST-044, TST-045) | `python3 -I tests/Jornada.Verifier.Tests/python/jornada_ledger_ref.py check-vectors tests/Jornada.Verifier.Tests/vectors/v1` (y lo mismo con `vectors/audit-v1`, `vectors/anchor-v1`, `vectors/package-v1`, `vectors/signature-v1`, `vectors/verify-v1` y `vectors/platform-anchor-v1`) | Verificador Python de referencia, solo biblioteca estándar; la implementación C# los comprueba en las pruebas .NET (`Jornada.Verifier.Tests`) |
| Dependencias npm | `pnpm install --frozen-lockfile` | Falla si `pnpm-lock.yaml` no coincide con los `package.json` |
| Tipos, lint y pruebas | `pnpm -r typecheck` · `pnpm -r lint` · `pnpm -r test` | Un script por paquete del workspace |
| Formato | `pnpm run format:check` | Para corregir: `pnpm run format` |
| Paquetes prohibidos (05 §3.4 regla 4) | `python3 tools/check_banned_packages.py` | MediatR, MassTransit, AutoMapper, FluentAssertions y Polly directo |
| Una prueba por CA de RF (TST-090) | `python3 tools/check_rf_tests.py` | Solo los RF del registro `tools/gates/implemented-rf.txt`; con el registro vacío pasa con un aviso |
| Prueba o evidencia por SEC/PRV (TST-093) | `python3 tools/check_sec_tests.py` | Registro `tools/gates/implemented-sec.txt`; evidencia fechada en `docs/security/evidence/` |
| Commits y título del PR | `python3 tools/check_conventional_commits.py --base "$(git merge-base origin/main HEAD)" --head HEAD --pr-title "[BLK-F0-001] Título"` | Necesita `origin/main` en tu clon |
| Autopruebas de las herramientas | `python3 -m unittest discover -s tools/tests -p "test_*.py"` | Sin red; escriben solo en directorios temporales |
| Paquete normativo | `python3 docs/normative/v0.4/tools/validate_contracts.py` | Debe terminar en `VALIDATION_OK`; incluye referencias, matriz 12, manifiesto y checksums |
| Versión de la documentación | `python3 docs/normative/v0.4/tools/check_doc_version.py` | Falla si aparece una etiqueta `docs-vX.Y` escrita a mano |

Al terminar un bloque que implementa RF, SEC o PRV, el **mismo PR** agrega los IDs a `tools/gates/implemented-rf.txt` o `implemented-sec.txt` junto con sus pruebas.

`SUPUESTO:` los gates TST-090 y TST-093 operan sobre esos registros declarados a mano, no sobre el estado de los bloques fusionados (TST-090 dice "RF MVP con bloque terminado"; nada une aún el registro con el plan). Es lo más simple que falla cerrado y que no inventa el estado de los bloques; si el dueño prefiere derivar el registro del plan, es un cambio de diseño de `tools/` (véase la `PREGUNTA ABIERTA` correspondiente en el PR de BLK-F0-001). BLK-F0-001 es la excepción a "el mismo PR": sus SEC-037, SEC-050 y SEC-053 dependen de ajustes de GitHub que solo hace el dueño; se registran, con evidencia fechada en `docs/security/evidence/`, cuando el dueño complete [`ajustes-del-repositorio.md`](ajustes-del-repositorio.md) (sección 9).

**Límites conocidos de los gates** (están en `tools/README.md`): la detección de pruebas es textual, de modo que una prueba dentro de `describe.skip(...)` o de un bloque `#if false` cuenta como activa, igual que una que se omite en tiempo de ejecución desde su cuerpo (`ctx.skip()`, `test.skip(condición)` de Playwright, `Assert.Skip*` de xUnit v3); las referencias `Include="$(Propiedad)"` en referencias de paquetes se reportan como no verificables y se escribe el nombre literal. La garantía fuerte contra un paquete prohibido es el paso posterior al `restore` (`check_banned_packages.py --require-assets`: lee los `project.assets.json`, con los transitivos, y falla si a algún proyecto le falta), no el escaneo estático previo.

**Telemetría en local:** `dotnet test` con xUnit v3 arrastra `Microsoft.Testing.Extensions.Telemetry` y `Microsoft.ApplicationInsights`, que envían telemetría de uso de las herramientas a Microsoft (el CI la desactiva). En tu máquina define `DOTNET_CLI_TELEMETRY_OPTOUT=1` y `TESTINGPLATFORM_TELEMETRY_OPTOUT=1` (AI-01 §4, invariante 10: sin telemetría con datos personales; esta no los lleva, pero conviene apagarla).

## 6. Qué hace cada workflow (`.github/workflows/`)

Ningún workflow filtra por `paths:`: sus jobs son *checks* requeridos de `main` y un workflow omitido nunca reporta su check (el PR quedaría bloqueado). Todos corren con permisos de solo lectura y cancelan la ejecución anterior de un mismo PR.

| Workflow (nombre) | Archivo | Job(s) = check requerido | Qué hace |
|---|---|---|---|
| **CI Docs** | `ci-docs.yml` | `Docs (paquete normativo, pins, separación docs/código)` | actions e imágenes fijadas (`check-pins.py`), el paquete normativo no se mezcla con código, `validate_contracts.py` (0 referencias rotas, matriz 12 al día, manifiesto, checksums y fragmento OpenAPI; debe terminar en `VALIDATION_OK`) y `check_doc_version.py` |
| **CI Backend** | `ci-backend.yml` | `Backend (restore, build, pruebas)` | restore → paquetes prohibidos (ya resueltos) → build `-warnaserror` → pruebas, con caché de NuGet |
| **CI Frontend** | `ci-frontend.yml` | `Frontend (install, typecheck, lint, pruebas, build)` | `pnpm install --frozen-lockfile` → typecheck → lint → pruebas → formato, con caché de pnpm |
| **CI Frontend** | `ci-frontend.yml` | `E2E web (Playwright + axe)` | SQL Server 2022, migraciones, siembra de la cuenta de prueba, `Jornada.Identity` y `Jornada.Api` con HTTPS, y Playwright + axe sobre el inicio de sesión web con MFA (BLK-F0-006; [`tests/e2e/README.md`](../../tests/e2e/README.md)) |
| **CI Mobile** | `ci-mobile.yml` | `Mobile (typecheck, Jest, permisos TST-077)` | install filtrado a `@jornada/mobile...` → typecheck → Jest → `check:permissions` (TST-077, PRV-014, SEC-041: lista de permisos, sin respaldo y solo HTTPS en la configuración nativa que Expo resuelve para la variante de release; BLK-F0-011) |
| **CI Guards** | `ci-guards.yml` | `Paquetes prohibidos`, `rf-sec-gates`, `conventions`, `tools-selftest` | paquetes prohibidos; gates TST-090 y TST-093; commits y título del PR (solo en PR); autopruebas de `tools/` |
| **Claude Code Review** | `claude-code-review.yml` | `claude-review` | revisión de seguridad y de código por agentes de IA en los PR marcados como listos (D52); en borrador termina en rojo a propósito. **No hay CodeQL ni escáner de licencias en el CI** (D52) |
| **License watch** | `license-watch.yml` | — (programado; en un PR solo sus pruebas) | revisión semanal por IA de cambios de licencia de las dependencias directas (05 §3.4.1) |
| **Verificador publicable** | `verifier-release.yml` | — (solo a mano, `workflow_dispatch`; no corre en los PR ni es un check) | los seis binarios autocontenidos de `jornada-verify`, la herramienta `.nupkg` y `SHA256SUMS` como artefacto del run, con humo en Windows, macOS y Linux; no publica ni firma nada ([BLK-F1-031 §16](blk-f1-031-verificador.md#16-parte-31i-material-publicable-sin-publicar)) |
| **Dependabot** | `dependabot.yml` | — (no es un check) | PR semanales (lunes 06:00, hora de Ciudad de México) para NuGet, npm, pip (PyYAML, `openapi-spec-validator` y sus transitivas de `tools/requirements.txt`) y GitHub Actions, con menores y parches agrupados y cuarentena de 3 días |

Reglas que el CI hace cumplir y que conviene conocer antes de abrir el PR:

- **Un PR que agrega `MediatR` (o cualquier paquete prohibido) falla** en `Paquetes prohibidos` y, si es transitivo, en el paso de paquetes prohibidos resueltos de `Backend`.
- **Licencias (D52, 05 §3.4.1):** no hay escáner en el CI. Una dependencia nueva, o con versión mayor, se declara y se justifica en el PR con su licencia SPDX (sección 3), contra la lista de 05 §3.4.1, y su versión va en `Directory.Packages.props` o en el `package.json`/catálogo de pnpm; la revisan el dueño y la revisión por agentes. `license-watch.yml` vigila después los cambios de licencia.
- **Acciones de GitHub fijadas por SHA** de commit (con el número de versión en un comentario); Dependabot actualiza ambos.
- **Presupuesto de tiempo:** el CI de un PR vacío debe tardar ≤ 8 min (criterio de terminado de BLK-F0-001); el gate de fase F0 → F1 pide ≤ 15 min (p50).

### 6.1 Diagnóstico de SQL Server cuando falla `Backend` (#541, #606)

Solo observa: no cambia candados, tiempos, reintentos, pruebas ni código de producción. Las bases son sintéticas. Si el job falla, y solo si pasó el canario de redacción, se suben dos artefactos por 7 días:
- `sql-diagnostico`: la proyección con lista blanca;
- `sql-errorlog-no-certificado`: los `errorlog*` crudos de #541, fuera de la garantía. Si uno no se puede leer o decodificar como UTF-16LE, se excluye.

**Salida de `dotnet test`.** Se captura en un archivo, que se borra al terminar, y no llega al log de Actions: el log solo muestra el resumen seguro. Lo que una prueba escribe con `TestOutputHelper` no se publica nunca, salvo esas líneas `diagnosis-probe:`; por eso el diagnóstico de SEC-006 va a su propio archivo. `tools/ci/diag-redaction-check.sh` la revisa junto con las dos carpetas. Busca el marcador en ASCII/UTF-8 y en UTF-16LE leyendo archivos completos, sin `grep -q` en una tubería. Si lo encuentra, borra todo antes de publicar y falla. Siempre imprime solo un resumen seguro, sobre la salida sin secuencias ANSI ni retornos de carro (`dotnet test` corre además con `--no-ansi`): las pruebas `failed`/`skipped` (de una fila de `[Theory]`, el método con sus argumentos reemplazados por `(…)`), los marcos `at … in …:N` (con o sin `line`), el tipo de la excepción (nunca su mensaje; también en la forma `Xunit.MicrosoftTestingPlatform.XunitException: Tipo : …`), las líneas `diagnosis-probe:` que una prueba escribe a propósito, solo con su forma exacta (`stage=<etapa de la lista>; type=<identificador>; numbers=<número:clase,…>`; una línea de otra forma no se publica) , los totales y las pruebas más lentas (`slowest <ms> <nombre>`, 25 por omisión, `DIAG_SLOWEST` entero de 1 a 100; `dotnet test` corre con `--output Detailed`, que imprime la duración de cada prueba aprobada). De cada línea se proyecta, antes de cualquier otro paso, solo el nombre, una marca de fila de `[Theory]` (que se muestra como `(…)`) y la duración; los argumentos no se copian ni a un archivo intermedio. Las unidades se leen token por token; una línea que no casa se cuenta como omitida. El encabezado dice las filas leídas y omitidas y, si las pruebas no terminaron, que el ranking es parcial; el resumen dice también los bytes de la salida capturada. Publica también la suma por clase de prueba (`class <ms> <clase> <pruebas>`, hasta 40, sobre las mismas filas ya proyectadas del ranking: nombre y milisegundos, nunca los argumentos): en xUnit cada clase es su propia colección y sus pruebas corren en serie, así que la suma aproxima lo que tarda la clase, sin su fixture ni la espera por hilos; son duraciones observadas agrupadas por el prefijo del nombre (no por ensamblado) y no un inventario completo: el encabezado reconcilia filas agrupadas y no agrupables, y sin ninguna fila agrupable declara la cobertura desconocida. Orienta un reparto de las pruebas de integración si se decide hacerlo, pero no basta para elegir todas las clases: eso exige el inventario de descubrimiento del ensamblado en el mismo SHA (decisión del dueño: medir por clase antes de repartir; recomendación técnica del asistente autorizado por Eduardo, comentario 8292816744). Publica también el tiempo de pared de cada ensamblado de pruebas (`assembly <ms> <nombre> <passed|failed>`, de la línea con que MTP cierra cada uno; solo el nombre, nunca la ruta): los ensamblados corren en paralelo, y el más largo es solo una cota inferior del tramo de pruebas, no su tiempo de pared (pueden empezar en momentos distintos y hay fases fuera de ellos: restore, build, fixtures, SQL y el propio diagnóstico). El encabezado dice los cierres leídos, los omitidos y si se muestran solo 50; si las pruebas no terminaron, que la lista es parcial y solo trae los que cerraron. Los ensamblados que arrancaron (`Running tests from …`) y no cerraron se dicen por nombre (`assembly-unfinished <nombre>`), sin ruta y sin inferir su resultado; si la salida no dice cuáles arrancaron, el inventario se declara desconocido (recomendación técnica del asistente autorizado por Eduardo, comentario 8287120925). El ranking es orientativo: con pruebas en paralelo la suma de duraciones no es el tiempo de pared (recomendación técnica del asistente autorizado por Eduardo, comentario 8285320681). Una línea `failed` que la lista blanca no puede mostrar se cuenta (`failed lines not shown: N`), nunca se imprime. Los mensajes de las aserciones no se publican: para verlos, se corre la prueba en local. `dotnet test` tiene su propio límite (`tools/ci/run-tests-with-budget.sh`; recomendación técnica del asistente autorizado por Eduardo, comentario 8276268078): lo que queda de los 90 min del job menos 8 min de reserva y los 60 s de gracia de `--kill-after`. Si ese presupuesto no es mayor que 0, las pruebas no corren (código 98, «presupuesto agotado antes de las pruebas»), porque `timeout 0s` las dejaría sin límite; si lo alcanzan, terminan con 124 (TERM) o 137 (KILL). El log registra por separado la duración de las pruebas y la de la instrumentación posterior. `SUPUESTO:` 8 min alcanzan para el canario, la subida, el contrato OpenAPI y el verificador Python; el timeout global del job no cambia (recomendación 8273325462).

**Clases largas de integración.** En xUnit las pruebas de una clase corren en serie, así que una clase muy larga es el piso del ensamblado. `StructureEndpointsTests` (188 pruebas, 2 228–2 557 s en serie en dos corridas) se dividió en 69 clases, una por archivo (`StructureEndpoints<Tema>Tests`), que derivan de la clase abstracta `StructureEndpointsTests`: esta conserva solo las utilidades compartidas (`private protected`) y el fixture de SQL del ensamblado, así que ninguna prueba se hereda dos veces. Las pruebas, su número y sus filas de `[Theory]` no cambian (inventario de descubrimiento igual antes y después: 1 663 casos, 188 métodos, sin duplicados); cada prueba sigue levantando su propio servidor de identidad y su API (decisión del dueño «Dividir en clases»). Una clase nueva de integración que crezca así se divide igual.

**Diagnóstico SQL aislado.** El job `diagnostico-sql` de `ci-backend.yml` corre solo los casos con `Trait("Diagnostico", "BLK-F0-004")` del proyecto de integración, con el mismo SDK, el mismo contenedor efímero, la salida capturada, el canario y un presupuesto propio (25 min menos 3 de reserva). Da en minutos la etapa y el tipo de un fallo de esos casos, sin esperar la corrida completa; no la sustituye, no es un check requerido y no sube artefactos (recomendación técnica del asistente autorizado por Eduardo, comentario 8279766873).

**Publicación que falla cerrada** (misma recomendación 8276268078). Con las pruebas ya terminadas, se detiene el muestreador y se espera a que muera; si sigue vivo, no se publica nada. El canario copia las carpetas a un snapshot cerrado, revisa esa copia y solo esa copia se sube, así que una escritura tardía no llega al artefacto.
- La carpeta certificada solo admite su inventario: `xevents.txt`, `ring-buffers.txt`, `sql-errors.txt`, `wait-stats.txt`, `server.txt`, `sql-image.txt`, `sec006.txt` y `runner-load.txt`. Un `errorlog*` va siempre a la no certificada, y cualquier otro archivo hace fallar cerrado. Solo se copian archivos regulares: un enlace simbólico (también roto), un FIFO, un dispositivo o un subdirectorio no se sigue ni se lee (en la certificada falla cerrado; en la no certificada se excluye); la copia y la inspección están acotadas en bytes (`DIAG_MAX_BYTES`, 64 MiB; la salida de `dotnet test`, `DIAG_MAX_OUTPUT_BYTES`, 1 GiB) y tiempo, y los diagnósticos dicen categorías y cuentas, nunca un nombre de archivo (recomendación técnica del asistente autorizado por Eduardo, comentario 8276803523 de #610). El canario solo afirma que el marcador sintético no apareció en lo revisado, nunca que no haya secretos.
- Cada inspección da encontrado, ausente o fallida; en el último caso se registran el paso y su código, nunca el contenido. Una inspección fallida (lectura, `grep`, `iconv`, `tail`, `sed` o copia) en la certificada o en la salida borra el snapshot y no publica nada (código 4); un `errorlog*` que no se puede inspeccionar se excluye.
- Si las pruebas no terminaron (98, 124 o 137) o falta su salida, la evidencia limpia se sube como parcial, con `PARCIAL-NO-CERTIFICADO.txt` y sin la línea «sin marcador». El resumen dice si la cancelación ocurrió sin ninguna prueba fallida.

El paso termina con el código de `dotnet test` si falló y, si no, con el del canario. Sus autopruebas están en `tools/tests/test_diag_redaction_check.py` y `tools/tests/test_run_tests_with_budget.py` (`tools-selftest`).

**Sin secretos.** El lote que firma los procedimientos de `retention` (`RetentionProceduresReader.CreateAndSign`) lleva una contraseña aleatoria en SQL dinámico, y los eventos, el XML de bloqueos y deadlocks, los planes, `inputbuf`, `sql_text` y los mensajes de error pueden traerlo. Por eso nada de eso sale crudo: `SqlDiagnostics` lo lee en memoria y exporta solo una proyección con lista blanca. Cada celda debe ser un número, una hora UTC, un código hexadecimal corto o un identificador; cualquier otra se reemplaza por `[omitted]` y se cuenta. De los errores salen `Number`, `State`, `Class` y `LineNumber`, nunca el mensaje.

| Archivo | Quién lo escribe | Qué tiene |
|---|---|---|
| `errorlog*` (no certificado) | `SqlServerFixture.DisposeAsync` (#541) | log de errores del servidor: caídas del contenedor, `kill state`, `RESTORE` abortado |
| `xevents.txt` | sesión `JornadaDiagnostics` (`SqlServerFixture.Diagnostics.cs`) | por evento: hora, tipo, número, severidad, estado, duración, modo de candado, base, objeto, índice, `spid` bloqueado y bloqueador, espera y `tsql_frames` (nivel y línea de cada marco del lote, sin texto). Eventos: `blocked_process_report` (más de 10 s), `xml_deadlock_report`, `attention` (el cliente expiró) y `error_reported` 15000–15999 o severidad ≥ 17 |
| `ring-buffers.txt` | ídem | `RING_BUFFER_SECURITY_ERROR` y `RING_BUFFER_EXCEPTION`: `spid`, error, severidad, estado, `ErrorCode` y nombres de API |
| `sql-errors.txt` | ídem (excepciones de primera oportunidad) | cada `SqlException` de clase ≥ 17, de número 15000–15999 o lanzada bajo `RetentionProceduresReader`, en cada marco de nuestro código que la relanza (`Tipo_Método` y línea de C#), con todos sus errores |
| `wait-stats.txt`, `server.txt`, `sql-image.txt` | ídem y el CI | top 30 de `sys.dm_os_wait_stats`, versión y CU del servidor, imagen y *digest* |
| `sec006.txt` | SEC-006 (`LedgerTests`, con `DiagnosticFile`) | ver abajo; como máximo 2 000 líneas, y si se corta, `partial: truncated` |
| `runner-load.txt` | paso "Muestreador de carga del runner" | cada 10 s: hora UTC, `uptime`, `vmstat` y, de `docker stats`, solo CPU, memoria, E/S y procesos. `nproc` y `lscpu` quedan en el log del paso |

**SEC-006** escribe en `sec006.txt`, en la carpeta certificada `sql-diagnostico` (si no existe `JORNADA_SQL_LOG_DIR`, como en local, no escribe nada). Cada fila pasa por la lista blanca, y las escrituras concurrentes se serializan con un candado. Si falla una escritura, la línea se pierde pero el resultado de la prueba no cambia. A la salida de la prueba solo van contadores. El archivo tiene:
- una fila `batch` por lote: trabajador, lote, ordinal, inicio, fin y duración en ms;
- si un lote expira, una fila `failure` por cada error del `SqlException`: lote, `n` en curso, duración, fase (`save` si viene dentro de un `DbUpdateException`, del `SaveChanges`; si no, `ledger` con el método y la línea del marco más interno de `IntegrityLedger` en la traza, que distinguen la búsqueda de la cabeza de `FindAsync`, u `other` si no hay marco de `IntegrityLedger`, p. ej. el `BEGIN` o el `COMMIT` de la unidad de trabajo), número, estado, clase y línea del error, método y línea del marco;
- una sola vez, tras una fila `watch`, si un lote pasa de 10 s: `dm_exec_requests`, `dm_os_waiting_tasks` y `dm_tran_locks` de su base (con objeto e índice), `dm_os_schedulers` y los operadores del plan bloqueado (operador, tabla e índice).

**TST-066: cómo leer la fase.** En `sql-errors.txt`, la línea de C# del marco `RetentionProceduresReader_ApplyAsync` dice qué lote falló: en `main` 7080e353, la 95 es `DropCertificate`, la 104 las definiciones de los procedimientos, la 107 `CreateAndSign` y la 111 los `GRANT EXECUTE` (las líneas cambian si se edita el archivo). El marco de `RetentionProceduresReader_RunAsync` siempre da la misma línea, la de `ExecuteNonQueryAsync`, y no identifica el lote. En `xevents.txt`, `tsql_frames` da la línea del lote externo: la 2 es `CREATE CERTIFICATE`, las siguientes `CREATE USER`, `REVOKE` y los `GRANT`, luego un `ADD SIGNATURE` por procedimiento y la última `REMOVE PRIVATE KEY`. No se declara ninguna causa. Si hace falta más precisión, se propone, en un PR aparte, etiquetar las sentencias del lote en `src/`.

**Límites.** Cada lectura se detiene a las 5 000 filas, 8 MB de texto crudo o 20 s, y lo dice con una línea `partial: truncated by rows|bytes|time`. Cada fila cruda (su XML) vive solo mientras se proyecta. `xevents.txt` empieza con `capture active|inactive`: una tabla vacía con la captura activa significa que no hubo eventos, no que faltó la captura.

**Solo la instancia efímera.** La sesión y `blocked process threshold` se activan solo si el servidor se identifica como el contenedor que la fixture creó (`MachineName` = id del contenedor, y no es Azure SQL). `blocked_process_report`, `attention` y `error_reported` se filtran a las bases de usuario (`database_id > 4`), que en ese contenedor solo son las de las pruebas; `xml_deadlock_report` no se filtra por base (un deadlock en una base del sistema del contenedor también se captura). El destino guarda hasta 5 archivos de 20 MB: el actual y 4 de rollover. La sesión se quita y la configuración se restaura al terminar, incluso si la suite falla. No se da ningún privilegio nuevo al host de la aplicación.

**Pruebas del diagnóstico** (`SqlDiagnosticsTests`, en la suite normal, así que corren en el CI de cada PR):
- **Reproducción controlada (< 1 s).** En una tabla sintética vacía con la clave de `ChainHead`, la primera búsqueda de una cabeza queda abierta como barrera. La segunda, de otra cabeza, espera `LCK_M_RS_U`; antes de liberar, se comprueba `KEY RangeS_U` concedido y en espera. Con las dos cabezas ya existentes, no hay candado de rango ni espera. Usa `LOCK_TIMEOUT` de 5 s y hace rollback y borra la base.
- **Redacción, en memoria.** Eventos, *ring buffers* y planes con un marcador `DIAGSECRET<guid>` con forma de identificador (que la lista blanca de una celda aceptaría) como valor entero de cada campo crudo: la proyección conserva los números y nunca el marcador, porque solo toma campos con nombre; un texto con guion (`DIAG-SECRET-…`) lo deja fuera la celda.
- **Redacción, de punta a punta (unos 20 s).** Un error de clase 17 y un bloqueo de más de 10 s en SQL dinámico con el marcador: el diagnóstico debe verlos con la captura activa, y ni el marcador ni el texto del lote deben aparecer en la proyección. A la salida de la prueba solo van contadores y booleanos, nunca los archivos. La espera está acotada a 100 s, dentro del `LOCK_TIMEOUT` de 150 s de la sesión bloqueada.
- **Fallo inducido.** `SqlDiagnostics.Fault`, un `AsyncLocal` que solo afecta al flujo de esa prueba, hace fallar las consultas, el registro de primera oportunidad y el guardado. La prueba comprueba que el `SqlException` 50000 llega intacto, que la consulta fallida queda escrita en su archivo y que, aunque falle el guardado, el desmontaje quita una sesión de prueba.

**Carga.** La instrumentación puede alterar un poco los tiempos, y se acota así:
- los eventos son raros y filtrados, con latencia de despacho de 5 s;
- el informe de bloqueos lo genera el monitor de candados, que ya corre cada 5 s;
- la traza de excepciones solo construye la pila de C# de las `SqlException`;
- el vigilante de SEC-006 solo consulta a partir de 10 s, y una vez;
- el muestreador corre cada 10 s fuera de SQL Server.

El resultado de las pruebas y el timeout global no cambian; el tiempo de las pruebas pierde solo la reserva de publicación descrita arriba. Si una consulta de diagnóstico falla, su archivo guarda el tipo y los números del error, y la suite sigue.

## 7. Secretos y archivos locales

- Los secretos viven **solo en Key Vault** (AI-01 §4, invariante 12; SEC-037). Nada de secretos, cadenas de conexión ni datos personales reales en el repositorio, en logs ni en capturas de pantalla.
- `.gitignore` ignora `.env*` (salvo `.env.example` y `.env.*.example`), certificados y llaves (`*.pfx`, `*.p12`, `*.key`, `*.pem`, `*.p8`, `*.asc`, `*.keystore`, `*.jks`), `appsettings.*.local.json`, `secrets.json`, `local.settings.json`, los archivos de Firebase y las claves de cuentas de servicio de Google, `.azure/`, el almacenamiento local de Azurite y las bases de datos locales (`*.mdf`, `*.ldf`, `*.sqlite`). Para revisar un archivo concreto: `git check-ignore -v <ruta>`; para ver todo lo ignorado: `git status --ignored`; para detectar archivos versionados que el `.gitignore` ahora ignoraría: `git ls-files -ci --exclude-standard`.
- No se usa `git add -f` para saltarse el `.gitignore`. Si un patrón estorba a un archivo legítimo (por ejemplo, una llave pública de prueba), se corrige el patrón en el PR y lo revisa el dueño (`CODEOWNERS` cubre `.gitignore`, `.github/`, `tools/` y los archivos de dependencias).
- Si un secreto llega a subirse, se considera comprometido: se rota de inmediato y se avisa al dueño. Borrar el commit no basta.

## 8. Dependencias y herramientas nuevas

- Prohibidos sin ADR (05 §3.4 regla 4; AI-01 §3): MediatR, MassTransit, AutoMapper, FluentAssertions, Polly como referencia directa, microservicios, Kubernetes y brokers de mensajes. Tampoco se agregan Turborepo, Nx ni herramientas "por si acaso" sin una medición que las justifique (10 §3.1, BLK-F0-001).
- Toda dependencia nueva: licencia permisiva, versión verificada (no escrita de memoria; por ejemplo con la API de NuGet o `npm view`) y justificación en el PR.
- El workspace de pnpm aplica cuarentena de 3 días a versiones recién publicadas y no ejecuta *scripts* de instalación de terceros (`pnpm-workspace.yaml`); un paquete que lo necesite se agrega por nombre y se justifica en el PR.

## 9. Notas por bloque

Cada bloque deja su nota en `docs/development/blk-f#-###-<slug>.md` (qué se hizo, comandos, evidencias y desviaciones respecto al prompt, con referencias a IDs normativos). Las decisiones que surjan al construir se proponen como ADR en `docs/adr/`.

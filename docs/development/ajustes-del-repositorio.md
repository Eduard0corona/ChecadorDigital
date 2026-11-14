# Ajustes del repositorio en GitHub (acciones solo del dueño)

Este documento reúne lo que **solo el dueño** (rol de administrador del repositorio) puede configurar en GitHub y que el repositorio no puede hacer por sí mismo: protección de la rama `main`, escaneo de secretos con *push protection*, Dependabot, análisis con CodeQL y la etiqueta `{{DOCS_TAG}}`. Es parte de BLK-F0-001 (10 §3.1; SEC-037, SEC-050, SEC-053; 05 §18.4). Los agentes no pueden ni deben hacerlo: ninguno de estos pasos toca el código.

Los nombres de menús corresponden a la interfaz de GitHub vigente al 14-nov-2026 y se contrastaron con su documentación; GitHub los renombra con frecuencia, así que si algo no coincide, busca el nombre equivalente en la documentación oficial citada en cada sección.

## 0. Hallazgo que hay que resolver primero: el plan de GitHub

**Qué se observó** (consulta de solo lectura a la API de GitHub el 14-nov-2026 y lectura de la documentación de GitHub): el repositorio `Eduard0corona/ChecadorDigital` es **privado** y pertenece a una **cuenta personal**, no a una organización. Según la documentación de GitHub:

| Función | Repositorio privado de cuenta personal | Dónde sí está disponible |
|---|---|---|
| Protección de rama y *rulesets* (SEC-053) | Solo con **GitHub Pro** (o superior). Con el plan Free solo funcionan en repositorios públicos | Público (todos los planes); privado con Pro, Team o Enterprise Cloud |
| *Secret scanning* y *push protection* (SEC-037) | **No disponibles** | Repositorios públicos (gratis); repositorios **de organización** con GitHub Secret Protection (planes Team o Enterprise Cloud) |
| Code scanning con CodeQL (SEC-050, SAST) | **No disponible** | Repositorios públicos (gratis); repositorios **de organización** con GitHub Code Security (Team o Enterprise Cloud) |
| Dependabot (alertas, *security updates*, *version updates*) y grafo de dependencias (SEC-050, SCA) | Disponibles | Todos los planes |
| *Artifact attestations* (los usará BLK-F0-009, 05 §18.4) | No disponibles en privados con Free, Pro ni Team | Públicos; privados con Enterprise Cloud |

Fuentes: documentación de GitHub, "About GitHub Advanced Security", "Supported secret scanning patterns", "About code scanning", "About rulesets" y "About protected branches".

**Consecuencia:** tal como está el repositorio, el criterio de terminado "un commit con una cadena de conexión es bloqueado por *push protection*" **no puede cumplirse**, y CodeQL (`codeql.yml`, job `analyze`) **fallaría** al subir los resultados y dejaría en rojo cada PR (G1 exige CI verde). Por eso el job viene **condicionado**: se omite mientras la variable de repositorio `CODEQL_ENABLED` no valga `true` (el dueño la crea al elegir la opción A o B). Si `analyze` se marcara como *check* requerido sin que CodeQL esté disponible, ningún PR podría fusionarse.

`PREGUNTA ABIERTA:` (dueño) ¿cuál de estas salidas se elige? Mientras no se decida, se asume la **C** para no bloquear el flujo: CodeQL permanece omitido y los ajustes de las secciones 4 y 6 quedan condicionados.

| Opción | Qué implica | Cumple SEC-037 y SEC-050 como están escritos |
|---|---|---|
| **A. Mover el repositorio a una organización de GitHub** (plan Team) y contratar GitHub Secret Protection y GitHub Code Security | Es de pago por colaborador activo (consulta los precios vigentes en GitHub). Mantiene el código privado | Sí |
| **B. Hacer público el repositorio** | Gratis, pero publica código y documentación (incluidos los análisis legales y el registro de aprobaciones). No se recomienda antes de la revisión legal de `docs/normative/v0.4/README.md` §4.1 | Sí |
| **C. Mantenerlo privado y personal** (con Pro para tener protección de rama) | Sin *push protection* ni CodeQL. Hace falta una **excepción documentada** (ADR o fila `D##`, severidad `MAJOR`) con controles compensatorios: `.gitignore` de secretos, revisión del dueño vía `CODEOWNERS` y, si se desea, un escáner de secretos de código abierto en CI (requiere su propio ADR: no se agregan herramientas "por si acaso") | No: es una desviación aceptada por el dueño |

Si se elige **C**: no crees la variable `CODEQL_ENABLED` y no marques `analyze` como requerido (no hay nada que retirar: el workflow ya se omite). Si se elige **A** o **B**: crea la variable (sección 6). Un job omitido a nivel de job no genera los *checks* con el nombre de la matriz (`analyze (csharp, manual)`, ...), así que esos nombres solo pueden elegirse como requeridos después de la primera ejecución real con la variable activa.

`PREGUNTA ABIERTA:` (dueño) 05 §18.4, 10 §3.1 y 08 SEC-037/SEC-050 suponen *secret scanning*, *push protection* y CodeQL sin indicar el prerrequisito de plataforma, y 05 §18.4 coloca CodeQL dentro de `ci-backend.yml` (aquí es un workflow aparte, con matriz de lenguajes). Se propone registrarlo como "Cambio a docs propuesto" (véase la nota del bloque).

## 1. Orden recomendado y lista de verificación

1. [ ] Resolver la sección 0 (plan de GitHub) y registrar la decisión.
2. [ ] Fusionar el PR de BLK-F0-001, o al menos dejar que corra su CI: los *checks* solo se pueden elegir como requeridos si ya se ejecutaron (el CI de un PR corre con los workflows del propio PR).
3. [ ] Sección 2: ajustes generales (*squash*, auto-merge apagado, etiqueta `ready-for-owner`).
4. [ ] Sección 3: protección de `main`.
5. [ ] Sección 4: *secret scanning* y *push protection* (si la opción de la sección 0 lo permite).
6. [ ] Sección 5: Dependabot.
7. [ ] Sección 6: CodeQL (si la opción de la sección 0 lo permite).
8. [ ] Sección 7: ajustes de GitHub Actions.
9. [ ] Sección 9: pruebas de aceptación de BLK-F0-001.
10. [ ] Sección 8: etiqueta `{{DOCS_TAG}}` (solo cuando termine la revisión legal; no depende de las anteriores).
11. [ ] Sección 10: acciones del "día 1" fuera de GitHub.

## 2. Ajustes generales del repositorio

Repositorio → **Settings** → **General**.

- Sección **Pull Requests**:
  - Desmarca **Allow merge commits** y **Allow rebase merging**; deja marcado solo **Allow squash merging** (10 §5.1, G4: *squash merge*). Como formato del mensaje, elige el que use el título del PR (por ejemplo, *Pull request title and description*): así en `main` queda `[BLK-F#-###] Título`.
  - Desmarca **Allow auto-merge** (CLAUDE.md: nunca auto-merge). Hoy ya está apagado.
  - Marca **Automatically delete head branches**.
- **Etiqueta `ready-for-owner`** (G1): pestaña **Pull requests** (o **Issues**) → **Labels** → **New label** → nombre `ready-for-owner`, descripción "CI verde y autoverificación completa; lista para revisión del dueño".

## 3. Protección de la rama `main` (SEC-053)

Requiere el plan indicado en la sección 0. Se usa un *ruleset* (la función recomendada por GitHub sobre las reglas clásicas de protección de rama).

Repositorio → **Settings** → **Rules** → **Rulesets** → **New ruleset** → **New branch ruleset**.

| Campo | Valor |
|---|---|
| Ruleset name | `main-protegida` |
| Enforcement status | **Active** |
| Bypass list | **Vacía** (ver el punto de identidad del PR más abajo antes de agregar a alguien) |
| Target branches | **Add target** → **Include default branch** |
| **Restrict deletions** | Marcada (viene marcada) |
| **Require linear history** | Marcada (coherente con *squash merge*) |
| **Block force pushes** | Marcada (viene marcada): sin *force-push* a `main` |
| **Require a pull request before merging** | Marcada, con: **Required approvals** = `1`; **Dismiss stale pull request approvals when new commits are pushed**; **Require review from Code Owners**; **Require approval of the most recent reviewable push**; **Require conversation resolution before merging**; **Allowed merge methods** = solo **Squash** |
| **Require status checks to pass** | Marcada, con **Require branches to be up to date before merging** y los *checks* de la tabla siguiente |
| Require signed commits | Sin marcar. `SUPUESTO:` los commits de los agentes pueden no estar firmados; reconsiderarlo cuando se defina la identidad de firma |

**Checks requeridos.** Escribe cada nombre en **Add checks** (o selecciónalo de la lista; GitHub solo sugiere los que corrieron en los últimos 7 días). El nombre del *check* de un workflow es el **nombre del job**, no el del workflow:

| Check requerido | Workflow | Qué garantiza |
|---|---|---|
| `docs` | CI Docs (`ci-docs.yml`) | Paquete normativo válido: `VALIDATION_OK` y versión de docs sin hallazgos |
| `backend` | CI Backend (`ci-backend.yml`) | restore, licencias NuGet, paquetes prohibidos, build `-warnaserror` y pruebas .NET |
| `frontend` | CI Frontend (`ci-frontend.yml`) | install con lockfile congelado, licencias npm, typecheck, lint, pruebas y formato |
| `banned-packages` | CI Guards (`ci-guards.yml`) | Sin MediatR, MassTransit, AutoMapper, FluentAssertions ni Polly directo |
| `rf-sec-gates` | CI Guards | Gates TST-090 y TST-093 |
| `conventions` | CI Guards | Conventional Commits con ID de bloque y título `[BLK-F#-###] Título` |
| `tools-selftest` | CI Guards | Autopruebas de `tools/` |
| `analyze` | CodeQL (`codeql.yml`) | Análisis estático. **Solo con CodeQL disponible (sección 0) y la variable `CODEQL_ENABLED=true`.** El job usa una matriz (C#, JavaScript/TypeScript y Actions), así que en la lista aparece **una vez por lenguaje**, con los parámetros de la matriz entre paréntesis (con el workflow actual, por ejemplo `analyze (csharp, manual)`): agrega las tres entradas copiándolas tal cual de la lista de *checks* de un PR real. **Solo si CodeQL está disponible** (sección 0) |

Notas:

- Ningún workflow tiene filtro `paths:`, así que todos los *checks* se reportan en cada PR. Si en el futuro se agrega un filtro a un workflow con *check* requerido, los PR que no lo disparen quedarán bloqueados esperando un estado que nunca llega.
- El job `conventions` se omite fuera de los PR (por ejemplo, en un *push* a `main`); GitHub trata un job omitido como cumplido.
- **Identidad del PR (decisión pendiente).** 10 §5.1 supone que los PR los abre la identidad del agente y que el dueño aprueba como `CODEOWNER`. GitHub **no permite aprobar el propio PR**, y "Require review from Code Owners" no se satisface si el dueño es también el autor. Si los agentes abren los PR con el *token* del propio dueño, el dueño no podrá fusionarlos. `PREGUNTA ABIERTA:` ¿con qué identidad abren los PR los agentes? Opciones: (1) una cuenta de máquina o una GitHub App invitada con rol *Write* (preferible: mantiene intacta la protección); (2) agregar al dueño a la **Bypass list** con **For pull requests only** (el dueño puede fusionar tras revisar, queda en la bitácora de auditoría, pero también podría saltarse los *checks*; debilita SEC-053). Se asume la opción 1.
- **`CODEOWNERS`** (`.github/CODEOWNERS`) exige al dueño en `db/security/`, `src/Modules/Integrity/`, `src/Hosts/Jornada.Identity/`, `infra/` y `docs/` (10 §3.1) y, por `SUPUESTO:` conservador de cadena de suministro, en `.github/`, `tools/`, `Directory.Build.props`, `Directory.Packages.props`, `BannedSymbols.txt`, `.editorconfig`, `Jornada.slnx`, `global.json`, `nuget.config`, `tests/Jornada.Repo.Tests/`, `package.json`, `packages/`, `pnpm-lock.yaml`, `.npmrc`, `.nvmrc`, `pnpm-workspace.yaml`, `.gitignore`, `.gitattributes`, `AGENTS.md` y `CLAUDE.md`. Para que GitHub lo haga cumplir hace falta la casilla "Require review from Code Owners" de arriba. Tras fusionar, abre `.github/CODEOWNERS` en GitHub: si hay errores de sintaxis o de propietario, los muestra en la parte superior.

Documentación: "Creating rulesets for a repository" y "Available rules for rulesets".

## 4. *Secret scanning* y *push protection* (SEC-037)

Requiere repositorio público o de organización con GitHub Secret Protection (sección 0).

Repositorio → **Settings** → sección **Security and quality** del menú lateral → **Advanced Security**.

1. En **Secret Protection**, junto a su nombre, **Enable** (esto activa *secret scanning*).
2. En la misma sección, junto a **Push protection**, **Enable**.
3. Si la página ofrece opciones adicionales de patrones genéricos o que no son de un proveedor (necesarias para bloquear llaves privadas y cadenas de conexión genéricas), actívalas.
4. Deja el permiso de *bypass* en su valor por defecto solo si aceptas que cualquiera con acceso de escritura pueda saltarse el bloqueo dando un motivo (queda una alerta y un registro de auditoría). Si prefieres control total, configura el *bypass* delegado para que lo apruebe el dueño. `SUPUESTO:` con un solo humano, el valor por defecto es suficiente.
5. Las alertas aparecen en la pestaña **Security and quality** del repositorio (antes, **Security**).

Qué patrones cubre, según la documentación del 14-nov-2026: patrones genéricos de cadenas de conexión de **PostgreSQL**, **MongoDB** y **MySQL**, llaves privadas (RSA, EC, OpenSSH, PGP) y, como patrón de proveedor con soporte de *push protection*, **Azure SQL password** (`azure_sql_password`), además de decenas de claves de servicios de Azure. La lista pública **no incluye un patrón genérico de cadena de conexión de SQL Server (ADO.NET)**; el de Azure SQL depende de un formato que GitHub no publica. Por eso la prueba de la sección 9 se hace con la cadena de Azure SQL y, si no se bloquea, con una de las genéricas documentadas. Esta limitación no cambia la regla del proyecto: ningún secreto en el repositorio, nunca.

Documentación: "About push protection" y "Enabling push protection for your repository".

## 5. Dependabot (SEC-050, SCA)

Disponible en todos los planes. Repositorio → **Settings** → **Security and quality** → **Advanced Security**:

1. **Dependency graph**: **Enable** (en repositorios privados hay que activarlo; las alertas de Dependabot lo necesitan).
2. **Dependabot alerts**: **Enable**.
3. **Dependabot security updates**: **Enable** (PR automáticos que corrigen dependencias con vulnerabilidades conocidas). Opcional: **Grouped security updates**.
4. **Dependabot version updates**: ya está configurado por `.github/dependabot.yml` (NuGet, npm, pip —el PyYAML con hashes de `tools/requirements.txt`— y GitHub Actions, semanal, lunes 06:00 hora de Ciudad de México, con menores y parches agrupados y 3 días de cuarentena). No hay que crear nada; tras fusionar, revisa **Insights** → **Dependency graph** → **Dependabot** para ver la última ejecución y usar **Check for updates** si quieres adelantarla.
5. Los PR de Dependabot usan los ámbitos `build(deps)`, `build(deps-dev)` y `ci(deps)`, que `tools/check_conventional_commits.py` acepta. Los fusiona el dueño; nunca se fusionan solos.

SLA de SEC-050: vulnerabilidad crítica 7 días, alta 30, media 90.

Documentación: "Configuring Dependabot alerts" y "Configuring Dependabot security updates".

## 6. Code scanning con CodeQL (SEC-050, SAST)

Requiere repositorio público o de organización con GitHub Code Security (sección 0). **Primero crea la variable de repositorio `CODEQL_ENABLED` con el valor `true`** (Settings → **Secrets and variables** → **Actions** → pestaña **Variables** → **New repository variable**); hasta entonces `codeql.yml` omite el job `analyze`. El análisis ya está definido en `.github/workflows/codeql.yml` (C#, JavaScript/TypeScript y Actions, cada PR, `main` y los lunes). Se usa la **configuración avanzada** (el archivo del repositorio), no la predeterminada.

1. Repositorio → **Settings** → **Security and quality** → **Advanced Security**.
2. En **Code scanning**, fila **CodeQL analysis**: si aparece **Set up**, elige **Advanced** y **no** guardes el archivo que GitHub propone (ya existe `codeql.yml`). Si ya estaba activada la configuración predeterminada, en esa fila abre el menú **⋯** → **Switch to advanced** → **Disable CodeQL**; la predeterminada y la avanzada no pueden coexistir y la subida de resultados fallaría.
3. Tras la primera ejecución, los resultados aparecen en **Security and quality** → **Code scanning**. Después agrega los *checks* `analyze` como requeridos (sección 3).
4. El resultado de CodeQL no sustituye la revisión humana: una alerta crítica o alta sigue el SLA de la sección 5.

Documentación: "Configuring advanced setup for code scanning".

## 7. GitHub Actions (recomendado; refuerza SEC-053)

Repositorio → **Settings** → **Actions** → **General**. No son exigencias de 10 §3.1, sino endurecimiento barato y coherente con los workflows existentes:

- **Workflow permissions**: **Read repository contents and packages permissions**; deja **sin marcar** "Allow GitHub Actions to create and approve pull requests". (Cada workflow ya declara `permissions: contents: read`.)
- **Actions permissions**: marca **Require actions to be pinned to a full-length commit SHA**; los workflows actuales ya fijan cada acción por SHA, con la versión en un comentario.
- **Fork pull request workflows**: **Require approval for all external contributors** (aplica solo si el repositorio llegara a ser público).

## 8. La etiqueta `{{DOCS_TAG}}` (solo el dueño)

`{{DOCS_TAG}}` es la variable con la que los prompts de los bloques citan la versión congelada de la documentación. **Nadie más que el dueño crea la etiqueta** (10 §1): el repositorio no la contiene hoy y ningún PR de código debe crearla.

**Cuándo:** después de la revisión legal y de firmar el registro de aprobaciones (`docs/normative/v0.4/README.md` §4.1 y `registro-de-aprobaciones.md`), con el registro global de discrepancias sin entradas abiertas (10 §7, RP-14). Es obligatoria para cerrar el *gate* F0 → F1 (10 §5.3).

**Cómo** (nombre con el formato `docs-vX.Y`, por ejemplo la versión editorial vigente del encabezado de `docs/normative/v0.4/README.md`):

1. Verifica en `main`, ya con todos los PR de documentación fusionados:
   ```bash
   git switch main && git pull --ff-only
   python3 docs/normative/v0.4/tools/validate_contracts.py     # termina en VALIDATION_OK
   python3 docs/normative/v0.4/tools/check_doc_version.py      # 0 hallazgos
   ```
2. Crea la etiqueta **anotada** sobre el commit verificado y súbela:
   ```bash
   git tag -a docs-vX.Y -m "Paquete normativo vX.Y aprobado por el dueño" <sha-del-commit>
   git push origin docs-vX.Y
   ```
   (Con la interfaz: **Releases** → **Draft a new release** → **Choose a tag** → escribe el nombre → **Create new tag**; crea también un *release*, que no es necesario.)
3. **Congélala** con un *ruleset* de etiquetas: **Settings** → **Rules** → **Rulesets** → **New ruleset** → **New tag ruleset**; nombre `docs-etiquetas`; **Enforcement status** **Active**; **Target tags** → **Add target** → **Include by pattern** → `docs-v*`; reglas **Restrict updates**, **Restrict deletions** y **Block force pushes**; bypass vacío. Así la etiqueta ya no se mueve ni se borra.
4. Comunica la etiqueta al script de prompts (sustituye `{{DOCS_TAG}}`). Cambios posteriores al paquete normativo crean una versión nueva y una etiqueta nueva, nunca se mueve la existente.

## 9. Pruebas de aceptación de BLK-F0-001 (criterio de terminado)

Se hacen una vez que los ajustes anteriores estén en su lugar. Usan ramas y PR **desechables**: no se fusionan.

### 9.1 Un commit con una cadena de conexión es bloqueado por *push protection*

Requiere la sección 4 activa. **No uses ningún secreto real** ni uno parecido a uno que exista: la cadena debe ser inventada en ese momento.

1. Crea una rama desechable a partir de `main`: `git switch -c test/push-protection-prueba`.
2. Crea un archivo `prueba-push-protection.txt` con **una sola línea** que imite una cadena de conexión con datos **ficticios**. Dos variantes (este documento no trae la cadena completa a propósito, para no activar el bloqueo al fusionarlo):
   - **Azure SQL** (la base del producto; patrón `azure_sql_password` de GitHub, que **no es** un patrón genérico de cadena ADO.NET de SQL Server: `PREGUNTA ABIERTA:` conviene precisar en 10 §3.1 qué patrón se prueba): las claves `Server=tcp:<servidor>.database.windows.net,1433`, `Initial Catalog`, `User ID`, `Password` y `Encrypt=True`, separadas por `;`. Inventa el servidor y el usuario, y genera una contraseña aleatoria de 16 o más caracteres con mayúsculas, minúsculas, dígitos y símbolos que no uses en ningún otro lugar.
   - **PostgreSQL** (patrón genérico `postgres_connection_string`, de precisión alta en la documentación): una URL con el esquema `postgresql://`, seguido de usuario, dos puntos, contraseña, arroba, servidor, puerto y nombre de la base, todo inventado.
3. Haz commit y súbelo:
   ```bash
   git add prueba-push-protection.txt
   git commit -m "chore: add throwaway push protection test"
   git push -u origin test/push-protection-prueba
   ```
4. **Resultado esperado:** el servidor **rechaza** el *push* con un mensaje que menciona la protección contra *push* de secretos e indica el archivo y la línea. **No uses la opción de *bypass***.
5. **Si no lo rechaza:** prueba la otra variante. Una cadena ficticia puede no cumplir el formato exacto que busca GitHub, así que un solo intento sin bloqueo no prueba que la protección esté apagada; si ninguna variante se bloquea, revisa la sección 4 y la sección 0: el criterio no se cumple.
6. **Limpieza (siempre):**
   ```bash
   git switch main
   git branch -D test/push-protection-prueba
   git push origin --delete test/push-protection-prueba   # solo si el push llegó a aceptarse
   ```
   Como el contenido era ficticio no hay nada que rotar; si por error usaste algo real, trátalo como comprometido y rótalo.
7. **Evidencia:** registra el resultado (sin la cadena) en `docs/security/evidence/SEC-037_AAAA-MM-DD_push-protection.md`, con la fecha real y una captura o el texto del rechazo, en un PR de documentación. Así `tools/check_sec_tests.py` puede aceptar SEC-037 (TST-093); después, ese mismo PR puede agregar `SEC-037 BLK-F0-001` a `tools/gates/implemented-sec.txt`.
8. **SEC-053 y SEC-050:** de la misma forma, cuando el ruleset de la sección 3 esté activo registra su evidencia fechada (captura o JSON del ruleset) en `docs/security/evidence/SEC-053_AAAA-MM-DD_ruleset-main.md` y, cuando Dependabot y CodeQL estén activos, en `SEC-050_AAAA-MM-DD_*.md`; cada PR de evidencia agrega su ID a `implemented-sec.txt`. Hasta entonces SEC-037, SEC-050 y SEC-053 no figuran en el registro (el gate no puede aceptar algo que nadie ha demostrado).

### 9.2 Un PR que agrega `MediatR` falla en CI

1. Rama desechable: `git switch -c test/mediatr-prueba`.
2. Agrega el paquete prohibido a un proyecto existente: `dotnet add tests/Jornada.Repo.Tests package MediatR` (con *Central Package Management* escribe la versión en `Directory.Packages.props`).
3. Abre un PR **Draft** titulado, por ejemplo, `[BLK-F0-001] Prueba desechable: agregar MediatR (no fusionar)`.
4. **Resultado esperado:** fallan `banned-packages` (CI Guards) y el paso de paquetes prohibidos de `backend`. Cierra el PR sin fusionar y elimina la rama.

### 9.3 El CI de un PR vacío tarda ≤ 8 min

Abre un PR Draft que solo cambie un comentario o un archivo de documentación y lee la duración total en la pestaña **Actions** (el workflow más lento marca el tiempo). Registra el valor en la nota del bloque (`docs/development/blk-f0-001-monorepo-y-ci.md`). Con caché de NuGet y pnpm frío, la primera ejecución puede tardar más; mide la segunda.

## 10. Acciones del "día 1" fuera de GitHub

10 §3.1 (BLK-F0-001, riesgos y notas) pide dar de alta **el día 1**, porque tienen plazos largos de aprobación y no dependen del código:

- [ ] Cuenta **de organización** de **Apple Developer** (requiere número D-U-N-S).
- [ ] Cuenta **de organización** de **Google Play Console** (requiere D-U-N-S).
- [ ] Solicitud de **Acceso Limitado** de **Azure AI Face** (D11).

Estos puntos no se pueden verificar desde el repositorio: el dueño confirma su estado en el PR del bloque y en el *gate* F0 → F1 (10 §5.3: "cuentas de Apple y Google activas").

## 11. Registro de ejecución

Llena esta tabla al terminar cada ajuste (fecha, quién y dónde está la evidencia). No pegues secretos ni capturas con datos personales.

| Ajuste | Fecha | Evidencia | Notas |
|---|---|---|---|
| Decisión del plan de GitHub (sección 0) | | | |
| Ajustes generales y etiqueta `ready-for-owner` (2) | | | |
| Ruleset `main-protegida` (3) | | | |
| *Secret scanning* y *push protection* (4) | | | |
| Dependabot (5) | | | |
| CodeQL (6) | | | |
| Ajustes de Actions (7) | | | |
| Etiqueta `{{DOCS_TAG}}` y su *ruleset* (8) | | | |
| Prueba 9.1 (*push protection*) | | | |
| Prueba 9.2 (MediatR) | | | |
| Prueba 9.3 (tiempo del CI) | | | |
| Cuentas de Apple, Google y Azure AI Face (10) | | | |

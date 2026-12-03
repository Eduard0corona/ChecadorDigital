# BLK-F0-001 — Monorepo, convenciones para agentes y CI de PR

> **Actualización (integración con `main`, 21-nov-2026):** este documento describe el bloque tal como se construyó el 14-nov-2026. Desde entonces el dueño decidió **D52**: no se usa CodeQL ni hay escáner de licencias en el CI. Por eso, en la integración con `main`, se retiraron `codeql.yml`, `tools/check_licenses.py` y `tools/licenses/policy.json`; las licencias se declaran y revisan por dependencia en cada PR (05 §3.4.1) y `license-watch.yml` vigila sus cambios. El gate de paquetes prohibidos se llama ahora `tools/check_banned_packages.py`. Lo que este documento diga sobre CodeQL y licencias en CI es histórico.


Nota de implementación del bloque (10 §3.1; AI-01 §5). Tamaño L, carril infra, sin dependencias. Fecha: 14-nov-2026. Paquete normativo: v0.4 (sin etiqueta `{{DOCS_TAG}}` todavía; la crea el dueño). Implementa SEC-037, SEC-050 y SEC-053 en lo que se puede hacer desde el repositorio; lo demás son ajustes de GitHub que solo hace el dueño ([`ajustes-del-repositorio.md`](ajustes-del-repositorio.md)).

## 1. Qué se entregó

| Alcance de 10 §3.1 | Archivos |
|---|---|
| Monorepo .NET: solución, versiones, reglas de compilación | `Jornada.slnx`, `global.json` (SDK 10.0.404, banda 10.0.4xx, runner Microsoft.Testing.Platform), `Directory.Build.props` (net10.0, C# 14, `Nullable`, `TreatWarningsAsErrors`, `AnalysisMode=Recommended`, NuGetAudit), `Directory.Packages.props` (versiones centralizadas), `nuget.config` (solo nuget.org), `BannedSymbols.txt` + `.editorconfig` (`DateTime.Now/UtcNow/Today`, `DateTimeOffset.Now/UtcNow` y `FromSqlRaw` fallan con RS0030), `tests/Jornada.Repo.Tests` (18 pruebas) |
| Monorepo web/móvil: workspace pnpm 10 con Node 24 | `package.json` (`packageManager` `pnpm@10.28.0`), `pnpm-workspace.yaml` (catálogo de versiones, cuarentena de 3 días, sin *scripts* de instalación de terceros), `pnpm-lock.yaml`, `.npmrc`, `.nvmrc`, `tsconfig.base.json`, `eslint.config.mjs`, `.prettierrc.json`, `packages/shared` |
| Convenciones para agentes | `AGENTS.md` (las 8 reglas de 10 §4.1, con comandos reales), `CLAUDE.md` (enlaces), [`convenciones.md`](convenciones.md), plantilla de PR (`.github/PULL_REQUEST_TEMPLATE.md`, con la checklist literal de 10 §5.2), `.gitignore`, `.gitattributes`, `README.md` |
| `CODEOWNERS` | `.github/CODEOWNERS`: las 5 rutas de 10 §3.1 (`db/security/`, `Integrity`, `Jornada.Identity`, `infra/`, `docs/`) y, por `SUPUESTO:`, las rutas de cadena de suministro |
| CI de PR | `ci-docs.yml`, `ci-backend.yml`, `ci-frontend.yml`, `ci-guards.yml`, `codeql.yml`, `dependabot.yml`; acciones fijadas por SHA, `permissions: contents: read`, sin `pull_request_target`, sin interpolar `github.event.*` en `run:`, sin filtros `paths:` |
| Gates de paquetes y aceptación | `tools/check_banned_packages.py`, `tools/check_rf_tests.py` (TST-090), `tools/check_sec_tests.py` (TST-093), `tools/check_conventional_commits.py`, `tools/tests/` (autopruebas; `check_licenses.py` y `licenses/policy.json` se retiraron por D52), `tools/requirements.txt` (PyYAML y `openapi-spec-validator` con hashes) |
| Validación del paquete normativo en CI | job `docs` de `ci-docs.yml`: `validate_contracts.py` (debe terminar en `VALIDATION_OK`) y `check_doc_version.py` |

No hay hosts, módulos ni `apps/`: empiezan con BLK-F0-003 y BLK-F0-010. No se agregaron Turborepo ni Nx. `docs/normative/**` no se tocó (`git diff -- docs/normative` vacío).

## 2. Cómo se hizo

Se implementó en un solo PR, con cinco agentes de propiedad disjunta de archivos (A1 .NET, A2 workspace pnpm, A3 workflows, A4 herramientas de gate, A5 gobernanza y documentación) y un contrato de interfaz fijo (comandos, códigos de salida y nombres de workflows y jobs). Después, tres revisores independientes (conformidad con el plan y AI-01, seguridad y cadena de suministro, y verificación de punta a punta en una copia) leyeron el resultado sin conocer las conclusiones de los implementadores. No hubo BLOCKER; hubo 2 MAJOR distintos y 20 MINOR (algunos repetidos entre revisores), que se corrigieron o se documentaron:

- **MAJOR, CodeQL en rojo en cada PR:** el repositorio es privado y de cuenta personal (comprobado con la API de GitHub), donde GitHub no ofrece Code Scanning. `codeql.yml` ahora se omite mientras la variable de repositorio `CODEQL_ENABLED` no valga `true`.
- **MAJOR, puntos ciegos de los gates:** `check-banned-packages` y `check_licenses.py` no veían proyectos bajo `docs/normative/**`, `node_modules`, `bin` u `obj` aunque `Jornada.slnx` los incluyera. Ahora el descubrimiento une el recorrido, las soluciones `.slnx`/`.sln` y los `ProjectReference`, sin excluir por nombre de carpeta, y revisa los `Directory.*.props` ancestros. También: nombres de ítem sin distinguir mayúsculas y propiedades `$(...)` sin resolver como hallazgo (falla cerrado).
- **MINOR corregidos:** escáner de pruebas lineal y acotado (un archivo adversario pasó de más de 10 s a 0,3 s; archivos de más de 1 MiB con IDs de RF/SEC se rechazan); licencias con restricciones de uso (Commons Clause, BSL, no comercial) ya no se reconocen como permisivas; `Revert "<asunto válido>"` de git y GitHub se acepta; CODEOWNERS cubre props, lockfile, `BannedSymbols.txt`, `.editorconfig`, `Jornada.slnx` y `package.json`; `.gitignore` agrega llaves de cuentas de servicio, Azurite, `.azure/` y binarios móviles; PyYAML sale del YAML a `tools/requirements.txt` con hashes y Dependabot (pip); `packages/shared` ya no inventa un formato de duración; la checklist de la plantilla es la literal de 10 §5.2 (40 ítems); citas a AI-01 corregidas; ejemplos de commits en inglés; telemetría local documentada.

## 3. Trazabilidad

| ID | Archivo(s) | Prueba(s) o evidencia |
|---|---|---|
| 05 §3.4 regla 4 (paquetes prohibidos) | `tools/check_banned_packages.py`, `tests/Jornada.Repo.Tests/BannedPackagePolicy.cs` | `tools/tests/test_check_banned_packages.py` (32), `PackagePolicyTests` (.NET); un `PackageVersion` de MediatR falla el gate y la prueba .NET |
| SEC-050 (SCA, licencias, SAST) | `check_licenses.py`, `dependabot.yml`, `codeql.yml`, `NuGetAudit` en `Directory.Build.props` | `test_check_licenses.py` (35); Dependabot y CodeQL quedan activos por ajuste del dueño |
| SEC-053 (cadena de suministro) | acciones por SHA, `CODEOWNERS`, cuarentena y *scripts* bloqueados en `pnpm-workspace.yaml`, `.npmrc` | revisión de seguridad independiente; el ruleset de `main` lo crea el dueño |
| SEC-037 (sin secretos en el repo) | `.gitignore`, sin secretos en workflows | *push protection*: acción del dueño y no disponible en el plan actual (§7) |
| ADR-015 / invariante 9 (tiempo) | `BannedSymbols.txt`, `.editorconfig` | `BannedSymbolsTests`; prueba negativa con `DateTime.UtcNow` → RS0030 |
| TST-090 y TST-093 | `check_rf_tests.py`, `check_sec_tests.py`, `tools/gates/implemented-*.txt` | `test_check_rf_tests.py`, `test_check_sec_tests.py`, `test_gate_common.py`; registros vacíos (aviso) |
| AGENTS.md regla 8 | `check_conventional_commits.py` | `test_check_conventional_commits.py` |

## 4. Verificación ejecutada (14-nov-2026, desde limpio)

Toolchain: .NET SDK 10.0.404, Node 24.22.3, pnpm 10.28.0, Python 3.13.18.

| Comando | Resultado |
|---|---|
| `dotnet restore Jornada.slnx` | OK |
| `dotnet build Jornada.slnx -c Release --no-restore -warnaserror` | 0 advertencias, 0 errores |
| `dotnet test --solution Jornada.slnx -c Release --no-build` | 18 de 18 |
| `pnpm install --frozen-lockfile` · `pnpm -r typecheck` · `pnpm -r lint` · `pnpm -r test` · `pnpm run format:check` | OK (1 prueba en `@jornada/shared`) |
| `python3 tools/check_banned_packages.py` | OK |
| `python3 tools/check_licenses.py --ecosystem nuget` / `npm` | 23 paquetes NuGet y 127 npm con licencia permitida |
| `python3 tools/check_rf_tests.py` / `check_sec_tests.py` | OK con aviso (registros vacíos; 170 RF y 98 SEC/PRV analizados) |
| `python3 -m unittest discover -s tools/tests -p "test_*.py"` | 147 pruebas OK |
| `python3 docs/normative/v0.4/tools/validate_contracts.py` | `VALIDATION_OK` |
| `python3 docs/normative/v0.4/tools/check_doc_version.py` | 0 hallazgos |

**Pruebas negativas** (en copias): un `PackageVersion` de `MediatR` falla `check-banned-packages` y la prueba .NET de políticas; `DateTime.UtcNow`, `DateTime.Now`, `DateTime.Today`, `DateTimeOffset.Now/UtcNow` y `FromSqlRaw` fallan el build con RS0030 (`FromSql` interpolado parametrizado pasa); un paquete con vulnerabilidad alta falla el *restore* (NU1903); un MediatR transitivo se detecta en `obj/project.assets.json`; un `.csproj` con paquetes prohibidos listado en `Jornada.slnx` bajo `docs/normative` o `node_modules` se detecta.

**Tiempo del CI.** Simulación local de los `run:` en frío (cachés de NuGet y pnpm vacías): backend 9,2 s, docs 2,1 s, frontend 5,6 s, guards 6,5 s; 23 s en serie. **Medición real en GitHub** (primera ejecución del PR #1, head `e008f59`, runners `ubuntu-24.04`, cachés frías): los 7 jobs terminaron en `success` y el CI completo tardó unos 25 s de pared (backend 23 s, frontend 25 s, guards 19 s, docs 12 s); `analyze` de CodeQL quedó omitido por `CODEQL_ENABLED`. El criterio de terminado "CI de un PR vacío ≤ 8 min" se cumple con amplio margen, sin contar CodeQL (que no corre en el plan actual); falta repetir la medición cuando el dueño active CodeQL (prueba 9.3 de `ajustes-del-repositorio.md`).

**No verificado:** el job `analyze` de CodeQL (omitido) y `dependabot.yml` (se verá en la primera corrida del lunes); la prueba real de "un PR que agrega MediatR falla en CI" en GitHub (prueba 9.2, con un PR desechable del dueño; en simulación local falla `check-banned-packages` y la prueba .NET); `actionlint` (no pudo ejecutarse en el entorno, aunque los cuatro workflows de CI corrieron sin errores de sintaxis en GitHub); Windows y macOS; reproducibilidad bit a bit entre rutas distintas (`ContinuousIntegrationBuild` y `Deterministic` están activos, pero el hash difiere entre rutas).

## 5. Dependencias nuevas (licencia permisiva y justificación)

| Dependencia | Versión | Licencia | Justificación |
|---|---|---|---|
| `xunit.v3` | 4.0.2 | Apache-2.0 | Framework de pruebas fijado en 05 §3.3 y 11 §1.2; la serie 4.x usa Microsoft.Testing.Platform v2 y funciona con `dotnet test --solution`. |
| `Shouldly` | 4.3.0 | BSD-3-Clause | Aserciones exigidas en 05 §3.3 (FluentAssertions está prohibido). |
| `Microsoft.CodeAnalysis.BannedApiAnalyzers` | 5.6.0 | MIT | Hace cumplir `BannedSymbols.txt` en compilación (ADR-015). |
| `eslint`, `@eslint/js`, `typescript-eslint`, `typescript`, `vite`, `vitest`, `prettier`, `@types/node` | ver `pnpm-workspace.yaml` | MIT, Apache-2.0 y similares | Cadena de typecheck, lint, pruebas y formato (ADR-017). 127 paquetes en el árbol, todos con licencia permitida. |
| `PyYAML` | 6.0.3 | MIT | Solo en CI Docs (`tools/requirements.txt`, con hashes); lo exige `validate_contracts.py`. |
| `openapi-spec-validator` | 0.7.2 | Apache-2.0 | Solo en CI Docs (con hashes): valida el fragmento OpenAPI de `contracts/07-api.md` §7 contra el esquema 3.1 (`main` ya lo instalaba). |
| Transitivas de `openapi-spec-validator` | ver `tools/requirements.txt` | MIT, Apache-2.0, BSD-2/3-Clause y **`certifi` MPL-2.0** | `openapi-schema-validator`, `jsonschema`, `jsonschema-specifications`, `jsonschema-path`, `referencing`, `rpds-py`, `attrs`, `pathable`, `lazy-object-proxy`, `requests`, `urllib3`, `idna`, `charset-normalizer`, `certifi`, `six`, `rfc3339-validator`. `certifi` (MPL-2.0, "con condición" en 05 §3.4.1) **la aceptó el dueño el 21-nov-2026** como transitiva solo de CI: es el almacén de certificados de `requests` en el runner y no entra al producto; si llegara al producto, se vuelve a decidir. |
| Acciones de GitHub (`checkout`, `setup-dotnet`, `setup-node`, `setup-python`, `cache`, `pnpm/action-setup`, `codeql-action`) | fijadas por SHA | MIT | Ver comentarios de versión en cada workflow; Dependabot las mantiene. |

## 6. `SUPUESTO:` principales

- Se agregan `tests/Jornada.Repo.Tests` (línea base .NET y política de paquetes) y `packages/shared` (vacío de comportamiento) para que `restore/build/test` y `pnpm -r` ejecuten de verdad. BLK-F0-003 y BLK-F0-010 los reemplazan por los reales.
- `global.json`: `rollForward=latestPatch`, sin preliminares; con el runner `Microsoft.Testing.Platform` (sin esa sección `dotnet test --solution` falla con MSB1001). Subir de banda del SDK es un cambio explícito.
- `AnalysisLevel=10.0` fijo con `AnalysisMode=Recommended`; NuGetAudit en `all` con NU1903/NU1904 como error y NU1900–NU1902 como advertencia (una caída de nuget.org no tumba el CI).
- ESLint 10 en vez de 9 (todas las 9.x están marcadas sin soporte en npm), TypeScript 6.0 (el peer de typescript-eslint excluye 7) y Vite 7 (Vite 8 trae `lightningcss`, MPL-2.0, fuera de la política de licencias). `esbuild` con su *script* de instalación ignorado a propósito.
- `trustPolicy: no-downgrade` y cuarentena de 3 días en pnpm: frenos extra no pedidos.
- Los registros de TST-090/093 son archivos versionados que cada bloque actualiza (el plan no define el mecanismo); los CA marcados "(Fase 2)" o "(Futuro)" se difieren; "evidencia fechada" es un archivo bajo `docs/security/evidence/` con el ID y `AAAA-MM-DD` en la ruta.
- CODEOWNERS agrega, además de lo exigido, las rutas de cadena de suministro. Ramas `docs/<slug>` y `chore/<slug>` para los PR sin bloque. Runner fijo `ubuntu-24.04` y Python 3.13 en CI.
- `conventions` solo corre en PR: un *squash merge* deja `[BLK-F#-###] Título (#N)` en `main`, que por diseño no tiene la forma de un commit.
- Se asumen los ajustes de GitHub de `ajustes-del-repositorio.md` (squash, *bypass* vacío, 1 aprobación con Code Owners, sin commits firmados) y la opción C de la sección 0 mientras el dueño no decida.
- Comentarios de configuración en español o en inglés según el archivo (declarado en `convenciones.md` §3).

## 7. `PREGUNTA ABIERTA:` para el dueño

1. **Plan de GitHub (bloqueante para SEC-037 y SEC-050).** El repositorio es privado y de cuenta personal: no hay *secret scanning*, *push protection* ni CodeQL, y las *artifact attestations* de BLK-F0-009 tampoco. Opciones A (organización Team con Secret Protection y Code Security), B (público) o C (privado, con excepción documentada y controles compensatorios). Se asume C: CodeQL omitido y "un commit con una cadena de conexión es bloqueado por *push protection*" no se cumple.
2. ¿Con qué identidad abren los PR los agentes? GitHub no deja aprobar el propio PR; con el *token* del dueño, "Require review from Code Owners" impide fusionar. Se asume una cuenta de máquina o GitHub App con rol Write.
3. **Licencias.** ¿Se confirman como permisivas CC-BY-3.0/4.0, Python-2.0, PSF-2.0, BSL-1.0, BlueOak-1.0.0 y MIT-0? ¿Se aprueba MPL-2.0 de `lightningcss` para herramientas de build cuando BLK-F0-010 elija Vite 8? Hangfire (LGPL-3.0, ADR-012, BLK-F0-005) y QuestPDF Community (ADR-014) están en el plan pero la política los rechaza: cuando lleguen, hace falta una excepción por paquete y versión.
4. ¿Se acepta ESLint 10 (en vez de 9) y xUnit v3 serie 4.x (Microsoft.Testing.Platform v2)?
5. ¿Los registros de TST-090/093 se declaran a mano o se derivan del plan (bloques con merge)? ¿Se reconocen Maestro, PSRule y el verificador Python como pruebas nombradas?
6. ¿Se agregan a CODEOWNERS `/src/Tools/` (jornada-verify) y `/tests/Jornada.Verifier.Tests/`? (05 RT-04 pide CODEOWNERS en Integrity). **Resuelta como `SUPUESTO:` en BLK-F1-003 parte 3a:** se agregan `/src/Tools/Jornada.Verifier/` y `/tests/Jornada.Verifier.Tests/`, el sentido más protector. El dueño puede quitarlos.
7. ¿Se prohíben también `ExecuteSqlRaw` y `SqlQueryRaw` (BLK-F0-004 verá si DbMigrator los necesita para DDL) y `TimeZoneInfo.Local` o `Guid.NewGuid` (BLK-F0-003)? ¿Se agrega `pnpm audit` como gate (hoy hay un hallazgo moderado de `minimatch`, solo dev)?
8. ¿Dependabot resuelve las versiones `catalog:` de `pnpm-workspace.yaml` y el formato `.slnx`? Se verá en la primera corrida (lunes). ¿Se habilita *merge queue* (habría que agregar `merge_group` a los workflows)?
9. ¿Se investiga la reproducibilidad bit a bit entre rutas (SEC-053 pide builds reproducibles)? No bloquea F0-001.

## 8. Cambios a docs propuestos (no se editaron: PR de documentación aparte)

- **10 §3.1, §5.3 y RP-14:** la ruta correcta es `docs/normative/v0.4/tools/check_doc_version.py` (el `tools/` de la raíz son los gates). Escribir las rutas completas.
- **10 §4.1 regla 6:** `pnpm -r typecheck lint test` no es sintaxis válida; usar tres comandos. **10 §4.1 regla 1** dice "nunca modificar `docs/`", pero cada bloque deja notas en `docs/development/` y ADR: alinear con `docs/normative/**`.
- **05 §18.4, 10 §3.1 y 08 SEC-037/SEC-050/SEC-053:** indicar el prerrequisito de plataforma de GitHub (organización con Secret Protection y Code Security, o repositorio público; attestations en privados solo con Enterprise Cloud). Precisar qué patrón prueba SEC-037 (GitHub publica `azure_sql_password` y genéricos de PostgreSQL, MongoDB y MySQL; no hay uno genérico de cadena ADO.NET de SQL Server).
- **05 §18.4:** CodeQL vive en `codeql.yml` aparte (matriz de lenguajes y ejecución semanal), no dentro de `ci-backend.yml`; anotar que los *checks* requeridos son los ids de job. 10 §3.1: aclarar que los pasos extra de 05 §18.4 (ArchitectureTests, IntegrationTests, oasdiff, build web, axe) llegan con los bloques que crean cada artefacto, y que `ci-frontend.yml` también corre pruebas.
- **05 §3.4 regla 4:** precisar que `MediatR.*`, `MassTransit.*`, `AutoMapper.*` y `FluentAssertions.*` también están prohibidos y que `Microsoft.Extensions.Http.Polly` cuenta como Polly directo. **Falta una decisión D## o ADR de política de licencias** (MPL-2.0 en herramientas de build, CC-BY de datos, LGPL de Hangfire).
- **11 §5.2.1, TST-090/093:** documentar el mecanismo de registros, la evidencia fechada y el tratamiento de los CA diferidos. **10 §5.1 G4:** definir la identidad que abre los PR y la etiqueta `ready-for-owner`. **Método de fusión:** con *squash* el mensaje en `main` es el título del PR; fijarlo en 10 §4.
- **09 §8 y 11:** `eslint-plugin-jsx-a11y`, `eslint-plugin-react` y `eslint-plugin-react-native-a11y` declaran peers de ESLint por debajo de la versión soportada: necesitarán `peerDependencyRules.allowedVersions` justificado.
- **02 RF-HEX-006:** el CA2 aparece antes que el CA1 (cosmético).

## 9. Acciones solo del dueño

Todas en [`ajustes-del-repositorio.md`](ajustes-del-repositorio.md), en ese orden: decidir el plan de GitHub (§0); ajustes generales y etiqueta `ready-for-owner` (§2); *ruleset* de `main` con los *checks* (nombres de job tal como GitHub los reporta: `Docs (paquete normativo, pins, separación docs/código)`, `Backend (restore, build, pruebas)`, `Frontend (install, typecheck, lint, pruebas, build)`, `Paquetes prohibidos`, `rf-sec-gates`, `conventions`, `tools-selftest` y `claude-review`; §3); Dependabot (§5); (D52: sin CodeQL ni variable `CODEQL_ENABLED`, §6 es histórico); ajustes de Actions (§7); etiqueta `{{DOCS_TAG}}` (§8, solo tras la revisión legal); pruebas 9.1 a 9.3; cuentas de Apple, Google y Azure AI Face (§10). Al terminar cada una, registrar la evidencia fechada en `docs/security/evidence/` y agregar SEC-037, SEC-050 y SEC-053 a `tools/gates/implemented-sec.txt`.

## 10. Límites conocidos

- Los gates son textuales: una prueba dentro de `describe.skip(...)` o de `#if false` cuenta como activa, y `Include="$(Propiedad)"` en una referencia de paquete se reporta como no verificable. La garantía fuerte contra un paquete prohibido es la revisión de `obj/project.assets.json` tras el *restore* (job `backend`).
- CODEOWNERS solo se hace cumplir cuando existe el *ruleset* con "Require review from Code Owners".
- `packageManager` no lleva el sufijo `+sha512` de corepack: el binario de pnpm que instala `pnpm/action-setup` no tiene integridad fijada (no se pudo comprobar aquí que la acción lo acepte).
- Un job de CodeQL omitido por la variable no genera los *checks* con el nombre de la matriz; no marcarlos como requeridos antes de activarlo.

## 11. Rollback

Revert del PR (*squash*): deja el repositorio como `main` (paquete normativo y estructura). No hay migraciones ni despliegues. Los ajustes de GitHub del dueño se deshacen en la misma pantalla en que se hicieron.

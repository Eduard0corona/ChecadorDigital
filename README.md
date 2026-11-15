# Checador Digital

SaaS B2B para que empleadores en México lleven el **registro electrónico de la jornada laboral** (LFT art. 132 fr. XXXIV, exigible desde el 1-ene-2027) y gestionen asistencia de personal presencial, remoto, híbrido y viajero: marcaje con verificación (GPS + geocercas, kiosco/QR, selfie como evidencia, web), marcaje sin conexión, avisos de retardo, permisos para llegar tarde con autorización, vacaciones, ausencias, horas extra, correcciones que el trabajador acepta o rechaza, reportes y métricas por día, semana, mes y año, y exportación para la autoridad.

> En la documentación el producto aparece con el nombre provisional "Control de Jornada"; el código usa el codename `Jornada`.

## Estado actual

- **Fase:** **F0 — Fundaciones** (10 §2). **BLK-F0-001** (monorepo, convenciones para agentes y CI de PR) llega en su PR en borrador: la base de la solución .NET y del workspace pnpm (sin código de negocio), las herramientas de *gate* de `tools/`, la plantilla de PR, `CODEOWNERS` y los workflows de CI.
- **Esqueleto del monolito (BLK-F0-003, en su PR en borrador):** los cinco *hosts* (`Jornada.Api`, `Jornada.Identity`, `Jornada.Worker`, `Jornada.DbMigrator`, `Jornada.AppHost`), `Jornada.ServiceDefaults` (OpenTelemetry, *health checks*, redacción de datos personales), los *building blocks* `SharedKernel` y `Application`, los diez módulos vacíos con sus `*.Contracts`, el documento `openapi/v1.json` generado en el *build* y las pruebas de arquitectura. Todavía **no hay persistencia, identidad ni lógica de negocio**: llegan con BLK-F0-004 y siguientes; `apps/` empieza con BLK-F0-010 y el despliegue, con BLK-F0-008 y BLK-F0-009.
- **Pendiente del dueño** (no se puede hacer desde el repositorio): ajustes de GitHub (protección de `main`, escaneo de secretos, Dependabot, CodeQL) y la etiqueta git `{{DOCS_TAG}}` del paquete normativo. Pasos en [`docs/development/ajustes-del-repositorio.md`](docs/development/ajustes-del-repositorio.md). **Atención:** mientras el repositorio sea privado y de una cuenta personal, GitHub no ofrece *push protection* ni CodeQL; la sección 0 de ese documento plantea las salidas.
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
                    CI Guards, CodeQL)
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
  Hosts/            Jornada.Api, Jornada.Identity, Jornada.Worker, Jornada.DbMigrator, Jornada.AppHost (Aspire, solo
                    desarrollo local) y Jornada.ServiceDefaults (telemetría, health checks, redacción)
  BuildingBlocks/   Jornada.SharedKernel y Jornada.Application (despachador propio, sin MediatR)
  Modules/          Los diez módulos (Jornada.Modules.<X> + <X>.Contracts), por ahora solo con su XModule.cs
openapi/            v1.json: contrato OpenAPI 3.1 generado en el build y versionado (CI falla si difiere)
tests/              Jornada.Repo.Tests (línea base y paquetes prohibidos), pruebas por building block y host,
                    Jornada.ArchitectureTests (reglas de 05 §3.4 con fixtures que las violan) y sus fixtures
tools/              Gates y herramientas de CI en Python (ver tools/README.md). No es docs/normative/v0.4/tools/
Jornada.slnx        Solución .NET (formato .slnx del SDK 10)
global.json · Directory.Build.props · Directory.Packages.props · nuget.config · BannedSymbols.txt · BannedSymbols.Production.txt · .editorconfig
                    Línea base de compilación .NET (net10.0, C# 14, advertencias como errores, versiones centralizadas)
package.json · pnpm-workspace.yaml · pnpm-lock.yaml · .npmrc · .nvmrc · tsconfig.base.json · eslint.config.mjs · .prettierrc.json
                    Workspace pnpm 10 con Node 24
AGENTS.md · CLAUDE.md
                    Reglas permanentes para agentes de código y reglas de revisión
```

Llegan con los siguientes bloques (estructura de 05 §3.3 y §15.1): `src/BuildingBlocks/Jornada.Infrastructure` y `db/security/` (persistencia y RLS, BLK-F0-004), `infra/` (BLK-F0-008), `apps/web` (BLK-F0-010), `apps/mobile` y `apps/kiosk` (BLK-F0-011 y posteriores) y los demás paquetes de `packages/`.

## Cómo validar localmente

Es lo mismo que ejecuta el CI de cada PR (detalle por workflow y por *gate* en [`docs/development/convenciones.md`](docs/development/convenciones.md)). Desde la raíz del repositorio.

**Prerrequisitos**

| Herramienta | Versión | Dónde se fija |
|---|---|---|
| .NET SDK | 10.0.404 o un parche posterior de la banda 10.0.4xx | `global.json` |
| Node.js | 24 (LTS) | `.nvmrc`, `engines` de `package.json` |
| pnpm | 10 | `packageManager` de `package.json` (con `corepack enable` se usa esa versión) |
| Python | 3.10 o superior (se prueba con 3.13); PyYAML para validar los docs | — |

**Backend (.NET)**

```bash
dotnet restore Jornada.slnx
dotnet build Jornada.slnx -c Release --no-restore -warnaserror
dotnet test --solution Jornada.slnx -c Release --no-build
```

**Frontend (pnpm)**

```bash
pnpm install --frozen-lockfile
pnpm -r typecheck
pnpm -r lint
pnpm -r test
pnpm run format:check
```

**Herramientas y *gates* del repositorio** (el de licencias va después de restaurar o instalar dependencias)

```bash
python3 tools/check-banned-packages
python3 tools/check_licenses.py --ecosystem nuget
python3 tools/check_licenses.py --ecosystem npm
python3 tools/check_rf_tests.py
python3 tools/check_sec_tests.py
python3 tools/check_conventional_commits.py --base "$(git merge-base origin/main HEAD)" --head HEAD --pr-title "[BLK-F0-001] Título"
python3 -m unittest discover -s tools/tests -p "test_*.py"
```

**Documentación** (debe terminar en `VALIDATION_OK`)

```bash
python3 -m pip install --require-hashes -r tools/requirements.txt   # PyYAML fijado con hashes; una sola vez
python3 docs/normative/v0.4/tools/validate_contracts.py
python3 docs/normative/v0.4/tools/check_doc_version.py
```

## Cómo se trabaja

Un bloque `BLK-*` a la vez (`docs/normative/v0.4/specs/10-plan-de-implementacion.md`), en su rama `blk/<fase>-<###>-<slug>`, con commits `tipo(BLK-F#-###): descripción` y **PR en Draft** con la [plantilla](.github/PULL_REQUEST_TEMPLATE.md); el dueño revisa y decide cuándo fusionar. Convenciones completas: [`docs/development/convenciones.md`](docs/development/convenciones.md). Reglas para agentes: [`AGENTS.md`](AGENTS.md) y [`CLAUDE.md`](CLAUDE.md).

# Checador Digital

SaaS B2B para que empleadores en México lleven el **registro electrónico de la jornada laboral** (LFT art. 132 fr. XXXIV, exigible desde el 1-ene-2027) y gestionen asistencia de personal presencial, remoto, híbrido y viajero: marcaje con verificación (GPS + geocercas, kiosco/QR, selfie como evidencia, web), marcaje sin conexión, avisos de retardo, permisos para llegar tarde con autorización, vacaciones, ausencias, horas extra, correcciones que el trabajador acepta o rechaza, reportes y métricas por día, semana, mes y año, y exportación para la autoridad.

> En la documentación el producto aparece con el nombre provisional "Control de Jornada"; el código usa el codename `Jornada`.

## Estado actual

- **Fase:** inicio de **F0 — Fundaciones** (10 §2). Todavía no hay código.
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
docs/
  normative/v0.4/   Paquete normativo (fuente de verdad): AI-00, AI-01, AI-11, README con decisiones,
                    specs/, contracts/, database/, tests/, docs/adr/, tools/, MANIFEST y checksums
  adr/              ADR de implementación (decisiones que surgen al construir)
  development/      Notas por bloque y convenciones de trabajo
  legal/            Dictámenes, DPA, avisos y convenios (cuando existan)
  operations/       Runbooks y entornos
  releases/         Evidencia de gates y versiones
```

El código (`src/`, `apps/`, `packages/`, `tests/`) llega con el primer bloque, **BLK-F0-001**.

## Validar la documentación

```bash
cd docs/normative/v0.4
python3 tools/validate_contracts.py     # → VALIDATION_OK
```

## Cómo se trabaja

Un bloque `BLK-*` a la vez (`docs/normative/v0.4/specs/10-plan-de-implementacion.md`), en su rama `blk/<fase>-<###>-<slug>` y con **PR en Draft**; el dueño revisa y decide cuándo fusionar. Reglas para agentes: [`CLAUDE.md`](CLAUDE.md) y [`AGENTS.md`](AGENTS.md).

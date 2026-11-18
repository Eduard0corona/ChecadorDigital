# ADR-016 — IaC con Bicep, CI/CD en GitHub Actions y migraciones EF Core con `Jornada.DbMigrator`

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D4 (Azure) · `mechanism`: **propuesto** (Bicep, CI/CD y migraciones) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- La infraestructura es solo Azure y solo Mexico Central (D4, D12). Debe ser reproducible para `dev`, `staging`, `perf` y `prod`, y ningún recurso debe quedar fuera de México (PRV-030).
- La cuenta WORM y el Key Vault no deben poder borrarse por accidente.
- El esquema SQL combina tablas de diez módulos (un `DbContext` por módulo) con objetos de seguridad que EF no modela: predicados y política RLS, permisos, triggers append-only y auditoría.
- Los despliegues deben ocurrir sin ventana de mantenimiento (slots de App Service) y sin secretos en el repositorio (SEC-037).

## Decisión

1. **Bicep** con Azure Verified Modules, `infra/main.bicep`, módulos y parámetros `.bicepparam` por entorno. En cada PR se ejecutan `bicep build`, **PSRule for Azure** y **what-if**. Se despliega con **deployment stacks** con `denySettings`; la cuenta WORM va en un stack aparte con lock `CanNotDelete`.
2. **Azure Policy** en `mg-jornada`:
   - *Allowed locations* = `mexicocentral`, con `global` solo para DNS y Communication Services, en modo deny.
   - Acceso público deshabilitado en datos.
   - TLS mínimo y diagnóstico obligatorio.
   - Defender habilitado.
3. **GitHub Actions** con **OIDC federado** por entorno (sin secretos) y entornos con aprobación para `prod`. Workflows: `ci-backend`, `ci-frontend`, `ci-mobile`, `cd-backend`, `cd-infra`, `mobile-release` y `license-watch` (por crear; 05 §18.4 y §3.4.1). Escaneos: Dependabot, secret scanning con push protection, Trivy y ZAP nocturno en staging; las licencias se revisan por dependencia en el PR, sin escáner en CI (D52); la revisión de seguridad del código (SAST) la hacen agentes de IA en los PR (D52, con sus excepciones), no CodeQL. Los cambios de licencia de dependencias ya aceptadas los vigilará un workflow semanal con IA (`license-watch.yml`, por crear; 05 §3.4.1).
4. **Migraciones:** **EF Core Migrations** por módulo como fuente de verdad del esquema, más **scripts SQL idempotentes** en `db/security/`. `Jornada.DbMigrator`, que corre en el pipeline con `jornada_migrator`, aplica las migraciones de los módulos en orden de dependencia, regenera la seguridad (RLS por introspección, permisos, triggers, auditoría) y **verifica la cobertura de RLS**, haciendo fallar el despliegue si hay huecos.
5. **Regla expand/contract:** toda migración es compatible con el código N-1 (porque corre antes del *swap*). Los borrados de columnas o tablas van en una versión posterior. No hay *rollback* de esquema: se corrige hacia adelante, y PITR queda como último recurso.
6. **Releases:** *trunk-based*, imágenes `dotnet publish -t:PublishContainer` con *artifact attestations*, slot `staging`, migración, *smoke tests* y *swap*. *Feature flags* en BD por plan, tenant y anillo. La app móvil se publica con EAS Build/Submit/Update (canales y firma de código).

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| Terraform | Excelente, pero agrega un estado remoto que proteger y otro lenguaje; Bicep es nativo y suficiente para una nube única |
| Plantillas ARM | Verbosas; Bicep es su evolución |
| DbUp (scripts SQL a mano) como única herramienta | Mantener el modelo EF y el SQL por separado propicia divergencias. DbUp-style se usa solo para los scripts de seguridad |
| `dotnet ef database update` desde la app al arrancar | Varias instancias compitiendo; el principal de runtime necesitaría DDL (incumple SEC-004) |
| Bundles de EF por contexto | No resuelven los scripts de seguridad ni la verificación de cobertura; el DbMigrator lo hace todo en un paso |
| Azure DevOps | Válido, pero con el repositorio en GitHub, Actions cubre CI/CD, la seguridad (secret scanning, Dependabot, revisión por agentes) y el OIDC hacia Azure sin otra herramienta |

## Consecuencias

- **Positivas:** entornos reproducibles; la residencia se hace cumplir por política (el pipeline falla); protección contra borrados; despliegues sin interrupción; la seguridad de la base se aplica y se verifica en cada despliegue.
- **Negativas:** disciplina de expand/contract obligatoria (los agentes deben conocer la regla). El DbMigrator es código propio crítico (con `CODEOWNERS`). Deployment stacks es una función relativamente nueva cuyo comportamiento conviene probar en `dev`.

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

D4, D12; PRV-030; SEC-002, SEC-004, SEC-032, SEC-037, SEC-050, SEC-053, SEC-059; RNF-029; 05 §18.

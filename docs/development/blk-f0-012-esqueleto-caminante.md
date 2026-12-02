# BLK-F0-012 · Esqueleto caminante: marcaje web mínimo de punta a punta

Plan: [10 §3.1, BLK-F0-012](../normative/v0.4/specs/10-plan-de-implementacion.md). Demuestra todas las capas juntas (web → API → SQL con RLS → despliegue → telemetría) antes de construir el dominio. Depende de BLK-F0-005, BLK-F0-007, BLK-F0-009 y BLK-F0-010.

"Terminado cuando" (10): E2E verde en CI y contra `dev`; prueba de aislamiento sobre `Punch`; despliegue automático tras merge.

Lo que necesita Azure (E2E contra `dev` y despliegue automático) espera la suscripción y cd-backend (BLK-F0-009). El resto se construye por partes:

| Parte | Qué | Estado |
|---|---|---|
| 12a-0 | Los módulos mapean sus endpoints sin conocer el host: la traducción de `Result` a Problem Details y los metadatos del contrato pasan a `Jornada.Infrastructure.Http` | Este PR |
| 12a-1 | `time.Punch` provisional *append-only* con RLS, `POST /api/v1/punches` en línea sin verificación, `GET /api/v1/me/punches`, la prueba de aislamiento y la siembra de desarrollo | Pendiente |
| 12a-2 | La página web con `PunchButton` y la prueba E2E en CI | Pendiente |
| 12b | E2E contra `dev`, despliegue automático y la traza en Application Insights | Pendiente: Azure y BLK-F0-009 |

## Parte 12a-0

### El problema

`TimeTrackingModule.MapTimeTrackingEndpoints` existe desde BLK-F0-003 para que cada módulo mapee sus propios endpoints (05 §3.3: Minimal APIs agrupadas por módulo). Pero dos piezas que todo endpoint necesita estaban dentro de `Jornada.Api`, que un módulo no puede referenciar (05 §3.4, regla 1 de las pruebas de arquitectura):
- la traducción de un `Result` a la respuesta (`ToHttpResult`, `ToProblem`), que escribe el Problem Details con el código estable de 07 §1.3;
- `ContractExtensions`, los metadatos `x-rf` y `x-sec` que la prueba del documento OpenAPI exige en cada operación.

### La decisión

- **`Jornada.Infrastructure.Http`** (la capa de adaptadores, que los módulos sí pueden usar) recibe:
  - `ResultHttpExtensions` (`ToHttpResult`, `ToProblem`);
  - `ErrorResult`, el `IResult` de un error;
  - `IErrorResponseWriter`, quien escribe el error;
  - el registro `ContractExtensions`.
- **El Problem Details lo sigue escribiendo el host.** `ErrorResult` pide el `IErrorResponseWriter` registrado, y Jornada.Api registra `ProblemErrorResponseWriter`, que usa el mismo `ProblemResult`, `ProblemMapping` y normalizador de siempre. Sin un escritor registrado, un error falla con 500 en lugar de salir con una forma que el contrato no conoce.
- **`Jornada.Infrastructure` lleva el framework de ASP.NET Core**, igual que los módulos. Con eso sobra su referencia a `Microsoft.Extensions.Hosting.Abstractions`, que ya viene en el framework.
- **No es un building block nuevo.** 05 §3.4 solo admite SharedKernel, Application e Infrastructure en las referencias de un módulo, y el adaptador HTTP cabe en Infrastructure.

### Consecuencias

- `Jornada.DbMigrator` y la siembra de E2E heredan el framework de ASP.NET Core por su referencia a Infrastructure: sus contenedores (cd-backend) usan la imagen base de ASP.NET Core, como los demás hosts.
- `src/Modules/README.md` explica cómo un módulo declara y responde sus endpoints.

# ADR-017 — Monorepo con pnpm y cliente TypeScript generado con Orval desde OpenAPI 3.1

> **Metadatos de decisión (D46):** estado **Propuesto** · `decisionOwner`: dueño del producto (pendiente) · `decisionId`: — (propuesta técnica) · `principle`: aprobado — D5, D6 (React y Expo) · `mechanism`: **propuesto** (monorepo pnpm y cliente OpenAPI con Orval (D7 del coordinador)) · `approvedScope`: Solo el principio · `acceptedAt`: — · `approvalRef`: — (para aceptarlo, el dueño agrega una fila en `../registro-de-aprobaciones.md`)

## Contexto

- D5, D6 y D7 piden web React + TS, móvil Expo + TS y un cliente de API compartido generado desde OpenAPI.
- El frontend no es el fuerte del dueño: conviene **generar** todo lo posible (tipos, llamadas, *hooks* de datos, esquemas de validación) y minimizar el código a mano.
- Hay tres apps (web, móvil y kiosco) que comparten cola offline, llaves de dispositivo, i18n es-MX y el cliente de API.
- RNF-029: contrato versionado `/v1` sin cambios incompatibles.

## Decisión

1. **Monorepo único** (`jornada`) con `src/` (.NET), `apps/web`, `apps/mobile`, `apps/kiosk` y `packages/{api-client, device-keys, offline-queue, i18n, shared}`.
2. **pnpm 10** con *workspaces* (Node 24 LTS). `node-linker=hoisted` si Metro lo requiere (se valida en el spike). Turborepo es opcional.
3. **OpenAPI 3.1** generado por `Microsoft.AspNetCore.OpenApi` (.NET 10) **en build** a `openapi/v1.json` versionado. `oasdiff breaking` en CI bloquea cambios incompatibles en `v1`. Además (auditoría A-10): lint con **Spectral** (*ruleset* propio con Problem Details, idempotencia, paginación y extensiones obligatorias `x-rf`, `x-sec` y `x-roles` por operación), validación OpenAPI 3.1 y regeneración de Orval sin diferencias; la suite de autorización (TST-050) se genera desde `x-roles`.
4. **Orval** genera en `packages/api-client` funciones `fetch` tipadas, *hooks* de **TanStack Query 5** y **esquemas Zod** (reutilizados por React Hook Form). Hay *mutators* por plataforma: web (cookie + `X-CSRF`), móvil y kiosco (Bearer + refresh ligado al dispositivo + `X-App-Version`). CI regenera el cliente y falla si difiere del contrato.
5. **Web:** React 19, Vite, React Router 7, TanStack Query, React Hook Form + Zod, i18next es-MX y MapLibre + PMTiles. La librería de componentes la elige 09, con restricciones de accesibilidad, licencia y CSP (05 §15.2).
6. **Móvil y kiosco:** Expo SDK 58 (RN 0.88), Expo Router, *development builds*, SQLCipher, `@jornada/device-keys`, EAS Build, Submit y Update con firma de código y `runtimeVersion: fingerprint`.

## Alternativas consideradas

| Alternativa | Por qué no |
|---|---|
| `openapi-typescript` + `openapi-fetch` | Más ligero, pero no genera *hooks* ni Zod; habría más código a mano para un dueño que prefiere el backend |
| Kiota (Microsoft) | Cliente más pesado y orientado a SDK, sin integración con TanStack Query |
| NSwag (cliente TS) | Menos idiomático para React Query y Zod |
| Repos separados (backend, web, móvil) | El contrato y el cliente se desincronizan; los agentes trabajan con contexto parcial |
| npm o Yarn | pnpm es más rápido y estricto con dependencias y tiene buen soporte de monorepo en Expo |
| Una sola app Expo para trabajador y kiosco | Mezcla permisos, modos y riesgos de UX; con dos apps que comparten paquetes, las fronteras son más claras (SUPUESTO A-06) |

## Consecuencias

- **Positivas:** una sola fuente de verdad del contrato; tipos de punta a punta; mucho menos código de frontend a mano; los cambios incompatibles se detectan en el PR.
- **Negativas:** la calidad del cliente depende de la calidad del OpenAPI (`TypedResults`, nombres de operación estables). Orval es una dependencia de la comunidad que hay que mantener al día. El monorepo con Expo requiere ajustes de Metro.

## Estado

Propuesto — 13-nov-2026.

## Trazabilidad

D5, D6, D7; RNF-015, RNF-028, RNF-029; 05 §14, §15.

/**
 * Public surface of `@jornada/api-client` (D7, ADR-017): the TanStack Query hooks and the types generated from openapi/v1.json, and the mutator of
 * the web with its error (`ApiProblem`). The Zod schemas are in `@jornada/api-client/zod`. Never edit src/generated: regenerate it.
 */
export * from './generated/hooks';
export * from './generated/model';
export { ApiProblem, webFetch, type ApiProblemDetails } from './mutator/web';

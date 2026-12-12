/**
 * Public surface of `@jornada/api-client` (D7, ADR-017): the TanStack Query hooks and the types generated from openapi/v1.json, the mutator with its
 * error (`ApiProblem`) and the transports of each platform (07 §6): the web one is the default, and the mobile app sets `createNativeTransport` with
 * `setApiTransport`. The Zod schemas are in `@jornada/api-client/zod`. Never edit src/generated: regenerate it.
 */
export * from './generated/hooks';
export * from './generated/model';
export { serverNow } from './mutator/clock';
export {
  apiFetch,
  apiFetchConditional,
  apiFetchFile,
  fileNameOf,
  setApiTransport,
  type ApiFile,
  type ApiTransport,
  type ConditionalAnswer,
} from './mutator/fetch';
export { createNativeTransport, type NativeTransportOptions } from './mutator/native';
export { ApiProblem, type ApiProblemDetails } from './mutator/problem';
export { webTransport } from './mutator/web';

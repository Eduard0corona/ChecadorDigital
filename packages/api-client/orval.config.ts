// The client of the API, generated from the versioned contract (openapi/v1.json, ADR-017; D7): `pnpm --filter @jornada/api-client generate`.
// CI regenerates it and fails if src/generated differs, so the client never drifts from the contract.
import { defineConfig } from 'orval';

const input = { target: '../../openapi/v1.json' };

export default defineConfig({
  // TanStack Query hooks (05 §15.2) over the mutator of every platform (`apiFetch`, with the transport of the web or of the phone); one file per tag of the contract (API-BFF, API-Session…).
  hooks: {
    input,
    output: {
      mode: 'tags-split',
      target: './src/generated/hooks',
      schemas: './src/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      override: {
        mutator: { path: './src/mutator/fetch.ts', name: 'apiFetch' },
        // The functions answer the body, and a status that is not 2xx throws ApiProblem (React Query sees it as an error).
        fetch: { includeHttpResponseReturnType: false },
        query: { signal: true },
      },
    },
  },
  // Zod schemas of the same contract (05 §15.2: React Hook Form + Zod with the schemas generated from the OpenAPI).
  schemas: {
    input,
    output: {
      mode: 'tags-split',
      target: './src/generated/zod',
      client: 'zod',
      fileExtension: '.zod.ts',
      clean: true,
    },
  },
});

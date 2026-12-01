/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** "true" builds the reference page (/referencia) outside development: CI, for its E2E with axe and its captures. Never in production. */
  readonly VITE_REFERENCE_PAGE?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}

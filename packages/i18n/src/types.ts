// Typed keys: `t('punch.status.valid')` compiles and `t('punch.status.vaild')` does not (RNF-015: no free strings).
import type { Resources } from './es-MX';

declare module 'i18next' {
  interface CustomTypeOptions {
    defaultNS: 'translation';
    resources: { translation: Resources };
  }
}

export {};

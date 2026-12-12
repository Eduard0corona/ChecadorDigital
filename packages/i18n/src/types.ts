// Typed keys through selectors: `t(($) => $.punch.status.valid)` compiles and `t(($) => $.punch.status.vaild)` does not (RNF-015: no free strings).
// `enableSelector: 'optimize'` checks each selector and its interpolation variables where it is used, without building the union of every key, so the
// catalogue can grow without the "Type instantiation is excessively deep" (TS2589) that string keys hit at about 700 keys (BLK-F1-008 part 8a).
import type { Resources } from './es-MX';

declare module 'i18next' {
  interface CustomTypeOptions {
    defaultNS: 'translation';
    enableSelector: 'optimize';
    resources: { translation: Resources };
  }
}

export {};

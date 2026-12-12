import i18next, { type i18n } from 'i18next';
import { esMX } from './es-MX';

/** The only locale of the MVP (S-16); en-US is Futuro (RNF-015). */
export const LOCALE = 'es-MX';

/**
 * A ready instance of i18next with the es-MX resources, initialized synchronously (the resources are in the bundle, so
 * there is nothing to wait for). React bindings (react-i18next) belong to each app.
 */
export function createI18n(): i18n {
  const instance = i18next.createInstance();
  void instance.init({
    lng: LOCALE,
    fallbackLng: LOCALE,
    supportedLngs: [LOCALE],
    resources: { [LOCALE]: { translation: esMX } },
    initAsync: false,
    // React escapes what it renders; escaping here as well would show "&amp;".
    interpolation: { escapeValue: false },
    returnNull: false,
  });
  return instance;
}

/**
 * Public surface of `@jornada/i18n` (05 §15.1, §15.2; RNF-015): the es-MX resources, a ready i18next instance and the
 * formatters of dates, times and durations. Shared by web, mobile and kiosk.
 */
import './types';

export { esMX, type Resources } from './es-MX';
export { LOCALE, createI18n } from './i18n';
export { formatDate, formatDuration, formatTime, type Clock } from './format';

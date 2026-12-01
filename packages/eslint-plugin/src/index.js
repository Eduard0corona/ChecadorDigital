/**
 * The ESLint plugin of the workspace (`jornada/…`), used by the root eslint.config.mjs.
 */
import { noLiteralUiText } from './no-literal-ui-text.js';

const plugin = {
  meta: { name: '@jornada/eslint-plugin' },
  rules: { 'no-literal-ui-text': noLiteralUiText },
};

export default plugin;

/**
 * RNF-015 (05 §15.1): every visible string of the UI comes from i18n, never written in the code. Reports JSX text with letters and string literals
 * with letters in the attributes a person reads or hears (`aria-label`, `title`, `placeholder`, `alt`, `label`…). Text without letters (a number, a
 * dot, "·", "—") is not language and passes. It applies to the UI code only, never to tests (the root eslint.config.mjs scopes it).
 */

/** The attributes whose value a person reads or a screen reader says. */
export const SPOKEN_ATTRIBUTES = new Set([
  'alt',
  'aria-description',
  'aria-label',
  'aria-placeholder',
  'aria-roledescription',
  'aria-valuetext',
  'label',
  'placeholder',
  'title',
]);

const LETTER = /\p{L}/u;

/** @param {string} text */
const hasLetters = (text) => LETTER.test(text);

/** @type {import('eslint').Rule.RuleModule} */
export const noLiteralUiText = {
  meta: {
    type: 'problem',
    docs: { description: 'Visible text of the UI comes from i18n (RNF-015).' },
    schema: [],
    messages: {
      text: 'Visible text comes from i18n (RNF-015): write t(\'…\') with a key of @jornada/i18n instead of "{{text}}".',
      attribute:
        'The attribute {{name}} is read by a person: write t(\'…\') with a key of @jornada/i18n instead of "{{text}}".',
    },
  },
  create(context) {
    return {
      /** @param {any} node */
      JSXText(node) {
        const text = String(node.value).trim();
        if (hasLetters(text)) {
          context.report({ node, messageId: 'text', data: { text } });
        }
      },
      /** @param {any} node */
      JSXAttribute(node) {
        const name = node.name?.type === 'JSXIdentifier' ? String(node.name.name) : null;
        if (name === null || !SPOKEN_ATTRIBUTES.has(name)) {
          return;
        }

        const literal = literalOf(node.value);
        if (literal !== null && hasLetters(literal)) {
          context.report({ node, messageId: 'attribute', data: { name, text: literal } });
        }
      },
      /** @param {any} node */
      'JSXExpressionContainer > Literal'(node) {
        // {"Texto"} as a child of an element (an attribute is reported above).
        if (
          node.parent?.parent?.type !== 'JSXAttribute' &&
          typeof node.value === 'string' &&
          hasLetters(node.value)
        ) {
          context.report({ node, messageId: 'text', data: { text: node.value } });
        }
      },
    };
  },
};

/**
 * The text of a JSX attribute value when it is fixed: "x", {"x"} or {`x`} without expressions.
 * @param {any} value
 * @returns {string | null}
 */
function literalOf(value) {
  if (value?.type === 'Literal' && typeof value.value === 'string') {
    return value.value;
  }

  const expression = value?.type === 'JSXExpressionContainer' ? value.expression : null;
  if (expression?.type === 'Literal' && typeof expression.value === 'string') {
    return expression.value;
  }

  if (expression?.type === 'TemplateLiteral' && expression.expressions.length === 0) {
    return expression.quasis.map((/** @type {any} */ quasi) => String(quasi.value.cooked)).join('');
  }

  return null;
}

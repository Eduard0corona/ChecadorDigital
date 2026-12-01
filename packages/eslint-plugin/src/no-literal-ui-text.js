/**
 * RNF-015 (05 §15.1): every visible string of the UI comes from i18n, never written in the code. Reports JSX text with letters and string literals
 * with letters in the attributes and props a person reads or hears (`aria-label`, `title`, `placeholder`, `alt`, `label`, `body`, and any prop named
 * `…Text`, `…Label`, `…Title`, `…Message`…). Text without letters (a number, a dot, "·", "—") is not language, and a key of @jornada/i18n
 * (`punch.status.valid`) is not a text: both pass. It applies to the UI code only, never to tests (the root eslint.config.mjs scopes it).
 */

/** The attributes whose value a person reads or a screen reader says. */
export const SPOKEN_ATTRIBUTES = new Set([
  'alt',
  'aria-description',
  'aria-label',
  'aria-placeholder',
  'aria-roledescription',
  'aria-valuetext',
  'body',
  'caption',
  'content',
  'description',
  'heading',
  'hint',
  'label',
  'message',
  'placeholder',
  'subtitle',
  'summary',
  'text',
  'title',
  'tooltip',
]);

/**
 * The convention of the props of visible text of the compounds (packages/ui-web): a name that ends like these (`warningText`, `confirmLabel`,
 * `emptyTitle`…) carries text a person reads, so it is checked like the attributes above.
 */
const SPOKEN_SUFFIX =
  /(?:Text|Label|Title|Message|Description|Body|Caption|Hint|Tooltip|Placeholder)$/;

/** A key of @jornada/i18n (`correction.status.accepted`): a prop that takes a key, not a text. */
const I18N_KEY = /^[a-z][A-Za-z0-9]*(?:\.[A-Za-z0-9_]+)+$/;

/** @param {string} name */
const isSpoken = (name) => SPOKEN_ATTRIBUTES.has(name) || SPOKEN_SUFFIX.test(name);

/**
 * The attributes that always reach the DOM, even on a component (`<Button aria-label>` spreads them on its `<button>`): a key there would be read
 * untranslated, so it never passes.
 * @param {string} name
 */
const reachesTheDom = (name) =>
  name.startsWith('aria-') || name === 'alt' || name === 'placeholder' || name === 'title';

const LETTER = /\p{L}/u;

/** @param {string} text */
const hasLetters = (text) => LETTER.test(text);

/**
 * Whether a fixed string is text a person would read. A key of @jornada/i18n passes only as the value of a prop of a component, which translates it
 * (`<StatusBadge label="correction.status.accepted" />`); in an element of the DOM or as a child it would reach the person untranslated.
 * @param {string} text
 * @param {boolean} keysAllowed
 */
const isText = (text, keysAllowed) =>
  hasLetters(text) && !(keysAllowed && I18N_KEY.test(text.trim()));

/**
 * Whether the attribute belongs to a component (`<StatusBadge>`, `<Dialog.Title>`), not to an element of the DOM (`<button>`).
 * @param {any} attribute
 */
const ofComponent = (attribute) => {
  const name = attribute.parent?.name;
  return (
    name?.type === 'JSXMemberExpression' ||
    (name?.type === 'JSXIdentifier' && /^[A-Z]/.test(String(name.name)))
  );
};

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
        if (name === null || !isSpoken(name)) {
          return;
        }

        const keysAllowed = ofComponent(node) && !reachesTheDom(name);
        const candidates =
          node.value?.type === 'JSXExpressionContainer'
            ? textsIn(node.value.expression, keysAllowed)
            : textsIn(node.value, keysAllowed);
        for (const candidate of candidates) {
          context.report({
            node: candidate.node,
            messageId: 'attribute',
            data: { name, text: candidate.text },
          });
        }
      },
      /** @param {any} node */
      JSXExpressionContainer(node) {
        // A child of an element: {"Texto"}, {`Texto`}, {ok ? 'Sí' : 'No'}, {error && 'Algo falló'}. An attribute is reported above.
        if (node.parent?.type === 'JSXAttribute') {
          return;
        }

        for (const candidate of textsIn(node.expression, false)) {
          context.report({
            node: candidate.node,
            messageId: 'text',
            data: { text: candidate.text },
          });
        }
      },
    };
  },
};

/**
 * The fixed texts with letters an expression renders: a string, a template without expressions, and both branches of a conditional or a logical
 * expression (`ok ? 'Sí' : 'No'`, `error && 'Algo falló'`, `name ?? 'Sin nombre'`).
 * @param {any} expression
 * @param {boolean} keysAllowed
 * @returns {{ node: any, text: string }[]}
 */
function textsIn(expression, keysAllowed) {
  switch (expression?.type) {
    case 'Literal':
      return typeof expression.value === 'string' && isText(expression.value, keysAllowed)
        ? [{ node: expression, text: expression.value }]
        : [];
    case 'TemplateLiteral': {
      const text =
        expression.expressions.length === 0
          ? expression.quasis.map((/** @type {any} */ quasi) => String(quasi.value.cooked)).join('')
          : '';
      return isText(text, keysAllowed) ? [{ node: expression, text }] : [];
    }
    case 'ConditionalExpression':
      return [
        ...textsIn(expression.consequent, keysAllowed),
        ...textsIn(expression.alternate, keysAllowed),
      ];
    case 'LogicalExpression':
      return [...textsIn(expression.left, keysAllowed), ...textsIn(expression.right, keysAllowed)];
    default:
      return [];
  }
}

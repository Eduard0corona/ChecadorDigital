import { RuleTester } from 'eslint';
import { describe, it } from 'vitest';
import { noLiteralUiText } from './no-literal-ui-text.js';

RuleTester.describe = describe;
RuleTester.it = it;

const tester = new RuleTester({
  languageOptions: { parserOptions: { ecmaFeatures: { jsx: true } } },
});

tester.run('no-literal-ui-text', noLiteralUiText, {
  valid: [
    'const a = <p>{t("app.title")}</p>;',
    'const a = <button aria-label={t("app.signOut")} />;',
    'const a = <span>·</span>;',
    'const a = <span> — 12 / 34 </span>;',
    'const a = <p>{count}</p>;',
    'const a = <div className="flex items-center" data-testid="menu" />;',
    'const a = <img alt="" src="/logo.svg" />;',
    'const a = <input type="email" autoComplete="email" />;',
    'const a = <a href="/api/v1/bff/login">{t("app.signIn")}</a>;',
  ],
  invalid: [
    { code: 'const a = <p>Cerrar sesión</p>;', errors: [{ messageId: 'text' }] },
    { code: 'const a = <p>{"Cerrar sesión"}</p>;', errors: [{ messageId: 'text' }] },
    { code: 'const a = <button aria-label="Cerrar" />;', errors: [{ messageId: 'attribute' }] },
    {
      code: 'const a = <img alt={"Logotipo"} src="/logo.svg" />;',
      errors: [{ messageId: 'attribute' }],
    },
    { code: 'const a = <input placeholder={`Buscar`} />;', errors: [{ messageId: 'attribute' }] },
    {
      code: 'const a = <abbr title="Registro Federal de Contribuyentes">RFC</abbr>;',
      errors: [{ messageId: 'attribute' }, { messageId: 'text' }],
    },
    { code: 'const a = <p>Años: {n}</p>;', errors: [{ messageId: 'text' }] },
  ],
});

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
    "const a = <p>{ok ? t('state.loading') : count}</p>;",
    "const a = <p>{error && t('state.error.title')}</p>;",
    'const a = <p>{`${count}`}</p>;',
    "const a = <div className={ok ? 'flex' : 'hidden'} />;",
    'const a = <StatusBadge label="correction.status.employerResolved" status="dispute" />;',
    'const a = <Ui.Badge label="punch.status.valid" />;',
    'const a = <Button variant="outline" size="sm" />;',
    'const a = <TimeWithZone captureZone="America/Mexico_City" clock="12h" />;',
    "const a = <EmptyState body={t('page.home.emptyBody')} title={t('page.home.emptyTitle')} />;",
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
    { code: 'const a = <p>{`Cerrar sesión`}</p>;', errors: [{ messageId: 'text' }] },
    {
      code: "const a = <p>{activo ? 'Sí' : 'No'}</p>;",
      errors: [{ messageId: 'text' }, { messageId: 'text' }],
    },
    { code: "const a = <p>{error && 'Algo falló'}</p>;", errors: [{ messageId: 'text' }] },
    { code: "const a = <p>{name ?? 'Sin nombre'}</p>;", errors: [{ messageId: 'text' }] },
    {
      code: "const a = <button aria-label={abierto ? 'Cerrar' : t('app.open')} />;",
      errors: [{ messageId: 'attribute' }],
    },
    {
      code: "const a = <p>{ok ? (listo ? 'Guardado' : 'Guardando') : null}</p>;",
      errors: [{ messageId: 'text' }, { messageId: 'text' }],
    },
    { code: 'const a = <EmptyState body="Llega pronto" />;', errors: [{ messageId: 'attribute' }] },
    {
      code: 'const a = <button aria-label="period.previous" />;',
      errors: [{ messageId: 'attribute' }],
    },
    {
      code: 'const a = <Button aria-label="period.previous" />;',
      errors: [{ messageId: 'attribute' }],
    },
    {
      code: 'const a = <Input placeholder="form.search" title="form.searchTitle" />;',
      errors: [{ messageId: 'attribute' }, { messageId: 'attribute' }],
    },
    { code: 'const a = <a title="ejemplo.mx" href="/" />;', errors: [{ messageId: 'attribute' }] },
    { code: "const a = <p>{'punch.status.valid'}</p>;", errors: [{ messageId: 'text' }] },
    {
      code: 'const a = <ErrorState body={`No se pudo guardar`} />;',
      errors: [{ messageId: 'attribute' }],
    },
    {
      code: 'const a = <ConfirmWithReasonDialog warningText="Esto no se puede deshacer" confirmLabel="Rechazar" />;',
      errors: [{ messageId: 'attribute' }, { messageId: 'attribute' }],
    },
    {
      code: "const a = <Field label={ok ? 'Nombre' : t('form.name')} />;",
      errors: [{ messageId: 'attribute' }],
    },
  ],
});

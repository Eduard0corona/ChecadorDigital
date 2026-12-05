import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectAccessible } from '../support/axe';
import { stepOf, totp } from '../support/totp';
import { identityUrl } from '../support/urls';

/**
 * BLK-F0-006, "terminado cuando": the web sign-in with MFA, end to end. The browser goes through the BFF of Jornada.Api
 * (05 §8.2) to the pages of Jornada.Identity: password, enrolment of the authenticator app (SEC-024: every account that
 * signs in with a password needs a second factor), the recovery codes, and back to the API with the session cookie.
 * Then the sign-out (SEC-026: revokes the refresh token; SEC-044: needs X-CSRF) and a second sign-in with the code of
 * the app. Every page of the identity provider passes axe (TST-111). Then the portal of the worker (BLK-F0-012, BLK-F1-007): the account, only a worker,
 * lands on "Mi jornada" from the start page, records its entry and its exit from the web, sees the receipt of each and its punches of today, and the page
 * passes axe at each step. Then the web app with that session (BLK-F0-010): its reference page passes axe in light and dark, at 360 px and 1280 px, and
 * leaves its captures for the PR.
 */
const email = required('E2E_EMAIL');
const password = required('E2E_PASSWORD');
const tenant = required('E2E_TENANT');
const sessionPath = '/api/v1/bff/session';
const loginPath = `/api/v1/bff/login?returnUrl=${encodeURIComponent(sessionPath)}`;

interface Session {
  userId: string;
  tenantId: string;
  methods: string[];
}

test('inicio de sesión web con MFA: alta del autenticador, códigos de recuperación, sesión, cierre, segundo inicio con el código, y registrar entrada y salida web @SEC-024 @SEC-026 @SEC-044 @TST-111 @RF-MAR-016', async ({
  page,
}) => {
  await page.goto(sessionPath);
  expect((await call(page, 'GET', sessionPath)).status, 'sin sesión: 401').toBe(401);

  // 1. The BFF sends the browser to Jornada.Identity (Code + PKCE), which asks for the password.
  await page.goto(loginPath);
  await expect(page).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await expectAccessible(page);
  await signInWithPassword(page);

  // 2. No second factor yet: the enrolment of the app comes before any session (SEC-024).
  await expect(
    page.getByRole('heading', { name: 'Configura la verificación en dos pasos' }),
  ).toBeVisible();
  await expectAccessible(page);
  const key = (await page.locator('#key').textContent()) ?? '';
  expect(key, 'la clave del autenticador').toMatch(/^[a-z2-7 ]{16,}$/);
  const enrolmentStep = stepOf(Date.now());
  const enrolmentCode = totp(key, enrolmentStep);
  await page.getByLabel('Código de verificación').fill(enrolmentCode);
  await page.getByRole('button', { name: 'Activar' }).click();

  // 3. The recovery codes, shown once.
  await expect(
    page.getByRole('heading', { name: 'Guarda tus códigos de recuperación' }),
  ).toBeVisible();
  await expect(page.locator('ul.codes li')).toHaveCount(10);
  await expectAccessible(page);
  await page.getByRole('link', { name: 'Ya los guardé, continuar' }).click();

  // 4. Back at the API with the session in the cookie: one tenant, and the second factor in its methods.
  await expect(page).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  const first = await session(page);
  expect(first.tenantId).toBe(tenant);
  expect(first.methods).toEqual(expect.arrayContaining(['pwd', 'otp', 'mfa']));
  // The cookie of the BFF by its exact name: on localhost both hosts share the cookie jar (cookies do not tell ports
  // apart), so the cookies of Jornada.Identity (__Host-jornada-id, -2fa, ...) are there too.
  const cookie = (await page.context().cookies()).find(
    (candidate) => candidate.name === '__Host-jornada',
  );
  expect(cookie, 'SEC-044: la cookie __Host- estricta').toMatchObject({
    httpOnly: true,
    secure: true,
    sameSite: 'Strict',
    path: '/',
  });
  expect(cookie?.domain, 'una cookie __Host- es del host exacto').toBe(
    new URL(page.url()).hostname,
  );

  // 5. SEC-044: a change with the cookie and without X-CSRF is refused, and the session goes on.
  expect((await call(page, 'POST', '/api/v1/bff/logout')).status, 'sin X-CSRF: 400').toBe(400);
  expect((await call(page, 'GET', sessionPath)).status).toBe(200);

  // 6. SEC-026: the sign-out revokes the refresh token and ends the cookie; then the provider's sign-out.
  const logout = await call(page, 'POST', '/api/v1/bff/logout', { 'X-CSRF': '1' });
  expect(logout.status).toBe(200);
  const ended = JSON.parse(logout.body) as {
    endSessionUrl: string | null;
    refreshRevoked: boolean;
  };
  expect(ended.refreshRevoked, 'SEC-026: Jornada.Identity confirmó la revocación').toBe(true);
  expect((await call(page, 'GET', sessionPath)).status, 'la cookie terminó').toBe(401);
  expect(ended.endSessionUrl).toMatch(new RegExp(`^${escape(identityUrl)}/`));
  await page.goto(ended.endSessionUrl ?? '');
  await expect(page.getByRole('heading', { name: '¿Cerrar sesión?' })).toBeVisible();
  await expectAccessible(page);
  await page.getByRole('button', { name: 'Cerrar sesión' }).click();
  // The end of the session comes back to the start page of the web (/api/v1/bff/signout-callback → /), whose shell sends whoever has no session to
  // the sign-in with returnUrl=/. Wait until that navigation lands on Jornada.Identity: the one of step 7 starting before it could be replaced by it,
  // and the second sign-in would then come back to / instead of to the session.
  await page.waitForURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));

  // 7. A second sign-in: the password and then the code of the app (never the code already used, SEC-027).
  await page.goto(loginPath);
  await expect(page).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await signInWithPassword(page);
  await expect(page.getByRole('heading', { name: 'Verificación en dos pasos' })).toBeVisible();
  await expectAccessible(page);
  const now = stepOf(Date.now());
  const code = totp(key, now) === enrolmentCode ? totp(key, now + 1) : totp(key, now);
  await page.getByLabel('Código de verificación').fill(code);
  await page.getByRole('button', { name: 'Verificar' }).click();
  await expect(page).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  const second = await session(page);
  expect(second.userId).toBe(first.userId);
  expect(second.methods).toEqual(expect.arrayContaining(['pwd', 'otp', 'mfa']));

  // 8. BLK-F0-012 and BLK-F1-007, "registrar entrada y salida web": the account is only a worker, so the start page takes it to its portal (/mi, 09
  // §3.2), which says that today it works from home. It records the entry (PunchButton), through the BFF, into time.Punch under row-level security, with
  // the time of the server (RN-007), and sees its receipt (UX-012) and its punches of today; then the exit. The page passes axe at each step.
  // The clock of the browser goes three hours behind the runner and the API, which share one: only the receipt by the server falls within seconds of
  // the click (RN-007, D50: the wall clock of the device is kept, never the official time). Behind and not ahead, so the local "today" of the browser
  // always begins before the punch, at any hour of the run.
  await page.clock.setSystemTime(Date.now() - 3 * 3_600_000);
  await page.goto('/');
  await expect(page).toHaveURL(/\/mi$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Mi jornada' })).toBeVisible();
  await expect(page.getByText('Hoy trabajas desde casa.')).toBeVisible();
  const panel = page.getByRole('region', { name: 'Registrar mi jornada' });
  await expect(panel.getByText('Fuera de jornada')).toBeVisible();
  await expect(panel.getByText('Todavía no registras nada hoy.')).toBeVisible();
  await expectAccessible(page);
  const before = Date.now();
  await panel.getByRole('button', { name: /Registrar entrada/ }).click();
  await expect(panel.getByRole('status')).toHaveText(/^Listo: Entrada a las \d{2}:\d{2}\.$/);
  await expect(
    panel.getByRole('list', { name: 'Tus registros de hoy' }).getByRole('listitem'),
  ).toHaveCount(1);
  await expect(panel.getByText(/^Trabajando desde \d{2}:\d{2}$/)).toBeVisible();
  await expect(panel.getByRole('button', { name: /Registrar salida/ })).toBeEnabled();
  const entry = panel.getByRole('region', { name: 'Entrada registrada' });
  await expect(entry.getByText('Válido')).toBeVisible();
  await expect(entry.getByText(/^J-[0-9A-Z]{5}-[0-9A-Z]{5}$/)).toBeVisible();
  await expectAccessible(page);
  await page.screenshot({ path: 'test-results/screenshots/marcaje-web.png', fullPage: true });
  const mine = await call(page, 'GET', '/api/v1/me/punches');
  expect(mine.status).toBe(200);
  const punches = (
    JSON.parse(mine.body) as {
      items: {
        type: string;
        occurredAt: string;
        occurredAtSource: string;
        isEstimated: boolean;
        local: { captureTimeZone: string };
      }[];
    }
  ).items;
  expect(punches).toHaveLength(1);
  expect(punches[0]).toMatchObject({
    type: 'ClockIn',
    occurredAtSource: 'ServerReceipt',
    isEstimated: false,
    local: { captureTimeZone: 'America/Mexico_City' },
  });
  // The official time is the receipt by the server: within the seconds of the click, three hours away from the clock of the browser.
  expect(Math.abs(Date.parse(punches[0]?.occurredAt ?? '') - before)).toBeLessThan(60_000);
  const browserNow = Number(await page.evaluate('Date.now()'));
  expect(Math.abs(Date.parse(punches[0]?.occurredAt ?? '') - browserNow)).toBeGreaterThan(
    2 * 3_600_000,
  );
  // And the page shows exactly that time of the server on the wall of Mexico City, never the clock of the browser (three hours behind).
  const official = new Intl.DateTimeFormat('es-MX', {
    timeZone: 'America/Mexico_City',
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(new Date(punches[0]?.occurredAt ?? ''));
  await expect(panel.getByRole('status')).toHaveText(`Listo: Entrada a las ${official}.`);
  await expect(panel.getByText(`Trabajando desde ${official}`)).toBeVisible();

  // The exit, from the same page: its receipt replaces the one of the entry, the day ends and its two punches are listed; the page passes axe.
  await panel.getByRole('button', { name: /Registrar salida/ }).click();
  await expect(panel.getByRole('status')).toHaveText(/^Listo: Salida a las \d{2}:\d{2}\.$/);
  await expect(panel.getByRole('region', { name: 'Salida registrada' })).toBeVisible();
  await expect(panel.getByText('Fuera de jornada')).toBeVisible();
  await expect(
    panel.getByRole('list', { name: 'Tus registros de hoy' }).getByRole('listitem'),
  ).toHaveCount(2);
  await expectAccessible(page);
  await page.screenshot({
    path: 'test-results/screenshots/marcaje-web-salida.png',
    fullPage: true,
  });
  const both = await call(page, 'GET', '/api/v1/me/punches');
  expect(
    (JSON.parse(both.body) as { items: { type: string }[] }).items.map((item) => item.type),
  ).toEqual(['ClockOut', 'ClockIn']);

  // 9. The web (BLK-F0-010) with that session: the reference page in light and dark, at 360 px and 1280 px, passes axe, and its captures go to
  // the PR (CI uploads test-results/screenshots). The build of CI has the page (VITE_REFERENCE_PAGE); production does not.
  // SEC-044: under the CSP of the host nothing inline is refused, on any page of the app (Chromium logs each refusal to the console).
  const refused: string[] = [];
  page.on('console', (message) => {
    if (message.text().includes('Content Security Policy')) {
      refused.push(message.text());
    }
  });
  for (const theme of ['light', 'dark'] as const) {
    await page.goto('/referencia');
    // The theme the person picks is remembered in the browser (09 §2.3); the specs have no DOM types, so the script goes as text.
    await page.evaluate(`window.localStorage.setItem('jornada.theme', '${theme}')`);
    for (const width of [360, 1280]) {
      await page.setViewportSize({ width, height: 900 });
      await page.reload();
      await expect(
        page.getByRole('heading', { level: 1, name: 'Página de referencia' }),
      ).toBeVisible();
      await expect(
        page.getByRole('table', { name: 'Registros de la semana con su hora y su estado' }),
      ).toBeVisible();
      if (theme === 'dark') {
        await expect(page.locator('html')).toHaveClass(/\bdark\b/);
      } else {
        await expect(page.locator('html')).not.toHaveClass(/\bdark\b/);
      }
      await expectAccessible(page);
      await page.screenshot({
        path: `test-results/screenshots/referencia-${theme}-${String(width)}.png`,
        fullPage: true,
      });
    }
  }

  // The dialog with a reason (a native modal <dialog>): it opens with the focus inside, passes axe open, and closes with Escape.
  await page.getByText('J-2026-100000').click();
  await page.getByRole('button', { name: 'Rechazar' }).click();
  const dialog = page.getByRole('dialog', { name: 'Rechazar el registro J-2026-100000' });
  await expect(dialog).toBeVisible();
  await expect(dialog.getByLabel('Motivo (obligatorio)')).toBeFocused();
  await expectAccessible(page);
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  expect(refused, 'SEC-044: la CSP no rechazó nada en línea').toEqual([]);
});

async function signInWithPassword(page: Page): Promise<void> {
  await page.getByLabel('Correo electrónico').fill(email);
  await page.getByLabel('Contraseña').fill(password);
  await page.getByRole('button', { name: 'Entrar' }).click();
}

async function session(page: Page): Promise<Session> {
  const response = await call(page, 'GET', sessionPath);
  expect(response.status).toBe(200);
  return JSON.parse(response.body) as Session;
}

/** A request of the page itself, as the SPA makes it: same origin, with the cookie (SameSite=Strict). */
async function call(
  page: Page,
  method: 'GET' | 'POST',
  path: string,
  headers: Record<string, string> = {},
): Promise<{ status: number; body: string }> {
  return page.evaluate(
    async (request) => {
      const response = await fetch(request.path, {
        method: request.method,
        headers: request.headers,
        credentials: 'same-origin',
      });
      return { status: response.status, body: await response.text() };
    },
    { method, path, headers },
  );
}

function escape(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function required(name: string): string {
  const value = process.env[name];
  if (value === undefined || value === '') {
    throw new Error(`${name} is required (see tests/e2e/README.md).`);
  }

  return value;
}

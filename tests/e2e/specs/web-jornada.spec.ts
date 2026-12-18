import { randomUUID } from 'node:crypto';
import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectAccessible } from '../support/axe';
import { escape, required, signInWithPassword } from '../support/identity';
import { identityUrl } from '../support/urls';

/**
 * BLK-F1-022 part 22e-1: the screens of the worker of 22b and 22d in the web, with axe (TST-111) at 360 px and 1280 px, as far as the seed of
 * tests/Jornada.E2E.Seed reaches. The worker of the seed has no calculated workday (this job does not run Jornada.Worker, which calculates them) and no
 * correction (it is new on every run and has not punched yet: web-sign-in.spec.ts runs after this one), so "Mi historial" (UX-020) shows its empty
 * month, the day of yesterday (UX-021) says that it has no calculated workday, and a change that does not exist (UX-023, `/mi/correcciones/{id}`) says
 * that it was not found.
 * The screens with content (the timeline of a day, a proposal to accept or reject, "en disputa") and TST-026 need a seed with a calculated workday and
 * a correction: part 22e-2. It only reads: the three unread notifications of web-notifications.spec.ts stay unread. Each screen leaves its capture for
 * the PR (test data, no real person).
 */
const email = required('E2E_EMAIL');
const password = required('E2E_PASSWORD');
const sessionPath = '/api/v1/bff/session';
const loginPath = `/api/v1/bff/login?returnUrl=${encodeURIComponent(sessionPath)}`;

test('pantallas de jornada y correcciones del trabajador sin datos que mostrar: mi historial, el día sin jornada calculada y un cambio que no existe, con axe a 360 y 1280 px @TST-111', async ({
  page,
}) => {
  // 1. The sign-in of the worker of the seed (only a worker: the password alone, SEC-024 by role), back at the API with its session.
  await page.goto(loginPath);
  await expect(page).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await signInWithPassword(page, email, password);
  await expect(page).toHaveURL(new RegExp(`${escape(sessionPath)}$`));

  // 2. "Mi historial" (UX-020, `/mi/historial`) from the menu: the month in progress, asked for by its dates only; without a calculated workday its
  // empty state, with the way back to its day once there is one.
  await page.goto('/');
  await expect(page).toHaveURL(/\/mi$/);
  const month = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/me/workdays',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Mi historial', exact: true })
    .click();
  await expect(page).toHaveURL(/\/mi\/historial$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Mi historial' })).toBeVisible();
  const workdays = await month;
  expect(workdays.status()).toBe(200);
  expect([...new URL(workdays.url()).searchParams.keys()].sort()).toEqual(['from', 'to']);
  const emptyMonth = page.getByRole('heading', {
    level: 2,
    name: 'No hay jornadas calculadas en este mes.',
  });
  await expect(emptyMonth).toBeVisible();
  await everyWidth(page, 'mi-historial', async () => {
    await expect(emptyMonth).toBeVisible();
  });

  // 3. The day of yesterday (UX-021, `/mi/historial/{fecha}`): the API answers 404 without a calculated workday, and the page says so instead of an
  // empty day (09 §2.5), under the title of that day.
  const day = yesterday();
  await page.goto(`/mi/historial/${day}`);
  await expect(page.getByRole('heading', { level: 1, name: /^Tu jornada del / })).toBeVisible();
  const noDay = page.getByRole('heading', {
    level: 2,
    name: 'No hay una jornada calculada de ese día.',
  });
  await expect(noDay).toBeVisible();
  await everyWidth(page, 'mi-dia-sin-jornada', async () => {
    await expect(noDay).toBeVisible();
  });

  // 4. A change that does not exist (UX-023, `/mi/correcciones/{id}`, only its id in the address, SEC-047): the 404 of the API, in words, with the
  // way back; nothing to answer.
  await page.goto(`/mi/correcciones/${randomUUID()}`);
  await expect(
    page.getByRole('heading', { level: 2, name: 'No encontramos este cambio' }),
  ).toBeVisible();
  await expect(page.getByRole('button', { name: 'Acepto' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'No acepto' })).toHaveCount(0);
  await everyWidth(page, 'mi-correccion-no-encontrada', async () => {
    await expect(
      page.getByRole('heading', { level: 2, name: 'No encontramos este cambio' }),
    ).toBeVisible();
  });
});

/** The page at 360 px and at 1280 px: reloaded, ready, with axe and its capture. */
async function everyWidth(page: Page, name: string, ready: () => Promise<void>): Promise<void> {
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await page.reload();
    await ready();
    await expectAccessible(page);
    await page.screenshot({
      path: `test-results/screenshots/${name}-${String(width)}.png`,
      fullPage: true,
    });
  }
}

/** Yesterday in Mexico City (the zone of the work site of the seed), as `YYYY-MM-DD`. */
function yesterday(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Mexico_City' }).format(
    Date.now() - 86_400_000,
  );
}

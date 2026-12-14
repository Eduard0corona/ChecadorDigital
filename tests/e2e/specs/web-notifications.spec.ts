import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectAccessible } from '../support/axe';
import { escape, required, signInWithPassword } from '../support/identity';
import { identityUrl } from '../support/urls';

/**
 * BLK-F1-021 part 21d: the bell and the inbox of UX-040 in the web, end to end against the center of 21c. The worker of tests/Jornada.E2E.Seed has three
 * unread notifications (a missing punch, a reviewed punch and a pending agreement, the newest first). The bell in the header of every page says so ("3
 * notificaciones sin leer", 09 UX-040 A11y) and opens the inbox; opening a notification marks it read and takes the person to its screen of the web
 * (RF-NOT-002 CA1), one with the mouse and one with the keyboard; "Marcar todo como leído" marks the rest; the filter "Sin leer" then shows its empty
 * state. The inbox passes axe at 360 px and 1280 px (TST-111) and leaves its captures for the PR (test data, no real person).
 */
const email = required('E2E_EMAIL');
const password = required('E2E_PASSWORD');
const sessionPath = '/api/v1/bff/session';
const loginPath = `/api/v1/bff/login?returnUrl=${encodeURIComponent(sessionPath)}`;
const center = '/api/v1/me/notifications';

interface NotificationPage {
  items: { title: string; deepLink: string; readAt: string | null }[];
  total: number | string | null;
}

test('campana y bandeja de notificaciones del trabajador: contador, abrir la marca leída y lleva a su pantalla, marcar todo como leído y filtro, con axe a 360 y 1280 px @RF-NOT-002 @TST-111', async ({
  page,
}) => {
  // 1. The sign-in of the worker of the seed (only a worker: the password alone, SEC-024 by role), back at the API with its session; its three
  // notifications are there and unread.
  await page.goto(loginPath);
  await expect(page).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await signInWithPassword(page, email, password);
  await expect(page).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  const seeded = await list(page, '?unread=true&includeTotal=true');
  expect(Number(seeded.total), 'las tres notificaciones de la siembra, sin leer').toBe(3);

  // 2. The bell in the header (09 §3.1 and §3.2) of "Mi jornada" says how many are unread, in its name and on its badge, and the page passes axe with it.
  await page.goto('/');
  await expect(page).toHaveURL(/\/mi$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Mi jornada' })).toBeVisible();
  const header = page.getByRole('banner', { name: 'Tu cuenta' });
  const bell = (name: string) => header.getByRole('link', { name, exact: true });
  // What the bell shows on screen: its word and its badge are hidden from screen readers, which hear only the name (WCAG 2.5.3).
  const seen = (name: string) => bell(name).locator('span[aria-hidden="true"]');
  await expect(seen('3 notificaciones sin leer')).toHaveText(['Notificaciones', '3']);
  await expectAccessible(page);

  // 3. The inbox (UX-040, /mi/notificaciones): the newest first, each unread one in bold and with "Sin leer" in words, its full text and when it arrived.
  await bell('3 notificaciones sin leer').click();
  await expect(page).toHaveURL(/\/mi\/notificaciones$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Notificaciones' })).toBeVisible();
  await expect(bell('3 notificaciones sin leer')).toHaveAttribute('aria-current', 'page');
  const inbox = page.getByRole('list', {
    name: 'Tus notificaciones, de la más reciente a la más antigua',
  });
  const items = inbox.getByRole('button');
  await expect(items).toHaveCount(3);
  await expect(items.nth(0)).toContainText('Te falta un registro');
  await expect(items.nth(0)).toContainText('No registraste tu salida del');
  await expect(items.nth(1)).toContainText('Registro revisado');
  await expect(items.nth(2)).toContainText('Convenio por revisar');
  await expect(inbox.getByText('Sin leer', { exact: true })).toHaveCount(3);
  await expect(items.nth(0).locator('time')).toHaveText(/^Hace /);
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await page.reload();
    await expect(items).toHaveCount(3);
    await expectAccessible(page);
    await page.screenshot({
      path: `test-results/screenshots/notificaciones-${String(width)}.png`,
      fullPage: true,
    });
  }

  // 4. Opening the pending agreement marks it read and takes the person to "Mis documentos" (RF-NOT-002 CA1); the bell says 2.
  const agreement = inbox.getByRole('button', { name: /^Convenio por revisar/ });
  await agreement.click();
  await expect(page).toHaveURL(/\/mi\/documentos$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Mis documentos' })).toBeVisible();
  await expect(seen('2 notificaciones sin leer')).toHaveText(['Notificaciones', '2']);

  // 5. Back at the inbox, the agreement is read (no longer in bold nor "Sin leer"); the reviewed punch opens with the keyboard and takes the person to
  // "Mi jornada"; the bell says 1, in the singular.
  await bell('2 notificaciones sin leer').click();
  await expect(agreement).not.toContainText('Sin leer');
  await expect(inbox.getByText('Sin leer', { exact: true })).toHaveCount(2);
  await inbox.getByRole('button', { name: /^Registro revisado/ }).focus();
  await page.keyboard.press('Enter');
  await expect(page).toHaveURL(/\/mi$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Mi jornada' })).toBeVisible();
  await expect(seen('1 notificación sin leer')).toHaveText(['Notificaciones', '1']);

  // 6. "Marcar todo como leído" marks the last one: the result is announced and takes the focus, the bell names only the inbox, no badge.
  await bell('1 notificación sin leer').click();
  await expect(items).toHaveCount(3);
  await page.getByRole('button', { name: 'Marcar todo como leído' }).click();
  const done = page.getByRole('status').filter({
    hasText: 'Listo: marcamos todas tus notificaciones como leídas.',
  });
  await expect(done).toBeFocused();
  await expect(seen('Notificaciones')).toHaveText(['Notificaciones']);
  await expect(inbox.getByText('Sin leer', { exact: true })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Marcar todo como leído' })).toHaveCount(0);
  await expectAccessible(page);
  await page.screenshot({
    path: 'test-results/screenshots/notificaciones-leidas.png',
    fullPage: true,
  });

  // 7. The filter "Sin leer" shows its empty state; the API agrees: nothing unread, and the three read.
  await page.getByLabel('Mostrar').selectOption({ label: 'Sin leer' });
  await expect(
    page.getByRole('heading', { level: 2, name: 'No tienes notificaciones sin leer.' }),
  ).toBeVisible();
  await expectAccessible(page);
  expect(Number((await list(page, '?unread=true&includeTotal=true')).total)).toBe(0);
  const all = await list(page, '');
  expect(all.items.map((item) => [item.title, item.deepLink])).toEqual([
    ['Te falta un registro', '/mi'],
    ['Registro revisado', '/mi'],
    ['Convenio por revisar', '/mi/documentos'],
  ]);
  expect(all.items.every((item) => item.readAt !== null)).toBe(true);
});

/** A page of the in-app center of the session, read as the SPA reads it: same origin, with the cookie (SameSite=Strict). */
async function list(page: Page, query: string): Promise<NotificationPage> {
  const response = await page.evaluate(async (url) => {
    const answer = await fetch(url, { credentials: 'same-origin' });
    return { status: answer.status, body: await answer.text() };
  }, `${center}${query}`);
  expect(response.status).toBe(200);
  return JSON.parse(response.body) as NotificationPage;
}

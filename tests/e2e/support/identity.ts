import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectAccessible } from './axe';
import { stepOf, totp } from './totp';

/** A variable of the environment the specs need (tests/e2e/README.md lists them). */
export function required(name: string): string {
  const value = process.env[name];
  if (value === undefined || value === '') {
    throw new Error(`${name} is required (see tests/e2e/README.md).`);
  }

  return value;
}

/** A text as a literal inside a regular expression. */
export function escape(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

/** The page of the password of Jornada.Identity, filled and sent. */
export async function signInWithPassword(
  page: Page,
  email: string,
  password: string,
): Promise<void> {
  await page.getByLabel('Correo electrónico').fill(email);
  await page.getByLabel('Contraseña').fill(password);
  await page.getByRole('button', { name: 'Entrar' }).click();
}

/** The authenticator app enrolled by {@link enrolAuthenticator}: its key, and the code that enrolled it (never valid again, SEC-027). */
export interface EnrolledAuthenticator {
  key: string;
  code: string;
}

/**
 * The enrolment of the authenticator app that follows the first password of an account that must have a second factor and has none (SEC-024), with axe
 * on each page (TST-111): the code of the app for the key the page shows, then its 10 recovery codes, shown once, then "continuar".
 */
export async function enrolAuthenticator(page: Page): Promise<EnrolledAuthenticator> {
  await expect(
    page.getByRole('heading', { name: 'Configura la verificación en dos pasos' }),
  ).toBeVisible();
  await expectAccessible(page);
  const key = (await page.locator('#key').textContent()) ?? '';
  expect(key, 'la clave del autenticador').toMatch(/^[a-z2-7 ]{16,}$/);
  const code = totp(key, stepOf(Date.now()));
  await page.getByLabel('Código de verificación').fill(code);
  await page.getByRole('button', { name: 'Activar' }).click();
  await expect(
    page.getByRole('heading', { name: 'Guarda tus códigos de recuperación' }),
  ).toBeVisible();
  await expect(page.locator('ul.codes li')).toHaveCount(10);
  await expectAccessible(page);
  await page.getByRole('link', { name: 'Ya los guardé, continuar' }).click();
  return { key, code };
}

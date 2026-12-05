import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';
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

/**
 * The enrolment of the authenticator app that follows the first password of an account without a second factor (SEC-024), through its recovery codes:
 * the code of the app for the key the page shows, then "continuar". It returns the key, for a later sign-in.
 */
export async function enrolAuthenticator(page: Page): Promise<string> {
  await expect(
    page.getByRole('heading', { name: 'Configura la verificación en dos pasos' }),
  ).toBeVisible();
  const key = (await page.locator('#key').textContent()) ?? '';
  expect(key, 'la clave del autenticador').toMatch(/^[a-z2-7 ]{16,}$/);
  await page.getByLabel('Código de verificación').fill(totp(key, stepOf(Date.now())));
  await page.getByRole('button', { name: 'Activar' }).click();
  await expect(
    page.getByRole('heading', { name: 'Guarda tus códigos de recuperación' }),
  ).toBeVisible();
  await page.getByRole('link', { name: 'Ya los guardé, continuar' }).click();
  return key;
}

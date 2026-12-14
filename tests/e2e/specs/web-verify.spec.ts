import { readFileSync } from 'node:fs';
import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectAccessible } from '../support/axe';
import { readZip, writeZip } from '../support/zip';
import type { ZipEntry } from '../support/zip';

/**
 * BLK-F1-031 part 31f: the public verification page UX-132 (/verificar) end to end against the endpoints of 31e, with no session. Empty, it passes axe
 * in light and dark at 360 px and 1280 px (TST-111) and asks the API for nothing. A code the platform does not have says "No coincide"; the code of the
 * golden package tramos.zip, which tests/Jornada.E2E.Seed registers in plat.PublicVerificationRecord as the export job would, says "Auténtico —
 * generado el … por …". The same package with one byte of datos/marcajes.csv changed (the case TST-045 of the golden vectors of jornada-verify) says
 * "No coincide · datos/marcajes.csv" without any request: the browser compares every file with the manifest. The intact package sends only its
 * manifest.json and manifest.jws, once; the development keys of this API are not the key that signed the golden package, so the platform answers
 * "No coincide" and the page says that the files did match. "Auténtico" for a package needs one signed by the keys of the running API, which only
 * Jornada.Worker writes: pending (docs/development/blk-f1-031-verificador.md §17). Test data, no real person.
 */
const verifyPath = '/verificar';
const golden = readFileSync(
  new URL('../../Jornada.Verifier.Tests/vectors/verify-v1/packages/tramos.zip', import.meta.url),
);
// What the seed registers for tramos.zip: the code and the legal name of its manifest, its date of generation in the zone of the Centre and the rows of
// its datos/marcajes.csv.
const goldenCode = '7KD2-M9QX-4HTV';
const authentic =
  'Auténtico — generado el 09-mar-2027 por Comercial del Norte, S.A. de C.V. · 6 registros';

interface Sent {
  method: string;
  path: string;
  body: string | null;
}

/** Every request of the page to the API (fetch), from now on: the assets and the document are not. */
function requestsOf(page: Page): Sent[] {
  const sent: Sent[] = [];
  page.on('request', (request) => {
    if (request.resourceType() === 'fetch' || request.resourceType() === 'xhr') {
      sent.push({
        method: request.method(),
        path: new URL(request.url()).pathname,
        body: request.postData(),
      });
    }
  });
  return sent;
}

/** SEC-044: under the CSP of the host nothing inline is refused (Chromium logs each refusal to the console). */
function refusalsOf(page: Page): string[] {
  const refused: string[] = [];
  page.on('console', (message) => {
    if (message.text().includes('Content Security Policy')) {
      refused.push(message.text());
    }
  });
  return refused;
}

async function choosePackage(page: Page, name: string, archive: Buffer): Promise<void> {
  const chooser = page.waitForEvent('filechooser');
  await page.getByRole('button', { name: 'Elegir archivo' }).click();
  await (await chooser).setFiles({ name, mimeType: 'application/zip', buffer: archive });
  await expect(page.getByText(`Elegiste: ${name}`)).toBeVisible();
  await page.getByRole('button', { name: 'Verificar el paquete' }).click();
}

function entry(entries: readonly ZipEntry[], name: string): ZipEntry {
  const found = entries.find((candidate) => candidate.name === name);
  if (found === undefined) {
    throw new Error(`${name} is not in the golden package.`);
  }
  return found;
}

test('verificación pública UX-132 vacía: sin sesión ni peticiones, con axe en claro y oscuro a 360 y 1280 px @TST-111', async ({
  page,
}) => {
  const sent = requestsOf(page);
  const refused = refusalsOf(page);
  for (const theme of ['light', 'dark'] as const) {
    await page.goto(verifyPath);
    // The theme the person picks is remembered in the browser (09 §2.3); the specs have no DOM types, so the script goes as text.
    await page.evaluate(`window.localStorage.setItem('jornada.theme', '${theme}')`);
    for (const width of [360, 1280]) {
      await page.setViewportSize({ width, height: 900 });
      await page.reload();
      await expect(
        page.getByRole('heading', { level: 1, name: 'Verificar un documento' }),
      ).toBeVisible();
      await expect(page.getByLabel('Folio o código de verificación')).toBeVisible();
      await expect(page.getByRole('button', { name: 'Elegir archivo' })).toBeVisible();
      await expect(
        page.getByRole('heading', { name: 'Cómo verificar por tu cuenta' }),
      ).toBeVisible();
      // Outside the Shell: no menu of the app, and no session asked for.
      await expect(page.getByRole('navigation', { name: 'Menú principal' })).toHaveCount(0);
      if (theme === 'dark') {
        await expect(page.locator('html')).toHaveClass(/\bdark\b/);
      } else {
        await expect(page.locator('html')).not.toHaveClass(/\bdark\b/);
      }
      await expectAccessible(page);
      await page.screenshot({
        path: `test-results/screenshots/verificacion-${theme}-${String(width)}.png`,
        fullPage: true,
      });
    }
  }
  expect(sent, 'la página vacía no pide nada a la API').toEqual([]);
  expect(refused).toEqual([]);
});

test('verificación pública UX-132 por código: uno que no existe no coincide y el del paquete registrado es auténtico @TST-111', async ({
  page,
}) => {
  const sent = requestsOf(page);
  await page.goto(verifyPath);
  const code = page.getByLabel('Folio o código de verificación');
  const result = page.getByRole('status', { name: 'Resultado del código' });

  // 1. A code that no document has: "No coincide", the same answer as a revoked or expired one (31e).
  await code.fill('0000-0000-0000');
  await page.getByRole('button', { name: 'Verificar código' }).click();
  await expect(result.getByText('No coincide', { exact: true })).toBeVisible();
  await expect(
    result.getByText(/No hay un documento vigente con ese código o folio/),
  ).toBeVisible();
  await expectAccessible(page);

  // 2. The code of tramos.zip, typed in lower case and with spaces: the page normalizes it, and the platform vouches for it.
  await code.fill('7kd2 m9qx 4htv');
  await page.getByRole('button', { name: 'Verificar código' }).click();
  await expect(result.getByText(authentic, { exact: true })).toBeVisible();
  await expect(
    result.getByText('Documento: Paquete probatorio para la autoridad', { exact: true }),
  ).toBeVisible();
  await expect(result.getByRole('link', { name: 'Cómo verificar por tu cuenta' })).toBeVisible();
  await expectAccessible(page);
  await page.screenshot({
    path: 'test-results/screenshots/verificacion-codigo-autentico.png',
    fullPage: true,
  });

  // One GET per verification, as JSON, with no body.
  expect(sent).toEqual([
    { method: 'GET', path: '/verify/0000-0000-0000', body: null },
    { method: 'GET', path: `/verify/${goldenCode}`, body: null },
  ]);
});

test('verificación pública UX-132 por paquete: un byte cambiado se nombra sin peticiones, y del intacto solo salen el manifiesto y su firma @TST-111', async ({
  page,
}) => {
  const sent = requestsOf(page);
  const entries = readZip(golden);
  await page.goto(verifyPath);
  const result = page.getByRole('status', { name: 'Resultado del paquete' });

  // 1. One byte of datos/marcajes.csv changed (the case of TST-045 in the golden vectors: byte 1132), in a ZIP that is otherwise sound: the browser finds
  // the file whose SHA-256 is not the one of the manifest, and nothing goes to the platform.
  const altered = entries.map((file) => {
    if (file.name !== 'datos/marcajes.csv') {
      return file;
    }
    const data = Buffer.from(file.data);
    data.writeUInt8((data.readUInt8(1132) ^ 0x01) & 0xff, 1132);
    return { name: file.name, data };
  });
  await choosePackage(page, 'tramos-alterado.zip', writeZip(altered));
  await expect(result.getByText('No coincide · datos/marcajes.csv', { exact: true })).toBeVisible();
  await expect(
    result.getByText(
      'datos/marcajes.csv: su contenido cambió (su SHA-256 no es el del manifiesto).',
      { exact: true },
    ),
  ).toBeVisible();
  await expectAccessible(page);
  await page.screenshot({
    path: 'test-results/screenshots/verificacion-paquete-alterado.png',
    fullPage: true,
  });
  expect(sent, 'un paquete que no coincide no sale del navegador').toEqual([]);

  // 2. The intact package: its 20 files match, and only manifest.json and manifest.jws go to the platform, in base64, once. The development keys of
  // this API did not sign it, so the platform does not vouch for it.
  await choosePackage(page, 'tramos.zip', golden);
  await expect(result.getByText('No coincide', { exact: true })).toBeVisible();
  await expect(
    result.getByText(/^Los archivos coinciden con su manifiesto, pero la plataforma no reconoce/),
  ).toBeVisible();
  await expectAccessible(page);
  expect(sent.map(({ method, path }) => ({ method, path }))).toEqual([
    { method: 'POST', path: '/verify/manifests' },
  ]);
  expect(JSON.parse(sent[0]?.body ?? 'null')).toEqual({
    manifestJson: entry(entries, 'manifest.json').data.toString('base64'),
    manifestJws: entry(entries, 'manifest.jws').data.toString('base64'),
  });
});

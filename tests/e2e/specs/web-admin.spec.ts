import { expect, test } from '@playwright/test';
import type { Page, Request } from '@playwright/test';
import { randomUUID } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { expectAccessible } from '../support/axe';
import { enrolAuthenticator, escape, required, signInWithPassword } from '../support/identity';
import { stepOf, totp } from '../support/totp';
import { apiUrl, identityUrl } from '../support/urls';

/**
 * BLK-F1-008, "terminado cuando": the administrator configures the organization from the web, end to end and with axe on each page (TST-111). The account of
 * tests/Jornada.E2E.Seed, TenantAdmin of the tenant without a second factor, signs in and enrols its authenticator app (SEC-024). Then the assistant
 * (UX-090, minimal) shows what the tenant already holds; the administrator registers an employer (RF-ADM-002), a work site where it operates
 * (RF-ADM-003) and a worker of the kiosk only (RF-ADM-006 CA1), makes that worker the direct manager of the worker of the seed (RF-ADM-009), registers a
 * worker with an e-mail and prints their activation sheet (RF-ADM-008, BLK-F1-009 part 9c) and assigns a
 * role over the whole organization to the account without roles of the seed, within the window of its recent authentication (RF-ADM-011, 05 §8.3). At
 * the end it signs out and signs in again with the code of its app (SEC-024; since BLK-F1-009 part 9d-2 the worker of web-sign-in.spec.ts has no second
 * factor, so this account covers the second step), walks the export for the authority to its summary (UX-075, BLK-F1-029 part 29j-1), follows it in the
 * downloads center (UX-113, part 29j-2), finds it in the audit log (UX-076, part 29k), opens its start page, the board of HR (UX-070 basic,
 * BLK-F1-032 part 32g-1), "Mi equipo hoy" with its CSV (UX-050, part 32g-2), "Reportes" with its CSV (UX-111 básicos, part 32g-3) and the tab
 * "Retención por litigio" of "Privacidad" (UX-099, BLK-F1-033 part 33j-3), where it places a hold on its employer and releases it, and last
 * "Correcciones y disputas" (UX-072) with "Nueva corrección" and the workdays of the worker of the seed (UX-055), with nothing calculated to show
 * (BLK-F1-022 part 22e-1). Each screen leaves its capture for the PR (test data, no real person). The names, the RFC, the code and the
 * number are new on every run: the database of a local run keeps the ones before.
 */
const email = required('E2E_ADMIN_EMAIL');
const password = required('E2E_ADMIN_PASSWORD');
const tenant = required('E2E_TENANT');
// The number of the worker of the seed on this run: the workers of previous runs stay in a local database, under the same name.
const employeeNumber = required('E2E_EMPLOYEE_NUMBER');
const sessionPath = '/api/v1/bff/session';
const loginPath = `/api/v1/bff/login?returnUrl=${encodeURIComponent(sessionPath)}`;

interface Session {
  tenantId: string;
  roles: string[];
  methods: string[];
}

test('el administrador configura la organización desde la web: asistente, razón social, centro, trabajador, jefe directo, hoja de activación y rol, con axe en cada pantalla @SEC-024 @TST-111 @RF-ADM-001 @RF-ADM-002 @RF-ADM-003 @RF-ADM-006 @RF-ADM-008 @RF-ADM-009 @RF-ADM-011', async ({
  page,
}) => {
  // More than thirty screens, each with axe and its capture, the map, and a second sign-in: more than the minute of one sign-in.
  test.setTimeout(600_000);
  const run = word(6);
  const employer = `Comercializadora ${run}`;
  const rfc = `ETE000101${letters(3)}`;
  const site = `Planta ${run}`;
  const manager = { given: 'Jefa', family: word(7) };
  const managerName = `${manager.given} ${manager.family}`;

  // 1. The sign-in of the administrator: the password, then the enrolment of the app and its recovery codes (SEC-024), and back at the API with its
  // session.
  await page.goto(loginPath);
  await expect(page).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await signInWithPassword(page, email, password);
  const app = await enrolAuthenticator(page);
  await expect(page).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  const session = await readSession(page);
  expect(session.tenantId).toBe(tenant);
  expect(session.roles).toContain('TenantAdmin');
  expect(session.methods).toEqual(expect.arrayContaining(['pwd', 'otp', 'mfa']));

  // 2. The assistant, the first screen the settings offer to the administrator: the seed left an employer and a work site, so two of five are done,
  // and the agreement stays pending with what the record loses as evidence (RF-ADM-001 CA2).
  await page.goto('/configuracion');
  await page
    .getByRole('navigation', { name: 'Pantallas de configuración' })
    .getByRole('link', { name: /^Asistente/ })
    .click();
  await expect(
    page.getByRole('heading', { level: 1, name: 'Asistente de configuración' }),
  ).toBeVisible();
  const ready = page.getByRole('progressbar', { name: 'Listo para operar' });
  await expect(ready).toHaveAttribute('value', '2');
  await expect(ready).toHaveAttribute('max', '5');
  const steps = page.getByRole('list', { name: 'Pasos para operar' });
  await expect(steps.getByText('Pendiente: convenio')).toBeVisible();
  await expect(
    steps.getByText(
      'Sin convenio aceptado, el registro pierde fuerza como prueba (art. 132 fr. XXXIV).',
    ),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-asistente');

  // 3. An employer (RF-ADM-002): a person "moral" with its RFC and its fiscal address.
  await page.goto('/configuracion/razones-sociales/nueva');
  await page.getByLabel(/^Razón social/).fill(employer);
  await page.getByLabel(/^RFC/).fill(rfc);
  await fillAddress(page);
  await expectAccessible(page);
  await capture(page, 'admin-razon-social');
  await page.getByRole('button', { name: 'Guardar' }).click();
  await expect(page.getByText(`Se agregó la razón social ${employer}.`)).toBeVisible();
  await expect(page).toHaveURL(/\/configuracion\/razones-sociales$/);
  await expectAccessible(page);

  // 4. A work site where that employer operates (RF-ADM-003): its zone is the one its state suggests (America/Mexico_City).
  await page.goto('/configuracion/centros/nuevo');
  await page.getByLabel(/^Nombre/).fill(site);
  await page.getByLabel(/^Clave/).fill(`E2E-${letters(4)}`);
  await page.getByLabel(/^Tipo/).selectOption({ label: 'Planta' });
  await fillAddress(page);
  await page.getByRole('checkbox', { name: employer }).check();
  await expect(page.getByLabel(/^Zona horaria/).locator('option:checked')).toContainText(
    'America/Mexico_City',
  );
  await expectAccessible(page);
  await capture(page, 'admin-centro');
  await page.getByRole('button', { name: 'Guardar' }).click();
  await expect(page.getByText(`Se agregó el centro de trabajo ${site}.`)).toBeVisible();
  await expect(page).toHaveURL(/\/configuracion\/centros$/);
  await expectAccessible(page);

  // 5. A worker of that employer at that work site, hired today, without an email nor a phone: only after confirming the kiosk (RF-ADM-006 CA1).
  await page.goto('/personas/nuevo');
  await page.getByLabel(/^Nombre o nombres/).fill(manager.given);
  await page.getByLabel(/^Primer apellido/).fill(manager.family);
  await page.getByLabel(/^Razón social/).selectOption({ label: employer });
  await page.getByLabel(/^Número de empleado/).fill(`E2E-J${letters(6)}`);
  await page.getByLabel(/^Centro de trabajo/).selectOption({ label: site });
  await page.getByRole('checkbox', { name: 'Solo marcará en un kiosco' }).check();
  await expectAccessible(page);
  await capture(page, 'admin-trabajador');
  await page.getByRole('button', { name: 'Registrar trabajador' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Registraste a' })).toContainText(
    `Registraste a ${managerName}.`,
  );
  await expect(page).toHaveURL(/\/personas$/);
  await expectAccessible(page);

  // 6. That worker becomes the direct manager of the worker of the seed from today (RF-ADM-009; 07: POST /employees/{employeeId}/manager), found by its
  // whole number: the search takes it, and the name is the same as the workers of previous runs.
  const worker = `Persona E2E, número ${employeeNumber}`;
  await page.goto('/configuracion/estructura/jefes');
  await page.getByRole('searchbox', { name: 'Buscar trabajador' }).fill(employeeNumber);
  await page
    .getByRole('group', { name: 'Trabajadores encontrados' })
    .getByRole('radio', { name: worker, exact: true })
    .check();
  await expect(page.getByText('No tiene jefe directo: sus solicitudes van a RH.')).toBeVisible();
  await page.getByRole('searchbox', { name: 'Buscar al nuevo jefe' }).fill(manager.family);
  await page
    .getByRole('group', { name: 'Personas encontradas' })
    .getByRole('radio', { name: new RegExp(`^${escape(managerName)}, número `) })
    .check();
  await page.getByRole('button', { name: 'Cambiar jefe' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'es jefe directo de' })).toHaveText(
    new RegExp(`^Desde el .+, ${escape(managerName)} es jefe directo de ${escape(worker)}\\.$`),
  );
  await expect(
    page.getByText(new RegExp(`^Su jefe directo es ${escape(managerName)} desde el `)),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-jefe-directo');

  // The delegations of approvals (UX-094, RN-202; BLK-F2-004 part 4g): the administrator decides approvals over the whole organization and finds people
  // (Organization.Manage), so it has the tab and "Nueva delegación". The list, then the form empty, with the errors of an empty submit and filled, each
  // with axe: the new manager delegates the business trips of two days from tomorrow (Mexico City, the zone of its work site) to the worker of the seed,
  // a kind nothing of these files asks for, so no later step changes once delegations apply (part 4c-2). Back at the list, the page says it.
  await page
    .getByRole('navigation', { name: 'Secciones de Estructura' })
    .getByRole('link', { name: 'Delegaciones' })
    .click();
  await expect(page.getByRole('heading', { level: 2, name: 'Delegaciones' })).toBeVisible();
  await expect(
    page
      .getByRole('heading', { name: 'No hay delegaciones activas ni programadas' })
      .or(page.getByRole('table', { name: 'Delegaciones de aprobación' })),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-delegaciones');
  await page.getByRole('link', { name: 'Nueva delegación' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Nueva delegación' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/configuracion/estructura/delegaciones/nueva');
  await expectAccessible(page);
  await page.getByRole('button', { name: 'Registrar delegación' }).click();
  await expect(page.getByText('Revisa 4 campos:')).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-delegacion-errores');
  await page.getByRole('radio', { name: 'Las de un jefe de mi alcance' }).check();
  await page.getByRole('searchbox', { name: 'Buscar al jefe' }).fill(manager.family);
  await page
    .getByRole('group', { name: 'Jefe que delega' })
    .getByRole('radio', { name: new RegExp(`^${escape(managerName)}, número `) })
    .check();
  await page
    .getByRole('searchbox', { name: 'Buscar a quien aprueba en su lugar' })
    .fill(employeeNumber);
  await page
    .getByRole('group', { name: 'Aprueba en su lugar' })
    .getByRole('radio', { name: worker, exact: true })
    .check();
  const mexicoCity = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Mexico_City' });
  await page.getByLabel(/^Primer día/).fill(mexicoCity.format(Date.now() + 86_400_000));
  await page.getByLabel(/^Último día/).fill(mexicoCity.format(Date.now() + 2 * 86_400_000));
  await page.getByRole('checkbox', { name: 'Viaje o comisión' }).check();
  await expectAccessible(page);
  await capture(page, 'admin-delegacion-nueva');
  await page.getByRole('button', { name: 'Registrar delegación' }).click();
  const delegated = page.getByRole('status', { name: 'Resultado del último cambio' });
  await expect(delegated).toHaveText(
    new RegExp(`^Se registró la delegación de ${escape(managerName)} en .+\\.$`),
  );
  await expect(delegated).toBeFocused();
  expect(new URL(page.url()).pathname).toBe('/configuracion/estructura/delegaciones');
  await expect(page.getByRole('row', { name: new RegExp(escape(managerName)) })).toContainText(
    'Programada',
  );
  await expectAccessible(page);
  await capture(page, 'admin-delegaciones-registrada');

  // The routes of approval, read only, and "¿A quién llegaría?" (UX-094, RN-200; BLK-F2-004 part 4k-1): the administrator reads the routes
  // (Policy.Configure) and reassigns and finds people, so it has the tab and the simulator. The list is the routes the provisioning seeded, or its empty
  // state while it runs; the preview of the vacations of the worker of the seed is its levels or "no route", both with axe. Nothing is written.
  await page
    .getByRole('navigation', { name: 'Secciones de Estructura' })
    .getByRole('link', { name: 'Rutas' })
    .click();
  await expect(page.getByRole('heading', { level: 2, name: 'Rutas' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/configuracion/estructura/rutas');
  await expect(
    page
      .getByRole('heading', { name: 'Aún no hay rutas' })
      .or(page.getByRole('article', { name: /^Vacaciones · / }).first()),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-rutas');
  await page.getByRole('searchbox', { name: 'Buscar a la persona' }).fill(employeeNumber);
  await page
    .getByRole('group', { name: 'Persona' })
    .getByRole('radio', { name: worker, exact: true })
    .check();
  await page.getByRole('combobox', { name: /^Tipo de solicitud/ }).selectOption('Vacation');
  await page.getByRole('button', { name: 'Ver a quién llegaría' }).click();
  const simulated = page.getByRole('heading', { level: 4, name: `Vacaciones de ${worker}` });
  await expect(simulated).toBeFocused();
  // The section of the result holds "no route" or the levels; on a failure, the text it holds is the evidence (an alert or the error state).
  await expect(simulated.locator('xpath=..')).toContainText(
    /No hay una ruta vigente hoy para este tipo de solicitud y esta persona\.|Llegaría a: /,
  );
  await expectAccessible(page);
  await capture(page, 'admin-rutas-a-quien-llegaria');

  // 7. A worker with an e-mail, hired today, and their printed invitation (RF-ADM-008, BLK-F1-009 part 9c): chosen in the list by their whole number,
  // the page lists who and warns before issuing (new sheets replace the ones before), and the sheet carries the code, its QR and the number.
  const invited = { given: 'Invitada', family: word(7) };
  const invitedName = `${invited.given} ${invited.family}`;
  const invitedNumber = `E2E-I${letters(6)}`;
  await page.goto('/personas/nuevo');
  await page.getByLabel(/^Nombre o nombres/).fill(invited.given);
  await page.getByLabel(/^Primer apellido/).fill(invited.family);
  await page.getByLabel(/^Razón social/).selectOption({ label: employer });
  await page.getByLabel(/^Número de empleado/).fill(invitedNumber);
  await page.getByLabel(/^Centro de trabajo/).selectOption({ label: site });
  await page.getByLabel(/^Correo/).fill(`${invited.family.toLowerCase()}@example.com`);
  await page.getByRole('button', { name: 'Registrar trabajador' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Registraste a' })).toContainText(
    `Registraste a ${invitedName}.`,
  );
  await page.getByRole('searchbox', { name: 'Buscar' }).fill(invitedNumber);
  await page
    .getByRole('checkbox', { name: `Elegir a ${invitedName} para imprimir su invitación` })
    .check();
  await expect(page.getByText('1 trabajador elegido')).toBeVisible();
  await expectAccessible(page);
  await page.getByRole('button', { name: 'Imprimir invitaciones' }).click();
  await expect(page).toHaveURL(/\/personas\/invitaciones\/imprimir$/);
  await expect(page.getByRole('list', { name: 'Para quién' })).toHaveText(invitedName);
  await expectAccessible(page);
  await page.getByRole('button', { name: 'Generar las hojas' }).click();
  const sheet = page.getByRole('article', { name: `Invitación de ${invitedName}` });
  await expect(
    sheet.getByRole('img', { name: `Código QR de activación de ${invitedName}` }),
  ).toBeVisible();
  await expect(sheet.getByText(invitedNumber, { exact: true })).toBeVisible();
  await expect(sheet.getByText(/^Vence el /)).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-hojas-de-activacion');

  // The invitation just printed waits for its activation (RF-ADM-008 CA2, part 9i-1): with any day, it is listed with the days it has waited and can be
  // printed again from there.
  await page.goto('/personas/invitaciones');
  await expect(page.getByRole('heading', { level: 1, name: 'Invitaciones' })).toBeVisible();
  await Promise.all([
    page.waitForResponse(
      (response) =>
        response.request().method() === 'GET' &&
        new URL(response.url()).pathname.endsWith('/invitations'),
    ),
    page.getByLabel('Enviadas hace').selectOption({ label: 'Cualquier día' }),
  ]);
  // The list goes from the oldest invitation to the newest, 200 at a time, and only the rows in view are in the DOM (DataTable): in a local database
  // that keeps the invitations of earlier runs the new one is the last row of the last page, so every page is loaded and the table scrolled to its end.
  const invitations = page.getByRole('table', { name: 'Invitaciones de tu alcance' });
  await expect(invitations).toBeVisible();
  const more = page.getByRole('button', { name: 'Cargar más' });
  while (await more.isVisible()) {
    await more.click();
    await expect(more).not.toHaveAttribute('aria-busy', 'true');
  }
  // The package has no DOM types: the scroller is described by the two properties the function uses.
  await invitations
    .locator('xpath=..')
    .evaluate((scroller: { scrollTop: number; scrollHeight: number }) => {
      scroller.scrollTop = scroller.scrollHeight;
    });
  const waiting = invitations.getByRole('row', { name: new RegExp(invitedName) });
  // The whole cell: "10 días" or "30 días" would not do.
  await expect(waiting.getByRole('cell', { name: '0 días', exact: true })).toBeVisible();
  await expect(waiting).toContainText('Hoja impresa');
  await expect(
    waiting.getByRole('checkbox', {
      name: `Elegir a ${invitedName} para volver a imprimir su invitación`,
    }),
  ).toBeVisible();
  await expectAccessible(page);
  // And Personas says where their account stands (UX-077 "cuenta", part 9i-2).
  await page.goto('/personas');
  await page.getByRole('searchbox', { name: 'Buscar' }).fill(invitedNumber);
  await expect(page.getByRole('row', { name: new RegExp(invitedName) })).toContainText(
    'Invitación enviada',
  );

  // 8. A role over the whole organization for the account without roles (RF-ADM-011): the sign-in of step 1 is the recent authentication it asks for.
  await page.goto('/configuracion/roles');
  await expect(page.getByRole('heading', { level: 1, name: 'Roles y usuarios' })).toBeVisible();
  await page.getByRole('link', { name: 'Cuenta sin rol E2E' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Asignar un rol' })).toBeVisible();
  await page.getByLabel(/^Rol\b/).selectOption({ label: 'RH' });
  await page.getByLabel(/^Alcance/).selectOption({ label: 'Toda la organización' });
  await expectAccessible(page);
  await page.getByRole('button', { name: 'Asignar rol' }).click();
  await expect(page.getByRole('status').filter({ hasText: 'Asignaste' })).toHaveText(
    'Asignaste RH · Toda la organización a Cuenta sin rol E2E.',
  );
  await expectAccessible(page);
  await capture(page, 'admin-rol');

  // 9. The zones of the new work site (UX-092, RF-ADM-004; BLK-F1-010 part 10h-2), within the recent authentication of step 1 (10 min, 05 §8.3), and
  // TST-097: maps without third parties. From here every request of the page is intercepted, and one to a host other than the API fails the test: the
  // tiles, the style, the fonts and the icons of the map go to the own origin (ADR-022, D45). The attribution of OpenStreetMap is visible (ODbL).
  const own = new URL(apiUrl).origin;
  const foreign: string[] = [];
  await page.route('**/*', (route) => {
    const url = new URL(route.request().url());
    if (url.origin === own || !url.protocol.startsWith('http')) {
      return route.continue();
    }

    foreign.push(url.origin);
    return route.abort('blockedbyclient');
  });
  const mapRequests: string[] = [];
  const onRequest = (request: Request) => {
    const url = new URL(request.url());
    if (url.pathname.startsWith('/api/v1/map/')) {
      mapRequests.push(url.pathname);
    }
  };
  page.on('request', onRequest);
  await page.goto('/configuracion/centros');
  await page.getByRole('link', { name: `Zonas para registrar de ${site}` }).click();
  await expect(
    page.getByRole('heading', { level: 1, name: `Zonas para registrar de ${site}` }),
  ).toBeVisible();
  await expect(page.getByText('Aún no hay zonas en este centro')).toBeVisible();
  const zonesMap = page.getByRole('region', { name: `Mapa de las zonas activas de ${site}` });
  await expect(zonesMap.locator('canvas')).toBeVisible();
  await expect(zonesMap.getByRole('link', { name: '© OpenStreetMap contributors' })).toBeVisible();
  await zonesMap.getByRole('button', { name: 'Acercar' }).click();
  await zonesMap.getByRole('button', { name: 'Acercar' }).click();
  await expectAccessible(page);
  await capture(page, 'admin-zonas');

  // A circle of 150 m written with the keyboard, the editor without a map (WCAG 2.5.7): its map shows it, and saving it is the first version.
  await page.getByRole('link', { name: 'Nueva zona' }).click();
  await expect(
    page.getByRole('heading', { level: 1, name: `Nueva zona de ${site}` }),
  ).toBeVisible();
  await page.getByLabel(/^Nombre/).fill('Edificio');
  await page.getByRole('radio', { name: 'Círculo' }).check();
  await page.getByLabel(/^Latitud del centro/).fill('19.432608');
  await page.getByLabel(/^Longitud del centro/).fill('-99.133208');
  await page
    .getByLabel(/^Radio en metros/)
    .first()
    .fill('150');
  await page.getByRole('button', { name: 'Ver en el mapa' }).click();
  await expect(
    page.getByRole('region', { name: 'Mapa para dibujar la zona' }).locator('canvas'),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-zona-nueva');
  await page.getByRole('button', { name: 'Guardar' }).click();
  await expect(page.getByText('Se agregó la zona Edificio.')).toBeVisible();
  const zones = page.getByRole('table', { name: 'Zonas del centro de trabajo' });
  await expect(zones.getByRole('row', { name: /Edificio/ })).toContainText('Círculo de 150 m');
  await expectAccessible(page);

  // «Simular registro aquí» at a point 60 m to the north of the center, with the accuracy of a phone outdoors: inside the zone; nothing is saved.
  await page.getByRole('button', { name: 'Simular registro aquí' }).click();
  const simulation = page.getByRole('region', { name: 'Simular un registro' });
  await simulation.getByLabel(/^Latitud/).fill('19.433148');
  await simulation.getByLabel(/^Longitud/).fill('-99.133208');
  await simulation.getByLabel(/^Precisión en metros/).fill('15');
  await simulation.getByRole('button', { name: 'Simular' }).click();
  await expect(simulation.getByText('Dentro de la zona Edificio.')).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-zona-simular');

  // TST-097: the map asked the API for its style resources, and no request left the own origin.
  expect(mapRequests.length, 'el mapa pidió sus recursos a la API').toBeGreaterThan(0);
  expect(foreign, 'solicitudes a hosts ajenos').toEqual([]);
  page.off('request', onRequest);
  await page.unroute('**/*');

  // 10. The sign-out (SEC-044: with X-CSRF) and the provider's, then a second sign-in: the password and then the code of the app, never the one that
  // enrolled it (SEC-027), with axe on the second step (TST-111).
  const logout = await call(page, 'POST', '/api/v1/bff/logout', { 'X-CSRF': '1' });
  expect(logout.status).toBe(200);
  const { endSessionUrl } = JSON.parse(logout.body) as { endSessionUrl: string | null };
  expect(endSessionUrl).toMatch(new RegExp(`^${escape(identityUrl)}/`));
  await page.goto(endSessionUrl ?? '');
  await page.getByRole('button', { name: 'Cerrar sesión' }).click();
  // The end of the session comes back to the start page of the web, whose shell sends whoever has no session to the sign-in: wait until it lands there,
  // or that navigation could replace the next one.
  await page.waitForURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await page.goto(loginPath);
  await expect(page).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await signInWithPassword(page, email, password);
  await expect(page.getByRole('heading', { name: 'Verificación en dos pasos' })).toBeVisible();
  await expectAccessible(page);
  const now = stepOf(Date.now());
  const code = totp(app.key, now) === app.code ? totp(app.key, now + 1) : totp(app.key, now);
  await page.getByLabel('Código de verificación').fill(code);
  await page.getByRole('button', { name: 'Verificar' }).click();
  await expect(page).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  const again = await readSession(page);
  expect(again.tenantId).toBe(tenant);
  expect(again.methods).toEqual(expect.arrayContaining(['pwd', 'otp', 'mfa']));

  // 11. The export for the authority (UX-075; BLK-F1-029 part 29j-1), within the recent authentication of the second sign-in (05 §8.3): the four steps
  // with axe and their captures, for the employer, the work site and the worker of this run, from the first of this month to today in Mexico City (the
  // employer operates at the work site from today), with the own format of the seed (JORNADA-PROPIA v1). The request is only queued: Jornada.Worker
  // runs in this job (TST-026), but without the container of the exports (`Exports:ContainerUri`) it generates none and they wait in the queue
  // (ReportingModule.AddReportingWorker); the tenant is new on every run of CI, so its limit of exports in progress is never reached.
  const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Mexico_City' }).format(
    new Date(),
  );
  await page.goto('/autoridad');
  await expect(page.getByRole('heading', { level: 2, name: 'Paso 1 de 4: Alcance' })).toBeVisible();
  await page.getByLabel(/^Razón social/).selectOption({ label: employer });
  await page.getByRole('checkbox', { name: site }).check();
  await page.getByRole('searchbox', { name: 'Buscar trabajador' }).fill(manager.family);
  await page.getByRole('button', { name: new RegExp(`^Agregar a ${managerName}`) }).click();
  await expect(page.getByText(/^Elegidos: 1$/)).toBeVisible();
  await page.getByLabel(/^Fecha inicial/).fill(`${today.slice(0, 8)}01`);
  await page.getByLabel(/^Fecha final/).fill(today);
  await expectAccessible(page);
  await capture(page, 'admin-autoridad-alcance');
  await page.getByRole('button', { name: 'Siguiente' }).click();
  await expect(
    page.getByRole('heading', { level: 2, name: 'Paso 2 de 4: Contenido' }),
  ).toBeFocused();
  await page.getByRole('switch', { name: 'Incluir coordenadas exactas' }).check();
  await page
    .getByLabel(/^Por qué las incluyes/)
    .fill('Prueba E2E: el juzgado pide dónde se marcó.');
  await expectAccessible(page);
  await capture(page, 'admin-autoridad-contenido');
  await page.getByRole('button', { name: 'Siguiente' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Paso 3 de 4: Motivo' })).toBeFocused();
  await page.getByRole('radio', { name: 'Inspección' }).check();
  await page.getByLabel(/^Referencia/).fill(`E2E-${run}`);
  await expectAccessible(page);
  await capture(page, 'admin-autoridad-motivo');
  await page.getByRole('button', { name: 'Siguiente' }).click();
  await expect(page.getByRole('heading', { level: 2, name: 'Paso 4 de 4: Resumen' })).toBeFocused();
  const scope = page.getByRole('region', { name: 'Alcance' });
  await expect(scope).toContainText(employer);
  await expect(scope).toContainText(site);
  await expect(scope).toContainText(managerName);
  await expect(page.getByRole('region', { name: 'Motivo' })).toContainText(`E2E-${run}`);
  await expectAccessible(page);
  await capture(page, 'admin-autoridad-resumen');
  await page.getByRole('button', { name: 'Generar exportación' }).click();
  await expect(
    page.getByRole('heading', { level: 2, name: 'Pedimos tu exportación' }),
  ).toBeFocused();
  const done = page.getByRole('status').filter({ hasText: 'Pedimos tu exportación' });
  await expect(done).toContainText('Te avisaremos cuando esté lista; puedes cerrar esta ventana.');
  await expect(done).toContainText('En cola');
  await expect(done.locator('dd').first()).toHaveText(
    /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/,
  );
  // Nothing of the request in the address of the page: no name, no reference, no justification.
  expect(new URL(page.url()).search).toBe('');
  await expectAccessible(page);
  await capture(page, 'admin-autoridad-pedida');
  const folio = (await done.locator('dd').first().textContent()) ?? '';

  // 12. The downloads center (UX-113; BLK-F1-029 part 29j-2), from the confirmation: the page of the export by its id only, still in the queue (without
  // the container of the exports nothing generates it) and without files yet, and the list with the export of this run, its requester and its folio,
  // both with axe and their captures.
  await done.getByRole('link', { name: 'Seguirla en el centro de descargas' }).click();
  await expect(page).toHaveURL(new RegExp(`/reportes/descargas/${escape(folio)}$`));
  await expect(
    page.getByRole('heading', { level: 1, name: 'Exportación para la autoridad' }),
  ).toBeVisible();
  await expect(page.getByText(folio, { exact: true })).toBeVisible();
  await expect(page.getByText('En cola').first()).toBeVisible();
  await expect(page.getByText(`E2E-${run}`)).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-descargas-detalle');
  await page.getByRole('link', { name: 'Volver al centro de descargas' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Centro de descargas' })).toBeVisible();
  const row = page
    .getByRole('table', { name: 'Exportaciones, de la más reciente a la más antigua' })
    .getByRole('row')
    .filter({ hasText: folio });
  await expect(row).toContainText('Exportación para la autoridad');
  await expect(row).toContainText('Tú');
  await expect(row).toContainText('En cola');
  await expect(
    row.getByRole('button', { name: /^Cancelar la exportación pedida el/ }),
  ).toBeVisible();
  expect(new URL(page.url()).search).toBe('');
  await expectAccessible(page);
  await capture(page, 'admin-descargas');

  // 13. The audit log (UX-076; BLK-F1-029 part 29k), from the menu: the tab "Acciones" filtered by the export of this run (its kind and its folio, in
  // the state of the page and never in its address) shows who asked for it and why, its detail keeps the reference only as protected (the API never
  // sends it in clear, PRV-035), the CSV of the rows loaded downloads under the day of Mexico City without it, and the tab "Exportaciones" shows the
  // export with its actions in the log; both tabs with axe and their captures.
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Bitácora' })
    .click();
  await expect(page).toHaveURL(/\/autoridad\/bitacora$/);
  await expect(
    page.getByRole('heading', { level: 1, name: 'Bitácora de auditoría y de exportaciones' }),
  ).toBeVisible();
  await page.getByLabel('Tipo de entidad').selectOption({ label: 'Exportación' });
  await page.getByLabel(/^Id de la entidad/).fill(folio);
  await page.getByRole('button', { name: 'Aplicar filtros' }).click();
  const requested = page
    .getByRole('table', { name: 'Acciones de la bitácora, de la más reciente a la más antigua' })
    .getByRole('row')
    .filter({
      has: page.getByRole('button', { name: /^Ver el detalle de «Exportación pedida» del/ }),
    });
  await expect(requested).toHaveCount(1);
  await expect(requested).toContainText('Tú');
  await expect(requested).toContainText(folio);
  await expect(requested).toContainText('Inspección');
  await requested
    .getByRole('button', { name: /^Ver el detalle de «Exportación pedida» del/ })
    .click();
  const changes = page.getByRole('table', { name: 'Cambios de la acción, campo por campo' });
  await expect(changes.getByRole('row').filter({ hasText: 'Referencia' })).toContainText(
    'Cambió (dato protegido, no se muestra)',
  );
  await page.getByRole('button', { name: 'Ver JSON' }).click();
  await expect(
    page.getByRole('figure', { name: 'La acción como la guarda la bitácora, en JSON' }),
  ).toContainText('"action": "ExportRequested"');
  await expect(page.getByText(`E2E-${run}`)).toHaveCount(0);
  expect(new URL(page.url()).search).toBe('');
  await expectAccessible(page);
  await capture(page, 'admin-bitacora-acciones');
  const saving = page.waitForEvent('download');
  await page.getByRole('button', { name: 'Exportar CSV' }).click();
  const csv = await saving;
  expect(csv.suggestedFilename()).toMatch(/^bitacora-acciones-\d{4}-\d{2}-\d{2}\.csv$/);
  const rows = await readFile(await csv.path(), 'utf8');
  expect(rows).toContain(folio);
  expect(rows).not.toContain(`E2E-${run}`);
  await expect(page.getByText('Descargamos el CSV con 1 acción.')).toBeVisible();

  await page
    .getByRole('navigation', { name: 'Secciones de la bitácora' })
    .getByRole('link', { name: 'Exportaciones' })
    .click();
  await expect(page).toHaveURL(/\/autoridad\/bitacora\/exportaciones$/);
  const exported = page
    .getByRole('table', { name: 'Exportaciones, de la más reciente a la más antigua' })
    .getByRole('row')
    .filter({ hasText: folio });
  await expect(exported).toContainText('Tú');
  await expect(exported).toContainText('Inspección');
  await expect(exported).toContainText('En cola');
  await exported
    .getByRole('button', { name: /^Ver el detalle de la exportación pedida el/ })
    .click();
  await expect(
    page
      .getByRole('table', { name: 'Acciones de la bitácora sobre esta exportación' })
      .getByRole('row')
      .filter({ hasText: 'Exportación pedida' }),
  ).toContainText('Tú');
  expect(new URL(page.url()).search).toBe('');
  await expectAccessible(page);
  await capture(page, 'admin-bitacora-exportaciones');

  // 14. The start page (UX-070 basic; BLK-F1-032 part 32g-1, S19), from the menu: the administrator holds Organization.View, so "Inicio" is the board of
  // HR, which asks for the board of today and for REP-019 of the month in progress (nothing of a person in either address). Jornada.Worker projects the
  // daily facts, but nobody of the tenant of a run of CI has punched when this file runs (web-jornada and web-sign-in run later), so it sees the way to
  // the assistant; a local database used before may already show the rows. With axe and its capture.
  const board = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/dashboards/today',
  );
  const quality = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/reports/record-quality',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Inicio' })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: 'Inicio' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/');
  expect((await board).status()).toBe(200);
  const report = await quality;
  expect(report.status()).toBe(200);
  expect([...new URL(report.url()).searchParams.keys()].sort()).toEqual(['from', 'to']);
  await expect(
    page
      .getByRole('heading', { level: 2, name: 'Aún no hay registros' })
      .or(page.getByRole('region', { name: 'Defendibilidad del registro' })),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-inicio');

  // 15. "Mi equipo hoy" (UX-050; BLK-F1-032 part 32g-2), from the menu: the administrator reads the team of the whole organization (Team.View), so the
  // entry sits next to "Inicio". The list of today goes without any choice and with nothing of a person in its address; nobody has punched yet when this
  // file runs, so a run in CI sees the empty state, and a local database used before may already show the counters. With axe and its
  // capture. Then "Exportar lista (CSV)" (Team.Export, x-reauth): within the recent authentication of the second sign-in the CSV of the API downloads
  // whole, BOM included, under the name the API gives it; past it, the 401 ReauthenticationRequired (its code and its challenge, not any 401) offers
  // to confirm the identity and nothing is saved. Both depend only on the minutes the run took since step 10; the one that ran stays as an annotation.
  const list = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/team/today',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Mi equipo hoy' })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: 'Mi equipo hoy' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/equipo');
  const team = await list;
  expect(team.status()).toBe(200);
  expect(new URL(team.url()).search).toBe('');
  await expect(
    page
      .getByRole('heading', { level: 2, name: 'Hoy no hay nadie programado en tu equipo.' })
      .or(page.getByRole('list', { name: 'Contadores' })),
  ).toBeVisible();
  await expect(page.getByText(/Falta/)).toHaveCount(0);
  await expectAccessible(page);
  await capture(page, 'admin-equipo-hoy');

  const teamExport = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/team/today/export',
  );
  const downloading = page.waitForEvent('download', { timeout: 30_000 }).catch(() => null);
  await page.getByRole('button', { name: 'Exportar lista (CSV)' }).click();
  const teamCsv = await teamExport;
  expect(new URL(teamCsv.url()).search).toBe('');
  if (teamCsv.status() === 200) {
    const download = await downloading;
    expect(download, 'el CSV de la lista se descargó').not.toBeNull();
    expect(download?.suggestedFilename()).toMatch(/^REP-003_\d{4}-\d{2}-\d{2}\.csv$/);
    const content = await readFile((await download?.path()) ?? '', 'utf8');
    expect(content.startsWith('\uFEFF')).toBe(true);
    expect(content).toContain('Id del trabajador');
    await expect(
      page.getByRole('status').filter({ hasText: /^Descargamos REP-003_/ }),
    ).toBeVisible();
  } else {
    expect(teamCsv.status()).toBe(401);
    expect(teamCsv.headers()['www-authenticate'] ?? '').toContain(
      'insufficient_user_authentication',
    );
    expect((await teamCsv.json()) as { code?: unknown }).toMatchObject({
      code: 'ReauthenticationRequired',
    });
    await expect(
      page.getByRole('heading', { name: 'Confirma tu identidad para exportar' }),
    ).toBeVisible();
    await expect(page.getByRole('button', { name: 'Confirmar mi identidad' })).toBeVisible();
    expect(await downloading, 'no se guardó ningún archivo').toBeNull();
  }
  test.info().annotations.push({
    type: 'exportación de Mi equipo hoy',
    description: teamCsv.status() === 200 ? 'se descargó' : 'pidió confirmar la identidad',
  });

  // 16. "Reportes" (UX-111 básicos; BLK-F1-032 part 32g-3), from the menu: attendance of the month in progress up to today, with nothing in the address
  // of the page and only the dates and the size of the page in the one of the API; nobody has punched yet when this file runs, so a run in CI sees the
  // empty state, and a local database used before may already show the table. With axe and its capture. Then "Calidad y defendibilidad del
  // registro", which the address carries as a code (`?reporte=calidad`), and "Exportar CSV" (Report.Export, x-reauth) as in step 15: within the recent
  // authentication of the second sign-in the CSV of the API downloads whole, BOM included, under the name the API gives it; past it, the 401
  // ReauthenticationRequired offers to confirm the identity and nothing is saved.
  const attendance = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/reports/attendance',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Reportes', exact: true })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: 'Reportes' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/reportes');
  expect(new URL(page.url()).search).toBe('');
  const attendanceRead = await attendance;
  expect(attendanceRead.status()).toBe(200);
  expect([...new URL(attendanceRead.url()).searchParams.keys()].sort()).toEqual([
    'from',
    'limit',
    'to',
  ]);
  await expect(
    page
      .getByRole('heading', { level: 2, name: 'No hay datos para este periodo y estos filtros.' })
      .or(page.getByRole('table', { name: /^Asistencia, del / })),
  ).toBeVisible();
  await expect(page.getByText(/Falta/)).toHaveCount(0);
  await expectAccessible(page);
  await capture(page, 'admin-reportes');

  const qualityRead = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/reports/record-quality',
  );
  await page.getByRole('combobox', { name: 'Reporte' }).selectOption('record-quality');
  expect((await qualityRead).status()).toBe(200);
  await expect(page).toHaveURL(/\/reportes\?reporte=calidad$/);
  await expect(
    page.getByRole('heading', {
      level: 2,
      name: 'Calidad y defendibilidad del registro',
      exact: true,
    }),
  ).toBeVisible();

  const reportExport = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/reports/record-quality/export',
  );
  const reportDownloading = page.waitForEvent('download', { timeout: 30_000 }).catch(() => null);
  await page.getByRole('button', { name: 'Exportar CSV' }).click();
  const reportCsv = await reportExport;
  expect([...new URL(reportCsv.url()).searchParams.keys()].sort()).toEqual(['from', 'to']);
  if (reportCsv.status() === 200) {
    const download = await reportDownloading;
    expect(download, 'el CSV del reporte se descargó').not.toBeNull();
    expect(download?.suggestedFilename()).toMatch(
      /^REP-019_\d{4}-\d{2}-\d{2}_\d{4}-\d{2}-\d{2}\.csv$/,
    );
    const content = await readFile((await download?.path()) ?? '', 'utf8');
    expect(content.startsWith('\uFEFF')).toBe(true);
    expect(content).toContain('Total');
    await expect(
      page.getByRole('status').filter({ hasText: /^Descargamos REP-019_/ }),
    ).toBeVisible();
  } else {
    expect(reportCsv.status()).toBe(401);
    expect(reportCsv.headers()['www-authenticate'] ?? '').toContain(
      'insufficient_user_authentication',
    );
    expect((await reportCsv.json()) as { code?: unknown }).toMatchObject({
      code: 'ReauthenticationRequired',
    });
    await expect(
      page.getByRole('heading', { name: 'Confirma tu identidad para exportar' }),
    ).toBeVisible();
    await expect(page.getByRole('button', { name: 'Confirmar mi identidad' })).toBeVisible();
    expect(await reportDownloading, 'no se guardó ningún archivo').toBeNull();
  }
  test.info().annotations.push({
    type: 'exportación de REP-019',
    description: reportCsv.status() === 200 ? 'se descargó' : 'pidió confirmar la identidad',
  });

  // 17. "Retención por litigio" (UX-099; BLK-F1-033 part 33j-3), from the settings: "Privacidad" opens its tab, with the holds of earlier runs of a
  // local database or none, with axe and its capture. "Nuevo congelamiento" (LegalHold.Manage, x-reauth): within the recent authentication of the
  // second sign-in (10 minutes, 05 §8.3), a hold on the employer of this run for two categories, with its case and its reason; the list shows it
  // active, placed by "Tú", and "Levantar" (Retention.Manage, x-reauth, If-Match) releases it with a reason, and it stays in the list as released.
  // Nothing of the hold in the address of the page. Each screen with axe and its capture. Past the window, the form asks to confirm the identity and
  // nothing is placed, as in steps 15 and 16; the one that ran stays as an annotation.
  await page.goto('/configuracion');
  await page
    .getByRole('navigation', { name: 'Pantallas de configuración' })
    .getByRole('link', { name: /^Privacidad/ })
    .click();
  await expect(page).toHaveURL(/\/configuracion\/privacidad\/retencion-por-litigio$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Privacidad' })).toBeVisible();
  await expect(
    page.getByRole('heading', { level: 2, name: 'Retención por litigio' }),
  ).toBeVisible();
  await expect(
    page.getByRole('heading', { level: 2, name: 'Todavía no hay congelamientos' }).or(
      page.getByRole('table', {
        name: 'Congelamientos por litigio, del más reciente al más antiguo',
      }),
    ),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-retencion-litigio');

  await page.getByRole('link', { name: 'Nuevo congelamiento' }).first().click();
  await expect(page).toHaveURL(/\/configuracion\/privacidad\/retencion-por-litigio\/nuevo$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Nuevo congelamiento' })).toBeVisible();
  const caseReference = page.getByLabel(/^Expediente/);
  await expect(
    caseReference.or(page.getByRole('heading', { name: 'Confirma tu identidad' })),
  ).toBeVisible();
  const holdCase = `E2E-JL-${run}`;
  const placing = await caseReference.isVisible();
  if (placing) {
    await page.getByLabel(/^Alcance/).selectOption({ label: 'Una razón social' });
    await page.getByLabel(/^Razón social/).selectOption({ label: employer });
    await page.getByRole('checkbox', { name: /^Registros de jornada/ }).check();
    await page.getByRole('checkbox', { name: /^Ubicación de los registros/ }).check();
    await caseReference.fill(holdCase);
    await page.getByLabel(/^Motivo/).fill('Prueba E2E: demanda laboral ficticia.');
    await expectAccessible(page);
    await capture(page, 'admin-retencion-litigio-nuevo');
    const placed = page.waitForResponse(
      (response) =>
        new URL(response.url()).pathname === '/api/v1/legal-holds' &&
        response.request().method() === 'POST',
    );
    await page.getByRole('button', { name: 'Colocar congelamiento' }).click();
    expect((await placed).status()).toBe(201);
    await expect(page).toHaveURL(/\/configuracion\/privacidad\/retencion-por-litigio$/);
    await expect(
      page
        .getByRole('status')
        .filter({ hasText: `Colocaste el congelamiento del expediente ${holdCase}.` }),
    ).toBeVisible();
    const holds = page.getByRole('table', {
      name: 'Congelamientos por litigio, del más reciente al más antiguo',
    });
    const held = holds.getByRole('row').filter({ hasText: holdCase });
    await expect(held).toContainText('Razón social');
    await expect(held).toContainText(employer);
    await expect(held).toContainText('Activo');
    await expect(held).toContainText('Tú');
    await held.click();
    const detail = page.getByRole('region', { name: `Congelamiento del expediente ${holdCase}` });
    await expect(detail).toContainText('Registros de jornada');
    await expect(detail).toContainText('Ubicación de los registros');
    await detail.getByRole('button', { name: 'Levantar' }).click();
    const releasing = page.getByRole('region', {
      name: `Levantar el congelamiento del expediente ${holdCase}`,
    });
    await releasing.getByLabel(/^Motivo del levantamiento/).fill('Prueba E2E: sentencia firme.');
    await expectAccessible(page);
    await capture(page, 'admin-retencion-litigio-levantar');
    const released = page.waitForResponse((response) =>
      new URL(response.url()).pathname.endsWith('/release'),
    );
    await releasing.getByRole('button', { name: 'Levantar congelamiento' }).click();
    const release = await released;
    expect(release.status()).toBe(200);
    expect(release.request().headers()['if-match'] ?? '').not.toBe('');
    await expect(
      page
        .getByRole('status')
        .filter({ hasText: `Levantaste el congelamiento del expediente ${holdCase}.` }),
    ).toBeVisible();
    await expect(held).toContainText('Levantado');
    expect(new URL(page.url()).search).toBe('');
    await expectAccessible(page);
    await capture(page, 'admin-retencion-litigio-levantado');
  } else {
    await expect(page.getByRole('button', { name: 'Confirmar mi identidad' })).toBeVisible();
    await expect(page.getByLabel(/^Expediente/)).toHaveCount(0);
    await expectAccessible(page);
    await capture(page, 'admin-retencion-litigio-nuevo');
  }
  test.info().annotations.push({
    type: 'retención por litigio',
    description: placing ? 'se colocó y se levantó' : 'pidió confirmar la identidad',
  });

  // 18. "Correcciones y disputas" (UX-072; BLK-F1-022 parts 22c, 22d and 22e-1), from the menu: five tabs, each with its counter. The only correction of
  // a run is the one of TST-026 (web-jornada.spec.ts), later, so a run in CI sees the empty state of the tab "En disputa" (RF-COR-005), and a local
  // database used before may already show the table. Then "Nueva corrección": the worker of the seed, found by its whole number, and the day of
  // yesterday lead to the sheet "Proponer corrección" of UX-055 (F-10) over that day. The worker of the seed is new and has not punched yet
  // (web-sign-in.spec.ts runs later), so it has no calculated workday: the API answers 404 and the sheet says so and offers nothing to propose; so do its
  // day and its week of UX-055. Last, a correction that does not exist. Only ids and dates in the addresses (SEC-047). Each screen with axe and its
  // capture, the list and the week at 360 px and 1280 px. These screens with content are in TST-026 (web-jornada.spec.ts, part 22e-2).
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Correcciones y disputas' })
    .click();
  await expect(
    page.getByRole('heading', { level: 1, name: 'Correcciones y disputas' }),
  ).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/asistencia/correcciones');
  const correctionTabs = page.getByRole('navigation', { name: 'Pestañas de correcciones' });
  await expect(correctionTabs.getByRole('link')).toHaveCount(5);
  const disputedTab = correctionTabs.getByRole('link', { name: /^En disputa / });
  await disputedTab.click();
  await expect(disputedTab).toHaveAttribute('aria-current', 'page');
  const disputes = page
    .getByRole('heading', { level: 2, name: 'No hay disputas.' })
    .or(page.getByRole('table', { name: /^Correcciones: En disputa,/ }));
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await page.reload();
    await expect(disputes).toBeVisible();
    await expectAccessible(page);
    await capture(page, `admin-correcciones-en-disputa-${String(width)}`);
  }

  await page.getByRole('link', { name: 'Nueva corrección' }).click();
  await expect(page).toHaveURL(/\/asistencia\/correcciones\/nueva$/);
  await expect(page.getByRole('heading', { level: 1, name: 'Nueva corrección' })).toBeVisible();
  await page.getByRole('searchbox', { name: 'Buscar trabajador' }).fill(employeeNumber);
  await page
    .getByRole('group', { name: 'Trabajadores encontrados' })
    .getByRole('radio', { name: worker, exact: true })
    .check();
  const day = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Mexico_City' }).format(
    Date.now() - 86_400_000,
  );
  await page.getByLabel(/^Jornada/).fill(day);
  await expectAccessible(page);
  await capture(page, 'admin-nueva-correccion');
  await page.getByRole('button', { name: 'Continuar' }).click();
  await expect(page).toHaveURL(new RegExp(`/personas/[0-9a-f-]{36}/jornada/${day}/proponer$`));
  const employeeId = new URL(page.url()).pathname.split('/')[2] ?? '';
  await expect(
    page.getByRole('heading', { level: 1, name: /^Proponer corrección · / }),
  ).toBeVisible();
  const outOfReach = page.getByRole('heading', {
    level: 2,
    name: 'No encontrada o fuera de tu alcance.',
  });
  await expect(outOfReach).toBeVisible();
  await expect(page.getByRole('button', { name: 'Enviar propuesta' })).toHaveCount(0);
  await expectAccessible(page);
  await capture(page, 'admin-proponer-sin-jornada');

  await page.getByRole('link', { name: 'Volver a la jornada' }).click();
  await expect(page).toHaveURL(new RegExp(`/personas/${employeeId}/jornada/${day}$`));
  await expect(page.getByRole('heading', { level: 1, name: /^Jornada del / })).toBeVisible();
  await expect(outOfReach).toBeVisible();
  await expect(page.getByRole('link', { name: 'Proponer corrección' })).toHaveCount(0);
  await expectAccessible(page);
  await capture(page, 'admin-jornada-dia-sin-jornada');

  await page.getByRole('link', { name: 'Ver la semana' }).click();
  await expect(page).toHaveURL(new RegExp(`/personas/${employeeId}/jornada\\?semana=${day}$`));
  await expect(
    page.getByRole('heading', { level: 1, name: 'Jornada de un trabajador' }),
  ).toBeVisible();
  const emptyWeek = page.getByRole('heading', {
    level: 2,
    name: 'No hay jornadas calculadas en esta semana.',
  });
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await page.reload();
    await expect(emptyWeek).toBeVisible();
    await expectAccessible(page);
    await capture(page, `admin-jornada-semana-${String(width)}`);
  }

  await page.goto(`/asistencia/correcciones/${randomUUID()}`);
  await expect(
    page.getByRole('heading', { level: 2, name: 'No encontrada o fuera de tu alcance' }),
  ).toBeVisible();
  await expectAccessible(page);
  await capture(page, 'admin-correccion-no-encontrada');

  // 19. "Aprobaciones" (UX-051; BLK-F2-004 part 4f-1), from the menu: the administrator decides approvals over the whole organization (Approval.Decide),
  // so the entry is there. Nothing of this file asks for an approval, so a run in CI sees "Todo al día", and a database used before may show cards. With
  // axe and its capture at both widths. Deciding is covered by the tests of the page: this run leaves the inbox as it found it.
  const inbox = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/approvals/inbox',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Aprobaciones' })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: 'Aprobaciones' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/aprobaciones');
  expect((await inbox).status()).toBe(200);
  const inboxShown = page
    .getByRole('heading', { level: 2, name: 'Todo al día' })
    .or(page.getByRole('group', { name: 'Filtrar por tipo' }));
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await expect(inboxShown).toBeVisible();
    await expectAccessible(page);
    await capture(page, `admin-aprobaciones-${String(width)}`);
  }

  // 20. "Resúmenes semanales" (the conformity view for HR, no UX id yet, PA-028-60; BLK-F1-028 part 28g-2a), from the menu: the administrator reads the conformity of the whole organization
  // (Timesheet.View), opening on the last week that ended. A run in CI may find no summary issued for it yet, and a database used before may show its
  // counters and workers: the empty state or the table. Read-only, with axe and its capture at both widths.
  const progress = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/timesheets',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Resúmenes semanales' })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: 'Resúmenes semanales' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/asistencia/resumenes-semanales');
  const progressResponse = await progress;
  expect(progressResponse.status()).toBe(200);
  // The answer says which of the two states the page must show: the empty state with no summary issued, the table otherwise.
  const { counts } = (await progressResponse.json()) as { counts: { issued: number | string } };
  const progressShown =
    Number(counts.issued) === 0
      ? page.getByRole('heading', {
          level: 2,
          name: /^No encontramos resúmenes a tu alcance para la semana que empieza el /,
        })
      : page.getByRole('table', { name: /^Resúmenes de la semana del / });
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await expect(progressShown).toBeVisible();
    await expectAccessible(page);
    await capture(page, `admin-resumenes-semanales-${String(width)}`);
  }

  // 21. "Casos de objeción" (the inbox of the cases for HR, no UX id yet, PA-028-52; BLK-F1-028 part 28g-2b-2), from the menu: the administrator reads
  // the cases still waiting; the page shows the empty state or the table, accessible at 360 and 1280 px.
  const cases = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/timesheet-objection-cases',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Casos de objeción' })
    .click();
  await expect(page.getByRole('heading', { level: 1, name: 'Casos de objeción' })).toBeVisible();
  expect(new URL(page.url()).pathname).toBe('/asistencia/casos-objecion');
  const casesResponse = await cases;
  expect(casesResponse.status()).toBe(200);
  const { items } = (await casesResponse.json()) as { items: unknown[] };
  const casesShown =
    items.length === 0
      ? page.getByRole('heading', { level: 2, name: 'No hay casos pendientes a tu alcance.' })
      : page.getByRole('table', { name: 'Pendientes' });
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await expect(casesShown).toBeVisible();
    await expectAccessible(page);
    await capture(page, `admin-casos-objecion-${String(width)}`);
  }
});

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

/** The session of the BFF, read as the SPA reads it: same origin, with the cookie (SameSite=Strict). */
async function readSession(page: Page): Promise<Session> {
  const response = await page.evaluate(async (path) => {
    const answer = await fetch(path, { credentials: 'same-origin' });
    return { status: answer.status, body: await answer.text() };
  }, sessionPath);
  expect(response.status).toBe(200);
  return JSON.parse(response.body) as Session;
}

/** The fiscal address of the forms of employer and work site (06: AddressJson), in Mexico City. */
async function fillAddress(page: Page): Promise<void> {
  await page.getByLabel(/^Calle/).fill('Av. Insurgentes Sur');
  await page.getByLabel(/^Número exterior/).fill('1000');
  await page.getByLabel(/^Colonia/).fill('Del Valle');
  await page.getByLabel(/^Código postal/).fill('03100');
  await page.getByLabel(/^Municipio o alcaldía/).fill('Benito Juárez');
  await page.getByLabel(/^Entidad federativa/).selectOption({ label: 'Ciudad de México' });
}

/** The capture of the page for the PR (CI uploads test-results/screenshots). */
async function capture(page: Page, name: string): Promise<void> {
  await page.screenshot({ path: `test-results/screenshots/${name}.png`, fullPage: true });
}

/** Capital letters at random. */
function letters(count: number): string {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ';
  return Array.from({ length: count }, () => alphabet.charAt(Math.floor(Math.random() * 26))).join(
    '',
  );
}

/** A word at random, capitalized ("Kxqpzr"). */
function word(count: number): string {
  const text = letters(count);
  return text.charAt(0) + text.slice(1).toLowerCase();
}

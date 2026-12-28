import { randomUUID } from 'node:crypto';
import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectAccessible } from '../support/axe';
import { enrolAuthenticator, escape, required, signInWithPassword } from '../support/identity';
import { stepOf, totp } from '../support/totp';
import { identityUrl } from '../support/urls';

/**
 * BLK-F1-022 parts 22e-1 and 22e-2: the screens of the worker of 22b and 22d and of HR of 22c and 22d in the web, with axe (TST-111) at 360 px and
 * 1280 px, each leaving its capture for the PR (test data, no real person).
 * The first test reads the worker of the seed when it has nothing to show: no calculated workday and no correction (it is new on every run and has
 * not punched yet: web-sign-in.spec.ts runs after this one), so "Mi historial" (UX-020) shows its empty month, the day of yesterday (UX-021) says that
 * it has no calculated workday, and a change that does not exist (UX-023, `/mi/correcciones/{id}`) says that it was not found; since BLK-F1-028 part
 * 28g-1 it also opens "Mi resumen semanal" (UX-024, `/mi/semana`) and a version that does not exist. It only reads: the three unread notifications of
 * web-notifications.spec.ts stay unread.
 * The second is TST-026 in the web (11 §3, CP-26; 22e-2), with the second worker of the seed and its HR, each in its own browser: the worker records its
 * entry, Jornada.Worker calculates its workday, HR proposes an earlier time (F-10), the worker does not accept it and says its own time (UX-023, the
 * counterproposal), HR rejects the counterproposal (from the page of its step, UX-052), applies its proposal without agreement (UX-072,
 * confirming its identity) and both see it "en disputa" (UX-021, UX-055, UX-072). On the way, both sessions end before an answer goes, to see "Tu sesión
 * terminó" and the texts kept and brought back (22e-1). Every fact goes by the API, as the browser sends it. The variant NoResponse is not here: the
 * deadline ends, at the soonest, with the day after the proposal, and the test does not move the clock.
 */
const email = required('E2E_EMAIL');
const password = required('E2E_PASSWORD');
const sessionPath = '/api/v1/bff/session';
const loginPath = `/api/v1/bff/login?returnUrl=${encodeURIComponent(sessionPath)}`;

test('pantallas de jornada, correcciones y resumen semanal del trabajador sin datos que mostrar: mi historial, el día sin jornada calculada, un cambio que no existe, sus resúmenes semanales y uno que no existe, con axe a 360 y 1280 px @TST-111', async ({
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

  // 5. "Mi resumen semanal" (UX-024, `/mi/semana`; BLK-F1-028 part 28g-1) from the menu: the versions of the weekly summary, asked for a page at a
  // time. A new worker of the seed may have none yet, or the one IssueTimesheetsJob issued for a week of its relation: the list or its empty state.
  const summaries = page.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/me/timesheets',
  );
  await page
    .getByRole('navigation', { name: 'Menú principal' })
    .getByRole('link', { name: 'Mi resumen semanal', exact: true })
    .click();
  await expect(page).toHaveURL(/\/mi\/semana$/);
  const summaryList = page.getByRole('heading', { level: 1, name: 'Mi resumen semanal' });
  await expect(summaryList).toBeVisible();
  expect((await summaries).status()).toBe(200);
  await everyWidth(page, 'mi-resumen-semanal', async () => {
    await expect(summaryList).toBeVisible();
    await expect(
      page
        .getByRole('heading', { level: 2, name: 'Todavía no tienes resúmenes semanales' })
        .or(page.getByRole('link', { name: /^Semana del / }).first()),
    ).toBeVisible();
  });

  // 6. A version that does not exist (UX-024, `/mi/semana/{id}`, only its id in the address): the 404 of the API, in words, with the way back; nothing
  // to answer (D14).
  await page.goto(`/mi/semana/${randomUUID()}`);
  const noSummary = page.getByRole('heading', { level: 2, name: 'No encontramos este resumen' });
  await expect(noSummary).toBeVisible();
  await expect(page.getByRole('button', { name: 'Sí, estoy de acuerdo' })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'No, quiero objetar' })).toHaveCount(0);
  await everyWidth(page, 'mi-resumen-semanal-no-encontrado', async () => {
    await expect(noSummary).toBeVisible();
  });
});

// TST-026 in the web (22e-2): the second worker of the seed, only for this test, and HR of its work site (HrGeneralist, without a second factor yet).
const disputeEmail = required('E2E_DISPUTE_EMAIL');
const disputePassword = required('E2E_DISPUTE_PASSWORD');
const disputeNumber = required('E2E_DISPUTE_EMPLOYEE_NUMBER');
const hrEmail = required('E2E_HR_EMAIL');
const hrPassword = required('E2E_HR_PASSWORD');
// The zone of the work site of the seed, where every time of the workday is read.
const zone = 'America/Mexico_City';
// Three texts that differ, so that each screen shows the one it should: the reason of the proposal, the justification of HR and the comment of the worker.
const reason =
  'La bitácora de la caseta registra su llegada una hora antes de la entrada que marcó en la web.';
const justification =
  'Se aplica con la bitácora firmada por el vigilante: el trabajador no presentó otro documento.';
const evidence = 'Bitácora de la caseta del día, hoja 2, firmada por el vigilante.';
const comment = 'Entré media hora antes de mi registro, no una hora antes.';
const decision = 'La bitácora de la caseta no registra su llegada a esa hora.';

test('TST-026 en la web: el trabajador marca, RH propone una corrección, el trabajador no la acepta, RH la aplica sin acuerdo y ambos la ven en disputa, con axe a 360 y 1280 px @TST-026 @TST-111', async ({
  browser,
}) => {
  // Two sign-ins, the enrolment of an app, the wait for the Worker and more than twenty screens with axe and their captures.
  test.setTimeout(300_000);
  const worker = await (
    await browser.newContext({
      // The rule of the worker reads the location at every punch (FreeLocation, as web-sign-in.spec.ts).
      geolocation: { latitude: 19.432608, longitude: -99.133208, accuracy: 20 },
      permissions: ['geolocation'],
    })
  ).newPage();
  const hr = await (await browser.newContext()).newPage();

  // 1. The worker of TST-026 signs in (only a worker: the password alone) and records its entry from "Mi jornada" (RF-MAR-016), through the API with the
  // time of the server (RN-007): a real punch, the only one of its day.
  await worker.goto(loginPath);
  await signInWithPassword(worker, disputeEmail, disputePassword);
  await expect(worker).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  await worker.goto('/');
  await expect(worker).toHaveURL(/\/mi$/);
  const panel = worker.getByRole('region', { name: 'Registrar mi jornada' });
  await expect(panel.getByText('Todavía no registras nada hoy.')).toBeVisible();
  // The proposal and the counterproposal are earlier than the entry and on its day, and differ from each other: in the first two minutes of the day
  // there is no room for both, so the test waits for 00:02 there (at most two minutes, a bounded poll).
  await expect
    .poll(() => minuteOfDay(Date.now()) >= 2, { timeout: 150_000, intervals: [5_000] })
    .toBe(true);
  await panel.getByRole('button', { name: /Registrar entrada/ }).click();
  await expect(panel.getByRole('status')).toHaveText(/^Listo: Entrada a las \d{2}:\d{2}\.$/);
  const punches = JSON.parse((await call(worker, 'GET', '/api/v1/me/punches')).body) as {
    items: { punchId: string; type: string; occurredAt: string; isEstimated: boolean }[];
  };
  expect(punches.items).toHaveLength(1);
  const entry = punches.items[0] ?? { punchId: '', type: '', occurredAt: '', isEstimated: true };
  expect(entry).toMatchObject({ type: 'ClockIn', isEstimated: false });
  const at = Date.parse(entry.occurredAt);
  const day = dateIn(at);
  const recorded = clockIn(at);
  // What HR proposes, the entry an hour earlier, and what the worker answers, halfway between: never before the start of its day nor after now (RN-160:
  // "hora propuesta ≤ ahora"), and never the same.
  const proposedMinute = Math.max(0, minuteOfDay(at) - 60);
  const proposed = clockOf(proposedMinute);
  const counter = clockOf(proposedMinute + Math.floor((minuteOfDay(at) - proposedMinute) / 2));

  // 2. Jornada.Worker calculates the workday of that day (05 §11.2: the outbox delivers the change of its inputs, the job of the queue recalc
  // calculates it); a bounded poll of the API waits for it, never a fixed sleep.
  await expect
    .poll(async () => (await call(worker, 'GET', `/api/v1/me/workdays/${day}`)).status, {
      message: 'Jornada.Worker calcula la jornada del registro',
      timeout: 90_000,
      intervals: [500, 1_000, 2_000],
    })
    .toBe(200);

  // 3. The day of the worker (UX-021, `/mi/historial/{fecha}`) with its WorkdayTimeline: the entry with the time of the server, never estimated.
  await worker.goto(`/mi/historial/${day}`);
  const timeline = worker.getByRole('list', { name: 'Registros del día' });
  await expect(timeline.getByRole('listitem').first()).toContainText(`Entrada`);
  await expect(timeline).toContainText(recorded);
  await expect(timeline).not.toContainText(`${recorded} (estimada)`);
  await everyWidth(worker, 'mi-dia-con-jornada', async () => {
    await expect(timeline).toContainText(recorded);
  });

  // 4. HR signs in and enrols its app (SEC-024), then "Correcciones y disputas" (UX-072) → "Nueva corrección" with the worker of TST-026, found by its
  // number, and the day of the punch (`/personas/{employeeId}/jornada/{fecha}/proponer`, F-10).
  await hr.goto(loginPath);
  await signInWithPassword(hr, hrEmail, hrPassword);
  const app = await enrolAuthenticator(hr);
  await expect(hr).toHaveURL(new RegExp(`${escape(sessionPath)}$`));
  await hr.goto('/asistencia/correcciones/nueva');
  await expect(hr.getByRole('heading', { level: 1, name: 'Nueva corrección' })).toBeVisible();
  await hr.getByRole('searchbox', { name: 'Buscar trabajador' }).fill(disputeNumber);
  await hr
    .getByRole('group', { name: 'Trabajadores encontrados' })
    .getByRole('radio', { name: `Persona Disputa E2E, número ${disputeNumber}`, exact: true })
    .check();
  await hr.getByLabel(/^Jornada/).fill(day);
  await hr.getByRole('button', { name: 'Continuar' }).click();
  await expect(hr).toHaveURL(new RegExp(`/personas/[0-9a-f-]{36}/jornada/${day}/proponer$`));
  const employeeId = new URL(hr.url()).pathname.split('/')[2] ?? '';

  // 5. The day of that worker for HR (UX-055) with its WorkdayTimeline and "Proponer corrección", and its week; each at 360 and 1280 px.
  await hr.getByRole('link', { name: 'Volver a la jornada' }).click();
  await expect(hr).toHaveURL(new RegExp(`/personas/${employeeId}/jornada/${day}$`));
  const hrTimeline = hr.getByRole('list', { name: 'Registros del día' });
  await everyWidth(hr, 'rh-jornada-dia', async () => {
    await expect(hrTimeline).toContainText(recorded);
    await expect(hr.getByRole('link', { name: 'Proponer corrección' })).toBeVisible();
  });
  await hr.getByRole('link', { name: 'Ver la semana' }).click();
  await everyWidth(hr, 'rh-jornada-semana', async () => {
    await expect(
      hr.getByRole('heading', { level: 1, name: 'Jornada de un trabajador' }),
    ).toBeVisible();
    await expect(hr.getByText(/^1 jornada calculada en esta semana\.$/)).toBeVisible();
  });

  // 6. "Proponer corrección" (F-10) filled: the time of the entry, an hour earlier. The sheet shows how the worker will read it, the proposed time always
  // "(estimada)" (RN-007, D50), and the sequence of the day with it in order (POST /corrections/simulate); with axe at 360 and 1280 px, then sent.
  await hr.goto(`/personas/${employeeId}/jornada/${day}`);
  await hr.getByRole('link', { name: 'Proponer corrección' }).click();
  await expect(
    hr.getByRole('heading', { level: 1, name: /^Proponer corrección · / }),
  ).toBeVisible();
  await hr.getByRole('radio', { name: 'Cambiar la hora' }).check();
  await hr.getByLabel(/^Registro/).selectOption({ index: 1 });
  await hr.getByLabel(/^Hora \(24 h, zona /).fill(proposed);
  await hr.getByLabel(/^Motivo/).selectOption({ label: 'Otro' });
  await hr.getByLabel(/^Explica el motivo/).fill(reason);
  const preview = hr.getByRole('region', { name: 'Así lo verá la persona' });
  await expect(preview).toContainText('RH propone un cambio en tu registro');
  await expect(preview).toContainText(`Registrado:Entrada ${recorded}`);
  await expect(preview).toContainText(`Propuesto:Entrada ${proposed} (estimada)`);
  await hr.getByRole('button', { name: 'Revisar la secuencia' }).click();
  await expect(hr.getByText('La secuencia de la jornada queda en orden.')).toBeVisible();
  await bothWidths(hr, 'rh-proponer-correccion');
  await hr.getByRole('button', { name: 'Enviar propuesta' }).click();
  await expect(hr.getByRole('status', { name: 'Resultado de la propuesta' })).toContainText(
    /^Propuesta enviada: espera la respuesta de la persona hasta el .+ \(zona America\/Mexico_City\)\./,
  );
  await hr.getByRole('link', { name: 'Ver la corrección' }).click();
  await expect(hr).toHaveURL(/\/asistencia\/correcciones\/[0-9a-f-]{36}$/);
  const correctionId = new URL(hr.url()).pathname.split('/')[3] ?? '';

  // 7. The detail of UX-072 while it waits for the worker: no action of HR yet.
  await everyWidth(hr, 'rh-correccion-esperando', async () => {
    await expect(
      hr.getByRole('heading', {
        level: 1,
        name: /^Corrección de Persona Disputa E2E, jornada del /,
      }),
    ).toBeVisible();
    await expect(hr.getByText('Esperando al trabajador').first()).toBeVisible();
    await expect(hr.getByRole('button', { name: 'Aplicar sin acuerdo' })).toHaveCount(0);
  });

  // 8. The worker receives N-07 (RF-COR-002 CA1), which Jornada.Worker writes from the outbox; the bell leads to the inbox and the notice to the change.
  await expect
    .poll(async () => titles(worker), {
      message: 'Jornada.Worker entrega N-07 al trabajador',
      timeout: 60_000,
      intervals: [500, 1_000, 2_000],
    })
    .toContain('Corrección por revisar');
  await worker.goto('/mi');
  await worker
    .getByRole('banner', { name: 'Tu cuenta' })
    .getByRole('link', { name: '1 notificación sin leer', exact: true })
    .click();
  await worker.getByRole('button', { name: /^Corrección por revisar/ }).click();
  await expect(worker).toHaveURL(new RegExp(`/mi/correcciones/${correctionId}$`));

  // 9. UX-023 waiting for the answer: who proposes it and when, what was recorded against what is proposed (the proposed time "(estimada)"), the time
  // left and both answers, the same size; at 360 and 1280 px.
  await everyWidth(worker, 'mi-correccion-por-responder', async () => {
    await expect(
      worker.getByRole('heading', { level: 1, name: 'RH propone un cambio en tu registro' }),
    ).toBeVisible();
    await expect(worker.getByText('Esperando tu respuesta')).toBeVisible();
    await expect(worker.getByRole('main')).toContainText(reason);
    await expect(worker.getByText(`Entrada ${proposed} (estimada)`)).toBeVisible();
    await expect(worker.getByText(/^Responde a más tardar el /)).toBeVisible();
    await expect(worker.getByRole('button', { name: 'Acepto el cambio' })).toBeEnabled();
    await expect(worker.getByRole('button', { name: 'No acepto' })).toBeEnabled();
  });

  // 10. "No acepto" with its comment and the time the worker says is right (RF-COR-003 CA2, CP-26: the counterproposal). The session of the browser ends
  // before it goes (09 §2.5 "Sesión vencida": the cookie of the BFF is gone), so the API answers 401: the page says so and keeps what was written in this
  // tab, with axe.
  await worker.getByRole('button', { name: 'No acepto' }).click();
  await worker.getByLabel(/^Por qué no lo aceptas/).fill(comment);
  await worker.getByLabel(/^Hora correcta \(24 h, zona /).fill(counter);
  await worker.context().clearCookies({ name: '__Host-jornada' });
  await worker.getByRole('button', { name: 'Enviar mi respuesta' }).click();
  const ended = worker.getByRole('alert').filter({ hasText: 'Tu sesión terminó' });
  await expect(ended).toContainText(
    'No se envió tu respuesta: tu sesión terminó. Vuelve a entrar para continuar.',
  );
  await expect(ended).toContainText(
    'Guardamos lo que escribiste solo en esta pestaña del navegador',
  );
  await bothWidths(worker, 'mi-correccion-sesion-terminada');

  // 11. "Volver a entrar" (the plain sign-in, back to this change): the page brings back what was written, still unsent (D14), with axe; then it goes,
  // and the API opens the counterproposal of the worker, a request of its own that waits for approval (PendingApproval).
  await ended.getByRole('button', { name: 'Volver a entrar' }).click();
  await expect(worker).toHaveURL(new RegExp(`/mi/correcciones/${correctionId}$`));
  await expect(
    worker.getByText(
      'Recuperamos la respuesta que escribiste antes de volver a entrar. Todavía no se envía: revísala y envíala.',
    ),
  ).toBeVisible();
  await expect(worker.getByLabel(/^Por qué no lo aceptas/)).toHaveValue(comment);
  await expect(worker.getByLabel(/^Hora correcta \(24 h, zona /)).toHaveValue(counter);
  await bothWidths(worker, 'mi-correccion-borrador-recuperado');
  const answered = worker.waitForResponse(
    (response) =>
      new URL(response.url()).pathname === `/api/v1/corrections/${correctionId}/reject` &&
      response.status() === 200,
  );
  await worker.getByRole('button', { name: 'Enviar mi respuesta' }).click();
  const counterId =
    ((await (await answered).json()) as { counterProposalId: string | null }).counterProposalId ??
    '';
  expect(counterId).toMatch(/^[0-9a-f-]{36}$/);
  await expect(worker.getByRole('status', { name: 'Resultado de tu respuesta' })).toHaveText(
    'Enviaste tu respuesta a RH. Tu hora quedó como solicitud y la revisará quien aprueba tus cambios.',
  );
  await expect(worker.getByText('No la aceptaste')).toBeVisible();

  // 12. HR finds it in "No aceptadas" with the comment of the worker, its counterproposal ("(estimada)": a person declared it) and its actions, and the
  // counterproposal in "Solicitadas por trabajadores"; each at 360 and 1280 px.
  await hr.goto('/asistencia/correcciones');
  await hr
    .getByRole('navigation', { name: 'Pestañas de correcciones' })
    .getByRole('link', { name: /^No aceptadas / })
    .click();
  // Its own row: a local run that repeats the seed leaves the corrections of the runs before (append-only) under the same name.
  await hr
    .getByRole('link', { name: /^Ver la corrección de Persona Disputa E2E de la jornada del / })
    .and(hr.locator(`[href$="/asistencia/correcciones/${correctionId}"]`))
    .click();
  await expect(hr).toHaveURL(new RegExp(`/asistencia/correcciones/${correctionId}$`));
  await everyWidth(hr, 'rh-correccion-no-aceptada', async () => {
    await expect(hr.getByText(`Comentario: ${comment}`)).toBeVisible();
    await expect(hr.getByRole('region', { name: 'Contrapropuesta del trabajador' })).toContainText(
      `${counter} (estimada)`,
    );
    await expect(hr.getByRole('button', { name: 'Aplicar sin acuerdo' })).toBeVisible();
  });
  await hr.goto('/asistencia/correcciones');
  await hr
    .getByRole('navigation', { name: 'Pestañas de correcciones' })
    .getByRole('link', { name: /^Solicitadas por trabajadores / })
    .click();
  await everyWidth(hr, 'rh-correcciones-solicitadas-con-fila', async () => {
    await expect(
      hr
        .getByRole('table', { name: /^Correcciones: Solicitadas por trabajadores,/ })
        .getByRole('link', { name: /^Ver la corrección de Persona Disputa E2E de la jornada del / })
        .and(hr.locator(`[href$="/asistencia/correcciones/${counterId}"]`)),
    ).toBeVisible();
  });

  // 13. While the counterproposal waits, the proposal it answers is not resolved (RN-187): HR rejects it first, with its comment. Its step is in the inbox of
  // approvals of HR of the scope (RN-200: the worker has no direct manager), which Jornada.Worker opens. HR rejects it from its page (UX-052, BLK-F2-004
  // parts 4f-3a-1 and 4f-3a-2): the step waiting with its buttons, the dialog with the comment, the result and the step resolved by HR, with nothing
  // left to decide; then Jornada.Worker applies the decision to the correction.
  let step = '';
  await expect
    .poll(async () => (step = await approvalStep(hr, counterId)), {
      message: 'Jornada.Worker abre el paso de aprobación de la contrapropuesta',
      timeout: 60_000,
      intervals: [500, 1_000, 2_000],
    })
    .not.toBe('');
  await hr.goto(`/aprobaciones/${encodeURIComponent(step)}`);
  const approve = hr.getByRole('button', {
    name: /^Aprobar la corrección de Persona Disputa E2E del /,
  });
  const reject = hr.getByRole('button', {
    name: /^Rechazar la corrección de Persona Disputa E2E del /,
  });
  await everyWidth(hr, 'aprobacion-pendiente', async () => {
    await expect(
      hr.getByRole('heading', { level: 1, name: /^Persona Disputa E2E · / }),
    ).toBeVisible();
    await expect(hr.getByRole('main').getByText('Pendiente', { exact: true })).toBeVisible();
    await expect(approve).toBeVisible();
    await expect(reject).toBeVisible();
  });
  await reject.click();
  const rejecting = hr.getByRole('dialog', {
    name: /^Rechazar la corrección de Persona Disputa E2E del /,
  });
  await rejecting.getByLabel(/^Comentario/).fill(decision);
  await bothWidths(hr, 'aprobacion-rechazo');
  const decided = hr.waitForResponse(
    (response) =>
      new URL(response.url()).pathname === `/api/v1/approvals/${step}/reject` &&
      response.request().method() === 'POST',
  );
  await rejecting.getByRole('button', { name: 'Rechazar', exact: true }).click();
  const answer = await decided;
  expect(answer.status(), await answer.text()).toBe(200);
  await expect(rejecting).toBeHidden();
  await expect(hr.getByRole('status', { name: 'Resultado de tu decisión' })).toHaveText(
    /^Rechazada: la corrección de Persona Disputa E2E del .+\.$/,
  );
  // The page reads the step again: HR resolved it, and there is nothing left to decide (SUPUESTO 127 and 131).
  await expect(hr.getByText(/^Ya la resolviste tú el /)).toBeVisible();
  await expect(hr.getByRole('main').getByText('Rechazada', { exact: true })).toBeVisible();
  await expect(approve).toHaveCount(0);
  await expect(reject).toHaveCount(0);
  await bothWidths(hr, 'aprobacion-resuelta');
  await expect
    .poll(
      async () =>
        (
          JSON.parse((await call(hr, 'GET', `/api/v1/corrections/${counterId}`)).body) as {
            status: string;
          }
        ).status,
      {
        message: 'Jornada.Worker aplica el rechazo de la contrapropuesta',
        timeout: 60_000,
        intervals: [500, 1_000, 2_000],
      },
    )
    .toBe('Rejected');
  // The detail read again, whole (its name, its actions and the evidence of the punch, which says whether a counterproposal holds it), before the session
  // ends below: a read still on its way would meet the 401 instead.
  await hr.goto(`/asistencia/correcciones/${correctionId}`);
  await expect(
    hr.getByRole('heading', { level: 1, name: /^Corrección de Persona Disputa E2E, jornada del / }),
  ).toBeVisible();
  await expect(hr.getByRole('button', { name: 'Aplicar sin acuerdo' })).toBeVisible();
  await expect(hr.getByText(/verificando si su hora es estimada/)).toHaveCount(0);
  await expect(hr.getByRole('region', { name: 'Contrapropuesta del trabajador' })).toHaveCount(0);

  // 14. "Aplicar sin acuerdo" (RN-164): the dialog with the justification, the evidence and "Entiendo las consecuencias", with axe. The session of HR
  // ends before it goes: the 401 says so, keeps both texts in this tab and leads to the sign-in that confirms the identity (07 §2.2: resolving always asks
  // for it), with axe.
  await hr.context().clearCookies({ name: '__Host-jornada' });
  await hr.getByRole('button', { name: 'Aplicar sin acuerdo' }).click();
  const dialog = hr.getByRole('dialog', { name: 'Aplicar sin acuerdo' });
  await dialog.getByLabel(/^Justificación/).fill(justification);
  await dialog.getByLabel(/^Evidencia/).fill(evidence);
  await dialog.getByRole('checkbox', { name: 'Entiendo las consecuencias' }).check();
  await bothWidths(hr, 'rh-aplicar-sin-acuerdo');
  await dialog.getByRole('button', { name: 'Aplicar sin acuerdo' }).click();
  const hrEnded = hr.getByRole('alert').filter({ hasText: 'Tu sesión terminó' });
  await expect(hrEnded).toContainText(
    'No se hizo: tu sesión terminó. Vuelve a entrar para continuar.',
  );
  await expect(hrEnded).toContainText(
    'Guardamos la justificación y la evidencia solo en esta pestaña del navegador',
  );
  await bothWidths(hr, 'rh-correccion-sesion-terminada');

  // 15. The sign-in that confirms the identity: the password and the code of the app, never the one that enrolled it (SEC-027); back at the correction,
  // the texts come back unsent and with the box unticked (D14), with axe; ticked again, it is applied in dispute.
  await hrEnded.getByRole('button', { name: 'Volver a entrar' }).click();
  await expect(hr).toHaveURL(new RegExp(`^${escape(identityUrl)}/Account/Login`));
  await signInWithPassword(hr, hrEmail, hrPassword);
  await expect(hr.getByRole('heading', { name: 'Verificación en dos pasos' })).toBeVisible();
  const now = stepOf(Date.now());
  await hr
    .getByLabel('Código de verificación')
    .fill(totp(app.key, now) === app.code ? totp(app.key, now + 1) : totp(app.key, now));
  await hr.getByRole('button', { name: 'Verificar' }).click();
  await expect(hr).toHaveURL(new RegExp(`/asistencia/correcciones/${correctionId}$`));
  await expect(
    hr.getByText(
      /^Recuperamos la justificación y la evidencia que escribiste antes de volver a entrar/,
    ),
  ).toBeVisible();
  await bothWidths(hr, 'rh-correccion-borrador-recuperado');
  await hr.getByRole('button', { name: 'Aplicar sin acuerdo' }).click();
  await expect(dialog.getByLabel(/^Justificación/)).toHaveValue(justification);
  await expect(dialog.getByLabel(/^Evidencia/)).toHaveValue(evidence);
  await expect(
    dialog.getByRole('checkbox', { name: 'Entiendo las consecuencias' }),
  ).not.toBeChecked();
  await dialog.getByRole('checkbox', { name: 'Entiendo las consecuencias' }).check();
  await dialog.getByRole('button', { name: 'Aplicar sin acuerdo' }).click();
  await expect(hr.getByRole('status', { name: 'Resultado de la acción' })).toContainText(
    /^Aplicada sin acuerdo: el registro con folio .+ queda en disputa\. El trabajador recibirá tu justificación\.$/,
  );

  // 16. "En disputa" for HR (RF-COR-005 CA1): the tab of UX-072 lists it and the day of UX-055 shows the entry in force at the proposed time, estimated
  // and in dispute; at 360 and 1280 px.
  await hr.goto('/asistencia/correcciones');
  await hr
    .getByRole('navigation', { name: 'Pestañas de correcciones' })
    .getByRole('link', { name: /^En disputa / })
    .click();
  await everyWidth(hr, 'rh-correcciones-en-disputa-con-fila', async () => {
    await expect(
      hr
        .getByRole('table', { name: /^Correcciones: En disputa,/ })
        .getByRole('link', { name: /^Ver la corrección de Persona Disputa E2E de la jornada del / })
        .and(hr.locator(`[href$="/asistencia/correcciones/${correctionId}"]`)),
    ).toBeVisible();
  });
  await hr.goto(`/personas/${employeeId}/jornada/${day}`);
  await everyWidth(hr, 'rh-jornada-dia-en-disputa', async () => {
    await expect(hrTimeline).toContainText('Aplicada sin acuerdo del trabajador · en disputa');
    await expect(hrTimeline).toContainText(`${proposed} (estimada)`);
    // The mark of the punch itself (RN-162), which the calculation of the workday writes, besides the state of its correction.
    await expect(hrTimeline.getByText('En disputa', { exact: true })).toBeVisible();
  });

  // 17. The worker receives N-10 (RN-164: "notificación al trabajador con la justificación"), and its change says it was applied without their agreement,
  // in dispute, with the justification and the evidence of HR; its day shows the entry in force, estimated and in dispute; at 360 and 1280 px.
  await expect
    .poll(async () => titles(worker), {
      message: 'Jornada.Worker entrega N-10 al trabajador',
      timeout: 60_000,
      intervals: [500, 1_000, 2_000],
    })
    .toContain('Cambio aplicado sin tu acuerdo');
  await worker.goto('/mi/notificaciones');
  await worker.getByRole('button', { name: /^Cambio aplicado sin tu acuerdo/ }).click();
  await expect(worker).toHaveURL(new RegExp(`/mi/correcciones/${correctionId}$`));
  await everyWidth(worker, 'mi-correccion-en-disputa', async () => {
    await expect(
      worker.getByText('RH aplicó este cambio sin tu acuerdo. Queda marcado como en disputa.'),
    ).toBeVisible();
    await expect(worker.getByText(`Justificación de RH: ${justification}`)).toBeVisible();
    // The paragraph of the state; the history of the change, below, says it again in its step.
    await expect(
      worker
        .getByRole('paragraph')
        .filter({ hasText: new RegExp(`^Evidencia: ${escape(evidence)}$`) }),
    ).toBeVisible();
    await expect(worker.getByRole('button', { name: 'Acepto el cambio' })).toHaveCount(0);
  });
  await worker.goto(`/mi/historial/${day}`);
  await everyWidth(worker, 'mi-dia-en-disputa', async () => {
    await expect(timeline).toContainText('Aplicada sin tu acuerdo · en disputa');
    await expect(timeline).toContainText(`${proposed} (estimada)`);
    await expect(timeline.getByText('En disputa', { exact: true })).toBeVisible();
  });
  await worker.context().close();
  await hr.context().close();
});

/** The page at 360 px and at 1280 px as it is, without reloading it (a sheet being filled, a notice of a refused request): axe and its capture. */
async function bothWidths(page: Page, name: string): Promise<void> {
  for (const width of [360, 1280]) {
    await page.setViewportSize({ width, height: 900 });
    await expectAccessible(page);
    await page.screenshot({
      path: `test-results/screenshots/${name}-${String(width)}.png`,
      fullPage: true,
    });
  }
}

/** The titles of the notifications of the session, read as the SPA reads them. */
async function titles(page: Page): Promise<string[]> {
  const response = await call(page, 'GET', '/api/v1/me/notifications');
  return response.status === 200
    ? (JSON.parse(response.body) as { items: { title: string }[] }).items.map((item) => item.title)
    : [];
}

/** A request of the page itself, as the SPA makes it: same origin, with the cookie (SameSite=Strict). */
async function call(
  page: Page,
  method: 'GET' | 'POST',
  path: string,
  headers: Record<string, string> = {},
  body?: string,
): Promise<{ status: number; body: string }> {
  return page.evaluate(
    async (request) => {
      const response = await fetch(request.path, {
        method: request.method,
        credentials: 'same-origin',
        headers: request.headers,
        body: request.body,
      });
      return { status: response.status, body: await response.text() };
    },
    { method, path, headers, body },
  );
}

/** The step of the inbox of approvals of the session (07 `GET /approvals/inbox`) that decides the correction `subject`, or '' while there is none. */
async function approvalStep(page: Page, subject: string): Promise<string> {
  const response = await call(page, 'GET', '/api/v1/approvals/inbox?subjectType=PunchCorrection');
  if (response.status !== 200) {
    return '';
  }

  const inbox = JSON.parse(response.body) as { items: { stepId: string; subjectId: string }[] };
  return inbox.items.find((item) => item.subjectId === subject)?.stepId ?? '';
}

/** The date of an instant in the zone of the work site, as `YYYY-MM-DD`. */
function dateIn(time: number): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: zone }).format(time);
}

/** The clock of an instant in the zone of the work site, as the pages write it (`HH:mm`, 24 h). */
function clockIn(time: number): string {
  return new Intl.DateTimeFormat('es-MX', {
    timeZone: zone,
    hour: '2-digit',
    minute: '2-digit',
    hourCycle: 'h23',
  }).format(time);
}

/** The minute of the day of an instant in the zone of the work site (0 to 1439). */
function minuteOfDay(time: number): number {
  const [hours = 0, minutes = 0] = clockIn(time).split(':').map(Number);
  return hours * 60 + minutes;
}

/** A minute of the day as the pages write it (`HH:mm`). */
function clockOf(minute: number): string {
  return `${String(Math.floor(minute / 60)).padStart(2, '0')}:${String(minute % 60).padStart(2, '0')}`;
}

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

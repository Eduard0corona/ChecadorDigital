import { createI18n } from '@jornada/i18n';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';
import { STORED, buildZip, utf8 } from '../../test/zipBuilder';
import { bytesSource, readZip } from './zip';

// The page UX-132 against a fake API (BLK-F1-031 part 31f): what it asks, what it says in its live regions, and that no request ever carries more of a
// package than its manifest and its signature, or is retried.

const GOLDEN = resolve(
  process.cwd(),
  '../../tests/Jornada.Verifier.Tests/vectors/verify-v1/packages/tramos.zip',
);
const tramos = new Uint8Array(readFileSync(GOLDEN));

interface Sent {
  method: string;
  path: string;
  headers: Headers;
  body: string | null;
  credentials: RequestCredentials | undefined;
}

/** An answer of the API: now, no connection, or later (a promise the test settles). */
type Answer = Response | 'offline' | Promise<Response>;

/** An answer the test gives when it wants: the request waits until then. */
function later() {
  let give: (answer: Response) => void = () => undefined;
  const answer = new Promise<Response>((resolve) => {
    give = resolve;
  });
  return {
    answer,
    give: (response: Response) => {
      give(response);
    },
  };
}

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': 'application/json', ...headers },
  });

const AUTHENTIC = {
  result: 'Authentic',
  kind: 'AuthorityExport',
  generatedOn: '2027-02-03',
  employerName: 'Empresa X, S.A. de C.V.',
  recordCount: 1240,
};
const NO_MATCH = {
  result: 'NoMatch',
  kind: null,
  generatedOn: null,
  employerName: null,
  recordCount: null,
};

let sent: Sent[] = [];

/** The API: each request gets the next answer; a request past them fails the test. */
function api(...answers: Answer[]) {
  sent = [];
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    sent.push({
      method: init.method ?? 'GET',
      path: url,
      headers: new Headers(init.headers),
      body: typeof init.body === 'string' ? init.body : null,
      credentials: init.credentials,
    });
    const answer = answers[sent.length - 1];
    if (answer === undefined) {
      return Promise.reject(new Error(`No answer for ${url}.`));
    }

    return answer === 'offline'
      ? Promise.reject(new TypeError('Failed to fetch'))
      : Promise.resolve(answer);
  });
}

/**
 * Every request of the page, whatever the test: `GET /verify/{code}` with a code or folio and no body, or `POST /verify/manifests` with exactly
 * `manifestJson` and `manifestJws`. Never the session, never another file of a package.
 */
function expectOnlyVerifyRequests() {
  for (const request of sent) {
    if (request.method === 'GET') {
      expect(request.path).toMatch(
        /^\/verify\/([0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}-[0-9A-HJKMNP-TV-Z]{4}|[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/,
      );
      expect(request.body).toBeNull();
    } else {
      expect(request.method).toBe('POST');
      expect(request.path).toBe('/verify/manifests');
      expect(Object.keys(JSON.parse(request.body ?? 'null') as object).sort()).toEqual([
        'manifestJson',
        'manifestJws',
      ]);
    }
  }
}

const consoleCalls = { count: 0 };

beforeEach(() => {
  consoleCalls.count = 0;
  for (const method of ['log', 'info', 'warn', 'error', 'debug'] as const) {
    vi.spyOn(console, method).mockImplementation(() => {
      consoleCalls.count++;
    });
  }
});

afterEach(() => {
  expectOnlyVerifyRequests();
  // Nothing of what is verified (a code, a file name, a manifest) goes to the console.
  expect(consoleCalls.count).toBe(0);
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

function renderPage() {
  return render(
    <App
      i18n={createI18n()}
      queryClient={createQueryClient()}
      router={createMemoryRouter(routes, { initialEntries: ['/verificar'] })}
    />,
  );
}

const codeRegion = () => screen.getByRole('status', { name: 'Resultado del código' });
const packageRegion = () => screen.getByRole('status', { name: 'Resultado del paquete' });
const fileInput = (container: HTMLElement) => {
  const input = container.querySelector<HTMLInputElement>('input[type="file"]');
  if (input === null) {
    throw new Error('The page has no file input.');
  }

  return input;
};

/** The entries of a ZIP, read with the reader of the page. */
async function entriesOf(
  archive: Uint8Array<ArrayBuffer>,
): Promise<Map<string, Uint8Array<ArrayBuffer>>> {
  const zip = await readZip(bytesSource(archive));
  const entries = new Map<string, Uint8Array<ArrayBuffer>>();
  for (const [index, path] of zip.paths.entries()) {
    entries.set(path, await zip.read(index, Infinity));
  }

  return entries;
}

async function rebuilt(
  change: (entries: Map<string, Uint8Array<ArrayBuffer>>) => void,
): Promise<Uint8Array<ArrayBuffer>> {
  const entries = await entriesOf(tramos);
  change(entries);
  return buildZip([...entries].map(([name, data]) => ({ name, data })));
}

const base64 = (bytes: Uint8Array) => Buffer.from(bytes).toString('base64');

describe('the page UX-132 (/verificar)', () => {
  it('is public: outside the Shell, it asks for no session and has its two ways to verify and the guide', () => {
    api();
    renderPage();
    expect(
      screen.getByRole('heading', { level: 1, name: 'Verificar un documento' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('main')).toHaveAttribute('id', 'content');
    expect(screen.getByRole('link', { name: 'Saltar al contenido' })).toHaveAttribute(
      'href',
      '#content',
    );
    expect(screen.getByLabelText('Folio o código de verificación')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Elegir archivo' })).toBeInTheDocument();
    expect(
      screen.getByRole('heading', { name: 'Cómo verificar por tu cuenta' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Ver las llaves públicas (JWKS)' })).toHaveAttribute(
      'href',
      '/.well-known/jwks.json',
    );
    expect(codeRegion()).toHaveAttribute('aria-live', 'polite');
    expect(packageRegion()).toHaveAttribute('aria-live', 'polite');
    expect(screen.queryByRole('navigation', { name: 'Menú principal' })).not.toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  describe('with the folio or code', () => {
    it('normalizes what is typed and says "Auténtico — generado el 03-feb-2027 por …" (RF-AUT-004 CA1)', async () => {
      api(json(AUTHENTIC));
      renderPage();
      await userEvent.type(
        screen.getByLabelText('Folio o código de verificación'),
        ' v7q2 k9m4 xp3d ',
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(
        await within(codeRegion()).findByText(
          'Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V. · 1,240 registros',
        ),
      ).toBeInTheDocument();
      expect(
        within(codeRegion()).getByText('Documento: Paquete probatorio para la autoridad'),
      ).toBeInTheDocument();
      expect(
        within(codeRegion()).getByRole('link', { name: 'Cómo verificar por tu cuenta' }),
      ).toHaveAttribute('href', '#como-verificar');
      expect(sent).toHaveLength(1);
      expect(sent[0]?.path).toBe('/verify/V7Q2-K9M4-XP3D');
      expect(sent[0]?.headers.get('accept')).toBe('application/json, application/problem+json');
    });

    it('says one record in the singular', async () => {
      api(json({ ...AUTHENTIC, recordCount: 1 }));
      renderPage();
      await userEvent.type(
        screen.getByLabelText('Folio o código de verificación'),
        'V7Q2-K9M4-XP3D',
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(
        await within(codeRegion()).findByText(
          'Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V. · 1 registro',
        ),
      ).toBeInTheDocument();
    });

    it('says "No coincide" for a code the platform does not vouch for, which may be revoked', async () => {
      api(json(NO_MATCH));
      renderPage();
      await userEvent.type(
        screen.getByLabelText('Folio o código de verificación'),
        '0199A000-0000-7000-8000-000000000302',
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(await within(codeRegion()).findByText('No coincide')).toBeInTheDocument();
      expect(
        within(codeRegion()).getByText(/No hay un documento vigente con ese código o folio/),
      ).toBeInTheDocument();
      expect(sent[0]?.path).toBe('/verify/0199a000-0000-7000-8000-000000000302');
    });

    it('does not send a text that is not a code or a folio', async () => {
      api();
      renderPage();
      const field = screen.getByLabelText('Folio o código de verificación');
      await userEvent.type(field, '../bff/session');
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(
        screen.getByText(
          'Escribe el código de 12 caracteres (como V7Q2-K9M4-XP3D) o el folio completo del documento.',
        ),
      ).toBeInTheDocument();
      expect(field).toHaveAttribute('aria-invalid', 'true');
      expect(field).toHaveFocus();
      expect(sent).toEqual([]);
    });

    it('says the seconds of a 429 and does not retry it', async () => {
      api(json({ status: 429, code: 'RateLimited' }, 429, { 'retry-after': '90' }));
      renderPage();
      await userEvent.type(
        screen.getByLabelText('Folio o código de verificación'),
        'V7Q2-K9M4-XP3D',
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(
        await within(codeRegion()).findByText('Espera antes de volver a intentarlo'),
      ).toBeInTheDocument();
      expect(
        within(codeRegion()).getByText(/Vuelve a intentarlo en 90 segundos\./),
      ).toBeInTheDocument();
      await new Promise((done) => setTimeout(done, 50));
      expect(sent).toHaveLength(1);
    });

    it('says when there is no connection, and a failure with its support code', async () => {
      api(
        'offline',
        json(
          { status: 500, traceId: '00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01' },
          500,
        ),
      );
      renderPage();
      await userEvent.type(
        screen.getByLabelText('Folio o código de verificación'),
        'V7Q2-K9M4-XP3D',
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(await within(codeRegion()).findByText('Sin conexión')).toBeInTheDocument();
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(await within(codeRegion()).findByText('No pudimos verificar')).toBeInTheDocument();
      expect(within(codeRegion()).getByText('Código: 4BF9-2F35')).toBeInTheDocument();
      expect(sent).toHaveLength(2);
    });

    it('takes a verdict away when another code is typed, also one still on its way, so it never stands next to a code it is not of (review of #433)', async () => {
      const slow = later();
      api(json(AUTHENTIC), slow.answer);
      renderPage();
      const field = screen.getByLabelText('Folio o código de verificación');
      await userEvent.type(field, 'V7Q2-K9M4-XP3D');
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(await within(codeRegion()).findByText(/^Auténtico/)).toBeInTheDocument();

      // Another code: the verdict of the first one goes.
      await userEvent.clear(field);
      await userEvent.type(field, 'ABCD-EFGH-JKMN');
      expect(within(codeRegion()).queryByText(/^Auténtico/)).not.toBeInTheDocument();

      // Its verification is on its way when the text changes again: its answer is not shown next to the new text.
      await userEvent.click(screen.getByRole('button', { name: 'Verificar código' }));
      expect(within(codeRegion()).getByText('Consultando el código…')).toBeInTheDocument();
      await userEvent.type(field, 'X');
      expect(within(codeRegion()).queryByText('Consultando el código…')).not.toBeInTheDocument();
      slow.give(json(AUTHENTIC));
      await waitFor(() => {
        expect(sent).toHaveLength(2);
      });
      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(within(codeRegion()).queryByText(/^Auténtico/)).not.toBeInTheDocument();
      expect(screen.getByRole('button', { name: 'Verificar código' })).toBeEnabled();
    });
  });

  describe('with the package', () => {
    it('compares the intact golden package in the browser and sends only its manifest and signature (RF-AUT-004)', async () => {
      api(json(AUTHENTIC));
      const { container } = renderPage();
      await userEvent.upload(
        fileInput(container),
        new File([tramos], 'tramos.zip', { type: 'application/zip' }),
      );
      expect(screen.getByText('Elegiste: tramos.zip')).toBeInTheDocument();
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText(
          'Auténtico — generado el 03-feb-2027 por Empresa X, S.A. de C.V. · 1,240 registros',
          {},
          { timeout: 5000 },
        ),
      ).toBeInTheDocument();
      const entries = await entriesOf(tramos);
      const listed = (
        JSON.parse(new TextDecoder().decode(entries.get('manifest.json'))) as { files: unknown[] }
      ).files;
      expect(
        within(packageRegion()).getByText(
          `Los ${String(listed.length)} archivos coinciden con su manifiesto, y la plataforma reconoce el manifiesto y su firma.`,
        ),
      ).toBeInTheDocument();
      // One request, with the exact bytes of manifest.json and manifest.jws, and nothing else of the package.
      expect(sent).toHaveLength(1);
      expect(sent[0]?.headers.get('x-csrf')).toBe('1');
      expect(sent[0]?.credentials).toBe('same-origin');
      expect(JSON.parse(sent[0]?.body ?? 'null')).toEqual({
        manifestJson: base64(entries.get('manifest.json') ?? new Uint8Array()),
        manifestJws: base64(entries.get('manifest.jws') ?? new Uint8Array()),
      });
    });

    it('names datos/marcajes.csv when one of its bytes changed, without a request (TST-045 in the page)', async () => {
      api();
      const altered = await rebuilt((entries) => {
        const data = new Uint8Array(entries.get('datos/marcajes.csv') ?? []);
        data[1132] = (data[1132] ?? 0) ^ 0x01;
        entries.set('datos/marcajes.csv', data);
      });
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), new File([altered], 'tramos.zip'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText(
          'No coincide · datos/marcajes.csv',
          {},
          { timeout: 5000 },
        ),
      ).toBeInTheDocument();
      expect(
        within(packageRegion()).getByText(
          'datos/marcajes.csv: su contenido cambió (su SHA-256 no es el del manifiesto).',
        ),
      ).toBeInTheDocument();
      expect(sent).toEqual([]);
    });

    it('lists every file that does not match, the first one in the title', async () => {
      api();
      const altered = await rebuilt((entries) => {
        entries.delete('LEEME.txt');
        entries.set('datos/otro.csv', utf8('a\r\n'));
      });
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), new File([altered], 'tramos.zip'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText('No coincide · LEEME.txt', {}, { timeout: 5000 }),
      ).toBeInTheDocument();
      expect(
        within(packageRegion())
          .getAllByRole('listitem')
          .map((item) => item.textContent),
      ).toEqual([
        'LEEME.txt: el manifiesto lo lista y falta en el paquete.',
        'datos/otro.csv: está en el paquete y el manifiesto no lo lista.',
      ]);
      expect(sent).toEqual([]);
    });

    it('says "No coincide" when its files match but the platform does not vouch for its manifest', async () => {
      api(json(NO_MATCH));
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), new File([tramos], 'tramos.zip'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText('No coincide', {}, { timeout: 5000 }),
      ).toBeInTheDocument();
      expect(
        within(packageRegion()).getByText(
          /Los archivos coinciden con su manifiesto, pero la plataforma no reconoce/,
        ),
      ).toBeInTheDocument();
      expect(sent).toHaveLength(1);
    });

    it('says a 429 with its seconds once, a 413 and no connection, after the files matched', async () => {
      api(
        json({ status: 429, code: 'RateLimited' }, 429, { 'retry-after': '120' }),
        json({ status: 413, code: 'PayloadTooLarge' }, 413),
        'offline',
      );
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), new File([tramos], 'tramos.zip'));
      const verify = screen.getByRole('button', { name: 'Verificar el paquete' });
      await userEvent.click(verify);
      expect(
        await within(packageRegion()).findByText(
          /Vuelve a intentarlo en 120 segundos\./,
          {},
          { timeout: 5000 },
        ),
      ).toBeInTheDocument();
      expect(
        within(packageRegion()).getByText(/archivos sí coinciden con su manifiesto/),
      ).toBeInTheDocument();
      await new Promise((done) => setTimeout(done, 50));
      expect(sent).toHaveLength(1);
      await userEvent.click(verify);
      expect(
        await within(packageRegion()).findByText(
          'No pudimos consultar este manifiesto',
          {},
          { timeout: 5000 },
        ),
      ).toBeInTheDocument();
      await userEvent.click(verify);
      expect(
        await within(packageRegion()).findByText('Sin conexión', {}, { timeout: 5000 }),
      ).toBeInTheDocument();
      expect(sent).toHaveLength(3);
    });

    it('does not send a manifest larger than the API takes', async () => {
      api();
      // Its files match (it lists none), but its bytes in base64 do not fit 256 KiB of JSON.
      const manifest = utf8(JSON.stringify({ v: 1, files: [], relleno: 'x'.repeat(200 * 1024) }));
      const archive = buildZip([
        { name: 'manifest.json', data: manifest },
        { name: 'manifest.jws', data: utf8('firma'), method: STORED },
      ]);
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), new File([archive], 'grande.zip'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText(
          'No pudimos consultar este manifiesto',
          {},
          { timeout: 5000 },
        ),
      ).toBeInTheDocument();
      expect(sent).toEqual([]);
    });

    it('says a file that is not a ZIP, and a ZIP without manifest.json', async () => {
      api();
      const { container } = renderPage();
      await userEvent.upload(
        fileInput(container),
        new File([utf8('no soy un zip')], 'paquete.zip'),
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText('Este archivo no es un paquete que podamos leer'),
      ).toBeInTheDocument();
      await userEvent.upload(
        fileInput(container),
        new File([buildZip([{ name: 'LEEME.txt', data: utf8('hola') }])], 'otro.zip'),
      );
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText('El paquete no trae manifest.json'),
      ).toBeInTheDocument();
      expect(sent).toEqual([]);
    });

    it('sends a manifest with its signature as they are, and says that the files were not compared', async () => {
      api(json(AUTHENTIC));
      const entries = await entriesOf(tramos);
      const manifest = entries.get('manifest.json') ?? new Uint8Array();
      const signature = entries.get('manifest.jws') ?? new Uint8Array();
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), [
        new File([manifest], 'manifest.json', { type: 'application/json' }),
        new File([signature], 'manifest.jws'),
      ]);
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText(/Los archivos no se compararon/),
      ).toBeInTheDocument();
      expect(JSON.parse(sent[0]?.body ?? 'null')).toEqual({
        manifestJson: base64(manifest),
        manifestJws: base64(signature),
      });
    });

    it('asks for a package or a manifest with its signature before anything is read', async () => {
      api();
      const { container } = renderPage();
      const choose = screen.getByRole('button', { name: 'Elegir archivo' });
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        screen.getByText('Elige el paquete (.zip), o el manifiesto con su firma.'),
      ).toBeInTheDocument();
      expect(choose).toHaveFocus();
      await userEvent.upload(fileInput(container), new File([utf8('{}')], 'manifest.json'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        screen.getByText('Elige también el manifest.jws que acompaña al manifiesto.'),
      ).toBeInTheDocument();
      await userEvent.upload(fileInput(container), [
        new File([tramos], 'a.zip'),
        new File([tramos], 'b.zip'),
      ]);
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        screen.getByText('Elige un solo paquete .zip, o el manifest.json con su manifest.jws.'),
      ).toBeInTheDocument();
      expect(within(packageRegion()).queryByRole('listitem')).not.toBeInTheDocument();
      expect(sent).toEqual([]);
    });

    it('takes a verdict away when other files are chosen, also one still running, so it never stands next to files it did not compare (review of #433)', async () => {
      const slow = later();
      api(json(AUTHENTIC), slow.answer);
      const { container } = renderPage();
      await userEvent.upload(fileInput(container), new File([tramos], 'a.zip'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText(/^Auténtico/, {}, { timeout: 5000 }),
      ).toBeInTheDocument();

      // Other files: the verdict of a.zip goes.
      await userEvent.upload(fileInput(container), new File([utf8('no soy un zip')], 'b.zip'));
      expect(screen.getByText('Elegiste: b.zip')).toBeInTheDocument();
      expect(within(packageRegion()).queryByText(/^Auténtico/)).not.toBeInTheDocument();

      // a.zip again, and b.zip chosen while its manifest is being asked about: the answer for a.zip is not shown next to b.zip.
      await userEvent.upload(fileInput(container), new File([tramos], 'a.zip'));
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText(
          'Consultando el manifiesto y su firma…',
          {},
          { timeout: 5000 },
        ),
      ).toBeInTheDocument();
      await userEvent.upload(fileInput(container), new File([utf8('no soy un zip')], 'b.zip'));
      expect(
        within(packageRegion()).queryByText('Consultando el manifiesto y su firma…'),
      ).not.toBeInTheDocument();
      slow.give(json(AUTHENTIC));
      await new Promise((resolve) => setTimeout(resolve, 50));
      expect(screen.getByText('Elegiste: b.zip')).toBeInTheDocument();
      expect(within(packageRegion()).queryByText(/^Auténtico/)).not.toBeInTheDocument();
      expect(sent).toHaveLength(2);

      // b.zip is verified on its own.
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      expect(
        await within(packageRegion()).findByText('Este archivo no es un paquete que podamos leer'),
      ).toBeInTheDocument();
    });

    it('takes the files dropped on its zone', async () => {
      api();
      renderPage();
      const zone = screen.getByText(
        'Arrastra aquí el paquete, o el manifiesto con su firma',
      ).parentElement;
      if (zone === null) {
        throw new Error('The text of the zone has no parent.');
      }

      const dropped = new File([utf8('no soy un zip')], 'soltado.zip');
      const dataTransfer = { files: [dropped], types: ['Files'] };
      fireEvent.dragOver(zone, { dataTransfer });
      expect(screen.getByText('Suelta los archivos aquí')).toBeInTheDocument();
      fireEvent.drop(zone, { dataTransfer });
      expect(screen.getByText('Elegiste: soltado.zip')).toBeInTheDocument();
      await userEvent.click(screen.getByRole('button', { name: 'Verificar el paquete' }));
      await waitFor(() => {
        expect(
          within(packageRegion()).getByText('Este archivo no es un paquete que podamos leer'),
        ).toBeInTheDocument();
      });
    });
  });
});

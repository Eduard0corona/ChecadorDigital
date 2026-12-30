import { ApiProblem, getTimesheetObjectionCasesGetQueryKey } from '@jornada/api-client';
import { QueryClient } from '@tanstack/react-query';
import { afterEach, describe, expect, it, vi } from 'vitest';
import {
  activityOf,
  draftOf,
  forgetOnRefusal,
  isNewer,
  keepDraft,
  markOf,
  send,
} from './caseActivity';

const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
const refusal = (status: number, code: string) =>
  new ApiProblem(status, { status, code, traceId: TRACE });
const detailKey = (caseId: string) =>
  getTimesheetObjectionCasesGetQueryKey(encodeURIComponent(caseId));

/** A client with the detail of a case read once, and a take of it whose answer was lost (502): an intent left open. */
async function openIntent(caseId: string): Promise<QueryClient> {
  const client = new QueryClient();
  client.setQueryData(detailKey(caseId), { case: { objectionCaseId: caseId } });
  vi.stubGlobal('fetch', () =>
    Promise.resolve(
      new Response(JSON.stringify({ status: 502, code: 'BadGateway', traceId: TRACE }), {
        status: 502,
        headers: { 'content-type': 'application/problem+json' },
      }),
    ),
  );
  await send(
    client,
    { caseId, action: 'resolve', explanation: 'Texto privado.', key: 'key-1', state: 'sending' },
    () => undefined,
  );
  return client;
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe('what the web keeps and forgets of the transitions of the cases (recommendation 8189295475)', () => {
  it('marks a read with an opaque id of its query, never the query that holds the data of the case', () => {
    const client = new QueryClient();
    client.setQueryData(detailKey('case-1'), { case: { objectionCaseId: 'case-1' } });

    const mark = markOf(client, 'case-1');

    expect(typeof mark.query).toBe('number');
    expect(mark).toEqual({ query: mark.query, count: 1, at: expect.any(Number) as number });
    expect(Object.values(mark).every((value) => typeof value === 'number')).toBe(true);
  });

  it('forgets the text and the key of every case on a refusal of the session or the scope, keeping only that a request was not confirmed', async () => {
    const client = await openIntent('case-b');
    expect(activityOf(client, 'case-b').intent?.key).toBe('key-1');

    forgetOnRefusal(client, refusal(403, 'Forbidden'), null, 'remove');

    const left = activityOf(client, 'case-b');
    expect(left.intent).toBeNull();
    expect(left.notice).toEqual({ kind: 'unconfirmed' });
    expect(JSON.stringify(left)).not.toContain('Texto privado.');
    expect(JSON.stringify(left)).not.toContain('key-1');
    expect(client.getQueryCache().findAll()).toEqual([]);
  });

  it('keeps the intent of another case on a 404 of one case, held until a newer read of it', async () => {
    const client = await openIntent('case-b');

    forgetOnRefusal(client, refusal(404, 'NotFound'), 'case-a', 'remove');

    const kept = activityOf(client, 'case-b');
    expect(kept.intent?.key).toBe('key-1');
    expect(kept.suspended).not.toBeNull();
    // The read of the case went with the refusal: nothing is sent again until a new read arrives.
    expect(isNewer(client, 'case-b', kept.suspended)).toBe(false);
    client.setQueryData(detailKey('case-b'), { case: { objectionCaseId: 'case-b' } });
    expect(isNewer(client, 'case-b', kept.suspended)).toBe(true);
  });

  it('writes nothing for an answer that arrives after the activity of its case was forgotten', async () => {
    const client = new QueryClient();
    client.setQueryData(detailKey('case-c'), { case: { objectionCaseId: 'case-c' } });
    let answer: (response: Response) => void = () => undefined;
    vi.stubGlobal(
      'fetch',
      () =>
        new Promise<Response>((resolve) => {
          answer = resolve;
        }),
    );
    const sending = send(
      client,
      { caseId: 'case-c', action: 'assign', explanation: null, key: 'key-2', state: 'sending' },
      () => undefined,
    );

    forgetOnRefusal(client, refusal(401, 'Unauthenticated'), null, 'remove');
    answer(
      new Response(
        JSON.stringify({
          objectionCaseId: 'case-c',
          eventId: 'e',
          fromStatus: 'Open',
          status: 'InProgress',
          recordedAt: '2026-12-15T16:00:00.000Z',
          resolutionCode: null,
        }),
        {
          status: 200,
          headers: { 'content-type': 'application/json' },
        },
      ),
    );
    await sending;

    expect(activityOf(client, 'case-c').notice).toEqual({ kind: 'unconfirmed' });
  });

  it('forgets the explanation being written for a case on a 404 of it, even with no activity, and keeps the one of another case', () => {
    const client = new QueryClient();
    keepDraft(client, 'case-d', 'Explicación a medias.');
    keepDraft(client, 'case-e', 'Otra explicación.');

    forgetOnRefusal(client, refusal(404, 'NotFound'), 'case-d', 'remove');

    expect(draftOf(client, 'case-d')).toBe('');
    expect(draftOf(client, 'case-e')).toBe('Otra explicación.');
  });

  it('forgets the explanation of a close the API refused with a 404', async () => {
    const client = new QueryClient();
    client.setQueryData(detailKey('case-f'), { case: { objectionCaseId: 'case-f' } });
    keepDraft(client, 'case-f', 'Texto del cierre.');
    vi.stubGlobal('fetch', () =>
      Promise.resolve(
        new Response(JSON.stringify({ status: 404, code: 'NotFound', traceId: TRACE }), {
          status: 404,
          headers: { 'content-type': 'application/problem+json' },
        }),
      ),
    );

    await send(
      client,
      {
        caseId: 'case-f',
        action: 'resolve',
        explanation: 'Texto del cierre.',
        key: 'key-3',
        state: 'sending',
      },
      () => undefined,
    );

    expect(draftOf(client, 'case-f')).toBe('');
  });
});

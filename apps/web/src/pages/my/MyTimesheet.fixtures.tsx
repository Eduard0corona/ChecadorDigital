import type {
  TimesheetDayView,
  TimesheetDetail,
  TimesheetListItem,
  TimesheetPunchView,
  TimesheetWorkdayView,
} from '@jornada/api-client';
import { createI18n } from '@jornada/i18n';
import { render, screen } from '@testing-library/react';
import { createMemoryRouter } from 'react-router';
import { afterEach, beforeEach, vi } from 'vitest';
import { App, createQueryClient, routes } from '../../app/App';

/**
 * The fixtures of the tests of UX-024 in the web (BLK-F1-028 part 28g-1), shared by `MyTimesheet.test.tsx` (the list and what a version shows),
 * `MyTimesheetAnswers.test.tsx` (the answers and their idempotency) and `MyTimesheetZone.test.tsx` (the zone of display and the term): the session,
 * the week of 7 to 13-dic-2026 in Mexico City, the fake API with what it received, and the clock.
 */
export const ME = '0190a000-0000-7000-8000-000000000001';
export const EMPLOYEE = '0190a000-0000-7000-8000-000000000201';
export const ID = '0190d000-0000-7000-8000-0000000000a1';
export const NEWER = '0190d000-0000-7000-8000-0000000000a2';
export const OLDER = '0190d000-0000-7000-8000-0000000000a0';
export const CASE = '0190d000-0000-7000-8000-0000000000c1';
export const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736';
export const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
export const PATH = `/mi/semana/${ID}`;
export const HASH = 'q'.repeat(43);
export const ZONE = 'America/Mexico_City';

export const sessionOf = (own: string[]) => ({
  userId: ME,
  tenantId: 't',
  authenticatedAt: null,
  methods: ['pwd'],
  reauthValidUntil: null,
  roles: ['Employee'],
  permissions: own,
  permissionsOverOthers: [],
});
// PermissionMatrix, column S: the worker reads their summaries, answers them and reads their own workdays.
export const worker = sessionOf(['Timesheet.View', 'Timesheet.RespondOwn', 'Punch.ViewOwn']);
export const readerOnly = sessionOf(['Timesheet.View', 'Punch.ViewOwn']);

/** Wednesday 16-dic-2026 at 12:00 in Mexico City. */
export const NOW = new Date('2026-12-16T18:00:00Z');

let punchNumber = 0;
export const punch = (
  type: string,
  occurredAt: string,
  overrides: Partial<TimesheetPunchView> = {},
): TimesheetPunchView => {
  punchNumber += 1;
  return {
    punchId: `0190a000-0000-7000-8000-0000000003${String(punchNumber).padStart(2, '0')}`,
    type,
    occurredAt,
    status: 'Valid',
    isEstimated: false,
    ...overrides,
  };
};

export const workday = (
  punches: TimesheetPunchView[],
  overrides: Partial<TimesheetWorkdayView> = {},
): TimesheetWorkdayView => ({
  ordinal: 1,
  dayKind: 'Workday',
  isHoliday: false,
  punches,
  scheduledMinutes: 540,
  effectiveMinutes: 0,
  provisionalMinutes: 0,
  disputedMinutes: 0,
  flags: [],
  incidents: [],
  ...overrides,
});

export const day = (
  date: string,
  workdays: TimesheetWorkdayView[],
  corrections: TimesheetDayView['corrections'] = [],
): TimesheetDayView => ({ date, workdays, corrections });

/**
 * The week of 7 to 13-dic-2026 in Mexico City (UTC-6): Monday 08:58 to 18:02; Tuesday with an entry recorded offline (an estimate) and an exit under
 * review; Wednesday without any workday; Thursday with a correction HR applied without her agreement; Friday a workday without punches; Saturday her
 * rest day without punches; Sunday nothing.
 */
export const days = (): TimesheetDayView[] => [
  day('2026-12-07', [
    workday(
      [punch('ClockIn', '2026-12-07T14:58:00.000Z'), punch('ClockOut', '2026-12-08T00:02:00.000Z')],
      { effectiveMinutes: 544 },
    ),
  ]),
  day('2026-12-08', [
    workday(
      [
        punch('ClockIn', '2026-12-08T15:11:00.000Z', { isEstimated: true }),
        punch('ClockOut', '2026-12-09T00:05:00.000Z', { status: 'UnderReview' }),
      ],
      { effectiveMinutes: 534, provisionalMinutes: 534, flags: ['Provisional'] },
    ),
  ]),
  day('2026-12-09', []),
  day(
    '2026-12-10',
    [
      workday(
        [
          punch('ClockIn', '2026-12-10T14:57:00.000Z'),
          punch('ClockOut', '2026-12-11T00:10:00.000Z'),
        ],
        { effectiveMinutes: 553, disputedMinutes: 10, flags: ['Corrected', 'Disputed'] },
      ),
    ],
    [{ correctionId: '0190c000-0000-7000-8000-0000000000d1', status: 'EmployerResolved' }],
  ),
  day('2026-12-11', [workday([], { flags: ['Incomplete'] })]),
  day('2026-12-12', [workday([], { dayKind: 'RestDay', scheduledMinutes: 0 })]),
  day('2026-12-13', []),
];

/** Version 1 of that week, delivered on Monday 14 at 00:00 there, with five natural days to answer (until Saturday 19 at 23:59:59.999). */
export const version = (overrides: Partial<TimesheetDetail> = {}): TimesheetDetail => ({
  timesheetId: ID,
  weekStart: '2026-12-07',
  version: 1,
  status: 'Pending',
  contentSha256: HASH,
  generatedAt: '2026-12-14T06:00:00.000Z',
  deliveredAt: '2026-12-14T06:00:00.000Z',
  responseDueAt: '2026-12-20T05:59:59.999Z',
  supersededById: null,
  content: {
    v: 1,
    employeeId: EMPLOYEE,
    weekStart: '2026-12-07',
    days: days(),
    version: 1,
    chainHead: { seq: 41, entryHash: 'e'.repeat(43) },
  },
  answer: null,
  objectionCase: null,
  ...overrides,
});

export const item = (overrides: Partial<TimesheetListItem>): TimesheetListItem => ({
  timesheetId: ID,
  weekStart: '2026-12-07',
  version: 1,
  status: 'Pending',
  deliveredAt: '2026-12-14T06:00:00.000Z',
  responseDueAt: '2026-12-20T05:59:59.999Z',
  supersededById: null,
  ...overrides,
});

export interface Sent {
  method: string;
  path: string;
  search: string;
  key: string | null;
  body: unknown;
}

export interface Reply {
  status: number;
  body?: unknown;
  headers?: Record<string, string>;
}

export interface Api {
  /** The detail at each read; the last one is repeated. */
  details?: Reply[];
  list?: Reply[];
  /** `GET /me/workdays` of the week at each read (the zone; without workdays, none); the last one is repeated. */
  workdays?: Reply[];
  /** The answer to each attempt: a reply, no usable answer, one that comes when the test says (`Promise`), or the default 200. */
  acknowledge?: (attempt: number) => Answered;
  object?: (attempt: number) => Answered;
}

export type Answered = Reply | 'offline' | Promise<Reply> | undefined;

/** A reply the test gives when it wants: while it waits, the request is in flight. */
export function later(): { promise: Promise<Reply>; give: (reply: Reply) => void } {
  let give: (reply: Reply) => void = () => undefined;
  const promise = new Promise<Reply>((resolve) => {
    give = resolve;
  });
  return { promise, give };
}

export const problem = (status: number, code: string, headers?: Record<string, string>): Reply => ({
  status,
  body: { status, code, traceId: TRACE },
  ...(headers === undefined ? {} : { headers }),
});

export const zoneOfWeek: Reply = {
  status: 200,
  body: {
    items: ['2026-12-07', '2026-12-08', '2026-12-10'].map((workdayDate) => ({
      workdayDate,
      referenceTimeZone: ZONE,
    })),
    nextCursor: null,
  },
};

/** The app at `path` against a fake API of the session, the versions, the workdays of the week and the two answers. */
export function renderWeek(session: ReturnType<typeof sessionOf>, api: Api = {}, path = PATH) {
  const sent: Sent[] = [];
  let status = 'Pending';
  let answer: TimesheetDetail['answer'] = null;
  let objectionCase: TimesheetDetail['objectionCase'] = null;
  vi.stubGlobal('fetch', (url: string, init: RequestInit) => {
    const method = init.method ?? 'GET';
    const parsed = new URL(url, 'https://web.test');
    sent.push({
      method,
      path: parsed.pathname,
      search: parsed.search,
      key: new Headers(init.headers).get('Idempotency-Key'),
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
    });
    const attempt = sent.filter(
      (each) => each.method === method && each.path === parsed.pathname,
    ).length;
    const reply = ({ status: code, body, headers }: Reply) =>
      Promise.resolve(
        new Response(body === undefined ? null : JSON.stringify(body), {
          status: code,
          headers: {
            ...(body === undefined
              ? {}
              : { 'content-type': code < 400 ? 'application/json' : 'application/problem+json' }),
            ...headers,
          },
        }),
      );
    const answered = (result: Answered, fallback: Reply, after: () => void) => {
      if (result === 'offline') {
        return Promise.reject(new TypeError('Failed to fetch'));
      }

      return Promise.resolve(result ?? fallback).then((chosen) => {
        if (chosen.status === 200) {
          after();
        }

        return reply(chosen);
      });
    };
    switch (`${method} ${parsed.pathname}`) {
      case 'GET /api/v1/bff/session':
        return reply({ status: 200, body: session });
      case `GET /api/v1/me/timesheets/${ID}`: {
        const given = api.details?.[Math.min(attempt, api.details.length) - 1];
        return reply(given ?? { status: 200, body: version({ status, answer, objectionCase }) });
      }
      case 'GET /api/v1/me/timesheets':
        return reply(
          api.list?.[Math.min(attempt, api.list.length) - 1] ?? {
            status: 200,
            body: { items: [], nextCursor: null },
          },
        );
      case 'GET /api/v1/me/workdays':
        return reply(api.workdays?.[Math.min(attempt, api.workdays.length) - 1] ?? zoneOfWeek);
      case `POST /api/v1/me/timesheets/${ID}/acknowledge`:
        return answered(
          api.acknowledge?.(attempt),
          { status: 200, body: { timesheetId: ID, status: 'Acknowledged' } },
          () => {
            status = 'Acknowledged';
            answer = {
              response: 'Acknowledged',
              recordedAt: '2026-12-16T18:00:05.000Z',
              objectedDates: null,
            };
          },
        );
      case `POST /api/v1/me/timesheets/${ID}/object`:
        return answered(
          api.object?.(attempt),
          {
            status: 200,
            body: { timesheetId: ID, status: 'Objected', objectionCaseId: CASE, objectedDays: 2 },
          },
          () => {
            status = 'Objected';
            answer = {
              response: 'Objected',
              recordedAt: '2026-12-16T18:00:05.000Z',
              objectedDates: ['2026-12-08', '2026-12-10'],
            };
            objectionCase = { objectionCaseId: CASE, status: 'Open' };
          },
        );
      default:
        return reply(problem(404, 'NotFound'));
    }
  });
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  const queryClient = createQueryClient();
  render(<App i18n={createI18n()} queryClient={queryClient} router={router} />);
  return { sent, router, queryClient };
}

export const posts = (sent: Sent[], action: 'acknowledge' | 'object') =>
  sent.filter((each) => each.method === 'POST' && each.path.endsWith(`/${action}`));

export const ANSWERS = ['Sí, estoy de acuerdo', 'No, quiero objetar'];
export const answers = () =>
  screen
    .queryAllByRole('button')
    .map((button) => button.textContent)
    .filter((name) => ANSWERS.includes(name));

/** The week of 26-oct to 1-nov-2026 in Tijuana, where the clock goes back an hour on Sunday 1-nov at 02:00 (UTC−07:00 → UTC−08:00). */
export const dstWeek = (): TimesheetDetail => {
  const dates = ['2026-10-26', '2026-10-27', '2026-10-28', '2026-10-29', '2026-10-30'];
  return version({
    weekStart: '2026-10-26',
    generatedAt: '2026-11-02T08:00:00.000Z',
    deliveredAt: '2026-11-02T08:00:00.000Z',
    responseDueAt: '2026-11-08T07:59:59.999Z',
    status: 'NoResponse',
    content: {
      v: 1,
      employeeId: EMPLOYEE,
      weekStart: '2026-10-26',
      days: [
        ...dates.map((date) => day(date, [])),
        // A night shift of Saturday that ends after the change of the clock, on Sunday.
        day('2026-10-31', [
          workday(
            [
              punch('ClockIn', '2026-11-01T04:00:00.000Z'),
              punch('ClockOut', '2026-11-01T12:00:00.000Z'),
            ],
            { effectiveMinutes: 480 },
          ),
        ]),
        day('2026-11-01', []),
      ],
      version: 1,
      chainHead: null,
    },
  });
};

export const tijuana = (dates: string[]): Reply => ({
  status: 200,
  body: {
    items: dates.map((workdayDate) => ({ workdayDate, referenceTimeZone: 'America/Tijuana' })),
    nextCursor: null,
  },
});

/** The clock of every test of UX-024: fixed on Wednesday 16-dic-2026 at 12:00 in Mexico City, and the fake API put away after each. */
export function setUpWeekClock(): void {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(NOW);
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });
}

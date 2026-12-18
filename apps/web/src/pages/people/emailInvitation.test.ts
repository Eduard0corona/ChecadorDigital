import { ApiProblem, type EmployeeView, type InvitationView } from '@jornada/api-client';
import { describe, expect, it } from 'vitest';
import {
  canInviteByEmail,
  canResend,
  emailFailure,
  keepsAttempt,
  keyBodyOf,
  lacksEmail,
  readsAgain,
  refusedWorker,
  showsSupportCode,
  type EmailRequest,
} from './emailInvitation';

const problem = (
  status: number,
  code: string,
  extra: Record<string, unknown> = {},
  retryAfter: string | null = null,
) => new ApiProblem(status, { status, code, ...extra }, retryAfter);

describe('the answers of the API to an invitation by e-mail (07; BLK-F1-009 part 9e-2)', () => {
  it('reads each refusal by its code and reason, never by its text', () => {
    expect(emailFailure(ApiProblem.network(new TypeError('offline')))).toBe('offline');
    expect(emailFailure(problem(503, 'ServiceUnavailable'))).toBe('serverError');
    expect(emailFailure(problem(409, 'Conflict', {}, '2'))).toBe('running');
    expect(emailFailure(problem(409, 'Conflict'))).toBe('applied');
    expect(emailFailure(problem(401, 'Unauthenticated'))).toBe('reauth');
    expect(emailFailure(problem(401, 'ReauthenticationRequired'))).toBe('reauth');
    expect(emailFailure(problem(403, 'Forbidden'))).toBe('forbidden');
    expect(emailFailure(problem(404, 'NotFound'))).toBe('notFound');
    expect(emailFailure(problem(400, 'ValidationFailed'))).toBe('invalid');
    expect(emailFailure(problem(409, 'DpaNotAccepted'))).toBe('dpa');
    // D58: e-mail off in the environment is its own answer, never an error without words.
    expect(emailFailure(problem(422, 'InvitationChannelUnavailable'))).toBe('channelOff');
    expect(emailFailure(problem(422, 'EmployeeKioskOnly'))).toBe('kioskOnly');
    expect(emailFailure(problem(422, 'EmployeeWithoutEmail'))).toBe('withoutEmail');
    expect(emailFailure(problem(422, 'InvitationSentRecently'))).toBe('sentRecently');
    expect(emailFailure(problem(422, 'IdempotencyKeyReused'))).toBe('failed');
    expect(emailFailure(problem(428, 'IdempotencyKeyRequired'))).toBe('failed');

    const state = (reason: string) =>
      emailFailure(problem(409, 'InvalidStateTransition', { reason }));
    expect(state('EmployeeTerminated')).toBe('terminated');
    expect(state('AccountActivated')).toBe('activated');
    expect(state('InvitationRevoked')).toBe('revoked');
    expect(state('InvitationNotByEmail')).toBe('notByEmail');
    expect(state('SomethingNew')).toBe('changed');
    expect(emailFailure(problem(409, 'SomethingElse'))).toBe('failed');
  });

  it('keeps the key only while the request may have arrived or still runs, and never reads again after a 401', () => {
    expect(['offline', 'serverError', 'running'].every((f) => keepsAttempt(f as never))).toBe(true);
    expect(keepsAttempt('channelOff')).toBe(false);
    expect(keepsAttempt('applied')).toBe(false);
    expect(readsAgain('reauth')).toBe(false);
    expect(readsAgain('offline')).toBe(false);
    expect(readsAgain('activated')).toBe(true);
    expect(readsAgain('channelOff')).toBe(true);
    expect(showsSupportCode('failed')).toBe(true);
    expect(showsSupportCode('invalid')).toBe(true);
    expect(showsSupportCode('channelOff')).toBe(false);
  });

  it('names the same request by the same body, so its key is the same, and another one by another', () => {
    const invite: EmailRequest = { kind: 'invite', worker: { employeeId: 'emp-ana', name: 'Ana' } };
    const resend = (...ids: string[]): EmailRequest => ({
      kind: 'resend',
      invitations: ids.map((id) => ({ invitationId: id, employeeId: `emp-${id}`, name: id })),
    });

    expect(JSON.stringify(keyBodyOf(invite))).toBe(JSON.stringify(keyBodyOf({ ...invite })));
    expect(keyBodyOf(invite)).toEqual({ invite: 'emp-ana', channel: 'Email' });
    expect(keyBodyOf(resend('a', 'b'))).toEqual({ resend: ['a', 'b'] });
    expect(keyBodyOf(resend('a'))).not.toEqual(keyBodyOf(resend('b')));
  });

  it('names the worker a refusal is about by the id the problem carries, never by a name of the API', () => {
    const batch: EmailRequest = {
      kind: 'resend',
      invitations: [
        { invitationId: 'inv-1', employeeId: 'emp-1', name: 'Ana López' },
        { invitationId: 'inv-2', employeeId: 'emp-2', name: 'Dora Paz' },
      ],
    };

    expect(
      refusedWorker(
        problem(409, 'InvalidStateTransition', { invitationId: 'inv-2', displayName: 'Otro' }),
        batch,
      )?.name,
    ).toBe('Dora Paz');
    expect(
      refusedWorker(problem(422, 'EmployeeWithoutEmail', { employeeId: 'emp-1' }), batch)?.name,
    ).toBe('Ana López');
    expect(refusedWorker(problem(422, 'InvitationChannelUnavailable'), batch)).toBeNull();
    // A request of one is about that one, whatever the problem carries.
    expect(
      refusedWorker(problem(422, 'InvitationChannelUnavailable'), {
        kind: 'invite',
        worker: { employeeId: 'emp-1', name: 'Ana López' },
      })?.name,
    ).toBe('Ana López');
  });
});

/** A relation in force, with no termination on any day. */
const JOB = {
  id: 'job-1',
  employerId: 'andina',
  employeeNumber: '0042',
  hireDate: '2024-03-01',
  seniorityDate: '2024-03-01',
  terminationDate: null,
  terminationReasonCode: null,
  isTrustedPosition: false,
  payPeriodFrequency: 'Weekly',
} satisfies EmployeeView['employment'];

const employee = (overrides: Partial<EmployeeView> = {}): EmployeeView => ({
  id: 'emp-ana',
  givenNames: 'Ana',
  familyName: 'López',
  secondFamilyName: null,
  displayName: 'Ana López',
  email: 'ana@andina.mx',
  phone: null,
  usesKioskOnly: false,
  curp: null,
  rfc: null,
  nss: null,
  age16Date: null,
  majorityDate: null,
  overtimeRestricted: false,
  status: 'Active',
  employment: JOB,
  assignment: null,
  etag: '"etag-1"',
  ...overrides,
});

describe('who can be invited or sent again by e-mail', () => {
  it('offers the invitation by e-mail in the record to a worker in force with an e-mail who does not mark only at a kiosk', () => {
    expect(canInviteByEmail(employee())).toBe(true);
    expect(lacksEmail(employee())).toBe(false);

    // Without an e-mail, the record says where to add it.
    expect(canInviteByEmail(employee({ email: null }))).toBe(false);
    expect(lacksEmail(employee({ email: '' }))).toBe(true);

    // Neither for whoever marks only at a kiosk, left, is leaving (a termination on a later day) or has no relation.
    for (const person of [
      employee({ usesKioskOnly: true }),
      employee({ status: 'Terminated' }),
      employee({
        employment: { ...JOB, terminationDate: '2099-01-31' },
      }),
      employee({ employment: null }),
    ]) {
      expect(canInviteByEmail(person)).toBe(false);
      expect(lacksEmail({ ...person, email: null })).toBe(false);
    }
  });

  it('sends again by e-mail only an open invitation that went by e-mail, also once its code expired', () => {
    const invitation = (channel: string, status: string): InvitationView => ({
      id: 'inv-1',
      employeeId: 'emp-1',
      displayName: 'Ana López',
      channel,
      status,
      sentAt: '2026-12-01T15:00:00Z',
      expiresAt: '2026-12-08T15:00:00Z',
      activatedAt: null,
      reminderCount: 0,
    });

    expect(canResend(invitation('Email', 'Sent'))).toBe(true);
    expect(canResend(invitation('Email', 'Expired'))).toBe(true);
    expect(canResend(invitation('Email', 'Activated'))).toBe(false);
    expect(canResend(invitation('Email', 'Revoked'))).toBe(false);
    expect(canResend(invitation('Printed', 'Sent'))).toBe(false);
    expect(canResend(invitation('Sms', 'Sent'))).toBe(false);
  });
});

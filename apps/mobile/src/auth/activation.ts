/** What the printed sheet gives (UX-001, RF-ADM-008): the activation code and the employee number, typed or read from the QR. */
export interface InvitationCode {
  code: string;
  employeeNumber: string;
}

/** The answer of `start`: the ticket and, when a one-time password went out, where to look for it. */
export interface StartedActivation {
  /** The activation ticket: pending while there is an OTP to type, verified otherwise. */
  activationId: string;
  /** `Sms` or `Email` when a one-time password went out; null when none was needed. */
  otpChannel: 'Sms' | 'Email' | null;
  /** The end of the mobile (`••21`) or the start of the e-mail (`a•••@example.com`); null without a password. */
  otpDestination: string | null;
}

/** The activation of Jornada.Identity as the screens see it (`POST /api/activation/start` and `/verify-otp`, ADR-IMP-005). */
export interface ActivationClient {
  /** Checks the code and the number, and sends the one-time password when the account needs one. */
  start: (invitation: InvitationCode) => Promise<StartedActivation>;
  /** The verified ticket for the six digits received. */
  verifyOtp: (activationId: string, otp: string) => Promise<string>;
}

/** The code, the number or the one-time password were not right, or they no longer activate (always the same answer, SEC-027). */
export class ActivationInvalidError extends Error {
  constructor() {
    super('The identity host refused the activation.');
    this.name = 'ActivationInvalidError';
  }
}

/** Too many attempts: the identity host asks to wait (07 §1.7, `auth-sensitive`). */
export class ActivationRateLimitedError extends Error {
  constructor() {
    super('Too many activation attempts.');
    this.name = 'ActivationRateLimitedError';
  }
}

/** The prefix of the QR of the printed sheet (`InvitationRules.QrPayload`: `JACT1:{code}:{employeeNumber}`). */
const QR_PREFIX = 'JACT1:';

/**
 * The code and the number of the QR of a printed sheet, or null when the text is not one: `JACT1:`, then the code and the number separated by a
 * colon (the number may not hold one: Organization allows letters, digits, `-`, `_`, `.` and `/`).
 */
export function parseInvitationQr(text: string): InvitationCode | null {
  if (!text.startsWith(QR_PREFIX)) {
    return null;
  }

  const [code, employeeNumber, ...rest] = text.slice(QR_PREFIX.length).split(':');
  return code !== undefined &&
    employeeNumber !== undefined &&
    rest.length === 0 &&
    code.length > 0 &&
    employeeNumber.length > 0
    ? { code, employeeNumber }
    : null;
}

/**
 * The two endpoints of the activation on the issuer (anonymous JSON, never cached). A 422 is `ActivationInvalidError` and a 429
 * `ActivationRateLimitedError`; anything else, a network failure included, is thrown as it comes, for the screen to say "without connection".
 */
export function createActivationClient(issuer: string, fetchImpl: typeof fetch): ActivationClient {
  const base = issuer.endsWith('/') ? issuer.slice(0, -1) : issuer;
  const post = async (path: string, body: unknown): Promise<unknown> => {
    const response = await fetchImpl(`${base}/api/activation/${path}`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
      body: JSON.stringify(body),
      cache: 'no-store',
    });
    if (response.status === 422) {
      throw new ActivationInvalidError();
    }

    if (response.status === 429) {
      throw new ActivationRateLimitedError();
    }

    if (!response.ok) {
      throw new Error(`The activation answered ${String(response.status)}.`);
    }

    return response.json();
  };

  return {
    async start({ code, employeeNumber }) {
      const answer = (await post('start', { code, employeeNumber })) as Partial<StartedActivation>;
      if (typeof answer.activationId !== 'string') {
        throw new Error('The activation answered without a ticket.');
      }

      return {
        activationId: answer.activationId,
        otpChannel:
          answer.otpChannel === 'Sms' || answer.otpChannel === 'Email' ? answer.otpChannel : null,
        otpDestination: typeof answer.otpDestination === 'string' ? answer.otpDestination : null,
      };
    },

    async verifyOtp(activationId, otp) {
      const answer = (await post('verify-otp', { activationId, otp })) as {
        activationId?: unknown;
      };
      if (typeof answer.activationId !== 'string') {
        throw new Error('The activation answered without a ticket.');
      }

      return answer.activationId;
    },
  };
}

/** The `login_hint` that sends the authorization to the page "Activa tu cuenta" with a verified ticket (9d-3). */
export const activationHint = (activationId: string) => `activation:${activationId}`;

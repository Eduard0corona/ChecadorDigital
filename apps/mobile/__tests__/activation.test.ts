import { describe, expect, it, jest } from '@jest/globals';
import {
  ActivationInvalidError,
  ActivationRateLimitedError,
  activationHint,
  createActivationClient,
  parseInvitationQr,
} from '../src/auth/activation';

const answer = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'content-type': status < 300 ? 'application/json' : 'application/problem+json' },
  });

describe('the activation at the identity host (UX-001, RF-ADM-008; 9j-1)', () => {
  it.each([
    ['JACT1:7K3M-9QPX:E-001', { code: '7K3M-9QPX', employeeNumber: 'E-001' }],
    ['JACT1:7K3M9QPX:A/B.C_D-1', { code: '7K3M9QPX', employeeNumber: 'A/B.C_D-1' }],
  ])('reads the code and the number of the QR of a printed sheet (%s)', (text, expected) => {
    expect(parseInvitationQr(text)).toEqual(expected);
  });

  it.each([
    '',
    'JACT1:',
    'JACT1:7K3M-9QPX',
    'JACT1::E-001',
    'JACT1:7K3M-9QPX:',
    'JACT1:A:B:C',
    'JACT2:7K3M-9QPX:E-001',
    'https://example.com',
  ])('refuses a QR that is not of a sheet (%s)', (text) => {
    expect(parseInvitationQr(text)).toBeNull();
  });

  it('starts with the code and the number, and verifies the one-time password, at the issuer and without cache', async () => {
    const fetchImpl = jest
      .fn<typeof fetch>()
      .mockResolvedValueOnce(
        answer({ activationId: 'pending-1', otpChannel: 'Sms', otpDestination: '••21' }),
      )
      .mockResolvedValueOnce(answer({ activationId: 'verified-1' }));
    const client = createActivationClient('https://id.jornada.test/', fetchImpl);

    await expect(client.start({ code: '7k3m 9qpx', employeeNumber: 'e-001' })).resolves.toEqual({
      activationId: 'pending-1',
      otpChannel: 'Sms',
      otpDestination: '••21',
    });
    await expect(client.verifyOtp('pending-1', '123456')).resolves.toBe('verified-1');

    const [startUrl, startInit] = fetchImpl.mock.calls[0] ?? [];
    expect(startUrl).toBe('https://id.jornada.test/api/activation/start');
    expect(startInit?.method).toBe('POST');
    expect(startInit?.cache).toBe('no-store');
    expect(new Headers(startInit?.headers).get('Content-Type')).toBe('application/json');
    expect(JSON.parse(startInit?.body as string)).toEqual({
      code: '7k3m 9qpx',
      employeeNumber: 'e-001',
    });
    const [verifyUrl, verifyInit] = fetchImpl.mock.calls[1] ?? [];
    expect(verifyUrl).toBe('https://id.jornada.test/api/activation/verify-otp');
    expect(JSON.parse(verifyInit?.body as string)).toEqual({
      activationId: 'pending-1',
      otp: '123456',
    });
  });

  it('answers a code that needs no one-time password with a null channel', async () => {
    const fetchImpl = jest
      .fn<typeof fetch>()
      .mockResolvedValue(
        answer({ activationId: 'verified-2', otpChannel: null, otpDestination: null }),
      );

    await expect(
      createActivationClient('https://id.jornada.test', fetchImpl).start({
        code: 'A',
        employeeNumber: 'B',
      }),
    ).resolves.toEqual({ activationId: 'verified-2', otpChannel: null, otpDestination: null });
  });

  it('turns a 422 into ActivationInvalidError and a 429 into ActivationRateLimitedError, and throws anything else as it comes', async () => {
    const fetchImpl = jest
      .fn<typeof fetch>()
      .mockResolvedValueOnce(answer({ code: 'ActivationCodeInvalid' }, 422))
      .mockResolvedValueOnce(answer({ code: 'RateLimited' }, 429))
      .mockResolvedValueOnce(answer({}, 503))
      .mockRejectedValueOnce(new TypeError('Network request failed'))
      .mockResolvedValueOnce(answer({}));
    const client = createActivationClient('https://id.jornada.test', fetchImpl);
    const invitation = { code: '7K3M-9QPX', employeeNumber: 'E-001' };

    await expect(client.start(invitation)).rejects.toBeInstanceOf(ActivationInvalidError);
    await expect(client.verifyOtp('pending-1', '000000')).rejects.toBeInstanceOf(
      ActivationRateLimitedError,
    );
    await expect(client.start(invitation)).rejects.toThrow('The activation answered 503.');
    await expect(client.start(invitation)).rejects.toBeInstanceOf(TypeError);
    await expect(client.start(invitation)).rejects.toThrow(
      'The activation answered without a ticket.',
    );
  });

  it('sends the verified ticket to the authorization as activation:{ticket}', () => {
    expect(activationHint('verified-1')).toBe('activation:verified-1');
  });
});

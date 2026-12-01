import { expect, test } from '@playwright/test';
import { stepOf, totp } from '../support/totp';

// The codes the E2E types are those of a real authenticator app: the test vector of RFC 6238 (appendix B, SHA-1,
// T = 59 s), in 6 digits, with the key written as EnrollAuthenticator shows it (groups of four, lowercase).
test('el TOTP de las pruebas sigue el RFC 6238', () => {
  const key = 'gezd gnbv gy3t qojq gezd gnbv gy3t qojq';
  expect(stepOf(59_000)).toBe(1);
  expect(totp(key, stepOf(59_000))).toBe('287082');
  expect(totp(key, stepOf(1_111_111_109_000))).toBe('081804');
  expect(totp(key, stepOf(20_000_000_000_000))).toBe('353130');
});

import { describe, expect, it } from '@jest/globals';
import { DEVELOPMENT_REDIRECT_URI, parseAppConfig } from '../src/config';

const extra = (jornada: Record<string, unknown>) => ({ jornada });
const release = {
  apiBaseUrl: 'https://api.jornada.test',
  issuer: 'https://id.jornada.test',
  redirectUri: 'https://app.jornada.test/auth/callback',
  variant: 'production',
};

describe('the configuration of the app', () => {
  it('takes HTTPS origins and an App Link, and adds the platform to the version (07 §1.10)', () => {
    expect(parseAppConfig(extra(release), '0.1.0')).toEqual({
      apiBaseUrl: 'https://api.jornada.test',
      issuer: 'https://id.jornada.test',
      redirectUri: 'https://app.jornada.test/auth/callback',
      appVersion: '0.1.0+mobile',
    });
  });

  it.each([
    ['an API over HTTP', { apiBaseUrl: 'http://api.jornada.test' }],
    ['an issuer over HTTP', { issuer: 'http://id.jornada.test' }],
    ['no API', { apiBaseUrl: undefined }],
    ['no redirect', { redirectUri: undefined }],
    ['a redirect that is not a URL', { redirectUri: 'callback' }],
    ['the custom scheme in the release variant', { redirectUri: DEVELOPMENT_REDIRECT_URI }],
  ])('refuses %s', (_, change) => {
    expect(parseAppConfig(extra({ ...release, ...change }), '0.1.0')).toBeNull();
  });

  it('accepts the custom scheme only in a development build', () => {
    const config = parseAppConfig(
      extra({ ...release, redirectUri: DEVELOPMENT_REDIRECT_URI, variant: 'development' }),
      '0.1.0',
    );
    expect(config?.redirectUri).toBe(DEVELOPMENT_REDIRECT_URI);
  });

  it('is null without the configuration or the version', () => {
    expect(parseAppConfig(undefined, '0.1.0')).toBeNull();
    expect(parseAppConfig({}, '0.1.0')).toBeNull();
    expect(parseAppConfig(extra(release), undefined)).toBeNull();
  });
});

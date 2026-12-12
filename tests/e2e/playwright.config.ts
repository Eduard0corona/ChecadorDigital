import { defineConfig, devices } from '@playwright/test';
import { apiUrl } from './support/urls';

/**
 * E2E web tests (11 §2, TST-111; BLK-F0-006). They need Jornada.Identity and Jornada.Api running with HTTPS (launch
 * profile `https`), a migrated database with the BFF client registered and the account of tests/Jornada.E2E.Seed: see
 * tests/e2e/README.md. They are not part of `pnpm -r test`, which needs no backend; CI runs them in the `e2e` job.
 */
export default defineConfig({
  testDir: './specs',
  // One account, one browser: the steps of a sign-in depend on each other and on the state of that account.
  fullyParallel: false,
  workers: 1,
  forbidOnly: process.env.CI !== undefined,
  retries: 0,
  reporter: 'list',
  timeout: 60_000,
  use: {
    baseURL: apiUrl,
    locale: 'es-MX',
    timezoneId: 'America/Mexico_City',
    // The ASP.NET Core development certificate of localhost: never a real host, so no real certificate is skipped.
    ignoreHTTPSErrors: true,
    trace: 'off',
  },
  projects: [
    {
      name: 'chromium',
      use: {
        ...devices['Desktop Chrome'],
        // A Chromium already installed (for example in a container image) instead of `playwright install chromium`.
        launchOptions: { executablePath: process.env.E2E_CHROMIUM_PATH },
      },
    },
  ],
});

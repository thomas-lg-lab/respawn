import { defineConfig, devices } from '@playwright/test';

/**
 * A browser against the image, on an instance that starts empty: `compose.yml` starts both, and
 * CONTRIBUTING.md says how. The tests of a file build on one another (the first account, then
 * the invitations it makes), so they run in order, one worker, and never again on their own: a
 * retry would find the instance no longer empty.
 */
export default defineConfig({
  testDir: './tests',
  globalSetup: './global-setup.ts',
  fullyParallel: false,
  workers: 1,
  retries: 0,
  forbidOnly: !!process.env['CI'],
  timeout: 60_000,
  expect: { timeout: 10_000 },
  reporter: process.env['CI']
    ? [['list'], ['html', { open: 'never' }], ['github']]
    : [['list'], ['html', { open: 'never' }]],
  use: {
    // The app's own port, shared with the tests' container (compose.yml): localhost is a secure
    // context, as the address of a real instance is, so the browser keeps its cookies and copies.
    baseURL: process.env['RESPAWN_URL'] ?? 'http://localhost:8080',
    locale: 'en-US',
    timezoneId: 'UTC',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'] } }],
});

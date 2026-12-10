import { randomBytes } from 'node:crypto';
import type { FullConfig } from '@playwright/test';

/**
 * Draws the administrator's password for the run: the workers, started after, inherit it. Then
 * waits for the app to be ready: it starts at once, and connects to its database and migrates it
 * in the background (`/readyz` answers 200 once done).
 */
export default async function globalSetup(config: FullConfig): Promise<void> {
  process.env['RESPAWN_E2E_ADMIN_PASSWORD'] ??= randomBytes(18).toString('base64url');
  const baseURL = config.projects[0]?.use.baseURL ?? 'http://localhost:8080';
  const deadline = Date.now() + 120_000;
  let last = 'no answer';
  while (Date.now() < deadline) {
    try {
      const response = await fetch(new URL('/readyz', baseURL));
      if (response.ok) return;
      last = `${response.status}`;
    } catch (error) {
      last = error instanceof Error ? error.message : String(error);
    }
    await new Promise((resolve) => setTimeout(resolve, 1000));
  }
  throw new Error(`${baseURL}/readyz did not answer 200 within 120 s (last: ${last})`);
}

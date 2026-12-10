import { randomBytes } from 'node:crypto';
import { join } from 'node:path';

/** The accounts the specs make: names, `example.org` addresses, passwords drawn at each run. */

export interface Person {
  name: string;
  email: string;
  password: string;
}

/** Made at each run and kept nowhere. */
export function person(name: string, email: string): Person {
  return { name, email, password: randomBytes(18).toString('base64url') };
}

/**
 * The administrator, made by the setup project and signed in to again by the others: its
 * password is drawn once for the whole run, by the global setup, and handed down to the workers.
 */
export const admin: Person = {
  name: 'Admin',
  email: 'admin@example.org',
  password: process.env['RESPAWN_E2E_ADMIN_PASSWORD'] ?? '',
};

/**
 * The administrator's session, saved by the setup project in e2e/.auth (gitignored, rewritten at
 * each run), wherever Playwright is started from.
 */
export const adminState = join(__dirname, '..', '.auth', 'admin.json');

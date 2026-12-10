import { randomBytes } from 'node:crypto';
import {
  expect,
  type Browser,
  type BrowserContext,
  type BrowserContextOptions,
  type Locator,
  type Page,
} from '@playwright/test';
import jsQR from 'jsqr';

/** What the specs share: the accounts they make and the steps they take again and again. */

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

/** The administrator's session, saved by the setup project (gitignored, rewritten at each run). */
export const adminState = '.auth/admin.json';

/** The address of an invitation's link on this instance: its path and token, whatever its host. */
export function invitationPath(link: string): string {
  const url = new URL(link);
  return `${url.pathname}${url.hash}`;
}

/** The token after the link's `#`. */
export function tokenOf(link: string): string {
  return new URL(link).hash.slice(1);
}

export async function fillAccountForm(page: Page, who: Person): Promise<void> {
  await page.getByLabel('Display name').fill(who.name);
  await page.getByLabel('E-mail').fill(who.email);
  await page.getByLabel('Password', { exact: true }).fill(who.password);
  await page.getByRole('button', { name: 'Create the account' }).click();
}

/** Signs in with a password at /sign-in, and waits for the home. */
export async function signIn(page: Page, who: Person): Promise<void> {
  await page.goto('/sign-in');
  await page.getByLabel('E-mail').fill(who.email);
  await page.getByLabel('Password', { exact: true }).fill(who.password);
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page).toHaveURL('/');
}

/** A browser with no session, signed in to nothing. */
export async function signedOut(
  browser: Browser,
  options?: BrowserContextOptions,
): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext(options);
  return { context, page: await context.newPage() };
}

/** A browser signed in as the administrator, with the session the setup project saved. */
export async function asAdmin(
  browser: Browser,
  options?: BrowserContextOptions,
): Promise<{ context: BrowserContext; page: Page }> {
  return signedOut(browser, { ...options, storageState: adminState });
}

/** Opens the account menu of the header, where the settings and "Sign out" are. */
export async function openAccountMenu(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Account and settings' }).click();
}

/**
 * What a QR code drawn on the page says, read as a phone's camera would: from its pixels. The
 * code is drawn again in a blank page, which has no content security policy to refuse the image,
 * with the colours the page gave it, and read there.
 */
export async function readQrCode(code: Locator, browser: Browser): Promise<string | null> {
  const drawn = await code.evaluate((svg) => {
    const copy = svg.cloneNode(true) as SVGSVGElement;
    let paper = '#ffffff';
    for (const part of ['paper', 'ink']) {
      const fill = getComputedStyle(svg.querySelector(`.${part}`)!).fill;
      copy.querySelector(`.${part}`)!.setAttribute('fill', fill);
      if (part === 'paper') paper = fill;
    }
    copy.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
    copy.setAttribute('width', '400');
    copy.setAttribute('height', '400');
    return { markup: copy.outerHTML, paper };
  });

  const context = await browser.newContext();
  try {
    const page = await context.newPage();
    const pixels = await page.evaluate(async ({ markup, paper }) => {
      const image = new Image();
      image.src = URL.createObjectURL(new Blob([markup], { type: 'image/svg+xml' }));
      await image.decode();
      // A margin of the paper's colour around it, the quiet zone a reader looks for.
      const canvas = document.createElement('canvas');
      canvas.width = canvas.height = 480;
      const context2d = canvas.getContext('2d')!;
      context2d.fillStyle = paper;
      context2d.fillRect(0, 0, 480, 480);
      context2d.drawImage(image, 40, 40, 400, 400);
      const data = context2d.getImageData(0, 0, 480, 480);
      return { width: data.width, height: data.height, data: Array.from(data.data) };
    }, drawn);
    return jsQR(Uint8ClampedArray.from(pixels.data), pixels.width, pixels.height)?.data ?? null;
  } finally {
    await context.close();
  }
}

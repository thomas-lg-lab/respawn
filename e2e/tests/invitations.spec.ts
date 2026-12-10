import { randomBytes } from 'node:crypto';
import {
  expect,
  test,
  type Browser,
  type BrowserContext,
  type BrowserContextOptions,
  type Locator,
  type Page,
} from '@playwright/test';
import jsQR from 'jsqr';

/**
 * Invitations and sharing, from an empty instance: the first account, the invitations it makes,
 * the guest who comes in through one, what each then sees, and what a used or taken back link
 * says. Each test goes on from the one before it.
 */
test.describe.configure({ mode: 'serial' });

interface Person {
  name: string;
  email: string;
  password: string;
}

/** Made at each run and kept nowhere. */
function person(name: string, email: string): Person {
  return { name, email, password: randomBytes(18).toString('base64url') };
}

const admin = person('Admin', 'admin@example.org');
const guest = person('Guest', 'guest@example.org');
const lea = person('Léa', 'lea@example.org');

/** The address of an invitation's link on this instance: its path and token, whatever its host. */
function invitationPath(link: string): string {
  const url = new URL(link);
  return `${url.pathname}${url.hash}`;
}

/** The token after the link's `#`. */
function tokenOf(link: string): string {
  return new URL(link).hash.slice(1);
}

async function fillAccountForm(page: Page, who: Person): Promise<void> {
  await page.getByLabel('Display name').fill(who.name);
  await page.getByLabel('E-mail').fill(who.email);
  await page.getByLabel('Password', { exact: true }).fill(who.password);
  await page.getByRole('button', { name: 'Create the account' }).click();
}

/** A browser with no session, signed in to nothing. */
async function signedOut(
  browser: Browser,
  options?: BrowserContextOptions,
): Promise<{ context: BrowserContext; page: Page }> {
  const context = await browser.newContext(options);
  return { context, page: await context.newPage() };
}

/**
 * What a QR code drawn on the page says, read as a phone's camera would: from its pixels. The
 * code is drawn again in a blank page, which has no content security policy to refuse the image,
 * with the colours the page gave it, and read there.
 */
async function readQrCode(code: Locator, browser: Browser): Promise<string | null> {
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

let adminContext: BrowserContext;
let adminPage: Page;
let guestContext: BrowserContext;
let guestPage: Page;
let firstLink: string;

test.afterAll(async () => {
  await adminContext?.close();
  await guestContext?.close();
});

test('the first account is made at /sign-in and is the administrator', async ({ browser }) => {
  // The clipboard, to read back the link the administrator copies.
  ({ context: adminContext, page: adminPage } = await signedOut(browser, {
    permissions: ['clipboard-read', 'clipboard-write'],
  }));
  await adminPage.goto('/sign-in');
  await expect(adminPage.getByRole('heading', { name: 'Create the first account' })).toBeVisible();
  await expect(adminPage.getByText('This account will be the administrator.')).toBeVisible();

  await fillAccountForm(adminPage, admin);
  await expect(adminPage).toHaveURL('/');

  await adminPage.goto('/account');
  const identity = adminPage.locator('main [data-identity]');
  await expect(identity.locator('[data-account-name]')).toHaveText(admin.name);
  await expect(identity.locator('[data-account-role]')).toHaveText('Administrator');
});

test('an invitation shows its link and a QR code, and the focus moves to the link', async ({
  browser,
}) => {
  await adminPage.goto('/account/instance');
  await adminPage.getByRole('button', { name: 'Make an invitation' }).click();

  const link = adminPage.locator('[data-invitation-link]');
  await expect(link).toHaveText(/\/invitation#[\w-]+$/);
  await expect(link).toBeFocused();
  firstLink = (await link.textContent())!.trim();

  const code = adminPage.getByRole('img', { name: 'QR code of the invitation link' });
  await expect(code).toBeVisible();
  expect(await readQrCode(code, browser)).toBe(firstLink);
});

test('the link is copied as it is shown', async () => {
  await adminPage.getByRole('button', { name: 'Copy the link' }).click();
  await expect(adminPage.locator('[data-invitation-copied]')).toHaveText('Link copied.');
  expect(await adminPage.evaluate(() => navigator.clipboard.readText())).toBe(firstLink);
});

test('the link is for someone else when signed in, and lets a guest in when signed out', async ({
  browser,
}) => {
  await adminPage.goto(invitationPath(firstLink));
  await expect(adminPage.locator('[data-invitation-signed-in]')).toContainText(
    'this invitation is for someone else',
  );

  ({ context: guestContext, page: guestPage } = await signedOut(browser));
  await guestPage.goto(invitationPath(firstLink));
  await expect(guestPage.locator('[data-invitation-valid]')).toContainText(
    'This invitation lets you create an account on this instance, once, until',
  );
  await fillAccountForm(guestPage, guest);
  await expect(guestPage).toHaveURL('/');
});

test('the guest sees three tabs, no Instance tab, and shares their library', async () => {
  await guestPage.goto('/account');
  const tabs = guestPage.locator('[data-account-tab]');
  await expect(tabs).toHaveText(['Account', 'Libraries', 'Sharing']);
  await expect(guestPage.locator('[data-account-tab="instance"]')).toHaveCount(0);

  await guestPage.goto('/account/instance');
  await expect(guestPage).toHaveURL('/account');

  await guestPage.getByRole('link', { name: 'Sharing' }).click();
  await expect(guestPage).toHaveURL('/account/sharing');
  await expect(guestPage.locator('[data-sharing-members]')).toHaveText('Today: Admin.');

  const library = guestPage.getByRole('switch', { name: 'Library' });
  await expect(library).toHaveAttribute('aria-checked', 'false');
  await library.click();
  await expect(library).toHaveAttribute('aria-checked', 'true');
  await expect(library).not.toHaveAttribute('aria-disabled', 'true');

  await guestPage.reload();
  await expect(guestPage.getByRole('switch', { name: 'Library' })).toHaveAttribute(
    'aria-checked',
    'true',
  );
});

test('a used link says it was used, an unknown one that it does not exist', async ({ browser }) => {
  const { context, page } = await signedOut(browser);
  await page.goto(invitationPath(firstLink));
  await expect(page.locator('[data-invitation-dead]')).toHaveText(
    'This invitation has already been used.',
  );

  await page.goto('/invitation#no-such-invitation');
  await expect(page.locator('[data-invitation-dead]')).toHaveText(
    'This invitation does not exist, or it was taken back.',
  );
  await context.close();
});

test("the administrator's home asks to share once the guest joined, and asks once", async () => {
  await adminPage.goto('/');
  await expect(adminPage.getByRole('heading', { name: 'Guest joined the instance' })).toBeVisible();
  await adminPage.getByRole('button', { name: 'Share my library' }).click();
  await expect(adminPage.locator('[data-share-answered]')).toContainText('Your library is shared.');

  // The question is asked from what the API says of the shares: once it answered, nothing more.
  const shares = adminPage.waitForResponse(
    (response) => new URL(response.url()).pathname === '/api/v1/me/shares' && response.ok(),
  );
  await adminPage.reload();
  await shares;
  await expect(adminPage.locator('[data-share-prompt]')).toHaveCount(0);
});

let laterLink: string;

test('an invitation taken back from the list is gone, and the focus goes to "Make another"', async ({
  playwright,
  baseURL,
}) => {
  await adminPage.goto('/account/instance');
  await adminPage.getByRole('button', { name: 'Make an invitation' }).click();
  const link = adminPage.locator('[data-invitation-link]');
  await expect(link).toHaveText(/\/invitation#[\w-]+$/);
  const listedLink = (await link.textContent())!.trim();

  await adminPage.getByRole('button', { name: 'Make another' }).click();
  await expect(link).not.toHaveText(listedLink);
  await expect(link).toHaveText(/\/invitation#[\w-]+$/);
  laterLink = (await link.textContent())!.trim();

  // The first one is now in the list of those still to be used, the made one apart from it.
  const listed = adminPage.locator('[data-invitations-pending] li');
  await expect(listed).toHaveCount(1);
  await listed.getByRole('button', { name: 'Take back' }).click();
  await expect(listed).toHaveCount(0);
  await expect(adminPage.getByRole('button', { name: 'Make another' })).toBeFocused();

  const api = await playwright.request.newContext({ baseURL });
  const check = await api.post('/api/v1/invitations/check', {
    data: { token: tokenOf(listedLink) },
  });
  expect(check.status()).toBe(404);
  const kept = await api.post('/api/v1/invitations/check', {
    data: { token: tokenOf(laterLink) },
  });
  expect(kept.status()).toBe(200);
  await api.dispose();
});

test('in French, the member list is said as a sentence', async ({ browser }) => {
  const { context, page } = await signedOut(browser);
  await page.goto(invitationPath(laterLink));
  await fillAccountForm(page, lea);
  await expect(page).toHaveURL('/');
  await context.close();

  await adminPage.goto('/account/sharing');
  await adminPage.getByRole('button', { name: 'Account and settings' }).click();
  await adminPage.locator('[data-language-choice="fr"]').click();
  await expect(adminPage.locator('html')).toHaveAttribute('lang', 'fr');
  await expect(adminPage.locator('[data-sharing-members]')).toHaveText(
    'Aujourd’hui : Guest et Léa.',
  );
});

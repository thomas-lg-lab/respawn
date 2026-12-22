import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import {
  acceptInvitation,
  asAdmin,
  checkInvitation,
  fillAccountForm,
  inNewBrowser,
  invitationPath,
  makeInvitation,
  openAccountMenu,
  person,
  pickLanguage,
  readQrCode,
  shownLink,
  signedOut,
} from '../support';

/**
 * Invitations and sharing, on the instance the setup project made: the invitations the
 * administrator makes, the guest who comes in through one, what each then sees, and what a used
 * or taken back link says. Each test goes on from the one before it.
 */
test.describe.configure({ mode: 'serial' });

const guest = person('Guest', 'guest@example.org');
const lea = person('Léa', 'lea@example.org');

let adminContext: BrowserContext;
let adminPage: Page;
let guestContext: BrowserContext;
let guestPage: Page;
let firstLink: string;
let laterLink: string;

test.beforeAll(async ({ browser }) => {
  // The clipboard, to read back the link the administrator copies.
  ({ context: adminContext, page: adminPage } = await asAdmin(browser, {
    permissions: ['clipboard-read', 'clipboard-write'],
  }));
});

test.afterAll(async () => {
  await adminContext?.close();
  await guestContext?.close();
});

test('an invitation shows its link and a QR code, and the focus moves to the link', async ({
  browser,
}) => {
  await adminPage.goto('/account/instance');
  await expect(adminPage.getByRole('button', { name: 'Make an invitation' })).toBeVisible();
  firstLink = await makeInvitation(adminPage);
  await expect(shownLink(adminPage)).toBeFocused();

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

test('the guest sees four tabs, no Instance tab, and shares their library', async () => {
  await guestPage.goto('/account');
  await expect(guestPage.locator('[data-account-tab]')).toHaveText([
    'Account',
    'Libraries',
    'Sharing',
    'API tokens',
  ]);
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
  await expect(library).toHaveAttribute('aria-checked', 'true');
});

test('the administrator sees the guest under Members, and the library they share', async () => {
  await adminPage.goto('/');
  await adminPage
    .getByRole('navigation', { name: 'Main navigation' })
    .getByRole('link', { name: 'Members' })
    .click();
  await expect(adminPage).toHaveURL('/members');
  const guestRow = adminPage.locator('[data-member]', { hasText: 'Guest' });
  await expect(guestRow.locator('[data-shares]')).toHaveText(['Library']);

  await guestRow.getByRole('link', { name: 'Guest' }).click();
  await expect(adminPage.getByRole('heading', { level: 1, name: 'Guest' })).toBeVisible();
  await expect(adminPage).toHaveTitle(/Guest/);
  // The instance reads no store: the library the guest shares has no game.
  await expect(adminPage.locator('[data-empty]')).toHaveText('No game in this library yet.');
});

test('a used link says it was used, an unknown one that it does not exist', async ({ browser }) => {
  await inNewBrowser(browser, async (page) => {
    const dead = page.locator('[data-invitation-dead]');
    await page.goto(invitationPath(firstLink));
    await expect(dead).toHaveText('This invitation has already been used.');

    await page.goto('/invitation#no-such-invitation');
    await expect(dead).toHaveText('This invitation does not exist, or it was taken back.');
  });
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
  expect((await (await shares).json()).ask_to_share).toBeNull();
  await expect(adminPage.locator('[data-share-prompt]')).toHaveCount(0);
});

test('an invitation taken back from the list is gone, and the focus goes to "Make another"', async ({
  playwright,
  baseURL,
}) => {
  await adminPage.goto('/account/instance');
  const listedLink = await makeInvitation(adminPage);
  laterLink = await makeInvitation(adminPage);

  // The first one is now in the list of those still to be used, the made one apart from it.
  const listed = adminPage.locator('[data-invitations-pending] li');
  await expect(listed).toHaveCount(1);
  await listed.getByRole('button', { name: 'Take back' }).click();
  await expect(listed).toHaveCount(0);
  await expect(adminPage.getByRole('button', { name: 'Make another' })).toBeFocused();

  const api = await playwright.request.newContext({ baseURL });
  expect(await checkInvitation(api, listedLink)).toBe(404);
  expect(await checkInvitation(api, laterLink)).toBe(200);
  await api.dispose();
});

test('in French, the member list is said as a sentence', async ({ browser }) => {
  await inNewBrowser(browser, (page) => acceptInvitation(page, laterLink, lea));

  await adminPage.goto('/account/sharing');
  await openAccountMenu(adminPage);
  await pickLanguage(adminPage, 'fr');
  await expect(adminPage.locator('[data-sharing-members]')).toHaveText(
    'Aujourd’hui : Guest et Léa.',
  );

  // The language is kept on the account: back to English for the projects that come after.
  await pickLanguage(adminPage, 'en');
});

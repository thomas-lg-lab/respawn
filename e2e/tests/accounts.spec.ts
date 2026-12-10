import { expect, test, type BrowserContext, type Page } from '@playwright/test';
import {
  admin,
  asAdmin,
  fillAccountForm,
  openAccountMenu,
  person,
  signIn,
  signedOut,
} from './support';

/**
 * Accounts and sessions, after the invitations: signing in and out, registration opened and
 * closed, the other sessions closed, the keyboard alone, and what an account keeps (its time zone,
 * its theme). Each test goes on from the one before it.
 */
test.describe.configure({ mode: 'serial' });

const sam = person('Sam', 'sam@example.org');

let adminContext: BrowserContext;
let adminPage: Page;
let samContext: BrowserContext;
let samPage: Page;

test.beforeAll(async ({ browser }) => {
  ({ context: adminContext, page: adminPage } = await asAdmin(browser));
});

test.afterAll(async () => {
  await adminContext?.close();
  await samContext?.close();
});

test('a visitor is sent to sign in and back where they were going, and an unknown address says it leads nowhere', async ({
  browser,
}) => {
  const { context, page } = await signedOut(browser);
  await page.goto('/account');
  await expect(page).toHaveURL('/sign-in?returnTo=%2Faccount');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.getByLabel('E-mail').fill(admin.email);
  await page.getByLabel('Password', { exact: true }).fill(admin.password);
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page).toHaveURL('/account');

  await page.goto('/no-such-screen');
  await expect(page.getByRole('heading', { name: 'This page does not exist' })).toBeVisible();
  await context.close();
});

test('a wrong password is refused, the right one signs in, and signing out ends the session', async ({
  browser,
}) => {
  const { context, page } = await signedOut(browser);
  await page.goto('/sign-in');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  // Registration is closed: nothing offers to create an account.
  await expect(page.getByRole('button', { name: 'Create an account' })).toHaveCount(0);

  await page.getByLabel('E-mail').fill(admin.email);
  await page.getByLabel('Password', { exact: true }).fill(`${admin.password}-wrong`);
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
  await expect(page.getByRole('alert')).toHaveText(
    'Wrong e-mail or password, or the account is locked for a while.',
  );
  await expect(page).toHaveURL('/sign-in');

  await signIn(page, admin);

  await openAccountMenu(page);
  await page.getByRole('button', { name: 'Sign out', exact: true }).click();
  await expect(page).toHaveURL('/sign-in');
  await page.goto('/');
  await expect(page).toHaveURL(/\/sign-in(\?|$)/);
  await context.close();
});

test('registration opened lets anyone create an account, and closed it no longer does', async ({
  browser,
}) => {
  await adminPage.goto('/account/instance');
  const state = adminPage.locator('[data-registration-state]');
  await expect(state).toHaveText('Registration is closed');
  await adminPage.getByRole('button', { name: 'Open registration' }).click();
  // Asked first: anyone could then come in.
  await expect(adminPage.locator('[data-registration-warning]')).toBeVisible();
  await adminPage.getByRole('button', { name: 'Open it to everyone' }).click();
  await expect(state).toHaveText('Registration is open');

  ({ context: samContext, page: samPage } = await signedOut(browser));
  await samPage.goto('/sign-in');
  await samPage.getByRole('button', { name: 'Create an account' }).click();
  await expect(samPage.getByRole('heading', { name: 'Create an account' })).toBeVisible();
  await fillAccountForm(samPage, sam);
  await expect(samPage).toHaveURL('/');

  await adminPage.getByRole('button', { name: 'Close registration' }).click();
  await expect(state).toHaveText('Registration is closed');

  const { context, page } = await signedOut(browser);
  await page.goto('/sign-in');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Create an account' })).toHaveCount(0);
  await context.close();
});

test('signing out everywhere else closes the other sessions and keeps this one', async ({
  browser,
}) => {
  const { context, page } = await signedOut(browser);
  await signIn(page, sam);
  await page.goto('/account');
  await page.getByRole('button', { name: 'Sign out everywhere else' }).click();
  await expect(page.locator('[data-sessions-closed]')).toHaveText('1 other session closed.');

  await samPage.goto('/account');
  await expect(samPage).toHaveURL('/sign-in?returnTo=%2Faccount');

  await page.reload();
  await expect(page).toHaveURL('/account');
  await context.close();
});

test('signing in with the keyboard alone, the focus then goes to the screen shown', async ({
  browser,
}) => {
  const { context, page } = await signedOut(browser);
  await page.goto('/sign-in');
  const email = page.getByLabel('E-mail');
  await email.focus();
  await page.keyboard.type(sam.email);
  await page.keyboard.press('Tab');
  await expect(page.getByLabel('Password', { exact: true })).toBeFocused();
  await page.keyboard.type(sam.password);
  await page.keyboard.press('Enter');

  await expect(page).toHaveURL('/');
  await expect(page.locator('main')).toBeFocused();
  await context.close();
});

test('the time zone chosen is kept', async () => {
  await adminPage.goto('/account');
  const zones = adminPage.locator('[data-time-zone-list]');
  await zones.selectOption('Europe/Paris');
  await adminPage.getByRole('button', { name: 'Count in this zone' }).click();
  await expect(adminPage.getByRole('button', { name: 'Count in this zone' })).toHaveCount(0);

  await adminPage.reload();
  await expect(adminPage.locator('[data-time-zone-list]')).toHaveValue('Europe/Paris');
});

test('the theme chosen follows the account to another browser', async ({ browser }) => {
  await adminPage.goto('/');
  await openAccountMenu(adminPage);
  await adminPage.locator('[data-theme-choice="dark"]').click();
  await expect(adminPage.locator('html')).toHaveAttribute('data-theme', 'dark');

  const { context, page } = await signedOut(browser);
  await signIn(page, admin);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await context.close();

  // Back to the system's, for the projects that come after.
  await adminPage.locator('[data-theme-choice="system"]').click();
  await expect(adminPage.locator('html')).not.toHaveAttribute('data-theme');
});

test('the language picked before signing in is kept after a reload', async ({ browser }) => {
  const { context, page } = await signedOut(browser);
  await page.goto('/sign-in');
  await page.locator('[data-language-choice="fr"]').click();
  await expect(page.getByRole('heading', { name: 'Connexion' })).toBeVisible();
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('lang', 'fr');
  await expect(page.getByRole('heading', { name: 'Connexion' })).toBeVisible();
  await context.close();
});

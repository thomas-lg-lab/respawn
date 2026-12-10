import { expect, test, type Page } from '@playwright/test';
import { asAdmin, invitationPath, openAccountMenu } from './support';

/**
 * Signing in through a provider, against the test provider of compose.yml ("Mock provider"),
 * whose login page signs in whoever is typed, with the claims typed. Its certificate is signed by
 * the run's own authority, which the app trusts and the browser is told to accept (the
 * `providers` project). Each test goes on from the one before it.
 */
test.describe.configure({ mode: 'serial' });

interface Identity {
  subject: string;
  name: string;
  email: string;
}

const stranger: Identity = { subject: 'stranger', name: 'Stranger', email: 'stranger@example.org' };
const noa: Identity = { subject: 'noa', name: 'Noa', email: 'noa@example.org' };
const adminElsewhere: Identity = {
  subject: 'admin-elsewhere',
  name: 'Admin elsewhere',
  email: 'admin-elsewhere@example.org',
};

/** Signs in on the provider's own page, which then sends the browser back to the app. */
async function signInAtProvider(page: Page, who: Identity): Promise<void> {
  await expect(page).toHaveURL(/^https:\/\/oidc:8443\/default\/authorize/);
  await page.locator('[name="username"]').fill(who.subject);
  await page
    .locator('[name="claims"]')
    .fill(JSON.stringify({ name: who.name, email: who.email, email_verified: true }));
  await page.getByRole('button', { name: 'Sign-in' }).click();
}

const provider = (page: Page) => page.getByRole('link', { name: 'Continue with Mock provider' });

test('an identity with no account is refused while registration is closed', async ({ browser }) => {
  const context = await browser.newContext();
  const page = await context.newPage();
  await page.goto('/sign-in');
  await provider(page).click();
  await signInAtProvider(page, stranger);

  await expect(page).toHaveURL(/\/sign-in\?.*provider_sign_in=registration_closed/);
  await expect(page.getByRole('alert')).toHaveText(
    'This identity has no account here, and registration is closed on this instance.',
  );
  await context.close();
});

test('an invitation lets a newcomer in through the provider, and is then used', async ({
  browser,
}) => {
  const admin = await asAdmin(browser);
  await admin.page.goto('/account/instance');
  await admin.page.getByRole('button', { name: /^Make (an invitation|another)$/ }).click();
  const link = admin.page.locator('[data-invitation-link]');
  await expect(link).toHaveText(/\/invitation#[\w-]+$/);
  const invitation = (await link.textContent())!.trim();
  await admin.context.close();

  const context = await browser.newContext();
  const page = await context.newPage();
  await page.goto(invitationPath(invitation));
  await expect(page.locator('[data-invitation-valid]')).toBeVisible();
  // The invitation is held for the provider's return, never put in an address.
  await provider(page).click();
  await signInAtProvider(page, noa);

  await expect(page).toHaveURL('/');
  await page.goto('/account');
  const identity = page.locator('main [data-identity]');
  await expect(identity.locator('[data-account-name]')).toHaveText(noa.name);
  await expect(identity.locator('[data-account-email]')).toHaveText(noa.email);
  await context.close();

  const later = await browser.newContext();
  const again = await later.newPage();
  await again.goto(invitationPath(invitation));
  await expect(again.locator('[data-invitation-dead]')).toHaveText(
    'This invitation has already been used.',
  );
  await later.close();
});

test('the newcomer signs in again through the provider, with no invitation', async ({
  browser,
}) => {
  const context = await browser.newContext();
  const page = await context.newPage();
  await page.goto('/sign-in');
  await provider(page).click();
  await signInAtProvider(page, noa);

  await expect(page).toHaveURL('/');
  await page.goto('/account');
  await expect(page.locator('main [data-identity] [data-account-name]')).toHaveText(noa.name);
  await context.close();
});

test('an account links the provider from its menu, then signs in with it', async ({ browser }) => {
  const admin = await asAdmin(browser);
  await admin.page.goto('/account');
  await openAccountMenu(admin.page);
  await admin.page.getByRole('link', { name: 'Link Mock provider' }).click();
  await signInAtProvider(admin.page, adminElsewhere);
  await expect(
    admin.page.getByText('The provider is linked: you can now sign in with it too.'),
  ).toBeVisible();

  await openAccountMenu(admin.page);
  await expect(admin.page.getByText('Mock provider is linked to this account')).toBeVisible();
  await admin.context.close();

  const context = await browser.newContext();
  const page = await context.newPage();
  await page.goto('/sign-in');
  await provider(page).click();
  await signInAtProvider(page, adminElsewhere);
  await expect(page).toHaveURL('/');
  await page.goto('/account');
  const identity = page.locator('main [data-identity]');
  await expect(identity.locator('[data-account-name]')).toHaveText('Admin');
  await expect(identity.locator('[data-account-role]')).toHaveText('Administrator');
  await context.close();
});

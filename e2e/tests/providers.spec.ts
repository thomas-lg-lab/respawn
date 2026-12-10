import { expect, test } from '@playwright/test';
import {
  expectSignedInAs,
  inAdminBrowser,
  inNewBrowser,
  invitationPath,
  makeInvitation,
  openAccountMenu,
  providerButton,
  signInAtProvider,
  signInThroughProvider,
  type Identity,
} from '../support';

/**
 * Signing in through a provider, against the test provider of compose.yml ("Mock provider"),
 * whose login page signs in whoever is typed, with the claims typed. Its certificate is signed by
 * the run's own authority, which the app trusts and the browser is told to accept (the
 * `providers` project). Each test goes on from the one before it.
 */
test.describe.configure({ mode: 'serial' });

const stranger: Identity = { subject: 'stranger', name: 'Stranger', email: 'stranger@example.org' };
const noa: Identity = { subject: 'noa', name: 'Noa', email: 'noa@example.org' };
const adminElsewhere: Identity = {
  subject: 'admin-elsewhere',
  name: 'Admin elsewhere',
  email: 'admin-elsewhere@example.org',
};

test('an identity with no account is refused while registration is closed', async ({ browser }) => {
  await inNewBrowser(browser, async (page) => {
    await signInThroughProvider(page, stranger);
    await expect(page).toHaveURL(/\/sign-in\?.*provider_sign_in=registration_closed/);
    await expect(page.getByRole('alert')).toHaveText(
      'This identity has no account here, and registration is closed on this instance.',
    );
  });
});

test('an invitation lets a newcomer in through the provider, and is then used', async ({
  browser,
}) => {
  const invitation = await inAdminBrowser(browser, makeInvitation);

  await inNewBrowser(browser, async (page) => {
    await page.goto(invitationPath(invitation));
    await expect(page.locator('[data-invitation-valid]')).toBeVisible();
    // The invitation is held for the provider's return, never put in an address.
    await providerButton(page).click();
    await signInAtProvider(page, noa);
    await expect(page).toHaveURL('/');
    await expectSignedInAs(page, { name: noa.name, email: noa.email, administrator: false });
  });

  await inNewBrowser(browser, async (page) => {
    await page.goto(invitationPath(invitation));
    await expect(page.locator('[data-invitation-dead]')).toHaveText(
      'This invitation has already been used.',
    );
  });
});

test('the newcomer signs in again through the provider, with no invitation', async ({
  browser,
}) => {
  await inNewBrowser(browser, async (page) => {
    await signInThroughProvider(page, noa);
    await expect(page).toHaveURL('/');
    await expectSignedInAs(page, { name: noa.name });
  });
});

test('an account links the provider from its menu, then signs in with it', async ({ browser }) => {
  await inAdminBrowser(browser, async (page) => {
    await page.goto('/account');
    await openAccountMenu(page);
    await page.getByRole('link', { name: 'Link Mock provider' }).click();
    await signInAtProvider(page, adminElsewhere);
    await expect(
      page.getByText('The provider is linked: you can now sign in with it too.'),
    ).toBeVisible();

    await openAccountMenu(page);
    await expect(page.getByText('Mock provider is linked to this account')).toBeVisible();
  });

  await inNewBrowser(browser, async (page) => {
    await signInThroughProvider(page, adminElsewhere);
    await expect(page).toHaveURL('/');
    await expectSignedInAs(page, { name: 'Admin', administrator: true });
  });
});

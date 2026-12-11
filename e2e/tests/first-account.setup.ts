import { expect, test as setup } from '@playwright/test';
import { admin, adminState, expectSignedInAs, fillAccountForm, signedOut } from '../support';

/**
 * The first account of an empty instance, made at /sign-in: it is the administrator. Its session
 * is saved for the projects that come after, which all start from it.
 */
setup('the first account is made at /sign-in and is the administrator', async ({ browser }) => {
  const { context, page } = await signedOut(browser);
  await page.goto('/sign-in');
  await expect(page.getByRole('heading', { name: 'Create the first account' })).toBeVisible();
  await expect(page.getByText('This account will be the administrator.')).toBeVisible();

  await fillAccountForm(page, admin);
  await expect(page).toHaveURL('/');
  await expectSignedInAs(page, { name: admin.name, email: admin.email, administrator: true });

  await context.storageState({ path: adminState });
  await context.close();
});

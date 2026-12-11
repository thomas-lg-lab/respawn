import { expect, type Page } from '@playwright/test';
import type { Person } from './people';

/** The account's screens: the forms that make an account or sign in, the menu, the identity. */

/** Fills the form that makes an account (/sign-in, an invitation's screen) and sends it. */
export async function fillAccountForm(page: Page, who: Person): Promise<void> {
  await page.getByLabel('Display name').fill(who.name);
  await page.getByLabel('E-mail').fill(who.email);
  await page.getByLabel('Password', { exact: true }).fill(who.password);
  await page.getByRole('button', { name: 'Create the account' }).click();
}

/** Fills the sign-in form, with a password of one's choosing, and sends it. */
export async function fillSignInForm(page: Page, email: string, password: string): Promise<void> {
  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password', { exact: true }).fill(password);
  await page.getByRole('button', { name: 'Sign in', exact: true }).click();
}

/** Signs in with a password at /sign-in, and waits for the home. */
export async function signIn(page: Page, who: Person): Promise<void> {
  await page.goto('/sign-in');
  await fillSignInForm(page, who.email, who.password);
  await expect(page).toHaveURL('/');
}

/** Opens the account menu of the header, where the settings and "Sign out" are. */
export async function openAccountMenu(page: Page): Promise<void> {
  await page.getByRole('button', { name: 'Account and settings' }).click();
}

/** Picks a language in the account menu, which must be open, and waits for the page to speak it. */
export async function pickLanguage(page: Page, language: 'en' | 'fr'): Promise<void> {
  await page.locator(`[data-language-choice="${language}"]`).click();
  await expect(page.locator('html')).toHaveAttribute('lang', language);
}

/** Who the Account screen says is signed in: its name, and its e-mail and role when given. */
export async function expectSignedInAs(
  page: Page,
  who: { name: string; email?: string; administrator?: boolean },
): Promise<void> {
  await page.goto('/account');
  const identity = page.locator('main [data-identity]');
  await expect(identity.locator('[data-account-name]')).toHaveText(who.name);
  if (who.email !== undefined) {
    await expect(identity.locator('[data-account-email]')).toHaveText(who.email);
  }
  const role = identity.locator('[data-account-role]');
  if (who.administrator === true) await expect(role).toHaveText('Administrator');
  if (who.administrator === false) await expect(role).toHaveCount(0);
}

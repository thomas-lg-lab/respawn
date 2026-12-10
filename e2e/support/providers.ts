import { expect, type Page } from '@playwright/test';

/**
 * The test provider of compose.yml ("Mock provider"): its login page signs in whoever is typed,
 * with the claims typed.
 */

export interface Identity {
  /** The subject the provider proves: what the app knows the identity by. */
  subject: string;
  name: string;
  email: string;
}

/** The provider's button, on the sign-in page and an invitation's. */
export function providerButton(page: Page) {
  return page.getByRole('link', { name: 'Continue with Mock provider' });
}

/** Signs in on the provider's own page, which then sends the browser back to the app. */
export async function signInAtProvider(page: Page, who: Identity): Promise<void> {
  await expect(page).toHaveURL(/^https:\/\/oidc:8443\/default\/authorize/);
  await page.locator('[name="username"]').fill(who.subject);
  await page
    .locator('[name="claims"]')
    .fill(JSON.stringify({ name: who.name, email: who.email, email_verified: true }));
  await page.getByRole('button', { name: 'Sign-in' }).click();
}

/** From /sign-in, through the provider and back. */
export async function signInThroughProvider(page: Page, who: Identity): Promise<void> {
  await page.goto('/sign-in');
  await providerButton(page).click();
  await signInAtProvider(page, who);
}

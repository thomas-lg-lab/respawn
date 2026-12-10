import { expect, type APIRequestContext, type Page } from '@playwright/test';
import { fillAccountForm } from './accounts';
import type { Person } from './people';

/** Invitations: making one, opening its link, asking the API about it. */

/** What an invitation's link looks like at its end: its path and its token. */
export const invitationLink = /\/invitation#[\w-]+$/;

/** The address of an invitation's link on this instance: its path and token, whatever its host. */
export function invitationPath(link: string): string {
  const url = new URL(link);
  return `${url.pathname}${url.hash}`;
}

/** The token after the link's `#`. */
export function tokenOf(link: string): string {
  return new URL(link).hash.slice(1);
}

/** The link of the invitation just made, as the Instance tab shows it. */
export function shownLink(page: Page) {
  return page.locator('[data-invitation-link]');
}

/**
 * Makes an invitation in the Instance tab ("Make an invitation", or "Make another" once one was
 * made), going there first if need be, and gives its link once shown.
 */
export async function makeInvitation(page: Page): Promise<string> {
  if (new URL(page.url()).pathname !== '/account/instance') await page.goto('/account/instance');
  const link = shownLink(page);
  const before = (await link.count()) ? (await link.textContent())!.trim() : null;
  await page.getByRole('button', { name: /^Make (an invitation|another)$/ }).click();
  if (before !== null) await expect(link).not.toHaveText(before);
  await expect(link).toHaveText(invitationLink);
  return (await link.textContent())!.trim();
}

/** Opens an invitation's link signed out, makes the account it lets in, and waits for the home. */
export async function acceptInvitation(page: Page, link: string, who: Person): Promise<void> {
  await page.goto(invitationPath(link));
  await fillAccountForm(page, who);
  await expect(page).toHaveURL('/');
}

/** The status the API's check of an invitation answers: 200 while it may be used. */
export async function checkInvitation(api: APIRequestContext, link: string): Promise<number> {
  const response = await api.post('/api/v1/invitations/check', { data: { token: tokenOf(link) } });
  return response.status();
}

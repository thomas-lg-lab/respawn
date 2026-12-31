import { expect, type Page } from '@playwright/test';

/**
 * The library the test sources of compose.yml give (sources.mjs): a Steam account with a few games
 * and a wishlist, described by the store and by IGDB.
 */

/** A game of that library with everything a game's page may show: tags, IGDB's data, a SteamOS rating. */
export const describedGame = 'Emberfall Odyssey';

/**
 * Links the test sources' Steam account to the signed-in account, from the account's screen and
 * through Steam's sign-in, then has its library read. The browser must take the run's certificate
 * (`ignoreHTTPSErrors`): Steam's page is the test sources'.
 */
export async function linkSteamLibrary(page: Page): Promise<void> {
  await page.goto('/account/linked');
  await page.getByRole('link', { name: 'Link my Steam account' }).click();
  await expect(page).toHaveURL(/^https:\/\/steamcommunity\.com\/openid\/login/);
  await page.getByRole('link', { name: 'Sign In' }).click();
  await expect(page.getByText('Your Steam account is linked.')).toBeVisible();

  await page.getByRole('button', { name: 'Sync now' }).click();
  await expect(page.locator('[data-last-sync]')).toContainText('Last successful sync');
}

/**
 * Opens a game of the library by its name, and waits for what the other sources say of it: it comes
 * after the reading, each source in its own time, and the page is not told when.
 */
export async function openDescribedGame(page: Page, name: string): Promise<void> {
  await page.goto('/library');
  const id = await page.locator('[data-game]').filter({ hasText: name }).getAttribute('data-game');
  await expect(async () => {
    await page.goto(`/games/${id}`);
    await expect(page.locator('[data-game-data]')).toBeVisible({ timeout: 2_000 });
    await expect(page.locator('[data-protondb]')).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 45_000 });
}

/**
 * Opens the wishlist once the store's was read and priced: the wishlist is read after the library
 * and priced after that, each on its own schedule, and the screens drawn from it are empty until
 * then. A discounted game of it shows it: its row says so only once it has a price.
 */
export async function openPricedWishlist(page: Page): Promise<void> {
  await expect(async () => {
    await page.goto('/wishlist');
    await expect(
      page.locator('[data-list] [data-price]').locator('[data-lowest], [data-discount]').first(),
    ).toBeVisible({ timeout: 2_000 });
  }).toPass({ timeout: 45_000 });
}

import { expect, test } from '@playwright/test';
import { inAdminBrowser, makeInvitation, readQrCode, shownLink } from '../support';

/**
 * On a phone (the `phone` project: a narrow screen, touch only): each screen fits its width (the
 * instance has no source, so the library's screens are measured empty) and is drawn with nothing
 * its content security policy blocks, the navigation reaches them, and an invitation is made and
 * its code shown to be scanned.
 */

const screens = [
  '/',
  '/library',
  '/time',
  '/next-games',
  '/wishlist',
  '/members',
  '/account',
  '/account/linked',
  '/account/sharing',
  '/account/instance',
];

test('each screen fits the width of a phone, with an empty library, and breaks no content security policy', async ({
  browser,
}) => {
  await inAdminBrowser(browser, async (page) => {
    // The server's header is checked by the backend's tests; only a browser says what it blocked.
    const blocked: string[] = [];
    page.on('console', (message) => {
      if (message.type() === 'error' && message.text().includes('Content Security Policy')) {
        blocked.push(`${page.url()}: ${message.text()}`);
      }
    });
    for (const screen of screens) {
      await page.goto(screen);
      await expect(page.locator('main h1').first()).toBeVisible();
      // Measured once the screen's data came: what it brings may be the wider part.
      await page.waitForLoadState('networkidle');
      const overflow = await page.evaluate(
        () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
      );
      expect(overflow, `${screen} is wider than the screen`).toBeLessThanOrEqual(0);
    }
    expect(blocked).toEqual([]);
  });
});

test('the navigation reaches each screen', async ({ browser }) => {
  await inAdminBrowser(browser, async (page) => {
    await page.goto('/');
    const navigation = page.getByRole('navigation', { name: 'Main navigation' });
    for (const [name, path] of [
      ['Library', '/library'],
      ['Time', '/time'],
      ['Wishlist', '/wishlist'],
      ['Members', '/members'],
      ['Home', '/'],
    ] as const) {
      await navigation.getByRole('link', { name }).click();
      await expect(page).toHaveURL(path);
    }
  });
});

test('an invitation is made on a phone, its link within the screen and its code readable', async ({
  browser,
}) => {
  await inAdminBrowser(browser, async (page) => {
    const link = await makeInvitation(page);
    const box = (await shownLink(page).boundingBox())!;
    expect(box.x + box.width).toBeLessThanOrEqual(page.viewportSize()!.width);

    const code = page.getByRole('img', { name: 'QR code of the invitation link' });
    await code.scrollIntoViewIfNeeded();
    await expect(code).toBeInViewport();
    expect(await readQrCode(code, browser)).toBe(link);
  });
});

import { expect, test, type Page } from '@playwright/test';
import {
  describedGame,
  inAdminBrowser,
  linkSteamLibrary,
  makeInvitation,
  openDescribedGame,
  openPricedWishlist,
  readQrCode,
  shownLink,
} from '../support';

/**
 * On a phone (the `phone` project: a narrow screen, touch only): a Steam library is linked and
 * read, its wishlist read and priced, then each screen fits its width with that library in it, a
 * game's page included, and is drawn with nothing its content security policy blocks, the
 * navigation reaches them, and an invitation is made and its code shown to be scanned.
 */

/** The narrowest phone the screens are made for: narrower than the project's, where a row that is a little too long still fits. */
const narrowest = { viewport: { width: 320, height: 700 } };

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

/**
 * The innermost elements that reach past the screen's right edge, to say which one a failure is
 * about. Not those of a row that scrolls sideways: they are meant to.
 */
function stickingOut(page: Page): Promise<string> {
  return page.evaluate(() => {
    const scrolls = (element: Element) =>
      ['auto', 'scroll'].includes(getComputedStyle(element).overflowX);
    const inScroller = (element: Element) => {
      for (let parent = element.parentElement; parent; parent = parent.parentElement) {
        if (scrolls(parent)) return true;
      }
      return false;
    };
    const past = [...document.querySelectorAll('main *:not(svg, svg *)')].filter(
      (element) =>
        element.getBoundingClientRect().right > document.documentElement.clientWidth + 0.5 &&
        !inScroller(element),
    );
    return past
      .filter((element) => !past.some((other) => other !== element && element.contains(other)))
      .map(
        (element) =>
          `<${element.tagName.toLowerCase()}> "${element.textContent?.trim().slice(0, 40)}"`,
      )
      .join(', ');
  });
}

test('a Steam library is linked from a phone, read, and described by the store and IGDB', async ({
  browser,
}) => {
  test.setTimeout(120_000);
  await inAdminBrowser(
    browser,
    async (page) => {
      await linkSteamLibrary(page);
      await openDescribedGame(page, describedGame);
      await expect(page.getByRole('heading', { level: 1, name: describedGame })).toBeVisible();
      await openPricedWishlist(page);
    },
    { ignoreHTTPSErrors: true },
  );
});

test('each screen fits the width of a phone, with a library, and breaks no content security policy', async ({
  browser,
}) => {
  await inAdminBrowser(
    browser,
    async (page) => {
      // The server's header is checked by the backend's tests; only a browser says what it blocked.
      const blocked: string[] = [];
      page.on('console', (message) => {
        if (message.type() === 'error' && message.text().includes('Content Security Policy')) {
          blocked.push(`${page.url()}: ${message.text()}`);
        }
      });
      // A game's page last, where the test before left it: with its tags, its links and its durations.
      await openDescribedGame(page, describedGame);
      for (const screen of [...screens, new URL(page.url()).pathname]) {
        await page.goto(screen);
        await expect(page.locator('main h1').first()).toBeVisible();
        // Measured once the screen's data came: what it brings may be the wider part.
        await page.waitForLoadState('networkidle');
        const overflow = await page.evaluate(
          () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
        );
        expect(
          overflow,
          `${screen} is wider than the screen: ${await stickingOut(page)}`,
        ).toBeLessThanOrEqual(0);
      }
      expect(blocked).toEqual([]);
    },
    narrowest,
  );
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

import { expect, test } from '@playwright/test';
import { asAdmin, readQrCode } from './support';

/**
 * On a phone (the `phone` project: a narrow screen, touch only): each screen fits its width, the
 * navigation reaches them, and an invitation is made and its code shown to be scanned.
 */

const screens = [
  '/',
  '/library',
  '/time',
  '/next-games',
  '/account',
  '/account/linked',
  '/account/sharing',
  '/account/instance',
];

test('each screen fits the width of a phone', async ({ browser }) => {
  const { context, page } = await asAdmin(browser);
  for (const screen of screens) {
    await page.goto(screen);
    await expect(page.locator('main h1').first()).toBeVisible();
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    expect(overflow, `${screen} is wider than the screen`).toBeLessThanOrEqual(0);
  }
  await context.close();
});

test('the navigation reaches each screen', async ({ browser }) => {
  const { context, page } = await asAdmin(browser);
  await page.goto('/');
  const navigation = page.getByRole('navigation', { name: 'Main navigation' });
  for (const [name, path] of [
    ['Library', '/library'],
    ['Time', '/time'],
    ['Home', '/'],
  ] as const) {
    await navigation.getByRole('link', { name }).click();
    await expect(page).toHaveURL(path);
  }
  await context.close();
});

test('an invitation is made on a phone, its link within the screen and its code readable', async ({
  browser,
}) => {
  const { context, page } = await asAdmin(browser);
  await page.goto('/account/instance');
  await page.getByRole('button', { name: /^Make (an invitation|another)$/ }).click();

  const link = page.locator('[data-invitation-link]');
  await expect(link).toHaveText(/\/invitation#[\w-]+$/);
  const box = (await link.boundingBox())!;
  expect(box.x + box.width).toBeLessThanOrEqual(page.viewportSize()!.width);

  const code = page.getByRole('img', { name: 'QR code of the invitation link' });
  await code.scrollIntoViewIfNeeded();
  await expect(code).toBeInViewport();
  expect(await readQrCode(code, browser)).toBe((await link.textContent())!.trim());
  await context.close();
});

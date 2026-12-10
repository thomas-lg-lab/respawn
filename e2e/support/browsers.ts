import type { Browser, BrowserContext, BrowserContextOptions, Page } from '@playwright/test';
import { adminState } from './people';

/** The browsers a spec opens: each its own cookies and storage, as two people's are. */

export interface OpenBrowser {
  context: BrowserContext;
  page: Page;
}

/** A browser with no session, signed in to nothing. Closing it is the caller's. */
export async function signedOut(
  browser: Browser,
  options?: BrowserContextOptions,
): Promise<OpenBrowser> {
  const context = await browser.newContext(options);
  return { context, page: await context.newPage() };
}

/** A browser signed in as the administrator, with the session the setup project saved. */
export async function asAdmin(
  browser: Browser,
  options?: BrowserContextOptions,
): Promise<OpenBrowser> {
  return signedOut(browser, { ...options, storageState: adminState });
}

/** Takes steps in a browser of their own, signed in to nothing, closed after even when one fails. */
export async function inNewBrowser<T>(
  browser: Browser,
  steps: (page: Page) => Promise<T>,
  options?: BrowserContextOptions,
): Promise<T> {
  const { context, page } = await signedOut(browser, options);
  try {
    return await steps(page);
  } finally {
    await context.close();
  }
}

/** The same, in a browser signed in as the administrator. */
export async function inAdminBrowser<T>(
  browser: Browser,
  steps: (page: Page) => Promise<T>,
  options?: BrowserContextOptions,
): Promise<T> {
  return inNewBrowser(browser, steps, { ...options, storageState: adminState });
}

import { TestBed } from '@angular/core/testing';
import { Leave } from './leave';

describe('Leave', () => {
  afterEach(() => vi.unstubAllGlobals());

  const answers = (reply: () => Promise<unknown>) => {
    vi.stubGlobal('fetch', vi.fn(reply));
    return TestBed.inject(Leave).answers('/library');
  };

  it.each([
    ['the document', 200, true],
    ['a redirect, which the browser gives no status', 0, true],
    ['a proxy whose server is away', 502, false],
  ])('takes %s (%i) for an answer: %s', async (_what, status, expected) => {
    expect(await answers(() => Promise.resolve({ status }))).toBe(expected);
  });

  it('takes a server that cannot be reached for no answer', async () => {
    expect(await answers(() => Promise.reject(new TypeError('Failed to fetch')))).toBe(false);
  });
});

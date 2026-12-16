import { DOCUMENT, Service, inject } from '@angular/core';

/** How long the server is given to answer, in milliseconds. */
const ANSWER_WITHIN = 10_000;

/**
 * Leaves the app as it runs, where a link could not simply be followed: for an address the API
 * answers with a navigation (a sign-in through a provider), once something had to be done first;
 * or for the app itself, loaded anew.
 */
@Service()
export class Leave {
  private readonly document = inject(DOCUMENT);

  to(address: string): void {
    this.document.location.assign(address);
  }

  /**
   * Whether the server gives an address of the app, asked before leaving for it: once left, a
   * server that is away cannot be waited for. A redirect is an answer, a proxy's own sign-in for
   * one, which only a document can follow.
   */
  async answers(address: string): Promise<boolean> {
    try {
      const { status } = await fetch(address, {
        cache: 'no-store',
        redirect: 'manual',
        signal: AbortSignal.timeout(ANSWER_WITHIN),
      });
      return status < 500;
    } catch {
      return false;
    }
  }

  /**
   * Loads again the address shown. `to` would not: the browser takes the address it is on, when
   * it has a `#`, for a move inside the document.
   */
  reload(): void {
    this.document.location.reload();
  }
}

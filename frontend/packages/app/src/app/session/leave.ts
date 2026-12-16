import { DOCUMENT, Service, inject } from '@angular/core';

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
   * Loads again the address shown. `to` would not: the browser takes the address it is on, when
   * it has a `#`, for a move inside the document.
   */
  reload(): void {
    this.document.location.reload();
  }
}

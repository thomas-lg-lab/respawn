import { DOCUMENT, Service, inject } from '@angular/core';

/**
 * Leaves the app for an address the API answers with a navigation (a sign-in through a
 * provider), once something had to be done first: a link that could not simply be followed.
 */
@Service()
export class Leave {
  private readonly document = inject(DOCUMENT);

  to(address: string): void {
    this.document.location.assign(address);
  }
}

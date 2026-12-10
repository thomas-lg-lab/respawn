import { DOCUMENT, Service, inject } from '@angular/core';

/** Where the tab keeps the token while it is away at a provider. */
const KEY = 'respawn.invitation';

/**
 * The invitation's token, kept by this tab while it signs in through a provider: the API sends
 * the browser back to `/invitation` without it, since a token never travels in an address, and
 * the screen reads it here to stay on the invitation (to try again, or to say why it failed).
 *
 * Kept in the tab's session storage, which no other tab reads and which is gone with the tab;
 * read once, and taken off as it is read. Where the browser keeps nothing (storage blocked), the
 * screen comes back without it and says that the link holds no invitation.
 */
@Service()
export class InvitationReturn {
  private readonly storage = inject(DOCUMENT).defaultView?.sessionStorage;

  keep(token: string): void {
    try {
      this.storage?.setItem(KEY, token);
    } catch {
      // Nothing kept: the screen comes back without the token, and says so.
    }
  }

  /** The token kept before leaving for a provider, if any; none is kept after this. */
  take(): string | null {
    try {
      const token = this.storage?.getItem(KEY) ?? null;
      this.storage?.removeItem(KEY);
      return token;
    } catch {
      return null;
    }
  }
}

import { Component, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Banner, Button, Card } from '@respawn/ui';

/**
 * The account's other sessions, and the way to close them: every browser or device signed in
 * to the account but this one is signed out, this one stays signed in.
 */
@Component({
  selector: 'rs-other-sessions',
  imports: [TranslocoDirective, Banner, Button, Card],
  templateUrl: './other-sessions.html',
})
export class OtherSessions {
  /** While the closing asked for is on its way. */
  readonly busy = input(false);
  /** How many sessions the last closing closed; none before one ended. */
  readonly closed = input<number | null>(null);
  /** Why the last closing was refused, as a translation key; none when it was not. */
  readonly failure = input<string | null>(null);

  /** The owner asks to close every other session. */
  readonly signOut = output<void>();

  /** What is said of the last closing, as a translation key. */
  protected readonly said = computed(() => {
    const count = this.closed();
    if (count === null) return null;
    if (count === 0) return 'account.sessions.closedNone';
    return count === 1 ? 'account.sessions.closedOne' : 'account.sessions.closedMany';
  });

  /** Nothing while a closing is on its way: the button waits rather than drops the focus. */
  protected ask(): void {
    if (!this.busy()) this.signOut.emit();
  }
}

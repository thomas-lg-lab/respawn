import { Component, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { Banner, Button, Card } from '@respawn/ui';

/** What the owner answered here: shared, or not now. */
export type ShareAnswer = 'shared' | 'later';

/**
 * Asked once on the home when someone joined the owner's group and the owner shares no
 * library: whether to share it. Once answered, what came of it is said in its place, with the
 * way to the account screen, where every share is set. The focus goes there: the screen does.
 */
@Component({
  selector: 'rs-share-prompt',
  imports: [RouterLink, TranslocoDirective, Banner, Button, Card],
  templateUrl: './share-prompt.html',
})
export class SharePrompt {
  /** The display name of the member who joined last; none once answered. */
  readonly newMember = input<string | null>(null);
  readonly answered = input<ShareAnswer | null>(null);
  /** While the answer is on its way: both buttons wait. */
  readonly busy = input(false);
  /** Why the answer was refused, as a translation key; none when it was not. */
  readonly failure = input<string | null>(null);

  readonly share = output<void>();
  readonly later = output<void>();

  protected answer(which: ShareAnswer): void {
    if (this.busy()) return;
    if (which === 'shared') this.share.emit();
    else this.later.emit();
  }
}

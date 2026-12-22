import { Component, input, linkedSignal, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Button, SearchField } from '@respawn/ui';
import { WISH_MOST, type WishView, wishSent } from '@app/games/next-game';

/**
 * What one feels like playing, in one's own words, sent with Enter or its button; under it, what
 * was understood of the wish sent, and the words that were not. Emptied and sent, the wish is
 * gone.
 */
@Component({
  selector: 'rs-wish-field',
  imports: [TranslocoDirective, Button, SearchField],
  templateUrl: './wish-field.html',
})
export class WishField {
  /** The wish sent, as the address keeps it. */
  readonly wish = input('');
  /** What was understood of it, once the API said. */
  readonly understood = input<WishView | null>(null);

  readonly asked = output<string>();

  protected readonly typed = linkedSignal(() => this.wish());
  protected readonly most = WISH_MOST;

  protected send(event: Event): void {
    event.preventDefault();
    this.asked.emit(wishSent(this.typed()));
  }
}

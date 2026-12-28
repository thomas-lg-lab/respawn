import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Cover, Label } from '@respawn/ui';
import type { WishedView } from '@app/games/wished-game';

/**
 * A wished game in the wishlist's list: its cover, its name, how close it is to the taste, and
 * its price of today with its discount, or that it costs the lowest it was ever seen at. Pressed,
 * it shows its card.
 */
@Component({
  selector: 'rs-wished-row',
  imports: [TranslocoDirective, Cover, Label],
  templateUrl: './wished-row.html',
})
export class WishedRow {
  readonly game = input.required<WishedView>();
  /** Its card is the one shown. */
  readonly chosen = input(false);

  readonly picked = output<void>();
}

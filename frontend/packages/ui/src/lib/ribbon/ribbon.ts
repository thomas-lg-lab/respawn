import { Component, booleanAttribute, input, linkedSignal } from '@angular/core';
import { Heart } from '../heart/heart';

/**
 * The favourite's ribbon: a bookmark hanging from a cover's top edge, near its end corner, with a
 * pixel heart in it. In the heart's colour once the game is a favourite; on the dark scrim, its
 * heart an outline, while it is not. Placed by itself: its container is the cover's box, which
 * says `relative`. Its heart bumps once when the game becomes a favourite while it is shown,
 * never for one that already was. A decoration: what it says is written or heard elsewhere.
 */
@Component({
  selector: 'rs-ribbon',
  imports: [Heart],
  host: {
    'aria-hidden': 'true',
    '[attr.data-filled]': "filled() ? '' : null",
    '[attr.data-bump]': "bump() ? '' : null",
  },
  template: '<rs-heart [filled]="filled()" />',
  styleUrl: './ribbon.css',
})
export class Ribbon {
  /** The game is a favourite. */
  readonly filled = input(false, { transform: booleanAttribute });

  /** It became one since the ribbon was first drawn: what was there already does not bump. */
  protected readonly bump = linkedSignal<boolean, boolean>({
    source: this.filled,
    computation: (filled, previous) => previous !== undefined && filled && !previous.source,
  });
}

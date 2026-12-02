import { Component, booleanAttribute, input } from '@angular/core';

/**
 * The favourite's sign: a heart drawn in pixels, in the heart's colour. Full once the game is a
 * favourite, its outline alone while it is not. A decoration: what it says is written beside it,
 * or is the name of the control it stands in. Sized by its host (`size-icon`, a width).
 */
@Component({
  selector: 'rs-heart',
  host: { 'aria-hidden': 'true', '[attr.data-filled]': "filled() ? '' : null" },
  templateUrl: './heart.html',
  styleUrl: './heart.css',
})
export class Heart {
  /** Full; its outline alone otherwise. */
  readonly filled = input(false, { transform: booleanAttribute });
}

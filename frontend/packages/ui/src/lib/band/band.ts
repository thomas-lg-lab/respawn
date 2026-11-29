import { Component, input, output } from '@angular/core';

/**
 * A band across the top of a card: a wide image, cut to the band's height and fading at its foot
 * into the card's surface, so that what the card puts over its lower part reads as on the card.
 * Over a flat block in a colour made from a hue while the image loads, as a cover's placeholder.
 * A decoration: what it shows is always written in the card. An image that does not load says so
 * (`failed`), for the card to go on without the band.
 */
@Component({
  selector: 'rs-band',
  host: { 'aria-hidden': 'true', '[style.--rs-band-hue]': 'hue()' },
  templateUrl: './band.html',
  styleUrl: './band.css',
})
export class Band {
  /** 0 to 360, on the colour wheel. */
  readonly hue = input.required<number>();
  /** Where the image is. */
  readonly src = input.required<string>();
  /** The image did not load: there is none to show, or it could not be read. */
  readonly failed = output<void>();
}

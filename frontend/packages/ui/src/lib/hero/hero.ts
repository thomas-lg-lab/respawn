import { Component, input, linkedSignal } from '@angular/core';

/**
 * A hero banner: the one game a screen puts forward, on its wide artwork when `art` gives one,
 * darkened on the side of the words, and on a ground made from that game's hue while it loads
 * or where there is none. The ground keeps its colour in both themes, so what stands on it is
 * always drawn as in the dark one. Its words are the screen's, projected; `letter` is a
 * decoration behind them where there is no artwork, kept away from screen readers.
 */
@Component({
  selector: 'rs-hero',
  host: { 'data-theme': 'dark', '[style.--rs-hero-hue]': 'hue()' },
  templateUrl: './hero.html',
  styleUrl: './hero.css',
})
export class Hero {
  /** 0 to 360, on the colour wheel. */
  readonly hue = input.required<number>();
  /** One large letter behind the words, on a wide screen only, where there is no artwork. */
  readonly letter = input('');
  /** Where the game's wide artwork is; none for the ground alone. */
  readonly art = input<string>();

  /** The artwork at `art` did not load; another address is tried again. */
  protected readonly broken = linkedSignal({ source: this.art, computation: () => false });
}

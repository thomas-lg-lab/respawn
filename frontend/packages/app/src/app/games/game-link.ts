import { Directive, booleanAttribute, effect, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { type Origin, cameFrom, cameThroughGame, gamePage } from './game-page';

/**
 * A link to a game's page, carrying the screen it is followed from: `<a [rsGameLink]="id"
 * from="home">`. On a game's page, the link to another game says so (`throughGame`), so that
 * one leads back to the same screen. The rest is a `routerLink`'s.
 */
@Directive({
  selector: 'a[rsGameLink]',
  hostDirectives: [RouterLink],
})
export class GameLink {
  private readonly link = inject(RouterLink);

  /** The game's id. */
  readonly rsGameLink = input.required<string>();
  /** The screen the link stands on, or the one the game's page it stands on came from. */
  readonly from = input.required<Origin>();
  /** The link stands on a game's page. */
  readonly throughGame = input(false, { transform: booleanAttribute });

  constructor() {
    // RouterLink takes its address and its state as properties, not as signals.
    effect(() => {
      this.link.routerLink = gamePage(this.rsGameLink());
      const from = this.from();
      this.link.state = this.throughGame() ? cameThroughGame(from) : cameFrom(from);
    });
  }
}

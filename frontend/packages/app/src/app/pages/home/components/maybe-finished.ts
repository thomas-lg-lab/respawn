import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { type LibraryGame, coverAddress } from '@respawn/data';
import { Button, Card, Cover } from '@respawn/ui';
import { saidCount } from '@app/format/format';
import { coverHue } from '@app/games/game-traits';

/** How many covers of the deck the block shows, the first ones. */
const PEEK = 3;

/**
 * The games that may be finished, as a block of the home: how many, the covers of the first
 * ones, and the way to the deck that asks about each. The home draws it only while one is left.
 */
@Component({
  selector: 'rs-maybe-finished-block',
  imports: [RouterLink, TranslocoDirective, Button, Card, Cover],
  templateUrl: './maybe-finished.html',
})
export class MaybeFinishedBlock {
  readonly games = input.required<readonly LibraryGame[]>();
  readonly language = input.required<string>();

  /** How many games may be finished, as the block's corner says it. */
  protected readonly count = computed(() => saidCount(this.games().length, this.language()));

  protected readonly peek = computed(() =>
    this.games()
      .slice(0, PEEK)
      .map((game) => ({
        id: game.game_id,
        hue: coverHue(game.game_id),
        cover: coverAddress(game.game_id, game.cover_source),
      })),
  );
}

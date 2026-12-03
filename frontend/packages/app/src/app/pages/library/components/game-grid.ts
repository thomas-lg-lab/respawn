import { Component, booleanAttribute, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { type LibraryGame, type StatusValue, coverAddress } from '@respawn/data';
import { Cover, Ribbon, Skeleton } from '@respawn/ui';
import { type SaidPlaytime, saidPlaytime } from '@app/format/format';
import { GameLink } from '@app/games/game-link';
import { coverHue, isMissing } from '@app/games/game-traits';

/** The blocks shown while the games load: whole rows of three, four or six. */
const PLACEHOLDERS = 12;

/**
 * The statuses a tile says: to play, finished and dropped, which only the account gives. Playing
 * and paused are left out even when the account set them by hand: worked out from the sessions,
 * they would mark nearly every game launched, and they say no more than the playtime and the
 * home already do.
 */
const SAID: readonly StatusValue[] = ['to_play', 'finished', 'dropped'];

/** A game as its tile shows it. */
interface Tile {
  readonly id: string;
  /** `null` while no source has named the game. */
  readonly name: string | null;
  readonly hue: number;
  readonly cover: string;
  readonly missing: boolean;
  /** Its playtime in all, `never` for a game never launched, `null` when no store said. */
  readonly total: SaidPlaytime | 'never' | null;
  /** The status the account gave it, if it is one a tile says. */
  readonly said: StatusValue | null;
  /** The account says it is a favourite: a heart on its cover. */
  readonly favourite: boolean;
}

/**
 * The games as covers, one tile each in the order shown: the cover, the title under it and
 * the playtime in all, then the status the account gave the game (to play, finished, dropped);
 * the cover carries a ribbon alone, which makes the game a favourite or not. Three to a row on a phone, as many as fit on a computer. A cover is asked for only once its
 * tile comes near the screen; its placeholder stands until then, and where the game has none.
 * While the games load (`loading`), the same grid holds blocks.
 */
@Component({
  selector: 'rs-game-grid',
  imports: [GameLink, TranslocoDirective, Cover, Ribbon, Skeleton],
  templateUrl: './game-grid.html',
})
export class GameGrid {
  /** The games to show, in their order; none while they load. */
  readonly games = input<readonly LibraryGame[]>([]);
  readonly language = input.required<string>();
  /** The games are on their way: blocks stand where the tiles will. */
  readonly loading = input(false, { transform: booleanAttribute });
  /** The games whose favourite is being changed: their ribbons wait. */
  readonly pending = input<ReadonlySet<string>>(new Set());

  /** A game was made a favourite, or no longer one. */
  readonly favouritePicked = output<{ id: string; favourite: boolean }>();

  protected pick(tile: Tile): void {
    if (this.pending().has(tile.id)) return;
    this.favouritePicked.emit({ id: tile.id, favourite: !tile.favourite });
  }

  protected readonly placeholders = computed(() =>
    this.loading() ? Array.from({ length: PLACEHOLDERS }, (_, index) => index) : [],
  );

  protected readonly tiles = computed(() =>
    this.games().map((game): Tile => {
      const total = game.playtime_seconds;
      const status = game.status;
      return {
        id: game.game_id,
        name: game.name,
        hue: coverHue(game.game_id),
        cover: coverAddress(game.game_id, game.cover_source),
        missing: isMissing(game),
        total: total === null ? null : total === 0 ? 'never' : saidPlaytime(total, this.language()),
        said:
          status !== null && status.set_by === 'hand' && SAID.includes(status.value)
            ? status.value
            : null,
        favourite: game.favourite_since !== null,
      };
    }),
  );
}

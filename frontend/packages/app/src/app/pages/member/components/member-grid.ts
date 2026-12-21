import { Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { type MemberGame, type StatusValue, coverAddress } from '@respawn/data';
import { Cover, Ribbon } from '@respawn/ui';
import { type SaidPlaytime, agoInSentence, saidPlaytime } from '@app/format/format';
import { coverHue } from '@app/games/game-traits';

/** A member's game as its tile shows it: only what the member shares is there. */
interface Tile {
  readonly id: string;
  /** `null` while no source has named the game. */
  readonly name: string | null;
  readonly hue: number;
  readonly cover: string;
  readonly total: SaidPlaytime | null;
  readonly status: StatusValue | null;
  readonly favourite: boolean;
  /** How long ago it was last played, inside a sentence. */
  readonly played: string | null;
}

/**
 * A member's games as covers, in the order given: the cover, the title, the time played, the
 * status and the last session when the member shares them, a ribbon on a favourite. Nothing to
 * press: the games are the member's, and their pages are the account's own.
 */
@Component({
  selector: 'rs-member-grid',
  imports: [TranslocoDirective, Cover, Ribbon],
  templateUrl: './member-grid.html',
})
export class MemberGrid {
  readonly games = input.required<readonly MemberGame[]>();
  readonly language = input.required<string>();
  /** The moment "ago" is counted from. */
  readonly now = input.required<number>();

  protected readonly tiles = computed(() =>
    this.games().map((game): Tile => ({
      id: game.game_id,
      name: game.name,
      hue: coverHue(game.game_id),
      cover: coverAddress(game.game_id),
      total: game.playtime_seconds ? saidPlaytime(game.playtime_seconds, this.language()) : null,
      status: game.status?.value ?? null,
      favourite: game.favourite_since !== null,
      played: game.last_played_at
        ? agoInSentence(game.last_played_at, this.now(), this.language())
        : null,
    })),
  );
}

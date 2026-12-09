import { type LibraryGame, type StatusValue, coverAddress } from '@respawn/data';
import { coverHue } from '@app/games/game-traits';

/**
 * One of the owner's own games, as the account screen draws it to show what each share adds:
 * what a member would see of it with every scope shared. Drawn from the owner's library, with
 * no route of its own; which parts show is the screen's, scope by scope.
 */
export interface PreviewGame {
  readonly id: string;
  readonly name: string | null;
  readonly hue: number;
  readonly cover: string;
  /** Library: the time played, in seconds; none for a game never launched. */
  readonly playtime: number | null;
  /** Opinions: a favourite, and the status set by hand. */
  readonly favourite: boolean;
  readonly statusByHand: StatusValue | null;
  /** Activity: the last session, and the status followed from play. */
  readonly lastPlayedAt: string | null;
  readonly statusFromPlay: StatusValue | null;
}

/**
 * The game that shows the most of what can be shared: a favourite or a status set by hand
 * weighs most, then a session; among equals, the one played last. None for an empty library.
 */
export function previewGame(games: readonly LibraryGame[]): PreviewGame | null {
  let best: LibraryGame | null = null;
  for (const game of games) {
    if (!best || compare(game, best) > 0) best = game;
  }
  if (!best) return null;

  const status = best.status;
  return {
    id: best.game_id,
    name: best.name,
    hue: coverHue(best.game_id),
    cover: coverAddress(best.game_id, best.cover_source),
    playtime: best.playtime_seconds ? best.playtime_seconds : null,
    favourite: best.favourite_since !== null,
    statusByHand: status?.set_by === 'hand' ? status.value : null,
    lastPlayedAt: best.last_played_at,
    statusFromPlay: status?.set_by === 'play' ? status.value : null,
  };
}

function weight(game: LibraryGame): number {
  return (
    (game.favourite_since !== null ? 2 : 0) +
    (game.status?.set_by === 'hand' ? 2 : 0) +
    (game.last_played_at !== null ? 1 : 0)
  );
}

function compare(a: LibraryGame, b: LibraryGame): number {
  return (
    weight(a) - weight(b) ||
    (Date.parse(a.last_played_at ?? '') || 0) - (Date.parse(b.last_played_at ?? '') || 0)
  );
}

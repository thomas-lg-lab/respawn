import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import { libraryKeys, untilNextSync } from '../library/library.queries';
import type { GameLength, NextGameKind, NextGames, SetAside } from '../models/models';

/**
 * What the next games are kept by: none of a kind keeps every one. With a wish, in the owner's
 * words, the games that answer it instead, in their own order.
 */
export interface NextGamesFilter {
  readonly lengths?: readonly GameLength[];
  readonly kinds?: readonly NextGameKind[];
  readonly wish?: string;
}

/**
 * The screen that reads the next games. Each keeps its own answers, so that a game set aside on
 * one is taken out of the other's at once (`setGameAside`) while the one shown keeps it for its
 * line that takes it back.
 */
export type NextGamesReader = 'home' | 'records';

/** The keys of the next games and of the games set aside, under the library's. */
export const nextGamesKeys = {
  part: (reader: NextGamesReader, filter: NextGamesFilter, limit: number) =>
    [
      ...libraryKeys.nextGames,
      reader,
      {
        lengths: [...(filter.lengths ?? [])],
        kinds: [...(filter.kinds ?? [])],
        wish: filter.wish?.trim() ?? '',
      },
      limit,
    ] as const,
  setAside: libraryKeys.setAside,
};

/** The address of the first `limit` next games kept by `filter`. */
function partAddress(filter: NextGamesFilter, limit: number): string {
  const words = new URLSearchParams({ offset: '0', limit: String(limit) });
  for (const length of filter.lengths ?? []) words.append('length', length);
  for (const kind of filter.kinds ?? []) words.append('kind', kind);
  const wish = filter.wish?.trim();
  if (wish) words.set('q', wish);
  return `/library/next-games?${words.toString()}`;
}

/**
 * The server state of the next games: the games proposed to play next, the closest to the
 * account's taste first, and the games set aside from them for a while.
 *
 * The proposals are worked out by the API at each read. Setting one aside does not ask them
 * again: a screen takes the game out of what it shows, and the others keep their place until
 * the next visit, which reads them anew. A sync, and an answer about a game (its status, a
 * favourite), may change them too: both mark them stale.
 */
@Service()
export class NextGameQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /**
   * The first `limit` games proposed, kept by `filter`, with how many there are in all. Marked
   * stale by a game set aside, they are not asked again when the window comes back to the front
   * or the network does: the ones shown keep their place, and the line that takes a game back
   * its own. A sync, or another visit, reads them anew.
   */
  nextGames(reader: NextGamesReader, filter: NextGamesFilter = {}, limit = 10) {
    return queryOptions({
      queryKey: nextGamesKeys.part(reader, filter, limit),
      queryFn: () => this.api.get<NextGames>(partAddress(filter, limit)),
      staleTime: Infinity,
      refetchOnWindowFocus: false,
      refetchOnReconnect: false,
    });
  }

  /**
   * Reads the first `limit` games proposed, unless an answer still fresh is kept, before a screen
   * shows them: it then knows when they are there.
   */
  read(reader: NextGamesReader, filter: NextGamesFilter, limit: number): Promise<NextGames> {
    return this.client.query(this.nextGames(reader, filter, limit));
  }

  /** The games set aside, the last first, each with the day it may be proposed again. */
  setAside() {
    return untilNextSync(nextGamesKeys.setAside, () =>
      this.api.get<SetAside>('/library/set-aside'),
    );
  }

  /**
   * Sets a game aside for a while, or takes that back at once (`aside: false`, an undo). The
   * proposals shown are left as they are, only marked stale; a game set aside is taken out of
   * the ones no screen shows, which another screen would draw before reading them again. The
   * games set aside are asked again.
   */
  setGameAside() {
    return mutationOptions({
      mutationFn: ({ id, aside }: { id: string; aside: boolean }) => this.answer(id, aside),
      onSuccess: async (_, { id, aside }) => {
        if (aside) {
          this.client.setQueriesData<NextGames>(
            { queryKey: libraryKeys.nextGames, type: 'inactive' },
            (told) => told && withoutGame(told, id),
          );
        }
        await this.client.invalidateQueries({
          queryKey: libraryKeys.nextGames,
          refetchType: 'none',
        });
        await this.client.invalidateQueries({ queryKey: nextGamesKeys.setAside });
      },
    });
  }

  /**
   * Puts a game set aside back among the candidates, from the list of the games set aside: the
   * proposals are asked again, and show it where it scores.
   */
  putBack() {
    return mutationOptions({
      mutationFn: (id: string) => this.answer(id, false),
      onSuccess: async () => {
        await this.client.invalidateQueries({ queryKey: libraryKeys.nextGames });
        await this.client.invalidateQueries({ queryKey: nextGamesKeys.setAside });
      },
    });
  }

  private answer(id: string, aside: boolean): Promise<void> {
    const path = `/games/${encodeURIComponent(id)}/set-aside`;
    return aside ? this.api.put<void>(path, null) : this.api.delete<void>(path);
  }
}

/** An answer of the next games without a game just set aside, counted as such. */
function withoutGame(told: NextGames, id: string): NextGames {
  const games = told.games.filter((each) => each.game.game_id !== id);
  if (games.length === told.games.length) return told;
  return { ...told, games, total: told.total - 1, set_aside: told.set_aside + 1 };
}

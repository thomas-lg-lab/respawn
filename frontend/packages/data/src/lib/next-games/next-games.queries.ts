import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import { libraryKeys, untilNextSync } from '../library/library.queries';
import type { GameLength, NextGameKind, NextGames, SetAside } from '../models/models';

/** What the next games are kept by: none of a kind keeps every one. */
export interface NextGamesFilter {
  readonly lengths?: readonly GameLength[];
  readonly kinds?: readonly NextGameKind[];
}

/** The keys of the next games and of the games set aside, under the library's. */
export const nextGamesKeys = {
  part: (filter: NextGamesFilter, limit: number) =>
    [
      ...libraryKeys.nextGames,
      { lengths: [...(filter.lengths ?? [])], kinds: [...(filter.kinds ?? [])] },
      limit,
    ] as const,
  setAside: libraryKeys.setAside,
};

/** The address of the first `limit` next games kept by `filter`. */
function partAddress(filter: NextGamesFilter, limit: number): string {
  const words = new URLSearchParams({ offset: '0', limit: String(limit) });
  for (const length of filter.lengths ?? []) words.append('length', length);
  for (const kind of filter.kinds ?? []) words.append('kind', kind);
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
  nextGames(filter: NextGamesFilter = {}, limit = 10) {
    return queryOptions({
      queryKey: nextGamesKeys.part(filter, limit),
      queryFn: () => this.api.get<NextGames>(partAddress(filter, limit)),
      staleTime: Infinity,
      refetchOnWindowFocus: false,
      refetchOnReconnect: false,
    });
  }

  /** The games set aside, the last first, each with the day it may be proposed again. */
  setAside() {
    return untilNextSync(nextGamesKeys.setAside, () =>
      this.api.get<SetAside>('/library/set-aside'),
    );
  }

  /**
   * Sets a game aside for a while, or takes that back at once (`aside: false`, an undo). The
   * proposals shown are left as they are, only marked stale; the games set aside are asked again.
   */
  setGameAside() {
    return mutationOptions({
      mutationFn: ({ id, aside }: { id: string; aside: boolean }) => this.answer(id, aside),
      onSuccess: async () => {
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

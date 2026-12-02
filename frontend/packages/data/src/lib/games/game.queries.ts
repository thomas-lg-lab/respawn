import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import { libraryKeys } from '../library/library.queries';
import type {
  Credits,
  Game,
  GameCovers,
  GameMonths,
  GameStanding,
  LibraryGame,
  LibraryMonth,
  NotFinished,
  StatusValue,
} from '../models/models';

/**
 * The keys of what the cache holds about one game and one month. They are under the
 * library's: what a sync read changes them too, and the end of a sync marks all of it stale.
 */
export const gameKeys = {
  one: (id: string) => [...libraryKeys.everything, 'game', id] as const,
  months: (id: string) => [...libraryKeys.everything, 'game', id, 'months'] as const,
  month: (month: string) => [...libraryKeys.everything, 'month', month] as const,
  credits: ['credits'] as const,
};

/**
 * The server state of one game as its owner sees it: the game, what was played of it month by
 * month, what else was played in a month, and taking it out of the library or putting it back.
 */
@Service()
export class GameQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /** The game: its record, what the account owns of it, its rank, and whether it was taken out. */
  game(id: string) {
    return queryOptions({
      queryKey: gameKeys.one(id),
      queryFn: () => this.api.get<Game>(`/games/${encodeURIComponent(id)}`),
      staleTime: Infinity,
    });
  }

  /** The months the game was played in, the earliest first, and the time of each. */
  months(id: string) {
    return queryOptions({
      queryKey: gameKeys.months(id),
      queryFn: () => this.api.get<GameMonths>(`/games/${encodeURIComponent(id)}/months`),
      staleTime: Infinity,
    });
  }

  /**
   * The sources the instance credits: IGDB once it is used. Stale at once, so asked again when
   * the tab comes back to the front: the instance may start using IGDB while a tab is open.
   */
  credits() {
    return queryOptions({
      queryKey: gameKeys.credits,
      queryFn: () => this.api.get<Credits>('/credits'),
    });
  }

  /** The games played in a month (`YYYY-MM`), the most played first. */
  month(month: string) {
    return queryOptions({
      queryKey: gameKeys.month(month),
      queryFn: () => this.api.get<LibraryMonth>(`/library/months/${encodeURIComponent(month)}`),
      staleTime: Infinity,
    });
  }

  /**
   * Takes a game its store no longer lists out of the library. The library and its figures
   * no longer count it: all of it is stale.
   */
  takeOut() {
    return mutationOptions({
      mutationFn: (id: string) => this.api.delete<void>(`/library/games/${encodeURIComponent(id)}`),
      onSuccess: () => this.libraryChanged(),
    });
  }

  /** Puts a game taken out back in the library, whether its store lists it again or not. */
  putBack() {
    return mutationOptions({
      mutationFn: (id: string) =>
        this.api.put<void>(`/library/games/${encodeURIComponent(id)}`, null),
      onSuccess: () => this.libraryChanged(),
    });
  }

  /**
   * Chooses the cover the account sees for a game, by its source; null goes back to the game's
   * own. The game takes the answer at once; the library, whose games name their chosen cover,
   * is asked again.
   */
  chooseCover() {
    return mutationOptions({
      mutationFn: ({ id, source }: { id: string; source: string | null }) => {
        const path = `/games/${encodeURIComponent(id)}/cover-choice`;
        return source === null
          ? this.api.delete<GameCovers>(path)
          : this.api.put<GameCovers>(path, { source });
      },
      onSuccess: (covers, { id }) => {
        this.client.setQueryData<Game>(gameKeys.one(id), (game) => game && { ...game, covers });
        return this.client.invalidateQueries({ queryKey: libraryKeys.games });
      },
    });
  }

  /**
   * Sets a game's status by hand; null takes it away, and the game's sessions say it again. With
   * `since`, the status is set with that date: one an earlier read gave, put back. The game takes
   * the answer at once; the library, whose games carry their status, is asked again.
   */
  setStatus() {
    return mutationOptions({
      mutationFn: ({
        id,
        status,
        since,
      }: {
        id: string;
        status: StatusValue | null;
        since?: string;
      }) => {
        const path = `/games/${encodeURIComponent(id)}/status`;
        return status === null
          ? this.api.delete<GameStanding>(path)
          : this.api.put<GameStanding>(path, since ? { status, since } : { status });
      },
      onSuccess: (standing, { id }) => this.standingChanged(id, standing),
    });
  }

  /** Says a game has no end to reach, or takes it back; the same as a status for the rest. */
  setEndless() {
    return mutationOptions({
      mutationFn: ({ id, endless }: { id: string; endless: boolean }) => {
        const path = `/games/${encodeURIComponent(id)}/endless`;
        return endless
          ? this.api.put<GameStanding>(path, null)
          : this.api.delete<GameStanding>(path);
      },
      onSuccess: (standing, { id }) => this.standingChanged(id, standing),
    });
  }

  /**
   * Says a game is a favourite, its "coup de cœur", or takes it back. It changes nothing else the
   * library says, so the answer is written into the game and into the library's games as it is,
   * and nothing is asked again: a heart pressed on a cover of a long library is shown at once.
   * With `since`, a favourite an earlier read gave is put back with its date.
   */
  setFavourite() {
    return mutationOptions({
      mutationFn: ({
        id,
        favourite,
        since,
      }: {
        id: string;
        favourite: boolean;
        since?: string;
      }) => {
        const path = `/games/${encodeURIComponent(id)}/favourite`;
        return favourite
          ? this.api.put<GameStanding>(path, since ? { since } : null)
          : this.api.delete<GameStanding>(path);
      },
      onSuccess: ({ favourite_since }, { id }) => {
        this.client.setQueryData<Game>(
          gameKeys.one(id),
          (game) => game && { ...game, favourite_since },
        );
        this.client.setQueryData<LibraryGame[]>(libraryKeys.games, (games) =>
          games?.map((game) => (game.game_id === id ? { ...game, favourite_since } : game)),
        );
      },
    });
  }

  /**
   * Answers that a game offered as maybe finished is not, with the time played so far; false
   * takes the answer back, and the game is offered again while its time says so; an earlier
   * answer, as a read gave it, is put back as it was.
   */
  setNotFinished() {
    return mutationOptions({
      mutationFn: ({ id, notFinished }: { id: string; notFinished: boolean | NotFinished }) => {
        const path = `/games/${encodeURIComponent(id)}/not-finished`;
        if (notFinished === false) return this.api.delete<GameStanding>(path);
        return this.api.put<GameStanding>(path, notFinished === true ? null : notFinished);
      },
      onSuccess: (standing, { id }) => this.standingChanged(id, standing),
    });
  }

  /** The store lists a game taken out again, and its owner leaves it out: said no more. */
  dismissNotice() {
    return mutationOptions({
      mutationFn: (id: string) =>
        this.api.delete<void>(`/library/removed/${encodeURIComponent(id)}/notice`),
      onSuccess: (_, id) =>
        this.client.invalidateQueries({ queryKey: gameKeys.one(id), exact: true }),
    });
  }

  /**
   * What the account says of a game changed: the game takes it at once; the library, whose games
   * carry it, and the games that may be finished, which it may add or take off, are asked again.
   * The deck reads its own list (`deckKey`), left as it is.
   */
  private async standingChanged(id: string, standing: GameStanding): Promise<void> {
    this.client.setQueryData<Game>(gameKeys.one(id), (game) => game && { ...game, ...standing });
    await Promise.all([
      this.client.invalidateQueries({ queryKey: libraryKeys.games }),
      this.client.invalidateQueries({ queryKey: libraryKeys.maybeFinished }),
    ]);
  }

  private libraryChanged(): Promise<void> {
    return this.client.invalidateQueries({ queryKey: libraryKeys.everything });
  }
}

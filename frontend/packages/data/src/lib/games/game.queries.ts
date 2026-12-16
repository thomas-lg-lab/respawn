import { Service, inject } from '@angular/core';
import {
  QueryClient,
  type QueryFilters,
  mutationOptions,
  queryOptions,
} from '@tanstack/angular-query';
import { Api } from '../api/api';
import { libraryKeys, untilNextSync } from '../library/library.queries';
import type {
  Credits,
  Game,
  GameCovers,
  GameMonths,
  GameStanding,
  LibraryGame,
  LibraryMonth,
  NextGames,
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

/** What an answer of the account takes back: the request that says it is a `DELETE`. */
const TAKEN_BACK = Symbol('taken back');

/**
 * The library's own lists of games, each a row per game: the library, the maybe finished, and
 * the last played.
 */
const GAME_LISTS = [libraryKeys.games, libraryKeys.maybeFinished, libraryKeys.lastPlayed];

/** Every game kept on its own (`gameKeys.one`), whichever it is: its months are not one. */
const EVERY_GAME: QueryFilters = {
  queryKey: [...libraryKeys.everything, 'game'],
  predicate: (query) => query.queryKey.length === gameKeys.one('').length,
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
    return untilNextSync(gameKeys.one(id), () =>
      this.api.get<Game>(`/games/${encodeURIComponent(id)}`),
    );
  }

  /** The months the game was played in, the earliest first, and the time of each. */
  months(id: string) {
    return untilNextSync(gameKeys.months(id), () =>
      this.api.get<GameMonths>(`/games/${encodeURIComponent(id)}/months`),
    );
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
    return untilNextSync(gameKeys.month(month), () =>
      this.api.get<LibraryMonth>(`/library/months/${encodeURIComponent(month)}`),
    );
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
   * own. The answer is written wherever the cache shows the game's cover: the game, the
   * library's lists, the next games, and the close games of the other games kept. Nothing is
   * asked again.
   */
  chooseCover() {
    return mutationOptions({
      mutationFn: ({ id, source }: { id: string; source: string | null }) =>
        this.answer<GameCovers>(id, 'cover-choice', source === null ? TAKEN_BACK : { source }),
      onSuccess: (covers, { id }) => {
        const cover_source = covers.chosen;
        this.patch<Game>({ queryKey: gameKeys.one(id), exact: true }, (game) => ({
          ...game,
          covers,
        }));
        this.patchRows(id, { cover_source });
        this.patch<NextGames>({ queryKey: libraryKeys.nextGames }, (told) => ({
          ...told,
          games: told.games.map((next) =>
            next.game.game_id === id ? { ...next, game: { ...next.game, cover_source } } : next,
          ),
        }));
        this.patch<Game>(EVERY_GAME, (game) => {
          const similar = game.game_data?.similar;
          if (!similar?.some((close) => close.game_id === id)) return undefined;
          return {
            ...game,
            game_data: {
              ...game.game_data!,
              similar: similar.map((close) =>
                close.game_id === id ? { ...close, cover_source } : close,
              ),
            },
          };
        });
      },
    });
  }

  /**
   * Sets a game's status by hand; null takes it away, and the game's sessions say it again. With
   * `since`, the status is set with that date: one an earlier read gave, put back.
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
      }) =>
        this.answer<GameStanding>(
          id,
          'status',
          status === null ? TAKEN_BACK : since ? { status, since } : { status },
        ),
      onSuccess: (standing, { id }) => this.standingChanged(id, standing),
    });
  }

  /** Says a game has no end to reach, or takes it back; the same as a status for the rest. */
  setEndless() {
    return mutationOptions({
      mutationFn: ({ id, endless }: { id: string; endless: boolean }) =>
        this.answer<GameStanding>(id, 'endless', endless ? null : TAKEN_BACK),
      onSuccess: (standing, { id }) => this.standingChanged(id, standing),
    });
  }

  /**
   * Says a game is a favourite, its "coup de cœur", or takes it back. It adds no game to the
   * maybe finished and takes none off: the answer is written where the game is shown. The next
   * games are asked again: a favourite weighs in the taste they are scored against. With
   * `since`, a favourite an earlier read gave is put back with its date.
   */
  setFavourite() {
    return mutationOptions({
      mutationFn: ({ id, favourite, since }: { id: string; favourite: boolean; since?: string }) =>
        this.answer<GameStanding>(
          id,
          'favourite',
          favourite ? (since ? { since } : null) : TAKEN_BACK,
        ),
      onSuccess: (standing, { id }) => {
        this.standingWritten(id, standing);
        this.proposalsChanged();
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
      mutationFn: ({ id, notFinished }: { id: string; notFinished: boolean | NotFinished }) =>
        this.answer<GameStanding>(
          id,
          'not-finished',
          notFinished === false ? TAKEN_BACK : notFinished === true ? null : notFinished,
        ),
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

  /** Says one thing of a game (`/games/{id}/{what}`) with its body, or takes it back. */
  private answer<T>(id: string, what: string, body: unknown): Promise<T> {
    const path = `/games/${encodeURIComponent(id)}/${what}`;
    return body === TAKEN_BACK ? this.api.delete<T>(path) : this.api.put<T>(path, body);
  }

  /**
   * What the account says of a game changed, and with it what may be finished: written where
   * the game is shown, and the games that may be finished, which it may add or take off, are
   * asked again, and so are the next games, which it may add or take off too. The deck reads its
   * own list (`deckKey`), left as it is.
   */
  private async standingChanged(id: string, standing: GameStanding): Promise<void> {
    this.standingWritten(id, standing);
    this.proposalsChanged();
    await this.client.invalidateQueries({ queryKey: libraryKeys.maybeFinished, exact: true });
  }

  /**
   * The taste the next games are scored against, or which games are candidates, changed: they
   * are asked again, and so are the games set aside, which lists candidates only. The answer
   * waits for neither: the server works the proposals out anew, and a key that waited for it
   * would wait for nothing it shows.
   */
  private proposalsChanged(): void {
    void this.client.invalidateQueries({ queryKey: libraryKeys.nextGames });
    void this.client.invalidateQueries({ queryKey: libraryKeys.setAside, exact: true });
  }

  /**
   * The answer is all a game and a row of the library say of the account's standing: written
   * into both as it is. The library is not asked again: a long one is read in pages of 500.
   */
  private standingWritten(id: string, standing: GameStanding): void {
    this.patch<Game>({ queryKey: gameKeys.one(id), exact: true }, (game) => ({
      ...game,
      ...standing,
    }));
    this.patchRows(id, standing);
  }

  /** Writes what changed of a game into its row of each of the library's lists. */
  private patchRows(id: string, change: Partial<LibraryGame>): void {
    for (const key of GAME_LISTS) {
      this.patch<LibraryGame[]>({ queryKey: key, exact: true }, (games) =>
        games.some((game) => game.game_id === id)
          ? games.map((game) => (game.game_id === id ? { ...game, ...change } : game))
          : undefined,
      );
    }
  }

  /**
   * Writes an answer into what the cache holds; `undefined` leaves a query as it is. An answer
   * written is not a reading: each query keeps the moment it was read, and stays stale if the end
   * of a sync made it so. A reading still on its way was asked before the answer and would
   * write over it: it is asked again, and whoever waits for it gets the new one. Its first
   * reading too, which had nothing to write into: `refetchQueries` would leave that one be.
   */
  private patch<T>(filters: QueryFilters, change: (data: T) => T | undefined): void {
    for (const query of this.client.getQueryCache().findAll(filters)) {
      const { dataUpdatedAt, isInvalidated } = query.state;
      const written = this.client.setQueryData<T>(
        query.queryKey,
        (data) => (data === undefined ? undefined : change(data)),
        { updatedAt: dataUpdatedAt },
      );
      if (written !== undefined && isInvalidated) query.invalidate();
    }
    for (const query of this.client
      .getQueryCache()
      .findAll({ ...filters, fetchStatus: 'fetching' })) {
      void query.cancel({ silent: true });
      void query.fetch().catch(() => undefined);
    }
  }

  private libraryChanged(): Promise<void> {
    return this.client.invalidateQueries({ queryKey: libraryKeys.everything });
  }
}

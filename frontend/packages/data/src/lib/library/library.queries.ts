import { Service, inject } from '@angular/core';
import { type QueryKey, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import type {
  Library,
  LibraryGame,
  LibraryHistory,
  LibraryStats,
  LibraryYears,
  MaybeFinished,
  StoreTags,
} from '../models/models';

/** The keys of what the cache holds about the library: all of it under `['library']`. */
export const libraryKeys = {
  everything: ['library'] as const,
  games: ['library', 'games'] as const,
  stats: ['library', 'stats'] as const,
  lastPlayed: ['library', 'last-played'] as const,
  history: ['library', 'history'] as const,
  years: ['library', 'years'] as const,
  storeTags: ['library', 'store-tags'] as const,
  maybeFinished: ['library', 'maybe-finished'] as const,
  /** Every part of the next games, whatever its filters and its length. */
  nextGames: ['library', 'next-games'] as const,
  setAside: ['library', 'set-aside'] as const,
};

/**
 * The key of the deck of maybe finished: the same list, read for one visit of the deck. Outside
 * `['library']`, so that nothing marks it stale or asks it again while the deck is answered.
 */
export const deckKey = ['maybe-finished-deck'] as const;

/**
 * A query whose answer changes when a sync ends or when the other schedules first answer about
 * its games, under `libraryKeys.everything`: read once, then kept until the linked accounts say
 * one of those happened and mark it stale, and never asked again on its own in between.
 */
export function untilNextSync<T, K extends QueryKey>(queryKey: K, queryFn: () => Promise<T>) {
  return queryOptions({ queryKey, queryFn, staleTime: Infinity });
}

/** The most games the API gives in one answer. */
const PAGE = 500;

/** How many of the games played last `lastPlayed` reads. */
const LAST_PLAYED = 12;

/**
 * The server state of the library: its games, its figures, its history and its years. All are
 * kept until a sync ends (`untilNextSync`).
 */
@Service()
export class LibraryQueries {
  private readonly api = inject(Api);

  /**
   * Every game of the library, read page after page. The whole of it is kept here: a screen
   * searches, sorts and filters what it holds, and no two of them ask for the same games twice.
   */
  games() {
    return untilNextSync(libraryKeys.games, async (): Promise<LibraryGame[]> => {
      const games: LibraryGame[] = [];
      for (;;) {
        const page = await this.api.get<Library>(
          `/library?sort=name&offset=${games.length}&limit=${PAGE}`,
        );
        games.push(...page.games);
        // An empty page ends it too: a total that moved meanwhile must not ask for ever.
        if (games.length >= page.total || page.games.length === 0) return games;
      }
    });
  }

  /**
   * The few games played last, the last first: what a screen needs that shows one or two of
   * them without reading the whole library.
   */
  lastPlayed() {
    return untilNextSync(libraryKeys.lastPlayed, async (): Promise<LibraryGame[]> => {
      const page = await this.api.get<Library>(
        `/library?sort=last_played&offset=0&limit=${LAST_PLAYED}`,
      );
      return page.games;
    });
  }

  /** The figures of the library: how many games, how much time, since when it is followed. */
  stats() {
    return untilNextSync(libraryKeys.stats, () => this.api.get<LibraryStats>('/library/stats'));
  }

  /**
   * What was played day by day since the first sync, all of it: the years are counted over
   * the whole, and the latest days are its end.
   */
  history() {
    return untilNextSync(libraryKeys.history, () =>
      this.api.get<LibraryHistory>('/library/history'),
    );
  }

  /**
   * The names of the tags the stores' players gave the games, in each language the store gives:
   * the games carry their tags by key. Read with the games, and marked stale with them.
   */
  storeTags() {
    return untilNextSync(libraryKeys.storeTags, () => this.api.get<StoreTags>('/store-tags'));
  }

  /**
   * The games that may be finished, the last played first: a sync that adds time may add some,
   * and an answer about one takes it off (the game's answers mark this stale).
   */
  maybeFinished() {
    return untilNextSync(libraryKeys.maybeFinished, () => this.readMaybeFinished());
  }

  /**
   * The same list, as the deck answers it: read anew each time the deck opens, never from what
   * an earlier visit or the home kept, then left as it was while the deck is open, the cards not
   * moving under the hand that answers them. Forgotten once the deck is left.
   */
  maybeFinishedDeck() {
    return queryOptions({
      queryKey: deckKey,
      queryFn: () => this.readMaybeFinished(),
      staleTime: Infinity,
      gcTime: 0,
      refetchOnWindowFocus: false,
      refetchOnReconnect: false,
    });
  }

  private async readMaybeFinished() {
    return (await this.api.get<MaybeFinished>('/library/maybe-finished')).games;
  }

  /**
   * What was played year by year: from Steam's Year in Review for the years it covers, and
   * from the syncs for the others. A review imported meanwhile shows at the next sync.
   */
  years() {
    return untilNextSync(libraryKeys.years, () => this.api.get<LibraryYears>('/library/years'));
  }
}

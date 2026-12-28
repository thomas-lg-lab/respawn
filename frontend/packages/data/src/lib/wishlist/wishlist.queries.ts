import { Service, inject } from '@angular/core';
import { queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import { libraryKeys } from '../library/library.queries';
import type { PriceHistory, WishedGame, Wishlist, WishlistSort } from '../models/models';

/** The keys of the wishlist and of the games' prices, under the library's: a sync marks them stale. */
export const wishlistKeys = {
  everything: [...libraryKeys.everything, 'wishlist'] as const,
  list: (sort: WishlistSort, wish: string) =>
    [...libraryKeys.everything, 'wishlist', sort, wish.trim()] as const,
  prices: (gameId: string) => [...libraryKeys.everything, 'prices', gameId] as const,
};

/** The most games the API gives in one answer. */
const PAGE = 500;

/**
 * The server state of the wishlist: the games the account wishes for, each with its price in the
 * account's store country and how close it is to its taste, and the prices a game had.
 *
 * The wishlists and the prices are read by the API once a day: what it answered is kept for the
 * visit, and asked again at the next one.
 */
@Service()
export class WishlistQueries {
  private readonly api = inject(Api);

  /**
   * The wished games in an order, or those that answer a wish, the best answer first: all of
   * them, read page after page.
   */
  wishlist(sort: WishlistSort, wish = '') {
    return queryOptions({
      queryKey: wishlistKeys.list(sort, wish),
      queryFn: async (): Promise<Wishlist> => {
        const games = new Map<string, WishedGame>();
        for (let offset = 0; ; offset += PAGE) {
          const words = new URLSearchParams({ sort, offset: String(offset), limit: String(PAGE) });
          if (wish.trim()) words.set('q', wish.trim());
          const page = await this.api.get<Wishlist>(`/wishlist?${words.toString()}`);
          // By id: an order that moved between two pages may give a game twice.
          for (const game of page.games) games.set(game.id, game);
          if (offset + PAGE >= page.total || page.games.length === 0) {
            return { ...page, offset: 0, games: [...games.values()] };
          }
        }
      },
    });
  }

  /** The prices a game had in the account's store country, the earliest first. */
  prices(gameId: string) {
    return queryOptions({
      queryKey: wishlistKeys.prices(gameId),
      queryFn: () => this.api.get<PriceHistory>(`/games/${encodeURIComponent(gameId)}/prices`),
    });
  }
}

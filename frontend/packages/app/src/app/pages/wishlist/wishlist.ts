import { Component, computed, inject, linkedSignal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LibraryQueries, WishlistQueries, type WishlistSort } from '@respawn/data';
import { Label, Pill, PillGroup, Placeholder, Skeleton } from '@respawn/ui';
import { injectQuery, keepPreviousData } from '@tanstack/angular-query';
import { map } from 'rxjs';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { WishField } from '@app/components/wish-field/wish-field';
import { injectAccountZone } from '@app/format/account-zone';
import { agoInSentence } from '@app/format/format';
import { tagNames, wishSent, wishView } from '@app/games/next-game';
import { WISHLIST_SORTS, wishedView, wishlistSort } from '@app/games/wished-game';
import { LanguageSetting } from '@app/i18n/language';
import { WishedCard } from './components/wished-card';
import { WishedRow } from './components/wished-row';

/** The word of the address that keeps the order. */
const SORT_WORD = 'sort';

/** The word of the address that keeps what one feels like playing. */
const WISH_WORD = 'q';

/**
 * The games the account wishes for, from the wishlists of its stores: a list on one side, the
 * closest to its taste first, or the biggest discount, or as it ordered them; on the other, the
 * card of the game chosen, with the prices it had and why it is for the account. A wish keeps the
 * games that answer it. On a phone the card opens under its game.
 */
@Component({
  selector: 'rs-wishlist',
  imports: [
    TranslocoDirective,
    Label,
    Pill,
    PillGroup,
    Placeholder,
    Skeleton,
    QueryFailure,
    WishField,
    WishedCard,
    WishedRow,
  ],
  templateUrl: './wishlist.html',
})
export class Wishlist {
  private readonly queries = inject(WishlistQueries);
  private readonly library = inject(LibraryQueries);
  private readonly language = inject(LanguageSetting);
  private readonly zone = injectAccountZone();
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  protected readonly sorts = WISHLIST_SORTS;
  protected readonly now = Date.now();

  /** The order, as the address says it: kept there, so the way back finds it again. */
  protected readonly sort = toSignal(
    this.route.queryParamMap.pipe(map((words) => wishlistSort(words.get(SORT_WORD)))),
    { initialValue: wishlistSort(this.route.snapshot.queryParamMap.get(SORT_WORD)) },
  );

  /** What one feels like playing, as the address says it. */
  protected readonly wish = toSignal(
    this.route.queryParamMap.pipe(map((words) => wishSent(words.get(WISH_WORD)))),
    { initialValue: wishSent(this.route.snapshot.queryParamMap.get(WISH_WORD)) },
  );

  protected readonly wishlist = injectQuery(() => ({
    ...this.queries.wishlist(this.sort(), this.wish()),
    placeholderData: keepPreviousData,
  }));

  /** The names of the stores' tags: a reason or a wish may name them. */
  private readonly storeTags = injectQuery(() => this.library.storeTags());

  protected readonly views = computed(() => {
    const names = tagNames(this.storeTags.data());
    const language = this.language.current();
    const zone = this.zone();
    return (this.wishlist.data()?.games ?? []).map((game) =>
      wishedView(game, names, language, zone),
    );
  });

  /** What was understood of the wish, once the answer to this one is read. */
  protected readonly understood = computed(() => {
    const said = this.wishlist.data()?.wish;
    if (!said || !this.wish() || this.wishlist.isPlaceholderData()) return null;
    return wishView(said, tagNames(this.storeTags.data()), this.language.current());
  });

  /** The game whose card is shown: the first one, until another is picked. */
  private readonly picked = linkedSignal<readonly unknown[], string | null>({
    source: () => [this.sort(), this.wish()],
    computation: () => null,
  });
  protected readonly chosen = computed(() => {
    const views = this.views();
    return views.find((view) => view.id === this.picked()) ?? views[0] ?? null;
  });

  protected readonly prices = injectQuery(() => ({
    ...this.queries.prices(this.chosen()?.id ?? ''),
    enabled: !!this.chosen(),
  }));

  /** When the wishlists were last read, as long ago as it was. */
  protected readonly readAgo = computed(() => {
    const readAt = this.wishlist.data()?.read_at;
    return readAt ? agoInSentence(readAt, this.now, this.language.current()) : null;
  });

  /**
   * What the page says when the list is empty: no wishlist was read yet, the wishlists hold no
   * game, or no game answers the wish.
   */
  protected readonly emptyKind = computed<'unread' | 'none' | 'wish' | null>(() => {
    const told = this.wishlist.data();
    if (!told || told.games.length) return null;
    if (!told.read_at) return 'unread';
    return this.wish() && told.wished ? 'wish' : 'none';
  });

  protected pickSort(sort: WishlistSort): void {
    this.choose({ [SORT_WORD]: sort === 'fit' ? null : sort });
  }

  /** A wish sent: the games that answer it; an empty one brings the whole wishlist back. */
  protected ask(wish: string): void {
    if (wish === this.wish()) return;
    this.choose({ [WISH_WORD]: wish || null });
  }

  protected pick(id: string): void {
    this.picked.set(id);
  }

  private choose(words: Record<string, string | null>): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: words,
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }
}

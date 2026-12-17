import { Location } from '@angular/common';
import {
  Component,
  ElementRef,
  Injector,
  type Signal,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, NavigationEnd, type ParamMap, Router, RouterLink } from '@angular/router';
import { filter, map, scan } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import { GameQueries, LibraryQueries, Waiting, readAt } from '@respawn/data';
import { Banner, Button, Placeholder, Skeleton } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { readChoice, writeChoice } from '@respawn/util';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { withoutSaidOnce } from '@app/session/said-once';
import { formatCount, saidCount } from '@app/format/format';
import { LanguageSetting } from '@app/i18n/language';
import { handFocusOver } from '@app/layout/screen-focus';
import { GameGrid } from './components/game-grid';
import { GameTable } from './components/game-table';
import type { FilterChoice, FilterChoices } from './components/filter-menu';
import { LibraryToolbar } from './components/library-toolbar';
import {
  LIBRARY_SEARCH,
  LIBRARY_SORT,
  type LibraryFilters,
  type LibrarySort,
  type LibraryView,
  VIEWS,
  LENGTHS,
  STATUSES,
  askedFilters,
  askedSort,
  favouriteCount,
  filterCounts,
  filterWords,
  kept,
  lengthCounts,
  longestPlaytime,
  sorted,
  statusCounts,
  storeTagCounts,
  storeTagName,
  tagCounts,
  withFavourites,
  withLengths,
  withStatuses,
  withStoreTags,
  withTags,
} from '@app/games/game-list';
import { letters, matching } from '@app/games/title-search';

/** How many games a "show more" adds: a list of a thousand rows is not drawn at once. */
const STEP = 100;

/** Where this browser keeps how the library is shown. */
const VIEW_KEY = 'respawn.library-view';

/** Under this name, the entry of the browser's history keeps how many steps its list showed. */
const STEPS_KEPT = 'librarySteps';

/** The steps an entry of the history kept, one for an entry that kept none. */
function keptSteps(state: unknown): number {
  const steps = (state as Record<string, unknown> | null)?.[STEPS_KEPT];
  return typeof steps === 'number' && Number.isInteger(steps) && steps > 1 ? steps : 1;
}

/** The title an address asks for, or none when it is made of nothing the search reads. */
function searched(asked: string | null): string {
  return asked !== null && letters(asked) > 0 ? asked.trim() : '';
}

/**
 * The library, as covers or as a list: every game of the linked accounts, filtered and sorted
 * here, in the browser, which holds the whole of it, and narrowed to the title the header's
 * search asked for. How it is shown is kept in this browser, a phone and a computer each
 * their own. The home says how the library gets there and where its sync stands; this screen
 * only shows what was read.
 */
@Component({
  selector: 'rs-library',
  imports: [
    RouterLink,
    TranslocoDirective,
    Banner,
    Button,
    Placeholder,
    QueryFailure,
    Skeleton,
    GameGrid,
    GameTable,
    LibraryToolbar,
  ],
  templateUrl: './library.html',
})
export class Library {
  private readonly queries = inject(LibraryQueries);
  private readonly gameQueries = inject(GameQueries);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly location = inject(Location);
  private readonly language = inject(LanguageSetting);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);

  protected readonly currentLanguage = this.language.current;
  protected readonly placeholders = [0, 1, 2, 3, 4, 5, 6, 7];
  protected readonly games = injectQuery(() => this.queries.games());
  /**
   * The names of the stores' tags, asked once a game bears one: while they are not read, a tag
   * is shown by its key.
   */
  private readonly storeTagNames = injectQuery(() => ({
    ...this.queries.storeTags(),
    enabled: (this.games.data() ?? []).some((game) => game.store_tags.length > 0),
  }));
  private readonly settingFavourite = injectMutation(() => this.gameQueries.setFavourite());
  /** The games whose ribbon was pressed and the API has not answered: each waits for its own. */
  protected readonly favouritesSent = new Waiting();
  /** A ribbon's press the API refused, whichever: said until the next press, filter or view. */
  protected readonly favouriteRefused = signal(false);

  /**
   * Makes a game a favourite, or no longer one, from its cover. Pressed again before the API
   * answered, it waits: two requests on their way could be kept in either order.
   */
  protected setFavourite(change: { id: string; favourite: boolean }): void {
    if (this.favouritesSent.has(change.id)) return;
    this.favouriteRefused.set(false);
    void this.favouritesSent.during(change.id, () =>
      this.settingFavourite.mutateAsync(change).catch(() => this.favouriteRefused.set(true)),
    );
  }

  /** "Ago" is counted from the moment the games were read, so it follows each new reading. */
  protected readonly now = readAt(this.games);

  /**
   * What is searched: the title on the address, which the header's search wrote there. It
   * stays on it, so a reload or a copy of the address shows the same games. A title made of
   * nothing the search reads (spaces, signs) is no search.
   */
  protected readonly search = this.asked((words) => searched(words.get(LIBRARY_SEARCH)));
  /**
   * The filters and the order, on the address too: the filter of the row, the genres and themes
   * (as the game database names them) and the stores' tags a game bears all of, the lengths and
   * the statuses it has one of, whether it is a favourite. A game's page leads here with one of
   * its genres. A title searched from the header writes none of them: every game that bears it
   * is shown, since a filter left on would hide the very game that was asked for. Clearing the
   * search asks for nothing new: they stay. When the browser's history leads back, each address
   * shows what it said.
   */
  protected readonly filters = this.asked(askedFilters);
  protected readonly sort = this.asked((words) => askedSort(words.get(LIBRARY_SORT)));
  protected readonly view = signal<LibraryView>(readChoice(VIEW_KEY, VIEWS) ?? 'covers');
  /**
   * Each navigation that ends here: a title searched again from the header leaves the address
   * as it was, and still shows the first games that bear it.
   */
  private readonly arrivals = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      scan((count) => count + 1, 0),
    ),
    { initialValue: 0 },
  );
  /**
   * How many steps of the list are shown: what the entry of the history says, read again at
   * each arrival. A list asked for anew is an entry that says nothing, so one step; the way
   * back from a game is the entry that was left, with the steps it had.
   */
  private readonly steps = linkedSignal({
    source: () =>
      [this.search(), JSON.stringify(this.filters()), this.sort(), this.arrivals()].join('\n'),
    computation: () => keptSteps(this.location.getState()),
  });

  /** How many games the library holds, in the reader's language, and whether that is one. */
  protected readonly owned = computed(() =>
    saidCount(this.games.data()?.length ?? 0, this.language.current()),
  );

  /** What the search keeps: everything else narrows it. */
  private readonly found = computed(() => matching(this.games.data() ?? [], this.search()));
  /**
   * What the tags, the favourites, the statuses and the lengths keep of it: the filters count among
   * these.
   */
  protected readonly counts = computed(() => {
    const { tags, storeTags, favourites, statuses, lengths } = this.filters();
    return filterCounts(
      withLengths(
        withStatuses(
          withFavourites(withStoreTags(withTags(this.found(), tags), storeTags), favourites),
          statuses,
        ),
        lengths,
      ),
    );
  });
  /** What the filter keeps; then the tags; then the statuses and the lengths: the list. */
  private readonly filtered = computed(() => kept(this.found(), this.filters().filter));
  /** The games of the filter and the tags, before the favourites narrow them: what their count counts. */
  private readonly beforeFavourites = computed(() =>
    withStoreTags(withTags(this.filtered(), this.filters().tags), this.filters().storeTags),
  );
  private readonly tagged = computed(() =>
    withFavourites(this.beforeFavourites(), this.filters().favourites),
  );
  /** How many favourites the other filters keep: the toggle's count, whether it is on or off. */
  protected readonly favouritesCount = computed(() =>
    formatCount(
      favouriteCount(
        withLengths(
          withStatuses(this.beforeFavourites(), this.filters().statuses),
          this.filters().lengths,
        ),
      ),
      this.language.current(),
    ),
  );
  /**
   * The tagged games of the statuses picked, and those of the lengths picked: each is what the
   * other's menu counts among. A game has one of each, so a menu's picks never narrow its own
   * counts.
   */
  private readonly ofStatuses = computed(() =>
    withStatuses(this.tagged(), this.filters().statuses),
  );
  private readonly ofLengths = computed(() => withLengths(this.tagged(), this.filters().lengths));
  private readonly narrowed = computed(() =>
    withLengths(this.ofStatuses(), this.filters().lengths),
  );

  private readonly listed = computed(() =>
    sorted(this.narrowed(), this.sort(), this.language.current()),
  );

  /** Each name of the stores' tags, by key, in each language the store gave. */
  private readonly namesByKey = computed(
    () =>
      new Map((this.storeTagNames.data()?.tags ?? []).map((tag) => [tag.key, tag.names] as const)),
  );
  /**
   * What each menu offers, with how many games the other filters keep for each choice: the
   * genres and the themes the games listed bear, the picked ones first; the stores' tags,
   * named in the reader's language; the lengths, counted among the statuses picked, and the
   * statuses among the lengths picked: a game has one of each, so a menu's picks never narrow
   * its own counts.
   */
  protected readonly choices = computed<FilterChoices>(() => {
    const language = this.language.current();
    const { tags, storeTags, lengths, statuses } = this.filters();
    const names = this.namesByKey();
    const name = (key: string) => storeTagName(key, names, language);
    const ofTags = (kind: 'genres' | 'themes'): FilterChoice[] =>
      tagCounts(this.narrowed(), this.games.data() ?? [], kind, tags, language).map((each) => ({
        id: each.tag,
        label: each.tag,
        count: formatCount(each.count, language),
        picked: tags.includes(each.tag),
      }));
    const lengthsKept = lengthCounts(this.ofStatuses());
    const statusesKept = statusCounts(this.ofLengths());
    return {
      genres: ofTags('genres'),
      themes: ofTags('themes'),
      tags: storeTagCounts(this.narrowed(), storeTags, language, name).map((each) => ({
        id: each.tag,
        label: name(each.tag),
        count: formatCount(each.count, language),
        picked: storeTags.includes(each.tag),
      })),
      lengths: LENGTHS.map((id) => ({
        id,
        label: id,
        count: formatCount(lengthsKept[id], language),
        picked: lengths.includes(id),
      })),
      statuses: STATUSES.map((id) => ({
        id,
        label: id,
        count: formatCount(statusesKept[id], language),
        picked: statuses.includes(id),
      })),
    };
  });
  /** How many games the list holds, as a phone's menu says it on its last button. */
  protected readonly listedCount = computed(() => ({
    ...saidCount(this.listed().length, this.language.current()),
    none: this.listed().length === 0,
  }));
  protected readonly shown = computed(() => this.listed().slice(0, this.steps() * STEP));
  protected readonly more = computed(() => this.listed().length > this.shown().length);

  /** "100 games shown out of 457": the words follow the first count. */
  protected readonly progress = computed(() => ({
    ...saidCount(this.shown().length, this.language.current()),
    total: formatCount(this.listed().length, this.language.current()),
  }));

  /** A full bar is the most played game of the library, whatever is searched or filtered. */
  protected readonly scale = computed(() => longestPlaytime(this.games.data() ?? []));

  /** What the address says, read again at each of its changes. */
  private asked<T>(read: (words: ParamMap) => T): Signal<T> {
    return toSignal(this.route.queryParamMap.pipe(map(read)), {
      initialValue: read(this.route.snapshot.queryParamMap),
    });
  }

  /** The whole library again: the title leaves the address, whatever else it says stays. */
  protected clearSearch(): void {
    this.rewrite({ [LIBRARY_SEARCH]: null });
  }

  /**
   * Other filters, or another order: the address says them in place, the history gains no
   * step, and the window stays where it is.
   */
  protected changeFilters(filters: LibraryFilters): void {
    this.rewrite(filterWords(filters, this.filters()), true);
  }

  protected pickSort(sort: LibrarySort): void {
    this.rewrite({ [LIBRARY_SORT]: sort === 'last_played' ? null : sort }, true);
  }

  /**
   * This address with some of its words changed, `null` taking one off: the one a navigation
   * already under way goes to, if any, so that a change made before it lands is not lost. Not
   * with the words it carried for one arrival, which the router still holds: they were said.
   */
  private rewrite(words: Record<string, string | string[] | null>, inPlace = false): void {
    this.favouriteRefused.set(false);
    const going = this.router.currentNavigation()?.extractedUrl;
    const from = going ? this.router.serializeUrl(going) : this.router.url;
    const there = this.router.parseUrl(withoutSaidOnce(this.router, from));
    there.queryParams = Object.fromEntries(
      Object.entries({ ...there.queryParams, ...words }).filter(
        ([, value]) => value !== null && !(Array.isArray(value) && value.length === 0),
      ),
    );
    void this.router.navigateByUrl(
      there,
      inPlace ? { replaceUrl: true, scroll: 'manual' } : undefined,
    );
  }

  /** Another way to show the same games: the games already shown stay. */
  protected pickView(view: LibraryView): void {
    this.favouriteRefused.set(false);
    this.view.set(view);
    writeChoice(VIEW_KEY, view);
  }

  /**
   * One step more, written on the entry of the history beside what the router keeps there:
   * no navigation happens, and the way back to this entry finds the list as long. With the last
   * step the button leaves: the focus goes to the first game it brought.
   */
  protected showMore(): void {
    const first = this.listed()[this.shown().length];
    const steps = this.steps() + 1;
    this.steps.set(steps);
    this.location.replaceState(this.location.path(true), '', {
      ...(this.location.getState() as object | null),
      [STEPS_KEPT]: steps,
    });
    if (first && !this.more()) {
      handFocusOver(this.host, this.injector, `[data-game="${first.game_id}"] a[data-name]`);
    }
  }
}

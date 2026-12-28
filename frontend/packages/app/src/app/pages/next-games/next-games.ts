import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  LibraryQueries,
  type NextGame,
  NextGameQueries,
  type NextGamesFilter,
  type NextGames as Told,
} from '@respawn/data';
import { BackLink, Banner, Button, Pill, PillGroup, Placeholder, Skeleton } from '@respawn/ui';
import { injectMutation, injectQuery, keepPreviousData } from '@tanstack/angular-query';
import { map } from 'rxjs';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import {
  type AsideTrouble,
  TIME_CHOICES,
  type TimeChoice,
  namesStoreTags,
  proposalView,
  setAsideViews,
  tagNames,
  timeChoice,
  timeFilter,
  wishSent,
  wishView,
} from '@app/games/next-game';
import { LanguageSetting } from '@app/i18n/language';
import { injectAccountZone } from '@app/format/account-zone';
import { focusScreen } from '@app/layout/screen-focus';
import { AsideRow } from './components/aside-row';
import { ProposalRow } from './components/proposal-row';
import { SetAsideList } from './components/set-aside-list';
import { WishField } from '@app/components/wish-field/wish-field';

/** How many proposals the page shows at first, and how many more each "Show more" adds. */
const PAGE = 10;

/** The most proposals the API gives in one answer: the table shows no more than these. */
const MOST = 100;

/** More are proposed than an answer holds, and the table may ask for them. */
function hasMore(told: Told, limit: number): boolean {
  return told.total > told.games.length && limit < MOST;
}

/** The word of the address that keeps the time chip. */
const TIME_WORD = 'time';

/** The word of the address that keeps what one feels like playing. */
const WISH_WORD = 'q';

/**
 * A line of the table: a proposal, or a game set aside on this visit, left in its place with the
 * button that takes it back.
 */
type Line = { readonly kind: 'game' | 'aside'; readonly next: NextGame; readonly rank: number };

/** A game set aside, and the place its line held in the table. */
interface Placed {
  readonly next: NextGame;
  readonly at: number;
}

/**
 * The games proposed to play next, as an arcade's table of high scores: the time one has as
 * chips, ten games then more, each line opening on why it is proposed, with the keys that set it
 * aside or go to it; the games set aside at the foot, each put back in one press.
 *
 * The proposals are the API's, worked out at each visit. A game set aside stays in its place,
 * struck, with the button that takes it back, so no line moves until the next visit.
 */
@Component({
  selector: 'rs-next-games',
  imports: [
    RouterLink,
    TranslocoDirective,
    BackLink,
    Banner,
    Button,
    Pill,
    PillGroup,
    Placeholder,
    Skeleton,
    QueryFailure,
    AsideRow,
    ProposalRow,
    SetAsideList,
    WishField,
  ],
  templateUrl: './next-games.html',
})
export class NextGames {
  private readonly queries = inject(NextGameQueries);
  private readonly library = inject(LibraryQueries);
  private readonly language = inject(LanguageSetting);
  private readonly zone = injectAccountZone();
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  protected readonly choices = TIME_CHOICES;

  /** The time chip, as the address says it: kept there, so the way back finds it again. */
  protected readonly time = toSignal(
    this.route.queryParamMap.pipe(map((words) => timeChoice(words.get(TIME_WORD)))),
    { initialValue: timeChoice(this.route.snapshot.queryParamMap.get(TIME_WORD)) },
  );

  /**
   * What one feels like playing, as the address says it: kept there too. An address typed by hand
   * may hold more than the API reads, which it would refuse.
   */
  protected readonly wish = toSignal(
    this.route.queryParamMap.pipe(map((words) => wishSent(words.get(WISH_WORD)))),
    { initialValue: wishSent(this.route.snapshot.queryParamMap.get(WISH_WORD)) },
  );

  /** What the API is asked for: the time chip's games, or those that answer the wish among them. */
  private readonly filter = computed<NextGamesFilter>(() => ({
    ...timeFilter(this.time()),
    ...(this.wish() ? { wish: this.wish() } : {}),
  }));

  /** How many proposals are asked for: a page, and one more for each "Show more". */
  private readonly limit = linkedSignal({ source: this.filter, computation: () => PAGE });

  /** The proposals; while more are asked for, the ones shown stay. */
  protected readonly nextGames = injectQuery(() => ({
    ...this.queries.nextGames('records', this.filter(), this.limit()),
    placeholderData: keepPreviousData,
  }));

  /** The names of the stores' tags, asked once a proposal or the wish says one of them. */
  private readonly storeTags = injectQuery(() => ({
    ...this.library.storeTags(),
    enabled: namesStoreTags(this.nextGames.data()?.games ?? [], this.nextGames.data()?.wish),
  }));

  /** What was understood of the wish, once the answer to this one is read. */
  protected readonly understood = computed(() => {
    const said = this.nextGames.data()?.wish;
    if (!said || !this.wish() || this.nextGames.isPlaceholderData()) return null;
    return wishView(said, tagNames(this.storeTags.data()), this.language.current());
  });

  /** The games set aside, at the foot of the page. */
  protected readonly setAside = injectQuery(() => this.queries.setAside());

  private readonly settingAside = injectMutation(() => this.queries.setGameAside());
  protected readonly puttingBack = injectMutation(() => this.queries.putBack());
  /** Setting a game aside, taking it back or putting it back went wrong: the page says how. */
  protected readonly trouble = signal<AsideTrouble | null>(null);
  /** A game taken back waits for the proposals read again to hold it. */
  protected readonly takingBack = signal(false);
  /** More proposals are being read for "Show more": its button waits. */
  protected readonly readingMore = signal(false);
  /** An answer about a game set aside is on its way, or the proposals it needs: the keys wait. */
  protected readonly asideWaiting = computed(
    () => this.settingAside.isPending() || this.takingBack(),
  );

  /**
   * The games set aside on this visit, which leave the proposals, and those whose line stays in
   * the table with the place it held, so that it stays when the proposals are read again without
   * them. A chip picked forgets the places.
   */
  private readonly setAsideHere = signal<{
    ids: ReadonlySet<string>;
    placed: ReadonlyMap<string, Placed>;
  }>({ ids: new Set(), placed: new Map() });

  /** The games set aside, as the list below the table and the lines left in it draw them. */
  protected readonly asideViews = computed(() =>
    setAsideViews(this.setAside.data()?.games ?? [], this.language.current(), this.zone()),
  );

  /** When each game set aside may come back, by game. */
  protected readonly untils = computed(
    () => new Map(this.asideViews().map((each) => [each.id, each.until])),
  );

  /**
   * Whether the table can be drawn: the proposals are read, and the names of their tags asked
   * for. Names that could not be read hold nothing back: a tag is then shown by its key.
   */
  protected readonly told = computed(
    () =>
      this.nextGames.data() !== undefined &&
      (!namesStoreTags(this.nextGames.data()?.games ?? [], this.nextGames.data()?.wish) ||
        this.storeTags.data() !== undefined ||
        this.storeTags.isFetchedAfterMount()),
  );

  /**
   * The lines of the table: the proposals left, and each game set aside here in the place it held,
   * ranked together, so no line moves when a game is set aside.
   */
  protected readonly lines = computed<Line[]>(() => {
    const { ids, placed } = this.setAsideHere();
    const lines: { kind: Line['kind']; next: NextGame }[] = (this.nextGames.data()?.games ?? [])
      .filter((next) => !ids.has(next.game.game_id))
      .map((next) => ({ kind: 'game', next }));
    for (const { next, at } of [...placed.values()].sort((a, b) => a.at - b.at)) {
      lines.splice(Math.min(at, lines.length), 0, { kind: 'aside', next });
    }
    return lines.map((line, index) => ({ ...line, rank: index + 1 }));
  });

  /** The lines of the table that show a game, in their order. */
  private readonly gameLines = computed(() => this.lines().filter((line) => line.kind === 'game'));

  /** The proposals as the lines draw them, by game. */
  protected readonly views = computed(() => {
    const names = tagNames(this.storeTags.data());
    const language = this.language.current();
    return new Map(
      (this.nextGames.data()?.games ?? []).map((next) => [
        next.game.game_id,
        proposalView(next, names, language),
      ]),
    );
  });

  /**
   * The line open, by game: the first one at first and for each chip or wish, `null` for none. A
   * game set aside opens the next one.
   */
  protected readonly opened = linkedSignal<NextGamesFilter, string | null | undefined>({
    source: this.filter,
    computation: () => undefined,
  });
  protected readonly openId = computed(() => {
    const opened = this.opened();
    if (opened !== undefined) return opened;
    const first = this.lines().find((line) => line.kind === 'game');
    return first ? first.next.game.game_id : null;
  });

  /** More are proposed than the table shows, and it may still ask for them. */
  protected readonly more = computed(() => {
    const told = this.nextGames.data();
    return !!told && hasMore(told, this.limit());
  });

  /**
   * What the page says when the table is empty: nothing played long enough yet, nothing for this
   * time, nothing that answers the wish, or every game set aside. Nothing while more are proposed
   * than were read: "Show more" brings them.
   */
  protected readonly emptyKind = computed<'first' | 'none' | 'aside' | 'wish' | null>(() => {
    if (this.lines().some((line) => line.kind === 'game')) return null;
    const told = this.nextGames.data();
    if (!told || this.more()) return null;
    if (this.wish()) return 'wish';
    if (this.setAsideHere().ids.size || told.set_aside) {
      return this.time() === 'all' ? 'aside' : 'none';
    }
    return this.time() === 'all' && told.total === 0 ? 'first' : 'none';
  });

  protected pickTime(choice: TimeChoice): void {
    this.choose({ [TIME_WORD]: choice === 'all' ? null : choice });
  }

  /** A wish sent: the games that answer it; an empty one brings the proposals back. */
  protected ask(wish: string): void {
    if (wish === this.wish()) return;
    this.choose({ [WISH_WORD]: wish || null });
  }

  /** Another table is asked for: the places of the games set aside here are forgotten. */
  private choose(words: Record<string, string | null>): void {
    this.trouble.set(null);
    this.setAsideHere.update(({ ids }) => ({ ids, placed: new Map() }));
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: words,
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }

  /**
   * Shows ten more, read before the table grows. When none is left to show, the button leaves:
   * the focus goes to the first line it brought, or to the screen. A read that fails is the
   * table's to say: it is asked again with the larger page.
   */
  protected async showMore(): Promise<void> {
    if (this.readingMore() || this.takingBack() || this.nextGames.isFetching()) return;
    const filter = this.filter();
    const shown = this.gameLines().length;
    const limit = this.limit() + PAGE;
    this.readingMore.set(true);
    try {
      await this.queries.read('records', filter, limit);
    } catch {
      // The table's own read, with the larger page, says it.
    } finally {
      this.readingMore.set(false);
    }
    if (this.destroyRef.destroyed || this.filter() !== filter) return;
    this.limit.set(limit);
    afterNextRender(
      () => {
        if (this.host.querySelector('[data-more]')) return;
        const line = this.gameLines()[shown];
        const row = line
          ? this.host.querySelector<HTMLElement>(
              `[data-row="${line.next.game.game_id}"] [data-row-button]`,
            )
          : null;
        if (row) row.focus();
        else focusScreen(this.host.closest('main'));
      },
      { injector: this.injector },
    );
  }

  protected toggle(id: string): void {
    this.opened.set(this.openId() === id ? null : id);
  }

  /**
   * Sets a game aside: its line stays, struck, with the button that takes it back, which takes the
   * focus; the next game opens.
   */
  protected setGameAside(id: string): void {
    if (this.asideWaiting()) return;
    // The game and its place as the key was pressed: the table may be read again meanwhile.
    const pressed = this.placeOf(id);
    if (!pressed) return;
    const filter = this.filter();
    this.trouble.set(null);
    this.settingAside.mutate(
      { id, aside: true },
      {
        onSuccess: () => {
          // Another chip or wish was picked meanwhile: the game leaves its table, which has no place
          // for it.
          if (this.filter() !== filter) {
            this.setAsideHere.update(({ ids, placed }) => ({ ids: new Set(ids).add(id), placed }));
            return;
          }
          const { next, at } = this.placeOf(id) ?? pressed;
          // The game may have left the table already, read again without it meanwhile.
          const after = this.lines()
            .filter((line) => line.next.game.game_id !== id)
            .slice(at)
            .find((line) => line.kind === 'game');
          this.setAsideHere.update(({ ids, placed }) => ({
            ids: new Set(ids).add(id),
            placed: new Map(placed).set(id, { next, at }),
          }));
          this.opened.set(after ? after.next.game.game_id : null);
          this.focus(`[data-undo="${id}"] button`);
        },
        onError: () => this.trouble.set('refused'),
      },
    );
  }

  /**
   * Takes back a game set aside here: its line comes back, open, with the focus. When the
   * proposals were read again since and left it out, they are read once more to hold it.
   */
  protected undo(id: string): void {
    if (this.asideWaiting()) return;
    this.trouble.set(null);
    this.takingBack.set(true);
    this.settingAside.mutate(
      { id, aside: false },
      {
        onSuccess: () => void this.tookBack(id),
        onError: () => {
          this.takingBack.set(false);
          this.trouble.set('refused');
        },
      },
    );
  }

  /** The game shown on a line of the table, and its place in it. */
  private placeOf(id: string): Placed | null {
    const lines = this.lines();
    const at = lines.findIndex((line) => line.next.game.game_id === id);
    const line = lines[at];
    return line ? { next: line.next, at } : null;
  }

  /** A game set aside here is back: its place is forgotten. */
  private forget(id: string): void {
    this.setAsideHere.update(({ ids, placed }) => {
      const kept = new Map(placed);
      kept.delete(id);
      return { ids: new Set([...ids].filter((each) => each !== id)), placed: kept };
    });
  }

  /**
   * A game set aside was taken back: read again first if need be, its line staying until then.
   * Read again too when a read is on its way, which may have been answered before the game was
   * taken back; a read that fails keeps the line, and says that the game is back but not shown:
   * pressed again, it reads them once more. Read again further down than the table shows, ten
   * more are read until it is there, or no more are proposed.
   */
  private async tookBack(id: string): Promise<void> {
    const holds = (told: Told | undefined) =>
      !!told?.games.some((each) => each.game.game_id === id);
    const unread = () => {
      this.takingBack.set(false);
      this.trouble.set('unread');
    };
    if (!holds(this.nextGames.data()) || this.nextGames.isFetching()) {
      const filter = this.filter();
      const answer = await this.nextGames.refetch();
      if (answer.isError) {
        unread();
        return;
      }
      let told = answer.data;
      let limit = this.limit();
      while (!this.destroyRef.destroyed && told && !holds(told) && hasMore(told, limit)) {
        limit += PAGE;
        try {
          told = await this.queries.read('records', filter, limit);
        } catch {
          unread();
          return;
        }
      }
      // Another chip or wish was picked meanwhile: its table has no line for this game, and the
      // game is back among the proposals of every chip.
      if (this.filter() !== filter) {
        this.takingBack.set(false);
        this.forget(id);
        return;
      }
      this.limit.set(limit);
    }
    if (this.destroyRef.destroyed) return;
    this.takingBack.set(false);
    this.forget(id);
    this.opened.set(id);
    this.focus(`[data-row="${id}"] [data-row-button]`);
  }

  /**
   * Puts a game set aside back among the proposals, which are asked again. Once that is kept, its
   * line leaves the list: the focus goes to the next one's button, the previous one's for the
   * last, or to the screen.
   */
  protected putBack(id: string): void {
    if (this.puttingBack.isPending()) return;
    this.trouble.set(null);
    const listed = this.setAside.data()?.games ?? [];
    const at = listed.findIndex((each) => each.game.game_id === id);
    const near = [listed[at + 1], listed[at - 1]].flatMap((each) =>
      each ? [`[data-aside="${each.game.game_id}"] [data-put-back]`] : [],
    );
    this.puttingBack.mutate(id, {
      onSuccess: () => {
        this.forget(id);
        this.focus(...near);
      },
      onError: () => this.trouble.set('refused'),
    });
  }

  /**
   * Puts the focus on the first control these find, once the screen is drawn again; on the
   * screen itself when none is left.
   */
  private focus(...selectors: string[]): void {
    afterNextRender(
      () => {
        const found = selectors
          .map((selector) => this.host.querySelector<HTMLElement>(selector))
          .find((each) => each !== null);
        if (found) found.focus();
        else focusScreen(this.host.closest('main'));
      },
      { injector: this.injector },
    );
  }
}

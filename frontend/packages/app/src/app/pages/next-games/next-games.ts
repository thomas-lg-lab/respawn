import {
  Component,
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
  tagNames,
  timeChoice,
  timeFilter,
} from '@app/games/next-game';
import { LanguageSetting } from '@app/i18n/language';
import { focusScreen } from '@app/layout/screen-focus';
import { ProposalRow } from './components/proposal-row';
import { SetAsideList } from './components/set-aside-list';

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

/** A line of the table: a proposal, or the line that takes back the one just set aside. */
type Line =
  | { readonly kind: 'game'; readonly next: NextGame; readonly rank: number }
  | { readonly kind: 'undo'; readonly next: NextGame };

/** The game just set aside, and the place its line held among the proposals shown. */
interface LastSetAside {
  readonly next: NextGame;
  readonly at: number;
}

/**
 * The games proposed to play next, as an arcade's table of high scores: the time one has as
 * chips, ten games then more, each line opening on why it is proposed, with the keys that set it
 * aside or go to it; the games set aside at the foot, each put back in one press.
 *
 * The proposals are the API's, worked out at each visit. A game set aside leaves the table at
 * once, a line saying so in its place, and the others keep theirs until the next visit.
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
    ProposalRow,
    SetAsideList,
  ],
  templateUrl: './next-games.html',
})
export class NextGames {
  private readonly queries = inject(NextGameQueries);
  private readonly library = inject(LibraryQueries);
  private readonly language = inject(LanguageSetting);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;

  protected readonly currentLanguage = this.language.current;
  protected readonly choices = TIME_CHOICES;

  /** The time chip, as the address says it: kept there, so the way back finds it again. */
  protected readonly time = toSignal(
    this.route.queryParamMap.pipe(map((words) => timeChoice(words.get(TIME_WORD)))),
    { initialValue: timeChoice(this.route.snapshot.queryParamMap.get(TIME_WORD)) },
  );

  /** How many proposals are asked for: a page, and one more for each "Show more". */
  private readonly limit = linkedSignal({ source: this.time, computation: () => PAGE });

  /** The proposals; while more are asked for, the ones shown stay. */
  protected readonly nextGames = injectQuery(() => ({
    ...this.queries.nextGames('records', timeFilter(this.time()), this.limit()),
    placeholderData: keepPreviousData,
  }));

  /** The names of the stores' tags, asked once a proposal says one of them. */
  protected readonly storeTags = injectQuery(() => ({
    ...this.library.storeTags(),
    enabled: namesStoreTags(this.nextGames.data()?.games ?? []),
  }));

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
   * The games set aside on this visit, which leave the table while the others keep their place,
   * and the last one, whose line takes it back: kept here with the place its line held, so the
   * line stays when the proposals are read again without it.
   */
  private readonly setAsideHere = signal<{ ids: ReadonlySet<string>; last: LastSetAside | null }>({
    ids: new Set(),
    last: null,
  });

  /** Whether the table can be drawn: the proposals are read, and the names of their tags. */
  protected readonly told = computed(
    () =>
      this.nextGames.data() !== undefined &&
      (!namesStoreTags(this.nextGames.data()?.games ?? []) || this.storeTags.data() !== undefined),
  );

  /**
   * The lines of the table: the proposals left, ranked, and the undo line in its place, where the
   * game still is among them, or else where its line stood.
   */
  protected readonly lines = computed<Line[]>(() => {
    const { ids, last } = this.setAsideHere();
    const lines: Line[] = [];
    let undoAt = last ? last.at : -1;
    let rank = 0;
    for (const next of this.nextGames.data()?.games ?? []) {
      const id = next.game.game_id;
      if (id === last?.next.game.game_id) undoAt = lines.length;
      else if (!ids.has(id)) lines.push({ kind: 'game', next, rank: ++rank });
    }
    if (last) lines.splice(Math.min(undoAt, lines.length), 0, { kind: 'undo', next: last.next });
    return lines;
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
   * The line open, by game: the first one at first and for each chip, `null` for none. A game
   * set aside opens the next one.
   */
  protected readonly opened = linkedSignal<TimeChoice, string | null | undefined>({
    source: this.time,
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
   * time, or every game set aside. Nothing while more are proposed than were read: "Show more"
   * brings them.
   */
  protected readonly emptyKind = computed<'first' | 'none' | 'aside' | null>(() => {
    if (this.lines().some((line) => line.kind === 'game')) return null;
    const told = this.nextGames.data();
    if (!told || this.more()) return null;
    if (this.setAsideHere().ids.size || told.set_aside) {
      return this.time() === 'all' ? 'aside' : 'none';
    }
    return this.time() === 'all' && told.total === 0 ? 'first' : 'none';
  });

  protected pickTime(choice: TimeChoice): void {
    this.trouble.set(null);
    this.setAsideHere.update(({ ids }) => ({ ids, last: null }));
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: { [TIME_WORD]: choice === 'all' ? null : choice },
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
    const time = this.time();
    const shown = this.gameLines().length;
    const limit = this.limit() + PAGE;
    this.readingMore.set(true);
    try {
      await this.queries.read('records', timeFilter(time), limit);
    } catch {
      // The table's own read, with the larger page, says it.
    } finally {
      this.readingMore.set(false);
    }
    if (this.time() !== time) return;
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
   * Sets a game aside: its line leaves, a line saying so takes its place and the focus, and the
   * next line opens.
   */
  protected setGameAside(id: string): void {
    if (this.asideWaiting()) return;
    // The game and its place as the key was pressed: the table may be read again meanwhile.
    const pressed = this.placeOf(id);
    if (!pressed) return;
    this.trouble.set(null);
    this.settingAside.mutate(
      { id, aside: true },
      {
        onSuccess: () => {
          const { next, at } = this.placeOf(id) ?? pressed;
          const games = this.gameLines();
          const after = games.filter((line) => line.next.game.game_id !== id)[at];
          this.setAsideHere.update(({ ids }) => ({
            ids: new Set(ids).add(id),
            last: { next, at },
          }));
          this.opened.set(after ? after.next.game.game_id : null);
          this.focus(`[data-undo="${id}"] button`);
        },
        onError: () => this.trouble.set('refused'),
      },
    );
  }

  /**
   * Takes back the game just set aside: its line comes back, open, with the focus. When the
   * proposals were read again since and left it out, they are read once more to hold it.
   */
  protected undo(): void {
    const id = this.setAsideHere().last?.next.game.game_id;
    if (!id || this.asideWaiting()) return;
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

  /** The game shown on a line of the table, and its place among the games shown. */
  private placeOf(id: string): LastSetAside | null {
    const games = this.gameLines();
    const at = games.findIndex((line) => line.next.game.game_id === id);
    const line = games[at];
    return line ? { next: line.next, at } : null;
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
      const time = this.time();
      const answer = await this.nextGames.refetch();
      if (answer.isError) {
        unread();
        return;
      }
      let told = answer.data;
      let limit = this.limit();
      while (told && !holds(told) && hasMore(told, limit)) {
        limit += PAGE;
        try {
          told = await this.queries.read('records', timeFilter(time), limit);
        } catch {
          unread();
          return;
        }
      }
      // Another chip was picked meanwhile: its table has no line for this game.
      if (this.time() !== time) {
        this.takingBack.set(false);
        return;
      }
      this.limit.set(limit);
    }
    this.takingBack.set(false);
    this.setAsideHere.update(({ ids }) => ({
      ids: new Set([...ids].filter((each) => each !== id)),
      last: null,
    }));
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
        this.setAsideHere.update(({ ids, last }) => ({
          ids: new Set([...ids].filter((each) => each !== id)),
          last: last?.next.game.game_id === id ? null : last,
        }));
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

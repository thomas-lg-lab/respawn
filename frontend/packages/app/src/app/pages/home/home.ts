import { Location } from '@angular/common';
import {
  Component,
  DOCUMENT,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { ActivatedRoute, Router } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import {
  ApiFailure,
  GameQueries,
  type LibraryGame,
  LibraryQueries,
  LinkedAccountQueries,
  type NextGame,
  NextGameQueries,
  STEAM_LINK_OUTCOME,
  SharingQueries,
  answeredAt,
  readAt,
  steamLinkAddress,
  steamLinkOutcome,
} from '@respawn/data';
import { Banner, Button, Placeholder, Skeleton } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { failureKey } from '@app/errors/failure-message';
import { formatMoment } from '@app/format/format';
import { type AsideTrouble, namesStoreTags, proposalView, tagNames } from '@app/games/next-game';
import { timeTiles } from '@app/games/time-tiles';
import { LanguageSetting } from '@app/i18n/language';
import { injectAccountZone } from '@app/format/account-zone';
import { focusScreen, handFocusOver } from '@app/layout/screen-focus';
import { saidOnce } from '@app/session/said-once';
import { Activity } from './components/activity';
import { Backlog, hasBacklog } from './components/backlog';
import { Figures } from './components/figures';
import { FirstSync } from './components/first-sync';
import { MaybeFinishedBlock } from './components/maybe-finished';
import { NextGameBlock, type NextGameState } from './components/next-game';
import { NoAccount } from './components/no-account';
import { PlayedRecently } from './components/played-recently';
import { RandomPicks } from './components/random-picks';
import { Resume } from './components/resume';
import { type ShareAnswer, SharePrompt } from './components/share-prompt';
import { SyncBanner } from './components/sync-banner';
import { SyncIssue } from './components/sync-issue';
import { TimeMapPreview } from './components/time-map-preview';
import { TimeRanking } from './components/time-ranking';
import { Years } from './components/years';
import { activity, playedYears } from './history-blocks';
import {
  PICKS,
  drawn,
  keptDraw,
  lastPlayed,
  neverLaunched,
  playedRecently,
  ranking,
} from './library-blocks';
import {
  type SyncView,
  accountInView,
  syncErrorKey,
  syncNotice,
  syncRefusalKey,
  syncView,
  syncsWord,
} from '@app/sync/sync-view';

/**
 * The refusals of a reading nobody asked for (the one made on the return from Steam) that
 * are not worth a word: something else reads the account, or just did.
 */
const READ_ANYWAY = ['sync_in_progress', 'too_many_requests'];

/**
 * What the screen shows: `loading`, then `unavailable` when the API could not say which
 * accounts are linked, else what their syncs make of it (`SyncView`).
 */
type View = 'loading' | 'unavailable' | SyncView;

/**
 * The first screen after sign-in: the library at a glance once a linked account was read (the
 * game to resume, the ones played lately, the figures, the years, where the time
 * went and its map, a draw among the never launched, the activity), and until then the way there, said state by state: link an
 * account, wait for its first reading, or learn why that reading brought no game. This is
 * where the states meet the API: the linked accounts and their syncs, "sync now", the
 * figures, the games, the history.
 *
 * Linking Steam is a navigation: the API sends the browser there and back to this screen,
 * which says what came of it, and reads the new account's library at once: the schedule
 * would only come to it minutes later.
 */
@Component({
  selector: 'rs-home',
  imports: [
    Backlog,
    TranslocoDirective,
    LucideRefreshCw,
    Banner,
    Button,
    Placeholder,
    QueryFailure,
    Skeleton,
    Activity,
    Figures,
    FirstSync,
    MaybeFinishedBlock,
    NextGameBlock,
    NoAccount,
    PlayedRecently,
    RandomPicks,
    Resume,
    SharePrompt,
    SyncBanner,
    SyncIssue,
    TimeMapPreview,
    TimeRanking,
    Years,
  ],
  templateUrl: './home.html',
})
export class Home {
  private readonly library = inject(LibraryQueries);
  private readonly nextGameQueries = inject(NextGameQueries);
  private readonly gameQueries = inject(GameQueries);
  private readonly linked = inject(LinkedAccountQueries);
  private readonly language = inject(LanguageSetting);
  protected readonly zone = injectAccountZone();
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);

  private readonly sharing = inject(SharingQueries);
  /** Whether to ask the owner to share their library: someone joined since they last answered. */
  protected readonly shares = injectQuery(() => this.sharing.shares());
  private readonly sharingLibrary = injectMutation(() => this.sharing.setShare());
  private readonly answeringLater = injectMutation(() => this.sharing.answerPrompt());
  /** What the owner answered here, said in place of the question until the screen is left. */
  protected readonly shareAnswer = signal<ShareAnswer | null>(null);
  protected readonly answeringShare = computed(
    () => this.sharingLibrary.isPending() || this.answeringLater.isPending(),
  );
  protected readonly shareFailure = computed(() => {
    const failure = this.sharingLibrary.error() ?? this.answeringLater.error();
    return failure ? failureKey(failure) : null;
  });

  /** The control a "sync now" was asked from: the focus comes back to it once its refusal is put away. */
  private asker: HTMLElement | null = null;

  protected readonly currentLanguage = this.language.current;
  protected readonly tiles = [0, 1, 2];

  protected readonly accounts = injectQuery(() => this.linked.list());

  /**
   * When the API last told the accounts, on its own clock: the "now" a wait or an age is
   * measured against, as the dates of the answer are. It moves with each answer, so what
   * depends on time is looked at again when one comes.
   */
  private readonly told = computed(() => {
    const told = this.accounts.data();
    return told ? answeredAt(told) : 0;
  });
  protected readonly syncing = injectMutation(() => this.linked.syncNow());

  protected readonly view = computed<View>(() => {
    const accounts = this.accounts.data()?.accounts;
    if (!accounts) return this.accounts.isError() ? 'unavailable' : 'loading';
    return syncView(accounts, this.syncing.isPending(), this.told());
  });

  /** The figures, asked once there is a library to count. */
  protected readonly stats = injectQuery(() => ({
    ...this.library.stats(),
    enabled: this.view() === 'ready',
  }));

  /**
   * The games, asked with the figures: the blocks under them are made of what the browser
   * holds, the same games the Library lists.
   */
  protected readonly games = injectQuery(() => ({
    ...this.library.games(),
    enabled: this.view() === 'ready',
  }));

  /**
   * What was played day by day since the first sync, asked with the rest: the years and
   * the activity are made of it.
   */
  protected readonly history = injectQuery(() => ({
    ...this.library.history(),
    enabled: this.view() === 'ready',
  }));

  /**
   * What was played year by year, asked with the rest: Steam's Year in Review for the years it
   * covers, the syncs for the others.
   */
  protected readonly pastYears = injectQuery(() => ({
    ...this.library.years(),
    enabled: this.view() === 'ready',
  }));

  /**
   * The games that may be finished, asked with the rest: a block leads to them while one is left.
   * Not being able to tell is not worth a word here: the block is just not drawn.
   */
  protected readonly maybeFinished = injectQuery(() => ({
    ...this.library.maybeFinished(),
    enabled: this.view() === 'ready',
  }));

  /**
   * The games proposed to play next, the first ones, asked with the rest. Not being able to tell
   * is not worth a word here: the block is just not drawn.
   */
  protected readonly nextGames = injectQuery(() => ({
    ...this.nextGameQueries.nextGames('home'),
    enabled: this.view() === 'ready',
  }));

  /** The names of the stores' tags, asked once a proposal says one of them. */
  private readonly storeTags = injectQuery(() => ({
    ...this.library.storeTags(),
    enabled: namesStoreTags(this.nextGames.data()?.games ?? []),
  }));

  /**
   * The games set aside on this visit, which leave the proposals at once while the others keep
   * their place, and the last one, while the block offers to take it back.
   */
  private readonly setAsideHere = signal<{ ids: ReadonlySet<string>; last: NextGame | null }>({
    ids: new Set(),
    last: null,
  });
  private readonly settingAside = injectMutation(() => this.nextGameQueries.setGameAside());
  /** Setting a game aside, or taking it back, went wrong: the block says how. */
  protected readonly asideTrouble = signal<AsideTrouble | null>(null);
  /** A game taken back waits for the proposals read again to hold it. */
  private readonly takingBack = signal(false);
  /** Every game read was set aside, and the next ones are being read. */
  private readonly readingMore = signal(false);
  /** An answer about a game set aside is on its way, or the proposals it needs: the keys wait. */
  protected readonly asideWaiting = computed(
    () => this.settingAside.isPending() || this.takingBack(),
  );

  /**
   * Whether the block can be drawn: the proposals are read, and the names of their tags asked
   * for. Names that could not be read hold nothing back: a tag is then shown by its key.
   */
  protected readonly nextGamesTold = computed(
    () =>
      this.nextGames.data() !== undefined &&
      (!namesStoreTags(this.nextGames.data()?.games ?? []) ||
        this.storeTags.data() !== undefined ||
        this.storeTags.isFetchedAfterMount()),
  );

  /** The proposals as the block draws them, without the ones set aside on this visit. */
  protected readonly proposals = computed(() => {
    const names = tagNames(this.storeTags.data());
    const hidden = this.setAsideHere().ids;
    return (this.nextGames.data()?.games ?? [])
      .filter((next) => !hidden.has(next.game.game_id))
      .map((next) => proposalView(next, names, this.language.current()));
  });

  protected readonly nextGameState = computed<NextGameState>(() => {
    if (this.proposals().length) return 'games';
    const told = this.nextGames.data();
    // Every game read was set aside, and more are proposed: they are being read, or could not be.
    if (told && told.total > told.games.length) {
      return this.readingMore() || this.nextGames.isFetching() ? 'reading' : 'unread';
    }
    const neverAny = told?.total === 0 && told.set_aside === 0;
    return neverAny && this.setAsideHere().ids.size === 0 ? 'first' : 'aside';
  });

  /** The name of the game just set aside, while it can be taken back; `undefined` for none. */
  protected readonly setAsideName = computed(() => {
    const last = this.setAsideHere().last;
    return last ? last.game.name : undefined;
  });

  /**
   * Sets the game shown aside: it leaves the block, and the next one takes its place. With none
   * left, the key leaves too: the focus goes to the line that takes the game back.
   */
  protected setAside(id: string): void {
    const next = this.nextGames.data()?.games.find((each) => each.game.game_id === id);
    if (!next || this.asideWaiting()) return;
    this.asideTrouble.set(null);
    this.settingAside.mutate(
      { id, aside: true },
      {
        onSuccess: () => {
          this.setAsideHere.update(({ ids }) => ({ ids: new Set(ids).add(id), last: next }));
          // Every game read was set aside, and more are proposed: the next ones are read.
          const told = this.nextGames.data();
          if (!this.proposals().length && told && told.total > told.games.length) {
            void this.readMore();
          }
          this.focusBlock('[data-set-aside]', '[data-undo-button]');
        },
        onError: () => this.asideTrouble.set('refused'),
      },
    );
  }

  /**
   * Reads the next proposals once every game read was set aside. The block waits meanwhile, says
   * so if they cannot be read, and offers to read them again: asked from that button, which
   * leaves, the focus goes to what takes its place.
   */
  protected async readMore(handOn = false): Promise<void> {
    if (this.readingMore()) return;
    this.readingMore.set(true);
    await this.nextGames.refetch();
    this.readingMore.set(false);
    if (handOn) {
      this.focusBlock(
        '[data-set-aside]',
        '[data-retry-more]',
        '[data-undo-button]',
        '[data-to-records]',
      );
    }
  }

  /**
   * Takes back the last game set aside: it comes back to its place, or, when the proposals were
   * read again since and left it out, they are read once more to hold it.
   */
  protected undoSetAside(): void {
    const last = this.setAsideHere().last;
    if (!last || this.asideWaiting()) return;
    this.asideTrouble.set(null);
    const id = last.game.game_id;
    this.takingBack.set(true);
    this.settingAside.mutate(
      { id, aside: false },
      {
        onSuccess: () => void this.tookBack(id),
        onError: () => {
          this.takingBack.set(false);
          this.asideTrouble.set('refused');
        },
      },
    );
  }

  /**
   * A game set aside was taken back: read again first if need be, the line that said so staying
   * until then, then shown again. The line leaves with its button: the focus goes to the key that
   * sets the game shown aside, or, with no game shown, to the way to the records. Read again too
   * when a read is on its way, which may have been answered before the game was taken back; a
   * read that fails keeps the line, and says that the game is back but not shown: pressed again,
   * it reads them once more. Read again past the first proposals, it is not shown here: the block
   * says it is further down, and the focus goes to the way to the records.
   */
  private async tookBack(id: string): Promise<void> {
    const holds = (games: readonly NextGame[]) => games.some((each) => each.game.game_id === id);
    let held = holds(this.nextGames.data()?.games ?? []);
    if (!held || this.nextGames.isFetching()) {
      const answer = await this.nextGames.refetch();
      if (answer.isError) {
        this.takingBack.set(false);
        this.asideTrouble.set('unread');
        return;
      }
      held = holds(answer.data?.games ?? []);
    }
    this.takingBack.set(false);
    this.setAsideHere.update(({ ids }) => ({
      ids: new Set([...ids].filter((each) => each !== id)),
      last: null,
    }));
    if (held) this.focusBlock('[data-set-aside]', '[data-to-records]');
    else {
      this.asideTrouble.set('below');
      this.focusBlock('[data-to-records]');
    }
  }

  /** Yes to the question: the library is shared with the group. */
  protected shareLibrary(): void {
    this.sharingLibrary.mutate(
      { scope: 'library', shared: true },
      { onSuccess: () => this.answeredShare('shared') },
    );
  }

  /** Not now: the question is not asked again until someone else joins. */
  protected shareLater(): void {
    this.answeringLater.mutate(undefined, { onSuccess: () => this.answeredShare('later') });
  }

  /** The question leaves when answered: the focus goes to what is said in its place. */
  private answeredShare(answer: ShareAnswer): void {
    this.shareAnswer.set(answer);
    afterNextRender(() => this.host.querySelector<HTMLElement>('[data-share-answered]')?.focus(), {
      injector: this.injector,
    });
  }

  /** Puts the focus on the first control of the block these find, once it is drawn again. */
  private focusBlock(...selectors: string[]): void {
    afterNextRender(
      () => {
        const block = this.host.querySelector('[data-next-game]');
        const found = selectors
          .map((selector) => block?.querySelector<HTMLElement>(selector))
          .find((each) => each);
        found?.focus();
      },
      { injector: this.injector },
    );
  }

  /** The whole years to draw, and those counted only in part, left out. */
  protected readonly years = computed(() => {
    const past = this.pastYears.data();
    return past ? playedYears(past) : { years: [], pending: [] };
  });

  /** Asks again what could not be read of the library's past. */
  protected readonly retryPast = () =>
    Promise.all(
      [this.history, this.pastYears].filter((each) => each.isError()).map((each) => each.refetch()),
    );

  /**
   * The latest days something was played, each game as the library names it. While the games
   * are asked again, or could not be, the ones held may be older than the history: a game
   * they lack is then not said to have left the library.
   */
  protected readonly days = computed(() => {
    const history = this.history.data();
    const settled = !this.games.isFetching() && !this.games.isError();
    return history ? activity(history, this.games.data() ?? [], settled) : [];
  });

  /** "Ago" is counted from the moment the games were read, so it follows each new reading. */
  protected readonly now = readAt(this.games);

  /** The game to resume, the one played last; `null` while a store told no session. */
  protected readonly resumed = computed(() =>
    lastPlayed(this.games.data() ?? [], this.language.current()),
  );

  /**
   * That game's own record, which says whether it has a wide image to stand on: the library does
   * not. The same answer its page shows, so that page opens at once.
   */
  protected readonly resumedGame = injectQuery(() => ({
    ...this.gameQueries.game(this.resumed()?.game_id ?? ''),
    enabled: this.resumed() !== null,
  }));

  protected readonly recently = computed(() =>
    playedRecently(this.games.data() ?? [], this.resumed(), this.language.current()),
  );

  /** Whether a game never launched has a known duration: what is left to play has a figure. */
  protected readonly backlogShown = computed(() => hasBacklog(this.games.data() ?? []));

  protected readonly ranked = computed(() =>
    ranking(this.games.data() ?? [], this.language.current()),
  );

  /** The time map, as the Time tab draws it; none under two launched games. */
  protected readonly map = computed(() =>
    timeTiles(this.games.data() ?? [], this.language.current(), this.now()),
  );

  /** The games a draw is made among. */
  private readonly neverLaunched = computed(() => neverLaunched(this.games.data() ?? []));
  /** Another draw can only give other games when there are more than one draw shows. */
  protected readonly moreToDraw = computed(() => this.neverLaunched().length > PICKS);
  /**
   * The draw: made when the games arrive, and again on request. A new reading of the games
   * keeps it while its games can still be drawn.
   */
  protected readonly picks = linkedSignal<LibraryGame[], LibraryGame[]>({
    source: this.neverLaunched,
    computation: (pool, shown) => keptDraw(pool, shown?.value, PICKS),
  });

  /**
   * A "sync now" the API refused, and where the syncs stood when it did. It is said while
   * they stand there: once one starts or ends, or the visitor puts it away, it is no longer
   * true of the screen.
   */
  private readonly refused = signal<{ failure: unknown; stood: string } | null>(null);

  /** Why a "sync now" was refused, as a translation key. */
  protected readonly syncRefusal = computed(() => {
    const refused = this.refused();
    if (!refused || refused.stood !== syncsWord(this.accounts.data()?.accounts ?? [])) return null;
    return syncRefusalKey(refused.failure);
  });

  /** The account the screen speaks of, and the one "sync now" reads. */
  private readonly account = computed(() => accountInView(this.accounts.data()?.accounts ?? []));

  /** The visitor put away the word about an old sync: not said again on this visit. */
  private readonly staleDismissed = signal(false);

  protected readonly notice = computed(() => {
    const account = this.account();
    if (!account) return null;
    const notice = syncNotice(account, this.syncing.isPending(), this.told());
    return notice === 'stale' && this.staleDismissed() ? null : notice;
  });

  /** Why the last reading failed, as a translation key. */
  protected readonly reason = computed(() => syncErrorKey(this.account()?.sync.last));

  /** When a reading last succeeded, written in the reader's language. */
  protected readonly lastSuccess = computed(() => {
    const moment = this.account()?.sync.last_succeeded_at;
    return moment ? formatMoment(moment, this.language.current()) : undefined;
  });

  /** The link through Steam comes back to this screen. */
  protected readonly linkAddress = steamLinkAddress('/');

  /**
   * What came of linking a Steam account, as the API wrote it on the address it sent the
   * browser back to. Said until the visitor moves on, and once: the word is taken off the
   * browser's address.
   */
  protected readonly cameBack = steamLinkOutcome(
    inject(ActivatedRoute).snapshot.queryParamMap.get(STEAM_LINK_OUTCOME),
  );

  constructor() {
    saidOnce(inject(Location), this.router, STEAM_LINK_OUTCOME);
    if (this.cameBack === 'linked') void this.readNewAccount();
  }

  /**
   * An account was just linked: its first reading is asked now. Once the accounts are known,
   * and only for one never read that nothing reads yet; when they cannot be told, the screen
   * says so and the schedule will read it. The schedule may also get there first: that
   * refusal is not said, the reading is on its way all the same.
   */
  private async readNewAccount(): Promise<void> {
    const unread = await this.linked.neverRead();
    if (unread) this.read(unread.id, READ_ANYWAY);
  }

  /**
   * Asks for a reading, unless one is running: the screen's "sync now" says so, and keeps the
   * focus. Any other button that asks leaves once the sync runs, and hands the focus to it, or to
   * the screen while there is no library to show.
   */
  protected syncNow(): void {
    const account = this.account();
    if (!account || this.notice() === 'running') return;
    const focused = this.document.activeElement;
    this.asker = focused instanceof HTMLElement && this.host.contains(focused) ? focused : null;
    this.read(account.id);
    handFocusOver(this.host, this.injector, '[data-sync-now]');
  }

  /**
   * The refusal leaves with the button that put it away: the focus goes back to what asked for
   * the sync, or else to the screen's "sync now" (a click does not focus a button in every
   * browser), or else to the screen.
   */
  protected dismissRefusal(): void {
    const back = this.asker?.isConnected
      ? this.asker
      : this.host.querySelector<HTMLElement>('[data-sync-now]');
    if (back) back.focus();
    else focusScreen(this.host.closest('main'));
    this.refused.set(null);
  }

  /**
   * Asks for a reading. A refusal is kept with where the syncs stand once the accounts were
   * asked again (the mutation does that before it calls back), unless its code is `unsaid`.
   */
  private read(accountId: string, unsaid: string[] = []): void {
    this.refused.set(null);
    this.syncing.mutate(accountId, {
      onError: (failure) => {
        if (failure instanceof ApiFailure && unsaid.includes(failure.code)) return;
        this.refused.set({ failure, stood: syncsWord(this.accounts.data()?.accounts ?? []) });
      },
    });
  }

  protected dismissStale(): void {
    this.staleDismissed.set(true);
    handFocusOver(this.host, this.injector, '[data-sync-now]');
  }

  protected drawAgain(): void {
    this.picks.set(drawn(this.neverLaunched(), PICKS));
  }
}

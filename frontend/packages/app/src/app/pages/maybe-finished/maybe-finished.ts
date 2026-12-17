import {
  type AnimationCallbackEvent,
  Component,
  DOCUMENT,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronLeft, LucideChevronRight, LucideInfinity } from '@lucide/angular';
import {
  ApiFailure,
  GameQueries,
  type LibraryGame,
  LibraryQueries,
  Waiting,
  readAt,
} from '@respawn/data';
import { BackLink, Banner, Button, Card, Heart, Placeholder, Skeleton } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { saidCount } from '@app/format/format';
import { LanguageSetting } from '@app/i18n/language';
import { handFocusOver } from '@app/layout/screen-focus';
import { DeckCard } from './components/deck-card';
import { type DeckAnswer, type Given, statusBefore, tally } from './deck';
import { cardArrives, cardComesUnder, cardLeaves, under } from './motion';

/** Where the system's shortcuts take Command rather than Control. */
const APPLE = /Mac|iPhone|iPad/.test(navigator.platform);

/**
 * The games that may be finished, one card at a time: their time reached the length IGDB's
 * players give them, and only the owner says whether they are finished. A card is swiped or
 * answered with a button: finished, not finished, or no end to reach. A game said finished may be
 * made a favourite from the line that says it, while the deck goes on. The last answer can be
 * taken back, a heart given with it too; once none is left, what was said is counted.
 *
 * An answer takes its card off at once, the API keeping it meanwhile: the next card does not wait
 * for it. Refused, the card comes back on top, to be answered again. Taking an answer back waits
 * for the API, and for every answer still on its way.
 *
 * The deck is the list read when the screen opened, never one kept from before: an answer takes a
 * game off the API's list, and the cards do not move under the hand that answers them. What was
 * said of a game before its answer is taken from that read, and put back as it was.
 */
@Component({
  selector: 'rs-maybe-finished',
  imports: [
    BackLink,
    RouterLink,
    TranslocoDirective,
    LucideChevronLeft,
    LucideChevronRight,
    LucideInfinity,
    Banner,
    Button,
    Card,
    Heart,
    Placeholder,
    QueryFailure,
    Skeleton,
    DeckCard,
  ],
  templateUrl: './maybe-finished.html',
  // A card dragged past the page's side is cut there rather than widening the page: no scroll bar
  // while it is dragged, on either side. It is cut at the window's edge, past the page's margin,
  // and dragged up, under the header rather than over its menu. The margins are written as lengths:
  // Chromium takes a margin made with var() as none, and --spacing() makes one.
  host: {
    '(document:keydown)': 'key($event)',
    class: 'block overflow-clip [overflow-clip-margin:1rem] wide:[overflow-clip-margin:2.5rem]',
  },
})
export class MaybeFinished {
  private readonly library = inject(LibraryQueries);
  private readonly gameQueries = inject(GameQueries);
  private readonly language = inject(LanguageSetting);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly document = inject(DOCUMENT);

  protected readonly currentLanguage = this.language.current;

  /** The deck: the list read on this visit, which nothing asks again while it is open. */
  protected readonly offered = injectQuery(() => this.library.maybeFinishedDeck());
  protected readonly cards = this.offered.data;

  /** "Ago" is counted from the moment the list was read. */
  protected readonly now = readAt(this.offered);

  /**
   * The answers of this visit, in order, those on their way with them: the cards are answered one
   * after the other.
   */
  protected readonly given = signal<readonly Given[]>([]);
  private readonly answered = computed(
    () => new Set(this.given().map((each) => each.game.game_id)),
  );
  /** The first card of the deck not answered: one whose answer was refused comes back first. */
  protected readonly current = computed(
    () => this.cards()?.find((game) => !this.answered().has(game.game_id)) ?? null,
  );
  /** The card after it, shown under it: the next of the deck not answered. */
  protected readonly next = computed(() => {
    const current = this.current();
    return (
      this.cards()?.find((game) => game !== current && !this.answered().has(game.game_id)) ?? null
    );
  });
  protected readonly last = computed(() => this.given().at(-1) ?? null);
  /** A card's place in the deck, from 1: a card coming back takes its own, not the count of answers. */
  protected positionOf(game: LibraryGame): number {
    return (this.cards()?.indexOf(game) ?? -1) + 1;
  }

  /** How far the card shown leans towards an answer: the next one comes forward with it. */
  protected readonly lean = signal(0);
  protected readonly under = computed(() => under(this.lean()));
  /** How far the next card had come forward when the card above it was answered. */
  private promoted = 0;
  protected readonly counted = computed(() =>
    tally(this.given()).map((each) => ({
      answer: each.answer,
      ...saidCount(each.count, this.language.current()),
    })),
  );

  private readonly status = injectMutation(() => this.gameQueries.setStatus());
  private readonly notFinished = injectMutation(() => this.gameQueries.setNotFinished());
  private readonly endless = injectMutation(() => this.gameQueries.setEndless());
  private readonly favourite = injectMutation(() => this.gameQueries.setFavourite());
  /**
   * The favourites said or taken back on this visit, by game, as last asked: a game not in it is
   * what the deck read.
   */
  private readonly hearts = signal<ReadonlyMap<string, boolean>>(new Map());
  /** The games whose heart is on its way: pressed again meanwhile, it waits. */
  private readonly heartsSent = new Waiting();
  /** How many answers, or takings back, the API has not answered yet. */
  private readonly sending = signal(0);
  /** Whether an answer is being taken back: asked, waiting for the answers on their way, or sent. */
  protected readonly undoing = signal(false);
  /** The answer to take back once every answer on its way is answered. */
  private queuedUndo: Given | null = null;

  /**
   * An answer, its taking back, or a heart, the API refused: said until the next one is tried. A
   * "not finished" given or put back on a game never played (`not_played`) has a sentence of its
   * own: trying again would not help.
   */
  protected readonly refused = signal<'answer' | 'not_played' | 'undo' | 'favourite' | null>(null);

  /** A card coming back, refused or taken back: it comes from the side it left by. */
  private back: Given | null = null;

  /** Answers the card shown, which leaves at once; refused, it comes back on top. */
  protected answer(answer: DeckAnswer): void {
    const game = this.current();
    if (!game) return;
    const said: Given = { game, answer };
    this.refused.set(null);
    this.promoted = this.lean();
    this.lean.set(0);
    this.given.update((given) => [...given, said]);
    if (!this.current()) this.reachEnd();
    void this.sent(this.send(game, answer, true)).then(
      () => this.settled(),
      (failure: unknown) => {
        // The deck had ended on this answer: its card comes back, and so do the buttons.
        const heading = this.doneHeading();
        const ended = !!heading && this.document.activeElement === heading;
        this.back = said;
        this.given.update((given) => given.filter((each) => each !== said));
        if (ended) this.focusAfterRender(`[data-answer="${answer}"]`);
        this.refused.set(notPlayed(failure) ? 'not_played' : 'answer');
        this.settled();
      },
    );
  }

  /**
   * The last card was answered: the buttons that answered it are gone, and the card that says
   * the deck is done takes the focus, by its heading, so the end is heard.
   */
  private reachEnd(): void {
    this.focusAfterRender('[data-deck-done] h2');
  }

  private doneHeading(): HTMLElement | null {
    return this.host.nativeElement.querySelector<HTMLElement>('[data-deck-done] h2');
  }

  private focusAfterRender(selector: string): void {
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>(selector)?.focus(), {
      injector: this.injector,
    });
  }

  /**
   * Takes the last answer back: its card is shown again once the API forgot the answer. Asked
   * while answers are on their way, it waits for them all.
   */
  protected undo(): void {
    const last = this.last();
    if (!last || this.undoing()) return;
    this.refused.set(null);
    this.undoing.set(true);
    if (this.sending() > 0) {
      this.queuedUndo = last;
      return;
    }
    this.takeBack(last);
  }

  /**
   * An answer of the API came: once none is on its way, the undo asked meanwhile is sent, if its
   * answer is still the last one. One refused, or another given since, is not what was asked.
   */
  private settled(): void {
    const queued = this.queuedUndo;
    if (!queued || this.sending() > 0) return;
    this.queuedUndo = null;
    if (this.last() === queued) this.takeBack(queued);
    else this.undoing.set(false);
  }

  private takeBack(last: Given): void {
    void this.sent(this.send(last.game, last.answer, false))
      .then(
        () => {
          const host = this.host.nativeElement;
          // Taken back by the keyboard with nothing focused, nothing is to hand over.
          const held = host.contains(this.document.activeElement);
          this.back = last;
          this.given.update((given) => given.filter((each) => each !== last));
          if (held) handFocusOver(host, this.injector, `[data-answer="${last.answer}"]`);
        },
        (failure: unknown) => this.refused.set(notPlayed(failure) ? 'not_played' : 'undo'),
      )
      .finally(() => this.undoing.set(false));
  }

  /** Whether the game is a favourite, as last asked on this visit, or as the deck read it. */
  protected loved(game: LibraryGame): boolean {
    return this.hearts().get(game.game_id) ?? game.favourite_since !== null;
  }

  /** Whether the game's heart is on its way to the API. */
  protected hearting(game: LibraryGame): boolean {
    return this.heartsSent.has(game.game_id);
  }

  /**
   * Makes the game just said finished a favourite, or no longer one: shown at once, put back as it
   * was when refused. Pressed again before the API answered, it waits: two requests on their way
   * could be kept in either order. While an answer is taken back it waits too: its heart goes with
   * it. Only a heart refused before is no longer said.
   */
  protected toggleFavourite(game: LibraryGame): void {
    const id = game.game_id;
    if (this.hearting(game) || this.undoing()) return;
    const was = this.loved(game);
    if (this.refused() === 'favourite') this.refused.set(null);
    this.setHeart(id, !was);
    void this.heartsSent
      .during(id, () => this.sent(this.favourite.mutateAsync({ id, favourite: !was })))
      .then(
        () => this.settled(),
        () => {
          this.setHeart(id, was);
          this.refused.set('favourite');
          this.settled();
        },
      );
  }

  private setHeart(id: string, favourite: boolean): void {
    this.hearts.update((hearts) => new Map(hearts).set(id, favourite));
  }

  /** Undo's shortcut as this system writes it. */
  protected readonly undoKey = APPLE ? '⌘Z' : 'Ctrl+Z';

  /**
   * The keyboard answers as the buttons do: left not finished, right finished, up no end, and the
   * system's undo takes the last answer back. Never while a field is written in, nor from what
   * stands outside the deck (the header's menu, its tabs), nor with another key held, so the
   * browser's shortcuts stay its own. The page never scrolls sideways, so left, right and undo
   * answer from anywhere on the screen, with nothing focused, or with the focus on the screen's
   * `main`, where it is put when the screen is shown. Up scrolls the page: it answers only from
   * the answers' buttons, the deck's only focusable part.
   */
  protected key(event: KeyboardEvent): void {
    if (event.defaultPrevented || event.isComposing || writing(event.target)) return;
    if (!this.onScreen(event.target)) return;
    const answers = this.host.nativeElement.querySelector('[data-answers]');
    const onDeck = event.target instanceof Node && !!answers?.contains(event.target);
    const held = APPLE ? event.metaKey && !event.ctrlKey : event.ctrlKey && !event.metaKey;
    if (held && !event.altKey && !event.shiftKey && event.key.toLowerCase() === 'z') {
      event.preventDefault();
      this.undo();
      return;
    }
    if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
    const answer = KEYS[event.key];
    if (!answer || !this.current() || (answer === 'endless' && !onDeck)) return;
    event.preventDefault();
    if (!event.repeat) this.answer(answer);
  }

  /** Whether a key was pressed on this screen, on its `main`, or with nothing focused. */
  private onScreen(target: EventTarget | null): boolean {
    return (
      !(target instanceof Element) ||
      target === this.document.body ||
      target === this.document.documentElement ||
      target === this.host.nativeElement.closest('main') ||
      this.host.nativeElement.contains(target)
    );
  }

  /** A card leaving: answered, it goes on the side of its answer; put under another, it fades. */
  protected leave(event: AnimationCallbackEvent): void {
    const id = event.target.querySelector('[data-deck-card]')?.getAttribute('data-game');
    const said = this.given().find((each) => each.game.game_id === id);
    cardLeaves(event.target, said?.answer ?? null, event.animationComplete);
  }

  /** The card shown coming: back from the side it left by, or new over the deck. */
  protected arrive(event: AnimationCallbackEvent): void {
    const back = this.back?.game.game_id === this.current()?.game_id ? this.back : null;
    this.back = null;
    const promoted = this.promoted;
    this.promoted = 0;
    cardArrives(event.target, back?.answer ?? null, promoted, event.animationComplete);
  }

  /** The next card coming under the deck. */
  protected comeUnder(event: AnimationCallbackEvent): void {
    cardComesUnder(event.target, event.animationComplete);
  }

  /** Counts a request while the API has not answered it. */
  private sent<T>(request: Promise<T>): Promise<T> {
    this.sending.update((count) => count + 1);
    return request.finally(() => this.sending.update((count) => count - 1));
  }

  /**
   * Says an answer of a game, or takes it back (`said` false): what the game had before, as the
   * deck read it, is put back as it was, its date with it.
   */
  private send(game: LibraryGame, answer: DeckAnswer, said: boolean): Promise<unknown> {
    const id = game.game_id;
    switch (answer) {
      case 'finished': {
        if (said) return this.status.mutateAsync({ id, status: 'finished' });
        const before = statusBefore(game);
        const putBack = () =>
          this.status.mutateAsync({ id, status: before?.value ?? null, since: before?.since });
        // A heart given or taken with the answer goes with it, first: the game is put back as the
        // deck read it, its date with it. Refused, nothing was taken back; the status refused
        // after it, the heart is back and the answer stays, to take back again.
        const was = game.favourite_since;
        if (this.loved(game) === (was !== null)) return putBack();
        const heart =
          was === null
            ? this.favourite.mutateAsync({ id, favourite: false })
            : this.favourite.mutateAsync({ id, favourite: true, since: was });
        return heart
          .then(() =>
            this.hearts.update((hearts) => {
              const kept = new Map(hearts);
              kept.delete(id);
              return kept;
            }),
          )
          .then(putBack);
      }
      case 'not_finished':
        return this.notFinished.mutateAsync({
          id,
          notFinished: said || (game.not_finished ?? false),
        });
      case 'endless':
        return this.endless.mutateAsync({ id, endless: said });
    }
  }
}

/** The keys that answer, as the buttons are laid out: "no end" lifts the card. */
const KEYS: Partial<Record<string, DeckAnswer>> = {
  ArrowLeft: 'not_finished',
  ArrowRight: 'finished',
  ArrowUp: 'endless',
};

/** Whether a key goes to something written in: a field, a list to choose from, an editable text. */
function writing(target: EventTarget | null): boolean {
  return (
    target instanceof HTMLElement &&
    (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName))
  );
}

/** Whether the API refused a "not finished" because the game was never played. */
function notPlayed(failure: unknown): boolean {
  return failure instanceof ApiFailure && failure.code === 'not_played';
}

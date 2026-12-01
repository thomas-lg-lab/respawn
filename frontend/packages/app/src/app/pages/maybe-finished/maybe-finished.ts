import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronLeft, LucideChevronRight, LucideInfinity } from '@lucide/angular';
import { GameQueries, type LibraryGame, LibraryQueries } from '@respawn/data';
import { Banner, Button, Card, Skeleton } from '@respawn/ui';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { failureKey } from '@app/errors/failure-message';
import { LanguageSetting } from '@app/i18n/language';
import { DeckCard } from './components/deck-card';
import { type DeckAnswer, type Given, statusBefore, tally } from './deck';

/**
 * The games that may be finished, one card at a time: their time reached the length IGDB's
 * players give them, and only the owner says whether they are finished. A card is swiped or
 * answered with a button: finished, not finished, or no end to reach. The last answer can be
 * taken back; once none is left, what was said is counted.
 *
 * The deck is the list read when the screen opened, never one kept from before: an answer takes a
 * game off the API's list, and the cards do not move under the hand that answers them. What was
 * said of a game before its answer is taken from that read, and put back as it was.
 */
@Component({
  selector: 'rs-maybe-finished',
  imports: [
    RouterLink,
    TranslocoDirective,
    LucideChevronLeft,
    LucideChevronRight,
    LucideInfinity,
    Banner,
    Button,
    Card,
    Skeleton,
    DeckCard,
  ],
  templateUrl: './maybe-finished.html',
  // A card dragged past the page's side is cut there rather than widening the page: no scroll bar
  // while it is dragged, on either side. It is cut at the window's edge, past the page's margin.
  host: {
    class:
      'block overflow-x-clip [overflow-clip-margin:--spacing(4)] wide:[overflow-clip-margin:--spacing(10)]',
  },
})
export class MaybeFinished {
  private readonly library = inject(LibraryQueries);
  private readonly gameQueries = inject(GameQueries);
  private readonly language = inject(LanguageSetting);

  protected readonly failureKey = failureKey;
  protected readonly currentLanguage = this.language.current;

  /** The deck: the list read on this visit, which nothing asks again while it is open. */
  protected readonly offered = injectQuery(() => this.library.maybeFinishedDeck());
  protected readonly cards = this.offered.data;

  /** "Ago" is counted from the moment the list was read. */
  protected readonly now = computed(() => this.offered.dataUpdatedAt() || Date.now());

  /** The answers of this visit, in order: the cards are answered one after the other. */
  protected readonly given = signal<readonly Given[]>([]);
  protected readonly current = computed(() => this.cards()?.[this.given().length] ?? null);
  protected readonly last = computed(() => this.given().at(-1) ?? null);
  protected readonly counted = computed(() => tally(this.given()));

  private readonly status = injectMutation(() => this.gameQueries.setStatus());
  private readonly notFinished = injectMutation(() => this.gameQueries.setNotFinished());
  private readonly endless = injectMutation(() => this.gameQueries.setEndless());
  protected readonly busy = computed(
    () => this.status.isPending() || this.notFinished.isPending() || this.endless.isPending(),
  );

  /** An answer, or its taking back, the API refused: said until the next one is tried. */
  protected readonly refused = signal<'answer' | 'undo' | null>(null);

  /** Answers the card shown; it is taken off the deck once the API kept the answer. */
  protected answer(answer: DeckAnswer): void {
    const game = this.current();
    if (!game || this.busy()) return;
    this.refused.set(null);
    void this.send(game, answer, true).then(
      () => this.given.update((given) => [...given, { game, answer }]),
      () => this.refused.set('answer'),
    );
  }

  /** Takes the last answer back: its card is shown again once the API forgot the answer. */
  protected undo(): void {
    const last = this.last();
    if (!last || this.busy()) return;
    this.refused.set(null);
    void this.send(last.game, last.answer, false).then(
      () => this.given.update((given) => given.slice(0, -1)),
      () => this.refused.set('undo'),
    );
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
        return this.status.mutateAsync({
          id,
          status: before?.value ?? null,
          since: before?.since,
        });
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

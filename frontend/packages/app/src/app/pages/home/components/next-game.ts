import { Component, computed, input, linkedSignal, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronLeft, LucideChevronRight } from '@lucide/angular';
import { Banner, Button, Card, Cover, Label, Placeholder, Skeleton } from '@respawn/ui';
import { ProposalReason } from '@app/components/proposal-reason/proposal-reason';
import { GameLink } from '@app/games/game-link';
import type { AsideTrouble, ProposalView } from '@app/games/next-game';

/**
 * What the block has to show: games to propose, nothing yet because no game was played long
 * enough (or its tags were not read yet), nothing left because every game was set aside, or,
 * every game read being set aside while more are proposed, the next ones being read or not read.
 */
export type NextGameState = 'games' | 'first' | 'aside' | 'reading' | 'unread';

/**
 * The next game to play, as a block of the home: one proposal in large (its cover, its length,
 * the games played it is close to, the features that weigh most, each with its gauge), the
 * others in a row of covers under a cursor, and the way to the records page. "Set aside" hides
 * the one shown for a while; the line that says so takes it back.
 */
@Component({
  selector: 'rs-next-game-block',
  imports: [
    RouterLink,
    TranslocoDirective,
    LucideChevronLeft,
    LucideChevronRight,
    Banner,
    Button,
    Card,
    Cover,
    Label,
    Placeholder,
    Skeleton,
    GameLink,
    ProposalReason,
  ],
  templateUrl: './next-game.html',
})
export class NextGameBlock {
  readonly proposals = input.required<readonly ProposalView[]>();
  readonly state = input.required<NextGameState>();
  /** The name of the game just set aside, while that can be taken back; `undefined` for none. */
  readonly setAsideName = input<string | null | undefined>(undefined);
  /** An answer is on its way: the keys wait. */
  readonly waiting = input(false);
  /** Setting a game aside, or taking it back, went wrong, and how; `null` for nothing. */
  readonly trouble = input<AsideTrouble | null>(null);

  readonly setAside = output<string>();
  readonly undo = output<void>();
  /** Read the next proposals again, which could not be read. */
  readonly retry = output<void>();

  /**
   * The proposal shown in large, by its place in the row. A game set aside leaves the row and
   * the next one takes its place; past the end, the last one is shown.
   */
  private readonly picked = linkedSignal<readonly ProposalView[], number>({
    source: this.proposals,
    computation: (_, previous) => previous?.value ?? 0,
  });
  protected readonly index = computed(() =>
    Math.min(this.picked(), Math.max(0, this.proposals().length - 1)),
  );
  protected readonly shown = computed(() => this.proposals()[this.index()]);

  protected pick(index: number): void {
    const count = this.proposals().length;
    if (count) this.picked.set((index + count) % count);
  }

  protected asideShown(): void {
    const shown = this.shown();
    if (shown && !this.waiting()) this.setAside.emit(shown.id);
  }

  /** The screen takes the game back, and hands the focus on once the line has left. */
  protected undone(): void {
    if (!this.waiting()) this.undo.emit();
  }
}

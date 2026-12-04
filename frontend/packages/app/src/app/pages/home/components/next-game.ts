import {
  Component,
  ElementRef,
  computed,
  input,
  linkedSignal,
  output,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronLeft, LucideChevronRight } from '@lucide/angular';
import { Banner, Button, Card, Cover, Label } from '@respawn/ui';
import { ProposalReason } from '@app/components/proposal-reason/proposal-reason';
import { GameLink } from '@app/games/game-link';
import type { ProposalView } from '@app/games/next-game';

/**
 * What the block has to show: games to propose, nothing yet because no game was played long
 * enough (or its tags were not read yet), or nothing left because every game was set aside.
 */
export type NextGameState = 'games' | 'first' | 'aside';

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
  /** Setting a game aside, or taking it back, was refused. */
  readonly refused = input(false);

  readonly setAside = output<string>();
  readonly undo = output<void>();

  private readonly asideKey = viewChild<string, ElementRef<HTMLElement>>('asideKey', {
    read: ElementRef,
  });
  private readonly recordsLink = viewChild<string, ElementRef<HTMLElement>>('recordsLink', {
    read: ElementRef,
  });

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

  protected undone(): void {
    if (!this.waiting()) this.undo.emit();
  }

  /**
   * Once a game set aside is taken back, the line leaves with its button: the focus goes to the
   * key that sets the game shown aside, or, with no game shown, to the way to the records.
   */
  takeFocusBack(): void {
    (this.asideKey() ?? this.recordsLink())?.nativeElement.focus();
  }
}

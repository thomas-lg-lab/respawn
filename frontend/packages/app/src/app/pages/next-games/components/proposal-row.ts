import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Button, Cover, Label } from '@respawn/ui';
import { ProposalReason } from '@app/components/proposal-reason/proposal-reason';
import { GameLink } from '@app/games/game-link';
import type { ProposalView } from '@app/games/next-game';

/**
 * One line of the records page: the rank, the game, "to resume" for a paused one, and its score
 * in six digits. Open, it shows the game's cover and why it is proposed, with the keys that set
 * it aside or go to it.
 */
@Component({
  selector: 'rs-proposal-row',
  imports: [TranslocoDirective, Button, Cover, Label, GameLink, ProposalReason],
  templateUrl: './proposal-row.html',
})
export class ProposalRow {
  readonly proposal = input.required<ProposalView>();
  /** Its place among the games shown, from 1. */
  readonly rank = input.required<number>();
  readonly open = input(false);
  /** An answer is on its way: the key waits. */
  readonly waiting = input(false);

  readonly toggled = output<void>();
  readonly setAside = output<void>();

  /** The rank as an arcade table writes it: "01". */
  protected rankShown(): string {
    return String(this.rank()).padStart(2, '0');
  }

  protected aside(): void {
    if (!this.waiting()) this.setAside.emit();
  }
}

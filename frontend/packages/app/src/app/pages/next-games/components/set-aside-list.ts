import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Button } from '@respawn/ui';
import { GameLink } from '@app/games/game-link';
import type { SetAsideView } from '@app/games/next-game';

/**
 * The games set aside from the proposals, at the foot of the records page: each with the day it
 * may be proposed again, and the button that puts it back among them now.
 */
@Component({
  selector: 'rs-set-aside-list',
  imports: [TranslocoDirective, Button, GameLink],
  templateUrl: './set-aside-list.html',
})
export class SetAsideList {
  readonly games = input.required<readonly SetAsideView[]>();
  /** An answer is on its way: the buttons wait. */
  readonly waiting = input(false);

  readonly putBack = output<string>();

  protected back(id: string): void {
    if (!this.waiting()) this.putBack.emit(id);
  }
}

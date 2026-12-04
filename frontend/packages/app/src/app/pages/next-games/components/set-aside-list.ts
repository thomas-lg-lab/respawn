import { Component, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import type { SetAsideGame } from '@respawn/data';
import { Button } from '@respawn/ui';
import { formatDate } from '@app/format/format';
import { GameLink } from '@app/games/game-link';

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
  readonly games = input.required<readonly SetAsideGame[]>();
  readonly language = input.required<string>();
  /** An answer is on its way: the buttons wait. */
  readonly waiting = input(false);

  readonly putBack = output<string>();

  protected readonly rows = computed(() =>
    this.games().map((each) => ({
      id: each.game.game_id,
      name: each.game.name,
      until: formatDate(each.until, this.language()),
    })),
  );

  protected back(id: string): void {
    if (!this.waiting()) this.putBack.emit(id);
  }
}

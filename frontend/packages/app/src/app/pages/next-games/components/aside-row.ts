import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Button, Label } from '@respawn/ui';

/** How many rows were made, so that each caption has an id of its own. */
let created = 0;

/**
 * A game set aside on this visit, left in its place on the records page: its rank, its name
 * struck, until when it is set aside, and the button that takes it back. That button takes the
 * focus once the game is set aside, and is described by the line saying until when, which a
 * screen reader reads with its name.
 */
@Component({
  selector: 'rs-aside-row',
  imports: [TranslocoDirective, Button, Label],
  templateUrl: './aside-row.html',
})
export class AsideRow {
  readonly name = input.required<string | null>();
  /** Its place in the table, from 1. */
  readonly rank = input.required<number>();
  /** The day it may be proposed again, written out; `null` while unknown. */
  readonly until = input<string | null>(null);
  /** An answer is on its way: the button waits. */
  readonly waiting = input(false);

  readonly undone = output<void>();

  protected readonly untilId = `rs-aside-row-${++created}-until`;

  /** The rank as an arcade table writes it: "01". */
  protected rankShown(): string {
    return String(this.rank()).padStart(2, '0');
  }

  protected undo(): void {
    if (!this.waiting()) this.undone.emit();
  }
}

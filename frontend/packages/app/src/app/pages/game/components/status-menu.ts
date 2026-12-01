import { Component, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideCheck, LucideChevronRight, LucideInfinity, LucideRotateCcw } from '@lucide/angular';
import type { GameStatus, StatusValue } from '@respawn/data';
import { Disclosure, DisclosurePanel, DisclosureTrigger } from '@respawn/ui';

/** The five statuses, in the order a game goes through them. */
export const STATUSES: readonly StatusValue[] = [
  'to_play',
  'playing',
  'paused',
  'finished',
  'dropped',
];

/** Gives each menu's title an id of its own, which its panel is named by. */
let menus = 0;

/**
 * What the account says of a game, as a pixel label above its title: its status, whether set by
 * hand or followed from its sessions, in the accent's colour only while it is being played, and
 * "no end" after it when said. The label is the button: a press opens the five statuses, the
 * "no end" mark, and, for a status set by hand, the way to give the game back to its sessions.
 * A pick is said at once and closes the panel.
 */
@Component({
  selector: 'rs-status-menu',
  imports: [
    TranslocoDirective,
    LucideCheck,
    LucideChevronRight,
    LucideInfinity,
    LucideRotateCcw,
    Disclosure,
    DisclosurePanel,
    DisclosureTrigger,
  ],
  templateUrl: './status-menu.html',
})
export class StatusMenu {
  /** The game's status; null while neither the account nor its sessions say one. */
  readonly status = input.required<GameStatus | null>();
  /** Whether the account says the game has no end to reach. */
  readonly endless = input.required<boolean>();
  /** While a change is on its way: the label opens nothing. */
  readonly pending = input(false);

  /** A status was picked; null gives the game back to its sessions. */
  readonly statusPicked = output<StatusValue | null>();
  /** "No end" was said, or taken back. */
  readonly endlessPicked = output<boolean>();
  /** The panel was opened, to change again. */
  readonly opened = output<void>();

  protected readonly statuses = STATUSES;
  protected readonly titleId = `rs-status-menu-title-${++menus}`;
  protected readonly byHand = computed(() => this.status()?.set_by === 'hand');

  protected pick(status: StatusValue | null, menu: Disclosure): void {
    menu.dismiss();
    // The status it has by hand already: nothing to say.
    if (status !== null && this.byHand() && status === this.status()?.value) return;
    this.statusPicked.emit(status);
  }

  protected toggleEndless(menu: Disclosure): void {
    menu.dismiss();
    this.endlessPicked.emit(!this.endless());
  }

  protected toggled(open: boolean): void {
    if (open) this.opened.emit();
  }
}

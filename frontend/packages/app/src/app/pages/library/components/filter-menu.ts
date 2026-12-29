import { Component, ElementRef, computed, input, output, viewChild } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronDown } from '@lucide/angular';
import { Button, Disclosure, DisclosurePanel, DisclosureTrigger, Overlay } from '@respawn/ui';
import type { FilterDimension } from '@app/games/game-list';
import { type FilterChoice, FilterChoiceList } from './filter-choices';
import { PickedCount } from './picked-count';

/**
 * One dimension of the library's filters (the genres, the themes, the stores' tags, the lengths, the
 * statuses) on a computer: a button that says how many of its choices are picked, and a panel of
 * them that opens under it. It holds none of the choices: the screen does. A phone has them all in
 * one sheet, `FilterSheet`.
 */
@Component({
  selector: 'rs-filter-menu',
  imports: [
    Overlay,
    TranslocoDirective,
    Button,
    Disclosure,
    DisclosurePanel,
    DisclosureTrigger,
    FilterChoiceList,
    PickedCount,
    LucideChevronDown,
  ],
  templateUrl: './filter-menu.html',
})
export class FilterMenu {
  readonly kind = input.required<FilterDimension>();
  readonly choices = input.required<readonly FilterChoice[]>();
  readonly language = input.required<string>();

  readonly toggled = output<string>();
  readonly cleared = output<void>();

  /** The button that opens the panel. */
  private readonly trigger = viewChild.required<DisclosureTrigger, ElementRef<HTMLButtonElement>>(
    DisclosureTrigger,
    { read: ElementRef },
  );

  protected readonly picked = computed(
    () => this.choices().filter((choice) => choice.picked).length,
  );

  /** Puts the focus on the button that opens the menu. */
  focus(): void {
    this.trigger().nativeElement.focus();
  }
}

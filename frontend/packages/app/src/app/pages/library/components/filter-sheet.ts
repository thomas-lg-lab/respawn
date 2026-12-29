import { Component, ElementRef, input, output, signal, viewChild } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronDown, LucideX } from '@lucide/angular';
import { Button, Heart, Sheet } from '@respawn/ui';
import type { FilterDimension } from '@app/games/game-list';
import { FILTER_KINDS, FilterChoiceList, type FilterChoices, saidUnder } from './filter-choices';
import { PickedCount } from './picked-count';

/**
 * The library's filters on a phone: one button that says how many are picked, and a sheet with a
 * section per dimension, the favourites, and "See N games" to go back to the list, which follows
 * each pick behind it. It holds none of the choices: the screen does.
 */
@Component({
  selector: 'rs-filter-sheet',
  imports: [
    TranslocoDirective,
    Button,
    Heart,
    Sheet,
    FilterChoiceList,
    PickedCount,
    LucideChevronDown,
    LucideX,
  ],
  host: { '(window:resize)': 'closeOnWide()' },
  templateUrl: './filter-sheet.html',
})
export class FilterSheet {
  readonly choices = input.required<FilterChoices>();
  /** How many filters are picked, the favourites among them. */
  readonly picked = input.required<number>();
  readonly favourites = input.required<boolean>();
  readonly favouritesCount = input.required<string>();
  /** How many games the list holds, as "See N games" says it. */
  readonly shown = input.required<{ one: boolean; none: boolean; count: string }>();
  readonly language = input.required<string>();

  readonly toggled = output<{ kind: FilterDimension; choice: string }>();
  readonly cleared = output<FilterDimension>();
  readonly favouritesToggled = output<void>();
  readonly allCleared = output<void>();

  protected readonly kinds = FILTER_KINDS;
  /** The one section unfolded: two long lists of tags would hide the rest. */
  protected readonly unfolded = signal<FilterDimension | null>(null);

  private readonly trigger = viewChild.required<string, ElementRef<HTMLButtonElement>>('trigger', {
    read: ElementRef,
  });
  private readonly sheet = viewChild.required(Sheet);

  /** Puts the focus on the button that opens the sheet. */
  focus(): void {
    this.trigger().nativeElement.focus();
  }

  protected open(): void {
    this.unfolded.set(null);
    this.sheet().open();
  }

  protected unfold(kind: FilterDimension): void {
    this.unfolded.update((unfolded) => (unfolded === kind ? null : kind));
  }

  /** What a folded section says is picked in it. */
  protected pickedNames(kind: FilterDimension, said: (key: string) => string): string {
    const picked = this.choices()[kind].filter((choice) => choice.picked);
    const under = saidUnder(kind);
    return picked.map(({ id, label }) => (under ? said(under + id) : label)).join(', ');
  }

  /** Clears every filter; with none, the button says it is unavailable and keeps the focus. */
  protected clearAll(): void {
    if (this.picked()) this.allCleared.emit();
  }

  /** A phone turned on its side may be wide enough for the menus: they take over from the sheet. */
  protected closeOnWide(): void {
    if (this.sheet().shown() && !this.trigger().nativeElement.offsetParent) this.sheet().close();
  }
}

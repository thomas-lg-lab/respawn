import {
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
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
  /** The room grew and the menus took over from the open sheet: the focus is theirs to take. */
  readonly outgrown = output<void>();

  protected readonly kinds = FILTER_KINDS;
  /** The one section unfolded: two long lists of tags would hide the rest. */
  protected readonly unfolded = signal<FilterDimension | null>(null);

  private readonly trigger = viewChild.required<string, ElementRef<HTMLButtonElement>>('trigger', {
    read: ElementRef,
  });
  private readonly sheet = viewChild.required(Sheet);
  private readonly injector = inject(Injector);

  constructor() {
    const destroyed = inject(DestroyRef);
    // The button's own size, not the window's: `wide:` follows the app's width, which also
    // changes with a scrollbar, and the window says nothing of that.
    afterNextRender(() => {
      if (typeof ResizeObserver === 'undefined') return;
      const observer = new ResizeObserver(() => this.closeOnWide());
      observer.observe(this.trigger().nativeElement);
      destroyed.onDestroy(() => observer.disconnect());
    });
  }

  /** Puts the focus on the button that opens the sheet. */
  focus(): void {
    this.trigger().nativeElement.focus();
  }

  protected open(): void {
    this.unfolded.set(null);
    this.sheet().open();
  }

  /**
   * Unfolds a section, or folds it back. The one above that folds may have been long: its rows
   * gone, the heading pressed would be left above what the sheet shows.
   */
  protected unfold(kind: FilterDimension, event: Event): void {
    const heading = event.currentTarget as HTMLElement;
    this.unfolded.update((unfolded) => (unfolded === kind ? null : kind));
    // jsdom has no `scrollIntoView`.
    afterNextRender(() => heading.scrollIntoView?.({ block: 'nearest' }), {
      injector: this.injector,
    });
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
  private closeOnWide(): void {
    if (!this.sheet().shown() || this.trigger().nativeElement.offsetParent) return;
    this.sheet().close();
    this.outgrown.emit();
  }
}

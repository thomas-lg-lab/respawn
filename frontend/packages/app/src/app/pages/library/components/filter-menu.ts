import { Component, ElementRef, computed, input, output, signal, viewChild } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronDown, LucideSearch } from '@lucide/angular';
import { Button, Disclosure, DisclosurePanel, DisclosureTrigger, Overlay } from '@respawn/ui';
import { saidCount } from '@app/format/format';
import type { FilterDimension } from '@app/games/game-list';

/** What a filter menu offers: one row per choice, with how many games it would keep. */
export interface FilterChoice {
  readonly id: string;
  /**
   * As the row shows it: a genre or a theme as the game database names it, a store's tag in the
   * reader's language; a length or a status is said by its id.
   */
  readonly label: string;
  readonly count: string;
  readonly picked: boolean;
}

/** Lower case and without accents, so "role" finds "Role-playing". */
function plain(text: string): string {
  return text
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLowerCase();
}

/**
 * What each kind of menu says, by its keys of the translations: a choice by the game database's or
 * a store's name, or by its id under `said` for the menus of a few fixed choices (the four lengths,
 * the five statuses), which have no field to find one; and the rule several picked follow.
 */
const KINDS = {
  genres: { said: null, rule: 'ruleTags', of: 'Genres' },
  themes: { said: null, rule: 'ruleTags', of: 'Themes' },
  tags: { said: null, rule: 'ruleTags', of: 'Tags' },
  lengths: { said: 'length.', rule: 'ruleLengths', of: null },
  statuses: { said: 'status.', rule: 'ruleStatuses', of: null },
} as const satisfies Record<
  FilterDimension,
  { said: string | null; rule: string; of: string | null }
>;

export type FilterKind = FilterDimension;

/** The kinds of menu, in the order the toolbar shows them. */
export const FILTER_KINDS: readonly FilterKind[] = [
  'genres',
  'themes',
  'tags',
  'lengths',
  'statuses',
];

/** What each menu offers. */
export type FilterChoices = Readonly<Record<FilterKind, readonly FilterChoice[]>>;

/**
 * One dimension of the library's filters (the genres, the themes, the stores' tags, the lengths, the
 * statuses): a button that says how many of its choices are picked, and a panel of them to tick, with a field to find one
 * when there are many, the rule several picked follow, and the way to clear them. Under a
 * computer's pointer the panel opens under its button; on a phone it takes the toolbar's width,
 * and closes on "See N games". It holds none of the choices: the screen does.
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
    LucideChevronDown,
    LucideSearch,
  ],
  templateUrl: './filter-menu.html',
})
export class FilterMenu {
  readonly kind = input.required<FilterKind>();
  readonly choices = input.required<readonly FilterChoice[]>();
  /** How many games the list would show, as "See N games" says it. */
  readonly shown = input.required<{ one: boolean; none: boolean; count: string }>();
  readonly language = input.required<string>();

  readonly toggled = output<string>();
  readonly cleared = output<void>();

  /** Where a choice's name is among the translations; none when it is the choice's own label. */
  protected readonly said = computed(() => KINDS[this.kind()].said);
  /** The rule several picked follow, said by the menu's key. */
  protected readonly rule = computed(() => KINDS[this.kind()].rule);
  protected readonly typed = signal('');

  /** The button that opens the panel. */
  private readonly trigger = viewChild.required<DisclosureTrigger, ElementRef<HTMLButtonElement>>(
    DisclosureTrigger,
    { read: ElementRef },
  );

  /**
   * The order of the choices as the panel opened. The list puts the picked ones first and the
   * most borne next, and a pick changes both: while the panel is open the rows keep their
   * places, so the row ticked stays under the pointer and the next one where it was.
   */
  private readonly order = signal<ReadonlyMap<string, number> | null>(null);

  /**
   * The keys of the menu's sentences for its kind of tags (the genres, the themes or the stores'):
   * a field to find one, and what the list says when none is left. None for the fixed menus.
   */
  protected readonly words = computed(() => {
    const of = KINDS[this.kind()].of;
    return of && { find: 'find' + of, none: 'no' + of, empty: 'empty' + of };
  });

  protected readonly picked = computed(
    () => this.choices().filter((choice) => choice.picked).length,
  );
  /** How many are picked, as the button says it to a screen reader. */
  protected readonly pickedSaid = computed(() => saidCount(this.picked(), this.language()));

  protected readonly listed = computed(() => {
    const needle = plain(this.typed().trim());
    const order = this.order();
    // A choice the panel did not show as it opened goes after the others.
    const place = (choice: FilterChoice) => order?.get(choice.id) ?? Number.MAX_SAFE_INTEGER;
    const choices = order
      ? [...this.choices()].sort((a, b) => place(a) - place(b))
      : this.choices();
    return needle ? choices.filter((choice) => plain(choice.label).includes(needle)) : choices;
  });

  /** Opened again, the menu shows every choice, in the order they come in now. */
  protected openChanged(open: boolean): void {
    if (open) this.typed.set('');
    this.order.set(open ? new Map(this.choices().map((choice, at) => [choice.id, at])) : null);
  }

  /** Clears the picks; with none, the button says it is unavailable and keeps the focus. */
  protected clear(): void {
    if (this.picked()) this.cleared.emit();
  }

  /** Puts the focus on the button that opens the menu. */
  focus(): void {
    this.trigger().nativeElement.focus();
  }

  protected find(event: Event): void {
    this.typed.set((event.target as HTMLInputElement).value);
  }
}

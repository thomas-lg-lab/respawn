import { Component, computed, input, output, signal } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronDown, LucideSearch } from '@lucide/angular';
import { Button, Disclosure, DisclosurePanel, DisclosureTrigger, Overlay } from '@respawn/ui';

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
} as const satisfies Record<string, { said: string | null; rule: string; of: string | null }>;

export type FilterKind = keyof typeof KINDS;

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

  readonly toggled = output<string>();
  readonly cleared = output<void>();

  /** Where a choice's name is among the translations; none when it is the choice's own label. */
  protected readonly said = computed(() => KINDS[this.kind()].said);
  /** The rule several picked follow, said by the menu's key. */
  protected readonly rule = computed(() => KINDS[this.kind()].rule);
  protected readonly typed = signal('');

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

  protected readonly listed = computed(() => {
    const needle = plain(this.typed().trim());
    return needle
      ? this.choices().filter((choice) => plain(choice.label).includes(needle))
      : this.choices();
  });

  /** Opened again, the menu shows every choice. */
  protected openChanged(open: boolean): void {
    if (open) this.typed.set('');
  }

  protected find(event: Event): void {
    this.typed.set((event.target as HTMLInputElement).value);
  }
}

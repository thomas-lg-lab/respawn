import { Component, computed, input, linkedSignal, output, untracked } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideSearch } from '@lucide/angular';
import { Button } from '@respawn/ui';
import type { FilterDimension } from '@app/games/game-list';
import { plain } from '@app/games/title-search';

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

/** Where the names of a kind's choices are among the translations; none when they are their own. */
export function saidUnder(kind: FilterDimension): string | null {
  return KINDS[kind].said;
}

/** The kinds of menu, in the order the toolbar shows them. */
export const FILTER_KINDS: readonly FilterDimension[] = [
  'genres',
  'themes',
  'tags',
  'lengths',
  'statuses',
];

/** What each menu offers. */
export type FilterChoices = Readonly<Record<FilterDimension, readonly FilterChoice[]>>;

/**
 * The choices of one dimension of the library's filters, to tick: a field to find one when there
 * are many, the rule several picked follow, and the way to clear them. What shows it says when it
 * is `open`: a menu on a computer, a section of the sheet of filters on a phone.
 */
@Component({
  selector: 'rs-filter-choices',
  imports: [TranslocoDirective, Button, LucideSearch],
  host: { class: 'flex min-h-0 flex-col' },
  templateUrl: './filter-choices.html',
})
export class FilterChoiceList {
  readonly kind = input.required<FilterDimension>();
  readonly choices = input.required<readonly FilterChoice[]>();
  readonly open = input.required<boolean>();

  readonly toggled = output<string>();
  readonly cleared = output<void>();

  /** Where a choice's name is among the translations; none when it is the choice's own label. */
  protected readonly said = computed(() => saidUnder(this.kind()));
  /** The rule several picked follow, said by the menu's key. */
  protected readonly rule = computed(() => KINDS[this.kind()].rule);
  /** What is typed to find a choice; opened again, every choice is shown. */
  protected readonly typed = linkedSignal({ source: this.open, computation: () => '' });

  /**
   * The order of the choices as they were opened. The list puts the picked ones first and the
   * most borne next, and a pick changes both: while it is open the rows keep their places, so
   * the row ticked stays under the pointer and the next one where it was.
   */
  private readonly order = computed<ReadonlyMap<string, number> | null>(() =>
    this.open() ? new Map(untracked(this.choices).map((choice, at) => [choice.id, at])) : null,
  );

  /**
   * The keys of the menu's sentences for its kind of tags (the genres, the themes or the stores'):
   * a field to find one, and what the list says when none is left. None for the fixed menus.
   */
  protected readonly words = computed(() => {
    const of = KINDS[this.kind()].of;
    return of && { find: 'find' + of, none: 'no' + of, empty: 'empty' + of };
  });

  protected readonly picked = computed(() => this.choices().some((choice) => choice.picked));

  protected readonly listed = computed(() => {
    const needle = plain(this.typed().trim());
    const order = this.order();
    // A choice that was not there as the list opened goes after the others.
    const place = (choice: FilterChoice) => order?.get(choice.id) ?? Number.MAX_SAFE_INTEGER;
    const choices = order
      ? [...this.choices()].sort((a, b) => place(a) - place(b))
      : this.choices();
    return needle ? choices.filter((choice) => plain(choice.label).includes(needle)) : choices;
  });

  /** Clears the picks; with none, the button says it is unavailable and keeps the focus. */
  protected clear(): void {
    if (this.picked()) this.cleared.emit();
  }

  protected find(event: Event): void {
    this.typed.set((event.target as HTMLInputElement).value);
  }
}

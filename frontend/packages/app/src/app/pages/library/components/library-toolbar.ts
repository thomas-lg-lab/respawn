import {
  Component,
  ElementRef,
  computed,
  input,
  output,
  viewChild,
  viewChildren,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideX } from '@lucide/angular';
import { Button, Heart, Pill, PillGroup, Select } from '@respawn/ui';
import { formatCount } from '@app/format/format';
import {
  FILTERS,
  type FilterDimension,
  type LibraryFilter,
  type LibraryFilters,
  type LibrarySort,
  type LibraryView,
  NO_FILTERS,
  SORTS,
  VIEWS,
  dropped,
  shortTag,
  toggled,
} from '@app/games/game-list';
import { FILTER_KINDS, type FilterChoices, type FilterKind, FilterMenu } from './filter-menu';

/**
 * A filter shown as a chip: a tag, shortened when long, with its whole name kept; or a length,
 * or a span of neighbouring lengths read as one, or a status, said by its key of the translations.
 */
interface Chip {
  readonly key: string;
  readonly label: string;
  /** A tag's name as the game database or the store writes it; none for a length or a status. */
  readonly full: string | null;
  /** The menu whose choices it stands for, and those choices. */
  readonly dimension: FilterDimension;
  readonly choices: readonly string[];
}

/** Neighbouring lengths picked together, read as one span. */
const SPANS: Record<string, string> = {
  'short,medium': 'filters.span.shortMedium',
  'medium,long': 'filters.span.mediumLong',
  'short,medium,long': 'filters.span.known',
};

const NO_CHOICES: FilterChoices = { genres: [], themes: [], tags: [], lengths: [], statuses: [] };

/**
 * What narrows, orders and shows the library: the filters as a row above the rest, each with
 * how many games it would keep, the title that was searched with the way back to every game,
 * the menus and what they keep as chips, the games as covers or as a list, and their order. It
 * holds none of it: it says the filters the screen should show next, whole, and the screen
 * writes them.
 */
@Component({
  selector: 'rs-library-toolbar',
  imports: [TranslocoDirective, Button, Heart, Pill, PillGroup, Select, FilterMenu, LucideX],
  templateUrl: './library-toolbar.html',
})
export class LibraryToolbar {
  /** The title the header's search asked for; empty when the whole library is listed. */
  readonly search = input.required<string>();
  /** What narrows the library now. */
  readonly filters = input<LibraryFilters>(NO_FILTERS);
  /** What each menu offers; the picked choices are among them, so they can be unpicked. */
  readonly choices = input<FilterChoices>(NO_CHOICES);
  /** How many favourites the other filters keep, in the reader's language. */
  readonly favouritesCount = input('0');
  /** How many games the list holds, as a phone's menu says it. */
  readonly listed = input<{ one: boolean; none: boolean; count: string }>({
    one: false,
    none: true,
    count: '0',
  });
  readonly sort = input.required<LibrarySort>();
  readonly view = input.required<LibraryView>();
  readonly counts = input.required<Record<LibraryFilter, number>>();
  readonly language = input.required<string>();

  readonly searchCleared = output<void>();
  /** The filters to show next, whole: one picked, unpicked, taken off or cleared. */
  readonly filtersChanged = output<LibraryFilters>();
  readonly sortPicked = output<LibrarySort>();
  readonly viewPicked = output<LibraryView>();

  protected readonly kinds = FILTER_KINDS;
  protected readonly sorts = SORTS;
  protected readonly views = VIEWS;

  protected readonly filterPills = computed(() =>
    FILTERS.map((id) => ({ id, count: formatCount(this.counts()[id], this.language()) })),
  );

  /**
   * What the menus keep, as chips: the genres and themes, the stores' tags (by the names their
   * menu gives them), the lengths, neighbours read as one span, then the statuses.
   */
  protected readonly chips = computed<Chip[]>(() => {
    const { tags, storeTags, lengths, statuses } = this.filters();
    const storeTagNames = new Map(this.choices().tags.map((choice) => [choice.id, choice.label]));
    const tagChips = tags.map((tag): Chip => ({
      key: 'tag:' + tag,
      label: shortTag(tag),
      full: tag,
      // The genres and the themes are one list of tags: taking one off is the same either way.
      dimension: 'genres',
      choices: [tag],
    }));
    const storeTagChips = storeTags.map((key): Chip => {
      const label = storeTagNames.get(key) ?? key;
      return { key: 'store-tag:' + key, label, full: label, dimension: 'tags', choices: [key] };
    });
    const known = lengths.filter((length) => length !== 'unknown');
    const span = SPANS[known.join(',')];
    const lengthChip = (label: string, choices: readonly string[]): Chip => ({
      key: 'length:' + choices.join(','),
      label,
      full: null,
      dimension: 'lengths',
      choices,
    });
    const lengthChips = span
      ? [lengthChip(span, known)]
      : known.map((length) => lengthChip('filters.length.' + length, [length]));
    if (lengths.includes('unknown')) {
      lengthChips.push(lengthChip('filters.length.unknown', ['unknown']));
    }
    const statusChips = statuses.map((status): Chip => ({
      key: 'status:' + status,
      label: 'filters.status.' + status,
      full: null,
      dimension: 'statuses',
      choices: [status],
    }));
    return [...tagChips, ...storeTagChips, ...lengthChips, ...statusChips];
  });

  /** The first menu, where the focus goes when what was pressed leaves and nothing takes its place. */
  private readonly firstMenu = viewChild.required(FilterMenu);
  private readonly chipButtons = viewChildren<string, ElementRef<HTMLElement>>('chip', {
    read: ElementRef,
  });

  /** Another filter of the row. */
  protected pickFilter(filter: LibraryFilter): void {
    this.filtersChanged.emit({ ...this.filters(), filter });
  }

  /** A choice of a menu picked, or unpicked. */
  protected toggle(kind: FilterKind, choice: string): void {
    this.filtersChanged.emit(toggled(this.filters(), kind, choice));
  }

  /** A menu's picks all taken off: the ones it shows as picked. */
  protected clear(kind: FilterKind): void {
    const picked = this.choices()[kind].filter((choice) => choice.picked);
    this.filtersChanged.emit(
      dropped(
        this.filters(),
        kind,
        picked.map((choice) => choice.id),
      ),
    );
  }

  /** The favourites alone, or every game again. */
  protected toggleFavourites(): void {
    this.filtersChanged.emit({ ...this.filters(), favourites: !this.filters().favourites });
  }

  /**
   * A chip pressed leaves with its filter: the focus goes to the chip that takes its place, to
   * the one before when it was the last, or to the first menu when it was alone.
   */
  protected drop(chip: Chip, at: number): void {
    const chips = this.chipButtons();
    const next = chips[at + 1] ?? chips[at - 1];
    if (next) next.nativeElement.focus();
    else this.firstMenu().focus();
    this.filtersChanged.emit(dropped(this.filters(), chip.dimension, chip.choices));
  }

  /** "Clear the search" leaves with the search: the focus goes to the first menu, the next control. */
  protected clearSearch(): void {
    this.firstMenu().focus();
    this.searchCleared.emit();
  }

  protected pickSort(event: Event): void {
    const picked = (event.target as HTMLSelectElement).value;
    const sort = SORTS.find((each) => each === picked);
    if (sort) this.sortPicked.emit(sort);
  }
}

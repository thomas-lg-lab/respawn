import {
  Component,
  ElementRef,
  afterNextRender,
  computed,
  input,
  output,
  viewChild,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { followSize } from '@respawn/ui';
import { formatMonthOf, saidPlaytime } from '@app/format/format';
import type { Calendar, CalendarCell, MonthKey } from '../game-view';

const SHADES = [1, 2, 3, 4] as const;

/** A month's name as the calendar heads it: short, or a letter where the columns are narrow. */
interface MonthName {
  readonly short: string;
  readonly narrow: string;
}

const monthNamesOf = new Map<string, MonthName[]>();

/** The twelve months' names as the language writes them: "janv" and "J", "févr" and "F". */
function monthNames(language: string): MonthName[] {
  let names = monthNamesOf.get(language);
  if (!names) {
    const short = new Intl.DateTimeFormat(language, { month: 'short', timeZone: 'UTC' });
    const narrow = new Intl.DateTimeFormat(language, { month: 'narrow', timeZone: 'UTC' });
    names = Array.from({ length: 12 }, (_, index) => ({
      short: short.format(Date.UTC(2026, index, 15)).replace(/\.$/, ''),
      narrow: narrow.format(Date.UTC(2026, index, 15)),
    }));
    monthNamesOf.set(language, names);
  }
  return names;
}

/**
 * What was played of a game month by month: a row of twelve cells per year, the years with
 * nothing folded into one line. A played month is as dark as its share of the game's best
 * month, so a game of 2,000 hours and one of 12 both show their shape. A played month can be
 * pressed: the page says what it holds under the calendar (projected). On a phone the
 * calendar slides sideways, the year staying in view, and opens on the latest months.
 */
@Component({
  selector: 'rs-month-calendar',
  imports: [TranslocoDirective],
  templateUrl: './month-calendar.html',
})
export class MonthCalendar {
  readonly calendar = input.required<Calendar>();
  /** The month pressed, shown under the calendar. */
  readonly selected = input<MonthKey | null>(null);
  readonly language = input.required<string>();
  readonly picked = output<MonthKey>();

  protected readonly shades = SHADES;
  protected readonly months = computed(() => monthNames(this.language()));

  /** Whether a month nothing counted is drawn: the line under the calendar says what that is. */
  protected readonly uncounted = computed(() =>
    this.calendar().rows.some(
      (row) => row.kind === 'year' && row.cells.some((cell) => cell.kind === 'uncounted'),
    ),
  );

  private readonly slider = viewChild.required<ElementRef<HTMLElement>>('slider');

  constructor() {
    // Opened on the latest months: where it slides, the current one is at its end. Again
    // whenever it changes width, so a window narrowed to a phone's opens it there too; never
    // when only its height does (a row more after a sync), which would undo the reader's slide.
    const toEnd = () => {
      const slider = this.slider().nativeElement;
      slider.scrollLeft = slider.scrollWidth;
    };
    afterNextRender(toEnd);
    let width: number | null = null;
    followSize(
      () => this.slider().nativeElement,
      (size) => {
        if (width !== null && size.width !== width) toEnd();
        width = size.width;
      },
    );
  }

  protected said(seconds: number) {
    return saidPlaytime(seconds, this.language());
  }

  protected name(cell: CalendarCell): string {
    return formatMonthOf(`${cell.month}-01`, this.language());
  }
}

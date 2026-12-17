import { Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Label, SegmentedBar } from '@respawn/ui';
import { RetryButton } from '@app/components/retry-button/retry-button';
import { formatCount, formatShare, ordinalForm, saidCount, saidPlaytime } from '@app/format/format';
import { GameLink } from '@app/games/game-link';
import type { Origin } from '@app/games/game-page';
import type { MonthDetail as Detail, MonthKey } from '../game-view';
import { monthName } from './month-calendar';

/** How many segments a game's bar has. */
const SEGMENTS = 16;

/**
 * The month pressed on the calendar: the game's time that month, its place among the games
 * played then, and those games, the most played first. Its words follow the page's game.
 * Each other game leads to its own page, which leads back where this one does, as a game
 * chosen in the search of this page does; the browser's way back returns here.
 */
@Component({
  selector: 'rs-month-detail',
  imports: [GameLink, TranslocoDirective, Label, RetryButton, SegmentedBar],
  templateUrl: './month-detail.html',
})
export class MonthDetail {
  readonly month = input.required<MonthKey>();
  /** What the month holds; `null` while it is asked. */
  readonly detail = input.required<Detail | null>();
  /** The month could not be read: the page's own time is still said, from its months. */
  readonly failed = input(false);
  /** The game's time that month, from its own months: said while the month is asked. */
  readonly seconds = input.required<number>();
  /** The page's game, named in its own row. */
  readonly gameName = input.required<string | null>();
  readonly language = input.required<string>();
  /** The screen this page leads back to. */
  readonly origin = input.required<Origin>();
  /** Asks again; settles once the answer or the refusal is there. */
  readonly retry = input.required<() => Promise<unknown>>();

  protected readonly segments = SEGMENTS;
  protected readonly name = computed(() => monthName(this.month(), this.language()));
  protected readonly time = computed(() =>
    saidPlaytime(this.detail()?.seconds || this.seconds(), this.language()),
  );

  /** "3rd of the 5 games played that month, 40 % of your 52 h", or "the only game". */
  protected readonly place = computed(() => {
    const detail = this.detail();
    if (!detail || detail.rank === 0) return null;
    const language = this.language();
    return {
      only: detail.count === 1,
      rank: formatCount(detail.rank, language),
      form: ordinalForm(detail.rank, language),
      count: formatCount(detail.count, language),
      share: formatShare(detail.seconds / detail.total, language),
      total: saidPlaytime(detail.total, language),
    };
  });

  protected readonly rows = computed(() =>
    (this.detail()?.rows ?? []).map((row) => ({
      ...row,
      name: row.own ? (this.gameName() ?? row.name) : row.name,
      time: saidPlaytime(row.seconds, this.language()),
    })),
  );

  protected readonly others = computed(() => {
    const others = this.detail()?.others;
    if (!others) return null;
    return {
      ...saidCount(others.count, this.language()),
      time: saidPlaytime(others.seconds, this.language()),
    };
  });
}

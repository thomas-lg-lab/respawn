import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideChevronRight } from '@lucide/angular';
import type { LibraryGame } from '@respawn/data';
import { Card } from '@respawn/ui';
import { formatCount, isOne } from '@app/format/format';
import { type LibraryLength, kept, lengthOf, libraryWords, timeLeft } from '@app/games/game-list';

/** The lengths a duration is known for, in their order, each with its shade on the bar. */
const KNOWN = ['short', 'medium', 'long'] as const satisfies readonly LibraryLength[];
const SHADES: Record<(typeof KNOWN)[number], string> = {
  short: 'bg-recency-1',
  medium: 'bg-recency-2',
  long: 'bg-recency-3',
};

/**
 * Hours rounded as "about" says them: to ten from a thousand, to five from a hundred, whole
 * under it, and one at least, since a game known to take a little still takes some.
 */
export function aboutHours(seconds: number): number {
  const hours = seconds / 3600;
  const step = hours >= 1000 ? 10 : hours >= 100 ? 5 : 1;
  return Math.max(1, Math.round(hours / step) * step);
}

/** Whether a game left to play has a known duration: the backlog has a figure to give. */
export function hasBacklog(games: readonly LibraryGame[]): boolean {
  return kept(games, 'backlog').some((game) => lengthOf(game) !== 'unknown');
}

/**
 * What is left to play, in hours: the games never launched and not said finished or dropped,
 * and the ones set "to play" by hand, each at the game database's normal pace less the time
 * already played, split by length; a game whose duration is not known, or past what any game
 * takes to finish, is counted apart, in games, and never guessed. A game marked as having no
 * end is left out, and so is a launched game paused or dropped: its time played says nothing
 * of what is left; a game played as long as it normally takes is left out too, nothing is left. Each length leads to those games in the library. Not drawn when no game
 * left to play has a known duration: there is no figure to give.
 */
@Component({
  selector: 'rs-backlog',
  imports: [RouterLink, TranslocoDirective, LucideChevronRight, Card],
  templateUrl: './backlog.html',
})
export class Backlog {
  readonly games = input.required<readonly LibraryGame[]>();
  readonly language = input.required<string>();

  private readonly left = computed(() => kept(this.games(), 'backlog'));

  private readonly buckets = computed(() =>
    KNOWN.map((length) => {
      const games = this.left().filter((game) => lengthOf(game) === length);
      const seconds = games.reduce((sum, game) => sum + (timeLeft(game) ?? 0), 0);
      return { length, games: games.length, seconds };
    }),
  );

  private readonly seconds = computed(() =>
    this.buckets().reduce((sum, bucket) => sum + bucket.seconds, 0),
  );
  private readonly known = computed(() =>
    this.buckets().reduce((sum, bucket) => sum + bucket.games, 0),
  );

  /** The rows' hours added up, as each says them: the figure never disagrees with its rows. */
  protected readonly total = computed(() =>
    formatCount(
      this.buckets()
        .filter((bucket) => bucket.games > 0)
        .reduce((sum, bucket) => sum + aboutHours(bucket.seconds), 0),
      this.language(),
    ),
  );

  /** "across 412 of the 819 games left to play". */
  protected readonly covers = computed(() => ({
    one: this.left().length === 1,
    known: formatCount(this.known(), this.language()),
    count: formatCount(this.left().length, this.language()),
  }));

  /** One row per length that holds a game, the unknown one last, each leading to its games. */
  protected readonly rows = computed(() => {
    const language = this.language();
    const known = this.buckets()
      .filter((bucket) => bucket.games > 0)
      .map((bucket) => ({
        length: bucket.length,
        shade: SHADES[bucket.length],
        share: this.seconds() > 0 ? (bucket.seconds / this.seconds()) * 100 : 0,
        one: isOne(bucket.games, language),
        count: formatCount(bucket.games, language),
        time: formatCount(aboutHours(bucket.seconds), language),
        words: libraryWords({ filter: 'backlog', lengths: [bucket.length] }),
      }));
    const unknown = this.left().length - this.known();
    return {
      known,
      unknown:
        unknown > 0
          ? {
              one: isOne(unknown, language),
              count: formatCount(unknown, language),
              words: libraryWords({ filter: 'backlog', lengths: ['unknown'] }),
            }
          : null,
    };
  });
}

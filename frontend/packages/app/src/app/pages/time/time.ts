import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { LibraryQueries } from '@respawn/data';
import { Button, Placeholder, Skeleton } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { injectQuery } from '@tanstack/angular-query';
import { formatAgo, formatCount, formatShare, isOne, saidPlaytime } from '@app/format/format';
import { completion, libraryWords } from '@app/games/game-list';
import { GameLink } from '@app/games/game-link';
import { LanguageSetting } from '@app/i18n/language';
import { TimeMap } from './components/time-map';
import { type TimeTile, timeTiles } from '@app/games/time-tiles';

const RECENCIES = [1, 2, 3, 4] as const;

/**
 * Where the time went, as a map: the most played games as tiles, each as large as its
 * playtime and coloured by its last session, the other launched games in a band under them. A tile
 * pressed is said under the map. Like the library, it shows what was read and leaves the home
 * to say how the library gets there.
 */
@Component({
  selector: 'rs-time',
  imports: [
    GameLink,
    RouterLink,
    TranslocoDirective,
    Button,
    Placeholder,
    QueryFailure,
    Skeleton,
    TimeMap,
  ],
  templateUrl: './time.html',
})
export class Time {
  private readonly queries = inject(LibraryQueries);
  private readonly language = inject(LanguageSetting);

  protected readonly recencies = RECENCIES;
  /** The other games are launched ones: the library opens on those, the most played first. */
  protected readonly othersWords = libraryWords({ filter: 'launched', sort: 'playtime' });
  /** The finished and dropped games among the launched ones, as the completion counts them. */
  protected readonly finishedWords = libraryWords({ filter: 'launched', statuses: ['finished'] });
  protected readonly droppedWords = libraryWords({ filter: 'launched', statuses: ['dropped'] });
  protected readonly currentLanguage = this.language.current;
  protected readonly games = injectQuery(() => this.queries.games());
  /** "Ago" is counted from the moment the games were read, so it follows each new reading. */
  private readonly now = computed(() => this.games.dataUpdatedAt() || Date.now());

  protected readonly map = computed(() =>
    timeTiles(this.games.data() ?? [], this.language.current(), this.now()),
  );

  /** The tile pressed last; the most played game until one is, or once it left the map. */
  private readonly picked = signal<string | null>(null);
  protected readonly selected = computed(() => {
    const map = this.map();
    const tiles: TimeTile[] = map ? [...map.tiles, ...(map.others ? [map.others] : [])] : [];
    return tiles.find((tile) => tile.id === this.picked()) ?? tiles[0] ?? null;
  });

  protected readonly heading = computed(() => {
    const map = this.map();
    return map
      ? {
          time: saidPlaytime(map.seconds, this.language.current()),
          count: formatCount(map.launched, this.language.current()),
        }
      : null;
  });

  /** What is said of the tile pressed: its time, its share of the whole, its last session. */
  protected readonly detail = computed(() => {
    const map = this.map();
    const tile = this.selected();
    if (!map || !tile) return null;
    const language = this.language.current();
    const lastPlayedAt = tile.kind === 'game' ? tile.game.last_played_at : null;
    const ago = lastPlayedAt ? formatAgo(lastPlayedAt, this.now(), language) : null;
    return {
      tile,
      others:
        tile.kind === 'others'
          ? {
              one: isOne(tile.count, language),
              count: formatCount(tile.count, language),
            }
          : null,
      time: saidPlaytime(tile.seconds, language),
      share: formatShare(tile.seconds / map.seconds, language),
      // The sentence goes on after "Last session": it is not its start.
      ago: ago && ago.charAt(0).toLocaleLowerCase(language) + ago.slice(1),
    };
  });

  /**
   * How many of the games launched were said finished, a game with no end left out: none drawn
   * while no launched game can be finished.
   */
  protected readonly completion = computed(() => {
    const counts = completion(this.games.data() ?? []);
    if (counts.launched === 0) return null;
    const language = this.language.current();
    return {
      share: formatShare(counts.finished / counts.launched, language),
      one: counts.launched === 1,
      finished: formatCount(counts.finished, language),
      count: formatCount(counts.launched, language),
      anyFinished: counts.finished > 0,
      anyEndless: counts.endless > 0,
      dropped:
        counts.dropped > 0
          ? { one: isOne(counts.dropped, language), count: formatCount(counts.dropped, language) }
          : null,
    };
  });

  protected pick(id: string): void {
    this.picked.set(id);
  }
}

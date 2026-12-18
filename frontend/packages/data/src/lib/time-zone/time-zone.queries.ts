import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api, ApiFailure } from '../api/api';
import { libraryKeys } from '../library/library.queries';
import type { TimeZone } from '../models/models';

/**
 * The key of the account's time zone: outside `['library']`, which a new zone makes stale. A
 * zone changes only when it is set here.
 */
export const timeZoneKeys = { zone: ['time-zone'] as const };

/** The time zone this browser is in, by its IANA name; none when it does not say. */
export function browserTimeZone(): string | undefined {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || undefined;
  } catch {
    return undefined;
  }
}

/**
 * The time zone the account's days, months and years are counted in. Setting one makes every
 * day of the library stale: the API counts what was played until then again by it.
 */
@Service()
export class TimeZoneQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);
  /** The browser's zone the API refused, which is not offered again. */
  private refused: string | undefined;

  /** The account's zone; `time_zone` null while it has none, and its days are UTC's. */
  zone() {
    return queryOptions({
      queryKey: timeZoneKeys.zone,
      queryFn: () => this.api.get<TimeZone>('/library/time-zone'),
      staleTime: Infinity,
    });
  }

  /** Counts the account's days in this zone, what was played until now included. */
  setZone() {
    return mutationOptions({
      mutationFn: (timeZone: string) => this.put(timeZone),
      onSuccess: (answer: TimeZone) => this.changed(answer),
    });
  }

  /**
   * The browser's zone, given to an account that has none yet: its days are then the ones its
   * owner lives. Asked once, on the first screen shown; a zone already set is never replaced
   * here, and one the API refuses, or a request that fails, leaves the days as they were.
   */
  async adoptBrowserZone(): Promise<void> {
    const zone = browserTimeZone();
    if (!zone || this.refused === zone) return;
    const known = await this.client
      .query({ ...this.zone(), staleTime: 'static' })
      .catch(() => undefined);
    if (!known || known.time_zone !== null) return;
    await this.put(zone).then(
      (answer) => this.changed(answer),
      (failure: unknown) => {
        // A zone the API does not know is not asked again until the page is loaded anew.
        if (failure instanceof ApiFailure && failure.code === 'unknown_time_zone') {
          this.refused = zone;
        }
      },
    );
  }

  private put(timeZone: string): Promise<TimeZone> {
    return this.api.put<TimeZone>('/library/time-zone', { time_zone: timeZone });
  }

  private changed(answer: TimeZone): void {
    this.client.setQueryData(timeZoneKeys.zone, answer);
    void this.client.invalidateQueries({ queryKey: libraryKeys.everything });
  }
}

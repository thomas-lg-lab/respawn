import { type Signal, computed, inject } from '@angular/core';
import { injectQuery } from '@tanstack/angular-query';
import { TimeZoneQueries } from '@respawn/data';

/**
 * The time zone the account counts its days, months and years in, by its IANA name: UTC while
 * it has none, or while it is not known yet. For a screen to write dates and name the current
 * month as the API counts them, never by the reader's own clock.
 */
export function injectAccountZone(): Signal<string> {
  const queries = inject(TimeZoneQueries);
  const zone = injectQuery(() => queries.zone());
  return computed(() => zone.data()?.time_zone ?? 'UTC');
}

import { type Signal, computed, inject } from '@angular/core';
import { injectQuery } from '@tanstack/angular-query';
import { TimeZoneQueries } from '@respawn/data';

/**
 * The time zone to write dates in for an account's zone: the zone itself when this browser
 * knows it, UTC while there is none or when the browser does not know it (one set from a
 * browser with newer time zone data), so that no date throws.
 */
export function zoneOrUtc(zone: string | null | undefined): string {
  if (!zone) return 'UTC';
  try {
    new Intl.DateTimeFormat('en', { timeZone: zone });
    return zone;
  } catch {
    return 'UTC';
  }
}

/**
 * The time zone the account counts its days, months and years in, by its IANA name: UTC while
 * it has none, while it is not known yet, or when this browser does not know it. For a screen
 * to write dates and name the current month as the API counts them, never by the reader's own
 * clock.
 */
export function injectAccountZone(): Signal<string> {
  const queries = inject(TimeZoneQueries);
  const zone = injectQuery(() => queries.zone());
  return computed(() => zoneOrUtc(zone.data()?.time_zone));
}

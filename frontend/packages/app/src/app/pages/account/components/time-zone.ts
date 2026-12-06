import { Component, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Banner, Card, Select } from '@respawn/ui';

/** Every time zone this browser knows, by its IANA name; none where it cannot list them. */
function knownZones(): string[] {
  try {
    return Intl.supportedValuesOf('timeZone');
  } catch {
    return [];
  }
}

/**
 * The time zone the account's days, months and years are counted in, and the way to pick
 * another: what was played until then is counted again by it.
 */
@Component({
  selector: 'rs-time-zone',
  imports: [TranslocoDirective, Banner, Card, Select],
  templateUrl: './time-zone.html',
})
export class TimeZonePicker {
  /** The account's zone; null while it has none, and its days are UTC's. */
  readonly zone = input.required<string | null>();
  /** While the zone asked for is on its way. */
  readonly busy = input(false);
  /** Why the last pick was refused, as a translation key; none when it was not. */
  readonly failure = input<string | null>(null);

  /** The owner picks a zone. */
  readonly picked = output<string>();

  /** The zones to pick from, the account's own among them whatever this browser lists. */
  protected readonly zones = computed(() => {
    const zone = this.zone();
    const known = knownZones();
    return zone === null || known.includes(zone) ? known : [...known, zone].sort();
  });

  /**
   * A pick while another is on its way is not asked: the list goes back to the zone the
   * account has, which the answer to the first one will say.
   */
  protected pick(event: Event): void {
    const list = event.target as HTMLSelectElement;
    if (this.busy() || !list.value) {
      list.value = this.zone() ?? '';
      return;
    }
    this.picked.emit(list.value);
  }
}

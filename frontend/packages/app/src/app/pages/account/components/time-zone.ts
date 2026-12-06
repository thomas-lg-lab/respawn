import { Component, computed, input, linkedSignal, output } from '@angular/core';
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

  /**
   * The zones to pick from: UTC first, which a browser may leave out of its list, then the
   * others by name, the account's own among them whatever this browser lists.
   */
  protected readonly zones = computed(() => {
    const zone = this.zone();
    const others = new Set(knownZones());
    if (zone !== null) others.add(zone);
    others.delete('UTC');
    return ['UTC', ...[...others].sort()];
  });

  /**
   * The zone the list shows: the one picked while it is on its way, then the account's once
   * the answer came, the same one again when the pick was refused.
   */
  protected readonly shown = linkedSignal<{ busy: boolean; zone: string | null }, string | null>({
    source: () => ({ busy: this.busy(), zone: this.zone() }),
    computation: ({ busy, zone }, previous) => (busy && previous ? previous.value : zone),
  });

  /**
   * A pick while another is on its way is not asked: the list goes back to the zone it
   * showed, which the answer to the first one will settle.
   */
  protected pick(event: Event): void {
    const list = event.target as HTMLSelectElement;
    if (this.busy() || !list.value) {
      list.value = this.shown() ?? '';
      return;
    }
    this.shown.set(list.value);
    this.picked.emit(list.value);
  }
}

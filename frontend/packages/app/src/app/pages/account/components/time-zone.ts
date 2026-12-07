import {
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  input,
  linkedSignal,
  output,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Banner, Button, Card, Select } from '@respawn/ui';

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
 * another: what was played until then is counted again by it, so a zone is asked for only when
 * the owner applies it, never while the list is walked through with the arrow keys.
 */
@Component({
  selector: 'rs-time-zone',
  imports: [TranslocoDirective, Banner, Button, Card, Select],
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

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  /**
   * The zone the list shows: the one the owner chose and has not applied yet, kept while it is
   * on its way (whatever the last refusal said); the account's once the answer came, and again
   * when it was refused.
   */
  protected readonly shown = linkedSignal<
    { zone: string | null; failure: string | null; busy: boolean },
    string | null
  >({
    source: () => ({ zone: this.zone(), failure: this.failure(), busy: this.busy() }),
    computation: ({ zone, busy }, previous) => (busy && previous ? previous.value : zone),
  });

  /** A zone chosen that is not the account's yet: what the button would apply. */
  protected readonly unapplied = computed(() => {
    const shown = this.shown();
    return shown !== null && shown !== '' && shown !== this.zone() ? shown : null;
  });

  /**
   * Choosing asks nothing. While a zone is on its way the list keeps it: the answer settles it.
   */
  protected choose(event: Event): void {
    const list = event.target as HTMLSelectElement;
    if (this.busy()) {
      list.value = this.shown() ?? '';
      return;
    }
    this.shown.set(list.value);
  }

  /**
   * The buttons leave once the answer came: the focus goes back to the list at once, which
   * says it is busy until then, rather than to the page. After a click no ring is drawn on it.
   */
  protected apply(): void {
    const zone = this.unapplied();
    if (this.busy() || zone === null) return;
    this.picked.emit(zone);
    this.focusList();
  }

  /** The choice taken back: the list shows the account's zone again, and the buttons leave. */
  protected cancel(): void {
    if (this.busy()) return;
    this.shown.set(this.zone());
    this.focusList();
  }

  private focusList(): void {
    afterNextRender(
      () => this.host.nativeElement.querySelector<HTMLElement>('[data-time-zone-list]')?.focus(),
      { injector: this.injector },
    );
  }
}

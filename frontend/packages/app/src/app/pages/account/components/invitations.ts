import { Component, computed, input, output, signal } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import type { Invitation } from '@respawn/data';
import { Banner, Button, Card, QrCode } from '@respawn/ui';
import { formatMoment } from '@app/format/format';

/** An invitation just made, as the card shows it: its link, told this once, and until when. */
export interface MadeInvitation {
  readonly id: string;
  readonly link: string;
  readonly expiresAt: string;
}

/** What came of the last copy of the link. */
type Copied = 'copied' | 'not-copied' | null;

/**
 * The invitations, as the administrator of the instance makes and takes them back. One lets a
 * person in, once, within a few days, while registration is closed. The one just made is shown
 * with its link and the QR code of the same address, for someone sitting beside the
 * administrator; the link is never shown again. The others are listed by when they end. Each
 * may be taken back, the one just made too.
 */
@Component({
  selector: 'rs-invitations',
  imports: [TranslocoDirective, Banner, Button, Card, QrCode],
  templateUrl: './invitations.html',
})
export class Invitations {
  /** The invitations still to be used. */
  readonly pending = input.required<readonly Invitation[]>();
  /** The one just made, while the screen is open; none otherwise. */
  readonly made = input<MadeInvitation | null>(null);
  readonly language = input.required<string>();
  /** While an invitation is being made. */
  readonly making = input(false);
  /** The invitations being taken back, by id. */
  readonly revoking = input<ReadonlySet<string>>(new Set());
  /** Why the last thing asked was refused, as a translation key; none when it was not. */
  readonly failure = input<string | null>(null);

  readonly make = output<void>();
  readonly revoke = output<string>();

  protected readonly copied = signal<Copied>(null);

  /** The others: the one just made is shown above, with its link. */
  protected readonly others = computed(() =>
    this.pending().filter((invitation) => invitation.id !== this.made()?.id),
  );

  protected moment(at: string): string {
    return formatMoment(at, this.language());
  }

  protected askMake(): void {
    if (this.making()) return;
    this.copied.set(null);
    this.make.emit();
  }

  protected askRevoke(id: string): void {
    if (this.revoking().has(id)) return;
    this.revoke.emit(id);
  }

  /**
   * Copies the link. A browser may refuse (a page not served over https, a permission): the
   * link is then to be selected by hand, which is said.
   */
  protected async copy(link: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(link);
      this.copied.set('copied');
    } catch {
      this.copied.set('not-copied');
    }
  }
}

import { Component, input, output, signal } from '@angular/core';
import { FormField, FormRoot, form } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import type { ApiToken, ApiTokenRequest } from '@respawn/data';
import { Banner, Button, Card, Select, TextField } from '@respawn/ui';
import { displayNameRules } from '@app/forms/display-name';
import { fieldErrorKey } from '@app/forms/field-error';
import { formatMoment } from '@app/format/format';

/** A token just made, as the card shows it: its secret, told this once. */
export interface MadeToken {
  readonly id: string;
  readonly secret: string;
}

/** How long a token may last, as the select offers it: days, or no end. */
const LIFETIMES = ['30', '90', '365', 'never'] as const;
type Lifetime = (typeof LIFETIMES)[number];

/** What came of the last copy of the secret. */
type Copied = 'copied' | 'not-copied' | null;

/**
 * The tokens of the public API, as their owner makes and revokes them. A token reads for the
 * account, from a script or another app, and writes nothing. The one just made is shown with its
 * secret, never shown again; the others are listed with how they end, when they expire and when
 * they were last used. Each may be revoked, the one just made too.
 */
@Component({
  selector: 'rs-api-tokens',
  imports: [TranslocoDirective, FormField, FormRoot, Banner, Button, Card, Select, TextField],
  templateUrl: './api-tokens.html',
})
export class ApiTokens {
  /** The tokens that still work, the last made first. */
  readonly tokens = input.required<readonly ApiToken[]>();
  /** The one just made, while the screen is open; none otherwise. */
  readonly made = input<MadeToken | null>(null);
  readonly language = input.required<string>();
  /** While a token is being made. */
  readonly making = input(false);
  /** The tokens being revoked, by id. */
  readonly revoking = input<ReadonlySet<string>>(new Set());
  /** Why the last thing asked was refused, as a translation key; none when it was not. */
  readonly failure = input<string | null>(null);

  readonly make = output<ApiTokenRequest>();
  readonly revoke = output<string>();

  protected readonly lifetimes = LIFETIMES;
  protected readonly lifetime = signal<Lifetime>('90');
  protected readonly copied = signal<Copied>(null);
  protected readonly fieldErrorKey = fieldErrorKey;

  private readonly model = signal({ name: '' });

  protected readonly form = form(
    this.model,
    (path) => {
      displayNameRules(path.name);
    },
    {
      submission: {
        action: () => {
          if (!this.making()) {
            const lifetime = this.lifetime();
            this.copied.set(null);
            this.make.emit({
              name: this.model().name.trim(),
              expires_in_days: lifetime === 'never' ? null : Number(lifetime),
            });
          }
          return Promise.resolve();
        },
        onInvalid: (field) => field().errorSummary()[0]?.fieldTree().focusBoundControl(),
      },
    },
  );

  protected pickLifetime(event: Event): void {
    const picked = (event.target as HTMLSelectElement).value;
    this.lifetime.set(LIFETIMES.find((each) => each === picked) ?? '90');
  }

  protected moment(at: string): string {
    return formatMoment(at, this.language());
  }

  protected askRevoke(id: string): void {
    if (this.revoking().has(id)) return;
    this.revoke.emit(id);
  }

  /**
   * Copies the secret. A browser may refuse (a page not served over https, a permission): the
   * secret is then to be selected by hand, which is said.
   */
  protected async copy(secret: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(secret);
      this.copied.set('copied');
    } catch {
      this.copied.set('not-copied');
    }
  }
}

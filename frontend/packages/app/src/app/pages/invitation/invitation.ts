import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  AccountQueries,
  ApiFailure,
  InvitationQueries,
  type RegisterRequest,
  invitationToken,
  providerSignInAddress,
} from '@respawn/data';
import { Banner, Button, Label, Logo } from '@respawn/ui';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { map } from 'rxjs';
import { AccountForm } from '@app/components/account-form/account-form';
import {
  type ProviderChoice,
  ProviderChoices,
} from '@app/components/provider-choices/provider-choices';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { failureKey } from '@app/errors/failure-message';
import { formatMoment } from '@app/format/format';
import { LanguageSetting } from '@app/i18n/language';
import { Leave } from '@app/session/leave';

/** The refusals that say the invitation lets nobody in: an answer, not a trouble. */
const DEAD = ['invitation_unknown', 'invitation_used', 'invitation_expired'];

/**
 * What the screen shows:
 * - `loading` while it learns who is there and whether the invitation holds;
 * - `signed-in`: someone already has a session here, and an invitation is for someone else;
 * - `dead`, with why: no token in the link, or one the API refused;
 * - `unavailable`: the API could not say;
 * - `valid`: the forms to create the account, locally or through a provider.
 */
type View = 'loading' | 'signed-in' | 'dead' | 'unavailable' | 'valid';

/**
 * The screen an invitation's link opens, for someone with no account yet. The token is after
 * the link's `#`: read here and never sent in an address, checked by the API before any form
 * is shown, and held by the browser before a sign-in through a provider, which reads it there. The account is created with it, while registration is
 * closed too, then the app opens.
 *
 * A sign-in through a provider comes back to the sign-in screen, which opens the app once a
 * session came of it, and says why otherwise (the invitation used meanwhile, say).
 */
@Component({
  selector: 'rs-invitation',
  imports: [
    RouterLink,
    TranslocoDirective,
    Banner,
    Button,
    Label,
    Logo,
    AccountForm,
    ProviderChoices,
    QueryFailure,
  ],
  templateUrl: './invitation.html',
})
export class Invitation {
  private readonly accounts = inject(AccountQueries);
  private readonly invitations = inject(InvitationQueries);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageSetting);
  private readonly leave = inject(Leave);

  protected readonly failureKey = failureKey;

  /**
   * The token the link carries; none when it carries none. Followed, not read once: another
   * link opened in the same tab changes only what follows the `#`, and the screen stays.
   */
  protected readonly token = toSignal(
    inject(ActivatedRoute).fragment.pipe(map((fragment) => invitationToken(fragment))),
    { requireSync: true },
  );

  protected readonly me = injectQuery(() => this.accounts.me());
  protected readonly options = injectQuery(() => this.accounts.signInOptions());
  protected readonly check = injectQuery(() => ({
    ...this.invitations.check(this.token() ?? ''),
    enabled: this.token() !== null && this.me.data() === null,
  }));
  protected readonly registering = injectMutation(() => this.accounts.register());
  protected readonly holding = injectMutation(() => this.invitations.hold());
  /**
   * Why creating the account, or starting it through a provider, was refused: for this link's
   * invitation only, not for one opened before it in the same tab.
   */
  protected readonly refusal = computed(() => {
    const token = this.token();
    if (this.registering.variables()?.invitation === token) return this.registering.error();
    return this.holding.variables() === token ? this.holding.error() : null;
  });

  protected readonly view = computed<View>(() => {
    // Created: the app opens, and nothing else is shown meanwhile.
    if (this.registering.isSuccess()) return 'loading';
    if (this.me.isError()) return 'unavailable';
    if (this.me.isPending()) return 'loading';
    if (this.me.data()) return 'signed-in';
    if (this.token() === null) return 'dead';
    if (this.check.isError()) return this.deadReason() ? 'dead' : 'unavailable';
    if (this.check.isPending() || this.options.isPending()) return 'loading';
    return this.options.isError() ? 'unavailable' : 'valid';
  });

  /** Why the invitation lets nobody in, as a translation key. */
  protected readonly deadReason = computed(() => {
    if (this.token() === null) return 'errors.invitation_unknown';
    const failure = this.check.error();
    return failure instanceof ApiFailure && DEAD.includes(failure.code)
      ? `errors.${failure.code}`
      : null;
  });

  /** What the API could not say: who is there, the invitation, or what the instance offers. */
  protected readonly unavailable = computed(
    () => this.me.error() ?? this.check.error() ?? this.options.error(),
  );

  protected readonly expiresAt = computed(() => {
    const at = this.check.data()?.expires_at;
    return at ? formatMoment(at, this.language.current()) : '';
  });

  /** The providers, each starting a sign-in that comes back to the sign-in. */
  protected readonly providers = computed<ProviderChoice[]>(() =>
    (this.options.data()?.oidc_providers ?? []).map((provider) => ({
      ...provider,
      address: providerSignInAddress(provider.name, '/sign-in'),
    })),
  );

  /** Holds the invitation, then leaves for the provider: the sign-in reads it from the browser. */
  protected signInThrough(provider: ProviderChoice): void {
    const token = this.token();
    if (this.holding.isPending() || token === null) return;
    this.registering.reset();
    this.holding.mutate(token, { onSuccess: () => this.leave.to(provider.address) });
  }

  protected createAccount(body: RegisterRequest): void {
    const token = this.token();
    if (this.registering.isPending() || token === null) return;
    this.holding.reset();
    this.registering.mutate(
      { ...body, invitation: token },
      { onSuccess: () => void this.router.navigateByUrl('/') },
    );
  }

  protected retry(): void {
    if (this.me.isError()) void this.me.refetch();
    if (this.check.isError()) void this.check.refetch();
    if (this.options.isError()) void this.options.refetch();
  }
}

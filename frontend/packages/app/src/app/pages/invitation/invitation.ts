import { Location } from '@angular/common';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  AccountQueries,
  ApiFailure,
  INVITATION_PATH,
  InvitationQueries,
  PROVIDER_OUTCOME,
  type RegisterRequest,
  invitationToken,
  providerOutcome,
  providerSignInAddress,
} from '@respawn/data';
import { Banner, Button, Label, Logo } from '@respawn/ui';
import { QueryClient, QueryObserver, injectMutation, injectQuery } from '@tanstack/angular-query';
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
import { saidOnce } from '@app/session/said-once';
import { InvitationReturn } from './invitation-return';

/** The refusals that say the invitation lets nobody in: an answer, not a trouble. */
const DEAD = ['invitation_unknown', 'invitation_used', 'invitation_expired'];

/**
 * What the screen shows:
 * - `loading` while it learns who is there and whether the invitation holds;
 * - `signed-in`: someone already has a session here, and an invitation is for someone else;
 * - `dead`, with why: no token in the link, or one the API refused;
 * - `unavailable`: the API could not say, and never did: an answer it gave holds, and the form
 *   with what was typed, when asking again fails;
 * - `valid`: the forms to create the account, locally or through a provider.
 */
type View = 'loading' | 'signed-in' | 'dead' | 'unavailable' | 'valid';

/**
 * The screen an invitation's link opens, for someone with no account yet. The token is after
 * the link's `#`: read here and never sent in an address, checked by the API before any form
 * is shown, and held by the browser before a sign-in through a provider, which reads it there. The account is created with it, while registration is
 * closed too, then the app opens.
 *
 * A sign-in through a provider comes back to this screen, without the token, which the tab kept
 * before leaving (`InvitationReturn`): the app opens once a session came of it; otherwise the
 * screen stays on the invitation and says why, and a new press holds it again, since the API
 * let go of the one held at the start, whatever came of it.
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
  private readonly kept = inject(InvitationReturn);
  private readonly route = inject(ActivatedRoute);
  private readonly client = inject(QueryClient);

  protected readonly failureKey = failureKey;

  /**
   * The token the link carries; none when it carries none. Followed, not read once: another
   * link opened in the same tab changes only what follows the `#`, and the screen stays.
   */
  protected readonly token = toSignal(
    this.route.fragment.pipe(map((fragment) => invitationToken(fragment))),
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
   * The token this tab kept before leaving for a provider, when it comes back from one: the
   * address it comes back to does not carry it. None on a link opened from elsewhere, which
   * carries its own: what the tab kept for a sign-in it gave up is then let go of, unread.
   */
  private readonly returned = this.takeReturned();

  /**
   * What came of a sign-in through a provider that did not open a session, as the API wrote it
   * on the address it came back to, and for which link: the one the tab kept, or none. Said once,
   * until the visitor tries again.
   */
  private readonly cameBack = signal({
    token: this.returned,
    outcome: providerOutcome(this.route.snapshot.queryParamMap.get(PROVIDER_OUTCOME)),
  });

  /**
   * That outcome, for this link only: another link opened in the same tab has not been to the
   * provider. Until the address shows the kept link again, the link is the one kept.
   */
  private readonly outcome = computed(() => {
    const { token, outcome } = this.cameBack();
    return (this.token() ?? this.returned) === token ? outcome : null;
  });

  /** What the provider's outcome says, when the invitation can still let someone in. */
  protected readonly providerRefusal = computed(() => {
    const outcome = this.outcome();
    return outcome && !DEAD.includes(outcome) ? `providerSignIn.${outcome}` : null;
  });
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
    if (this.me.isError() && this.me.data() === undefined) return 'unavailable';
    if (this.me.isPending()) return 'loading';
    // Back from a provider with a session, or a session with no invitation to speak of: the app opens.
    if (this.me.data()) return this.opensApp() ? 'loading' : 'signed-in';
    if (this.token() === null) return 'dead';
    if (this.deadOutcome() || this.deadRefusal()) return 'dead';
    if (this.check.isError()) return this.deadReason() ? 'dead' : 'unavailable';
    if (this.check.isPending() || this.options.isPending()) return 'loading';
    return this.options.data() ? 'valid' : 'unavailable';
  });

  /**
   * Why the invitation lets nobody in, as a translation key. With no token, what a provider
   * answered comes first: a sign-in started in another tab comes back here without the link.
   */
  protected readonly deadReason = computed(() => {
    const outcome = this.deadOutcome() ?? this.deadRefusal();
    if (outcome) return `errors.${outcome}`;
    if (this.token() === null) return this.providerRefusal() ?? 'errors.invitation_unknown';
    const failure = this.check.error();
    return failure instanceof ApiFailure && DEAD.includes(failure.code)
      ? `errors.${failure.code}`
      : null;
  });

  /** The provider's outcome, when it says the invitation lets nobody in any more. */
  private readonly deadOutcome = computed(() => {
    const outcome = this.outcome();
    return outcome && DEAD.includes(outcome) ? outcome : null;
  });

  /**
   * The refusal of the account, when it says the invitation lets nobody in any more: used,
   * expired or taken back since the screen checked it.
   */
  private readonly deadRefusal = computed(() => {
    const failure = this.refusal();
    return failure instanceof ApiFailure && DEAD.includes(failure.code) ? failure.code : null;
  });

  /**
   * What to do about it: ask for a new link, or, when only the link is missing (a sign-in that
   * came back without it), open it again.
   */
  protected readonly deadAdvice = computed(() =>
    this.token() === null && this.providerRefusal()
      ? 'invitation.openAgain'
      : 'invitation.askAgain',
  );

  /** What the API could not say: who is there, the invitation, or what the instance offers. */
  protected readonly unavailable = computed(
    () => this.me.error() ?? this.check.error() ?? this.options.error(),
  );

  protected readonly expiresAt = computed(() => {
    const at = this.check.data()?.expires_at;
    return at ? formatMoment(at, this.language.current()) : '';
  });

  /** The providers, each starting a sign-in that comes back to this screen. */
  protected readonly providers = computed<ProviderChoice[]>(() =>
    (this.options.data()?.oidc_providers ?? []).map((provider) => ({
      ...provider,
      address: providerSignInAddress(provider.name, INVITATION_PATH),
    })),
  );

  constructor() {
    const location = inject(Location);
    saidOnce(location, this.router, PROVIDER_OUTCOME);
    // Whenever the API comes to say who is there, now or later (a session opened by the provider,
    // the API back, a sign-in in another tab), the app opens if nothing here is for someone else.
    const observer = new QueryObserver(this.client, this.accounts.me());
    const stop = observer.subscribe(({ data }) => {
      if (data && this.opensApp()) this.enter();
    });
    inject(DestroyRef).onDestroy(stop);
    if (this.returned === null) return;
    // The address shows the link again, so that a reload stays on the invitation.
    void this.router.navigate([INVITATION_PATH], { fragment: this.returned, replaceUrl: true });
  }

  /**
   * Holds the invitation, then leaves for the provider: the API reads it from the browser. The
   * tab keeps the token, to come back to it.
   */
  protected signInThrough(provider: ProviderChoice): void {
    const token = this.token();
    if (this.holding.isPending() || token === null) return;
    this.registering.reset();
    this.cameBack.set({ token: null, outcome: null });
    this.holding.mutate(token, {
      onSuccess: () => {
        this.kept.keep(token);
        this.leave.to(provider.address);
      },
    });
  }

  protected createAccount(body: RegisterRequest): void {
    const token = this.token();
    if (this.registering.isPending() || token === null) return;
    this.holding.reset();
    this.cameBack.set({ token: null, outcome: null });
    // Kept for a sign-in through a provider that was given up: not a return any more.
    this.kept.take();
    this.registering.mutate({ ...body, invitation: token }, { onSuccess: () => this.enter() });
  }

  /** Asks again whatever could not be told; who is there, once told, may open the app. */
  protected retry(): void {
    if (this.check.isError()) void this.check.refetch();
    if (this.options.isError()) void this.options.refetch();
    if (this.me.isError()) void this.me.refetch();
  }

  /**
   * Whether a session here opens the app rather than saying the invitation is for someone else:
   * back from a provider, or with no link to speak of (a provider's session for a tab that kept
   * nothing).
   */
  private opensApp(): boolean {
    return this.returned !== null || this.token() === null;
  }

  /** What the tab kept is always taken off; it is a return only where the link carries no token. */
  private takeReturned(): string | null {
    const kept = this.kept.take();
    return this.token() === null ? kept : null;
  }

  private enter(): void {
    void this.router.navigateByUrl('/');
  }
}

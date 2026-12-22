import { Location } from '@angular/common';
import {
  Component,
  DOCUMENT,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  linkedSignal,
  signal,
} from '@angular/core';
import { ActivatedRoute, NavigationEnd, Router, RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import { LucideLink } from '@lucide/angular';
import {
  AccountQueries,
  ApiFailure,
  InvitationQueries,
  LibraryQueries,
  type LinkedAccount as LinkedStoreAccount,
  LinkedAccountQueries,
  STEAM_LINK_OUTCOME,
  SharingQueries,
  TimeZoneQueries,
  TokenQueries,
  type ApiTokenRequest,
  Waiting,
  answeredAt,
  awaitsSync,
  invitationLink,
  steamLinkAddress,
  steamLinkOutcome,
} from '@respawn/data';
import { Avatar, Banner, Button, Card, Label, Placeholder, Skeleton, Tab } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { failureKey } from '@app/errors/failure-message';
import { LanguageSetting } from '@app/i18n/language';
import { handFocusOver } from '@app/layout/screen-focus';
import { syncErrorKey, syncRefusalKey } from '@app/sync/sync-view';
import { saidOnce } from '@app/session/said-once';
import { previewGame } from '@app/sharing/share-preview';
import { type AccountNotice, LinkedAccount } from './components/linked-account';
import { DisplayNameForm, type NewDisplayName } from './components/display-name-form';
import { OtherSessions } from './components/other-sessions';
import { type NewPassword, PasswordForm } from './components/password-form';
import { Invitations, type MadeInvitation } from './components/invitations';
import { ApiTokens, type MadeToken } from './components/api-tokens';
import { Registration } from './components/registration';
import { Sharing } from './components/sharing';
import { TimeZonePicker } from './components/time-zone';
import type { GivenKey } from './components/own-key-form';

/** The sections of the screen, each a tab with an address of its own. */
export type AccountSection = 'account' | 'linked' | 'sharing' | 'tokens' | 'instance';

/** Each tab: its section and its address. */
const SECTIONS: readonly { section: AccountSection; path: string }[] = [
  { section: 'account', path: '/account' },
  { section: 'linked', path: '/account/linked' },
  { section: 'sharing', path: '/account/sharing' },
  { section: 'tokens', path: '/account/tokens' },
  { section: 'instance', path: '/account/instance' },
];

/** The section a route's child names; the first while it names none. */
function sectionOf(route: ActivatedRoute): AccountSection {
  return (route.snapshot.firstChild?.data['section'] as AccountSection | undefined) ?? 'account';
}

/**
 * The refusals of a change of password that have a sentence of their own here: the general
 * one of `invalid_credentials` speaks of an e-mail, which nobody typed.
 */
const PASSWORD_REFUSALS: Readonly<Record<string, string | undefined>> = {
  invalid_credentials: 'account.password.wrong',
  no_password: 'account.password.none',
};

/** The refusals of a key that are about the key typed: they are said on its field. */
const KEY_REFUSALS: ReadonlySet<string> = new Set(['invalid_key', 'invalid_request']);

/** What a card may be waiting for: a reading, its key kept or taken away, its unlinking. */
type Asked = 'sync' | 'key' | 'unlink';

/**
 * The account: who is signed in, their name, time zone, password and other sessions; the store
 * accounts linked to it, each with where its sync stands, the key that reads it and the way to
 * unlink it; what is shared with the group; and for the administrator, registration and the
 * invitations. This is where what a card asks meets the API, and where what came of it is
 * said, on the card it was asked from.
 *
 * Linking Steam is a navigation that comes back to this screen, which says what came of it
 * and reads the new account's library at once, as the home does.
 */
@Component({
  selector: 'rs-account',
  imports: [
    RouterLink,
    TranslocoDirective,
    LucideLink,
    Tab,
    Avatar,
    Banner,
    Button,
    Card,
    Label,
    Placeholder,
    QueryFailure,
    Skeleton,
    ApiTokens,
    DisplayNameForm,
    Invitations,
    LinkedAccount,
    OtherSessions,
    PasswordForm,
    Registration,
    Sharing,
    TimeZonePicker,
  ],
  templateUrl: './account.html',
})
export class Account {
  private readonly queries = inject(AccountQueries);
  private readonly linked = inject(LinkedAccountQueries);
  private readonly language = inject(LanguageSetting);

  protected readonly failureKey = failureKey;
  protected readonly currentLanguage = this.language.current;

  protected readonly me = injectQuery(() => this.queries.me());
  protected readonly accounts = injectQuery(() => this.linked.list());

  /**
   * What the instance offers: whether registration is open, for its administrator, and the
   * shortest password it takes, for an account that has one to change.
   */
  protected readonly offered = injectQuery(() => ({
    ...this.queries.signInOptions(),
    enabled: this.me.data()?.is_admin === true || this.me.data()?.has_password === true,
  }));
  protected readonly settingRegistration = injectMutation(() => this.queries.setRegistration());

  /** Closing every other session of the account, this one kept. */
  protected readonly signingOutElsewhere = injectMutation(() => this.queries.signOutElsewhere());

  protected readonly changingDisplayName = injectMutation(() => this.queries.changeDisplayName());
  /** What came of the last change of name, until another is typed or another tab is shown. */
  protected readonly displayNameNotice = linkedSignal<AccountSection, AccountNotice | null>({
    source: () => this.section(),
    computation: () => null,
  });

  protected readonly changingPassword = injectMutation(() => this.queries.changePassword());
  protected readonly passwordNotice = signal<AccountNotice | null>(null);

  private readonly timeZones = inject(TimeZoneQueries);
  /** The time zone the account's days are counted in, and a pick of another. */
  protected readonly timeZone = injectQuery(() => this.timeZones.zone());
  protected readonly settingTimeZone = injectMutation(() => this.timeZones.setZone());

  private readonly invitations = inject(InvitationQueries);
  private readonly origin = inject(DOCUMENT).location.origin;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);
  /** The invitations still to be used, for the administrator alone. */
  protected readonly pendingInvitations = injectQuery(() => ({
    ...this.invitations.pending(),
    enabled: this.me.data()?.is_admin === true,
  }));
  private readonly makingInvitation = injectMutation(() => this.invitations.create());
  private readonly revokingInvitation = injectMutation(() => this.invitations.revoke());
  /** The invitations being taken back: two may be at once. */
  protected readonly revokingInvitations = signal<ReadonlySet<string>>(new Set());
  protected readonly invitationMaking = computed(() => this.makingInvitation.isPending());
  /** The one just made, with its link: its token is in the mutation's answer alone. */
  protected readonly madeInvitation = computed<MadeInvitation | null>(() => {
    const made = this.makingInvitation.data();
    return made
      ? { id: made.id, link: invitationLink(this.origin, made.token), expiresAt: made.expires_at }
      : null;
  });
  protected readonly invitationFailure = signal<string | null>(null);

  private readonly sharing = inject(SharingQueries);
  private readonly library = inject(LibraryQueries);
  /** What the account shares with its group, and a change of it. */
  protected readonly shares = injectQuery(() => this.sharing.shares());
  protected readonly settingShare = injectMutation(() => this.sharing.setShare());
  /** The games played last, for one of them drawn as a member would see it. */
  private readonly games = injectQuery(() => this.library.lastPlayed());
  protected readonly preview = computed(() => previewGame(this.games.data() ?? []));
  /** "How long ago" is counted from when the screen was opened. */
  protected readonly now = Date.now();

  private readonly tokenQueries = inject(TokenQueries);
  /** The account's tokens of the public API, asked once their tab is open. */
  protected readonly apiTokens = injectQuery(() => ({
    ...this.tokenQueries.tokens(),
    enabled: this.section() === 'tokens',
  }));
  private readonly makingToken = injectMutation(() => this.tokenQueries.create());
  private readonly revokingToken = injectMutation(() => this.tokenQueries.revoke());
  /** The tokens being revoked: two may be at once. */
  protected readonly revokingTokens = signal<ReadonlySet<string>>(new Set());
  protected readonly tokenMaking = computed(() => this.makingToken.isPending());
  /** The one just made, with its secret: told once, kept nowhere else. */
  protected readonly madeToken = computed<MadeToken | null>(() => {
    const made = this.makingToken.data();
    return made ? { id: made.token.id, secret: made.secret } : null;
  });
  protected readonly tokenFailure = signal<string | null>(null);

  private readonly syncing = injectMutation(() => this.linked.syncNow());
  private readonly unlinking = injectMutation(() => this.linked.unlink());
  private readonly givingKey = injectMutation(() => this.linked.giveKey());
  private readonly removingKey = injectMutation(() => this.linked.removeKey());

  /**
   * What the cards wait for, as `what:account`. Kept here and not read from the mutations:
   * each of them follows its last call only, and two cards may wait at once.
   */
  private readonly pending = new Waiting();

  /** What came of the last thing asked of each account, by its id. */
  private readonly notices = signal<ReadonlyMap<string, AccountNotice>>(new Map());

  /** What is said of the screen itself: an account that is no longer there has no card. */
  protected readonly screenNotice = signal<AccountNotice | null>(null);

  /** The accounts unlinked from here: what was still asked of them is no longer worth a word. */
  private readonly unlinked = new Set<string>();

  /** The link through Steam comes back to this screen. */
  protected readonly linkAddress = steamLinkAddress('/account/linked');

  /**
   * What came of linking a Steam account, as the API wrote it on the address it sent the
   * browser back to. Said until the visitor moves on, and once: the word is taken off the
   * browser's address.
   */
  protected readonly cameBack = steamLinkOutcome(
    inject(ActivatedRoute).snapshot.queryParamMap.get(STEAM_LINK_OUTCOME),
  );

  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);

  /** The section in view, as the address names it: a tab is a navigation. */
  protected readonly section = toSignal(
    this.router.events.pipe(
      filter((event) => event instanceof NavigationEnd),
      map(() => sectionOf(this.route)),
    ),
    { initialValue: sectionOf(this.route) },
  );

  /** The tabs: the instance's for its administrator alone. */
  protected readonly tabs = computed(() =>
    SECTIONS.filter(({ section }) => section !== 'instance' || this.me.data()?.is_admin),
  );

  constructor() {
    // Opened at a tab beyond the width of a phone: that tab is brought into view in its row (where
    // the document can scroll: a test's cannot).
    afterNextRender(() =>
      this.host
        .querySelector('[data-account-tabs] [aria-current="page"]')
        ?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' }),
    );
    saidOnce(inject(Location), this.router, STEAM_LINK_OUTCOME);
    if (this.cameBack === 'linked') void this.readNewAccount();
  }

  /** Makes an invitation; the focus goes to its link, which took the place of nothing. */
  protected makeInvitation(): void {
    this.invitationFailure.set(null);
    this.makingInvitation.mutate(undefined, {
      onSuccess: () =>
        afterNextRender(
          () => this.host.querySelector<HTMLElement>('[data-invitation-link]')?.focus(),
          { injector: this.injector },
        ),
      onError: (failure) => this.invitationFailure.set(failureKey(failure)),
    });
  }

  /**
   * Takes an invitation back, the one just made too; its button leaves with it, and hands the
   * focus to "make". Each take-back is followed by its own promise: two may be at once, and a
   * mutation calls the callbacks given to `mutate` for the last one only.
   */
  protected async revokeInvitation(id: string): Promise<void> {
    this.invitationFailure.set(null);
    this.revokingInvitations.update((ids) => new Set(ids).add(id));
    try {
      await this.revokingInvitation.mutateAsync(id);
      // Its link and its code let nobody in any more: they leave too.
      if (this.makingInvitation.data()?.id === id) this.makingInvitation.reset();
      afterNextRender(
        () => this.host.querySelector<HTMLElement>('[data-invitation-make]')?.focus(),
        { injector: this.injector },
      );
    } catch (failure) {
      // Gone already (used meanwhile): its link and its code let nobody in either.
      if (
        failure instanceof ApiFailure &&
        failure.code === 'invitation_unknown' &&
        this.makingInvitation.data()?.id === id
      ) {
        this.makingInvitation.reset();
      }
      this.invitationFailure.set(failureKey(failure));
    } finally {
      this.revokingInvitations.update((ids) => {
        const left = new Set(ids);
        left.delete(id);
        return left;
      });
    }
  }

  /** Makes a token; the focus goes to its secret, which took the place of nothing. */
  protected makeToken(body: ApiTokenRequest): void {
    this.tokenFailure.set(null);
    this.makingToken.mutate(body, {
      onSuccess: () =>
        afterNextRender(
          () => this.host.querySelector<HTMLElement>('[data-token-secret]')?.focus(),
          { injector: this.injector },
        ),
      onError: (failure) => this.tokenFailure.set(failureKey(failure)),
    });
  }

  /**
   * Revokes a token, the one just made too; its button leaves with it, and hands the focus to
   * the field of the name. Each is followed by its own promise, as for the invitations.
   */
  protected async revokeToken(id: string): Promise<void> {
    this.tokenFailure.set(null);
    this.revokingTokens.update((ids) => new Set(ids).add(id));
    try {
      await this.revokingToken.mutateAsync(id);
      if (this.makingToken.data()?.token.id === id) this.makingToken.reset();
      afterNextRender(
        () => this.host.querySelector<HTMLElement>('[data-token-form] input')?.focus(),
        { injector: this.injector },
      );
    } catch (failure) {
      if (
        failure instanceof ApiFailure &&
        failure.code === 'unknown_token' &&
        this.makingToken.data()?.token.id === id
      ) {
        this.makingToken.reset();
      }
      this.tokenFailure.set(failureKey(failure));
    } finally {
      this.revokingTokens.update((ids) => {
        const left = new Set(ids);
        left.delete(id);
        return left;
      });
    }
  }

  /** Changes the display name. Its one field is the only one a refusal can speak of. */
  protected async changeDisplayName(asked: NewDisplayName): Promise<void> {
    this.displayNameNotice.set(null);
    try {
      const account = await this.changingDisplayName.mutateAsync(asked.body);
      asked.changed(account.display_name);
      this.displayNameNotice.set({ tone: 'status', key: 'account.displayName.changed' });
    } catch (failure) {
      const refused = failure instanceof ApiFailure && failure.code === 'invalid_request';
      this.displayNameNotice.set({
        tone: 'warn',
        key: refused ? 'account.displayName.refused' : failureKey(failure),
      });
    }
  }

  /**
   * Changes the password. The form is told once the API took it, and only then lets go of
   * what was typed; nothing of the passwords stays here either, whatever the API answered.
   */
  protected async changePassword(asked: NewPassword): Promise<void> {
    this.passwordNotice.set(null);
    try {
      await this.changingPassword.mutateAsync(asked.passwords);
      asked.changed();
      this.passwordNotice.set({ tone: 'status', key: 'account.password.changed' });
    } catch (failure) {
      const own = failure instanceof ApiFailure ? PASSWORD_REFUSALS[failure.code] : undefined;
      this.passwordNotice.set({ tone: 'warn', key: own ?? failureKey(failure) });
    } finally {
      this.changingPassword.reset();
    }
  }

  /** What is said on the card of this account, if anything. */
  protected noticeOf(account: LinkedStoreAccount): AccountNotice | null {
    return this.notices().get(account.id) ?? null;
  }

  /** Whether a sync of this account is on its way: asked here, running, or its first awaited. */
  protected isSyncing(account: LinkedStoreAccount): boolean {
    const told = this.accounts.data();
    return this.waits('sync', account.id) || (!!told && awaitsSync(account, answeredAt(told)));
  }

  protected isSavingKey(account: LinkedStoreAccount): boolean {
    return this.waits('key', account.id);
  }

  protected isUnlinking(account: LinkedStoreAccount): boolean {
    return this.waits('unlink', account.id);
  }

  /** Why the last reading of this account failed, as a translation key; `null` when it did not. */
  protected reasonOf(account: LinkedStoreAccount): string | null {
    const { last } = account.sync;
    return last?.outcome === 'failed' ? syncErrorKey(last) : null;
  }

  /** Reads the account now. A run that ended is not said: the card shows what it left. */
  protected syncNow(accountId: string): void {
    void this.ask('sync', accountId, () => this.syncing.mutateAsync(accountId), {
      refusal: syncRefusalKey,
    });
  }

  /**
   * Keeps the key. The form is told once the API took it, and only then lets go of what was
   * typed; nothing of the key stays here either, whatever the API answered.
   */
  protected giveKey(accountId: string, given: GivenKey): void {
    void this.ask(
      'key',
      accountId,
      () =>
        this.givingKey
          .mutateAsync({ accountId, key: given.key })
          .finally(() => this.givingKey.reset()),
      {
        done: () => {
          given.kept();
          this.say(accountId, { tone: 'status', key: 'account.key.kept' });
        },
        refusal: (failure) => {
          if (failure instanceof ApiFailure && KEY_REFUSALS.has(failure.code)) {
            given.refused(failureKey(failure));
            return null;
          }
          return failureKey(failure);
        },
      },
    );
  }

  protected removeKey(accountId: string): void {
    void this.ask('key', accountId, () => this.removingKey.mutateAsync(accountId), {
      done: () => {
        this.say(accountId, { tone: 'status', key: 'account.key.removed' });
        handFocusOver(
          this.host,
          this.injector,
          `[data-linked-account="${accountId}"] [data-own-key] input`,
        );
      },
    });
  }

  protected unlink(accountId: string): void {
    void this.ask('unlink', accountId, () => this.unlinking.mutateAsync(accountId), {
      done: () => {
        this.unlinked.add(accountId);
        this.say(accountId, null);
        this.screenNotice.set({ tone: 'status', key: 'account.unlink.done' });
        handFocusOver(this.host, this.injector, '[data-link-steam]');
      },
    });
  }

  private waits(what: Asked, accountId: string): boolean {
    return this.pending.has(`${what}:${accountId}`);
  }

  /**
   * Asks something of one account and says what came of it, on its card. The card waits
   * until the API answered and the accounts were asked again (each mutation does that
   * before it ends), whatever the other cards ask meanwhile. `refusal` picks the sentence
   * of a refusal, or none when it is not worth a word.
   */
  private async ask(
    what: Asked,
    accountId: string,
    work: () => Promise<unknown>,
    {
      done,
      refusal = failureKey,
    }: { done?: () => void; refusal?: (failure: unknown) => string | null } = {},
  ): Promise<void> {
    const word = `${what}:${accountId}`;
    if (this.pending.has(word)) return;

    this.say(accountId, null);
    this.screenNotice.set(null);
    await this.pending.during(word, async () => {
      try {
        await work();
        done?.();
      } catch (failure) {
        this.refused(accountId, refusal(failure));
      }
    });
  }

  /** Says this of the account on its card, in place of what was said there; `null` says nothing. */
  private say(accountId: string, notice: AccountNotice | null): void {
    this.notices.update((all) => {
      const said = new Map(all);
      if (notice) said.set(accountId, notice);
      else said.delete(accountId);
      return said;
    });
  }

  /**
   * A refusal is said on the account's card, or on the screen when the account is no longer
   * there (unlinked elsewhere: the accounts were asked again, and its card is gone). Of an
   * account unlinked from here nothing more is said: what it still waited for went with it.
   */
  private refused(accountId: string, key: string | null): void {
    if (!key || this.unlinked.has(accountId)) return;

    const notice: AccountNotice = { tone: 'warn', key };
    if (this.accounts.data()?.accounts.some((account) => account.id === accountId)) {
      this.say(accountId, notice);
    } else {
      this.screenNotice.set(notice);
    }
  }

  /**
   * An account was just linked: its first reading is asked now, since the schedule would
   * only come to it minutes later. A refusal is not said: the schedule will read it.
   */
  private async readNewAccount(): Promise<void> {
    const unread = await this.linked.neverRead();
    if (unread) {
      await this.ask('sync', unread.id, () => this.syncing.mutateAsync(unread.id), {
        refusal: () => null,
      });
    }
  }
}

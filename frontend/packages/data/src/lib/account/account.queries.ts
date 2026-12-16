import { Service, inject } from '@angular/core';
import { QueryClient, hashKey, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api, ApiFailure, HTTP_ERROR } from '../api/api';
import type {
  Account,
  AccountProvider,
  DisplayNameRequest,
  LoginRequest,
  PasswordRequest,
  RegisterRequest,
  SessionsClosed,
  SettingsRequest,
  SignInOptions,
} from '../models/models';

/** The keys of what the cache holds about the account, so each is named in one place. */
export const accountKeys = {
  me: ['account', 'me'] as const,
  signInOptions: ['account', 'sign-in-options'] as const,
  providers: ['account', 'providers'] as const,
  /** The mutation that keeps the settings: whoever follows them can tell its answers apart. */
  saveSettings: ['account', 'save-settings'] as const,
};

/** The API's refusal of a request that needs a session and has none. */
export const NOT_SIGNED_IN = 'not_signed_in';

/**
 * Whether a refusal says there is no session: the API's own words, or a 401 that is not
 * the API's, from something in front of it that turned the request away. Wrong credentials
 * are a 401 of the API with another code, and say nothing of a session.
 */
export function saysNoSession(failure: unknown): boolean {
  return (
    failure instanceof ApiFailure &&
    (failure.code === NOT_SIGNED_IN || (failure.status === 401 && failure.code === HTTP_ERROR))
  );
}

/**
 * Nobody is signed in any more, whether they left or the session ended on its own: nothing
 * read for the account stays behind for the next one, nor what was asked for it (the
 * mutations that ended, and what they were given), and the cache says "nobody".
 */
export function closeSession(client: QueryClient): void {
  client.removeQueries({ predicate: notWhoIsSignedIn });
  const mutations = client.getMutationCache();
  for (const mutation of mutations.getAll()) {
    // One still on its way is left to end: the sign-out that closes the session among them.
    if (mutation.state.status !== 'pending') mutations.remove(mutation);
  }
  client.setQueryData(accountKeys.me, null);
}

/** Everything the cache holds but who is signed in: what was read for that account. */
function notWhoIsSignedIn(query: { queryHash: string }): boolean {
  return query.queryHash !== hashKey(accountKeys.me);
}

/**
 * What writes the account goes one at a time: each answer is the whole account, and one read
 * before another change would put back what that change replaced.
 */
const ACCOUNT_WRITES = { id: 'account-writes' };

/** The refusals that mean the sign-in page offered what the instance no longer does. */
const NO_LONGER_OFFERED = ['registration_closed', 'local_sign_in_disabled'];

/**
 * The server state of the account: who is signed in, what the sign-in page may offer, and
 * the three actions that change it. Each method gives the options of a query or of a
 * mutation; a component passes them to `injectQuery` or `injectMutation`, a guard to the
 * `QueryClient`.
 *
 * The cache is the session as the front knows it: signing in writes the account into it,
 * signing out empties it, so no screen waits for a second request to learn the outcome.
 */
@Service()
export class AccountQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /**
   * The signed-in account, or `null`: "nobody is signed in" is an answer here, not a
   * failure. Kept until a sign-in or a sign-out changes it, and asked again each time the
   * window is back in front: the session may have ended meanwhile, in another tab or by age.
   * It may also be another account's, signed in from another tab: what was read for the one
   * before is then forgotten, and the screens in view ask again.
   */
  me() {
    return queryOptions({
      queryKey: accountKeys.me,
      queryFn: async (): Promise<Account | null> => {
        try {
          const account = await this.api.get<Account>('/me');
          const known = this.client.getQueryData<Account | null>(accountKeys.me);
          if (known && known.id !== account.id) {
            void this.client.resetQueries({ predicate: notWhoIsSignedIn });
          }
          return account;
        } catch (failure) {
          // With an account in the cache, "not signed in" is news: the session ended, and
          // the refusal goes on to the server state, which closes it like any other.
          const known = this.client.getQueryData(accountKeys.me);
          if (saysNoSession(failure) && !known) return null;
          throw failure;
        }
      },
      staleTime: Infinity,
      refetchOnWindowFocus: 'always',
    });
  }

  /** What the sign-in page may offer. Asked again on each visit: an account may have been created since. */
  signInOptions() {
    return queryOptions({
      queryKey: accountKeys.signInOptions,
      queryFn: () => this.api.get<SignInOptions>('/config'),
    });
  }

  /**
   * The instance's providers, each saying whether the signed-in account is linked to it. A
   * link comes back through a navigation, which loads the app again: what is kept here never
   * outlives it.
   */
  providers() {
    return queryOptions({
      queryKey: accountKeys.providers,
      queryFn: () => this.api.get<AccountProvider[]>('/me/providers'),
    });
  }

  /** Signs in with a password, which is not kept here once the screen that asked is left. */
  signIn() {
    return mutationOptions({
      mutationFn: (body: LoginRequest) => this.api.post<Account>('/auth/login', body),
      onSuccess: (account) => this.signedIn(account),
      onError: (failure) => this.refused(failure),
      gcTime: 0,
    });
  }

  /** Creates a local account, which is signed in at once. Its password is not kept either. */
  register() {
    return mutationOptions({
      mutationFn: (body: RegisterRequest) => this.api.post<Account>('/auth/register', body),
      onSuccess: (account) => this.signedIn(account),
      onError: (failure) => this.refused(failure),
      gcTime: 0,
    });
  }

  signOut() {
    return mutationOptions({
      mutationFn: () => this.api.post<void>('/auth/logout', {}),
      onSuccess: () => closeSession(this.client),
    });
  }

  /**
   * Closes every other session of the account: the other browsers are signed out at their
   * next request, this one stays signed in, so nothing it read changes.
   */
  signOutElsewhere() {
    return mutationOptions({
      mutationFn: () => this.api.delete<SessionsClosed>('/me/other-sessions'),
    });
  }

  /**
   * Puts a new password in place of the account's. The API closes its other sessions with
   * it: this one stays signed in, so nothing it read changes. Neither password is kept here.
   */
  changePassword() {
    return mutationOptions({
      mutationFn: (body: PasswordRequest) => this.api.put<void>('/me/password', body),
      gcTime: 0,
    });
  }

  /** Gives the account the name the other members see, and keeps the account as it answered. */
  changeDisplayName() {
    return mutationOptions({
      scope: ACCOUNT_WRITES,
      mutationFn: (body: DisplayNameRequest) => this.api.put<Account>('/me/display-name', body),
      onSuccess: (account) => this.client.setQueryData(accountKeys.me, account),
    });
  }

  /**
   * Keeps the three settings of the interface on the account, which answers as it now is.
   * The interface already shows them: this only makes them follow the account elsewhere.
   */
  saveSettings() {
    return mutationOptions({
      mutationKey: accountKeys.saveSettings,
      scope: ACCOUNT_WRITES,
      mutationFn: (body: SettingsRequest) => this.api.put<Account>('/me/settings', body),
      onSuccess: (account) => this.client.setQueryData(accountKeys.me, account),
    });
  }

  /**
   * Opens registration to anyone, or closes it: an administrator's call. What the sign-in
   * page may offer changed with it, and says so at once.
   */
  setRegistration() {
    return mutationOptions({
      mutationFn: (open: boolean) => this.api.put<void>('/instance/registration', { open }),
      onSuccess: (_, open) =>
        this.client.setQueryData<SignInOptions>(
          accountKeys.signInOptions,
          (options) => options && { ...options, registration_open: open },
        ),
    });
  }

  private signedIn(account: Account): void {
    this.client.setQueryData(accountKeys.me, account);
    // The first account closes registration: what the page offered is not kept for a later visit.
    this.client.removeQueries({ queryKey: accountKeys.signInOptions });
  }

  /**
   * What the page offered changed since it asked (the first account was created meanwhile,
   * say): it asks again, so the screen shows what the instance offers now.
   */
  private refused(failure: unknown): void {
    if (failure instanceof ApiFailure && NO_LONGER_OFFERED.includes(failure.code)) {
      void this.client.invalidateQueries({ queryKey: accountKeys.signInOptions });
    }
  }
}

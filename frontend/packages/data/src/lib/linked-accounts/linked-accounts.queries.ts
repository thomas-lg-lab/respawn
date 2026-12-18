import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import { libraryKeys } from '../library/library.queries';
import type { LinkedAccount, LinkedAccounts, SyncRun } from '../models/models';

/** The keys of what the cache holds about the linked store accounts. */
export const linkedAccountKeys = {
  list: ['linked-accounts'] as const,
};

/** How often the accounts are asked again while a sync is awaited, in milliseconds. */
export const AWAITING_SYNC_INTERVAL = 5_000;

/**
 * How often the accounts are asked again otherwise, in milliseconds: a sync on the schedule,
 * or details the other schedules first found (IGDB's data, the store's tags), reach an open
 * tab within this time. A game IGDB first did not know and knows on a later ask, or a tag
 * first named later, waits for the next sync.
 */
export const QUIET_INTERVAL = 2 * 60_000;

/**
 * How long the first reading of an account just linked is awaited, in milliseconds. The API
 * starts it within minutes; past this, something kept it from ending and waiting longer
 * would bring nothing.
 */
export const FIRST_SYNC_WAIT = 10 * 60_000;

/**
 * Whether a sync of this account is on its way at `now`: one is running, or the account was
 * linked less than `FIRST_SYNC_WAIT` before and its first reading has not ended yet. `now` is
 * a moment on the API's clock, the `answered_at` of the answer the account came with
 * (`answeredAt`), as `linked_at` is: a browser's clock may be minutes off, and a reload
 * changes neither.
 */
export function awaitsSync(account: LinkedAccount, now: number): boolean {
  const { running, last } = account.sync;
  return running || (last === null && now - Date.parse(account.linked_at) < FIRST_SYNC_WAIT);
}

/** When the API gave this answer, on its own clock: what `awaitsSync` is asked against. */
export function answeredAt(answer: LinkedAccounts): number {
  return Date.parse(answer.answered_at);
}

/** A key of the store, and the linked account it is given to. */
export interface OwnKey {
  readonly accountId: string;
  readonly key: string;
}

/**
 * The last finished run of each account and the details still awaited, as one word: it
 * changes when any sync ends or when the other schedules found something new about a game.
 */
function libraryMark(answer: LinkedAccounts): string {
  const runs = answer.accounts.map((account) => `${account.id}:${account.sync.last?.id}`);
  return `${runs.join()}/${answer.awaiting_details}`;
}

/**
 * The server state of the linked store accounts: which ones, the state of their sync, and
 * "sync now". Linking one is a navigation, not a call (`steam-link.ts`).
 */
@Service()
export class LinkedAccountQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /**
   * The linked accounts, each with the state of its sync, and when the API told them on its
   * own clock (`answeredAt`). Asked again every few seconds while a sync is awaited
   * (`awaitsSync`: never for ever), every few minutes otherwise (`QUIET_INTERVAL`), and that
   * is where the library is learnt to be stale: a sync ended, or the details awaited
   * (`awaiting_details`) changed. Either is a change from the answer before, so something
   * must keep asking for as long as a library is shown: the shell does, on every screen.
   */
  list() {
    return queryOptions({
      queryKey: linkedAccountKeys.list,
      queryFn: async (): Promise<LinkedAccounts> => {
        const known = this.client.getQueryData<LinkedAccounts>(linkedAccountKeys.list);
        const answer = await this.api.get<LinkedAccounts>('/linked-accounts');
        if (known && libraryMark(known) !== libraryMark(answer)) this.libraryChanged();
        return answer;
      },
      // "Now" is when the API answered: the screen reads the same moment, so the answer that
      // ends the wait is also the one it shows.
      refetchInterval: ({ state: { data } }) =>
        data?.accounts.some((account) => awaitsSync(account, answeredAt(data)))
          ? AWAITING_SYNC_INTERVAL
          : QUIET_INTERVAL,
    });
  }

  /**
   * The account that was never read and that nothing reads yet, once the accounts are known:
   * the one just linked, whose first reading can be asked without waiting for the schedule.
   * None when the accounts cannot be told.
   */
  async neverRead(): Promise<LinkedAccount | undefined> {
    const accounts = await this.client
      .query({ ...this.list(), staleTime: 'static' })
      .then((answer) => answer.accounts)
      .catch((): LinkedAccount[] => []);
    return accounts.find((account) => !account.sync.last && !account.sync.running);
  }

  /**
   * Reads the account's library now. The API answers once the reading ended, with the run:
   * one that failed is an answer too, and says why. Whatever came of it, the accounts are
   * asked again, and that is where a run that ended makes the library stale: once.
   */
  syncNow() {
    return mutationOptions({
      mutationFn: (accountId: string) =>
        this.api.post<SyncRun>(`/linked-accounts/${encodeURIComponent(accountId)}/sync`, {}),
      onSettled: () => this.client.invalidateQueries({ queryKey: linkedAccountKeys.list }),
    });
  }

  /**
   * Unlinks the account: the API forgets everything it read from it, for good. The account
   * leaves the list at once, and the library it gave is stale.
   */
  unlink() {
    return mutationOptions({
      mutationFn: (accountId: string) =>
        this.api.delete<void>(`/linked-accounts/${encodeURIComponent(accountId)}`),
      onSuccess: (_, accountId) => {
        this.client.setQueryData<LinkedAccounts>(
          linkedAccountKeys.list,
          (known) =>
            known && {
              ...known,
              accounts: known.accounts.filter((account) => account.id !== accountId),
            },
        );
        this.libraryChanged();
      },
      onSettled: () => this.client.invalidateQueries({ queryKey: linkedAccountKeys.list }),
    });
  }

  /**
   * Gives the account the owner's own key of the store, in place of the one it had. The
   * store is not asked: the next sync says whether it takes the key. The key is not kept
   * here once the API answered.
   */
  giveKey() {
    return mutationOptions({
      mutationFn: ({ accountId, key }: OwnKey) =>
        this.api.put<void>(`/linked-accounts/${encodeURIComponent(accountId)}/key`, { key }),
      onSettled: () => this.client.invalidateQueries({ queryKey: linkedAccountKeys.list }),
      gcTime: 0,
    });
  }

  /** Takes the owner's key away: the account is read with the instance's key again. */
  removeKey() {
    return mutationOptions({
      mutationFn: (accountId: string) =>
        this.api.delete<void>(`/linked-accounts/${encodeURIComponent(accountId)}/key`),
      onSettled: () => this.client.invalidateQueries({ queryKey: linkedAccountKeys.list }),
    });
  }

  private libraryChanged(): void {
    void this.client.invalidateQueries({ queryKey: libraryKeys.everything });
  }
}

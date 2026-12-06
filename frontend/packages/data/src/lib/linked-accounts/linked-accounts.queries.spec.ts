import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, type QueryClient } from '@tanstack/angular-query';
import { libraryKeys } from '../library/library.queries';
import type { LinkedAccount, LinkedAccounts } from '../models/models';
import {
  TEST_LINKED_ACCOUNT as ACCOUNT,
  TEST_LIBRARY_STATS,
  TEST_SYNC_RUN,
} from '../testing/fixtures';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import {
  AWAITING_SYNC_INTERVAL,
  FIRST_SYNC_WAIT,
  LinkedAccountQueries,
  QUIET_INTERVAL,
  answeredAt,
  awaitsSync,
  linkedAccountKeys,
} from './linked-accounts.queries';
import { steamLinkAddress, steamLinkOutcome } from './steam-link';

const NOW = Date.parse('2026-11-21T12:00:00Z');

const JUST_LINKED: LinkedAccount = {
  ...ACCOUNT,
  linked_at: '2026-11-21T11:59:00Z',
  sync: { running: false, last: null, last_succeeded_at: null },
};

/** The API's answer: these accounts, told at `at` on its clock, `awaiting` details still to come. */
const told = (accounts: LinkedAccount[], at = NOW, awaiting = 0): LinkedAccounts => ({
  accounts,
  answered_at: new Date(at).toISOString(),
  awaiting_details: awaiting,
});

/** Another store account of the same owner, linked a moment ago. */
const JUST_LINKED_ELSEWHERE: LinkedAccount = { ...JUST_LINKED, id: 'elsewhere' };

describe('LinkedAccountQueries', () => {
  let queries: LinkedAccountQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<LinkedAccountQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(LinkedAccountQueries));
  });

  afterEach(() => http.verify());

  const stale = (key: readonly string[]) => client.getQueryState(key)?.isInvalidated;

  it('reads the linked accounts, and when the API told them', async () => {
    const accounts = client.fetchQuery(queries.list());
    (await request('/api/v1/linked-accounts')).flush(told([ACCOUNT]));

    expect(await accounts).toEqual(told([ACCOUNT]));
    expect(answeredAt(await accounts)).toBe(NOW);
  });

  it('awaits a sync that runs, and the first one of an account just linked', () => {
    expect(awaitsSync(ACCOUNT, NOW)).toBe(false);
    expect(awaitsSync(JUST_LINKED, NOW)).toBe(true);
    expect(awaitsSync({ ...ACCOUNT, sync: { ...ACCOUNT.sync, running: true } }, NOW)).toBe(true);
  });

  it('stops awaiting a first reading that left nothing behind, from when it was linked', () => {
    const linkedAt = Date.parse(JUST_LINKED.linked_at);
    expect(awaitsSync(JUST_LINKED, linkedAt + FIRST_SYNC_WAIT - 1)).toBe(true);
    expect(awaitsSync(JUST_LINKED, linkedAt + FIRST_SYNC_WAIT)).toBe(false);
  });

  it('awaits nothing of an account linked days ago and never read', () => {
    const linkedLongAgo = { ...JUST_LINKED, linked_at: '2026-11-18T12:00:00Z' };
    expect(awaitsSync(linkedLongAgo, NOW)).toBe(false);
  });

  describe("on the API's clock", () => {
    const interval = (data: LinkedAccounts | undefined) =>
      (
        queries.list().refetchInterval as (query: {
          state: { data?: LinkedAccounts };
        }) => number | false
      )({ state: { data } });

    afterEach(() => vi.useRealTimers());

    it('shows late at once an account linked twenty minutes before a reload', async () => {
      // A reload: a new front, which never saw the account, asks for it twenty minutes after
      // it was linked. Its first reading is not awaited for another ten minutes.
      vi.useFakeTimers({ toFake: ['Date'] });
      const linkedAt = Date.parse(JUST_LINKED.linked_at);
      vi.setSystemTime(linkedAt + 20 * 60_000);
      const accounts = client.fetchQuery(queries.list());
      (await request('/api/v1/linked-accounts')).flush(told([JUST_LINKED], linkedAt + 20 * 60_000));
      const answer = await accounts;

      expect(awaitsSync(JUST_LINKED, answeredAt(answer))).toBe(false);
      expect(interval(answer)).toBe(QUIET_INTERVAL);
    });

    it("still awaits the first reading when the browser's clock runs a quarter of an hour ahead", async () => {
      // Linked a minute ago on the API's clock; the browser believes it is sixteen minutes.
      vi.useFakeTimers({ toFake: ['Date'] });
      const linkedAt = Date.parse(JUST_LINKED.linked_at);
      vi.setSystemTime(linkedAt + 16 * 60_000);
      const accounts = client.fetchQuery(queries.list());
      (await request('/api/v1/linked-accounts')).flush(told([JUST_LINKED], linkedAt + 60_000));
      const answer = await accounts;

      expect(awaitsSync(JUST_LINKED, answeredAt(answer))).toBe(true);
      expect(interval(answer)).toBe(AWAITING_SYNC_INTERVAL);
    });

    it('asks again every few seconds while a sync is awaited, every few minutes otherwise', () => {
      const linkedAt = Date.parse(JUST_LINKED.linked_at);
      expect(interval(told([JUST_LINKED]))).toBe(AWAITING_SYNC_INTERVAL);
      expect(interval(told([ACCOUNT]))).toBe(QUIET_INTERVAL);
      expect(interval(undefined)).toBe(QUIET_INTERVAL);
      // A first reading awaited long enough: the accounts are no longer asked for it.
      expect(interval(told([JUST_LINKED], linkedAt + FIRST_SYNC_WAIT - 1))).toBe(
        AWAITING_SYNC_INTERVAL,
      );
      expect(interval(told([JUST_LINKED], linkedAt + FIRST_SYNC_WAIT))).toBe(QUIET_INTERVAL);
    });
  });

  it('finds the account never read that nothing reads yet', async () => {
    const running = { ...JUST_LINKED, id: 'running', sync: { ...JUST_LINKED.sync, running: true } };
    const found = queries.neverRead();
    (await request('/api/v1/linked-accounts')).flush(told([ACCOUNT, running, JUST_LINKED]));

    expect((await found)?.id).toBe(JUST_LINKED.id);
    expect(JUST_LINKED.id).not.toBe('running');
  });

  it('finds no account to read when they cannot be told', async () => {
    const found = queries.neverRead();
    (await request('/api/v1/linked-accounts')).flush(
      { error: { code: 'database_unavailable', message: 'In English, for the log.' } },
      { status: 503, statusText: '' },
    );

    expect(await found).toBeUndefined();
  });

  it('marks the library stale when it learns that a sync ended', async () => {
    client.setQueryData(linkedAccountKeys.list, told([JUST_LINKED]));
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);

    const accounts = client.fetchQuery({ ...queries.list(), staleTime: 0 });
    (await request('/api/v1/linked-accounts')).flush(told([ACCOUNT]));
    await accounts;

    expect(stale(libraryKeys.stats)).toBe(true);
  });

  it('marks the library stale when the other schedules found details about its games', async () => {
    client.setQueryData(linkedAccountKeys.list, told([ACCOUNT], NOW, 12));
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);

    const accounts = client.fetchQuery({ ...queries.list(), staleTime: 0 });
    (await request('/api/v1/linked-accounts')).flush(told([ACCOUNT], NOW + 1, 9));
    await accounts;

    expect(stale(libraryKeys.stats)).toBe(true);
  });

  it('leaves the library alone while no sync ended and no detail came', async () => {
    client.setQueryData(linkedAccountKeys.list, told([ACCOUNT], NOW, 12));
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);

    const accounts = client.fetchQuery({ ...queries.list(), staleTime: 0 });
    (await request('/api/v1/linked-accounts')).flush(told([ACCOUNT], NOW + 1, 12));
    await accounts;

    expect(stale(libraryKeys.stats)).toBe(false);
  });

  it('syncs now, then asks again for the accounts', async () => {
    client.setQueryData(linkedAccountKeys.list, told([ACCOUNT]));
    const sync = new MutationObserver(client, queries.syncNow());

    const done = sync.mutate(ACCOUNT.id);
    const sent = await request(`/api/v1/linked-accounts/${ACCOUNT.id}/sync`);
    expect(sent.request.method).toBe('POST');
    sent.flush({ ...TEST_SYNC_RUN, trigger: 'manual' });

    expect(await done).toMatchObject({ outcome: 'succeeded', trigger: 'manual' });
    expect(stale(linkedAccountKeys.list)).toBe(true);
  });

  it('fails with the code of the API when a sync is refused', async () => {
    const sync = new MutationObserver(client, queries.syncNow());

    const done = sync.mutate(ACCOUNT.id).catch((thrown: unknown) => thrown);
    (await request(`/api/v1/linked-accounts/${ACCOUNT.id}/sync`)).flush(
      { error: { code: 'sync_in_progress', message: 'In English, for the log.' } },
      { status: 409, statusText: '' },
    );

    expect(await done).toMatchObject({ status: 409, code: 'sync_in_progress' });
  });

  it('unlinks an account: it leaves the list at once and the library is stale', async () => {
    client.setQueryData(linkedAccountKeys.list, told([ACCOUNT, JUST_LINKED_ELSEWHERE]));
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);
    const unlink = new MutationObserver(client, queries.unlink());

    const done = unlink.mutate(ACCOUNT.id);
    const sent = await request(`/api/v1/linked-accounts/${ACCOUNT.id}`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(null, { status: 204, statusText: '' });
    await done;

    expect(client.getQueryData(linkedAccountKeys.list)).toEqual(told([JUST_LINKED_ELSEWHERE]));
    expect(stale(linkedAccountKeys.list)).toBe(true);
    expect(stale(libraryKeys.stats)).toBe(true);
  });

  it('keeps the account in the list when unlinking is refused', async () => {
    client.setQueryData(linkedAccountKeys.list, told([ACCOUNT]));
    const unlink = new MutationObserver(client, queries.unlink());

    const done = unlink.mutate(ACCOUNT.id).catch((thrown: unknown) => thrown);
    (await request(`/api/v1/linked-accounts/${ACCOUNT.id}`)).flush(
      { error: { code: 'database_unavailable', message: 'In English, for the log.' } },
      { status: 503, statusText: '' },
    );

    expect(await done).toMatchObject({ status: 503, code: 'database_unavailable' });
    expect(client.getQueryData(linkedAccountKeys.list)).toEqual(told([ACCOUNT]));
  });

  it('gives an account its owner’s key, then asks again for the accounts', async () => {
    client.setQueryData(linkedAccountKeys.list, told([ACCOUNT]));
    const give = new MutationObserver(client, queries.giveKey());

    const done = give.mutate({ accountId: ACCOUNT.id, key: 'A1B2' });
    const sent = await request(`/api/v1/linked-accounts/${ACCOUNT.id}/key`);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ key: 'A1B2' });
    sent.flush(null, { status: 204, statusText: '' });
    await done;

    expect(stale(linkedAccountKeys.list)).toBe(true);
  });

  it('takes the owner’s key away, then asks again for the accounts', async () => {
    client.setQueryData(linkedAccountKeys.list, told([{ ...ACCOUNT, has_own_key: true }]));
    const remove = new MutationObserver(client, queries.removeKey());

    const done = remove.mutate(ACCOUNT.id);
    const sent = await request(`/api/v1/linked-accounts/${ACCOUNT.id}/key`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(null, { status: 204, statusText: '' });
    await done;

    expect(stale(linkedAccountKeys.list)).toBe(true);
  });
});

describe('the Steam link', () => {
  it('starts at the API and comes back to a path of the app', () => {
    expect(steamLinkAddress('/library?view=list')).toBe(
      '/api/v1/linked-accounts/steam/link?return_to=%2Flibrary%3Fview%3Dlist',
    );
  });

  it('reads the outcome an address carries', () => {
    expect(steamLinkOutcome(null)).toBeNull();
    expect(steamLinkOutcome('linked')).toBe('linked');
    expect(steamLinkOutcome('linked_elsewhere')).toBe('linked_elsewhere');
  });

  it('takes a word it does not know as a failure', () => {
    expect(steamLinkOutcome('something_new')).toBe('failed');
  });
});

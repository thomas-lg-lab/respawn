import { ApiFailure, type LinkedAccount, type SyncRun, awaitsSync } from '@respawn/data';
import { failureKey } from '@app/errors/failure-message';

/**
 * What the home shows, from the linked accounts and their syncs:
 * - `no-account`: nothing is linked yet, the screen leads to the link;
 * - `first-sync`: an account is linked and no reading of it ever succeeded, one is on its way;
 * - `first-sync-late`: that first reading was awaited long enough and left nothing behind,
 *   the screen stops waiting and offers to ask for it;
 * - `sync-failed`, `nothing-visible`: the first reading ended and brought no game, because
 *   it failed or because the store showed none;
 * - `ready`: a reading succeeded once, there is a library to show whatever happened since.
 */
export type SyncView =
  'no-account' | 'first-sync' | 'first-sync-late' | 'sync-failed' | 'nothing-visible' | 'ready';

/** When this front first saw each account never read (`LinkedAccountQueries.unreadSince`). */
type UnreadSince = ReadonlyMap<string, number>;

const NONE_SEEN: UnreadSince = new Map();

/**
 * `syncing`: a "sync now" asked from this screen has not answered yet. `now`: when the
 * accounts were told, which is what a first reading is awaited against, from `unreadSince`.
 */
export function syncView(
  accounts: LinkedAccount[],
  syncing: boolean,
  now: number,
  unreadSince: UnreadSince = NONE_SEEN,
): SyncView {
  if (accounts.length === 0) return 'no-account';
  if (accounts.some((account) => account.sync.last_succeeded_at)) return 'ready';
  const awaited = (account: LinkedAccount) => awaitsSync(account, now, unreadSince.get(account.id));
  if (syncing || accounts.some(awaited)) return 'first-sync';
  if (accounts.some((account) => account.sync.last?.outcome === 'failed')) return 'sync-failed';
  return accounts.some((account) => account.sync.last === null)
    ? 'first-sync-late'
    : 'nothing-visible';
}

/**
 * Where the syncs stand, as one word: it changes when one starts or ends. What was said of
 * a moment (a "sync now" refused) holds while the word does.
 */
export function syncsWord(accounts: LinkedAccount[]): string {
  return accounts
    .map(({ id, sync }) => `${id}:${sync.running ? 'running' : 'idle'}:${sync.last?.id ?? ''}`)
    .join();
}

/** After this long without a successful reading, two daily ones were missed. */
export const STALE_AFTER = 48 * 60 * 60 * 1000;

/**
 * What the home says above a library it shows:
 * - `running`: a sync is on its way (the first one of an account linked beside another
 *   included), the games shown are the last reading's;
 * - `failed`, `nothing-visible`: the last reading brought nothing, the games shown are older;
 * - `stale`: nothing went wrong that the app knows of, and yet the last success is old.
 */
export type SyncNotice = 'running' | 'failed' | 'nothing-visible' | 'stale';

export function syncNotice(
  account: LinkedAccount,
  syncing: boolean,
  now: number,
  unreadSince: UnreadSince = NONE_SEEN,
): SyncNotice | null {
  const { running, last, last_succeeded_at } = account.sync;
  if (syncing || running || awaitsSync(account, now, unreadSince.get(account.id))) {
    return 'running';
  }
  if (last?.outcome === 'failed') return 'failed';
  if (last?.outcome === 'nothing_visible') return 'nothing-visible';
  if (last_succeeded_at && now - Date.parse(last_succeeded_at) > STALE_AFTER) return 'stale';
  return null;
}

/**
 * The account the home speaks of and syncs: the one whose last reading went wrong if any,
 * then one never read, else the one read the longest ago.
 */
export function accountInView(accounts: LinkedAccount[]): LinkedAccount | undefined {
  const troubled = accounts.find((account) => account.sync.last?.outcome === 'failed');
  const unread = accounts.find((account) => account.sync.last === null);
  const unseen = accounts.find((account) => account.sync.last?.outcome === 'nothing_visible');
  const oldestFirst = [...accounts].sort((one, other) =>
    (one.sync.last_succeeded_at ?? '').localeCompare(other.sync.last_succeeded_at ?? ''),
  );
  return troubled ?? unread ?? unseen ?? oldestFirst[0];
}

/** The reasons of a failed run the home has a sentence for. */
const SYNC_ERRORS = ['not_configured', 'refused', 'unavailable', 'unreadable'];

/**
 * The translation key of why a run failed. A key the user gave and the store refused is
 * theirs to change, which is another sentence than the instance's key refused.
 */
export function syncErrorKey(run: SyncRun | null | undefined): string {
  const error = run?.error ?? '';
  if (error === 'refused' && run?.own_key) return 'sync.errors.refused_own_key';
  return `sync.errors.${SYNC_ERRORS.includes(error) ? error : 'unknown'}`;
}

/**
 * Why a "sync now" was refused, as a translation key. Too soon after the last one has a
 * sentence of its own: the API takes one a minute, which is not "too many attempts".
 */
export function syncRefusalKey(failure: unknown): string {
  return failure instanceof ApiFailure && failure.code === 'too_many_requests'
    ? 'sync.tooSoon'
    : failureKey(failure);
}

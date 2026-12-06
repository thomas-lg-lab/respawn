import { MutationCache, QueryCache, QueryClient } from '@tanstack/angular-query';
import { accountKeys, closeSession, saysNoSession } from './account/account.queries';
import { ApiFailure } from './api/api';

/**
 * How many times a read asks again while the database is busy: a minute or so at the API's
 * pace, enough for an upgrade's migration; one that lasts longer is shown as the refusal it is.
 */
export const BUSY_RETRIES = 30;

/** The seconds the API said to wait, when it refused a read because the database is busy. */
function busyFor(failure: unknown): number {
  return failure instanceof ApiFailure &&
    failure.status === 503 &&
    failure.code === 'database_unavailable' &&
    failure.retryAfter !== null
    ? failure.retryAfter
    : -1;
}

function whileBusy(failures: number, failure: unknown): boolean {
  return failures < BUSY_RETRIES && busyFor(failure) >= 0;
}

/**
 * The server state of the app: what the API answered, kept and shared between screens.
 *
 * It is also where the app learns that the session ended. A request refused for want of a
 * session, whatever asked it, closes the session as the front knows it, then calls
 * `sessionEnded`: the app says there where that leads (the sign-in).
 *
 * Once: the requests that were on their way when the session ended are refused one after
 * the other, and the later ones must not empty what the sign-in screen has asked since.
 */
export function serverState(sessionEnded: () => void = () => undefined): QueryClient {
  const refused = (failure: unknown): void => {
    const alreadyClosed = client.getQueryData(accountKeys.me) === null;
    if (saysNoSession(failure) && !alreadyClosed) {
      closeSession(client);
      sessionEnded();
    }
  };
  const client = new QueryClient({
    // A refusal is an answer, shown as it came: asking again is the visitor's to decide. Except
    // while the database is busy, which passes: a read asks again when the API said to.
    defaultOptions: {
      queries: { retry: whileBusy, retryDelay: (_attempt, failure) => busyFor(failure) * 1000 },
    },
    queryCache: new QueryCache({ onError: refused }),
    mutationCache: new MutationCache({ onError: refused }),
  });
  return client;
}

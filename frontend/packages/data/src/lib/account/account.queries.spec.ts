import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, type QueryClient } from '@tanstack/angular-query';
import { ApiFailure, NETWORK_ERROR } from '../api/api';
import type { SignInOptions } from '../models/models';
import { TEST_ACCOUNT as ACCOUNT } from '../testing/fixtures';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { AccountQueries, accountKeys } from './account.queries';

const OPTIONS: SignInOptions = {
  local_sign_in: true,
  registration_open: true,
  first_account: true,
  password_min_length: 12,
  oidc_providers: [],
};

describe('AccountQueries', () => {
  let queries: AccountQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<AccountQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(AccountQueries));
  });

  afterEach(() => http.verify());

  const refuse = (code: string, status: number) =>
    [{ error: { code, message: 'In English, for the log.' } }, { status, statusText: '' }] as const;

  it('reads the signed-in account', async () => {
    const me = client.fetchQuery(queries.me());
    (await request('/api/v1/me')).flush(ACCOUNT);

    expect(await me).toEqual(ACCOUNT);
  });

  it('takes "not signed in" as an answer, not as a failure', async () => {
    const me = client.fetchQuery(queries.me());
    (await request('/api/v1/me')).flush(...refuse('not_signed_in', 401));

    expect(await me).toBeNull();
  });

  it('takes a 401 that is not the API’s as "not signed in" too', async () => {
    const me = client.fetchQuery(queries.me());
    (await request('/api/v1/me')).flush('<html>Sign in</html>', { status: 401, statusText: '' });

    expect(await me).toBeNull();
  });

  // The server state closes the session on that refusal, as on any other request's.
  it('takes "not signed in" as a refusal once it knew an account: the session ended', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    const me = client.fetchQuery({ ...queries.me(), staleTime: 0 });
    (await request('/api/v1/me')).flush(...refuse('not_signed_in', 401));

    expect(await me.catch((thrown: unknown) => thrown)).toMatchObject({ code: 'not_signed_in' });
  });

  it('forgets what was read for an account when another one is signed in', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    client.setQueryData(['library', 'stats'], { games: 3 });
    const other = { ...ACCOUNT, id: '0b9f6c1e-2d3a-4e5f-8a7b-9c0d1e2f3a4b' };

    const me = client.fetchQuery({ ...queries.me(), staleTime: 0 });
    (await request('/api/v1/me')).flush(other);

    expect(await me).toEqual(other);
    expect(client.getQueryData(['library', 'stats'])).toBeUndefined();
  });

  it('keeps what was read for the account while it is still the one signed in', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    client.setQueryData(['library', 'stats'], { games: 3 });

    const me = client.fetchQuery({ ...queries.me(), staleTime: 0 });
    (await request('/api/v1/me')).flush(ACCOUNT);
    await me;

    expect(client.getQueryData(['library', 'stats'])).toEqual({ games: 3 });
  });

  it('fails with the code of the API when it cannot say who is signed in', async () => {
    const me = client.fetchQuery(queries.me());
    (await request('/api/v1/me')).flush(...refuse('database_unavailable', 503));

    const failure = await me.catch((thrown: unknown) => thrown);
    expect(failure).toBeInstanceOf(ApiFailure);
    expect(failure).toMatchObject({ status: 503, code: 'database_unavailable' });
  });

  it('names a request that got no answer', async () => {
    const options = client.fetchQuery(queries.signInOptions());
    (await request('/api/v1/config')).error(new ProgressEvent('error'));

    expect(await options.catch((thrown: unknown) => thrown)).toMatchObject({
      status: 0,
      code: NETWORK_ERROR,
    });
  });

  it('names an answer that is not in the format of the API', async () => {
    const options = client.fetchQuery(queries.signInOptions());
    (await request('/api/v1/config')).flush('<html>Bad gateway</html>', {
      status: 502,
      statusText: '',
    });

    expect(await options.catch((thrown: unknown) => thrown)).toMatchObject({
      status: 502,
      code: 'http_error',
    });
  });

  it('knows who is signed in as soon as a sign-in succeeds', async () => {
    client.setQueryData(accountKeys.signInOptions, OPTIONS);
    const signIn = new MutationObserver(client, queries.signIn());

    const done = signIn.mutate({ email: 'first@example.org', password: 'correct horse battery' });
    const sent = await request('/api/v1/auth/login');
    expect(sent.request.body).toEqual({
      email: 'first@example.org',
      password: 'correct horse battery',
    });
    sent.flush(ACCOUNT);
    await done;

    expect(client.getQueryData(accountKeys.me)).toEqual(ACCOUNT);
    // What the sign-in page offered is not kept for a later visit.
    expect(client.getQueryData(accountKeys.signInOptions)).toBeUndefined();
  });

  it('creates an account, which is signed in at once', async () => {
    const register = new MutationObserver(client, queries.register());

    const done = register.mutate({
      email: 'first@example.org',
      display_name: 'First',
      password: 'correct horse battery',
    });
    (await request('/api/v1/auth/register')).flush(ACCOUNT, { status: 201, statusText: '' });
    await done;

    expect(client.getQueryData(accountKeys.me)).toEqual(ACCOUNT);
  });

  it('asks again what the page may offer when a registration is refused as closed', async () => {
    client.setQueryData(accountKeys.signInOptions, OPTIONS);
    const register = new MutationObserver(client, queries.register());

    const done = register
      .mutate({
        email: 'second@example.org',
        display_name: 'Second',
        password: 'correct horse battery',
      })
      .catch((thrown: unknown) => thrown);
    (await request('/api/v1/auth/register')).flush(...refuse('registration_closed', 403));

    expect(await done).toMatchObject({ code: 'registration_closed' });
    expect(client.getQueryState(accountKeys.signInOptions)?.isInvalidated).toBe(true);
  });

  it('keeps no password once the screen that signed in or registered is left', async () => {
    const signIn = new MutationObserver(client, queries.signIn());
    const register = new MutationObserver(client, queries.register());
    const asked = [
      signIn.mutate({ email: 'first@example.org', password: 'correct horse' }),
      register.mutate({ email: 'first@example.org', display_name: 'First', password: 'battery' }),
    ].map((done) => done.catch((thrown: unknown) => thrown));
    (await request('/api/v1/auth/login')).flush(...refuse('invalid_credentials', 401));
    (await request('/api/v1/auth/register')).flush(...refuse('registration_closed', 403));
    await Promise.all(asked);
    // A refused password stays while its screen shows the refusal.
    expect(client.getMutationCache().getAll()).toHaveLength(2);

    // The screen is left: nothing holds the mutations any more.
    signIn.reset();
    register.reset();
    await vi.waitFor(() => expect(client.getMutationCache().getAll()).toEqual([]));
  });

  it('changes the password, and keeps neither one once the screen that asked let go', async () => {
    const change = new MutationObserver(client, queries.changePassword());
    const asked = change.mutate({ current_password: 'correct horse', new_password: 'battery' });
    const sent = await request('/api/v1/me/password');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({
      current_password: 'correct horse',
      new_password: 'battery',
    });
    sent.flush(null, { status: 204, statusText: '' });
    await asked;

    change.reset();
    await vi.waitFor(() => expect(client.getMutationCache().getAll()).toEqual([]));
  });

  it('changes the display name, and keeps the account as it answered', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    const change = new MutationObserver(client, queries.changeDisplayName());

    const done = change.mutate({ display_name: ' Ada ' });
    const sent = await request('/api/v1/me/display-name');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ display_name: ' Ada ' });
    sent.flush({ ...ACCOUNT, display_name: 'Ada' });
    await done;

    expect(client.getQueryData(accountKeys.me)).toEqual({ ...ACCOUNT, display_name: 'Ada' });
  });

  it('changes the name only once the settings on their way are kept', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    const settings = { language: 'fr', theme: 'dark', character: 'plain' } as const;
    const saving = new MutationObserver(client, queries.saveSettings()).mutate(settings);
    const change = new MutationObserver(client, queries.changeDisplayName());
    const changing = change.mutate({ display_name: 'Ada' });

    const saved = await request('/api/v1/me/settings');
    http.expectNone('/api/v1/me/display-name');
    saved.flush({ ...ACCOUNT, settings });
    await saving;
    const sent = await request('/api/v1/me/display-name');
    sent.flush({ ...ACCOUNT, settings, display_name: 'Ada' });
    await changing;

    expect(client.getQueryData(accountKeys.me)).toEqual({
      ...ACCOUNT,
      settings,
      display_name: 'Ada',
    });
  });

  it('leaves nothing of the account behind after a sign-out', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    client.setQueryData(['library'], { total: 3 });
    const saved = new MutationObserver(client, queries.saveSettings());
    const saving = saved.mutate({ language: 'fr', theme: 'dark', character: 'plain' });
    (await request('/api/v1/me/settings')).flush(ACCOUNT);
    await saving;
    const signOut = new MutationObserver(client, queries.signOut());

    const done = signOut.mutate();
    (await request('/api/v1/auth/logout')).flush(null, { status: 204, statusText: '' });
    await done;

    expect(client.getQueryData(accountKeys.me)).toBeNull();
    expect(client.getQueryData(['library'])).toBeUndefined();
    // What was asked for the account went with it; the sign-out alone was still on its way.
    expect(
      client
        .getMutationCache()
        .getAll()
        .map((each) => each.state.variables),
    ).toEqual([undefined]);
  });

  it('stays signed in when the sign-out is refused', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    const signOut = new MutationObserver(client, queries.signOut());

    const done = signOut.mutate().catch((thrown: unknown) => thrown);
    (await request('/api/v1/auth/logout')).flush(...refuse('database_unavailable', 503));

    expect(await done).toMatchObject({ code: 'database_unavailable' });
    expect(client.getQueryData(accountKeys.me)).toEqual(ACCOUNT);
  });

  it('opens registration: what the sign-in page may offer says so at once', async () => {
    const closed = { registration_open: false } as SignInOptions;
    client.setQueryData(accountKeys.signInOptions, closed);
    const set = new MutationObserver(client, queries.setRegistration());

    const done = set.mutate(true);
    const sent = await request('/api/v1/instance/registration');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ open: true });
    sent.flush(null, { status: 204, statusText: '' });
    await done;

    expect(client.getQueryData(accountKeys.signInOptions)).toEqual({ registration_open: true });
  });

  it('keeps the three settings on the account, and the account as it answered', async () => {
    client.setQueryData(accountKeys.me, ACCOUNT);
    const save = new MutationObserver(client, queries.saveSettings());
    const settings = { language: 'fr', theme: 'dark', character: 'plain' } as const;

    const done = save.mutate(settings);
    const sent = await request('/api/v1/me/settings');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual(settings);
    sent.flush({ ...ACCOUNT, settings });
    await done;

    expect(client.getQueryData(accountKeys.me)).toEqual({ ...ACCOUNT, settings });
  });
});

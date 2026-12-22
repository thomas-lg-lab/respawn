import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import {
  type ApiToken,
  type Invitation,
  type LibraryGame,
  type LinkedAccount,
  type Shares,
  type SignInOptions,
  type SyncRun,
  timeZoneKeys,
} from '@respawn/data';
import { QueryClient } from '@tanstack/angular-query';
import { TEST_LINKED_ACCOUNT, TEST_SYNC_RUN } from '@respawn/data/testing';
import {
  ACCOUNT,
  LIBRARY_FIRST_PAGE,
  NOTHING_SHARED,
  SIGN_IN_OPTIONS,
  api,
  field,
  start,
  text,
  type,
} from '@app/testing/app-testing';
import { linkedAccount } from '@app/testing/linked-accounts';
import { game } from '@app/testing/games';
import '../../layout/shell';
import './account';

const LINKED = `/linked-accounts/${TEST_LINKED_ACCOUNT.id}`;
const KEY = `${LINKED}/key`;
const SYNC = `${LINKED}/sync`;
const LAST_PLAYED = '/library?sort=last_played&offset=0&limit=12';
const INVITATIONS = '/instance/invitations';
const TOKENS = '/me/tokens';
const NONE_PLAYED = { total: 0, offset: 0, limit: 12, games: [] };

describe('Account', () => {
  /** Opens the account screen, signed in, with these accounts linked. */
  async function open(
    accounts: LinkedAccount[],
    path = '/account',
    offered: SignInOptions = SIGN_IN_OPTIONS,
    played: LibraryGame[] = [],
    pending: Invitation[] = [],
    tokens: ApiToken[] = [],
  ) {
    const { harness, server, arrived } = await start(path);
    await server.answer('/me', ACCOUNT);
    await server.home(accounts);
    await arrived;
    await server.shares();
    // ACCOUNT is the administrator: its screen also asks what the instance offers.
    await server.answer('/config', offered);
    await server.answer(INVITATIONS, pending);
    // Its tokens are asked once their tab is open.
    if (path === '/account/tokens') await server.answer(TOKENS, { tokens });
    // And the games played last, for one of them drawn beside the shares.
    await server.answer(LAST_PLAYED, { ...NONE_PLAYED, total: played.length, games: played });
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;
    /**
     * The accounts are asked again after something changed them. When their answer says the
     * library changed, it is stale: the games played last are asked again as soon as the answer
     * is read, which is a turn later.
     */
    const told = async (now: LinkedAccount[]) => {
      await server.home(now);
      await new Promise((turn) => setTimeout(turn));
      for (const asked of server.http.match(`/api/v1${LAST_PLAYED}`)) asked.flush(NONE_PLAYED);
      await harness.fixture.whenStable();
    };
    return { harness, server, screen, told };
  }

  const click = (screen: HTMLElement, selector: string) =>
    screen.querySelector<HTMLButtonElement>(selector)!.click();

  beforeEach(() => localStorage.clear());
  afterEach(() => api().http.verify());

  it('says who is signed in and which game accounts are linked, each on its tab', async () => {
    const { screen, harness } = await open([linkedAccount()]);

    expect(text(screen, 'h1')).toBe('Mon compte');
    expect(text(screen, '[data-identity] [data-account-name]')).toBe('First');
    expect(text(screen, '[data-identity] [data-account-email]')).toBe('first@example.org');
    const tabs = [...screen.querySelectorAll<HTMLAnchorElement>('[data-account-tab]')];
    expect(tabs.map((tab) => tab.textContent.trim())).toEqual([
      'Compte',
      'Bibliothèques',
      'Partage',
      'Jetons d’API',
      'Instance',
    ]);
    expect(tabs[0]!.getAttribute('aria-current')).toBe('page');
    expect(screen.querySelector('[data-linked-account]')).toBeNull();

    tabs[1]!.focus();
    tabs[1]!.click();
    await harness.fixture.whenStable();
    expect(TestBed.inject(Location).path()).toBe('/account/linked');
    expect(tabs[1]!.getAttribute('aria-current')).toBe('page');
    expect(screen.querySelector('[data-identity]')).toBeNull();
    expect(document.activeElement).toBe(tabs[1]);
    // Steam gave no name: the account is told by its id there.
    expect(text(screen, '[data-linked-account] [data-name]')).toBe('76561190000000001');
    expect(text(screen, '[data-key-state]')).toBe('Lu avec la clé de l’instance');
    expect(text(screen, '[data-last-sync]')).toContain('Dernière synchronisation réussie');
    expect(screen.querySelector('[data-key-remove]')).toBeNull();
  });

  it('shares a scope with its switch, and draws on one of the owner’s games what it adds', async () => {
    const hades = game('Hades', {
      playtime_seconds: 36_000,
      last_played_at: '2026-12-01T20:00:00Z',
      favourite_since: '2026-11-01T00:00:00Z',
      status: { value: 'finished', set_by: 'hand', since: '2026-11-02T00:00:00Z' },
    });
    const { screen, server, harness } = await open(
      [linkedAccount()],
      '/account/sharing',
      SIGN_IN_OPTIONS,
      [game('Celeste', { last_played_at: '2026-12-08T20:00:00Z' }), hades],
    );
    const switchOf = (scope: string) =>
      screen.querySelector<HTMLButtonElement>(`[data-share="${scope}"] [role="switch"]`)!;

    expect(text(screen, '[data-sharing-alone]')).toContain('Personne d’autre');
    expect(switchOf('library').getAttribute('aria-checked')).toBe('false');
    expect(switchOf('library').textContent?.trim()).toBe('Bibliothèque');
    // Nothing shared: the game a member would see shows nothing of it. The one that shows the
    // most is drawn, not the one played last.
    expect(text(screen, '[data-share-preview]')).toContain('Hades');
    expect(screen.querySelector('[data-preview-nothing]')).not.toBeNull();

    switchOf('library').click();
    const sent = await server.request('/me/shares/library');
    expect(sent.request.method).toBe('PUT');
    await vi.waitFor(() => expect(switchOf('opinions').getAttribute('aria-disabled')).toBe('true'));
    const shared: Shares = {
      ...NOTHING_SHARED,
      scopes: [
        { scope: 'library', shared: true, since: '2026-12-09T10:00:00Z' },
        { scope: 'opinions', shared: true, since: '2026-12-09T10:00:00Z' },
        { scope: 'activity', shared: false, since: null },
      ],
    };
    sent.flush(shared);
    await harness.fixture.whenStable();

    expect(switchOf('library').getAttribute('aria-checked')).toBe('true');
    expect(switchOf('opinions').getAttribute('aria-disabled')).toBeNull();
    expect(screen.querySelector('[data-preview-nothing]')).toBeNull();
    expect(text(screen, '[data-preview-library]')).toBe('10 h');
    expect(text(screen, '[data-preview-opinions]')).toBe('Fini');
    expect(screen.querySelector('[data-preview-favourite]')).not.toBeNull();
    expect(screen.querySelector('[data-preview-activity]')).toBeNull();

    switchOf('library').click();
    await server.refuse('/me/shares/library', 404, 'unknown_scope');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-sharing-failure]')).toBe(
      'Ce partage n’existe pas. Rechargez la page.',
    );
    expect(switchOf('library').getAttribute('aria-checked')).toBe('true');
  });

  it('makes a token of the public API, shows its secret once, and revokes one', async () => {
    const older: ApiToken = {
      id: 'tok-0',
      name: 'Home server',
      hint: 'rsp_…a1b2',
      created_at: '2026-12-01T10:00:00Z',
      expires_at: null,
      last_used_at: null,
    };
    const { screen, server, harness } = await open(
      [linkedAccount()],
      '/account/tokens',
      SIGN_IN_OPTIONS,
      [],
      [],
      [older],
    );
    expect(text(screen, '[data-tokens-section] h2')).toBe('Jetons de l’API publique');
    expect(text(screen, '[data-token="tok-0"] [data-token-name]')).toBe('Home server');
    expect(text(screen, '[data-token="tok-0"] [data-token-about]')).toContain('sans fin');
    expect(text(screen, '[data-token="tok-0"] [data-token-about]')).toContain('Jamais utilisé');

    click(screen, '[data-token-make]');
    await harness.fixture.whenStable();
    server.http.expectNone(`/api/v1${TOKENS}`);

    type(field(screen, 'Nom'), '  Script  ');
    const lifetime = screen.querySelector<HTMLSelectElement>('[data-token-lifetime]')!;
    lifetime.value = '30';
    lifetime.dispatchEvent(new Event('change'));
    click(screen, '[data-token-make]');
    const made = await server.request(TOKENS);
    expect(made.request.method).toBe('POST');
    expect(made.request.body).toEqual({ name: 'Script', expires_in_days: 30 });
    const token = {
      id: 'tok-1',
      name: 'Script',
      hint: 'rsp_…k3Xz',
      created_at: '2026-12-09T10:00:00Z',
      expires_at: '2027-01-08T10:00:00Z',
      last_used_at: null,
    };
    made.flush({ token, secret: 'rsp_the-secret-k3Xz' }, { status: 201, statusText: '' });
    await server.answer(TOKENS, { tokens: [token, older] });
    await harness.fixture.whenStable();

    const secret = screen.querySelector<HTMLElement>('[data-token-secret]')!;
    expect(secret.textContent.trim()).toBe('rsp_the-secret-k3Xz');
    await vi.waitFor(() => expect(document.activeElement).toBe(secret));

    click(screen, '[data-token="tok-0"] [data-token-revoke]');
    const revoked = await server.request(`${TOKENS}/tok-0`);
    expect(revoked.request.method).toBe('DELETE');
    revoked.flush(null, { status: 204, statusText: '' });
    await server.answer(TOKENS, { tokens: [token] });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-token="tok-0"]')).toBeNull();
    await vi.waitFor(() => expect(document.activeElement).toBe(field(screen, 'Nom')));

    click(screen, '[data-token="tok-1"] [data-token-revoke]');
    const revokedMade = await server.request(`${TOKENS}/tok-1`);
    revokedMade.flush(null, { status: 204, statusText: '' });
    await server.answer(TOKENS, { tokens: [] });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-token-secret]')).toBeNull();
    expect(screen.querySelector('[data-no-tokens]')).not.toBeNull();
  });

  it('says why a token was not made', async () => {
    const { screen, server, harness } = await open([linkedAccount()], '/account/tokens');
    type(field(screen, 'Nom'), 'One more');
    click(screen, '[data-token-make]');
    await server.refuse(TOKENS, 409, 'too_many_tokens');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-tokens-failure]')).toBe(
      'Ce compte a déjà 20 jetons : révoquez-en un d’abord.',
    );
    expect(screen.querySelector('[data-token-secret]')).toBeNull();
  });

  it('makes an invitation, shows its link and its code once, and takes one back', async () => {
    const { screen, server, harness } = await open([linkedAccount()], '/account/instance');
    expect(text(screen, '[data-invitations] h3')).toBe('Invitations');
    expect(screen.querySelector('[data-invitation-made]')).toBeNull();

    click(screen, '[data-invitation-make]');
    const made = await server.request(INVITATIONS);
    expect(made.request.method).toBe('POST');
    made.flush(
      {
        id: 'inv-1',
        token: 'the-token',
        created_at: '2026-12-09T10:00:00Z',
        expires_at: '2026-12-16T10:00:00Z',
      },
      { status: 201, statusText: '' },
    );
    // The list is asked again: the new one is in it, with an older one.
    await server.answer(INVITATIONS, [
      { id: 'inv-0', created_at: '2026-12-08T10:00:00Z', expires_at: '2026-12-15T10:00:00Z' },
      { id: 'inv-1', created_at: '2026-12-09T10:00:00Z', expires_at: '2026-12-16T10:00:00Z' },
    ]);
    await harness.fixture.whenStable();

    const link = screen.querySelector<HTMLElement>('[data-invitation-link]')!;
    expect(link.textContent.trim()).toBe(`${location.origin}/invitation#the-token`);
    expect(screen.querySelector('[data-invitation-made] svg')?.getAttribute('aria-label')).toBe(
      'QR code du lien d’invitation',
    );
    await vi.waitFor(() => expect(document.activeElement).toBe(link));
    // The one just made is shown above, not listed again.
    expect(screen.querySelectorAll('[data-invitation]').length).toBe(1);

    click(screen, '[data-invitation="inv-0"] [data-invitation-revoke]');
    const revoked = await server.request(`${INVITATIONS}/inv-0`);
    expect(revoked.request.method).toBe('DELETE');
    revoked.flush(null, { status: 204, statusText: '' });
    await server.answer(INVITATIONS, [
      { id: 'inv-1', created_at: '2026-12-09T10:00:00Z', expires_at: '2026-12-16T10:00:00Z' },
    ]);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation="inv-0"]')).toBeNull();
    await vi.waitFor(() =>
      expect(document.activeElement).toBe(screen.querySelector('[data-invitation-make]')),
    );

    // The one just made is taken back from its own card, whose link and code leave with it.
    click(screen, '[data-invitation-revoke-made]');
    const revokedMade = await server.request(`${INVITATIONS}/inv-1`);
    expect(revokedMade.request.method).toBe('DELETE');
    revokedMade.flush(null, { status: 204, statusText: '' });
    await server.answer(INVITATIONS, []);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-made]')).toBeNull();
    expect(screen.querySelector('[data-invitation-link]')).toBeNull();
  });

  it('an invitation just made and used meanwhile leaves with its link when taken back', async () => {
    const { screen, server, harness } = await open([linkedAccount()], '/account/instance');
    click(screen, '[data-invitation-make]');
    (await server.request(INVITATIONS)).flush(
      {
        id: 'inv-1',
        token: 'the-token',
        created_at: '2026-12-09T10:00:00Z',
        expires_at: '2026-12-16T10:00:00Z',
      },
      { status: 201, statusText: '' },
    );
    await server.answer(INVITATIONS, [
      { id: 'inv-1', created_at: '2026-12-09T10:00:00Z', expires_at: '2026-12-16T10:00:00Z' },
    ]);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-link]')).not.toBeNull();

    // Used by its guest in the meantime: the API knows of no pending one any more.
    click(screen, '[data-invitation-revoke-made]');
    await server.refuse(`${INVITATIONS}/inv-1`, 404, 'invitation_unknown');
    await server.answer(INVITATIONS, []);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-made]')).toBeNull();
    expect(screen.querySelector('[data-invitation-link]')).toBeNull();
  });

  it('follows two take-backs at once, each to its own end', async () => {
    const { screen, server, harness } = await open(
      [linkedAccount()],
      '/account/instance',
      SIGN_IN_OPTIONS,
      [],
      [
        { id: 'inv-a', created_at: '2026-12-08T10:00:00Z', expires_at: '2026-12-15T10:00:00Z' },
        { id: 'inv-b', created_at: '2026-12-09T10:00:00Z', expires_at: '2026-12-16T10:00:00Z' },
      ],
    );
    const revoke = (id: string) =>
      screen.querySelector<HTMLElement>(`[data-invitation="${id}"] [data-invitation-revoke]`)!;

    revoke('inv-a').click();
    const first = await server.request(`${INVITATIONS}/inv-a`);
    revoke('inv-b').click();
    const second = await server.request(`${INVITATIONS}/inv-b`);
    await vi.waitFor(() => expect(revoke('inv-a').getAttribute('aria-disabled')).toBe('true'));
    expect(revoke('inv-b').getAttribute('aria-disabled')).toBe('true');

    // The first, refused, says so and may be pressed again, though a later one was asked since.
    first.flush(
      { error: { code: 'http_error', message: 'In English, for the log.' } },
      { status: 500, statusText: '' },
    );
    await server.answer(INVITATIONS, [
      { id: 'inv-a', created_at: '2026-12-08T10:00:00Z', expires_at: '2026-12-15T10:00:00Z' },
      { id: 'inv-b', created_at: '2026-12-09T10:00:00Z', expires_at: '2026-12-16T10:00:00Z' },
    ]);
    // The second is still on its way: waited for by what it shows, the screen is not yet still.
    await vi.waitFor(() => {
      expect(screen.querySelector('[data-invitations-failure]')).not.toBeNull();
      expect(revoke('inv-a').getAttribute('aria-disabled')).toBeNull();
    });

    second.flush(null, { status: 204, statusText: '' });
    await server.answer(INVITATIONS, [
      { id: 'inv-a', created_at: '2026-12-08T10:00:00Z', expires_at: '2026-12-15T10:00:00Z' },
    ]);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation="inv-b"]')).toBeNull();
    expect(revoke('inv-a').getAttribute('aria-disabled')).toBeNull();
  });

  it('leads to the Steam link, which comes back here, when none is linked', async () => {
    const { screen } = await open([], '/account/linked');

    expect(text(screen, '[data-none-linked]')).toBe('Aucun compte de jeu n’est encore lié.');
    expect(screen.querySelector('[data-link-steam]')?.getAttribute('href')).toBe(
      '/api/v1/linked-accounts/steam/link?return_to=%2Faccount%2Flinked',
    );
  });

  it('says that an account was linked, once, and reads its library at once', async () => {
    const unread = linkedAccount(
      { last: null, last_succeeded_at: null },
      { linked_at: new Date().toISOString() },
    );
    // Not `open`: the screen is not at rest while the reading it asked for is on its way.
    const { harness, server, arrived } = await start('/account/linked?steam_link=linked');
    await server.answer('/me', ACCOUNT);
    await server.home([unread]);
    await arrived;
    await server.shares();
    await server.answer('/config', SIGN_IN_OPTIONS);
    await server.answer(INVITATIONS, []);
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    const screen = harness.fixture.nativeElement as HTMLElement;

    const asked = await server.request(SYNC);
    expect(text(screen, '[data-steam-link="linked"]')).toBe('Votre compte Steam est lié.');
    expect(TestBed.inject(Location).path()).toBe('/account/linked');
    await vi.waitFor(() =>
      expect(text(screen, '[data-sync]')).toContain('Synchronisation en cours…'),
    );

    asked.flush(TEST_SYNC_RUN);
    await server.home([linkedAccount()]);
    // A reading makes the library stale: the games played last are read again.
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();
    expect(text(screen, '[data-last-sync]')).toContain('Dernière synchronisation réussie');
  });

  it('says why the last reading failed, and whose key Steam refused', async () => {
    const last: SyncRun = { ...TEST_SYNC_RUN, outcome: 'failed', error: 'refused', own_key: true };
    const { screen } = await open(
      [linkedAccount({ last, last_succeeded_at: null }, { has_own_key: true })],
      '/account/linked',
    );

    expect(text(screen, '[data-sync-reason]')).toBe('Steam a refusé votre clé d’API.');
    expect(text(screen, '[data-last-sync]')).toBe('Aucune synchronisation n’a encore réussi.');
    expect(text(screen, '[data-key-state]')).toBe('Lu avec votre propre clé');
  });

  it('reads an account now, and says when it is too soon', async () => {
    const { screen, server, told } = await open([linkedAccount()], '/account/linked');

    click(screen, '[data-sync-now]');
    const asked = await server.request(SYNC);
    expect(asked.request.method).toBe('POST');
    asked.flush(
      { error: { code: 'too_many_requests', message: 'In English, for the log.' } },
      { status: 429, statusText: '' },
    );
    await told([linkedAccount()]);

    expect(text(screen, '[data-notice]')).toBe(
      'Une synchronisation vient d’être demandée. Réessayez dans une minute.',
    );
  });

  it('gives a key of the owner’s, and keeps none of it in the page', async () => {
    const { screen, server, harness, told } = await open([linkedAccount()], '/account/linked');

    type(field(screen, 'Votre clé d’API Web Steam'), ' 0123456789ABCDEF0123456789ABCDEF ');
    // Drawn before it is sent, as when a person types then submits.
    await harness.fixture.whenStable();
    const give = screen.querySelector<HTMLButtonElement>('[data-key-give]')!;
    give.focus();
    give.click();
    const sent = await server.request(KEY);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ key: '0123456789ABCDEF0123456789ABCDEF' });
    sent.flush(null, { status: 204, statusText: '' });
    await told([linkedAccount({}, { has_own_key: true })]);

    expect(text(screen, '[data-notice]')).toBe(
      'Votre clé est gardée. La prochaine synchronisation dira si Steam l’accepte.',
    );
    expect(text(screen, '[data-key-state]')).toBe('Lu avec votre propre clé');
    expect(field(screen, 'Une autre clé d’API Web Steam').value).toBe('');
    // Nothing is left to give, and the button still keeps the focus.
    expect(give.getAttribute('aria-disabled')).toBe('true');
    expect(give.disabled).toBe(false);
    expect(document.activeElement).toBe(give);
  });

  it('waits for a key before it sends one, and marks no error on an empty field', async () => {
    const { screen, harness } = await open([linkedAccount()], '/account/linked');
    const key = field(screen, 'Votre clé d’API Web Steam');

    expect(screen.querySelector('[data-key-give]')!.getAttribute('aria-disabled')).toBe('true');
    key.dispatchEvent(new Event('blur'));
    screen.querySelector<HTMLFormElement>('[data-own-key]')!.requestSubmit();
    await harness.fixture.whenStable();

    expect(key.getAttribute('aria-invalid')).toBeNull();
    // `verify` fails on a request nobody answered: none left.

    type(key, 'A1B2');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-key-give]')!.getAttribute('aria-disabled')).toBeNull();
  });

  it('says on its field that a key is not one of the store’s, until another is typed', async () => {
    const { screen, server, told, harness } = await open([linkedAccount()], '/account/linked');
    const key = field(screen, 'Votre clé d’API Web Steam');

    type(key, 'not a key');
    screen.querySelector<HTMLButtonElement>('[data-key-give]')!.focus();
    screen.querySelector<HTMLFormElement>('[data-own-key]')!.requestSubmit();
    await server.refuse(KEY, 400, 'invalid_key');
    await told([linkedAccount()]);

    expect(key.getAttribute('aria-invalid')).toBe('true');
    expect(text(screen, `#${key.getAttribute('aria-describedby')}`)).toBe(
      'Ce n’est pas une clé d’API Web Steam : elle n’est faite que de lettres et de chiffres.',
    );
    await vi.waitFor(() => expect(document.activeElement).toBe(key));
    expect(screen.querySelector('[data-notice]')).toBeNull();
    // Still there to correct: only a key that was kept leaves the field.
    expect(key.value).toBe('not a key');

    type(key, 'A1B2');
    await harness.fixture.whenStable();
    expect(key.getAttribute('aria-invalid')).toBeNull();
  });

  it('asks the browser for no saved password in the key’s field', async () => {
    const { screen } = await open([linkedAccount()], '/account/linked');

    // `off` is ignored on a password's field: the account's own password would be offered.
    expect(field(screen, 'Votre clé d’API Web Steam').getAttribute('autocomplete')).toBe(
      'new-password',
    );
  });

  it('follows what two accounts wait for at once, and says each outcome on its card', async () => {
    const other = linkedAccount(
      {},
      { id: '0198a000-0000-7000-8000-0000000000ff', external_id: '2' },
    );
    const { screen, server, told } = await open([linkedAccount(), other], '/account/linked');
    const cards = () => [...screen.querySelectorAll<HTMLElement>('[data-linked-account]')];
    const card = (index: number) => cards()[index]!;
    const syncNow = (card: HTMLElement) =>
      card.querySelector<HTMLButtonElement>('[data-sync-now]')!;

    syncNow(card(0)).click();
    const first = await server.request(SYNC);
    syncNow(card(1)).click();
    const second = await server.request(`/linked-accounts/${other.id}/sync`);

    // The second reading did not take the first one's place. Not `whenStable`: the screen is
    // not at rest while a reading is on its way.
    await vi.waitFor(() =>
      expect(cards().map((one) => syncNow(one).getAttribute('aria-disabled'))).toEqual([
        'true',
        'true',
      ]),
    );

    first.flush(
      { error: { code: 'too_many_requests', message: 'In English, for the log.' } },
      { status: 429, statusText: '' },
    );
    // Not `told`: the other reading is still on its way.
    await server.home([linkedAccount(), other]);

    await vi.waitFor(() =>
      expect(text(card(0), '[data-notice]')).toContain('Réessayez dans une minute'),
    );
    expect(cards().map((one) => syncNow(one).getAttribute('aria-disabled'))).toEqual([
      null,
      'true',
    ]);

    second.flush(TEST_SYNC_RUN);
    await told([linkedAccount(), other]);
    expect(text(card(0), '[data-notice]')).toContain('Réessayez dans une minute');
    expect(cards().map((one) => syncNow(one).getAttribute('aria-disabled'))).toEqual([null, null]);
  });

  it('keeps the focus on "sync now" while its sync runs, and asks no second one', async () => {
    const { screen, server, told } = await open([linkedAccount()], '/account/linked');
    const syncNow = screen.querySelector<HTMLElement>('[data-sync-now]')!;

    syncNow.focus();
    syncNow.click();
    const sent = await server.request(SYNC);
    // Not `whenStable`: the screen is not at rest while a reading is on its way.
    await vi.waitFor(() => expect(syncNow.getAttribute('aria-disabled')).toBe('true'));
    expect(document.activeElement).toBe(syncNow);

    syncNow.click();
    await new Promise((resolve) => setTimeout(resolve));
    expect(server.http.match(`/api/v1${SYNC}`)).toEqual([]);

    sent.flush(TEST_SYNC_RUN);
    await told([linkedAccount()]);
  });

  it('says on the screen that an account is no longer there, once its card is gone', async () => {
    const { screen, server, told } = await open([linkedAccount()], '/account/linked');

    click(screen, '[data-sync-now]');
    await server.refuse(SYNC, 404, 'unknown_linked_account');
    await told([]);

    expect(screen.querySelector('[data-linked-account]')).toBeNull();
    expect(text(screen, '[data-screen-notice]')).toBe(
      'Ce compte lié n’existe plus. Rechargez la page.',
    );
    expect(screen.querySelector('[data-screen-notice]')?.getAttribute('role')).toBe('alert');
  });

  it('asks nothing more of an account while it is unlinked', async () => {
    const { screen, server, harness, told } = await open(
      [linkedAccount({}, { has_own_key: true })],
      '/account/linked',
    );

    click(screen, '[data-unlink]');
    await harness.fixture.whenStable();
    const confirm = screen.querySelector<HTMLButtonElement>('[data-unlink-confirm]')!;
    confirm.focus();
    confirm.click();
    const sent = await server.request(LINKED);

    const waiting = ['sync-now', 'key-remove', 'unlink-confirm', 'unlink-cancel'].map((name) =>
      screen.querySelector<HTMLButtonElement>(`[data-${name}]`)!,
    );
    await vi.waitFor(() =>
      expect(waiting.map((each) => each.getAttribute('aria-disabled'))).toEqual(
        waiting.map(() => 'true'),
      ),
    );
    expect(waiting.some((each) => each.disabled)).toBe(false);
    for (const each of waiting) each.click();
    await new Promise((turn) => setTimeout(turn));
    server.http.expectNone(() => true);
    expect(screen.querySelector('[data-unlink-warning]')).not.toBeNull();
    expect(document.activeElement).toBe(confirm);

    sent.flush(null, { status: 204, statusText: '' });
    await told([]);
  });

  it.each(['data-key-give', 'data-key-remove'])(
    'keeps the focus on %s while the key is on its way, and asks nothing more',
    async (press) => {
      const { screen, server, harness, told } = await open(
        [linkedAccount({}, { has_own_key: true })],
        '/account/linked',
      );
      type(field(screen, 'Une autre clé d’API Web Steam'), 'A1B2');
      click(screen, '[data-unlink]');
      await harness.fixture.whenStable();
      const pressed = screen.querySelector<HTMLButtonElement>(`[${press}]`)!;
      pressed.focus();
      pressed.click();
      const sent = await server.request(KEY);

      const waiting = ['key-give', 'key-remove', 'unlink-confirm'].map((name) =>
        screen.querySelector<HTMLButtonElement>(`[data-${name}]`)!,
      );
      await vi.waitFor(() =>
        expect(waiting.map((each) => each.getAttribute('aria-disabled'))).toEqual(
          waiting.map(() => 'true'),
        ),
      );
      expect(waiting.some((each) => each.disabled)).toBe(false);
      screen.querySelector<HTMLFormElement>('[data-own-key]')!.requestSubmit();
      for (const each of waiting) each.click();
      sent.flush(
        { error: { code: 'database_unavailable', message: '' } },
        { status: 503, statusText: '' },
      );
      await told([linkedAccount({}, { has_own_key: true })]);

      server.http.expectNone(() => true);
      expect(pressed.getAttribute('aria-disabled')).toBeNull();
      expect(document.activeElement).toBe(pressed);
    },
  );

  it('takes the owner’s key away', async () => {
    const { screen, server, told } = await open(
      [linkedAccount({}, { has_own_key: true })],
      '/account/linked',
    );

    const remove = screen.querySelector<HTMLButtonElement>('[data-key-remove]')!;
    remove.focus();
    remove.click();
    const sent = await server.request(KEY);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(null, { status: 204, statusText: '' });
    await told([linkedAccount()]);

    expect(text(screen, '[data-notice]')).toContain('Votre clé est retirée');
    expect(text(screen, '[data-key-state]')).toBe('Lu avec la clé de l’instance');
    await vi.waitFor(() =>
      expect(document.activeElement).toBe(field(screen, 'Votre clé d’API Web Steam')),
    );
  });

  it('leaves the focus where the visitor moved it while the key was being taken away', async () => {
    const { screen, server, told } = await open(
      [linkedAccount({}, { has_own_key: true })],
      '/account/linked',
    );
    const remove = screen.querySelector<HTMLButtonElement>('[data-key-remove]')!;
    remove.focus();
    remove.click();
    const sent = await server.request(KEY);
    const tab = screen.querySelector<HTMLElement>('[data-account-tab="linked"]')!;
    tab.focus();
    sent.flush(null, { status: 204, statusText: '' });
    await told([linkedAccount()]);
    await new Promise((turn) => setTimeout(turn, 20));

    expect(screen.querySelector('[data-key-remove]')).toBeNull();
    expect(document.activeElement).toBe(tab);
  });

  it('unlinks only once asked twice, and says what is forgotten in between', async () => {
    const { screen, server, harness, told } = await open([linkedAccount()], '/account/linked');

    click(screen, '[data-unlink]');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-unlink-warning]')).toContain('C’est définitif');

    const confirm = screen.querySelector<HTMLButtonElement>('[data-unlink-confirm]')!;
    confirm.focus();
    confirm.click();
    const sent = await server.request(LINKED);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(null, { status: 204, statusText: '' });
    await told([]);

    expect(screen.querySelector('[data-linked-account]')).toBeNull();
    expect(text(screen, '[data-screen-notice]')).toBe(
      'Le compte est délié, et ce qui en avait été lu est oublié.',
    );
    expect(text(screen, '[data-none-linked]')).toBe('Aucun compte de jeu n’est encore lié.');
    await vi.waitFor(() =>
      expect(document.activeElement).toBe(screen.querySelector('[data-link-steam]')),
    );
  });

  it('keeps the account linked when the visitor thinks again', async () => {
    const { screen, harness } = await open([linkedAccount()], '/account/linked');

    click(screen, '[data-unlink]');
    await harness.fixture.whenStable();
    click(screen, '[data-unlink-cancel]');
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-unlink-warning]')).toBeNull();
    expect(screen.querySelector('[data-linked-account]')).not.toBeNull();
  });

  it('reads the games for the header’s search once its field is used, not before', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const games = LIBRARY_FIRST_PAGE;
    const search = screen.querySelector<HTMLInputElement>('[data-search] input')!;

    // This screen shows no game, and the focus passing on the search's button asks for none.
    screen
      .querySelector('[data-search-open]')!
      .dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    await harness.fixture.whenStable();
    server.http.expectNone(`/api/v1${games}`);

    search.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
    await server.answer(games, {
      total: 2,
      offset: 0,
      limit: 500,
      games: [game('Portal 2'), game('Celeste')],
    });
    type(search, 'po');
    await harness.fixture.whenStable();

    expect(
      [...screen.querySelectorAll('[data-suggestion] [data-title]')].map((each) =>
        each.textContent.trim(),
      ),
    ).toEqual(['Portal 2']);
  });

  it('lets the administrator open registration, and close it again', async () => {
    const { harness, server, screen } = await open([linkedAccount()], '/account/instance');

    expect(text(screen, '[data-registration-state]')).toBe('Les inscriptions sont fermées');
    // Opening is asked twice: the first press only says what it means, and may be taken back.
    click(screen, '[data-registration-change]');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-registration-warning]')).toContain('toute personne');
    click(screen, '[data-registration-cancel]');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-registration-warning]')).toBeNull();

    click(screen, '[data-registration-change]');
    await harness.fixture.whenStable();
    click(screen, '[data-registration-confirm]');
    const sent = await server.request('/instance/registration');
    expect(sent.request.body).toEqual({ open: true });
    // The button that took the confirmation's place has the focus while the change is on its
    // way, and a press on it meanwhile asks nothing.
    const change = screen.querySelector<HTMLElement>('[data-registration-change]')!;
    await vi.waitFor(() => expect(change.getAttribute('aria-disabled')).toBe('true'));
    await vi.waitFor(() => expect(document.activeElement).toBe(change));
    change.click();
    expect(screen.querySelector('[data-registration-warning]')).toBeNull();
    sent.flush(null, { status: 204, statusText: '' });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-registration-state]')).toBe('Les inscriptions sont ouvertes');
    expect(text(screen, '[data-registration-change]')).toBe('Fermer les inscriptions');

    // Closing is one press. Refused: said on the card, and nothing changes.
    click(screen, '[data-registration-change]');
    await server.refuse('/instance/registration', 403, 'forbidden');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-registration-failure]')).toContain('Seul un administrateur');
    expect(text(screen, '[data-registration-state]')).toBe('Les inscriptions sont ouvertes');
  });

  it('signs out everywhere else, and says how many sessions it closed', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);

    click(screen, '[data-sign-out-elsewhere]');
    const sent = await server.request('/me/other-sessions');
    expect(sent.request.method).toBe('DELETE');
    // While it is on its way the button stays where it is, and a press asks nothing more.
    const button = screen.querySelector<HTMLElement>('[data-sign-out-elsewhere]')!;
    await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'));
    button.click();
    sent.flush({ closed: 2 });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-sessions-closed]')).toBe('2 autres sessions fermées.');
    // This session stays: nothing sends the visitor to the sign-in.
    expect(text(screen, 'h1')).toBe('Mon compte');

    click(screen, '[data-sign-out-elsewhere]');
    await server.answer('/me/other-sessions', { closed: 0 });
    await harness.fixture.whenStable();
    expect(text(screen, '[data-sessions-closed]')).toBe('Aucune autre session n’était ouverte.');
  });

  it('changes the display name, which the header shows at once', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const name = field(screen, 'Nom affiché');
    expect(name.value).toBe('First');

    type(name, ' Ada ');
    await harness.fixture.whenStable();
    const form = screen.querySelector<HTMLFormElement>('[data-display-name-form]')!;
    form.requestSubmit();
    const sent = await server.request('/me/display-name');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ display_name: ' Ada ' });
    // While it is on its way the button stays where it is, and a second submission asks nothing more.
    const button = screen.querySelector<HTMLButtonElement>('[data-display-name-change]')!;
    await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'));
    expect(button.disabled).toBe(false);
    form.requestSubmit();
    sent.flush({ ...ACCOUNT, display_name: 'Ada' });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-display-name-notice]')).toBe('Votre nom affiché est changé.');
    expect(screen.querySelector('[data-display-name-notice]')?.getAttribute('role')).toBe('status');
    expect(button.getAttribute('aria-disabled')).toBeNull();
    expect(name.value).toBe('Ada');
    const shown = [...screen.querySelectorAll('[data-account-name]')];
    expect(shown.map((each) => each.textContent.trim())).toEqual(['Ada', 'Ada']);
  });

  it('shows the name as it was kept, even when it is the one it had', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const name = field(screen, 'Nom affiché');
    type(name, ' First ');
    screen.querySelector<HTMLFormElement>('[data-display-name-form]')!.requestSubmit();
    await server.answer('/me/display-name', ACCOUNT);
    await harness.fixture.whenStable();

    expect(name.value).toBe('First');
  });

  it('keeps what is typed while a change of name is on its way', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const name = field(screen, 'Nom affiché');
    type(name, 'Ada');
    screen.querySelector<HTMLFormElement>('[data-display-name-form]')!.requestSubmit();
    const sent = await server.request('/me/display-name');
    type(name, 'Ada Lovelace');
    sent.flush({ ...ACCOUNT, display_name: 'Ada' });
    await harness.fixture.whenStable();

    expect(name.value).toBe('Ada Lovelace');
    expect(text(screen, '[data-identity] [data-account-name]')).toBe('Ada');
  });

  it('says that the name is changed until another is typed or another tab is shown', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const change = async (to: string) => {
      type(field(screen, 'Nom affiché'), to);
      screen.querySelector<HTMLFormElement>('[data-display-name-form]')!.requestSubmit();
      await server.answer('/me/display-name', { ...ACCOUNT, display_name: to });
      await harness.fixture.whenStable();
      expect(text(screen, '[data-display-name-notice]')).toBe('Votre nom affiché est changé.');
    };

    await change('Ada');
    type(field(screen, 'Nom affiché'), '');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-display-name-notice]')).toBeNull();

    await change('Grace');
    click(screen, '[data-account-tab="linked"]');
    await harness.fixture.whenStable();
    click(screen, '[data-account-tab="account"]');
    await harness.fixture.whenStable();
    expect(field(screen, 'Nom affiché').value).toBe('Grace');
    expect(screen.querySelector('[data-display-name-notice]')).toBeNull();
  });

  it('says why a change of name was refused, and keeps what was typed', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const name = field(screen, 'Nom affiché');
    const form = screen.querySelector<HTMLFormElement>('[data-display-name-form]')!;
    // A Hangul filler: no space to the front, nothing to show to the API.
    type(name, '\u3164');
    await harness.fixture.whenStable();

    const refusals = [
      [
        422,
        'invalid_request',
        'Ce nom ne peut pas être gardé : il est vide, trop long, ou contient un caractère invisible.',
      ],
      [503, 'database_unavailable', 'La base de données ne répond pas. Réessayez dans un instant.'],
    ] as const;
    for (const [status, code, sentence] of refusals) {
      form.requestSubmit();
      await server.refuse('/me/display-name', status, code);
      await harness.fixture.whenStable();

      expect(text(screen, '[data-display-name-notice]')).toBe(sentence);
      expect(screen.querySelector('[data-display-name-notice]')?.getAttribute('role')).toBe(
        'alert',
      );
    }
    expect(name.value).toBe('\u3164');
    expect(text(screen, '[data-identity] [data-account-name]')).toBe('First');
  });

  it('sends no name missing, made of spaces or too long, and says which', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const name = field(screen, 'Nom affiché');
    const form = screen.querySelector<HTMLFormElement>('[data-display-name-form]')!;
    const said = () =>
      screen.querySelector(`#${name.getAttribute('aria-describedby')}`)?.textContent;

    type(name, '');
    form.requestSubmit();
    await harness.fixture.whenStable();
    expect(said()).toBe('Ce champ est à remplir.');

    type(name, '   ');
    form.requestSubmit();
    await harness.fixture.whenStable();
    expect(said()).toBe('Ce champ est à remplir.');

    type(name, 'a'.repeat(101));
    form.requestSubmit();
    await harness.fixture.whenStable();
    expect(said()).toBe('Cette valeur est trop longue.');
    server.http.expectNone('/api/v1/me/display-name');
  });

  it('changes the password with the current one, and keeps neither in the page', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const current = field(screen, 'Mot de passe actuel');
    const replacement = field(screen, 'Nouveau mot de passe');
    expect(current.getAttribute('autocomplete')).toBe('current-password');
    expect(replacement.getAttribute('autocomplete')).toBe('new-password');
    expect(
      screen.querySelector(`#${replacement.getAttribute('aria-describedby')}`)?.textContent,
    ).toBe('12 caractères au minimum.');

    type(current, 'correct horse battery');
    type(replacement, 'a new password, chosen since');
    await harness.fixture.whenStable();
    const form = screen.querySelector<HTMLFormElement>('[data-password-form]')!;
    form.requestSubmit();
    const sent = await server.request('/me/password');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({
      current_password: 'correct horse battery',
      new_password: 'a new password, chosen since',
    });
    // While it is on its way the button stays where it is, and a second submission asks nothing more.
    const button = screen.querySelector<HTMLButtonElement>('[data-password-change]')!;
    await vi.waitFor(() => expect(button.getAttribute('aria-disabled')).toBe('true'));
    expect(button.disabled).toBe(false);
    form.requestSubmit();
    sent.flush(null, { status: 204, statusText: '' });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-password-notice]')).toBe(
      'Votre mot de passe est changé, vos autres sessions sont fermées et vos jetons d’API révoqués.',
    );
    expect(screen.querySelector('[data-password-notice]')?.getAttribute('role')).toBe('status');
    expect(button.getAttribute('aria-disabled')).toBeNull();
    expect(current.value).toBe('');
    expect(replacement.value).toBe('');
    // Emptied, the fields are not marked as ones left empty, even once the focus leaves them.
    expect(current.getAttribute('aria-invalid')).toBeNull();
    replacement.dispatchEvent(new Event('blur'));
    current.dispatchEvent(new Event('blur'));
    await harness.fixture.whenStable();
    expect(current.getAttribute('aria-invalid')).toBeNull();
    expect(replacement.getAttribute('aria-invalid')).toBeNull();
    // Sent empty, they say again what they need.
    form.requestSubmit();
    await harness.fixture.whenStable();
    expect(current.getAttribute('aria-invalid')).toBe('true');
    expect(replacement.getAttribute('aria-invalid')).toBe('true');
    await vi.waitFor(() =>
      expect(TestBed.inject(QueryClient).getMutationCache().getAll()).toEqual([]),
    );
  });

  it('says why a change of password was refused, and keeps what was typed', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const current = field(screen, 'Mot de passe actuel');
    const form = screen.querySelector<HTMLFormElement>('[data-password-form]')!;
    type(current, 'not the password');
    type(field(screen, 'Nouveau mot de passe'), 'a new password, chosen since');
    await harness.fixture.whenStable();

    const refusals = [
      [
        401,
        'invalid_credentials',
        'Mot de passe actuel incorrect, ou compte verrouillé pour un moment.',
      ],
      [
        409,
        'no_password',
        'Ce compte n’a pas de mot de passe : il se connecte par un fournisseur de connexion.',
      ],
      [422, 'weak_password', 'Ce mot de passe est trop court.'],
    ] as const;
    for (const [status, code, sentence] of refusals) {
      form.requestSubmit();
      await server.refuse('/me/password', status, code);
      await harness.fixture.whenStable();

      expect(text(screen, '[data-password-notice]')).toBe(sentence);
      expect(screen.querySelector('[data-password-notice]')?.getAttribute('role')).toBe('alert');
    }

    // A wrong password is no ended session: the visitor stays, with what was typed to correct.
    expect(text(screen, 'h1')).toBe('Mon compte');
    expect(current.value).toBe('not the password');
    await vi.waitFor(() =>
      expect(TestBed.inject(QueryClient).getMutationCache().getAll()).toEqual([]),
    );
  });

  it('sends no password missing or shorter than the instance asks, and says which', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const current = field(screen, 'Mot de passe actuel');
    const replacement = field(screen, 'Nouveau mot de passe');
    const form = screen.querySelector<HTMLFormElement>('[data-password-form]')!;

    type(replacement, 'short');
    form.requestSubmit();
    await harness.fixture.whenStable();

    server.http.expectNone('/api/v1/me/password');
    expect(current.getAttribute('aria-invalid')).toBe('true');
    expect(screen.querySelector(`#${current.getAttribute('aria-describedby')}`)?.textContent).toBe(
      'Ce champ est à remplir.',
    );
    expect(
      screen.querySelector(`#${replacement.getAttribute('aria-describedby')}`)?.textContent,
    ).toBe('Il faut 12 caractères au minimum.');
    expect(screen.querySelector('[data-password-notice]')).toBeNull();
  });

  it('shows the password form once the shortest password is known, and says why it is not', async () => {
    const { harness, server, arrived } = await start('/account');
    await server.answer('/me', ACCOUNT);
    await server.home([linkedAccount()]);
    await arrived;
    await server.shares();
    await server.answer(INVITATIONS, []);
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    const screen = harness.fixture.nativeElement as HTMLElement;

    // The screen is not stable while /config is open: what is drawn meanwhile is waited for.
    await vi.waitFor(() => expect(screen.querySelector('[data-sessions]')).not.toBeNull());
    expect(screen.querySelector('[data-password-form]')).toBeNull();
    expect(screen.textContent).not.toContain('0 caractères');

    await server.refuse('/config', 503, 'database_unavailable');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-password-form]')).toBeNull();
    expect(text(screen, '[data-password-section] [role="alert"]')).toContain(
      'La base de données ne répond pas',
    );

    click(screen, '[data-password-section] [data-retry]');
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();
    const replacement = field(screen, 'Nouveau mot de passe');
    expect(
      screen.querySelector(`#${replacement.getAttribute('aria-describedby')}`)?.textContent,
    ).toBe('12 caractères au minimum.');
  });

  it('offers no password to change to an account that signs in through a provider only', async () => {
    const { harness, server, arrived } = await start('/account');
    await server.answer('/me', { ...ACCOUNT, is_admin: false, has_password: false });
    await arrived;
    await server.home([]);
    await server.shares();
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();

    const screen = harness.fixture.nativeElement as HTMLElement;
    expect(screen.querySelector('[data-sessions]')).not.toBeNull();
    expect(screen.querySelector('[data-password-section]')).toBeNull();
    server.http.expectNone('/api/v1/config');
  });

  it('offers the password to change to an account that has one', async () => {
    const { screen } = await open([]);

    expect(text(screen, '[data-password-section] h2')).toBe('Mot de passe');
    expect(screen.querySelector('[data-password-form]')).not.toBeNull();
  });

  it('counts the days in the time zone applied, and says why one was refused', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const list = screen.querySelector<HTMLSelectElement>('[data-time-zone-list]')!;
    const choose = async (zone: string) => {
      list.value = zone;
      list.dispatchEvent(new Event('change'));
      await harness.fixture.whenStable();
    };
    expect(list.value).toBe('Europe/Paris');
    // UTC is offered first, whether this browser lists it or not.
    expect(list.options[0]!.value).toBe('UTC');
    // Nothing to apply while the list shows the account's zone.
    expect(screen.querySelector('[data-time-zone-apply]')).toBeNull();

    // Walking the list asks nothing: each zone would count every day again.
    await choose('Europe/Podgorica');
    await choose('Asia/Tokyo');
    server.http.expectNone('/api/v1/library/time-zone');
    expect(text(screen, '[data-time-zone-apply]')).toBe('Compter dans ce fuseau');
    // Back on the account's zone, there is nothing to apply again.
    await choose('Europe/Paris');
    expect(screen.querySelector('[data-time-zone-apply]')).toBeNull();

    await choose('Asia/Tokyo');
    click(screen, '[data-time-zone-apply]');
    const sent = await server.request('/library/time-zone');
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ time_zone: 'Asia/Tokyo' });
    await vi.waitFor(() => expect(list.getAttribute('aria-busy')).toBe('true'));
    // The button waits rather than leaves, and the focus is on the list already.
    expect(screen.querySelector('[data-time-zone-apply]')!.getAttribute('aria-disabled')).toBe(
      'true',
    );
    expect(document.activeElement).toBe(list);
    // Another choice while it is on its way is not taken: the list keeps the zone on its way.
    // (Not waited for: the app is not stable until the answer comes.)
    list.value = 'America/New_York';
    list.dispatchEvent(new Event('change'));
    expect(list.value).toBe('Asia/Tokyo');
    sent.flush({ time_zone: 'Asia/Tokyo' });
    // A new zone makes every day of the library stale: the games played last are read again.
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();
    expect(list.value).toBe('Asia/Tokyo');
    expect(screen.querySelector('[data-time-zone-apply]')).toBeNull();
    expect(document.activeElement).toBe(list);

    await choose('Europe/Paris');
    click(screen, '[data-time-zone-apply]');
    await server.refuse('/library/time-zone', 400, 'unknown_time_zone');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-time-zone-failure]')).toBe(
      'Cette instance ne connaît pas ce fuseau horaire.',
    );
    // The list shows the zone the account still has.
    expect(list.value).toBe('Asia/Tokyo');
    expect(screen.querySelector('[data-time-zone-apply]')).toBeNull();

    // Applied after a refusal, the zone chosen stays shown while it is on its way.
    await choose('Asia/Seoul');
    click(screen, '[data-time-zone-apply]');
    const again = await server.request('/library/time-zone');
    await vi.waitFor(() => expect(list.getAttribute('aria-busy')).toBe('true'));
    expect(list.value).toBe('Asia/Seoul');
    expect(screen.querySelector('[data-time-zone-apply]')!.getAttribute('aria-disabled')).toBe(
      'true',
    );
    again.flush({ time_zone: 'Asia/Seoul' });
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();
    expect(list.value).toBe('Asia/Seoul');
    expect(screen.querySelector('[data-time-zone-failure]')).toBeNull();
  });

  it('takes a time zone chosen back without asking anything', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);
    const list = screen.querySelector<HTMLSelectElement>('[data-time-zone-list]')!;
    list.value = 'Asia/Tokyo';
    list.dispatchEvent(new Event('change'));
    await harness.fixture.whenStable();
    expect(text(screen, '[data-time-zone-cancel]')).toBe('Annuler');

    click(screen, '[data-time-zone-cancel]');
    await harness.fixture.whenStable();
    server.http.expectNone('/api/v1/library/time-zone');
    expect(list.value).toBe('Europe/Paris');
    expect(screen.querySelector('[data-time-zone-apply]')).toBeNull();
    expect(screen.querySelector('[data-time-zone-cancel]')).toBeNull();
    // The buttons left: the focus is on the list, not dropped to the page.
    expect(document.activeElement).toBe(list);
  });

  it('says the time zone could not be read, and reads it again on a retry', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);

    void TestBed.inject(QueryClient).resetQueries({ queryKey: timeZoneKeys.zone });
    await server.refuse('/library/time-zone', 503, 'database_unavailable');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-time-zone-list]')).toBeNull();

    click(screen, '[data-time-zone-section] [data-retry]');
    await server.answer('/library/time-zone', { time_zone: null });
    await harness.fixture.whenStable();
    expect(screen.querySelector<HTMLSelectElement>('[data-time-zone-list]')!.value).toBe('');
  });

  it('says why signing out elsewhere was refused', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);

    click(screen, '[data-sign-out-elsewhere]');
    await server.refuse('/me/other-sessions', 503, 'database_unavailable');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-sessions-failure]')).toBe(
      'La base de données ne répond pas. Réessayez dans un instant.',
    );
    expect(screen.querySelector('[data-sessions-closed]')).toBeNull();
  });

  it('names the other members as the language lists names', async () => {
    const { harness, server, arrived } = await start('/account/sharing');
    await server.answer('/me', ACCOUNT);
    await server.home([linkedAccount()]);
    await arrived;
    await server.shares({
      ...NOTHING_SHARED,
      group: { ...NOTHING_SHARED.group, members: ['Sam', 'Léa', 'Max'] },
    });
    await server.answer('/config', SIGN_IN_OPTIONS);
    await server.answer(INVITATIONS, []);
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();

    const screen = harness.fixture.nativeElement as HTMLElement;
    expect(text(screen, '[data-sharing-members]')).toBe('Aujourd’hui : Sam, Léa et Max.');
  });

  it('says that what the instance offers is on its way, then that it could not be told, and asks again', async () => {
    const { harness, server, arrived, screen } = await start('/account/instance');
    await server.answer('/me', ACCOUNT);
    await server.home([]);
    await arrived;
    await server.shares();
    await server.answer(INVITATIONS, []);
    await server.answer(LAST_PLAYED, NONE_PLAYED);

    // The screen is not stable while /config is open: what is drawn meanwhile is waited for.
    await vi.waitFor(() =>
      expect(text(screen, '[data-instance] [role="status"]')).toBe('Chargement…'),
    );
    expect(text(screen, '[data-instance] h2')).toBe('Cette instance');

    await server.refuse('/config', 502, 'http_error');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-instance] h2')).toBe('Cette instance');
    expect(screen.querySelector('[data-instance] [role="alert"]')).not.toBeNull();
    // An invitation needs nothing of what could not be told.
    expect(screen.querySelector('[data-invitation-make]')).not.toBeNull();

    click(screen, '[data-instance] [data-retry]');
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-instance] [data-registration]')).not.toBeNull();
    expect(screen.querySelector('[data-instance] [role="alert"]')).toBeNull();
  });

  it('says nothing of the instance to an account that is not its administrator', async () => {
    // Even at the address of the instance's tab: the account's first tab is shown instead.
    const { harness, server, arrived } = await start('/account/instance');
    await server.answer('/me', { ...ACCOUNT, is_admin: false });
    await arrived;
    await server.home([]);
    await server.shares();
    // An account with a password asks what the instance offers: the shortest password it takes.
    await server.answer('/config', SIGN_IN_OPTIONS);
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();

    const screen = harness.fixture.nativeElement as HTMLElement;
    expect(TestBed.inject(Location).path()).toBe('/account');
    expect(screen.querySelector('[data-instance]')).toBeNull();
    expect(screen.querySelector('[data-account-tab="instance"]')).toBeNull();
    expect(screen.querySelectorAll('[data-account-tab]').length).toBe(4);
  });

  it('says that the accounts could not be told, and asks again on request', async () => {
    const { harness, server, arrived } = await start('/account/linked');
    await server.answer('/me', ACCOUNT);
    await server.refuse('/linked-accounts', 503, 'database_unavailable');
    await arrived;
    await server.shares();
    await server.answer('/config', SIGN_IN_OPTIONS);
    await server.answer(INVITATIONS, []);
    await server.answer(LAST_PLAYED, NONE_PLAYED);
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    expect(text(screen, '[role="alert"]')).toContain('La base de données ne répond pas');

    click(screen, '[data-retry]');
    await server.home([linkedAccount()]);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-linked-account]')).not.toBeNull();
  });
});

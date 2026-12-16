import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { AccountQueries } from '@respawn/data';
import { QueryClient } from '@tanstack/angular-query';
import { ACCOUNT, SIGN_IN_OPTIONS, field, start, text, type } from '@app/testing/app-testing';
import { Leave } from '@app/session/leave';
import './invitation';

const CHECK = '/invitations/check';
const SSO = { ...SIGN_IN_OPTIONS, oidc_providers: [{ name: 'sso', label: 'SSO' }] };
const KEPT = 'respawn.invitation';

describe('Invitation', () => {
  afterEach(() => sessionStorage.clear());

  /** Opens an invitation's link with nobody signed in in this browser. */
  async function open(address = '/invitation#a-token', options = SIGN_IN_OPTIONS) {
    const { harness, server, arrived } = await start(address);
    await server.refuse('/me', 401, 'not_signed_in');
    await arrived;
    await server.answer('/config', options);
    return { harness, server, screen: harness.fixture.nativeElement as HTMLElement };
  }

  it('checks the token in a body, then creates the account with it and opens the app', async () => {
    const { harness, server, screen } = await open();
    const checked = await server.request(CHECK);
    expect(checked.request.body).toEqual({ token: 'a-token' });
    checked.flush({ expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();

    expect(text(screen, 'h1')).toBe('Créer votre compte');
    expect(text(screen, '[data-invitation-valid]')).toContain('une seule fois');

    type(field(screen, 'Nom affiché'), 'Sam');
    type(field(screen, 'E-mail'), 'sam@example.org');
    type(field(screen, 'Mot de passe'), 'correct horse battery');
    await harness.fixture.whenStable();
    screen.querySelector('form')!.requestSubmit();
    const sent = await server.request('/auth/register');
    expect(sent.request.body).toEqual({
      display_name: 'Sam',
      email: 'sam@example.org',
      password: 'correct horse battery',
      invitation: 'a-token',
    });
    sent.flush(
      { ...ACCOUNT, is_admin: false, display_name: 'Sam' },
      { status: 201, statusText: '' },
    );

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    await server.home();
    await server.shares();
    await harness.fixture.whenStable();
  });

  it('says why an invitation lets nobody in, and shows no form', async () => {
    const { harness, server, screen } = await open();
    await server.refuse(CHECK, 409, 'invitation_used');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-invitation-dead]')).toBe('Cette invitation a déjà servi.');
    expect(screen.querySelector('form')).toBeNull();
  });

  it('says that a link with no token holds no invitation, and asks nothing of it', async () => {
    const { harness, server, screen } = await open('/invitation');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-invitation-dead]')).toBe(
      'Cette invitation n’existe pas, ou elle a été retirée.',
    );
    server.http.expectNone(`/api/v1${CHECK}`);
  });

  it('holds the invitation in a body, then leaves for a provider, never with it in the address', async () => {
    const { harness, server, screen } = await open('/invitation#a-token', SSO);
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    const leave = vi.spyOn(TestBed.inject(Leave), 'to').mockImplementation(() => undefined);

    const provider = screen.querySelector<HTMLAnchorElement>('a[href*="/auth/oidc/"]')!;
    expect(provider.getAttribute('href')).toBe('/api/v1/auth/oidc/sso?return_to=%2Finvitation');
    provider.click();
    const held = await server.request('/invitations/hold');
    expect(held.request.body).toEqual({ token: 'a-token' });
    // Until the answer, a second press waits.
    await vi.waitFor(() => expect(provider.getAttribute('aria-disabled')).toBe('true'));
    expect(leave).not.toHaveBeenCalled();
    held.flush(null, { status: 204, statusText: '' });

    await vi.waitFor(() =>
      expect(leave).toHaveBeenCalledWith('/api/v1/auth/oidc/sso?return_to=%2Finvitation'),
    );
    // The tab keeps the token to come back to it.
    expect(sessionStorage.getItem(KEPT)).toBe('a-token');
  });

  it('a middle press holds the invitation first too', async () => {
    const { harness, server, screen } = await open('/invitation#a-token', SSO);
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    const leave = vi.spyOn(TestBed.inject(Leave), 'to').mockImplementation(() => undefined);

    const press = new MouseEvent('auxclick', { button: 1, bubbles: true, cancelable: true });
    screen.querySelector('a[href*="/auth/oidc/"]')!.dispatchEvent(press);
    expect(press.defaultPrevented).toBe(true);
    const held = await server.request('/invitations/hold');
    held.flush(null, { status: 204, statusText: '' });
    await vi.waitFor(() => expect(leave).toHaveBeenCalled());
  });

  it('back from a provider that refused, stays on the invitation and says why', async () => {
    sessionStorage.setItem(KEPT, 'a-token');
    const { harness, server, screen } = await open('/invitation?provider_sign_in=denied', SSO);
    const checked = await server.request(CHECK);
    expect(checked.request.body).toEqual({ token: 'a-token' });
    checked.flush({ expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-invitation-refused]')).toBe(
      'Le fournisseur ne vous a pas laissé entrer.',
    );
    expect(screen.querySelector('a[href*="/auth/oidc/"]')).not.toBeNull();
    // The link again, the outcome said once, and nothing kept.
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/invitation#a-token'));
    expect(sessionStorage.getItem(KEPT)).toBeNull();

    // A new press holds the invitation again: the API let go of the first.
    vi.spyOn(TestBed.inject(Leave), 'to').mockImplementation(() => undefined);
    screen.querySelector<HTMLAnchorElement>('a[href*="/auth/oidc/"]')!.click();
    const held = await server.request('/invitations/hold');
    expect(held.request.body).toEqual({ token: 'a-token' });
    held.flush(null, { status: 204, statusText: '' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-refused]')).toBeNull();
  });

  it('back from a provider that says the invitation was used, says so and shows no form', async () => {
    sessionStorage.setItem(KEPT, 'a-token');
    const { harness, server, screen } = await open(
      '/invitation?provider_sign_in=invitation_used',
      SSO,
    );
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-invitation-dead]')).toBe('Cette invitation a déjà servi.');
    expect(screen.querySelector('a[href*="/auth/oidc/"]')).toBeNull();
  });

  it('back from a provider with a session, opens the app', async () => {
    sessionStorage.setItem(KEPT, 'a-token');
    const { harness, server, arrived } = await start('/invitation');
    await server.answer('/me', { ...ACCOUNT, is_admin: false });
    await arrived;
    const screen = harness.fixture.nativeElement as HTMLElement;
    expect(screen.querySelector('[data-invitation-signed-in]')).toBeNull();

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    expect(sessionStorage.getItem(KEPT)).toBeNull();
    await server.home();
    await server.shares();
    await harness.fixture.whenStable();
  });

  it('back from a provider, opens the app once a session comes later', async () => {
    // Refused at the provider, then signed in from another tab: the screen hears of it later.
    sessionStorage.setItem(KEPT, 'a-token');
    const { harness, server, screen } = await open('/invitation?provider_sign_in=denied', SSO);
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-valid]')).not.toBeNull();

    void TestBed.inject(QueryClient).refetchQueries({
      queryKey: TestBed.inject(AccountQueries).me().queryKey,
    });
    await server.answer('/me', { ...ACCOUNT, is_admin: false });
    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    await server.home();
    await server.shares();
    await harness.fixture.whenStable();
  });

  it('back from a provider with a session but no token kept, opens the app', async () => {
    // The link was opened in a tab that could not keep it: the session is still the newcomer's.
    const { harness, server, arrived } = await start('/invitation');
    await server.answer('/me', { ...ACCOUNT, is_admin: false });
    await arrived;
    const screen = harness.fixture.nativeElement as HTMLElement;
    expect(screen.querySelector('[data-invitation-signed-in]')).toBeNull();

    await vi.waitFor(() => expect(TestBed.inject(Router).url).toBe('/'));
    await server.home();
    await server.shares();
    await harness.fixture.whenStable();
  });

  it('what a provider said of one link is not said of the next one opened in the tab', async () => {
    sessionStorage.setItem(KEPT, 'a-token');
    const { harness, server, screen } = await open(
      '/invitation?provider_sign_in=invitation_used',
      SSO,
    );
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-dead]')).not.toBeNull();

    void TestBed.inject(Router).navigateByUrl('/invitation#another-token');
    const checked = await server.request(CHECK);
    expect(checked.request.body).toEqual({ token: 'another-token' });
    checked.flush({ expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-dead]')).toBeNull();
    expect(screen.querySelector('[data-invitation-refused]')).toBeNull();
    expect(screen.querySelector('[data-invitation-valid]')).not.toBeNull();
  });

  it('back from a provider with no token kept, says what the provider answered and to open the link again', async () => {
    // A sign-in opened in another tab: nothing was held, and that tab kept no token.
    const { harness, server, screen } = await open(
      '/invitation?provider_sign_in=registration_closed',
      SSO,
    );
    await harness.fixture.whenStable();

    expect(text(screen, '[data-invitation-dead]')).toBe(
      'Cette identité n’a pas de compte ici, et les inscriptions sont fermées sur cette instance.',
    );
    expect(text(screen, '[data-invitation-advice]')).toBe(
      'Ouvrez à nouveau le lien de l’invitation pour l’utiliser.',
    );
    server.http.expectNone(`/api/v1${CHECK}`);
  });

  it('a token kept for a sign-in given up is no return on a link opened later', async () => {
    sessionStorage.setItem(KEPT, 'an-older-token');
    const { harness, server, arrived } = await start('/invitation#a-token');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    // Signed in: the invitation is for someone else, and the app is not opened in its place.
    expect(screen.querySelector('[data-invitation-signed-in]')).not.toBeNull();
    expect(TestBed.inject(Router).url).toBe('/invitation#a-token');
    expect(sessionStorage.getItem(KEPT)).toBeNull();
  });

  it('an invitation used while the form was filled says so, and the form leaves', async () => {
    const { harness, server, screen } = await open();
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();

    type(field(screen, 'Nom affiché'), 'Sam');
    type(field(screen, 'E-mail'), 'sam@example.org');
    type(field(screen, 'Mot de passe'), 'correct horse battery');
    await harness.fixture.whenStable();
    screen.querySelector('form')!.requestSubmit();
    await server.refuse('/auth/register', 409, 'invitation_used');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-invitation-dead]')).toBe('Cette invitation a déjà servi.');
    expect(screen.querySelector('form')).toBeNull();
  });

  // Both are asked again when the tab is shown again, say back from a password manager.
  it.each(['/me', '/config'])(
    'keeps the form and what was typed when %s cannot be read again',
    async (path) => {
      const { harness, server, screen } = await open();
      await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
      await harness.fixture.whenStable();
      type(field(screen, 'Nom affiché'), 'Sam');

      const accounts = TestBed.inject(AccountQueries);
      const { queryKey } = path === '/me' ? accounts.me() : accounts.signInOptions();
      const read = TestBed.inject(QueryClient).refetchQueries({ queryKey });
      await server.refuse(path, 502, 'http_error');
      await read;
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-retry]')).toBeNull();
      expect(field(screen, 'Nom affiché').value).toBe('Sam');
    },
  );

  it('says that it cannot tell what the instance offers, and asks again', async () => {
    const { harness, server, arrived, screen } = await start('/invitation#a-token');
    await server.refuse('/me', 401, 'not_signed_in');
    await arrived;
    await server.refuse('/config', 502, 'http_error');
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('form')).toBeNull();

    screen.querySelector<HTMLButtonElement>('[data-retry]')!.click();
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();
    expect(screen.querySelector('form')).not.toBeNull();
  });

  it('says that it cannot tell who is there when the API does not answer, and asks again', async () => {
    const { harness, server, arrived } = await start('/invitation#a-token');
    await server.refuse('/me', 500, 'http_error');
    await arrived;
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    expect(screen.querySelector('[data-retry]')).not.toBeNull();
    server.http.expectNone(`/api/v1${CHECK}`);

    screen.querySelector<HTMLButtonElement>('[data-retry]')!.click();
    await server.refuse('/me', 401, 'not_signed_in');
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-valid]')).not.toBeNull();
  });

  it('reads the token again when another link is opened in the same tab', async () => {
    const { harness, server, screen } = await open();
    await server.refuse(CHECK, 409, 'invitation_used');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-dead]')).not.toBeNull();

    // Only what follows the # changes: the screen stays, and checks the new token.
    void TestBed.inject(Router).navigateByUrl('/invitation#another-token');
    const checked = await server.request(CHECK);
    expect(checked.request.body).toEqual({ token: 'another-token' });
    checked.flush({ expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-invitation-dead]')).toBeNull();
    expect(screen.querySelector('[data-invitation-valid]')).not.toBeNull();

    // And a link with none says so, asking nothing.
    await TestBed.inject(Router).navigateByUrl('/invitation');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-invitation-dead]')).toBe(
      'Cette invitation n’existe pas, ou elle a été retirée.',
    );
    server.http.expectNone(`/api/v1${CHECK}`);
  });

  it('tells a browser already signed in that the invitation is for someone else', async () => {
    const { harness, server, arrived } = await start('/invitation#a-token');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    expect(text(screen, '[data-invitation-signed-in]')).toContain('First');
    server.http.expectNone(`/api/v1${CHECK}`);
  });
});

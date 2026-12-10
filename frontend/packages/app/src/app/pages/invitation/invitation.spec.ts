import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { ACCOUNT, SIGN_IN_OPTIONS, field, start, text, type } from '@app/testing/app-testing';
import { Leave } from '@app/session/leave';
import './invitation';

const CHECK = '/invitations/check';

describe('Invitation', () => {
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
    const { harness, server, screen } = await open('/invitation#a-token', {
      ...SIGN_IN_OPTIONS,
      oidc_providers: [{ name: 'sso', label: 'SSO' }],
    });
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();
    const leave = vi.spyOn(TestBed.inject(Leave), 'to').mockImplementation(() => undefined);

    const provider = screen.querySelector<HTMLAnchorElement>('a[href*="/auth/oidc/"]')!;
    expect(provider.getAttribute('href')).toBe('/api/v1/auth/oidc/sso?return_to=%2Fsign-in');
    provider.click();
    const held = await server.request('/invitations/hold');
    expect(held.request.body).toEqual({ token: 'a-token' });
    // Until the answer, a second press waits.
    await vi.waitFor(() => expect(provider.getAttribute('aria-disabled')).toBe('true'));
    expect(leave).not.toHaveBeenCalled();
    held.flush(null, { status: 204, statusText: '' });

    await vi.waitFor(() =>
      expect(leave).toHaveBeenCalledWith('/api/v1/auth/oidc/sso?return_to=%2Fsign-in'),
    );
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

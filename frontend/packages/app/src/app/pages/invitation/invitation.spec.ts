import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { ACCOUNT, SIGN_IN_OPTIONS, field, start, text, type } from '@app/testing/app-testing';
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

  it('carries the invitation to a provider, which comes back to the sign-in', async () => {
    const { harness, server, screen } = await open('/invitation#a-token', {
      ...SIGN_IN_OPTIONS,
      oidc_providers: [{ name: 'sso', label: 'SSO' }],
    });
    await server.answer(CHECK, { expires_at: '2026-12-16T10:00:00Z' });
    await harness.fixture.whenStable();

    expect(screen.querySelector('a[href*="/auth/oidc/"]')?.getAttribute('href')).toBe(
      '/api/v1/auth/oidc/sso?return_to=%2Fsign-in&invitation=a-token',
    );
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

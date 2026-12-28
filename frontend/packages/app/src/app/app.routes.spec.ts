import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { Api, accountKeys } from '@respawn/data';
import { QueryClient } from '@tanstack/angular-query';
import { LanguageSetting } from '@app/i18n/language';
import {
  ACCOUNT,
  LIBRARY_FIRST_PAGE,
  SIGN_IN_OPTIONS,
  api,
  button,
  visit,
} from '@app/testing/app-testing';
// The screens are chunks the router fetches when first shown. Here the first fetch of one is
// slow enough to outlast a test, so they are loaded up front: a navigation then finds them.
import './layout/shell';
import './pages/foundations/foundations';
import './pages/home/home';
import './pages/not-found/not-found';
import './pages/sign-in/sign-in';

type Server = ReturnType<typeof api>;

/** The screens as an address reaches them: the guards, the frame and the screen together. */
describe('routes', () => {
  /** Signed in, with no store account linked: the home asks which ones are as it opens. */
  const signedIn = async (server: Server) => {
    await server.answer('/me', ACCOUNT);
    await server.home();
    await server.shares();
  };
  const title = (screen: HTMLElement) => screen.querySelector('h1')?.textContent.trim();

  beforeEach(() => localStorage.clear());
  afterEach(() => {
    // What a test set on the root stays off the specs that follow, whether it passed or not.
    document.documentElement.removeAttribute('data-theme');
    document.documentElement.removeAttribute('data-character');
    api().http.verify();
  });

  it('sends a visitor without a session to the sign-in', async () => {
    const { router, screen } = await visit('/', async (server) => {
      await server.refuse('/me', 401, 'not_signed_in');
      await server.answer('/config', SIGN_IN_OPTIONS);
    });

    expect(router.url).toBe('/sign-in');
    expect(title(screen)).toBe('Connexion');
  });

  it('sends a signed-in visitor away from the sign-in', async () => {
    const { router, screen } = await visit('/sign-in', signedIn);

    expect(router.url).toBe('/');
    expect(title(screen)).toBe('Aucun compte de jeu lié');
  });

  it('sends to the sign-in a visitor the API cannot identify, where the reason is said', async () => {
    const { router, screen } = await visit('/', async (server) => {
      // Asked once: the sign-in does not make the visitor wait a second time for the same
      // failure. `verify` below fails on a request nobody answered.
      await server.refuse('/me', 503, 'database_unavailable');
      await server.refuse('/config', 503, 'database_unavailable');
    });

    expect(router.url).toBe('/sign-in');
    expect(screen.querySelector('[role="alert"]')?.textContent).toContain(
      'La base de données ne répond pas.',
    );
  });

  // Reached by its own address, the sign-in still asks who is there: nobody asked on the way.
  it('asks who is there when the sign-in is opened by its address', async () => {
    const { router, screen } = await visit('/sign-in', async (server) => {
      await server.refuse('/me', 503, 'database_unavailable');
      await server.answer('/config', SIGN_IN_OPTIONS);
    });

    expect(router.url).toBe('/sign-in');
    expect(screen.querySelector('form')).toBeNull();
    expect(screen.querySelector('[role="alert"]')?.textContent).toContain(
      'La base de données ne répond pas.',
    );
  });

  it('lets back in, on a new try, a visitor whose session the API could not read', async () => {
    const { harness, server, router, screen } = await visit('/', async (server) => {
      await server.refuse('/me', 503, 'database_unavailable');
      // The instance says what it offers, but still not who is there: no form is shown.
      await server.answer('/config', SIGN_IN_OPTIONS);
    });
    expect(screen.querySelector('form')).toBeNull();
    expect(screen.querySelector('[role="alert"]')?.textContent).toContain(
      'La base de données ne répond pas.',
    );

    button(screen, 'Réessayer').click();
    // One try at a time: until the answer, neither the button nor a form, only the wait.
    const asked = await server.request('/me');
    await vi.waitFor(() =>
      expect(screen.querySelector('[role="status"]')?.textContent).toContain('Chargement'),
    );
    expect(() => button(screen, 'Réessayer')).toThrow();
    expect(screen.querySelector('form')).toBeNull();
    asked.flush(ACCOUNT);
    await server.home();
    await server.shares();
    await harness.fixture.whenStable();

    await vi.waitFor(() => expect(router.url).toBe('/'));
    await vi.waitFor(() => expect(title(screen)).toBe('Aucun compte de jeu lié'));
  });

  it('leads to the sign-in as soon as the API says the session ended', async () => {
    const { harness, server, router, screen } = await visit('/', signedIn);

    // Any request of a screen, refused for want of a session.
    const read = TestBed.inject(QueryClient)
      .fetchQuery({ queryKey: ['library'], queryFn: () => TestBed.inject(Api).get('/library') })
      .catch(() => undefined);
    await server.refuse('/library', 401, 'not_signed_in');
    await read;
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();

    await vi.waitFor(() => expect(router.url).toBe('/sign-in'));
    await vi.waitFor(() => expect(title(screen)).toBe('Connexion'));
  });

  // The account is asked again when the window comes back in front, and that can fail for a
  // moment (no network): a failure is not the API saying the session ended.
  it('keeps a signed-in visitor in when asking again who they are fails', async () => {
    const { harness, server, router, screen } = await visit('/', signedIn);

    const asked = TestBed.inject(QueryClient).refetchQueries({ queryKey: accountKeys.me });
    await server.refuse('/me', 503, 'database_unavailable');
    await asked;

    // A guard runs again, and asks the API nothing: the account it knows is still the answer.
    await harness.navigateByUrl('/sign-in');
    expect(router.url).toBe('/');
    expect(title(screen)).toBe('Aucun compte de jeu lié');
  });

  it('says who is signed in', async () => {
    const { screen } = await visit('/', signedIn);

    expect(title(screen)).toBe('Aucun compte de jeu lié');
    expect(screen.querySelector('[data-account-email]')?.textContent).toBe('first@example.org');
    expect(screen.querySelector('[data-account-role]')?.textContent).toBe('Administrateur');
  });

  it('signs out from the account menu, back to the sign-in', async () => {
    const { harness, server, router, screen } = await visit('/', signedIn);

    screen.querySelector<HTMLButtonElement>('button[aria-label="Compte et réglages"]')!.click();
    // The menu asks for the providers, and which ones the account is linked to.
    await server.answer('/credits', { credits: [] });
    await server.answer('/me/providers', []);
    await harness.fixture.whenStable();
    button(screen, 'Se déconnecter').click();
    await server.answer('/auth/logout', null, 204);
    await server.answer('/config', SIGN_IN_OPTIONS);
    await harness.fixture.whenStable();

    expect(router.url).toBe('/sign-in');
    expect(title(screen)).toBe('Connexion');

    // Nobody is signed in any more: going back in asks the API nothing, and is refused.
    await harness.navigateByUrl('/');
    expect(router.url).toBe('/sign-in');
  });

  it('says that the sign-out failed, and stays signed in', async () => {
    const { harness, server, router, screen } = await visit('/', signedIn);

    screen.querySelector<HTMLButtonElement>('button[aria-label="Compte et réglages"]')!.click();
    await server.answer('/credits', { credits: [] });
    await server.answer('/me/providers', []);
    await harness.fixture.whenStable();
    const signOut = button(screen, 'Se déconnecter');
    signOut.focus();
    signOut.click();
    const sent = await server.request('/auth/logout');
    // While it is on its way the button keeps the focus, and a second press asks nothing more.
    await vi.waitFor(() => expect(signOut.getAttribute('aria-disabled')).toBe('true'));
    expect(signOut.disabled).toBe(false);
    signOut.click();
    sent.flush(
      { error: { code: 'database_unavailable', message: '' } },
      { status: 503, statusText: '' },
    );
    await harness.fixture.whenStable();
    server.http.expectNone('/api/v1/auth/logout');
    expect(signOut.getAttribute('aria-disabled')).toBeNull();
    expect(document.activeElement).toBe(signOut);

    expect(router.url).toBe('/');
    expect(screen.querySelector('[role="alert"]')?.textContent).toContain(
      'La base de données ne répond pas.',
    );
    expect(title(screen)).toBe('Aucun compte de jeu lié');

    // It speaks of the screen it was asked on: the next one starts clear.
    await harness.navigateByUrl('/?tab=all');
    await harness.fixture.whenStable();
    expect(screen.querySelector('[role="alert"]')).toBeNull();
  });

  it('says in the menu what it could not read, and asks for it again', async () => {
    const { harness, server, screen } = await visit('/', signedIn);

    screen.querySelector<HTMLButtonElement>('button[aria-label="Compte et réglages"]')!.click();
    await server.answer('/credits', { credits: [] });
    await server.refuse('/me/providers', 503, 'database_unavailable');
    await harness.fixture.whenStable();
    // Not an instance without providers: a refusal, said as such.
    const said = screen.querySelector('[data-menu-unreadable] p')?.textContent;
    expect(said?.replace(/\s+/g, ' ').trim()).toBe(
      'Une partie de ce menu n’a pas pu être lue. La base de données ne répond pas. Réessayez dans un instant.',
    );

    screen.querySelector<HTMLButtonElement>('[data-menu-retry]')!.click();
    // Only what was refused is asked again.
    await server.answer('/me/providers', [{ name: 'sso', label: 'Mon SSO', linked: true }]);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-menu-unreadable]')).toBeNull();
    expect(screen.querySelector('[data-linked-provider="sso"]')).not.toBeNull();
  });

  it('keeps the settings of the menu in the browser, and on the account', async () => {
    const { harness, screen, server } = await visit('/', signedIn);
    const root = document.documentElement;
    // Each pick is saved on the account too (its own spec says how): answered as the API would.
    const saved = async () => {
      const sent = await server.request('/me/settings');
      sent.flush({ ...ACCOUNT, settings: sent.request.body as object });
    };

    screen.querySelector<HTMLButtonElement>('[data-theme-choice="light"]')!.click();
    await saved();
    screen.querySelector<HTMLButtonElement>('[data-character-choice="plain"]')!.click();
    await saved();
    await harness.fixture.whenStable();

    expect(root.getAttribute('data-theme')).toBe('light');
    expect(root.getAttribute('data-character')).toBe('plain');
    expect(localStorage.getItem('respawn.theme')).toBe('light');
    expect(localStorage.getItem('respawn.character')).toBe('plain');

    screen.querySelector<HTMLButtonElement>('[data-language-choice="en"]')!.click();
    await saved();
    await vi.waitFor(() => expect(title(screen)).toBe('No game account linked'));
    expect(localStorage.getItem('respawn.language')).toBe('en');
  });

  it('says in the menu that a language could not be loaded, until a pick works', async () => {
    const { harness, screen, server } = await visit('/', signedIn);
    const warning = () => screen.querySelector('[data-language-unavailable]');
    // The file of the language cannot be fetched: offline, or a tab older than what is served.
    const use = vi.spyOn(TestBed.inject(LanguageSetting), 'use');
    use.mockResolvedValueOnce('unavailable');

    screen.querySelector<HTMLButtonElement>('[data-language-choice="en"]')!.click();
    await harness.fixture.whenStable();

    expect(warning()?.textContent.trim()).toBe(
      'Cette langue n’a pas pu être chargée. Vérifiez votre connexion, ou rechargez la page.',
    );
    expect(warning()?.getAttribute('role')).toBe('alert');
    // Nothing changed, and nothing was asked of the account.
    expect(title(screen)).toBe('Aucun compte de jeu lié');

    screen.querySelector<HTMLButtonElement>('[data-language-choice="en"]')!.click();
    const sent = await server.request('/me/settings');
    sent.flush({ ...ACCOUNT, settings: sent.request.body as object });
    await vi.waitFor(() => expect(title(screen)).toBe('No game account linked'));
    expect(warning()).toBeNull();
  });

  it('offers to link the providers from the account menu, and says what came of it', async () => {
    const { harness, server, screen } = await visit('/?provider_sign_in=linked', signedIn);

    expect(screen.querySelector('[role="status"]')?.textContent.trim()).toBe(
      'Le fournisseur est lié\u00a0: vous pouvez aussi vous connecter avec lui.',
    );

    screen.querySelector<HTMLButtonElement>('button[aria-label="Compte et réglages"]')!.click();
    await server.answer('/credits', { credits: [] });
    await server.answer('/me/providers', [
      { name: 'sso', label: 'Mon SSO', linked: true },
      { name: 'other', label: 'Autre', linked: false },
    ]);
    await harness.fixture.whenStable();

    // The one linked already is said, and is no link.
    expect(screen.querySelector('a[data-link-provider="sso"]')).toBeNull();
    expect(screen.querySelector('[data-linked-provider="sso"]')?.textContent.trim()).toBe(
      'Mon SSO est lié à ce compte',
    );
    const link = screen.querySelector<HTMLAnchorElement>('a[data-link-provider="other"]')!;
    expect(link.textContent.trim()).toBe('Lier Autre');
    // It comes back to this screen, without the word of the previous link.
    expect(link.getAttribute('href')).toBe('/api/v1/auth/oidc/other/link?return_to=%2F');
  });

  it('says what came of a link once: the word leaves the address, not the screen', async () => {
    const { screen } = await visit('/?tab=all&provider_sign_in=linked', signedIn);

    // A reload or a bookmark of this address says nothing.
    expect(TestBed.inject(Location).path()).toMatch(/^\/?\?tab=all$/);
    expect(screen.querySelector('[role="status"]')).not.toBeNull();
  });

  it('says why a sign-in through a provider opened no session, once', async () => {
    const { screen } = await visit(
      '/sign-in?returnTo=%2Flibrary&provider_sign_in=denied',
      async (server) => {
        await server.refuse('/me', 401, 'not_signed_in');
        await server.answer('/config', SIGN_IN_OPTIONS);
      },
    );

    expect(screen.querySelector('[role="alert"]')?.textContent.trim()).toBe(
      'Le fournisseur ne vous a pas laissé entrer.',
    );
    expect(TestBed.inject(Location).path()).toBe('/sign-in?returnTo=%2Flibrary');
  });

  it('says that a link through a provider failed', async () => {
    const { screen } = await visit('/?provider_sign_in=linked_elsewhere', signedIn);

    expect(screen.querySelector('[role="alert"]')?.textContent.trim()).toBe(
      'Cette identité est déjà liée à un autre compte.',
    );
  });

  it('says in the tabs which screen is the current one, whatever is written after its address', async () => {
    const { harness, server, screen } = await visit('/?steam_link=failed', signedIn);
    const current = (tabs: string) =>
      [...screen.querySelectorAll(`[data-tabs="${tabs}"] a`)]
        .filter((each) => each.getAttribute('aria-current') === 'page')
        .map((each) => each.textContent);

    expect(screen.querySelector('[data-tabs="row"]')?.getAttribute('aria-label')).toBe(
      'Navigation principale',
    );
    expect(
      [...screen.querySelectorAll('[data-tabs="row"] a')].map((each) => each.textContent),
    ).toEqual(['Accueil', 'Bibliothèque', 'Temps', 'Wishlist', 'Membres']);
    expect(current('row')).toEqual(['Accueil']);
    expect(current('bar')).toEqual(['Accueil']);

    screen.querySelector<HTMLAnchorElement>('[data-tabs="row"] a[href="/library"]')!.click();
    await server.answer(LIBRARY_FIRST_PAGE, {
      total: 0,
      offset: 0,
      limit: 500,
      games: [],
    });
    await harness.fixture.whenStable();

    expect(title(screen)).toBe('Bibliothèque');
    expect(current('row')).toEqual(['Bibliothèque']);
    expect(current('bar')).toEqual(['Bibliothèque']);
  });

  it('shows the foundations to anyone, without asking who they are', async () => {
    const { screen } = await visit('/foundations', () => Promise.resolve());

    // Its sentences are its own, fetched as it is first drawn.
    await vi.waitFor(() => expect(title(screen)).toBe('Les fondations visuelles'));
  });

  it('says that an address has no screen', async () => {
    const { screen } = await visit('/nothing/here', () => Promise.resolve());

    expect(title(screen)).toBe('Cette page n’existe pas');
  });
});

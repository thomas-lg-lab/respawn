import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import type { RouterTestingHarness } from '@angular/router/testing';
import {
  AWAITING_SYNC_INTERVAL,
  type LibraryGame,
  type LibraryHistory,
  type LibraryStats,
  type LibraryYears,
  type LinkedAccount,
  type NextGames,
  type Shares,
  type SyncRun,
} from '@respawn/data';
import {
  TEST_LIBRARY_HISTORY as NO_HISTORY,
  TEST_LIBRARY_STATS as STATS,
  TEST_LIBRARY_YEARS as NO_YEARS,
  TEST_LINKED_ACCOUNT,
} from '@respawn/data/testing';
import { QueryClient } from '@tanstack/angular-query';
import {
  ACCOUNT,
  LIBRARY_FIRST_PAGE,
  NOTHING_SHARED,
  api,
  button,
  start,
  text,
  type,
} from '@app/testing/app-testing';
import { linkedAccount, succeeded, told } from '@app/testing/linked-accounts';
import '../../layout/shell';
import './home';
import { ago, game } from '@app/testing/games';
import { namesStoreTags } from '@app/games/next-game';
import { PROPOSAL_TAGS, proposal, proposals } from '@app/testing/next-games';
import { lastPlayed } from './library-blocks';

type Server = ReturnType<typeof api>;

/**
 * An account whose only reading so far ended this way, with no game; `null`: none ended,
 * and it was linked a moment ago unless the spec says when.
 */
function neverRead(last: Partial<SyncRun> | null, linkedAt = new Date()): LinkedAccount {
  return {
    ...linkedAccount({ last: last && { ...succeeded(), ...last }, last_succeeded_at: null }),
    linked_at: linkedAt.toISOString(),
  };
}

const SYNC = `/linked-accounts/${TEST_LINKED_ACCOUNT.id}/sync`;
const HISTORY = '/library/history';
const YEARS = '/library/years';
const MAYBE_FINISHED = '/library/maybe-finished';
/** The first proposals of the next games, as the home asks for them. */
const NEXT_GAMES = '/library/next-games?offset=0&limit=10';
/** No game to propose, none set aside: a library whose taste is not known yet. */
const NO_NEXT_GAMES: NextGames = { total: 0, offset: 0, limit: 10, set_aside: 0, games: [] };

/** A small library that has been played, as the API gives it: by title. */
function played(): LibraryGame[] {
  return [
    game('Celeste'),
    game('Elden Ring', {
      playtime_seconds: 142 * 3600,
      recent_playtime_seconds: 6 * 3600,
      last_played_at: ago(1),
      entries: [
        {
          store_entry_id: '00000000-0000-4000-9000-000000000001',
          linked_account_id: TEST_LINKED_ACCOUNT.id,
          source: 'steam',
          external_id: '1245620',
          playtime_seconds: 142 * 3600,
          recent_playtime_seconds: 6 * 3600,
          last_played_at: ago(1),
          first_seen_at: '2026-11-18T10:05:00Z',
          as_of: '2026-11-20T04:02:05Z',
          missing_since: null,
        },
      ],
    }),
    game('Hades', { playtime_seconds: 100 * 3600, last_played_at: ago(400) }),
    game('Hollow Knight'),
    game('Portal 2', {
      playtime_seconds: 2 * 3600,
      recent_playtime_seconds: 45 * 60,
      last_played_at: ago(3),
    }),
    game('Tunic'),
    game('Unpacking'),
  ];
}

/**
 * The library as the home asks for it once an account was read: its figures, its games, its
 * history and its years; then the record of the game to resume, when there is one, with a wide
 * image when `hero` says.
 */
async function library(
  server: Server,
  stats: LibraryStats,
  games: LibraryGame[] = [],
  history: LibraryHistory = NO_HISTORY,
  years: LibraryYears = NO_YEARS,
  hero = false,
  maybeFinished: LibraryGame[] = [],
  nextGames: NextGames = NO_NEXT_GAMES,
  namesRefused = false,
): Promise<void> {
  await server.answer('/library/stats', stats);
  await server.answer(MAYBE_FINISHED, { games: maybeFinished });
  await server.answer(NEXT_GAMES, nextGames);
  await server.answer(HISTORY, history);
  await server.answer(YEARS, years);
  await server.answer(LIBRARY_FIRST_PAGE, { total: games.length, offset: 0, limit: 500, games });
  await resumedRecord(server, games, hero);
  // The names of the stores' tags are asked once a proposal bears one.
  if (!namesStoreTags(nextGames.games)) return;
  if (namesRefused) await server.refuse('/store-tags', 500, 'internal_error');
  else await server.answer('/store-tags', { tags: PROPOSAL_TAGS });
}

/**
 * Answers what the home asks of the game to resume, when it shows one: that game's record, with a
 * wide image or without.
 */
async function resumedRecord(
  server: Server,
  games: LibraryGame[],
  hasHero: boolean,
): Promise<void> {
  const resumed = lastPlayed(games, 'fr');
  if (!resumed) return;
  await server.answer(`/games/${resumed.game_id}`, {
    ...resumed,
    stores: [],
    rank: null,
    removed: null,
    game_data: null,
    covers: { sources: [], chosen: null },
    has_hero: hasHero,
  });
}

describe('Home', () => {
  /**
   * Opens the home, signed in, with these accounts linked. Once one was read, the API answers
   * the library as `with` says: the figures (`null`: not asked), the games, the history and the
   * years, each empty unless given; and the record of the game to resume, with a wide image when
   * `hero` says.
   */
  async function open(
    accounts: LinkedAccount[],
    {
      path = '/',
      stats = STATS,
      games = [],
      history = NO_HISTORY,
      years = NO_YEARS,
      hero = false,
      maybeFinished = [],
      nextGames = NO_NEXT_GAMES,
      namesRefused = false,
      shares = NOTHING_SHARED,
    }: {
      path?: string;
      stats?: LibraryStats | null;
      games?: LibraryGame[];
      history?: LibraryHistory;
      years?: LibraryYears;
      hero?: boolean;
      maybeFinished?: LibraryGame[];
      nextGames?: NextGames;
      namesRefused?: boolean;
      shares?: Shares;
    } = {},
  ) {
    const { harness, server, arrived } = await start(path);
    await server.answer('/me', ACCOUNT);
    await server.answer('/linked-accounts', told(accounts));
    const read = accounts.some((each) => each.sync.last_succeeded_at);
    if (read && stats) {
      await library(
        server,
        stats,
        games,
        history,
        years,
        hero,
        maybeFinished,
        nextGames,
        namesRefused,
      );
    }
    await arrived;
    await server.shares(shares);
    await harness.fixture.whenStable();
    return { harness, server, screen: harness.fixture.nativeElement as HTMLElement };
  }

  const title = (screen: HTMLElement) => screen.querySelector('h1')?.textContent.trim();
  const settled = async (
    harness: RouterTestingHarness,
    server: Server,
    accounts: LinkedAccount[],
  ) => {
    await server.answer('/linked-accounts', told(accounts));
    await harness.fixture.whenStable();
  };

  beforeEach(() => localStorage.clear());
  afterEach(() => api().http.verify());

  describe('the question once someone joined', () => {
    const ASKED: Shares = {
      ...NOTHING_SHARED,
      group: { name: 'Everyone', is_default: true, members: ['Sam'] },
      ask_to_share: { new_member: 'Sam' },
    };
    const press = (screen: HTMLElement, selector: string) =>
      screen.querySelector<HTMLButtonElement>(selector)!.click();

    it('shares the library on a yes, and hands the focus to what is said in its place', async () => {
      const { harness, server, screen } = await open([], { shares: ASKED });
      expect(screen.querySelector('[data-share-prompt] h2')?.textContent.trim()).toBe(
        'Sam a rejoint l’instance',
      );

      press(screen, '[data-share-yes]');
      const sent = await server.request('/me/shares/library');
      expect(sent.request.method).toBe('PUT');
      await vi.waitFor(() =>
        expect(screen.querySelector('[data-share-later]')!.getAttribute('aria-disabled')).toBe(
          'true',
        ),
      );
      sent.flush({
        ...ASKED,
        scopes: [
          { scope: 'library', shared: true, since: '2026-12-09T10:00:00Z' },
          ...ASKED.scopes.slice(1),
        ],
        ask_to_share: null,
      });
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-share-prompt]')).toBeNull();
      const said = screen.querySelector<HTMLElement>('[data-share-answered]')!;
      expect(said.textContent).toContain('Votre bibliothèque est partagée.');
      expect(said.querySelector('a')?.getAttribute('href')).toBe('/account/sharing');
      await vi.waitFor(() => expect(document.activeElement).toBe(said));
    });

    it('asks no more after "not now", and shares nothing', async () => {
      const { harness, server, screen } = await open([], { shares: ASKED });

      press(screen, '[data-share-later]');
      const sent = await server.request('/me/shares/prompt');
      expect(sent.request.method).toBe('POST');
      sent.flush({ ...ASKED, ask_to_share: null });
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-share-prompt]')).toBeNull();
      expect(screen.querySelector('[data-share-answered]')?.textContent).toContain(
        'Rien n’est partagé.',
      );
    });

    it('asks nothing while nobody joined', async () => {
      const { screen } = await open([]);
      expect(screen.querySelector('[data-share-prompt]')).toBeNull();
    });
  });

  it('leads to the Steam link when no account is linked', async () => {
    const { screen } = await open([]);

    expect(title(screen)).toBe('Aucun compte de jeu lié');
    expect(screen.querySelector('[data-link-steam]')?.getAttribute('href')).toBe(
      '/api/v1/linked-accounts/steam/link?return_to=%2F',
    );
  });

  it('says that the account was linked, once, and reads its library at once', async () => {
    const { harness, server, arrived } = await start('/?steam_link=linked');
    await server.answer('/me', ACCOUNT);
    await server.home([neverRead(null)]);
    await arrived;
    await server.shares();
    const screen = harness.fixture.nativeElement as HTMLElement;

    // The first reading is asked without waiting for the schedule.
    const asked = await server.request(SYNC);
    expect(text(screen, '[data-steam-link="linked"]')).toBe('Votre compte Steam est lié.');
    expect(title(screen)).toBe('Première synchronisation');
    // The word is off the address: a reload does not say it again.
    expect(TestBed.inject(Location).path()).not.toContain('steam_link');

    asked.flush(succeeded());
    await server.home([linkedAccount()]);
    await library(server, STATS);
    await harness.fixture.whenStable();
    expect(title(screen)).toBe('Accueil');
  });

  it('leaves to the schedule an account that was linked before this visit', async () => {
    const { screen } = await open([neverRead(null)]);

    expect(title(screen)).toBe('Première synchronisation');
    // `verify` fails on a sync nobody answered: none was asked.
  });

  it('says nothing of a first reading the schedule started before it was asked', async () => {
    const { harness, server, arrived } = await start('/?steam_link=linked');
    await server.answer('/me', ACCOUNT);
    await server.home([neverRead(null)]);
    await arrived;
    await server.shares();
    const screen = harness.fixture.nativeElement as HTMLElement;

    await server.refuse(SYNC, 409, 'sync_in_progress');
    await settled(harness, server, [neverRead(null)]);

    expect(screen.querySelector('[data-sync-refused]')).toBeNull();
    expect(title(screen)).toBe('Première synchronisation');
  });

  it('stops waiting for a first reading that never came, and offers to ask for it', async () => {
    const longAgo = new Date(Date.now() - 60 * 60 * 1000);
    const { harness, server, screen } = await open([neverRead(null, longAgo)]);

    expect(text(screen, 'rs-first-sync p.text-muted')).toContain('n’a pas abouti');
    expect(screen.querySelector('rs-skeleton')).toBeNull();

    button(screen, 'Synchroniser maintenant').click();
    const asked = await server.request(SYNC);
    asked.flush(succeeded());
    await server.home([linkedAccount()]);
    await library(server, STATS);
    await harness.fixture.whenStable();
    expect(title(screen)).toBe('Accueil');
  });

  it('shows late at once, after a reload, a first reading awaited since twenty minutes', async () => {
    // A new visit asks for the account twenty minutes after it was linked, on the API's clock.
    const { screen } = await open([neverRead(null, new Date(Date.now() - 20 * 60_000))]);

    expect(text(screen, 'rs-first-sync p.text-muted')).toContain('n’a pas abouti');
    expect(button(screen, 'Synchroniser maintenant')).toBeTruthy();
  });

  it("awaits a first reading whatever the browser's clock says", async () => {
    // The browser's clock runs a quarter of an hour ahead of the API's, which linked the
    // account a minute before it answered.
    const answered = new Date(Date.now() - 15 * 60_000);
    const linked = new Date(answered.getTime() - 60_000);
    const { harness, server, arrived } = await start('/');
    await server.answer('/me', ACCOUNT);
    await server.answer('/linked-accounts', told([neverRead(null, linked)], answered));
    await arrived;
    await server.shares();
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    expect(title(screen)).toBe('Première synchronisation');
    expect(screen.querySelector('rs-skeleton')).not.toBeNull();
  });

  it('asks no reading when the link came back for an account already read', async () => {
    const { screen } = await open([linkedAccount()], { path: '/?steam_link=linked' });

    expect(title(screen)).toBe('Accueil');
  });

  it('says why a link did not go through', async () => {
    const { screen } = await open([], { path: '/?steam_link=linked_elsewhere' });

    expect(text(screen, '[role="alert"]')).toBe('Ce compte Steam est déjà lié à un autre compte.');
    expect(title(screen)).toBe('Aucun compte de jeu lié');
  });

  it('shows the library as soon as the first reading ended', async () => {
    // Only the interval the accounts are asked again on is the test's to move: the rest of
    // the app keeps the real clock.
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    try {
      const { harness, server, screen } = await open([neverRead(null)]);
      expect(title(screen)).toBe('Première synchronisation');

      // The accounts are asked again while the reading is awaited.
      vi.advanceTimersByTime(AWAITING_SYNC_INTERVAL);
      await server.home([linkedAccount()]);
      await library(server, STATS);
      await harness.fixture.whenStable();

      expect(title(screen)).toBe('Accueil');
    } finally {
      vi.useRealTimers();
    }
  });

  it('says why the first reading failed, and tries again on request', async () => {
    const failed = neverRead({ outcome: 'failed', error: 'refused' });
    const { harness, server, screen } = await open([failed]);

    expect(title(screen)).toBe('La synchronisation avec Steam a échoué');
    expect(text(screen, '[data-sync-reason]')).toContain(
      'Steam a refusé la clé d’API de l’instance',
    );

    button(screen, 'Réessayer').click();
    const asked = await server.request(SYNC);
    // While it reads, the screen waits like for a first reading.
    await vi.waitFor(() => expect(title(screen)).toBe('Première synchronisation'));

    asked.flush(succeeded());
    // The accounts are asked again, and the run that ended makes the figures stale.
    await server.home([linkedAccount()]);
    await library(server, STATS);
    await harness.fixture.whenStable();
    expect(title(screen)).toBe('Accueil');
  });

  it('tells a key the user gave from the instance’s when Steam refuses it', async () => {
    const { screen } = await open([
      neverRead({ outcome: 'failed', error: 'refused', own_key: true }),
    ]);

    expect(text(screen, '[data-sync-reason]')).toContain('Steam a refusé votre clé d’API.');
  });

  it('gives the steps to open a profile when Steam showed no game', async () => {
    const { screen } = await open([neverRead({ outcome: 'nothing_visible' })]);

    expect(title(screen)).toBe('Steam ne nous montre aucun jeu');
    expect(screen.querySelectorAll('ol li')).toHaveLength(3);
    expect(() => button(screen, 'Synchroniser à nouveau')).not.toThrow();
  });

  it('shows the library in figures, each saying what it covers', async () => {
    const { screen } = await open([linkedAccount()]);

    expect(title(screen)).toBe('Accueil');
    expect(text(screen, '[data-figure="total"] .figure')).toBe('612 h');
    expect(text(screen, '[data-figure="total"] .note')).toBe('sur 861 jeux');
    expect(text(screen, '[data-figure="recent"] .figure')).toBe('14 h');
    expect(text(screen, '[data-figure="recent"] .note')).toBe('sur 3 jeux');
    expect(text(screen, '[data-figure="never-launched"] .figure')).toBe('444');
    expect(text(screen, '[data-last-sync]')).toContain('Dernière synchronisation réussie');
    // Each figure leads to the games it counts.
    const link = (figure: string) =>
      screen.querySelector(`[data-figure-link="${figure}"]`)?.getAttribute('href');
    expect(link('total')).toBe('/library?filter=launched&sort=playtime');
    expect(link('recent')).toBe('/library?filter=recent');
    expect(link('never-launched')).toBe('/library?filter=never');
    expect(screen.querySelector('[data-sync-notice]')).toBeNull();
  });

  it('says a figure Steam did not give is unknown, never zero', async () => {
    const { screen } = await open([linkedAccount()], {
      stats: {
        ...STATS,
        recent_playtime_seconds: null,
        recently_played: 0,
      },
    });

    expect(text(screen, '[data-figure="recent"] .figure')).toBe('—');
    expect(text(screen, '[data-figure="recent"] .note')).toBe('Steam ne le dit pas pour ce profil');
    expect(text(screen, '[data-figure="never-launched"] .figure')).toBe('444');
  });

  it('counts games as the language does: none is singular in French', async () => {
    const { screen } = await open([linkedAccount()], {
      stats: {
        ...STATS,
        recent_playtime_seconds: 0,
        recently_played: 0,
      },
    });

    expect(text(screen, '[data-figure="recent"] .note')).toBe('sur 0 jeu');
  });

  it('keeps a heading on the screens that say what went wrong', async () => {
    const { screen } = await open([neverRead({ outcome: 'failed', error: 'refused' })]);

    expect(screen.querySelector('h1')?.hasAttribute('role')).toBe(false);
    expect(text(screen, '[role="alert"]')).toContain('Steam a refusé');
  });

  it('does not count every game as never launched when no playtime was given', async () => {
    const { screen } = await open([linkedAccount()], {
      stats: {
        ...STATS,
        playtime_seconds: null,
        launched: 0,
        never_launched: STATS.games,
      },
    });

    expect(text(screen, '[data-figure="never-launched"] .figure')).toBe('—');
    expect(screen.querySelector('[data-figure="never-launched"] rs-segmented-bar')).toBeNull();
  });

  it('asks the figures again on request when they could not be read', async () => {
    const { harness, server, arrived } = await start('/');
    await server.answer('/me', ACCOUNT);
    await server.home([linkedAccount()]);
    await server.refuse('/library/stats', 503, 'database_unavailable');
    await server.answer(MAYBE_FINISHED, { games: [] });
    await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
    await server.answer(HISTORY, NO_HISTORY);
    await server.answer(YEARS, NO_YEARS);
    await server.answer(LIBRARY_FIRST_PAGE, { total: 0, offset: 0, limit: 500, games: [] });
    await arrived;
    await server.shares();
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    screen.querySelector<HTMLButtonElement>('[data-figures-refused] [data-retry]')!.click();
    await server.answer('/library/stats', STATS);
    await harness.fixture.whenStable();

    expect(text(screen, '[data-figure="total"] .figure')).toBe('612 h');
  });

  it('keeps the games on screen when the last reading failed, and says so', async () => {
    const last: SyncRun = { ...succeeded(), outcome: 'failed', error: 'unavailable' };
    const { screen } = await open([linkedAccount({ last })]);

    expect(text(screen, '[data-sync-notice="failed"]')).toContain('Steam ne répond pas.');
    expect(text(screen, '[data-figure="total"] .figure')).toBe('612 h');
  });

  it('heads the screen while the accounts are on their way', async () => {
    const { harness, server, arrived, screen } = await start('/');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.shares();
    try {
      // Not `whenStable`: the screen is not at rest while the accounts are on their way.
      await vi.waitFor(() => expect(text(screen, 'h1')).toBe('Accueil'));
    } finally {
      await server.home([]);
      await harness.fixture.whenStable();
    }
  });

  it('says that a sync is running, and offers no second one', async () => {
    const { server, screen } = await open([linkedAccount({ running: true })]);

    expect(text(screen, '[data-sync-notice="running"]')).toContain('Synchronisation avec Steam');
    const syncNow = screen.querySelector<HTMLButtonElement>('[data-sync-now]')!;
    // Unavailable, and still focusable: pressed, it asks nothing (`verify` fails on a request).
    expect(syncNow.getAttribute('aria-disabled')).toBe('true');
    expect(syncNow.disabled).toBe(false);
    syncNow.click();
    await new Promise((resolve) => setTimeout(resolve));
    expect(server.http.match(`/api/v1${SYNC}`)).toEqual([]);
  });

  it('points out a last success that is old, until it is put away', async () => {
    const old = new Date(Date.now() - 3 * 24 * 60 * 60 * 1000);
    const { harness, screen } = await open([
      linkedAccount({ last: succeeded(old), last_succeeded_at: old.toISOString() }),
    ]);

    expect(text(screen, '[data-sync-notice="stale"]')).toContain(
      'La dernière synchronisation réussie date du',
    );

    screen.querySelector<HTMLButtonElement>('[data-sync-dismiss]')!.click();
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-sync-notice]')).toBeNull();
  });

  it('syncs now, then shows the figures as they are after it', async () => {
    const { harness, server, screen } = await open([linkedAccount()]);

    screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
    const asked = await server.request(SYNC);
    await vi.waitFor(() => expect(text(screen, '[data-sync-notice="running"]')).toBeTruthy());

    asked.flush(succeeded());
    // The accounts are asked again, and the run that ended makes the figures stale.
    await server.home([linkedAccount()]);
    await library(server, { ...STATS, playtime_seconds: 613 * 3600 });
    await harness.fixture.whenStable();

    expect(text(screen, '[data-figure="total"] .figure')).toBe('613 h');
    expect(screen.querySelector('[data-sync-notice]')).toBeNull();
  });

  it('says that a sync was refused because one is already running', async () => {
    const linked = linkedAccount();
    const { harness, server, screen } = await open([linked]);

    screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
    await server.refuse(SYNC, 409, 'sync_in_progress');
    // No run ended: the accounts are asked again, the figures are not.
    await settled(harness, server, [linked]);

    expect(text(screen, '[data-sync-refused]')).toBe('Une synchronisation est déjà en cours.');
  });

  it('gives the focus back to what asked for the sync once its refusal is put away', async () => {
    const linked = linkedAccount();
    const { harness, server, screen } = await open([linked]);
    const syncNow = screen.querySelector<HTMLButtonElement>('[data-sync-now]')!;
    syncNow.focus();
    syncNow.click();
    await server.refuse(SYNC, 429, 'too_many_requests');
    await settled(harness, server, [linked]);

    const dismiss = screen.querySelector<HTMLButtonElement>('[data-refusal-dismiss]')!;
    dismiss.focus();
    dismiss.click();
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-sync-refused]')).toBeNull();
    expect(document.activeElement).toBe(screen.querySelector('[data-sync-now]'));
  });

  it('gives the focus to "sync now" when the press that asked did not focus it', async () => {
    const linked = linkedAccount();
    const { harness, server, screen } = await open([linked]);
    // As in a browser where a click leaves a button unfocused.
    screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
    await server.refuse(SYNC, 429, 'too_many_requests');
    await settled(harness, server, [linked]);

    const dismiss = screen.querySelector<HTMLButtonElement>('[data-refusal-dismiss]')!;
    dismiss.focus();
    dismiss.click();
    await harness.fixture.whenStable();

    expect(document.activeElement).toBe(screen.querySelector('[data-sync-now]'));
  });

  describe('the focus, when the button that asked leaves', () => {
    const old = new Date(Date.now() - 3 * 24 * 60 * 60 * 1000);
    const stale = () =>
      linkedAccount({ last: succeeded(old), last_succeeded_at: old.toISOString() });
    const failed = () =>
      linkedAccount({ last: { ...succeeded(), outcome: 'failed', error: 'unavailable' } });
    const press = (screen: HTMLElement, selector: string) => {
      const pressed = screen.querySelector<HTMLButtonElement>(selector)!;
      pressed.focus();
      pressed.click();
    };

    it.each([
      { from: 'the banner of a failed sync', account: failed, to: '[data-sync-now]' },
      { from: 'the banner of an old sync', account: stale, to: '[data-sync-now]' },
      {
        from: 'a first sync that failed',
        account: () => neverRead({ outcome: 'failed', error: 'unavailable' }),
        to: 'main',
      },
      { from: 'a first sync never seen', account: () => neverRead(null, old), to: 'main' },
    ])('goes from $from to $to once its sync runs', async ({ account, to }) => {
      const linked = account();
      const { harness, server, screen } = await open([linked]);

      press(screen, '[data-sync-retry]');
      const asked = await server.request(SYNC);
      try {
        await vi.waitFor(() => expect(document.activeElement).toBe(screen.querySelector(to)));
        expect(screen.querySelector('[data-sync-retry]')).toBeNull();
      } finally {
        asked.flush(
          { error: { code: 'sync_in_progress', message: 'In English, for the log.' } },
          { status: 409, statusText: '' },
        );
        await settled(harness, server, [linked]);
      }
    });

    it('goes to "sync now" when the word about an old sync is put away', async () => {
      const { screen } = await open([stale()]);

      press(screen, '[data-sync-dismiss]');

      await vi.waitFor(() =>
        expect(document.activeElement).toBe(screen.querySelector('[data-sync-now]')),
      );
      expect(screen.querySelector('[data-sync-notice]')).toBeNull();
    });
  });

  it('stops saying a sync was refused once a sync ended, or when it is put away', async () => {
    const linked = linkedAccount();
    const { harness, server, screen } = await open([linked]);
    const refuse = async () => {
      screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
      await server.refuse(SYNC, 429, 'too_many_requests');
      await settled(harness, server, [linked]);
    };

    await refuse();
    screen.querySelector<HTMLButtonElement>('[data-refusal-dismiss]')!.click();
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-sync-refused]')).toBeNull();

    await refuse();
    expect(screen.querySelector('[data-sync-refused]')).not.toBeNull();
    // Another reading ended since (the schedule's): what was refused is no longer the point.
    void TestBed.inject(QueryClient).invalidateQueries({ queryKey: ['linked-accounts'] });
    await server.home([linkedAccount()]);
    await library(server, STATS);
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-sync-refused]')).toBeNull();
  });

  it('says that a sync was asked too soon after the last one', async () => {
    const linked = linkedAccount();
    const { harness, server, screen } = await open([linked]);

    screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
    await server.refuse(SYNC, 429, 'too_many_requests');
    await settled(harness, server, [linked]);

    expect(text(screen, '[data-sync-refused]')).toBe(
      'Une synchronisation vient d’être demandée. Réessayez dans une minute.',
    );
  });

  it('says that the API could not tell which accounts are linked, and asks again', async () => {
    const { harness, server, arrived } = await start('/');
    await server.answer('/me', ACCOUNT);
    await server.refuse('/linked-accounts', 503, 'database_unavailable');
    await arrived;
    await server.shares();
    await harness.fixture.whenStable();
    const screen = harness.fixture.nativeElement as HTMLElement;

    expect(text(screen, '[role="alert"]')).toBe(
      'La base de données ne répond pas. Réessayez dans un instant.',
    );

    button(screen, 'Réessayer').click();
    await settled(harness, server, []);
    expect(title(screen)).toBe('Aucun compte de jeu lié');
  });

  describe('the blocks made of the games', () => {
    const names = (screen: HTMLElement, block: string) =>
      [...screen.querySelectorAll(`[data-${block}] [data-name]`)].map((each) =>
        each.textContent.trim(),
      );

    // A draw is told what chance gives: never left so for the tests that follow.
    afterEach(() => vi.restoreAllMocks());

    describe('the games that may be finished', () => {
      it('leads to the deck while one is left, with how many and the first covers', async () => {
        const maybe = [game('Hades'), game('Celeste'), game('Tunic'), game('Inside')];
        const { screen } = await open([linkedAccount()], { games: played(), maybeFinished: maybe });

        expect(text(screen, '[data-maybe-finished] h2')).toBe('Peut-être finis');
        expect(text(screen, '[data-maybe-finished] [data-count]')).toBe('4 jeux');
        expect(screen.querySelectorAll('[data-maybe-finished] rs-cover')).toHaveLength(3);
        const go = screen.querySelector('[data-to-deck]')!;
        expect(go.textContent.trim()).toBe('Confirmer, un par un');
        expect(go.getAttribute('href')).toBe('/maybe-finished');
      });

      it('says one game in the singular', async () => {
        const { screen } = await open([linkedAccount()], {
          games: played(),
          maybeFinished: [game('Hades')],
        });

        expect(text(screen, '[data-maybe-finished] [data-count]')).toBe('1 jeu');
      });

      it('is not drawn while none is left', async () => {
        const { screen } = await open([linkedAccount()], { games: played() });

        expect(screen.querySelector('[data-maybe-finished]')).toBeNull();
      });
    });

    describe('what is left to play', () => {
      const hours = 3600;
      /** Games never launched, of each length, and one launched, whose duration counts for nothing. */
      const backlog = () => [
        game('Celeste', { normally_seconds: 8 * hours }),
        game('Inside', { normally_seconds: 4 * hours }),
        game('Hades', { normally_seconds: 22 * hours }),
        game('Disco Elysium', { normally_seconds: 32 * hours }),
        game('Pokémon', { normally_seconds: null }),
        game('Factorio', { playtime_seconds: 360000, normally_seconds: 90 * hours }),
      ];
      const lengths = (screen: HTMLElement) =>
        [...screen.querySelectorAll<HTMLAnchorElement>('[data-backlog-length]')].map((each) => ({
          length: each.dataset['backlogLength'],
          text: [...each.querySelectorAll('span > span')]
            .map((part) => part.textContent.replace(/\s+/g, ' ').trim())
            .join(' '),
          href: each.getAttribute('href'),
        }));

      it('adds up the games never launched at a normal pace, by length, the unknown apart', async () => {
        const { screen } = await open([linkedAccount()], { games: backlog() });

        expect(text(screen, '[data-backlog] h2')).toBe('Reste à jouer');
        expect(text(screen, '[data-backlog-total]')).toBe('environ 66 h');
        expect(text(screen, '[data-backlog-covers]')).toBe('sur 4 des 5 jeux qui restent à jouer');
        expect(lengths(screen)).toEqual([
          {
            length: 'short',
            text: 'Moins de 10 h 2 jeux · environ 12 h',
            href: '/library?filter=backlog&length=short',
          },
          {
            length: 'medium',
            text: '10 à 30 h 1 jeu · environ 22 h',
            href: '/library?filter=backlog&length=medium',
          },
          {
            length: 'long',
            text: 'Plus de 30 h 1 jeu · environ 32 h',
            href: '/library?filter=backlog&length=long',
          },
          {
            length: 'unknown',
            text: 'Durée inconnue 1 jeu · non compté',
            href: '/library?filter=backlog&length=unknown',
          },
        ]);
      });

      it('counts the games set to play by hand, less their time played, and not the ones said done or endless', async () => {
        const since = '2026-11-30T10:00:00Z';
        const games = [
          game('Celeste', { normally_seconds: 8 * hours }),
          game('Inside', {
            normally_seconds: 4 * hours,
            status: { value: 'finished', set_by: 'hand', since },
          }),
          game('Hades', {
            normally_seconds: 22 * hours,
            status: { value: 'dropped', set_by: 'hand', since },
          }),
          game('Outer Wilds', { normally_seconds: 20 * hours, endless_since: since }),
          game('Hollow Knight', {
            playtime_seconds: 10 * hours,
            normally_seconds: 30 * hours,
            status: { value: 'to_play', set_by: 'hand', since },
          }),
          game('Tunic', {
            playtime_seconds: 40 * hours,
            normally_seconds: 12 * hours,
            status: { value: 'to_play', set_by: 'hand', since },
          }),
          game('Factorio', {
            playtime_seconds: 360000,
            normally_seconds: 90 * hours,
            status: { value: 'paused', set_by: 'play', since },
          }),
        ];
        const { screen } = await open([linkedAccount()], { games });

        expect(text(screen, '[data-backlog-total]')).toBe('environ 28 h');
        expect(text(screen, '[data-backlog-covers]')).toBe('sur 2 des 2 jeux qui restent à jouer');
        expect(lengths(screen).map((each) => each.text)).toEqual([
          'Moins de 10 h 1 jeu · environ 8 h',
          '10 à 30 h 1 jeu · environ 20 h',
        ]);
      });

      it('is not drawn when the only game set to play was already played as long as it takes', async () => {
        const since = '2026-11-30T10:00:00Z';
        const games = [
          game('Tunic', {
            playtime_seconds: 40 * hours,
            normally_seconds: 12 * hours,
            status: { value: 'to_play', set_by: 'hand', since },
          }),
        ];
        const { screen } = await open([linkedAccount()], { games });

        expect(screen.querySelector('[data-backlog]')).toBeNull();
      });

      it('counts apart, in games, a game said to take more than 200 hours', async () => {
        const games = [...backlog(), game('Garry’s Mod', { normally_seconds: 33501 * hours })];
        const { screen } = await open([linkedAccount()], { games });

        expect(text(screen, '[data-backlog-total]')).toBe('environ 66 h');
        expect(lengths(screen).at(-1)?.text).toBe('Durée inconnue 2 jeux · non comptés');
      });

      it('is not drawn when no game left to play has a known duration', async () => {
        const games = backlog().map((each) => ({ ...each, normally_seconds: null }));
        const { screen } = await open([linkedAccount()], { games });

        expect(screen.querySelector('[data-backlog]')).toBeNull();
      });

      it('says as its figure the hours its rows say, each rounded on its own', async () => {
        const games = [
          game('Epic', { normally_seconds: 100.4 * hours }),
          game('Tiny', { normally_seconds: 0.4 * hours }),
        ];
        const { screen } = await open([linkedAccount()], { games });

        expect(lengths(screen).map((each) => each.text)).toEqual([
          'Moins de 10 h 1 jeu · environ 1 h',
          'Plus de 30 h 1 jeu · environ 100 h',
        ]);
        expect(text(screen, '[data-backlog-total]')).toBe('environ 101 h');
      });

      it('rounds a large figure, and leaves out a length no game is in', async () => {
        const games = Array.from({ length: 40 }, (_, index) =>
          game(`Game ${index}`, { normally_seconds: 33 * hours + 1200 }),
        );
        const { screen } = await open([linkedAccount()], { games });

        expect(text(screen, '[data-backlog-total]')).toBe('environ 1 330 h');
        expect(text(screen, '[data-backlog-covers]')).toBe(
          'sur 40 des 40 jeux qui restent à jouer',
        );
        expect(lengths(screen).map((each) => each.length)).toEqual(['long']);
      });
    });

    it('puts forward the game played last, with what Steam says of it', async () => {
      const { screen } = await open([linkedAccount()], { games: played() });

      expect(text(screen, '[data-resume-label]')).toBe('Reprendre · dernière session hier');
      expect(text(screen, '[data-resume-name]')).toBe('Elden Ring');
      expect(text(screen, '[data-resume-time]')).toBe(
        '142 h au total · 6 h ces deux dernières semaines',
      );
    });

    it('launches the game in Steam, when a copy of it is there', async () => {
      const { screen } = await open([linkedAccount()], { games: played() });

      const launch = screen.querySelector<HTMLAnchorElement>('[data-launch]')!;
      expect(launch.textContent.trim()).toBe('Lancer dans Steam');
      expect(launch.getAttribute('href')).toBe('steam://run/1245620');
    });

    it('offers no launch for a game no Steam copy of which is known', async () => {
      const games = played().map((each) => ({ ...each, entries: [] }));
      const { screen } = await open([linkedAccount()], { games });

      expect(text(screen, '[data-resume-name]')).toBe('Elden Ring');
      expect(screen.querySelector('[data-launch]')).toBeNull();
    });

    it('lists the other games of the last two weeks beside it', async () => {
      const { screen } = await open([linkedAccount()], { games: played() });

      expect(names(screen, 'recently')).toEqual(['Portal 2']);
      expect(text(screen, '[data-recently] [data-played]')).toBe(
        '45 min ces 2 semaines · 2 h au total',
      );
    });

    it('falls back on the latest sessions when Steam names no game of the two weeks', async () => {
      const games = played().map((each) => ({ ...each, recent_playtime_seconds: null }));
      const { screen } = await open([linkedAccount()], { games });

      expect(text(screen, '[data-resume-time]')).toBe('142 h au total');
      expect(names(screen, 'recently')).toEqual(['Portal 2', 'Hades']);
      expect(text(screen, '[data-recently] [data-played]')).toBe('Il y a 3 jours · 2 h au total');
    });

    it('ranks the most played games and sums up the others', async () => {
      const more = Array.from({ length: 6 }, (_, index) =>
        game(`Jeu ${index}`, { playtime_seconds: (index + 1) * 60 }),
      );
      const { screen } = await open([linkedAccount()], { games: [...played(), ...more] });

      expect(names(screen, 'ranking')).toEqual([
        'Elden Ring',
        'Hades',
        'Portal 2',
        'Jeu 5',
        'Jeu 4',
        'Jeu 3',
      ]);
      expect(text(screen, '[data-ranking-total]')).toBe('244 h au total');
      expect(text(screen, '[data-ranking-others]')).toBe('Les 3 autres jeux lancés : 6 min.');
      // The title and the others lead to the whole ranking: the library, by playtime.
      const whole = '/library?filter=launched&sort=playtime';
      expect(screen.querySelector('[data-ranking-link]')?.getAttribute('href')).toBe(whole);
      expect(screen.querySelector('[data-ranking-others]')?.getAttribute('href')).toBe(whole);
    });

    it('draws the time map of the most played games, coloured by their last session', async () => {
      const { screen } = await open([linkedAccount()], { games: played() });

      const tiles = [...screen.querySelectorAll('[data-time-map] [data-game]')];
      // Elden Ring and Portal 2 were played these two weeks, Hades over a year ago.
      expect(tiles.map((tile) => tile.getAttribute('data-recency')).sort()).toEqual([
        '1',
        '1',
        '4',
      ]);
      expect(text(screen, '[data-time-map] h2')).toBe('La carte du temps');
      expect(screen.querySelector('[data-time-link]')?.getAttribute('href')).toBe('/time');
      expect(text(screen, '[data-time-map] p')).toBe(
        'Les 3 jeux les plus joués : une case à la mesure du temps de jeu, d’autant plus chaude que la dernière session est récente.',
      );
    });

    it('draws the tiles of the Time tab: its thirty games, in its order', async () => {
      const games = Array.from({ length: 32 }, (_, rank) =>
        game(`Jeu ${rank + 1}`, { playtime_seconds: (40 - rank) * 3600 }),
      );
      const { screen } = await open([linkedAccount()], { games });

      const tiles = [...screen.querySelectorAll('[data-time-map] [data-game]')];
      expect(tiles.map((tile) => tile.getAttribute('data-game'))).toEqual(
        games.slice(0, 30).map((each) => each.game_id),
      );
      // The most played at the top left.
      expect((tiles[0] as HTMLElement).style.left).toBe('0%');
      expect((tiles[0] as HTMLElement).style.top).toBe('0%');
      expect(text(screen, '[data-time-map] p')).toBe(
        'Les 30 jeux les plus joués : une case à la mesure du temps de jeu, d’autant plus chaude que la dernière session est récente.',
      );
    });

    it('cuts the time map for the shape it is drawn in', async () => {
      let resized: ResizeObserverCallback = () => undefined;
      vi.stubGlobal(
        'ResizeObserver',
        class {
          constructor(callback: ResizeObserverCallback) {
            resized = callback;
          }
          observe() {}
          disconnect() {}
        },
      );
      try {
        const games = [
          game('Hades', { playtime_seconds: 3600 }),
          game('Tunic', { playtime_seconds: 3600 }),
        ];
        const { harness, screen } = await open([linkedAccount()], { games });
        const first = () => screen.querySelector<HTMLElement>('[data-time-map] [data-game]');

        // Wider than tall until it is measured: the two halves side by side.
        expect(first()?.style.width).toBe('50%');
        expect(first()?.style.height).toBe('100%');

        const drawn = { contentRect: { width: 100, height: 400 } } as ResizeObserverEntry;
        resized([drawn], {} as ResizeObserver);
        await harness.fixture.whenStable();

        // Taller than wide: one above the other.
        expect(first()?.style.width).toBe('100%');
        expect(first()?.style.height).toBe('50%');
      } finally {
        vi.unstubAllGlobals();
      }
    });

    it('draws no time map of one launched game alone', async () => {
      const games = [game('Celeste'), game('Hades', { playtime_seconds: 3600 })];
      const { screen } = await open([linkedAccount()], { games });

      expect(screen.querySelector('[data-ranking]')).not.toBeNull();
      expect(screen.querySelector('[data-time-map]')).toBeNull();
    });

    it('draws three games never launched, and others on request', async () => {
      const random = vi.spyOn(Math, 'random').mockReturnValue(0);
      const { harness, screen } = await open([linkedAccount()], { games: played() });
      // Four were never launched: Celeste, Hollow Knight, Tunic, Unpacking.
      expect(names(screen, 'picks')).toEqual(['Celeste', 'Hollow Knight', 'Tunic']);

      random.mockReturnValue(0.99);
      button(screen, 'Autre tirage').click();
      await harness.fixture.whenStable();

      expect(names(screen, 'picks')).toEqual(['Unpacking', 'Tunic', 'Hollow Knight']);
    });

    it('keeps the draw when the games are read again', async () => {
      vi.spyOn(Math, 'random').mockReturnValue(0);
      const games = played();
      const { harness, server, screen } = await open([linkedAccount()], { games });
      expect(names(screen, 'picks')).toEqual(['Celeste', 'Hollow Knight', 'Tunic']);

      vi.spyOn(Math, 'random').mockReturnValue(0.99);
      screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
      const asked = await server.request(SYNC);
      asked.flush(succeeded());
      await server.home([linkedAccount()]);
      // The same library, read anew: every game is another object.
      await library(
        server,
        STATS,
        games.map((each) => ({ ...each })),
      );
      await harness.fixture.whenStable();

      expect(names(screen, 'picks')).toEqual(['Celeste', 'Hollow Knight', 'Tunic']);
    });

    it('draws the letter behind the title whole, when it is an emoji', async () => {
      const games = played().map((each) =>
        each.name === 'Elden Ring' ? { ...each, name: '🎮 Arcade' } : each,
      );
      const { screen } = await open([linkedAccount()], { games });

      expect(text(screen, '[data-resume] .letter')).toBe('🎮');
      // A game that says it has no wide image is not asked for one.
      expect(screen.querySelector('[data-resume] img')).toBeNull();
    });

    it('stands the game to resume on its wide image, when it says it has one', async () => {
      const { harness, screen } = await open([linkedAccount()], { games: played(), hero: true });

      const art = screen.querySelector('[data-resume] img')!;
      expect(art.getAttribute('src')).toMatch(/^\/api\/v1\/games\/[^/]+\/hero$/);
      expect(screen.querySelector('[data-resume] .letter')).toBeNull();

      // One that does not load leaves the ground and the letter.
      art.dispatchEvent(new Event('error'));
      await harness.fixture.whenStable();
      expect(screen.querySelector('[data-resume] img')).toBeNull();
      expect(screen.querySelector('[data-resume] .letter')).not.toBeNull();
    });

    it('offers no other draw when every game never launched is shown', async () => {
      const { screen } = await open([linkedAccount()], { games: played().slice(0, 4) });

      expect(names(screen, 'picks').sort()).toEqual(['Celeste', 'Hollow Knight']);
      expect(screen.querySelector('[data-reroll]')).toBeNull();
    });

    it('shows no block a library that was never played has nothing to put in', async () => {
      const { screen } = await open([linkedAccount()], { games: [game('Celeste'), game(null)] });

      expect(screen.querySelector('[data-resume]')).toBeNull();
      expect(screen.querySelector('[data-recently]')).toBeNull();
      expect(screen.querySelector('[data-ranking]')).toBeNull();
      expect(screen.querySelector('[data-time-map]')).toBeNull();
      expect(names(screen, 'picks').sort()).toEqual(['Celeste', 'Jeu sans nom']);
    });

    it('leads to the page of a game chosen in the search, which leads back home', async () => {
      const games = played();
      const elden = games.find((each) => each.name === 'Elden Ring')!;
      const { harness, server, screen } = await open([linkedAccount()], { games });

      const search = screen.querySelector<HTMLInputElement>('[data-search] input')!;
      search.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      type(search, 'elden');
      await harness.fixture.whenStable();
      screen.querySelector<HTMLButtonElement>('[data-suggestion]')!.click();
      // Its record is the one the home asked for, as the game to resume: not asked again.
      expect(lastPlayed(games, 'fr')).toBe(elden);
      await server.answer(`/games/${elden.game_id}/months`, { months: [] });
      await harness.fixture.whenStable();

      expect(TestBed.inject(Location).path()).toBe(`/games/${elden.game_id}`);
      expect(screen.querySelector('h1')?.textContent.trim()).toBe('Elden Ring');
      expect(screen.querySelector('[data-back]')?.textContent.trim()).toBe('Accueil');
    });

    it('leads to the Library with the title searched in the header', async () => {
      const { harness, server, screen } = await open([linkedAccount()], { games: played() });

      const search = screen.querySelector<HTMLInputElement>('[data-search] input')!;
      // The focus in the field is what makes the shell want the games.
      search.dispatchEvent(new FocusEvent('focusin', { bubbles: true }));
      type(search, ' portal ');
      await harness.fixture.whenStable();
      search.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }));
      await harness.fixture.whenStable();

      expect(title(screen)).toBe('Bibliothèque');
      expect(names(screen, 'game')).toEqual(['Portal 2']);
      // The games were already read for the home: they are not asked again.
      server.http.expectNone(`/api/v1${LIBRARY_FIRST_PAGE}`);
      // The title is said above the list, and stays on the address; the field is free again.
      expect(screen.querySelector('[data-searched]')?.textContent.trim()).toBe(
        'Recherche\u00a0: «\u00a0portal\u00a0»',
      );
      expect(search.value).toBe('');
      expect(TestBed.inject(Location).path()).toBe('/library?q=portal');
    });

    it('says that the games could not be read, and asks again on request', async () => {
      const { harness, server, arrived } = await start('/');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      await server.answer('/library/stats', STATS);
      await server.answer(MAYBE_FINISHED, { games: [] });
      await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
      await server.answer(HISTORY, NO_HISTORY);
      await server.answer(YEARS, NO_YEARS);
      await server.refuse(LIBRARY_FIRST_PAGE, 503, 'database_unavailable');
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(text(screen, '[data-games-refused] rs-banner')).toBe(
        'La base de données ne répond pas. Réessayez dans un instant.',
      );
      expect(text(screen, '[data-figure="total"] .figure')).toBe('612 h');

      screen.querySelector<HTMLButtonElement>('[data-games-refused] [data-retry]')!.click();
      const games = played();
      await server.answer(LIBRARY_FIRST_PAGE, { total: 7, offset: 0, limit: 500, games });
      await resumedRecord(server, games, false);
      await harness.fixture.whenStable();

      expect(text(screen, '[data-resume-name]')).toBe('Elden Ring');
    });

    it('says the blocks in English too', async () => {
      const { harness, server, arrived } = await start('/', 'en');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      await library(server, STATS, played());
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(text(screen, '[data-resume-label]')).toBe('Resume · last session yesterday');
      expect(text(screen, '[data-resume-time]')).toBe('142 h in all · 6 h over the last two weeks');
      expect(text(screen, '[data-recently] h2')).toBe('Played recently');
      expect(text(screen, '[data-ranking] h2')).toBe('Where the time went');
      expect(text(screen, '[data-time-map] h2')).toBe('The time map');
      expect(text(screen, '[data-picks] h2')).toBe('Never launched, at random');
    });
  });

  describe('the next game', () => {
    const shown = (screen: HTMLElement) =>
      text(screen, '[data-next-game] [data-shown] [data-name]');
    const features = (screen: HTMLElement) =>
      [...screen.querySelectorAll('[data-next-game] [data-shown] [data-feature]')].map((each) =>
        each.textContent.trim(),
      );
    const aside = (id: string) => `/games/${id}/set-aside`;

    it('shows the first proposal in large: why, its features, and the keys', async () => {
      const first = proposal('Hollow Knight');
      const { screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first, proposal('Tunic')], { total: 14 }),
      });

      expect(text(screen, '[data-next-game] h2')).toBe('Prochain jeu');
      expect(shown(screen)).toBe('Hollow Knight');
      expect(text(screen, '[data-shown] [data-meta]')).toBe('Jamais lancé · 12 h');
      expect(text(screen, '[data-shown] [data-like]')).toBe(
        'Comme Hades (174 h) et Celeste (61 h).',
      );
      expect(features(screen)).toEqual(['De type Souls', 'Platform', 'Fantasy']);
      expect(text(screen, '[data-shown] [data-features] li:nth-child(2) .sr-only')).toBe('60 %');
      expect(text(screen, '[data-set-aside]')).toBe('Mettre de côté');
      const go = screen.querySelector('[data-to-game]')!;
      expect(go.textContent.trim()).toBe('Voir le jeu');
      expect(go.getAttribute('href')).toBe(`/games/${first.game.game_id}`);
      expect(screen.querySelector('[data-to-records]')?.getAttribute('href')).toBe('/next-games');
    });

    it('shows the proposals with the keys of their tags when the names cannot be read', async () => {
      const { screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([proposal('Hollow Knight')]),
        namesRefused: true,
      });

      expect(shown(screen)).toBe('Hollow Knight');
      expect(features(screen)).toContain('steam:29482');
    });

    it('shows another proposal when its cover is picked, and goes round with the arrows', async () => {
      const { harness, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([proposal('Hollow Knight'), proposal('Tunic'), proposal('Inside')]),
      });
      const slots = [...screen.querySelectorAll<HTMLButtonElement>('[data-slot]')];
      expect(slots.map((each) => each.getAttribute('aria-label'))).toEqual([
        'Hollow Knight',
        'Tunic',
        'Inside',
      ]);

      slots[2]!.click();
      await harness.fixture.whenStable();
      expect(shown(screen)).toBe('Inside');
      expect(slots[2]!.getAttribute('aria-pressed')).toBe('true');

      screen.querySelector<HTMLButtonElement>('[data-next]')!.click();
      await harness.fixture.whenStable();
      expect(shown(screen)).toBe('Hollow Knight');
      screen.querySelector<HTMLButtonElement>('[data-previous]')!.click();
      await harness.fixture.whenStable();
      expect(shown(screen)).toBe('Inside');
    });

    it('says a game to resume with the time played, and nothing it is close to when none is', async () => {
      const { screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([
          proposal('Hades', {
            kind: 'paused',
            like: [],
            values: { playtime_seconds: 7 * 3600, normally_seconds: 49 * 3600 },
          }),
        ]),
      });

      expect(text(screen, '[data-shown] [data-meta]')).toBe('Reprendre · 7 h sur 49 h');
      expect(screen.querySelector('[data-shown] [data-like]')).toBeNull();
      expect(screen.querySelector('[data-slot]')).toBeNull();
    });

    it('sets the game shown aside, shows the next, and takes it back on request', async () => {
      const first = proposal('Hollow Knight');
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first, proposal('Tunic')]),
      });

      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      const put = await server.request(aside(first.game.game_id));
      expect(put.request.method).toBe('PUT');
      put.flush(null, { status: 204, statusText: '' });
      await harness.fixture.whenStable();

      expect(shown(screen)).toBe('Tunic');
      expect(text(screen, '[data-undo] span')).toBe('Hollow Knight est mis de côté pour 30 jours.');

      screen.querySelector<HTMLButtonElement>('[data-undo-button]')!.click();
      const back = await server.request(aside(first.game.game_id));
      expect(back.request.method).toBe('DELETE');
      back.flush(null, { status: 204, statusText: '' });
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-undo]')).toBeNull();
      expect(
        [...screen.querySelectorAll('[data-slot]')].map((each) => each.getAttribute('aria-label')),
      ).toEqual(['Hollow Knight', 'Tunic']);
      // The line left with its button: the focus went to the key that sets a game aside.
      expect(document.activeElement).toBe(screen.querySelector('[data-set-aside]'));
    });

    it('reads the proposals again to take back a game they no longer hold', async () => {
      const [first, second, third] = [
        proposal('Hollow Knight'),
        proposal('Tunic'),
        proposal('Inside'),
      ];
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first, second], { total: 3 }),
      });

      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(first.game.game_id), null, 204);
      await harness.fixture.whenStable();
      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(second.game.game_id), null, 204);
      // Every game read was set aside, and one more is proposed: it is read.
      await server.answer(NEXT_GAMES, proposals([third], { total: 1 }));
      await harness.fixture.whenStable();
      expect(shown(screen)).toBe('Inside');

      screen.querySelector<HTMLButtonElement>('[data-undo-button]')!.click();
      await server.answer(aside(second.game.game_id), null, 204);
      // While the proposals are read again, the line stays and its button waits.
      await vi.waitFor(() =>
        expect(screen.querySelector('[data-undo-button]')?.getAttribute('aria-disabled')).toBe(
          'true',
        ),
      );
      await server.answer(NEXT_GAMES, proposals([second, third], { total: 2 }));
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-undo]')).toBeNull();
      expect(
        [...screen.querySelectorAll('[data-slot]')].map((each) => each.getAttribute('aria-label')),
      ).toEqual(['Tunic', 'Inside']);
    });

    it('reads the proposals again for a game taken back while they were being read', async () => {
      const [first, second] = [proposal('Hollow Knight'), proposal('Tunic')];
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first], { total: 2 }),
      });

      // The last game shown is set aside: the next ones are read, and it is taken back meanwhile.
      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(first.game.game_id), null, 204);
      const stale = await server.request(NEXT_GAMES);
      const undo = await vi.waitFor(() => {
        const button = screen.querySelector<HTMLButtonElement>('[data-undo-button]');
        expect(button).not.toBeNull();
        return button!;
      });
      undo.click();
      await server.answer(aside(first.game.game_id), null, 204);

      // The read on its way was answered before the game came back; the one after holds it.
      const fresh = await server.request(NEXT_GAMES);
      stale.flush(proposals([second], { total: 1 }));
      fresh.flush(proposals([first, second], { total: 2 }));
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-undo]')).toBeNull();
      expect(shown(screen)).toBe('Hollow Knight');
    });

    it('keeps the line that takes a game back when the proposals cannot be read again', async () => {
      const [first, second] = [proposal('Hollow Knight'), proposal('Tunic')];
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first], { total: 2 }),
      });

      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(first.game.game_id), null, 204);
      await server.answer(NEXT_GAMES, proposals([second], { total: 1 }));
      await harness.fixture.whenStable();

      screen.querySelector<HTMLButtonElement>('[data-undo-button]')!.click();
      await server.answer(aside(first.game.game_id), null, 204);
      await server.refuse(NEXT_GAMES, 503, 'database_unavailable');
      await harness.fixture.whenStable();

      expect(text(screen, '[data-undo] span')).toBe('Hollow Knight est mis de côté pour 30 jours.');
      expect(screen.querySelector('[data-undo-button]')?.getAttribute('aria-disabled')).toBeNull();
      expect(text(screen, '[data-aside-refused]')).toBe(
        'Le jeu est repris, mais les propositions n’ont pas pu être relues. Réessayez.',
      );
    });

    it('says when every proposal was set aside, and when a choice was not kept', async () => {
      const only = proposal('Hollow Knight');
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([only]),
      });

      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(only.game.game_id), null, 204);
      await harness.fixture.whenStable();
      expect(text(screen, '[data-empty="aside"] p')).toBe('Plus rien à proposer');
      // The key left with the game: the focus went to the line that takes it back.
      expect(document.activeElement).toBe(screen.querySelector('[data-undo-button]'));

      screen.querySelector<HTMLButtonElement>('[data-undo-button]')!.click();
      await server.refuse(aside(only.game.game_id), 503, 'database_unavailable');
      await harness.fixture.whenStable();
      expect(text(screen, '[data-aside-refused]')).toBe(
        'Votre choix n’a pas été enregistré. Réessayez.',
      );
      expect(screen.querySelector('[data-undo]')).not.toBeNull();

      // Taken back at last, the game is shown again and its key has the focus.
      screen.querySelector<HTMLButtonElement>('[data-undo-button]')!.click();
      await server.answer(aside(only.game.game_id), null, 204);
      await harness.fixture.whenStable();
      expect(shown(screen)).toBe('Hollow Knight');
      expect(document.activeElement).toBe(screen.querySelector('[data-set-aside]'));
    });

    it('reads the next proposals once every one read is set aside, and asks again when that fails', async () => {
      const [first, second] = [proposal('Hollow Knight'), proposal('Tunic')];
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first], { total: 2 }),
      });

      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(first.game.game_id), null, 204);
      await vi.waitFor(() =>
        expect(screen.querySelector('[data-next-game] [data-reading]')).not.toBeNull(),
      );
      await server.refuse(NEXT_GAMES, 503, 'database_unavailable');
      await harness.fixture.whenStable();

      // More are proposed: the block does not say that everything was set aside.
      expect(screen.querySelector('[data-empty="aside"]')).toBeNull();
      expect(text(screen, '[data-empty="unread"] p')).toBe(
        'Les propositions suivantes n’ont pas pu être lues.',
      );

      screen.querySelector<HTMLButtonElement>('[data-retry-more]')!.click();
      await server.answer(NEXT_GAMES, proposals([second], { total: 1 }));
      await harness.fixture.whenStable();

      expect(shown(screen)).toBe('Tunic');
      expect(document.activeElement).toBe(screen.querySelector('[data-set-aside]'));
    });

    it('says a game taken back is further down when the first proposals no longer hold it', async () => {
      const [first, second, third] = [
        proposal('Hollow Knight'),
        proposal('Tunic'),
        proposal('Inside'),
      ];
      const { harness, server, screen } = await open([linkedAccount()], {
        games: played(),
        nextGames: proposals([first, second], { total: 3 }),
      });

      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(first.game.game_id), null, 204);
      await harness.fixture.whenStable();
      screen.querySelector<HTMLButtonElement>('[data-set-aside]')!.click();
      await server.answer(aside(second.game.game_id), null, 204);
      await server.answer(NEXT_GAMES, proposals([third], { total: 1 }));
      await harness.fixture.whenStable();

      screen.querySelector<HTMLButtonElement>('[data-undo-button]')!.click();
      await server.answer(aside(second.game.game_id), null, 204);
      // Read again, the game is back past the first proposals the home reads.
      await server.answer(NEXT_GAMES, proposals([third], { total: 2 }));
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-undo]')).toBeNull();
      expect(shown(screen)).toBe('Inside');
      expect(text(screen, '[data-aside-refused]')).toBe(
        'Le jeu est repris parmi les propositions, plus bas : tous les records le montrent.',
      );
      expect(document.activeElement).toBe(screen.querySelector('[data-to-records]'));
    });

    it('asks for a coin while no taste is known, and still leads to the records', async () => {
      const { screen } = await open([linkedAccount()], { games: played() });

      expect(text(screen, '[data-empty="first"] p')).toBe('Insérez une pièce');
      expect(screen.querySelector('[data-to-records]')).not.toBeNull();
    });

    it('says the block in English too', async () => {
      const { harness, server, arrived } = await start('/', 'en');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      const nextGames = proposals([proposal('Hollow Knight')]);
      await library(server, STATS, played(), NO_HISTORY, NO_YEARS, false, [], nextGames);
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(text(screen, '[data-next-game] h2')).toBe('Next game');
      expect(text(screen, '[data-shown] [data-meta]')).toBe('Never launched · 12 h');
      expect(text(screen, '[data-shown] [data-like]')).toBe(
        'Like Hades (174 h) and Celeste (61 h).',
      );
      expect(features(screen)[0]).toBe('Souls-like');
    });
  });

  describe('the blocks made of the history', () => {
    const all = (screen: HTMLElement, selector: string) =>
      [...screen.querySelectorAll(selector)].map((each) =>
        each.textContent.replace(/\s+/g, ' ').trim(),
      );

    /** The years as the API counts them from the two days of readings below: 2026, about 4 h. */
    const synced = (): LibraryYears => ({
      years: [
        {
          year: 2026,
          seconds: 3 * 3600 + 55 * 60,
          source: 'readings',
          first_day: '2026-11-18',
          last_day: '2026-11-28',
          whole: false,
        },
      ],
    });

    /** A reviewed 2025 with the time the readings below show, then the syncs' part of 2026. */
    const past = (): LibraryYears => ({
      years: [reviewed(2025, 3 * 3600 + 55 * 60), ...synced().years],
    });

    /** A year of Steam's Year in Review: the whole of it. */
    const reviewed = (year: number, seconds: number): LibraryYears['years'][number] => ({
      year,
      seconds,
      source: 'review',
      first_day: `${year}-01-01`,
      last_day: `${year}-12-31`,
      whole: true,
    });

    /** Two days of readings over the small library, and a game that left it since. */
    function readings(games: LibraryGame[]): LibraryHistory {
      const id = (name: string) => games.find((each) => each.name === name)!.game_id;
      const [elden, portal] = [id('Elden Ring'), id('Portal 2')];
      return {
        tracking_since: '2026-11-18T10:05:00Z',
        days: [
          {
            date: '2026-11-20',
            games: [
              { game_id: elden, seconds: 2 * 3600 },
              { game_id: portal, seconds: 45 * 60 },
              { game_id: '00000000-0000-4000-8000-ffffffffffff', seconds: 10 * 60 },
            ],
          },
          { date: '2026-11-21', games: [{ game_id: elden, seconds: 3600 }] },
        ],
      };
    }

    it('draws only the whole years, and names the one counted in part', async () => {
      const games = played();
      const { screen } = await open([linkedAccount()], {
        games,
        history: readings(games),
        years: past(),
      });

      expect(all(screen, '[data-years] .label')).toEqual(['2025']);
      expect(text(screen, '[data-year="2025"] .said')).toBe('4 h');
      // 2026 is counted from the first sync only: not drawn, a part would read as the whole.
      expect(screen.querySelector('[data-year="2026"]')).toBeNull();
      expect(text(screen, '[data-years-reviewed]')).toBe(
        '2025 : d’après la rétrospective Steam, mois par mois.',
      );
      expect(text(screen, '[data-years-pending]')).toBe(
        '2026 : compté en partie seulement, montré une fois l’année entière connue.',
      );
      expect(screen.querySelector('[data-years-since]')).toBeNull();
    });

    it('draws no card while only the current year has time', async () => {
      const games = played();
      const { screen } = await open([linkedAccount()], {
        games,
        history: readings(games),
        years: synced(),
      });

      expect(screen.querySelector('[data-years]')).toBeNull();
    });

    it('names in each caption only the years it speaks of', async () => {
      const games = played();
      // 2023 has no review and the syncs covered it entirely; 2025 is not there at all.
      const { screen } = await open([linkedAccount()], {
        games,
        history: readings(games),
        years: {
          years: [
            reviewed(2022, 3600),
            { ...reviewed(2023, 1800), source: 'readings' },
            reviewed(2024, 7200),
            ...synced().years,
          ],
        },
      });

      expect(all(screen, '[data-years] .label')).toEqual(['2022', '2023', '2024']);
      expect(text(screen, '[data-years-reviewed]')).toBe(
        '2022, 2024 : d’après la rétrospective Steam, mois par mois.',
      );
      expect(text(screen, '[data-years-since]')).toBe(
        '2023 : compté jour par jour, à chaque synchronisation.',
      );
      expect(text(screen, '[data-years-pending]')).toBe(
        '2026 : compté en partie seulement, montré une fois l’année entière connue.',
      );
    });

    it('says nothing of the syncs nor of a year to come when every year is reviewed', async () => {
      const games = played();
      const { screen } = await open([linkedAccount()], {
        games,
        history: readings(games),
        years: {
          years: [reviewed(2025, 3600)],
        },
      });

      expect(text(screen, '[data-years-reviewed]')).toBe(
        '2025 : d’après la rétrospective Steam, mois par mois.',
      );
      expect(screen.querySelector('[data-years-since]')).toBeNull();
      expect(screen.querySelector('[data-years-pending]')).toBeNull();
    });

    it('says that the years could not be read, keeps the activity, and asks again', async () => {
      const { harness, server, arrived } = await start('/');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      const games = played();
      await server.answer('/library/stats', STATS);
      await server.answer(MAYBE_FINISHED, { games: [] });
      await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
      await server.answer(LIBRARY_FIRST_PAGE, {
        total: games.length,
        offset: 0,
        limit: 500,
        games,
      });
      await resumedRecord(server, games, false);
      await server.answer(HISTORY, readings(games));
      await server.refuse(YEARS, 503, 'database_unavailable');
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(text(screen, '[data-history-refused] rs-banner')).toBe(
        'La base de données ne répond pas. Réessayez dans un instant.',
      );
      expect(screen.querySelector('[data-years]')).toBeNull();
      expect(all(screen, '[data-activity] h3')).toHaveLength(2);

      screen.querySelector<HTMLButtonElement>('[data-history-refused] [data-retry]')!.click();
      await server.answer(YEARS, past());
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-history-refused]')).toBeNull();
      expect(text(screen, '[data-year="2025"] .said')).toBe('4 h');
    });

    it('names the most played games of a day, and the others on request', async () => {
      const games = ['Celeste', 'Elden Ring', 'Hades', 'Portal 2', 'Tunic', 'Inside'].map((name) =>
        game(name, { playtime_seconds: 3600 }),
      );
      const history: LibraryHistory = {
        tracking_since: '2026-11-18T10:05:00Z',
        days: [
          {
            date: '2026-11-21',
            games: games.map((each, index) => ({
              game_id: each.game_id,
              seconds: (6 - index) * 600,
            })),
          },
        ],
      };
      const { harness, screen } = await open([linkedAccount()], { games, history });

      expect(all(screen, '[data-day="2026-11-21"] [data-name]')).toEqual([
        'Celeste',
        'Elden Ring',
        'Hades',
        'Portal 2',
      ]);
      const others = screen.querySelector<HTMLButtonElement>(
        '[data-day="2026-11-21"] [data-others]',
      )!;
      expect(others.tagName).toBe('BUTTON');
      expect(others.textContent.trim()).toBe('et 2 autres jeux');

      others.click();
      await harness.fixture.whenStable();

      expect(all(screen, '[data-day="2026-11-21"] [data-name]')).toEqual([
        'Celeste',
        'Elden Ring',
        'Hades',
        'Portal 2',
        'Tunic',
        'Inside',
      ]);
      expect(screen.querySelector('[data-day="2026-11-21"] [data-others]')).toBeNull();
      expect(document.activeElement?.closest('[data-game]')?.getAttribute('data-game')).toBe(
        games[4]!.game_id,
      );
      expect(document.activeElement?.tagName).toBe('A');
    });

    it('lists the latest days played, the latest first, each game with its time', async () => {
      const games = played();
      const { screen } = await open([linkedAccount()], { games, history: readings(games) });

      expect(all(screen, '[data-activity] h3')).toEqual([
        'Samedi 21 novembre',
        'Vendredi 20 novembre',
      ]);
      expect(all(screen, '[data-day="2026-11-21"] [data-name]')).toEqual(['Elden Ring']);
      expect(all(screen, '[data-day="2026-11-21"] [data-playtime]')).toEqual(['1 h']);
      expect(all(screen, '[data-day="2026-11-21"] [data-total]')).toEqual(['142 h au total']);
      expect(all(screen, '[data-day="2026-11-20"] [data-name]')).toEqual([
        'Elden Ring',
        'Portal 2',
        'Un jeu qui n’est plus dans votre bibliothèque',
      ]);
      expect(all(screen, '[data-day="2026-11-20"] [data-playtime]')).toEqual([
        '2 h',
        '45 min',
        '10 min',
      ]);
      expect(screen.querySelector('[data-activity-empty]')).toBeNull();
      // A game still in the library leads to its page; the one that left it, nowhere.
      const rows = [...screen.querySelectorAll('[data-day="2026-11-20"] [data-game]')];
      const page = (row: Element) => `/games/${row.getAttribute('data-game')}`;
      expect(
        rows.map((row) => row.querySelector('a[data-name]')?.getAttribute('href') ?? null),
      ).toEqual([...rows.slice(0, 2).map(page), null]);
    });

    it('says when the tracking began while no day was played, and draws no year', async () => {
      const { screen } = await open([linkedAccount()], { games: played() });

      expect(text(screen, '[data-activity-since]')).toBe('Le suivi a commencé le 18 nov. 2026');
      expect(text(screen, '[data-activity-empty]')).toContain(
        'Steam ne donne pas le détail des sessions passées. respawn relève vos temps de jeu une fois par jour : ce que vous jouez s’affichera ici après la prochaine lecture.',
      );
      expect(screen.querySelector('[data-activity-note]')).toBeNull();
      expect(screen.querySelector('[data-years]')).toBeNull();
    });

    it('says that the history could not be read, keeps the other blocks, and asks again', async () => {
      const { harness, server, arrived } = await start('/');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      const games = played();
      await server.answer('/library/stats', STATS);
      await server.answer(MAYBE_FINISHED, { games: [] });
      await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
      await server.answer(LIBRARY_FIRST_PAGE, {
        total: games.length,
        offset: 0,
        limit: 500,
        games,
      });
      await resumedRecord(server, games, false);
      await server.refuse(HISTORY, 503, 'database_unavailable');
      await server.answer(YEARS, past());
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(text(screen, '[data-history-refused] rs-banner')).toBe(
        'La base de données ne répond pas. Réessayez dans un instant.',
      );
      expect(text(screen, '[data-ranking] h2')).toBe('Où est passé le temps');
      expect(screen.querySelector('[data-activity]')).toBeNull();
      // The years do not depend on the history: they are drawn all the same.
      expect(text(screen, '[data-year="2025"] .said')).toBe('4 h');

      screen.querySelector<HTMLButtonElement>('[data-history-refused] [data-retry]')!.click();
      await server.answer(HISTORY, readings(games));
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-history-refused]')).toBeNull();
      expect(all(screen, '[data-activity] h3')).toHaveLength(2);
    });

    it('asks both again when the history and the years could not be read', async () => {
      const { harness, server, arrived } = await start('/');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      const games = played();
      await server.answer('/library/stats', STATS);
      await server.answer(MAYBE_FINISHED, { games: [] });
      await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
      await server.answer(LIBRARY_FIRST_PAGE, {
        total: games.length,
        offset: 0,
        limit: 500,
        games,
      });
      await resumedRecord(server, games, false);
      await server.refuse(HISTORY, 503, 'database_unavailable');
      await server.refuse(YEARS, 503, 'database_unavailable');
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(screen.querySelectorAll('[data-history-refused]')).toHaveLength(1);
      expect(screen.querySelector('[data-years]')).toBeNull();
      expect(screen.querySelector('[data-activity]')).toBeNull();

      screen.querySelector<HTMLButtonElement>('[data-history-refused] [data-retry]')!.click();
      await server.answer(HISTORY, readings(games));
      await server.answer(YEARS, past());
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-history-refused]')).toBeNull();
      expect(text(screen, '[data-year="2025"] .said')).toBe('4 h');
      expect(all(screen, '[data-activity] h3')).toHaveLength(2);
    });

    it('reads the history again once a sync ended', async () => {
      const games = played();
      const { harness, server, screen } = await open([linkedAccount()], { games });
      expect(screen.querySelector('[data-activity-empty]')).not.toBeNull();

      screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
      (await server.request(SYNC)).flush(succeeded());
      await server.home([linkedAccount()]);
      await library(server, STATS, games, readings(games), past());
      await harness.fixture.whenStable();

      expect(all(screen, '[data-activity] h3')).toHaveLength(2);
      expect(text(screen, '[data-year="2025"] .said')).toBe('4 h');
    });

    it('shows the blocks made of the games while the history is awaited', async () => {
      const { harness, server, arrived } = await start('/');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      const games = played();
      await server.answer('/library/stats', STATS);
      await server.answer(MAYBE_FINISHED, { games: [] });
      await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
      await server.answer(LIBRARY_FIRST_PAGE, {
        total: games.length,
        offset: 0,
        limit: 500,
        games,
      });
      await resumedRecord(server, games, false);
      const history = await server.request(HISTORY);
      const years = await server.request(YEARS);
      await arrived;
      await server.shares();
      const screen = harness.fixture.nativeElement as HTMLElement;

      // Not `whenStable`: the history is still awaited, on purpose.
      await vi.waitFor(() =>
        expect(text(screen, '[data-ranking] h2')).toBe('Où est passé le temps'),
      );
      expect(screen.querySelector('[data-picks]')).not.toBeNull();
      expect(screen.querySelector('[data-history-awaited]')).not.toBeNull();
      expect(screen.querySelector('[data-years-awaited]')).not.toBeNull();
      expect(screen.querySelector('[data-activity]')).toBeNull();

      history.flush(readings(games));
      years.flush(past());
      await harness.fixture.whenStable();

      expect(screen.querySelector('[data-history-awaited]')).toBeNull();
      expect(screen.querySelector('[data-years-awaited]')).toBeNull();
      expect(screen.querySelector('[data-years]')).not.toBeNull();
      expect(all(screen, '[data-activity] h3')).toHaveLength(2);
    });

    it('does not say gone a game the history has before the games asked again do', async () => {
      const games = played();
      const { harness, server, screen } = await open([linkedAccount()], { games });
      const bought = game('Outer Wilds', { playtime_seconds: 3600 });
      const told: LibraryHistory = {
        tracking_since: '2026-11-18T10:05:00Z',
        days: [{ date: '2026-11-21', games: [{ game_id: bought.game_id, seconds: 3600 }] }],
      };

      screen.querySelector<HTMLButtonElement>('[data-sync-now]')!.click();
      (await server.request(SYNC)).flush(succeeded());
      await server.home([linkedAccount()]);
      await server.answer('/library/stats', STATS);
      await server.answer(MAYBE_FINISHED, { games: [] });
      await server.answer(NEXT_GAMES, NO_NEXT_GAMES);
      await server.answer(HISTORY, told);
      await server.answer(YEARS, NO_YEARS);
      const asked = await server.request(LIBRARY_FIRST_PAGE);

      // Not `whenStable`: the games are still awaited, on purpose.
      await vi.waitFor(() =>
        expect(all(screen, '[data-day="2026-11-21"] [data-name]')).toEqual(['Jeu sans nom']),
      );

      const now = [...games, bought];
      asked.flush({ total: now.length, offset: 0, limit: 500, games: now });
      await resumedRecord(server, now, false);
      await harness.fixture.whenStable();

      expect(all(screen, '[data-day="2026-11-21"] [data-name]')).toEqual(['Outer Wilds']);
    });

    it('says the history in English too', async () => {
      const { harness, server, arrived } = await start('/', 'en');
      await server.answer('/me', ACCOUNT);
      await server.home([linkedAccount()]);
      const games = played();
      await library(server, STATS, games, readings(games), {
        years: [reviewed(2025, 3600), ...synced().years],
      });
      await arrived;
      await server.shares();
      await harness.fixture.whenStable();
      const screen = harness.fixture.nativeElement as HTMLElement;

      expect(text(screen, '[data-years] h2')).toBe('Playtime per year');
      expect(text(screen, '[data-years-reviewed]')).toBe(
        '2025: from Steam’s Year in Review, month by month.',
      );
      expect(text(screen, '[data-years-pending]')).toBe(
        '2026: counted in part only, shown once the whole year is known.',
      );
      expect(text(screen, '[data-activity] h2')).toBe('Activity');
      expect(all(screen, '[data-activity] h3')[0]).toBe('Saturday, November 21');
      expect(all(screen, '[data-day="2026-11-21"] [data-total]')).toEqual(['142 h in all']);
      expect(text(screen, '[data-activity-note]')).toBe(
        'A day shows what was played on it when Steam says when, and otherwise what its reading found since the one before.',
      );
    });
  });
});

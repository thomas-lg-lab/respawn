import type { PriceHistory, Wishlist } from '@respawn/data';
import { TEST_LINKED_ACCOUNT } from '@respawn/data/testing';
import { ACCOUNT, start } from '@app/testing/app-testing';
import { told } from '@app/testing/linked-accounts';
import '../../layout/shell';
import './wishlist';

const list = (words = 'sort=fit') => `/wishlist?${words}&offset=0&limit=500`;

const game = (id: string, name: string, values: Partial<Wishlist['games'][number]> = {}) => ({
  id,
  name,
  priority: 0,
  added_at: null,
  price: null,
  score: null,
  reason: { features: [], like: [] },
  normally_seconds: null,
  unplayed: [],
  steam_os: null,
  ...values,
});

function wishlist(values: Partial<Wishlist> = {}): Wishlist {
  return {
    total: 2,
    wished: 2,
    offset: 0,
    limit: 500,
    read_at: '2026-12-27T06:00:00Z',
    country: 'FR',
    wish: null,
    games: [
      game('g-1', 'Hades II', {
        score: 0.92,
        normally_seconds: 22 * 3600,
        steam_os: 'unsupported',
        unplayed: [
          { game_id: 'g-7', name: 'Dead Cells', cover_source: null, normally_seconds: 15 * 3600 },
        ],
        reason: {
          features: [{ kind: 'genre', key: 'Roguelike', share: 0.6 }],
          like: [{ game_id: 'g-9', name: 'Hades', playtime_seconds: 60 * 3600 }],
        },
        price: {
          currency: 'EUR',
          final_cents: 2212,
          original_cents: 2950,
          discount_percent: 25,
          discount_ends_at: null,
          lowest_recent_cents: null,
          lowest_seen_cents: 2212,
          lowest_seen_at: null,
          since: null,
          free: false,
          read_at: '2026-12-27T06:00:00Z',
          review_percent: null,
          review_count: null,
        },
      }),
      game('g-2', 'Tunic'),
    ],
    ...values,
  };
}

const history: PriceHistory = {
  country: 'FR',
  periods: [
    {
      currency: 'EUR',
      final_cents: 2950,
      original_cents: 2950,
      discount_percent: 0,
      started_at: '2026-12-01T06:00:00Z',
      last_seen_at: '2026-12-20T06:00:00Z',
      ended_at: '2026-12-21T06:00:00Z',
    },
    {
      currency: 'EUR',
      final_cents: 2212,
      original_cents: 2950,
      discount_percent: 25,
      started_at: '2026-12-21T06:00:00Z',
      last_seen_at: '2026-12-27T06:00:00Z',
      ended_at: null,
    },
  ],
};

describe('Wishlist', () => {
  async function open(answer: Wishlist = wishlist(), path = '/wishlist', address = list()) {
    const { harness, server, arrived } = await start(path, 'fr');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    await server.answer(address, answer);
    await server.answer('/store-tags', { tags: [] });
    if (answer.games[0]) await server.answer(`/games/${answer.games[0].id}/prices`, history);
    await harness.fixture.whenStable();
    return { harness, server, screen: harness.fixture.nativeElement as HTMLElement };
  }

  const names = (screen: HTMLElement) =>
    [...screen.querySelectorAll('[data-list] [data-name]')].map((each) => each.textContent.trim());
  const card = (screen: HTMLElement) =>
    [...screen.querySelectorAll<HTMLElement>('[data-card]')].at(-1)!;

  beforeEach(() => localStorage.clear());

  it('lists the wished games closest to the taste first, and shows the first one’s card', async () => {
    const { screen } = await open();
    expect(names(screen)).toEqual(['Hades II', 'Tunic']);
    expect(screen.querySelector('[data-row="g-1"]')?.getAttribute('aria-current')).toBe('true');
    expect(screen.querySelector('[data-row="g-1"] [data-lowest]')?.textContent.trim()).toBe(
      'Au plus bas',
    );
    const shown = card(screen);
    expect(shown.querySelector('[data-card-name]')?.textContent.trim()).toBe('Hades II');
    expect(shown.querySelector('[data-card-lowest]')?.textContent.trim()).toBe(
      'Jamais vu moins cher',
    );
    expect(shown.querySelector('[data-chart]')).not.toBeNull();
    expect(shown.querySelector('[data-card-reason]')?.textContent).toContain('Comme Hades');
  });

  it('shows the games already owned that are close to it, and none when there are none', async () => {
    const { screen, server, harness } = await open();
    const shown = card(screen);
    expect(shown.querySelector('[data-card-length]')?.textContent.trim()).toBe(
      'Environ 22 h pour le finir',
    );
    const unplayed = shown.querySelector('[data-card-unplayed]')!;
    expect(unplayed.querySelector('h3')?.textContent).toBe('Déjà à vous, jamais lancés');
    expect(unplayed.querySelector('a')?.getAttribute('href')).toBe('/games/g-7');
    expect(unplayed.querySelector('li')?.textContent).toContain('Environ 15 h pour le finir');

    screen.querySelector<HTMLButtonElement>('[data-row="g-2"]')!.click();
    await server.answer('/games/g-2/prices', { country: 'FR', periods: [] });
    await harness.fixture.whenStable();
    expect(card(screen).querySelector('[data-card-unplayed]')).toBeNull();
    expect(card(screen).querySelector('[data-card-length]')).toBeNull();
  });

  it('says whether the game runs on SteamOS, and nothing while Steam has not rated it', async () => {
    const { screen, server, harness } = await open();
    expect(card(screen).querySelector('[data-card-steamos]')?.textContent.trim()).toBe(
      'Non compatible SteamOS',
    );

    screen.querySelector<HTMLButtonElement>('[data-row="g-2"]')!.click();
    await server.answer('/games/g-2/prices', { country: 'FR', periods: [] });
    await harness.fixture.whenStable();
    expect(card(screen).querySelector('[data-card-steamos]')).toBeNull();
  });

  it('shows another game’s card once it is picked', async () => {
    const { screen, server, harness } = await open();
    screen.querySelector<HTMLButtonElement>('[data-row="g-2"]')!.click();
    await server.answer('/games/g-2/prices', { country: 'FR', periods: [] });
    await harness.fixture.whenStable();
    const shown = card(screen);
    expect(shown.querySelector('[data-card-name]')?.textContent.trim()).toBe('Tunic');
    expect(shown.querySelector('[data-card-apart]')).not.toBeNull();
    expect(shown.querySelector('[data-chart]')).toBeNull();
  });

  it('asks for the order the address keeps', async () => {
    const { screen } = await open(wishlist(), '/wishlist?sort=discount', list('sort=discount'));
    expect(screen.querySelector('[data-sort="discount"]')?.getAttribute('aria-pressed')).toBe(
      'true',
    );
  });

  it('says a wishlist not read yet apart from one that holds no game', async () => {
    const { screen } = await open(wishlist({ total: 0, wished: 0, games: [], read_at: null }));
    expect(screen.querySelector('[data-empty="unread"]')).not.toBeNull();
  });

  it.each([
    ['unread', { read_at: null, wished: 0 }],
    ['none', { wished: 0 }],
    ['wish', { wished: 2 }],
  ])('says what an empty answer to a wish means: %s', async (kind, values) => {
    const { screen } = await open(
      wishlist({ total: 0, games: [], ...values }),
      '/wishlist?q=puzzle',
      `${list()}&q=puzzle`,
    );
    expect(screen.querySelector(`[data-empty="${kind}"]`)).not.toBeNull();
  });

  it('reads a wishlist longer than one answer to its end', async () => {
    const { harness, server, arrived } = await start('/wishlist', 'fr');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    await server.answer(list(), wishlist({ total: 501, wished: 501 }));
    await server.answer(
      '/wishlist?sort=fit&offset=500&limit=500',
      wishlist({ total: 501, wished: 501, games: [game('g-501', 'Celeste')] }),
    );
    await server.answer('/store-tags', { tags: [] });
    await server.answer('/games/g-1/prices', history);
    await harness.fixture.whenStable();
    expect(names(harness.fixture.nativeElement as HTMLElement)).toEqual([
      'Hades II',
      'Tunic',
      'Celeste',
    ]);
  });
});

import { TestBed } from '@angular/core/testing';
import { QueryClient } from '@tanstack/angular-query';
import { type Member, type MemberGame, memberKeys } from '@respawn/data';
import { TEST_ACCOUNT, TEST_LINKED_ACCOUNT } from '@respawn/data/testing';
import { start, text } from '@app/testing/app-testing';
import { told } from '@app/testing/linked-accounts';
import { ago } from '@app/testing/games';
import '../../layout/shell';
import './member';

const HOUR = 3600;
const PAGE = '/members/sam/library?sort=name&offset=0&limit=500';

const SAM: Member = {
  account_id: 'sam',
  display_name: 'Sam',
  library: true,
  opinions: true,
  activity: true,
};

function game(name: string, more: Partial<MemberGame> = {}): MemberGame {
  return {
    game_id: name.toLowerCase().replace(/\W/g, '-'),
    name,
    stores: ['steam'],
    playtime_seconds: null,
    recent_playtime_seconds: null,
    last_played_at: null,
    genres: [],
    themes: [],
    normally_seconds: null,
    store_tags: [],
    status: null,
    endless_since: null,
    favourite_since: null,
    ...more,
  };
}

const GAMES = [
  game('Celeste', { playtime_seconds: 2 * HOUR }),
  game('Hades', {
    playtime_seconds: 100 * HOUR,
    last_played_at: ago(3),
    status: { value: 'finished', set_by: 'hand', since: ago(3) },
    favourite_since: ago(10),
  }),
];

describe('Member', () => {
  async function open(
    answer: (server: Awaited<ReturnType<typeof start>>['server']) => Promise<void>,
  ) {
    const { harness, server, arrived, screen } = await start('/members/sam');
    await server.answer('/me', TEST_ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    await answer(server);
    await harness.fixture.whenStable();
    return { harness, server, screen };
  }

  beforeEach(() => localStorage.clear());

  it("shows the member's games with what they share, and names the screen after them", async () => {
    const { server, screen } = await open((server) =>
      server.answer(PAGE, { member: SAM, total: 2, offset: 0, limit: 500, games: GAMES }),
    );

    expect(text(screen, 'h1')).toBe('Sam');
    expect(document.title).toContain('Sam');
    expect(text(screen, '[data-count]')).toBe('2 jeux');
    const hades = screen.querySelector('[data-game="hades"]')!;
    expect(text(hades, '[data-playtime]')).toBe('100 h');
    expect(text(hades, '[data-status]')).toBe('Fini');
    expect(text(hades, '[data-played]')).toBe('Joué il y a 3 jours');
    expect(hades.querySelector('rs-ribbon')).not.toBeNull();
    // Nothing to press: no link, no button.
    expect(screen.querySelector('[data-game] a, [data-game] button')).toBeNull();
    expect(screen.querySelector('[aria-current="true"]')?.textContent.trim()).toBe('Membres');
    server.http.verify();
  });

  it('puts the most played first when asked', async () => {
    const { harness, server, screen } = await open((server) =>
      server.answer(PAGE, { member: SAM, total: 2, offset: 0, limit: 500, games: GAMES }),
    );
    const names = () =>
      [...screen.querySelectorAll('[data-name]')].map((each) => each.textContent.trim());

    expect(names()).toEqual(['Celeste', 'Hades']);
    const sort = screen.querySelector<HTMLSelectElement>('[data-sort]')!;
    sort.value = 'playtime';
    sort.dispatchEvent(new Event('change'));
    await harness.fixture.whenStable();
    expect(names()).toEqual(['Hades', 'Celeste']);
    server.http.verify();
  });

  it('says so when the member does not share their library, without a retry', async () => {
    const { server, screen } = await open((server) => server.refuse(PAGE, 404, 'unknown_member'));

    expect(text(screen, 'h1')).toBe('Rien à voir ici');
    expect(text(screen, '[data-unknown]')).toBe(
      'Ce membre ne partage pas sa bibliothèque avec vous, ou plus.',
    );
    expect(screen.querySelector('rs-query-failure')).toBeNull();
    server.http.verify();
  });

  it('stops showing the games once the member no longer shares them', async () => {
    const { harness, server, screen } = await open((server) =>
      server.answer(PAGE, { member: SAM, total: 2, offset: 0, limit: 500, games: GAMES }),
    );

    void TestBed.inject(QueryClient).refetchQueries({ queryKey: memberKeys.library('sam') });
    await server.refuse(PAGE, 404, 'unknown_member');
    await harness.fixture.whenStable();

    expect(text(screen, 'h1')).toBe('Rien à voir ici');
    expect(screen.querySelector('[data-game]')).toBeNull();
    expect(document.title).toMatch(/^Un membre/);
    server.http.verify();
  });

  it('says another failure with a retry, and keeps a heading', async () => {
    const { harness, server, screen } = await open((server) =>
      server.refuse(PAGE, 500, 'internal_error'),
    );

    expect(screen.querySelector('h1')).not.toBeNull();
    screen.querySelector<HTMLButtonElement>('rs-query-failure button')!.click();
    await server.answer(PAGE, { member: SAM, total: 2, offset: 0, limit: 500, games: GAMES });
    await harness.fixture.whenStable();
    expect(screen.querySelectorAll('[data-game]')).toHaveLength(2);
    server.http.verify();
  });
});

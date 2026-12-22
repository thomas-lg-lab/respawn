import { Location } from '@angular/common';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { type NextGames, type SetAside, libraryKeys } from '@respawn/data';
import { QueryClient } from '@tanstack/angular-query';
import { TEST_LINKED_ACCOUNT } from '@respawn/data/testing';
import type { Language } from '@app/i18n/language';
import { ACCOUNT, api, start, text } from '@app/testing/app-testing';
import { game } from '@app/testing/games';
import { told } from '@app/testing/linked-accounts';
import { PROPOSAL_TAGS, proposal, proposals } from '@app/testing/next-games';
import '../../layout/shell';
import './next-games';

type Server = ReturnType<typeof api>;

/** The first proposals, as the page asks for them; more of them, or kept by time, when said. */
const part = (words = '', limit = 10) => `/library/next-games?offset=0&limit=${limit}${words}`;
const SET_ASIDE = '/library/set-aside';
const NONE_ASIDE: SetAside = { games: [] };
const aside = (id: string) => `/games/${id}/set-aside`;

/** Three proposals, the second one to resume. */
function three(): NextGames {
  return proposals(
    [
      proposal('Hollow Knight', { score: 0.8421 }),
      proposal('Hades', {
        kind: 'paused',
        score: 0.7,
        values: { playtime_seconds: 7 * 3600, normally_seconds: 49 * 3600 },
      }),
      proposal('Tunic', { score: 0.61 }),
    ],
    { total: 3 },
  );
}

describe('Next games', () => {
  /** Opens the records page, signed in, the API proposing these games and these set aside. */
  async function open(
    nextGames: NextGames | null = three(),
    setAside: SetAside = NONE_ASIDE,
    {
      path = '/next-games',
      language = 'fr',
      address = part(),
    }: { path?: string; language?: Language; address?: string } = {},
  ) {
    const { harness, server, arrived } = await start(path, language);
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    if (nextGames) await server.answer(address, nextGames);
    else await server.refuse(address, 503, 'database_unavailable');
    await server.answer(SET_ASIDE, setAside);
    if (nextGames?.games.length) await server.answer('/store-tags', { tags: PROPOSAL_TAGS });
    await harness.fixture.whenStable();
    return { harness, server, screen: harness.fixture.nativeElement as HTMLElement };
  }

  const names = (screen: HTMLElement) =>
    [...screen.querySelectorAll('[data-row] [data-name]')].map((each) => each.textContent.trim());
  const rowButton = (screen: HTMLElement, at: number) =>
    screen.querySelectorAll<HTMLButtonElement>('[data-row-button]')[at]!;
  const expanded = (screen: HTMLElement) =>
    [...screen.querySelectorAll('[data-row-button]')].map((each) =>
      each.getAttribute('aria-expanded'),
    );
  const chip = (screen: HTMLElement, time: string) =>
    screen.querySelector<HTMLButtonElement>(`[data-time="${time}"]`)!;
  /** Answers a write about a game, then the list of the games set aside, asked again after it. */
  async function written(server: Server, path: string, method: string, setAside = NONE_ASIDE) {
    const request = await server.request(path);
    expect(request.request.method).toBe(method);
    request.flush(null, { status: 204, statusText: '' });
    await server.answer(SET_ASIDE, setAside);
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => api().http.verify());

  it('ranks the proposals with their score, the first one open on why it is proposed', async () => {
    const { screen } = await open();

    expect(text(screen, 'h1')).toBe('Prochain jeu');
    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
    expect(text(screen, '[data-row] [data-score]')).toBe('Score : 000842');
    expect(screen.querySelectorAll('[data-resume]')).toHaveLength(1);
    expect(text(screen, '[data-resume]')).toBe('Reprendre');
    expect(expanded(screen)).toEqual(['true', 'false', 'false']);
    expect(screen.querySelectorAll('[data-detail]')).toHaveLength(1);
    expect(text(screen, '[data-detail] [data-like]')).toBe(
      'Comme Hades (174 h) et Celeste (61 h).',
    );
    expect(screen.querySelector('[data-more]')).toBeNull();
  });

  it('opens one line at a time, and closes the one open', async () => {
    const { harness, screen } = await open();

    rowButton(screen, 1).click();
    await harness.fixture.whenStable();
    expect(expanded(screen)).toEqual(['false', 'true', 'false']);
    expect(text(screen, '[data-detail] [data-meta]')).toBe('Reprendre · 7 h sur 49 h');

    rowButton(screen, 1).click();
    await harness.fixture.whenStable();
    expect(expanded(screen)).toEqual(['false', 'false', 'false']);
    expect(screen.querySelector('[data-detail]')).toBeNull();
  });

  it('keeps the games by the time one has, and keeps that time in the address', async () => {
    const { harness, server, screen } = await open();
    expect(chip(screen, 'all').getAttribute('aria-pressed')).toBe('true');

    chip(screen, 'short').click();
    await server.answer(part('&length=short'), proposals([proposal('Inside')]));
    await harness.fixture.whenStable();
    expect(names(screen)).toEqual(['Inside']);
    expect(chip(screen, 'short').getAttribute('aria-pressed')).toBe('true');
    expect(TestBed.inject(Location).path()).toBe('/next-games?time=short');

    chip(screen, 'weeks').click();
    await server.answer(part('&length=medium&length=long'), proposals([]));
    await harness.fixture.whenStable();
    expect(text(screen, '[data-empty="none"]')).toContain('Aucun record');

    chip(screen, 'resume').click();
    await server.answer(part('&kind=paused'), proposals([proposal('Hades', { kind: 'paused' })]));
    await harness.fixture.whenStable();
    expect(names(screen)).toEqual(['Hades']);
  });

  /** Types a wish in the field and sends it. */
  function wishFor(screen: HTMLElement, words: string) {
    const field = screen.querySelector<HTMLInputElement>('[data-wish] input')!;
    field.value = words;
    field.dispatchEvent(new Event('input'));
    screen.querySelector<HTMLButtonElement>('form[role="search"] button[type="submit"]')!.click();
  }

  it('finds the games one feels like playing, keeps the wish in the address and says what it understood', async () => {
    const { harness, server, screen } = await open();

    wishFor(screen, '  souls court zorglub ');
    await server.answer(part('&q=souls+court+zorglub'), {
      ...proposals([proposal('Hollow Knight')]),
      wish: {
        understood: [
          { words: 'souls', features: [{ kind: 'store_tag', key: 'steam:29482' }], length: null },
          { words: 'court', features: [], length: 'short' },
        ],
        unknown: ['zorglub'],
      },
    });
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hollow Knight']);
    expect(TestBed.inject(Location).path()).toBe('/next-games?q=souls%20court%20zorglub');
    expect(text(screen, '[data-term="souls"]')).toBe('souls (De type Souls)');
    expect(text(screen, '[data-term="court"]')).toBe('court (une soirée ou quelques-unes)');
    expect(text(screen, '[data-unknown]')).toBe('Pas compris, laissé de côté : zorglub');
  });

  it('says when nothing answers the wish, and brings the proposals back once it is emptied', async () => {
    const { harness, server, screen } = await open(
      {
        ...proposals([]),
        wish: { understood: [{ words: 'course', features: [], length: null }], unknown: [] },
      },
      NONE_ASIDE,
      { path: '/next-games?q=course', address: part('&q=course') },
    );
    expect(screen.querySelector<HTMLInputElement>('[data-wish] input')!.value).toBe('course');
    expect(text(screen, '[data-term="course"]')).toBe('course (rien dans votre bibliothèque)');
    expect(text(screen, '[data-empty="wish"]')).toContain('Aucun jeu à jouer');

    wishFor(screen, '');
    await server.answer(part(), three());
    await server.answer('/store-tags', { tags: PROPOSAL_TAGS });
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
    expect(TestBed.inject(Location).path()).toBe('/next-games');
    expect(screen.querySelector('[data-understood]')).toBeNull();
  });

  it('asks for no more of a wish than the API reads, and lets no more be typed', async () => {
    const { screen } = await open(
      { ...proposals([]), wish: { understood: [], unknown: ['a'.repeat(200)] } },
      NONE_ASIDE,
      { path: `/next-games?q=${'a'.repeat(250)}`, address: part(`&q=${'a'.repeat(200)}`) },
    );
    expect(screen.querySelector<HTMLInputElement>('[data-wish] input')!.maxLength).toBe(200);
  });

  it('opens on the time the address says', async () => {
    const { screen } = await open(proposals([proposal('Inside')]), NONE_ASIDE, {
      path: '/next-games?time=short',
      address: part('&length=short'),
    });

    expect(chip(screen, 'short').getAttribute('aria-pressed')).toBe('true');
    expect(names(screen)).toEqual(['Inside']);
  });

  it('shows ten more on request, the ones shown staying', async () => {
    const first = Array.from({ length: 10 }, (_, at) => proposal(`Game ${at + 1}`));
    const { harness, server, screen } = await open(proposals(first, { total: 12 }));

    screen.querySelector<HTMLButtonElement>('[data-more]')!.click();
    expect(names(screen)).toHaveLength(10);
    const more = [...first, proposal('Game 11'), proposal('Game 12')];
    await server.answer(part('', 20), proposals(more, { total: 12, limit: 20 }));
    await harness.fixture.whenStable();

    expect(names(screen)).toHaveLength(12);
    expect(screen.querySelector('[data-more]')).toBeNull();
    // The button left with the last ones: the focus went to the first line it brought.
    expect(document.activeElement).toBe(rowButton(screen, 10));
  });

  it('shows a hundred at most, the most the API gives in one answer', async () => {
    const all = Array.from({ length: 100 }, (_, at) => proposal(`Game ${at + 1}`));
    const { harness, server, screen } = await open(proposals(all.slice(0, 10), { total: 150 }));

    for (let limit = 20; limit <= 100; limit += 10) {
      screen.querySelector<HTMLButtonElement>('[data-more]')!.click();
      await server.answer(part('', limit), proposals(all.slice(0, limit), { total: 150, limit }));
      await vi.waitFor(() => expect(names(screen)).toHaveLength(limit));
      await harness.fixture.whenStable();
    }

    expect(screen.querySelector('[data-more]')).toBeNull();
  });

  it('sets a game aside: its line stays, struck, with the focus, and the next one opens', async () => {
    const proposed = three();
    const first = proposed.games[0]!.game;
    const { harness, server, screen } = await open(proposed);

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const until = { game: first, set_at: '2026-12-04T10:00:00Z', until: '2027-01-03T10:00:00Z' };
    await written(server, aside(first.game_id), 'PUT', { games: [until] });
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hades', 'Tunic']);
    const line = `[data-undo="${first.game_id}"]`;
    expect(screen.querySelector('[data-table] > *')?.getAttribute('data-undo')).toBe(first.game_id);
    expect(text(screen, `${line} [data-rank]`)).toBe('01');
    expect(text(screen, `${line} s`)).toBe('Hollow Knight');
    expect(text(screen, `${line} [data-until]`)).toBe('Mis de côté jusqu’au 3 janv. 2027');
    expect(screen.querySelector(`${line} button`)?.getAttribute('aria-label')).toBe(
      'Annuler\u00a0: reprendre Hollow Knight',
    );
    const described = screen.querySelector(`${line} button`)?.getAttribute('aria-describedby');
    expect(text(screen, `#${described}`)).toBe('Mis de côté jusqu’au 3 janv. 2027');
    expect(
      [...screen.querySelectorAll('[data-row] [data-rank]')].map((each) => each.textContent.trim()),
    ).toEqual(['02', '03']);
    expect(document.activeElement).toBe(screen.querySelector(`${line} button`));
    expect(expanded(screen)).toEqual(['true', 'false']);
    expect(text(screen, '[data-set-aside-list] [data-aside] a')).toBe('Hollow Knight');

    screen.querySelector<HTMLButtonElement>(`[data-undo="${first.game_id}"] button`)!.click();
    await written(server, aside(first.game_id), 'DELETE');
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
    expect(expanded(screen)).toEqual(['true', 'false', 'false']);
    expect(document.activeElement).toBe(rowButton(screen, 0));
    expect(screen.querySelector('[data-set-aside-list]')).toBeNull();
  });

  it('keeps a line for each game set aside, and takes one back without the other', async () => {
    const proposed = three();
    const [first, second] = proposed.games.map((each) => each.game);
    const { harness, server, screen } = await open(proposed);

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    await written(server, aside(first!.game_id), 'PUT');
    await harness.fixture.whenStable();
    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    await written(server, aside(second!.game_id), 'PUT');
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Tunic']);
    expect(
      [...screen.querySelectorAll('[data-undo]')].map((each) => each.getAttribute('data-undo')),
    ).toEqual([first!.game_id, second!.game_id]);
    expect(expanded(screen)).toEqual(['true']);

    screen.querySelector<HTMLButtonElement>(`[data-undo="${first!.game_id}"] button`)!.click();
    await written(server, aside(first!.game_id), 'DELETE');
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hollow Knight', 'Tunic']);
    expect(
      [...screen.querySelectorAll('[data-undo]')].map((each) => each.getAttribute('data-undo')),
    ).toEqual([second!.game_id]);
    expect(screen.querySelector('[data-table] > :nth-child(2)')?.getAttribute('data-undo')).toBe(
      second!.game_id,
    );
    expect(document.activeElement).toBe(rowButton(screen, 0));
  });

  it('leaves no line in the table of a chip picked while a game was being set aside', async () => {
    const proposed = three();
    const first = proposed.games[0]!.game;
    const { harness, server, screen } = await open(proposed);

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    chip(screen, 'short').click();
    await server.answer(
      part('&length=short'),
      proposals([proposed.games[0]!, proposal('Inside')], { total: 2 }),
    );
    await written(server, aside(first.game_id), 'PUT');
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-undo]')).toBeNull();
    expect(names(screen)).toEqual(['Inside']);
  });

  it('shows a game taken back in the table of a chip picked while it was read again', async () => {
    const proposed = three();
    const first = proposed.games[0]!.game;
    const celeste = game('Celeste');
    const earlier = {
      game: celeste,
      set_at: '2026-12-01T10:00:00Z',
      until: '2026-12-31T10:00:00Z',
    };
    const { harness, server, screen } = await open(proposed, { games: [earlier] });

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const until = { game: first, set_at: '2026-12-04T10:00:00Z', until: '2027-01-03T10:00:00Z' };
    await written(server, aside(first.game_id), 'PUT', { games: [until, earlier] });
    await harness.fixture.whenStable();
    // Another game is put back: the proposals are read again without the first.
    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${celeste.game_id}"] [data-put-back]`)!
      .click();
    const back = await server.request(aside(celeste.game_id));
    back.flush(null, { status: 204, statusText: '' });
    const without = proposals([proposal('Celeste'), ...proposed.games.slice(1)], { total: 3 });
    await server.answer(part(), without);
    await server.answer(SET_ASIDE, { games: [until] });
    await harness.fixture.whenStable();

    // Taken back, the proposals are read again; another chip is picked meanwhile.
    screen.querySelector<HTMLButtonElement>(`[data-undo="${first.game_id}"] button`)!.click();
    await written(server, aside(first.game_id), 'DELETE');
    chip(screen, 'short').click();
    await server.answer(part(), proposals([proposed.games[0]!, ...without.games], { total: 4 }));
    await server.answer(
      part('&length=short'),
      proposals([proposed.games[0]!, proposal('Inside')], { total: 2 }),
    );
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-undo]')).toBeNull();
    expect(names(screen)).toEqual(['Hollow Knight', 'Inside']);
  });

  it('says when a choice was not kept, and keeps the line', async () => {
    const proposed = three();
    const { harness, server, screen } = await open(proposed);

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    await server.refuse(aside(proposed.games[0]!.game.game_id), 503, 'database_unavailable');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-refused]')).toBe('Votre choix n’a pas été enregistré. Réessayez.');
    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
  });

  it('keeps the table as it was when putting a game back is refused', async () => {
    const proposed = three();
    const first = proposed.games[0]!.game;
    const { harness, server, screen } = await open(proposed);

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const until = { game: first, set_at: '2026-12-04T10:00:00Z', until: '2027-01-03T10:00:00Z' };
    await written(server, aside(first.game_id), 'PUT', { games: [until] });
    await harness.fixture.whenStable();

    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${first.game_id}"] [data-put-back]`)!
      .click();
    await server.refuse(aside(first.game_id), 503, 'database_unavailable');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-refused]')).toBe('Votre choix n’a pas été enregistré. Réessayez.');
    expect(names(screen)).toEqual(['Hades', 'Tunic']);
    expect(screen.querySelector(`[data-undo="${first.game_id}"]`)).not.toBeNull();
  });

  it('keeps the line that takes a game back when the proposals are read again without it', async () => {
    const proposed = three();
    const first = proposed.games[0]!.game;
    const celeste = game('Celeste');
    const earlier = {
      game: celeste,
      set_at: '2026-12-01T10:00:00Z',
      until: '2026-12-31T10:00:00Z',
    };
    const { harness, server, screen } = await open(proposed, { games: [earlier] });

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const until = { game: first, set_at: '2026-12-04T10:00:00Z', until: '2027-01-03T10:00:00Z' };
    await written(server, aside(first.game_id), 'PUT', { games: [until, earlier] });
    await harness.fixture.whenStable();

    // Another game is put back: the proposals are read again, and no longer hold the first.
    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${celeste.game_id}"] [data-put-back]`)!
      .click();
    const back = await server.request(aside(celeste.game_id));
    back.flush(null, { status: 204, statusText: '' });
    const without = proposals([proposal('Celeste'), ...proposed.games.slice(1)], { total: 3 });
    await server.answer(part(), without);
    await server.answer(SET_ASIDE, { games: [until] });
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-table] > *')?.getAttribute('data-undo')).toBe(first.game_id);
    expect(names(screen)).toEqual(['Celeste', 'Hades', 'Tunic']);

    // Taken back, it is read again with the others, and its line comes back open.
    screen.querySelector<HTMLButtonElement>(`[data-undo="${first.game_id}"] button`)!.click();
    const undone = await server.request(aside(first.game_id));
    undone.flush(null, { status: 204, statusText: '' });
    await server.answer(SET_ASIDE, NONE_ASIDE);
    // While the proposals are read again, the line stays and its button waits.
    await vi.waitFor(() =>
      expect(
        screen
          .querySelector(`[data-undo="${first.game_id}"] button`)
          ?.getAttribute('aria-disabled'),
      ).toBe('true'),
    );
    await server.answer(part(), proposals([proposed.games[0]!, ...without.games], { total: 4 }));
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-undo]')).toBeNull();
    expect(names(screen)).toEqual(['Hollow Knight', 'Celeste', 'Hades', 'Tunic']);
    expect(document.activeElement).toBe(rowButton(screen, 0));
  });

  it('keeps the line that takes a game back when the proposals cannot be read again', async () => {
    const proposed = three();
    const first = proposed.games[0]!.game;
    const celeste = game('Celeste');
    const earlier = {
      game: celeste,
      set_at: '2026-12-01T10:00:00Z',
      until: '2026-12-31T10:00:00Z',
    };
    const { harness, server, screen } = await open(proposed, { games: [earlier] });

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const until = { game: first, set_at: '2026-12-04T10:00:00Z', until: '2027-01-03T10:00:00Z' };
    await written(server, aside(first.game_id), 'PUT', { games: [until, earlier] });
    await harness.fixture.whenStable();
    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${celeste.game_id}"] [data-put-back]`)!
      .click();
    const back = await server.request(aside(celeste.game_id));
    back.flush(null, { status: 204, statusText: '' });
    await server.answer(part(), proposals([proposal('Celeste'), ...proposed.games.slice(1)]));
    await server.answer(SET_ASIDE, { games: [until] });
    await harness.fixture.whenStable();

    screen.querySelector<HTMLButtonElement>(`[data-undo="${first.game_id}"] button`)!.click();
    const undone = await server.request(aside(first.game_id));
    undone.flush(null, { status: 204, statusText: '' });
    await server.answer(SET_ASIDE, NONE_ASIDE);
    await server.refuse(part(), 503, 'database_unavailable');
    await harness.fixture.whenStable();

    const line = screen.querySelector(`[data-undo="${first.game_id}"]`);
    expect(line).not.toBeNull();
    expect(line?.querySelector('button')?.getAttribute('aria-disabled')).toBeNull();
    expect(text(screen, '[data-refused]')).toBe(
      'Le jeu est repris, mais les propositions n’ont pas pu être relues. Réessayez.',
    );
    expect(names(screen)).toEqual(['Celeste', 'Hades', 'Tunic']);
  });

  it('reads ten more until a game taken back is there, when it is past the table', async () => {
    const first = Array.from({ length: 10 }, (_, at) => proposal(`Game ${at + 1}`));
    const taken = first[0]!.game;
    const celeste = proposal('Celeste');
    const earlier = {
      game: celeste.game,
      set_at: '2026-12-01T10:00:00Z',
      until: '2026-12-31T10:00:00Z',
    };
    const { harness, server, screen } = await open(proposals(first, { total: 12 }), {
      games: [earlier],
    });

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const until = { game: taken, set_at: '2026-12-04T10:00:00Z', until: '2027-01-03T10:00:00Z' };
    await written(server, aside(taken.game_id), 'PUT', { games: [until, earlier] });
    await harness.fixture.whenStable();

    // Another game is put back, ahead of the one set aside, which the table no longer holds.
    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${celeste.game.game_id}"] [data-put-back]`)!
      .click();
    (await server.request(aside(celeste.game.game_id))).flush(null, {
      status: 204,
      statusText: '',
    });
    const ahead = [celeste, ...first.slice(1)];
    await server.answer(part(), proposals(ahead, { total: 12 }));
    await server.answer(SET_ASIDE, { games: [until] });
    await harness.fixture.whenStable();

    screen.querySelector<HTMLButtonElement>(`[data-undo="${taken.game_id}"] button`)!.click();
    await written(server, aside(taken.game_id), 'DELETE');
    await server.answer(part(), proposals(ahead, { total: 13 }));
    const rest = [first[0]!, proposal('Game 11'), proposal('Game 12')];
    await server.answer(part('', 20), proposals([...ahead, ...rest], { total: 13, limit: 20 }));
    await vi.waitFor(() => expect(screen.querySelector('[data-undo]')).toBeNull());
    await harness.fixture.whenStable();

    expect(names(screen)[10]).toBe('Game 1');
    expect(expanded(screen)[10]).toBe('true');
    expect(document.activeElement).toBe(rowButton(screen, 10));
  });

  it('offers to take a game back when the table was read again while it was set aside', async () => {
    const first = Array.from({ length: 10 }, (_, at) => proposal(`Game ${at + 1}`));
    const setAsideOne = first[0]!.game;
    const { harness, server, screen } = await open(proposals(first, { total: 12 }));

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    const put = await server.request(aside(setAsideOne.game_id));
    // More are asked for before the answer: they come without the game set aside.
    screen.querySelector<HTMLButtonElement>('[data-more]')!.click();
    const more = await server.request(part('', 20));
    put.flush(null, { status: 204, statusText: '' });
    await server.answer(SET_ASIDE, NONE_ASIDE);
    const rest = [...first.slice(1), proposal('Game 11')];
    more.flush(proposals(rest, { total: 11, limit: 20 }));
    await vi.waitFor(() => expect(names(screen)[0]).toBe('Game 2'));
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-table] > *')?.getAttribute('data-undo')).toBe(
      setAsideOne.game_id,
    );
    expect(expanded(screen)[0]).toBe('true');
    expect(names(screen)[0]).toBe('Game 2');
  });

  it('puts the focus on the one before when the last game set aside is put back', async () => {
    const celeste = game('Celeste');
    const inside = game('Inside');
    const setAside: SetAside = {
      games: [
        { game: celeste, set_at: '2026-12-01T10:00:00Z', until: '2026-12-31T10:00:00Z' },
        { game: inside, set_at: '2026-11-20T10:00:00Z', until: '2026-12-20T10:00:00Z' },
      ],
    };
    const { harness, server, screen } = await open(three(), setAside);

    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${inside.game_id}"] [data-put-back]`)!
      .click();
    const back = await server.request(aside(inside.game_id));
    back.flush(null, { status: 204, statusText: '' });
    await server.answer(part(), three());
    await server.answer(SET_ASIDE, { games: setAside.games.slice(0, 1) });
    await harness.fixture.whenStable();

    expect(document.activeElement).toBe(
      screen.querySelector(`[data-aside="${celeste.game_id}"] [data-put-back]`),
    );
  });

  it('says nothing is left while more are proposed than were read', async () => {
    const only = proposal('Hollow Knight');
    const { harness, server, screen } = await open(proposals([only], { total: 5 }));

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    await written(server, aside(only.game.game_id), 'PUT');
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-empty]')).toBeNull();
    expect(screen.querySelector('[data-more]')).not.toBeNull();
  });

  it('lists the games set aside with the day they may come back, and puts one back', async () => {
    const celeste = game('Celeste');
    const inside = game('Inside');
    const setAside: SetAside = {
      games: [
        { game: celeste, set_at: '2026-12-01T10:00:00Z', until: '2026-12-31T10:00:00Z' },
        { game: inside, set_at: '2026-11-20T10:00:00Z', until: '2026-12-20T10:00:00Z' },
      ],
    };
    const { harness, server, screen } = await open(three(), setAside);

    expect(text(screen, '[data-set-aside-list] h2')).toBe('Mis de côté');
    expect(text(screen, `[data-aside="${celeste.game_id}"] [data-until]`)).toMatch(
      /^Peut revenir le 31 déc/,
    );

    screen
      .querySelector<HTMLButtonElement>(`[data-aside="${celeste.game_id}"] [data-put-back]`)!
      .click();
    const back = await server.request(aside(celeste.game_id));
    expect(back.request.method).toBe('DELETE');
    back.flush(null, { status: 204, statusText: '' });
    // Put back, it may be proposed at once: the proposals are asked again.
    await server.answer(part(), three());
    await server.answer(SET_ASIDE, { games: setAside.games.slice(1) });
    await harness.fixture.whenStable();

    expect(screen.querySelector(`[data-aside="${celeste.game_id}"]`)).toBeNull();
    expect(document.activeElement).toBe(
      screen.querySelector(`[data-aside="${inside.game_id}"] [data-put-back]`),
    );
  });

  it('asks for a coin while no taste is known', async () => {
    const { screen } = await open(proposals([]));

    expect(text(screen, '[data-empty="first"]')).toContain('Insérez une pièce');
  });

  it('says that every game was set aside, once the last one is', async () => {
    const only = proposal('Hollow Knight');
    const { harness, server, screen } = await open(proposals([only]));

    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    await written(server, aside(only.game.game_id), 'PUT');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-empty="aside"]')).toContain('Plus rien à proposer');
  });

  it('says that the proposals could not be read, and asks again', async () => {
    const { harness, server, screen } = await open(null);

    screen.querySelector<HTMLButtonElement>('[data-retry]')!.click();
    await server.answer(part(), three());
    await server.answer('/store-tags', { tags: PROPOSAL_TAGS });
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
  });

  it('shows the proposals with the keys of their tags when the names cannot be read', async () => {
    const { harness, server, arrived, screen } = await start('/next-games');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    await server.answer(part(), three());
    await server.answer(SET_ASIDE, NONE_ASIDE);
    await server.refuse('/store-tags', 500, 'internal_error');
    await harness.fixture.whenStable();

    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
    expect(text(screen, '[data-detail] [data-feature]')).toBe('steam:29482');
    expect(screen.querySelector('[data-retry]')).toBeNull();
  });

  it('waits for the names asked again on the next visit, rather than show the keys', async () => {
    const { harness, server, arrived, screen } = await start('/next-games');
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    await server.answer(part(), three());
    await server.answer(SET_ASIDE, NONE_ASIDE);
    await server.refuse('/store-tags', 500, 'internal_error');
    await harness.fixture.whenStable();

    await TestBed.inject(Router).navigateByUrl('/nowhere');
    await TestBed.inject(Router).navigateByUrl('/next-games');
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    const asked = await server.request('/store-tags');
    expect(names(screen)).toEqual([]);
    asked.flush({ tags: PROPOSAL_TAGS });
    await harness.fixture.whenStable();
    expect(names(screen)).toEqual(['Hollow Knight', 'Hades', 'Tunic']);
  });

  // Nothing to expect but the silence: a rejection nobody handles fails the run.
  it('does nothing of ten more that come once the page is left', async () => {
    const first = Array.from({ length: 10 }, (_, at) => proposal(`Game ${at + 1}`));
    const { harness, server, screen } = await open(proposals(first, { total: 12 }));

    screen.querySelector<HTMLButtonElement>('[data-more]')!.click();
    const asked = await server.request(part('', 20));
    await TestBed.inject(Router).navigateByUrl('/nowhere');
    asked.flush(proposals(first, { total: 12, limit: 20 }));
    await new Promise((turn) => setTimeout(turn));
    await harness.fixture.whenStable();
  });

  it('does nothing of a game taken back that comes once the page is left', async () => {
    const proposed = three();
    const id = proposed.games[0]!.game.game_id;
    const { harness, server, screen } = await open(proposed);
    screen.querySelector<HTMLButtonElement>('[data-detail] [data-set-aside]')!.click();
    await written(server, aside(id), 'PUT');
    await harness.fixture.whenStable();
    void TestBed.inject(QueryClient).refetchQueries({ queryKey: libraryKeys.nextGames });
    await server.answer(part(), proposals(proposed.games.slice(1)));
    await harness.fixture.whenStable();

    screen.querySelector<HTMLButtonElement>(`[data-undo="${id}"] button`)!.click();
    await written(server, aside(id), 'DELETE');
    const asked = await server.request(part());
    await TestBed.inject(Router).navigateByUrl('/nowhere');
    // Not there yet, and more are proposed: a screen still there would read on.
    asked.flush(proposals(proposed.games.slice(1), { total: 30 }));
    await new Promise((turn) => setTimeout(turn));
    await harness.fixture.whenStable();
    server.http.expectNone(`/api/v1${part('', 20)}`);
  });

  it('says the page in English too', async () => {
    const { screen } = await open(three(), NONE_ASIDE, { language: 'en' });

    expect(text(screen, 'h1')).toBe('Next game');
    expect(text(screen, '[data-time="short"]')).toBe('An evening');
    expect(text(screen, '[data-resume]')).toBe('To resume');
    expect(text(screen, '[data-detail] [data-feature]')).toBe('Souls-like');
  });
});

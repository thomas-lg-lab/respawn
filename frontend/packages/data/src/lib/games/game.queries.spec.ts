import type { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MutationObserver, type QueryClient, type QueryKey } from '@tanstack/angular-query';
import { LibraryQueries, libraryKeys } from '../library/library.queries';
import { nextGamesKeys } from '../next-games/next-games.queries';
import type {
  Game,
  GameCovers,
  GameData,
  GameStanding,
  LibraryGame,
  NextGames,
  SimilarGame,
} from '../models/models';
import { TEST_LIBRARY_STATS } from '../testing/fixtures';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { GameQueries, gameKeys } from './game.queries';

const ID = '00000000-0000-4000-8000-000000000001';
const OTHER = '00000000-0000-4000-8000-000000000002';

/** Only what these tests read of a game: its covers. */
const GAME = { covers: { sources: ['steam', 'igdb'], chosen: null } } as Game;

const NO_STANDING: GameStanding = {
  status: null,
  endless_since: null,
  not_finished: null,
  favourite_since: null,
};

/** A row of the library's lists, with only what these tests read. */
const row = (gameId: string) =>
  ({ game_id: gameId, cover_source: null, ...NO_STANDING }) as LibraryGame;

/** When the cache read what a test puts in it, long before the answer. */
const READ_AT = Date.parse('2026-12-01T08:00:00Z');

describe('GameQueries', () => {
  let queries: GameQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<GameQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(GameQueries));
  });

  afterEach(() => http.verify());

  const stale = (key: QueryKey) => client.getQueryState(key)?.isInvalidated;

  it('reads a game, and a refusal is not asked again', async () => {
    const game = client.fetchQuery(queries.game(ID)).catch((thrown: unknown) => thrown);
    (await request(`/api/v1/games/${ID}`)).flush(
      { error: { code: 'unknown_game', message: 'In English, for the log.' } },
      { status: 404, statusText: '' },
    );

    expect(await game).toMatchObject({ status: 404, code: 'unknown_game' });
  });

  it('chooses a cover: written wherever the game shows one, and nothing is asked again', async () => {
    const chosen: GameCovers = { sources: ['steam', 'igdb'], chosen: 'igdb' };
    const close = (gameId: string) => ({ game_id: gameId, cover_source: null }) as SimilarGame;
    const closeTo = (similar: SimilarGame[]) =>
      ({ ...GAME, game_data: { similar } as GameData }) as Game;
    client.setQueryData(gameKeys.one(ID), GAME);
    client.setQueryData(gameKeys.months(ID), []);
    client.setQueryData(gameKeys.one(OTHER), closeTo([close('third'), close(ID)]));
    client.setQueryData(gameKeys.one('third'), closeTo([close(OTHER)]));
    client.setQueryData(libraryKeys.games, [row(ID), row(OTHER)]);
    client.setQueryData(libraryKeys.maybeFinished, [row(ID)]);
    client.setQueryData(libraryKeys.lastPlayed, [row(OTHER), row(ID)]);
    const proposed = nextGamesKeys.part('home', {}, 10);
    client.setQueryData(proposed, { games: [{ game: row(ID) }, { game: row(OTHER) }] });
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);
    const choose = new MutationObserver(client, queries.chooseCover());

    const done = choose.mutate({ id: ID, source: 'igdb' });
    const sent = await request(`/api/v1/games/${ID}/cover-choice`);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ source: 'igdb' });
    sent.flush(chosen);
    await done;

    expect(client.getQueryData<Game>(gameKeys.one(ID))?.covers).toEqual(chosen);
    const covers = (key: readonly string[]) =>
      client.getQueryData<LibraryGame[]>(key)!.map((game) => game.cover_source);
    expect(covers(libraryKeys.games)).toEqual(['igdb', null]);
    expect(covers(libraryKeys.maybeFinished)).toEqual(['igdb']);
    expect(covers(libraryKeys.lastPlayed)).toEqual([null, 'igdb']);
    expect(
      client.getQueryData<NextGames>(proposed)!.games.map((next) => next.game.cover_source),
    ).toEqual(['igdb', null]);
    expect(stale(proposed)).toBe(false);
    const similar = (id: string) =>
      client
        .getQueryData<Game>(gameKeys.one(id))!
        .game_data!.similar.map((each) => each.cover_source);
    expect(similar(OTHER)).toEqual([null, 'igdb']);
    expect(similar('third')).toEqual([null]);
    for (const key of [libraryKeys.games, libraryKeys.maybeFinished, gameKeys.one(OTHER)]) {
      expect(stale(key)).toBe(false);
    }
    // A cover changes no figure and no month.
    expect(stale(libraryKeys.stats)).toBe(false);
    expect(stale(gameKeys.months(ID))).toBe(false);
  });

  it('writes an answer without making it a reading: the moment read and the mark of a sync ended stay', async () => {
    client.setQueryData(libraryKeys.games, [row(ID)], { updatedAt: READ_AT });
    await client.invalidateQueries({ queryKey: libraryKeys.games });

    const done = new MutationObserver(client, queries.setFavourite()).mutate({
      id: ID,
      favourite: true,
    });
    (await request(`/api/v1/games/${ID}/favourite`)).flush({
      ...NO_STANDING,
      favourite_since: '2026-12-02T10:00:00Z',
    });
    await done;

    const state = client.getQueryState<LibraryGame[]>(libraryKeys.games)!;
    expect(state.data?.[0]?.favourite_since).toBe('2026-12-02T10:00:00Z');
    expect(state.dataUpdatedAt).toBe(READ_AT);
    expect(state.isInvalidated).toBe(true);
  });

  it('asks the library again when a reading of it was on its way: it would write over the answer', async () => {
    client.setQueryData(libraryKeys.games, [row(ID)]);
    // A reading the end of a sync asked, say, before the heart was pressed.
    void client
      .fetchQuery({ ...TestBed.inject(LibraryQueries).games(), staleTime: 0 })
      .catch(() => undefined);
    const first = await request('/api/v1/library?sort=name&offset=0&limit=500');

    const done = new MutationObserver(client, queries.setFavourite()).mutate({
      id: ID,
      favourite: true,
    });
    const answer = { ...NO_STANDING, favourite_since: '2026-12-02T10:00:00Z' };
    (await request(`/api/v1/games/${ID}/favourite`)).flush(answer);
    await done;

    // The reading asked before lands after the answer, without it: it no longer counts.
    const page = { total: 1, offset: 0, limit: 500 };
    first.flush({ ...page, games: [row(ID)] });
    (await request('/api/v1/library?sort=name&offset=0&limit=500')).flush({
      total: 1,
      offset: 0,
      limit: 500,
      games: [{ ...row(ID), ...answer }],
    });
    await vi.waitFor(() =>
      expect(client.getQueryData<LibraryGame[]>(libraryKeys.games)?.[0]?.favourite_since).toBe(
        answer.favourite_since,
      ),
    );
  });

  it('asks the library again when its first reading was on its way: there was nothing to write into', async () => {
    // The search's first reading of a long library, say, asked before the heart was pressed.
    const reading = client.fetchQuery(TestBed.inject(LibraryQueries).games());
    const first = await request('/api/v1/library?sort=name&offset=0&limit=500');

    const done = new MutationObserver(client, queries.setFavourite()).mutate({
      id: ID,
      favourite: true,
    });
    const answer = { ...NO_STANDING, favourite_since: '2026-12-02T10:00:00Z' };
    (await request(`/api/v1/games/${ID}/favourite`)).flush(answer);
    await done;

    // The reading asked before lands without the answer: it no longer counts, and whoever
    // waited for it gets the one asked after.
    const page = { total: 1, offset: 0, limit: 500 };
    first.flush({ ...page, games: [row(ID)] });
    (await request('/api/v1/library?sort=name&offset=0&limit=500')).flush({
      ...page,
      games: [{ ...row(ID), ...answer }],
    });
    expect((await reading)[0]?.favourite_since).toBe(answer.favourite_since);
    expect(client.getQueryData<LibraryGame[]>(libraryKeys.games)?.[0]?.favourite_since).toBe(
      answer.favourite_since,
    );
  });

  it("goes back to the game's own cover by taking the choice away", async () => {
    const choose = new MutationObserver(client, queries.chooseCover());

    const done = choose.mutate({ id: ID, source: null });
    const sent = await request(`/api/v1/games/${ID}/cover-choice`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(GAME.covers);
    await done;
  });

  it('sets a status: written into the game and its row, the library is not asked again; the maybe finished are', async () => {
    const standing: GameStanding = {
      status: { value: 'finished', set_by: 'hand', since: '2026-12-01T10:00:00Z' },
      endless_since: null,
      favourite_since: null,
      not_finished: null,
    };
    client.setQueryData(gameKeys.one(ID), GAME);
    client.setQueryData(libraryKeys.games, [row(ID), row(OTHER)]);
    client.setQueryData(libraryKeys.maybeFinished, []);
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);
    const set = new MutationObserver(client, queries.setStatus());

    const done = set.mutate({ id: ID, status: 'finished' });
    const sent = await request(`/api/v1/games/${ID}/status`);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ status: 'finished' });
    sent.flush(standing);
    await done;

    expect(client.getQueryData<Game>(gameKeys.one(ID))).toMatchObject({
      ...standing,
      covers: GAME.covers,
    });
    const games = client.getQueryData<LibraryGame[]>(libraryKeys.games)!;
    expect(games.map((game) => game.status)).toEqual([standing.status, null]);
    expect(stale(libraryKeys.games)).toBe(false);
    expect(stale(libraryKeys.maybeFinished)).toBe(true);
    expect(stale(libraryKeys.stats)).toBe(false);
  });

  it('puts back an earlier answer not finished, and a status with its date', async () => {
    const earlier = { playtime_seconds: 3600, at: '2026-10-01T10:00:00Z' };
    const back = new MutationObserver(client, queries.setNotFinished()).mutate({
      id: ID,
      notFinished: earlier,
    });
    const sent = await request(`/api/v1/games/${ID}/not-finished`);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual(earlier);
    sent.flush({ status: null, endless_since: null, not_finished: earlier, favourite_since: null });
    await back;

    const since = '2026-10-01T10:00:00Z';
    const status = new MutationObserver(client, queries.setStatus()).mutate({
      id: ID,
      status: 'to_play',
      since,
    });
    const put = await request(`/api/v1/games/${ID}/status`);
    expect(put.request.body).toEqual({ status: 'to_play', since });
    put.flush({
      status: { value: 'to_play', set_by: 'hand', since },
      endless_since: null,
      favourite_since: null,
      not_finished: null,
    });
    await status;
  });

  it('answers that a game is not finished, and takes the answer back', async () => {
    for (const [notFinished, method] of [
      [true, 'PUT'],
      [false, 'DELETE'],
    ] as const) {
      client.setQueryData(gameKeys.one(ID), GAME);
      client.setQueryData(libraryKeys.maybeFinished, []);
      const answer = notFinished ? { playtime_seconds: 7200, at: '2026-12-01T10:00:00Z' } : null;

      const done = new MutationObserver(client, queries.setNotFinished()).mutate({
        id: ID,
        notFinished,
      });
      const sent = await request(`/api/v1/games/${ID}/not-finished`);
      expect(sent.request.method).toBe(method);
      sent.flush({
        status: null,
        endless_since: null,
        not_finished: answer,
        favourite_since: null,
      });
      await done;

      expect(client.getQueryData<Game>(gameKeys.one(ID))?.not_finished).toEqual(answer);
      expect(stale(libraryKeys.maybeFinished)).toBe(true);
    }
  });

  it('gives a game back to its sessions by taking its status away', async () => {
    const set = new MutationObserver(client, queries.setStatus());

    const done = set.mutate({ id: ID, status: null });
    const sent = await request(`/api/v1/games/${ID}/status`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush({ status: null, endless_since: null, not_finished: null, favourite_since: null });
    await done;
  });

  it('says a game has no end, and takes it back', async () => {
    for (const [endless, method] of [
      [true, 'PUT'],
      [false, 'DELETE'],
    ] as const) {
      client.setQueryData(gameKeys.one(ID), GAME);
      const endlessSince = endless ? '2026-12-01T10:00:00Z' : null;

      const done = new MutationObserver(client, queries.setEndless()).mutate({ id: ID, endless });
      const sent = await request(`/api/v1/games/${ID}/endless`);
      expect(sent.request.method).toBe(method);
      sent.flush({
        status: null,
        endless_since: endlessSince,
        not_finished: null,
        favourite_since: null,
      });
      await done;

      expect(client.getQueryData<Game>(gameKeys.one(ID))?.endless_since).toBe(endlessSince);
    }
  });

  it('says a game is a favourite, and takes it back: written into the game and the library, nothing asked again', async () => {
    for (const [favourite, method] of [
      [true, 'PUT'],
      [false, 'DELETE'],
    ] as const) {
      client.setQueryData(gameKeys.one(ID), GAME);
      client.setQueryData(libraryKeys.games, [
        { game_id: ID, favourite_since: null } as LibraryGame,
        { game_id: 'another', favourite_since: null } as LibraryGame,
      ]);
      const favouriteSince = favourite ? '2026-12-02T10:00:00Z' : null;

      const done = new MutationObserver(client, queries.setFavourite()).mutate({
        id: ID,
        favourite,
      });
      const sent = await request(`/api/v1/games/${ID}/favourite`);
      expect(sent.request.method).toBe(method);
      sent.flush({
        status: null,
        endless_since: null,
        not_finished: null,
        favourite_since: favouriteSince,
      });
      await done;

      expect(client.getQueryData<Game>(gameKeys.one(ID))?.favourite_since).toBe(favouriteSince);
      const games = client.getQueryData<LibraryGame[]>(libraryKeys.games)!;
      expect(games.map((game) => game.favourite_since)).toEqual([favouriteSince, null]);
      expect(client.getQueryState(libraryKeys.games)?.isInvalidated).toBe(false);
    }
  });

  it('puts a favourite back with the date an earlier read gave it', async () => {
    const since = '2026-10-01T10:00:00Z';
    const done = new MutationObserver(client, queries.setFavourite()).mutate({
      id: ID,
      favourite: true,
      since,
    });
    const sent = await request(`/api/v1/games/${ID}/favourite`);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ since });
    sent.flush({ status: null, endless_since: null, not_finished: null, favourite_since: since });
    await done;
  });

  it('takes a game out and puts it back: the whole library is stale each time', async () => {
    for (const [mutation, method] of [
      [queries.takeOut(), 'DELETE'],
      [queries.putBack(), 'PUT'],
    ] as const) {
      client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);
      client.setQueryData(gameKeys.one(ID), GAME);

      const done = new MutationObserver(client, mutation).mutate(ID);
      const sent = await request(`/api/v1/library/games/${ID}`);
      expect(sent.request.method).toBe(method);
      sent.flush(null, { status: 204, statusText: '' });
      await done;

      expect(stale(libraryKeys.stats)).toBe(true);
      expect(stale(gameKeys.one(ID))).toBe(true);
    }
  });

  it('dismisses a notice: the game is asked again, its months are not', async () => {
    client.setQueryData(gameKeys.one(ID), GAME);
    client.setQueryData(gameKeys.months(ID), []);
    const dismiss = new MutationObserver(client, queries.dismissNotice());

    const done = dismiss.mutate(ID);
    const sent = await request(`/api/v1/library/removed/${ID}/notice`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(null, { status: 204, statusText: '' });
    await done;

    expect(stale(gameKeys.one(ID))).toBe(true);
    expect(stale(gameKeys.months(ID))).toBe(false);
  });
});

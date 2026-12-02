import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, type QueryClient } from '@tanstack/angular-query';
import { libraryKeys } from '../library/library.queries';
import type { Game, GameCovers, GameStanding, LibraryGame } from '../models/models';
import { TEST_LIBRARY_STATS } from '../testing/fixtures';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { GameQueries, gameKeys } from './game.queries';

const ID = '00000000-0000-4000-8000-000000000001';

/** Only what these tests read of a game: its covers. */
const GAME = { covers: { sources: ['steam', 'igdb'], chosen: null } } as Game;

describe('GameQueries', () => {
  let queries: GameQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<GameQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(GameQueries));
  });

  afterEach(() => http.verify());

  const stale = (key: readonly string[]) => client.getQueryState(key)?.isInvalidated;

  it('reads a game, and a refusal is not asked again', async () => {
    const game = client.fetchQuery(queries.game(ID)).catch((thrown: unknown) => thrown);
    (await request(`/api/v1/games/${ID}`)).flush(
      { error: { code: 'unknown_game', message: 'In English, for the log.' } },
      { status: 404, statusText: '' },
    );

    expect(await game).toMatchObject({ status: 404, code: 'unknown_game' });
  });

  it('chooses a cover: the game takes the answer at once, the library is asked again', async () => {
    const chosen: GameCovers = { sources: ['steam', 'igdb'], chosen: 'igdb' };
    client.setQueryData(gameKeys.one(ID), GAME);
    client.setQueryData(gameKeys.months(ID), []);
    client.setQueryData(libraryKeys.games, []);
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);
    const choose = new MutationObserver(client, queries.chooseCover());

    const done = choose.mutate({ id: ID, source: 'igdb' });
    const sent = await request(`/api/v1/games/${ID}/cover-choice`);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ source: 'igdb' });
    sent.flush(chosen);
    await done;

    expect(client.getQueryData<Game>(gameKeys.one(ID))?.covers).toEqual(chosen);
    expect(stale(libraryKeys.games)).toBe(true);
    // A cover changes no figure and no month.
    expect(stale(libraryKeys.stats)).toBe(false);
    expect(stale(gameKeys.months(ID))).toBe(false);
  });

  it("goes back to the game's own cover by taking the choice away", async () => {
    const choose = new MutationObserver(client, queries.chooseCover());

    const done = choose.mutate({ id: ID, source: null });
    const sent = await request(`/api/v1/games/${ID}/cover-choice`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(GAME.covers);
    await done;
  });

  it('sets a status: the game takes the answer at once, the library is asked again', async () => {
    const standing: GameStanding = {
      status: { value: 'finished', set_by: 'hand', since: '2026-12-01T10:00:00Z' },
      endless_since: null,
      favourite_since: null,
      not_finished: null,
    };
    client.setQueryData(gameKeys.one(ID), GAME);
    client.setQueryData(libraryKeys.games, []);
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
    expect(stale(libraryKeys.games)).toBe(true);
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

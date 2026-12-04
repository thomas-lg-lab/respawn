import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, QueryObserver, type QueryClient } from '@tanstack/angular-query';
import type { NextGame, NextGames } from '../models/models';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { NextGameQueries, nextGamesKeys } from './next-games.queries';

/** A game proposed to play next, never launched, with no reason to say. */
function proposed(id: string): NextGame {
  return {
    game: {
      game_id: id,
      name: id,
      playtime_seconds: 0,
      recent_playtime_seconds: 0,
      last_played_at: null,
      entries: [],
      cover_source: null,
      genres: [],
      themes: [],
      normally_seconds: null,
      store_tags: [],
      status: null,
      endless_since: null,
      favourite_since: null,
      not_finished: null,
    },
    kind: 'never',
    score: 0.5,
    reason: { features: [], like: [] },
  };
}

const ANSWER: NextGames = {
  total: 3,
  offset: 0,
  limit: 10,
  set_aside: 0,
  games: [proposed('a'), proposed('b'), proposed('c')],
};

describe('NextGameQueries', () => {
  let queries: NextGameQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<NextGameQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(NextGameQueries));
  });

  afterEach(() => http.verify());

  it('takes a game set aside out of the answers no screen shows, and leaves the one shown', async () => {
    const shown = nextGamesKeys.part('home', {}, 10);
    const hidden = nextGamesKeys.part('records', {}, 10);
    client.setQueryData(shown, ANSWER);
    client.setQueryData(hidden, ANSWER);
    // A screen shows it: its observer is enabled, and the answer kept is fresh.
    const watching = new QueryObserver(client, queries.nextGames('home'));
    const unsubscribe = watching.subscribe(() => undefined);

    const aside = new MutationObserver(client, queries.setGameAside());
    const done = aside.mutate({ id: 'b', aside: true });
    (await request('/api/v1/games/b/set-aside')).flush(null, { status: 204, statusText: '' });
    await done;
    unsubscribe();

    expect(client.getQueryData<NextGames>(shown)).toEqual(ANSWER);
    const left = client.getQueryData<NextGames>(hidden);
    expect(left?.games.map((each) => each.game.game_id)).toEqual(['a', 'c']);
    expect([left?.total, left?.set_aside]).toEqual([2, 1]);
    expect(client.getQueryState(hidden)?.isInvalidated).toBe(true);
  });
});

import type { HttpTestingController } from '@angular/common/http/testing';
import { type QueryClient, QueryObserver } from '@tanstack/angular-query';
import type { Member, MemberGame } from '../models/models';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { MemberQueries } from './members.queries';

const SAM: Member = {
  account_id: 'a1',
  display_name: 'Sam',
  library: true,
  opinions: false,
  activity: true,
};

function game(id: string): MemberGame {
  return {
    game_id: id,
    name: id,
    stores: ['steam'],
    playtime_seconds: 60,
    recent_playtime_seconds: null,
    last_played_at: null,
    genres: [],
    themes: [],
    normally_seconds: null,
    store_tags: [],
    status: null,
    endless_since: null,
    favourite_since: null,
  };
}

describe('MemberQueries', () => {
  let queries: MemberQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<MemberQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(MemberQueries));
  });

  afterEach(() => http.verify());

  it('reads the members who share something', async () => {
    const read = client.query(queries.members());
    (await request('/api/v1/members')).flush({ members: [SAM] });

    expect(await read).toEqual([SAM]);
  });

  it("reads a member's whole library page after page, with what they share", async () => {
    const observer = new QueryObserver(client, queries.library('a1'));
    const unsubscribe = observer.subscribe(() => undefined);

    (await request('/api/v1/members/a1/library?sort=name&offset=0&limit=500')).flush({
      member: SAM,
      total: 2,
      offset: 0,
      limit: 500,
      games: [game('g1')],
    });
    (await request('/api/v1/members/a1/library?sort=name&offset=1&limit=500')).flush({
      member: SAM,
      total: 2,
      offset: 1,
      limit: 500,
      games: [game('g2')],
    });

    await vi.waitFor(() => expect(observer.getCurrentResult().data).toBeDefined());
    expect(observer.getCurrentResult().data).toEqual({
      member: SAM,
      games: [game('g1'), game('g2')],
    });
    unsubscribe();
  });
});

import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, type QueryClient } from '@tanstack/angular-query';
import type { Shares } from '../models/models';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { SharingQueries, sharingKeys } from './sharing.queries';

const NOTHING_SHARED: Shares = {
  scopes: [
    { scope: 'library', shared: false, since: null },
    { scope: 'opinions', shared: false, since: null },
    { scope: 'activity', shared: false, since: null },
  ],
  group: { name: 'Everyone', is_default: true, members: ['Sam'] },
  ask_to_share: { new_member: 'Sam' },
};

const LIBRARY_SHARED: Shares = {
  ...NOTHING_SHARED,
  scopes: [
    { scope: 'library', shared: true, since: '2026-12-09T10:00:00Z' },
    ...NOTHING_SHARED.scopes.slice(1),
  ],
  ask_to_share: null,
};

describe('SharingQueries', () => {
  let queries: SharingQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<SharingQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(SharingQueries));
    client.setQueryData(sharingKeys.shares, NOTHING_SHARED);
  });

  afterEach(() => http.verify());

  it('shares a scope with a PUT and keeps what the API answered', async () => {
    const done = new MutationObserver(client, queries.setShare()).mutate({
      scope: 'library',
      shared: true,
    });
    const sent = await request('/api/v1/me/shares/library');
    expect(sent.request.method).toBe('PUT');
    sent.flush(LIBRARY_SHARED);
    await done;

    expect(client.getQueryData(sharingKeys.shares)).toEqual(LIBRARY_SHARED);
  });

  it('keeps a scope private again with a DELETE', async () => {
    client.setQueryData(sharingKeys.shares, LIBRARY_SHARED);
    const done = new MutationObserver(client, queries.setShare()).mutate({
      scope: 'library',
      shared: false,
    });
    const sent = await request('/api/v1/me/shares/library');
    expect(sent.request.method).toBe('DELETE');
    sent.flush({ ...NOTHING_SHARED, ask_to_share: null });
    await done;

    expect(client.getQueryData<Shares>(sharingKeys.shares)?.scopes[0]?.shared).toBe(false);
  });

  it('records "not now", after which the home asks no more', async () => {
    const done = new MutationObserver(client, queries.answerPrompt()).mutate();
    const sent = await request('/api/v1/me/shares/prompt');
    expect(sent.request.method).toBe('POST');
    sent.flush({ ...NOTHING_SHARED, ask_to_share: null });
    await done;

    expect(client.getQueryData<Shares>(sharingKeys.shares)?.ask_to_share).toBeNull();
  });
});

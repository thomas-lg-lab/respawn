import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, type QueryClient } from '@tanstack/angular-query';
import { libraryKeys } from '../library/library.queries';
import { TEST_LIBRARY_STATS } from '../testing/fixtures';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import { TimeZoneQueries, browserTimeZone, timeZoneKeys } from './time-zone.queries';

const ADDRESS = '/api/v1/library/time-zone';

describe('TimeZoneQueries', () => {
  let queries: TimeZoneQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<TimeZoneQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(TimeZoneQueries));
    vi.spyOn(Intl.DateTimeFormat.prototype, 'resolvedOptions').mockReturnValue({
      ...new Intl.DateTimeFormat('en').resolvedOptions(),
      timeZone: 'Europe/Paris',
    });
    client.setQueryData(libraryKeys.stats, TEST_LIBRARY_STATS);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  const stale = () => client.getQueryState(libraryKeys.stats)?.isInvalidated;

  it("reads the browser's zone by its IANA name", () => {
    expect(browserTimeZone()).toBe('Europe/Paris');
  });

  it("gives an account with no zone the browser's, and the library's days are stale", async () => {
    const adopted = queries.adoptBrowserZone();
    (await request(ADDRESS)).flush({ time_zone: null });
    const sent = await request(ADDRESS);
    expect(sent.request.method).toBe('PUT');
    expect(sent.request.body).toEqual({ time_zone: 'Europe/Paris' });
    sent.flush({ time_zone: 'Europe/Paris' });
    await adopted;

    expect(client.getQueryData(timeZoneKeys.zone)).toEqual({ time_zone: 'Europe/Paris' });
    expect(stale()).toBe(true);
  });

  it('never replaces a zone the account has', async () => {
    const adopted = queries.adoptBrowserZone();
    (await request(ADDRESS)).flush({ time_zone: 'America/New_York' });
    await adopted;

    expect(stale()).toBe(false);
  });

  it('leaves the days as they were when the zone is refused or cannot be read', async () => {
    let adopted = queries.adoptBrowserZone();
    (await request(ADDRESS)).flush(
      { error: { code: 'database_unavailable', message: 'In English, for the log.' } },
      { status: 503, statusText: '' },
    );
    await expect(adopted).resolves.toBeUndefined();

    client.removeQueries({ queryKey: timeZoneKeys.zone });
    adopted = queries.adoptBrowserZone();
    (await request(ADDRESS)).flush({ time_zone: null });
    (await request(ADDRESS)).flush(
      { error: { code: 'unknown_time_zone', message: 'In English, for the log.' } },
      { status: 400, statusText: '' },
    );
    await expect(adopted).resolves.toBeUndefined();
    expect(stale()).toBe(false);
    // A zone refused is not offered again: nothing is asked.
    await queries.adoptBrowserZone();
  });

  it('sets a zone the owner picked, and the library is stale', async () => {
    const setting = new MutationObserver(client, queries.setZone());
    const done = setting.mutate('Asia/Tokyo');
    const sent = await request(ADDRESS);
    expect(sent.request.method).toBe('PUT');
    sent.flush({ time_zone: 'Asia/Tokyo' });
    await done;

    expect(client.getQueryData(timeZoneKeys.zone)).toEqual({ time_zone: 'Asia/Tokyo' });
    expect(stale()).toBe(true);
  });
});

import type { HttpTestingController } from '@angular/common/http/testing';
import { MutationObserver, type QueryClient, QueryObserver } from '@tanstack/angular-query';
import type { Invitation } from '../models/models';
import { type QueriesSetUp, setUpQueries } from '../testing/queries';
import {
  InvitationQueries,
  invitationKeys,
  invitationLink,
  invitationToken,
} from './invitations.queries';

const PENDING: Invitation = {
  id: '0193a000-0000-7000-8000-000000000001',
  created_at: '2026-12-09T10:00:00Z',
  expires_at: '2026-12-16T10:00:00Z',
};

describe('InvitationQueries', () => {
  let queries: InvitationQueries;
  let client: QueryClient;
  let http: HttpTestingController;
  let request: QueriesSetUp<InvitationQueries>['request'];

  beforeEach(() => {
    ({ queries, client, http, request } = setUpQueries(InvitationQueries));
  });

  afterEach(() => http.verify());

  it('builds the link with the token after its #, and reads it back', () => {
    const link = invitationLink('https://example.org', 'abc_DEF-123');
    expect(link).toBe('https://example.org/invitation#abc_DEF-123');
    expect(invitationToken(new URL(link).hash)).toBe('abc_DEF-123');
    expect(invitationToken('')).toBeNull();
    expect(invitationToken(null)).toBeNull();
  });

  it('holds an invitation in a body', async () => {
    const held = new MutationObserver(client, queries.hold()).mutate('the-token');
    const sent = await request('/api/v1/invitations/hold');
    expect(sent.request.method).toBe('POST');
    expect(sent.request.body).toEqual({ token: 'the-token' });
    sent.flush(null, { status: 204, statusText: '' });
    await held;
  });

  it('keeps no token once the screen that held the invitation is left', async () => {
    const hold = new MutationObserver(client, queries.hold());
    const held = hold.mutate('the-token');
    (await request('/api/v1/invitations/hold')).flush(null, { status: 204, statusText: '' });
    await held;

    hold.reset();
    await vi.waitFor(() => expect(client.getMutationCache().getAll()).toEqual([]));
  });

  it('makes an invitation, and asks the list again', async () => {
    client.setQueryData(invitationKeys.pending, []);
    const made = new MutationObserver(client, queries.create()).mutate();
    const sent = await request('/api/v1/instance/invitations');
    expect(sent.request.method).toBe('POST');
    sent.flush({ ...PENDING, token: 'secret' });
    expect((await made).token).toBe('secret');

    expect(client.getQueryState(invitationKeys.pending)?.isInvalidated).toBe(true);
  });

  it('takes an invitation back, which leaves the list at once', async () => {
    client.setQueryData(invitationKeys.pending, [PENDING]);
    const revoked = new MutationObserver(client, queries.revoke()).mutate(PENDING.id);
    const sent = await request(`/api/v1/instance/invitations/${PENDING.id}`);
    expect(sent.request.method).toBe('DELETE');
    sent.flush(null, { status: 204, statusText: '' });
    await revoked;

    expect(client.getQueryData(invitationKeys.pending)).toEqual([]);
  });

  it('checks a link with its token in the body, and does not try again a refusal', async () => {
    const observer = new QueryObserver(client, queries.check('secret'));
    const unsubscribe = observer.subscribe(() => undefined);
    const sent = await request('/api/v1/invitations/check');
    expect(sent.request.method).toBe('POST');
    expect(sent.request.body).toEqual({ token: 'secret' });
    sent.flush(
      { error: { code: 'invitation_used', message: 'In English, for the log.' } },
      { status: 409, statusText: '' },
    );
    await vi.waitFor(() => expect(observer.getCurrentResult().isError).toBe(true));
    http.expectNone('/api/v1/invitations/check');
    unsubscribe();
  });
});

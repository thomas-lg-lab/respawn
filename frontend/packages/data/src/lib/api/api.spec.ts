import { HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { HTTP_ERROR, toApiFailure } from './api';

const refused = (headers: Record<string, string> = {}) =>
  new HttpErrorResponse({
    status: 503,
    headers: new HttpHeaders(headers),
    error: { error: { code: 'database_unavailable', message: 'In English, for the log.' } },
  });

describe('toApiFailure', () => {
  it('keeps the seconds the API said to wait', () => {
    expect(toApiFailure(refused({ 'Retry-After': '2' }))).toMatchObject({
      status: 503,
      code: 'database_unavailable',
      retryAfter: 2,
    });
  });

  it.each([
    ['no header', {}],
    ['a date', { 'Retry-After': 'Wed, 21 Oct 2026 07:28:00 GMT' }],
    ['an empty header', { 'Retry-After': '' }],
    ['a negative delay', { 'Retry-After': '-1' }],
  ])('says nothing of when to ask again with %s', (_case, headers) => {
    expect(toApiFailure(refused(headers)).retryAfter).toBeNull();
  });

  it('says nothing of when to ask again for an answer that is not the API’s', () => {
    const failure = toApiFailure(
      new HttpErrorResponse({ status: 503, headers: new HttpHeaders({ 'Retry-After': '2' }) }),
    );

    expect(failure).toMatchObject({ code: HTTP_ERROR, retryAfter: null });
  });
});

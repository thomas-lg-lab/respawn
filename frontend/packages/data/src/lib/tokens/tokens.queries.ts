import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import type { ApiToken, ApiTokenRequest, ApiTokens, NewApiToken } from '../models/models';

/** The key of the signed-in account's tokens of the public API. */
export const tokenKeys = {
  all: ['api-tokens'] as const,
};

/**
 * The tokens of the public API: the owner makes, lists and revokes them, with a session. A new
 * token's secret is kept nowhere but in the answer the card shows, and is gone with it.
 */
@Service()
export class TokenQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /** The tokens that still work, the last made first. */
  tokens() {
    return queryOptions({
      queryKey: tokenKeys.all,
      queryFn: () => this.api.get<ApiTokens>('/me/tokens'),
    });
  }

  /** Makes a token. Its answer holds the secret: not kept once the card lets go of it. */
  create() {
    return mutationOptions({
      mutationFn: (body: ApiTokenRequest) => this.api.post<NewApiToken>('/me/tokens', body),
      onSuccess: () => this.client.invalidateQueries({ queryKey: tokenKeys.all }),
      gcTime: 0,
    });
  }

  /** Revokes a token: it leaves the list at once. */
  revoke() {
    return mutationOptions({
      mutationFn: (id: string) => this.api.delete<void>(`/me/tokens/${encodeURIComponent(id)}`),
      onSuccess: (_, id) =>
        this.client.setQueryData<ApiTokens>(tokenKeys.all, (known) =>
          known ? { tokens: known.tokens.filter((token: ApiToken) => token.id !== id) } : known,
        ),
      onSettled: () => this.client.invalidateQueries({ queryKey: tokenKeys.all }),
    });
  }
}

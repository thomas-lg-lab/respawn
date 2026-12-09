import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import type { ShareScope, Shares } from '../models/models';

/** The key of what the account shares: nothing else depends on it. */
export const sharingKeys = { shares: ['sharing'] as const };

/** A scope to share or to keep private again. */
export interface ShareChange {
  readonly scope: ShareScope;
  readonly shared: boolean;
}

/**
 * What the account shares with its group, and the question the home asks once someone joined
 * it. Every change answers with the whole of it, which the cache then holds: no screen asks
 * again to learn what came of a switch.
 */
@Service()
export class SharingQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /** Changed only from here, and from another tab: asked again when the window is back in front. */
  shares() {
    return queryOptions({
      queryKey: sharingKeys.shares,
      queryFn: () => this.api.get<Shares>('/me/shares'),
      staleTime: Infinity,
      refetchOnWindowFocus: 'always',
    });
  }

  /**
   * Shares a scope, or keeps it private again. One change at a time, in the order of the
   * presses: the account ends on the last one, and so does the cache.
   */
  setShare() {
    return mutationOptions({
      scope: { id: 'sharing-set' },
      mutationFn: ({ scope, shared }: ShareChange) =>
        shared
          ? this.api.put<Shares>(`/me/shares/${scope}`, {})
          : this.api.delete<Shares>(`/me/shares/${scope}`),
      onSuccess: (shares) => this.client.setQueryData(sharingKeys.shares, shares),
    });
  }

  /**
   * The owner answered the home's question "not now": it is not asked again until someone
   * else joins. A yes is `setShare` of the library, which records the answer too.
   */
  answerPrompt() {
    return mutationOptions({
      scope: { id: 'sharing-set' },
      mutationFn: () => this.api.post<Shares>('/me/shares/prompt', {}),
      onSuccess: (shares) => this.client.setQueryData(sharingKeys.shares, shares),
    });
  }
}

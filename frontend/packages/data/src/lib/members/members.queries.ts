import { Service, inject } from '@angular/core';
import { queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import type { Member, MemberGame, MemberLibrary, Members } from '../models/models';

/** The keys of what the other members share: nothing the account does changes it. */
export const memberKeys = {
  everything: ['members'] as const,
  list: ['members', 'list'] as const,
  library: (id: string) => ['members', 'library', id] as const,
};

/** The most games the API gives in one answer. */
const PAGE = 500;

/** A member's whole library, with what they share: the screen searches and sorts what it holds. */
export interface MemberShelf {
  readonly member: Member;
  readonly games: readonly MemberGame[];
}

/**
 * What the other members share with the account. Another account changes it at any time, so it
 * is asked again whenever the tab is shown again, and when a screen opens on it.
 */
@Service()
export class MemberQueries {
  private readonly api = inject(Api);

  members() {
    return queryOptions({
      queryKey: memberKeys.list,
      queryFn: async () => (await this.api.get<Members>('/members')).members,
      refetchOnWindowFocus: 'always',
    });
  }

  /** Every game of a member's library, read page after page, as the account's own is. */
  library(id: string) {
    return queryOptions({
      queryKey: memberKeys.library(id),
      queryFn: async (): Promise<MemberShelf> => {
        const games: MemberGame[] = [];
        for (;;) {
          const page = await this.api.get<MemberLibrary>(
            `/members/${encodeURIComponent(id)}/library?sort=name&offset=${games.length}&limit=${PAGE}`,
          );
          games.push(...page.games);
          // An empty page ends it too: a total that moved meanwhile must not ask for ever.
          if (games.length >= page.total || page.games.length === 0) {
            return { member: page.member, games };
          }
        }
      },
      refetchOnWindowFocus: 'always',
    });
  }
}

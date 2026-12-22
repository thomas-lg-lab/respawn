import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import { injectQuery } from '@tanstack/angular-query';
import { ApiFailure, type MemberGame, MemberQueries, readAt } from '@respawn/data';
import { BackLink, Placeholder, Select, Skeleton } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';
import { formatCount } from '@app/format/format';
import { LanguageSetting } from '@app/i18n/language';
import { ScreenTitle } from '@app/layout/screen-title';
import { MemberGrid } from './components/member-grid';

/** The orders a member's library offers: not by the last session, which is the activity's. */
const SORTS = ['name', 'playtime'] as const;
type MemberSort = (typeof SORTS)[number];

/**
 * A member's library, as they share it: their games as covers, by title or the most played
 * first. What they do not share is not there; nothing can be changed. A member who no longer
 * shares their library, or never did, is said so, as one who does not exist: the API answers both
 * alike.
 */
@Component({
  selector: 'rs-member',
  imports: [
    RouterLink,
    TranslocoDirective,
    BackLink,
    MemberGrid,
    Placeholder,
    QueryFailure,
    Select,
    Skeleton,
  ],
  templateUrl: './member.html',
})
export class Member {
  private readonly queries = inject(MemberQueries);
  private readonly language = inject(LanguageSetting);

  private readonly id = toSignal(
    inject(ActivatedRoute).paramMap.pipe(map((params) => params.get('id') ?? '')),
    { initialValue: '' },
  );

  protected readonly sorts = SORTS;
  protected readonly sort = signal<MemberSort>('name');
  protected readonly currentLanguage = this.language.current;
  protected readonly shelf = injectQuery(() => this.queries.library(this.id()));
  protected readonly now = readAt(this.shelf);

  /**
   * Wins over the games read before: a refetch that is refused keeps the last data, and a member
   * who no longer shares their library must not stay on screen.
   */
  protected readonly unknown = computed(() => {
    const error = this.shelf.error();
    return error instanceof ApiFailure && error.code === 'unknown_member';
  });

  protected readonly count = computed(() =>
    formatCount(this.shelf.data()?.games.length ?? 0, this.language.current()),
  );

  protected readonly shown = computed((): readonly MemberGame[] => {
    const games = [...(this.shelf.data()?.games ?? [])];
    if (this.sort() === 'playtime') {
      // The most played first; a game whose time is not said comes last, by title as it was given.
      games.sort((a, b) => (b.playtime_seconds ?? -1) - (a.playtime_seconds ?? -1));
    }
    return games;
  });

  constructor() {
    // The document is named as the page heads itself: after the member once they are read.
    inject(ScreenTitle).named(
      computed(() => {
        const member = this.unknown() ? undefined : this.shelf.data()?.member;
        return member ? { name: member.display_name } : null;
      }),
    );
  }

  protected pickSort(event: Event): void {
    const value = (event.target as HTMLSelectElement).value;
    if ((SORTS as readonly string[]).includes(value)) this.sort.set(value as MemberSort);
  }
}

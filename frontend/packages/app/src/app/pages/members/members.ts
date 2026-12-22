import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoDirective } from '@jsverse/transloco';
import { injectQuery } from '@tanstack/angular-query';
import { MemberQueries } from '@respawn/data';
import { Placeholder, Skeleton } from '@respawn/ui';
import { QueryFailure } from '@app/components/query-failure/query-failure';

/**
 * The members who share something with the account, each with the parts they share. A member
 * who shares their library leads to it; one who shares only their opinions or their activity is
 * listed, with nothing to open yet: those parts are shown over the library.
 */
@Component({
  selector: 'rs-members',
  imports: [RouterLink, TranslocoDirective, Placeholder, QueryFailure, Skeleton],
  templateUrl: './members.html',
})
export class Members {
  /** The parts a member may share, in the order the account screen offers them. */
  protected readonly parts = ['library', 'opinions', 'activity'] as const;
  private readonly queries = inject(MemberQueries);
  protected readonly members = injectQuery(() => this.queries.members());
}

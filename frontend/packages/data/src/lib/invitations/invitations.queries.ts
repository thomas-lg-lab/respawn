import { Service, inject } from '@angular/core';
import { QueryClient, mutationOptions, queryOptions } from '@tanstack/angular-query';
import { Api } from '../api/api';
import type { Invitation, InvitationCheck, NewInvitation } from '../models/models';

/** The keys of the invitations: the administrator's list, and one link's check. */
export const invitationKeys = {
  pending: ['invitations'] as const,
  check: (token: string) => ['invitation-check', token] as const,
};

/** The path of the screen an invitation's link opens. */
export const INVITATION_PATH = '/invitation';

/**
 * The link an administrator passes on. The token is after a `#`, which no browser sends to a
 * server: it reaches the API only in the bodies the invitation's screen sends.
 */
export function invitationLink(origin: string, token: string): string {
  return `${origin}${INVITATION_PATH}#${encodeURIComponent(token)}`;
}

/** The token a link carries, from the part after its `#`; none when it carries none. */
export function invitationToken(fragment: string | null | undefined): string | null {
  const raw = (fragment ?? '').replace(/^#/, '');
  if (!raw) return null;
  try {
    return decodeURIComponent(raw);
  } catch {
    return raw;
  }
}

/**
 * Invitations: the administrator makes, lists and takes them back; the screen a link opens
 * asks whether one still lets someone in, and holds it for a sign-in through a provider. A new invitation's token is kept nowhere but in the
 * answer the card shows, and is gone with it.
 */
@Service()
export class InvitationQueries {
  private readonly api = inject(Api);
  private readonly client = inject(QueryClient);

  /** The invitations still to be used, the oldest first. */
  pending() {
    return queryOptions({
      queryKey: invitationKeys.pending,
      queryFn: () => this.api.get<Invitation[]>('/instance/invitations'),
    });
  }

  /** Makes an invitation. Its answer holds the token: not kept once the card lets go of it. */
  create() {
    return mutationOptions({
      mutationFn: () => this.api.post<NewInvitation>('/instance/invitations', {}),
      onSuccess: () => this.client.invalidateQueries({ queryKey: invitationKeys.pending }),
      gcTime: 0,
    });
  }

  /** Takes back an invitation nobody used: it leaves the list at once. */
  revoke() {
    return mutationOptions({
      mutationFn: (id: string) =>
        this.api.delete<void>(`/instance/invitations/${encodeURIComponent(id)}`),
      onSuccess: (_, id) =>
        this.client.setQueryData<Invitation[]>(invitationKeys.pending, (known) =>
          known?.filter((invitation) => invitation.id !== id),
        ),
      onSettled: () => this.client.invalidateQueries({ queryKey: invitationKeys.pending }),
    });
  }

  /**
   * Keeps the link's invitation for the sign-in through a provider that follows: the browser
   * holds it in a cookie only that sign-in reads, so that it is never in an address. The
   * token is not kept once the screen lets go of it.
   */
  hold() {
    return mutationOptions({
      mutationFn: (token: string) => this.api.post<void>('/invitations/hold', { token }),
      gcTime: 0,
    });
  }

  /**
   * Whether the link's invitation still lets someone in. Asked once per visit to its screen:
   * a refusal is an answer, not something to try again, and nothing of it outlives the screen.
   */
  check(token: string) {
    return queryOptions({
      queryKey: invitationKeys.check(token),
      queryFn: () => this.api.post<InvitationCheck>('/invitations/check', { token }),
      retry: false,
      staleTime: Infinity,
      gcTime: 0,
      refetchOnWindowFocus: false,
    });
  }
}

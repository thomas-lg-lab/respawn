import type { Routes } from '@angular/router';
import { devRoutes } from './dev-routes';
import { administratorOnly, signedInOnly, signedOutOnly } from './session/session.guards';

/**
 * The screens. Each is a chunk of its own, fetched when first shown. The API process serves
 * the document for every one of these addresses, so a reload or a shared link lands on the
 * same screen. A screen's `title` is the key of its name among the translations: `ScreenTitle`
 * writes the document's title from it.
 */
export const routes: Routes = [
  {
    path: 'sign-in',
    title: 'signIn.title',
    canActivate: [signedOutOnly],
    loadComponent: () => import('./pages/sign-in/sign-in').then((m) => m.SignIn),
  },
  {
    // An invitation's link: whoever opens it has no account yet, so no guard. Its token is
    // after the address's `#`, which the screen reads.
    path: 'invitation',
    title: 'invitation.title',
    loadComponent: () => import('./pages/invitation/invitation').then((m) => m.Invitation),
  },
  ...devRoutes,
  {
    path: '',
    canActivate: [signedInOnly],
    loadComponent: () => import('./layout/shell').then((m) => m.Shell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        title: 'home.title',
        loadComponent: () => import('./pages/home/home').then((m) => m.Home),
      },
      {
        path: 'library',
        title: 'library.title',
        loadComponent: () => import('./pages/library/library').then((m) => m.Library),
      },
      {
        path: 'time',
        title: 'time.title',
        loadComponent: () => import('./pages/time/time').then((m) => m.Time),
      },
      {
        path: 'wishlist',
        title: 'wishlist.title',
        loadComponent: () => import('./pages/wishlist/wishlist').then((m) => m.Wishlist),
      },
      {
        path: 'members',
        title: 'members.title',
        loadComponent: () => import('./pages/members/members').then((m) => m.Members),
      },
      {
        // A member's library: reached from the members, under their tab.
        path: 'members/:id',
        title: 'member.title',
        loadComponent: () => import('./pages/member/member').then((m) => m.Member),
      },
      {
        // The games that may be finished, one at a time: reached from the home, never from a tab.
        path: 'maybe-finished',
        title: 'deck.title',
        loadComponent: () =>
          import('./pages/maybe-finished/maybe-finished').then((m) => m.MaybeFinished),
      },
      {
        // The games proposed to play next, all of them: reached from the home, never from a tab.
        path: 'next-games',
        title: 'next.title',
        loadComponent: () => import('./pages/next-games/next-games').then((m) => m.NextGames),
      },
      {
        // A game's page: reached from a game wherever one is shown, never from a tab.
        path: 'games/:id',
        title: 'game.title',
        loadComponent: () => import('./pages/game/game').then((m) => m.Game),
      },
      {
        // Reached from the account menu, not from a tab. One screen, with a tab of its own per
        // section: each has an address, so that a link can lead to it and come back to it.
        path: 'account',
        title: 'account.title',
        loadComponent: () => import('./pages/account/account').then((m) => m.Account),
        children: [
          { path: '', children: [], data: { section: 'account' } },
          { path: 'linked', children: [], data: { section: 'linked' } },
          { path: 'sharing', children: [], data: { section: 'sharing' } },
          { path: 'tokens', children: [], data: { section: 'tokens' } },
          {
            path: 'instance',
            canActivate: [administratorOnly],
            children: [],
            data: { section: 'instance' },
          },
        ],
      },
    ],
  },
  {
    path: '**',
    title: 'notFound.title',
    loadComponent: () => import('./pages/not-found/not-found').then((m) => m.NotFound),
  },
];

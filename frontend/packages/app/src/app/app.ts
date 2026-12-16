import { Location } from '@angular/common';
import {
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  type ActivatedRouteSnapshot,
  NavigationEnd,
  NavigationError,
  type Route,
  RouteConfigLoadEnd,
  RouteConfigLoadStart,
  Router,
  RouterOutlet,
} from '@angular/router';
import { filter } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import { Banner, Button } from '@respawn/ui';
import { focusScreen } from './layout/screen-focus';
import { Leave } from './session/leave';

/**
 * The root: the screen the address names, and nothing else. It is the `app` container every
 * `wide:` style measures, so the layout follows the width the app is given, not the window's.
 *
 * Until the first screen is there, it says that the app is on its way. Getting to a screen
 * can take a while: a guard asks who is signed in, and the API may be slow to say (its
 * database away). Without a word the page would stay empty for as long. When that first screen
 * fails, it says so, and offers to load the app again.
 *
 * A later screen that cannot be fetched is loaded as a document: the instance was most likely
 * upgraded since, and no longer has the chunks of the build this tab runs. That load starts on a
 * first screen, which never loads itself again, so it cannot loop.
 *
 * Once another screen is shown, the focus is on its `main`: the link that led there is gone
 * with the screen it stood on, and a keyboard or a screen reader starts again from the new
 * content, not from the top of the page. A navigation that stays on the screen (a filter, a
 * search written on the address) leaves the focus where it is, and so does the first screen.
 */
@Component({
  selector: 'rs-root',
  imports: [RouterOutlet, TranslocoDirective, Banner, Button],
  host: { class: 'app-container block min-h-dvh' },
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);
  private readonly location = inject(Location);
  protected readonly leave = inject(Leave);

  /** No navigation has ended yet: no screen is drawn. */
  protected readonly starting = computed(() => this.router.lastSuccessfulNavigation() === null);
  /** The first screen failed: nothing else is on its way. */
  protected readonly failed = signal(false);

  constructor() {
    let shown: string | null = null;
    this.router.events
      .pipe(
        filter((event): event is NavigationEnd => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe((event) => {
        const screen =
          screenOf(this.router.routerState.snapshot.root) ?? pathOf(event.urlAfterRedirects);
        const moved = shown !== null && screen !== shown;
        shown = screen;
        if (moved)
          afterNextRender({ write: () => this.focusScreen() }, { injector: this.injector });
      });
    this.followFailures();
  }

  private followFailures(): void {
    // A route whose fetch failed never ends: that tells it from a screen that fails on its own,
    // which would only fail again once loaded as a document.
    const fetching = new Set<Route>();
    this.router.events.pipe(takeUntilDestroyed()).subscribe((event) => {
      if (event instanceof RouteConfigLoadStart) fetching.add(event.route);
      else if (event instanceof RouteConfigLoadEnd) fetching.delete(event.route);
      else if (event instanceof NavigationError) {
        if (this.starting()) {
          // The router has just put the address back to `/`: a reload would open the home, and an
          // invitation would lose the token its address carries.
          this.location.replaceState(event.url);
          this.failed.set(true);
        } else if (fetching.size) this.leave.to(event.url);
      }
    });
  }

  private focusScreen(): void {
    focusScreen(this.host.querySelector<HTMLElement>('main'));
  }
}

/**
 * The screen shown: the address of the deepest route that brings a component. Its tabs, child
 * routes that bring none (the account's), are the same screen, and keep the focus on the tab.
 */
function screenOf(root: ActivatedRouteSnapshot): string | null {
  let screen: string | null = null;
  for (let route: ActivatedRouteSnapshot | null = root; route; route = route.firstChild) {
    if (route.component) {
      screen =
        '/' + route.pathFromRoot.flatMap((step) => step.url.map((part) => part.path)).join('/');
    }
  }
  return screen;
}

/** The screen an address shows: its path, without what it asks of that screen. */
function pathOf(address: string): string {
  return address.split(/[;?#]/, 1)[0] ?? address;
}

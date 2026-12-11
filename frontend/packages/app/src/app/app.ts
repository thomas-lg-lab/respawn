import { Component, ElementRef, Injector, afterNextRender, computed, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { type ActivatedRouteSnapshot, NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import { focusScreen } from './layout/screen-focus';

/**
 * The root: the screen the address names, and nothing else. It is the `app` container every
 * `wide:` style measures, so the layout follows the width the app is given, not the window's.
 *
 * Until the first screen is there, it says that the app is on its way. Getting to a screen
 * can take a while: a guard asks who is signed in, and the API may be slow to say (its
 * database away). Without a word the page would stay empty for as long.
 *
 * Once another screen is shown, the focus is on its `main`: the link that led there is gone
 * with the screen it stood on, and a keyboard or a screen reader starts again from the new
 * content, not from the top of the page. A navigation that stays on the screen (a filter, a
 * search written on the address) leaves the focus where it is, and so does the first screen.
 */
@Component({
  selector: 'rs-root',
  imports: [RouterOutlet, TranslocoDirective],
  host: { class: 'app-container block min-h-dvh' },
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  private readonly router = inject(Router);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly injector = inject(Injector);

  /** No navigation has ended yet: no screen is drawn. */
  protected readonly starting = computed(() => this.router.lastSuccessfulNavigation() === null);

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

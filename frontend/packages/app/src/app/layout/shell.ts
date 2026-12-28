import { Location } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { filter } from 'rxjs';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  AccountQueries,
  GameQueries,
  LibraryQueries,
  LinkedAccountQueries,
  PROVIDER_OUTCOME,
  TimeZoneQueries,
  providerOutcome,
  providerSignInAddress,
} from '@respawn/data';
import { Banner, Logo, Tab } from '@respawn/ui';
import { type Character, DisplaySettings, type Theme } from '@app/settings/display-settings';
import { injectMutation, injectQuery } from '@tanstack/angular-query';
import { AccountMenu, type LinkableProvider } from '@app/components/account-menu/account-menu';
import { GameSearch } from '@app/components/game-search/game-search';
import { failureKey } from '@app/errors/failure-message';
import { LIBRARY_SEARCH } from '@app/games/game-list';
import {
  ORIGINS,
  type Origin,
  cameFrom,
  cameThroughGame,
  gamePage,
  gamePageOrigin,
  isGamePage,
  originOf,
} from '@app/games/game-page';
import { type Language, LanguageSetting } from '@app/i18n/language';
import { saidOnce, withoutSaidOnce } from '@app/session/said-once';

/** The screens a tab leads to, in the order of the tabs, each with its address and the key of its name. */
const TABS = (
  [
    { screen: 'home', label: 'nav.home' },
    { screen: 'library', label: 'nav.library' },
    { screen: 'time', label: 'nav.time' },
    { screen: 'wishlist', label: 'nav.wishlist' },
    { screen: 'members', label: 'nav.members' },
  ] as const
).map((tab) => ({ ...tab, path: ORIGINS[tab.screen] }));

/**
 * The screens reached from the home alone, which stand under its tab: the deck of maybe finished,
 * and the next games.
 */
const UNDER_HOME = /^\/(?:maybe-finished|next-games)(?:[;?#]|$)/;

/** The screens a game's page leads back to that have no tab: they stand under the home's. */
const UNDER_HOME_ORIGINS: readonly Origin[] = ['next'];

/** A member's library, which stands under the members' tab. */
const UNDER_MEMBERS = /^\/members\/[^/?#;]+/;

/**
 * The frame of the signed-in screens: the header, with the tabs, the search and the account
 * menu, and the screen under it; on a phone the tabs are a bar at the foot of the window. It
 * is where the menu's requests meet what answers them: the settings, shown at once and kept
 * on the account, the providers to link, and the sign-out; and where a title that was
 * searched leads to the Library, and a game chosen in the search to its page. A link through a
 * provider comes back to the screen it started from, and what came of it is said here.
 *
 * It also keeps the linked accounts in view, whatever the screen: that is where the end of a
 * sync is learnt, and the library a screen shows must not wait for the home to learn it.
 */
@Component({
  selector: 'rs-shell',
  imports: [
    RouterLink,
    RouterOutlet,
    TranslocoDirective,
    Banner,
    Logo,
    Tab,
    AccountMenu,
    GameSearch,
  ],
  // As tall as the window at least, so the bar of tabs has a foot to stick to.
  host: { class: 'flex min-h-dvh flex-col' },
  templateUrl: './shell.html',
})
export class Shell {
  private readonly queries = inject(AccountQueries);
  private readonly linkedAccounts = inject(LinkedAccountQueries);
  private readonly gameQueries = inject(GameQueries);
  private readonly library = inject(LibraryQueries);
  private readonly router = inject(Router);
  private readonly location = inject(Location);

  protected readonly display = inject(DisplaySettings);
  protected readonly language = inject(LanguageSetting);
  protected readonly failureKey = failureKey;
  protected readonly tabs = TABS;

  protected readonly me = injectQuery(() => this.queries.me());
  protected readonly signingOut = injectMutation(() => this.queries.signOut());
  protected readonly savingSettings = injectMutation(() => this.queries.saveSettings());
  /** The language last picked could not be loaded. */
  protected readonly languageUnavailable = signal(false);
  /** The providers, and which ones the account is linked to, asked once the menu that shows them is opened. */
  protected readonly menuOpened = signal(false);
  protected readonly accountProviders = injectQuery(() => ({
    ...this.queries.providers(),
    enabled: this.menuOpened(),
  }));
  /** The sources the instance credits, said in the same menu: asked with it. */
  protected readonly credits = injectQuery(() => ({
    ...this.gameQueries.credits(),
    enabled: this.menuOpened(),
  }));
  /**
   * What the menu could not read of the two, said by the refusal's code: an instance with no
   * provider is not one whose providers could not be told.
   */
  protected readonly menuRefusal = computed(() => {
    const refusal = this.accountProviders.error() ?? this.credits.error();
    return refusal ? failureKey(refusal) : null;
  });

  /**
   * The games the search suggests from, asked once its field is first used: a screen that
   * shows the library has read them already, and they are not asked twice.
   */
  protected readonly searchOpened = signal(false);
  protected readonly games = injectQuery(() => ({
    ...this.library.games(),
    enabled: this.searchOpened(),
  }));

  /** The address of the screen, as the last navigation left it. */
  private readonly address = signal(this.router.url);

  /**
   * On a game's page, the screen it was reached from, as its navigation said it: the page's back
   * link names the same one. Read at each navigation, as the address is.
   */
  private readonly gameOrigin = signal(this.gameOriginOf(this.router.url));

  /**
   * What each tab says of the screen, as `aria-current`: `page` on the screen's own address,
   * whatever a return from a provider or from Steam wrote after it; on a game's page, `true`
   * on the tab of the screen it came from, a place the page stands under and is not.
   */
  protected readonly currentTab = computed((): Partial<Record<Origin, 'page' | 'true'>> => {
    if (UNDER_HOME.test(this.address())) return { home: 'true' };
    if (UNDER_MEMBERS.test(this.address())) return { members: 'true' };
    const screen = originOf(this.address());
    if (screen) return { [screen]: 'page' };
    const game = this.gameOrigin();
    if (game && UNDER_HOME_ORIGINS.includes(game)) return { home: 'true' };
    return game ? { [game]: 'true' } : {};
  });

  /**
   * What came of a link through a provider, as the API wrote it on the address it came back to.
   * Said until the visitor moves on, and once: the word is taken off the browser's address.
   */
  protected readonly cameBack = computed(() =>
    providerOutcome(this.router.parseUrl(this.address()).queryParamMap.get(PROVIDER_OUTCOME)),
  );

  /**
   * The providers: the ones linked already, and the others to link, each coming back to this
   * screen, without what its address said for one arrival (the word of a previous link).
   */
  protected readonly providers = computed<LinkableProvider[]>(() => {
    const back = withoutSaidOnce(this.router, this.address());
    return (this.accountProviders.data() ?? []).map((provider) => ({
      ...provider,
      address: providerSignInAddress(provider.name, back, true),
    }));
  });

  constructor() {
    saidOnce(this.location, this.router, PROVIDER_OUTCOME);

    // Watched here and shown by the screens that need them: asked again when the window is
    // back in front and while a sync is awaited, on the library and the time map too.
    injectQuery(() => this.linkedAccounts.list());

    // An account with no time zone is given this browser's, once: its days are then its owner's.
    void inject(TimeZoneQueries).adoptBrowserZone();

    // A warning about a pick, or about a sign-out that failed, speaks of the screen it was made
    // on: the next one starts clear. A sign-out still on its way is left to end.
    this.router.events
      .pipe(
        filter((event): event is NavigationEnd => event instanceof NavigationEnd),
        takeUntilDestroyed(),
      )
      .subscribe((event) => {
        this.savingSettings.reset();
        if (!this.signingOut.isPending()) this.signingOut.reset();
        this.address.set(event.urlAfterRedirects);
        this.gameOrigin.set(this.gameOriginOf(event.urlAfterRedirects));
      });
  }

  /**
   * A language is kept only once its translations are there, and shown. One that cannot be
   * loaded (offline, or a tab older than the version now served) is said, until a pick works.
   */
  protected async pickLanguage(language: Language): Promise<void> {
    const outcome = await this.language.use(language);
    if (outcome === 'superseded') return;
    this.languageUnavailable.set(outcome === 'unavailable');
    if (outcome === 'shown') this.saveSettings();
  }

  protected pickTheme(theme: Theme): void {
    this.display.setTheme(theme);
    this.saveSettings();
  }

  protected pickCharacter(character: Character): void {
    this.display.setCharacter(character);
    this.saveSettings();
  }

  /**
   * A title was asked for: the Library looks for it, and says so on its address. Asked again
   * for the title it already shows, it still hears it, and shows every game that bears it.
   */
  protected search(title: string): void {
    void this.router.navigate(['/library'], {
      queryParams: { [LIBRARY_SEARCH]: title },
      onSameUrlNavigation: 'reload',
    });
  }

  /**
   * A game was chosen in the search: its page, which leads back to the screen it was chosen
   * on, or to the one the game's page it was chosen on leads back to. Chosen on a screen the
   * page does not lead back to (the account), it leads to the library.
   */
  protected openGame(gameId: string): void {
    const here = originOf(this.address());
    const game = this.gameOrigin();
    const state = here ? cameFrom(here) : game ? cameThroughGame(game) : null;
    void this.router.navigate(gamePage(gameId), state ? { state } : {});
  }

  /** The screen a game's page at `address` came from, by the rule its back link follows. */
  private gameOriginOf(address: string): Origin | null {
    return isGamePage(address) ? gamePageOrigin(this.location.getState()).screen : null;
  }

  /** Asks again what the menu could not read, and only that. */
  protected retryMenu(): void {
    if (this.accountProviders.isError()) void this.accountProviders.refetch();
    if (this.credits.isError()) void this.credits.refetch();
  }

  protected signOut(): void {
    if (this.signingOut.isPending()) return;
    this.signingOut.mutate(undefined, {
      onSuccess: () => void this.router.navigateByUrl('/sign-in'),
    });
  }

  /**
   * The three as the interface shows them, or is about to for a language still loading: the
   * account holds all of them or none.
   */
  private saveSettings(): void {
    this.savingSettings.mutate({
      language: this.language.chosen(),
      theme: this.display.theme(),
      character: this.display.character(),
    });
  }
}

import {
  DestroyRef,
  type Provider,
  Service,
  type Signal,
  effect,
  inject,
  signal,
} from '@angular/core';
import { Title } from '@angular/platform-browser';
import { type RouterStateSnapshot, TitleStrategy } from '@angular/router';
import { TranslocoService } from '@jsverse/transloco';
import { LanguageSetting } from '@app/i18n/language';

/**
 * The title of the document: the screen's name, then the app's, as each tab, history entry and
 * bookmark shows it. A route's `title` is the key of the screen's name among the translations,
 * so the title follows the language as the screen does. A screen whose name is known only once
 * it is read (a game's page) gives it with {@link named}, and the route's word stands until it
 * comes.
 *
 * The router calls it once each navigation has ended; the document is written in one place,
 * from the three it depends on.
 */
@Service()
export class ScreenTitle extends TitleStrategy {
  private readonly title = inject(Title);
  private readonly transloco = inject(TranslocoService);
  private readonly language = inject(LanguageSetting);

  /** The title the document is served with: the app's name, for a screen that gives none. */
  private readonly served = this.title.getTitle();
  /** The key of the screen's name, as its route says it. */
  private readonly key = signal<string | undefined>(undefined);
  /** The name the screen shown gives itself, when it does. */
  private readonly name = signal<Signal<string | null | undefined> | null>(null);

  constructor() {
    super();
    effect(() => {
      // Read for its change: the translations of the language shown are there by then.
      this.language.current();
      const key = this.key();
      const screen = this.name()?.() || (key ? this.transloco.translate(key) : null);
      if (!screen) this.title.setTitle(this.served);
      else if (!this.served) this.title.setTitle(screen);
      else this.title.setTitle(this.transloco.translate('app.title', { screen, app: this.served }));
    });
  }

  override updateTitle(snapshot: RouterStateSnapshot): void {
    this.key.set(this.buildTitle(snapshot));
  }

  /**
   * The screen calling it names itself `name` for as long as it is shown, in place of its
   * route's word whenever `name` says something. Called from the screen's injection context.
   */
  named(name: Signal<string | null | undefined>): void {
    this.name.set(name);
    inject(DestroyRef).onDestroy(() => {
      if (this.name() === name) this.name.set(null);
    });
  }
}

/** The router names the document through {@link ScreenTitle}. */
export function provideScreenTitle(): Provider {
  return { provide: TitleStrategy, useExisting: ScreenTitle };
}

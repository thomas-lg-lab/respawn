import { Component, computed, inject, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import type { Routes } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { LanguageSetting } from '@app/i18n/language';
import { configureApp } from '@app/testing/app-testing';
import en from '@app/i18n/en.json';
import fr from '@app/i18n/fr.json';
import { routes } from '../app.routes';
import { ScreenTitle } from './screen-title';

@Component({ template: '' })
class Plain {}

/** A screen whose name is known once it is read, as a game's page. */
@Component({ template: '' })
class Named {
  static readonly name$ = signal<string | undefined>(undefined);

  constructor() {
    inject(ScreenTitle).named(
      computed(() => {
        const name = Named.name$();
        return name ? { name } : null;
      }),
    );
  }
}

const SCREENS: Routes = [
  { path: 'library', title: 'library.title', component: Plain },
  { path: 'games/:id', title: 'game.title', component: Named },
  { path: 'untitled', component: Plain },
];

describe('ScreenTitle', () => {
  let harness: RouterTestingHarness;

  beforeEach(async () => {
    localStorage.clear();
    // The document as it is served, before the app names it.
    document.title = 'respawn';
    Named.name$.set(undefined);
    configureApp('fr', [], SCREENS);
    harness = await RouterTestingHarness.create();
  });

  it("names the document after the screen, in the language shown, then the app's name", async () => {
    await harness.navigateByUrl('/library');
    await harness.fixture.whenStable();
    expect(document.title).toBe('Bibliothèque · respawn');

    await TestBed.inject(LanguageSetting).use('en');
    await harness.fixture.whenStable();
    expect(document.title).toBe('Library · respawn');
  });

  it("names a game's page after the game once it is read, and the next screen after itself", async () => {
    await harness.navigateByUrl('/games/7');
    await harness.fixture.whenStable();
    expect(document.title).toBe('Jeu · respawn');

    Named.name$.set('Hades');
    await harness.fixture.whenStable();
    expect(document.title).toBe('Hades · respawn');

    await harness.navigateByUrl('/library');
    await harness.fixture.whenStable();
    expect(document.title).toBe('Bibliothèque · respawn');
  });

  it("leaves the app's name to a screen that gives none", async () => {
    await harness.navigateByUrl('/library');
    await harness.navigateByUrl('/untitled');
    await harness.fixture.whenStable();
    expect(document.title).toBe('respawn');
  });
});

describe('the screens', () => {
  /** Every route of the app, the ones under the frame too. */
  const all = (list: Routes): Routes =>
    list.flatMap((route) => [route, ...all(route.children ?? [])]);
  const said = (translations: object, key: string): unknown =>
    key
      .split('.')
      .reduce<unknown>((at, part) => (at as Record<string, unknown>)?.[part], translations);

  it('each name the document by a key both languages have', () => {
    const screens = all(routes).filter(
      // The frame is no screen; the foundations, absent from the production build, have their own translations.
      (route) => route.loadComponent && !route.children && route.path !== 'foundations',
    );
    expect(screens.length).toBeGreaterThan(5);
    for (const screen of screens) {
      expect(typeof screen.title, screen.path).toBe('string');
      expect(typeof said(fr, screen.title as string), screen.path).toBe('string');
      expect(typeof said(en, screen.title as string), screen.path).toBe('string');
    }
  });
});

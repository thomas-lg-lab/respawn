import { Location } from '@angular/common';
import { Component } from '@angular/core';
import { type ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, RouterLink, type Routes } from '@angular/router';
import { SIGN_IN_OPTIONS, api, configureApp } from '@app/testing/app-testing';
import { Leave } from '@app/session/leave';
import { App } from './app';
// The screens are chunks the router fetches when first shown; loaded up front, as in the
// routes' spec, so a navigation finds them.
import './pages/sign-in/sign-in';

describe('App', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => api().http.verify());

  // A guard asks who is signed in before any screen is drawn, and the API can be slow to say.
  it('says that it is on its way until the first screen is there', async () => {
    configureApp('fr');
    const fixture = TestBed.createComponent(App);
    const screen = fixture.nativeElement as HTMLElement;
    const server = api();
    const wait = () => screen.querySelector('p.wait[role="status"]');

    const arrived = TestBed.inject(Router).navigateByUrl('/');
    const asked = await server.request('/me');
    await vi.waitFor(() => expect(wait()?.textContent).toContain('Chargement'));
    expect(screen.querySelector('h1')).toBeNull();

    asked.flush(
      { error: { code: 'not_signed_in', message: 'In English, for the log.' } },
      { status: 401, statusText: '' },
    );
    await server.answer('/config', SIGN_IN_OPTIONS);
    await arrived;
    await fixture.whenStable();

    expect(wait()).toBeNull();
    expect(screen.querySelector('h1')?.textContent.trim()).toBe('Connexion');
  });
});

@Component({
  imports: [RouterLink],
  template: `<main><a routerLink="/two">two</a></main>`,
})
class ScreenOne {}

@Component({
  template: `<main><button type="button">filter</button></main>`,
})
class ScreenTwo {}

describe('App, from one screen to another', () => {
  const SCREENS: Routes = [
    { path: 'one', component: ScreenOne },
    { path: 'two', component: ScreenTwo },
  ];

  const arrive = async (fixture: ComponentFixture<App>, address: string) => {
    await TestBed.inject(Router).navigateByUrl(address);
    await fixture.whenStable();
  };

  // The link followed is gone with its screen: without a target the focus falls to the page.
  it('puts the focus on the new screen, and leaves it alone on the first one', async () => {
    configureApp('fr', [], SCREENS);
    const fixture = TestBed.createComponent(App);
    const screen = fixture.nativeElement as HTMLElement;

    await arrive(fixture, '/one');
    expect(document.activeElement).toBe(document.body);

    screen.querySelector<HTMLElement>('a')!.focus();
    await arrive(fixture, '/two');
    const main = screen.querySelector('main')!;
    expect(document.activeElement).toBe(main);

    // Focusable for that moment only: a click on plain text in the screen must not focus it.
    screen.querySelector('button')!.focus();
    expect(main.hasAttribute('tabindex')).toBe(false);
    main.focus();
    expect(document.activeElement).not.toBe(main);
  });

  it('leaves the focus where it is when the screen stays, its address saying another thing', async () => {
    configureApp('fr', [], SCREENS);
    const fixture = TestBed.createComponent(App);
    const screen = fixture.nativeElement as HTMLElement;

    await arrive(fixture, '/one');
    await arrive(fixture, '/two');
    const pressed = screen.querySelector('button')!;
    pressed.focus();
    await arrive(fixture, '/two?filter=played');
    expect(document.activeElement).toBe(pressed);
  });
});

describe('App, when a screen cannot be fetched', () => {
  const gone = () => Promise.reject(new TypeError('Failed to fetch dynamically imported module'));

  @Component({ template: '' })
  class Broken {
    constructor() {
      throw new Error('a mistake of the screen');
    }
  }

  const SCREENS: Routes = [
    { path: 'one', component: ScreenOne },
    { path: 'two', component: ScreenTwo },
    { path: 'gone', loadComponent: gone },
    { path: 'broken', loadComponent: () => Promise.resolve(Broken) },
  ];

  function open() {
    configureApp('fr', [], SCREENS);
    const leave = TestBed.inject(Leave);
    const fixture = TestBed.createComponent(App);
    return {
      fixture,
      screen: fixture.nativeElement as HTMLElement,
      answers: vi.spyOn(leave, 'answers').mockResolvedValue(true),
      to: vi.spyOn(leave, 'to').mockImplementation(() => undefined),
      reload: vi.spyOn(leave, 'reload').mockImplementation(() => undefined),
      go: async (address: string) => {
        await TestBed.inject(Router)
          .navigateByUrl(address)
          .catch(() => undefined);
        await fixture.whenStable();
      },
    };
  }

  // An instance upgraded while a tab is open no longer has the chunks of the build before.
  it('loads the address as a document, which brings the new build', async () => {
    const { screen, to, go } = open();

    await go('/one');
    await go('/gone?filter=played');

    expect(to).toHaveBeenCalledExactlyOnceWith('/gone?filter=played');
    expect(screen.querySelector('[data-start-failed]')).toBeNull();
  });

  it('says that it could not start on the first screen, and reloads only when asked', async () => {
    const { screen, to, reload, go } = open();

    await go('/gone#token');

    expect(screen.querySelector('[role="alert"]')?.textContent).toContain(
      'L’application n’a pas pu démarrer.',
    );
    expect(screen.querySelector('p.wait')).toBeNull();
    expect(to).not.toHaveBeenCalled();
    expect(reload).not.toHaveBeenCalled();
    // What is loaded again is the address asked for: an invitation's carries its token.
    expect(TestBed.inject(Location).path(true)).toBe('/gone#token');

    screen.querySelector<HTMLButtonElement>('[data-start-failed] button')!.click();
    expect(reload).toHaveBeenCalledOnce();
  });

  it('keeps the screen shown while the server does not answer, and tries again when asked', async () => {
    const { fixture, screen, answers, to, go } = open();
    answers.mockResolvedValue(false);

    await go('/one');
    await go('/gone');

    expect(to).not.toHaveBeenCalled();
    expect(screen.querySelector('main a')).not.toBeNull();
    expect(screen.querySelector('[data-screen-failed] [role="alert"]')?.textContent).toContain(
      'Cet écran n’a pas pu être chargé.',
    );

    answers.mockResolvedValue(true);
    screen.querySelector<HTMLButtonElement>('[data-screen-failed] button')!.click();
    await vi.waitFor(() => expect(to).toHaveBeenCalledExactlyOnceWith('/gone'));
    await fixture.whenStable();
  });

  it('leaves the visitor where they went while the server was asked', async () => {
    const { fixture, screen, answers, to, go } = open();
    let answer!: (answers: boolean) => void;
    answers.mockReturnValue(new Promise((resolve) => (answer = resolve)));

    await go('/one');
    await go('/gone');
    await go('/two');
    answer(true);
    await fixture.whenStable();

    expect(to).not.toHaveBeenCalled();
    expect(screen.querySelector('main button')).not.toBeNull();
    expect(screen.querySelector('[data-screen-failed]')).toBeNull();
  });

  // Loaded as a document, it would fail the same.
  it('says that a screen fetched fails on its own, and offers the one before again', async () => {
    const { screen, to, reload, go } = open();

    await go('/one');
    await go('/broken');

    expect(to).not.toHaveBeenCalled();
    // The router let go of the screen before: without a word the page would be empty.
    expect(screen.querySelector('main')).toBeNull();
    expect(screen.querySelector('[data-screen-failed] [role="alert"]')?.textContent).toContain(
      'Cet écran n’a pas pu s’afficher.',
    );
    expect(TestBed.inject(Location).path()).toBe('/one');
    screen.querySelector<HTMLButtonElement>('[data-screen-failed] button')!.click();
    expect(reload).toHaveBeenCalledOnce();

    await go('/two');
    expect(screen.querySelector('[data-screen-failed]')).toBeNull();
  });

  it('does not take a fetch given up and failed since for the one of a broken screen', async () => {
    const { answers, to, go } = open();

    await go('/one');
    await Promise.all([go('/gone'), go('/two')]);
    await go('/broken');

    expect(answers).not.toHaveBeenCalled();
    expect(to).not.toHaveBeenCalled();
  });
});

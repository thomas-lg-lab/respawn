import { Component } from '@angular/core';
import { type ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, RouterLink, type Routes } from '@angular/router';
import { SIGN_IN_OPTIONS, api, configureApp } from '@app/testing/app-testing';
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
    document.body.append(screen);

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
    screen.remove();
  });

  it('leaves the focus where it is when the screen stays, its address saying another thing', async () => {
    configureApp('fr', [], SCREENS);
    const fixture = TestBed.createComponent(App);
    const screen = fixture.nativeElement as HTMLElement;
    document.body.append(screen);

    await arrive(fixture, '/one');
    await arrive(fixture, '/two');
    const pressed = screen.querySelector('button')!;
    pressed.focus();
    await arrive(fixture, '/two?filter=played');
    expect(document.activeElement).toBe(pressed);
    screen.remove();
  });
});

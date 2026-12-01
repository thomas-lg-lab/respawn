import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { GameLink } from './game-link';
import type { Origin } from './game-page';

@Component({
  imports: [GameLink],
  template: `
    <a data-from-screen [rsGameLink]="id()" [from]="from()">Hades</a>
    <a data-through-game [rsGameLink]="id()" [from]="from()" throughGame>Hades</a>
  `,
})
class Host {
  readonly id = signal('0198');
  readonly from = signal<Origin>('home');
}

describe('GameLink', () => {
  async function create() {
    TestBed.configureTestingModule({
      providers: [provideRouter([{ path: '**', children: [] }])],
    });
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;
    const link = (selector: string) => element.querySelector<HTMLAnchorElement>(selector)!;
    return { fixture, link, router: TestBed.inject(Router) };
  }

  it('leads to the game’s page, and follows the game it is given', async () => {
    const { fixture, link } = await create();
    expect(link('[data-from-screen]').getAttribute('href')).toBe('/games/0198');

    fixture.componentInstance.id.set('0199');
    await fixture.whenStable();

    expect(link('[data-from-screen]').getAttribute('href')).toBe('/games/0199');
  });

  it('carries the screen it is followed from', async () => {
    const { fixture, link, router } = await create();

    link('[data-from-screen]').click();
    await fixture.whenStable();

    expect(router.url).toBe('/games/0198');
    expect(router.lastSuccessfulNavigation()?.extras.state).toEqual({ from: 'home' });
  });

  it('says it was followed through a game on a game’s page, and keeps up with its screen', async () => {
    const { fixture, link, router } = await create();
    fixture.componentInstance.from.set('time');
    await fixture.whenStable();

    link('[data-through-game]').click();
    await fixture.whenStable();

    expect(router.lastSuccessfulNavigation()?.extras.state).toEqual({
      from: 'time',
      throughGame: true,
    });
  });
});

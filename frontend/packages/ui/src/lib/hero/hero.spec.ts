import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Hero } from './hero';

@Component({
  imports: [Hero],
  template: `<rs-hero [hue]="42" letter="E"><h2>Elden Ring</h2></rs-hero>`,
})
class Host {}

describe('Hero', () => {
  it('stands its words on a ground of the hue it is given, drawn as in the dark theme', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const hero = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>('rs-hero')!;

    expect(hero.style.getPropertyValue('--rs-hero-hue')).toBe('42');
    expect(hero.getAttribute('data-theme')).toBe('dark');
    expect(hero.querySelector('h2')?.textContent).toBe('Elden Ring');
  });

  it('keeps its letter away from screen readers', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const letter = (fixture.nativeElement as HTMLElement).querySelector('.letter')!;

    expect(letter.textContent).toBe('E');
    expect(letter.getAttribute('aria-hidden')).toBe('true');
  });

  it('stands its words on the artwork when it has one, in the place of the letter', async () => {
    const fixture = TestBed.createComponent(WithArt);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    const art = element.querySelector('img')!;
    expect(art.getAttribute('src')).toBe('/api/v1/games/1/hero');
    expect(art.getAttribute('alt')).toBe('');
    expect(element.querySelector('.letter')).toBeNull();
  });

  it('goes back to its ground and its letter when the artwork does not load', async () => {
    const fixture = TestBed.createComponent(WithArt);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    element.querySelector('img')!.dispatchEvent(new Event('error'));
    await fixture.whenStable();

    expect(element.querySelector('img')).toBeNull();
    expect(element.querySelector('.letter')?.textContent).toBe('E');
  });
});

@Component({
  imports: [Hero],
  template: `<rs-hero [hue]="42" letter="E" art="/api/v1/games/1/hero"
    ><h2>Elden Ring</h2></rs-hero
  >`,
})
class WithArt {}

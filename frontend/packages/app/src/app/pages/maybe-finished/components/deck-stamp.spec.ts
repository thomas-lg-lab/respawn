import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { testTranslations } from '@app/testing/translations';
import type { DeckAnswer } from '../deck';
import { DeckStamp } from './deck-stamp';

@Component({
  imports: [DeckStamp],
  template: `<rs-deck-stamp [answer]="answer()" [shown]="shown()" />`,
})
class Host {
  readonly answer = signal<DeckAnswer>('finished');
  readonly shown = signal(0);
}

describe('DeckStamp', () => {
  async function create() {
    TestBed.configureTestingModule({ imports: [testTranslations('fr')] });
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const stamp = (fixture.nativeElement as HTMLElement).querySelector<HTMLElement>(
      'rs-deck-stamp',
    )!;
    return { fixture, stamp };
  }

  it('says its answer, which screen readers hear from its button instead', async () => {
    const { fixture, stamp } = await create();

    expect(stamp.textContent?.trim()).toBe('FINI');
    expect(stamp.dataset['stamp']).toBe('finished');
    expect(stamp.getAttribute('aria-hidden')).toBe('true');

    fixture.componentInstance.answer.set('not_finished');
    await fixture.whenStable();

    expect(stamp.textContent?.trim()).toBe('PAS FINI');
    expect(stamp.dataset['stamp']).toBe('not_finished');
  });

  it('shows nothing at rest, grows as the card leans, and pops once letting go would answer', async () => {
    const { fixture, stamp } = await create();
    expect(stamp.style.opacity).toBe('0');
    expect(stamp.style.scale).toBe('0.7');

    fixture.componentInstance.shown.set(0.5);
    await fixture.whenStable();
    expect(stamp.style.opacity).toBe('0.5');
    expect(stamp.style.scale).toBe('0.85');

    fixture.componentInstance.shown.set(1);
    await fixture.whenStable();
    expect(stamp.style.opacity).toBe('1');
    expect(stamp.style.scale).toBe('1.08');
  });
});

import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Heart } from './heart';

@Component({
  imports: [Heart],
  template: `<rs-heart [filled]="filled()" />`,
})
class Host {
  readonly filled = signal(false);
}

describe('Heart', () => {
  it('is a decoration, full or its outline alone', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const heart = (fixture.nativeElement as HTMLElement).querySelector('rs-heart')!;

    expect(heart.getAttribute('aria-hidden')).toBe('true');
    expect(heart.hasAttribute('data-filled')).toBe(false);
    expect(heart.querySelector('path')!.getAttribute('fill-rule')).toBe('evenodd');

    fixture.componentInstance.filled.set(true);
    await fixture.whenStable();
    expect(heart.hasAttribute('data-filled')).toBe(true);
    expect(heart.querySelector('path')!.getAttribute('fill-rule')).toBeNull();
  });
});

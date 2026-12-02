import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Ribbon } from './ribbon';

@Component({
  imports: [Ribbon],
  template: `<rs-ribbon [filled]="filled()" />`,
})
class Host {
  readonly filled = signal(false);
}

describe('Ribbon', () => {
  it('bumps its heart only when it becomes filled while shown', async () => {
    const fixture = TestBed.createComponent(Host);
    fixture.componentInstance.filled.set(true);
    await fixture.whenStable();
    const ribbon = (fixture.nativeElement as HTMLElement).querySelector('rs-ribbon')!;
    // Already a favourite when drawn: no bump.
    expect(ribbon.hasAttribute('data-bump')).toBe(false);

    fixture.componentInstance.filled.set(false);
    await fixture.whenStable();
    expect(ribbon.hasAttribute('data-bump')).toBe(false);

    fixture.componentInstance.filled.set(true);
    await fixture.whenStable();
    expect(ribbon.hasAttribute('data-bump')).toBe(true);
  });

  it('is a decoration, its heart full once filled', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const ribbon = (fixture.nativeElement as HTMLElement).querySelector('rs-ribbon')!;

    expect(ribbon.getAttribute('aria-hidden')).toBe('true');
    expect(ribbon.hasAttribute('data-filled')).toBe(false);
    expect(ribbon.querySelector('rs-heart')!.hasAttribute('data-filled')).toBe(false);

    fixture.componentInstance.filled.set(true);
    await fixture.whenStable();
    expect(ribbon.hasAttribute('data-filled')).toBe(true);
    expect(ribbon.querySelector('rs-heart')!.hasAttribute('data-filled')).toBe(true);
  });
});

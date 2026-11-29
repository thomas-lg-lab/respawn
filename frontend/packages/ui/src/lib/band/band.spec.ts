import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Band } from './band';

@Component({
  imports: [Band],
  template: `<rs-band [hue]="40" src="/api/v1/games/1/hero" (failed)="failed = failed + 1" />`,
})
class Host {
  failed = 0;
}

describe('Band', () => {
  async function create() {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    return { fixture, element: fixture.nativeElement as HTMLElement };
  }

  it('shows the image at once, as a decoration', async () => {
    const { element } = await create();

    const image = element.querySelector('img')!;
    expect(image.getAttribute('src')).toBe('/api/v1/games/1/hero');
    expect(image.getAttribute('alt')).toBe('');
    expect(image.getAttribute('loading')).toBe('eager');
    expect(element.querySelector('rs-band')!.getAttribute('aria-hidden')).toBe('true');
  });

  it('says when the image does not load', async () => {
    const { fixture, element } = await create();

    element.querySelector('img')!.dispatchEvent(new Event('error'));

    expect(fixture.componentInstance.failed).toBe(1);
  });
});

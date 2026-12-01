import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Placeholder } from './placeholder';

@Component({
  imports: [Placeholder],
  template: `<rs-placeholder class="grid" label="Loading the library"
    ><i data-block></i
  ></rs-placeholder>`,
})
class Host {}

describe('Placeholder', () => {
  it('says once, to screen readers only, what is awaited, around what stands in for it', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const placeholder = (fixture.nativeElement as HTMLElement).querySelector('rs-placeholder')!;

    expect(placeholder.getAttribute('role')).toBe('status');
    expect(placeholder.querySelector('.label')?.textContent).toBe('Loading the library');
    expect(placeholder.querySelector('[data-block]')).not.toBeNull();
    expect(placeholder.classList).toContain('grid');
  });
});

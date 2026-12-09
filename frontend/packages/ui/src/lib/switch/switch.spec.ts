import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Switch } from './switch';

@Component({
  imports: [Switch],
  template: `<button rsSwitch [checked]="checked()"><span class="sr-only">Share</span></button>`,
})
class Host {
  readonly checked = signal(false);
}

describe('Switch', () => {
  it('says whether it is on as a switch, and never submits a form', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const button = (fixture.nativeElement as HTMLElement).querySelector('button')!;

    expect(button.getAttribute('role')).toBe('switch');
    expect(button.getAttribute('type')).toBe('button');
    expect(button.getAttribute('aria-checked')).toBe('false');
    expect(button.textContent?.trim()).toBe('Share');

    fixture.componentInstance.checked.set(true);
    await fixture.whenStable();
    expect(button.getAttribute('aria-checked')).toBe('true');
  });
});

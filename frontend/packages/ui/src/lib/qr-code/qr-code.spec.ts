import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { QrCode } from './qr-code';

@Component({
  imports: [QrCode],
  template: `<rs-qr-code [value]="value()" label="Invitation link" />`,
})
class Host {
  readonly value = signal('https://example.org/invitation#token');
}

describe('QrCode', () => {
  it('draws the code as one named image, with its quiet zone, and follows its value', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const svg = (fixture.nativeElement as HTMLElement).querySelector('svg')!;

    expect(svg.getAttribute('role')).toBe('img');
    expect(svg.getAttribute('aria-label')).toBe('Invitation link');
    const [, , width] = svg.getAttribute('viewBox')!.split(' ').map(Number);
    // Version 2 or more for an address this long: 25 modules, and 4 of quiet zone each side.
    expect(width).toBeGreaterThanOrEqual(25 + 8);
    const drawn = svg.querySelector('path')!.getAttribute('d')!;
    // Nothing is drawn in the quiet zone: no run starts before its fourth module.
    expect(drawn).toMatch(/^M4 4h7/);

    fixture.componentInstance.value.set('https://example.org/invitation#another');
    await fixture.whenStable();
    expect(svg.querySelector('path')!.getAttribute('d')).not.toBe(drawn);
  });
});

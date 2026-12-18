import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Select } from './select';

@Component({
  imports: [Select],
  template: `
    <select rsSelect [quiet]="quiet()">
      <option value="name">Title</option>
      <option value="playtime" selected>Playtime</option>
    </select>
  `,
})
class Host {
  readonly quiet = signal(false);
}

describe('Select', () => {
  it('stays the native list, with its options', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const select = (fixture.nativeElement as HTMLElement).querySelector('select')!;

    expect(select.options).toHaveLength(2);
    expect(select.value).toBe('playtime');
  });

  it('says it is quiet only when it is', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();
    const select = (fixture.nativeElement as HTMLElement).querySelector('select')!;
    expect(select.hasAttribute('data-quiet')).toBe(false);

    fixture.componentInstance.quiet.set(true);
    await fixture.whenStable();
    expect(select.hasAttribute('data-quiet')).toBe(true);
  });
});

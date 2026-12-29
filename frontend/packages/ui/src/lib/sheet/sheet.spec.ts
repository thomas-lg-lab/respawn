import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Sheet } from './sheet';

@Component({
  imports: [Sheet],
  template: `<button type="button" id="opener" (click)="sheet.open()">Filters</button>
    <dialog rsSheet #sheet="rsSheet" aria-label="Filters">
      @if (sheet.shown()) {
        <p>Pick some</p>
        <button type="button" id="inside" (click)="sheet.close()">Done</button>
      }
    </dialog>`,
})
class Host {}

describe('Sheet', () => {
  async function opened() {
    const fixture = TestBed.createComponent(Host);
    const element = fixture.nativeElement as HTMLElement;
    document.body.append(element);
    await fixture.whenStable();
    const sheet = element.querySelector('dialog')!;
    expect(sheet.open).toBe(false);
    expect(element.querySelector('#inside')).toBeNull();

    element.querySelector<HTMLButtonElement>('#opener')!.click();
    await fixture.whenStable();
    return { sheet, inside: element.querySelector<HTMLButtonElement>('#inside')! };
  }

  afterEach(() => document.body.replaceChildren());

  it('makes what it holds as it opens, and drops it as it closes', async () => {
    const { sheet, inside } = await opened();
    expect(sheet.open).toBe(true);

    inside.click();
    await vi.waitFor(() => expect(sheet.querySelector('#inside')).toBeNull());
    expect(sheet.open).toBe(false);
  });

  it('closes on a press outside, not on one inside', async () => {
    const { sheet } = await opened();

    sheet.querySelector('p')!.click();
    expect(sheet.open).toBe(true);

    sheet.click();
    expect(sheet.open).toBe(false);
  });
});

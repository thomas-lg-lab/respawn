import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { testTranslations } from '@app/testing/translations';
import { QueryFailure } from './query-failure';

@Component({
  imports: [QueryFailure],
  template: `
    <main>
      @if (refused()) {
        <rs-query-failure [error]="null" (retry)="asked()" />
      }
      <a href="#elsewhere">Elsewhere</a>
    </main>
  `,
})
class Screen {
  readonly refused = signal(true);
  asked = () => this.refused.set(false);
}

describe('QueryFailure', () => {
  async function open() {
    TestBed.configureTestingModule({ imports: [testTranslations('fr')] });
    const fixture = TestBed.createComponent(Screen);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    const retry = () => root.querySelector<HTMLButtonElement>('[data-retry]');
    retry()!.focus();
    return {
      fixture,
      screen: fixture.componentInstance,
      main: root.querySelector('main')!,
      elsewhere: root.querySelector('a')!,
      retry,
    };
  }

  it('gives the focus to the screen when asking again takes the button away', async () => {
    const { fixture, screen, main, elsewhere, retry } = await open();

    retry()!.click();
    await vi.waitFor(() => expect(document.activeElement).toBe(main));
    expect(retry()).toBeNull();

    screen.refused.set(true);
    await fixture.whenStable();
    expect(retry()).not.toBeNull();
    expect(document.activeElement).toBe(main);

    elsewhere.focus();
    expect(main.hasAttribute('tabindex')).toBe(false);
  });

  it('keeps the focus on the button while it stays, and gives it to the screen after', async () => {
    const { fixture, screen, main, retry } = await open();
    screen.asked = () => undefined;

    retry()!.click();
    await fixture.whenStable();
    expect(document.activeElement).toBe(retry());

    screen.refused.set(false);
    await vi.waitFor(() => expect(document.activeElement).toBe(main));
  });

  it('leaves the focus where the visitor moved it meanwhile', async () => {
    const { fixture, screen, elsewhere, retry } = await open();
    screen.asked = () => undefined;

    retry()!.click();
    elsewhere.focus();
    screen.refused.set(false);
    await fixture.whenStable();
    await new Promise((turn) => setTimeout(turn));
    await fixture.whenStable();
    expect(document.activeElement).toBe(elsewhere);
  });
});

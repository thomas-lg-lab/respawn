import { Component, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { notifyManager } from '@tanstack/angular-query';
import { testTranslations } from '@app/testing/translations';
import { QueryFailure } from './query-failure';

@Component({
  imports: [QueryFailure],
  template: `
    <main>
      @if (other()) {
        <rs-query-failure data-other [error]="null" [retry]="askOther" />
      }
      @if (refused()) {
        <rs-query-failure data-asked [error]="null" [retry]="ask" />
      }
      <a href="#elsewhere">Elsewhere</a>
    </main>
  `,
})
class Screen {
  readonly refused = signal(true);
  readonly other = signal(false);
  asked = 0;
  settle: () => void = () => undefined;
  readonly ask = () => {
    this.asked++;
    return new Promise<void>((resolve) => (this.settle = resolve));
  };
  readonly askOther = () => Promise.resolve();
}

describe('QueryFailure', () => {
  async function open() {
    TestBed.configureTestingModule({ imports: [testTranslations('fr')] });
    const fixture = TestBed.createComponent(Screen);
    await fixture.whenStable();
    const root = fixture.nativeElement as HTMLElement;
    const retry = () => root.querySelector<HTMLButtonElement>('[data-asked] [data-retry]');
    retry()!.focus();
    return {
      fixture,
      root,
      screen: fixture.componentInstance,
      main: root.querySelector('main')!,
      elsewhere: root.querySelector('a')!,
      retry,
      /** Once any move of the focus still on its way was made. */
      settled: async () => {
        await fixture.whenStable();
        await new Promise<void>((done) => notifyManager.schedule(done));
        await fixture.whenStable();
      },
    };
  }

  it('gives the focus to the screen when asking again takes the button away', async () => {
    const { screen, main, elsewhere, retry, settled } = await open();

    retry()!.click();
    screen.refused.set(false);
    await settled();
    expect(retry()).toBeNull();
    expect(document.activeElement).toBe(main);

    screen.settle();
    await settled();
    expect(document.activeElement).toBe(main);

    elsewhere.focus();
    expect(main.hasAttribute('tabindex')).toBe(false);
  });

  it('gives the focus to the button that comes back, not to another refusal', async () => {
    const { fixture, screen, main, retry, settled } = await open();

    retry()!.click();
    screen.refused.set(false);
    await settled();
    expect(document.activeElement).toBe(main);

    screen.other.set(true);
    await fixture.whenStable();
    screen.refused.set(true);
    screen.settle();
    await settled();
    expect(retry()).not.toBeNull();
    expect(document.activeElement).toBe(retry());
  });

  it('leaves the focus on the screen when the answer shows another refusal', async () => {
    const { screen, main, root, retry, settled } = await open();

    retry()!.click();
    screen.refused.set(false);
    await settled();

    screen.other.set(true);
    screen.settle();
    await settled();
    expect(root.querySelector('[data-other] [data-retry]')).not.toBeNull();
    expect(document.activeElement).toBe(main);
  });

  it('gives the focus to the screen when the button leaves without being pressed', async () => {
    const { screen, main, retry, settled } = await open();
    expect(document.activeElement).toBe(retry());

    screen.refused.set(false);
    await settled();
    expect(screen.asked).toBe(0);
    expect(document.activeElement).toBe(main);
  });

  it('says nothing when the app is gone before the answer', async () => {
    const { fixture, screen, retry } = await open();

    retry()!.click();
    await fixture.whenStable();
    TestBed.resetTestingModule();
    screen.settle();
    await new Promise((turn) => setTimeout(turn));
    // A rejection nobody handles fails the run by itself.
    expect(screen.asked).toBe(1);
  });

  it('waits on the button while it stays, and keeps the focus on it', async () => {
    const { screen, main, retry, settled } = await open();

    retry()!.click();
    await settled();
    expect(retry()!.getAttribute('aria-disabled')).toBe('true');
    expect(document.activeElement).toBe(retry());
    retry()!.click();
    expect(screen.asked).toBe(1);

    screen.settle();
    await settled();
    expect(retry()!.hasAttribute('aria-disabled')).toBe(false);
    expect(document.activeElement).toBe(retry());

    screen.refused.set(false);
    await settled();
    expect(document.activeElement).toBe(main);
  });

  it('leaves the focus where the visitor moved it meanwhile', async () => {
    const { screen, elsewhere, retry, settled } = await open();

    retry()!.click();
    elsewhere.focus();
    screen.refused.set(false);
    screen.settle();
    await settled();
    expect(document.activeElement).toBe(elsewhere);
  });

  it('does not take the focus of a visitor who left the button for plain text', async () => {
    const { screen, retry, settled } = await open();

    retry()!.click();
    screen.settle();
    await settled();
    retry()!.blur();
    await settled();

    screen.refused.set(false);
    await settled();
    expect(document.activeElement).toBe(document.body);
  });
});

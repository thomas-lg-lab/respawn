import { Component, ElementRef, viewChild } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { type DrawnSize, followSize } from './follow-size';

@Component({
  template: `<div #drawing></div>`,
})
class Host {
  private readonly drawing = viewChild<ElementRef<HTMLElement>>('drawing');
  readonly sizes: DrawnSize[] = [];

  constructor() {
    followSize(
      () => this.drawing()?.nativeElement,
      (size) => this.sizes.push(size),
    );
  }
}

describe('followSize', () => {
  let resized: ResizeObserverCallback = () => undefined;
  const disconnected = vi.fn();
  const observed: Element[] = [];

  beforeEach(() => {
    observed.length = 0;
    disconnected.mockClear();
    vi.stubGlobal(
      'ResizeObserver',
      class {
        constructor(callback: ResizeObserverCallback) {
          resized = callback;
        }
        observe(element: Element) {
          observed.push(element);
        }
        disconnect() {
          disconnected();
        }
      },
    );
  });
  afterEach(() => vi.unstubAllGlobals());

  const measure = (width: number, height: number) =>
    resized([{ contentRect: { width, height } } as ResizeObserverEntry], {} as ResizeObserver);

  it('says each size the element is drawn at, to the pixel, and none while it is not drawn', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    expect(observed).toEqual([fixture.nativeElement.querySelector('div')]);
    measure(320.4, 180.6);
    measure(0, 180);
    measure(640, 360);
    expect(fixture.componentInstance.sizes).toEqual([
      { width: 320, height: 181 },
      { width: 640, height: 360 },
    ]);
  });

  it('stops following once the component is gone', async () => {
    const fixture = TestBed.createComponent(Host);
    await fixture.whenStable();

    fixture.destroy();
    expect(disconnected).toHaveBeenCalledOnce();
  });
});

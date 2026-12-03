import { signal } from '@angular/core';
import { Waiting, readAt } from './requests';

describe('readAt', () => {
  it('is the moment the answer was read, and the clock while none was', () => {
    const dataUpdatedAt = signal(0);
    const at = readAt({ dataUpdatedAt });
    const before = Date.now();

    expect(at()).toBeGreaterThanOrEqual(before);
    dataUpdatedAt.set(1234);
    expect(at()).toBe(1234);
  });
});

describe('Waiting', () => {
  it('holds an id while its work is on its way, each id apart', async () => {
    const waiting = new Waiting();
    let answer!: () => void;
    const first = waiting.during('a', () => new Promise<void>((done) => (answer = done)));

    expect(waiting.has('a')).toBe(true);
    expect(waiting.has('b')).toBe(false);
    const second = waiting.during('b', () => Promise.resolve('b'));
    await expect(second).resolves.toBe('b');
    expect([...waiting.ids()]).toEqual(['a']);

    answer();
    await first;
    expect(waiting.has('a')).toBe(false);
  });

  it('lets an id go when its work is refused, and passes the refusal on', async () => {
    const waiting = new Waiting();

    await expect(waiting.during('a', () => Promise.reject(new Error('no')))).rejects.toThrow('no');
    expect(waiting.ids().size).toBe(0);
  });
});

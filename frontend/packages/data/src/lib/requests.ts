import { type Signal, computed, signal } from '@angular/core';

/**
 * The moment a query's answer was read, to count "ago" from it: each new reading moves it, and
 * the clock's moment stands in while nothing was read.
 */
export function readAt(query: { readonly dataUpdatedAt: Signal<number> }): Signal<number> {
  return computed(() => query.dataUpdatedAt() || Date.now());
}

/**
 * What waits for the API's answer, each by its own id: a mutation follows its last call only,
 * and two things may wait at once.
 */
export class Waiting {
  private readonly waiting = signal<ReadonlySet<string>>(new Set());

  /** The ids that wait. */
  readonly ids: Signal<ReadonlySet<string>> = this.waiting.asReadonly();

  /** Whether this one waits. */
  has(id: string): boolean {
    return this.waiting().has(id);
  }

  /** Runs `work` while `id` waits, until what it returned is settled, whichever way. */
  async during<T>(id: string, work: () => Promise<T>): Promise<T> {
    this.waiting.update((ids) => new Set(ids).add(id));
    try {
      return await work();
    } finally {
      this.waiting.update((ids) => new Set([...ids].filter((other) => other !== id)));
    }
  }
}

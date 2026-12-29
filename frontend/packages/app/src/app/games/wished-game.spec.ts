import type { PricePeriod, WishedGame } from '@respawn/data';
import { PRICE_BOX, priceLine, wishedView, wishlistSort } from './wished-game';

function wished(values: Partial<WishedGame> = {}): WishedGame {
  return {
    id: 'g-1',
    name: 'Hades II',
    priority: 1,
    added_at: null,
    price: null,
    score: null,
    reason: { features: [], like: [] },
    normally_seconds: null,
    unplayed: [],
    steam_os: null,
    ...values,
  };
}

const price = (values: Partial<NonNullable<WishedGame['price']>> = {}) => ({
  currency: 'EUR',
  final_cents: 2212,
  original_cents: 2950,
  discount_percent: 25,
  discount_ends_at: null,
  lowest_recent_cents: null,
  lowest_seen_cents: 1475,
  lowest_seen_at: null,
  since: null,
  free: false,
  read_at: '2026-12-20T06:00:00Z',
  review_percent: 96,
  review_count: 1200,
  ...values,
});

function period(final: number, startedAt: string, currency = 'EUR'): PricePeriod {
  return {
    currency,
    final_cents: final,
    original_cents: 2950,
    discount_percent: 0,
    started_at: startedAt,
    last_seen_at: startedAt,
    ended_at: null,
  };
}

describe('Wished games', () => {
  it('reads the order from the address, the taste’s for none or an unknown word', () => {
    expect(wishlistSort('discount')).toBe('discount');
    expect(wishlistSort('order')).toBe('order');
    expect(wishlistSort(null)).toBe('fit');
    expect(wishlistSort('price')).toBe('fit');
  });

  it('says how long it and the unplayed games close to it take, unless they never end', () => {
    const view = wishedView(
      wished({
        normally_seconds: 22 * 3600,
        unplayed: [
          { game_id: 'g-7', name: 'Dead Cells', cover_source: 'igdb', normally_seconds: 15 * 3600 },
          {
            game_id: 'g-8',
            name: 'Garry’s Mod',
            cover_source: null,
            normally_seconds: 33_501 * 3600,
          },
          { game_id: 'g-9', name: null, cover_source: null, normally_seconds: null },
        ],
      }),
      new Map(),
      'en',
      'UTC',
    );
    expect(view.length).toEqual({ key: 'duration.hours', count: '22' });
    expect(view.unplayed.map((each) => [each.id, each.length?.count ?? null])).toEqual([
      ['g-7', '15'],
      ['g-8', null],
      ['g-9', null],
    ]);
    expect(view.unplayed.map((each) => each.cover)).toEqual([
      '/api/v1/games/g-7/cover?source=igdb',
      '/api/v1/games/g-8/cover',
      '/api/v1/games/g-9/cover',
    ]);
  });

  it('writes the price out in the language, with the discount and the lowest seen', () => {
    const view = wishedView(wished({ price: price(), score: 0.917 }), new Map(), 'fr', 'UTC');
    expect(view.score).toBe(92);
    expect(view.price?.final).toBe('22,12\u00a0€');
    expect(view.price?.original).toBe('29,50\u00a0€');
    expect(view.price?.discount).toBe('-25\u00a0%');
    expect(view.price?.lowest).toBe('14,75\u00a0€');
    expect(view.price?.atLowest).toBe(false);
    expect(view.price?.reviews).toEqual({ share: '96\u00a0%', count: '1\u202f200' });
  });

  it('says a price is the lowest seen only while it is discounted to it', () => {
    const at = (values: Parameters<typeof price>[0]) =>
      wishedView(wished({ price: price(values) }), new Map(), 'en', 'UTC').price?.atLowest;
    expect(at({ final_cents: 1475 })).toBe(true);
    expect(at({ final_cents: 2950, discount_percent: 0, lowest_seen_cents: 2950 })).toBe(false);
  });

  it('says no price is the lowest while the store’s last 30 days had a lower one', () => {
    const at = (recent: number) =>
      wishedView(
        wished({ price: price({ final_cents: 1475, lowest_recent_cents: recent }) }),
        new Map(),
        'fr',
        'UTC',
      ).price;
    expect(at(999)?.atLowest).toBe(false);
    expect(at(999)?.recent).toBe('9,99\u00a0€');
    expect(at(1475)?.atLowest).toBe(true);
    expect(at(1475)?.recent).toBeNull();
  });

  it('counts a currency with no smaller unit in hundredths, as Steam does', () => {
    const yen = price({ currency: 'JPY', final_cents: 28000, original_cents: 140000 });
    const view = wishedView(wished({ price: yen }), new Map(), 'en', 'UTC');
    expect(view.price?.final).toBe('¥280');
    expect(view.price?.original).toBe('¥1,400');
  });

  it('keeps no score for a game the taste shares nothing with', () => {
    expect(wishedView(wished(), new Map(), 'en', 'UTC').score).toBeNull();
  });

  it('draws the prices as steps from the first reading to now, the lowest marked', () => {
    const line = priceLine(
      [period(2950, '2026-12-01T00:00:00Z'), period(1475, '2026-12-11T00:00:00Z')],
      Date.parse('2026-12-21T00:00:00Z'),
    )!;
    expect(line.path).toBe(`M0 12 L320 12 L320 108 L${PRICE_BOX.width} 108`);
    expect(line.lowestY).toBe(108);
  });

  it('draws nothing while the game had no price', () => {
    const line = priceLine(
      [
        { ...period(2950, '2026-12-01T00:00:00Z'), ended_at: '2026-12-06T00:00:00Z' },
        period(1475, '2026-12-11T00:00:00Z'),
      ],
      Date.parse('2026-12-21T00:00:00Z'),
    )!;
    expect(line.path).toBe(`M0 12 L160 12 M320 108 L${PRICE_BOX.width} 108`);
  });

  it('draws nothing for no price, or prices in two currencies', () => {
    expect(priceLine([], Date.now())).toBeNull();
    expect(
      priceLine(
        [period(2950, '2026-12-01T00:00:00Z'), period(1999, '2026-12-11T00:00:00Z', 'USD')],
        Date.now(),
      ),
    ).toBeNull();
  });
});

import {
  type GamePrice,
  type PricePeriod,
  type WishedGame,
  type WishlistSort,
  coverAddress,
} from '@respawn/data';
import {
  type SaidPlaytime,
  formatCount,
  formatDate,
  formatMoney,
  formatShare,
  saidPlaytime,
} from '@app/format/format';
import { lengthOf, storeTagName } from './game-list';
import { coverHue } from './game-traits';
import type { FeatureGauge, LikeView } from './next-game';

/**
 * A wished game as the wishlist draws it: its price of today against what it cost and the lowest
 * seen, and how close it is to the taste of the library, with why. Built from the API's data
 * alone: the sentences are translations, never the API's.
 */

/** The orders of the wishlist, as its chips offer them: the taste's first. */
export const WISHLIST_SORTS: readonly WishlistSort[] = ['fit', 'discount', 'order'];

/** An order from the address's word; the taste's for none or a word it does not know. */
export function wishlistSort(word: string | null): WishlistSort {
  return WISHLIST_SORTS.find((sort) => sort === word) ?? 'fit';
}

/** A wished game's price, written out. */
export interface PriceView {
  /** What it costs today; null when it is free or not sold in the account's country. */
  readonly final: string | null;
  /** What it costs without today's discount; null without one. */
  readonly original: string | null;
  /** Today's discount, "-25 %"; null without one. */
  readonly discount: string | null;
  /** The day today's discount ends, when the store says. */
  readonly ends: string | null;
  /** It is discounted to the lowest it was seen at, and the store says no lower of its last 30 days. */
  readonly atLowest: boolean;
  /** The lowest it was seen at since it is followed. */
  readonly lowest: string | null;
  /** The lowest of the store's last 30 days, when it is lower than any price seen since it is followed. */
  readonly recent: string | null;
  readonly free: boolean;
  /** Its players' reviews, "96 %", and how many they are; null when the store says nothing. */
  readonly reviews: { readonly share: string; readonly count: string } | null;
}

/** A game of the library never launched, close to a wished one. */
export interface UnplayedView {
  readonly id: string;
  readonly name: string | null;
  readonly hue: number;
  readonly cover: string;
  /** How long it takes at a normal pace; null when nobody said, or when it never ends. */
  readonly length: SaidPlaytime | null;
}

/** A wished game, ready to be drawn. */
export interface WishedView {
  readonly id: string;
  readonly name: string | null;
  readonly hue: number;
  readonly cover: string;
  /** How close it is to the taste, out of 100; null when the taste shares nothing with it. */
  readonly score: number | null;
  /** Its price; null until it was read in the account's country. */
  readonly price: PriceView | null;
  readonly like: readonly LikeView[];
  readonly features: readonly FeatureGauge[];
  /** How long it takes at a normal pace; null when nobody said, or when it never ends. */
  readonly length: SaidPlaytime | null;
  /** What the account could play instead: the closest first, none when no such game is close enough. */
  readonly unplayed: readonly UnplayedView[];
  /** Whether it runs on SteamOS, as its store says; null while it does not say. */
  readonly steamOs: WishedGame['steam_os'];
}

/** A wished game as the wishlist draws it, its tags named in `language`, its days in `zone`. */
export function wishedView(
  game: WishedGame,
  names: ReadonlyMap<string, Readonly<Record<string, string>>>,
  language: string,
  zone: string,
): WishedView {
  const max = Math.max(0, ...game.reason.features.map((each) => each.share));
  return {
    id: game.id,
    name: game.name,
    hue: coverHue(game.id),
    cover: coverAddress(game.id),
    score: game.score === null ? null : Math.max(0, Math.round(game.score * 100)),
    price: game.price ? priceView(game.price, language, zone) : null,
    like: game.reason.like.slice(0, 2).map((each) => ({
      name: each.name,
      time: each.playtime_seconds ? saidPlaytime(each.playtime_seconds, language) : null,
    })),
    features: game.reason.features.map((each) => ({
      name: each.kind === 'store_tag' ? storeTagName(each.key, names, language) : each.key,
      share: each.share,
      max,
      heard: formatShare(max > 0 ? each.share / max : 0, language),
    })),
    length: saidLength(game, language),
    unplayed: game.unplayed.map((each) => ({
      id: each.game_id,
      name: each.name,
      hue: coverHue(each.game_id),
      cover: coverAddress(each.game_id, each.cover_source),
      length: saidLength(each, language),
    })),
    steamOs: game.steam_os,
  };
}

function saidLength(
  game: Pick<WishedGame, 'normally_seconds'>,
  language: string,
): SaidPlaytime | null {
  return lengthOf(game) === 'unknown' ? null : saidPlaytime(game.normally_seconds!, language);
}

function priceView(price: GamePrice, language: string, zone: string): PriceView {
  const currency = price.currency;
  const money = (cents: number | null | undefined) =>
    currency && cents !== null && cents !== undefined
      ? formatMoney(cents, currency, language)
      : null;
  const seen = price.lowest_seen_cents ?? Infinity;
  const recent = price.lowest_recent_cents ?? Infinity;
  const discounted = (price.discount_percent ?? 0) > 0;
  return {
    final: money(price.final_cents),
    original: discounted ? money(price.original_cents) : null,
    discount: discounted ? `-${formatShare((price.discount_percent ?? 0) / 100, language)}` : null,
    ends:
      discounted && price.discount_ends_at
        ? formatDate(price.discount_ends_at, language, zone)
        : null,
    atLowest:
      discounted &&
      price.final_cents !== null &&
      price.final_cents !== undefined &&
      price.final_cents === price.lowest_seen_cents &&
      price.final_cents <= recent,
    lowest: money(price.lowest_seen_cents),
    recent: recent < seen ? money(price.lowest_recent_cents) : null,
    free: price.free,
    reviews:
      price.review_percent !== null && price.review_percent !== undefined
        ? {
            share: formatShare(price.review_percent / 100, language),
            count: formatCount(price.review_count ?? 0, language),
          }
        : null,
  };
}

/** The price chart's drawing: a line of steps, and the level of the lowest price. */
export interface PriceLine {
  /** The steps, as an SVG path in a box of `PRICE_BOX` wide and tall. */
  readonly path: string;
  /** How far down the box the lowest price stands. */
  readonly lowestY: number;
}

/** The box the price chart draws in: the SVG's `viewBox`. */
export const PRICE_BOX = { width: 640, height: 120 } as const;

/**
 * The prices a game had, from the first reading to `now`, as steps: each price holds from the
 * reading that found it to the one that found it changed. While the game had none, free or not
 * sold, nothing is drawn. Null for fewer than one price, or prices in more than
 * one currency, which no line can draw against each other.
 */
export function priceLine(periods: readonly PricePeriod[], now: number): PriceLine | null {
  const first = periods[0];
  if (!first || periods.some((each) => each.currency !== first.currency)) return null;
  const start = Date.parse(first.started_at);
  const span = Math.max(now - start, 1);
  const prices = periods.map((each) => each.final_cents);
  const high = Math.max(...periods.map((each) => each.original_cents), ...prices);
  const low = Math.min(...prices);
  const pad = 12;
  const y = (cents: number) =>
    high === low
      ? PRICE_BOX.height / 2
      : pad + ((high - cents) / (high - low)) * (PRICE_BOX.height - 2 * pad);
  const x = (moment: number) => ((moment - start) / span) * PRICE_BOX.width;
  const steps: string[] = [];
  let drawnTo: number | null = null;
  periods.forEach((each, index) => {
    const from = x(Date.parse(each.started_at));
    const next = periods[index + 1];
    const end = each.ended_at ?? next?.started_at;
    const to = end ? x(Date.parse(end)) : PRICE_BOX.width;
    const level = round(y(each.final_cents));
    steps.push(`${from === drawnTo ? 'L' : 'M'}${round(from)} ${level}`, `L${round(to)} ${level}`);
    drawnTo = to;
  });
  return { path: steps.join(' '), lowestY: round(y(low)) };
}

function round(value: number): number {
  return Math.round(value * 10) / 10;
}

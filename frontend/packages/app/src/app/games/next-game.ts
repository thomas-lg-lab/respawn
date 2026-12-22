import {
  type GameLength,
  type NextGame,
  type NextGameKind,
  type NextGamesFilter,
  type ReasonFeature,
  type SetAsideGame,
  type StoreTags,
  type Wish,
  type WishTerm,
  coverAddress,
} from '@respawn/data';
import { type SaidPlaytime, formatDate, formatShare, saidPlaytime } from '@app/format/format';
import { storeTagName } from './game-list';
import { coverHue } from './game-traits';

/**
 * A game proposed to play next as the home and the records page say it: its length or where it
 * was left, the games played it is close to, and what weighs most in its score, each with a
 * gauge. Built from the API's data alone: the sentences are translations, never the API's.
 */

/** The line under a proposal's name: its translation key, and the times it says. */
export interface ProposalMeta {
  readonly key: string;
  /** How long it takes at IGDB's normal pace, when IGDB says. */
  readonly length: SaidPlaytime | null;
  /** How long it was played, for a game to resume. */
  readonly played: SaidPlaytime | null;
}

/** One of the features that weigh most in a proposal: its name and its gauge. */
export interface FeatureGauge {
  readonly name: string;
  /** Its share of the score: the gauge's value, out of the strongest feature's (`max`). */
  readonly share: number;
  readonly max: number;
  /** Its weight against the strongest feature, as screen readers hear it: "60 %". */
  readonly heard: string;
}

/** A game played that the proposal is close to, and its time when the store told it. */
export interface LikeView {
  readonly name: string | null;
  readonly time: SaidPlaytime | null;
}

/** A proposal, ready to be drawn. */
export interface ProposalView {
  readonly id: string;
  readonly name: string | null;
  readonly kind: NextGameKind;
  readonly hue: number;
  readonly cover: string;
  /** "Never launched · 45 h", "To resume · 7 h of 49 h". */
  readonly meta: ProposalMeta;
  /** The one or two games played it is close to; none when the taste found none. */
  readonly like: readonly LikeView[];
  readonly features: readonly FeatureGauge[];
  /** The score as an arcade table says it: six digits, the API's score × 1,000. */
  readonly score: string;
}

/** A game set aside, ready to be drawn: in the table on the visit it was set aside, and below it. */
export interface SetAsideView {
  readonly id: string;
  readonly name: string | null;
  /** The day it may be proposed again, written out. */
  readonly until: string;
}

/** The games set aside, as the records page draws them, their days in the account's `zone`. */
export function setAsideViews(
  games: readonly SetAsideGame[],
  language: string,
  zone: string,
): readonly SetAsideView[] {
  return games.map((each) => ({
    id: each.game.game_id,
    name: each.game.name,
    until: formatDate(each.until, language, zone),
  }));
}

/**
 * What went wrong with a game set aside or taken back, as the screens say it: the answer was
 * refused, it was kept but the proposals could not be read again to show it, or they were read
 * again and hold it further down than the home shows. Each is the translation key of its
 * sentence under `next`.
 */
export type AsideTrouble = 'refused' | 'unread' | 'below';

/** The time chips of the records page, each with the games it keeps. */
export const TIME_CHOICES = ['all', 'short', 'weeks', 'resume'] as const;
export type TimeChoice = (typeof TIME_CHOICES)[number];

const TIME_FILTERS: Record<TimeChoice, NextGamesFilter> = {
  all: {},
  short: { lengths: ['short'] satisfies GameLength[] },
  weeks: { lengths: ['medium', 'long'] satisfies GameLength[] },
  resume: { kinds: ['paused'] satisfies NextGameKind[] },
};

/** What the API keeps for a time chip. */
export function timeFilter(choice: TimeChoice): NextGamesFilter {
  return TIME_FILTERS[choice];
}

/** A time chip from the address's word; every length for none or a word it does not know. */
export function timeChoice(word: string | null): TimeChoice {
  return TIME_CHOICES.find((choice) => choice === word && choice !== 'all') ?? 'all';
}

/** The names of the stores' tags, by key, in every language their store gives. */
export function tagNames(
  tags: StoreTags | undefined,
): Map<string, Readonly<Record<string, string>>> {
  return new Map((tags?.tags ?? []).map((tag) => [tag.key, tag.names]));
}

/** Whether a proposal or the wish names a store's tag, whose name must then be read. */
export function namesStoreTags(games: readonly NextGame[], wish?: Wish | null): boolean {
  return (
    games.some((next) => next.reason.features.some((each) => each.kind === 'store_tag')) ||
    !!wish?.understood.some((term) => term.features.some((each) => each.kind === 'store_tag'))
  );
}

/** The longest wish the API reads, in characters. */
export const WISH_MOST = 200;

/** A wish as it is sent: trimmed, and cut to what the API reads. */
export function wishSent(words: string | null | undefined): string {
  return (words ?? '').trim().slice(0, WISH_MOST).trim();
}

/** Words of a wish understood, as the records page says them back. */
export interface WishTermView {
  readonly words: string;
  /** What the library calls what they ask for; none for a length, or for what the library has none of. */
  readonly names: readonly string[];
  /** The length they ask for. */
  readonly length: WishTerm['length'];
}

/** A wish as the records page says it back: what was understood, and the words that were not. */
export interface WishView {
  readonly understood: readonly WishTermView[];
  readonly unknown: readonly string[];
}

/** A wish ready to be said back, the tags it names named in `language`. */
export function wishView(
  wish: Wish,
  names: ReadonlyMap<string, Readonly<Record<string, string>>>,
  language: string,
): WishView {
  return {
    understood: wish.understood.map((term) => ({
      words: term.words,
      names: [...new Set(term.features.map((each) => featureName(each, names, language)))],
      length: term.length ?? null,
    })),
    unknown: wish.unknown,
  };
}

/** A feature's name: a store's tag by its store's name, a genre or a theme by its own. */
function featureName(
  feature: Pick<ReasonFeature, 'kind' | 'key'>,
  names: ReadonlyMap<string, Readonly<Record<string, string>>>,
  language: string,
): string {
  return feature.kind === 'store_tag' ? storeTagName(feature.key, names, language) : feature.key;
}

/** "Never launched · 45 h", "To play", "To resume · 7 h of 49 h". */
function meta(next: NextGame, language: string): ProposalMeta {
  const seconds = next.game.normally_seconds;
  const length = seconds ? saidPlaytime(seconds, language) : null;
  const played =
    next.kind === 'paused' ? saidPlaytime(next.game.playtime_seconds ?? 0, language) : null;
  return { key: `next.meta.${next.kind}${length ? '' : 'Alone'}`, length, played };
}

/** The six digits of an arcade table: a score under zero, which only the end of a list holds, is none. */
export function arcadeScore(score: number): string {
  return String(Math.max(0, Math.round(score * 1000))).padStart(6, '0');
}

/** A proposal as the screens draw it, its tags named in `language`. */
export function proposalView(
  next: NextGame,
  names: ReadonlyMap<string, Readonly<Record<string, string>>>,
  language: string,
): ProposalView {
  const max = Math.max(0, ...next.reason.features.map((each) => each.share));
  return {
    id: next.game.game_id,
    name: next.game.name,
    kind: next.kind,
    hue: coverHue(next.game.game_id),
    cover: coverAddress(next.game.game_id, next.game.cover_source),
    meta: meta(next, language),
    like: next.reason.like.slice(0, 2).map((each) => ({
      name: each.name,
      time: each.playtime_seconds ? saidPlaytime(each.playtime_seconds, language) : null,
    })),
    features: next.reason.features.map((each) => ({
      name: featureName(each, names, language),
      share: each.share,
      max,
      heard: formatShare(max > 0 ? each.share / max : 0, language),
    })),
    score: arcadeScore(next.score),
  };
}

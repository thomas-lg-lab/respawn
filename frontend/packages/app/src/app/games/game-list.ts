import type { LibraryGame, StatusValue } from '@respawn/data';
import { compareTitles } from '@app/format/format';

/**
 * What the screens make of the games the browser holds: which ones a search and a filter
 * keep, and in what order. The whole library is in the browser, so none of this asks the API.
 */

/** The filters, in the order of their pills. */
export const FILTERS = ['all', 'launched', 'recent', 'never', 'backlog'] as const;
export type LibraryFilter = (typeof FILTERS)[number];

/** How the library is shown, covers first: the default. */
export const VIEWS = ['covers', 'list'] as const;
export type LibraryView = (typeof VIEWS)[number];

/** The orders, in the order of the list that offers them. */
export const SORTS = ['last_played', 'playtime', 'name'] as const;
export type LibrarySort = (typeof SORTS)[number];

/** A store said it was played: the same count as the home's figures. */
function launched(game: LibraryGame): boolean {
  return (game.playtime_seconds ?? 0) > 0;
}

/**
 * What is left to play: a game set "to play" by hand, and a game never launched unless it was
 * said finished or dropped. A game marked as having no end is never in it, whatever its status.
 * A launched game paused or dropped is not either: its time played says nothing of what is left.
 * Nor is one already played as long as the game database says it takes: nothing is left of it.
 */
export function inBacklog(game: LibraryGame): boolean {
  if (game.endless_since) return false;
  const status = game.status?.value;
  if (status === 'to_play') return timeLeft(game) !== 0;
  return !launched(game) && status !== 'finished' && status !== 'dropped';
}

/**
 * `never` is every game no store says was played, as the home counts them: one whose
 * playtime is unknown is among them, and its row says "unknown", not zero.
 */
const KEEPS: Record<LibraryFilter, (game: LibraryGame) => boolean> = {
  all: () => true,
  launched,
  recent: (game) => (game.recent_playtime_seconds ?? 0) > 0,
  never: (game) => !launched(game),
  backlog: inBacklog,
};

/** Lower case and without accents, so "pokemon" finds "Pokémon". */
function plain(text: string): string {
  return text
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLowerCase();
}

/**
 * The games whose title holds what was typed; all of them when nothing was. A game no source
 * has named yet has no title to find.
 */
export function matching(games: readonly LibraryGame[], typed: string): LibraryGame[] {
  const needle = plain(typed.trim());
  return needle ? games.filter((game) => plain(game.name ?? '').includes(needle)) : [...games];
}

/** A letter or a figure: what a word is made of. */
const IN_WORD = /[\p{L}\p{N}]/u;
/** A mark that goes with the letter before it, when an accent is written apart. */
const MARK = /\p{M}/u;

/**
 * How many letters a search is made of, as `matching` reads it: without the case, the accents
 * and the signs it ignores. None means the search asks for nothing.
 */
export function letters(typed: string): number {
  return [...plain(typed.trim())].length;
}

/** Whether a title holds what was typed at the start of one of its words. */
function startsWord(title: string, needle: string): boolean {
  for (let at = title.indexOf(needle); at !== -1; at = title.indexOf(needle, at + 1)) {
    if (at === 0 || !IN_WORD.test(title.charAt(at - 1))) return true;
  }
  return false;
}

/**
 * The games a search suggests for what was typed, the closest first: a title that starts with
 * it, then one a word of which does, then any that holds it; among those as close, the most
 * played first. "he" is more likely the start of a title than the end of "The". None when the
 * search asks for nothing: only signs that `matching` ignores.
 */
export function suggested(
  games: readonly LibraryGame[],
  typed: string,
  language: string,
): LibraryGame[] {
  const needle = plain(typed.trim());
  if (!needle) return [];

  const distance = (game: LibraryGame) => {
    const title = plain(game.name ?? '');
    return title.startsWith(needle) ? 0 : startsWord(title, needle) ? 1 : 2;
  };
  // The sort keeps the order of what it cannot tell apart: the playtime's, then the title's.
  return sorted(matching(games, typed), 'playtime', language).sort(
    (a, b) => distance(a) - distance(b),
  );
}

/** The title the Library is searched for, written on its address: the header's search leads there. */
export const LIBRARY_SEARCH = 'q';

/**
 * The filter and the order the Library shows, written on its address when they are not the
 * first ones: a reload or a copy of the address shows the same games, and another screen
 * can lead to a part of the library.
 */
export const LIBRARY_FILTER = 'filter';
export const LIBRARY_SORT = 'sort';

/**
 * A genre or a theme the Library is narrowed to, as the game database names it: a game's page
 * leads there from each of its own.
 */
export const LIBRARY_GENRE = 'genre';

/**
 * A tag the stores' players gave, the Library is narrowed to, by its key (`steam:1628`), once per
 * tag.
 */
export const LIBRARY_TAG = 'tag';

/** A bucket of length the Library is narrowed to, once per bucket: the home's backlog leads there. */
export const LIBRARY_LENGTH = 'length';

/** A status the Library is narrowed to, once per status. */
export const LIBRARY_STATUS = 'status';

/** Written (`favourites=1`), the Library is narrowed to the account's favourites. */
export const LIBRARY_FAVOURITES = 'favourites';

/**
 * A game's page on IGDB, as the API gives it, or none: an address that does not lead to IGDB's
 * own site is never followed.
 */
export function igdbPage(url: string | null | undefined): string | null {
  return url?.startsWith('https://www.igdb.com/games/') ? url : null;
}

/** A game's genres, then its themes, as the game database names them; none while it says none. */
export function gameTags(
  said: { genres: string[]; themes: string[] } | null | undefined,
): string[] {
  return said ? [...said.genres, ...said.themes] : [];
}

/**
 * The games that bear every one of the genres and themes, as the game database names them: a
 * tag describes a game rather than classes it, so each one picked narrows the list. All of
 * them for none.
 */
export function withTags(games: readonly LibraryGame[], tags: readonly string[]): LibraryGame[] {
  return games.filter((game) => tags.every((tag) => gameTags(game).includes(tag)));
}

/**
 * The games that bear every one of the stores' tags, by key: like the genres, each one picked
 * narrows the list. All of them for none.
 */
export function withStoreTags(
  games: readonly LibraryGame[],
  keys: readonly string[],
): LibraryGame[] {
  return keys.length
    ? games.filter((game) => keys.every((key) => game.store_tags.includes(key)))
    : [...games];
}

/**
 * The name of a store's tag in a language: the store's own, then its English one, then the key
 * itself for a tag it named in neither.
 */
export function storeTagName(
  key: string,
  names: ReadonlyMap<string, Readonly<Record<string, string>>>,
  language: string,
): string {
  const named = names.get(key);
  return named?.[language] ?? named?.['en'] ?? key;
}

/**
 * The stores' tags the games bear, each with how many: the most borne first, then by the name
 * the reader sees (`name`, the key itself when none is given). The picked ones come first, even
 * when none of the games bears them, so they can be unpicked.
 */
export function storeTagCounts(
  games: readonly LibraryGame[],
  picked: readonly string[],
  name: (key: string) => string = (key) => key,
): TagCount[] {
  const counts = new Map<string, number>();
  for (const key of picked) counts.set(key, 0);
  for (const game of games) {
    for (const key of game.store_tags) counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  const names = new Map([...counts.keys()].map((key) => [key, name(key)] as const));
  return [...counts]
    .map(([tag, count]) => ({ tag, count }))
    .sort(
      (a, b) =>
        Number(picked.includes(b.tag)) - Number(picked.includes(a.tag)) ||
        b.count - a.count ||
        names.get(a.tag)!.localeCompare(names.get(b.tag)!) ||
        a.tag.localeCompare(b.tag),
    );
}

/** The genres and themes an address asks for, each once, the blank ones left out. */
export function askedTags(asked: readonly string[]): string[] {
  return [...new Set(asked.map((tag) => tag.trim()).filter(Boolean))];
}

/**
 * How long a game takes at the game database's normal pace, in buckets: the library's filter
 * and the home's backlog share them. A duration of nothing is none said.
 */
export const LENGTHS = ['short', 'medium', 'long', 'unknown'] as const;
export type LibraryLength = (typeof LENGTHS)[number];

const HOUR = 3600;

/**
 * Past this, a duration says a game that never ends (a sandbox, a survival game) rather than how
 * long it takes: IGDB gives Garry's Mod 33,501 hours. It is taken as no duration, so one such game
 * does not make up the backlog's figure.
 */
const LONGEST = 200 * HOUR;

/** The bucket of a game: under 10 hours, 10 to 30, over 30, or not known. */
export function lengthOf(game: Pick<LibraryGame, 'normally_seconds'>): LibraryLength {
  const seconds = game.normally_seconds ?? 0;
  if (seconds <= 0 || seconds > LONGEST) return 'unknown';
  return seconds < 10 * HOUR ? 'short' : seconds <= 30 * HOUR ? 'medium' : 'long';
}

/**
 * What is left of a game at the game database's normal pace: its duration less the time played,
 * nothing once played that long. None while its duration is not known (`lengthOf` says
 * `unknown`): it is never guessed.
 */
export function timeLeft(
  game: Pick<LibraryGame, 'normally_seconds' | 'playtime_seconds'>,
): number | null {
  if (lengthOf(game) === 'unknown') return null;
  return Math.max(0, game.normally_seconds! - (game.playtime_seconds ?? 0));
}

/**
 * The games launched that can be finished, and how many of them were said finished or dropped:
 * a game marked as having no end is in neither count, `endless` says how many were left out.
 * Finished is said by the account only.
 */
export function completion(games: readonly LibraryGame[]): {
  launched: number;
  finished: number;
  dropped: number;
  endless: number;
} {
  const played = games.filter(launched);
  const counted = played.filter((game) => !game.endless_since);
  const said = (status: StatusValue) =>
    counted.filter((game) => game.status?.value === status).length;
  return {
    launched: counted.length,
    finished: said('finished'),
    dropped: said('dropped'),
    endless: played.length - counted.length,
  };
}

/**
 * The games in any of the buckets: a game is in one only, so two picked widen the list. All of
 * them for none.
 */
export function withLengths(
  games: readonly LibraryGame[],
  lengths: readonly LibraryLength[],
): LibraryGame[] {
  return lengths.length ? games.filter((game) => lengths.includes(lengthOf(game))) : [...games];
}

/** The buckets an address asks for, in their own order, the ones it does not know left out. */
export function askedLengths(asked: readonly string[]): LibraryLength[] {
  return LENGTHS.filter((length) => asked.includes(length));
}

/** A genre or a theme and how many of the games bear it. */
export interface TagCount {
  readonly tag: string;
  readonly count: number;
}

/**
 * The genres, or the themes, the games bear, each with how many: the most borne first, then by
 * name. The picked ones come first, even when none of the games bears them, so they can be
 * unpicked: the whole library says which kind each is.
 */
export function tagCounts(
  games: readonly LibraryGame[],
  library: readonly LibraryGame[],
  kind: 'genres' | 'themes',
  picked: readonly string[],
): TagCount[] {
  const counts = new Map<string, number>();
  const ofKind = new Set(library.flatMap((game) => game[kind]));
  for (const tag of picked) if (ofKind.has(tag)) counts.set(tag, 0);
  for (const game of games) {
    for (const tag of game[kind]) counts.set(tag, (counts.get(tag) ?? 0) + 1);
  }
  return [...counts]
    .map(([tag, count]) => ({ tag, count }))
    .sort(
      (a, b) =>
        Number(picked.includes(b.tag)) - Number(picked.includes(a.tag)) ||
        b.count - a.count ||
        a.tag.localeCompare(b.tag),
    );
}

/** The five statuses, in the order a game goes through them: a game's menu and the library's. */
export const STATUSES: readonly StatusValue[] = [
  'to_play',
  'playing',
  'paused',
  'finished',
  'dropped',
];

/**
 * The games with any of the statuses, whoever said it, the account or the sessions: a game has one
 * at most, so two picked widen the list. A game with none is kept only when none is picked.
 */
export function withStatuses(
  games: readonly LibraryGame[],
  statuses: readonly StatusValue[],
): LibraryGame[] {
  return statuses.length
    ? games.filter((game) => game.status !== null && statuses.includes(game.status.value))
    : [...games];
}

/** The games the account says are favourites, when asked; every game otherwise. */
export function withFavourites(games: readonly LibraryGame[], favourites: boolean): LibraryGame[] {
  return favourites ? games.filter((game) => game.favourite_since !== null) : [...games];
}

/** How many of the games are favourites. */
export function favouriteCount(games: readonly LibraryGame[]): number {
  return games.filter((game) => game.favourite_since !== null).length;
}

/** The statuses an address asks for, in their own order, the ones it does not know left out. */
export function askedStatuses(asked: readonly string[]): StatusValue[] {
  return STATUSES.filter((status) => asked.includes(status));
}

/** How many of the games have each status. */
export function statusCounts(games: readonly LibraryGame[]): Record<StatusValue, number> {
  const counts: Record<StatusValue, number> = {
    to_play: 0,
    playing: 0,
    paused: 0,
    finished: 0,
    dropped: 0,
  };
  for (const game of games) if (game.status) counts[game.status.value]++;
  return counts;
}

/** How many of the games each bucket holds. */
export function lengthCounts(games: readonly LibraryGame[]): Record<LibraryLength, number> {
  const counts: Record<LibraryLength, number> = { short: 0, medium: 0, long: 0, unknown: 0 };
  for (const game of games) counts[lengthOf(game)]++;
  return counts;
}

/**
 * The game database's longer names, shortened where a chip is narrow; the menus, the address and
 * a game's page keep the database's own.
 */
const SHORT_TAGS: Record<string, string> = {
  'Role-playing (RPG)': 'RPG',
  'Turn-based strategy (TBS)': 'TBS',
  'Real Time Strategy (RTS)': 'RTS',
  'Card & Board Game': 'Card & Board',
  "Hack and slash/Beat 'em up": 'Hack and slash',
};

export function shortTag(tag: string): string {
  return SHORT_TAGS[tag] ?? tag;
}

/** The filter an address asks for; every game when it asks for none it knows. */
export function askedFilter(asked: string | null): LibraryFilter {
  return FILTERS.find((each) => each === asked) ?? 'all';
}

/** The order an address asks for; the last session first when it asks for none it knows. */
export function askedSort(asked: string | null): LibrarySort {
  return SORTS.find((each) => each === asked) ?? 'last_played';
}

/**
 * The words of the Library's address that show a part of it: a filter or an order left out,
 * or the first one, is not written.
 */
export function libraryWords(part: {
  filter?: LibraryFilter;
  sort?: LibrarySort;
  lengths?: readonly LibraryLength[];
  statuses?: readonly StatusValue[];
}): Record<string, string | string[]> {
  const words: Record<string, string | string[]> = {};
  if (part.filter && part.filter !== 'all') words[LIBRARY_FILTER] = part.filter;
  if (part.sort && part.sort !== 'last_played') words[LIBRARY_SORT] = part.sort;
  if (part.lengths?.length) words[LIBRARY_LENGTH] = [...part.lengths];
  if (part.statuses?.length) words[LIBRARY_STATUS] = [...part.statuses];
  return words;
}

/** A title cut around what was typed, to show where it was found. */
export interface FoundTitle {
  readonly before: string;
  readonly found: string;
  readonly after: string;
}

/**
 * Where a title holds what was typed, found the way `matching` finds it: whatever the case
 * and the accents. At the start of a word when it is there, since that is what ranked the
 * title first; else where it first is. `null` when the title does not hold it, or when nothing
 * was typed.
 */
export function foundIn(title: string, typed: string): FoundTitle | null {
  const needle = plain(typed.trim());
  if (!needle) return null;

  let first: FoundTitle | null = null;
  for (let start = 0; start < title.length; start++) {
    // A find never starts on what the search ignores: an accent written apart, a sign.
    if (!plain(title.charAt(start)) || !plain(title.slice(start)).startsWith(needle)) continue;

    let end = start + 1;
    while (plain(title.slice(start, end)).length < needle.length) end++;
    // An accent written apart stays with its letter.
    while (end < title.length && MARK.test(title.charAt(end))) end++;

    const found = {
      before: title.slice(0, start),
      found: title.slice(start, end),
      after: title.slice(end),
    };
    if (start === 0 || !IN_WORD.test(title.charAt(start - 1))) return found;
    first ??= found;
  }
  return first;
}

/** The games a filter keeps. */
export function kept(games: readonly LibraryGame[], filter: LibraryFilter): LibraryGame[] {
  return games.filter(KEEPS[filter]);
}

/** How many games each filter would keep. */
export function filterCounts(games: readonly LibraryGame[]): Record<LibraryFilter, number> {
  const count = (filter: LibraryFilter) => games.filter(KEEPS[filter]).length;
  return {
    all: games.length,
    launched: count('launched'),
    recent: count('recent'),
    never: count('never'),
    backlog: count('backlog'),
  };
}

/** The larger first, what is not known last. */
function larger(a: number | null, b: number | null): number {
  if (a === null || b === null) return a === b ? 0 : a === null ? 1 : -1;
  return b - a;
}

function moment(date: string | null): number | null {
  return date === null ? null : Date.parse(date);
}

/**
 * The games in an order: the last session or the playtime, the latest or the longest first
 * and what the store did not say last, or the title as the language sorts it. Two games an
 * order cannot tell apart follow their titles, so a list never changes between two looks.
 */
export function sorted(
  games: readonly LibraryGame[],
  sort: LibrarySort,
  language: string,
): LibraryGame[] {
  // A game no source has named yet comes after every title.
  const byTitle = (a: LibraryGame, b: LibraryGame) =>
    a.name === null || b.name === null
      ? Number(a.name === null) - Number(b.name === null)
      : compareTitles(a.name, b.name, language);
  const first: Record<LibrarySort, (a: LibraryGame, b: LibraryGame) => number> = {
    last_played: (a, b) => larger(moment(a.last_played_at), moment(b.last_played_at)),
    playtime: (a, b) => larger(a.playtime_seconds, b.playtime_seconds),
    name: () => 0,
  };
  return [...games].sort((a, b) => first[sort](a, b) || byTitle(a, b));
}

/** No store lists the game any more: every copy of it is flagged. */
export function isMissing(game: Pick<LibraryGame, 'entries'>): boolean {
  return game.entries.length > 0 && game.entries.every((entry) => entry.missing_since !== null);
}

/**
 * The first character of a title, whole (an emoji is one, though it is two in a string), in
 * capitals; empty for a game no source has named.
 */
export function titleInitial(name: string | null, language: string): string {
  return ([...(name ?? '').trim()][0] ?? '').toLocaleUpperCase(language);
}

/**
 * The address that asks the Steam client of this machine to launch the game: `steam://run/`
 * and the game's number at Steam. `null` when no copy of it is still listed there, or when
 * what the store gave as its number is not one: nothing else ever goes into that address.
 */
export function steamLaunchAddress(game: Pick<LibraryGame, 'entries'>): string | null {
  const owned = game.entries.find(
    (entry) =>
      entry.source === 'steam' && entry.missing_since === null && /^\d+$/.test(entry.external_id),
  );
  return owned ? `steam://run/${owned.external_id}` : null;
}

/**
 * The game's page on the Steam store, from any copy of it Steam knows, listed or not. `null`
 * when Steam knows none, or when what it gave as the game's number is not one.
 */
export function steamStoreAddress(stores: readonly { source: string; external_id: string }[]) {
  const known = stores.find((store) => store.source === 'steam' && /^\d+$/.test(store.external_id));
  return known ? `https://store.steampowered.com/app/${known.external_id}/` : null;
}

/** The longest playtime among the games: what a full bar stands for. */
export function longestPlaytime(games: readonly LibraryGame[]): number {
  return games.reduce((longest, game) => Math.max(longest, game.playtime_seconds ?? 0), 0);
}

/**
 * The hue of a game's placeholder cover, 0 to 359: always the same for one game, and spread
 * over the wheel from one game to the next.
 */
export function coverHue(gameId: string): number {
  let hash = 0;
  for (const letter of gameId) hash = (hash * 31 + letter.charCodeAt(0)) >>> 0;
  return hash % 360;
}

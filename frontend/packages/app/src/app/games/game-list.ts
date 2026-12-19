import type { LibraryGame, StatusValue } from '@respawn/data';
import { type SaidPlaytime, compareTitles, saidPlaytime } from '@app/format/format';

/**
 * What the screens make of the games the browser holds: which ones a filter keeps, how many
 * each would keep, in what order, and how the Library's address says it. The whole library is
 * in the browser, so none of this asks the API. A search of the titles is `title-search`'s.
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

/** A store said it was played, some time or a last session: the rule of the API's figures, which the home shows. */
export function launched(game: Pick<LibraryGame, 'playtime_seconds' | 'last_played_at'>): boolean {
  return (game.playtime_seconds ?? 0) > 0 || game.last_played_at !== null;
}

/**
 * A game's playtime in all, as a caption under its title says it: `brief` for a game launched
 * with no time counted yet, a session too short for its store to count, `never` for one never
 * launched, `null` when no store said.
 */
export function playtimeCaption(
  game: Pick<LibraryGame, 'playtime_seconds' | 'last_played_at'>,
  language: string,
): SaidPlaytime | 'brief' | 'never' | null {
  const seconds = game.playtime_seconds;
  if (seconds === null) return null;
  if (seconds > 0) return saidPlaytime(seconds, language);
  return launched(game) ? 'brief' : 'never';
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

/** Two words in an order that never changes between two looks, whatever the language. */
function byCode(a: string, b: string): number {
  return a < b ? -1 : a > b ? 1 : 0;
}

/**
 * The stores' tags the games bear, each with how many: the most borne first, then by the name
 * the reader sees (`name`, the key itself when none is given), as the language sorts it. The
 * picked ones come first, even when none of the games bears them, so they can be unpicked.
 */
export function storeTagCounts(
  games: readonly LibraryGame[],
  picked: readonly string[],
  language: string,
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
        compareTitles(names.get(a.tag)!, names.get(b.tag)!, language) ||
        byCode(a.tag, b.tag),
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
 * name, as the language sorts it. The picked ones come first, even when none of the games bears
 * them, so they can be unpicked: the whole library says which kind each is.
 */
export function tagCounts(
  games: readonly LibraryGame[],
  library: readonly LibraryGame[],
  kind: 'genres' | 'themes',
  picked: readonly string[],
  language: string,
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
        compareTitles(a.tag, b.tag, language) ||
        byCode(a.tag, b.tag),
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
 * What narrows the Library, as its address says it: the filter of its row, the genres and
 * themes and the stores' tags a game must all bear, the lengths and the statuses it must have
 * one of, and whether it must be a favourite. One value, read from the address and written back
 * to it whole.
 */
export interface LibraryFilters {
  readonly filter: LibraryFilter;
  readonly tags: readonly string[];
  readonly storeTags: readonly string[];
  readonly lengths: readonly LibraryLength[];
  readonly statuses: readonly StatusValue[];
  readonly favourites: boolean;
}

/** Every game: nothing narrows the Library. */
export const NO_FILTERS: LibraryFilters = {
  filter: 'all',
  tags: [],
  storeTags: [],
  lengths: [],
  statuses: [],
  favourites: false,
};

/** The words of an address, as the router reads them. */
export interface AddressWords {
  get(word: string): string | null;
  getAll(word: string): string[];
}

/** The filters an address asks for, what it does not know left out. */
export function askedFilters(words: AddressWords): LibraryFilters {
  return {
    filter: askedFilter(words.get(LIBRARY_FILTER)),
    tags: askedTags(words.getAll(LIBRARY_GENRE)),
    storeTags: askedTags(words.getAll(LIBRARY_TAG)),
    lengths: askedLengths(words.getAll(LIBRARY_LENGTH)),
    statuses: askedStatuses(words.getAll(LIBRARY_STATUS)),
    favourites: words.get(LIBRARY_FAVOURITES) === '1',
  };
}

/**
 * The words of the Library's address that show a part of it: a filter or an order left out,
 * or the first one, is not written.
 */
export function libraryWords(
  part: Partial<LibraryFilters> & { sort?: LibrarySort },
): Record<string, string | string[]> {
  const words: Record<string, string | string[]> = {};
  if (part.filter && part.filter !== 'all') words[LIBRARY_FILTER] = part.filter;
  if (part.sort && part.sort !== 'last_played') words[LIBRARY_SORT] = part.sort;
  if (part.tags?.length) words[LIBRARY_GENRE] = [...part.tags];
  if (part.storeTags?.length) words[LIBRARY_TAG] = [...part.storeTags];
  if (part.lengths?.length) words[LIBRARY_LENGTH] = [...part.lengths];
  if (part.statuses?.length) words[LIBRARY_STATUS] = [...part.statuses];
  if (part.favourites) words[LIBRARY_FAVOURITES] = '1';
  return words;
}

/**
 * The words of the filters that changed from those the address said: `null` for one to take
 * off. A filter left as it was keeps its words, even those the Library does not read (an old
 * link's value, `filter=all` written out): only the menu that changes rewrites its own.
 */
export function filterWords(
  filters: LibraryFilters,
  before: LibraryFilters,
): Record<string, string | string[] | null> {
  const written = libraryWords(filters);
  const same = (a: readonly string[], b: readonly string[]) =>
    a.length === b.length && a.every((each, at) => each === b[at]);
  const changed: [string, boolean][] = [
    [LIBRARY_FILTER, filters.filter !== before.filter],
    [LIBRARY_GENRE, !same(filters.tags, before.tags)],
    [LIBRARY_TAG, !same(filters.storeTags, before.storeTags)],
    [LIBRARY_LENGTH, !same(filters.lengths, before.lengths)],
    [LIBRARY_STATUS, !same(filters.statuses, before.statuses)],
    [LIBRARY_FAVOURITES, filters.favourites !== before.favourites],
  ];
  return Object.fromEntries(
    changed.filter(([, differs]) => differs).map(([word]) => [word, written[word] ?? null]),
  );
}

/**
 * The menus that narrow the Library, each a dimension of its filters: the genres and the themes
 * (both kept as `tags`), the stores' tags, the lengths, the statuses.
 */
export type FilterDimension = 'genres' | 'themes' | 'tags' | 'lengths' | 'statuses';

/** A choice of a few fixed ones picked, or unpicked: they keep their own order. */
function toggledFixed<T extends string>(
  all: readonly T[],
  picked: readonly T[],
  choice: string,
): readonly T[] {
  const known = all.find((each) => each === choice);
  if (known === undefined) return picked;
  return picked.includes(known)
    ? picked.filter((each) => each !== known)
    : all.filter((each) => each === known || picked.includes(each));
}

/** A choice picked, after the others, or unpicked. */
function toggledFree(picked: readonly string[], choice: string): string[] {
  return picked.includes(choice) ? picked.filter((each) => each !== choice) : [...picked, choice];
}

/**
 * The filters with a choice of a menu picked, or unpicked: a genre, a theme or a tag goes after
 * the others; a length or a status takes its place in the menu's order, and one the menu does
 * not know changes nothing.
 */
export function toggled(
  filters: LibraryFilters,
  dimension: FilterDimension,
  choice: string,
): LibraryFilters {
  switch (dimension) {
    case 'genres':
    case 'themes':
      return { ...filters, tags: toggledFree(filters.tags, choice) };
    case 'tags':
      return { ...filters, storeTags: toggledFree(filters.storeTags, choice) };
    case 'lengths':
      return { ...filters, lengths: toggledFixed(LENGTHS, filters.lengths, choice) };
    case 'statuses':
      return { ...filters, statuses: toggledFixed(STATUSES, filters.statuses, choice) };
  }
}

/** The filters with some choices of a menu taken off, whatever else they say kept. */
export function dropped(
  filters: LibraryFilters,
  dimension: FilterDimension,
  choices: readonly string[],
): LibraryFilters {
  const left = <T extends string>(picked: readonly T[]) =>
    picked.filter((each) => !choices.includes(each));
  switch (dimension) {
    case 'genres':
    case 'themes':
      return { ...filters, tags: left(filters.tags) };
    case 'tags':
      return { ...filters, storeTags: left(filters.storeTags) };
    case 'lengths':
      return { ...filters, lengths: left(filters.lengths) };
    case 'statuses':
      return { ...filters, statuses: left(filters.statuses) };
  }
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

/** The longest playtime among the games: what a full bar stands for. */
export function longestPlaytime(games: readonly LibraryGame[]): number {
  return games.reduce((longest, game) => Math.max(longest, game.playtime_seconds ?? 0), 0);
}

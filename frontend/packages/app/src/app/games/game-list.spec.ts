import type { LibraryGame } from '@respawn/data';
import { convertToParamMap } from '@angular/router';
import { game } from '@app/testing/games';
import { matching } from '@app/games/title-search';
import {
  NO_FILTERS,
  askedFilters,
  completion,
  dropped,
  filterCounts,
  filterWords,
  inBacklog,
  kept,
  libraryWords,
  longestPlaytime,
  sorted,
  toggled,
  askedLengths,
  askedStatuses,
  askedTags,
  lengthCounts,
  lengthOf,
  statusCounts,
  shortTag,
  storeTagCounts,
  storeTagName,
  tagCounts,
  timeLeft,
  withLengths,
  withStatuses,
  withStoreTags,
  withTags,
} from '@app/games/game-list';

const names = (games: LibraryGame[]) => games.map((each) => each.name);

const PORTAL = game('Portal 2', {
  playtime_seconds: 7200,
  recent_playtime_seconds: 3600,
  last_played_at: '2026-11-20T20:00:00Z',
});
const HADES = game('Hades', { playtime_seconds: 360000, last_played_at: '2025-03-02T20:00:00Z' });
const POKEMON = game('Pokémon', { playtime_seconds: null, recent_playtime_seconds: null });
const CELESTE = game('celeste');
const ALL = [PORTAL, HADES, POKEMON, CELESTE];

describe('library view', () => {
  it('keeps what a filter asks for', () => {
    expect(names(kept(ALL, 'launched'))).toEqual(['Portal 2', 'Hades']);
    expect(names(kept(ALL, 'recent'))).toEqual(['Portal 2']);
    expect(kept(ALL, 'all')).toHaveLength(4);
  });

  it('takes a game with a last session and no time yet as launched, as the stats of the API do', () => {
    const brief = game('Brief', { playtime_seconds: 0, last_played_at: '2026-11-20T20:00:00Z' });
    expect(names(kept([brief], 'launched'))).toEqual(['Brief']);
    expect(kept([brief], 'never')).toEqual([]);
  });

  it('counts an unknown playtime among the never launched, as the home does', () => {
    expect(names(kept(ALL, 'never'))).toEqual(['Pokémon', 'celeste']);
    expect(filterCounts(ALL)).toEqual({ all: 4, launched: 2, recent: 1, never: 2, backlog: 2 });
  });

  it('sorts by title as the language does', () => {
    expect(names(sorted(ALL, 'name', 'en'))).toEqual(['celeste', 'Hades', 'Pokémon', 'Portal 2']);
  });

  it('puts a game no source has named after every title, and finds it by no search', () => {
    const unnamed = game('?', { name: null });

    expect(sorted([unnamed, ...ALL], 'name', 'en').at(-1)).toBe(unnamed);
    expect(matching([unnamed, ...ALL], '?')).toEqual([]);
    expect(matching([unnamed, ...ALL], '')).toHaveLength(5);
  });

  it('puts the latest session first, and the games with none last, by title', () => {
    expect(names(sorted(ALL, 'last_played', 'en'))).toEqual([
      'Portal 2',
      'Hades',
      'celeste',
      'Pokémon',
    ]);
  });

  it('puts the longest playtime first, and an unknown one after a zero', () => {
    expect(names(sorted(ALL, 'playtime', 'en'))).toEqual([
      'Hades',
      'Portal 2',
      'celeste',
      'Pokémon',
    ]);
  });

  it('leaves the games it was given in their order', () => {
    sorted(ALL, 'name', 'en');

    expect(names(ALL)).toEqual(['Portal 2', 'Hades', 'Pokémon', 'celeste']);
  });

  it('scales the bars on the most played game', () => {
    expect(longestPlaytime(ALL)).toBe(360000);
    expect(longestPlaytime([])).toBe(0);
  });
});

describe('the genres, themes and lengths', () => {
  const HOUR = 3600;
  const celeste = game('Celeste', { genres: ['Platform', 'Indie'], normally_seconds: 8 * HOUR });
  const hades = game('Hades', {
    genres: ['Role-playing (RPG)', 'Indie'],
    themes: ['Action'],
    normally_seconds: 30 * HOUR,
  });
  const disco = game('Disco Elysium', { genres: ['Role-playing (RPG)'], normally_seconds: 0 });
  const all = [celeste, hades, disco];

  it('puts a game in its length, 30 hours still in the middle one, nothing said as unknown', () => {
    expect(lengthOf({ normally_seconds: 10 * HOUR - 1 })).toBe('short');
    expect(lengthOf({ normally_seconds: 10 * HOUR })).toBe('medium');
    expect(lengthOf({ normally_seconds: 30 * HOUR })).toBe('medium');
    expect(lengthOf({ normally_seconds: 30 * HOUR + 1 })).toBe('long');
    expect(lengthOf({ normally_seconds: 0 })).toBe('unknown');
    expect(lengthOf({ normally_seconds: null })).toBe('unknown');
    // Past 200 hours, a game that never ends: no duration to count.
    expect(lengthOf({ normally_seconds: 200 * HOUR })).toBe('long');
    expect(lengthOf({ normally_seconds: 33501 * HOUR })).toBe('unknown');
  });

  it('keeps the games that bear every tag, and those of any length', () => {
    expect(names(withTags(all, ['Indie']))).toEqual(['Celeste', 'Hades']);
    expect(names(withTags(all, ['Indie', 'Role-playing (RPG)']))).toEqual(['Hades']);
    expect(names(withTags(all, []))).toEqual(['Celeste', 'Hades', 'Disco Elysium']);
    expect(names(withLengths(all, ['short', 'unknown']))).toEqual(['Celeste', 'Disco Elysium']);
    expect(lengthCounts(all)).toEqual({ short: 1, medium: 1, long: 0, unknown: 1 });
  });

  it('keeps the games of any status, whoever said it, and none without one', () => {
    const since = '2026-12-01T10:00:00Z';
    const playing = game('Balatro', { status: { value: 'playing', set_by: 'play', since } });
    const finished = game('Celeste', { status: { value: 'finished', set_by: 'hand', since } });
    const paused = game('Hades', { status: { value: 'paused', set_by: 'hand', since } });
    const games = [playing, finished, paused, disco];

    expect(names(withStatuses(games, ['playing', 'finished']))).toEqual(['Balatro', 'Celeste']);
    expect(names(withStatuses(games, []))).toEqual([
      'Balatro',
      'Celeste',
      'Hades',
      'Disco Elysium',
    ]);
    expect(statusCounts(games)).toEqual({
      to_play: 0,
      playing: 1,
      paused: 1,
      finished: 1,
      dropped: 0,
    });
    expect(askedStatuses(['dropped', 'playing', 'done', 'playing'])).toEqual([
      'playing',
      'dropped',
    ]);
  });

  it('counts the games launched that can be finished, and how many were said finished or dropped', () => {
    const since = '2026-12-01T10:00:00Z';
    const games = [
      game('Celeste', {
        playtime_seconds: 3600,
        status: { value: 'finished', set_by: 'hand', since },
      }),
      game('Hades', {
        playtime_seconds: 3600,
        status: { value: 'dropped', set_by: 'hand', since },
      }),
      game('Balatro', {
        playtime_seconds: 3600,
        status: { value: 'playing', set_by: 'play', since },
      }),
      game('Factorio', {
        playtime_seconds: 3600,
        endless_since: since,
        status: { value: 'finished', set_by: 'hand', since },
      }),
      game('Inside', { status: { value: 'finished', set_by: 'hand', since } }),
    ];

    expect(completion(games)).toEqual({ launched: 3, finished: 1, dropped: 1, endless: 1 });
  });

  it('leaves out of what is left to play a game set to play but already played as long as it takes', () => {
    const since = '2026-12-01T10:00:00Z';
    const toPlay = { value: 'to_play', set_by: 'hand', since } as const;

    expect(
      inBacklog(
        game('Tunic', { playtime_seconds: 72000, normally_seconds: 36000, status: toPlay }),
      ),
    ).toBe(false);
    expect(
      inBacklog(
        game('Celeste', { playtime_seconds: 7200, normally_seconds: 36000, status: toPlay }),
      ),
    ).toBe(true);
    expect(
      inBacklog(
        game('Pokémon', { playtime_seconds: 72000, normally_seconds: null, status: toPlay }),
      ),
    ).toBe(true);
  });

  it('gives what is left of a game at a normal pace, nothing once played that long', () => {
    expect(timeLeft(game('Celeste', { normally_seconds: 36000, playtime_seconds: 7200 }))).toBe(
      28800,
    );
    expect(timeLeft(game('Tunic', { normally_seconds: 36000, playtime_seconds: 72000 }))).toBe(0);
    expect(timeLeft(game('Inside', { normally_seconds: 36000, playtime_seconds: null }))).toBe(
      36000,
    );
    expect(timeLeft(game('Pokémon', { normally_seconds: null }))).toBeNull();
  });

  it('reads the address once per tag and per length, in order, what it does not know left out', () => {
    expect(askedTags([' Indie ', 'Indie', '', 'Action'])).toEqual(['Indie', 'Action']);
    expect(askedLengths(['unknown', 'short', 'huge'])).toEqual(['short', 'unknown']);
  });

  it('counts the tags of one kind, the picked first even when none of the games bears them', () => {
    expect(tagCounts(all, all, 'genres', [], 'en')).toEqual([
      { tag: 'Indie', count: 2 },
      { tag: 'Role-playing (RPG)', count: 2 },
      { tag: 'Platform', count: 1 },
    ]);
    expect(tagCounts([disco], all, 'genres', ['Platform'], 'en')).toEqual([
      { tag: 'Platform', count: 0 },
      { tag: 'Role-playing (RPG)', count: 1 },
    ]);
    // A theme picked is not offered among the genres.
    expect(tagCounts([disco], all, 'genres', ['Action'], 'en')).toEqual([
      { tag: 'Role-playing (RPG)', count: 1 },
    ]);
  });

  it('puts the tags borne as often in the order of the language shown', () => {
    // Swedish puts "Ä" after "Z", English with "A": the reader's language decides, not the
    // browser's.
    const zombies = game('Z', { themes: ['Zombies'] });
    const adventure = game('A', { themes: ['Äventyr'] });
    const order = (language: string) =>
      tagCounts([zombies, adventure], [zombies, adventure], 'themes', [], language).map(
        (each) => each.tag,
      );

    expect(order('en')).toEqual(['Äventyr', 'Zombies']);
    expect(order('sv')).toEqual(['Zombies', 'Äventyr']);
  });

  it('shortens the long names a chip shows, and leaves the others', () => {
    expect(shortTag('Role-playing (RPG)')).toBe('RPG');
    expect(shortTag('Indie')).toBe('Indie');
  });
});

describe('the stores’ tags', () => {
  const hollow = game('Hollow Knight', { store_tags: ['steam:1628', 'steam:29482'] });
  const sekiro = game('Sekiro', { store_tags: ['steam:29482', 'steam:4026'] });
  const portal = game('Portal 2', { store_tags: ['steam:1664'] });
  const all = [hollow, sekiro, portal];

  it('keeps the games that bear every tag picked, all of them for none', () => {
    expect(names(withStoreTags(all, ['steam:29482']))).toEqual(['Hollow Knight', 'Sekiro']);
    expect(names(withStoreTags(all, ['steam:29482', 'steam:1628']))).toEqual(['Hollow Knight']);
    expect(names(withStoreTags(all, []))).toEqual(['Hollow Knight', 'Sekiro', 'Portal 2']);
  });

  it('counts them, the most borne first, the picked first even when none of the games bears them', () => {
    expect(storeTagCounts(all, [], 'en')).toEqual([
      { tag: 'steam:29482', count: 2 },
      { tag: 'steam:1628', count: 1 },
      { tag: 'steam:1664', count: 1 },
      { tag: 'steam:4026', count: 1 },
    ]);
    expect(storeTagCounts([portal], ['steam:29482'], 'en')).toEqual([
      { tag: 'steam:29482', count: 0 },
      { tag: 'steam:1664', count: 1 },
    ]);
  });

  it('puts the tags borne as often in the order of the names the reader sees', () => {
    const shown: Record<string, string> = {
      'steam:1628': 'Metroidvania',
      'steam:1664': 'Casse-tête',
      'steam:4026': 'Difficile',
    };
    expect(
      storeTagCounts([hollow, sekiro, portal], [], 'fr', (key) => shown[key] ?? key).map(
        (each) => each.tag,
      ),
    ).toEqual(['steam:29482', 'steam:1664', 'steam:4026', 'steam:1628']);
  });

  it('names a tag in the language asked, then in English, then by its key', () => {
    const names = new Map<string, Record<string, string>>([
      ['steam:29482', { en: 'Souls-like', fr: 'De type Souls' }],
      ['steam:1628', { en: 'Metroidvania' }],
    ]);
    expect(storeTagName('steam:29482', names, 'fr')).toBe('De type Souls');
    expect(storeTagName('steam:1628', names, 'fr')).toBe('Metroidvania');
    expect(storeTagName('steam:4026', names, 'fr')).toBe('steam:4026');
  });
});

describe('the Library’s filters as one value', () => {
  it('reads every filter from the address, what it does not know left out', () => {
    const words = convertToParamMap({
      filter: 'backlog',
      genre: ['Indie', ' Indie ', 'Action'],
      tag: ['steam:1628'],
      length: ['unknown', 'short', 'huge'],
      status: ['paused', 'to_play', 'later'],
      favourites: '1',
    });

    expect(askedFilters(words)).toEqual({
      filter: 'backlog',
      tags: ['Indie', 'Action'],
      storeTags: ['steam:1628'],
      lengths: ['short', 'unknown'],
      statuses: ['to_play', 'paused'],
      favourites: true,
    });
    expect(askedFilters(convertToParamMap({ filter: 'odd', favourites: 'yes' }))).toEqual(
      NO_FILTERS,
    );
  });

  it('writes on the address only what narrows, and takes the rest off', () => {
    const filters = { ...NO_FILTERS, tags: ['Indie'], favourites: true };

    expect(libraryWords({ ...filters, sort: 'name' })).toEqual({
      sort: 'name',
      genre: ['Indie'],
      favourites: '1',
    });
    expect(libraryWords({ filter: 'all', sort: 'last_played' })).toEqual({});
    // Only what changed is written: here the genres and the favourites, from nothing.
    expect(filterWords(filters, NO_FILTERS)).toEqual({ genre: ['Indie'], favourites: '1' });
    // A filter taken off is taken off the address; the others are not touched.
    expect(filterWords({ ...filters, favourites: false }, filters)).toEqual({ favourites: null });
    // Read back, the words give the same filters.
    const next = { ...filters, lengths: ['long'] as const, filter: 'never' as const };
    const written = filterWords(next, NO_FILTERS);
    const kept = Object.fromEntries(Object.entries(written).filter(([, value]) => value !== null));
    expect(askedFilters(convertToParamMap(kept))).toEqual(next);
  });

  it('keeps the words of an old link that a change does not touch', () => {
    const words = { length: 'bogus', favourites: 'yes', filter: 'all', status: 'finished' };
    const read = askedFilters(convertToParamMap(words));
    expect(read).toEqual({ ...NO_FILTERS, statuses: ['finished'] });

    // A genre picked: none of those words is written again, so none is lost.
    expect(filterWords({ ...read, tags: ['Indie'] }, read)).toEqual({ genre: ['Indie'] });
    // The status menu changed: its own word is rewritten, the others stay.
    expect(filterWords({ ...read, statuses: [] }, read)).toEqual({ status: null });
  });

  it('picks a tag after the others, and a length or a status in its menu’s order', () => {
    const genre = toggled(NO_FILTERS, 'genres', 'Indie');
    const both = toggled(genre, 'themes', 'Action');
    expect(both.tags).toEqual(['Indie', 'Action']);
    expect(toggled(both, 'genres', 'Indie').tags).toEqual(['Action']);
    expect(toggled(NO_FILTERS, 'tags', 'steam:1628').storeTags).toEqual(['steam:1628']);

    const long = toggled(NO_FILTERS, 'lengths', 'long');
    expect(toggled(long, 'lengths', 'short').lengths).toEqual(['short', 'long']);
    expect(toggled(long, 'lengths', 'long').lengths).toEqual([]);
    expect(toggled(long, 'lengths', 'huge')).toEqual(long);
    const paused = toggled(NO_FILTERS, 'statuses', 'paused');
    expect(toggled(paused, 'statuses', 'to_play').statuses).toEqual(['to_play', 'paused']);
    // The other dimensions are left as they were.
    expect(toggled(both, 'lengths', 'short')).toEqual({ ...both, lengths: ['short'] });
  });

  it('takes some choices of one menu off, and keeps the rest', () => {
    const filters = {
      ...NO_FILTERS,
      tags: ['Indie', 'Action'],
      storeTags: ['steam:1628', 'steam:4026'],
      lengths: ['short', 'long'] as const,
      statuses: ['playing', 'paused'] as const,
    };

    expect(dropped(filters, 'themes', ['Action']).tags).toEqual(['Indie']);
    expect(dropped(filters, 'tags', ['steam:1628', 'steam:4026']).storeTags).toEqual([]);
    expect(dropped(filters, 'lengths', ['short'])).toEqual({ ...filters, lengths: ['long'] });
    expect(dropped(filters, 'statuses', ['paused']).statuses).toEqual(['playing']);
  });
});

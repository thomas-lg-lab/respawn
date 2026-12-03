import type { LibraryGame } from '@respawn/data';
import { game } from '@app/testing/games';
import { foundIn, letters, matching, suggested } from '@app/games/title-search';

const names = (games: LibraryGame[]) => games.map((each) => each.name);

const PORTAL = game('Portal 2', { playtime_seconds: 7200 });
const HADES = game('Hades', { playtime_seconds: 360000 });
const POKEMON = game('Pokémon', { playtime_seconds: null, recent_playtime_seconds: null });
const CELESTE = game('celeste');
const ALL = [PORTAL, HADES, POKEMON, CELESTE];

describe('title search', () => {
  it('finds a title whatever its case and its accents, and everything when nothing is typed', () => {
    expect(names(matching(ALL, 'pokemon'))).toEqual(['Pokémon']);
    expect(names(matching(ALL, '  PORT '))).toEqual(['Portal 2']);
    expect(matching(ALL, '   ')).toHaveLength(4);
    expect(matching(ALL, 'zelda')).toEqual([]);
  });

  it('counts the letters a search is read with', () => {
    expect(letters('  Poké ')).toBe(4);
    expect(letters('^^')).toBe(0);
    expect(letters('   ')).toBe(0);
    // An accent written apart is not a letter more.
    expect(letters('e\u0301')).toBe(1);
  });

  it('cuts a title at the start of a word when what was typed is there, and leaves a sign out', () => {
    expect(foundIn('Smooth Theory', 'th')).toEqual({
      before: 'Smooth ',
      found: 'Th',
      after: 'eory',
    });
    expect(foundIn('WALL·E', 'wall')).toEqual({ before: '', found: 'WALL', after: '·E' });
    expect(foundIn('WALL·E', 'e')).toEqual({ before: 'WALL·', found: 'E', after: '' });
  });

  it('suggests nothing for a search made of signs alone', () => {
    expect(suggested(ALL, '^^', 'en')).toEqual([]);
    expect(suggested(ALL, '  ', 'en')).toEqual([]);
  });

  it('cuts a title around what was typed, whatever the case and the accents', () => {
    expect(foundIn('Slay the Spire', 'THE')).toEqual({
      before: 'Slay ',
      found: 'the',
      after: ' Spire',
    });
    expect(foundIn('Pokémon', 'poke')).toEqual({ before: '', found: 'Poké', after: 'mon' });
    // An accent written apart stays with its letter.
    expect(foundIn('Poke\u0301mon', 'poke')).toEqual({
      before: '',
      found: 'Poke\u0301',
      after: 'mon',
    });
    expect(foundIn('Pokémon', 'émo')).toEqual({ before: 'Pok', found: 'émo', after: 'n' });
    expect(foundIn('Hades', 'zelda')).toBeNull();
    expect(foundIn('Hades', '  ')).toBeNull();
  });

  it('suggests the titles that start with what was typed, then a word that does, then the rest', () => {
    const games = [
      game('The Witness', { playtime_seconds: 900000 }),
      game('Shadow of the Tomb Raider', { playtime_seconds: 600000 }),
      game('Into the Breach', { playtime_seconds: 300000 }),
      game('Thief', { playtime_seconds: 60 }),
      game('Thumper'),
    ];

    // "th" starts two titles and a word of the others; the most played first among each.
    expect(names(suggested(games, 'th', 'en'))).toEqual([
      'The Witness',
      'Thief',
      'Thumper',
      'Shadow of the Tomb Raider',
      'Into the Breach',
    ]);
    // "he" starts nothing: it is only held, and the playtime alone orders.
    expect(names(suggested(games, 'he', 'en'))).toEqual([
      'The Witness',
      'Shadow of the Tomb Raider',
      'Into the Breach',
    ]);
    expect(names(suggested(games, 'to', 'en'))).toEqual([
      'Shadow of the Tomb Raider',
      'Into the Breach',
    ]);
  });

  it('reads a title once per game, and again for a game read anew', () => {
    const first = game('Pokémon');
    const renamed = { ...first, name: 'Zelda' };

    expect(names(matching([first], 'poke'))).toEqual(['Pokémon']);
    expect(names(matching([renamed], 'zelda'))).toEqual(['Zelda']);
    expect(names(matching([first], 'zelda'))).toEqual([]);
  });
});

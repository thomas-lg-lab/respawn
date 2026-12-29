import { entry, game } from '@app/testing/games';
import { coverHue, isMissing, protonDbAddress, steamLaunchAddress } from '@app/games/game-traits';

describe('game traits', () => {
  it('flags a game once no store lists any copy of it', () => {
    expect(
      isMissing(game('Gone', { entries: [entry({ missing_since: '2026-11-19T04:00:00Z' })] })),
    ).toBe(true);
    expect(
      isMissing(
        game('Half', { entries: [entry({ missing_since: '2026-11-19T04:00:00Z' }), entry()] }),
      ),
    ).toBe(false);
    expect(isMissing(game('Bare'))).toBe(false);
  });

  it('gives a game the same hue each time, on the wheel', () => {
    const hue = coverHue('0b0f6f3e-6a59-4c8c-9a55-2d7f3f0d6c11');

    expect(hue).toBe(coverHue('0b0f6f3e-6a59-4c8c-9a55-2d7f3f0d6c11'));
    expect(hue).toBeGreaterThanOrEqual(0);
    expect(hue).toBeLessThan(360);
    expect(Number.isInteger(hue)).toBe(true);
  });

  it('gives the address that launches a game in Steam, from its number there', () => {
    expect(steamLaunchAddress(game('Portal 2', { entries: [entry()] }))).toBe('steam://run/620');
  });

  it('gives no address to launch a game Steam no longer lists, or one from another store', () => {
    const gone = game('Gone', { entries: [entry({ missing_since: '2026-11-19T04:00:00Z' })] });
    const elsewhere = game('Elsewhere', { entries: [{ ...entry(), source: 'gog' }] });

    expect(steamLaunchAddress(gone)).toBeNull();
    expect(steamLaunchAddress(elsewhere)).toBeNull();
    expect(steamLaunchAddress(game('Unowned'))).toBeNull();
  });

  it('never writes into the address a number that is not one', () => {
    const odd = game('Odd', { entries: [{ ...entry(), external_id: '620/../x' }] });

    expect(steamLaunchAddress(odd)).toBeNull();
  });

  it('gives the page of a game on ProtonDB from its number at Steam alone', () => {
    expect(protonDbAddress([{ source: 'steam', external_id: '620' }])).toBe(
      'https://www.protondb.com/app/620',
    );
    expect(protonDbAddress([{ source: 'gog', external_id: '620' }])).toBeNull();
    expect(protonDbAddress([{ source: 'steam', external_id: '620/../x' }])).toBeNull();
  });
});

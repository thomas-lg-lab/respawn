import { zoneOrUtc } from './account-zone';

describe('the zone dates are written in', () => {
  it("is the account's zone when this browser knows it, UTC otherwise", () => {
    expect(zoneOrUtc('Europe/Paris')).toBe('Europe/Paris');
    expect(zoneOrUtc(null)).toBe('UTC');
    expect(zoneOrUtc(undefined)).toBe('UTC');
    // A name this browser does not know would make every date throw.
    expect(zoneOrUtc('Not/A_Zone')).toBe('UTC');
  });
});

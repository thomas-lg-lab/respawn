import { SLOT, aroundSlot } from './slot';

describe('aroundSlot', () => {
  it('gives the words on each side of the slot, wherever the language puts it', () => {
    expect(aroundSlot(`Game data from ${SLOT}`)).toEqual({ before: 'Game data from ', after: '' });
    expect(aroundSlot(`${SLOT} de jeu`)).toEqual({ before: '', after: ' de jeu' });
    expect(aroundSlot(`a ${SLOT} b`)).toEqual({ before: 'a ', after: ' b' });
  });

  it('keeps the whole sentence before a slot it was not given', () => {
    expect(aroundSlot('Game data')).toEqual({ before: 'Game data', after: '' });
  });
});

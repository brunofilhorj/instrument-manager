import { expect, test } from 'vitest';
import { approval, item } from '../test/issues';
import { changesBetween, describeChange } from './enrichmentItem';

test('lists only what changes, by path, whatever the order of the keys', () => {
  const before = item({ rating: 'Hold', target: { price: 10, currency: 'BRL' }, tags: ['a', 'b'] });
  const after = item({ tags: ['a', 'b'], target: { currency: 'BRL', price: 12 }, note: 'novo' });

  expect(changesBetween(before, after)).toEqual([
    { path: 'rating', before: 'Hold', after: undefined },
    { path: 'target.price', before: 10, after: 12 },
    { path: 'note', before: undefined, after: 'novo' },
  ]);
});

test('a change of instrument is a change even with the same content', () => {
  const changes = changesBetween(item({ rating: 'Buy' }, ['a']), item({ rating: 'Buy' }, ['b']));
  expect(changes).toEqual([{ path: 'instrumentos', before: 'a', after: 'b' }]);
});

test('a withdrawal takes away everything in effect', () => {
  const close = { ...item({}), operation: 'Close' };
  expect(changesBetween(item({ rating: 'Buy' }), close)).toEqual([
    { path: 'instrumentos', before: 'instrument-1', after: undefined },
    { path: 'rating', before: 'Buy', after: undefined },
  ]);
});

test('summarizes the change for the queue', () => {
  expect(describeChange(approval({}, { rating: 'Buy' }))).toBe('Conteúdo novo');
  expect(describeChange(approval({}, { rating: 'Buy' }, { rating: 'Hold' }))).toBe('Muda rating');
  expect(describeChange(approval({}, { a: 1, b: 1, c: 1, d: 1 }, { a: 2, b: 2, c: 2, d: 2 }))).toBe('Muda a, b, c e mais 1');
});

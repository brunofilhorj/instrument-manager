import { expect, test } from 'vitest';
import { implausibleRange, parseValue, valueKindOf } from './claimValue';
import type { JsonValue } from './types';

const claims = (...values: JsonValue[]) => values.map((value, index) => ({ claimId: `${index}`, sourceId: 'inoa', value }));

test.each([
  [[110, 112], 'number'],
  [['2027-01-29', '2027-01-30'], 'date'],
  [['CDI', 'IPCA'], 'text'],
  [[true, false], 'boolean'],
  [[110, '110%'], 'json'],
  [[{ a: 1 }], 'json'],
  [[], 'json'],
] as const)('value kind of %j is %s', (values, kind) => {
  expect(valueKindOf(claims(...(values as readonly JsonValue[])))).toBe(kind);
});

test.each(['', '  ', '1.000,50', '1,000.50', '110%', '1e3', '0,1234567890123456'])('rejects the number %j', (raw) => {
  expect(parseValue('number', raw).ok).toBe(false);
});

test('accepts comma or dot as the decimal separator', () => {
  expect(parseValue('number', '110,25')).toEqual({ ok: true, value: 110.25 });
  expect(parseValue('number', '-0.0001')).toEqual({ ok: true, value: -0.0001 });
});

test('JSON needs to be valid and not null', () => {
  expect(parseValue('json', '{"a":1}')).toEqual({ ok: true, value: { a: 1 } });
  expect(parseValue('json', 'CDI').ok).toBe(false);
  expect(parseValue('json', 'null').ok).toBe(false);
});

test('JSON numbers that the browser would round are rejected, but digits inside text are not', () => {
  expect(parseValue('json', '{"rate":110.12345678901234567}').ok).toBe(false);
  expect(parseValue('json', '[1.2345678901234567e2]').ok).toBe(false);
  expect(parseValue('json', '{"rate":110.5,"id":"12345678901234567890"}').ok).toBe(true);
});

test.each([
  [1000.5, { min: 110, max: 112 }],
  [11, { min: 110, max: 112 }],
  [110.5, null],
  [224, null],
])('flags %j against claims 110 and 112 when it is out of half to double', (value, expected) => {
  const claims = [
    { claimId: 'a', sourceId: 'inoa', value: 110 },
    { claimId: 'b', sourceId: 'outro', value: 112 },
  ];
  expect(implausibleRange(claims, value)).toEqual(expected);
});

test('does not flag when a claim is not a positive number', () => {
  expect(implausibleRange([{ claimId: 'a', sourceId: 'inoa', value: 0 }], 1000)).toBeNull();
  expect(implausibleRange([{ claimId: 'a', sourceId: 'inoa', value: 'CDI' }], 'IPCA')).toBeNull();
});

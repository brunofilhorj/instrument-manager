import { expect, test } from 'vitest';
import { asSourceProfile, describeSla } from './profile';

const profile = {
  sourceId: 'inoa',
  canCreateInstruments: true,
  targets: [{ kinds: ['CDB'], pathPrefixes: [], mode: 'Active', coversAllKinds: false, coversAllPaths: true }],
  freshnessSla: '1.02:00:00',
};

test('reads the profile in the shape the initial load stores', () => {
  expect(asSourceProfile(profile)).toEqual(profile);
});

test.each([
  ['lower-case mode', { ...profile, targets: [{ kinds: [], pathPrefixes: [], mode: 'active' }] }],
  ['numeric mode', { ...profile, targets: [{ kinds: [], pathPrefixes: [], mode: 0 }] }],
  ['second spelling of a field', { ...profile, targets: [{ kinds: [], pathPrefixes: [], mode: 'Shadow', Mode: 'Active' }] }],
  ['missing field', { sourceId: 'inoa', targets: [] }],
  ['unknown kind', { ...profile, targets: [{ kinds: ['cdb'], pathPrefixes: [], mode: 'Off' }] }],
  ['not an object', 'inoa'],
])('refuses to interpret %s', (_, content) => {
  expect(asSourceProfile(content)).toBeNull();
});

test.each([
  ['1.02:00:00', '26 h'],
  ['00:30:00', '0 h 30 min'],
  [null, 'Sem SLA'],
])('describes the freshness SLA %s', (sla, text) => {
  expect(describeSla(sla)).toBe(text);
});

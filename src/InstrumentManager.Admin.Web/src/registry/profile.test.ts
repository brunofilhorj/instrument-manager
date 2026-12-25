import { expect, test } from 'vitest';
import { asSourceProfile, describeAliasTypes, describePaths, describeSla } from './profile';

const profile = {
  sourceId: 'inoa',
  canCreateInstruments: true,
  targets: [{ kinds: ['CDB'], pathPrefixes: [], mode: 'Active', coversAllKinds: false, coversAllPaths: true }],
  freshnessSla: '1.02:00:00',
};

test('reads the profile in the shape the initial load stores', () => {
  expect(asSourceProfile(profile)).toEqual(profile);
});

test('reads a profile with the fixed income classes', () => {
  const target = { kinds: ['LF', 'Debenture', 'GovernmentBond'], pathPrefixes: [], mode: 'Active' };
  expect(asSourceProfile({ ...profile, targets: [target] })?.targets).toEqual([target]);
});

test('reads a target of enrichment types and does not show it as the whole record', () => {
  const target = { kinds: [], pathPrefixes: [], mode: 'Active', enrichmentTypes: ['analysis'], coversAllPaths: false };
  const parsed = asSourceProfile({ ...profile, targets: [target] });
  expect(describePaths(parsed!.targets[0]!)).toBe('Enriquecimento: analysis');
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
  [null, true, 'Todos (padrão de quem cria)'],
  [undefined, false, 'Nenhum (padrão de quem não cria)'],
  [[], true, 'Nenhum'],
  [['INTERNAL_CODE', 'TICKER'], false, 'INTERNAL_CODE, TICKER'],
])('describes the alias types %j', (aliasTypes, canCreateInstruments, text) => {
  const parsed = asSourceProfile({ ...profile, canCreateInstruments, ...(aliasTypes === undefined ? {} : { aliasTypes }) });
  expect(describeAliasTypes(parsed!)).toBe(text);
});

test.each([
  ['1.02:00:00', '26 h'],
  ['00:30:00', '0 h 30 min'],
  [null, 'Sem SLA'],
])('describes the freshness SLA %s', (sla, text) => {
  expect(describeSla(sla)).toBe(text);
});

import type { JsonValue } from '../curation/types';
import type { SourceMode, SourceProfile, SourceTarget } from './types';

/** `InstrumentKind` do Domain. */
export const InstrumentKinds = [
  'Equity',
  'Unit',
  'BDR',
  'FII',
  'ETF',
  'CDB',
  'LF',
  'LCI',
  'LCA',
  'LCD',
  'CRI',
  'CRA',
  'Debenture',
  'GovernmentBond',
  'Fund',
] as const;
export const SourceModes: readonly SourceMode[] = ['Active', 'Shadow', 'Off'];

const ProfileFields = ['sourceId', 'canCreateInstruments', 'targets', 'freshnessSla', 'aliasTypes', 'pendingReferenceTtl'];
// `coversAll*` são derivados das listas: a carga inicial os grava, e os hosts os ignoram ao ler.
const TargetFields = ['kinds', 'pathPrefixes', 'mode', 'enrichmentTypes', 'coversAllKinds', 'coversAllPaths'];

/**
 * O conteúdo como perfil, ou `null` quando ele foge da forma que a tela sabe mostrar. A API aceita outras grafias
 * (`Mode`, `shadow`); nesses casos quem revisa vê o JSON inteiro, e não uma leitura que pode divergir da dos hosts.
 */
export function asSourceProfile(content: JsonValue): SourceProfile | null {
  if (!isObject(content) || !hasOnly(content, ProfileFields)) return null;
  const { sourceId, canCreateInstruments, targets, freshnessSla = null, aliasTypes = null, pendingReferenceTtl = null } = content;
  const valid =
    typeof sourceId === 'string' &&
    typeof canCreateInstruments === 'boolean' &&
    (freshnessSla === null || typeof freshnessSla === 'string') &&
    (pendingReferenceTtl === null || typeof pendingReferenceTtl === 'string') &&
    (aliasTypes === null || isTextList(aliasTypes)) &&
    Array.isArray(targets) &&
    targets.every(isTarget);
  return valid ? (content as unknown as SourceProfile) : null;
}

function isTarget(value: JsonValue): boolean {
  if (!isObject(value) || !hasOnly(value, TargetFields)) return false;
  return (
    isTextList(value.kinds, InstrumentKinds) &&
    isTextList(value.pathPrefixes) &&
    ((value.enrichmentTypes ?? null) === null || isTextList(value.enrichmentTypes)) &&
    SourceModes.some((mode) => mode === value.mode)
  );
}

export const isTextList = (value: JsonValue | undefined, allowed?: readonly string[]) =>
  Array.isArray(value) && value.every((item) => typeof item === 'string' && (!allowed || allowed.includes(item)));

export const isObject = (value: JsonValue): value is { [key: string]: JsonValue } =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

export const hasOnly = (value: object, fields: readonly string[]) => Object.keys(value).every((key) => fields.includes(key));

export const describeKinds = (target: SourceTarget) => target.kinds.join(', ') || 'Todas as classes';
export const describePaths = (target: SourceTarget) =>
  target.enrichmentTypes
    ? `Enriquecimento: ${target.enrichmentTypes.join(', ')}`
    : target.pathPrefixes.join(', ') || 'Registro inteiro';

/** Sem a lista, vale o direito de criar instrumentos; lista vazia não permite nenhum tipo. */
export function describeAliasTypes(profile: SourceProfile): string {
  if (!profile.aliasTypes) return profile.canCreateInstruments ? 'Todos (padrão de quem cria)' : 'Nenhum (padrão de quem não cria)';
  return profile.aliasTypes.join(', ') || 'Nenhum';
}

/** Sem o campo, vale o padrão do `SourceProfile` do Domain. */
export const describePendingTtl = (profile: SourceProfile) => describeDuration(profile.pendingReferenceTtl ?? '3.00:00:00');

export const describeSla = (sla: string | null | undefined) => (sla ? describeDuration(sla) : 'Sem SLA');

/** `1.02:00:00` vira `26 h`. */
function describeDuration(sla: string): string {
  const match = /^(?:(\d+)\.)?(\d{2}):(\d{2}):00$/.exec(sla);
  if (!match) return sla;
  const hours = Number(match[1] ?? 0) * 24 + Number(match[2]);
  const minutes = Number(match[3]);
  return minutes ? `${hours} h ${minutes} min` : `${hours} h`;
}

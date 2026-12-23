import type { JsonValue } from '../curation/types';
import { hasOnly, InstrumentKinds, isObject, isTextList } from './profile';
import type { ApprovalMode, EnrichmentPolicy, EnrichmentRule, EnrichmentType } from './types';

export const Shapes: Record<EnrichmentType['shape'], string> = { State: 'Um conteúdo atual por chave', Series: 'Série de observações', Links: 'Ligação entre instrumentos' };
export const Destinations: Record<EnrichmentType['destination'], string> = { Facet: 'Ligado ao instrumento (include=)', Claims: 'Campos do cadastro' };
export const ApprovalModes: Record<ApprovalMode, string> = {
  Manual: 'Tudo passa por aprovação',
  ManualOnException: 'Só o suspeito passa por aprovação',
  Automatic: 'Automática: aplica o válido',
};
const Criticalities = ['Critical', 'Normal', 'Low'];

const TypeFields = ['name', 'version', 'payloadSchema', 'shape', 'destination', 'criticality', 'audiences', 'previousSchema'];
const RuleFields = ['sources', 'kinds', 'approval', 'closeApproval'];

/** The content as a type, or `null` when it is not written the way this screen edits (see `asSourceProfile`). */
export function asEnrichmentType(content: JsonValue): EnrichmentType | null {
  if (!isObject(content) || !hasOnly(content, TypeFields)) return null;
  const { name, version, payloadSchema, shape, destination, criticality, audiences, previousSchema = null } = content;
  const valid =
    typeof name === 'string' &&
    typeof version === 'number' &&
    isObject(payloadSchema ?? null) &&
    isOneOf(shape, Object.keys(Shapes)) &&
    isOneOf(destination, Object.keys(Destinations)) &&
    isOneOf(criticality, Criticalities) &&
    isTextList(audiences) &&
    (previousSchema === null || (isObject(previousSchema) && typeof previousSchema.version === 'number'));
  return valid ? (content as unknown as EnrichmentType) : null;
}

export function asEnrichmentPolicy(content: JsonValue): EnrichmentPolicy | null {
  if (!isObject(content) || !hasOnly(content, ['type', 'rules'])) return null;
  const { type, rules } = content;
  return typeof type === 'string' && Array.isArray(rules) && rules.every(isRule) ? (content as unknown as EnrichmentPolicy) : null;
}

const isRule = (rule: JsonValue) =>
  isObject(rule) &&
  hasOnly(rule, RuleFields) &&
  isTextList(rule.sources) &&
  isTextList(rule.kinds, InstrumentKinds) &&
  isOneOf(rule.approval, Object.keys(ApprovalModes)) &&
  (rule.closeApproval === undefined || isOneOf(rule.closeApproval, Object.keys(ApprovalModes)));

const isOneOf = (value: JsonValue | undefined, allowed: string[]) => typeof value === 'string' && allowed.includes(value);

export const describeSources = (rule: EnrichmentRule) => rule.sources.join(', ') || 'Todas as fontes';

export const parseList = (text: string) => text.split(',').map((item) => item.trim()).filter(Boolean);

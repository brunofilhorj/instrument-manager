import type { JsonValue } from '../curation/types';
import { formatDate } from '../format';
import type { Alias, FieldProvenance, InstrumentStatus } from './types';

export const StatusLabels: Record<InstrumentStatus, string> = {
  Active: 'Ativo',
  Suspended: 'Suspenso',
  Delisted: 'Deslistado',
  Pending: 'Pendente',
};

/** Prefixos do modelo canônico, na ordem em que aparecem. Prefixo novo aparece depois, pelo próprio nome. */
const GroupLabels: Record<string, string> = {
  '': 'Geral',
  equity: 'Renda variável',
  fixedIncome: 'Renda fixa',
  fund: 'Fundo',
  issuer: 'Emissor',
  identifiers: 'Identificadores',
};

export interface FieldGroup {
  label: string;
  fields: FieldProvenance[];
}

const prefixOf = (path: string) => (path.includes('.') ? path.slice(0, path.indexOf('.')) : '');

export function groupFields(fields: readonly FieldProvenance[]): FieldGroup[] {
  const known = Object.keys(GroupLabels);
  const found = [...new Set(fields.map(({ path }) => prefixOf(path)))];
  return [...known.filter((prefix) => found.includes(prefix)), ...found.filter((prefix) => !known.includes(prefix))].map(
    (prefix) => ({
      label: GroupLabels[prefix] ?? prefix,
      fields: fields.filter(({ path }) => prefixOf(path) === prefix),
    }),
  );
}

export const currentValue = (field: FieldProvenance) => field.history.find(({ validTo }) => validTo === null);

const IsoDate = /^\d{4}-\d{2}-\d{2}$/;
const Numbers = new Intl.NumberFormat('pt-BR', { maximumFractionDigits: 15 });

/** O valor para leitura. Objeto simples vira "chave: valor"; o que tem outro nível fica em JSON. */
export function displayValue(value: JsonValue): string {
  if (value === null) return '—';
  if (typeof value === 'boolean') return value ? 'Sim' : 'Não';
  if (typeof value === 'number') return Numbers.format(value);
  if (typeof value === 'string') return IsoDate.test(value) ? formatDate(value) : value;
  const entries = Array.isArray(value) ? [] : Object.entries(value);
  return entries.length > 0 && entries.every(([, item]) => typeof item !== 'object' || item === null)
    ? entries.map(([key, item]) => `${key}: ${displayValue(item)}`).join(' · ')
    : JSON.stringify(value);
}

const CodeOrder = ['TICKER', 'CETIP_CODE', 'SELIC_CODE', 'ISIN'];

/** O código por que se reconhece o instrumento. O resto fica no detalhe. */
export function mainCode(aliases: readonly Alias[]): string | null {
  for (const type of CodeOrder) {
    const alias = aliases.find(({ idType }) => idType === type);
    if (alias) return alias.idValue;
  }
  return aliases[0]?.idValue ?? null;
}

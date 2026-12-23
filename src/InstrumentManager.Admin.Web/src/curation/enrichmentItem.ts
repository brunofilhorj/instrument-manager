import { formatValue } from './claimValue';
import type { DisputedClaim, Issue, JsonValue } from './types';

/** What an approval claim holds: the item as the source sent it, not only its content. */
export interface EnrichmentItem {
  operation: string;
  instrumentIds: string[];
  payload: JsonValue;
}

export interface Change {
  path: string;
  before: JsonValue | undefined;
  after: JsonValue | undefined;
}

/** The claims of an approval are the waiting item, first, and the one in effect, when there is one. */
export const waitingItem = (issue: Issue) => itemOf(issue.claims[0]);
export const itemInEffect = (issue: Issue) => itemOf(issue.claims[1]);

function itemOf(claim: DisputedClaim | undefined): EnrichmentItem | null {
  if (!claim || !isObject(claim.value)) return null;
  const { operation, instrumentIds, payload } = claim.value;
  return typeof operation === 'string' && Array.isArray(instrumentIds) && payload !== undefined
    ? { operation, instrumentIds: instrumentIds.map(formatValue), payload }
    : null;
}

/** Fields that change from one item to the other. Without a previous item, every field is new. */
export function changesBetween(before: EnrichmentItem | null, after: EnrichmentItem): Change[] {
  const old = before ? fieldsOf(before) : new Map<string, JsonValue>();
  // A withdrawal has no content of its own to compare: everything in effect goes away.
  const current = after.operation === 'Close' ? new Map<string, JsonValue>() : fieldsOf(after);
  return [...new Set([...old.keys(), ...current.keys()])]
    .filter((path) => !old.has(path) || !current.has(path) || !same(old.get(path)!, current.get(path)!))
    .map((path) => ({ path, before: old.get(path), after: current.get(path) }));
}

/** One line for the queue. */
export function describeChange(issue: Issue): string {
  const after = waitingItem(issue);
  if (!after) return '';
  if (after.operation === 'Close') return 'Encerramento';
  const before = itemInEffect(issue);
  if (!before) return 'Conteúdo novo';
  const paths = changesBetween(before, after).map(({ path }) => path);
  if (paths.length === 0) return 'Sem diferença para o atual';
  return `Muda ${paths.slice(0, 3).join(', ')}${paths.length > 3 ? ` e mais ${paths.length - 3}` : ''}`;
}

const InstrumentsPath = 'instrumentos';

function fieldsOf(item: EnrichmentItem): Map<string, JsonValue> {
  const fields = new Map<string, JsonValue>([[InstrumentsPath, item.instrumentIds.toSorted().join(', ') || '—']]);
  flatten(item.payload, '', fields);
  return fields;
}

// A list is compared as a whole: by position, one item inserted at the top would change all the others.
function flatten(value: JsonValue, path: string, fields: Map<string, JsonValue>) {
  if (!isObject(value) || Object.keys(value).length === 0) {
    fields.set(path || 'conteúdo', value);
    return;
  }

  for (const [key, child] of Object.entries(value)) flatten(child, path ? `${path}.${key}` : key, fields);
}

function same(left: JsonValue, right: JsonValue): boolean {
  if (Array.isArray(left) && Array.isArray(right))
    return left.length === right.length && left.every((item, index) => same(item, right[index]!));
  if (isObject(left) && isObject(right)) {
    const keys = Object.keys(left);
    return keys.length === Object.keys(right).length && keys.every((key) => key in right && same(left[key]!, right[key]!));
  }
  return left === right;
}

const isObject = (value: JsonValue): value is { [key: string]: JsonValue } =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

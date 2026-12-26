import type { DisputedClaim, Issue, JsonValue } from './types';

/** One side of an identity conflict (`IdentityParty` of the contracts), as it was when the conflict happened. */
export interface IdentityParty {
  name: string | null;
  kind: string | null;
  market: string | null;
  segment: string | null;
  currentLineId: string | null;
  identifiers: { type: string; value: string }[];
}

export interface KnownInstrument {
  instrumentId: string;
  party: IdentityParty | null;
}

export interface Cell {
  value: string | null;
  /** How many other codes of the same type the instrument has. */
  others: number;
  /** Null when there is nothing to compare. */
  same: boolean | null;
}

export interface ComparisonRow {
  label: string;
  incoming: string | null;
  known: Cell[];
}

const LineId = 'B3_SECURITY_ID';

/** Labels of the identifier types, in the order they show. The ones not listed come after, by their own name. */
const IdentifierLabels: Record<string, string> = {
  TICKER: 'Ticker',
  ISIN: 'ISIN',
  [LineId]: 'securityID (B3)',
  CETIP_CODE: 'Código CETIP',
  SELIC_CODE: 'Código SELIC',
  VENDOR_ID: 'Id na fonte',
};

export const identifierLabel = (type: string) => IdentifierLabels[type] ?? type;

export const incomingParty = (issue: Issue) => partyOf(issue.incoming ?? null);

export const knownInstruments = (issue: Issue): KnownInstrument[] =>
  issue.claims.map((claim: DisputedClaim) => ({ instrumentId: claim.claimId, party: partyOf(claim.value) }));

/** What the source sent against each instrument. A row that nobody fills is left out. */
export function compareParties(incoming: IdentityParty, known: IdentityParty[]): ComparisonRow[] {
  const fields = ([
    ['Nome', 'name'],
    ['Classe', 'kind'],
    ['Mercado', 'market'],
    ['Segmento', 'segment'],
  ] as const).map(([label, field]) => ({
    label,
    incoming: incoming[field],
    known: known.map((party) => ({
      value: party[field],
      others: 0,
      same: incoming[field] === null || party[field] === null ? null : equal(incoming[field], party[field]),
    })),
  }));
  const present = new Set([incoming, ...known].flatMap((party) => party.identifiers.map(({ type }) => type)));
  const order = Object.keys(IdentifierLabels);
  const types = [...order.filter((type) => present.has(type)), ...[...present].filter((type) => !order.includes(type)).toSorted()];
  return [...fields, ...types.map((type) => identifierRow(type, incoming, known))].filter(
    (row) => row.incoming !== null || row.known.some((cell) => cell.value !== null),
  );
}

/** Codes the instrument does not have yet: the ones it receives if the curator chooses it. */
export const newCodes = (incoming: IdentityParty, known: IdentityParty) =>
  incoming.identifiers.filter(({ type, value }) => !codesOf(known, type).includes(value));

function identifierRow(type: string, incoming: IdentityParty, known: IdentityParty[]): ComparisonRow {
  const sent = codesOf(incoming, type);
  return {
    label: identifierLabel(type),
    incoming: sent.length > 0 ? sent.join(', ') : null,
    known: known.map((party) => {
      const codes = codesOf(party, type);
      const match = codes.find((code) => sent.includes(code));
      const current = type === LineId ? codes.find((code) => code === party.currentLineId) : undefined;
      return {
        // The code in common says more than the current one; without it, the current line, and then the most recent.
        value: match ?? current ?? codes[0] ?? null,
        others: Math.max(codes.length - 1, 0),
        same: sent.length === 0 ? null : match !== undefined,
      };
    }),
  };
}

const codesOf = (party: IdentityParty, wanted: string) =>
  party.identifiers.filter(({ type }) => type === wanted).map(({ value }) => value);

// The matcher ignores the case of market and segment too.
const equal = (left: string, right: string) => left.toLowerCase() === right.toLowerCase();

export function partyOf(value: JsonValue): IdentityParty | null {
  if (typeof value !== 'object' || value === null || Array.isArray(value) || !Array.isArray(value.identifiers)) return null;
  const text = (field: string) => (typeof value[field] === 'string' ? value[field] : null);
  return {
    name: text('name'),
    kind: text('kind'),
    market: text('market'),
    segment: text('segment'),
    currentLineId: text('currentLineId'),
    identifiers: value.identifiers.flatMap((item) =>
      typeof item === 'object' && item !== null && !Array.isArray(item) && typeof item.type === 'string' && typeof item.value === 'string'
        ? [{ type: item.type, value: item.value }]
        : [],
    ),
  };
}

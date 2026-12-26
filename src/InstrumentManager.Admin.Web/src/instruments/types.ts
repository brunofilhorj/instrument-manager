import type { JsonValue } from '../curation/types';

export type InstrumentStatus = 'Active' | 'Suspended' | 'Delisted' | 'Pending';

export interface Alias {
  idType: string;
  idValue: string;
  sourceSystem: string;
}

/** Item de `GET /instruments` da Query API. */
export interface InstrumentSummary {
  instrumentId: string;
  name: string | null;
  kind: string;
  status: InstrumentStatus;
  version: number;
  aliases: Alias[];
  issuerCnpj: string | null;
  issuerName: string | null;
  indexer: string | null;
  maturityDate: string | null;
}

export interface InstrumentPage {
  items: InstrumentSummary[];
  nextCursor: string | null;
}

export interface InstrumentFilter {
  q: string;
  kind: string;
  status: string;
}

export interface Enrichment {
  sourceId: string;
  itemKey: string;
  observedAt: string;
  version: number;
  schemaVersion: number;
  payload: JsonValue;
}

/** `GET /instruments/{id}?include=*` da Query API. Os campos saem da proveniência, que os traz com a origem. */
export interface Instrument {
  instrumentId: string;
  kind: string;
  status: InstrumentStatus;
  version: number;
  isPending: boolean;
  heldFields: string[];
  enrichments?: Record<string, Enrichment[]>;
}

export interface ResolvedValue {
  value: JsonValue;
  winningClaimId: string;
  validFrom: string;
  /** Nulo no valor vigente. */
  validTo: string | null;
  recordedAt: string;
}

export interface Claim {
  claimId: string;
  value: JsonValue;
  sourceId: string;
  mode: 'Active' | 'Shadow';
  observedAt: string;
  recordedAt: string;
  validFrom: string | null;
  validTo: string | null;
  confidence: number;
  revoked: boolean;
  batchId: string | null;
}

export interface FieldProvenance {
  path: string;
  /** Do mais recente para o mais antigo; o vigente vem primeiro. */
  history: ResolvedValue[];
  claims: Claim[];
  /** Total de claims; `claims` traz os mais recentes e os que venceram. */
  claimCount: number;
}

export interface AliasPeriod extends Alias {
  validFrom: string | null;
  validTo: string | null;
}

export interface RelatedInstrument {
  instrumentId: string;
  name: string;
  status: InstrumentStatus;
  segment: string | null;
  market: string | null;
  tickers: string[];
}

/** `GET /instruments/{id}/provenance` do Master. */
export interface Provenance {
  instrumentId: string;
  name: string;
  segment: string | null;
  market: string | null;
  security: {
    securityId: string;
    isin: string | null;
    shareClass: string | null;
    otherInstruments: RelatedInstrument[];
  } | null;
  aliases: AliasPeriod[];
  currentLines: { sourceSystem: string; lineId: string; reportedOn: string | null; tradingStart: string | null }[];
  fields: FieldProvenance[];
}

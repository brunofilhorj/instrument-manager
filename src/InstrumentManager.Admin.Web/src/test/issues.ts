import type { EnrichmentItem } from '../curation/enrichmentItem';
import type { Issue, IssueDetail, JsonValue } from '../curation/types';

export function issue(overrides: Partial<Issue> = {}): Issue {
  return {
    issueId: 'issue-1',
    instrumentId: '01a29000-0000-7000-8000-000000000001',
    path: 'fixedIncome.indexPercent',
    category: 'Field',
    status: 'Open',
    criticality: 'Critical',
    instrumentKind: 'CDB',
    instrumentName: 'CDB900TESTE1',
    reason: 'divergência',
    claims: [
      { claimId: 'claim-110', sourceId: 'inoa', value: 110 },
      { claimId: 'claim-112', sourceId: 'outro', value: 112 },
    ],
    assignee: null,
    openedAt: '2026-12-12T15:00:00+00:00',
    updatedAt: '2026-12-12T15:00:00+00:00',
    decidedBy: null,
    decision: null,
    winningClaimId: null,
    decisionValue: null,
    validTo: null,
    targetInstrumentId: null,
    slaStage: null,
    ...overrides,
  };
}

/** Issue that the signed-in curator already took, so that the page lets them decide. */
export const Mine: Partial<Issue> = { status: 'Assigned', assignee: 'curator' };

/** One side of an identity conflict, as the event carries it. */
export const party = (overrides: { [key: string]: JsonValue } = {}): JsonValue => ({
  name: 'PETROBRAS PN',
  kind: 'Equity',
  market: 'Cash',
  segment: 'EquityCash',
  currentLineId: null,
  identifiers: [],
  ...overrides,
});

export const detail = (overrides: Partial<Issue> = {}): IssueDetail => ({
  issue: issue(overrides),
  events: [{ issueEventId: 1, action: 'Opened', actor: 'system', recordedAt: '2026-12-12T15:00:00+00:00' }],
});

export const item = (payload: JsonValue, instrumentIds = ['instrument-1']): EnrichmentItem => ({
  operation: 'Upsert',
  instrumentIds,
  payload,
});

/** Enrichment item waiting for approval; `current` is the content in effect. */
export function approval(overrides: Partial<Issue>, payload: JsonValue, current?: JsonValue): Issue {
  const claim = (claimId: string, content: JsonValue) => ({
    claimId,
    sourceId: 'parceiro',
    value: item(content) as unknown as JsonValue,
  });
  return issue({
    category: 'EnrichmentApproval',
    path: 'analystNote',
    instrumentId: 'parceiro:analystNote:N-1',
    instrumentName: null,
    instrumentKind: 'Equity',
    reason: 'A política pede aprovação.',
    enrichmentItemId: 'item-1',
    claims: [claim('item-1', payload), ...(current === undefined ? [] : [claim('item-0', current)])],
    ...overrides,
  });
}

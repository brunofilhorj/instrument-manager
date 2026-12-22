import type { Issue, IssueDetail } from '../curation/types';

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

export const detail = (overrides: Partial<Issue> = {}): IssueDetail => ({
  issue: issue(overrides),
  events: [{ issueEventId: 1, action: 'Opened', actor: 'system', recordedAt: '2026-12-12T15:00:00+00:00' }],
});

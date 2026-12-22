export type IssueCategory = 'Field' | 'Identity' | 'SourceFreshness';
export type Criticality = 'Critical' | 'Normal' | 'Low';
export type IssueStatus = 'Open' | 'Assigned' | 'Resolved' | 'Dismissed';
export type SlaStage = 'Warning' | 'Owner' | 'Alert';

export type JsonValue = string | number | boolean | null | JsonValue[] | { [key: string]: JsonValue };

/** Em conflito de identidade, `claimId` é o instrumento candidato. */
export interface DisputedClaim {
  claimId: string;
  sourceId: string;
  value: JsonValue;
}

export interface Issue {
  issueId: string;
  instrumentId: string;
  path: string;
  category: IssueCategory;
  status: IssueStatus;
  criticality: Criticality | null;
  instrumentKind: string | null;
  /** Nome do instrumento; ausente em issue aberta antes do `dq.conflict-detected` v3. */
  instrumentName?: string | null;
  reason: string;
  claims: DisputedClaim[];
  assignee: string | null;
  openedAt: string;
  updatedAt: string;
  decidedBy: string | null;
  decision: string | null;
  winningClaimId: string | null;
  decisionValue: JsonValue;
  validTo: string | null;
  targetInstrumentId: string | null;
  slaStage: SlaStage | null;
}

export interface IssueEvent {
  issueEventId: number;
  action: string;
  actor: string;
  recordedAt: string;
}

export interface IssueDetail {
  issue: Issue;
  events: IssueEvent[];
}

export type IssueDecision =
  | { claimId: string; validTo?: string }
  | { value: JsonValue; validTo?: string }
  | { targetInstrumentId: string };

export const isPendingDecision = (issue: Issue) => issue.status === 'Open' || issue.status === 'Assigned';

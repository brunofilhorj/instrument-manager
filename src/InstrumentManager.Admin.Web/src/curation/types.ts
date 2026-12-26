export type IssueCategory = 'Field' | 'Identity' | 'SourceFreshness' | 'EnrichmentApproval' | 'PendingReference';
export type Criticality = 'Critical' | 'Normal' | 'Low';
export type IssueStatus = 'Open' | 'Assigned' | 'Resolved' | 'Dismissed';
export type SlaStage = 'Warning' | 'Owner' | 'Alert';

export type JsonValue = string | number | boolean | null | JsonValue[] | { [key: string]: JsonValue };

/** Em conflito de identidade, `claimId` é o instrumento candidato e `value` é o retrato dele (`IdentityParty`). */
export interface DisputedClaim {
  claimId: string;
  sourceId: string;
  value: JsonValue;
}

export interface Issue {
  issueId: string;
  /** Em aprovação e em referência pendente, é a chave do item (`fonte:tipo:chave`), e `path` é o tipo na aprovação. */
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
  /** Item de enriquecimento em aprovação. Muda quando a fonte manda outro conteúdo. */
  enrichmentItemId?: string | null;
  decisionReason?: string | null;
  /** Conflito de identidade em que a linha pode ser outro instrumento. */
  canCreateInstrument?: boolean;
  /** O que a fonte mandou, em conflito de identidade (`IdentityParty`). */
  incoming?: JsonValue;
  /** Linha em quarentena, em conflito de identidade. Muda quando outra linha conflita com o mesmo instrumento. */
  quarantineId?: string | null;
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
  | { targetInstrumentId: string; quarantineId?: string }
  | { decision: 'CreateInstrument'; quarantineId?: string }
  | ({ enrichmentItemId: string } & ApprovalChoice);

export interface ApprovalChoice {
  decision: 'Approve' | 'Decline';
  /** Obrigatório para recusar. */
  reason?: string;
}

export interface ApprovalSelection {
  issueId: string;
  enrichmentItemId: string;
}

export interface ApprovalResult {
  issueId: string;
  decided: boolean;
  code: string | null;
  message: string | null;
}

export const isPendingDecision = (issue: Issue) => issue.status === 'Open' || issue.status === 'Assigned';

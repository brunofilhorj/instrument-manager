import type { Criticality, Issue, IssueCategory, IssueStatus, SlaStage } from './types';

/** O caminho do campo, ou o nome do problema quando `path` não é um campo. */
export function titleOf(issue: Issue): string {
  if (issue.category === 'Identity') return 'Conflito de identidade';
  if (issue.category === 'SourceFreshness') return `Fonte ${issue.instrumentId} sem atividade`;
  return issue.path;
}

export const CategoryLabels: Record<IssueCategory, string> = {
  Field: 'Campo',
  Identity: 'Identidade',
  SourceFreshness: 'Fonte atrasada',
  EnrichmentApproval: 'Enriquecimento em aprovação',
  PendingReference: 'Instrumento não encontrado',
};

export const CriticalityLabels: Record<Criticality, string> = {
  Critical: 'Crítica',
  Normal: 'Normal',
  Low: 'Baixa',
};

export const StatusLabels: Record<IssueStatus, string> = {
  Open: 'Aberta',
  Assigned: 'Atribuída',
  Resolved: 'Resolvida',
  Dismissed: 'Descartada',
};

export const SlaStageLabels: Record<SlaStage, string> = {
  Warning: 'Aviso',
  Owner: 'Responsável',
  Alert: 'Alerta',
};

export const DecisionLabels: Record<string, string> = {
  ChooseClaim: 'Claim escolhido',
  InformValue: 'Valor informado',
  AssignInstrument: 'Instrumento escolhido',
  CreateInstrument: 'É outro instrumento',
  Dismiss: 'Descartada',
  Approve: 'Aprovado',
  Decline: 'Recusado',
  Cleared: 'Encerrada sem decisão',
};

export const ActionLabels: Record<string, string> = {
  Opened: 'Aberta',
  ConflictObserved: 'Conflito observado de novo',
  Assigned: 'Atribuída',
  Resolved: 'Resolvida',
  Dismissed: 'Descartada',
  Escalated: 'Escalada pelo SLA',
};

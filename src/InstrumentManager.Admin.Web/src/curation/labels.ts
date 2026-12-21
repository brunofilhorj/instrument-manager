import type { Criticality, IssueCategory, IssueStatus, SlaStage } from './types';

export const CategoryLabels: Record<IssueCategory, string> = {
  Field: 'Campo',
  Identity: 'Identidade',
  SourceFreshness: 'Fonte atrasada',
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
  Dismiss: 'Descartada',
};

export const ActionLabels: Record<string, string> = {
  Opened: 'Aberta',
  ConflictObserved: 'Conflito observado de novo',
  Assigned: 'Atribuída',
  Resolved: 'Resolvida',
  Dismissed: 'Descartada',
  Escalated: 'Escalada pelo SLA',
};

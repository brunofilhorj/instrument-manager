import type { RegistryItemKind, RegistryVersionStatus, SourceMode } from './types';

export const KindLabels: Record<RegistryItemKind, string> = {
  SourceProfile: 'Perfil de fonte',
  FieldPolicySet: 'Política de campo',
  CurationSla: 'SLA de curadoria',
  RetentionPolicy: 'Retenção',
  EnrichmentType: 'Tipo de enriquecimento',
  EnrichmentPolicy: 'Aprovação de enriquecimento',
};

export const VersionStatusLabels: Record<RegistryVersionStatus, string> = {
  Draft: 'Rascunho',
  PendingApproval: 'Aguardando aprovação',
  Approved: 'Aprovada, aguardando vigência',
  Active: 'Vigente',
  Superseded: 'Substituída',
  Rejected: 'Rejeitada',
};

export const ModeDescriptions: Record<SourceMode, string> = {
  Active: 'Active: concorre pelo valor',
  Shadow: 'Shadow: só é comparada',
  Off: 'Off: descartada',
};

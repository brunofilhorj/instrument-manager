import type { JsonValue } from '../curation/types';

export type RegistryItemKind =
  | 'SourceProfile'
  | 'FieldPolicySet'
  | 'CurationSla'
  | 'RetentionPolicy'
  | 'EnrichmentType'
  | 'EnrichmentPolicy';
export type RegistryVersionStatus = 'Draft' | 'PendingApproval' | 'Approved' | 'Active' | 'Superseded' | 'Rejected';
export type SourceMode = 'Active' | 'Shadow' | 'Off';

export interface RegistryItem {
  itemId: string;
  kind: RegistryItemKind;
  key: string;
  activeVersion: number | null;
}

export interface RegistryVersion {
  versionId: string;
  kind: RegistryItemKind;
  key: string;
  version: number;
  status: RegistryVersionStatus;
  content: JsonValue;
  author: string;
  reason: string;
  approver: string | null;
  reviewReason: string | null;
  effectiveFrom: string | null;
  createdAt: string;
}

/** Lista de classes vazia vale para todas; lista de prefixos vazia vale para o registro inteiro. */
export interface SourceTarget {
  kinds: string[];
  pathPrefixes: string[];
  mode: SourceMode;
  /** Preenchido, o alvo é de enriquecimento e não vale para o cadastro. */
  enrichmentTypes?: string[] | null;
}

export interface SourceProfile {
  sourceId: string;
  canCreateInstruments: boolean;
  targets: SourceTarget[];
  /** `TimeSpan` do .NET: `[d.]hh:mm:ss`. */
  freshnessSla?: string | null;
  /** Tipos de identificador que a fonte acrescenta a instrumento existente; ausente, vale `canCreateInstruments`. */
  aliasTypes?: string[] | null;
  pendingReferenceTtl?: string | null;
}

export interface ShadowDivergence {
  instrumentId: string;
  activeValue: JsonValue;
  shadowValue: JsonValue;
  outcome: string;
  detectedAt: string;
}

export interface ShadowReport {
  sourceId: string;
  divergenceCount: number;
  coveredPaths: string[];
  divergencesByPath: { path: string; divergenceCount: number; divergences: ShadowDivergence[] }[];
}

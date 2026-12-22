import type { Criticality, JsonValue } from '../curation/types';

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

export interface EnrichmentType {
  name: string;
  /** Versão do schema, que os itens citam; não é a versão do item no Registry. */
  version: number;
  payloadSchema: JsonValue;
  shape: 'State' | 'Series' | 'Links';
  destination: 'Facet' | 'Claims';
  criticality: Criticality;
  audiences: string[];
  /** Versão anterior ainda aceita. */
  previousSchema?: { version: number; payloadSchema: JsonValue } | null;
}

export type ApprovalMode = 'Automatic' | 'ManualOnException' | 'Manual';

/** Lista vazia de fontes ou de classes vale para todas. */
export interface EnrichmentRule {
  sources: string[];
  kinds: string[];
  approval: ApprovalMode;
  /** Ausente, vale `Automatic`. */
  closeApproval?: ApprovalMode;
}

export interface EnrichmentPolicy {
  type: string;
  rules: EnrichmentRule[];
}

export type RegistryContent = SourceProfile | EnrichmentType | EnrichmentPolicy;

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

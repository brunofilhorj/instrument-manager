/** Origens do diário, na ordem do filtro. */
export const OriginLabels: Record<string, string> = {
  registry: 'Registry',
  'im.admin.v1': 'Configuração publicada',
  'im.ingest.v1': 'Ingestão',
  'im.dq.v1': 'Qualidade',
  'im.instrument.events.v1': 'Instrumentos',
};

export const TypeLabels: Record<string, string> = {
  'registry.seeded': 'Carga inicial do Registry',
  'registry.proposed': 'Versão proposta',
  'registry.submitted': 'Versão enviada para aprovação',
  'registry.approved': 'Versão aprovada',
  'registry.rejected': 'Versão rejeitada',
  'registry.activated': 'Versão em vigor',
  'registry.superseded': 'Versão substituída',
  'source.registered': 'Perfil de fonte publicado',
  'policy.changed': 'Política publicada',
  'ingest.batch-normalized': 'Lote normalizado',
  'dq.conflict-detected': 'Conflito detectado',
  'dq.conflict-cleared': 'Conflito encerrado sozinho',
  'dq.resolved': 'Conflito decidido',
  'dq.shadow-divergence-detected': 'Divergência Shadow',
  'instrument.created': 'Instrumento criado',
  'instrument.updated': 'Instrumento atualizado',
  'instrument.status-changed': 'Status do instrumento',
};

export const SkipReasonLabels: Record<string, string> = {
  ScopeOff: 'fora do escopo (perfil da fonte em Off)',
  MapperOutOfScope: 'classe que o mapeador não cobre',
  Unmapped: 'falha de mapeamento',
  Quarantined: 'identidade em quarentena',
  UnregisteredType: 'tipo de enriquecimento não registrado',
  PendingReference: 'instrumento ainda não cadastrado',
  SupersededLine: 'linha antiga do instrumento (só os códigos foram guardados)',
};

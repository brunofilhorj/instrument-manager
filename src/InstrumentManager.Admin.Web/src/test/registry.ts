import type { RegistryItem, RegistryVersion, SourceProfile } from '../registry/types';

export const nelogica: SourceProfile = {
  sourceId: 'nelogica',
  canCreateInstruments: false,
  targets: [{ kinds: ['Equity', 'FII'], pathPrefixes: [], mode: 'Shadow' }],
  freshnessSla: null,
};

export const nelogicaItem: RegistryItem = {
  itemId: 'item-nelogica',
  kind: 'SourceProfile',
  key: 'nelogica',
  activeVersion: 1,
};

export function version(overrides: Partial<RegistryVersion> = {}): RegistryVersion {
  return {
    versionId: 'version-1',
    kind: 'SourceProfile',
    key: 'nelogica',
    version: 1,
    status: 'Active',
    // A carga inicial grava também os derivados do alvo.
    content: {
      ...nelogica,
      targets: nelogica.targets.map((target) => ({ ...target, coversAllKinds: false, coversAllPaths: true })),
    } as unknown as RegistryVersion['content'],
    author: 'defaults',
    reason: 'Carga inicial.',
    approver: null,
    reviewReason: null,
    effectiveFrom: null,
    createdAt: '2026-12-12T15:00:00+00:00',
    ...overrides,
  };
}

/** Versão 2 pendente, proposta por `admin`, com a Nelogica em Active. */
export const proposal = (overrides: Partial<RegistryVersion> = {}): RegistryVersion =>
  version({
    versionId: 'version-2',
    version: 2,
    status: 'PendingApproval',
    content: { ...nelogica, targets: [{ kinds: ['Equity'], pathPrefixes: ['issuer.cnpj'], mode: 'Active' }] } as unknown as RegistryVersion['content'],
    author: 'admin',
    reason: 'CNPJ comparado por um mês.',
    ...overrides,
  });

import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useApi } from '../api/ApiProvider';
import type { HttpClient } from '../api/http';
import type { RegistryItem, RegistryItemKind, RegistryVersion, ShadowReport, SourceProfile } from './types';

const RegistryKey = 'registry';

export function useSources() {
  const { admin } = useApi();
  return useQuery({
    queryKey: [RegistryKey, 'items'],
    queryFn: () => admin.get<RegistryItem[]>('/registry/items'),
    select: (items) => items.filter((item) => item.kind === 'SourceProfile'),
  });
}

/** Versões do perfil da fonte, da mais antiga para a mais nova. */
export function useSourceVersions(sourceId: string) {
  const { admin } = useApi();
  return useQuery({
    queryKey: [RegistryKey, 'versions', sourceId],
    queryFn: () => listVersions(admin, 'SourceProfile', sourceId),
  });
}

export interface PendingApproval {
  proposed: RegistryVersion;
  active: RegistryVersion | null;
  /** Já aprovadas, à espera da vigência. */
  scheduled: RegistryVersion[];
}

/** A API não lista pendências; elas saem das versões de cada item. O Registry tem poucos itens. */
export function usePendingApprovals() {
  const { admin } = useApi();
  return useQuery({
    queryKey: [RegistryKey, 'pending'],
    queryFn: async () => {
      const items = await admin.get<RegistryItem[]>('/registry/items');
      const byItem = await Promise.all(items.map((item) => listVersions(admin, item.kind, item.key)));
      return byItem.flatMap(pendingOf);
    },
  });
}

function pendingOf(versions: RegistryVersion[]): PendingApproval[] {
  const active = versions.find((version) => version.status === 'Active') ?? null;
  const scheduled = versions.filter((version) => version.status === 'Approved');
  return versions
    .filter((version) => version.status === 'PendingApproval')
    .map((proposed) => ({ proposed, active, scheduled }));
}

const listVersions = (admin: HttpClient, kind: RegistryItemKind, key: string) =>
  admin.get<RegistryVersion[]>(`/registry/items/${kind}/${encodeURIComponent(key)}/versions`);

export type RegistryCommand =
  | { type: 'propose'; content: SourceProfile; reason: string; effectiveFrom: string | null }
  | { type: 'submit'; versionId: string }
  | { type: 'approve' | 'reject'; versionId: string; reason: string };

/** Propor grava o rascunho e já o envia. Se o envio falhar, o rascunho fica no histórico para enviar de novo. */
export function useRegistryCommand() {
  const { admin } = useApi();
  const queries = useQueryClient();
  const submit = (versionId: string) => admin.post<RegistryVersion>(`/registry/versions/${versionId}/submit`);
  return useMutation({
    mutationFn: async (command: RegistryCommand) => {
      switch (command.type) {
        case 'propose': {
          const { content, reason, effectiveFrom } = command;
          const url = `/registry/items/SourceProfile/${encodeURIComponent(content.sourceId)}/versions`;
          const draft = await admin.post<RegistryVersion>(url, { content, reason, effectiveFrom });
          return submit(draft.versionId).catch((error: Error) => {
            throw new Error(`A versão ${draft.version} ficou em rascunho, porque o envio falhou: ${error.message}`);
          });
        }
        case 'submit':
          return submit(command.versionId);
        default:
          return admin.post<RegistryVersion>(`/registry/versions/${command.versionId}/${command.type}`, {
            reason: command.reason || null,
          });
      }
    },
    // Também na falha: um 409 indica que outra pessoa mudou a versão antes.
    onSettled: () => queries.invalidateQueries({ queryKey: [RegistryKey] }),
  });
}

export function useShadowReport(sourceId: string) {
  const { quality } = useApi();
  return useQuery({
    queryKey: ['shadow', sourceId],
    queryFn: () => quality.get<ShadowReport>(`/shadow/sources/${encodeURIComponent(sourceId)}`),
  });
}

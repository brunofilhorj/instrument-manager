import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useApi } from '../api/ApiProvider';
import type { Issue, IssueDecision, IssueDetail } from './types';

export interface IssueApiFilter {
  category?: string;
  criticality?: string;
  status?: string;
}

const IssuesKey = 'issues';

export function useIssues(filter: IssueApiFilter) {
  const { quality } = useApi();
  return useQuery({
    queryKey: [IssuesKey, 'list', filter],
    queryFn: () => quality.get<Issue[]>('/issues', { ...filter }),
  });
}

export function useIssue(issueId: string) {
  const { quality } = useApi();
  return useQuery({
    queryKey: [IssuesKey, 'detail', issueId],
    queryFn: () => quality.get<IssueDetail>(`/issues/${encodeURIComponent(issueId)}`),
  });
}

export type IssueCommand =
  | { type: 'assign'; assignee: string }
  | { type: 'decide'; decision: IssueDecision }
  | { type: 'dismiss' };

/** Atribuir, decidir ou descartar. A API devolve o detalhe novo, que já entra no cache. */
export function useIssueCommand(issueId: string) {
  const { quality } = useApi();
  const queries = useQueryClient();
  return useMutation({
    mutationFn: (command: IssueCommand) => {
      const url = `/issues/${encodeURIComponent(issueId)}/${command.type}`;
      if (command.type === 'assign') return quality.post<IssueDetail>(url, { assignee: command.assignee });
      if (command.type === 'decide') return quality.post<IssueDetail>(url, command.decision);
      return quality.post<IssueDetail>(url);
    },
    onSuccess: (detail) => {
      queries.setQueryData([IssuesKey, 'detail', issueId], detail);
      return queries.invalidateQueries({ queryKey: [IssuesKey, 'list'] });
    },
    // 409: outra pessoa decidiu antes. A tela passa a mostrar o estado atual.
    onError: () => queries.invalidateQueries({ queryKey: [IssuesKey] }),
  });
}

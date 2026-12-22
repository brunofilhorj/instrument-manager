import { useState } from 'react';
import { ReasonField, reasonOf } from './ApprovalForm';
import { useApprovalBatch } from './queries';
import type { ApprovalSelection, Issue } from './types';

/** `MaxSelection` of the Quality API. */
export const MaxSelection = 100;

interface ApprovalBatchProps {
  /** Item id seen by the curator, by issue. */
  selected: ReadonlyMap<string, string>;
  issues: readonly Issue[];
  onDecided(): void;
}

/** One decision for the items selected in the queue. Each has its own result: one that changed does not stop the others. */
export function ApprovalBatch({ selected, issues, onDecided }: ApprovalBatchProps) {
  const [reason, setReason] = useState('');
  const [failures, setFailures] = useState<{ issueId: string; name: string; message: string }[]>([]);
  const command = useApprovalBatch();
  const items: ApprovalSelection[] = [...selected].map(([issueId, enrichmentItemId]) => ({ issueId, enrichmentItemId }));

  const decide = (decision: 'Approve' | 'Decline') => {
    // The items decided leave the queue, so the names come from what is on the screen now.
    const names = new Map(issues.map((issue) => [issue.issueId, issue.instrumentId]));
    setFailures([]);
    command.mutate(
      { decision, items, ...reasonOf(reason) },
      {
        onSuccess: (results) => {
          setFailures(
            results
              .filter((result) => !result.decided)
              .map(({ issueId, message }) => ({ issueId, name: names.get(issueId) ?? issueId, message: message ?? '' })),
          );
          setReason('');
          onDecided();
        },
      },
    );
  };

  const decided = command.data?.filter((result) => result.decided).length ?? 0;
  if (items.length === 0 && !command.data) return null;
  return (
    <div className="panel decision" role="group" aria-label="Decisão em lote">
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {items.length === 0 && command.data && (
        <p role="status" className="success">{decided === 1 ? '1 item decidido.' : `${decided} itens decididos.`}</p>
      )}
      {items.length === 0 && failures.length > 0 && (
        <div role="alert" className="error">
          <p>Estes não foram decididos:</p>
          <ul>
            {failures.map((failure) => <li key={failure.issueId}>{failure.name}: {failure.message}</li>)}
          </ul>
        </div>
      )}
      {items.length > 0 && (
        <>
          <p>{items.length === 1 ? '1 item selecionado' : `${items.length} itens selecionados`}</p>
          {items.length > MaxSelection && <p className="error">Selecione no máximo {MaxSelection} itens por vez.</p>}
          <ReasonField value={reason} onChange={setReason} />
          <div className="actions">
            <button
              type="button"
              className="primary"
              disabled={command.isPending || items.length > MaxSelection}
              onClick={() => decide('Approve')}
            >
              Aprovar selecionados
            </button>
            <button
              type="button"
              className="danger"
              disabled={command.isPending || items.length > MaxSelection || !reason.trim()}
              onClick={() => decide('Decline')}
            >
              Recusar selecionados
            </button>
          </div>
        </>
      )}
    </div>
  );
}

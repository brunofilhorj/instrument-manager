import { useState } from 'react';
import { formatValue } from './claimValue';
import { changesBetween, itemInEffect, waitingItem } from './enrichmentItem';
import type { Issue, IssueDecision, JsonValue } from './types';

interface ApprovalFormProps {
  issue: Issue;
  busy: boolean;
  onDecide(decision: IssueDecision): void;
}

/** Approve or decline the item on the screen. The item id goes along, so that the API refuses a replaced one. */
export function ApprovalForm({ issue, busy, onDecide }: ApprovalFormProps) {
  const [reason, setReason] = useState('');
  const enrichmentItemId = issue.enrichmentItemId ?? '';
  return (
    <>
      <ItemChanges issue={issue} />
      <div className="panel decision">
        <ReasonField value={reason} onChange={setReason} />
        <div className="actions">
          <button
            type="button"
            className="primary"
            disabled={busy}
            onClick={() => onDecide({ decision: 'Approve', enrichmentItemId, ...reasonOf(reason) })}
          >
            Aprovar
          </button>
          <button
            type="button"
            className="danger"
            disabled={busy || !reason.trim()}
            onClick={() => onDecide({ decision: 'Decline', enrichmentItemId, ...reasonOf(reason) })}
          >
            Recusar
          </button>
        </div>
      </div>
    </>
  );
}

export function ReasonField({ value, onChange }: { value: string; onChange(value: string): void }) {
  return (
    <label className="field">
      Motivo (obrigatório para recusar)
      <textarea rows={2} value={value} onChange={(event) => onChange(event.target.value)} />
    </label>
  );
}

export const reasonOf = (raw: string) => (raw.trim() ? { reason: raw.trim() } : {});

/** The waiting item against the one in effect. */
export function ItemChanges({ issue }: { issue: Issue }) {
  const after = waitingItem(issue);
  if (!after) return null;
  const before = itemInEffect(issue);
  const changes = changesBetween(before, after);
  const closing = after.operation === 'Close';
  return (
    <section className="card bar-orange stack" aria-labelledby="changes-title">
      <h2 id="changes-title">{closing ? 'Encerramento pedido pela fonte' : before ? 'O que muda' : 'Conteúdo novo'}</h2>
      {changes.length === 0 && <p>{closing ? 'Não há conteúdo em vigor.' : 'Sem diferença para o conteúdo em vigor.'}</p>}
      {changes.length > 0 && (
        <div className="table-scroll">
          <table>
            <thead>
              <tr>
                <th>Campo</th>
                {before && <th>Em vigor</th>}
                <th>{closing ? 'Depois' : 'Proposto'}</th>
              </tr>
            </thead>
            <tbody>
              {changes.map((change) => (
                <tr key={change.path}>
                  <td className="mono">{change.path}</td>
                  {before && <td>{show(change.before)}</td>}
                  <td><strong>{show(change.after)}</strong></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <details>
        <summary>Conteúdo completo</summary>
        <pre className="json">{JSON.stringify(after.payload, null, 2)}</pre>
      </details>
    </section>
  );
}

const show = (value: JsonValue | undefined) => (value === undefined ? '—' : formatValue(value));

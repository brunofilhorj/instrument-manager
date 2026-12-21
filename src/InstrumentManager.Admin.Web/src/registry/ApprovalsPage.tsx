import { useState } from 'react';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole, type Session } from '../auth/session';
import { formatDateTime } from '../format';
import { ContentView } from './ContentView';
import { KindLabels } from './labels';
import { usePendingApprovals, useRegistryCommand, type PendingApproval } from './queries';
import { ScheduledNotice } from './ScheduledNotice';
import type { RegistryVersion } from './types';

type Review = (outcome: 'approve' | 'reject', reason: string) => void;

export function ApprovalsPage() {
  const { data, error, isPending } = usePendingApprovals();
  const command = useRegistryCommand();
  return (
    <section>
      <h1>Aprovações pendentes</h1>
      {error && <p role="alert" className="error">{error.message}</p>}
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {command.data && <p role="status">{describeReview(command.data)}</p>}
      {isPending && <p>Carregando…</p>}
      {data?.length === 0 && <p>Nenhuma mudança aguardando aprovação.</p>}
      {data?.map((pending) => (
        <PendingCard
          key={pending.proposed.versionId}
          pending={pending}
          busy={command.isPending}
          onReview={(outcome, reason) =>
            command.mutate({ type: outcome, versionId: pending.proposed.versionId, reason })
          }
        />
      ))}
    </section>
  );
}

function describeReview(version: RegistryVersion): string {
  const name = `Versão ${version.version} de ${version.key}`;
  if (version.status === 'Rejected') return `${name} rejeitada.`;
  if (version.status === 'Approved' && version.effectiveFrom)
    return `${name} aprovada. Passa a valer em ${formatDateTime(version.effectiveFrom)}.`;
  return `${name} aprovada e vigente no Registry.`;
}

function PendingCard({ pending, busy, onReview }: { pending: PendingApproval; busy: boolean; onReview: Review }) {
  const session = useSession();
  const { proposed, active, scheduled } = pending;
  const title = `${KindLabels[proposed.kind]}: ${proposed.key}, versão ${proposed.version}`;
  return (
    <article className="card" aria-label={title}>
      <h2>{title}</h2>
      <p>
        {proposed.reason}
        <small> {proposed.author} · {formatDateTime(proposed.createdAt)}</small>
      </p>
      {proposed.effectiveFrom && <p>Vigência a partir de {formatDateTime(proposed.effectiveFrom)}.</p>}
      <ScheduledNotice versions={scheduled} />
      <div className="comparison">
        <section aria-label="Vigente">
          <h3>{active ? `Vigente (versão ${active.version})` : 'Nenhuma versão vigente'}</h3>
          {active && <ContentView version={active} />}
        </section>
        <section aria-label="Proposta">
          <h3>Proposta</h3>
          <ContentView version={proposed} />
        </section>
      </div>
      {isAuthor(session, proposed) ? (
        <p>Você propôs esta mudança. Outra pessoa precisa revisar.</p>
      ) : (
        hasAnyRole(session, ['approver']) && <ReviewForm busy={busy} onReview={onReview} />
      )}
    </article>
  );
}

/** Mesma comparação do `RegistryWorkflow`: sem diferença de caixa ou espaços. A API recusa de qualquer forma. */
const isAuthor = (session: Session, version: RegistryVersion) =>
  version.author.trim().toLowerCase() === session.subject.trim().toLowerCase();

function ReviewForm({ busy, onReview }: { busy: boolean; onReview: Review }) {
  const [reason, setReason] = useState('');
  const given = reason.trim();
  return (
    <div className="decision">
      <label>
        Motivo (obrigatório para rejeitar)
        <textarea rows={2} cols={50} value={reason} onChange={(event) => setReason(event.target.value)} />
      </label>
      <div className="actions">
        <button type="button" className="primary" disabled={busy} onClick={() => onReview('approve', given)}>Aprovar</button>
        <button type="button" className="danger" disabled={busy || !given} onClick={() => onReview('reject', given)}>
          Rejeitar
        </button>
      </div>
    </div>
  );
}

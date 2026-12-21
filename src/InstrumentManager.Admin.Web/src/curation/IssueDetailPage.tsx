import type { ReactNode } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { formatDate, formatDateTime } from '../format';
import { formatValue } from './claimValue';
import { DecisionForm } from './DecisionForm';
import { DismissButton } from './DismissButton';
import { ActionLabels, CategoryLabels, CriticalityLabels, DecisionLabels, SlaStageLabels, StatusLabels } from './labels';
import { useIssue, useIssueCommand } from './queries';
import { isPendingDecision, type Issue, type IssueEvent } from './types';

export function IssueDetailPage() {
  const { issueId = '' } = useParams();
  // Outra issue é outra decisão: a chave descarta o que estava no formulário.
  return <IssueDetailView key={issueId} issueId={issueId} />;
}

function IssueDetailView({ issueId }: { issueId: string }) {
  const session = useSession();
  const { data, error, isPending } = useIssue(issueId);
  const command = useIssueCommand(issueId);

  if (isPending) return <p>Carregando…</p>;
  if (!data) return <p role="alert" className="error">{error?.message}</p>;

  const { issue, events } = data;
  const open = isPendingDecision(issue);
  return (
    <section>
      <Link to="/issues">← Fila de curadoria</Link>
      <h1>{issue.path}</h1>
      <Summary issue={issue} />
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {open && issue.assignee !== session.subject && (
        <button
          type="button"
          disabled={command.isPending}
          onClick={() => command.mutate({ type: 'assign', assignee: session.subject })}
        >
          Atribuir a mim
        </button>
      )}
      {open && issue.category !== 'SourceFreshness' && issue.claims.length > 0 ? (
        <DecisionForm
          issue={issue}
          busy={command.isPending}
          onDecide={(decision) => command.mutate({ type: 'decide', decision })}
        />
      ) : (
        <Claims issue={issue} />
      )}
      {open ? (
        <DismissButton busy={command.isPending} onDismiss={() => command.mutate({ type: 'dismiss' })} />
      ) : (
        <Decision issue={issue} />
      )}
      <History events={events} />
    </section>
  );
}

function Summary({ issue }: { issue: Issue }) {
  return (
    <dl className="card summary">
      <Fact label="Situação">{StatusLabels[issue.status]}</Fact>
      <Fact label="Categoria">{CategoryLabels[issue.category]}</Fact>
      <Fact label="Criticidade">{issue.criticality ? CriticalityLabels[issue.criticality] : '—'}</Fact>
      <Fact label="Classe">{issue.instrumentKind ?? '—'}</Fact>
      <Fact label="SLA">{issue.slaStage ? SlaStageLabels[issue.slaStage] : 'Sem etapa'}</Fact>
      <Fact label="Responsável">{issue.assignee ?? '—'}</Fact>
      <Fact label="Aberta em">{formatDateTime(issue.openedAt)}</Fact>
      <Fact label="Motivo">{issue.reason}</Fact>
      <Fact label={issue.category === 'SourceFreshness' ? 'Fonte' : 'Instrumento'}>
        <span className="mono">{issue.instrumentId}</span>
      </Fact>
    </dl>
  );
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}

function Claims({ issue }: { issue: Issue }) {
  if (issue.claims.length === 0) return null;
  return (
    <div className="card">
      <h2>Claims em disputa</h2>
      <ul>
        {issue.claims.map((claim) => (
          <li key={claim.claimId}>
            <strong>{formatValue(claim.value)}</strong> ({claim.sourceId})
          </li>
        ))}
      </ul>
    </div>
  );
}

function Decision({ issue }: { issue: Issue }) {
  const chosen = issue.claims.find((claim) => claim.claimId === issue.winningClaimId);
  const value = chosen ? chosen.value : issue.decisionValue;
  return (
    <div className="card" role="status">
      <h2>Decisão</h2>
      <p>
        {DecisionLabels[issue.decision ?? ''] ?? issue.decision} por {issue.decidedBy}
        {value !== null && <>: <strong>{formatValue(value)}</strong></>}
        {chosen && ` (${chosen.sourceId})`}
        {issue.targetInstrumentId && <>: <span className="mono">{issue.targetInstrumentId}</span></>}
        {issue.validTo && `, válida até ${formatDate(issue.validTo)}`}
      </p>
    </div>
  );
}

function History({ events }: { events: IssueEvent[] }) {
  return (
    <div className="card">
      <h2>Histórico</h2>
      <ol className="history">
        {events.map((event) => (
          <li key={event.issueEventId}>
            {formatDateTime(event.recordedAt)} · {ActionLabels[event.action] ?? event.action} · {event.actor}
          </li>
        ))}
      </ol>
    </div>
  );
}

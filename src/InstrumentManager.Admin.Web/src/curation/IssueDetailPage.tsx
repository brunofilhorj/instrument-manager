import { useState, type ReactNode } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { formatDate, formatDateTime } from '../format';
import { PageHeader } from '../layout/PageHeader';
import { ApprovalForm, ItemChanges } from './ApprovalForm';
import { formatValue } from './claimValue';
import { DecisionForm } from './DecisionForm';
import { DismissButton } from './DismissButton';
import { IdentityComparison } from './IdentityComparison';
import { knownInstruments } from './identityParty';
import { waitingItem } from './enrichmentItem';
import {
  ActionLabels,
  CategoryLabels,
  CriticalityLabels,
  DecisionLabels,
  SlaStageLabels,
  StatusLabels,
  titleOf,
} from './labels';
import { useIssue, useIssueCommand } from './queries';
import { isPendingDecision, type Issue, type IssueCategory, type IssueDecision, type IssueEvent } from './types';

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
  if (!data)
    return (
      <p role="alert" className="error">
        {error?.message}
      </p>
    );

  const { issue, events } = data;
  const open = isPendingDecision(issue);
  // A API recusa a decisão de quem não é o responsável.
  const mine = open && issue.assignee === session.subject;
  return (
    <section className="page">
      <Link to="/issues" className="back">
        ← Fila de curadoria
      </Link>
      <PageHeader title={titleOf(issue)} subtitle={issue.reason} />
      {command.error && (
        <p role="alert" className="error">
          {command.error.message}
        </p>
      )}
      <div className="split">
        <div className="stack">
          {issue.category === 'Identity' && <IdentityComparison issue={issue} />}
          {issue.category === 'SourceFreshness' && <LateSource />}
          <Subject
            issue={issue}
            open={mine}
            busy={command.isPending}
            onDecide={(decision) => command.mutate({ type: 'decide', decision })}
            onDismiss={() =>
              command.mutate({ type: 'dismiss', ...(issue.quarantineId ? { quarantineId: issue.quarantineId } : {}) })
            }
          />
          {open && !mine && (
            <Takeover
              assignee={issue.assignee}
              busy={command.isPending}
              onTake={() => command.mutate({ type: 'assign', assignee: session.subject })}
            />
          )}
          {!open && <Decision issue={issue} />}
        </div>
        <div className="stack">
          <Summary issue={issue} />
          <History events={events} />
        </div>
      </div>
    </section>
  );
}

const DismissEffects: Partial<Record<IssueCategory, string>> = {
  PendingReference: 'Encerra a issue, e o item deixa de esperar o instrumento.',
  SourceFreshness: 'Encerra este alerta, mas não resolve a falta de atividade. Outro só abre se a fonte voltar a enviar e parar de novo.',
  Identity: 'Nada muda no cadastro. Se a fonte mandar a linha de novo, outra issue é aberta.',
};

/** O motivo, no topo da página, traz o último arquivo e o prazo. Aqui, o que isso quer dizer para quem cuida da fila. */
function LateSource() {
  return (
    <div className="card bar-orange stack">
      <h2>Entenda este alerta</h2>
      <p>
        <strong>A fonte parou de enviar arquivos.</strong> O alerta abre quando passa do prazo sem chegar nenhum. Pode ser
        uma falha no envio ou na integração, ou só um dia sem movimento, como um feriado.
      </p>
      <p>
        Nenhum valor está errado por causa disso: o cadastro continua com os últimos dados recebidos. Enquanto a fonte não
        voltar, instrumentos novos e mudanças dela não entram.
      </p>
      <p>
        Não há valor a decidir. Se a parada não era esperada, avise quem cuida da integração. Se era esperada, ou se a
        fonte já voltou a enviar, pode descartar.
      </p>
    </div>
  );
}

/** Só o responsável decide: quem abre a issue a assume primeiro, mesmo que esteja com outra pessoa. */
function Takeover({ assignee, busy, onTake }: { assignee: string | null; busy: boolean; onTake(): void }) {
  return (
    <div className="card confirm" role="group" aria-label="Responsável">
      <span>
        {assignee ? <>Esta issue está com <strong>{assignee}</strong>. Assuma-a para decidir.</> : 'Atribua a issue a você para decidir.'}
      </span>
      <button type="button" className="primary" disabled={busy} onClick={onTake}>
        {assignee ? 'Assumir a issue' : 'Atribuir a mim'}
      </button>
    </div>
  );
}

interface SubjectProps {
  issue: Issue;
  /** Em aberto e com quem está vendo. */
  open: boolean;
  busy: boolean;
  onDecide(decision: IssueDecision): void;
  onDismiss(): void;
}

/** O que está em jogo na issue e, em aberto, o que a decide ou descarta. */
function Subject({ issue, open, busy, onDecide, onDismiss }: SubjectProps) {
  // A issue se atualiza sozinha: sem o aviso, o curador decidiria sobre um conteúdo que não leu.
  const contentId = issue.enrichmentItemId ?? issue.quarantineId;
  const [seenId, setSeenId] = useState(contentId);
  const isApproval = issue.category === 'EnrichmentApproval';
  const content = isApproval ? <ItemChanges issue={issue} /> : <Claims issue={issue} />;
  if (!open) return content;
  if (contentId !== seenId)
    return (
      <>
        <div className="notice" role="status">
          <p>
            {isApproval
              ? 'A fonte enviou outro conteúdo com esta tela aberta. O que aparece abaixo é o atual.'
              : 'A fonte enviou outra linha em conflito com esta tela aberta. O que aparece na página é a atual.'}
          </p>
          <button type="button" onClick={() => setSeenId(contentId)}>
            {isApproval ? 'Conferi o conteúdo atual' : 'Conferi a linha atual'}
          </button>
        </div>
        {content}
      </>
    );

  // Item em aprovação é aprovado ou recusado; a API não aceita descarte.
  if (isApproval) return <ApprovalForm key={contentId} issue={issue} busy={busy} onDecide={onDecide} />;
  const decidable = (issue.category === 'Field' || issue.category === 'Identity') && issue.claims.length > 0;
  return (
    <>
      {decidable ? <DecisionForm key={contentId} issue={issue} busy={busy} onDecide={onDecide} /> : content}
      <DismissButton
        effect={DismissEffects[issue.category] ?? 'Encerra a issue sem escolher um valor.'}
        busy={busy}
        onDismiss={onDismiss}
      />
    </>
  );
}

function Summary({ issue }: { issue: Issue }) {
  return (
    <div className="card bar-navy stack">
      <h2>Resumo</h2>
      <dl className="facts">
        <Fact label="Situação">
          <span className={`badge status-${issue.status}`}>{StatusLabels[issue.status]}</span>
        </Fact>
        <Fact label="Categoria">{CategoryLabels[issue.category]}</Fact>
        {/* A fonte atrasada não tem classe nem passa pelas etapas do SLA de curadoria. O prazo dela está no motivo. */}
        {issue.category !== 'SourceFreshness' && (
          <>
            <Fact label="Criticidade">{issue.criticality ? CriticalityLabels[issue.criticality] : '—'}</Fact>
            <Fact label="Classe">{issue.instrumentKind ?? '—'}</Fact>
            <Fact label="SLA">{issue.slaStage ? SlaStageLabels[issue.slaStage] : 'Sem etapa'}</Fact>
          </>
        )}
        <Fact label="Responsável">{issue.assignee ?? '—'}</Fact>
        <Fact label="Aberta em">{formatDateTime(issue.openedAt)}</Fact>
        <Fact label={SubjectLabels[issue.category] ?? 'Instrumento'}>
          {issue.instrumentName && <strong>{issue.instrumentName}</strong>}
          {SubjectLabels[issue.category] ? (
            <span className="mono">{issue.instrumentId}</span>
          ) : (
            <Link to={`/instruments/${issue.instrumentId}`} className="mono">{issue.instrumentId}</Link>
          )}
        </Fact>
        {issue.category === 'EnrichmentApproval' && (
          <>
            <Fact label="Fonte">{issue.claims[0]?.sourceId ?? '—'}</Fact>
            <Fact label="Instrumentos">
              <span className="mono">{waitingItem(issue)?.instrumentIds.join(', ') || '—'}</span>
            </Fact>
          </>
        )}
      </dl>
    </div>
  );
}

/** O que o `instrumentId` da issue identifica, quando não é um instrumento. */
const SubjectLabels: Partial<Record<IssueCategory, string>> = {
  SourceFreshness: 'Fonte',
  EnrichmentApproval: 'Item',
  PendingReference: 'Item',
};

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}

function Claims({ issue }: { issue: Issue }) {
  if (issue.claims.length === 0 || (issue.category === 'Identity' && issue.incoming)) return null;
  return (
    <div className="panel">
      <h2 className="panel-title">
        {issue.category === 'PendingReference' ? 'Identificadores não encontrados' : 'Claims em disputa'}
      </h2>
      <div className="options">
        {issue.claims.map((claim) => (
          <div key={claim.claimId} className="option">
            <strong>{issue.category === 'PendingReference' ? claim.claimId : formatValue(claim.value)}</strong>{' '}
            <span>{claim.sourceId}</span>
          </div>
        ))}
      </div>
    </div>
  );
}

function Decision({ issue }: { issue: Issue }) {
  const chosen = issue.claims.find((claim) => claim.claimId === issue.winningClaimId);
  const value = chosen ? chosen.value : issue.decisionValue;
  const target = knownInstruments(issue).find(({ instrumentId }) => instrumentId === issue.targetInstrumentId);
  return (
    <div className="card bar-green stack" role="status">
      <h2>Decisão</h2>
      <p>
        {DecisionLabels[issue.decision ?? ''] ?? issue.decision} por {issue.decidedBy}
        {value !== null && (
          <>
            : <strong>{formatValue(value)}</strong>
          </>
        )}
        {chosen && ` (${chosen.sourceId})`}
        {issue.targetInstrumentId && (
          <>
            : {target?.party?.name && <strong>{target.party.name} </strong>}
            <span className="mono">{issue.targetInstrumentId}</span>
          </>
        )}
        {issue.validTo && `, válida até ${formatDate(issue.validTo)}`}
      </p>
      {issue.decisionReason && <p>Motivo: {issue.decisionReason}</p>}
    </div>
  );
}

function History({ events }: { events: IssueEvent[] }) {
  return (
    <div className="card bar-navy stack">
      <h2>Histórico</h2>
      <ol className="history">
        {events.map((event) => (
          <li key={event.issueEventId}>
            {ActionLabels[event.action] ?? event.action}
            <small>
              {event.actor} · {formatDateTime(event.recordedAt)}
            </small>
          </li>
        ))}
      </ol>
    </div>
  );
}

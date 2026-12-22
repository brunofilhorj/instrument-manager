import { Link, useSearchParams } from 'react-router-dom';
import { formatDateTime } from '../format';
import { PageHeader } from '../layout/PageHeader';
import { CategoryLabels, CriticalityLabels, SlaStageLabels, StatusLabels } from './labels';
import { useIssues } from './queries';
import { isPendingDecision, type Issue } from './types';

const Pending = 'pending';
const WithoutStage = 'none';

/** Fila de curadoria. Os filtros ficam na URL, para voltar do detalhe ou compartilhar o link. */
export function IssueQueuePage() {
  const [params, setParams] = useSearchParams();
  const category = params.get('category') ?? '';
  const criticality = params.get('criticality') ?? '';
  const sla = params.get('sla') ?? '';
  const status = params.get('status') ?? Pending;

  const { data, error, isPending } = useIssues({
    category,
    criticality,
    status: status in StatusLabels ? status : '',
  });
  // A API filtra por uma situação só e não filtra por etapa; a etapa e o "em aberto" saem da resposta.
  const issues = data?.filter((issue) => matchesStatus(issue, status) && matchesSla(issue, sla));

  const change = (name: string, value: string) =>
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        if (value) next.set(name, value);
        else next.delete(name);
        return next;
      },
      { replace: true },
    );

  return (
    <section className="page">
      <PageHeader title="Fila de curadoria" subtitle="Conflitos que o sistema não decide sozinho. O valor atual fica retido até a decisão.">
        {issues && <span className="badge">{issues.length === 1 ? '1 issue' : `${issues.length} issues`}</span>}
      </PageHeader>
      <div className="panel filters" role="search" aria-label="Filtros da fila">
        <Filter label="Categoria" value={category} options={CategoryLabels} onChange={(value) => change('category', value)} />
        <Filter label="Criticidade" value={criticality} options={CriticalityLabels} onChange={(value) => change('criticality', value)} />
        <Filter
          label="SLA"
          value={sla}
          options={{ [WithoutStage]: 'Sem etapa', ...SlaStageLabels }}
          onChange={(value) => change('sla', value)}
        />
        <label>
          Situação
          <select value={status} onChange={(event) => change('status', event.target.value)}>
            <option value={Pending}>Em aberto</option>
            {Object.entries(StatusLabels).map(([value, label]) => (
              <option key={value} value={value}>{label}</option>
            ))}
            <option value="all">Todas</option>
          </select>
        </label>
      </div>
      {error && <p role="alert" className="error">{error.message}</p>}
      {isPending && <p>Carregando…</p>}
      {issues?.length === 0 && <p className="empty">Nenhuma issue com estes filtros.</p>}
      {issues && issues.length > 0 && <IssueTable issues={issues} />}
    </section>
  );
}

function matchesStatus(issue: Issue, status: string) {
  return status === Pending ? isPendingDecision(issue) : true;
}

function matchesSla(issue: Issue, sla: string) {
  if (!sla) return true;
  return sla === WithoutStage ? issue.slaStage === null : issue.slaStage === sla;
}

interface FilterProps {
  label: string;
  value: string;
  options: Record<string, string>;
  onChange(value: string): void;
}

function Filter({ label, value, options, onChange }: FilterProps) {
  return (
    <label>
      {label}
      <select value={value} onChange={(event) => onChange(event.target.value)}>
        <option value="">Todas</option>
        {Object.entries(options).map(([key, text]) => (
          <option key={key} value={key}>{text}</option>
        ))}
      </select>
    </label>
  );
}

function IssueTable({ issues }: { issues: Issue[] }) {
  return (
    <div className="table-scroll card hoverable">
      <table>
        <thead>
          <tr>
            <th>Conflito</th>
            <th>Instrumento</th>
            <th>Categoria</th>
            <th>Classe</th>
            <th>Criticidade</th>
            <th>SLA</th>
            <th>Situação</th>
            <th>Responsável</th>
            <th>Aberta em</th>
          </tr>
        </thead>
        <tbody>
          {issues.map((issue) => (
            <tr key={issue.issueId}>
              <td>
                <Link to={`/issues/${issue.issueId}`}>{issue.path}</Link>
              </td>
              <td>
                {issue.instrumentName ?? '—'}
                <small className="mono">{issue.instrumentId}</small>
              </td>
              <td>{CategoryLabels[issue.category]}</td>
              <td>{issue.instrumentKind ?? '—'}</td>
              <td>
                {issue.criticality ? (
                  <span className={`badge criticality-${issue.criticality}`}>{CriticalityLabels[issue.criticality]}</span>
                ) : (
                  '—'
                )}
              </td>
              <td>
                {issue.slaStage ? (
                  <span className={`badge stage-${issue.slaStage}`}>{SlaStageLabels[issue.slaStage]}</span>
                ) : (
                  'Sem etapa'
                )}
              </td>
              <td><span className={`badge status-${issue.status}`}>{StatusLabels[issue.status]}</span></td>
              <td>{issue.assignee ?? '—'}</td>
              <td>{formatDateTime(issue.openedAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole, type Role } from '../auth/session';
import { formatDateTime } from '../format';
import { PageHeader } from '../layout/PageHeader';
import { ContentView } from './ContentView';
import { VersionStatusLabels } from './labels';
import { asSourceProfile } from './profile';
import { ProposalForm } from './ProposalForm';
import { useRegistryCommand, useSourceVersions } from './queries';
import { ScheduledNotice } from './ScheduledNotice';
import { ShadowReportView } from './ShadowReportView';
import type { RegistryVersion } from './types';

/** Papéis da política `ReadShadow`. */
const ShadowRoles: readonly Role[] = ['curator', 'admin', 'approver'];

export function SourceProfilePage() {
  const { sourceId = '' } = useParams();
  return <SourceProfileView key={sourceId} sourceId={sourceId} />;
}

function SourceProfileView({ sourceId }: { sourceId: string }) {
  const session = useSession();
  const { data: versions, error, isPending } = useSourceVersions(sourceId);
  const command = useRegistryCommand();
  const [proposing, setProposing] = useState(false);

  if (isPending) return <p>Carregando…</p>;
  if (!versions) return <p role="alert" className="error">{error?.message}</p>;

  const active = versions.find((version) => version.status === 'Active');
  const profile = active && asSourceProfile(active.content);
  const pending = versions.filter((version) => version.status === 'PendingApproval');
  const scheduled = versions.filter((version) => version.status === 'Approved');
  const canPropose = hasAnyRole(session, ['admin']);

  return (
    <section className="page">
      <Link to="/sources" className="back">← Fontes</Link>
      <PageHeader title={`Fonte ${sourceId}`} subtitle="Toda mudança de perfil precisa da aprovação de outra pessoa.">
        {canPropose && profile && !proposing && (
          <button type="button" className="primary" onClick={() => setProposing(true)}>Propor mudança</button>
        )}
      </PageHeader>
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {command.data && (
        <p role="status" className="success">
          Versão {command.data.version} enviada para aprovação. Outra pessoa precisa aprovar
          {command.data.effectiveFrom ? `; depois disso, passa a valer em ${formatDateTime(command.data.effectiveFrom)}.` : '.'}
        </p>
      )}
      <div className="card bar-green stack">
        <h2>{active ? `Perfil vigente (versão ${active.version})` : 'Nenhuma versão vigente'}</h2>
        {active && <ContentView version={active} />}
      </div>
      {canPropose && active && !profile && (
        <p>Este perfil foi gravado num formato que a tela não edita. Proponha a mudança pela Admin.Api.</p>
      )}
      {proposing && pending.length > 0 && (
        <p className="notice">
          Já há versão aguardando aprovação ({pending.map(({ version }) => version).join(', ')}). Cada versão substitui o
          perfil inteiro, então a última aprovada desfaz a outra.
        </p>
      )}
      {proposing && <ScheduledNotice versions={scheduled} />}
      {proposing && active && profile && (
        // A versão vigente mudou: a proposta partia de outro perfil.
        <ProposalForm
          key={active.versionId}
          profile={profile}
          busy={command.isPending}
          onPropose={(content, reason, effectiveFrom) =>
            command.mutate({ type: 'propose', content, reason, effectiveFrom }, { onSuccess: () => setProposing(false) })
          }
          onCancel={() => setProposing(false)}
        />
      )}
      <VersionHistory
        versions={versions}
        canSubmit={canPropose}
        busy={command.isPending}
        onSubmit={(versionId) => command.mutate({ type: 'submit', versionId })}
      />
      {hasAnyRole(session, ShadowRoles) && <ShadowReportView sourceId={sourceId} />}
    </section>
  );
}

interface VersionHistoryProps {
  versions: RegistryVersion[];
  canSubmit: boolean;
  busy: boolean;
  onSubmit(versionId: string): void;
}

function VersionHistory({ versions, canSubmit, busy, onSubmit }: VersionHistoryProps) {
  return (
    <section className="card bar-navy stack" aria-labelledby="versions-title">
      <h2 id="versions-title">Versões</h2>
      <div className="table-scroll">
        <table>
          <thead>
            <tr>
              <th>Versão</th>
              <th>Situação</th>
              <th>Proposta</th>
              <th>Revisão</th>
            </tr>
          </thead>
          <tbody>
            {versions.toReversed().map((version) => (
              <tr key={version.versionId}>
                <td>{version.version}</td>
                <td>
                  <span className={`badge version-${version.status}`}>{VersionStatusLabels[version.status]}</span>
                  {version.effectiveFrom && <small>Vigência: {formatDateTime(version.effectiveFrom)}</small>}
                  {version.status === 'Draft' && canSubmit && (
                    <button type="button" disabled={busy} onClick={() => onSubmit(version.versionId)}>
                      Enviar versão {version.version}
                    </button>
                  )}
                </td>
                <td>
                  {version.reason}
                  <small>{version.author} · {formatDateTime(version.createdAt)}</small>
                </td>
                <td>
                  {version.approver ?? '—'}
                  {version.reviewReason && <small>{version.reviewReason}</small>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

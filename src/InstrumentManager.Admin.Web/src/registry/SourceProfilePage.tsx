import { useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole, type Role } from '../auth/session';
import { PageHeader } from '../layout/PageHeader';
import { ContentView } from './ContentView';
import { asSourceProfile } from './profile';
import { ProposalForm } from './ProposalForm';
import { ProposedNotice } from './ProposedNotice';
import { useRegistryCommand, useRegistryItems, useRegistryVersions } from './queries';
import { ScheduledNotice } from './ScheduledNotice';
import { ShadowReportView } from './ShadowReportView';
import { VersionHistory } from './VersionHistory';

/** Papéis da política `ReadShadow`. */
const ShadowRoles: readonly Role[] = ['curator', 'admin', 'approver'];

export function SourceProfilePage() {
  const { sourceId = '' } = useParams();
  return <SourceProfileView key={sourceId} sourceId={sourceId} />;
}

function SourceProfileView({ sourceId }: { sourceId: string }) {
  const session = useSession();
  const { data: versions, error, isPending } = useRegistryVersions('SourceProfile', sourceId);
  const { data: types } = useRegistryItems('EnrichmentType');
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
      {command.data && <ProposedNotice version={command.data} />}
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
          enrichmentTypes={(types ?? []).map(({ key }) => key)}
          busy={command.isPending}
          onPropose={(content, reason, effectiveFrom) =>
            command.mutate(
              { type: 'propose', kind: 'SourceProfile', key: sourceId, content, reason, effectiveFrom },
              { onSuccess: () => setProposing(false) },
            )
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

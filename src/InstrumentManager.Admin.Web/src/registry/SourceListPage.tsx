import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { PageHeader } from '../layout/PageHeader';
import { ProposalForm } from './ProposalForm';
import { ProposedNotice } from './ProposedNotice';
import { useRegistryCommand, useRegistryItems } from './queries';
import type { SourceProfile } from './types';

const NewProfile: SourceProfile = { sourceId: '', canCreateInstruments: false, targets: [] };

export function SourceListPage() {
  const session = useSession();
  const { data, error, isPending } = useRegistryItems('SourceProfile');
  const { data: types } = useRegistryItems('EnrichmentType');
  const command = useRegistryCommand();
  const [creating, setCreating] = useState(false);
  return (
    <section className="page">
      <PageHeader title="Fontes" subtitle="O que cada fonte pode alterar no cadastro, e em que modo.">
        {data && !creating && hasAnyRole(session, ['admin']) && (
          <button type="button" className="primary" onClick={() => setCreating(true)}>Nova fonte</button>
        )}
      </PageHeader>
      {isPending && <p>Carregando…</p>}
      {error && <p role="alert" className="error">{error.message}</p>}
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {command.data && <ProposedNotice version={command.data} />}
      {creating && data && (
        <ProposalForm
          profile={NewProfile}
          enrichmentTypes={(types ?? []).map(({ key }) => key)}
          existingSources={data.map(({ key }) => key)}
          busy={command.isPending}
          onPropose={(content, reason, effectiveFrom) =>
            command.mutate(
              { type: 'propose', kind: 'SourceProfile', key: content.sourceId, content, reason, effectiveFrom },
              { onSuccess: () => setCreating(false) },
            )
          }
          onCancel={() => setCreating(false)}
        />
      )}
      {data?.length === 0 && <p className="empty">Nenhuma fonte no Registry.</p>}
      {data && data.length > 0 && (
        <div className="panel">
          <ul className="sources">
            {data.map((item) => (
              <li key={item.itemId} className="source">
                <Link to={`/sources/${encodeURIComponent(item.key)}`}>{item.key}</Link>
                <small>{item.activeVersion ? `Perfil vigente: versão ${item.activeVersion}` : 'Sem versão vigente'}</small>
              </li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}

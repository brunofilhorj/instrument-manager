import { useState } from 'react';
import { Link } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { PageHeader } from '../layout/PageHeader';
import { EnrichmentTypeForm } from './EnrichmentTypeForm';
import { ProposedNotice } from './ProposedNotice';
import { useRegistryCommand, useRegistryItems } from './queries';

export function EnrichmentListPage() {
  const session = useSession();
  const { data: types, error, isPending } = useRegistryItems('EnrichmentType');
  const command = useRegistryCommand();
  const [creating, setCreating] = useState(false);
  return (
    <section className="page">
      <PageHeader title="Enriquecimentos" subtitle="Os tipos de dado que as fontes podem acrescentar, e quem aprova cada um.">
        {types && !creating && hasAnyRole(session, ['admin']) && (
          <button type="button" className="primary" onClick={() => setCreating(true)}>Novo tipo</button>
        )}
      </PageHeader>
      {isPending && <p>Carregando…</p>}
      {error && <p role="alert" className="error">{error.message}</p>}
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {command.data && <ProposedNotice version={command.data} />}
      {creating && types && (
        <EnrichmentTypeForm
          existingTypes={types.map(({ key }) => key)}
          busy={command.isPending}
          onPropose={(content, reason, effectiveFrom) =>
            command.mutate(
              { type: 'propose', kind: 'EnrichmentType', key: content.name, content, reason, effectiveFrom },
              { onSuccess: () => setCreating(false) },
            )
          }
          onCancel={() => setCreating(false)}
        />
      )}
      {types?.length === 0 && <p className="empty">Nenhum tipo de enriquecimento no Registry.</p>}
      {types && types.length > 0 && (
        <div className="panel">
          <ul className="sources">
            {types.map((item) => (
              <li key={item.itemId} className="source">
                <Link to={`/enrichments/${encodeURIComponent(item.key)}`}>{item.key}</Link>
                <small>{item.activeVersion ? `Tipo vigente: versão ${item.activeVersion}` : 'Sem versão vigente'}</small>
              </li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}

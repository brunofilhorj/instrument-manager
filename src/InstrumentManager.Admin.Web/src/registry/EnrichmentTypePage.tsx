import { useState, type ReactNode } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { PageHeader } from '../layout/PageHeader';
import { ContentView } from './ContentView';
import { asEnrichmentPolicy, asEnrichmentType } from './enrichment';
import { EnrichmentPolicyForm } from './EnrichmentPolicyForm';
import { EnrichmentTypeForm } from './EnrichmentTypeForm';
import { ProposedNotice } from './ProposedNotice';
import { useRegistryCommand, useRegistryVersions } from './queries';
import { ScheduledNotice } from './ScheduledNotice';
import type { EnrichmentPolicy, EnrichmentType, RegistryVersion } from './types';
import { VersionHistory } from './VersionHistory';

export function EnrichmentTypePage() {
  const { type = '' } = useParams();
  return (
    <section key={type} className="page">
      <Link to="/enrichments" className="back">← Enriquecimentos</Link>
      <PageHeader title={`Tipo ${type}`} subtitle="Toda mudança precisa da aprovação de outra pessoa." />
      <ItemSection
        kind="EnrichmentType"
        itemKey={type}
        title="Tipo"
        proposeLabel="Propor mudança no tipo"
        whenAbsent="Nenhuma versão vigente: os itens deste tipo são recusados."
        parse={asEnrichmentType}
        renderForm={(content, form) => (content ? <EnrichmentTypeForm type={content} existingTypes={[]} {...form} /> : null)}
      />
      <ItemSection
        kind="EnrichmentPolicy"
        itemKey={type}
        title="Política de aprovação"
        proposeLabel="Propor política"
        whenAbsent="Sem política: tudo passa por aprovação, menos o encerramento."
        canStart
        parse={asEnrichmentPolicy}
        renderForm={(content, form) => <EnrichmentPolicyForm type={type} policy={content} {...form} />}
      />
    </section>
  );
}

interface FormProps<T> {
  busy: boolean;
  onPropose(content: T, reason: string, effectiveFrom: string | null): void;
  onCancel(): void;
}

interface ItemSectionProps<T> {
  kind: 'EnrichmentType' | 'EnrichmentPolicy';
  itemKey: string;
  title: string;
  proposeLabel: string;
  whenAbsent: string;
  /** The item may be proposed here without a version in effect. */
  canStart?: boolean;
  parse(content: RegistryVersion['content']): T | null;
  renderForm(content: T | null, form: FormProps<T>): ReactNode;
}

/** One item of the Registry: what is in effect, the proposal and the history. */
function ItemSection<T extends EnrichmentType | EnrichmentPolicy>(props: ItemSectionProps<T>) {
  const { kind, itemKey, title, proposeLabel, whenAbsent, canStart = false, parse, renderForm } = props;
  const session = useSession();
  const { data: versions, error, isPending } = useRegistryVersions(kind, itemKey);
  const command = useRegistryCommand();
  const [proposing, setProposing] = useState(false);

  if (isPending) return <p>Carregando…</p>;
  if (!versions) return <p role="alert" className="error">{error?.message}</p>;

  const active = versions.find((version) => version.status === 'Active');
  const content = active ? parse(active.content) : null;
  const pending = versions.filter((version) => version.status === 'PendingApproval');
  const isAdmin = hasAnyRole(session, ['admin']);
  const editable = active ? content !== null : canStart;
  return (
    <>
      <section className="card bar-green stack" aria-label={title}>
        <h2>{active ? `${title} (versão ${active.version})` : title}</h2>
        {active ? <ContentView version={active} /> : <p>{whenAbsent}</p>}
        {isAdmin && editable && !proposing && (
          <div className="actions">
            <button type="button" className="primary" onClick={() => setProposing(true)}>{proposeLabel}</button>
          </div>
        )}
        {isAdmin && active && !content && <p>Gravado num formato que a tela não edita. Proponha a mudança pela Admin.Api.</p>}
      </section>
      {command.error && <p role="alert" className="error">{command.error.message}</p>}
      {command.data && <ProposedNotice version={command.data} />}
      {proposing && pending.length > 0 && (
        <p className="notice">
          Já há versão aguardando aprovação ({pending.map(({ version }) => version).join(', ')}). Cada versão substitui a
          anterior por inteiro, então a última aprovada desfaz a outra.
        </p>
      )}
      {proposing && <ScheduledNotice versions={versions.filter((version) => version.status === 'Approved')} />}
      {proposing && editable && (
        // Another version came into effect: the proposal started from the old one.
        <div key={active?.versionId ?? 'new'}>
          {renderForm(content, {
            busy: command.isPending,
            onPropose: (proposed, reason, effectiveFrom) =>
              command.mutate(
                { type: 'propose', kind, key: itemKey, content: proposed, reason, effectiveFrom },
                { onSuccess: () => setProposing(false) },
              ),
            onCancel: () => setProposing(false),
          })}
        </div>
      )}
      {versions.length > 0 && (
        <VersionHistory
          title={`Versões: ${title.toLowerCase()}`}
          versions={versions}
          canSubmit={isAdmin}
          busy={command.isPending}
          onSubmit={(versionId) => command.mutate({ type: 'submit', versionId })}
        />
      )}
    </>
  );
}

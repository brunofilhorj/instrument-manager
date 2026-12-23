import { useState } from 'react';
import { ApprovalModes, parseList } from './enrichment';
import { Choice } from './EnrichmentTypeForm';
import { fromKinds, KindsField, lacksKinds, toKinds, type KindsDraft } from './KindsField';
import { ProposalShell } from './ProposalShell';
import type { ApprovalMode, EnrichmentPolicy, EnrichmentRule } from './types';

interface RuleDraft extends KindsDraft {
  id: number;
  /** As typed, separated by commas. */
  sources: string;
  approval: ApprovalMode;
  closeApproval: ApprovalMode;
}

interface EnrichmentPolicyFormProps {
  type: string;
  /** The policy in effect, when there is one. */
  policy: EnrichmentPolicy | null;
  busy: boolean;
  onPropose(content: EnrichmentPolicy, reason: string, effectiveFrom: string | null): void;
  onCancel(): void;
}

export function EnrichmentPolicyForm({ type, policy, busy, onPropose, onCancel }: EnrichmentPolicyFormProps) {
  const [drafts, setDrafts] = useState(() => (policy?.rules ?? []).map(toDraft));
  const rules = drafts.map(toRule);
  const missingKinds = drafts.some(lacksKinds);
  const unchanged = JSON.stringify(rules) === JSON.stringify((policy?.rules ?? []).map(toDraft).map(toRule));

  const change = (id: number, changes: Partial<RuleDraft>) =>
    setDrafts((current) => current.map((draft) => (draft.id === id ? { ...draft, ...changes } : draft)));
  const add = () =>
    setDrafts((current) => [
      ...current,
      {
        id: Math.max(-1, ...current.map(({ id }) => id)) + 1,
        ...fromKinds([]),
        sources: '',
        approval: 'Manual',
        closeApproval: 'Automatic',
      },
    ]);

  return (
    <ProposalShell
      title="Propor política de aprovação"
      busy={busy}
      blocked={unchanged || missingKinds}
      onSubmit={(reason, effectiveFrom) => onPropose({ type, rules }, reason, effectiveFrom)}
      onCancel={onCancel}
    >
      <p>
        Vale a regra mais específica: fonte e classe, depois fonte, depois classe. No empate, a mais restritiva. Sem
        regra, o conteúdo passa por aprovação e o encerramento é aplicado. O inválido é sempre recusado.
      </p>
      {drafts.map((draft, index) => (
        <fieldset key={draft.id} className="target">
          <legend>Regra {index + 1}</legend>
          <label className="field">
            Fontes, separadas por vírgula (vazio vale para todas)
            <input value={draft.sources} onChange={(event) => change(draft.id, { sources: event.target.value })} />
          </label>
          <KindsField value={draft} onChange={(changes) => change(draft.id, changes)} />
          <Choice label="Aprovação" value={draft.approval} options={ApprovalModes} onChange={(approval) => change(draft.id, { approval })} />
          <Choice
            label="Aprovação do encerramento"
            value={draft.closeApproval}
            options={ApprovalModes}
            onChange={(closeApproval) => change(draft.id, { closeApproval })}
          />
          <button type="button" onClick={() => setDrafts((current) => current.filter(({ id }) => id !== draft.id))}>
            Remover regra {index + 1}
          </button>
        </fieldset>
      ))}
      <button type="button" className="add" onClick={add}>Adicionar regra</button>
      {missingKinds && <p className="error">Escolha ao menos uma classe em cada regra.</p>}
    </ProposalShell>
  );
}

const toDraft = (rule: EnrichmentRule, id: number): RuleDraft => ({
  id,
  ...fromKinds(rule.kinds),
  sources: rule.sources.join(', '),
  approval: rule.approval,
  closeApproval: rule.closeApproval ?? 'Automatic',
});

const toRule = (draft: RuleDraft): EnrichmentRule => ({
  sources: parseList(draft.sources),
  kinds: toKinds(draft),
  approval: draft.approval,
  closeApproval: draft.closeApproval,
});

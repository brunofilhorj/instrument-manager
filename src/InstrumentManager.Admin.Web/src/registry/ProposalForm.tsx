import { useState } from 'react';
import { fromKinds, KindsField, lacksKinds, toKinds, type KindsDraft } from './KindsField';
import { ModeDescriptions } from './labels';
import { SourceModes } from './profile';
import { ProposalShell } from './ProposalShell';
import type { SourceMode, SourceProfile, SourceTarget } from './types';

interface TargetDraft extends KindsDraft {
  id: number;
  /** Texto como digitado, separado por vírgula. */
  paths: string;
  mode: SourceMode;
  /** Preenchido, o alvo é de enriquecimento: cita tipos, não caminhos. */
  enrichmentTypes: string[] | null;
}

interface ProposalFormProps {
  profile: SourceProfile;
  /** Nomes que um alvo de enriquecimento pode citar. */
  enrichmentTypes: readonly string[];
  busy: boolean;
  /** Fonte nova: o formulário pede o identificador. Traz os que já existem. */
  existingSources?: readonly string[];
  onPropose(content: SourceProfile, reason: string, effectiveFrom: string | null): void;
  onCancel(): void;
}

/** Edita alvos e modos sobre o perfil vigente. O resto do perfil segue igual na versão proposta. */
export function ProposalForm({ profile, enrichmentTypes, busy, existingSources, onPropose, onCancel }: ProposalFormProps) {
  const [drafts, setDrafts] = useState(() => profile.targets.map(toDraft));
  const [newId, setNewId] = useState('');
  const isNew = existingSources !== undefined;
  const sourceId = isNew ? newId.trim() : profile.sourceId;

  const targets = drafts.map(toTarget);
  const missingKinds = drafts.some(lacksKinds);
  const missingTypes = drafts.some((draft) => draft.enrichmentTypes?.length === 0);
  const taken = isNew && existingSources.some((existing) => existing.toLowerCase() === sourceId.toLowerCase());
  // Os hosts montam a chave dos itens como `fonte:tipo:chave`.
  const badId = isNew && /[:\s]/.test(sourceId);
  const unchanged = isNew
    ? !sourceId || drafts.length === 0
    : JSON.stringify(targets) === JSON.stringify(profile.targets.map(toDraft).map(toTarget));

  const change = (id: number, changes: Partial<TargetDraft>) =>
    setDrafts((current) => current.map((draft) => (draft.id === id ? { ...draft, ...changes } : draft)));
  const add = () =>
    setDrafts((current) => [
      ...current,
      { id: Math.max(-1, ...current.map(({ id }) => id)) + 1, allKinds: false, kinds: [], paths: '', mode: 'Shadow', enrichmentTypes: null },
    ]);

  return (
    <ProposalShell
      title={isNew ? 'Nova fonte' : 'Propor mudança'}
      busy={busy}
      blocked={unchanged || missingKinds || missingTypes || taken || badId}
      onSubmit={(reason, effectiveFrom) => onPropose({ ...profile, sourceId, targets }, reason, effectiveFrom)}
      onCancel={onCancel}
    >
      {isNew && (
        <>
          <label className="field field-short">
            Identificador da fonte
            <input value={newId} onChange={(event) => setNewId(event.target.value)} />
            <small>O mesmo que a fonte informa em cada lote. Não muda depois.</small>
          </label>
          {taken && <p className="error">Já existe uma fonte com este identificador.</p>}
          {badId && <p className="error">Use um identificador sem espaços nem dois-pontos.</p>}
          <p>A fonte nova não cria instrumentos: o que ela envia se liga aos que já existem.</p>
        </>
      )}
      <p>
        Se dois alvos cobrem o mesmo dado, vale o mais específico; no empate, o modo mais restritivo. O que nenhum alvo
        cobre fica Off.
      </p>
      {drafts.map((draft, index) => (
        <TargetFields
          key={draft.id}
          number={index + 1}
          draft={draft}
          types={enrichmentTypes}
          onChange={(changes) => change(draft.id, changes)}
          onRemove={() => setDrafts((current) => current.filter(({ id }) => id !== draft.id))}
        />
      ))}
      <button type="button" className="add" onClick={add}>Adicionar alvo</button>
      {missingKinds && <p className="error">Escolha ao menos uma classe em cada alvo.</p>}
      {missingTypes && <p className="error">Escolha ao menos um tipo em cada alvo de enriquecimento.</p>}
    </ProposalShell>
  );
}

interface TargetFieldsProps {
  number: number;
  draft: TargetDraft;
  types: readonly string[];
  onChange(changes: Partial<TargetDraft>): void;
  onRemove(): void;
}

function TargetFields({ number, draft, types, onChange, onRemove }: TargetFieldsProps) {
  return (
    <fieldset className="target">
      <legend>Alvo {number}</legend>
      <label className="field field-short">
        Modo
        <select value={draft.mode} onChange={(event) => onChange({ mode: event.target.value as SourceMode })}>
          {SourceModes.map((mode) => <option key={mode} value={mode}>{ModeDescriptions[mode]}</option>)}
        </select>
      </label>
      <label className="field field-short">
        O que libera
        <select
          value={draft.enrichmentTypes ? 'enrichment' : 'registry'}
          onChange={(event) => onChange({ enrichmentTypes: event.target.value === 'enrichment' ? [] : null })}
        >
          <option value="registry">Campos do cadastro</option>
          <option value="enrichment">Tipos de enriquecimento</option>
        </select>
      </label>
      <KindsField value={draft} onChange={onChange} />
      {draft.enrichmentTypes ? (
        <TypesField selected={draft.enrichmentTypes} types={types} onChange={(enrichmentTypes) => onChange({ enrichmentTypes })} />
      ) : (
        <label className="field">
          Caminhos, separados por vírgula (vazio vale para o registro inteiro)
          <input value={draft.paths} onChange={(event) => onChange({ paths: event.target.value })} />
        </label>
      )}
      <button type="button" onClick={onRemove}>Remover alvo {number}</button>
    </fieldset>
  );
}

interface TypesFieldProps {
  selected: string[];
  types: readonly string[];
  onChange(selected: string[]): void;
}

function TypesField({ selected, types, onChange }: TypesFieldProps) {
  const same = (left: string, right: string) => left.toLowerCase() === right.toLowerCase();
  // Um tipo citado no perfil continua na lista mesmo sem registro, para não sumir da proposta. Os hosts ignoram a caixa.
  const offered = [...types, ...selected.filter((name) => !types.some((type) => same(type, name)))];
  if (offered.length === 0) return <p>Nenhum tipo de enriquecimento registrado.</p>;
  return (
    <div className="kinds" role="group" aria-label="Tipos de enriquecimento">
      {offered.map((type) => {
        const checked = selected.some((name) => same(name, type));
        return (
          <label key={type}>
            <input
              type="checkbox"
              checked={checked}
              onChange={() => onChange(checked ? selected.filter((name) => !same(name, type)) : [...selected, type])}
            />
            {type}
          </label>
        );
      })}
    </div>
  );
}

const toDraft = (target: SourceTarget, id: number): TargetDraft => ({
  id,
  ...fromKinds(target.kinds),
  paths: target.pathPrefixes.join(', '),
  mode: target.mode,
  enrichmentTypes: target.enrichmentTypes ?? null,
});

const toTarget = (draft: TargetDraft): SourceTarget => ({
  kinds: toKinds(draft),
  pathPrefixes: draft.enrichmentTypes ? [] : draft.paths.split(',').map((path) => path.trim()).filter(Boolean),
  mode: draft.mode,
  ...(draft.enrichmentTypes ? { enrichmentTypes: draft.enrichmentTypes } : {}),
});

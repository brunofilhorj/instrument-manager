import { useState, type FormEvent } from 'react';
import { ModeDescriptions } from './labels';
import { InstrumentKinds, SourceModes } from './profile';
import type { SourceMode, SourceProfile, SourceTarget } from './types';

interface TargetDraft {
  id: number;
  allKinds: boolean;
  kinds: string[];
  /** Texto como digitado, separado por vírgula. */
  paths: string;
  mode: SourceMode;
}

interface ProposalFormProps {
  profile: SourceProfile;
  busy: boolean;
  onPropose(content: SourceProfile, reason: string): void;
  onCancel(): void;
}

/** Edita alvos e modos sobre o perfil vigente. O resto do perfil segue igual na versão proposta. */
export function ProposalForm({ profile, busy, onPropose, onCancel }: ProposalFormProps) {
  const [drafts, setDrafts] = useState(() => profile.targets.map(toDraft));
  const [reason, setReason] = useState('');

  const targets = drafts.map(toTarget);
  // Lista vazia na API vale para todas as classes; desmarcar tudo não pode virar isso sem querer.
  const missingKinds = drafts.some((draft) => !draft.allKinds && draft.kinds.length === 0);
  const unchanged = JSON.stringify(targets) === JSON.stringify(profile.targets.map(toDraft).map(toTarget));

  const change = (id: number, changes: Partial<TargetDraft>) =>
    setDrafts((current) => current.map((draft) => (draft.id === id ? { ...draft, ...changes } : draft)));
  const add = () =>
    setDrafts((current) => [
      ...current,
      { id: Math.max(-1, ...current.map(({ id }) => id)) + 1, allKinds: false, kinds: [], paths: '', mode: 'Shadow' },
    ]);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    onPropose({ ...profile, targets }, reason.trim());
  };

  return (
    <form className="panel decision" aria-label="Propor mudança" onSubmit={submit}>
      <h2 className="panel-title">Propor mudança</h2>
      <p>
        Se dois alvos cobrem o mesmo dado, vale o mais específico; no empate, o modo mais restritivo. O que nenhum alvo
        cobre fica Off.
      </p>
      {drafts.map((draft, index) => (
        <TargetFields
          key={draft.id}
          number={index + 1}
          draft={draft}
          onChange={(changes) => change(draft.id, changes)}
          onRemove={() => setDrafts((current) => current.filter(({ id }) => id !== draft.id))}
        />
      ))}
      <button type="button" className="add" onClick={add}>Adicionar alvo</button>
      <label className="field">
        Motivo
        <textarea rows={3} required value={reason} onChange={(event) => setReason(event.target.value)} />
      </label>
      {missingKinds && <p className="error">Escolha ao menos uma classe em cada alvo.</p>}
      <div className="actions">
        <button type="submit" className="primary" disabled={busy || unchanged || missingKinds || !reason.trim()}>
          Enviar para aprovação
        </button>
        <button type="button" onClick={onCancel}>Cancelar</button>
      </div>
    </form>
  );
}

interface TargetFieldsProps {
  number: number;
  draft: TargetDraft;
  onChange(changes: Partial<TargetDraft>): void;
  onRemove(): void;
}

function TargetFields({ number, draft, onChange, onRemove }: TargetFieldsProps) {
  const toggle = (kind: string) =>
    onChange({
      kinds: draft.kinds.includes(kind) ? draft.kinds.filter((item) => item !== kind) : [...draft.kinds, kind],
    });

  return (
    <fieldset className="target">
      <legend>Alvo {number}</legend>
      <label className="field field-short">
        Modo
        <select value={draft.mode} onChange={(event) => onChange({ mode: event.target.value as SourceMode })}>
          {SourceModes.map((mode) => <option key={mode} value={mode}>{ModeDescriptions[mode]}</option>)}
        </select>
      </label>
      <div className="kinds">
        <label>
          <input type="checkbox" checked={draft.allKinds} onChange={() => onChange({ allKinds: !draft.allKinds })} />
          Todas as classes
        </label>
        {!draft.allKinds &&
          InstrumentKinds.map((kind) => (
            <label key={kind}>
              <input type="checkbox" checked={draft.kinds.includes(kind)} onChange={() => toggle(kind)} />
              {kind}
            </label>
          ))}
      </div>
      <label className="field">
        Caminhos, separados por vírgula (vazio vale para o registro inteiro)
        <input value={draft.paths} onChange={(event) => onChange({ paths: event.target.value })} />
      </label>
      <button type="button" onClick={onRemove}>Remover alvo {number}</button>
    </fieldset>
  );
}

const toDraft = (target: SourceTarget, id: number): TargetDraft => ({
  id,
  allKinds: target.kinds.length === 0,
  kinds: target.kinds,
  paths: target.pathPrefixes.join(', '),
  mode: target.mode,
});

const toTarget = (draft: TargetDraft): SourceTarget => ({
  kinds: draft.allKinds ? [] : InstrumentKinds.filter((kind) => draft.kinds.includes(kind)),
  pathPrefixes: draft.paths.split(',').map((path) => path.trim()).filter(Boolean),
  mode: draft.mode,
});

import { useState } from 'react';
import { parseValue } from '../curation/claimValue';
import { CriticalityLabels } from '../curation/labels';
import type { Criticality } from '../curation/types';
import { Destinations, parseList, Shapes } from './enrichment';
import { ProposalShell } from './ProposalShell';
import type { EnrichmentType } from './types';

const NamePattern = /^[A-Za-z][A-Za-z0-9-]*$/;

interface EnrichmentTypeFormProps {
  /** The type in effect; without it, the form registers a new one. */
  type?: EnrichmentType;
  existingTypes: readonly string[];
  busy: boolean;
  onPropose(content: EnrichmentType, reason: string, effectiveFrom: string | null): void;
  onCancel(): void;
}

/** A new schema gets the next version by itself, because the items cite the version they follow. */
export function EnrichmentTypeForm({ type, existingTypes, busy, onPropose, onCancel }: EnrichmentTypeFormProps) {
  const [name, setName] = useState(type?.name ?? '');
  const [schema, setSchema] = useState(JSON.stringify(type?.payloadSchema ?? { type: 'object' }, null, 2));
  const [shape, setShape] = useState(type?.shape ?? 'State');
  const [destination, setDestination] = useState(type?.destination ?? 'Facet');
  const [criticality, setCriticality] = useState<Criticality>(type?.criticality ?? 'Normal');
  const [audiences, setAudiences] = useState((type?.audiences ?? ['internal']).join(', '));
  const [keepsPrevious, setKeepsPrevious] = useState(true);

  const parsed = parseValue('json', schema);
  const isObject = parsed.ok && typeof parsed.value === 'object' && !Array.isArray(parsed.value);
  const newSchema = type !== undefined && parsed.ok && JSON.stringify(parsed.value) !== JSON.stringify(type.payloadSchema);
  const previous = !type
    ? null
    : newSchema
      ? { version: type.version, payloadSchema: type.payloadSchema }
      : (type.previousSchema ?? null);
  const badName = name !== '' && !NamePattern.test(name);
  const taken = !type && existingTypes.some((existing) => existing.toLowerCase() === name.toLowerCase());

  const content: EnrichmentType = {
    name,
    version: type ? type.version + (newSchema ? 1 : 0) : 1,
    payloadSchema: parsed.ok ? parsed.value : {},
    shape,
    destination,
    criticality,
    audiences: parseList(audiences),
    previousSchema: keepsPrevious ? previous : null,
  };
  const unchanged = type !== undefined && JSON.stringify(content) === JSON.stringify(normalized(type));

  return (
    <ProposalShell
      title={type ? 'Propor mudança no tipo' : 'Novo tipo de enriquecimento'}
      busy={busy}
      blocked={!name || badName || taken || !isObject || unchanged}
      onSubmit={(reason, effectiveFrom) => onPropose(content, reason, effectiveFrom)}
      onCancel={onCancel}
    >
      {!type && (
        <label className="field field-short">
          Nome
          <input value={name} onChange={(event) => setName(event.target.value.trim())} />
          <small>É o nome usado pelas fontes e em include=. Não muda depois.</small>
        </label>
      )}
      {badName && <p className="error">Use letras, dígitos e hífen, começando por letra.</p>}
      {taken && <p className="error">Já existe um tipo com este nome.</p>}
      <label className="field">
        Schema do conteúdo (JSON Schema)
        <textarea className="mono" rows={12} value={schema} onChange={(event) => setSchema(event.target.value)} />
      </label>
      {!parsed.ok && <p className="error">{parsed.error}</p>}
      {parsed.ok && !isObject && <p className="error">O schema precisa ser um objeto JSON.</p>}
      {newSchema && <p className="notice">O schema mudou: passa a ser a versão {content.version}, que as fontes informam em cada item.</p>}
      {previous && (
        <label>
          <input type="checkbox" checked={keepsPrevious} onChange={() => setKeepsPrevious(!keepsPrevious)} /> Continuar
          aceitando a versão {previous.version} do schema
        </label>
      )}
      <Choice label="Forma" value={shape} options={Shapes} onChange={setShape} />
      <Choice label="Destino" value={destination} options={Destinations} onChange={setDestination} />
      <Choice label="Criticidade (prazo da aprovação)" value={criticality} options={CriticalityLabels} onChange={setCriticality} />
      <label className="field">
        Quem pode ler, separado por vírgula
        <input value={audiences} onChange={(event) => setAudiences(event.target.value)} />
        <small>internal ou partner:&lt;id&gt;. Vazio: ninguém recebe o tipo.</small>
      </label>
    </ProposalShell>
  );
}

/** Same fields and order as the proposal, to compare them. */
const normalized = (type: EnrichmentType): EnrichmentType => ({
  name: type.name,
  version: type.version,
  payloadSchema: type.payloadSchema,
  shape: type.shape,
  destination: type.destination,
  criticality: type.criticality,
  audiences: type.audiences,
  previousSchema: type.previousSchema ?? null,
});

interface ChoiceProps<T extends string> {
  label: string;
  value: T;
  options: Record<T, string>;
  onChange(value: T): void;
}

export function Choice<T extends string>({ label, value, options, onChange }: ChoiceProps<T>) {
  return (
    <label className="field field-short">
      {label}
      <select value={value} onChange={(event) => onChange(event.target.value as T)}>
        {(Object.entries(options) as [T, string][]).map(([key, text]) => <option key={key} value={key}>{text}</option>)}
      </select>
    </label>
  );
}

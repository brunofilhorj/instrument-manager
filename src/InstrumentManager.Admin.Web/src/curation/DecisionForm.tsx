import { useState, type FormEvent } from 'react';
import { formatValue, parseValue, valueKindOf, type ValueKind } from './claimValue';
import type { Issue, IssueDecision } from './types';

const InformValue = 'inform-value';

interface DecisionFormProps {
  issue: Issue;
  busy: boolean;
  onDecide(decision: IssueDecision): void;
}

/** Conflito de campo escolhe um claim ou informa um valor; o de identidade escolhe o instrumento. */
export function DecisionForm({ issue, busy, onDecide }: DecisionFormProps) {
  const [choice, setChoice] = useState('');
  const [raw, setRaw] = useState('');
  const [validTo, setValidTo] = useState('');
  const [error, setError] = useState<string | null>(null);
  const isField = issue.category === 'Field';
  const kind = valueKindOf(issue.claims);

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError(null);
    if (!isField) {
      onDecide({ targetInstrumentId: choice });
      return;
    }

    const validity = validTo ? { validTo } : {};
    if (choice !== InformValue) {
      onDecide({ claimId: choice, ...validity });
      return;
    }

    const parsed = parseValue(kind, raw);
    if (parsed.ok) onDecide({ value: parsed.value, ...validity });
    else setError(parsed.error);
  };

  return (
    <form className="panel decision" onSubmit={submit}>
      <fieldset>
        <legend className="panel-title">{isField ? 'Claims em disputa' : 'Instrumentos em disputa'}</legend>
        <div className="options">
          {issue.claims.map((claim) => (
            <label key={claim.claimId} className="option">
              <input
                type="radio"
                name="choice"
                value={claim.claimId}
                checked={choice === claim.claimId}
                onChange={() => setChoice(claim.claimId)}
              />
              <strong>{formatValue(claim.value)}</strong> <span>{claim.sourceId}</span>
            </label>
          ))}
          {isField && (
            <label className="option free">
              <input
                type="radio"
                name="choice"
                value={InformValue}
                checked={choice === InformValue}
                onChange={() => setChoice(InformValue)}
              />
              <span>Informar outro valor</span>
            </label>
          )}
        </div>
      </fieldset>
      {choice === InformValue && <ValueInput kind={kind} value={raw} onChange={setRaw} />}
      {isField && (
        <label className="field field-short">
          Válida até (opcional)
          {/* O Master compara a validade em UTC; uma data passada encerraria a issue sem efeito. */}
          <input
            type="date"
            value={validTo}
            min={new Date().toISOString().slice(0, 10)}
            onChange={(event) => setValidTo(event.target.value)}
          />
        </label>
      )}
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      <div className="actions">
        <button type="submit" className="primary" disabled={!choice || busy}>
          Decidir
        </button>
      </div>
    </form>
  );
}

function ValueInput({ kind, value, onChange }: { kind: ValueKind; value: string; onChange(value: string): void }) {
  if (kind === 'boolean')
    return (
      <label className="field field-short">
        Valor
        <select value={value} onChange={(event) => onChange(event.target.value)}>
          <option value="">Escolha</option>
          <option value="true">true</option>
          <option value="false">false</option>
        </select>
      </label>
    );

  if (kind === 'json')
    return (
      <label className="field">
        Valor em JSON
        <textarea rows={4} value={value} onChange={(event) => onChange(event.target.value)} />
      </label>
    );

  return (
    <label className="field field-short">
      Valor
      <input
        type={kind === 'date' ? 'date' : 'text'}
        inputMode={kind === 'number' ? 'decimal' : undefined}
        value={value}
        onChange={(event) => onChange(event.target.value)}
      />
    </label>
  );
}

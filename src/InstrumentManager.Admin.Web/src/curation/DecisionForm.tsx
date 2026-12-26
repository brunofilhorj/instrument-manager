import { useState, type FormEvent } from 'react';
import { formatValue, implausibleRange, parseValue, valueKindOf, type ValueKind } from './claimValue';
import { identifierLabel, incomingParty, knownInstruments, newCodes } from './identityParty';
import type { Issue, IssueDecision } from './types';

const InformValue = 'inform-value';
const NewInstrument = 'new-instrument';

interface DecisionFormProps {
  issue: Issue;
  busy: boolean;
  onDecide(decision: IssueDecision): void;
}

/** Conflito de campo escolhe um claim ou informa um valor; o de identidade escolhe o instrumento ou diz que é outro. */
export function DecisionForm({ issue, busy, onDecide }: DecisionFormProps) {
  const [choice, setChoice] = useState('');
  const [raw, setRaw] = useState('');
  const [validTo, setValidTo] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  const isField = issue.category === 'Field';
  const kind = valueKindOf(issue.claims);
  const informed = choice === InformValue ? parseValue(kind, raw) : null;
  const range = informed?.ok ? implausibleRange(issue.claims, informed.value) : null;

  const submit = (event: FormEvent) => {
    event.preventDefault();
    setError(null);
    if (!isField) {
      const seen = issue.quarantineId ? { quarantineId: issue.quarantineId } : {};
      onDecide(choice === NewInstrument ? { decision: 'CreateInstrument', ...seen } : { targetInstrumentId: choice, ...seen });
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
        <legend className="panel-title">{isField ? 'Claims em disputa' : 'De quem é a linha recebida?'}</legend>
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
              {isField ? (
                <>
                  <strong>{formatValue(claim.value)}</strong> <span>{claim.sourceId}</span>
                </>
              ) : (
                <InstrumentOption issue={issue} instrumentId={claim.claimId} />
              )}
            </label>
          ))}
          {issue.canCreateInstrument && (
            <label className="option free">
              <input
                type="radio"
                name="choice"
                value={NewInstrument}
                checked={choice === NewInstrument}
                onChange={() => setChoice(NewInstrument)}
              />
              <span>É outro instrumento (o próximo lote da fonte o cria)</span>
            </label>
          )}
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
      {choice === InformValue && (
        <ValueInput
          kind={kind}
          value={raw}
          onChange={(value) => {
            setRaw(value);
            setConfirmed(false);
          }}
        />
      )}
      {range && (
        <div className="notice" role="status">
          <p>
            O valor informado está longe dos claims em disputa ({formatValue(range.min)} a {formatValue(range.max)}).
            Confira se não sobrou ou faltou um dígito.
          </p>
          <label>
            <input type="checkbox" checked={confirmed} onChange={(event) => setConfirmed(event.target.checked)} /> Confirmo
            este valor
          </label>
        </div>
      )}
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
        <button type="submit" className="primary" disabled={!choice || busy || (range !== null && !confirmed)}>
          Decidir
        </button>
      </div>
    </form>
  );
}

/** O instrumento e o que ele passa a ter se for o escolhido. */
function InstrumentOption({ issue, instrumentId }: { issue: Issue; instrumentId: string }) {
  const party = knownInstruments(issue).find((known) => known.instrumentId === instrumentId)?.party;
  const incoming = incomingParty(issue);
  if (!party || !incoming) return <strong>{instrumentId}</strong>;
  const codes = newCodes(incoming, party);
  return (
    <>
      <strong>É {party.name ?? instrumentId}</strong>{' '}
      <span>
        {codes.length === 0
          ? 'Já tem todos os códigos recebidos.'
          : `Passa a ter também: ${codes.map(({ type, value }) => `${identifierLabel(type)} ${value}`).join(', ')}.`}
      </span>{' '}
      <span className="mono">{instrumentId}</span>
    </>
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

import { useState, type FormEvent, type ReactNode } from 'react';

interface ProposalShellProps {
  title: string;
  busy: boolean;
  /** O que falta ou não mudou no conteúdo ainda impede o envio. */
  blocked: boolean;
  children: ReactNode;
  /** `effectiveFrom` em ISO 8601 (UTC), ou `null` para valer na aprovação. */
  onSubmit(reason: string, effectiveFrom: string | null): void;
  onCancel(): void;
}

/** O que toda proposta do Registry tem: motivo, vigência opcional e envio para aprovação. */
export function ProposalShell({ title, busy, blocked, children, onSubmit, onCancel }: ProposalShellProps) {
  const [reason, setReason] = useState('');
  // Valor do `datetime-local`, no fuso do navegador.
  const [effectiveFrom, setEffectiveFrom] = useState('');
  const effectiveInPast = effectiveFrom !== '' && new Date(effectiveFrom).getTime() <= Date.now();

  const submit = (event: FormEvent) => {
    event.preventDefault();
    onSubmit(reason.trim(), effectiveFrom ? new Date(effectiveFrom).toISOString() : null);
  };

  return (
    <form className="panel decision" aria-label={title} onSubmit={submit}>
      <h2 className="panel-title">{title}</h2>
      {children}
      <label className="field">
        Motivo
        <textarea rows={3} required value={reason} onChange={(event) => setReason(event.target.value)} />
      </label>
      <label className="field field-short">
        Passa a valer em (opcional)
        <input
          type="datetime-local"
          value={effectiveFrom}
          min={toLocalInput(new Date())}
          onChange={(event) => setEffectiveFrom(event.target.value)}
        />
        <small>Vazio: vale assim que for aprovada. Com data, fica agendada depois da aprovação.</small>
      </label>
      {effectiveInPast && <p className="error">Escolha um momento no futuro ou deixe a vigência vazia.</p>}
      <div className="actions">
        <button type="submit" className="primary" disabled={busy || blocked || effectiveInPast || !reason.trim()}>
          Enviar para aprovação
        </button>
        <button type="button" onClick={onCancel}>Cancelar</button>
      </div>
    </form>
  );
}

/** `yyyy-MM-ddTHH:mm` no fuso do navegador, o formato do `datetime-local`. */
function toLocalInput(instant: Date): string {
  const local = new Date(instant.getTime() - instant.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 16);
}

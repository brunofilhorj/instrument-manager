import { useState } from 'react';

interface DismissButtonProps {
  /** O que acontece ao descartar. */
  effect: string;
  busy: boolean;
  onDismiss(): void;
}

/** Descartar não tem volta na API, então pede uma confirmação. */
export function DismissButton({ effect, busy, onDismiss }: DismissButtonProps) {
  const [confirming, setConfirming] = useState(false);
  if (!confirming)
    return (
      <div className="actions">
        <button type="button" onClick={() => setConfirming(true)}>Descartar</button>
        <small>{effect}</small>
      </div>
    );

  return (
    <div className="card confirm" role="group" aria-label="Confirmar descarte">
      <span>{effect}</span>
      <button type="button" className="danger" disabled={busy} onClick={onDismiss}>Confirmar descarte</button>
      <button type="button" onClick={() => setConfirming(false)}>Cancelar</button>
    </div>
  );
}

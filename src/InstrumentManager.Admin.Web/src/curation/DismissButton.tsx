import { useState } from 'react';

/** Descartar não tem volta na API, então pede uma confirmação. */
export function DismissButton({ busy, onDismiss }: { busy: boolean; onDismiss(): void }) {
  const [confirming, setConfirming] = useState(false);
  if (!confirming)
    return <button type="button" onClick={() => setConfirming(true)}>Descartar</button>;

  return (
    <div className="card confirm" role="group" aria-label="Confirmar descarte">
      <span>Descartar encerra a issue sem escolher um valor.</span>
      <button type="button" className="danger" disabled={busy} onClick={onDismiss}>Confirmar descarte</button>
      <button type="button" onClick={() => setConfirming(false)}>Cancelar</button>
    </div>
  );
}

import { useState, type FormEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { formatDateTime } from '../format';
import { PageHeader } from '../layout/PageHeader';
import { describeEvent } from './describe';
import { OriginLabels, TypeLabels } from './labels';
import { useEvents } from './queries';
import type { EventLogEntry } from './types';

const SourceProfilePrefix = 'SourceProfile/';

/**
 * Diário de eventos: o que o Registry registrou e o que passou pelos tópicos (lotes, conflitos, decisões,
 * mudanças de instrumento). Os filtros ficam na URL, como na fila de curadoria.
 */
export function EventsPage() {
  const [params, setParams] = useSearchParams();
  const filter = { origin: params.get('origin') ?? '', type: params.get('type') ?? '', q: params.get('q') ?? '' };
  const [text, setText] = useState(filter.q);
  const { data, error, isPending, fetchNextPage, hasNextPage, isFetchingNextPage, refetch, isRefetching } = useEvents(filter);
  const entries = data?.pages.flatMap((page) => page.items);

  const change = (values: Record<string, string>) =>
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        for (const [name, value] of Object.entries(values)) {
          if (value) next.set(name, value);
          else next.delete(name);
        }
        return next;
      },
      { replace: true },
    );

  const search = (event: FormEvent) => {
    event.preventDefault();
    change({ q: text.trim() });
  };

  return (
    <section className="page">
      <PageHeader title="Eventos" subtitle="O que mudou no Registry e o que passou pelos tópicos, do mais recente para o mais antigo.">
        <button type="button" onClick={() => void refetch()} disabled={isRefetching}>Atualizar</button>
      </PageHeader>
      <form className="panel filters" role="search" aria-label="Filtros dos eventos" onSubmit={search}>
        <label>
          Origem
          <select value={filter.origin} onChange={(event) => change({ origin: event.target.value })}>
            <option value="">Todas</option>
            {Object.entries(OriginLabels).map(([value, label]) => (
              <option key={value} value={value}>{label}</option>
            ))}
          </select>
        </label>
        <label>
          Tipo
          <select value={filter.type} onChange={(event) => change({ type: event.target.value })}>
            <option value="">Todos</option>
            {Object.entries(TypeLabels).map(([value, label]) => (
              <option key={value} value={value}>{label}</option>
            ))}
          </select>
        </label>
        <label className="grow">
          Texto
          <input
            type="search"
            value={text}
            placeholder="Código, arquivo, fonte, lote…"
            onChange={(event) => setText(event.target.value)}
          />
        </label>
        <button type="submit">Buscar</button>
      </form>
      {error && <p role="alert" className="error">{error.message}</p>}
      {isPending && <p>Carregando…</p>}
      {entries?.length === 0 && <p className="empty">Nenhum evento com estes filtros.</p>}
      {entries && entries.length > 0 && (
        <ol className="events" aria-label="Eventos">
          {entries.map((entry) => (
            <EventItem key={entry.id} entry={entry} onSearch={(value) => { setText(value); change({ q: value }); }} />
          ))}
        </ol>
      )}
      {hasNextPage && (
        <button type="button" onClick={() => void fetchNextPage()} disabled={isFetchingNextPage}>
          {isFetchingNextPage ? 'Carregando…' : 'Mais antigos'}
        </button>
      )}
    </section>
  );
}

function EventItem({ entry, onSearch }: { entry: EventLogEntry; onSearch(value: string): void }) {
  const { title, details, attention } = describeEvent(entry);
  return (
    <li className={`card event${attention ? ' attention' : ''}`}>
      <div className="event-meta">
        <time dateTime={entry.occurredAt}>{formatDateTime(entry.occurredAt)}</time>
        <span className="badge">{OriginLabels[entry.origin] ?? entry.origin}</span>
        <span className="mono">{entry.type}</span>
      </div>
      <p className="event-title">{title}</p>
      {details.length > 0 && (
        <ul className="event-details">
          {details.map((detail) => <li key={detail}>{detail}</li>)}
        </ul>
      )}
      <div className="event-meta">
        <SubjectLink subject={entry.subject} />
        {entry.correlationId && (
          <button type="button" className="link" onClick={() => onSearch(entry.correlationId ?? '')} title="Ver os eventos deste lote">
            Lote {entry.correlationId}
          </button>
        )}
      </div>
      <details>
        <summary>JSON</summary>
        <pre className="json">{JSON.stringify(entry.payload, null, 2)}</pre>
      </details>
    </li>
  );
}

/** O perfil de fonte tem tela; o resto mostra o identificador. */
function SubjectLink({ subject }: { subject: string }) {
  if (subject.startsWith(SourceProfilePrefix))
    return <Link to={`/sources/${encodeURIComponent(subject.slice(SourceProfilePrefix.length))}`}>{subject}</Link>;
  return <span className="mono">{subject}</span>;
}

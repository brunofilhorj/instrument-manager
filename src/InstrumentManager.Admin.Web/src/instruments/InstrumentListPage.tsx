import { useState, type FormEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { formatDate } from '../format';
import { PageHeader } from '../layout/PageHeader';
import { InstrumentKinds } from '../registry/profile';
import { mainCode, StatusLabels } from './fields';
import { useInstruments } from './queries';
import type { InstrumentSummary } from './types';

/** O que há no cadastro, uma linha por instrumento negociável. Os filtros ficam na URL, como nas outras listas. */
export function InstrumentListPage() {
  const [params, setParams] = useSearchParams();
  const filter = { q: params.get('q') ?? '', kind: params.get('kind') ?? '', status: params.get('status') ?? '' };
  const [text, setText] = useState(filter.q);
  const { data, error, isPending, fetchNextPage, hasNextPage, isFetchingNextPage } = useInstruments(filter);
  const instruments = data?.pages.flatMap((page) => page.items);

  const change = (name: string, value: string) =>
    setParams(
      (current) => {
        const next = new URLSearchParams(current);
        if (value) next.set(name, value);
        else next.delete(name);
        return next;
      },
      { replace: true },
    );

  const search = (event: FormEvent) => {
    event.preventDefault();
    change('q', text.trim());
  };

  return (
    <section className="page">
      <PageHeader title="Instrumentos" subtitle="O cadastro consolidado. Abra um instrumento para ver os campos, a origem de cada valor e o que está ligado a ele." />
      <form className="panel filters" role="search" aria-label="Filtros dos instrumentos" onSubmit={search}>
        <label className="grow">
          Texto
          <input
            type="search"
            value={text}
            placeholder="Nome, ticker, ISIN, código CETIP, emissor…"
            onChange={(event) => setText(event.target.value)}
          />
        </label>
        <label>
          Classe
          <select value={filter.kind} onChange={(event) => change('kind', event.target.value)}>
            <option value="">Todas</option>
            {InstrumentKinds.map((kind) => <option key={kind} value={kind}>{kind}</option>)}
          </select>
        </label>
        <label>
          Situação
          <select value={filter.status} onChange={(event) => change('status', event.target.value)}>
            <option value="">Sem pendentes</option>
            {Object.entries(StatusLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
          </select>
        </label>
        <button type="submit">Buscar</button>
      </form>
      {error && <p role="alert" className="error">{error.message}</p>}
      {isPending && <p>Carregando…</p>}
      {instruments?.length === 0 && <p className="empty">Nenhum instrumento com estes filtros.</p>}
      {instruments && instruments.length > 0 && <InstrumentTable instruments={instruments} />}
      {hasNextPage && (
        <button type="button" onClick={() => void fetchNextPage()} disabled={isFetchingNextPage}>
          {isFetchingNextPage ? 'Carregando…' : 'Mostrar mais'}
        </button>
      )}
    </section>
  );
}

function InstrumentTable({ instruments }: { instruments: InstrumentSummary[] }) {
  return (
    <div className="table-scroll card hoverable">
      <table>
        <thead>
          <tr>
            <th>Código</th>
            <th>Nome</th>
            <th>Classe</th>
            <th>ISIN</th>
            <th>Emissor</th>
            <th>Indexador</th>
            <th>Vencimento</th>
            <th>Situação</th>
          </tr>
        </thead>
        <tbody>
          {instruments.map((instrument) => (
            <tr key={instrument.instrumentId}>
              <td>
                <Link to={`/instruments/${instrument.instrumentId}`}>
                  {mainCode(instrument.aliases) ?? instrument.instrumentId}
                </Link>
              </td>
              <td>{instrument.name ?? '—'}</td>
              <td>{instrument.kind}</td>
              <td className="mono">{instrument.aliases.find(({ idType }) => idType === 'ISIN')?.idValue ?? '—'}</td>
              <td>
                {instrument.issuerName ?? '—'}
                {instrument.issuerCnpj && <small className="mono">{instrument.issuerCnpj}</small>}
              </td>
              <td>{instrument.indexer ?? '—'}</td>
              <td>{instrument.maturityDate ? formatDate(instrument.maturityDate) : '—'}</td>
              <td><span className={`badge instrument-${instrument.status}`}>{StatusLabels[instrument.status]}</span></td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

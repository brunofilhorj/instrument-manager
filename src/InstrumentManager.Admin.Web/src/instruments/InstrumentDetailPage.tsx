import type { ReactNode } from 'react';
import { Link, useParams } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { identifierLabel } from '../curation/identityParty';
import { StatusLabels as IssueStatusLabels, titleOf } from '../curation/labels';
import { useIssues } from '../curation/queries';
import { formatDate, formatDateTime } from '../format';
import { PageHeader } from '../layout/PageHeader';
import { Curation, Events } from '../sections';
import { mainCode, StatusLabels } from './fields';
import { FieldTable } from './FieldTable';
import { useInstrument, useProvenance } from './queries';
import type { AliasPeriod, Enrichment, Instrument, Provenance, RelatedInstrument } from './types';

export function InstrumentDetailPage() {
  const { instrumentId = '' } = useParams();
  return <InstrumentView key={instrumentId} instrumentId={instrumentId} />;
}

/** Tudo o que se liga ao instrumento: o consolidado vem da Query API e a origem dos valores, do Master. */
function InstrumentView({ instrumentId }: { instrumentId: string }) {
  const session = useSession();
  const { data: instrument, error, isPending } = useInstrument(instrumentId);
  const { data: provenance, error: provenanceError } = useProvenance(instrumentId);

  if (isPending) return <p>Carregando…</p>;
  if (!instrument)
    return (
      <section className="page">
        <BackLink />
        <p role="alert" className="error">{error?.message}</p>
      </section>
    );

  const currentAliases = provenance?.aliases.filter(({ validTo }) => validTo === null) ?? [];
  return (
    <section className="page">
      <BackLink />
      <PageHeader title={provenance?.name ?? instrumentId} subtitle={[mainCode(currentAliases), instrument.kind].filter(Boolean).join(' · ')}>
        <span className={`badge instrument-${instrument.status}`}>{StatusLabels[instrument.status]}</span>
      </PageHeader>
      <Attention instrument={instrument} />
      <div className="split">
        <div className="stack">
          {provenanceError && (
            <p role="alert" className="error">Não foi possível carregar os campos e a origem: {provenanceError.message}</p>
          )}
          {provenance && <FieldTable fields={provenance.fields} held={instrument.heldFields} />}
          {!provenance && !provenanceError && <p>Carregando os campos…</p>}
          <Enrichments byType={instrument.enrichments ?? {}} />
        </div>
        <div className="stack">
          <Summary instrument={instrument} provenance={provenance} />
          {provenance && <Paper provenance={provenance} />}
          {provenance && <Aliases aliases={provenance.aliases} />}
          {hasAnyRole(session, Curation.roles) && <Issues instrumentId={instrumentId} />}
          {hasAnyRole(session, Events.roles) && (
            <Link to={`${Events.path}?q=${encodeURIComponent(instrumentId)}`}>Ver os eventos deste instrumento</Link>
          )}
        </div>
      </div>
    </section>
  );
}

const BackLink = () => <Link to="/instruments" className="back">← Instrumentos</Link>;

function Attention({ instrument }: { instrument: Instrument }) {
  if (!instrument.isPending && instrument.heldFields.length === 0) return null;
  return (
    <div className="notice">
      {instrument.isPending && <p>Este instrumento ainda não foi publicado: há conflito em campo crítico à espera da curadoria.</p>}
      {instrument.heldFields.length > 0 && (
        <p>Retidos, com o valor anterior mantido: <span className="mono">{instrument.heldFields.join(', ')}</span></p>
      )}
    </div>
  );
}

function Summary({ instrument, provenance }: { instrument: Instrument; provenance: Provenance | undefined }) {
  return (
    <div className="card bar-navy stack">
      <h2>Resumo</h2>
      <dl className="facts">
        <Fact label="Id"><span className="mono">{instrument.instrumentId}</span></Fact>
        <Fact label="Classe">{instrument.kind}</Fact>
        <Fact label="Versão">{instrument.version === 0 ? 'Não publicado' : instrument.version}</Fact>
        {provenance?.segment && <Fact label="Segmento">{provenance.segment}</Fact>}
        {provenance?.market && <Fact label="Mercado">{provenance.market}</Fact>}
        {provenance?.currentLines.map((line) => (
          <Fact key={line.sourceSystem} label={`Linha (${line.sourceSystem})`}>
            <span className="mono">{line.lineId}</span>
            {line.reportedOn && <small> relatada em {formatDate(line.reportedOn)}</small>}
          </Fact>
        ))}
      </dl>
    </div>
  );
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  );
}

function Paper({ provenance: { security } }: { provenance: Provenance }) {
  return (
    <section className="card bar-navy stack" aria-labelledby="paper-title">
      <h2 id="paper-title">Papel (Security)</h2>
      {!security && <p>Sem papel associado: a fonte não informou o ISIN.</p>}
      {security && (
        <>
          <dl className="facts">
            <Fact label="ISIN"><span className="mono">{security.isin ?? '—'}</span></Fact>
            {security.shareClass && <Fact label="Espécie">{security.shareClass}</Fact>}
          </dl>
          <h3>Outros instrumentos do papel</h3>
          {security.otherInstruments.length === 0 && <p>Nenhum.</p>}
          {security.otherInstruments.length > 0 && (
            <ul className="links">
              {security.otherInstruments.map((other) => <Related key={other.instrumentId} instrument={other} />)}
            </ul>
          )}
        </>
      )}
    </section>
  );
}

function Related({ instrument }: { instrument: RelatedInstrument }) {
  const details = [instrument.name, instrument.market, StatusLabels[instrument.status]].filter(Boolean).join(' · ');
  return (
    <li>
      <Link to={`/instruments/${instrument.instrumentId}`}>{instrument.tickers.join(', ') || instrument.name}</Link>
      <small>{details}</small>
    </li>
  );
}

function Aliases({ aliases }: { aliases: AliasPeriod[] }) {
  return (
    <section className="card bar-navy stack" aria-labelledby="aliases-title">
      <h2 id="aliases-title">Identificadores</h2>
      {aliases.length === 0 && <p>Nenhum.</p>}
      <dl className="facts">
        {aliases.map((alias) => (
          <Fact key={`${alias.idType} ${alias.idValue} ${alias.sourceSystem} ${alias.validFrom}`} label={identifierLabel(alias.idType)}>
            <span className="mono">{alias.idValue}</span> <small>{describeAlias(alias)}</small>
          </Fact>
        ))}
      </dl>
    </section>
  );
}

const describeAlias = ({ sourceSystem, validFrom, validTo }: AliasPeriod) =>
  [sourceSystem, validFrom && `desde ${formatDate(validFrom)}`, validTo && `até ${formatDate(validTo)}`].filter(Boolean).join(' · ');

/** Só o curador lê a fila, então só ele vê as issues. */
function Issues({ instrumentId }: { instrumentId: string }) {
  const { data, error } = useIssues({ instrumentId });
  return (
    <section className="card bar-orange stack" aria-labelledby="issues-title">
      <h2 id="issues-title">Curadoria</h2>
      {error && <p role="alert" className="error">{error.message}</p>}
      {data?.length === 0 && <p>Nenhuma issue deste instrumento.</p>}
      {data && data.length > 0 && (
        <ul className="links">
          {data.map((issue) => (
            <li key={issue.issueId}>
              <Link to={`/issues/${issue.issueId}`}>{titleOf(issue)}</Link>{' '}
              <span className={`badge status-${issue.status}`}>{IssueStatusLabels[issue.status]}</span>
              <small>{formatDateTime(issue.openedAt)}</small>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function Enrichments({ byType }: { byType: Record<string, Enrichment[]> }) {
  const types = Object.entries(byType).filter(([, items]) => items.length > 0);
  return (
    <section className="panel" aria-labelledby="enrichments-title">
      <h2 id="enrichments-title" className="panel-title">Enriquecimentos</h2>
      {types.length === 0 && <p>Nenhum enriquecimento aplicado a este instrumento.</p>}
      {types.map(([type, items]) => (
        <div key={type} className="card stack">
          <h3>{type}</h3>
          {items.map((item) => (
            <div key={`${item.sourceId} ${item.itemKey}`}>
              <p>
                <strong>{item.itemKey}</strong>{' '}
                <small>{item.sourceId} · versão {item.version} · {formatDateTime(item.observedAt)}</small>
              </p>
              <pre className="json">{JSON.stringify(item.payload, null, 2)}</pre>
            </div>
          ))}
        </div>
      ))}
    </section>
  );
}

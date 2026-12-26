import { compareParties, incomingParty, knownInstruments, type Cell } from './identityParty';
import type { Issue } from './types';

/** What the source sent against the instruments in dispute, with the differences marked. */
export function IdentityComparison({ issue }: { issue: Issue }) {
  const incoming = incomingParty(issue);
  const known = knownInstruments(issue).flatMap(({ instrumentId, party }) => (party ? [{ instrumentId, party }] : []));
  if (!incoming || known.length === 0) return null;

  const rows = compareParties(incoming, known.map(({ party }) => party));
  return (
    <section className="card bar-orange stack" aria-labelledby="identity-title">
      <h2 id="identity-title">O que está em disputa</h2>
      <p>
        {known.length === 1
          ? 'A fonte mandou uma linha que parece ser do instrumento atual, mas não bate com ele em tudo. Ela ficou retida, e o cadastro não mudou.'
          : 'A fonte mandou uma linha que combina com mais de um instrumento. Ela ficou retida, e o cadastro não mudou.'}
      </p>
      <div className="table-scroll">
        <table className="identity">
          <thead>
            <tr>
              <th scope="col">Campo</th>
              {known.map(({ instrumentId, party }) => (
                <th scope="col" key={instrumentId}>Atual{known.length > 1 && `: ${party.name ?? instrumentId}`}</th>
              ))}
              <th scope="col">Recebido ({issue.claims[0]?.sourceId})</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.label}>
                <th scope="row">{row.label}</th>
                {row.known.map((cell, index) => <KnownCell key={known[index]!.instrumentId} cell={cell} />)}
                <td className={row.known.some((cell) => cell.same === false) ? 'differs' : undefined}>{row.incoming ?? '—'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

function KnownCell({ cell }: { cell: Cell }) {
  return (
    <td className={cell.same === false ? 'differs' : undefined}>
      {cell.value ?? '—'}
      {cell.others > 0 && <> <small>e mais {cell.others}</small></>}
      {cell.same !== null && <> <small className="verdict">{cell.same ? 'igual' : 'diferente'}</small></>}
    </td>
  );
}

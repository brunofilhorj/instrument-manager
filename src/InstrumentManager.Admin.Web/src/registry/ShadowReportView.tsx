import { formatValue } from '../curation/claimValue';
import { formatDateTime } from '../format';
import { useShadowReport } from './queries';
import type { ShadowDivergence } from './types';

export function ShadowReportView({ sourceId }: { sourceId: string }) {
  const { data, error, isPending } = useShadowReport(sourceId);
  return (
    <section className="card bar-orange stack" aria-labelledby="shadow-title">
      <h2 id="shadow-title">Relatório Shadow</h2>
      {isPending && <p>Carregando…</p>}
      {error && <p role="alert" className="error">{error.message}</p>}
      {data?.divergenceCount === 0 && <p>Nenhuma divergência registrada para esta fonte.</p>}
      {data && data.divergenceCount > 0 && (
        <>
          <dl className="facts">
            <div>
              <dt>Divergências</dt>
              <dd>{data.divergenceCount}</dd>
            </div>
            <div>
              <dt>Caminhos cobertos</dt>
              <dd>{data.coveredPaths.join(', ')}</dd>
            </div>
          </dl>
          {data.divergencesByPath.map(({ path, divergenceCount, divergences }) => (
            <details key={path}>
              <summary>{path} ({divergenceCount})</summary>
              <Divergences rows={divergences} />
            </details>
          ))}
        </>
      )}
      {data && (
        // O Quality só recebe o evento de divergência; o que ficou de fora dele é contado pelo Master.
        <p>
          <small>
            Entra aqui o caminho em que a fonte mudaria o valor ou o resultado, mesmo que só para confirmar o valor atual.
            Os que ela não trouxe estão na métrica master.shadow.coverage.
          </small>
        </p>
      )}
    </section>
  );
}

function Divergences({ rows }: { rows: ShadowDivergence[] }) {
  return (
    <div className="table-scroll">
      <table>
        <thead>
          <tr>
            <th>Instrumento</th>
            <th>Valor Active</th>
            <th>Valor Shadow</th>
            <th>Resultado com a fonte</th>
            <th>Detectada em</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row, index) => (
            <tr key={index}>
              <td className="mono">{row.instrumentId}</td>
              <td>{formatValue(row.activeValue)}</td>
              <td>{formatValue(row.shadowValue)}</td>
              <td>{row.outcome}</td>
              <td>{formatDateTime(row.detectedAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

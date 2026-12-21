import { Link } from 'react-router-dom';
import { useSources } from './queries';

export function SourceListPage() {
  const { data, error, isPending } = useSources();
  return (
    <section>
      <h1>Fontes</h1>
      {isPending && <p>Carregando…</p>}
      {error && <p role="alert" className="error">{error.message}</p>}
      {data?.length === 0 && <p>Nenhuma fonte no Registry.</p>}
      {data && data.length > 0 && (
        <div className="table-scroll card">
          <table>
            <thead>
              <tr>
                <th>Fonte</th>
                <th>Versão vigente</th>
              </tr>
            </thead>
            <tbody>
              {data.map((item) => (
                <tr key={item.itemId}>
                  <td><Link to={`/sources/${encodeURIComponent(item.key)}`}>{item.key}</Link></td>
                  <td>{item.activeVersion ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

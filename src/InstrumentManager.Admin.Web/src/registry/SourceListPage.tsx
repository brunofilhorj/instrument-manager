import { Link } from 'react-router-dom';
import { PageHeader } from '../layout/PageHeader';
import { useSources } from './queries';

export function SourceListPage() {
  const { data, error, isPending } = useSources();
  return (
    <section className="page">
      <PageHeader title="Fontes" subtitle="O que cada fonte pode alterar no cadastro, e em que modo." />
      {isPending && <p>Carregando…</p>}
      {error && <p role="alert" className="error">{error.message}</p>}
      {data?.length === 0 && <p className="empty">Nenhuma fonte no Registry.</p>}
      {data && data.length > 0 && (
        <div className="panel">
          <ul className="sources">
            {data.map((item) => (
              <li key={item.itemId} className="source">
                <Link to={`/sources/${encodeURIComponent(item.key)}`}>{item.key}</Link>
                <small>{item.activeVersion ? `Perfil vigente: versão ${item.activeVersion}` : 'Sem versão vigente'}</small>
              </li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}

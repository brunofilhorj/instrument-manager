import { formatDateTime } from '../format';
import { VersionStatusLabels } from './labels';
import type { RegistryVersion } from './types';

interface VersionHistoryProps {
  title?: string;
  versions: RegistryVersion[];
  canSubmit: boolean;
  busy: boolean;
  onSubmit(versionId: string): void;
}

export function VersionHistory({ title = 'Versões', versions, canSubmit, busy, onSubmit }: VersionHistoryProps) {
  return (
    <section className="card bar-navy stack" aria-label={title}>
      <h2>{title}</h2>
      <div className="table-scroll">
        <table>
          <thead>
            <tr>
              <th>Versão</th>
              <th>Situação</th>
              <th>Proposta</th>
              <th>Revisão</th>
            </tr>
          </thead>
          <tbody>
            {versions.toReversed().map((version) => (
              <tr key={version.versionId}>
                <td>{version.version}</td>
                <td>
                  <span className={`badge version-${version.status}`}>{VersionStatusLabels[version.status]}</span>
                  {version.effectiveFrom && <small>Vigência: {formatDateTime(version.effectiveFrom)}</small>}
                  {version.status === 'Draft' && canSubmit && (
                    <button type="button" disabled={busy} onClick={() => onSubmit(version.versionId)}>
                      Enviar versão {version.version}
                    </button>
                  )}
                </td>
                <td>
                  {version.reason}
                  <small>{version.author} · {formatDateTime(version.createdAt)}</small>
                </td>
                <td>
                  {version.approver ?? '—'}
                  {version.reviewReason && <small>{version.reviewReason}</small>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}

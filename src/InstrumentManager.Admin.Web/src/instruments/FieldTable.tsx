import { useId, useState } from 'react';
import { Link } from 'react-router-dom';
import { useSession } from '../auth/AuthProvider';
import { hasAnyRole } from '../auth/session';
import { formatDate, formatDateTime } from '../format';
import { Events } from '../sections';
import { currentValue, displayValue, groupFields } from './fields';
import type { FieldProvenance } from './types';

interface FieldTableProps {
  fields: FieldProvenance[];
  held: readonly string[];
}

/** Os valores vigentes por grupo. Cada linha abre o histórico e os claims do campo. */
export function FieldTable({ fields, held }: FieldTableProps) {
  if (fields.length === 0) return <p className="empty">Nenhuma fonte informou campos deste instrumento.</p>;
  return groupFields(fields).map((group) => (
    <section key={group.label} className="panel" aria-label={group.label}>
      <h2 className="panel-title">{group.label}</h2>
      <div className="table-scroll card">
        <table className="fields">
          <thead>
            <tr>
              <th>Campo</th>
              <th>Valor</th>
              <th>Fonte</th>
              <th>Vale desde</th>
              <th><span className="visually-hidden">Origem</span></th>
            </tr>
          </thead>
          <tbody>
            {group.fields.map((field) => (
              <FieldRows key={field.path} field={field} held={held.includes(field.path)} />
            ))}
          </tbody>
        </table>
      </div>
    </section>
  ));
}

function FieldRows({ field, held }: { field: FieldProvenance; held: boolean }) {
  const [open, setOpen] = useState(false);
  const originId = useId();
  const current = currentValue(field);
  const winner = field.claims.find(({ claimId }) => claimId === current?.winningClaimId);
  return (
    <>
      <tr>
        <td className="mono">{field.path}</td>
        <td>
          {current ? displayValue(current.value) : 'Sem valor vigente'}
          {held && <> <span className="badge status-Open">Retido</span></>}
        </td>
        <td>{winner?.sourceId ?? '—'}</td>
        <td>{current ? formatDate(current.validFrom) : '—'}</td>
        <td>
          <button
            type="button"
            className="link"
            aria-expanded={open}
            aria-controls={originId}
            aria-label={`Origem de ${field.path}`}
            onClick={() => setOpen(!open)}
          >
            {open ? 'Fechar' : 'Origem'}
          </button>
        </td>
      </tr>
      {open && (
        <tr id={originId} className="origin">
          <td colSpan={5}>
            <Claims field={field} winningClaimId={current?.winningClaimId} />
            <History field={field} />
          </td>
        </tr>
      )}
    </>
  );
}

function Claims({ field, winningClaimId }: { field: FieldProvenance; winningClaimId: string | undefined }) {
  const canReadEvents = hasAnyRole(useSession(), Events.roles);
  if (field.claims.length === 0) return <p>Nenhum claim visível para o seu papel.</p>;
  return (
    <>
      <h3>O que as fontes informaram</h3>
      <table aria-label={`Claims de ${field.path}`}>
        <thead>
          <tr>
            <th>Valor</th>
            <th>Fonte</th>
            <th>Observado em</th>
            <th>Lote</th>
          </tr>
        </thead>
        <tbody>
          {field.claims.map((claim) => (
            <tr key={claim.claimId}>
              <td>
                {displayValue(claim.value)}
                {claim.claimId === winningClaimId && <> <span className="badge status-Resolved">Vigente</span></>}
                {claim.revoked && <> <span className="badge">Revogado</span></>}
                {claim.validTo && <small>Válido até {formatDate(claim.validTo)}</small>}
              </td>
              <td>
                {claim.sourceId}
                {claim.mode === 'Shadow' && <> <span className="badge mode-Shadow">Shadow</span></>}
              </td>
              <td>{formatDateTime(claim.observedAt)}</td>
              <td className="mono batch">
                {claim.batchId && canReadEvents ? (
                  <Link to={`${Events.path}?q=${encodeURIComponent(claim.batchId)}`}>{claim.batchId}</Link>
                ) : (
                  claim.batchId ?? '—'
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {field.claimCount > field.claims.length && (
        <p><small>Mostrando {field.claims.length} de {field.claimCount} claims: os mais recentes e os que venceram.</small></p>
      )}
    </>
  );
}

function History({ field }: { field: FieldProvenance }) {
  const previous = field.history.filter(({ validTo }) => validTo !== null);
  if (previous.length === 0) return null;
  return (
    <>
      <h3>Valores anteriores</h3>
      <table aria-label={`Valores anteriores de ${field.path}`}>
        <thead>
          <tr>
            <th>Valor</th>
            <th>Valeu de</th>
            <th>Até</th>
            <th>Registrado em</th>
          </tr>
        </thead>
        <tbody>
          {previous.map((value) => (
            <tr key={`${value.validFrom} ${value.recordedAt}`}>
              <td>{displayValue(value.value)}</td>
              <td>{formatDate(value.validFrom)}</td>
              <td>{value.validTo && formatDate(value.validTo)}</td>
              <td>{formatDateTime(value.recordedAt)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </>
  );
}

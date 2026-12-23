import { CriticalityLabels } from '../curation/labels';
import { ApprovalModes, describeSources, Destinations, Shapes } from './enrichment';
import type { EnrichmentPolicy, EnrichmentType } from './types';

export function EnrichmentTypeView({ type }: { type: EnrichmentType }) {
  return (
    <>
      <dl className="facts">
        <Fact label="Forma" value={Shapes[type.shape]} />
        <Fact label="Destino" value={Destinations[type.destination]} />
        <Fact label="Criticidade" value={CriticalityLabels[type.criticality]} />
        <Fact label="Quem pode ler" value={type.audiences.join(', ') || 'Ninguém'} />
        <Fact
          label="Versões do schema"
          value={`${type.version}${type.previousSchema ? `, e ainda aceita a ${type.previousSchema.version}` : ''}`}
        />
      </dl>
      <pre className="json">{JSON.stringify(type.payloadSchema, null, 2)}</pre>
    </>
  );
}

function Fact({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt>{label}</dt>
      <dd>{value}</dd>
    </div>
  );
}

export function EnrichmentPolicyView({ policy }: { policy: EnrichmentPolicy }) {
  if (policy.rules.length === 0) return <p>Sem regras: tudo passa por aprovação, menos o encerramento.</p>;
  return (
    <div className="table-scroll">
      <table>
        <thead>
          <tr>
            <th>Fontes</th>
            <th>Classes</th>
            <th>Aprovação</th>
            <th>Encerramento</th>
          </tr>
        </thead>
        <tbody>
          {policy.rules.map((rule, index) => (
            <tr key={index}>
              <td>{describeSources(rule)}</td>
              <td>{rule.kinds.join(', ') || 'Todas as classes'}</td>
              <td>{ApprovalModes[rule.approval]}</td>
              <td>{ApprovalModes[rule.closeApproval ?? 'Automatic']}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

import type { JsonValue } from '../curation/types';
import { formatValue } from '../curation/claimValue';
import { partyOf } from '../curation/identityParty';
import { formatDateTime } from '../format';
import { SkipReasonLabels, TypeLabels } from './labels';
import type { EventLogEntry } from './types';

/** Como a linha aparece na tela: o título e, quando ajuda, linhas de detalhe. */
export interface EventDescription {
  title: string;
  details: string[];
  /** Algo que pede atenção (item barrado, conflito, rejeição). */
  attention: boolean;
}

type Payload = EventLogEntry['payload'];

const text = (value: JsonValue | undefined) => (value === undefined || value === null ? '' : formatValue(value));
const number = (value: JsonValue | undefined) => (typeof value === 'number' ? value : 0);
const list = (value: JsonValue | undefined) => (Array.isArray(value) ? value : []);
const plural = (count: number, one: string, many: string) => `${count} ${count === 1 ? one : many}`;

/** Resumo legível de cada tipo; um tipo desconhecido mostra só o nome. */
export function describeEvent(entry: EventLogEntry): EventDescription {
  const describe = Describers[entry.type];
  return describe ? describe(entry.payload, entry) : { title: TypeLabels[entry.type] ?? entry.type, details: [], attention: false };
}

const Describers: Record<string, (payload: Payload, entry: EventLogEntry) => EventDescription> = {
  'registry.seeded': (payload) => registry(payload, `carregada dos padrões do código`),
  'registry.proposed': (payload, entry) => registry(payload, `proposta por ${entry.actor}`, reason(payload)),
  'registry.submitted': (payload, entry) => registry(payload, `enviada para aprovação por ${entry.actor}`),
  'registry.approved': (payload, entry) =>
    registry(
      payload,
      `aprovada por ${entry.actor}`,
      [...reason(payload), ...(payload.effectiveFrom ? [`Passa a valer em ${formatDateTime(text(payload.effectiveFrom))}.`] : [])],
    ),
  'registry.rejected': (payload, entry) => ({ ...registry(payload, `rejeitada por ${entry.actor}`, reason(payload)), attention: true }),
  'registry.activated': (payload) => registry(payload, 'entrou em vigor'),
  'registry.superseded': (payload) => registry(payload, 'substituída', reason(payload)),
  'source.registered': (payload) => ({
    title: `Perfil da fonte ${text(payload.sourceId)} (versão ${text(payload.version)}) publicado para os hosts`,
    details: [],
    attention: false,
  }),
  'policy.changed': (payload) => ({
    title: `Política ${text(payload.kind)}/${text(payload.key)} (versão ${text(payload.version)}) publicada para os hosts`,
    details: [],
    attention: false,
  }),
  'ingest.batch-normalized': batch,
  'dq.conflict-detected': (payload) => ({
    title: `Conflito em ${text(payload.path)}${payload.instrumentKind ? ` (${text(payload.instrumentKind)})` : ''}`,
    details: [
      list(payload.claims)
        .map((claim) => (typeof claim === 'object' && claim && !Array.isArray(claim) ? `${partyOf(claim.value ?? null)?.name ?? text(claim.value)} de ${text(claim.sourceId)}` : ''))
        .join(' × '),
      text(payload.reason),
    ].filter(Boolean),
    attention: true,
  }),
  'dq.conflict-cleared': (payload) => ({
    title: `Conflito em ${text(payload.path)} deixou de existir`,
    details: [text(payload.reason)],
    attention: false,
  }),
  'dq.resolved': (payload) => ({
    title: `Decisão em ${text(payload.path)} por ${text(payload.decidedBy)}`,
    details: [
      DecisionLabels[text(payload.decision)] ?? text(payload.decision),
      ...(payload.value !== undefined && payload.value !== null ? [`Valor informado: ${text(payload.value)}`] : []),
      ...(payload.validTo ? [`Vale até ${text(payload.validTo)}`] : []),
      ...reason(payload),
    ],
    attention: false,
  }),
  'dq.shadow-divergence-detected': (payload) => ({
    title: `Divergência Shadow em ${text(payload.path)}`,
    details: [`${text(payload.sourceId)} traria ${text(payload.shadowValue)}; o valor atual é ${text(payload.activeValue)}.`],
    attention: false,
  }),
  'instrument.created': (payload) => ({ title: `Instrumento criado (versão ${text(payload.version)})`, details: [], attention: false }),
  'instrument.updated': (payload) => ({
    title: `Instrumento atualizado (versão ${text(payload.version)})`,
    details: list(payload.changes).map((change) =>
      typeof change === 'object' && change && !Array.isArray(change)
        ? `${text(change.path)}: ${text(change.old) || '—'} → ${text(change.new) || '—'} (${text(change.outcome)})`
        : '',
    ),
    attention: false,
  }),
  'instrument.status-changed': (payload) => ({
    title: `Status do instrumento: ${text(payload.from)} → ${text(payload.to)}`,
    details: [],
    attention: false,
  }),
};

const DecisionLabels: Record<string, string> = {
  ChooseClaim: 'Escolheu um claim',
  InformValue: 'Informou outro valor',
  AssignInstrument: 'Escolheu o instrumento',
  CreateInstrument: 'Disse que é outro instrumento',
  Dismiss: 'Descartou',
  Approve: 'Aprovou o item',
  Decline: 'Recusou o item',
};

// O título já diz o que aconteceu; a situação gravada na aprovação seria "aguardando vigência" mesmo quando a
// versão entra em vigor na hora (a ativação é a linha seguinte).
function registry(payload: Payload, what: string, details: string[] = []): EventDescription {
  return { title: `${text(payload.kind)}/${text(payload.key)}: versão ${text(payload.version)} ${what}`, details, attention: false };
}

const reason = (payload: Payload) => (payload.reason ? [`Motivo: ${text(payload.reason)}`] : []);

function batch(payload: Payload): EventDescription {
  const skipped = list(payload.skipped).filter(
    (group): group is { [key: string]: JsonValue } => typeof group === 'object' && group !== null && !Array.isArray(group),
  );
  const skippedCount = skipped.reduce((total, group) => total + number(group.count), 0);
  const enrichmentItems = number(payload.enrichmentItems);
  const title = [
    `Lote de ${text(payload.sourceId)}: ${plural(number(payload.candidates), 'candidate', 'candidates')}`,
    ...(enrichmentItems > 0 ? [plural(enrichmentItems, 'item de enriquecimento', 'itens de enriquecimento')] : []),
    ...(skippedCount > 0 ? [plural(skippedCount, 'item não publicado', 'itens não publicados')] : []),
  ].join(', ');
  const details = skipped.map((group) => {
    const kind = group.kind ? ` ${text(group.kind)}` : '';
    const examples = list(group.examples).map(text).join(', ');
    return `${number(group.count)}${kind}: ${SkipReasonLabels[text(group.reason)] ?? text(group.reason)}${examples ? ` (${examples})` : ''}`;
  });
  const version = payload.profileVersion;
  return {
    title,
    details: [...details, version ? `Perfil da fonte na versão ${text(version)}.` : 'Perfil da fonte: padrão do código.'],
    attention: skippedCount > 0,
  };
}

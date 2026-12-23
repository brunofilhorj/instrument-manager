import { expect, test } from 'vitest';
import { describeEvent } from './describe';
import type { EventLogEntry } from './types';

const entry = (type: string, payload: EventLogEntry['payload'], actor: string | null = null): EventLogEntry => ({
  id: 'id',
  origin: 'origin',
  type,
  subject: 'subject',
  occurredAt: '2026-12-21T21:00:00Z',
  correlationId: null,
  actor,
  payload,
});

test('a conflict lists the disputed values and asks for attention', () => {
  const description = describeEvent(
    entry('dq.conflict-detected', {
      path: 'fixedIncome.indexPercent',
      instrumentKind: 'CDB',
      reason: 'divergência',
      claims: [
        { claimId: 'a', sourceId: 'inoa', value: 110 },
        { claimId: 'b', sourceId: 'outro', value: 112 },
      ],
    }),
  );

  expect(description).toEqual({
    title: 'Conflito em fixedIncome.indexPercent (CDB)',
    details: ['110 de inoa × 112 de outro', 'divergência'],
    attention: true,
  });
});

test('a superseded version keeps the cancellation reason', () => {
  const description = describeEvent(
    entry('registry.superseded', {
      kind: 'SourceProfile',
      key: 'nelogica',
      version: 2,
      toStatus: 'Superseded',
      reason: 'Cancelada antes da vigência: a versão 3, mais nova, entrou em vigor.',
    }),
  );

  expect(description.title).toBe('SourceProfile/nelogica: versão 2 substituída');
  expect(description.details).toEqual(['Motivo: Cancelada antes da vigência: a versão 3, mais nova, entrou em vigor.']);
});

test('an informed decision shows the value and the batch without skips needs no attention', () => {
  expect(describeEvent(entry('dq.resolved', { path: 'p', decision: 'InformValue', decidedBy: 'curator', value: 110.5 })).details).toEqual([
    'Informou outro valor',
    'Valor informado: 110.5',
  ]);
  expect(describeEvent(entry('ingest.batch-normalized', { sourceId: 'inoa', candidates: 1, skipped: [], profileVersion: null }))).toEqual({
    title: 'Lote de inoa: 1 candidate',
    details: ['Perfil da fonte: padrão do código.'],
    attention: false,
  });
});

test('a batch counts its enrichment items', () => {
  const skipped = [{ reason: 'PendingReference', kind: null, count: 1, examples: ['analysis:A-1'] }];
  const description = describeEvent(entry('ingest.batch-normalized', { sourceId: 'x', candidates: 0, enrichmentItems: 2, skipped, profileVersion: 1 }));
  expect(description.title).toBe('Lote de x: 0 candidates, 2 itens de enriquecimento, 1 item não publicado');
  expect(description.details[0]).toBe('1: instrumento ainda não cadastrado (analysis:A-1)');
});

test('an unknown type shows its name', () => {
  expect(describeEvent(entry('price.updated', {})).title).toBe('price.updated');
});

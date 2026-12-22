import type { JsonValue } from '../curation/types';

/** Linha do diário: um envelope consumido de um tópico `im.*` ou uma linha da trilha do Registry. */
export interface EventLogEntry {
  id: string;
  /** O tópico, ou `registry` para a trilha do Registry. */
  origin: string;
  type: string;
  subject: string;
  occurredAt: string;
  correlationId: string | null;
  /** Só na trilha do Registry. */
  actor: string | null;
  payload: { [key: string]: JsonValue };
}

export interface EventLogPage {
  items: EventLogEntry[];
  nextCursor: string | null;
}

export interface EventFilter {
  origin: string;
  type: string;
  q: string;
}

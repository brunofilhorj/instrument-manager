import type { Role } from './auth/session';

export interface Section {
  path: string;
  label: string;
  roles: readonly Role[];
}

/** Itens do menu e papéis de cada área. A rota usa a mesma lista no `RequireRole`. */
export const Curation: Section = { path: '/issues', label: 'Curadoria', roles: ['curator'] };

export const Sources: Section = { path: '/sources', label: 'Fontes', roles: ['admin', 'approver', 'reader'] };
export const Enrichments: Section = { path: '/enrichments', label: 'Enriquecimentos', roles: ['admin', 'approver', 'reader'] };
/** Consulta do cadastro: todos os papéis internos. */
export const Instruments: Section = { path: '/instruments', label: 'Instrumentos', roles: ['reader', 'curator', 'approver', 'admin'] };
/** O `admin` acompanha o que propôs; só o `approver` revisa. */
export const Approvals: Section = { path: '/approvals', label: 'Aprovações', roles: ['approver', 'admin'] };

/** Diário de eventos (decisão 25): só o `admin`. */
export const Events: Section = { path: '/events', label: 'Eventos', roles: ['admin'] };

export const Sections: readonly Section[] = [Curation, Sources, Enrichments, Instruments, Approvals, Events];

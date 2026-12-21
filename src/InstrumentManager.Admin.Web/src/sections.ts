import type { Role } from './auth/session';

export interface Section {
  path: string;
  label: string;
  roles: readonly Role[];
}

/** Itens do menu e papéis de cada área. A rota usa a mesma lista no `RequireRole`. */
export const Curation: Section = { path: '/issues', label: 'Curadoria', roles: ['curator'] };

export const Sections: readonly Section[] = [Curation];

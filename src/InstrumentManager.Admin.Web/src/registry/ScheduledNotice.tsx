import { formatDateTime } from '../format';
import type { RegistryVersion } from './types';

interface ScheduledNoticeProps {
  versions: RegistryVersion[];
  /** Número da versão proposta. Sem ele, a proposta ainda será criada e fica com o maior número. */
  proposed?: number;
}

/** Aprovadas à espera da vigência. A Admin.Api cancela a agendada quando uma versão mais nova entra em vigor antes. */
export function ScheduledNotice({ versions, proposed = Infinity }: ScheduledNoticeProps) {
  return versions.map((version) => (
    <p key={version.versionId} className="notice">
      A versão {version.version} já está aprovada
      {version.effectiveFrom && ` e passa a valer em ${formatDateTime(version.effectiveFrom)}`}.{' '}
      {version.version < proposed
        ? 'Se esta mudança entrar em vigor antes, a agendada será cancelada.'
        : 'Ela é mais nova que esta proposta e a substitui quando entrar em vigor.'}
    </p>
  ));
}

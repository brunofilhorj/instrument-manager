import { formatDateTime } from '../format';
import type { RegistryVersion } from './types';

export function ProposedNotice({ version }: { version: RegistryVersion }) {
  return (
    <p role="status" className="success">
      Versão {version.version} enviada para aprovação. Outra pessoa precisa aprovar
      {version.effectiveFrom ? `; depois disso, passa a valer em ${formatDateTime(version.effectiveFrom)}.` : '.'}
    </p>
  );
}

import { formatDateTime } from '../format';
import type { RegistryVersion } from './types';

/** Versão aprovada com vigência futura: ao entrar, substitui o conteúdo inteiro, mesmo o aprovado depois dela. */
export function ScheduledNotice({ versions }: { versions: RegistryVersion[] }) {
  return versions.map((version) => (
    <p key={version.versionId} className="error">
      A versão {version.version} já está aprovada
      {version.effectiveFrom && ` e passa a valer em ${formatDateTime(version.effectiveFrom)}`}. Quando entrar em vigor,
      ela substitui o conteúdo inteiro e desfaz o que tiver mudado até lá.
    </p>
  ));
}

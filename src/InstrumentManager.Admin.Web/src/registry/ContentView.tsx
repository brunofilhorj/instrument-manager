import { asSourceProfile } from './profile';
import { ProfileView } from './ProfileView';
import type { RegistryVersion } from './types';

/** Conteúdo de uma versão: o perfil de fonte em tabela, os demais tipos em JSON. */
export function ContentView({ version }: { version: RegistryVersion }) {
  const profile = version.kind === 'SourceProfile' ? asSourceProfile(version.content) : null;
  return profile ? (
    <ProfileView profile={profile} />
  ) : (
    <pre className="json">{JSON.stringify(version.content, null, 2)}</pre>
  );
}

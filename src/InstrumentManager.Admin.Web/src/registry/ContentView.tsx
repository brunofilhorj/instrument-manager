import { asEnrichmentPolicy, asEnrichmentType } from './enrichment';
import { EnrichmentPolicyView, EnrichmentTypeView } from './EnrichmentView';
import { asSourceProfile } from './profile';
import { ProfileView } from './ProfileView';
import type { RegistryVersion } from './types';

/** Conteúdo de uma versão: o que a tela sabe ler vem formatado, e o resto em JSON. */
export function ContentView({ version }: { version: RegistryVersion }) {
  return formatted(version) ?? <pre className="json">{JSON.stringify(version.content, null, 2)}</pre>;
}

function formatted({ kind, content }: RegistryVersion) {
  if (kind === 'SourceProfile') {
    const profile = asSourceProfile(content);
    return profile && <ProfileView profile={profile} />;
  }
  if (kind === 'EnrichmentType') {
    const type = asEnrichmentType(content);
    return type && <EnrichmentTypeView type={type} />;
  }
  if (kind === 'EnrichmentPolicy') {
    const policy = asEnrichmentPolicy(content);
    return policy && <EnrichmentPolicyView policy={policy} />;
  }
  return null;
}

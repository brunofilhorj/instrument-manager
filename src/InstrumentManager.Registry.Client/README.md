# InstrumentManager.Registry.Client

Leitura da configuração ativa do Registry pelos hosts, com fallback seguro. O desenho está na decisão 11 do [design da Fase 1](../../.kiro/specs/fase-1-confianca/design.md) e em [`docs/spec/10-infra-e-configuracao.md`](../../docs/spec/10-infra-e-configuracao.md) (Cliente do Registry).

## Quando usar

Sempre que um host precisa de um perfil de fonte, da política de campo, do SLA de curadoria ou da retenção. O host injeta `IRegistryConfig<T>` e lê `Current` a cada uso.

## Quando não usar

Não para propor ou aprovar configuração: isso é o Admin.Api. Não guarde `Current` num campo: o valor muda quando uma versão nova é publicada.

## Como funciona

- **Subida:** o `RegistryClientWorker` carrega cada item antes de o host seguir, em cascata: Registry (`GET /registry/items/{kind}/{key}/active`) → última versão carregada (cópia local) → padrão do código (`RegistryDefaults`).
- **Cópia local:** toda versão vinda do Registry, pela API ou por evento, é gravada em `<LocalCopyDirectory>/<Kind>.<Key>.json`.
- **Reload:** com o Kafka, um consumidor do `im.admin.v1` aplica o `source.registered` ou o `policy.changed` do item, que já traz a configuração completa. Versão igual ou mais antiga que a em uso é ignorada.
- **Aviso de versão nova:** cada `IRegistryConfigObserver<T>` registrado no host é chamado quando o item passa a usar outra versão (carga da subida, retentativa ou evento), já com `Current` trocado. É o jeito de reagir a uma mudança sem um segundo consumidor do `im.admin.v1`: o observador só sinaliza, e o trabalho demorado fica num serviço de fundo do host (o Master recalcula o cadastro assim quando muda a política de campo).
- **Coleção:** `IRegistryCollection<T>` cuida de todos os itens de um tipo. Lista as chaves na subida (`GET /registry/items`; sem o Admin.Api, as cópias locais e os padrões do código) e ganha um item quando chega um evento com chave desconhecida. Cada item tem o mesmo fallback e a mesma regra de versão.
- **Retentativa:** enquanto algum item estiver no fallback, ou a lista de uma coleção estiver incompleta, o Registry é consultado de novo a cada `RetryInterval`.
- **Observabilidade:** logs de cada troca (aviso quando no fallback) e a métrica `im.registry.config_origin` (meter `InstrumentManager.Registry.Client`), valor 1 com `kind`, `key` e `origin` (`Registry`, `LocalCopy`, `CodeDefault`).

## Exemplo

```csharp
builder.Services
    .AddRegistryClient(
        new RegistryClientOptions
        {
            BaseAddress = new Uri("http://admin-api:8080/"),
            LocalCopyDirectory = "/var/lib/instrument-manager/registry",
            TokenEndpoint = new Uri("http://admin-api:8080/local/token"),
            ClientId = "im-registry",
            ClientSecret = "local-registry-secret",
        },
        KafkaOptions.From(builder.Configuration.GetSection("Normalizer:Kafka")))
    .AddRegistryCollection(RegistryItems.SourceProfiles(builder.Environment.EnvironmentName))
    .AddRegistryConfig(RegistryItems.FieldPolicySet);

// No consumidor:
public sealed class Something(IRegistryConfig<FieldPolicySet> policy)
{
    public FieldPolicy PolicyFor(string kind, string path) => policy.Current.Document.PolicyFor(kind, path);
}
```

Nos hosts, a seção de configuração vira opções com `RegistryClientOptions.From(section)`; sem `BaseAddress` o resultado é `null`, e o host registra cada item com `AddRegistryCodeDefault(item)` e cada coleção com `AddRegistryCollectionCodeDefault(set)` (fixos no padrão do código, sem HTTP nem Kafka). O Master e o Normalizer fazem assim (seções `Master:Registry` e `Normalizer:Registry`).

Para os perfis de fonte, injete `IRegistryCollection<SourceProfile>` e busque com `Find(sourceId)` a cada uso; `null` quer dizer fonte sem perfil. Os tipos e as políticas de enriquecimento funcionam igual, com `RegistryItems.EnrichmentTypes` e `RegistryItems.EnrichmentPolicies`, buscados pelo nome do tipo.

Os testes ficam em `tests/InstrumentManager.Integration.Tests/RegistryClient`: fallback e versões sem contêiner, leitura do Admin.Api real e reload pelo Kafka.

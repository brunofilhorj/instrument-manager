# InstrumentManager.Normalizer

Worker que transforma o lote bruto em claims canônicos e resolve a identidade. Consome `raw.stored`, aplica o `IInstrumentMapper` do formato e publica `instrument.candidate`. O candidate vai pela `candidate_inbox` ou pelo Kafka (`Normalizer:CandidateTransport`), com o identificador preferencial como chave.

Na Fase 0 a resolução de aliases mora aqui: cascata, índice único parcial e a regra de quem pode criar instrumento. O desenho está em [`docs/spec/03-identidade.md`](../../docs/spec/03-identidade.md). Na subida o Normalizer aplica `schema_migrations` e `normalizer_schema_migrations`; o Master espera essas versões. Com o candidate no Kafka, o Normalizer também consome `dq.resolved` de identidade: atribui o alias ao instrumento escolhido (fechando a vigência do anterior) ou descarta, e marca a quarentena com a issue. Nada é mesclado sem essa decisão.

## Quando usar

Depois do Landing, antes do Master. É o único passo que entende o formato da fonte, via `InstrumentManager.Sources`.

## Quando não usar

Não escolha o valor consolidado. Dois identificadores apontando para instrumentos diferentes vão para quarentena. Não crie instrumento a partir de preço ou de faceta: sem match, a referência fica pendente.

## Componentes

O host é um `BackgroundService` que referencia Contracts, Domain e Sources. O miolo é o mapeador mais o resolvedor.

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
```

```csharp
await foreach (var claimSet in mapper.MapAsync(raw, cancellationToken))
{
    var resolution = await identity.ResolveAsync(claimSet.Identifiers, sourceId, cancellationToken);

    if (resolution.Status is IdentityStatus.Matched or IdentityStatus.Created)
    {
        await publisher.PublishCandidateAsync(resolution.InstrumentId, claimSet, cancellationToken);
    }
}
```

A ordem da cascata começa pelos identificadores de linha (`B3_SECURITY_ID`, `CETIP_CODE`, `SELIC_CODE`), passa pelo ISIN desambiguado pelo ticker e só então usa ticker e hash sintético. ENBR3 e ENBR3F compartilham o ISIN e continuam sendo dois instrumentos.

## Configuração do Registry

O perfil do Inoa (`SourceProfile`) vem do Registry pelo `InstrumentManager.Registry.Client` e fica disponível como `[FromKeyedServices("inoa")] IRegistryConfig<SourceProfile>`; o `CandidateProcessor` aplica `ScopeDecider` por classe e caminho, descartando Off e marcando os claims Shadow. A seção é `Normalizer:Registry`, com as mesmas chaves do Master (`BaseAddress`, `LocalCopyDirectory` e os opcionais). Sem `BaseAddress`, vale o perfil do código (Inoa Active nas seis classes da Fase 0). Com `Normalizer:CandidateTransport=Kafka`, as versões novas chegam pelo `im.admin.v1`.

O `Worker` de hoje é o template do Worker Service e ainda não consome `raw.stored`.

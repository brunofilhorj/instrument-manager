# InstrumentManager.Normalizer

Módulo da aplicação [`worker`](../InstrumentManager.Worker/README.md). As chaves `Normalizer:*` abaixo valem com o módulo sozinho; na aplicação, as comuns vêm de `Shared:*`.

Worker que transforma o lote bruto em claims canônicos e resolve a identidade. Consome `raw.stored`, aplica o `IInstrumentMapper` do formato e publica `instrument.candidate`. O candidate vai pela `candidate_inbox` ou pelo Kafka (`Normalizer:CandidateTransport`), com o identificador preferencial como chave.

Na Fase 0 a resolução de aliases mora aqui: cascata, índice único parcial e a regra de quem pode criar instrumento. O desenho está em [`docs/spec/03-identidade.md`](../../docs/spec/03-identidade.md). Na subida o Normalizer aplica `schema_migrations` e `normalizer_schema_migrations`; o Master espera essas versões. Cada diário tem uma migração só, alterada no lugar antes da produção; se o banco foi criado por outro SQL, o host não sobe (ver [`InstrumentManager.Persistence`](../InstrumentManager.Persistence/README.md)). Com o candidate no Kafka, o Normalizer também consome `dq.resolved` de identidade: atribui o alias ao instrumento escolhido (fechando a vigência do anterior) ou descarta, e marca a quarentena com a issue. Nada é mesclado sem essa decisão.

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
foreach (var claimSet in mappers.Require(raw.Format).Map(raw, today).ClaimSets())
{
    var resolution = await identity.ResolveAsync(claimSet.Identifiers, sourceId, cancellationToken);

    if (resolution.Status is IdentityStatus.Matched or IdentityStatus.Created)
    {
        await publisher.PublishCandidateAsync(resolution.InstrumentId, claimSet, cancellationToken);
    }
}
```

A ordem da cascata começa pelos identificadores de linha (`B3_SECURITY_ID`, `CETIP_CODE`, `SELIC_CODE`), passa pelo ISIN desambiguado pelo ticker e só então usa ticker e hash sintético. ENBR3 e ENBR3F compartilham o ISIN e continuam sendo dois instrumentos. Um `B3_SECURITY_ID` novo com o mesmo ticker e ISIN é o mesmo instrumento, e só a linha vigente vira candidate (`docs/spec/03-identidade.md`, ajuste 13).

## Configuração do Registry

Os perfis de todas as fontes (`SourceProfile`) vêm do Registry pelo `InstrumentManager.Registry.Client`, como `IRegistryCollection<SourceProfile>`, e são buscados pelo `SourceId` do lote. Fonte nova só precisa do perfil aprovado; lote de fonte sem perfil falha e vai para a quarentena. O `CandidateProcessor` aplica `ScopeDecider` por classe e caminho, descartando Off e marcando os claims Shadow. A seção é `Normalizer:Registry`, com as mesmas chaves do Master (`BaseAddress`, `LocalCopyDirectory` e os opcionais). Sem `BaseAddress`, vale o perfil do código (Inoa Active em ações, units, BDRs, FIIs, ETFs e renda fixa). Com `Normalizer:CandidateTransport=Kafka`, as versões novas chegam pelo `im.admin.v1`.

`AliasTypes` lista os tipos de identificador que a fonte pode acrescentar a um instrumento que já existe. Sem o campo, só fonte que cria instrumento acrescenta. Um código novo de tipo não permitido é ignorado, sem impedir o vínculo, e conta em `normalizer.aliases.ignored` (`source.id`, `alias.type`).

Cada lote processado gera um `ingest.batch-normalized` (decisão 26 do [design da Fase 1](../../.kiro/specs/fase-1-confianca/design.md)): quantos candidates saíram e os itens que não saíram, agrupados por motivo (`ScopeOff`, `MapperOutOfScope`, `Unmapped`, `Quarantined`, `UnregisteredType`, `PendingReference`, `SupersededLine`) e classe, com exemplos e a versão do perfil em uso. O resumo entra na `normalizer_outbox` na mesma transação que marca o lote em `normalizer_processed`, e o dreno o publica no `im.ingest.v1` (ou no log, sem Kafka). É assim que a tela Eventos da Admin.Web mostra o que o escopo barrou.

## Enriquecimento

Item de enriquecimento não vira candidate. O `EnrichmentProcessor` confere se o tipo está registrado e se o perfil da fonte o libera, acha os instrumentos citados sem criar nenhum e grava `enrichment.received` na `normalizer_outbox`, que sai no `im.enrichment.received.v1`. O conteúdo não é validado aqui.

- Referência obrigatória sem instrumento segura o item em `pending_references`, com o motivo `PendingReference` no resumo do lote. A opcional segue sem instrumento e é publicada de novo quando ele aparece.
- O `PendingReferencePump` tenta de novo quando chega um alias citado pelo item. Passado o prazo do perfil, abre issue (`docs/spec/03-identidade.md`, ajuste 10).
- Referência ambígua vai para a quarentena.
- Fonte em `Off` para o tipo ou para a classe do instrumento descarta o item, sem acrescentar alias.

O que não segue conta em `normalizer.enrichment.discarded` (`source.id`, `enrichment.type`, `reason`).

## Lote que falha

A falha de um lote não trava os seguintes. Ela fica em `normalizer_attempt` (tentativas, próxima tentativa e último erro) e o lote volta depois de 30 s, 1 min, 2 min e 4 min. Na quinta falha, vai para quarentena: `next_attempt_at` fica nulo e ele não volta sozinho. `Normalizer:Retry:MaxAttempts` (padrão 5) e `Normalizer:Retry:InitialDelay` (padrão `00:00:30`) mudam o ciclo; a espera dobra a cada falha, até uma hora.

Corrigida a causa, o comando devolve o lote à fila com as tentativas zeradas:

```bash
docker compose exec worker dotnet InstrumentManager.Worker.dll retry --batch <id>
```

As métricas `normalizer.batches.retrying` e `normalizer.batches.quarantined` contam os lotes em cada situação. O motivo está em `last_error` e no log.

Item com dado inválido (sem identificador, sem nome, valor que o PostgreSQL recusa) não derruba o lote: só ele é recusado, como `Unmapped`, com o motivo no resumo. Falha que pode ser de infraestrutura nunca recusa item, repete o lote. Por isso uma queda do Kafka mais longa que o ciclo de tentativas leva os lotes pendentes à quarentena, e cada um precisa do `retry`. Banco fora do ar não consome tentativa.

O `Worker` de hoje é o template do Worker Service e ainda não consome `raw.stored`.

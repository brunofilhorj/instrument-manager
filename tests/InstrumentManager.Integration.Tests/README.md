# InstrumentManager.Integration.Tests

Testes do caminho da Fase 0: Landing, Normalizer, Master e Query API. Referencia os quatro hosts.

Critério de saída: o cadastro fica consultável por `instrument_id` e por alias, com histórico, e um replay a partir do Landing reproduz o mesmo consolidado.

## Quando usar

Quando a regra atravessa mais de um módulo: lote bruto gravado, claims emitidos, survivorship persistida e leitura na Query API.

## Quando não usar

Não substitua o teste puro do `ISurvivorshipEngine` nem o do mapeador. Esses ficam em `Domain.Tests` e `Sources.Tests` e rodam sem os hosts.

## Exemplo

O `PhaseZeroExitCriteriaTests` é o teste de referência: grava os samples de `samples/inoa/` no Landing, drena o Normalizer, aplica os candidates no Master e consulta a Query API.

```csharp
[Fact]
public async Task ReplayFromLanding_ReproducesTheSameConsolidatedView()
{
    await IngestSamplesAsync();
    var viewsBefore = await ConsolidatedViewsAsync(client);

    var reprojector = ReprojectCommand.Create(MasterConfiguration());
    foreach (var (batchId, _) in LandedBatches)
        await reprojector.ReplayBatchAsync(batchId, null, CancellationToken.None);

    Assert.Equal(viewsBefore, await ConsolidatedViewsAsync(client));
}
```

O `ApplicationsTests` sobe as duas aplicações implantadas (`worker` e `api`) e confere que os módulos convivem no mesmo processo.

Os testes usam PostgreSQL, Kafka e S3 (LocalStack) do Testcontainers, então o Docker precisa estar rodando. Quem conta linhas do banco inteiro usa `PostgresFixture.CreateIsolatedDatabaseAsync` para não enxergar o que outras classes da coleção gravaram.

# InstrumentManager.Integration.Tests

Testes do caminho da Fase 0: Landing, Normalizer, Master e Query API. Referencia os quatro hosts.

Critério de saída: o cadastro fica consultável por `instrument_id` e por alias, com histórico, e um replay a partir do Landing reproduz o mesmo consolidado.

## Quando usar

Quando a regra atravessa mais de um host: lote bruto gravado, claims emitidos, survivorship persistida e leitura na Query API.

## Quando não usar

Não substitua o teste puro do `ISurvivorshipEngine` nem o do mapeador. Esses ficam em `Domain.Tests` e `Sources.Tests` e rodam sem os hosts.

## Exemplo

```csharp
[Fact]
public async Task Replay_do_landing_consulta_o_mesmo_instrumento_pelo_ticker()
{
    await pipeline.ReplayAsync("samples/inoa/equities.json");

    var byTicker = await query.GetByAliasAsync("TICKER", "ENBR3F");
    var byId = await query.GetByIdAsync(byTicker.InstrumentId);

    Assert.Equal(byTicker.Version, byId.Version);
    Assert.Equal("BRENBRACNOR2", byId.Isin);
}
```

O projeto hoje tem `UnitTest1.Scaffold_compiles`, só para a fronteira compilar.

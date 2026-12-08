# InstrumentManager.Domain.Tests

Testes do engine de survivorship e das regras de identidade que moram no Domain. xUnit. Sem banco e sem relógio de parede escondido: `AsOf` entra no `ResolveInput`.

Os casos estão em [`docs/spec/04-survivorship.md`](../../docs/spec/04-survivorship.md).

## Quando usar

Para travar uma decisão pura: corroboração, override, `Held` em campo crítico, `Pending` em instrumento novo, termo de renda fixa imutável depois da emissão.

## Quando não usar

Não suba PostgreSQL nem Kafka aqui. O caminho Landing até a Query API fica em `InstrumentManager.Integration.Tests`.

## Exemplo

```csharp
[Fact]
public void Divergencia_em_campo_critico_mantem_o_valor_atual()
{
    var result = engine.Resolve(new ResolveInput(
        instrumentId, "maturity", claims, current, criticalPolicy, asOf));

    Assert.Equal(ResolutionOutcome.Held, result.Outcome);
    Assert.NotNull(result.Conflict);
}
```

`CanonicalRecordsTests` cobre imutabilidade, igualdade e o JSON versionado das extensões. `SurvivorshipSpecTests` trava os 13 casos de [`docs/spec/04-survivorship.md`](../../docs/spec/04-survivorship.md).

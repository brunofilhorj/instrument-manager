# InstrumentManager.Domain

Modelo canônico, identidade e survivorship. Funções puras: a mesma entrada produz a mesma saída, sem I/O. O Master carrega claims e política, chama o engine e persiste o resultado.

Os records canônicos (`Instrument`, `Security`, `ClaimRecord`, `ResolvedField`, `NormalizedIdentifier`, `InstrumentKind` e as extensões `EquityExtension`, `FixedIncomeExtension`, `FundExtension`) moram neste assembly, sem I/O. O contrato do engine abaixo é o de [`docs/spec/04-survivorship.md`](../../docs/spec/04-survivorship.md).

## Quando usar

Para decidir o valor de um campo a partir dos claims, ou para representar o instrumento, o alias e o campo resolvido com os dois relógios (`ValidFrom`/`ValidTo` e `RecordedAt`).

## Quando não usar

Não abra conexão, não publique evento e não leia o formato do Inoa ou da Nelogica. Datas de calendário são `DateOnly`. Dinheiro e taxa são `decimal`.

## Componentes

`ISurvivorshipEngine.Resolve` escolhe um resultado por campo. Campo crítico em divergência fica `Held` (mantém o valor atual) ou `Pending` (instrumento novo, sem publicar). Termo de renda fixa depois da emissão é imutável e também cai em `Held`.

```csharp
public sealed record FieldPolicy(
    string Path, Criticality Criticality, IReadOnlyList<string> SourceOrder,
    TimeSpan? MaxAge, double MinConfidence, Tolerance? Tolerance, SurvivorshipStrategy Strategy);

public sealed record ResolveInput(
    string InstrumentId, string Path, IReadOnlyList<ClaimRecord> Claims,
    ResolvedField? Current, FieldPolicy Policy, DateTimeOffset AsOf);

public sealed record ResolutionResult(
    ResolutionOutcome Outcome, ResolvedField? Next,
    IReadOnlyList<string> WinningClaimIds, IReadOnlyList<string> LosingClaimIds,
    ConflictInfo? Conflict);

public interface ISurvivorshipEngine
{
    ResolutionResult Resolve(ResolveInput input);
}
```

```csharp
var result = engine.Resolve(new ResolveInput(
    instrumentId, "maturity", claims, current, policy, asOf));

if (result.Outcome is ResolutionOutcome.Held or ResolutionOutcome.Pending)
{
    // o valor publicado não muda; o conflito segue para curadoria
}
```

A identidade não é o ISIN. `instrument_id` é um UUID v7 da linha negociável. ENBR3 e ENBR3F compartilham o ISIN e são instrumentos diferentes. A cascata e a tabela `Instrument_Aliases` estão em [`docs/spec/03-identidade.md`](../../docs/spec/03-identidade.md). Só fonte de cadastro cria instrumento.

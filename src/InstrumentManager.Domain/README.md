# InstrumentManager.Domain

Modelo canônico, identidade e survivorship. Funções puras: a mesma entrada produz a mesma saída, sem I/O. O Master carrega claims e política, chama o engine e persiste o resultado.

Os records canônicos (`Instrument`, `Security`, `ClaimRecord`, `ResolvedField`, `NormalizedIdentifier`, `InstrumentKind` e as extensões `EquityExtension`, `FixedIncomeExtension`, `FundExtension`) moram neste assembly, sem I/O. O contrato do engine abaixo é o de [`docs/spec/04-survivorship.md`](../../docs/spec/04-survivorship.md).

## Quando usar

Para decidir o valor de um campo a partir dos claims, ou para representar o instrumento, o alias e o campo resolvido com os dois relógios (`ValidFrom`/`ValidTo` e `RecordedAt`).

## Quando não usar

Não abra conexão, não publique evento e não leia o formato do Inoa ou da Nelogica. Datas de calendário são `DateOnly`. Dinheiro e taxa são `decimal`.

## Componentes

`ISurvivorshipEngine.Resolve` escolhe um resultado por campo. Campo crítico em divergência fica `Held` (mantém o valor atual) ou `Pending` (instrumento novo, sem publicar). Termo de renda fixa depois da emissão é imutável e também cai em `Held`. `KindResolver` combina `cfiCode`, `consolidatedAssetCode` e `instrumentCategory`. Em `Debt`, a classe sai do `type`, e o `ipnCategory` só confere: contradição vai para a quarentena, e `type` ausente ou desconhecido é recusado. Nas outras classes, sinais que não fecham num kind único são recusados.

`FieldPolicy` fica em Contracts. O engine devolve `ResolutionResult`: o outcome, o próximo `ResolvedField` (nulo quando nada deve ser gravado) e os claims vencedores, perdedores e vencidos pelo frescor.

```csharp
var result = engine.Resolve(new ResolveInput(
    instrumentId, "fixedIncome.maturity", claims, current, policy, asOf));

if (result.Outcome is ResolutionOutcome.Held or ResolutionOutcome.Pending)
{
    // o valor publicado não muda; o conflito segue para curadoria
}
```

Para enriquecimento, `ScopeDecider.DecideEnrichment` dá o modo da fonte, `EnrichmentPolicy.ApprovalFor` a aprovação exigida e `EnrichmentDecider.Decide` o que fazer com o item validado. `EnrichmentStates` guarda as transições permitidas. `EnrichmentType.SchemaOf(versão)` devolve o schema já compilado, e `Check` lista os problemas do conteúdo com o caminho de cada um.

A identidade não é o ISIN. `instrument_id` é um UUID v7 da linha negociável. ENBR3 e ENBR3F compartilham o ISIN e são instrumentos diferentes. A cascata e a tabela `Instrument_Aliases` estão em [`docs/spec/03-identidade.md`](../../docs/spec/03-identidade.md). Só fonte de cadastro cria instrumento.

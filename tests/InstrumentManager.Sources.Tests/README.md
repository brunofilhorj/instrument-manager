# InstrumentManager.Sources.Tests

Testes dos mapeadores. A entrada é um arquivo de `samples/`. A saída é o `InstrumentClaimSet`: tipo, identificadores normalizados e claims. Sem rede e sem Landing.

## Quando usar

Para um formato de fornecedor. O Inoa de ação e de CDB usa `samples/inoa/equities.json` e `samples/inoa/cdb-cdbr260086u.json`. E-mails nas amostras estão anonimizados. `author` e `lastEditor` não aparecem no claim.

## Quando não usar

Não teste survivorship nem a cascata de aliases. Isso é Domain e Normalizer.

## Exemplo

```csharp
[Fact]
public async Task Equities_mapeia_ticker_e_isin()
{
    var raw = RawEnvelopeFrom("samples/inoa/equities.json", format: "inoa.equities");

    var claimSets = await mapper.MapAsync(raw, CancellationToken.None).ToListAsync();

    var enbr3f = Assert.Single(claimSets);
    Assert.Contains(enbr3f.Identifiers, id => id.Type == "TICKER" && id.Value == "ENBR3F");
    Assert.Contains(enbr3f.Identifiers, id => id.Type == "ISIN" && id.Value == "BRENBRACNOR2");
}
```

O projeto hoje tem `UnitTest1.Scaffold_compiles`, só para a fronteira compilar. Os payloads reais já estão em `samples/inoa/` e `samples/nelogica/`.

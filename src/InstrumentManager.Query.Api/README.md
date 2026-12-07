# InstrumentManager.Query.Api

API de leitura do instrumento consolidado. Atualiza um modelo próprio a partir de `instrument.*` e das facetas. A resposta traz `version` e `asOf`.

O desenho está em [`docs/spec/01-servicos.md`](../../docs/spec/01-servicos.md). Busca por texto e por identificador usa o read model. Não é o banco do Master.

## Quando usar

Para consultar por `instrument_id` ou por alias (ticker, ISIN, código CETIP, CNPJ). `include` pede faceta. A audiência (`internal` ou `partner:id`) entra na autorização desde o primeiro endpoint.

## Quando não usar

Não grave claim, não rode survivorship e não exponha tópico interno. Parceiro não vê estratégia nem campo interno, a menos que a política libere.

## Componentes

O host é ASP.NET Core com OpenAPI. A consulta prevista:

```csharp
app.MapGet("/instruments/{id}", async (
    string id,
    string? include,
    DateOnly? asOf,
    IInstrumentReader reader,
    CancellationToken cancellationToken) =>
{
    var instrument = await reader.GetAsync(id, include, asOf, cancellationToken);
    return instrument is null ? Results.NotFound() : Results.Ok(instrument);
});
```

`id` aceita o UUID nosso ou um alias. O ISIN pode apontar para mais de uma linha (ENBR3 e ENBR3F): a API desambigua pelo ticker ou devolve as linhas do papel.

```json
{
  "instrumentId": "0190f0c0-7c3a-7c2a-8a11-6a2f0e5b9d10",
  "version": 12,
  "asOf": "2026-12-06",
  "ticker": "ENBR3F",
  "isin": "BRENBRACNOR2"
}
```

O `Program.cs` de hoje ainda expõe o template `GET /weatherforecast`. Esse endpoint sai quando a consulta acima entrar.

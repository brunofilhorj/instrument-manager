# Fonte Nelogica

## Mapa de campos do payload da Nelogica

Papel definido: market data. O mapeamento de cadastro abaixo existe, mas fica desligado por padrão (Mode Off no escopo da fonte) e pode ser ligado por campo, por exemplo para o CNPJ do emissor. Por padrão só o lastPrice entra.

Na Fase 1, o cadastro da Nelogica fica em **Shadow** no ambiente local e em dev, para validar o modo Shadow com uma fonte pobre em campos, e continua Off em stag e prod. Campo que ela não traz conta como falta de cobertura, não como divergência. Os fixtures são sintéticos, montados a partir do schema de `samples/nelogica/`, até haver payload real (ver `.kiro/specs/fase-1-confianca/design.md`, decisão 24).

O que a implementação da Fase 1 fixou:

- **Entrada e mapeador.** O Landing lê a pasta de entrada da fonte (`Landing:InputDirectories:nelogica`; no compose, `data/inbox/nelogica`). O `NelogicaMapper` é uma função pura e gera claims de `name`, `currency`, `status`, `identifiers.ISIN`, `identifiers.TICKER`, `equity.lotSize`, `equity.tickSize` e do CNPJ (do emissor ou do fundo, conforme o `instrumentType`). Derivativos e `lastPrice` ficam de fora. A classe da ação (ON, PN) não é derivada do ticker.
- **Perfil.** `CanCreateInstruments = false`. O padrão do código é Shadow nas classes da fase em `Local` e dev e Off nos demais ambientes. Mudar o modo é uma nova versão do `SourceProfile/nelogica`, aprovada no Registry.
- **Sem match ou tipo desconhecido.** Ticker sem instrumento vira referência pendente. `instrumentType` fora da lista vai para a quarentena. Nenhum dos dois cria instrumento.
- **Sem SLA de frescor** nesta fase.
- **Fixtures** em `tests/fixtures/nelogica/`: a ENBR3F com outro nome e sem CNPJ, e um ticker que não está no cadastro. O relatório Shadow dessa ENBR3F mostra `name` como `Overruled` e moeda, ISIN, ticker e status como `Corroborated`. O CNPJ fica fora da cobertura.

Na Fase 2, o preço da Nelogica entra em **Active** em todos os ambientes: o `lastPrice` vira observação Last, com throttle por instrumento, e o Close do dia é derivado do último Last válido. A entrada é por arquivo e por Kafka, com fixtures sintéticos até o wrapper confirmar transporte e volume. O cadastro pode ser ligado campo a campo (ex.: `issuer.cnpj`) por Registry, com Shadow antes (ver `.kiro/specs/fase-2-enriquecimento/design.md`, decisões 7 e 10).

| Campo | Destino | Criticality | Tratamento |
| --- | --- | --- | --- |
| `id` | Identificador `VENDOR:nelogica` | — | Chave do crosswalk. Primeira tentativa de match. |
| `symbol`, `exchange` | Identificador `TICKER` com venue (MIC) | Critical | Exchange traduzida por tabela para MIC (ex.: BVMF para à vista, XBMF para derivativos; a confirmar). |
| `description` | `name` | Low | Texto normalizado. |
| `cnpj`, `legalName` | Emissor (ações, BDR) ou `fund.cnpj` (FII, ETF) | Critical | O destino depende do instrumentType. CNPJ validado pelos dígitos. |
| `currency` | `currency` | Normal | Validado contra ISO 4217. |
| `instrumentType` | `Kind` e subtipo | Critical | stock → ação; unit → unit; bdr → BDR; fii e etf → fundo negociado em bolsa; option, warrant e future → derivativo. Valor fora da lista vai para quarentena. |
| `isin` | Identificador `ISIN` | Critical | Formato e dígito validados. Opções e futuros podem não ter. |
| `lotSize`, `tickSize` | `equity.lotSize`, `equity.tickSize` | Critical, Normal | Zero vira ausente. O tick da B3 pode variar por faixa de preço; um número só é simplificação. |
| `expirationDate` | `derivative.expiry` | Critical | Só vale para derivativos. Data zero ou ausente vira nulo. |
| `status` | `status` | Normal | Active, Suspended, Delisted. Delisted é terminal: voltar a active exige aprovação (Held). Ausência no feed não é deslistagem. |
| `createdAt`, `updatedAt` | `ObservedAt` do claim = updatedAt | — | createdAt fica como metadado. Nenhum dos dois vira ValidFrom. |
| `lastPrice` | PriceSnapshot do tipo Last, no Pricing | — | Não vira claim. AsOf = updatedAt; ReceivedAt = hora de chegada. |

## Mapeador em C#

```
public sealed record NelogicaInstrument(
    Guid Id, string Symbol, string? Description, string? Cnpj, string? LegalName,
    string Exchange, string Currency, string InstrumentType, string? Isin,
    decimal LotSize, decimal TickSize, DateTimeOffset? ExpirationDate,
    string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, decimal LastPrice);

public sealed class NelogicaMapper : IInstrumentMapper
{
    public string Format => "nelogica.instrument.v1";

    public IAsyncEnumerable<InstrumentClaimSet> MapAsync(RawEnvelope raw, CancellationToken ct)
    {
        var m = JsonSerializer.Deserialize<NelogicaInstrument>(raw.Payload.Span, Json.Options)!;
        var kind = TypeMap.Resolve(m.InstrumentType);   // desconhecido => quarentena
        var at = m.UpdatedAt;

        var ids = new List<IdentifierRef>
        {
            new("VENDOR:nelogica", m.Id.ToString()),
            new("TICKER", m.Symbol, Venues.FromExchange(m.Exchange)),
        };
        if (Isin.IsValid(m.Isin)) ids.Add(new("ISIN", m.Isin!));

        var claims = new ClaimBuilder(at)
            .Add("name", m.Description)
            .Add("currency", m.Currency)
            .Add("status", StatusMap.Resolve(m.Status))
            .AddIfPositive("equity.lotSize", m.LotSize)
            .AddIfPositive("equity.tickSize", m.TickSize)
            .AddIfDate("derivative.expiry", m.ExpirationDate)
            .AddIssuerOrFund(kind, m.Cnpj, m.LegalName)
            .Build();

        var prices = new[] { new PriceObservation(PriceType.Last, m.LastPrice, m.Currency, at) };
        var set = new InstrumentClaimSet(kind, ids, claims, at, prices);
        return new[] { set }.ToAsyncEnumerable();
    }
}
```

O InstrumentClaimSet ganhou a lista opcional `Prices`. Valores como zero, vazio e as sentinelas do exemplo ("string", data 0001) são descartados no mapeador, sem claim, com aviso para a Quality.

## Mesma mensagem, dois ritmos

O preço muda o tempo todo. Os dados cadastrais quase nunca. Como vêm no mesmo payload, o tratamento separa os dois:

1. O Normalizer calcula um hash dos campos cadastrais. Se for igual ao anterior, não emite claims. Reafirma o claim (atualiza o ObservedAt) no máximo a cada poucas horas, para o MaxAge continuar valendo.
2. O `lastPrice` segue para o Pricing, com throttle por instrumento.
3. No Landing, a fonte usa retenção amostrada, definida no Registry: um raw por instrumento por intervalo, mais todo raw que muda o hash cadastral.
4. O updatedAt pode mudar a cada preço. Não o use como sinal de mudança cadastral; o hash faz esse papel.

## Identidade e match

1. Primeiro o `VENDOR:nelogica` no crosswalk.
2. Depois o ISIN, quando existir.
3. Por fim TICKER, venue e período de vigência. Em derivativos, o vencimento entra no match, porque os códigos das séries de opções são reaproveitados.
4. Sem match, deixa referência pendente: a Nelogica não é fonte de cadastro e não cria instrumento (`AGENTS.md`). Match ambíguo vai para a curadoria.

Com uma fonte só, quase tudo é Resolved. O Held aparece quando a validação falha ou quando um campo ultracrítico muda.

## Para confirmar com quem mantém o wrapper

1. Qual é o transporte (Kafka, WebSocket, REST) e se a mensagem é snapshot ou apenas diff?
2. Quantos instrumentos e com que frequência de mensagens?
3. A classe da ação (ON, PN, UNIT) também não vem. Derivar do sufixo do ticker é uma heurística; vale uma fonte cadastral (ex.: o arquivo de instrumentos da B3, a confirmar).
4. Cnpj e legalName referem-se ao emissor ou ao fundo em FII e ETF?
5. Como obter underlying, strike e tipo (call ou put) das opções, que não vêm no payload? Opções, warrants e futuros chegam sem esses campos.
6. O updatedAt muda a cada preço?
7. O tickSize é único ou por faixa de preço?

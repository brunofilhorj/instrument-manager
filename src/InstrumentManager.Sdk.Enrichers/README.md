# InstrumentManager.Sdk.Enrichers

Contratos para um tipo de enriquecimento com regra própria. Tipo que só precisa do schema não precisa de código: basta registrar o `EnrichmentType`.

- `IEnrichmentHandler` valida (função pura) e aplica o item. A aplicação roda na mesma transação que muda o estado dele.
- `ISeriesHandler` é para tipos `Series`: diz quais observações repetem uma que o curador recusou e por quanto tempo a recusa vale.
- `IEnrichmentTransaction` dá acesso à conexão, à leitura por `include=` (`StoreFacetAsync`) e à outbox.
- `ValidationResult` classifica o item em `Valid`, `Suspect` ou `Invalid`, com motivos.

O host é o `InstrumentManager.Enrichment`. Registre o handler no `AddEnrichment` com `services.AddSingleton<IEnrichmentHandler, SeuHandler>()`.

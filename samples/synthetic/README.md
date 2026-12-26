# Fixtures sintéticos

Fonte (`partner-demo`) e tipo (`analystNote`) inventados, para exercitar a esteira de enriquecimento. Nenhum dado deles vem de fornecedor.

| Arquivo | Conteúdo |
| --- | --- |
| `analyst-note.type.json` | Tipo de enriquecimento, no formato do Registry (`EnrichmentType`) |
| `partner-demo.profile.json` | Perfil da fonte (`SourceProfile`), que só libera esse tipo |
| `analyst-note.policy-automatic.json` | Política (`EnrichmentPolicy`) que dispensa a aprovação |
| `equity-enbr3.json` | ENBR3 (lote padrão) simulada no formato do Inoa, par da ENBR3F de `samples/inoa/equities.json` |
| `note-*.json` | Itens no formato canônico (`enrichment.v1+json`). O `note-invalid` não segue o schema do tipo. |

O roteiro está no [README da raiz](../../README.md), e o `EnrichmentExitCriteriaTests` usa os mesmos arquivos.

## ENBR3 simulada

É a amostra real da ENBR3F com o que muda no lote padrão. ISIN e `distributionNumber` são os mesmos. Foram inventados o `securityID` (`999999999903`), o `id` e o preço; `symbol`, mercado (`Cash`, à vista) e lote (100) seguem a regra da B3. O Inoa real manda `tradingRoundLot` 0 até na PETR4, então o lote 100 não prova que a fonte o informa.

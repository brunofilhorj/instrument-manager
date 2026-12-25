# Design — Fase 2.2

Fonte de verdade: `docs/spec/08-preco-e-fontes.md` (Preço), `02-modelo.md` (Facetas) e o design da 2.1. Aqui só o que é específico de preço.

## Decisões

1. **Tipo e handler.** `EnrichmentType` `pricing`: `Shape = Series`, `Destination = Facet`, audiência `internal`. O `PricingHandler` fica na biblioteca `InstrumentManager.Pricing`, carregada pelo host Enrichment. A chave do item é o instrumento na fonte, para a aprovação agrupar as fotos do mesmo ativo.
2. **Tipo, base e unidade separados.** O `PriceType` da Fase 0 mistura os três. `Theoretical` vira `Reference` com base `Model`; `PU` e `Quota` viram `Reference` com unidade `PerUnit`. O enum sai de `Sources` para o Domain. Nenhum mapeador emite preço, então não há dado a migrar.

   ```json
   {
     "asOf": "2026-12-22T17:55:00-03:00", "currency": "BRL", "basis": "Market",
     "prices": [ { "type": "Last", "value": 10.15, "unit": "PerUnit" },
                 { "type": "Close", "value": 10.10, "unit": "PerUnit" } ],
     "quantity": 120000, "financialVolume": 1214000.00, "trades": 850,
     "rate": null, "referenceDate": "2026-12-22", "runId": null
   }
   ```

3. **`asOf` é o `ObservedAt` do envelope.** Valores diferentes recusam o item. `referenceDate` ausente é a data de `asOf` em São Paulo.
4. **Taxa.** O `kind` diz o que o número significa: IPCA + 6,5 e 103,5% do CDI não são comparáveis. `indexer` é obrigatório nos dois tipos relativos. Percentual como `decimal`, sem conversão.
5. **Validação pura.** `PriceValidator.Validate(snapshot, instrument, lastGood, thresholds, now)`. `instrument` e `lastGood` vêm do contexto da esteira (decisões 20 e 21); os limiares, da cópia local do Registry, pela classe do instrumento. O salto compara com o último bom do mesmo tipo, base e unidade, de qualquer fonte ativa. Sem último bom não há teste de salto. `Bid`, `Ask` e liquidez não entram no teste de salto.
6. **Mudança de patamar** não precisa de regra própria: é o suspeito por salto agrupado (2.1, decisão 13). Aprovado, vira o último bom. Recusado, valores dentro do limiar de salto em relação ao recusado são recusados por `DeclineCooldown`, com o prazo da classe do instrumento (decisão 22).
7. **`PriceThresholds` no Registry**, por classe: `MaxJump`, `MaxObservationAge`, `ClockTolerance` e `DeclineCooldown`. Padrões propostos, a validar com o negócio: 30%, 5 dias, 5 minutos e 24 horas.
8. **`PriceSelectionPolicy` no Registry**, por classe e tipo: lista de (`SourceId`, `Basis`, `MaxAge`) e `UnavailableAfter`. Não há semente, porque não há fonte definida; ela entra no cadastro da fonte. `PriceSelector` é puro. A política vale para cada unidade em separado. Mudança de política recalcula o vigente a partir das observações.
9. **Idade.** A observação é elegível enquanto `now` é anterior ao prazo, calculado por uma função só, usada na seleção, na leitura e no reagendamento. `Last`, `Bid` e `Ask` contam tempo corrido. Os demais contam dias úteis pelo `BusinessCalendar.Deadline` da Fase 1 (segunda a sexta), então feriado pode marcar defasado antes da hora até existir o calendário de pregão.
10. **Efeito do tempo.** São dois casos:
    - **Estado** (defasado, indisponível): calculado na leitura, a partir de `asOf` e da política gravada com o vigente. Não emite evento.
    - **Troca do vigente:** `selected_price` guarda `reselect_at`, o primeiro instante em que a escolha pode mudar sem observação nova: o prazo da observação vigente ou o fim do `price_source_override`, o que vier antes. Um worker do host Enrichment percorre os vencidos a cada minuto (configurável), toma a trava do instrumento e refaz a seleção e a detecção de divergência com as mesmas funções puras. Sem outra elegível, o vigente fica e `reselect_at` vai a nulo, até chegar observação, decisão ou política nova.

    `price.updated` sai só quando o valor, a fonte ou a marca de divergência do vigente muda, seja qual for a causa. A troca por tempo pode atrasar até um ciclo do worker; nesse intervalo a leitura já mostra o vigente como defasado.
11. **Persistência.** `price_observation` particionada por mês de `as_of`, com partição padrão como rede de segurança e job que cria as próximas; `selected_price` com uma linha por instrumento, tipo e unidade, e índice parcial em `reselect_at`. Idempotência por instrumento, tipo, base, unidade, fonte, `as_of` e hash da foto. Observação recusada fica só em `enrichment_item`. Retenção no Registry, proposta de 24 meses.
12. **Variação.** `(Last - Close anterior) / Close anterior`, com o fechamento de `referenceDate` anterior, mesma moeda, base e unidade. Ausente quando faltar um deles. Não considera provento nem desdobramento.
13. **Evento.** `price.updated` em `im.price.v1`, chave `InstrumentId:PriceType:PriceUnit`, com valor, moeda, unidade, base, `asOf`, fonte e `Divergent`.
14. **Shadow.** Foto de fonte Shadow fica registrada na esteira com o resultado que teria e não entra em `price_observation` nem na comparação.
15. **O que é comparável.** Mesmo instrumento, tipo, base, unidade e moeda. `Last`, `Bid` e `Ask` só se comparam com `asOf` a até `CompareWindow` um do outro; os demais, pela mesma `referenceDate`. Sem isso, fonte atrasada pareceria divergente. Mercado contra modelo não é divergência e fica fora.
16. **Detecção pura.** `PriceDivergenceDetector` compara o vigente com a última observação elegível de cada outra fonte ativa, pela diferença relativa ao vigente, e devolve o maior desvio e o nível. Limiares em `PriceThresholds`: `DivergenceWarning` (proposta 1%), `DivergenceCritical` (5%) e `CompareWindow` (5 minutos).
17. **Issue.** `dq.conflict-detected` com `Category = PriceDivergence`, `Path = pricing.<tipo>.<unidade>` e uma entrada por fonte. A Quality mantém uma aberta por instrumento e caminho, atualiza os valores e o nível (que só sobe enquanto aberta) e avisa pela central de notificações na abertura e na subida de nível. Concordância emite `dq.conflict-cleared`, e a Quality fecha a issue com ator `system`. Comparação impossível (fonte parada) não fecha nada.
18. **Decisão.** `dq.resolved` com `KeepCurrent` ou `UseSource`, `SourceId` e `ValidTo` obrigatório no segundo. `UseSource` grava `price_source_override`, por instrumento, tipo e unidade, que passa à frente da política até o fim do dia `ValidTo`, com a mesma regra de dia do override de campo no Master; se a fonte escolhida ficar inelegível, vale a política. `KeepCurrent` silencia a mesma divergência até o desvio subir de nível ou por `DivergenceCooldown` (proposta 24 horas).
19. **Por que não segurar o preço.** Manter o último valor bom enquanto há disputa deixaria o preço parado por causa de uma fonte secundária ruim. O salto absurdo da prioritária já é barrado pela validação.

### Preparo da esteira e da identidade

20. **Estado carregado pelo tipo.** `Validate` continua pura e sem I/O. O handler que precisa de dado gravado implementa uma interface opcional do SDK, no padrão do `ISeriesHandler`:

    ```
    public interface IStatefulHandler : IEnrichmentHandler
    {
        Task<object> LoadAsync(EnrichmentItem item, IEnrichmentTransaction tx, CancellationToken ct);
    }
    ```

    O resultado chega em `EnrichmentContext.State`. Antes de carregar, a esteira toma uma trava por instrumento do item, em ordem de id e sempre depois da trava da chave, e a mantém até o fim da transação. A trava também vale antes de aplicar um item aprovado. Assim duas fontes do mesmo ativo são validadas uma depois da outra, contra o último bom já atualizado. Os agrupados recarregam o estado a cada revalidação. O worker da decisão 10 toma só a trava do instrumento. Tipo sem a interface não toma a trava nem carrega nada.
21. **Dados básicos do instrumento.** O host Enrichment consome `im.instrument.state.v1` e mantém `enrichment_instrument` (instrumento, classe, moeda e versão), ignorando versão antiga. `EnrichmentContext.Instruments` entrega esses dados a qualquer tipo. O alias nasce no Normalizer antes de o Master publicar o estado, e instrumento Pending não é publicado; nesses casos a moeda é desconhecida e a foto é suspeita (`CurrencyUnknown`), nunca aplicada às cegas. Não se usa a moeda da tabela de identidade do Normalizer, que é a da criação e não acompanha correção.
22. **Prazo da recusa por item.** `ISeriesHandler.DeclineHoldsFor` deixa de ser propriedade e passa a `DeclineHoldsFor(EnrichmentItem item)`. O `PricingHandler` responde pela classe do instrumento.
23. **Códigos da fonte na cascata.** Um passo novo, `SourceCode`, resolve `INTERNAL_CODE` e `BBG_TICKER` sempre junto com `source_system`, como o `VENDOR_ID`. Fica depois dos identificadores de linha e antes do ISIN: o código aponta uma linha, e o ISIN pode ter várias. Discordância entre passos continua sendo conflito. Na referência sem classe, o código também identifica a linha, então um ticker desconhecido não o anula. Quem pode gravar o alias continua sendo o `AliasTypes` do perfil.

## Testes

Domain: cada motivo, seleção, idade, `reselect_at`, variação, divergência (comparáveis, níveis, janela), cascata com código da fonte. Integration: critérios 2.3, 3.6, 4.5 e 6.4, troca por tempo com `TimeProvider` falso, duas fontes simultâneas no mesmo instrumento, correção no mesmo `asOf`, mudança de política, consulta e evento.

## Riscos e aberturas

- **Primeira fonte real** a definir, com transporte, volume e direitos de uso. O volume decide se throttle e retenção amostrada do Landing entram.
- **Limiares** são proposta, inclusive os de divergência; limiar baixo demais enche a fila.
- **Duas fontes com a mesma origem** (ex.: B3) concordam no erro. A concordância não é prova de preço certo.
- **Instrumento recém-criado:** o preço que chega antes do estado do instrumento vai para aprovação. Se isso encher a fila, a saída é reavaliar esses itens quando o estado chegar.
- **Desdobramento** aparece como salto e depende de aprovação até os eventos corporativos.
- **Adiado:** itens do "Fora do escopo", listados no roadmap.

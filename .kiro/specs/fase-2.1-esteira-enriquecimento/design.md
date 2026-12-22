# Design — Fase 2.1

Fonte de verdade: `docs/spec/08-preco-e-fontes.md` (Esteira de enriquecimento), `03-identidade.md`, `05-contrato-net.md`, `09-eventos.md` e `10-infra-e-configuracao.md`. Este documento só decide o que a 2.1 concreta.

## Fluxo

```
im.enrichment.inbound.v1 | arquivo canônico | formato próprio + mapeador
  → Landing (bruto) → Normalizer: mapeador por formato → modo da fonte → identidade
       claims de fonte de cadastro  → instrument.candidate → Master (como hoje)
       enriquecimento               → im.enrichment.received.v1 → Enrichment
       referência não resolvida     → pending_references (volta quando o alias chega)

Enrichment: schema → handler do tipo valida → política
       aplica     → destino Facet: enrichment_read + enrichment.applied
                    destino Claims: instrument.candidate → Master
       aprovação  → dq.conflict-detected → Quality → dq.resolved → Enrichment
       recusa     → enrichment.rejected
Query.Api ← enrichment_read (include=)
```

## Estrutura

```
src/
  InstrumentManager.Enrichment        novo host: esteira, itens, leitura e outbox
  InstrumentManager.Sdk.Enrichers     novo: IEnrichmentHandler e contratos de extensão
  InstrumentManager.Domain            + política, transições e decisão da esteira (puro)
  InstrumentManager.Contracts         + eventos e contrato de entrada
  InstrumentManager.Sources           + contrato de mapeador único e formato canônico
```

Pricing (2.2) e RelatedProducts (2.3) são **bibliotecas** carregadas pelo host Enrichment, com tabelas próprias. A fronteira fica no código; viram host quando o volume pedir.

## Decisões

### Fonte sem código fixo

1. **Mapeador por formato.** `IInstrumentMapper` passa a devolver `IEnumerable<MappingResult>`, em que cada resultado traz um claim set, itens de enriquecimento ou o motivo do descarte. Um `MapperRegistry` indexa por `Format`; formato repetido falha na subida. Normalizer e `reproject` usam o mesmo registro. O campo `Prices` sai do `InstrumentClaimSet`: nenhum mapeador o preenche.
2. **Perfis dinâmicos.** O Registry.Client ganha uma coleção de itens por tipo (`IRegistryCollection<SourceProfile>`): lista pela API na subida, atualiza por `source.registered` e usa a cópia local como as demais configurações. Fonte sem perfil: o lote fica em quarentena.
3. **`AliasTypes` no perfil.** Campo opcional com os tipos de identificador que a fonte pode acrescentar a um instrumento que já existe. **Ausente**, vale `CanCreateInstruments`: fonte que cria instrumento acrescenta todos os tipos; as demais, nenhum. **Preenchido**, vale a lista; lista vazia não permite nenhum. Reproduz o comportamento da Fase 1 (Inoa acrescenta, Nelogica não) sem preencher o campo. A criação de instrumento grava todos os aliases do item e não depende deste campo. A regra é pura, no Domain, e serve ao Normalizer e ao `reproject`. Tipo não permitido é ignorado, com métrica, sem impedir o vínculo. Alias que já pertence a outro instrumento continua indo para a quarentena.
4. **Entrada por configuração.** `Landing:Sources:<sourceId>` com `Directory` e `Format`, um único `FileInstrumentSource` para todas. O hash cadastral vira capacidade opcional do mapeador (`ICadastralFingerprint`). Fonte sem entrada na `RetentionPolicy` usa um padrão explícito.
5. **SLA de frescor** percorre todos os perfis ativos.

### Fila

6. **Isolamento por lote.** Tabela `normalizer_attempt` (lote, tentativas, próxima tentativa, erro). Falha agenda nova tentativa e a drenagem continua. Depois de 5 tentativas (configurável), quarentena. `normalizer retry --batch <id>` devolve à fila. Erro de um item recusa só o item, com motivo no resumo do lote.

### Contrato e tipo

7. **Contrato de entrada** (Avro no tópico; o mesmo em JSON no formato `enrichment.v1+json`):

   ```
   public sealed record EnrichmentSubmission(
       string SourceId, string Type, int SchemaVersion, string ItemKey,
       EnrichmentOperation Operation,                    // Upsert | Close
       IReadOnlyList<EnrichmentReference> References,
       DateTimeOffset ObservedAt, JsonElement Payload);

   public sealed record EnrichmentReference(
       string RefId, IReadOnlyList<EnrichmentIdentifier> Identifiers, bool Required);
   ```

   O identificador é um record de `Contracts` (tipo pelo nome, valor e praça), para o produtor não depender de `Sources`.

   `RefId` é a chave que o conteúdo usa para citar a referência (ex.: a perna de um produto). A chave do item na esteira é (`SourceId`, `Type`, `ItemKey`).
8. **Procedência.** O `SourceId` precisa ter perfil com alvo para o tipo; sem alvo, `Off`. A entrada pelo tópico é um consumidor só do Landing, para todas as fontes (`EnrichmentIntakeHandler`): cada mensagem vira um lote da fonte que ela cita, e o `EventId` no `BatchId` faz a reentrega cair no mesmo lote. No Kafka, a identidade de quem publica depende de ACL no MSK, obrigatória antes da primeira fonte real fora do ambiente local.
9. **`EnrichmentType` no Registry** (chave = nome): `Version`, `PayloadSchema` (JSON Schema, sem `$ref` remoto), `Shape`, `Destination`, `Criticality`, `Audiences`. Versão nova do schema aceita também a anterior (`PreviousSchema`) até ser retirada. Semente: só `instrumentAttributes` (`State`, `Claims`).
10. **`SourceTarget.EnrichmentTypes`.** O alvo cita caminhos **ou** tipos de enriquecimento, nunca os dois. O `ScopeDecider` ganha a decisão por tipo, com a mesma precedência (alvo que cita a classe vence; empate fica com o mais restritivo). Alvo sem o campo vale só para claims: não libera enriquecimento.

### Decisão

11. **`EnrichmentPolicy` no Registry** (chave = tipo): regras com `Sources`, `Kinds`, `Approval` e `CloseApproval` (padrão `Automatic`). Vale a regra mais específica: fonte e classe, depois fonte, depois classe, depois geral. Empate fica com a mais restritiva; sem regra, `Manual` (e `Automatic` para encerramento válido). Item com vários instrumentos usa a decisão mais restritiva entre as classes. A versão da política fica gravada no item; mudar a política não redecide o que já está na fila.
12. **Decisão pura no Domain.** `EnrichmentPolicy.ApprovalFor(fonte, classes, operação)` escolhe a aprovação, e `EnrichmentDecider.Decide(modo, aprovação, validação)` devolve aplicar, aprovar, recusar, só registrar ou descartar. As transições de estado também são puras:

    `Received → Applied | PendingApproval | Rejected | ShadowRecorded`; `PendingApproval → Applied | Declined | Superseded`.

13. **Séries.** Em `Series` cada observação é um fato, então a mais nova não invalida a que o curador está vendo. Enquanto há uma aprovação aberta para a chave, os suspeitos seguintes ficam agrupados nela, sem issue nova. Aprovada, os agrupados são revalidados em ordem. Recusada, o handler do tipo diz quais agrupados e futuros equivalem ao recusado, e esses são recusados sem reabrir por um prazo do tipo. Os agrupados ficam em `Received`, e a contagem vai no motivo da issue, atualizada quando dobra. A equivalência e o prazo vêm do `ISeriesHandler`, opcional; sem ele, uma recusa não vale para as observações seguintes.
14. **Ordem.** Em `State` e `Links`, item com `ObservedAt` anterior ao aplicado é recusado (`OutOfOrder`). `Series` aceita qualquer ordem.
15. **Extensão por tipo.** Tipo sem código usa o handler genérico: valida pelo schema e guarda o conteúdo.

    ```
    public interface IEnrichmentHandler
    {
        string Type { get; }
        ValidationResult Validate(EnrichmentItem item, EnrichmentContext context);   // pura
        Task ApplyAsync(EnrichmentItem item, IEnrichmentTransaction tx, CancellationToken ct);
    }
    ```

    `ApplyAsync` roda na transação que muda o estado do item e grava a outbox.

### Aprovação e persistência

16. **A Quality continua dona da fila.** A esteira emite `dq.conflict-detected` com `Category = EnrichmentApproval` e o `EnrichmentItemId`; a decisão volta em `dq.resolved` (`Approve` ou `Decline`). Na issue, `InstrumentId` leva a chave do item e `Path` o tipo, como já ocorre com `SourceFreshness`. Contratos só ganham campos opcionais. Substituição de item atualiza a issue aberta e troca o `EnrichmentItemId`; a decisão informa o id que o curador viu e a Quality devolve `409` se mudou. O Enrichment repete a conferência ao consumir. A recusa leva o motivo do curador em `DqResolved.Reason`. Item em aprovação não é descartado, só aprovado ou recusado. O lote (`POST /issues/approvals/decide`, até 100 itens) decide cada um na própria transação. O SLA usa a criticidade do tipo e, sem classe única, as regras que cobrem todas as classes.
17. **Tabelas do Enrichment:** `enrichment_item` (chave, referências resolvidas, conteúdo, hash, estado, motivos, versão da política, lote, decisor e datas), `enrichment_read` (instrumento, tipo, fonte, chave, conteúdo, `observed_at`, versão) e `enrichment_outbox`. Diário próprio, com uma `V001`.
18. **Várias fontes do mesmo tipo** convivem em `enrichment_read`, cada uma com sua linha. Escolher entre elas é regra do tipo (preço faz isso na 2.2).
19. **Referência pendente.** `pending_references` ganha a chave do item, o envelope a republicar, prazo e estado. Criar ou acrescentar alias marca as pendências que casam, e um worker do Normalizer as resolve de novo. Prazo em `SourceProfile.PendingReferenceTtl` (padrão 3 dias). Vale também para candidate de fonte que não cria instrumento. Referência com `Required = false` não segura o item: segue sem instrumento e é republicada quando resolver; vencida, é esquecida sem issue. O prazo conta da primeira pendência da chave, para que fonte diária não o adie para sempre. Em `Series`, item novo que resolve não descarta a observação que espera. Quando a espera acaba depois da issue, o Normalizer emite `dq.conflict-cleared` (previsto para a 2.2, antecipado) e a Quality encerra a issue.
20. **Identidade sem classe.** A referência traz só identificadores. A cascata padrão é a mesma em todas as classes; um método novo resolve sem `Kind`, sem criar instrumento, e acrescenta os aliases que o perfil permite (só depois de saber que a fonte não está em `Off`). ISIN com mais de uma linha e sem ticker é ambíguo e vai para quarentena. Ticker desconhecido não casa só pelo ISIN: o dado cairia na linha irmã.
21. **Destino `Claims`.** O conteúdo de `instrumentAttributes` é um mapa de caminho para valor. O alvo por caminho da fonte é conferido no Normalizer, antes da esteira. Aprovado, o Enrichment publica `instrument.candidate` com `SourceId` e `ObservedAt` originais e `EventId` determinístico. Reafirmação de conteúdo aplicado republica o claim para renovar o `ObservedAt`. O `reproject` do Master ignora claim `Active` de fonte que não cria instrumento, para não contornar a aprovação.

### Eventos

22. **Tópicos:**

    | Tópico | Eventos | Chave | Política |
    | --- | --- | --- | --- |
    | `im.enrichment.inbound.v1` | `enrichment.submitted` (`EnrichmentSubmission` no envelope) | `SourceId:Type:ItemKey` | 7 dias (entrada) |
    | `im.enrichment.received.v1` | `enrichment.received` | a mesma | 3 dias (interno) |
    | `im.enrichment.events.v1` | `enrichment.applied`, `enrichment.rejected` | a mesma | 14 dias |

## Testes

- **Domain:** tabela de decisão completa, precedência da política, transições, séries agrupadas.
- **Sources e Contracts:** registro de mapeadores, formato canônico, round-trip e compatibilidade Avro.
- **Integration:** lote ruim no meio da fila; perfil novo com host no ar; pendência resolvida e vencida; aprovação, recusa e substituição; claims; `include=` e audiência.
- **Arquitetura:** nome de fonte fora dos lugares permitidos.

## Riscos e aberturas

- **Biblioteca de JSON Schema (T-05): `Corvus.Text.Json.Validator`.** Apache 2.0, ativa em dezembro de 2026, cobre o draft 2020-12, compila o schema em memória e devolve o caminho de cada erro. Entra no projeto na primeira task que validar conteúdo. Testada na 5.8.15:
  - Use `allowFileSystemAndHttpResolution: false`: `$ref` remoto ou de arquivo falha ao compilar o schema.
  - Schema com palavra-chave inválida (`"type": "banana"`) compila sem erro. O cadastro do `EnrichmentType` precisa validar o schema contra o meta-schema.
  - `pattern` tem limite de tempo (1 s) e lança exceção; trate como item inválido.
  - Descartadas: `JsonSchema.Net`, cujo pacote cobra taxa de manutenção desde a 9.0 de quem fatura US$ 10 mil ou mais por ano; `NJsonSchema` (MIT), que traz Newtonsoft.Json; `LateApexEarlySpeed.Json.Schema` (BSD-3), que traz `Microsoft.Extensions.Http` e não foi testada.
- **Volume em `Manual`:** a seleção em lote alivia; tipo de alta frequência deve usar `ManualOnException`.
- **Desfazer uma aprovação** não entra: a correção vem por item novo da fonte ou `Close`.
- **Snapshot que fecha ausentes** não entra: um arquivo truncado fecharia tudo.

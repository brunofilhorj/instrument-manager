# InstrumentManager.Enrichment

Módulo da aplicação [`worker`](../InstrumentManager.Worker/README.md). As chaves `Enrichment:*` abaixo valem com o módulo sozinho; na aplicação, as comuns vêm de `Shared:*`.

Host da esteira de enriquecimento (Fase 2.1). Consome `im.enrichment.received.v1`, valida, decide pela política e aplica. O desenho está em [`docs/spec/08-preco-e-fontes.md`](../../docs/spec/08-preco-e-fontes.md) e no [design da 2.1](../../.kiro/specs/fase-2.1-esteira-enriquecimento/design.md).

Cada item passa, numa transação só, por: schema do tipo, regras do handler, política e efeito. Itens da mesma chave (`SourceId:Type:ItemKey`) são tratados um de cada vez.

## Conteúdo repetido e ordem

Em `State` e `Links`:

- Igual ao aplicado: só renova a data. Se havia outro conteúdo em aprovação, ele é substituído, porque a fonte voltou atrás.
- Igual ao que está em aprovação: só renova a data.
- Igual ao último que um curador recusou: continua recusado.
- Mais antigo que o aplicado ou que o que está em aprovação: recusado como `OutOfOrder`.

Recusa da validação ou da política é refeita a cada envio, porque a configuração pode ter mudado. Se o resultado for o mesmo, não sai outro evento. Em `Series`, só a mesma observação (conteúdo e data) é repetida.

## Aprovação

A fila é da Quality. Item que precisa de aprovação sai em `dq.conflict-detected` (`EnrichmentApproval`), com uma issue por chave. A decisão volta em `dq.resolved`, e o host confere de novo se o item ainda espera: decisão sobre item substituído é ignorada, porque o item novo já tem a própria issue. Se nada mais espera decisão, sai `dq.conflict-cleared`.

Em `Series`, uma observação nova não substitui a que o curador está vendo. As que também precisam de aprovação esperam no estado `Received`, e o motivo da issue diz quantas são. O total é atualizado quando dobra, para uma fonte frequente não inundar a fila. Depois da decisão, elas são reavaliadas em ordem de data. A primeira que ainda precisa de aprovação abre a próxima issue. Recusada a observação, o `ISeriesHandler` do tipo diz quais são equivalentes, e essas são recusadas sem perguntar pelo prazo que ele define.

## Tabelas

`enrichment_item` guarda os itens com estado, motivos e política usada. `enrichment_read` é o conteúdo atual por instrumento, lido pela Query API. `enrichment_outbox` leva os eventos ao Kafka.

## Tipo com regra própria

Implemente `IEnrichmentHandler` (`InstrumentManager.Sdk.Enrichers`). Sem handler, vale o genérico do destino. Em `Facet`, o schema valida e o conteúdo é guardado como veio. Em `Claims`, o conteúdo é um mapa de caminho para valor e sai em `instrument.candidate`, com a fonte e a data originais.

## Métricas

| Métrica | Rótulos | O que diz |
| --- | --- | --- |
| `enrichment.items` | `enrichment.type`, `source.id`, `outcome` | Itens por resultado: o estado em que ficaram, ou `Repeated`. |
| `enrichment.approval.pending`, `enrichment.approval.oldest_age` | `enrichment.type`, `source.id` | Quantos esperam aprovação, e há quanto tempo espera o mais antigo. |

O painel Enriquecimento do Grafana mostra as duas, com as referências pendentes do Normalizer (`normalizer.references.*`).

## Configuração

| Chave | Uso |
| --- | --- |
| `ConnectionStrings:Enrichment` | Banco. |
| `Enrichment:Kafka` (`Enabled`, `BootstrapServers`, `SchemaRegistryUrl`) | Sem `Enabled`, nada é consumido e a outbox vai para o log. |
| `Enrichment:Registry` | Tipos e políticas. Sem `BaseAddress`, valem os do código. |

`GET /health` confere o banco.

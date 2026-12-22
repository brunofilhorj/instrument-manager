# InstrumentManager.Enrichment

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

## Tabelas

`enrichment_item` guarda os itens com estado, motivos e política usada. `enrichment_read` é o conteúdo atual por instrumento, lido pela Query API. `enrichment_outbox` leva os eventos ao Kafka.

## Tipo com regra própria

Implemente `IEnrichmentHandler` (`InstrumentManager.Sdk.Enrichers`). Sem handler, vale o genérico: o schema valida e o conteúdo é guardado como veio.

## Configuração

| Chave | Uso |
| --- | --- |
| `ConnectionStrings:Enrichment` | Banco. |
| `Enrichment:Kafka` (`Enabled`, `BootstrapServers`, `SchemaRegistryUrl`) | Sem `Enabled`, nada é consumido e a outbox vai para o log. |
| `Enrichment:Registry` | Tipos e políticas. Sem `BaseAddress`, valem os do código. |

`GET /health` confere o banco.

# InstrumentManager.Worker

Aplicação `worker`: Landing, Normalizer, Master e Enrichment num processo só. Não tem regra de negócio; só registra os módulos, na ordem em que as migrações dependem umas das outras.

## Quando usar

Para implantar ou rodar o processamento. Regra de um módulo fica no projeto dele.

## Configuração

O que é igual para todos fica em `ConnectionStrings:InstrumentManager` e na seção `Shared`, e vale por cima da seção de cada módulo ([detalhes](../InstrumentManager.Hosting/README.md)). O que é de um módulo só continua na seção dele, como `Landing:Sources:<fonte>`.

| Variável | Uso |
| --- | --- |
| `ConnectionStrings__InstrumentManager` | PostgreSQL. Obrigatória. |
| `Shared__CandidateTransport` | `Inbox` (padrão) ou `Kafka` |
| `Shared__Kafka__Enabled`, `__BootstrapServers`, `__SchemaRegistryUrl` | Kafka |
| `Shared__Registry__BaseAddress`, `__TokenEndpoint`, `__ClientId`, `__ClientSecret` | Leitura do Registry na `api`, com client credentials. Sem `BaseAddress`, valem os padrões do código. |
| `Shared__RawStorage`, `Shared__StoragePath`, `Shared__S3__Bucket`, `Shared__S3__Region` | [Destino do payload bruto](../../docs/spec/10-infra-e-configuracao.md#onde-o-payload-fica) |

## Comandos

`dotnet InstrumentManager.Worker.dll <comando>`, com a mesma configuração da aplicação:

| Comando | O que faz |
| --- | --- |
| `retry --batch <id>` | [Devolve à fila o lote em quarentena](../InstrumentManager.Normalizer/README.md#lote-que-falha) |
| `reproject` | [Recalcula o consolidado a partir do Landing](../InstrumentManager.Master/README.md) |
| `publish-state` | Reconstrói o tópico `im.instrument.state.v1` |
| `dlq replay <tópico>` | Republica o que está na DLQ |

## Saúde

`GET /health` consulta o banco (readiness) e `GET /health/live` só diz que o processo responde (liveness). Não exigem token. Uma falha do banco não deve reiniciar o pod, então não use `/health` como liveness.

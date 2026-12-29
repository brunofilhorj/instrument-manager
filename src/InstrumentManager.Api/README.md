# InstrumentManager.Api

Aplicação `api`: Query API, Admin.Api, Quality e a leitura de proveniência do Master num processo só, na mesma porta. Não tem regra de negócio; só registra os módulos.

## Quando usar

Para implantar ou rodar as APIs. Endpoint novo fica no módulo dono dele.

## Rotas

| Rotas | Módulo | Papéis |
| --- | --- | --- |
| `/instruments`, `/instruments/{id}`, `/instruments/by-alias` | [Query.Api](../InstrumentManager.Query.Api/README.md) | Todos os internos |
| `/instruments/{id}/provenance` | [Master](../InstrumentManager.Master/README.md) | Todos os internos |
| `/registry/...`, `/events` | [Admin.Api](../InstrumentManager.Admin.Api/README.md) | Conforme a operação |
| `/issues/...` e as demais de curadoria | Quality | Conforme a operação |

`GET /openapi/v1.json` traz todas, em `Local` e `Development`. `GET /health` (banco) e `GET /health/live` (processo) não exigem token.

As rotas administrativas ficam no mesmo endereço das de consulta. Os papéis protegem cada uma; se a consulta for exposta a uma rede maior, libere só `/instruments` no ingress.

## Configuração

| Variável | Uso |
| --- | --- |
| `ConnectionStrings__InstrumentManager` | PostgreSQL. Obrigatória. |
| `Shared__Kafka__Enabled`, `__BootstrapServers`, `__SchemaRegistryUrl` | Kafka |
| `Authentication__Authority`, `Authentication__Audience` | Emissor dos tokens, fora do `Local` |

A configuração do Registry é lida no próprio processo (`InProcessRegistryReader`), sem HTTP nem credencial. A Admin.Api é registrada primeiro porque cria e semeia as tabelas que os outros módulos leem ao subir.
